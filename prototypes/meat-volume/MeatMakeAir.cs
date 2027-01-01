using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // A quasi-steady buoyant plume, one channel per bundle of firewood.
    // Rebuild only on edits. At runtime the three fuel powers mix linearly.
    private const int Layer = NX * NZ, Levels = 25;
    private const float Rise = .02f, BaseY = -.08f;
    private sealed class Plume
    {
        internal readonly Vector3[] Gas = new Vector3[Layer * Levels];
        internal readonly float[] Warmth = new float[Layer * Levels];
        internal readonly int[] Block = new int[Layer * Levels];
        internal readonly Vector3[] Incoming = new Vector3[Layer], Next = new Vector3[Layer];
        internal readonly int[] Queue = new int[Layer], Escape = new int[Layer];
        internal readonly Vector3[] Outlet = new Vector3[3];
        internal readonly float[] Peak = new float[3];
    }

    private Plume? plume;
    internal Vector3 Power { get; private set; }
    private static int Row(float y) => Math.Clamp((int)MathF.Floor((y - BaseY) / Rise), 0, Levels - 1);
    private Vector3 Position(int i, int y) => Center + new Vector3((i % NX - 12) * Step,
        BaseY + (y + .5f) * Rise, (i / NX - 10) * Step);

    internal int AirCell(Vector3 point)
    {
        var v = point - Center;
        int x = Math.Clamp(12 + (int)MathF.Round(v.X / Step), 0, NX - 1);
        int z = Math.Clamp(10 + (int)MathF.Round(v.Z / Step), 0, NZ - 1);
        return Row(v.Y) * Layer + z * NX + x;
    }

    internal float HotAir(int cell)
    {
        if (plume == null || cell < 0) return 0;
        float flux = Vector3.Dot(plume.Gas[cell], Power);
        return UnitHeat(Math.Max(plume.Warmth[cell], 1.45f * flux / (.09f + flux)));
    }

    internal bool SmokeExit(MakePart fire, out Vector3 vent)
    {
        int k = fuel.IndexOf(fire);
        if (plume != null && k >= 0 && plume.Peak[k] > 0)
        {
            vent = plume.Outlet[k];
            return true;
        }
        vent = default;
        return false;
    }

    private static readonly int[] Adjacent = [-1, 1, -NX, NX];
    private static bool Neighbour(int i, int j) =>
        (uint)j < Layer && Math.Abs(i % NX - j % NX) <= 1;

    // The stone's convective loss becomes a secondary plume, even after a fire is
    // removed. Sweep from the floor upwards. At each layer mix sideways only
    // across open faces. Keep the warmer stream at a junction, not their sum.
    private float nextConvection;
    private void StoneAir(float seconds)
    {
        nextConvection -= seconds;
        if (nextConvection > 0 || plume == null) return;
        nextConvection = .2f;
        var warm = plume.Warmth;
        var block = plume.Block;
        Array.Clear(warm);
        if (!rock.Exists(static p => OnBed(p) && p.Heat > .001f)) return;
        for (int y = 0; y < Levels; y++)
        {
            int start = y * Layer;
            for (int j = start; j < start + Layer; j++)
            {
                if (block[j] > 0) warm[j] = Parts[block[j]-1].Heat * 1.15f;
                else if (block[j] == 0 && y > 0) warm[j] = .94f * warm[j-Layer];
            }
            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < Layer; i++)
            {
                int j = start + (pass == 0 ? i : Layer-1-i);
                if (block[j] != 0) continue;
                int dir = pass == 0 ? -1 : 1;
                if (Neighbour(j-start,j-start+dir)) warm[j] = Math.Max(warm[j],.72f*warm[j+dir]);
                if (Neighbour(j-start,j-start+dir*NX)) warm[j] = Math.Max(warm[j],.72f*warm[j+dir*NX]);
            }
        }
        // Solid interiors are never gas sample points.
        for (int j = 0; j < warm.Length; j++)
            if (block[j] != 0) warm[j] = 0;
    }

    private void BuildPlumes()
    {
        var field = plume ??= new();
        Array.Clear(field.Gas);
        Array.Clear(field.Block);
        Array.Clear(field.Peak);
        nextConvection = 0;
        var block = field.Block;
        for (int i = 0; i < Layer; i++)
        {
            var at = Position(i, 0);
            float floor = GridY(i % NX, i / NX);
            for (int y = 0; y < Levels && at.Y + y * Rise < floor; y++) block[y * Layer + i] = -1;
            foreach (var p in Parts)
            {
                if (!OnBed(p) || p.Kind == MakeKind.Coal) continue;
                if (p.Spatial)
                {
                    if (!p.Column(at,out float bottom,out float top)) continue;
                    float offsetY = p.At.Y-Center.Y-BaseY+(PeekId == p.Id ? .105f : 0);
                    int start = Math.Clamp((int)MathF.Round((offsetY+bottom)/Rise),0,Levels-1);
                    int end = Math.Max(start+1,Math.Min(Levels,(int)MathF.Round((offsetY+top)/Rise)));
                    for (int y=start;y<end;y++) block[y*Layer+i] = p.Id+1;
                    continue;
                }
                var d = p.Local(at - p.At);
                if (Math.Abs(d.X) > p.Half.X + .001f || Math.Abs(d.Z) > p.Half.Z + .001f) continue;
                float mid = p.At.Y - Center.Y + p.Slope * Long(p, d) + (PeekId == p.Id ? .105f : 0);
                // Even a thin leaf occupies one layer. Contact does not close the air cell below it.
                int low = Math.Clamp((int)MathF.Round((mid - p.Thickness - BaseY) / Rise), 0, Levels - 1);
                int high = Math.Max(low + 1, Math.Min(Levels, (int)MathF.Round((mid + p.Thickness - BaseY) / Rise)));
                for (int y = low; y < high; y++) block[y * Layer + i] = p.Id + 1;
            }
        }

        var incoming = field.Incoming;
        var next = field.Next;
        var escape = field.Escape;
        var queue = field.Queue;
        Array.Clear(incoming);
        // At each height, find the closest open risers. Under a lid excess
        // enthalpy moves sideways through connected air, never across a wall.
        for (int y = 0; y < Levels - 1; y++)
        {
            int offset = y * Layer;
            for (int k = 0; k < fuel.Count; k++)
            {
                var fire = fuel[k];
                if (y != Row(fire.At.Y - Center.Y)) continue;
                int count = 0;
                for (int i = 0; i < Layer; i++)
                {
                    if (block[offset+i] == 0 && fire.Covers(Position(i,y)))
                        queue[count++] = i;
                }
                for (int j = 0; j < count; j++) incoming[queue[j]][k] += 1f / count;
            }
            int end = 0;
            for (int i = 0; i < Layer; i++)
            {
                bool open = block[offset+i] == 0;
                escape[i] = !open ? -2 : block[offset+Layer+i] != 0 ? -1 : 0;
                if (escape[i] == 0) queue[end++] = i;
            }
            for (int q = 0; q < end; q++)
            {
                int i = queue[q];
                foreach (int dir in Adjacent)
                {
                    int j = i + dir;
                    if (!Neighbour(i,j) || escape[j] != -1) continue;
                    escape[j] = escape[i] + 1;
                    queue[end++] = j;
                }
            }
            Array.Clear(next);
            for (int q = end - 1; q >= 0; q--)
            {
                int i = queue[q];
                var flux = incoming[i];
                if (flux.LengthSquared() < 1e-11f) continue;
                field.Gas[offset+i] = flux;
                if (escape[i] > 0)
                {
                    int hit = block[offset+Layer+i] - 1;
                    if (hit >= 0) impinging[hit] += flux * .24f;
                    int ways = 0;
                    foreach (int dir in Adjacent)
                        if (Neighbour(i, i+dir) && escape[i+dir] == escape[i]-1) ways++;
                    foreach (int dir in Adjacent)
                        if (Neighbour(i, i+dir) && escape[i+dir] == escape[i]-1)
                            incoming[i+dir] += flux * (.73f / ways);
                    continue;
                }
                // Entrain cool air as the plume rises, with no through-wall blur.
                next[i] += flux * .68f;
                foreach (int dir in Adjacent)
                {
                    int j = i + dir;
                    if (!Neighbour(i,j)) continue;
                    next[escape[j] == 0 ? j : i] += flux * .065f;
                }
                for (int k = 0; k < fuel.Count; k++)
                {
                    if (flux[k] <= field.Peak[k] || y < Row(fuel[k].Top - Center.Y) + 1) continue;
                    bool clear = true;
                    for (int h = y+1; h < Levels; h++)
                        if (block[h*Layer+i] != 0) { clear = false; break; }
                    if (!clear) continue;
                    field.Peak[k] = flux[k];
                    field.Outlet[k] = Position(i,y);
                }
            }
            // A sealed pocket still gives its heat to the roof, without an outlet.
            for (int i = 0; i < Layer; i++)
                if (escape[i] == -1)
                {
                    field.Gas[offset+i] = incoming[i];
                    int hit = block[offset+Layer+i]-1;
                    if (hit >= 0) impinging[hit] += incoming[i];
                }
            (incoming, next) = (next, incoming);
        }
    }
}
