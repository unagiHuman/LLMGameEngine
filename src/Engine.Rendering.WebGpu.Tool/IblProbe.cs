using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Common baked HDR environment lighting, with independently owned logical aliases and optional directional Shadow.</summary>
public static class WebGpuIblRecipe
{
    public const string PrimaryPass = "lighting", LayerPass = "selected", HistoryId = "ibl-history";
    public static EnvironmentLighting Environment(float dataOffset = 0) => EnvironmentLighting.Bake(WebGpuCubeRecipe.Asset(dataOffset: dataOffset), diffuseSize: 2, specularSize: 4, samples: 8);

    public static ShaderProgram Program(int specularMips = 3, bool noUniforms = false, bool shadow = false, bool invalidNative = false, bool unusedCube = false)
    {
        var g = new ShaderGraphBuilder(); var pixel = g.CurrentPixel(g.GBufferSurface());
        var diffuse = g.TextureCube("diffuse"); var specular = g.TextureCube("specular"); var alias = g.TextureCube("specularAlias");
        if (unusedCube) return g.Build("commonUnusedEnvironment", g.Compose(g.Add(g.Rgb(pixel.Surface.BaseColor), pixel.Surface.Emission), g.Constant(1f)));
        var intensity = noUniforms ? g.Constant(.001f) : g.Uniform<ShaderFloat>("intensity");
        var yaw = noUniforms ? g.Constant(.2f) : g.Uniform<ShaderFloat>("yaw");
        var radiance = MaterialEnvironmentShader.Radiance(g, pixel.Surface, diffuse, specular, specularMips, intensity, yaw);
        // An alias is a second logical slot for the exact same owned specular asset.
        radiance = g.Add(radiance, g.Scale(g.Rgb(g.SampleCube(alias, g.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(.5f))), g.Constant(.00001f)));
        if (!noUniforms)
        {
            var direct = shadow ? g.DirectLighting(pixel.Surface, pixel.WorldPosition, pixel.ViewDirection, g.ShadowCascades2D("sun"))
                : g.DirectLighting(pixel.Surface, pixel.WorldPosition, pixel.ViewDirection);
            radiance = g.Add(radiance, g.Scale(direct, g.Constant(.1f)));
        }
        radiance = g.Add(radiance, pixel.Surface.Emission);
        if (invalidNative)
        {
            g.RegisterNative(new("invalidEnvironment", ShaderValueType.Float3, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
                "float3(dot(value,value,value))", [ShaderStage.Compute], ["float32"]));
            radiance = g.Call<ShaderFloat3>("invalidEnvironment", null, ShaderValue.From(radiance));
        }
        return g.Build("commonEnvironmentLighting", g.Compose(radiance, g.Constant(1f)));
    }

    public static RenderAuthoringPlan Build(float dataOffset = 0, bool noUniforms = false, bool shadow = false, bool invalidNative = false, bool unusedCube = false)
    {
        var environment = Environment(dataOffset); var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var material = WebGpuLayerRecipe.Build().InspectMaterialPrograms().Single(); b.MaterialProgram(material.Id, material.Fragment, material.Vertex);
        var diffuse = b.Cube("diffuse-baked", environment.DiffuseCube); var specular = b.Cube("specular-baked", environment.SpecularCube);
        var handles = new Dictionary<string, RenderAuthoringCube> { ["diffuse"] = diffuse, ["specular"] = specular, ["specularAlias"] = specular };
        var assets = handles.ToDictionary(p => p.Key, p => p.Value.Asset, StringComparer.Ordinal);
        var uniforms = noUniforms || unusedCube ? new Dictionary<string, float[]>() : new Dictionary<string, float[]> { ["intensity"] = [.001f], ["yaw"] = [.2f] };
        RenderLighting? lights = noUniforms || unusedCube ? null : shadow ? new([WebGpuShadowRecipe.Sun(), RenderLight.Point("point", new(1, 2, 3), Vector3.One, 3, 12)]) : WebGpuLightingRecipe.Lights();
        var shadows = new Dictionary<string, RenderDirectionalShadow>();
        if (shadow) { var producer = b.Shadow(WebGpuShadowRecipe.Definition()); shadows.Add("sun", producer.Definition); }
        var program = Program(environment.SpecularCube.MipCount, noUniforms, shadow, invalidNative, unusedCube);
        var binding = new RenderGBufferLightingBinding(uniforms, lights, assets, shadows);
        var primary = b.GBufferLightingBound(PrimaryPass, surface, program, binding, handles); RenderAuthoringColor result = primary;
        if (!unusedCube)
        {
            var layer = b.LayerBound(LayerPass, surface, RenderAuthoringSceneSelection.Exclude(2), program, binding, handles);
            result = b.CompositeOver("layer-composite", primary, RenderAuthoringSample.Depth(), layer.Color, RenderAuthoringSample.Depth(layer), .35f);
            var history = b.History(HistoryId); b.StoreHistory(history, layer.Color);
        }
        else { var history = b.History(HistoryId); b.StoreHistory(history, primary); }
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", result)));
    }
    public static RenderSceneDocument BuildScene(bool shadow = false) => shadow ? WebGpuShadowRecipe.BuildScene() : WebGpuLayerRecipe.BuildScene();
}

internal static class IblProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuIblRecipe.Build(); var scene = WebGpuIblRecipe.BuildScene();
        checks.Add(("ibl-schema9-owned-maps-roundtrip-and-old1-to8-canonical-preserved", plan.JsonSchemaVersion == 9
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson && plan.InspectCubeBindings().Length == 6 && plan.InspectCubes().Length == 2
            && WebGpuLightingRecipe.Build().Sha256 == "17a15032e21c6e30540924aa87b3653169f4709c7ea47fec00ea444ff56e43fa"
            && WebGpuShadowRecipe.Build().Sha256 == "d429335bc9bb80b9c5f1f28a905632f685cd7bf2f8285ec6c79425e0537bc38e"));
        checks.Add(("ibl-target-scene-and-explicit-windows-common-adapter-boundary", WebGpuRenderAuthoring.Check(plan).CanExecute && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute
            && RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED")));
        checks.Add(("ibl-owner-name-and-asset-mismatch-rejected", Rejected(() => BadBinding("foreign"), "AUTHORING_CUBE_OWNER")
            && Rejected(() => BadBinding("missing"), "AUTHORING_LIGHTING_CUBE_BINDINGS") && Rejected(() => BadBinding("orphan"), "AUTHORING_LIGHTING_CUBE_BINDINGS")
            && Rejected(() => BadBinding("asset"), "AUTHORING_LIGHTING_CUBE_ASSET")));
        var forged = JsonNode.Parse(plan.CanonicalJson)!; forged["cubeBindings"]![0]!["resource"] = "user-cube-foreign";
        var orphan = JsonNode.Parse(plan.CanonicalJson)!; orphan["cubeBindings"]![0]!["passId"] = "tone";
        var missing = JsonNode.Parse(plan.CanonicalJson)!; missing["cubeBindings"] = new JsonArray(missing["cubeBindings"]!.AsArray().Where(p => p!["passId"]!.GetValue<string>() != WebGpuIblRecipe.PrimaryPass).Select(p => p!.DeepClone()).ToArray());
        checks.Add(("ibl-json-rejects-forged-missing-and-orphan-binding", Rejected(() => RenderAuthoringPlanJson.Parse(forged.ToJsonString()), "AUTHORING_PLAN_CUBE_BINDING_RESOURCE")
            && Rejected(() => RenderAuthoringPlanJson.Parse(missing.ToJsonString()), "GBUFFER_LIGHTING_CUBES")
            && Rejected(() => RenderAuthoringPlanJson.Parse(orphan.ToJsonString()), "GBUFFER_LIGHTING_CUBES")));
        var pass = plan.InspectPasses().Single(p => p.Id == WebGpuIblRecipe.PrimaryPass); var program = pass.Program!; var generated = GBufferLightingShaderAuthoring.Generate(program);
        string source = WebGpuGBufferShader.LightingSource(program, plan.InspectGBuffer()!.Layout, generated);
        checks.Add(("ibl-shared-prefix-native-expressions-and-strict-manual-cube-guards", source.StartsWith(generated.GeneratedSource + Environment.NewLine, StringComparison.Ordinal)
            && program.NativeFunctions.Count(n => n.Name.StartsWith("environment", StringComparison.Ordinal)) == 5 && program.NativeFunctions.Where(n => n.Name.StartsWith("environment", StringComparison.Ordinal)).All(n => n.Source?.Symbol == "MaterialEnvironment.Radiance")
            && source.Contains("lengthSquared<1e-12", StringComparison.Ordinal) && source.Contains("lod>_engineMaterialParameters.values[16].x-1", StringComparison.Ordinal)
            && source.Contains("_engineSurfaceInvalid=true", StringComparison.Ordinal) && source.Contains("Texture2DArray<float4>", StringComparison.Ordinal)
            && !source.Contains(".SampleLevel(_engineMaterialCubeSampler", StringComparison.Ordinal) && !source.Contains("TextureCube<", StringComparison.Ordinal)));
        string output = Save(directory, "ibl", plan, scene); File.WriteAllText(Path.Combine(output, "lighting-source.slang"), source, new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement;
        checks.Add(("ibl-manifest-logical-alias-maps-retain-texture-order", root.GetProperty("cubeBindings").GetArrayLength() == 6 && root.GetProperty("cubeBindings").EnumerateArray().All(b =>
        {
            var p = plan.InspectPasses().Single(p => p.Id == b.GetProperty("passId").GetString()); string name = b.GetProperty("name").GetString()!;
            return b.GetProperty("binding").GetInt32() == 1 + Array.FindIndex(MaterialShaderAuthoring.TextureResources(p.Program!), r => r.Name == name)
                && b.GetProperty("resource").GetString() == plan.InspectCubeBindings().Single(v => v.PassId == p.Id && v.Name == name).ResourceId;
        })));
        checks.Add(("ibl-actual-cook-core-arrays-no-samplers-and-320-byte-uniform", Deferred(root).All(p => ActiveAbi(p, expectedCubes: 3) && p.GetProperty("artifact").GetProperty("sourceBindingAbi").GetString()!.EndsWith(":" + WebGpuGBufferShader.CubeArrayAbi, StringComparison.Ordinal))));
        var noUniforms = WebGpuIblRecipe.Build(noUniforms: true); var noUser = await WebGpuRenderAuthoring.CookAsync(noUniforms, cooker, Save(directory, "ibl-no-uniforms", noUniforms, scene), materialSources: sources, postSources: postSources);
        using var noUserManifest = JsonDocument.Parse(File.ReadAllBytes(noUser.ManifestPath));
        checks.Add(("ibl-no-author-uniform-still-owns-cube-metadata320", noUniforms.InspectPasses().Where(p => p.Kind is "gbuffer-lighting" or "gbuffer-layer").All(p => p.Uniforms.Count == 0)
            && Deferred(noUserManifest.RootElement).All(p => ActiveAbi(p, 3))));
        var unusedPlan = WebGpuIblRecipe.Build(unusedCube: true); var unused = await WebGpuRenderAuthoring.CookAsync(unusedPlan, cooker, Save(directory, "ibl-unused", unusedPlan, scene), materialSources: sources, postSources: postSources);
        using var unusedManifest = JsonDocument.Parse(File.ReadAllBytes(unused.ManifestPath));
        checks.Add(("ibl-unused-declared-cube-slots-allow-reflection-dce", unusedPlan.InspectCubeBindings().Length == 3 && Deferred(unusedManifest.RootElement).All(p =>
            !p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("group").GetInt32() == 2 && b.GetProperty("binding").GetInt32() is >= 0 and <= 4))));
        var shadowPlan = WebGpuIblRecipe.Build(shadow: true); var shadow = await WebGpuRenderAuthoring.CookAsync(shadowPlan, cooker, Save(directory, "ibl-shadow", shadowPlan, WebGpuIblRecipe.BuildScene(true)), materialSources: sources, postSources: postSources);
        using var shadowManifest = JsonDocument.Parse(File.ReadAllBytes(shadow.ManifestPath));
        checks.Add(("ibl-halfuv-shadow-and-light-uniforms-coexist", shadowPlan.JsonSchemaVersion == 9 && shadowPlan.InspectShadowBindings().Length == 2
            && RenderAuthoringPlanJson.Parse(shadowPlan.CanonicalJson).CanonicalJson == shadowPlan.CanonicalJson && Deferred(shadowManifest.RootElement).All(p => ActiveAbi(p, 3)
                && p.GetProperty("artifact").GetProperty("sourceBindingAbi").GetString()!.EndsWith(":" + WebGpuShadowShader.ArrayAbi + ":" + WebGpuGBufferShader.CubeArrayAbi, StringComparison.Ordinal)
                && p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Where(b => b.GetProperty("group").GetInt32() == 2).Select(b => b.GetProperty("binding").GetInt32()).Contains(8))));
        var changedPlan = WebGpuIblRecipe.Build(dataOffset: 64); var changed = await WebGpuRenderAuthoring.CookAsync(changedPlan, cooker, Save(directory, "ibl-changed", changedPlan, scene), materialSources: sources, postSources: postSources);
        checks.Add(("ibl-baked-data-only-change-reuses-all-shader-products", changedPlan.Sha256 != plan.Sha256 && changed.ManifestSha256 != receipt.ManifestSha256
            && changed.Shaders.Select(s => s.CacheKey).SequenceEqual(receipt.Shaders.Select(s => s.CacheKey)) && changed.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool failed = false;
        try { await WebGpuRenderAuthoring.CookAsync(WebGpuIblRecipe.Build(invalidNative: true), cooker, output, materialSources: sources, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER") { failed = true; File.WriteAllText(Path.Combine(output, "invalid-native-compiler.txt"), error.ToString()); }
        checks.Add(("ibl-compiler-candidate-failure-keeps-accepted-manifest", failed && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "ibl-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("ibl-identical-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256 && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }
    private static IEnumerable<JsonElement> Deferred(JsonElement root) => root.GetProperty("passes").EnumerateArray().Where(p => p.GetProperty("kind").GetString() is "gbuffer-lighting" or "gbuffer-layer");
    private static bool ActiveAbi(JsonElement pass, int expectedCubes)
    {
        var artifact = pass.GetProperty("artifact"); var bindings = artifact.GetProperty("bindings").EnumerateArray().ToArray();
        return artifact.GetProperty("requiredLimits").GetProperty("samplersPerStage").GetInt32() == 0
            && bindings.Any(b => b.GetProperty("group").GetInt32() == 2 && b.GetProperty("binding").GetInt32() == 0 && b.GetProperty("minBindingSize").GetInt32() == 320)
            && bindings.Count(b => b.GetProperty("group").GetInt32() == 2 && b.GetProperty("binding").GetInt32() is >= 1 and <= 4 && b.GetProperty("wgslType").GetString() == "texture_2d_array<f32>") == expectedCubes;
    }
    private static string Save(string directory, string name, RenderAuthoringPlan plan, RenderSceneDocument scene)
    {
        string output = Path.Combine(directory, name); Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true)); File.WriteAllText(Path.Combine(output, "scene.packet.json"), scene.ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true)); return output;
    }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
    private static void BadBinding(string fault)
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("surface", RenderGBufferLayout.StandardHalf); var environment = WebGpuIblRecipe.Environment();
        var diffuse = b.Cube("diffuse", environment.DiffuseCube); var specular = b.Cube("specular", environment.SpecularCube);
        var handles = new Dictionary<string, RenderAuthoringCube> { ["diffuse"] = diffuse, ["specular"] = specular, ["specularAlias"] = specular };
        var assets = handles.ToDictionary(p => p.Key, p => p.Value.Asset, StringComparer.Ordinal);
        if (fault == "foreign") handles["diffuse"] = new RenderAuthoringBuilder().Cube("foreign", environment.DiffuseCube);
        if (fault == "missing") handles.Remove("diffuse");
        if (fault == "orphan") handles.Add("orphan", diffuse);
        if (fault == "asset") assets["diffuse"] = WebGpuCubeRecipe.Asset(2, 1, 3);
        b.GBufferLightingBound("bad", surface, WebGpuIblRecipe.Program(noUniforms: true), new(cubes: assets), handles);
    }
}
