using Engine.Core.Numerics.Prototypes;
using Engine.Reload;
using System.Text.Json;

namespace Engine.Gameplay.Development;

public enum DevRestoreMode { Exact, CodeChange }
public sealed class DevPreparedState
{
    internal DevRuntimeState State { get; }
    internal string BeforeSha { get; }
    private readonly DevDataResult[] transactions;
    public int AdvancedTicks { get; }
    public DevDataResult[] Transactions => transactions.Select(x => x with { Changes = [..x.Changes] }).ToArray();
    internal DevPreparedState(DevRuntimeState state, string before, DevDataResult[] transactions, int advancedTicks = 0) { State = DevelopmentSession.Copy(state); BeforeSha = before; this.transactions = transactions.Select(x => x with { Changes = [..x.Changes] }).ToArray(); AdvancedTicks = advancedTicks; }
    public DevSnapshot Snapshot => DevelopmentFormat.Seal(DevelopmentSession.Copy(State));
}
public sealed class DevPreparedPreview
{
    internal object BeforeToken { get; }
    internal GameSession? Game { get; }
    internal DevCommandRecord[] Commands { get; }
    internal DevPreparedState? Strict { get; }
    internal DevRuntimeState? LegacyState { get; }
    private readonly DevPreviewState view;
    private readonly GameScene scene;
    public int AdvancedTicks { get; }
    public DevPreviewState View => view;
    public GameScene Scene => ScenePrefab.ValidateAndClone(scene);
    internal DevPreparedPreview(object token, DevRuntimeState metadata, GameSession? game,
        DevCommandRecord[] commands, int ticks, DevPreviewState view, DevPreparedState? strict = null, DevRuntimeState? legacy = null)
    { BeforeToken = token; Game = game; Commands = commands; AdvancedTicks = ticks; this.view = view;
        scene = game?.Scene ?? ScenePrefab.ValidateAndClone(metadata.RuntimeScene); Strict = strict; LegacyState = legacy; }
}

/// <summary>Single-owner, Host-owned complete primitive DTO graph. Runtime compiler/renderer services are external.</summary>
public sealed class DevelopmentSession
{
    public const int MaximumAdvanceTicks = 16;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly IGameModule module;
    private DevRuntimeState state;
    private GameSession? previewGame;
    private string? previewGameHash;
    private readonly List<DevCommandRecord> previewCommands = [];
    private bool previewDirty;
    private object publicationToken = new();
    private readonly bool legacyPreviewState = PreviewStateMode();
    private static bool PreviewStateMode() => Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_STATE") switch
    { null or "cached" => false, "legacy" => true, _ => throw new GameException("DEV_PREVIEW_STATE_MODE") };
    public DevelopmentSession(IGameModule module, GameScene editedScene, InputTape tape,
        DevGoalIdentity goal, DevVisualContract visual, bool liveInput = false)
    {
        this.module = module;
        var game = new GameSession(module, editedScene, tape, liveInput);
        state = Copy(new(1, DevelopmentFormat.ContractId, game.Snapshot(), editedScene, editedScene,
            "paused", 0, 1, 1, 1, "branch-000000", [new("branch-000000", null, 0, goal.ActiveCodeSha256, "initial")], [], [], goal, visual, []));
        Validate(state);
    }
    private void Owner(bool seal = true)
    { if (Environment.CurrentManagedThreadId != owner) throw new GameException("DEV_WRONG_EXECUTION_THREAD"); if (seal) SealPreview(); }
    private void SealPreview()
    {
        if (!previewDirty) return;
        // Only the private fork and append ledger are authoritative during preview. No unsealed Save is exported.
        var save = previewGame!.Snapshot();
        var sealedState = state with { Game = save, CommandJournal = [..state.CommandJournal, ..previewCommands] };
        state = sealedState; previewCommands.Clear(); previewDirty = false;
        // Sealing changes representation only: a candidate prepared from this simulation state stays valid.
    }
    private void ClearPreview()
    { previewGame = null; previewGameHash = null; previewCommands.Clear(); previewDirty = false; publicationToken = new(); }
    internal static DevRuntimeState Copy(DevRuntimeState value) => DevelopmentFormat.Parse(JsonSerializer.SerializeToUtf8Bytes(value, DevelopmentJson.Default.DevRuntimeState), DevelopmentJson.Default.DevRuntimeState);
    public DevSnapshot Snapshot() { Owner(); return DevelopmentFormat.Seal(Copy(state)); }
    public string CanonicalState { get { Owner(); return DevelopmentFormat.Canonical(state); } }
    public string StateSha256 => GameFormat.Hash(CanonicalState);
    public string RunMode { get { Owner(false); return state.RunMode; } }
    internal static DevPreviewState Preview(DevRuntimeState value, GameState? game = null, string? gameHash = null) => new(game ?? value.Game.State, gameHash ?? value.Game.StateSha256,
        value.RunMode, value.DataRevision, value.CodeEpoch, value.SimEpoch, value.RenderEpoch, value.BranchId,
        value.Goal.ActiveCodeSha256, value.Goal.GoalThresholdRaw, value.Visual.ManifestSha256);
    public DevPreviewState PreviewState() { Owner(false); return Preview(state, previewGame?.State, previewGameHash); }
    /// <summary>Accepted scene without serializing the full recovery snapshot or Input tape.</summary>
    public GameScene AcceptedScene() { Owner(false); return ScenePrefab.ValidateAndClone(previewGame?.Scene ?? state.RuntimeScene); }
    public DevPreparedPreview PreparePreviewTicks(int count)
    {
        Owner(false); if (count is < 1 or > MaximumAdvanceTicks) throw new GameException("DEV_ADVANCE_BOUNDS");
        if (state.RunMode != "playing") throw new GameException("DEV_RUN_MODE");
        if ((previewGame?.State ?? state.Game.State).Phase != "playing") throw new GameException("DEV_GAME_NOT_PLAYING");
        if (state.PendingData.Length != 0 || state.Game.LiveInput)
        {
            var strict = PrepareTicks(count); return new(publicationToken, strict.State, null, [], strict.AdvancedTicks, Preview(strict.State), strict);
        }
        if (legacyPreviewState) return PrepareLegacyPreview(count);
        var game = (previewGame ?? Game(state)).ForkForDevelopment();
        string beforeHash = previewGameHash ?? state.Game.StateSha256;
        var commands = new List<DevCommandRecord>(count); int ticks = 0;
        while (ticks < count && game.State.Phase == "playing")
        {
            if (game.PendingCountForDevelopment == 0 && game.State.Tick >= game.RecordedFrameCountForDevelopment) break;
            int ordinal = checked(state.CommandJournal.Length + previewCommands.Count + commands.Count);
            if (ordinal >= 16384) throw new GameException("DEV_COMMAND_JOURNAL");
            game.QueueNextRecordedForDevelopment();
            var advanced = game.Advance(); if (!advanced.Applied) throw new GameException(advanced.Code!);
            game.QueueNextRecordedForDevelopment();
            commands.Add(new(ordinal + 1L, "tick", "tick", game.State.Tick, beforeHash, advanced.StateSha256, "{}"));
            beforeHash = advanced.StateSha256; ticks++;
        }
        return new(publicationToken, state, game, commands.ToArray(), ticks, Preview(state, game.State, beforeHash));
    }
    private DevPreparedPreview PrepareLegacyPreview(int count)
    {
        SealPreview();
        // All shared graph nodes are private and immutable between strict publications. A local GameSession
        // preserves atomic failure safety without copying/rehashing unrelated visual payloads or old history.
        var next = state; GameSession? game = null; int ticks = 0;
        while (ticks < count && next.Game.State.Phase == "playing")
        {
            if (next.Game.Pending.Length == 0 && next.Game.State.Tick >= next.Game.InputTape.Frames.Length) break;
            if (next.CommandJournal.Length >= 16384) throw new GameException("DEV_COMMAND_JOURNAL");
            game ??= Game(next); var previous = next.Game;
            if (previous.Pending.Length == 0) game.Queue(previous.InputTape.Frames[checked((int)previous.State.Tick)]);
            var result = game.Advance(); if (!result.Applied) throw new GameException(result.Code!);
            var save = QueueNext(game);
            next = next with { Game = save, CommandJournal = [..next.CommandJournal,
                new(next.CommandJournal.Length + 1L, "tick", "tick", save.State.Tick,
                    previous.StateSha256, save.StateSha256, "{}")] };
            ticks++;
        }
        // Legacy control retains complete per-tick Save copies; GameSession still uses its validated Tape cache.
        return new(publicationToken, next, null, [], ticks, Preview(next), legacy: next);
    }
    public void CommitPreview(DevPreparedPreview candidate)
    {
        Owner(false); if (candidate is null || !ReferenceEquals(candidate.BeforeToken, publicationToken)) throw new GameException("DEV_CANDIDATE_STALE");
        if (candidate.Strict is not null) { CommitPrepared(candidate.Strict); return; }
        if (candidate.LegacyState is not null) { state = candidate.LegacyState; ClearPreview(); return; }
        if (candidate.Game is null) throw new GameException("DEV_PREVIEW_CANDIDATE");
        previewCommands.EnsureCapacity(checked(previewCommands.Count + candidate.Commands.Length));
        previewCommands.AddRange(candidate.Commands); previewGame = candidate.Game; previewGameHash = candidate.View.GameStateSha256;
        previewDirty = true; publicationToken = new();
    }
    public DevPreparedState PrepareCommand(string action, DevDataTransaction? transaction = null, string? undoTxId = null)
    {
        Owner(); var next = Copy(state); DevDataResult[] transactions = [];
        switch (action)
        {
            case "snapshot" or "capture": break;
            case "pause": next = next with { RunMode = "paused" }; break;
            case "play":
                if (next.Game.State.Phase == "title") { var game = Game(next); var result = game.Handle(new(game.NextUiSequence, "start")); if (!result.Applied) throw new GameException(result.Code!); next = next with { Game = game.Snapshot() }; }
                if (next.Game.State.Phase != "playing") throw new GameException("DEV_GAME_NOT_PLAYING"); next = next with { RunMode = "playing", Game = QueueNext(Game(next)) }; break;
            case "exit": next = next with { RunMode = "stopped" }; break;
            case "queueData":
                if (transaction is null) throw new GameException("DEV_DATA_REQUIRED");
                transaction = DevelopmentFormat.Parse(JsonSerializer.SerializeToUtf8Bytes(transaction, DevelopmentJson.Default.DevDataTransaction), DevelopmentJson.Default.DevDataTransaction);
                ValidateTransaction(transaction, next);
                var preview = next with { PendingData = [] }; foreach (var pending in next.PendingData) preview = Apply(preview, pending, next.Game.State.Tick).State;
                _ = Apply(preview, transaction, next.Game.State.Tick); next = next with { PendingData = [..next.PendingData, transaction] }; break;
            case "undo":
                if (undoTxId is null || next.PendingData.Length != 0) throw new GameException("DEV_UNDO_STALE");
                var prior = next.DataJournal.LastOrDefault(x => x.TxId == undoTxId && x.Applied) ?? throw new GameException("DEV_UNDO_UNKNOWN");
                if (prior.AfterRevision != next.DataRevision || prior.UndoOf is not null) throw new GameException("DEV_UNDO_STALE");
                var inverse = new DevDataTransaction(UndoTransactionId(prior.TxId, next.DataRevision), next.DataRevision, "explicit-undo", prior.Changes.Select(x => new DevFieldChange(x.TargetId, x.FieldId, x.ValueType, x.OldBoolValue)).ToArray(), prior.TxId);
                ValidateTransaction(inverse, next); _ = Apply(next, inverse, next.Game.State.Tick); next = next with { PendingData = [inverse] }; break;
            case "applyData" or "step" or "tick":
                if (action == "step" && next.RunMode != "paused" || action == "tick" && next.RunMode != "playing") throw new GameException("DEV_RUN_MODE");
                if (action != "applyData" && next.Game.State.Phase != "playing") throw new GameException("DEV_GAME_NOT_PLAYING");
                var results = new List<DevDataResult>();
                long appliedTick = next.Game.State.Tick + (action == "applyData" ? 0 : 1);
                foreach (var change in next.PendingData) { var applied = Apply(next, change, appliedTick); next = applied.State; results.Add(applied.Result); }
                next = next with { PendingData = [] }; transactions = results.ToArray();
                if (action != "applyData")
                {
                    var game = Game(next); var save = game.Snapshot();
                    if (save.Pending.Length == 0)
                    {
                        long tick = save.State.Tick + 1; if (tick > save.InputTape.Frames.Length) throw new GameException("DEV_INPUT_END");
                        game.Queue(save.InputTape.Frames[checked((int)tick - 1)]);
                    }
                    var advanced = game.Advance(); if (!advanced.Applied) throw new GameException(advanced.Code!); next = next with { Game = QueueNext(game) };
                }
                break;
            case "reset":
                long oldTick = next.Game.State.Tick; string parent = next.BranchId, branch = "branch-" + next.Branches.Length.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
                var reset = new GameSession(module, next.EditedScene, next.Game.InputTape, next.Game.LiveInput);
                next = next with { Game = reset.Snapshot(), RuntimeScene = next.EditedScene, RunMode = "paused", DataRevision = checked(next.DataRevision + 1), PendingData = [], BranchId = branch, Branches = [..next.Branches, new(branch, parent, oldTick, next.Goal.ActiveCodeSha256, "explicit-reset")] };
                break;
            default: throw new GameException("DEV_ACTION");
        }
        next = Record(next, action, action == "reset" ? "explicit-reset" : action);
        Validate(next); return new(next, StateSha256, transactions);
    }
    /// <summary>Integrate every fixed physics tick on the same owner, publishing only the batch boundary.</summary>
    public DevPreparedState PrepareTicks(int count)
    {
        Owner(); if (count is < 1 or > MaximumAdvanceTicks) throw new GameException("DEV_ADVANCE_BOUNDS");
        if (state.RunMode != "playing") throw new GameException("DEV_RUN_MODE");
        if (state.Game.State.Phase != "playing") throw new GameException("DEV_GAME_NOT_PLAYING");
        string beforeSha = StateSha256; var next = Copy(state); var results = new List<DevDataResult>();
        GameSession? game = null; int advancedTicks = 0;
        while (advancedTicks < count && next.Game.State.Phase == "playing")
        {
            // A finite input tape can end before a whole requested batch. Retain pending data then,
            // exactly as a rejected single tick would; no physics tick or input is invented.
            if (next.Game.Pending.Length == 0 && next.Game.State.Tick >= next.Game.InputTape.Frames.Length) break;
            var previous = next;
            if (game is null)
            {
                foreach (var change in next.PendingData)
                {
                    var applied = Apply(next, change, next.Game.State.Tick + 1, validateGame: false);
                    next = applied.State; results.Add(applied.Result);
                }
                next = next with { PendingData = [] };
                game = Game(next);
            }
            if (next.Game.Pending.Length == 0) game.Queue(next.Game.InputTape.Frames[checked((int)next.Game.State.Tick)]);
            var advanced = game.Advance(); if (!advanced.Applied) throw new GameException(advanced.Code!);
            next = next with { Game = QueueNext(game) };
            // Preserve the exact single-tick journal, including the pre-data first-tick hash.
            next = next with { CommandJournal = [..next.CommandJournal, new(next.CommandJournal.Length + 1L,
                "tick", "tick", next.Game.State.Tick, GameFormat.Hash(GameFormat.Canonical(previous.Game.State)),
                next.Game.StateSha256, "{}")] };
            advancedTicks++;
        }
        Validate(next); return new(next, beforeSha, results.ToArray(), advancedTicks);
    }
    public DevPreparedState PrepareGoal(DevGoalIdentity goal, string reason)
    {
        Owner(); return PrepareGoalFrom(state, goal, reason);
    }
    private DevPreparedState PrepareGoalFrom(DevRuntimeState before, DevGoalIdentity goal, string reason)
    {
        var next = Copy(before); ValidateGoal(goal);
        if (goal.ActiveCodeSha256 == next.Goal.ActiveCodeSha256) return new(next, GameFormat.Hash(DevelopmentFormat.Canonical(before)), []);
        string branch = "branch-" + next.Branches.Length.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        next = next with { Goal = goal, CodeEpoch = checked(next.CodeEpoch + 1), SimEpoch = checked(next.SimEpoch + 1), BranchId = branch, Branches = [..next.Branches, new(branch, next.BranchId, next.Game.State.Tick, goal.ActiveCodeSha256, reason)] };
        next = Record(next, "method", reason, before); next = Copy(next); Validate(next); return new(next, GameFormat.Hash(DevelopmentFormat.Canonical(before)), []);
    }
    public DevPreparedState PrepareVisual(DevVisualContract visual, long renderEpoch)
    {
        Owner(); if (renderEpoch != state.RenderEpoch + 1) throw new GameException("DEV_RENDER_EPOCH");
        var next = Copy(Copy(state) with { Visual = visual, RenderEpoch = renderEpoch }); next = Record(next, "asset", "accepted-visual-update"); Validate(next); return new(next, StateSha256, []);
    }
    public void CommitPrepared(DevPreparedState candidate)
    {
        Owner(); if (candidate is null || candidate.BeforeSha != StateSha256) throw new GameException("DEV_CANDIDATE_STALE");
        // Validate a final independent copy before publishing any authoritative reference.
        var copy = Copy(candidate.State); Validate(copy); state = copy; ClearPreview();
    }
    public void Restore(DevSnapshot snapshot, DevRestoreMode mode, DevGoalIdentity effectiveGoal)
    {
        Owner(); if (snapshot is null || snapshot.State is null || snapshot.SchemaVersion != 1) throw new GameException("DEV_SNAPSHOT_SCHEMA");
        var copy = Copy(snapshot.State); var sealedCopy = DevelopmentFormat.Seal(copy);
        if (snapshot.StateSha256 != sealedCopy.StateSha256 || snapshot.ContentSha256 != sealedCopy.ContentSha256) throw new GameException("DEV_SNAPSHOT_HASH");
        if (copy.EditedScene is null || copy.EditedScene.SceneSha256 != state.EditedScene.SceneSha256) throw new GameException("DEV_EDITOR_SCENE_INCOMPATIBLE");
        Validate(copy);
        if (mode == DevRestoreMode.Exact && effectiveGoal.ActiveCodeSha256 != copy.Goal.ActiveCodeSha256) throw new GameException("DEV_CODE_INCOMPATIBLE");
        if (mode == DevRestoreMode.CodeChange && effectiveGoal.ActiveCodeSha256 != copy.Goal.ActiveCodeSha256)
        {
            copy = Copy(PrepareGoalFrom(copy, effectiveGoal, "actual-rebuild-code-change").State);
        }
        Validate(copy); state = copy; ClearPreview();
    }
    private GameSession Game(DevRuntimeState value)
    {
        var game = new GameSession(module, value.RuntimeScene, value.Game.InputTape, value.Game.LiveInput);
        var restored = game.RestoreScene(value.RuntimeScene, value.Game); if (!restored.Applied) throw new GameException(restored.Code!); return game;
    }
    private static GameSave QueueNext(GameSession game)
    {
        var save = game.Snapshot(); if (save.State.Phase == "playing" && save.Pending.Length == 0 && save.State.Tick < save.InputTape.Frames.Length) game.Queue(save.InputTape.Frames[checked((int)save.State.Tick)]);
        return game.Snapshot();
    }
    private DevRuntimeState Record(DevRuntimeState value, string action, string reason, DevRuntimeState? previous = null)
    {
        previous ??= state;
        if (DevelopmentFormat.Canonical(value) == DevelopmentFormat.Canonical(previous)) return value;
        string before = GameFormat.Hash(GameFormat.Canonical(previous.Game.State)), after = GameFormat.Hash(GameFormat.Canonical(value.Game.State));
        string details = action == "reset" ? "{\"lostPendingInput\":" + previous.Game.Pending.Length + ",\"lostPendingData\":" + previous.PendingData.Length + ",\"lostPendingInputSha256\":\"" + GameFormat.Hash(JsonSerializer.Serialize(previous.Game.Pending, DevelopmentJson.Default.InputFrameArray)) + "\",\"lostPendingDataSha256\":\"" + GameFormat.Hash(JsonSerializer.Serialize(previous.PendingData, DevelopmentJson.Default.DevDataTransactionArray)) + "\",\"oldInputTapeSha256\":\"" + previous.Game.State.InputTapeSha256 + "\",\"oldFullStateSha256\":\"" + GameFormat.Hash(DevelopmentFormat.Canonical(previous)) + "\"}" : "{}";
        return value with { CommandJournal = [..value.CommandJournal, new(value.CommandJournal.Length + 1L, action, reason, value.Game.State.Tick, before, after, details)] };
    }
    private static void ValidateTransaction(DevDataTransaction tx, DevRuntimeState value)
    {
        ValidateTransactionShape(tx);
        if (tx.ExpectedRevision != value.DataRevision + value.PendingData.Length || value.PendingData.Length >= 256 || value.PendingData.Any(x => x.TxId == tx.TxId) || value.DataJournal.Any(x => x.TxId == tx.TxId)) throw new GameException("DEV_DATA_TRANSACTION");
        if (tx.UndoOf is not null) ValidateUndo(tx, value.DataJournal, tx.ExpectedRevision);
    }
    private static void ValidateTransactionShape(DevDataTransaction tx)
    {
        if (tx is null || !ReloadFormat.Uuid(tx.TxId) || !Reason(tx.Reason) || tx.Changes is not { Length: > 0 and <= 32 } || tx.ExpectedRevision is < 0 or > 10000 || tx.UndoOf is not null && !ReloadFormat.Uuid(tx.UndoOf)) throw new GameException("DEV_DATA_TRANSACTION");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in tx.Changes) if (item is null || item.TargetId != "65000000-0000-4000-8000-000000000002" || item.FieldId != 4 || item.ValueType != "bool" || item.BoolValue is null || item.RawValue is not null || !fields.Add(item.TargetId + ":" + item.FieldId)) throw new GameException("DEV_DATA_FIELD");
    }
    public static bool Reason(string? value) => value is { Length: > 0 and <= 256 } && !value.Any(char.IsControl);
    public static string UndoTransactionId(string original, long revision)
    {
        if (!ReloadFormat.Uuid(original) || revision is < 0 or > 10000) throw new GameException("DEV_UNDO_STALE");
        byte[] bytes = Convert.FromHexString(GameFormat.Hash("p6-development-undo-v1\n" + original + "\n" + revision.ToString(System.Globalization.CultureInfo.InvariantCulture)))[..16];
        bytes[6] = (byte)((bytes[6] & 15) | 128); bytes[8] = (byte)((bytes[8] & 63) | 128);
        string h = Convert.ToHexStringLower(bytes); return h[..8] + "-" + h[8..12] + "-" + h[12..16] + "-" + h[16..20] + "-" + h[20..32];
    }
    private static void ValidateUndo(DevDataTransaction tx, DevDataResult[] journal, long revision)
    {
        var original = journal.LastOrDefault(x => x.TxId == tx.UndoOf);
        if (original is null || original.UndoOf is not null || original.AfterRevision != revision || tx.TxId != UndoTransactionId(original.TxId, revision) || tx.Changes.Length != original.Changes.Length || !tx.Changes.Select(x => x.BoolValue).SequenceEqual(original.Changes.Select(x => (bool?)x.OldBoolValue))) throw new GameException("DEV_UNDO_STALE");
    }
    private (DevRuntimeState State, DevDataResult Result) Apply(DevRuntimeState value, DevDataTransaction tx, long appliedTick, bool validateGame = true)
    {
        if (tx.ExpectedRevision != value.DataRevision) throw new GameException("DEV_DATA_REVISION");
        var scene = value.RuntimeScene; var boxes = scene.Boxes.ToArray(); var fields = new List<DevAppliedField>();
        foreach (var change in tx.Changes)
        {
            int index = Array.FindIndex(boxes, x => x.Id == change.TargetId); if (index < 0) throw new GameException("DEV_DATA_TARGET");
            fields.Add(new(change.TargetId, change.FieldId, change.ValueType, boxes[index].Enabled, change.BoolValue!.Value)); boxes[index] = boxes[index] with { Enabled = change.BoolValue.Value };
        }
        scene = scene with { Boxes = boxes, SceneSha256 = "" }; scene = scene with { SceneSha256 = ScenePrefab.SceneHash(scene) };
        var gameState = value.Game.State with { SceneSha256 = scene.SceneSha256 }; var save = value.Game with { State = gameState, StateSha256 = GameFormat.Hash(GameFormat.Canonical(gameState)), ContentSha256 = "" }; save = save with { ContentSha256 = GameFormat.SaveHash(save) };
        var result = new DevDataResult(tx.TxId, true, null, tx.Reason, appliedTick, value.DataRevision, checked(value.DataRevision + 1), fields.ToArray(), tx.UndoOf);
        var next = value with { Game = save, RuntimeScene = scene, DataRevision = result.AfterRevision, DataJournal = [..value.DataJournal, result] };
        if (validateGame) _ = Game(next); return (next, result);
    }
    public static void ValidateGoal(DevGoalIdentity goal)
    {
        if (goal is null || goal.AbiId != DevelopmentFormat.GoalAbi || !GameFormat.IsHash(goal.CompiledSourceSha256) || !GameFormat.IsHash(goal.ActiveSourceSha256) || goal.ActiveCodeSha256 != goal.ActiveSourceSha256 || goal.Generation is < 0 or > 10000 || goal.GoalThresholdRaw is not ("12884901888" or "17179869184")) throw new GameException("DEV_GOAL_IDENTITY");
        byte[] source = Decode(goal.SourceUtf8Base64, 65536); if (GameFormat.Hash(source) != goal.ActiveSourceSha256 || DevelopmentGoalSource.Inspect(source) != goal.GoalThresholdRaw) throw new GameException("DEV_GOAL_SOURCE");
        if (goal.CompiledSourceSha256 != GameFormat.Hash(DevelopmentGoalSource.Create(DevelopmentGoalSource.DefaultThreshold)) && goal.CompiledSourceSha256 != GameFormat.Hash(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold))) throw new GameException("DEV_GOAL_COMPILED_LINEAGE");
    }
    public static byte[] Decode(string? base64, int maximum)
    {
        if (base64 is null || base64.Length > (long)maximum * 4 / 3 + 4) throw new GameException("DEV_PAYLOAD_BOUNDS");
        try { byte[] bytes = Convert.FromBase64String(base64); if (bytes.Length > maximum || Convert.ToBase64String(bytes) != base64) throw new GameException("DEV_PAYLOAD_FORMAT"); return bytes; } catch (FormatException) { throw new GameException("DEV_PAYLOAD_FORMAT"); }
    }
    public static void ValidateVisual(DevVisualContract visual)
    {
        if (visual is null || visual.SchemaVersion != 1 || visual.Assets is null || visual.Assets.Length > 32 || visual.ManifestSha256 != DevelopmentFormat.VisualHash(visual)) throw new GameException("DEV_VISUAL_CONTRACT");
        string? previous = null;
        foreach (var asset in visual.Assets)
        {
            if (asset is null || asset.Kind is not ("mesh" or "texture" or "forward-fragment" or "render-pipeline") || asset.StableId is not { Length: > 0 and <= 128 } || (asset.EncodingVersion != 1 && !(asset.Kind == "texture" && asset.EncodingVersion == 2 || asset.Kind == "render-pipeline" && asset.EncodingVersion is 2 or 3 or 4 or 5 or 6)) || !GameFormat.IsHash(asset.SourceSha256) || !GameFormat.IsHash(asset.CookedSha256) || asset.SourceDescriptor is not { Length: > 0 and <= 1024 }) throw new GameException("DEV_VISUAL_ASSET");
            string key = asset.Kind + ":" + asset.StableId; if (previous is not null && string.CompareOrdinal(previous, key) >= 0) throw new GameException("DEV_VISUAL_ORDER"); previous = key;
            byte[] bytes = Decode(asset.PayloadBase64, DevRenderPipelineBudget.AssetLimit(asset.Kind,asset.EncodingVersion)); if (bytes.LongLength != asset.LogicalBytes || GameFormat.Hash(bytes) != asset.CookedSha256) throw new GameException("DEV_VISUAL_HASH");
        }
    }
    private void Validate(DevRuntimeState value)
    {
        if (value is null || value.SchemaVersion != 1 || value.ContractId != DevelopmentFormat.ContractId || value.Game is null || value.PendingData is null || value.DataJournal is null || value.CommandJournal is null || value.Branches is null || value.PendingData.Length > 256 || value.DataJournal.Length > 10000 || value.CommandJournal.Length > 16384 || value.Branches.Length is < 1 or > 10000 || value.DataRevision is < 0 or > 10000 || value.CodeEpoch is < 1 or > 10000 || value.SimEpoch is < 1 or > 10000 || value.RenderEpoch is < 1 or > 10000 || value.RunMode is not ("paused" or "playing" or "stopped")) throw new GameException("DEV_STATE_SCHEMA");
        ValidateGoal(value.Goal); ValidateVisual(value.Visual); _ = ScenePrefab.ValidateAndClone(value.EditedScene); _ = Game(value);
        if (value.Game.State.Phase == "goal" && value.Game.State.Body.Position.XRaw < GameFormat.Raw(value.Goal.GoalThresholdRaw)) throw new GameException("DEV_GOAL_STATE");
        var baseline = value.EditedScene; const string gateId = "65000000-0000-4000-8000-000000000002";
        var gate = value.RuntimeScene.Boxes.SingleOrDefault(x => x.Id == gateId) ?? throw new GameException("DEV_DATA_TARGET");
        var originalGate = baseline.Boxes.SingleOrDefault(x => x.Id == gateId) ?? throw new GameException("DEV_DATA_TARGET");
        var expectedScene = baseline with { Boxes = baseline.Boxes.Select(x => x.Id == gateId ? x with { Enabled = gate.Enabled } : x).ToArray(), SceneSha256 = "" };
        expectedScene = expectedScene with { SceneSha256 = ScenePrefab.SceneHash(expectedScene) };
        if (expectedScene.SceneSha256 != value.RuntimeScene.SceneSha256) throw new GameException("DEV_SCENE_UNSUPPORTED");
        int resetBranches = 0;
        for (int n = 0; n < value.Branches.Length; n++)
        {
            var row = value.Branches[n];
            if (row is null || row.Id != "branch-" + n.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) || row.ParentId != (n == 0 ? null : value.Branches[n - 1].Id) || row.ChangeTick is < 0 or > 4096 || !GameFormat.IsHash(row.CodeHash) || !Reason(row.Reason) || n == 0 && (row.ChangeTick != 0 || row.Reason != "initial")) throw new GameException("DEV_BRANCH");
            if (row.Reason == "explicit-reset") { resetBranches++; if (n == 0 || row.CodeHash != value.Branches[n - 1].CodeHash) throw new GameException("DEV_BRANCH"); }
        }
        if (value.Branches[^1].Id != value.BranchId || value.Branches[^1].CodeHash != value.Goal.ActiveCodeSha256 || value.CodeEpoch != value.Branches.Length - resetBranches || value.SimEpoch != value.CodeEpoch) throw new GameException("DEV_BRANCH");
        var ids = new HashSet<string>(StringComparer.Ordinal); bool enabled = originalGate.Enabled; long lastRevision = 0;
        for (int n = 0; n < value.DataJournal.Length; n++)
        {
            var row = value.DataJournal[n];
            if (row is null || !row.Applied || row.Code is not null || !ReloadFormat.Uuid(row.TxId) || !ids.Add(row.TxId) || !Reason(row.Reason) || row.AppliedTick is < 0 or > 4096 || row.BeforeRevision < lastRevision || row.AfterRevision != row.BeforeRevision + 1 || row.AfterRevision > value.DataRevision || row.Changes is not { Length: 1 }) throw new GameException("DEV_JOURNAL_SCHEMA");
            if (row.BeforeRevision > lastRevision) enabled = originalGate.Enabled; // Explicit Reset revision(s) restore the saved editor Scene.
            var field = row.Changes[0]; if (field is null || field.TargetId != gateId || field.FieldId != 4 || field.ValueType != "bool" || field.OldBoolValue != enabled) throw new GameException("DEV_JOURNAL_FIELD");
            if (row.UndoOf is not null) ValidateUndo(new(row.TxId, row.BeforeRevision, row.Reason, [new(field.TargetId, field.FieldId, "bool", field.NewBoolValue)], row.UndoOf), value.DataJournal[..n], row.BeforeRevision);
            enabled = field.NewBoolValue; lastRevision = row.AfterRevision;
        }
        if (value.DataRevision > lastRevision) enabled = originalGate.Enabled;
        if (enabled != gate.Enabled || value.DataRevision != value.DataJournal.Length + resetBranches) throw new GameException("DEV_JOURNAL_REVISION");
        var preview = value with { PendingData = [] };
        for (int n = 0; n < value.PendingData.Length; n++)
        {
            var tx = value.PendingData[n]; ValidateTransactionShape(tx);
            if (!ids.Add(tx.TxId) || tx.ExpectedRevision != value.DataRevision + n) throw new GameException("DEV_DATA_REVISION");
            if (tx.UndoOf is not null) ValidateUndo(tx, preview.DataJournal, tx.ExpectedRevision);
            preview = Apply(preview, tx, value.Game.State.Tick).State;
        }
        int resetCommands = 0, methodCommands = 0, assetCommands = 0;
        long journalTick = 0; string journalMode = "paused";
        for (int n = 0; n < value.CommandJournal.Length; n++)
        {
            var row = value.CommandJournal[n];
            if (row is null || row.Ordinal != n + 1L || !GameFormat.IsHash(row.BeforeGameStateSha256) || !GameFormat.IsHash(row.AfterGameStateSha256) || row.Action is not ("play" or "pause" or "exit" or "queueData" or "undo" or "applyData" or "step" or "tick" or "reset" or "method" or "asset") || !Reason(row.Reason) || row.AppliedTick is < 0 or > 4096 || row.DetailsJson is null || DevelopmentFormat.Utf8.GetByteCount(row.DetailsJson) > 65536) throw new GameException("DEV_COMMAND_JOURNAL");
            if (n > 0 && value.CommandJournal[n - 1].AfterGameStateSha256 != row.BeforeGameStateSha256) throw new GameException("DEV_COMMAND_CHAIN");
            if (row.Action == "step" && journalMode != "paused" || row.Action == "tick" && journalMode != "playing") throw new GameException("DEV_COMMAND_RUN_MODE");
            if (row.Action is "step" or "tick") journalTick++;
            if (row.Action == "reset") { journalTick = 0; journalMode = "paused"; }
            else if (row.Action == "play") journalMode = "playing";
            else if (row.Action == "pause") journalMode = "paused";
            else if (row.Action == "exit") journalMode = "stopped";
            if (row.AppliedTick != journalTick || journalTick > value.Game.InputTape.Frames.Length) throw new GameException("DEV_COMMAND_TICK");
            using var details = GameFormat.ParseStrict(DevelopmentFormat.Utf8.GetBytes(row.DetailsJson), 65536); if (details.RootElement.ValueKind != JsonValueKind.Object) throw new GameException("DEV_COMMAND_DETAILS");
            if (row.Action == "reset") { resetCommands++; string[] required = ["lostPendingInput", "lostPendingData", "lostPendingInputSha256", "lostPendingDataSha256", "oldInputTapeSha256", "oldFullStateSha256"]; if (details.RootElement.EnumerateObject().Count() != required.Length || required.Any(x => !details.RootElement.TryGetProperty(x, out _))) throw new GameException("DEV_COMMAND_DETAILS"); foreach (string name in required[2..]) if (!GameFormat.IsHash(details.RootElement.GetProperty(name).GetString())) throw new GameException("DEV_COMMAND_DETAILS"); foreach (string name in required[..2]) if (!details.RootElement.GetProperty(name).TryGetInt32(out int count) || count is < 0 or > 256) throw new GameException("DEV_COMMAND_DETAILS"); }
            else if (details.RootElement.EnumerateObject().Any()) throw new GameException("DEV_COMMAND_DETAILS");
            if (row.Action == "method") methodCommands++; if (row.Action == "asset") assetCommands++;
        }
        if (journalTick != value.Game.State.Tick || journalMode != value.RunMode || value.CommandJournal.Length > 0 && value.CommandJournal[^1].AfterGameStateSha256 != GameFormat.Hash(GameFormat.Canonical(value.Game.State))) throw new GameException("DEV_COMMAND_FRONTIER");
        if (resetCommands != resetBranches || methodCommands != value.CodeEpoch - 1 || assetCommands != value.RenderEpoch - 1) throw new GameException("DEV_COMMAND_HISTORY");
    }
}
