#if ENABLE_PROBE_AUTHORING
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentAutomaticGiFixtureOptions(string CapturePackage, uint[] ObjectIds,
    Dictionary<string, string> MaterialRoles, long MinimumIntervalMilliseconds = 100,
    long MaximumSourceAgeMilliseconds = 0, long MaximumStagingBytes = 8 * 1024 * 1024, bool ReuseCaptureDevice = true);
internal sealed record DevelopmentAutomaticGiSample(string Phase, double Milliseconds, long Tick, long RenderEpoch,
    long Presents, Guid? ConnectionId, bool Preparing, DevAutomaticAssetObservation? Automatic);
internal sealed class DevelopmentAutomaticGiMeasurement
{
    public string CapturePackageSha256 { get; set; } = "";
    public string InitialArchiveSha256 { get; set; } = "";
    public string AcceptedArchiveSha256 { get; set; } = "";
    public string? RejectionCode { get; set; }
    public List<DevelopmentAutomaticGiSample> Samples { get; set; } = [];
    public List<DevelopmentStagedAssetTiming> StagedRequests { get; set; } = [];
    public string Scope { get; set; } = "One Windows CoreCLR Console, actual selected GravityGate ground and gate geometry, direct/emission-only Capture products, one complete Probe/visibility pair and shared 1920x1080 display. Tick/Present progress is manually interleaved for a hidden host; timing samples are bounded evidence, not a 60 FPS threshold or general GI quality certification.";
}

internal static class DevelopmentAutomaticGiProbe
{
    private const string GateEntity = "65000000-0000-4000-8000-000000000002";

    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<GameCheck> checks, List<string> captures, string? pipeline)
    {
        void Check(string name, bool passed, string detail = "")
        { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_AUTOMATIC_GI_PROBE_" + name); }
        if (config.Cpu || !config.GpuDisplay || config.Runtime != "CoreCLR" || pipeline is null || config.AutomaticGi is null)
            throw new GameException("DEV_AUTOMATIC_GI_PROBE_INPUTS");
        var options = JsonSerializer.Deserialize(DevelopmentProbePipelineAssets.ReadBounded(config.AutomaticGi, 16384),
            DevelopmentAutomaticGiEvidenceJson.Default.DevelopmentAutomaticGiFixtureOptions)
            ?? throw new GameException("DEV_AUTOMATIC_GI_PROBE_CONFIG");
        Check("automatic-explicit-actual-caster-selection", options.ObjectIds.Order().SequenceEqual(new uint[] { 2, 3 })
            && options.MaterialRoles.Count == 2 && options.MaterialRoles.GetValueOrDefault("gltf-material-1") == "room"
            && options.MaterialRoles.GetValueOrDefault("gltf-material-2") == "door" && options.MaximumSourceAgeMilliseconds == 0,
            "This representative fixture uses strict current-source publication and explicitly selects actual ground/gate; sphere and UI are excluded.");
        string capturePath = Path.GetFullPath(options.CapturePackage, Path.GetDirectoryName(config.AutomaticGi)!);
        var capture = DevelopmentPipelinePackage.Load(DevelopmentProbePipelineAssets.ReadBounded(capturePath, DevelopmentPipelinePackage.MaximumBytes));
        Check("automatic-owned-direct-capture-products", capture.Deferred is null && capture.MaterialPrograms is { } library
            && library.Defaults.ContainsKey("room") && library.Defaults.ContainsKey("door")
            && library.Programs.Values.All(p => p.Fragment.Resources.All(r => r.Kind != "textureCube")),
            "Explicit direct/emission products have no recursive Cube input; they are independent of the displayed TPB.");
        var original = StaticProbePipelineAsset.Load(DevelopmentProbePipelineAssets.ReadBounded(pipeline, StaticProbePipelineAsset.MaximumBytes));
        var sourceArchive = original;
        original = original.WithPipeline(original.Package.WithDeferredMemoryBudget(RenderDeferredPipelineDefinition.MaximumMemoryBudget));
        Check("automatic-explicit-1080p-budget-no-cook", original.Package.Deferred!.MemoryBudget == RenderDeferredPipelineDefinition.MaximumMemoryBudget
            && original.Package.Deferred.Lighting.Manifest.CacheKey == sourceArchive.Package.Deferred!.Lighting.Manifest.CacheKey
            && original.Package.ColorPipeline!.Inspect().Select(p => p.Id).SequenceEqual(sourceArchive.Package.ColorPipeline!.Inspect().Select(p => p.Id)),
            "The fixture explicitly authors a 256 MiB dedicated Deferred budget; defaults and upper limits are unchanged.");
        Check("automatic-owned-pair-history-fixture", original.Inspect().Version == 2 && original.Probes.Count == 1
            && original.Visibilities.Count == 1 && original.Package.Deferred is not null
            && original.Package.ColorPipeline!.InspectHistory().Length > 0);
        Check("automatic-idle-input", InputRouter.Read(config.Input).Frames.All(f => f.Events.Length == 0),
            "Idle fixed input prevents a goal-triggered gate change from being mistaken for a Tick-only source update.");
        var client = controller.Client;
        Check("automatic-public-provider-capability", client.Accepted.Capabilities.AutomaticAssetReload == true
            && client.Accepted.Capabilities.StagedAssetReload == true);
        var installed = client.Request("asset", asset: DevelopmentProbePipelineAssets.Candidate(original.Save(), client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
        Check("automatic-initial-archive-installed", installed.Status == "ok" && installed.AssetUpdate is { Applied: true });

        var measurement = new DevelopmentAutomaticGiMeasurement
        { CapturePackageSha256 = capture.PayloadSha256, InitialArchiveSha256 = original.ContentSha256 };
        var evidence = new List<string> { Path.Combine(client.RunnerOutput, "renderer-evidence") };
        using var host = new DevelopmentGameViewHost(config, controller, true);
        host.ProbeGpuReplacementRejection=config.ReuseGpuConnection;
        host.SetAutomaticGiPollingForProbe(false); host.DrainGpuPresentsForProbe();
        Check("automatic-initial-real-1080p-present", host.GpuObservation is
            { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        host.Click(DevelopmentGameViewHost.PlayId); host.WaitPending();
        long initialEpoch = client.CurrentView.RenderEpoch, initialTick = client.CurrentView.Game.Tick;
        Guid? firstConnection = host.GpuConnectionId; long firstPresents = host.GpuObservation!.PresentCount;
        bool firstProgress = false; long maximumFirstPresents = firstPresents;

        void Sample(string phase, Stopwatch timer)
        {
            if (controller.Client.LastStagedAssetTiming is { } timing && measurement.StagedRequests.Count < 512
                && (measurement.StagedRequests.Count == 0 || measurement.StagedRequests[^1].Sequence != timing.Sequence))
                measurement.StagedRequests.Add(timing);
            if (measurement.Samples.Count < 2048) measurement.Samples.Add(new(phase, timer.Elapsed.TotalMilliseconds,
                controller.Client.CurrentView.Game.Tick, controller.Client.CurrentView.RenderEpoch,
                host.GpuObservation?.PresentCount ?? 0, host.GpuConnectionId, host.AutomaticGiPending, host.AutomaticObservation));
        }
        void PumpAuto(string phase, long epoch, long publications, Action? progress = null)
        {
            var timer = Stopwatch.StartNew();
            while (controller.Client.CurrentView.RenderEpoch < epoch || host.AutomaticGiPending
                || (host.AutomaticObservation?.PublishedGenerations ?? 0) < publications)
            {
                // Exactly one client request at a time. Pausing the poll between iterations gives a safe
                // owner boundary for a real fixed Tick and shared Present on the hidden host.
                host.SetAutomaticGiPollingForProbe(true); host.TimerMessage();
                host.SetAutomaticGiPollingForProbe(false); host.WaitPending(); host.PumpMessages();
                if (host.LastError is not null) throw new GameException(host.LastError);
                progress?.Invoke(); Sample(phase, timer);
                if (timer.Elapsed > TimeSpan.FromSeconds(30)) throw new GameException("DEV_AUTOMATIC_GI_PROBE_TIMEOUT");
                if (controller.Client.CurrentView.Game.Phase == "playing") host.AdvanceGpuForProbe(1);
                Thread.Sleep(1);
            }
            host.SetAutomaticGiPollingForProbe(false); host.WaitPending(); host.DrainGpuPresentsForProbe();
        }

        PumpAuto("initial-actual-scene", initialEpoch + 1, 1, () =>
        {
            if (host.GpuConnectionId == firstConnection) maximumFirstPresents = Math.Max(maximumFirstPresents, host.GpuObservation!.PresentCount);
            if (client.CurrentView.RenderEpoch == initialEpoch && client.CurrentView.Game.Tick > initialTick
                && maximumFirstPresents > firstPresents) firstProgress = true;
        });
        var initialActual = DevelopmentProbePipelineAssets.Archive(client.Accepted);
        var initialObservation = host.AutomaticObservation!;
        Check("automatic-play-old-present-progress", firstProgress && maximumFirstPresents > firstPresents,
            "Play remains active and the old connection completes real Presents and accepted fixed ticks during background work.");
        Check("automatic-actual-geometry-publication", client.CurrentView.RenderEpoch == initialEpoch + 1
            && host.GpuConnectionId != firstConnection && initialObservation.PublishedGenerations == 1
            && initialObservation.CapturedSourceSha256 == initialObservation.CurrentSourceSha256
            && initialActual.Probes.Single().DiffuseProbe.Provenance.SourceInputSha256 == initialObservation.CapturedSourceSha256
            && initialActual.Visibilities.Single().DistanceCube.ContentSha256 != original.Visibilities.Single().DistanceCube.ContentSha256,
            "The selected current Runner geometry replaces the old fixed-room Depth/source generation in one complete Asset transaction.");
        Check("automatic-main-and-output-owned-generation", initialActual.Inspect().Bindings.All(b =>
            b.CubeSha256 == initialActual.Probes.Single().DiffuseProbe.DiffuseCube.ContentSha256
            || b.CubeSha256 == initialActual.Visibilities.Single().DistanceCube.ContentSha256)
            && initialActual.Package.Deferred!.Outputs.ContainsKey("indirect"));

        long heldEpoch = client.CurrentView.RenderEpoch, heldSourceRevision = initialObservation.SourceRevision;
        Guid? heldConnection = host.GpuConnectionId; byte[] heldArchive = initialActual.Save();
        long beforeTicks = client.CurrentView.Game.Tick;
        DevStagedAssetReply? tickOnly = null;
        for (int i = 0; i < 3; i++)
        {
            host.AdvanceGpuForProbe(16);
            tickOnly = client.StagedAssetCommand("automaticAssetPoll").GetAwaiter().GetResult();
        }
        Check("automatic-tick-only-no-self-update", tickOnly is { Status: "ok", Token: null, Automatic: { PublishedGenerations: 1 } }
            && tickOnly.Automatic.SourceRevision == heldSourceRevision && client.CurrentView.Game.Tick >= beforeTicks + 48
            && client.CurrentView.RenderEpoch == heldEpoch && host.GpuConnectionId == heldConnection
            && DevelopmentProbePipelineAssets.Archive(client.Accepted).Save().AsSpan().SequenceEqual(heldArchive),
            "Excluded sphere motion, Tick-only changes and the GI Asset's own manifest/RenderEpoch do not schedule another Capture.");

        var gateEdit = SetGate(client, false);
        Check("automatic-actual-gate-edit-accepted", gateEdit.Status == "ok"
            && !gateEdit.Snapshot.State.RuntimeScene.Boxes.Single(b => b.Id == GateEntity).Enabled);
        host.RefreshGpuForProbe();
        long gateTick = client.CurrentView.Game.Tick, gatePresents = host.GpuObservation!.PresentCount;
        Guid? gateConnection = host.GpuConnectionId; bool gateProgress = false;
        PumpAuto("gate-removed", heldEpoch + 1, 2, () =>
        {
            if (host.GpuConnectionId == gateConnection && client.CurrentView.RenderEpoch == heldEpoch
                && client.CurrentView.Game.Tick > gateTick && host.GpuObservation!.PresentCount > gatePresents) gateProgress = true;
        });
        var accepted = DevelopmentProbePipelineAssets.Archive(client.Accepted);
        Check("automatic-gate-source-and-depth-response", host.AutomaticObservation is { PublishedGenerations: 2 } gateObservation
            && gateObservation.CapturedSourceSha256 == gateObservation.CurrentSourceSha256
            && gateObservation.CapturedSourceSha256 != initialObservation.CapturedSourceSha256
            && accepted.Visibilities.Single().DistanceCube.ContentSha256 != initialActual.Visibilities.Single().DistanceCube.ContentSha256
            && client.CurrentView.RenderEpoch == heldEpoch + 1 && host.GpuConnectionId != gateConnection && gateProgress,
            "A Field4 edit changes the actual selected opaque gate and its Depth provenance while old shared display continues.");

        host.StopAutomaticForProbe(); host.Click(DevelopmentGameViewHost.PauseId); host.DrainGpuPresentsForProbe();
        heldEpoch = client.CurrentView.RenderEpoch; heldConnection = host.GpuConnectionId; heldArchive = accepted.Save();
        _ = SetGate(client, true); host.RefreshGpuForProbe();
        var readyClock = Stopwatch.StartNew(); DevStagedAssetReply prepared;
        do
        {
            prepared = client.StagedAssetCommand("automaticAssetPoll").GetAwaiter().GetResult();
            if (prepared.Status != "ok") throw new GameException(prepared.Code ?? "DEV_AUTOMATIC_GI_PROBE_PREPARE");
            if (prepared.Token is null) { host.RefreshGpuForProbe(); Thread.Sleep(1); }
            if (readyClock.Elapsed > TimeSpan.FromSeconds(30)) throw new GameException("DEV_AUTOMATIC_GI_PROBE_PREPARE_TIMEOUT");
        } while (prepared.Token is null);
        Check("automatic-private-candidate-no-publication", prepared.Preparation is not null
            && client.CurrentView.RenderEpoch == heldEpoch && host.GpuConnectionId == heldConnection);
        // Return to the accepted generation's geometry after a different complete Capture has entered
        // staged GPU preparation. The source proof must reject that old private candidate on polling.
        _ = SetGate(client, false); host.RefreshGpuForProbe();
        // The accepted geometry edit correctly resets appearance History. Warm that accepted owner
        // with one new diagnostic Tick before testing candidate rejection; capture of an unchanged
        // complete snapshot is cached and does not advance History.
        var warmed = client.Request("step").GetAwaiter().GetResult(); host.RefreshGpuForProbe();
        Dictionary<string, long> warmGenerations;
        using (var history = JsonDocument.Parse(warmed.Frame!.RendererObservationJson))
        {
            var caches = history.RootElement.GetProperty("temporalHistory").GetProperty("caches").EnumerateArray().ToArray();
            Check("automatic-accepted-owner-warm-before-reject", caches.All(h => h.GetProperty("frames").GetInt64() > 1));
            warmGenerations = caches.ToDictionary(h => h.GetProperty("id").GetString()!, h => h.GetProperty("generation").GetInt64());
        }
        var rejected = client.StagedAssetCommand("assetPoll", token: prepared.Token).GetAwaiter().GetResult();
        measurement.RejectionCode = rejected.Code;
        Check("automatic-staged-source-rechecked", rejected.Status == "rejected" && rejected.Code == "PROBE_CAPTURE_SOURCE_STALE",
            "Staged publication rechecks the accepted Source after geometry changed during candidate preparation.");
        Check("automatic-stale-pipeline-and-shared-owner-held", client.CurrentView.RenderEpoch == heldEpoch
            && host.GpuConnectionId == heldConnection && DevelopmentProbePipelineAssets.Archive(client.Accepted).Save().AsSpan().SequenceEqual(heldArchive)
            && host.GpuObservation is { PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        var stopped = client.Request("capture").GetAwaiter().GetResult(); host.RefreshGpuForProbe();
        using (var history = JsonDocument.Parse(stopped.Frame!.RendererObservationJson))
            Check("automatic-rejected-owner-history-warm", history.RootElement.GetProperty("temporalHistory").GetProperty("caches")
                .EnumerateArray().All(h => h.GetProperty("frames").GetInt64() > 1
                    && warmGenerations[h.GetProperty("id").GetString()!] == h.GetProperty("generation").GetInt64()));
        measurement.AcceptedArchiveSha256 = accepted.ContentSha256;
        File.WriteAllBytes(Path.Combine(config.Output, "automatic-accepted.tpb"), heldArchive);
        File.WriteAllText(Path.Combine(config.Output, "automatic-gi-measurement.json"),
            JsonSerializer.Serialize(measurement, DevelopmentAutomaticGiEvidenceJson.Default.DevelopmentAutomaticGiMeasurement), DevelopmentFormat.Utf8);

        Check("automatic-consumer-connection-strategy", config.ReuseGpuConnection
            ? host.GpuConnectionReplacements == 2 && host.GpuRetirements.Count == 0
                && host.GpuReplacementTimings.Count == 2 && host.GpuReplacementTimings.All(t => t.ConsumerCreatedAfter-t.ConsumerCreatedBefore==12)
            : host.GpuConnectionReplacements == 0 && host.GpuRetirements.Count == 2,
            "Reuse imports only 3 Images/memory/semaphore pairs per connection; Device and Swapchain survive both accepted GI generations.");
        if(config.ReuseGpuConnection)Check("automatic-replacement-wrong-retirement-rejected-old-imports-held",host.GpuReplacementRejectedChecks==1,
            "After private import, a wrong old connection ID rejects adoption while retaining old imports, resource counters and accepted view; the correct ID then commits.");
        string snapshot = DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot); int priorPid = client.ProcessId;
        host.Click(DevelopmentGameViewHost.RestartId); host.DrainGpuPresentsForProbe(); client = controller.Client;
        evidence.Add(Path.Combine(client.RunnerOutput, "renderer-evidence"));
        Check("automatic-exact-restart-saved-generation", client.ProcessId != priorPid && host.GpuConnectionId != heldConnection
            && DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot) == snapshot
            && DevelopmentProbePipelineAssets.Archive(client.Accepted).Save().AsSpan().SequenceEqual(heldArchive));
        Check("automatic-restart-real-1080p-zero-transfer", host.GpuObservation is
            { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 }
            && host.GdiScanlines == 0);
        string diagnostic = Path.Combine(config.Output, "automatic-restart-display");
        _ = host.CaptureGpuDiagnostic(diagnostic); captures.Add(diagnostic);
        host.Dispose();
        Check("automatic-all-consumer-native-and-nt-recovered", host.GpuRetirements.Count == (config.ReuseGpuConnection?2:4) && host.GpuRetirements.All(r =>
            r.Resources is { Live: 0, AllocationBytes: 0, DeviceDestroyed: true, IdleResult: 0 }
            && r.Resources.Created == r.Resources.Destroyed && r.Resources.NtHandlesOpened == r.Resources.NtHandlesClosed));
        foreach (string directory in evidence) VerifyRecovery(directory, checks);
        if(options.ReuseCaptureDevice)VerifyResidentCapture(evidence[0],checks);
    }

    private static DevReply SetGate(DevelopmentClient client, bool enabled)
    {
        var current = client.Synchronize().GetAwaiter().GetResult();
        var tx = new DevDataTransaction(Guid.NewGuid().ToString("D"), current.Snapshot.State.DataRevision,
            "Automatic GI actual gate fixture", [new(GateEntity, 4, "bool", enabled)]);
        var queued = client.Request("queueData", tx).GetAwaiter().GetResult();
        if (queued.Status != "ok") throw new GameException(queued.Code ?? "DEV_AUTOMATIC_GI_PROBE_DATA");
        var applied = client.Request("applyData").GetAwaiter().GetResult();
        if (applied.Status != "ok") throw new GameException(applied.Code ?? "DEV_AUTOMATIC_GI_PROBE_DATA");
        return applied;
    }

    private static void VerifyRecovery(string directory, List<GameCheck> checks)
    {
        void Check(string name, bool passed)
        { checks.Add(new(name, passed, directory)); if (!passed) throw new GameException("DEV_AUTOMATIC_GI_PROBE_" + name); }
        var final = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(directory, "renderer-dispose.json")),
            DevelopmentAutomaticGiEvidenceJson.Default.ForwardReloadObservation)!;
        Check("automatic-final-owner-recovered-" + final.AfterRenderEpoch, final.Resources is { Live: 0, AllocationBytes: 0, Poisoned: false }
            && final.Resources.Created == final.Resources.Destroyed && final.DeviceDestroyed && final.DeviceWaitIdleResult == 0);
        foreach (string file in Directory.GetFiles(directory, "gpu-producer-handles-*.json"))
        {
            var handles = JsonSerializer.Deserialize(File.ReadAllBytes(file), DevelopmentAutomaticGiEvidenceJson.Default.SharedGpuProducerObservation)!;
            Check("automatic-producer-handles-recovered-" + Path.GetFileName(file), handles.OutstandingSlots == 0
                && handles.ExportHandlesOpened == handles.ExportHandlesClosed && handles.ProcessHandlesOpened == handles.ProcessHandlesClosed);
        }
        string teardown = Path.Combine(directory, "automatic-gi-capture-teardown.json");
        if (File.Exists(teardown))
        {
            var resources = JsonSerializer.Deserialize(File.ReadAllBytes(teardown), DevelopmentAutomaticGiEvidenceJson.Default.ForwardNativeResources)!;
            Check("automatic-completed-capture-recovered", resources is { Live: 0, AllocationBytes: 0, Poisoned: false }
                && resources.Created == resources.Destroyed);
        }
        string captures = Path.Combine(directory, "automatic-gi-capture-teardowns.json");
        if (File.Exists(captures))
        {
            using var captureReceipts = JsonDocument.Parse(File.ReadAllBytes(captures));
            Check("automatic-recorded-capture-workers-recovered", captureReceipts.RootElement.EnumerateArray().All(ResourcesClean));
        }
        string contexts=Path.Combine(directory,"automatic-gi-capture-contexts.json");
        if(File.Exists(contexts))
        {
            using var owners=JsonDocument.Parse(File.ReadAllBytes(contexts));
            Check("automatic-resident-contexts-recovered",owners.RootElement.EnumerateArray().All(c=>!c.GetProperty("retained").GetBoolean()
                &&!c.GetProperty("busy").GetBoolean()&&c.GetProperty("retirements").EnumerateArray().All(r=>ResourcesClean(r.GetProperty("resources"))
                    &&r.GetProperty("deviceDestroyed").GetBoolean()&&r.GetProperty("deviceWaitIdleResult").GetInt32()==0)));
        }
        string ledger = Path.Combine(directory, "background-renderer-retirements.json");
        if (!File.Exists(ledger)) return;
        using var recorded = JsonDocument.Parse(File.ReadAllBytes(ledger));
        bool clean = recorded.RootElement.EnumerateArray().All(s => s.GetProperty("teardowns").EnumerateArray().All(ResourcesClean)
            && s.GetProperty("retirements").EnumerateArray().All(r => ResourcesClean(r.GetProperty("resources"))
                && r.GetProperty("observation").GetProperty("deviceDestroyed").GetBoolean()
                && r.GetProperty("observation").GetProperty("deviceWaitIdleResult").GetInt32() == 0));
        Check("automatic-background-candidates-and-old-owners-recovered", clean);
    }

    private static void VerifyResidentCapture(string directory,List<GameCheck> checks)
    {
        using var contexts=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,"automatic-gi-capture-contexts.json")));
        var entries=contexts.RootElement.EnumerateArray().ToArray();
        bool reused=entries.Length==1&&entries[0].GetProperty("createdRenderers").GetInt64()==1
            &&entries[0].GetProperty("reusedGenerations").GetInt64()>=2
            &&entries[0].GetProperty("retirements").GetArrayLength()==1;
        checks.Add(new("automatic-resident-capture-device-reused",reused,directory));
        if(!reused)throw new GameException("DEV_AUTOMATIC_GI_PROBE_RESIDENT_CAPTURE");
    }
    private static bool ResourcesClean(JsonElement resource) => resource.GetProperty("live").GetInt64() == 0
        && resource.GetProperty("allocationBytes").GetInt64() == 0
        && resource.GetProperty("created").GetInt64() == resource.GetProperty("destroyed").GetInt64()
        && !resource.GetProperty("poisoned").GetBoolean();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentAutomaticGiFixtureOptions))]
[JsonSerializable(typeof(DevelopmentAutomaticGiMeasurement))]
[JsonSerializable(typeof(ForwardReloadObservation))]
[JsonSerializable(typeof(SharedGpuProducerObservation))]
[JsonSerializable(typeof(ForwardNativeResources))]
internal partial class DevelopmentAutomaticGiEvidenceJson : JsonSerializerContext;
#else
namespace Engine.DebugConsole;
internal static class DevelopmentAutomaticGiProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<Engine.Gameplay.GameCheck> checks, List<string> captures, string? pipeline)
        => throw new Engine.Gameplay.GameException("DEV_AUTOMATIC_GI_CORECLR_CONSOLE_REQUIRED");
}
#endif
