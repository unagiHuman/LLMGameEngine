#if ENABLE_PROBE_AUTHORING
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal static class DevelopmentProbeAuthoringProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<GameCheck> checks, List<string> captures, string? pipeline, string? manifest)
    {
        void Check(string name, bool passed, string detail = "")
        { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_PROBE_AUTHORING_" + name); }
        if (config.Cpu || !config.GpuDisplay || pipeline is null) throw new GameException("DEV_PROBE_AUTHORING_INPUTS");
        string catalog = Engine.Rendering.RenderingAuthoringCatalog.Write();
        Check("authoring-discoverable-bounded-catalog", DevelopmentFormat.Utf8.GetByteCount(catalog) < 32768
            && Engine.Rendering.RenderingAuthoringCatalog.Entries.Count(entry => entry.PublicApi.Contains("StaticProbeAuthoringJob.Inspect/Bake")) == 2);
        var original = StaticProbePipelineAsset.Load(DevelopmentProbePipelineAssets.ReadBounded(pipeline, StaticProbePipelineAsset.MaximumBytes));
        Check("authoring-owned-deferred-history-fixture", original.Inspect().Version == 2 && original.Package.Deferred is not null
            && original.Package.ColorPipeline!.InspectHistory().Length > 0 && original.Probes.Count == 1);
        string authored = PrepareManifest(config, original, manifest);
        var authorManifest = JsonSerializer.Deserialize(File.ReadAllBytes(authored), DevelopmentProbeAuthoringJson.Default.DevelopmentProbeAuthoringManifest)!;
        string source = Path.GetFullPath(authorManifest.Files[0], Path.GetDirectoryName(authored)!);
        byte[] sourceBytes = File.ReadAllBytes(source);
        var client = controller.Client;
        string Game(DevReply reply) => JsonSerializer.Serialize(reply.Snapshot.State.Game, GameJson.Default.GameSave);
        long[] History(DevReply reply)
        {
            using var json = JsonDocument.Parse(reply.Frame!.RendererObservationJson);
            return json.RootElement.GetProperty("temporalHistory").GetProperty("caches").EnumerateArray()
                .Select(value => value.GetProperty("frames").GetInt64()).ToArray();
        }
        void Owned(DevReply reply, StaticProbePipelineAsset expected, string tag)
        {
            var asset = reply.Snapshot.State.Visual.Assets.Single(a => a.Kind == "render-pipeline");
            using var observation = JsonDocument.Parse(reply.Frame!.RendererObservationJson);
            Check("authoring-complete-owned-pair-" + tag, asset.EncodingVersion == 3 && asset.SourceSha256 == expected.ContentSha256
                && asset.CookedSha256 == expected.ContentSha256 && Convert.FromBase64String(asset.PayloadBase64).AsSpan().SequenceEqual(expected.Save())
                && observation.RootElement.GetProperty("probePipeline").GetRawText()
                    == JsonSerializer.Serialize(expected.Inspect(), DevelopmentProbePipelineJson.Default.StaticProbePipelineAssetInspection));
        }
        var initial = client.Accepted;
        var applied = client.Request("asset", asset: DevelopmentProbePipelineAssets.Candidate(original.Save(), initial.Snapshot.State.RenderEpoch)).GetAwaiter().GetResult();
        Check("authoring-initial-owned-pipeline", applied.Status == "ok" && applied.AssetUpdate is { Applied: true }
            && Game(applied) == Game(initial) && applied.Snapshot.State.RenderEpoch == initial.Snapshot.State.RenderEpoch + 1);
        using var host = new DevelopmentGameViewHost(config, controller, false, null, null, authored);
        host.DrainGpuPresentsForProbe();
        Check("authoring-initial-shared-present", host.HasNativeWindow && host.GpuObservation is
            { Width: 1920, Height: 1080, PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        controller.Play().GetAwaiter().GetResult(); host.RefreshGpuForProbe(); client = controller.Client;
        for (int i = 0; i < 3; i++) host.AdvanceGpuForProbe(1);
        host.DrainGpuPresentsForProbe(); host.Click(DevelopmentGameViewHost.PauseId);
        var held = client.Accepted;
        Check("authoring-initial-history-warm", History(held).All(value => value > 1));
        string state = DevelopmentFormat.SnapshotJson(held.Snapshot), frame = JsonSerializer.Serialize(held.Frame, DevelopmentJson.Default.DevFrameBundle);
        var history = History(held); long epoch = held.Snapshot.State.RenderEpoch; var connection = host.GpuConnectionId;
        int exchanges = client.Exchanges.Count;
        bool Held() => client.Exchanges.Count == exchanges && DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot) == state
            && JsonSerializer.Serialize(client.Accepted.Frame, DevelopmentJson.Default.DevFrameBundle) == frame
            && History(client.Accepted).SequenceEqual(history) && host.GpuConnectionId == connection && client.CurrentView.RenderEpoch == epoch;
        void Fields(string x, string y, string z, string size, string near, string far)
        {
            host.SetProbeAuthoringField("x", x); host.SetProbeAuthoringField("y", y); host.SetProbeAuthoringField("z", z);
            host.SetProbeAuthoringField("capture", size); host.SetProbeAuthoringField("near", near); host.SetProbeAuthoringField("far", far);
            host.SetProbeAuthoringField("samples", "16");
        }
        host.SetProbeAuthoringField("near", "NaN"); bool malformed = false;
        try { host.Click(DevelopmentGameViewHost.InspectProbeId); } catch (GameException) { malformed = true; }
        Check("authoring-invalid-number-recorded-old-warm", malformed && host.LastProbeAuthoringAttempt is
            { Status: "rejected", Code: "DEV_PROBE_AUTHORING_NUMBER_near", CaptureTeardown: null } && Held());
        Fields("-0.045", "1.2", "1", "16", "0.05", "12");
        host.Click(DevelopmentGameViewHost.InspectProbeId);
        Check("authoring-cpu-near-clearance", host.LastProbeAuthoringAttempt is
            { Status: "inspected", CaptureTeardown: null, BakeTimings: null, Inspection: { Succeeded: true, Placement: { NearClipRisk: true, NearestSurfaceDistance: > .024 and < .026 } } }
            && Held(), "Inspect returns the actual triangle clearance warning without Capture, asset transport or accepted state changes.");
        host.SetProbeAuthoringField("samples", "256");
        bool rejected = false;
        try { host.Click(DevelopmentGameViewHost.BakeProbeId); } catch (GameException) { rejected = true; }
        Check("authoring-budget-before-gpu-old-warm", rejected && host.LastProbeAuthoringAttempt is
            { Status: "rejected", Code: "PROBE_BAKE_BUDGET_CONVOLUTION", CaptureTeardown: null, Inspection: { BudgetCode: "PROBE_BAKE_BUDGET_CONVOLUTION" } }
            && Held(), "Author budget rejection constructs no Capture owner and retains the complete old warm owner.");
        Fields("-2", "-0.3", "1", "32", "0.06", "10");
        host.Click(DevelopmentGameViewHost.InspectProbeId);
        Check("authoring-cpu-changed-recipe", host.LastProbeAuthoringAttempt is
            { Status: "inspected", CaptureTeardown: null, Inspection: { Succeeded: true, Placement: { NearClipRisk: false, CaptureSize: 32 }, Estimate: { TotalCaptureFaces: 6, TotalCapturePixels: 6144 } } }
            && Held());
        host.Click(DevelopmentGameViewHost.BakeProbeId); host.DrainGpuPresentsForProbe();
        var changed = client.Accepted; var candidate = DevelopmentProbePipelineAssets.Archive(changed);
        Check("authoring-one-pair-one-transaction", host.LastError is null && host.LastProbeAuthoringAttempt is { Status: "applied" }
            && changed.Snapshot.State.RenderEpoch == epoch + 1 && client.Exchanges.Skip(exchanges).Count(value => value.Action == "asset") == 1
            && Game(changed) == Game(held) && changed.Snapshot.State.CodeEpoch == held.Snapshot.State.CodeEpoch
            && changed.Snapshot.State.SimEpoch == held.Snapshot.State.SimEpoch && host.GpuConnectionId != connection);
        var recipe = candidate.Probes.Single().DiffuseOptions;
        Check("authoring-position-size-near-far-owned", recipe.Position == new System.Numerics.Vector3(-2, -.3f, 1)
            && recipe.CaptureSize == 32 && recipe.NearPlane == .06f && recipe.FarPlane == 10
            && candidate.Visibilities.Single().CaptureSize == 32 && candidate.ContentSha256 != original.ContentSha256);
        var attempt = host.LastProbeAuthoringAttempt!;
        Check("authoring-shared-capture-wall-and-teardown", attempt.CaptureTeardown is
            { Live: 0, AllocationBytes: 0, Poisoned: false } resources && resources.Created == resources.Destroyed
            && attempt.BakeTimings is { CaptureMilliseconds: > 0, TotalMilliseconds: > 0 }
            && attempt.TotalMilliseconds > 0 && attempt.CandidateArchiveSha256 == candidate.ContentSha256,
            "The persisted attempt names the unique shared Capture teardown and observed synchronous wall; no frame deadline is claimed.");
        Owned(changed, candidate, "changed");
        Check("authoring-changed-normal-present", host.GpuObservation is { PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        host.Click(DevelopmentGameViewHost.StepId); host.Click(DevelopmentGameViewHost.StepId); host.DrainGpuPresentsForProbe();
        held = client.Accepted; state = DevelopmentFormat.SnapshotJson(held.Snapshot); frame = JsonSerializer.Serialize(held.Frame, DevelopmentJson.Default.DevFrameBundle);
        history = History(held); epoch = held.Snapshot.State.RenderEpoch; connection = host.GpuConnectionId; exchanges = client.Exchanges.Count;
        Check("authoring-changed-history-warm", history.All(value => value > 1));
        try
        {
            File.WriteAllBytes(source, sourceBytes.Concat(DevelopmentFormat.Utf8.GetBytes("\nthis is an intentional invalid C# candidate\n")).ToArray());
            rejected = false;
            try { host.Click(DevelopmentGameViewHost.BakeProbeId); } catch (GameException) { rejected = true; }
            Check("authoring-csharp-failure-old-warm", rejected && host.LastProbeAuthoringAttempt is
                { Status: "rejected", Code: "DEV_PROBE_AUTHORING_COMPILE", CaptureTeardown: null } failure
                && failure.CompilerDiagnostics.Any(value => value.Severity == "Error" && value.Line > 0 && value.File == source)
                && Held(), "Location-bearing C# errors reject the private candidate before Capture and preserve old Snapshot, frame, History, Epoch and Present connection.");
        }
        finally { File.WriteAllBytes(source, sourceBytes); }
        Fields("-1.8", "-0.3", "1", "16", "0.07", "11");
        host.Click(DevelopmentGameViewHost.BakeProbeId); host.DrainGpuPresentsForProbe();
        var repaired = client.Accepted; var restoredArchive = DevelopmentProbePipelineAssets.Archive(repaired);
        Check("authoring-repaired-module-retry", host.LastError is null && host.LastProbeAuthoringAttempt is { Status: "applied" }
            && repaired.Snapshot.State.RenderEpoch == epoch + 1 && client.Exchanges.Skip(exchanges).Count(value => value.Action == "asset") == 1
            && Game(repaired) == Game(held) && host.GpuConnectionId != connection && File.ReadAllBytes(source).AsSpan().SequenceEqual(sourceBytes));
        Owned(repaired, restoredArchive, "retry");
        string save = Path.Combine(config.Output, "probe-authoring-snapshot.json"); DevelopmentFormat.WriteSnapshot(save, repaired.Snapshot);
        var saved = DevelopmentFormat.ReadSnapshot(save);
        Check("authoring-complete-snapshot-saved", DevelopmentFormat.SnapshotJson(saved) == DevelopmentFormat.SnapshotJson(repaired.Snapshot)
            && new FileInfo(save).Length <= DevelopmentFormat.MaximumBytes);
        using (var peer = controller.StartPeer(saved).GetAwaiter().GetResult())
        {
            var cold = peer.Synchronize().GetAwaiter().GetResult(); Owned(cold, restoredArchive, "cold-peer");
            Check("authoring-independent-cold-restore", peer.ProcessId != client.ProcessId
                && DevelopmentFormat.SnapshotJson(cold.Snapshot) == DevelopmentFormat.SnapshotJson(saved)
                && History(cold).All(value => value == 1) && cold.Frame!.Key.ColorSha256 == repaired.Frame!.Key.ColorSha256);
            _ = peer.Request("exit").GetAwaiter().GetResult();
        }
        string coldDirectory = Path.Combine(config.Output, "authoring-retry-cold-display");
        string coldDisplay = host.CaptureGpuDiagnostic(coldDirectory); captures.Add(coldDirectory);
        int pid = client.ProcessId; connection = host.GpuConnectionId; state = DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);
        host.Click(DevelopmentGameViewHost.RestartId); host.DrainGpuPresentsForProbe(); client = controller.Client;
        Check("authoring-exact-restart-present", client.ProcessId != pid && host.GpuConnectionId != connection
            && DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot) == state
            && host.GpuObservation is { PresentCount: > 0, ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        Owned(client.Accepted, restoredArchive, "restart");
        string restartDirectory = Path.Combine(config.Output, "authoring-restart-cold-display");
        Check("authoring-restart-cold-rgba", host.CaptureGpuDiagnostic(restartDirectory) == coldDisplay,
            "Compare identical cold accumulation schedules; warm history pixels are not part of the Snapshot."); captures.Add(restartDirectory);
        Check("authoring-normal-zero-transfer", host.GdiScanlines == 0 && host.GpuObservation is { ImageReadbackBytes: 0, CpuImageTransferBytes: 0 });
        host.Dispose();
        Check("authoring-all-shared-consumers-reclaimed", host.GpuRetirements.Count == 4 && host.GpuRetirements.All(value =>
            value.Resources is { Live: 0, AllocationBytes: 0, DeviceDestroyed: true, IdleResult: 0 }
            && value.Resources.Created == value.Resources.Destroyed && value.Resources.NtHandlesOpened == value.Resources.NtHandlesClosed));
    }

    internal static string PrepareManifest(DevelopmentConfiguration config, StaticProbePipelineAsset original, string? supplied)
    {
        DevelopmentProbeAuthoringManifest manifest; string folder;
        if (supplied is null)
        {
            folder = Path.Combine(config.Root, "assets", "probe-authoring");
            manifest = new("ProbeAuthoringExamples.FixedRoomProbeAuthor", ["FixedRoomProbeAuthor.cs"], original.Probes.Single().DiffuseProbe.Id,
                new(new(100000, 10000, 65536), new(65536, 131072), 196608));
        }
        else
        {
            supplied = Path.GetFullPath(supplied); folder = Path.GetDirectoryName(supplied)!;
            manifest = JsonSerializer.Deserialize(DevelopmentProbePipelineAssets.ReadBounded(supplied, 65536),
                DevelopmentProbeAuthoringJson.Default.DevelopmentProbeAuthoringManifest) ?? throw new GameException("DEV_PROBE_AUTHORING_MANIFEST");
        }
        string target = Path.Combine(config.Output, "editable-probe-author"); Directory.CreateDirectory(target);
        string[] copied = manifest.Files.Select((file, index) =>
        {
            string name = index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + "-" + Path.GetFileName(file);
            File.Copy(Path.GetFullPath(file, folder), Path.Combine(target, name), false); return name;
        }).ToArray();
        string output = Path.Combine(target, "author.json");
        File.WriteAllText(output, JsonSerializer.Serialize(manifest with { Files = copied },
            DevelopmentProbeAuthoringJson.Default.DevelopmentProbeAuthoringManifest) + "\n", DevelopmentFormat.Utf8);
        return output;
    }
}
#else
namespace Engine.DebugConsole;
internal static class DevelopmentProbeAuthoringProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<Engine.Gameplay.GameCheck> checks, List<string> captures, string? pipeline, string? manifest)
        => throw new Engine.Gameplay.GameException("DEV_PROBE_AUTHORING_CORECLR_CONSOLE_REQUIRED");
}
#endif
