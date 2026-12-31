using System.Diagnostics;
using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>Numerical checks of the moving meat. No GPU.</summary>
public static class SoftChecks
{
    public static bool Run(string? report, bool quick = false)
    {
        var text = new StringBuilder(); bool all = true; object gate = new();
        void Line(string s) { lock (gate) { Console.WriteLine(s); text.AppendLine(s); } }
        void Check(string name, bool ok, string detail) { lock (gate) all &= ok; Line($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); }

        // Independent of each other, so they run side by side. Times are measured alone afterwards.
        Parallel.Invoke(
        () => {
            // Alone in space: turning and travelling must survive the solver.
            var (_, _, soft) = Make(new(.10, .06, .06), .002, MeatShapes.Box(.048, .029, .029), gravity: false); soft.SetVelocity(p => new Vector3(.3f, .1f, 0) + Vector3.Cross(new(0, 0, 4), p)); var a = soft.Measure(); for (int n = 0; n < 60; n++) soft.Step(); var b = soft.Measure();
            float air = MathF.Exp(-.15f); Check("free flight, 1 s", (b.Momentum / air - a.Momentum).Length() < .02f * a.Momentum.Length() && (b.Spin / air - a.Spin).Length() < .1f * a.Spin.Length() && Math.Abs(b.Volume / a.Volume - 1) < .02, $"momentum kept {b.Momentum.Length() / air / a.Momentum.Length() * 100:F1} %, spin kept {b.Spin.Length() / air / a.Spin.Length() * 100:F1} %, volume {(b.Volume / a.Volume - 1) * 100:F2} %");
        },
        () => {
            // A brick sinks under its own weight by about density * g * height^2 / (2 E).
            var (_, _, soft) = Make(new(.10, .10, .10), .002, MeatShapes.Box(.047, .047, .047)); soft.BoardTop = -.047f; float tall = .094f, e = Young(soft), expected = 1060 * 9.81f * tall * tall / (2 * e); double whole = soft.Measure().Volume;
            for (int n = 0; n < 180; n++) soft.Step(); var s = soft.Measure(); float sunk = .047f - s.Highest;
            Check("brick under its own weight", sunk > expected * .5f && sunk < expected * 1.6f && s.Lowest > -.0475f && s.Fastest < .01f && Math.Abs(s.Volume / whole - 1) < .03, $"top sank {sunk * 1000:F2} mm (thin-column estimate {expected * 1000:F2}), volume {(s.Volume / whole - 1) * 100:F2} %, lowest point {(s.Lowest + .047f) * 1000:F2} mm from the board, fastest {s.Fastest * 1000:F1} mm/s"); if (s.Fastest > .01f) Line("     " + soft.Fastest());
        },
        () => {
            // Dropped from 15 cm.
            var (v, _, soft) = Haunch(); soft.BoardTop = Bottom(soft) - .15f; double whole = soft.Measure().Volume; double least = 1, most = 1; int inverted = 0; float deepest = 0;
            int thin = 0; for (int n = 0; n < 150; n++) { soft.Step(); var s = soft.Measure(); if (Math.Abs(s.Volume / whole - 1) > .03) thin++; least = Math.Min(least, s.Volume / whole); most = Math.Max(most, s.Volume / whole); inverted = Math.Max(inverted, s.Inverted); deepest = Math.Min(deepest, s.Lowest - soft.BoardTop); }
            var end = soft.Measure(); Check("dropped from 15 cm", inverted == 0 && least > .88 && most < 1.05 && thin <= 3 && end.Fastest < .05f && deepest > -.006f, $"volume between {least * 100:F1} and {most * 100:F1} %, off by over 3 % in {thin} of 150 frames, inverted cells {inverted}, deepest into the board {-deepest * 1000:F2} mm, fastest after 2.5 s {end.Fastest * 1000:F1} mm/s");
        },
        () => {
            // Slices from the end of a lump, then left alone. The blade works on the moving, sagging meat.
            var (v, _, soft) = Haunch(); soft.BoardTop = Bottom(soft); for (int n = 0; n < 60; n++) soft.Step(); double whole = soft.Measure().Volume; int inverted = 0; double worst = 0;
            for (int k = 0; k < 6; k++) { int tick = 0; Slice(soft, .085f - k * .0055f, .12f, () => { if (tick++ % 8 != 0) return; var s = soft.Measure(); inverted = Math.Max(inverted, s.Inverted); worst = Math.Max(worst, s.DeepestOverlap); }); for (int n = 0; n < 15; n++) soft.Step(); }
            int seen = soft.Pieces.Count; for (int n = 0; n < 180; n++) soft.Step(); var end = soft.Measure(); var counted = soft.Pieces.ToArray(); v.FindPieces(); var exact = v.Pieces.Values.Select(p => p.Grains).OrderDescending().ToArray();
            Check("six 5.5 mm slices", seen == 7 && counted.SequenceEqual(exact), $"lumps {seen}, counted by cells and by grains alike: {counted.SequenceEqual(exact)}, grains {string.Join("/", exact.Take(8))}");
            var old = soft.SurfacePoints(); float jump = 0; var most99 = new List<float>(); for (int k = 0; k < 60; k++) { soft.Step(); var now = soft.SurfacePoints(); var d = now.Zip(old, Vector3.Distance).Order().ToArray(); jump = Math.Max(jump, d[^1]); most99.Add(d[(int)(d.Length * .99)]); old = now; } var deep = soft.Overlaps(); var folds = soft.Overlaps(folds: true);
            Check("slices after 3 s", inverted == 0 && end.Inverted == 0 && deep[^1] < .0025f && end.Lowest > soft.BoardTop - .002f && end.Fastest < .1f && Math.Abs(end.Volume / whole - 1) < .04, $"inverted {end.Inverted} (worst {inverted}), overlap between lumps {deep[^1] * 1000:F2} mm, inside folds of one lump {folds.DefaultIfEmpty().Last() * 1000:F2} mm (worst of both while cutting {worst * 1000:F2}), lowest {(end.Lowest - soft.BoardTop) * 1000:F2} mm, fastest {end.Fastest * 1000:F1} mm/s, volume {(end.Volume / whole - 1) * 100:F2} %. In the next second 99 % of the surface moves at most {most99.Max() * 1000:F2} mm per frame, the worst point {jump * 1000:F2} mm; 99 % of touching pairs overlap less than {deep[(int)(deep.Length * .99)] * 1000:F2} mm");
            float highest = 0; int fallen = 0; foreach (var piece in Enumerable.Range(0, v.Piece.Length).Where(i => v.Piece[i] >= 0).GroupBy(soft.PieceOf).OrderByDescending(g => g.Count()).Skip(1)) { float top = piece.Max(i => soft.At(i).Y) - soft.BoardTop; highest = Math.Max(highest, top); if (top < .06f) fallen++; }
            Check("slices bend and fall", fallen >= 4, $"{fallen} of 6 slices no longer stand (top below 60 mm), tallest {highest * 1000:F0} mm");
        },
        () => {
            // The blade path is flat in the world, whatever shape the meat has at that moment.
            var (v, s, soft) = Haunch(); soft.BoardTop = Bottom(soft); for (int n = 0; n < 40; n++) soft.Step(); Vector3 at = new(.01f, .1f, 0), along = Vector3.Normalize(new(-.5f, -1, 0)), depth = new(.02f, 0, .14f); var normal = Vector3.Normalize(Vector3.Cross(along, depth));
            for (int n = 0; n < 60; n++) { var next = at + along * .004f; soft.Slice(at - depth, at + depth); at = next; } soft.Slice(at - depth, at + depth);
            soft.PrepareDrawing(); float off = 0; int total = 0, far = 0; foreach (var patch in s.Patches.Values) foreach (var c in patch.Vertices) if (c.IsCut) { var hook = soft.Attach(c); if (hook.Cell < 0) continue; float d = MathF.Abs(Vector3.Dot(soft.Deform(hook, c.Normal).Position - at, normal)); off = Math.Max(off, d); total++; if (d > .0001f) far++; }
            Check("flat cut through sagging meat", soft.Pieces.Count == 2 && far <= total / 200 && off < .0005f, $"lumps {soft.Pieces.Count}, points off the blade plane by over 0.1 mm: {far} of {total}, worst {off * 1000:F3} mm");
        },
        () => {
            // Lifted by a pinch at one end.
            var (v, s, soft) = Haunch(); soft.BoardTop = Bottom(soft); var c = s.Patches.Values.SelectMany(p => p.Vertices).MaxBy(p => p.Position.X); bool held = soft.Grab(c.Position, c.Anchor); var start = soft.Hand; for (int n = 0; n < 240; n++) { soft.MoveHand(start + new Vector3(0, Math.Min(n * .0025f, .3f), 0)); soft.Step(); }
            var up = soft.Measure(); soft.Release(); for (int n = 0; n < 180; n++) soft.Step(); var down = soft.Measure();
            Check("lifted by one end, then dropped", held && up.Inverted == 0 && up.Centre.Y > .03f && down.Inverted == 0 && down.Fastest < .1f && down.Lowest > soft.TableTop - .002f, $"centre rose to {up.Centre.Y * 1000:F0} mm, height while hanging {(up.Highest - up.Lowest) * 1000:F0} mm, after dropping fastest {down.Fastest * 1000:F1} mm/s, inverted {up.Inverted}/{down.Inverted}");
        },
        () => {
            // A pile comes to rest and stops costing time, but wakes when its support leaves or something lands on it.
            var (v, s, soft) = Haunch(); soft.BoardTop = Bottom(soft); soft.TableTop = soft.BoardTop - .025f; for (int n = 0; n < 60; n++) soft.Step(); for (int k = 0; k < 6; k++) { Slice(soft, .085f - k * .0055f, .12f); for (int n = 0; n < 15; n++) soft.Step(); }
            int slept = -1; for (int n = 0; n < 480 && slept < 0; n++) { soft.Step(); if (soft.AsleepCells == soft.CellCount) slept = n; } int first = soft.AsleepCells, cells = soft.CellCount; var still = soft.SurfacePoints(); for (int n = 0; n < 60; n++) soft.Step(); float crept = soft.SurfacePoints().Zip(still, Vector3.Distance).Max();
            var c = s.Patches.Values.SelectMany(p => p.Vertices).MinBy(p => p.Position.X); int slices = cells - Enumerable.Range(0, v.Piece.Length).Where(i => v.Inside[i] && soft.PieceOf(i) == soft.PieceOf(c.Anchor)).Select(soft.CellOf).Distinct().Count();
            bool held = soft.Grab(soft.At(c.Anchor), c.Anchor); var start = soft.Hand; int floating = 0, woken = 0; for (int n = 0; n < 200; n++) { soft.MoveHand(start + new Vector3(Math.Min(n * .0004f, .06f), Math.Min(n * .0025f, .3f), 0)); soft.Step(); woken = Math.Max(woken, slices - soft.AsleepCells); if (n % 20 == 19) floating = Math.Max(floating, n > 150 ? soft.Floating() : 0); }
            int before = soft.AsleepCells; soft.Release(); int least = before; for (int n = 0; n < 60; n++) { soft.Step(); least = Math.Min(least, soft.AsleepCells); } for (int n = 0; n < 240; n++) soft.Step(); int after = soft.AsleepCells; var end = soft.Measure();
            Check("rest and wake", slept >= 0 && crept == 0 && held && woken > 0 && floating == 0 && soft.Floating() == 0 && (before == 0 || least < before) && end.Inverted == 0, $"asleep {first} of {cells} cells after {slept / 60f:F1} s, then crept {crept * 1000:F3} mm in 1 s; lifting the lump woke {woken} of {slices} slice cells, lumps left in the air {floating}; dropping it back: asleep {before} -> {least} -> {after}, in the air {soft.Floating()}, inverted {end.Inverted}");
        });
        if (!quick) Timing(Line); if (report is not null) File.WriteAllText(report, text.ToString()); return all;
    }


    private static float Young(MeatSoft s) { float l = s.Bulk, m = s.Shear; return m * (3 * l + 2 * m) / (l + m); }
    internal static float Bottom(MeatSoft s) => s.Measure().Lowest;
    private static (MeatVolume, MeatSurface, MeatSoft) Haunch() => Make(MeatShapes.Size, .002, MeatShapes.Haunch);
    private static (MeatVolume, MeatSurface, MeatSoft) Make(P3 size, double h, Func<P3, double> f, bool gravity = true) { var (v, s) = MeatChecks.Make(size, h, f); return (v, s, new MeatSoft(v, s) { Gravity = gravity ? new(0, -9.81f, 0) : default, TableTop = gravity ? -.30f : float.NegativeInfinity }); }

    /// <summary>One downward stroke at a place along the lump, a few millimetres per step, with the meat moving meanwhile.</summary>
    internal static void Slice(MeatSoft soft, float place, float lean, Action? each = null, bool wedge = true, bool move = true)
    {
        Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(lean, -1, 0)), at = new Vector3(place, soft.BoardTop + .115f, 0) - new Vector3(lean * .06f, 0, 0), stop = at + travel * .122f; soft.LiftBlade();
        for (; at.Y > stop.Y; at += travel * .003f) { soft.Slice(at - half, at + half); soft.Knife = wedge ? new(at - half, at + half, travel) : null; if (move) soft.Step(); each?.Invoke(); }
        soft.LiftBlade();
    }

    private static void Timing(Action<string> line)
    {
        foreach (int slices in new[] { 0, 1, 8 })
        {
            var (_, _, soft) = Haunch(); soft.BoardTop = Bottom(soft); for (int k = 0; k < slices; k++) Slice(soft, .085f - k * .0055f, .12f); for (int n = 0; n < 30; n++) soft.Step();
            long find = 0, solve = 0; var time = new List<double>(); for (int n = 0; n < 150; n++) { long t = Stopwatch.GetTimestamp(); soft.Step(); time.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); find += soft.SearchTime; solve += soft.CellTime; } time.Sort();
            line($"time  {slices} slices: {soft.CellCount} cells, {soft.NodeCount} corners, {soft.SampleCount} contact points, {soft.PairCount} touching pairs. one step median {time[75]:F2}, p95 {time[142]:F2}, worst {time[^1]:F2} ms (mean: search {find * 1000.0 / Stopwatch.Frequency / 150:F2}, cells {solve * 1000.0 / Stopwatch.Frequency / 150:F2})");
        }
        {
            var (_, _, soft) = Haunch(); soft.BoardTop = Bottom(soft); var time = new List<double>(); Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0));
            for (int k = 0; k < 5; k++) { Vector3 at = new(.08f - k * .02f, soft.BoardTop + .115f, 0); soft.LiftBlade(); for (int n = 0; n < 40; n++) { long t = Stopwatch.GetTimestamp(); soft.Slice(at - half, at + half); time.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); at += travel * .003f; soft.Step(); } } time.Sort();
            line($"time  cutting, faces included: median {time[100]:F2}, p95 {time[190]:F2}, worst {time[^1]:F2} ms");
        }
    }
}
