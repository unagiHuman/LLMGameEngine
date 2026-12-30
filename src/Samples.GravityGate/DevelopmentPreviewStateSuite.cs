using Engine.Gameplay;
using Engine.Gameplay.Development;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Samples.GravityGate;

public sealed record PreviewStateAllocation(string Mode, int TapeFrames, int Ticks, long AllocatedBytes,
    double Milliseconds, long SealAllocatedBytes, double SealMilliseconds, string FinalStateSha256);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PreviewStateAllocation[]))]
internal partial class PreviewStateAllocationJson : JsonSerializerContext;

internal static class DevelopmentPreviewStateSuite
{
    public static void Run(GravityGateModule module, string input, string shaders, string developmentShaders, DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output); var checks = new List<GameCheck>();
        using var presentation = new DevelopmentPresentation(module, shaders, developmentShaders, Path.Combine(output, "renderer-evidence"), DevelopmentCompiledIdentity.ModuleSourceSha256);
        using var code = new DevelopmentNativeCodeProvider(Path.Combine(module.ContentRoot, "GravityGateGoalRule.cs"));
        var original = InputRouter.Read(input);
        var idle = original with { RawPackets = [], Frames = Enumerable.Range(1, 4096).Select(i => new InputFrame(i, [])).ToArray() };
        void Check(string name, bool passed, string detail = "") { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_PREVIEW_STATE_SUITE_" + name); }
        DevelopmentSession Create(InputTape tape, string mode = "cached", IGameModule? selected = null, bool legacyRate = false)
        {
            string? saved = Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_STATE");
            try
            {
                Environment.SetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_STATE", mode);
                var gameModule = selected ?? module;
                var session = new DevelopmentSession(gameModule, gameModule.CreateScene(), tape, code.Identity, presentation.InitialVisual);
                if (legacyRate) DevelopmentProgram.Restore64Hz(module, session);
                session.CommitPrepared(session.PrepareCommand("play")); return session;
            }
            finally { Environment.SetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_STATE", saved); }
        }
        static void Advance(DevelopmentSession session, int count) => session.CommitPreview(session.PreparePreviewTicks(count));
        static bool Equal(DevelopmentSession a, DevelopmentSession b) => DevelopmentFormat.SnapshotJson(a.Snapshot()) == DevelopmentFormat.SnapshotJson(b.Snapshot());

        var actual = Create(idle); var played = actual.Snapshot();
        var reference = new GameSession(module, played.State.RuntimeScene, idle);
        Check("reference-restore", reference.Restore(played.State.Game).Applied);
        var journal = new List<DevCommandRecord>(played.State.CommandJournal);
        string previousHash = played.State.Game.StateSha256;
        for (int tick = 1; tick <= 4096; tick++)
        {
            reference.QueueNextRecordedForDevelopment(); var result = reference.Advance();
            if (!result.Applied) throw new GameException(result.Code!);
            reference.QueueNextRecordedForDevelopment();
            journal.Add(new(journal.Count + 1L, "tick", "tick", reference.State.Tick, previousHash, result.StateSha256, "{}")); previousHash = result.StateSha256;
        }
        int[] batches = [1, 7, 16, 3, 11]; int batch = 0;
        while (actual.PreviewState().Game.Tick < 4096) Advance(actual, batches[batch++ % batches.Length]);
        Check("4096-unsealed-light-state", actual.PreviewState().Game.Tick == 4096 && actual.PreviewState().GameStateSha256 == previousHash);
        var expected = DevelopmentFormat.Seal(played.State with { Game = reference.Snapshot(), CommandJournal = journal.ToArray() });
        var sealedActual = actual.Snapshot();
        Check("4096-every-journal-and-full-state", DevelopmentFormat.SnapshotJson(sealedActual) == DevelopmentFormat.SnapshotJson(expected));
        Check("4096-repeat-seal-stable", DevelopmentFormat.SnapshotJson(actual.Snapshot()) == DevelopmentFormat.SnapshotJson(sealedActual));
        Check("4096-finite-no-invented-input", actual.PreparePreviewTicks(16).AdvancedTicks == 0);
        var restored = Create(idle); restored.Restore(sealedActual, DevRestoreMode.Exact, code.Identity);
        Check("4096-full-restore-exact", Equal(actual, restored));
        actual.CommitPrepared(actual.PrepareCommand("pause")); restored.CommitPrepared(restored.PrepareCommand("pause"));
        Check("4096-pause-full-identical", Equal(actual, restored));

        var cached = Create(GravityGateModule.Tape("closed")); var strict = Create(GravityGateModule.Tape("closed"));
        foreach (int count in new[] { 1, 7, 16, 3, 11 })
        {
            Advance(cached, count);
            for (int i = 0; i < count; i++) strict.CommitPrepared(strict.PrepareCommand("tick"));
            Check("strict-single-tick-identical-" + cached.PreviewState().Game.Tick, Equal(cached, strict));
        }
        Advance(cached, 1); var sameState = cached.PreviewState(); var candidate = cached.PreparePreviewTicks(7);
        _ = cached.Snapshot(); _ = cached.CanonicalState;
        Check("prepare-and-seal-dont-publish", cached.PreviewState() == sameState);
        cached.CommitPreview(candidate);
        Check("seal-does-not-invalidate-candidate", cached.PreviewState().Game.Tick == sameState.Game.Tick + 7);
        var abandoned = cached.PreparePreviewTicks(3); var scene = abandoned.Scene; scene.Boxes[0] = scene.Boxes[0] with { Enabled = !scene.Boxes[0].Enabled };
        Check("candidate-scene-export-isolated", abandoned.Scene.Boxes[0] != scene.Boxes[0]);
        var first = cached.PreparePreviewTicks(1); var second = cached.PreparePreviewTicks(2); cached.CommitPreview(second); var held = cached.PreviewState();
        try { cached.CommitPreview(first); Check("stale-candidate-rejected", false); }
        catch (GameException error) { Check("stale-candidate-rejected", error.Code == "DEV_CANDIDATE_STALE" && cached.PreviewState() == held); }
        var exported = cached.Snapshot(); exported.State.Game.InputTape.Frames[0] = new(999, []);
        exported.State.CommandJournal[0] = exported.State.CommandJournal[0] with { AfterGameStateSha256 = new('0', 64) };
        Check("full-export-mutation-isolated", cached.PreviewState() == held && cached.Snapshot().State.Game.InputTape.Frames[0].Tick == 1 && cached.Snapshot().State.CommandJournal[0].AfterGameStateSha256 != new string('0', 64));
        foreach (bool legacyRate in new[] { false, true })
        {
            int goalTick = legacyRate ? 112 : 103;
            var goal = Create(GravityGateModule.Tape("open"), legacyRate: legacyRate);
            var goalControl = Create(GravityGateModule.Tape("open"), "legacy", legacyRate: legacyRate);
            for (int before = 0; before < goalTick; before += 15)
            {
                Advance(goal, 15); Advance(goalControl, 15);
                Check($"goal{goalTick}-batch-{before}", goal.PreviewState().Game.Tick == Math.Min(before + 15, goalTick));
            }
            var saved = goal.Snapshot();
            Check($"goal{goalTick}-and-pending-identical", saved.State.Game is { State.Phase: "goal", Pending: [] } &&
                saved.State.Game.State.Tick == goalTick && Equal(goal, goalControl));
            var restart = Create(GravityGateModule.Tape("open"));
            restart.Restore(saved, DevRestoreMode.Exact, code.Identity);
            Check($"goal{goalTick}-restore", Equal(goal, restart));
        }

        var failing = new FailingModule(module); var faulted = Create(idle, selected: failing); var beforeFailure = faulted.Snapshot();
        failing.Fail = true;
        try { _ = faulted.PreparePreviewTicks(16); Check("partial-batch-rollback", false); }
        catch (GameException error) { Check("partial-batch-rollback", error.Code == "TEST_PREVIEW_FAILURE" && DevelopmentFormat.SnapshotJson(faulted.Snapshot()) == DevelopmentFormat.SnapshotJson(beforeFailure)); }
        failing.Fail = false; Advance(faulted, 7);
        Check("failed-batch-retains-next-frame", faulted.PreviewState().Game.Tick == 7 && faulted.Snapshot().State.Game.Pending is [{ Tick: 8 }]);

        PreviewStateAllocation Measure(string mode)
        {
            var session = Create(idle, mode); Advance(session, 16); Advance(session, 16);
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 64; i++) Advance(session, 1);
            long end = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            double previewMilliseconds = (end - start) * 1000.0 / Stopwatch.Frequency;
            allocated = GC.GetAllocatedBytesForCurrentThread(); start = end;
            var snapshot = session.Snapshot(); end = Stopwatch.GetTimestamp();
            return new(mode, 4096, 64, bytes, previewMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - allocated, (end - start) * 1000.0 / Stopwatch.Frequency, snapshot.StateSha256);
        }
        var controlAllocation = Measure("legacy"); var cachedAllocation = Measure("cached");
        GameEvidence.Write(Path.Combine(output, "allocation-comparison.json"), new[] { controlAllocation, cachedAllocation }, PreviewStateAllocationJson.Default.PreviewStateAllocationArray);
        Check("allocation-identical-complete-state", cachedAllocation.FinalStateSha256 == controlAllocation.FinalStateSha256);
        Check("allocation-80-percent-reduction", cachedAllocation.AllocatedBytes <= controlAllocation.AllocatedBytes / 5,
            "Same 4096-frame tape and 64 timed ticks after 32 warmup ticks; full sealing reported separately; no forced GC. Legacy control still benefits from the shared Tape hash cache.");
        GameEvidence.Write(Path.Combine(output, "report.json"), new DevelopmentSuiteReport("passed", Environment.ProcessId, GameEvidence.Identity(), source, checks.ToArray(), [],
            "Private cached Tape/fork and lazy full preview sealing. Exact all-4096-journal/full-state, strict single-tick, rollback/staleness/ownership, goal/restore, identical-work CPU allocation comparison. No GPU or general zero-allocation certification."), DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }
    private sealed class FailingModule(GravityGateModule inner) : IGameModule
    {
        public bool Fail { get; set; }
        public string GameId => inner.GameId; public string LogicId => inner.LogicId;
        public GameScene CreateScene() => inner.CreateScene();
        public StaticBox[] Colliders(GameScene scene, GameState state)
        { if (Fail && state.Tick >= 3) throw new GameException("TEST_PREVIEW_FAILURE"); return inner.Colliders(scene, state); }
        public bool IsGoal(in SphereBody body) => inner.IsGoal(body);
        public UiElement[] DescribeUi(GameState state) => inner.DescribeUi(state);
        public System.Text.Json.Serialization.Metadata.JsonTypeInfo<GameState> StateJson => inner.StateJson;
    }
}
