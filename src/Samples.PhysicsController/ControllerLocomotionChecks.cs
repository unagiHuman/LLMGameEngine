using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>Focused checks for arbitrary character ownership and saved platform motion.</summary>
internal static class ControllerLocomotionChecks
{
    private static readonly List<string> checks=[];
    private const long S=Fix64.Scale;
    private static readonly EntityId Actor=EntityId.Parse("91000000-0000-4000-8000-000000000011");
    private static readonly EntityId Floor=EntityId.Parse("92000000-0000-4000-8000-000000000220");
    private static void Check(string name,bool value){if(!value)throw new InvalidOperationException(name);checks.Add(name);}
    private static void Equal(string name,byte[] a,byte[] b)=>Check(name,a.AsSpan().SequenceEqual(b));
    private static void Exec(PhysicsControllerGame game,DevelopmentCommand command)=>game.Execute(command,static(s,d)=>checked(s+d));
    private static void Step(PhysicsControllerGame game)=>Exec(game,new("step",[]));
    private static void Held(string name,Func<byte[]> save,Action action)
    {var before=save();bool rejected=false;try{action();}catch(Exception e)when(e is DevelopmentException or EcsException or RigidBodyException){rejected=true;}Check(name+"-rejected",rejected);Equal(name+"-held",before,save());}
    private static LocomotionControllerSession Scene(IEnumerable<EcsSystemDefinition>? systems=null,bool crush=false)
    {
        var actor=RigidShapeMassProperties.CreateBody(17,S,RigidGeometry.Capsule(S/8,S/4),new(0,S/2+S/4096,0),isStatic:true);
        var floor=RigidShapeMassProperties.CreateBody(220,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default,isStatic:true);
        var bodies=new List<ContactBody>{actor,floor};var bindings=new List<PhysicsEntityBinding>{new(Actor,17),new(Floor,220)};
        if(crush){bodies.Add(RigidShapeMassProperties.CreateBody(221,S,RigidGeometry.Box(new(S,S/8,S)),new(0,S+S/32,0),isStatic:true));bindings.Add(new(ControllerScene.Entity(221),221));}
        var world=new RigidDynamicsWorld(bodies,settings:new(default,0,0,true),kinematicBodies:[17,220]);
        return new(world,bindings,Actor,new(17),systems:systems);
    }
    internal static int Run(string[] args)
    {
        string? output=null,resume=null;bool verify=false;
        for(int i=0;i<args.Length;i++)switch(args[i]){case "--verify-locomotion":verify=true;break;case "--resume-locomotion":resume=args[++i];break;case "--output":output=args[++i];break;default:throw new ArgumentException("Unknown locomotion verification option.");}
        if(output is null||Path.Exists(output)||verify==(resume is not null))throw new ArgumentException("Use --verify-locomotion or --resume-locomotion <saved.game> with --output <new>.");
        Directory.CreateDirectory(output);checks.Clear();string? failure=null;
        try
        {
            if(resume is not null){var game=PhysicsControllerGame.FromSave(File.ReadAllBytes(resume));Check("resume-mode",game.ControllerProfile==PhysicsControllerProfile.Locomotion23);for(int i=0;i<8;i++)Step(game);File.WriteAllBytes(Path.Combine(output,"resumed.game"),game.Save());Check("resume-8ticks",game.Observe().Physics.Tick==game.Tick);}
            else {Movement(output);Editing();Atomic();Compatibility();}
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(e);}
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream,new(){Indented=true})){w.WriteStartObject();w.WriteString("status",failure is null?"passed":"failed");w.WriteNumber("processId",Environment.ProcessId);w.WriteNumber("checks",checks.Count);w.WriteStartArray("results");foreach(string c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteString("scope","Arbitrary actor/UUID/settings, platform interpolation/ownership, pending save and replay, one rolling boundary, stale lifetime and ECS failure atomicity. CoreCLR only; numeric suites unchanged.");if(failure is null)w.WriteNull("failure");else w.WriteString("failure",failure);w.WriteEndObject();}File.WriteAllBytes(Path.Combine(output,"report.json"),stream.ToArray());Console.WriteLine("Locomotion checks="+checks.Count);return failure is null?0:1;
    }
    private static void Movement(string output)
    {
        var owner=Scene();var game=new PhysicsControllerGame(owner);var handle=game.Handle(Floor);
        Check("author-arbitrary-ids",game.ActorId==17&&game.Observe().Mirror(17).Entity==Actor&&game.SceneEditing&&game.Capabilities.TranslationPlatforms&&game.Capabilities.Jump&&!game.Capabilities.DynamicPush);
        Check("23-envelopes",game.Save().AsSpan(0,8).SequenceEqual("PHYCGM23"u8)&&game.NumericBytes.AsSpan(0,8).SequenceEqual("LOCSES23"u8));
        var start=game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==17).State.Position;
        var target=new PhysicsVector3(S/7,S/11,-S/13);Exec(game,game.PlatformMotionCommand(Floor,target,17));
        Held("actor-target",game.Save,()=>Exec(game,game.PlatformMotionCommand(Actor,target,17)));
        Held("too-fast",game.Save,()=>Exec(game,game.PlatformMotionCommand(Floor,new(S,0,0),1)));
        Held("zero-duration",game.Save,()=>Exec(game,game.PlatformMotionCommand(Floor,target,0)));
        Held("rotation-target",game.Save,()=>Exec(game,game.PlatformTargetCommand(Floor,target,new(0,S,0,0))));
        Held("plan-manual-conflict",game.Save,()=>Exec(game,game.PlatformTargetCommand(Floor,target,PhysicsQuaternion.Identity)));
        var pending=game.Save();var resumed=PhysicsControllerGame.FromSave(pending);Equal("pending-plan-save",pending,resumed.Save());
        for(int tick=1;tick<=17;tick++)
        {
            Step(game);Step(resumed);Equal("motion-resume-tick-"+tick,game.Save(),resumed.Save());
            var expected=new PhysicsVector3((long)((Int128)target.XRaw*tick/17),(long)((Int128)target.YRaw*tick/17),(long)((Int128)target.ZRaw*tick/17));
            Check("absolute-position-"+tick,game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==220).State.Position==expected);
        }
        Check("exact-endpoint",game.LocomotionSession.PlatformMotions.Length==0&&game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==220).State.Position==target);
        Check("carry-all-axes",game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==17).State.Position==start+target&&game.Observe().GroundId==220);
        Exec(game,PhysicsControllerGame.InputCommand(new(new(S/256,0,0),true)));Step(game);
        Check("jump-airborne",game.Observe().LocomotionState is {Grounded:false,VerticalSpeedRaw:>0});
        using(var state=JsonDocument.Parse(game.StateInspectJson()))Check("air-inspect",state.RootElement.GetProperty("groundEntity").ValueKind==JsonValueKind.Null&&state.RootElement.GetProperty("capabilities").GetProperty("jump").GetBoolean());
        for(int i=0;i<36;i++)Step(game);Check("jump-landed",game.Observe().LocomotionState is {Grounded:true});
        Exec(game,game.PlatformMotionCommand(Floor,new(-S/9,S/11,S/15),64));for(int i=0;i<4;i++)Step(game);
        var before=game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==220).State.Position;
        Exec(game,game.PlatformMotionCommand(Floor,new(S/5,0,0),64));Check("motion-replace-current-origin",game.LocomotionSession.PlatformMotions.Single().StartPosition==before);
        Exec(game,game.PlatformStopCommand(Floor));Check("motion-stop",game.LocomotionSession.PlatformMotions.Length==0);
        Exec(game,game.PlatformTargetCommand(Floor,before+new PhysicsVector3(0,0,S/128),PhysicsQuaternion.Identity));Step(game);Check("raw-target",game.Observe().Physics.Bodies.Single(b=>b.State.Definition.Id==220).State.Position==before+new PhysicsVector3(0,0,S/128));
        while(game.Tick<128)Step(game);Exec(game,game.PlatformMotionCommand(Floor,new(S/5,0,0),23));Step(game);Exec(game,new("right",[]));
        Check("rolling-checkpoint",game.Tick==129&&game.HistoryStartTick==64&&game.RetainedHistoryTicks==65);
        var rolling=game.Save();Equal("rolling-fullsave",rolling,PhysicsControllerGame.FromSave(rolling).Save());Check("rolling-replay",game.Replay());Equal("rolling-replay-exact",rolling,game.Save());
        File.WriteAllBytes(Path.Combine(output,"pending.game"),game.Save());var reference=PhysicsControllerGame.FromSave(game.Save());for(int i=0;i<8;i++)Step(reference);var expectedEnd=reference.Save();File.WriteAllBytes(Path.Combine(output,"expected.game"),expectedEnd);File.WriteAllText(Path.Combine(output,"expected.sha256"),Convert.ToHexStringLower(SHA256.HashData(expectedEnd)));
        Check("same-fullhandle",game.Handle(Floor)==handle);
    }
    private static void Editing()
    {
        var game=new PhysicsControllerGame(Scene());var old=game.Handle(Floor);var stale=game.PlatformMotionCommand(Floor,new(S/8,0,0),8);
        Exec(game,stale);Exec(game,game.BodyDestroyCommand(Floor));Held("delete-moving-floor",game.Save,()=>Step(game));
        Exec(game,game.PlatformStopCommand(Floor));Step(game);Check("floor-delete-air",game.Observe().LocomotionState is {Grounded:false});
        Exec(game,PhysicsControllerGame.CreateBodyCommand(Floor,220,new(RigidGeometryKind.Box,new(2*S,S/8,2*S),S),new(0,-S/4,0),kinematic:true));Step(game);
        Check("new-floor-lifetime",game.Handle(Floor)!=old);Held("stale-floor-command",game.Save,()=>Exec(game,stale));
        var other=ControllerScene.Entity(300);Exec(game,PhysicsControllerGame.CreateBodyCommand(other,300,new(RigidGeometryKind.Box,new(S/2,S/8,S/2),S),new(5*S,0,0),kinematic:true));Step(game);
        Exec(game,game.PlatformMotionCommand(Floor,new(S/16,-S/4,0),4));Exec(game,game.PlatformTargetCommand(other,new(5*S,S/16,0),PhysicsQuaternion.Identity));var pending=game.Save();var restored=PhysicsControllerGame.FromSave(pending);Step(game);Step(restored);Equal("manual-plus-plan",game.Save(),restored.Save());
        var replacement=game.BodyDefinition(other) with{MassRaw=2*S};Exec(game,game.BodyEditCommand(other,replacement));Step(game);Check("platform-cas",game.BodyDefinition(other)==replacement);
        Held("dynamic-explicit-refusal",game.Save,()=>Exec(game,PhysicsControllerGame.BodyPresetCommand(ControllerScene.Entity(400),400,RigidGeometryKind.Sphere,new(5*S,S,0))));
        Held("joint-explicit-refusal",game.Save,()=>Exec(game,new("joint-destroy",["1","1"])));
        var crush=new PhysicsControllerGame(Scene(crush:true));Exec(crush,crush.PlatformMotionCommand(Floor,new(0,S/8,0),1));Held("crush-motion",crush.Save,()=>Step(crush));
    }
    private static void Atomic()
    {
        var session=Scene([new("late",usesRandom:true)]);session.SetPlatformMotion(Floor,session.Get(Floor).Handle,new(S/16,0,0),4);session.SetInput(session.ControllerHandle,new(new(S/256,0,0)));
        var before=session.Save();Held("late-ecs-rng",session.Save,()=>session.Step([new("late",c=>{_=c.NextRandomUInt32();throw new EcsException("TEST_LATE");})]));
        var loaded=LocomotionControllerSession.Load(before);EcsSystemInvocation[] systems=[new("late",c=>_=c.NextRandomUInt32())];session.Step(systems);loaded.Step(systems);Equal("late-retry-exact",session.Save(),loaded.Save());Check("single-physics-clock",session.Tick==1&&session.Physics.Tick==1);
        session.Restore(before);Equal("pending-restore",before,session.Save());Held("game-custom-system-refusal",session.Save,()=>_=new PhysicsControllerGame(session));
    }
    private static void Compatibility()
    {
        var old=new PhysicsControllerGame();var bytes=old.Save();Check("fixed21-magic",bytes.AsSpan(0,8).SequenceEqual("PHYCGM21"u8));Equal("fixed21-load",bytes,PhysicsControllerGame.FromSave(bytes).Save());
        var edited=new PhysicsControllerGame(PhysicsControllerProfile.Joint18,true,editableScene:true);var save=edited.Save();Check("editable22-magic",save.AsSpan(0,8).SequenceEqual("PHYCGM22"u8));Equal("editable22-load",save,PhysicsControllerGame.FromSave(save).Save());
        Held("mode-mismatch-load",old.Save,()=>old.Load(new PhysicsControllerGame(PhysicsControllerProfile.Locomotion23).Save()));
        Held("locomotion-stabilization-refusal",old.Save,()=>_=new PhysicsControllerGame(PhysicsControllerProfile.Locomotion23,true));
        Held("push-motion-refusal",edited.Save,()=>Exec(edited,new("platform-motion",[ControllerScene.Entity(100).ToString(),"3","1","0","0","0","8"])));
    }
}
