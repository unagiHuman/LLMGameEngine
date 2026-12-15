using Engine.Rendering;
using static Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>CPU utilities for the triangle attributes supported by Engine.Three.</summary>
public static class BufferGeometryUtils
{
    public static BufferGeometry mergeGeometries(IReadOnlyList<BufferGeometry> geometries, bool useGroups = false)
    {
        ArgumentNullException.ThrowIfNull(geometries);
        if (geometries.Count == 0)
            throw BadGeometry("Supply at least one geometry.");
        var first = geometries[0];
        int vertexCount = 0, elementCount = 0;
        bool indexed = first.index is not null;
        foreach (var geometry in geometries)
        {
            Validate(geometry);
            if ((geometry.index is not null) != indexed ||
                first.AttributeInputs.Count != geometry.AttributeInputs.Count ||
                first.AttributeInputs.Any(pair => !geometry.AttributeInputs.TryGetValue(pair.Key, out var other) ||
                    pair.Value.itemSize != other.itemSize || pair.Value.normalized != other.normalized))
                throw BadGeometry("Use all indexed or all nonindexed geometries with matching attributes and normalization.");
            vertexCount = checked(vertexCount + geometry.attributes.position.count);
            elementCount = checked(elementCount + (geometry.index?.Count ?? geometry.attributes.position.count));
        }
        int customComponents = first.VertexAttributes.Sum(pair => pair.Value.itemSize);
        RenderDeclarationBudget.Check(checked((64L + 8L * customComponents) * vertexCount + 8L * elementCount + (useGroups ? 32L * geometries.Count : 0)), InputLimit);

        var result = new BufferGeometry();
        foreach (var (name, attribute) in first.AttributeInputs)
        {
            var array = new float[checked(vertexCount * attribute.itemSize)];
            int offset = 0;
            foreach (var geometry in geometries)
            {
                var values = geometry.attributes[name].array;
                values.CopyTo(array, offset);
                offset += values.Length;
            }
            result.setAttribute(name, new(array, attribute.itemSize, attribute.normalized));
        }

        int[]? index = indexed ? new int[elementCount] : null;
        var groups = useGroups ? new GeometryGroup[geometries.Count] : null;
        int vertex = 0, element = 0;
        for (int i = 0; i < geometries.Count; i++)
        {
            var geometry = geometries[i];
            int vertices = geometry.attributes.position.count;
            int length = geometry.index?.Count ?? vertices;
            if (index is not null && geometry.index is { } source)
                for (int j = 0; j < length; j++) index[element + j] = vertex + source[j];
            if (groups is not null) groups[i] = new(element, length, i);
            vertex += vertices;
            element += length;
        }
        if (index is not null) result.setIndex(index);
        if (groups is not null) result.groups = Array.AsReadOnly(groups);
        return result;
    }

    public static BufferGeometry mergeVertices(BufferGeometry geometry, double tolerance = 1e-4)
    {
        Validate(geometry);
        if (!double.IsFinite(tolerance))
            throw BadGeometry("mergeVertices requires a finite tolerance.");
        tolerance = Math.Max(tolerance, 2.220446049250313e-16);

        var position = geometry.attributes.position;
        var normal = geometry.attributes.normal;
        var uv = geometry.attributes.uv;
        var custom = geometry.VertexAttributes.Select(pair => pair.Value).ToArray();
        var source = geometry.index;
        int elements = source?.Count ?? position.count;
        RenderDeclarationBudget.Check(checked(8L * elements + (176L + 8L * custom.Sum(a => a.itemSize)) * Math.Min(position.count, elements)), InputLimit);
        var index = new int[elements];
        var unique = new Dictionary<VertexKey, int>();
        var collisions = new Dictionary<VertexKey, List<int>>();
        var vertices = new List<int>();
        for (int i = 0; i < index.Length; i++)
        {
            int vertex = source is null ? i : source[i];
            var hash = new HashCode();
            foreach (var attribute in custom)
                for (int component = 0; component < attribute.itemSize; component++)
                    hash.Add(Quantize(attribute, vertex, component));
            var key = new VertexKey(Quantize(position, vertex, 0), Quantize(position, vertex, 1), Quantize(position, vertex, 2),
                Quantize(normal, vertex, 0), Quantize(normal, vertex, 1), Quantize(normal, vertex, 2),
                Quantize(uv, vertex, 0), Quantize(uv, vertex, 1), custom.Length == 0 ? 0 : hash.ToHashCode());
            if (!unique.TryGetValue(key, out int mapped))
            {
                mapped = vertices.Count;
                unique.Add(key, mapped);
                vertices.Add(vertex);
            }
            else if (custom.Length != 0 && !SameCustom(vertices[mapped], vertex))
            {
                if (!collisions.TryGetValue(key, out var bucket)) collisions.Add(key, bucket = []);
                mapped = bucket.Find(candidate => SameCustom(vertices[candidate], vertex));
                if (mapped == 0) // Every collision candidate was added after the first unique vertex.
                {
                    mapped = vertices.Count;
                    bucket.Add(mapped);
                    vertices.Add(vertex);
                }
            }
            index[i] = mapped;
        }

        var result = new BufferGeometry { groups = geometry.groups };
        foreach (var (name, attribute) in geometry.AttributeInputs)
        {
            var values = new float[checked(vertices.Count * attribute.itemSize)];
            for (int i = 0; i < vertices.Count; i++)
                attribute.array.AsSpan(vertices[i] * attribute.itemSize, attribute.itemSize).CopyTo(values.AsSpan(i * attribute.itemSize));
            result.setAttribute(name, new Float32BufferAttribute(values, attribute.itemSize, attribute.normalized).setUsage(attribute.usage));
        }
        result.setIndex(index);
        return result;

        double Quantize(BufferAttribute? attribute, int vertex, int component) => attribute is null
            ? 0 : Math.Truncate(attribute.array[vertex * attribute.itemSize + component] / tolerance + .5);

        bool SameCustom(int first, int second)
        {
            foreach (var attribute in custom)
                for (int component = 0; component < attribute.itemSize; component++)
                    if (Quantize(attribute, first, component) != Quantize(attribute, second, component)) return false;
            return true;
        }
    }

    private readonly record struct VertexKey(double X, double Y, double Z, double Nx, double Ny, double Nz, double U, double V, int CustomHash);

    private static void Validate(BufferGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        if (geometry.HasImportedMesh || geometry is InstancedBufferGeometry || geometry.InstanceAttributes.Any())
            throw BadGeometry("Use CPU triangle geometry with position, normal and uv; imported and instanced streams require their original owner.");
        int count = geometry.attributes.position.count;
        if (geometry.AttributeInputs.Values.Any(a => a.count != count || a.array.Any(v => !float.IsFinite(v))) ||
            (geometry.index?.Count ?? count) % 3 != 0 ||
            geometry.index is { } index && index.Any(i => i >= count))
            throw BadGeometry("Use finite matching attributes and complete in-range triangles.");
    }

    private static RenderContractException BadGeometry(string message) => new("THREE_GEOMETRY_MERGE", message);
}
