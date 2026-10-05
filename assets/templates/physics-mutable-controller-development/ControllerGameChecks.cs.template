using System.Buffers.Binary;
using System.Globalization;
using Engine.Simulation;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;

namespace Samples.PhysicsMutableController;

internal static partial class ControllerGameChecks
{
    private const long S=MutableControllerScene.S;
    private static string source="",doubleSource="";
    private static readonly List<(string Name,bool Passed)> checks=[];
    private static readonly List<string> rows=[],events=[],payload=[];
    private static long Add(long state,long delta)=>checked(state+delta);
    private static long Double(long state,long delta)=>checked(state+delta*2);
    private static string Raw(long value)=>value.ToString(CultureInfo.InvariantCulture);
    private static EntityId Id(uint id)=>EntityId.Parse("7d000000-0000-4000-8000-"+id.ToString("x12",CultureInfo.InvariantCulture));
    private static PhysicsMutableControllerGame Game(DevelopmentOwner owner)=>(PhysicsMutableControllerGame)owner.Game;
    private static DevelopmentOwner Apply(DevelopmentOwner owner,DevelopmentCommand command)=>owner.Prepare(command,owner.ActiveSource==source?Add:owner.ActiveSource==doubleSource?Double:throw new DevelopmentException("MUTCGAME_VERIFY_SOURCE"));
    private static void Exec(PhysicsMutableControllerGame game,DevelopmentCommand command)=>game.Execute(command,Add);
    private static DevelopmentCommand Command(string action,params string[] args)=>new(action,args);
    private static void Check(string name,bool value){checks.Add((name,value));if(!value)throw new InvalidOperationException("Check failed: "+name);}
    private static void Equal(string name,byte[] a,byte[] b)=>Check(name,a.AsSpan().SequenceEqual(b));
    private static void Reject(string name,PhysicsMutableControllerGame game,Action action,string? expected=null)
    {
        byte[] before=game.Save();string? code=null;try{action();}catch(DevelopmentException e){code=e.Message;}catch(EcsException e){code=e.Code;}catch(RigidBodyException e){code=e.Code;}
        Check(name+"-refused",code is not null&&(expected is null||code==expected));Equal(name+"-full-game-held",before,game.Save());payload.Add(name+"\t"+code+"\t"+Convert.ToBase64String(before));
    }
    internal static int Run(string[] args)
    {
        string? output=null,resume=null,shaders=null;bool verify=false,gpu=false;
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i]){case "--verify":case "--development-verify":verify=true;break;case "--resume128":case "--development-resume":resume=args[++i];break;case "--output":output=Path.GetFullPath(args[++i]);break;case "--gpu":gpu=true;break;case "--shaders":shaders=Path.GetFullPath(args[++i]);break;default:throw new ArgumentException("Unknown verification option "+args[i]);}
            if(output is null||verify==(resume is not null)||gpu&&shaders is null||Path.Exists(output))throw new ArgumentException("Use --verify --output <new> [--gpu --shaders <directory>] or --resume128 <pending> --output <new>.");Directory.CreateDirectory(output);
        }
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
        checks.Clear();rows.Clear();events.Clear();payload.Clear();string? failure=null;
        try
        {
            source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Content","PhysicsMutableControllerLogic.cs"),DevelopmentFormat.Utf8);
            doubleSource=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
            Check("compiled-source-binding",DevelopmentFormat.Hash(source)==DevelopmentCompiledIdentity.LogicSha256&&doubleSource!=source);
            if(verify)
            {
                Ownership();Authoring();Stages();SaveAndDevelopment();if(gpu)Gpu(shaders!,output);
                Produce(PendingFixture(),output,"mixed");string stage=Path.Combine(output,"stage");Directory.CreateDirectory(stage);Produce(StageFixture(),stage,"stage");
            }
            else Resume(resume!,output);
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        if(!File.Exists(Path.Combine(output!,"states.tsv")))WriteRows(output!,rows,events);
        File.WriteAllText(Path.Combine(output!,"payload.tsv"),string.Join('\n',payload)+"\n",DevelopmentFormat.Utf8);
        using(var stream=new MemoryStream())
        {
            using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
            {
                writer.WriteStartObject();writer.WriteString("status",failure is null?"passed":"failed");writer.WriteString("runtime",RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT");writer.WriteNumber("pid",Environment.ProcessId);writer.WriteNumber("checks",checks.Count);writer.WriteNumber("rows",rows.Count);writer.WriteBoolean("gpu",gpu);writer.WriteString("contract",PhysicsMutableControllerGame.ContractId);
                if(failure is null)writer.WriteNull("failure");else writer.WriteString("failure",failure);writer.WriteStartObject("results");foreach(var entry in checks.Select((value,index)=>(value,index)))writer.WriteBoolean(entry.index.ToString(CultureInfo.InvariantCulture)+"-"+entry.value.Name,entry.value.Passed);writer.WriteEndObject();writer.WriteString("scope","Public MUTCTL15 game/complete primary tape/DEVHOST1 CPU and separate PID128. Optional direct GPU Color readback/candidate teardown. Actual Console/IL/native rebuild is verified by its dedicated host integration.");writer.WriteEndObject();
            }
            File.WriteAllBytes(Path.Combine(output!,"report.json"),stream.ToArray());
        }
        Console.WriteLine(failure??("Controller game checks="+Raw(checks.Count)));return failure is null?0:1;
    }
    private static void Canonical(string name,PhysicsMutableControllerGame game)
    {byte[] bytes=game.Save();Equal(name+"-load",bytes,PhysicsMutableControllerGame.FromSave(bytes).Save());Equal(name+"-fork",bytes,((PhysicsMutableControllerGame)game.Fork()).Save());payload.Add(name+"\t"+Convert.ToBase64String(bytes));}
    private static void Ownership()
    {
        var game=new PhysicsMutableControllerGame();var session=game.Session;var support=session.Ground!.Value;
        Check("initial-single-controller-ground-platform",support.Entity==MutableControllerScene.PlatformEntity&&support.Handle==game.Handle(support.Entity)&&session.Tick==0&&session.Physics.Tick==0);
        Canonical("initial",game);session.SetInput(session.ControllerHandle,new(new(S/256,0,0)));Check("Session-getter-owned",game.Session.PendingInput is null);
        var acceptedSave=game.Save();var acceptedState=game.StateBytes;var returnedSave=game.Save();var returnedState=game.StateBytes;
        returnedSave[0]^=1;returnedState[0]^=1;Check("memoized-save-state-bytes-owned",game.Save().AsSpan().SequenceEqual(acceptedSave)&&game.StateBytes.AsSpan().SequenceEqual(acceptedState));
        var observation=game.Observe();long observedTick=observation.Tick;var observedPhysics=observation.Physics.Save();
        var originalBindings=observation.PhysicsBindings;var originalEntity=observation.Entities[0];
        var returnedBindings=observation.PhysicsBindings;returnedBindings[0]=default;
        var returnedEntities=observation.Entities;Array.Clear(returnedEntities[0].Components);returnedEntities[0]=returnedEntities[0] with{Name="consumer mutation"};
        var returnedPhysics=observation.Physics;returnedPhysics.Step();var fresh=game.Observe();var freshEntity=fresh.Get(originalEntity.Id);var heldEntity=observation.Get(originalEntity.Id);
        Check("observation-world-bindings-entities-owned",returnedPhysics.Tick==observedTick+1&&game.Tick==observedTick&&fresh.Tick==observedTick&&
            game.Save().AsSpan().SequenceEqual(acceptedSave)&&fresh.Physics.Save().AsSpan().SequenceEqual(observedPhysics)&&observation.Physics.Save().AsSpan().SequenceEqual(observedPhysics)&&
            fresh.PhysicsBindings.AsSpan().SequenceEqual(originalBindings)&&observation.PhysicsBindings.AsSpan().SequenceEqual(originalBindings)&&
            freshEntity.Name==originalEntity.Name&&heldEntity.Name==originalEntity.Name&&freshEntity.Components.AsSpan().SequenceEqual(originalEntity.Components)&&heldEntity.Components.AsSpan().SequenceEqual(originalEntity.Components));
        Exec(game,game.InputCommand(new(new(S/256,0,0))));Exec(game,Command("floor"));Exec(game,Command("step"));
        Check("input-carry-single-clock",game.Tick==1&&game.Session.World.Tick==1&&game.LastStep!.Controller.State.Carry==new PhysicsVector3(S/256,0,0)&&game.Score==1);
        var old=game.Handle(MutableControllerScene.PlatformEntity);Exec(game,game.BodyDestroyCommand(MutableControllerScene.PlatformEntity));Exec(game,Command("step"));
        Check("removed-ground-air",game.Session.Ground is null&&!game.Session.State.Grounded&&game.Session.State.StepProgress is null);
        Exec(game,PhysicsMutableControllerGame.CreateBodyCommand(MutableControllerScene.PlatformEntity,MutableControllerScene.PlatformId,new(RigidGeometryKind.Box,new(S,S/8,S/2),S),new(0,-S/8,0),kinematic:true));
        Exec(game,Command("step"));var current=game.Handle(MutableControllerScene.PlatformEntity);Check("same-uuid-new-full-lifetime",current!=old);
        Reject("old-ground-delete-handle",game,()=>Exec(game,Command("body-destroy",MutableControllerScene.PlatformEntity.ToString(),Raw(old.Index),Raw(old.Generation))),"MUTCGAME_STALE_HANDLE");
        Reject("actor-delete",game,()=>Exec(game,game.BodyDestroyCommand(MutableControllerScene.ActorEntity)),"MUTCGAME_PINNED_ACTOR");
        var actor=game.Handle(MutableControllerScene.ActorEntity);Reject("foreign-input",game,()=>Exec(game,PhysicsMutableControllerGame.InputCommand(MutableControllerScene.PlatformEntity,current,default)),"MUTCGAME_INPUT_ACTOR");
        Reject("stale-actor-input",game,()=>Exec(game,PhysicsMutableControllerGame.InputCommand(MutableControllerScene.ActorEntity,new(actor.Index,actor.Generation+1),default)),"MUTCGAME_STALE_HANDLE");
        Reject("actor-target",game,()=>Exec(game,game.TargetCommand(MutableControllerScene.ActorEntity,new(0,S,0))),"MUTCTL_TARGET_OWNER");Canonical("ground-lifetimes",game);
    }
    private static void Authoring()
    {
        var game=new PhysicsMutableControllerGame();Exec(game,Command("step"));
        var original=game.BodyDefinition(MutableControllerScene.ActorEntity);var replacement=original with{MassRaw=2*S};Exec(game,game.BodyEditCommand(MutableControllerScene.ActorEntity,replacement));Exec(game,Command("step"));
        Check("mass-cas-support-reprobe",game.BodyDefinition(MutableControllerScene.ActorEntity)==replacement&&game.Session.State.Grounded&&game.LastStep!.TopologyChanged);
        var stale=PhysicsMutableControllerGame.BodyEditCommand(MutableControllerScene.ActorEntity,game.Handle(MutableControllerScene.ActorEntity),original,replacement);
        Reject("stale-body-cas",game,()=>Exec(game,stale),"MUTABLE_BODY_EDIT_CAS");
        var sphere=new RigidPrimitiveDefinition(RigidGeometryKind.Sphere,new(S/8,0,0),S);Reject("actor-shape-profile",game,()=>Exec(game,game.BodyEditCommand(MutableControllerScene.ActorEntity,sphere)),"MUTCTL_CONTROLLER_SHAPE");
        var plane=PhysicsMutableControllerGame.CreatePlaneCommand(Id(300),new(300,PhysicsVector3.UnitX,-3*S));var mesh=PhysicsMutableControllerGame.CreateMeshCommand(Id(301),new(301,MutableControllerScene.Mesh(),new(-2*S,S/4,-2*S)));
        Exec(game,plane);Exec(game,mesh);Exec(game,Command("step"));Check("owned-plane-mesh",game.Session.Physics.Planes.Any(p=>p.Id==300)&&game.Session.Physics.Meshes.Single().Mesh.AssetHash==MutableControllerScene.Mesh().AssetHash);
        var visual=new PhysicsMutableControllerPresentation("probe").Frame(game);Check("definition-driven-mesh-and-plane-source",visual.Scene.Instances.Any(i=>i.SourceEntityId.Contains("/mesh/301",StringComparison.Ordinal))&&visual.Scene.Instances.Any(i=>i.SourceEntityId.Contains("/plane/300/",StringComparison.Ordinal)));
        Exec(game,game.TerrainDestroyCommand(Id(301)));Exec(game,Command("step"));Exec(game,mesh);Exec(game,Command("step"));Check("mesh-same-raw-new-owner",game.Session.Physics.Meshes.Single().Mesh.AssetHash==MutableControllerScene.Mesh().AssetHash);
        var e=Id(500);Exec(game,Command("spawn",e.ToString(),"note"));Exec(game,Command("step"));Exec(game,Command("set-field",e.ToString(),PhysicsMutableControllerGame.LabelId.ToString(),PhysicsMutableControllerGame.NameId.ToString(),"可変支持😀"));Exec(game,Command("rng"));Exec(game,Command("step"));
        Check("generic-ecs-score-rng",game.Session.GetComponent(e,PhysicsMutableControllerGame.LabelId).Get(PhysicsMutableControllerGame.NameId).Text=="可変支持😀"&&game.Session.World.RngCursor==1);Canonical("authoring",game);
        var large=game.BodyDefinition(MutableControllerScene.ActorEntity)with{Dimensions=new(S/4,S/2,0)};Exec(game,game.BodyEditCommand(MutableControllerScene.ActorEntity,large));Exec(game,Command("jump"));
        Reject("overlap-after-fifo-keeps-all",game,()=>Exec(game,Command("step")),"CONTROLLER_INITIAL_OVERLAP");Exec(game,Command("clear-pending"));Check("clear-fifo-keeps-input",game.PendingCount==0&&game.Session.PendingInput?.Jump==true);
    }
    private static PhysicsMutableControllerGame FindStage()
    {
        var game=new PhysicsMutableControllerGame();for(int i=0;i<384&&game.Session.State.StepProgress is null;i++){Exec(game,game.InputCommand(new(new(S/256,0,0))));Exec(game,Command("step"));}
        Check("step-progress-found",game.Session.State.StepProgress is not null&&game.Session.StepTarget?.Entity==MutableControllerScene.StepEntity);return game;
    }
    private static void Stages()
    {
        var game=FindStage();var state=game.Session.State.StepProgress!.Value;Canonical("step-stage",game);
        var step=game.BodyDefinition(MutableControllerScene.StepEntity);Exec(game,game.BodyEditCommand(MutableControllerScene.StepEntity,step));Exec(game,game.InputCommand(new(new(S/256,0,0))));Exec(game,Command("step"));
        Check("true-noop-preserves-step-proof",game.Session.State.StepProgress?.StartedTick==state.StartedTick&&!game.LastStep!.TopologyChanged);
        var old=game.Handle(MutableControllerScene.StepEntity);Exec(game,game.BodyDestroyCommand(MutableControllerScene.StepEntity));Exec(game,Command("step"));
        Check("deleted-target-clears-stage",game.Session.State.StepProgress is null&&game.Session.StepTarget is null&&game.LastStep!.TopologyChanged);
        Reject("deleted-target-fullhandle",game,()=>Exec(game,Command("body-destroy",MutableControllerScene.StepEntity.ToString(),Raw(old.Index),Raw(old.Generation))));
    }
    private static void SaveAndDevelopment()
    {
        var game=new PhysicsMutableControllerGame();Exec(game,game.InputCommand(new(default,true)));byte[] bytes=game.Save();
        var corrupt=bytes.ToArray();corrupt[^1]^=1;Reject("bad-save-hash",game,()=>_=PhysicsMutableControllerGame.FromSave(corrupt),"MUTCGAME_SAVE_HASH");
        var unknown=bytes.ToArray();BinaryPrimitives.WriteInt32LittleEndian(unknown.AsSpan(8),99);SHA256.HashData(unknown.AsSpan(0,unknown.Length-32)).CopyTo(unknown,unknown.Length-32);Reject("bad-save-version",game,()=>_=PhysicsMutableControllerGame.FromSave(unknown),"MUTCGAME_SAVE_VERSION");
        var extra=new byte[bytes.Length+1];bytes.AsSpan(0,bytes.Length-32).CopyTo(extra);SHA256.HashData(extra.AsSpan(0,extra.Length-32)).CopyTo(extra,extra.Length-32);Reject("rehashed-trailing-byte",game,()=>_=PhysicsMutableControllerGame.FromSave(extra),"MUTCGAME_SAVE_REPLAY");
        Reject("late-logic-failure",game,()=>game.Execute(Command("step"),(_,_)=>throw new DevelopmentException("CONTROLLED_LOGIC_FAILURE")),"CONTROLLED_LOGIC_FAILURE");
        var owner=new DevelopmentOwner(game,source);owner=Apply(owner,Command("step"));owner=owner.PrepareCode(doubleSource);owner=Apply(owner,Command("step"));
        Check("known-method-business-result",Game(owner).Score==3&&owner.Control.SimEpoch==2);Equal("development-whole-current-replay",owner.Save(),DevelopmentOwner.Load(owner.Save(),new PhysicsMutableControllerGame(),Double).Save());
        owner=Apply(owner,Command("replay"));owner=Apply(owner,Command("reset"));Check("reset-owned-initial-profile",Game(owner).Tick==0&&Game(owner).Score==0&&owner.Game.Profile==PhysicsMutableControllerGame.ProfileId);
        Equal("reset-tape-external-replay",owner.Save(),DevelopmentOwner.Load(owner.Save(),new PhysicsMutableControllerGame(),Double).Save());
    }
    private static void Gpu(string shaders,string output)
    {
        var game=new PhysicsMutableControllerGame();using var capture=new PhysicsMutableControllerCapture(DevelopmentProgram.ShaderPaths(shaders),"game-probe");
        byte[] image;using(var candidate=capture.PrepareFrame(new PhysicsMutableControllerPresentation("game-probe").Frame(game))){image=candidate.Capture();candidate.Commit();}
        Check("gpu-first-complete-color",image.Length==DevelopmentWire.MaximumImageBytes&&capture.Generation==1);File.WriteAllBytes(Path.Combine(output,"initial.rgba"),image);
        var changed=(PhysicsMutableControllerGame)game.Fork();Exec(changed,Command("step"));Exec(changed,PhysicsMutableControllerGame.CreateMeshCommand(Id(310),new(310,MutableControllerScene.Mesh(),new(-2*S,S/4,-2*S))));Exec(changed,Command("step"));
        using(var rejected=capture.PrepareFrame(new PhysicsMutableControllerPresentation("game-probe").Frame(changed))){_=rejected.Capture();}
        Check("gpu-isolated-uncommitted-candidate-retired",capture.Generation==1&&capture.Observations.Any(o=>!o.Accepted&&o.Resources.Live==0&&o.Resources.AllocationBytes==0));
        using(var held=capture.PrepareFrame(new PhysicsMutableControllerPresentation("game-probe").Frame(game))){Equal("gpu-old-whole-image-held",image,held.Capture());held.Commit();}
        using(var accepted=capture.PrepareFrame(new PhysicsMutableControllerPresentation("game-probe").Frame(changed))){_=accepted.Capture();accepted.Commit();}
        Check("gpu-asset-exchange-new-generation",capture.Generation==2);capture.Dispose();var resources=capture.Resources();Check("gpu-normal-and-rejected-resource-teardown",resources.Created==resources.Destroyed&&resources.Live==0&&resources.AllocationBytes==0);
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream)){writer.WriteStartObject();writer.WriteNumber("created",resources.Created);writer.WriteNumber("destroyed",resources.Destroyed);writer.WriteNumber("live",resources.Live);writer.WriteNumber("allocationBytes",resources.AllocationBytes);writer.WriteNumber("generations",capture.Generation);writer.WriteEndObject();}File.WriteAllBytes(Path.Combine(output,"gpu-resources.json"),stream.ToArray());
    }
}
