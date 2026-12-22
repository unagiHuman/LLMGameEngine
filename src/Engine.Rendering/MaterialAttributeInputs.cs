using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

internal readonly record struct MaterialAttribute(string Name, ShaderValueType Type, bool PerInstance);

internal static class MaterialAttributeInputs
{
    private const string VertexPrefix = "engineVertexAttribute_";
    private const string InstancePrefix = "engineInstanceAttribute_";
    internal const string VertexColor = "engineVertexColor";
    internal const string FragmentColor = "engineInterpolatedColor";
    internal const int Binding = 6;
    internal const int Location = 14;

    internal static string ParameterName(string name, bool perInstance)
        => (perInstance ? InstancePrefix : VertexPrefix) + name;

    internal static bool TryAttribute(ShaderParameter parameter, out MaterialAttribute attribute)
    {
        string name = parameter.Name;
        if (parameter.Kind == "input" && parameter.Semantic == ShaderSemantic.None &&
            parameter.Type is ShaderValueType.Float or ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4)
        {
            bool perInstance = name.StartsWith(InstancePrefix, StringComparison.Ordinal);
            if (perInstance || name.StartsWith(VertexPrefix, StringComparison.Ordinal))
            {
                name = name[(perInstance ? InstancePrefix.Length : VertexPrefix.Length)..];
                ForwardAttribute.ValidateName(name);
                attribute = new(name, parameter.Type, perInstance);
                return true;
            }
        }
        attribute = default;
        return false;
    }

    internal static MaterialAttribute[] For(ShaderProgram vertex)
        => vertex.Parameters.Select(p => TryAttribute(p, out var a) ? (MaterialAttribute?)a : null)
            .Where(a => a.HasValue).Select(a => a!.Value).ToArray();

    internal static bool ReadVertexColor(ShaderProgram vertex)
        => vertex.Parameters.Any(p => ColorParameter(p, VertexColor));

    internal static bool ReadFragmentColor(ShaderProgram fragment)
        => fragment.Parameters.Any(p => ColorParameter(p, FragmentColor));

    internal static bool ColorParameter(ShaderParameter p, string name)
        => p.Name == name && p.Kind == "input" && p.Type == ShaderValueType.Float4 && p.Semantic == ShaderSemantic.None;

    internal static bool Required(ShaderProgram vertex, ShaderProgram fragment)
        => ReadVertexColor(vertex) || ReadFragmentColor(fragment) || vertex.Parameters.Any(p => TryAttribute(p, out _));

    internal static void Validate(ShaderProgram vertex, ShaderProgram fragment)
    {
        var attributes = For(vertex);
        int vertexCount = attributes.Count(a => !a.PerInstance);
        int instanceCount = attributes.Length - vertexCount;
        if (Three.THREE.CurrentLimits is { } limits && attributes.Length > limits.Attributes)
            throw new RenderContractException("THREE_ATTRIBUTE_CAPACITY",
                $"Program '{vertex.EntryPoint}' uses {attributes.Length} named attributes, maxVertexInputAttributes={limits.Attributes}.");
        if (vertex.Capacity != ShaderCapacity.DeviceBudget &&
            (vertexCount > ForwardMesh.MaximumVertexAttributes || instanceCount > ForwardInstance.MaximumInstanceAttributes))
            throw new RenderContractException("MATERIAL_ATTRIBUTE_CAPACITY",
                $"Material program requests {vertexCount} vertex and {instanceCount} instance attributes; maximum is four of each.");
        if (ReadFragmentColor(fragment) && fragment.GlslVaryingData.Length >= ShaderGlslVaryings.Capacity(fragment.Capacity))
            throw new RenderContractException("MATERIAL_GLSL_VARYING_CAPACITY", "vColor uses one additional smooth varying location.");
    }

    internal static string Argument(ShaderProgram vertex, ShaderProgram fragment, ShaderParameter parameter)
    {
        if (ColorParameter(parameter, VertexColor)) return ColorArgument;
        if (!TryAttribute(parameter, out var wanted))
            throw new RenderContractException("MATERIAL_VERTEX_PARAMETER", parameter.Name);
        var inputs = For(vertex).Where(a => a.PerInstance == wanted.PerInstance).ToArray();
        int slot = Array.IndexOf(inputs, wanted);
        int vertexStride = For(vertex).Count(a => !a.PerInstance);
        string index = wanted.PerInstance ? $"i.engineAttributeOffsets.y+{slot}" : $"i.engineAttributeOffsets.x+i.engineVertexId*{vertexStride}+{slot}";
        string component = parameter.Type switch
        {
            ShaderValueType.Float => ".x",
            ShaderValueType.Float2 => ".xy",
            ShaderValueType.Float3 => ".xyz",
            _ => ""
        };
        return "_engineAttributes[" + index + "]" + component;
    }

    internal const string ColorArgument = "(i.engineAttributeOffsets.z==0xffffffffu ? float4(1) : _engineAttributes[i.engineAttributeOffsets.z+i.engineVertexId])";

    internal static string ValidateReflection(string json)
    {
        const string code = "MATERIAL_ATTRIBUTE_REFLECTION";
        try
        {
            using var reflection = JsonDocument.Parse(json);
            var parameters = reflection.RootElement.GetProperty("parameters");
            using var filtered = new MemoryStream();
            using (var writer = new Utf8JsonWriter(filtered))
            {
                writer.WriteStartObject();
                writer.WriteStartArray("parameters");
                bool found = false;
                foreach (var parameter in parameters.EnumerateArray())
                {
                    if (parameter.GetProperty("name").GetString() != "_engineAttributes")
                    {
                        parameter.WriteTo(writer);
                        continue;
                    }
                    var binding = parameter.GetProperty("binding");
                    var type = parameter.GetProperty("type");
                    var value = type.GetProperty("resultType");
                    var element = value.GetProperty("elementType");
                    var sizes = type.GetProperty("sizes");
                    if (found || binding.GetProperty("kind").GetString() != "descriptorTableSlot" ||
                        binding.GetProperty("index").GetInt32() != Binding ||
                        binding.TryGetProperty("space", out var space) && space.GetInt32() != 0 ||
                        type.GetProperty("kind").GetString() != "resource" || type.GetProperty("baseShape").GetString() != "structuredBuffer" ||
                        type.TryGetProperty("access", out var access) && access.GetString() != "read" ||
                        value.GetProperty("kind").GetString() != "vector" || value.GetProperty("elementCount").GetInt32() != 4 ||
                        element.GetProperty("kind").GetString() != "scalar" || element.GetProperty("scalarType").GetString() != "float32" ||
                        sizes.GetArrayLength() != 1 || sizes[0].GetProperty("kind").GetString() != "descriptorTableSlot" || sizes[0].GetProperty("value").GetInt32() != 1)
                        throw new RenderContractException(code, "Expected one read-only StructuredBuffer<float4> at set 0, binding 6.");
                    found = true;
                }
                if (!found) throw new RenderContractException(code, "The Forward attribute buffer is missing.");
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(filtered.ToArray());
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new RenderContractException(code, "Invalid Forward attribute buffer reflection.");
        }
    }

    internal static string VertexSource(string source, ShaderProgram vertex, ShaderProgram fragment)
    {
        if (!Required(vertex, fragment)) return source;
        const string input = "struct VertexInput {";
        source = source.Replace(input,
            "[[vk::binding(6,0)]] StructuredBuffer<float4> _engineAttributes;\n" +
            input + " uint engineVertexId:SV_VertexID; [[vk::location(14)]] uint3 engineAttributeOffsets:TEXCOORD16;", StringComparison.Ordinal);
        if (!ReadFragmentColor(fragment)) return source;
        int location = ShaderGlslVaryings.FirstLocation + fragment.GlslVaryingData.Length;
        source = source.Replace("struct VertexOutput {",
            $"struct VertexOutput {{ [[vk::location({location})]] float4 engineVertexColor:TEXCOORD17;", StringComparison.Ordinal);
        return source.Replace("o.uv=i.uv;o.color=i.color;", $"o.uv=i.uv;o.color=i.color;o.engineVertexColor={ColorArgument};", StringComparison.Ordinal);
    }
}
