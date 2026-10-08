using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ReflectionSourcePerformanceRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--engine-root" or "--output" or "--shaders" or "--probe" or "--baseline") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 5) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var beforeGpu = new List<ForwardPassTiming[]>(); var afterGpu = new List<ForwardPassTiming[]>();
        var beforeWall = new List<double>(); var afterWall = new List<double>();
        long beforePeak = 0, afterPeak = 0; int savedBytes = 0;
        byte[] baselineBytes = File.ReadAllBytes(options["--baseline"]);
        try
        {
            var probe = StaticProbeAsset.Load(File.ReadAllBytes(options["--probe"])).SpecularProbe ?? throw new RenderContractException("PROBE_ASSET_KIND");
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
            string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight);
            using var session = job.CreateSession(paths, settings, effects);
            using var baseline = DevelopmentPipelinePackage.Load(baselineBytes).CreateRenderer();
            try
            {
                report.Device = session.DeviceInfo; var recipe = new ReflectionQualityRecipe();
                var application = job.TryApply(session, session.Revision, HybridScene(report.BuildHash, 0), "world", settings, effects, c => ReflectionQualityCompose(c, probe, recipe), RenderTargetProfile.WindowsDeferred);
                if (application.Application?.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
                Check("shared-hit-public-compose", application.Applied, application.Diagnostics.FirstOrDefault() is { } d ? d.Code + ": " + d.Message : "Shared numeric hit producer, Color and complete source Motion consumers.");
                if (application.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                Check("shared-hit-single-trace", recipe.Plan.Hits is not null && recipe.Plan.Passes.ContainsKey("hits")
                    && recipe.Plan.Passes["hits"].Parameters.ContainsKey("distance") && recipe.Plan.Passes["raw"].Parameters.Count == 0 && recipe.Plan.Passes["hit-source"].Parameters.Count == 0,
                    "One typed trace parameter authority; raw/source consume declared hit Buffer.");
                baseline.ResetTemporalHistory("comparison-start"); session.ResetTemporalHistory("comparison-start");
                for (int tick = 0; tick <= 10; tick++)
                {
                    var frame = ReflectionQualityFrame(report.BuildHash, tick, tick == 10 ? 1 : 0, jitter: tick < 8, replaceSource: tick == 9, cut: tick == 10);
                    if (tick == 8) frame = frame with { Scene = frame.Scene with { Camera = ReflectionMovedCamera() } };
                    var original = baseline.CapturePipeline(frame); var current = session.Capture(frame);
                    Compare("shared-hit-frame-" + tick, original, current);
                    if (tick == 9)
                    {
                        var sources = session.ReadPipelineTensor(recipe.Plan.ReflectedSource!.ResourceId);
                        var filtered = session.ReadPipelineTensor(recipe.Plan.Filtered.ResourceId); var resolved = session.ReadPipelineTensor(recipe.Plan.Resolved.ResourceId);
                        int count = 0;
                        for (int p = 0; p < sources.Length; p += 4) if (sources[p] == 9 && sources[p + 1] == 0 && sources[p + 3] == 1)
                        { count++; if (sources[p + 2] != 0 || !filtered.AsSpan(p, 4).SequenceEqual(resolved.AsSpan(p, 4))) throw new RenderContractException("VERIFY_shared-hit-new-registration"); }
                        Check("shared-hit-new-registration", count > 0, count + " reflected pixels reject old History after same uint ID re-registration.");
                    }
                    if (tick == 10)
                    {
                        PngCapture.Write(Path.Combine(output, "before.png"), original.ColorRgba, HybridWidth, HybridHeight);
                        PngCapture.Write(Path.Combine(output, "after.png"), current.ColorRgba, HybridWidth, HybridHeight);
                    }
                }
                var saved = job.SaveCurrent(session); savedBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "shared.dpv"), saved);
                using (var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try
                    {
                        var cut = ReflectionQualityFrame(report.BuildHash, 10, 1, cut: true);
                        Check("shared-hit-owned-cold", restored.CapturePipeline(cut).ColorRgba.AsSpan().SequenceEqual(session.Capture(cut).ColorRgba), "Owned shared-hit products restore cold without compiler.");
                    }
                    finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
                }
                for (int i = 0; i < 20; i++)
                {
                    var frame = ReflectionQualityFrame(report.BuildHash, 100 + i, 1);
                    PipelineFrameCapture original, current;
                    // Alternate ordering so all measured frames are not biased towards one first producer.
                    if ((i & 1) == 0) { original = baseline.CapturePipeline(frame); current = session.Capture(frame); }
                    else { current = session.Capture(frame); original = baseline.CapturePipeline(frame); }
                    if (i >= 4) { beforeGpu.Add(original.PassTimings); afterGpu.Add(current.PassTimings); }
                    if (i == 19) Compare("shared-hit-profile-final", original, current);
                }
                for (int i = 0; i < 16; i++)
                {
                    var frame = ReflectionQualityFrame(report.BuildHash, 120 + i, 1);
                    double Before() { var w = Stopwatch.StartNew(); baseline.DrawPipeline(frame); return w.Elapsed.TotalMilliseconds; }
                    double After() { var w = Stopwatch.StartNew(); session.Draw(frame); return w.Elapsed.TotalMilliseconds; }
                    double a, b; if ((i & 1) == 0) { a = Before(); b = After(); } else { b = After(); a = Before(); }
                    if (i >= 4) { beforeWall.Add(a); afterWall.Add(b); }
                }
                beforePeak = baseline.Resources().PeakAllocationBytes; afterPeak = session.Resources().PeakAllocationBytes;
                Check("shared-hit-normal-readback-zero", session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 } && baseline.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Both normal Draw paths transfer zero image/diagnostic bytes.");
                var pass = recipe.Plan.Passes["resolved"]; int cooks = cooker.CookCount; long created = session.Resources().Created;
                session.SetParameters(session.Revision, pass.Id, pass.Definition.WithParameter(pass.Parameters["weight"], .6f));
                var acceptedFrame = ReflectionQualityFrame(report.BuildHash, 136, 1); var accepted = session.Capture(acceptedFrame).ColorRgba; long revision = session.Revision;
                Check("shared-hit-value-update", cooker.CookCount == cooks && session.Resources().Created == created, "Typed weight update does not Cook or allocate native resources.");
                try { session.SetParameters(revision, pass.Id, pass.Definition.WithParameter(pass.Parameters["weight"], float.NaN)); throw new RenderContractException("VERIFY_shared-hit-invalid-value"); }
                catch (RenderContractException e) when (e.Code is "AUTHORING_PARAMETER_NONFINITE" or "COLOR_PLAN_UNIFORM_VALUE") { }
                Check("shared-hit-invalid-keeps-old", session.Revision == revision && session.Capture(acceptedFrame).ColorRgba.AsSpan().SequenceEqual(accepted), "Invalid value preserves accepted revision/image.");
                report.Status = report.GpuStatus = "passed";
                void Compare(string name, PipelineFrameCapture original, PipelineFrameCapture current)
                {
                    var resources = new[] { recipe.Plan.Raw.ResourceId, recipe.Plan.Filtered.ResourceId, recipe.Plan.Resolved.ResourceId, recipe.Plan.Guide.ResourceId, recipe.Plan.Identity.ResourceId, recipe.Plan.ReflectedSource!.ResourceId };
                    bool exact = original.ColorRgba.AsSpan().SequenceEqual(current.ColorRgba);
                    foreach (string resource in resources)
                    {
                        var a = baseline.ReadPipelineTensor(resource); var b = session.ReadPipelineTensor(resource);
                        exact &= MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
                    }
                    Check(name, exact, "Frozen previous owned recipe vs shared hits: full raw/filter/Temporal/guide/ID/source f32 bytes and final RGBA.");
                }
            }
            finally { baseline.Dispose(); session.Dispose(); report.Teardowns.Add(baseline.Resources()); report.Teardowns.Add(session.Resources()); }
            Check("shared-hit-resources", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "All observed accepted/restored producers recovered.");
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        using (var file = File.Create(Path.Combine(output, "performance.json")))
        using (var json = new Utf8JsonWriter(file, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteString("status", report.Status); json.WriteString("baselineSha256", Hash(baselineBytes)); json.WriteString("scope", "Same emissive Room 256x144; frozen old owned products; alternating 4 warm + 16 Capture GPU and 4 warm + 12 normal Draw wall frames. Capture Post includes readback/excludes Deferred source; no 1080p/Present certification.");
            json.WriteNumber("beforePeakNativeBytes", beforePeak); json.WriteNumber("afterPeakNativeBytes", afterPeak); json.WriteNumber("beforeDpvBytes", baselineBytes.Length); json.WriteNumber("afterDpvBytes", savedBytes);
            WriteNumbers(json, "beforeNormalDrawWallMs", beforeWall); WriteNumbers(json, "afterNormalDrawWallMs", afterWall);
            WriteGpu(json, "beforeCaptureGpuPasses", beforeGpu); WriteGpu(json, "afterCaptureGpuPasses", afterGpu); json.WriteEndObject();
        }
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static void WriteNumbers(Utf8JsonWriter json, string name, IEnumerable<double> values)
    { json.WriteStartArray(name); foreach (double value in values) json.WriteNumberValue(value); json.WriteEndArray(); }
    private static void WriteGpu(Utf8JsonWriter json, string name, IEnumerable<ForwardPassTiming[]> frames)
    {
        json.WriteStartArray(name);
        foreach (var frame in frames) { json.WriteStartArray(); foreach (var p in frame) { json.WriteStartObject(); json.WriteString("pass", p.PassId); if (p.GpuMilliseconds is { } ms) json.WriteNumber("gpuMs", ms); else json.WriteNull("gpuMs"); json.WriteEndObject(); } json.WriteEndArray(); }
        json.WriteEndArray();
    }
}
