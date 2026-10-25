using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>One generic owned caster producer shared by deferred lighting, selected Layer, Color and numerical Compute.</summary>
public static class WebGpuShadowRecipe
{
    public const string SceneId = "generic-shadow-scene", ColorPass = "shadow-color", ComputePass = "shadow-compute", GeometryPass = "shadow-vertices";
    public static RenderLight Sun() => RenderLight.Directional("sun", Vector3.UnitZ, new(1, .8f, .6f), 2, castShadow: true);
    private static Matrix4x4 Projection(float width, float shift = 0) => Matrix4x4.CreateLookAt(new(shift, 0, 12), new(shift, 0, 0), Vector3.UnitY) * Matrix4x4.CreateOrthographic(width, width, .1f, 30);
    public static RenderDirectionalShadow Definition(bool cascades = true, RenderShadowFilter filter = RenderShadowFilter.Nearest, float shift = 0)
    {
        if (!cascades) return new("sun-map", SceneId, Sun(), Projection(12, shift), 16, .001f + Math.Abs(shift) * .001f, 1, filter);
        return new("sun-map", SceneId, Sun(), BuildScene().ToForwardScene().Camera,
            [new("near", Projection(12, shift), 16, 0, 8, .001f, 1), new("far", Projection(24, shift), 32, 8, 40, .002f, 0)], .1f, filter);
    }
    public static RenderSceneDocument BuildScene(bool deferred = true)
    {
        var document = deferred ? WebGpuLayerRecipe.BuildScene() : Showcase.CommonRendering.SceneRecipe.Build(); var scene = document.ToForwardScene();
        // The generated stream targets mesh index zero. Its caster keeps its authored rotation
        // and translation with a rigid World; the other visible mesh remains a noncaster.
        Matrix4x4 RigidWorld(Matrix4x4 world)
        {
            if (!Matrix4x4.Decompose(world, out _, out var rotation, out var translation)) throw new InvalidOperationException("Shadow fixture World must decompose.");
            return Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
        }
        scene = scene with { Instances = scene.Instances.Select(instance => instance with
        { CastShadow = instance.MeshIndex == 0, World = deferred && instance.MeshIndex == 0 ? RigidWorld(instance.World) : instance.World }).ToArray() };
        return RenderSceneDocument.FromScene(scene, document.ClearColor, shadowEnabled: true, shadowSceneId: SceneId);
    }
    private static ShaderShadowMap2D Map(ShaderGraphBuilder g, RenderDirectionalShadow shadow) => shadow.IsCascaded ? g.ShadowCascades2D("sun", shadow.Filter) : g.ShadowMap2D("sun", shadow.Filter);
    private static ShaderProgram Lighting(RenderDirectionalShadow shadow)
    {
        var g = new ShaderGraphBuilder(); var pixel = g.CurrentPixel(g.GBufferSurface());
        var radiance = g.Add(g.DirectLighting(pixel.Surface, pixel.WorldPosition, pixel.ViewDirection, Map(g, shadow)), pixel.Surface.Emission);
        return g.Build("commonShadowLighting", g.Compose(g.Scale(radiance, g.Uniform<ShaderFloat>("gain")), g.Constant(1f)));
    }
    public static RenderAuthoringPlan Build(bool cascades = true, RenderShadowFilter filter = RenderShadowFilter.Nearest, float shift = 0, bool deferred = true, bool invalidNative = false)
    {
        var b = new RenderAuthoringBuilder(); var definition = Definition(cascades, filter, shift); var shadow = b.Shadow(definition); var cube = b.Cube("sky", WebGpuCubeRecipe.Asset());
        RenderAuthoringColor input = b.SceneColor;
        if (deferred)
        {
            var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv); var material = WebGpuLayerRecipe.Build().InspectMaterialPrograms().Single(); b.MaterialProgram(material.Id, material.Fragment, material.Vertex);
            var lights = new RenderLighting([Sun(), RenderLight.Point("point", new(1, 2, 3), new(.3f, .6f, 1), 4, 12)]);
            RenderGBufferLightingBinding Binding(float gain) => new(new Dictionary<string, float[]> { ["gain"] = [gain] }, lights, shadows: new Dictionary<string, RenderDirectionalShadow> { ["sun"] = definition });
            var program = Lighting(definition); var primary = b.GBufferLightingBound("lighting", surface, program, Binding(1));
            var layer = b.LayerBound("selected", surface, RenderAuthoringSceneSelection.Exclude(2), program, Binding(.6f));
            input = b.CompositeOver("layer-composite", primary, RenderAuthoringSample.Depth(), layer.Color, RenderAuthoringSample.Depth(layer), .35f);
            AddGeometry(b, BuildScene().ToForwardScene().Meshes[0]);
        }
        var numeric = b.StorageBuffer("shadow-numeric", new(2, 2), lifetime: RenderAuthoringResourceLifetime.Retained); var compute = new ShaderGraphBuilder();
        var visibility = compute.ShadowVisibility(Map(compute, definition), compute.Constant(Vector3.Zero, ShaderSemantic.WorldPosition));
        compute.RegisterNative(new("shadowNumeric", ShaderValueType.Float4, ShaderSemantic.None, [new("value", ShaderValueType.Float)],
            invalidNative ? "float4(dot(value,value,value))" : "float4(value,value,value,1)", [ShaderStage.Compute], ["float32"]));
        b.Compute(ComputePass, compute.Build("commonShadowNumeric", compute.Call<ShaderFloat4>("shadowNumeric", null, ShaderValue.From(visibility))), numeric,
            samples: new Dictionary<string, RenderAuthoringSample> { ["sun"] = RenderAuthoringSample.Shadow(shadow) });
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var vis = g.ShadowVisibility(Map(g, definition), g.Input<ShaderFloat3>(RenderViewInputs.WorldPositionInput, ShaderSemantic.WorldPosition));
        var sky = g.SampleCube(g.TextureCube("sky"), g.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(.5f));
        var numericValue = g.Sample(g.StorageBuffer("numeric"), uv, g.Constant(0f));
        g.RegisterNative(new("shadowNumericRgb", ShaderValueType.Float3, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float4)], "value.rgb", [ShaderStage.Compute], ["float32"]));
        var color = g.Add(g.Scale(g.Rgb(g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), vis), g.Scale(g.Rgb(sky), g.Constant(.00001f)));
        color = g.Add(color, g.Scale(g.Call<ShaderFloat3>("shadowNumericRgb", null, ShaderValue.From(numericValue)), g.Constant(.1f)));
        var output = b.Shader(ColorPass, input, g.Build("commonShadowColor", g.Compose(color, g.Constant(1f))), samples: new Dictionary<string, RenderAuthoringSample>
            { ["sun"] = RenderAuthoringSample.Shadow(shadow), ["sky"] = RenderAuthoringSample.Cube(cube), ["numeric"] = RenderAuthoringSample.Buffer(numeric) });
        var history = b.History("shadow-history"); b.StoreHistory(history, output); return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", output)));
    }
    private static void AddGeometry(RenderAuthoringBuilder b, ForwardMesh mesh)
    {
        float[] packed = mesh.Vertices.SelectMany(v => new[] { v.Position.X, v.Position.Y, v.Position.Z, v.Normal.X, v.Normal.Y, v.Normal.Z, v.Uv.X, v.Uv.Y }).ToArray();
        int elements = packed.Length / 4; var vertices = b.StorageBuffer(GeometryPass, new(elements, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead, RenderAuthoringResourceLifetime.Retained);
        string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        string expression = "float4(" + string.Join(',', packed.Skip((elements - 1) * 4).Take(4).Select(F)) + ")";
        for (int i = elements - 2; i >= 0; i--) expression = "(uv.x<" + F((i + 1f) / elements) + "?float4(" + string.Join(',', packed.Skip(i * 4).Take(4).Select(F)) + "):" + expression + ")";
        var g = new ShaderGraphBuilder(); g.RegisterNative(new("genericCasterVertices", ShaderValueType.Float4, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)], expression, [ShaderStage.Compute], ["float32"]));
        b.Compute(GeometryPass, g.Build("commonCasterVertices", g.Call<ShaderFloat4>("genericCasterVertices", null, ShaderValue.From(g.Input<ShaderFloat2>("uv")))), vertices);
        var minimum = mesh.Vertices.Aggregate(new Vector3(float.MaxValue), (p, v) => Vector3.Min(p, v.Position)); var maximum = mesh.Vertices.Aggregate(new Vector3(float.MinValue), (p, v) => Vector3.Max(p, v.Position));
        b.GeometryVertices(mesh.Id, vertices, new(minimum, maximum));
    }
    public static RenderAuthoringPlan BuildArena()
    {
        var b = new RenderAuthoringBuilder(); var definition = Definition(false); var shadow = b.Shadow(definition); var cube = b.Cube("sky", WebGpuCubeRecipe.Asset());
        var buffers = new List<RenderAuthoringStorageBuffer>();
        for (int i = 0; i < 6; i++) { var output = b.StorageBuffer("input" + i, new(1, 1), lifetime: RenderAuthoringResourceLifetime.Retained); buffers.Add(output); var p = new ShaderGraphBuilder(); b.Compute("producer" + i, p.Build("shadowArenaInput" + i, p.Constant(new Vector4(i + 1))), output); }
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var visibility = g.ShadowVisibility(Map(g, definition), g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition));
        var sky = g.SampleCube(g.TextureCube("sky"), g.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(0f));
        g.RegisterNative(new("shadowArenaNumeric", ShaderValueType.Float4, ShaderSemantic.None, [new("sky", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("visibility", ShaderValueType.Float)], "sky*visibility", [ShaderStage.Compute], ["float32"]));
        var value = g.Call<ShaderFloat4>("shadowArenaNumeric", null, ShaderValue.From(sky), ShaderValue.From(visibility));
        var samples = new Dictionary<string, RenderAuthoringSample> { ["sun"] = RenderAuthoringSample.Shadow(shadow), ["sky"] = RenderAuthoringSample.Cube(cube) };
        for (int i = 0; i < buffers.Count; i++) { string name = "b" + i; value = g.Add(value, g.Sample(g.StorageBuffer(name), uv, g.Constant(0f))); samples.Add(name, RenderAuthoringSample.Buffer(buffers[i])); }
        var numeric = b.StorageBuffer("arena-output", new(2, 2), lifetime: RenderAuthoringResourceLifetime.Retained); b.Compute("shadow-arena", g.Build("commonShadowArena", value), numeric, samples: samples);
        var color = new ShaderGraphBuilder(); color.RegisterNative(new("shadowArenaColor", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float4)], "float4(value.rgb,1)", [ShaderStage.Compute], ["float32"]));
        var read = color.Sample(color.StorageBuffer("value"), color.Input<ShaderFloat2>("uv"), color.Constant(0f));
        var outputColor = b.Shader("arena-color", b.SceneColor, color.Build("commonShadowArenaColor", color.Call<ShaderFloat4>("shadowArenaColor", null, ShaderValue.From(read))), samples: new Dictionary<string, RenderAuthoringSample> { ["value"] = RenderAuthoringSample.Buffer(numeric) });
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", outputColor)));
    }
}

internal static class ShadowProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuShadowRecipe.Build(); var scene = WebGpuShadowRecipe.BuildScene(); var definition = plan.InspectShadows().Single().Definition;
        checks.Add(("shadow-owned-schema8-scene3-and-old-canonical-preserved", plan.JsonSchemaVersion == 8 && scene.JsonSchemaVersion == 3
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson && RenderSceneDocumentJson.Parse(scene.CanonicalJson).CanonicalJson == scene.CanonicalJson
            && WebGpuLightingRecipe.Build().Sha256 == "17a15032e21c6e30540924aa87b3653169f4709c7ea47fec00ea444ff56e43fa"));
        using var packet = JsonDocument.Parse(scene.ToWebGpuPacketJson(plan));
        checks.Add(("shadow-packet5-keeps-caster-mask-scene-and-cascade-selection", packet.RootElement.GetProperty("schemaVersion").GetInt32() == 5
            && packet.RootElement.GetProperty("scene").GetProperty("frame").GetProperty("shadow").GetProperty("sceneId").GetString() == WebGpuShadowRecipe.SceneId
            && packet.RootElement.GetProperty("scene").GetProperty("frame").GetProperty("shadow").GetProperty("selectionView").GetArrayLength() == 16
            && packet.RootElement.GetProperty("scene").GetProperty("frame").GetProperty("instances").EnumerateArray().Select(i => i.GetProperty("castShadow").GetBoolean()).SequenceEqual(scene.ToForwardScene().Instances.Select(i => i.CastShadow))));
        var wrong = RenderSceneDocument.FromScene(scene.ToForwardScene(), shadowEnabled: true, shadowSceneId: "foreign");
        checks.Add(("shadow-target-rejects-foreign-scene-and-windows-common-adapter", WebGpuRenderAuthoring.Check(plan).CanExecute && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute
            && wrong.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).Diagnostics.Any(d => d.Code == "AUTHORING_SHADOW_SCENE_ID")
            && Rejected(() => wrong.ToWebGpuPacketJson(plan), "AUTHORING_SHADOW_SCENE_ID") && RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_SHADOW_BACKEND_UNIMPLEMENTED")));
        checks.Add(("shadow-api-rejects-foreign-handle-capacity-and-static-reuse", Rejected(ForeignShadow, "AUTHORING_COLOR_OWNER") && Rejected(SecondShadow, "AUTHORING_SHADOW_CAPACITY") && Rejected(ReusedShadow, "AUTHORING_COMPUTE_REUSE_SHADOW")));
        var forged = JsonNode.Parse(plan.CanonicalJson)!; forged["shadows"]![0]!["resource"] = "foreign";
        var orphan = JsonNode.Parse(plan.CanonicalJson)!; orphan["shadowBindings"]![0]!["passId"] = "tone";
        checks.Add(("shadow-json-rejects-forged-producer-and-orphan-lighting-binding", Rejected(() => RenderAuthoringPlanJson.Parse(forged.ToJsonString()), "AUTHORING_PLAN_RESOURCE_MISMATCH")
            && Rejected(() => RenderAuthoringPlanJson.Parse(orphan.ToJsonString()), "GBUFFER_LIGHTING_SHADOWS")));
        var tooLarge = scene.ToForwardScene(); var instances = tooLarge.Instances.ToArray(); int caster = Array.FindIndex(instances, i => i.CastShadow);
        instances[caster] = instances[caster] with { World = Matrix4x4.CreateScale(float.MaxValue / 2) }; tooLarge = tooLarge with { Instances = instances };
        checks.Add(("shadow-caster-proof-rejects-overflow-envelope", Rejected(() => RenderAuthoringShadowGeometry.Validate(tooLarge, plan), "AUTHORING_SHADOW_CLIP_ENVELOPE")));
        string output = Save(directory, "shadow", plan, scene); var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement; var metadata = root.GetProperty("shadows").EnumerateArray().Single();
        checks.Add(("shadow-real-cook-r32-raster-vp64-and-384-byte-owned-cascade-data", metadata.GetProperty("arraySize").GetInt32() == 32 && metadata.GetProperty("mapCount").GetInt32() == 2
            && metadata.GetProperty("uniformBytes").EnumerateArray().Select(b => b.GetByte()).SequenceEqual(MaterialShaderAuthoring.ShadowMetadata(definition))
            && metadata.GetProperty("declarationCanonicalJson").GetString() == definition.ToJson() && metadata.GetProperty("contentSha256").GetString() == definition.ContentSha256
            && metadata.GetProperty("vertexArtifact").GetProperty("vertexAttributes").GetArrayLength() == 5
            && metadata.GetProperty("vertexArtifact").GetProperty("bindings").EnumerateArray().Single().GetProperty("minBindingSize").GetInt32() == 64
            && metadata.GetProperty("fragmentArtifact").GetProperty("fragmentOutputs").EnumerateArray().Single().GetProperty("format").GetString() == "float32"));
        var generic = root.GetProperty("passes").EnumerateArray().Where(p => p.GetProperty("id").GetString() is WebGpuShadowRecipe.ColorPass or WebGpuShadowRecipe.ComputePass).ToArray();
        checks.Add(("shadow-generic-v4-appends-metadata-and-reflects-one-core-array", generic.Length == 2 && generic.All(p => p.GetProperty("resourceLayout").GetProperty("abi").GetString() == WebGpuRenderResourceLayout.ShadowAbi
            && p.GetProperty("shadowUniformFloatCount").GetInt32() == 96 && p.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("wgslType").GetString() == "texture_2d_array<f32>"))));
        checks.Add(("shadow-primary-layer-share-producer-with-exact-ordinal-ubo-and-array", root.GetProperty("shadowBindings").GetArrayLength() == 2
            && root.GetProperty("shadowBindings").EnumerateArray().All(b => b.GetProperty("uniformByteCount").GetInt32() == 384 && b.GetProperty("binding").GetInt32() == 8 && b.GetProperty("uniformBinding").GetInt32() == 7)
            && root.GetProperty("passes").EnumerateArray().Where(p => p.GetProperty("kind").GetString() is "gbuffer-lighting" or "gbuffer-layer").All(p => p.GetProperty("artifact").GetProperty("sourceBindingAbi").GetString()!.EndsWith(":" + WebGpuShadowShader.ArrayAbi, StringComparison.Ordinal))));
        var single = WebGpuShadowRecipe.Build(cascades: false, deferred: false); var singleScene = WebGpuShadowRecipe.BuildScene(false);
        var singleReceipt = await WebGpuRenderAuthoring.CookAsync(single, cooker, Save(directory, "shadow-single", single, singleScene), materialSources: sources, postSources: postSources);
        using var singleManifest = JsonDocument.Parse(File.ReadAllBytes(singleReceipt.ManifestPath));
        checks.Add(("shadow-single-forward-generic-keeps-80-byte-contract", singleScene.Check(single, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute && singleManifest.RootElement.GetProperty("shadows")[0].GetProperty("uniformByteCount").GetInt32() == 80));
        var interpolated = WebGpuShadowRecipe.Build(filter: RenderShadowFilter.Interpolated); var interpolatedReceipt = await WebGpuRenderAuthoring.CookAsync(interpolated, cooker, Save(directory, "shadow-interpolated", interpolated, scene), materialSources: sources, postSources: postSources);
        using var filteredManifest = JsonDocument.Parse(File.ReadAllBytes(interpolatedReceipt.ManifestPath));
        var filteredPass = interpolated.InspectPasses().Single(p => p.Id == WebGpuShadowRecipe.ColorPass); var generatedFiltered = ColorShaderAuthoring.Generate(filteredPass.Program!);
        string sharedFiltered = ColorShaderAuthoring.Wrap(filteredPass.Program!, generatedFiltered);
        checks.Add(("shadow-interpolated-compares-before-bilinear-filter-without-sampler", sharedFiltered.Contains("Interpolate comparisons, never depth.", StringComparison.Ordinal)
            && filteredManifest.RootElement.GetProperty("passes").EnumerateArray().Where(p => p.GetProperty("id").GetString() is WebGpuShadowRecipe.ColorPass or WebGpuShadowRecipe.ComputePass)
                .All(p => p.GetProperty("artifact").GetProperty("requiredLimits").GetProperty("samplersPerStage").GetInt32() == 0) && WebGpuRenderAuthoring.Check(interpolated).CanExecute));
        var arenaPlan = WebGpuShadowRecipe.BuildArena(); var arena = await WebGpuRenderAuthoring.CookAsync(arenaPlan, cooker, Save(directory, "shadow-arena", arenaPlan, singleScene), materialSources: sources, postSources: postSources);
        var layout = WebGpuRenderResourceLayout.Create(arenaPlan.InspectPasses().Single(p => p.Id == "shadow-arena"));
        checks.Add(("shadow-v4-coexists-with-cube-and-six-read-buffer-arena", layout.LayoutAbi == WebGpuRenderResourceLayout.ShadowAbi && layout.HasCube && layout.ReadOnlyArenaResources.Length == 6 && layout.StorageBufferBindings == 4 && layout.UniqueSampleBindings == 3 && arena.Shaders.Length > 0));
        var changedPlan = WebGpuShadowRecipe.Build(shift: .25f); var changed = await WebGpuRenderAuthoring.CookAsync(changedPlan, cooker, Save(directory, "shadow-changed", changedPlan, scene), materialSources: sources, postSources: postSources);
        checks.Add(("shadow-data-change-and-warm-cook-start-no-compiler", changed.ManifestSha256 != receipt.ManifestSha256 && changed.Shaders.Select(s => s.CacheKey).SequenceEqual(receipt.Shaders.Select(s => s.CacheKey)) && changed.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool failed = false;
        try { await WebGpuRenderAuthoring.CookAsync(WebGpuShadowRecipe.Build(invalidNative: true), cooker, output, materialSources: sources, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER") { failed = true; File.WriteAllText(Path.Combine(output, "invalid-native-compiler.txt"), error.ToString()); }
        checks.Add(("shadow-compiler-failure-keeps-accepted-manifest", failed && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "shadow-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("shadow-identical-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256 && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }
    private static string Save(string directory, string name, RenderAuthoringPlan plan, RenderSceneDocument scene)
    {
        string output = Path.Combine(directory, name); Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true)); File.WriteAllText(Path.Combine(output, "scene.packet.json"), scene.ToWebGpuPacketJson(plan) + "\n", new UTF8Encoding(false, true)); return output;
    }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
    private static void ForeignShadow()
    {
        var shadow = new RenderAuthoringBuilder().Shadow(WebGpuShadowRecipe.Definition(false)); var b = new RenderAuthoringBuilder(); var g = new ShaderGraphBuilder();
        var vis = g.ShadowVisibility(g.ShadowMap2D("sun"), g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition));
        b.Shader("foreign", b.SceneColor, g.Build("foreignShadow", g.Scale(g.Constant(Vector4.One, ShaderSemantic.LinearColor), vis)), samples: new Dictionary<string, RenderAuthoringSample> { ["sun"] = RenderAuthoringSample.Shadow(shadow) });
    }
    private static void SecondShadow() { var b = new RenderAuthoringBuilder(); b.Shadow(WebGpuShadowRecipe.Definition(false)); b.Shadow(new RenderDirectionalShadow("second", WebGpuShadowRecipe.SceneId, WebGpuShadowRecipe.Sun(), WebGpuShadowRecipe.Definition(false).ViewProjection, 16)); }
    private static void ReusedShadow()
    {
        var b = new RenderAuthoringBuilder(); var shadow = b.Shadow(WebGpuShadowRecipe.Definition(false)); var g = new ShaderGraphBuilder(); var vis = g.ShadowVisibility(g.ShadowMap2D("sun"), g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition));
        b.Compute("reuse", g.Build("reuseShadow", g.Scale(g.Constant(Vector4.One), vis)), b.StorageBuffer("reuse", new(1, 1), lifetime: RenderAuthoringResourceLifetime.Retained), RenderAuthoringComputeUpdateMode.WhenInputsChange,
            samples: new Dictionary<string, RenderAuthoringSample> { ["sun"] = RenderAuthoringSample.Shadow(shadow) });
    }
}
