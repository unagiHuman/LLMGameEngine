using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Common opaque selected Layer, full precision UV replay, explicit depth/opacity composition and Color History.</summary>
public static class WebGpuLayerRecipe
{
    public const string LayerId = "selected", CompositePass = "layer-composite", HistoryId = "layer-history";
    public static RenderAuthoringPlan Build(RenderAuthoringSceneSelection? selection = null)
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        b.MaterialProgram("gbufferSurface", Material());
        var primary = b.GBufferLighting("lighting", surface, Lighting("commonPrimaryLighting"), new Dictionary<string, float[]> { ["gain"] = [1] });
        var layer = b.Layer(LayerId, surface, selection ?? RenderAuthoringSceneSelection.Exclude(1), Lighting("commonSelectedLighting"),
            new Dictionary<string, float[]> { ["gain"] = [.6f] });
        var history = b.History(HistoryId); b.StoreHistory(history, layer.Color);
        var color = b.CompositeOver(CompositePass, primary, RenderAuthoringSample.Depth(), layer.Color, RenderAuthoringSample.Depth(layer), .35f);
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", color)));
    }
    public static RenderSceneDocument BuildScene() => WebGpuGBufferUvRecipe.BuildScene();
    private static ShaderProgram Lighting(string name)
    {
        var g = new ShaderGraphBuilder(); var pixel = g.CurrentPixel(g.GBufferSurface());
        var color = g.Scale(g.Add(g.Rgb(pixel.Surface.BaseColor), pixel.Surface.Emission), g.Uniform<ShaderFloat>("gain"));
        return g.Build(name, g.Compose(color, g.Constant(1f)));
    }
    private static ShaderProgram Material()
    {
        var g = new ShaderGraphBuilder();
        return g.BuildSurface("commonSelectedSurface", new(g.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor), g.Constant(.25f), g.Constant(.01f),
            g.Scale(g.Uniform<ShaderFloat3>("tint", ShaderSemantic.LinearColor), g.Uniform<ShaderFloat>("gain")), g.Constant(new Vector3(0, 2, 2), ShaderSemantic.WorldNormal)));
    }
}

internal static class LayerProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuLayerRecipe.Build(); var scene = WebGpuLayerRecipe.BuildScene(); var layer = plan.InspectLayers().Single();
        checks.Add(("layer-public-schema5-canonical-and-old-uv-canonical-preserved", plan.JsonSchemaVersion == 5
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson
            && WebGpuGBufferUvRecipe.Build().Sha256 == "578df0d0a00ea2203070b3af25aa86e579f3a81d04a7fe002fad540a87d7e25a"));
        var target = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("layer-target-one-output-budget-and-explicit-windows-rejection", target.CanExecute && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute
            && target.StorageBufferBudgets.Single(p => p.PassId == WebGpuLayerRecipe.LayerId).DeclaredBindings == 1
            && target.StorageBufferBudgets.Single(p => p.PassId == WebGpuLayerRecipe.CompositePass).DeclaredBindings == 4
            && RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED")));
        uint[] mutable = [2, 1]; var selection = new RenderAuthoringSceneSelection(RenderAuthoringSceneSelectionMode.Include, mutable); mutable[0] = 99;
        checks.Add(("layer-selection-copies-sorts-and-keeps-include-exclude-empty-meaning", selection.ObjectIds.SequenceEqual(new uint[] { 1, 2 })
            && selection.Contains(2) && !RenderAuthoringSceneSelection.Include().Contains(2) && RenderAuthoringSceneSelection.Exclude().Contains(2)
            && !layer.Selection.Contains(1) && layer.Selection.Contains(2)
            && Rejected(() => RenderAuthoringSceneSelection.Include(0), "AUTHORING_LAYER_SELECTION") && Rejected(() => RenderAuthoringSceneSelection.Include(1, 1), "AUTHORING_LAYER_SELECTION")));
        var missing = WebGpuLayerRecipe.Build(RenderAuthoringSceneSelection.Include(99));
        checks.Add(("layer-scene-and-packet-reject-absent-selected-id", scene.Check(missing, "webgpu", WebGpuRenderAuthoring.Profile).Diagnostics.Any(d => d.Code == "AUTHORING_LAYER_OBJECT_ID")
            && Rejected(() => scene.ToWebGpuPacketJson(missing), "AUTHORING_LAYER_OBJECT_ID")));
        var forged = JsonNode.Parse(plan.CanonicalJson)!; forged["layers"]![0]!["depthResource"] = "foreign-depth";
        var absent = JsonNode.Parse(plan.CanonicalJson)!; absent["passes"] = new JsonArray(absent["passes"]!.AsArray().Where(p => p!["id"]!.GetValue<string>() != WebGpuLayerRecipe.LayerId).Select(p => p!.DeepClone()).ToArray());
        checks.Add(("layer-json-rejects-forged-resource-and-missing-producer", Rejected(() => RenderAuthoringPlanJson.Parse(forged.ToJsonString()), "AUTHORING_PLAN_RESOURCE_MISMATCH")
            && Rejected(() => RenderAuthoringPlanJson.Parse(absent.ToJsonString()), "AUTHORING_SAMPLE_KIND")));
        checks.Add(("layer-keeps-owner-capacity-and-current-frame-reuse-guards", Rejected(ForeignSurface, "AUTHORING_GBUFFER_OWNER")
            && Rejected(SecondLayer, "AUTHORING_LAYER_CAPACITY") && Rejected(ForeignDepth, "AUTHORING_SAMPLE_OWNER")
            && Rejected(ReusedDepth, "AUTHORING_COMPUTE_REUSE_FRAME_RESOURCE")));
        var front = new Vector4(4, 2, 1, 1); var back = new Vector4(0, 1, 3, 1);
        checks.Add(("layer-composite-reference-depth-tie-background-opacity-boundaries", RenderAuthoringLayerComposition.CompositeOver(front, .2f, back, .5f, .5f) == new Vector4(2, 1.5f, 2, 1)
            && RenderAuthoringLayerComposition.CompositeOver(front, .5f, back, .5f, 1) == back
            && RenderAuthoringLayerComposition.CompositeOver(front, 1, back, 1, 1) == back
            && RenderAuthoringLayerComposition.CompositeOver(front, .2f, back, 1, 0) == back
            && RenderAuthoringLayerComposition.CompositeOver(front, .2f, back, 1, 1) == front
            && Rejected(() => RenderAuthoringLayerComposition.CompositeOver(front, float.NaN, back, .5f, .5f), "AUTHORING_LAYER_COMPOSITE_VALUE")
            && Rejected(() => RenderAuthoringLayerComposition.CompositeOver(front, .2f, back, .5f, 1.01f), "AUTHORING_LAYER_COMPOSITE_VALUE")));
        var depthProgram = WebGpuLayerShader.DepthProgram(); var generated = GBufferLightingShaderAuthoring.Generate(depthProgram);
        string depthSource = WebGpuLayerShader.DepthSource(depthProgram, plan.InspectGBuffer()!.Layout, generated);
        checks.Add(("layer-shared-depth-reader-background1-and-all-surface-guards", depthSource.StartsWith(generated.GeneratedSource + Environment.NewLine, StringComparison.Ordinal)
            && depthSource.Contains("_engineGBufferStore(index,float4(1,0,0,0));return;", StringComparison.Ordinal)
            && depthSource.Contains("float4 invalid=asfloat(uint4(0x7fc00000u))", StringComparison.Ordinal)
            && depthSource.Contains("plane3.z!=0", StringComparison.Ordinal) && depthSource.Contains("plane3.w!=0", StringComparison.Ordinal)
            && depthSource.Contains("abs(normSquared-1)>.002", StringComparison.Ordinal) && depthSource.Contains("gbufferDepth>=1", StringComparison.Ordinal)));

        string output = Path.Combine(directory, "layer"); Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.packet.json"), scene.ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "depth-source.slang"), depthSource, new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement; var metadata = root.GetProperty("layers")[0]; var depth = metadata.GetProperty("depthArtifact");
        var pass = root.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == WebGpuLayerRecipe.LayerId);
        checks.Add(("layer-cook-metadata-exact-parent-and-private-depth-abi", metadata.GetProperty("sourceGBuffer").GetString() == layer.SourceGBuffer
            && metadata.GetProperty("depthResource").GetString() == layer.DepthResourceId && metadata.GetProperty("colorResource").GetString() == layer.ColorResourceId
            && metadata.GetProperty("selection").GetProperty("mode").GetString() == "Exclude"
            && depth.GetProperty("outputChannels").GetInt32() == 4
            && depth.GetProperty("sourceBindingAbi").GetString() == WebGpuLayerShader.DepthAbi + ":" + plan.InspectGBuffer()!.Layout.ContentSha256 + ":" + WebGpuGBufferShader.LightingKernelAbi
            && depth.GetProperty("requiredLimits").GetProperty("storageBuffersPerStage").GetInt32() == 1
            && depth.GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("binding").GetInt32() == 7 && b.GetProperty("group").GetInt32() == 0)
            && pass.GetProperty("kind").GetString() == "gbuffer-layer" && pass.GetProperty("layerId").GetString() == WebGpuLayerRecipe.LayerId && !pass.TryGetProperty("resourceLayout", out _)
            && pass.GetProperty("uniforms")[0].GetProperty("name").GetString() == "gain"));
        var composed = root.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == WebGpuLayerRecipe.CompositePass);
        checks.Add(("layer-composite-cook-keeps-explicit-depth-and-color-connections", composed.GetProperty("samples").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "frontDepth").GetProperty("kind").GetString() == "depth2D"
            && composed.GetProperty("samples").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "backDepth").GetProperty("kind").GetString() == RenderLayerSampling.DepthBufferKind
            && plan.InspectHistories().Single().SourceResourceId == layer.ColorResourceId && root.GetProperty("gbuffer").GetProperty("rasterAbi").GetString() == WebGpuGBufferShader.SplitRasterAbi));
        var emptyPlan = WebGpuLayerRecipe.Build(RenderAuthoringSceneSelection.Include()); string emptyOutput = Path.Combine(directory, "layer-empty"); Directory.CreateDirectory(emptyOutput);
        File.WriteAllText(Path.Combine(emptyOutput, "plan.json"), emptyPlan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(emptyOutput, "scene.packet.json"), scene.ToWebGpuPacketJson(emptyPlan) + "\n", new UTF8Encoding(false, true));
        var empty = await WebGpuRenderAuthoring.CookAsync(emptyPlan, cooker, emptyOutput, materialSources: sources, postSources: postSources);
        checks.Add(("layer-empty-include-cooks-with-shared-products-no-compiler", emptyPlan.InspectLayers().Single().Selection.ObjectIds.Count == 0
            && empty.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool rejected = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources with { ForwardSource = sources.ForwardSource + "\nfloat invalidLayerSource=unknownLayerCompilerFunction(1);\n" }, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER") { rejected = true; File.WriteAllText(Path.Combine(output, "invalid-source-compiler.txt"), error.ToString()); }
        checks.Add(("layer-compiler-failure-retains-accepted-manifest", rejected && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "layer-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("layer-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256 && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
    private static ShaderProgram Light()
    { var g = new ShaderGraphBuilder(); var pixel = g.CurrentPixel(g.GBufferSurface()); return g.Build("layerLight", pixel.Surface.BaseColor); }
    private static void ForeignSurface()
    { var b = new RenderAuthoringBuilder(); b.Layer("layer", new RenderAuthoringBuilder().GBuffer("foreign", RenderGBufferLayout.StandardHalf), RenderAuthoringSceneSelection.Include(), Light()); }
    private static void SecondLayer()
    { var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalf); b.Layer("first", surface, RenderAuthoringSceneSelection.Include(), Light()); b.Layer("second", surface, RenderAuthoringSceneSelection.Include(), Light()); }
    private static void ForeignDepth()
    {
        var foreign = new RenderAuthoringBuilder(); var layer = foreign.Layer("foreign", foreign.GBuffer("primary", RenderGBufferLayout.StandardHalf), RenderAuthoringSceneSelection.Include(), Light());
        var b = new RenderAuthoringBuilder(); var color = b.GBufferLighting("lighting", b.GBuffer("primary", RenderGBufferLayout.StandardHalf), Light());
        b.CompositeOver("composition", color, RenderAuthoringSample.Depth(layer), color, RenderAuthoringSample.Depth(), .5f);
    }
    private static void ReusedDepth()
    {
        var b = new RenderAuthoringBuilder(); var layer = b.Layer("layer", b.GBuffer("primary", RenderGBufferLayout.StandardHalf), RenderAuthoringSceneSelection.Include(), Light());
        var g = new ShaderGraphBuilder(); var value = g.SampleLayerDepth(g.LayerDepthBuffer("depth"), g.Input<ShaderFloat2>("uv"));
        g.RegisterNative(new("depth4", ShaderValueType.Float4, ShaderSemantic.None, [new("value", ShaderValueType.Float)], "float4(value,0,0,0)", [ShaderStage.Compute], []));
        b.Compute("reused", g.Build("depthReader", g.Call<ShaderFloat4>("depth4", null, ShaderValue.From(value))), b.StorageBuffer("output", new(2, 2), lifetime: RenderAuthoringResourceLifetime.Retained),
            RenderAuthoringComputeUpdateMode.WhenInputsChange, samples: new Dictionary<string, RenderAuthoringSample> { ["depth"] = RenderAuthoringSample.Depth(layer) });
    }
}
