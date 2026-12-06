using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    public const string GBufferFragmentEntry = "fragmentGBufferMain";
    /// <summary>Evaluates Surface attributes, including explicitly declared same-frame Shadow samples. LightingRadiance, Scene lights and environment Cubes still require a later lighting stage.</summary>
    public static void ValidateGBuffer(ShaderProgram fragment, ShaderProgram vertex, RenderGBufferLayout layout)
    {
        ArgumentNullException.ThrowIfNull(fragment); ArgumentNullException.ThrowIfNull(vertex); ArgumentNullException.ThrowIfNull(layout);
        if (fragment.SurfaceOutputs?.Raster is not null)
            throw new RenderContractException("MATERIAL_RASTER_MRT_DEFERRED", "Use opaque Forward for the raster MRT material.");
        if (fragment.SurfaceOutputs?.FragmentDepth is not null)
            throw new RenderContractException("MATERIAL_GLSL_FRAG_DEPTH_FORWARD_REQUIRED", "Use a Windows Forward plan for gl_FragDepth.");
        if (IsGlslLit(fragment) || IsGlslDiscard(fragment))
            throw new RenderContractException("MATERIAL_GLSL_FORWARD_REQUIRED", "Use a Windows HDR Forward plan for lit GLSL or GLSL discard.");
        if (ReadsFrontFacing(fragment))
            throw new RenderContractException("MATERIAL_FRONT_FACING_FORWARD_REQUIRED", "Use a Windows Forward plan for gl_FrontFacing.");
        if (ReadsForwardGeometry(fragment))
            throw new RenderContractException("MATERIAL_FORWARD_GEOMETRY_REQUIRED", "Use a Windows Forward plan for camera view and derivative material inputs.");
        if(IsStraightAlpha(fragment))throw new RenderContractException("GBUFFER_STRAIGHT_ALPHA_SURFACE_UNSUPPORTED");
        if(IsPremultiplied(fragment))throw new RenderContractException("GBUFFER_PREMULTIPLIED_SURFACE_UNSUPPORTED",MaterialSceneSampling.UsesScene(fragment)?MaterialSceneSampling.ForwardSupport:fragment.HasGlslTranslucentMaterial?GlslTranslucentSupport:null);
        if (fragment.SurfaceOutputs is null) throw new RenderContractException("GBUFFER_SURFACE_REQUIRED");
        if (fragment.SurfaceOutputs.LightingRadiance is {} radiance) throw ShaderErrors.Fail("GBUFFER_LIGHTING_RECIPE_UNSUPPORTED",
            "Move the authored lighting recipe to an explicit lighting pass; the Surface producer cannot discard LightingRadiance.",
            fragment.NodeData[radiance],"Surface attributes without LightingRadiance","LightingRadiance",
            "Keep BaseColor/Metallic/Roughness/Emission/Normal in the producer and evaluate lighting in its consumer.");
        if (fragment.Resources.FirstOrDefault(r => r.Kind is "sceneLights" or "textureCube") is {} resource)
            throw ShaderErrors.Fail("GBUFFER_RESOURCE_STAGE_UNSUPPORTED",
                "The Surface raster producer cannot read this lighting resource: "+resource.Name,
                fragment.NodeData.ToArray().FirstOrDefault(n=>n.Name==resource.Name),"Texture2D / numeric Uniform / explicit Shadow in Surface Fragment",resource.Name+" / "+resource.Kind,
                "Bind Scene lights and environment Cubes in an explicit later lighting pass; no implicit replacement is performed.");
        if (vertex.IrSha256 != Vertex().IrSha256)
            throw new RenderContractException("GBUFFER_VERTEX_UNSUPPORTED",vertex.HasGlslVertex ? ShaderGlslVaryings.ForwardSupport : null);
        Validate(fragment, vertex);
        if (fragment.EntryPoint == GBufferFragmentEntry || fragment.NativeFunctions.Any(f => f.Name == GBufferFragmentEntry)) throw new RenderContractException("GBUFFER_RESERVED_SYMBOL");
    }
    /// <summary>Uses the validated common vertex/Surface wrapper, then replaces the fragment lighting body with the declared outputs.</summary>
    public static string WrapGBuffer(ShaderProgram fragment, ShaderProgram vertex, string fixedForwardSource, RenderGBufferLayout layout)
    {
        ValidateGBuffer(fragment, vertex, layout);
        string source = Wrap(fragment, vertex, fixedForwardSource);
        if(layout.UsesDeformationMotion)source=WrapGBufferDeformationVertex(source);
        source=source.Replace("[[vk::location(5)]] nointerpolation uint objectId:TEXCOORD4;", "[[vk::location(5)]] nointerpolation uint objectId:TEXCOORD4; [[vk::location(8)]] nointerpolation float2 lodCoverage:TEXCOORD7;")
            .Replace("o.material=i.material;o.objectId=i.objectId;", "o.material=i.material;o.objectId=i.objectId;o.lodCoverage=float2(i.n0.w,i.n1.w);");
        source+="\nbool _engineLodKeep(float2 pixel,float2 mask){if(all(mask==0))return true;uint2 p=uint2(floor(pixel))&7u;uint rank=0;for(uint bit=0;bit<3;bit++){rank|=(((p.x>>bit)&1u)^((p.y>>bit)&1u))<<(5u-2u*bit);rank|=((p.y>>bit)&1u)<<(4u-2u*bit);}float value=(float(rank)+.5)/64.0;return value>=mask.x&&value<mask.y;}\n";
        const string signature = "FragmentOutput fragmentMain(";
        int at = source.IndexOf(signature, StringComparison.Ordinal), start = at < 0 ? -1 : source.IndexOf('{', at);
        if (start < 0) throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        int end = start, depth = 0;
        do { char c = source[end++]; if (c == '{') depth++; else if (c == '}') depth--; } while (depth > 0 && end < source.Length);
        if (depth != 0) throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        string oldBody = source[start..end];
        int evaluate = oldBody.IndexOf("_engineSurfaceInvalid=false;", StringComparison.Ordinal);
        int validate = oldBody.IndexOf("if(!_engineSurfaceValid(_engineAuthoredSurface))", StringComparison.Ordinal);
        if (evaluate < 0 || validate <= evaluate) throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        var declarations = new StringBuilder("struct _engineGBufferOutput {");
        var body = new StringBuilder("{\n").Append(oldBody[evaluate..validate]);
        body.AppendLine("_engineGBufferOutput o;o.objectId=i.objectId;");
        body.AppendLine("if(!_engineSurfaceValid(_engineAuthoredSurface)){");
        for (int a = 0; a < layout.ColorAttachmentCount; a++) body.AppendLine($"o.plane{a}=asfloat(uint4(0x7fc00000u));");
        body.AppendLine("return o;}\nfloat3 _engineGBufferNormal=_engineAuthoredSurface.normal*rsqrt(dot(_engineAuthoredSurface.normal,_engineAuthoredSurface.normal));");
        var attachments = layout.Attachments;
        for (int a = 0; a < attachments.Length; a++)
        {
            declarations.Append($"float4 plane{a}:SV_Target{a};");
            body.Append($"o.plane{a}=float4(").Append(string.Join(',', attachments[a].Channels.Select(GBufferExpression))).AppendLine(");");
        }
        var halfPlanes = Enumerable.Range(0, attachments.Length)
            .Where(a => attachments[a].StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float).ToArray();
        if (halfPlanes.Length > 0)
        {
            // Check before the attachment conversion: a device may saturate an out-of-range
            // finite float32 value to binary16 max instead of producing Inf. Neither is accepted.
            body.Append("if(").Append(string.Join("||", halfPlanes.Select(a => $"any(abs(o.plane{a})>65504.0)"))).AppendLine("){");
            for (int a = 0; a < attachments.Length; a++) body.AppendLine($"o.plane{a}=asfloat(uint4(0x7fc00000u));");
            body.AppendLine("return o;}");
        }
        // Keep Surface and attachment numeric rejection ahead of cutout so coverage cannot hide invalid values.
        body.AppendLine("if(!_engineLodKeep(i.position.xy,i.lodCoverage))discard;");
        if(IsMasked(fragment))body.AppendLine("if(_engineAuthoredSurface.baseColor.w<.5)discard;");
        declarations.Append($"uint objectId:SV_Target{layout.ObjectIdLocation};}};"); body.AppendLine("return o;\n}");
        source = source[..start] + body + source[end..];
        source = source.Replace(signature, "_engineGBufferOutput " + GBufferFragmentEntry + "(", StringComparison.Ordinal);
        const string oldDeclaration = "struct FragmentOutput {float4 color:SV_Target0;uint objectId:SV_Target1;};";
        if (source.Split(oldDeclaration, StringSplitOptions.None).Length != 2) throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        return source.Replace(oldDeclaration, declarations.ToString(), StringComparison.Ordinal);
    }
    // Opt-in only: the existing 32-byte vertex and descriptor ABI stay unchanged. The
    // owner supplies a separate float4 stream containing prior completed world position
    // and an exact correspondence flag. Current raster interpolation supplies the same
    // triangle weights for the previous surface; material UV is never used as identity.
    private static string WrapGBufferDeformationVertex(string source)
    {
        string Once(string original,string replacement)
        {
            if(source.Split(original,StringSplitOptions.None).Length!=2)throw new RenderContractException("GBUFFER_DEFORMATION_WRAPPER_SOURCE");
            return source.Replace(original,replacement,StringComparison.Ordinal);
        }
        const string input="[[vk::location(12)]] uint objectId:TEXCOORD9;";
        source=Once(input,input+" [[vk::location(13)]] float4 previousWorld:TEXCOORD10;");
        const string output="[[vk::location(5)]] nointerpolation uint objectId:TEXCOORD4;";
        source=Once(output,output+" [[vk::location(6)]] float3 previousWorld:TEXCOORD5; [[vk::location(7)]] nointerpolation float deformationValid:TEXCOORD6;");
        const string assignment="o.material=i.material;o.objectId=i.objectId;return o;";
        source=Once(assignment,"o.material=i.material;o.objectId=i.objectId;o.previousWorld=i.previousWorld.xyz;o.deformationValid=i.previousWorld.w;return o;");
        return source;
    }
    private static string GBufferExpression(RenderGBufferChannel field) => field switch
    {
        RenderGBufferChannel.Zero => "0.0",
        RenderGBufferChannel.BaseColorR => "_engineAuthoredSurface.baseColor.r",
        RenderGBufferChannel.BaseColorG => "_engineAuthoredSurface.baseColor.g",
        RenderGBufferChannel.BaseColorB => "_engineAuthoredSurface.baseColor.b",
        RenderGBufferChannel.Metallic => "_engineAuthoredSurface.metallic",
        RenderGBufferChannel.NormalX => "_engineGBufferNormal.x",
        RenderGBufferChannel.NormalY => "_engineGBufferNormal.y",
        RenderGBufferChannel.NormalZ => "_engineGBufferNormal.z",
        RenderGBufferChannel.Roughness => "_engineAuthoredSurface.roughness",
        RenderGBufferChannel.EmissionR => "_engineAuthoredSurface.emission.r",
        RenderGBufferChannel.EmissionG => "_engineAuthoredSurface.emission.g",
        RenderGBufferChannel.EmissionB => "_engineAuthoredSurface.emission.b",
        RenderGBufferChannel.Coverage => "1.0",
        RenderGBufferChannel.SurfaceUvX => "i.uv.x",
        RenderGBufferChannel.SurfaceUvY => "i.uv.y",
        RenderGBufferChannel.PreviousWorldX => "i.previousWorld.x",
        RenderGBufferChannel.PreviousWorldY => "i.previousWorld.y",
        RenderGBufferChannel.PreviousWorldZ => "i.previousWorld.z",
        RenderGBufferChannel.DeformationValid => "i.deformationValid",
        _ => throw new RenderContractException("GBUFFER_CHANNEL_TYPE")
    };
    /// <summary>Validates the existing descriptor ABI plus exact float4/uint MRT output locations for the new product.</summary>
    public static void ValidateGBufferReflection(string json, ShaderProgram fragment, RenderGBufferLayout layout, string stage)
    {
        ValidateReflection(json, fragment);
        try
        {
            using var doc = JsonDocument.Parse(json); var entries = doc.RootElement.GetProperty("entryPoints");
            if (entries.GetArrayLength() != 1 || entries[0].GetProperty("stage").GetString() != stage || entries[0].GetProperty("name").GetString() != (stage == "vertex" ? "vertexMain" : stage == "fragment" ? GBufferFragmentEntry : "")) throw new RenderContractException("GBUFFER_REFLECTION_ENTRY");
            if(layout.UsesDeformationMotion)ValidateGBufferDeformationReflection(entries[0],stage);
            if (stage == "vertex") return;
            var result = entries[0].GetProperty("result"); var fields = result.GetProperty("type").GetProperty("fields");
            var binding = result.GetProperty("binding");
            if (result.GetProperty("stage").GetString() != "fragment" || result.GetProperty("type").GetProperty("kind").GetString() != "struct" || binding.GetProperty("kind").GetString() != "varyingOutput" || binding.GetProperty("index").GetInt32() != 0 || binding.GetProperty("count").GetInt32() != layout.ColorAttachmentCount + 1 || fields.GetArrayLength() != layout.ColorAttachmentCount + 1) throw new RenderContractException("GBUFFER_REFLECTION_OUTPUT");
            for (int i = 0; i < fields.GetArrayLength(); i++)
            {
                var field = fields[i]; var b = field.GetProperty("binding"); var type = field.GetProperty("type");
                if (field.GetProperty("name").GetString() != (i == layout.ObjectIdLocation ? "objectId" : "plane" + i) || field.GetProperty("stage").GetString() != "fragment" || b.GetProperty("kind").GetString() != "varyingOutput" || b.GetProperty("index").GetInt32() != i || field.GetProperty("semanticName").GetString() != "SV_TARGET" || (field.TryGetProperty("semanticIndex", out var si) ? si.GetInt32() : 0) != i) throw new RenderContractException("GBUFFER_REFLECTION_OUTPUT");
                if (i == layout.ObjectIdLocation)
                { if (type.GetProperty("kind").GetString() != "scalar" || type.GetProperty("scalarType").GetString() != "uint32") throw new RenderContractException("GBUFFER_REFLECTION_TYPE"); }
                else
                { var scalar = type.GetProperty("elementType"); if (type.GetProperty("kind").GetString() != "vector" || type.GetProperty("elementCount").GetInt32() != 4 || scalar.GetProperty("kind").GetString() != "scalar" || scalar.GetProperty("scalarType").GetString() != "float32") throw new RenderContractException("GBUFFER_REFLECTION_TYPE"); }
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { throw new RenderContractException("GBUFFER_REFLECTION_SCHEMA"); }
    }
    private static void ValidateGBufferDeformationReflection(JsonElement entry,string stage)
    {
        void Field(JsonElement fields,string name,string kind,int location,int components,int semanticIndex)
        {
            var field=fields.EnumerateArray().Single(f=>f.GetProperty("name").GetString()==name);
            var binding=field.GetProperty("binding");var type=field.GetProperty("type");
            bool scalar=components==1;
            if(field.GetProperty("stage").GetString()!=stage||binding.GetProperty("kind").GetString()!=kind
                ||binding.GetProperty("index").GetInt32()!=location||field.GetProperty("semanticName").GetString()!="TEXCOORD"
                ||field.GetProperty("semanticIndex").GetInt32()!=semanticIndex
                ||type.GetProperty("kind").GetString()!=(scalar?"scalar":"vector")
                ||!scalar&&type.GetProperty("elementCount").GetInt32()!=components)
                throw new RenderContractException("GBUFFER_DEFORMATION_REFLECTION");
            var element=scalar?type:type.GetProperty("elementType");
            if(element.GetProperty("kind").GetString()!="scalar"||element.GetProperty("scalarType").GetString()!="float32")
                throw new RenderContractException("GBUFFER_DEFORMATION_REFLECTION");
        }
        var parameters=entry.GetProperty("parameters");
        if(parameters.GetArrayLength()!=1)throw new RenderContractException("GBUFFER_DEFORMATION_REFLECTION");
        var input=parameters[0];
        if(stage=="vertex")
        {
            var binding=input.GetProperty("binding");
            if(binding.GetProperty("kind").GetString()!="varyingInput"||binding.GetProperty("index").GetInt32()!=0
                ||binding.GetProperty("count").GetInt32()!=14)throw new RenderContractException("GBUFFER_DEFORMATION_REFLECTION");
            Field(input.GetProperty("type").GetProperty("fields"),"previousWorld","varyingInput",13,4,10);
        }
        var varying=stage=="vertex"?entry.GetProperty("result"):input;
        var fields=varying.GetProperty("type").GetProperty("fields");string kind=stage=="vertex"?"varyingOutput":"varyingInput";
        Field(fields,"previousWorld",kind,6,3,5);Field(fields,"deformationValid",kind,7,1,6);
    }
}
