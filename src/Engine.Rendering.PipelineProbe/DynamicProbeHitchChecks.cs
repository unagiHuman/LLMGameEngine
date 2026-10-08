using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void DynamicProbeHitchCpu()
    {
        Check("dynamic-probe-hitch-background-worker-bound", DynamicProbeBackgroundUpdate.MaximumWorkers == 1,
            "The public background boundary exposes a single bounded dedicated worker lane.");
        var recipe = DynamicProbeOptions(); var estimate = StaticProbePairBakePlanning.Estimate(recipe);
        estimate.RequireWithin(SceneTuningExactBudget(estimate));
        Check("dynamic-probe-hitch-fixed-generation", recipe.Source == StaticDiffuseProbeSource.DirectAndEmissionOnly && estimate.TotalCaptureFaces == 6
            && recipe.CaptureSize == 16 && recipe.DiffuseSize == 3 && recipe.SpecularSize == 8 && recipe.Samples == 16,
            "The comparative fixture keeps the accepted direct/emission-only single-donor recipe and its public saved/readback/convolution budgets.");
        VisibilityReject("dynamic-background-progress-budget", () => new DynamicProbeBackgroundUpdate(null!, null!, recipe, null!, 0,
            new(0, 1, 1, 2)), "DYNAMIC_PROBE_BACKGROUND_PROGRESS_BUDGET");
        VisibilityReject("dynamic-background-soft-budget", () => new DynamicProbeBackgroundUpdate(null!, null!, recipe, null!, 0,
            new(1, 1, 1, double.NaN)), "DYNAMIC_PROBE_FRAME_BUDGET");
    }

    private static int DynamicProbeHitchRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { if (gpu) return 2; gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders" or "--background-mode") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.TryGetValue("--output", out string? destination) || gpu && (!options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders"))) return 2;
        string output = Path.GetFullPath(destination); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        string mode = options.GetValueOrDefault("--background-mode") ?? "paced"; if (mode is not ("unpaced" or "paced")) return 2;
        var summary = new DynamicProbeHitchSummary { Runtime = report.Runtime, BackgroundMode = mode };
        var workerOptions = mode == "unpaced" ? new RenderBackgroundOptions(null, 0) { LowerThreadPriority = false }
            : new RenderBackgroundOptions(Path.Combine(output, "driver-cache"), 1);
        try
        {
            DynamicProbeHitchCpu();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                DynamicProbeHitchGpu(new(cooker), cooker, options["--shaders"], output, report, summary, workerOptions); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure; report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, DynamicProbeHitchJson.Default.DynamicProbeHitchSummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private sealed record DynamicProbeHitchExpected(byte[] Probe, byte[] Visibility, float[] Main, float[] Output, byte[] Rgba, byte[] Archive);
    private static DynamicProbeFrameBudget DynamicProbeHitchSlice() => new(1, 41, 128, 2);

    private static void DynamicProbeHitchGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output,
        PipelineReport report, DynamicProbeHitchSummary summary, RenderBackgroundOptions workerOptions)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var original = DynamicProbeCaptureScene(report.BuildHash, 1, Vector3.Zero, false);
        var capture = DynamicProbeCapturePackage(job, paths, effects, original, output, report); var recipe = DynamicProbeOptions();
        var budget = SceneTuningExactBudget(StaticProbePairBakePlanning.Estimate(recipe));
        var initial = StaticProbePairBakePlanning.Bake(capture, original.ToForwardFrameInput(), recipe, budget); report.Teardowns.Add(initial.CaptureTeardown);
        var display = DynamicProbeDisplayScene(report.BuildHash); var settings = new RenderPipelineSettings(DynamicProbeWidth, DynamicProbeHeight, DynamicProbeWidth, DynamicProbeHeight);
        var sources = new[] { DynamicProbeCaptureScene(report.BuildHash, 2, Vector3.Zero, false), DynamicProbeCaptureScene(report.BuildHash, 2, new(4, .2f, .05f), false),
            DynamicProbeCaptureScene(report.BuildHash, 2, new(4, .2f, .05f), true) }; string[] names = ["light", "emission", "door"];
        var expected = new List<DynamicProbeHitchExpected>(); string? device = null; int cooks = cooker.CookCount;
        foreach (bool background in new[] { false, true })
        {
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                string identity = $"{session.DeviceInfo.Name}/{session.DeviceInfo.VendorId}/{session.DeviceInfo.DeviceId}/{session.DeviceInfo.DriverVersionRaw}";
                if (device is null) device = identity; else Check("dynamic-hitch-same-gpu", device == identity, "Baseline and background paths use the same physical Device identity and driver.");
                var definitions = new DynamicProbeRecipe(); var authored = job.TryApply(session, session.Revision, display, "world", settings, effects,
                    c => DynamicProbeCompose(c, initial.Probe, initial.Visibility, definitions), RenderTargetProfile.WindowsDeferred);
                Check("dynamic-hitch-initial-" + background, authored.Applied, authored.Diagnostics.FirstOrDefault()?.Code ?? "Identical public composition seeds both paths.");
                DynamicProbeApplyTeardowns(authored.Application, report);
                var archive = DynamicProbeArchive(job.SaveCurrent(session), initial.Probe, initial.Visibility);
                job.SetDeferredLightingBatch(session, session.Revision, definitions.Main.Definition.WithParameter(definitions.Main.Gain, .8f),
                    new Dictionary<string, RenderGBufferLightingDefinition> { ["indirect"] = definitions.Output.Definition.WithParameter(definitions.Output.Gain, .8f) });
                var oldPixels = session.Capture(display.ToForwardFrameInput()).ColorRgba; _ = session.Draw(display.ToForwardFrameInput());
                int repeatedCookCount = cooker.CookCount;
                for (int i = 0; i < sources.Length; i++)
                {
                    var metric = new DynamicProbeHitchGeneration { Path = background ? "background" : "baseline", Name = names[i] };
                    int[] gcBefore = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
                    summary.Generations.Add(metric); DynamicProbeUpdateResult result;
                    if (background)
                    {
                        long create = Stopwatch.GetTimestamp(); using var update = new DynamicProbeBackgroundUpdate(capture, sources[i].ToForwardFrameInput(), recipe, budget,
                            DynamicProbeStagingBytes, DynamicProbeHitchSlice(), workerOptions); metric.ConstructorMilliseconds = Stopwatch.GetElapsedTime(create).TotalMilliseconds;
                        DynamicProbeHitchPoll(() => update.Completion.IsCompleted, session, display, metric, "capture");
                        var observed = update.Inspect(); Check("dynamic-hitch-background-completed-" + names[i], update.Completed && observed.Finished && observed.Code is null,
                            observed.Code ?? "The dedicated worker completed and reclaimed its Capture owner before publishing the full immutable result.");
                        result = update.Complete(); metric.CaptureWorkerMilliseconds = observed.WorkerMilliseconds;
                        metric.CaptureTimeline = observed.Timeline; metric.CaptureSetup = observed.Setup; metric.DroppedCaptureIntervals = observed.DroppedIntervals;
                    }
                    else
                    {
                        long create = Stopwatch.GetTimestamp(); using var update = new DynamicProbeUpdateJob(capture, sources[i].ToForwardFrameInput(), recipe, budget, DynamicProbeStagingBytes);
                        metric.ConstructorMilliseconds = Stopwatch.GetElapsedTime(create).TotalMilliseconds; int calls = 0;
                        while (!update.Completed)
                        {
                            if (++calls > 512) throw new RenderContractException("VERIFY_DYNAMIC_HITCH_BASELINE_TERMINATION");
                            string stage = update.Stage.ToString(); long start = Stopwatch.GetTimestamp(); var observed = update.Advance(DynamicProbeHitchSlice());
                            double wall = Stopwatch.GetElapsedTime(start).TotalMilliseconds; metric.UiAdvanceMilliseconds.Add(wall);
                            metric.BaselineSlices.Add(new(stage, observed.Stage.ToString(), wall, observed.ElapsedMilliseconds, observed.SoftBudgetOverrun));
                            DynamicProbeHitchNormalDraw(session, display, metric, "capture");
                        }
                        result = update.Complete(); metric.CaptureWorkerMilliseconds = result.TotalAdvanceMilliseconds;
                    }
                    report.Teardowns.Add(result.CaptureTeardown);
                    Check("dynamic-hitch-old-display-before-publish-" + background + "-" + names[i], session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(oldPixels),
                        "Explicit diagnostic Capture confirms that all preparation interleaving draws kept the old generation.");
                    DynamicProbeApplyResult application;
                    if (background)
                    {
                        long enqueue = Stopwatch.GetTimestamp(); using var prepared = job.PrepareProbeUpdate(session, session.Revision, archive, result, capture, sources[i].ToForwardFrameInput(), display, workerOptions);
                        metric.PrepareEnqueueMilliseconds = Stopwatch.GetElapsedTime(enqueue).TotalMilliseconds;
                        DynamicProbeHitchPoll(() => prepared.PipelineChange.Ready || prepared.PipelineChange.Inspect().Finished, session, display, metric, "candidate");
                        var ready = prepared.PipelineChange.Inspect(); Check("dynamic-hitch-candidate-ready-" + names[i], prepared.PipelineChange.Ready && ready.Code is null,
                            ready.Code ?? "Owned GPU initialization and finite candidate validation completed on the background worker.");
                        metric.CandidateWorkerMilliseconds = ready.SetupAndValidationMilliseconds;
                        metric.CandidateTimeline = ready.Timeline; metric.CandidateSetup = ready.Setup;
                        Check("dynamic-hitch-old-display-before-commit-" + names[i], session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(oldPixels),
                            "A fully prepared GPU candidate does not mutate the active display or accepted archive.");
                        long commit = Stopwatch.GetTimestamp(); application = job.TryCommitProbeUpdate(session, prepared, capture, sources[i].ToForwardFrameInput());
                        metric.CommitMilliseconds = Stopwatch.GetElapsedTime(commit).TotalMilliseconds;
                        Check("dynamic-hitch-background-commit-" + names[i], application.Applied && application.Asset is not null, application.Code ?? "One verified candidate is accepted at the author-thread CAS boundary.");
                        DynamicProbeHitchPoll(() => prepared.PipelineChange.Completion.IsCompleted, session, display, metric, "retire");
                        var retired = prepared.PipelineChange.Inspect(); metric.CleanupWorkerMilliseconds = retired.TeardownMilliseconds;
                        DynamicProbeHitchPreparedResources(prepared, report);
                    }
                    else
                    {
                        long publish = Stopwatch.GetTimestamp(); application = job.TryApplyProbeUpdate(session, session.Revision, archive, result, capture, sources[i].ToForwardFrameInput(), display);
                        metric.CommitMilliseconds = Stopwatch.GetElapsedTime(publish).TotalMilliseconds;
                        Check("dynamic-hitch-baseline-commit-" + names[i], application.Applied && application.Asset is not null, application.Code ?? "The previous synchronous candidate path is the comparison baseline.");
                        DynamicProbeApplyTeardowns(application.Application, report);
                    }
                    archive = application.Asset!; var frame = session.Capture(display.ToForwardFrameInput()); var main = session.ReadPipelineTensor("extracted");
                    var additional = session.ReadPipelineTensor(archive.Package.Deferred!.Outputs["indirect"].ResourceId); var saved = archive.Save();
                    Check("dynamic-hitch-output-and-values-" + background + "-" + names[i], main.SequenceEqual(additional)
                        && archive.Package.Deferred.Binding.Uniforms["acceptedGain"][0] == .8f && archive.Package.Deferred.Outputs["indirect"].Binding.Uniforms["acceptedGain"][0] == .8f,
                        "The main and additional HDR outputs share a complete generation and retain currently accepted numeric values.");
                    if (!background) expected.Add(new(result.Probe.Save(), result.Visibility.Save(), main, additional, frame.ColorRgba, saved));
                    else
                    {
                        var baseline = expected[i]; Check("dynamic-hitch-matched-full-generation-" + names[i], result.Probe.Save().AsSpan().SequenceEqual(baseline.Probe)
                            && result.Visibility.Save().AsSpan().SequenceEqual(baseline.Visibility), "Same Source, recipe and owned Capture product produce identical complete SPB/SPV bytes on both paths.");
                        Check("dynamic-hitch-matched-gpu-output-" + names[i], main.SequenceEqual(baseline.Main) && additional.SequenceEqual(baseline.Output)
                            && frame.ColorRgba.AsSpan().SequenceEqual(baseline.Rgba) && saved.AsSpan().SequenceEqual(baseline.Archive),
                            "Both paths reproduce every main/output HDR value, final RGBA byte and owned TPB archive byte.");
                        if (i == sources.Length - 1) DynamicProbeHitchFailureCases(job, session, definitions, archive, result, capture, sources[i], display, frame.ColorRgba, report, summary);
                    }
                    File.WriteAllBytes(Path.Combine(output, metric.Path + "-" + names[i] + ".tpb"), saved); oldPixels = frame.ColorRgba;
                    metric.SourceInputSha256 = result.SourceInputSha256; metric.SavedBytes = saved.Length;
                    metric.GcCollections = [GC.CollectionCount(0) - gcBefore[0], GC.CollectionCount(1) - gcBefore[1], GC.CollectionCount(2) - gcBefore[2]];
                    Check("dynamic-hitch-update-no-cook-" + background + "-" + names[i], cooker.CookCount == repeatedCookCount,
                        "Matched generation creation, owned candidate validation and acceptance invoke no Shader Cook.");
                }
                var final = StaticProbePipelineAsset.Load(archive.Save()); using var cold = final.Package.CreateRenderer();
                try
                {
                    Check("dynamic-hitch-cold-start-" + background, cold.InspectColorHistory().All(h => !h.Valid && h.Frames == 0), "Complete saved generation restores with cold history.");
                    var frame = cold.CaptureComposition(display, "world"); Check("dynamic-hitch-cold-output-" + background, frame.ColorRgba.AsSpan().SequenceEqual(oldPixels),
                        "Cold owned recreation without compiler access reproduces the final GPU image.");
                }
                finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        Check("dynamic-hitch-native-owners-recovered", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Every unique Capture, discarded candidate, retired display and cold renderer owner has completed native recovery.");
        // Initial composition cooking is outside repeated-update measurements.
        summary.CookCountAfter = cooker.CookCount; summary.CookCountBefore = cooks;
    }

    private static void DynamicProbeHitchNormalDraw(PipelineDevelopmentSession session, RenderSceneFrame display, DynamicProbeHitchGeneration metric, string phase)
    {
        long start = Stopwatch.GetTimestamp(); session.BeginFrameLatencyObservation();
        long copying = Stopwatch.GetTimestamp(); var input = display.ToForwardFrameInput(); metric.InputCopyMilliseconds.Add(Stopwatch.GetElapsedTime(copying).TotalMilliseconds);
        var frame = session.Draw(input); double wall = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        metric.DrawLatency.Add(session.EndFrameLatencyObservation());
        metric.NormalDrawMilliseconds.Add(wall); metric.DrawPhases.Add(phase);
        if (frame.ColorRgba.Length != 0 || frame.Graph.Passes.Any(p => p.Id == "readback-pass")) throw new RenderContractException("VERIFY_DYNAMIC_HITCH_NORMAL_IMAGE_TRANSFER");
    }
    private static void DynamicProbeHitchPoll(Func<bool> complete, PipelineDevelopmentSession session, RenderSceneFrame display, DynamicProbeHitchGeneration metric, string phase)
    {
        long started = Stopwatch.GetTimestamp(); int draws = 0;
        while (true)
        {
            long poll = Stopwatch.GetTimestamp(); bool finished = complete(); metric.UiPollMilliseconds.Add(Stopwatch.GetElapsedTime(poll).TotalMilliseconds);
            if (finished) break;
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 30) throw new RenderContractException("VERIFY_DYNAMIC_HITCH_WORKER_TIMEOUT");
            DynamicProbeHitchNormalDraw(session, display, metric, phase); draws++; Thread.Sleep(1);
        }
        metric.Waits.Add(new(phase, Stopwatch.GetElapsedTime(started).TotalMilliseconds, draws));
    }

    private static void DynamicProbeHitchPreparedResources(PreparedProbeUpdate prepared, PipelineReport report)
    {
        var state = prepared.PipelineChange.Inspect();
        if (state.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate);
        if (state.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
    }

    private static void DynamicProbeHitchFailureCases(RenderAuthoringJob job, PipelineDevelopmentSession session, DynamicProbeRecipe definitions,
        StaticProbePipelineAsset archive, DynamicProbeUpdateResult result, DevelopmentPipelinePackage capture, RenderSceneFrame source, RenderSceneFrame display,
        byte[] pixels, PipelineReport report, DynamicProbeHitchSummary summary)
    {
        foreach (int rejection in new[] { 0, 1, 2 })
        {
            bool cas = rejection == 0, disposed = rejection == 2;
            var metric = new DynamicProbeHitchGeneration { Path = "background-rejection", Name = cas ? "cas" : disposed ? "ready-dispose" : "source-stale" }; summary.Generations.Add(metric);
            long start = Stopwatch.GetTimestamp(); using var prepared = job.PrepareProbeUpdate(session, session.Revision, archive, result, capture, source.ToForwardFrameInput(), display);
            metric.PrepareEnqueueMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            DynamicProbeHitchPoll(() => prepared.PipelineChange.Ready || prepared.PipelineChange.Inspect().Finished, session, display, metric, "candidate");
            Check("dynamic-hitch-rejection-ready-" + metric.Name, prepared.PipelineChange.Ready, prepared.PipelineChange.Inspect().Code ?? "Rejection occurs after a real GPU candidate has completed validation.");
            if (cas)
            {
                var cubes = session.ExportColorPipeline().Deferred!.Binding.Cubes;
                job.SetDeferredLighting(session, session.Revision, definitions.Main.Definition.WithCubes(cubes).WithParameter(definitions.Main.Gain, .8f));
                _ = session.Capture(display.ToForwardFrameInput());
            }
            long revision = session.Revision; var history = session.InspectColorHistory(); var warm = session.ReadColorHistory("gi-completed"); var before = archive.Save();
            if (disposed)
            {
                long discardReady = Stopwatch.GetTimestamp(); prepared.Dispose(); metric.DisposeMilliseconds = Stopwatch.GetElapsedTime(discardReady).TotalMilliseconds;
            }
            var current = rejection != 1 ? source.ToForwardFrameInput() : DynamicProbeCaptureScene(source.ToForwardFrameInput().Binding.BuildHash, 3, new(4, .2f, .05f), true).ToForwardFrameInput();
            start = Stopwatch.GetTimestamp(); var rejected = job.TryCommitProbeUpdate(session, prepared, capture, current); metric.CommitMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Check("dynamic-hitch-prepared-rejection-" + metric.Name, !rejected.Applied && rejected.Asset is null && session.Revision == revision,
                rejected.Code ?? "Changed expected Revision, Source or a completed candidate's disposal rejects acceptance.");
            Check("dynamic-hitch-prepared-old-warm-" + metric.Name, history.SequenceEqual(session.InspectColorHistory()) && warm.SequenceEqual(session.ReadColorHistory("gi-completed"))
                && archive.Save().AsSpan().SequenceEqual(before), "Failed CAS/Source revalidation and Ready Dispose→Commit keep the exact active warm History and immutable archive.");
            if (!disposed)
            { long discard = Stopwatch.GetTimestamp(); prepared.Dispose(); metric.DisposeMilliseconds = Stopwatch.GetElapsedTime(discard).TotalMilliseconds; }
            DynamicProbeHitchPoll(() => prepared.PipelineChange.Completion.IsCompleted, session, display, metric, "discard");
            metric.CandidateWorkerMilliseconds = prepared.PipelineChange.Inspect().SetupAndValidationMilliseconds;
            metric.CleanupWorkerMilliseconds = prepared.PipelineChange.Inspect().TeardownMilliseconds; DynamicProbeHitchPreparedResources(prepared, report);
            Check("dynamic-hitch-prepared-old-image-" + metric.Name, session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(pixels), "Old generation remains drawable after background candidate disposal.");
        }
        var priorHistory = session.InspectColorHistory(); var priorWarm = session.ReadColorHistory("gi-completed"); long priorRevision = session.Revision;
        var cancelMetric = new DynamicProbeHitchGeneration { Path = "background-rejection", Name = "capture-cancel" }; summary.Generations.Add(cancelMetric);
        var budget = SceneTuningExactBudget(StaticProbePairBakePlanning.Estimate(DynamicProbeOptions()));
        long createCapture = Stopwatch.GetTimestamp();
        using var canceled = new DynamicProbeBackgroundUpdate(capture, source.ToForwardFrameInput(), DynamicProbeOptions(), budget, DynamicProbeStagingBytes, DynamicProbeHitchSlice());
        cancelMetric.ConstructorMilliseconds = Stopwatch.GetElapsedTime(createCapture).TotalMilliseconds;
        long cancel = Stopwatch.GetTimestamp(); canceled.Dispose(); cancelMetric.DisposeMilliseconds = Stopwatch.GetElapsedTime(cancel).TotalMilliseconds;
        DynamicProbeHitchPoll(() => canceled.Completion.IsCompleted, session, display, cancelMetric, "cancel");
        var state = canceled.Inspect(); if (state.Update?.CaptureResources is { } recovered) report.Teardowns.Add(recovered);
        cancelMetric.CaptureWorkerMilliseconds = state.WorkerMilliseconds;
        Check("dynamic-hitch-canceled-no-generation", !canceled.Completed && state.Finished && state.Stage == DynamicProbeUpdateStage.Canceled,
            state.Code ?? "Nonblocking Dispose cancels the private worker and never publishes an incomplete generation.");
        Check("dynamic-hitch-canceled-old-image", session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(pixels), "Canceled update does not mutate the active GPU display.");
        Check("dynamic-hitch-canceled-old-warm", session.Revision == priorRevision && session.InspectColorHistory().Zip(priorHistory).All(pair => pair.First.Valid
            && pair.First.Generation == pair.Second.Generation && pair.First.ResetReason == pair.Second.ResetReason && pair.First.Frames >= pair.Second.Frames)
            && priorWarm.SequenceEqual(session.ReadColorHistory("gi-completed")),
            "Only normal Draws advance the old History during cleanup; cancellation preserves its generation and stored radiance.");
    }
}

internal sealed class DynamicProbeHitchSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string BackgroundMode { get; set; } = "";
    public string? Failure { get; set; }
    public int CookCountBefore { get; set; }
    public int CookCountAfter { get; set; }
    public List<DynamicProbeHitchGeneration> Generations { get; set; } = [];
    public string Scope { get; set; } = "One baseline sequence followed by the same three background Source generations on the same GPU; 48x32 display and 16px Capture. CPU wall per call, worker and cleanup are separate from diagnostic readbacks and GPU timestamps. Timing values are observations, not pass thresholds or 60 FPS certification.";
}
internal sealed class DynamicProbeHitchGeneration
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string SourceInputSha256 { get; set; } = "";
    public int SavedBytes { get; set; }
    public double ConstructorMilliseconds { get; set; }
    public double PrepareEnqueueMilliseconds { get; set; }
    public double CommitMilliseconds { get; set; }
    public double CaptureWorkerMilliseconds { get; set; }
    public double CandidateWorkerMilliseconds { get; set; }
    public double CleanupWorkerMilliseconds { get; set; }
    public double DisposeMilliseconds { get; set; }
    public List<double> UiAdvanceMilliseconds { get; set; } = [];
    public List<double> UiPollMilliseconds { get; set; } = [];
    public List<double> NormalDrawMilliseconds { get; set; } = [];
    public List<string> DrawPhases { get; set; } = [];
    public List<DynamicProbeHitchSliceObservation> BaselineSlices { get; set; } = [];
    public List<DynamicProbeHitchWait> Waits { get; set; } = [];
    public List<FrameLatencyObservation> DrawLatency { get; set; } = [];
    public List<double> InputCopyMilliseconds { get; set; } = [];
    public BackgroundWorkInterval[] CaptureTimeline { get; set; } = [];
    public BackgroundWorkInterval[] CandidateTimeline { get; set; } = [];
    public BackgroundRendererSetup? CaptureSetup { get; set; }
    public BackgroundRendererSetup? CandidateSetup { get; set; }
    public int DroppedCaptureIntervals { get; set; }
    public int[] GcCollections { get; set; } = [];
}
internal sealed record DynamicProbeHitchSliceObservation(string StageBefore, string StageAfter, double UiMilliseconds, double InternalMilliseconds, bool SoftBudgetOverrun);
internal sealed record DynamicProbeHitchWait(string Phase, double ElapsedMilliseconds, int NormalDraws);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DynamicProbeHitchSummary))]
internal sealed partial class DynamicProbeHitchJson : JsonSerializerContext;
