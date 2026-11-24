using System.Numerics;
using Engine.Rendering;

namespace Engine.Assets;

public static partial class PrimitiveFactory
{
    /// <summary>Extrude a sampled XY contour and its holes along positive Z. Curves can be sampled before calling.</summary>
    public static PrimitiveAsset Extrude(string id, IReadOnlyList<Vector2>? contour = null,
        IReadOnlyList<IReadOnlyList<Vector2>>? holes = null, float depth = 1, bool bevelEnabled = true,
        float bevelThickness = .2f, float? bevelSize = null, int bevelSegments = 3, int steps = 1, float bevelOffset = 0)
    {
        const PrimitiveKind kind = PrimitiveKind.Extrude;
        contour ??= [new(.5f,.5f), new(-.5f,.5f), new(-.5f,-.5f), new(.5f,-.5f)];
        holes ??= [];
        CheckDimension(kind, depth, nameof(depth));
        float size = bevelSize ?? bevelThickness - .1f;
        if (bevelEnabled)
        {
            CheckDimension(kind, bevelThickness, nameof(bevelThickness), allowZero: true);
            if (!float.IsFinite(size + bevelOffset))
                throw new AssetImportException("PRIMITIVE_DIMENSION", "Extrude.bevel", "Expected finite bevel size and offset.");
        }
        int bevels = bevelEnabled ? bevelSegments : 0;
        long OutlineCount(IReadOnlyList<Vector2> p) => p.Count - (p.Count > 1 && p[0] == p[^1] ? 1L : 0);
        long outlineCount = OutlineCount(contour);
        foreach (var hole in holes) outlineCount += OutlineCount(hole);
        decimal count = 6m * (outlineCount * ((decimal)steps + 2m * bevels + 1) + 2L * holes.Count - 2);
        CheckSurface(kind, count, count, steps >= 1 && bevels >= 0 && outlineCount >= 3);
        var rings = new Vector2[holes.Count + 1][];
        rings[0] = Outline(contour, clockwise: true);
        for (int i = 0; i < holes.Count; i++) rings[i + 1] = Outline(holes[i], clockwise: false);
        var points = rings.SelectMany(r => r).ToArray();
        var offsets = new int[rings.Length + 1];
        for (int i = 0; i < rings.Length; i++) offsets[i + 1] = offsets[i] + rings[i].Length;
        Vector2[] bevelDirections = bevelEnabled ? rings.SelectMany(BevelDirections).ToArray() : new Vector2[points.Length];
        var capPoints = new Vector2[points.Length];
        float capOffset = bevelEnabled ? bevels == 0 ? size + bevelOffset : bevelOffset : 0;
        for (int i = 0; i < points.Length; i++) capPoints[i] = points[i] + capOffset * bevelDirections[i];
        var cap = TriangulateExtrusion(capPoints, offsets);

        var vertices = new List<ForwardVertex>((int)count);
        var indices = new List<uint>((int)count);
        int last = steps + 2 * bevels;
        Vector3[] previous = Layer(0);
        foreach (var (a, b, c) in cap)
            Face(previous[c], previous[b], previous[a], CapUv(previous[c]), CapUv(previous[b]), CapUv(previous[a]));
        for (int row = 1; row <= last; row++)
        {
            Vector3[] current = Layer(row);
            for (int ring = 0; ring < rings.Length; ring++)
            for (int i = offsets[ring]; i < offsets[ring + 1]; i++)
            {
                int j = i + 1 == offsets[ring + 1] ? offsets[ring] : i + 1;
                Vector3 a = previous[j], b = previous[i], c = current[i], d = current[j];
                bool useX = MathF.Abs(a.X - b.X) >= MathF.Abs(a.Y - b.Y);
                Vector2 Uv(Vector3 p) => new(useX ? p.X : p.Y, p.Z);
                Face(a, b, d, Uv(a), Uv(b), Uv(d));
                Face(b, c, d, Uv(b), Uv(c), Uv(d));
            }
            previous = current;
        }
        foreach (var (a, b, c) in cap)
            Face(previous[a], previous[b], previous[c], CapUv(previous[a]), CapUv(previous[b]), CapUv(previous[c]));
        return new(id, kind, default, vertices.ToArray(), indices.ToArray());

        static Vector2 CapUv(Vector3 p) => new(p.X, 1 - p.Y);

        Vector3[] Layer(int row)
        {
            float z = depth * (row - bevels) / steps;
            float offset = bevelEnabled ? size + bevelOffset : 0;
            if (row < bevels || row > last - bevels)
            {
                bool front = row > last - bevels;
                int bevel = front ? last - row : row;
                var (sin, cos) = MathF.SinCos((float)bevel / bevels * MathF.PI * .5f);
                z = front ? depth + bevelThickness * cos : -bevelThickness * cos;
                offset = bevelOffset + size * sin;
            }
            var layer = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++) layer[i] = new(points[i] + offset * bevelDirections[i], z);
            return layer;
        }

        void Face(Vector3 a, Vector3 b, Vector3 c, Vector2 uvA, Vector2 uvB, Vector2 uvC)
        {
            Vector3 cross = Vector3.Cross(b - a, c - a);
            if (cross == Vector3.Zero) return;
            Vector3 normal = Vector3.Normalize(cross);
            int index = vertices.Count;
            vertices.Add(new(a, normal, uvA));
            vertices.Add(new(b, normal, uvB));
            vertices.Add(new(c, normal, uvC));
            Triangle(indices, index, index + 1, index + 2);
        }
    }

    private static Vector2[] Outline(IReadOnlyList<Vector2> input, bool clockwise)
    {
        var ring = new List<Vector2>(input.Count);
        foreach (Vector2 p in input)
        {
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y)) throw InvalidOutline("Expected finite coordinates.");
            if (ring.Count == 0 || ring[^1] != p) ring.Add(p);
        }
        if (ring.Count > 1 && ring[^1] == ring[0]) ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3) throw InvalidOutline("Each ring needs three distinct points.");
        double area = 0;
        for (int i = 1; i < ring.Count - 1; i++) area += Orient(ring[0], ring[i], ring[i + 1]);
        if (area == 0) throw InvalidOutline("Each ring needs nonzero area.");
        if ((area < 0) != clockwise) ring.Reverse();
        return ring.ToArray();
    }

    private static IEnumerable<Vector2> BevelDirections(Vector2[] points)
    {
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 previous = Vector2.Normalize(points[i] - points[(i + points.Length - 1) % points.Length]);
            Vector2 next = Vector2.Normalize(points[(i + 1) % points.Length] - points[i]);
            Vector2 left = new(-previous.Y, previous.X), right = new(-next.Y, next.X);
            Vector2 sum = left + right;
            if (sum == Vector2.Zero) throw InvalidOutline("Adjacent edges reverse direction.");
            // Offset both edges by one unit, with the same miter length cap as the Three.js bevel.
            float magnitude = MathF.Min(MathF.Sqrt(2), 2 / sum.Length());
            yield return Vector2.Normalize(sum) * magnitude;
        }
    }

    private static List<(int A, int B, int C)> TriangulateExtrusion(Vector2[] points, int[] offsets)
    {
        int Next(int p)
        {
            int offset = Array.BinarySearch(offsets, p + 1);
            return offset >= 0 ? offsets[offset - 1] : p + 1;
        }
        for (int i = 0; i < points.Length; i++)
        {
            int j = Next(i);
            if (points[i] == points[j]) throw InvalidOutline("A bevel collapsed an edge.");
            for (int k = i + 1; k < points.Length; k++)
            {
                int l = Next(k);
                if (i == l || j == k) continue;
                if (Intersects(points[i], points[j], points[k], points[l]))
                    throw InvalidOutline("Rings intersect or touch.");
            }
        }
        for (int h = 1; h < offsets.Length - 1; h++)
        {
            Vector2 p = points[offsets[h]];
            if (!Inside(p, 0)) throw InvalidOutline("A hole lies outside the contour.");
            for (int other = 1; other < offsets.Length - 1; other++)
                if (other != h && Inside(p, other)) throw InvalidOutline("Holes may not contain another hole.");
        }
        // Cut a bridge to each hole. The repeated endpoints describe two sides of the cut.
        var polygon = Enumerable.Range(0, offsets[1]).Reverse().ToList();
        for (int h = 1; h < offsets.Length - 1; h++)
        {
            int first = offsets[h], length = offsets[h + 1] - first;
            int tip = first;
            for (int i = first + 1; i < first + length; i++)
                if (points[i].X < points[tip].X) tip = i;
            Vector2 a = points[tip];
            int bridge = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < polygon.Count; i++)
            {
                int vertex = polygon[i];
                Vector2 b = points[vertex];
                float distance = Vector2.DistanceSquared(a, b);
                if (distance >= nearest || !Visible(tip, vertex, polygon)) continue;
                nearest = distance;
                bridge = i;
            }
            if (bridge < 0) throw InvalidOutline("No visible bridge to a hole.");
            int end = polygon[bridge];
            var cut = new int[length + 2];
            for (int i = 0; i <= length; i++) cut[i] = first + (tip - first + length - i) % length;
            cut[^1] = end;
            polygon.InsertRange(bridge + 1, cut);
        }
        var triangles = new List<(int, int, int)>(polygon.Count - 2);
        var remaining = new LinkedList<int>(polygon);
        var node = remaining.First!;
        int skipped = 0;
        while (remaining.Count > 2)
        {
            var next = node.Next ?? remaining.First!;
            int a = (node.Previous ?? remaining.Last!).Value, b = node.Value, c = next.Value;
            double turn = Orient(points[a], points[b], points[c]);
            bool flat = turn == 0 && OnSegment(points[a], points[c], points[b]);
            if (flat || (turn > 0 && IsEar(a, b, c)))
            {
                if (!flat) triangles.Add((a, b, c));
                remaining.Remove(node);
                skipped = 0;
            }
            else if (++skipped >= remaining.Count) throw InvalidOutline("The cap could not be triangulated.");
            node = next;
        }
        return triangles;

        bool Inside(Vector2 p, int ring)
        {
            bool inside = false;
            for (int i = offsets[ring]; i < offsets[ring + 1]; i++)
            {
                Vector2 a = points[i], b = points[Next(i)];
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + ((double)b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y))
                    inside = !inside;
            }
            return inside;
        }

        bool Visible(int from, int to, List<int> boundary)
        {
            Vector2 a = points[from], b = points[to];
            bool Blocks(int i, int j)
            {
                if (i == from || i == to || j == from || j == to)
                {
                    int other = i == from || i == to ? j : i;
                    return other != from && other != to && Orient(a, b, points[other]) == 0 && OnSegment(a, b, points[other]);
                }
                return Intersects(a, b, points[i], points[j]);
            }
            for (int i = 0; i < points.Length; i++)
                if (Blocks(i, Next(i))) return false;
            for (int i = 0; i < boundary.Count; i++)
                if (Blocks(boundary[i], boundary[(i + 1) % boundary.Count])) return false;
            Vector2 middle = Vector2.Lerp(a, b, .5f);
            if (!Inside(middle, 0)) return false;
            for (int h = 1; h < offsets.Length - 1; h++)
                if (Inside(middle, h)) return false;
            return true;
        }

        bool IsEar(int a, int b, int c)
        {
            foreach (int p in remaining)
            {
                if (p == a || p == b || p == c) continue;
                if (Orient(points[a], points[b], points[p]) >= 0 && Orient(points[b], points[c], points[p]) >= 0 &&
                    Orient(points[c], points[a], points[p]) >= 0) return false;
            }
            return true;
        }
    }

    private static AssetImportException InvalidOutline(string issue) => new("PRIMITIVE_CONTOUR", "Extrude", issue);

    private static double Orient(Vector2 a, Vector2 b, Vector2 c)
        => ((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)b.Y - a.Y) * ((double)c.X - a.X);

    private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
        => p.X >= MathF.Min(a.X, b.X) && p.X <= MathF.Max(a.X, b.X) && p.Y >= MathF.Min(a.Y, b.Y) && p.Y <= MathF.Max(a.Y, b.Y);

    private static bool Intersects(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        double cSide = Orient(a, b, c), dSide = Orient(a, b, d), aSide = Orient(c, d, a), bSide = Orient(c, d, b);
        if (cSide * dSide < 0 && aSide * bSide < 0) return true;
        return cSide == 0 && OnSegment(a, b, c) || dSide == 0 && OnSegment(a, b, d) ||
            aSide == 0 && OnSegment(c, d, a) || bSide == 0 && OnSegment(c, d, b);
    }
}
