using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;

namespace Samples.PhysicsController;

internal static class HullControllerVerification
{
    private const long S=Fix64.Scale;
    private static readonly List<string> checks=[];
    private static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);checks.Add(name);}
    private static void Do(PhysicsControllerGame game,DevelopmentCommand command)=>game.Execute(command,static(s,d)=>checked(s+d));
    private static void Step(PhysicsControllerGame game,int count=1){for(int i=0;i<count;i++)Do(game,new("step",[]));}
    public static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).First();if(Path.Exists(output))throw new ArgumentException("new output required");Directory.CreateDirectory(output);string? failure=null;
        try
        {
            if(args.Contains("--resume-hull-controller",StringComparer.Ordinal))
            {
                var bytes=File.ReadAllBytes(args.SkipWhile(a=>a!="--resume-hull-controller").Skip(1).First());
                var game=PhysicsControllerGame.FromSave(bytes);Check(bytes.AsSpan().SequenceEqual(game.Save()),"new-pid-hull-game-canonical");
                Step(game,8);Check(game.Save().AsSpan().SequenceEqual(File.ReadAllBytes(args.SkipWhile(a=>a!="--expected").Skip(1).First())),"new-pid-eight-tick-hull-game-exact");
            }
            else
            {
                checks.AddRange(ControllerHullChecks.Run(output));Production(output);checks.AddRange(CompoundHullVerification.Run(output));
            }
        }
        catch(Exception e){failure=e.ToString();}
        using var stream=File.Create(Path.Combine(output,"report.json"));using var w=new Utf8JsonWriter(stream,new(){Indented=true});
        w.WriteStartObject();w.WriteString("status",failure is null?"passed":"failed");w.WriteNumber("processId",Environment.ProcessId);w.WriteNumber("checks",checks.Count);w.WriteStartArray("results");foreach(var check in checks)w.WriteStringValue(check);w.WriteEndArray();if(failure is null)w.WriteNull("failure");else w.WriteString("failure",failure);w.WriteString("scope","Targeted Windows CoreCLR Compound Hull, Coupled Controller and owned Game authoring; no old full matrix or shipping certification.");w.WriteEndObject();
        Console.WriteLine($"Hull Controller: {checks.Count}; {failure??"passed"}");return failure is null?0:1;
    }
    private static void Production(string output)
    {
        var game=new PhysicsControllerGame(PhysicsControllerProfile.Coupled26);var old=game.Save();
        Check(!game.ConvexHullEnabled&&old.AsSpan(0,8).SequenceEqual("PHYCGM26"u8),"old-primitive-game-header-preserved");
        var entity=ControllerScene.Entity(300);var geometry=PhysicsControllerGame.HullPresetGeometry(true);
        var body=RigidShapeMassProperties.CreateBody(300,S,geometry,new(2*S,S,2*S),isStatic:true);
        var command=PhysicsControllerGame.CreateBodyCommand(entity,body);Do(game,command);
        Check(game.ConvexHullEnabled&&game.StructuralPendingCount==1&&game.Save().AsSpan(0,8).SequenceEqual("PHYCGM30"u8),"owned-complete-compound-hull-pending-game30");
        var pending=game.Save();var loaded=PhysicsControllerGame.FromSave(pending);Check(loaded.Save().AsSpan().SequenceEqual(pending),"26-initial-30-pending-canonical-replay");
        Step(game);Step(loaded);Check(game.Save().AsSpan().SequenceEqual(loaded.Save())&&game.BodyGeometry(entity).Equals(geometry),"pending-hull-enters-one-rigid-ecs-tick");
        Check(game.PhysicsQueries.RaycastAll(new(2*S-3*S/8,S,4*S),-PhysicsVector3.UnitZ,Fix64.FromRaw(4*S)).Any(h=>h.Entity==entity),"new-owned-geometry-query-owner");
        Check(game.AuthoringInspectJson().Contains("vertices",StringComparison.Ordinal)&&game.ActiveExecutionContract.Contains("v30",StringComparison.Ordinal),"hull-definition-inspect-complete-geometry-contract");
        var frame=new PhysicsControllerPresentation("hull-controller-fixture").Frame(game);frame.Scene.Validate();
        Check(frame.Scene.Instances.Count(i=>frame.Scene.Meshes[i.MeshIndex].Id.Contains("/hull/",StringComparison.Ordinal))==2,"compound-real-child-mesh-presentation");
        Held(game,()=>_=game.BodyDefinition(entity),"hull-primitive-cas-explicitly-refused");
        Held(game,()=>Do(game,new("hull-body-spawn",[ControllerScene.Entity(301).ToString(),command.Arguments[1]+"\n"])),"noncanonical-hull-descriptor-held");
        Held(game,()=>Do(game,new("hull-body-spawn",[ControllerScene.Entity(301).ToString(),new('A',MaximumDescriptor())])),"oversized-hull-descriptor-held");
        Do(game,game.ControllerInputCommand(game.Observe().CoupledControllers[0].Entity,game.Observe().CoupledControllers[0].Handle,new(default)));
        Step(game,128);var checkpoint=game.Save();Check(PhysicsControllerGame.FromSave(checkpoint).Save().AsSpan().SequenceEqual(checkpoint)&&game.HistoryCheckpointSequence>0,"26-initial-30-retained-history-checkpoint");
        var warm=game.Save();File.WriteAllBytes(Path.Combine(output,"warm.game"),warm);var next=PhysicsControllerGame.FromSave(warm);Step(next,8);File.WriteAllBytes(Path.Combine(output,"final.game"),next.Save());Check(next.Replay(),"hull-game-warm-replay");
        Do(game,game.BodyDestroyCommand(entity));Step(game);Check(game.ConvexHullEnabled&&game.Save().AsSpan(0,8).SequenceEqual("PHYCGM30"u8)&&game.Replay(),"hull-delete-retains-profile-and-history");
        foreach(var profile in new[]{PhysicsControllerProfile.Material27,PhysicsControllerProfile.Joint28})
        {var owner=new PhysicsControllerGame(profile);Do(owner,PhysicsControllerGame.CreateBodyCommand(entity,body));var bytes=owner.Save();Check(PhysicsControllerGame.FromSave(bytes).Save().AsSpan().SequenceEqual(bytes)&&owner.ControllerProfile==profile&&owner.SupportsMaterials,"hull30-retains-"+profile+"-capabilities");}
        var factory=new PhysicsControllerGame(PhysicsControllerProfile.Coupled26);string source=File.ReadAllText("src/Samples.PhysicsController/PhysicsControllerLogic.cs");
        var host=new DevelopmentOwner(factory,source).Prepare(command,static(s,d)=>checked(s+d));host=host.Prepare(new("step",[]),static(s,d)=>checked(s+d));
        var restoredHost=DevelopmentOwner.Load(host.Save(),factory,static(s,d)=>checked(s+d));Check(restoredHost.Save().AsSpan().SequenceEqual(host.Save()),"console-host-hull-command-fullstate-load");
        var changed=host.PrepareCode(source+"\n");var replayed=changed.Prepare(new("replay",[]),static(s,d)=>checked(s+d));Check(replayed.Game.Save().AsSpan().SequenceEqual(changed.Game.Save())&&changed.Control.Contract==factory.Contract,"console-hull-method-reload-replay-stable-host-contract");
        var unsupported=new PhysicsControllerGame(PhysicsControllerProfile.Integrated24);Held(unsupported,()=>Do(unsupported,command),"old-integrated-hull-profile-explicit-refusal");
    }
    private static int MaximumDescriptor()=>PhysicsControllerGame.MaximumHullBodyDescriptorCharacters+4;
    private static void Held(PhysicsControllerGame game,Action action,string name)
    {var old=game.Save();bool refused=false;try{action();}catch(Exception e)when(e is DevelopmentException or RigidBodyException or Engine.Simulation.EcsException){refused=true;}Check(refused&&game.Save().AsSpan().SequenceEqual(old),name);}
}
