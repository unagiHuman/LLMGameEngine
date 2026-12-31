using System.Diagnostics;
using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>Checks of the leg: bone stays bone, the blade stops at it, seams open by hand, and the meat comes off. No GPU.</summary>
public static class LegChecks
{
    /// <param name="only">Parts to run, as digits; all when null. The parts do not depend on each other.</param>
    public static bool Run(string? report, string? only = null)
    {
        var text = new StringBuilder(); bool all = true; void Check(string name, bool ok, string detail) { all &= ok; string s = $"{(ok ? "ok  " : "FAIL")} {name}: {detail}"; Console.WriteLine(s); text.AppendLine(s); }
        if (only?.Contains('1') != false)
        {
            var (v, s, soft) = Leg(); double whole = MeatChecks.Measure(s, 0, _ => 0).Volume; int open = MeatChecks.Measure(s, 0, _ => 0).Open; var kinds = Enumerable.Range(1, 6).Select(n => v.Kind!.Count(k => k == n)).ToArray(); int bone = v.Kind!.Count(k => k == MeatLeg.Bone);
            Check("one leg", soft.Pieces.Count == 1 && open == 0 && kinds.All(k => k > 5000) && bone > 10000, $"{soft.Pieces.Count} lump, open edges {open}, {whole * 1e6:F0} cm3, muscles {string.Join(" ", kinds.Select(k => $"{k * 8.48e-3:F0}"))} g, bone {bone * 8e-3 * 1.8:F0} g");
            var step = new List<double>(); for (int n = 0; n < 240; n++) { long t = Stopwatch.GetTimestamp(); soft.Step(); step.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } var m = soft.Measure(); float bent = Bent(v, soft); Check("rests on the board", m.Inverted == 0 && m.Fastest < .05f && m.Lowest > soft.BoardTop - .004f && bent < 1e-4f, $"fastest {m.Fastest * 1000:F1} mm/s, lowest point {(m.Lowest - soft.BoardTop) * 1000:F1} mm, bone bent {bent * 1e6:F0} um, sleeping {soft.AsleepCells} of {soft.CellCount} cells, inverted {m.Inverted}");
            step.Sort(); Console.WriteLine($"time one step: median {step[120]:F2}, p95 {step[228]:F2} ms");
        }
        if (only?.Contains('2') != false)
        {
            var (v, s, soft) = Leg(); for (int n = 0; n < 40; n++) soft.Step(); // straight down in the middle of the thigh, the tip first
            var cutting = new List<double>(); Blade(soft, new(.03f, 0, -.11f), new(.03f, 0, .11f), 60, cutting, moves: false); int cutBone = 0; for (int i = 0; i < v.Inside.Length; i++) if (v.IsBone(i)) for (int axis = 0; axis < 3; axis++) if (v.IsBone(i + v.Step(axis)) && !v.Linked(i, axis)) cutBone++;
            float under = 9; for (int i = 0; i < v.Inside.Length; i++) if (v.Inside[i]) for (int axis = 0; axis < 3; axis++) { int j = i + v.Step(axis); if (v.Inside[j] && !v.Linked(i, axis) && !v.IsBone(i) && !v.IsBone(j)) { var p = soft.Bone.ToUncut(soft.At(i)); if (Math.Abs(p.Z + .011) < .006 && Math.Abs(p.X - .03) < .02) under = Math.Min(under, (float)p.Y); } }
            Check("the blade stops at the bone", cutBone == 0 && soft.Pieces.Count == 1 && v.CutLinks > 2000 && under > .005f, $"{v.CutLinks} links cut, {cutBone} in bone, {soft.Pieces.Count} lump, below the bone the lowest cut lies at {under * 1000:F0} mm"); cutting.Sort(); Console.WriteLine($"time one move of the blade: median {cutting[cutting.Count / 2]:F1}, p95 {cutting[cutting.Count * 95 / 100]:F1} ms");
        }
        if (only?.Contains('3') != false)
        {
            var (v, s, soft) = Leg(); for (int n = 0; n < 40; n++) soft.Step(); int grain = Skin(v, s, 2, new(-.02f, .05f, .02f)); var at = soft.At(grain); bool held = soft.Grab(at, grain); var start = soft.Hand; int parted = 0; float bone = 0; Vector3 hip0 = soft.Bone.ToWorld(new(.15f, 0, -.01f)), hock0 = soft.Bone.ToWorld(new(-.17f, 0, 0)); var parts = new List<double>(); var way = new List<string>();
            for (int n = 0; n < 200; n++) { soft.MoveHand(start + new Vector3(0, .13f * Math.Min(1, n / 140f), .06f * Math.Min(1, n / 140f))); soft.Step(); long t = Stopwatch.GetTimestamp(); int now = soft.Part(); if (now > 0) { parts.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); parted += now; } bone = Math.Max(bone, Math.Max(Vector3.Distance(hip0, soft.Bone.ToWorld(new(.15f, 0, -.01f))), Vector3.Distance(hock0, soft.Bone.ToWorld(new(-.17f, 0, 0))))); // its two ends; its centre of mass is reckoned anew as meat leaves it
                if (n % 25 == 0) way.Add($"{parted}"); }
            var m = soft.Measure(); var seams = Links(v); Check("drawn up by hand, a muscle parts along its seams", held && soft.Holding && parted > 1500 && seams.Wrong == 0 && m.Inverted < 5 && bone < .001f, $"{parted} links parted ({string.Join(" ", way)}), {seams.Wrong} of them inside a muscle, bone moved {bone * 1000:F1} mm, still held {soft.Holding}, inverted {m.Inverted}, lumps {soft.Pieces.Count}"); if (parts.Count > 0) { parts.Sort(); Console.WriteLine($"time opening a seam: {parts.Count} times, median {parts[parts.Count / 2]:F1}, worst {parts[^1]:F1} ms"); }
            soft.Release(); for (int n = 0; n < 400; n++) { soft.Step(); } m = soft.Measure(); Check("let go, it falls back and lies still", m.Fastest < .1f && m.Inverted == 0, $"fastest {m.Fastest * 1000:F1} mm/s, inverted {m.Inverted}, bone bent {Bent(v, soft) * 1e6:F0} um");
        }
        if (only?.Contains('4') != false)
        {
            var (v, s, soft) = Leg(); for (int n = 0; n < 40; n++) soft.Step(); int grain = Skin(v, s, MeatLeg.Bone, new(-.18f, .012f, 0)); bool held = soft.Grab(soft.At(grain), grain); var start = soft.Hand; float low = soft.Measure().Lowest;
            for (int n = 0; n < 150; n++) { soft.MoveHand(start + new Vector3(0, .18f * Math.Min(1, n / 90f), 0)); soft.Step(); soft.Part(); } var m = soft.Measure(); float bent = Bent(v, soft); Check("lifted by the shank the whole leg follows", held && soft.Pieces.Count == 1 && soft.At(grain).Y > start.Y + .10f && bent < 1e-4f && m.Inverted == 0, $"the shank rose {(soft.At(grain).Y - start.Y) * 1000:F0} mm, bone bent {bent * 1e6:F0} um, {soft.Pieces.Count} lump, inverted {m.Inverted}");
        }
        if (only?.Contains('5') != false)
        {
            // The knuckle, taken off as a hunter does: along the seam, then the point of the knife along the bone.
            var (v, s, soft) = Leg(); for (int n = 0; n < 40; n++) soft.Step(); int strokes = Debone(soft, v); var counts = Counts(v, soft); int loose = v.Kind!.Where((k, i) => v.Inside[i] && k != MeatLeg.Bone && soft.PieceOf(i) != counts.Bone).Count(), meat = v.Kind!.Where((k, i) => v.Inside[i] && k != MeatLeg.Bone).Count();
            var m = soft.Measure(); s.Update(); int open = 0; foreach (int p in s.Patches.Keys.Select(k => k.Piece).Distinct()) open += MeatChecks.Measure(s, p, _ => 0).Open; Check("the cut leg has no holes in its surface", open == 0, $"open edges {open} on {soft.Pieces.Count} lumps"); Check("boned out", loose > .85 * meat, $"{strokes} strokes, {soft.Pieces.Count} lumps, {loose * 100.0 / meat:F0} % of the meat is off the bone, inverted {m.Inverted}");
        }
        foreach (var (digit, kind, near, way) in Pulls) if (only?.Contains(digit) != false) { var (v, s, soft) = Leg(); Settle(soft, 40); Pull(v, s, soft, kind, near, way, "whole by hand"); }
        if (only?.Contains('d') != false) { var (v, s, soft) = Leg(); Settle(soft, 40); Roll(soft, v); Pull(v, s, soft, 3, new(.03f, -.05f, .03f), new(0, .18f, .08f), "from the leg turned over"); }
        if (only?.Contains('e') != false)
        {
            // A muscle cut across down to the bone still hangs together beside it. Drawn at one end, it rips on from the cut: that half comes, and nothing is drawn out like dough.
            var (v, s, soft) = Leg(); Settle(soft, 40); Blade(soft, new(.03f, 0, -.11f), new(.03f, 0, .11f), 60); Settle(soft, 40); s.Update(); Pull(v, s, soft, 2, new(-.03f, .06f, .02f), new(-.04f, .18f, .06f), "after a cut across", .3, 1500);
        }
        if (only?.Contains('f') != false)
        {
            // One after the other until the bone is bare.
            var (v, s, soft) = Leg(); Settle(soft, 40); foreach (var (kind, near, way) in new[] { (4, new Vector3(.01f, .03f, .07f), new Vector3(0, .08f, .20f)), (1, new(.03f, .04f, -.05f), new(0, .10f, -.20f)), (2, new(.02f, .06f, .02f), new(.05f, .18f, .16f)), (5, new(.14f, .04f, -.01f), new(.14f, .14f, 0)), (3, new(.03f, -.02f, .05f), new(0, .06f, .22f)), (6, new(-.09f, .03f, 0), new(-.02f, .14f, .16f)) })
            { s.Update(); Pull(v, s, soft, kind, near, way, "in turn"); soft.Release(); Settle(soft, 60); }
            Check("the bone is bare", OffBone(soft, v) > .97f, $"{OffBone(soft, v) * 100:F1} % of the meat is off, {soft.Pieces.Count} lumps");
        }
        void Settle(MeatSoft soft, int steps) { for (int n = 0; n < steps; n++) { soft.Step(); soft.Part(); } }
        // Taken anywhere along it, drawn away from the leg.
        void Pull(MeatVolume v, MeatSurface s, MeatSoft soft, int kind, Vector3 near, Vector3 way, string how, double share = .9, int torn = 0)
        {
            int grain = Skin(v, s, kind, near); var own = Muscle(v, grain); bool held = soft.Grab(soft.At(grain), grain); var start = soft.Hand; int free = -1, inverted = 0; float worst = 0; int core = BoneGrain(v); var bone = soft.At(core); var road = new StringBuilder(); var time = new List<double>(); int wrong0 = Links(v).Wrong;
            for (int n = 0; n < 300 && free < 0; n++)
            {
                soft.MoveHand(start + way * Math.Min(1, n / 200f)); long t = Stopwatch.GetTimestamp(); soft.Step(); soft.Part(); time.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); if (n % 10 != 0) continue; worst = Math.Max(worst, Stretch(v, soft, own)); inverted = Math.Max(inverted, soft.Measure().Inverted); if (n % 30 == 0) road.Append($" {v.CutLinks}/{Stretch(v, soft, own):F2}");
                int piece = soft.PieceOf(grain); if (piece != soft.PieceOf(core) && own.Count(i => soft.PieceOf(i) == piece) > share * own.Length) free = n;
            }
            int mine = soft.PieceOf(grain), lump = Enumerable.Range(0, v.Inside.Length).Count(i => v.Inside[i] && soft.PieceOf(i) == mine), wrong = Links(v).Wrong - wrong0; time.Sort();
            Check($"{MeatLeg.Names[kind]} drawn off {how}", held && free >= 0 && wrong <= torn && worst < 1.6f && Vector3.Distance(bone, soft.At(core)) < .001f && lump < own.Length * 1.1 && inverted < 5, $"off after {(free < 0 ? "never" : $"{free / 60f:F1} s")}, lump {lump} of its {own.Length} grains, longest stretch {worst:F2}, inside muscles {wrong} links, bone moved {Vector3.Distance(bone, soft.At(core)) * 1000:F1} mm, inverted {inverted}; links/stretch{road}; step median {time[time.Count / 2]:F1}, p95 {time[time.Count * 95 / 100]:F1} ms");
        }
        if (only?.Contains('a') != false)
        {
            // Laid beside the leg on its narrow side, the knuckle falls over and stays; it does not roll off the board.
            var (v, s, soft) = Leg(); soft.BoardHalf = new(.27f, .25f); for (int n = 0; n < 40; n++) soft.Step(); int grain = Skin(v, s, 1, new(.03f, .04f, -.05f)); soft.Grab(soft.At(grain), grain); var from = soft.Hand; var own = Enumerable.Range(0, v.Inside.Length).Where(i => v.Inside[i] && v.Kind![i] == 1 && i % 5 == 0).ToArray(); Vector3 was = default;
            foreach (var by in new Vector3[] { new(0, .05f, -.06f), new(.03f, -.005f, -.10f) }) { for (int n = 1; n <= 110; n++) { float t = n / 110f; soft.MoveHand(from + Vector3.Lerp(was, by, t * t * (3 - 2 * t))); soft.Step(); soft.Part(); } was = by; }
            var laid = Middle(); soft.Release(); for (int n = 0; n < 90; n++) soft.Step(); var fell = Middle(); for (int n = 0; n < 60; n++) soft.Step(); var rests = Middle(); Check("laid down it falls over and stays", Vector3.Distance(laid, fell) < .08f && Vector3.Distance(fell, rests) < .002f && rests.Y > soft.BoardTop, $"went {Vector3.Distance(laid, fell) * 1000:F0} mm in 1.5 s, then {Vector3.Distance(fell, rests) * 1000:F1} mm in one more, middle {(rests.Y - soft.BoardTop) * 1000:F0} mm above the board");
            Vector3 Middle() { Vector3 m = default; int c = 0; foreach (int i in own) if (v.Inside[i]) { m += soft.At(i); c++; } return m / c; }
        }
        if (report is not null) File.WriteAllText(report, text.ToString()); return all;
    }

    /// <summary>Which muscle, where it is taken, and where the hand goes.</summary>
    private static readonly (char Digit, int Kind, Vector3 Near, Vector3 Way)[] Pulls = [('6', 4, new(.01f, .03f, .07f), new(0, .08f, .20f)), ('7', 4, new(.10f, .02f, .09f), new(-.04f, .08f, .20f)), ('8', 2, new(.02f, .06f, .02f), new(0, .20f, .06f)), ('9', 1, new(.03f, .04f, -.05f), new(0, .10f, -.20f)), ('b', 5, new(.14f, .05f, -.01f), new(.12f, .16f, 0)), ('c', 6, new(-.09f, .03f, .01f), new(-.02f, .16f, .10f))];
    /// <summary>The 99th percentile of how much longer 12 mm have become inside a muscle, along any axis of the lattice.</summary>
    private static float Stretch(MeatVolume v, MeatSoft soft, int[] own)
    {
        var all = new List<float>(); for (int n = 0; n < own.Length; n += 11) for (int axis = 0; axis < 3; axis++) { int i = own[n], j = i + 6 * v.Step(axis); if (!v.Inside[i] || j >= v.Inside.Length || !v.Inside[j] || v.Kind![j] != v.Kind[i] || soft.PieceOf(i) != soft.PieceOf(j)) continue; all.Add(Vector3.Distance(soft.At(i), soft.At(j)) / .012f); } all.Sort(); return all.Count == 0 ? 0 : all[all.Count * 99 / 100];
    }

    /// <summary>Strokes along the bone from above, close beside it on both sides, and across; then the leg is rolled over and the same is done to what lies up now, as long as meat clings to the bone.</summary>
    internal static int Debone(MeatSoft soft, MeatVolume v)
    {
        int strokes = 0; for (int side = 0; side < 5; side++)
        {
            foreach (var way in Ways) { Trace(soft, way, way.Length == 2 ? 45 : 90); strokes++; for (int n = 0; n < 5; n++) soft.Step(); }
            float off = OffBone(soft, v); Console.WriteLine($"      side {side + 1}, bone's top {Vector3.Transform(Vector3.UnitY, soft.Bone.Pose.Turn)}: {string.Join(" ", soft.Pieces)} grains, {off * 100:F0} % off the bone"); if (off > .95f || side == 4) break;
            Roll(soft, v);
        }
        return strokes;
    }
    /// <summary>All grains of one muscle that hang together with this one.</summary>
    private static int[] Muscle(MeatVolume v, int from)
    {
        var seen = new HashSet<int> { from }; var todo = new Queue<int>([from]); while (todo.TryDequeue(out int i)) for (int axis = 0; axis < 3; axis++) { int s = v.Step(axis); if (v.Inside[i + s] && v.Linked(i, axis) && v.Kind![i + s] == v.Kind[from] && seen.Add(i + s)) todo.Enqueue(i + s); if (v.Inside[i - s] && v.Linked(i - s, axis) && v.Kind![i - s] == v.Kind[from] && seen.Add(i - s)) todo.Enqueue(i - s); }
        return [.. seen];
    }
    internal static void Roll(MeatSoft soft, MeatVolume v)
    {
        if (!soft.GrabMiddle(BoneGrain(v))) throw new InvalidOperationException("no leg"); var start = soft.Hand; for (int n = 0; n <= HeatChecks.Turning; n++) { var (to, turn) = HeatChecks.TurnAt(n, start, Vector3.UnitX); soft.MoveHand(to); soft.TurnHand(turn); soft.Step(); } soft.Release(); for (int n = 0; n < 60; n++) soft.Step();
    }
    internal static int BoneGrain(MeatVolume v) => Enumerable.Range(0, v.Inside.Length).First(i => v.Inside[i] && v.IsBone(i) && v.Position(i % v.Nx, 0, 0).X > 0);
    /// <summary>The share of the meat that no longer hangs on the bone.</summary>
    internal static float OffBone(MeatSoft soft, MeatVolume v) { int bone = soft.PieceOf(BoneGrain(v)), all = 0, off = 0; for (int i = 0; i < v.Inside.Length; i++) if (v.Inside[i] && !v.IsBone(i)) { all++; if (soft.PieceOf(i) != bone) off++; } return off / (float)all; }

    /// <summary>Where a knife goes that keeps close to the bone, in the uncut shape: before it, behind it, and over it. x and z.</summary>
    internal static readonly Vector2[][] Ways =
    [
        [new(-.200f, -.017f), new(-.105f, -.018f), new(-.085f, -.038f), new(-.045f, -.039f), new(-.028f, -.027f), new(.140f, -.025f), new(.152f, -.025f), new(.200f, -.025f)],
        [new(-.200f, .018f), new(-.105f, .011f), new(-.085f, .023f), new(-.045f, .024f), new(-.028f, .004f), new(.140f, .006f), new(.150f, .023f), new(.200f, .025f)],
        [new(-.200f, -.006f), new(-.100f, -.010f), new(-.065f, -.018f), new(-.020f, -.018f), new(.200f, -.012f)], [new(-.200f, .006f), new(-.100f, .003f), new(-.065f, .004f), new(-.020f, -.005f), new(.200f, .002f)],
        [new(-.092f, -.075f), new(-.092f, .075f)], [new(.138f, -.095f), new(.138f, .095f)] // across, above the knee and below the hip
    ];
    /// <summary>A knife held upright, its point down to the board, drawn along a way that is given in the uncut shape.</summary>
    internal static void Trace(MeatSoft soft, Vector2[] way, int steps, Action? each = null, bool moves = true)
    {
        const float Middle = -.010f; var turn = soft.Bone.Pose.Turn; var across = Vector3.Normalize(Vector3.Cross(Vector3.Transform(Vector3.UnitX, turn) with { Y = 0 }, Vector3.UnitY)); // level, whichever side of the leg lies up
        soft.LiftBlade(); Vector3 up = new(0, soft.BoardTop + .16f, 0), down = new(0, soft.BoardTop - .01f, 0); var last = At(0); for (int n = 0; n <= steps; n++)
        {
            var p = At(n / (float)steps); soft.Slice(p + up, p + down); float end = Math.Min(1, soft.ToBone(p + up, p + down)); if (p != last) soft.Knife = new(p + up, p + up + (down - up) * end, Vector3.Normalize(p - last)); last = p; if (moves) soft.Step(); each?.Invoke();
        }
        soft.LiftBlade();
        Vector3 At(float t) { float far = t * (way.Length - 1); int k = Math.Min((int)far, way.Length - 2); var q = Vector2.Lerp(way[k], way[k + 1], far - k); return soft.Bone.ToWorld(new Vector3(q.X, 0, Middle)) with { Y = 0 } + across * (q.Y - Middle); }
    }
    internal static void Blade(MeatSoft soft, Vector3 from, Vector3 to, int steps, List<double>? time = null, bool moves = true)
    {
        soft.LiftBlade(); Vector3 up = new(0, soft.BoardTop + .16f, 0), down = new(0, soft.BoardTop - .01f, 0), way = Vector3.Normalize((to - from) with { Y = 0 });
        for (int n = 0; n <= steps; n++) { var p = Vector3.Lerp(from, to, n / (float)steps) with { Y = 0 }; long t = Stopwatch.GetTimestamp(); soft.Slice(p + up, p + down); time?.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); if (!moves) continue; soft.Knife = new(p + up, p + down, way); soft.Step(); } soft.LiftBlade();
    }
    internal static (MeatVolume, MeatSurface, MeatSoft) Leg() { var (v, s) = MeatChecks.MakeLeg(.002); var soft = new MeatSoft(v, s); soft.BoardTop = s.Patches.Values.SelectMany(p => p.Vertices).Min(p => p.Position.Y); soft.TableTop = soft.BoardTop - .025f; return (v, s, soft); }
    /// <summary>The surface grain of a kind nearest to a place in the uncut shape.</summary>
    internal static int Skin(MeatVolume v, MeatSurface s, int kind, Vector3 near) => s.Patches.Values.SelectMany(p => p.Vertices).Where(p => v.Inside[p.Anchor] && v.Kind![p.Anchor] == kind).MinBy(p => Vector3.DistanceSquared(p.Position, near)).Anchor;
    private static (int Bone, int Lumps) Counts(MeatVolume v, MeatSoft soft) { int bone = Enumerable.Range(0, v.Inside.Length).First(i => v.Inside[i] && v.IsBone(i)); return (soft.PieceOf(bone), soft.Pieces.Count); }
    private static (int Seam, int Wrong) Links(MeatVolume v) { int seam = 0, wrong = 0; for (int i = 0; i < v.Inside.Length; i++) if (v.Inside[i]) for (int axis = 0; axis < 3; axis++) { int j = i + v.Step(axis); if (v.Inside[j] && !v.Linked(i, axis)) if (v.Kind![i] == v.Kind[j]) wrong++; else seam++; } return (seam, wrong); }
    /// <summary>How far the bone's grains lie from where a stiff bone would have them.</summary>
    private static float Bent(MeatVolume v, MeatSoft soft) { float most = 0; for (int i = 0; i < v.Inside.Length; i += 7) if (v.Inside[i] && v.IsBone(i)) most = Math.Max(most, Vector3.Distance(soft.At(i), soft.Bone.ToWorld(v.Position(i % v.Nx, i / v.Nx % v.Ny, i / (v.Nx * v.Ny)).ToVector3()))); return most; }
}
