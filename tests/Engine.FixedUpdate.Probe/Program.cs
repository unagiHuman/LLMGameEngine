using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Engine.Core.Numerics.Prototypes;
using Engine.Core.Timing;
using Engine.Gameplay;
using Engine.Gameplay.Browser;
using Engine.Physics.Grains;

if (args.Length != 2 || args[0] != "--output") throw new ArgumentException("--output <fresh-directory>");
string output = Path.GetFullPath(args[1]);
if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Output must be fresh");
Directory.CreateDirectory(output);
var checks = new List<string>();
void Check(string name, bool pass)
{
    if (!pass) throw new InvalidOperationException("FIXED_UPDATE_ASSERT: " + name);
    checks.Add(name);
}
void Applied(GameResult result) { if (!result.Applied) throw new GameException(result.Code ?? "PROBE_STEP"); }
void Throws<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new InvalidOperationException("Missing " + typeof(T).Name);
}
const long S = Fix64.Scale;
var module = new ProbeModule();
InputTape Tape() => new(1, InputRouter.Default, new InputRouter(InputRouter.Default).BindingSha256, [],
    Enumerable.Range(1, 128).Select(i => new InputFrame(i, [])).ToArray());
GameSession Session(int hz = 50)
{
    var session = new GameSession(module, module.CreateScene(), Tape(), false, hz);
    Applied(session.Handle(new(session.NextUiSequence, "start"))); return session;
}
void Step(GameSession session) => Applied(session.Step(new(session.State.Tick + 1, [])));
string Save(GameSession session) => JsonSerializer.Serialize(session.Snapshot(), GameJson.Default.GameSave);
BrowserGame Browser(ProbeModule? candidate = null)
{
    var game = new BrowserGame(JsonSerializer.Serialize(ProbeModule.Prefab(), GameJson.Default.GamePrefab),
        new string('0', 64), candidate ?? module, ProbeModule.SceneId);
    Applied(game.Action("start")); return game;
}
try
{
    Check("default.engine.50Hz", new FixedStepLoop().TickHz == 50 && new FixedStepLoop().FixedDeltaSeconds == .02);
    var defaultSession = new GameSession(module, Tape());
    Check("default.game.50Hz", defaultSession.FixedTicksPerSecond == 50 && defaultSession.FixedDeltaSeconds == .02
        && defaultSession.State.PhysicsContract == SpherePhysics.Fixed50Contract);
    string? cadenceHash = null;
    foreach (int fps in new[] { 30, 60, 144 })
    {
        var session = Session(); var loop = new FixedStepLoop(1_000_000);
        loop.Advance(0, session.FixedTicksPerSecond, () => Step(session));
        for (int frame = 1; frame <= fps; frame++)
            loop.Advance(frame * 1_000_000L / fps, session.FixedTicksPerSecond, () => Step(session));
        string hash = session.Snapshot().ContentSha256;
        Check($"cadence.{fps}.50ticks.one-second", session.State.Tick == 50 && session.State.Body.Position.XRaw == S);
        Check($"cadence.{fps}.same-save", cadenceHash is null || hash == cadenceHash); cadenceHash = hash;
    }
    var uninterrupted = Session(); for (int i = 0; i < 17; i++) Step(uninterrupted);
    var saved = uninterrupted.Snapshot(); var restored = Session(); Applied(restored.Restore(saved));
    for (int i = 17; i < 50; i++) { Step(uninterrupted); Step(restored); }
    Check("save50.nonzero-phase.replay", Save(uninterrupted) == Save(restored) && restored.FixedTicksPerSecond == 50);
    var legacy = Session(64); var expected = legacy.State.Body;
    for (int i = 0; i < 17; i++) { Step(legacy); expected = SpherePhysics.Advance(expected, [], 0).Body; }
    Check("legacy64.old-physics-exact", legacy.State.Body == expected);
    var legacyRestored = Session(); Applied(legacyRestored.Restore(legacy.Snapshot()));
    Check("legacy64.saved-rate-restored", legacyRestored.FixedTicksPerSecond == 64);
    var wrongClock = new FixedStepLoop(1_000_000); string held = Save(legacyRestored);
    Throws<ArgumentException>(() => wrongClock.Advance(1_000_000, legacyRestored.FixedTicksPerSecond, () => Step(legacyRestored)));
    Check("rate-mismatch.clock-state-held", wrongClock.PendingStepCount == 0 && Save(legacyRestored) == held);
    var legacyClock = new FixedStepLoop(1_000_000, legacyRestored.FixedTicksPerSecond);
    legacyClock.Advance(0, 64, () => Step(legacyRestored));
    for (int frame = 1; frame <= 120; frame++)
        legacyClock.Advance(frame * 1_000_000L / 120, 64, () => Step(legacyRestored));
    for (int i = 0; i < 64; i++) Step(legacy);
    Check("legacy64.clock-and-replay", legacyRestored.State.Tick == 81 && Save(legacyRestored) == Save(legacy));
    var unsupported = legacy.Snapshot(); var badState = unsupported.State with { PhysicsContract = "unknown-rate" };
    unsupported = unsupported with { State = badState, StateSha256 = GameFormat.Hash(GameFormat.Canonical(badState)) };
    unsupported = unsupported with { ContentSha256 = GameFormat.SaveHash(unsupported) };
    held = Save(legacyRestored); var rejected = legacyRestored.Restore(unsupported);
    Check("save.unknown-rate-held", !rejected.Applied && rejected.Code == "SAVE_NUMERIC" && held == Save(legacyRestored));

    string? browserSave = null;
    foreach (int fps in new[] { 30, 60, 144 })
    {
        using var browser = Browser(); browser.AdvanceFrame(0, 0, false);
        for (int frame = 1; frame <= fps; frame++) browser.AdvanceFrame(frame * 1000d / fps, 0, false);
        Check($"browser.{fps}.50ticks", browser.State.Tick == 50 && browser.State.Body.Position.XRaw == S);
        Check($"browser.{fps}.same-save", browserSave is null || browser.Save() == browserSave); browserSave = browser.Save();
    }
    using (var browser = Browser())
    {
        browser.AdvanceFrame(0, 0, false); browser.AdvanceFrame(5, 0, true); browser.AdvanceFrame(10, 0, false);
        Check("browser.zero-tick.edge-latched", browser.State.Tick == 0 && !browser.State.GateOpen);
        browser.AdvanceFrame(20, 0, false); browser.AdvanceFrame(60, 0, false);
        Check("browser.edge-exactly-once.catchup", browser.State.Tick == 3 && browser.State.GateOpen && browser.State.InputSequence == 1);
        string snapshot = browser.Save(); browser.AdvanceFrame(80, 0, false);
        Applied(browser.Restore(snapshot)); browser.AdvanceFrame(10_000, 0, false);
        Check("browser.restore.rebases-clock", browser.State.Tick == 3);
        browser.AdvanceFrame(10_020, 0, false); Check("browser.restore.next-step", browser.State.Tick == 4);
        browser.AdvanceFrame(10_030, 0, true, suspended: true);
        browser.AdvanceFrame(20_000, 0, false, suspended: true); browser.AdvanceFrame(30_000, 0, false);
        Check("browser.hidden-time.discarded", browser.State.Tick == 4);
        browser.AdvanceFrame(30_020, 0, false);
        Check("browser.hidden-edge.discarded", browser.State.Tick == 5 && browser.State.GateOpen);
        string before = browser.Save(); Throws<ArgumentOutOfRangeException>(() => browser.AdvanceFrame(29_000, 1, true));
        Check("browser.reverse-clock.held", browser.Save() == before);
        browser.AdvanceFrame(40_020, 0, false); Check("browser.catchup.bounded-eight", browser.State.Tick == 13);
        Applied(browser.Action("pause")); browser.AdvanceFrame(50_000, 0, false); Applied(browser.Action("resume"));
        browser.AdvanceFrame(60_000, 0, false); Check("browser.ui-resume.no-debt", browser.State.Tick == 13);
    }
    using (var browser = Browser())
    {
        // A legacy live save must bind both the host clock and numerical integration to 64 Hz.
        var tape = new InputTape(1, InputRouter.Default, new InputRouter(InputRouter.Default).BindingSha256, [], []);
        var old = new GameSession(module, module.CreateScene(), tape, true, 64);
        Applied(old.Handle(new(old.NextUiSequence, "start")));
        Applied(browser.Restore(JsonSerializer.Serialize(old.Snapshot(), GameJson.Default.GameSave)));
        browser.AdvanceFrame(0, 0, false);
        for (int frame = 1; frame <= 120; frame++) browser.AdvanceFrame(frame * 1000d / 120, 0, false);
        Check("browser.legacy64.one-second", browser.FixedTicksPerSecond == 64 && browser.State.Tick == 64 && browser.State.Body.Position.XRaw == S);
    }
    var failing = new ProbeModule(); using (var browser = Browser(failing))
    {
        browser.AdvanceFrame(0, 0, false); string before = browser.Save(); failing.Reject = true;
        Throws<Exception>(() => browser.AdvanceFrame(20, 1, true)); failing.Reject = false;
        Check("browser.failed-step.save-held", browser.Save() == before);
        browser.AdvanceFrame(20, 1, false);
        Check("browser.failed-step.retry-credit-input-once", browser.State.Tick == 1 && browser.State.InputSequence == 2 && browser.State.GateOpen);
    }
    using (var browser = Browser())
    {
        browser.AdvanceFrame(0, 0, false); browser.AdvanceFrame(5, 0, true); browser.AdvanceFrame(10, 0, true);
        browser.AdvanceFrame(20, 0, false);
        Check("browser.two-edges.before-one-tick", browser.State.Tick == 1 && browser.State.InputSequence == 3 && !browser.State.GateOpen);
    }
    var goalModule = new ProbeModule { GoalX = S / 20 };
    using (var browser = Browser(goalModule))
    {
        browser.AdvanceFrame(0, 0, false); var frame = browser.AdvanceFrame(160, 0, false);
        Check("browser.goal.stops-catchup", browser.State.Phase == "goal" && browser.State.Tick == 3 && frame.StepCount == 3);
    }
    var rice = new RiceGrainWorld(1);
    Check("rice.default.50Hz-adaptive-sphere", rice.FixedTicksPerSecond == 50 && rice.FixedDeltaSeconds == .02
        && rice.SolverMode == RiceSolverMode.SphereAdaptive && rice.CollisionShape == RiceCollisionShape.Sphere
        && rice.BowlMotionProfile == RiceBowlMotionProfile.TickAligned50);
    var riceClock = new FixedStepLoop(1_000_000); riceClock.Advance(0, rice.FixedTicksPerSecond, () => rice.Step());
    for (int frame = 1; frame <= 50; frame++) riceClock.Advance(frame * 20_000, rice.FixedTicksPerSecond, () => rice.Step());
    Check("rice.engine-driven.50ticks", rice.Tick == 50);
    var riceSaved = RiceGrainWorld.Load(rice.Save());
    Check("rice50.save.roundtrip", riceSaved.FixedTicksPerSecond == 50 && riceSaved.Save().AsSpan().SequenceEqual(rice.Save()));
    var oldRice = new RiceGrainWorld(1, RiceSolverMode.Legacy, RiceCollisionShape.Capsule, 64);
    oldRice.Step(); var oldRiceLoaded = RiceGrainWorld.Load(oldRice.Save()); oldRice.Step(); oldRiceLoaded.Step();
    Check("rice64.save.replay", oldRiceLoaded.FixedTicksPerSecond == 64 && oldRice.Save().AsSpan().SequenceEqual(oldRiceLoaded.Save()));
    File.WriteAllLines(Path.Combine(output, "checks.txt"), checks);
    File.WriteAllText(Path.Combine(output, "report.json"), $"{{\"status\":\"success\",\"checks\":{checks.Count},\"scope\":\"Linux managed CPU; no native window, GPU or browser-wasm execution\"}}\n");
    Console.WriteLine($"success checks={checks.Count}"); return 0;
}
catch (Exception error)
{
    File.WriteAllLines(Path.Combine(output, "checks.txt"), checks);
    File.WriteAllText(Path.Combine(output, "failure.txt"), error.ToString()); Console.Error.WriteLine(error); return 1;
}

sealed class ProbeModule : IGameModule
{
    public const string SceneId = "2f196a10-bc56-46ca-a678-b7f36bb739de";
    public bool Reject { get; set; }
    public long GoalX { get; init; } = long.MaxValue;
    public string GameId => "engine-fixed-update-probe";
    public string LogicId => "engine-fixed-update-probe-v1";
    public JsonTypeInfo<GameState> StateJson => GameJson.Default.GameState;
    public static GamePrefab Prefab() => new(1, "6b9b5b37-89fa-402b-af3a-49c4b5989d48",
        new(new(0, Fix64.Scale / 8, 0), new(Fix64.Scale, 0, 0), Fix64.Scale / 8, true, "floor"), []);
    public GameScene CreateScene() => ScenePrefab.Instantiate(Prefab(), SceneId, new string('0', 64), []);
    public StaticBox[] Colliders(GameScene scene, GameState state)
        => Reject ? throw new GameException("PROBE_COLLIDERS_REJECT") : scene.Boxes;
    public bool IsGoal(in SphereBody body) => body.Position.XRaw >= GoalX;
    public UiElement[] DescribeUi(GameState state) => [];
}
