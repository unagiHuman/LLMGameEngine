using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>A point in double precision, metres. Cut tests must give the same answer from both sides.</summary>
public readonly record struct P3(double X, double Y, double Z)
{
    public static P3 operator +(P3 a, P3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static P3 operator -(P3 a, P3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static P3 operator *(P3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static double Dot(P3 a, P3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static P3 Cross(P3 a, P3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public double Length => Math.Sqrt(Dot(this, this));
    public P3 Unit() { double l = Length; return l > 0 ? this * (1 / l) : default; }
    public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
    public static P3 From(Vector3 v) => new(v.X, v.Y, v.Z);
}

/// <summary>
/// The meat itself: grains on a lattice in the uncut, undeformed shape, plus the links between neighbours.
/// A cut only severs links and remembers where and at what angle the blade crossed them.
/// The surface, and later the elastic cells, are derived copies that can always be rebuilt.
/// </summary>
public sealed partial class MeatVolume
{
    /// <summary>Where the surface crosses one link, seen from one end. T runs from the low grain (0) to the high grain (1).</summary>
    internal struct Crossing { public float T, Nx, Ny, Nz; public bool IsCut, Rounded; public byte Saw; }

    // A private overlay for one stroke. No mesh, dirty bit or real link changes until confirmation.
    internal sealed class Stroke(int count)
    {
        internal readonly List<(int Low, int Axis, Crossing Face)> Edges = [];
        private readonly Paged<byte> mask = new(count);
        internal List<int>? Retained;
        internal List<int>? OpenSeam;
        internal byte Saw;
        internal bool Cuts(int i, int axis) => (mask[i] & 1 << axis) != 0;
        // The lower three bits are the severed axes. Deduplicate both lips once per stroke.
        internal IEnumerable<int> TraceBanks(MeatVolume meat, List<int> banks)
        {
            void Point(int i)
            {
                if ((uint)i >= meat.Inside.Length || !meat.Inside[i] || (mask[i] & 8) != 0) return;
                mask[i] |= 8; banks.Add(i);
            }
            void Bank(int i)
            {
                if ((mask[i] & 16) != 0) return;
                mask[i] |= 16; Point(i);
                for (int a = 0; a < 3; a++) { int s = meat.Step(a); Point(i - s); Point(i + s); }
            }
            for (int k = 0; k < Edges.Count; k++)
            {
                var (low, axis, face) = Edges[k];
                if (face.IsCut) { Bank(low); Bank(low + meat.Step(axis)); }
                if ((k & 2047) == 2047) yield return k;
            }
        }
        internal bool Add(int i, int axis, double t, P3 g, bool blade)
        {
            if (Cuts(i, axis)) return false;
            mask[i] |= (byte)(1 << axis);
            Edges.Add((i, axis, new() { T = (float)t, Nx = (float)g.X, Ny = (float)g.Y, Nz = (float)g.Z, IsCut = blade }));
            return true;
        }
    }
    internal Stroke? Recording;
    internal bool DrawnHunt;
    internal void Apply(Stroke stroke)
    {
        Severed.Clear();
        if (stroke.OpenSeam is { } seam)
        {
            foreach (int i in seam)
            {
                int slot = link[i * 3 + SeamAxis];
                if (slot == 0) continue;
                // Both lips now face open air. Cut faces share the low end normal.
                crossings[slot] = crossings[slot + 1] = crossings[slot] with { IsCut = true, Saw = stroke.Saw };
                MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny));
            }
        }
        foreach (var (i, axis, face) in stroke.Edges)
        {
            var c = face;
            if (c.IsCut && stroke.Saw != 0) c.Saw = stroke.Saw;
            if (!Linked(i, axis) || !Inside[i + Step(axis)]) continue;
            int slot = NewSlot(i, axis);
            crossings[slot] = c;
            crossings[slot + 1] = c.IsCut ? c : c with { Nx = -c.Nx, Ny = -c.Ny, Nz = -c.Nz };
            Bladed |= c.IsCut; CutLinks++; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny));
            Severed.Add((i, axis));
        }
    }

    public const int Block = 8;
    public readonly int Nx, Ny, Nz;
    public readonly double H;
    public readonly P3 Origin;
    internal readonly bool[] Inside;
    internal int Places => Nx * Ny * Nz;
    // Per grain and axis: slot*2 is the crossing seen by the low end, slot*2+1 by the high end. 0 = no crossing.
    private readonly Thin<int> link; // only faces and cuts take memory
    private Crossing[] crossings = new Crossing[1 << 16];
    private int crossingCount = 2;
    public int GrainCount { get; private set; }
    public int CutLinks { get; private set; }
    /// <summary>The lump each grain belongs to, or -1. A lump keeps its number when a part is cut off; the part gets a new one.</summary>
    public Thin<int> Piece { get; private set; } /* most of the lattice round a deer is air */
    /// <summary>Grains in each living lump, and the lump it was cut from (-1 for the first).</summary>
    public SortedDictionary<int, (int Grains, int From)> Pieces { get; } = [];
    public int PieceCount => Pieces.Count;
    private int nextPiece;
    internal readonly bool[] DirtyBlocks;
    internal readonly int Bx, By, Bz;

    /// <param name="distance">Signed distance to the uncut outer surface, negative inside.</param>
    /// <param name="kind">What each place is made of, when the meat has muscles and bone. Between two kinds the meat can part along the seam.</param>
    /// <param name="within">Whether <paramref name="distance"/> is below 0, when that is known sooner than how far.</param>
    /// <param name="mirrored">The half at the low end of y is the other one in a mirror, and the lattice lies even on both.</param>
    public MeatVolume(P3 size, double grain, Func<P3, double> distance, Func<P3, byte>? kind = null, Func<P3, bool>? sawn = null, bool ribs = false, P3 middle = default, Func<P3, bool>? within = null, bool mirrored = false)
    {
        H = grain; Distance = distance; Ribs = ribs;
        (Nx, Ny, Nz, Origin) = Measures(size, H, middle);
        Inside = new bool[Nx * Ny * Nz]; link = new(Inside.Length * 3); Piece = new(Inside.Length, -1);
        (Bx, By, Bz) = ((Nx + Block - 1) / Block, (Ny + Block - 1) / Block, (Nz + Block - 1) / Block);
        DirtyBlocks = new bool[Bx * By * Bz];
#if WEB
        if (sawn is null && kind is not null && !MeatAhead.Helper && MeatAhead.Slabs(Slabs)) { Kind = new byte[Inside.Length]; Fill(mirrored); FindPieces(); Array.Fill(DirtyBlocks, true); return; } // made by the helpers of the page
#endif
        Parallel.For(0, Nz, z =>
        {
            for (int y = mirrored ? Ny / 2 : 0; y < Ny; y++) for (int x = 0; x < Nx; x++)
            {
                bool edge = x == 0 || y == 0 || z == 0 || x == Nx - 1 || y == Ny - 1 || z == Nz - 1;
                Inside[Index(x, y, z)] = !edge && (within is null ? distance(Position(x, y, z)) < 0 : within(Position(x, y, z)));
            }
            if (mirrored) for (int y = 0; y < Ny / 2; y++) Array.Copy(Inside, Index(0, Ny - 1 - y, z), Inside, Index(0, y, z), Nx);
        });
        for (int z = 0; z < Nz; z++) for (int y = 0; y < Ny; y++) for (int x = 0; x < Nx; x++)
        {
            int i = Index(x, y, z); if (Inside[i]) GrainCount++;
            for (int axis = 0; axis < 3; axis++)
            {
                if (!HasNeighbour(x, y, z, axis)) continue;
                int j = i + Step(axis); if (Inside[i] == Inside[j]) continue;
                var (lo, p, g) = Border(distance, Position(x, y, z), axis, Inside[i]);
                int slot = NewSlot(i, axis); bool cut = sawn?.Invoke(p) == true; if (cut && !Inside[i]) g *= -1; /* a blade's direction, not the way out */ Set(slot, lo, g, cut); Set(slot + 1, lo, g, cut);
            }
        }
        if (kind is not null) { Kind = new byte[Inside.Length]; Parallel.For(0, Nz, z => { for (int y = mirrored ? Ny / 2 : 0; y < Ny; y++) for (int x = 0; x < Nx; x++) { int i = Index(x, y, z); if (Inside[i]) Kind[i] = kind(Position(x, y, z)); } if (mirrored) for (int y = 0; y < Ny / 2; y++) Array.Copy(Kind, Index(0, Ny - 1 - y, z), Kind, Index(0, y, z), Nx); }); }
        FindPieces();
        Array.Fill(DirtyBlocks, true);
    }
    /// <summary>Two empty layers around the meat, so every surface cell lies inside the lattice.</summary>
    private static (int, int, int, P3) Measures(P3 size, double h, P3 middle)
    {
        int nx = (int)Math.Ceiling(size.X / h) + 4, ny = (int)Math.Ceiling(size.Y / h) + 4, nz = (int)Math.Ceiling(size.Z / h) + 4;
        return (nx, ny, nz, new P3(-(nx - 1) * h / 2, -(ny - 1) * h / 2, -(nz - 1) * h / 2) + middle);
    }
    /// <summary>Where the surface crosses the link from <paramref name="a"/> along an axis, and its direction there.</summary>
    private (double At, P3 Place, P3 Normal) Border(Func<P3, double> distance, P3 a, int axis, bool low)
    {
        P3 b = a + Axis(axis) * H; double lo = Root(distance, a, b, low); P3 p = a + (b - a) * lo; const double e = 1e-5;
        return (lo, p, new P3(distance(p + new P3(e, 0, 0)) - distance(p - new P3(e, 0, 0)), distance(p + new P3(0, e, 0)) - distance(p - new P3(0, e, 0)), distance(p + new P3(0, 0, e)) - distance(p - new P3(0, 0, e))).Unit());
    }
    /// <summary>
    /// The last of 2^24 even steps from a to b that is still on the side of a: what halving the way 24 times would find.
    /// A few straight guesses lead there, and the two steps beside the border prove it; where they do not, the way is halved after all.
    /// </summary>
    private static double Root(Func<P3, double> distance, P3 a, P3 b, bool low)
    {
        const double Steps = 1 << 24; var way = b - a; bool Same(double m) => distance(a + way * m) < 0 == low;
        double from = 0, to = 1, at = distance(a), end = distance(b); int kept = 0;
        // Where the border is met more than once, the first halvings choose which of them is meant.
        for (int n = 0; n < 2; n++) { double m = (from + to) / 2, d = distance(a + way * m); if (d < 0 == low) (from, at) = (m, d); else (to, end) = (m, d); }
        for (int n = 0; n < 12 && to - from > .5 / Steps; n++)
        {
            double m = at == end ? (from + to) / 2 : from + (to - from) * (at / (at - end)); if (!(m > from && m < to)) break;
            double d = distance(a + way * m); double guess = Math.Floor(m * Steps) / Steps;
            if (d < 0 == low) { from = m; at = d; if (kept == 1) end /= 2; kept = 1; } else { to = m; end = d; if (kept == -1) at /= 2; kept = -1; }
            if (Math.Abs(d) > 2e-10) continue; // a step is .1 nm: near enough to look at the steps themselves
            for (int k = 0; k < 4; k++)
            {
                if (guess < 0 || guess >= 1) break;
                if (guess > 0 && !Same(guess)) { guess -= 1 / Steps; continue; }
                if (guess + 1 / Steps < 1 && Same(guess + 1 / Steps)) { guess += 1 / Steps; continue; }
                return guess;
            }
            break;
        }
        double lo = 0, hi = 1; for (int n = 0; n < 24; n++) { double m = (lo + hi) / 2; if (Same(m)) lo = m; else hi = m; } return lo;
    }
    /// <summary>For checks: everything that was made, as one number.</summary>
    internal string Fingerprint()
    {
        using var all = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        all.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Inside.AsSpan())); if (Kind is not null) all.AppendData(Kind);
        for (int i = 0; i < Inside.Length * 3; i++) if (link[i] != 0) all.AppendData(BitConverter.GetBytes(i * 31L + link[i]));
        all.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(crossings.AsSpan(0, crossingCount)));
        return Convert.ToHexString(all.GetHashAndReset())[..16] + $" ({GrainCount} grains, {crossingCount} faces)";
    }
    /// <summary>There are rib loins in it: several bones, which come apart.</summary>
    internal readonly bool Ribs;
    internal double ToBone(P3 p) => Ribs ? MeatRib.ToBone(p) : MeatLeg.ToBone(p);
    /// <summary>Changes its sign where one kind meets the other; negative in the first.</summary>
    internal double Between(int a, int b, P3 p) => a == MeatLeg.Bone ? ToBone(p) : b == MeatLeg.Bone ? -ToBone(p) : MeatLeg.Between(a, b, p);
    /// <summary>The uncut outer surface this lump was made from.</summary>
    internal readonly Func<P3, double> Distance;
    /// <summary>The muscle of each grain, or <see cref="MeatLeg.Bone"/>; none for a plain lump.</summary>
    internal readonly byte[]? Kind;
    /// <summary>How wide the place in a vertex colour reaches.</summary>
    internal float ColourScale => Kind is null ? .4f : MeatLeg.Scale;
    internal bool IsBone(int grain) => Kind is not null && Kind[grain] == MeatLeg.Bone;

    /// <summary>Parts two grains of different kinds along the seam between them. Both sides keep a grown face, not a cut one.</summary>
    internal bool Unseam(int i, int axis)
    {
        int j = i + Step(axis); if (Kind is null || !Linked(i, axis) || !Inside[j] || Kind[i] == Kind[j]) return false;
        if (Recording is { } log && (log.Cuts(i, axis) || Allow is not null && (!Allow(i) || !Allow(j)))) return false;
        int x = i % Nx, y = i / Nx % Ny, z = i / (Nx * Ny), a = Kind[i], b = Kind[j]; P3 p = Position(x, y, z), way = Axis(axis) * H; double lo = 0, hi = 1;
        for (int n = 0; n < 14; n++) { double m = (lo + hi) / 2; if (Between(a, b, p + way * m) < 0) lo = m; else hi = m; }
        double t = Math.Clamp((lo + hi) / 2, .02, .98); var g = MeatLeg.Slope(q => Between(a, b, q), p + way * t); if (Get(g, axis) <= 0) g = Axis(axis);
        if (Recording is { } stroke) return stroke.Add(i, axis, t, g, false);
        int slot = NewSlot(i, axis); Set(slot, t, g, false); Set(slot + 1, t, g * -1, false); CutLinks++; MarkDirty(x, y, z); return true;
    }

    /// <summary>The cut of a blade inside one muscle that lies nearest to a grain, within a box of grains: a place on it and its direction. Seams parted by hand do not count.</summary>
    internal bool Notch(int x0, int y0, int z0, int x1, int y1, int z1, byte kind, out P3 at, out P3 normal)
    {
        at = normal = default; double best = double.MaxValue; var middle = (Position(x0, y0, z0) + Position(x1, y1, z1)) * .5;
        for (int z = z0; z < z1; z++) for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int i = Index(x, y, z); if (Kind![i] != kind) continue; for (int axis = 0; axis < 3; axis++)
        {
            if (!Crossed(i, axis) || Kind[i + Step(axis)] != kind) continue; ref readonly var c = ref SeenFrom(i, axis, false); if (!c.IsCut) continue; var p = Position(x, y, z) + Axis(axis) * (c.T * H); double far = (p - middle).Length; if (far < best) { best = far; at = p; normal = new P3(c.Nx, c.Ny, c.Nz); }
        } }
        return best < double.MaxValue;
    }
    // The last fibres torn by the pull follow the local boundary of the chosen grains.
    // Centre weights keep the zero crossing on this link. Membership never changes.
    private void PartHip(int i, int j, int axis, HashSet<int> own)
    {
        bool low = own.Contains(i);
        int Sign(int n) => own.Contains(n) == low ? -1 : 1;
        int a = -8, b = 8;
        P3 slope = default;
        for (int k = 0; k < 3; k++)
        {
            int step = Step(k);
            int l = Sign(i - step), r = Sign(i + step), u = Sign(j - step), v = Sign(j + step);
            a += l + r; b += u + v;
            slope += Axis(k) * (r - l + v - u + (k == axis ? 1 : 0));
        }
        double t = a / (double)(a - b);
        var normal = slope.Unit();
        int slot = NewSlot(i, axis);
        Set(slot, t, normal, false); Set(slot + 1, t, normal * -1, false);
        crossings[slot].Rounded = crossings[slot + 1].Rounded = true;
    }
    internal bool Sever(int i, int axis, HashSet<int>? hipSide = null)
    {
        int j = i + Step(axis); if (!Linked(i, axis) || !Inside[j]) return false; if (Unseam(i, axis)) return true;
        if (DrawnHunt && IsBone(i) && IsBone(j))
        {
            P3 lo = Position(i % Nx, i / Nx % Ny, i / (Nx * Ny)), hi = lo + Axis(axis) * H;
            bool hip = MeatFlank.LegBone(lo) != MeatFlank.LegBone(hi);
            Func<P3, double> split = hip ? MeatFlank.HipSplit : MeatFlank.Joint;
            double from = split(lo), to = split(hi);
            if (from > 0 == to > 0) return false;
            double u = Math.Clamp(from / (from - to), .02, .98);
            var normal = MeatLeg.Slope(split, lo + Axis(axis) * (H * u));
            if (Get(normal, axis) < 0) normal *= -1;
            int face = NewSlot(i, axis); Set(face, u, normal, false); Set(face + 1, u, normal * -1, false);
            if (hip) crossings[face].Rounded = crossings[face + 1].Rounded = true;
            CutLinks++; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny)); return true;
        }
        if (IsBone(i) && MeatFlank.On) { P3 p = Position(i % Nx, i / Nx % Ny, i / (Nx * Ny)), q = p + Axis(axis) * H; double a = MeatFlank.Joint(p), b = MeatFlank.Joint(q); if (a > 0 != b > 0) { /* a rib leaves its joint along one smooth face */ var g = MeatLeg.Slope(MeatFlank.Joint, p); if (Get(g, axis) < 0) g *= -1; double t = Math.Clamp(a / (a - b), .02, .98); int at = NewSlot(i, axis); Set(at, t, g, false); Set(at + 1, t, g * -1, false); CutLinks++; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny)); return true; } }
        if (Recording is { } stroke) return stroke.Add(i, axis, .5, Axis(axis), true);
        if (DrawnHunt && hipSide is not null)
        {
            PartHip(i, j, axis, hipSide);
            CutLinks++; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny)); return true;
        }
        int slot = NewSlot(i, axis); Set(slot, .5, Axis(axis), true); Set(slot + 1, .5, Axis(axis), true); CutLinks++; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny)); return true;
    }
    // The board plane crosses the deformed link here, with its normal in rest space.
    internal bool Across(int i, int axis, float fraction, Vector3 normal)
    {
        return Sever(i % Nx, i / Nx % Ny, i / (Nx * Ny), axis, Math.Clamp(fraction, .002f, .998f), P3.From(normal), -1);
    }
    /// <summary>A knife has cut into the meat itself.</summary>
    internal bool Bladed { get; private set; }
    /// <summary>Tears a link where the plane of a cut, carried on, passes between its two grains.</summary>
    internal bool Tear(int i, int axis, P3 at, P3 normal)
    {
        int j = i + Step(axis); if (Kind is null || !Linked(i, axis) || !Inside[j] || Kind[i] != Kind[j] || Kind[i] == MeatLeg.Bone) return false; int x = i % Nx, y = i / Nx % Ny, z = i / (Nx * Ny);
        double a = P3.Dot(Position(x, y, z) - at, normal), b = a + Get(normal, axis) * H; if (a < 0 == b < 0) return false; if (b < a) normal *= -1;
        double t = Math.Clamp(a / (a - b), .02, .98); int slot = NewSlot(i, axis); Set(slot, t, normal, true); Set(slot + 1, t, normal, true); CutLinks++; MarkDirty(x, y, z); return true;
    }

    /// <summary>Along the middle of the back and the belly the flesh of one side only lies against that of the other. The bone goes on.</summary>
    internal void Seam(int axis, double at)
    {
        (SeamAxis, SeamAt) = (axis, at);
        int s = Step(axis); for (int i = 0; i + s < Inside.Length; i++)
        {
            if (!Inside[i] || !Inside[i + s] || !Linked(i, axis) || IsBone(i) && IsBone(i + s)) continue; double a = Get(Position(i % Nx, i / Nx % Ny, i / (Nx * Ny)), axis) - at; if (a >= 0 || a + H < 0) continue;
            double t = Math.Clamp(-a / H, .02, .98); int slot = NewSlot(i, axis); Set(slot, t, Axis(axis), false); Set(slot + 1, t, Axis(axis) * -1, false);
        }
    }
    internal int SeamAxis = -1; private double SeamAt;
    /// <summary>Whether the two sides still lie against each other here: both hang on the bone, and no blade went through the grains beside the place. Nobody can see in there.</summary>
    internal bool Shut(int i, int axis)
    {
        if (axis != SeamAxis || !Crossed(i, axis) || SeenFrom(i, axis, false).Saw != 0) return false; double low = Get(Position(i % Nx, i / Nx % Ny, i / (Nx * Ny)), axis) - SeamAt; if (low >= 0 || low + H < 0) return false; int j = i + Step(axis); if (!Inside[i] || !Inside[j] || Piece[i] != Piece[j]) return false;
        foreach (int g in stackalloc[] { i, j }) for (int a = 0; a < 3; a++) { if (a == axis) { if (g == j ? Crossed(j, a) && Inside[j + Step(a)] : Crossed(i - Step(a), a) && Inside[i - Step(a)]) return false; continue; } if (g + Step(a) < Inside.Length && Inside[g + Step(a)] && Crossed(g, a)) return false; if (g - Step(a) >= 0 && Inside[g - Step(a)] && Crossed(g - Step(a), a)) return false; }
        return true;
    }
    internal int Index(int x, int y, int z) => x + Nx * (y + Ny * z);
    /// <summary>Metres: how thick a lump is, measured across its flattest way whatever way it was cut. Exact for a slice with parallel faces.</summary>
    internal float Thick(IReadOnlyList<int> grains)
    {
        if (grains.Count < 2) return (float)H; Vector3 At(int i) => new(i % Nx, i / Nx % Ny, i / (Nx * Ny)); var mean = Vector3.Zero; foreach (int i in grains) mean += At(i) / grains.Count;
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0; foreach (int i in grains) { var d = At(i) - mean; xx += d.X * d.X; yy += d.Y * d.Y; zz += d.Z * d.Z; xy += d.X * d.Y; xz += d.X * d.Z; yz += d.Y * d.Z; }
        double n = grains.Count; (xx, yy, zz, xy, xz, yz) = (xx / n, yy / n, zz / n, xy / n, xz / n, yz / n);
        // The smallest spread of a symmetric matrix, in closed form.
        double q = (xx + yy + zz) / 3, p = Math.Sqrt(((xx - q) * (xx - q) + (yy - q) * (yy - q) + (zz - q) * (zz - q) + 2 * (xy * xy + xz * xz + yz * yz)) / 6); if (p < 1e-9) return (float)(Math.Sqrt(12 * q) * H);
        double a = (xx - q) / p, b = (yy - q) / p, c = (zz - q) / p, d2 = xy / p, e = xz / p, f = yz / p, r = Math.Clamp((a * (b * c - f * f) - d2 * (d2 * c - f * e) + e * (d2 * f - b * e)) / 2, -1, 1);
        return (float)(Math.Sqrt(12 * Math.Max(0, q + 2 * p * Math.Cos(Math.Acos(r) / 3 + Math.Tau / 3))) * H);
    }
    internal int Step(int axis) => axis == 0 ? 1 : axis == 1 ? Nx : Nx * Ny;
    internal P3 Position(int x, int y, int z) => new(Origin.X + x * H, Origin.Y + y * H, Origin.Z + z * H);
    internal static P3 Axis(int axis) => axis == 0 ? new(1, 0, 0) : axis == 1 ? new(0, 1, 0) : new(0, 0, 1);
    private bool HasNeighbour(int x, int y, int z, int axis) => axis == 0 ? x + 1 < Nx : axis == 1 ? y + 1 < Ny : z + 1 < Nz;
    private int NewSlot(int grain, int axis)
    {
        if (crossingCount + 2 > crossings.Length) Array.Resize(ref crossings, crossings.Length * 2);
        int slot = crossingCount; crossingCount += 2; link[grain * 3 + axis] = slot; return slot;
    }
    private void Set(int slot, double t, P3 n, bool cut) => crossings[slot] = new() { T = (float)t, Nx = (float)n.X, Ny = (float)n.Y, Nz = (float)n.Z, IsCut = cut };
    /// <summary>True when the two grains hold together: both are meat and no blade has passed between them.</summary>
    internal bool Linked(int grain, int axis) => link[grain * 3 + axis] == 0 && Inside[grain];
    internal bool Crossed(int grain, int axis) => link[grain * 3 + axis] != 0;
    internal ref readonly Crossing SeenFrom(int grain, int axis, bool highEnd) => ref crossings[link[grain * 3 + axis] + (highEnd ? 1 : 0)];

    /// <summary>
    /// Severs every link crossed by the four-cornered patch a0-b0-b1-a1 that the blade edge swept.
    /// Consecutive patches share an edge; the shared edge gives the same answer to both, so no link slips between them.
    /// </summary>
    /// <param name="only">Cut this lump alone, or every lump when negative.</param>
    public int CutSweep(P3 a0, P3 b0, P3 a1, P3 b1, int only = -1) => CutTriangle(a0, b0, b1, only) + CutTriangle(a0, b1, a1, only);

    private int CutTriangle(P3 a, P3 b, P3 c, int only)
    {
        P3 normal = P3.Cross(b - a, c - a); if (normal.Length < 1e-14) return 0; normal = normal.Unit();
        int severed = 0; Span<int> at = stackalloc int[3];
        for (int axis = 0; axis < 3; axis++)
        {
            // Look along the axis: each lattice line meets the triangle at most once.
            int u = (axis + 1) % 3, v = (axis + 2) % 3; double nw = Get(normal, axis);
            if (Math.Abs(nw) < 1e-9) continue;
            double au = Get(a, u), av = Get(a, v), bu = Get(b, u), bv = Get(b, v), cu = Get(c, u), cv = Get(c, v);
            int u0 = Low(Math.Min(au, Math.Min(bu, cu)), u), u1 = High(Math.Max(au, Math.Max(bu, cu)), u);
            int v0 = Low(Math.Min(av, Math.Min(bv, cv)), v), v1 = High(Math.Max(av, Math.Max(bv, cv)), v);
            for (int iv = v0; iv <= v1; iv++) for (int iu = u0; iu <= u1; iu++)
            {
                double pu = Get(Origin, u) + iu * H, pv = Get(Origin, v) + iv * H;
                bool s0 = Side(au, av, bu, bv, pu, pv), s1 = Side(bu, bv, cu, cv, pu, pv), s2 = Side(cu, cv, au, av, pu, pv);
                if (s0 != s1 || s1 != s2) continue;
                double w = Get(a, axis) - ((pu - au) * Get(normal, u) + (pv - av) * Get(normal, v)) / nw;
                double g = (w - Get(Origin, axis)) / H; int k = (int)Math.Floor(g);
                if (k < 0 || k + 1 >= Count(axis)) continue;
                at[axis] = k; at[u] = iu; at[v] = iv;
                if (Sever(at[0], at[1], at[2], axis, g - k, normal, only)) severed++;
            }
        }
        return severed;
    }

    private bool Sever(int x, int y, int z, int axis, double t, P3 normal, int only)
    {
        int i = Index(x, y, z), j = i + Step(axis); if (!Inside[i] && !Inside[j]) return false;
        bool low = Inside[i] && (only < 0 || Piece[i] == only) && (Allow is null || Allow(i)), high = Inside[j] && (only < 0 || Piece[j] == only) && (Allow is null || Allow(j)); if (!low && !high) return false;
        if (Recording is not null && (!low || !high || !Linked(i, axis))) return false;
        if (Kind is not null && (Kind[i] == MeatLeg.Bone || Kind[j] == MeatLeg.Bone))
        {
            // No blade goes through bone, unless the bone itself is to be parted. Between bone and meat it slides along the bone.
            if (Kind[i] == Kind[j] ? !Sawing : !Unseam(i, axis)) return false; if (Kind[i] != Kind[j]) { if (Allow is not null && Recording is null) Severed.Add((i, axis)); return true; }
        }
        if (Get(normal, axis) < 0) normal *= -1; // from the low grain towards the high grain
        if (Recording is { } stroke) return stroke.Add(i, axis, t, normal, true);
        int slot = link[i * 3 + axis]; bool fresh = slot == 0;
        Bladed = true; if (fresh) { slot = NewSlot(i, axis); Set(slot, t, normal, true); Set(slot + 1, t, normal, true); CutLinks++; if (Allow is not null) Severed.Add((i, axis)); }
        else
        {
            // A second pass through the same gap: each side keeps the face nearest to its own grain.
            if (low && t < crossings[slot].T) Set(slot, t, normal, true);
            if (high && t > crossings[slot + 1].T) Set(slot + 1, t, normal, true);
        }
        MarkDirty(x, y, z); return fresh;
    }

    /// <summary>When set, only grains it accepts are cut. The low ends of freshly severed links are collected in <see cref="Severed"/>.</summary>
    internal Func<int, bool>? Allow;
    /// <summary>While set, a cut right across a bone parts it too.</summary>
    internal bool Sawing;
    internal readonly List<(int Low, int Axis)> Severed = [];

    private readonly Dictionary<int, int[]> some = [];
    /// <summary>Every n-th place of the lattice that held meat at the beginning, in order; most of the lattice is air. Ask Inside as well: meat goes, but none comes.</summary>
    internal int[] Some(int each) { lock (some) { if (some.TryGetValue(each, out var had)) return had; var all = new List<int>(); for (int i = 0; i < Inside.Length; i += each) if (Inside[i]) all.Add(i); return some[each] = [.. all]; } }
    internal void Remove(int i) { if (!Inside[i]) return; Inside[i] = false; GrainCount--; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny)); }

    /// <summary>
    /// Takes out every listed grain whose value is negative. The new faces lie where the value, given at all listed grains, passes zero;
    /// they count as cut faces. Grains that are not listed have the value NaN and are left alone.
    /// </summary>
    internal void TakeOut(IReadOnlyList<int> grains, float[] value)
    {
        foreach (int i in grains) for (int axis = 0; axis < 3; axis++)
        {
            int j = i + Step(axis); if (!Linked(i, axis) || !Inside[j] || float.IsNaN(value[j]) || value[i] < 0 == value[j] < 0) continue;
            int kept = value[i] < 0 ? j : i; var slope = new P3(Slope(kept, 0), Slope(kept, 1), Slope(kept, 2)); if (slope.Length < 1e-9) slope = Axis(axis);
            Sever(i % Nx, i / Nx % Ny, i / (Nx * Ny), axis, Math.Clamp(value[i] / (value[i] - value[j]), .02, .98), slope.Unit(), -1);
        }
        foreach (int i in grains) if (value[i] < 0) Remove(i);
        double Slope(int i, int axis) { int s = Step(axis); double here = value[i], low = value[i - s], high = value[i + s]; return double.IsNaN(low) ? double.IsNaN(high) ? 0 : high - here : double.IsNaN(high) ? here - low : (high - low) / 2; }
    }

    /// <summary>The surface cells touching a link lie in up to four cells around it.</summary>
    private void MarkDirty(int x, int y, int z)
    {
        for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
        {
            int bx = (x + dx) / Block, by = (y + dy) / Block, bz = (z + dz) / Block;
            if (x + dx >= 0 && y + dy >= 0 && z + dz >= 0 && bx < Bx && by < By && bz < Bz) DirtyBlocks[bx + Bx * (by + By * bz)] = true;
        }
    }

    // The same edge is evaluated in one fixed direction, so two triangles sharing it can never both miss a point.
    private static bool Side(double au, double av, double bu, double bv, double pu, double pv)
    {
        bool flip = bu < au || bu == au && bv < av; if (flip) (au, av, bu, bv) = (bu, bv, au, av);
        return (bu - au) * (pv - av) - (bv - av) * (pu - au) >= 0 != flip;
    }
    private int Low(double value, int axis) => Math.Max(0, (int)Math.Floor((value - Get(Origin, axis)) / H));
    private int High(double value, int axis) => Math.Min(Count(axis) - 1, (int)Math.Ceiling((value - Get(Origin, axis)) / H));
    private int Count(int axis) => axis == 0 ? Nx : axis == 1 ? Ny : Nz;
    internal static double Get(P3 p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

    /// <summary>
    /// Finds which grains still hold together. The largest part of a divided lump keeps the lump's number.
    /// Parts smaller than <paramref name="crumb"/> grains are removed. Returns how many grains that cost.
    /// </summary>
    public int FindPieces(int crumb = 0)
    {
        var previousPiece = Piece; Piece = new(Inside.Length, -1); int own = 0; foreach (bool there in Inside) if (there) own++; var queue = new int[own]; // asked for once per lump, not worth keeping
        int sy = Nx, sz = Nx * Ny, removed = 0; var found = new List<(int Id, int Size, int From, int First)>();
        for (int start = 0; start < Inside.Length; start++)
        {
            if (!Inside[start] || Piece[start] >= 0) continue;
            int id = found.Count, head = 0, tail = 0; Piece[start] = id; queue[tail++] = start;
            while (head < tail)
            {
                int i = queue[head++], l = i * 3;
                if (link[l] == 0 && Piece[i + 1] < 0) { Piece[i + 1] = id; queue[tail++] = i + 1; }
                if (link[l + 1] == 0 && Piece[i + sy] < 0) { Piece[i + sy] = id; queue[tail++] = i + sy; }
                if (link[l + 2] == 0 && Piece[i + sz] < 0) { Piece[i + sz] = id; queue[tail++] = i + sz; }
                if (link[l - 3] == 0 && Piece[i - 1] < 0) { Piece[i - 1] = id; queue[tail++] = i - 1; }
                if (link[(i - sy) * 3 + 1] == 0 && Piece[i - sy] < 0) { Piece[i - sy] = id; queue[tail++] = i - sy; }
                if (link[(i - sz) * 3 + 2] == 0 && Piece[i - sz] < 0) { Piece[i - sz] = id; queue[tail++] = i - sz; }
            }
            int size = tail;
            if (tail < crumb)
            {
                for (int n = 0; n < tail; n++) { int i = queue[n]; Inside[i] = false; MarkDirty(i % Nx, i / Nx % Ny, i / (Nx * Ny)); }
                GrainCount -= tail; removed += tail; size = 0; // the crossings around it now separate meat from nothing
            }
            found.Add((id, size, previousPiece[start], start));
        }
        var map = new int[found.Count]; Array.Fill(map, -1); var taken = new HashSet<int>(); Pieces.Clear();
        foreach (var f in found.Where(f => f.Size > 0).OrderByDescending(f => f.Size).ThenBy(f => f.Id))
        {
            bool keeps = f.From >= 0 && taken.Add(f.From); int id = keeps ? f.From : nextPiece++; map[f.Id] = id; Pieces[id] = (f.Size, keeps ? id : f.From);
        }
        for (int z = 0, i = 0; z < Nz; z++) for (int y = 0; y < Ny; y++)
        {
            int row = Bx * (y / Block + By * (z / Block));
            for (int x = 0; x < Nx; x++, i++)
            {
                int now = Piece[i]; if (now < 0) continue;
                now = Piece[i] = map[now]; if (now == previousPiece[i]) continue;
                // A face is filed with the link's low end, which may lie in the block before this grain's.
                DirtyBlocks[row + x / Block] = DirtyBlocks[row + (x - 1) / Block] = true;
                DirtyBlocks[x / Block + Bx * ((y - 1) / Block + By * (z / Block))] = DirtyBlocks[x / Block + Bx * (y / Block + By * ((z - 1) / Block))] = true;
            }
        }
        return removed;
    }
}

/// <summary>An uncut lump: a rounded block with gentle dents, like trimmed haunch rather than a brick.</summary>
public static class MeatShapes
{
    public static readonly P3 Size = new(.24, .10, .16);
    public static double Haunch(P3 p)
    {
        const double round = .032;
        double wave = .0035 * Math.Sin(p.X * 31 + 1.3) * Math.Cos(p.Z * 37 - .4) + .0022 * Math.Sin(p.X * 63 - p.Y * 55 + p.Z * 41);
        double taper = 1 - .22 * (p.X / .12) * (p.X / .12);
        double hx = .114 - round, hy = .046 * taper - round * .9, hz = .076 * (1 - .12 * p.X / .12) - round;
        double qx = Math.Abs(p.X) - hx, qy = Math.Abs(p.Y) - Math.Max(.004, hy), qz = Math.Abs(p.Z) - hz;
        double outside = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2) + Math.Pow(Math.Max(qz, 0), 2));
        return outside + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0) - round + wave;
    }
    public static Func<P3, double> Sphere(double radius) => p => p.Length - radius;
    public static Func<P3, double> Box(double x, double y, double z) => p => Math.Max(Math.Abs(p.X) - x, Math.Max(Math.Abs(p.Y) - y, Math.Abs(p.Z) - z));
}
