using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>A drawn point in the uncut shape. Points on a cut face carry the blade's own direction. Anchor is the grain it moves with.</summary>
public readonly record struct SurfaceVertex(Vector3 Position, Vector3 Normal, bool IsCut, int Anchor)
{
    // Keep the face tag beside the cut flag in the existing padding.
    public bool IsCut { get; init; } = IsCut;
    internal byte Saw { get; init; }
    public int Anchor { get; init; } = Anchor;
}

/// <summary>The faces of one lump inside one block. Four indices per quad, outward side counter-clockwise.</summary>
public sealed class SurfacePatch
{
    internal SurfacePatch Fork() => (SurfacePatch)MemberwiseClone();
    public readonly List<SurfaceVertex> Vertices = [];
    public readonly List<ushort> Quads = []; /* a block has at most 12,288 corners */
    /// <summary>The points as drawn, a little uneven. Made once per patch, for the picture only.</summary>
    internal (SurfaceVertex[] Points, Vector2[] Tissue)? Drawn;
}

/// <summary>
/// Draws the boundary of every lump. A cell is the cube between eight grains. Grains in a cell that hold together
/// share one surface point, placed where the remembered faces meet, so blade faces stay flat and their rims stay sharp.
/// Each lump gets its own points: two sides of a cut never share one.
/// </summary>
public sealed partial class MeatSurface(MeatVolume volume)
{
    // Cell corners are numbered by bits x=1, y=2, z=4. The 12 cell edges: low corner and axis.
    private static readonly (int Corner, int Axis)[] Edges =
        [(0, 0), (2, 0), (4, 0), (6, 0), (0, 1), (1, 1), (4, 1), (5, 1), (0, 2), (1, 2), (2, 2), (3, 2)];
    private Dictionary<(int Block, int Piece), SurfacePatch> patches = [];
    private Dictionary<int, List<int>> blockPieces = [];
    public IReadOnlyDictionary<(int Block, int Piece), SurfacePatch> Patches => patches;
    /// <summary>How far, in grains, a point may leave its cell to reach the true rim of a thin wedge.</summary>
    public double Reach { get; init; } = 1;
    /// <summary>Patches replaced by the last update, for copies kept elsewhere such as GPU meshes.</summary>
    public HashSet<(int Block, int Piece)> Changed { get; private set; } = [];
    /// <summary>All that changed since the picture was last made; between two pictures a quick knife makes many cuts.</summary>
    internal HashSet<(int Block, int Piece)> Undrawn { get; private set; } = [];

    /// <summary>Rebuilds only the blocks touched by cuts since the last call. Returns how many.</summary>
    public int Update()
    {
        Changed.Clear(); var list = new List<int>(); for (int n = 0; n < volume.DirtyBlocks.Length; n++) if (volume.DirtyBlocks[n]) list.Add(n);
        int[] blocks = [.. list]; Array.Clear(volume.DirtyBlocks);
        var built = new Dictionary<int, SurfacePatch>[blocks.Length];
        Team.Each(blocks.Length, n => built[n] = BuildBlock(blocks[n]));
        for (int n = 0; n < blocks.Length; n++)
        {
            if (blockPieces.Remove(blocks[n], out var old)) foreach (int p in old) { patches.Remove((blocks[n], p)); Changed.Add((blocks[n], p)); }
            if (built[n].Count == 0) continue;
            blockPieces[blocks[n]] = [.. built[n].Keys]; foreach (var (p, patch) in built[n]) { patches[(blocks[n], p)] = patch; Changed.Add((blocks[n], p)); }
        }
        Undrawn.UnionWith(Changed); return blocks.Length;
    }

    public void InvalidateAll() => Array.Fill(volume.DirtyBlocks, true);

    [ThreadStatic] private static (byte[] Parts, Vector3[] Points, Vector3[] Smooth, bool[] Done, int[] Anchors)? scratch;

    private Dictionary<int, SurfacePatch> BuildBlock(int block)
    {
        var v = volume; const int B = MeatVolume.Block; var result = new Dictionary<int, SurfacePatch>(); var shared = new Dictionary<(int Piece, int Point, bool Cut, byte Saw), int>();
        int x0 = block % v.Bx * B, y0 = block / v.Bx % v.By * B, z0 = block / (v.Bx * v.By) * B;
        // Cells x0-1 .. x0+B-1 surround every link that starts in this block.
        const int S = B + 1; scratch ??= (new byte[S * S * S * 8], new Vector3[S * S * S * 8], new Vector3[S * S * S * 16], new bool[S * S * S], new int[S * S * S * 8]);
        var (parts, points, smooth, done, anchors) = scratch.Value; Array.Clear(done);
        for (int z = z0; z < Math.Min(z0 + B, v.Nz); z++) for (int y = y0; y < Math.Min(y0 + B, v.Ny); y++) for (int x = x0; x < Math.Min(x0 + B, v.Nx); x++)
        {
            int i = v.Index(x, y, z);
            for (int axis = 0; axis < 3; axis++)
            {
                if (axis == 0 && x + 1 >= v.Nx || axis == 1 && y + 1 >= v.Ny || axis == 2 && z + 1 >= v.Nz) continue;
                int j = i + v.Step(axis); if (!v.Inside[i] && !v.Inside[j] || v.Linked(i, axis) && v.Inside[j] || v.Shut(i, axis)) continue;
                if (v.Inside[i]) Face(i, x, y, z, axis, false);
                if (v.Inside[j]) Face(i, x, y, z, axis, true);
            }
        }
        foreach (var made in result.Values) { made.Vertices.TrimExcess(); made.Quads.TrimExcess(); }
        return result;

        void Face(int i, int x, int y, int z, int axis, bool highEnd)
        {
            ref readonly var crossing = ref v.SeenFrom(i, axis, highEnd);
            int u = (axis + 1) % 3, w = (axis + 2) % 3; Span<int> corner = stackalloc int[4], cell = stackalloc int[3];
            for (int n = 0; n < 4; n++)
            {
                // Around the link, counter-clockwise seen from its high end.
                int du = n is 1 or 2 ? 0 : -1, dw = n is 2 or 3 ? 0 : -1;
                cell[0] = x; cell[1] = y; cell[2] = z; cell[u] += du; cell[w] += dw;
                corner[n] = Point(cell[0], cell[1], cell[2], (du < 0 ? 1 << u : 0) | (dw < 0 ? 1 << w : 0) | (highEnd ? 1 << axis : 0));
            }
            if (highEnd) (corner[1], corner[3]) = (corner[3], corner[1]);
            int piece = v.Piece[highEnd ? i + v.Step(axis) : i];
            if (!result.TryGetValue(piece, out var patch)) result[piece] = patch = new();
            var normal = new Vector3(crossing.Nx, crossing.Ny, crossing.Nz); bool cut = crossing.IsCut; if (cut && highEnd) normal = -normal;
            foreach (int c in corner)
            {
                var mean = smooth[c * 2 + (cut ? 1 : 0)]; mean = mean.LengthSquared() > 0 ? Vector3.Normalize(mean) : normal;
                if (Vector3.Dot(mean, normal) < (crossing.Rounded ? .12f : .9f)) { patch.Quads.Add((ushort)patch.Vertices.Count); patch.Vertices.Add(new(points[c], normal, cut, anchors[c]) { Saw = crossing.Saw }); continue; } // two blade faces meet: keep the edge hard
                if (!shared.TryGetValue((piece, c, cut, crossing.Saw), out int index)) { shared[(piece, c, cut, crossing.Saw)] = index = patch.Vertices.Count; patch.Vertices.Add(new(points[c], mean, cut, anchors[c]) { Saw = crossing.Saw }); }
                patch.Quads.Add((ushort)index);
            }
        }

        int Point(int cx, int cy, int cz, int bit)
        {
            int c = cx - x0 + 1 + S * (cy - y0 + 1 + S * (cz - z0 + 1));
            if (!done[c]) { SolveCell(cx, cy, cz, parts.AsSpan(c * 8, 8), points.AsSpan(c * 8, 8), smooth.AsSpan(c * 16, 16)); done[c] = true; }
            int g = parts[c * 8 + bit]; anchors[c * 8 + g] = v.Index(cx + (g & 1), cy + (g >> 1 & 1), cz + (g >> 2)); return c * 8 + g;
        }
    }

    /// <summary>Groups the eight grains of a cell and finds one surface point for each group.</summary>
    private void SolveCell(int cx, int cy, int cz, Span<byte> part, Span<Vector3> point, Span<Vector3> smooth)
    {
        var v = volume; Span<int> grain = stackalloc int[8]; smooth.Clear();
        for (int n = 0; n < 8; n++) { part[n] = (byte)n; grain[n] = v.Index(cx + (n & 1), cy + (n >> 1 & 1), cz + (n >> 2)); }
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var (low, axis) in Edges)
            {
                int high = low | 1 << axis; if (part[low] == part[high] || !v.Linked(grain[low], axis) || !v.Inside[grain[high]]) continue;
                byte m = Math.Min(part[low], part[high]); part[low] = part[high] = m; changed = true;
            }
        }
        P3 origin = v.Position(cx, cy, cz); Span<double> q = stackalloc double[6];
        for (int group = 0; group < 8; group++)
        {
            if (part[group] != group || !v.Inside[grain[group]]) continue;
            // Least squares over the remembered faces, pulled weakly to their mean. Unit: one grain spacing.
            q.Clear(); P3 mean = default, rhs = default; int count = 0; bool rounded = false;
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var (low, axis) in Edges)
                {
                    int high = low | 1 << axis; if (v.Linked(grain[low], axis) && v.Inside[grain[high]]) continue;
                    for (int end = 0; end < 2; end++)
                    {
                        int g = end == 0 ? low : high; if (part[g] != group || !v.Inside[grain[g]]) continue;
                        ref readonly var c = ref v.SeenFrom(grain[low], axis, end == 1);
                        var p = new P3(low & 1, low >> 1 & 1, low >> 2) + MeatVolume.Axis(axis) * c.T;
                        if (pass == 0) { rounded |= c.Rounded; mean += p; count++; var facing = new Vector3(c.Nx, c.Ny, c.Nz); smooth[group * 2 + (c.IsCut ? 1 : 0)] += c.IsCut && end == 1 ? -facing : facing; continue; }
                        double d = c.Nx * (p.X - mean.X) + c.Ny * (p.Y - mean.Y) + c.Nz * (p.Z - mean.Z);
                        q[0] += c.Nx * c.Nx; q[1] += c.Nx * c.Ny; q[2] += c.Nx * c.Nz; q[3] += c.Ny * c.Ny; q[4] += c.Ny * c.Nz; q[5] += c.Nz * c.Nz;
                        rhs += new P3(c.Nx * d, c.Ny * d, c.Nz * d);
                    }
                }
                if (pass == 0) { if (count == 0) break; mean *= 1.0 / count; }
            }
            if (count == 0) continue;
            // At a curved joint a sharp plane intersection would make spikes.
            double pull = rounded ? .24 : .001; double a = q[0] + pull, b = q[1], cc = q[2], e = q[3] + pull, f = q[4], k = q[5] + pull;
            double A = e * k - f * f, B = cc * f - b * k, C = b * f - cc * e, det = a * A + b * B + cc * C;
            var move = new P3(A * rhs.X + B * rhs.Y + C * rhs.Z, B * rhs.X + (a * k - cc * cc) * rhs.Y + (b * cc - a * f) * rhs.Z,
                C * rhs.X + (b * cc - a * f) * rhs.Y + (a * e - b * b) * rhs.Z) * (1 / det);
            var at = mean + move; double lo = -Reach, hi = 1 + Reach;
            // Shorten the move instead of clamping each axis: a shortened move stays on a shared flat face.
            double keep = 1; for (int axis = 0; axis < 3; axis++)
            { double m = MeatVolume.Get(mean, axis), s = MeatVolume.Get(move, axis); if (m + s > hi) keep = Math.Min(keep, (hi - m) / s); else if (m + s < lo) keep = Math.Min(keep, (lo - m) / s); }
            if (keep < 1) at = mean + move * keep;
            var world = (origin + at * v.H).ToVector3();
            // Paired rims share one point even where cut and grown faces meet.
            if (v.DrawnHunt && smooth[group * 2 + 1] is var blade && blade.LengthSquared() > .1f)
                world -= Vector3.Normalize(blade) * (rounded ? .00035f : .00095f);
            for (int n = 0; n < 8; n++) if (part[n] == group) point[n] = world;
        }
    }
}
