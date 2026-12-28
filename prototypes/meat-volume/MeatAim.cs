using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// What the eye needs before a finger acts: the outline of a lump in the picture.
/// Places are parts of the picture, 0 to 1 across and down.
/// </summary>
internal sealed class MeatAim
{
    private const int Wide = 240, High = 135, Rim = 14, Nx = Wide + 2 * Rim, Ny = High + 2 * Rim; private readonly bool[] on = new bool[Nx * Ny];
    /// <summary>The outline, closed, not too many corners; empty when nothing is in the picture.</summary>
    public Vector2[] Outline { get; } = [];
    public MeatAim(IEnumerable<Vector2> points)
    {
        int x0 = Nx, y0 = Ny, x1 = 0, y1 = 0; var seen = new bool[Nx * Ny]; foreach (var p in points) { int x = (int)MathF.Floor(p.X * Wide) + Rim, y = (int)MathF.Floor(p.Y * High) + Rim; if (x > 2 && y > 2 && x < Nx - 3 && y < Ny - 3) { seen[y * Nx + x] = true; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); } }
        if (x1 == 0) return; var box = (Math.Max(1, x0 - 3), Math.Max(1, y0 - 3), Math.Min(Nx - 2, x1 + 3), Math.Min(Ny - 2, y1 + 3)); // only where there is meat
        // Points of the surface lie apart when the eye is close: gaps are closed, then the shape is brought back to its size.
        var grown = Grow(Grow(seen, true, box), true, box); var shape = Grow(Grow(grown, false, box), false, box); var group = new int[shape.Length]; int best = 0, most = 0, groups = 0; var queue = new Queue<int>(); int[] near = [1, -1, Nx, -Nx];
        for (int i = 0; i < shape.Length; i++) { if (!shape[i] || group[i] != 0) continue; group[i] = ++groups; queue.Enqueue(i); int many = 0; while (queue.TryDequeue(out int k)) { many++; foreach (int d in near) if (shape[k + d] && group[k + d] == 0) { group[k + d] = groups; queue.Enqueue(k + d); } } if (many > most) (best, most) = (groups, many); }
        if (most < 3) return; for (int i = 0; i < on.Length; i++) on[i] = group[i] == best; Outline = Trace();
    }
    // Prefer a point well inside the loop, even for an uneven or concave stroke.
    internal static Vector2 Interior(Vector2[] line)
    {
        var aspect = new Vector2(16f / 9, 1);
        Vector2 low = line[0], high = low;
        foreach (var p in line) { low = Vector2.Min(low, p); high = Vector2.Max(high, p); }
        Vector2 best = (low + high) * .5f;
        float far = 0;
        for (int y = 1; y < 16; y++) for (int x = 1; x < 16; x++)
        {
            Vector2 p = low + (high - low) * new Vector2(x, y) / 16;
            float nearest = float.MaxValue; bool inside = false;
            Vector2 a = line[^1];
            foreach (Vector2 b in line)
            {
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < float.Lerp(a.X, b.X, (p.Y - a.Y) / (b.Y - a.Y))) inside = !inside;
                var v = (b - a) * aspect; var d = (p - a) * aspect;
                nearest = Math.Min(nearest, (d - v * Math.Clamp(Vector2.Dot(v, d) / Math.Max(1e-12f, v.LengthSquared()), 0, 1)).LengthSquared());
                a = b;
            }
            if (inside && nearest > far) (far, best) = (nearest, p);
        }
        return best;
    }

    private static bool[] Grow(bool[] from, bool more, (int X0, int Y0, int X1, int Y1) box) { var to = new bool[from.Length]; for (int y = box.Y0; y <= box.Y1; y++) for (int x = box.X0; x <= box.X1; x++) { int i = y * Nx + x; to[i] = more ? from[i] || from[i - 1] || from[i + 1] || from[i - Nx] || from[i + Nx] : from[i] && from[i - 1] && from[i + 1] && from[i - Nx] && from[i + Nx]; } return to; }
    private static Vector2 At(Vector2 cell) => new((cell.X - Rim) / Wide, (cell.Y - Rim) / High);
    /// <summary>Walks along the edges between cells, the shape always on the right hand.</summary>
    private Vector2[] Trace()
    {
        int first = Array.IndexOf(on, true), x = first % Nx, y = first / Nx, sx = x, sy = y, dx = 1, dy = 0; var path = new List<Vector2>(); bool In(int a, int b) => on[b * Nx + a];
        do
        {
            path.Add(new(x, y)); x += dx; y += dy; // cells ahead of this corner, to the left and to the right of the way
            var (left, right) = (dx, dy) switch { (1, 0) => (In(x, y - 1), In(x, y)), (0, 1) => (In(x, y), In(x - 1, y)), (-1, 0) => (In(x - 1, y), In(x - 1, y - 1)), _ => (In(x - 1, y - 1), In(x, y - 1)) };
            if (!right) (dx, dy) = (-dy, dx); else if (left) (dx, dy) = (dy, -dx);
        } while ((x != sx || y != sy) && path.Count < 4000);
        for (int round = 0; round < 4; round++) { var from = path.ToArray(); for (int n = 0; n < from.Length; n++) path[n] = (from[(n + from.Length - 1) % from.Length] + from[n] * 2 + from[(n + 1) % from.Length]) / 4; }
        int step = Math.Max(2, (path.Count + 119) / 120); return [.. path.Where((_, n) => n % step == 0).Select(At)];
    }
}

/// <summary>What a drawn line would do to the lumps it meets, seen from above. Lengths in metres.</summary>
internal sealed class MeatLine
{
    /// <summary>One lump: some of its grains, how much each stands for, and between which heights it lies.</summary>
    internal sealed record Lump(int Grain, Vector2[] At, float Each, float Low, float High);
    /// <summary>A lump that parts: from where to where along the line, the weight on either side and the middle of either side.</summary>
    internal readonly record struct Part(Lump Of, float From, float To, float Left, float Right, Vector2 LeftAt, Vector2 RightAt);
    public Vector2 Start { get; } public Vector2 Way { get; } public Vector2 Side { get; } public float Length { get; } public List<Part> Parts { get; } = [];
    /// <summary>Every lump that the line really enters is parted from edge to edge; one that it only grazes is left alone.</summary>
    public MeatLine(Vector2 a, Vector2 b, IEnumerable<Lump> lumps)
    {
        Start = a; Length = Vector2.Distance(a, b); if (Length < .004f) return; Way = (b - a) / Length; Side = new(-Way.Y, Way.X);
        foreach (var lump in lumps)
        {
            float from = float.MaxValue, to = float.MinValue; int left = 0, right = 0; Vector2 l = default, r = default;
            foreach (var p in lump.At) { var d = p - a; float off = Vector2.Dot(d, Side); if (off > 0) { left++; l += p; } else { right++; r += p; } if (MathF.Abs(off) < .003f) { float along = Vector2.Dot(d, Way); from = Math.Min(from, along); to = Math.Max(to, along); } }
            if (left * lump.Each < 1 || right * lump.Each < 1 || to <= from) continue; float on = Math.Min(to, Length) - Math.Max(from, 0); if (on < Math.Min(.010f, (to - from) * .3f)) continue;
            Parts.Add(new(lump, from, to, left * lump.Each, right * lump.Each, l / left, r / right));
        }
    }
    public Vector2 At(float along) => Start + Way * along;
}
