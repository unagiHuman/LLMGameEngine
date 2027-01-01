using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// What someone most likely wants who draws a rough line on the skinned deer. The line is compared with the parts in which a deer is commonly cut up;
/// the nearest one is proposed with its own clean border. A line that is like none of them stays as it was drawn, and the drawn line can always be had instead.
/// Places are given as in <see cref="MeatFlank"/>: x along the back towards the tail, turn round the body from the back (-) to the belly (+).
/// </summary>
internal sealed class MeatGuess
{
    internal string Name = ""; internal bool Leg; internal double X0, X1, T0, T1; private double slant;
    /// <summary>At the root of the leg, where its bone turns in the pelvis.</summary>
    internal const double Root = .060;
    private const double Low = -.258, Pitch = .024; private const int First = -10, Last = -3; // the ribs that lie whole in the part

    private static MeatGuess Back(double a, double b) => new() { Name = "背ロース", X0 = a, X1 = b, T0 = -1.46, T1 = -.68 };
    private static MeatGuess Belly(double a, double b) => new() { Name = "お腹の肉", X0 = a, X1 = b, T0 = .80, T1 = 1.50 };
    private static MeatGuess Loin() => new() { Name = "腰の肉", X0 = -.044, X1 = .048, T0 = -.66, T1 = .78 };
    private static MeatGuess Ribs(int a, int b) => new() { Name = "あばら", X0 = (a - .5) * Pitch, X1 = (b + .5) * Pitch, T0 = -.98, T1 = .98, slant = .012 };
    internal static MeatGuess Limb() => new() { Name = "後ろ脚（骨ごと）", Leg = true, X0 = Root, X1 = .275, T0 = -1.5, T1 = 1.5 };
    // Before the ribs: only a deer whose neck and head are meat has these.
    private static MeatGuess Shoulder() => new() { Name = "肩の肉", X0 = -.425, X1 = -.265, T0 = -.70, T1 = 1.10 };
    private static MeatGuess Neck() => new() { Name = "首の肉", X0 = -.560, X1 = -.440, T0 = -1.25, T1 = 1.25 };
    private static MeatGuess Cheek() => new() { Name = "ほほ肉", X0 = -.700, X1 = -.600, T0 = -.70, T1 = 1.00 };
    private static MeatGuess Chuck(double a, double b) => new() { Name = "肩ロース", X0 = a, X1 = b, T0 = -1.46, T1 = -.72 };
    private static MeatGuess Breast() => new() { Name = "胸の肉", X0 = -.425, X1 = -.265, T0 = .50, T1 = 1.22 };
    // Off the hind leg without its bone.
    private static MeatGuess Thigh() => new() { Name = "もも肉", X0 = .100, X1 = .225, T0 = -.80, T1 = 1.00 };
    private static MeatGuess Rump() => new() { Name = "お尻の肉", X0 = .040, X1 = .150, T0 = -1.46, T1 = -.62 };
    internal static readonly double Fore = -.262;
    private bool Holds(double x, double t) => t >= T0 && t <= T1 && x + slant * t >= X0 && x + slant * t <= X1;

    /// <summary>The part a line stands for, if any. <paramref name="there"/> tells which share of the meat of a part is still on the deer. With <paramref name="any"/> the nearest part is taken however far it is: the line itself gives no meat.</summary>
    internal static MeatGuess? Of((double X, double T)[] line, bool closed, bool leg, Func<MeatGuess, double> there, bool any = false)
    {
        if (line.Length < 3) return null;
        double x0 = line.Min(p => p.X), x1 = line.Max(p => p.X), t0 = line.Min(p => p.T), t1 = line.Max(p => p.T), xs = x1 - x0, ts = (t1 - t0) * .1, mx = line.Average(p => p.X), mt = line.Average(p => p.T);
        if (Math.Sqrt(xs * xs + ts * ts) < (any ? .045 : .075)) return null; // too short to mean a whole part
        bool Left(MeatGuess g) => g.Leg ? leg : there(g) > .55;
        if (closed)
        {
            double a = Math.Max(Low, x0), b = Math.Min(.050, x1); int r0 = Math.Max(First, (int)Math.Round(a / Pitch + .25)), r1 = Math.Min(Last, (int)Math.Round(b / Pitch - .25));
            var may = new List<MeatGuess> { Loin(), Limb() }; if (b - a > .05) { may.Add(Back(a, b)); may.Add(Belly(a, b)); } if (r1 - r0 >= 1) may.Add(Ribs(r0, r1)); if (MeatFlank.Head && x0 < Fore) { may.Add(Shoulder()); may.Add(Neck()); may.Add(Cheek()); may.Add(Breast()); may.Add(Chuck(Math.Max(-.430, x0), Math.Min(-.262, x1))); } if (x1 > .06) { may.Add(Thigh()); may.Add(Rump()); }
            var best = may.Select(g => (g, Like: Alike(line, g))).Where(q => q.Like > (any ? .08 : q.g.Leg ? .30 : .42) && Left(q.g)).OrderByDescending(q => q.Like).FirstOrDefault(); if (best.g is not null) return best.g;
            // An unsteady stroke may end near where it began; what holds hardly any room was no ring.
            double area = 0; for (int k = 0; k < line.Length; k++) { var a1 = line[k]; var b1 = line[(k + 1) % line.Length]; area += (a1.X * b1.T - b1.X * a1.T) * .05; } if (Math.Abs(area) > .10 * (xs * xs + ts * ts)) return null;
        }
        var all = new List<MeatGuess>();
        if (MeatFlank.Head && mx < Fore) { all.Add(mx < -.580 ? Cheek() : mx < -.432 ? Neck() : ts > 1.2 * xs ? Shoulder() : mt < -.66 ? Chuck(-.430, -.262) : mt > .95 ? Breast() : Shoulder()); if (mx >= -.432) { all.Add(Shoulder()); all.Add(mt < 0 ? Chuck(-.430, -.262) : Breast()); } }
        else if (mt < -.62 && mx is > .04 and < .16 && ts < 2.2 * xs) { all.Add(Rump()); all.Add(Limb()); }
        else if (ts > 1.2 * xs)
        {
            // Across the body: at the hip it parts the leg, over the ribs it takes those that lie before the line.
            if (mx > 0) all.Add(Limb()); else { int r = Math.Clamp((int)Math.Round(mx / Pitch - .5), First, Last); all.Add(Ribs(First, r - First >= 1 ? r : Last)); }
        }
        else if (mx > .085) { if (ts > .06) all.Add(Limb()); all.Add(mt < -.70 && mx < .16 ? Rump() : Thigh()); all.Add(Thigh()); }
        else if (mx > .040 && mt < -.55) { all.Add(Rump()); all.Add(Back(Low, .032)); }
        else if (mt < -.55) all.Add(Back(Low, .032));
        else if (mt > .68) all.Add(Belly(Low, .048));
        else all.Add(mx < -.045 ? Ribs(First, Last) : Loin());
        return all.FirstOrDefault(Left);
    }

    // The area both share, as a part of what they cover together.
    private static double Alike((double X, double T)[] line, MeatGuess g)
    {
        double x0 = Math.Min(line.Min(p => p.X), g.X0 - .012), x1 = Math.Max(line.Max(p => p.X), g.X1 + .012), t0 = Math.Min(line.Min(p => p.T), g.T0), t1 = Math.Max(line.Max(p => p.T), g.T1); int both = 0, any = 0; const int n = 48;
        // One crossing per edge and row, using exactly the same sample points
        // and strict comparison as the point-in-polygon test.
        Span<double> columns = stackalloc double[n];
        for (int i = 0; i < n; i++) columns[i] = x0 + (x1 - x0) * (i + .5) / n;
        for (int k = 0; k < n; k++)
        {
            double t = t0 + (t1 - t0) * (k + .5) / n;
            ulong drawn = 0, own = 0;
            var a = line[^1];
            foreach (var b in line)
            {
                if (a.T > t != b.T > t)
                {
                    double crossing = a.X + (b.X - a.X) * (t - a.T) / (b.T - a.T);
                    int lo = 0, hi = n;
                    while (lo < hi)
                    {
                        int mid = (lo + hi) >> 1;
                        if (columns[mid] < crossing) lo = mid + 1; else hi = mid;
                    }
                    drawn ^= (1UL << lo) - 1;
                }
                a = b;
            }
            for (int i = 0; i < n; i++) if (g.Holds(columns[i], t)) own |= 1UL << i;
            both += BitOperations.PopCount(own & drawn);
            any += BitOperations.PopCount(own | drawn);
        }
        return any == 0 ? 0 : both / (double)any;
    }

    /// <summary>The border, once round and a little further.</summary>
    internal List<(double X, double T)> Outline()
    {
        var all = new List<(double, double)>(); const double step = .010; double Skew(double x, double t) => x - slant * t;
        void Side(double xa, double ta, double xb, double tb) { int n = Math.Max(2, (int)(Math.Sqrt((xb - xa) * (xb - xa) + (tb - ta) * (tb - ta) * .01) / step)); for (int k = 0; k < n; k++) { double u = k / (double)n, t = ta + (tb - ta) * u; all.Add((Skew(xa + (xb - xa) * u, t), t)); } }
        Side(X0, T1, X1, T1); Side(X1, T1, X1, T0); Side(X1, T0, X0, T0); Side(X0, T0, X0, T1); int once = Math.Min(all.Count, 5); for (int k = 0; k < once; k++) all.Add(all[k]); return all;
    }
    /// <summary>Places spread over it.</summary>
    internal IEnumerable<(double X, double T)> Spread(int n) { for (int i = 0; i < n; i++) for (int k = 0; k < n; k++) { double t = T0 + (T1 - T0) * (k + .5) / n; yield return (X0 + (X1 - X0) * (i + .5) / n - slant * t, t); } }
}
