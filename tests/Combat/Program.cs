using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;
using static Fixture;

string output = Path.GetFullPath(args[0]); GameFormat.NewDirectory(output); int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
void Reject(Action action, string code) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
byte[] Resign(byte[] b) { SHA256.HashData(b.AsSpan(0, b.Length - 32)).CopyTo(b, b.Length - 32); return b; }
CombatSystem New(CombatLimits? limits = null) => new([Jab, Bolt], limits);
var f = new Fixture(); var combat = New(); byte[] physical = f.Session.Save();
var frame = combat.Step(F("0.25"), f.Session.PhysicsQueries, f.Actors(), [f.Request("bolt")]);
Check(frame.Hits.Count == 1 && frame.Impacts.Count == 1 && frame.Hits[0].Target == f.Owner(2) && frame.Active.Count == 0, "swept projectile hits sphere without tunnelling across full 8m step");
Check(physical.SequenceEqual(f.Session.Save()), "combat query leaves physics unchanged");
Check(frame.Events.Single().Name == "combat.damage" && frame.Events[0].ValueRaw == 15 && frame.Events[0].Target!.Value.Lifetime == f.Owner(2).Handle, "damage event retains target generation");
f.Apply(frame); Check(f.Enemy.Read(f.Health.Value) == 85 && f.Enemy.Read(f.Health.LastDamage) == 15, "damage reaches existing GameplayHealth");
Check(f.Session.Physics.Bodies.Single(b => b.State.Definition.Id == 2).State.Velocity.XRaw == F("4").Raw && f.Session.Physics.Bodies.Single(b => b.State.Definition.Id == 2).State.Position.XRaw > F("1").Raw, "knockback applies actual centre BodyImpulse and moves dynamic body");
Reject(() => CombatEffects.CreateImpulses(f.Session, frame), "COMBAT_EFFECT_TICK");
Reject(() => CombatEffects.CreateDamageInput(f.Logic, f.Health, frame, f.Session.PhysicsQueries, f.Bindings()), "COMBAT_EFFECT_TICK");

f = new(wall:true); combat = New(); frame = combat.Step(F("0.25"), f.Session.PhysicsQueries, f.Actors(), [f.Request("bolt")]);
Check(frame.Hits.Count == 0 && frame.Impacts.Single().Target == f.Owner(4) && !frame.Impacts[0].Damaged, "thin solid wall stops fast projectile before enemy");
f = new(trigger:true); combat = New(); frame = combat.Step(F("0.25"), f.Session.PhysicsQueries, f.Actors(), [f.Request("bolt")]); Check(frame.Hits.Single().Target == f.Owner(2), "trigger does not stop solid-only projectile");
f = new(friendlyBlock:true); combat = New(); frame = combat.Step(F("0.25"), f.Session.PhysicsQueries, f.Actors(), [f.Request("bolt")]); Check(frame.Hits.Count == 0 && frame.Impacts.Single().Target == f.Owner(3), "friendly actor blocks projectile without friendly damage");
combat = new([Bolt with { FriendlyFire = true }]); frame = combat.Step(F("0.25"), f.Session.PhysicsQueries, f.Actors(), [f.Request("bolt")]); Check(frame.Hits.Single().Target == f.Owner(3), "explicit friendly fire");
f = new(); combat = New(); frame = combat.Step(F("0.015625"), f.Session.PhysicsQueries, f.Actors(), [f.Request("jab", P("1")), f.Request("jab", P("1"))]);
Check(frame.Requests[0].Status == CombatRequestStatus.Started && frame.Requests[1].Status == CombatRequestStatus.Cooldown && frame.Hits.Count == 1, "same-step requests respect per-source definition cooldown"); f.Apply(frame);
int total = 1; for (int i=0;i<20;i++) { frame = combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors()); total += frame.Hits.Count; f.Apply(frame); }
Check(total == 1 && combat.Frame.Active.Count == 0 && f.Enemy.Read(f.Health.Value) == 90, "hitbox ledger prevents damage repeats throughout active window");
frame = combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("jab",P("1"))]); Check(frame.Requests[0].Status == CombatRequestStatus.Cooldown, "cooldown outlasts hitbox"); f.Apply(frame);
for(int i=0;i<12;i++){frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors());f.Apply(frame);}
frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("jab",P("1"))]); Check(frame.Requests[0].Status == CombatRequestStatus.Started, "cooldown expires deterministically");
f = new(wall:true); combat=New(); frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("jab",P("1"))]); Check(frame.Hits.Count==0,"hitbox LOS refuses damage through intervening wall");
f = new(); var wide=Jab with { Radius=F("3"),FriendlyFire=true,Cooldown=Fix64.Zero }; combat=new([wide],new(HitsPerStep:1)); byte[] accepted=combat.Save();
Reject(()=>combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("jab",P("1"))]),"COMBAT_HIT_CAPACITY"); Check(accepted.SequenceEqual(combat.Save()),"hit capacity failure retains tick serial cooldown and active state");
combat=new([Bolt],new(ActiveAttacks:1)); frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt",direction:PhysicsVector3.UnitZ),f.Request("bolt",direction:PhysicsVector3.UnitZ)]);
Check(frame.Requests[1].Status==CombatRequestStatus.Cooldown,"cooldown rejection does not allocate another attack");
combat=new([Bolt with {Cooldown=Fix64.Zero}],new(ActiveAttacks:1)); frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt",direction:PhysicsVector3.UnitZ),f.Request("bolt",direction:PhysicsVector3.UnitZ)]); Check(frame.Requests[1].Status==CombatRequestStatus.Capacity&&frame.Active.Count==1,"active attack capacity returns explicit request result");

f=new();combat=New();f.Enemy.Write(f.Health.Invulnerable,true); frame=combat.Step(F("0.25"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt")]);f.Apply(frame);
Check(f.Enemy.Read(f.Health.Value)==100&&f.Enemy.Read(f.Health.LastDamage)==0&&f.Session.Physics.Bodies.Single(b=>b.State.Definition.Id==2).State.Velocity==default,"invulnerable health suppresses damage and eligible knockback");
f=new();combat=New();f.Enemy.Write(f.Health.Value,5L);frame=combat.Step(F("0.25"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt")]);f.Apply(frame); Check(f.Enemy.Read(f.Health.Value)==0&&f.Enemy.Read(f.Health.LastDamage)==5&&f.Enemy.Read(f.Health.Died),"lethal damage uses existing saturation and death edge");
f=new(targetStatic:true);combat=New();frame=combat.Step(F("0.25"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt")]);Check(CombatEffects.CreateImpulses(f.Session,frame).Length==0,"static damageable target never receives dynamic impulse");
f=new();combat=new([Jab with{Knockback=F("20"),Cooldown=Fix64.Zero},Jab with{Id="jab2",Knockback=F("20")}]);frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("jab",P("1")),f.Request("jab2",P("1"))]); physical=f.Session.Save();
Reject(()=>CombatEffects.CreateImpulses(f.Session,frame),"COMBAT_IMPULSE_BOUNDS");Check(physical.SequenceEqual(f.Session.Save()),"excess aggregate impulse rejects pure preparation without physics mutation");

f=new();combat=New();frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("jab",P("1")),f.Request("bolt",direction:PhysicsVector3.UnitZ)]);f.Apply(frame);
var restored=New();restored.Restore(combat.Save());var other=new Fixture();other.Session.Restore(f.Session.Save());other.Logic.Restore(f.Logic.Save());
var disabledFixture=new Fixture();var disabledCombat=New();var disabledFrame=disabledCombat.Step(F("0.015625"),disabledFixture.Session.PhysicsQueries,disabledFixture.Actors(),[disabledFixture.Request("bolt",direction:PhysicsVector3.UnitZ)]);disabledFixture.Apply(disabledFrame);
disabledFrame=disabledCombat.Step(F("0.015625"),disabledFixture.Session.PhysicsQueries,disabledFixture.Actors().Select(a=>a.Owner==disabledFixture.Owner(1)?a with{Enabled=false}:a),[disabledFixture.Request("bolt")]);disabledFixture.Apply(disabledFrame);
Check(disabledFrame.Active.Count==0&&disabledFrame.Requests[0].Status==CombatRequestStatus.SourceUnavailable,"disabled source retires attack and cannot fire");
disabledFrame=disabledCombat.Step(F("0.015625"),disabledFixture.Session.PhysicsQueries,disabledFixture.Actors(),[disabledFixture.Request("bolt")]);Check(disabledFrame.Requests[0].Status==CombatRequestStatus.Cooldown,"re-enabling a source cannot reset its remaining cooldown");
Check(restored.Save().SequenceEqual(combat.Save())&&restored.Frame.Hits.Count==0&&restored.Frame.Events.Count==0,"snapshot restores in-flight projectile hit ledger and timers without replay edges");
var trace=new List<string>();for(int i=0;i<30;i++){var a=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors());var b=restored.Step(F("0.015625"),other.Session.PhysicsQueries,other.Actors());f.Apply(a);other.Apply(b);if(!combat.Save().SequenceEqual(restored.Save())||!f.Session.Save().SequenceEqual(other.Session.Save())||!f.Logic.Save().SequenceEqual(other.Logic.Save())||!a.Events.SequenceEqual(b.Events))throw new Exception("RESTORED_CONTINUATION");trace.Add($"{a.Tick}:{a.Active.Count}:{a.Hits.Count}:{f.Enemy.Read(f.Health.Value)}");}
Check(true,"combat physics health and events continue identical after separate saves");
accepted=combat.Save();combat.Pause();var paused=combat.Save();frame=combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt")]);Check(paused.SequenceEqual(combat.Save())&&frame.Requests[0].Status==CombatRequestStatus.Paused&&frame.Events.Count==0,"pause neither advances clocks nor consumes a queued attack");combat.Resume();
var bad=accepted.ToArray();bad[^1]^=1;Reject(()=>combat.Restore(bad),"COMBAT_SNAPSHOT");Check(accepted.SequenceEqual(combat.Save()),"corrupt snapshot retains all accepted state");
bad=Resign(accepted.AsSpan(0,72).ToArray());Reject(()=>combat.Restore(bad),"COMBAT_SNAPSHOT_STATE");
bad=accepted.ToArray();BitConverter.GetBytes(-1L).CopyTo(bad,40);Resign(bad);Reject(()=>combat.Restore(bad),"COMBAT_SNAPSHOT_STATE");
Reject(()=>new CombatSystem([Jab with{Damage=11},Bolt]).Restore(accepted),"COMBAT_SNAPSHOT");
Reject(()=>combat.Step(F("0.3"),f.Session.PhysicsQueries,f.Actors()),"COMBAT_STEP");
Reject(()=>combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("missing")]),"COMBAT_REQUEST");
Reject(()=>combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),[f.Request("bolt",direction:default(PhysicsVector3))]),"COMBAT_DIRECTION");
Check(accepted.SequenceEqual(combat.Save()),"bad requests preserve active simulation");
Reject(()=>combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors().Concat(f.Actors().Take(1))),"COMBAT_ACTOR");
Reject(()=>combat.Step(F("0.015625"),f.Session.PhysicsQueries,f.Actors(),Enumerable.Repeat(f.Request("bolt"),65)),"COMBAT_CAPACITY");
Check(Task.Run(()=>{try{combat.Save();return false;}catch(GameException e){return e.Code=="COMBAT_THREAD";}}).Result,"combat single-writer boundary");
Reject(()=>new CombatSystem([Jab with{Damage=0}]),"COMBAT_DEFINITION");Reject(()=>new CombatSystem([Bolt with{Speed=F("65")}]),"COMBAT_DEFINITION");Reject(()=>new CombatSystem([Jab,Jab]),"COMBAT_DEFINITION");

var nf=new Fixture();var brain=new NpcController(NavigationGraph.Grid(1,1,Fix64.One,P("-3")),0,new(nf.Owner(1).Entity,nf.Owner(1).Handle),new(Fix64.Zero,F("8"),F("0.5"),Fix64.Zero));
var observed=brain.Update(F("0.015625"),new(new(new(nf.Owner(2).Entity,nf.Owner(2).Handle),P("1")),true));
var npcCommand=CombatEffects.FromNpcAttack(observed.Events.Single(),"bolt",nf.Session.PhysicsQueries,nf.Owner(1),nf.Owner(2),P("-3"),P("1"));
var npcCombat=New();frame=npcCombat.Step(F("0.25"),nf.Session.PhysicsQueries,nf.Actors(),[npcCommand]);nf.Apply(frame);Check(nf.Enemy.Read(nf.Health.Value)==85,"actual NpcController request becomes projectile damage through current owned identities");
Reject(()=>CombatEffects.FromNpcAttack(observed.Events.Single(),"bolt",nf.Session.PhysicsQueries,nf.Owner(1),nf.Owner(2),P("-3"),P("1")),"COMBAT_NPC_REQUEST");

var life=new Fixture();var cs=New();var old=life.Owner(2);frame=cs.Step(F("0.015625"),life.Session.PhysicsQueries,life.Actors(),[life.Request("jab",P("1"))]); Check(frame.Hits.Count==1,"lifetime fixture initial hit");
life.Session.QueueDestroy(old.Handle);life.Session.Step();frame=cs.Step(F("0.015625"),life.Session.PhysicsQueries,life.Actors());
var asset=Engine.Assets.PrimitiveFactory.Sphere("replacement",F("0.4"));life.Session.QueueCreateBody(new(Id(2),"enemy2",[]),new(PrimitivePhysics.CreateBody(asset,2,F("1"),P("1"))));life.Session.Step();
var fresh=life.Owner(2);Check(fresh.Handle!=old.Handle&&fresh.Entity==old.Entity,"target UUID and collider reuse has a new generation");
frame=cs.Step(F("0.015625"),life.Session.PhysicsQueries,life.Actors());Check(frame.Hits.Single().Target==fresh,"hit ledger distinguishes replacement lifetime");
var priorOwner=life.Owner(1);life.Session.QueueDestroy(priorOwner.Handle);life.Session.Step();frame=cs.Step(F("0.015625"),life.Session.PhysicsQueries,life.Actors(),[new("bolt",priorOwner,P("-3"),PhysicsVector3.UnitX)]);
Check(frame.Active.Count==0&&frame.Requests[0].Status==CombatRequestStatus.SourceUnavailable,"destroyed source retires attack and cannot spawn under an old handle");
physical=life.Session.Save();accepted=cs.Save();Reject(()=>cs.Step(F("0.015625"),life.Session.PhysicsQueries,[new(priorOwner,0,P("-3"))]),"COMBAT_PHYSICS_TICK");Check(accepted.SequenceEqual(cs.Save())&&physical.SequenceEqual(life.Session.Save()),"misaligned clocks reject before any mutation");
File.WriteAllBytes(Path.Combine(output,"combat.bin"),combat.Save());File.WriteAllBytes(Path.Combine(output,"physics.bin"),f.Session.Save());File.WriteAllBytes(Path.Combine(output,"health.bin"),f.Logic.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"result.json"),$"{{\"status\":\"passed\",\"checks\":{checks}}}");Console.WriteLine($"Combat: {checks} checks passed.");
