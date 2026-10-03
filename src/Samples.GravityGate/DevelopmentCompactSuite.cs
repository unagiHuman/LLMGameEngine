using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;

namespace Samples.GravityGate;

public sealed record DevelopmentCompactSizes(int MaximumJsonLineBytes, int TapeFrames, int JournalRows,
    int NativeLedgerRows, int Width, int Height, int ShadowWidth, int ShadowHeight,
    int GameSaveBytes, int FullStateBytes, int SnapshotBytes, int LegacyFrameBytes, int LegacyReplyBytes,
    int CompactJsonLineBytes, int RemainingJsonLineBytes, string StateSha256, string ContentSha256,
    string CompactWireSha256, string Scope);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentCompactSizes))]
public partial class DevelopmentCompactJson : JsonSerializerContext;

/// <summary>CPU regression for the real 4096-tick state and synthetic full-size diagnostic planes. No GPU is created.</summary>
public static class DevelopmentCompactSuite
{
    public static void Run(GravityGateModule module, string input, string shaders, string developmentShaders,
        DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output);
        var checks = new List<GameCheck>();
        void Check(string name, bool passed, string detail = "")
        {
            checks.Add(new(name, passed, detail));
            if (!passed) throw new GameException("DEV_COMPACT_SUITE_" + name);
        }
        void Reject(string name, string expected, Action operation)
        {
            string? actual = null;
            try { operation(); } catch (GameException error) { actual = error.Code; }
            Check(name, actual == expected, actual ?? "No rejection");
        }

        using var code = new DevelopmentNativeCodeProvider(Path.Combine(module.ContentRoot, "GravityGateGoalRule.cs"));
        using var presentation = new DevelopmentPresentation(module, shaders, developmentShaders,
            Path.Combine(output, "renderer-unused"), DevelopmentCompiledIdentity.ModuleSourceSha256);
        var recorded = InputRouter.Read(input);
        var tape = new InputTape(1, recorded.Profile with { Bindings = [..recorded.Profile.Bindings] },
            recorded.BindingSha256, [], Enumerable.Range(1, 4096).Select(tick => new InputFrame(tick, [])).ToArray());
        InputRouter.ValidateTape(tape);
        var scene = module.CreateScene();
        var session = new DevelopmentSession(module, scene, tape, code.Identity, presentation.InitialVisual);
        session.CommitPrepared(session.PrepareCommand("play"));
        int advancedTicks = 0;
        for (int batch = 0; batch < 256; batch++)
        {
            var prepared = session.PreparePreviewTicks(16);
            advancedTicks += prepared.AdvancedTicks;
            session.CommitPreview(prepared);
        }
        Check("real-physics-4096-ticks", advancedTicks == 4096 && session.PreviewState().Game is { Tick: 4096, Phase: "playing" });
        var checkpoint = session.PrepareCommand("snapshot").Snapshot;
        Check("complete-tape-and-journal", checkpoint.State.Game.InputTape.Frames.Length == 4096 &&
            checkpoint.State.CommandJournal.Length == 4097 && checkpoint.State.CommandJournal[0].Action == "play" &&
            checkpoint.State.CommandJournal.Skip(1).Select((row, index) => row.Action == "tick" && row.AppliedTick == index + 1L &&
                row.BeforeGameStateSha256 == checkpoint.State.CommandJournal[index].AfterGameStateSha256).All(value => value) &&
            checkpoint.State.CommandJournal[^1].AfterGameStateSha256 == checkpoint.State.Game.StateSha256);
        session.CommitPrepared(session.PrepareCommand("pause"));
        var snapshot = session.Snapshot();
        Check("strict-pause-after-long-preview", snapshot.State.RunMode == "paused" && snapshot.State.CommandJournal.Length == 4098 &&
            snapshot.State.CommandJournal[^1] is { Action: "pause", AppliedTick: 4096 } &&
            snapshot.State.Game.StateSha256 == checkpoint.State.Game.StateSha256);
        string snapshotPath = Path.Combine(output, "complete-snapshot.json");
        DevelopmentFormat.WriteSnapshot(snapshotPath, snapshot);
        var reread = DevelopmentFormat.ReadSnapshot(snapshotPath);
        var restored = new DevelopmentSession(module, scene, tape, code.Identity, presentation.InitialVisual);
        restored.Restore(reread, DevRestoreMode.Exact, code.Identity);
        Check("bounded-snapshot-exact-restore", DevelopmentFormat.SnapshotJson(snapshot) == DevelopmentFormat.SnapshotJson(restored.Snapshot()));

        var build = GameEvidence.Identity();
        const string runId = "65000000-0000-4000-8000-000000000099";
        using var server = new DevelopmentServer(session, code, null, build, source, runId, 1, Path.Combine(output, "operations"));
        var ready = server.Ready();
        var context = new DevCaptureContext(runId, 1, Environment.ProcessId, 0, 1, build, source);
        var frame = DiagnosticFrame(module, context, snapshot);
        DevelopmentServer.ValidateFrame(frame, context, snapshot);
        var reply = ready with { Frame = frame };
        byte[] legacyFrame = JsonSerializer.SerializeToUtf8Bytes(frame, DevelopmentJson.Default.DevFrameBundle);
        byte[] legacyReply = JsonSerializer.SerializeToUtf8Bytes(reply, DevelopmentJson.Default.DevReply);
        Check("old-local-frame-clone-regression-shape", legacyFrame.Length > DevelopmentFormat.MaximumBytes);
        Reject("legacy-wire-bound-is-retained", "JSON_BOUNDS", () => DevelopmentFormat.Parse(legacyReply, DevelopmentJson.Default.DevReply));
        var clone = DevelopmentServer.CloneFrame(frame);
        Check("typed-clone-all-fields", JsonSerializer.Serialize(clone, DevelopmentJson.Default.DevFrameBundle) ==
            JsonSerializer.Serialize(frame, DevelopmentJson.Default.DevFrameBundle));
        Check("clone-owns-mutable-slots", !ReferenceEquals(clone.Objects, frame.Objects) && !ReferenceEquals(clone.Passes, frame.Passes));
        var oldObject = frame.Objects[0]; var oldPass = frame.Passes[0];
        clone.Objects[0] = oldObject with { Name = "mutated-clone-only" };
        clone.Passes[0] = oldPass with { CpuRecordMilliseconds = 99 };
        Check("clone-mutation-does-not-touch-original", frame.Objects[0] == oldObject && frame.Passes[0] == oldPass);

        var compact = DevelopmentServer.CompactReply(reply);
        byte[] compactBytes = JsonSerializer.SerializeToUtf8Bytes(compact, DevelopmentJson.Default.DevReply);
        byte[] wire = [..compactBytes, (byte)'\n'];
        byte[] stateBytes = DevelopmentFormat.Utf8.GetBytes(DevelopmentFormat.Canonical(snapshot.State));
        byte[] snapshotBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, DevelopmentJson.Default.DevSnapshot);
        byte[] gameSaveBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot.State.Game, GameJson.Default.GameSave);
        var sizes = new DevelopmentCompactSizes(DevelopmentFormat.MaximumBytes, tape.Frames.Length,
            snapshot.State.CommandJournal.Length, 512, frame.Width, frame.Height, 512, 512,
            gameSaveBytes.Length, stateBytes.Length, snapshotBytes.Length, legacyFrame.Length, legacyReply.Length,
            wire.Length, DevelopmentFormat.MaximumBytes - wire.Length, snapshot.StateSha256, snapshot.ContentSha256,
            GameFormat.Hash(wire),
            "Actual fixed-point 4096 idle ticks and complete journal. Synthetic 256x256 color/depth/object IDs, 512x512 shadow depth, eight asset records and 512 completed submission rows. CPU sizing/ownership only; no actual GPU, native handle or maximum 512x512 frame certification.");
        GameEvidence.Write(Path.Combine(output, "compact-sizes.json"), sizes, DevelopmentCompactJson.Default.DevelopmentCompactSizes);
        Check("game-save-original-bound", gameSaveBytes.Length < 1_048_576);
        Check("state-and-snapshot-original-bound", stateBytes.Length < DevelopmentFormat.MaximumBytes && snapshotBytes.Length < DevelopmentFormat.MaximumBytes);
        Check("compact-json-line-original-bound", wire.Length <= DevelopmentFormat.MaximumBytes, wire.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        File.WriteAllBytes(Path.Combine(output, "compact-reply.json"), wire);
        var parsed = DevelopmentFormat.Parse(wire, DevelopmentJson.Default.DevReply);
        var parsedFrame = parsed.Frame;
        Check("compact-omits-only-canonical-copies", parsed.CanonicalState == "" && parsedFrame is not null && parsedFrame.CanonicalFullState == "" &&
            DevelopmentFormat.SnapshotJson(parsed.Snapshot) == DevelopmentFormat.SnapshotJson(snapshot) &&
            parsed.StateSha256 == snapshot.StateSha256 && parsedFrame.Key == frame.Key &&
            parsedFrame.ColorRgbaBase64 == frame.ColorRgbaBase64 && parsedFrame.DepthFloat32LittleEndianBase64 == frame.DepthFloat32LittleEndianBase64 &&
            parsedFrame.ObjectIdsUInt32LittleEndianBase64 == frame.ObjectIdsUInt32LittleEndianBase64 && parsedFrame.RendererObservationJson == frame.RendererObservationJson);
        var expanded = DevelopmentServer.ExpandCompactReply(parsed);
        Check("expansion-exact-full-reply", JsonSerializer.SerializeToUtf8Bytes(expanded, DevelopmentJson.Default.DevReply).AsSpan().SequenceEqual(legacyReply));
        DevelopmentServer.ValidateFrame(expanded.Frame!, context, expanded.Snapshot);
        restored.Restore(expanded.Snapshot, DevRestoreMode.Exact, code.Identity);
        Check("expanded-state-hash-and-journal", DevelopmentFormat.SnapshotJson(restored.Snapshot()) == DevelopmentFormat.SnapshotJson(snapshot) &&
            GameFormat.Hash(expanded.CanonicalState) == expanded.StateSha256 &&
            expanded.Snapshot.ContentSha256 == DevelopmentFormat.Seal(expanded.Snapshot.State).ContentSha256);
        var cpuExpanded = DevelopmentServer.ExpandCompactReply(DevelopmentServer.CompactReply(ready));
        Check("frame-null-ready-expansion", cpuExpanded.Frame is null && JsonSerializer.Serialize(cpuExpanded, DevelopmentJson.Default.DevReply) == JsonSerializer.Serialize(ready, DevelopmentJson.Default.DevReply));
        foreach (string action in new[] { "snapshot", "capture" })
        {
            int sequence = action == "snapshot" ? 1 : 2;
            var strict = server.Execute(new(1, sequence, runId, 1, action, CompactReply: true));
            var hydrated = DevelopmentServer.ExpandCompactReply(DevelopmentFormat.Parse(
                JsonSerializer.SerializeToUtf8Bytes(DevelopmentServer.CompactReply(strict), DevelopmentJson.Default.DevReply), DevelopmentJson.Default.DevReply));
            Check("strict-" + action + "-all-history", hydrated.Status == "ok" && DevelopmentFormat.SnapshotJson(hydrated.Snapshot) == DevelopmentFormat.SnapshotJson(snapshot));
        }
        Reject("full-canonical-cannot-appear-in-compact", "DEV_COMPACT_CANONICAL", () => DevelopmentServer.ExpandCompactReply(compact with { CanonicalState = reply.CanonicalState }));
        Reject("frame-canonical-cannot-appear-in-compact", "DEV_COMPACT_CANONICAL", () => DevelopmentServer.ExpandCompactReply(compact with { Frame = frame }));
        var tampered = DevelopmentServer.ExpandCompactReply(parsed with { Snapshot = parsed.Snapshot with { State = parsed.Snapshot.State with { RunMode = "stopped" } } });
        Reject("expansion-does-not-authorize-tampered-state", "DEV_SNAPSHOT_HASH", () => restored.Restore(tampered.Snapshot, DevRestoreMode.Exact, code.Identity));
        Check("tamper-rejection-preserves-old-state", DevelopmentFormat.SnapshotJson(restored.Snapshot()) == DevelopmentFormat.SnapshotJson(snapshot));
        var changedColor = new byte[frame.Width * frame.Height * 4];
        changedColor[0] = 1;
        Reject("expanded-frame-plane-hash-still-validated", "DEV_FRAME_PLANE", () => DevelopmentServer.ValidateFrame(
            expanded.Frame! with { ColorRgbaBase64 = Convert.ToBase64String(changedColor) }, context, expanded.Snapshot));

        GameEvidence.Write(Path.Combine(output, "report.json"), new DevelopmentSuiteReport("passed", Environment.ProcessId,
            build, source, checks.ToArray(), [Path.Combine(output, "operations")], sizes.Scope), DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }

    private static DevFrameBundle DiagnosticFrame(GravityGateModule module, DevCaptureContext context, DevSnapshot snapshot)
    {
        const int width = 256, height = 256;
        var color = new byte[width * height * 4]; var depth = new byte[color.Length]; var ids = new byte[color.Length];
        var shadow = new byte[512 * 512 * 4];
        uint random = 0x517cc1b7;
        for (int pixel = 0; pixel < width * height; pixel++)
        {
            random = unchecked(random * 1664525 + 1013904223);
            color[pixel * 4] = (byte)(random >> 24); color[pixel * 4 + 1] = (byte)(random >> 16);
            color[pixel * 4 + 2] = (byte)(random >> 8); color[pixel * 4 + 3] = 255;
            BinaryPrimitives.WriteSingleLittleEndian(depth.AsSpan(pixel * 4), pixel % 4 == 0 ? .5f + (random >> 8) / 33554432f : 1f);
            BinaryPrimitives.WriteUInt32LittleEndian(ids.AsSpan(pixel * 4), (uint)(pixel % 5));
        }
        for (int pixel = 0; pixel < 512 * 512; pixel++)
        {
            random = unchecked(random * 1664525 + 1013904223);
            BinaryPrimitives.WriteSingleLittleEndian(shadow.AsSpan(pixel * 4), pixel % 8 == 0 ? .5f + (random >> 8) / 33554432f : 1f);
        }
        var state = snapshot.State;
        var active = state.Visual.Assets.Select(asset =>
        {
            string[] kinds = asset.Kind == "mesh" ? ["vertex-buffer", "vertex-memory", "index-buffer", "index-memory"] :
                asset.Kind == "texture" ? ["image", "image-memory", "image-view", "descriptor-pool", "descriptor-set"] : ["pipeline"];
            return new ForwardAssetResource(asset.StableId, asset.Kind, asset.CookedSha256,
                kinds.Select((kind, index) => new ForwardResourceHandle(kind, ulong.MaxValue - (ulong)index, (ulong)asset.LogicalBytes)).ToArray(), 4096);
        }).ToArray();
        var native = new ForwardReloadObservation(true, null, state.RenderEpoch, state.RenderEpoch,
            state.Visual.ManifestSha256, state.Visual.ManifestSha256, Environment.ProcessId, "CPU-SYNTHETIC-NOT-A-NATIVE-DEVICE", active, [],
            Enumerable.Range(3585, 512).Select(serial => new ForwardSubmission(serial, ulong.MaxValue, 0, true)).ToArray(),
            new(100, 0, 100, 16_777_216, 16_777_216, 4096, 4096, false, null), 0,
            "Synthetic CPU diagnostic-shape fixture. Handles, resources, submission completion and pixels do not describe actual GPU activity; fixed-point simulation/journal are real.")
        {
            DepthFormat = "D32_SFLOAT", ShadowDepthFloat32LittleEndianBase64 = Convert.ToBase64String(shadow),
            ShadowDepthSha256 = GameFormat.Hash(shadow), VertexSpirvSha256 = ForwardReloadPayload.OriginalSpirvSha256,
            FragmentSpirvSha256 = ForwardReloadPayload.OriginalSpirvSha256, ShadowSpirvSha256 = ForwardReloadPayload.OriginalSpirvSha256,
            UiVertexSpirvSha256 = ForwardReloadPayload.OriginalSpirvSha256, UiFragmentSpirvSha256 = ForwardReloadPayload.OriginalSpirvSha256,
            ReflectionSha256 = ForwardReloadPayload.ReflectionSha256, SubPixelPrecisionBits = 8,
            DeviceName = "CPU synthetic fixture; no Vulkan device", VendorId = uint.MaxValue, DeviceId = uint.MaxValue,
            DriverVersionRaw = uint.MaxValue, ApiVersion = "1.3.0"
        };
        string snippet = File.ReadAllText(Path.Combine(module.ContentRoot, "GravityGateModule.cs"));
        snippet = snippet[..Math.Min(snippet.Length, 256)];
        var objects = Enumerable.Range(1, 4).Select(index => new DevFrameObject((uint)index, GravityGateModule.GateId,
            "synthetic-object-" + index, "game-sphere", "gltf-material-0", "GravityGateModule.CreateScene",
            "src/Samples.GravityGate/GravityGateModule.cs", 1, DevelopmentCompiledIdentity.ModuleSourceSha256,
            snippet, "{\"scope\":\"CPU synthetic provenance\",\"description\":\"" + new string('x', 512) + "\"}")).ToArray();
        var passes = new[] { "shadow", "forward", "ui", "readback" }.Select(pass => new DevFramePass(pass, 0, null, "CPU synthetic fixture")).ToArray();
        var key = new DevFrameKey(context.RunId, context.RunnerGeneration, context.ProcessId, context.RequestSequence,
            context.FrameSequence, state.Game.State.Tick, snapshot.StateSha256, state.Game.StateSha256,
            context.Build.BuildHash, state.Goal.ActiveCodeSha256, state.CodeEpoch, state.SimEpoch, state.RenderEpoch,
            state.Visual.ManifestSha256, GameFormat.Hash(color), GameFormat.Hash(depth), GameFormat.Hash(ids));
        return new(key, width, height, DevelopmentFormat.Canonical(state), GameFormat.Canonical(state.Game.State),
            Convert.ToBase64String(color), Convert.ToBase64String(depth), Convert.ToBase64String(ids), objects, passes,
            JsonSerializer.Serialize(native, ForwardReloadJson.Default.ForwardReloadObservation));
    }
}
