#if !IOS
namespace MeatVolumePrototype;

// The same deer as in the game, plus five detached 36 x 18 x 34 mm cuts.
// They occupy an extra strip of the undeformed lattice beyond the muzzle.
// NewHunt puts them aside, then the checks place them on the real supports.
internal static class MeatControlFixture
{
    private const int Count = 5;
    private const double Step = .046;
    private static P3 Centre(int n) => new(MeatFlank.Front - .055, .042, (n - 2) * Step);

    internal static (MeatVolume, MeatSurface) Make(double h)
    {
        // Whole cells keep the original deer and its cell boundaries aligned.
        double cell = MeatSoft.Side * h;
        double extra = 2 * cell * Math.Ceiling(.09 / (2 * cell));
        double x = Math.Round((MeatFlank.Front + MeatFlank.Tail) / 2 / h) * h;
        double split = MeatFlank.Front - .018;
        double Shape(P3 p)
        {
            if (p.X > split) return MeatFlank.Outer(p);
            int n = Math.Clamp((int)Math.Round(p.Z / Step) + 2, 0, Count - 1);
            var d = p - Centre(n);
            return Math.Max(Math.Abs(d.X) - .018, Math.Max(Math.Abs(d.Y) - .009, Math.Abs(d.Z) - .017));
        }
        byte Kind(P3 p) => p.X > split ? MeatFlank.Kind(p) : (byte)1;
        var v = new MeatVolume(MeatFlank.Size + new P3(extra, 0, 0), h, Shape, Kind,
            middle: new P3(x - extra / 2, 0, 0)) { DrawnHunt = MeatFlank.Socket };
        if (MeatFlank.Both) v.Seam(1, MeatFlank.Core);
        var surface = new MeatSurface(v);
        surface.Update();
        return (v, surface);
    }

    // Derive identity directly from undeformed coordinates, independently of
    // projection, the rendered shell, hit tests and cooking gauges.
    internal static int[] Grains(MeatVolume v, MeatSoft soft)
    {
        var cuts = new int[Count];
        var pieces = new HashSet<int>();
        for (int n = 0; n < Count; n++)
        {
            var p = (Centre(n) - v.Origin) * (1 / v.H);
            int i = v.Index((int)Math.Round(p.X), (int)Math.Round(p.Y), (int)Math.Round(p.Z));
            int id = soft.PieceOf(i);
            if (!v.Inside[i] || id < 0 || id == soft.NailedPiece || !pieces.Add(id))
                throw new InvalidOperationException($"Control fixture: cut {n + 1} is missing or not separate");
            cuts[n] = i;
        }
        return cuts;
    }
}
#endif
