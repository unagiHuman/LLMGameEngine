using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics.Session;
using Engine.Simulation;
using Engine.Simulation.Authoring;

if (args.Length != 1) throw new ArgumentException("new-output"); string output = Path.GetFullPath(args[0]); GameFormat.NewDirectory(output); int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void Bad(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
void BadSave(LogicWorld world, byte[] bytes)
{ byte[] before = world.Save(); try { world.Restore(bytes); throw new Exception("save accepted"); } catch (LogicAuthoringException e) when (e.Code == "LOGIC_SNAPSHOT_CONTRACT") { Check(world.Save().SequenceEqual(before), "changed module contract rejects save and retains accepted world"); } }
void Failed(LogicWorld world, LogicInputBatch input, string code)
{
    byte[] before = world.Save(); try { world.Step(input); throw new Exception("transaction accepted"); }
    catch (LogicExecutionException e) when (code == "overflow" ? e.InnerException is OverflowException : e.InnerException is GameException g && g.Code == code)
    { Check(world.Save().SequenceEqual(before), "full transaction preserved after " + code); }
}
Bad("GAMEPLAY_HEALTH_SETTINGS", () => new GameplayHealth("h", 0)); Bad("GAMEPLAY_HEALTH_SETTINGS", () => new GameplayHealth("h", 10, 11));
Bad("GAMEPLAY_SCORE_SETTINGS", () => new GameplayScore("s", minimum: 5, maximum: 1)); Bad("GAMEPLAY_TIMER_SETTINGS", () => new GameplayTimer("t", 0));
Bad("GAMEPLAY_PICKUP_SETTINGS", () => new GameplayPickup("p", -1)); Bad("GAMEPLAY_DOOR_SETTINGS", () => new GameplayDoor("d", autoCloseTicks: -1));

var hp = new GameplayHealth("health", initial: 90); var hw = new LogicRecipe(hp.State).Use("health", hp.Rule).Build(); var hero = hw.Spawn("p", "P", hp.State.Create());
hw.Step(hw.CreateInput().With(hero, hp.HealRequest, 50L).With(hero, hp.DamageRequest, 25L));
Check(hero.Read(hp.Value) == 75 && hero.Read(hp.LastHealing) == 10 && hero.Read(hp.LastDamage) == 25, "healing caps first, then actual damage is applied");
Check(hero.Read(hp.HealRequest) == 0 && hero.Read(hp.DamageRequest) == 0 && !hero.Read(hp.Died), "health consumes requests and reports accepted transition");
hw.Step(hw.CreateInput().With(hero, hp.DamageRequest, long.MaxValue)); Check(hero.Read(hp.Value) == 0 && hero.Read(hp.LastDamage) == 75 && hero.Read(hp.Died), "huge damage saturates to available HP without overflow");
hw.Step(); Check(!hero.Read(hp.Died) && hero.Read(hp.LastDamage) == 0, "death and damage pulses do not repeat");
hw.Step(hw.CreateInput().With(hero, hp.HealRequest, 100L)); Check(hero.Read(hp.Value) == 0 && hero.Read(hp.LastHealing) == 0, "default health cannot revive from zero");
var revive = new GameplayHealth("revive", initial: 0, allowRevive: true); var rw = new LogicRecipe(revive.State).Use("health", revive.Rule).Build(); var revived = rw.Spawn("p", "P", revive.State.Create());
rw.Step(rw.CreateInput().With(revived, revive.HealRequest, 15L)); Check(revived.Read(revive.Value) == 15 && revived.Read(revive.Revived), "explicit revival creates one transition pulse");
rw.Step(rw.CreateInput().With(revived, revive.Invulnerable, true).With(revived, revive.DamageRequest, 30L).With(revived, revive.HealRequest, 10L));
Check(revived.Read(revive.Value) == 25 && revived.Read(revive.LastDamage) == 0 && revived.Read(revive.LastHealing) == 10, "invulnerability blocks damage while permitting healing");
rw.Step(rw.CreateInput().With(revived, revive.Enabled, false).With(revived, revive.DamageRequest, 90L).With(revived, revive.HealRequest, 90L));
Check(revived.Read(revive.Value) == 25 && revived.Read(revive.DamageRequest) == 0 && revived.Read(revive.HealRequest) == 0, "disabled health consumes ignored requests");
rw.Step(rw.CreateInput().With(revived, revive.Enabled, true).With(revived, revive.Maximum, 10L)); Check(revived.Read(revive.Value) == 10 && revived.Read(revive.LastDamage) == 0, "maximum reduction clamps HP without inventing damage");
var wrongHealth = new GameplayHealth("revive", initial: 0, allowRevive: false); BadSave(new LogicRecipe(wrongHealth.State).Use("health", wrongHealth.Rule).Build(), rw.Save());

var score = new GameplayScore("score", 90, maximum: 100); var sw = new LogicRecipe(score.State).Use("score", score.Rule).Build(); var scorer = sw.Spawn("p", "P", score.State.Create());
sw.Step(sw.CreateInput().With(scorer, score.AddRequest, long.MaxValue)); Check(scorer.Read(score.Value) == 100 && scorer.Read(score.Applied) == 10, "score upper saturation reports actual addition");
sw.Step(sw.CreateInput().With(scorer, score.AddRequest, long.MinValue)); Check(scorer.Read(score.Value) == 0 && scorer.Read(score.Applied) == -100, "score lower saturation handles signed minimum");
sw.Step(); Check(!scorer.Read(score.Changed) && scorer.Read(score.Applied) == 0 && scorer.Read(score.AddRequest) == 0, "score input and change observations clear");
sw.Step(sw.CreateInput().With(scorer, score.Enabled, false).With(scorer, score.AddRequest, 50L)); Check(scorer.Read(score.Value) == 0 && scorer.Read(score.AddRequest) == 0, "disabled score consumes ignored addition");
var wide = new GameplayScore("wide", long.MaxValue, long.MinValue); var ww = new LogicRecipe(wide.State).Use("score", wide.Rule).Build(); var wideActor = ww.Spawn("p", "P", wide.State.Create());
ww.Step(ww.CreateInput().With(wideActor, wide.AddRequest, long.MinValue)); Check(wideActor.Read(wide.Value) == -1 && wideActor.Read(wide.Applied) == long.MinValue, "full signed range uses wider intermediate arithmetic");

var timer = new GameplayTimer("timer", 3); var tw = new LogicRecipe(timer.State).Use("timer", timer.Rule).Build(); var clock = tw.Spawn("p", "P", timer.State.Create());
tw.Step(tw.CreateInput().With(clock, timer.StartRequest, true)); Check(clock.Read(timer.Remaining) == 2 && clock.Read(timer.Running), "timer start counts its first logical tick");
tw.Step(tw.CreateInput().With(clock, timer.StopRequest, true)); tw.Step(); Check(clock.Read(timer.Remaining) == 2 && !clock.Read(timer.Running), "stopped timer retains remaining ticks");
tw.Step(tw.CreateInput().With(clock, timer.StartRequest, true)); tw.Step(); Check(clock.Read(timer.Remaining) == 0 && clock.Read(timer.Expired) && clock.Read(timer.Cycles) == 1 && !clock.Read(timer.Running), "timer resumes and expires exactly once");
tw.Step(); Check(!clock.Read(timer.Expired), "expired pulse clears without restarting timer");
tw.Step(tw.CreateInput().With(clock, timer.ResetRequest, true).With(clock, timer.StartRequest, true)); Check(clock.Read(timer.Remaining) == 2 && clock.Read(timer.Cycles) == 0, "reset clears cycles and can start in the same tick");
tw.Step(tw.CreateInput().With(clock, timer.StartRequest, true).With(clock, timer.StopRequest, true)); Check(!clock.Read(timer.Running) && clock.Read(timer.Remaining) == 2, "Stop wins simultaneous timer commands");
tw.Step(tw.CreateInput().With(clock, timer.Enabled, false).With(clock, timer.StartRequest, true)); tw.Step(tw.CreateInput().With(clock, timer.Enabled, true));
Check(!clock.Read(timer.Running) && clock.Read(timer.Remaining) == 2 && !clock.Read(timer.StartRequest), "disabled timer does not defer commands until re-enabled");
var loop = new GameplayTimer("loop", 2, autoStart: true, loop: true); var lw = new LogicRecipe(loop.State).Use("timer", loop.Rule).Build(); var looping = lw.Spawn("p", "P", loop.State.Create());
for (int i = 0; i < 4; i++) lw.Step(); Check(looping.Read(loop.Cycles) == 2 && looping.Read(loop.Expired) && looping.Read(loop.Remaining) == 2, "loop timer reloads exact whole periods");
byte[] loopSave = lw.Save(); var sameLoop = new GameplayTimer("loop", 2, autoStart: true, loop: true); var sameTimerWorld = new LogicRecipe(sameLoop.State).Use("timer", sameLoop.Rule).Build(); sameTimerWorld.Restore(loopSave);
Check(sameTimerWorld.Save().SequenceEqual(loopSave), "fresh identical module declarations accept saved ECS bytes");
var differentLoop = new GameplayTimer("loop", 2, autoStart: true); BadSave(new LogicRecipe(differentLoop.State).Use("timer", differentLoop.Rule).Build(), loopSave);
lw.Step(); looping.Write(loop.Cycles, long.MaxValue); var overflowTick = lw.CreateInput(); Failed(lw, overflowTick, "overflow"); looping.Write(loop.Cycles, 0L); lw.Step(overflowTick);
Check(looping.Read(loop.Cycles) == 1 && looping.Read(loop.Expired), "overflowed timer transaction can retry the same input after repair");

var pickup = new GameplayPickup("pickup", 5); var bank = new GameplayScore("bank");
var pw = new LogicRecipe(pickup.State, bank.State).Use("pickup", pickup.Rule)
    .Use("award", GameplayLinks.AddValueWhen(pickup.Collected, pickup.Reward, bank.AddRequest, recipient: pickup.Recipient), ["pickup"])
    .Use("bank", bank.Rule, ["award"]).Build();
var item = pw.Spawn("item", "Item", pickup.State.Create()); var collect = pw.CreateInput().With(item, pickup.CollectRequest, true); Failed(pw, collect, "GAMEPLAY_LINK_TARGET");
Check(item.Read(pickup.Available) && item.Read(pickup.Total) == 0, "failed reward routing cannot consume the pickup");
var player = pw.Spawn("player", "Player", bank.State.Create()); item.Write(pickup.Recipient, player.Id); pw.Step(collect);
Check(!item.Read(pickup.Available) && item.Read(pickup.Total) == 1 && player.Read(bank.Value) == 5, "repaired recipient permits the same atomic pickup input to retry");
var itemB = pw.Spawn("item-b", "B", pickup.State.Create(pickup.Recipient.Value(player.Id), pickup.Reward.Value(7)));
var itemC = pw.Spawn("item-c", "C", pickup.State.Create(pickup.Recipient.Value(player.Id), pickup.Reward.Value(11)));
pw.Step(pw.CreateInput().With(itemB, pickup.CollectRequest, true).With(itemC, pickup.CollectRequest, true));
Check(player.Read(bank.Value) == 23 && itemB.Read(pickup.Total) == 1 && itemC.Read(pickup.Total) == 1, "multiple pickup entities accumulate rewards to one other entity");
pw.Step(); Check(player.Read(bank.Value) == 23 && !itemB.Read(pickup.Collected), "pickup pulses and linked rewards do not repeat");
byte[] pickupSave = pw.Save(); var oldItem = item; pw.Restore(pickupSave); item = pw.Resolve("item"); player = pw.Resolve("player");
pw.Step(pw.CreateInput().With(item, pickup.CollectRequest, true)); Check(item.Read(pickup.Total) == 1 && player.Read(bank.Value) == 23, "consumed pickup and recipient reference survive restore");
try { _ = oldItem.Read(pickup.Available); throw new Exception("expired actor accepted"); } catch (LogicAuthoringException e) when (e.Code == "LOGIC_ACTOR_EXPIRED") { Check(true, "module actor references retain normal restore lifetime checks"); }
var wrongRecipient = pw.Spawn("wrong-recipient", "No score component", pickup.State.Create());
var missing = pw.Spawn("missing", "Missing score recipient", pickup.State.Create(pickup.Recipient.Value(wrongRecipient.Id)));
Failed(pw, pw.CreateInput().With(missing, pickup.CollectRequest, true), "GAMEPLAY_LINK_TARGET");
Check(missing.Read(pickup.Available) && player.Read(bank.Value) == 23, "non-null recipient with no score component cannot lose a reward");
var overflowItem = pw.Spawn("overflow", "Overflow reward", pickup.State.Create(pickup.Recipient.Value(player.Id)));
Failed(pw, pw.CreateInput().With(overflowItem, pickup.CollectRequest, true).With(player, bank.AddRequest, long.MaxValue), "overflow");
var selectedWorld = new LogicRecipe(pickup.State, bank.State).Use("pickup", pickup.Rule)
    .Use("award", GameplayLinks.AddWhen(pickup.Collected, bank.AddRequest, 4, source: item.Id, target: player.Id), ["pickup"])
    .Use("bank", bank.Rule, ["award"]).Build();
var selectedPlayer = selectedWorld.Spawn("player", "P", bank.State.Create()); var selectedItem = selectedWorld.Spawn("item", "I", pickup.State.Create());
selectedWorld.Step(selectedWorld.CreateInput().With(selectedItem, pickup.CollectRequest, true));
Check(selectedPlayer.Read(bank.Value) == 4, "known source / target UUID selectors route a constant reward across entities");
var respawn = new GameplayPickup("respawn", respawnTicks: 3); var respawnWorld = new LogicRecipe(respawn.State).Use("pickup", respawn.Rule).Build(); var coin = respawnWorld.Spawn("p", "P", respawn.State.Create());
respawnWorld.Step(respawnWorld.CreateInput().With(coin, respawn.CollectRequest, true)); respawnWorld.Step(); respawnWorld.Step();
Check(!coin.Read(respawn.Available) && coin.Read(respawn.RespawnRemaining) == 1, "pickup remains unavailable until full respawn delay");
respawnWorld.Step(); Check(coin.Read(respawn.Available) && coin.Read(respawn.Respawned), "pickup respawns at exact tick boundary");
respawnWorld.Step(respawnWorld.CreateInput().With(coin, respawn.Allowed, false).With(coin, respawn.CollectRequest, true));
Check(coin.Read(respawn.Available) && !coin.Read(respawn.CollectRequest) && !coin.Read(respawn.Respawned), "pickup eligibility denies and consumes request without losing availability");

var door = new GameplayDoor("door", locked: true, autoCloseTicks: 2); var dw = new LogicRecipe(door.State).Use("door", door.Rule).Build(); var gate = dw.Spawn("p", "P", door.State.Create());
dw.Step(dw.CreateInput().With(gate, door.OpenRequest, true)); Check(gate.Read(door.Denied) && !gate.Read(door.Open) && !gate.Read(door.OpenRequest), "locked door rejects and consumes open intent");
dw.Step(dw.CreateInput().With(gate, door.CloseRequest, true).With(gate, door.OpenRequest, true)); Check(!gate.Read(door.Denied) && !gate.Read(door.Open), "door Close has priority over Open");
dw.Step(dw.CreateInput().With(gate, door.Locked, false).With(gate, door.OpenRequest, true)); Check(gate.Read(door.Opened) && gate.Read(door.OpenCount) == 1 && gate.Read(door.Remaining) == 2, "unlocked door opens once and starts auto-close delay");
dw.Step(); Check(gate.Read(door.Open) && !gate.Read(door.Opened) && gate.Read(door.Remaining) == 1, "open door retains state and clears transition pulse");
dw.Step(); Check(!gate.Read(door.Open) && gate.Read(door.Closed), "door auto-closes at exact boundary");
dw.Step(dw.CreateInput().With(gate, door.ToggleRequest, true)); dw.Step(dw.CreateInput().With(gate, door.Locked, true).With(gate, door.ToggleRequest, true));
Check(!gate.Read(door.Open) && gate.Read(door.Closed) && gate.Read(door.OpenCount) == 2, "lock permits closing an already-open door");
dw.Step(dw.CreateInput().With(gate, door.Enabled, false).With(gate, door.OpenRequest, true)); Check(!gate.Read(door.OpenRequest) && !gate.Read(door.Denied), "disabled door consumes ignored commands and clears pulses");

var goal = new GameplayGoal("goal"); var gw = new LogicRecipe(goal.State).Use("goal", goal.Rule).Build(); var finish = gw.Spawn("p", "P", goal.State.Create());
gw.Step(gw.CreateInput().With(finish, goal.Allowed, false).With(finish, goal.CompleteRequest, true)); Check(!finish.Read(goal.Completed) && !finish.Read(goal.CompleteRequest), "goal eligibility consumes denied completion");
gw.Step(gw.CreateInput().With(finish, goal.Allowed, true).With(finish, goal.CompleteRequest, true)); Check(finish.Read(goal.Completed) && finish.Read(goal.JustCompleted) && finish.Read(goal.CompletedTick) == 2, "goal latches a completion and its logical tick");
gw.Step(gw.CreateInput().With(finish, goal.CompleteRequest, true)); Check(!finish.Read(goal.JustCompleted) && finish.Read(goal.Total) == 1, "completed goal cannot complete repeatedly");
gw.Step(gw.CreateInput().With(finish, goal.ResetRequest, true)); Check(!finish.Read(goal.Completed) && finish.Read(goal.CompletedTick) == -1 && finish.Read(goal.Total) == 1, "goal reset re-arms while preserving lifetime total");
gw.Step(gw.CreateInput().With(finish, goal.ResetRequest, true).With(finish, goal.CompleteRequest, true)); Check(finish.Read(goal.JustCompleted) && finish.Read(goal.Total) == 2, "reset plus request explicitly completes a new arm");
Bad("GAMEPLAY_LINK_ENTITY", () => GameplayLinks.AddWhen(pickup.Collected, bank.AddRequest, target: default(EntityId)));
Bad("GAMEPLAY_LINK_ENTITY", () => GameplayLinks.AddValueWhen(pickup.Collected, pickup.Reward, bank.AddRequest, target: player.Id, recipient: pickup.Recipient));

var scene = KitScene.Create(); MutableRigidSession physics = scene.Session; physics.TryGetHandle(KitScene.Id(2), out var sensorHandle); var scenario = new KitScenario(new(KitScene.Id(2), sensorHandle), record: true);
var recorded = new List<byte[]>(); byte[]? halfwayPhysics = null, halfwayLogic = null;
for (int tick = 1; tick <= 40; tick++)
{
    var events = new List<GameplayEvent>(); for (int j = 0; j < 4; j++) events.AddRange(GameplayEventAdapters.Physics(physics, physics.Step()));
    if (tick is 3 or 10) events.Add(new(GameplayEventCategory.Ui, "score", "activated"));
    if (tick == 16) events.Add(new(GameplayEventCategory.Pointer, "world.pointer", "click"));
    if (tick == 30) events.Add(new(GameplayEventCategory.InputAction, "interact", "pressed"));
    if (tick == 34) events.Add(new(GameplayEventCategory.Ui, "heal", "activated"));
    var frame = new GameplayEventBatch(tick, "kit-demo", events); recorded.Add(frame.ToBytes()); scenario.Step(frame);
    if (scenario.DoorJustOpened && physics.TryGetHandle(KitScene.Id(3), out var h)) physics.QueueDestroy(h);
    if (tick == 20) { halfwayPhysics = physics.Save(); halfwayLogic = scenario.World.Save(); }
}
Check(scenario.Score == 13 && scenario.Hp == 85 && scenario.Pickups == 1 && scenario.Doors == 1 && scenario.GoalDone && scenario.TimeLeft == 0, "real physics contact / input / item reward / health / door / timer / goal compose");
Check(!physics.TryGetHandle(KitScene.Id(3), out _) && physics.Tick == 160, "host applies saved door state to actual collider lifetime");
Check(scenario.VerifyReplay(), "recorded event batches replay all shared-module Logic bytes");
byte[] finalLogic = scenario.World.Save(), finalPhysics = physics.Save(); var resumed = new KitScenario(new(KitScene.Id(2), sensorHandle)); resumed.Restore(halfwayLogic!); var resumedPhysics = MutableRigidSession.Load(halfwayPhysics!);
for (int tick = 21; tick <= 40; tick++)
{
    var actual = new List<GameplayEvent>(); for (int j = 0; j < 4; j++) actual.AddRange(GameplayEventAdapters.Physics(resumedPhysics, resumedPhysics.Step()));
    var savedEvents = GameplayEventBatch.FromBytes(recorded[tick - 1]); actual.AddRange(savedEvents.Events.Where(e => e.Category is not (GameplayEventCategory.PhysicsTrigger or GameplayEventCategory.PhysicsContact)));
    var input = new GameplayEventBatch(tick, "kit-demo", actual); CheckPhysical(input.ToBytes(), recorded[tick - 1]); resumed.Step(input);
    if (resumed.DoorJustOpened && resumedPhysics.TryGetHandle(KitScene.Id(3), out var h)) resumedPhysics.QueueDestroy(h);
}
void CheckPhysical(byte[] a, byte[] b) { if (!a.SequenceEqual(b)) throw new Exception("resumed physical facts differ"); }
Check(resumed.World.Save().SequenceEqual(finalLogic) && resumedPhysics.Save().SequenceEqual(finalPhysics), "independent physics and Logic saves resume to matching accepted bytes");
File.WriteAllBytes(Path.Combine(output, "logic.bin"), finalLogic); File.WriteAllBytes(Path.Combine(output, "physics.bin"), finalPhysics); scenario.SaveHistory(Path.Combine(output, "history.bin"));
Console.WriteLine($"Gameplay kit: {checks} checks passed; score={scenario.Score}; hp={scenario.Hp}; goal={scenario.GoalDone}; history={Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, "history.bin"))))}");
