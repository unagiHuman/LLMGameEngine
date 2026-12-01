using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    // Both entry points use the color program's computation and interpolation rules. The
    // shadow fragment observes only coverage, so Slang can eliminate unrelated work even
    // across functions, derivatives and structured control flow.
    internal static string WrapShadowDepth(string source, ShaderProgram fragment)
    {
        ValidateMaskedShadowInputs(fragment);
        int entry = source.IndexOf("FragmentOutput fragmentMain(", StringComparison.Ordinal);
        int start = entry < 0 ? -1 : source.IndexOf("_engineSurfaceInvalid=false;", entry, StringComparison.Ordinal);
        int call = start < 0 ? -1 : source.IndexOf("_engineSurface _engineAuthoredSurface=", start, StringComparison.Ordinal);
        int end = call < 0 ? -1 : source.IndexOf(';', call);
        if (end < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        string facing = ReadsFrontFacing(fragment) ? ",bool _engineFrontFacing:SV_IsFrontFace" : "";
        return source + "\n[shader(\"fragment\")] void maskedShadowFragmentMain(VertexOutput i" + facing + "){"
            + source[start..(end + 1)]
            + "float coverage=_engineAuthoredSurface.baseColor.w;"
            + "if(!_engineSurfaceFinite(coverage)||coverage<.5||coverage>1)discard;}\n";
    }

    // The vertex output is derived from the compiled fragment interface. Retain exact
    // locations and interpolation qualifiers, including author-linked vertex varyings.
    internal static string ShadowDepthVertexSource(string source, IReadOnlySet<uint> locations)
    {
        const string structure = "struct VertexOutput {";
        const string vertex = "VertexOutput vertexMain(VertexInput i)";
        int fieldsStart = source.IndexOf(structure, StringComparison.Ordinal);
        if (fieldsStart < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        fieldsStart += structure.Length;
        int fieldsEnd = source.IndexOf('}', fieldsStart);
        int vertexStart = source.IndexOf(vertex, StringComparison.Ordinal);
        int bodyStart = vertexStart < 0 ? -1 : source.IndexOf('{', vertexStart);
        int bodyEnd = bodyStart < 0 ? -1 : source.IndexOf("return o;\n}", bodyStart, StringComparison.Ordinal);
        if (fieldsEnd < 0 || bodyEnd < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");

        string body = source[bodyStart..bodyEnd]
            .Replace("if(_engineVertex.fault!=0u){_engineVertex.position=float4(i.position,1);_engineVertex.normal=i.normal;}", "", StringComparison.Ordinal);
        body = Regex.Replace(body, @"(_engineVarying\d+=)_engineVertex\.fault==0u\?(_engineVertex\.varying\d+):\w+\(0\)", "$1$2");
        // Keep the original positional root for the clip-space validity check.
        // The color vertex still uses its complete numeric fault reporting.
        string vertexOnly = Regex.Replace(source,
            @"(_engineVertexOutput\.position=)_engineVertexChecked\((_engineN\d+),\d+u\)", "$1$2");
        var text = new StringBuilder(vertexOnly);
        text.Append("\nVertexOutput _engineShadowVertexValues(VertexInput i)").Append(body).AppendLine("return o;}");
        text.AppendLine("struct _engineShadowVertexOutput { float4 position:SV_Position;");
        var copies = new StringBuilder();
        var remaining = locations.ToHashSet();
        foreach (string field in source[fieldsStart..fieldsEnd].Split(';'))
        {
            var match = Regex.Match(field, @"\[\[vk::location\((\d+)\)\]\]\s+[^:]+\b(\w+):");
            if (!match.Success || !remaining.Remove(uint.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)))
                continue;
            string name = match.Groups[2].Value;
            text.Append(field).AppendLine(";");
            copies.Append("result.").Append(name).Append("=values.").Append(name).AppendLine(";");
        }
        if (remaining.Count != 0) throw new RenderContractException("MATERIAL_SHADOW_VERTEX_INTERFACE");
        text.AppendLine("};")
            .AppendLine("[shader(\"vertex\")] _engineShadowVertexOutput maskedShadowMain(VertexInput i){")
            .AppendLine("VertexOutput values=_engineShadowVertexValues(i); _engineShadowVertexOutput result;")
            .AppendLine("float4 clip=transformRows(float4(values.world,1),frame.lightRows);")
            .AppendLine("result.position=_engineSurfaceFinite(clip)?clip:float4(0,0,2,1);")
            .Append(copies).AppendLine("return result;}");
        return text.ToString();
    }

    private static IEnumerable<ShaderNode> ProjectedMipSamples(ShaderProgram fragment)
    {
        // Implicit derivatives require uniform control flow. Only promote top-level
        // literal LOD-zero image operations in the entry body.
        if (fragment.UsesConditionalRegions || fragment.UsesFoldRanges) yield break;
        var fields = FieldResources(fragment).Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
        var images = fragment.ResourceData.ToArray().Where(r => r.Kind == "texture2D" && !fields.Contains(r.Name))
            .Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        int depth = 0;
        foreach (var node in fragment.NodeData.ToArray())
        {
            if (ShaderGlslControl.IsOperation(node))
            {
                if (node.Name is "if" or "loop") depth++;
                if (node.Name is "end-if" or "end-loop") depth--;
            }
            if (depth == 0 && node.Operation == ShaderOperation.Sample2D && images.Contains(node.Name!) &&
                fragment.NodeData[node.Arguments[1]] is { Operation: ShaderOperation.Constant, Values: [0f] })
                yield return node;
        }
    }

    internal static string ShadowDepthMipSource(string source, ShaderProgram fragment, ShaderProgram vertex)
    {
        var samples = ProjectedMipSamples(fragment).ToArray();
        if (samples.Length == 0) return source;
        string signature = "_engineSurface " + fragment.EntryPoint + "(";
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        int end = start < 0 ? -1 : source.IndexOf("\n}", start, StringComparison.Ordinal);
        if (end < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        string function = source[start..end];
        foreach (var node in samples)
        {
            string args = FormattableString.Invariant($"_engineN{node.Arguments[0]}, _engineN{node.Arguments[1]}");
            string original = FormattableString.Invariant($"_engineN{node.Id} = _engineSample_{node.Name}({args})");
            string replacement = FormattableString.Invariant($"_engineN{node.Id} = _engineShadowMip_{node.Name}(_engineN{node.Arguments[0]})");
            if (!function.Contains(original, StringComparison.Ordinal))
                throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
            function = function.Replace(original, replacement, StringComparison.Ordinal);
        }
        var legacySamplers = ImageSamplers(fragment, vertex).Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        var textures = TextureResources(fragment);
        var affected = samples.Select(sample => sample.Name!).ToHashSet(StringComparer.Ordinal);
        var prototypes = new StringBuilder();
        var helpers = new StringBuilder();
        foreach (var (name, binding) in ImageSamplers(fragment, vertex, projectedMip: true))
        {
            if (!affected.Contains(name)) continue;
            int index = Array.FindIndex(textures, texture => texture.Name == name);
            int metadata = TextureMetadataSlot(fragment, vertex) + index;
            string sampler = "_engineMaterialImageSampler_" + name;
            if (!legacySamplers.Contains(name))
                helpers.AppendLine(FormattableString.Invariant($"[[vk::binding({binding},2)]] SamplerState {sampler};"));
            prototypes.AppendLine($"float4 _engineShadowMip_{name}(float2 uv);");
            helpers.AppendLine(FormattableString.Invariant($$"""
                float4 _engineShadowMip_{{name}}(float2 uv)
                {
                    if (_engineMaterialParameters.values[{{metadata}}].x == 1) return _engineSample_{{name}}(uv, 0);
                    bool valid = _engineSurfaceFinite(uv);
                    float4 value = _engineMaterialTexture{{index}}.Sample({{sampler}}, valid ? uv : float2(0));
                    return valid ? value : float4(0);
                }
                """));
        }
        return source[..start] + prototypes + function + source[end..] + helpers;
    }
}
