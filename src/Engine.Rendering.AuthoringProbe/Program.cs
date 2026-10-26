using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.AuthoringProbe;

internal static class Program
{
    private static readonly List<(string Name, bool Passed)> checks = [];
    private static void Check(string name, bool condition)
    { checks.Add((name, condition)); if (!condition) throw new InvalidOperationException(name); }
    private static void Reject(string name, Action action, string code)
    {
        try { action(); } catch (RenderContractException error) { Check(name, error.Code == code); return; }
        Check(name, false);
    }
    private static int Main(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2) options.Add(args[i], args[i + 1]);
        if (options.ContainsKey("--view-material")) return WindowsViewMaterialProbe.Run(options);
        if (options.ContainsKey("--motion-history")) return WindowsMotionHistoryProbe.Run(options);
        if (options.ContainsKey("--motion")) return WindowsMotionProbe.Run(options);
        if (options.ContainsKey("--scene")) return WindowsSceneProbe.Run(options);
        if (options.ContainsKey("--resources")) return ResourceDeclarationsProbe.Run(options);
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        string? failure = null; int cookCount = 0; bool gpu = options.ContainsKey("--shaders");
        var teardowns = new List<ForwardNativeResources>();
        try
        {
            var plan = Showcase.CommonRendering.Recipe.Build();
            File.WriteAllText(Path.Combine(output, "authoring-plan.json"), plan.CanonicalJson, new UTF8Encoding(false));
            Check("neutral-roundtrip", RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson);
            var inspected = plan.InspectPasses(); inspected[0].Uniforms["gain"][0] = 12;
            Check("neutral-inspection-owned", plan.InspectPasses()[0].Uniforms["gain"][0] == .8f);
            var foreign = new RenderAuthoringBuilder();
            Reject("foreign-color", () => foreign.ToneMap("tone", new RenderAuthoringBuilder().SceneColor), "AUTHORING_COLOR_OWNER");
            var malformed = JsonNode.Parse(plan.CanonicalJson)!; malformed["passes"]![0]!["input"] = "missing";
            Reject("undefined-resource", () => RenderAuthoringPlanJson.Parse(malformed.ToJsonString()), "AUTHORING_PLAN_RESOURCE_UNDEFINED");
            foreach (string target in new[] { "windows", "steam-windows", "webgpu", "android", "unknown" })
            {
                var report = RenderTargetSupport.Check(plan, target);
                File.WriteAllText(Path.Combine(output, target + "-check.json"), RenderTargetSupportJson.Write(report));
                Check("target-" + target, report.CanExecute == (target is "windows" or "steam-windows"));
                if (target == "webgpu") Check("webgpu-pass-context", report.Diagnostics.Any(d => d.Code == "TARGET_FEATURE_UNSUPPORTED" && d.Subject?.Contains("gain", StringComparison.Ordinal) == true));
                if (target == "android") Check("android-runtime-distinct", report.CompilerImplemented && report.ShaderCompileCompatible && !report.RuntimeImplemented);
            }
            var limit = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("temporal", "compute", ["numeric-compute-v1"], StorageBufferBindings: 9)]), "webgpu");
            Check("webgpu-nine-buffer-rejected", !limit.ShaderCompileCompatible && limit.Diagnostics.Any(d => d.Code == "TARGET_STORAGE_BUFFER_LIMIT" && d.Actual == "9"));
            var unknownPass = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("spoof", "unknown", [])]), "windows");
            Check("unknown-pass-rejected", !unknownPass.CanExecute);
            var native = new ShaderGraphBuilder();
            native.RegisterNative(new("fragmentOnly", ShaderValueType.Float4, ShaderSemantic.LinearColor, [], "float4(1,1,1,1)",
                [ShaderStage.Compute], ["fragment"]) { Source = new("recipe.cs", 7, 2, "fragmentOnly") });
            var incompatible = native.Build("nativeCapability", native.Call<ShaderFloat4>("fragmentOnly"));
            var nativeCheck = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("native", "shader", [], incompatible)]), "windows");
            Check("native-capability-availability", !nativeCheck.ShaderCompileCompatible && nativeCheck.Diagnostics.Any(d =>
                d.Code == "TARGET_SHADER_CAPABILITY_UNAVAILABLE" && d.Expected == "fragment" && d.Source?.Line == 7));
            var nativeGenerated = ColorShaderAuthoring.Generate(incompatible);
            Check("native-generator-rejection", !nativeGenerated.Success && nativeGenerated.Diagnostics.Any(d => d.Code == "SHADER_CAPABILITY_REQUIRED"));
            var fog = new RenderAuthoringBuilder();
            var fogColor = fog.Shader("fog", fog.SceneColor, ColorShaderAuthoring.DistanceFog(), new Dictionary<string, float[]>
                { ["density"] = [.1f], ["fogColor"] = [.3f, .4f, .5f, 1] });
            var fogCheck = RenderTargetSupport.Check(fog.Build(fog.ToneMap("tone", fogColor)), "webgpu");
            Check("implicit-depth-requirement", fogCheck.Diagnostics.Any(d => d.Code == "TARGET_FEATURE_UNSUPPORTED" && d.Expected == "depth-sampling-v1" && d.Subject == "pass:fog"));
            var browser = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("forward", "forward", []), new("tone", "tone", [])],
                ExecutionProfile: RenderTargetSupport.GravityGateWebGpuProfile), "webgpu");
            Check("specific-browser-profile", browser.CanExecute && browser.ExecutionProfile == RenderTargetSupport.GravityGateWebGpuProfile);
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var bad = new RenderAuthoringBuilder(); bad.RequireFeature("unimplemented-feature-v1", "pass:future");
            var rejected = new RenderAuthoringJob(cooker).Build(bad.Build(bad.ToneMap("tone", bad.SceneColor)));
            Check("unsupported-before-cook", !rejected.Succeeded && rejected.Plan is null && cooker.CookCount == 0);
            var lowered = new RenderAuthoringJob(cooker).Build(plan);
            Check("windows-lowering", lowered.Succeeded && lowered.RequirePlan().Inspect().Select(p => p.Kind).SequenceEqual(new[] { "shader", "tone" }));
            var manual = new ColorPipelineBuilder();
            var gain = manual.Shader("gain", manual.SceneColor, lowered.RequirePlan().ShaderPackage("user-gain"), new Dictionary<string, float[]> { ["gain"] = [.8f] });
            var legacy = manual.Build(manual.ToneMap("tone", gain));
            Check("legacy-exact-save", ColorPipelineJson.Write(lowered.RequirePlan()) == ColorPipelineJson.Write(legacy));
            Check("legacy-target-bridge", lowered.RequirePlan().CheckTarget("windows").CanExecute && !lowered.RequirePlan().CheckTarget("webgpu").CanExecute);
            var numeric = new ShaderGraphBuilder();
            var numericProgram = numeric.Build("geometryData", numeric.Constant(Vector4.Zero));
            var geometry = new ColorPipelineBuilder();
            var vertices = geometry.StorageBuffer("vertices", new RenderBufferExtent(6, 1), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
            geometry.Compute("vertices", cooker.Cook(numericProgram, RenderShaderKind.Compute).Package, vertices);
            string meshId = new('m', 128);
            geometry.GeometryVertices(meshId, vertices, new RenderGeometryBounds(Vector3.Zero, Vector3.One));
            var geometryPlan = geometry.Build(geometry.ToneMap("display", geometry.SceneColor));
            var geometryRequest = geometryPlan.TargetCheckRequest();
            Check("legacy-long-mesh-context", geometryRequest.Passes.All(p => p.Id.Length <= 128)
                && geometryRequest.RequiredFeatures.Any(f => f.Subject == "mesh:" + meshId)
                && RenderTargetSupport.Check(geometryRequest, "windows").CanExecute);
            cookCount = cooker.CookCount;
            if (gpu) Gpu(options["--shaders"], plan, lowered.RequirePlan(), legacy, cooker, teardowns, output);
        }
        catch (Exception error) { failure = error.ToString(); }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
            writer.WriteNumber("processId", Environment.ProcessId); writer.WriteBoolean("gpu", gpu); writer.WriteNumber("cookCount", cookCount);
            writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("teardowns"); foreach (var teardown in teardowns) { writer.WriteStartObject(); writer.WriteNumber("live", teardown.Live); writer.WriteNumber("allocationBytes", teardown.AllocationBytes); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray());
        Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return failure is null ? 0 : 1;
    }
    private static void Gpu(string directory, RenderAuthoringPlan declaration, ColorPipelinePlan plan, ColorPipelinePlan legacy, ShaderDevelopmentCooker cooker,
        List<ForwardNativeResources> teardowns, string output)
    {
        var paths = new ForwardShaderPaths(Path.Combine(directory, "forward.vert.spv"), Path.Combine(directory, "hdr.frag.spv"),
            Path.Combine(directory, "shadow.vert.spv"), Path.Combine(directory, "ui.vert.spv"), Path.Combine(directory, "ui.frag.spv"), Path.Combine(directory, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(directory, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(40, 26, 40, 26);
        const string state = "common-authoring-probe";
        var binding = new ForwardBinding("common-authoring", new string('a', 64), state,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(state))), new string('b', 64), 0, 1, 1);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane", 0)).AddOpaqueMaterial("paint", new(.7f, .4f, .2f, 1), .3f, .5f)
            .AddInstance("fixture/plane", "plane", "paint", Matrix4x4.CreateScale(1.4f, 1.4f, 1) * Matrix4x4.CreateTranslation(0, 0, .25f), 101, false)
            .AddCamera("view", ForwardCamera.Patch).BuildFrame(binding, "view", shadowEnabled: false).ToForwardFrameInput();
        byte[] baseline;
        using (var renderer = new ForwardRenderer(paths, settings, effects with { ColorPipeline = legacy }))
        { baseline = renderer.CapturePipeline(scene).ColorRgba; renderer.Dispose(); teardowns.Add(renderer.Resources()); }
        using (var renderer = new PipelineDevelopmentSession(paths, settings, effects with { ColorPipeline = plan }))
        {
            var capture = renderer.Capture(scene); Check("gpu-legacy-pixels-exact", capture.ColorRgba.SequenceEqual(baseline));
            Check("gpu-authored-pass-executed", capture.Graph.Passes.Any(p => p.Id == "user-gain"));
            File.WriteAllBytes(Path.Combine(output, "capture.rgba"), capture.ColorRgba);
            var job = new RenderAuthoringJob(cooker);
            int before = cooker.CookCount; long revision = renderer.Revision;
            var bad = new RenderAuthoringBuilder(); bad.RequireFeature("unimplemented-feature-v1", "pass:future");
            var rejected = job.TryApply(renderer, revision, bad.Build(bad.ToneMap("tone", bad.SceneColor)), settings, effects, scene);
            var after = renderer.Capture(scene); Check("failed-apply-keeps-active-plan", !rejected.Applied && rejected.Application is null
                && cooker.CookCount == before && renderer.Revision == revision && after.ColorRgba.SequenceEqual(capture.ColorRgba));
            var conflict = job.TryApply(renderer, revision - 1, declaration, settings, effects, scene);
            Check("revision-conflict-before-cook", !conflict.Applied && conflict.Build is null && cooker.CookCount == before);
            var applied = job.TryApply(renderer, revision, declaration, settings, effects, scene);
            Check("common-apply-transaction", applied.Applied && renderer.Revision == revision + 1
                && applied.Application?.PreviousTeardown is { Live: 0, AllocationBytes: 0 }
                && renderer.Capture(scene).ColorRgba.SequenceEqual(capture.ColorRgba));
            renderer.Draw(scene); Check("normal-no-image-readback", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
            renderer.Dispose(); teardowns.Add(renderer.Resources());
        }
        Check("gpu-reclaimed", teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0));
    }
}
