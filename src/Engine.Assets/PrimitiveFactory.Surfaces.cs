using System.Numerics;
using Engine.Rendering;

namespace Engine.Assets;

public static partial class PrimitiveFactory
{
    private static void CheckSurface(PrimitiveKind kind, decimal vertices, decimal indices, bool valid = true)
    {
        if (!valid || vertices is < 3 or > 65536 || indices is < 3 or > 196608)
            throw new AssetImportException("PRIMITIVE_TESSELLATION", kind.ToString(),
                $"Requested {vertices} vertices and {indices} indices (maximum 65536 and 196608). Check subdivisions.");
    }

    private static void CheckDimension(PrimitiveKind kind, float value, string name, bool allowZero = false)
    {
        if (!float.IsFinite(value) || (allowZero ? value < 0 : value <= 0))
            throw new AssetImportException("PRIMITIVE_DIMENSION", $"{kind}.{name}", "Expected a finite dimension in metres.");
    }

    private static void CheckAngle(PrimitiveKind kind, float start, float length)
    {
        if (!float.IsFinite(start) || !float.IsFinite(start + length) || length <= 0)
            throw new AssetImportException("PRIMITIVE_ANGLE", kind.ToString(), "Expected a finite start and positive angular length in radians.");
    }

    private static ForwardVertex SurfaceVertex(Vector3 position, Vector3 normal, float u, float v)
        => new(position, normal, new(u, 1 - v));

    private static void Triangle(List<uint> indices, int a, int b, int c)
    {
        indices.Add((uint)a);
        indices.Add((uint)b);
        indices.Add((uint)c);
    }

    // Indices run around each cell: upper left, lower left, lower right, upper right.
    private static void Grid(List<uint> indices, int columns, int rows)
    {
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < columns; col++)
        {
            int a = row * (columns + 1) + col;
            int b = a + columns + 1;
            Triangle(indices, a, b, a + 1);
            Triangle(indices, b, b + 1, a + 1);
        }
    }

    /// <summary>Y-up cylinder or frustum. Partial turns leave their radial sides open.</summary>
    public static PrimitiveAsset Cylinder(string id, float radiusTop = 1, float radiusBottom = 1, float height = 1,
        int radialSegments = 32, int heightSegments = 1, bool openEnded = false, float thetaStart = 0, float thetaLength = MathF.Tau)
        => CylinderSurface(id, PrimitiveKind.Cylinder, radiusTop, radiusBottom, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength);

    /// <summary>Y-up cone with its tip at positive Y.</summary>
    public static PrimitiveAsset Cone(string id, float radius = 1, float height = 1, int radialSegments = 32,
        int heightSegments = 1, bool openEnded = false, float thetaStart = 0, float thetaLength = MathF.Tau)
        => CylinderSurface(id, PrimitiveKind.Cone, 0, radius, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength);

    private static PrimitiveAsset CylinderSurface(string id, PrimitiveKind kind, float radiusTop, float radiusBottom, float height,
        int radialSegments, int heightSegments, bool openEnded, float thetaStart, float thetaLength)
    {
        CheckDimension(kind, radiusTop, nameof(radiusTop), allowZero: true);
        CheckDimension(kind, radiusBottom, nameof(radiusBottom), allowZero: true);
        CheckDimension(kind, MathF.Max(radiusTop, radiusBottom), "radius");
        CheckDimension(kind, height, nameof(height));
        CheckAngle(kind, thetaStart, thetaLength);
        int tips = (radiusTop == 0 ? 1 : 0) + (radiusBottom == 0 ? 1 : 0);
        int caps = openEnded ? 0 : 2 - tips;
        long vertexCount = (radialSegments + 1L) * (heightSegments + 1L) + caps * (2L * radialSegments + 1);
        decimal indexCount = 3m * radialSegments * (2L * heightSegments - tips + caps);
        CheckSurface(kind, vertexCount, indexCount, radialSegments >= 3 && heightSegments >= 1);
        var vertices = new List<ForwardVertex>((int)vertexCount);
        var indices = new List<uint>((int)indexCount);
        for (int y = 0; y <= heightSegments; y++)
        for (int x = 0; x <= radialSegments; x++)
        {
            float u = (float)x / radialSegments, v = (float)y / heightSegments;
            var (sin, cos) = MathF.SinCos(thetaStart + u * thetaLength);
            float radius = float.Lerp(radiusTop, radiusBottom, v);
            Vector3 normal = Vector3.Normalize(new(sin * height, radiusBottom - radiusTop, cos * height));
            vertices.Add(SurfaceVertex(new(radius * sin, (.5f - v) * height, radius * cos), normal, u, 1 - v));
        }
        for (int x = 0; x < radialSegments; x++)
        for (int y = 0; y < heightSegments; y++)
        {
            int a = y * (radialSegments + 1) + x, b = a + radialSegments + 1;
            if (radiusTop > 0 || y != 0) Triangle(indices, a, b, a + 1);
            if (radiusBottom > 0 || y < heightSegments - 1) Triangle(indices, b, b + 1, a + 1);
        }
        if (!openEnded)
        {
            if (radiusTop > 0) Cap(radiusTop, 1);
            if (radiusBottom > 0) Cap(radiusBottom, -1);
        }
        return new(id, kind, default, vertices.ToArray(), indices.ToArray());

        void Cap(float radius, int sign)
        {
            int center = vertices.Count;
            float y = sign * height * .5f;
            Vector3 normal = sign * Vector3.UnitY;
            for (int x = 0; x < radialSegments; x++)
                vertices.Add(SurfaceVertex(new(0, y, 0), normal, .5f, .5f));
            int rim = vertices.Count;
            for (int x = 0; x <= radialSegments; x++)
            {
                var (sin, cos) = MathF.SinCos(thetaStart + (float)x / radialSegments * thetaLength);
                vertices.Add(SurfaceVertex(new(radius * sin, y, radius * cos), normal, .5f + .5f * cos, .5f + .5f * sin * sign));
            }
            for (int x = 0; x < radialSegments; x++)
            {
                if (sign > 0) Triangle(indices, rim + x, rim + x + 1, center + x);
                else Triangle(indices, rim + x + 1, rim + x, center + x);
            }
        }
    }

    /// <summary>XY torus with independent angles around the major circle and the tube.</summary>
    public static PrimitiveAsset Torus(string id, float radius = 1, float tube = .4f, int radialSegments = 12,
        int tubularSegments = 48, float arc = MathF.Tau, float thetaStart = 0, float thetaLength = MathF.Tau)
    {
        const PrimitiveKind kind = PrimitiveKind.Torus;
        CheckDimension(kind, radius, nameof(radius));
        CheckDimension(kind, tube, nameof(tube));
        CheckAngle(kind, 0, arc);
        CheckAngle(kind, thetaStart, thetaLength);
        var (vertexCount, indexCount) = CheckGrid(kind, tubularSegments, radialSegments, 3, 3);
        var vertices = new ForwardVertex[vertexCount];
        var indices = new List<uint>(indexCount);
        int next = 0;
        for (int j = 0; j <= radialSegments; j++)
        {
            float v = (float)j / radialSegments;
            var (sinV, cosV) = MathF.SinCos(thetaStart + v * thetaLength);
            for (int i = 0; i <= tubularSegments; i++)
            {
                float u = (float)i / tubularSegments;
                var (sinU, cosU) = MathF.SinCos(u * arc);
                Vector3 normal = new(cosU * cosV, sinU * cosV, sinV);
                vertices[next++] = SurfaceVertex(new Vector3(radius * cosU, radius * sinU, 0) + tube * normal, normal, u, v);
            }
        }
        for (int row = 0; row < radialSegments; row++)
        for (int col = 0; col < tubularSegments; col++)
        {
            int b = row * (tubularSegments + 1) + col, a = b + tubularSegments + 1;
            Triangle(indices, a, b, a + 1);
            Triangle(indices, b, b + 1, a + 1);
        }
        return new(id, kind, default, vertices, indices.ToArray());
    }

    /// <summary>XY disk facing positive Z.</summary>
    public static PrimitiveAsset Circle(string id, float radius = 1, int segments = 32, float thetaStart = 0, float thetaLength = MathF.Tau)
    {
        const PrimitiveKind kind = PrimitiveKind.Circle;
        CheckDimension(kind, radius, nameof(radius));
        CheckAngle(kind, thetaStart, thetaLength);
        CheckSurface(kind, segments + 2L, 3L * segments, segments >= 3);
        var vertices = new ForwardVertex[segments + 2];
        var indices = new List<uint>(3 * segments);
        vertices[0] = SurfaceVertex(Vector3.Zero, Vector3.UnitZ, .5f, .5f);
        for (int i = 0; i <= segments; i++)
        {
            var (sin, cos) = MathF.SinCos(thetaStart + (float)i / segments * thetaLength);
            vertices[i + 1] = SurfaceVertex(new(radius * cos, radius * sin, 0), Vector3.UnitZ, .5f + .5f * cos, .5f + .5f * sin);
            if (i < segments) Triangle(indices, i + 1, i + 2, 0);
        }
        return new(id, kind, default, vertices, indices.ToArray());
    }

    /// <summary>XY annulus facing positive Z.</summary>
    public static PrimitiveAsset Ring(string id, float innerRadius = .5f, float outerRadius = 1, int thetaSegments = 32,
        int phiSegments = 1, float thetaStart = 0, float thetaLength = MathF.Tau)
    {
        const PrimitiveKind kind = PrimitiveKind.Ring;
        CheckDimension(kind, innerRadius, nameof(innerRadius), allowZero: true);
        CheckDimension(kind, outerRadius, nameof(outerRadius));
        if (innerRadius >= outerRadius) throw new AssetImportException("PRIMITIVE_DIMENSION", "Ring.innerRadius", "Must be smaller than outerRadius.");
        CheckAngle(kind, thetaStart, thetaLength);
        var (vertexCount, indexCount) = CheckGrid(kind, thetaSegments, phiSegments, 3, 1);
        var vertices = new ForwardVertex[vertexCount];
        var indices = new List<uint>(indexCount);
        int next = 0;
        for (int j = 0; j <= phiSegments; j++)
        {
            float radius = float.Lerp(innerRadius, outerRadius, (float)j / phiSegments);
            for (int i = 0; i <= thetaSegments; i++)
            {
                var (sin, cos) = MathF.SinCos(thetaStart + (float)i / thetaSegments * thetaLength);
                float x = radius * cos, y = radius * sin;
                vertices[next++] = SurfaceVertex(new(x, y, 0), Vector3.UnitZ, .5f + .5f * (x / outerRadius), .5f + .5f * (y / outerRadius));
            }
        }
        Grid(indices, thetaSegments, phiSegments);
        return new(id, kind, default, vertices, indices.ToArray());
    }

    /// <summary>Revolve a bottom-to-top (radius, Y) profile about the Y axis, starting at +Z.</summary>
    public static PrimitiveAsset Lathe(string id, IReadOnlyList<Vector2>? points = null, int segments = 12, float phiStart = 0, float phiLength = MathF.Tau)
    {
        const PrimitiveKind kind = PrimitiveKind.Lathe;
        points ??= [new(0, -.5f), new(.5f, 0), new(0, .5f)];
        phiLength = MathF.Min(phiLength, MathF.Tau);
        CheckAngle(kind, phiStart, phiLength);
        var (vertexCount, indexCount) = CheckGrid(kind, points.Count - 1, segments, 1, 3);
        var edgeNormals = new Vector2[points.Count - 1];
        for (int j = 0; j < points.Count; j++)
        {
            Vector2 point = points[j];
            CheckDimension(kind, point.X, $"points[{j}].X", allowZero: true);
            if (!float.IsFinite(point.Y)) throw new AssetImportException("PRIMITIVE_PROFILE", $"Lathe.points[{j}]", "Expected finite Y.");
            if (j == 0) continue;
            Vector2 edge = point - points[j - 1];
            if (edge == Vector2.Zero || !float.IsFinite(edge.LengthSquared()))
                throw new AssetImportException("PRIMITIVE_PROFILE", $"Lathe.points[{j}]", "Invalid profile edge.");
            edgeNormals[j - 1] = new(edge.Y, -edge.X);
        }
        var vertices = new ForwardVertex[vertexCount];
        var indices = new List<uint>(indexCount);
        int next = 0;
        for (int i = 0; i <= segments; i++)
        {
            float u = (float)i / segments;
            var (sin, cos) = MathF.SinCos(phiStart + u * phiLength);
            for (int j = 0; j < points.Count; j++)
            {
                Vector2 point = points[j];
                Vector2 n = j == 0 ? edgeNormals[0] : j == edgeNormals.Length ? edgeNormals[^1] : edgeNormals[j - 1] + edgeNormals[j];
                if (n == Vector2.Zero) throw new AssetImportException("PRIMITIVE_PROFILE", $"Lathe.points[{j}]", "Profile doubles back.");
                n = Vector2.Normalize(n);
                vertices[next++] = SurfaceVertex(new(point.X * sin, point.Y, point.X * cos), new(n.X * sin, n.Y, n.X * cos), u, (float)j / (points.Count - 1));
            }
        }
        Grid(indices, points.Count - 1, segments);
        return new(id, kind, default, vertices, indices.ToArray());
    }

    /// <summary>Three.js-style visual capsule. Height is the length of the straight section between the hemispheres.</summary>
    public static PrimitiveAsset Capsule(string id, float radius = 1, float height = 1, int capSegments = 4,
        int radialSegments = 8, int heightSegments = 1)
    {
        const PrimitiveKind kind = PrimitiveKind.Capsule;
        CheckDimension(kind, radius, nameof(radius));
        CheckDimension(kind, height, nameof(height), allowZero: true);
        var dimensions = new PrimitiveDimensions(F(radius, nameof(radius)), F(height * .5f, nameof(height)), 0);
        long rows = 2L * capSegments + heightSegments;
        decimal count = (radialSegments + 1m) * (rows + 1);
        decimal indexCount = 6m * radialSegments * rows;
        CheckSurface(kind, count, indexCount, capSegments >= 1 && heightSegments >= 1 && radialSegments >= 3);
        var vertices = new ForwardVertex[(int)count];
        var indices = new List<uint>((int)indexCount);
        float capArc = radius * MathF.PI * .5f, totalArc = 2 * capArc + height;
        int next = 0;
        for (int row = 0; row <= rows; row++)
        {
            float y, radial, ny, arc;
            if (row <= capSegments)
            {
                float t = (float)row / capSegments;
                (radial, ny) = MathF.SinCos(t * MathF.PI * .5f);
                ny = -ny;
                y = -height * .5f + radius * ny;
                arc = t * capArc;
            }
            else if (row <= capSegments + heightSegments)
            {
                float t = (float)(row - capSegments) / heightSegments;
                (radial, ny) = (1, 0);
                y = (t - .5f) * height;
                arc = capArc + t * height;
            }
            else
            {
                float t = (float)(row - capSegments - heightSegments) / capSegments;
                (ny, radial) = MathF.SinCos(t * MathF.PI * .5f);
                y = height * .5f + radius * ny;
                arc = capArc + height + t * capArc;
            }
            if (row == rows) (radial, ny) = (0, 1);
            float poleOffset = row == 0 ? .5f / radialSegments : row == rows ? -.5f / radialSegments : 0;
            for (int x = 0; x <= radialSegments; x++)
            {
                float u = (float)x / radialSegments;
                var (sin, cos) = MathF.SinCos(u * MathF.Tau);
                Vector3 normal = new(-radial * cos, ny, radial * sin);
                vertices[next++] = SurfaceVertex(new(normal.X * radius, y, normal.Z * radius), normal, u + poleOffset, arc / totalArc);
            }
        }
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < radialSegments; col++)
        {
            int a = row * (radialSegments + 1) + col, b = a + radialSegments + 1;
            Triangle(indices, a, a + 1, b);
            Triangle(indices, a + 1, b + 1, b);
        }
        return new(id, kind, dimensions, vertices, indices.ToArray());

        static long F(float value, string name)
        {
            double raw = Math.Round(value * (double)S);
            if (raw >= 9223372036854775808d || (raw == 0 && value != 0))
                throw new AssetImportException("PRIMITIVE_DIMENSION", $"Capsule.{name}", "Dimension is outside the fixed-point range.");
            return (long)raw;
        }
    }

    private static (int Vertices, int Indices) CheckGrid(PrimitiveKind kind, int columns, int rows, int minColumns, int minRows)
    {
        long vertices = (columns + 1L) * (rows + 1L);
        decimal indices = 6m * columns * rows;
        CheckSurface(kind, vertices, indices, columns >= minColumns && rows >= minRows);
        return ((int)vertices, (int)indices);
    }
}
