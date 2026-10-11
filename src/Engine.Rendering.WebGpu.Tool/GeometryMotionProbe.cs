using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Public fixed indexed-grid deformation with previous successful vertices, same-view UV and a rigid neighbour.</summary>
public static class WebGpuGeometryMotionRecipe
{
    public const int Width = 3, Height = 3;
    public const uint ObjectId = 7;
    public const string MeshId = "deformed-grid", ProducerPass = "geometry-vertices", MotionPass = "geometry-motion", ResolvePass = "geometry-resolve";
    public const string ClockUniform = "time", RejectUniform = "rejectFrame", ViewHistory = "geometry-view";

    public static RenderAuthoringPlan Build()
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var vertices = b.StorageBuffer(ProducerPass, new(Width * 2, Height), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        var producer = new ShaderGraphBuilder();
        producer.RegisterNative(new("fixedGridVertex", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("time", ShaderValueType.Float)],
            "frac(floor(uv.x*6.0)*.5)==0.0?float4(floor(floor(uv.x*6.0)/2.0)*.65-.65,floor(uv.y*3.0)*.5-.5,.3+.04*time*sin(floor(floor(uv.x*6.0)/2.0)*1.5707963),0):float4(0,1,floor(floor(uv.x*6.0)/2.0)*.5,floor(uv.y*3.0)*.5)",
            [ShaderStage.Compute], ["float32"]));
        b.Compute(ProducerPass, producer.Build("commonGridVertices", producer.Call<ShaderFloat4>("fixedGridVertex", null,
            ShaderValue.From(producer.Input<ShaderFloat2>("uv")), ShaderValue.From(producer.Uniform<ShaderFloat>(ClockUniform)))), vertices,
            uniforms: new Dictionary<string, float[]> { [ClockUniform] = [0] });
        b.HistoryClock(ProducerPass, ClockUniform); b.GeometryVertices(MeshId, vertices, new(new(-.8f, -.6f, .2f), new(.8f, .6f, .5f)));
        b.MaterialProgram("gridSurface", Material());
        var light = new ShaderGraphBuilder(); var pixel = light.CurrentPixel(light.GBufferSurface());
        var radiance = light.Scale(light.Add(light.Rgb(pixel.Surface.BaseColor), pixel.Surface.Emission), light.Uniform<ShaderFloat>("gain"));
        var lighting = b.GBufferLighting("lighting", surface, light.Build("commonGridLighting", light.Compose(radiance, light.Constant(1f))),
            new Dictionary<string, float[]> { ["gain"] = [1] });
        var correspondence = RenderAuthoringGeometryMotion.Build(b, surface, MeshId, MotionPass, vertices, Width, Height, ObjectId, RenderAuthoringResourceLifetime.FrameTransient);
        var history = b.History(ViewHistory); b.HistoryResetScope(history, RenderAuthoringHistoryResetScope.View);
        var resolve = new ShaderGraphBuilder(); var samples = new Dictionary<string, RenderAuthoringSample>();
        var motion = RenderAuthoringMotionBufferShader.Sample(resolve, correspondence.Motion, resolve.Input<ShaderFloat2>("uv"), samples);
        var previous = resolve.Sample(resolve.ColorBuffer("previousColor"), motion.PreviousUv, resolve.Constant(0f));
        samples.Add("previousColor", RenderAuthoringSample.History(history, TextureFilter.Nearest));
        resolve.RegisterNative(new("commonGridResolve", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("previous", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("valid", ShaderValueType.Bool), new("rejectFrame", ShaderValueType.Float)],
            "rejectFrame>0?float4(asfloat(2143289344)):(valid?float4(lerp(color.rgb,previous.rgb,.25),1):color)", [ShaderStage.Compute], ["float32"]));
        var resolved = b.Shader(ResolvePass, lighting, resolve.Build("commonGridResolvePass", resolve.Call<ShaderFloat4>("commonGridResolve", null,
            ShaderValue.From(resolve.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), ShaderValue.From(previous), ShaderValue.From(motion.Valid), ShaderValue.From(resolve.Uniform<ShaderFloat>(RejectUniform)))),
            uniforms: new Dictionary<string, float[]> { [RejectUniform] = [0] }, samples: samples);
        b.HistoryClock(ResolvePass, RejectUniform); b.StoreHistory(history, resolved);
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", resolved)));
    }

    public static RenderSceneDocument BuildScene()
    {
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++)
        { var uv = new Vector2((float)x / (Width - 1), (float)y / (Height - 1)); vertices.Add(new(new(uv.X * 1.3f - .65f, uv.Y - .5f, .3f), Vector3.UnitZ, uv)); }
        for (int y = 0; y < Height - 1; y++) for (int x = 0; x < Width - 1; x++)
        { uint a = (uint)(y * Width + x), z = a + Width; indices.AddRange([a, z, a + 1, a + 1, z, z + 1]); }
        var mesh = new ForwardMesh(MeshId, vertices.ToArray(), indices.ToArray(), new string('0', 64), "WebGpuGeometryMotionRecipe");
        var material = new ForwardMaterial("plain", new(.55f, .7f, .8f, 1), .2f, .45f, [255, 255, 255, 255], new string('0', 64), "WebGpuGeometryMotionRecipe");
        var named = material with { Id = "authored", ProgramBinding = new MaterialProgramBinding("gridSurface", new Dictionary<string, float[]> { ["appearance"] = [.1f] }) };
        var scene = new ForwardScene([mesh, ForwardGeometry.Quad("rigid-neighbour", 0)], [material, named],
            [new(ObjectId, 0, 1, Matrix4x4.Identity, false, "fixed-grid") { MotionIdentity = "fixed-grid:1" },
             new(0x12345678, 1, 0, Matrix4x4.CreateScale(.25f) * Matrix4x4.CreateTranslation(.7f, .3f, .4f), false, "rigid-neighbour") { MotionIdentity = "rigid-neighbour:1" }],
            ForwardCamera.Patch with { LightIntensity = 0, Ambient = 1, Exposure = 1 });
        return RenderSceneDocument.FromScene(scene);
    }
    public static ForwardBinding Binding(RenderAuthoringPlan plan, int tick = 0)
    {
        const string state = "common-geometry-motion";
        string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        return new(state, plan.Sha256, state, Hash(state), Hash("common-fixed-grid-assets-v1"), tick, 1, 1);
    }
    private static ShaderProgram Material()
    {
        var g = new ShaderGraphBuilder();
        return g.BuildSurface("commonGridSurface", new(g.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor), g.Constant(.2f), g.Constant(.45f),
            g.Scale(g.Constant(new Vector3(.1f, .05f, .02f), ShaderSemantic.LinearColor), g.Uniform<ShaderFloat>("appearance")), g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)));
    }
}

internal static class GeometryMotionProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, WebGpuPostShaderSources postSources)
    {
        var checks = new List<(string, bool)>(); var plan = WebGpuGeometryMotionRecipe.Build(); var scene = WebGpuGeometryMotionRecipe.BuildScene();
        var pass = plan.InspectPasses().Single(p => p.Id == WebGpuGeometryMotionRecipe.MotionPass); var grid = plan.InspectGeometryInputs().Single().WorldGrid!;
        checks.Add(("geometry-motion-public-fixedgrid-schema4-and-exact-roundtrip", plan.UsesMotion && grid.Width == 3 && grid.Height == 3 && grid.ObjectId == 7
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson && scene.Check(plan, "webgpu", WebGpuRenderAuthoring.Profile).CanExecute));
        var target = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("geometry-motion-target-keeps-physical-budget-and-new-windows-adapter-rejection", target.CanExecute
            && target.StorageBufferBudgets.Single(p => p.PassId == WebGpuGeometryMotionRecipe.MotionPass).DeclaredBindings == 6
            && RenderTargetSupport.Check(plan, "windows").Diagnostics.Any(d => d.Code == "TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED")
            && WebGpuRenderAuthoring.Check(MissingMotionPlan()).Diagnostics.Any(d => d.Code == "TARGET_WEBGPU_WORLD_GRID_CONTRACT_REQUIRED")));
        var previous = plan.InspectHistories().Single(h => h.ColorSpace == ShaderSemantic.None);
        checks.Add(("geometry-motion-numeric-vertex-history-and-view-color-history-have-separate-reset-scope", previous.Extent == new RenderAuthoringBufferExtent(6, 3)
            && previous.ResetScope == RenderAuthoringHistoryResetScope.Shared && previous.SourceResourceId == "user-buffer-geometry-vertices"
            && plan.InspectHistories().Single(h => h.ColorSpace == ShaderSemantic.LinearColor).ResetScope == RenderAuthoringHistoryResetScope.View
            && plan.InspectPasses().Single(p => p.Id == WebGpuGeometryMotionRecipe.ProducerPass).HistoryClockUniforms.SequenceEqual(new[] { "time" })
            && plan.InspectBuffers().Single(b => b.ResourceId == pass.Output).Lifetime == RenderAuthoringResourceLifetime.FrameTransient));
        var owned = scene.ToForwardScene();
        var changedUv = owned.Meshes.ToArray(); var vertices = changedUv[0].Vertices.ToArray(); vertices[0].Uv = new(.25f, 0); changedUv[0] = changedUv[0] with { Vertices = vertices };
        var changedIndices = owned.Meshes.ToArray(); var indices = changedIndices[0].Indices.ToArray(); (indices[0], indices[1]) = (indices[1], indices[0]); changedIndices[0] = changedIndices[0] with { Indices = indices };
        var moved = owned.Instances.ToArray(); moved[0] = moved[0] with { World = Matrix4x4.CreateTranslation(.1f, 0, 0) };
        checks.Add(("geometry-motion-scene-rejects-uv-topology-and-nonidentity-world-before-export", Has(owned with { Meshes = changedUv }, "GEOMETRY_WORLD_GRID_UV")
            && Has(owned with { Meshes = changedIndices }, "GEOMETRY_WORLD_GRID_TOPOLOGY") && Has(owned with { Instances = moved }, "GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE")
            && Rejected(() => RenderSceneDocument.FromScene(owned with { Meshes = changedUv }).ToWebGpuPacketJson(plan, WebGpuGeometryMotionRecipe.Binding(plan)), "GEOMETRY_WORLD_GRID_UV")));
        var mismatch = owned.Instances.ToArray(); mismatch[0] = mismatch[0] with { ObjectId = 8 };
        var reused = owned.Instances.Append(owned.Instances[0] with { ObjectId = 9, SourceEntityId = "extra-grid", MotionIdentity = "extra-grid:1" }).ToArray();
        checks.Add(("geometry-motion-scene-rejects-objectid-mismatch-and-shared-mesh-instance", Has(owned with { Instances = mismatch }, "GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE")
            && Has(owned with { Instances = reused }, "GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE")));
        checks.Add(("geometry-motion-helper-keeps-owner-fullprecision-and-retained-input-guards", Rejected(ForeignOwner, "AUTHORING_GBUFFER_OWNER")
            && Rejected(MissingUv, "GEOMETRY_MOTION_FULL_PRECISION_UV") && Rejected(WrongExtent, "AUTHORING_GEOMETRY_WORLD_GRID_LAYOUT")
            && Rejected(() => RenderAuthoringGeometryMotion.InterpolatePrevious(owned.Meshes[0].Vertices, 3, 3, new(-.1f, .5f)), "GEOMETRY_MOTION_REFERENCE_INPUT")));
        var triangle = new[] { new ForwardVertex(new(0, 0, 0), Vector3.UnitZ, Vector2.Zero), new ForwardVertex(new(2, 0, 0), Vector3.UnitZ, Vector2.UnitX),
            new ForwardVertex(new(0, 2, 0), Vector3.UnitZ, Vector2.UnitY), new ForwardVertex(new(2, 2, 4), Vector3.UnitZ, Vector2.One) };
        checks.Add(("geometry-motion-barycentric-oracle-keeps-diagonal-and-three-prior-vertices", RenderAuthoringGeometryMotion.InterpolatePrevious(triangle, 2, 2, new(.25f, .25f)) == new Vector3(.5f, .5f, 0)
            && RenderAuthoringGeometryMotion.InterpolatePrevious(triangle, 2, 2, new(.75f, .75f)) == new Vector3(1.5f, 1.5f, 2)
            && RenderAuthoringGeometryMotion.InterpolatePrevious(triangle, 2, 2, Vector2.One) == triangle[3].Position));

        string output = Path.Combine(directory, "geometry-motion"); Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "scene.json"), scene.CanonicalJson + "\n", new UTF8Encoding(false, true));
        string packet = scene.ToWebGpuPacketJson(plan, WebGpuGeometryMotionRecipe.Binding(plan)); File.WriteAllText(Path.Combine(output, "scene.packet.json"), packet + "\n", new UTF8Encoding(false, true));
        using var packetDocument = JsonDocument.Parse(packet);
        checks.Add(("geometry-motion-packet4-keeps-render-binding-and-instance-incarnations", packetDocument.RootElement.GetProperty("schemaVersion").GetInt32() == 4
            && packetDocument.RootElement.GetProperty("scene").GetProperty("frame").GetProperty("instances").EnumerateArray().All(i => i.GetProperty("motionIdentity").GetString() is { Length: > 0 })));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources, postSources: postSources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath)); var root = manifest.RootElement;
        var metadata = root.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == WebGpuGeometryMotionRecipe.MotionPass);
        checks.Add(("geometry-motion-cook-connects-uv-prior-vertices-motion-table-and-depth", metadata.GetProperty("samples").EnumerateArray().Select(s => s.GetProperty("kind").GetString()).SequenceEqual(new[] { "surfaceUvBuffer", "storageBuffer", "motion2D" })
            && metadata.GetProperty("requiresDepth").GetBoolean() && metadata.GetProperty("motionTableBinding").GetInt32() == 8
            && metadata.GetProperty("artifact").GetProperty("requiredLimits").GetProperty("storageBuffersPerStage").GetInt32() <= 6
            && root.GetProperty("geometryPrepassIds").EnumerateArray().Select(p => p.GetString()).SequenceEqual(new[] { WebGpuGeometryMotionRecipe.ProducerPass })));
        string accepted = File.ReadAllText(receipt.ManifestPath); bool invalid = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, materialSources: sources with { ForwardSource = sources.ForwardSource + "\nfloat invalidGeometryMotion=unknownGeometryMotionCompilerFunction(1);\n" }, postSources: postSources); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER") { invalid = true; File.WriteAllText(Path.Combine(output, "invalid-source-compiler.txt"), error.ToString()); }
        checks.Add(("geometry-motion-compiler-rejection-preserves-accepted-manifest", invalid && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "geometry-motion-warm"), materialSources: sources, postSources: postSources);
        checks.Add(("geometry-motion-warm-cook-starts-no-compiler", warm.ManifestSha256 == receipt.ManifestSha256 && warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
        bool Has(ForwardScene candidate, string code) => RenderSceneDocument.Check(candidate, plan, "webgpu", WebGpuRenderAuthoring.Profile).Diagnostics.Any(d => d.Code == code);
    }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) when (error.Code == code) { return true; } }
    private static void ForeignOwner()
    {
        var b = new RenderAuthoringBuilder(); var surface = new RenderAuthoringBuilder().GBuffer("foreign", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        RenderAuthoringGeometryMotion.Build(b, surface, "mesh", "motion", b.StorageBuffer("vertices", new(4, 2)), 2, 2, 1);
    }
    private static void MissingUv()
    { var b = new RenderAuthoringBuilder(); RenderAuthoringGeometryMotion.Build(b, b.GBuffer("plain", RenderGBufferLayout.StandardHalf), "mesh", "motion", b.StorageBuffer("vertices", new(4, 2)), 2, 2, 1); }
    private static void WrongExtent()
    { var b = new RenderAuthoringBuilder(); RenderAuthoringGeometryMotion.Build(b, b.GBuffer("surface", RenderGBufferLayout.StandardHalfWithSurfaceUv), "mesh", "motion", b.StorageBuffer("vertices", new(5, 2)), 2, 2, 1); }
    private static RenderAuthoringPlan MissingMotionPlan()
    {
        var b = new RenderAuthoringBuilder(); var surface = b.GBuffer("surface", RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var vertices = b.StorageBuffer("vertices", new(4, 2), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        var g = new ShaderGraphBuilder(); b.Compute("vertices", g.Build("constantVertices", g.Constant(Vector4.Zero)), vertices);
        b.GeometryVertices("mesh", vertices, new(Vector3.Zero, Vector3.One)); b.RequireWorldSpaceFixedGrid("mesh", vertices, 2, 2, 1);
        var light = new ShaderGraphBuilder(); var pixel = light.CurrentPixel(light.GBufferSurface());
        var color = b.GBufferLighting("lighting", surface, light.Build("surfaceLighting", pixel.Surface.BaseColor));
        return b.Build(b.ToneMap("tone", color));
    }
}
