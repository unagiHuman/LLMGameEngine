using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using static WaterScene;

internal static class WaterProof
{
    private const string NoSceneReads = """
        void main() {
            gl_FragColor = vec4(0.020, 0.18, 0.22, 0.46);
        }
        """;

    internal static void Verify(string root, string shaders, string output)
    {
        NewOutput(output);
        var paths = Paths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, PreviewSettings, effects);
        var scene = Frame();
        var input = scene.ToForwardFrameInput();

        // Start with a flat translucent surface, which needs neither scene copy.
        string flatVertex = VertexSource.Replace("0.032 * sin(a) + 0.018 * sin(b)", "0.0 * time", StringComparison.Ordinal);
        var initial = Build(job, session.Capabilities, flatVertex, NoSceneReads, 0);
        var plan = RequirePlan(initial);
        var started = session.TryApplyAuthoring(session.Revision, plan, PreviewSettings, effects, scene, "world", initial.MaterialPrograms);
        Require(started.Applied, Describe(started));
        Reclaimed(started.PreviousTeardown);
        effects = effects with { ColorPipeline = plan };

        var before = session.Capture(input);
        var previousProgram = ObserveWater(session);
        CheckCopies(before, enabled: false);
        long revision = session.Revision;
        var candidate = Build(job, session.Capabilities);
        _ = RequirePlan(candidate);
        var success = session.TryApplyPrograms(revision, candidate.MaterialPrograms!, PreviewSettings, effects, input);
        Require(success.Applied && success.Revision == revision + 1 && session.Revision == success.Revision && success.Frame is not null, Describe(success));
        Reclaimed(success.PreviousTeardown);
        CheckCopies(success.Frame!, enabled: true);

        var nextFrame = session.Capture(input);
        CheckCopies(nextFrame, enabled: true);
        var accepted = ObserveWater(session);
        Require(previousProgram.VertexSha256 != accepted.VertexSha256 && previousProgram.FragmentSha256 != accepted.FragmentSha256
            && accepted.CacheKey == candidate.MaterialPrograms!.Programs["water"].Manifest.CacheKey
            && accepted.DrawnForward && !accepted.DrawnShadow && accepted.Blend == ForwardMaterialBlend.Premultiplied,
            "The new vertex and fragment must both draw the translucent surface.");
        Require(!before.ColorRgba.SequenceEqual(nextFrame.ColorRgba) && success.Frame!.ColorRgba.SequenceEqual(nextFrame.ColorRgba),
            "The next frame must draw the same candidate that passed GPU validation.");
        byte[] saved = job.SaveCurrent(session);
        float[] acceptedHdr = session.ReadPipelineTensor("extracted");
        float[] shadow = session.ReadDirectionalShadow(ShadowId);
        Require(shadow.Any(depth => depth < 1), "Marker shadows were not rendered.");

        // Leave an unchecked uniform division in the vertex stage. Cook succeeds, then the GPU rejects time zero.
        string invalidVertex = VertexSource.Replace("0.032 * sin(a) + 0.018 * sin(b)", "0.0 / time", StringComparison.Ordinal);
        var invalid = Build(job, session.Capabilities, invalidVertex);
        _ = RequirePlan(invalid);
        var rejection = session.TryApplyPrograms(session.Revision, invalid.MaterialPrograms!, PreviewSettings, effects, input);
        var diagnostic = rejection.AuthoringDiagnostics.SingleOrDefault(d => d.Code == "MATERIAL_NONFINITE_RESULT");
        Require(!rejection.Applied && rejection.Revision == success.Revision && session.Revision == success.Revision
            && diagnostic?.Source is { File: "water.vert.glsl", Line: > 0 }, Describe(rejection));
        Reclaimed(rejection.CandidateTeardown);

        var retained = session.Capture(input);
        CheckCopies(retained, enabled: true);
        var retainedProgram = ObserveWater(session);
        Require(retainedProgram.Pipeline == accepted.Pipeline && retainedProgram.CacheKey == accepted.CacheKey
            && retainedProgram.VertexSha256 == accepted.VertexSha256 && retainedProgram.FragmentSha256 == accepted.FragmentSha256
            && retained.ColorRgba.SequenceEqual(nextFrame.ColorRgba)
            && session.ReadPipelineTensor("extracted").SequenceEqual(acceptedHdr)
            && session.ReadDirectionalShadow(ShadowId).SequenceEqual(shadow)
            && job.SaveCurrent(session).SequenceEqual(saved),
            "Rejection changed the accepted material, HDR, shadow or stored generation.");
        var device = session.DeviceInfo;
        session.Dispose();
        Reclaimed(session.Resources());

        Save(before, output, "live-before");
        Save(nextFrame, output, "live-accepted");
        using var json = new Utf8JsonWriter(File.Create(Path.Combine(output, "live.json")), new() { Indented = true });
        json.WriteStartObject();
        json.WriteString("device", device.ToString());
        json.WriteNumber("revisionBefore", revision);
        json.WriteNumber("revisionAccepted", success.Revision);
        json.WriteNumber("revisionAfterRejection", rejection.Revision);
        WriteGeneration("before", before, previousProgram);
        WriteGeneration("candidateGpuFrame", success.Frame!, accepted);
        WriteGeneration("nextFrame", nextFrame, accepted);
        WriteGeneration("afterRejection", retained, retainedProgram);
        json.WriteString("retainedSaveSha256", Convert.ToHexStringLower(SHA256.HashData(saved)));
        json.WriteBoolean("retainedHdrAndShadow", true);
        json.WriteNumber("previousLive", success.PreviousTeardown!.Live);
        json.WriteNumber("previousAllocationBytes", success.PreviousTeardown.AllocationBytes);
        json.WriteNumber("rejectedLive", rejection.CandidateTeardown!.Live);
        json.WriteNumber("rejectedAllocationBytes", rejection.CandidateTeardown.AllocationBytes);
        json.WriteNumber("sessionLive", session.Resources().Live);
        json.WriteNumber("sessionAllocationBytes", session.Resources().AllocationBytes);
        json.WritePropertyName("rejection");
        RenderingAuthoringDiagnostics.WriteTo(json, diagnostic!);
        json.WriteEndObject();
        Console.WriteLine("GPU Live swap passed: both shaders exchanged, both copies active on the next frame, rejected candidate reclaimed.");

        void WriteGeneration(string name, PipelineFrameCapture capture, MaterialProgramObservation program)
        {
            json.WriteStartObject(name);
            json.WriteString("vertexSha256", program.VertexSha256);
            json.WriteString("fragmentSha256", program.FragmentSha256);
            json.WriteString("cacheKey", program.CacheKey);
            json.WriteNumber("pipeline", program.Pipeline);
            json.WriteString("rgbaSha256", Convert.ToHexStringLower(SHA256.HashData(capture.ColorRgba)));
            json.WriteStartArray("passes");
            foreach (var pass in capture.Graph.Passes) json.WriteStringValue(pass.Id);
            json.WriteEndArray();
            json.WriteStartArray("sceneCopyResources");
            foreach (var resource in capture.Graph.Resources.Where(r => r.Id is "opaque-color-copy" or "opaque-depth"))
                json.WriteStringValue(resource.Id);
            json.WriteEndArray();
            json.WriteEndObject();
        }
    }

    private static MaterialProgramObservation ObserveWater(PipelineDevelopmentSession session)
        => session.InspectMaterialPrograms().Single(p => p.MaterialId == "water");

    private static void CheckCopies(PipelineFrameCapture capture, bool enabled)
    {
        var passes = capture.Graph.Passes.Select(p => p.Id).ToList();
        int forward = passes.IndexOf("forward-pass");
        int color = passes.IndexOf("opaque-color-snapshot");
        int depth = passes.IndexOf("opaque-depth-snapshot");
        int transparent = passes.IndexOf("transparent-pass");
        bool hasColor = capture.Graph.Resources.Any(r => r.Id == "opaque-color-copy");
        bool hasDepth = capture.Graph.Resources.Any(r => r.Id == "opaque-depth");
        Require(enabled
            ? forward >= 0 && depth > forward && color > depth && transparent > color && hasColor && hasDepth
            : forward >= 0 && depth == -1 && color == -1 && transparent == -1 && !hasColor && !hasDepth,
            "The frame graph does not match the active material's scene copy requirements.");
        Require(capture.PassTimings.Any(p => p.PassId == "opaque-color-snapshot") == enabled
            && capture.PassTimings.Any(p => p.PassId == "opaque-depth-snapshot") == enabled,
            "The scene copies did not execute as specified by the active material.");
    }

    internal static void Compare(string root, string shaders, string output)
    {
        NewOutput(output);
        var paths = Paths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, PreviewSettings, effects);
        var scene = Frame();
        var input = scene.ToForwardFrameInput();
        var build = Build(job, session.Capabilities, fragmentSource: FragmentSource.Replace("0.17 * smoothstep", "0.0 * smoothstep", StringComparison.Ordinal));
        var plan = RequirePlan(build);
        var applied = session.TryApplyAuthoring(session.Revision, plan, PreviewSettings, effects, scene, "world", build.MaterialPrograms);
        Require(applied.Applied, Describe(applied));
        Reclaimed(applied.PreviousTeardown);
        using var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = build.MaterialPrograms },
            Settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
        session.Dispose();
        Reclaimed(session.Resources());

        Save(renderer.CapturePipeline(AtTime(input, build.MaterialPrograms!, FirstTime)), output, "phase-a-zero-offset");
        Save(renderer.CapturePipeline(AtTime(input, build.MaterialPrograms!, SecondTime)), output, "phase-b-zero-offset");
        var opaqueInput = input with { Scene = input.Scene with { Instances = input.Scene.Instances.Where(i => i.ObjectId != 2).ToArray() } };
        var opaque = renderer.CapturePipeline(opaqueInput);
        CheckCopies(opaque, enabled: false);
        Save(opaque, output, "opaque-only");
        renderer.Dispose();
        Reclaimed(renderer.Resources());
        Console.WriteLine("Captured 1080p zero-offset and opaque controls.");
    }

    internal static void Stats(string root, string shaders, string output)
    {
        NewOutput(output);
        var paths = Paths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, PreviewSettings, effects);
        var input = Frame().ToForwardFrameInput();
        var build = Build(job, session.Capabilities);
        var plan = RequirePlan(build);
        var materials = build.MaterialPrograms!;
        Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY", Path.Combine(output, "profile"));
        using var window = new GameWindow(new InputActionMap([new("exit", InputSource.Keyboard, "escape")]),
            new("GLSL translucent water – GPU timing", Width, Height));
        using var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = materials },
            Settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
        session.Dispose();
        Reclaimed(session.Resources());
        using var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate);
        Require(renderer.IsGpuProfilingEnabled, "Producer GPU profile was not enabled.");
        var clock = Stopwatch.StartNew();
        var duration = TimeSpan.FromSeconds(30);
        var frameMilliseconds = new List<double>();
        while (clock.Elapsed < duration)
        {
            long start = Stopwatch.GetTimestamp();
            window.PumpEvents();
            Require(window.IsOpen, "Window closed before GPU timing finished.");
            _ = presenter.Present(AtTime(input, materials, (float)clock.Elapsed.TotalSeconds));
            frameMilliseconds.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var elapsed = clock.Elapsed.TotalSeconds;
        var observed = presenter.Observation();
        Require(observed.PresentCount == frameMilliseconds.Count && observed.ImageReadbackBytes == 0 && observed.CpuImageTransferBytes == 0,
            "Timing must cover shared GPU presentation without color readback.");
        Console.WriteLine(FormattableString.Invariant($"STATS frames={observed.PresentCount} seconds={elapsed:F6} meanFrameMs={frameMilliseconds.Average():F3} present={observed.PresentMode}"));
        presenter.Dispose();
        renderer.Dispose();
        Reclaimed(renderer.Resources());
    }
}
