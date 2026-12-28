using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Engine.Rendering;

public sealed partial record ForwardMesh
{
    /// <summary>Maximum number of independently named attributes, in addition to position, normal, UV, tangent and color.</summary>
    public const int MaximumVertexAttributes = 4;
    private readonly Vector4[]? vertexColors;
    private readonly IReadOnlyList<ForwardAttribute>? vertexAttributes;

    /// <summary>Optional linear RGBA, one value per vertex. The mesh owns a copy.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector4[]? VertexColors { get => vertexColors?.ToArray(); init => vertexColors = value?.ToArray(); }

    /// <summary>Optional named scalar and vector streams. Each immutable stream contains one value per vertex.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ForwardAttribute>? VertexAttributes
    {
        get => vertexAttributes;
        init
        {
            if (value is not { Count: > 0 }) { vertexAttributes = null; return; }
            var owned = value.ToArray();
            if (owned.Any(attribute => attribute is null))
                throw new RenderContractException("MESH_VERTEX_ATTRIBUTE_NULL", "Vertex attributes must be non-null streams.");
            vertexAttributes = Array.AsReadOnly(owned);
        }
    }

    internal ReadOnlySpan<Vector4> VertexColorData => vertexColors;
    internal IReadOnlyList<ForwardAttribute> CustomVertexData => vertexAttributes ?? Array.Empty<ForwardAttribute>();
    internal bool HasVertexStreams => vertexColors is not null || vertexAttributes is not null;
    internal long VertexStreamBytes => VertexColorData.Length * 16L + CustomVertexData.Sum(attribute => attribute.ByteCount);

    internal void ValidateVertexStreams(RenderBudgetPolicy? policy)
    {
        if (!HasVertexStreams) return;
        if (vertexColors is not null)
        {
            if (vertexColors.Length != Vertices.Length)
                throw new RenderContractException("MESH_VERTEX_COLOR_COUNT", $"Mesh '{Id}' has {vertexColors.Length} colors for {Vertices.Length} vertices.");
            if (!VertexScreening.Colors(vertexColors))
            foreach (var color in vertexColors)
                if (!RenderMath.Finite(color) || Vector4.Min(color, Vector4.Zero) != Vector4.Zero || Vector4.Max(color, Vector4.One) != Vector4.One)
                    throw new RenderContractException("MESH_VERTEX_COLOR_VALUE", $"Mesh '{Id}' requires linear RGBA values in [0,1]. Hint: mesh = mesh with {{ VertexColors = null, VertexAttributes = [new ForwardAttribute(\"vertexData\", values)] }}; // values is Vector4[]; read vertexData in the vertex shader.");
        }
        if (policy is null && CustomVertexData.Count > MaximumVertexAttributes)
            throw new RenderContractException("MESH_VERTEX_ATTRIBUTE_CAPACITY", $"Mesh '{Id}' declares {CustomVertexData.Count} custom attributes; maximum is {MaximumVertexAttributes}.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in CustomVertexData)
        {
            if (!names.Add(attribute.Name))
                throw new RenderContractException("MESH_VERTEX_ATTRIBUTE_DUPLICATE", $"Mesh '{Id}' contains duplicate attribute '{attribute.Name}'.");
            if (attribute.Count != Vertices.Length)
                throw new RenderContractException("MESH_VERTEX_ATTRIBUTE_COUNT", $"Mesh '{Id}' attribute '{attribute.Name}' has {attribute.Count} entries for {Vertices.Length} vertices.");
        }
        (policy ?? RenderBudgetPolicy.Compatibility).ValidateInput(LogicalBytes);
    }

    internal bool SameVertexStreams(ForwardMesh other)
        => (vertexColors is null) == (other.vertexColors is null) &&
            MemoryMarshal.AsBytes(VertexColorData).SequenceEqual(MemoryMarshal.AsBytes(other.VertexColorData)) &&
            CustomVertexData.Count == other.CustomVertexData.Count &&
            CustomVertexData.Zip(other.CustomVertexData).All(pair => pair.First.SameData(pair.Second));

    internal void AppendVertexStreamsToHash(IncrementalHash hash)
    {
        if (vertexColors is not null)
        {
            hash.AppendData("vertex-colors-v1"u8);
            hash.AppendData(MemoryMarshal.AsBytes(vertexColors.AsSpan()));
        }
        if (vertexAttributes is null) return;
        hash.AppendData("vertex-attributes-v1"u8);
        Span<byte> metadata = stackalloc byte[8];
        foreach (var attribute in vertexAttributes)
        {
            BinaryPrimitives.WriteInt32LittleEndian(metadata, attribute.Name.Length);
            BinaryPrimitives.WriteInt32LittleEndian(metadata[4..], (int)attribute.Type);
            hash.AppendData(metadata);
            hash.AppendData(Encoding.ASCII.GetBytes(attribute.Name));
            hash.AppendData(MemoryMarshal.AsBytes(attribute.Data));
        }
    }
}
