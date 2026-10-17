using System.Text.Json;
using Engine.Simulation;
using Engine.Simulation.Authoring;

int assertions = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + name);
    assertions++;
}
void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { assertions++; return; }
    throw new InvalidOperationException("Expected " + typeof(T).Name + ": " + name);
}

// The author only sees logical state, actors and rules, not ECS IDs, components or systems.
var motion = new LogicState("sample.motion");
var x = motion.Int64("x", unit: "raw-position");
var dx = motion.Int64("dx", unit: "raw-position-per-tick");
var enabled = motion.Boolean("enabled", true);
var label = motion.Text("label", "player", maximumLength: 16);
var recipe = new LogicRecipe(motion).Use("movement", LogicRules.AddPerTick(x, dx));
var world = recipe.Build(seed: 42);
var player = world.Spawn("player", "Player", motion.Create(x.Value(10), dx.Value(3)));
world.Step();
Check(player.Read(x) == 13 && world.Tick == 1, "built-in rule uses authoritative state");
Check(player.Read(enabled) && player.Read(label) == "player", "typed defaults");
player.Write(dx, -2);
world.Step();
Check(player.Read(x) == 11, "actor edit reaches next rule invocation");
Reject<LogicAuthoringException>(() => motion.Int64("too-late"), "declaration freezes");
Reject<LogicAuthoringException>(() => motion.Create(x.Value(1), x.Value(2)), "duplicate assignment");

// Replace a standard part with a game-owned implementation through exactly the same interface.
recipe.Use("movement", new DoubleMovement(motion, x, dx));
var custom = recipe.Build();
var customActor = custom.Spawn("player", "Player", motion.Create(dx.Value(3)));
custom.Step();
Check(customActor.Read(x) == 6, "custom rule replacement");
Check(recipe.Describe().Rules.Length == 1, "Use replaces rather than double attaching");
world.Step();
Check(player.Read(x) == 9, "already-built world keeps its original bindings");

// Explicit order is required for read/write hazards; insertion order is not a dependency.
var increment = LogicRules.AddPerTick(x, dx);
var cap = new LogicRule(new("sample.cap", 1, reads: [motion], writes: [motion]), frame =>
{
    foreach (var actor in frame.Query(motion)) actor.Write(x, Math.Min(5, actor.Read(x)));
});
var ordered = new LogicRecipe(motion).Use("cap", cap, after: ["move"]).Use("move", increment);
var orderedWorld = ordered.Build();
var orderedActor = orderedWorld.Spawn("player", "Player", motion.Create(dx.Value(8)));
orderedWorld.Step();
Check(orderedActor.Read(x) == 5, "topological execution");
Check(ordered.Describe().Rules.Select(rule => rule.Slot).SequenceEqual(new[] { "move", "cap" }), "catalog shows actual execution order");
ordered.Use("cap", cap);
Check(ordered.Describe().Rules[1].After.SequenceEqual(new[] { "move" }), "replacement preserves dependencies");
Reject<LogicAuthoringException>(() => new LogicRecipe(motion).Use("a", increment).Use("b", cap).Build(), "unordered writers");
var reader = new LogicRule(new("sample.read", 1, reads: [motion]), frame => { foreach (var actor in frame.Query(motion)) _ = actor.Read(x); });
Reject<LogicAuthoringException>(() => new LogicRecipe(motion).Use("a", increment).Use("b", reader).Build(), "unordered read/write");
Reject<LogicAuthoringException>(() => new LogicRecipe(motion).Use("a", reader, after: ["b"]).Build(), "unknown dependency");
Reject<LogicAuthoringException>(() => new LogicRecipe(motion).Use("a", reader, after: ["b"]).Use("b", reader, after: ["a"]).Build(), "cycle");
var independentA = new LogicRecipe(motion).Use("z", reader).Use("a", reader).Build();
var independentB = new LogicRecipe(motion).Use("a", reader).Use("z", reader).Build();
Check(independentA.Save().SequenceEqual(independentB.Save()), "independent ordering and snapshot identity are stable");

// A late failure rolls back earlier writes, RNG and Tick. Expired capabilities cannot mutate the accepted world.
LogicFrame? retainedFrame = null;
LogicActorView? retainedActor = null;
var fail = new LogicRule(new("sample.fail", 1, writes: [motion], usesRandom: true), frame =>
{
    retainedFrame = frame;
    retainedActor = frame.Query(motion)[0];
    retainedActor.Write(x, 999);
    _ = frame.NextRandomUInt32();
    throw new InvalidOperationException("intentional failure");
});
var failing = new LogicRecipe(motion).Use("move", increment).Use("fail", fail, after: ["move"]).Build(seed: 7);
failing.Spawn("player", "Player", motion.Create());
byte[] beforeFailure = failing.Save();
try { failing.Step(); throw new InvalidOperationException("failure was not raised"); }
catch (LogicExecutionException error) { Check(error.Slot == "fail" && error.RuleId == "sample.fail", "failure attribution"); }
Check(failing.Save().SequenceEqual(beforeFailure), "failed Tick preserves exact snapshot");
Reject<LogicAuthoringException>(() => _ = retainedFrame!.Tick, "frame expires on failure");
Reject<LogicAuthoringException>(() => retainedActor!.Write(x, 22), "actor view expires on failure");

var illegalWrite = new LogicRule(new("sample.illegal-write", 1, reads: [motion]), frame => frame.Query(motion)[0].Write(x, 5));
var restricted = new LogicRecipe(motion).Use("restricted", illegalWrite).Build();
restricted.Spawn("player", "Player", motion.Create());
byte[] beforeRestricted = restricted.Save();
Reject<LogicExecutionException>(() => restricted.Step(), "undeclared write");
Check(restricted.Save().SequenceEqual(beforeRestricted), "undeclared write is atomic");
var illegalRandom = new LogicRule(new("sample.illegal-random", 1), frame => { _ = frame.NextRandomUInt32(); });
Reject<LogicExecutionException>(() => new LogicRecipe(motion).Use("random", illegalRandom).Build().Step(), "undeclared RNG");

var foreign = new LogicState("sample.motion");
var foreignX = foreign.Int64("x");
Reject<LogicAuthoringException>(() => player.Read(foreignX), "equal names do not cross owner boundaries");
Reject<LogicAuthoringException>(() => world.Destroy(customActor), "actor owner");
Reject<LogicAuthoringException>(() => world.Spawn("foreign", "Foreign", foreign.Create()), "initial state owner");
int previousCount = world.Count;
Reject<EcsException>(() => world.Spawn("player", "Duplicate", motion.Create()), "duplicate actor identity");
Check(world.Count == previousCount, "failed spawn preserves world");
var doomed = world.Spawn("reused", "First", motion.Create());
world.Destroy(doomed);
var replacement = world.Spawn("reused", "Second", motion.Create(x.Value(77)));
Reject<EcsException>(() => doomed.Write(x, -1), "destroyed generation");
Check(replacement.Read(x) == 77, "stale reference cannot write replacement");

byte[] saved = world.Save();
world.Step();
world.Restore(saved);
Check(world.Save().SequenceEqual(saved), "original ECS snapshot codec round trip");
Reject<LogicAuthoringException>(() => player.Read(x), "restore invalidates old handles");
player = world.Resolve("player");
Check(player.Read(x) == 9, "resolve persistent identity after restore");
byte[] corrupt = (byte[])saved.Clone(); corrupt[^1] ^= 1;
Reject<EcsException>(() => world.Restore(corrupt), "corrupt snapshot");
Check(world.Save().SequenceEqual(saved), "failed restore preserves state and epoch");
Check(player.Read(x) == 9, "failed restore does not expire handles");
Reject<LogicAuthoringException>(() => custom.Restore(saved), "different rule identity is not silently resumed");

var bounded = new LogicState("sample.bounded");
var amount = bounded.Int64("amount", maximum: 10);
var boundedWorld = new LogicRecipe(bounded).Build();
var boundedActor = boundedWorld.Spawn("actor", "Actor", bounded.Create());
byte[] boundedBefore = boundedWorld.Save();
Reject<EcsException>(() => boundedActor.Write(amount, 11), "range check");
Check(boundedWorld.Save().SequenceEqual(boundedBefore), "range failure preserves state");
Reject<EcsException>(() => player.Write(label, new string('x', 17)), "string bound");
var inspection = world.Inspect(player);
Check(inspection.States.Single().Fields.Single(field => field.Key == "x").Value == "9", "logical inspection");
var catalog = recipe.Describe();
Check(catalog.FindRules("movement").Length == 1 && catalog.FindRules("no-such-rule").Length == 0, "contract discovery");
using (var json = JsonDocument.Parse(catalog.ToJson()))
{
    Check(json.RootElement.GetProperty("schemaVersion").GetInt32() == 1, "catalog JSON");
    Check(json.RootElement.GetProperty("states")[0].GetProperty("fields").EnumerateArray()
        .First(field => field.GetProperty("key").GetString() == "x").GetProperty("maximum").ValueKind == JsonValueKind.String,
        "int64 catalog bounds preserve precision");
}
if (args.Length != 0)
{
    if (args.Length != 2 || args[0] != "--catalog-output") throw new ArgumentException("Usage: [--catalog-output <new-file>]");
    using var output = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write);
    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(catalog.ToJson());
    output.Write(bytes);
}
assertions += LogicHostChecks.Run();
Console.WriteLine($"{{\"status\":\"passed\",\"assertions\":{assertions},\"scope\":\"logic-authoring-cpu\"}}");

sealed class DoubleMovement : ILogicRule
{
    private readonly LogicState state;
    private readonly LogicField<long> position, displacement;
    public LogicRuleContract Contract { get; }
    public DoubleMovement(LogicState state, LogicField<long> position, LogicField<long> displacement)
    {
        this.state = state; this.position = position; this.displacement = displacement;
        Contract = new("sample.double-movement", 1, reads: [state], writes: [state]);
    }
    public void Execute(LogicFrame frame)
    {
        foreach (var actor in frame.Query(state))
            actor.Write(position, checked(actor.Read(position) + checked(2 * actor.Read(displacement))));
    }
}
