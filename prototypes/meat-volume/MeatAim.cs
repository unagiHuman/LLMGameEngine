using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// What the eye needs before a finger acts: the outline of a lump in the picture.
/// Places are parts of the picture, 0 to 1 across and down.
/// </summary>
internal sealed class MeatAim
{
    private const int Wide = 240, High = 135, Rim = 14, Nx = Wide + 2 * Rim, Ny = High + 2 * Rim;
    private const int Words = (Nx + 63) / 64, Stride = Words * 64;
    private readonly ulong[] pixels = new ulong[Words * Ny];
    public Vector2[] Outline { get; private set; } = [];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Plot(Vector3 point, in Matrix4x4 view)
    {
        var c = Vector4.Transform(new Vector4(point, 1), view);
        int x = (int)MathF.Floor((c.X / c.W * .5f + .5f) * Wide) + Rim;
        int y = (int)MathF.Floor((c.Y / c.W * .5f + .5f) * High) + Rim;
        if (x > 2 && y > 2 && x < Nx - 3 && y < Ny - 3)
            pixels[y * Words + (x >> 6)] |= 1UL << (x & 63);
    }

    // Close the same two-pixel gaps, 64 pixels at once. The three-pixel margin
    // keeps both outside columns empty even on the second expansion.
    private static void Grow(ulong[] from, ulong[] to, bool more)
    {
        for (int i = Words; i < from.Length - Words; i++)
        {
            ulong p = from[i], left = p << 1 | from[i - 1] >> 63, right = p >> 1 | from[i + 1] << 63;
            to[i] = more ? p | left | right | from[i - Words] | from[i + Words]
                         : p & left & right & from[i - Words] & from[i + Words];
        }
    }

    internal void Finish()
    {
        var group = new ulong[pixels.Length];
        Grow(pixels, group, true); Grow(group, pixels, true);
        Grow(pixels, group, false); Grow(group, pixels, false);

        // Four neighbours, first in scan order on a tie. Clear a pixel as it enters the queue.
        var best = new ulong[pixels.Length];
        int first = -1, most = 0;
        var queue = new Queue<int>();
        for (int i = Words; i < pixels.Length - Words; i++)
        {
            while (pixels[i] != 0)
            {
                int start = i * 64 + BitOperations.TrailingZeroCount(pixels[i]), many = 0;
                Array.Clear(group);
                Visit(start);
                while (queue.TryDequeue(out int k))
                {
                    group[k >> 6] |= 1UL << (k & 63);
                    many++;
                    Visit(k + 1); Visit(k - 1); Visit(k + Stride); Visit(k - Stride);
                }
                if (many > most) { (best, group) = (group, best); first = start; most = many; }
            }
        }
        if (most >= 3) Outline = Trace(best, first);

        void Visit(int k)
        {
            ulong bit = 1UL << (k & 63);
            ref ulong word = ref pixels[k >> 6];
            if ((word & bit) == 0) return;
            word ^= bit;
            queue.Enqueue(k);
        }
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

    private static Vector2 At(Vector2 cell) => new((cell.X - Rim) / Wide, (cell.Y - Rim) / High);
    /// <summary>Walks along the edges between cells, the shape always on the right hand.</summary>
    private static Vector2[] Trace(ulong[] on, int first)
    {
        int x = first % Stride, y = first / Stride, sx = x, sy = y, dx = 1, dy = 0;
        var path = new List<Vector2>();
        bool In(int a, int b) => (on[b * Words + (a >> 6)] & (1UL << (a & 63))) != 0;
        do
        {
            path.Add(new(x, y)); x += dx; y += dy; // cells ahead of this corner, to the left and to the right of the way
            var (left, right) = (dx, dy) switch { (1, 0) => (In(x, y - 1), In(x, y)), (0, 1) => (In(x, y), In(x - 1, y)), (-1, 0) => (In(x - 1, y), In(x - 1, y - 1)), _ => (In(x - 1, y - 1), In(x, y - 1)) };
            if (!right) (dx, dy) = (-dy, dx); else if (left) (dx, dy) = (dy, -dx);
        } while ((x != sx || y != sy) && path.Count < 4000);
        for (int round = 0; round < 4; round++)
        {
            var before = path[^1]; var start = path[0];
            for (int n = 0; n < path.Count; n++)
            {
                var current = path[n];
                path[n] = (before + current * 2 + (n + 1 == path.Count ? start : path[n + 1])) / 4;
                before = current;
            }
        }
        int step = Math.Max(2, (path.Count + 119) / 120);
        var outline = new Vector2[(path.Count + step - 1) / step];
        for (int i = 0; i < outline.Length; i++) outline[i] = At(path[i * step]);
        return outline;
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
