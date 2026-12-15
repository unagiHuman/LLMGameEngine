using System.Text;

namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    internal ShaderGlslArithmetic.Value UniformIndex(ShaderGlslArithmetic.Value index, int first,
        int stride, int length, ShaderSourceSpan at)
    {
        var type = Node(first).Type;
        int id = AppendNode(ShaderOperation.UniformIndex, type, ShaderSemantic.None,
            [index.Node.NodeId, first, checked(first + stride * (length - 1))], [stride], null, at);
        return new(new ShaderValue(this, id), type);
    }
}

// The IR describes a validated range of uniform nodes. The enclosing pass owns
// the actual slot numbers (linked float4 material slots or packed compute floats).
internal static class UniformIndexSource
{
    private static int Last(ShaderNode n) => (n.Arguments[2] - n.Arguments[1]) / (int)n.Values[0];

    internal static int Resolve(ShaderNode n, ShaderNode[] nodes, float bits)
    {
        int index = nodes[n.Arguments[0]].Type == ShaderValueType.UInt
            ? (int)Math.Min(BitConverter.SingleToUInt32Bits(bits), (uint)Last(n))
            : Math.Clamp(BitConverter.SingleToInt32Bits(bits), 0, Last(n));
        return n.Arguments[1] + (int)n.Values[0] * index;
    }

    private static string Name(ShaderProgram p, ShaderNode n) =>
        FormattableString.Invariant($"_engineUniform{p.Stage}{n.Id}");

    internal static string Signature(ShaderProgram p, ShaderNode n) =>
        $"{ShaderTypes.Slang(n.Type)} {Name(p, n)}(uint i)";

    internal static string Call(ShaderProgram p, ShaderNode n)
    {
        string x = FormattableString.Invariant($"_engineN{n.Arguments[0]}");
        string bounded = p.NodeData[n.Arguments[0]].Type == ShaderValueType.UInt
            ? FormattableString.Invariant($"min({x},{Last(n)}u)")
            : FormattableString.Invariant($"uint(clamp({x},0,{Last(n)}))");
        return $"{Name(p, n)}({bounded})";
    }

    internal static ShaderParameter[] MaterialLayout(ShaderProgram fragment, ShaderProgram vertex,
        Dictionary<string, ShaderParameter> fields)
    {
        // The same array can be read from both stages. Keep the declaration order
        // of array elements, including all four matrix columns, exactly once.
        var layout = new List<ShaderParameter>(fields.Count);
        foreach (var p in new[] { fragment, vertex })
        {
            if (!p.UsesUniformIndex) continue;
            foreach (var node in p.NodeData)
                if (node.Operation == ShaderOperation.Uniform && fields.Remove(node.Name!, out var field))
                    layout.Add(field);
        }
        layout.AddRange(fields.Values.OrderBy(field => field.Name, StringComparer.Ordinal));
        return layout.ToArray();
    }

    internal static string Helpers(ShaderProgram p, ShaderParameter[]? material = null)
    {
        if (!p.UsesUniformIndex) return "";
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        int offset = 0;
        foreach (var field in material ?? p.Parameters)
        {
            if (field.Kind != "uniform") continue;
            slots.Add(field.Name, offset);
            offset += material is null ? ShaderTypes.Components(field.Type) : 1;
        }
        var s = new StringBuilder();
        foreach (var n in p.NodeData)
        {
            if (n.Operation != ShaderOperation.UniformIndex) continue;
            int first = n.Arguments[1], stride = (int)n.Values[0], width = ShaderTypes.Components(n.Type);
            int step = stride * (material is null ? width : 1);
            int start = slots[p.NodeData[first].Name!];
            for (int i = 1; i <= Last(n); i++)
                if (slots[p.NodeData[first + i * stride].Name!] != start + step * i)
                    throw new RenderContractException("SHADER_UNIFORM_ARRAY_LAYOUT");
            string value = material is null
                ? string.Join(",", Enumerable.Range(0, width).Select(k => $"uniformValues[at+{k}]"))
                : "_engineMaterialParameters.values[at]." + "xyzw"[..width];
            s.AppendLine(FormattableString.Invariant($"{Signature(p, n)} {{ uint at={start}u+i*{step}u; return {ShaderTypes.Slang(n.Type)}({value}); }}"));
        }
        return s.ToString();
    }
}
