using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>Boundary checks for Scene editing only. Numeric fixture matrices are deliberately separate.</summary>
internal static class ControllerSceneEditChecks
{
    private static readonly List<string> checks=[];
    private static void Check(string name,bool value){if(!value)throw new InvalidOperationException(name);checks.Add(name);}
    private static void Equal(string name,byte[] a,byte[] b)=>Check(name,a.AsSpan().SequenceEqual(b));
    private static void Exec(PhysicsControllerGame g,DevelopmentCommand c)=>g.Execute(c,static(s,d)=>checked(s+d));
    private static void Step(PhysicsControllerGame g)=>Exec(g,new("step",[]));
    private static void Held(string name,Func<byte[]> save,Action action)
    {var before=save();bool rejected=false;try{action();}catch(Exception e)when(e is DevelopmentException or EcsException or RigidBodyException or InvalidOperationException){rejected=true;}Check(name+"-rejected",rejected);Equal(name+"-held",before,save());}
    internal static int Run(string[] args)
    {
        string? output=null,resume=null;bool verify=false;
        for(int i=0;i<args.Length;i++)switch(args[i]){case "--verify-scene-editing":verify=true;break;case "--resume-scene-editing":resume=args[++i];break;case "--output":output=args[++i];break;default:throw new ArgumentException("Unknown Scene editing verification option.");}
        if(output is null||Path.Exists(output)||verify==(resume is not null))throw new ArgumentException("Use --verify-scene-editing or --resume-scene-editing <saved.game> with --output <new>.");
        Directory.CreateDirectory(output);checks.Clear();string? failure=null;
        try
        {
            if(resume is not null){var g=PhysicsControllerGame.FromSave(File.ReadAllBytes(resume));Check("resume-editable",g.SceneEditing);for(int i=0;i<8;i++)Step(g);File.WriteAllBytes(Path.Combine(output,"resumed.game"),g.Save());Check("resume-step8",g.SceneEditing&&g.PendingCount==0);}
            else
            {
                Case(PhysicsControllerProfile.Dynamic16,false,output);Case(PhysicsControllerProfile.Joint18,true,output);Atomic();
                var fixedScene=new PhysicsControllerGame();var old=fixedScene.Save();Check("fixed21-envelope",old.AsSpan(0,8).SequenceEqual("PHYCGM21"u8));Equal("fixed21-load",old,PhysicsControllerGame.FromSave(old).Save());Held("fixed-scene-edit-disabled",fixedScene.Save,()=>Exec(fixedScene,new("clear-commands",[])));
                Held("yaw-edit-refused",fixedScene.Save,()=>_ =new PhysicsControllerGame(PhysicsControllerProfile.Yaw17,editableScene:true));
                var supplied=ControllerScene.Dynamic();supplied.SetInput(new(new(ControllerScene.S/256,0,0)));var adopted=new PhysicsControllerGame(supplied,editableScene:true);Check("numeric-constructor-preserves-input",adopted.PendingCount==1&&adopted.Observe().PendingInput==supplied.PendingInput);
            }
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(e);}
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream,new(){Indented=true})){w.WriteStartObject();w.WriteString("status",failure is null?"passed":"failed");w.WriteNumber("processId",Environment.ProcessId);w.WriteString("runtime",RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT");w.WriteNumber("checks",checks.Count);w.WriteStartArray("results");foreach(string c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteString("scope","D16 legacy / J18 stabilized Scene FIFO, exact handles/CAS, support, pending save/replay, one rolling boundary and ECS exception atomicity only; no numeric matrix or GPU.");if(failure is null)w.WriteNull("failure");else w.WriteString("failure",failure);w.WriteEndObject();}File.WriteAllBytes(Path.Combine(output,"report.json"),stream.ToArray());Console.WriteLine("Scene editing checks="+checks.Count);return failure is null?0:1;
    }
    private static void Case(PhysicsControllerProfile profile,bool stabilized,string output)
    {
        var g=new PhysicsControllerGame(profile,stabilized,editableScene:true);var entity=ControllerScene.Entity(400);long s=ControllerScene.S;
        Check(profile+"-22-envelope",g.Save().AsSpan(0,8).SequenceEqual("PHYCGM22"u8)&&g.NumericBytes.AsSpan(0,8).SequenceEqual("MUTEDT22"u8));
        var create=PhysicsControllerGame.BodyPresetCommand(entity,400,RigidGeometryKind.Box,new(-s,s,-s));Exec(g,create);Exec(g,new("right",[]));
        var pending=g.Save();var loaded=PhysicsControllerGame.FromSave(pending);Equal(profile+"-pending-fullsave",pending,loaded.Save());Check(profile+"-pending-count",loaded.PendingCount==2);
        Step(g);Step(loaded);Equal(profile+"-one-step",g.Save(),loaded.Save());Check(profile+"-one-authority",g.Tick==1&&g.Score==1&&g.Observe().Physics.Tick==1&&g.PendingCount==0);
        var oldHandle=g.Handle(entity);var oldDefinition=g.BodyDefinition(entity);var replacement=oldDefinition with{Dimensions=new(s/4,s/8,s/8)};
        var edit=g.BodyEditCommand(entity,replacement);Exec(g,edit);Step(g);Check(profile+"-cas-adopted",g.BodyDefinition(entity)==replacement);Held(profile+"-cas-stale",g.Save,()=>Exec(g,edit));
        var presentation=new PhysicsControllerPresentation("edit22-check");var source=presentation.Frame(g).Scene.Instances.Single(i=>i.SourceEntityId.EndsWith("/body/400",StringComparison.Ordinal)).MotionIdentity;
        var destroy=g.BodyDestroyCommand(entity);Exec(g,destroy);Step(g);Exec(g,create);Step(g);Check(profile+"-recreated-handle",g.Handle(entity)!=oldHandle);Held(profile+"-old-fullhandle",g.Save,()=>Exec(g,destroy));
        var nextSource=presentation.Frame(g).Scene.Instances.Single(i=>i.SourceEntityId.EndsWith("/body/400",StringComparison.Ordinal)).MotionIdentity;Check(profile+"-motion-lifetime",source!=nextSource);
        using(var json=JsonDocument.Parse(g.StateInspectJson()))Check(profile+"-inspect-realowner",json.RootElement.GetProperty("sceneEditing").GetBoolean()&&json.RootElement.GetProperty("identityKind").GetString()=="ecs-fullhandle-owner");
        var support=g.EditableSession.Ground;var groundDelete=g.TerrainDestroyCommand(support.Entity);Exec(g,groundDelete);Exec(g,new("left",[]));Held(profile+"-support-removal",g.Save,()=>Step(g));Exec(g,new("clear-commands",[]));Check(profile+"-clear-keeps-input",g.PendingCount==1);
        Exec(g,groundDelete);Exec(g,PhysicsControllerGame.CreatePlaneCommand(ControllerScene.Entity(401),new(401,PhysicsVector3.UnitY,0)));Step(g);Check(profile+"-support-replaced",g.EditableSession.Ground.ColliderId==401&&g.EditableSession.Ground.Entity==ControllerScene.Entity(401));
        Held(profile+"-old-support-handle",g.Save,()=>Exec(g,groundDelete));
        if(stabilized)
        {
            Held("stable-mesh-explicit-refusal",g.Save,()=>Exec(g,new("terrain-preset",[ControllerScene.Entity(402).ToString(),"402","Flat"])));
            var binding=g.Observe().JointBindings.Single(b=>b.Handle.Id==10);var deletion=g.JointDestroyCommand(10);Exec(g,deletion);Exec(g,g.CreateJointCommand(binding.Definition,binding.EntityA,binding.EntityB));Step(g);Check("joint-generation-reused",g.Observe().JointBindings.Single(b=>b.Handle.Id==10).Handle.Generation>binding.Handle.Generation);Held("old-joint-handle",g.Save,()=>Exec(g,deletion));
            Check("stabilized-session-roundtrip",PhysicsControllerGame.FromSave(g.Save()).EditableSession.StabilizationV19Enabled&&g.Observe().Physics.StabilizationV19Enabled);
        }
        else
        {
            Exec(g,new("terrain-preset",[ControllerScene.Entity(402).ToString(),"402","Flat"]));Step(g);Check("mesh-owned-cook",g.Observe().Physics.Meshes.Single(m=>m.Id==402).Mesh.Triangles.Length==2);Exec(g,g.TerrainDestroyCommand(ControllerScene.Entity(402)));Step(g);Check("mesh-delete",g.Observe().Physics.Meshes.Length==0);
        }
        var edited=g.Save();Check(profile+"-replay",g.Replay());Equal(profile+"-replay-bytes",edited,g.Save());
        if(profile==PhysicsControllerProfile.Dynamic16)
        {
            while(g.Tick<128)Step(g);Exec(g,new("terrain-preset",[ControllerScene.Entity(403).ToString(),"403","Wall"]));Step(g);
            Check("rolling-edit-checkpoint",g.HistoryStartTick==64&&g.Tick==129&&g.RetainedHistoryTicks==65);Equal("rolling-fullsave",g.Save(),PhysicsControllerGame.FromSave(g.Save()).Save());
            Exec(g,g.BodyEditCommand(entity,g.BodyDefinition(entity) with{MassRaw=2*s}));Exec(g,new("right",[]));Check("rolling-edit-pending",g.PendingCount==2);
            File.WriteAllBytes(Path.Combine(output,"edited-pending.game"),g.Save());var reference=PhysicsControllerGame.FromSave(g.Save());for(int i=0;i<8;i++)Step(reference);File.WriteAllBytes(Path.Combine(output,"resume-expected.game"),reference.Save());
        }
        var before=g.Save();Held(profile+"-pinned-actor",g.Save,()=>Exec(g,g.BodyDestroyCommand(ControllerScene.Entity(g.ActorId))));Equal(profile+"-live-load",before,((PhysicsControllerGame)g.Load(before)).Save());
    }
    private static void Atomic()
    {
        var numeric=ControllerScene.Dynamic();var session=new EditableControllerSession(numeric.World,ControllerScene.Bindings(numeric.World),ControllerScene.Entity(numeric.Settings.BodyId),numeric.Settings,systems:[new("fail-late",usesRandom:true)]);
        long s=ControllerScene.S;session.QueueCreateBody(new(ControllerScene.Entity(500),"test",[]),new(RigidShapeMassProperties.CreateBody(500,s,RigidGeometry.Sphere(s/8),new(-s,s,-s)),Continuous:true));session.SetInput(session.ControllerHandle,new(new(s/256,0,0)));
        var before=session.Save();Held("ecs-rng-late-exception",session.Save,()=>session.Step([new("fail-late",c=>{_=c.NextRandomUInt32();throw new InvalidOperationException("late-test");})]));
        Held("game-custom-system-explicit-refusal",session.Save,()=>_ =new PhysicsControllerGame(session));
        var reference=EditableControllerSession.Load(before);EcsSystemInvocation[] calls=[new("fail-late",c=>_=c.NextRandomUInt32())];var a=session.Step(calls);var b=reference.Step(calls);Equal("ecs-retry-deterministic",session.Save(),reference.Save());Check("ecs-physics-clock",a.Tick==1&&b.Tick==1&&session.PendingCount==0&&session.PendingInput is null);
        session.Restore(before);Equal("ecs-pending-restore",before,session.Save());
    }
}
