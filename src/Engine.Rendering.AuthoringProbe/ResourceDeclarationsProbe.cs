using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Showcase.CommonRendering;

namespace Engine.Rendering.AuthoringProbe;

internal static class ResourceDeclarationsProbe
{
    private static readonly List<(string Name, bool Passed)> checks = [];
    private static readonly List<ForwardNativeResources> teardowns = [];
    private static VulkanDeviceInfo? device;
    private static void Check(string name, bool ok) { checks.Add((name, ok)); if (!ok) throw new InvalidOperationException(name); }
    private static void Reject(string name, Action action, string code)
    { try { action(); } catch (RenderContractException e) { Check(name, e.Code == code); return; } Check(name, false); }
    private static bool Bits(float[] a, float[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static ShaderProgram ConstantProgram() { var g = new ShaderGraphBuilder(); return g.Build("constantData", g.Constant(Vector4.One)); }
    public static int Run(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        string? failure = null; int cooks = 0; bool gpu = options.TryGetValue("--shaders", out var shaders);
        try
        {
            if (options.ContainsKey("--packed-only"))
            {
                using var packedCooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                var packedJob = new RenderAuthoringJob(packedCooker); var packedDeclaration = Packed(); var lowered = packedJob.Build(packedDeclaration);
                Check("packed-focused-lowering", lowered.Succeeded);
                Check("packed-focused-legacy-save", ColorPipelineJson.Write(lowered.RequirePlan()) == ColorPipelineJson.Write(LegacyPacked(lowered.RequirePlan())));
                if (gpu) Gpu(shaders!, null!, null!, null!, lowered.RequirePlan(), packedJob, packedCooker, packedOnly: true);
                cooks = packedCooker.CookCount;
            }
            else
            {
            var declaration = ResourceRecipe.Build();
            File.WriteAllText(Path.Combine(output, "authoring-plan.json"), declaration.CanonicalJson, new UTF8Encoding(false));
            Check("schema2-roundtrip", declaration.JsonSchemaVersion == 2 && RenderAuthoringPlanJson.Parse(declaration.CanonicalJson).CanonicalJson == declaration.CanonicalJson);
            var schema1 = Recipe.Build();
            Check("schema1-byte-compatible", schema1.JsonSchemaVersion == 1 && schema1.CanonicalJson == File.ReadAllText(options["--schema1"]).TrimEnd('\r', '\n'));
            var owned = declaration.InspectHistories(); owned[0] = owned[0] with { InitialColor = Vector4.One };
            var roles = declaration.InspectPasses()[0].NumericHistoryInputUniforms; roles[0] = "foreign";
            Check("resource-inspection-owned", declaration.InspectHistories()[0].InitialColor == Vector4.Zero && declaration.InspectPasses()[0].NumericHistoryInputUniforms.SequenceEqual(new[] { "step" }));
            Check("geometry-history-closure", declaration.InspectGeometryPrepassIds().SequenceEqual(new[] { "counter", "vertices", "vertex-copy" }) && declaration.UsesGeometryHistory);
            Check("render-relative-ceiling", RenderAuthoringBufferExtent.RenderLevel(1).Resolve(41, 27) == (21, 14));
            Check("windows-resource-target", RenderTargetSupport.Check(declaration, "windows").CanExecute);
            var web = RenderTargetSupport.Check(declaration, "webgpu");
            Check("webgpu-explicit-resource-rejections", !web.CanExecute && web.Diagnostics.Any(d => d.Expected == "compute-geometry-history-v1") && web.Diagnostics.Any(d => d.Expected == "history-v1"));
            var malformed = JsonNode.Parse(declaration.CanonicalJson)!; malformed["unknown"] = 1;
            Reject("schema2-unknown-field", () => RenderAuthoringPlanJson.Parse(malformed.ToJsonString()), "AUTHORING_PLAN_JSON_FIELD");
            var b = new RenderAuthoringBuilder(); var foreign = new RenderAuthoringBuilder().StorageBuffer("foreign", new(2, 2));
            Reject("foreign-buffer-before-cook", () => b.Compute("foreign", ConstantProgram(), foreign), "AUTHORING_BUFFER_OWNER");
            var unwritten = b.StorageBuffer("unwritten", new(2, 2));
            Reject("unwritten-before-cook", () => b.Build(b.ToneMap("tone", b.SceneColor)), "AUTHORING_BUFFER_PRODUCER_REQUIRED");
            b.Compute("data", ConstantProgram(), unwritten);
            Reject("duplicate-buffer-writer", () => b.Compute("again", ConstantProgram(), unwritten), "AUTHORING_BUFFER_WRITER_DUPLICATE");
            var h = b.NumericHistory("extent", new RenderAuthoringBufferExtent(3, 2));
            Reject("history-extent-before-cook", () => b.StoreHistory(h, unwritten), "AUTHORING_HISTORY_EXTENT");
            var absent = new RenderAuthoringBuilder(); _ = absent.History("missing");
            Reject("history-store-required", () => absent.Build(absent.ToneMap("tone", absent.SceneColor)), "AUTHORING_HISTORY_STORE_REQUIRED");
            GeometryRejections();
            ResourceLimits();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var unknown = new RenderAuthoringBuilder(); unknown.RequireFeature("unknown-feature-v1", "pass:future");
            Check("resource-preflight-zero-cook", !job.Build(unknown.Build(unknown.ToneMap("tone", unknown.SceneColor))).Succeeded && cooker.CookCount == 0);
            var built = job.Build(declaration); Check("resource-lowering", built.Succeeded);
            var legacy = Legacy(declaration, built.RequirePlan());
            Check("legacy-resource-save-exact", ColorPipelineJson.Write(built.RequirePlan()) == ColorPipelineJson.Write(legacy));
            var packed = Packed(); var packedBuild = job.Build(packed); Check("packed-pair-reuse-lowering", packedBuild.Succeeded);
            Check("packed-pair-reuse-json-roundtrip", RenderAuthoringPlanJson.Parse(packed.CanonicalJson).CanonicalJson == packed.CanonicalJson);
            Check("legacy-packed-pair-save-exact", ColorPipelineJson.Write(packedBuild.RequirePlan()) == ColorPipelineJson.Write(LegacyPacked(packedBuild.RequirePlan())));
            var grid = Grid(); var gridBuild = job.Build(grid); Check("world-grid-lowering", gridBuild.Succeeded
                && gridBuild.RequirePlan().InspectGeometryInputs().Single().WorldGrid is { Width: 2, Height: 2, ObjectId: 101 });
            Check("world-grid-json-roundtrip", RenderAuthoringPlanJson.Parse(grid.CanonicalJson).CanonicalJson == grid.CanonicalJson);
            if (gpu) Gpu(shaders!, declaration, built.RequirePlan(), legacy, packedBuild.RequirePlan(), job, cooker);
            cooks = cooker.CookCount;
            }
        }
        catch (Exception e) { failure = e.ToString(); }
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
            writer.WriteBoolean("gpu", gpu); writer.WriteNumber("cookCount", cooks); writer.WriteNumber("processId", Environment.ProcessId);
            writer.WriteString("device", device?.Name); writer.WriteString("apiVersion", device?.ApiVersion);
            writer.WriteStartArray("checks"); foreach (var c in checks) { writer.WriteStartObject(); writer.WriteString("name", c.Name); writer.WriteBoolean("passed", c.Passed); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("teardowns"); foreach (var t in teardowns) { writer.WriteStartObject(); writer.WriteNumber("live", t.Live); writer.WriteNumber("allocationBytes", t.AllocationBytes); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return failure is null ? 0 : 1;
    }
    private static void GeometryRejections()
    {
        var b = new RenderAuthoringBuilder(); var vertices = b.StorageBuffer("vertices", new(8, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        b.Compute("vertices", ConstantProgram(), vertices, RenderAuthoringComputeUpdateMode.WhenInputsChange);
        b.GeometryVertices("plane", vertices, new(Vector3.Zero, Vector3.One));
        Reject("geometry-reuse-prepass-rejected", () => b.Build(b.ToneMap("tone", b.SceneColor)), "AUTHORING_GEOMETRY_PREPASS_UNSUPPORTED");
        var d = new RenderAuthoringBuilder(); var destination = d.StorageBuffer("vertices", new(8, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        var g = new ShaderGraphBuilder(); var sample = g.Sample(g.ColorBuffer("scene"), g.Input<ShaderFloat2>("uv"), g.Constant(0f));
        // Numeric output converts only by an explicitly authored Native function.
        g.RegisterNative(new("asNumeric", ShaderValueType.Float4, ShaderSemantic.None, [new("x", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "x", [ShaderStage.Compute], ["compute"]));
        d.Compute("vertices", g.Build("sceneVertices", g.Call<ShaderFloat4>("asNumeric", null, ShaderValue.From(sample))), destination,
            samples: new Dictionary<string, RenderAuthoringSample> { ["scene"] = RenderAuthoringSample.Color(d.SceneColor) });
        d.GeometryVertices("plane", destination, new(Vector3.Zero, Vector3.One));
        Reject("geometry-scene-cycle-rejected", () => d.Build(d.ToneMap("tone", d.SceneColor)), "AUTHORING_GEOMETRY_SCENE_DEPENDENCY");
    }
    private static void ResourceLimits()
    {
        var b = new RenderAuthoringBuilder(); var v = b.StorageBuffer("vertices", new(6, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        b.Compute("vertices", ConstantProgram(), v); b.GeometryVertices("plane", v, new(Vector3.Zero, Vector3.One)); b.StorageBudget(96);
        Reject("geometry-safe-stream-budget-before-cook", () => b.Build(b.ToneMap("tone", b.SceneColor)), "AUTHORING_BUFFER_BUDGET");
        var full = new RenderAuthoringBuilder(); var vertices = full.StorageBuffer("vertices", new(6, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        full.Compute("vertices", ConstantProgram(), vertices); full.GeometryVertices("plane", vertices, new(Vector3.Zero, Vector3.One));
        for (int i = 0; i < 64; i++) full.RequireFeature("tone-v1", "subject:" + i);
        Check("target-64-authored-plus-mesh-subject", RenderTargetSupport.Check(full.Build(full.ToneMap("tone", full.SceneColor)), "windows").CanExecute);
        var graph = new RenderAuthoringBuilder(); var gv = graph.StorageBuffer("vertices", new(6, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        graph.Compute("vertices", ConstantProgram(), gv); graph.GeometryVertices("plane", gv, new(Vector3.Zero, Vector3.One));
        var color = graph.SceneColor; for (int i = 0; i < 14; i++) color = graph.Bloom("bloom" + i, color);
        Reject("geometry-graph-budget-before-cook", () => graph.Build(graph.ToneMap("tone", color)), "AUTHORING_GRAPH_CAPACITY");
        var pair = new RenderAuthoringBuilder(); var destination = pair.StorageBuffer("destination", new(2, 2)); var g = new ShaderGraphBuilder();
        var program = g.BuildComputePair("paired", new("first", g.Constant(Vector4.One)), new("second", g.Constant(Vector4.Zero)));
        Reject("pair-output-alias-before-cook", () => pair.ComputePair("pair", program, new("first", destination), new("second", destination)), "AUTHORING_COMPUTE_PAIR_DESTINATIONS");
    }
    private static ColorPipelinePlan Legacy(RenderAuthoringPlan declaration, ColorPipelinePlan cooked)
    {
        var b = new ColorPipelineBuilder(); var h = b.NumericHistory("counter", new RenderBufferExtent(8, 1)); var counter = b.StorageBuffer("counter", new(8, 1));
        b.Compute("counter", cooked.ShaderPackage("user-counter"), counter, declaration.InspectPasses()[0].Uniforms,
            new Dictionary<string, ColorSampleBinding> { ["previous"] = ColorSampleBinding.NumericHistory(h) });
        b.NumericHistoryInput("user-counter", "step"); b.HistoryClock("user-counter", "time"); b.StoreHistory(h, counter);
        var source = b.StorageBuffer("vertex-source", new(8, 1)); var vertices = b.StorageBuffer("vertices", new(8, 1), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        b.Compute("vertices", cooked.ShaderPackage("user-vertices"), source, samples: new Dictionary<string, ColorSampleBinding> { ["state"] = ColorSampleBinding.Buffer(counter, TextureFilter.Nearest) });
        b.Copy("vertex-copy", source, vertices); b.GeometryVertices("plane", vertices, new(new(-.5f, -.5f, -.2f), new(.5f, .5f, .2f)));
        var trail = b.History("trail", initial: new(.1f, .2f, .3f, .4f)); b.HistoryResetScope(trail, RenderHistoryResetScope.View);
        var result = b.Shader("blend", b.SceneColor, cooked.ShaderPackage("user-blend"), samples: new Dictionary<string, ColorSampleBinding> { ["previous"] = ColorSampleBinding.History(trail, TextureFilter.Nearest) });
        b.StoreHistory(trail, result); return b.Build(b.ToneMap("tone", result));
    }
    private static RenderAuthoringPlan Packed()
    {
        var b = new RenderAuthoringBuilder(); var source = b.StorageBuffer("packed", RenderAuthoringBufferExtent.RenderLevel(1), format: RenderAuthoringBufferFormat.R32Float);
        var copy = b.StorageBuffer("copy", RenderAuthoringBufferExtent.RenderLevel(1), lifetime: RenderAuthoringResourceLifetime.FrameTransient, format: RenderAuthoringBufferFormat.R32Float);
        var sample = b.StorageBuffer("sample", RenderAuthoringBufferExtent.RenderLevel(1));
        var receipt = b.StorageBuffer("receipt", RenderAuthoringBufferExtent.RenderLevel(1), format: RenderAuthoringBufferFormat.R32Float);
        var g = new ShaderGraphBuilder(); b.Compute("packed", g.Build("packedValue", g.Uniform<ShaderFloat4>("value")), source, RenderAuthoringComputeUpdateMode.WhenInputsChange,
            new Dictionary<string, float[]> { ["value"] = [11, 12, 13, 14] }); b.Copy("packed-copy", source, copy);
        var s = new ShaderGraphBuilder(); b.Compute("sample", s.Build("packedSample", s.Sample(s.StorageBuffer("data"), s.Input<ShaderFloat2>("uv"), s.Constant(0f))), sample,
            samples: new Dictionary<string, RenderAuthoringSample> { ["data"] = RenderAuthoringSample.Buffer(copy, TextureFilter.Nearest) });
        b.Copy("retain-copy", copy, receipt);
        var first = b.StorageBuffer("first", new(3, 2)); var second = b.StorageBuffer("second", new(3, 2));
        var pair = new ShaderGraphBuilder(); b.ComputePair("pair", pair.BuildComputePair("pairValues", new("first", pair.Constant(Vector4.One)), new("second", pair.Constant(new Vector4(2)))),
            new("first", first), new("second", second), RenderAuthoringComputeUpdateMode.WhenInputsChange);
        return b.Build(b.ToneMap("tone", b.SceneColor));
    }
    private static ColorPipelinePlan LegacyPacked(ColorPipelinePlan cooked)
    {
        var b = new ColorPipelineBuilder(); var source = b.StorageBuffer("packed", RenderBufferExtent.RenderLevel(1), format: RenderBufferFormat.R32Float);
        var copy = b.StorageBuffer("copy", RenderBufferExtent.RenderLevel(1), lifetime: RenderResourceLifetime.FrameTransient, format: RenderBufferFormat.R32Float);
        var sample = b.StorageBuffer("sample", RenderBufferExtent.RenderLevel(1));
        var receipt = b.StorageBuffer("receipt", RenderBufferExtent.RenderLevel(1), format: RenderBufferFormat.R32Float);
        b.Compute("packed", cooked.ShaderPackage("user-packed"), source, RenderComputeUpdateMode.WhenInputsChange, new Dictionary<string, float[]> { ["value"] = [11, 12, 13, 14] });
        b.Copy("packed-copy", source, copy); b.Compute("sample", cooked.ShaderPackage("user-sample"), sample,
            samples: new Dictionary<string, ColorSampleBinding> { ["data"] = ColorSampleBinding.Buffer(copy, TextureFilter.Nearest) });
        b.Copy("retain-copy", copy, receipt);
        var first = b.StorageBuffer("first", new(3, 2)); var second = b.StorageBuffer("second", new(3, 2));
        b.ComputePair("pair", cooked.ShaderPackage("user-pair"), new("first", first), new("second", second), RenderComputeUpdateMode.WhenInputsChange);
        return b.Build(b.ToneMap("tone", b.SceneColor));
    }
    private static RenderAuthoringPlan Grid()
    {
        var b = new RenderAuthoringBuilder(); var vertices = b.StorageBuffer("grid", new(4, 2), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        b.Compute("grid", ConstantProgram(), vertices); b.GeometryVertices("plane", vertices, new(Vector3.Zero, Vector3.One));
        b.RequireWorldSpaceFixedGrid("plane", vertices, 2, 2, 101); return b.Build(b.ToneMap("tone", b.SceneColor));
    }
    private static void Gpu(string directory, RenderAuthoringPlan declaration, ColorPipelinePlan plan, ColorPipelinePlan legacy, ColorPipelinePlan packed, RenderAuthoringJob job, ShaderDevelopmentCooker cooker, bool packedOnly = false)
    {
        var paths = new ForwardShaderPaths(Path.Combine(directory, "forward.vert.spv"), Path.Combine(directory, "hdr.frag.spv"), Path.Combine(directory, "shadow.vert.spv"),
            Path.Combine(directory, "ui.vert.spv"), Path.Combine(directory, "ui.frag.spv"), Path.Combine(directory, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(directory, "effects.comp.spv")); var settings = new RenderPipelineSettings(40, 26, 40, 26);
        const string state = "resource-declarations-probe";
        var binding = new ForwardBinding("common-resources", new string('a', 64), state, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(state))), new string('b', 64), 0, 1, 1);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane", 0)).AddOpaqueMaterial("paint", new(.7f, .4f, .2f, 1), .3f, .5f)
            .AddInstance("fixture/plane", "plane", "paint", Matrix4x4.CreateTranslation(0, 0, .25f), 101, false)
            .AddCamera("view", ForwardCamera.Patch).BuildFrame(binding, "view", shadowEnabled: false).ToForwardFrameInput();
        if (!packedOnly)
        {
        using (var session = new PipelineDevelopmentSession(paths, settings, effects with { ColorPipeline = plan }))
        using (var control = new ForwardRenderer(paths, settings, effects with { ColorPipeline = legacy }))
        {
            device = session.DeviceInfo;
            for (int frame = 1; frame <= 3; frame++)
            {
                var actual = session.Capture(scene); var expected = control.CapturePipeline(scene);
                Check("gpu-pixels-exact-frame-" + frame, actual.ColorRgba.SequenceEqual(expected.ColorRgba));
                foreach (string id in new[] { "user-buffer-counter", "user-buffer-vertex-source", "user-buffer-vertices", "user-color-blend" })
                    Check("gpu-tensor-exact-" + id + "-" + frame, Bits(session.ReadPipelineTensor(id), control.ReadPipelineTensor(id)));
                Check("gpu-numeric-recurrence-" + frame, session.ReadPipelineTensor("user-buffer-counter").All(v => v == frame));
                Check("gpu-history-generation-" + frame, session.InspectColorHistory().All(h => h.Frames == frame && h.Generation == 1 && h.Valid)
                    && control.InspectColorHistory().All(h => h.Frames == frame && h.Generation == 1 && h.Valid));
                Check("gpu-history-values-exact-" + frame, new[] { "counter", "trail" }.All(id => Bits(session.ReadColorHistory(id), control.ReadColorHistory(id))));
            }
            long revision = session.Revision; var rejected = job.TryApply(session, revision, ResourceRecipe.Build(true), settings, effects, scene);
            Check("gpu-invalid-geometry-candidate-rejected", !rejected.Applied && rejected.Application is { CandidateTeardown.Live: 0, CandidateTeardown.AllocationBytes: 0 }
                && rejected.Diagnostics.Any(d => d.Code.StartsWith("RENDER_GEOMETRY_GPU_INVALID:", StringComparison.Ordinal) || d.Code == "COLOR_PASS_NONFINITE_RESULT"));
            if (rejected.Application?.CandidateTeardown is { } failed) teardowns.Add(failed);
            Check("gpu-failure-keeps-warm-history", session.Revision == revision && session.Capture(scene).ColorRgba.SequenceEqual(control.CapturePipeline(scene).ColorRgba)
                && Bits(session.ReadPipelineTensor("user-buffer-counter"), control.ReadPipelineTensor("user-buffer-counter")) && session.InspectColorHistory().All(h => h.Frames == 4 && h.Generation == 1));
            session.Draw(scene); Check("gpu-normal-no-image-transfer", session.LastReadbackObservation()?.HostMappedBytes == 0);
            control.SetColorUniforms("user-counter", new Dictionary<string, float[]> { ["step"] = [2, 2, 2, 2], ["time"] = [1] }); control.CapturePipeline(scene);
            Check("gpu-numeric-input-preserves-state", control.ReadPipelineTensor("user-buffer-counter").All(v => v == 6)
                && control.InspectColorHistory().Single(h => h.Id == "counter") is { Generation: 1, Frames: 5 });
            session.Dispose(); control.Dispose(); teardowns.Add(session.Resources()); teardowns.Add(control.Resources());
        }
        }
        using (var renderer = new ForwardRenderer(paths, settings, effects with { ColorPipeline = packed }))
        {
            device = renderer.DeviceInfo;
            for (int frame = 0; frame < 2; frame++)
            {
                _ = renderer.CapturePipeline(scene); var source = renderer.ReadPipelineTensor("user-buffer-packed"); var copy = renderer.ReadPipelineTensor("user-buffer-receipt"); var sample = renderer.ReadPipelineTensor("user-buffer-sample");
                Check("gpu-packed-copy-exact-" + frame, source.Length == 20 * 13 && source.All(v => v == 11) && Bits(source, copy));
                Check("gpu-packed-missing-channels-zero-" + frame, sample.Length == source.Length * 4 && sample.Select((v, i) => v == (i % 4 == 0 ? 11 : 0)).All(v => v));
                Check("gpu-paired-output-" + frame, renderer.ReadPipelineTensor("user-buffer-first").All(v => v == 1) && renderer.ReadPipelineTensor("user-buffer-second").All(v => v == 2));
            }
            Reject("gpu-transient-readback-rejected", () => renderer.ReadPipelineTensor("user-buffer-copy"), "PIPELINE_RESOURCE_TRANSIENT: user-buffer-copy");
            Check("gpu-reuse-two-frames", renderer.InspectComputeReuse().Where(r => r.UpdateMode == RenderComputeUpdateMode.WhenInputsChange).All(r => r.Executions == 1 && r.Reuses == 1));
            renderer.SetColorUniforms("user-packed", new Dictionary<string, float[]> { ["value"] = [21, 22, 23, 24] }); renderer.CapturePipeline(scene);
            Check("gpu-reuse-input-change", renderer.ReadPipelineTensor("user-buffer-receipt").All(v => v == 21) && renderer.InspectComputeReuse().Single(r => r.PassId == "user-packed").Executions == 2);
            renderer.Dispose(); teardowns.Add(renderer.Resources());
        }
        Check("gpu-all-resources-reclaimed", teardowns.Count == (packedOnly ? 1 : 4) && teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0));
    }
}
