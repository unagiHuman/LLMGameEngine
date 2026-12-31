using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The wider kitchen: at the left the wooden box a friend left there, with his letter; at the right a hearth of field stones that carries a flat stone to fry on.
/// Fish and greens are taken out of the box, the flat stone cooks; the ribs in the hide and the hanging leg are so far only shapes to look at. Made after photographs of a rack of lamb seen from its ribs, of yamame, and of the leaves of Allium victorialis.
/// </summary>
internal sealed partial class MeatKitchen(MeatFire fire)
{
    /// <summary>Shown only when asked for, until it can be played with.</summary>
    public static bool On;
    /// <summary>What this box brings: 0 ribs, a fish and greens; 1 a hind leg.</summary>
    public static int Haul;
    public static readonly Vector2 Box = new(-.575f, .000f), Hearth = new(1.020f, .020f), Tree = new(-1.420f, -.230f), Guest = new(1.690f, .215f), Side = new(1.372f, .285f); public const float Wide = .205f, Deep = .140f, High = .120f, SlabX = .165f, SlabZ = .125f, SlabHigh = .118f;
    /// <summary>The five places from left to right, and where one looks from when one works there. No place is seen from farther away than the kitchen is now.</summary>
    public static readonly (string Name, float X, float Yaw, float Pitch, float Distance, Vector3 Target)[] Places = [("解体の木", -1.20f, .08f, .62f, 1.20f, new(-1.180f, .010f, .060f)), ("木箱", -.32f, .08f, .86f, 1.27f, new(-.330f, -.10f, .200f)), ("焚き火", .15f, .08f, .86f, 1.27f, new(.15f, -.10f, .230f)), ("かまど", .98f, .08f, .86f, 1.27f, new(.960f, -.10f, .120f)), ("お客の席", 1.56f, .08f, .86f, 1.27f, new(1.560f, -.10f, .180f))];
    /// <summary>How far one can reach, and what stands on the ground there with nothing to be laid on it yet: the box with its lid, the hearth with its wood, the hanging piece.</summary>
    public static readonly Vector2 From = new(-1.55f, -.33f), To = new(1.88f, .74f); public const float SideWide = .114f, SideHigh = .070f;
    private static readonly (Vector2 Low, Vector2 High, string Words)[] Solid = [(new(-.800f, -.210f), new(-.345f, .170f), ""), (new(.790f, -.420f), new(1.235f, .235f), "火の上の焼き石に、食材や鍋を置ける"), (new(-1.65f, -.40f), new(-.925f, .150f), "吊るした鹿は、まだ触れない")];
    /// <summary>The flat stone: half its length and breadth that are level, and whether a point is above it.</summary>
    public static readonly Vector2 Slab = new(SlabX * .86f, SlabZ * .84f);
    public static bool OnSlab(Vector2 p, float room = 0) => On && MathF.Abs(p.X - Hearth.X) < Slab.X + room && MathF.Abs(p.Y - Hearth.Y) < Slab.Y + room;
    /// <summary>The box: its lid, 0 shut, 1 open; how many have come; and the straw beside the ribs, where things lie.</summary>
    public static float Lid; public static bool Keep; public static bool Opened; public static int Boxes; public static readonly Vector2 StrawAt = new(Box.X + .098f, Box.Y), StrawHalf = new(.094f, .118f); public const float StrawHigh = .038f; public static readonly Vector2 RackAt = new(Box.X - .085f, Box.Y);
    public static bool InBox(Vector2 p, float room = 0) => On && MathF.Abs(p.X - StrawAt.X) < StrawHalf.X + room && MathF.Abs(p.Y - StrawAt.Y) < StrawHalf.Y + room;
    public static bool OverBox(Vector2 p) => On && MathF.Abs(p.X - Box.X) < Wide && MathF.Abs(p.Y - Box.Y) < Deep;
    /// <summary>The nearest place to that one where a thing of that size can be set down.</summary>
    public static Vector2 Reach(Vector2 p, float wide = .02f)
    {
        if (wide < .06f && OnSlab(p, .02f)) return Hearth + Vector2.Clamp(p - Hearth, -Slab + new Vector2(wide), Slab - new Vector2(wide)); if (wide < .06f && Opened && OverBox(p)) return StrawAt + Vector2.Clamp(p - StrawAt, -StrawHalf + new Vector2(wide), StrawHalf - new Vector2(wide));
        for (int turn = 0; turn < 3; turn++)
        {
            p = Vector2.Clamp(p, From, To); bool moved = false;
            foreach (var (low0, high0, _) in Solid)
            {
                Vector2 low = low0 - new Vector2(wide), high = high0 + new Vector2(wide); if (p.X <= low.X || p.X >= high.X || p.Y <= low.Y || p.Y >= high.Y) continue;
                float left = low.X > From.X ? p.X - low.X : 9, right = high.X - p.X, front = high.Y - p.Y, least = Math.Min(front, Math.Min(left, right)); p = least == front ? p with { Y = high.Y } : least == left ? p with { X = low.X } : p with { X = high.X }; moved = true;
            }
            if (!moved) break;
        }
        return p;
    }
    public static bool Blocked(Vector2 p, float wide) => Solid.Any(s => p.X > s.Low.X - wide && p.X < s.High.X + wide && p.Y > s.Low.Y - wide && p.Y < s.High.Y + wide);
    internal static string[] Less = [];
    public static bool OnSide(Vector2 p) => On && Vector2.DistanceSquared(p, Side) < SideWide * SideWide;
    /// <summary>What to say when one of them is pressed.</summary>
    public static string? Told(Vector2 p) => Solid.Where(s => s.Words.Length > 0).Where(s => p.X > s.Low.X && p.X < s.High.X && p.Y > s.Low.Y && p.Y < s.High.Y).Select(s => s.Words).FirstOrDefault();
    public static int Here(float x) => Enumerable.Range(0, Places.Length).MinBy(n => MathF.Abs(Places[n].X - x));
    public static bool Taken(float x, float z) => Vector2.Distance(new(x, z), Tree) < .20f || Vector2.Distance(new(x, z), Side) < .135f || Vector2.Distance(new(x, z), new(-1.10f, .06f)) < .17f || MathF.Abs(x - Box.X) < Wide + .03f && MathF.Abs(z - Box.Y) < Deep + .03f || Vector2.Distance(new(x, z), Hearth) < .19f;
    private readonly float ground = fire.Ground; private (Lazy<ForwardMesh> Mesh, float X, float Half, int Haul, string At)[]? made; private readonly Random r = new(17);
    private float R(float a, float b) => a + (b - a) * r.NextSingle(); private static float Spot(Vector3 p) => MeatJuice.Patch(p, 1);
    private static Vector3 Mix(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, Math.Clamp(t, 0, 1)); private static float Gloss(float rough) => 18 + .5f * Math.Clamp(rough, .13f, .94f);

    /// <summary>A sheet of points with colours; Out tells which way is outside.</summary>
    private static void Skin(CampShape s, int across, int down, Func<int, int, Vector3> at, float kind, Func<int, int, Vector3, Vector3> colour, bool closed, Func<Vector3, Vector3> way)
    {
        Vector3 a0 = at(across / 2, down / 2), n0 = Vector3.Cross(at(across / 2 + 1, down / 2) - a0, at(across / 2 + 1, down / 2 + 1) - a0); bool turn = Vector3.Dot(n0, way(a0)) < 0; int from = s.V.Count; int Side(int a) => turn ? across - a : a;
        s.Smooth(across, down, (a, b) => at(Side(a) % (closed ? across : across + 1), b), kind, Vector4.One, closed);
        for (int n = from; n < s.V.Count; n++) { int a = Side((n - from) % (across + 1)), b = (n - from) / (across + 1); s.C[n] = new(Vector3.Clamp(colour(closed ? a % across : a, b, s.V[n].Position), new(.004f), new(.94f)), 1); }
    }
    /// <summary>A thin leaf or fin with two sides.</summary>
    private static void Leaf(CampShape s, int across, int down, Func<int, int, Vector3> at, float kind, Func<int, int, Vector3> colour, Vector3 up)
    {
        foreach (int side in new[] { 1, -1 }) { int from = s.V.Count; Skin(s, across, down, at, kind, (a, b, _) => colour(a, b), false, _ => up * side); for (int n = from; n < s.V.Count; n++) s.V[n] = s.V[n] with { Position = s.V[n].Position + s.V[n].Normal * .0002f }; }
    }
    /// <summary>A board: its middle, the half of its length, breadth and thickness as arrows. The grain runs along the first.</summary>
    private void Plank(CampShape s, Vector3 m, Vector3 l, Vector3 b, Vector3 t)
    {
        float lot = r.Next(1, 90) * .37f, side = R(-.10f, .10f); foreach (var (u, w, n, one) in new[] { (l, b, t, true), (l, -b, -t, true), (l, -t, b, false), (l, t, -b, false), (b, t, l, false), (b, -t, -l, false) })
        {
            uint k = (uint)s.V.Count; var way = Vector3.Normalize(n); foreach (var (x, y) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) }) { var p = n + u * x * .997f + w * y * .985f; float along = Vector3.Dot(p, Vector3.Normalize(l)), beside = Vector3.Dot(p, Vector3.Normalize(b)) + (one ? 0 : Vector3.Dot(p, Vector3.Normalize(t))); s.V.Add(new(m + p, way, new(8.24f + Math.Clamp(beside + side, -.2f, .25f), 3 * (along + lot)))); s.C.Add(new(1, 1, .9f, 1)); }
            bool front = Vector3.Dot(Vector3.Cross(u, w), way) > 0; s.I.AddRange(front ? [k, k + 1, k + 2, k, k + 2, k + 3] : [k, k + 2, k + 1, k, k + 3, k + 2]);
        }
    }
    private void Nail(CampShape s, Vector3 at, Vector3 way) { int f = s.V.Count; Skin(s, 14, 4, (a, b) => { float t = a * MathF.Tau / 14, o = .0021f * MathF.Sin(b / 4f * MathF.PI / 2); var u = Vector3.UnitY; var w = Vector3.Cross(way, u); return at + way * (.0008f * MathF.Cos(b / 4f * MathF.PI / 2)) + (u * MathF.Cos(t) + w * MathF.Sin(t)) * o; }, Gloss(.6f), (_, _, _) => default, true, _ => way); for (int n = f; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(Gloss(.6f), 0) }; s.C[n] = new(.07f, .055f, .045f, 1); } }

    private void Crate(CampShape s)
    {
        var c = new Vector3(Box.X, ground + .006f, Box.Y); Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ; const float thick = .0055f;
        for (int n = 0; n < 4; n++) Plank(s, c + new Vector3(0, .008f, (n - 1.5f) * Deep / 2), X * (Wide - .008f), Z * (Deep / 4 - .0012f), Y * .004f);
        foreach (int side in new[] { -1, 1 })
        {
            for (int n = 0; n < 2; n++) { float half = High / 4 - .0014f, y = High / 4 * (2 * n + 1); Plank(s, c + new Vector3(R(-.002f, .002f), y, side * Deep), X * (Wide + .004f + R(-.002f, .002f)), Y * half, Z * thick); Plank(s, c + new Vector3(side * (Wide - .005f), y, R(-.001f, .001f)), Z * (Deep - thick), Y * half, X * thick); foreach (int e in new[] { -1, 1 }) foreach (float d in new[] { -.5f, .5f }) Nail(s, c + new Vector3(e * (Wide - .010f), y + d * half, side * (Deep + thick)), Z * side); }
            foreach (int e in new[] { -1, 1 }) Plank(s, c + new Vector3(e * (Wide - .021f), High / 2, side * (Deep - thick - .009f)), Y * (High / 2 - .002f), X * .009f, Z * .009f);
            // A rope handle on each short side.
            int from = s.V.Count; s.Smooth(10, 40, (a, b) => { float t = b / 40f, q = MathF.PI * t; var p = c + new Vector3(side * (Wide + .002f + .018f * MathF.Sin(q)), High * .70f - .030f * MathF.Sin(q), (t - .5f) * .105f); float w = a * MathF.Tau / 10 * -side; return p + (Y * MathF.Cos(w) + X * MathF.Sin(w)) * (.0042f + .0007f * MathF.Sin(a * 1.9f + b * 1.3f)); }, Gloss(.92f), Vector4.One, true);
            for (int n = from; n < s.V.Count; n++) { int a = (n - from) % 11, b = (n - from) / 11; s.C[n] = new(Mix(new(.17f, .115f, .060f), new(.42f, .32f, .19f), .5f + .5f * MathF.Sin(a * 1.9f + b * 1.3f)), 1); }
        }
    }
    /// <summary>The lid: five boards and two cleats. Local: the edge it turns on is the x axis, it lies towards +z, its inner side down.</summary>
    private void Cover(CampShape s)
    {
        Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ; const float whole = 2 * Deep + .018f; for (int n = 0; n < 5; n++) Plank(s, new(R(-.002f, .002f), .0055f, (n + .5f) * whole / 5), X * (Wide + .006f + R(-.003f, .003f)), Z * (whole / 10 - .0010f), Y * .0050f);
        foreach (int e in new[] { -1, 1 }) { Plank(s, new(e * .110f, -.0045f, whole / 2), Z * (whole / 2 - .022f), X * .013f, Y * .0045f); for (int n = 0; n < 5; n++) Nail(s, new(e * .110f, .0105f, (n + .5f) * whole / 5), Y); }
    }
    /// <summary>Where the lid is now. Open it leans back a little beyond upright.</summary>
    public (ForwardMesh Mesh, Matrix4x4 World) Lidded(string hash) { if (cover is null) { var s = new CampShape(); Cover(s); cover = s.Mesh("kitchen-lid", hash); } float t = Lid * Lid * (3 - 2 * Lid); return (cover, Matrix4x4.CreateRotationX(-t * 1.95f) * Matrix4x4.CreateTranslation(Box.X, ground + .006f + High + .010f, Box.Y - Deep - .009f)); }
    private ForwardMesh? cover;
    /// <summary>Straw, and on it long leaves of bamboo grass.</summary>
    private void Straw(CampShape s)
    {
        var c = new Vector3(Box.X, ground + .006f, Box.Y);
        for (int n = 0; n < 900; n++) { float a = r.NextSingle() * MathF.Tau, l = R(.02f, .055f), x = R(-Wide + .035f, Wide - .035f), z = R(-Deep + .030f, Deep - .030f), y = R(.018f, .040f); var o = new Vector3(MathF.Cos(a), R(-.12f, .12f), MathF.Sin(a)) * l; o.X = Math.Clamp(o.X, -Wide + .02f - x, Wide - .02f - x); o.Z = Math.Clamp(o.Z, -Deep + .015f - z, Deep - .015f - z); s.Rod(c + new Vector3(x, y, z) - o * .4f, c + new Vector3(x, y, z) + o * .6f, R(.0006f, .0012f), 4, 5, 0, 3, n, new(0, R(0, .010f), 0), .2f, new(Mix(new(.30f, .21f, .085f), new(.56f, .43f, .21f), r.NextSingle()), 1)); }
        for (int n = 0; n < 11; n++)
        {
            float turn = R(-.45f, .45f) + (n % 2) * MathF.PI, l = R(.15f, .19f), wide = R(.015f, .020f), lift = R(.002f, .012f); var u = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var w = new Vector3(-u.Z, 0, u.X); var at = c + new Vector3(.095f + R(-.03f, .02f), .040f + n * .0009f, -.060f + n * .0105f) - u * l / 2; float shade = R(.7f, 1.15f);
            Leaf(s, 8, 22, (a, b) => { float t = b / 22f, q = a / 4f - 1; return at + u * (l * t) + w * (q * wide * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * MathF.Pow(t, .7f))), .75f)) + Vector3.UnitY * (lift * MathF.Sin(t * 3) + .0025f * q * q); }, Gloss(.5f), (a, b) => (a == 4 ? new Vector3(.36f, .43f, .17f) : a % 2 == 0 ? new(.085f, .200f, .045f) : new(.115f, .245f, .060f)) * shade, Vector3.UnitY);
        }
    }

    // ---- hide: leather with a white inner side, and short hair that lies one way ----
    private const float Hide = .0026f;
    /// <summary>A point of the leather's inner side and the way out of it. Turn: the sign that makes that way point outside.</summary>
    private static (Vector3 P, Vector3 N, Vector3 U, Vector3 W) Sheet(Func<float, float, Vector3> at, float turn, float u, float v)
    {
        const float e = .004f; var p = at(u, v); var a = at(Math.Min(1, u + e), v) - at(Math.Max(0, u - e), v); var b = at(u, Math.Min(1, v + e)) - at(u, Math.Max(0, v - e)); var n = Vector3.Cross(a, b) * turn; return (p, n.LengthSquared() > 1e-18f ? Vector3.Normalize(n) : Vector3.UnitY, a / (2 * e), b / (2 * e));
    }
    /// <summary>The leather itself: outside dark below the hair, inside milky and pink, and a pale cut edge.</summary>
    private static void Leather(CampShape s, int across, int down, Func<float, float, Vector3> at, float turn, bool round)
    {
        Vector3 Top(int a, int b) { var o = Sheet(at, turn, a / (float)across, b / (float)down); return o.P + o.N * Hide; } Vector3 Low(int a, int b) => at(a / (float)across, b / (float)down); var mid = Sheet(at, turn, across / 2 / (float)across, down / 2 / (float)down).N;
        Vector3 Milk(Vector3 p) { float cloud = Spot(p * 70), web = Spot(p * 230 + new Vector3(9)); var c = Mix(new(.62f, .515f, .440f), new(.52f, .300f, .250f), (cloud - .45f) * 2.2f); return Mix(c, new(.30f, .035f, .030f), .7f * Math.Clamp((Spot(p * 110 + new Vector3(4, 0, 7)) - .72f) * 7, 0, 1)) * (.86f + .28f * web); }
        Skin(s, across, down, Top, Gloss(.85f), (_, _, _) => new(.060f, .036f, .021f), round, _ => mid); Skin(s, across, down, Low, Gloss(.30f), (_, _, p) => Milk(p), round, _ => -mid);
        Vector3 Rim(int k) => new Vector3(.56f, .425f, .340f) * (k == 0 ? 1 : .72f);
        foreach (int b in new[] { 0, down }) Leaf(s, across, 1, (a, k) => k == 0 ? Low(a, b) : Top(a, b), Gloss(.40f), (_, k) => Rim(k), new(.3f, .5f, .8f)); if (!round) foreach (int a in new[] { 0, across }) Leaf(s, down, 1, (b, k) => k == 0 ? Low(a, b) : Top(a, b), Gloss(.40f), (_, k) => Rim(k), new(.3f, .5f, .8f));
    }
    /// <summary>One lot of hair. Lie: which way it lies, in the two directions of the sheet, metres. Look: how dark the coat is there, and whether a pale spot covers it.</summary>
    private void Hair(CampShape s, int many, Func<float, float, Vector3> at, float turn, Vector2 lie, Func<float, float, (float Dark, float Pale)> look, float length, Func<Vector3, bool>? shown = null, Func<float, float, bool>? there = null, float coarse = 1)
    {
        for (int n = 0, tries = 0; n < many && tries < many * 6; tries++)
        {
            float u = r.NextSingle(), v = r.NextSingle(); if (there is not null && !there(u, v)) continue; var (p, up, du, dv) = Sheet(at, turn, u, v); if (shown is not null && !shown(p)) continue; n++; du = Vector3.Normalize(du); dv = Vector3.Normalize(dv); float swirl = Spot(p * 30) - .5f;
            var way = du * (lie.X + .5f * swirl + R(-.16f, .16f)) + dv * (lie.Y + R(-.16f, .16f)); way = Vector3.Normalize(Vector3.Normalize(way) + up * R(.10f, .34f)); var wide = Vector3.Normalize(Vector3.Cross(up, way)) * (R(.00036f, .00070f) * coarse); var root = p + up * (Hide * .8f); var tip = root + way * (length * R(.65f, 1.3f));
            var (dark, pale) = look(u, v); var c = Mix(new(.270f, .150f, .078f), new(.090f, .052f, .030f), dark + .5f * (Spot(p * 42 + new Vector3(3)) - .5f)); c = Mix(c, new(.62f, .52f, .40f), pale); c *= R(.55f, 1.30f); if (pale < .3f && r.NextSingle() < .16f) c = new(.030f, .020f, .014f); var shine = Vector3.Normalize(up - way * .25f + Vector3.Normalize(wide) * R(-.45f, .45f)); float kind = Gloss(.62f); uint k = (uint)s.V.Count;
            s.V.Add(new(root - wide, shine, new(kind, 0))); s.V.Add(new(tip, shine, new(kind, 0))); s.V.Add(new(root + wide, shine, new(kind, 0))); var foot = new Vector4(Vector3.Clamp(c * .42f, new(.004f), new(.94f)), 1); s.C.Add(foot); s.C.Add(new(Vector3.Clamp(c, new(.004f), new(.94f)), 1)); s.C.Add(foot);
            s.I.AddRange(Vector3.Dot(Vector3.Cross(tip - root + wide, 2 * wide), up) > 0 ? [k, k + 1, k + 2] : [k, k + 2, k + 1]);
        }
    }
    /// <summary>The faint pale spots of a sika deer, about 3 cm apart.</summary>
    private static float Dot(float x, float y)
    {
        const float cell = .034f; float best = 0; int i = (int)MathF.Floor(x / cell), j = (int)MathF.Floor(y / cell); for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) { float h1 = Rough(i + a, j + b, 1), h2 = Rough(i + a, j + b, 2), h3 = Rough(i + a, j + b, 3); if (h3 < .30f) continue; float dx = x - (i + a + .25f + .5f * h1) * cell, dy = y - (j + b + .25f + .5f * h2) * cell; best = Math.Max(best, Math.Clamp(1.7f - MathF.Sqrt(MathF.Pow(dx / .0062f, 2) + MathF.Pow(dy / .0040f, 2)), 0, 1)); } return .80f * best;
        static float Rough(int a, int b, int c) { uint h = (uint)(a * 73856093 ^ b * 19349663 ^ c * 83492791); h = (h ^ h >> 13) * 1274126177u; return ((h ^ h >> 16) & 0xffff) / 65536f; }
    }

    // ---- the hind leg in its hide ----
    private const int Round = 120, Long = 130; private Vector3[,]? leg;
    private static readonly float Hock = -.166f, Hip = .150f;
    /// <summary>The outside of the leg of the butchery scene, slice by slice from the hock to the sawn hip.</summary>
    private Vector3 Leg(float u, float v)
    {
        if (leg is null)
        {
            var far = new float[Round, Long + 1]; Vector3 Core(float x) => x > -.066f ? Vector3.Lerp(new(0, .008f, .012f), new(0, .001f, .006f), (x + .066f) / .216f) : Vector3.Lerp(new(0, .008f, .012f), new(0, .002f, .002f), (-.066f - x) / .100f);
            Vector3 Ray(int a, int b, float d) { float x = float.Lerp(Hock, Hip, b / (float)Long), w = a * MathF.Tau / Round; var o = Core(x); float y = o.Y + MathF.Cos(w) * d, z = o.Z + MathF.Sin(w) * d; return new(x - .10f * z * Math.Clamp(x / Hip, 0, 1), y, z); }
            Parallel.For(0, Long + 1, b => { for (int a = 0; a < Round; a++) { float d = .120f; while (d > .004f && MeatLeg.Outer(P3.From(Ray(a, b, d))) > 0) d -= .0004f; far[a, b] = d; } });
            // Hide is stretched over the hollows.
            for (int turn = 0; turn < 5; turn++) { var was = (float[,])far.Clone(); for (int b = 0; b <= Long; b++) for (int a = 0; a < Round; a++) far[a, b] = Math.Max(was[a, b], (was[(a + 1) % Round, b] + was[(a + Round - 1) % Round, b] + was[a, Math.Min(Long, b + 1)] + was[a, Math.Max(0, b - 1)]) / 4); }
            leg = new Vector3[Round, Long + 1]; for (int b = 0; b <= Long; b++) for (int a = 0; a < Round; a++) leg[a, b] = Ray(a, b, far[a, b] + .0008f);
        }
        float x1 = u * Round, y1 = Math.Clamp(v, 0, 1) * Long; int i = (int)MathF.Floor(x1), j = Math.Min(Long - 1, (int)y1); float s = x1 - i, t = y1 - j; i %= Round; int k = (i + 1) % Round; return Vector3.Lerp(Vector3.Lerp(leg[i, j], leg[k, j], s), Vector3.Lerp(leg[i, j + 1], leg[k, j + 1], s), t);
    }
    private float LegTurn() { float v = .6f; var a = Leg(.004f, v) - Leg(.996f, v); var b = Leg(0, v + .01f) - Leg(0, v - .01f); return Vector3.Cross(a, b).Y > 0 ? 1 : -1; }
    /// <summary>What the saw left at the hip: muscles parted by white seams, a rim of fat below the hide, the thigh bone with its marrow.</summary>
    private void Haunch(CampShape s, Matrix4x4 world)
    {
        int first = s.V.Count;
        foreach (bool hip in new[] { true, false })
        {
            float v = hip ? 1 : 0; Vector3 heart = default; for (int a = 0; a < Round; a++) heart += Leg(a / (float)Round, v) / Round; if (hip) heart = new(Hip + .001f, -.002f, -.010f);
            int fine = hip ? 90 : 24; Skin(s, 240, fine, (a, b) => Vector3.Lerp(heart, Leg(a / 240f, v), Math.Max(.002f, b / (float)fine)) + new Vector3((hip ? -.0012f : .0008f) * MathF.Min(1, (fine - b) / 8f) + .0010f * (Spot(new(a * .35f, b * .22f, 5)) - .5f), 0, 0), Gloss(.36f), (a, b, p) =>
            {
                var q = P3.From(p); double near = 9, next = 9; for (int n = 1; n <= MeatLeg.Muscles; n++) { double d = MeatLeg.Muscle(n, q); if (d < near) (next, near) = (near, d); else if (d < next) next = d; } float bone = (float)MeatLeg.ToBone(q), rim = Vector3.Distance(p, Leg(a / 240f, v)), seam = (float)(next - near), wob = Spot(p * 170);
                var c = Mix(new(.115f, .010f, .012f), new(.235f, .026f, .025f), .30f * Spot(p * 190) + .70f * Spot(p * 820)); c = Mix(c, new(.54f, .400f, .310f), .85f * Math.Clamp((.0022f + .0040f * (wob - .45f) - seam) / .0010f, 0, 1)); c = Mix(c, new(.64f, .520f, .405f), .90f * Math.Clamp((.0026f + .0060f * (wob - .4f) - rim) / .0012f, 0, 1));
                if (bone < .0012f) c = Mix(c, new(.34f, .12f, .10f), .8f); if (bone < 0) c = bone > -.0032f ? new Vector3(.66f, .57f, .45f) * (.9f + .2f * wob) : Mix(new(.33f, .080f, .060f), new(.56f, .300f, .220f), Spot(p * 620)); return new Vector3(c.X * .62f, c.Y * .72f, c.Z * .85f);
            }, true, _ => hip ? Vector3.UnitX : -Vector3.UnitX);
        }
        Place(s, first, world);
    }
    private void HaunchHide(CampShape s, Matrix4x4 world) { int first = s.V.Count; Leather(s, Round, Long, Leg, LegTurn(), true); Place(s, first, world); }
    private void HaunchHair(CampShape s, Matrix4x4 world, int many = 21000, float coarse = 1)
    {
        int first = s.V.Count; Hair(s, many, Leg, LegTurn(), new(.35f, -1), (u, v) => { var p = Leg(u, v); float above = p.Y / .045f; return (Math.Clamp(.55f * above + .35f * Math.Clamp((-.09f - p.X) * 14, 0, 1), 0, 1), v > .42f ? Dot(p.X, p.Z) * Math.Clamp(above * 2, 0, 1) : 0); }, .0115f, p => p.Y > -.028f, null, coarse); Place(s, first, world);
    }

    private const float Pitch = .0265f, Loin = Pitch * 6;
    private static Vector3 Arc(float t) => new(0, .012f + .034f * MathF.Sin(MathF.PI * (.10f + .80f * t)) - .020f * t * t, .006f + .158f * t); private static Vector3 Up(float t) { var d = Arc(t + .01f) - Arc(t - .01f); return Vector3.Normalize(new(0, d.Z, -d.Y)); }
    private static float Eye(float t) => MathF.Exp(-MathF.Pow((t - .150f) / .145f, 4)); private static float End(float x) => .70f + .018f * MathF.Cos(MathF.Tau * x / Pitch) + .014f * (Spot(new(x * 60, 3, 1)) - .5f);
    /// <summary>The cross-section, from the back over the outer side to the edge and home along the ribs.</summary>
    private static Vector3 Out(float x, float q)
    {
        bool top = q < .5f; float u = top ? q * 2 : 2 - q * 2, t = End(x) * u, round = MathF.Sqrt(Math.Max(0, 1 - MathF.Pow(Math.Max(0, .10f - u) / .10f, 2))) * MathF.Sqrt(Math.Max(0, 1 - MathF.Pow(Math.Max(0, u - .93f) / .07f, 2)));
        float thick = top ? .0058f + .0275f * Eye(t) : .0050f + .0125f * Eye(t), rib = MathF.Cos(MathF.Tau * (x / Pitch - .5f)); thick += (top ? .0009f : .0022f) * rib * Math.Clamp((t - .25f) * 6, 0, 1); var p = Arc(t) + Up(t) * (thick * round * (top ? 1 : -1)); p.X = x + .0010f * MathF.Sin(t * 22 + x * 60);
        return p + Up(t) * (.0024f * (Spot(new(x * 48, t * 8, top ? 1 : 7)) - .5f) * round);
    }
    /// <summary>The hide over the loin. Towards the ribs it is already loosened and turned back, so its white side shows.</summary>
    private static Vector3 Coat(float u, float v)
    {
        const float bend = .0085f; float x = Loin * (v * 1.03f - .015f), wave = Spot(new(x * 26, 6, 2)) - .5f, edge = .470f + .07f * wave - .10f * v, total = edge * .165f + .012f + MathF.PI * bend + .016f + .020f * v + .008f * wave, way = u * total - .003f; // metres from the back edge
        float inner = Math.Clamp(x, .0005f, Loin - .0005f); Vector3 Base(float t) { float w = Math.Clamp(t, 0, .6f) / End(inner) * .5f; var q = Out(inner, Math.Max(.012f, w)); q.X = x; return q + Up(t) * .0010f; }
        if (way < 0) { var q = Base(.016f); return q + new Vector3(0, way * .75f, way * .55f); } float at = way / .165f; if (at <= edge) return Base(.016f + at * (edge - .016f) / edge);
        var root = Base(edge); var up = Up(edge); var on = Vector3.Normalize(new Vector3(0, -up.Z, up.Y)); if (on.Z < 0) on = -on; float s = way - edge * .165f, a = Math.Min(MathF.PI, s / bend); return root + on * (bend * MathF.Sin(a) - Math.Max(0, s - MathF.PI * bend)) + up * (bend * (1 - MathF.Cos(a)) + .10f * Math.Max(0, s - MathF.PI * bend));
    }
    /// <summary>Not yet turned over: hair on the far side of the fold is never seen, and would only stick through.</summary>
    private static bool Outside(float u, float v) { var n = Sheet(Coat, CoatTurn(), u, v).N; return n.Y > -.25f || u < .3f; }
    private static float CoatTurn() { var a = Coat(.31f, .5f) - Coat(.29f, .5f); var b = Coat(.3f, .51f) - Coat(.3f, .49f); return Vector3.Cross(a, b).Y > 0 ? 1 : -1; }
    private void RackHide(CampShape s, Matrix4x4 world) { int first = s.V.Count; Leather(s, 130, 90, Coat, CoatTurn(), false); Place(s, first, world); }
    private void RackHair(CampShape s, Matrix4x4 world, int many = 21000, float coarse = 1) { int first = s.V.Count; Hair(s, many, Coat, CoatTurn(), new(.55f, -1), (u, v) => (.95f * MathF.Exp(-MathF.Pow(u / .22f, 2)) + .15f, u is > .14f and < .8f ? Dot(v * Loin, u * .15f) : 0), .0092f, there: Outside, coarse: coarse); Place(s, first, world); }

    /// <summary>Six ribs and the loin of a small deer. Local: x along the back, z from the back to the ends of the ribs, its outer side up.</summary>
    private void Rack(CampShape s, Matrix4x4 world)
    {
        const float pitch = Pitch, length = Loin; int first = s.V.Count;
        Vector3 Flesh(Vector3 p) => Mix(new(.085f, .008f, .010f), new(.190f, .022f, .021f), .55f * Spot(p * 160) + .45f * Spot(new(p.X * 90, p.Y * 700, p.Z * 700)));
        Skin(s, 120, 150, (a, b) => Out(b / 150f * length, a / 120f), Gloss(.34f), (a, b, p) =>
        {
            float q = a / 120f, u = q < .5f ? q * 2 : 2 - q * 2, x = b / 150f * length, t = u * .7f; var c = Flesh(p);
            if (q < .5f)
            {
                // Bluish silverskin over the loin, a thin cap of fat towards the back and over the ribs, torn open in places.
                float veil = Spot(new Vector3(x * 34, 2, t * 9)) * .6f + Spot(new Vector3(x * 120, 5, t * 20)) * .4f; c = Mix(c, new(.300f, .130f, .140f), .60f * Eye(t) * Math.Clamp(veil * 2.4f - .75f, 0, 1)); float fat = Math.Clamp((.5f * Spot(new Vector3(x * 34 + 4, 9, t * 13)) + .3f * Spot(new Vector3(x * 110, 4, t * 30)) + .2f * Spot(p * 480) - .40f - .30f * Eye(t) + .42f * MathF.Exp(-MathF.Pow((t - .33f) / .07f, 2)) + .30f * MathF.Exp(-MathF.Pow((t - .02f) / .05f, 2))) * 4.5f, 0, 1);
                c = Mix(c, Mix(new(.46f, .270f, .200f), new(.70f, .575f, .440f), .35f * Spot(p * 420) + .65f * fat), .90f * fat);
            }
            else { float rib = .5f + .5f * MathF.Cos(MathF.Tau * (x / pitch - .5f)); c = Mix(c, new(.60f, .37f, .32f), t > .20f ? .75f * MathF.Pow(rib, 1.5f) : .3f); }
            return c;
        }, true, p => { var arc = Arc(Math.Clamp((p.Z - .006f) / .158f, 0, 1)); return p - (arc with { X = p.X }); });
        // The two sawn ends: the dark round eye of the loin with its rim of fat, the thin layers over the rib.
        foreach (float x in new[] { 0f, length }) Skin(s, 90, 26, (a, b) => { float u = Math.Clamp(a / 90f, .0004f, .9996f); var hi = Out(x, u / 2); var lo = Out(x, 1 - u / 2); return Vector3.Lerp(hi, lo, b / 26f); }, Gloss(.55f), (a, b, p) =>
        {
            float t = a / 90f * End(x), v = b / 26f, eye = MathF.Sqrt(MathF.Pow((t - .148f) / .132f, 2) + MathF.Pow((v - .47f) / .42f, 2)), ring = MathF.Exp(-MathF.Pow((eye - 1) / .10f, 2)); var c = Mix(new(.120f, .010f, .012f), new(.245f, .028f, .026f), .35f * Spot(p * 230) + .65f * Spot(p * 900)); if (eye > 1) c = Mix(c, new(.230f, .045f, .042f), .5f); c = Mix(c, new(.66f, .54f, .42f), .85f * ring);
            float bone = t > .30f ? Math.Clamp((v - .52f) * 7, 0, 1) : 0; c = Mix(c, new(.44f, .270f, .210f), .75f * bone); c = Mix(c, new(.70f, .59f, .46f), v < .055f ? .8f : 0); if (eye < .9f) c = Mix(c, new(.42f, .30f, .24f), .55f * Math.Clamp((Spot(new(p.X * 300, p.Y * 260 + 7, p.Z * 260)) - .66f) * 7, 0, 1)); return new Vector3(c.X * .50f, c.Y * .62f, c.Z * .80f); /* the open fire shines straight on it and would turn it orange */
        }, false, _ => x == 0 ? -Vector3.UnitX : Vector3.UnitX);
        // The ribs, scraped clean towards their ends.
        for (int n = 0; n < 6; n++)
        {
            float x = (n + .5f) * pitch, reach = .985f + R(-.02f, .02f); Skin(s, 20, 44, (a, b) => { float t = .22f + (reach - .22f) * Math.Min(1, b / 42f), w = a * MathF.Tau / 20, k = (1 + .10f * MathF.Pow(t, 6) + .10f * (Spot(new(n * 9, t * 14, 2)) - .5f)) * (b == 44 ? .001f : b == 43 ? .72f : b == 42 ? .95f : 1); var up = Up(t); return Arc(t) + new Vector3(x + .0018f * MathF.Sin(t * 5 + n), 0, 0) - up * .0040f + Vector3.UnitX * (MathF.Cos(w) * .0054f * k) + up * (MathF.Sin(w) * .0036f * k); }, Gloss(.42f), (a, b, p) =>
            {
                float t = .22f + (reach - .22f) * Math.Min(1, b / 42f), raw = Math.Clamp((.86f - t) * 5 + 2.6f * (Spot(p * 190) - .5f), 0, 1); var c = Mix(new(.52f, .400f, .290f), new(.68f, .575f, .450f), Spot(p * 260)); c = Mix(c, new(.36f, .085f, .070f), .78f * raw); return b >= 43 ? Mix(new(.42f, .10f, .075f), new(.62f, .33f, .25f), Spot(p * 700)) : c;
            }, true, p => { var arc = Arc(Math.Clamp((p.Z - .006f) / .158f, 0, 1.1f)) - Up(.6f) * .004f; return p - (arc with { X = x }); });
        }
        Place(s, first, world);
    }
    private static void Place(CampShape s, int from, Matrix4x4 world) { for (int n = from; n < s.V.Count; n++) s.V[n] = s.V[n] with { Position = Vector3.Transform(s.V[n].Position, world), Normal = Vector3.Normalize(Vector3.TransformNormal(s.V[n].Normal, world)) }; }

    /// <summary>A yamame, 23 cm. Local: the snout at -x, the back at +y, seen from +z.</summary>
    internal static void Fish(CampShape s, Matrix4x4 world, float bent = .010f, int round = 72, int along = 170)
    {
        const float l = .205f; int first = s.V.Count; float Tall(float t) => .0240f * MathF.Pow(MathF.Sin(MathF.PI * MathF.Pow(Math.Clamp(t * .932f + .012f, 0, 1), .70f)), .74f) + .0014f; float Thick(float t) => Tall(t) * (.60f - .30f * t * t); float Mid(float t) => -.0022f * MathF.Sin(MathF.PI * t) + bent * (2 * t - 1) * (2 * t - 1);
        Vector3 At(float t, float w) { float h = Tall(t); return new((t - .5f) * l, Mid(t) + MathF.Sin(w) * h, MathF.Sign(MathF.Cos(w)) * MathF.Pow(MathF.Abs(MathF.Cos(w)), .88f) * Thick(t)); }
        Skin(s, round, along, (a, b) => b == 0 || b == along ? new((b / (float)along - .5f) * l, Mid(b / (float)along), 0) : At(b / (float)along, a * MathF.Tau / round), Gloss(.30f), (a, b, p) =>
        {
            float t = b / (float)along, v = MathF.Sin(a * MathF.Tau / round), grit = Spot(p * 900), soft = Spot(p * 120); // v runs from the belly, -1, to the back, 1
            var back = Mix(new(.075f, .072f, .032f), new(.155f, .135f, .060f), soft * .6f + grit * .4f); var flank = Mix(new(.25f, .235f, .185f), new(.46f, .440f, .375f), .5f * grit + .5f * soft); var belly = Mix(new(.46f, .42f, .35f), new(.62f, .585f, .510f), grit); var c = v > .02f ? Mix(flank, back, (v - .02f) / .50f + .25f * (soft - .5f)) : Mix(flank, belly, (-v - .15f) / .4f);
            c = Mix(c, new(.52f, .270f, .200f), .50f * MathF.Exp(-MathF.Pow((v - .02f) / .16f, 2))); // the rosy line along the side
            if (t > .235f) for (int n = 0; n < 9; n++) { float x = .285f + n * .0800f, half = .0215f - .0008f * n; float d = MathF.Pow((t - x) / half, 2) + MathF.Pow((v - .04f) / (.50f + .10f * MathF.Sin(n * 2.4f)), 2); c = Mix(c, new(.075f, .088f, .098f), .80f * Math.Clamp((1.25f - d) * 2.2f, 0, 1)); }
            for (int n = 0; n < 90; n++) { float x = .10f + .86f * ((n * .618034f) % 1), y = .22f + .74f * ((n * .7548777f) % 1), d = MathF.Pow((t - x) * l, 2) + MathF.Pow((v - y) * Tall(t), 2); c = Mix(c, new(.018f, .017f, .014f), .9f * Math.Clamp(1.6f - d / (.0011f * .0011f), 0, 1)); }
            if (t < .215f) { c = Mix(c, v > .2f ? new(.090f, .082f, .040f) : new(.50f, .46f, .36f), .55f); float gill = t - .205f + .040f * v * v; c = Mix(c, new(.10f, .030f, .022f), .85f * MathF.Exp(-MathF.Pow(gill / .0065f, 2))); if (t < .085f) c = Mix(c, new(.045f, .030f, .024f), .92f * MathF.Exp(-MathF.Pow((v + .24f - 1.4f * t) / .10f, 2))); }
            return c;
        }, true, p => p - new Vector3(p.X, Mid(p.X / l + .5f), 0));
        foreach (int side in new[] { -1, 1 })
        {
            const float t = .085f; var e = new Vector3((t - .5f) * l, Mid(t) + .32f * Tall(t), side * Thick(t) * .84f); void Ball(Vector3 half, Vector3 colour, float rough, float out2) { int f = s.V.Count; s.Stone(e + new Vector3(0, 0, side * out2), half, 1, 2, 18); for (int n = f; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(Gloss(rough), 0) }; s.C[n] = new(colour, 1); } }
            Ball(new(.0050f, .0047f, .0022f), new(.44f, .35f, .15f), .22f, 0); Ball(new(.0032f, .0032f, .0020f), new(.006f), .13f, .0010f);
        }
        // Fins: thin, amber, with fine rays. Root from, root to, way out, length, and how far the free edge is swept back.
        void Fin(float t0, float t1, float v0, Vector3 out2, float high, float sweep, Vector3 tone, float fork = 0, float side = 0)
        {
            Vector3 Root(float q) { float t = t0 + (t1 - t0) * q; return new((t - .5f) * l, Mid(t) + v0 * Tall(t) * .96f, side * Thick(t) * .80f); } var up = MathF.Abs(out2.Z) > .8f ? Vector3.UnitY : Vector3.UnitZ;
            Leaf(s, 26, 12, (a, b) => { float q = a / 26f, h = b / 12f, edge = high * (fork > 0 ? 1 - fork * MathF.Sin(MathF.PI * q) : (.35f + .65f * MathF.Sin(MathF.PI * Math.Min(1, .22f + .9f * (1 - q) * .75f)))); return Root(q) + out2 * (edge * h) + Vector3.UnitX * (sweep * h * h) + (fork > 0 ? Vector3.UnitY * ((q - .5f) * .034f * h) : default) + up * (.0010f * MathF.Sin(q * 40) * h); }, Gloss(.38f), (a, b) => Mix(tone * (a % 2 == 0 ? .62f : 1.05f), new Vector3(.58f, .46f, .33f), b > 10 ? .35f : 0), up);
        }
        Vector3 amber = new(.30f, .215f, .110f), pale = new(.50f, .360f, .220f); Fin(.42f, .55f, 1, Vector3.UnitY, .0235f, .011f, amber); Fin(.79f, .815f, 1, Vector3.UnitY, .0080f, .007f, amber); Fin(.70f, .80f, -1, -Vector3.UnitY, .0185f, .010f, pale); Fin(.52f, .57f, -.92f, Vector3.Normalize(new(.35f, -.75f, .4f)), .0165f, .009f, pale, 0, .5f); Fin(.225f, .262f, -.62f, Vector3.Normalize(new(.75f, -.42f, .35f)), .0225f, .008f, pale, 0, 1);
        { float t = .985f; Leaf(s, 30, 14, (a, b) => { float q = a / 15f - 1, h = b / 14f; return new((t - .5f) * l + h * (.0400f - .0150f * MathF.Cos(q * MathF.PI / 2) * h), Mid(t) + q * (Tall(t) * .95f + .0250f * MathF.Pow(h, .8f)), .0011f * MathF.Sin(q * 32) * h); }, Gloss(.36f), (a, b) => Mix(amber * (a % 2 == 0 ? .60f : 1.05f), new(.10f, .075f, .045f), b > 12 ? .6f : 0), Vector3.UnitZ); }
        Place(s, first, world);
    }

    /// <summary>A bundle of victory onion: broad soft leaves on stems that turn wine-red towards the root, tied with straw. Local: roots at -x.</summary>
    internal static void Onions(CampShape s, Matrix4x4 world, Random r, int down = 26)
    {
        float R(float a, float b) => a + (b - a) * r.NextSingle();
        int first = s.V.Count; for (int n = 0; n < 9; n++)
        {
            float z = (n % 5 - 2) * .0075f + R(-.002f, .002f), y = .005f + n / 5 * .0085f, spread = (n % 5 - 2) * .20f + R(-.08f, .08f); var root = new Vector3(-.075f + R(-.006f, .006f), y, z * .8f); var neck = new Vector3(-.004f, y + .002f, z * .9f); int from = s.V.Count; s.Rod(root, neck, .0040f, 12, Gloss(.35f), .10f, 10, n, new(0, .001f, 0), .15f);
            for (int v = from; v < s.V.Count; v++) { float t = Math.Clamp((s.V[v].Position.X + .075f) / .071f, 0, 1); s.C[v] = new(Mix(Mix(new(.62f, .54f, .42f), new(.200f, .030f, .055f), t * 4 - .3f), new(.17f, .30f, .08f), (t - .62f) * 3.4f), 1); }
            for (int m = 0; m < 5; m++) s.Rod(root, root + new Vector3(-R(.006f, .015f), R(-.003f, .002f), R(-.005f, .005f)), .0004f, 4, 5, 0, 2, m, default, .4f, new(.34f, .25f, .15f, 1));
            for (int m = 0; m < 2; m++)
            {
                float turn = spread + (m == 0 ? -.13f : .16f), l = R(.105f, .130f), wide = R(.0165f, .0215f), lift = R(.004f, .020f) + m * .006f, wave = R(0, 6), shade = R(.8f, 1.15f), tilt = R(-.35f, .35f); var u = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var w = Vector3.Normalize(new Vector3(-u.Z, tilt, u.X));
                Leaf(s, 12, down, (a, b) => { float t = b / (float)down, q = a / 6f - 1; return neck + u * (l * t) + w * (q * wide * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * MathF.Pow(t, .82f))), .85f)) + Vector3.UnitY * (lift * MathF.Sin(t * 2.7f) + .0030f * MathF.Sin(t * 11 + wave) * q + .0045f * q * q * (1 - t)); }, Gloss(.44f), (a, b) => Mix(Mix(new(.075f, .235f, .048f), new(.150f, .345f, .085f), a % 2 * .55f + .2f), new(.300f, .440f, .170f), a == 6 ? .75f : b < 3 ? .4f : 0) * shade, Vector3.UnitY);
            }
        }
        for (int n = 0; n < 4; n++) { int from = s.V.Count; float x = -.026f + n * .0028f; s.Smooth(8, 40, (a, b) => { float t = -b * MathF.Tau / 40, w = a * MathF.Tau / 8; var o = new Vector3(0, .0135f * MathF.Sin(t), .0215f * MathF.Cos(t)); return new Vector3(x, .0095f, 0) + o * (1 + .05f * MathF.Cos(w)) + Vector3.UnitX * (.0013f * MathF.Sin(w)); }, 5, new(.50f, .385f, .18f, 1), true); _ = from; }
        Place(s, first, world);
    }

    /// <summary>What the friend writes, and his hand: strokes on a field of ten by ten, from the top left.</summary>
    private static readonly string[] Words = ["沢でヤマメが", "つれた", "早めに食え"];
    private static readonly Dictionary<char, string> Signs = new()
    {
        ['沢'] = "1,1;2.2,2.2 .5,4;1.8,5 .5,9.4;2.4,6.4 3.6,1.4;9,1.4;9,4.6 3.6,4.6;9,4.6 3.6,1.4;3.7,5;3,7.6;2.2,9.4 6,4.6;7.4,7.4;9.8,9.4",
        ['で'] = "1,2;8.6,1.6 7.4,1.7;4.8,3.4;3.8,5.8;4.6,8.2;7.2,9.2 7,3.8;7.7,5 8.6,3.4;9.3,4.6", ['ヤ'] = "1,4.2;9,2.6;8.2,4.6;7,5.8 3.6,1;5.6,9.4", ['マ'] = "1,2;9,2;7.6,4.4;5,6.8 3.4,5.2;6.4,8.8", ['メ'] = "7.6,.8;6,4.8;1.6,9.2 2.8,3;8,8",
        ['が'] = "1,3.4;6.4,3;6.4,6;5.6,8.8;4.4,8.4 4,1;3.2,5.4;1.4,9 7.4,3.6;9,6 7.8,.8;8.5,2 9,.4;9.7,1.6", ['つ'] = "1,3.6;4.4,2.6;7.6,3;9,5;8,7.4;4.4,8.8", ['れ'] = "2.8,.8;2.8,9.4 1,3.2;3.8,2.8;2.4,5.6;.8,7.8 2.6,5.2;5.4,2.8;6.8,3.2;6.4,6.4;6.8,8.4;9.2,7.8", ['た'] = "1,2.8;6.2,2.4 3.8,.8;2.8,5.4;1.2,9 5.4,4.8;9,4.6 5,7;5.8,8.6;9.2,8.6",
        ['早'] = "2.6,.8;2.6,5 2.6,.8;7.6,.8;7.6,5 2.6,2.9;7.6,2.9 2.6,5;7.6,5 .8,7;9.4,7 5,5;5,9.8", ['め'] = "2.4,2.4;3.4,5.4;5,8 6.2,1.4;5.2,5;2.8,8.6;1.4,7.4;2,5;5,3.2;8,3.8;9,6;7.8,8.2;5.8,9.2", ['に'] = "1.8,1.4;1.2,5;1.8,9;2.6,7.2 4.6,2.8;8.8,2.8 4.6,6.8;5.6,8.6;9.2,8.4",
        ['食'] = "5,.2;3,2.4;.6,3.8 5,.2;7,2.4;9.6,3.8 5,1.8;5,2.8 2.8,3.2;7.4,3.2;7.4,6.2 2.8,4.7;7.4,4.7 2.8,6.2;7.4,6.2 2.8,3.2;2.8,9.2;5,8.2 8.4,6.6;6.6,7.6 4.8,6.3;6.6,8.2;9.6,9.6", ['え'] = "4.2,.8;6,1.8 2,3.8;7.4,3.6;4.4,6;1.4,9.2 4.2,6.4;5.6,6.6;6,8.6;9.2,8.8",
    };
    /// <summary>A folded sheet of paper with a few lines in pencil, under a pebble on the edge of the rock.</summary>
    private void Letter(CampShape s, Vector3 at, float turn)
    {
        int first = s.V.Count; const float w = .052f, h = .037f; float Y(float x, float z) => .0012f + .0022f * MathF.Abs(x) / w + .0045f * MathF.Pow(Math.Max(0, x / w), 4) * MathF.Max(0, z / h) + .0006f * MathF.Sin(z * 160);
        Leaf(s, 40, 30, (a, b) => { float x = (a / 20f - 1) * w, z = (b / 15f - 1) * h; return new(x, Y(x, z), z); }, Gloss(.9f), (a, b) => Mix(new(.60f, .53f, .40f), new(.72f, .655f, .525f), Spot(new Vector3(a * .35f, b * .35f, 2))) * (a is 19 or 20 ? .82f : 1), Vector3.UnitY);
        // Written from top to bottom, from the right to the left.
        for (int line = 0; line < Words.Length; line++) for (int sign = 0; sign < Words[line].Length; sign++)
        {
            float size = .0092f, x0 = w * (.70f - line * .46f) + R(-.0006f, .0006f), z0 = -h * .84f + sign * .0112f + (line == 2 ? .014f : 0) + R(-.0004f, .0004f), lean = R(-.05f, .05f); Vector3 P(Vector2 q) { q += new Vector2(R(-.16f, .16f), R(-.16f, .16f)); float px = x0 + (q.X / 10 - .5f) * size - lean * q.Y / 10 * size, pz = z0 + (q.Y / 10 + lean * (q.X / 10 - .5f)) * size; return new(px, Y(px, pz) + .0005f, pz); }
            foreach (var stroke in Signs[Words[line][sign]].Split(' ')) { var q = stroke.Split(';').Select(n => { var d = n.Split(','); return P(new(float.Parse(d[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(d[1], System.Globalization.CultureInfo.InvariantCulture))); }).ToArray(); for (int n = 1; n < q.Length; n++) s.Rod(q[n - 1], q[n], .00036f, 5, 5, 0, 1, n, default, 0, new(.045f, .042f, .042f, 1)); }
        }
        s.Stone(new(-w * .78f, .006f, -h * .66f), new(.0105f, .0065f, .0090f), 9, 2.2f, 18); Place(s, first, Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(at));
    }

    private void Stones(CampShape s)
    {
        var c = new Vector3(Hearth.X, ground, Hearth.Y);
        // Field stones on three sides, open towards the cook.
        foreach (var (x, z, a, b, h, seed) in new[] { (-.135f, .035f, .042f, .062f, .054f, 1), (-.140f, -.075f, .045f, .050f, .053f, 2), (.138f, .030f, .040f, .066f, .054f, 3), (.140f, -.080f, .046f, .048f, .052f, 4), (-.045f, -.125f, .052f, .036f, .050f, 5), (.052f, -.128f, .050f, .038f, .053f, 6) }) s.Stone(c + new Vector3(x, h - .010f, z), new(a, h, b), seed + 60, 3.4f, 34);
        foreach (var (x, z, k, seed) in new[] { (-.165f, .125f, .030f, 1), (.172f, .120f, .027f, 2), (-.110f, .150f, .019f, 3), (.125f, .155f, .021f, 4), (.196f, -.020f, .022f, 5) }) s.Stone(c + new Vector3(x, k * .45f, z), new(k * 1.15f, k * .75f, k), seed + 80, 2.6f, 20);
        // The flat stone, dark and shining in the middle from fat, its lower side black with soot.
        float Edge(float cs, float sn) => MathF.Pow(MathF.Pow(MathF.Abs(cs), 3.6f) + MathF.Pow(MathF.Abs(sn), 3.6f), -1 / 3.6f) * (1 + .13f * (Spot(new(cs * 1.7f + 5, sn * 1.7f, 3)) - .5f)); float Bump(float x, float z) => .0016f * (Spot(new(x * 34, 1, z * 34)) - .5f) + .0007f * (Spot(new(x * 110, 4, z * 110)) - .5f);
        Vector3 Tone(int a, int b, Vector3 p)
        {
            float x = (p.X - c.X) / SlabX, z = (p.Z - c.Z) / SlabZ, d = MathF.Sqrt(x * x * .8f + z * z), grit = Spot(p * 240), cloud = .6f * Spot(new(p.X * 26, 2, p.Z * 26)) + .4f * Spot(new(p.X * 75, 6, p.Z * 75)), layer = Spot(new(p.X * 20, p.Y * 420, p.Z * 20)); var stone = Mix(new(.070f, .068f, .066f), new(.175f, .166f, .155f), .35f * grit + .45f * cloud + .2f * layer); if (p.Y < c.Y + SlabHigh - .007f) stone *= .60f; if (p.Y < c.Y + SlabHigh - .020f) return stone * .16f;
            return Mix(stone, Mix(new(.012f, .0105f, .0095f), new(.044f, .034f, .027f), .5f * grit + .5f * cloud), .94f * Math.Clamp((.98f - d + .95f * (cloud - .5f)) * 1.7f, 0, 1));
        }
        Skin(s, 110, 90, (a, b) => { float u = a / 55f - 1, v = b / 45f - 1, q = MathF.Max(MathF.Abs(u), MathF.Abs(v)), l = MathF.Max(1e-6f, MathF.Sqrt(u * u + v * v)), o = q < .001f ? 0 : .90f * q * Edge(u / l, v / l), x = u / l * o * SlabX, z = v / l * o * SlabZ; return c + new Vector3(x, SlabHigh + Bump(x, z), z); }, Gloss(.52f), Tone, false, _ => Vector3.UnitY);
        var rings = new (float Out, float Down)[] { (.90f, 0), (.95f, .0010f), (.985f, .0035f), (1.0f, .0085f), (.995f, .0165f), (.97f, .0235f), (.90f, .0265f), (.5f, .027f), (.001f, .027f) };
        Skin(s, 220, 40, (a, b) => { float f = b / 40f * (rings.Length - 1); int i = Math.Min(rings.Length - 2, (int)f); float o = float.Lerp(rings[i].Out, rings[i + 1].Out, f - i), d = float.Lerp(rings[i].Down, rings[i + 1].Down, f - i); var (sn, cs) = MathF.SinCos(a * MathF.Tau / 220); o *= Edge(cs, sn) * (1 + .035f * (Spot(new(cs * 9, d * 90, sn * 9)) - .5f) * Math.Min(1, d * 400)); float x = cs * o * SlabX, z = sn * o * SlabZ; return c + new Vector3(x, SlabHigh - d + Bump(x, z) * Math.Max(0, 1 - d * 300), z); }, Gloss(.62f), Tone, true, p => p - (c + new Vector3(0, SlabHigh - .013f, 0)));
    }
    /// <summary>The sawn end of a log: yearly rings round a heart that is never quite in the middle.</summary>
    private static void Sawn(CampShape s, Vector3 at, Vector3 way, float wide, int seed)
    {
        var u = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) > .9f ? Vector3.UnitX : Vector3.UnitY)); var w = Vector3.Cross(way, u); float turn = seed * 1.7f;
        Skin(s, 40, 26, (a, b) => { float t = a * MathF.Tau / 40, o = b / 26f + .0005f; return at + way * (.0016f + .0006f * MathF.Sin(t * 3 + seed) * o) + (u * (MathF.Cos(t) * o + .16f * (1 - o) * MathF.Cos(turn)) + w * (MathF.Sin(t) * o + .16f * (1 - o) * MathF.Sin(turn))) * wide; }, Gloss(.88f), (a, b, p) =>
        {
            float o = b / 26f, t = a * MathF.Tau / 40, ring = .5f + .5f * MathF.Sin(b * 2.2f + 1.4f * Spot(p * 60)), split = Math.Clamp(1.4f - MathF.Abs(MathF.IEEERemainder(t - turn, MathF.Tau)) * 14 * (.2f + o), 0, 1) * (o < .85f ? 1 : 0); var c = Mix(new(.190f, .120f, .062f), new(.330f, .230f, .132f), .6f * ring + .4f * Spot(p * 260)); c = Mix(c, new(.150f, .085f, .042f), Math.Clamp(1 - o * 2.6f, 0, 1) * .6f); c = Mix(c, new(.03f, .02f, .013f), .85f * split); return c * (b >= 25 ? .28f : .72f);
        }, true, _ => way);
    }
    /// <summary>A glowing bed below it, branches pushed in from the front, and split wood stacked behind.</summary>
    private void Fuel(CampShape s)
    {
        var c = new Vector3(Hearth.X, ground, Hearth.Y);
        for (int n = 0; n < 190; n++) { float x = R(-.090f, .090f), z = R(-.085f, .105f), size = R(.0042f, .0092f), high = .020f * Math.Max(0, 1 - MathF.Pow(x / .11f, 2)); s.Chunk(c + new Vector3(x, high + R(-.002f, .007f), z), new(size * R(1, 1.6f), size * .75f, size), Quaternion.Normalize(new(R(-.5f, .5f), R(-.5f, .5f), R(-.5f, .5f), R(-.5f, .5f))), r, 0, new(Math.Clamp(R(.45f, 1.0f) * (z > .075f ? .55f : 1), 0, 1), 1, 1, 1)); }
        for (int n = 0; n < 6; n++) { float a = (n - 2.5f) * .22f + R(-.08f, .08f), l = R(.15f, .23f); var tip = c + new Vector3((n - 2.5f) * .020f, .030f + .006f * (n % 2), .015f + R(-.02f, .02f)); var end = tip + new Vector3(MathF.Sin(a) * l, -.021f, MathF.Cos(a) * l); var mid = Vector3.Lerp(tip, end, .42f); float w = R(.0065f, .0115f); s.Rod(tip, mid, w, 12, Gloss(.93f), .35f, 9, n + 5, default, 0, new(.020f, .016f, .014f, 1)); s.Rod(mid, end, w, 14, 1, .35f, 8, n + 5, default, .08f); Sawn(s, end, Vector3.Normalize(end - mid), w * .93f, n); }
        // Split wood, stacked behind.
        for (int n = 0; n < 9; n++) { int row = n < 4 ? 0 : n < 7 ? 1 : 2; float x = -.105f + (n - (row == 0 ? 0 : row == 1 ? 4 : 7)) * .066f + row * .033f, y = .030f + row * .052f; var m = c + new Vector3(x, y, -.330f); var near = m + new Vector3(R(-.006f, .006f), 0, .11f + R(-.012f, .012f)); float w = R(.027f, .033f); s.Rod(m + new Vector3(R(-.006f, .006f), 0, -.11f), near, w, 20, 1, .28f, 8, n + 31); Sawn(s, near, Vector3.UnitZ, w * .95f, n + 9); }
    }

    // ---- the tree where the big pieces hang, and what lies at both ends of the kitchen ----
    private void Trunk(CampShape s)
    {
        var foot = new Vector3(Tree.X, ground, Tree.Y); s.Rod(foot - new Vector3(0, .03f, 0), foot + new Vector3(-.04f, 1.10f, -.06f), .105f, 34, 1, .30f, 22, 91, new(.015f, 0, .01f), .22f);
        for (int n = 0; n < 7; n++) { float a = n * .9f + R(-.2f, .2f), l = R(.15f, .23f); var way = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); s.Rod(foot + way * .055f + new Vector3(0, .085f, 0), foot + way * l - new Vector3(0, .012f, 0), .042f, 16, 1, .30f, 7, n + 93, new(0, -.012f, 0), .62f); }
        // The branch that carries, sawn at its end, and a thinner one above.
        Vector3 a0 = foot + new Vector3(.03f, .570f, .02f), a1 = foot + new Vector3(.300f, .545f, .235f), a2 = foot + new Vector3(.560f, .525f, .330f); s.Rod(a0, a1, .034f, 20, 1, .30f, 10, 101, new(0, .012f, 0), .12f); s.Rod(a1, a2, .030f, 20, 1, .30f, 10, 101, new(0, .006f, 0), .18f); Sawn(s, a2, Vector3.Normalize(a2 - a1), .0245f, 5); s.Rod(a1, a1 + new Vector3(.02f, .10f, .10f), .012f, 10, 4, .3f, 5, 103, default, .3f);
        // The rope: twice around the branch, down to the hock and around it.
        var hang = Hang(); var knot = Vector3.Lerp(a1, a2, .28f); void Turns(Vector3 m, Vector3 along, float wide, int times) { along = Vector3.Normalize(along); var u = Vector3.Normalize(Vector3.Cross(along, Vector3.UnitY.Equals(along) ? Vector3.UnitX : MathF.Abs(along.Y) > .9f ? Vector3.UnitX : Vector3.UnitY)); var w = Vector3.Cross(along, u); for (int n = 0; n < times * 20; n++) { Vector3 P(int q) { float t = q * MathF.Tau / 20; return m + (u * MathF.Cos(t) + w * MathF.Sin(t)) * wide + along * ((q / 20f - times / 2f) * .0085f); } s.Rod(P(n), P(n + 1), .0040f, 7, Gloss(.92f), 0, 1, n, default, 0, new(Mix(new(.20f, .14f, .075f), new(.40f, .30f, .18f), n % 2), 1)); } }
        Turns(knot, a2 - a1, .035f, 3); Turns(hang, Vector3.UnitY, .0205f, 3); for (int n = 0; n < 26; n++) s.Rod(Vector3.Lerp(knot - new Vector3(0, .034f, 0), hang, n / 26f), Vector3.Lerp(knot - new Vector3(0, .034f, 0), hang, (n + 1) / 26f), .0042f, 7, Gloss(.92f), 0, 1, n, default, 0, new(Mix(new(.20f, .14f, .075f), new(.40f, .30f, .18f), n % 2), 1));
        // Bamboo grass spread below keeps it clean.
        for (int n = 0; n < 16; n++)
        {
            float turn = n * 2.4f + R(-.3f, .3f), l = R(.17f, .23f), wide = R(.017f, .024f), lift = R(.003f, .010f), shade = R(.65f, 1.1f); var u = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var w = new Vector3(-u.Z, 0, u.X); var at = new Vector3(hang.X, ground + .006f + n * .0008f, hang.Z) - u * (l * .38f);
            Leaf(s, 6, 14, (a, b) => { float t = b / 14f, q = a / 3f - 1; return at + u * (l * t) + w * (q * wide * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * MathF.Pow(t, .7f))), .75f)) + Vector3.UnitY * (lift * MathF.Sin(t * 3) + .0025f * q * q); }, Gloss(.5f), (a, b) => (a == 3 ? new Vector3(.36f, .43f, .17f) : new(.10f, .215f, .052f)) * shade, Vector3.UnitY);
        }
    }
    private Vector3 Hang() => new(Tree.X + .372f, ground + .450f, Tree.Y + .262f);
    /// <summary>A bare stump beside the guest's place, where a plate can wait; lanterns on both sides; dead leaves on the ground there.</summary>
    private void Ends(CampShape s)
    {
        var c = new Vector3(Side.X, ground, Side.Y); s.Rod(c - new Vector3(0, .02f, 0), c + new Vector3(0, .070f, 0), .118f, 40, 1, .10f, 6, 77); Sawn(s, c + new Vector3(0, .070f, 0), Vector3.UnitY, .115f, 3);
        void Lantern(Vector3 at, bool post) { if (post) { s.Rod(at with { Y = ground - .02f } + new Vector3(.03f, 0, -.02f), at + new Vector3(.03f, .13f, -.02f), .010f, 12, 4, .25f, 10, 7, default, .15f); s.Rod(at + new Vector3(.035f, .11f, -.02f), at + new Vector3(-.01f, .095f, .004f), .006f, 9, 4, .2f, 4, 8); }
            void Ring(float y0, float y1, float w0, float w1, Vector3 tone, float rough) => Skin(s, 24, 4, (a, b) => { float t = a * MathF.Tau / 24, q = b / 4f, o = float.Lerp(w0, w1, q); return at + new Vector3(MathF.Cos(t) * o, float.Lerp(y0, y1, q), MathF.Sin(t) * o); }, Gloss(rough), (_, _, _) => tone, true, p => p - at); Ring(.000f, .012f, .026f, .026f, new(.06f, .055f, .05f), .5f); Ring(.012f, .058f, .021f, .021f, new(.94f, .80f, .52f), .3f); Ring(.058f, .070f, .028f, .010f, new(.06f, .055f, .05f), .5f); for (int n = 0; n < 12; n++) { float t = n * MathF.PI / 12, u = (n + 1) * MathF.PI / 12; s.Rod(at + new Vector3(MathF.Cos(t) * .024f, .064f + MathF.Sin(t) * .030f, 0), at + new Vector3(MathF.Cos(u) * .024f, .064f + MathF.Sin(u) * .030f, 0), .0012f, 6, 10); } }
        Lantern(Lamps[0], false); Lantern(Lamps[1], true);
        for (int n = 0; n < 1000; n++)
        {
            bool left = n < 450; float x = left ? R(-2.3f, -.80f) : R(1.05f, 2.7f), z = R(-1.3f, .95f); if (Taken(x, z) || Vector2.Distance(new(x, z), Guest) < MeatDish.SeatWide * 1.25f || Vector2.Distance(new(x, z), Guest + new Vector2(.150f, -.198f)) < .10f) continue; float size = R(.012f, .030f), turn = R(0, 6.28f), curl = R(.1f, .55f), skew = R(.75f, 1.3f), dry = r.NextSingle(); var at = new Vector3(x, ground + R(.001f, .010f), z); var u = new Vector3(MathF.Cos(turn), R(-.25f, .25f), MathF.Sin(turn)) * size; var w = new Vector3(-MathF.Sin(turn), R(-.3f, .3f), MathF.Cos(turn)) * size * R(.35f, .6f); var tone = Vector3.Lerp(new(.105f, .050f, .024f), new(.25f, .165f, .085f), dry * dry) * R(.6f, 1.1f);
            s.Smooth(2, 5, (a, b) => { float t = b / 5f, wide = b is 0 or 5 ? 0 : MathF.Sin(MathF.PI * MathF.Pow(t, skew)); return at + u * (2 * t - 1) + w * (wide * (a - 1)) + new Vector3(0, size * curl * ((2 * t - 1) * (2 * t - 1) * .7f + wide * .8f * MathF.Abs(a - 1)), 0); }, 5, new(tone, 1), false);
        }
        for (int n = 0; n < 70; n++) { bool left = n < 32; float x = left ? R(-2.2f, -.85f) : R(1.1f, 2.6f), z = R(-1.2f, .9f), a = R(0, 6.28f), l = R(.03f, .11f), w = R(.0012f, .0040f); if (Taken(x, z) || Vector2.Distance(new(x, z), Guest) < .25f) continue; var u = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * l; var at = new Vector3(x, ground + w + .004f, z); s.Rod(at - u, at + u, w, 6, 4, .3f, 4, n, new(R(-.01f, .01f), 0, R(-.01f, .01f)), .4f); }
    }
    /// <summary>One lantern stands at the foot of the tree, one hangs from a post behind the guest.</summary>
    public Vector3[] Lamps => [Deer > 0 ? DeerFoot + new Vector3(-.13f, .004f, .30f) : new(Tree.X + .150f, ground + .004f, Tree.Y + .330f), new(Guest.X - .165f, ground + .330f, Guest.Y - .300f)];

    /// <summary>All of it, piece by piece: one mesh holds no more than 65,536 points. Only what can be seen from there is drawn; from far away one coat of thicker hair will do.</summary>
    public ForwardMesh[] Meshes(string hash, float x, float distance)
    {
        if (made is not null) return Seen(); var c = new Vector3(Box.X, ground + .006f, Box.Y);
        Lazy<ForwardMesh> One(string name, Action<CampShape> draw) => new(() => { var s = new CampShape(); draw(s); return s.Mesh("kitchen-" + name, hash); });
        var rack = Matrix4x4.CreateScale(1.12f) * Matrix4x4.CreateRotationX(-.06f) * Matrix4x4.CreateRotationY(-1.22f) * Matrix4x4.CreateTranslation(c + new Vector3(-.036f, .034f, -.112f)); var haunch = Matrix4x4.CreateScale(.93f) * Matrix4x4.CreateRotationX(.10f) * Matrix4x4.CreateRotationZ(.24f) * Matrix4x4.CreateRotationY(-.52f) * Matrix4x4.CreateTranslation(c + new Vector3(.008f, .080f, -.034f));
        // Hung by the hock, the sawn end down, its outer side to the cook.
        var hung = Matrix4x4.CreateScale(1.05f) * Matrix4x4.CreateRotationZ(-MathF.PI / 2) * Matrix4x4.CreateRotationY(-MathF.PI / 2 + .55f) * Matrix4x4.CreateTranslation(Hang() + new Vector3(0, -.163f * 1.05f, 0)); float bx = Box.X, tx = Hang().X;
        made = [(One("box", Crate), bx, .40f, -1, "cnf"), (One("straw", Straw), bx, .2f, -1, "cn"), (One("letter", s => Letter(s, new(-.225f, fire.Top + .0008f, .165f), .22f)), -.22f, .1f, -1, "cnf"), (One("hearth", Stones), Hearth.X, .25f, -1, "cnf"), (One("fuel", Fuel), Hearth.X, .25f, -1, "cnf"), (One("tree", Trunk), Tree.X + .2f, .5f, -1, "cnf"), (One("ends", Ends), 0, 9, -1, "cnf"),
            
            (One("onions-2", s => Onions(s, Matrix4x4.CreateScale(.80f) * Matrix4x4.CreateRotationY(.42f) * Matrix4x4.CreateTranslation(c + new Vector3(-.082f, .036f, .070f)), new Random(5))), bx, .2f, 1, "cnf"),
            (One("haunch", s => Haunch(s, haunch)), bx, .2f, 1, "cnf"), (One("haunch-hide", s => HaunchHide(s, haunch)), bx, .2f, 1, "cnf"), .. Enumerable.Range(1, 3).Select(n => (One($"haunch-hair-{n}", s => HaunchHair(s, haunch)), bx, .2f, 1, "cn")),
            (One("hung", s => Haunch(s, hung)), tx, .2f, 0, "cnf"), (One("hung-hide", s => HaunchHide(s, hung)), tx, .2f, 0, "cnf"), .. Enumerable.Range(1, 3).Select(n => (One($"hung-hair-{n}", s => HaunchHair(s, hung)), tx, .05f, 0, "c")), (One("hung-hair-mid", s => HaunchHair(s, hung, 21000, 1.7f)), tx, .2f, 0, "n"), (One("hung-hair-far", s => HaunchHair(s, hung, 9000, 2.4f)), tx, .2f, 0, "f")];
        if (Deer > 0) made = [.. made.Where(m => m.X != Tree.X + .2f && m.X != tx && m.X != Hearth.X), .. DeerParts().Select(p => (One(p.Name, p.Draw), Tree.X + .3f, 1.5f, -1, "cnf"))];
        // What can come into the picture is made now, not while one goes by; the rest, as the other box, only when it is asked for.
        foreach (var m in made) if ((m.Haul < 0 || m.Haul == Haul) && m.At != "f") _ = m.Mesh.Value;
        return Seen();
        ForwardMesh[] Seen() { char at = distance < .9f ? 'c' : distance < 1.6f ? 'n' : 'f'; float half = distance * (at == 'c' ? .46f : .60f); return [.. made!.Where(m => (m.Haul < 0 || m.Haul == Haul) && m.At.Contains(at) && MathF.Abs(m.X - x) < m.Half + half).Select(m => m.Mesh.Value).Where(m => !Less.Any(w => w.Length > 0 && m.Id.Contains(w)))]; }
    }
    /// <summary>What burns under the flat stone.</summary>
    public IEnumerable<(Vector3 At, float Tall, float Wide, float Strong, float Seed)> Flames() { for (int n = 0; n < (Hunt ? 0 : 5); n++) yield return (new(Hearth.X - .066f + n * .033f, ground + .016f, Hearth.Y + .070f + .012f * (n % 2)), .062f + .012f * (n * 3 % 5) / 5, .015f, .75f, .13f + n * .17f); }
}
