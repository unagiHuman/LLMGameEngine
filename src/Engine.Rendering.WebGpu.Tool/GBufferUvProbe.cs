using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Full-precision Surface UV with shared Surface Material, guide consumer, History and Post.</summary>
public static class WebGpuGBufferUvRecipe
{
    public static RenderAuthoringPlan Build() => WebGpuGBufferRecipe.Build(RenderGBufferLayout.StandardHalfWithSurfaceUv, surfaceUvConsumer: true);

    public static RenderSceneDocument BuildScene()
    {
        var scene = WebGpuGBufferRecipe.BuildScene().ToForwardScene();
        // Deliberately outside binary16's finite range: UV stays float32, without clamping or quantization.
        var meshes = scene.Meshes.Select(mesh => mesh with
        {
            Vertices = mesh.Vertices.Select(vertex => new ForwardVertex(vertex.Position, vertex.Normal,
                new Vector2(70000.125f + vertex.Uv.X * 1.125f, -70000.375f + vertex.Uv.Y * 1.375f))).ToArray()
        }).ToArray();
        return RenderSceneDocument.FromScene(scene with { Meshes = meshes });
    }
}

internal static class GBufferUvProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory,
        WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuGBufferUvRecipe.Build(); var surface = plan.InspectGBuffer()!;
        var scene = WebGpuGBufferUvRecipe.BuildScene();
        checks.Add(("gbuffer-uv-keeps-schema4-logical-layout3-and-exact-roundtrip", plan.JsonSchemaVersion == 4 && surface.Layout.Version == 3
            && surface.Layout.ContentSha256 == RenderGBufferLayout.StandardHalfWithSurfaceUv.ContentSha256
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson));
        var check = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("gbuffer-uv-target-accepts-owned-split-and-one-storage-lighting", check.CanExecute && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute
            && check.StorageBufferBudgets.Single(p => p.PassId == "lighting").DeclaredBindings == 1
            && check.StorageBufferBudgets.Single(p => p.PassId == "surface-consumer").DeclaredBindings == 6));
        checks.Add(("gbuffer-uv-preserves-windows-adapter-and-full-float-rejections", RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED")
            && WebGpuRenderAuthoring.Check(WebGpuGBufferRecipe.Build(RenderGBufferLayout.Standard)).Diagnostics.Any(d => d.Code == "TARGET_WEBGPU_GBUFFER_LAYOUT_UNSUPPORTED")));
        var altered = JsonNode.Parse(plan.CanonicalJson)!; altered["gbuffer"]!["surfaceUvResource"] = "foreign-uv";
        checks.Add(("gbuffer-uv-json-rejects-forged-producer", Rejected(() => RenderAuthoringPlanJson.Parse(altered.ToJsonString()), "AUTHORING_PLAN_RESOURCE_MISMATCH")));
        checks.Add(("gbuffer-uv-requires-explicit-layout-and-same-owner", Rejected(() => RenderAuthoringSample.SurfaceUv(new RenderAuthoringBuilder().GBuffer("plain", RenderGBufferLayout.StandardHalf)), "AUTHORING_GBUFFER_SURFACE_UV_LAYOUT_REQUIRED")
            && Rejected(() => ForeignSample(), "AUTHORING_COLOR_OWNER") && Rejected(() => ForeignGraph(), "SHADER_RESOURCE_OWNER")
            && Rejected(() => GBufferLightingShaderAuthoring.Validate(WebGpuGBufferShader.SurfaceUvProgram(), RenderGBufferLayout.StandardHalf), "GBUFFER_LIGHTING_SURFACE_UV_LAYOUT_REQUIRED")));
        checks.Add(("gbuffer-uv-rejects-wrong-resource-type-parameters-and-reuse", Rejected(() => WrongSample(), "SHADER_RESOURCE_TYPE")
            && Rejected(() => WrongParameter(), "GBUFFER_LIGHTING_PARAMETER") && Rejected(() => ReusedSurface(), "AUTHORING_COMPUTE_REUSE_FRAME_RESOURCE")));
        var uvProgram = WebGpuGBufferShader.SurfaceUvProgram(); var generated = GBufferLightingShaderAuthoring.Generate(uvProgram);
        string reader = GBufferLightingShaderAuthoring.Wrap(uvProgram, surface.Layout, generated);
        checks.Add(("gbuffer-uv-shared-reader-keeps-full-precision-padding-and-half-guards", reader.StartsWith(generated.GeneratedSource + "\n", StringComparison.Ordinal)
            && reader.Contains("float4 plane3=float4(_engineGBufferPlane3.Load(int3(tid.xy,0)).xy,0,0)", StringComparison.Ordinal)
            && reader.Contains("float2 gbufferSurfaceUv=float2(plane3.x,plane3.y)", StringComparison.Ordinal)
            && reader.Contains("abs(normSquared-1)>.002", StringComparison.Ordinal) && reader.Contains("gbufferNormal/=sqrt(normSquared)", StringComparison.Ordinal)));
        var material = plan.InspectMaterialPrograms().Single();
        string projection = WebGpuGBufferShader.SplitRasterSource(material.Fragment, material.Vertex, sources, surface.Layout);
        int uvAt = projection.IndexOf("float2 fragmentGBufferUvMain", StringComparison.Ordinal);
        checks.Add(("gbuffer-uv-projects-shared-evaluation-before-identity-discard", uvAt > 0 && projection[uvAt..].IndexOf("fragmentGBufferMain(i)", StringComparison.Ordinal)
            < projection[uvAt..].IndexOf("if(identity!=i.objectId)discard", StringComparison.Ordinal)
            && projection.Contains("[[vk::binding(0,3)]] Texture2D<uint>", StringComparison.Ordinal)
            && projection.Contains("any(abs(o.plane0)>65504.0)", StringComparison.Ordinal) && projection.Contains("return full.plane3.xy", StringComparison.Ordinal)));
        checks.Add(("gbuffer-uv-scene-preserves-full-float-authored-coordinates", scene.ToForwardScene().Meshes.SelectMany(mesh => mesh.Vertices).All(v => v.Uv.X > 65504 && v.Uv.Y < -65504)
            && RenderSceneDocumentJson.Parse(scene.CanonicalJson).CanonicalJson == scene.CanonicalJson));

        string output = Path.Combine(directory, "gbuffer-uv"); Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.packet.json"), scene.ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement; var gbuffer = root.GetProperty("gbuffer");
        checks.Add(("gbuffer-uv-manifest-retains-logical-layout-and-owned-split-artifacts", gbuffer.GetProperty("rasterAbi").GetString() == WebGpuGBufferShader.SplitRasterAbi
            && gbuffer.GetProperty("surfaceUvResourceId").GetString() == surface.SurfaceUvResourceId
            && gbuffer.GetProperty("layoutSha256").GetString() == surface.Layout.ContentSha256
            && gbuffer.GetProperty("layoutCanonicalJson").GetString() == surface.Layout.CanonicalJson));
        var raster = gbuffer.GetProperty("defaultArtifact"); var uvRaster = gbuffer.GetProperty("defaultSurfaceUvArtifact");
        checks.Add(("gbuffer-uv-cook-validates-base-four-mrt-and-uv-rg32-with-integer-tie-guard", raster.GetProperty("entryPoint").GetString() == WebGpuGBufferShader.BaseFragmentEntry
            && raster.GetProperty("fragmentOutputs").EnumerateArray().Select(o => o.GetProperty("format").GetString()).SequenceEqual(new[] { "float32x4", "float32x4", "float32x4", "uint32" })
            && ExactUvRaster(uvRaster) && root.GetProperty("materialPrograms").EnumerateArray().All(m => ExactUvRaster(m.GetProperty("surfaceUvArtifact")))));
        var extracted = gbuffer.GetProperty("surfaceUvArtifact");
        checks.Add(("gbuffer-uv-cook-validates-four-plane-readers-and-typed-buffer-sample", new[] { extracted, gbuffer.GetProperty("guidesArtifact"), root.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "lighting").GetProperty("artifact") }
            .All(a => a.GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("group").GetInt32() == 0 && b.GetProperty("binding").GetInt32() == 7 && b.GetProperty("wgslType").GetString() == "texture_2d<f32>"))
            && extracted.GetProperty("sourceBindingAbi").GetString() == WebGpuGBufferShader.SurfaceUvAbi + ":" + surface.Layout.ContentSha256 + ":" + WebGpuGBufferShader.LightingKernelAbi
            && root.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "surface-consumer").GetProperty("samples").EnumerateArray().Any(s => s.GetProperty("name").GetString() == "surfaceUv" && s.GetProperty("kind").GetString() == RenderSurfaceSampling.SurfaceUvBufferKind)));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool missing = false, invalid = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_MATERIAL_HOST_SOURCES") { missing = true; }
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources with { ForwardSource = sources.ForwardSource + "\nfloat invalidSurfaceUvSource=unknownSurfaceUvCompilerFunction(1);\n" }, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER")
        { invalid = true; File.WriteAllText(Path.Combine(output, "invalid-source-compiler.txt"), error.ToString()); }
        checks.Add(("gbuffer-uv-host-and-actual-compiler-failure-preserve-accepted-manifest", missing && invalid && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "gbuffer-uv-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("gbuffer-uv-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256
            && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }

    private static bool ExactUvRaster(JsonElement a) => a.GetProperty("entryPoint").GetString() == WebGpuGBufferShader.SurfaceUvFragmentEntry
        && a.GetProperty("fragmentOutputs").GetArrayLength() == 1 && a.GetProperty("fragmentOutputs")[0].GetProperty("location").GetInt32() == 0
        && a.GetProperty("fragmentOutputs")[0].GetProperty("format").GetString() == "float32x2"
        && a.GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("group").GetInt32() == 3 && b.GetProperty("binding").GetInt32() == 0 && b.GetProperty("wgslType").GetString() == "texture_2d<u32>");
    private static void ForeignSample()
    {
        var b = new RenderAuthoringBuilder(); var surface = new RenderAuthoringBuilder().GBuffer("foreign", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var g = new ShaderGraphBuilder(); var value = g.SampleSurfaceUv(g.SurfaceUvBuffer("surfaceUv"), g.Input<ShaderFloat2>("uv"));
        b.Shader("wrong-owner", b.SceneColor, NumericColor(g, value), samples: new Dictionary<string, RenderAuthoringSample> { ["surfaceUv"] = RenderAuthoringSample.SurfaceUv(surface) });
    }
    private static void ForeignGraph() { var owner = new ShaderGraphBuilder(); new ShaderGraphBuilder().SurfaceUv(owner.GBufferSurface()); }
    private static void WrongSample() { var g = new ShaderGraphBuilder(); g.SampleSurfaceUv(g.RoughnessBuffer("roughness"), g.Input<ShaderFloat2>("uv")); }
    private static void WrongParameter()
    {
        var g = new ShaderGraphBuilder(); g.GBufferSurface(); g.Input<ShaderFloat>("gbufferSurfaceUv");
        GBufferLightingShaderAuthoring.Validate(g.Build("wrongParameter", g.Constant(Vector4.One, ShaderSemantic.LinearColor)), RenderGBufferLayout.StandardHalfWithSurfaceUv);
    }
    private static void ReusedSurface()
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var output = b.StorageBuffer("output", new(2, 2), RenderAuthoringBufferUsage.StorageWrite | RenderAuthoringBufferUsage.StorageRead);
        var g = new ShaderGraphBuilder(); var value = g.SampleSurfaceUv(g.SurfaceUvBuffer("surfaceUv"), g.Input<ShaderFloat2>("uv"));
        g.RegisterNative(new ShaderNativeFunction("numericUv", ShaderValueType.Float4, ShaderSemantic.None, [new("value", ShaderValueType.Float2, ShaderSemantic.None)], "float4(value,0,0)", [ShaderStage.Compute], []));
        b.Compute("reuse", g.Build("reuseUv", g.Call<ShaderFloat4>("numericUv", null, ShaderValue.From(value))), output,
            samples: new Dictionary<string, RenderAuthoringSample> { ["surfaceUv"] = RenderAuthoringSample.SurfaceUv(surface) }, updateMode: RenderAuthoringComputeUpdateMode.WhenInputsChange);
    }
    private static ShaderProgram NumericColor(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> value)
    {
        g.RegisterNative(new ShaderNativeFunction("uvColor", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float2, ShaderSemantic.None)], "float4(abs(value),0,1)", [ShaderStage.Compute], []));
        return g.Build("sampleUv", g.Call<ShaderFloat4>("uvColor", null, ShaderValue.From(value)));
    }
    private static bool Rejected(Action action, string code)
    {
        try { action(); return false; }
        catch (RenderContractException error) when (error.Code == code) { return true; }
        catch (ShaderBuildException error) when (error.Diagnostic.Code == code) { return true; }
    }
}
