using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// A hunter's camp built from what lies around: a flat rock to cut on, green sticks on four forked stakes as a grate, stones, charred branches
/// and litter of the forest floor. Kinds, in whole steps of the first picture coordinate: 0 coal, 1 log, 2 stone, 3 soil, 4 green stick,
/// 5 litter in its own colour, 6 the dark behind it all, 7 twig in the fire, 8 worked dry wood, 10 steel.
/// </summary>
internal sealed class CampShape
{
#if WEB
    // Small analytic descriptions. The render thread expands them into meshes.
    internal List<float>? Guides;
    internal void Guide(float type, Vector3 position, params ReadOnlySpan<float> data)
    {
        Guides ??= [];
        Guides.Add(type); Guides.Add(position.X); Guides.Add(position.Y); Guides.Add(position.Z);
        foreach (float value in data) Guides.Add(value);
    }
#endif
    public readonly List<ForwardVertex> V = []; public readonly List<uint> I = []; public readonly List<Vector4> C = [];
    public void Face(float kind, Vector4 colour, params ReadOnlySpan<Vector3> p) { var n = Vector3.Normalize(Vector3.Cross(p[1] - p[0], p[2] - p[0])); uint s = (uint)V.Count; foreach (var q in p) { V.Add(new(q, n, new(kind, 0))); C.Add(colour); } for (uint k = 2; k < p.Length; k++) I.AddRange([s, s + k - 1, s + k]); }
    /// <summary>A grid of points that share smooth normals; the first direction may close on itself.</summary>
    public void Smooth(int across, int down, Func<int, int, Vector3> at, float kind, Vector4 colour, bool closed)
    {
        var p = new Vector3[(across + 1) * (down + 1)]; var n = new Vector3[p.Length]; for (int b = 0; b <= down; b++) for (int a = 0; a <= across; a++) p[b * (across + 1) + a] = at(closed ? a % across : a, b); uint s = (uint)V.Count;
        for (int b = 0; b < down; b++) for (int a = 0; a < across; a++) { int i = b * (across + 1) + a, j = i + across + 1; foreach (var (x, y, z) in new[] { (i, i + 1, j + 1), (i, j + 1, j) }) { var f = Vector3.Cross(p[y] - p[x], p[z] - p[x]); n[x] += f; n[y] += f; n[z] += f; I.AddRange([s + (uint)x, s + (uint)y, s + (uint)z]); } }
        if (closed) for (int b = 0; b <= down; b++) { int i = b * (across + 1), j = i + across; n[i] = n[j] = n[i] + n[j]; }
        for (int i = 0; i < p.Length; i++) { V.Add(new(p[i], n[i].LengthSquared() > 1e-20f ? Vector3.Normalize(n[i]) : Vector3.UnitY, new(kind, 0))); C.Add(colour); }
    }
    /// <summary>A stick or log. Bend moves its middle, taper thins its far end, rough makes it knotty.</summary>
    public void Rod(Vector3 a, Vector3 b, float radius, int around, float kind, float rough = 0, int along = 1, int seed = 0, Vector3 bend = default, float taper = 0, Vector4? colour = null)
    {
        var way = Vector3.Normalize(b - a); var x = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) < .9f ? Vector3.UnitY : Vector3.UnitX)); var y = Vector3.Cross(way, x); uint s = (uint)V.Count; var tint = colour ?? Vector4.One; float length = Vector3.Distance(a, b);
        for (int k = 0; k <= along; k++) for (int n = 0; n <= around; n++) { float t = k / (float)along; var (si, co) = MathF.SinCos((n % around) * MathF.Tau / around); var o = x * co + y * si; float r = radius * (1 - taper * t) * (1 + rough * (MeatJuice.Patch(new Vector3(co * 1.3f + seed * 3.1f, si * 1.3f, k * .7f), 1) - .5f)); V.Add(new(Vector3.Lerp(a, b, t) + bend * (4 * t * (1 - t)) + o * r, o, new(kind + Math.Min(.45f, t * length), n / (float)around))); C.Add(tint); }
        for (int k = 0; k < along; k++) for (int n = 0; n < around; n++) { uint i = s + (uint)(k * (around + 1) + n), j = i + (uint)around + 1; I.AddRange([i, i + 1, j + 1, i, j + 1, j]); }
        for (int end = 0; end < 2; end++) { uint m = (uint)V.Count; var n0 = end == 0 ? -way : way; V.Add(new(end == 0 ? a : b, n0, new(kind, 2))); C.Add(tint); for (int n = 0; n <= around; n++) { V.Add(V[(int)(s + (end == 0 ? 0 : along * (around + 1)) + n)] with { Normal = n0, Uv = new(kind, 2) }); C.Add(tint); } for (uint n = 0; n < around; n++) I.AddRange(end == 0 ? [m, m + 2 + n, m + 1 + n] : [m, m + 1 + n, m + 2 + n]); }
    }
    /// <summary>Takes away everything before a plane and closes the cut with a colour, if there is one. Mend: also where the outline has a gap.</summary>
    public void Part(Vector3 way, float from, Vector4? inside, float kind, bool mend)
    {
        var v = V.ToArray(); var c = C.ToArray(); var idx = I.ToArray(); V.Clear(); C.Clear(); I.Clear(); var kept = new Dictionary<uint, uint>(); var next = new Dictionary<(int, int, int), (Vector3 From, Vector3 To)>();
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 2e5f), (int)MathF.Round(p.Y * 2e5f), (int)MathF.Round(p.Z * 2e5f)); float Off(uint i) => Vector3.Dot(way, v[i].Position) - from;
        uint Keep(uint i) { if (kept.TryGetValue(i, out uint k)) return k; k = (uint)V.Count; V.Add(v[i]); C.Add(c[i]); return kept[i] = k; }
        uint Between(uint a, uint b) { if (a > b) (a, b) = (b, a); float x = Off(a), y = Off(b), t = x / (x - y); uint k = (uint)V.Count; V.Add(new(Vector3.Lerp(v[a].Position, v[b].Position, t), Vector3.Normalize(Vector3.Lerp(v[a].Normal, v[b].Normal, t) + new Vector3(0, 1e-6f, 0)), Vector2.Lerp(v[a].Uv, v[b].Uv, t))); C.Add(Vector4.Lerp(c[a], c[b], t)); return k; }
        for (int n = 0; n < idx.Length; n += 3)
        {
            var t = new[] { idx[n], idx[n + 1], idx[n + 2] }; var into = new List<uint>(4); uint? leaves = null, enters = null;
            for (int k = 0; k < 3; k++) { uint a = t[k], b = t[(k + 1) % 3]; bool ina = Off(a) > 0, inb = Off(b) > 0; if (ina) into.Add(Keep(a)); if (ina != inb) { uint m = Between(a, b); into.Add(m); if (ina) leaves = m; else enters = m; } }
            for (int k = 2; k < into.Count; k++) I.AddRange([into[0], into[k - 1], into[k]]); if (leaves is { } l && enters is { } e && Key(V[(int)l].Position) != Key(V[(int)e].Position)) next.TryAdd(Key(V[(int)e].Position), (V[(int)e].Position, V[(int)l].Position)); // the face lies on the other side of that edge
        }
        if (inside is not { } colour) return;
        while (next.Count > 0)
        {
            // Begin where nothing leads to, so that an open outline is walked from its end.
            var ends = next.Values.Select(p => Key(p.To)).ToHashSet(); var at = next.Keys.Where(k => !ends.Contains(k)).Cast<(int, int, int)?>().FirstOrDefault() ?? next.Keys.First(); var first = at; var ring = new List<Vector3>(); while (next.Remove(at, out var step)) { ring.Add(step.From); at = Key(step.To); if (!next.ContainsKey(at) && at != first) ring.Add(step.To); }
            if (ring.Count < 4 || at != first && !mend) continue; var middle = ring.Aggregate(Vector3.Zero, (s, p) => s + p) / ring.Count; uint m = (uint)V.Count; V.Add(new(middle, -way, new(kind, 0))); C.Add(colour); foreach (var p in ring) { V.Add(new(p, -way, new(kind, 0))); C.Add(colour with { X = colour.X * .80f, Y = colour.Y * .78f, Z = colour.Z * .75f }); }
            for (uint k = 0; k < ring.Count; k++) { uint a = m + 1 + k, b = m + 1 + (k + 1) % (uint)ring.Count; bool front = Vector3.Dot(Vector3.Cross(V[(int)a].Position - middle, V[(int)b].Position - middle), -way) > 0; I.AddRange(front ? [m, a, b] : [m, b, a]); }
        }
    }
    /// <summary>A lump with flat broken faces.</summary>
    public void Chunk(Vector3 at, Vector3 half, Quaternion turn, Random r, float kind, Vector4 colour, float broken = .5f)
    {
        Span<Vector3> c = stackalloc Vector3[8]; for (int n = 0; n < 8; n++) c[n] = at + Vector3.Transform(half * new Vector3((n & 1) * 2 - 1, (n >> 1 & 1) * 2 - 1, (n >> 2) * 2 - 1) * (new Vector3(1.05f - broken) + broken * new Vector3(r.NextSingle(), r.NextSingle(), r.NextSingle())), turn);
        foreach (var (a, b, d, e) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) }) { Face(kind, colour, c[a], c[b], c[d]); Face(kind, colour, c[a], c[d], c[e]); }
    }
    /// <summary>A stone, round or, with a large power, blocky.</summary>
    public void Stone(Vector3 at, Vector3 half, int seed, float power = 2, int fine = 14)
    {
        Smooth(fine, fine * 2 / 3, (a, b) => { var (sb, cb) = MathF.SinCos(b * MathF.PI / (fine * 2 / 3)); var (sa, ca) = MathF.SinCos(a * MathF.Tau / fine); var d = new Vector3(sb * ca, cb, sb * sa); float block = MathF.Pow(MathF.Pow(MathF.Abs(d.X), power) + MathF.Pow(MathF.Abs(d.Y), power) + MathF.Pow(MathF.Abs(d.Z), power), -1 / power); return at + d * half * block * (1 + .6f * (MeatJuice.Patch(d * 1.2f + new Vector3(seed * 3.7f, 0, 0), 1) - .5f)); }, 2, Vector4.One, true);
    }
    /// <summary>A rock with a level top, wide enough to work on.</summary>
    public void Table(float halfX, float halfZ, float top, float ground, Vector4? burnt = null, bool natural = false)
    {
        var rings = new (float Out, float Down)[] { (0, 0), (.5f, 0), (.93f, 0), (.985f, .0015f), (1.005f, .007f), (1.02f, .022f), (1.0f, .045f), (1.03f, .075f), (1.02f, .110f), (1.05f, .160f) };
        Smooth(96, rings.Length - 1, (a, b) => { var (s, c) = MathF.SinCos(a * MathF.Tau / 96); float r = MathF.Pow(MathF.Pow(MathF.Abs(c), 9) + MathF.Pow(MathF.Abs(s), 9), -1 / 9f); var (o, d) = rings[b]; float chip = b < 2 ? 0 : (MeatJuice.Patch(new Vector3(c * 5, d * 28, s * 5), 1) - .5f) * (c > .75f ? .022f : .05f) * Math.Min(1, b / 4f) + (MeatJuice.Patch(new Vector3(c * 17, d * 60, s * 17), 1) - .5f) * .016f * Math.Min(1, b / 4f); if (natural)
            {
                // Keep the flat centre for the blade. Break up the straight sides of the slab.
                r = MathF.Pow(MathF.Pow(MathF.Abs(c), 5) + MathF.Pow(MathF.Abs(s), 5), -.2f);
                float theta = a * MathF.Tau / 96;
                chip += Math.Min(1, b * .34f) * (.024f * MathF.Sin(5 * theta) +
                    .019f * MathF.Cos(9 * theta) + .012f * MathF.Sin(16 * theta + d * 15));
            }
            return new(c * r * halfX * (o + chip), Math.Max(ground - .02f, top - d), s * r * halfZ * (o + chip)); }, 2, burnt ?? Vector4.One, true);
    }
    public ForwardMesh Mesh(string id, string hash) => new(id, [.. V], [.. I], hash, "MeatCamp") {
        VertexColors = [.. C]
#if WEB
        , Guides = Guides?.ToArray()
#endif
    };
}

internal sealed class MeatCamp(MeatFire fire)
{
    private static float Range(Random r, float lo, float hi) => lo + (hi - lo) * r.NextSingle();

    public MeatDish? Dish; public MeatLarder? Larder;
    /// <summary>What stands still.</summary>
    public ForwardMesh Still(string hash, Vector2 table)
    {
        var s = new CampShape(); var r = new Random(3); var (middle, half, top, ground) = (fire.Middle, fire.Half, fire.Top, fire.Ground); float x0 = middle.X - half.X + .006f, x1 = middle.X + half.X, z0 = middle.Y - half.Y + .010f, z1 = middle.Y + half.Y - .010f;
        s.Table(table.X, table.Y, top, ground);
        // The grate: green sticks side by side on two poles, the poles in forked stakes.
        if (fire.Stake) { }
        else if (fire.Spit) foreach (float x in new[] { x0, x1 + .020f })
        {
            float high = top + MeatSpit.High; var neck = new Vector3(x, high - MeatSpit.Thick - .010f, middle.Y); s.Rod(new(x + Range(r, -.010f, .010f), ground - .02f, middle.Y + Range(r, -.010f, .010f)), neck, .0095f, 11, 4, .3f, 8, 50 + (int)(x * 40), default, .15f);
            foreach (int side in new[] { -1, 1 }) s.Rod(neck - new Vector3(0, .006f, 0), neck + new Vector3(0, .030f + .014f * r.NextSingle(), side * .0175f), .0062f, 9, 4, .25f, 5, 70 + side, new(0, -.002f, side * .003f), .25f);
        }
        else {
        int k = 0; for (float x = middle.X - MeatFire.Pitch * 5.5f; x < middle.X + half.X - .008f; x += MeatFire.Pitch, k++) { float a = .0040f + .0008f * r.NextSingle(); s.Rod(new(x + Range(r, -.002f, .002f), top - a, z0 - Range(r, .012f, .040f)), new(x + Range(r, -.002f, .002f), top - a * .9f, z1 + Range(r, .012f, .045f)), a, 9, 4, .22f, 14, k, new(Range(r, -.0014f, .0014f), 0, 0), .12f); }
        foreach (float z in new[] { z0, z1 })
        {
            s.Rod(new(x0 - .012f, top - .0165f, z), new(x1 + .035f, top - .0170f, z), .0078f, 11, 4, .25f, 14, 30 + (int)(z * 90), new(0, -.0015f, 0), .1f);
            foreach (float x in new[] { x0, x1 })
            {
                var neck = new Vector3(x + Range(r, -.003f, .003f), top - .036f, z); s.Rod(new(neck.X + Range(r, -.010f, .010f), ground - .02f, z + Range(r, -.010f, .010f)), neck, .0095f, 11, 4, .3f, 8, 50 + (int)(x * 40 + z * 70), default, .15f);
                foreach (int side in new[] { -1, 1 }) s.Rod(neck - new Vector3(0, .006f, 0), neck + new Vector3(0, .027f + .016f * r.NextSingle(), side * .0165f), .0062f, 9, 4, .25f, 5, 70 + side, new(0, -.002f, side * .003f), .25f);
            }
        }
        }
        // Flat stones on edge throw the heat back; smaller ones close the ring.
        foreach (var (a, wide, tall, lean) in new[] { (-1.95f, .105f, .060f, .20f), (-1.05f, .088f, .070f, .16f), fire.Stake ? (-.52f, .056f, .052f, .24f) /* the right side is free for the sticks */ : (-.10f, .080f, .052f, .24f) }) { var o = new Vector3(MathF.Cos(a) * .200f, 0, MathF.Sin(a) * .235f); s.Chunk(new Vector3(middle.X, ground + tall * .85f, middle.Y) + o, new(wide, tall, .012f), Quaternion.CreateFromYawPitchRoll(MathF.Atan2(-o.X, -o.Z), -lean, Range(r, -.12f, .12f)), r, 2, Vector4.One, .42f); }
        for (int n = 0; n < 9; n++) { float a = .55f + n * .30f; if (MathF.Cos(a) < -.55f) continue; float size = Range(r, .8f, 1.25f); if (fire.Open && Vector2.Distance(new(middle.X + MathF.Cos(a) * .200f, middle.Y + MathF.Sin(a) * .232f), fire.Hearth) < .115f) continue; s.Stone(new(middle.X + MathF.Cos(a) * .200f, ground + .010f, middle.Y + MathF.Sin(a) * .232f), new Vector3(.034f, .024f, .030f) * size, n, 3.2f); }
        // Litter: dead leaves, broken twigs, chips, a few pebbles.
        bool Free(float x, float z, float near) { if (MeatKitchen.On && MeatKitchen.Taken(x, z)) return false; float u = (x - middle.X) / .17f, w = (z - middle.Y) / .20f; return u * u + w * w > near && !(MathF.Abs(x) < table.X * 1.05f && MathF.Abs(z) < table.Y * 1.05f) && !(Larder is { } finds && Vector2.Distance(new(x, z), finds.Leaves) < .13f) && !(Larder is { } steel && Vector2.Distance(new(x, z), new(steel.Pot.X, steel.Pot.Z)) < .12f) && !(Dish is { } d && Vector2.Distance(new(x, z), d.Trunk) < MeatDish.Stump * 1.12f) && !(Dish is { Seat: { } seat } && (Vector2.Distance(new(x, z), seat) < MeatDish.SeatWide * 1.20f || Vector2.Distance(new(x, z), Dish.Stool) < MeatDish.StoolWide * 1.12f)); }
        (float X, float Z) Spot(float reach) { while (true) { float a = r.NextSingle() * MathF.Tau, d = .15f + reach * MathF.Pow(r.NextSingle(), .7f), x = middle.X * .7f + MathF.Cos(a) * d, z = MathF.Sin(a) * d; if (z < 1.3f && Free(x, z, 1.7f)) return (x, z); } }
        for (int n = 0; n < 900; n++)
        {
            var (x, z) = Spot(1.5f); float size = Range(r, .012f, .030f), turn = r.NextSingle() * MathF.Tau, curl = Range(r, .1f, .55f), high = Range(r, .001f, .012f); var u = new Vector3(MathF.Cos(turn), Range(r, -.25f, .25f), MathF.Sin(turn)) * size; var w = new Vector3(-MathF.Sin(turn), Range(r, -.3f, .3f), MathF.Cos(turn)) * size * Range(r, .35f, .6f); var up = new Vector3(0, size * curl, 0); var at = new Vector3(x, ground + high, z);
            float dry = r.NextSingle(); var colour = new Vector4(Vector3.Lerp(new(.105f, .050f, .024f), new(.25f, .165f, .085f), dry * dry) * Range(r, .6f, 1.1f), 1); float twist = Range(r, -.7f, .7f), skew = Range(r, .75f, 1.3f);
            // A pointed oval, folded along its rib and rolled up towards tip and edge.
            Vector3 On(int step, int side) { float t = step / 5f, wide = MathF.Sin(MathF.PI * MathF.Pow(t, skew)) * (step is 0 or 5 ? 0 : 1); var across = Vector3.Normalize(w) * w.Length() + new Vector3(0, twist * (t - .5f) * w.Length(), 0); return at + u * (2 * t - 1) + across * (wide * side) + up * ((2 * t - 1) * (2 * t - 1) * .7f + wide * .8f * MathF.Abs(side)); }
            s.Smooth(2, 5, (a, b) => On(b, a - 1), 5, colour, false);
        }
        for (int n = 0; n < 650; n++) { var (x, z) = Spot(.95f); float a = r.NextSingle() * MathF.Tau, l = Range(r, .004f, .014f), w = Range(r, .001f, .0035f), h = Range(r, .0005f, .004f); var u = new Vector3(MathF.Cos(a), Range(r, -.2f, .2f), MathF.Sin(a)) * l; var v = new Vector3(-MathF.Sin(a), Range(r, -.3f, .3f), MathF.Cos(a)) * w; var o = new Vector3(x, ground + h + .001f, z); s.Face(5, new(new Vector3(.20f, .135f, .080f) * Range(r, .3f, 1), 1), o - u - v, o - u + v, o + u + v, o + u - v); }
        for (int n = 0; n < 90; n++) { var (x, z) = Spot(1.2f); float a = r.NextSingle() * MathF.Tau, l = Range(r, .03f, .11f), w = Range(r, .0012f, .0040f); var u = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * l; s.Rod(new Vector3(x, ground + w + Range(r, 0, .006f), z) - u, new Vector3(x, ground + w + Range(r, 0, .016f), z) + u, w, 6, 4, .3f, 4, n, new(Range(r, -.01f, .01f), 0, Range(r, -.01f, .01f)), .4f); }
        for (int n = 0; n < 70; n++) { var (x, z) = Spot(1.4f); s.Stone(new(x, ground, z), new Vector3(.005f, .003f, .006f) * Range(r, .7f, 2.4f), n + 40, 2, 9); }
        for (int n = 0; n < 24; n++) { float x = -2.6f + n * .23f + .2f * r.NextSingle(), z = -2.0f - 2.4f * r.NextSingle(), w = Range(r, .035f, .095f); s.Rod(new(x, ground - .02f, z), new(x + Range(r, -.15f, .15f), ground + 2.4f, z), w, 14, 1, .25f, 10, n + 20); }
        s.Face(3, Vector4.One, new(-3, ground, -5), new(-3, ground, 1.5f), new(3, ground, 1.5f), new(3, ground, -5));
        if (fire.Open) for (int n = 0; n < 4; n++) { var at = fire.Stone(n); float rise = (fire.HearthTop - ground) / 2 + .003f; s.Stone(new(at.X, ground + rise - .006f, at.Y), new(.025f, rise, .024f), n + 20, 3.4f); }
        if (fire.Net) Grate(s);
        Dish?.Still(s); return s.Mesh("camp", hash);
    }

    internal void Grate(CampShape s)
    {
        float top = fire.Top, ground = fire.Ground;
        var own = new Random(41); var (c, h) = (fire.NetMiddle, MeatFire.NetHalf); int k = 0; // sticks from front to back on two poles, the poles in forked stakes
        for (float x = c.X - MeatFire.Pitch * 5; x < c.X + h.X; x += MeatFire.Pitch, k++) { float a = .0038f + .0008f * own.NextSingle(); s.Rod(new(x + Range(own, -.0015f, .0015f), top - a, c.Y - h.Y - Range(own, .006f, .020f)), new(x + Range(own, -.0015f, .0015f), top - a, c.Y + h.Y + Range(own, .006f, .020f)), a, 9, 4, .22f, 8, k, new(Range(own, -.001f, .001f), 0, 0), .12f); }
        foreach (float z in new[] { c.Y - h.Y + .008f, c.Y + h.Y - .008f })
        {
            s.Rod(new(c.X - h.X - .035f, top - .0155f, z), new(c.X + h.X + .035f, top - .0160f, z), .0070f, 11, 4, .25f, 12, 30 + (int)(z * 90), new(0, -.0012f, 0), .1f);
            foreach (int way in new[] { -1, 1 }) { var neck = new Vector3(c.X + way * (h.X + .018f), top - .034f, z); s.Rod(new(neck.X + way * .012f, ground - .02f, z), neck, .0080f, 11, 4, .3f, 8, 60 + way, default, .15f); foreach (int side in new[] { -1, 1 }) s.Rod(neck - new Vector3(0, .006f, 0), neck + new Vector3(0, .026f + .012f * own.NextSingle(), side * .0145f), .0052f, 9, 4, .25f, 5, 70 + side, new(0, -.002f, side * .003f), .25f); }
        }
    }

    private readonly record struct Piece(int From, int To, Vector3 Middle, float Heat, float Sink, float Burnt);
    private CampShape? wood; private readonly List<Piece> pieces = []; private ForwardMesh? bed; private float drawn = -1; private int sent;
    /// <summary>What burns: branches, twigs, coals. Colours carry heat and how far each piece is charred; they are sent again a few times a second.</summary>
    public ForwardMesh Bed(string hash, int beat, Func<Vector3, float> flare, float time)
    {
        var (middle, ground, strength) = (fire.Middle, fire.Ground, fire.Strength);
        if (wood is null)
        {
            wood = new(); var r = new Random(12); void Add(Vector3 at, float heat, float sink, float burnt, Action draw) { int from = wood.V.Count; draw(); pieces.Add(new(from, wood.V.Count, at, heat, sink, burnt)); } var m = new Vector3(middle.X, ground, middle.Y);
            Vector3 On(float a, float d) => new(middle.X + MathF.Cos(a) * d * .125f, 0, middle.Y + MathF.Sin(a) * d * .150f);
            for (int n = 0; n < 330; n++)
            {
                float a = r.NextSingle() * MathF.Tau, d = MathF.Sqrt(r.NextSingle()) * 1.06f, size = Range(r, .0040f, .0095f); var at = On(a, d); at.Y = fire.Embers(at.X, at.Z) - .005f + .008f * r.NextSingle(); var turn = Quaternion.Normalize(new(r.NextSingle() - .5f, r.NextSingle() - .5f, r.NextSingle() - .5f, r.NextSingle() - .5f));
                Add(at, Math.Clamp(1.40f - d, .1f, 1) * Range(r, .5f, 1.05f), .055f, 1, () => wood.Chunk(at, new(size * Range(r, 1, 1.7f), size * .75f, size), turn, r, 0, Vector4.One));
            }
            // Twigs burnt to pale ash keep their shape until something touches them.
            for (int n = 0; n < 120; n++)
            {
                float a = r.NextSingle() * MathF.Tau, d = MathF.Pow(r.NextSingle(), .3f) * 1.14f, turn = r.NextSingle() * MathF.Tau, l = Range(r, .012f, .036f), w = Range(r, .0014f, .0042f); var at = On(a, d); at.Y = fire.Embers(at.X, at.Z) + Range(r, .001f, .010f); var u = new Vector3(MathF.Cos(turn), Range(r, -.25f, .25f), MathF.Sin(turn)) * l;
                Add(at, Math.Clamp(1.1f - d, .05f, 1) * Range(r, .25f, 1), .055f, 1, () => wood.Rod(at - u, at + u, w, 7, 7, .4f, 5, n, new(Range(r, -.006f, .006f), Range(r, 0, .006f), Range(r, -.006f, .006f)), .3f));
            }
            // Kindling set up like a tent.
            for (int n = 0; n < 26; n++) { float a = n * 2.4f, d = Range(r, .45f, .75f); var foot = On(a, d) with { Y = ground + .002f }; var tip = On(a + Range(r, 2.7f, 3.5f), Range(r, .02f, .16f)) with { Y = ground + Range(r, .055f, .085f) }; Add(Vector3.Lerp(foot, tip, .6f), .7f, 0, .85f, () => wood.Rod(foot, tip, Range(r, .0018f, .0040f), 7, 7, .35f, 6, n + 200, new(0, .004f, 0), .3f)); }
            foreach (var (a, near, far, thick) in MeatFire.Logs)
            {
                var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); Vector3 p = m + d * near + new Vector3(0, .046f, 0), q = m + d * far + new Vector3(0, thick * .8f, 0); Add(p, .8f, 0, 1, () => wood.Rod(p, q, thick, 18, 1, .35f, 14, (int)(a * 10), new(0, .004f, 0)));
            }
        }
        if (bed is not null && beat - sent < 5) return bed; sent = beat;
        var tint = new Vector4[wood.V.Count]; float grown = Math.Clamp(strength * 1.25f - .15f, 0, 1); bool moved = drawn != grown; var v = moved ? wood.V.ToArray() : bed!.Vertices;
        for (int n = 0; n < pieces.Count; n++)
        {
            var p = pieces[n]; float breath = .80f + .30f * MathF.Sin(time * 1.7f + p.Middle.X * 70) * MathF.Sin(time * 1.1f + p.Middle.Z * 55 + n), glow = Math.Clamp(p.Heat * breath * strength + .5f * flare(p.Middle), 0, 1); var c = new Vector4(Math.Max(.051f, glow), Math.Max(.051f, p.Sink > 0 ? 1 : p.Burnt * Math.Clamp(strength * 1.6f, 0, 1)), 1, 1); float down = p.Sink * (1 - grown), fold = p.Sink > 0 ? 1 : p.Burnt < 1 ? 1 - .55f * grown : 1;
            for (int i = p.From; i < p.To; i++) { tint[i] = c; if (moved && (down > 0 || fold < 1)) { var q = v[i].Position; q.Y = ground + (q.Y - ground) * fold - down; v[i] = v[i] with { Position = q }; } }
        }
        drawn = grown; return bed = new ForwardMesh("embers", v, bed is null ? [.. wood.I] : bed.Indices, hash, "MeatCamp") { VertexColors = tint };
    }

    public static readonly string Glsl = """
        varying vec3 vWorldPosition;
        varying vec3 vNormal;
        varying vec3 vViewDirection;
        """ + "\n" + MeatFire.Fast + "\n" + """
        // Distance to the nearest crack of a field of cells.
        float cracks(vec2 p) {
            vec2 i = floor(p), f = fract(p); float a = 9.0, b = 9.0;
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
                vec2 g = vec2(float(x), float(y)), d = g + 0.12 + 0.76 * textureLod(noise, (i + g + 0.5) / 256.0, 0.0).xy - f; float s = dot(d, d);
                if (s < a) { b = a; a = s; } else if (s < b) { b = s; }
            }
            return sqrt(b) - sqrt(a);
        }
        // The noise lives on a grid. Turned out of the world's axes, finer layers show no rows on a face that stands upright.
        vec3 aslant(vec3 p) { return vec3(dot(p, vec3(0.36, 0.48, -0.80)), dot(p, vec3(-0.80, 0.60, 0.0)), dot(p, vec3(0.48, 0.64, 0.60))); }
        // Both the soil and the fallen leaves catch the light of the grate and the sunken fire.
        float fireBounce(vec3 p, vec2 hearth) {
            vec2 fire = p.xz - hearth;
            float warm = 1.0 / (1.0 + 11.0 * dot(fire, fire));
            if (p.y < -0.20) {
                vec2 pole = vec2(max(0.0, abs(p.x - 0.29) - 0.56), p.z + 2.115);
                warm += smoothstep(0.2, 0.54, -p.y) / (1.0 + 10.0 * dot(pole, pole));
            }
            return warm;
        }
        // Mist under the moon: palest low down and behind the hung deer, so near trunks stand dark against it.
        // The sky, the far trunks and the last of the ground all fade into this same colour.
        vec3 nightMist(vec3 p) {
            vec2 way = p.xz - vec2(-0.50, -0.52);
            float toward = dot(way, vec2(-0.12, -0.993)) / max(0.01, length(way));
            float glow = (0.18 + 0.82 * smoothstep(0.45, 1.0, toward)) * (1.0 - smoothstep(-0.55, 1.75, p.y));
            return vec3(0.01715, 0.01785, 0.01887) + vec3(0.0115, 0.0185, 0.0270) * glow;
        }
        void main() {
            // Carried wood uses local metres. The platter packs its width into the same material slot.
            vec3 p = vWorldPosition; bool own = vColor.b < 0.95 && vUv.x > 7.9 && vUv.x < 8.6;
            bool platter = own && vColor.b < 0.82;
            if (platter) p = vec3(vUv.y / 3.0, vWorldPosition.y + 0.0553, (vUv.x - 8.2) * 5.0);
            else if (own) p = vec3(vUv.y / 3.0, 0.02, (vUv.x - 8.2) + 0.480);
            vec3 t = aslant(p), n = normalize(vNormal), face = n, c = vec3(0.0), e = vec3(0.0); float kind = floor(vUv.x + 0.02), run = max(0.0, vUv.x - kind), rough = 0.88, big = 0.5, mid = 0.5, fine = 0.5, far = length((p.xz - vec2(0.425, 0.0)) / vec2(0.125, 0.150));
            // HuntWithPlate uses the hunt slab's RGBA for the footprint.
            bool terrain = kind > 1.5 && kind < 3.5;
            bool underPlate = terrain && kind < 2.5 && vColor.a < 0.97;
            vec2 hearth = vec2(0.425, 0.0);
            if (terrain && vColor.r < 0.999) {
                if (vColor.b < 0.01) hearth = vec2(-12.0, -12.0);
                else if (underPlate) hearth = vec2(0.100, -0.645);
                else hearth += (vColor.rg - 1.0) * 2.0;
                far = length((p.xz - hearth) / vec2(0.125, 0.150));
            }
            float pixel = max(length(dFdx(vWorldPosition)), length(dFdy(vWorldPosition)));
            // The night curve clips below 0.01637. Match the bottom of the sky to the last metre of ground.
            vec3 night = nightMist(p);
            bool timber = kind > 0.5 && kind < 1.5 && vColor.r > 0.99 && vColor.g > 0.99 && vUv.y < 2.5 && (p.x < -0.35 || p.z < -1.5 || vColor.b < 0.75);
            if (timber) {
                // Stretch all three scales with the grain. Let the coarser layers bend the fissures.
                big = fast(p * vec3(25.0, 4.0, 25.0));
                mid = fast(p * vec3(83.0, 9.0, 83.0) + 1.6 * big);
                if (pixel < 0.004) fine = fast(p * vec3(330.0, 58.0, 330.0) + 1.6 * mid);
            } else if (kind < 5.5 || kind > 6.5) {
                big = fast(p * 38.0);
                if (!terrain || pixel < 0.008) mid = fast(t * 140.0);
                if ((kind < 4.5 || kind > 5.5) && (!terrain || pixel < 0.0035)) {
                    fine = fast(aslant(t) * 520.0);
                    if (terrain) fine = mix(fine, 0.5, smoothstep(0.0010, 0.0035, pixel));
                }
            }
            if (kind < 0.5) {
                // Coals: black blocks, grey ash where air cools them, light in the cracks.
                float heat = vColor.r, gap = cracks(p.xz * 190.0 + p.y * 130.0), ash = smoothstep(0.35, 0.75, 0.45 * mid + 0.55 * fine + 0.32 * n.y);
                float glow = clamp(heat * (1.15 - 0.85 * ash) + 0.35 * heat * (1.0 - smoothstep(0.0, 0.16, gap)) + 0.35 * (big - 0.5), 0.0, 1.0); glow *= glow;
                c = mix(vec3(0.004), vec3(0.055, 0.050, 0.047), ash); rough = 1.0; materialMetallic = 1.0;
                e = mix(vec3(1.4, 0.060, 0.003), vec3(3.2, 0.72, 0.075), smoothstep(0.20, 0.95, glow)) * glow * 1.3 + vec3(0.052, 0.040, 0.034) * ash * (0.3 + 0.7 * fine) * (0.3 + heat);
            } else if (timber) {
                float distanceOut = length(p.xz - vec2(-0.50, -0.52));
                // Only the distant trees carry this tint. The fire supports still catch the fire.
                float haze = vColor.b < 0.75 ? 1.0 : 0.0;
                float grain = 0.60 * mid + 0.32 * big + 0.08 * fine;
                float split = (1.0 - smoothstep(0.012, 0.048, abs(grain - 0.48))) * (1.0 - smoothstep(0.001, 0.004, pixel));
                float flake = smoothstep(0.26, 0.75, 0.70 * grain + 0.30 * fine) * (1.0 - 0.94 * split);
                c = mix(vec3(0.007, 0.003, 0.002), vec3(0.095, 0.043, 0.016), flake) * (1.0 - haze);
                face = normalize(n + vec3(-n.z, 0.0, n.x) * (grain - 0.48) * 1.4);
                vec3 light = vec3(0.10, -0.05, -0.645) - p;
                if (p.z < -1.55) light = vec3(clamp(p.x, -0.29, 0.87), -0.43, -2.115) - p;
                float orange = (0.18 + max(0.0, dot(face, light / max(0.01, length(light))))) / (1.0 + 2.4 * dot(light, light));
                orange *= 1.0 - smoothstep(1.0, 1.90, length(light));
                float moon = max(0.0, dot(face, vec3(-0.75, 0.20, 0.62)));
                vec3 bark = vec3(0.012, 0.011, 0.010) + vec3(0.013, 0.008, 0.005) * flake;
                bark += (vec3(0.003, 0.005, 0.009) * moon + vec3(0.135, 0.044, 0.008) * orange) * (0.12 + 1.28 * flake);
                vec3 shadow = vec3(0.01605, 0.01635, 0.01685) + vec3(0.00045, 0.00070, 0.0011) * moon * (0.40 + flake);
                e = mix(bark, mix(shadow, night, 0.80 * smoothstep(1.90, 4.60, distanceOut)), haze);
                materialMetallic = mix(0.64, 1.0, haze);
                rough = 1.0;
            } else if (kind < 1.5) {
                bool poleLog = p.z < -1.0 && abs(vColor.b - 0.08) < 0.01 && vColor.g > 0.97;
                if (poleLog) far = 0.24 + 0.24 * big;
                float here = vColor.g > 0.99 && vColor.r > 0.99 ? 0.0 : vColor.g, inner = 1.0 - smoothstep(0.35, 1.05, far + 0.5 * (big - 0.5)), burnt = here * (1.0 - smoothstep(0.95, 1.55, far + 0.8 * (big - 0.5)));
                float ridge = fast(vec3(vUv.y * 40.0, run * 60.0 + 3.0 * mid, big * 3.0)), ring = 0.5 + 0.5 * sin(900.0 * length(p.xy) + 5.0 * big);
                vec3 bark = mix(vec3(0.022, 0.015, 0.010), vec3(0.115, 0.082, 0.056), smoothstep(0.25, 0.8, 0.65 * ridge + 0.35 * fine)); if (vUv.y > 1.5) bark = mix(vec3(0.22, 0.145, 0.082), vec3(0.34, 0.235, 0.140), ring); if (vUv.y > 2.5) {
                    // The sawn top of the stump: uneven yearly rings, greyed by weather, split from the heart outward.
                    vec2 o = p.xz - vec2(0.015, 0.480); float r = length(o) * (1.0 + 0.10 * (fast(p * 11.0) - 0.5)), turn = atan(o.y, o.x) * 2.0690, year = 0.65 * fast(vec3(r * 330.0, 3.5, 5.5)) + 0.35 * fast(vec3(r * 900.0, 9.5, 2.5));
                    float ray = floor(turn), lot = textureLod(noise, vec2(ray * 7.0 + 40.5, 11.5) / 256.0, 0.0).x, across = (fract(turn) - 0.3 - 0.4 * lot + 0.06 * (big - 0.5)) * length(o) * 0.4833, reach = smoothstep(0.03 + 0.10 * lot, 0.06 + 0.10 * lot, length(o));
                    bark = mix(vec3(0.048, 0.042, 0.036), vec3(0.120, 0.104, 0.086), 0.45 * year + 0.30 * fine + 0.25 * big); bark = mix(bark, vec3(0.008), 0.9 * step(0.47, lot) * reach * (1.0 - smoothstep(0.0003, 0.0004 + 0.010 * length(o), abs(across))));
                }
                // Charcoal breaks across the grain into small blocks.
                float gap = 1.0; if (burnt > 0.0 || here * inner > 0.0) { vec2 field = vUv.y > 1.5 ? p.zy * 150.0 : vec2(vUv.y * 9.0 + 1.6 * big, run * 120.0 + 2.2 * fast(p * 75.0)); gap = cracks(field); } float open = 1.0 - smoothstep(0.01, 0.10 + 0.08 * mid, gap), dust = smoothstep(0.45, 0.85, 0.5 * fine + 0.5 * mid + 0.22 * n.y) * inner;
                vec3 coal = mix(vec3(0.007, 0.0065, 0.0065), vec3(0.17, 0.155, 0.145), 0.75 * dust) * (1.0 - 0.7 * open); c = mix(bark, coal, burnt); rough = mix(0.9, 0.66, burnt * (1.0 - dust)); materialMetallic = 0.85 * burnt * (1.0 - dust);
                if (poleLog) {
                    e = vColor.r * vec3(2.25, 0.32, 0.012) * open * (0.28 + 0.72 * big) * (1.0 - 0.8 * dust);
                    e += vec3(0.096, 0.086, 0.076) * dust * (1.0 - open) * (0.35 + 0.65 * fine);
                }
                else if (p.z < -1.5) e = bark * vec3(0.10, 0.15, 0.26) * (0.15 + max(0.0, dot(n, vec3(-0.75, 0.2, 0.62)))); else e = here * vColor.r * inner * (vec3(1.9, 0.20, 0.010) * open * smoothstep(0.30, 0.75, big) + vec3(0.55, 0.035, 0.002) * smoothstep(0.45, 0.9, big) * (1.0 - 0.6 * dust));
            } else if (kind < 2.5) {
                // Coarse bedding cuts across the slab. A few broken joints have dark centres and chipped lips.
                float bed = fast(vec3(p.x * 5.0 + p.z * 2.0, p.y * 82.0 + p.z * 8.0 + 0.42 * big, p.z * 6.0));
                float chip = 0.0, lip = 0.0;
                if (bed < 0.57 && pixel < 0.006) {
                    vec2 joint = vec2(4.7 * p.x + 1.8 * p.z, 6.5 * p.z - 2.2 * p.x) + p.y * vec2(5.0, 9.0);
                    float gap = cracks(joint + vec2(0.14 * big, 0.09 * mid + 0.11 * bed));
                    float wear = (1.0 - smoothstep(0.30, 0.57, bed)) * (1.0 - smoothstep(0.002, 0.006, pixel));
                    chip = (1.0 - smoothstep(0.002, 0.014 + 0.024 * mid, gap)) * wear;
                    lip = (1.0 - smoothstep(0.018, 0.065, gap)) * wear;
                }
                float fleck = smoothstep(0.63, 0.83, 0.60 * mid + 0.40 * fine);
                c = mix(vec3(0.040, 0.045, 0.052), vec3(0.142, 0.133, 0.118), 0.42 * bed + 0.35 * big + 0.23 * mid);
                c *= (0.70 + 0.60 * fine + 0.24 * lip) * (1.0 - 0.78 * chip);
                c += vec3(0.058, 0.052, 0.043) * fleck;
                c *= 1.0 - 0.72 * (1.0 - smoothstep(1.35, 1.95, far)) * (0.5 + 0.5 * mid);
                rough = clamp(0.88 + 0.20 * (mid - 0.5) - 0.22 * fleck + 0.12 * chip, 0.55, 1.0);
                materialMetallic = 0.30;
                vec3 bump = vec3(mid - 0.5, fine - 0.5, bed - 0.5);
                face = normalize(n + (bump - dot(bump, n) * n) * (0.29 + 0.45 * lip));
                // Warm broken edges facing either fire. The outside of the stone ring still catches skylight.
                if (hearth.y < -0.5 || p.z < -1.75 || (p.z < -0.41 && p.z > -0.88 && abs(p.x - 0.1) < 0.26)) {
                    vec3 toFire = vec3(0.10, 0.06, -0.645) - p;
                    if (p.z < -1.75) toFire = vec3(clamp(p.x, -0.34, 0.92), -0.47, -2.115) - p;
                    float bounce = (0.16 + max(0.0, dot(face, toFire / max(0.01, length(toFire))))) / (1.0 + 11.0 * dot(toFire, toFire));
                    e = (vec3(0.013, 0.014, 0.017) + vec3(0.130, 0.038, 0.005) * bounce) * (0.60 + 0.80 * big) * (1.0 - 0.60 * chip);
                }
                if (underPlate) {
                    // Match the bow of the carver's sides and the round bowl's foot.
                    vec2 offset = p.xz - (vColor.rg - 0.5) * 4.0;
                    float outside = length(offset) - 0.100;
                    if (vColor.a > 0.15) {
                        vec2 size = (vColor.ba - vec2(0.10, 0.20)) * 4.0;
                        float corner = min(0.115, 0.90 * min(size.x, size.y));
                        float taper = min(0.030, 0.16 * size.y);
                        float along = offset.x / size.x;
                        offset.y = (offset.y - 0.008) * (1.0 + taper * along * along / (size.y - taper));
                        outside = length(max(abs(offset) - size + corner, vec2(0.0))) - corner;
                    }
                    float contact = (1.0 - smoothstep(-0.012, 0.048, outside)) * smoothstep(0.04, 0.72, n.y);
                    c *= 1.0 - 0.83 * contact;
                    e *= 1.0 - 0.86 * contact;
                }
            } else if (kind < 3.5) {
                // Packed earth in a scuffed path around the work area, looser and darker at its edges.
                float loam = fast(aslant(p) * 6.5);
                float track = abs(p.x + 0.32 * p.z + 0.13 * (loam - 0.5) + 0.025 * big);
                float worn = 1.0 - smoothstep(0.045, 0.20, abs(track - 0.89));
                float crumbs = smoothstep(0.53, 0.78, 0.46 * big + 0.40 * mid + 0.14 * fine);
                float soil = clamp(0.66 * loam + 0.44 * big + 0.37 * mid + 0.19 * worn - 0.34, 0.0, 1.0);
                c = mix(vec3(0.020, 0.014, 0.010), vec3(0.108, 0.068, 0.037), soil);
                c *= 0.72 + 0.56 * fine + 0.38 * crumbs * (1.0 - worn);
                float ash = 1.0 - smoothstep(0.85, 1.5, far + 0.5 * (big - 0.5));
                c = mix(c, vec3(0.13, 0.115, 0.10) * (0.6 + 0.6 * fine), 0.8 * ash);
                c *= 1.0 - 0.85 * (1.0 - smoothstep(0.80, 1.02, far));
                face = normalize(n + vec3(mid - 0.5, 0.0, big - 0.5) * (0.55 - 0.32 * worn));
                rough = 0.98 - 0.19 * worn;
                if (hearth.y < -0.5) {
                    // Fade both the earth and the lamps before the sky ring starts at radius 4.63.
                    float mist = smoothstep(2.15, 4.20, length(p.xz - vec2(-0.50, -0.52)));
                    vec3 glow = vec3(0.080, 0.026, 0.004) * fireBounce(p, hearth) * (0.55 + 0.85 * soil + 0.22 * crumbs);
                    // Moonlight falls through the crowns in soft patches.
                    float dapple = smoothstep(0.46, 0.66, fast(vec3(p.x * 2.3 + 0.5 * p.z, 1.7, p.z * 2.9)));
                    e = mix(vec3(0.009, 0.010, 0.012) + vec3(0.0045, 0.0068, 0.0098) * dapple * (0.5 + 0.9 * soil) + glow, night, mist);
                    c *= 1.0 - mist;
                    materialMetallic = mist;
                    rough = mix(rough, 1.0, mist);
                    face = normalize(mix(face, vViewDirection, mist));
                }
            } else if (kind < 4.5) {
                // Green wood: thin smooth bark with pale spots, cut ends, browned where the fire reaches it.
                float spot = smoothstep(0.66, 0.76, 0.78 * fast(vec3(vUv.y * 16.0, run * 700.0, p.x * 160.0)) + 0.22 * fine), low = clamp(0.35 - 0.65 * n.y, 0.0, 1.0) * (1.0 - smoothstep(0.55, 1.10, far)); c = mix(vec3(0.042, 0.038, 0.027), vec3(0.108, 0.096, 0.066), 0.45 * mid + 0.25 * big + 0.30 * fast(vec3(vUv.y * 30.0, run * 45.0, 1.0))) * (0.8 + 0.4 * fine); c = mix(c, vec3(0.26, 0.23, 0.17), 0.7 * spot);
                if (vUv.y > 1.5) c = mix(vec3(0.36, 0.28, 0.16), vec3(0.46, 0.38, 0.235), mid); c = mix(c, vec3(0.012, 0.009, 0.007), smoothstep(0.25, 0.75, low + 0.35 * (mid - 0.5)) * 0.92); rough = 0.85; materialMetallic = smoothstep(0.25, 0.75, low);
            } else if (kind < 5.5) {
                c = vColor.rgb * (0.65 + 0.7 * mid); rough = 0.8;
                if (run > 0.20) {
                    float light = fireBounce(p, vec2(0.10, -0.645));
                    c *= vec3(0.46, 0.37, 0.30);
                    e = vec3(0.0215, 0.0186, 0.0175) + vec3(0.054, 0.021, 0.003) * light * (0.73 + 2.0 * vColor.r);
                    rough = 0.98;
                }
            } else if (kind < 6.5) {
                materialMetallic = 1.0; rough = 1.0; face = vViewDirection;
                // World-space canopies meet across the seam. Keep all channels above the night tone curve's black cut.
                float veil = fast(t * 1.15);
                float bough = fast(aslant(t) * 3.7 + 1.4 * veil);
                float leaf = fast(p * 12.8 + 1.7 * bough);
                float crowns = 0.55 * veil + 0.28 * bough + 0.17 * leaf;
                float high = smoothstep(-0.15, 1.6, p.y);
                float opening = (1.0 - smoothstep(0.28, 0.51, crowns)) * smoothstep(0.08, 0.70, p.y);
                float haze = (1.0 - smoothstep(0.02, 1.4, abs(p.y - 0.22))) * (0.58 + 0.42 * bough);
                vec3 woods = mix(vec3(0.0169, 0.0175, 0.0187), vec3(0.0176, 0.0186, 0.0201), 1.0 - crowns);
                woods += vec3(0.00054, 0.00090, 0.00135) * haze;
                vec3 sky = mix(vec3(0.0191, 0.0210, 0.0245), vec3(0.0180, 0.0196, 0.0228), high);
                // A single jittered, round star in a few cells. Its edge fades before reaching a cell boundary.
                vec2 cell = vec2(vUv.y, p.y * 8.7);
                vec2 seed = textureLod(noise, (floor(cell) + 0.5) / 256.0, 0.0).xy;
                vec2 offset = fract(cell) - 0.15 - 0.70 * vec2(seed.y, fract(13.7 * seed.y));
                float star = smoothstep(0.944, 1.0, seed.x) * (1.0 - smoothstep(0.0, 0.0032, dot(offset, offset)));
                sky += vec3(0.075, 0.085, 0.095) * star;
                e = mix(night, mix(woods, sky, opening) + 0.75 * (night - vec3(0.01715, 0.01785, 0.01887)) * (0.45 + 0.75 * bough), smoothstep(0.015, 0.66, p.y + 0.07 * (0.5 - bough)));
            } else if (kind < 7.5) {
                float heat = vColor.r, burnt = vColor.g, gap = cracks(vec2(vUv.y * 5.0, run * 330.0)), ash = smoothstep(0.30, 0.62, 0.5 * mid + 0.5 * fine + 0.20 * n.y), open = 1.0 - smoothstep(0.02, 0.20, gap);
                vec3 raw = mix(vec3(0.065, 0.043, 0.026), vec3(0.20, 0.145, 0.092), 0.6 * mid + 0.4 * fine), gone = mix(vec3(0.010), vec3(0.34, 0.325, 0.31), ash) * (1.0 - 0.6 * open); c = mix(raw, gone * mix(1.0, 0.32, clamp(1.4 - far, 0.0, 1.0)), smoothstep(0.1, 0.8, burnt)); rough = 0.95;
                e = burnt * heat * heat * (vec3(2.0, 0.24, 0.014) * open + vec3(0.75, 0.05, 0.003) * smoothstep(0.5, 0.8, big));
            } else if (platter) {
                // Two knots in the plank. Run the long fibres around them,
                // keeping the end grain and the tool marks in local metres.
                vec2 board = (vColor.bg - vec2(0.40, 0.50)) / vec2(0.30, 0.42);
                vec2 scale = vec2(7.0, 8.0) + abs(p.xz) * vec2(23.0, 42.0);
                vec2 knotA = (board - vec2(-0.39, 0.63)) * scale;
                vec2 knotB = (board - vec2(0.66, -0.34)) * scale * 1.24;
                vec2 knot = dot(knotA, knotA) < dot(knotB, knotB) ? knotA : knotB;
                float rad = length(knot) * (0.86 + 0.28 * mid);
                float across = p.z + 0.014 * sin(p.x * 6.7 + p.z * 11.0) + 0.004 * big
                    - 0.032 * knot.y * (1.0 - smoothstep(0.0, 2.8, rad));
                float year = fast(vec3(p.x * 2.4, across * 54.0, 4.0));
                float fibre = fast(vec3(p.x * 9.5, across * 300.0 + 2.4 * year, 6.0));
                float growth = sin(360.0 * across + 6.0 * year + 0.8 * mid);
                float endWood = smoothstep(0.84, 0.99, abs(board.x));
                float endRing = length(vec2(0.93 * p.z + 0.028, p.y + 0.041));
                growth = mix(growth, sin(645.0 * endRing + 3.0 * year + 0.90 * big), endWood);
                float detail = 1.0 - smoothstep(0.0018, 0.005, pixel);
                float dark = smoothstep(0.38 + 0.50 * year, 1.0, growth) * detail;
                float worn = smoothstep(0.58, 0.88, year * 0.72 + big * 0.28);
                float grain = 0.58 * year + 0.26 * fibre + 0.16 * fine;
                c = mix(vec3(0.125, 0.042, 0.012), vec3(0.52, 0.293, 0.112), grain);
                c *= 1.0 - 0.25 * dark - 0.28 * worn - 0.15 * endWood;
                c *= 1.0 - (1.0 - smoothstep(0.23, 1.25, rad)) * (0.65 + 0.21 * sin(rad * 21.0));
                // Short uneven gouges catch the fire on the shoulders and high lip.
                float rim = smoothstep(0.013, 0.046, p.y);
                float cut = sin(232.0 * p.x + 197.0 * p.z + 3.0 * big + 0.9 * mid);
                c *= (0.60 + 0.40 * smoothstep(-0.30, 0.81, n.y)) * (1.0 + 0.12 * rim * cut);
                face = normalize(n + vec3(0.10, 0.03, 0.08) * rim * cut + vec3(0.0, 0.0, 0.06 * (fibre - 0.5)));
                rough = 0.58 + 0.16 * fibre - 0.10 * worn;
            } else if (kind < 9.0) {
                // Dry split wood, scorched where vColor.g is low.
                float grain = fast(vec3(vUv.y * 24.0, run * 14.0, 2.0) + p * vec3(12.0, 160.0, 160.0)), line = 0.5 + 0.5 * sin(p.z * 1500.0 + 6.0 * big); c = mix(vec3(0.23, 0.150, 0.082), vec3(0.42, 0.305, 0.185), 0.55 * grain + 0.25 * line + 0.2 * mid); if (own) { float year = fast(vec3(p.x * 7.0, (p.z + 0.020 * big + 0.010 * sin(p.x * 21.0)) * 210.0, 4.0)); c = mix(vec3(0.33, 0.225, 0.125), vec3(0.56, 0.425, 0.265), 0.60 * year + 0.20 * mid + 0.20 * fine); } c = mix(vec3(0.012, 0.009, 0.007), c, smoothstep(0.1, 0.9, vColor.g)); if (!own) e = vec3(2.2, 0.28, 0.016) * smoothstep(0.1, 1.0, vColor.r) * step(vColor.r, 0.995) * (0.4 + 0.6 * fine);
            } else if (kind > 18.5) {
                // A camp pot of thin steel that has hung over many fires: black outside with baked soot, tinted by the heat above it, bare at the rim and inside.
                bool inside = vColor.r > 0.75; float around = atan(n.z, n.x), high = clamp(vUv.y / 0.074, 0.0, 1.0), line = fast(vec3(around * 5.0, vUv.y * 1500.0, 3.0)), smear = fast(vec3(around * 2.6, 1.5, 4.0)), lick = fast(vec3(around * 7.0, high * 2.0, 8.0));
                float soot = inside ? 0.0 : (1.0 - smoothstep(0.80, 0.93, high + 0.16 * (lick - 0.5) + 0.10 * (mid - 0.5))) * (1.0 - 0.55 * smoothstep(0.72, 0.84, 0.55 * smear + 0.45 * mid)); if (vColor.g > 0.10) soot = 0.35;
                float hot = inside ? 0.0 : (1.0 - smoothstep(0.66, 0.90, high)) * (1.0 - soot); vec3 steel = vec3(0.30, 0.345, 0.41) * (0.86 + 0.20 * line); steel *= mix(vec3(1.0), mix(vec3(0.95, 0.66, 0.34), vec3(0.42, 0.46, 0.72), smoothstep(0.35, 0.75, lick)), 0.25 * hot); if (inside) steel *= 0.50 + 0.24 * smoothstep(0.10, 0.75, high);
                // Rolled steel draws every reflection out along the wall: the night above, the fire on one side.
                vec3 v = normalize(vViewDirection), r = reflect(-v, normalize(n + 0.05 * vec3(line - 0.5, 0.0, 0.5 - line))); float up = smoothstep(-0.25, 0.95, r.y), fire = pow(max(0.0, dot(normalize(vec3(r.x, 0.0, r.z) + 0.0001), normalize(vec3(0.35, 0.0, -0.94)))), 5.0);
                vec3 seen = mix(vec3(0.020, 0.018, 0.017), vec3(0.120, 0.135, 0.165), up) * (0.35 + 1.30 * smear) + vec3(0.40, 0.21, 0.085) * fire * (inside ? 0.35 : 1.0) * (0.25 + 0.75 * smear) * (1.0 - 0.6 * up); float streak = smoothstep(0.62, 0.80, smear) * (0.6 + 0.4 * line); seen += vec3(0.150, 0.160, 0.185) * streak;
                if (inside) {
                    // The wall keeps the fire out: what lights the inside comes in over the rim, from the lantern and the sky. The lamps of the scene know no walls, so it is worked out here.
                    vec3 lamp = normalize(vec3(-0.20, 0.62, 0.36) - p); float open = 0.45 + 0.55 * high, turned = 0.45 + 0.55 * max(0.0, dot(n, lamp)), gleam = pow(max(0.0, dot(normalize(vec3(r.x, 0.35 * r.y, r.z) + 0.0001), normalize(vec3(lamp.x, 0.35 * lamp.y, lamp.z)))), 9.0);
                    e = vec3(0.250, 0.244, 0.232) * open * turned * (0.80 + 0.30 * line) + vec3(0.34, 0.32, 0.29) * gleam * (0.5 + 0.7 * smear) + vec3(0.070, 0.038, 0.016) * high * high * max(0.0, dot(n, normalize(vec3(0.425, 0.2, 0.0) - p)));
                }
                c = mix(steel, mix(vec3(0.009, 0.0088, 0.0088), vec3(0.028, 0.0225, 0.019), smoothstep(0.55, 0.85, big * 0.6 + lick * 0.4)), 0.96 * soot); materialMetallic = 1.0; /* soot: hardly a gleam of its own */ rough = mix(0.36 + 0.10 * fine, 0.78 + 0.18 * mid, soot); if (inside) c *= 0.10; else e = seen * steel * (1.0 - soot) * 1.15 + seen * 0.030 * soot;
            } else if (kind > 17.5) {
                // Mushrooms and herbs carry their own colour.
                c = min(vColor.rgb * (0.84 + 0.32 * fine), vec3(0.95)); rough = clamp(2.0 * run, 0.24, 0.95);
                // They are thin or pale and moist: light goes about in them, so that the side away from the fire is not black.
                float near = 1.0 / (1.0 + 7.0 * dot(p - vec3(0.425, 0.05, 0.0), p - vec3(0.425, 0.05, 0.0))); e = c * (vec3(0.110, 0.115, 0.110) * (0.45 + 0.55 * n.y) + vec3(0.110, 0.080, 0.050) * near);
                if (vUv.y > 29.5 && vUv.y < 35.5) {
                    // Grit and ash follow the existing noise. No ember lattice.
                    float grit = smoothstep(0.61, 0.80, 0.75 * fine + 0.25 * mid);
                    if (vUv.y < 31.0) {
                        c *= 0.66 + 0.43 * mid + 0.26 * fine + 0.39 * grit;
                        rough = max(rough, 0.83);
                    } else {
                        float hot = clamp(vUv.y - 34.0, 0.0, 1.0);
                        float glow = smoothstep(0.075, 0.32, vColor.r - vColor.g);
                        c *= 0.74 + 0.52 * fine;
                        c += vec3(0.24, 0.23, 0.225) * hot * grit * (1.0 - glow);
                        e += vec3(0.34, 0.062, 0.008) * hot * glow * (0.25 + 0.75 * mid);
                    }
                }
                if (vUv.y > 8.5 && vUv.y < 23.5) {
                    // A single blade, all the way from the bank through the fold to the plate.
                    float u = (run - 0.46) / 0.40, v = vUv.y - 10.0;
                    bool wetLeaf = v > 6.0;
                    if (wetLeaf) v -= 8.0;
                    bool reed = v > 2.0;
                    if (reed) v -= 4.0;
                    float side = abs(v);
                    float phase = reed ? v * (5.4 + 0.56 * u) : u * 5.6 - 1.36 * side - 0.66 * side * side + 0.12 * v;
                    float spine = 1.0 - smoothstep(0.004, 0.026, side);
                    float branch = (1.0 - smoothstep(0.005, 0.045, abs(fract(phase + 0.5) - 0.5))) * (1.0 - smoothstep(0.75, 1.0, side));
                    float detail = 1.0 - smoothstep(0.0013, 0.0045, pixel);
                    float vein = 0.65 * spine + detail * 0.45 * branch;
                    c *= vec3(1.0) + vec3(1.10, 1.0, 0.87) * vein;
                    // Thin meniscus. The front advances slightly up the veins.
                    // A low roughness and the tilt at the edge do most of the work.
                    float level = vColor.a + 0.13 * vein + 0.085 * (mid - 0.5) + 0.058 * (big - 0.5);
                    float pool = smoothstep(0.46, 0.54, level);
                    float bead = 1.0 - smoothstep(0.0, 0.054, abs(level - 0.5));
                    c *= mix(vec3(1.0), vec3(1.19, 0.83, 0.80), pool);
                    rough = mix(wetLeaf ? 0.29 : 0.50, 0.145, pool) + 0.075 * (fine - 0.5);
                    face = normalize(mix(n, vec3(0.0, 1.0, 0.0), pool * 0.72) + vec3(0.09, 0.0, -0.19) * bead);
                    float rim = 1.0 - smoothstep(0.0, 0.017, 1.0 - side);
                    float warm = max(0.0, dot(face, normalize(vec3(-0.75, 0.83, -0.55))));
                    e += c * vec3(0.25, 0.18, 0.086) * (warm + 0.43 * rim);
                    e += vec3(0.19, 0.16, 0.11) * bead * smoothstep(0.41, 0.68, mid);
                }
                if (vUv.y < -1.9 && p.z > -0.48) {
                    float fringe = 1.0 - smoothstep(0.08, 0.49, abs(dot(n, vViewDirection)));
                    float ear = smoothstep(3.91, 3.995, -vUv.y);
                    float towards = smoothstep(-0.80, 0.36, 0.48 * n.y - n.z + 0.37 * n.x);
                    e += vec3(0.60, 0.215, 0.038) * max(fringe, ear) * (0.31 + 0.69 * towards);
                }
            } else {
                // A hunter's knife. The second coordinate runs from the edge to the back; its slope in the world tells which way the ground face leans.
                bool wooden = vUv.x > 15.0; float high = vUv.y; vec3 wx = dFdx(p), wy = dFdy(p); float hx = dFdx(high), hy = dFdy(high); vec3 r1 = cross(wy, n), r2 = cross(n, wx); vec3 rise = (hx * r1 + hy * r2) * sign(dot(wx, r1)); rise /= max(length(rise), 1e-9);
                if (wooden) {
                    float grain = fast(vec3(run * 9.0 + 0.6 * big, high * 26.0, 5.0)), pore = fast(vec3(run * 60.0, high * 90.0, 2.0)); c = mix(vec3(0.050, 0.021, 0.010), vec3(0.190, 0.092, 0.042), 0.7 * grain + 0.3 * pore); rough = 0.46; face = normalize(n + rise * clamp((high - 0.5) * 3.4, -1.6, 1.6));
                    float pin = min(length(vec2((run - 0.105) * 5.2, high - 0.52)), length(vec2((run - 0.205) * 5.2, high - 0.52))); if (pin < 0.085) { c = vec3(0.50, 0.38, 0.20); materialMetallic = 0.8; rough = 0.35; face = n; }
                } else {
                    // Dark from the forge along the back, ground bright towards the edge, with fine scratches of the stone.
                    float line = 0.36 + 0.02 * (big - 0.5), ground = 1.0 - smoothstep(line - 0.02, line + 0.02, high), keen = 1.0 - smoothstep(0.075, 0.105, high), scratch = fast(vec3(run * 260.0, high * 7.0, 1.0)), skin = 0.55 * mid + 0.45 * fine;
                    c = mix(mix(vec3(0.060, 0.062, 0.068), vec3(0.165, 0.165, 0.172), skin), vec3(0.40, 0.41, 0.43) * (0.80 + 0.35 * scratch), ground); c = mix(c, vec3(0.74, 0.75, 0.77), keen); materialMetallic = 0.62; rough = mix(0.52, 0.30, ground); face = normalize(n - rise * (0.34 * ground + 0.25 * keen) + rise * 0.10 * (scratch - 0.5));
                }
            }
            if (!platter) c /= 1.0 + pow(length(vWorldPosition.xz - vec2(0.425, 0.0)) / 1.1, 3.0);
            if (own) { c *= vColor.r; e *= vColor.r; }
            materialBaseColor = c / max(vColor.rgb, vec3(0.05)); materialRoughness = rough; materialEmission = e; materialWorldNormal = face;
        }
        """;
}
