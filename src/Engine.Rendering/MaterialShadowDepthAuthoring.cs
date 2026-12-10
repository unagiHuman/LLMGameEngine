using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    // Both entry points use the color program's computation and interpolation rules. The
    // shadow fragment observes only coverage, so Slang can eliminate unrelated work even
    // across functions, derivatives and structured control flow.
    internal static string WrapShadowDepth(string source, ShaderProgram fragment, bool threeCamera = true)
    {
        ValidateMaskedShadowInputs(fragment);
        int entry = source.IndexOf("FragmentOutput fragmentMain(", StringComparison.Ordinal);
        int start = entry < 0 ? -1 : source.IndexOf("_engineSurfaceInvalid=false;", entry, StringComparison.Ordinal);
        int call = start < 0 ? -1 : source.IndexOf("_engineSurface _engineAuthoredSurface=", start, StringComparison.Ordinal);
        int end = call < 0 ? -1 : source.IndexOf(';', call);
        if (end < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        string facing = ReadsFrontFacing(fragment) ? ",bool _engineFrontFacing:SV_IsFrontFace" : "";
        string evaluation = ShadowViewEvaluation(source[start..(end + 1)], fragment, out string helpers);
        if (threeCamera)
        {
            evaluation = ThreeShadowEvaluation(evaluation, fragment, out string cameraHelper);
            if (!source.Contains(ThreeShadowEye, StringComparison.Ordinal)) helpers += cameraHelper;
        }
        return source + helpers + "\n[shader(\"fragment\")] void maskedShadowFragmentMain(VertexOutput i" + facing + "){"
            + evaluation
            + "float coverage=_engineAuthoredSurface.baseColor.w;"
            + "if(!_engineSurfaceFinite(coverage)||coverage<.5||coverage>1)discard;}\n";
    }

    private static string ShadowViewEvaluation(string evaluation, ShaderProgram fragment, out string helpers)
    {
        helpers = "";
        if (ReadsThreeFragCoord(fragment))
            evaluation = evaluation.Replace(ThreeFragCoordArgument, ThreeShadowFragCoordArgument, StringComparison.Ordinal);
        if (!fragment.Parameters.Any(p => p.Kind == "input" && IsShadowViewInput(p.Name))) return evaluation;

        // The color and depth-prepass entries keep their original frame values. The
        // shadow body reads the matrix for the exact raster slice, including point faces.
        evaluation = evaluation.Replace("frame.viewRows[", "frame.lightRows[", StringComparison.Ordinal);
        if (!fragment.Parameters.Any(p => p.Kind == "input" &&
            p.Name is "worldViewDirection" or ViewDepthInput or ViewNormalInput or ViewDirectionInput))
            return evaluation;

        helpers = "\n" + ShadowViewHelpers + "\n";
        return evaluation.Replace("_engineSurface _engineAuthoredSurface=",
                "_engineShadowView _engineLightView=_engineGetShadowView(i.world);_engineSurface _engineAuthoredSurface=", StringComparison.Ordinal)
            .Replace(MaterialViewDepthArgument, "_engineLightView.depth", StringComparison.Ordinal)
            .Replace(MaterialWorldViewDirectionArgument, "_engineLightView.toEye", StringComparison.Ordinal)
            .Replace(MaterialViewNormalArgument, "_engineShadowToView(geometricNormal,_engineLightView)", StringComparison.Ordinal)
            .Replace(MaterialViewDirectionArgument, "_engineShadowToView(_engineLightView.toEye,_engineLightView)", StringComparison.Ordinal);
    }

    private const string ShadowViewHelpers = """
        struct _engineShadowView
        {
            float3 right;
            float3 up;
            float3 back;
            float3 toEye;
            float depth;
        };

        _engineShadowView _engineGetShadowView(float3 world)
        {
            float3 x = float3(frame.lightRows[0].x, frame.lightRows[1].x, frame.lightRows[2].x);
            float3 y = float3(frame.lightRows[0].y, frame.lightRows[1].y, frame.lightRows[2].y);
            float3 z = float3(frame.lightRows[0].z, frame.lightRows[1].z, frame.lightRows[2].z);
            float3 w = float3(frame.lightRows[0].w, frame.lightRows[1].w, frame.lightRows[2].w);
            bool perspective = dot(w,w) > 0;
            float3 depthAxis = perspective ? w : z;
            float4 clip = transformRows(float4(world,1),frame.lightRows);
            _engineShadowView view;
            view.back = -normalize(depthAxis);
            view.right = normalize(x - view.back * dot(x,view.back));
            view.up = normalize(cross(view.back,view.right));
            view.depth = max(0,(perspective ? clip.w : clip.z) / length(depthAxis));
            view.toEye = view.back;
            if (perspective)
            {
                // The eye is the intersection of clip.x=0, clip.y=0 and clip.w=0.
                float3 yz = cross(y,w);
                float3 delta = -(clip.x*yz + clip.y*cross(w,x) + clip.w*cross(x,y)) / dot(x,yz);
                view.toEye = normalizedOr(delta,view.back);
            }
            return view;
        }

        float3 _engineShadowToView(float3 direction, _engineShadowView view)
        {
            return float3(dot(direction,view.right),dot(direction,view.up),dot(direction,view.back));
        }
        """;

    private static string ThreeShadowEvaluation(string body, ShaderProgram program, out string helpers)
    {
        helpers = "";
        if (!ThreeVertexInputs.IsThreeProgram(program)) return body;
        var replacements = program.Parameters.Select(p => ThreeVertexInputs.IsDisplayInput(p)
            ? "0.0" : ThreeVertexInputs.ShadowCameraArgument(p)).ToArray();
        if (replacements.All(argument => argument is null)) return body;
        if (replacements.Contains("_engineThreeShadowEye()", StringComparer.Ordinal)) helpers = ThreeShadowEye;

        // Rewrite only the wrapper arguments, including the camera uniforms used by
        // single-view recipes. The color wrapper and the saved program stay intact.
        string call = program.Stage == ShaderStage.Vertex ? "_engineVertex=engineVertex("
            : "_engineAuthoredSurface=" + program.EntryPoint + "(";
        int start = body.IndexOf(call, StringComparison.Ordinal);
        if (start < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        start += call.Length;
        var text = new StringBuilder(body[..start]);
        foreach (var argument in replacements)
        {
            int end = start;
            int nesting = 0;
            for (; end < body.Length; end++)
            {
                char c = body[end];
                if (nesting == 0 && c is ',' or ')') break;
                if (c == '(') nesting++;
                if (c == ')') nesting--;
            }
            if (end == body.Length) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
            text.Append(argument ?? body[start..end]).Append(body[end]);
            start = end + 1;
        }
        return text.Append(body.AsSpan(start)).ToString();
    }

    private const string ThreeShadowEye = """

        float3 _engineThreeShadowEye()
        {
            float3 translation = frame.viewRows[3].xyz;
            return -float3(dot(frame.viewRows[0].xyz,translation), dot(frame.viewRows[1].xyz,translation),
                dot(frame.viewRows[2].xyz,translation));
        }

        """;

    private static string ShadowVertexBody(string source)
    {
        const string vertex = "VertexOutput vertexMain(VertexInput i)";
        int vertexStart = source.IndexOf(vertex, StringComparison.Ordinal);
        int bodyStart = vertexStart < 0 ? -1 : source.IndexOf('{', vertexStart);
        int bodyEnd = bodyStart < 0 ? -1 : source.IndexOf("return o;\n}", bodyStart, StringComparison.Ordinal);
        if (bodyEnd < 0) throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        return source[bodyStart..bodyEnd];
    }

    // The vertex output is derived from the compiled fragment interface. Retain exact
    // locations and interpolation qualifiers, including author-linked vertex varyings.
    internal static string ShadowDepthVertexSource(string source, IReadOnlySet<uint> locations, ShaderProgram vertex)
    {
        string body = ShadowVertexBody(source)
            .Replace("if(_engineVertex.fault!=0u){_engineVertex.position=float4(i.position,1);_engineVertex.normal=i.normal;}", "", StringComparison.Ordinal);
        bool clipOutput = ThreeVertexInputs.ClipOutputIndex(vertex) >= 0;
        body = clipOutput
            ? ThreeClipShadowBody(body, vertex, out string cameraHelper)
            : ThreeShadowEvaluation(body, vertex, out cameraHelper);
        body = Regex.Replace(body, @"(_engineVarying\d+=)_engineVertex\.fault==0u\?(_engineVertex\.varying\d+):\w+\(0\)", "$1$2");
        // Keep the original positional root for the clip-space validity check.
        // The color vertex still uses its complete numeric fault reporting.
        string vertexOnly = Regex.Replace(source,
            @"(_engineVertexOutput\.position=)_engineVertexChecked\((_engineN\d+),\d+u\)", "$1$2");
        var text = new StringBuilder(vertexOnly);
        if (!source.Contains(ThreeShadowEye, StringComparison.Ordinal)) text.Append(cameraHelper);
        text.Append("\nVertexOutput _engineShadowVertexValues(VertexInput i)").Append(body).AppendLine("return o;}");
        text.AppendLine("struct _engineShadowVertexOutput { float4 position:SV_Position;");
        string copies = AppendLinkedVertexOutputs(source, locations, text, "MATERIAL_SHADOW_VERTEX_INTERFACE");
        text.AppendLine("};")
            .AppendLine("[shader(\"vertex\")] _engineShadowVertexOutput maskedShadowMain(VertexInput i){")
            .AppendLine("VertexOutput values=_engineShadowVertexValues(i); _engineShadowVertexOutput result;")
            .AppendLine(clipOutput ? "float4 clip=values.position;" : "float4 clip=transformRows(float4(values.world,1),frame.lightRows);")
            .AppendLine("result.position=_engineSurfaceFinite(clip)?clip:float4(0,0,2,1);")
            .Append(copies).AppendLine("return result;}");
        return text.ToString();
    }

    private static string AppendLinkedVertexOutputs(string source, IReadOnlySet<uint> locations, StringBuilder text, string diagnostic)
    {
        const string structure = "struct VertexOutput {";
        int fieldsStart = source.IndexOf(structure, StringComparison.Ordinal);
        if (fieldsStart < 0) throw new RenderContractException(diagnostic);
        fieldsStart += structure.Length;
        int fieldsEnd = source.IndexOf('}', fieldsStart);
        if (fieldsEnd < 0) throw new RenderContractException(diagnostic);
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
        if (remaining.Count != 0) throw new RenderContractException(diagnostic);
        return copies.ToString();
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
                if (node.Name is "if" or "loop" or "fixed-loop") depth++;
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
