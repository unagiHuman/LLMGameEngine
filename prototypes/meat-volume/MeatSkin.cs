using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The silverskin: a thin sheet stuck to the outside of the meat, much thinner than a grain can be. It is a cloth of points.
/// A stuck point follows its place on the meat; a pull lifts it a little and, kept up, breaks its bond. Free points hang, lie on the meat and on the board.
/// The sheet does not pull the meat along: it weighs grams and the lump kilograms.
/// </summary>
public sealed class MeatSkin
{
    private const float Strength = 14; private readonly float Spacing = .0042f, Gap = .0010f, fold = .25f, Limit = .00045f, bond = .22f, yield = 1, grip = .010f; private readonly bool fur; private readonly int hairs = 8; private bool Leg => tissue.Volume.Kind is not null; private const int Substeps = 12;
    private readonly MeatSoft soft; private readonly MeatTissue tissue; private int version = -1;
    private readonly List<SurfaceVertex> rest = []; private readonly List<Vector3> x = [], v = [], place = [], up = []; private readonly List<MeatSoft.Hook> hooks = [];
    private readonly List<bool> stuck = []; private readonly List<float> worn = []; private readonly List<(int A, int B, int C)> faces = [];
    /// <summary>Sides that a blade went through. Kept between movements, for a corner parts only when the cut has reached both sides of it.</summary>
    private readonly HashSet<(int, int)> cut = []; private readonly List<(Vector3 A0, Vector3 B0, Vector3 A1, Vector3 B1)> sweeps = []; private bool scored;
    private readonly record struct Link(int A, int B, float Length, float Firm);
    private Link[] links = [], busy = []; private bool[] rim = []; private int[] sheet = []; private bool changed = true;
    private readonly List<(int A, int B)> border = [];
    private readonly List<(int Point, Vector3 Offset)> held = []; private Vector3 hand;

    public bool Fur => fur; public int Points => x.Count; public int Free => stuck.Count(s => !s); public bool Holding => held.Count > 0;

    public MeatSkin(MeatSoft soft, MeatSurface surface, MeatTissue tissue, bool hide = false)
    {
        (this.soft, this.tissue, fur) = (soft, tissue, hide); if (hide) { (Spacing, Gap, fold, Limit, bond, yield, grip) = (.0052f, .0024f, .5f, .0016f, .4f, .04f, .026f); if (Leg) { Spacing = .0072f; hairs = 15; } Wrap(surface); Follow(); for (int n = 0; n < x.Count; n++) x[n] = place[n]; Knit(); return; }
        const int nx = 53, nz = 33; var slot = new int[nx * nz]; Array.Fill(slot, -1);
        var outside = surface.Patches.Values.SelectMany(p => p.Vertices).Where(c => c.Normal.Y > .1f).ToArray();
        var flat = new Vector2[nx * nz]; var inside = new bool[nx * nz];
        for (int k = 0; k < nz; k++) for (int i = 0; i < nx; i++)
        {
            float px = (i - nx / 2) * Spacing, pz = (k - nz / 2) * Spacing; flat[k * nx + i] = new(px, pz);
            inside[k * nx + i] = MathF.Pow(MathF.Abs(px) / .104f, 4) + MathF.Pow(MathF.Abs(pz) / .060f, 4) + .55f * (MeatJuice.Patch(new(px, 0, pz), 42) - .5f) <= .9f;
        }
        var flats = new List<(int A, int B, int C)>(); for (int k = 0; k + 1 < nz; k++) for (int i = 0; i + 1 < nx; i++)
        {
            int a = k * nx + i, b = a + 1, c = a + nx + 1, d = a + nx; if (((i ^ k) & 1) == 0) { Flat(a, d, c); Flat(a, c, b); } else { Flat(a, d, b); Flat(b, d, c); }
        }
        void Flat(int a, int b, int c) { if (inside[a] && inside[b] && inside[c]) flats.Add((a, b, c)); }
        // The grid's steps along the rim are smoothed away, and the inner points follow.
        var count2 = new Dictionary<(int, int), int>(); foreach (var (a, b, c) in flats) foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) }) { var key = p < q ? (p, q) : (q, p); count2[key] = count2.GetValueOrDefault(key) + 1; }
        var beside = new Dictionary<int, List<int>>(); var border = new Dictionary<int, List<int>>(); foreach (var ((p, q), n) in count2) { Put(beside, p, q); if (n == 1) Put(border, p, q); }
        static void Put(Dictionary<int, List<int>> d, int p, int q) { d.TryAdd(p, []); d.TryAdd(q, []); d[p].Add(q); d[q].Add(p); }
        for (int round = 0; round < 12; round++) { var next = (Vector2[])flat.Clone(); foreach (var (n, list) in beside) { var near = border.TryGetValue(n, out var l) ? l : list; Vector2 mean = default; foreach (int m in near) mean += flat[m]; next[n] = Vector2.Lerp(flat[n], mean / near.Count, .5f); } flat = next; }
        foreach (int n in beside.Keys)
        {
            float px = flat[n].X, pz = flat[n].Y; double hi = .09, lo = 0; if (MeatShapes.Haunch(new(px, hi, pz)) < 0 || MeatShapes.Haunch(new(px, lo, pz)) > 0) continue;
            for (int k = 0; k < 30; k++) { double mid = (hi + lo) / 2; if (MeatShapes.Haunch(new(px, mid, pz)) > 0) hi = mid; else lo = mid; }
            var p = new Vector3(px, (float)hi, pz); var near = outside.MinBy(c => Vector3.DistanceSquared(c.Position, p)); if (Vector3.Distance(near.Position, p) > .004f) continue;
            const double e = .0005; double At(double a, double b, double c) => MeatShapes.Haunch(new(px + a, hi + b, pz + c)); var normal = Vector3.Normalize(new((float)(At(e, 0, 0) - At(-e, 0, 0)), (float)(At(0, e, 0) - At(0, -e, 0)), (float)(At(0, 0, e) - At(0, 0, -e))));
            slot[n] = Add(tissue.Uneven(near with { Position = p, Normal = normal }));
        }
        foreach (var (a, b, c) in flats) Face(slot[a], slot[b], slot[c]);
        void Face(int a, int b, int c) { if (a >= 0 && b >= 0 && c >= 0) faces.Add((a, b, c)); }
        Follow(); for (int n = 0; n < x.Count; n++) x[n] = place[n]; Knit();
    }

    private int Add(SurfaceVertex c) { rest.Add(c); x.Add(c.Position); v.Add(default); place.Add(c.Position); up.Add(c.Normal); hooks.Add(default); stuck.Add(true); worn.Add(0); return x.Count - 1; }

    /// <summary>Takes the places on the moved meat. Call after the meat prepared its drawing; stuck points move along at once.</summary>
    public void Follow()
    {
        bool hang = version != soft.Version; version = soft.Version;
        var smooth = new Vector3[x.Count]; var on = new Vector3[x.Count];
        for (int n = 0; n < x.Count; n++)
        {
            if (hang || hooks[n] == default) hooks[n] = soft.Attach(rest[n]); if (hooks[n].Cell < 0) { if (stuck[n]) { stuck[n] = false; changed = true; } continue; }
            (on[n], up[n]) = soft.DeformNow(hooks[n], rest[n].Normal);
        }
        // Thick hide bridges the small bends of the meat: neighbours stand off the same way, or the gap below would stretch it.
        for (int turn = 0; fur && turn < 3; turn++) { for (int n = 0; n < x.Count; n++) smooth[n] = up[n] * 2; foreach (var l in links) if (l.Firm == 1) { smooth[l.A] += up[l.B]; smooth[l.B] += up[l.A]; } for (int n = 0; n < x.Count; n++) if (smooth[n].LengthSquared() > 1e-6f) up[n] = Vector3.Normalize(smooth[n]); }
        for (int n = 0; n < x.Count; n++)
        {
            if (hooks[n].Cell < 0) continue; var normal = up[n]; var p = on[n] + normal * Gap; if (stuck[n]) x[n] += p - place[n]; place[n] = p;
        }
        if (links.Length > 0) Part();
    }

    /// <summary>A triangle whose corners sit on two lumps that move apart stays whole on the lump that has two of them.</summary>
    private void Part()
    {
        var made = new Dictionary<(int, int), int>(); int count = faces.Count;
        for (int f = 0; f < count; f++)
        {
            var t = faces[f]; if (!stuck[t.A] || !stuck[t.B] || !stuck[t.C]) continue; bool ab = Long(t.A, t.B), bc = Long(t.B, t.C), ca = Long(t.C, t.A); if (!ab && !bc && !ca) continue;
            // The odd corner is the one away from the shortest side.
            float lab = Vector3.Distance(x[t.A], x[t.B]), lbc = Vector3.Distance(x[t.B], x[t.C]), lca = Vector3.Distance(x[t.C], x[t.A]); int pa = soft.PieceAt(rest[t.A].Anchor), pb = soft.PieceAt(rest[t.B].Anchor), pc = soft.PieceAt(rest[t.C].Anchor);
            var (odd, kept) = pa == pb && pb != pc ? (t.C, t.A) : pb == pc && pa != pb ? (t.A, t.B) : pa == pc && pa != pb ? (t.B, t.C) : lab <= lbc && lab <= lca ? (t.C, t.A) : lbc <= lca ? (t.A, t.B) : (t.B, t.C);
            var key = (odd, soft.PieceAt(rest[kept].Anchor)); if (!made.TryGetValue(key, out int copy))
            {
                copy = Add(rest[odd] with { Anchor = rest[kept].Anchor }); made[key] = copy; hooks[copy] = soft.Attach(rest[copy]);
                if (hooks[copy].Cell >= 0) { var (p, normal) = soft.DeformNow(hooks[copy], rest[copy].Normal); x[copy] = place[copy] = p + normal * Gap; up[copy] = normal; } else x[copy] = place[copy] = x[kept];
            }
            faces[f] = (t.A == odd ? copy : t.A, t.B == odd ? copy : t.B, t.C == odd ? copy : t.C);
        }
        if (made.Count > 0) Knit();
        bool Long(int a, int b) => soft.PieceAt(rest[a].Anchor) != soft.PieceAt(rest[b].Anchor) || Vector3.Distance(x[a], x[b]) > 1.6f * Vector3.Distance(rest[a].Position, rest[b].Position) + .001f;
    }

    /// <summary>Makes the links anew from the triangles.</summary>
    private void Knit()
    {
        // Shreds of a few triangles beside a cut are not kept.
        var root = Enumerable.Range(0, x.Count).ToArray(); int Find(int n) { while (root[n] != n) n = root[n] = root[root[n]]; return n; }
        foreach (var (a, b, c) in faces) { root[Find(a)] = Find(b); root[Find(b)] = Find(c); } var size = new int[x.Count]; for (int n = 0; n < x.Count; n++) size[Find(n)]++; sheet = [.. root.Select((_, n) => Find(n))];
        if (faces.RemoveAll(f => size[Find(f.A)] <= 12) > 0) { var used = faces.SelectMany(f => new[] { f.A, f.B, f.C }).ToHashSet(); for (int n = 0; n < x.Count; n++) if (!used.Contains(n)) stuck[n] = true; held.RemoveAll(p => !used.Contains(p.Point)); }
        drawn = new bool[x.Count]; foreach (var (a, b, c) in faces) drawn[a] = drawn[b] = drawn[c] = true;
        var sides = new Dictionary<(int, int), (int First, int Second)>();
        foreach (var f in faces) foreach (var (a, b, c) in new[] { (f.A, f.B, f.C), (f.B, f.C, f.A), (f.C, f.A, f.B) }) { var key = a < b ? (a, b) : (b, a); sides[key] = sides.TryGetValue(key, out var s) ? (s.First, c) : (c, -1); }
        border.Clear(); foreach (var f in faces) foreach (var (a, b) in new[] { (f.A, f.B), (f.B, f.C), (f.C, f.A) }) if (sides[a < b ? (a, b) : (b, a)].Second < 0) border.Add((a, b));
        var list = new List<Link>(); rim = new bool[x.Count];
        foreach (var ((a, b), (c, d)) in sides)
        {
            list.Add(new(a, b, Vector3.Distance(rest[a].Position, rest[b].Position), 1)); if (d < 0) { rim[a] = rim[b] = true; continue; }
            list.Add(new(c, d, Vector3.Distance(rest[c].Position, rest[d].Position), fold)); // resists folding a little
        }
        links = [.. list]; changed = true; knitted++;
    }

    /// <summary>What a step of the skin takes, milliseconds, smoothed.</summary>
    public double StepTime { get; private set; }
    public void Step() { long t = System.Diagnostics.Stopwatch.GetTimestamp(); Advance(); StepTime += (System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds - StepTime) * .05; }
    private void Advance()
    {
        Undercut();
        if (changed) { changed = false; busy = Apiece(links.Where(l => (!stuck[l.A] || !stuck[l.B]) && !Sleeps(l.A))); }
        if (fur) Rouse(); soft.Tugs.Clear(); if (busy.Length == 0 && held.Count == 0) return; if (pulls.Length != x.Count) pulls = new Vector3[x.Count]; Array.Clear(pulls); const float h = MeatSoft.StepTime / Substeps; int count = x.Count;
        // The meat below each free point is found once per step.
        var ground = new (Vector3 At, Vector3 Up, bool Any)[count]; var known = new bool[count]; for (int n = 0; n < count; n++) known[n] = !stuck[n] && !Sleeps(n); Parallel.For(0, count, n => { if (known[n]) ground[n] = soft.SkinNear(x[n]); });
        // Hide that lies on its hairy side is held up by the hair.
        var high = new float[count]; if (fur) { var face = new Vector3[count]; foreach (var (a, b, c) in faces) { var n = Vector3.Cross(x[b] - x[a], x[c] - x[a]); face[a] += n; face[b] += n; face[c] += n; } for (int n = 0; n < count; n++) high[n] = Vector3.Dot(face[n], ground[n].Any ? ground[n].Up : Vector3.UnitY) < 0 ? .0065f : 0;
            for (int turn = 0; turn < 3; turn++) { var near = new float[count]; var many = new int[count]; foreach (var l in busy) if (l.Firm == 1) { near[l.A] += high[l.B]; near[l.B] += high[l.A]; many[l.A]++; many[l.B]++; } for (int n = 0; n < count; n++) if (many[n] > 0) high[n] = (high[n] + near[n] / many[n]) / 2; } }
        float push = fur ? .0002f : .0005f; var fingers = held.Select(p => p.Point).ToHashSet(); var was = new Vector3[count]; var load = new float[count]; float tight = 0; var give = new float[count]; for (int n = 0; n < count; n++) give[n] = fingers.Contains(n) ? fur ? .06f : 0 : stuck[n] ? .05f : 1;
        if (fur) Layers(); float drag = fur && held.Count == 0 ? 5 + Math.Min(60, idle * .5f) : 5; // left alone, leather soon stops swinging
        for (int sub = 0; sub < Substeps; sub++)
        {
            // A point freed a moment ago takes part at once; a whole step later it would have been flung away.
            if (changed) { changed = false; busy = Apiece(links.Where(l => (!stuck[l.A] || !stuck[l.B]) && !Sleeps(l.A))); for (int n = 0; n < count; n++) if (!stuck[n] && !known[n] && !Sleeps(n)) { known[n] = true; ground[n] = soft.SkinNear(x[n]); } }
            for (int n = 0; n < count; n++) { was[n] = x[n]; if (known[n] && !stuck[n] && !fingers.Contains(n)) x[n] += (v[n] + new Vector3(0, -9.81f, 0) * h) * h; }
            // The fingers pull only so hard: they wait when the sheet is tight.
            float reach = .0002f * Math.Clamp(1.5f - tight / (fur ? .13f : .12f), fur ? 0 : .03f, 1);
            foreach (var (n, offset) in held) { var pull = (hand + offset - x[n]) * .4f; float l = pull.Length(); if (l > reach) pull *= reach / l; x[n] += pull; }
            Array.Clear(load); if (fur) Apart(give, was); tight = Tighten(give, load); strain = tight; // the sides have the last word, or layers would stretch the hide
            for (int n = 0; n < count; n++)
            {
                if (stuck[n])
                {
                    var away = x[n] - place[n]; float lift = Vector3.Dot(away, up[n]), pull = Math.Max(0, lift) + .35f * (away - up[n] * lift).Length();
                    // The membrane is stronger than what holds it: under a firm pull a stuck point lets go before the sheet stretches.
                    { float beyond = Math.Max(0, load[n] - bond); worn[n] += beyond * yield * (fur ? 1 + 6 * beyond : 1); }
                    if (worn[n] > 1) { stuck[n] = false; changed = true; give[n] = 1; v[n] = default; continue; }
                    if (pull > Limit) { worn[n] += (pull / Limit - 1) * h * 90 * yield; if (worn[n] > 1) { stuck[n] = false; changed = true; give[n] = 1; v[n] = default; continue; } } else worn[n] = Math.Max(0, worn[n] - h * .5f);
                    away *= .15f; if (fur && away.Length() > .0006f) away *= .0006f / away.Length(); x[n] = place[n] + away; continue;
                }
                if (!known[n]) continue; bool touches = false; var (at, face, any) = ground[n];
                if (any) { float deep = (Vector3.DistanceSquared(x[n], place[n]) > .005f * .005f ? fur ? 1.4f : 2.2f : 1.1f) * Gap + high[n] - Vector3.Dot(x[n] - at, face); if (deep > 0 && deep < .012f) { x[n] += face * Math.Min(deep, push); touches = true; } }
                bool board = MathF.Abs(x[n].X) < soft.BoardHalf.X && MathF.Abs(x[n].Z) < soft.BoardHalf.Y; float floor = (board ? soft.BoardTop : soft.TableTop) + (fur ? .0014f : .0007f) + high[n]; if (x[n].Y < floor && x[n].Y > floor - .02f) { var p = x[n]; p.Y = Math.Min(floor, p.Y + push); x[n] = p; touches = true; }
                var speed = (x[n] - was[n]) / h; if (touches) speed *= .80f; speed *= 1 - drag * h; float fast = speed.Length(); if (fast > 1.2f) speed *= 1.2f / fast; v[n] = speed;
            }
        }
        if (changed) { changed = false; busy = Apiece(links.Where(l => (!stuck[l.A] || !stuck[l.B]) && !Sleeps(l.A))); }
        if (fur) Doze();
        // What holds the sheet is the meat: it is pulled the other way, as hard as fingers can pull at most.
        if (!fur || held.Count == 0) { Force = 0; return; } /* a film is too weak to move the lump */ float sum = 0; foreach (var p in pulls) sum += p.Length(); float newton = Math.Min(Strength, sum / Substeps * 2.5f), rate = Force = Force + (newton - Force) * .25f; if (sum < 1e-6f) return;
        // One bond carries little, or soft meat would be drawn out like dough there. What is over spreads to every bond of the same sheet.
        const float most = .05f; int mine = sheet[held[0].Point], bonds = 0; Vector3 over = default; for (int n = 0; n < count; n++) if (stuck[n] && hooks[n].Cell >= 0) { if (sheet[n] == mine) bonds++; pulls[n] *= rate / sum; float one = pulls[n].Length(); if (one > most) { over += pulls[n] * (1 - most / one); pulls[n] *= most / one; } }
        // The last few bonds cannot carry the whole pull.
        if (fur && bonds > 0 && bonds < rate / .4f) { for (int n = 0; n < count; n++) if (stuck[n] && sheet[n] == mine) { stuck[n] = false; v[n] = default; } changed = true; return; }
        if (bonds > 0) over /= bonds; float extra = over.Length(); if (extra > most) over *= most / extra;
        soft.TugVersion = version; for (int n = 0; n < count; n++) if (stuck[n] && hooks[n].Cell >= 0) { var all = pulls[n] + (sheet[n] == mine ? over : default); if (all != default) soft.Tugs.Add((hooks[n], all)); }
    }
    // ---- rest: hide that is left alone comes to a stop, and lies still until something below it moves ----------------
    private bool[] asleep = []; private Vector3[] seen = [], bed = []; private int idle, sinceLook; private readonly Dictionary<int, int> quiet = []; private bool Sleeps(int n) => n < asleep.Length && asleep[n];
    /// <summary>Free points of the hide that lie asleep.</summary>
    public int Sides => links.Count(l => l.Firm == 1);
    public int Dozing => Enumerable.Range(0, x.Count).Count(n => !stuck[n] && Sleeps(n));
    private void Wake() { if (!asleep.Any(a => a)) { idle = 0; return; } Array.Clear(asleep); quiet.Clear(); idle = 0; changed = true; }
    /// <summary>Wakes the hide when fingers or a blade take it, or when the meat under it has moved.</summary>
    private void Rouse()
    {
        int count = x.Count; if (asleep.Length != count) { asleep = new bool[count]; seen = [.. x]; bed = new Vector3[count]; quiet.Clear(); idle = 0; changed = true; }
        if (held.Count > 0 || scored) { Wake(); return; } // from the first cut in the hide to the end of the stroke; a blade in bare meat does not touch hide that lies beside it
        idle++; if (idle % 4 != 0 || !asleep.Any(a => a)) return;
        var moved = new int[1]; int lying = 0; for (int n = 0; n < count; n++) if (asleep[n]) lying++;
        Parallel.For(0, count, n => { if (!asleep[n]) return; bool off = stuck[n] ? Vector3.DistanceSquared(place[n], bed[n]) > .0008f * .0008f : soft.SkinNear(x[n]) is { Any: true } g ? bed[n] == default ? Vector3.Dot(x[n] - g.At, g.Up) < .0005f : Vector3.DistanceSquared(g.At, bed[n]) > .0040f * .0040f : bed[n] != default; if (off) Interlocked.Increment(ref moved[0]); });
        if (moved[0] > Math.Max(3, lying / 40)) Wake();
    }
    /// <summary>A sheet falls asleep when, three times in a row, nine of ten points moved less than a millimetre in a sixth of a second.</summary>
    private void Doze()
    {
        if (held.Count > 0 || ++sinceLook < 10) return; sinceLook = 0; int count = x.Count; if (asleep.Length != count) return; var ways = new Dictionary<int, List<float>>();
        for (int n = 0; n < count; n++) { if (stuck[n] || asleep[n]) continue; if (!ways.TryGetValue(sheet[n], out var list)) ways[sheet[n]] = list = []; list.Add(Vector3.Distance(x[n], seen[n])); seen[n] = x[n]; }
        foreach (var (one, far) in ways)
        {
            far.Sort(); int calm = quiet[one] = far[far.Count * 9 / 10] < .0010f && far[far.Count / 2] < .0006f ? quiet.GetValueOrDefault(one) + 1 : 0; if (calm < 3) continue; changed = true; quiet.Remove(one);
            for (int n = 0; n < count; n++) if (sheet[n] == one) { asleep[n] = true; v[n] = default; bed[n] = stuck[n] ? place[n] : soft.SkinNear(x[n]) is { Any: true } g ? g.At : default; }
        }
    }
    // ---- leather on leather ------------------------------------------------------------------------------------------

    private const float Thick = .0026f, Aware = .0070f; private int[] first = []; private (int Point, int Face, Vector3 Share, sbyte Side)[] layers = [];
    /// <summary>Which points of the hide are close to another part of it, and on which side they came. The side is kept as long as they stay close.</summary>
    private void Layers()
    {
        Leather(); int count = x.Count; if (earlier.Length != count) earlier = [.. x]; if (homeOf != knitted || home.Length != count) { homeOf = knitted; home = [.. rest.Select(r => r.Position)]; } var found = new List<(int, int, Vector3, sbyte)>[count]; Parallel.For(0, count, n =>
        {
            if (stuck[n] || Sleeps(n)) return; var p = x[n]; List<(int, int, Vector3, sbyte)>? own = null; float aware = Aware + Math.Min(.02f, Vector3.Distance(p, earlier[n])); Vector3 lo = p - new Vector3(aware), hi = p + new Vector3(aware);
            for (int i = Of(lo.X); i <= Of(hi.X); i++) for (int j = Of(lo.Y); j <= Of(hi.Y); j++) for (int k = Of(lo.Z); k <= Of(hi.Z); k++) { int slot = Slot(i, j, k); for (int m = starts[slot]; m < starts[slot + 1]; m++)
            {
                int t = lying[m]; var (a, b, c) = faces[t]; if (a == n || b == n || c == n || Vector3.DistanceSquared(home[n], home[a]) < .016f * .016f && sheet[a] == sheet[n]) continue;
                Vector3 at = x[a], e1 = x[b] - at, e2 = x[c] - at, d = p - at, up = Vector3.Cross(e1, e2); float area = up.LengthSquared(); if (area < 1e-14f) continue; float far = Vector3.Dot(d, up) / MathF.Sqrt(area); if (MathF.Abs(far) > aware) continue;
                float w = Vector3.Dot(Vector3.Cross(e1, d), up) / area, u = Vector3.Dot(Vector3.Cross(d, e2), up) / area; if (u < -.05f || w < -.05f || u + w > 1.05f) continue; bool twice = false; for (int o = 0; own is not null && o < own.Count; o++) twice |= own[o].Item2 == t; if (twice) continue;
                (own ??= []).Add((n, t, new(1 - u - w, u, w), Had(n, t) is var side and not 0 ? side : Came(n, t, far)));
            } }
            if (own is not null) found[n] = own;
        });
        var starts1 = new int[count + 1]; for (int n = 0; n < count; n++) starts1[n + 1] = starts1[n] + (found[n]?.Count ?? 0);
        var now = new (int Point, int Face, Vector3 Share, sbyte Side)[starts1[count]]; for (int n = 0; n < count; n++) found[n]?.CopyTo(now, starts1[n]); (layers, first) = (now, starts1); Agree();
        // Over the border to the next triangle the side stays the same.
        earlier = [.. x];
        sbyte Had(int n, int t) { if (first.Length == count + 1) for (int k = first[n]; k < first[n + 1]; k++) if (layers[k].Face == t) return layers[k].Side; return 0; }
        sbyte Came(int n, int t, float far) { if (lastSide.Length == count && lastSide[n] != 0 && lastFace[n] < faces.Count && Vector3.DistanceSquared(rest[faces[lastFace[n]].A].Position, rest[faces[t].A].Position) < .020f * .020f) return lastSide[n]; var (a, b, c) = faces[t]; float then = Vector3.Dot(earlier[n] - earlier[a], Vector3.Cross(earlier[b] - earlier[a], earlier[c] - earlier[a])); return (sbyte)((then != 0 ? then : far) >= 0 ? 1 : -1); }
        if (lastSide.Length != count) { lastSide = new sbyte[count]; lastFace = new int[count]; } Array.Clear(lastSide); foreach (var (n, t, _, side) in layers) (lastSide[n], lastFace[n]) = (side, t);
    }
    /// <summary>A few points that slipped through to the wrong side go back to the side of their neighbours.</summary>
    private void Agree()
    {
        int count = x.Count; if (nextOf != links) { nextOf = links; next = new int[count][]; var lists = new List<int>[count]; foreach (var l in links) if (l.Firm == 1) { (lists[l.A] ??= []).Add(l.B); (lists[l.B] ??= []).Add(l.A); } for (int n = 0; n < count; n++) next[n] = lists[n]?.ToArray() ?? []; }
        var agreed = ((int Point, int Face, Vector3 Share, sbyte Side)[])layers.Clone(); Parallel.For(0, count, n =>
        {
            for (int k = first[n]; k < first[n + 1]; k++)
            {
                var place = home[faces[layers[k].Face].A]; int same = 0, other = 0;
                foreach (int m in next[n]) { int vote = 0; for (int j = first[m]; j < first[m + 1]; j++) if (Vector3.DistanceSquared(home[faces[layers[j].Face].A], place) < .012f * .012f) vote += layers[j].Side; if (vote * layers[k].Side > 0) same++; else if (vote != 0) other++; }
                if (other >= 2 && other > same) agreed[k].Side = (sbyte)-layers[k].Side;
            }
        });
        layers = agreed;
    }
    private Vector3[] home = []; private int homeOf = -1; private int[][] next = []; private Link[]? nextOf;
    private Vector3[] earlier = []; private sbyte[] lastSide = []; private int[] lastFace = [];
    /// <summary>Keeps two layers of leather a thickness apart.</summary>
    private void Apart(float[] give, Vector3[] was)
    {
        foreach (var (n, t, share, side) in layers)
        {
            var (a, b, c) = faces[t]; var up = Vector3.Cross(x[b] - x[a], x[c] - x[a]); float l = up.Length(); if (l < .3f * Vector3.Cross(home[b] - home[a], home[c] - home[a]).Length() || l < 1e-8f) continue; up *= side / l; /* a crushed triangle has no trusty side */ var on = x[a] * share.X + x[b] * share.Y + x[c] * share.Z; float deep = Thick - Vector3.Dot(x[n] - on, up); if (deep <= 0 || deep > .012f) continue;
            float wn = give[n], wa = give[a] * share.X, wb = give[b] * share.Y, wc = give[c] * share.Z, all = wn + wa * share.X + wb * share.Y + wc * share.Z; if (all < .01f) continue;
            float near = -Vector3.Dot(x[n] - was[n] - (x[a] - was[a]) * share.X - (x[b] - was[b]) * share.Y - (x[c] - was[c]) * share.Z, up), stop = Math.Min(Math.Min(deep, .0012f), Math.Max(0, near)) / all, ease = Math.Min(deep - stop * all, .00012f) / all; var move = up * (stop + ease); var free = up * ease;
            x[n] += move * wn; was[n] += free * wn; x[a] -= move * wa; was[a] -= free * wa; x[b] -= move * wb; was[b] -= free * wb; x[c] -= move * wc; was[c] -= free * wc;
        }
    }
    /// <summary>How hard the sheet pulls at the meat now, newtons.</summary>
    public float Force { get; private set; }

    /// <summary>Moves a blade that lies flat under the sheet: bonds in front of its edge part, beginning at a rim or at what already came loose.</summary>
    public int Slide(Vector3 at, Vector3 travel, Vector3 side, float half)
    {
        var under = new List<int>(); int count = 0;
        for (int n = 0; n < x.Count; n++) if (stuck[n] && (held.Count == 0 || sheet[n] == sheet[held[0].Point])) { var d = place[n] - at; /* held up, the sheet leads the blade under itself */ float ahead = Vector3.Dot(d, travel), across = Vector3.Dot(d, side); if (ahead is >= -.012f and <= .008f && MathF.Abs(across) <= half && (d - travel * ahead - side * across).LengthSquared() < .012f * .012f) under.Add(n); }
        if (under.Count == 0) return 0; var near = new HashSet<int>(under); var next = under.ToDictionary(n => n, _ => new List<int>()); var ready = new Queue<int>(under.Where(n => rim[n]));
        foreach (var l in links) if (l.Firm == 1) { bool a = near.Contains(l.A), b = near.Contains(l.B); if (a && b) { next[l.A].Add(l.B); next[l.B].Add(l.A); } else if (a && !stuck[l.B]) ready.Enqueue(l.A); else if (b && !stuck[l.A]) ready.Enqueue(l.B); }
        while (ready.TryDequeue(out int n)) { if (!stuck[n]) continue; stuck[n] = false; changed = true; v[n] = default; count++; foreach (int m in next[n]) ready.Enqueue(m); }
        return count;
    }
    public void LiftBlade() { sweeps.Clear(); scored = false; }

    private float Outside(Vector3 p) => (float)(Leg ? MeatLeg.Outer(new(p.X, p.Y, p.Z)) : MeatShapes.Haunch(new(p.X, p.Y, p.Z)));
    /// <summary>Whether some of the sheet still sticks to this lump.</summary>
    /// <summary>Hide that can be seen still sticks to this lump. Shreds that are no longer drawn, and a patch as small as a finger tip, do not count.</summary>
    public bool Covers(int piece) { int many = 0; for (int n = 0; n < x.Count; n++) if (stuck[n] && n < drawn.Length && drawn[n] && hooks[n].Cell >= 0 && soft.PieceAt(rest[n].Anchor) == piece && ++many > 5) return true; return false; }
    private bool[] drawn = []; // points that some triangle uses

    /// <summary>Lays the hide around the lump from one side over the top to the other: columns along the fibres, rows of even spacing around them.</summary>
    private void Wrap(MeatSurface surface)
    {
        int nx = Leg ? 43 : 39, nz = Leg ? 47 : 61; float shift = Leg ? -.004f : 0; const int turns = 300; var angle = new float[nx, nz]; var ends = new (float Low, float High)[nx];
        Vector3 Out(float px, float turn) { var way = new Vector3(0, MathF.Cos(turn), MathF.Sin(turn)); double lo = 0, hi = .12; for (int n = 0; n < 26; n++) { double mid = (lo + hi) / 2; if (Outside(new Vector3(px, 0, 0) + way * (float)mid) > 0) hi = mid; else lo = mid; } return new Vector3(px, 0, 0) + way * (float)hi; }
        Parallel.For(0, nx, i =>
        {
            float px = (i - nx / 2) * Spacing + shift; var length = new float[turns + 1]; var turn = new float[turns + 1]; int top = turns / 2; for (int n = 0; n <= turns; n++) turn[n] = (n - top) * (2.4f / top);
            var line = turn.Select(t => Out(px, t)).ToArray(); for (int n = top + 1; n <= turns; n++) length[n] = length[n - 1] + Vector3.Distance(line[n], line[n - 1]); for (int n = top - 1; n >= 0; n--) length[n] = length[n + 1] - Vector3.Distance(line[n], line[n + 1]);
            int first = 0, last = turns; float hem = -.020f + .008f * (MeatJuice.Patch(new(px, 0, 0), 60) - .5f); while (line[first].Y < hem) first++; while (line[last].Y < hem) last--; ends[i] = (length[first], length[last]);
            for (int k = 0; k < nz; k++) { float s = (k - nz / 2) * Spacing; int n = Array.FindIndex(length, l => l >= s); if (n < 1) n = s < 0 ? 1 : turns; angle[i, k] = turn[n - 1] + (turn[n] - turn[n - 1]) * Math.Clamp((s - length[n - 1]) / (length[n] - length[n - 1]), 0, 1); }
        });
        var outside = surface.Patches.Values.SelectMany(p => p.Vertices).ToArray(); var points = new SurfaceVertex[nx * nz]; var has = new bool[nx * nz];
        Parallel.For(0, nx * nz, n =>
        {
            int i = n % nx, k = n / nx; float px = (i - nx / 2) * Spacing + shift, s = (k - nz / 2) * Spacing; if (s < ends[i].Low || s > ends[i].High) return;
            var p = Out(px, angle[i, k]); var near = outside.MinBy(c => Vector3.DistanceSquared(c.Position, p)); if (Vector3.Distance(near.Position, p) > .004f) return; const float e = .0005f;
            points[n] = tissue.Uneven(near with { Position = p, Normal = Vector3.Normalize(new(Outside(p + new Vector3(e, 0, 0)) - Outside(p - new Vector3(e, 0, 0)), Outside(p + new Vector3(0, e, 0)) - Outside(p - new Vector3(0, e, 0)), Outside(p + new Vector3(0, 0, e)) - Outside(p - new Vector3(0, 0, e)))) }); has[n] = true;
        });
        var slot = new int[nx * nz]; Array.Fill(slot, -1);
        for (int k = 0; k + 1 < nz; k++) for (int i = 0; i + 1 < nx; i++)
        {
            int a = k * nx + i, b = a + 1, c = a + nx + 1, d = a + nx; if (((i ^ k) & 1) == 0) { Face(a, d, c); Face(a, c, b); } else { Face(a, d, b); Face(b, d, c); }
        }
        void Face(int a, int b, int c) { if (has[a] && has[b] && has[c]) faces.Add((Slot(a), Slot(b), Slot(c))); }
        int Slot(int n) => slot[n] >= 0 ? slot[n] : slot[n] = Add(points[n]);
    }

    /// <summary>
    /// Puts the links in order: the sides between a stuck point and a free one, the other sides in fours, then the folds.
    /// The sheet is parted into eight strips, and each four takes one side of every other four strips, as they follow each other along the sheet: so a pull runs through a whole strip in one turn.
    /// (Sides picked only so that none share a point are quicker still, but then a taut rim gives way like rubber.)
    /// </summary>
    private Link[] Apiece(IEnumerable<Link> some)
    {
        woven = [.. some]; var part = woven.ToLookup(l => l.Firm < 1 ? 2 : stuck[l.A] != stuck[l.B] ? 0 : 1); var folds = Sorted(part[2]).SelectMany(g => g).ToArray(); var free = part[1].ToArray();
        var fours = new List<Link>(free.Length); var odd = new List<Link>(); int strip = free.Length / 8; var taken = new HashSet<int>();
        for (int k = 0; k < strip; k++) for (int side = 0; side < 8; side += 4)
        {
            taken.Clear(); bool apart = true; for (int n = side; n < side + 4; n++) { var l = free[n * strip + k]; apart &= taken.Add(l.A) & taken.Add(l.B); }
            for (int n = side; n < side + 4; n++) (apart ? fours : odd).Add(free[n * strip + k]);
        }
        odd.AddRange(free.Skip(strip * 8)); Link[] first = [.. part[0], .. odd]; single = first.Length; four = fours.Count; return [.. first, .. fours, .. folds];
        List<List<Link>> Sorted(IEnumerable<Link> links)
        {
            var used = new ulong[x.Count]; var groups = new List<List<Link>>();
            foreach (var l in links) { int g = Math.Min(63, System.Numerics.BitOperations.TrailingZeroCount(~(used[l.A] | used[l.B]))); while (groups.Count <= g) groups.Add([]); groups[g].Add(l); used[l.A] |= 1ul << g; used[l.B] |= 1ul << g; }
            if (groups.Count > 63) throw new InvalidOperationException("Too many sides meet in one point of the hide."); return groups;
        }
    }
    private Vector3[] pulls = []; private Link[] woven = []; private int single, four; private Vector4[] spots = [];

    /// <summary>Draws the ends of every busy link towards their distance. Notes how hard each stuck point is pulled and returns the greatest stretch met at the start.</summary>
    private float Tighten(float[] give, float[] load)
    {
        int count = x.Count; if (spots.Length != count) spots = new Vector4[count]; var at = spots; var list = busy; float tight = 0; for (int n = 0; n < count; n++) at[n] = new(x[n], give[n]);
        // The first turn goes along the sheet one by one: it tells how tight the sheet is, which the fingers go by.
        foreach (ref readonly var link in woven.AsSpan()) One(link, 0);
        for (int turn = 1; turn < 6; turn++)
        {
            if (!fur) { for (int k = 0; k < woven.Length; k++) { ref readonly var link = ref woven[turn % 2 == 0 ? k : woven.Length - 1 - k]; if (link.Firm == 1 || turn == 1) One(link, turn); } continue; } // a film is small, and tears where the order says
            if (turn % 2 == 0) { for (int k = 0; k < single; k++) One(list[k], turn); Fours(at, list, single, four, false); }
            else { if (turn == 1) for (int k = list.Length - 1; k >= single + four; k--) One(list[k], turn); Fours(at, list, single, four, true); for (int k = single - 1; k >= 0; k--) One(list[k], turn); }
        }
        // Sides of the hide that are still far too long get more turns. All are looked at each time: one that is drawn in may make its neighbour too long.
        for (int turn = 0, any = 1; fur && any > 0 && turn < 18; turn++)
        {
            any = 0; if (turn % 2 == 0) { for (int k = 0; k < single; k++) Far(list[k], ref any); if (Fours(at, list, single, four, false, true)) any++; } else { if (Fours(at, list, single, four, true, true)) any++; for (int k = single - 1; k >= 0; k--) Far(list[k], ref any); }
        }
        for (int n = 0; n < count; n++) x[n] = at[n].AsVector3(); return tight;

        void Far(in Link link, ref int any)
        {
            ref var a = ref at[link.A]; ref var b = ref at[link.B]; var way = (b - a).AsVector3(); float square = way.LengthSquared(); if (square < TooFar * link.Length * link.Length) return; any++;
            float l = MathF.Sqrt(square), wa = a.W, wb = b.W; if (wa + wb == 0) return; way *= (l - link.Length) / l * 1.2f / (wa + wb); a += new Vector4(way * wa, 0); b -= new Vector4(way * wb, 0);
        }
        void One(in Link link, int turn)
        {
            ref var a = ref at[link.A]; ref var b = ref at[link.B]; var way = (b - a).AsVector3(); float l = way.Length(), off = l - link.Length; if (l < 1e-9f || link.Firm < 1 && off > 0) return;
            float wa = a.W, wb = b.W; if (wa + wb == 0) return; // the meat holds a stuck point, the fingers a pinched one
            if (off > 0) { float part = off / link.Length; bool bond = stuck[link.A] != stuck[link.B]; if (turn == 0 && part > tight && link.Length > .001f && (!fur || bond)) tight = part; if (bond) { load[stuck[link.A] ? link.A : link.B] += part; pulls[stuck[link.A] ? link.A : link.B] += way * ((stuck[link.A] ? part : -part) / l); } }
            // Membrane hardly stretches but folds without effort.
            way *= off / l * (off > 0 ? 1.2f : link.Firm * .5f) / (wa + wb); a += new Vector4(way * wa, 0); b -= new Vector4(way * wb, 0);
        }
    }
    private const float TooFar = 1.06f * 1.06f;
    /// <summary>The same for sides between points that are both free, four at a time; no two of the four share a point. With far, only those that are far too long; returns whether there were any.</summary>
    private static bool Fours(Vector4[] at, Link[] list, int from, int count, bool back, bool far = false)
    {
        ref var p = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(at); Vector128<float> tiny = Vector128.Create(1e-9f), pull = Vector128.Create(1.2f), push = Vector128.Create(.5f), limit = Vector128.Create(TooFar); bool any = false;
        for (int n = 0; n < count; n += 4)
        {
            int k = from + (back ? count - 4 - n : n); ref readonly var l0 = ref list[k]; ref readonly var l1 = ref list[k + 1]; ref readonly var l2 = ref list[k + 2]; ref readonly var l3 = ref list[k + 3];
            ref var a0 = ref Unsafe.Add(ref p, l0.A); ref var a1 = ref Unsafe.Add(ref p, l1.A); ref var a2 = ref Unsafe.Add(ref p, l2.A); ref var a3 = ref Unsafe.Add(ref p, l3.A); ref var b0 = ref Unsafe.Add(ref p, l0.B); ref var b1 = ref Unsafe.Add(ref p, l1.B); ref var b2 = ref Unsafe.Add(ref p, l2.B); ref var b3 = ref Unsafe.Add(ref p, l3.B);
            var (dx, dy, dz, _) = Turned4((b0 - a0).AsVector128(), (b1 - a1).AsVector128(), (b2 - a2).AsVector128(), (b3 - a3).AsVector128());
            var square = dx * dx + dy * dy + dz * dz; var length = Vector128.Create(l0.Length, l1.Length, l2.Length, l3.Length); var chosen = Vector128<float>.AllBitsSet; if (far) { chosen = Vector128.GreaterThan(square, limit * length * length); if (chosen == Vector128<float>.Zero) continue; any = true; }
            var long4 = Vector128.Max(tiny, Vector128.Sqrt(square)); var off = (long4 - length) & chosen; var sum = Vector128.Max(tiny, Vector128.Create(a0.W + b0.W, a1.W + b1.W, a2.W + b2.W, a3.W + b3.W)); /* two pinched points do not move at all */
            var part = off * Vector128.ConditionalSelect(Vector128.GreaterThan(off, Vector128<float>.Zero), pull, push) / (long4 * sum); var (w0, w1, w2, w3) = Turned4(dx * part, dy * part, dz * part, Vector128<float>.Zero);
            a0 += w0.AsVector4() * a0.W; b0 -= w0.AsVector4() * b0.W; a1 += w1.AsVector4() * a1.W; b1 -= w1.AsVector4() * b1.W; a2 += w2.AsVector4() * a2.W; b2 -= w2.AsVector4() * b2.W; a3 += w3.AsVector4() * a3.W; b3 -= w3.AsVector4() * b3.W;
        }
        return any;
    }
    /// <summary>Four points as rows become their x, y, z and w, or back.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<float>, Vector128<float>, Vector128<float>, Vector128<float>) Turned4(Vector128<float> a, Vector128<float> b, Vector128<float> c, Vector128<float> d)
    {
        if (AdvSimd.Arm64.IsSupported) { var e = AdvSimd.Arm64.ZipLow(a, c); var f = AdvSimd.Arm64.ZipLow(b, d); var g = AdvSimd.Arm64.ZipHigh(a, c); var h = AdvSimd.Arm64.ZipHigh(b, d); return (AdvSimd.Arm64.ZipLow(e, f), AdvSimd.Arm64.ZipHigh(e, f), AdvSimd.Arm64.ZipLow(g, h), AdvSimd.Arm64.ZipHigh(g, h)); }
        if (Sse.IsSupported) { var e = Sse.UnpackLow(a, c); var f = Sse.UnpackLow(b, d); var g = Sse.UnpackHigh(a, c); var h = Sse.UnpackHigh(b, d); return (Sse.UnpackLow(e, f), Sse.UnpackHigh(e, f), Sse.UnpackLow(g, h), Sse.UnpackHigh(g, h)); }
        return (Vector128.Create(a[0], b[0], c[0], d[0]), Vector128.Create(a[1], b[1], c[1], d[1]), Vector128.Create(a[2], b[2], c[2], d[2]), Vector128.Create(a[3], b[3], c[3], d[3]));
    }

    private readonly List<(int A, int B, int First, int Second)> pairs = []; private int pairsOf = -1; // the sides between two triangles
    /// <summary>Cuts the sheet where the moving blade edge went through it. The cut runs along the sides of triangles, whose corners first move onto it.</summary>
    public int Cut(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1)
    {
        var cut = this.cut; var fresh = new List<(int A, int B)>(); var middle = new Vector3[faces.Count];
        // Moving the corners moves the triangles too, some of them past the blade, so the last few movements of the stroke are looked at again.
        sweeps.Add((a0, b0, a1, b1)); if (sweeps.Count > 8) sweeps.RemoveAt(0); if (pairsOf != knitted) { pairsOf = knitted; var sides = new Dictionary<(int, int), int>(); pairs.Clear(); for (int f = 0; f < faces.Count; f++) { var t = faces[f]; Side(f, t.A, t.B); Side(f, t.B, t.C); Side(f, t.C, t.A); } void Side(int f, int a, int b) { var key = a < b ? (a, b) : (b, a); if (!sides.TryGetValue(key, out int g)) sides[key] = f; else pairs.Add((a < b ? a : b, a < b ? b : a, f, g)); } }
        // Most of the hide is far from the blade: along the edge, along its way or beside it. Only the rest is worth the exact question.
        Span<(Vector3 X, Vector3 Y, Vector3 Z, Vector3 Low, Vector3 High)> boxes = stackalloc (Vector3, Vector3, Vector3, Vector3, Vector3)[sweeps.Count]; for (int k = 0; k < sweeps.Count; k++)
        {
            var w = sweeps[k]; var e = w.B0 - w.A0; var ex = e.LengthSquared() > 1e-12f ? Vector3.Normalize(e) : Vector3.UnitX; var go = (w.A1 + w.B1 - w.A0 - w.B0) / 2; go -= ex * Vector3.Dot(go, ex); var ey = go.LengthSquared() > 1e-14f ? Vector3.Normalize(go) : Vector3.Normalize(Vector3.Cross(ex, MathF.Abs(ex.Y) < .9f ? Vector3.UnitY : Vector3.UnitX)); var ez = Vector3.Cross(ex, ey);
            Vector3 low = new(9), high = new(-9); foreach (var p in new[] { w.A0, w.B0, w.A1, w.B1 }) { var q = new Vector3(Vector3.Dot(p, ex), Vector3.Dot(p, ey), Vector3.Dot(p, ez)); low = Vector3.Min(low, q); high = Vector3.Max(high, q); } boxes[k] = (ex, ey, ez, low - new Vector3(1e-5f), high + new Vector3(1e-5f));
        }
        static bool Near(Span<(Vector3 X, Vector3 Y, Vector3 Z, Vector3 Low, Vector3 High)> boxes, Vector3 p, Vector3 q)
        {
            foreach (ref readonly var b in boxes) { float a = Vector3.Dot(p, b.Z), c = Vector3.Dot(q, b.Z); if (Math.Max(a, c) < b.Low.Z || Math.Min(a, c) > b.High.Z) continue; a = Vector3.Dot(p, b.Y); c = Vector3.Dot(q, b.Y); if (Math.Max(a, c) < b.Low.Y || Math.Min(a, c) > b.High.Y) continue; a = Vector3.Dot(p, b.X); c = Vector3.Dot(q, b.X); if (Math.Max(a, c) < b.Low.X || Math.Min(a, c) > b.High.X) continue; return true; } return false;
        }
        bool Crossed(Vector3 p, Vector3 q) { foreach (var w in sweeps) if (Through(p, q, w.A0, w.B0, w.B1) || Through(p, q, w.A0, w.B1, w.A1)) return true; return false; }
        for (int f = 0; f < faces.Count; f++) middle[f] = (x[faces[f].A] + x[faces[f].B] + x[faces[f].C]) / 3;
        foreach (var (a, b, f, g) in pairs) if (Near(boxes, middle[f], middle[g]) && Crossed(middle[f], middle[g])) { cut.Add((a, b)); fresh.Add((a, b)); }
        if (fresh.Count == 0) return 0; scored = true; var around = new Dictionary<int, List<int>>(); foreach (var (a, b) in fresh) { around.TryAdd(a, []); around.TryAdd(b, []); }
        for (int f = 0; f < faces.Count; f++) { var t = faces[f]; foreach (int c in new[] { t.A, t.B, t.C }) if (around.TryGetValue(c, out var l)) l.Add(f); }
        var plane = Vector3.Normalize(Vector3.Cross(b1 - a0, (a1 + b1 - a0 - b0) / 2));
        foreach (var (n, list) in around)
        {
            float off = Vector3.Dot(x[n] - a0, plane); if (float.IsFinite(off) && MathF.Abs(off) < .5f * Spacing) Shift(n, list, x[n] - plane * off);
        }
        foreach (var (n, list) in around)
        {
            // Triangles that still share an uncut side at this corner stay together; every further group gets a corner of its own.
            var left = new HashSet<int>(list); bool first = true;
            while (left.Count > 0)
            {
                var group = new List<int> { left.First() }; left.Remove(group[0]);
                for (int k = 0; k < group.Count; k++) foreach (int g in left.ToArray()) if (Joined(faces[group[k]], faces[g], n)) { group.Add(g); left.Remove(g); }
                // Each side holds on to the meat on its own side of the cut.
                int own = rest[n].Anchor; float far = 0; foreach (int f in group) foreach (int c in new[] { faces[f].A, faces[f].B, faces[f].C }) { float d = MathF.Abs(Vector3.Dot(x[c] - a0, plane)); if (d > far) { far = d; own = rest[c].Anchor; } }
                if (first) { first = false; if (list.Count > group.Count) { rest[n] = rest[n] with { Anchor = own }; hooks[n] = soft.Attach(rest[n]); } continue; }
                int copy = Add(rest[n]); x[copy] = x[n]; v[copy] = v[n]; place[copy] = place[n]; up[copy] = up[n]; rest[copy] = rest[n] with { Anchor = own }; hooks[copy] = soft.Attach(rest[copy]); stuck[copy] = stuck[n]; worn[copy] = worn[n]; slit.Add(n); slit.Add(copy);
                foreach (int f in group) { var t = faces[f]; foreach (int c in new[] { t.A, t.B, t.C }) if (c != n && cut.Contains(n < c ? (n, c) : (c, n))) cut.Add((c, copy)); }
                foreach (int f in group) { var t = faces[f]; faces[f] = (t.A == n ? copy : t.A, t.B == n ? copy : t.B, t.C == n ? copy : t.C); }
            }
        }
        Knit(); return fresh.Count;
        bool Joined((int A, int B, int C) s, (int A, int B, int C) t, int n) { foreach (int c in new[] { s.A, s.B, s.C }) if (c != n && (c == t.A || c == t.B || c == t.C) && !cut.Contains(n < c ? (n, c) : (c, n))) return true; return false; }
    }

    private static bool Through(Vector3 p, Vector3 q, Vector3 a, Vector3 b, Vector3 c)
    {
        var way = q - p; Vector3 e1 = b - a, e2 = c - a, s = Vector3.Cross(way, e2); float det = Vector3.Dot(e1, s); if (MathF.Abs(det) < 1e-16f) return false;
        var from = p - a; float u = Vector3.Dot(from, s) / det; if (u < 0 || u > 1) return false; var r = Vector3.Cross(from, e1); float w = Vector3.Dot(way, r) / det, t = Vector3.Dot(e2, r) / det; return w >= 0 && u + w <= 1 && t >= 0 && t < 1;
    }

    /// <summary>Moves a corner within its triangles, in the picture and in the uncut shape alike.</summary>
    private void Shift(int n, List<int> list, Vector3 to)
    {
        float best = -.25f; (SurfaceVertex Uncut, Vector3 At)? found = null;
        foreach (int f in list)
        {
            var (a, b, c) = faces[f]; Vector3 e1 = x[b] - x[a], e2 = x[c] - x[a], p = to - x[a]; float d11 = e1.LengthSquared(), d12 = Vector3.Dot(e1, e2), d22 = e2.LengthSquared(), det = d11 * d22 - d12 * d12; if (det < 1e-16f) continue;
            float u = (d22 * Vector3.Dot(p, e1) - d12 * Vector3.Dot(p, e2)) / det, w = (d11 * Vector3.Dot(p, e2) - d12 * Vector3.Dot(p, e1)) / det, least = Math.Min(1 - u - w, Math.Min(u, w)); if (least <= best) continue; best = least;
            Vector3 Mix(Vector3 i, Vector3 j, Vector3 k) => i + (j - i) * u + (k - i) * w;
            found = (rest[n] with { Position = Mix(rest[a].Position, rest[b].Position, rest[c].Position), Normal = Vector3.Normalize(Mix(rest[a].Normal, rest[b].Normal, rest[c].Normal)) }, Mix(x[a], x[b], x[c]));
        }
        if (found is not { } now) return; rest[n] = now.Uncut; x[n] = now.At; hooks[n] = soft.Attach(rest[n]); if (hooks[n].Cell >= 0) { var (p, normal) = soft.DeformNow(hooks[n], rest[n].Normal); place[n] = p + normal * Gap; up[n] = normal; }
    }

    private readonly HashSet<int> slit = [];
    /// <summary>For checks: from where to where the cut goes along the leg, and the hide itself, millimetres.</summary>
    public string SlitSpan => slit.Count == 0 ? "" : $"{slit.Min(n => x[n].X) * 1000:F0}..{slit.Max(n => x[n].X) * 1000:F0} of {x.Min(p => p.X) * 1000:F0}..{x.Max(p => p.X) * 1000:F0}";
    /// <summary>Hide is stretched over the body: along a finished cut its edges draw back a little and show the meat between them.</summary>
    public void Gape()
    {
        if (slit.Count == 0) return; var mine = new Dictionary<int, List<int>>(); for (int f = 0; f < faces.Count; f++) foreach (int c in new[] { faces[f].A, faces[f].B, faces[f].C }) if (slit.Contains(c)) { if (!mine.TryGetValue(c, out var l)) mine[c] = l = []; l.Add(f); }
        foreach (var (n, list) in mine)
        {
            if (!stuck[n] || !rim[n]) continue; Vector3 mean = default; int many = 0; foreach (int f in list) foreach (int c in new[] { faces[f].A, faces[f].B, faces[f].C }) if (!slit.Contains(c)) { mean += x[c]; many++; } if (many == 0) continue;
            var way = mean / many - x[n]; float far = way.Length(); if (far > .001f) Shift(n, list, x[n] + way * Math.Min(.45f, .0030f / far));
        }
        slit.Clear(); Knit();
    }

    /// <summary>What the line of sight meets first of the sheet: how far, whether it still sticks there, and how far the nearest place is that fingers can get hold of.</summary>
    public (float Far, bool Stuck, float Reach, int Sheet)? Under(Vector3 eye, Vector3 way)
    {
        float best = float.MaxValue; int under = -1; bool firm = false;
        foreach (var (a, b, c) in faces)
        {
            Vector3 e1 = x[b] - x[a], e2 = x[c] - x[a], s = Vector3.Cross(way, e2); float det = Vector3.Dot(e1, s); if (MathF.Abs(det) < 1e-14f) continue; var from = eye - x[a]; float u = Vector3.Dot(from, s) / det; if (u < 0 || u > 1) continue;
            var r = Vector3.Cross(from, e1); float w = Vector3.Dot(way, r) / det, t = Vector3.Dot(e2, r) / det; if (w >= 0 && u + w <= 1 && t > 0 && t < best) { best = t; under = a; firm = stuck[a] && stuck[b] && stuck[c]; }
        }
        if (under < 0) return null; return (best, firm, Edge(eye + way * best, sheet[under]) is { } n ? Vector3.Distance(x[n], eye + way * best) : float.MaxValue, sheet[under]);
    }
    private int? Edge(Vector3 at, int own = -1)
    {
        int? found = null; float best = float.MaxValue; for (int n = 0; n < x.Count; n++) if ((rim[n] || !stuck[n]) && (own < 0 || sheet[n] == own)) { float d = Vector3.DistanceSquared(x[n], at); if (d < best) (best, found) = (d, n); }
        return found;
    }
    /// <summary>For checks: how much of one sheet still sticks, and where.</summary>
    public (int Count, Vector3 Middle) Rests(int own) { int many = 0; Vector3 sum = default; for (int n = 0; n < x.Count; n++) if (stuck[n] && sheet[n] == own && hooks[n].Cell >= 0) { many++; sum += place[n]; } return (many, sum / Math.Max(1, many)); }
    /// <summary>The pinched sheet does not stick to anything any more.</summary>
    public bool Loose => held.Count > 0 && Rests(sheet[held[0].Point]).Count == 0;
    public bool Near(Vector3 at, float reach) => Edge(at) is { } n && Vector3.Distance(x[n], at) < reach;
    /// <summary>Pinches the nearest edge or loose part within reach of a point. Returns the place it was taken at.</summary>
    public Vector3? Pinch(Vector3 at, float reach, int own = -1)
    {
        if (Edge(at, own) is not { } under || Vector3.Distance(x[under], at) > reach) return null; held.Clear(); hand = x[under];
        var next = new Dictionary<int, List<int>>(); foreach (var l in links) if (l.Firm == 1) { next.TryAdd(l.A, []); next.TryAdd(l.B, []); next[l.A].Add(l.B); next[l.B].Add(l.A); } if (!next.ContainsKey(under)) return null;
        var taken = new List<int> { under }; var seen = new HashSet<int> { under }; for (int k = 0; k < taken.Count; k++) foreach (int n in next[taken[k]]) if (Vector3.Distance(x[n], hand) < grip && seen.Add(n)) taken.Add(n);
        foreach (int n in taken) { held.Add((n, x[n] - hand)); if (stuck[n]) { stuck[n] = false; changed = true; } } return hand;
    }

    /// <summary>The other hand works a knife below the hide by itself while the hide is pulled.</summary>
    public bool Helped { get; set; }
    /// <summary>That knife, from the handle to the tip, and the way it goes. Nothing while there is no work for it.</summary>
    public (Vector3 A, Vector3 B, Vector3 Travel)? Blade { get; private set; }
    public string Trace => $"front {fronts}, strain {strain:F3}, pinched {Pinched * 1000:F0}, hand {hand * 1000:F0}, free {Free}, knife {Blade?.B * 1000:F0}"; private int fronts;
    private float saw; private int swing = 1; private Vector3 row; private float strain;
    /// <summary>The knife goes to and fro along the line where hide and meat meet, and parts it only beside the fingers and where the hide is lifted or drawn tight: who does not pull gets nothing.</summary>
    private void Undercut()
    {
        if (!Helped || held.Count == 0) { Blade = null; row = default; return; }
        const float half = .022f, lifted = .0012f, speed = .34f; int mine = sheet[held[0].Point]; var front = new List<int>(); var fingers = held.Select(p => p.Point).ToHashSet(); Vector3 mean = default, ahead = default;
        if (strain > .03f) foreach (var l in links) { if (l.Firm != 1 || stuck[l.A] == stuck[l.B]) continue; int s = stuck[l.A] ? l.A : l.B, f = stuck[l.A] ? l.B : l.A; if (sheet[s] != mine || hooks[s].Cell < 0 || !fingers.Contains(f) && Vector3.DistanceSquared(x[f], place[f]) < lifted * lifted && Vector3.Distance(x[s], x[f]) < 1.03f * l.Length) continue; front.Add(s); mean += place[s]; ahead += place[s] - place[f]; }
        fronts = front.Count; if (front.Count < 2) { Blade = null; return; } mean /= front.Count;
        // The line runs across the way the parting goes.
        var normal = Vector3.Zero; foreach (int n in front) normal += up[n]; var line = Vector3.Cross(normal, ahead); if (line.LengthSquared() < 1e-14f) { Blade = null; return; } line = Vector3.Normalize(line); if (Vector3.Dot(line, row) < 0) line = -line; row = row == default ? line : Vector3.Normalize(row * .9f + line * .1f);
        float lo = front.Min(n => Vector3.Dot(place[n] - mean, row)), hi = front.Max(n => Vector3.Dot(place[n] - mean, row)); saw += swing * speed * MeatSoft.StepTime; if (saw > hi) (saw, swing) = (hi, -1); else if (saw < lo) (saw, swing) = (lo, 1);
        Vector3 at = default, face = default; float all = 0; foreach (int n in front) { float d = MathF.Abs(Vector3.Dot(place[n] - mean, row) - saw); float w = 1 / (.004f + d); w *= w; at += place[n] * w; face += up[n] * w; all += w; if (d > half) continue; worn[n] += .34f; if (worn[n] > 1) { stuck[n] = false; v[n] = default; changed = true; } }
        at /= all; face = Vector3.Normalize(face); var travel = Vector3.Normalize(ahead); travel = Vector3.Normalize(travel - face * Vector3.Dot(travel, face)); var lies = Vector3.Normalize(Vector3.Cross(face, travel)); if (lies.X < 0) lies = -lies;
        var next = (A: at + lies * .13f + face * .012f, B: at - lies * .025f + face * .0015f, travel); Blade = Blade is { } was ? (Vector3.Lerp(was.A, next.A, .3f), Vector3.Lerp(was.B, next.B, .3f), travel) : next;
    }

    /// <summary>Pinches the sheet where the line of sight meets it, if an edge or a loose part is near enough to get hold of. Returns the distance.</summary>
    public float? Grab(Vector3 eye, Vector3 way, float before)
    {
        float best = before; Vector3? hit = null; int under = -1;
        foreach (var (a, b, c) in faces)
        {
            Vector3 e1 = x[b] - x[a], e2 = x[c] - x[a], s = Vector3.Cross(way, e2); float det = Vector3.Dot(e1, s); if (MathF.Abs(det) < 1e-14f) continue; var from = eye - x[a]; float u = Vector3.Dot(from, s) / det; if (u < 0 || u > 1) continue;
            var r = Vector3.Cross(from, e1); float w = Vector3.Dot(way, r) / det, t = Vector3.Dot(e2, r) / det; if (w >= 0 && u + w <= 1 && t > 0 && t < best) { best = t; hit = eye + way * t; under = a; }
        }
        if (hit is not { } at) return null; // Only what hangs together with the pinched spot is taken, not the sheet across a cut.
        var next = new Dictionary<int, List<int>>(); foreach (var l in links) if (l.Firm == 1) { next.TryAdd(l.A, []); next.TryAdd(l.B, []); next[l.A].Add(l.B); next[l.B].Add(l.A); }
        var taken = new List<int> { under }; var seen = new HashSet<int> { under }; for (int k = 0; k < taken.Count; k++) foreach (int n in next[taken[k]]) if (Vector3.Distance(x[n], at) < grip && seen.Add(n)) taken.Add(n);
        if (!taken.Any(n => rim[n] || !stuck[n])) return null;
        held.Clear(); hand = at; foreach (int n in taken) { held.Add((n, x[n] - at)); if (stuck[n]) { stuck[n] = false; changed = true; } }
        if (held.Count == 0) return null; return best;
    }
    public Vector3 Hand => hand; public Vector3 Pinched => held.Count == 0 ? default : held.Aggregate(Vector3.Zero, (sum, p) => sum + x[p.Point] - p.Offset) / held.Count;
    public void MoveHand(Vector3 to) => hand = to;
    public void Release() { held.Clear(); sweeps.Clear(); scored = false; }

    /// <summary>For checks: separate sheets with their points and how many are free, the longest stretch, and how deep a free point lies in the meat.</summary>
    public (List<(int Points, int Free)> Sheets, float Stretch, float Deep, bool Finite) Measure()
    {
        var root = Enumerable.Range(0, x.Count).ToArray(); int Find(int n) { while (root[n] != n) n = root[n] = root[root[n]]; return n; }
        float stretch = 0, deep = 0; bool finite = true; foreach (var l in links) if (l.Firm == 1) { root[Find(l.A)] = Find(l.B); stretch = Math.Max(stretch, Vector3.Distance(x[l.A], x[l.B]) / l.Length - 1); }
        for (int n = 0; n < x.Count; n++) { finite &= float.IsFinite(x[n].X + x[n].Y + x[n].Z); if (!stuck[n]) { var g = soft.SkinNear(x[n]); if (g.Any) deep = Math.Max(deep, -Vector3.Dot(x[n] - g.At, g.Up)); } }
        return ([.. faces.SelectMany(f => new[] { f.A, f.B, f.C }).Distinct().GroupBy(Find).Select(g => (g.Count(), g.Count(n => !stuck[n]))).OrderByDescending(s => s.Item1)], stretch, deep, finite);
    }
    /// <summary>For checks: sides of triangles that go through another part of the leather, and how fast the free points move, metres a second: the middle one and the one of twenty.</summary>
    public (int Sides, float Middle, float Fast) Tangled()
    {
        Leather(); int through = 0; var seen = new HashSet<int>(); foreach (var l in links) if (l.Firm == 1)
        {
            seen.Clear(); Vector3 lo = Vector3.Min(x[l.A], x[l.B]), hi = Vector3.Max(x[l.A], x[l.B]); bool hit = false; for (int i = Of(lo.X); i <= Of(hi.X) && !hit; i++) for (int j = Of(lo.Y); j <= Of(hi.Y) && !hit; j++) for (int k = Of(lo.Z); k <= Of(hi.Z) && !hit; k++) { int slot = Slot(i, j, k); for (int m = starts[slot]; m < starts[slot + 1] && !hit; m++) { int t = lying[m]; if (!seen.Add(t)) continue; var f = faces[t]; if (f.A == l.A || f.B == l.A || f.C == l.A || f.A == l.B || f.B == l.B || f.C == l.B) continue; hit = Through(x[l.A], x[l.B], f, null) < 1; } }
            if (hit) through++;
        }
        var fast = Enumerable.Range(0, x.Count).Where(n => !stuck[n]).Select(n => v[n].Length()).Order().ToArray(); return (through, fast.Length == 0 ? 0 : fast[fast.Length / 2], fast.Length == 0 ? 0 : fast[fast.Length * 19 / 20]);
    }
    /// <summary>For checks: the most stretched side, in words.</summary>
    public string Worst() { var l = links.Where(l => l.Firm == 1).MaxBy(l => Vector3.Distance(x[l.A], x[l.B]) / l.Length); return $"{l.Length * 1000:F2} mm side now {Vector3.Distance(x[l.A], x[l.B]) * 1000:F2} mm, stuck {stuck[l.A]}/{stuck[l.B]}, places {Vector3.Distance(place[l.A], place[l.B]) * 1000:F2} mm apart near {rest[l.A].Position * 1000:F0}, held {held.Any(h => h.Point == l.A)}/{held.Any(h => h.Point == l.B)}"; }
    /// <summary>For checks: the stuck rim point nearest to a place.</summary>
    public Vector3 Rim(Vector3 p) => Enumerable.Range(0, x.Count).Where(n => rim[n] && stuck[n]).Select(n => x[n]).MinBy(q => Vector3.DistanceSquared(q, p));
    public Vector3 Middle(bool free) { Vector3 sum = default; int count = 0; for (int n = 0; n < x.Count; n++) if (stuck[n] != free) { sum += x[n]; count++; } return count == 0 ? default : sum / count; }

    /// <summary>The hide: leather with a white inner side and a thick edge, and thousands of short hairs that lie towards the tail. uv.y 2 outside, 3 inside and edge; a hair has uv.x 10 at the root to 11 at the tip.</summary>
    private (ForwardMesh Mesh, Vector3[] Made)?[] coats = []; private int knitted, coatOf = -1; public int CoatsMade;
    /// <summary>Hair that moved less than this keeps its picture, metres. The scene sets about a quarter of a pixel.</summary>
    public float Unseen = .00004f; public int Coats => coats.Length;
    /// <summary>What the last picture of the hide took, milliseconds.</summary>
    public double PeltTime { get; private set; }
    private ForwardMesh[]? lastPelt; private bool[] loosened = []; private float peltScale;
    private ForwardMesh[] Pelt(string hash, Vector3[] normal)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        const float half = .0011f; int count = x.Count, edge = count * 2, part = 320; var vertices = new ForwardVertex[edge + border.Count * 4]; var tint = new Vector4[vertices.Length]; var indices = new uint[faces.Count * 6 + border.Count * 6];
        var ups = new Vector3[count]; float scale = tissue.Volume.ColourScale; Vector4 Place(Vector3 p) => new(p / scale + new Vector3(.5f), 1);
        for (int n = 0; n < count; n++)
        {
            float l = normal[n].Length(); var up = ups[n] = l > 1e-12f ? normal[n] / l : Vector3.UnitY; float loose = stuck[n] ? 0 : 1;
            vertices[n] = new(x[n] + up * half, up, new(loose, 2)); vertices[n + count] = new(x[n] - up * half, -up, new(loose, 3)); tint[n] = tint[n + count] = Place(rest[n].Position);
        }
        for (int f = 0; f < faces.Count; f++) { var (a, b, c) = faces[f]; int i = f * 6; indices[i] = (uint)a; indices[i + 1] = (uint)b; indices[i + 2] = (uint)c; indices[i + 3] = (uint)(a + count); indices[i + 4] = (uint)(c + count); indices[i + 5] = (uint)(b + count); }
        for (int k = 0; k < border.Count; k++)
        {
            var (a, b) = border[k]; int o = edge + k * 4, i = faces.Count * 6 + k * 6; var side = Vector3.Cross(x[b] - x[a], ups[a]); side = side.LengthSquared() > 1e-14f ? Vector3.Normalize(side) : Vector3.UnitY;
            vertices[o] = new(x[a] - ups[a] * half, side, new(1, 3)); vertices[o + 1] = new(x[b] - ups[b] * half, side, new(1, 3)); vertices[o + 2] = new(x[b] + ups[b] * half, side, new(1, 3)); vertices[o + 3] = new(x[a] + ups[a] * half, side, new(1, 3)); tint[o] = tint[o + 3] = Place(rest[a].Position); tint[o + 1] = tint[o + 2] = Place(rest[b].Position);
            indices[i] = (uint)o; indices[i + 1] = (uint)o + 1; indices[i + 2] = (uint)o + 2; indices[i + 3] = (uint)o; indices[i + 4] = (uint)o + 2; indices[i + 5] = (uint)o + 3;
        }
        // The hair comes in small groups. One that hardly moved since it was last made is not made and sent again: most of the hide lies still while a part is pulled.
        int groups = (faces.Count + part - 1) / part; if (coatOf != knitted) { coatOf = knitted; coats = new (ForwardMesh, Vector3[])?[groups]; bends = new Vector3[faces.Count * hairs]; looks = new int[groups]; } turn++;
        if (Lay) Leather(); pictured = [.. x];
        Parallel.For(0, groups, g =>
        {
        int first = g * part, many = Math.Min(part, faces.Count - first); var now = new Vector3[many * 3]; for (int f = 0; f < many; f++) { var (a, b, c) = faces[first + f]; now[f * 3] = x[a]; now[f * 3 + 1] = x[b]; now[f * 3 + 2] = x[c]; }
        // Leather that comes near bends this hair too, so its points count as well.
        if (Lay) { Vector3 low = now[0], top = now[0]; foreach (var p in now) { low = Vector3.Min(low, p); top = Vector3.Max(top, p); } low -= new Vector3(Longest); top += new Vector3(Longest); var close = new List<Vector3>(now); foreach (var p in x) if (p.X > low.X && p.Y > low.Y && p.Z > low.Z && p.X < top.X && p.Y < top.Y && p.Z < top.Z) close.Add(p); now = [.. close]; }
        bool every = coats[g] is null, moved = true; if (coats[g] is { } old) { bool still = now.Length == old.Made.Length; for (int n = 0; still && n < now.Length; n++) still = Vector3.DistanceSquared(now[n], old.Made[n]) < Unseen * Unseen; if (still && (looks[g] >= Turns || !Lay)) return; moved = !still; }
        looks[g] = every ? Turns : moved ? 1 : looks[g] + 1; var stamp = new int[Lay ? faces.Count : 0]; var locks = new (Vector3 Root, Vector3 Way, float Length, Vector3 Wide, float Shine, float Tone, float U, float W)[hairs]; var beside = new List<int>(); var above = new List<int>(); int size = many * hairs * 3; var vertices = new ForwardVertex[size]; var tint = new Vector4[size]; var indices = new uint[size]; for (int f = first; f < first + many; f++)
        {
            var (a, b, c) = faces[f]; Vector3 r1 = rest[b].Position - rest[a].Position, r2 = rest[c].Position - rest[a].Position, e1 = x[b] - x[a], e2 = x[c] - x[a], up = ups[a] + ups[b] + ups[c]; up = up.LengthSquared() > 1e-12f ? Vector3.Normalize(up) : Vector3.UnitY; var own = rest[a].Normal;
            float d11 = r1.LengthSquared(), d12 = Vector3.Dot(r1, r2), d22 = r2.LengthSquared(), det = Math.Max(1e-14f, d11 * d22 - d12 * d12); uint seed = (uint)f * 2654435761u + 77; bool look = every || (turn + f) % Turns == 0; above.Clear(); bool wide1 = false; Vector3 least = new(9), most = new(-9);
            float Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return (seed & 0xffffff) / 16777216f; }
            for (int k = 0; k < hairs; k++)
            {
                float u = Next(), w = Next(); if (u + w > 1) (u, w) = (1 - u, 1 - w); var lie = new Vector3(-1, -.45f, (Next() - .5f) * .5f + own.Z * .1f); lie -= own * Vector3.Dot(lie, own);
                float p = Vector3.Dot(lie, r1), q = Vector3.Dot(lie, r2); var way = e1 * ((d22 * p - d12 * q) / det) + e2 * ((d11 * q - d12 * p) / det); way = way.LengthSquared() > 1e-14f ? Vector3.Normalize(way) : up;
                way = Sure(way + up * (.16f + .22f * Next())); float length = .012f * (.7f + .6f * Next()); var root = x[a] + e1 * u + e2 * w + up * half * .6f; var wide = Sure(Vector3.Cross(up, way)) * (.0006f + .0004f * Next()); float turned = Next(), tone = Next(); locks[k] = (root, way, length, wide, turned, tone, u, w); var end = root + way * length; least = Vector3.Min(least, Vector3.Min(root, end)); most = Vector3.Max(most, Vector3.Max(root, end));
            }
            if (Lay && look) Before(f, stamp, above, least, most); var t1 = Sure(e1); var t3 = Sure(Vector3.Cross(e1, e2)); var t2 = Vector3.Cross(t3, t1);
            for (int k = 0; k < hairs; k++)
            {
                var (root, way, length, wide, turned, tone, u, w) = locks[k]; var tip = root + way * length; ref var bend = ref bends[f * hairs + k];
                if (Lay && look) { bend = default; if (above.Count > 0) { var free = tip; tip = Clear(above, beside, f, stamp, ref wide1, root, tip); if (tip != free) { var d = tip - root; bend = new(Vector3.Dot(d, t1), Vector3.Dot(d, t2), Vector3.Dot(d, t3)); } } }
                else if (Lay && bend != default) tip = root + t1 * bend.X + t2 * bend.Y + t3 * bend.Z;
                if (bend != default) way = Sure(tip - root);
                var shine = Sure(up - way * .25f + wide * (900 * (turned - .5f))); int o = (f % part * hairs + k) * 3, i = o; var where = Place(rest[a].Position + r1 * u + r2 * w);
                vertices[o] = new(root - wide, shine, new(10, tone)); vertices[o + 1] = new(tip, shine, new(11, tone)); vertices[o + 2] = new(root + wide, shine, new(10, tone)); tint[o] = tint[o + 1] = tint[o + 2] = where; indices[i] = (uint)o; indices[i + 1] = (uint)o + 1; indices[i + 2] = (uint)o + 2;
                if (Vector3.Dot(Vector3.Cross(vertices[o + 1].Position - vertices[o].Position, vertices[o + 2].Position - vertices[o].Position), up) < 0) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            }
        }
        coats[g] = (new ForwardMesh($"hair-{g}", vertices, indices, hash, "MeatSkin") { VertexColors = tint }, now); Interlocked.Increment(ref CoatsMade);
        });
        PeltTime = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds; loosened = [.. stuck]; peltScale = Unseen; return lastPelt = [new ForwardMesh("hide", vertices, indices, hash, "MeatSkin") { VertexColors = tint }, .. coats.Select(c => c!.Value.Mesh)];
    }

    /// <summary>Hairs of the last picture that go through leather: through the fold they grow on, and through another part of the hide that lies over it.</summary>
    public (int Hairs, int Fold, int Layer) Poking()
    {
        if (pictured.Length != x.Count) return default; Leather(pictured); var stamp = new int[faces.Count]; var beside = new List<int>();
        int all = 0, fold = 0, layer = 0, own = 0; foreach (var coat in coats) if (coat is { } made)
        {
            var q = made.Mesh.Vertices; for (int o = 0; o + 2 < q.Length; o += 3)
            {
                int f = own + o / 3 / hairs; all++; Vector3 root = (q[o].Position + q[o + 2].Position) / 2, tip = q[o + 1].Position; bool near = false, far = false; if (o / 3 % hairs == 0) Beside(f, stamp, beside, pictured);
                foreach (int t in beside) if (Through(root, tip, faces[t], pictured) < 1) { if (Vector3.Distance(rest[faces[t].A].Position, rest[faces[f].A].Position) < .025f) near = true; else far = true; }
                if (far) layer++; else if (near) fold++;
            }
            own += q.Length / 3 / hairs;
        }
        return (all, fold, layer);
    }
    /// <summary>Longest hair, metres. Lay false draws the hair straight, only to compare.</summary>
    private const float Longest = .0156f, Cube = .010f; internal static bool Lay = true; private static int Of(float q) => (int)MathF.Floor(q / Cube);
    /// <summary>A direction, also where a triangle is folded to a line and has none.</summary>
    private static Vector3 Sure(Vector3 way) { float l = way.Length(); return l > 1e-10f ? way / l : Vector3.UnitX; }
    /// <summary>How each hair is bent aside, seen from its own triangle; nothing for a straight one. Every picture looks anew at one triangle in four, and goes on until all were seen after the hide came to rest.</summary>
    private Vector3[] bends = []; private int[] looks = []; private int turn; private const int Turns = 4;
    private Vector3[] pictured = []; private const int Slots = 8192; private readonly int[] starts = new int[Slots + 1]; private int[] lying = [];
    private static int Slot(int i, int j, int k) => (i * 73856093 ^ j * 19349663 ^ k * 83492791) & (Slots - 1);
    /// <summary>Notes which triangles of the hide lie in each small cube of space.</summary>
    private void Leather(Vector3[]? of = null)
    {
        var at = of is null ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(x) : of; Array.Clear(starts); for (int pass = 0; pass < 2; pass++)
        {
            for (int f = 0; f < faces.Count; f++) { var (a, b, c) = faces[f]; var lo = Vector3.Min(at[a], Vector3.Min(at[b], at[c])); var hi = Vector3.Max(at[a], Vector3.Max(at[b], at[c])); for (int i = Of(lo.X); i <= Of(hi.X); i++) for (int j = Of(lo.Y); j <= Of(hi.Y); j++) for (int k = Of(lo.Z); k <= Of(hi.Z); k++) { int slot = Slot(i, j, k); if (pass == 0) starts[slot]++; else lying[--starts[slot]] = f; } }
            if (pass == 1) break; int sum = 0; for (int n = 0; n < Slots; n++) starts[n] = sum += starts[n]; starts[Slots] = sum; if (lying.Length < sum) lying = new int[sum * 5 / 4];
        }
    }
    /// <summary>All triangles that hair of this one can reach, whichever way it lies.</summary>
    private void Beside(int f, int[] stamp, List<int> beside, Vector3[]? of = null)
    {
        var at = of is null ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(x) : of; beside.Clear(); var (a, b, c) = faces[f]; Vector3 lo = Vector3.Min(at[a], Vector3.Min(at[b], at[c])) - new Vector3(Longest), hi = Vector3.Max(at[a], Vector3.Max(at[b], at[c])) + new Vector3(Longest); int mark = 2 * f + 2; stamp[f] = mark;
        for (int i = Of(lo.X); i <= Of(hi.X); i++) for (int j = Of(lo.Y); j <= Of(hi.Y); j++) for (int k = Of(lo.Z); k <= Of(hi.Z); k++) { int slot = Slot(i, j, k); for (int m = starts[slot]; m < starts[slot + 1]; m++) { int t = lying[m]; if (stamp[t] == mark) continue; stamp[t] = mark; beside.Add(t); } }
    }
    /// <summary>The triangles that stand in the box around the straight hairs of this one and rise above it. Hair climbs all along, so nothing else can be in its way; mostly there is none.</summary>
    private void Before(int f, int[] stamp, List<int> above, Vector3 lo, Vector3 hi)
    {
        var at = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(x); var all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(faces); var (a, b, c) = all[f]; Vector3 p = at[a], n = Sure(Vector3.Cross(at[b] - p, at[c] - p)); int mark = 2 * f + 1; stamp[f] = mark;
        for (int i = Of(lo.X); i <= Of(hi.X); i++) for (int j = Of(lo.Y); j <= Of(hi.Y); j++) for (int k = Of(lo.Z); k <= Of(hi.Z); k++) { int slot = Slot(i, j, k); for (int m = starts[slot]; m < starts[slot + 1]; m++)
        {
            int t = lying[m]; if (stamp[t] == mark) continue; stamp[t] = mark; var (q, r, s) = all[t]; Vector3 A = at[q], B = at[r], C = at[s]; float u = Vector3.Dot(A - p, n), v = Vector3.Dot(B - p, n), w = Vector3.Dot(C - p, n); if (Math.Max(u, Math.Max(v, w)) < .0002f) continue;
            Vector3 low = Vector3.Min(A, Vector3.Min(B, C)), top = Vector3.Max(A, Vector3.Max(B, C)); if (low.X > hi.X || low.Y > hi.Y || low.Z > hi.Z || top.X < lo.X || top.Y < lo.Y || top.Z < lo.Z) continue; above.Add(t);
        } }
    }
    /// <summary>Lays a hair down before the leather it would go through. Where there is no room for that it ends there.</summary>
    private Vector3 Clear(List<int> above, List<int> beside, int own, int[] stamp, ref bool wide, Vector3 root, Vector3 tip)
    {
        float length = Vector3.Distance(root, tip); bool bent = false; for (int round = 0; round < 3; round++)
        {
            var (_, by) = First(above, root, tip); if (by < 0) break; bent = true;
            var (a, b, c) = faces[by]; var n = Sure(Vector3.Cross(x[b] - x[a], x[c] - x[a])); float side = Vector3.Dot(root - x[a], n); if (side < 0) (n, side) = (-n, -side);
            tip += n * (Math.Min(side, .0015f) - Vector3.Dot(tip - x[a], n)); tip = root + Sure(tip - root) * length;
        }
        if (!bent) return tip; if (!wide) { wide = true; Beside(own, stamp, beside); } // a bent hair may meet what a straight one could not
        var (first, _) = First(beside, root, tip); return first < 1 ? root + (tip - root) * Math.Max(first - .0008f / length, first * .5f) : tip;
    }
    private (float At, int By) First(List<int> list, Vector3 root, Vector3 tip)
    {
        float first = 1; int by = -1; var at = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(x); var all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(faces); var way = tip - root; foreach (int t in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list))
        {
            ref var f = ref all[t]; Vector3 p = at[f.A], e1 = at[f.B] - p, e2 = at[f.C] - p, h = Vector3.Cross(way, e2), s = root - p; float det = Vector3.Dot(e1, h); if (MathF.Abs(det) < 1e-14f) continue; det = 1 / det; float u = Vector3.Dot(s, h) * det; if (u < 0 || u > 1) continue;
            var r = Vector3.Cross(s, e1); float w = Vector3.Dot(way, r) * det; if (w < 0 || u + w > 1) continue; float far = Vector3.Dot(e2, r) * det; if (far > 0 && far < first) (first, by) = (far, t);
        }
        return (first, by);
    }
    /// <summary>How far along the way a triangle is met, 0 to 1; 1 when it is not.</summary>
    private float Through(Vector3 from, Vector3 to, (int A, int B, int C) f, Vector3[]? of)
    {
        var at = of is null ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(x) : of; Vector3 way = to - from, e1 = at[f.B] - at[f.A], e2 = at[f.C] - at[f.A], h = Vector3.Cross(way, e2); float det = Vector3.Dot(e1, h); if (MathF.Abs(det) < 1e-14f) return 1;
        var s = from - at[f.A]; float u = Vector3.Dot(s, h) / det; if (u < 0 || u > 1) return 1; var r = Vector3.Cross(s, e1); float w = Vector3.Dot(way, r) / det, t = Vector3.Dot(e2, r) / det; return w >= 0 && u + w <= 1 && t > 0 && t < 1 ? t : 1;
    }

    /// <summary>Both sides of the sheet. uv.x: 0 stuck to 1 loose; uv.y: 0 outside, 1 the side that lay on the meat; the colour carries the place in the uncut shape.</summary>
    /// <summary>Makes the picture of the hide right after its step, beside the drawing of the last one. Hide that still sticks moves on with the meat before the next picture, so there it would be made in vain.</summary>
    public void Prepare(string hash) { if (!fur || held.Count > 0 || stuck.Contains(true) || Lies) return; Mesh(hash); ready = true; }
    // Hide that lies as it lay needs nothing new, unless the eye has come so near that smaller movements show.
    private bool Lies => lastPelt is not null && coatOf == knitted && Unseen > peltScale * .8f && pictured.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(x)) && loosened.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(stuck)) && (ready || !Lay || Array.TrueForAll(looks, l => l >= Turns));
    private bool ready; // made by Prepare for a picture that has not come yet
    public ForwardMesh[] Mesh(string hash)
    {
        if (fur && Lies) { if (!ready) turn++; ready = false; return lastPelt!; } ready = false;
        int count = x.Count; var normal = new Vector3[count]; foreach (var (a, b, c) in faces) { var n = Vector3.Cross(x[b] - x[a], x[c] - x[a]); normal[a] += n; normal[b] += n; normal[c] += n; }
        if (fur) return Pelt(hash, normal);
        var vertices = new ForwardVertex[count * 2]; var tint = new Vector4[count * 2]; var indices = new uint[faces.Count * 6];
        for (int n = 0; n < count; n++)
        {
            float l = normal[n].Length(); var up = l > 1e-12f ? normal[n] / l : Vector3.UnitY; if (stuck[n]) up = this.up[n]; float loose = stuck[n] ? 0 : Math.Clamp((x[n] - place[n]).Length() / .004f, .25f, 1);
            vertices[n] = new(x[n] + up * .00025f, up, new(loose, 0)); vertices[n + count] = new(x[n] - up * .0002f, -up, new(loose, 1)); tint[n] = tint[n + count] = new(rest[n].Position / .4f + new Vector3(.5f), 1);
        }
        for (int f = 0; f < faces.Count; f++) { var (a, b, c) = faces[f]; int i = f * 6; indices[i] = (uint)a; indices[i + 1] = (uint)b; indices[i + 2] = (uint)c; indices[i + 3] = (uint)(a + count); indices[i + 4] = (uint)(c + count); indices[i + 5] = (uint)(b + count); }
        return [new ForwardMesh("silverskin", vertices, indices, hash, "MeatSkin") { VertexColors = tint }];
    }

    /// <summary>Made to match films of venison being trimmed: stuck, a blue-grey sheen with fine lines; loose, cream-coloured and tight, with a little meat left below.</summary>
    public const string Glsl = """
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        varying vec2 vUv;
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        void main() {
            vec3 p = (vColor.rgb - 0.5) * 0.4; float loose = clamp(vUv.x, 0.0, 1.0), below = clamp(vUv.y, 0.0, 1.0);
            bool pelt = vUv.y > 1.5 && vUv.x < 5.0, hair = vUv.x > 5.0; float gloss = 0.0, strand = 0.5, line = 0.5, cloud = 0.5, web = 0.5; vec3 color = vec3(0.0);
            if (!hair) { // hair needs none of these patterns, and there is a lot of it
            strand = fast(p * vec3(30.0, 700.0, 700.0)); line = fast(p * vec3(60.0, 1500.0, 1500.0) + 9.0); cloud = fast(p * vec3(26.0, 60.0, 60.0) + 3.0);
            web = fast(p * vec3(70.0, 260.0, 260.0) + 31.0); float thick = smoothstep(0.15, 0.75, 0.50 * cloud + 0.30 * web + 0.20 * strand);
            vec3 tight = mix(vec3(0.190, 0.050, 0.050), vec3(0.340, 0.285, 0.330), thick);
            vec3 free = mix(vec3(0.660, 0.540, 0.470), vec3(0.860, 0.800, 0.720), 0.25 * strand + 0.75 * cloud);
            free = mix(vec3(0.640, 0.300, 0.250), free, 0.35 + 0.65 * thick); // thin places let the red through
            color = mix(tight, free, loose);
            float left = below * smoothstep(0.45, 0.75, 0.6 * cloud + 0.4 * strand); color = mix(color, vec3(0.230, 0.050, 0.035), 0.65 * left);
            color *= mix(0.86 + 0.28 * line, 0.95 + 0.10 * line, loose);
            }
            if (pelt) {
                if (vUv.y > 2.5) {
                    // The side that lay on the meat: milky white and smooth, pink in places, with a few red smears.
                    float smear = smoothstep(0.70, 0.86, fast(p * vec3(45.0, 95.0, 95.0) + 17.0)), vein = smoothstep(0.62, 0.80, web);
                    color = mix(vec3(0.800, 0.730, 0.690), vec3(0.690, 0.470, 0.430), smoothstep(0.45, 0.85, cloud)); color = mix(color, vec3(0.900, 0.880, 0.860), 0.5 * vein); color = mix(color, vec3(0.420, 0.050, 0.045), 0.75 * smear); gloss = 1.0;
                } else color = vec3(0.090, 0.055, 0.032);
            }
            if (hair) {
                // Deer hair: pale grey root, brown shaft, a light band and a dark tip; darker along the back, paler down the sides.
                float t = clamp(vUv.x - 10.0, 0.0, 1.0), back = smoothstep(-0.02, 0.05, p.y);
                color = mix(vec3(0.170, 0.150, 0.135), mix(vec3(0.190, 0.140, 0.100), vec3(0.105, 0.066, 0.042), back), smoothstep(0.0, 0.40, t));
                color = mix(color, vec3(0.300, 0.235, 0.170), 0.6 * smoothstep(0.50, 0.62, t) * (1.0 - smoothstep(0.72, 0.84, t))); color = mix(color, vec3(0.045, 0.028, 0.018), 0.8 * smoothstep(0.80, 1.0, t)); color *= 0.65 + 0.70 * vUv.y;
            }
            vec3 px = dFdx(p), py = dFdy(p); vec3 wx = dFdx(vWorldPosition), wy = dFdy(vWorldPosition), n = normalize(vNormal);
            float dome = (0.00022 * strand + 0.00012 * line) * (hair || (pelt && gloss < 0.5) ? 0.0 : mix(1.0, 0.45, loose)), pixel = max(length(px), length(py)), ease = 1.0 - smoothstep(0.30, 0.85, pixel * 900.0);
            vec3 r1 = cross(wy, n), r2 = cross(n, wx); float area = dot(wx, r1);
            vec3 lean = (dFdx(dome) * r1 + dFdy(dome) * r2) * ease * sign(area) / max(abs(area), 1e-14); lean *= min(1.0, 0.6 / max(length(lean), 1e-5));
            materialWorldNormal = normalize(n - lean);
            materialRoughness = mix(0.27, 0.17, loose) + 0.10 * (cloud - 0.5);
            if (pelt) materialRoughness = gloss > 0.5 ? 0.24 + 0.12 * cloud : 0.8; if (hair) materialRoughness = 0.55;
            materialBaseColor = color / max(vColor.rgb, vec3(0.05));
        }
        """;
}
