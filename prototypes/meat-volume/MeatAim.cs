using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// What the eye needs before a finger acts: the outline of a lump in the picture, and the stretch of a drawn line that lies on it.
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
    public bool Has(Vector2 p) { int x = (int)MathF.Floor(p.X * Wide) + Rim, y = (int)MathF.Floor(p.Y * High) + Rim; return x >= 0 && y >= 0 && x < Nx && y < Ny && on[y * Nx + x]; }
    /// <summary>How far a place is from the lump, in heights of the picture.</summary>
    public float Far(Vector2 p)
    {
        float least = 9; for (int y = 0; y < Ny; y++) for (int x = 0; x < Nx; x++) if (on[y * Nx + x]) least = Math.Min(least, ((At(new(x + .5f, y + .5f)) - p) * Tall).LengthSquared()); return MathF.Sqrt(least);
    }
    private static readonly Vector2 Tall = new(16f / 9, 1);
    /// <summary>
    /// The cut that a drawn line means. An end that stops short of the edge by less than <paramref name="reach"/> heights of the picture is led to the edge, so that no bridge of meat stays;
    /// one that stops deep inside stays there. Null when the line does not meet the lump.
    /// </summary>
    public (Vector2 A, Vector2 B)? Cut(Vector2 a, Vector2 b, float reach = .13f)
    {
        const float step = .003f, over = .025f; var way = (b - a) * Tall; float length = way.Length(); if (length < .01f) return null; way /= length; Vector2 On(float s) => a + way * s / Tall; float first = float.NaN, last = float.NaN;
        for (float s = 0; s <= length; s += step) if (Has(On(s))) { if (float.IsNaN(first)) first = s; last = s; }
        if (float.IsNaN(first)) return null; float Lead(float from, float sign) { for (float s = 0; s <= reach; s += step) if (!Has(On(from + sign * s))) return from + sign * (s + over); return from; }
        return (On(Lead(first, -1)), On(Lead(last, 1)));
    }
}
