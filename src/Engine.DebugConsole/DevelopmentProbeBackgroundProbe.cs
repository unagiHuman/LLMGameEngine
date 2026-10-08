#if ENABLE_PROBE_AUTHORING
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentProbeBackgroundSample(double ElapsedMilliseconds, long Tick, long RenderEpoch,
    long Presents, Guid? ConnectionId, bool Preparing, string? AttemptStatus);
internal sealed record DevelopmentProbeBackgroundMeasurement(double OperationMilliseconds, long PriorTick, long AcceptedTick,
    long PriorEpoch, long AcceptedEpoch, long PriorPresents, long MaximumOldConnectionPresents,
    bool EpochChangedBeforeCompletion, DevelopmentProbeBackgroundSample[] Samples);

internal static class DevelopmentProbeBackgroundProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<GameCheck> checks, List<string> captures, string? pipeline, string? manifest)
    {
        void Check(string name, bool passed, string detail = "")
        { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_PROBE_BACKGROUND_" + name); }
        if (config.Cpu || !config.GpuDisplay || config.Runtime != "CoreCLR" || pipeline is null) throw new GameException("DEV_PROBE_BACKGROUND_INPUTS");
        var original = StaticProbePipelineAsset.Load(DevelopmentProbePipelineAssets.ReadBounded(pipeline, StaticProbePipelineAsset.MaximumBytes));
        Check("background-owned-pair-fixture", original.Inspect().Version == 2 && original.Package.Deferred is not null
            && original.Package.ColorPipeline!.InspectHistory().Length > 0 && original.Probes.Count == 1);
        string authored = DevelopmentProbeAuthoringProbe.PrepareManifest(config, original, manifest);
        var client = controller.Client;
        Check("background-staged-capability", client.Accepted.Capabilities.StagedAssetReload == true);
        var installed = client.Request("asset", asset: DevelopmentProbePipelineAssets.Candidate(original.Save(), client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
        Check("background-initial-pipeline", installed.Status == "ok" && installed.AssetUpdate is { Applied: true });
        var evidence = new List<string> { Path.Combine(client.RunnerOutput, "renderer-evidence") };
        using var host = new DevelopmentGameViewHost(config, controller, false, null, null, authored);
        host.DrainGpuPresentsForProbe();
        Check("background-initial-1080p-present", host.GpuObservation is { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        host.SetProbeAuthoringField("x", "-1.8"); host.SetProbeAuthoringField("y", "-0.3"); host.SetProbeAuthoringField("z", "1");
        host.SetProbeAuthoringField("capture", "16"); host.SetProbeAuthoringField("diffuse", "3"); host.SetProbeAuthoringField("specular", "8");
        host.SetProbeAuthoringField("samples", "16"); host.SetProbeAuthoringField("near", "0.06"); host.SetProbeAuthoringField("far", "10");
        host.Click(DevelopmentGameViewHost.PlayId);
        var before = client.CurrentView; var priorConnection = host.GpuConnectionId; long priorPresents = host.GpuObservation!.PresentCount;
        var samples = new List<DevelopmentProbeBackgroundSample>(); long maximumOldPresents = priorPresents;
        bool earlyEpochChange = false, priorEpochDrawDuringPrepare = false;
        var clock = Stopwatch.StartNew(); host.BeginProbeAuthoringForProbe(true);
        while (host.ProbeAuthoringInProgress)
        {
            host.PumpMessages(); host.TimerMessage();
            var view = client.CurrentView; var presents = host.GpuObservation?.PresentCount ?? 0;
            bool committed = view.RenderEpoch == before.RenderEpoch + 1 && client.Accepted.AssetUpdate is { Applied: true };
            if (host.GpuConnectionId == priorConnection) maximumOldPresents = Math.Max(maximumOldPresents, presents);
            if (view.RenderEpoch == before.RenderEpoch && view.Game.Tick > before.Game.Tick && presents > priorPresents && host.ProbeAuthoringInProgress)
                priorEpochDrawDuringPrepare = true;
            if (view.RenderEpoch != before.RenderEpoch && !committed) earlyEpochChange = true;
            if (samples.Count < 2048) samples.Add(new(clock.Elapsed.TotalMilliseconds, view.Game.Tick, view.RenderEpoch,
                presents, host.GpuConnectionId, host.ProbeAuthoringInProgress, committed ? "applied" : host.LastProbeAuthoringAttempt?.Status));
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new GameException("DEV_PROBE_BACKGROUND_TIMEOUT");
            Thread.Sleep(1);
        }
        host.StopAutomaticForProbe(); host.Click(DevelopmentGameViewHost.PauseId); host.DrainGpuPresentsForProbe(); clock.Stop();
        var applied = client.Accepted; var updated = DevelopmentProbePipelineAssets.Archive(applied);
        Check("background-play-and-present-progress", priorEpochDrawDuringPrepare && maximumOldPresents > priorPresents
            && applied.Snapshot.State.Game.State.Tick > before.Game.Tick,
            "The actual old shared producer completed Presents and fixed ticks while the private Capture and native candidates prepared.");
        Check("background-no-early-asset-publication", !earlyEpochChange && !samples.Any(s => s.RenderEpoch != before.RenderEpoch && s.AttemptStatus != "applied"));
        Check("background-one-atomic-publication", host.LastError is null && host.LastProbeAuthoringAttempt is { Status: "applied" }
            && applied.Snapshot.State.RenderEpoch == before.RenderEpoch + 1 && host.GpuConnectionId != priorConnection
            && updated.ContentSha256 != original.ContentSha256
            && applied.Snapshot.State.CodeEpoch == before.CodeEpoch && applied.Snapshot.State.SimEpoch == before.SimEpoch);
        Check("background-complete-owned-pair", updated.Probes.Count == 1 && updated.Visibilities.Count == 1
            && updated.Save().AsSpan().SequenceEqual(Convert.FromBase64String(applied.Snapshot.State.Visual.Assets.Single(a => a.Kind == "render-pipeline").PayloadBase64)));
        Check("background-capture-recovered", host.LastProbeAuthoringAttempt!.CaptureTeardown is { Live: 0, AllocationBytes: 0, Poisoned: false } capture
            && capture.Created == capture.Destroyed);
        Check("background-shared-1080p-after-commit", host.GpuObservation is { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 }
            && host.GdiScanlines == 0);
        var measurement = new DevelopmentProbeBackgroundMeasurement(clock.Elapsed.TotalMilliseconds, before.Game.Tick, applied.Snapshot.State.Game.State.Tick,
            before.RenderEpoch, applied.Snapshot.State.RenderEpoch, priorPresents, maximumOldPresents, earlyEpochChange, samples.ToArray());
        File.WriteAllText(Path.Combine(config.Output, "probe-background-measurement.json"),
            JsonSerializer.Serialize(measurement, DevelopmentProbeBackgroundEvidenceJson.Default.DevelopmentProbeBackgroundMeasurement), DevelopmentFormat.Utf8);

        host.Click(DevelopmentGameViewHost.StepId); host.Click(DevelopmentGameViewHost.StepId); host.DrainGpuPresentsForProbe();
        var held = client.Accepted; var heldConnection = host.GpuConnectionId;
        string heldSnapshot = DevelopmentFormat.SnapshotJson(held.Snapshot), heldFrame = JsonSerializer.Serialize(held.Frame, DevelopmentJson.Default.DevFrameBundle);
        using (var observation = JsonDocument.Parse(held.Frame!.RendererObservationJson))
            Check("background-old-history-warm", observation.RootElement.GetProperty("temporalHistory").GetProperty("caches").EnumerateArray().All(h => h.GetProperty("frames").GetInt64() > 1));
        host.SetProbeAuthoringField("samples", "256"); host.BeginProbeAuthoringForProbe(true);
        clock.Restart();
        while (host.ProbeAuthoringInProgress)
        {
            host.PumpMessages(); host.TimerMessage();
            if (clock.Elapsed > TimeSpan.FromSeconds(15)) throw new GameException("DEV_PROBE_BACKGROUND_REJECTION_TIMEOUT");
            Thread.Sleep(1);
        }
        Check("background-budget-rejected-before-capture", host.LastProbeAuthoringAttempt is
            { Status: "rejected", Code: "PROBE_BAKE_BUDGET_CONVOLUTION", CaptureTeardown: null });
        Check("background-reject-held-full-warm-display", DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot) == heldSnapshot
            && JsonSerializer.Serialize(client.Accepted.Frame, DevelopmentJson.Default.DevFrameBundle) == heldFrame
            && client.CurrentView.RenderEpoch == held.Snapshot.State.RenderEpoch && host.GpuConnectionId == heldConnection
            && host.GpuObservation is { ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });

        int oldPid = client.ProcessId; host.Click(DevelopmentGameViewHost.RestartId); host.DrainGpuPresentsForProbe(); client = controller.Client;
        evidence.Add(Path.Combine(client.RunnerOutput, "renderer-evidence"));
        Check("background-restart-saved-pair", client.ProcessId != oldPid && host.GpuConnectionId != heldConnection
            && DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot) == heldSnapshot
            && DevelopmentProbePipelineAssets.Archive(client.Accepted).Save().AsSpan().SequenceEqual(updated.Save()));
        Check("background-restart-actual-1080p-present", host.GpuObservation is
            { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        string diagnostic = Path.Combine(config.Output, "background-restart-display");
        _ = host.CaptureGpuDiagnostic(diagnostic); captures.Add(diagnostic);
        host.Dispose();
        Check("background-consumer-native-and-nt-recovery", host.GpuRetirements.Count == 3 && host.GpuRetirements.All(r =>
            r.Resources is { Live: 0, AllocationBytes: 0, DeviceDestroyed: true, IdleResult: 0 }
            && r.Resources.Created == r.Resources.Destroyed && r.Resources.NtHandlesOpened == r.Resources.NtHandlesClosed));
        foreach (string directory in evidence)
        {
            var final = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(directory, "renderer-dispose.json")), DevelopmentProbeBackgroundEvidenceJson.Default.ForwardReloadObservation)!;
            Check("background-final-native-recovered-" + final.AfterRenderEpoch, final.Resources is { Live: 0, AllocationBytes: 0, Poisoned: false }
                && final.Resources.Created == final.Resources.Destroyed && final.DeviceDestroyed && final.DeviceWaitIdleResult == 0);
            using (var legacy = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "renderer-retirements.json"))))
                Check("background-legacy-retirements-recovered-" + final.AfterRenderEpoch, legacy.RootElement.EnumerateArray().All(r =>
                    r.GetProperty("resources").GetProperty("live").GetInt64() == 0
                    && r.GetProperty("resources").GetProperty("allocationBytes").GetInt64() == 0
                    && r.GetProperty("resources").GetProperty("created").GetInt64() == r.GetProperty("resources").GetProperty("destroyed").GetInt64()
                    && r.GetProperty("deviceDestroyed").GetBoolean() && r.GetProperty("deviceWaitIdleResult").GetInt32() == 0));
            foreach (string file in Directory.GetFiles(directory, "gpu-producer-handles-*.json"))
            {
                var handles = JsonSerializer.Deserialize(File.ReadAllBytes(file), DevelopmentProbeBackgroundEvidenceJson.Default.SharedGpuProducerObservation)!;
                Check("background-producer-nt-recovery-" + Path.GetFileName(directory) + "-" + Path.GetFileName(file),
                    handles.OutstandingSlots == 0 && handles.ExportHandlesOpened == handles.ExportHandlesClosed
                    && handles.ProcessHandlesOpened == handles.ProcessHandlesClosed);
            }
        }
        string retiredPath = Path.Combine(evidence[0], "background-renderer-retirements.json");
        using var retired = JsonDocument.Parse(File.ReadAllBytes(retiredPath));
        var receipts = retired.RootElement.EnumerateArray().SelectMany(s => s.GetProperty("retirements").EnumerateArray()).ToArray();
        Check("background-two-accepted-old-owners-recovered", receipts.Length == 2 && receipts.All(r =>
            r.GetProperty("resources").GetProperty("live").GetInt64() == 0 && r.GetProperty("resources").GetProperty("allocationBytes").GetInt64() == 0
            && r.GetProperty("resources").GetProperty("created").GetInt64() == r.GetProperty("resources").GetProperty("destroyed").GetInt64()
            && r.GetProperty("observation").GetProperty("deviceDestroyed").GetBoolean()
            && r.GetProperty("observation").GetProperty("deviceWaitIdleResult").GetInt32() == 0
            && r.GetProperty("sharing").GetProperty("outstandingSlots").GetInt32() == 0
            && r.GetProperty("sharing").GetProperty("exportHandlesOpened").GetInt64() == r.GetProperty("sharing").GetProperty("exportHandlesClosed").GetInt64()
            && r.GetProperty("sharing").GetProperty("processHandlesOpened").GetInt64() == r.GetProperty("sharing").GetProperty("processHandlesClosed").GetInt64()));
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(DevelopmentProbeBackgroundMeasurement))]
[JsonSerializable(typeof(ForwardReloadObservation))]
[JsonSerializable(typeof(SharedGpuProducerObservation))]
internal partial class DevelopmentProbeBackgroundEvidenceJson : JsonSerializerContext;
#else
namespace Engine.DebugConsole;
internal static class DevelopmentProbeBackgroundProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<Engine.Gameplay.GameCheck> checks, List<string> captures, string? pipeline, string? manifest)
        => throw new Engine.Gameplay.GameException("DEV_PROBE_AUTHORING_CORECLR_CONSOLE_REQUIRED");
}
#endif
