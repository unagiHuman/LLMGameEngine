using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;
using Showcase.CommonRendering;

/// <summary>Public common C# Surface raster, authored lighting and guide sampling; no backend package is authored.</summary>
public static class WebGpuGBufferRecipe
{
    public static RenderAuthoringPlan Build(RenderGBufferLayout? layout = null, bool surfaceUvConsumer = false)
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", layout ?? RenderGBufferLayout.StandardHalf);
        b.MaterialProgram("gbufferSurface", Material());
        var graph = new ShaderGraphBuilder(); var pixel = graph.CurrentPixel(graph.GBufferSurface());
        var radiance = graph.Scale(graph.Multiply(graph.Add(graph.Rgb(pixel.Surface.BaseColor), pixel.Surface.Emission), graph.Uniform<ShaderFloat3>("tint")), graph.Uniform<ShaderFloat>("gain"));
        var light = b.GBufferLighting("lighting", surface, graph.Build("commonSurfaceLighting", graph.Compose(radiance, graph.Constant(1f))),
            new Dictionary<string, float[]> { ["gain"] = [1], ["tint"] = [1, .8f, .6f] });
        var history = b.History("surface-history");
        b.StoreHistory(history, light);
        var guides = new ShaderGraphBuilder(); var uv = guides.Input<ShaderFloat2>("uv");
        var normal = guides.SampleNormal(guides.NormalBuffer("normal"), uv); var roughness = guides.SampleRoughness(guides.RoughnessBuffer("roughness"), uv);
        var color = guides.Scale(guides.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), guides.Add(guides.Dot(normal, normal), roughness));
        var samples = new Dictionary<string, RenderAuthoringSample>
        { ["normal"] = RenderAuthoringSample.Normal(surface), ["roughness"] = RenderAuthoringSample.Roughness(surface) };
        if (surfaceUvConsumer)
        {
            var value = guides.SampleSurfaceUv(guides.SurfaceUvBuffer("surfaceUv"), uv);
            guides.RegisterNative(new ShaderNativeFunction("commonSurfaceUvColor", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("surfaceUv", ShaderValueType.Float2, ShaderSemantic.None)],
                "float4(color.rgb*(1+.1*(frac(abs(surfaceUv.x))+frac(abs(surfaceUv.y)))),color.a)", [ShaderStage.Compute], []));
            color = guides.Call<ShaderFloat4>("commonSurfaceUvColor", null, ShaderValue.From(color), ShaderValue.From(value));
            samples.Add("surfaceUv", RenderAuthoringSample.SurfaceUv(surface));
        }
        var result = b.Shader("surface-consumer", light, guides.Build("commonGuideConsumer", color), samples: samples);
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", result)));
    }

    public static RenderSceneDocument BuildScene()
    {
        var scene = SceneRecipe.Build().ToForwardScene(); var materials = scene.Materials.ToArray();
        materials[1] = materials[1] with { ProgramBinding = new MaterialProgramBinding("gbufferSurface", new Dictionary<string, float[]> { ["gain"] = [.1f], ["tint"] = [.2f, .3f, .4f] }) };
        return RenderSceneDocument.FromScene(scene with { Materials = materials });
    }

    private static ShaderProgram Material()
    {
        var g = new ShaderGraphBuilder();
        return g.BuildSurface("commonDeferredSurface", new(g.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor),
            g.Constant(.25f), g.Constant(.01f), g.Scale(g.Uniform<ShaderFloat3>("tint", ShaderSemantic.LinearColor), g.Uniform<ShaderFloat>("gain")),
            g.Constant(new Vector3(0, 2, 2), ShaderSemantic.WorldNormal)));
    }
}

internal static class GBufferProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuGBufferRecipe.Build(); var surface = plan.InspectGBuffer()!;
        checks.Add(("gbuffer-common-schema4-exact-roundtrip", plan.JsonSchemaVersion == 4 && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson));
        var check = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("gbuffer-common-target-accepts-owned-half-surface-and-one-storage-lighting", check.CanExecute
            && check.StorageBufferBudgets.Single(p => p.PassId == "lighting").DeclaredBindings == 1
            && WebGpuGBufferRecipe.BuildScene().Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute));
        checks.Add(("gbuffer-new-common-windows-adapter-explicitly-unsupported", RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED")));
        checks.Add(("gbuffer-core-mrt-refuses-full-float", new[] { RenderGBufferLayout.Standard }
            .All(layout => WebGpuRenderAuthoring.Check(WebGpuGBufferRecipe.Build(layout)).Diagnostics.Any(d => d.Code == "TARGET_WEBGPU_GBUFFER_LAYOUT_UNSUPPORTED"))));
        checks.Add(("gbuffer-rejects-unproduced-forward-color-and-history-source", Rejected(() => ForbiddenForwardColor(false), "AUTHORING_GBUFFER_FORWARD_COLOR_UNAVAILABLE")
            && Rejected(() => ForbiddenForwardColor(true), "AUTHORING_GBUFFER_FORWARD_COLOR_UNAVAILABLE")));
        var altered = JsonNode.Parse(plan.CanonicalJson)!; altered["gbuffer"]!["guidesResource"] = "foreign-guides";
        checks.Add(("gbuffer-json-keeps-guide-producer-identity", Rejected(() => RenderAuthoringPlanJson.Parse(altered.ToJsonString()), "AUTHORING_PLAN_RESOURCE_MISMATCH")));
        var constantBuilder = new RenderAuthoringBuilder(); var constantSurface = constantBuilder.GBuffer("primary", RenderGBufferLayout.StandardHalf);
        var constantGraph = new ShaderGraphBuilder(); constantGraph.GBufferSurface();
        var constantColor = constantBuilder.GBufferLighting("constant", constantSurface, constantGraph.Build("constantLighting", constantGraph.Constant(Vector4.One, ShaderSemantic.LinearColor)));
        var constantPlan = constantBuilder.Build(constantBuilder.ToneMap("tone", constantColor));
        var singularScene = SceneRecipe.Build().ToForwardScene(); singularScene = singularScene with { Camera = singularScene.Camera with { ViewProjection = new Matrix4x4() } };
        var singularDocument = RenderSceneDocument.FromScene(singularScene);
        checks.Add(("gbuffer-even-constant-lighting-requires-invertible-view-before-export", singularDocument.Check(constantPlan, "webgpu", WebGpuRenderAuthoring.Profile).Diagnostics.Any(d => d.Code == "COLOR_VIEW_CAMERA")
            && Rejected(() => singularDocument.ToWebGpuPacketJson(constantPlan), "COLOR_VIEW_CAMERA")));
        var generated = GBufferLightingShaderAuthoring.Generate(WebGpuGBufferShader.GuidesProgram());
        string shared = GBufferLightingShaderAuthoring.Wrap(WebGpuGBufferShader.GuidesProgram(), surface.Layout, generated);
        checks.Add(("gbuffer-guides-reuse-shared-half-validation-and-normalization", shared.StartsWith(generated.GeneratedSource + "\n", StringComparison.Ordinal)
            && shared.Contains("abs(normSquared-1)>.002", StringComparison.Ordinal) && shared.Contains("gbufferNormal/=sqrt(normSquared)", StringComparison.Ordinal)
            && shared.Contains("float4 clip=float4(uv*2-1,gbufferDepth,1)", StringComparison.Ordinal)));

        string output = Path.Combine(directory, "gbuffer"); Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), WebGpuGBufferRecipe.BuildScene().CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.packet.json"), WebGpuGBufferRecipe.BuildScene().ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement; var metadata = root.GetProperty("gbuffer");
        var light = root.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "lighting");
        checks.Add(("gbuffer-manifest-owns-layout-raster-guides-and-lighting-abi", metadata.GetProperty("layoutSha256").GetString() == surface.Layout.ContentSha256
            && metadata.GetProperty("layoutCanonicalJson").GetString() == surface.Layout.CanonicalJson && metadata.GetProperty("guidesResourceId").GetString() == surface.GuidesResourceId
            && metadata.GetProperty("defaultArtifact").GetProperty("fragmentOutputs").GetArrayLength() == 4
            && metadata.GetProperty("vertexArtifact").GetProperty("entryPoint").GetString() == "commonMaterialVertexMain"
            && light.GetProperty("kernelAbi").GetString() == WebGpuGBufferShader.LightingKernelAbi && light.GetProperty("gbufferId").GetString() == surface.Id
            && !light.TryGetProperty("resourceLayout", out _) && light.GetProperty("viewUniformFloatCount").GetInt32() == 44 && light.GetProperty("requiresDepth").GetBoolean()
            && light.GetProperty("uniforms")[0].GetProperty("offset").GetInt32() == 0 && light.GetProperty("samples").GetArrayLength() == 0));
        var artifact = light.GetProperty("artifact");
        checks.Add(("gbuffer-cook-retains-dedicated-reader-groups-and-limits", artifact.GetProperty("entryPoint").GetString() == "gbufferLightingMain"
            && artifact.GetProperty("requiredLimits").GetProperty("storageBuffersPerStage").GetInt32() == 1
            && artifact.GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("group").GetInt32() == 2 && b.GetProperty("binding").GetInt32() == 0 && b.GetProperty("minBindingSize").GetInt32() == 320)
            && artifact.GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("group").GetInt32() == 0 && b.GetProperty("binding").GetInt32() == 31 && b.GetProperty("minBindingSize").GetInt32() == 16)));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool missing = false, invalid = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_MATERIAL_HOST_SOURCES") { missing = true; }
        try
        {
            await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources with { ForwardSource = sources.ForwardSource + "\nfloat invalidGBufferSource = unknownGBufferCompilerFunction(1);\n" }, postSources: postSources);
        }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER")
        { invalid = true; File.WriteAllText(Path.Combine(output, "invalid-source-compiler.txt"), error.ToString()); }
        checks.Add(("gbuffer-host-and-actual-compiler-failure-preserve-accepted-manifest", missing && invalid && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "gbuffer-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("gbuffer-warm-after-rejected-candidate-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256
            && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }

    private static void ForbiddenForwardColor(bool historySource)
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalf);
        var g = new ShaderGraphBuilder(); var p = g.CurrentPixel(g.GBufferSurface());
        var color = b.GBufferLighting("lighting", surface, g.Build("validLighting", p.Surface.BaseColor));
        if (historySource) { var history = b.History("wrong-source"); b.StoreHistory(history, b.SceneColor); }
        b.Build(b.ToneMap("tone", historySource ? color : b.SceneColor));
    }
    private static bool Rejected(Action action, string code)
    { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
}
