using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Simulation;
using Engine.Simulation.Authoring;

if (args.Length != 1) throw new ArgumentException("new-output");
string output = Path.GetFullPath(args[0]); GameFormat.NewDirectory(output); int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void Bad(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
void BadLogic(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (LogicAuthoringException e) when (e.Code == code) { Check(true, code); } }
var entity = new GameplayEventEntity(PhysicsFixture.Id(1), new(0, 1)); var other = new GameplayEventEntity(PhysicsFixture.Id(2), new(1, 1));
var click = new GameplayEvent(GameplayEventCategory.Ui, "score", "activated", 7, 10, entity, other);
GameplayEvent[] values = [click]; var batch = new GameplayEventBatch(1, "level-a", values); values[0] = click with { Name = "changed" };
Check(batch.Events[0].Name == "score", "batch owns ordered records");
var appended = batch.Append([click with { ValueRaw = -2 }]); Check(batch.Events.Count == 1 && appended.Events.Count == 2, "append keeps previous immutable batch");
Bad("EVENT_TICK", () => new GameplayEventBatch(0, "a")); Bad("EVENT_SCOPE", () => new GameplayEventBatch(1, "Bad Scope"));
Bad("EVENT_RECORD", () => new GameplayEventBatch(1, "a", [click with { Category = (GameplayEventCategory)99 }]));
Bad("EVENT_NAME", () => new GameplayEventBatch(1, "a", [click with { Name = "\ud800" }]));
Bad("EVENT_NAME", () => new GameplayEventBatch(1, "a", [click with { Name = "\n" }]));
Bad("EVENT_ENTITY", () => new GameplayEventBatch(1, "a", [click with { Source = new(default) }]));
Bad("EVENT_ENTITY", () => new GameplayEventBatch(1, "a", [click with { Target = new(PhysicsFixture.Id(1), new(0, 0)) }]));
Bad("EVENT_CAPACITY", () => batch.Append(Enumerable.Repeat(click, GameplayEventBatch.MaximumEvents)));
Check(batch.Events.Count == 1, "capacity rejection preserves accepted input");
var any = new GameplayEventFilter(); var score = new GameplayEventFilter(GameplayEventCategory.Ui, "score", "activated");
Check(appended.Count(score) == 2 && appended.Sum(score) == 5, "count and signed raw sum retain multiple same-tick occurrences");
Check(batch.Count(new(source: entity, target: other, minimumRaw: 7, maximumRaw: 7)) == 1, "pair identity and inclusive value range");
Check(batch.Count(new(involves: other)) == 1, "either pair endpoint may satisfy involves");
Check(batch.Count(new(source: entity with { Lifetime = new(0, 2) })) == 0, "same UUID with another generation does not match");
Check(batch.Count(new(source: new(entity.Id))) == 1, "UUID-only match is explicit");
Check(batch.Count(GameplayEventFilter.All(score, GameplayEventFilter.Not(new(name: "other")))) == 1, "single-event filter All / Not");
Check(batch.Count(GameplayEventFilter.Any(score, score)) == 1, "Any never duplicates one occurrence");
var action = new GameplayEvent(GameplayEventCategory.InputAction, "interact", "pressed", SourceTick: 10);
var both = batch.Append([action]); var press = new GameplayEventFilter(GameplayEventCategory.InputAction, "interact", "pressed");
var combined = GameplayEventCondition.All(new(score), new(press), GameplayEventCondition.Not(new(new(name: "blocked"))));
Check(combined.Matches(both) && !combined.Matches(batch), "conditions compose across separate event records");
Check(new GameplayEventCondition(score, 2).Matches(appended) && !new GameplayEventCondition(score, 2).Matches(batch), "condition minimum occurrence count");
Check(GameplayEventCondition.Any(new(score), new(new(name: "absent"))).Matches(batch), "batch condition Any");
Bad("EVENT_FILTER", () => new GameplayEventFilter(minimumRaw: 2, maximumRaw: 1));
Bad("EVENT_FILTER_COMPOSITION", () => GameplayEventFilter.All());
Bad("EVENT_CONDITION", () => new GameplayEventCondition(score, 0));
Bad("EVENT_CONDITION", () => GameplayEventCondition.Any());
Bad("EVENT_FILTER_COMPOSITION", () => { var f = any; for (int i = 0; i < 8; i++) f = GameplayEventFilter.Not(f); });
Check(new GameplayEventFilter(GameplayEventCategory.Ui, "score", "activated").Fingerprint == score.Fingerprint, "value-identical filter has a stable fingerprint");
byte[] saved = both.ToBytes(); Check(GameplayEventBatch.FromBytes(saved).ToBytes().SequenceEqual(saved), "GEVENT01 preserves scope / tick / order / lifetimes / values");
both.Save(Path.Combine(output, "events.bin")); Check(GameplayEventBatch.Load(Path.Combine(output, "events.bin")).ToBytes().SequenceEqual(saved), "event file roundtrip");
byte[] broken = (byte[])saved.Clone(); broken[^1] ^= 1; Bad("EVENT_PAYLOAD_HASH", () => GameplayEventBatch.FromBytes(broken));
broken = (byte[])saved.Clone(); broken[0] ^= 1; Bad("EVENT_PAYLOAD_VERSION", () => GameplayEventBatch.FromBytes(broken));
Bad("EVENT_PAYLOAD_BOUNDS", () => GameplayEventBatch.FromBytes([1, 2]));
broken = new byte[saved.Length + 1]; saved.AsSpan(0, saved.Length - 32).CopyTo(broken); SHA256.HashData(broken.AsSpan(0, broken.Length - 32), broken.AsSpan(broken.Length - 32));
Bad("EVENT_PAYLOAD_FORMAT", () => GameplayEventBatch.FromBytes(broken));
var map = new InputActionMap([new("interact", InputSource.Keyboard, "e"), new("axis", InputSource.Keyboard, "x")]);
map.Submit(new(InputSource.Keyboard, "kbd", "e", 1)); map.Submit(new(InputSource.Keyboard, "kbd", "e", 0));
var actions = GameplayEventAdapters.Actions(map.TakeSnapshot(), entity);
Check(actions.Any(e => e.Name == "interact" && e.Phase == "pressed") && actions.Any(e => e.Phase == "released"), "action adapter preserves same-frame press and release");
Check(!actions.Any(e => e.Phase == "active") && actions.All(e => e.Source == entity), "action flags remain distinct from held state and carry source identity");
var texture = new Texture2DAsset(2, 2, Enumerable.Repeat((byte)255, 16).ToArray(), TextureColorSpace.Data);
var doc = new UiDocument(); var button = doc.AddButton("score", UiRectTransform.Fixed(0, 0, 100, 50), texture); var ui = new UiInteraction();
var layout = doc.Layout(200, 100); var pointer = new PointerKey(InputSource.Mouse, "mouse");
_ = ui.ProcessPointer(new(1, pointer, PointerEventKind.Down, new(20, 20)), layout, new(200, 100));
var up = ui.ProcessPointer(new(2, pointer, PointerEventKind.Up, new(20, 20)), layout, new(200, 100));
Check(GameplayEventAdapters.Ui(up.Events, 1, _ => other).Count(e => e.Phase == "activated" && e.Target == other) == 1, "real UiInteraction activation uses the common event format");
var pointerEvents = GameplayEventAdapters.Pointer([new(PointerInteractionKind.Click, pointer, default, default, default, default, null)], 1, _ => entity);
Check(pointerEvents.Single().Target == entity && pointerEvents[0].Category == GameplayEventCategory.Pointer, "pointer adapter keeps resolved ECS lifetime");
IEnumerable<UiEvent> Forever() { while (true) yield return new(UiEventKind.Activated, button); }
Bad("EVENT_SOURCE_CAPACITY", () => GameplayEventAdapters.Ui(Forever(), 1, include: new(name: "absent")));
string unicode = new('海', 128); var fullBatch = new GameplayEventBatch(1, "max", Enumerable.Repeat(click with { Name = unicode, Phase = unicode }, GameplayEventBatch.MaximumEvents));
Check(GameplayEventBatch.FromBytes(fullBatch.ToBytes()).Events.Count == GameplayEventBatch.MaximumEvents, "maximum full UTF-8 event batch fits bounded canonical storage");
var countsState = new LogicState("counts"); var countField = countsState.Int64("count"); var sumField = countsState.Int64("sum"); var anyField = countsState.Boolean("any");
var countsWorld = new LogicRecipe(countsState).Build(); var countsActor = countsWorld.Spawn("p", "P", countsState.Create());
var countBindings = new LogicEventBindings(countsWorld, "level-a").BindCount(score, countsActor, countField).BindSum(score, countsActor, sumField).BindAny(score, countsActor, anyField);
countsWorld.Step(countBindings.CreateInput(appended));
Check(countsActor.Read(countField) == 2 && countsActor.Read(sumField) == 5 && countsActor.Read(anyField), "generic bindings drive typed count / sum / any fields atomically");
countsWorld.Step(countBindings.CreateInput(new(2, "level-a")));
Check(countsActor.Read(countField) == 0 && countsActor.Read(sumField) == 0 && !countsActor.Read(anyField), "generic bindings clear absent event inputs every tick");

var trigger = new LogicEventTrigger("once", combined, once: true); var progress = new LogicState("progress"); var points = progress.Int64("score", minimum: 0); bool fail = false;
var recipe = new LogicRecipe(trigger.State, progress).Use("trigger", trigger.Rule).Use("score", new LogicRule(new("test.event-score", 1, [trigger.State, progress], [progress]), frame =>
{ foreach (var actor in frame.Query(trigger.State, progress)) { if (actor.Read(trigger.Fired)) actor.Write(points, actor.Read(points) + 7); if (fail) throw new GameException("TEST_FAILURE"); } }), ["trigger"]);
var world = recipe.Build(); var player = world.Spawn("player", "Player", trigger.State.Create(), progress.Create()); var bindings = new LogicEventBindings(world, "level-a").Bind(trigger, player);
byte[] before = world.Save(); var input = bindings.CreateInput(both); Check(world.Save().SequenceEqual(before), "constructing event input publishes no simulation state");
fail = true; try { world.Step(input); throw new Exception("failed rule accepted"); } catch (LogicExecutionException) { Check(world.Save().SequenceEqual(before), "failed consumer rolls back trigger state / input / tick together"); }
fail = false; world.Step(input); Check(player.Read(trigger.Fired) && player.Read(trigger.Total) == 1 && player.Read(points) == 7, "same immutable event input retries once after failure");
Check(!player.Read(trigger.Pending) && player.Read(trigger.Matched), "trigger consumes its pulse into saved last-tick observations");
Bad("EVENT_TICK", () => bindings.CreateInput(both));
byte[] checkpoint = world.Save(); world.Step(bindings.CreateInput(new(2, "level-a", both.Events)));
Check(!player.Read(trigger.Fired) && player.Read(points) == 7, "one-shot blocks later identical conditions");
world.Restore(checkpoint); BadLogic("LOGIC_ACTOR_EXPIRED", () => bindings.CreateInput(new(2, "level-a", both.Events)));
player = world.Resolve("player"); bindings = new LogicEventBindings(world, "level-a").Bind(trigger, player); world.Step(bindings.CreateInput(new(2, "level-a", both.Events)));
Check(player.Read(trigger.Total) == 1 && player.Read(points) == 7, "one-shot guard survives normal Logic save / restore");
var otherWorld = recipe.Build(); otherWorld.Restore(checkpoint); var otherPlayer = otherWorld.Resolve("player"); otherWorld.Step(new LogicEventBindings(otherWorld, "level-a").Bind(trigger, otherPlayer).CreateInput(new(2, "level-a", both.Events)));
Check(otherWorld.Save().SequenceEqual(world.Save()), "restored independent world and event replay produce identical ECS bytes");
Bad("EVENT_SCOPE_MISMATCH", () => bindings.CreateInput(new(3, "another", both.Events)));
BadLogic("LOGIC_ACTOR_OWNER", () => new LogicEventBindings(world, "level-a").Bind(trigger, otherPlayer).CreateInput(new(3, "level-a", both.Events)));
BadLogic("LOGIC_INPUT_DUPLICATE", () => new LogicEventBindings(world, "level-a").Bind(trigger, player).Bind(trigger, player).CreateInput(new(3, "level-a", both.Events)));
LogicWorld Reconfigured(LogicEventTrigger declaration) => new LogicRecipe(declaration.State, progress).Use("trigger", declaration.Rule)
    .Use("score", new LogicRule(new("test.event-score", 1, [declaration.State, progress], [progress]), frame =>
    { foreach (var e in frame.Query(declaration.State, progress)) if (e.Read(declaration.Fired)) e.Write(points, e.Read(points) + 7); }), ["trigger"]).Build();
var sameDeclaration = Reconfigured(new("once", combined, once: true)); sameDeclaration.Restore(checkpoint);
Check(sameDeclaration.Save().SequenceEqual(checkpoint), "fresh identical trigger declarations accept the saved rule contract");
var incompatible = new LogicEventTrigger("once", new(new(name: "different")), once: true); var changed = Reconfigured(incompatible); var initialChanged = changed.Save();
BadLogic("LOGIC_SNAPSHOT_CONTRACT", () => changed.Restore(checkpoint)); Check(changed.Save().SequenceEqual(initialChanged), "changed condition contract rejects old save without replacing accepted world");
var cooldown = new LogicEventTrigger("cooldown", new(score), cooldownTicks: 3); var clockWorld = new LogicRecipe(cooldown.State).Use("fire", cooldown.Rule).Build(); var timed = clockWorld.Spawn("p", "P", cooldown.State.Create()); var timedBindings = new LogicEventBindings(clockWorld, "level-a").Bind(cooldown, timed);
var activations = new List<long>(); for (int i = 1; i <= 7; i++) { clockWorld.Step(timedBindings.CreateInput(new(i, "level-a", [click]))); if (timed.Read(cooldown.Fired)) activations.Add(i); }
Check(activations.SequenceEqual(new long[] { 1, 4, 7 }), "cooldown uses exact logical ticks");
clockWorld.Step(); Check(!timed.Read(cooldown.Fired) && !timed.Read(cooldown.Matched), "pulse never repeats when caller steps without new events");
timed.Write(cooldown.Enabled, false); clockWorld.Step(timedBindings.CreateInput(new(9, "level-a", [click]))); Check(!timed.Read(cooldown.Fired), "disabled trigger still consumes matched input");
Bad("EVENT_TRIGGER_SETTINGS", () => new LogicEventTrigger("bad", new(score), cooldownTicks: -1));

var sensor = PhysicsFixture.Sensor(); var enter = new GameplayEventFilter(GameplayEventCategory.PhysicsTrigger, phase: "enter", involves: new(PhysicsFixture.Id(1)));
int enters = 0, stays = 0, exits = 0; var recordings = new List<byte[]>();
for (int i = 1; i <= 128; i++) { var result = sensor.Step(); byte[] physical = sensor.Save(); var events = GameplayEventAdapters.Physics(sensor, result); CheckPure(physical, sensor.Save()); enters += events.Count(e => e.Phase == "enter"); stays += events.Count(e => e.Phase == "stay"); exits += events.Count(e => e.Phase == "exit"); recordings.Add(new GameplayEventBatch(i, "sensor", events).ToBytes()); }
Check(enters == 1 && stays > 0 && exits == 1, "actual fixed physics Enter / Stay / Exit mapped without inventing phases");
void CheckPure(byte[] a, byte[] b) { if (!a.SequenceEqual(b)) throw new Exception("event adapter mutated physics"); }
Check(true, "physics conversion leaves accepted session unchanged");
var contact = PhysicsFixture.Contact(); var impulses = new List<GameplayEvent>(); for (int i = 0; i < 32; i++) impulses.AddRange(GameplayEventAdapters.Physics(contact, contact.Step()));
Check(impulses.Any(e => e.Category == GameplayEventCategory.PhysicsContact && e.ValueRaw > 0 && e.Source?.Lifetime is not null && e.Target?.Lifetime is not null), "actual solid contact impulse preserves units and endpoint lifetimes");
var lifetime = PhysicsFixture.Sensor(true); _ = lifetime.Step(); lifetime.TryGetHandle(PhysicsFixture.Id(1), out var retired);
lifetime.QueueDestroy(retired); lifetime.QueueCreateBody(new(PhysicsFixture.Id(1), "respawn", []), new(PhysicsFixture.Mover(true)));
var boundary = GameplayEventAdapters.Physics(lifetime, lifetime.Step()); lifetime.TryGetHandle(PhysicsFixture.Id(1), out var fresh);
Check(retired != fresh && boundary.Any(e => e.Phase == "exit" && (e.Source?.Lifetime == retired || e.Target?.Lifetime == retired)), "same-tick destruction retains historical Exit generation");
Check(boundary.Any(e => e.Phase == "enter" && (e.Source?.Lifetime == fresh || e.Target?.Lifetime == fresh)), "same UUID / collider recreation carries new Enter generation");
Check(!new GameplayEventEntity(PhysicsFixture.Id(1), retired).IsCurrent(lifetime) && new GameplayEventEntity(PhysicsFixture.Id(1), fresh).IsCurrent(lifetime), "historical entity is not a mutation capability for a respawn");
var stale = lifetime.Step(); _ = lifetime.Step(); Bad("EVENT_PHYSICS_TICK", () => GameplayEventAdapters.Physics(lifetime, stale));
using (var history = File.Create(Path.Combine(output, "physics-events.bin"))) foreach (var recording in recordings) { byte[] length = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(length, recording.Length); history.Write(length); history.Write(recording); }
File.WriteAllBytes(Path.Combine(output, "logic.bin"), world.Save()); File.WriteAllBytes(Path.Combine(output, "physics.bin"), sensor.Save());
Console.WriteLine($"Event triggers: {checks} checks passed; physics enter/stay/exit={enters}/{stays}/{exits}; history={Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, "physics-events.bin"))))}");
