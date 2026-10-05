using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

/// <summary>Current selection uses the complete ECS lifetime; Kind is the binding kind, not an array index.</summary>
internal readonly record struct MutableLabSelection(EntityId Entity,EcsEntityHandle Handle,uint Collider,uint Kind);

internal sealed partial class MutableLabOwner
{
    private uint nextTerrainSequence=1;
    private MutableLabSelection? selection;
    private TerrainDeletionObservation? deletedTerrain,pendingTerrainDeletion;
    private BodyEditObservation? editWitness,pendingBodyEdit;
    internal MutableLabSelection? Selection=>selection;
    internal uint NextTerrainSequence=>nextTerrainSequence;
    internal TerrainDeletionObservation? DeletedTerrain=>deletedTerrain;
    internal TerrainDeletionObservation? PendingTerrainDeletion=>pendingTerrainDeletion;
    internal BodyEditObservation? EditWitness=>editWitness;
    internal BodyEditObservation? PendingBodyEdit=>pendingBodyEdit;
    internal bool CanRejectStaleEdit=>editWitness is {} edit&&(!game.Session.TryGetHandle(edit.Entity,out var handle)
        ||handle!=edit.Handle||game.BodyDefinition(edit.Entity)!=edit.Expected);
    private void RequireAuthoring(){if(!AuthoringEditingEnabled)throw new InvalidDataException("LAB_AUTHORING_PROFILE");}
    private static EntityId TerrainSpawnId(uint sequence)=>EntityId.Parse($"73000000-0000-0000-0000-{sequence:x12}");
    internal MutableLabOwner Fork()
    {
        var copy=new MutableLabOwner(SelectedProfile){game=(PhysicsMutableGame)game.Fork(),nextSequence=nextSequence,
            deleted=deleted,pendingDeletion=pendingDeletion,deletedJoint=deletedJoint,pendingJointDeletion=pendingJointDeletion,
            nextTerrainSequence=nextTerrainSequence,selection=selection,deletedTerrain=deletedTerrain,pendingTerrainDeletion=pendingTerrainDeletion,
            editWitness=editWitness,pendingBodyEdit=pendingBodyEdit};
        return copy;
    }
    internal void SelectNext(bool terrain)
    {
        RequireAuthoring();var s=Session;var bodies=s.Physics.Bodies.Where(b=>!b.IsStatic).Select(b=>b.State.Definition.Id).ToHashSet();
        var entries=s.PhysicsBindings.Where(b=>!MutableScene.IsPinned(b.EntityId)).OrderBy(b=>b.ColliderId)
            .Select(b=>CurrentSelection(s,b.EntityId)).Where(b=>terrain?b.Kind is 2 or 3:b.Kind==1&&bodies.Contains(b.Collider)).ToArray();
        if(entries.Length==0){selection=null;return;}
        int index=selection is {} current?Array.IndexOf(entries,current):-1;selection=entries[(index+1)%entries.Length];
    }
    private static MutableLabSelection CurrentSelection(MutableRigidSession session,EntityId id)
    {
        var entity=session.Get(id);uint collider=session.GetColliderId(id);
        uint kind=checked((uint)session.GetComponent(id,EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderKindField).Raw);
        return new(id,entity.Handle,collider,kind);
    }
    private MutableLabSelection Selected(uint kind)
    {
        RequireAuthoring();var value=selection??throw new InvalidDataException("LAB_AUTHORING_NO_SELECTION");
        if(CurrentSelection(Session,value.Entity)!=value||value.Kind!=kind)throw new InvalidDataException("LAB_AUTHORING_SELECTION");
        return value;
    }
    private void DeleteSelectedBody()
    {
        Ready();var selected=Selected(1);var body=World.Bodies.Single(b=>b.State.Definition.Id==selected.Collider);
        if(body.IsStatic||MutableScene.IsPinned(selected.Entity))throw new InvalidDataException("LAB_AUTHORING_PINNED");
        if(World.Joints.Any(j=>j.BodyA==selected.Collider||j.BodyB==selected.Collider))throw new InvalidDataException("LAB_MUTABLE_BODY_JOINT_DEPENDENCY");
        var token=new MutableLabToken(selected.Entity,selected.Handle,selected.Collider,body.Geometry?.ShapeKind??(RigidGeometryKind)body.State.Definition.Shape);
        game.Execute(Destroy(token),Logic);pendingDeletion=token;
    }
    internal void SpawnTerrain(MutableTerrainKind kind,bool ramp=false,bool reuse=false)
    {
        RequireAuthoring();Ready();if(nextTerrainSequence==uint.MaxValue)throw new InvalidDataException("LAB_AUTHORING_SEQUENCE");
        var entity=TerrainSpawnId(nextTerrainSequence);if(Session.TryGetHandle(entity,out _))throw new InvalidDataException("LAB_AUTHORING_SEQUENCE_ENTITY");
        uint collider;
        if(reuse){var old=deletedTerrain??throw new InvalidDataException("LAB_AUTHORING_NO_TERRAIN_DELETION");kind=old.Kind;collider=old.ColliderId;}
        else
        {var ids=Session.PhysicsBindings.Select(b=>b.ColliderId).ToHashSet();collider=300;while(ids.Contains(collider)){if(collider==uint.MaxValue)throw new InvalidDataException("LAB_AUTHORING_COLLIDER_LIMIT");collider++;}}
        if(kind==MutableTerrainKind.Plane&&World.Planes.Length>=16||kind==MutableTerrainKind.Mesh&&World.Meshes.Length>=16)throw new InvalidDataException("LAB_AUTHORING_TERRAIN_LIMIT");
        var command=kind==MutableTerrainKind.Plane?game.PlanePresetCommand(entity,collider):kind==MutableTerrainKind.Mesh
            ?game.MeshPresetCommand(entity,collider,ramp):throw new InvalidDataException("LAB_AUTHORING_TERRAIN_KIND");
        game.Execute(command,Logic);nextTerrainSequence++;
    }
    internal void DeleteTerrain()
    {
        RequireAuthoring();Ready();var selected=selection??throw new InvalidDataException("LAB_AUTHORING_NO_SELECTION");
        if(selected.Kind is not(2 or 3)||CurrentSelection(Session,selected.Entity)!=selected)throw new InvalidDataException("LAB_AUTHORING_SELECTION");
        game.Execute(game.TerrainDestroyCommand(selected.Entity),Logic);pendingTerrainDeletion=game.PendingTerrainDeletions.Last();
    }
    internal void EditBody(int operation)
    {
        Ready();var selected=Selected(1);var current=game.BodyDefinition(selected.Entity);DevelopmentCommand command;
        if(operation==0)
        {
            var kind=current.Kind==RigidGeometryKind.Sphere?RigidGeometryKind.Box:current.Kind==RigidGeometryKind.Box?RigidGeometryKind.Capsule:RigidGeometryKind.Sphere;
            command=game.BodyEditPresetCommand(selected.Entity,kind);
        }
        else
        {
            var replacement=current;
            if(operation==1)
            {
                long radius=current.Dimensions.XRaw==S/8?S/4:S/8;
                replacement=current with{Dimensions=current.Kind switch{RigidGeometryKind.Sphere=>new(radius,0,0),RigidGeometryKind.Box=>new(radius,radius,radius),_=>new(radius,radius,0)}};
                var body=World.Bodies.Single(b=>b.State.Definition.Id==selected.Collider);
                if(!MutableAuthoringPresets.Fits(World,body,replacement))throw new InvalidDataException("LAB_AUTHORING_EDIT_PRESET_FIT");
            }
            else if(operation==2)replacement=current with{MassRaw=current.MassRaw==S?2*S:S};
            else throw new InvalidDataException("LAB_AUTHORING_EDIT_OPERATION");
            command=game.BodyEditCommand(selected.Entity,replacement);
        }
        game.Execute(command,Logic);pendingBodyEdit=game.PendingBodyEdits.Last();
    }
    internal bool RejectStaleTerrain()=>RejectStaleTerrain(deletedTerrain??throw new InvalidDataException("LAB_AUTHORING_NO_TERRAIN_DELETION"));
    internal bool RejectStaleTerrain(TerrainDeletionObservation token)
    {
        RequireAuthoring();var before=Save(true);var candidate=(PhysicsMutableGame)game.Fork();bool rejected=false;
        try{candidate.Execute(new("terrain-destroy",[token.Entity.ToString(),Raw(token.Handle.Index),Raw(token.Handle.Generation)]),Logic);}
        catch(Exception error)when(error is InvalidDataException or DevelopmentException or EcsException or RigidBodyException){rejected=true;}
        if(!rejected||!before.AsSpan().SequenceEqual(Save(true)))throw new InvalidDataException("LAB_AUTHORING_TERRAIN_STALE_HOLD");return true;
    }
    internal bool RejectStaleEdit()=>RejectStaleEdit(editWitness??throw new InvalidDataException("LAB_AUTHORING_NO_EDIT_WITNESS"));
    internal bool RejectStaleEdit(BodyEditObservation token)
    {
        RequireAuthoring();var before=Save(true);var candidate=(PhysicsMutableGame)game.Fork();bool rejected=false;
        try{candidate.Execute(candidate.BodyEditCommand(token),Logic);}
        catch(Exception error)when(error is InvalidDataException or DevelopmentException or EcsException or RigidBodyException){rejected=true;}
        if(!rejected||!before.AsSpan().SequenceEqual(Save(true)))throw new InvalidDataException("LAB_AUTHORING_EDIT_STALE_HOLD");return true;
    }
    private void CompleteAuthoringStep()
    {
        if(pendingTerrainDeletion is {} terrain){deletedTerrain=terrain;pendingTerrainDeletion=null;}
        if(pendingBodyEdit is {} edit){editWitness=edit;pendingBodyEdit=null;}
        if(selection is {} selected&&(!Session.TryGetHandle(selected.Entity,out var handle)||handle!=selected.Handle))selection=null;
    }
    private void ValidateAuthoringUiState()
    {
        RequireAuthoring();var s=Session;
        if(nextTerrainSequence==0)throw new InvalidDataException("LAB_AUTHORING_SEQUENCE");
        if(selection is {} selected&&(CurrentSelection(s,selected.Entity)!=selected||MutableScene.IsPinned(selected.Entity)
            ||selected.Kind==1&&!s.Physics.Bodies.Any(b=>b.State.Definition.Id==selected.Collider&&!b.IsStatic)))throw new InvalidDataException("LAB_AUTHORING_SELECTION");
        if(deletedTerrain is {} deleted&&(!game.CommittedTerrainDeletions.Contains(deleted)||s.Entities.Any(e=>e.Id==deleted.Entity&&e.Handle==deleted.Handle)))throw new InvalidDataException("LAB_AUTHORING_DELETED_TOKEN");
        if(pendingTerrainDeletion is {} pending)
        {
            if(!game.PendingTerrainDeletions.Contains(pending)||CurrentTerrain(s,pending.Entity)!=pending)throw new InvalidDataException("LAB_AUTHORING_PENDING_TOKEN");
        }
        if(editWitness is {} witness&&!game.CommittedBodyEdits.Contains(witness))throw new InvalidDataException("LAB_AUTHORING_EDIT_WITNESS");
        if(pendingBodyEdit is {} edit&&(!game.PendingBodyEdits.Contains(edit)||s.Get(edit.Entity).Handle!=edit.Handle
            ||s.GetColliderId(edit.Entity)!=edit.ColliderId||game.BodyDefinition(edit.Entity)!=edit.Expected))throw new InvalidDataException("LAB_AUTHORING_PENDING_EDIT");
    }
    private static TerrainDeletionObservation CurrentTerrain(MutableRigidSession session,EntityId entity)
    {
        var state=session.Get(entity);uint collider=session.GetColliderId(entity);var physics=session.Physics;
        var plane=physics.Planes.Where(p=>p.Id==collider).ToArray();if(plane.Length==1)return new(entity,state.Handle,collider,MutableTerrainKind.Plane,plane[0],null,default);
        var mesh=physics.Meshes.Single(m=>m.Id==collider);return new(entity,state.Handle,collider,MutableTerrainKind.Mesh,null,mesh.Mesh.AssetHash,mesh.Position);
    }
    private byte[] SaveAuthoring(bool paused)
    {
        ValidateAuthoringUiState();var current=game.Save();using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write("PHYLAB14"u8);w.Write(14u);w.Write((uint)LabScenario.MutableBodies);w.Write(paused?(byte)1:(byte)0);w.Write(nextSequence);
        WriteToken(w,deleted);WriteToken(w,pendingDeletion);WriteJointToken(w,deletedJoint);WriteJointToken(w,pendingJointDeletion);
        w.Write(nextTerrainSequence);WriteSelection(w,selection);WriteTerrainToken(w,deletedTerrain);WriteTerrainToken(w,pendingTerrainDeletion);WriteEditToken(w,editWitness);WriteEditToken(w,pendingBodyEdit);
        w.Write(current.Length);w.Write(current);w.Flush();var payload=stream.ToArray();
        if(payload.Length+32>MaximumAuthoringSaveBytes)throw new InvalidDataException("LAB_SAVE_SIZE");return [..payload,..SHA256.HashData(payload)];
    }
    private static (MutableLabOwner Owner,bool Paused) LoadAuthoring(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <74 or >MaximumAuthoringSaveBytes||!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new InvalidDataException("LAB_SAVE_HASH");
        var r=new Reader(bytes[..^32]);if(!r.Bytes(8).SequenceEqual("PHYLAB14"u8)||r.UInt()!=14||r.UInt()!=(uint)LabScenario.MutableBodies)throw new InvalidDataException("LAB_SAVE_VERSION");
        bool paused=r.Flag();uint sequence=r.UInt();if(sequence==0)throw new InvalidDataException("LAB_MUTABLE_SEQUENCE");
        var deleted=r.Token(true);var pending=r.Token(true);var jointDeleted=r.JointToken();var jointPending=r.JointToken();uint terrainSequence=r.UInt();
        var selected=ReadSelection(ref r);var terrainDeleted=ReadTerrainToken(ref r);var terrainPending=ReadTerrainToken(ref r);var witness=ReadEditToken(ref r);var edit=ReadEditToken(ref r);
        int length=checked((int)r.UInt());if(length is <=0 or >16*1024*1024||r.Remaining!=length)throw new InvalidDataException("LAB_SAVE_COUNTS");
        var loaded=PhysicsMutableGame.FromSave(r.Bytes(length));if(loaded.SelectedProfile!=PhysicsMutableProfile.Authoring)throw new InvalidDataException("LAB_AUTHORING_PROFILE");
        var owner=new MutableLabOwner(PhysicsMutableProfile.Authoring){game=loaded,nextSequence=sequence,deleted=deleted,pendingDeletion=pending,deletedJoint=jointDeleted,pendingJointDeletion=jointPending,
            nextTerrainSequence=terrainSequence,selection=selected,deletedTerrain=terrainDeleted,pendingTerrainDeletion=terrainPending,editWitness=witness,pendingBodyEdit=edit};
        var session=owner.Session;
        if(deleted is {} d&&(!loaded.CommittedBodyDeletions.Contains(Observation(d))||session.Entities.Any(e=>e.Id==d.Entity&&e.Handle==d.Handle)))throw new InvalidDataException("LAB_MUTABLE_DELETED_TOKEN");
        if(pending is {} p)
        {
            var body=session.Physics.Bodies.Where(b=>b.State.Definition.Id==p.Collider).ToArray();
            if(!loaded.PendingBodyDeletions.Contains(Observation(p))||session.Get(p.Entity).Handle!=p.Handle||session.GetColliderId(p.Entity)!=p.Collider||body.Length!=1||body[0].IsStatic||Shape(body[0])!=p.Shape)throw new InvalidDataException("LAB_MUTABLE_PENDING_TOKEN");
        }
        if(jointDeleted is {} jd&&(!loaded.CommittedJointDeletions.Any(d=>d.Handle==jd)||owner.JointBindings.Any(j=>j.Handle==jd)))throw new InvalidDataException("LAB_MUTABLE_JOINT_DELETED_TOKEN");
        if(jointPending is {} jp&&(!loaded.PendingJointDeletions.Any(d=>d.Handle==jp)||!owner.JointBindings.Any(j=>j.Handle==jp)))throw new InvalidDataException("LAB_MUTABLE_JOINT_PENDING_TOKEN");
        owner.ValidateAuthoringUiState();if(!owner.Save(paused).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("LAB_SAVE_CANONICAL");return(owner,paused);
    }
    private static void WriteEntity(BinaryWriter w,EntityId id)=>w.Write(Encoding.ASCII.GetBytes(id.ToString()));
    private static EntityId ReadEntity(ref Reader r)
    {var raw=r.Bytes(36);foreach(byte value in raw)if(value>127)throw new InvalidDataException("LAB_AUTHORING_TOKEN");if(!EntityId.TryParse(Encoding.ASCII.GetString(raw),out var id))throw new InvalidDataException("LAB_AUTHORING_TOKEN");return id;}
    private static EcsEntityHandle ReadHandle(ref Reader r)
    {int index=checked((int)r.UInt());uint generation=r.UInt();if(index<0||index>=EcsWorld.MaximumEntities||generation==0)throw new InvalidDataException("LAB_AUTHORING_TOKEN");return new(index,generation);}
    private static void WriteVector(BinaryWriter w,PhysicsVector3 value){w.Write(value.XRaw);w.Write(value.YRaw);w.Write(value.ZRaw);}
    private static PhysicsVector3 ReadVector(ref Reader r)=>new(unchecked((long)r.ULong()),unchecked((long)r.ULong()),unchecked((long)r.ULong()));
    private static void WriteSelection(BinaryWriter w,MutableLabSelection? value)
    {w.Write(value is not null);if(value is not {} s)return;WriteEntity(w,s.Entity);w.Write(s.Handle.Index);w.Write(s.Handle.Generation);w.Write(s.Collider);w.Write(s.Kind);}
    private static MutableLabSelection? ReadSelection(ref Reader r)
    {if(!r.Flag())return null;var id=ReadEntity(ref r);var handle=ReadHandle(ref r);uint collider=r.UInt(),kind=r.UInt();if(collider==0||kind is <1 or >3)throw new InvalidDataException("LAB_AUTHORING_SELECTION");return new(id,handle,collider,kind);}
    private static void WriteTerrainToken(BinaryWriter w,TerrainDeletionObservation? value)
    {
        w.Write(value is not null);if(value is not {} t)return;WriteEntity(w,t.Entity);w.Write(t.Handle.Index);w.Write(t.Handle.Generation);w.Write(t.ColliderId);w.Write((uint)t.Kind);
        w.Write(t.Plane is not null);if(t.Plane is {} plane){w.Write(plane.Id);WriteVector(w,plane.Normal);w.Write(plane.OffsetRaw);}
        w.Write(t.MeshHash is not null);if(t.MeshHash is {} hash)w.Write(Convert.FromHexString(hash));WriteVector(w,t.Position);
    }
    private static TerrainDeletionObservation? ReadTerrainToken(ref Reader r)
    {
        if(!r.Flag())return null;var entity=ReadEntity(ref r);var handle=ReadHandle(ref r);uint collider=r.UInt();var kind=(MutableTerrainKind)r.UInt();
        RigidPlane? plane=r.Flag()?new(r.UInt(),ReadVector(ref r),unchecked((long)r.ULong())):null;string? hash=r.Flag()?Convert.ToHexStringLower(r.Bytes(32)):null;var position=ReadVector(ref r);
        if(collider==0||kind==MutableTerrainKind.Plane&&(plane is null||plane.Value.Id!=collider||hash is not null||position!=default)
            ||kind==MutableTerrainKind.Mesh&&(plane is not null||hash is null)||kind is not(MutableTerrainKind.Plane or MutableTerrainKind.Mesh))throw new InvalidDataException("LAB_AUTHORING_TOKEN");
        return new(entity,handle,collider,kind,plane,hash,position);
    }
    private static void WritePrimitive(BinaryWriter w,RigidPrimitiveDefinition p){w.Write((uint)p.Kind);WriteVector(w,p.Dimensions);w.Write(p.MassRaw);}
    private static RigidPrimitiveDefinition ReadPrimitive(ref Reader r)
    {var kind=(RigidGeometryKind)r.UInt();var dimensions=ReadVector(ref r);long mass=unchecked((long)r.ULong());if(kind is not(RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))throw new InvalidDataException("LAB_AUTHORING_TOKEN");return new(kind,dimensions,mass);}
    private static void WriteEditToken(BinaryWriter w,BodyEditObservation? value)
    {w.Write(value is not null);if(value is not {} t)return;WriteEntity(w,t.Entity);w.Write(t.Handle.Index);w.Write(t.Handle.Generation);w.Write(t.ColliderId);WritePrimitive(w,t.Expected);WritePrimitive(w,t.Replacement);}
    private static BodyEditObservation? ReadEditToken(ref Reader r)
    {if(!r.Flag())return null;var entity=ReadEntity(ref r);var handle=ReadHandle(ref r);uint collider=r.UInt();if(collider==0)throw new InvalidDataException("LAB_AUTHORING_TOKEN");return new(entity,handle,collider,ReadPrimitive(ref r),ReadPrimitive(ref r));}
}
