using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Simulation;

if (args.Length != 1) throw new ArgumentException("new-output"); string output=Path.GetFullPath(args[0]);GameFormat.NewDirectory(output);int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
void Bad(string code,Action action){try{action();throw new Exception("ACCEPTED "+code);}catch(GameException e)when(e.Code==code){Check(true,code);}}
bool Near(Vector3 a,Vector3 b,float epsilon=1e-4f)=>Vector3.Distance(a,b)<epsilon;
var map=new InputActionMap(CameraRigController.DefaultBindings);InputActionSnapshot Idle()=>map.TakeSnapshot();
InputActionSnapshot Look(int x,int y=0,bool release=false,bool cancel=false){map.Submit(new(InputSource.Mouse,"mouse","right",1));map.Submit(new(InputSource.Mouse,"mouse","delta-x",x));map.Submit(new(InputSource.Mouse,"mouse","delta-y",y));if(release)map.Submit(new(InputSource.Mouse,"mouse","right",0));if(cancel)map.Cancel();return map.TakeSnapshot();}
var settings=new CameraRigSettings{TargetOffset=Vector3.Zero,PositionHalfLife=.1f,HeadingHalfLife=.1f};var rig=new CameraRigController(settings);byte[] empty=rig.Save();
rig.Restore(empty);Check(rig.Frame is null&&rig.Save().SequenceEqual(empty),"empty state roundtrip");Check(rig.Update(CameraRigMode.Orbit,null,Idle(),0) is null,"no target before initialization is explicit");
foreach(var invalid in new[]{settings with{Distance=0},settings with{MinimumPitch=-MathF.PI/2},settings with{RadiansPerPixel=float.NaN},settings with{FollowOffset=Vector3.Zero},settings with{LookAction=settings.ZoomAction}})Bad("CAMERA_RIG_SETTINGS",()=>new CameraRigController(invalid));
var target=new CameraTargetPose(Vector3.Zero);var follow=rig.Update(CameraRigMode.Follow,target,Idle(),0)!;
Check(follow.Cut&&Near(follow.Eye,settings.FollowOffset)&&Near(follow.Forward,Vector3.Normalize(-settings.FollowOffset)),"follow uses authored world offset");
follow=rig.Update(CameraRigMode.Follow,target with{Position=new(8,0,0),HeadingRadians=1},Look(90),.1f)!;
Check(!follow.Cut&&Near(follow.Eye,settings.FollowOffset+new Vector3(4,0,0)),"follow half-life and automatic offset ignore manual orbit input");map.Cancel();
rig.Cut();follow=rig.Update(CameraRigMode.Follow,target with{Position=new(8,0,0)},Idle(),0)!;Check(follow.Cut&&Near(follow.Eye,settings.FollowOffset+new Vector3(8,0,0)),"explicit cut removes target lag");
var fps=rig.Update(CameraRigMode.FirstPerson,target with{Position=new(2,3,4),HeadingRadians=MathF.PI/2},Idle(),0)!;
Check(fps.Cut&&Near(fps.Eye,new(2,3,4))&&Near(fps.Forward,Vector3.UnitX),"FPS anchors exactly to target and heading");
fps=rig.Update(CameraRigMode.FirstPerson,target with{Position=new(2,4,4),HeadingRadians=MathF.PI/2},Look(100),0)!;
Check(fps.Eye.Y==4&&fps.Forward.Z>.38f,"FPS follows target height without dt-scaled mouse look");map.Cancel();
var a=new CameraRigController(settings);var b=new CameraRigController(settings);var packet=Look(40,10,release:true);
var pa=a.Update(CameraRigMode.Orbit,target,packet,0)!;var pb=b.Update(CameraRigMode.Orbit,target,packet,.1f)!;
Check(Near(pa.Eye,pb.Eye)&&Near(pa.Forward,pb.Forward),"released short drag survives and is independent of dt");
var prior=pa;pa=a.Update(CameraRigMode.Orbit,target,Look(100,20,cancel:true),0)!;Check(Near(pa.Eye,prior.Eye),"cancelled look is ignored");
pa=a.Update(CameraRigMode.Orbit,target,Look(0,1000000),0)!;Check(pa.Forward.Y<-.99f&&pa.Forward.Y>-.99999f,"orbit pitch stops before the pole");map.Cancel();
var normal=new CameraRigController(settings with{PositionHalfLife=0,HeadingHalfLife=0});var orb=normal.Update(CameraRigMode.Orbit,target,Idle(),0)!;
var headingIgnored=normal.Update(CameraRigMode.Orbit,target with{HeadingRadians=1.5f},Idle(),0)!;Check(Near(orb.Eye,headingIgnored.Eye),"orbit ignores target heading");
var tps=normal.Update(CameraRigMode.ThirdPerson,target with{HeadingRadians=MathF.PI/2},Idle(),0)!;
Check(tps.Eye.X< -5&&tps.Eye.Z>.49f&&Near(tps.Forward,Vector3.Normalize(-tps.Eye)),"TPS follows facing with a shoulder offset");
var top=normal.Update(CameraRigMode.TopDown,target,Idle(),0)!;Check(Near(top.Eye,new(0,12,0))&&top.Forward==-Vector3.UnitY&&Near(top.Up,-Vector3.UnitZ),"top-down has a stable north and no pole singularity");
map.Submit(new(InputSource.Mouse,"mouse","wheel",120));var zoomed=normal.Update(CameraRigMode.TopDown,target,Idle(),0)!;
Check(zoomed.ZoomScale<1&&zoomed.ActualDistance<top.ActualDistance,"top-down wheel zoom is bounded and explicit");
var rotated=normal.Update(CameraRigMode.TopDown,target,Look(100,10000),0)!;Check(rotated.Forward==-Vector3.UnitY&&!Near(rotated.Up,top.Up),"top-down rotates north but keeps vertical view");map.Cancel();
var authored=ForwardCamera.Create(new(4,4,8),Vector3.Zero,new(5,8,4),Vector3.Zero)with{JitterPixels=new(.2f,.1f)};var lens=new CameraLens();
var projected=lens.Apply(authored,orb,16f/9);Check(projected.LightViewProjection==authored.LightViewProjection&&projected.Exposure==authored.Exposure&&projected.JitterPixels==Vector2.Zero,"lens preserves lighting and explicitly resets projection jitter");
Check(ScreenRay.TryCreate(projected,new(639.5f,359.5f),new(0,0,1280,720),out var ray)&&Near(ray.Direction,orb.Forward),"perspective center ray follows rig forward");
var ortho=new CameraLens(Orthographic:true);var topCamera=ortho.Apply(authored,top,16f/9);var zoomCamera=ortho.Apply(authored,zoomed,16f/9);
Check(topCamera.Orthographic&&zoomCamera.ViewProjection.M11>topCamera.ViewProjection.M11,"orthographic zoom changes visible scale");
ScreenRay.TryCreate(topCamera,new(100,100),new(0,0,1280,720),out var r1);ScreenRay.TryCreate(topCamera,new(1000,600),new(0,0,1280,720),out var r2);
Check(Near(r1.Direction,r2.Direction)&&!Near(r1.Origin,r2.Origin),"orthographic rays are parallel with distinct origins");
Bad("CAMERA_LENS",()=>new CameraLens(Near:1,Far:1).Apply(authored,orb,1));Bad("CAMERA_LENS",()=>lens.Apply(authored,orb,0));
var upRig=new CameraRigController(settings with{FollowOffset=new(0,5,0)});var vertical=upRig.Update(CameraRigMode.Follow,target,Idle(),0)!;lens.Apply(authored,vertical,1).Validate();Check(MathF.Abs(Vector3.Dot(vertical.Up,vertical.Forward))<1e-6,"vertical follow receives a finite orthogonal up");
var graph=new SceneGraph();graph.Create("parent",Matrix4x4.CreateTranslation(2,0,0));graph.Create("child",Matrix4x4.CreateRotationY(-MathF.PI/2)*Matrix4x4.CreateTranslation(1,2,3),"parent");
var fromGraph=CameraTargetPose.FromWorld(graph.Get("child").WorldTransform,"child",7);Check(Near(fromGraph.Position,new(3,2,3))&&Math.Abs(fromGraph.HeadingRadians-MathF.PI/2)<1e-5f,"target pose reads real hierarchical world transform");
Bad("CAMERA_TARGET_HEADING",()=>CameraTargetPose.FromWorld(Matrix4x4.CreateScale(0)));
byte[] accepted=normal.Save();var old=normal.Frame!;
foreach(var invalid in new[]{target with{Position=new(float.NaN,0,0)},target with{Lifetime=-1},target with{Identity="\ud800"}})Bad("CAMERA_TARGET",()=>normal.Update(CameraRigMode.Orbit,invalid,Idle(),0));
Bad("CAMERA_DELTA_TIME",()=>normal.Update(CameraRigMode.Orbit,target,Idle(),.26f));Bad("CAMERA_RIG_MODE",()=>normal.Update((CameraRigMode)99,target,Idle(),0));
Check(normal.Save().SequenceEqual(accepted),"invalid inputs preserve all saved state");
var missing=normal.Update(CameraRigMode.TopDown,null,Look(200),.1f)!;Check(!missing.HasTarget&&missing.Eye==old.Eye,"target loss retains last pose without consuming look into state");map.Cancel();
var reacquired=normal.Update(CameraRigMode.TopDown,target with{Position=new(20,0,0)},Idle(),0)!;Check(reacquired.Cut&&reacquired.Eye.X==20,"reacquisition cuts to current target");
var replaced=normal.Update(CameraRigMode.TopDown,target with{Position=new(30,0,0),Lifetime=1},Idle(),0)!;Check(replaced.Cut&&replaced.Eye.X==30,"lifetime changes cannot smooth through a retired owner");
var shorter=normal.Update(CameraRigMode.Orbit,target,Idle(),.1f,p=>new(p.Eye.Length()/2))!;
Check(shorter.Obstructed&&Math.Abs(shorter.ActualDistance-shorter.DesiredDistance/2)<1e-5&&shorter.ZoomScale==1,"obstruction shortens distance without changing requested zoom");
accepted=normal.Save();Bad("CAMERA_OBSTRUCTION_RESULT",()=>normal.Update(CameraRigMode.Orbit,target,Look(100),0,_=>new(-1)));map.Cancel();
try{normal.Update(CameraRigMode.Orbit,target,Idle(),0,_=>throw new Exception("probe-fault"));}catch(Exception e)when(e.Message=="probe-fault"){Check(normal.Save().SequenceEqual(accepted),"failed external probe does not publish angles/pivot/frame");}
Bad("CAMERA_RIG_REENTRANT",()=>normal.Update(CameraRigMode.Orbit,target,Idle(),0,p=>{normal.Cut();return new(p.Eye.Length());}));Check(normal.Save().SequenceEqual(accepted),"reentrant probe leaves saved state intact");
var loaded=new CameraRigController(settings with{PositionHalfLife=0,HeadingHalfLife=0});loaded.Restore(accepted);Check(loaded.Save().SequenceEqual(accepted),"camera snapshot roundtrip preserves exact floating-point state");
var continuing=Look(23,-17);normal.Update(CameraRigMode.Orbit,target with{Position=new(1,2,3)},continuing,.1f);loaded.Update(CameraRigMode.Orbit,target with{Position=new(1,2,3)},continuing,.1f);
Check(normal.Save().SequenceEqual(loaded.Save()),"restored camera continues through identical input");map.Cancel();
byte[] corrupt=accepted.ToArray();corrupt[^1]^=1;Bad("CAMERA_SNAPSHOT_HASH",()=>loaded.Restore(corrupt));
corrupt=accepted.ToArray();corrupt[0]^=1;Bad("CAMERA_SNAPSHOT_VERSION",()=>loaded.Restore(corrupt));Bad("CAMERA_SNAPSHOT_BOUNDS",()=>loaded.Restore(new byte[2]));
Bad("CAMERA_SNAPSHOT_SETTINGS",()=>new CameraRigController(settings with{PositionHalfLife=.2f}).Restore(accepted));
corrupt=accepted.ToArray();corrupt[40]=2;SHA256.HashData(corrupt.AsSpan(0,corrupt.Length-32)).CopyTo(corrupt.AsSpan(corrupt.Length-32));Bad("CAMERA_SNAPSHOT_FORMAT",()=>loaded.Restore(corrupt));
Exception? threadError=null;var thread=new Thread(()=>{try{normal.Cut();}catch(Exception e){threadError=e;}});thread.Start();thread.Join();Check(threadError is GameException{Code:"CAMERA_RIG_THREAD"},"camera updates have a single writer");

Fix64 F(string n)=>Fix64.Parse(n);PhysicsVector3 P(string x,string y,string z)=>new(F(x).Raw,F(y).Raw,F(z).Raw);
EcsEntityDefinition E(int id)=>new(EntityId.Parse("00000000-0000-0000-0000-"+id.ToString("D12")),"body",[]);
ForwardMaterial M(string id)=>new(id,Vector4.One,0,.5f,[255,255,255,255],new string('0',64),"CameraTests");
var physical=PrimitiveScene.CreateWithCollision([
    new(E(1),PrimitiveFactory.Sphere("self",F("0.25")),M("self"),P("0","1","0"),isStatic:true),
    new(E(2),PrimitiveFactory.Box("wall",F("4"),F("4"),F("0.5")),M("wall"),P("0","1","3"),isStatic:true),
    new(E(3),PrimitiveFactory.Box("trigger",F("4"),F("4"),F("0.5")),M("trigger"),P("0","1","1"),isStatic:true)
],new([new(3,1,uint.MaxValue,true)]),settings:new(default)).Session.Physics;
byte[] before=physical.Save();var probe=new CameraObstructionProbe(new(0,1,0),new(0,1,6),.25f,.02f);
var hit=CameraPhysicsObstruction.Resolve(physical,probe,RigidQueryFilter.Excluding(1));Check(Math.Abs(hit.Distance-2.48f)<.0001&&!hit.StartedInside,"sphere camera stops before solid wall and excludes self/trigger");
hit=CameraPhysicsObstruction.Resolve(physical,probe,RigidQueryFilter.Excluding(1,includeTriggers:true));Check(Math.Abs(hit.Distance-.48f)<.0001,"explicit trigger inclusion changes the first obstruction");
hit=CameraPhysicsObstruction.Resolve(physical,probe);Check(hit.Distance==0&&hit.StartedInside,"initial overlap is explicit rather than certified safe");
var clear=probe with{Pivot=new(5,1,0),Eye=new(5,1,6)};hit=CameraPhysicsObstruction.Resolve(physical,clear);Check(hit.Distance==6&&!hit.StartedInside,"clear path retains requested distance");
Bad("CAMERA_PHYSICS_BOUNDS",()=>CameraPhysicsObstruction.Resolve(physical,probe with{Radius=.1f}));Bad("CAMERA_PHYSICS_BOUNDS",()=>CameraPhysicsObstruction.Resolve(physical,probe with{Eye=new(0,1,65)}));
Check(physical.Save().SequenceEqual(before),"camera sweeps never mutate physics or pending state");
File.WriteAllBytes(Path.Combine(output,"camera.bin"),normal.Save());File.WriteAllBytes(Path.Combine(output,"physics.bin"),before);
Console.WriteLine($"Camera rigs: {checks} checks passed.");
