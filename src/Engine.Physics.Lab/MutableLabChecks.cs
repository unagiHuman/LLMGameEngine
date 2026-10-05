using System.Buffers.Binary;
using System.Text;
using Engine.Development;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void MutableRecord(string label,LabSession s)
    {
        var state=s.StateBytes;var complete=s.Save();var result=s.LastMutableStep;
        string structural=string.Join(';',(result?.TopologyEvents??[]).Select(e=>$"{e.Physics.Tick},{e.Physics.Pair.ColliderA},{e.Physics.Pair.ColliderB},{(uint)e.Physics.Kind},{e.EntityA},{e.HandleA.Index},{e.HandleA.Generation},{e.EntityB},{e.HandleB.Index},{e.HandleB.Generation}"));
        string terminal=string.Join(';',(result?.Dynamics.TriggerEvents??[]).Select(e=>$"{e.Tick},{e.Pair.ColliderA},{e.Pair.ColliderB},{(uint)e.Kind}"));
        States.Add($"{label}\t{s.World.Tick}\t{Hash(state)}\t{Convert.ToBase64String(state)}\t{Convert.ToBase64String(complete)}\t{structural}\t{terminal}");
    }
    private static void MutableReject(string name,LabSession owner,Action action)
    {
        var before=owner.Save();bool rejected=false;
        try{action();}catch(Exception e)when(e is InvalidDataException or DevelopmentException or EcsException or RigidBodyException or OverflowException){rejected=true;}
        Check(name,rejected&&before.AsSpan().SequenceEqual(owner.Save()),"Rejected candidate holds full Game State, pending FIFO, input allocator, deletion token and pause.");
    }
    private static void VerifyMutableLab(string build,string output)
    {
        var s=new LabSession(LabScenario.MutableBodies,PhysicsMutableProfile.Joints);var direct=new PhysicsMutableGame();
        Check("mutable-initial-authority",s.World.Tick==0&&s.World.Bodies.Length==3&&s.PendingCount==2&&s.StateBytes.AsSpan().SequenceEqual(direct.StateBytes),"Lab links the same game-authoring class used by Sample/SDK; Score and Label setup are actual pending commands.");
        var clone=s.MutableSession!;clone.NextRandomUInt32();Check("mutable-independent-session",s.StateBytes.AsSpan().SequenceEqual(direct.StateBytes),"Returned ECS/physics Session is an owned independent copy.");
        s.Step();direct.Execute(new("step",[]),(a,b)=>checked(a+b));
        Check("mutable-first-public-step",s.StateBytes.AsSpan().SequenceEqual(direct.StateBytes)&&s.MutableScore==1&&s.PendingCount==0,"First Step applies game schemas and the exact public Session authority.");MutableRecord("mutable-initial-step",s);
        foreach(var shape in new[]{RigidGeometryKind.Sphere,RigidGeometryKind.Box,RigidGeometryKind.Capsule})
        {
            int bodies=s.World.Bodies.Length;s.QueueMutableSpawn(shape);s.Pause(false);var pending=s.Save();var copy=new LabSession();copy.Load(pending);
            Check("mutable-pending-"+shape,pending.AsSpan().SequenceEqual(copy.Save())&&copy.PendingCount==1&&!copy.Paused&&s.World.Bodies.Length==bodies,"Spawn is preserved as owned pending authority; creation waits for Step and pause is restored.");
            s.Pause(true);copy.Pause(true);s.Step();copy.Step();
            Check("mutable-spawn-"+shape,s.Save().AsSpan().SequenceEqual(copy.Save())&&s.World.Bodies.Length==bodies+1&&s.World.Bodies.Any(b=>b.Geometry?.ShapeKind==shape&&!b.IsStatic),"Full Body geometry, ECS binding/generation and command tape agree after applying pending spawn.");MutableRecord("mutable-spawn-"+shape,s);
        }
        var cap=s.World.Bodies.Single(b=>b.Geometry?.ShapeKind==RigidGeometryKind.Capsule&&!b.IsStatic);uint id=cap.State.Definition.Id;
        var binding=s.MutableSession!.PhysicsBindings.Single(b=>b.ColliderId==id);var old=s.MutableSession.Get(binding.EntityId);
        Check("mutable-trigger-enter",s.LastMutableStep!.TopologyEvents.Any(e=>e.Physics.Kind==TriggerEventKind.Enter&&(e.EntityA==old.Id||e.EntityB==old.Id)),"Adding the Capsule inside a non-solid Trigger emits mapped structural Enter at the unchanged boundary Tick.");
        var view=new LabView(build,"mutable-physics-lab");var frame=view.Initial(s);frame.Scene.Validate();
        foreach(var root in s.MutableSession.PhysicsBindings.Where(b=>b.ColliderId!=200))
        {
            var body=s.World.Bodies.Single(b=>b.State.Definition.Id==root.ColliderId);var handle=s.MutableSession.Get(root.EntityId).Handle;
            string provenance=$"physics/entity/{root.EntityId}/handle/{handle.Index}/{handle.Generation}/body/{root.ColliderId}";
            var rendered=frame.Scene.Instances.Single(i=>i.SourceEntityId==provenance);
            Check("mutable-frame-"+root.ColliderId,System.Numerics.Vector3.Distance(rendered.World.Translation,LabView.V(body.State.Position))<1e-6f,"Projection reads the protected ECS Pose and carries current Entity UUID/Collider provenance.");
        }
        Check("mutable-three-visible-shapes",frame.Scene.Instances.Any(i=>i.MeshIndex==0&&i.SourceEntityId.EndsWith("/body/3",StringComparison.Ordinal))&&frame.Scene.Instances.Any(i=>i.MeshIndex==1&&i.SourceEntityId.EndsWith("/body/2",StringComparison.Ordinal))&&frame.Scene.Instances.Any(i=>i.MeshIndex>1&&i.SourceEntityId.EndsWith("/body/4",StringComparison.Ordinal))&&frame.Scene.Instances.Count(i=>i.SourceEntityId.Contains("/trigger/200/edge/",StringComparison.Ordinal))==12,"Box, Sphere and registered exact Capsule geometry are drawable; Trigger is twelve UUID-tagged wire edges.");
        Check("mutable-hud-generation",LabView.Hud(s).Contains("ECS slot:generation",StringComparison.Ordinal)&&LabView.Hud(s).Split("\r\n").Contains($"{id} [{old.Handle.Index}:{old.Handle.Generation}] {old.Id}"),"HUD shows the full Entity UUID and exact slot:generation together on one line.");
        s.QueueMutableDelete();var pendingDelete=s.Save();var reopened=new LabSession();reopened.Load(pendingDelete);
        Check("mutable-delete-pending-token",reopened.MutablePendingDeletion==s.MutablePendingDeletion&&reopened.PendingCount==1&&pendingDelete.AsSpan().SequenceEqual(reopened.Save()),"Deleted-owner UI token and actual pending destroy survive a complete Save/Load.");
        s.Step();reopened.Step();Check("mutable-delete-raw",s.Save().AsSpan().SequenceEqual(reopened.Save())&&!s.World.Bodies.Any(b=>b.State.Definition.Id==id),"Delete applies atomically to Body and ECS.");
        Check("mutable-delete-old-trigger-owner",s.LastMutableStep!.TopologyEvents.Any(e=>e.Physics.Kind==TriggerEventKind.Exit&&e.EntityA==old.Id&&e.HandleA==old.Handle),"Structural Exit retains removed UUID and complete old handle.");
        Check("mutable-delete-hud-old-owner",LabView.Hud(s).Contains(old.Id.ToString(),StringComparison.Ordinal),"HUD shows the old structural Exit owner after its Body is deleted.");MutableRecord("mutable-delete",s);
        s.QueueMutableSpawn(RigidGeometryKind.Sphere,true);s.Step();
        var replacement=s.MutableSession!.Get(s.MutableSession.PhysicsBindings.Single(b=>b.ColliderId==id).EntityId);
        Check("mutable-reuse-new-lifetime",replacement.Id!=old.Id&&replacement.Handle!=old.Handle&&s.World.Bodies.Single(b=>b.State.Definition.Id==id).Geometry!.ShapeKind==RigidGeometryKind.Capsule,"Reuse preserves authored ColliderId and shape with a new UUID/full ECS handle.");
        var beforeStale=s.Save();Check("mutable-stale-button",s.MutableRejectStale()&&beforeStale.AsSpan().SequenceEqual(s.Save()),"The stale-handle control verifies exact rejection without committing a command.");MutableRecord("mutable-reuse",s);
        var beforeReplay=s.Save();Check("mutable-complete-replay",s.Replay()&&beforeReplay.AsSpan().SequenceEqual(s.Save()),"Strict game Load replays the accepted command/score ledger and holds the Lab allocator/deletion metadata.");
        var bad=beforeReplay.ToArray();bad[0]^=1;MutableReject("mutable-load-hash",s,()=>s.Load(bad));
        foreach(int offset in new[]{16,17,70})
        {
            var malformed=beforeReplay.ToArray();if(offset==16)malformed[offset]=2;else BinaryPrimitives.WriteUInt32LittleEndian(malformed.AsSpan(offset),0);Rehash(malformed);
            MutableReject("mutable-load-metadata-"+offset,s,()=>s.Load(malformed));
        }
        var nested=beforeReplay.ToArray();nested[^33]^=1;Rehash(nested);MutableReject("mutable-load-nested-game-hash",s,()=>s.Load(nested));
        MutableReject("mutable-wrong-scenario-control",s,()=>s.QueueEntityWalk());
        MutableTokenForgeryChecks(s,pendingDelete);
        File.WriteAllBytes(Path.Combine(output,"MutableBodies.phylab"),s.Save());
        MutableResumeCase(output);
        VerifyMutableJointLab(build,output);
        VerifyMutableSettledJointLab(s,output);
        s.Reset();Check("mutable-reset",s.World.Tick==0&&s.CommandCount==0&&s.PendingCount==2&&s.MutableSequence==1&&s.MutableDeleted is null&&s.Paused,"Reset starts the exact new game scene with its setup FIFO and input allocator.");
    }
    private static void MutableRejectCode(string name,LabSession owner,Action action,string code)
    {
        var before=owner.Save();string? rejected=null;
        try{action();}catch(Exception e)when(e is InvalidDataException or DevelopmentException or EcsException or RigidBodyException or OverflowException){rejected=e.Message;}
        Check(name,rejected==code&&before.AsSpan().SequenceEqual(owner.Save()),"The concrete diagnostic is "+code+" and the complete owner remains unchanged.");
    }
    private static MutableLabToken ActorToken(PhysicsMutableGame game)
    {
        var entity=game.Session.Get(MutableScene.ActorEntity);
        return new(entity.Id,entity.Handle,MutableScene.ActorId,RigidGeometryKind.Sphere);
    }
    private static void MutableTokenForgeryChecks(LabSession owner,byte[] pendingDelete)
    {
        var current=owner.Save();var deleted=owner.MutableDeleted!.Value;
        var actor=owner.MutableSession!.Get(MutableScene.ActorEntity);
        var alive=new MutableLabToken(actor.Id,actor.Handle,MutableScene.ActorId,RigidGeometryKind.Sphere);
        var forged=MutableForge(current,alive,null);
        MutableRejectCode("mutable-forged-live-deleted-token",owner,()=>owner.Load(forged),"LAB_MUTABLE_DELETED_TOKEN");
        foreach(var test in new[]{("shape",deleted with {Shape=RigidGeometryKind.Sphere}),("collider",deleted with {Collider=2}),("generation",deleted with {Handle=deleted.Handle with {Generation=deleted.Handle.Generation+1}})})
        {
            var altered=MutableForge(current,test.Item2,null);
            MutableRejectCode("mutable-forged-deleted-"+test.Item1,owner,()=>owner.Load(altered),"LAB_MUTABLE_DELETED_TOKEN");
        }
        var deleteCopy=new LabSession();deleteCopy.Load(pendingDelete);var pending=deleteCopy.MutablePendingDeletion!.Value;
        foreach(var test in new[]{("shape",pending with {Shape=RigidGeometryKind.Sphere}),("collider",pending with {Collider=2}),("generation",pending with {Handle=pending.Handle with {Generation=pending.Handle.Generation+1}})})
        {
            var altered=MutableForge(pendingDelete,deleteCopy.MutableDeleted,test.Item2);
            MutableRejectCode("mutable-forged-pending-"+test.Item1,owner,()=>owner.Load(altered),"LAB_MUTABLE_PENDING_TOKEN");
        }
        var labelGame=new PhysicsMutableGame();labelGame.Execute(new("step",[]),(a,b)=>checked(a+b));
        labelGame.Execute(new("set-field",[MutableScene.ActorEntity.ToString(),PhysicsMutableGame.LabelId.ToString(),PhysicsMutableGame.NameId.ToString(),"label-only-pending"]),(a,b)=>checked(a+b));
        var labelPending=MutableForge(new LabSession(LabScenario.MutableBodies,PhysicsMutableProfile.Joints).Save(),null,ActorToken(labelGame),labelGame.Save());
        MutableRejectCode("mutable-forged-label-as-pending-delete",owner,()=>owner.Load(labelPending),"LAB_MUTABLE_PENDING_TOKEN");
        MutableRejectCode("mutable-live-stale-trial-holds-owner",owner,()=>owner.MutableRejectStale(alive),"LAB_MUTABLE_STALE_HOLD");
        var allocator=new LabSession();allocator.Load(MutableForge(current,deleted,null,sequence:1));
        MutableRejectCode("mutable-reserved-uuid-spawn-holds-owner",allocator,()=>allocator.QueueMutableSpawn(RigidGeometryKind.Box),"LAB_MUTABLE_SEQUENCE_ENTITY");
        Check("mutable-allocator-check-keeps-deletion-token",allocator.MutableDeleted==deleted&&allocator.MutableSequence==1,"Duplicate allocated UUID rejection holds the restored input counter and prior deletion token.");
    }
    private static byte[] MutableForge(byte[] template,MutableLabToken? deleted,MutableLabToken? pending,byte[]? gameBytes=null,uint? sequence=null,MutableJointHandle? jointDeleted=null,MutableJointHandle? jointPending=null)
    {
        int offset=21;
        for(int i=0;i<2;i++){bool present=template[offset++]!=0;if(present)offset+=52;}
        bool joints=template.AsSpan(0,8).SequenceEqual("PHYLAB13"u8);
        if(joints)for(int i=0;i<2;i++){bool present=template[offset++]!=0;if(present)offset+=12;}
        int length=BinaryPrimitives.ReadInt32LittleEndian(template.AsSpan(offset));
        gameBytes??=template.AsSpan(offset+4,length).ToArray();
        var header=template.AsSpan(0,21).ToArray();if(sequence is {} value)BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(17),value);
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);writer.Write(header);
        foreach(var token in new[]{deleted,pending})
        {
            writer.Write(token is null?(byte)0:(byte)1);if(token is not {} t)continue;
            writer.Write(Encoding.ASCII.GetBytes(t.Entity.ToString()));writer.Write(t.Handle.Index);writer.Write(t.Handle.Generation);writer.Write(t.Collider);writer.Write((uint)t.Shape);
        }
        if(joints)foreach(var token in new[]{jointDeleted,jointPending})
        {writer.Write(token is null?(byte)0:(byte)1);if(token is not {} t)continue;writer.Write(t.Id);writer.Write(t.Generation);}
        writer.Write(gameBytes.Length);writer.Write(gameBytes);writer.Flush();var payload=stream.ToArray();return [..payload,..System.Security.Cryptography.SHA256.HashData(payload)];
    }
    private static LabSession MutableJointFixture()
    {
        var s=new LabSession(LabScenario.MutableBodies,PhysicsMutableProfile.Joints);s.Step();
        foreach(var shape in new[]{RigidGeometryKind.Sphere,RigidGeometryKind.Box,RigidGeometryKind.Capsule}){s.QueueMutableSpawn(shape);s.Step();}
        return s;
    }
    private static void VerifyMutableJointLab(string build,string output)
    {
        var legacyBytes=new MutableLabOwner(false).Save(true);var legacy=new LabSession();legacy.Load(legacyBytes);
        Check("mutable-joint-legacy-phylab12",!legacy.MutableJointEditing&&legacy.Save().AsSpan().SequenceEqual(legacyBytes)&&legacy.StateBytes.AsSpan(0,8).SequenceEqual("RIGSES12"u8),"PHYLAB12 keeps the MUTGAME1/RIGSES12 profile and exact canonical bytes.");
        MutableRejectCode("mutable-joint-legacy-control",legacy,()=>legacy.QueueMutableJoint(JointKind.BallSocket),"LAB_MUTABLE_JOINT_PROFILE");
        legacy.Step();legacy.Reset();Check("mutable-joint-legacy-reset",legacy.Save().AsSpan().SequenceEqual(legacyBytes),"Reset preserves the loaded legacy profile and its original setup FIFO.");
        var s=MutableJointFixture();uint sequence=s.MutableSequence;
        Check("mutable-joint-fresh-phylab13",s.MutableJointEditing&&s.Save().AsSpan(0,8).SequenceEqual("PHYLAB13"u8)&&s.StateBytes.AsSpan(0,8).SequenceEqual("RIGSES13"u8),"New MutableBodies sessions explicitly own the opt-in Joint topology profile.");
        foreach(var kind in new[]{JointKind.BallSocket,JointKind.Hinge})
        {
            int count=s.World.Joints.Length;s.QueueMutableJoint(kind);var pending=s.Save();var copy=new LabSession();copy.Load(pending);
            Check("mutable-joint-pending-"+kind,pending.AsSpan().SequenceEqual(copy.Save())&&copy.PendingCount==1&&copy.World.Joints.Length==count&&copy.MutableSequence==sequence,"Joint creation is actual pending authority and leaves the Body UUID allocator unchanged.");
            s.Step();copy.Step();
            Check("mutable-joint-create-"+kind,s.Save().AsSpan().SequenceEqual(copy.Save())&&s.World.Joints.Length==count+1&&s.MutableJointBindings.Any(j=>j.Definition.Kind==kind)&&s.World.JointCcdProfile,"Creation publishes full endpoint bindings and the numerical joint CCD profile at Step.");
            MutableRecord("mutable-joint-create-"+kind,s);
        }
        var bindings=s.MutableJointBindings;
        foreach(var joint in bindings)
        {
            var session=s.MutableSession!;
            Check("mutable-joint-endpoint-"+joint.Handle.Id,session.Get(joint.EntityA).Handle==joint.HandleA&&session.Get(joint.EntityB).Handle==joint.HandleB&&session.GetColliderId(joint.EntityA)==joint.Definition.BodyA&&session.GetColliderId(joint.EntityB)==joint.Definition.BodyB,"Joint endpoint provenance is the current UUID and complete ECS lifetime, separate from Joint ID:generation.");
        }
        var frame=new LabView(build,"mutable-joint-lab").Initial(s);frame.Scene.Validate();
        foreach(var joint in bindings)
        {
            string source=LabView.JointSource(joint);
            Check("mutable-joint-visible-"+joint.Handle.Id,frame.Scene.Instances.Any(i=>i.SourceEntityId==source+"/a")&&frame.Scene.Instances.Any(i=>i.SourceEntityId==source+"/anchor")&&(joint.Definition.Kind!=JointKind.Hinge||frame.Scene.Instances.Any(i=>i.SourceEntityId==source+"/axis")&&frame.Scene.Instances.Any(i=>i.SourceEntityId==source+"/reference")),"COM anchor lines/marker and Hinge axis/reference carry Joint generation and both full endpoint lifetimes.");
        }
        var old=bindings.OrderByDescending(j=>j.Handle.Id).First();string hud=LabView.Hud(s);
        Check("mutable-joint-hud",hud.Contains($"Joint {old.Handle.Id}:{old.Handle.Generation} Hinge (ID:generation)",StringComparison.Ordinal)&&hud.Contains($"A {old.EntityA} [{old.HandleA.Index}:{old.HandleA.Generation}]",StringComparison.Ordinal)&&hud.Contains($"B {old.EntityB} [{old.HandleB.Index}:{old.HandleB.Generation}]",StringComparison.Ordinal)&&hud.Contains("RIGSES13 / complete PHYLAB13",StringComparison.Ordinal),"HUD distinguishes Joint ID:generation from UUID/ECS slot:generation for each endpoint.");
        MutableRejectCode("mutable-joint-body-dependency",s,()=>s.QueueMutableDelete(),"LAB_MUTABLE_BODY_JOINT_DEPENDENCY");
        s.QueueMutableJointDelete();var pendingDelete=s.Save();var reopened=new LabSession();reopened.Load(pendingDelete);
        Check("mutable-joint-delete-pending",reopened.MutablePendingJointDeletion==old.Handle&&reopened.PendingCount==1&&pendingDelete.AsSpan().SequenceEqual(reopened.Save()),"Pending deletion token is derived from the accepted exact-generation Joint destroy command.");
        s.Step();reopened.Step();Check("mutable-joint-delete",s.Save().AsSpan().SequenceEqual(reopened.Save())&&s.MutableDeletedJoint==old.Handle&&s.MutableJointBindings.All(j=>j.Handle!=old.Handle),"Deletion publishes the old generation token and removes the Joint at the boundary.");
        s.QueueMutableJoint(JointKind.Hinge);s.Step();var replacement=s.MutableJointBindings.Single(j=>j.Handle.Id==old.Handle.Id);
        Check("mutable-joint-reuse-lifetime",replacement.Handle.Generation>old.Handle.Generation&&replacement.EntityB==old.EntityB&&replacement.HandleB==old.HandleB&&s.MutableSequence==sequence,"The free Joint ID is reused with a newer generation while Body UUID/handle and allocator remain unchanged.");
        var before=s.Save();Check("mutable-joint-stale-control",s.MutableJointRejectStale()&&before.AsSpan().SequenceEqual(s.Save()),"Same-ID recreation rejects the old generation in an independent trial and holds every save byte.");
        MutableRejectCode("mutable-joint-live-stale-trial",s,()=>s.MutableJointRejectStale(replacement.Handle),"LAB_MUTABLE_JOINT_STALE_HOLD");
        MutableJointTokenForgeryChecks(s,pendingDelete);
        Check("mutable-joint-complete-replay",s.Replay()&&before.AsSpan().SequenceEqual(s.Save()),"Replay rebuilds accepted Joint history including generation allocation and derived deletion observations.");
        MutableRecord("mutable-joint-reused",s);File.WriteAllBytes(Path.Combine(output,"MutableJoints.phylab"),s.Save());
        s.QueueMutableJointDelete();MutableJointResumeCase(output,s);
        s.Reset();Check("mutable-joint-reset",s.MutableJointEditing&&s.MutableJointBindings.Length==0&&s.MutableDeletedJoint is null&&s.MutablePendingJointDeletion is null&&s.MutableSequence==1,"Fresh profile reset clears all Joint UI history and Body input metadata.");
    }
    private static void VerifyMutableSettledJointLab(LabSession bodyPhase,string output)
    {
        var s=new LabSession();s.Load(bodyPhase.Save());
        Check("mutable-settled-body-phase",s.World.Tick==6&&s.MutableSequence==5&&s.MutableDeleted is {Collider:4,Shape:RigidGeometryKind.Capsule}
            &&s.World.Joints.Length==0&&s.PendingCount==0,"The real GUI Body phase leaves the replacement Capsule lifetime and complete accepted tape before settling.");
        var bodyDeleted=s.MutableDeleted;uint sequence=s.MutableSequence;
        var bodies=s.MutableSession!;
        var capsuleEntity=bodies.Get(bodies.PhysicsBindings.Single(b=>b.ColliderId==4).EntityId);
        var boxEntity=bodies.Get(bodies.PhysicsBindings.Single(b=>b.ColliderId==3).EntityId);
        for(int i=0;i<104;i++)s.Step();
        var settled=s.MutableSession!;
        Check("mutable-settled-body-lifetimes",s.World.Tick==110&&s.MutableDeleted==bodyDeleted&&s.MutableSequence==sequence
            &&settled.Get(capsuleEntity.Id).Handle==capsuleEntity.Handle&&settled.Get(boxEntity.Id).Handle==boxEntity.Handle,
            "The GUI's 104 real physics Ticks settle the shapes without changing UUIDs, full ECS lifetimes or Body deletion history.");
        s.QueueMutableJoint(JointKind.BallSocket);var pendingBall=s.Save();s.Step();s.Load(pendingBall);s.Step();
        var ball=s.MutableJointBindings.Single();
        Check("mutable-settled-ball-endpoint",ball.Definition.Kind==JointKind.BallSocket&&ball.EntityB==capsuleEntity.Id&&ball.HandleB==capsuleEntity.Handle
            &&s.MutableSequence==sequence,"BallSocket attaches the settled replacement Capsule with its current UUID and complete handle after pending Save/Load.");
        s.QueueMutableJoint(JointKind.Hinge);s.Step();var old=s.MutableJointBindings.Single(j=>j.Definition.Kind==JointKind.Hinge);
        Check("mutable-settled-hinge-endpoint",old.EntityB==boxEntity.Id&&old.HandleB==boxEntity.Handle&&s.World.Tick==112
            &&s.World.Joints.Length==2,"Hinge attaches the settled Box, exercising the actual floor-contact pose used by the GUI.");
        s.QueueMutableJointDelete();var pendingDelete=s.Save();File.WriteAllBytes(Path.Combine(output,"mutable-settled-joint-delete-pending.phylab"),pendingDelete);
        s.Step();s.Load(pendingDelete);
        Check("mutable-settled-joint-delete-load",s.MutablePendingJointDeletion==old.Handle&&s.PendingCount==1
            &&s.Save().AsSpan().SequenceEqual(pendingDelete),"The actual accepted Joint destroy and exact old-generation token survive pending Save/Load at the settled pose.");
        s.Step();
        Check("mutable-settled-joint-delete",s.MutableDeletedJoint==old.Handle&&s.MutablePendingJointDeletion is null
            &&s.MutableJointBindings.All(j=>j.Handle!=old.Handle)&&s.World.Joints.Length==1,"Destroy must publish at Step before recreation; a numerical rejection cannot masquerade as generation reuse.");
        s.QueueMutableJoint(JointKind.Hinge);s.Step();var replacement=s.MutableJointBindings.Single(j=>j.Handle.Id==old.Handle.Id);
        Check("mutable-settled-joint-reuse",replacement.Handle.Generation>old.Handle.Generation&&replacement.EntityA==old.EntityA&&replacement.HandleA==old.HandleA
            &&replacement.EntityB==old.EntityB&&replacement.HandleB==old.HandleB&&replacement.Definition.Kind==JointKind.Hinge
            &&s.MutableDeletedJoint==old.Handle&&s.MutableDeleted==bodyDeleted&&s.MutableSequence==sequence,
            "The same ID receives a newer Joint lifetime while both endpoint UUID/full handles and Body authoring metadata remain intact.");
        var before=s.Save();Check("mutable-settled-joint-stale",s.MutableJointRejectStale()&&before.AsSpan().SequenceEqual(s.Save()),"The old Joint generation is rejected against the recreated Joint and holds the entire settled owner.");
        Check("mutable-settled-joint-replay",s.Replay()&&before.AsSpan().SequenceEqual(s.Save()),"Strict replay preserves the entire Body and settled Joint operation history.");
        for(int i=0;i<128;i++)s.Step();
        var final=s.Save();Check("mutable-settled-joint-128-replay",s.World.Tick==242&&s.Replay()&&final.AsSpan().SequenceEqual(s.Save()),"The recreated settled joints survive the GUI's full 128 Tick continuation and exact replay.");
        File.WriteAllBytes(Path.Combine(output,"mutable-settled-joints.phylab"),final);
    }
    private static void MutableJointTokenForgeryChecks(LabSession owner,byte[] pendingDelete)
    {
        var current=owner.Save();var old=owner.MutableDeletedJoint!.Value;var live=owner.MutableJointBindings.Single(j=>j.Handle.Id==old.Id).Handle;
        foreach(var test in new[]{("live",live),("generation",old with {Generation=old.Generation+100}),("id",old with {Id=99})})
        {
            var forged=MutableForge(current,owner.MutableDeleted,owner.MutablePendingDeletion,jointDeleted:test.Item2);
            MutableRejectCode("mutable-joint-forged-deleted-"+test.Item1,owner,()=>owner.Load(forged),"LAB_MUTABLE_JOINT_DELETED_TOKEN");
        }
        var pending=new LabSession();pending.Load(pendingDelete);var token=pending.MutablePendingJointDeletion!.Value;
        foreach(var test in new[]{("generation",token with {Generation=token.Generation+1}),("id",token with {Id=99})})
        {
            var forged=MutableForge(pendingDelete,pending.MutableDeleted,pending.MutablePendingDeletion,jointDeleted:pending.MutableDeletedJoint,jointPending:test.Item2);
            MutableRejectCode("mutable-joint-forged-pending-"+test.Item1,owner,()=>owner.Load(forged),"LAB_MUTABLE_JOINT_PENDING_TOKEN");
        }
        var fakePending=MutableForge(current,owner.MutableDeleted,owner.MutablePendingDeletion,jointDeleted:old,jointPending:live);
        MutableRejectCode("mutable-joint-forged-no-destroy-pending",owner,()=>owner.Load(fakePending),"LAB_MUTABLE_JOINT_PENDING_TOKEN");
        var labelGame=PhysicsMutableGame.FromSave(MutableStoredGame(current));
        labelGame.Execute(new("set-field",[MutableScene.ActorEntity.ToString(),PhysicsMutableGame.LabelId.ToString(),PhysicsMutableGame.NameId.ToString(),"joint-label-only-pending"]),(a,b)=>checked(a+b));
        var labelPending=MutableForge(current,owner.MutableDeleted,owner.MutablePendingDeletion,labelGame.Save(),jointDeleted:old,jointPending:live);
        MutableRejectCode("mutable-joint-forged-label-as-destroy-pending",owner,()=>owner.Load(labelPending),"LAB_MUTABLE_JOINT_PENDING_TOKEN");
        var stalePending=MutableForge(current,owner.MutableDeleted,owner.MutablePendingDeletion,jointDeleted:old,jointPending:old);
        MutableRejectCode("mutable-joint-forged-reused-stale-pending",owner,()=>owner.Load(stalePending),"LAB_MUTABLE_JOINT_PENDING_TOKEN");
    }
    private static byte[] MutableStoredGame(byte[] bytes)
    {
        int offset=21;for(int i=0;i<2;i++){bool present=bytes[offset++]!=0;if(present)offset+=52;}
        if(bytes.AsSpan(0,8).SequenceEqual("PHYLAB13"u8))for(int i=0;i<2;i++){bool present=bytes[offset++]!=0;if(present)offset+=12;}
        int length=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));return bytes.AsSpan(offset+4,length).ToArray();
    }
    private static void MutableJointResumeCase(string output,LabSession owner)
    {
        var bytes=owner.Save();File.WriteAllBytes(Path.Combine(output,"mutable-joint-resume.phylab"),bytes);
        var copy=new LabSession();copy.Load(bytes);int first=States.Count;
        Check("mutable-joint-resume-pending",copy.PendingCount==1&&copy.MutablePendingJointDeletion is not null&&bytes.AsSpan().SequenceEqual(copy.Save()),"Joint separate-PID fixture starts with one live BallSocket and an owned pending Hinge deletion.");
        for(int i=0;i<128;i++)
        {
            MutableResumeAdvance(owner);copy.Step();Check("mutable-joint-resume-step-"+i,owner.Save().AsSpan().SequenceEqual(copy.Save())&&owner.MutableJointBindings.SequenceEqual(copy.MutableJointBindings)&&owner.LastMutableStep!.TopologyEvents.SequenceEqual(copy.LastMutableStep!.TopologyEvents)&&owner.LastStep.TriggerEvents.SequenceEqual(copy.LastStep.TriggerEvents),"Full Game/Session/Joint cache, generations, Lab tokens and mapped events agree for each reopened Tick.");
        }
        File.WriteAllLines(Path.Combine(output,"mutable-joint-resume-expected.tsv"),States.Skip(first));File.WriteAllBytes(Path.Combine(output,"mutable-joint-resume-final.phylab"),owner.Save());
    }
    private static LabSession MutableResumeFixture()
    {
        var s=new LabSession(LabScenario.MutableBodies,PhysicsMutableProfile.Joints);s.Step();
        foreach(var shape in new[]{RigidGeometryKind.Sphere,RigidGeometryKind.Box,RigidGeometryKind.Capsule}){s.QueueMutableSpawn(shape);s.Step();}
        for(int i=0;i<12;i++)s.Step();s.QueueMutableDelete();return s;
    }
    private static void MutableResumeAdvance(LabSession s){s.Step();MutableRecord("mutable-resume",s);}
    private static void MutableResumeCase(string output)
    {
        var owner=MutableResumeFixture();var bytes=owner.Save();File.WriteAllBytes(Path.Combine(output,"mutable-resume.phylab"),bytes);
        var copy=new LabSession();copy.Load(bytes);int first=States.Count;
        Check("mutable-resume-pending",copy.PendingCount==1&&copy.MutablePendingDeletion is not null&&bytes.AsSpan().SequenceEqual(copy.Save()),"Separate-PID fixture begins with an owned pending destroy and old-handle token.");
        for(int i=0;i<128;i++)
        {
            MutableResumeAdvance(owner);copy.Step();Check("mutable-resume-step-"+i,owner.Save().AsSpan().SequenceEqual(copy.Save())&&owner.LastMutableStep!.TopologyEvents.SequenceEqual(copy.LastMutableStep!.TopologyEvents)&&owner.LastStep.TriggerEvents.SequenceEqual(copy.LastStep.TriggerEvents),"Every full Save and mapped structural/terminal Trigger event agrees after reopening.");
        }
        File.WriteAllLines(Path.Combine(output,"mutable-resume-expected.tsv"),States.Skip(first));File.WriteAllBytes(Path.Combine(output,"mutable-resume-final.phylab"),owner.Save());
    }
    private static void ResumeMutableLab(string path,string output)
    {
        var s=new LabSession();s.Load(File.ReadAllBytes(path));if(s.Scenario!=LabScenario.MutableBodies)throw new InvalidDataException("LAB_MUTABLE_SCENARIO");
        for(int i=0;i<128;i++)MutableResumeAdvance(s);File.WriteAllBytes(Path.Combine(output,"final.phylab"),s.Save());Check("mutable-new-process-128",true,"Complete Game/Session, Lab metadata and mapped events continued for 128Ticks in this process.");
    }
}
