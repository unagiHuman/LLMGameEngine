using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>WebGPU adaptation of the shared lighting-free raster and same-view G-buffer reader.</summary>
public static class WebGpuGBufferShader
{
    public const string CubeArrayAbi = WebGpuCubeShader.GBufferArrayAbi;
    public const string LightingKernelAbi = GBufferLightingShaderAuthoring.BindingAbi;
    public const string VertexAbi = "engine-webgpu-gbuffer-vertex-v1";
    public const string RasterAbi = "engine-webgpu-gbuffer-raster-v1";
    public const string LightingAbi = "engine-webgpu-gbuffer-lighting-v1";
    public const string GuidesAbi = "engine-webgpu-gbuffer-guides-v1";
    public const string SplitRasterAbi = "engine-webgpu-gbuffer-split-raster-v1";
    public const string AuxiliaryRasterAbi = "engine-webgpu-gbuffer-auxiliary-raster-v1";
    public const string AuxiliaryLayoutAbi = "engine-webgpu-gbuffer-auxiliary-layout-v1";
    public const string AuxiliaryFragmentEntry = "fragmentGBufferAuxiliaryMain";
    public const string FullRasterAbi = "engine-webgpu-gbuffer-full-raster-v1";
    public const string SurfaceUvRasterAbi = "engine-webgpu-gbuffer-uv-raster-v1";
    public const string DeformationRasterAbi = "engine-webgpu-gbuffer-deformation-raster-v1";
    public const string DeformationAbi = "engine-webgpu-gbuffer-deformation-v1";
    public const string DeformationFragmentEntry = "fragmentGBufferDeformationMain";
    public const string SurfaceUvAbi = "engine-webgpu-gbuffer-surface-uv-v1";
    public const string BaseFragmentEntry = "fragmentGBufferBaseMain";
    public const string SurfaceUvFragmentEntry = "fragmentGBufferUvMain";

    public static string RasterSource(ShaderProgram fragment, ShaderProgram vertex, WebGpuMaterialShaderSources sources, RenderGBufferLayout layout)
    {
        string source = WebGpuShadowShader.LowerMaterial(MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, sources.ForwardSource, layout), fragment);
        source = source.Replace("baseMap.Load(", "commonLoadBase(", StringComparison.Ordinal)
            + "\nfloat4 commonLoadBase(int3 p) { float4 t=baseMap.Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
        var textures = MaterialShaderAuthoring.TextureResources(fragment);
        for (int i = 0; i < textures.Length; i++)
            if (textures[i].Semantic == ShaderSemantic.LinearColor)
            {
                string resource = "_engineMaterialTexture" + i, helper = "commonLoadMaterial" + i;
                source = source.Replace(resource + ".Load(", helper + "(", StringComparison.Ordinal)
                    + "\nfloat4 " + helper + "(int3 p) { float4 t=" + resource + ".Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
            }
        return source;
    }

    public static string MaskedShadowSource(ShaderProgram fragment,ShaderProgram vertex,WebGpuMaterialShaderSources sources,RenderGBufferLayout layout)
    {
        string source=RasterSource(fragment,vertex,sources,layout);
        string fields=string.Concat(Enumerable.Range(0,layout.ColorAttachmentCount).Select(i=>$"float4 plane{i}:SV_Target{i};"));
        string declaration="struct _engineGBufferOutput {"+fields+$"uint objectId:SV_Target{layout.ObjectIdLocation};}};";
        string values="struct _engineGBufferOutput {"+string.Concat(Enumerable.Range(0,layout.ColorAttachmentCount).Select(i=>$"float4 plane{i};"))+"uint objectId;};";
        if(source.Split(declaration,StringSplitOptions.None).Length!=2)throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        source=source.Replace(declaration,values,StringComparison.Ordinal);
        const string attribute="[shader(\"fragment\")]";
        int at=source.IndexOf("_engineGBufferOutput fragmentGBufferMain(",StringComparison.Ordinal),marker=source.LastIndexOf(attribute,at,StringComparison.Ordinal);
        if(marker<0)throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        return source.Remove(marker,attribute.Length)+"\n[shader(\"fragment\")] float maskedShadowDepthMain(VertexOutput i):SV_Target0{fragmentGBufferMain(i);return i.position.z;}\n";
    }

    /// <summary>Project the complete shared Surface evaluation into core MRT and a second full-precision UV raster.</summary>
    public static string SplitRasterSource(ShaderProgram fragment, ShaderProgram vertex, WebGpuMaterialShaderSources sources, RenderGBufferLayout layout)
    {
        if (layout.ContentSha256 != RenderGBufferLayout.StandardHalfWithSurfaceUv.ContentSha256
            && layout.ContentSha256 != RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation.ContentSha256)
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_SPLIT_LAYOUT", "The split projection requires the exact shared StandardHalfWithSurfaceUv layout.");
        if (fragment.EntryPoint is BaseFragmentEntry or SurfaceUvFragmentEntry or DeformationFragmentEntry or AuxiliaryFragmentEntry || fragment.NativeFunctions.Any(f => f.Name is BaseFragmentEntry or SurfaceUvFragmentEntry or DeformationFragmentEntry or AuxiliaryFragmentEntry))
            throw new RenderContractException("GBUFFER_RESERVED_SYMBOL");
        string source = RasterSource(fragment, vertex, sources, layout);
        string fields = string.Concat(Enumerable.Range(0, layout.ColorAttachmentCount).Select(i => $"float4 plane{i}:SV_Target{i};"));
        string declaration = "struct _engineGBufferOutput {" + fields + $"uint objectId:SV_Target{layout.ObjectIdLocation};}};";
        string values = "struct _engineGBufferOutput {" + string.Concat(Enumerable.Range(0, layout.ColorAttachmentCount).Select(i => $"float4 plane{i};")) + "uint objectId;};";
        if (source.Split(declaration, StringSplitOptions.None).Length != 2) throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        // The complete Surface result is an internal value. Slang maps its SV_Target
        // semantics to duplicate WGSL locations when a different entry projects it.
        // Only the actual projected entry below owns output semantics.
        source = source.Replace(declaration, values, StringComparison.Ordinal);
        const string attribute = "[shader(\"fragment\")]";
        int function = source.IndexOf("_engineGBufferOutput " + MaterialShaderAuthoring.GBufferFragmentEntry + "(", StringComparison.Ordinal);
        int marker = function < 0 ? -1 : source.LastIndexOf(attribute, function, StringComparison.Ordinal);
        if (marker < 0 || source[(marker + attribute.Length)..function].Trim().Length != 0) throw new RenderContractException("GBUFFER_WRAPPER_SOURCE");
        source = source.Remove(marker, attribute.Length);
        return source + "\n" + """
struct _engineWebGpuGBufferBaseOutput {
    float4 plane0:SV_Target0;
    float4 plane1:SV_Target1;
    float4 plane2:SV_Target2;
    uint objectId:SV_Target3;
};
[shader("fragment")]
_engineWebGpuGBufferBaseOutput fragmentGBufferBaseMain(VertexOutput i) {
    _engineGBufferOutput full=fragmentGBufferMain(i);
    _engineWebGpuGBufferBaseOutput output;
    output.plane0=full.plane0;output.plane1=full.plane1;output.plane2=full.plane2;output.objectId=full.objectId;
    return output;
}
[[vk::binding(0,3)]] Texture2D<uint> _engineWebGpuGBufferCurrentIdentity;
[shader("fragment")]
float2 fragmentGBufferUvMain(VertexOutput i):SV_Target0 {
    // Evaluate Surface and all derivatives before the lane-varying identity discard.
    _engineGBufferOutput full=fragmentGBufferMain(i);
    uint identity=_engineWebGpuGBufferCurrentIdentity.Load(int3(uint2(i.position.xy),0));
    if(identity!=i.objectId)discard;
    return full.plane3.xy;
}
""" + "\n" + (layout.UsesDeformationMotion ? """
[shader("fragment")]
float4 fragmentGBufferDeformationMain(VertexOutput i):SV_Target0 {
    _engineGBufferOutput full=fragmentGBufferMain(i);
    uint identity=_engineWebGpuGBufferCurrentIdentity.Load(int3(uint2(i.position.xy),0));
    if(identity!=i.objectId)discard;
    return full.plane4;
}
struct _engineWebGpuGBufferAuxiliaryOutput {
    float2 surfaceUv:SV_Target0;
    float4 deformation:SV_Target1;
};
[shader("fragment")]
_engineWebGpuGBufferAuxiliaryOutput fragmentGBufferAuxiliaryMain(VertexOutput i) {
    // Preserve the complete shared Surface guard and derivative evaluation once,
    // before the lane-varying identity discard, for both full-precision outputs.
    _engineGBufferOutput full=fragmentGBufferMain(i);
    uint identity=_engineWebGpuGBufferCurrentIdentity.Load(int3(uint2(i.position.xy),0));
    if(identity!=i.objectId)discard;
    _engineWebGpuGBufferAuxiliaryOutput output;
    output.surfaceUv=full.plane3.xy;output.deformation=full.plane4;
    return output;
}
""" : "");
    }

    public static Task<WebGpuShaderResult> CookDeformationAsync(WebGpuShaderCooker cooker, RenderGBufferLayout layout, CancellationToken token)
    {
        if (!layout.UsesDeformationMotion) throw new RenderContractException("GBUFFER_DEFORMATION_LAYOUT_REQUIRED");
        var program = GuidesProgram(); var generated = GBufferLightingShaderAuthoring.Generate(program);
        string source = LightingSource(program, layout, generated);
        string original = "float4 result=" + program.EntryPoint + "(";
        int start = source.IndexOf(original, StringComparison.Ordinal), end = start < 0 ? -1 : source.IndexOf(';', start);
        if (end < 0) throw new RenderContractException("GBUFFER_DEFORMATION_READER_SOURCE");
        int attachment = layout.Find(RenderGBufferChannel.PreviousWorldX).Attachment;
        string value = "plane" + attachment;
        source = source[..start] + "float4 result=" + value + ";if(result.w!=0&&result.w!=1&&result.w!=-1)result=invalid" + source[end..];
        return cooker.CookGeneratedAsync(new(source, GBufferLightingShaderAuthoring.EntryPoint, ShaderStage.Compute)
        { SourceName = "common-gbuffer-deformation.slang", BindingAbi = DeformationAbi + ":" + layout.ContentSha256 + ":" + GBufferLightingShaderAuthoring.BindingAbi }, generated.SourceMap, token);
    }

    public static ShaderProgram GuidesProgram()
    {
        var graph = new ShaderGraphBuilder(); var pixel = graph.CurrentPixel(graph.GBufferSurface());
        graph.RegisterNative(new ShaderNativeFunction("commonGBufferGuide", ShaderValueType.Float4, ShaderSemantic.None,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("roughness", ShaderValueType.Float, ShaderSemantic.None)],
            "float4(normal, roughness)", [ShaderStage.Compute], []));
        return graph.Build("commonGBufferGuides", graph.Call<ShaderFloat4>("commonGBufferGuide", null,
            ShaderValue.From(pixel.Surface.Normal), ShaderValue.From(pixel.Surface.Roughness)));
    }

    public static ShaderProgram SurfaceUvProgram()
    {
        var graph = new ShaderGraphBuilder(); var surface = graph.GBufferSurface(); graph.CurrentPixel(surface);
        graph.RegisterNative(new ShaderNativeFunction("commonGBufferSurfaceUv", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float2, ShaderSemantic.None)], "float4(value,0,0)", [ShaderStage.Compute], []));
        return graph.Build("commonSurfaceUv", graph.Call<ShaderFloat4>("commonGBufferSurfaceUv", null, ShaderValue.From(graph.SurfaceUv(surface))));
    }

    public static string LightingSource(ShaderProgram program, RenderGBufferLayout layout, ShaderBuildResult generated)
    {
        string source = WebGpuShadowShader.LowerGBuffer(GBufferLightingShaderAuthoring.Wrap(program, layout, generated), generated, program);
        return WebGpuCubeShader.LowerGBuffer(source, generated, program);
    }

    public static Task<WebGpuShaderResult> CookLightingAsync(WebGpuShaderCooker cooker, ShaderProgram program,
        RenderGBufferLayout layout, bool guides = false, CancellationToken token = default, bool surfaceUv = false)
    {
        var generated = GBufferLightingShaderAuthoring.Generate(program);
        if (!generated.Success) throw new WebGpuShaderCookException("WEBGPU_GBUFFER_IR_GENERATION", string.Join("; ", generated.Diagnostics.Select(d => d.Code)));
        string source = LightingSource(program, layout, generated);
        // currentViewUniforms owns the existing WebGPU coordinate mapping; retain the shared reader's clip reconstruction.
        return cooker.CookGeneratedAsync(new(source, GBufferLightingShaderAuthoring.EntryPoint, ShaderStage.Compute)
        {
            SourceName = "common-gbuffer-lighting.slang",
            BindingAbi = (surfaceUv ? SurfaceUvAbi : guides ? GuidesAbi : LightingAbi) + ":" + layout.ContentSha256 + ":" + GBufferLightingShaderAuthoring.AbiFor(program) + (RenderShadowSampling.RequiresShadow(program) ? ":" + WebGpuShadowShader.ArrayAbi : "") + (RenderCubeSampling.RequiresCube(program) ? ":" + CubeArrayAbi : "")
        }, generated.SourceMap, token);
    }

    internal static void ValidateLighting(WebGpuShaderResult result, ShaderProgram program, RenderGBufferLayout layout)
    {
        if (result.Manifest.Stage != "compute" || result.Manifest.EntryPoint != GBufferLightingShaderAuthoring.EntryPoint
            || result.Manifest.RequiredLimits.WorkgroupX != 8 || result.Manifest.RequiredLimits.WorkgroupY != 8 || result.Manifest.RequiredLimits.WorkgroupZ != 1)
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_LIGHTING_ABI", "The shared reader must retain its 8x8x1 compute entry.");
        var expected = new Dictionary<(int, int), (string Kind, int Size)>
        {
            [(0, 0)] = ("storage-buffer", 0), [(0, 1)] = ("uniform-buffer", 176), [(0, 2)] = ("sampled-texture", 0),
            [(0, 3)] = ("sampled-texture", 0), [(0, 31)] = ("uniform-buffer", 16), [(2, 0)] = ("uniform-buffer", 320)
        };
        for (int i = 0; i < layout.ColorAttachmentCount; i++) expected.Add((0, 4 + i), ("sampled-texture", 0));
        for (int i = 0; i < MaterialShaderAuthoring.TextureResources(program).Length; i++) expected.Add((2, i + 1), ("sampled-texture", 0));
        if (MaterialLighting.RequiresLights(program)) expected.Add((2, 6), ("uniform-buffer", RenderLighting.LightBufferBytes));
        if (RenderShadowSampling.RequiresShadow(program))
        { expected.Add((2, 7), ("uniform-buffer", RenderShadowSampling.ParameterBytes(program))); expected.Add((2, 8), ("sampled-texture", 0)); }
        foreach (var b in result.Manifest.Bindings)
            if (!expected.TryGetValue((b.Group, b.Binding), out var e) || b.Kind != e.Kind || b.MinBindingSize != e.Size
                || b.Group == 0 && b.Binding == 3 && !b.WgslType.Contains("u32", StringComparison.Ordinal)
                || b.Group == 2 && (b.Binding == 8 || b.Binding is >= 1 and <= 4) && b.WgslType != "texture_2d_array<f32>")
                throw new WebGpuShaderCookException("WEBGPU_GBUFFER_LIGHTING_ABI", "Unexpected G-buffer reader binding " + b.Group + "/" + b.Binding + ".");
        var bindings = result.Manifest.Bindings.Select(b => (b.Group, b.Binding)).ToHashSet();
        if (!Enumerable.Range(0, 4 + layout.ColorAttachmentCount).All(i => bindings.Contains((0, i))))
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_LIGHTING_ABI", "The shared guards require output, View, Depth, Identity and every Surface plane.");
        if (!bindings.Contains((0, 31)) || (GBufferLightingShaderAuthoring.UserUniforms(program).Length > 0 || result.Manifest.Bindings.Any(b => b.Group == 2 && b.Binding is >= 1 and <= 4)) && !bindings.Contains((2, 0)))
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_LIGHTING_ABI", "Required extent or author Uniform binding is missing.");
        if (RenderShadowSampling.RequiresShadow(program) && (!bindings.Contains((2, 7)) || !bindings.Contains((2, 8))))
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_LIGHTING_ABI", "The shared Shadow reader requires its exact metadata Uniform and float array texture.");
        if (MaterialLighting.RequiresLights(program) && !bindings.Contains((2, 6)))
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_LIGHTING_ABI", "The authored sceneLights operation requires its exact owned 1040-byte Uniform at group2/binding6.");
    }

    internal static void WriteArtifact(Utf8JsonWriter writer, WebGpuShaderResult result, WebGpuShaderCliReceipt receipt,
        WebGpuShaderResult? vertex = null, WebGpuShaderCliReceipt? vertexReceipt = null, int? outputChannels = null, bool includeVertexAttributes = false)
    {
        var m = result.Manifest;
        writer.WriteStartObject(); writer.WriteString("wgsl", Path.GetFileName(receipt.WgslPath)); writer.WriteString("wgslSha256", m.WgslSha256);
        writer.WriteString("entryPoint", m.EntryPoint); writer.WriteString("stage", m.Stage); writer.WriteString("sourceBindingAbi", m.BindingAbi);
        if (includeVertexAttributes)
        {
            writer.WriteStartArray("vertexAttributes");
            foreach (var attribute in m.VertexAttributes)
            { writer.WriteStartObject(); writer.WriteString("name", attribute.Name); writer.WriteNumber("location", attribute.Location); writer.WriteString("format", attribute.Format); writer.WriteEndObject(); }
            writer.WriteEndArray();
        }
        if (outputChannels is { } channels) writer.WriteNumber("outputChannels", channels);
        if (vertex is not null && vertexReceipt is not null)
        {
            writer.WriteString("vertexWgsl", Path.GetFileName(vertexReceipt.WgslPath)); writer.WriteString("vertexWgslSha256", vertex.Manifest.WgslSha256);
            writer.WriteString("vertexEntryPoint", vertex.Manifest.EntryPoint);
        }
        writer.WriteStartArray("bindings");
        foreach (var b in m.Bindings)
        { writer.WriteStartObject(); writer.WriteString("name", b.Name); writer.WriteNumber("group", b.Group); writer.WriteNumber("binding", b.Binding); writer.WriteString("kind", b.Kind); writer.WriteString("wgslType", b.WgslType); writer.WriteNumber("minBindingSize", b.MinBindingSize); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteStartArray("fragmentOutputs");
        foreach (var o in m.FragmentOutputs)
        { writer.WriteStartObject(); writer.WriteString("name", o.Name); writer.WriteNumber("location", o.Location); writer.WriteString("format", o.Format); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteStartObject("requiredLimits"); var l = m.RequiredLimits;
        writer.WriteNumber("bindGroups", l.BindGroups); writer.WriteNumber("storageBuffersPerStage", l.StorageBuffersPerStage); writer.WriteNumber("uniformBuffersPerStage", l.UniformBuffersPerStage);
        writer.WriteNumber("sampledTexturesPerStage", l.SampledTexturesPerStage); writer.WriteNumber("samplersPerStage", l.SamplersPerStage); writer.WriteNumber("vertexAttributes", l.VertexAttributes);
        writer.WriteNumber("workgroupX", l.WorkgroupX); writer.WriteNumber("workgroupY", l.WorkgroupY); writer.WriteNumber("workgroupZ", l.WorkgroupZ); writer.WriteEndObject(); writer.WriteEndObject();
    }
}
