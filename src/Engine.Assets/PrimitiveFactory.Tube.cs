using System.Numerics;
using Engine.Rendering;

namespace Engine.Assets;

public static partial class PrimitiveFactory
{
    /// <summary>Sweep a circular section along an arc-length sampled curve. The delegate evaluates the curve on [0,1].</summary>
    public static PrimitiveAsset Tube(string id, Func<float, Vector3>? path = null, int tubularSegments = 64,
        float radius = 1, int radialSegments = 8, bool closed = false)
    {
        const PrimitiveKind kind = PrimitiveKind.Tube;
        var counts = CheckGrid(kind, radialSegments, tubularSegments, 3, closed ? 3 : 1);
        CheckDimension(kind, radius, nameof(radius));
        path ??= t => new(2 * t * t - 1, 1 - 2 * (1 - t) * (1 - t), 0);
        const int arcSamples = 200;
        var distance = new double[arcSamples + 1];
        Vector3 previous = CheckedPoint(path(0));
        for (int i = 1; i <= arcSamples; i++)
        {
            Vector3 point = CheckedPoint(path((float)i / arcSamples));
            distance[i] = distance[i - 1] + Vector3.Distance(previous, point);
            previous = point;
        }
        if (!double.IsFinite(distance[^1]) || distance[^1] == 0)
            throw new AssetImportException("PRIMITIVE_PATH", "Tube", "Expected a path with finite nonzero length.");
        return SweepTube(id, tubularSegments, radius, radialSegments, closed, Sample, counts);

        (Vector3 Point, Vector3 Direction) Sample(float u)
        {
            double target = u * distance[^1];
            int upper = Array.BinarySearch(distance, target);
            float t;
            if (upper >= 0) t = (float)upper / arcSamples;
            else
            {
                upper = ~upper;
                double interval = distance[upper] - distance[upper - 1];
                t = (float)((upper - 1 + (target - distance[upper - 1]) / interval) / arcSamples);
            }
            Vector3 before = CheckedPoint(path(MathF.Max(0, t - .0001f)));
            Vector3 after = CheckedPoint(path(MathF.Min(1, t + .0001f)));
            return (CheckedPoint(path(t)), after - before);
        }
    }

    /// <summary>Sweep along connected line segments. A closed path connects its last point to its first.</summary>
    public static PrimitiveAsset Tube(string id, IReadOnlyList<Vector3> points, int tubularSegments = 64,
        float radius = 1, int radialSegments = 8, bool closed = false)
    {
        const PrimitiveKind kind = PrimitiveKind.Tube;
        var counts = CheckGrid(kind, radialSegments, tubularSegments, 3, closed ? 3 : 1);
        CheckDimension(kind, radius, nameof(radius));
        ArgumentNullException.ThrowIfNull(points);
        int length = points.Count;
        if (closed && length > 1 && points[0] == points[^1]) length--;
        if (length < (closed ? 3 : 2))
            throw new AssetImportException("PRIMITIVE_PATH", "Tube", "Expected at least two distinct points (three for closed paths).");
        int edges = closed ? length : length - 1;
        var distance = new double[edges + 1];
        for (int i = 0; i < edges; i++)
        {
            float edge = Vector3.Distance(CheckedPoint(points[i]), CheckedPoint(points[(i + 1) % length]));
            if (!float.IsFinite(edge) || edge == 0)
                throw new AssetImportException("PRIMITIVE_PATH", "Tube", $"Edge {i} has invalid length.");
            distance[i + 1] = distance[i] + edge;
        }
        return SweepTube(id, tubularSegments, radius, radialSegments, closed, Sample, counts);

        (Vector3 Point, Vector3 Direction) Sample(float u)
        {
            double target = distance[^1] * u;
            int index = Array.BinarySearch(distance, target);
            int segment = index < 0 ? ~index - 1 : Math.Min(index, edges - 1);
            Vector3 start = points[segment], end = points[(segment + 1) % length];
            float fraction = (float)((target - distance[segment]) / (distance[segment + 1] - distance[segment]));
            return (Vector3.Lerp(start, end, fraction), end - start);
        }
    }

    private static Vector3 CheckedPoint(Vector3 point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
            throw new AssetImportException("PRIMITIVE_PATH", "Tube", "Expected finite points.");
        return point;
    }

    private static PrimitiveAsset SweepTube(string id, int tubularSegments, float radius, int radialSegments, bool closed,
        Func<float, (Vector3 Point, Vector3 Direction)> sample, (int Vertices, int Indices) counts)
    {
        var centers = new Vector3[tubularSegments + 1];
        var tangents = new Vector3[centers.Length];
        var normals = new Vector3[centers.Length];
        for (int i = 0; i < centers.Length; i++)
        {
            var (point, direction) = sample((float)i / tubularSegments);
            if (direction == Vector3.Zero || !float.IsFinite(direction.LengthSquared()))
                throw new AssetImportException("PRIMITIVE_PATH", "Tube", $"Undefined tangent at sample {i}.");
            centers[i] = point;
            tangents[i] = Vector3.Normalize(direction);
        }
        if (closed && Vector3.Distance(centers[0], centers[^1]) > 1e-5f)
            throw new AssetImportException("PRIMITIVE_PATH", "Tube.closed", "Closed curve endpoints must coincide.");

        Vector3 first = tangents[0];
        float x = MathF.Abs(first.X), y = MathF.Abs(first.Y), z = MathF.Abs(first.Z);
        Vector3 axis = z <= x && z <= y ? Vector3.UnitZ : y <= x ? Vector3.UnitY : Vector3.UnitX;
        normals[0] = Vector3.Cross(first, Vector3.Normalize(Vector3.Cross(first, axis)));
        for (int i = 1; i < centers.Length; i++)
        {
            float dot = Math.Clamp(Vector3.Dot(tangents[i - 1], tangents[i]), -1, 1);
            Vector3 cross = Vector3.Cross(tangents[i - 1], tangents[i]);
            float length = cross.Length();
            if (length == 0 && dot < 0)
                throw new AssetImportException("PRIMITIVE_PATH", "Tube", $"Path reverses at sample {i}.");
            normals[i] = length == 0 ? normals[i - 1] : Vector3.Transform(normals[i - 1],
                Quaternion.CreateFromAxisAngle(cross / length, MathF.Atan2(length, dot)));
        }
        if (closed)
        {
            // Parallel transport the closing frame back to the first tangent before measuring holonomy.
            Vector3 cross = Vector3.Cross(tangents[^1], first);
            float length = cross.Length();
            float dot = Vector3.Dot(tangents[^1], first);
            if (length == 0 && dot < 0)
                throw new AssetImportException("PRIMITIVE_PATH", "Tube.closed", "Closing edges reverse direction.");
            Vector3 end = length == 0 ? normals[^1] : Vector3.Transform(normals[^1],
                Quaternion.CreateFromAxisAngle(cross / length, MathF.Atan2(length, dot)));
            float angle = MathF.Atan2(Vector3.Dot(first, Vector3.Cross(end, normals[0])), Vector3.Dot(end, normals[0]));
            for (int i = 1; i < tubularSegments; i++)
                normals[i] = Vector3.Transform(normals[i], Quaternion.CreateFromAxisAngle(tangents[i], angle * i / tubularSegments));
        }

        var vertices = new ForwardVertex[counts.Vertices];
        var indices = new List<uint>(counts.Indices);
        int next = 0;
        for (int i = 0; i <= tubularSegments; i++)
        {
            int row = closed && i == tubularSegments ? 0 : i;
            Vector3 binormal = Vector3.Cross(tangents[row], normals[row]);
            for (int j = 0; j <= radialSegments; j++)
            {
                float v = (float)j / radialSegments;
                var (sin, cos) = j == radialSegments ? (0f, 1f) : MathF.SinCos(v * MathF.Tau);
                Vector3 normal = Vector3.Normalize(-cos * normals[row] + sin * binormal);
                vertices[next++] = SurfaceVertex(centers[row] + radius * normal, normal, (float)i / tubularSegments, v);
            }
        }
        Grid(indices, radialSegments, tubularSegments);
        return new(id, PrimitiveKind.Tube, default, vertices, indices.ToArray());
    }
}
