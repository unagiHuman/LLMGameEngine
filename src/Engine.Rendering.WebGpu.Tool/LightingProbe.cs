using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Public common primary and selected Layer lighting using immutable Directional, Point and Spot lights.</summary>
public static class WebGpuLightingRecipe
{
    public const string PrimaryPass = "lighting", LayerPass = "selected", CompositePass = "layer-composite", HistoryId = "lighting-history";
    public static RenderLighting Lights() => new([
        RenderLight.Directional("directional", new(0, 1, 1), new(1, .8f, .6f), 2),
        RenderLight.Point("point", new(1, 2, 3), new(.3f, .6f, 1), 4, 12),
        RenderLight.Spot("spot", new(-1, 3, 2), new(0, -1, -1), new(.8f, 1, .4f), 6, 16, .2f, MathF.PI / 2)]);
    public static ShaderProgram Program()
    {
        var g = new ShaderGraphBuilder(); var pixel = g.CurrentPixel(g.GBufferSurface());
        var radiance = g.Add(g.DirectLighting(pixel.Surface, pixel.WorldPosition, pixel.ViewDirection), pixel.Surface.Emission);
        return g.Build("commonSceneLighting", g.Compose(g.Scale(radiance, g.Uniform<ShaderFloat>("gain")), g.Constant(1f)));
    }
    public static RenderAuthoringPlan Build(RenderLighting? lighting = null, bool includeLayer = true)
    {
        lighting ??= Lights(); var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var material = WebGpuLayerRecipe.Build().InspectMaterialPrograms().Single(); b.MaterialProgram(material.Id, material.Fragment, material.Vertex);
        var program = Program(); var primary = b.GBufferLightingBound(PrimaryPass, surface, program, new(new Dictionary<string, float[]> { ["gain"] = [1] }, lighting));
        RenderAuthoringColor color = primary, stored = primary;
        if (includeLayer)
        {
            var layer = b.LayerBound(LayerPass, surface, RenderAuthoringSceneSelection.Exclude(1), program,
                new(new Dictionary<string, float[]> { ["gain"] = [.6f] }, lighting));
            color = b.CompositeOver(CompositePass, primary, RenderAuthoringSample.Depth(), layer.Color, RenderAuthoringSample.Depth(layer), .35f); stored = layer.Color;
        }
        var history = b.History(HistoryId); b.StoreHistory(history, stored);
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", color)));
    }
    public static RenderSceneDocument BuildScene() => WebGpuLayerRecipe.BuildScene();
}

internal static class LightingProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuLightingRecipe.Build(); var scene = WebGpuLightingRecipe.BuildScene();
        var primaryOnly = WebGpuLightingRecipe.Build(includeLayer: false);
        checks.Add(("lighting-schema6-roundtrip-keeps-old-uv-and-layer-canonical", plan.JsonSchemaVersion == 6 && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson
            && WebGpuGBufferUvRecipe.Build().Sha256 == "578df0d0a00ea2203070b3af25aa86e579f3a81d04a7fe002fad540a87d7e25a"
            && WebGpuLayerRecipe.Build().Sha256 == "15abcc8cb2b21dbe7144633d1a4361d69591dfe26ed4d6d981665935cb4c5490"));
        using var primaryJson = JsonDocument.Parse(primaryOnly.CanonicalJson);
        checks.Add(("lighting-schema6-primary-needs-no-layer-and-keeps-one-owned-binding", primaryOnly.JsonSchemaVersion == 6 && primaryOnly.InspectLayers().Length == 0
            && !primaryJson.RootElement.TryGetProperty("layers", out _) && primaryOnly.InspectLightingBindings().Single().PassId == WebGpuLightingRecipe.PrimaryPass
            && RenderAuthoringPlanJson.Parse(primaryOnly.CanonicalJson).CanonicalJson == primaryOnly.CanonicalJson && WebGpuRenderAuthoring.Check(primaryOnly).CanExecute));
        var target = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("lighting-target-and-scene-accept-unshadowed-owned-primary-and-layer", target.CanExecute && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute
            && target.StorageBufferBudgets.Where(p => p.PassId is WebGpuLightingRecipe.PrimaryPass or WebGpuLightingRecipe.LayerPass).All(p => p.DeclaredBindings == 1)
            && RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED")));
        var input = WebGpuLightingRecipe.Lights().Lights; var owned = new RenderLighting(input); var original = owned.ExportBuffer(); input[0] = RenderLight.Directional("changed", Vector3.UnitY, Vector3.One, 10);
        var exported = owned.ExportBuffer(); exported[0] = 255; var uniforms = new Dictionary<string, float[]> { ["gain"] = [1] }; var binding = new RenderGBufferLightingBinding(uniforms, owned); uniforms["gain"][0] = 9;
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalf); var color = b.GBufferLightingBound("owned", surface, WebGpuLightingRecipe.Program(), binding);
        var ownedPlan = b.Build(b.ToneMap("tone", color)); var inspected = ownedPlan.InspectLightingBindings(); inspected[0] = new("foreign", new());
        checks.Add(("lighting-input-collection-uniform-export-and-inspection-are-owned", owned.ExportBuffer().SequenceEqual(original) && owned.Count == 3
            && ownedPlan.InspectPasses().Single(p => p.Id == "owned").Uniforms["gain"].Single() == 1 && ownedPlan.InspectLightingBindings().Single().PassId == "owned"
            && RenderLighting.ParseJson(owned.ToJson()).ContentSha256 == owned.ContentSha256 && RenderLighting.ParseJson(owned.ToJson()).ExportBuffer().SequenceEqual(original)));
        checks.Add(("lighting-rejects-missing-values-castshadow-cube-and-shadow-resource", Rejected(MissingLighting, "GBUFFER_LIGHTING_LIGHTS")
            && Rejected(ShadowLighting, "AUTHORING_LIGHTING_SHADOW_UNSUPPORTED") && Rejected(CubeLighting, "AUTHORING_LIGHTING_RESOURCE_UNSUPPORTED")
            && Rejected(ShadowResource, "AUTHORING_LIGHTING_RESOURCE_UNSUPPORTED")));
        var missing = JsonNode.Parse(plan.CanonicalJson)!; missing["lightingBindings"] = new JsonArray(missing["lightingBindings"]!.AsArray().Where(p => p!["passId"]!.GetValue<string>() != WebGpuLightingRecipe.PrimaryPass).Select(p => p!.DeepClone()).ToArray());
        var orphan = JsonNode.Parse(plan.CanonicalJson)!; var orphanEntry = orphan["lightingBindings"]![0]!.DeepClone(); orphanEntry["passId"] = "tone"; orphan["lightingBindings"]!.AsArray().Add(orphanEntry);
        var duplicate = JsonNode.Parse(plan.CanonicalJson)!; duplicate["lightingBindings"]!.AsArray().Add(duplicate["lightingBindings"]![0]!.DeepClone());
        checks.Add(("lighting-json-rejects-missing-orphan-and-duplicate-pass-bindings", Rejected(() => RenderAuthoringPlanJson.Parse(missing.ToJsonString()), "AUTHORING_PLAN_LIGHTING_BINDING_REQUIRED")
            && Rejected(() => RenderAuthoringPlanJson.Parse(orphan.ToJsonString()), "AUTHORING_PLAN_LIGHTING_PASS")
            && Rejected(() => RenderAuthoringPlanJson.Parse(duplicate.ToJsonString()), "AUTHORING_PLAN_LIGHTING_DUPLICATE")));

        string output = Save(directory, "lighting", plan, scene);
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var metadata = manifest.RootElement.GetProperty("lightingBindings");
        checks.Add(("lighting-manifest-preserves-exact-owned-json-hash-and-1040-bytes", metadata.GetArrayLength() == plan.InspectLightingBindings().Length
            && metadata.EnumerateArray().All(m => {
                var lights = plan.InspectLightingBindings().Single(v => v.PassId == m.GetProperty("passId").GetString()).Lighting;
                return m.GetProperty("lighting").GetRawText() == lights.ToJson() && m.GetProperty("contentSha256").GetString() == lights.ContentSha256
                    && m.GetProperty("binding").GetInt32() == 6 && m.GetProperty("uniformByteCount").GetInt32() == RenderLighting.LightBufferBytes
                    && m.GetProperty("uniformBytes").EnumerateArray().Select(v => v.GetByte()).SequenceEqual(lights.ExportBuffer());
            })));
        var lightingPasses = manifest.RootElement.GetProperty("passes").EnumerateArray().Where(p => p.GetProperty("id").GetString() is WebGpuLightingRecipe.PrimaryPass or WebGpuLightingRecipe.LayerPass).ToArray();
        checks.Add(("lighting-actual-cook-reflects-group2-b6-uniform1040-and-keeps-user320", lightingPasses.Length == 2 && lightingPasses.All(p =>
            p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(v => v.GetProperty("group").GetInt32() == 2 && v.GetProperty("binding").GetInt32() == 6 && v.GetProperty("kind").GetString() == "uniform-buffer" && v.GetProperty("minBindingSize").GetInt32() == 1040)
            && p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(v => v.GetProperty("group").GetInt32() == 2 && v.GetProperty("binding").GetInt32() == 0 && v.GetProperty("minBindingSize").GetInt32() == 320)
            && p.GetProperty("artifact").GetProperty("requiredLimits").GetProperty("storageBuffersPerStage").GetInt32() == 1)));
        var primary = await WebGpuRenderAuthoring.CookAsync(primaryOnly, cooker, Save(directory, "lighting-primary", primaryOnly, scene), materialSources: sources, postSources: postSources);
        checks.Add(("lighting-primary-only-cook-reuses-shared-products", primary.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        var emptyPlan = WebGpuLightingRecipe.Build(new RenderLighting());
        var empty = await WebGpuRenderAuthoring.CookAsync(emptyPlan, cooker, Save(directory, "lighting-empty", emptyPlan, scene), materialSources: sources, postSources: postSources);
        checks.Add(("lighting-empty-nonnull-values-retain-sceneLights-shader-without-compiler", emptyPlan.JsonSchemaVersion == 6 && emptyPlan.InspectLightingBindings().All(v => v.Lighting.Count == 0 && v.Lighting.ExportBuffer().All(b => b == 0))
            && empty.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        var updatedLight = WebGpuLightingRecipe.Lights().WithLight(WebGpuLightingRecipe.Lights().Lights.Single(l => l.Type == RenderLightType.Point).WithIntensity(8));
        var changedPlan = WebGpuLightingRecipe.Build(updatedLight);
        var changed = await WebGpuRenderAuthoring.CookAsync(changedPlan, cooker, Save(directory, "lighting-changed", changedPlan, scene), materialSources: sources, postSources: postSources);
        checks.Add(("lighting-values-change-owned-plan-and-metadata-without-shader-recompile", changedPlan.Sha256 != plan.Sha256 && changed.ManifestSha256 != receipt.ManifestSha256
            && changed.Shaders.Select(s => s.CacheKey).SequenceEqual(receipt.Shaders.Select(s => s.CacheKey))
            && changed.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool failed = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources with { ForwardSource = sources.ForwardSource + "\nfloat invalidLightingSource=unknownLightingCompilerFunction(1);\n" }, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER") { failed = true; File.WriteAllText(Path.Combine(output, "invalid-source-compiler.txt"), error.ToString()); }
        checks.Add(("lighting-compiler-failure-keeps-accepted-manifest", failed && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "lighting-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("lighting-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256 && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }
    private static string Save(string directory, string name, RenderAuthoringPlan plan, RenderSceneDocument scene)
    {
        string output = Path.Combine(directory, name); Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.packet.json"), scene.ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true)); return output;
    }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
    private static void MissingLighting()
    { var b = new RenderAuthoringBuilder(); b.GBufferLightingBound("lighting", b.GBuffer("primary", RenderGBufferLayout.StandardHalf), WebGpuLightingRecipe.Program(), new(new Dictionary<string, float[]> { ["gain"] = [1] })); }
    private static void ShadowLighting()
    { WebGpuLightingRecipe.Build(new([RenderLight.Directional("shadow", Vector3.UnitY, Vector3.One, 1, castShadow: true)])); }
    private static void CubeLighting()
    {
        var b = new RenderAuthoringBuilder(); var cube = new TextureCubeAsset(1, Enumerable.Range(0, 6).Select(_ => new float[] { 1, 1, 1, 1 }).ToArray());
        b.GBufferLightingBound("lighting", b.GBuffer("primary", RenderGBufferLayout.StandardHalf), WebGpuLightingRecipe.Program(),
            new(new Dictionary<string, float[]> { ["gain"] = [1] }, WebGpuLightingRecipe.Lights(), new Dictionary<string, TextureCubeAsset> { ["environment"] = cube }));
    }
    private static void ShadowResource()
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalf); var g = new ShaderGraphBuilder(); var pixel = g.CurrentPixel(g.GBufferSurface());
        var value = g.DirectLighting(pixel.Surface, pixel.WorldPosition, pixel.ViewDirection, g.ShadowMap2D("shadow"));
        b.GBufferLightingBound("lighting", surface, g.Build("shadowedCommonLighting", g.Compose(value, g.Constant(1f))), new(lighting: WebGpuLightingRecipe.Lights()));
    }
}
