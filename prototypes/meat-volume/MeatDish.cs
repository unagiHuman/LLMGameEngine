using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// A tree stump beside the rock and on it a shallow wooden plate, carved by hand: wide enough for a roast, with a rim that says "plate" at once.
/// Meat rests on its hollow, juice gathers there, and salt from the little heap beside it sticks where it falls.
/// </summary>
public sealed partial class MeatDish
{
    /// <summary>Metres: the stump, the plate to its outer edge, the level floor, the thickness of the wood below it and the height of the rim.</summary>
    public const float Stump = .195f, Edge = .122f, Level = .078f, Thick = .008f, Rim = .021f;
    /// <summary>The middle of the plate over the ground, the top of the stump, the foot of the stump.</summary>
    public Vector2 Middle { get; private set; } public float Base { get; private set; } public readonly float Ground, Top0; public readonly Vector2 Trunk, Home; public Vector3 Heap => Seat is null ? new(Trunk.X + .137f, Top0 + .006f, Trunk.Y + .040f) : new(Trunk.X + .121f, Top0 + .006f, Trunk.Y + .088f); /* in the camp the three stand a finger apart */
    /// <summary>Where the guest sits: a lower stump, to which the plate or the pot is carried. Its middle, its radius and the height of its top.</summary>
    public Vector2? Seat { get; init; } public const float SeatWide = .150f; public float SeatTop => Ground + .075f;
    public bool AtSeat(Vector3 p, float more = 0) => Seat is { } s && Vector2.Distance(new(p.X, p.Z), s) < SeatWide + more;
    /// <summary>The plate is in somebody's hand.</summary>
    public bool Held;
    /// <summary>The lumps that lie on it while it is carried. Everything else stays below, however near it passes.</summary>
    public HashSet<int> Riding = [];
    /// <summary>How far the plate is from where it stood at first.</summary>
    public Vector3 Moved => new(Middle.X - Home.X, Base - Top0, Middle.Y - Home.Y);
    /// <summary>The plate goes a little way, and the salt on its wood goes along.</summary>
    public void Carry(Vector3 by) { for (int n = 0; n < grains.Count; n++) if (grains[n] is { OnPlate: true } g) { g.At += by; g.To += by.Y; grains[n] = g; } Middle += new Vector2(by.X, by.Z); Base += by.Y; }
    /// <summary>Wiped and back on its stump.</summary>
    public void Return() { grains.RemoveAll(g => g.OnPlate); Held = false; Middle = Home; Base = Top0; }
    /// <summary>The plate is in use: something was laid on it.</summary>
    public bool Out { get; set; }
    public MeatDish(float board, float ground) { Trunk = new(.015f, .480f); Home = Middle = Trunk + new Vector2(-.040f, 0); Top0 = Base = board - .050f; Ground = ground; if (MeatKitchen.Hunt) { Trunk = new(0, 60); Home = Middle = MeatKitchen.HuntDish; Top0 = Base = board; } /* no stump there: the plate stands on the rock */ }

    public float Floor => Base + Thick;
    public Vector2 Half { get; private set; } = new(Edge);
    public bool LongPlate { get; private set; }
    public float Lip => LongPlate ? .056f : Rim;
    private const float Roll = .007f, Band = .016f, HollowRadius = .032f;
    private float corner, bend;
    private Vector2 core => Half - new Vector2(corner);
    private Vector2 well => Half - new Vector2(.090f);
    internal MeatJuice.Pool? Basin;
    public void SetPlatter(Vector2 middle, Vector2 half) => Resize(middle, Vector2.Max(half, new(Edge)), true);
    public void SmallPlate() => Resize(Home, new(Edge), false);
    private void Resize(Vector2 middle, Vector2 half, bool platter)
    {
        bool changed = Half != half || LongPlate != platter;
        if (!changed && Middle == middle) return;
        Vector2 shift = Middle - middle;
        Middle = middle; Half = half; LongPlate = platter;
        // Bow the sides in towards the handles. Keep the whole 70 mm
        // placement margin available, even at a corner of the flat bed.
        corner = Math.Min(.115f, .90f * Math.Min(half.X, half.Y));
        float taper = Math.Min(.030f, half.Y * .16f);
        bend = taper / ((half.Y - taper) * half.X * half.X);
        reshape |= changed;
        Basin?.Fit(this, shift);
    }
    private float Warp(float x) => 1 + bend * x * x;
    private Vector2 Bend(Vector2 d) => new(d.X, d.Y / Warp(d.X));
    private Vector2 Unbend(Vector2 d) => new(d.X, d.Y * Warp(d.X));
    private static float Inset(Vector2 d, Vector2 box, float radius) =>
        radius - Vector2.Max(Vector2.Abs(d) - box, default).Length();
    internal bool OnFlat(Vector2 at) => LongPlate
        ? Inset(at - Middle, well, HollowRadius) >= 0
        : Vector2.DistanceSquared(at, Middle) <= Level * Level;
    internal float WoodInset(Vector2 at)
    {
        var d = at - Middle;
        return LongPlate ? Inset(Unbend(d), core, corner) : Edge - d.Length();
    }
    public bool Over(Vector3 p, float more = 0)
    {
        var d = new Vector2(p.X, p.Z) - Middle;
        if (!LongPlate) return more > -Edge && d.LengthSquared() < (Edge + more) * (Edge + more);
        var q = Vector2.Abs(Unbend(d)) - core;
        float r = corner + more;
        return r > 0 ? Vector2.Max(q, default).LengthSquared() < r * r : Math.Max(q.X, q.Y) < r;
    }
    // Project an outside touch in the same coordinates as the bowed outline.
    internal Vector3 NearestRim(Vector3 outside)
    {
        var v = new Vector2(outside.X, outside.Z) - Middle;
        if (LongPlate) v = Unbend(v);
        var q = LongPlate ? Vector2.Clamp(v, -core, core) : default;
        var edge = q + Vector2.Normalize(v - q) * (LongPlate ? corner : Edge);
        edge = Middle + (LongPlate ? Bend(edge) : edge);
        return new(edge.X, Base + Lip, edge.Y);
    }
    internal Vector3 RimPoint(float turn)
    {
        Vector2 q;
        if (!LongPlate) q = new Vector2(MathF.Cos(MathF.Tau * turn), MathF.Sin(MathF.Tau * turn)) * Edge;
        else
        {
            // Space the samples evenly before bowing the sides.
            float t = 4 * (turn - MathF.Floor(turn)), arc = corner * MathF.PI * .5f;
            float s = (1 - MathF.Abs(1 - t % 2)) * (core.X + core.Y + arc);
            if (s <= core.Y) q = new(Half.X, s);
            else if (s < core.Y + arc)
            {
                float angle = (s - core.Y) / corner;
                q = core + corner * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            }
            else q = new(Math.Max(0, core.X - (s - core.Y - arc)), Half.Y);
            if (t > 1 && t < 3) q.X = -q.X;
            if (t > 2) q.Y = -q.Y;
            q = Bend(q);
        }
        return new(Middle.X + q.X, Base + Lip, Middle.Y + q.Y);
    }
    public bool OnStump(Vector3 p) => Vector2.DistanceSquared(new(p.X, p.Z), Trunk) < Stump * Stump;
    /// <summary>Height of the wood over the stump at a distance from the middle of the plate, and its slope outward.</summary>
    private static (float High, float Slope) Bowl(float r, float lip = Rim)
    {
        if (r < Level) return (Thick, 0); float wide = Edge - .008f - Level, t = (r - Level) / wide; if (t < 1) return (Thick + (lip - Thick) * t * t * (3 - 2 * t), (lip - Thick) * 6 * t * (1 - t) / wide); return r < Edge ? (lip, 0) : (0, 0);
    }
    /// <summary>The level of the wood below a point: plate or stump; and the way out of it. Null beside the stump.</summary>
    public (float High, Vector3 Way)? Top(Vector3 p)
    {
        var d = new Vector2(p.X, p.Z) - Middle;
        if (LongPlate)
        {
            float inner = Inset(d, well, HollowRadius);
            if (inner >= 0) return (Floor, Vector3.UnitY);
            float outer = Inset(Unbend(d), core, corner);
            if (outer <= 0) return Stands(p);
            var wood = Profile(d, outer, inner);
            return (Base + wood.High, wood.Way);
        }
        float r = d.Length();
        if (r < Edge)
        {
            if (r <= Level) return (Floor, Vector3.UnitY);
            var (high, slope) = Bowl(r);
            return (Base + high, Vector3.Normalize(new(-slope * d.X / r, 1, -slope * d.Y / r)));
        }
        return Stands(p);
    }
    private (float High, Vector3 Way)? Stands(Vector3 p) => OnStump(p) ? (Top0, Vector3.UnitY) : AtSeat(p) ? (SeatTop, Vector3.UnitY) : Seat is not null && AtStool(p) ? (StoolTop, Vector3.UnitY) : MeatKitchen.OnSide(new(p.X, p.Z)) ? (Ground + MeatKitchen.SideHigh, Vector3.UnitY) : MeatKitchen.OnSlab(new(p.X, p.Z), .014f) ? (Ground + MeatKitchen.SlabHigh, Vector3.UnitY) : MeatKitchen.InBox(new(p.X, p.Z), .01f) && MeatKitchen.Opened | p.Y < Ground + MeatKitchen.High ? (Ground + .006f + MeatKitchen.StrawHigh, Vector3.UnitY) : null;
    /// <summary>What a thing that does not ride on the plate can rest on: a plate in the air is no floor.</summary>
    public (float High, Vector3 Way)? Rest(Vector3 p, int piece = -1) => Held && !Riding.Contains(piece) ? Stands(p) : Top(p);

    /// <summary>The stump and the flat stone with the salt stand still; so does the plate, which waits there from the beginning.</summary>
    internal void Still(CampShape s)
    {
        Log(s, Trunk, Stump, Top0); if (Seat is { } seat) { Log(s, seat, SeatWide, SeatTop - .0045f); Log(s, Stool, StoolWide, StoolTop); Jars(s); }
        s.Stone(Heap - new Vector3(0, .003f, 0), new(.031f, .0055f, .026f), 91, 2.6f, 22);
        // Coarse salt.
        s.Smooth(20, 6, (a, b) => { float turn = -a * MathF.Tau / 20, t = b / 6f, r = .0185f * (1 - t) * (1 + .22f * Wave(turn, 2, 5)); return Heap + new Vector3(MathF.Cos(turn) * r, .0015f + .0085f * t * (2 - t) + .0012f * Wave(turn + t * 9, 6, 2), MathF.Sin(turn) * r); }, 5, new(.86f, .85f, .83f, 1), true);
        var random = new Random(8); for (int n = 0; n < 120; n++) { float a = random.NextSingle() * MathF.Tau, d = .021f * MathF.Sqrt(random.NextSingle()), t = 1 - d / .0185f; Crystal(s, Heap + new Vector3(MathF.Cos(a) * d, .0022f + .0085f * Math.Max(0, t * (2 - t)), MathF.Sin(a) * d), .0011f + .0008f * random.NextSingle(), n); }
    }
    private static float Wave(float a, float f, float shift) => MeatJuice.Patch(new Vector3(MathF.Cos(a) * f + shift, MathF.Sin(a) * f, shift), 1) - .5f;
    private void Log(CampShape s, Vector2 at, float wide, float top)
    {
        int from = s.V.Count; const int Around = 72;
        // The trunk: bark, then a sawn top with rings, darkened by weather, so that the plate stands out from it.
        s.Smooth(Around, 7, (a, b) => { float t = b / 7f, turn = -a * MathF.Tau / Around, r = wide * (1 + .10f * (1 - t) * (1 - t)) + (b == 7 ? -.004f : 0) + .012f * Wave(turn, 2.2f, 3) + (b == 7 ? .3f : 1) * .010f * Wave(turn, 9, 7 + t * .6f); return new(at.X + MathF.Cos(turn) * r, Ground - .02f + (top - Ground + .02f) * MathF.Min(1, t * 1.05f), at.Y + MathF.Sin(turn) * r); }, 1, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) { var p = s.V[n].Position; float turn = MathF.Atan2(p.Z - at.Y, p.X - at.X); s.V[n] = s.V[n] with { Uv = new(1 + .9f * Math.Clamp((p.Y - Ground) / .3f, 0, 1), (turn / MathF.Tau + .5f)) }; }
        from = s.V.Count; s.Smooth(Around, 6, (a, b) => { float turn = -a * MathF.Tau / Around, r = wide - .004f + .012f * Wave(turn, 2.2f, 3) + .003f * Wave(turn, 9, 7.6f); r *= 1 - b / 6f * .999f; return new(at.X + MathF.Cos(turn) * r, top, at.Y + MathF.Sin(turn) * r); }, 1, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) s.V[n] = s.V[n] with { Normal = Vector3.UnitY, Uv = new(1, 3) };
    }
    private const int Around = 144, Down = 44;
    private ForwardMesh? wood;
    private bool reshape;
    internal ForwardMesh Wood(string hash)
    {
        if (wood is not null && !reshape) return wood;
        // The renderer detects replacement arrays. Keep the same mesh slot and triangles.
        if (wood is null || !LongPlate)
        {
            var s = new CampShape(); Plate(s);
            wood = wood is null ? s.Mesh("plate-wood", hash) : wood with { Vertices = [.. s.V], VertexColors = [.. s.C] };
        }
        if (LongPlate) wood = Platter(wood);
        reshape = false;
        return wood;
    }

    // The bed stays level; only the walls narrow at the ends. Interpolate
    // between the two contours, including the derivative of the bow.
    private Vector2 Outward(Vector2 d)
    {
        var q = Unbend(d);
        var axis = Vector2.Normalize(q - Vector2.Clamp(q, -core, core));
        return new(axis.X + 2 * bend * d.X * d.Y * axis.Y, axis.Y * Warp(d.X));
    }
    private float Crown(Vector2 d)
    {
        float u = d.X / Half.X;
        return Lip - .004f * (1 - u * u * u * u);
    }
    private (float High, Vector3 Way) Profile(Vector2 d, float outer, float inner)
    {
        float high = Crown(d);
        var axis = Outward(d);
        if (outer < Roll)
        {
            float x = Roll - outer, h = MathF.Sqrt(Math.Max(0, Roll * Roll - x * x));
            return (high - Roll + h, Vector3.Normalize(new(axis.X * x, h, axis.Y * x)));
        }
        if (outer <= Band) return (high, Vector3.UnitY);
        if (inner >= 0) return (Thick, Vector3.UnitY);
        float width = outer - Band - inner, t = (outer - Band) / width;
        var inside = Vector2.Normalize(d - Vector2.Clamp(d, -well, well));
        var slope = Vector2.Lerp(axis, inside, t) * ((high - Thick) * 6 * t * (1 - t) / width);
        return (float.Lerp(high, Thick, t * t * (3 - 2 * t)), Vector3.Normalize(new(-slope.X, 1, -slope.Y)));
    }
    private ForwardMesh Platter(ForwardMesh plate)
    {
        var vertices = new ForwardVertex[plate.Vertices.Length];
        var colors = new Vector4[vertices.Length];
        const int quarter = Around / 4, bed = 19;
        float arc = corner * MathF.PI * .5f, count = quarter / (core.X + core.Y + arc);
        int end = Math.Clamp((int)MathF.Round(core.Y * count), 2, 13);
        int side = quarter - end - Math.Clamp((int)MathF.Round(arc * count), 6, 16);
        for (int a = 0; a <= Around; a++)
        {
            int k = a % (quarter * 2); if (k > quarter) k = quarter * 2 - k;
            Vector2 flip = new(a > quarter && a < 3 * quarter ? -1 : 1, a > 2 * quarter ? 1 : -1);
            Vector2 along, axis;
            if (k <= end) { along = new(1, k / (float)end); axis = Vector2.UnitX; }
            else if (k >= quarter - side) { along = new((quarter - k) / (float)side, 1); axis = Vector2.UnitY; }
            else
            {
                float angle = (k - end) * MathF.PI / (2 * (quarter - end - side));
                along = Vector2.One; axis = new(MathF.Cos(angle), MathF.Sin(angle));
            }
            along *= flip; axis *= flip;
            Vector2 edge = core * along + axis * corner, inside = well * along + axis * HollowRadius;
            // Close the surface along a spine, not at a point. The contact
            // shadow needs vertices along the full length of the animal.
            float span = Math.Max(0, well.X - .6f * well.Y);
            Vector2 spine = new(flip.X * span * Math.Min(1, (quarter - k) * 2f / (quarter - end + side)), 0);
            Vector2 shoulder = Bend(edge - Band * axis), outward = Vector2.Normalize(Outward(Bend(edge)));
            float turn = a % Around * MathF.Tau / Around;
            float wave = .0035f * MathF.Sin(5 * turn + 1) + .0022f * MathF.Sin(9 * turn) + .0013f * MathF.Sin(23 * turn + 2);
            float nick = MathF.Sin(37 * turn + 2 * MathF.Sin(9 * turn));
            float high = Crown(shoulder) - .001f * (1 + nick);
            for (int b = 0; b <= Down; b++)
            {
                Vector2 q;
                float y;
                Vector3 normal;
                if (b <= 1)
                {
                    q = Bend(edge - .017f * axis) * b;
                    y = 0; normal = -Vector3.UnitY;
                }
                else if (b <= 10)
                {
                    // Keep the broad lip, rounding only the outer edge.
                    float inset, wall, up;
                    if (b < 8)
                    {
                        float t = (b - 1) * MathF.PI / 8;
                        wall = MathF.Sin(t); up = -MathF.Cos(t);
                        inset = (b <= 5 ? .017f : Roll) * (1 - wall) - wave * wall;
                        y = b <= 5 ? (high - Roll) * (1 + up) : high - Roll + Roll * up;
                    }
                    else
                    {
                        float t = (b - 8) * .5f;
                        inset = float.Lerp(Roll, Band, t);
                        wall = .08f * nick * (1 - t); up = 1;
                        y = float.Lerp(high, Crown(shoulder), t);
                    }
                    q = Bend(edge - inset * axis);
                    normal = Vector3.Normalize(new(outward.X * wall, up, outward.Y * wall));
                }
                else if (b < bed)
                {
                    q = Vector2.Lerp(shoulder, inside, (b - 10f) / (bed - 10));
                    (y, normal) = Profile(q, Inset(Unbend(q), core, corner), Inset(q, well, HollowRadius));
                }
                else
                {
                    q = Vector2.Lerp(inside, spine, (b - bed) / (float)(Down - bed));
                    y = Thick; normal = Vector3.UnitY;
                }
                int i = b * (Around + 1) + a;
                vertices[i] = new(new(Home.X + q.X, Top0 + y, Home.Y + q.Y), normal, new(8.2f + .2f * q.Y, 3 * q.X));
                // R receives contact shade, GB locate the knots on any size of platter.
                colors[i] = new(1, .5f + .42f * q.Y / Half.Y, .4f + .30f * q.X / Half.X, 1);
            }
        }
        return plate with { Vertices = vertices, VertexColors = colors };
    }

    private void Plate(CampShape s)
    {
        int from = s.V.Count;
        // From under the rim outward, over it, and down into the hollow. Every stroke of the gouge left a shallow scoop; the outline is not quite round.
        Vector3 At(int a, int b)
        {
            float turn = -a * MathF.Tau / Around, oval = 1 + .020f * (MeatJuice.Patch(new Vector3(MathF.Cos(turn) * 1.4f + 5, MathF.Sin(turn) * 1.4f, 2), 1) - .5f), r, y;
            if (b < 5) { float t = b / 4f; r = float.Lerp(Edge - .022f, Edge, MathF.Sin(t * MathF.PI / 2)); y = float.Lerp(.0004f, Rim - .0025f, t * t); }
            else if (b < 9) { float t = (b - 5) / 3f * MathF.PI; r = Edge - .004f + .004f * MathF.Cos(t * .9f); y = Rim - .0025f + .0025f * MathF.Sin(t); }
            else { r = (Edge - .008f) * (1 - (b - 9f) / (Down - 9)); y = Bowl(r).High; float ring = r / .0135f, row = MathF.Floor(ring), many = MathF.Max(5, MathF.Round(row * 4.6f)), across = ring - row - .5f, along = turn / MathF.Tau * many + row * .37f; along -= MathF.Floor(along) + .5f; y += .0011f * (across * across + along * along) * Math.Clamp(r / .012f, 0, 1) - .0003f; }
            return new(Home.X + MathF.Cos(turn) * r * oval, Top0 + y, Home.Y + MathF.Sin(turn) * r * oval);
        }
        s.Smooth(Around, Down, At, 8, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++)
        {
            var p = s.V[n].Position; float turn = MathF.Atan2(p.Z - Home.Y, p.X - Home.X), r = Vector2.Distance(new(p.X, p.Z), Home); s.V[n] = s.V[n] with { Uv = new(8.2f + p.Z - Home.Y, (p.X - Home.X - .025f) * 3) }; if (r < Edge - .006f) { var way = s.V[n].Normal; float k = r > 1e-5f ? -Bowl(r).Slope / r : 0; var smooth = Vector3.Normalize(new(k * (p.X - Home.X), 1, k * (p.Z - Home.Y))); s.V[n] = s.V[n] with { Normal = Vector3.Normalize(smooth + 2.6f * (way - smooth)) }; } // low light, so that every scoop is seen
            // The edge was held in the fire to harden it.
            float scorch = Math.Clamp((r - Edge + .010f) / .008f, 0, 1) * Math.Clamp(.25f + 1.5f * (MeatJuice.Patch(new Vector3(MathF.Cos(turn) * 3, MathF.Sin(turn) * 3, 9), 1) - .35f), 0, .8f); float foot = .30f * Math.Clamp(1 - MathF.Abs(r - Level - .012f) / .016f, 0, 1); s.C[n] = new(1, 1 - .62f * scorch - foot, .9f, 1);
        }
    }

    // ---- miso and sansho beside the salt, in two small bowls ------------------------------------------------------
    public Vector3 Heap2(Season s) => s switch { Season.Miso => Miso, Season.Sansho => Sansho, _ => Heap };
    public Vector3 Miso => new(Trunk.X + .072f, Top0, Trunk.Y - .133f); public Vector3 Sansho => new(Trunk.X + .148f, Top0, Trunk.Y - .024f);
    /// <summary>What a finger at a place of the stump would take. Only the free camp has more than salt.</summary>
    public Season? Jar(Func<float, Vector3> at)
    {
        Season? best = null; float least = 1; void Try(Season s, Vector3 heap, float reach) { var p = at(heap.Y + (s == Season.Salt ? 0 : .012f)); float far = Vector2.Distance(new(p.X, p.Z), new(heap.X, heap.Z)) / reach; if (far < least) (least, best) = (far, s); }
        Try(Season.Salt, Heap, .030f); if (Seat is not null) { Try(Season.Miso, Miso, .036f); Try(Season.Sansho, Sansho, .028f); } return best;
    }
    private void Jars(CampShape s)
    {
        void Bowl2(Vector3 at, float r, float h) => MeatLarder.Turned(s, 40, [(.0001f, .0004f), (r * .50f, .0004f), (r * .56f, .0030f), (r * .84f, h * .45f), (r * .97f, h * .8f), (r, h), (r * .965f, h + .0010f), (r * .92f, h), (r * .87f, h * .75f), (r * .70f, h * .42f), (.0001f, h * .30f)], 8, (_, _, _) => Vector4.One, turn => 1 + .012f * MathF.Sin(turn * 2 + r * 900), at);
        // Miso: heaped by a spatula into a blunt peak, moist, with crushed beans in it.
        Bowl2(Miso, .031f, .017f); MeatLarder.Turned(s, 48, [.. Enumerable.Range(0, 15).Select(n => { float t = n / 14f; return (Math.Max(.0001f, .0278f * (1 - t)), .0135f + .0205f * MathF.Pow(t, 1.25f)); })], 18.24f, (b, a, _) => { float q = MeatJuice.Patch(new Vector3(MathF.Cos(a * MathF.Tau) * (1 - b) * 9, b * 9, MathF.Sin(a * MathF.Tau) * (1 - b) * 9), 1); return new(Vector3.Lerp(new(.082f, .0205f, .0080f), new(.165f, .046f, .0165f), Math.Clamp(q * 1.7f - .35f, 0, 1)), 1); }, turn => 1 + .012f * MathF.Sin(turn * 7) + .10f * Wave(turn, 5, 3), Miso);
        // Ground sansho: dull green with brown husk in it.
        Bowl2(Sansho, .023f, .013f); MeatLarder.Turned(s, 32, [.. Enumerable.Range(0, 9).Select(n => { float t = n / 8f; return (Math.Max(.0001f, .0205f * (1 - t)), .0102f + .0046f * t * (2 - t)); })], 18.47f, (b, a, _) => new(Leafy((int)(a * 32) * 7 + (int)(b * 8) * 13, 0), 1), null, Sansho);
        var random = new Random(4); for (int n = 0; n < 130; n++) { float a = random.NextSingle() * MathF.Tau, t = MathF.Sqrt(random.NextSingle()); Bit(s, Sansho + new Vector3(MathF.Cos(a) * .0195f * t, .0106f + .0046f * (1 - t * t), MathF.Sin(a) * .0195f * t), .0007f + .0009f * random.NextSingle(), n, new(Leafy(n, 0), 1), 18.47f); }
    }
    private static Vector3 Leafy(int seed, float faint) { float q = (seed * 7919 % 97) / 97f; var c = q > .74f ? new Vector3(.100f, .060f, .022f) : Vector3.Lerp(new(.088f, .112f, .022f), new(.165f, .188f, .044f), q); return Vector3.Lerp(c, new(.062f, .040f, .016f), faint * .85f); }

    // ---- salt ------------------------------------------------------------------------------------------------------
    private struct Grain { public bool OnPlate; public Season Of; public float Faint; /* how much of its scent the heat took */ public MeatLarder.Thing? On, Or; public ForwardMesh? Mesh; public int Vertex; public Vector3 Spot; public Vector3 At, Rest, Normal; public int Anchor; public float Speed, To, Size; public int Seed; }
    private const int Most = 420; private readonly List<Grain> grains = []; private readonly Random random = new(31);
    /// <summary>Grains that lie on meat; all that were strewn.</summary>
    public int OnMeat { get; private set; } public int Strewn => grains.Count; public int Lying(Season s) => grains.Count(g => g.Of == s && (g.Anchor >= 0 || g.On is not null)); private static int Room(Season s) => s switch { Season.Miso => 260, Season.Sansho => 420, _ => Most };
    /// <summary>Grams that one drawn grain stands for: a few of the real, finer ones.</summary>
    public const float Pinch = .015f;
    /// <summary>Grams of something on these grains of meat; of sansho what the heat left of its scent.</summary>
    internal float On(HashSet<int> meat, Season s) { float n = 0; foreach (var g in grains) if (g.Of == s && g.Anchor >= 0 && meat.Contains(g.Anchor)) n += 1 - g.Faint; return n * MeatPantry.Grams(s); }
    internal float SaltOn(HashSet<int> meat) => On(meat, Season.Salt) + On(meat, Season.Miso) * MeatPantry.MisoSalt;
    /// <summary>One grain begins to fall above a point. Anchor: the grain of meat there and the open side it lies on, or -1 for wood.</summary>
    internal bool Strew(Vector3 point, int anchor, Vector3 rest, Vector3 normal, Season of = Season.Salt, MeatLarder.Thing? on = null)
    {
        int room = Room(of), many = 0; foreach (var g in grains) if (g.Of == of) many++; if (many >= room && grains.FindIndex(g => g.Of == of && g.Anchor < 0 && g.On is null) is >= 0 and var old) { grains.RemoveAt(old); many--; } /* what lies on the wood makes room */ if (many >= room) return false;
        // Miso is dabbed on; the others are let fall.
        float high = of == Season.Miso ? .010f : .055f + .02f * random.NextSingle(), size = .0008f + .0007f * random.NextSingle(); if (of == Season.Miso) size = .0050f + .0022f * random.NextSingle(); grains.Add(new() { Of = of, OnPlate = anchor == -1 && Over(point), On = on, Vertex = -1, Spot = point, At = point + new Vector3(0, high, 0), Rest = rest, Normal = normal, Anchor = anchor, To = point.Y, Size = size, Seed = random.Next(1000) }); return true;
    }
    /// <summary>A mushroom was cut in two: what lay on it lies on the nearer half.</summary>
    internal void Halved(MeatLarder.Thing whole, MeatLarder.Thing left, MeatLarder.Thing right) { for (int n = 0; n < grains.Count; n++) if (grains[n] is var g && g.On == whole) grains[n] = g with { On = left, Or = right, Mesh = null, Vertex = -1 }; }
    private static (int Vertex, float Far) Nearest(ForwardMesh mesh, Vector3 at) { int best = 0; float least = float.MaxValue; for (int i = 0; i < mesh.Vertices.Length; i++) { float far = Vector3.DistanceSquared(mesh.Vertices[i].Position, at); if (far < least) (least, best) = (far, i); } return (best, least); }
    internal void Step(MeatSoft soft, float dt, MeatHeat? heat = null, MeatLarder? larder = null)  // anchor -2: what falls there melts
    {
        OnMeat = 0; for (int n = grains.Count - 1; n >= 0; n--)
        {
            var g = grains[n]; if (g.Speed >= 0) { g.Speed += 9.81f * dt; g.At.Y -= g.Speed * dt; if (g.At.Y <= g.To) { g.At.Y = g.To; g.Speed = -1; if (g.Anchor == -2 && g.On is null) { grains.RemoveAt(n); continue; } if (g is { Of: Season.Miso, Anchor: >= 0 }) heat?.Spread(g.Anchor); } }
            if (g.Speed < 0 && g.Anchor >= 0)
            {
                int piece = soft.PieceOf(g.Anchor); if (piece < 0 || soft.Carry(g.Anchor, g.Rest, g.Normal) is not { } now) { grains.RemoveAt(n); continue; }
                // Water washes miso and sansho off.
                if (g.Of != Season.Salt && larder is { Water: > .004f } && larder.Potted.Contains(piece) && now.At.Y < larder.Surface) { larder.Take(g.Of, MeatPantry.Grams(g.Of) * (1 - g.Faint)); grains.RemoveAt(n); continue; }
                g.At = now.At + (g.Of == Season.Miso ? default : now.Way * g.Size * .45f); g.Spot = now.Way; if (g.Of == Season.Salt) OnMeat++; if (g.Of == Season.Sansho && heat is not null && larder is not { Waits: true }) g.Faint = Math.Min(1, g.Faint + Math.Clamp((heat.Temperature[g.Anchor] - 70) / 30, 0, 1) * dt / 35);
            }
            else if (g.Speed < 0 && g.On is { } on)
            {
                if (g.Or is { } or) { if (on.Drawn is not { } a || or.Drawn is not { } b) continue; if (Off(b) < Off(a)) g.On = on = or; g.Or = null; float Off((ForwardMesh Mesh, Matrix4x4 World) d) => Matrix4x4.Invert(d.World, out var back) ? Nearest(d.Mesh, Vector3.Transform(g.At, back)).Far : 9; }
                if (larder is null || on.Eaten >= 0 || !larder.Things.Contains(on) || larder.Inside(on) && on.Wet) { grains.RemoveAt(n); continue; } if (on.Drawn is not { } drawn) continue;
                if (g.Mesh != drawn.Mesh) { if (g.Mesh is null) { if (!Matrix4x4.Invert(drawn.World, out var back)) continue; g.Spot = Vector3.Transform(g.At, back); } else if (g.Vertex >= 0) g.Spot = g.Mesh.Vertices[g.Vertex].Position; (g.Mesh, g.Vertex) = (drawn.Mesh, Nearest(drawn.Mesh, g.Spot).Vertex); }
                var v = drawn.Mesh.Vertices[g.Vertex]; g.Normal = Vector3.Normalize(Vector3.TransformNormal(v.Normal, drawn.World)); g.At = Vector3.Transform(v.Position, drawn.World) + (g.Of == Season.Miso ? default : g.Normal * g.Size * .45f); if (g.Of == Season.Sansho) g.Faint = Math.Min(1, g.Faint + on.Heat * dt / 35);
            }
            grains[n] = g;
        }
    }
    private static void Crystal(CampShape s, Vector3 at, float size, int seed) => Bit(s, at, size, seed, new(.95f, .94f, .92f, 1), 5);
    private static void Bit(CampShape s, Vector3 at, float size, int seed, Vector4 colour, float kind)
    {
        var turn = Quaternion.CreateFromYawPitchRoll(seed * 1.7f, seed * 2.9f, seed * .7f); float h = size / 2; Span<Vector3> c = stackalloc Vector3[8]; for (int n = 0; n < 8; n++) c[n] = at + Vector3.Transform(new Vector3((n & 1) * 2 - 1, (n >> 1 & 1) * 2 - 1, (n >> 2) * 2 - 1) * h, turn);
        foreach (var (a, b, d, e) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) }) s.Face(kind, colour, c[a], c[b], c[d], c[e]);
    }
    /// <summary>A dab of miso, pressed flat by a finger: moist and grainy, then baked to a dark lacquer, at last black.</summary>
    private static void Dab(CampShape s, Vector3 at, Vector3 up, float size, int seed, float brown)
    {
        var u = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < .8f ? Vector3.UnitX : Vector3.UnitZ)); var w = Vector3.Cross(u, up); float Lump(float a) => 1 + .22f * MathF.Sin(a * 2 + seed) + .13f * MathF.Sin(a * 3 + seed * 2.7f); int from = s.V.Count;
        s.Smooth(10, 4, (a, b) => { float turn = -a * MathF.Tau / 10, t = b / 4f, r = size * Lump(turn) * (1 - t * .999f), high = b == 0 ? -.0009f : .00115f * MathF.Pow(t, .6f) * (1 + .30f * MathF.Sin(a * 2.1f + seed + b * 1.7f) * (1 - t)); return at + u * (MathF.Cos(turn) * r) + w * (MathF.Sin(turn) * r) + up * high; }, 18 + .5f * (brown < .9f ? .36f - .10f * brown : .30f + .3f * Math.Min(1, brown - .9f)), Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) { float q = ((n * 31 + seed * 17) % 53) / 53f, b = brown * (.75f + .5f * q); var c = Vector3.Lerp(new(.112f, .032f, .0090f), new(.205f, .070f, .0185f), q); c = Vector3.Lerp(c, new(.036f, .0085f, .0032f), Math.Clamp(b / .8f, 0, 1)); s.C[n] = new(Vector3.Lerp(c, new(.0075f, .006f, .005f), Math.Clamp((b - 1.2f) / 1.2f, 0, 1)), 1); }
    }
    /// <summary>The little wooden spoon in which salt, miso or sansho is carried, a little above the finger. Shake: the tick while it is being emptied, else -1.</summary>
    public (Season Of, Vector3 At, int Shake)? Spoon;
    private static void Spooned(CampShape s, Season of, Vector3 at, int shake)
    {
        if (shake >= 0) at += new Vector3(MathF.Sin(shake * .9f) * .0022f, 0, MathF.Cos(shake * .7f) * .0012f); const float r = .0165f; var tint = new Vector4(1, 1, 1, 1);
        MeatLarder.Turned(s, 28, [(.0001f, -.0055f), (r * .55f, -.0048f), (r * .88f, -.0018f), (r, .0022f), (r * .93f, .0026f), (r * .80f, -.0002f), (.0001f, -.0022f)], 8, (_, _, _) => tint, turn => 1 + .12f * MathF.Cos(turn * 2), at);
        s.Rod(at + new Vector3(r * .85f, .0016f, -r * .30f), at + new Vector3(.082f, .016f, -.040f), .0034f, 10, 8, .12f, 5, 3, new Vector3(0, -.003f, 0), .15f);
        if (of == Season.Miso) for (int n = 0; n < 5; n++) Dab(s, at + new Vector3(MathF.Cos(n * 2.4f) * .0045f, .0012f + n * .0011f, MathF.Sin(n * 2.4f) * .0045f), Vector3.UnitY, .0095f - n * .0010f, n, 0);
        else for (int n = 0; n < 130; n++) { float a = n * 2.39996f, t = MathF.Sqrt(n / 130f), size = .0010f + .0007f * (n * 37 % 11 / 11f); var q = at + new Vector3(MathF.Cos(a) * r * .84f * t, .0046f - .0042f * t * t, MathF.Sin(a) * r * .84f * t); if (of == Season.Salt) Crystal(s, q, size, n); else Bit(s, q, size, n, new(Leafy(n, 0), 1), 18.47f); }
    }
    /// <summary>For measuring what the grains cost.</summary>
    internal bool Hidden;
    internal ForwardMesh? Strewing(string hash, MeatHeat heat)
    {
        if (grains.Count == 0 && Spoon is null || Hidden) return null; var s = new CampShape(); if (Spoon is { } spoon) Spooned(s, spoon.Of, spoon.At, spoon.Shake); foreach (var g in grains) if (g.Of == Season.Salt) Crystal(s, g.At, g.Size, g.Seed); else if (g.Of == Season.Sansho) Bit(s, g.At, g.Size, g.Seed, new(Leafy(g.Seed, g.Faint), 1), 18.45f); else Dab(s, g.At, g.Speed >= 0 ? Vector3.UnitY : g.On is not null ? g.Normal : g.Anchor >= 0 ? g.Spot : Vector3.UnitY, g.Size, g.Seed, g.Anchor >= 0 ? heat.Brown[g.Anchor] : 1.5f * (g.On?.Brown ?? 0)); return s.Mesh("salt", hash); }
}
