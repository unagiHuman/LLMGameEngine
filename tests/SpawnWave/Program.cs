using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Core.Numerics.Prototypes;
using static Fixture;

string output=Path.GetFullPath(args[0]);GameFormat.NewDirectory(output);int checks=0;
void Check(bool result,string name){if(!result)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS "+name);}
void Reject(Action action,string code){try{action();throw new Exception("ACCEPTED "+code);}catch(GameException e)when(e.Code==code){Check(true,code);}}
byte[] Resign(byte[] bytes){SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes,bytes.Length-32);return bytes;}
var region=SpawnRegion.Box(P("-3","-2"),P("3","2"));var points=SpawnRegion.Points([P("1"),P("2")]);
var d=new SpawnDirector("test",[Wave()]);var registry=new Registry();
var first=d.Step(F("0.1"),registry.Current);Check(first.Requests.Count==1&&d.Live.Count==0&&d.Pending.Count==1&&first.Phase==SpawnWavePhase.Spawning,"issued request reserves capacity without inventing live Entity");
var request=d.Pending[0];Check(request.Position.XRaw>=F("2").Raw&&request.Position.XRaw<F("5").Raw&&request.Position.ZRaw>=F("-2").Raw&&request.Position.ZRaw<F("2").Raw,"fixed Box sample respects exclusive maximum");
var issuedSave=d.Save();d.Acknowledge(registry.Create(d),registry.Current);Check(d.Pending.Count==0&&d.Live.Count==1&&d.Frame.Accepted==1&&d.Frame.Events.Any(e=>e.Name=="spawn.accepted"&&e.Target!.Value.Lifetime is not null),"creation acknowledgement captures current full lifetime");
var diagnostic=new SpawnDirector("diagnostic",[new("d",[new("sphere",3,Fix64.Zero,points)])],limits:new(NewPerStep:1));var diagnosticRegistry=new Registry();diagnostic.Step(F("0.1"),diagnosticRegistry.Current);var blockedDiagnostic=diagnostic.Frame.Blocked;diagnostic.Acknowledge(diagnosticRegistry.Create(diagnostic),diagnosticRegistry.Current);Check(blockedDiagnostic.HasFlag(SpawnBlockReason.Budget)&&diagnostic.Frame.Blocked==blockedDiagnostic,"acknowledgement preserves same-step backpressure diagnostics");
d.Step(F("0.1"),registry.Current);d.Acknowledge(registry.Create(d),registry.Current);d.Step(F("0.1"),registry.Current);d.Acknowledge(registry.Create(d),registry.Current);Check(d.Live.Count==3&&d.Frame.Phase==SpawnWavePhase.Clearing,"entry interval and count stop after quota");
d.Step(F("0.1"),registry.Current);Check(d.Frame.Phase==SpawnWavePhase.Clearing&&d.Frame.Requests.Count==0,"Wave waits for actual clear");
registry.Remove(d.Live[0].Entity.Id);d.Step(F("0.1"),registry.Current);Check(d.Frame.Retired==1&&d.Live.Count==2&&d.Frame.Events.Count(e=>e.Name=="spawn.retired")==1,"retired lifetime frees exactly one reservation");
registry.Clear();d.Step(F("0.1"),registry.Current);Check(d.Frame.Phase==SpawnWavePhase.Completed&&d.Frame.Events.Count(e=>e.Name=="wave.completed")==1&&d.Frame.Events.Count(e=>e.Name=="spawn.completed")==1,"last clear completes schedule once");
d.Step(F("0.1"),registry.Current);Check(d.Frame.Events.Count==0&&d.Frame.Phase==SpawnWavePhase.Completed,"completion edge does not repeat");
Check(GameplayEventBatch.FromBytes(first.ToEvents("spawn-test").ToBytes()).Events.SequenceEqual(first.Events),"spawn facts use existing event codec");

var open=new GameplayEventCondition(new(GameplayEventCategory.Custom,"open","pulse"));var allow=new GameplayEventCondition(new(GameplayEventCategory.Custom,"allow","pulse"));
var gated=new SpawnDirector("gated",[new("gated",[new("sphere",2,F("0.1"),points,Condition:allow)],F("0.2"),condition:open)]);
GameplayEventBatch Events(SpawnDirector director,params string[] names)=>new(director.Frame.Tick+1,"game",names.Select(n=>new GameplayEvent(GameplayEventCategory.Custom,n,"pulse")));
gated.Step(F("0.1"),_=>true,Events(gated,"open","allow"));Check(gated.Frame.Phase==SpawnWavePhase.Waiting&&gated.Frame.Blocked.HasFlag(SpawnBlockReason.Delay),"Wave delay cannot be bypassed by event");
gated.Step(F("0.1"),_=>true,Events(gated));Check(gated.Frame.Blocked.HasFlag(SpawnBlockReason.Condition),"Wave start requires current event after delay");
gated.Step(F("0.1"),_=>true,Events(gated,"open"));Check(gated.Frame.Phase==SpawnWavePhase.Spawning&&gated.Pending.Count==0,"start gate latches but entry condition is separate");
gated.Step(F("0.1"),_=>true,Events(gated,"allow"));Check(gated.Pending.Count==2,"due entry backlog catches up under current condition");
Reject(()=>gated.Step(F("0.1"),_=>true,new(1,"game")),"SPAWN_EVENT_TICK");
var saved=gated.Save();gated.Pause();var paused=gated.Save();gated.Step(F("0.25"),_=>false);Check(paused.SequenceEqual(gated.Save())&&gated.Frame.Events.Count==0,"pause freezes clocks RNG requests and live reconciliation");gated.Resume();Check(saved.SequenceEqual(gated.Save()),"resume changes only pause flag");

var burst=new SpawnDirector("burst",[new("burst",[new("a",4,Fix64.Zero,region),new("b",4,Fix64.Zero,region)])],limits:new(Alive:4,Pending:4,NewPerStep:2));registry=new();burst.Step(F("0.25"),registry.Current);Check(burst.Pending.Select(p=>p.Archetype).SequenceEqual(new[]{"a","b"})&&burst.Frame.Blocked.HasFlag(SpawnBlockReason.Budget),"round robin and explicit per-step catch-up budget");burst.Acknowledge(registry.Create(burst),registry.Current);burst.Step(F("0.25"),registry.Current);burst.Acknowledge(registry.Create(burst),registry.Current);burst.Step(F("0.25"),registry.Current);Check(burst.Frame.Requests.Count==0&&burst.Frame.Blocked.HasFlag(SpawnBlockReason.Capacity)&&burst.Frame.Issued==4,"live cap applies backpressure without consuming quota");registry.Clear();burst.Step(F("0.1"),registry.Current);Check(burst.Frame.Retired==4&&burst.Frame.Requests.Count==2,"retirement resumes due spawn work");
var occupied=new SpawnDirector("occupied",[new("one",[new("sphere",2,Fix64.Zero,SpawnRegion.Points([P("2")]))])],limits:new(Alive:2,NewPerStep:2,PlacementAttempts:2));
occupied.Step(F("0.1"),_=>true,canPlace:p=>!p.Reserved.Any(r=>r.Position==p.Candidate.Position));Check(occupied.Pending.Count==1&&occupied.Frame.Issued==1&&occupied.Frame.Blocked.HasFlag(SpawnBlockReason.Placement),"same-batch reservations prevent duplicate placement without losing quota");
var never=new SpawnDirector("never",[Wave()]);saved=never.Save();never.Step(F("0.1"),_=>true,canPlace:_=>false);Check(never.Frame.Issued==0&&never.Pending.Count==0&&!saved.SequenceEqual(never.Save()),"occupied attempts advance deterministic RNG and time but not ticket or quota");
var throwing=new SpawnDirector("throwing",[Wave()]);saved=throwing.Save();try{throwing.Step(F("0.1"),_=>true,canPlace:_=>throw new InvalidOperationException("fixture"));throw new Exception("CALLBACK_ACCEPTED");}catch(InvalidOperationException){Check(saved.SequenceEqual(throwing.Save()),"placement exception retains entire candidate including RNG");}
Reject(()=>throwing.Step(F("0.1"),_=>true,canPlace:_=>{throwing.Pause();return true;}),"SPAWN_REENTRANCY");Check(saved.SequenceEqual(throwing.Save()),"callback reentrancy rejects without publication");

var ack=new SpawnDirector("ack",[new("ack",[new("sphere",2,Fix64.Zero,region)])]);registry=new();ack.Step(F("0.1"),registry.Current);var receipts=registry.Create(ack);saved=ack.Save();var stale=receipts[1] with{Entity=receipts[1].Entity with{Lifetime=new(99,99)}};
Reject(()=>ack.Acknowledge([receipts[0],stale],registry.Current),"SPAWN_ACK_STALE");Check(saved.SequenceEqual(ack.Save())&&ack.Pending.Count==2,"mixed acknowledgement failure publishes no successful prefix");
Reject(()=>ack.Acknowledge([receipts[0],receipts[0]],registry.Current),"SPAWN_ACK");ack.Acknowledge(receipts,registry.Current);Reject(()=>ack.Acknowledge([receipts[0]],registry.Current),"SPAWN_ACK");
var fake=ack.Live[0].Entity;ack.Step(F("0.1"),e=>e.Id!=fake.Id||e.Lifetime!=fake.Lifetime);Check(ack.Frame.Retired==1,"old generation does not remain live when UUID is replaced");

var mixed=new SpawnDirector("mixed",[Wave(1,"first",clear:false),Wave(1,"second")]);registry=new();mixed.Step(F("0.1"),registry.Current);mixed.Acknowledge(registry.Create(mixed),registry.Current);mixed.Step(F("0.1"),registry.Current);Check(mixed.Frame.Wave==1&&mixed.Frame.Phase==SpawnWavePhase.Waiting&&mixed.Live.Count==1,"non-clearing Wave may advance while retaining live actors");mixed.Step(F("0.1"),registry.Current);Check(mixed.Pending.Single().Wave==1,"at most one Wave transition per step");

SpawnDirector Replay()=>new("replay",[new("first",[new("a",5,Fix64.Zero,region),new("b",3,F("0.1"),points)]),Wave(2,"next")],seed:123,limits:new(Alive:4,NewPerStep:2));
var original=Replay();original.Step(F("0.1"),_=>true);var clone=Replay();clone.Restore(original.Save());Check(clone.Save().SequenceEqual(original.Save())&&clone.Frame.Events.Count==0&&clone.Pending.SequenceEqual(original.Pending),"pending snapshot restores exact positions tickets RNG and progress without edges");
var trace=new List<string>();for(int i=0;i<30;i++)
{
    bool alive=i%4!=0;var a=original.Step(F("0.1"),_=>alive);var b=clone.Step(F("0.1"),_=>alive);
    SpawnReceipt[] Receipts(SpawnDirector director)=>director.Pending.Select(p=>new SpawnReceipt(p.Ticket,new(p.Entity,new((int)p.Ticket,1)))).ToArray();
    original.Acknowledge(Receipts(original),_=>true);clone.Acknowledge(Receipts(clone),_=>true);
    if(!original.Save().SequenceEqual(clone.Save())||!original.Frame.Events.SequenceEqual(clone.Frame.Events))throw new Exception("SPAWN_CONTINUATION");trace.Add($"{a.Tick}:{a.Wave}:{a.Phase}:{a.Issued}:{a.Accepted}:{a.Retired}");
}
Check(original.Frame.Phase==SpawnWavePhase.Completed,"saved director continues exact event and placement sequence to completion");
saved=original.Save();var bad=saved.ToArray();bad[^1]^=1;Reject(()=>original.Restore(bad),"SPAWN_SNAPSHOT");Check(saved.SequenceEqual(original.Save()),"corrupt save retains accepted schedule");bad=Resign(saved.AsSpan(0,72).ToArray());Reject(()=>original.Restore(bad),"SPAWN_SNAPSHOT_STATE");bad=saved.ToArray();BitConverter.GetBytes(-1L).CopyTo(bad,40);Resign(bad);Reject(()=>original.Restore(bad),"SPAWN_SNAPSHOT_STATE");Reject(()=>new SpawnDirector("different",[Wave()]).Restore(saved),"SPAWN_SNAPSHOT");
Reject(()=>original.Step(F("0.3"),_=>true),"SPAWN_STEP");Check(Task.Run(()=>{try{original.Save();return false;}catch(GameException e){return e.Code=="SPAWN_THREAD";}}).Result,"single-writer ownership");
Reject(()=>SpawnRegion.Box(P("2"),P("1")),"SPAWN_REGION");Reject(()=>SpawnRegion.Points([]),"SPAWN_REGION");Reject(()=>new SpawnDirector("x",[Wave()],seed:0),"SPAWN_LIMITS");Reject(()=>new SpawnDirector("x",[Wave(),Wave()]),"SPAWN_WAVES");Reject(()=>new SpawnWaveDefinition("x",[new("bad",0,Fix64.Zero,points)]),"SPAWN_ENTRY");

var session=Physics();var physicalDirector=new SpawnDirector("physical",[new("physical",[new("sphere",1,Fix64.Zero,SpawnRegion.Points([P("2")]))])]);physicalDirector.Step(F("0.1"),e=>e.IsCurrent(session));saved=physicalDirector.Save();var physicsBefore=session.Save();
Reject(()=>SpawnPhysics.Acknowledge(session,physicalDirector),"SPAWN_PHYSICS_BOUNDARY");
Reject(()=>SpawnPhysics.QueuePending(session,physicalDirector,r=>Create(r) with{Entity=new(EntityId.Parse("00000000-0000-0000-0000-000000000099"),"bad",[])}),"SPAWN_PHYSICS_CREATION");Check(physicsBefore.SequenceEqual(session.Save())&&saved.SequenceEqual(physicalDirector.Save()),"bad physical factory retains both domains and empty FIFO");
session.Step();Reject(()=>SpawnPhysics.Acknowledge(session,physicalDirector),"SPAWN_ACK_ENTITY");Check(saved.SequenceEqual(physicalDirector.Save()),"failed creation remains pending for retry");
physicalDirector.Step(F("0.1"),e=>e.IsCurrent(session));Check(physicalDirector.Pending.Single().Entity==physicalDirector.Frame.Requests.FirstOrDefault()?.Entity||physicalDirector.Pending.Single().Ticket==1,"retry retains original identity");SpawnPhysics.QueuePending(session,physicalDirector,r=>Create(r));session.Step();SpawnPhysics.Acknowledge(session,physicalDirector);Check(physicalDirector.Live.Single().Entity.IsCurrent(session)&&session.Physics.Bodies.Length==2,"real physical spawn commits and resolves generation handle");
physicalDirector.Step(F("0.1"),e=>e.IsCurrent(session));session.QueueDestroy(physicalDirector.Live.Single().Entity.Lifetime!.Value);session.Step();SpawnPhysics.Acknowledge(session,physicalDirector);physicalDirector.Step(F("0.1"),e=>e.IsCurrent(session));Check(physicalDirector.Frame.Phase==SpawnWavePhase.Completed&&physicalDirector.Live.Count==0,"actual body removal clears physical Wave");
var clearance=Physics();var probeDirector=new SpawnDirector("clearance",[new("c",[new("sphere",2,Fix64.Zero,SpawnRegion.Points([P("2")]))])]);probeDirector.Step(F("0.1"),_=>true,canPlace:p=>SpawnPhysics.IsSphereFree(clearance.PhysicsQueries,p,F("0.25"),_=>F("0.25")));Check(probeDirector.Pending.Count==1,"clearance checks current physics plus earlier reservations");
var overlap=new SpawnPlacementProbe(new(1,request.Entity,"sphere",P("0"),0,0),Array.AsReadOnly(Array.Empty<SpawnRequest>()));Check(!SpawnPhysics.IsSphereFree(clearance.PhysicsQueries,overlap,F("0.25"),_=>F("0.25")),"clearance refuses overlap with existing solid");
File.WriteAllBytes(Path.Combine(output,"director.bin"),original.Save());File.WriteAllBytes(Path.Combine(output,"pending.bin"),issuedSave);File.WriteAllBytes(Path.Combine(output,"physics.bin"),session.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"result.json"),$"{{\"status\":\"passed\",\"checks\":{checks}}}");Console.WriteLine($"Spawn Wave: {checks} checks passed.");
