using System.Diagnostics;
using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>Numerical checks of the volume, the cuts and the derived surface. No GPU.</summary>
public static class MeatChecks
{
    internal sealed record Shape(int Open, double Volume, double WorstOff, double RimGap);

    public static bool Run(string? report)
    {
        var text = new StringBuilder(); bool all = true;
        void Line(string s) { Console.WriteLine(s); text.AppendLine(s); }
        void Check(string name, bool ok, string detail) { all &= ok; Line($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); }
        const double h = .002;

        {
            var (v, s) = Make(new(.06, .06, .06), h, MeatShapes.Sphere(.027)); var m = Measure(s, 0, p => Math.Abs(p.Length - .027));
            double exact = 4 / 3.0 * Math.PI * Math.Pow(.027, 3);
            Check("uncut sphere", m.Open == 0 && Math.Abs(m.Volume / exact - 1) < .01, $"open edges {m.Open}, volume error {(m.Volume / exact - 1) * 100:F2} %, worst offset {m.WorstOff * 1000:F3} mm");
        }

        // A brick cut across by one plane at several slopes. The exact answer is known, rim included.
        const double bx = .061, by = .0313, bz = .0407; var box = MeatShapes.Box(bx, by, bz);
        foreach (double degrees in new[] { 90.0, 60, 45, 30, 20, 10 })
        {
            double r = degrees * Math.PI / 180; P3 along = new(Math.Cos(r), Math.Sin(r), 0), depth = new(.13, 0, 1); depth = depth.Unit();
            P3 centre = new(.0037, .0011, 0), n = P3.Cross(depth, along).Unit();
            var (v, s) = Make(new(2 * bx, 2 * by, 2 * bz), h, box); double before = Measure(s, 0, _ => 0).Volume;
            Stroke(v, centre - along * .25, centre + along * .25, depth, .2, 60); v.FindPieces(); s.Update();
            double flat = 0, tilt = 0; int total = 0, offPlane = 0; foreach (var patch in s.Patches.Values) foreach (var c in patch.Vertices) if (c.IsCut) { double o = Math.Abs(P3.Dot(P3.From(c.Position) - centre, n)); flat = Math.Max(flat, o); total++; if (o > 5e-6) offPlane++; tilt = Math.Max(tilt, 1 - Math.Abs(Vector3.Dot(c.Normal, n.ToVector3()))); }
            double sum = 0, off = 0, rim = 0; int open = 0;
            foreach (int piece in v.Pieces.Keys)
            {
                double side = 0; for (int i = 0; i < v.Piece.Length && side == 0; i++) if (v.Piece[i] == piece) side = Math.Sign(P3.Dot(v.Position(i % v.Nx, i / v.Nx % v.Ny, i / (v.Nx * v.Ny)) - centre, n));
                var m = Measure(s, piece, p => Math.Abs(Math.Max(box(p), -side * P3.Dot(p - centre, n))), RimPoints(centre, along, depth, n, bx, by, bz));
                sum += m.Volume; open += m.Open; off = Math.Max(off, m.WorstOff); rim = Math.Max(rim, m.RimGap);
            }
            Check($"plane at {degrees,2:F0} deg", v.PieceCount == 2 && open == 0 && offPlane <= total / 1000 && flat < h / 4 && tilt < 1e-5 && Math.Abs(sum / before - 1) < .005,
                $"pieces {v.PieceCount}, open edges {open}, cut points off the plane by over 5 um: {offPlane} of {total}, worst {flat * 1e6:F1} um, volume change {(sum / before - 1) * 100:F3} %, surface off by at most {off * 1000:F2} mm, rim missed by at most {rim * 1000:F2} mm");
        }

        {
            // Ten 5 mm slices, then two strokes that cross them.
            var (v, s) = Make(MeatShapes.Size, h, MeatShapes.Haunch); int grains = v.GrainCount; double before = Measure(s, 0, _ => 0).Volume;
            P3 tilt = new P3(.35, 1, 0).Unit(); int open = 0, severed = 0;
            for (int n = 0; n <= 10; n++) severed += Stroke(v, new P3(-.02 + n * .0053, 0, 0) + tilt * .1, new P3(-.02 + n * .0053, 0, 0) - tilt * .1, new(0, 0, 1), .3, 40);
            int crumbs = v.FindPieces(8), slices = v.PieceCount; s.Update(); double sum = 0;
            foreach (int p in v.Pieces.Keys) { var m = Measure(s, p, _ => 0); open += m.Open; sum += m.Volume; }
            Check("ten 5 mm slices", slices == 12 && open == 0 && Math.Abs(sum / before - 1) < .01, $"grains {grains}, pieces {slices}, open edges {open}, severed links {severed}, crumb grains removed {crumbs}, volume change {(sum / before - 1) * 100:F3} %");
            Stroke(v, new(-.2, .004, .1), new(.2, -.006, -.12), new(0, .1, 1), .5, 50); Stroke(v, new(-.2, .02, 0), new(.2, .013, .013), new(0, 1, .2), .3, 50);
            crumbs = v.FindPieces(8); s.Update(); open = 0; sum = 0;
            foreach (int p in v.Pieces.Keys) { var m = Measure(s, p, _ => 0); open += m.Open; sum += m.Volume; }
            Check("crossing strokes", v.PieceCount > 24 && open == 0 && Math.Abs(sum / before - 1) < .02, $"pieces {v.PieceCount}, open edges {open}, crumb grains removed {crumbs}, volume change {(sum / before - 1) * 100:F3} %");
        }

        {
            // Many random curved strokes: whatever happens, every lump must stay closed.
            var random = new Random(7); var (v, s) = Make(MeatShapes.Size, h, MeatShapes.Haunch); int open = 0, bad = 0;
            double before = Measure(s, 0, _ => 0).Volume, sum = 0;
            for (int n = 0; n < 60; n++)
            {
                P3 R(double k) => new((random.NextDouble() - .5) * k, (random.NextDouble() - .5) * k, (random.NextDouble() - .5) * k);
                P3 at = R(.15), step = R(.02), bend = R(.002), depth = R(1).Unit() * (random.NextDouble() * .1 + .01);
                for (int k = 0; k < 20; k++) { P3 next = at + step, nextDepth = depth + bend * 2; v.CutSweep(at, at + depth, next, next + nextDepth); at = next; depth = nextDepth; step += bend; }
            }
            int crumbs = v.FindPieces(8); s.Update();
            foreach (int p in v.Pieces.Keys) { var m = Measure(s, p, _ => 0); open += m.Open; sum += m.Volume; }
            foreach (var patch in s.Patches.Values) foreach (var c in patch.Vertices) if (!float.IsFinite(c.Position.X + c.Position.Y + c.Position.Z + c.Normal.X)) bad++;
            Check("60 random curved strokes", open == 0 && bad == 0, $"pieces {v.PieceCount}, open edges {open}, crumb grains removed {crumbs}, volume change {(sum / before - 1) * 100:F2} %");
        }

        {
            // An incremental update has to give the same faces as a full rebuild.
            var (v, s) = Make(MeatShapes.Size, h, MeatShapes.Haunch); Stroke(v, new(.01, .1, 0), new(.03, .0, 0), new(.1, 0, 1), .3, 12); int touched = s.Update();
            var full = new MeatSurface(v); full.InvalidateAll(); int total = full.Update();
            bool same = full.Patches.Count == s.Patches.Count && full.Patches.All(p => s.Patches.TryGetValue(p.Key, out var q) && q.Vertices.SequenceEqual(p.Value.Vertices) && q.Quads.SequenceEqual(p.Value.Quads));
            Check("local rebuild equals full rebuild", same && v.PieceCount == 1, $"{touched} of {total} blocks");
        }

        Timing(Line, h); Timing(Line, .003);
        if (report is not null) File.WriteAllText(report, text.ToString());
        return all;
    }

    private static void Timing(Action<string> line, double h)
    {
        // The real situation: a blade travels through the lump a few millimetres per frame.
        var cut = new List<double>(); var surface = new List<double>(); var split = new List<double>(); int grains = 0, quads = 0;
        for (int round = 0; round < 6; round++)
        {
            var (v, s) = Make(MeatShapes.Size, h, MeatShapes.Haunch); grains = v.GrainCount; quads = s.Patches.Values.Sum(p => p.Quads.Count) / 4;
            P3 a = new(-.02 + round * .01, .06, 0), step = new(.0008, -.003, 0), depth = new(.02, 0, .15);
            for (int n = 0; n < 40; n++)
            {
                long t0 = Stopwatch.GetTimestamp(); v.CutSweep(a - depth, a + depth, a + step - depth, a + step + depth); a += step;
                long t1 = Stopwatch.GetTimestamp(); v.FindPieces(8); long t2 = Stopwatch.GetTimestamp();
                s.Update(); long t3 = Stopwatch.GetTimestamp();
                if (round > 0) { cut.Add(Ms(t0, t1)); split.Add(Ms(t1, t2)); surface.Add(Ms(t2, t3)); }
            }
        }
        line($"time  grain {h * 1000:F0} mm, {grains} grains, {quads} quads. per frame while cutting (median / worst): cut {Stat(cut)}, surface {Stat(surface)}, find pieces {Stat(split)} ms");
        static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
        static string Stat(List<double> v) { v.Sort(); return $"{v[v.Count / 2]:F2} / {v[^1]:F2}"; }
    }

    internal static (MeatVolume, MeatSurface) MakeLeg(double h) { var v = new MeatVolume(MeatLeg.Size, h, MeatLeg.Outer, MeatLeg.Kind); var s = new MeatSurface(v); s.Update(); return (v, s); }
    /// <summary>The portions, and beside them the rib loins.</summary>
    internal static (MeatVolume, MeatSurface) MakeStore(double h) { var v = new MeatVolume(MeatLeg.Size, h, p => Math.Min(MeatLeg.Portions(p), MeatRib.Outer(p)), p => MeatRib.Of(p) >= 0 ? MeatRib.Kind(p) : MeatLeg.Portion(p), p => MeatRib.Of(p) >= 0 ? MeatRib.Sawn(p) : MeatLeg.Sawn(p), true); var s = new MeatSurface(v); s.Update(); return (v, s); }
    internal static (MeatVolume, MeatSurface) MakePortions(double h) { var v = new MeatVolume(MeatLeg.Size, h, MeatLeg.Portions, MeatLeg.Portion, MeatLeg.Sawn); var s = new MeatSurface(v); s.Update(); return (v, s); }
    internal static (MeatVolume, MeatSurface) Make(P3 size, double h, Func<P3, double> f) { var v = new MeatVolume(size, h, f); var s = new MeatSurface(v); s.Update(); return (v, s); }

    /// <summary>Moves a straight blade edge from one place to another in small steps.</summary>
    public static int Stroke(MeatVolume v, P3 from, P3 to, P3 depth, double length, int steps)
    {
        P3 half = depth.Unit() * (length / 2); int n = 0; P3 last = from;
        for (int k = 1; k <= steps; k++) { P3 next = from + (to - from) * ((double)k / steps); n += v.CutSweep(last - half, last + half, next - half, next + half); last = next; }
        return n;
    }

    /// <summary>Points on the exact rim where the cutting plane leaves the brick.</summary>
    private static List<P3> RimPoints(P3 centre, P3 along, P3 depth, P3 n, double x, double y, double z)
    {
        var list = new List<P3>(); var box = MeatShapes.Box(x, y, z);
        for (int k = 0; k < 720; k++)
        {
            P3 d = along * Math.Cos(k * Math.PI / 360) + depth * Math.Sin(k * Math.PI / 360); double lo = 0, hi = .5;
            for (int i = 0; i < 40; i++) { double m = (lo + hi) / 2; if (box(centre + d * m) < 0) lo = m; else hi = m; }
            list.Add(centre + d * lo);
        }
        return list;
    }

    internal static Shape Measure(MeatSurface s, int piece, Func<P3, double> off, List<P3>? rim = null)
    {
        var edges = new Dictionary<(Vector3, Vector3), int>(); double volume = 0, worst = 0; var points = new HashSet<Vector3>(); var triangles = new List<(Vector3, Vector3, Vector3)>();
        foreach (var (key, patch) in s.Patches)
        {
            if (key.Piece != piece) continue;
            for (int n = 0; n < patch.Quads.Count; n += 4)
            {
                Vector3 a = patch.Vertices[patch.Quads[n]].Position, b = patch.Vertices[patch.Quads[n + 1]].Position, c = patch.Vertices[patch.Quads[n + 2]].Position, d = patch.Vertices[patch.Quads[n + 3]].Position;
                Edge(a, b); Edge(b, c); Edge(c, d); Edge(d, a); points.Add(a); points.Add(b); points.Add(c); points.Add(d);
                volume += Tet(a, b, c) + Tet(a, c, d); if (rim is not null) { triangles.Add((a, b, c)); triangles.Add((a, c, d)); }
            }
        }
        foreach (var p in points) worst = Math.Max(worst, off(P3.From(p)));
        double gap = 0;
        if (rim is not null) foreach (var r in rim) { var q = r.ToVector3(); float best = float.MaxValue; foreach (var (a, b, c) in triangles) if (Vector3.DistanceSquared(a, q) < 4e-5f) best = Math.Min(best, ToTriangle(q, a, b, c)); gap = Math.Max(gap, Math.Sqrt(best)); }
        return new(edges.Values.Count(v => v != 0), volume, worst, gap);
        void Edge(Vector3 a, Vector3 b)
        {
            if (a == b) return; bool swap = a.X > b.X || a.X == b.X && (a.Y > b.Y || a.Y == b.Y && a.Z > b.Z);
            var key = swap ? (b, a) : (a, b); edges[key] = edges.GetValueOrDefault(key) + (swap ? -1 : 1);
        }
        static float ToTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = Vector3.Cross(b - a, c - a); float l = n.LengthSquared(), best = Math.Min(ToSegment(p, a, b), Math.Min(ToSegment(p, b, c), ToSegment(p, c, a)));
            if (l < 1e-20f) return best;
            bool inside = Vector3.Dot(Vector3.Cross(b - a, p - a), n) >= 0 && Vector3.Dot(Vector3.Cross(c - b, p - b), n) >= 0 && Vector3.Dot(Vector3.Cross(a - c, p - c), n) >= 0;
            float d = Vector3.Dot(p - a, n); return inside ? Math.Min(best, d * d / l) : best;
        }
        static float ToSegment(Vector3 p, Vector3 a, Vector3 b) { Vector3 d = b - a; float l = d.LengthSquared(); return Vector3.DistanceSquared(p, l > 0 ? a + d * Math.Clamp(Vector3.Dot(p - a, d) / l, 0, 1) : a); }
        static double Tet(Vector3 a, Vector3 b, Vector3 c) => P3.Dot(P3.From(a), P3.Cross(P3.From(b), P3.From(c))) / 6;
    }
}
