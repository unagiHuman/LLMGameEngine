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
public sealed partial class MeatSkin
{
    private const float Strength = 14; private readonly float Spacing = .0042f, Gap = .0010f, fold = .25f, Limit = .00045f, bond = .22f, yield = 1, grip = .010f; private readonly bool fur; private readonly int hairs = 8; private bool Leg => tissue.Volume.Kind is not null; private int Substeps = 12; // a large sheet in the hand moves in broader steps: nobody sees the difference, a browser feels it
    private readonly MeatSoft soft; private readonly MeatTissue tissue; private int version = -1;
    private readonly List<SurfaceVertex> rest = []; private readonly List<Vector3> x = [], v = [], place = [], up = []; private readonly List<MeatSoft.Hook> hooks = [];
    private readonly List<bool> stuck = []; private readonly List<float> worn = []; private readonly List<(int A, int B, int C)> faces = [];
    /// <summary>Sides that a blade went through. Kept between movements, for a corner parts only when the cut has reached both sides of it.</summary>
    private readonly HashSet<(int, int)> cut = []; private readonly List<(Vector3 A0, Vector3 B0, Vector3 A1, Vector3 B1)> sweeps = []; private bool scored;
    private readonly record struct Link(int A, int B, float Length, float Firm);
    private Link[] links = [], busy = []; private bool[] rim = []; private int[] sheet = []; private bool changed = true;
    private readonly List<(int A, int B)> border = [];
    private readonly List<(int Point, Vector3 Offset)> held = []; private Vector3 hand;

    public bool Fur => fur; public int Points => x.Count; public int Drawn => drawn.Count(d => d); public int Free => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(stuck).Count(false); public bool Holding => held.Count > 0;

    public MeatSkin(MeatSoft soft, MeatSurface surface, MeatTissue tissue, bool hide = false, int side = 1)
    {
        half = side;         (this.soft, this.tissue, fur) = (soft, tissue, hide); if (hide) { (Spacing, Gap, fold, Limit, bond, yield, grip) = (.0052f, .0024f, .5f, .0016f, .4f, .04f, .026f); if (Leg) { Spacing = .0072f; hairs = 15; } if (Ribs) { (Spacing, hairs, yield) = (.0062f, RackHairs, .16f); for (int r = 0; r < MeatRib.Racks; r++) WrapRibs(surface, r); Knit(); Curl(); return; } Wrap(surface); Follow(); for (int n = 0; n < x.Count; n++) x[n] = place[n]; Knit(); if (MeatFlank.On) hem = [.. Enumerable.Range(0, x.Count).Where(n => rim[n])]; return; }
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

    // Only an intact, untouched side of the hanging deer follows the meat exactly.
    // Direct calls during a cut, a new seam or a change of pose invalidate this shortcut.
    private int followed = -1, followedKnit, followedBody = -1;
    private Vector3[] followSmooth = [], followOn = [];
    internal void FollowPrepared()
    {
        bool fixedSide = SkinFirst && !off && soft.Nailed && !Holding &&
            raised7.Length == 0 && dry.Count == 0 && Whole6;
        if (fixedSide && followed >= 0 && followedKnit == knitted &&
            (followed == soft.DrawingRevision || followedBody == soft.BodyRevision)) return;
        Follow();
        if (fixedSide)
        {
            followed = soft.DrawingRevision; followedKnit = knitted;
            followedBody = soft.BodyRevision;
            foreach (var hook in hooks)
                if (!soft.OnBody(hook.Cell)) { followedBody = -1; break; }
        }
    }

    /// <summary>Takes the places on the moved meat. Call after the meat prepared its drawing; stuck points move along at once.</summary>
    public void Follow()
    {
        followed = -1;
        if (Stripped) return;
        bool hang = version != soft.Version; version = soft.Version;
        if (followOn.Length < x.Count) { followSmooth = new Vector3[x.Count]; followOn = new Vector3[x.Count]; }
        var smooth = followSmooth; var on = followOn;
        for (int n = 0; n < x.Count; n++)
        {
            if (Idle7(n)) continue; if (hang || hooks[n] == default) hooks[n] = soft.Attach(rest[n]); if (hooks[n].Cell < 0) { if (stuck[n]) { stuck[n] = false; changed = true; } continue; }
            (on[n], up[n]) = soft.DeformNow(hooks[n], rest[n].Normal);
        }
        // Thick hide bridges the small bends of the meat: neighbours stand off the same way, or the gap below would stretch it.
        for (int turn = 0; fur && turn < 3; turn++) { for (int n = 0; n < x.Count; n++) smooth[n] = up[n] * 2; foreach (var l in links) if (l.Firm == 1) { smooth[l.A] += up[l.B]; smooth[l.B] += up[l.A]; } for (int n = 0; n < x.Count; n++) if (smooth[n].LengthSquared() > 1e-6f) up[n] = Vector3.Normalize(smooth[n]); }
        for (int n = 0; n < x.Count; n++)
        {
            if (Idle7(n) || hooks[n].Cell < 0) continue; var normal = up[n]; var p = on[n] + normal * Gap;
            if (off && soft.PoleHeat != null && stuck[n]) p = RoundHem(n, p);
            if (raised7.Length > 0) p += Lifted7(rest[n].Anchor); if (stuck[n]) x[n] += p - place[n]; place[n] = p;
        }
        if (links.Length > 0 && !SkinFirst) Part(); Roll();
    }

    private readonly HashSet<int> grafts = [];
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
            if (grafts.Contains(odd) && soft.PieceAt(rest[odd].Anchor) == soft.PieceAt(rest[kept].Anchor)) continue; // it was moved over before and is still far off: once more would not help, and would go on for ever
            var key = (odd, soft.PieceAt(rest[kept].Anchor)); if (!made.TryGetValue(key, out int copy))
            {
                copy = Add(rest[odd] with { Anchor = rest[kept].Anchor }); made[key] = copy; grafts.Add(copy); hooks[copy] = soft.Attach(rest[copy]);
                if (hooks[copy].Cell >= 0) { var (p, normal) = soft.DeformNow(hooks[copy], rest[copy].Normal); x[copy] = place[copy] = p + normal * Gap; up[copy] = normal; } else x[copy] = place[copy] = x[kept];
            }
            faces[f] = (t.A == odd ? copy : t.A, t.B == odd ? copy : t.B, t.C == odd ? copy : t.C);
        }
        if (made.Count > 0) Knit();
        bool Long(int a, int b) => soft.PieceAt(rest[a].Anchor) != soft.PieceAt(rest[b].Anchor) || !Ribs /* under a hard pull the hide of a loin stretches, but does not tear */ && Vector3.Distance(x[a], x[b]) > 1.6f * Vector3.Distance(rest[a].Position, rest[b].Position) + .001f;
    }

    /// <summary>Where a big part comes off, what hide still runs over to the rest tears along the edge of it, and each side keeps its own. A loose rag between the two stays behind, or its weight would draw the hide off.</summary>
    public int Sever(Func<int, int> part, int stays)
    {
        if (Stripped) return 0;
        var side = new List<int>(new int[x.Count]); var next = new List<int>[x.Count]; for (int n = 0; n < next.Length; n++) next[n] = []; foreach (var l in links) if (l.Firm == 1) { next[l.A].Add(l.B); next[l.B].Add(l.A); }
        var ready = new Queue<int>(); for (int n = 0; n < side.Count; n++) if (stuck[n] && hooks[n].Cell >= 0) side[n] = part(rest[n].Anchor) + 2;
        foreach (bool first in new[] { true, false }) { for (int n = 0; n < side.Count; n++) if (side[n] != 0 && side[n] == stays + 2 == first) ready.Enqueue(n); while (ready.TryDequeue(out int n)) foreach (int m in next[n]) if (side[m] == 0) { side[m] = side[n]; ready.Enqueue(m); } }
        var made = new Dictionary<(int, int), int>(); int count = 0;
        for (int turn = 0; turn < 2; turn++) for (int f = 0; f < faces.Count; f++) // where three parts meet, it takes two turns
        {
            var t = faces[f]; int a = side[t.A], b = side[t.B], c = side[t.C]; if (a == b && b == c) continue; var (odd, kept) = a == b ? (t.C, t.A) : b == c ? (t.A, t.B) : (t.B, t.C); count++;
            if (!made.TryGetValue((odd, side[kept]), out int copy))
            {
                copy = Add(rest[odd] with { Anchor = rest[kept].Anchor }); made[(odd, side[kept])] = copy; side.Add(side[kept]); hooks[copy] = soft.Attach(rest[copy]); x[copy] = place[copy] = x[odd]; up[copy] = up[odd]; v[copy] = default; stuck[copy] = stuck[kept]; if (dry.Contains(kept)) dry.Add(copy);
            }
            faces[f] = (t.A == odd ? copy : t.A, t.B == odd ? copy : t.B, t.C == odd ? copy : t.C);
        }
        dry.RemoveWhere(n => n < side.Count && side[n] != stays + 2); /* a rag that was laid aside goes along too */ Wake(); if (count > 0) Knit(); return count;
    }

    /// <summary>Makes the links anew from the triangles.</summary>
    private void Knit()
    {
        // Shreds of a few triangles beside a cut are not kept.
        var root = Enumerable.Range(0, x.Count).ToArray(); int Find(int n) { while (root[n] != n) n = root[n] = root[root[n]]; return n; }
        foreach (var (a, b, c) in faces) { root[Find(a)] = Find(b); root[Find(b)] = Find(c); } var size = new int[x.Count]; for (int n = 0; n < x.Count; n++) size[Find(n)]++; sheet = [.. root.Select((_, n) => Find(n))];
        if (faces.RemoveAll(f => size[Find(f.A)] <= (off || spare7 ? 2 : 12)) > 0) { var used = faces.SelectMany(f => new[] { f.A, f.B, f.C }).ToHashSet(); for (int n = 0; n < x.Count; n++) if (!used.Contains(n)) stuck[n] = true; held.RemoveAll(p => !used.Contains(p.Point)); }
        drawn = new bool[x.Count]; foreach (var (a, b, c) in faces) drawn[a] = drawn[b] = drawn[c] = true;
        // Preserve face/edge order without allocating two arrays per triangle.
        var sides = new Dictionary<(int, int), (int First, int Second)>(faces.Count * 2);
        void Edge(int a, int b, int c)
        {
            ref var side = ref CollectionsMarshal.GetValueRefOrAddDefault(sides, a < b ? (a, b) : (b, a), out bool seen);
            if (seen) side.Second = c; else side = (c, -1);
        }
        void Border(int a, int b)
        {
            if (sides[a < b ? (a, b) : (b, a)].Second < 0) border.Add((a, b));
        }
        foreach (var (a,b,c) in faces) { Edge(a,b,c); Edge(b,c,a); Edge(c,a,b); }
        border.Clear();
        foreach (var (a,b,c) in faces) { Border(a,b); Border(b,c); Border(c,a); }
        var list = new List<Link>(sides.Count * 2); rim = new bool[x.Count];
        foreach (var ((a, b), (c, d)) in sides)
        {
            list.Add(new(a, b, Vector3.Distance(rest[a].Position, rest[b].Position), 1)); if (d < 0) { rim[a] = rim[b] = true; continue; }
            list.Add(new(c, d, Vector3.Distance(rest[c].Position, rest[d].Position), fold)); // resists folding a little
        }
        links = [.. list]; changed = true; knitted++;
    }

    /// <summary>What a step of the skin takes, milliseconds, smoothed.</summary>
    public double StepTime { get; private set; }
    public void Step()
    {
#if WEB
        // Soft bodies may catch up twice. One new hide state per XR sample.
        if (XrHeld) { if (XrStepped) return; XrStepped=true; }
#endif
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
#if WEB
        double begin = SolverNow();
#endif
        Advance();
#if WEB
        skinTotal += SolverNow() - begin;
#endif
        StepTime += (System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds - StepTime) * .05;
    }
    private bool odd; private bool Broad => SkinFirst && Holding && unrolled > 450;
    // Scratch storage belongs to this hide and is replaced when cutting changes the point count.
    private (Vector3 At, Vector3 Up, bool Any)[] stepGround = [];
    private bool[] stepKnown = [], stepFingers = [];
    private float[] stepLoad = [], stepGive = [], stepHeight = [], stepNear = [];
    private int[] stepMany = [];
    private Vector3[] stepWas = [], stepFace = [];
    // The hide being peeled only changes its attachments before the first
    // substep. Include the entire constraint/contact neighbourhood. Points on
    // other sheets already fixed to their rest pose need no gather or scatter.
    private int[] region = [];
    private bool[] touchesRegion = [];
    private int SolverRegion(int count, bool[] known, bool[] fingers)
    {
        if (!SkinFirst || changed || LinkCount == 0) return count;
        if (region.Length != count) { region = new int[count]; touchesRegion = new bool[count]; }
        var used = touchesRegion;
        for (int i = 0; i < count; ++i)
            used[i] = known[i] || fingers[i] || (stuck[i] && x[i] != place[i]);
        foreach (ref readonly var l in woven.AsSpan(0, LinkCount)) used[l.A] = used[l.B] = true;
        foreach (var layer in layers)
        {
            var (a,b,c) = faces[layer.Face];
            used[layer.Point] = used[a] = used[b] = used[c] = true;
        }
        int active = 0;
        for (int i = 0; i < count; ++i) if (used[i]) region[active++] = i;
        return active;
    }
    private void Advance()
    {
        if (SkinFirst)
        {
            soft.Tugs.Clear();
            if (!Holding) { Blade = null; Force = 0; return; }
            DrawBack();
        }
        Undercut(); bool broad = Broad; Substeps = broad ? 6 : 12; float wider = 12f / Substeps;
        bool coarse = false;
#if WEB
        coarse = SkinFirst && Holding && fur && unrolled >= 96 && diamonds.Length != 0;
        if (!coarse && interpolated.Count != 0) { interpolated.Clear(); Array.Clear(omitted); changed = true; }
#endif
        if (changed && !coarse) { changed = false; busy = Apiece(links.Where(l => (!stuck[l.A] || !stuck[l.B]) && !Sleeps(l.A))); }
        if (fur) Rouse(); soft.Tugs.Clear(); if ((busy.Length == 0 || LinkCount == 0) && held.Count == 0) return; if (pulls.Length != x.Count) pulls = new Vector3[x.Count]; Array.Clear(pulls); float h = MeatSoft.StepTime / Substeps; int count = x.Count;
        // The meat below each free point is found once per step.
        if (stepGround.Length != count)
        {
            stepGround = new (Vector3, Vector3, bool)[count]; stepKnown = new bool[count]; stepFingers = new bool[count];
            stepLoad = new float[count]; stepGive = new float[count]; stepHeight = new float[count]; stepWas = new Vector3[count];
            if (fur) { stepNear = new float[count]; stepMany = new int[count]; stepFace = new Vector3[count]; }
        }
        var ground = stepGround; var known = stepKnown;
        for (int n = 0; n < count; n++) known[n] = !stuck[n] && !Sleeps(n);
        var fingers = stepFingers; Array.Clear(fingers);
        foreach (var handPoint in held) fingers[handPoint.Point] = true;
#if WEB
        double stamp = SolverNow();
        ++skinSteps;
#endif
        if (fur && (!(broad && (odd = !odd)) || coarse && homeOf != knitted)) Layers();
#if WEB
        skinSearch += SolverNow() - stamp;
        stamp = SolverNow();
        if (coarse) ReduceSheet(known, fingers);
        skinSheet += SolverNow() - stamp;
        stamp = SolverNow();
#endif
        Parallel.For(0, count, n => ground[n] = known[n] ? soft.SkinNear(x[n]) : default);
#if WEB
        skinMeat += SolverNow() - stamp;
        stamp = SolverNow();
#endif
        // Hide that lies on its hairy side is held up by the hair.
        var high = stepHeight;
        if (fur)
        {
            var face = stepFace; Array.Clear(face);
            foreach (var (a, b, c) in faces) { var n = Vector3.Cross(x[b] - x[a], x[c] - x[a]); face[a] += n; face[b] += n; face[c] += n; }
            for (int n = 0; n < count; n++) high[n] = Vector3.Dot(face[n], ground[n].Any ? ground[n].Up : Vector3.UnitY) < 0 ? .0065f : 0;
            var near = stepNear; var many = stepMany; Array.Clear(many);
            for (int turn = 0; turn < 3; turn++)
            {
                Array.Clear(near);
                foreach (ref readonly var l in busy.AsSpan(0, single + four))
                {
                    near[l.A] += high[l.B]; near[l.B] += high[l.A];
                    if (turn == 0) { many[l.A]++; many[l.B]++; }
                }
                for (int n = 0; n < count; n++) if (many[n] > 0) high[n] = (high[n] + near[n] / many[n]) / 2;
            }
        }
        float push = (fur ? .0002f : .0005f) * wider;
        var was = stepWas; var load = stepLoad; float tight = 0; var give = stepGive;
        for (int n = 0; n < count; n++) give[n] = fingers[n] ? fur ? .06f : 0 : stuck[n] ? .05f : 1;
        float drag = fur && held.Count == 0 ? 5 + Math.Min(60, idle * .5f) : 5; // left alone, leather soon stops swinging
        int active = SolverRegion(count, known, fingers);
#if WEB
        skinSetup += SolverNow() - stamp;
        skinSubs += Substeps;
        skinEdges += (double)Substeps * LinkCount;
        skinPairs += (double)Substeps * layers.Length;
        double sweepStart = SolverNow();
#endif
        for (int sub = 0; sub < Substeps; sub++)
        {
            // A point freed a moment ago takes part at once; a whole step later it would have been flung away.
            if (changed) { changed = false; busy = Apiece(links.Where(l => (!stuck[l.A] || !stuck[l.B]) && !Sleeps(l.A))); for (int n = 0; n < count; n++) if (!stuck[n] && !known[n] && !Sleeps(n)) { known[n] = true; ground[n] = soft.SkinNear(x[n]); } }
            for (int i = 0; i < active; i++) { int n = active == count ? i : region[i]; was[n] = x[n]; if (known[n] && !stuck[n] && !fingers[n]) x[n] += (v[n] + new Vector3(0, -9.81f, 0) * h) * h; }
            // The fingers pull only so hard: they wait when the sheet is tight.
            float reach = wider * (SkinFirst ? .00046f : Ribs ? .00032f : .0002f) *
                (SkinFirst && clean > 0 ? Math.Clamp(1.5f + 1.3f * clean - tight / .13f, .14f + .56f * clean, 1 + .5f * clean) : Math.Clamp(1.5f - tight / (fur ? .13f : .12f), SkinFirst ? .14f : fur ? 0 : .03f, 1));
#if WEB
            // 36 Hz grip samples need about 17 mm of travel per solve for a
            // 0.6 m/s hand. Keep the same cloth constraints and collision passes.
            if (XrHeld) reach = Math.Max(reach, .00160f * wider);
#endif
            foreach (var (n, offset) in held) { var pull = (hand + offset - x[n]) * .4f; float l = pull.Length(); if (l > reach) pull *= reach / l; x[n] += pull; }
            if (!SkinFirst || !fur) Array.Clear(load);
#if WEB
            stamp = SolverNow();
#endif
            if (fur) Apart(give, was, sub == 0);
#if WEB
            skinContacts += SolverNow() - stamp;
            stamp = SolverNow();
#endif
            tight = Tighten(give, load, active);
#if WEB
            skinConstraints += SolverNow() - stamp;
#endif
            strain = tight; // the sides have the last word, or layers would stretch the hide
            for (int i = 0; i < active; i++)
            {
                int n = active == count ? i : region[i];
                if (stuck[n])
                {
                    if (SkinFirst) { x[n] = place[n]; continue; }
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
#if WEB
        skinSweep += SolverNow() - sweepStart;
        if (coarse) FillSheet();
#endif
        if (Ribs && held.Count > 0 && !SkinFirst) Creep();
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
    private bool[] asleep = []; private Vector3[] seen = [], bed = []; private int idle, sinceLook; private readonly Dictionary<int, int> quiet = []; private bool Sleeps(int n) => n < asleep.Length && asleep[n] || (dry.Count != 0 && dry.Contains(n));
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

#if WEB
    private int[] layerStamp = [];
    private int layerVisit;
    private LayerPlane[] layerPlanes = [];
    private readonly List<(int Point, int Face, Vector3 Share, sbyte Side)> pendingLayers = [];
    private int[] pendingFirst = [];
#endif
    private const float Thick = .0026f, Aware = .0070f; private int[] first = []; private (int Point, int Face, Vector3 Share, sbyte Side)[] layers = [];
    /// <summary>Which points of the hide are close to another part of it, and on which side they came. The side is kept as long as they stay close.</summary>
    private void Layers()
    {
#if WEB
        // A nonzero stamp means the plane and bound are still valid. Leather
        // clears stamps only for faces with a moved corner or a new topology.
        if (layerVisit > int.MaxValue - x.Count) { Array.Clear(layerStamp); layerVisit = 0; }
        if (layerPlanes.Length < faces.Count)
        {
            layerPlanes = new LayerPlane[faces.Count];
        }
#endif
#if WEB
        double lap = SolverNow();
#endif
        Leather(); int count = x.Count; if (earlier.Length != count) earlier = [.. x]; if (homeOf != knitted || home.Length != count) { homeOf = knitted; home = [.. rest.Select(r => r.Position)]; }
#if WEB
        // The worker results and serial fallback both arrive in point order.
        // Keep the previous ranges alive for Had until the last point is done.
        pendingLayers.Clear();
        if (pendingFirst.Length != count + 1) pendingFirst = new int[count + 1];
        skinGrid += SolverNow() - lap;
        lap = SolverNow();
        int hits = ParallelContacts();
        skinQuery += SolverNow() - lap;
        lap = SolverNow();
        if (hits >= 0)
        {
            for (int n = 0, k = 0; n < count; n++)
            {
                pendingFirst[n] = pendingLayers.Count;
                while (k < hits && contacts[k].Point == n)
                {
                    ref readonly var h = ref contacts[k++];
                    var previous = Had(n, h.Face);
                    pendingLayers.Add((n, h.Face, new(1 - h.U - h.W, h.U, h.W),
                        previous != 0 ? previous : Came(n, h.Face, h.Far)));
                }
            }
        }
        else
        for (int n = 0; n < count; n++)
        {
            pendingFirst[n] = pendingLayers.Count;
            if (stuck[n] || Sleeps(n)) continue;
            int visit = ++layerVisit;
#else
        var found = new List<(int, int, Vector3, sbyte)>[count]; Parallel.For(0, count, n =>
        {
            if (stuck[n] || Sleeps(n)) return;
            List<(int, int, Vector3, sbyte)>? own = null;
#endif
            var x = CollectionsMarshal.AsSpan(this.x); var faces = CollectionsMarshal.AsSpan(this.faces);
            var p = x[n]; float aware = Aware + Math.Min(.02f, Vector3.Distance(p, earlier[n])); Vector3 lo = p - new Vector3(aware), hi = p + new Vector3(aware);
            int x1 = Of(hi.X), y0 = Of(lo.Y), y1 = Of(hi.Y), z0 = Of(lo.Z), z1 = Of(hi.Z);
            var original = home[n]; int sheetId = sheet[n];
#if WEB
            float awareSquared = aware * aware;
#endif
            for (int i = Of(lo.X); i <= x1; i++) for (int j = y0; j <= y1; j++) for (int k = z0; k <= z1; k++) { int slot = Slot(i, j, k); for (int m = starts[slot], stop = starts[slot+1]; m < stop; m++)
            {
                int t = lying[m];
#if WEB
                if (layerStamp[t] == visit) continue;
                if (layerStamp[t] == 0) UpdatePlane(t);
                layerStamp[t] = visit;
                ref var plane = ref layerPlanes[t];
                // Plane distance is perpendicular to the projected radius.
                if (Vector3.DistanceSquared(p, plane.Center) > awareSquared + plane.RadiusSquared) continue;
                var (a, b, c) = faces[t];
                if (a == n || b == n || c == n || sheet[a] == sheetId && Vector3.DistanceSquared(original, home[a]) < .016f * .016f) continue;
                if (plane.Area < 1e-14f) continue;
                var d = p - x[a];
                float far = Vector3.Dot(d, plane.Normal) / plane.Length;
                if (MathF.Abs(far) > aware) continue;
                var e1 = plane.Edge1; var e2 = plane.Edge2; var up = plane.Normal; float area = plane.Area;
#else
                var (a, b, c) = faces[t]; if (a == n || b == n || c == n || sheet[a] == sheetId && Vector3.DistanceSquared(original, home[a]) < .016f * .016f) continue;
                Vector3 at = x[a], e1 = x[b] - at, e2 = x[c] - at, d = p - at, up = Vector3.Cross(e1, e2); float area = up.LengthSquared(); if (area < 1e-14f) continue; float far = Vector3.Dot(d, up) / MathF.Sqrt(area); if (MathF.Abs(far) > aware) continue;
#endif
                float w = Vector3.Dot(Vector3.Cross(e1, d), up) / area;
                if (w < -.05f) continue;
                float u = Vector3.Dot(Vector3.Cross(d, e2), up) / area;
                if (u < -.05f || u + w > 1.05f) continue;
#if WEB
                pendingLayers.Add((n, t, new(1 - u - w, u, w), Had(n, t) is var side and not 0 ? side : Came(n, t, far)));
#else
                bool twice = false; for (int o = 0; own is not null && o < own.Count; o++) twice |= own[o].Item2 == t; if (twice) continue;
                (own ??= []).Add((n, t, new(1 - u - w, u, w), Had(n, t) is var side and not 0 ? side : Came(n, t, far)));
#endif
            } }
#if WEB
        }
        pendingFirst[count] = pendingLayers.Count;
        (first, pendingFirst) = (pendingFirst, first);
        if (layers.Length != pendingLayers.Count) layers = new (int, int, Vector3, sbyte)[pendingLayers.Count];
        pendingLayers.CopyTo(layers);
        skinOrganise += SolverNow() - lap;
        lap = SolverNow();
        Agree();
        skinResolve += SolverNow() - lap;
        separationsDirty = true;
#else
            if (own is not null) found[n] = own;
        });
        var starts1 = new int[count + 1]; for (int n = 0; n < count; n++) starts1[n + 1] = starts1[n] + (found[n]?.Count ?? 0);
        var now = new (int Point, int Face, Vector3 Share, sbyte Side)[starts1[count]]; for (int n = 0; n < count; n++) found[n]?.CopyTo(now, starts1[n]); (layers, first) = (now, starts1); Agree();
#endif
        // Over the border to the next triangle the side stays the same.
        x.CopyTo(earlier);
        sbyte Had(int n, int t) { if (first.Length == count + 1) for (int k = first[n]; k < first[n + 1]; k++) if (layers[k].Face == t) return layers[k].Side; return 0; }
        sbyte Came(int n, int t, float far) { if (lastSide.Length == count && lastSide[n] != 0 && lastFace[n] < faces.Count && Vector3.DistanceSquared(rest[faces[lastFace[n]].A].Position, rest[faces[t].A].Position) < .020f * .020f) return lastSide[n]; var (a, b, c) = faces[t]; float then = Vector3.Dot(earlier[n] - earlier[a], Vector3.Cross(earlier[b] - earlier[a], earlier[c] - earlier[a])); return (sbyte)((then != 0 ? then : far) >= 0 ? 1 : -1); }
        if (lastSide.Length != count) { lastSide = new sbyte[count]; lastFace = new int[count]; } Array.Clear(lastSide); foreach (var (n, t, _, side) in layers) (lastSide[n], lastFace[n]) = (side, t);
    }
    private sbyte[] agreedSides = [];
    private Vector3[] voteOrigins = [];
    /// <summary>A few points that slipped through to the wrong side go back to the side of their neighbours.</summary>
    private void Agree()
    {
        if (layers.Length == 0) return;
        EnsureNeighbours();
        // Read the old votes until every contact has been considered.
        if (agreedSides.Length < layers.Length) agreedSides = new sbyte[layers.Length];
        // Neighbour votes repeatedly read the same face's rest position.
        // Gather once in contact order. Stop only on a proven majority:
        // every unvisited neighbour contributes at most one vote.
        if (voteOrigins.Length < layers.Length) voteOrigins = new Vector3[layers.Length + layers.Length / 4];
        var triangles = CollectionsMarshal.AsSpan(faces);
        for (int k = 0; k < layers.Length; ++k) voteOrigins[k] = home[triangles[layers[k].Face].A];
        Parallel.For(0, layers.Length, k =>
        {
            var (n, _, _, side) = layers[k];
            var origin = voteOrigins[k];
            int same = 0, other = 0, left = next[n].Length;
            foreach (int m in next[n])
            {
                int vote = 0;
                for (int j = first[m], end = first[m + 1]; j < end; ++j)
                    if (Vector3.DistanceSquared(voteOrigins[j], origin) < .012f * .012f)
                        vote += layers[j].Side;
                if (vote * side > 0) same++;
                else if (vote != 0) other++;
                --left;
                if (other + left <= same || other + left < 2 || (other >= 2 && other > same + left)) break;
            }
            agreedSides[k] = other >= 2 && other > same ? (sbyte)-side : side;
        });
        for (int k = 0; k < layers.Length; k++) layers[k].Side = agreedSides[k];
    }
    private Vector3[] home = []; private int homeOf = -1; private int[][] next = []; private Link[]? nextOf;
    // Direct edges only. Skin contact voting and undercutting must never cross
    // a slit via one of the longer bending constraints.
    private void EnsureNeighbours()
    {
        if (nextOf == links) return;
        var counts = new int[x.Count];
        foreach (var l in links) if (l.Firm == 1) { counts[l.A]++; counts[l.B]++; }
        next = new int[counts.Length][];
        for (int n = 0; n < counts.Length; n++) next[n] = counts[n] == 0 ? [] : new int[counts[n]];
        Array.Clear(counts);
        foreach (var l in links) if (l.Firm == 1)
        {
            next[l.A][counts[l.A]++] = l.B;
            next[l.B][counts[l.B]++] = l.A;
        }
        nextOf = links;
    }
    private Vector3[] earlier = []; private sbyte[] lastSide = []; private int[] lastFace = [];
    /// <summary>Keeps two layers of leather a thickness apart.</summary>
    private void Apart(float[] give, Vector3[] was, bool firstSubstep)
    {
#if WEB
        if (layers.Length != 0) ResolveContacts(give, was, firstSubstep);
#else
        foreach (var (n, t, share, side) in layers)
        {
            var (a, b, c) = faces[t]; var up = Vector3.Cross(x[b] - x[a], x[c] - x[a]); float l = up.Length(); if (l < .3f * Vector3.Cross(home[b] - home[a], home[c] - home[a]).Length() || l < 1e-8f) continue; up *= side / l; /* a crushed triangle has no trusty side */ var on = x[a] * share.X + x[b] * share.Y + x[c] * share.Z; float deep = Thick - Vector3.Dot(x[n] - on, up); if (deep <= 0 || deep > .012f) continue;
            float wn = give[n], wa = give[a] * share.X, wb = give[b] * share.Y, wc = give[c] * share.Z, all = wn + wa * share.X + wb * share.Y + wc * share.Z; if (all < .01f) continue;
            float near = -Vector3.Dot(x[n] - was[n] - (x[a] - was[a]) * share.X - (x[b] - was[b]) * share.Y - (x[c] - was[c]) * share.Z, up), stop = Math.Min(Math.Min(deep, .0012f), Math.Max(0, near)) / all, ease = Math.Min(deep - stop * all, .00012f) / all; var move = up * (stop + ease); var free = up * ease;
            x[n] += move * wn; was[n] += free * wn; x[a] -= move * wa; was[a] -= free * wa; x[b] -= move * wb; was[b] -= free * wb; x[c] -= move * wc; was[c] -= free * wc;
        }
#endif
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
    /// <summary>The flap in the hand is let go where it lies, and leather keeps that fold until it is taken again.</summary>
    public void Lay6() { if (held.Count == 0) return; int own = sheet[held[0].Point]; Release(); for (int n = 0; n < x.Count; n++) if (sheet[n] == own && !stuck[n]) { v[n] = default; dry.Add(n); } changed = true; }
    public void LiftBlade() { sweeps.Clear(); scored = false; }
    // ---- hide that covers a whole side, cut wherever one likes -----------------------------------------------------------
    private HashSet<int> hem = []; private Vector3[] open = [];
    /// <summary>Before a stroke: remembers where the hide is open already.</summary>
    public void Begin() { LiftBlade(); open = [.. Enumerable.Range(0, x.Count).Where(Lip).Select(n => x[n])]; }
    private bool Lip(int n) => SkinFirst ? drawn[n] && rim[n] && !hem.Contains(n) : (rim[n] || !stuck[n]) && !(stuck[n] && hem.Contains(n));
    /// <summary>Whether the hide was open here, or bare, when the stroke began.</summary>
    public bool Open(Vector3 at, float reach) { foreach (var p in open) if (Vector3.DistanceSquared(p, at) < reach * reach) return true; return false; }
    /// <summary>Whether a place was bare before this stroke: an old opening is near, or no hide at all.</summary>
    public bool Clear(Vector3 at) { if (Open(at, .009f)) return true; foreach (var p in x) if (Vector3.DistanceSquared(p, at) < .012f * .012f) return false; return true; }
    /// <summary>The lip of a cut, or loose hide, nearest to a place: where, on which sheet and how far.</summary>
    public (Vector3 At, int Sheet, float Far, int Point)? Lips(Vector3 at) {
        // Two lips lie side by side along a cut. Meant is the one that is reached over the hide from under the finger, which never leads across a cut.
        (int A, int B, int C)? under = null; float near = .034f * .034f; foreach (var (a, b, c) in faces) { if (Vector3.DistanceSquared(x[a], at) > .05f * .05f) continue; float d = Vector3.DistanceSquared(Closest(at, x[a], x[b], x[c]), at); if (d < near) (near, under) = (d, (a, b, c)); }
        if (under is not { } on) return null; var next = new Dictionary<int, List<int>>(); foreach (var (a, b, c) in faces) if (Vector3.DistanceSquared(x[a], at) < .06f * .06f) { Join(a, b); Join(b, c); Join(c, a); }
        void Join(int a, int b) { if (!next.TryGetValue(a, out var one)) next[a] = one = []; one.Add(b); if (!next.TryGetValue(b, out var two)) next[b] = two = []; two.Add(a); }
        var way = new PriorityQueue<int, float>(); var done = new HashSet<int>(); foreach (int n in new[] { on.A, on.B, on.C }) way.Enqueue(n, Vector3.Distance(x[n], at));
        while (way.TryDequeue(out int n, out float gone)) { if (!done.Add(n)) continue; if (gone > .05f) break; if (Lip(n)) return (x[n], sheet[n], Vector3.Distance(x[n], at), n); if (next.TryGetValue(n, out var beside)) foreach (int m in beside) if (!done.Contains(m)) way.Enqueue(m, gone + Vector3.Distance(x[n], x[m])); }
        return null;
    }
    /// <summary>From a point of a lip over the hide that hangs on it: never across the cut.</summary>
    public Vector3 Over(int point)
    {
        var next = new Dictionary<int, List<int>>(); foreach (var (a, b, c) in faces) if (Vector3.DistanceSquared(x[a], x[point]) < .04f * .04f) { Join(a, b); Join(b, c); Join(c, a); }
        void Join(int a, int b) { if (!next.TryGetValue(a, out var one)) next[a] = one = []; one.Add(b); if (!next.TryGetValue(b, out var two)) next[b] = two = []; two.Add(a); }
        var way = new PriorityQueue<int, float>(); var done = new HashSet<int>(); way.Enqueue(point, 0); var sum = Vector3.Zero; while (way.TryDequeue(out int n, out float gone)) { if (!done.Add(n)) continue; if (gone > .025f) break; sum += SkinFirst ? place[n] - place[point] : x[n] - x[point]; if (next.TryGetValue(n, out var beside)) foreach (int m in beside) if (!done.Contains(m)) way.Enqueue(m, gone + Vector3.Distance(x[n], x[m])); }
        return done.Count < 3 ? default : sum / done.Count;
    }
    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, normal = Vector3.Cross(ab, ac); float whole = normal.LengthSquared();
        if (whole > 1e-16f) { float v = Vector3.Dot(Vector3.Cross(p - a, ac), normal) / whole, w = Vector3.Dot(Vector3.Cross(ab, p - a), normal) / whole; if (v >= 0 && w >= 0 && v + w <= 1) return a + ab * v + ac * w; }
        static Vector3 Side(Vector3 p, Vector3 a, Vector3 b) { var d = b - a; return a + d * Math.Clamp(Vector3.Dot(p - a, d) / Math.Max(1e-12f, d.LengthSquared()), 0, 1); }
        return new[] { Side(p, a, b), Side(p, b, c), Side(p, c, a) }.MinBy(q => Vector3.DistanceSquared(p, q));
    }

    private float Outside(Vector3 p) => (float)(Leg ? MeatLeg.Outer(new(p.X, p.Y, p.Z)) : MeatShapes.Haunch(new(p.X, p.Y, p.Z)));
    /// <summary>Whether some of the sheet still sticks to this lump.</summary>
    /// <summary>Hide that can be seen still sticks to this lump. Shreds that are no longer drawn, and a patch as small as a finger tip, do not count.</summary>
    public bool Covers(int piece) { int many = 0; for (int n = 0; n < x.Count; n++) if (stuck[n] && n < drawn.Length && drawn[n] && hooks[n].Cell >= 0 && soft.PieceAt(rest[n].Anchor) == piece && ++many > 5) return true; return false; }
    private bool[] drawn = []; // points that some triangle uses

    private bool Ribs => tissue.Volume.Ribs; private readonly List<(int Point, int Row)> flap = []; private readonly HashSet<int> dry = []; private int[] hinges = []; private int hingesOf = -1;
    /// <summary>A small hide over the outer side of a rib loin: rows from the ends of the ribs over the eye and down the back.</summary>
    private void WrapRibs(MeatSurface surface, int rack)
    {
        const int nx = 16, nz = 27; float from = (float)(MeatRib.Middle(rack * MeatRib.Count) - MeatRib.Pitch / 2) + .0008f, wide = (Math.Min((float)MeatRib.Pitch * MeatRib.Count, rack == 2 ? .0915f : 1) - .0016f) / (nx - 1);
        var outside = surface.Patches.Values.SelectMany(p => p.Vertices).Where(c => MeatRib.Of(new(c.Position.X, c.Position.Y, c.Position.Z)) == rack).ToArray(); var points = new SurfaceVertex[nx * nz]; var has = new bool[nx * nz];
        // The whole of it, not the free ends of the bones: those stand out of the hide.
        static double At(double y, double z, double x) => MeatRib.Meat(new(x, y, z)); 
        Parallel.For(0, nx, i =>
        {
            double px = from + wide * i, z = .0080 + .0022 * (MeatJuice.Patch(new((float)px, 0, 0), 60) - .5), y = .08; while (At(y, z, px) > 0 && y > -.08) y -= .0004; const double step = .0005; double went = 0; int row = 0;
            for (int n = 0; n < 700 && row < nz; n++)
            {
                double gy = (At(y + step, z, px) - At(y - step, z, px)) / (2 * step), gz = (At(y, z + step, px) - At(y, z - step, px)) / (2 * step), l = Math.Max(1e-6, Math.Sqrt(gy * gy + gz * gz)); gy /= l; gz /= l; double off = At(y, z, px) / l; y -= gy * off; z -= gz * off;
                if (went >= row * Spacing) { var p = new Vector3((float)px, (float)y, (float)z); if (gy > -.55 || row < 6) { points[row * nx + i] = tissue.Uneven(outside.MinBy(c => Vector3.DistanceSquared(c.Position, p)) with { Position = p, Normal = Vector3.Normalize(new(0, (float)gy, (float)gz)) }); has[row * nx + i] = true; } row++; }
                y += gz * step; z -= gy * step; went += step;
            }
        });
        var slot = new int[nx * nz]; Array.Fill(slot, -1); for (int k = 0; k + 1 < nz; k++) for (int i = 0; i + 1 < nx; i++) { int a = k * nx + i, b = a + 1, c = a + nx + 1, d = a + nx; if (((i ^ k) & 1) == 0) { Face(a, d, c); Face(a, c, b); } else { Face(a, d, b); Face(b, d, c); } }
        void Face(int a, int b, int c) { if (!has[a] || !has[b] || !has[c]) return; int p = Slot(a), q = Slot(b), r = Slot(c); var n = Vector3.Cross(points[b].Position - points[a].Position, points[c].Position - points[a].Position); faces.Add(Vector3.Dot(n, points[a].Normal) > 0 ? (p, q, r) : (p, r, q)); }
        int Slot(int n) { if (slot[n] < 0) { slot[n] = Add(points[n]); if (n / nx < Lifted) flap.Add((slot[n], n / nx)); } return slot[n]; }
    }
    private const int Lifted = 5;
    /// <summary>At the ends of the ribs somebody has begun: the hem is turned back and shows its white side. After the lumps were set down, all of the hide goes to where they lie now.</summary>
    public void Curl()
    {
        for (int n = 0; n < x.Count; n++) hooks[n] = default; version = -1; Follow(); for (int n = 0; n < x.Count; n++) { x[n] = place[n]; v[n] = default; } dry.Clear(); foreach (var (n, row) in flap) if (row < Lifted - 1) { dry.Add(n); stuck[n] = false; } Roll(); changed = true;
    }
    /// <summary>The hem is stiff and stays rolled, wherever the lump goes, until fingers take it.</summary>
    private void Roll()
    {
        if (dry.Count == 0) return; if (hingesOf != knitted || hinges.Length != flap.Count)
        {
            hingesOf = knitted; hinges = new int[flap.Count]; var line = flap.Where(f => f.Row == Lifted - 1).Select(f => f.Point).ToArray();
            for (int k = 0; k < flap.Count; k++) { int n = flap[k].Point; hinges[k] = line.Length == 0 ? -1 : line.MinBy(m => MathF.Abs(rest[m].Position.X - rest[n].Position.X) + (sheet[m] == sheet[n] ? 0 : 9)); }
        }
        for (int k = 0; k < flap.Count; k++)
        {
            // It rolls back over the row where it is still held.
            var (n, row) = flap[k]; int hinge = hinges[k]; if (row == Lifted - 1 || hinge < 0 || !dry.Contains(n)) continue; float s = (Lifted - 1 - row) * Spacing; var back = place[n] - place[hinge]; var u = up[hinge]; back -= u * Vector3.Dot(back, u); if (back.LengthSquared() < 1e-10f) continue; back = Vector3.Normalize(back);
            const float round = .0085f; float a = s / round; x[n] = place[hinge] + back * (round * MathF.Sin(a)) + u * (round * (1 - MathF.Cos(a))); v[n] = default;
        }
    }

    /// <summary>Lays the hide around the lump from one side over the top to the other: columns along the fibres, rows of even spacing around them.</summary>
    private void Wrap(MeatSurface surface)
    {
        bool side = MeatFlank.On; int before = side ? (int)(-MeatFlank.Front / Spacing) : 0, nx = side ? before + (int)(MeatFlank.Tail / Spacing) + 1 : Leg ? 43 : 39, nz = Leg ? 47 : MeatFlank.On && MeatFlank.Hip ? 73 : 61; if (!side) before = nx / 2; float shift = side ? 0 : Leg ? -.004f : 0, core = side ? (float)MeatFlank.Core : 0; const int turns = 300; var angle = new float[nx, nz]; var ends = new (float Low, float High, float First, float Last)[nx];
        (float Y, float Z)[] middles = [.. Enumerable.Range(0, nx).Select(i => { if (!side || !MeatFlank.Hip) return (core, 0f); var (y, z) = MeatFlank.Middle((i - before) * Spacing); return ((float)y, (float)z); })];
        Vector3 Out(float px, float turn) { var (cy, cz) = middles[Math.Clamp((int)MathF.Round((px - shift) / Spacing) + before, 0, nx - 1)]; var way = new Vector3(0, MathF.Cos(turn), MathF.Sin(turn)); double lo = 0, hi = side ? .14 : .12; if (side) { /* the body folds in on itself seen from here: its outermost side is meant */ lo = hi; while (lo > .02 && Outside(new Vector3(px, cy, cz) + way * (float)lo) > 0) { hi = lo; lo -= .004; } } for (int n = 0; n < 26; n++) { double mid = (lo + hi) / 2; if (Outside(new Vector3(px, cy, cz) + way * (float)mid) > 0) hi = mid; else lo = mid; } return new Vector3(px, cy, cz) + way * (float)hi; }
        Parallel.For(0, nx, i =>
        {
            float px = (i - before) * Spacing + shift; var length = new float[turns + 1]; var turn = new float[turns + 1]; int top = turns / 2; for (int n = 0; n <= turns; n++) turn[n] = (n - top) * ((side ? 1.55f + 1.50f * (float)MeatFlank.Legged(px) : 2.4f) / top);
            var line = turn.Select(t => Out(px, t)).ToArray(); for (int n = top + 1; n <= turns; n++) length[n] = length[n - 1] + Vector3.Distance(line[n], line[n - 1]); for (int n = top - 1; n >= 0; n--) length[n] = length[n + 1] - Vector3.Distance(line[n], line[n + 1]);
            int first = 0, last = turns; float hem = side ? core + (MeatFlank.Both ? .0002f : .009f) : -.020f + .008f * (MeatJuice.Patch(new(px, 0, 0), 60) - .5f); while (line[first].Y < hem) first++; while (line[last].Y < hem) last--; ends[i] = (length[first], length[last], turn[first], turn[last]);
            for (int k = 0; k < nz; k++) { float s = (k - nz / 2) * Spacing; int n = Array.FindIndex(length, l => l >= s); if (n < 1) n = s < 0 ? 1 : turns; angle[i, k] = turn[n - 1] + (turn[n] - turn[n - 1]) * Math.Clamp((s - length[n - 1]) / (length[n] - length[n - 1]), 0, 1); }
        });
        var outside = surface.Patches.Values.SelectMany(p => p.Vertices).ToArray(); var mine = outside; /* each half of the hide holds to the flesh of its own side, or a corner of it goes along with the other leg */ if (side && MeatFlank.Both) { bool Of(SurfaceVertex c, int which) { var v = tissue.Volume; return which * (v.Position(0, c.Anchor / v.Nx % v.Ny, 0).Y - MeatFlank.Core) > 0; } mine = [.. outside.Where(c => Of(c, half))]; outside = [.. outside.Where(c => Of(c, 1))]; } var points = new SurfaceVertex[nx * nz]; var has = new bool[nx * nz]; MeatNearest all6 = new(outside), own6 = ReferenceEquals(mine, outside) ? all6 : new(mine); /* asked for thousands of places */
        Parallel.For(0, nx * nz, n =>
        {
            int i = n % nx, k = n / nx; float px = (i - before) * Spacing + shift, s = (k - nz / 2) * Spacing; bool both = side && MeatFlank.Both; float spare = both ? Spacing * .5f : 0; if (s < ends[i].Low - spare || s > ends[i].High + spare) return;
            // Where both sides meet the last row lies on the middle itself.
            bool begins = both && s - Spacing * .5f < ends[i].Low, closes = both && s + Spacing * .5f >= ends[i].High; var p = Out(px, begins ? ends[i].First : closes ? ends[i].Last : angle[i, k]); var near = all6.To(p); if (Vector3.Distance(near.Position, p) > .004f) return; const float e = .0005f;
            points[n] = Turned(near with { Position = p, Normal = Vector3.Normalize(new(Outside(p + new Vector3(e, 0, 0)) - Outside(p - new Vector3(e, 0, 0)), Outside(p + new Vector3(0, e, 0)) - Outside(p - new Vector3(0, e, 0)), Outside(p + new Vector3(0, 0, e)) - Outside(p - new Vector3(0, 0, e)))) }); if (begins || closes) { var on = points[n]; points[n] = on with { Position = on.Position with { Y = core }, Normal = Sure(on.Normal with { Y = 0 }) }; } has[n] = true;
        });
        // The far side is the near one in a mirror.
        SurfaceVertex Turned(SurfaceVertex c) { if (half > 0) return tissue.Uneven(c); var at = c.Position with { Y = 2 * core - c.Position.Y }; var own = own6.To(at); return tissue.Uneven(own with { Position = at, Normal = c.Normal with { Y = -c.Normal.Y } }); }
        var slot = new int[nx * nz]; Array.Fill(slot, -1);
        for (int k = 0; k + 1 < nz; k++) for (int i = 0; i + 1 < nx; i++)
        {
            int a = k * nx + i, b = a + 1, c = a + nx + 1, d = a + nx; bool even = ((i ^ k) & 1) == 0; if (side && MeatFlank.Both && (has[a] ? 1 : 0) + (has[b] ? 1 : 0) + (has[c] ? 1 : 0) + (has[d] ? 1 : 0) == 3) even = has[a] && has[c]; if (even) { Face(a, d, c); Face(a, c, b); } else { Face(a, d, b); Face(b, d, c); }
        }
#if WEB
        if (side) RecordDiamonds(slot, nx, nz);
#endif
        void Face(int a, int b, int c) { if (half < 0) (b, c) = (c, b); if (has[a] && has[b] && has[c]) faces.Add((Slot(a), Slot(b), Slot(c))); }
        int Slot(int n) => slot[n] >= 0 ? slot[n] : slot[n] = Add(points[n]);
    }

#if WEB
    private int orderedCount;
    private int LinkCount => orderedCount;
    private int[] freeSides = [];
    private byte[] foldGroups = [];
    private ulong[] pointGroups = [];
#else
    private int LinkCount => woven.Length;
#endif
    /// <summary>
    /// Puts the links in order: the sides between a stuck point and a free one, the other sides in fours, then the folds.
    /// The sheet is parted into eight strips, and each four takes one side of every other four strips, as they follow each other along the sheet: so a pull runs through a whole strip in one turn.
    /// (Sides picked only so that none share a point are quicker still, but then a taut rim gives way like rubber.)
    /// </summary>
    private Link[] Apiece(IEnumerable<Link> some)
    {
#if WEB
        // During a pull the set of interpolated points changes on almost
        // every step. Preserve the exact order of both sweeps but retain
        // their storage across changes in cardinality.
        int count;
        if (some is List<Link> packed)
        {
            count = packed.Count;
            if (woven.Length < count) woven = new Link[Math.Max(count, woven.Length * 2)];
            CollectionsMarshal.AsSpan(packed).CopyTo(woven);
        }
        else
        {
            // The only other input is a filtered subset of links.
            count = 0;
            foreach (var link in some)
            {
                if (count == woven.Length) Array.Resize(ref woven, Math.Max(256, count * 2));
                woven[count++] = link;
            }
        }
        orderedCount = count;
        var ordered = busy.Length >= count ? busy : new Link[woven.Length];
        single = four = 0;
        if (count == 0) return ordered;
        if (freeSides.Length < count)
        {
            int capacity = Math.Max(count, freeSides.Length * 2);
            freeSides = new int[capacity];
            foldGroups = new byte[capacity];
        }
        if (pointGroups.Length < x.Count) pointGroups = new ulong[Math.Max(x.Count, pointGroups.Length * 2)];
        else Array.Clear(pointGroups, 0, x.Count);

        // The first free bit is the same greedy fold group as Sorted below.
        // Count first, then scatter in input order to keep ties stable.
        Span<int> cursor = stackalloc int[63];
        cursor.Clear();
        int free = 0, groups = 0;
        for (int i = 0; i < count; i++)
        {
            ref readonly var l = ref woven[i];
            if (l.Firm < 1)
            {
                int g = BitOperations.TrailingZeroCount(~(pointGroups[l.A] | pointGroups[l.B]));
                if (g >= cursor.Length) throw new InvalidOperationException("Too many sides meet in one point of the hide.");
                pointGroups[l.A] |= 1ul << g;
                pointGroups[l.B] |= 1ul << g;
                groups = Math.Max(groups, g + 1);
                cursor[g]++;
                foldGroups[i] = (byte)g;
                continue;
            }
            foldGroups[i] = byte.MaxValue;
            if (stuck[l.A] != stuck[l.B]) ordered[single++] = l;
            else freeSides[free++] = i;
        }
        int end = single + free;
        for (int g = 0, start = end; g < groups; g++)
        {
            int size = cursor[g];
            cursor[g] = start;
            start += size;
        }
        if (groups != 0)
            for (int i = 0; i < count; i++)
                if (foldGroups[i] != byte.MaxValue) ordered[cursor[foldGroups[i]]++] = woven[i];

        // Fold masks never use bit 63. Use it to mark the eight endpoints
        // of each proposed four, without clearing a set for every group.
        // The fold buckets are complete, so their bytes can hold the flags.
        int strip = free / 8;
        for (int group = 0; group < strip * 2; group++)
        {
            int first = group / 2 + (group & 1) * 4 * strip;
            ulong mark = (1ul << 63) | (uint)group;
            bool apart = true;
            for (int n = first; n < first + 4 * strip; n += strip)
            {
                ref readonly var l = ref woven[freeSides[n]];
                if (l.A == l.B || pointGroups[l.A] == mark || pointGroups[l.B] == mark) { apart = false; break; }
                pointGroups[l.A] = pointGroups[l.B] = mark;
            }
            foldGroups[group] = (byte)(apart ? 1 : 0);
            if (apart) four += 4;
        }
        int parallel = end - four;
        for (int group = 0; group < strip * 2; group++)
        {
            int first = group / 2 + (group & 1) * 4 * strip;
            ref int dest = ref (foldGroups[group] != 0 ? ref parallel : ref single);
            for (int n = first; n < first + 4 * strip; n += strip) ordered[dest++] = woven[freeSides[n]];
        }
        for (int n = strip * 8; n < free; n++) ordered[single++] = woven[freeSides[n]];
        return ordered;
#else
        woven = [.. some]; var part = woven.ToLookup(l => l.Firm < 1 ? 2 : stuck[l.A] != stuck[l.B] ? 0 : 1); var folds = Sorted(part[2]).SelectMany(g => g).ToArray(); var free = part[1].ToArray();
        var fours = new List<Link>(free.Length); var odd = new List<Link>(); int strip = free.Length / 8; var taken = new HashSet<int>();
        for (int k = 0; k < strip; k++) for (int side = 0; side < 8; side += 4)
        {
            taken.Clear(); bool apart = true; for (int n = side; n < side + 4; n++) { var l = free[n * strip + k]; apart &= taken.Add(l.A) & taken.Add(l.B); }
            for (int n = side; n < side + 4; n++) (apart ? fours : odd).Add(free[n * strip + k]);
        }
        odd.AddRange(free.Skip(strip * 8)); Link[] first = [.. part[0], .. odd]; single = first.Length; four = fours.Count;
        // Their rest lengths do not change between iterations or substeps.
        if (packedRest.Length < four / 4) packedRest = new (Vector128<float>, Vector128<float>)[four / 4];
        for (int j = 0; j < four; j += 4)
        {
            var length = Vector128.Create(fours[j].Length, fours[j + 1].Length, fours[j + 2].Length, fours[j + 3].Length);
            packedRest[j / 4] = (length, Vector128.Create(TooFar) * length * length);
        }
        return [.. first, .. fours, .. folds];
        List<List<Link>> Sorted(IEnumerable<Link> links)
        {
            var used = new ulong[x.Count]; var groups = new List<List<Link>>();
            foreach (var l in links) { int g = Math.Min(63, System.Numerics.BitOperations.TrailingZeroCount(~(used[l.A] | used[l.B]))); while (groups.Count <= g) groups.Add([]); groups[g].Add(l); used[l.A] |= 1ul << g; used[l.B] |= 1ul << g; }
            if (groups.Count > 63) throw new InvalidOperationException("Too many sides meet in one point of the hide."); return groups;
        }
#endif
    }
    private Vector3[] pulls = []; private Link[] woven = []; private int single, four; private Vector4[] spots = [];
#if WEB
    [DllImport("__Internal", EntryPoint = "skin_tighten")]
    private static extern unsafe float SkinTighten(Vector4* points, Link* original, Link* grouped,
        int count, int single, int four, int broad, float limit, bool* stuck, Vector3* pulls, float* load);
#else
    private (Vector128<float> Length, Vector128<float> Limit)[] packedRest = [];
#endif

    /// <summary>Draws the ends of every busy link towards their distance. Notes how hard each stuck point is pulled and returns the greatest stretch met at the start.</summary>
    private float Tighten(float[] give, float[] load, int active)
    {
        int count = x.Count; if (spots.Length != count) spots = new Vector4[count]; var at = spots; var list = busy; float tight = 0;
        var positions = CollectionsMarshal.AsSpan(x);
        for (int i = 0; i < active; i++) { int n = active == count ? i : region[i]; at[n] = new(positions[n], give[n]); }
#if WEB
        // Keep the ordered sweeps together, including the first pull and any extra extension checks.
        if (fur)
        {
            if (LinkCount != 0)
            {
                unsafe
                {
                    fixed (Vector4* points = at)
                    fixed (Link* original = woven, grouped = list)
                    fixed (bool* pins = CollectionsMarshal.AsSpan(stuck))
                    fixed (Vector3* force = pulls)
                    fixed (float* tension = load)
                        tight = SkinTighten(points, original, grouped, LinkCount, single, four,
                            Broad ? 1 : 0, TooFar, pins, force, SkinFirst ? null : tension);
                }
            }
        }
        else
#endif
        {
            // The first turn goes along the sheet one by one: it tells how tight the sheet is, which the fingers go by.
            foreach (ref readonly var link in woven.AsSpan(0, LinkCount)) One(link, 0);
            for (int turn = 1; turn < (Broad ? 4 : 6); turn++)
            {
                if (!fur) { for (int k = 0; k < LinkCount; k++) { ref readonly var link = ref woven[turn % 2 == 0 ? k : LinkCount - 1 - k]; if (link.Firm == 1 || turn == 1) One(link, turn); } continue; } // a film is small, and tears where the order says
#if !WEB
                if (turn % 2 == 0) { for (int k = 0; k < single; k++) One(list[k], turn); Fours(at, list, single, four, false); }
                else { if (turn == 1) for (int k = list.Length - 1; k >= single + four; k--) One(list[k], turn); Fours(at, list, single, four, true); for (int k = single - 1; k >= 0; k--) One(list[k], turn); }
#endif
            }
#if !WEB
            // Sides of the hide that are still far too long get more turns. All are looked at each time: one that is drawn in may make its neighbour too long.
            for (int turn = 0, any = 1; fur && any > 0 && turn < (Broad ? 6 : 18); turn++)
            {
                any = 0; if (turn % 2 == 0) { for (int k = 0; k < single; k++) Far(list[k], ref any); if (Fours(at, list, single, four, false, true)) any++; } else { if (Fours(at, list, single, four, true, true)) any++; for (int k = single - 1; k >= 0; k--) Far(list[k], ref any); }
            }
#endif
        }
        for (int i = 0; i < active; i++) { int n = active == count ? i : region[i]; positions[n] = at[n].AsVector3(); }
        return tight;

#if !WEB
        void Far(in Link link, ref int any)
        {
            ref var a = ref at[link.A]; ref var b = ref at[link.B]; var way = (b - a).AsVector3(); float square = way.LengthSquared(); if (square < TooFar * link.Length * link.Length) return; any++;
            float l = MathF.Sqrt(square), wa = a.W, wb = b.W; if (wa + wb == 0) return; way *= (l - link.Length) / l * 1.2f / (wa + wb); a += new Vector4(way * wa, 0); b -= new Vector4(way * wb, 0);
        }
#endif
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
#if !WEB
    /// <summary>The same for sides between points that are both free, four at a time; no two of the four share a point. With far, only those that are far too long; returns whether there were any.</summary>
    private bool Fours(Vector4[] at, Link[] list, int from, int count, bool back, bool far = false)
    {
        ref var p = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(at); Vector128<float> tiny = Vector128.Create(1e-9f), pull = Vector128.Create(1.2f), push = Vector128.Create(.5f); bool any = false;
        for (int n = 0; n < count; n += 4)
        {
            int k = from + (back ? count - 4 - n : n); ref readonly var l0 = ref list[k]; ref readonly var l1 = ref list[k + 1]; ref readonly var l2 = ref list[k + 2]; ref readonly var l3 = ref list[k + 3];
            ref var a0 = ref Unsafe.Add(ref p, l0.A); ref var a1 = ref Unsafe.Add(ref p, l1.A); ref var a2 = ref Unsafe.Add(ref p, l2.A); ref var a3 = ref Unsafe.Add(ref p, l3.A); ref var b0 = ref Unsafe.Add(ref p, l0.B); ref var b1 = ref Unsafe.Add(ref p, l1.B); ref var b2 = ref Unsafe.Add(ref p, l2.B); ref var b3 = ref Unsafe.Add(ref p, l3.B);
            var (dx, dy, dz, _) = Turned4((b0 - a0).AsVector128(), (b1 - a1).AsVector128(), (b2 - a2).AsVector128(), (b3 - a3).AsVector128());
            ref readonly var group = ref packedRest[(k - from) / 4];
            var square = dx * dx + dy * dy + dz * dz; var chosen = Vector128<float>.AllBitsSet;
            if (far) { chosen = Vector128.GreaterThan(square, group.Limit); if (chosen == Vector128<float>.Zero) continue; any = true; }
            var length = group.Length;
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

#endif
    private readonly List<(int A, int B, int First, int Second)> pairs = []; private int pairsOf = -1; // the sides between two triangles
    /// <summary>Cuts the sheet where the moving blade edge went through it. The cut runs along the sides of triangles, whose corners first move onto it.</summary>
    public int Cut(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1)
    {
        if (Stripped) return 0;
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
                int copy = Add(rest[n]); if (flap.Count > 0) { int was1 = flap.FindIndex(f => f.Point == n); if (was1 >= 0) { flap.Add((copy, flap[was1].Row)); if (dry.Contains(n)) dry.Add(copy); } } if (dry.Contains(n)) dry.Add(copy); x[copy] = x[n]; v[copy] = v[n]; place[copy] = place[n]; up[copy] = up[n]; rest[copy] = rest[n] with { Anchor = own }; hooks[copy] = soft.Attach(rest[copy]); stuck[copy] = stuck[n]; worn[copy] = worn[n]; slit.Add(n); slit.Add(copy);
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

    // Only the drawn hunt uses a broad pull and puts peeled leather away.
    internal bool SkinFirst { get; set; }
    private const float Rags5 = .30f;
    internal bool Stripped => SkinFirst && faces.Count == 0;
    private int fullHide, unrolled;
    private float travel;
    private Vector3 gripStart;
    private readonly List<(int Point, float Distance)> order = [];

    /// <summary>A piece that was cut out all round still hangs on to the hide beside it at the side away from the hand, so that all of it comes in one and not in patches. Returns the sheets that hang together.</summary>
    private HashSet<int> Hang(int point)
    {
        var all = new HashSet<int> { sheet[point] }; var lips = Enumerable.Range(0, x.Count).Where(n => drawn[n] && rim[n] && !cuff.Contains(n)).ToArray(); var pairs = new List<(int A, int B)>();
        // The banks of a cut lay on one another before, or nearly: later cuts may have moved a corner.
        foreach (int a in lips) { int b = -1; float near = .006f * .006f; foreach (int c in lips) if (sheet[c] != sheet[a] && Vector3.DistanceSquared(rest[a].Position, rest[c].Position) is var d && d < near) (near, b) = (d, c); if (b >= 0) pairs.Add((a, b)); }
        var more = new List<Link>(); bool grew = pairs.Count > 0;
        while (grew)
        {
            grew = false;
            foreach (var lot in pairs.Where(p => all.Contains(sheet[p.A]) != all.Contains(sheet[p.B])).GroupBy(p => all.Contains(sheet[p.A]) ? sheet[p.B] : sheet[p.A]).ToArray())
            {
                if (!all.Add(lot.Key)) continue; var sorted = lot.OrderByDescending(p => Vector3.DistanceSquared(place[p.A], place[point])).ToArray(); grew = true;
                foreach (var (a, b) in sorted.Take(Math.Max(3, sorted.Length * 45 / 100))) more.Add(new(a, b, .0008f, 1));
            }
        }
        if (more.Count > 0) {
#if WEB
            xrOriginalLinks=links;
#endif
            links = [.. links, .. more]; changed = true;
#if WEB
            xrHeldLinks=links;
#endif
        } return all;
    }
    // Walk the sheet, never jumping across a slit or through the leg.
    private int StartPull(int point, Vector3 origin)
    {
        Split(point);
        // The very point that was taken can go with the tear: then the edge beside it is held.
        if (!drawn[point] || cuff.Contains(point))
        {
            int beside = -1; float least = float.MaxValue; for (int i = 0; i < x.Count; i++) if (Lip(i) && !cuff.Contains(i) && Vector3.DistanceSquared(x[i], x[point]) is var d && d < least) (beside, least) = (i, d);
            if (beside < 0) { order.Clear(); clean = 0; return point; } point = beside;
        }
        foreach (var (i, _) in held) if (cuff.Contains(i)) stuck[i] = true;
        held.RemoveAll(h => !drawn[h.Point] || cuff.Contains(h.Point)); if (held.Count == 0) { held.Add((point, x[point] - origin)); stuck[point] = false; }
        var front = Front(point); clean = Math.Max(.80f, Quality(front.Count == 0 ? 0 : front.Max(f => f.Gone))); ripping = false; rush = .0040f;
        if (fullHide == 0) fullHide = Drawn;
        gripStart = origin; travel = 0; unrolled = 0; order.Clear();
        var adj = new List<(int To, float Cost)>[x.Count];
        var whole = Hang(point);
        foreach (var l in links) if (l.Firm == 1 && whole.Contains(sheet[l.A]))
        {
            // Let the middle of a tongue follow its tip before running round both banks.
            float cost = Math.Max(.00025f, l.Length) * (Lip(l.A) && Lip(l.B) ? .84f : 1);
            (adj[l.A] ??= []).Add((l.B, cost)); (adj[l.B] ??= []).Add((l.A, cost));
        }
        var queue = new PriorityQueue<int, float>();
        var distance = new float[x.Count]; Array.Fill(distance, float.MaxValue);
        distance[point] = 0; queue.Enqueue(point, 0);
        // From a cut in the right place the whole edge comes away together, its middle a little ahead.
        if (clean > 0) foreach (var (i, gone) in front) if (gone * (1 - .88f * clean) is var late && late < distance[i]) { distance[i] = late; queue.Enqueue(i, late); }
        while (queue.TryDequeue(out int i, out float d))
        {
            if (d > distance[i]) continue;
            order.Add((i, d));
            foreach (var (j, cost) in adj[i] ?? [])
            {
                if (d + cost >= distance[j]) continue;
                distance[j] = d + cost; queue.Enqueue(j, distance[j]);
            }
        }
        return point;
    }

    private readonly int half = 1;
    /// <summary>It lies on the meat everywhere, none of it is drawn off.</summary>
    // What of the hide is open: the ends of its cuts and all that no longer holds, in the places of the uncut meat.
    private readonly List<Vector3> opened6 = []; private (int Faces, int Cut, int Free, int Sawn) openAt = (-1, 0, 0, 0); private readonly HashSet<(int, int, int)> tight6 = [];
    internal List<Vector3> Opened6()
    {
        var now = (faces.Count, cut.Count, Free, sawn7.Count); if (now == openAt) return opened6; openAt = now; opened6.Clear(); tight6.Clear(); opened6.AddRange(sawn7);
        for (int n = 0; n < x.Count; n++) if (!stuck[n]) opened6.Add(rest[n].Position); foreach (var (a, b) in cut) { opened6.Add(rest[a].Position); opened6.Add(rest[b].Position); }
        foreach (var (a, b, c) in faces) if (stuck[a] && stuck[b] && stuck[c]) { tight6.Add(Lot6(rest[a].Position)); tight6.Add(Lot6(rest[b].Position)); tight6.Add(Lot6(rest[c].Position)); }
        return opened6;
    }
    private static (int, int, int) Lot6(Vector3 p) => ((int)MathF.Floor(p.X * 80), (int)MathF.Floor(p.Y * 80), (int)MathF.Floor(p.Z * 80));
    // A read-only view for the duration of one Frame, before the next Step.
    // Opened6 counts free points across the entire sheet, so refresh it once per sheet.
    internal readonly struct Cover6
    {
        private readonly MeatSkin? hide;
        internal Cover6(MeatSkin? own) { hide = own; own?.Opened6(); }
        internal int Tight => hide?.tight6.Count ?? 0;
        internal bool Opening(Vector3 low, Vector3 high)
        {
            if (hide is null) return false;
            foreach (var p in hide.opened6)
                if (p.X > low.X && p.X < high.X && p.Y > low.Y && p.Y < high.Y && p.Z > low.Z && p.Z < high.Z) return true;
            return false;
        }
        /// <summary>Whether attached hide lies within about 2 cm of a place on the uncut meat.</summary>
        internal bool Under(Vector3 p)
        {
            if (hide is null) return false;
            var (i, j, k) = Lot6(p);
            for (int a = -1; a < 2; a++) for (int b = -1; b < 2; b++) for (int c = -1; c < 2; c++)
                if (hide.tight6.Contains((i + a, j + b, k + c))) return true;
            return false;
        }
    }
    internal bool Under6(Vector3 p) => new Cover6(this).Under(p);
    internal bool Whole6 => cut.Count == 0 && sawn7.Count == 0 && !stuck.Contains(false) && faces.Count > 0;

    // ---- the right places ----
    // As a deer is skinned in earnest: once down the belly and once round the leg, and the hide is drawn off in one.
    private readonly HashSet<int> belly = [], ring = []; private const int BellyBins = 18, RingBins = 14; private const float BellyFrom = .40f; private float clean;
    /// <summary>How well the hide was opened, 0 to 1, along the belly and round the leg.</summary>
    internal (float Belly, float Ring) Opened => (Ease(belly.Count / (float)BellyBins), Ease(ring.Count / (float)RingBins));
    private static float Ease(float part) => Math.Clamp((part - .35f) / .35f, 0, 1);
    private float Quality(float edge) { var (b, r) = Opened; return edge < .05f ? 0 : Math.Max(b, r) * .5f + Math.Min(b, r) * .5f; }
    // The narrow side of a good cut, towards the belly or the hoof: not the one that is meant, and it falls with the other.
    private readonly HashSet<int> beyondBelly = [], beyondRing = [];
    private bool Aside(int n) => beyondBelly.Contains(n) && Opened.Belly > .6f || beyondRing.Contains(n) && Opened.Ring > .6f;
    private readonly HashSet<int> cuff = [];
    /// <summary>The first strong pull tears a good cut open to both ends of the hide. What lies beyond it stays where it is until the rest is off.</summary>
    private void Split(int point)
    {
        var (b, r) = Opened; bool any = false;
        var belt = b > .6f ? beyondBelly.Select(n => (At: rest[n].Position.X, Line: MeatFlank.Around(rest[n].Position))).ToArray() : [];
        var top = r > .6f ? beyondRing.Select(n => (At: MeatFlank.Around(rest[n].Position), Line: rest[n].Position.X)).ToArray() : [];
        var over = new bool[x.Count];
        for (int n = 0; n < x.Count; n++) if (drawn[n])
        {
            var p = rest[n].Position; float turn = MeatFlank.Around(p);
            over[n] = top.Length > 0 && p.X > top.MinBy(q => MathF.Abs(q.At - turn)).Line - .0005f || belt.Length > 0 && turn > belt.MinBy(q => MathF.Abs(q.At - p.X)).Line - .004f;
        }
        if (over[point]) return; // that side was meant after all
        for (int n = 0; n < over.Length; n++) if (over[n] && cuff.Add(n)) any = true;
        if (any && faces.RemoveAll(f => cuff.Contains(f.A) != cuff.Contains(f.B) || cuff.Contains(f.B) != cuff.Contains(f.C)) > 0) Knit();
    }
    private void Judge(int[] fresh)
    {
        if (!SkinFirst) return; var slit = fresh.ToHashSet();
        var inner = new Dictionary<int, (Vector3 Sum, int Many)>(); foreach (var l in links) if (l.Firm == 1) { Note(l.A, l.B); Note(l.B, l.A); }
        void Note(int a, int b) { if (slit.Contains(a) && !rim[b]) { var (sum, many) = inner.GetValueOrDefault(a); inner[a] = (sum + rest[b].Position, many + 1); } }
        foreach (var (n, (sum, many)) in inner)
        {
            var p = rest[n].Position; var q = sum / many; float turn = MeatFlank.Around(p);
            if (turn > BellyFrom && p.X < .10f && MeatFlank.Around(q) > turn + .01f) beyondBelly.Add(n);
            if (p.X > .13f && q.X > p.X + .001f) beyondRing.Add(n);
        }
        // A line is followed from corner to corner, so that no bin between two of them is missed.
        foreach (var l in links) if (l.Firm == 1 && slit.Contains(l.A) && slit.Contains(l.B)) for (int k = 0; k <= 4; k++)
        {
            var p = Vector3.Lerp(rest[l.A].Position, rest[l.B].Position, k / 4f); var (x, turn) = (p.X, MeatFlank.Around(p));
            float low = (float)-MeatFlank.Long / 2 + .02f;
            if (turn > BellyFrom && x < .10f && (int)((x - low) / (.10f - low) * BellyBins) is >= 0 and < BellyBins and var b) belly.Add(b);
            if (x > .13f && (int)((turn + 1.05f) / 2.1f * RingBins) is >= 0 and < RingBins and var r) ring.Add(r);
        }
    }
    /// <summary>The open edge on the same side of the cut as one of its points, with the way along it.</summary>
    private List<(int Point, float Gone)> Front(int point)
    {
        var all = new List<(int, float)>(); if (point >= bank.Length) return all; var next = new Dictionary<int, List<int>>();
        foreach (var (a, b) in border) { if (!next.TryGetValue(a, out var l)) next[a] = l = []; l.Add(b); if (!next.TryGetValue(b, out l)) next[b] = l = []; l.Add(a); }
        var done = new HashSet<int> { point }; var way = new Queue<(int, float)>(); way.Enqueue((point, 0));
        while (way.TryDequeue(out var on))
        {
            all.Add(on); if (!next.TryGetValue(on.Item1, out var sides)) continue;
            foreach (int to in sides) if (Lip(to) && !done.Contains(to) && Vector3.Dot(bank[on.Item1], bank[to]) > -.35f) { done.Add(to); way.Enqueue((to, on.Item2 + Vector3.Distance(place[on.Item1], place[to]))); }
        }
        return all;
    }

    private const float RunFrom = .034f; private bool ripping; private float rush;
    /// <summary>The hide has begun to come off by itself, and whether all of the sheet has.</summary>
    internal bool Ripping => ripping && held.Count > 0; internal bool Ripped => unrolled >= order.Count;
    /// <summary>As if it had not been touched: the hand was taken away before anything was meant.</summary>
    internal void Undo() { Release(); for (int i = 0; i < x.Count; i++) { stuck[i] = true; worn[i] = 0; v[i] = default; x[i] = place[i]; } ripping = false; order.Clear(); unrolled = 0; travel = 0; Helped = false; soft.Tugs.Clear(); changed = true; }
    internal bool Run() { if (held.Count == 0) return false; ripping = true; return true; }
    private void DrawBack()
    {
        // A longer stroke frees a wider flap. The cloth solver still carries its weight.
        float reach = Math.Max(0, Vector3.Distance(hand, gripStart) - .014f);
#if WEB
        if (XrHeld) XrDrawBack(reach);
        else
#endif
        {
        travel = Math.Max(travel, Math.Min(travel + .0024f + .0036f * clean, reach * (1.35f + 1.65f * clean)));
        // Once it has begun to run it does not stop: the rest follows in one go, faster and faster.
        if (reach > RunFrom) ripping = true;
        if (ripping) { travel += rush; rush = Math.Min(MeatFlank.Head ? .0190f : .0130f, rush + (MeatFlank.Head ? .00045f : .00030f)); }
        }
        int limit = order.Count;
        while (unrolled < limit && order[unrolled].Distance <= travel)
        {
            int i = order[unrolled++].Point;
            if (!stuck[i]) continue;
            stuck[i] = false; v[i] = default; changed = true;
        }
    }

    // Keep the folded sheet at the last pose of the hand. No contacts after release.
    private ForwardMesh? falling;
    private Vector3 centreOfFold;
    private int droppedAt;
    private void Drop(int tick, (int A, int B, int C)[] before)
    {
        var ids = new int[x.Count]; int count = 0, triangles = 0;
        foreach (var (a, b, c) in before)
        {
            if (drawn[a] || drawn[b] || drawn[c]) continue;
            if (ids[a] == 0) ids[a] = ++count;
            if (ids[b] == 0) ids[b] = ++count;
            if (ids[c] == 0) ids[c] = ++count;
            triangles++;
        }
        if (triangles == 0) return;
        var normals = new Vector3[count]; var indices = new uint[triangles * 6]; int at = 0;
        foreach (var (a, b, c) in before)
        {
            int i = ids[a] - 1, j = ids[b] - 1, k = ids[c] - 1;
            if (i < 0 || j < 0 || k < 0) continue;
            var n = Vector3.Cross(x[b] - x[a], x[c] - x[a]);
            normals[i] += n; normals[j] += n; normals[k] += n;
            indices[at++] = (uint)i; indices[at++] = (uint)j; indices[at++] = (uint)k;
            indices[at++] = (uint)(i + count); indices[at++] = (uint)(k + count); indices[at++] = (uint)(j + count);
        }
        var vertices = new ForwardVertex[2 * count]; var tint = new Vector4[vertices.Length]; var sum = Vector3.Zero;
        for (int i = 0; i < ids.Length; i++) if (ids[i] > 0)
        {
            int k = ids[i] - 1; var n = normals[k].LengthSquared() > 1e-16f ? Vector3.Normalize(normals[k]) : up[i];
            var p = rest[i].Position; sum += x[i];
            var shade = Pigment(p, Combed);
            vertices[k] = new(x[i] + n * (Thin + Leather0 * .8f), n, new(shade.Tone + Deer, 2));
            vertices[k + count] = new(x[i] - n * (Thin + Fat * .8f), -n, new(1, 3));
            tint[k] = tint[k + count] = FurPlace(p, tissue.Volume.ColourScale, shade.Pale);
        }
        centreOfFold = sum / count; droppedAt = tick;
        falling = new ForwardMesh(Named("falling-hide", "falling-far"), vertices, indices, MeatScene.Hash, "MeatSkin") { VertexColors = tint };
    }
    internal (ForwardMesh Mesh, Matrix4x4 World)? Falling(int tick)
    {
        if (falling is null) return null;
        float t = (tick - droppedAt) / 60f;
        if (t >= .46f) { falling = null; return null; }
        var shift = off ? new Vector3(-.3f * t - 3.4f * t * t, .55f * t, .25f * t) /* drawn off along the rock and never through it */ : new Vector3(.035f * t, -.32f * t - 4.905f * t * t, .27f * t);
        return (falling, Matrix4x4.CreateTranslation(-centreOfFold) * Matrix4x4.CreateRotationX(3.2f * t) *
            Matrix4x4.CreateTranslation(centreOfFold + shift));
    }

    // Retire loose triangles and components without a substantial interior.
    internal void FinishPull(int tick)
    {
        var before = faces.ToArray(); if (clean > 0 && unrolled > 40) foreach (int n in cuff) stuck[n] = false;
        Release(); Helped = false; Blade = null; soft.Tugs.Clear();
        faces.RemoveAll(t => !stuck[t.A] || !stuck[t.B] || !stuck[t.C]);
        Knit();
        var size = new int[x.Count]; var centre = new int[x.Count];
        var outer = new bool[x.Count]; var pulled = new bool[x.Count];
        var edge = (bool[])rim.Clone();
        foreach (var l in links) if (l.Firm == 1)
        {
            if (rim[l.A]) edge[l.B] = true;
            if (rim[l.B]) edge[l.A] = true;
        }
        for (int i = 0; i < x.Count; i++) if (drawn[i])
        {
            size[sheet[i]]++;
            if (!edge[i]) centre[sheet[i]]++;
        }
        // Only retire islands split off this sheet by this pull. Keep independent cuts.
        foreach (int i in hem) if (drawn[i]) outer[sheet[i]] = true;
        int largest = -1;
        foreach (var (i, _) in order) if (drawn[i])
        {
            int part = sheet[i]; pulled[part] = true;
            if (largest < 0 || size[part] > size[largest]) largest = part;
        }
        bool Scrap(int part) => size[part] < Math.Max(28, fullHide * (1 + 5 * clean) / 32) || centre[part] < 6 ||
            pulled[part] && !outer[part] && part != largest;
        if (faces.RemoveAll(t => Scrap(sheet[t.A])) > 0) Knit();
        // Nobody has to pick off the last rags: once most of it is away, they fall with what was drawn, and the meat is next.
        if (unrolled > 0 && Drawn <= fullHide * Rags5) { faces.Clear(); Knit(); }
        Drop(tick, before);
        for (int i = 0; i < x.Count; i++) { stuck[i] = true; worn[i] = 0; v[i] = default; x[i] = place[i]; }
        // The new free edge remains available even on the last strip.
        if (Stripped) { lastPelt = null; combs = []; coats = []; busy = [];
#if WEB
            orderedCount = single = four = 0;
#endif
            order.Clear(); order.TrimExcess(); return; }
        CurlEdges();
    }
    internal int SheetAt(int point) => sheet[point];

    private Vector3[] bank = [];
    private void CurlEdges()
    {
        // Average along each bank, never across the opening or onto the original hem.
        bank = new Vector3[x.Count];
        var beside = new bool[x.Count];
        foreach (var l in links) if (l.Firm == 1)
        {
            if (Lip(l.A) && !rim[l.B]) { bank[l.A] += place[l.B] - place[l.A]; beside[l.B] = true; }
            if (Lip(l.B) && !rim[l.A]) { bank[l.B] += place[l.A] - place[l.B]; beside[l.A] = true; }
        }
        for (int i = 0; i < x.Count; i++) if (drawn[i])
        {
            var d = bank[i];
            if (d.LengthSquared() > 1e-10f) bank[i] = Vector3.Normalize(d);
            x[i] = place[i] + (Lip(i) ? up[i] * .004f + bank[i] * .0025f : beside[i] ? up[i] * .0015f : default);
        }
        var sum = new Vector3[x.Count]; var degree = new int[x.Count];
        foreach (var (a, b) in border) { degree[a]++; degree[b]++; }
        for (int pass = 0; pass < 5; pass++)
        {
            Array.Clear(sum);
            foreach (var (a, b) in border) { sum[a] += x[b]; sum[b] += x[a]; }
            for (int i = 0; i < x.Count; i++) if (degree[i] == 2 && Lip(i))
            {
                var move = sum[i] * .5f - x[i];
                x[i] += (move - up[i] * Vector3.Dot(move, up[i])) * .55f;
            }
        }
    }

    /// <summary>The open edge nearest to something, of those that face the eye.</summary>
    internal (Vector3 At, int Sheet, int Point, float Far)? Nearest(Func<Vector3, float> far, Vector3 eye)
    {
        int best = -1; float least = float.MaxValue;
        for (int i = 0; i < x.Count; i++) if (Lip(i) && !Aside(i) && Vector3.Dot(eye - x[i], up[i]) > 0)
            if (far(x[i]) is var f && f < least) (best, least) = (i, f);
        return best < 0 ? null : (x[best], sheet[best], best, least);
    }
    /// <summary>The edge itself on both sides of one of its points, as far as given.</summary>
    internal Vector3[] Along(int point, float reach)
    {
        var next = new Dictionary<int, List<int>>();
        foreach (var (a, b) in border) { Put(a, b); Put(b, a); }
        void Put(int a, int b) { if (!next.TryGetValue(a, out var l)) next[a] = l = []; l.Add(b); }
        if (!next.TryGetValue(point, out var sides)) return [];
        var way = new List<Vector3> { x[point] }; var seen = new HashSet<int> { point };
        for (int k = 0; k < Math.Min(2, sides.Count); k++)
        {
            int at = point, to = sides[k]; float gone = 0;
            while (Lip(to) && seen.Add(to) && (gone += Vector3.Distance(place[at], place[to])) <= reach)
            {
                if (k == 0) way.Add(x[to]); else way.Insert(0, x[to]);
                at = to; to = next[at].Find(n => !seen.Contains(n)); if (seen.Contains(to)) break;
            }
        }
        return [.. way];
    }
    /// <summary>Turns a corner of the edge up and back, large enough to be seen and taken.</summary>
    internal Vector3 Raise(int point)
    {
        var back = Over(point); back -= up[point] * Vector3.Dot(up[point], back);
        if (back.LengthSquared() < 1e-8f) return x[point];
        back = Vector3.Normalize(back); var root = place[point]; const float wide = .026f, deep = .016f;
        for (int i = 0; i < x.Count; i++) if (drawn[i] && sheet[i] == sheet[point])
        {
            var d = place[i] - root; float inward = Vector3.Dot(d, back), side = (d - back * inward).Length();
            if (inward < -.004f || inward > deep || side > wide) continue;
            float s = MathF.Cos(side / wide * MathF.PI / 2), t = 1 - Math.Max(0, inward) / deep;
            x[i] += (up[point] * .012f * MathF.Sin(t * MathF.PI * .62f) + back * .015f * t * t) * s;
        }
        changed = true; return x[point];
    }

    // On a new slit, prefer the bank leading into the flap enclosed by the stroke.
    internal (Vector3 At, Vector3 Over, int Point)? Handle(Vector3 eye, Vector3 near, bool fresh)
    {
        var size = new int[x.Count];
        for (int n = 0; n < x.Count; n++) if (drawn[n]) size[sheet[n]]++;
        var all = new PriorityQueue<int, float>();
        for (int i = 0; i < x.Count; i++) if (Lip(i) && !Aside(i))
        {
            var ray = Vector3.Normalize(eye - x[i]);
            float facing = Vector3.Dot(ray, up[i]);
            var d = near - place[i]; d -= up[i] * Vector3.Dot(up[i], d);
            float inside = fresh ? Vector3.Dot(d, bank[i]) / Math.Max(.016f, d.Length()) : 0;
            float value = Math.Min(1, size[sheet[i]] / 400f) + facing * 2 - Vector3.Distance(x[i], near) * 5 + inside * 1.25f; all.Enqueue(i, -value);
        }
        // The end of a slit has hide all round and no side to draw it to.
        int best = all.Count > 0 ? all.Peek() : -1;
        for (int k = 0; k < 60 && all.TryDequeue(out int i, out _); k++) if (Over(i).Length() >= .0045f) { best = i; break; }
        return best < 0 ? null : (x[best], Over(best), best);
    }
    private readonly HashSet<int> slit = [];
    /// <summary>For checks: from where to where the cut goes along the leg, and the hide itself, millimetres.</summary>
    public string SlitSpan => slit.Count == 0 ? "" : $"{slit.Min(n => x[n].X) * 1000:F0}..{slit.Max(n => x[n].X) * 1000:F0} of {x.Min(p => p.X) * 1000:F0}..{x.Max(p => p.X) * 1000:F0}";
    /// <summary>Hide is stretched over the body: along a finished cut its edges draw back a little and show the meat between them.</summary>
    public void Gape()
    {
        if (slit.Count == 0) { if (SkinFirst) CurlEdges(); return; } var mine = new Dictionary<int, List<int>>(); for (int f = 0; f < faces.Count; f++) foreach (int c in new[] { faces[f].A, faces[f].B, faces[f].C }) if (slit.Contains(c)) { if (!mine.TryGetValue(c, out var l)) mine[c] = l = []; l.Add(f); }
        foreach (var (n, list) in mine)
        {
            if (!stuck[n] || !rim[n]) continue; Vector3 mean = default; int many = 0; foreach (int f in list) foreach (int c in new[] { faces[f].A, faces[f].B, faces[f].C }) if (!slit.Contains(c)) { mean += x[c]; many++; } if (many == 0) continue;
            var way = mean / many - x[n]; float far = way.Length(); if (far > .001f) Shift(n, list, x[n] + way * Math.Min(.45f, .0030f / far));
        }
        int[] fresh = [.. slit]; slit.Clear(); Knit(); Judge(fresh);
        if (SkinFirst) CurlEdges();
    }

    /// <summary>What the line of sight meets first of the sheet: how far, whether it still sticks there, and how far the nearest place is that fingers can get hold of.</summary>
    public (float Far, bool Stuck, float Reach, int Sheet)? Under(Vector3 eye, Vector3 way) { long lag = Lag.Now; var on = Beneath(eye, way); Lag.Lap("look: hide", ref lag); return on; }
    private (float Far, bool Stuck, float Reach, int Sheet)? Beneath(Vector3 eye, Vector3 way)
    {
        float best = float.MaxValue; int under = -1; bool firm = false;
        foreach (var (a, b, c) in faces)
        {
            Vector3 e1 = x[b] - x[a], e2 = x[c] - x[a], s = Vector3.Cross(way, e2); float det = Vector3.Dot(e1, s); if (MathF.Abs(det) < 1e-14f) continue; var from = eye - x[a]; float u = Vector3.Dot(from, s) / det; if (u < 0 || u > 1) continue;
            var r = Vector3.Cross(from, e1); float w = Vector3.Dot(way, r) / det, t = Vector3.Dot(e2, r) / det; if (w >= 0 && u + w <= 1 && t > 0 && t < best) { best = t; under = a; firm = stuck[a] && stuck[b] && stuck[c]; }
        }
        if (under < 0) return null; return (best, firm, Edge(eye + way * best, sheet[under]) is { } n ? Vector3.Distance(x[n], eye + way * best) : float.MaxValue, sheet[under]);
    }
    /// <summary>For checks: no hide holds to the meat within a distance of a place of the uncut shape.</summary>
    /// <summary>For checks: where, in the uncut shape, the hide has come off, a square of 2 cm each.</summary>
    internal string Where6() => string.Join(" ", Enumerable.Range(0, x.Count).Where(n => !stuck[n]).GroupBy(n => (X: (int)MathF.Floor(rest[n].Position.X / .02f) * 20, Z: (int)MathF.Floor(rest[n].Position.Z / .02f) * 20)).OrderBy(g => g.Key).Select(g => $"{g.Key.X}/{g.Key.Z}:{g.Count()}"));
    internal bool Bare(Vector3 uncut, float within) { for (int n = 0; n < x.Count; n++) if (stuck[n] && (!SkinFirst || drawn[n]) && Vector3.Distance(rest[n].Position, uncut) < within) return false; return true; }
    private int? Edge(Vector3 at, int own = -1)
    {
        int? found = null; float best = float.MaxValue; for (int n = 0; n < x.Count; n++) if ((!SkinFirst || drawn[n]) && (rim[n] || !stuck[n]) && (own < 0 || sheet[n] == own)) { float d = Vector3.DistanceSquared(x[n], at); if (d < best) (best, found) = (d, n); }
        return found;
    }
    // ---- the small hide of a rib loin, taken with one finger --------------------------------------------------------------
    /// <summary>The loose part of the hide that a press means: under the finger itself, or a little beside it. Reach in metres on the hide.</summary>
    public (Vector3 At, int Sheet, float Far)? Flap(Vector3 eye, Vector3 way, float reach)
    {
        int own = -1; float far = float.MaxValue; if (Under(eye, way) is { } on) { own = on.Sheet; far = on.Far; if (on.Far is var f0 && Rag(eye + way * f0, own) is { } over && Vector3.Distance(x[over], eye + way * f0) < reach) return (eye + way * f0, own, f0); return null; }
        float best = reach; (Vector3, int, float)? found = null; for (int n = 0; n < x.Count; n++) { if (stuck[n] || !drawn[n]) continue; var to = x[n] - eye; float along = Vector3.Dot(to, way), off = (to - way * along).Length(); if (off < best) (best, found) = (off, (x[n], sheet[n], along)); }
        return found;
    }
    private int? Rag(Vector3 at, int own) { int? found = null; float best = float.MaxValue; for (int n = 0; n < x.Count; n++) if (!stuck[n] && drawn[n] && sheet[n] == own) { float d = Vector3.DistanceSquared(x[n], at); if (d < best) (best, found) = (d, n); } return found; }
    /// <summary>Fingers close on it. The rolled hem goes soft.</summary>
    public Vector3? Take(Vector3 at, int own, int point = -1)
    {
        if (SkinFirst && (point < 0 || !Lip(point))) return null;
        dry.RemoveWhere(n => sheet[n] == own); Wake(); changed = true;
        var got = Pinch(at, .06f, own, point);
        if (SkinFirst && got is { } origin) point = StartPull(point, origin);
        // A long good edge is taken with both hands, wide apart, and turns over as a page does.
        if (SkinFirst && clean > 0 && got is { } from) { var has = held.Select(h => h.Point).ToHashSet(); foreach (var (i, gone) in Front(point)) if (gone < .15f * clean * 2 && !has.Contains(i)) held.Add((i, x[i] - from)); }
        return got;
    }
    /// <summary>Under a steady pull the seam gives way little by little, one row in a quarter of a second, wherever the hide was taken. Without a pull nothing happens.</summary>
    private void Creep()
    {
        float behind = 0; foreach (var (n, offset) in held) behind += (hand + offset - x[n]).Length(); if (behind / held.Count < .025f) return;
        int own = sheet[held[0].Point]; var front = new HashSet<int>(); foreach (var l in links) if (l.Firm == 1 && stuck[l.A] != stuck[l.B] && sheet[l.A] == own) front.Add(stuck[l.A] ? l.A : l.B);
        foreach (int n in front) { worn[n] += .065f; if (worn[n] > 1) { stuck[n] = false; v[n] = default; changed = true; } }
    }
    /// <summary>Whatever of the sheet in the hand is still thought to hold lets go: a sheet that is off goes as a whole. Returns how many points that were.</summary>
    public int Whole() { if (held.Count == 0) return 0; int own = sheet[held[0].Point], many = 0; for (int n = 0; n < x.Count; n++) if (stuck[n] && sheet[n] == own) { stuck[n] = false; v[n] = default; many++; } if (many > 0) changed = true; return many; }
    /// <summary>The sheet in the hand is carried off as a whole, however far.</summary>
    public void Haul(Vector3 by) { if (held.Count == 0) return; int own = sheet[held[0].Point]; for (int n = 0; n < x.Count; n++) if (sheet[n] == own && !stuck[n]) x[n] += by; hand += by; }
    /// <summary>The middle of the line where the pinched sheet still holds.</summary>
    public Vector3? Seam() { if (held.Count == 0) return null; int own = sheet[held[0].Point], many = 0; Vector3 sum = default; foreach (var l in links) if (l.Firm == 1 && stuck[l.A] != stuck[l.B] && sheet[l.A] == own) { sum += x[stuck[l.A] ? l.A : l.B]; many++; } return many == 0 ? null : sum / many; }
    /// <summary>A grain below a sheet, where it still sticks, or -1.</summary>
    public int Below(int own, Vector3 near) { int found = -1; float best = 9; for (int n = 0; n < x.Count; n++) if (stuck[n] && drawn[n] && sheet[n] == own && hooks[n].Cell >= 0 && Vector3.DistanceSquared(x[n], near) is var d && d < best) (best, found) = (d, rest[n].Anchor); return found; }
    /// <summary>The loose points of every sheet that still holds on a lump, by which it can be taken.</summary>
    public IEnumerable<(int Sheet, Vector3 At)> Loose5(int piece) { var own = new HashSet<int>(); for (int n = 0; n < x.Count; n++) if (stuck[n] && drawn[n] && hooks[n].Cell >= 0 && soft.PieceAt(rest[n].Anchor) == piece) own.Add(sheet[n]); for (int n = 0; n < x.Count; n++) if (!stuck[n] && drawn[n] && own.Contains(sheet[n])) yield return (sheet[n], x[n]); }
    /// <summary>The loose points of a sheet, for its outline.</summary>
    public IEnumerable<Vector3> Rags(int own) => Enumerable.Range(0, x.Count).Where(n => !stuck[n] && drawn[n] && sheet[n] == own).Select(n => x[n]);
    /// <summary>The lump that a sheet still sticks to, or -1.</summary>
    public int On(int own) { for (int n = 0; n < x.Count; n++) if (stuck[n] && drawn[n] && sheet[n] == own && hooks[n].Cell >= 0) return soft.PieceAt(rest[n].Anchor); return -1; }
    /// <summary>The line where hide and meat part, below a line drawn on the picture: how long the piece of it is that the line runs along. Seen from above.</summary>
    public float Along(Vector2 a, Vector2 b, float near = .013f)
    {
        float length = Vector2.Distance(a, b); if (length < .012f) return 0; var way = (b - a) / length; float from = 9, to = -9; foreach (var l in links) { if (l.Firm != 1 || stuck[l.A] == stuck[l.B] || !drawn[l.A]) continue; int s = stuck[l.A] ? l.A : l.B; if (hooks[s].Cell < 0) continue; var d = new Vector2(place[s].X, place[s].Z) - a; float along = Vector2.Dot(d, way), off = MathF.Abs(d.X * way.Y - d.Y * way.X); if (off > near || along < -.006f || along > length + .006f) continue; from = Math.Min(from, along); to = Math.Max(to, along); }
        return Math.Max(0, to - from);
    }
    /// <summary>The edge goes along that line below the hide: what is beside it there comes loose, about two centimetres deep.</summary>
    public int Undo(Vector2 at, float half, float deep = .020f)
    {
        var ready = new Queue<(int, float)>(); var seen1 = new HashSet<int>(); foreach (var l in links) if (l.Firm == 1 && stuck[l.A] != stuck[l.B] && drawn[l.A]) { int s = stuck[l.A] ? l.A : l.B; if (Vector2.Distance(new(place[s].X, place[s].Z), at) < half && seen1.Add(s)) ready.Enqueue((s, 0)); }
        if (ready.Count == 0) return 0;
        EnsureNeighbours();
        dry.RemoveWhere(n => ready.Any(r => sheet[r.Item1] == sheet[n])); Wake(); int count = 0; while (ready.TryDequeue(out var one)) { var (n, far) = one; if (!stuck[n]) continue; stuck[n] = false; v[n] = up[n] * .25f; count++; foreach (int m in next[n]) if (stuck[m] && seen1.Add(m)) { float more = far + Vector3.Distance(rest[n].Position, rest[m].Position); if (more <= deep) ready.Enqueue((m, more)); } }
        changed = true; return count;
    }
    private int dressed = -1; private float[] singe = []; private (int Grain, int Point)[] ownerOf = [];
    /// <summary>Tells the heat which grains lie under hide that still holds, and takes from it how far the hair is burnt. Call a few times a second.</summary>
    public void Dress(MeatHeat heat, Func<int, bool>? cooks = null)
    {
        // The hide never reaches the fire in this stage.
        if (SkinFirst && cooks is null) return;
        bool Lies1(int n) => stuck[n] && drawn[n] && (cooks is null || cooks(soft.PieceAt(rest[n].Anchor)));
        var volume = tissue.Volume; int size = volume.Inside.Length; if (heat.Worn is null || heat.Worn.Length != size) { heat.Singed = new(size); heat.Worn = new(size); dressed = -1; }
        int sum = cooks is null ? 17 : soft.Version; for (int n = 0; n < x.Count; n++) if (Lies1(n)) sum = sum * 31 + n; if (sum != dressed)
        {
            dressed = sum; var worn = new Paged<float>(size); var owner = new Paged<int>(size); float h = (float)volume.H; int nx = volume.Nx, ny = volume.Ny, nz = volume.Nz, far = (int)MathF.Ceiling(Spacing * .85f / h); for (int n = 0; n < x.Count; n++)
            {
                if (!Lies1(n)) continue; int g = rest[n].Anchor, lump = soft.PieceAt(g), i0 = g % nx, j0 = g / nx % ny, k0 = g / (nx * ny); for (int c = -far; c <= far; c++) for (int b = -far; b <= far; b++) for (int a = -far; a <= far; a++)
                {
                    int i = i0 + a, j = j0 + b, k = k0 + c; if (i < 0 || j < 0 || k < 0 || i >= nx || j >= ny || k >= nz || a * a + b * b + c * c > far * far) continue; int m = volume.Index(i, j, k); if (volume.Inside[m] && (cooks is null || soft.PieceAt(m) == lump)) { worn[m] = cooks is null ? 1 : .25f /* the clock over the grate does not know of the hide */; owner[m] = n + 1; }
                }
            }
            heat.Worn = worn; var own = new List<(int, int)>(); for (int m = 0; m < size; m++) { if (owner.Skip(m) is var last && last >= m) { m = last; continue; } if (owner[m] > 0) own.Add((m, owner[m] - 1)); } ownerOf = [.. own];
        }
        if (singe.Length < x.Count) Array.Resize(ref singe, x.Count); foreach (var (m, point) in ownerOf) if (heat.Singed![m] > singe[point]) singe[point] = heat.Singed[m];
    }
    /// <summary>0 to 1: how far the hair on a lump is burnt.</summary>
    public float Burnt(int piece) { float sum = 0; int many = 0; for (int n = 0; n < Math.Min(singe.Length, x.Count); n++) if (stuck[n] && drawn[n] && soft.PieceAt(rest[n].Anchor) == piece) { sum += singe[n]; many++; } return many == 0 ? 0 : sum / many; }
    private float Singe(int n) => n < singe.Length ? singe[n] : 0; private int[] scorched = [];
    /// <summary>How much of the skin of a lump still wears its hide, seen from one of its grains; 0 without.</summary>
    /// <summary>For the check: loose points of the sheets that still hold on a lump, by which they can be taken again.</summary>
    public int Flaps7(int piece) { var own = Enumerable.Range(0, x.Count).Where(n => stuck[n] && hooks[n].Cell >= 0 && soft.PieceAt(rest[n].Anchor) == piece).Select(n => sheet[n]).ToHashSet(); return Enumerable.Range(0, x.Count).Count(n => !stuck[n] && drawn[n] && own.Contains(sheet[n])); }
    /// <summary>For the check: what is still on a lump, by sheet: stuck points, how many of them can be seen, and where.</summary>
    public string Sheets7(int piece) => string.Join(" / ", Enumerable.Range(0, x.Count).Where(n => stuck[n] && hooks[n].Cell >= 0 && soft.PieceAt(rest[n].Anchor) == piece).GroupBy(n => sheet[n]).Select(g => $"sheet {g.Key}: {g.Count()}, drawn {g.Count(n => drawn[n])}, at {x[g.First()]}"));
    public int Stuck(int piece) { int many = 0; for (int n = 0; n < x.Count; n++) if (stuck[n] && drawn[n] && hooks[n].Cell >= 0 && soft.PieceAt(rest[n].Anchor) == piece) many++; return many; }
    /// <summary>For checks: how much of one sheet still sticks, and where.</summary>
    public (int Count, Vector3 Middle) Rests(int own) { int many = 0; Vector3 sum = default; for (int n = 0; n < x.Count; n++) if (stuck[n] && sheet[n] == own && hooks[n].Cell >= 0) { many++; sum += place[n]; } return (many, sum / Math.Max(1, many)); }
    /// <summary>The pinched sheet does not stick to anything any more.</summary>
    public bool Loose => held.Count > 0 && Rests(sheet[held[0].Point]).Count == 0;
    public bool Near(Vector3 at, float reach) => Edge(at) is { } n && Vector3.Distance(x[n], at) < reach;
    /// <summary>Pinches the nearest edge or loose part within reach of a point. Returns the place it was taken at.</summary>
    public Vector3? Pinch(Vector3 at, float reach, int own = -1, int point = -1 /* both lips of a fresh cut lie at one place: this one */)
    {
        if ((point >= 0 ? point : Edge(at, own)) is not { } under || Vector3.Distance(x[under], at) > reach) return null; held.Clear(); hand = x[under];
        var next = new Dictionary<int, List<int>>(); foreach (var l in links) if (l.Firm == 1) { next.TryAdd(l.A, []); next.TryAdd(l.B, []); next[l.A].Add(l.B); next[l.B].Add(l.A); } if (!next.ContainsKey(under)) return null;
        var taken = new List<int> { under }; var seen = new HashSet<int> { under }; for (int k = 0; k < taken.Count; k++) foreach (int n in next[taken[k]]) if (Vector3.Distance(x[n], hand) < (Ribs ? .050f : grip) /* a whole fist: held at one small place only that place grows tight, and the rest stays on */ && !(Ribs && stuck[n] && Vector3.Distance(x[n], hand) > grip) && seen.Add(n)) taken.Add(n);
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
        Vector3 at = default, face = default; float all = 0; foreach (int n in front) { float d = MathF.Abs(Vector3.Dot(place[n] - mean, row) - saw); float w = 1 / (.004f + d); w *= w; at += place[n] * w; face += up[n] * w; all += w; if (d > half || SkinFirst) continue; worn[n] += .34f; if (worn[n] > 1) { stuck[n] = false; v[n] = default; changed = true; } }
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
    public void Release()
    {
#if WEB
        xrBlade = null;
        if (XrHeld && xrOriginalLinks!=null && links==xrHeldLinks) { links=xrOriginalLinks; changed=true; }
        xrOriginalLinks=xrHeldLinks=null;
#endif
        held.Clear(); sweeps.Clear(); scored = false;
    }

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
    public string Worst() { if (Stripped) return "no hide left"; var l = links.Where(l => l.Firm == 1).MaxBy(l => Vector3.Distance(x[l.A], x[l.B]) / l.Length); return $"{l.Length * 1000:F2} mm side now {Vector3.Distance(x[l.A], x[l.B]) * 1000:F2} mm, stuck {stuck[l.A]}/{stuck[l.B]}, places {Vector3.Distance(place[l.A], place[l.B]) * 1000:F2} mm apart near {rest[l.A].Position * 1000:F0}, held {held.Any(h => h.Point == l.A)}/{held.Any(h => h.Point == l.B)}"; }
    /// <summary>For checks: the stuck rim point nearest to a place.</summary>
    public Vector3 Rim(Vector3 p) => Enumerable.Range(0, x.Count).Where(n => rim[n] && stuck[n]).Select(n => x[n]).MinBy(q => Vector3.DistanceSquared(q, p));
    public Vector3 Middle(bool free) { Vector3 sum = default; int count = 0; for (int n = 0; n < x.Count; n++) if (stuck[n] != free) { sum += x[n]; count++; } return count == 0 ? default : sum / count; }

    /// <summary>Hide UVs: y = 2 outside, 3 inside. Hair x runs from 10 to 11. Negative tones mark singed areas.</summary>
    private (ForwardMesh Mesh, Vector3[] Made)?[] coats = []; private int knitted, coatOf = -1; public int CoatsMade;
    /// <summary>Hair that moved less than this keeps its picture, metres. The scene sets about a quarter of a pixel.</summary>
    public float Unseen = .00004f; public int Coats => coats.Length;
    /// <summary>What the last picture of the hide took, milliseconds.</summary>
    public double PeltTime { get; private set; }
    // Keep each vertex array below 85 kB. One group never spans two intact racks.
    private const int RackGroup = 60; private static int RackHairs => MeatFlank.Head ? 5 : MeatFlank.Both ? 7 : MeatFlank.On && MeatFlank.Hip ? 9 : 14; private static int EdgeTips => MeatFlank.Head ? 5 : MeatFlank.Both ? 7 : MeatFlank.On && MeatFlank.Hip ? 8 : 11;
    private const float Thin = .00038f;
    private const float GuardLength = .0071f, GuardRise = .174f, PeltHalf = .00088f;
    private const float EdgeReach = .00082f, TipClearance = .00115f;
    private const float CoatFrequency = 32f, LooseLength = .84f;
    // Keep the same four bytes per sample as the old single colour ramp. Vertex
    // alpha is free on this opaque material and carries the pale markings.
    private readonly record struct CoatSample(ushort Base, ushort White)
    {
        public float Tone => Base * (1f / 65535);
        public float Pale => White * (1f / 65535);
    }
    private CoatSample[] shades = [];
    private Vector3[] pigmentAt = [];
    private int pigmentCount;
    private (bool, bool, bool, bool, bool, bool, double) pigmentMode;
    private bool RefreshPigment(int count, bool rack)
    {
        // A cut can append vertices or move an existing point in rest space.
        // Keep the expensive summer coat samples only for exact source matches.
        var mode = (rack, MeatKitchen.Hunt, MeatFlank.On, MeatFlank.Hip, MeatFlank.Both, MeatFlank.Head, MeatFlank.Long);
        bool changedMode = mode != pigmentMode;
        if (changedMode) pigmentCount = 0;
        if (shades.Length < count)
        {
            int capacity = count + count / 8;
            Array.Resize(ref pigmentAt, capacity);
            Array.Resize(ref shades, capacity);
        }
        for (int n = 0; n < count; n++)
        {
            var p = rest[n].Position;
            if (n < pigmentCount && pigmentAt[n] == p) continue;
            pigmentAt[n] = p;
            shades[n] = Pigment(p, rack);
        }
        pigmentMode = mode;
        pigmentCount = count;
        return changedMode;
    }
    private static CoatSample Pigment(Vector3 p, bool rack)
    {
        var (tone, pale) = rack && MeatKitchen.Hunt ? MeatKitchen.SummerHide(p) : (CoatTone(p, rack), 0f);
        return new((ushort)(Math.Clamp(tone, 0, 1) * 65535), (ushort)(Math.Clamp(pale, 0, 1) * 65535));
    }
    private static Vector4 FurPlace(Vector3 p, float scale, float pale)
    {
        // Keep the long axis continuous on the whole deer. No reflection of the
        // nap as it crosses the shoulder or haunch. Other scenes use their own scale.
        if (MeatKitchen.Hunt)
            return new(.5f + (p.X + .25f) * .72f, .5f + p.Y * 2, .5f + p.Z * 2, pale);
        return new(MeatFlank.Packed(p) / scale + new Vector3(.5f), pale);
    }

    // Rest-space tufts. Only their frame, fold clearance and scorch change during a pull.
    private readonly record struct HairGuide(Vector2 Root, Vector3 Tip, Vector3 Spread, float Tone, float Tilt, bool Fringe);
    private static float GuardHalfWidth => MeatKitchen.Hunt ? .000158f : .000285f;
    private readonly record struct TuftSource(Vector3 A, Vector3 B, Vector3 C, float End, int Rims);
    private sealed record Comb(HairGuide[] Blades, Vector4[] Tint, uint[] Indices, List<Vector3> Nearby,
        TuftSource[] Source, (int A, int B, int C)[] Corners, int FirstFace, float Scale, float Direction, bool Hunt, int BackTips)
    {
        public readonly List<FoldTriangle> Above = [];
#if WEB
        public ForwardVertex[]? Spare;
        public Vector4[]? SparePose;
        public bool NewCorners;
#else
        public int[] Stamp = [];
#endif
        public readonly bool[] Redraw = new bool[Source.Length];
        public ForwardMesh? Last;
        public string? LastHash;
        public int DrawnAt;
        public Vector3 Low, High;
        public bool Checked;
    }
    private Comb[] combs = []; private bool Combed => Ribs || MeatFlank.On;

    private Comb CombRack(int first, int many, HashSet<(int, int)> hems, float[] end, float scale, float direction, Comb? prior)
    {
        // Even after many cuts, back faces add at most a quarter of the coat.
        int density = RackHairs, edgeTips = EdgeTips;
        int backTips = Math.Min(edgeTips, density * faces.Count / 4 / Math.Max(1, border.Count));
        // A local cut invalidates the sheet but usually leaves most rest-space
        // tufts unchanged. Check their inputs exactly, including face numbering
        // (the seed), the end of each sheet and the new fringe at the cut.
        if (prior != null && (prior.FirstFace != first || prior.Source.Length != many ||
            prior.Hunt != MeatKitchen.Hunt || prior.Scale != scale || prior.Direction != direction ||
            prior.Blades.Length != many * density)) prior = null;
        var source = prior?.Source ?? new TuftSource[many];
        var blades = prior?.Blades ?? new HairGuide[many * density];
        var tint = prior?.Tint ?? new Vector4[blades.Length * 3];
        var corners = prior?.Corners ?? new (int, int, int)[many];
        bool reindex = prior == null;
        int fringeFaces = 0;
        for (int f = first; f < first + many; f++)
        {
            var (a, b, c) = faces[f];
            int rims = (hems.Contains((a,b)) ? 1 : 0) | (hems.Contains((b,c)) ? 2 : 0) | (hems.Contains((c,a)) ? 4 : 0);
            if (rims != 0) fringeFaces++;
            var origin = rest[a].Position; var pb = rest[b].Position; var pc = rest[c].Position;
            float limit = end[sheet[a]];
            ref var old = ref source[f - first];
            var was = corners[f - first];
            corners[f - first] = (a, b, c);
            if (prior != null)
            {
                if (was != (a, b, c))
                {
                    prior.Redraw[f - first] = true;
#if WEB
                    prior.Spare = null;
                    prior.NewCorners = true;
#endif
                }
                if ((old.Rims != 0 ? prior.BackTips : 0) != (rims != 0 ? backTips : 0)) reindex = true;
                if (old.A == origin && old.B == pb && old.C == pc && old.End == limit && old.Rims == rims) continue;
                prior.Redraw[f - first] = true;
                // Previously submitted meshes still own their colours and indices.
                if (ReferenceEquals(tint, prior.Tint)) tint = (Vector4[])tint.Clone();
            }
            old = new(origin, pb, pc, limit, rims);
            var ab = pb - origin; var ac = pc - origin;
            var normal = Sure(Vector3.Cross(ab, ac)); var along = Sure(ab); var across = Vector3.Cross(normal, along);
            Vector3 Local(Vector3 v) => new(Vector3.Dot(v, along), Vector3.Dot(v, across), Vector3.Dot(v, normal));
            Vector3 lie = -Vector3.UnitX;
            float napLength = MeatKitchen.NapAt(origin);
            if (direction > 0)
            {
                // From the withers back along the ribs, turning down on the flank.
                // The cheek is brushed up from the muzzle, the throat hangs longer.
                float neck = Math.Clamp((-origin.X - .32f) * 8, 0, 1);
                float thigh = Math.Clamp((origin.X - .016f) * 8, 0, 1);
                float flank = Math.Clamp((origin.Z + .085f) * 7, 0, 1);
                lie = new(1 - .44f * thigh, 0, .10f + .38f * flank - .30f * neck + .51f * thigh);
                napLength *= .77f + .19f * (1 - flank) + .08f * neck;
            }
            Vector3 comb = Sure(lie - normal * Vector3.Dot(lie, normal)), cross = Vector3.Cross(normal, comb);
            float sweep = .30f * (MeatJuice.Patch(origin, 81) - .5f);
            bool abRim = (rims & 1) != 0, bcRim = (rims & 2) != 0, caRim = (rims & 4) != 0;
            int edges = (abRim ? 1 : 0) + (bcRim ? 1 : 0) + (caRim ? 1 : 0);
            float ground = shades[a].Tone, toneB = shades[b].Tone - ground, toneC = shades[c].Tone - ground;
            float white = shades[a].Pale, paleB = shades[b].Pale - white, paleC = shades[c].Pale - white;
            uint seed = (uint)f * 2654435761u + 77;
            float Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return (seed & 0xffffff) / 16777216f; }
            float u = 0, v = 0, turn = 0, light = 0, length = 0, lift = 0;
            for (int k = 0; k < density; k++)
            {
                // Share the bend, colour and length within a tuft.
                if ((k & 1) == 0)
                {
                    u = Next(); v = Next(); if (u + v > 1) (u, v) = (1 - u, 1 - v);
                    turn = sweep + .24f * (Next() - .5f); light = .36f * (Next() - .5f);
                    length = GuardLength * napLength * (.86f + .28f * Next()); lift = GuardRise * (.79f + .42f * Next());
                }
                float r = Math.Clamp(u + .12f * (Next() - .5f), 0, 1), s = Math.Clamp(v + .12f * (Next() - .5f), 0, 1 - r);
                bool fringe = edges > 0 && k < edgeTips;
                Vector3 forward; float reach, height;
                if (fringe)
                {
                    // From just inside each cut to an irregular fringe on both sides of the hide.
                    int side = k % edges; bool one = abRim && side == 0, two = bcRim && side == (abRim ? 1 : 0);
                    Vector3 edge = one ? ab : two ? ac - ab : -ac;
                    float q = (k / edges + .12f + .76f * Next()) / ((edgeTips + edges - 1 - side) / edges);
                    float inset = .12f + .42f * Next(), t = (1 - inset) * q;
                    (r, s) = one ? (t, inset) : two ? (1 - t - inset, t) : (inset, 1 - t - inset);
                    var tangent = Sure(edge); var outward = Vector3.Cross(tangent, normal);
                    float depth = -Vector3.Dot(ab * r + ac * s - (two ? ab : default), outward);
                    var aim = outward * (depth + EdgeReach * (.67f + .66f * Next()))
                        + tangent * (.0020f * Vector3.Dot(comb, tangent) + .0011f * (Next() - .5f));
                    reach = aim.Length(); forward = Sure(aim); height = .00019f + .00057f * Next();
                }
                else
                {
                    forward = Sure(comb + cross * (turn + .13f * (Next() - .5f)));
                    reach = length * (.95f + .10f * Next());
                    float room = limit - direction * (origin.X + ab.X * r + ac.X * s);
                    float toward = direction * forward.X;
                    if (toward > .1f) reach = Math.Min(reach, (room + EdgeReach * (.67f + .66f * Next())) / toward);
                    height = lift * reach;
                }
                var root = origin + ab * r + ac * s;
                float tone = ground + toneB * r + toneC * s, pale = white + paleB * r + paleC * s;
                float roll = Next() - .5f;
                var spread = Sure(Vector3.Cross(normal, forward) + normal * roll) * (GuardHalfWidth * (fringe ? .55f : 1) * (.75f + .46f * Next()));
                int j = (f - first) * density + k, o = j * 3;
                blades[j] = new(new(r, s), Local(forward * reach + normal * height), Local(spread),
                    MeatKitchen.Hunt ? Math.Clamp(tone + .42f * light + .092f * (Next() - .5f), 0, 1) : Math.Clamp(tone + light + .27f * (Next() - .5f), 0, 1), roll * .26f, fringe);
                float pigment = MeatKitchen.Hunt ? .21f * roll + .39f * light : .10f * roll;
                tint[o] = tint[o + 1] = tint[o + 2] = FurPlace(root, scale, Math.Clamp(pale + pigment, 0, 1));
            }
        }
        if (prior != null && !reindex && ReferenceEquals(tint, prior.Tint)) return prior;
        // Only the tips past the cut are visible from the flesh side. A change in
        // their budget affects winding alone, never the seed or shape of a tuft.
        var indices = reindex ? new uint[tint.Length + fringeFaces * backTips * 3] : prior!.Indices;
        if (reindex)
        {
            int dst = 0;
            for (int i = 0; i < many; i++)
            for (int k = 0; k < density; k++)
            {
                uint o = (uint)((i * density + k) * 3);
                indices[dst++] = o; indices[dst++] = o + 1; indices[dst++] = o + 2;
                if (k >= backTips || source[i].Rims == 0) continue;
                indices[dst++] = o + 2; indices[dst++] = o + 1; indices[dst++] = o;
            }
        }
        if (prior != null) return prior with { Tint = tint, Indices = indices, BackTips = backTips };
        return new(blades, tint, indices, new(many * 6), source, corners, first, scale, direction, MeatKitchen.Hunt, backTips);
    }

#if !WEB
    private readonly HashSet<(int, int, int)> raised = [];
#endif
    private static (int, int, int) Lump(Vector3 p) => ((int)MathF.Floor(p.X * 50), (int)MathF.Floor(p.Y * 50), (int)MathF.Floor(p.Z * 50));
    // Each group can be several pictures behind. Compare against the last
    // picture actually drawn by that group, including changes below Unseen.
    private struct HairPoint
    {
        public Vector3 Outside, Normal;
        public float Press;
        public int Changed;
    }
    private HairPoint[] hairPoints = [];
    private int hairPicture;
    private bool lastPoleHeat;
    private Vector3 movedLow, movedHigh;
    private void TrackHair(ForwardVertex[] outside)
    {
        bool poleHeat = off && soft.PoleHeat != null;
        bool reset = lastPoleHeat != poleHeat;
        int retained = Math.Min(hairPoints.Length, Math.Min(pictured.Length, loosened.Length));
        lastPoleHeat = poleHeat;
        if (hairPoints.Length < x.Count) Array.Resize(ref hairPoints, x.Count + x.Count / 8);
        hairPicture++;
        movedLow = new(float.PositiveInfinity); movedHigh = new(float.NegativeInfinity);
        for (int n = 0; n < x.Count; n++)
        {
            ref var point = ref hairPoints[n];
            var position = x[n];
            bool moved = n >= retained || pictured[n] != position;
            if (moved && !reset && n < retained)
            {
                // Include both ends: a point leaving a query changes it too.
                movedLow = Vector3.Min(movedLow, Vector3.Min(position, pictured[n]));
                movedHigh = Vector3.Max(movedHigh, Vector3.Max(position, pictured[n]));
            }
            float press = compressed.Length == 0 ? 0 : compressed[n];
            if (!reset && !moved && stuck[n] == loosened[n] && point.Press == press &&
                outside[n].Position == point.Outside && outside[n].Normal == point.Normal &&
                Singe(n) == (n < seenSinge.Length ? seenSinge[n] : 0)) continue;
            point.Outside = outside[n].Position; point.Normal = outside[n].Normal;
            point.Press = press; point.Changed = hairPicture;
        }
        if (reset || pictured.Length != x.Count) { movedLow = new(float.NegativeInfinity); movedHigh = new(float.PositiveInfinity); }
    }
#if WEB
    private static bool? useGpuFur;
    private ForwardMesh PoseMesh(Comb set, int group, string hash, int density, Vector4[]? poses, int pending)
    {
        var prior = set.Last?.Fur;
        bool sameGuides = !set.NewCorners && prior != null && ReferenceEquals(set.Last!.VertexColors, set.Tint) &&
            ReferenceEquals(prior.Indices, set.Indices);
        set.NewCorners = false;
        if (poses == null)
        {
            if (sameGuides && set.LastHash == hash) return set.Last!;
            poses = prior!.Poses;
        }
        else if (pending < poses.Length) Array.Copy(prior!.Poses, pending, poses, pending, poses.Length - pending);
        var guides = sameGuides ? prior!.Guides : new Vector4[set.Blades.Length * 4];
        if (!sameGuides)
        {
            for (int j = 0; j < set.Blades.Length; ++j)
            {
                ref readonly var blade = ref set.Blades[j]; int i = 4 * j;
                guides[i] = new(blade.Root.X, blade.Root.Y, blade.Tone, blade.Tilt);
                guides[i + 1] = new(blade.Tip, blade.Fringe ? j % density < set.BackTips ? 2 : 1 : 0);
                guides[i + 2] = new(blade.Spread, 0);
                guides[i + 3] = set.Tint[3 * j];
            }
        }
        set.LastHash = hash;
        return set.Last = new ForwardMesh(Named("hair", "hair-far") + $"-{group}", [], set.Indices, hash, "MeatSkin")
        {
            VertexColors = set.Tint,
            Fur = new FurFrame(poses, guides, density, set.Indices)
        };
    }
#endif
    private ForwardMesh RackHair(string hash, int g, int first, int many, ForwardVertex[] outside, Vector3[] ups)
    {
        var set = combs[g];
#if WEB
        bool gpu = useGpuFur ??= Page.FurReady() != 0;
        var priorPose = set.Last?.Fur?.Poses;
        var previous = gpu ? null : set.Last?.Vertices;
        Vector4[]? poses = null;
        Span<(Vector3 Root, Vector3 Tip)> foldRays = stackalloc (Vector3, Vector3)[14];
        bool reuse = gpu ? priorPose != null : previous != null;
#else
        var previous = set.Last?.Vertices;
        bool reuse = previous != null;
#endif
        var at = CollectionsMarshal.AsSpan(x);
        var all = CollectionsMarshal.AsSpan(faces);
        ForwardVertex[]? vertices = null;
        int pending = 0;
        int density = RackHairs;
        float deer = Deer;
#if WEB
        bool mayFold = Lay && raised.Any;
#else
        bool mayFold = Lay && raised.Count > 0;
#endif
        var above = set.Above;
#if WEB
        var stamp = foldStamp;
#else
        var stamp = set.Stamp;
#endif
        bool stamped = false;
        for (int f = first; f < first + many; f++)
        {
            var (a, b, c) = all[f];
            int start = (f - first) * density;
            bool fold = mayFold && raised.Contains(Lump((at[a] + at[b] + at[c]) / 3));
            // A fold can change a stationary face by moving other leather into
            // its path. Update the previous fold footprint too when it retreats.
            if (reuse && !fold && !set.Redraw[f - first] &&
                hairPoints[a].Changed <= set.DrawnAt && hairPoints[b].Changed <= set.DrawnAt &&
                hairPoints[c].Changed <= set.DrawnAt) continue;
            set.Redraw[f - first] = fold;
#if WEB
            if (gpu)
            {
                if (poses == null)
                {
                    poses = set.SparePose ?? new Vector4[many * 8];
                    set.SparePose = priorPose;
                }
                int target = (f - first) * 8;
                if (pending < target) Array.Copy(priorPose!, pending, poses, pending, target - pending);
                pending = target + 8;
            }
            else
#endif
            {
                if (vertices == null)
                {
#if WEB
                    // Send owns the uploaded bytes. Never overwrite the buffer
                    // still supplying unchanged runs or reuse a mesh identity.
                    vertices = set.Spare ?? new ForwardVertex[set.Tint.Length];
                    set.Spare = previous;
#else
                    vertices = new ForwardVertex[set.Tint.Length];
#endif
                }
                if (pending < start * 3) Array.Copy(previous!, pending, vertices, pending, start * 3 - pending);
                pending = (start + density) * 3;
            }
            Vector3 ab = at[b] - at[a], ac = at[c] - at[a];
            var along = Sure(ab); var normal = Sure(Vector3.Cross(ab, ac)); var across = Vector3.Cross(normal, along);
            var up = Sure(ups[a] + ups[b] + ups[c]);
            Vector3 origin = outside[a].Position, e = outside[b].Position - origin, h = outside[c].Position - origin;
            origin += normal * .000035f;
            float burnt = (Singe(a) + Singe(b) + Singe(c)) / 3;
            float span = Math.Clamp(Vector3.Dot(normal, up), .35f, 1);
            // Shorten the nap at a fold, but keep the fine tips beyond the cut.
            float nap = stuck[a] && stuck[b] && stuck[c] ? span : span * LooseLength;
            float press = compressed.Length == 0 ? 1 : 1 - .94f * Math.Max(compressed[a], Math.Max(compressed[b], compressed[c]));
#if WEB
            if (gpu)
            {
                // The GPU expands all the tufts from the face's tangent frame.
                // CPU rays are needed only near raised leather for clearance.
                var pose = poses!.AsSpan(pending - 8, 8);
                pose[0] = new(origin, span); pose[1] = new(e, nap); pose[2] = new(h, press);
                pose[3] = new(along, off && soft.PoleHeat != null ? -burnt : burnt);
                pose[4] = new(normal, deer); pose[5] = new(up, 1);
                pose[6] = new(1, 1, 1, density <= 9 ? 1 : 16777215);
                pose[7] = new(density <= 9 ? 1 : 16777215);
                if (!fold) continue;
            }
#endif
            Vector3 least = new(9), most = new(-9);
            for (int j = start; j < start + density; j++)
            {
                ref readonly var blade = ref set.Blades[j]; var d = blade.Tip; var w = blade.Spread;
                float tone = blade.Tone, length = blade.Fringe ? span : nap;
                if (burnt > .02f && off && soft.PoleHeat != null)
                {
                    float curl = blade.Tilt * 3.1f + blade.Root.Y - .5f;
                    length *= 1 - burnt * (.63f + .24f * blade.Root.X);
                    d.Y += d.X * curl * burnt; d.Z += .0024f * burnt * blade.Root.X;
                    float soot = Math.Min(1, (1.05f + .28f * blade.Root.Y) * burnt);
                    // A singed lock keeps its own colour and darkens from it, sixteen steps on top of the tone.
                    tone = deer > 0 ? tone + 2 * MathF.Round(16 * soot) : -2 - soot;
                }
                else if (burnt > .02f) { length *= 1 - .78f * burnt * (.7f + .3f * tone); tone = -Math.Min(1, burnt * 1.3f); }
                length *= press;
                var root = origin + e * blade.Root.X + h * blade.Root.Y;
                var tip = root + (along * d.X + across * d.Y + normal * d.Z) * length;
                var wide = along * w.X + across * w.Y + normal * w.Z;
                if (fold) { least = Vector3.Min(least, Vector3.Min(root, tip)); most = Vector3.Max(most, Vector3.Max(root, tip)); }
#if WEB
                if (gpu)
                {
                    foldRays[j - start] = ((root - wide + (root + wide)) * .5f, tip);
                    continue;
                }
#endif
                if (tone >= 0) tone += deer;
                var shine = up + across * blade.Tilt;
                int i = j * 3;
                vertices![i] = new(root - wide, shine, new(10, tone));
                vertices[i + 1] = new(tip, shine, new(11, tone));
                vertices[i + 2] = new(root + wide, shine, new(10, tone));
            }
            if (!fold) continue;
            // The serial WEB loop visits each source face only once per
            // picture, so all groups can share a single visit table.
            if (!stamped)
            {
#if WEB
                if (foldStampPicture != hairPicture)
                {
                    if (stamp.Length < all.Length)
                    {
                        stamp = foldStamp = new int[all.Length + all.Length / 4];
                        foldBoxes = new FoldBox[stamp.Length];
                    }
                    else Array.Clear(stamp);
                    foldStampPicture = hairPicture;
                }
#else
                if (stamp.Length < all.Length) stamp = set.Stamp = new int[all.Length + all.Length / 4];
                else Array.Clear(stamp);
#endif
                stamped = true;
            }
            above.Clear();
            Before(f, stamp, null, least, most, at[a], normal, above);
            if (above.Count == 0) continue;
            var obstacles = CollectionsMarshal.AsSpan(above);
            for (int j = start; j < start + density; j++)
            {
                int i = j * 3;
                Vector3 root, tip;
#if WEB
                if (gpu) (root, tip) = foldRays[j - start];
                else
#endif
                { root = (vertices![i].Position + vertices[i + 2].Position) * .5f; tip = vertices[i + 1].Position; }
                if (FoldHit(obstacles, root, tip) is < 1 and var hit)
                {
                    float left = Math.Max(0, hit - TipClearance / Math.Max(.00001f, Vector3.Distance(root, tip)));
#if WEB
                    if (gpu) { FurFrame.SetClearance(poses!.AsSpan(pending - 8, 8), density, j - start, left); continue; }
#endif
                    for (int k = i; k < i + 3; k++) vertices![k] = vertices[k] with { Position = Vector3.Lerp(root, vertices[k].Position, left) };
                }
            }
        }
        set.DrawnAt = hairPicture;
#if WEB
        if (gpu) return PoseMesh(set, g, hash, density, poses, pending);
#endif
        if (vertices == null)
        {
            if (set.Last is { } last && ReferenceEquals(last.Indices, set.Indices) && set.LastHash == hash) return last;
            vertices = previous!;
        }
        else if (pending < vertices.Length) Array.Copy(previous!, pending, vertices, pending, vertices.Length - pending);
        set.LastHash = hash;
        return set.Last = new ForwardMesh(Named("hair", "hair-far") + $"-{g}", vertices, set.Indices, hash, "MeatSkin") { VertexColors = set.Tint };
    }

    // The down and its guard hairs share the same colour field in the unpeeled hide.
    private static float CoatTone(Vector3 p, bool rack)
    {
        float light = rack ? (p.Z + .105f) / .115f : (.05f - p.Y) / .07f;
        return Math.Clamp(.22f + .56f * Math.Clamp(light, 0, 1) + .40f * (MeatJuice.Patch(p, CoatFrequency) - .5f), 0, 1);
    }

    // Beyond this the shader takes the coat of the whole deer, spots and all.
    private static float Deer => MeatKitchen.Hunt ? 2.9f : 0;
    private const int MaxThreads = 16;
    private const float ThreadReach = .012f, ThreadHalfWidth = .00018f;
    private int PeelFront(Span<(int Free, int Fixed)> ends)
    {
        int many = 0, own = sheet[held[0].Point];
        foreach (var link in links)
        {
            if (link.Firm != 1 || sheet[link.A] != own || stuck[link.A] == stuck[link.B]) continue;
            var (n, m) = stuck[link.A] ? (link.B, link.A) : (link.A, link.B);
            if (dry.Contains(n) || hooks[n].Cell < 0 || hooks[m].Cell < 0 || soft.PieceAt(rest[n].Anchor) != soft.PieceAt(rest[m].Anchor)) continue;
            var lift = x[n] - place[n];
            if (Vector3.Dot(lift, up[n]) < .001f || lift.LengthSquared() > ThreadReach * ThreadReach) continue;
            bool used = false;
            for (int j = 0; j < many; j++) if (ends[j].Free == n) { used = true; break; }
            if (!used) ends[many++] = (n, m);
            if (many == ends.Length) break;
        }
        return many;
    }

    /// <summary>Drawn offsets above and below the simulated sheet, in metres. Keep the lining deep enough to meet the meat across Gap.</summary>
    private const float Leather0 = .00135f, Fat = .0029f; private float[] thickness = []; private int fatOf = -1;
    /// <summary>How thick it is at a place, 0 to 1.4: nothing at the border to the drawn deer, so that no step shows there.</summary>
    private void Fatten()
    {
        fatOf = knitted; int had = thickness.Length; if (had > x.Count) had = 0; Array.Resize(ref thickness, x.Count);
        for (int n = had; n < x.Count; n++) { var p = rest[n].Position; float end = Math.Clamp((float)MeatFlank.Within(p.X) / .016f, 0, 1), side = MeatFlank.Both ? 1 : Math.Clamp((p.Y - (float)MeatFlank.Core - .017f) / .016f, 0, 1), low = end * side; thickness[n] = low * low * (3 - 2 * low) * (.85f + .23f * MeatJuice.Patch(p, 30) + .12f * Math.Clamp(p.X / .20f, 0, 1)); }
    }
    private ForwardMesh[]? lastPelt; private bool[] loosened = []; private float peltScale;
    private float[] seenSinge = []; private bool pulling;
    /// <summary>Every cut leaves points behind that no triangle uses any more. They are not drawn, or many cuts would overfill the mesh.</summary>
    private (ForwardVertex[], Vector4[]) Packed(ForwardVertex[] vertices, Vector4[] tint, uint[] indices, int count, int edge)
    {
        int used = 0;
#if WEB
        if (packedOffsets.Length<count) packedOffsets=new int[count];
        var to=packedOffsets;
#else
        var to = new int[count];
#endif
        for (int n = 0; n < count; n++) to[n] = drawn[n] ? used++ : -1; if (used == count) return (vertices, tint);
        var left = new ForwardVertex[vertices.Length - 2 * (count - used)]; var tone = new Vector4[left.Length]; for (int n = 0; n < count; n++) if (to[n] is >= 0 and var k) { left[k] = vertices[n]; tone[k] = tint[n]; left[k + used] = vertices[n + count]; tone[k + used] = tint[n + count]; }
        int rest1 = vertices.Length - edge; Array.Copy(vertices, edge, left, 2 * used, rest1); Array.Copy(tint, edge, tone, 2 * used, rest1);
        for (int i = 0; i < indices.Length; i++) { int v0 = (int)indices[i]; indices[i] = (uint)(v0 < count ? to[v0] : v0 < edge ? to[v0 - count] + used : v0 - edge + 2 * used); } return (left, tone);
    }
    private float[] compressed = [];
    private int pressAt;
    // Preserve point order in the movement snapshots, but reject whole runs
    // of distant points once per group instead of visiting every point.
    private const int CoatBlockSize = 32;
    private (Vector3 Low, Vector3 High)[] coatBounds = [];
    private void BoundCoat(Vector3[] points)
    {
        int blocks = (points.Length + CoatBlockSize - 1) / CoatBlockSize;
        if (coatBounds.Length < blocks) coatBounds = new (Vector3, Vector3)[blocks + 8];
        for (int i = 0; i < blocks; i++)
        {
            int start = i * CoatBlockSize, stop = Math.Min(points.Length, start + CoatBlockSize);
            Vector3 low = points[start], high = low;
            for (int n = start + 1; n < stop; n++)
            {
                low = Vector3.Min(low, points[n]); high = Vector3.Max(high, points[n]);
            }
            coatBounds[i] = (low, high);
        }
    }
    private void NearbyCoat(List<Vector3> nearby, Vector3 low, Vector3 top)
    {
        for (int start = 0; start < pictured.Length; start += CoatBlockSize)
        {
            var (lo, hi) = coatBounds[start / CoatBlockSize];
            if (hi.X <= low.X || lo.X >= top.X || hi.Y <= low.Y || lo.Y >= top.Y || hi.Z <= low.Z || lo.Z >= top.Z) continue;
            int stop = Math.Min(start + CoatBlockSize, pictured.Length);
            for (int i = start; i < stop; i++)
            {
                var p = pictured[i];
                if (p.X > low.X && p.Y > low.Y && p.Z > low.Z && p.X < top.X && p.Y < top.Y && p.Z < top.Z) nearby.Add(p);
            }
        }
    }
    private ForwardMesh[] Pelt(string hash, Vector3[] normal)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        bool rack = Combed, fat = SkinFirst && MeatFlank.On; float half = SkinFirst ? Thin : rack ? PeltHalf : .0011f; if (fat && fatOf != knitted) Fatten(); int count = x.Count, edge = count * 2, part = off ? RackGroup * 20 : rack ? RackGroup * (MeatFlank.On && MeatFlank.Long > .42 ? MeatFlank.Head ? 7 : MeatFlank.Both ? 4 : 2 : 1) : 320;
        if (coatOf != knitted && RefreshPigment(count, rack)) combs = [];
        Span<(int Free, int Fixed)> threads = stackalloc (int, int)[MaxThreads];
        int strands = rack && Holding ? PeelFront(threads) : 0;
        int web = edge + border.Count * 4, start = faces.Count * 6 + border.Count * 6;
        var vertices = new ForwardVertex[web + strands * 6]; var tint = new Vector4[vertices.Length]; var indices = new uint[start + strands * 24];
        bool newPress = off && pressAt != (soft.Pole?.BeltRevision ?? 0);
        pressAt = soft.Pole?.BeltRevision ?? 0;
        if (off && soft.Pole?.Occupied == true) { if (compressed.Length != count) compressed = new float[count]; }
        else compressed = [];
        bool shut = shutWas = Shut; var ups = normal; float scale = tissue.Volume.ColourScale; Vector4 Place(Vector3 p) => new(MeatFlank.Packed(p) / scale + new Vector3(.5f), 1);
        for (int n = 0; n < count; n++)
        {
            float l = normal[n].Length(); var up = ups[n] = l > 1e-12f ? normal[n] / l : Vector3.UnitY; float loose = stuck[n] ? 0 : 1; if (shut && stuck[n] && OnMiddle(n)) up = ups[n] = Sure(up - Across6 * Vector3.Dot(up, Across6));
            float burnt = Singe(n), tone = shades[n].Tone + Deer;
            if (!off || soft.PoleHeat == null)
            {
                if (burnt > .02f) tone = -Math.Min(1, burnt * 1.3f);
                burnt = 0;
            }
            float press = compressed.Length == 0 ? 0 : (compressed[n] = soft.Pole!.Press(x[n]));
            var lap = shut && stuck[n] && OnMiddle(n) ? Across6 * (-.0009f * this.half) : default; /* the halves lie over each other by a hair, or the seam is seen */
            vertices[n] = new(x[n] + lap + up * float.Lerp(fat ? half + Leather0 * thickness[n] : half, -.001f, press), up, new(tone, 2 + .4f * burnt));
            vertices[n + count] = new(x[n] - up * (fat ? seam7.Contains(n) ? Math.Min(half + Fat * thickness[n], Gap * .9f) /* at a sawn edge it lies on the meat and not in it */ : half + Fat * thickness[n] : half), -up, new(loose, 3));
            tint[n] = tint[n + count] = FurPlace(rest[n].Position, scale, shades[n].Pale);
        }
        for (int f = 0; f < faces.Count; f++) { var (a, b, c) = faces[f]; int i = f * 6; indices[i] = (uint)a; indices[i + 1] = (uint)b; indices[i + 2] = (uint)c; indices[i + 3] = (uint)(a + count); indices[i + 4] = (uint)(c + count); indices[i + 5] = (uint)(b + count); }
#if WEB
        var sides = fat ? Zeroed(ref peltSides,count) : [];
#else
        var sides = fat ? new Vector3[count] : [];
#endif
        if (fat) foreach (var (a, b) in border)
        {
            var step = x[b] - x[a];
            var s = Vector3.Cross(step, ups[a] + ups[b]);
            sides[a] += s; sides[b] += s;
            // Average a lifted lip along its own bank, never across a cut.
            // Only the render buffer moves. The solver and handles still use x.
            if (!stuck[a]) RoundLip(a, step * .16f);
            if (!stuck[b]) RoundLip(b, step * -.16f);
        }
        void RoundLip(int n, Vector3 move)
        {
            vertices[n] = vertices[n] with { Position = vertices[n].Position + move };
            vertices[n + count] = vertices[n + count] with { Position = vertices[n + count].Position + move };
        }
        for (int k = 0; k < border.Count; k++)
        {
            var (a, b) = border[k]; int o = edge + k * 4, i = faces.Count * 6 + k * 6;
            var sideA = fat ? Sure(sides[a]) : Sure(Vector3.Cross(x[b] - x[a], ups[a]));
            var sideB = fat ? Sure(sides[b]) : sideA;
            const float lipRoll = .78f;
            Vector3 rollA = fat ? ups[a] * lipRoll : default, rollB = fat ? ups[b] * lipRoll : default;
            float skin = fat ? 4 : 3, fatty = fat ? 5 : 3;
            vertices[o] = new(vertices[a + count].Position, sideA - rollA, new(1, fatty));
            vertices[o + 1] = new(vertices[b + count].Position, sideB - rollB, new(1, fatty));
            vertices[o + 2] = new(vertices[b].Position, sideB + rollB, new(1, skin));
            vertices[o + 3] = new(vertices[a].Position, sideA + rollA, new(1, skin));
            tint[o] = tint[o + 3] = tint[a]; tint[o + 1] = tint[o + 2] = tint[b];
            if (shut && stuck[a] && stuck[b] && OnMiddle(a) && OnMiddle(b)) { indices.AsSpan(i, 6).Fill((uint)o); continue; }
            indices[i] = (uint)o; indices[i + 1] = (uint)o + 1; indices[i + 2] = (uint)o + 2; indices[i + 3] = (uint)o; indices[i + 4] = (uint)o + 2; indices[i + 5] = (uint)o + 3;
        }
        for (int j = 0; j < strands; j++)
        {
            var (n, m) = threads[j]; int o = web + j * 6, i = start + j * 24;
            Vector3 foot = place[n] - up[n] * Gap, tip = vertices[n + count].Position, line = tip - foot;
            var side = Sure(Vector3.Cross(line, x[m] - foot)); var face = Sure(Vector3.Cross(side, line));
            float width = ThreadHalfWidth * Math.Clamp((ThreadReach - line.Length()) / .006f, .15f, 1);
            for (int k = 0; k < 3; k++)
            {
                int q = o + 2 * k; float t = k * .5f;
                Vector3 mid = foot + line * t, spread = side * (width * (k == 1 ? .17f : k == 0 ? 1 : .65f));
                vertices[q] = new(mid - spread, face, new(1, 3)); vertices[q + 1] = new(mid + spread, face, new(1, 3));
                tint[q] = tint[q + 1] = tint[n];
                if (k == 2) break;
                uint a = (uint)q; int first = i + k * 12;
                indices[first] = a; indices[first + 1] = a + 1; indices[first + 2] = a + 2;
                indices[first + 3] = a + 2; indices[first + 4] = a + 1; indices[first + 5] = a + 3;
                for (int d = 0; d < 6; d++) indices[first + 6 + d] = indices[first + 5 - d];
            }
        }
        var outside = vertices;
        // The hair comes in small groups. One that hardly moved since it was last made is not made and sent again: most of the hide lies still while a part is pulled.
        int groups = (faces.Count + part - 1) / part; bool reknit = coatOf != knitted; if (reknit) { coatOf = knitted; coats = new (ForwardMesh, Vector3[])?[groups]; bends = rack ? [] : new Vector3[faces.Count * hairs]; looks = new int[groups]; scorched = new int[groups]; } turn++;
        if (rack && reknit)
        {
            var hems = border.Where(e => !MeatFlank.Both || !OnMiddle(e.A) || !OnMiddle(e.B)).ToHashSet();
            float direction = MeatKitchen.Hunt && MeatFlank.On ? 1 : -1;
            var end = new float[count]; Array.Fill(end, float.MinValue);
            for (int n = 0; n < count; n++) end[sheet[n]] = Math.Max(end[sheet[n]], direction * rest[n].Position.X);
            var prior = combs;
            combs = new Comb[groups];
            Parallel.For(0, groups, g => combs[g] = CombRack(g * part, Math.Min(part, faces.Count - g * part), hems, end, scale, direction, g < prior.Length ? prior[g] : null));
        }
        if (rack) TrackHair(outside);
        if (Lay) Leather();
        if (pictured.Length != count) pictured = new Vector3[count];
        x.CopyTo(pictured);
        if (Lay && groups > 1) BoundCoat(pictured);
        // Hair can only meet leather where some of the hide is off the meat: the places near such hide, in cubes of 2 cm.
#if WEB
        raised.Build(pictured, CollectionsMarshal.AsSpan(faces), CollectionsMarshal.AsSpan(stuck), fur);
#else
        raised.Clear(); if (Lay) { var seen = new HashSet<(int, int, int)>(); void Raise(Vector3 p) { var (i, j, k) = Lump(p); if (seen.Add((i, j, k))) for (int m = 0; m < 27; m++) raised.Add((i + m % 3 - 1, j + m / 3 % 3 - 1, k + m / 9 - 1)); } foreach (var (a, b, c) in CollectionsMarshal.AsSpan(faces)) if (!fur || !stuck[a] || !stuck[b] || !stuck[c]) { Raise(x[a]); Raise(x[b]); Raise(x[c]); } }
#endif
        bool hot = rack && !seenSinge.AsSpan().SequenceEqual(singe);
        Parallel.For(0, groups, g =>
        {
        int first = g * part, many = Math.Min(part, faces.Count - first);
        var group = rack ? combs[g] : null;
        if (group != null)
        {
#if WEB
            // Defer these groups before building their proximity snapshots.
            // A scorch or press still needs the full change test below.
            if (!reknit && !hot && !newPress && Broad && ((g + turn) & 1) != 0 &&
                coats[g] != null && OperatingSystem.IsBrowser())
            {
                group.Checked=false;
                return;
            }
#endif
            // Only reuse a completed movement check. A group deferred by the
            // browser's alternating schedule still needs its normal retry.
            if (!reknit && Lay && group.Checked && !hot && !newPress && Unseen > 0 && Unseen == peltScale &&
                (movedHigh.X < group.Low.X || movedLow.X > group.High.X ||
                 movedHigh.Y < group.Low.Y || movedLow.Y > group.High.Y ||
                 movedHigh.Z < group.Low.Z || movedLow.Z > group.High.Z)) return;
            group.Checked = false;
        }
        // Reuse the scratch list. Only a changed group needs a new snapshot.
        var nearby = group?.Nearby ?? new List<Vector3>(many * 6);
        nearby.Clear();
        for (int f = first; f < first + many; f++)
        {
            var (a, b, c) = faces[f];
            nearby.Add(x[a]); nearby.Add(x[b]); nearby.Add(x[c]);
        }
        if (Lay)
        {
            Vector3 low = nearby[0], top = nearby[0];
            foreach (var p in CollectionsMarshal.AsSpan(nearby)) { low = Vector3.Min(low, p); top = Vector3.Max(top, p); }
            float reach = rack ? GuardLength * 1.25f + half : Longest;
            low -= new Vector3(reach); top += new Vector3(reach);
            if (group != null) { group.Low = low; group.High = top; group.Checked = true; }
            if (groups > 1) NearbyCoat(nearby, low, top);
            else foreach (var p in pictured)
                if (p.X > low.X && p.Y > low.Y && p.Z > low.Z && p.X < top.X && p.Y < top.Y && p.Z < top.Z) nearby.Add(p);
        }
        var now = CollectionsMarshal.AsSpan(nearby);
        bool every = coats[g] is null, moved = true;
        if (coats[g] is { } old)
        {
            bool still = !newPress && now.Length == old.Made.Length;
            if (rack && hot)
            {
                // Track local charring even if the rack lies still.
                int scorch = 0;
                for (int f = first; f < first + many; f++)
                {
                    var (a, b, c) = faces[f]; float burnt = (Singe(a) + Singe(b) + Singe(c)) / 3;
                    scorch = unchecked(scorch * 31 + (burnt > .02f ? 1 + (int)(burnt * 16) : 0));
                }
                if (scorch != scorched[g]) { scorched[g] = scorch; still = false; }
            }
            else if (!rack && singe.Length > 0)
            {
                float all1 = 0; for (int f = 0; f < many; f++) all1 += Singe(faces[first + f].A);
                int scorch = (int)(all1 / many * 12);
                if (scorch != scorched[g]) { scorched[g] = scorch; still = false; }
            }
            for (int n = 0; still && n < now.Length; n++) still = Vector3.DistanceSquared(now[n], old.Made[n]) < Unseen * Unseen;
            if (still && (looks[g] >= Turns || !Lay)) return; moved = !still;
            if (!newPress && Broad && (g + turn) % 2 != 0 && OperatingSystem.IsBrowser())
            {
                if (group != null) group.Checked = false;
                return;
            }
        }
        looks[g] = rack || every ? Turns : moved ? 1 : looks[g] + 1;
        if (rack)
        {
            var snapshot = coats[g]?.Made;
            if (snapshot == null || snapshot.Length != now.Length) snapshot = new Vector3[now.Length];
            now.CopyTo(snapshot);
            var mesh = RackHair(hash, g, first, many, outside, ups);
            if (!ReferenceEquals(coats[g]?.Mesh, mesh)) Interlocked.Increment(ref CoatsMade);
            coats[g] = (mesh, snapshot);
            return;
        }
        var stamp = new int[Lay ? faces.Count : 0]; var locks = new (Vector3 Root, Vector3 Way, float Length, Vector3 Wide, float Shine, float Tone, float U, float W)[hairs]; var beside = new List<int>(); var above = new List<int>(); int size = many * hairs * 3; var vertices = new ForwardVertex[size]; var tint = new Vector4[size]; var indices = new uint[size]; for (int f = first; f < first + many; f++)
        {
            var (a, b, c) = faces[f]; Vector3 r1 = rest[b].Position - rest[a].Position, r2 = rest[c].Position - rest[a].Position, e1 = x[b] - x[a], e2 = x[c] - x[a], up = ups[a] + ups[b] + ups[c]; up = up.LengthSquared() > 1e-12f ? Vector3.Normalize(up) : Vector3.UnitY; var own = rest[a].Normal;
            float d11 = r1.LengthSquared(), d12 = Vector3.Dot(r1, r2), d22 = r2.LengthSquared(), det = Math.Max(1e-14f, d11 * d22 - d12 * d12); uint seed = (uint)f * 2654435761u + 77; bool look = every || (turn + f) % Turns == 0; above.Clear(); bool wide1 = false; Vector3 least = new(9), most = new(-9);
            float Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return (seed & 0xffffff) / 16777216f; }
            var t1 = Sure(e1); var t3 = Sure(Vector3.Cross(e1, e2)); var t2 = Vector3.Cross(t3, t1);
            float burnt = (Singe(a) + Singe(b) + Singe(c)) / 3;
            for (int k = 0; k < hairs; k++)
            {
                float u = Next(), w = Next(); if (u + w > 1) (u, w) = (1 - u, 1 - w);
                Vector3 root, way, wide; float length, tone, turned;
                var lie = new Vector3(-1, -.45f, (Next() - .5f) * .5f + own.Z * .1f); lie -= own * Vector3.Dot(lie, own);
                float p = Vector3.Dot(lie, r1), q = Vector3.Dot(lie, r2); way = e1 * ((d22 * p - d12 * q) / det) + e2 * ((d11 * q - d12 * p) / det); way = way.LengthSquared() > 1e-14f ? Vector3.Normalize(way) : up;
                way = Sure(way + up * (.16f + .22f * Next())); length = .012f * (.7f + .6f * Next()); root = x[a] + e1 * u + e2 * w + up * half * .6f; wide = Sure(Vector3.Cross(up, way)) * (.0006f + .0004f * Next()); turned = Next(); tone = Next();
                locks[k] = (root, way, length, wide, turned, tone, u, w); var end = root + way * length; least = Vector3.Min(least, Vector3.Min(root, end)); most = Vector3.Max(most, Vector3.Max(root, end));
            }
            if (Lay && look && raised.Contains(Lump((x[a] + x[b] + x[c]) / 3))) Before(f, stamp, above, least, most); /* where all of the hide lies on the meat no leather is in the way */
            for (int k = 0; k < hairs; k++)
            {
                var (root, way, length, wide, turned, tone, u, w) = locks[k]; if (burnt > .02f) { length *= 1 - .78f * burnt * (.7f + .3f * tone); tone = -Math.Min(1, burnt * 1.3f); }
                var tip = root + way * length;
                ref var bend = ref bends[f * hairs + k];
                if (Lay && look) { bend = default; if (above.Count > 0) { var free = tip; tip = Clear(above, beside, f, stamp, ref wide1, root, tip); if (tip != free) { var d = tip - root; bend = new(Vector3.Dot(d, t1), Vector3.Dot(d, t2), Vector3.Dot(d, t3)); } } }
                else if (Lay && bend != default) tip = root + t1 * bend.X + t2 * bend.Y + t3 * bend.Z;
                if (bend != default) way = Sure(tip - root);
                var shine = Sure(up - way * .25f + wide * (900 * (turned - .5f))); int o = (f % part * hairs + k) * 3, i = o; var where = Place(rest[a].Position + r1 * u + r2 * w);
                vertices[o] = new(root - wide, shine, new(10, tone)); vertices[o + 1] = new(tip, shine, new(11, tone)); vertices[o + 2] = new(root + wide, shine, new(10, tone)); tint[o] = tint[o + 1] = tint[o + 2] = where; indices[i] = (uint)o; indices[i + 1] = (uint)o + 1; indices[i + 2] = (uint)o + 2;
                if (Vector3.Dot(Vector3.Cross(vertices[o + 1].Position - vertices[o].Position, vertices[o + 2].Position - vertices[o].Position), up) < 0) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            }
        }
        coats[g] = (new ForwardMesh(this.half < 0 ? $"hair-far-{g}" : $"hair-{g}", vertices, indices, hash, "MeatSkin") { VertexColors = tint }, now.ToArray()); Interlocked.Increment(ref CoatsMade);
        });
        pulling = Holding;
        if (hot) { if (seenSinge.Length != singe.Length) seenSinge = new float[singe.Length]; singe.CopyTo(seenSinge, 0); }
        if (loosened.Length != count) loosened = new bool[count];
        stuck.CopyTo(loosened);
        PeltTime = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds; peltScale = Unseen; (vertices, tint) = Packed(vertices, tint, indices, count, edge); return lastPelt = [new ForwardMesh(Named("hide", "hide-far"), vertices, indices, hash, "MeatSkin") { VertexColors = tint }, .. coats.Select(c => c!.Value.Mesh)];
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
    private Vector3[] pictured = []; private const int Slots = 65536; private readonly int[] starts = new int[Slots + 1]; private int[] lying = [];
    private (int X0, int X1, int Y0, int Y1, int Z0, int Z1)[] leatherCells = [];
    private static int Slot(int i, int j, int k) => (i * 73856093 ^ j * 19349663 ^ k * 83492791) & (Slots - 1);
#if WEB
    private int leatherOf = -1, leatherFaces;
    private Vector3[] leatherAt = [];
    private (int X, int Y, int Z)[] pointCells = [];
    private byte[] leatherDirty = [];
    private int[] leatherCounts = [];

    // Physics, hair and diagnostics can alternate between live and pictured
    // points. Compare with the last actual grid input, not the last physics tick.
    private bool RefreshLeather(ReadOnlySpan<Vector3> at, ReadOnlySpan<(int A, int B, int C)> triangles)
    {
        bool reset = leatherOf != knitted || leatherFaces != triangles.Length || leatherAt.Length != at.Length;
        if (leatherAt.Length != at.Length)
        {
            leatherAt = new Vector3[at.Length];
            pointCells = new (int, int, int)[at.Length];
            leatherDirty = new byte[at.Length];
        }
        if (reset)
        {
            leatherOf = knitted;
            leatherFaces = triangles.Length;
            if (layerStamp.Length < triangles.Length) layerStamp = new int[triangles.Length];
            if (leatherCounts.Length == 0) leatherCounts = new int[Slots];
            else Array.Clear(leatherCounts);
        }
        bool moved = reset;
        for (int n = 0; n < at.Length; n++)
        {
            var p = at[n];
            if (!reset && p == leatherAt[n]) { leatherDirty[n] = 0; continue; }
            moved = true;
            leatherAt[n] = p;
            var cell = (Of(p.X), Of(p.Y), Of(p.Z));
            // A sub-cell motion invalidates geometry but not grid membership.
            leatherDirty[n] = !reset && pointCells[n] == cell ? (byte)1 : (byte)3;
            pointCells[n] = cell;
        }
        if (!moved) return false;
        bool refill = reset;
        for (int f = 0; f < triangles.Length; f++)
        {
            var (a, b, c) = triangles[f];
            int dirty = leatherDirty[a] | leatherDirty[b] | leatherDirty[c];
            if (dirty == 0) continue;
            layerStamp[f] = 0;
            if (dirty == 1) continue;
            // Of is monotonic: take min/max of integer cells once each point
            // has been quantized, rather than flooring six values per face.
            var u = pointCells[a]; var v = pointCells[b]; var w = pointCells[c];
            int x0 = Math.Min(u.X, Math.Min(v.X, w.X)), x1 = Math.Max(u.X, Math.Max(v.X, w.X));
            int y0 = Math.Min(u.Y, Math.Min(v.Y, w.Y)), y1 = Math.Max(u.Y, Math.Max(v.Y, w.Y));
            int z0 = Math.Min(u.Z, Math.Min(v.Z, w.Z)), z1 = Math.Max(u.Z, Math.Max(v.Z, w.Z));
            ref var old = ref leatherCells[f];
            if (!reset)
            {
                if (old == (x0, x1, y0, y1, z0, z1)) continue;
                for (int i = old.X0; i <= old.X1; i++) for (int j = old.Y0; j <= old.Y1; j++) for (int k = old.Z0; k <= old.Z1; k++) leatherCounts[Slot(i, j, k)]--;
            }
            old = (x0, x1, y0, y1, z0, z1);
            for (int i = x0; i <= x1; i++) for (int j = y0; j <= y1; j++) for (int k = z0; k <= z1; k++) leatherCounts[Slot(i, j, k)]++;
            refill = true;
        }
        return refill;
    }
#endif
    /// <summary>Notes which triangles of the hide lie in each small cube of space.</summary>
    private void Leather(Vector3[]? of = null)
    {
        var at = of is null ? CollectionsMarshal.AsSpan(x) : of;
        var triangles = CollectionsMarshal.AsSpan(faces);
        if (leatherCells.Length < triangles.Length) leatherCells = new (int, int, int, int, int, int)[triangles.Length];
#if WEB
        if (!RefreshLeather(at, triangles)) return;
        var sizes = leatherCounts;
#else
        Array.Clear(starts);
        for (int f = 0; f < triangles.Length; f++)
        {
            var (a,b,c) = triangles[f];
            var lo = Vector3.Min(at[a], Vector3.Min(at[b], at[c])); var hi = Vector3.Max(at[a], Vector3.Max(at[b], at[c]));
            int x0 = Of(lo.X), x1 = Of(hi.X), y0 = Of(lo.Y), y1 = Of(hi.Y), z0 = Of(lo.Z), z1 = Of(hi.Z);
            leatherCells[f] = (x0, x1, y0, y1, z0, z1);
            for (int i = x0; i <= x1; i++) for (int j = y0; j <= y1; j++) for (int k = z0; k <= z1; k++) starts[Slot(i, j, k)]++;
        }
        var sizes = starts;
#endif
        int sum = 0; for (int n = 0; n < Slots; n++) starts[n] = sum += sizes[n]; starts[Slots] = sum; if (lying.Length < sum) lying = new int[sum * 5 / 4];
        // Fill in the same order, without recomputing six cell coordinates per face.
        for (int f = 0; f < triangles.Length; f++)
        {
            var (x0, x1, y0, y1, z0, z1) = leatherCells[f];
            for (int i = x0; i <= x1; i++) for (int j = y0; j <= y1; j++) for (int k = z0; k <= z1; k++) lying[--starts[Slot(i, j, k)]] = f;
        }
    }
    /// <summary>All triangles that hair of this one can reach, whichever way it lies.</summary>
    private void Beside(int f, int[] stamp, List<int> beside, Vector3[]? of = null)
    {
        var at = of is null ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(x) : of; beside.Clear(); var (a, b, c) = faces[f]; Vector3 lo = Vector3.Min(at[a], Vector3.Min(at[b], at[c])) - new Vector3(Longest), hi = Vector3.Max(at[a], Vector3.Max(at[b], at[c])) + new Vector3(Longest); int mark = 2 * f + 2; stamp[f] = mark;
        for (int i = Of(lo.X); i <= Of(hi.X); i++) for (int j = Of(lo.Y); j <= Of(hi.Y); j++) for (int k = Of(lo.Z); k <= Of(hi.Z); k++) { int slot = Slot(i, j, k); for (int m = starts[slot]; m < starts[slot + 1]; m++) { int t = lying[m]; if (stamp[t] == mark) continue; stamp[t] = mark; beside.Add(t); } }
    }
    private readonly record struct FoldTriangle(Vector3 Origin, Vector3 Edge1, Vector3 Edge2);
#if WEB
    // The WEB group loop is serial. Many neighbouring tufts retrieve the same
    // triangle from the spatial hash. Cache its exact box for one picture only.
    private struct FoldBox { public Vector3 Low, High; public int Picture; }
    private FoldBox[] foldBoxes = [];
    private int[] foldStamp = [];
    private int foldStampPicture = -1;
#endif
    /// <summary>The triangles that stand in the box around the straight hairs of this one and rise above it.</summary>
    private void Before(int f, int[] stamp, List<int>? above, Vector3 lo, Vector3 hi,
        Vector3 p = default, Vector3 n = default, List<FoldTriangle>? obstacles = null)
    {
        var at = CollectionsMarshal.AsSpan(x);
        var all = CollectionsMarshal.AsSpan(faces);
        if (obstacles == null)
        {
            var (a, b, c) = all[f];
            p = at[a]; n = Sure(Vector3.Cross(at[b] - p, at[c] - p));
        }
        int mark = 2 * f + 1; stamp[f] = mark;
        int x1 = Of(hi.X), y0 = Of(lo.Y), y1 = Of(hi.Y), z0 = Of(lo.Z), z1 = Of(hi.Z);
        var offsets = starts; var items = lying;
        for (int i = Of(lo.X); i <= x1; i++)
        for (int j = y0; j <= y1; j++)
        for (int k = z0; k <= z1; k++)
        {
            int slot = Slot(i, j, k);
            for (int m = offsets[slot], end = offsets[slot + 1]; m < end; m++)
            {
                int t = items[m];
                if (stamp[t] == mark) continue;
                stamp[t] = mark;
                ref readonly var face = ref all[t];
                Vector3 low, top;
#if WEB
                if (obstacles != null)
                {
                    ref var box = ref foldBoxes[t];
                    if (box.Picture != hairPicture)
                    {
                        var a = at[face.A]; var b = at[face.B]; var c = at[face.C];
                        box.Low = Vector3.Min(a, Vector3.Min(b, c));
                        box.High = Vector3.Max(a, Vector3.Max(b, c));
                        box.Picture = hairPicture;
                    }
                    low = box.Low; top = box.High;
                }
                else
#endif
                {
                    var a = at[face.A]; var b = at[face.B]; var c = at[face.C];
                    low = Vector3.Min(a, Vector3.Min(b, c));
                    top = Vector3.Max(a, Vector3.Max(b, c));
                }
                // This rejects both grid neighbours and hash collisions before
                // the height tests, without changing candidate order.
                if (low.X > hi.X || top.X < lo.X || low.Y > hi.Y || top.Y < lo.Y || low.Z > hi.Z || top.Z < lo.Z) continue;
                var A = at[face.A]; var B = at[face.B]; var C = at[face.C];
                if (Vector3.Dot(A - p, n) < .0002f && Vector3.Dot(B - p, n) < .0002f && Vector3.Dot(C - p, n) < .0002f) continue;
                if (obstacles != null) obstacles.Add(new(A, B - A, C - A));
                else above!.Add(t);
            }
        }
    }
    // Same ray test as First. The rack only needs the nearest distance and
    // all hairs of a tuft reuse the same triangle origins and edges.
    private static float FoldHit(ReadOnlySpan<FoldTriangle> obstacles, Vector3 root, Vector3 tip)
    {
        float first = 1;
        var way = tip - root;
        foreach (ref readonly var triangle in obstacles)
        {
            var h = Vector3.Cross(way, triangle.Edge2);
            float det = Vector3.Dot(triangle.Edge1, h);
            if (MathF.Abs(det) < 1e-14f) continue;
            det = 1 / det;
            var s = root - triangle.Origin;
            float u = Vector3.Dot(s, h) * det;
            if (u < 0 || u > 1) continue;
            var r = Vector3.Cross(s, triangle.Edge1);
            float w = Vector3.Dot(way, r) * det;
            if (w < 0 || u + w > 1) continue;
            float far = Vector3.Dot(triangle.Edge2, r) * det;
            if (far > 0 && far < first) first = far;
        }
        return first;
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
    /// <summary>Makes the next picture of the hide beside the showing of this one. Whatever is cut or moved before it comes is seen by <see cref="Lies"/>, and then it is made anew.</summary>
    public void Prepare(string hash) { if (!fur || Stripped) return; if (soft.CellCount > 0 && (held.Count > 0 || stuck.Contains(true))) { soft.PrepareDrawing(); FollowPrepared(); } if (Lies) return; Mesh(hash); ready = true; }
    // Hide that lies as it lay needs nothing new, unless the eye has come so near that smaller movements show.
    // Along the middle of the belly and of the back the two halves of the hide are one: no rim shows there until one of them comes off.
    internal MeatSkin? Twin; internal Vector3 Across6; private bool shutWas;
    private bool Shut => Twin is { } t && t.faces.Count > 0 && t.Free * 20 < t.Points && !t.Holding;
    internal string Seam6() { var ys = border.SelectMany(e => new[] { e.A, e.B }).Distinct().Where(n => MathF.Abs(rest[n].Position.X) < .2f).Select(n => (rest[n].Position.Y - (float)MeatFlank.Core) * 1000).Order().ToArray(); return $"rim points {ys.Length}: {string.Join(" ", ys.Where((_, k) => k % Math.Max(1, ys.Length / 24) == 0).Select(y => y.ToString("F1")))}, shut {Shut}, middle {Across6}, twin {Twin is not null}"; }
    private bool OnMiddle(int n) => MathF.Abs(rest[n].Position.Y - (float)MeatFlank.Core) < .0001f;
    private bool Lies => (!off || pressAt == (soft.Pole?.BeltRevision ?? 0)) && lastPelt is not null && shutWas == Shut && coatOf == knitted && (!Combed || pulling == Holding && seenSinge.AsSpan().SequenceEqual(singe)) && Unseen > peltScale * .8f && pictured.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(x)) && loosened.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(stuck)) && (ready || !Lay || Array.TrueForAll(looks, l => l >= Turns));
    private bool ready; // made by Prepare for a picture that has not come yet
    public ForwardMesh[] Mesh(string hash)
    {
        if (Stripped) return [];
        if (fur && Lies) { if (!ready) turn++; ready = false; return lastPelt!; } ready = false;
        int count = x.Count;
#if WEB
        var normal=Zeroed(ref peltNormals,count);
#else
        var normal = new Vector3[count];
#endif
        foreach (var (a, b, c) in faces) { var n = Vector3.Cross(x[b] - x[a], x[c] - x[a]); normal[a] += n; normal[b] += n; normal[c] += n; }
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
            vec3 p = (vColor.rgb - 0.5) * 0.4;
            bool hair = vUv.x > 5.0, coat = hair || vUv.y > 1.5, down = !hair && vUv.y < 2.5;
            float tone = hair ? vUv.y : vUv.x, singed = 0.0;
            if (hair && tone > 4.4) { singed = floor((tone - 2.65) * 0.5); tone -= 2.0 * singed; singed /= 16.0; }
            bool deer = (hair || down) && tone > 1.5;
            if (deer) p = (vColor.rgb - 0.5) * vec3(1.388889, 0.5, 0.5) - vec3(0.25, 0.0, 0.0);
            vec3 n = normalize(vNormal), color = vec3(0.0);
            float pixel = max(length(dFdx(p)), length(dFdy(p)));
            // A short projected lock cannot resolve its light band.
            float tipPixel = length(vec2(dFdx(vUv.x), dFdy(vUv.x)));
            float strand = 0.5, line = 0.5, cloud = 0.5, web = 0.5;
            if (!hair) {
                if (down) {
                    // Underfur bends from cheek to flank. The two resolutions
                    // fade separately and neither needs a lookup at a distance.
                    vec3 grain = p;
                    if (deer) grain.z -= 0.18 * p.x + 0.44 * (p.x + 0.2) * (p.x + 0.2);
                    grain *= deer ? vec3(114.0, 508.0, 508.0) : (coat ? vec3(155.0, 1070.0, 1070.0) : vec3(30.0, 700.0, 700.0));
                    if (!coat || pixel < 0.00115) strand = fast(grain);
                    if (!coat || pixel < 0.00049) line = fast(grain * (deer ? 3.7 : 2.1) + (coat ? 7.0 + 0.87 * strand : 9.0));
                }
                if (!coat || (!down && vUv.y < 3.5)) {
                    cloud = fast(p * vec3(26.0, 42.0, 42.0) + 3.0);
                    web = fast(p * vec3(70.0, 180.0, 180.0) + 31.0);
                }
            }
            float loose = clamp(vUv.x, 0.0, 1.0);
            float dome = coat ? 0.0 : (0.00022 * strand + 0.00012 * line) * mix(1.0, 0.45, loose);
            // The broader locks also lift the normal, fading before they become subpixel.
            float tuft = (strand - 0.5) * clamp(1.52 - pixel * 1340.0, 0.0, 1.0);
            if (deer && down) dome = 0.011 * (tone - 2.9) + 0.00048 * tuft;
            vec3 wx = dFdx(vWorldPosition), wy = dFdy(vWorldPosition);
            float dx = dFdx(dome), dy = dFdy(dome);
            materialWorldNormal = n;
            if (!coat || (deer && down)) {
                vec3 r1 = cross(wy, n), r2 = cross(n, wx); float area = dot(wx, r1);
                float strength = coat ? 1.0 : 1.0 - smoothstep(0.30, 0.85, pixel * 900.0);
                vec3 lean = (dx * r1 + dy * r2) * strength * sign(area) / max(abs(area), 1e-14);
                materialWorldNormal = normalize(n - lean * min(1.0, (coat ? 0.18 : 0.60) / max(length(lean), 1e-5)));
            }
            if (!coat) {
                float thick = smoothstep(0.15, 0.75, 0.50 * cloud + 0.30 * web + 0.20 * strand);
                vec3 tight = mix(vec3(0.190, 0.050, 0.050), vec3(0.340, 0.285, 0.330), thick);
                vec3 free = mix(vec3(0.660, 0.540, 0.470), vec3(0.860, 0.800, 0.720), 0.25 * strand + 0.75 * cloud);
                free = mix(vec3(0.640, 0.300, 0.250), free, 0.35 + 0.65 * thick);
                color = mix(tight, free, loose);
                float left = clamp(vUv.y, 0.0, 1.0) * smoothstep(0.45, 0.75, 0.6 * cloud + 0.4 * strand);
                color = mix(color, vec3(0.230, 0.050, 0.035), 0.65 * left);
                color *= mix(0.86 + 0.28 * line, 0.95 + 0.10 * line, loose);
                materialRoughness = mix(0.27, 0.17, loose) + 0.10 * (cloud - 0.5);
            } else if (hair || down) {
                float nap = tuft + (line - 0.5) * clamp(1.84 - pixel * 3800.0, 0.0, 1.0);
                if (deer) {
                    // Pale markings change pigment, never the shape of the coat.
                    float base = clamp(tone - 2.9, 0.0, 1.0);
                    vec3 chestnut = vec3(0.169, 0.057, 0.024);
                    vec3 neck = vec3(0.125, 0.083, 0.058);
                    color = mix(vec3(0.014, 0.010, 0.009), neck, clamp(base * 2.32, 0.0, 1.0));
                    color = mix(color, chestnut, smoothstep(0.42, 0.76, base));
                    color *= 0.77 + 0.39 * base;
                    float pale = smoothstep(0.24, 0.82, vColor.a + 0.36 * nap);
                    color = mix(color, vec3(0.472, 0.391, 0.282) * (0.84 + 0.26 * base), pale);
                } else {
                    color = mix(vec3(0.078, 0.051, 0.035), vec3(0.306, 0.235, 0.181), max(0.0, tone));
                }
                if (hair) {
                    float t = vUv.x - 10.0;
                    float crest = max(0.0, 1.0 - abs(t - 0.63) * 3.1);
                    if (deer) color *= mix(0.53 + 0.94 * t + 0.22 * crest, 0.91, smoothstep(0.032, 0.101, tipPixel));
                    else color *= mix(0.77 + 0.56 * t + 0.13 * crest, 0.94, smoothstep(0.016, 0.090, tipPixel));
                } else {
                    color *= deer ? 0.90 + 0.53 * tuft + 0.24 * nap : 0.69 + 0.39 * nap;
                }
                if (tone < 0.0 && tone >= -1.0) color = mix(color, vec3(0.015, 0.009, 0.005), -tone);
                float soot = hair ? max(singed, clamp(-tone - 2.0, 0.0, 1.0)) : clamp((vUv.y - 2.0) * 2.5, 0.0, 1.0);
                if (soot > 0.0) {
                    float flecks = fast(p * vec3(86.0, 140.0, 96.0) + 6.0);
                    float ash = smoothstep(0.54, 0.81, 0.59 * flecks + 0.25 * line + 0.16 * strand);
                    vec3 burntNap = mix(vec3(0.014, 0.009, 0.006), vec3(0.105, 0.093, 0.077), ash);
                    color = mix(color, burntNap * (hair ? 1.28 : 0.72 + 0.53 * strand), smoothstep(0.0, 0.85, soot));
                }
                materialRoughness = (hair ? (deer ? 0.57 : 0.48) : 0.59) + 0.21 * soot;
            } else if (vUv.y > 3.5) {
                // Sample through the thickness as well as along the lip. Both
                // sides of the strip share rest coordinates but not this depth.
                float depth = vUv.y - 4.0;
                float lobe = fast(p * vec3(880.0, 295.0, 295.0) + vec3(5.0, 5.0 + 1.7 * depth, 5.0));
                float soft1 = fast(p * vec3(308.0, 112.0, 112.0) + 17.0);
                vec3 fat = mix(vec3(0.51, 0.39, 0.30), vec3(0.76, 0.69, 0.58), smoothstep(0.19, 0.82, lobe));
                vec3 leather = vec3(0.46, 0.317, 0.214) * (0.85 + 0.26 * soft1);
                float layer = smoothstep(0.24, 0.45, depth + 0.11 * (soft1 - 0.5));
                color = mix(leather, fat, layer);
                color *= 0.64 + 0.36 * smoothstep(0.0, 0.22, depth);
                color = mix(color, vec3(0.324, 0.146, 0.108), 0.54 * smoothstep(0.71, 1.0, depth));
                materialRoughness = 0.235 + 0.078 * lobe;
            } else {
                // Milk, cool film and a few faint vessels.
                float veinTint = 0.20, liningContrast = 2.8;
                float vein = max(0.0, 1.0 - abs(web - 0.47) * 26.0 - pixel * 1300.0) * smoothstep(0.54, 0.81, cloud);
                color = vec3(0.74, 0.63, 0.60) + vec3(0.17, -0.014, -0.13) * (liningContrast * (cloud - 0.5));
                color = mix(color, vec3(0.93, 0.87, 0.80), 0.73 * web * web);
                color = mix(color, vec3(0.520, 0.225, 0.210), veinTint * vein);
                // Fat in lobes, yellowish white, with thin pink seams between them.
                float lobe = 0.6 * fast(p * vec3(110.0, 150.0, 150.0) + 5.0) + 0.4 * fast(p * vec3(300.0, 340.0, 340.0) + 11.0), patch1 = smoothstep(0.30, 0.62, cloud);
                color = mix(color, mix(vec3(0.560, 0.400, 0.290), vec3(0.780, 0.660, 0.490), smoothstep(0.25, 0.60, lobe)), 0.35 + 0.55 * patch1); color *= 0.62 + 0.38 * smoothstep(0.20, 0.65, 0.5 * lobe + 0.5 * web);
                materialRoughness = 0.32 + 0.08 * cloud;
            }
            materialBaseColor = color / max(vColor.rgb, vec3(0.05));
        }
        """;
}
