using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>A named, immutable numerical stream for vertex or instance data. Each value is a float, float2, float3 or float4.</summary>
public sealed class ForwardAttribute
{
    private readonly Vector4[] data;
    public string Name { get; }
    public ShaderValueType Type { get; }
    public int Count => data.Length;

    /// <summary>Build a float stream. The constructor owns a copy of the values.</summary>
    public ForwardAttribute(string name, ReadOnlySpan<float> values)
        : this(name, ShaderValueType.Float, Pack(values, value => new Vector4(value, 0, 0, 0))) { }

    /// <summary>Build a float2 stream.</summary>
    public ForwardAttribute(string name, ReadOnlySpan<Vector2> values)
        : this(name, ShaderValueType.Float2, Pack(values, value => new Vector4(value, 0, 0))) { }

    /// <summary>Build a float3 stream.</summary>
    public ForwardAttribute(string name, ReadOnlySpan<Vector3> values)
        : this(name, ShaderValueType.Float3, Pack(values, value => new Vector4(value, 0))) { }

    /// <summary>Build a float4 stream.</summary>
    public ForwardAttribute(string name, ReadOnlySpan<Vector4> values)
        : this(name, ShaderValueType.Float4, values.ToArray()) { }

    private ForwardAttribute(string name, ShaderValueType type, Vector4[] data)
    {
        ValidateName(name);
        Name = name;
        Type = type;
        this.data = data;
        foreach (var value in data)
            if (!RenderMath.Finite(value))
                throw new RenderContractException("FORWARD_ATTRIBUTE_VALUE", $"Attribute '{name}' requires finite values.");
    }

    /// <summary>Read a single value. Unused components are zero.</summary>
    public Vector4 this[int index] => data[index];

    internal ReadOnlySpan<Vector4> Data => data;
    internal long ByteCount => (long)data.Length * 16;

    private static Vector4[] Pack<T>(ReadOnlySpan<T> values, Func<T, Vector4> pack)
    {
        var result = new Vector4[values.Length];
        for (int i = 0; i < result.Length; i++) result[i] = pack(values[i]);
        return result;
    }

    internal static void ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 40 || !First(name[0]) ||
            name.Any(c => !First(c) && (c < '0' || c > '9')))
            throw new RenderContractException("FORWARD_ATTRIBUTE_NAME", $"'{name}' must be a GLSL identifier with at most 40 ASCII characters.");

        static bool First(char value) => value is '_' or >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    }

    internal bool SameData(ForwardAttribute other) => ReferenceEquals(this, other) ||
        Name == other.Name && Type == other.Type && MemoryMarshal.AsBytes(Data).SequenceEqual(MemoryMarshal.AsBytes(other.Data));

    internal ForwardAttribute Remap(IReadOnlyList<int> indices)
    {
        var remap = new Vector4[indices.Count];
        for (int i = 0; i < remap.Length; i++) remap[i] = data[indices[i]];
        return new(Name, Type, remap);
    }

    internal static ForwardAttribute Restore(string name, ShaderValueType type, Vector4[] data) => new(name, type, data);
}
