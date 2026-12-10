using N = System.Numerics;

namespace Engine.Three;

/// <summary>
/// Triangulates a simple polygon with holes. Each hole is joined to the outline by a two-way cut from its
/// rightmost vertex to a visible outline vertex, which makes one weakly simple polygon; that polygon is then
/// cut into triangles by repeatedly removing a convex corner whose triangle contains no other vertex (an ear).
/// Indices refer to the outline points followed by each hole's points, in the order given.
/// </summary>
internal static class Triangulator
{
    private readonly record struct P(double X, double Y)
    {
        public static P operator -(P a, P b) => new(a.X - b.X, a.Y - b.Y);
    }

    private static double Cross(P a, P b) => a.X * b.Y - a.Y * b.X;

    internal static double Area(IReadOnlyList<N.Vector2> points)
    {
        double sum = 0;
        for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            sum += (double)points[j].X * points[i].Y - (double)points[i].X * points[j].Y;
        return sum / 2;
    }

    /// <summary>Drops a repeated closing point.</summary>
    internal static List<N.Vector2> Open(List<N.Vector2> points)
    {
        while (points.Count > 1 && points[^1] == points[0]) points.RemoveAt(points.Count - 1);
        return points;
    }

    /// <summary>Counter-clockwise triangles as index triples (flattened).</summary>
    internal static List<int> Triangulate(IReadOnlyList<N.Vector2> outer, IReadOnlyList<IReadOnlyList<N.Vector2>> holes)
    {
        var position = new List<P>();
        foreach (var v in outer) position.Add(new(v.X, v.Y));
        var holeRings = new List<List<int>>();
        int offset = outer.Count;
        foreach (var hole in holes)
        {
            foreach (var v in hole) position.Add(new(v.X, v.Y));
            holeRings.Add(Ring(position, offset, hole.Count, counterClockwise: false));
            offset += hole.Count;
        }
        var polygon = Ring(position, 0, outer.Count, counterClockwise: true);
        var triangles = new List<int>();
        if (polygon.Count < 3) return triangles;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in position)
        {
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        double extent = Math.Max(maxX - minX, maxY - minY);
        double epsilon = extent * extent * 1e-13;

        // Join holes from the one reaching furthest right, so earlier cuts never block later ones.
        foreach (var hole in holeRings.Where(h => h.Count >= 3).OrderByDescending(h => h.Max(i => position[i].X)))
            Bridge(position, polygon, hole);
        ClipEars(position, polygon, triangles, epsilon);
        return triangles;
    }

    private static List<int> Ring(List<P> position, int start, int count, bool counterClockwise)
    {
        var ring = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            int index = start + i;
            if (ring.Count > 0 && position[ring[^1]] == position[index]) continue;
            ring.Add(index);
        }
        while (ring.Count > 1 && position[ring[^1]] == position[ring[0]]) ring.RemoveAt(ring.Count - 1);
        double area = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) area += Cross(position[ring[j]], position[ring[i]]);
        if (area > 0 != counterClockwise && area != 0) ring.Reverse();
        return ring;
    }

    private static void Bridge(List<P> position, List<int> polygon, List<int> hole)
    {
        int start = 0;
        for (int i = 1; i < hole.Count; i++)
        {
            P a = position[hole[i]], b = position[hole[start]];
            if (a.X > b.X || a.X == b.X && a.Y < b.Y) start = i;
        }
        var m = position[hole[start]];
        int target = Visible(position, polygon, m);
        var splice = new List<int>(hole.Count + 2);
        for (int k = 0; k <= hole.Count; k++) splice.Add(hole[(start + k) % hole.Count]);
        splice.Add(polygon[target]);
        polygon.InsertRange(target + 1, splice);
    }

    /// <summary>The list position of an outline vertex that the point m can see.</summary>
    private static int Visible(List<P> position, List<int> polygon, P m)
    {
        // Shoot a ray toward +x and find the nearest outline edge it crosses.
        double nearest = double.PositiveInfinity;
        int edge = -1;
        for (int i = 0; i < polygon.Count; i++)
        {
            P a = position[polygon[i]], b = position[polygon[(i + 1) % polygon.Count]];
            if (a.Y == b.Y || m.Y < Math.Min(a.Y, b.Y) || m.Y > Math.Max(a.Y, b.Y)) continue;
            double x = a.X + (m.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
            // Only edges running upward face back toward m: the interior lies on the left of every edge.
            if (x < m.X || x >= nearest || b.Y < a.Y) continue;
            nearest = x;
            edge = i;
        }
        if (edge < 0) return Closest(position, polygon, m);
        int ia = edge, ib = (edge + 1) % polygon.Count;
        P pa = position[polygon[ia]], pb = position[polygon[ib]];
        if (pa.Y == m.Y && pa.X == nearest) return Pick(position, polygon, polygon[ia], m);
        if (pb.Y == m.Y && pb.X == nearest) return Pick(position, polygon, polygon[ib], m);
        int candidate = pa.X > pb.X ? ia : ib;
        var hit = new P(nearest, m.Y);
        var c = position[polygon[candidate]];
        // Another outline vertex inside triangle (m, hit, c) may block the view; take the one closest in angle to the ray.
        int best = polygon[candidate];
        double bestTangent = Math.Abs(c.Y - m.Y) / Math.Max(c.X - m.X, 1e-300), bestDistance = Distance(c, m);
        for (int i = 0; i < polygon.Count; i++)
        {
            var p = position[polygon[i]];
            if (p.X < m.X || !Inside(m, hit, c, p) && !Inside(m, c, hit, p)) continue;
            if (p == c) continue;
            double tangent = Math.Abs(p.Y - m.Y) / Math.Max(p.X - m.X, 1e-300), distance = Distance(p, m);
            if (tangent < bestTangent || tangent == bestTangent && distance < bestDistance)
            {
                best = polygon[i];
                bestTangent = tangent;
                bestDistance = distance;
            }
        }
        return Pick(position, polygon, best, m);
    }

    private static double Distance(P a, P b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static int Closest(List<P> position, List<int> polygon, P m)
    {
        int best = 0;
        for (int i = 1; i < polygon.Count; i++)
            if (Distance(position[polygon[i]], m) < Distance(position[polygon[best]], m)) best = i;
        return Pick(position, polygon, polygon[best], m);
    }

    /// <summary>A vertex may appear twice after earlier cuts; use the occurrence whose interior corner contains m.</summary>
    private static int Pick(List<P> position, List<int> polygon, int vertex, P m)
    {
        int first = -1;
        for (int j = 0; j < polygon.Count; j++)
        {
            if (polygon[j] != vertex && position[polygon[j]] != position[vertex]) continue;
            if (first < 0) first = j;
            P v = position[polygon[j]], prev = position[polygon[(j - 1 + polygon.Count) % polygon.Count]],
                next = position[polygon[(j + 1) % polygon.Count]];
            P d = m - v, toNext = next - v, toPrev = prev - v;
            bool convex = Cross(v - prev, next - v) >= 0;
            bool inside = convex
                ? Cross(toNext, d) >= 0 && Cross(d, toPrev) >= 0
                : !(Cross(toPrev, d) > 0 && Cross(d, toNext) > 0);
            if (inside) return j;
        }
        return Math.Max(first, 0);
    }

    /// <summary>True when p lies inside or on the counter-clockwise triangle abc.</summary>
    private static bool Inside(P a, P b, P c, P p)
        => Cross(b - a, p - a) >= 0 && Cross(c - b, p - b) >= 0 && Cross(a - c, p - c) >= 0;

    private static void ClipEars(List<P> position, List<int> polygon, List<int> triangles, double epsilon)
    {
        var v = new List<int>(polygon);
        int cursor = 0;
        while (v.Count > 3)
        {
            int count = v.Count;
            int found = -1;
            for (int step = 0; step < count && found < 0; step++)
            {
                int i = (cursor + step) % count;
                if (IsEar(position, v, i, epsilon)) found = i;
            }
            if (found < 0)
            {
                // No clean ear: drop a flat corner, else cut the sharpest convex corner so the loop always ends.
                int flat = -1, convex = -1;
                double bestCross = 0;
                for (int i = 0; i < count; i++)
                {
                    double cross = CornerCross(position, v, i);
                    if (Math.Abs(cross) <= epsilon) { flat = i; break; }
                    if (cross > bestCross) { bestCross = cross; convex = i; }
                }
                if (flat >= 0) { v.RemoveAt(flat); cursor = flat; continue; }
                if (convex < 0) return;
                found = convex;
            }
            int c = v.Count;
            triangles.Add(v[(found - 1 + c) % c]);
            triangles.Add(v[found]);
            triangles.Add(v[(found + 1) % c]);
            v.RemoveAt(found);
            cursor = found % v.Count;
        }
        if (v.Count == 3 && CornerCross(position, v, 1) > epsilon)
        {
            triangles.Add(v[0]);
            triangles.Add(v[1]);
            triangles.Add(v[2]);
        }
    }

    private static double CornerCross(List<P> position, List<int> v, int i)
    {
        int c = v.Count;
        P a = position[v[(i - 1 + c) % c]], b = position[v[i]], d = position[v[(i + 1) % c]];
        return Cross(b - a, d - b);
    }

    private static bool IsEar(List<P> position, List<int> v, int i, double epsilon)
    {
        int c = v.Count;
        int ia = (i - 1 + c) % c, ic = (i + 1) % c;
        P a = position[v[ia]], b = position[v[i]], d = position[v[ic]];
        if (Cross(b - a, d - b) <= epsilon) return false;
        for (int j = 0; j < c; j++)
        {
            if (j == ia || j == i || j == ic) continue;
            var p = position[v[j]];
            if (p == a || p == b || p == d) continue;
            if (Inside(a, b, d, p)) return false;
        }
        return true;
    }
}
