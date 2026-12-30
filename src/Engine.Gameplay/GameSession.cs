using Engine.Core.Numerics.Prototypes;
using Engine.Core.Timing;
using System.Text.Json;

namespace Engine.Gameplay;

public sealed class GameSession
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly IGameModule module;
    private GameScene scene;
    private GameState state;
    private Queue<InputFrame> pending = new();
    private InputTape tape;
    // This tape graph is owned here and never mutated. Public exports are copies; a live recording
    // replaces the whole graph only after validation, so its canonical hash remains reusable.
    private string tapeSha256;
    private readonly bool liveInput;
    public GameSession(IGameModule module, InputTape inputTape, bool liveInput = false)
        : this(module, module.CreateScene(), inputTape, liveInput) { }
    /// <summary>Explicit validated Scene for the development host; no implicit source reread.</summary>
    public GameSession(IGameModule module, GameScene initialScene, InputTape inputTape, bool liveInput = false)
        : this(module, initialScene, inputTape, liveInput, FixedStepLoop.DefaultTickHz) { }

    /// <summary>Explicit compatibility rate. New games default to engine-owned 50 Hz fixed updates.</summary>
    public GameSession(IGameModule module, GameScene initialScene, InputTape inputTape, bool liveInput, int fixedTicksPerSecond)
    {
        this.module = module; scene = ScenePrefab.ValidateAndClone(initialScene);
        InputRouter.ValidateTape(inputTape); tape = CloneTape(inputTape); InputRouter.ValidateTape(tape); this.liveInput = liveInput;
        tapeSha256 = InputRouter.TapeHash(tape); state = Initial(tape.BindingSha256, tapeSha256, fixedTicksPerSecond); Validate(state);
    }
    private GameSession(GameSession source)
    {
        source.Owner(); module = source.module; liveInput = source.liveInput;
        scene = source.scene with { Boxes = [..source.scene.Boxes] }; state = source.state;
        pending = new(source.pending.Select(Clone)); tape = source.tape; tapeSha256 = source.tapeSha256;
    }
    /// <summary>Trusted owner-only candidate. Shares only the private immutable tape; mutable scene/pending arrays remain independent.</summary>
    internal GameSession ForkForDevelopment() { Owner(); return new(this); }
    internal int PendingCountForDevelopment { get { Owner(); return pending.Count; } }
    internal int RecordedFrameCountForDevelopment { get { Owner(); return tape.Frames.Length; } }
    internal bool LiveInputForDevelopment { get { Owner(); return liveInput; } }
    /// <summary>Queue the next private recorded frame without exporting a complete tape or save.</summary>
    internal bool QueueNextRecordedForDevelopment()
    {
        Owner(); if (liveInput) throw new GameException("INPUT_RECORDED_REQUIRED");
        if (state.Phase != "playing" || pending.Count != 0 || state.Tick >= tape.Frames.Length) return false;
        Queue(tape.Frames[checked((int)state.Tick)]); return true;
    }
    public GameState State { get { Owner(); return state; } }
    public int FixedTicksPerSecond { get { Owner(); return SpherePhysics.TicksPerSecond(state.PhysicsContract); } }
    public double FixedDeltaSeconds => 1d / FixedTicksPerSecond;
    public GameScene Scene { get { Owner(); return ScenePrefab.ValidateAndClone(scene); } }
    public InputFrame[] Pending { get { Owner(); return pending.Select(Clone).ToArray(); } }
    public InputTape InputTape { get { Owner(); return CloneTape(tape); } }
    /// <summary>The recorded input holds no further frame, or no further packet. A live game stops here; its state stays valid and can be saved.</summary>
    public bool RecordingFull { get { Owner(); return state.Tick >= InputRouter.MaximumFrames || tape.RawPackets.Length >= InputRouter.MaximumPackets; } }
    public long NextUiSequence { get { Owner(); return state.UiSequence + 1; } }
    private void Owner() { if (Environment.CurrentManagedThreadId != owner) throw new GameException("GAME_WRONG_EXECUTION_THREAD"); }
    private GameState Initial(string binding, string input, int tickHz) => new(2, module.GameId, module.LogicId, SpherePhysics.ContractForRate(tickHz), scene.Id, scene.SceneSha256, scene.AssetManifestSha256,
        binding, input, 0, 0, 0, 0, "title", "title", scene.InitialBody, false, 0, new(500, "Desktop", false));
    private static InputFrame Clone(InputFrame frame) => frame with { Events = [..frame.Events] };
    private static InputTape CloneTape(InputTape value) => value with { Profile = value.Profile with { Bindings = [..value.Profile.Bindings] }, RawPackets = [..value.RawPackets], Frames = value.Frames.Select(Clone).ToArray() };
    public UiElement[] Ui() { Owner(); return module.DescribeUi(state); }
    public GameResult Handle(UiAction action)
    {
        Owner(); var old = state;
        try
        {
            if (action is null || action.Sequence != state.UiSequence + 1) throw new GameException("UI_SEQUENCE");
            var candidate = state with { UiSequence = action.Sequence };
            switch (action.Action)
            {
                case "start" when state.Phase == "title": candidate = candidate with { Phase = "playing", ReturnPhase = "playing" }; break;
                case "pause" when state.Phase == "playing": candidate = candidate with { Phase = "paused", ReturnPhase = "paused" }; break;
                case "options" when state.Phase is "title" or "paused": candidate = candidate with { Phase = "options", ReturnPhase = state.Phase }; break;
                case "back" when state.Phase == "options": candidate = candidate with { Phase = state.ReturnPhase }; break;
                case "resume" when state.Phase == "paused": candidate = candidate with { Phase = "playing", ReturnPhase = "playing" }; break;
                case "volume" when state.Phase == "options" && action.Value is >= 0 and <= 1000: candidate = candidate with { Settings = state.Settings with { MasterGainPermille = action.Value } }; break;
                case "mute" when state.Phase == "options": candidate = candidate with { Settings = state.Settings with { Muted = !state.Settings.Muted } }; break;
                case "quality" when state.Phase == "options" && action.Value is 0 or 1: candidate = candidate with { Settings = state.Settings with { QualityProfile = action.Value == 0 ? "Desktop" : "MobilePreview" } }; break;
                case "remap" when state.Phase == "options": candidate = candidate with { Settings = state.Settings with { MoveKey = state.Settings.MoveKey == 39 ? 68 : 39 } }; break;
                case "reset": candidate = Initial(state.BindingSha256, state.InputTapeSha256, FixedTicksPerSecond); break;
                case "save" when state.Phase is "playing" or "paused" or "goal": break;
                default: throw new GameException("UI_ACTION_PHASE");
            }
            if (action.Action == "reset") Restart(candidate, scene);
            else { Validate(candidate); state = candidate; }
            return Result(true, null);
        }
        catch (GameException error) { state = old; return Result(false, error.Code); }
    }
    public void Queue(InputFrame frame)
    {
        Owner(); if (frame is null || pending.Count >= 256 || frame.Tick != state.Tick + pending.Count + 1) throw new GameException("INPUT_FRAME_SEQUENCE");
        long seq = state.InputSequence; foreach (var existing in pending) if (existing.Events.Length != 0) seq = existing.Events[^1].Sequence;
        ValidateFrame(frame, seq); MatchTapeFrame(frame, tape); pending.Enqueue(Clone(frame));
    }
    public GameResult Advance()
    {
        Owner(); if (state.Phase != "playing") return Result(false, "GAME_NOT_PLAYING"); if (pending.Count == 0) return Result(false, "INPUT_EMPTY");
        var result = Step(pending.Peek()); if (result.Applied) pending.Dequeue(); return result;
    }
    public GameResult Step(InputFrame frame) => StepCandidate(frame, tape, tapeSha256);
    /// <summary>Publish a fully validated live recording prefix plus its one pending frame, without integrating physics.</summary>
    public GameResult BindRecording(InputTape candidateTape)
    {
        Owner(); if (!liveInput) return Result(false, "INPUT_LIVE_DISABLED");
        try
        {
            InputRouter.ValidateTape(candidateTape);
            if (candidateTape.BindingSha256 != tape.BindingSha256 || candidateTape.Frames.Length < state.Tick || candidateTape.Frames.Length > state.Tick + 1 || candidateTape.RawPackets.Length < tape.RawPackets.Length || !candidateTape.RawPackets.Take(tape.RawPackets.Length).SequenceEqual(tape.RawPackets)) throw new GameException("INPUT_LIVE_PREFIX");
            for (int i = 0; i < state.Tick; i++) if (!candidateTape.Frames[i].Events.SequenceEqual(tape.Frames[i].Events)) throw new GameException("INPUT_LIVE_PREFIX");
            var nextTape = CloneTape(candidateTape); InputRouter.ValidateTape(nextTape); var nextPending = new Queue<InputFrame>();
            if (nextTape.Frames.Length > state.Tick) { var frame = nextTape.Frames[checked((int)state.Tick)]; ValidateFrame(frame, state.InputSequence); nextPending.Enqueue(Clone(frame)); }
            string nextTapeSha256 = InputRouter.TapeHash(nextTape);
            var candidate = state with { InputTapeSha256 = nextTapeSha256 }; Validate(candidate);
            state = candidate; tape = nextTape; tapeSha256 = nextTapeSha256; pending = nextPending; return Result(true, null);
        }
        catch (GameException error) { return Result(false, error.Code); }
    }
    public GameResult StepLive(InputTape candidateTape)
    {
        Owner(); if (!liveInput) return Result(false, "INPUT_LIVE_DISABLED");
        try { InputRouter.ValidateTape(candidateTape); if (candidateTape.BindingSha256 != tape.BindingSha256 || candidateTape.Frames.Length != state.Tick + 1 || !candidateTape.RawPackets.Take(tape.RawPackets.Length).SequenceEqual(tape.RawPackets) || !candidateTape.Frames.Take(tape.Frames.Length).Select(x => JsonSerializer.Serialize(x, GameJson.Default.InputFrame)).SequenceEqual(tape.Frames.Select(x => JsonSerializer.Serialize(x, GameJson.Default.InputFrame)))) throw new GameException("INPUT_LIVE_PREFIX"); var nextTape = CloneTape(candidateTape); InputRouter.ValidateTape(nextTape); return StepCandidate(nextTape.Frames[^1], nextTape, InputRouter.TapeHash(nextTape)); }
        catch (GameException error) { return Result(false, error.Code); }
    }
    private static void MatchTapeFrame(InputFrame frame, InputTape inputTape)
    {
        if (frame.Tick < 1 || frame.Tick > inputTape.Frames.Length || !frame.Events.SequenceEqual(inputTape.Frames[checked((int)frame.Tick - 1)].Events)) throw new GameException("INPUT_FRAME_BINDING");
    }
    private GameResult StepCandidate(InputFrame frame, InputTape candidateTape, string candidateTapeSha256)
    {
        Owner();
        try
        {
            if (state.Phase != "playing") throw new GameException("GAME_NOT_PLAYING");
            if (frame is null || frame.Tick != state.Tick + 1) throw new GameException("INPUT_FRAME_SEQUENCE"); ValidateFrame(frame, state.InputSequence); MatchTapeFrame(frame, candidateTape);
            long held = state.HeldDriveRaw, sequence = state.InputSequence; bool gate = state.GateOpen;
            foreach (var e in frame.Events) { sequence = e.Sequence; if (e.Action == "drive") held = e.ValueRaw; else if (e.Edge == "down" && e.ValueRaw != 0) gate = !gate; }
            var candidate = state with { HeldDriveRaw = held, GateOpen = gate, InputSequence = sequence };
            var physical = SpherePhysics.Advance(candidate.Body, module.Colliders(scene, candidate), held, state.Tick, FixedTicksPerSecond);
            candidate = candidate with { Body = physical.Body, Tick = frame.Tick, InputCursor = checked(state.InputCursor + 1), InputTapeSha256 = candidateTapeSha256 };
            if (module.IsGoal(candidate.Body)) candidate = candidate with { Phase = "goal", ReturnPhase = "goal" };
            Validate(candidate); state = candidate; tape = candidateTape; tapeSha256 = candidateTapeSha256; return Result(true, null);
        }
        catch (GameException error) { return Result(false, error.Code); }
        catch (OverflowException) { return Result(false, "GAME_OVERFLOW"); }
    }
    private static void ValidateFrame(InputFrame frame, long sequence)
    {
        if (frame is null || frame.Events is null || frame.Events.Length > 64) throw new GameException("INPUT_FRAME_SCHEMA");
        foreach (var e in frame.Events)
        {
            if (e is null || e.Sequence <= sequence) throw new GameException("INPUT_SEQUENCE"); sequence = e.Sequence;
            if (e.Action is not ("drive" or "gate") || e.Edge is not ("down" or "up" or "sample") || e.ValueRaw < -Fix64.Scale || e.ValueRaw > Fix64.Scale || e.Action == "gate" && e.ValueRaw is not (0 or Fix64.Scale)) throw new GameException("INPUT_RANGE");
        }
    }
    public void Validate(GameState candidate)
    {
        Owner(); Validate(candidate, scene);
    }
    private void Validate(GameState candidate, GameScene candidateScene)
    {
        if (candidate is null || candidate.SchemaVersion != 2 || candidate.GameId != module.GameId || candidate.LogicId != module.LogicId) throw new GameException("SAVE_GAME_VERSION");
        _ = SpherePhysics.TicksPerSecond(candidate.PhysicsContract);
        if (candidate.SceneId != candidateScene.Id || candidate.SceneSha256 != candidateScene.SceneSha256 || candidate.AssetManifestSha256 != candidateScene.AssetManifestSha256) throw new GameException("SAVE_SCENE");
        if (!GameFormat.IsHash(candidate.BindingSha256) || !GameFormat.IsHash(candidate.InputTapeSha256) || candidate.Tick is < 0 or > 4096 || candidate.InputCursor != candidate.Tick || candidate.InputSequence is < 0 or > 16384 || candidate.UiSequence is < 0 or > 16384 || candidate.Phase is not ("title" or "playing" or "paused" or "options" or "goal") || candidate.ReturnPhase is not ("title" or "playing" or "paused" or "goal") || candidate.Settings is null || candidate.Settings.MasterGainPermille is < 0 or > 1000 || candidate.Settings.MoveKey is not (39 or 68) || candidate.Settings.QualityProfile is not ("Desktop" or "MobilePreview") || candidate.HeldDriveRaw < -Fix64.Scale || candidate.HeldDriveRaw > Fix64.Scale) throw new GameException("SAVE_STATE");
        SpherePhysics.ValidateRest(candidate.Body,module.Colliders(candidateScene,candidate)); if (candidate.Phase == "goal" && !module.IsGoal(candidate.Body)) throw new GameException("SAVE_BODY");
    }
    public GameSave Snapshot() { Owner(); string canonical = GameFormat.Canonical(state); var save = new GameSave(2, state, InputTape, liveInput, Pending, GameFormat.Hash(canonical), ""); return save with { ContentSha256 = GameFormat.SaveHash(save) }; }
    public GameResult Restore(GameSave save) => RestoreScene(scene, save);
    /// <summary>Validate the complete Scene/save/input/pending candidate before exchanging any live reference.</summary>
    public GameResult RestoreScene(GameScene candidateScene, GameSave save)
    {
        Owner();
        try
        {
            if (save is null || save.SchemaVersion != 2 || save.Pending is null || save.Pending.Length > 256 || save.State is null) throw new GameException("SAVE_VERSION");
            if (save.StateSha256 != GameFormat.Hash(GameFormat.Canonical(save.State)) || save.ContentSha256 != GameFormat.SaveHash(save)) throw new GameException("SAVE_HASH");
            InputRouter.ValidateTape(save.InputTape); var restoredTape = CloneTape(save.InputTape); InputRouter.ValidateTape(restoredTape);
            string restoredTapeSha256 = InputRouter.TapeHash(restoredTape);
            if (save.LiveInput != liveInput || save.State.BindingSha256 != state.BindingSha256 || restoredTape.BindingSha256 != save.State.BindingSha256 || restoredTapeSha256 != save.State.InputTapeSha256 || !liveInput && save.State.InputTapeSha256 != state.InputTapeSha256) throw new GameException("SAVE_BINDING");
            var restoredScene = ScenePrefab.ValidateAndClone(candidateScene);
            Validate(save.State, restoredScene); long seq = save.State.InputSequence, tick = save.State.Tick;
            if(save.State.Tick>restoredTape.Frames.Length)throw new GameException("SAVE_INPUT_CURSOR");
            long inputSequence=0,held=0;bool gate=false;
            foreach(var frame in restoredTape.Frames.Take(checked((int)save.State.Tick)))foreach(var e in frame.Events){inputSequence=e.Sequence;if(e.Action=="drive")held=e.ValueRaw;else if(e.Edge=="down"&&e.ValueRaw!=0)gate=!gate;}
            if(save.State.InputSequence!=inputSequence||save.State.HeldDriveRaw!=held||save.State.GateOpen!=gate)throw new GameException("SAVE_INPUT_CURSOR");
            if(liveInput&&(restoredTape.Frames.Length>save.State.Tick+1||save.Pending.Length!=restoredTape.Frames.Length-save.State.Tick))throw new GameException("SAVE_LIVE_PENDING");
            foreach (var frame in save.Pending) { if (frame is null || frame.Tick != ++tick) throw new GameException("INPUT_FRAME_SEQUENCE"); ValidateFrame(frame, seq); MatchTapeFrame(frame, restoredTape); if (frame.Events.Length != 0) seq = frame.Events[^1].Sequence; }
            var frames = save.Pending.Select(Clone).ToArray(); var restoredPending = new Queue<InputFrame>(frames);
            scene = restoredScene; state = save.State; tape = restoredTape; tapeSha256 = restoredTapeSha256; pending = restoredPending; return Result(true, null);
        }
        catch (GameException error) { return Result(false, error.Code); }
    }
    // The live recording is a prefix of this scene's ticks. A recorded replay
    // keeps its entire tape and starts reading it again.
    private void Restart(GameState candidate, GameScene nextScene)
    {
        var input = liveInput ? tape with { Frames = [], RawPackets = [] } : tape;
        var hash = liveInput ? InputRouter.TapeHash(input) : tapeSha256;
        candidate = candidate with { InputTapeSha256 = hash };
        Validate(candidate, nextScene);
        tape = input; tapeSha256 = hash; scene = nextScene; state = candidate; pending.Clear();
    }

    public GameResult Transition(GameScene target)
    {
        Owner();
        try { var candidateScene = ScenePrefab.ValidateAndClone(target); var candidate = state with { SceneId = candidateScene.Id, SceneSha256 = candidateScene.SceneSha256, AssetManifestSha256 = candidateScene.AssetManifestSha256, Body = candidateScene.InitialBody, Tick = 0, InputCursor = 0, InputSequence = 0, HeldDriveRaw = 0, GateOpen = false, Phase = "playing", ReturnPhase = "playing" }; Restart(candidate, candidateScene); return Result(true, null); }
        catch (GameException error) { return Result(false, error.Code); }
    }
    private GameResult Result(bool applied, string? code) { string canonical = GameFormat.Canonical(state); return new(applied, code, canonical, GameFormat.Hash(canonical)); }
}
public static class GameSaveStore
{
    /// <summary>Most bytes of a save. A full tape (16384 packets of at most about 630 bytes plus the device name, their events and 4096 frames) fits with device names up to about 200 characters.</summary>
    public const int MaximumBytes = 16 * 1024 * 1024;
    public static void Write(string path, GameSave save)
    {
        if (save.ContentSha256 != GameFormat.SaveHash(save)) throw new GameException("SAVE_HASH");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(save, GameJson.Default.GameSave);
        _ = Parse(bytes); // a save that Read refuses never replaces the previous file
        string temp = path + ".pending-" + Guid.NewGuid().ToString("N");
        try { using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { file.Write(bytes); file.Flush(true); } File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static GameSave Read(string path)
    {
        return Parse(File.ReadAllBytes(path));
    }
    private static GameSave Parse(byte[] bytes)
    {
        if (bytes.Length > MaximumBytes) throw new GameException("SAVE_BOUNDS");
        try
        {
            using var document = GameFormat.ParseStrict(bytes, MaximumBytes); int version = document.RootElement.GetProperty("schemaVersion").GetInt32();
            if (version == 2) return JsonSerializer.Deserialize(bytes, GameJson.Default.GameSave) ?? throw new GameException("SAVE_JSON");
            if (version == 1)
            {
                var old = JsonSerializer.Deserialize(bytes, GameJson.Default.SaveV1) ?? throw new GameException("SAVE_JSON");
                if (old.State is null || old.InputTape is null || old.Pending is null) throw new GameException("SAVE_JSON");
                string oldHash = GameFormat.Hash(JsonSerializer.Serialize(old with { ContentSha256 = "" }, GameJson.Default.SaveV1));
                if (old.ContentSha256 != oldHash || old.StateSha256 != GameFormat.Hash(GameFormat.Canonical(old.State))) throw new GameException("SAVE_HASH");
                // Explicit v1->v2 default: v1 has no effective volume preference; retain all physical/input fields.
                var state = old.State with { SchemaVersion = 2, Settings = new(500, "Desktop", false) };
                var migrated = new GameSave(2, state, old.InputTape, old.LiveInput, old.Pending, GameFormat.Hash(GameFormat.Canonical(state)), ""); return migrated with { ContentSha256 = GameFormat.SaveHash(migrated) };
            }
            throw new GameException("SAVE_VERSION");
        }
        catch (JsonException) { throw new GameException("SAVE_JSON"); }
        catch (KeyNotFoundException) { throw new GameException("SAVE_JSON"); }
        catch (InvalidOperationException) { throw new GameException("SAVE_JSON"); }
        catch (FormatException) { throw new GameException("SAVE_JSON"); }
    }
}
