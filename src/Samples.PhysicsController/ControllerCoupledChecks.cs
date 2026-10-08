using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>Focused checks for shared authority, actual support and owned pending state.</summary>
internal static class ControllerCoupledChecks
{
    private const long S=Fix64.Scale;
    private static readonly List<string> results=[];
    private static EntityId E(uint id)=>ControllerScene.Entity(id);
    private static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);results.Add(name);}
    private static void Do(PhysicsControllerGame game,DevelopmentCommand command)=>game.Execute(command,(score,delta)=>checked(score+delta));
    private static void Step(PhysicsControllerGame game,int count=1){for(int i=0;i<count;i++)Do(game,new("step",[]));}
    private static ContactBody Body(PhysicsControllerGame game,uint id)=>game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==id);
    private static void Held(PhysicsControllerGame game,Action action,string name)
    {var bytes=game.Save();bool refused=false;try{action();}catch(Exception e)when(e is EcsException or RigidBodyException or DevelopmentException){refused=true;}Check(refused&&bytes.AsSpan().SequenceEqual(game.Save()),name);}
    private static CoupledControllerSession Session(EcsSystemDefinition[]? systems=null)
    {
        var a=RigidShapeMassProperties.CreateKinematicBody(17,S,RigidGeometry.Capsule(S/8,S/4),new(S/4,S/2+S/4096,S/4));
        var b=RigidShapeMassProperties.CreateKinematicBody(18,S,RigidGeometry.Capsule(S/8,S/4),new(-S/2,S/2+S/4096,S/4));
        var c=RigidShapeMassProperties.CreateKinematicBody(19,S,RigidGeometry.Capsule(S/8,S/4),new(4*S+S/4,S/2+S/4096,0));
        var floor=RigidShapeMassProperties.CreateKinematicBody(220,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default);
        var support=RigidShapeMassProperties.CreateBody(230,16*S,RigidGeometry.Box(new(S,S/8,S)),new(4*S,0,0));
        support=support with{State=support.State with{Velocity=new(S/4,0,0)}};
        var world=new RigidDynamicsWorld([a,b,c,floor,support],settings:new(default,0,0,true),continuousBodies:[230],kinematicBodies:[17,18,19,220],contactManifoldCcd:true);
        return new(world,ControllerScene.Bindings(world),[new(E(19),new(19)),new(E(17),new(17)),new(E(18),new(18))],systems:systems);
    }
    public static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).FirstOrDefault()??throw new ArgumentException("--output required");
        if(Path.Exists(output))throw new ArgumentException("new output required");Directory.CreateDirectory(output);string? failure=null;
        try
        {
            if(args.Contains("--resume-coupled",StringComparer.Ordinal))
            {var file=args.SkipWhile(a=>a!="--resume-coupled").Skip(1).First();var game=PhysicsControllerGame.FromSave(File.ReadAllBytes(file));Check(game.ControllerProfile==PhysicsControllerProfile.Coupled26,"resume-profile");Step(game,8);File.WriteAllBytes(Path.Combine(output,"resumed.game"),game.Save());Check(game.Replay(),"resume-replay");}
            else Verify(output);
        }
        catch(Exception e){failure=e.ToString();}
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
        {w.WriteStartObject();w.WriteString("status",failure is null?"passed":"failed");w.WriteNumber("processId",Environment.ProcessId);w.WriteNumber("checks",results.Count);w.WriteStartArray("results");foreach(var name in results)w.WriteStringValue(name);w.WriteEndArray();if(failure is null)w.WriteNull("failure");else w.WriteString("failure",failure);w.WriteString("scope","Coupled26 shared Tick, vector angular support, finite Dynamic support, pending roster save and atomic boundaries. Windows CoreCLR targeted checks.");w.WriteEndObject();}
        File.WriteAllBytes(Path.Combine(output,"report.json"),stream.ToArray());Console.WriteLine($"Coupled26: {results.Count} checks; {failure??"passed"}");return failure is null?0:1;
    }
    private static void Verify(string output)
    {
        var game=new PhysicsControllerGame(Session());var floor=E(220);var dynamicFloor=E(230);
        Check(game.SupportsCoupledControllers&&game.Observe().CoupledControllers.Select(c=>c.Settings.BodyId).SequenceEqual(new uint[]{17,18,19}),"arbitrary-sorted-roster");
        Check(game.CoupledSession.Controllers.All(c=>c.State.Grounded)&&game.CoupledSession.Controllers.Single(c=>c.Settings.BodyId==19).State.GroundId==230,"initial-dynamic-support");
        Do(game,game.PlatformAngularCommand(floor,game.Handle(floor),new(S/8,S/8,S/8),16));
        foreach(uint id in new uint[]{17,18,19})Do(game,game.ControllerInputCommand(E(id),game.Handle(E(id)),new(new(0,0,(id-16)*S/2048))));
        Check(game.CoupledSession.PendingInputCount==3,"three-independent-pending-inputs");var before=game.Observe().Physics;Step(game);
        var q=Body(game,220).State.Orientation;var rows=game.CoupledSession.Controllers;
        Check(game.Tick==1&&game.CoupledSession.World.Tick==1&&rows.All(c=>c.PendingInput is null),"one-rigid-one-ecs-tick-consumes-all");
        Check(q.XRaw!=0&&q.YRaw!=0&&q.ZRaw!=0&&RigidContactSolver.AngularVelocity(Body(game,220))==default,"real-xyz-pose-ephemeral-rate-cleared");
        Check(rows.Where(c=>c.Settings.BodyId!=19).All(c=>c.State.Carry!=default&&c.State.Grounded),"both-rotating-floor-supports");
        Check(!Body(game,230).IsStatic&&Body(game,230).State.Position.XRaw>before.Bodies.Single(b=>b.State.Definition.Id==230).State.Position.XRaw&&rows.Single(c=>c.Settings.BodyId==19).State.Carry.XRaw==S/256,"finite-dynamic-start-velocity-carry");
        foreach(uint id in new uint[]{17,18,19})Do(game,game.ControllerInputCommand(E(id),game.Handle(E(id)),new(new(0,0,S/4096))));
        Do(game,game.BodyImpulseCommand(dynamicFloor,game.Handle(dynamicFloor),new(S/2,0,0),default));
        var pending=game.Save();Check(PhysicsControllerGame.FromSave(pending).Save().AsSpan().SequenceEqual(pending),"pending-roster-angular-impulse-canonical");File.WriteAllBytes(Path.Combine(output,"pending.game"),pending);
        var expected=PhysicsControllerGame.FromSave(pending);Step(expected,8);File.WriteAllBytes(Path.Combine(output,"expected.game"),expected.Save());File.WriteAllText(Path.Combine(output,"expected.sha256"),Convert.ToHexStringLower(SHA256.HashData(expected.Save())));Check(expected.Replay(),"coupled-replay");
        Check(Body(expected,230).State.Velocity.XRaw>S/4&&expected.CoupledSession.PendingBodyImpulses.Length==0,"owned-impulse-real-dynamic-response");
        Check(expected.StateInspectJson().Contains("platformAngularRates",StringComparison.Ordinal)&&expected.StateInspectJson().Contains("controllers",StringComparison.Ordinal),"inspect-all-actors-and-vector-rates");
        var handle=game.Handle(E(18));Held(game,()=>Do(game,game.ControllerInputCommand(E(18),new(handle.Index,handle.Generation+1),new(default))),"secondary-stale-input-held");
        Held(game,()=>Do(game,game.BodyDestroyCommand(E(18))),"secondary-pinned-delete-held");
        Held(game,()=>Do(game,game.PlatformAngularCommand(floor,game.Handle(floor),new(4*S,4*S,0),8)),"vector-norm-bound-held");
        Held(game,()=>Do(game,game.PlatformTargetCommand(floor,default,q)),"manual-motion-conflict-held");
        Do(game,game.BodyDestroyCommand(floor));Held(game,()=>Step(game),"active-floor-delete-tick-held");Do(game,new("clear-commands",[]));
        Lifetime();LateFailure();PairBlock();DynamicAngularAndJoint();TiltedSupportRelease();
        var old=File.ReadAllBytes("artifacts/routes25/evidence/cpu-pending.game");Check(PhysicsControllerGame.FromSave(old).Save().AsSpan().SequenceEqual(old),"prior25-pending-bytes-unchanged");
    }
    private static void Lifetime()
    {
        var game=new PhysicsControllerGame(Session());var support=E(230);var old=game.Handle(support);Step(game);
        Do(game,game.BodyDestroyCommand(support));Do(game,PhysicsControllerGame.CreateBodyCommand(support,230,new(RigidGeometryKind.Box,new(S,S/8,S),16*S),new(4*S,0,0)));Step(game);
        var state=game.CoupledSession.Controllers.Single(c=>c.Settings.BodyId==19).State;
        Check(game.Handle(support).Generation!=old.Generation&&state.Grounded&&state.GroundId==230&&state.Carry==default&&state.StepProgress is null,"recreated-dynamic-support-reprobed-no-old-carry");
    }
    private static void LateFailure()
    {
        var session=Session([new("late",usesRandom:true)]);var floor=E(220);session.SetPlatformMotion(floor,session.Get(floor).Handle,default,16,new(S/8,S/8,S/8));
        foreach(var row in session.Controllers)session.SetInput(row.Handle,new(new(0,0,S/4096)));session.QueueBodyImpulse(E(230),session.Get(E(230)).Handle,new(S/2,0,0));
        var bytes=session.Save();bool refused=false;try{session.Step([new("late",c=>{_=c.NextRandomUInt32();throw new EcsException("TEST_LATE");})]);}catch(EcsException){refused=true;}
        Check(refused&&bytes.AsSpan().SequenceEqual(session.Save()),"late-ecs-rng-holds-world-all-inputs-and-impulse");
        var loaded=CoupledControllerSession.Load(bytes);EcsSystemInvocation[] invocation=[new("late",c=>_=c.NextRandomUInt32())];session.Step(invocation);loaded.Step(invocation);Check(session.Save().AsSpan().SequenceEqual(loaded.Save()),"late-retry-exact");session.Restore(bytes);Check(session.Save().AsSpan().SequenceEqual(bytes),"roster-restore-exact");
    }
    private static void PairBlock()
    {
        var a=RigidShapeMassProperties.CreateKinematicBody(31,S,RigidGeometry.Capsule(S/8,S/4),new(-S/8-S/128,3*S/8+S/4096,0));
        var b=RigidShapeMassProperties.CreateKinematicBody(32,S,RigidGeometry.Capsule(S/8,S/4),new(S/8+S/128,3*S/8+S/4096,0));
        var world=new RigidDynamicsWorld([a,b],[new(100,PhysicsVector3.UnitY,0)],new(default,0,0,true),kinematicBodies:[31,32],contactManifoldCcd:true);
        var session=new CoupledControllerSession(world,ControllerScene.Bindings(world),[new(E(31),new(31)),new(E(32),new(32))]);session.SetInput(session.Get(E(31)).Handle,new(new(S/32,0,0)));session.SetInput(session.Get(E(32)).Handle,new(new(-S/32,0,0)));session.Step();
        var bodies=session.Physics.Bodies;Check(bodies[1].State.Position.XRaw-bodies[0].State.Position.XRaw>=S/4&&session.Tick==1,"approaching-controllers-block-without-overlap");
    }
    private static void DynamicAngularAndJoint()
    {
        var session=Session();session.QueueBodyImpulse(E(230),session.Get(E(230)).Handle,new(S/2,0,0),new(0,S/8,0));session.Step();
        var body=session.Physics.Bodies.Single(b=>b.State.Definition.Id==230);
        Check(body.State.AngularMomentum.ZRaw<0&&body.State.Orientation.ZRaw!=0&&session.Tick==session.World.Tick,"dynamic-support-offcenter-angular-response");
        var initial=Session().Physics;var support=initial.Bodies.Single(b=>b.State.Definition.Id==230);
        var anchor=RigidShapeMassProperties.CreateBody(240,S,RigidGeometry.Sphere(S/8),new(4*S,-S,0),isStatic:true);
        var joint=new JointDefinition(10,JointKind.BallSocket,230,240,default,new(0,S,0),default,default,default,default);
        var world=new RigidDynamicsWorld(initial.Bodies.Append(anchor),settings:initial.Settings,joints:[joint],continuousBodies:[230],kinematicBodies:[17,18,19,220],contactManifoldCcd:true);
        var coupled=new CoupledControllerSession(world,ControllerScene.Bindings(world),[new(E(17),new(17)),new(E(18),new(18)),new(E(19),new(19))]);coupled.Step();
        var actual=coupled.Physics.Bodies.Single(b=>b.State.Definition.Id==230);var state=coupled.Controllers.Single(c=>c.Settings.BodyId==19).State;
        Check(actual.State.Position==support.State.Position&&actual.State.Velocity==default&&coupled.Physics.JointDiagnostics.Single().AnchorErrorRaw<=S/1024&&state.Grounded&&state.GroundId==230,"joint-constrained-dynamic-support-actual-pose-and-probe");
    }
    private static void TiltedSupportRelease()
    {
        var q=new PhysicsQuaternion(0,0,3*S/8,S);if(!q.TryNormalize(out q))throw new InvalidOperationException();q=q.Canonicalize();var n=q.Rotate(PhysicsVector3.UnitY);if(!n.TryNormalize(out n))throw new InvalidOperationException();
        long height=((Fix64.FromRaw(S/8+S/8+S/4096+64)+Fix64.FromRaw(S/4)*Fix64.FromRaw(n.YRaw))/Fix64.FromRaw(n.YRaw)).Raw;
        var actor=RigidShapeMassProperties.CreateKinematicBody(31,S,RigidGeometry.Capsule(S/8,S/4),new(0,height,0));
        var floor=RigidShapeMassProperties.CreateKinematicBody(220,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default) with{State=RigidShapeMassProperties.CreateKinematicBody(220,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default).State with{Orientation=q}};
        var world=new RigidDynamicsWorld([actor,floor],settings:new(default,0,0,true),kinematicBodies:[31,220],contactManifoldCcd:true);
        var session=new CoupledControllerSession(world,ControllerScene.Bindings(world),[new(E(31),new(31))]);Check(session.Controllers[0].State.Grounded,"initial-tilted-box-support");
        session.SetPlatformMotion(E(220),session.Get(E(220)).Handle,default,4,new(0,0,S/4));session.Step();session.Step();
        Check(!session.Controllers[0].State.Grounded&&session.Controllers[0].State.GroundId==0&&session.Tick==2,"rotating-face-crosses-walkable-threshold-to-air");
    }
}
