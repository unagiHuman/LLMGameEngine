using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutableController;

internal static partial class ControllerGameChecks
{
    private static DevelopmentOwner PendingFixture()
    {
        var owner=new DevelopmentOwner(new PhysicsMutableControllerGame(),source);
        for(int i=0;i<8;i++){owner=Apply(owner,Command("floor"));owner=Apply(owner,Command("step"));}
        owner=owner.PrepareCode(doubleSource);
        owner=Apply(owner,PhysicsMutableControllerGame.CreatePlaneCommand(Id(300),new(300,PhysicsVector3.UnitX,-8*S)));
        owner=Apply(owner,PhysicsMutableControllerGame.CreateMeshCommand(Id(301),new(301,MutableControllerScene.Mesh(),new(8*S,0,0))));
        var game=Game(owner);owner=Apply(owner,game.BodyEditCommand(MutableControllerScene.ActorEntity,game.BodyDefinition(MutableControllerScene.ActorEntity)with{MassRaw=2*S}));
        owner=Apply(owner,Command("spawn",Id(500).ToString(),"pending note"));owner=Apply(owner,Command("set-field",MutableControllerScene.ActorEntity.ToString(),PhysicsMutableControllerGame.ScoreId.ToString(),PhysicsMutableControllerGame.ValueId.ToString(),"10"));
        owner=Apply(owner,Game(owner).InputCommand(new(new(0,0,S/256))));owner=Apply(owner,Command("floor"));
        Check("mixed-owner-complete-pending",Game(owner).Tick==8&&Game(owner).PendingCount==5&&Game(owner).Session.PendingInput is not null&&Game(owner).Session.PendingKinematicTargets.Length==1);return owner;
    }
    private static DevelopmentOwner StageFixture()
    {
        var owner=new DevelopmentOwner(FindStage(),source).PrepareCode(doubleSource);
        owner=Apply(owner,Game(owner).InputCommand(new(new(S/256,0,0))));
        owner=Apply(owner,PhysicsMutableControllerGame.CreatePlaneCommand(Id(300),new(300,PhysicsVector3.UnitX,-8*S)));
        Check("stage-owner-complete-pending",Game(owner).Session.State.StepProgress is not null&&Game(owner).Session.StepTarget is not null&&Game(owner).PendingCount==1&&Game(owner).Session.PendingInput is not null);return owner;
    }
    private static void Produce(DevelopmentOwner owner,string output,string mode)
    {
        byte[] pending=owner.Save();File.WriteAllBytes(Path.Combine(output,"pending.devhost"),pending);long start=owner.Game.Tick;
        var replay=DevelopmentOwner.Load(pending,new PhysicsMutableControllerGame(),Double);
        Equal(mode+"-pending-full-owner-canonical",pending,replay.Save());
        var first=Continue(owner,mode);var second=Continue(replay,mode);
        Equal(mode+"-same-pid-128-complete-owner-states",Rows(first.Rows),Rows(second.Rows));Equal(mode+"-same-pid-128-complete-events",first.Events,second.Events);Equal(mode+"-same-pid-128-final",first.Owner.Save(),second.Owner.Save());
        WriteRows(output,first.Rows,first.EventRows);File.WriteAllBytes(Path.Combine(output,"events.bin"),first.Events);File.WriteAllBytes(Path.Combine(output,"final.devhost"),first.Owner.Save());WritePid(Path.Combine(output,"producer.json"),mode,start,first.Owner.Game.Tick,pending,first.Owner.Save());
        if(mode=="mixed"){rows.AddRange(first.Rows);events.AddRange(first.EventRows);}
    }
    private static (DevelopmentOwner Owner,string[] Rows,string[] EventRows,byte[] Events) Continue(DevelopmentOwner owner,string mode)
    {
        long start=owner.Game.Tick;var stateRows=new List<string>();var eventRows=new List<string>();var results=new List<MutableControllerStepResult>();var actor=Game(owner).Session.ControllerHandle;
        for(int i=0;i<128;i++)
        {
            if(mode=="mixed")
            {
                if(i!=0&&i%16==0)
                {
                    var game=Game(owner);foreach(uint collider in new uint[]{300,301}){var entity=game.Session.PhysicsBindings.Single(b=>b.ColliderId==collider).EntityId;owner=Apply(owner,Game(owner).TerrainDestroyCommand(entity));}
                    owner=Apply(owner,PhysicsMutableControllerGame.CreatePlaneCommand(Id((uint)(10000+i)),new(300,PhysicsVector3.UnitX,-8*S)));
                    owner=Apply(owner,PhysicsMutableControllerGame.CreateMeshCommand(Id((uint)(20000+i)),new(301,MutableControllerScene.Mesh(),new(8*S,0,0))));
                    game=Game(owner);var definition=game.BodyDefinition(MutableControllerScene.ActorEntity);owner=Apply(owner,game.BodyEditCommand(MutableControllerScene.ActorEntity,definition with{MassRaw=definition.MassRaw==S?2*S:S}));
                }
                if(i!=0)
                {
                    var game=Game(owner);var floor=game.Session.Physics.Bodies.Single(b=>b.State.Definition.Id==MutableControllerScene.PlatformId);
                    owner=Apply(owner,game.TargetCommand(MutableControllerScene.PlatformEntity,floor.State.Position+new PhysicsVector3((i%2==0?1:-1)*S/256,0,0)));
                    owner=Apply(owner,Game(owner).InputCommand(new(new(0,0,(i%2==0?1:-1)*S/256),i%32==0)));
                }
            }
            else if(i!=0)owner=Apply(owner,Game(owner).InputCommand(new(new(S/256,0,0))));
            owner=Apply(owner,Command("step"));var accepted=Game(owner);var step=accepted.LastStep!;var session=accepted.Session;
            Check(mode+"-single-clock-mirror-"+Raw(i),session.Tick==start+i+1&&session.World.Tick==session.Tick&&session.Physics.Tick==session.Tick&&session.ControllerHandle==actor&&step.Ecs.Tick==session.Tick);
            Check(mode+"-all-pending-consumed-"+Raw(i),session.PendingCount==0&&session.PendingInput is null&&session.PendingKinematicTargets.Length==0);
            var pose=session.GetComponent(MutableControllerScene.ActorEntity,EcsPhysicsSession.PoseComponentId);var body=session.Physics.Bodies.Single(b=>b.State.Definition.Id==MutableControllerScene.ActorId);
            Check(mode+"-exact-primary-pose-"+Raw(i),pose.Get(EcsPhysicsSession.PositionXField).Raw==body.State.Position.XRaw&&pose.Get(EcsPhysicsSession.PositionYField).Raw==body.State.Position.YRaw&&pose.Get(EcsPhysicsSession.PositionZField).Raw==body.State.Position.ZRaw);
            var rawEvents=EventBytes([step]);stateRows.Add(Raw(accepted.Tick)+"\t"+Convert.ToBase64String(owner.Save()));eventRows.Add(Raw(accepted.Tick)+"\t"+Convert.ToBase64String(rawEvents));results.Add(step);
        }
        Check(mode+"-real-128-ticks",owner.Game.Tick==start+128&&stateRows.Count==128);
        Equal(mode+"-final-full-external-replay",owner.Save(),DevelopmentOwner.Load(owner.Save(),new PhysicsMutableControllerGame(),Double).Save());
        if(mode=="stage")Check("continued-stage-has-cleared-old-progress",Game(owner).Session.State.StepProgress is null);
        return(owner,stateRows.ToArray(),eventRows.ToArray(),EventBytes(results));
    }
    private static void Resume(string path,string output)
    {
        path=Path.GetFullPath(path);string origin=Path.GetDirectoryName(path)!;using var producer=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(origin,"producer.json")));
        int pid=producer.RootElement.GetProperty("pid").GetInt32();string mode=producer.RootElement.GetProperty("mode").GetString()!;
        Check(mode+"-resume-real-different-pid",pid!=Environment.ProcessId);byte[] pending=File.ReadAllBytes(path);var owner=DevelopmentOwner.Load(pending,new PhysicsMutableControllerGame(),Double);long start=owner.Game.Tick;
        Equal(mode+"-resume-owned-pending",pending,owner.Save());Check(mode+"-resume-source-and-pending",owner.ActiveSource==doubleSource&&Game(owner).Session.PendingInput is not null&&Game(owner).PendingCount>0);
        var result=Continue(owner,mode);Equal(mode+"-resume-all-128-complete-state",Rows(result.Rows),File.ReadAllBytes(Path.Combine(origin,"states.tsv")));Equal(mode+"-resume-all-raw-events",result.Events,File.ReadAllBytes(Path.Combine(origin,"events.bin")));Equal(mode+"-resume-final",result.Owner.Save(),File.ReadAllBytes(Path.Combine(origin,"final.devhost")));
        rows.AddRange(result.Rows);events.AddRange(result.EventRows);WriteRows(output,result.Rows,result.EventRows);File.WriteAllBytes(Path.Combine(output,"events.bin"),result.Events);File.WriteAllBytes(Path.Combine(output,"final.devhost"),result.Owner.Save());WritePid(Path.Combine(output,"consumer.json"),mode,start,result.Owner.Game.Tick,pending,result.Owner.Save(),pid);
    }
    private static byte[] Rows(IEnumerable<string> values)=>DevelopmentFormat.Utf8.GetBytes(string.Join('\n',values)+"\n");
    private static void WriteRows(string output,IEnumerable<string> states,IEnumerable<string> values)
    {File.WriteAllBytes(Path.Combine(output,"states.tsv"),Rows(states));File.WriteAllBytes(Path.Combine(output,"events.tsv"),Rows(values));}
    private static void WritePid(string path,string mode,long start,long end,byte[] input,byte[] final,int? producer=null)
    {
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream)){writer.WriteStartObject();writer.WriteNumber("pid",Environment.ProcessId);writer.WriteString("runtime",RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT");writer.WriteString("mode",mode);writer.WriteNumber("startTick",start);writer.WriteNumber("endTick",end);writer.WriteNumber("ticks",128);writer.WriteString("inputSha256",DevelopmentFormat.Hash(input));writer.WriteString("finalSha256",DevelopmentFormat.Hash(final));if(producer is {} p)writer.WriteNumber("producerPid",p);writer.WriteEndObject();}File.WriteAllBytes(path,stream.ToArray());
    }
    private static byte[] EventBytes(IEnumerable<MutableControllerStepResult> source)
    {
        var results=source.ToArray();using var stream=new MemoryStream();using var w=new BinaryWriter(stream,DevelopmentFormat.Utf8,true);w.Write("MCGMEV01"u8);w.Write(1u);w.Write(results.Length);
        void Vector(PhysicsVector3 v){w.Write(v.XRaw);w.Write(v.YRaw);w.Write(v.ZRaw);}
        void Trigger(TriggerEvent e){w.Write(e.Tick);w.Write(e.Pair.ColliderA);w.Write(e.Pair.ColliderB);w.Write((uint)e.Kind);}
        void Owner(EntityId e,EcsEntityHandle h){w.Write(Encoding.ASCII.GetBytes(e.ToString()));w.Write(h.Index);w.Write(h.Generation);}
        foreach(var result in results)
        {
            var d=result.Controller.Dynamics;w.Write(result.Ecs.Tick);w.Write(result.TopologyChanged);w.Write(d.WarmContactCount);w.Write(d.ContinuousImpactCount);w.Write(d.DiscardedJointWarmStartCount);w.Write(d.DiscardedContactWarmStartCount);w.Write(d.Events.Length);
            foreach(var e in d.Events){w.Write(e.Substep);var c=e.Contact;w.Write(c.BodyA);w.Write(c.BodyB);w.Write(c.FeatureId);Vector(c.Point);Vector(c.Normal);w.Write(c.PenetrationRaw);w.Write(c.ChildA);w.Write(c.ChildB);w.Write(e.NormalImpulseRaw);Vector(e.TangentImpulse);w.Write(e.Continuous);w.Write(e.ProximityBand);}
            w.Write(d.TriggerEvents.Length);foreach(var e in d.TriggerEvents)Trigger(e);w.Write(result.TopologyEvents.Length);foreach(var e in result.TopologyEvents){Trigger(e.Physics);Owner(e.EntityA,e.HandleA);Owner(e.EntityB,e.HandleB);}
            w.Write(result.Controller.Hits.Length);foreach(var h in result.Controller.Hits){w.Write(h.TargetId);w.Write(h.ChildId);w.Write(h.TriangleId);w.Write(h.SourceChildId);w.Write(h.FeatureId);w.Write(h.FractionRaw);w.Write(h.DistanceRaw);Vector(h.Point);Vector(h.Normal);w.Write(h.StartedInside);w.Write(h.ProximityBand);}
        }
        w.Flush();return stream.ToArray();
    }
}
