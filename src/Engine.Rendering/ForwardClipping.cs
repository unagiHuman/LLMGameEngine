using System.Collections;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>An immutable list of world-space clipping planes with value equality. A point p is kept by a plane when
/// <c>Vector3.Dot(plane.Normal, p) + plane.D &gt;= 0</c>, the same sign rule as Three.js <c>Plane</c>
/// (normal, constant). The normal does not need to be unit length.</summary>
public sealed class ForwardClippingPlanes : IReadOnlyList<Plane>, IEquatable<ForwardClippingPlanes>
{
    /// <summary>Planes per material and for the whole scene. Every plane costs one pass over each clipped triangle on the CPU.</summary>
    public const int Maximum = 8;
    private readonly Plane[] planes;
    private ForwardClippingPlanes(Plane[] planes) => this.planes = planes;

    internal static ForwardClippingPlanes? From(IEnumerable<Plane>? value, string subject)
    {
        if (value is null) return null;
        if (value is ForwardClippingPlanes owned) return owned;
        var copy = value.ToArray();
        if (copy.Length == 0) return null;
        if (copy.Length > Maximum)
            throw new RenderContractException("MATERIAL_CLIPPING_PLANES",
                $"{subject} declares {copy.Length} clipping planes; at most {Maximum} are supported.");
        foreach (var plane in copy)
            if (!RenderMath.Finite(plane.Normal) || !float.IsFinite(plane.D) || !(plane.Normal.LengthSquared() > 1e-12f) ||
                !float.IsFinite(plane.Normal.LengthSquared()))
                throw new RenderContractException("MATERIAL_CLIPPING_PLANES",
                    $"{subject} has clipping plane ({plane.Normal}, {plane.D}). Each plane needs a finite, nonzero normal and a finite constant.");
        return new(copy);
    }

    public Plane this[int index] => planes[index];
    public int Count => planes.Length;
    internal ReadOnlySpan<Plane> Span => planes;
    public IEnumerator<Plane> GetEnumerator() => ((IEnumerable<Plane>)planes).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => planes.GetEnumerator();
    public bool Equals(ForwardClippingPlanes? other) => other is not null && (ReferenceEquals(this, other) ||
        planes.AsSpan().SequenceEqual(other.planes));
    public override bool Equals(object? obj) => obj is ForwardClippingPlanes other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var plane in planes) hash.Add(plane);
        return hash.ToHashCode();
    }
}

/// <summary>Clips meshes against world-space planes on the CPU. The result is the same surface that per-fragment
/// plane clipping would keep, because each plane is linear in world space; vertex attributes are interpolated
/// along the cut edges exactly as the rasterizer would interpolate them.</summary>
internal static class ForwardMeshClipping
{
    private const float Epsilon = 1e-6f;

    internal readonly record struct Rule(ForwardClippingPlanes? Union, ForwardClippingPlanes? Material, bool Intersection);

    /// <summary>Returns the clipped mesh, or the same mesh when nothing is cut. A mesh cut away entirely becomes one zero-area triangle.</summary>
    internal static ForwardMesh? Clip(ForwardMesh mesh, Matrix4x4 world, Rule rule, string id)
    {
        var vertices = mesh.Vertices;
        int count = vertices.Length;
        // Signed distances for each plane, evaluated once per vertex in world space.
        ReadOnlySpan<Plane> always = rule.Union is null ? [] : rule.Union.Span;
        ReadOnlySpan<Plane> local = rule.Material is null ? [] : rule.Material.Span;
        int planeCount = always.Length + local.Length;
        var distances = new float[checked(planeCount * count)];
        bool anyOutside = false;
        for (int v = 0; v < count; v++)
        {
            var p = Vector3.Transform(vertices[v].Position, world);
            for (int k = 0; k < planeCount; k++)
            {
                var plane = k < always.Length ? always[k] : local[k - always.Length];
                float d = Vector3.Dot(plane.Normal, p) + plane.D;
                distances[k * count + v] = d;
                anyOutside |= d < 0;
            }
        }
        if (!anyOutside) return mesh;

        var builder = new Builder(mesh);
        var indices = mesh.Indices;
        Span<Corner> polygon = stackalloc Corner[3 + planeCount];
        Span<Corner> scratch = stackalloc Corner[3 + planeCount];
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            Corner a = new((int)indices[t], -1, -1, 0), b = new((int)indices[t + 1], -1, -1, 0), c = new((int)indices[t + 2], -1, -1, 0);
            if (!rule.Intersection || local.Length == 0)
            {
                // Keep the part inside every plane (Three.js default: clip where outside any plane).
                int n = Start(polygon, a, b, c);
                for (int k = 0; k < planeCount && n > 0; k++) n = ClipPolygon(polygon, n, scratch, distances, count, k, keepInside: true);
                builder.Emit(polygon[..n], distances, count);
                continue;
            }
            // clipIntersection: a point is removed only when it is outside every material plane. The kept region is
            // the union of the inside half-spaces, split into disjoint convex pieces:
            // inside(p0); outside(p0) and inside(p1); ...; each piece also stays inside the scene-wide planes.
            for (int piece = 0; piece < local.Length; piece++)
            {
                int n = Start(polygon, a, b, c);
                for (int k = 0; k < always.Length && n > 0; k++) n = ClipPolygon(polygon, n, scratch, distances, count, k, keepInside: true);
                for (int k = 0; k < piece && n > 0; k++) n = ClipPolygon(polygon, n, scratch, distances, count, always.Length + k, keepInside: false);
                if (n > 0) n = ClipPolygon(polygon, n, scratch, distances, count, always.Length + piece, keepInside: true);
                builder.Emit(polygon[..n], distances, count);
            }
        }
        return builder.Build(id, mesh);
    }

    // A polygon corner is an original vertex, or a point on the edge (A, B) of two corners at parameter T.
    // Corners created by earlier planes are stored in the builder, so the edge refers to builder vertices.
    private readonly record struct Corner(int Source, int A, int B, float T);

    private static int Start(Span<Corner> polygon, Corner a, Corner b, Corner c)
    { polygon[0] = a; polygon[1] = b; polygon[2] = c; return 3; }

    [ThreadStatic] private static List<(int A, int B, float T)>? derived;

    private static float Distance(Corner corner, float[] distances, int count, int plane)
    {
        if (corner.Source >= 0) return distances[plane * count + corner.Source];
        // A derived corner is linear in its endpoints, and so is every signed plane distance.
        return Lerp(DistanceOf(corner.A, distances, count, plane), DistanceOf(corner.B, distances, count, plane), corner.T);
    }

    private static float DistanceOf(int encoded, float[] distances, int count, int plane)
    {
        if (encoded >= 0) return distances[plane * count + encoded];
        var (a, b, t) = derived![~encoded];
        return Lerp(DistanceOf(a, distances, count, plane), DistanceOf(b, distances, count, plane), t);
    }

    private static int Encode(Corner corner)
    {
        if (corner.Source >= 0) return corner.Source;
        derived ??= [];
        derived.Add((corner.A, corner.B, corner.T));
        return ~(derived.Count - 1);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static int ClipPolygon(Span<Corner> polygon, int n, Span<Corner> scratch, float[] distances, int count, int plane, bool keepInside)
    {
        int m = 0;
        for (int i = 0; i < n; i++)
        {
            var current = polygon[i];
            var next = polygon[(i + 1) % n];
            float dc = Distance(current, distances, count, plane), dn = Distance(next, distances, count, plane);
            if (!keepInside) { dc = -dc; dn = -dn; }
            bool insideCurrent = keepInside ? dc >= 0 : dc > 0;
            bool insideNext = keepInside ? dn >= 0 : dn > 0;
            if (insideCurrent) scratch[m++] = current;
            if (insideCurrent != insideNext && MathF.Abs(dc - dn) > Epsilon * Math.Max(1, MathF.Abs(dc) + MathF.Abs(dn)))
            {
                // Two triangles that share an original edge walk it in opposite directions. Evaluate the cut from
                // the lower vertex index so both produce the same vertex and the surface stays watertight.
                if (current.Source >= 0 && next.Source >= 0 && current.Source > next.Source)
                {
                    float u = dn / (dn - dc);
                    if (u is > 0 and < 1) scratch[m++] = new(-1, next.Source, current.Source, u);
                }
                else
                {
                    float t = dc / (dc - dn);
                    if (t is > 0 and < 1) scratch[m++] = new(-1, Encode(current), Encode(next), t);
                }
            }
        }
        scratch[..m].CopyTo(polygon);
        return m;
    }

    private sealed class Builder
    {
        private readonly ForwardMesh source;
        private readonly List<ForwardVertex> vertices = [];
        private readonly List<Vector4>? tangents, colors;
        private readonly List<Vector4>[] attributes;
        private readonly List<uint> indices = [];
        private readonly Dictionary<int, uint> original = [];
        private readonly Dictionary<(int, int, float), uint> cut = [];

        internal Builder(ForwardMesh source)
        {
            this.source = source;
            derived?.Clear();
            tangents = source.TangentData.IsEmpty ? null : [];
            colors = source.VertexColorData.IsEmpty ? null : [];
            attributes = source.CustomVertexData.Select(_ => new List<Vector4>()).ToArray();
        }

        internal void Emit(ReadOnlySpan<Corner> polygon, float[] distances, int count)
        {
            if (polygon.Length < 3) return;
            Span<uint> mapped = stackalloc uint[polygon.Length];
            for (int i = 0; i < polygon.Length; i++) mapped[i] = Vertex(polygon[i]);
            for (int i = 1; i + 1 < polygon.Length; i++)
            {
                if (mapped[0] == mapped[i] || mapped[i] == mapped[i + 1] || mapped[0] == mapped[i + 1]) continue;
                indices.Add(mapped[0]); indices.Add(mapped[i]); indices.Add(mapped[i + 1]);
            }
        }

        private uint Vertex(Corner corner)
        {
            if (corner.Source >= 0)
            {
                if (original.TryGetValue(corner.Source, out uint known)) return known;
                uint index = Append(Sample(corner.Source));
                original.Add(corner.Source, index);
                return index;
            }
            var key = (corner.A, corner.B, corner.T);
            if (cut.TryGetValue(key, out uint existing)) return existing;
            uint created = Append(Sample(corner));
            cut.Add(key, created);
            return created;
        }

        private readonly record struct Sampled(ForwardVertex Vertex, Vector4 Tangent, Vector4 Color, Vector4[] Attributes);

        private Sampled Sample(int index) => new(source.Vertices[index],
            tangents is null ? default : source.TangentData[index],
            colors is null ? default : source.VertexColorData[index],
            source.CustomVertexData.Select(attribute => attribute[index]).ToArray());

        private Sampled Sample(Corner corner) => Interpolate(SampleEncoded(corner.A), SampleEncoded(corner.B), corner.T);

        private Sampled SampleEncoded(int encoded)
        {
            if (encoded >= 0) return Sample(encoded);
            var (a, b, t) = derived![~encoded];
            return Interpolate(SampleEncoded(a), SampleEncoded(b), t);
        }

        private static Sampled Interpolate(Sampled a, Sampled b, float t)
        {
            var normal = Vector3.Lerp(a.Vertex.Normal, b.Vertex.Normal, t);
            // Opposite normals at a shared crease can cancel; keep the nearer end's normal there.
            if (!(normal.LengthSquared() > 1e-8f)) normal = t < .5f ? a.Vertex.Normal : b.Vertex.Normal;
            var vertex = new ForwardVertex(Vector3.Lerp(a.Vertex.Position, b.Vertex.Position, t), normal,
                Vector2.Lerp(a.Vertex.Uv, b.Vertex.Uv, t));
            var tangentXyz = Vector3.Lerp(new(a.Tangent.X, a.Tangent.Y, a.Tangent.Z), new(b.Tangent.X, b.Tangent.Y, b.Tangent.Z), t);
            var nearer = t < .5f ? a.Tangent : b.Tangent;
            if (!(tangentXyz.LengthSquared() > 1e-8f)) tangentXyz = new(nearer.X, nearer.Y, nearer.Z);
            var tangent = new Vector4(tangentXyz, nearer.W);
            var color = Vector4.Clamp(Vector4.Lerp(a.Color, b.Color, t), Vector4.Zero, Vector4.One);
            var values = new Vector4[a.Attributes.Length];
            for (int i = 0; i < values.Length; i++) values[i] = Vector4.Lerp(a.Attributes[i], b.Attributes[i], t);
            return new(vertex, tangent, color, values);
        }

        private uint Append(Sampled sample)
        {
            vertices.Add(sample.Vertex);
            tangents?.Add(sample.Tangent);
            colors?.Add(sample.Color);
            for (int i = 0; i < attributes.Length; i++) attributes[i].Add(sample.Attributes[i]);
            return checked((uint)(vertices.Count - 1));
        }

        internal ForwardMesh? Build(string id, ForwardMesh mesh)
        {
            // Everything was cut away. Keep the instance with one zero-area triangle, which rasterizes no pixel,
            // so instance identities, object ids and the scene's instance count do not change with the planes.
            if (indices.Count == 0)
                for (int i = 0; i < 3; i++) indices.Add(Append(Sample(0)));
            var custom = mesh.CustomVertexData;
            return new ForwardMesh(id, vertices.ToArray(), indices.ToArray(), mesh.AssetSha256, mesh.SourceSymbol + "#clipped")
            {
                Tangents = tangents?.ToArray(),
                VertexColors = colors?.ToArray(),
                VertexAttributes = custom.Count == 0 ? null : custom.Select((attribute, i) => ForwardAttribute.Restore(attribute.Name, attribute.Type, attributes[i].ToArray())).ToArray()
            };
        }
    }
}
