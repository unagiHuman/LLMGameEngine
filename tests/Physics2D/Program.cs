using System.Security.Cryptography;
using System.Buffers.Binary;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;

if(args.Length!=1)throw new ArgumentException("new-output");string output=Path.GetFullPath(args[0]);GameFormat.NewDirectory(output);int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
void Bad(string code,Action action){try{action();throw new Exception("ACCEPTED "+code);}catch(Exception e)when(e is GameException g&&g.Code==code||e is RigidBodyException r&&r.Code==code){Check(true,code);}}
const long S=Fix64.Scale;
Bad("PHYSICS2D_CAPACITY",()=>Physics2DScene.Create([]));
var scene=Physics2DSamples.Create();var actor=scene.Character;
Check(scene.State.Grounded&&scene.State.Ground?.Entity==Physics2DSamples.Id(3),"initial character stands on translating platform");
scene.SetKinematicTargets([new(scene.Resolve(Physics2DSamples.Id(3)),new(-5*S/2+S/128,S/8))]);
var carry=scene.Step();Check(carry.Character.Carry.XRaw==S/128&&carry.Character.Displacement.XRaw==S/128,"platform translation carries character in XY");
long firstX=scene.Get(actor).Position.XRaw;var trace=new List<string>();var kinds=new HashSet<TriggerEventKind>();bool airborne=false,landed=false,blocked=false,factsValid=true;int factCount=0;
for(int i=0;i<155;i++)
{
    scene.SetInput(actor,new(S/32,i==3));var step=scene.Step();if(i==3)airborne=!step.Character.Grounded&&step.Character.VerticalSpeedRaw>0;if(i>3&&airborne&&step.Character.Grounded)landed=true;
    foreach(var e in step.Triggers)if(e.A.Entity==Physics2DSamples.Id(4)||e.B.Entity==Physics2DSamples.Id(4))kinds.Add(e.Kind);
    var facts=GameplayEventAdapters.Physics2D(scene,step);factCount+=facts.Length;factsValid&=facts.All(f=>f.Category==GameplayEventCategory.PhysicsTrigger&&f.Name=="physics.trigger"&&f.SourceTick==scene.Tick&&(f.Source?.Id==actor.Entity||f.Target?.Id==actor.Entity));
    if(step.Hits.Any(h=>h.Target.Entity==Physics2DSamples.Id(5)))blocked=true;
    trace.Add($"{scene.Tick}:{scene.Get(actor).Position.XRaw}:{scene.Get(actor).Position.YRaw}:{scene.State.VerticalSpeedRaw}:{scene.State.Grounded}:{string.Join(',',step.Triggers.Select(e=>e.Kind))}");
}
Check(airborne&&landed,"jump leaves support and lands again");Check(kinds.SetEquals([TriggerEventKind.Enter,TriggerEventKind.Stay,TriggerEventKind.Exit]),"non-blocking trigger emits Enter Stay Exit");
Check(blocked&&scene.Get(actor).Position.XRaw< S&&scene.Get(actor).Position.XRaw>firstX,"wall blocks capsule after horizontal movement");
Check(factCount>2&&factsValid,"2D triggers feed common gameplay facts with full current entity lifetimes");Bad("EVENT_PHYSICS_TICK",()=>GameplayEventAdapters.Physics2D(scene,carry));
var query=Physics2DSamples.Create();var qa=query.Character;var beforeQuery=query.Save();
var rays=query.RaycastAll(Physics2DSamples.V("-4","0.75"),new(S,0),Fix64.FromInt64(8));
Check(rays.Any(h=>h.Target==qa)&&rays.Any(h=>h.Target.Entity==Physics2DSamples.Id(4)),"ray includes character and triggers by default");
var solid=query.RaycastAll(Physics2DSamples.V("-4","0.75"),new(S,0),Fix64.FromInt64(8),new(1,uint.MaxValue,false,qa));
Check(solid.Length==2&&solid[0].Target.Entity==Physics2DSamples.Id(5)&&solid[0].Normal==new PhysicsVector2(-S,0),"ray source exclusion and trigger filtering preserve planar outward normal");
var small=Physics2DShape.Circle(Fix64.FromRaw(S/8));var overlap=query.OverlapAll(small,Physics2DSamples.V("-1","0.75"),filter:new(1,2));
Check(overlap.Length==1&&overlap[0].Target.Entity==Physics2DSamples.Id(4)&&overlap[0].Point==default&&overlap[0].Normal==default,"overlap returns identity without inventing penetration witnesses");
Check(query.OverlapAll(small,Physics2DSamples.V("-1","0.75"),filter:new(1,2,false)).Length==0,"solid-only overlap excludes trigger");
var cast=query.ShapeCastAll(Physics2DShape.Circle(Fix64.FromRaw(S/4)),Physics2DSamples.V("0.9","0.75"),new(S/8,0),filter:new(1,uint.MaxValue,false,qa));
Check(cast.Length==1&&cast[0].Target.Entity==Physics2DSamples.Id(5)&&cast[0].FractionRaw>0&&cast[0].FractionRaw<S,"circle cast reaches the wall within the finite XY translation");
var ninety=new PhysicsRotation2D(3037000500,3037000500);
var rotated=query.ShapeCastAll(Physics2DShape.Box(new(S/8,S/4)),Physics2DSamples.V("0.925","0.75"),new(S/8,0),ninety,new(1,uint.MaxValue,false,qa));
var nativeQuery=MutableControllerSession.Load(beforeQuery.AsSpan(12,beforeQuery.Length-44)).Physics;
var nativeRotated=nativeQuery.Queries.ShapeCastAll(RigidQueryShape.Box(new(Fix64.Parse("0.925").Raw,3*S/4,0),new(S/8,S/4,4*S),new(0,0,ninety.SinHalfRaw,ninety.CosHalfRaw)),new(S/8,0,0),RigidQueryFilter.Excluding(1));
Check(rotated.Length==1&&nativeRotated.Length==1&&rotated[0].FractionRaw==nativeRotated[0].FractionRaw&&rotated[0].Normal==new PhysicsVector2(nativeRotated[0].Normal.XRaw,nativeRotated[0].Normal.YRaw)&&nativeRotated[0].Normal.ZRaw==0&&Int128.Abs((Int128)rotated[0].FractionRaw-3*S/5)<=4096,"rotated box cast retains backend proximity witness without claiming an exact face normal");
Check(query.Save().SequenceEqual(beforeQuery),"queries leave the full snapshot unchanged");
Bad("PHYSICS2D_ROTATION",()=>query.OverlapAll(small,default,default(PhysicsRotation2D)));
Bad("PHYSICS2D_HANDLE",()=>query.Get(actor));Bad("PHYSICS2D_CHARACTER",()=>query.SetInput(query.Resolve(Physics2DSamples.Id(2)),new(0)));
Bad("CONTROLLER_INPUT",()=>query.SetInput(qa,new(S/32+1)));Check(query.Save().SequenceEqual(beforeQuery),"invalid input keeps accepted bytes");
Bad("PHYSICS2D_TARGET",()=>query.SetKinematicTargets([new(qa,default)]));
Bad("KINEMATIC_TARGET_DISTANCE",()=>query.SetKinematicTargets([new(query.Resolve(Physics2DSamples.Id(3)),new(100*S,0))]));
Check(query.Save().SequenceEqual(beforeQuery),"failed target batch leaves input targets and world intact");
var crush=Physics2DScene.Create([..Physics2DSamples.Definitions(),new(Physics2DSamples.Id(8),Physics2DShape.Box(Physics2DSamples.V("0.75","0.125")),Physics2DSamples.V("-2.5","1.45")){Layer=8}]);
crush.SetInput(crush.Character,new(S/64,true));crush.SetKinematicTargets([new(crush.Resolve(Physics2DSamples.Id(3)),new(-5*S/2,S/4))]);byte[] preCrush=crush.Save();
Bad("CONTROLLER_CARRY_BLOCKED",()=>crush.Step());Check(crush.Tick==0&&crush.Save().SequenceEqual(preCrush)&&crush.PendingInput is{Jump:true},"failed physical tick keeps world trigger history input and future targets");
crush.SetKinematicTargets([]);crush.ClearInput();crush.Step();Check(crush.Tick==1&&crush.State.Grounded,"owner can correct a rejected platform move and continue");
query.SetInput(qa,new(S/64,true));query.SetKinematicTargets([new(query.Resolve(Physics2DSamples.Id(3)),new(-5*S/2+S/128,S/8))]);
byte[] pending=query.Save();var resumed=Physics2DScene.Load(pending);
Check(resumed.Save().SequenceEqual(pending)&&resumed.PendingInput==query.PendingInput,"snapshot retains pending input and platform target");
Check(!resumed.IsAlive(qa)&&resumed.Character.Entity==qa.Entity,"loaded owner requires fresh handles while retaining stable entity identity");
query.Step();resumed.Step();Check(query.Save().SequenceEqual(resumed.Save()),"pending jump and carry continue byte-identically after loading");
for(int i=0;i<12;i++){query.SetInput(query.Character,new(S/64));resumed.SetInput(resumed.Character,new(S/64));query.Step();resumed.Step();}
Check(query.Save().SequenceEqual(resumed.Save()),"multi-tick continuation preserves complete controller and trigger history");
byte[] corrupt=query.Save();corrupt[^1]^=1;var accepted=query.Save();Bad("PHYSICS2D_SNAPSHOT",()=>query.Restore(corrupt));Check(query.IsAlive(qa)&&query.Save().SequenceEqual(accepted),"failed restore preserves handle and complete old world");
query.Restore(pending);Check(!query.IsAlive(qa)&&query.Save().SequenceEqual(pending),"successful restore invalidates old handles and installs exact saved bytes");
var escape=MutableControllerSession.Load(pending.AsSpan(12,pending.Length-44));escape.SetInput(escape.ControllerHandle,new(new(0,0,S/64)));byte[] escaped=Wrap(escape.Save());
Bad("PHYSICS2D_PLANAR",()=>query.Restore(escaped));Check(query.Save().SequenceEqual(pending),"valid 3D pending Z input is refused without truncating it");
Bad("PHYSICS2D_ENTITY",()=>Physics2DScene.Create([Physics2DSamples.Definitions()[0],Physics2DSamples.Definitions()[0]]));
Bad("PHYSICS2D_CHARACTER_COUNT",()=>Physics2DScene.Create([Physics2DSamples.Definitions()[1]]));
Bad("PHYSICS2D_CHARACTER",()=>Physics2DScene.Create([Physics2DSamples.Definitions()[0] with{Shape=small}]));
Bad("PHYSICS2D_MODE",()=>Physics2DScene.Create([Physics2DSamples.Definitions()[0],Physics2DSamples.Definitions()[1] with{Mode=(Physics2DBodyMode)999}]));
bool wrongThread=false;var worker=new Thread(()=>{try{_=query.Tick;}catch(GameException e)when(e.Code=="PHYSICS2D_THREAD"){wrongThread=true;}});worker.Start();worker.Join();Check(wrongThread,"owner rejects cross-thread access");
File.WriteAllBytes(Path.Combine(output,"pending.bin"),pending);File.WriteAllBytes(Path.Combine(output,"continued.bin"),resumed.Save());
File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllBytes(Path.Combine(output,"scene.bin"),scene.Save());
Console.WriteLine($"Physics2D: {checks} checks passed.");
static byte[] Wrap(byte[] nested){var b=new byte[nested.Length+44];"PHYS2D01"u8.CopyTo(b);BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8),nested.Length);nested.CopyTo(b,12);SHA256.HashData(b.AsSpan(0,b.Length-32)).CopyTo(b,b.Length-32);return b;}
