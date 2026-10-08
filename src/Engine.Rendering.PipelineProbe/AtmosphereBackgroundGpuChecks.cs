using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal sealed class AtmosphereBackgroundMetrics
{
    public string Scope { get; set; } = "96x64 CoreCLR/Native runtime fixture; offscreen owner, single candidate lane; timings include ordinary Draws during preparation and do not certify 60 FPS or shared Present.";
    public double InitialSynchronousApplyMilliseconds { get; set; }
    public double PrepareOwnerMilliseconds { get; set; }
    public double PreparationWallMilliseconds { get; set; }
    public double SetupAndValidationMilliseconds { get; set; }
    public double CommitOwnerMilliseconds { get; set; }
    public double CancelOwnerMilliseconds { get; set; }
    public int OldDraws { get; set; }
    public double OldDrawMedianMilliseconds { get; set; }
    public double OldDrawP95Milliseconds { get; set; }
    public double OldDrawMaximumMilliseconds { get; set; }
    public int BackgroundCookCount { get; set; }
    public int BackgroundCacheHits { get; set; }
}

[JsonSerializable(typeof(AtmosphereBackgroundMetrics))]
internal partial class AtmosphereBackgroundJson : JsonSerializerContext { }

internal static partial class Program
{
    internal static int AtmosphereBackgroundGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var metrics = new AtmosphereBackgroundMetrics();
        try
        {
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            AtmosphereBackgroundGpu(cooker, options["--shaders"], output, report, metrics);
            Check("background-atmosphere-scope", true, metrics.Scope + " No cloud/Shadow/MS quality or Console/SDK certification.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "timing.json"), JsonSerializer.Serialize(metrics, AtmosphereBackgroundJson.Default.AtmosphereBackgroundMetrics) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void AtmosphereBackgroundGpu(ShaderDevelopmentCooker cooker, string shaders, string output,
        PipelineReport report, AtmosphereBackgroundMetrics metrics)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var integration = new AtmosphereIntegrationSettings { ViewSamples = 16, SunSamples = 8 };
        var parameters = new AtmosphereParameters { ObserverAltitudeMetres = 1_000f, MetresPerWorldUnit = 100f,
            SunDirection = Vector3.Normalize(new Vector3(.2f, .65f, .73f)), SolarIrradiance = new Vector3(3f) };
        var recipe = new AtmosphereRuntimeOptions { SkyFaceSize = 4, DiffuseSize = 1, SpecularSize = 2, EnvironmentSamples = 8,
            MinimumIntervalTicks = 0, MaximumPreparedPayloadBytes = 64 * 1024 };
        using var controller = new AtmosphereRuntimeController(recipe);
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        var prepared = new List<PreparedAtmosphereUpdate>();
        using var callbackEntered = new ManualResetEventSlim(false); using var callbackRelease = new ManualResetEventSlim(false);
        int ownerThread = Environment.CurrentManagedThreadId;
        int sceneCallbackThread = 0, composeCallbackThread = 0;
        RenderSceneFrame? candidateScene = null;
        RenderSceneFrame SceneFactory(AtmospherePreparedBundle bundle)
        { sceneCallbackThread = Environment.CurrentManagedThreadId; return candidateScene = AtmosphereRuntimeScene(report.BuildHash, bundle); }
        PreparedAtmosphereUpdate Prepare(AtmosphereUpdateGeneration generation, bool invalid = false,
            Func<RenderAuthoringComposer, AtmospherePreparedBundle, RenderColor>? composeOverride = null)
        {
            var candidate = AtmosphereRuntimeAuthoring.PrepareUpdate(job, session, session.Revision, controller, generation,
                SceneFactory, "world", composeOverride ?? ((composer, bundle) =>
                {
                    Volatile.Write(ref composeCallbackThread, Environment.CurrentManagedThreadId);
                    return AtmosphereRuntimeCompose(composer, bundle, candidateScene!.Camera.Eye, invalid);
                }), RenderTargetProfile.WindowsLight);
            prepared.Add(candidate); return candidate;
        }
        void Await(PreparedAtmosphereUpdate update)
        {
            var clock = Stopwatch.StartNew();
            while (!update.Ready && !update.Completion.IsCompleted)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new RenderContractException("VERIFY_ATMOSPHERE_BACKGROUND_TIMEOUT");
                Thread.Sleep(1);
            }
        }
        void Retire(PreparedAtmosphereUpdate update)
        {
            update.Dispose();
            if (!update.Completion.Wait(TimeSpan.FromSeconds(30))) throw new RenderContractException("VERIFY_ATMOSPHERE_BACKGROUND_RETIRE_TIMEOUT");
        }
        static bool SameBits(float[] first, float[] second) => MemoryMarshal.AsBytes(first.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(second.AsSpan()));
        try
        {
            controller.ObserveSource(new(1, parameters, integration)); var first = AtmosphereRuntimeGpuReady(controller, 0);
            long initialStart = Stopwatch.GetTimestamp();
            var initial = AtmosphereRuntimeAuthoring.TryApply(job, session, session.Revision, controller, first, SceneFactory, "world",
                settings, effects, (composer, bundle) => AtmosphereRuntimeCompose(composer, bundle, candidateScene!.Camera.Eye), RenderTargetProfile.WindowsLight);
            metrics.InitialSynchronousApplyMilliseconds = Stopwatch.GetElapsedTime(initialStart).TotalMilliseconds;
            AtmosphereTeardowns(initial, report);
            Check("background-atmosphere-initial-complete", initial.Applied && ReferenceEquals(controller.Accepted, first.Bundle),
                string.Join(";", initial.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var firstScene = candidateScene!; var firstFrame = initial.Application!.Frame!;
            var firstTensors = AtmosphereRuntimeTensors.ToDictionary(id => id, session.ReadPipelineTensor, StringComparer.Ordinal);
            byte[] firstBytes = job.SaveCurrent(session);

            controller.ObserveSource(new(2, parameters with { SolarIrradiance = parameters.SolarIrradiance * 2f }, integration));
            var second = AtmosphereRuntimeGpuReady(controller, 1);
            int originalCooks = cooker.CookCount; long activeNative = session.Resources().Created;
            long preparing = Stopwatch.GetTimestamp(); var replacement = Prepare(second);
            metrics.PrepareOwnerMilliseconds = Stopwatch.GetElapsedTime(preparing).TotalMilliseconds;
            var secondScene = candidateScene!;
            Check("background-atmosphere-private-start-retains", ReferenceEquals(controller.Accepted, first.Bundle)
                && job.SaveCurrent(session).SequenceEqual(firstBytes) && session.Resources().Created == activeNative,
                "Neither owner preparation nor private worker start publishes direct sun, IBL, renderer or accepted bytes.");
            var drawTimes = new List<double>(); bool ordinaryZero = true;
            var bounded = Stopwatch.StartNew();
            do
            {
                long draw = Stopwatch.GetTimestamp(); var current = session.Draw(firstScene.ToForwardFrameInput());
                drawTimes.Add(Stopwatch.GetElapsedTime(draw).TotalMilliseconds);
                ordinaryZero &= current.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 };
                if (bounded.Elapsed > TimeSpan.FromSeconds(30)) throw new RenderContractException("VERIFY_ATMOSPHERE_BACKGROUND_DRAW_TIMEOUT");
                if (!replacement.Ready && !replacement.Completion.IsCompleted) Thread.Sleep(1);
            } while (!replacement.Ready && !replacement.Completion.IsCompleted);
            metrics.PreparationWallMilliseconds = Stopwatch.GetElapsedTime(preparing).TotalMilliseconds;
            var receipt = replacement.Inspect(); metrics.SetupAndValidationMilliseconds = receipt.PipelineChange.SetupAndValidationMilliseconds;
            metrics.BackgroundCookCount = receipt.CookCount; metrics.BackgroundCacheHits = receipt.CacheHits;
            metrics.OldDraws = drawTimes.Count; var sorted = drawTimes.Order().ToArray();
            metrics.OldDrawMedianMilliseconds = sorted[sorted.Length / 2];
            metrics.OldDrawP95Milliseconds = sorted[(int)Math.Floor((sorted.Length - 1) * .95)]; metrics.OldDrawMaximumMilliseconds = sorted[^1];
            Check("background-atmosphere-ready-gpu-proof", replacement.Ready && receipt.PipelineChange.Stage == PreparedPipelineChangeStage.Ready
                && !replacement.Completion.IsCompleted && ReferenceEquals(controller.Accepted, first.Bundle),
                receipt.PipelineChange.Code ?? "Complete private GPU proof waits for an explicit owner decision.");
            Check("background-atmosphere-old-draws-image-zero", ordinaryZero && drawTimes.Count > 0 && session.Resources().Created == activeNative,
                "The accepted owner draws while the private worker prepares, with no normal image readback or native creation on that owner.");
            Check("background-atmosphere-callback-threads", sceneCallbackThread == ownerThread
                && Volatile.Read(ref composeCallbackThread) != 0 && Volatile.Read(ref composeCallbackThread) != ownerThread,
                "SceneFactory runs on the execution owner; Compose runs on the dedicated private candidate thread.");
            Check("background-atmosphere-independent-cook-cache", cooker.CookCount == originalCooks && receipt.CookCount == 0 && receipt.CacheHits > 0,
                "The independent worker reuses bounded owned Cook products without mutating original counters or cooking identical programs for an E2 value/Cube update.");
            long committing = Stopwatch.GetTimestamp(); var committed = AtmosphereRuntimeAuthoring.TryCommitPrepared(session, controller, replacement);
            metrics.CommitOwnerMilliseconds = Stopwatch.GetElapsedTime(committing).TotalMilliseconds;
            Check("background-atmosphere-commit-complete-ack", committed.Applied && ReferenceEquals(controller.Accepted, second.Bundle)
                && controller.Inspect().AcceptedRequests == 2 && controller.ReadyGeneration is null,
                string.Join(";", committed.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            Reject("background-atmosphere-consumed-candidate", () => AtmosphereRuntimeAuthoring.TryCommitPrepared(session, controller, replacement));
            Retire(replacement);
            Check("background-atmosphere-old-owner-background-retirement", replacement.Inspect().PipelineChange is
                { Stage: PreparedPipelineChangeStage.Committed, Finished: true, PreviousTeardown: { Live: 0, AllocationBytes: 0 } },
                "Completion observes actual old-owner teardown after idle adoption, independently of CPU preparation completion.");
            var secondTensors = AtmosphereRuntimeTensors.ToDictionary(id => id, session.ReadPipelineTensor, StringComparer.Ordinal);
            AtmosphereRuntimeGpuOracles(firstTensors, secondTensors, firstScene, secondScene, first.Bundle, second.Bundle);
            var secondFrame = session.Capture(secondScene.ToForwardFrameInput());
            Check("background-atmosphere-validated-frame-consumed", secondFrame.ColorRgba.SequenceEqual(committed.Application!.Frame!.ColorRgba),
                "The new owner displays the exact complete GPU-validated candidate frame.");
            SaveCompositionCapture("background-first", firstFrame, report, output); SaveCompositionCapture("background-second", secondFrame, report, output);
            byte[] acceptedBytes = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "background-second.dpv"), acceptedBytes);
            var owned = DevelopmentPipelinePackage.Load(acceptedBytes);
            Check("background-atmosphere-owned-exact-ibl", CubePayload.Encode(owned.ColorPipeline!.SampleCubeAsset("user-runtime-environment", "runtimeDiffuse"))
                .SequenceEqual(CubePayload.Encode(second.Bundle.Environment.DiffuseCube)), "Owned saved composition carries the exact accepted second-generation IBL Cube.");
            using (var cold = owned.CreateRenderer())
            {
                try
                {
                    var frame = cold.CaptureComposition(secondScene, "world");
                    Check("background-atmosphere-owned-cold", frame.ColorRgba.SequenceEqual(secondFrame.ColorRgba)
                        && secondTensors.All(t => SameBits(t.Value, cold.ReadPipelineTensor(t.Key))),
                        "Fully owned compiler-free cold restoration matches all named HDR tensors and encoded RGBA.");
                }
                finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            }
            long acceptedRevision = session.Revision;
            void OldRetained(string name)
            {
                var frame = session.Capture(secondScene.ToForwardFrameInput());
                Check(name, ReferenceEquals(controller.Accepted, second.Bundle) && session.Revision == acceptedRevision
                    && job.SaveCurrent(session).SequenceEqual(acceptedBytes) && frame.ColorRgba.SequenceEqual(secondFrame.ColorRgba)
                    && secondTensors.All(t => SameBits(t.Value, session.ReadPipelineTensor(t.Key))),
                    "Rejected private work preserves the complete accepted bundle, owned current bytes, revision, every HDR tensor and RGBA.");
            }

            controller.ObserveSource(new(3, parameters with { SolarIrradiance = parameters.SolarIrradiance * 3f }, integration));
            var invalidGeneration = AtmosphereRuntimeGpuReady(controller, 2); var invalid = Prepare(invalidGeneration, invalid: true); Await(invalid);
            var rejected = AtmosphereRuntimeAuthoring.TryCommitPrepared(session, controller, invalid); Retire(invalid);
            Check("background-atmosphere-invalid-gpu-rejected", !rejected.Applied && invalid.Inspect().PipelineChange is
                { Stage: PreparedPipelineChangeStage.Failed, Finished: true, CandidateTeardown: { Live: 0, AllocationBytes: 0 } }
                && controller.Inspect().Stage == AtmosphereRuntimeStage.Failed,
                string.Join(";", rejected.Diagnostics.Select(d => d.Code)));
            OldRetained("background-atmosphere-failed-old-retained");

            controller.ObserveSource(new(4, parameters with { SolarIrradiance = parameters.SolarIrradiance * 4f }, integration));
            var staleGeneration = AtmosphereRuntimeGpuReady(controller, 3); var stale = Prepare(staleGeneration); Await(stale);
            controller.ObserveSource(new(5, parameters with { SolarIrradiance = parameters.SolarIrradiance * 5f }, integration));
            var staleResult = AtmosphereRuntimeAuthoring.TryCommitPrepared(session, controller, stale); Retire(stale);
            Check("background-atmosphere-stale-source-rejected", !staleResult.Applied
                && staleResult.Diagnostics.Any(d => d.Code == "ATMOSPHERE_RUNTIME_SOURCE_STALE")
                && stale.Inspect().PipelineChange is { Stage: PreparedPipelineChangeStage.Rejected, Finished: true },
                "A source notification after GPU preparation invalidates the exact lease before adoption and never acknowledges the newer Source.");
            OldRetained("background-atmosphere-stale-old-retained");

            var conflictingGeneration = AtmosphereRuntimeGpuReady(controller, 4); var conflict = Prepare(conflictingGeneration); Await(conflict);
            var currentPass = session.ExportColorPipeline().Passes.Single(p => p.Id == "user-runtime-air-transport");
            var identical = new RenderShaderDefinition(new object(), RenderShaderKind.Color, currentPass.Shader!.Program, currentPass.Uniforms, currentPass.Samples);
            session.SetParameters(session.Revision, currentPass.Id, identical); acceptedRevision = session.Revision;
            var conflictResult = AtmosphereRuntimeAuthoring.TryCommitPrepared(session, controller, conflict); Retire(conflict);
            Check("background-atmosphere-revision-conflict-rejected", !conflictResult.Applied
                && conflictResult.Diagnostics.Any(d => d.Code == "PIPELINE_REVISION_CONFLICT")
                && conflict.Inspect().PipelineChange is { Stage: PreparedPipelineChangeStage.Rejected, Finished: true },
                "Even a visually identical accepted value update invalidates the background Session CAS revision.");
            OldRetained("background-atmosphere-revision-old-retained");

            controller.ObserveSource(new(6, parameters with { SolarIrradiance = parameters.SolarIrradiance * 6f }, integration));
            var canceledGeneration = AtmosphereRuntimeGpuReady(controller, 5);
            var canceled = Prepare(canceledGeneration, composeOverride: (composer, bundle) =>
            {
                callbackEntered.Set();
                if (!callbackRelease.Wait(TimeSpan.FromSeconds(10))) throw new RenderContractException("VERIFY_ATMOSPHERE_CALLBACK_RELEASE_TIMEOUT");
                return AtmosphereRuntimeCompose(composer, bundle, candidateScene!.Camera.Eye);
            });
            if (!callbackEntered.Wait(TimeSpan.FromSeconds(10))) throw new RenderContractException("VERIFY_ATMOSPHERE_CALLBACK_ENTER_TIMEOUT");
            long canceling = Stopwatch.GetTimestamp(); canceled.Dispose(); metrics.CancelOwnerMilliseconds = Stopwatch.GetElapsedTime(canceling).TotalMilliseconds;
            Check("background-atmosphere-cancel-nonjoining", !canceled.Completion.IsCompleted
                && canceled.Inspect().PipelineChange.Stage == PreparedPipelineChangeStage.Canceled,
                "Cancellation returns while an explicit creator callback is still running; arbitrary callback code is not synchronously joined or forcibly interrupted.");
            controller.Cancel(); callbackRelease.Set(); Retire(canceled);
            Check("background-atmosphere-cancel-completion", canceled.Completion.IsCompleted
                && canceled.Inspect().PipelineChange is { Stage: PreparedPipelineChangeStage.Canceled, Finished: true },
                "After the callback yields, the same token cancels remaining Cook/package/GPU preparation and Completion observes actual retirement.");
            OldRetained("background-atmosphere-canceled-old-retained");
            var ordinary = session.Draw(secondScene.ToForwardFrameInput());
            Check("background-atmosphere-final-normal-image-zero", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "All diagnostic Capture reads are explicit; ordinary final accepted Draw transfers zero image bytes.");
        }
        finally
        {
            callbackRelease.Set();
            foreach (var update in prepared)
            {
                update.Dispose();
                if (!update.Completion.Wait(TimeSpan.FromSeconds(30))) throw new RenderContractException("VERIFY_ATMOSPHERE_BACKGROUND_CLEANUP_TIMEOUT");
                var observation = update.Inspect().PipelineChange;
                if (observation.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate);
                if (observation.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
            }
            session.Dispose(); report.Teardowns.Add(session.Resources());
        }
        Check("background-atmosphere-native-resources-returned", report.Teardowns.Count >= 6
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Initial/replaced, failed, stale, conflicted, cold and final GPU owners release every tracked native resource and allocation; canceled CPU-only callback creates none.");
    }
}
