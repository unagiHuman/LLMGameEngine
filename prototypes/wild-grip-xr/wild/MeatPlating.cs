using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    private const float Pitch = .007f, Unit = Pitch / 255, HeightUnit = .00005f;

    // Eight bytes per column in the local footprint. Both faces and the actual
    // extent within a 7 mm square fit in less space than the old hash entries.
    private struct Band
    {
        internal ushort Low, High;
        internal byte Left, Right, Back, Front;
    }

    private sealed partial class Serving
    {
        internal int Group;
        internal bool Manual, Upright, Changed;
        internal float Heading;
        internal Serving? Below;
        internal Vector3 Centre;
        internal Vector2 Middle => new(Centre.X, Centre.Z);
        internal bool With(Serving other) => this == other || Group != 0 && Group == other.Group;
        internal Band[] Map = [];
        internal int X0, Z0, Width, Depth;
        internal void ResetMap()
        {
            (X0, Z0) = Column(Low);
            var (x, z) = Column(High);
            Width = x - X0 + 1; Depth = z - Z0 + 1;
            int size = Width * Depth;
            if (size > Map.Length) Map = new Band[size + size / 8 + 8];
            else Array.Clear(Map, 0, size);
        }
        internal void Include(Vector3 p)
        {
            var (x, z) = Column(p);
            if ((uint)(x - X0) >= Width || (uint)(z - Z0) >= Depth) return;
            ref var band = ref Map[(z - Z0) * Width + x - X0];
            ushort y = (ushort)Math.Clamp(1 + (int)MathF.Round((p.Y - Low.Y) / HeightUnit), 1, 65535);
            byte u = (byte)Math.Clamp((int)MathF.Round((p.X - x * Pitch) / Unit), 0, 255);
            byte v = (byte)Math.Clamp((int)MathF.Round((p.Z - z * Pitch) / Unit), 0, 255);
            if (band.High == 0)
            {
                band.Low = band.High = y;
                band.Left = band.Right = u; band.Back = band.Front = v;
                return;
            }
            band.Low = Math.Min(y, band.Low); band.High = Math.Max(y, band.High);
            band.Left = Math.Min(band.Left, u); band.Right = Math.Max(band.Right, u);
            band.Back = Math.Min(band.Back, v); band.Front = Math.Max(band.Front, v);
        }
        internal float Above(Vector3 p)
        {
            var (x, z) = Column(p);
            int i = x - X0, j = z - Z0;
            if ((uint)i >= Width || (uint)j >= Depth) return -9;
            int index = j * Width + i;
            ref readonly var band = ref Map[index];
            if (band.High == 0) return -9;
            // Two neighbouring cuts can occupy the same square without stacking.
            // Inside the outline, span the spaces between the 6 mm shell samples.
            float u = p.X - x * Pitch, v = p.Z - z * Pitch;
            if (u < band.Left * Unit - .00045f && (i == 0 || Map[index - 1].High == 0) ||
                u > band.Right * Unit + .00045f && (i + 1 == Width || Map[index + 1].High == 0) ||
                v < band.Back * Unit - .00045f && (j == 0 || Map[index - Width].High == 0) ||
                v > band.Front * Unit + .00045f && (j + 1 == Depth || Map[index + Width].High == 0)) return -9;
            return Low.Y + (band.High - 1) * HeightUnit;
        }
    }

    private void Separate(Serving seat, bool settle = true)
    {
        plateOutline = null; neighbour = null;
        int group = seat.Group;
        if (group == 0) return;
        // A bonded stack shared its lowest support. Rebuild the individual
        // contacts from the bottom up before one member is taken away.
        foreach (var s in served.Values.Where(s => s.Group == group).OrderBy(s => s.Layer))
        {
            s.Group = 0;
            if (settle) { LowerArrangement(s); s.Changed = false; }
        }
    }

    internal void UnjoinPlate(int piece)
    {
        if (served.TryGetValue(piece, out var seat)) Separate(seat);
    }

    internal bool JoinedPlate(int piece) => served.TryGetValue(piece, out var seat) && seat.Group != 0;
    internal Vector3 PlateCentre(int piece) => served[piece].Centre;

    // Test real neighbours, including side contacts in adjacent columns. Do
    // this on selection / release, not while drawing the buttons each frame.
    private static bool Touching(Serving a, Serving b)
    {
        // A settled cut rests on an actual sampled support even when the
        // closest two samples straddle a column boundary.
        if (a.Group == 0 && a.Below == b || b.Group == 0 && b.Below == a) return true;
        const float reach = .0033f;
        var gap = Vector3.Max(Vector3.Zero, Vector3.Max(a.Low - b.High, b.Low - a.High));
        if (gap.LengthSquared() > reach * reach) return false;
        if (a.Width * a.Depth > b.Width * b.Depth) (a, b) = (b, a);
        for (int z = 0; z < a.Depth; z++)
        for (int x = 0; x < a.Width; x++)
        {
            ref readonly var p = ref a.Map[z * a.Width + x];
            if (p.High == 0) continue;
            int ix = x + a.X0 - b.X0, iz = z + a.Z0 - b.Z0;
            for (int j = Math.Max(0, iz - 1); j <= Math.Min(iz + 1, b.Depth - 1); j++)
            for (int i = Math.Max(0, ix - 1); i <= Math.Min(ix + 1, b.Width - 1); i++)
            {
                ref readonly var q = ref b.Map[j * b.Width + i];
                if (q.High == 0) continue;
                float dx = (i - ix) * Pitch, dz = (j - iz) * Pitch, dy = b.Low.Y - a.Low.Y;
                float gx = Math.Max(0, Math.Max(dx + (q.Left - p.Right) * Unit, (p.Left - q.Right) * Unit - dx));
                float gz = Math.Max(0, Math.Max(dz + (q.Back - p.Front) * Unit, (p.Back - q.Front) * Unit - dz));
                float gy = Math.Max(0, Math.Max(dy + (q.Low - p.High) * HeightUnit, (p.Low - q.High) * HeightUnit - dy));
                if (gx * gx + gz * gz + gy * gy <= reach * reach) return true;
            }
        }
        return false;
    }

    private Serving? neighbour;
    private void FindNeighbour(Serving seat)
    {
        neighbour = null;
        if (seat.Group != 0) return;
        float best = float.MaxValue;
        foreach (var other in served.Values)
        {
            if (other == seat) continue;
            float distance = Vector3.DistanceSquared(seat.Centre, other.Centre);
            if (distance >= best || !Touching(seat, other)) continue;
            neighbour = other; best = distance;
        }
    }

    private int lastGroup;
    private void JoinPlate(Serving seat)
    {
        if (seat.Group != 0) { Separate(seat); FindNeighbour(seat); return; }
        if (neighbour is not { } other || !Touching(seat, other)) return;
        if (other.Group == 0) other.Group = ++lastGroup;
        seat.Group = other.Group;
        seat.Manual = other.Manual = true;
        neighbour = null;
    }

    // A single pass over the drawn shell, including the posed attachments.
    // The same support calculation is used for a slice and a rigid group.
    private struct Placement
    {
        internal Matrix4x4 Pose;
        internal float Rise;
        internal int Layer;
        internal Serving? Below;
    }
    private void SurfacePoint(Serving s, Vector3 point, ref Placement move)
    {
        var p = Vector3.Transform(point, move.Pose);
        s.Low = Vector3.Min(s.Low, p); s.High = Vector3.Max(s.High, p);
        float dy = SupportHeight(p, move.Layer, out var below) - p.Y;
        if (dy > move.Rise) (move.Rise, move.Below) = (dy, below);
    }

    private void PlateEnds(int id, Serving seat, ref Placement move, bool writing)
    {
        var scene = Pole!.Scene;
        if (FacePoints is { } face)
            for (int i = 0; i < face.Length; i++)
                if (PieceOf(FaceGrain(i)) == id && BoneOf(FaceGrain(i)) is { } bone)
                    foreach (var v in face[i])
                    {
                        var p = bone.ToWorld(v);
                        if (writing) seat.Include(p); else SurfacePoint(seat, p, ref move);
                    }
        for (int i = 0; i < scene.Kitchen!.LegCount; i++)
        {
            if (!FootOff(i) || PieceOf(FootGrain(i)) != id) continue;
            var pose = scene.FootPose(i);
            foreach (ref readonly var v in scene.Kitchen.LegMesh(i, MeatScene.Hash).Vertices.AsSpan())
            {
                var p = Vector3.Transform(v.Position, pose);
                if (writing) seat.Include(p); else SurfacePoint(seat, p, ref move);
            }
        }
    }

    private void LowerArrangement(Serving seat) => PlaceArrangement(seat, default, Quaternion.Identity, 0, false, true);

    private void PlaceArrangement(Serving seat, Vector2 delta, Quaternion turn, float angle, bool tip, bool lower = false)
    {
        var centre = seat.Centre;
        var to = centre + new Vector3(delta.X, 0, delta.Y);
        var move = new Placement { Pose = Matrix4x4.CreateFromQuaternion(turn), Rise = -9, Layer = int.MaxValue };
        move.Pose.Translation = to - Vector3.TransformNormal(centre, move.Pose);
        float gap = 0;
        int single = -1;
        foreach (var (id, s) in served)
        {
            if (!seat.With(s)) continue;
            if (seat.Group == 0) single = id;
            move.Layer = Math.Min(move.Layer, s.Layer);
            if (drag.Seat == seat && drag.Moved) gap = drag.Clearance;
            else gap = Math.Max(gap, Clearance(id));
            s.Low = new(9); s.High = new(-9);
        }
        Serving? Member(int piece)
        {
            if (single >= 0) return piece == single ? seat : null;
            return served.TryGetValue(piece, out var member) && seat.With(member) ? member : null;
        }
        for (int n = 0; n < sampleCount; n++)
        {
            ref readonly var p = ref samples[n];
            if (Member(cells[p.Cell].Piece) is not { } s) continue;
            SurfacePoint(s, p.Placed ? p.At : Blend(x, p.Cell, p.Lo, p.Hi), ref move);
        }
        foreach (var (id, s) in served)
        {
            if (!seat.With(s)) continue;
            if (s.Low.X > s.High.X)
                for (int n = 0; n < cellCount; n++)
                    if (cells[n].Alive && cells[n].Piece == id)
                        for (int j = 0; j < 8; j++) SurfacePoint(s, x[corners[8 * n + j]], ref move);
            PlateEnds(id, s, ref move, false);
        }
        if (drag.Seat == seat) drag.Clearance = gap;
        var lift = Vector3.UnitY * (move.Rise + gap);
        move.Pose.Translation += lift;
        to += lift;
        bool rotate = turn != Quaternion.Identity;
        foreach (var (id, s) in served)
        {
            if (!seat.With(s)) continue;
            s.Changed = lower;
            s.Manual = true; s.Below = move.Below;
            s.Centre = Vector3.Transform(s.Centre, move.Pose);
            s.Low += lift; s.High += lift;
            if (rotate)
            {
                s.Unplate = Quaternion.Normalize(s.Unplate * Quaternion.Conjugate(turn));
                s.Heading = MathF.IEEERemainder(s.Heading + angle, MathF.Tau);
                if (tip) s.Upright = !s.Upright;
            }
            moved.Add(id);
        }
        // As in Slide, shared corners of sleeping cells must move exactly once.
        for (int n = 0; n < cellCount; n++)
        {
            ref var c = ref cells[n];
            if (!c.Alive || Member(c.Piece) == null) continue;
            if (rotate) c.Turn = Quaternion.Normalize(turn * c.Turn);
            for (int k = 0; k < 8; k++)
            {
                int i = corners[n * 8 + k];
                if (!still[i]) continue;
                still[i] = false;
                x[i] = Vector3.Transform(x[i], move.Pose);
            }
        }
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive && Member(cells[n].Piece) != null)
                for (int k = 0; k < 8; k++) still[corners[n * 8 + k]] = true;
        foreach (var b in Bones)
            if (Member(cells[b.Cell].Piece) != null) b.Carry(turn, centre, to);
        for (int n = 0; n < sampleCount; n++)
        {
            ref var p = ref samples[n];
            if (Member(cells[p.Cell].Piece) == null) continue;
            if (p.Placed)
            {
                p.At = Vector3.Transform(p.At, move.Pose);
                if (rotate) p.Facing = Vector3.TransformNormal(p.Facing, move.Pose);
            }
        }
        metIn = -1;
        if (drag.Seat != seat) FinishArrangement(seat);
    }

    private void FinishArrangement(Serving seat)
    {
        PlateShadeDirty = true;
        // The load is above every stationary piece. None of its own columns
        // is queried for support until release, even during a long rotation.
        foreach (var s in served.Values) if (seat.With(s)) s.ResetMap();
        for (int n = 0; n < sampleCount; n++)
        {
            ref readonly var p = ref samples[n];
            if (served.TryGetValue(cells[p.Cell].Piece, out var s) && seat.With(s))
                s.Include(p.Placed ? p.At : Blend(x, p.Cell, p.Lo, p.Hi));
        }
        Placement unused = default;
        foreach (var (id, s) in served) if (seat.With(s)) PlateEnds(id, s, ref unused, true);
    }

    private void LiftArrangement(Serving seat)
    {
        PlateShadeDirty = true;
        // Only when the player actually moves. Preserve the order within a pile.
        int previous = nextLayer;
        while (true)
        {
            Serving? first = null;
            foreach (var s in served.Values)
                if (seat.With(s) && s.Layer <= previous && (first == null || s.Layer < first.Layer)) first = s;
            if (first == null) break;
            first.Layer = ++nextLayer; first.Changed = true;
        }
        // Take away the support just lifted before looking for the new seat.
        while (true)
        {
            Serving? first = null;
            foreach (var s in served.Values)
                if (!s.Changed && s.Below is { Changed: true } && (first == null || s.Layer < first.Layer)) first = s;
            if (first == null) break;
            LowerArrangement(first);
        }
        foreach (var s in served.Values) s.Changed = false;
    }

    internal bool FlipJoinedPlate(int piece)
    {
        if (!served.TryGetValue(piece, out var seat) || seat.Group == 0) return false;
        TipPlate(seat, flip: true);
        return true;
    }

    // Do this once after a turn. Keep the player's yaw and the location
    // of every piece, even when an antler now needs a wider rim.
    private void FitTurnedPlate(Serving seat)
    {
        if (Dish is not { LongPlate: true } d) return;
        var (lo, hi) = Footprint(seat);
        var far = d.Middle + Vector2.Max(Vector2.Abs(lo - d.Middle), Vector2.Abs(hi - d.Middle));
        if (!d.Over(new(far.X, 0, far.Y), -.004f))
            FitWood(-1, lo, hi);
    }

    private void TipPlate(Serving seat, bool flip = false)
    {
        plateOutline = null;
        LiftArrangement(seat);
        var axis = new Vector3(MathF.Cos(seat.Heading), 0, MathF.Sin(seat.Heading));
        float angle = flip ? MathF.PI : (seat.Upright ? -1 : 1) * MathF.PI * .5f;
        PlaceArrangement(seat, default, Quaternion.CreateFromAxisAngle(axis, angle), 0, !flip);
        if (seat.Group != 0)
        {
            // The top slice may now be the base. Give it the bottom layer
            // before any later separation or transfer can re-seat the stack.
            int layer = nextLayer;
            float heading = seat.Heading;
            foreach (var s in served.Values.Where(seat.With).OrderByDescending(s => s.Centre.Y))
            {
                s.Layer = layer--;
                if (flip) s.Heading = MathF.IEEERemainder(2 * heading - s.Heading, MathF.Tau);
            }
        }
        FitTurnedPlate(seat);
        FindNeighbour(seat);
    }
}
