using System.Buffers.Binary;
using System.Text;
using Engine.Contracts;
using Engine.Development;
using Engine.Rendering;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static LabSession AuthoringFixture()
    {var owner=new LabSession(LabScenario.MutableBodies);owner.Step();return owner;}
    private static void AuthoringRoundTrip(string label,LabSession owner)
    {
        var save=owner.Save();var clone=new LabSession();clone.Load(save);
        Check(label,save.AsSpan().SequenceEqual(clone.Save())&&owner.AuthoringSelection==clone.AuthoringSelection
            &&owner.PendingTerrainDeletion==clone.PendingTerrainDeletion&&owner.PendingBodyEdit==clone.PendingBodyEdit,
            "Full v14 owner, raw CAS, selected UUID/full lifetime and owned pending command agree after Load.");
        MutableRecord(label,owner);
    }
    private static void VerifyAuthoringLab(string build,string output)
    {
        var s=new LabSession(LabScenario.MutableBodies);var game=new PhysicsMutableGame(PhysicsMutableProfile.Authoring);
        Check("authoring-fresh-profile",s.AuthoringEditing&&s.MutableProfile==PhysicsMutableProfile.Authoring
            &&s.StateBytes.AsSpan().SequenceEqual(game.StateBytes)&&s.Save().AsSpan(0,8).SequenceEqual("PHYLAB14"u8),
            "Fresh mutable UI explicitly chooses Game3 / Session14; numeric authority is the shared Game class.");
        AuthoringRoundTrip("authoring-initial-pending",s);s.Step();var selected=s.AuthoringSelection!.Value;
        foreach(int operation in new[]{0,1,2})
        {
            var before=s.MutableGame.BodyDefinition(selected.Entity);s.QueueBodyEdit(operation);s.Pause(false);AuthoringRoundTrip("authoring-edit-pending-"+operation,s);
            var copy=new LabSession();copy.Load(s.Save());s.Pause(true);copy.Pause(true);s.Step();copy.Step();
            Check("authoring-edit-applied-"+operation,s.Save().AsSpan().SequenceEqual(copy.Save())&&s.AuthoringSelection==selected
                &&s.EditWitness is {} edit&&edit.Handle==selected.Handle&&edit.Expected==before
                &&s.MutableGame.BodyDefinition(selected.Entity)==edit.Replacement,
                "Definition editing preserves the ECS lifetime and applies exact author CAS before Step.");
            var held=s.Save();Check("authoring-edit-stale-"+operation,s.RejectStaleEdit()&&held.AsSpan().SequenceEqual(s.Save()),
                "The old expected raw definition fails on an independent Game fork, retaining complete Lab bytes.");
        }
        var bodyDefinition=s.MutableGame.BodyDefinition(selected.Entity);
        Check("authoring-body-independent-definition",bodyDefinition==new RigidPrimitiveDefinition(RigidGeometryKind.Box,
            new(LabFixtures.S/4,LabFixtures.S/4,LabFixtures.S/4),2*LabFixtures.S),"Shape / size / mass controls produce the advertised raw definition.");
        s.QueueTerrain(MutableTerrainKind.Plane);AuthoringRoundTrip("authoring-plane-pending",s);s.Step();
        s.QueueTerrain(MutableTerrainKind.Mesh);AuthoringRoundTrip("authoring-flat-pending",s);s.Step();
        s.QueueTerrain(MutableTerrainKind.Mesh,true);AuthoringRoundTrip("authoring-ramp-pending",s);s.Step();
        var view=new LabView(build,"authoring-physics-lab");var frame=view.Initial(s);frame.Scene.Validate();
        Check("authoring-visible-assets",s.World.Planes.Length==1&&s.World.Meshes.Length==2&&frame.Scene.Meshes.Length>=6
            &&frame.Scene.Instances.Any(i=>i.SourceEntityId.EndsWith("/plane/300/finite-display-half2",StringComparison.Ordinal))
            &&frame.Scene.Instances.Any(i=>i.SourceEntityId.EndsWith("/mesh/301",StringComparison.Ordinal))
            &&frame.Scene.Instances.Any(i=>i.SourceEntityId.EndsWith("/mesh/302",StringComparison.Ordinal)),
            "Shared presentation registers real Plane display and both distinct cooked triangle assets.");
        Check("authoring-render-save-binding",frame.Binding.CanonicalState=="PHYLAB14/"+Hash(s.Save())&&frame.Binding.StateSha256==LabView.Hash(frame.Binding.CanonicalState),
            "The rendered candidate commits the full Lab save including selection, CAS and pending metadata.");
        foreach(var binding in s.MutableSession!.PhysicsBindings.Where(b=>b.ColliderId!=200))
        {
            var entity=s.MutableSession.Get(binding.EntityId);string prefix=$"physics-mutable/entity/{entity.Id}/handle/{entity.Handle.Index}/{entity.Handle.Generation}/";
            Check("authoring-full-visible-owner-"+binding.ColliderId,frame.Scene.Instances.Any(i=>i.SourceEntityId.StartsWith(prefix,StringComparison.Ordinal)),
                "All body / terrain instances carry complete UUID and ECS lifetime from the authoritative binding.");
        }
        Check("authoring-hud-raw-definition",LabView.Hud(s).Contains(selected.Entity.ToString(),StringComparison.Ordinal)
            &&LabView.Hud(s).Contains($"Selected Collider {selected.Collider} [{selected.Handle.Index}:{selected.Handle.Generation}]",StringComparison.Ordinal)
            &&LabView.Hud(s).Contains("massRaw "+2*LabFixtures.S,StringComparison.Ordinal)&&LabView.Hud(s).Contains("DimensionsRaw",StringComparison.Ordinal),
            "HUD reports exact selection, raw author definition, inertia and the v14 save profile.");
        AuthoringTerrainLifetime(s,MutableTerrainKind.Plane,300);AuthoringTerrainLifetime(s,MutableTerrainKind.Mesh,301);
        s.SelectAuthoring(false);var actor=s.AuthoringSelection!.Value;s.QueueMutableDelete();AuthoringRoundTrip("authoring-body-delete-pending",s);s.Step();
        Check("authoring-selection-deleted-lifetime",s.AuthoringSelection is null&&s.MutableDeleted?.Handle==actor.Handle,"Deleting the selected lifetime clears selection without resolving a replacement by ColliderId.");
        s.QueueMutableSpawn(RigidGeometryKind.Sphere,true);s.Step();s.SelectAuthoring(false);
        var replacement=s.AuthoringSelection!.Value;Check("authoring-body-reuse-selection",replacement.Collider==actor.Collider&&replacement.Entity!=actor.Entity&&replacement.Handle!=actor.Handle,
            "Reused ColliderId has a new UUID / generation and requires explicit current selection.");
        var heldState=s.Save();Check("authoring-body-and-edit-old-lifetime",s.MutableRejectStale()&&s.RejectStaleEdit()&&heldState.AsSpan().SequenceEqual(s.Save()),
            "Both body destroy and raw edit witnesses reject the removed ECS lifetime.");
        var exact=s.Save();Check("authoring-complete-replay",s.Replay()&&exact.AsSpan().SequenceEqual(s.Save()),"Game replay owns cook bytes and rebuilds all deletion / CAS projections while Lab metadata stays exact.");
        AuthoringTokenAttacks();AuthoringCaptureChecks(build);AuthoringLegacyCodecs();AuthoringResumeCase(output);
        File.WriteAllBytes(Path.Combine(output,"authoring-current.phylab"),s.Save());
        s.Reset();Check("authoring-reset-profile",s.AuthoringEditing&&s.World.Tick==0&&s.TerrainSequence==1&&s.MutableSequence==1
            &&s.DeletedTerrain is null&&s.EditWitness is null&&s.AuthoringSelection?.Entity==MutableScene.ActorEntity&&s.Paused,
            "Reset retains explicit authoring profile and starts independent Body / Terrain allocators.");
    }
    private static void AuthoringTerrainLifetime(LabSession owner,MutableTerrainKind kind,uint collider)
    {
        for(int i=0;i<32&&owner.AuthoringSelection?.Collider!=collider;i++)owner.SelectAuthoring(true);
        var old=owner.AuthoringSelection!.Value;Check("authoring-select-terrain-"+kind,old.Collider==collider&&old.Kind==(kind==MutableTerrainKind.Plane?2u:3u),"Terrain selection resolves the actual binding kind and lifetime.");
        owner.QueueTerrainDelete();AuthoringRoundTrip("authoring-terrain-delete-pending-"+kind,owner);var pending=owner.Save();
        var reopened=new LabSession();reopened.Load(pending);owner.Step();reopened.Step();
        Check("authoring-terrain-delete-"+kind,owner.Save().AsSpan().SequenceEqual(reopened.Save())&&owner.DeletedTerrain?.Handle==old.Handle&&owner.AuthoringSelection is null,
            "Terrain deletion clears the full selected lifetime and keeps exact derived Plane / Cook identity.");
        owner.QueueTerrain(kind,reuse:true);owner.Step();for(int i=0;i<32&&owner.AuthoringSelection?.Collider!=collider;i++)owner.SelectAuthoring(true);var current=owner.AuthoringSelection!.Value;
        Check("authoring-terrain-reuse-"+kind,current.Collider==old.Collider&&current.Entity!=old.Entity&&current.Handle!=old.Handle,
            "Terrain ID reuse has a new UUID / complete ECS handle.");
        var held=owner.Save();Check("authoring-terrain-stale-"+kind,owner.RejectStaleTerrain()&&held.AsSpan().SequenceEqual(owner.Save()),
            "Stale Terrain deletion is tested on a Game fork and preserves full live state.");
        var live=owner.MutableGame.CommittedTerrainDeletions.Last() with{Entity=current.Entity,Handle=current.Handle};
        MutableRejectCode("authoring-live-terrain-trial-"+kind,owner,()=>owner.RejectStaleTerrain(live),"LAB_AUTHORING_TERRAIN_STALE_HOLD");
    }
    private static void AuthoringLegacyCodecs()
    {
        foreach(var profile in new[]{PhysicsMutableProfile.LegacyBodies,PhysicsMutableProfile.Joints})
        {
            var owner=new LabSession(LabScenario.MutableBodies,profile);owner.Step();owner.QueueMutableSpawn(RigidGeometryKind.Capsule);var save=owner.Save();
            var copy=new LabSession(LabScenario.MutableBodies);copy.Load(save);
            Check("authoring-opens-legacy-"+profile,!copy.AuthoringEditing&&copy.MutableProfile==profile&&copy.Save().AsSpan().SequenceEqual(save)
                &&save.AsSpan(0,8).SequenceEqual(profile==PhysicsMutableProfile.Joints?"PHYLAB13"u8:"PHYLAB12"u8),
                "Old save magic, complete bytes and explicit Game profile survive opening in the fresh authoring UI owner.");
            owner.Step();copy.Step();Check("authoring-legacy-step-"+profile,owner.Save().AsSpan().SequenceEqual(copy.Save()),"Restored legacy behavior remains exact after applying pending Body creation.");
            copy.Reset();Check("authoring-legacy-reset-"+profile,copy.MutableProfile==profile&&!copy.AuthoringEditing,"Legacy Reset does not silently migrate its profile.");
        }
    }
    private sealed class CaptureFixture(bool isolated,int fail,Action? commit=null):IDevelopmentCaptureCandidate
    {
        internal readonly byte[] Pixels=Enumerable.Repeat((byte)37,256*256*4).ToArray();internal bool Disposed,Committed;
        public bool Isolated=>isolated;
        public byte[] Capture(){if(fail==1)throw new InvalidOperationException("LAB_FIXTURE_CAPTURE");return Pixels;}
        public void Commit(){commit?.Invoke();if(fail==2)throw new InvalidOperationException("LAB_FIXTURE_COMMIT");Committed=true;}
        public void Dispose(){Disposed=true;if(fail==3)throw new InvalidOperationException("LAB_FIXTURE_DISPOSE");Array.Fill(Pixels,(byte)99);}
    }
    private static void AuthoringCaptureChecks(string build)
    {
        var owner=AuthoringFixture();owner.Pause(false);var before=owner.Save();var view=new LabView(build,"authoring-candidate");
        foreach(var test in new[]{(true,1,false),(false,1,true),(true,2,true),(false,2,true),(true,3,true)})
        {
            var fake=new CaptureFixture(test.Item1,test.Item2);bool rejected=false,uncertain=false;
            try{LabAuthoringCapture.Apply(owner,s=>s.QueueBodyEdit(2),view,_=>fake);}catch(LabCaptureExchangeException e){rejected=true;uncertain=e.Uncertain;}
            Check("authoring-capture-hold-"+test.Item1+"-"+test.Item2,rejected&&uncertain==test.Item3&&fake.Disposed&&before.AsSpan().SequenceEqual(owner.Save())&&!owner.Paused,
                "Rejected capture keeps all owner bytes and saved pause; shared touch / teardown uncertainty is reported separately.");
        }
        bool oldAtCommit=false;var success=new CaptureFixture(true,0,()=>oldAtCommit=before.AsSpan().SequenceEqual(owner.Save()));
        var pixels=LabAuthoringCapture.Apply(owner,s=>s.QueueBodyEdit(2),view,_=>success);
        Check("authoring-capture-publishes-last",oldAtCommit&&success.Committed&&success.Disposed&&owner.PendingBodyEdit is not null
            &&!before.AsSpan().SequenceEqual(owner.Save())&&pixels.Rgba.All(b=>b==37)&&pixels.Bgra.All(b=>b==37),
            "Owner is held until Commit / teardown succeeds, and published pixels are owned before candidate disposal.");
        var held=owner.Save();int prepareCalls=0;MutableReject("authoring-validation-before-capture",owner,()=>LabAuthoringCapture.Apply(owner,s=>s.QueueBodyEdit(1),view,_=>{prepareCalls++;return new CaptureFixture(true,0);}));
        Check("authoring-validation-does-not-touch-native",prepareCalls==0&&held.AsSpan().SequenceEqual(owner.Save()),"Pending command validation fails before native candidate preparation.");
    }
    private readonly record struct AuthoringOffsets(int TerrainSequence,int Selection,int DeletedTerrain,int PendingTerrain,int Witness,int EditPending,int GameLength);
    private static AuthoringOffsets AuthoringSaveOffsets(byte[] bytes)
    {
        int offset=21;for(int i=0;i<2;i++){bool flag=bytes[offset++]!=0;if(flag)offset+=52;}for(int i=0;i<2;i++){bool flag=bytes[offset++]!=0;if(flag)offset+=12;}
        int sequence=offset;offset+=4;int Optional(int length){bool flag=bytes[offset++]!=0;int start=flag?offset:-1;if(flag)offset+=length;return start;}
        int selection=Optional(52);
        int Terrain(){bool flag=bytes[offset++]!=0;if(!flag)return -1;int start=offset;offset+=52;bool plane=bytes[offset++]!=0;if(plane)offset+=36;bool hash=bytes[offset++]!=0;if(hash)offset+=32;offset+=24;return start;}
        int deleted=Terrain(),pending=Terrain(),witness=Optional(120),edit=Optional(120);
        return new(sequence,selection,deleted,pending,witness,edit,offset);
    }
    private static byte[] AuthoringReplaceGame(byte[] save,byte[] game)
    {
        int offset=AuthoringSaveOffsets(save).GameLength;using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write(save.AsSpan(0,offset));writer.Write(game.Length);writer.Write(game);writer.Flush();var payload=stream.ToArray();return [..payload,..System.Security.Cryptography.SHA256.HashData(payload)];
    }
    private static void AuthoringTokenAttacks()
    {
        var owner=AuthoringFixture();owner.QueueTerrain(MutableTerrainKind.Plane);owner.Step();owner.SelectAuthoring(true);
        var beforeDeleteGame=owner.MutableGame.Save();owner.QueueTerrainDelete();var pending=owner.Save();var p=AuthoringSaveOffsets(pending);
        foreach(var attack in new[]{("pending-collider",p.PendingTerrain+44), ("pending-handle",p.PendingTerrain+40),("pending-plane-offset",p.PendingTerrain+85)})
        {var forged=pending.ToArray();forged[attack.Item2]^=1;Rehash(forged);MutableReject("authoring-forged-"+attack.Item1,owner,()=>owner.Load(forged));}
        var labelGame=PhysicsMutableGame.FromSave(beforeDeleteGame);labelGame.Execute(new("set-field",[MutableScene.ActorEntity.ToString(),PhysicsMutableGame.LabelId.ToString(),PhysicsMutableGame.NameId.ToString(),"label-only-pending"]),(a,b)=>checked(a+b));
        var labelForged=AuthoringReplaceGame(pending,labelGame.Save());MutableRejectCode("authoring-forged-label-terrain-pending",owner,()=>owner.Load(labelForged),"LAB_AUTHORING_PENDING_TOKEN");
        owner.Step();owner.QueueTerrain(MutableTerrainKind.Plane,reuse:true);owner.Step();owner.SelectAuthoring(true);var current=owner.AuthoringSelection!.Value;
        var deleted=owner.Save();var d=AuthoringSaveOffsets(deleted);var liveDeleted=deleted.ToArray();
        Encoding.ASCII.GetBytes(current.Entity.ToString()).CopyTo(liveDeleted,d.DeletedTerrain);BinaryPrimitives.WriteInt32LittleEndian(liveDeleted.AsSpan(d.DeletedTerrain+36),current.Handle.Index);
        BinaryPrimitives.WriteUInt32LittleEndian(liveDeleted.AsSpan(d.DeletedTerrain+40),current.Handle.Generation);Rehash(liveDeleted);
        MutableRejectCode("authoring-forged-live-terrain-deleted",owner,()=>owner.Load(liveDeleted),"LAB_AUTHORING_DELETED_TOKEN");
        foreach(var attack in new[]{("selection-generation",d.Selection+40),("selection-collider",d.Selection+44),("selection-kind",d.Selection+48),("deleted-plane",d.DeletedTerrain+61)})
        {var forged=deleted.ToArray();forged[attack.Item2]^=1;Rehash(forged);MutableReject("authoring-forged-"+attack.Item1,owner,()=>owner.Load(forged));}
        var allocator=new LabSession();var reserved=deleted.ToArray();BinaryPrimitives.WriteUInt32LittleEndian(reserved.AsSpan(d.TerrainSequence),2);Rehash(reserved);allocator.Load(reserved);
        MutableRejectCode("authoring-reserved-terrain-uuid-held",allocator,()=>allocator.QueueTerrain(MutableTerrainKind.Mesh),"LAB_AUTHORING_SEQUENCE_ENTITY");
        owner.SelectAuthoring(false);owner.QueueBodyEdit(2);var editPending=owner.Save();var e=AuthoringSaveOffsets(editPending);
        foreach(var attack in new[]{("edit-pending-handle",e.EditPending+40),("edit-pending-collider",e.EditPending+44),("edit-pending-expected",e.EditPending+76),("edit-pending-replacement",e.EditPending+112)})
        {var forged=editPending.ToArray();forged[attack.Item2]^=1;Rehash(forged);MutableReject("authoring-forged-"+attack.Item1,owner,()=>owner.Load(forged));}
        owner.Step();var editSave=owner.Save();var w=AuthoringSaveOffsets(editSave);var wrongWitness=editSave.ToArray();wrongWitness[w.Witness+112]^=1;Rehash(wrongWitness);
        MutableRejectCode("authoring-forged-edit-witness",owner,()=>owner.Load(wrongWitness),"LAB_AUTHORING_EDIT_WITNESS");
        var acceptedEdit=owner.EditWitness!.Value;
        var now=acceptedEdit with{Expected=owner.MutableGame.BodyDefinition(acceptedEdit.Entity),Replacement=acceptedEdit.Expected};
        MutableRejectCode("authoring-live-cas-trial-holds-owner",owner,()=>owner.RejectStaleEdit(now),"LAB_AUTHORING_EDIT_STALE_HOLD");
    }
    private static void AuthoringResumeCase(string output)
    {
        var owner=AuthoringFixture();owner.QueueMutableSpawn(RigidGeometryKind.Sphere);owner.Step();
        owner.QueueBodyEdit(0);owner.Step();owner.QueueBodyEdit(0);
        var game=owner.MutableGame;var plane=EntityId.Parse("73000000-0000-0000-0000-000000000100");var mesh=EntityId.Parse("73000000-0000-0000-0000-000000000101");
        game.Execute(game.PlanePresetCommand(plane,300),(a,b)=>checked(a+b));game.Execute(game.MeshPresetCommand(mesh,301,true),(a,b)=>checked(a+b));
        var endpoint=game.Session.PhysicsBindings.Single(b=>b.ColliderId==2).EntityId;game.Execute(game.JointPresetCommand(1,JointKind.BallSocket,MutableScene.FloorEntity,endpoint),(a,b)=>checked(a+b));
        var start=owner.Save();File.WriteAllBytes(Path.Combine(output,"authoring-resume.phylab"),start);var copy=new LabSession();copy.Load(start);int first=States.Count;
        Check("authoring-resume-mixed-pending",copy.PendingCount==4&&copy.PendingBodyEdit is not null&&copy.AuthoringSelection==owner.AuthoringSelection&&start.AsSpan().SequenceEqual(copy.Save()),
            "Mixed Body CAS / Plane / owned Mesh / Joint FIFO and current selection survive complete Lab Load.");
        for(int i=0;i<128;i++)
        {
            MutableResumeAdvance(owner);copy.Step();Check("authoring-resume-step-"+i,owner.Save().AsSpan().SequenceEqual(copy.Save())
                &&owner.LastMutableStep!.TopologyEvents.SequenceEqual(copy.LastMutableStep!.TopologyEvents)&&owner.LastStep.TriggerEvents.SequenceEqual(copy.LastStep.TriggerEvents),
                "Each reopened Tick agrees in full state, raw / mapped events, Terrain owner, CAS and Joint lifetime.");
        }
        Check("authoring-resume-final-definition",owner.MutableGame.BodyDefinition(MutableScene.ActorEntity).Kind==RigidGeometryKind.Capsule
            &&owner.World.Meshes.Single().Mesh.AssetHash==MutableAuthoringPresets.Mesh(true).AssetHash&&owner.World.Planes.Single().Id==300
            &&owner.MutableJointBindings.Single().Handle.Id==1&&owner.MutableJointBindings.Single().EntityB==endpoint,
            "Final state independently retains authored Capsule, actual Ramp Cook, Plane and separate Joint endpoint.");
        File.WriteAllLines(Path.Combine(output,"authoring-resume-expected.tsv"),States.Skip(first));File.WriteAllBytes(Path.Combine(output,"authoring-resume-final.phylab"),owner.Save());
    }
}
