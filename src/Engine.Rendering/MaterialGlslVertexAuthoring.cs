using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal const string ThreePbrMapSource = "<three-pbr-map>";
    internal static bool IsThreeAoVertex(ShaderProgram vertex) => vertex.GlslVertexSource?.File == ThreePbrMapSource;

    private static string ScopeGlslVertexFunctions(string source,ShaderProgram program,string fragmentSource)
    {
        if(!program.HasGlslVertex)return source;
        foreach(var function in program.GraphFunctionData)
            source=Regex.Replace(source,"\\b"+Regex.Escape(function.Name)+"\\b","_engineVertexGraph_"+function.Name);
        // Both stages declare the per-invocation GLSL control state in one Slang module. Give the
        // vertex copy its own names only when the fragment also declares them, so single-stage sources stay unchanged.
        foreach(string state in (string[])[ShaderGlslControl.LimitReached,ShaderGlslControl.InvocationIterations,"_engineWhenInvalid","_engineWhenCheck"])
            if(Regex.IsMatch(fragmentSource,"\\b"+state+"\\b")&&Regex.IsMatch(source,"\\b"+state+"\\b"))
                source=Regex.Replace(source,"\\b"+state+"\\b","_engineVertex"+state[7..]);
        return source;
    }
    private static bool IsGlslVaryingInput(ShaderProgram fragment,ShaderParameter parameter)
        => GlslVaryingLocation(fragment,parameter)>=0;

    private static int GlslVaryingLocation(ShaderProgram fragment,ShaderParameter parameter)
    {
        var varyings=fragment.GlslVaryingData;
        for(int i=0;i<varyings.Length;i++)
            if(fragment.NodeData[varyings[i].NodeId!.Value].Name==parameter.Name)return i;
        return -1;
    }

    private static string? GlslVaryingArgument(ShaderProgram fragment,ShaderParameter parameter)
    {
        int index=GlslVaryingLocation(fragment,parameter);
        return index<0?null:FormattableString.Invariant($"i._engineVarying{index}");
    }

    private static void ValidateGlslVertexMaterial(ShaderProgram fragment,ShaderProgram vertex)
    {
        if(vertex.HasGlslVertex)
        {
            const string hint=ShaderGlslVaryings.ForwardSupport;
            if(IsStraightAlpha(fragment))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED",hint+" "+GlslTranslucentSupport);
            if(RenderGrassWind.IsMaterial(fragment))throw new RenderContractException("MATERIAL_GLSL_VERTEX_GRASS_WIND_UNSUPPORTED",
                "The grass wind material owns its vertex deformation. "+hint+" "+GlslTranslucentSupport);
            bool threeAo = IsThreeAoVertex(vertex) && fragment.SurfaceOutputs?.ThreePbrFactors is not null;
            if(IsPremultiplied(fragment)&&!fragment.HasGlslTranslucentMaterial&&!threeAo||IsTemporal(fragment)||CastsMaskedShadow(fragment)&&!IsGlslDiscard(fragment)&&!IsAlphaToCoverage(fragment)&&!IsThreeAlphaTest(fragment))
                throw new RenderContractException("MATERIAL_GLSL_VERTEX_OPAQUE_REQUIRED",
                    "This material uses a separate layer, temporal vertex, or masked shadow path. "+hint+" "+GlslTranslucentSupport);

        }
        foreach(var input in fragment.GlslVaryingData)
        {
            var output=vertex.GlslVaryings.FirstOrDefault(v=>v.Name==input.Name);
            if(output?.NodeId is null||output.Type!=input.Type||output.Flat!=input.Flat||output.Centroid!=input.Centroid)
                throw ShaderGlslVaryings.Mismatch(input,output,input.Source);
        }
    }

    private static string GlslVertexForwardSource(string source,ShaderProgram fragment,ShaderProgram vertex)
    {
        if(!vertex.HasGlslVertex)return source;
        const string outputEnd="uint objectId:TEXCOORD4; };";
        var declarations=new StringBuilder(outputEnd[..^3]);
        if (!vertex.UsesThreeGpuMath)
            declarations.Append(CultureInfo.InvariantCulture,
                $" [[vk::location({ShaderGlslVaryings.StatusLocation})]] noperspective float4 _engineVertexStatus:TEXCOORD5;");
        var writes=new StringBuilder(vertex.UsesThreeGpuMath ? "" : "o._engineVertexStatus=_engineVertexFaultVarying(_engineVertex.fault);");
        var outputs=vertex.GlslVaryings;
        var inputs=fragment.GlslVaryingData;
        for(int i=0;i<inputs.Length;i++)
        {
            var varying=inputs[i];
            int field=Array.FindIndex(outputs,v=>v.Name==varying.Name);
            string type=ShaderTypes.Slang(varying.Type);
            string interpolation = varying.Flat ? "nointerpolation " : varying.Centroid ? "centroid " : "";
            declarations.Append(CultureInfo.InvariantCulture,
                $" [[vk::location({ShaderGlslVaryings.FirstLocation+i})]] {interpolation}{type} _engineVarying{i}:TEXCOORD{ShaderGlslVaryings.SemanticIndex(i)};");
            writes.Append(vertex.UsesThreeGpuMath
                ? FormattableString.Invariant($"o._engineVarying{i}=_engineVertex.varying{field};")
                : FormattableString.Invariant($"o._engineVarying{i}=_engineVertex.fault==0u?_engineVertex.varying{field}:{type}(0);"));
        }
        declarations.Append(" };");
        source=ReplaceGlslVertexTemplate(source,outputEnd,declarations.ToString());
        return ReplaceGlslVertexTemplate(source,"o.objectId=i.objectId;return o;\n}",
            "o.objectId=i.objectId;"+writes+"return o;\n}",firstOnly:true);
    }

    private static string ReplaceGlslVertexTemplate(string source,string original,string replacement,bool firstOnly=false)
    {
        int index=source.IndexOf(original,StringComparison.Ordinal);
        if(index<0||!firstOnly&&source.IndexOf(original,index+original.Length,StringComparison.Ordinal)>=0)
            throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        return source[..index]+replacement+source[(index+original.Length)..];
    }

    private static string GlslVertexLocal(ShaderProgram vertex,string call)
        =>vertex.HasGlslVertex&&!vertex.UsesThreeGpuMath?call.Replace("float4 local=_engineVertex.position;",
            ShaderGlslVertexChecks.DisplacementAudit(vertex)+
            "if(_engineVertex.fault!=0u){_engineVertex.position=float4(i.position,1);_engineVertex.normal=i.normal;}float4 local=_engineVertex.position;",StringComparison.Ordinal):call;

    private static string GlslVertexInvalidFragment(ShaderProgram vertex)
        =>vertex.HasGlslVertex&&!vertex.UsesThreeGpuMath?
            "if(i._engineVertexStatus.x>0){FragmentOutput invalid;invalid.color=_engineVertexInvalidColor(i._engineVertexStatus);invalid.objectId=i.objectId;return invalid;}\n ":"";

    private static string GlslVertexFragmentBody(string source,string entry,ShaderProgram vertex)
    {
        if(!vertex.HasGlslVertex)return source;
        string start="FragmentOutput "+entry+"(VertexOutput i)\n{\n ";
        return ReplaceGlslVertexTemplate(source,start,start+GlslVertexInvalidFragment(vertex));
    }

    internal static bool LinksThreeColorVertex(ShaderProgram fragment, ShaderProgram vertex) =>
        fragment.UsesThreeGpuMath && vertex.UsesThreeGpuMath && vertex.HasGlslVertex &&
        fragment.SurfaceOutputs?.LightingRadiance is not null;

    internal const string ThreeColorVertexRevision = "three-color-vertex-packed-matrices-v1";
    internal const string ThreeAuthorViewProjection = "threeAuthorViewProjection";
    internal const string ThreeRaster = "threeRaster";
    internal const string ThreeFragCoord = "engineThreeFragCoord";
    // Color passes flip y to the OpenGL bottom-left origin of the color raster. A shadow
    // evaluation reads its own shadow-map raster position (Vulkan top-left origin).
    internal const string ThreeFragCoordArgument = "float4(i.position.x,frame.threeRaster.x-i.position.y,i.position.z,i.position.w)";
    private const string ThreeShadowFragCoordArgument = "float4(i.position.x,i.position.y,i.position.z,i.position.w)";
    private const string ThreeJitter = "frame.threeRaster.yz";

    internal static bool ReadsThreeFragCoord(ShaderProgram fragment) =>
        fragment.Parameters.Any(p => p is { Name: ThreeFragCoord, Kind: "input", Type: ShaderValueType.Float4, Semantic: ShaderSemantic.None });

    internal static bool UsesThreeRasterFrame(ShaderProgram fragment, ShaderProgram vertex) =>
        ReadsThreeFragCoord(fragment) || ThreeVertexInputs.ClipOutputIndex(vertex) >= 0;

    private static string ThreeRasterSource(string source, ShaderProgram fragment, ShaderProgram vertex)
    {
        if (!UsesThreeRasterFrame(fragment, vertex)) return source;
        source = ReplaceGlslVertexTemplate(source, "float4 viewParameters; };",
            $"float4 viewParameters; row_major float4x4 {ThreeAuthorViewProjection}; float4 {ThreeRaster}; }};");
        int clipIndex = ThreeVertexInputs.ClipOutputIndex(vertex);
        if (clipIndex < 0) return source;

        // Author varyings and reads of gl_Position keep the original OpenGL value.
        // Apply the Vulkan Y/depth conversion and TAA offset only to SV_Position.
        const string fixedClip = "o.position=transformRows(world,frame.viewRows);";
        string clip = FormattableString.Invariant($"_engineVertex.varying{clipIndex}");
        string converted = $"float4 _engineClip={clip};float4 _engineRasterClip=float4(_engineClip.x,-_engineClip.y,(_engineClip.z+_engineClip.w)*0.5,_engineClip.w);"
            + $"_engineRasterClip.xy+={ThreeJitter}*_engineClip.w;";
        string position = vertex.UsesThreeGpuMath ? "_engineRasterClip" :
            "_engineVertex.fault==0u?_engineRasterClip:transformRows(world,frame.viewRows)";
        source = ReplaceGlslVertexTemplate(source, fixedClip, converted + $"o.position={position};");

        const string entry = "[shader(\"vertex\")]\nfloat4 shadowMain(VertexInput i):SV_Position";
        int start = source.IndexOf(entry, StringComparison.Ordinal);
        // This generated wrapper can contain nested blocks (notably the vertex fault fallback).
        int open = start < 0 ? -1 : source.IndexOf('{', start + entry.Length);
        if (open < 0) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        int end = open, depth = 1;
        while (++end < source.Length)
        {
            if (source[end] == '{') depth++;
            if (source[end] == '}' && --depth == 0) break;
        }
        if (depth != 0) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        string body = ThreeClipShadowBody(ShadowVertexBody(source), vertex, out string helpers);
        return source[..start] + helpers + entry + body + "return o.position;}"+ source[(end + 1)..];
    }

    private static string ThreeClipShadowBody(string body, ShaderProgram vertex, out string helpers)
    {
        body = ThreeShadowEvaluation(body, vertex, out helpers);
        return body.Replace(ThreeJitter, "float2(0,0)", StringComparison.Ordinal)
            .Replace("transformRows(world,frame.viewRows)", "transformRows(world,frame.lightRows)", StringComparison.Ordinal);
    }

    internal static string ThreeColorVertexSource(string source, IReadOnlySet<uint> locations, ShaderProgram vertex)
    {
        // The shared wrapper still supplies the shadow and screen-data entries. The
        // regular color vertex exports only the union read by its compiled fragments.
        string linked = ReplaceGlslVertexTemplate(source,
            "[shader(\"vertex\")]\nVertexOutput vertexMain(VertexInput i)",
            "\nVertexOutput _engineThreeColorVertexValues(VertexInput i)");
        linked = ReplaceGlslVertexTemplate(linked, "float4 viewRows[4];", "row_major float4x4 viewRows;");
        linked = ReplaceGlslVertexTemplate(linked, "return p.x*rows[0]+p.y*rows[1]+p.z*rows[2]+p.w*rows[3];}",
            "return mul(p,float4x4(rows[0],rows[1],rows[2],rows[3]));}\nfloat4 transformRows(float4 p,float4x4 rows){return mul(p,rows);}");
        // The authored matrix expression uses the same constructor. Slang can share
        // its world transform with the clip position when both consume the same point.
        linked = linked.Replace("float4 world=local.x*i.m0+local.y*i.m1+local.z*i.m2+local.w*i.m3;",
            "float4 world=mul(local,float4x4(i.m0,i.m1,i.m2,i.m3));", StringComparison.Ordinal);
        linked = CompactThreeColorVertexGraph(linked, vertex);
        var text = new StringBuilder(linked);
        text.AppendLine("struct _engineThreeColorVertexOutput { float4 position:SV_Position;");
        string copies = AppendLinkedVertexOutputs(source, locations, text, "MATERIAL_THREE_VERTEX_INTERFACE");
        return text.AppendLine("};")
            .AppendLine("[shader(\"vertex\")] _engineThreeColorVertexOutput vertexMain(VertexInput i){")
            .AppendLine("VertexOutput values=_engineThreeColorVertexValues(i); _engineThreeColorVertexOutput result;")
            .AppendLine("result.position=values.position;")
            .Append(copies).AppendLine("return result;}").ToString();
    }

    private static string CompactThreeColorVertexGraph(string source, ShaderProgram vertex)
    {
        const string signature = "_engineVertexResult engineVertex(";
        const string composed = "_engineThreeAuthorViewProjection";
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        int end = start < 0 ? -1 : source.IndexOf("\n}", start, StringComparison.Ordinal);
        if (end < 0) throw new RenderContractException("MATERIAL_THREE_VERTEX_INTERFACE");
        string body = Regex.Replace(source[start..end], @"(?m)^(    float[234] _engineN(\d+) = )[^\r\n]+;$", match =>
        {
            var nodes = vertex.NodeData;
            var node = nodes[int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)];
            string? expression = ThreeVertexVectorExpression(nodes, node);
            if (!vertex.UsesConditionalRegions && !vertex.UsesFoldRanges && ThreeCameraProduct(nodes, node, "Projection") &&
                ThreeCameraProduct(nodes, nodes[node.Arguments[0]], "View"))
                expression = FormattableString.Invariant($"mul(_engineN{nodes[node.Arguments[0]].Arguments[0]}, {composed})");
            return expression is null ? match.Value : match.Groups[1].Value + expression + ";";
        });
        source = source[..start] + body + source[end..];
        if (!body.Contains(composed, StringComparison.Ordinal)) return source;
        source = ReplaceGlslVertexTemplate(source, signature, signature + "float4x4 " + composed + ", ");
        if (!source.Contains("float4 " + ThreeRaster + ";", StringComparison.Ordinal))
            source = ReplaceGlslVertexTemplate(source, "float4 viewParameters; };",
                "float4 viewParameters; row_major float4x4 " + ThreeAuthorViewProjection + "; };");
        return source.Replace("_engineVertex=engineVertex(",
            "_engineVertex=engineVertex(frame." + ThreeAuthorViewProjection + ",", StringComparison.Ordinal);
    }

    private static bool ThreeCameraProduct(ReadOnlySpan<ShaderNode> nodes, ShaderNode node, string matrix)
    {
        if (node.Operation != ShaderOperation.GlslTypedNumeric || node.Name != "matrixTimesVector" ||
            node.Type != ShaderValueType.Float4 || node.Arguments.Length != 5) return false;
        for (int column = 0; column < 4; column++)
        {
            var input = nodes[node.Arguments[column + 1]];
            if (input.Operation != ShaderOperation.Input || input.Type != ShaderValueType.Float4 ||
                input.Semantic != ShaderSemantic.None || input.Name !=
                FormattableString.Invariant($"engineThreeFrame{matrix}{column}")) return false;
        }
        return true;
    }

    private static string? ThreeVertexVectorExpression(ReadOnlySpan<ShaderNode> nodes, ShaderNode node)
    {
        if (node.Operation != ShaderOperation.NumericConstruct || node.Arguments.Length < 2 ||
            node.Type is not (ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4)) return null;
        var first = nodes[node.Arguments[0]];
        if (first.Operation != ShaderOperation.Components || first.Type != ShaderValueType.Float) return null;
        int owner = first.Arguments[0];
        Span<char> components = stackalloc char[4];
        int count = 0;
        foreach (int argument in node.Arguments)
        {
            var component = nodes[argument];
            if (component.Operation != ShaderOperation.Components || component.Type != ShaderValueType.Float ||
                component.Arguments[0] != owner) break;
            components[count++] = "xyzw"[(int)component.Values[0]];
        }
        if (count < 2) return null;
        string vector = FormattableString.Invariant($"_engineN{owner}");
        if (!components[..count].SequenceEqual("xyzw".AsSpan(0, count)) || ShaderTypes.Slang(nodes[owner].Type) != "float" + count)
            vector += "." + new string(components[..count]);
        if (count == node.Arguments.Length) return vector;
        return ShaderTypes.Slang(node.Type) + "(" + vector + "," + string.Join(",", node.Arguments[count..]
            .Select(id => FormattableString.Invariant($"_engineN{id}"))) + ")";
    }
}
