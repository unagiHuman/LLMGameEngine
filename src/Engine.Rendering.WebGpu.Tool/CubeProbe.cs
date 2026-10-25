using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;
using Showcase.CommonRendering;

/// <summary>Owned full-float NPOT Cube assets in ordinary Color and retained numerical Compute, with explicit Color History.</summary>
public static class WebGpuCubeRecipe
{
    public const string ColorPass = "cube-color", ComputePass = "cube-compute", HistoryId = "cube-history";
    public static TextureCubeAsset Asset(int size = 3, int mipCount = 2, float dataOffset = 0)
    {
        var levels = new float[mipCount][][];
        for (int mip = 0; mip < mipCount; mip++)
        {
            int extent = Math.Max(1, size >> mip); levels[mip] = new float[6][];
            for (int face = 0; face < 6; face++)
            {
                var values = new float[extent * extent * 4];
                for (int y = 0; y < extent; y++) for (int x = 0; x < extent; x++)
                { int p = (y * extent + x) * 4; values[p] = 70000.125f + dataOffset + face * 500 + x * 8; values[p + 1] = 3 + mip * 4 + y * .5f; values[p + 2] = 5 + face * .25f + x + y; values[p + 3] = 1; }
                levels[mip][face] = values;
            }
        }
        return TextureCubeAsset.FromMips(size, levels);
    }
    public static RenderAuthoringPlan Build(float dataOffset = 0, bool invalidNative = false)
    {
        var b = new RenderAuthoringBuilder(); var sky = b.Cube("sky", Asset(dataOffset: dataOffset)); var detail = b.Cube("detail", Asset(5, 2, dataOffset));
        var computed = b.StorageBuffer("cube-numeric", new(4, 4), lifetime: RenderAuthoringResourceLifetime.Retained);
        var compute = new ShaderGraphBuilder(); var direction = Direction(compute, compute.Input<ShaderFloat2>("uv"));
        var sampled = compute.SampleCube(compute.TextureCube("detail"), direction, compute.Uniform<ShaderFloat>("lod"));
        compute.RegisterNative(new("cubeNumeric", ShaderValueType.Float4, ShaderSemantic.None, [new("value", ShaderValueType.Float4, ShaderSemantic.LinearColor)],
            invalidNative ? "float4(dot(value,value,value))" : "value", [ShaderStage.Compute], ["float32"]));
        b.Compute(ComputePass, compute.Build("commonCubeNumeric", compute.Call<ShaderFloat4>("cubeNumeric", null, ShaderValue.From(sampled))), computed,
            RenderAuthoringComputeUpdateMode.WhenInputsChange, new Dictionary<string, float[]> { ["lod"] = [.5f] },
            new Dictionary<string, RenderAuthoringSample> { ["detail"] = RenderAuthoringSample.Cube(detail) });
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var ray = Direction(g, uv); var lod = g.Uniform<ShaderFloat>("lod");
        var first = g.SampleCube(g.TextureCube("sky"), ray, lod); var alias = g.SampleCube(g.TextureCube("skyAlias"), ray, lod);
        var numeric = g.Sample(g.StorageBuffer("computed"), uv, g.Constant(0f)); var mixed = g.Add(g.Rgb(first), g.Rgb(alias));
        g.RegisterNative(new("cubeNumericColor", ShaderValueType.Float3, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float4)], "value.rgb", [ShaderStage.Compute], ["float32"]));
        mixed = g.Add(mixed, g.Call<ShaderFloat3>("cubeNumericColor", null, ShaderValue.From(numeric)));
        var value = g.Add(g.Scale(mixed, g.Uniform<ShaderFloat>("gain")), g.Scale(g.Rgb(g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), g.Constant(.05f)));
        var color = b.Shader(ColorPass, b.SceneColor, g.Build("commonCubeColor", g.Compose(value, g.Constant(1f))),
            new Dictionary<string, float[]> { ["lod"] = [.5f], ["gain"] = [.25f] }, samples: new Dictionary<string, RenderAuthoringSample>
            { ["sky"] = RenderAuthoringSample.Cube(sky), ["skyAlias"] = RenderAuthoringSample.Cube(sky), ["computed"] = RenderAuthoringSample.Buffer(computed) });
        var history = b.History(HistoryId); b.StoreHistory(history, color); return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", color)));
    }
    public static RenderSceneDocument BuildScene() => SceneRecipe.Build();
    private static ShaderExpr<ShaderFloat3> Direction(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv)
    {
        g.RegisterNative(new("cubeDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [new("uv", ShaderValueType.Float2)], "float3(uv*2-1,1)", [ShaderStage.Compute], ["float32"]));
        return g.Call<ShaderFloat3>("cubeDirection", null, ShaderValue.From(uv));
    }
    public static RenderAuthoringPlan BuildArena()
    {
        var b = new RenderAuthoringBuilder(); var cube = b.Cube("sky", Asset()); var inputs = new List<RenderAuthoringStorageBuffer>();
        for (int i = 0; i < 7; i++)
        {
            var input = b.StorageBuffer("input" + i, new(1, 1), lifetime: RenderAuthoringResourceLifetime.Retained); inputs.Add(input);
            var producer = new ShaderGraphBuilder(); b.Compute("producer" + i, producer.Build("cubeArenaProducer" + i, producer.Constant(new Vector4(i + 1))), input, RenderAuthoringComputeUpdateMode.WhenInputsChange);
        }
        var output = b.StorageBuffer("arena-output", new(2, 2), lifetime: RenderAuthoringResourceLifetime.Retained); var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv");
        var sampled = g.SampleCube(g.TextureCube("sky"), Direction(g, uv), g.Constant(.5f));
        g.RegisterNative(new("cubeArenaNumeric", ShaderValueType.Float4, ShaderSemantic.None, [new("value", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "value", [ShaderStage.Compute], ["float32"]));
        var value = g.Call<ShaderFloat4>("cubeArenaNumeric", null, ShaderValue.From(sampled)); var samples = new Dictionary<string, RenderAuthoringSample> { ["sky"] = RenderAuthoringSample.Cube(cube) };
        for (int i = 0; i < inputs.Count; i++) { string name = "b" + i; value = g.Add(value, g.Sample(g.StorageBuffer(name), uv, g.Constant(0f))); samples[name] = RenderAuthoringSample.Buffer(inputs[i]); }
        b.Compute("cube-arena", g.Build("commonCubeArena", value), output, RenderAuthoringComputeUpdateMode.WhenInputsChange, samples: samples);
        var color = new ShaderGraphBuilder(); var read = color.Sample(color.StorageBuffer("result"), color.Input<ShaderFloat2>("uv"), color.Constant(0f));
        color.RegisterNative(new("cubeArenaColor", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float4)], "float4(value.rgb,1)", [ShaderStage.Compute], ["float32"]));
        var result = b.Shader("arena-color", b.SceneColor, color.Build("commonCubeArenaColor", color.Call<ShaderFloat4>("cubeArenaColor", null, ShaderValue.From(read))), samples: new Dictionary<string, RenderAuthoringSample> { ["result"] = RenderAuthoringSample.Buffer(output) });
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", result)));
    }
}

internal static class CubeProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuCubeRecipe.Build(); var scene = WebGpuCubeRecipe.BuildScene();
        checks.Add(("cube-schema7-exact-payload-roundtrip-and-old-schema-canonical", plan.JsonSchemaVersion == 7 && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson
            && WebGpuGBufferUvRecipe.Build().Sha256 == "578df0d0a00ea2203070b3af25aa86e579f3a81d04a7fe002fad540a87d7e25a"
            && WebGpuLayerRecipe.Build().Sha256 == "15abcc8cb2b21dbe7144633d1a4361d69591dfe26ed4d6d981665935cb4c5490"
            && WebGpuLightingRecipe.Build().Sha256 == "17a15032e21c6e30540924aa87b3653169f4709c7ea47fec00ea444ff56e43fa"));
        var withLightingJson = JsonNode.Parse(WebGpuLightingRecipe.Build().CanonicalJson)!; withLightingJson["schemaVersion"] = 7;
        withLightingJson["cubes"] = JsonNode.Parse(plan.CanonicalJson)!["cubes"]!.DeepClone();
        var withLighting = RenderAuthoringPlanJson.Parse(withLightingJson.ToJsonString());
        checks.Add(("cube-schema7-keeps-optional-gbuffer-layer-and-lighting-owned-records", withLighting.JsonSchemaVersion == 7
            && withLighting.InspectGBuffer() is not null && withLighting.InspectLayers().Length == 1 && withLighting.InspectLightingBindings().Length == 2
            && withLighting.InspectCubes().Length == 2 && WebGpuRenderAuthoring.Check(withLighting).CanExecute
            && RenderAuthoringPlanJson.Parse(withLighting.CanonicalJson).CanonicalJson == withLighting.CanonicalJson));
        Save(directory, "cube-with-lighting", withLighting, WebGpuLightingRecipe.BuildScene());
        var target = WebGpuRenderAuthoring.Check(plan); var color = plan.InspectPasses().Single(p => p.Id == WebGpuCubeRecipe.ColorPass); var layout = WebGpuRenderResourceLayout.Create(color);
        checks.Add(("cube-common-target-owned-hdr-textures-use-no-storage-budget", target.CanExecute && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute
            && layout.LayoutAbi == WebGpuRenderResourceLayout.CubeAbi && layout.StorageBufferBindings == 4 && layout.UniqueSampleBindings == 2
            && layout.Samples.Where(s => s.Kind == "textureCube").Select(s => s.Binding).Distinct().Count() == 1 && layout.Samples.Select(s => s.UniformOffset).Distinct().Count() == 3
            && RenderTargetSupport.Check(plan, "windows").CanExecute));
        var asset = plan.InspectCubes().Single(c => c.Id == "detail").Asset; var encoded = CubePayload.Encode(asset); var copied = asset.CopyFace(0); copied[0] = -1;
        var inspection = plan.InspectCubes(); inspection[0] = new("changed", "foreign", WebGpuCubeRecipe.Asset());
        checks.Add(("cube-owned-payload-keeps-npot-partial-mips-hdr-bits", asset.Size == 5 && asset.MipCount == 2 && TextureCubeAsset.FullMipCount(5) == 3
            && asset.CopyFace(0)[0] > 65504 && CubePayload.Encode(CubePayload.Decode(encoded)).SequenceEqual(encoded) && plan.InspectCubes()[0].Id != "changed"));
        var forged = JsonNode.Parse(plan.CanonicalJson)!; forged["cubes"]![0]!["resource"] = "foreign";
        var absent = JsonNode.Parse(plan.CanonicalJson)!; absent["passes"]![0]!["samples"]!["detail"]!["resource"] = "user-cube-missing";
        checks.Add(("cube-json-and-api-reject-missing-foreign-and-duplicate-ownership", Rejected(() => RenderAuthoringPlanJson.Parse(forged.ToJsonString()), "AUTHORING_PLAN_RESOURCE_MISMATCH")
            && Rejected(() => RenderAuthoringPlanJson.Parse(absent.ToJsonString()), "AUTHORING_SAMPLE_KIND") && Rejected(ForeignCube, "AUTHORING_COLOR_OWNER")
            && Rejected(DuplicateCube, "AUTHORING_CUBE_DUPLICATE") && Rejected(CubeCapacity, "AUTHORING_CUBE_CAPACITY")));
        var generated = ColorShaderAuthoring.Generate(color.Program!); string legacy = ColorShaderAuthoring.Wrap(color.Program!, generated);
        checks.Add(("cube-windows-wrapper-and-strict-direction-lod-finite-guards-remain", legacy.StartsWith(generated.GeneratedSource + "\n", StringComparison.Ordinal)
            && legacy.Contains("TextureCube<float4>", StringComparison.Ordinal) && legacy.Contains(".SampleLevel(_engineColorCubeSampler,direction,lod)", StringComparison.Ordinal)
            && legacy.Contains("lengthSquared<1e-12", StringComparison.Ordinal) && legacy.Contains("lod<0||lod>uniformValues[", StringComparison.Ordinal) && legacy.Contains("!_engineSampleFinite(value)", StringComparison.Ordinal)));
        string output = Save(directory, "cube", plan, scene); File.WriteAllText(Path.Combine(output, "windows-wrapper.slang"), legacy, new UTF8Encoding(false, true));
        WriteReference(Path.Combine(output, "cpu-reference.json"), plan.InspectCubes().Single(c => c.Id == "sky").Asset);
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement;
        checks.Add(("cube-manifest-descriptors-match-owned-payloads-without-base64-duplication", root.GetProperty("cubes").GetArrayLength() == 2 && root.GetProperty("cubes").EnumerateArray().All(m => {
            var cube = plan.InspectCubes().Single(c => c.Id == m.GetProperty("id").GetString()); return m.GetProperty("resource").GetString() == cube.ResourceId
                && m.GetProperty("contentSha256").GetString() == cube.Asset.ContentSha256 && m.GetProperty("size").GetInt32() == cube.Asset.Size
                && m.GetProperty("mipCount").GetInt32() == cube.Asset.MipCount && m.GetProperty("logicalBytes").GetInt32() == cube.Asset.LogicalBytes && !m.TryGetProperty("payloadBase64", out _);
        })));
        var cubePasses = root.GetProperty("passes").EnumerateArray().Where(p => p.GetProperty("id").GetString() is WebGpuCubeRecipe.ColorPass or WebGpuCubeRecipe.ComputePass).ToArray();
        checks.Add(("cube-real-cook-reflects-core-float-texture-array-no-sampler-v3", cubePasses.Length == 2 && cubePasses.All(p =>
            p.GetProperty("resourceLayout").GetProperty("abi").GetString() == WebGpuRenderResourceLayout.CubeAbi
            && p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("kind").GetString() == "sampled-texture" && b.GetProperty("wgslType").GetString() == "texture_2d_array<f32>")
            && p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().All(b => b.GetProperty("kind").GetString() is not ("sampler" or "sampler_comparison"))
            && p.GetProperty("artifact").GetProperty("sourceBindingAbi").GetString()!.Contains(WebGpuRenderResourceLayout.CubeAbi, StringComparison.Ordinal))));
        checks.Add(("cube-retained-compute-keeps-immutable-resource-policy", plan.InspectPasses().Single(p => p.Id == WebGpuCubeRecipe.ComputePass).UpdateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange
            && plan.InspectHistories().Single().SourceResourceId == color.Output));
        var changedPlan = WebGpuCubeRecipe.Build(dataOffset: 16); var changed = await WebGpuRenderAuthoring.CookAsync(changedPlan, cooker, Save(directory, "cube-changed", changedPlan, scene), postSources: postSources);
        checks.Add(("cube-data-only-change-updates-plan-without-shader-compile", changed.PlanSha256 != receipt.PlanSha256 && changed.ManifestSha256 != receipt.ManifestSha256
            && changed.Shaders.Select(s => s.CacheKey).SequenceEqual(receipt.Shaders.Select(s => s.CacheKey)) && changed.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        var arenaPlan = WebGpuCubeRecipe.BuildArena(); var arenaPass = arenaPlan.InspectPasses().Single(p => p.Id == "cube-arena"); var arenaLayout = WebGpuRenderResourceLayout.Create(arenaPass);
        var arena = await WebGpuRenderAuthoring.CookAsync(arenaPlan, cooker, Save(directory, "cube-arena", arenaPlan, scene), postSources: postSources);
        using var arenaManifest = JsonDocument.Parse(File.ReadAllBytes(arena.ManifestPath)); var arenaMetadata = arenaManifest.RootElement.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "cube-arena");
        checks.Add(("cube-v3-seven-distinct-read-buffers-pack-independently", WebGpuRenderAuthoring.Check(arenaPlan).CanExecute && arenaLayout.LayoutAbi == WebGpuRenderResourceLayout.CubeAbi
            && arenaLayout.ReadOnlyArenaResources.Length == 7 && arenaLayout.StorageBufferBindings == 4 && arenaLayout.UniqueSampleBindings == 2
            && arenaMetadata.GetProperty("resourceLayout").GetProperty("readOnlyArena").GetProperty("resources").GetArrayLength() == 7
            && arenaMetadata.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("wgslType").GetString() == "texture_2d_array<f32>")));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool failed = false;
        try { await WebGpuRenderAuthoring.CookAsync(WebGpuCubeRecipe.Build(invalidNative: true), cooker, output, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER") { failed = true; File.WriteAllText(Path.Combine(output, "invalid-native-compiler.txt"), error.ToString()); }
        checks.Add(("cube-compiler-failure-keeps-accepted-manifest", failed && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "cube-warm"), postSources: postSources);
        checks.Add(("cube-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256 && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }
    private static string Save(string directory, string name, RenderAuthoringPlan plan, RenderSceneDocument scene)
    {
        string output = Path.Combine(directory, name); Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.packet.json"), scene.ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true)); return output;
    }
    private static void WriteReference(string path, TextureCubeAsset cube)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("resource", "user-cube-sky"); writer.WriteString("cubeSha256", cube.ContentSha256);
            writer.WriteString("sampling", "cpu-project-adjacent-tap-v1; v3 corner chooses one projected adjacent face; native three-face average equivalence unverified"); writer.WriteStartArray("cases");
            Vector3[] directions = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ, new(1, 1, 0), new(1, -1, 0), new(1, 0, 1), new(-1, 0, 1), new(0, 1, 1), new(0, -1, -1), new(1, 1, 1), new(-1, -1, -1)];
            foreach (var direction in directions) foreach (float lod in new[] { 0f, .5f, cube.MipCount - 1f })
            {
                var expected = cube.Sample(direction, lod); writer.WriteStartObject(); writer.WriteStartArray("direction"); writer.WriteNumberValue(direction.X); writer.WriteNumberValue(direction.Y); writer.WriteNumberValue(direction.Z); writer.WriteEndArray(); writer.WriteNumber("lod", lod);
                writer.WriteStartArray("expected"); writer.WriteNumberValue(expected.X); writer.WriteNumberValue(expected.Y); writer.WriteNumberValue(expected.Z); writer.WriteNumberValue(expected.W); writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartObject("shaderInvalid"); writer.WriteString("zeroOrTinyDirection", "dot(direction,direction)<1e-12"); writer.WriteString("nonfiniteDirectionOrNorm", "NaN/Infinity components or normSquared overflow");
            writer.WriteString("lod", "nonfinite or outside [0,authoredMipCount-1] rejects; CPU Sample instead clamps finite out-of-range LOD"); writer.WriteEndObject(); writer.WriteEndObject();
        }
        File.WriteAllBytes(path, stream.ToArray());
    }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
    private static void ForeignCube()
    {
        var foreign = new RenderAuthoringBuilder().Cube("foreign", WebGpuCubeRecipe.Asset()); var b = new RenderAuthoringBuilder(); var g = new ShaderGraphBuilder();
        b.Shader("foreign", b.SceneColor, g.Build("foreignCube", g.SampleCube(g.TextureCube("sky"), g.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(0f))),
            samples: new Dictionary<string, RenderAuthoringSample> { ["sky"] = RenderAuthoringSample.Cube(foreign) });
    }
    private static void DuplicateCube() { var b = new RenderAuthoringBuilder(); b.Cube("same", WebGpuCubeRecipe.Asset()); b.Cube("same", WebGpuCubeRecipe.Asset()); }
    private static void CubeCapacity() { var b = new RenderAuthoringBuilder(); for (int i = 0; i <= RenderAuthoringBuilder.MaximumCubes; i++) b.Cube("cube" + i, WebGpuCubeRecipe.Asset()); }
}
