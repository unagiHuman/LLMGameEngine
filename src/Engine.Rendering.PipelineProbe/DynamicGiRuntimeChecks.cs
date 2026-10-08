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
    private static void DynamicGiRuntimeCpu()
    {
        var strict = new DynamicGiUpdatePolicy(); strict.Validate();
        Check("runtime-gi-default-strict", strict.Freshness == DynamicGiFreshness.RequireCurrentSource
            && strict.MinimumIntervalTicks == 1 && strict.MaximumSourceAgeTicks == 0,
            "The default requires exact current Capture content; a delayed snapshot is never implicitly accepted.");
        var lag = new DynamicGiUpdatePolicy(2, DynamicGiFreshness.AllowSnapshotLag, 8); lag.Validate();
        Check("runtime-gi-explicit-lag", lag.Freshness == DynamicGiFreshness.AllowSnapshotLag && lag.MaximumSourceAgeTicks == 8,
            "Snapshot lag requires an explicit policy and bounded author update-clock age.");
        VisibilityReject("runtime-gi-negative-interval", () => new DynamicGiUpdatePolicy(-1).Validate(), "DYNAMIC_GI_POLICY");
        VisibilityReject("runtime-gi-negative-age", () => new DynamicGiUpdatePolicy(1, DynamicGiFreshness.AllowSnapshotLag, -1).Validate(), "DYNAMIC_GI_POLICY");
        VisibilityReject("runtime-gi-unknown-policy", () => new DynamicGiUpdatePolicy(1, (DynamicGiFreshness)123, 0).Validate(), "DYNAMIC_GI_POLICY");
        var scope = new DynamicGiScope("world", "world", 1, "runtime-gi-main"); scope.Validate();
        Check("runtime-gi-explicit-scope", scope.CaptureSceneId == "world" && scope.DisplaySceneId == "world"
            && scope.CodeEpoch == 1 && scope.BranchId == "runtime-gi-main",
            "Capture/display composition IDs and code/branch lifetime are author-owned inputs.");
        VisibilityReject("runtime-gi-empty-scope", () => new DynamicGiScope("", "world", 1, "main").Validate(), "DYNAMIC_GI_SCOPE");
    }

    private static int DynamicGiRuntimeRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { if (gpu) return 2; gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.TryGetValue("--output", out var destination) || gpu && (!options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders"))) return 2;
        string output = Path.GetFullPath(destination); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!, GpuStatus = "not-requested" };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new DynamicGiRuntimeSummary { Runtime = report.Runtime };
        try
        {
            DynamicGiRuntimeCpu();
            if (gpu)
            {
                if (!RuntimeFeature.IsDynamicCodeSupported) throw new RenderContractException("VERIFY_RUNTIME_GI_CORECLR_REQUIRED");
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                DynamicGiRuntimeGpu(new(cooker), cooker, options["--shaders"], output, report, summary); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure; report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, DynamicGiRuntimeJson.Default.DynamicGiRuntimeSummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    // Game-side usage: publish a new immutable Source only when accepted direct-light,
    // emission or geometry changes. The author clock schedules updates, never Simulation.
    // ObserveSource(source); Advance(updateTick, latestDisplay); normal Draw(latestDisplay).
    // Capture materials remain explicitly direct/emission-only; no Probe Cube is stripped
    // from a display shader or secretly fed back into the next bounce.
    private static void DynamicGiRuntimeGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders,
        string output, PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var recipe = DynamicProbeOptions(); var budget = SceneTuningExactBudget(StaticProbePairBakePlanning.Estimate(recipe));
        var original = DynamicProbeCaptureScene(report.BuildHash, 1, Vector3.Zero, false);
        var capture = DynamicProbeCapturePackage(job, paths, effects, original, output, report);
        var initial = StaticProbePairBakePlanning.Bake(capture, original.ToForwardFrameInput(), recipe, budget);
        report.Teardowns.Add(initial.CaptureTeardown);
        var scope = new DynamicGiScope("world", "world", 1, "runtime-gi-main");
        var unchanged = DynamicGiSource.Create(capture, original, recipe, 0, scope);
        var display = DynamicProbeDisplayScene(report.BuildHash);
        var settings = new RenderPipelineSettings(DynamicProbeWidth, DynamicProbeHeight, DynamicProbeWidth, DynamicProbeHeight);
        var worker = new RenderBackgroundOptions(Path.Combine(output, "driver-cache"), 1);
        var sources = new[] { DynamicProbeCaptureScene(report.BuildHash, 2, Vector3.Zero, false),
            DynamicProbeCaptureScene(report.BuildHash, 2, new(4, .2f, .05f), false),
            DynamicProbeCaptureScene(report.BuildHash, 2, new(4, .2f, .05f), true) };

        VisibilityReject("runtime-gi-negative-source-revision", () => DynamicGiSource.Create(capture, original, recipe, -1, scope), "DYNAMIC_GI_SOURCE_REVISION");
        var changedTick = DynamicGiRebindTick(original, 11);
        var tickOnly = DynamicGiSource.Create(capture, changedTick, recipe, 1, scope);
        Check("runtime-gi-tick-not-dirty-content", tickOnly.SourceInputSha256 == unchanged.SourceInputSha256,
            "Changing only authoritative Tick does not invalidate the physical direct/emission Capture content.");
        long tick = 1;
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo; var definitions = new DynamicProbeRecipe();
            var applied = job.TryApply(session, session.Revision, display, "world", settings, effects,
                c => DynamicProbeCompose(c, initial.Probe, initial.Visibility, definitions), RenderTargetProfile.WindowsDeferred);
            Check("runtime-gi-indirect-only-receiver", applied.Applied && display.ToForwardFrameInput().Scene.Camera.LightIntensity == 0,
                applied.Diagnostics.FirstOrDefault()?.Code ?? "Main and additional output have only Probe diffuse/visibility; direct and emission are absent at the receiver.");
            DynamicProbeApplyTeardowns(applied.Application, report);
            var archive = DynamicProbeArchive(job.SaveCurrent(session), initial.Probe, initial.Visibility);
            job.SetDeferredLightingBatch(session, session.Revision, definitions.Main.Definition.WithParameter(definitions.Main.Gain, .8f),
                new Dictionary<string, RenderGBufferLightingDefinition> { ["indirect"] = definitions.Output.Definition.WithParameter(definitions.Output.Gain, .8f) });
            _ = session.Capture(display.ToForwardFrameInput()); var previous = session.ReadPipelineTensor("extracted");
            string previousDepth = initial.Visibility.DistanceCube.ContentSha256; int cooks = cooker.CookCount;

            using (var runtime = new DynamicGiRuntimeController(job, session, archive, recipe, budget, DynamicProbeStagingBytes,
                DynamicProbeHitchSlice(), backgroundOptions: worker))
            {
                Check("runtime-gi-unchanged-source-no-work", !runtime.ObserveSource(unchanged) && !runtime.ObserveSource(tickOnly),
                    "A current generation and a Tick-only update schedule no new Capture or self-feedback update.");
                string[] names = ["light", "emission", "door"];
                for (int i = 0; i < sources.Length; i++)
                {
                    var source = DynamicGiSource.Create(capture, sources[i], recipe, i + 2, scope);
                    Check("runtime-gi-dirty-" + names[i], runtime.ObserveSource(source), "Physical accepted Source changes mark the complete generation dirty.");
                    long publications = runtime.Inspect().PublishedGenerations;
                    var metric = new DynamicGiRuntimeMetric { Name = names[i] }; summary.Generations.Add(metric);
                    DynamicGiRuntimePoll(runtime, session, display, ++tick, s => s.PublishedGenerations == publications + 1 && s.Stage == DynamicGiRuntimeStage.Idle,
                        metric, report, summary);
                    archive = runtime.Archive; var observation = runtime.Inspect(); var receipt = observation.LastPublication;
                    Check("runtime-gi-strict-current-receipt-" + names[i], receipt is { CurrentSourceMatched: true, SnapshotLagAllowed: false }
                        && observation.PublishedSourceRevision == source.Revision,
                        "Strict publication records exact Capture content equality and the complete published Source revision.");
                    var frame = session.Capture(display.ToForwardFrameInput()); var current = session.ReadPipelineTensor("extracted");
                    var extra = session.ReadPipelineTensor(archive.Package.Deferred!.Outputs["indirect"].ResourceId);
                    var energy = DynamicGiEnergy(current); var oldEnergy = DynamicGiEnergy(previous);
                    int changed = Enumerable.Range(0, DynamicProbeWidth * DynamicProbeHeight).Count(p => Enumerable.Range(0, 3).Any(c => Math.Abs(current[p * 4 + c] - previous[p * 4 + c]) > 1e-5f));
                    Check("runtime-gi-pixel-response-" + names[i], changed > 0 && current.SequenceEqual(extra),
                        "Actual indirect-only GPU pixels and the related additional output react together to the runtime Source update.");
                    if (i == 0) Check("runtime-gi-linear-direct-response", oldEnergy.Sum() > 0 && Math.Abs(energy.Sum() / oldEnergy.Sum() - 2) < .001,
                        "With fixed geometry and zero emission, doubling the direct source Light doubles indirect-only receiver energy.");
                    if (i == 1) Check("runtime-gi-red-emission-response", energy[0] - oldEnergy[0] > 0 && energy[0] - oldEnergy[0] > 10 * Math.Max(0, energy[1] - oldEnergy[1]),
                        "The warm emission change adds predominantly red indirect energy with unchanged source direct lighting and geometry.");
                    string depth = archive.Visibilities.Single().DistanceCube.ContentSha256;
                    Check("runtime-gi-geometry-depth-response-" + names[i], i < 2 ? depth == previousDepth : depth != previousDepth,
                        "Lighting/emission edits keep the depth payload; actual opaque door motion updates its complete visibility generation.");
                    Check("runtime-gi-current-values-" + names[i], archive.Package.Deferred.Binding.Uniforms["acceptedGain"][0] == .8f
                        && archive.Package.Deferred.Outputs["indirect"].Binding.Uniforms["acceptedGain"][0] == .8f && cooker.CookCount == cooks,
                        "Automatic update rebases on accepted main/output values and reuses Cooked Shader products.");
                    metric.Publication = receipt; metric.ChangedPixels = changed; metric.Energy = energy;
                    File.WriteAllBytes(Path.Combine(output, names[i] + ".tpb"), archive.Save());
                    File.WriteAllBytes(Path.Combine(output, names[i] + ".rgba"), frame.ColorRgba);
                    previous = current; previousDepth = depth;
                }
                DynamicGiRuntimeCoalesce(runtime, session, capture, display, scope, recipe, ref tick, report, summary);
                archive = runtime.Archive;
                VisibilityReject("runtime-gi-clock-reversal", () => runtime.Advance(tick - 1, display), "DYNAMIC_GI_CLOCK");
                DynamicGiRuntimeCancel(runtime, session, capture, display, scope, recipe, ref tick, report, summary);
            }

            // Lag is a separate explicitly configured controller over the same accepted owner.
            using (var lagRuntime = new DynamicGiRuntimeController(job, session, archive, recipe, budget, DynamicProbeStagingBytes,
                DynamicProbeHitchSlice(), new(1, DynamicGiFreshness.AllowSnapshotLag, 8), worker))
            {
                var a = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 3, new(2, .1f, .025f), true), recipe, 20, scope);
                var b = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 4, new(2, .1f, .025f), true), recipe, 21, scope);
                lagRuntime.ObserveSource(a); _ = lagRuntime.Advance(++tick, display);
                lagRuntime.ObserveSource(b); var metric = new DynamicGiRuntimeMetric { Name = "explicit-lag" }; summary.Generations.Add(metric);
                DynamicGiRuntimePoll(lagRuntime, session, display, ++tick, s => s.PublishedGenerations == 1, metric, report, summary);
                var delayed = lagRuntime.Inspect(); metric.Publication = delayed.LastPublication;
                Check("runtime-gi-explicit-lag-receipt", delayed.LastPublication is { CurrentSourceMatched: false, SnapshotLagAllowed: true, SourceAgeTicks: > 0 and <= 8 }
                    && delayed.PublishedSourceRevision == a.Revision && delayed.Dirty,
                    "An explicitly delayed generation is identified as lagged, bounded by update-clock age, and leaves the latest Source dirty.");
                var next = new DynamicGiRuntimeMetric { Name = "lag-latest" }; summary.Generations.Add(next);
                DynamicGiRuntimePoll(lagRuntime, session, display, ++tick, s => s.PublishedGenerations == 2 && s.Stage == DynamicGiRuntimeStage.Idle,
                    next, report, summary);
                next.Publication = lagRuntime.Inspect().LastPublication;
                Check("runtime-gi-latest-after-lag", lagRuntime.Inspect() is { Dirty: false, PublishedSourceRevision: 21 }
                    && next.Publication is { CurrentSourceMatched: true, SnapshotLagAllowed: false },
                    "Latest-only pending work follows the lagged publication and converges to exact current content.");
                archive = lagRuntime.Archive;
                DynamicGiRuntimeAgeFailure(lagRuntime, session, capture, display, scope, recipe, ref tick, report, summary);
            }
            var finalFrame = session.Capture(display.ToForwardFrameInput()); var bytes = archive.Save(); File.WriteAllBytes(Path.Combine(output, "final.tpb"), bytes);
            using var cold = StaticProbePipelineAsset.Load(bytes).Package.CreateRenderer();
            try
            {
                Check("runtime-gi-owned-cold", cold.InspectColorHistory().All(h => !h.Valid && h.Frames == 0)
                    && cold.CaptureComposition(display, "world").ColorRgba.AsSpan().SequenceEqual(finalFrame.ColorRgba),
                    "The complete automatically accepted generation saves and reconstructs cold with identical RGBA output.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            summary.CookCountBefore = cooks; summary.CookCountAfter = cooker.CookCount;
            Check("runtime-gi-no-update-cook", cooker.CookCount == cooks, "All repeated runtime updates reuse the same owned Shader products.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("runtime-gi-native-recovery", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0 && !r.Poisoned),
            "Reported initial Capture, completed worker, retired display and cold owners have no live native resources or allocation.");
    }

    private static RenderSceneFrame DynamicGiRebindTick(RenderSceneFrame source, int tick)
    {
        var raw = source.ToForwardFrameInput(); var scene = raw.Scene; var b = new RenderSceneBuilder();
        foreach (var mesh in scene.Meshes) b.AddMesh(mesh);
        foreach (var material in scene.Materials) b.AddMaterial(material);
        foreach (var instance in scene.Instances) b.AddInstance(instance.SourceEntityId!, scene.Meshes[instance.MeshIndex].Id,
            scene.Materials[instance.MaterialIndex].Id, instance.World, instance.ObjectId, instance.CastShadow);
        return b.AddCamera("view", scene.Camera).BuildFrame(raw.Binding with { Tick = tick }, "view", profile: raw.Profile,
            shadowEnabled: raw.ShadowEnabled, instanced: raw.Instanced);
    }

    private static double[] DynamicGiEnergy(float[] values)
    {
        var energy = new double[3]; for (int p = 0; p < values.Length / 4; p++) for (int c = 0; c < 3; c++) energy[c] += values[p * 4 + c];
        return energy;
    }

    private static void DynamicGiRuntimeCoalesce(DynamicGiRuntimeController runtime, PipelineDevelopmentSession session,
        DevelopmentPipelinePackage capture, RenderSceneFrame display, DynamicGiScope scope, StaticSpecularProbeCaptureOptions recipe,
        ref long tick, PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        var a = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 2.5f, new(4, .2f, .05f), true), recipe, 5, scope);
        var b = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 3, new(4, .2f, .05f), true), recipe, 6, scope);
        var c = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 3.5f, new(4, .2f, .05f), true), recipe, 7, scope);
        long published = runtime.Inspect().PublishedGenerations, started = runtime.Inspect().StartedGenerations, revision = session.Revision;
        var heldBytes = runtime.Archive.Save(); var pixels = session.Capture(display.ToForwardFrameInput()).ColorRgba;
        _ = session.Draw(display.ToForwardFrameInput()); var warm = session.InspectColorHistory(); var oldHistory = session.ReadColorHistory("gi-completed");
        runtime.ObserveSource(a); _ = runtime.Advance(++tick, display); runtime.ObserveSource(b); runtime.ObserveSource(c);
        var metric = new DynamicGiRuntimeMetric { Name = "strict-coalesce" }; summary.Generations.Add(metric);
        DynamicGiRuntimePoll(runtime, session, display, ++tick, s => s.StartedGenerations >= started + 2 && s.PublishedGenerations == published,
            metric, report, summary);
        Check("runtime-gi-stale-old-warm", session.Revision == revision && runtime.Archive.Save().AsSpan().SequenceEqual(heldBytes)
            && session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(pixels)
            && oldHistory.SequenceEqual(session.ReadColorHistory("gi-completed"))
            && session.InspectColorHistory().Zip(warm).All(p => p.First.Valid && p.First.Generation == p.Second.Generation
                && p.First.ResetReason == p.Second.ResetReason && p.First.Frames >= p.Second.Frames),
            "Strict rejection of the superseded Capture keeps the entire accepted archive, pixels and warm History generation.");
        DynamicGiRuntimePoll(runtime, session, display, ++tick, s => s.PublishedGenerations == published + 1 && s.Stage == DynamicGiRuntimeStage.Idle,
            metric, report, summary);
        metric.Publication = runtime.Inspect().LastPublication;
        Check("runtime-gi-latest-only-coalesce", runtime.Inspect().StartedGenerations == started + 2 && runtime.Inspect().CoalescedSources >= 1
            && runtime.Inspect() is { Dirty: false, PublishedSourceRevision: 7 } && metric.Publication is { CurrentSourceMatched: true },
            "The active Source and one latest pending Source are retained; the intermediate Source never creates a third Capture.");
    }

    private static void DynamicGiRuntimeCancel(DynamicGiRuntimeController runtime, PipelineDevelopmentSession session,
        DevelopmentPipelinePackage capture, RenderSceneFrame display, DynamicGiScope scope, StaticSpecularProbeCaptureOptions recipe,
        ref long tick, PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        var source = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 5, new(1, 0, 0), false), recipe, 8, scope);
        var held = runtime.Archive.Save(); long revision = session.Revision; var pixels = session.Capture(display.ToForwardFrameInput()).ColorRgba;
        runtime.ObserveSource(source); _ = runtime.Advance(++tick, display); long started = Stopwatch.GetTimestamp();
        var changedScope = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 5, new(1, 0, 0), false),
            recipe, 9, scope with { CodeEpoch = scope.CodeEpoch + 1, BranchId = "runtime-gi-new-branch" });
        VisibilityReject("runtime-gi-scope-change-cancels", () => runtime.ObserveSource(changedScope), "DYNAMIC_GI_SCOPE_CHANGED");
        runtime.Cancel();
        var metric = new DynamicGiRuntimeMetric { Name = "scope-cancel", CancelMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds };
        summary.Generations.Add(metric); DynamicGiRuntimeWaitCleanup(runtime, session, display, metric, report, summary);
        Check("runtime-gi-cancel-keeps-old", runtime.Inspect().Stage == DynamicGiRuntimeStage.Canceled
            && runtime.Inspect().ReservedStagingPayloadBytes == 0 && session.Revision == revision
            && runtime.Archive.Save().AsSpan().SequenceEqual(held) && session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(pixels),
            "Cancellation is nonblocking, never publishes partial faces, and retains the accepted owner and complete saved generation.");
        VisibilityReject("runtime-gi-cancel-terminal", () => runtime.ObserveSource(source), "DYNAMIC_GI_CANCELED");
    }

    private static void DynamicGiRuntimeAgeFailure(DynamicGiRuntimeController runtime, PipelineDevelopmentSession session,
        DevelopmentPipelinePackage capture, RenderSceneFrame display, DynamicGiScope scope, StaticSpecularProbeCaptureOptions recipe,
        ref long tick, PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        var a = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 5, new(2, .1f, .025f), true), recipe, 22, scope);
        var b = DynamicGiSource.Create(capture, DynamicProbeCaptureScene(report.BuildHash, 6, new(2, .1f, .025f), true), recipe, 23, scope);
        var held = runtime.Archive.Save(); long revision = session.Revision;
        var pixels = session.Capture(display.ToForwardFrameInput()).ColorRgba;
        _ = session.Draw(display.ToForwardFrameInput()); var warm = session.InspectColorHistory();
        var history = session.ReadColorHistory("gi-completed");
        runtime.ObserveSource(a); _ = runtime.Advance(++tick, display);
        var metric = new DynamicGiRuntimeMetric { Name = "lag-age-rejected" }; summary.Generations.Add(metric);
        DynamicGiRuntimePoll(runtime, session, display, tick, s => s.Stage == DynamicGiRuntimeStage.Preparing, metric, report, summary);
        runtime.ObserveSource(b); tick += 9;
        DynamicGiRuntimePoll(runtime, session, display, tick, s => s.Code == "DYNAMIC_GI_SOURCE_AGE", metric, report, summary);
        Check("runtime-gi-age-reject-keeps-old-warm", session.Revision == revision && runtime.Archive.Save().AsSpan().SequenceEqual(held)
            && session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(pixels)
            && history.SequenceEqual(session.ReadColorHistory("gi-completed"))
            && session.InspectColorHistory().Zip(warm).All(p => p.First.Valid && p.First.Generation == p.Second.Generation
                && p.First.ResetReason == p.Second.ResetReason && p.First.Frames >= p.Second.Frames),
            "Commit rechecks a Source/clock change after preparation starts; exceeding the eight-tick lag policy preserves the accepted archive, GPU output and warm History.");
        runtime.Cancel(); DynamicGiRuntimeWaitCleanup(runtime, session, display, metric, report, summary);
    }

    private static void DynamicGiRuntimePoll(DynamicGiRuntimeController runtime, PipelineDevelopmentSession session,
        RenderSceneFrame display, long tick, Func<DynamicGiRuntimeObservation, bool> complete, DynamicGiRuntimeMetric metric,
        PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        var input = display.ToForwardFrameInput(); long started = Stopwatch.GetTimestamp();
        while (true)
        {
            long poll = Stopwatch.GetTimestamp(); var state = runtime.Advance(tick, display);
            if (metric.AdvanceMilliseconds.Count < 4096) metric.AdvanceMilliseconds.Add(Stopwatch.GetElapsedTime(poll).TotalMilliseconds);
            DynamicGiRuntimeCollect(state, report, summary);
            if (complete(state)) break;
            if (state.Stage is DynamicGiRuntimeStage.Failed or DynamicGiRuntimeStage.Canceled or DynamicGiRuntimeStage.Disposed)
                throw new RenderContractException(state.Code ?? "VERIFY_RUNTIME_GI_TERMINAL");
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 30) throw new RenderContractException("VERIFY_RUNTIME_GI_TIMEOUT");
            long draw = Stopwatch.GetTimestamp(); var normal = session.Draw(input);
            if (metric.DrawMilliseconds.Count < 4096) metric.DrawMilliseconds.Add(Stopwatch.GetElapsedTime(draw).TotalMilliseconds);
            DynamicGiRuntimeDrawMetric(normal, metric);
            if (normal.ColorRgba.Length != 0 || normal.Graph.Passes.Any(p => p.Id == "readback-pass"))
                throw new RenderContractException("VERIFY_RUNTIME_GI_NORMAL_TRANSFER");
            metric.NormalDraws++; Thread.Sleep(1);
        }
        metric.WaitMilliseconds += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Check("runtime-gi-normal-no-transfer-" + metric.Name + "-" + metric.NormalDraws, metric.NormalDraws > 0,
            "The accepted owner performed normal GPU Draws during background work; each Draw had zero returned image bytes/readback pass.");
    }

    private static void DynamicGiRuntimeWaitCleanup(DynamicGiRuntimeController runtime, PipelineDevelopmentSession session,
        RenderSceneFrame display, DynamicGiRuntimeMetric metric, PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        long started = Stopwatch.GetTimestamp(); var input = display.ToForwardFrameInput();
        while (!runtime.Completion.IsCompleted)
        {
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 30) throw new RenderContractException("VERIFY_RUNTIME_GI_CLEANUP_TIMEOUT");
            long draw = Stopwatch.GetTimestamp(); var normal = session.Draw(input);
            if (metric.DrawMilliseconds.Count < 4096) metric.DrawMilliseconds.Add(Stopwatch.GetElapsedTime(draw).TotalMilliseconds);
            DynamicGiRuntimeDrawMetric(normal, metric);
            if (normal.ColorRgba.Length != 0) throw new RenderContractException("VERIFY_RUNTIME_GI_CLEANUP_TRANSFER");
            metric.NormalDraws++; Thread.Sleep(1);
        }
        runtime.Completion.GetAwaiter().GetResult(); DynamicGiRuntimeCollect(runtime.Inspect(), report, summary);
    }

    private static void DynamicGiRuntimeDrawMetric(PipelineFrameCapture normal, DynamicGiRuntimeMetric metric)
    {
        metric.PeakDisplayAllocationBytes = Math.Max(metric.PeakDisplayAllocationBytes, normal.Resources.AllocationBytes);
        // PipelineFrameCapture timestamps cover the Post graph; Deferred source receipts are separate.
        if (normal.PassTimings.Length > 0 && normal.PassTimings.All(p => p.GpuMilliseconds.HasValue)
            && metric.PostGpuMilliseconds.Count < 4096)
            metric.PostGpuMilliseconds.Add(normal.PassTimings.Sum(p => p.GpuMilliseconds!.Value));
    }

    private static void DynamicGiRuntimeCollect(DynamicGiRuntimeObservation state, PipelineReport report, DynamicGiRuntimeSummary summary)
    {
        void Capture(DynamicProbeBackgroundObservation? capture)
        {
            if (capture is { Finished: true } && capture.Update?.CaptureResources is { } resources
                && summary.ResourceReceipts.Add("capture/" + capture.Update.SourceInputSha256)) report.Teardowns.Add(resources);
        }
        void Candidate(PreparedPipelineChangeObservation? candidate)
        {
            if (candidate is not { Finished: true } || !summary.ResourceReceipts.Add("candidate/" + candidate.ExpectedRevision)) return;
            if (candidate.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
            if (candidate.PreviousTeardown is { } prior) report.Teardowns.Add(prior);
        }
        Capture(state.LastCapture); Capture(state.Capture); Candidate(state.LastCandidate); Candidate(state.Candidate);
    }
}

internal sealed class DynamicGiRuntimeSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public int CookCountBefore { get; set; }
    public int CookCountAfter { get; set; }
    public List<DynamicGiRuntimeMetric> Generations { get; set; } = [];
    [JsonIgnore] public HashSet<string> ResourceReceipts { get; } = new(StringComparer.Ordinal);
    public string Scope { get; set; } = "One Windows CoreCLR 48x32 indirect-only receiver and 16px Capture room: automatic light/emission/opaque door generations, strict latest-only coalescing, explicit bounded lag and cancellation. Real GPU response and owned cold restoration are distinct from general GI quality or long-term 60 FPS. Timing samples are capped at 4096 per phase; no CPU/GPU timing is a pass threshold.";
}
internal sealed class DynamicGiRuntimeMetric
{
    public string Name { get; set; } = "";
    public DynamicGiPublicationReceipt? Publication { get; set; }
    public int ChangedPixels { get; set; }
    public double[] Energy { get; set; } = [];
    public long NormalDraws { get; set; }
    public double WaitMilliseconds { get; set; }
    public double CancelMilliseconds { get; set; }
    public List<double> AdvanceMilliseconds { get; set; } = [];
    public List<double> DrawMilliseconds { get; set; } = [];
    public List<double> PostGpuMilliseconds { get; set; } = [];
    public long PeakDisplayAllocationBytes { get; set; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DynamicGiRuntimeSummary))]
internal partial class DynamicGiRuntimeJson : JsonSerializerContext;
