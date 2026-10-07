using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>Focused acceptance for the new authority/path boundary, not the legacy numeric matrix.</summary>
internal static class ControllerIntegratedChecks
{
    private const long S = Fix64.Scale;
    private static readonly List<string> results = [];
    private static void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException(name); results.Add(name); }
    private static void Held(PhysicsControllerGame game, Action operation, string name)
    {
        var before = game.Save(); bool refused = false;
        try { operation(); } catch (Exception e) when (e is RigidBodyException or EcsException or DevelopmentException) { refused = true; }
        Check(refused && before.AsSpan().SequenceEqual(game.Save()), name);
    }
    private static void Do(PhysicsControllerGame game, DevelopmentCommand command) => game.Execute(command, (score,delta) => checked(score+delta));
    private static void Step(PhysicsControllerGame game, int count = 1) { for (int i=0;i<count;i++) Do(game,new("step",[])); }
    public static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).FirstOrDefault()??throw new ArgumentException("--output required");
        if(Directory.Exists(output)) throw new ArgumentException("new output required"); Directory.CreateDirectory(output);
        string? failure=null;
        try
        {
            if(args.Contains("--resume-integrated",StringComparer.Ordinal))
            {
                string file=args.SkipWhile(a=>a!="--resume-integrated").Skip(1).First(); var game=PhysicsControllerGame.FromSave(File.ReadAllBytes(file));
                Check(game.ControllerProfile==PhysicsControllerProfile.Integrated24,"resume-mode"); Step(game,8); File.WriteAllBytes(Path.Combine(output,"resumed.game"),game.Save()); Check(game.Replay(),"resume-replay");
            }
            else if(args.Contains("--verify-integrated-side",StringComparer.Ordinal))SideResponse();
            else Verify(output);
        }
        catch(Exception e) { failure=e.ToString(); }
        using(var stream=new MemoryStream())
        {
            using(var w=new Utf8JsonWriter(stream,new() { Indented=true }))
            {
                w.WriteStartObject();w.WriteString("status",failure is null?"passed":"failed");w.WriteNumber("processId",Environment.ProcessId);w.WriteNumber("checks",results.Count);
                w.WriteStartArray("results");foreach(string result in results)w.WriteStringValue(result);w.WriteEndArray();
                if(failure is null)w.WriteNull("failure");else w.WriteString("failure",failure);
                w.WriteString("scope","Integrated24 one Rigid Tick, yaw carry/response, Ball/Hinge response, Jump, pending save/replay/resume and atomic refusal. Windows CoreCLR only.");w.WriteEndObject();
            }
            File.WriteAllBytes(Path.Combine(output,"report.json"),stream.ToArray());
        }
        Console.WriteLine($"Integrated24: {results.Count} checks; {failure??"passed"}"); return failure is null?0:1;
    }
    private static void Verify(string output)
    {
        var game=new PhysicsControllerGame(PhysicsControllerProfile.Integrated24);
        Check(game.Capabilities is { Jump:true,Steps:true,YawPlatforms:true,DynamicPush:true,Joints:true,SceneEditing:true },"combined-capabilities");
        var floor=ControllerScene.Entity(100); var floorHandle=game.Handle(floor); var before=game.Observe().Physics;
        Do(game,game.PlatformYawCommand(floor,floorHandle,S/4,32));
        Do(game,PhysicsControllerGame.InputCommand(new(new(S/32,0,0)))); Step(game);
        Do(game,PhysicsControllerGame.InputCommand(new(new(S/32,0,0)))); Step(game);
        var pushed=game.Observe().Physics;
        Check(pushed.Tick==2 && game.IntegratedSession.World.Tick==2,"single-physics-ecs-tick");
        Check(pushed.Bodies.Single(b=>b.State.Definition.Id==100).State.Orientation!=PhysicsQuaternion.Identity,"yaw-floor-real-pose");
        Check(pushed.Bodies.Single(b=>b.State.Definition.Id==2).State.Position.XRaw>before.Bodies.Single(b=>b.State.Definition.Id==2).State.Position.XRaw
            && pushed.Bodies.Single(b=>b.State.Definition.Id==3).State.Velocity.XRaw>0,"joint-chain-push");
        Check(pushed.JointDiagnostics.Length==1 && pushed.JointDiagnostics[0].AnchorErrorRaw<=S/1024,"joint-anchor-budget");
        Check(game.IntegratedSession.PlatformMotions.Single().YawSpeedRaw==S/4 && game.Observe().LocomotionState!.Value.Grounded,"yaw-support-and-saved-rate");
        Check(RigidContactSolver.AngularVelocity(pushed.Bodies.Single(b=>b.State.Definition.Id==100))==default,"ephemeral-yaw-cleared-at-save");
        Do(game,PhysicsControllerGame.InputCommand(new(default,Jump:true))); Step(game);
        Check(!game.Observe().LocomotionState!.Value.Grounded && game.Observe().GroundId==0,"jump-with-yaw-joint-world");
        Check(game.StateInspectJson().Contains("platformYawLaw",StringComparison.Ordinal),"inspect-motion-law");
        Do(game,PhysicsControllerGame.InputCommand(new(new(0,0,S/256))));
        var pending=game.Save(); Check(PhysicsControllerGame.FromSave(pending).Save().AsSpan().SequenceEqual(pending),"pending-full-save");
        File.WriteAllBytes(Path.Combine(output,"pending.game"),pending);
        var expected=PhysicsControllerGame.FromSave(pending); Step(expected,8); File.WriteAllBytes(Path.Combine(output,"expected.game"),expected.Save());
        File.WriteAllText(Path.Combine(output,"expected.sha256"),Convert.ToHexStringLower(SHA256.HashData(expected.Save())));
        Check(expected.Replay(),"integrated-replay");
        Held(game,()=>Do(game,game.PlatformYawCommand(floor,new(floorHandle.Index,floorHandle.Generation+1),S/4,16)),"stale-floor-held");
        Held(game,()=>Do(game,game.PlatformYawCommand(floor,floorHandle,5*S,16)),"excess-yaw-held");
        Held(game,()=>Do(game,game.PlatformYawCommand(game.Observe().Mirror(game.ActorId).Entity,game.Handle(game.Observe().Mirror(game.ActorId).Entity),S/4,16)),"actor-target-held");
        Held(game,()=>Do(game,game.PlatformTargetCommand(floor,new(S/64,0,0),game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==100).State.Orientation)),"manual-plan-conflict-held");
        Do(game,game.BodyDestroyCommand(floor)); Held(game,()=>Step(game),"delete-active-platform-held");
        Do(game,new("clear-commands",[])); Do(game,game.PlatformStopCommand(floor)); Check(game.IntegratedSession.PlatformMotions.Length==0,"stop-motion");
        var offset=Offset(); var session=new IntegratedControllerSession(offset.World,ControllerScene.Bindings(offset.World),ControllerScene.Entity(17),new(17));
        var owner=ControllerScene.Entity(220); session.SetPlatformMotion(owner,session.Get(owner).Handle,new(S/8,0,0),8,S/4);
        var old=session.Physics.Bodies.Single(b=>b.State.Definition.Id==17).State.Position; session.Step();
        Check(session.State.Carry.XRaw==S/64 && session.State.Carry.ZRaw<0 && session.Physics.Bodies.Single(b=>b.State.Definition.Id==17).State.Position!=old,"arbitrary-actor-tangent-carry");
        var a=session.Fork(); var b=IntegratedControllerSession.Load(session.Save()); a.Step(); b.Step(); Check(a.Save().AsSpan().SequenceEqual(b.Save()),"session-resume-exact");
        SideResponse();
        HingeResponse();
        LateFailure();
        var old23=new PhysicsControllerGame(PhysicsControllerProfile.Locomotion23); Check(PhysicsControllerGame.FromSave(old23.Save()).Save().AsSpan().SequenceEqual(old23.Save()),"legacy23-roundtrip");
        var old18=new PhysicsControllerGame(PhysicsControllerProfile.Joint18,editableScene:true); Check(PhysicsControllerGame.FromSave(old18.Save()).Save().AsSpan().SequenceEqual(old18.Save()),"legacy22-roundtrip");
    }
    private static (RigidDynamicsWorld World,uint Actor) Offset()
    {
        var actor=RigidShapeMassProperties.CreateBody(17,S,RigidGeometry.Capsule(S/8,S/4),new(S/4,S/2+S/4096,0),isStatic:true);
        var floor=RigidShapeMassProperties.CreateKinematicBody(220,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default);
        return(new([actor,floor],settings:new(default,0,0,true),kinematicBodies:[17,220],contactManifoldCcd:true),17);
    }
    private static void SideResponse()
    {
        var actor=RigidShapeMassProperties.CreateBody(17,S,RigidGeometry.Capsule(S/8,S/4),new(0,3*S/8+S/4096,0),isStatic:true);
        var floor=RigidShapeMassProperties.CreateKinematicBody(220,S,RigidGeometry.Box(new(S,S/8,S)),new(4*S,2*S,0));
        var sphere=RigidShapeMassProperties.CreateBody(2,S,RigidGeometry.Sphere(S/8),new(5*S+S/8+S/4096,2*S,S/2));
        var world=new RigidDynamicsWorld([actor,floor,sphere],[new(100,PhysicsVector3.UnitY,0)],new(default,0,S/4,true),continuousBodies:[2],kinematicBodies:[17,220],contactManifoldCcd:true);
        var session=new IntegratedControllerSession(world,ControllerScene.Bindings(world),ControllerScene.Entity(17),new(17)); var entity=ControllerScene.Entity(220);
        session.SetPlatformMotion(entity,session.Get(entity).Handle,floor.State.Position,1,S/4);
        var step=session.Step(); var body=session.Physics.Bodies.Single(b=>b.State.Definition.Id==2);
        Check(step.Dynamics.Events.Any(e=>e.Contact.BodyA==220||e.Contact.BodyB==220)&&body.State.Velocity.XRaw>0,"rotating-floor-dynamic-impulse");
        Check(body.State.AngularMomentum!=default,"rotating-floor-angular-friction-response");
    }
    private static void HingeResponse()
    {
        var source=ControllerScene.Integrated();var initial=source.Physics;
        var hinge=new JointDefinition(10,JointKind.Hinge,2,3,new(S/8,0,0),new(-S/8,0,0),
            PhysicsVector3.UnitY,PhysicsVector3.UnitY,PhysicsVector3.UnitX,PhysicsVector3.UnitX);
        var world=new RigidDynamicsWorld(initial.Bodies,settings:initial.Settings,joints:[hinge],continuousBodies:[2,3],kinematicBodies:[1,100],contactManifoldCcd:true);
        var session=new IntegratedControllerSession(world,ControllerScene.Bindings(world),ControllerScene.Entity(1),new(1));var floor=ControllerScene.Entity(100);
        session.SetPlatformMotion(floor,session.Get(floor).Handle,default,8,S/4);
        session.SetInput(session.ControllerHandle,new(new(S/32,0,0)));session.Step();
        session.SetInput(session.ControllerHandle,new(new(S/32,0,0)));session.Step();var actual=session.Physics;
        Check(actual.Bodies.Single(b=>b.State.Definition.Id==3).State.Velocity.XRaw>0
            && actual.JointDiagnostics.Single().AnchorErrorRaw<=S/1024 && actual.JointDiagnostics.Single().AxisErrorRaw<=S/1024,"hinge-push-with-yaw-floor");
    }
    private static void LateFailure()
    {
        var world=Offset().World;var entity=ControllerScene.Entity(17);var floor=ControllerScene.Entity(220);
        var session=new IntegratedControllerSession(world,ControllerScene.Bindings(world),entity,new(17),systems:[new("late",usesRandom:true)]);
        session.SetPlatformMotion(floor,session.Get(floor).Handle,new(S/16,0,0),8,S/4);session.SetInput(session.ControllerHandle,new(new(S/256,0,0)));
        var before=session.Save();bool refused=false;
        try{session.Step([new("late",c=>{_=c.NextRandomUInt32();throw new EcsException("TEST_LATE");})]);}catch(EcsException){refused=true;}
        Check(refused&&session.Save().AsSpan().SequenceEqual(before),"late-ecs-rng-full-held");
        var loaded=IntegratedControllerSession.Load(before);EcsSystemInvocation[] invocation=[new("late",c=>_=c.NextRandomUInt32())];session.Step(invocation);loaded.Step(invocation);
        Check(session.Save().AsSpan().SequenceEqual(loaded.Save()),"late-retry-exact");session.Restore(before);Check(session.Save().AsSpan().SequenceEqual(before),"restore-pending-motion-input");
        world.SetKinematicTargets([new(220,new(S/64,0,0),PhysicsQuaternion.Identity)]);bool initialRefused=false;
        try{_=new IntegratedControllerSession(world,ControllerScene.Bindings(world),entity,new(17));}catch(EcsException e){initialRefused=e.Code=="INTCTL_INITIAL_TARGETS_USE_SESSION_API";}
        Check(initialRefused&&world.PendingKinematicTargets.Length==1,"initial-manual-target-explicit-refusal");
    }
}
