using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentAtmosphereFixtureConfiguration(string EngineRoot, AtmosphereParameters Parameters,
    AtmosphereIntegrationSettings? Settings = null, AtmosphereRuntimeOptions? Options = null,
    long Revision = 1, string? SourceRequestFile = null);
internal sealed record DevelopmentAtmosphereFixtureRequest(long Revision, AtmosphereParameters Parameters,
    AtmosphereIntegrationSettings? Settings = null);

/// <summary>Bounded representative Console exercise, not a long-term FPS/quality or NativeAOT certification.
/// The fixture's request file must be inside its fresh output directory; no user configuration is overwritten.</summary>
internal static class DevelopmentAtmosphereProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<GameCheck> checks, List<string> captures, string? pipeline)
    {
        void Check(string name, bool passed, string detail = "")
        { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_ATMOSPHERE_PROBE_" + name); }
        if (config.Cpu || !config.GpuDisplay || config.Runtime != "CoreCLR" || config.Atmosphere is null || pipeline is null)
            throw new GameException("DEV_ATMOSPHERE_PROBE_INPUTS");
        var fixture = JsonSerializer.Deserialize(DevelopmentProbePipelineAssets.ReadBounded(config.Atmosphere, 16384),
            DevelopmentAtmosphereEvidenceJson.Default.DevelopmentAtmosphereFixtureConfiguration)
            ?? throw new GameException("DEV_ATMOSPHERE_PROBE_CONFIG");
        if (fixture.SourceRequestFile is null) throw new GameException("DEV_ATMOSPHERE_PROBE_REQUEST_FILE_REQUIRED");
        string requestPath = Path.GetFullPath(fixture.SourceRequestFile, Path.GetDirectoryName(config.Atmosphere)!);
        if (!requestPath.StartsWith(Path.GetFullPath(config.Output) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new GameException("DEV_ATMOSPHERE_PROBE_PRIVATE_REQUEST_REQUIRED");
        void Request(long revision, AtmosphereParameters parameters)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(requestPath)!);
            File.WriteAllBytes(requestPath, JsonSerializer.SerializeToUtf8Bytes(new DevelopmentAtmosphereFixtureRequest(revision, parameters, fixture.Settings),
                DevelopmentAtmosphereEvidenceJson.Default.DevelopmentAtmosphereFixtureRequest));
        }
        Request(fixture.Revision, fixture.Parameters);
        Check("atmosphere-idle-fixed-input", InputRouter.Read(config.Input).Frames.All(frame => frame.Events.Length == 0));
        var client = controller.Client;
        Check("atmosphere-public-provider-discovery", client.Accepted.Capabilities.AutomaticAssetReload == true
            && client.Accepted.Capabilities.StagedAssetReload == true);
        var installed = client.Request("asset", asset: DevelopmentPipelineProbe.Candidate(DevelopmentPipelineProbe.ReadPayload(pipeline), client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
        Check("atmosphere-base-owned-pipeline", installed.Status == "ok" && installed.AssetUpdate is { Applied: true });
        using var host = new DevelopmentGameViewHost(config, controller, true);
        host.SetAutomaticGiPollingForProbe(false); host.DrainGpuPresentsForProbe();
        Check("atmosphere-initial-real-present", host.GpuObservation is
            { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        host.Click(DevelopmentGameViewHost.PlayId); host.WaitPending();
        long startEpoch = client.CurrentView.RenderEpoch, startTick = client.CurrentView.Game.Tick;
        Guid? firstConnection = host.GpuConnectionId;
        bool progress = false;
        void Pump(long epoch, long publications)
        {
            var timer = Stopwatch.StartNew();
            while (client.CurrentView.RenderEpoch < epoch || host.AutomaticGiPending
                || (host.AutomaticObservation?.PublishedGenerations ?? 0) < publications)
            {
                host.SetAutomaticGiPollingForProbe(true); host.TimerMessage();
                host.SetAutomaticGiPollingForProbe(false); host.WaitPending(); host.PumpMessages();
                if (host.LastError is not null) throw new GameException(host.LastError);
                if (host.AutomaticObservation is { Code: { } failure } failed)
                {
                    // A single small failure receipt keeps the actual authoring error from being masked
                    // by a later tape-frontier or generic timeout failure. Normal polling writes no file.
                    File.WriteAllText(Path.Combine(config.Output, "atmosphere-automatic-failure.json"),
                        JsonSerializer.Serialize(failed, DevelopmentJson.Default.DevAutomaticAssetObservation), DevelopmentFormat.Utf8);
                    throw new GameException(failure);
                }
                if (client.CurrentView.RenderEpoch == startEpoch && client.CurrentView.Game.Tick > startTick
                    && host.GpuConnectionId == firstConnection && host.GpuObservation?.PresentCount > 1) progress = true;
                if (timer.Elapsed > TimeSpan.FromSeconds(60)) throw new GameException("DEV_ATMOSPHERE_PROBE_TIMEOUT");
                if (client.CurrentView.RunMode != "playing") throw new GameException("DEV_ATMOSPHERE_PROBE_PLAYBACK_STOPPED");
                if (client.CurrentView.Game.Phase == "playing") host.AdvanceGpuForProbe(1);
                Thread.Sleep(1);
            }
            host.SetAutomaticGiPollingForProbe(false); host.WaitPending(); host.DrainGpuPresentsForProbe();
        }
        AtmospherePipelineAsset Accepted()
        {
            var asset = client.Accepted.Snapshot.State.Visual.Assets.Single(a => a.Kind == "render-pipeline");
            Check("atmosphere-encoding4-bound", asset.EncodingVersion == 4 && asset.LogicalBytes <= AtmospherePipelineAsset.MaximumBytes
                && asset.SourceSha256 == asset.CookedSha256);
            return AtmospherePipelineAsset.Load(Convert.FromBase64String(asset.PayloadBase64));
        }
        Pump(startEpoch + 1, 1); var first = Accepted(); Guid? secondConnection = host.GpuConnectionId;
        Check("atmosphere-background-old-play-present-progress", progress);
        Check("atmosphere-complete-source-and-shared-reconnect", first.Source.InputSha256 == new AtmosphereUpdateSource(fixture.Revision, fixture.Parameters, fixture.Settings).InputSha256
            && first.LegacyGeometryShadowDisabled && secondConnection != firstConnection
            && host.AutomaticObservation is { SnapshotLagAllowed: false } observation
            && observation.CapturedSourceSha256 == observation.CurrentSourceSha256);
        var energy2 = fixture.Parameters with { SolarIrradiance = fixture.Parameters.SolarIrradiance * 2f };
        Request(fixture.Revision + 1, energy2); Pump(startEpoch + 2, 2); var second = Accepted();
        Check("atmosphere-sun-sky-ibl-complete-second-generation", second.Source.InputSha256 != first.Source.InputSha256
            && second.ModelSourceSha256 != first.ModelSourceSha256 && second.SkySha256 != first.SkySha256
            && second.EnvironmentSha256 != first.EnvironmentSha256 && second.Package.PayloadSha256 != first.Package.PayloadSha256
            && second.DirectSunIrradiance == first.DirectSunIrradiance * 2f && host.GpuConnectionId != secondConnection);
        File.WriteAllBytes(Path.Combine(config.Output, "accepted-atmosphere.dpa"), second.Save());
        host.StopAutomaticForProbe(); host.Click(DevelopmentGameViewHost.PauseId); host.DrainGpuPresentsForProbe();
        long heldEpoch = client.CurrentView.RenderEpoch; Guid? heldConnection = host.GpuConnectionId;
        string heldVisual = client.CurrentView.VisualManifestSha256;
        Request(fixture.Revision + 2, energy2 with { SolarIrradiance = energy2.SolarIrradiance * 1.25f });
        var preparationClock = Stopwatch.StartNew(); DevStagedAssetReply prepared;
        do
        {
            prepared = client.StagedAssetCommand("automaticAssetPoll").GetAwaiter().GetResult();
            if (prepared.Status != "ok") throw new GameException(prepared.Code ?? "DEV_ATMOSPHERE_PROBE_PREPARATION");
            if (prepared.Token is null) { host.RefreshGpuForProbe(); Thread.Sleep(1); }
            if (preparationClock.Elapsed > TimeSpan.FromSeconds(60)) throw new GameException("DEV_ATMOSPHERE_PROBE_PREPARATION_TIMEOUT");
        } while (prepared.Token is null);
        Check("atmosphere-private-ready-not-published", client.CurrentView.RenderEpoch == heldEpoch && host.GpuConnectionId == heldConnection);
        Request(fixture.Revision + 3, fixture.Parameters);
        var rejected = client.StagedAssetCommand("assetPoll", token: prepared.Token).GetAwaiter().GetResult();
        Check("atmosphere-stale-exact-source-rejected", rejected.Status == "rejected"
            && rejected.Code is "ATMOSPHERE_RUNTIME_SOURCE_STALE" or "ATMOSPHERE_RUNTIME_REQUEST_IDENTITY");
        File.WriteAllText(requestPath, "{\"revision\":", DevelopmentFormat.Utf8);
        DevStagedAssetReply invalid; var cleanupClock = Stopwatch.StartNew();
        do
        {
            invalid = client.StagedAssetCommand("automaticAssetPoll").GetAwaiter().GetResult();
            if (invalid.Automatic?.Code == "DEV_ATMOSPHERE_CONFIG") break;
            if (cleanupClock.Elapsed > TimeSpan.FromSeconds(60)) throw new GameException("DEV_ATMOSPHERE_PROBE_CLEANUP_TIMEOUT");
            host.RefreshGpuForProbe(); Thread.Sleep(1);
        } while (true);
        Check("atmosphere-invalid-request-old-accepted-retained", invalid.Status == "ok" && invalid.Automatic?.Code == "DEV_ATMOSPHERE_CONFIG"
            && client.CurrentView.RenderEpoch == heldEpoch && client.CurrentView.VisualManifestSha256 == heldVisual
            && host.GpuConnectionId == heldConnection && Accepted().Save().AsSpan().SequenceEqual(second.Save()));
        var captured = client.Request("capture").GetAwaiter().GetResult(); host.RefreshGpuForProbe();
        Check("atmosphere-explicit-capture-available", captured.Status == "ok" && captured.Frame is { });
        host.Click(DevelopmentGameViewHost.PlayId); host.WaitPending(); host.AdvanceGpuForProbe(1); host.DrainGpuPresentsForProbe();
        Check("atmosphere-ordinary-display-image-zero", host.GpuObservation is { PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        host.StopAutomaticForProbe(); host.Click(DevelopmentGameViewHost.PauseId); host.DrainGpuPresentsForProbe();
        Check("atmosphere-consumer-connection-strategy", config.ReuseGpuConnection
            ? host.GpuConnectionReplacements == 2 && host.GpuRetirements.Count == 0
                && host.GpuReplacementTimings.Count == 2
                && host.GpuReplacementTimings[0].PreviousConnection == firstConnection
                && host.GpuReplacementTimings[0].Connection == secondConnection
                && host.GpuReplacementTimings[1].PreviousConnection == secondConnection
                && host.GpuReplacementTimings[1].Connection == heldConnection
                && host.GpuReplacementTimings.All(t => t.ConsumerCreatedAfter - t.ConsumerCreatedBefore == 12)
            : host.GpuConnectionReplacements == 0 && host.GpuReplacementTimings.Count == 0
                && host.GpuRetirements.Count == 2
                && host.GpuRetirements.Select(r => r.ConnectionId).SequenceEqual(new[] { firstConnection!.Value, secondConnection!.Value }),
            "Two accepted generations replace only the three image/memory/semaphore pairs on the same consumer Device, or retire exactly two complete consumers when reuse is disabled.");
        int oldPid = client.ProcessId; string snapshot = DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);
        host.Click(DevelopmentGameViewHost.RestartId); host.DrainGpuPresentsForProbe(); client = controller.Client;
        Check("atmosphere-exact-restart-complete-asset-shared-present", client.ProcessId != oldPid
            && DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot) == snapshot
            && Accepted().Save().AsSpan().SequenceEqual(second.Save()) && host.GpuConnectionId != heldConnection
            && host.GpuObservation is { PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        Guid restartedConnection = host.GpuConnectionId!.Value;
        host.Dispose();
        Check("atmosphere-consumer-native-and-handles-reclaimed", host.GpuRetirements.Count == (config.ReuseGpuConnection ? 2 : 4)
            && host.GpuRetirements.Count(r => r.ProducerProcessId == oldPid) == (config.ReuseGpuConnection ? 1 : 3)
            && host.GpuRetirements.Count(r => r.ProducerProcessId == client.ProcessId) == 1
            && host.GpuRetirements[^2].ConnectionId == heldConnection && host.GpuRetirements[^1].ConnectionId == restartedConnection
            && host.GpuRetirements.Sum(r => r.Resources.NtHandlesOpened) == 36
            && host.GpuRetirements.Sum(r => r.Resources.NtHandlesClosed) == 36
            && host.GpuRetirements.All(r => r.Resources is { Live: 0, AllocationBytes: 0, DeviceDestroyed: true, IdleResult: 0 }
                && r.Resources.Created == r.Resources.Destroyed && r.Resources.NtHandlesOpened == r.Resources.NtHandlesClosed
                && r.Resources.Submitted == r.Resources.Completed
                && r.Observation.PendingPresentCount == 0 && r.Observation.PresentFenceWaits == r.Observation.PresentFenceCompletions
                && r.Observation.QueuedPresentCount == r.Observation.PresentCount
                && r.Observation.ImageReadbackBytes == 0 && r.Observation.CpuImageTransferBytes == 0),
            "All four shared connections close their 36 NT handles; every consumer lifetime drains submission and Present, destroys its Device and returns native live/allocation counters to zero.");
        checks.Add(new("atmosphere-focused-scope", true,
            "Windows CoreCLR explicit Source file, two complete generations, stale/invalid old-owner retention, 1080p shared Present, exact Restart and consumer teardown; no continuous-weather, FPS or full graphics quality claim."));
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, IncludeFields = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevelopmentAtmosphereFixtureConfiguration))]
[JsonSerializable(typeof(DevelopmentAtmosphereFixtureRequest))]
internal partial class DevelopmentAtmosphereEvidenceJson : JsonSerializerContext;
