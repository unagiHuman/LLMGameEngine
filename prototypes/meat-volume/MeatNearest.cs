using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>Finds the point of a surface that lies nearest to a place, the first one of equals, without asking all of them: they are filed in cubes of 6 mm and the cubes are opened from the inside out.</summary>
internal sealed class MeatNearest
{
    private const float Cube = .006f; private readonly SurfaceVertex[] all; private readonly Dictionary<(int, int, int), List<int>> filed = [];
    internal MeatNearest(SurfaceVertex[] all)
    {
        this.all = all; for (int n = 0; n < all.Length; n++) { var p = all[n].Position; if (!filed.TryGetValue(Of(p), out var own)) filed[Of(p)] = own = []; own.Add(n); }
    }
    private static (int, int, int) Of(Vector3 p) => ((int)MathF.Floor(p.X / Cube), (int)MathF.Floor(p.Y / Cube), (int)MathF.Floor(p.Z / Cube));
    internal SurfaceVertex To(Vector3 p)
    {
        var (x, y, z) = Of(p); int best = -1; float near = float.MaxValue;
        for (int ring = 0; ring < 12; ring++)
        {
            // Whatever lies further out than the last ring is at least that many cubes away.
            if (best >= 0 && near < (ring - 1) * Cube * ((ring - 1) * Cube)) return all[best];
            for (int i = -ring; i <= ring; i++) for (int j = -ring; j <= ring; j++) for (int k = -ring; k <= ring; k += Math.Abs(i) == ring || Math.Abs(j) == ring || ring == 0 ? 1 : 2 * ring)
                if (filed.TryGetValue((x + i, y + j, z + k), out var own)) foreach (int n in own) { float d = Vector3.DistanceSquared(all[n].Position, p); if (d < near || d == near && n < best) (near, best) = (d, n); }
        }
        // Far from everything: ask them all.
        best = 0; near = float.MaxValue; for (int n = 0; n < all.Length; n++) { float d = Vector3.DistanceSquared(all[n].Position, p); if (d < near) (near, best) = (d, n); } return all[best];
    }
}
