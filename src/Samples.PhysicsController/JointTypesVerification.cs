using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

internal static class JointTypesVerification
{
    private const long S=Fix64.Scale;
    private static readonly List<string> checks=[];
    private static EntityId E(uint id)=>ControllerScene.Entity(id);
    private static void Check(bool condition,string name)
    {if(!condition)throw new InvalidOperationException(name);checks.Add(name);}
    private static bool Refused(Action action)
    {try{action();return false;}catch(Exception e)when(e is RigidBodyException or EcsException or DevelopmentException){return true;}}
    private static void Do(PhysicsControllerGame game,DevelopmentCommand command)=>game.Execute(command,(score,delta)=>checked(score+delta));
    private static void Step(PhysicsControllerGame game,int n=1){for(int i=0;i<n;i++)Do(game,new("step",[]));}
    private static ContactBody Sphere(uint id,PhysicsVector3 p,PhysicsVector3 v=default,bool fixedBody=false,PhysicsVector3 angular=default)
    {var b=RigidShapeMassProperties.CreateBody(id,S,RigidGeometry.Sphere(S/8),p,isStatic:fixedBody);return b with{State=b.State with{Velocity=v,AngularMomentum=angular}};}
    private static JointDefinition Joint(JointKind kind,JointAdvancedSettings settings,uint id=10,uint a=1,uint b=2,PhysicsVector3 anchorA=default,PhysicsVector3 anchorB=default)
        =>new(id,kind,a,b,anchorA,anchorB,default,default,default,default){Advanced=settings};
    public static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).First();if(Path.Exists(output))throw new ArgumentException("new output required");Directory.CreateDirectory(output);string? failure=null;
        try
        {
            if(args.Contains("--resume-joint-types",StringComparer.Ordinal))
            {
                string input=args.SkipWhile(a=>a!="--resume-joint-types").Skip(1).First();var game=PhysicsControllerGame.FromSave(File.ReadAllBytes(input));
                Check(game.ControllerProfile==PhysicsControllerProfile.Joint28,"resume-explicit-joint28");Step(game,8);File.WriteAllBytes(Path.Combine(output,"resumed.game"),game.Save());Check(game.Replay(),"resume-replay");
            }
            else{Numeric();Contacts();Session();Game(output);}
        }
        catch(Exception e){failure=e.ToString();}
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
        {w.WriteStartObject();w.WriteString("status",failure is null?"passed":"failed");w.WriteNumber("processId",Environment.ProcessId);w.WriteNumber("checks",checks.Count);w.WriteStartArray("results");foreach(var name in checks)w.WriteStringValue(name);w.WriteEndArray();if(failure is null)w.WriteNull("failure");else w.WriteString("failure",failure);w.WriteString("scope","Joint28 five kinds, hard/free/soft axes, ordinary/CCD, owned definition CAS, pending fullsave/replay; Windows CoreCLR targeted.");w.WriteEndObject();}
        File.WriteAllBytes(Path.Combine(output,"report.json"),stream.ToArray());Console.WriteLine($"Joint28: {checks.Count} checks; {failure??"passed"}");return failure is null?0:1;
    }
    private static void Numeric()
    {
        var identity=PhysicsQuaternion.Identity;var anchor=new PhysicsVector3(2*S,0,0);var a=Sphere(1,default,fixedBody:true);
        RigidDynamicsWorld World(JointDefinition joint,PhysicsVector3 velocity,PhysicsVector3 angular=default)
            =>new([a,Sphere(2,new(2*S,0,0),velocity,angular:angular)],joints:[joint],jointTypes:true);
        var fixedJoint=Joint(JointKind.Fixed,JointAdvancedSettings.Fixed(identity,identity),anchorA:anchor);
        var fixedWorld=World(fixedJoint,new(S,S/2,0),new(0,0,S/64));fixedWorld.Step();var fixedB=fixedWorld.Bodies.Single(b=>b.State.Definition.Id==2);
        Check(fixedB.State.Velocity.LengthRaw()<=S/4096&&fixedB.State.AngularMomentum.LengthRaw()<=S/4096&&fixedWorld.JointDiagnostics[0].AnchorErrorRaw<=S/4096,"fixed-six-hard-axes-hold-relative-pose");
        var distance=World(Joint(JointKind.Distance,JointAdvancedSettings.Distance(2*S)),new(S,S/2,0));distance.Step();var distanceB=distance.Bodies[1];
        Check(Math.Abs(distanceB.State.Position.LengthRaw()-2*S)<=S/4096&&distanceB.State.Velocity.YRaw>S/4,"distance-radial-constrained-tangent-free");
        var sliderJoint=Joint(JointKind.Slider,JointAdvancedSettings.Slider(identity,identity,new(JointAxisMotion.Free)),anchorA:anchor);
        var slider=World(sliderJoint,new(S,S/2,0),new(0,0,S/64));slider.Step();var sliderB=slider.Bodies[1];
        Check(sliderB.State.Velocity.XRaw>S/2&&Math.Abs(sliderB.State.Velocity.YRaw)<=S/4096&&sliderB.State.AngularMomentum.LengthRaw()<=S/4096,"slider-axis-free-five-other-axes-locked");
        var springJoint=Joint(JointKind.Spring,JointAdvancedSettings.Spring(S,8*S,S,16*S));var spring=World(springJoint,default);spring.Step();var springB=spring.Bodies[1];
        Check(springB.State.Velocity.XRaw<0&&springB.State.Position.XRaw>15*S/8&&spring.JointStates[0].Advanced.DriveLinearImpulse!=default,"spring-soft-force-does-not-project-to-hard-distance");
        var six=Joint(JointKind.SixDof,JointAdvancedSettings.SixDof(identity,identity,new(JointAxisMotion.Free),new(JointAxisMotion.Locked),new(JointAxisMotion.Locked),new(JointAxisMotion.Locked),new(JointAxisMotion.Locked),new(JointAxisMotion.Free)),anchorA:anchor);
        var dof=World(six,new(S,S/2,0),new(0,0,S/64));dof.Step();var dofB=dof.Bodies[1];
        Check(dofB.State.Velocity.XRaw>S/2&&Math.Abs(dofB.State.Velocity.YRaw)<=S/4096&&dofB.State.AngularMomentum.ZRaw>0,"sixdof-mixed-linear-and-angular-free-axes");
        var limit=World(sliderJoint with{Advanced=JointAdvancedSettings.Slider(identity,identity,new(JointAxisMotion.Limited,-S/8,0))},new(S,0,0));limit.Step();
        Check(limit.Bodies[1].State.Position.XRaw<=2*S+S/4096&&limit.Bodies[1].State.Velocity.XRaw<=S/4096,"slider-upper-stop-unilateral");
        var drive=new JointAxisSettings(JointAxisMotion.Free,DriveEnabled:true,TargetVelocityRaw:S/2,DampingRaw:4*S,MaximumForceRaw:4*S);
        var motor=World(six with{Advanced=six.Advanced!.Value with{LinearX=drive}},default);motor.Step();
        Check(motor.Bodies[1].State.Velocity.XRaw>0&&motor.Bodies[1].State.Velocity.XRaw<S/2&&motor.JointStates[0].Advanced.DriveLinearImpulse.XRaw!=0,"sixdof-bounded-soft-velocity-drive");
        foreach(var world in new[]{fixedWorld,distance,slider,spring,dof,limit,motor})
        {var saved=world.Save();var resumed=RigidDynamicsWorld.Load(saved);Check(saved.AsSpan().SequenceEqual(resumed.Save()),"numeric-canonical-"+world.Joints[0].Kind);world.Step();resumed.Step();Check(world.Save().AsSpan().SequenceEqual(resumed.Save()),"warm-resume-"+world.Joints[0].Kind);}
        var encoded=JointDefinitionCodec.Save(six);Check(JointDefinitionCodec.Load(encoded)==six&&encoded.Length<=4096,"definition-canonical-value-codec");
        Check(Refused(()=>new RigidDynamicsWorld([a,Sphere(2,new(2*S,0,0))],joints:[fixedJoint]))&&Refused(()=>World(six with{Advanced=six.Advanced!.Value with{LinearX=new((JointAxisMotion)99)}},default)),"old-profile-and-invalid-axis-explicitly-refused");
        var releaseJoint=sliderJoint with{Advanced=JointAdvancedSettings.Slider(identity,identity,new(JointAxisMotion.Limited,0,S))};
        var releaseA=a;var releaseB=Sphere(2,new(2*S+S/1024,0,0),new(-S/2,0,0));
        var releaseState=new JointState(10,default,default,0,0){Advanced=new(new(S/2,0,0),default,default,default)};
        RigidJointSolver.ValidateState(releaseJoint,releaseState,releaseA,releaseB,S/256);
        RigidJointSolver.WarmStart(releaseJoint,ref releaseA,ref releaseB,ref releaseState,S/256);
        RigidJointSolver.SolveVelocity(releaseJoint,ref releaseA,ref releaseB,ref releaseState,S/256);
        Check(releaseB.State.Velocity.XRaw==-S/4&&releaseState.Advanced.HardLinearImpulse.XRaw==S/4,"limited-axis-warm-releases-to-predictive-boundary");
        var second=Joint(JointKind.Spring,JointAdvancedSettings.Spring(S,8*S,S,16*S),20,3,4);
        var selective=new RigidDynamicsWorld([Sphere(1,default,fixedBody:true),Sphere(2,new(2*S,0,0)),Sphere(3,new(6*S,0,0),fixedBody:true),Sphere(4,new(8*S,0,0))],joints:[springJoint,second],materials:[new(4,new(S/2,S/4))],jointTypes:true);selective.Step();
        var changed=selective.WithJointDefinitionChanges([new(10,springJoint,springJoint with{Advanced=springJoint.Advanced!.Value with{RestLengthRaw=3*S/2}})]);
        Check(selective.JointStates[1].Advanced.DriveLinearImpulse!=default&&changed.JointStates[0].Advanced==default&&changed.JointStates[1]==selective.JointStates[1]&&changed.Bodies.SequenceEqual(selective.Bodies)&&changed.MaterialBindings.SequenceEqual(selective.MaterialBindings)&&changed.Tick==selective.Tick,"real-warm-joint-edit-cold-only-changed-material-pose-retained");
        var sleepyJoint=Joint(JointKind.Distance,JointAdvancedSettings.Distance(2*S));
        var sleepy=new RigidDynamicsWorld([Sphere(1,default),Sphere(2,new(2*S,0,0)),Sphere(3,new(8*S,0,0))],joints:[sleepyJoint],sleep:new(QuietTicks:1),jointTypes:true);sleepy.Step();
        var awake=sleepy.WithJointDefinitionChanges([new(10,sleepyJoint,sleepyJoint with{Advanced=JointAdvancedSettings.Distance(3*S/2)})]);
        Check(sleepy.SleepStates.All(x=>x.IsSleeping)&&awake.SleepStates.Where(x=>x.BodyId is 1 or 2).All(x=>!x.IsSleeping)&&awake.SleepStates.Single(x=>x.BodyId==3)==sleepy.SleepStates.Single(x=>x.BodyId==3),"joint-edit-wakes-only-actual-connected-island");
        var before=motor.Save();var original=motor.Joints[0];
        Check(motor.WithJointDefinitionChanges([new(original.Id,original,original)]).Save().AsSpan().SequenceEqual(before)&&Refused(()=>motor.WithJointDefinitionChanges([new(original.Id,six,original)]))&&before.AsSpan().SequenceEqual(motor.Save()),"numeric-joint-noop-and-failed-cas-exact");
    }
    private static void Contacts()
    {
        foreach(var kind in new[]{JointKind.Fixed,JointKind.Slider,JointKind.Spring})
        {
            var a=Sphere(1,new(-13*S/16,S,0),new(8*S,0,0));var b=Sphere(2,new(-5*S/16,S,0),new(8*S,0,0));
            var wall=RigidShapeMassProperties.CreateBody(100,S,RigidGeometry.Box(new(S/8,S,S)),new(0,S,0),isStatic:true);
            var advanced=kind switch{JointKind.Fixed=>JointAdvancedSettings.Fixed(PhysicsQuaternion.Identity,PhysicsQuaternion.Identity),JointKind.Slider=>JointAdvancedSettings.Slider(PhysicsQuaternion.Identity,PhysicsQuaternion.Identity,new(JointAxisMotion.Free)),_=>JointAdvancedSettings.Spring(S/2,8*S,S,16*S)};
            var joint=Joint(kind,advanced,anchorA:kind==JointKind.Spring?default:new(S/4,0,0),anchorB:kind==JointKind.Spring?default:new(-S/4,0,0));
            var world=new RigidDynamicsWorld([a,b,wall],joints:[joint],continuousBodies:[1,2],contactManifoldCcd:true,materials:[],jointTypes:true);var impact=world.Step();
            Check(impact.ContinuousImpactCount>0&&world.Bodies[1].State.Velocity.XRaw<8*S&&world.JointDiagnostics[0].AnchorErrorRaw<=S/1024,"shape-ccd-"+kind+"-uses-own-constraint-rows");
        }
        var actor=RigidShapeMassProperties.CreateKinematicBody(1,S,RigidGeometry.Capsule(S/8,S/4),new(-S,3*S/8+S/4096,0));
        var first=Sphere(2,new(0,S/8,0),new(2*S,0,0));var second=Sphere(3,new(S/2,S/8,0),new(2*S,0,0));
        var fixedJoint=Joint(JointKind.Fixed,JointAdvancedSettings.Fixed(PhysicsQuaternion.Identity,PhysicsQuaternion.Identity),a:2,b:3,anchorA:new(S/4,0,0),anchorB:new(-S/4,0,0));
        var physics=new RigidDynamicsWorld([actor,first,second],[new(100,PhysicsVector3.UnitY,0)],settings:new(new(0,-10*S,0)),joints:[fixedJoint],continuousBodies:[2,3],kinematicBodies:[1],contactManifoldCcd:true,materials:[new(2,new(S/2,S/4)),new(3,new(S/4,S/8)),new(100,new(S/2,S/4))],jointTypes:true);
        var session=new CoupledControllerSession(physics,ControllerScene.Bindings(physics),[new(E(1),new(1))]);var result=session.Step();
        Check(result.Dynamics.Events.Any(e=>e.TangentImpulse!=default)&&session.Physics.JointDiagnostics[0].AnchorErrorRaw<=S/1024&&CoupledControllerSession.Load(session.Save()).Save().AsSpan().SequenceEqual(session.Save()),"coupled-fixed-projected-heterogeneous-material-contact");
    }
    private static void Session()
    {
        var joint=Joint(JointKind.Spring,JointAdvancedSettings.Spring(2*S,8*S,S,16*S));var replacement=joint with{Advanced=joint.Advanced!.Value with{LinearX=joint.Advanced.Value.LinearX with{SpringRaw=4*S}}};
        var physics=new RigidDynamicsWorld([Sphere(1,default),Sphere(2,new(2*S,0,0))],joints:[joint],materials:[],jointTypes:true);
        var independent=new MutableRigidSession(new([Sphere(1,default),Sphere(2,new(2*S,0,0))],joints:[joint],jointTypes:true),ControllerScene.Bindings(physics));
        Check(!independent.MaterialsEnabled&&independent.JointTypesEnabled&&MutableRigidSession.Load(independent.Save()).Save().AsSpan().SequenceEqual(independent.Save()),"joint28-independent-material-flag-fullsave");
        var session=new MutableRigidSession(physics,ControllerScene.Bindings(physics),systems:[new("late",usesRandom:true)]);var a=session.Get(E(1)).Handle;var b=session.Get(E(2)).Handle;var token=session.GetJointHandle(10);
        session.QueueEditJoint(token,a,b,joint,replacement);var pending=session.Save();
        Check(session.PendingJointEdits.Length==1&&MutableRigidSession.Load(pending).Save().AsSpan().SequenceEqual(pending),"owned-joint-cas-pending-fullsave");
        Check(Refused(()=>session.QueueEditJoint(token,a,b,joint,replacement))&&Refused(()=>session.QueueEditJoint(new(10,token.Generation+1),a,b,joint,replacement))&&Refused(()=>session.QueueEditJoint(token,new(a.Index,a.Generation+1),b,joint,replacement))&&pending.AsSpan().SequenceEqual(session.Save()),"duplicate-stale-joint-and-body-generations-retain-owner");
        Check(Refused(()=>session.Step(systems:[new("late",context=>{_=context.NextRandomUInt32();throw new EcsException("TEST_LATE");})]))&&pending.AsSpan().SequenceEqual(session.Save()),"late-rng-system-failure-retains-full-joint-edit-fifo");
        var restored=MutableRigidSession.Load(pending);EcsSystemInvocation[] invocation=[new("late",context=>_=context.NextRandomUInt32())];session.Step(systems:invocation);restored.Step(systems:invocation);
        Check(session.Save().AsSpan().SequenceEqual(restored.Save())&&session.Physics.Joints[0]==replacement&&session.GetJointHandle(10)==token,"joint-edit-retry-exact-keeps-lifetime");
        session.Restore(pending);session.ClearPending();session.QueueDestroy(a);session.QueueEditJoint(token,a,b,joint,replacement);var late=session.Save();
        Check(Refused(()=>session.Step(systems:invocation))&&late.AsSpan().SequenceEqual(session.Save()),"fifo-body-delete-before-joint-edit-atomic");
        session.Restore(pending);session.ClearPending();session.QueueDestroyJoint(token);session.Step(systems:invocation);session.QueueCreateJoint(joint,a,b);session.Step(systems:invocation);
        Check(session.GetJointHandle(10).Generation>token.Generation&&Refused(()=>session.QueueEditJoint(token,a,b,joint,replacement)),"joint-id-reuse-new-lifetime-rejects-old-token");
        Check(Refused(()=>session.QueueEditJoint(session.GetJointHandle(10),a,b,joint,replacement with{BodyA=2,BodyB=1})),"joint-cas-reconnection-explicitly-refused");
    }
    private static void Game(string output)
    {
        var game=new PhysicsControllerGame(PhysicsControllerProfile.Joint28);var definition=game.JointPresetDefinition(10,JointKind.SixDof,E(102),E(103));Do(game,game.CreateJointCommand(definition,E(102),E(103)));Step(game);
        var accepted=game.CoupledSession.JointBindings.Single().Definition;var x=accepted.Advanced!.Value.LinearX with{DriveEnabled=true,TargetVelocityRaw=S/8,DampingRaw=S,MaximumForceRaw=4*S};var replacement=accepted with{Advanced=accepted.Advanced.Value with{LinearX=x}};
        Do(game,game.JointEditCommand(10,replacement));Do(game,game.MaterialEditCommand(E(100),new(S/2,S/4)));Do(game,game.PlatformAngularCommand(E(100),game.Handle(E(100)),new(S/8,S/8,S/8),16));
        foreach(var actor in game.CoupledSession.Controllers)Do(game,game.ControllerInputCommand(actor.Entity,actor.Handle,new(new(0,0,S/4096))));
        Do(game,game.BodyImpulseCommand(E(103),game.Handle(E(103)),new(S/8,0,0)));var pending=game.Save();File.WriteAllBytes(Path.Combine(output,"pending.game"),pending);
        Check(game.SupportsJointTypes&&game.SupportsMaterials&&game.CoupledSession.PendingJointEdits.Length==1&&PhysicsControllerGame.FromSave(pending).Save().AsSpan().SequenceEqual(pending),"game-joint-material-three-controller-pending-exact");
        var expected=PhysicsControllerGame.FromSave(pending);Step(expected,8);var bytes=expected.Save();File.WriteAllText(Path.Combine(output,"expected.sha256"),Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Check(expected.CoupledSession.JointBindings.Single().Definition==replacement&&expected.Replay(),"game-joint-cas-applied-and-full-replay");
        Check(expected.StateInspectJson().Contains("supportedJointKinds",StringComparison.Ordinal)&&expected.StateInspectJson().Contains("jointTypesEnabled",StringComparison.Ordinal),"joint-types-and-edit-capability-inspect");
        var old=File.ReadAllBytes("artifacts/material27/evidence/cpu-pending.game");Check(PhysicsControllerGame.FromSave(old).Save().AsSpan().SequenceEqual(old),"previous-material27-pending-bytes-unchanged");
    }
}
