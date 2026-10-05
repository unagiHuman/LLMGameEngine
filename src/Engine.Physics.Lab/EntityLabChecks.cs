using System.Buffers.Binary;
using System.Text;
using Engine.Physics.Session;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void EntityRecord(string label,LabSession s)
    {
        var bytes=s.StateBytes;var events=s.LastEntityStep?.TriggerEvents??[];
        States.Add(label+"\t"+s.World.Tick+"\t"+Hash(bytes)+"\t"+Convert.ToBase64String(bytes)+"\t"+
            string.Join(';',events.Select(e=>$"{e.Tick},{e.EntityA},{e.EntityB},{e.ColliderA},{e.ColliderB},{(uint)e.Kind}")));
    }
    private static void EntityReject(string label,LabSession s,Action action)
    {
        var before=s.Save();Reject(label,action);Check(label+"-owner-held",before.AsSpan().SequenceEqual(s.Save()),"Complete State, pending, UUID tape and pause remain unchanged.");
    }
    private static void PrepareDirectEntity(PhysicsSession s)
    {
        const long S=LabFixtures.S;
        if(s.PendingInput is null)s.SetInput(LabFixtures.Entity(1),new(new(s.Tick<80?S/64:0,0,s.Tick>=64&&s.Tick<96?S/128:0)));
        if(s.PendingKinematicTargets.Length==0){var floor=s.GetPose(LabFixtures.Entity(100));s.SetKinematicTargets([new(floor.EntityId,floor.Position+new PhysicsVector3(s.Tick<32?S/128:0,0,0),floor.Orientation)]);}
    }
    private static void VerifyEntityLab(string build,string output)
    {
        const long S=LabFixtures.S;
        var s=new LabSession(LabScenario.EntitySession);var direct=LabFixtures.CreateEntitySession();
        s.QueueEntityWalk();s.QueueEntityFloor();direct.SetInput(LabFixtures.Entity(1),new(new(S/64,0,0)));
        var floor=direct.GetPose(LabFixtures.Entity(100));direct.SetKinematicTargets([new(floor.EntityId,floor.Position+new PhysicsVector3(S/128,0,0),floor.Orientation)]);
        Check("entity-real-pending",s.PendingCount==2&&s.CommandCount==0&&s.EntitySession!.PendingInput?.EntityId==LabFixtures.Entity(1),"GUI commands set actual Session pending; applied tape is still empty.");
        var copy=s.EntitySession!;copy.SetInput(copy.ControllerEntity,new(default,true));Check("entity-owner-copy",s.StateBytes.AsSpan().SequenceEqual(direct.Save()),"Returned Session is independent.");
        var pending=s.Save();var loaded=new LabSession();loaded.Load(pending);
        Check("entity-pending-load-replay",pending.AsSpan().SequenceEqual(loaded.Save())&&loaded.Replay()&&pending.AsSpan().SequenceEqual(loaded.Save()),"Both pending authorities survive Load and Replay.");
        bool enter=false,exit=false,stepped=false;var carry=PhysicsVector3.Zero;
        for(int i=0;i<80;i++)
        {
            PrepareDirectEntity(direct);var expected=direct.Step();s.Step();var result=s.LastEntityStep!.Value;
            Check("entity-direct-api-"+i,s.StateBytes.AsSpan().SequenceEqual(direct.Save())&&result.Poses.SequenceEqual(expected.Poses)
                &&result.TriggerEvents.SequenceEqual(expected.TriggerEvents)&&result.Controller.Hits.SequenceEqual(expected.Controller.Hits),"Lab routes literal Entity inputs and terrain targets through the public Session.");
            Check("entity-applied-tape-"+i,s.CommandCount==2*(i+1)&&s.PendingCount==0,"Exactly two records are committed after a successful Step.");
            enter|=result.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Enter);
            exit|=result.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Exit);
            stepped|=result.Controller.State.Stepped;carry+=result.Controller.State.Carry;EntityRecord("entity-direct",s);
        }
        var entity=s.EntitySession!;
        Check("entity-independent-move",enter&&exit&&stepped&&carry==new PhysicsVector3(S/4,0,0)&&entity.GroundEntity==LabFixtures.Entity(101)
            &&entity.GetPose(LabFixtures.Entity(1)).Position.YRaw>=11*S/16,"Actor crosses the non-solid trigger, climbs the step and receives exact 25cm carry.");
        var view=new LabView(build,"entity-physics-lab");var frame=view.Initial(s);frame.Scene.Validate();
        foreach(uint id in new uint[]{1,100,101,102,300})
        {
            var pose=entity.GetPose(LabFixtures.Entity(id));string source=$"physics/entity/{pose.EntityId}/";
            var instance=frame.Scene.Instances.Single(i=>i.SourceEntityId.StartsWith(source,StringComparison.Ordinal));
            Check("entity-pose-frame-"+id,System.Numerics.Vector3.Distance(instance.World.Translation,LabView.V(pose.Position))<1e-6f,"Body/Mesh transform comes from the owned Entity Pose.");
        }
        Check("entity-trigger-source",frame.Scene.Instances.Count(i=>i.SourceEntityId.Contains("/trigger/150/edge/",StringComparison.Ordinal))==12,"All trigger box edges carry its UUID provenance.");
        Check("entity-hud",LabView.Hud(s).Contains(entity.ControllerEntity.ToString(),StringComparison.Ordinal)&&LabView.Hud(s).Contains(entity.GroundEntity!.Value.ToString(),StringComparison.Ordinal),"Actor and ground UUIDs are shown.");
        s.QueueEntityWalk();s.QueueEntityFloor();s.QueueImpulse();s.Pause(false);
        EntityReject("entity-bad-input",s,()=>s.QueueEntityInput(new(new(0,1,0))));EntityReject("entity-wrong-jump-target",s,()=>s.QueueImpulse(100));
        s.Pause(true);var saved=s.Save();var reset=new LabSession();reset.Load(saved);
        Check("entity-jump-keeps-walk-pending",reset.EntitySession!.PendingInput?.Input==new CapsuleControllerInput(new(S/64,0,0),true)&&reset.PendingCount==2,"Jump preserves manual Entity walk and floor target.");
        var corrupt=(byte[])saved.Clone();corrupt[29]^=1;EntityReject("entity-save-hash",s,()=>s.Load(corrupt));
        foreach(int offset in new[]{16,17,21,25})
        {corrupt=(byte[])saved.Clone();if(offset==16)corrupt[offset]=2;else BinaryPrimitives.WriteUInt32LittleEndian(corrupt.AsSpan(offset),uint.MaxValue);Rehash(corrupt);var rejected=corrupt;EntityReject("entity-save-field-"+offset,s,()=>s.Load(rejected));}
        int initialLength=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(saved.AsSpan(21))),currentLength=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(saved.AsSpan(25)));
        int current=29+initialLength,tape=current+currentLength;
        foreach(int offset in new[]{tape,tape+8,tape+16,tape+20,tape+56})
        {
            corrupt=(byte[])saved.Clone();if(offset==tape+20)Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000001").CopyTo(corrupt,offset);
            else if(offset==tape+16)BinaryPrimitives.WriteUInt32LittleEndian(corrupt.AsSpan(offset),99);
            else BinaryPrimitives.WriteInt64LittleEndian(corrupt.AsSpan(offset),999);
            Rehash(corrupt);var rejected=corrupt;EntityReject("entity-rehashed-tape-"+(offset-tape),s,()=>s.Load(rejected));
        }
        corrupt=(byte[])saved.Clone();int bindingCount=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(corrupt.AsSpan(current+44))),controller=current+52+40*bindingCount;
        int controllerLength=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(corrupt.AsSpan(current+48)));
        BinaryPrimitives.WriteInt64LittleEndian(corrupt.AsSpan(controller+199),1);
        System.Security.Cryptography.SHA256.HashData(corrupt.AsSpan(controller,controllerLength-32)).CopyTo(corrupt.AsSpan(controller+controllerLength-32));
        System.Security.Cryptography.SHA256.HashData(corrupt.AsSpan(current,currentLength-32)).CopyTo(corrupt.AsSpan(current+currentLength-32));Rehash(corrupt);
        EntityReject("entity-nested-pending-y",s,()=>s.Load(corrupt));
        // An alternate legal air-Jump has no physical effect. Replay validates
        // complete state consistency, rather than authenticating history.
        var equivalent=new LabSession(LabScenario.EntitySession);equivalent.QueueImpulse();equivalent.Step();equivalent.Step();var valid=equivalent.Save();
        int start=29+checked((int)BinaryPrimitives.ReadUInt32LittleEndian(valid.AsSpan(21)))+checked((int)BinaryPrimitives.ReadUInt32LittleEndian(valid.AsSpan(25)));
        valid[start+193+80]=1;Rehash(valid);var alternate=new LabSession();alternate.Load(valid);
        Check("entity-equivalent-legal-history",alternate.StateBytes.AsSpan().SequenceEqual(equivalent.StateBytes),"A legal no-op input history remains valid when replay reaches the exact state.");
        EntityResumeCase(output,false);EntityResumeCase(output,true);
    }
    private static LabSession EntityResumeFixture(bool stage)
    {
        const long S=LabFixtures.S;var s=new LabSession(LabScenario.EntitySession);
        if(stage)
        {
            for(int i=0;i<320&&s.Controller!.State.StepProgress is null;i++){s.QueueEntityInput(new(new(S/256,0,0)));s.Step();}
            Check("entity-stage-entered",s.Controller!.State.StepProgress is not null,"Slow Entity input starts a bounded certified step path.");
            s.QueueEntityInput(new(new(S/256,0,0)));s.QueueEntityFloor(false);
        }
        else{for(int i=0;i<8;i++)s.Step();s.QueueEntityWalk();s.QueueEntityFloor();s.QueueImpulse();}
        return s;
    }
    private static void EntityResumeAdvance(LabSession s,bool stage)
    {
        if(stage&&s.EntitySession!.PendingInput is null)s.QueueEntityInput(new(new(LabFixtures.S/256,0,0)));
        s.Step();EntityRecord("entity-resume",s);
    }
    private static void EntityResumeCase(string output,bool stage)
    {
        var s=EntityResumeFixture(stage);var saved=s.Save();string stem=stage?"entity-stage":"entity";
        File.WriteAllBytes(Path.Combine(output,stem+"-resume.phylab"),saved);var load=new LabSession();load.Load(saved);int first=States.Count;
        Check(stem+"-pending-restore",saved.AsSpan().SequenceEqual(load.Save())&&load.PendingCount==2,"Actual pending input and target are part of the new snapshot.");
        for(int i=0;i<128;i++)
        {
            EntityResumeAdvance(s,stage);if(stage&&load.EntitySession!.PendingInput is null)load.QueueEntityInput(new(new(LabFixtures.S/256,0,0)));load.Step();
            Check(stem+"-continued-"+i,s.Save().AsSpan().SequenceEqual(load.Save())&&s.LastEntityStep!.Value.TriggerEvents.SequenceEqual(load.LastEntityStep!.Value.TriggerEvents),"Reopened owner keeps all State, typed tape and mapped events.");
        }
        File.WriteAllLines(Path.Combine(output,stem+"-resume-expected.tsv"),States.Skip(first));File.WriteAllBytes(Path.Combine(output,stem+"-resume-final.phylab"),s.Save());
        if(stage)Check("entity-stage-completed",s.Controller!.State.StepProgress is null&&s.EntitySession!.GroundEntity==LabFixtures.Entity(101),"The reopened certified path completes onto the step.");
    }
    private static void ResumeEntityLab(string path,string output)
    {
        var s=new LabSession();s.Load(File.ReadAllBytes(path));if(s.Scenario!=LabScenario.EntitySession)throw new InvalidDataException("LAB_ENTITY_SCENARIO");
        bool stage=s.Controller!.State.StepProgress is not null;for(int i=0;i<128;i++)EntityResumeAdvance(s,stage);
        File.WriteAllBytes(Path.Combine(output,"final.phylab"),s.Save());Check("entity-new-process-128",true,"Complete Session/typed tape and mapped events continued for 128Ticks.");
    }
}
