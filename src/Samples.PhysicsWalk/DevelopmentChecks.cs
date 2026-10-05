using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsWalk;

/// <summary>CPU acceptance through the public game, ECS, physics and development ownership APIs.</summary>
internal static class DevelopmentChecks
{
    private const long S=PhysicsWalkScene.S;
    private static readonly List<string> Payload=[],States=[];
    private static int checks;
    private static string source="";
    private static readonly EntityId Pickup=Entity(1),Reused=Entity(2);
    private static EntityId Entity(uint value)=>EntityId.Parse("53000000-0000-4000-8000-"+value.ToString("x12",CultureInfo.InvariantCulture));
    internal static int Run(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;CultureInfo.CurrentUICulture=CultureInfo.InvariantCulture;
        string? output=null,resume=null;string domain="normal";bool verify=false;
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i])
            {
                case "--development-verify":verify=true;break;
                case "--development-resume":resume=Value(args,ref i);break;
                case "--domain":domain=Value(args,ref i);break;
                case "--output":output=Value(args,ref i);break;
                default:throw new ArgumentException("Unknown development verification option: "+args[i]);
            }
            if(output is null||verify==(resume is not null)||domain is not("normal" or "stage"))throw new ArgumentException("Use --development-verify --output <new>, or --development-resume <checkpoint> --domain normal|stage --output <new>.");
            output=Path.GetFullPath(output);if(Directory.Exists(output)||File.Exists(output))throw new ArgumentException("Output must be a fresh directory.");Directory.CreateDirectory(output);
        }
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
        Payload.Clear();States.Clear();checks=0;string? failure=null;
        try
        {
            string path=Path.Combine(AppContext.BaseDirectory,"Content","PhysicsWalkLogic.cs");var file=new FileInfo(path);
            if(!file.Exists||file.Length>65536)throw new InvalidDataException("DEVELOPMENT_VERIFY_SOURCE");
            byte[] bytes=File.ReadAllBytes(path);source=DevelopmentFormat.Utf8.GetString(bytes);
            Check("compiled-source-binding",DevelopmentFormat.Hash(bytes)==DevelopmentCompiledIdentity.LogicSha256&&DevelopmentFormat.Hash(source)==DevelopmentCompiledIdentity.LogicSha256);
            if(verify)
            {
                Phase(output!,"structure-start");FieldStructureChecks();Phase(output!,"structure-complete");
                Phase(output!,"legacy-80-start");LegacyWalkChecks();Phase(output!,"legacy-80-complete");
                ResumeCase(output!,false);ResumeCase(output!,true);
            }
            else {Phase(output!,domain+"-separate-pid-load-start");Resume(File.ReadAllBytes(BoundedFile(resume!)),domain,output!);}
            Phase(output!,"complete");
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        var encoded=DevelopmentFormat.Utf8.GetBytes(string.Join('\n',Payload)+"\n");File.WriteAllBytes(Path.Combine(output!,"payload.tsv"),encoded);WriteRows(Path.Combine(output!,"states.tsv"),States);
        var report=new DevelopmentGameReport(failure is null?"passed":"failed",RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",Environment.ProcessId,
            checks,States.Count,DevelopmentFormat.Hash(encoded),DevelopmentFormat.Hash(source),failure,
            "Compiled game CPU ownership, ECS FIFO/field overlay and complete pending normal/staged controller checkpoints. Every row records full Save/mirror/raw events; completed nonempty16Tick branches replay before PrepareCode, pending checkpoints/separatePID/final partial branches explicitly replay. Current game codec at16Tick; checkpoint/separatePID/final strict Owner.Load validates all branch starts. Prior starts immutable, boundary Probe covers corruption. Normal/stage each128 continuation. No IL/GPU/Console acceptance.");
        File.WriteAllBytes(Path.Combine(output!,"report.json"),JsonSerializer.SerializeToUtf8Bytes(report,DevelopmentChecksJson.Default.DevelopmentGameReport));
        Console.WriteLine(report.Status+" development checks="+checks.ToString(CultureInfo.InvariantCulture));return failure is null?0:1;
    }
    private static string Value(string[] args,ref int i)=>++i<args.Length?args[i]:throw new ArgumentException("Missing option value.");
    private static string BoundedFile(string path)
    {var file=new FileInfo(path);if(!file.Exists||file.Length>DevelopmentFormat.MaximumCheckpointBytes)throw new InvalidDataException("DEVELOPMENT_VERIFY_CHECKPOINT_SIZE");return path;}
    private static void WriteRows(string path,IEnumerable<string> rows)=>File.WriteAllBytes(path,DevelopmentFormat.Utf8.GetBytes(string.Join('\n',rows)+"\n"));
    private static void Phase(string output,string name,long? tick=null)
        =>File.AppendAllText(Path.Combine(output,"phase.txt"),DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture)+"\t"+name+(tick is { } value?"\t"+Raw(value):"")+"\n",DevelopmentFormat.Utf8);
    private static void Check(string name,bool passed)
    {if(!passed)throw new InvalidOperationException("DEVELOPMENT_VERIFY_ASSERT: "+name);checks++;Payload.Add("check\t"+name+"\tok");}
    private static void Equal(string name,byte[] a,byte[] b)=>Check(name,a.AsSpan().SequenceEqual(b));
    private static PhysicsWalkEcsGame Game(DevelopmentOwner owner)=>(PhysicsWalkEcsGame)owner.Game;
    private static DevelopmentOwner NewOwner()=>new(new PhysicsWalkEcsGame(),source);
    private static DevelopmentOwner Command(DevelopmentOwner owner,string action,params string[] arguments)=>owner.Prepare(new(action,arguments),ReloadGameplay.Step);
    private static string Raw(long value)=>value.ToString(CultureInfo.InvariantCulture);
    private static DevelopmentOwner Input(DevelopmentOwner owner,CapsuleControllerInput input)=>Command(owner,"input",Raw(input.Translation.XRaw),Raw(input.Translation.YRaw),Raw(input.Translation.ZRaw),input.Jump?"true":"false");
    private static DevelopmentOwner Set(DevelopmentOwner owner,EntityId entity,ComponentId component,FieldId field,string value)
        =>Command(owner,"set",entity.ToString(),component.ToString(),field.ToString(),value);
    private static EcsComponent Effective(PhysicsWalkEcsGame game,EntityId id,ComponentId component)
    {
        var world=game.Bridge.World;if(!world.TryGetHandle(id,out var handle))throw new InvalidOperationException("DEVELOPMENT_VERIFY_ENTITY");
        var command=world.PendingCommands.LastOrDefault(c=>c.Handle==handle&&((c.Kind is EcsCommandKind.Add or EcsCommandKind.Set)&&c.Component?.ComponentId==component||c.Kind==EcsCommandKind.Remove&&c.ComponentId==component));
        if(command?.Component is { } pending)return pending;return world.GetComponent(id,component);
    }
    private static void RejectedHeld(string name,PhysicsWalkEcsGame game,DevelopmentCommand command,string expected)
    {
        byte[] before=game.Save();string error="none";try{game.Execute(command,ReloadGameplay.Step);}catch(Exception e){error=e.Message;}
        Check(name+"-rejected",error==expected);Equal(name+"-all-bytes-held",game.Save(),before);
    }
    private static void FieldStructureChecks()
    {
        var owner=NewOwner();owner=Command(owner,"spawn",Pickup.ToString(),"pickup");owner=Command(owner,"rng");
        BigInteger random=((BigInteger)0x6d6f7665*BigInteger.Parse("6364136223846793005",CultureInfo.InvariantCulture)+BigInteger.Parse("1442695040888963407",CultureInfo.InvariantCulture))&((BigInteger.One<<64)-1);
        uint expectedRandom=(uint)(random>>32);owner=Set(owner,PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.ScoreId,PhysicsWalkEcsGame.ValueId,"41");
        var pending=Effective(Game(owner),PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.ScoreId);
        Check("rng-then-field-overlay-pending",pending.Get(PhysicsWalkEcsGame.ValueId).Raw==41&&pending.Get(PhysicsWalkEcsGame.RandomId).Raw==expectedRandom&&Game(owner).Bridge.World.RngCursor==1);
        owner=Advance(owner,false,"structure",out var result);Record("structure",owner,result);
        var game=Game(owner);var originalHandle=game.Bridge.World.Get(Pickup).Handle;
        Check("spawn-flushed-components",game.Bridge.World.Get(Pickup).Components.Length==2&&game.Score==ReloadGameplay.Step(41,1));
        owner=Set(owner,Pickup,PhysicsWalkEcsGame.LabelId,PhysicsWalkEcsGame.NameId,"収集品🙂");
        owner=Set(owner,Pickup,PhysicsWalkEcsGame.LabelId,PhysicsWalkEcsGame.EnabledId,"false");
        pending=Effective(Game(owner),Pickup,PhysicsWalkEcsGame.LabelId);
        Check("name-then-enabled-overlay-pending",pending.Get(PhysicsWalkEcsGame.NameId).Text=="収集品🙂"&&pending.Get(PhysicsWalkEcsGame.EnabledId).Raw==0);
        owner=Advance(owner,false,"structure",out result);Record("structure",owner,result);
        var label=Game(owner).Bridge.World.GetComponent(Pickup,PhysicsWalkEcsGame.LabelId);
        Check("name-then-enabled-overlay-applied",label.Get(PhysicsWalkEcsGame.NameId).Text=="収集品🙂"&&label.Get(PhysicsWalkEcsGame.EnabledId).Raw==0);
        owner=Command(owner,"remove-label",Pickup.ToString());owner=Command(owner,"add-label",Pickup.ToString());
        owner=Set(owner,Pickup,PhysicsWalkEcsGame.LabelId,PhysicsWalkEcsGame.NameId,"restored");owner=Advance(owner,false,"structure",out result);Record("structure",owner,result);
        label=Game(owner).Bridge.World.GetComponent(Pickup,PhysicsWalkEcsGame.LabelId);
        Check("remove-add-set-fifo",label.Get(PhysicsWalkEcsGame.NameId).Text=="restored"&&label.Get(PhysicsWalkEcsGame.EnabledId).Raw==1);
        owner=Command(owner,"destroy",Pickup.ToString());owner=Command(owner,"spawn",Reused.ToString(),"reused");
        owner=Advance(owner,false,"structure",out result);Record("structure",owner,result);
        var world=Game(owner).Bridge.World;var reused=world.Get(Reused).Handle;
        Check("uuid-destroy-generation-reuse",!world.TryGetHandle(Pickup,out _)&&reused.Index==originalHandle.Index&&reused.Generation==originalHandle.Generation+1);
        var acceptedGame=Game(owner);byte[] acceptedBytes=acceptedGame.Save();var ownedFork=(PhysicsWalkEcsGame)acceptedGame.Fork();
        Equal("game-fork-full-save",ownedFork.Save(),acceptedBytes);ownedFork.Execute(new("rng",[]),ReloadGameplay.Step);ownedFork.Execute(new("jump",[]),ReloadGameplay.Step);ownedFork.Execute(new("step",[]),ReloadGameplay.Step);
        Equal("game-fork-change-original-held",acceptedGame.Save(),acceptedBytes);
        var acceptedWalk=acceptedGame.Walk;byte[] acceptedWalkBytes=acceptedWalk.Save();var walkFork=acceptedWalk.Fork();
        Equal("walk-fork-full-save",walkFork.Save(),acceptedWalkBytes);walkFork.QueueJump();walkFork.Step();Equal("walk-fork-tape-and-pending-owned",acceptedWalk.Save(),acceptedWalkBytes);
        ReplayCheckpoint("structure-final",owner);StrictCheckpoint("structure-final",owner);
        game=Game(owner);RejectedHeld("pinned-root-destroy",game,new("destroy",[PhysicsWalkScene.ActorEntity.ToString()]),"ECS_PHYSICS_PINNED_ROOT");
        RejectedHeld("protected-pose-write",game,new("set",[PhysicsWalkScene.ActorEntity.ToString(),EcsPhysicsSession.PoseComponentId.ToString(),EcsPhysicsSession.PositionXField.ToString(),"0"]),"ECS_PHYSICS_PROTECTED_COMPONENT");
        game.Execute(new("spawn",[Reused.ToString(),"duplicate"]),ReloadGameplay.Step);
        RejectedHeld("late-structural-failure",game,new("step",[]),"ECS_ENTITY_DUPLICATE");
        var pendingGame=Game(owner);pendingGame.Execute(new("rng",[]),ReloadGameplay.Step);pendingGame.Execute(new("input",[Raw(S/64),"0","0","false"]),ReloadGameplay.Step);
        RejectedHeld("invalid-input-with-pending",pendingGame,new("input",["0","1","0","false"]),"CONTROLLER_INPUT");
        var late=new PhysicsWalkEcsGame();late.Execute(new("spawn",[Entity(9).ToString(),"late"]),ReloadGameplay.Step);late.Execute(new("rng",[]),ReloadGameplay.Step);
        late.Execute(new("floor-target",[Raw(S/8),Raw(S/8),"0"]),ReloadGameplay.Step);late.Execute(new("input",[Raw(S/64),"0","0","false"]),ReloadGameplay.Step);
        RejectedHeld("late-controller-failure-with-ecs",late,new("step",[]),"CONTROLLER_TARGET_DISTANCE");
    }
    private static void LegacyWalkChecks()
    {
        var owner=NewOwner();var old=new PhysicsWalkGame();bool entered=false,exited=false;
        for(int i=0;i<80;i++)
        {
            var input=PhysicsWalkScene.ScriptedInput(owner.Game.Tick);owner=Input(owner,input);old.QueueInput(input);var expected=old.Step();
            owner=Command(owner,"step");owner=Split(owner);var actual=Game(owner);
            Equal("legacy-scripted-full-save-"+i,actual.Walk.Save(),old.Save());Equal("legacy-scripted-physics-"+i,actual.Bridge.Physics.Save(),old.StateBytes);
            entered|=expected.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Enter);
            exited|=expected.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Exit);
            Record("legacy",owner,expected);
        }
        Check("legacy-game-trigger-and-goal",entered&&exited&&old.GoalReached&&Game(owner).Walk.GoalReached);
    }
    private static DevelopmentOwner Split(DevelopmentOwner owner)
    {
        long tick=owner.Game.Tick;if(tick==0||tick%16!=0)return owner;
        // Check the completed branch before replacing it with a new empty branch.
        Check("completed-branch-nonempty-"+tick,owner.Control.Branches[^1].Commands.Length!=0);
        ReplayCheckpoint("completed-branch-"+tick,owner);return owner.PrepareCode(source);
    }
    private static DevelopmentOwner Advance(DevelopmentOwner owner,bool stage,string label,out PhysicsSessionStepResult result)
    {
        var game=Game(owner);if(game.Tick%23==0)owner=Command(owner,"rng");game=Game(owner);
        if(game.Walk.Session.PendingInput is null)owner=Input(owner,stage?new(new(S/256,0,0)):PhysicsWalkScene.ScriptedInput(game.Tick));
        var oracle=Game(owner).Walk;result=oracle.Step();owner=Command(owner,"step");owner=Split(owner);
        Equal(label+"-step-primary-oracle-"+owner.Game.Tick,Game(owner).Walk.Save(),oracle.Save());return owner;
    }
    private static void Mirror(PhysicsWalkEcsGame game,string name)
    {
        var bridge=game.Bridge;var walk=game.Walk;Equal(name+"-primary-mirror-bytes",walk.StateBytes,bridge.Physics.Save());
        var world=bridge.World;bool valid=world.Tick==walk.Tick;
        foreach(var pose in walk.Session.Poses)
        {
            var component=world.GetComponent(pose.EntityId,EcsPhysicsSession.PoseComponentId);
            valid&=component.Get(EcsPhysicsSession.PositionXField).Raw==pose.Position.XRaw&&component.Get(EcsPhysicsSession.PositionYField).Raw==pose.Position.YRaw&&component.Get(EcsPhysicsSession.PositionZField).Raw==pose.Position.ZRaw
                &&component.Get(EcsPhysicsSession.OrientationXField).Raw==pose.Orientation.XRaw&&component.Get(EcsPhysicsSession.OrientationYField).Raw==pose.Orientation.YRaw&&component.Get(EcsPhysicsSession.OrientationZField).Raw==pose.Orientation.ZRaw&&component.Get(EcsPhysicsSession.OrientationWField).Raw==pose.Orientation.WRaw
                &&component.Get(EcsPhysicsSession.VelocityXField).Raw==pose.Velocity.XRaw&&component.Get(EcsPhysicsSession.VelocityYField).Raw==pose.Velocity.YRaw&&component.Get(EcsPhysicsSession.VelocityZField).Raw==pose.Velocity.ZRaw;
            var binding=world.GetComponent(pose.EntityId,EcsPhysicsSession.BindingComponentId);
            valid&=binding.Get(EcsPhysicsSession.ColliderIdField).Raw==pose.ColliderId&&binding.Get(EcsPhysicsSession.ColliderKindField).Raw==(long)pose.Kind&&binding.Get(EcsPhysicsSession.KinematicField).Raw==(pose.IsKinematic?1:0);
        }
        valid&=!world.HasComponent(PhysicsWalkScene.PlaneEntity,EcsPhysicsSession.PoseComponentId);Check(name+"-all-raw-pose-fields",valid);
    }
    private static void Record(string domain,DevelopmentOwner owner,PhysicsSessionStepResult result)
    {
        byte[] save=owner.Save();var game=Game(owner);string name=domain+"-"+game.Tick;
        // All raw snapshots/events and mirrors remain observed. Replay checks the complete
        // nonempty branch in Split before PrepareCode, plus pending/resume/final boundaries.
        // Earlier starts are immutable; strict Owner.Load checks all starts at real boundaries.
        if(game.Tick%16==0)Equal(name+"-current-game-canonical",game.Load(game.Save()).Save(),game.Save());
        Mirror(game,name);
        string row=domain+"\t"+Raw(game.Tick)+"\t"+Convert.ToBase64String(save)+"\t"+Convert.ToBase64String(RawEvents(game.Tick,result));States.Add(row);Payload.Add("state\t"+row);
    }
    private static void StrictCheckpoint(string name,DevelopmentOwner owner)
    {
        byte[] save=owner.Save();var loaded=DevelopmentOwner.Load(save,new PhysicsWalkEcsGame(),ReloadGameplay.Step,replay:false);
        Equal(name+"-strict-load",loaded.Save(),save);
    }
    private static void ReplayCheckpoint(string name,DevelopmentOwner owner)
    {
        byte[] save=owner.Save();Equal(name+"-active-branch-replay",owner.Prepare(new("replay",[]),ReloadGameplay.Step).Save(),save);
    }
    private static DevelopmentOwner ResumeFixture(bool stage)
    {
        var owner=NewOwner();if(stage)
        {
            for(int i=0;i<320&&Game(owner).Walk.Session.Controller.State.StepProgress is null;i++)
            {owner=Input(owner,new(new(S/256,0,0)));owner=Command(owner,"step");owner=Split(owner);}
            Check("stage-entered-before-320",Game(owner).Walk.Session.Controller.State.StepProgress is not null);
        }
        else for(int i=0;i<8;i++){owner=Input(owner,PhysicsWalkScene.ScriptedInput(owner.Game.Tick));owner=Command(owner,"step");}
        string domain=stage?"stage":"normal";owner=Command(owner,"spawn",Entity(stage?11u:10u).ToString(),domain+" pending");
        owner=Command(owner,"add-label",PhysicsWalkScene.ActorEntity.ToString());owner=Set(owner,PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.LabelId,PhysicsWalkEcsGame.NameId,domain+" 保存🙂");
        owner=Set(owner,PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.LabelId,PhysicsWalkEcsGame.EnabledId,"false");owner=Command(owner,"rng");
        owner=Set(owner,PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.ScoreId,PhysicsWalkEcsGame.ValueId,"777");
        owner=Input(owner,stage?new(new(S/256,0,0)):PhysicsWalkScene.ScriptedInput(owner.Game.Tick,true));
        if(stage)
        {var floor=Game(owner).Walk.Session.GetPose(PhysicsWalkScene.FloorEntity);owner=Command(owner,"floor-target",Raw(floor.Position.XRaw),Raw(floor.Position.YRaw),Raw(floor.Position.ZRaw));}
        else owner=Command(owner,"floor");
        var game=Game(owner);Check(domain+"-full-pending-domains",game.Walk.PendingCount==2&&game.Bridge.World.PendingCommands.Any(c=>c.Kind==EcsCommandKind.Create)&&game.Bridge.World.PendingCount>=6&&game.Bridge.World.RngCursor>=1
            &&Effective(game,PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.ScoreId).Get(PhysicsWalkEcsGame.ValueId).Raw==777&&Effective(game,PhysicsWalkScene.ActorEntity,PhysicsWalkEcsGame.LabelId).Get(PhysicsWalkEcsGame.EnabledId).Raw==0);
        Mirror(game,domain+"-pending");return owner;
    }
    private static void ResumeCase(string output,bool stage)
    {
        string domain=stage?"stage":"normal";Phase(output,domain+"-fixture-start");var owner=ResumeFixture(stage);byte[] checkpoint=owner.Save();Phase(output,domain+"-fixture-ready",owner.Game.Tick);
        Phase(output,domain+"-checkpoint-load-start",owner.Game.Tick);
        File.WriteAllBytes(Path.Combine(output,domain+"-resume.devhost"),checkpoint);Equal(domain+"-checkpoint-load",DevelopmentOwner.Load(checkpoint,new PhysicsWalkEcsGame(),ReloadGameplay.Step).Save(),checkpoint);
        ReplayCheckpoint(domain+"-checkpoint",owner);
        var pendingGame=Game(owner);RejectedHeld(domain+"-invalid-input-holds-full-pending",pendingGame,new("input",["0","1","0","false"]),"CONTROLLER_INPUT");
        Phase(output,domain+"-checkpoint-validated",owner.Game.Tick);int start=States.Count;using var events=new MemoryStream();using var writer=new BinaryWriter(events,DevelopmentFormat.Utf8,true);
        Phase(output,domain+"-128-continuation-start",owner.Game.Tick);
        for(int i=0;i<128;i++)
        {owner=Advance(owner,stage,domain,out var result);Record(domain,owner,result);byte[] raw=RawEvents(owner.Game.Tick,result);writer.Write(raw.Length);writer.Write(raw);}
        Phase(output,domain+"-128-continuation-complete",owner.Game.Tick);writer.Flush();WriteRows(Path.Combine(output,domain+"-expected.tsv"),States.Skip(start));File.WriteAllBytes(Path.Combine(output,domain+"-events-expected.bin"),events.ToArray());
        Phase(output,domain+"-final-load-start",owner.Game.Tick);
        ReplayCheckpoint(domain+"-final",owner);StrictCheckpoint(domain+"-final",owner);File.WriteAllBytes(Path.Combine(output,domain+"-final.devhost"),owner.Save());
        Check(domain+"-spawn-applied",Game(owner).Bridge.World.TryGetHandle(Entity(stage?11u:10u),out _));
        if(stage)Check("stage-finite-progress-completed",Game(owner).Walk.Session.Controller.State.StepProgress is null&&Game(owner).Walk.Session.GroundEntity==PhysicsWalkScene.StepEntity);Phase(output,domain+"-complete",owner.Game.Tick);
    }
    private static void Resume(byte[] checkpoint,string domain,string output)
    {
        var owner=DevelopmentOwner.Load(checkpoint,new PhysicsWalkEcsGame(),ReloadGameplay.Step);Check("resume-compiled-source",owner.ActiveSource==source);bool stage=domain=="stage";
        Check("resume-domain-pending",Game(owner).Walk.PendingCount==2&&(!stage||Game(owner).Walk.Session.Controller.State.StepProgress is not null));
        ReplayCheckpoint(domain+"-separate-pid-load",owner);
        Phase(output,domain+"-separate-pid-load-complete",owner.Game.Tick);Phase(output,domain+"-128-continuation-start",owner.Game.Tick);
        using var events=new MemoryStream();using var writer=new BinaryWriter(events,DevelopmentFormat.Utf8,true);
        for(int i=0;i<128;i++)
        {owner=Advance(owner,stage,domain,out var result);Record(domain,owner,result);byte[] raw=RawEvents(owner.Game.Tick,result);writer.Write(raw.Length);writer.Write(raw);}
        Phase(output,domain+"-128-continuation-complete",owner.Game.Tick);writer.Flush();File.WriteAllBytes(Path.Combine(output,"events.bin"),events.ToArray());Phase(output,domain+"-final-load-start",owner.Game.Tick);
        ReplayCheckpoint(domain+"-final",owner);StrictCheckpoint(domain+"-final",owner);File.WriteAllBytes(Path.Combine(output,"final.devhost"),owner.Save());Check("resume-128-full-state-rows",States.Count==128);Phase(output,domain+"-complete",owner.Game.Tick);
    }
    private static void Vector(BinaryWriter writer,PhysicsVector3 value){writer.Write(value.XRaw);writer.Write(value.YRaw);writer.Write(value.ZRaw);}
    private static void Quaternion(BinaryWriter writer,PhysicsQuaternion value){writer.Write(value.XRaw);writer.Write(value.YRaw);writer.Write(value.ZRaw);writer.Write(value.WRaw);}
    private static void Uuid(BinaryWriter writer,EntityId value)=>writer.Write(Encoding.ASCII.GetBytes(value.ToString()));
    private static byte[] RawEvents(long tick,PhysicsSessionStepResult result)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,DevelopmentFormat.Utf8,true);writer.Write("DEVPEVT1"u8);writer.Write(tick);
        var state=result.Controller.State;writer.Write(state.Grounded);writer.Write(state.GroundId);Vector(writer,state.GroundNormal);writer.Write(state.VerticalSpeedRaw);writer.Write(state.Stepped);Vector(writer,state.Carry);Vector(writer,state.Displacement);
        writer.Write(state.StepProgress.HasValue);if(state.StepProgress is { } p){Vector(writer,p.Origin);Vector(writer,p.Target);writer.Write(p.TargetId);writer.Write(p.StartedTick);Vector(writer,p.Direction);}
        writer.Write(result.Poses.Length);foreach(var pose in result.Poses){Uuid(writer,pose.EntityId);writer.Write(pose.ColliderId);writer.Write((uint)pose.Kind);Vector(writer,pose.Position);Quaternion(writer,pose.Orientation);Vector(writer,pose.Velocity);writer.Write(pose.IsKinematic);}
        writer.Write(result.TriggerEvents.Length);foreach(var e in result.TriggerEvents){writer.Write(e.Tick);Uuid(writer,e.EntityA);Uuid(writer,e.EntityB);writer.Write(e.ColliderA);writer.Write(e.ColliderB);writer.Write((uint)e.Kind);}
        writer.Write(result.Controller.Hits.Length);foreach(var h in result.Controller.Hits){writer.Write(h.TargetId);writer.Write(h.ChildId);writer.Write(h.TriangleId);writer.Write(h.SourceChildId);writer.Write(h.FeatureId);writer.Write(h.FractionRaw);writer.Write(h.DistanceRaw);Vector(writer,h.Point);Vector(writer,h.Normal);writer.Write(h.StartedInside);writer.Write(h.ProximityBand);}
        var dynamics=result.Controller.Dynamics;writer.Write(dynamics.WarmContactCount);writer.Write(dynamics.ContinuousImpactCount);writer.Write(dynamics.DiscardedJointWarmStartCount);writer.Write(dynamics.DiscardedContactWarmStartCount);
        writer.Write(dynamics.Events.Length);foreach(var e in dynamics.Events){writer.Write(e.Substep);var c=e.Contact;writer.Write(c.BodyA);writer.Write(c.BodyB);writer.Write(c.FeatureId);Vector(writer,c.Point);Vector(writer,c.Normal);writer.Write(c.PenetrationRaw);writer.Write(c.ChildA);writer.Write(c.ChildB);writer.Write(e.NormalImpulseRaw);Vector(writer,e.TangentImpulse);writer.Write(e.Continuous);writer.Write(e.ProximityBand);}
        writer.Write(dynamics.TriggerEvents.Length);foreach(var e in dynamics.TriggerEvents){writer.Write(e.Tick);writer.Write(e.Pair.ColliderA);writer.Write(e.Pair.ColliderB);writer.Write((uint)e.Kind);}
        writer.Flush();return stream.ToArray();
    }
}

internal sealed record DevelopmentGameReport(string Status,string Runtime,int ProcessId,int Checks,int Rows,string PayloadSha256,string SourceSha256,string? Failure,string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DevelopmentGameReport))]
internal partial class DevelopmentChecksJson : JsonSerializerContext;
