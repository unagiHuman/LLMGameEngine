using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Core.Timing;
using System.Text.Json;

namespace Engine.Gameplay.Browser;

/// <summary>Browser adapter for the existing Gravity Gate module and validated GameSession.</summary>
public sealed class BrowserGame : IDisposable
{
    private readonly IGameModule module;
    private readonly JobScheduler scheduler = JobScheduler.CreateInline();
    private readonly GameScene scene;
    private InputRouter router = new(InputRouter.Default);
    private readonly List<RawInputPacket> raw = [];
    private readonly List<InputFrame> frames = [];
    private int drive;
    private long sequence;
    private GameSession session;
    private FixedStepLoop? fixedLoop;
    private readonly Func<bool> fixedUpdate;
    private long lastFrameTimestamp;
    private int frameDrive;
    private int pendingGatePresses;
    public GameState State => session.State;
    public int FixedTicksPerSecond => session.FixedTicksPerSecond;
    public const int InstanceFloats = 40;
    public const int MaximumInstances = 32;
    public readonly float[] Frame = new float[4 + MaximumInstances * InstanceFloats];

    public BrowserGame(string prefabJson, string assetHash, IGameModule module, string sceneId)
    {
        this.module = module ?? throw new ArgumentNullException(nameof(module));
        using var strict = GameFormat.ParseStrict(System.Text.Encoding.UTF8.GetBytes(prefabJson));
        var prefab = JsonSerializer.Deserialize(prefabJson, GameJson.Default.GamePrefab) ?? throw new GameException("GAME_PREFAB");
        scene = ScenePrefab.Instantiate(prefab, sceneId, assetHash, []);
        session = new(module, scene, EmptyTape(), liveInput: true);
        fixedUpdate = TryFixedUpdate;
        RefreshFrame();
    }
    private InputTape EmptyTape() => new(1, InputRouter.Default, router.BindingSha256, [], []);
    public GameResult Action(string action, int value = 0)
    {
        if (action == "reset")
        {
            // A live recording is owned by its session. Start the next game with an empty
            // recording as well as an initial state; otherwise StepLive rejects its prefix.
            var nextRouter = new InputRouter(InputRouter.Default);
            var nextSession = new GameSession(module, scene,
                new(1, InputRouter.Default, nextRouter.BindingSha256, [], []), liveInput: true);
            var reset = nextSession.Handle(new(nextSession.NextUiSequence, "reset", value));
            if (!reset.Applied) return reset;
            session = nextSession; router = nextRouter;
            raw.Clear(); frames.Clear(); sequence = 0; drive = 0;
            RebaseFixedUpdates();
            RefreshFrame(); return reset;
        }
        string phase = session.State.Phase;
        var result = session.Handle(new(session.NextUiSequence, action, value));
        if (result.Applied && phase != session.State.Phase) RebaseFixedUpdates();
        RefreshFrame(); return result;
    }
    /// <summary>One render-frame notification. The engine owns all fixed updates and input-edge consumption.</summary>
    public FixedStepFrame AdvanceFrame(double timestampMilliseconds, int requestedDrive, bool gate, bool suspended = false)
    {
        if (!double.IsFinite(timestampMilliseconds) || timestampMilliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(timestampMilliseconds));
        long timestamp = checked((long)Math.Floor(timestampMilliseconds * 1000d));
        if (requestedDrive is < -1 or > 1) throw new GameException("INPUT_RANGE");
        if (fixedLoop is not null && timestamp < lastFrameTimestamp)
            throw new ArgumentOutOfRangeException(nameof(timestampMilliseconds), "FIXED_STEP_CLOCK_REVERSED");
        bool stopped = suspended || session.State.Phase != "playing";
        if (fixedLoop is null || fixedLoop.TickHz != session.FixedTicksPerSecond)
        {
            fixedLoop = new(1_000_000, session.FixedTicksPerSecond);
            fixedLoop.Reset(timestamp, paused: stopped);
        }
        lastFrameTimestamp = timestamp;
        if (stopped)
        {
            pendingGatePresses = 0; fixedLoop.Pause(timestamp);
            return fixedLoop.Advance(timestamp, session.FixedTicksPerSecond, fixedUpdate);
        }
        if (fixedLoop.IsPaused) fixedLoop.Resume(timestamp);
        if (gate && pendingGatePresses == 31) throw new GameException("INPUT_FRAME_SCHEMA");
        frameDrive = requestedDrive; if (gate) pendingGatePresses++;
        var frame = fixedLoop.Advance(timestamp, session.FixedTicksPerSecond, fixedUpdate);
        if (session.State.Phase != "playing") { pendingGatePresses = 0; fixedLoop.Pause(timestamp); }
        if (frame.StepCount != 0 || session.State.Phase != "playing") RefreshFrame();
        return frame;
    }
    private bool TryFixedUpdate()
    {
        if (!TickCore(frameDrive, pendingGatePresses, refresh: false)) return false;
        pendingGatePresses = 0; return true;
    }
    private void RebaseFixedUpdates() { fixedLoop = null; pendingGatePresses = 0; }
    /// <summary>Explicit single-step diagnostic API, independent of wall-clock scheduling.</summary>
    public void Tick(int requestedDrive, bool gate)
    {
        TickCore(requestedDrive, gate ? 1 : 0, refresh: true);
        RebaseFixedUpdates();
    }
    private bool TickCore(int requestedDrive, int gatePresses, bool refresh)
    {
        if (requestedDrive is < -1 or > 1) throw new GameException("INPUT_RANGE");
        if (session.State.Phase != "playing") return false;
        if (session.State.Tick >= 4096)
        { session.Handle(new(session.NextUiSequence, "pause")); if (refresh) RefreshFrame(); return false; }
        int rawCount = raw.Count, frameCount = frames.Count, oldDrive = drive;
        long oldSequence = sequence;
        try
        {
        long tick = session.State.Tick + 1;
        var events = new List<ActionEvent>();
        void Capture(string control, int value, string edge)
        {
            var packet = new RawInputPacket(++sequence, tick, "keyboard", "browser", control, value, edge);
            raw.Add(packet); var routed = router.Route(packet); if (routed is not null) events.Add(routed);
        }
        if (drive != requestedDrive) { Capture("right", requestedDrive, requestedDrive == 0 ? "up" : "sample"); drive = requestedDrive; }
        for (int press = 0; press < gatePresses; press++) { Capture("gate", 1, "down"); Capture("gate", 0, "up"); }
        frames.Add(new(tick, [..events]));
        var tape = new InputTape(1, InputRouter.Default, router.BindingSha256, [..raw], [..frames]);
        var graph = new JobGraph();
        graph.Add(() => { var result = session.StepLive(tape); if (!result.Applied) throw new GameException(result.Code ?? "GAME_STEP"); });
        scheduler.Schedule(graph).Complete();
        }
        catch
        {
            raw.RemoveRange(rawCount, raw.Count - rawCount); frames.RemoveRange(frameCount, frames.Count - frameCount);
            sequence = oldSequence; drive = oldDrive; router = new(InputRouter.Default);
            foreach (var packet in raw) router.Route(packet);
            throw;
        }
        if (refresh) RefreshFrame();
        return true;
    }
    public string Save() => JsonSerializer.Serialize(session.Snapshot(), GameJson.Default.GameSave);
    public string CanonicalState() => GameFormat.Canonical(session.State);
    public GameResult Restore(string json)
    {
        using var strict = GameFormat.ParseStrict(System.Text.Encoding.UTF8.GetBytes(json));
        var save = JsonSerializer.Deserialize(json, GameJson.Default.GameSave) ?? throw new GameException("SAVE_JSON");
        var result = session.Restore(save);
        if (result.Applied)
        {
            var tape = session.InputTape; router = new(tape.Profile);
            foreach (var packet in tape.RawPackets) router.Route(packet);
            raw.Clear(); raw.AddRange(tape.RawPackets); frames.Clear(); frames.AddRange(tape.Frames);
            sequence = router.Sequence; drive = Math.Sign(session.State.HeldDriveRaw);
            RebaseFixedUpdates();
        }
        RefreshFrame(); return result;
    }
    private static float World(long raw) => (float)((double)raw / Fix64.Scale);
    private void RefreshFrame()
    {
        Array.Clear(Frame); int count = 0;
        void Instance(float x, float y, float z, float sx, float sy, float sz, float r, float g, float b, uint id)
        {
            if (count >= MaximumInstances) throw new GameException("BROWSER_INSTANCE_LIMIT");
            int o = 4 + count++ * InstanceFloats;
            Frame[o] = sx; Frame[o+5] = sy; Frame[o+10] = sz; Frame[o+12] = x; Frame[o+13] = y; Frame[o+14] = z; Frame[o+15] = 1;
            Frame[o+16] = 1/sx; Frame[o+21] = 1/sy; Frame[o+26] = 1/sz;
            Frame[o+28] = r; Frame[o+29] = g; Frame[o+30] = b; Frame[o+31] = 1;
            Frame[o+32] = 0; Frame[o+33] = .6f; Frame[o+36] = BitConverter.UInt32BitsToSingle(id);
        }
        Instance(0,-.15f,0,5,.15f,2,.30f,.42f,.49f,1);
        var state = session.State; float radius = World(state.Body.RadiusRaw);
        Instance(World(state.Body.Position.XRaw),World(state.Body.Position.YRaw),World(state.Body.Position.ZRaw),radius,radius,radius,1,.48f,.12f,2);
        foreach (var box in module.Colliders(scene,state).Where(b=>b.Enabled))
            Instance(World(box.Center.XRaw),World(box.Center.YRaw),World(box.Center.ZRaw),World(box.Half.XRaw),World(box.Half.YRaw),World(box.Half.ZRaw),.2f,.7f,.9f,(uint)(count+1));
        Instance(3.5f,.005f,0,.5f,.005f,.5f,.12f,.8f,.3f,65535);
        Frame[0] = count; Frame[1] = state.Tick; Frame[2] = state.GateOpen ? 1 : 0;
        Frame[3] = state.Phase switch { "playing" => 1, "paused" => 2, "goal" => 3, _ => 0 };
    }
    public void Dispose() => scheduler.Dispose();
}
