using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Samples.GravityGate;

public sealed record DevelopmentGameSessionAllocation(int TapeFrames, int MeasuredTicks,
    long CachedTapeStepAllocatedBytes, long RehashControlStepAllocatedBytes, int MeasuredForks,
    long PrivateForkAllocatedBytes, long SnapshotRestoreControlAllocatedBytes, string Scope);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentGameSessionAllocation))]
public partial class DevelopmentGameSessionJson : JsonSerializerContext;

/// <summary>CPU ownership, tape-hash and cheap candidate equivalence checks. Creates no renderer or OS window.</summary>
public static class DevelopmentGameSessionSuite
{
    public static void Run(GravityGateModule module, string input, DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output); var checks = new List<GameCheck>();
        void Check(string name, bool passed, string detail = "")
        {
            checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_GAME_SESSION_SUITE_" + name);
        }
        void Reject(string name, string expected, Action operation)
        {
            string? actual = null; try { operation(); } catch (GameException error) { actual = error.Code; }
            Check(name, actual == expected, actual ?? "No rejection");
        }
        string Save(GameSession value) => GameEvidence.SnapshotCanonical(value);
        GameSave Seal(GameSave save) => save with { ContentSha256 = GameFormat.SaveHash(save) };
        InputTape Clone(InputTape value) => value with
        {
            Profile = value.Profile with { Bindings = [..value.Profile.Bindings] }, RawPackets = [..value.RawPackets],
            Frames = value.Frames.Select(frame => frame with { Events = [..frame.Events] }).ToArray()
        };
        var supplied = InputRouter.Read(input); var recorded = GravityGateModule.Tape("open");
        foreach (bool reset in new[] { true, false })
        {
            var restart = new GameSession(module, recorded with { RawPackets = [], Frames = [] }, true);
            var one = recorded with { Frames = [recorded.Frames[0]], RawPackets = [recorded.RawPackets[0]] };
            restart.Handle(new(restart.NextUiSequence, "start"));
            Check("restart-setup-" + reset, restart.StepLive(one).Applied && restart.StepLive(one with { Frames = recorded.Frames[..2] }).Applied);
            var result = reset ? restart.Handle(new(restart.NextUiSequence, "reset")) : restart.Transition(restart.Scene);
            var restored = restart.Restore(restart.Snapshot());
            Check("restart-live-" + reset + restored.Code, result.Applied && restored.Applied);
            if (reset) restart.Handle(new(restart.NextUiSequence, "start"));
            Check("restart-input-" + reset, restart.StepLive(one).Applied && restart.Restore(restart.Snapshot()).Applied);
        }
        var sourceTape = Clone(recorded); var originalScene = module.CreateScene(); var originalBox = originalScene.Boxes[0];
        var game = new GameSession(module, originalScene, sourceTape); string originalHash = InputRouter.TapeHash(recorded);
        Check("constructor-owned-hash", game.State.InputTapeSha256 == originalHash);
        sourceTape.Profile.Bindings[0] = sourceTape.Profile.Bindings[0] with { Control = "mutated-source" };
        sourceTape.RawPackets[0] = sourceTape.RawPackets[0] with { Value = 0 };
        sourceTape.Frames[0].Events[0] = sourceTape.Frames[0].Events[0] with { ValueRaw = 0 };
        originalScene.Boxes[0] = originalBox with { Enabled = !originalBox.Enabled };
        Check("source-tape-and-scene-mutation-isolated", InputRouter.TapeHash(game.InputTape) == originalHash && game.Scene.Boxes[0] == originalBox);
        var exported = game.InputTape; exported.Profile.Bindings[0] = exported.Profile.Bindings[0] with { Control = "mutated-export" };
        exported.RawPackets[0] = exported.RawPackets[0] with { Value = 0 }; exported.Frames[0].Events[0] = exported.Frames[0].Events[0] with { ValueRaw = 0 };
        Check("public-tape-export-isolated", InputRouter.TapeHash(game.InputTape) == originalHash);
        Check("recorded-start", game.Handle(new(game.NextUiSequence, "start")).Applied);
        var pendingSource = game.InputTape.Frames[0]; game.Queue(pendingSource); pendingSource.Events[0] = pendingSource.Events[0] with { ValueRaw = 0 };
        var pendingExport = game.Pending; pendingExport[0].Events[0] = pendingExport[0].Events[0] with { ValueRaw = 0 };
        Check("queue-and-pending-export-isolated", game.Pending[0].Events[0] == recorded.Frames[0].Events[0]);
        var publicSave = game.Snapshot(); publicSave.InputTape.Frames[0].Events[0] = publicSave.InputTape.Frames[0].Events[0] with { ValueRaw = 0 };
        publicSave.Pending[0].Events[0] = publicSave.Pending[0].Events[0] with { ValueRaw = 0 };
        Check("public-save-export-isolated", game.Pending[0].Events[0] == recorded.Frames[0].Events[0] && InputRouter.TapeHash(game.InputTape) == originalHash);
        string beforeFork = Save(game); var fork = game.ForkForDevelopment();
        Check("fork-initial-full-save-equivalent", Save(fork) == beforeFork && fork.PendingCountForDevelopment == 1 && fork.RecordedFrameCountForDevelopment == recorded.Frames.Length);
        var failedFrame = fork.Step(new(2, []));
        Check("fork-rejected-step-holds-parent-and-candidate", !failedFrame.Applied && failedFrame.Code == "INPUT_FRAME_SEQUENCE" && Save(game) == beforeFork && Save(fork) == beforeFork);
        var forkResult = fork.Advance(); fork.QueueNextRecordedForDevelopment();
        Check("fork-success-holds-parent", forkResult.Applied && fork.State.Tick == 1 && fork.State.InputTapeSha256 == originalHash && Save(game) == beforeFork);
        var exportedFork = fork.InputTape; exportedFork.Frames[0].Events[0] = exportedFork.Frames[0].Events[0] with { ValueRaw = 0 };
        Check("fork-export-shared-tape-still-private", InputRouter.TapeHash(fork.InputTape) == originalHash && InputRouter.TapeHash(game.InputTape) == originalHash);
        var classicSave = game.Snapshot(); var classic = new GameSession(module, game.Scene, classicSave.InputTape);
        Check("classic-restore-accepted", classic.Restore(classicSave).Applied);
        var classicResult = classic.Advance(); classic.Queue(classic.InputTape.Frames[checked((int)classic.State.Tick)]);
        Check("fork-vs-snapshot-restore-first-tick", classicResult == forkResult && Save(classic) == Save(fork));
        while (fork.State.Phase == "playing")
        {
            fork.QueueNextRecordedForDevelopment(); classic.QueueNextRecordedForDevelopment();
            var next = fork.Advance(); var old = classic.Advance();
            if (!next.Applied || !old.Applied || next != old) throw new GameException("DEV_GAME_SESSION_SUFFIX_DIVERGED");
            fork.QueueNextRecordedForDevelopment(); classic.QueueNextRecordedForDevelopment();
        }
        Check("fork-recorded-goal103-complete-equivalence", fork.FixedTicksPerSecond == 50 &&
            fork.State is { Tick: 103, Phase: "goal", InputCursor: 103, Body.Position.XRaw: 12970801235 } &&
            Save(fork) == Save(classic) && fork.PendingCountForDevelopment == 0 && !fork.QueueNextRecordedForDevelopment());

        var legacy = new GameSession(module, module.CreateScene(), recorded, liveInput: false, fixedTicksPerSecond: 64);
        Check("64hz-start", legacy.Handle(new(legacy.NextUiSequence, "start")).Applied);
        legacy.QueueNextRecordedForDevelopment();
        for (int tick = 1; tick <= 64; tick++)
        {
            if (!legacy.Advance().Applied || !legacy.QueueNextRecordedForDevelopment()) throw new GameException("DEV_GAME_SESSION_64HZ_PREFIX");
        }
        var legacyFork = legacy.ForkForDevelopment();
        var resumed = new GameSession(module, recorded);
        Check("64hz-restore-pending65", resumed.Restore(legacy.Snapshot()).Applied && resumed.FixedTicksPerSecond == 64 &&
            resumed.Pending is [{ Tick: 65 }] && Save(resumed) == Save(legacyFork));
        for (int tick = 65; tick <= 112; tick++)
        {
            var next = legacyFork.Advance();
            if (!next.Applied || next != resumed.Advance()) throw new GameException("DEV_GAME_SESSION_64HZ_SUFFIX");
            legacyFork.QueueNextRecordedForDevelopment(); resumed.QueueNextRecordedForDevelopment();
            Check("64hz-fork-restore-" + tick, resumed.State.Tick == tick && Save(legacyFork) == Save(resumed));
        }
        Check("64hz-fork-recorded-goal112", resumed.State is { Tick: 112, Phase: "goal", InputCursor: 112, InputSequence: 2, Body.Position.XRaw: 13019119616 } &&
            resumed.Pending.Length == 0 && !legacyFork.QueueNextRecordedForDevelopment());
        var shortTape = supplied with { RawPackets = [], Frames = [new(1, [])] }; InputRouter.ValidateTape(shortTape);
        var end = new GameSession(module, shortTape); end.Handle(new(end.NextUiSequence, "start")); end.QueueNextRecordedForDevelopment();
        Check("queue-once-and-finite-end", !end.QueueNextRecordedForDevelopment() && end.Advance().Applied && !end.QueueNextRecordedForDevelopment() && end.Advance().Code == "INPUT_EMPTY");

        // Live tape changes deliberately keep complete external validation; only successful publication changes the cache.
        var emptyTape = recorded with { RawPackets = [], Frames = [] }; var live = new GameSession(module, emptyTape, true);
        live.Handle(new(live.NextUiSequence, "start")); var firstPrefix = recorded with { Frames = [recorded.Frames[0] with { Events = [..recorded.Frames[0].Events] }], RawPackets = [recorded.RawPackets[0]] };
        Check("live-bind-new-hash", live.BindRecording(firstPrefix).Applied && live.State.InputTapeSha256 == InputRouter.TapeHash(firstPrefix));
        firstPrefix.Frames[0].Events[0] = firstPrefix.Frames[0].Events[0] with { ValueRaw = 0 }; firstPrefix.RawPackets[0] = firstPrefix.RawPackets[0] with { Value = 0 };
        Check("live-bind-source-isolated", live.State.InputTapeSha256 == InputRouter.TapeHash(live.InputTape) && live.Advance().Applied);
        var secondPrefix = recorded with { Frames = recorded.Frames.Take(2).Select(frame => frame with { Events = [..frame.Events] }).ToArray(), RawPackets = [recorded.RawPackets[0]] };
        var liveBefore = Save(live); var liveFork = live.ForkForDevelopment();
        Check("live-fork-append-replaces-private-graph", liveFork.StepLive(secondPrefix).Applied && liveFork.State.InputTapeSha256 == InputRouter.TapeHash(secondPrefix) && Save(live) == liveBefore);
        var invalidPrefix = Clone(secondPrefix); invalidPrefix.RawPackets[0] = invalidPrefix.RawPackets[0] with { Value = 0 }; invalidPrefix.Frames[0].Events[0] = invalidPrefix.Frames[0].Events[0] with { ValueRaw = 0 };
        var invalidBind = live.BindRecording(invalidPrefix); var invalidStep = live.StepLive(invalidPrefix);
        Check("invalid-live-prefix-keeps-cache", !invalidBind.Applied && invalidBind.Code == "INPUT_LIVE_PREFIX" && !invalidStep.Applied && invalidStep.Code == "INPUT_LIVE_PREFIX" && Save(live) == liveBefore);
        Check("live-step-publishes-new-hash", live.StepLive(secondPrefix).Applied && live.State.Tick == 2 && live.State.InputTapeSha256 == InputRouter.TapeHash(secondPrefix));
        secondPrefix.RawPackets[0] = secondPrefix.RawPackets[0] with { Value = 0 }; secondPrefix.Frames[0].Events[0] = secondPrefix.Frames[0].Events[0] with { ValueRaw = 0 };
        Check("live-step-source-isolated", live.State.InputTapeSha256 == InputRouter.TapeHash(live.InputTape));
        Reject("recorded-helper-rejects-live", "INPUT_RECORDED_REQUIRED", () => live.QueueNextRecordedForDevelopment());
        var liveSave = live.Snapshot(); var restoredLive = new GameSession(module, emptyTape, true);
        Check("live-restore-new-cache", restoredLive.Restore(liveSave).Applied && Save(restoredLive) == Save(live) && restoredLive.State.InputTapeSha256 == InputRouter.TapeHash(restoredLive.InputTape));
        var thirdPrefix = recorded with { Frames = recorded.Frames.Take(3).ToArray(), RawPackets = [recorded.RawPackets[0]] };
        Check("restored-live-suffix-cache-equivalent", live.StepLive(thirdPrefix).Applied && restoredLive.StepLive(thirdPrefix).Applied && Save(live) == Save(restoredLive));
        string beforeBadRestore = Save(restoredLive); var badSave = restoredLive.Snapshot();
        badSave = Seal(badSave with { InputTape = badSave.InputTape with { Frames = [..badSave.InputTape.Frames, new(4, [])] } });
        var rejectedRestore = restoredLive.Restore(badSave);
        Check("externally-rehashed-tamper-still-rejected", !rejectedRestore.Applied && rejectedRestore.Code == "SAVE_BINDING" && Save(restoredLive) == beforeBadRestore);
        var acceptedSave = live.Snapshot(); var restoreCopy = new GameSession(module, emptyTape, true); restoreCopy.Restore(acceptedSave);
        acceptedSave.InputTape.Frames[0].Events[0] = acceptedSave.InputTape.Frames[0].Events[0] with { ValueRaw = 0 }; acceptedSave.InputTape.RawPackets[0] = acceptedSave.InputTape.RawPackets[0] with { Value = 0 };
        Check("restore-source-isolated", restoreCopy.State.InputTapeSha256 == InputRouter.TapeHash(restoreCopy.InputTape) && Save(restoreCopy) == Save(live));
        string oldGame = Save(game); var alteredRecorded = game.Snapshot(); var alteredTape = alteredRecorded.InputTape with { Frames = alteredRecorded.InputTape.Frames.Take(159).ToArray() };
        var alteredState = alteredRecorded.State with { InputTapeSha256 = InputRouter.TapeHash(alteredTape) };
        alteredRecorded = Seal(alteredRecorded with { InputTape = alteredTape, State = alteredState, StateSha256 = GameFormat.Hash(GameFormat.Canonical(alteredState)) });
        Check("valid-different-recorded-tape-rejected", game.Restore(alteredRecorded) is { Applied: false, Code: "SAVE_BINDING" } && Save(game) == oldGame);

        var failingModule = new FailureModule(module); var failing = new GameSession(failingModule, recorded); failing.Handle(new(failing.NextUiSequence, "start")); failing.QueueNextRecordedForDevelopment();
        string beforeFailure = Save(failing); var failingCandidate = failing.ForkForDevelopment(); failingModule.RejectPhysics = true;
        var failure = failingCandidate.Advance(); failingModule.RejectPhysics = false;
        Check("failed-physics-fork-rolls-back", !failure.Applied && failure.Code == "TEST_PHYSICS" && Save(failingCandidate) == beforeFailure && Save(failing) == beforeFailure);
        var failingLive = new GameSession(failingModule, emptyTape, true); failingLive.Handle(new(failingLive.NextUiSequence, "start"));
        var validFirstPrefix = recorded with { Frames = [recorded.Frames[0]], RawPackets = [recorded.RawPackets[0]] };
        if (!failingLive.BindRecording(validFirstPrefix).Applied) throw new GameException("DEV_GAME_SESSION_FAILURE_SETUP");
        string beforeLiveFailure = Save(failingLive), oldLiveHash = failingLive.State.InputTapeSha256;
        // A recorded gate release remains in raw lossless input but yields no action: same pending
        // physics frame, different tape hash. Rejected publication must retain the original cache.
        var extraRawPrefix = validFirstPrefix with { RawPackets = [..validFirstPrefix.RawPackets,
            new(2, 1, "keyboard", "recorded-synthetic-fixture", "gate", 0, "up")] };
        InputRouter.ValidateTape(extraRawPrefix);
        failingModule.RejectPhysics = true; var failedLiveStep = failingLive.StepLive(extraRawPrefix); var failedLiveBind = failingLive.BindRecording(extraRawPrefix); failingModule.RejectPhysics = false;
        bool failureHeld = Save(failingLive) == beforeLiveFailure; var oldPendingAdvanced = failingLive.Advance();
        Check("failed-live-validation-keeps-old-pending-cache", !failedLiveStep.Applied && failedLiveStep.Code == "TEST_PHYSICS" && !failedLiveBind.Applied && failedLiveBind.Code == "TEST_PHYSICS" && failureHeld && oldPendingAdvanced.Applied && failingLive.State.InputTapeSha256 == oldLiveHash && oldLiveHash == InputRouter.TapeHash(failingLive.InputTape));
        string? wrongThread = null; Task.Run(() => { try { game.ForkForDevelopment(); } catch (GameException error) { wrongThread = error.Code; } }).GetAwaiter().GetResult();
        Check("fork-owner-thread-enforced", wrongThread == "GAME_WRONG_EXECUTION_THREAD");

        var longTape = supplied with { RawPackets = [], Frames = Enumerable.Range(1, 4096).Select(tick => new InputFrame(tick, [])).ToArray() };
        var allocation = ObserveAllocations(module, longTape);
        Check("allocation-control-final-state-equivalent", allocation.MeasuredTicks == 64 && allocation.MeasuredForks == 32,
            "Observation only; no relaxed performance gate. Cached/rehash control and fork/restore control canonical states match.");
        GameEvidence.Write(Path.Combine(output, "allocations.json"), allocation, DevelopmentGameSessionJson.Default.DevelopmentGameSessionAllocation);
        var report = new DevelopmentSuiteReport("passed", Environment.ProcessId, GameEvidence.Identity(), source, checks.ToArray(), [],
            "CPU-only GameSession tape-hash ownership/live publication/restore tamper rejection/recorded fork equivalence. Allocation controls model only hash recomputation and Snapshot+Restore setup, not whole Console/GC stop time/physical Present.");
        GameEvidence.Write(Path.Combine(output, "report.json"), report, DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }

    private static DevelopmentGameSessionAllocation ObserveAllocations(GravityGateModule module, InputTape tape)
    {
        (long Bytes, string State) Steps(bool rehash)
        {
            var session = new GameSession(module, tape); session.Handle(new(session.NextUiSequence, "start"));
            for (int i = 0; i < 8; i++) { session.QueueNextRecordedForDevelopment(); session.Advance(); if (rehash) _ = InputRouter.TapeHash(tape); }
            long before = GC.GetAllocatedBytesForCurrentThread(); string? lastHash = null;
            for (int i = 0; i < 64; i++) { session.QueueNextRecordedForDevelopment(); if (!session.Advance().Applied) throw new GameException("DEV_GAME_SESSION_ALLOCATION_STEP"); if (rehash) lastHash = InputRouter.TapeHash(tape); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (rehash && lastHash != session.State.InputTapeSha256) throw new GameException("DEV_GAME_SESSION_ALLOCATION_HASH");
            return (allocated, GameFormat.Canonical(session.State));
        }
        var cached = Steps(false); var control = Steps(true);
        if (cached.State != control.State) throw new GameException("DEV_GAME_SESSION_ALLOCATION_STATE");
        var basis = new GameSession(module, tape); basis.Handle(new(basis.NextUiSequence, "start")); basis.QueueNextRecordedForDevelopment(); var scene = basis.Scene;
        _ = basis.ForkForDevelopment(); var warmSave = basis.Snapshot(); var warmClassic = new GameSession(module, scene, tape); if (!warmClassic.Restore(warmSave).Applied) throw new GameException("DEV_GAME_SESSION_ALLOCATION_RESTORE");
        (long Bytes, string State) Candidates(bool restore)
        {
            long before = GC.GetAllocatedBytesForCurrentThread(); GameSession? last = null;
            for (int i = 0; i < 32; i++)
            {
                if (restore) { var save = basis.Snapshot(); last = new(module, scene, save.InputTape); if (!last.Restore(save).Applied) throw new GameException("DEV_GAME_SESSION_ALLOCATION_RESTORE"); }
                else last = basis.ForkForDevelopment();
                if (!last.Advance().Applied) throw new GameException("DEV_GAME_SESSION_ALLOCATION_STEP"); last.QueueNextRecordedForDevelopment();
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            return (allocated, GameEvidence.SnapshotCanonical(last!));
        }
        var forked = Candidates(false); var full = Candidates(true);
        if (forked.State != full.State) throw new GameException("DEV_GAME_SESSION_ALLOCATION_CANDIDATE_STATE");
        return new(tape.Frames.Length, 64, cached.Bytes, control.Bytes, 32, forked.Bytes, full.Bytes,
            "8 step warmup plus 64 measured fixed ticks; 32 independent one-tick candidates at the same basis. GetAllocatedBytesForCurrentThread; no forced GC. Rehash control adds old per-tick full tape hash to current identical physics; restore control creates complete owned saves and validates/restores them. CPU-only component attribution, not an end-to-end baseline.");
    }

    private sealed class FailureModule(GravityGateModule inner) : IGameModule
    {
        public bool RejectPhysics { get; set; }
        public string GameId => inner.GameId;
        public string LogicId => inner.LogicId;
        public GameScene CreateScene() => inner.CreateScene();
        public StaticBox[] Colliders(GameScene scene, GameState state) => RejectPhysics ? throw new GameException("TEST_PHYSICS") : inner.Colliders(scene, state);
        public bool IsGoal(in SphereBody body) => inner.IsGoal(body);
        public UiElement[] DescribeUi(GameState state) => inner.DescribeUi(state);
        public JsonTypeInfo<GameState> StateJson => inner.StateJson;
    }
}
