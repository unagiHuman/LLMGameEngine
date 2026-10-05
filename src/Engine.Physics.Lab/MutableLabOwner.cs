using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal readonly record struct MutableLabToken(EntityId Entity, EcsEntityHandle Handle, uint Collider, RigidGeometryKind Shape);

/// <summary>The sample, SDK and Lab use the same public game owner. Extra bytes are only Lab input metadata.</summary>
internal sealed partial class MutableLabOwner
{
    internal const int MaximumSaveBytes = 16 * 1024 * 1024 + 256;
    internal const int MaximumAuthoringSaveBytes = 16 * 1024 * 1024 + 1024;
    private const long S = LabFixtures.S;
    private PhysicsMutableGame game;
    private uint nextSequence = 1;
    private MutableLabToken? deleted, pendingDeletion;
    private MutableJointHandle? deletedJoint, pendingJointDeletion;
    internal MutableLabOwner(bool jointTopology=true)=>game=new(jointTopology);
    internal MutableLabOwner(PhysicsMutableProfile profile)
    {game=new(profile);if(AuthoringEditingEnabled)SelectNext(false);}
    internal PhysicsMutableProfile SelectedProfile=>game.SelectedProfile;
    internal bool AuthoringEditingEnabled=>game.AuthoringEditingEnabled;
    internal PhysicsMutableGame Game=>game;
    internal bool JointEditingEnabled=>game.JointEditingEnabled;
    internal MutableJointBinding[] JointBindings=>game.JointBindings;
    internal MutableJointHandle? DeletedJoint=>deletedJoint;
    internal MutableJointHandle? PendingJointDeletion=>pendingJointDeletion;
    internal MutableRigidSession Session => game.Session;
    internal RigidDynamicsWorld World => game.Session.Physics;
    internal byte[] StateBytes => game.StateBytes;
    internal int PendingCount => game.PendingCount;
    internal int TapeCount => game.TapeCount;
    internal MutableRigidStepResult? LastStep => game.LastStep;
    internal long Score => game.Score;
    internal MutableLabToken? Deleted => deleted;
    internal MutableLabToken? PendingDeletion => pendingDeletion;
    internal uint NextSequence => nextSequence;
    private static string Raw(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static long Logic(long state, long delta) => checked(state + delta);
    private void Ready()
    { if (PendingCount != 0 && TapeCount != 0) throw new InvalidDataException("LAB_MUTABLE_PENDING_STEP"); }
    private static EntityId SpawnId(uint sequence) => EntityId.Parse($"72000000-0000-0000-0000-{sequence:x12}");
    internal void Spawn(RigidGeometryKind shape, bool reuse = false)
    {
        Ready(); if (nextSequence == uint.MaxValue) throw new InvalidDataException("LAB_MUTABLE_SEQUENCE");
        var spawnEntity=SpawnId(nextSequence);
        if(Session.TryGetHandle(spawnEntity,out _))throw new InvalidDataException("LAB_MUTABLE_SEQUENCE_ENTITY");
        if(World.Bodies.Length>=64)throw new InvalidDataException("LAB_MUTABLE_BODY_LIMIT");
        uint collider;
        if (reuse) collider = deleted?.Collider ?? throw new InvalidDataException("LAB_MUTABLE_NO_DELETION");
        else
        {
            var ids = AuthoringEditingEnabled?Session.PhysicsBindings.Select(b=>b.ColliderId).ToHashSet():World.Bodies.Select(b => b.State.Definition.Id).ToHashSet(); collider = 2;
            while (ids.Contains(collider)) collider++;
            if (collider >= 100) throw new InvalidDataException("LAB_MUTABLE_COLLIDER_LIMIT");
        }
        if (reuse) shape = deleted!.Value.Shape;
        if (shape is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)) throw new InvalidDataException("LAB_MUTABLE_SHAPE");
        long x = shape == RigidGeometryKind.Sphere ? -S / 2 : shape == RigidGeometryKind.Box ? S : S + S / 3;
        long y = shape == RigidGeometryKind.Sphere ? S : S / 2;
        game.Execute(new("body-spawn", [spawnEntity.ToString(), collider.ToString(CultureInfo.InvariantCulture), shape.ToString(), Raw(x), Raw(y), "0"]), Logic);
        nextSequence++;
    }
    internal void Delete()
    {
        if(AuthoringEditingEnabled){DeleteSelectedBody();return;}
        Ready(); var s = Session;
        var bodies = s.Physics.Bodies.Where(b => !b.IsStatic).OrderByDescending(b => b.State.Definition.Id).ToArray();
        if (bodies.Length == 0) throw new InvalidDataException("LAB_MUTABLE_NO_DYNAMIC"); var body = bodies[0];
        if(s.Physics.Joints.Any(j=>j.BodyA==body.State.Definition.Id||j.BodyB==body.State.Definition.Id))throw new InvalidDataException("LAB_MUTABLE_BODY_JOINT_DEPENDENCY");
        var binding = s.PhysicsBindings.Single(b => b.ColliderId == body.State.Definition.Id);
        var entity = s.Get(binding.EntityId);
        var token = new MutableLabToken(entity.Id, entity.Handle, binding.ColliderId, body.Geometry?.ShapeKind ?? (body.State.Definition.Shape == RigidShape.Sphere ? RigidGeometryKind.Sphere : RigidGeometryKind.Box));
        game.Execute(Destroy(token), Logic); pendingDeletion = token;
    }
    internal void SpawnJoint(JointKind kind)
    {
        Ready();RequireJoints();var world=World;
        if(world.Joints.Length>=RigidDynamicsWorld.MaximumJoints)throw new InvalidDataException("LAB_MUTABLE_JOINT_LIMIT");
        var used=world.Joints.Select(j=>j.Id).ToHashSet();uint id=1;while(used.Contains(id))id++;
        var connected=world.Joints.SelectMany(j=>new[]{j.BodyA,j.BodyB}).ToHashSet();
        var candidates=world.Bodies.Where(b=>!b.IsStatic&&!connected.Contains(b.State.Definition.Id)).OrderByDescending(b=>b.State.Definition.Id).ToArray();
        if(candidates.Length==0)throw new InvalidDataException("LAB_MUTABLE_JOINT_ENDPOINT");
        var endpoint=Session.PhysicsBindings.Single(b=>b.ColliderId==candidates[0].State.Definition.Id);
        game.Execute(game.JointPresetCommand(id,kind,MutableScene.FloorEntity,endpoint.EntityId),Logic);
    }
    internal void DeleteJoint()
    {
        Ready();RequireJoints();var bindings=JointBindings.OrderByDescending(j=>j.Handle.Id).ToArray();
        if(bindings.Length==0)throw new InvalidDataException("LAB_MUTABLE_NO_JOINT");
        var handle=bindings[0].Handle;game.Execute(DestroyJoint(handle),Logic);pendingJointDeletion=handle;
    }
    private void RequireJoints(){if(!JointEditingEnabled)throw new InvalidDataException("LAB_MUTABLE_JOINT_PROFILE");}
    private static DevelopmentCommand DestroyJoint(MutableJointHandle handle)=>new("joint-destroy",[handle.Id.ToString(CultureInfo.InvariantCulture),handle.Generation.ToString(CultureInfo.InvariantCulture)]);
    internal bool RejectStaleJoint()=>RejectStaleJoint(deletedJoint??throw new InvalidDataException("LAB_MUTABLE_NO_JOINT_DELETION"));
    internal bool RejectStaleJoint(MutableJointHandle handle)
    {
        RequireJoints();var before=Save(true);var candidate=(PhysicsMutableGame)game.Fork();bool rejected=false;
        try{candidate.Execute(DestroyJoint(handle),Logic);}catch(Exception e)when(e is InvalidDataException or DevelopmentException or EcsException or RigidBodyException){rejected=true;}
        if(!rejected||!before.AsSpan().SequenceEqual(Save(true)))throw new InvalidDataException("LAB_MUTABLE_JOINT_STALE_HOLD");return true;
    }
    private static DevelopmentCommand Destroy(MutableLabToken token) => new("body-destroy", [token.Entity.ToString(), token.Handle.Index.ToString(CultureInfo.InvariantCulture), token.Handle.Generation.ToString(CultureInfo.InvariantCulture)]);
    internal bool RejectStale()=>RejectStale(deleted??throw new InvalidDataException("LAB_MUTABLE_NO_DELETION"));
    internal bool RejectStale(MutableLabToken token)
    {
        var before = Save(true);var candidate=(PhysicsMutableGame)game.Fork();
        bool rejected = false;
        try { candidate.Execute(Destroy(token), Logic); }
        catch (Exception e) when (e is InvalidDataException or DevelopmentException or EcsException or RigidBodyException) { rejected = true; }
        if (!rejected || !before.AsSpan().SequenceEqual(Save(true))) throw new InvalidDataException("LAB_MUTABLE_STALE_HOLD");
        return true;
    }
    internal MutableRigidStepResult Step()
    {
        game.Execute(new("step", []), Logic);
        if (pendingDeletion is { } token) { deleted = token; pendingDeletion = null; }
        if(pendingJointDeletion is {} joint){deletedJoint=joint;pendingJointDeletion=null;}
        if(AuthoringEditingEnabled)CompleteAuthoringStep();
        return LastStep ?? throw new InvalidDataException("LAB_MUTABLE_NO_STEP_RESULT");
    }
    internal bool Replay()
    {
        var bytes = game.Save(); var candidate = (PhysicsMutableGame)game.Load(bytes);
        if (!candidate.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("LAB_REPLAY_MISMATCH");
        game = candidate; return true;
    }
    internal byte[] Save(bool paused)
    {
        if(AuthoringEditingEnabled)return SaveAuthoring(paused);
        var current = game.Save(); using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write(JointEditingEnabled?"PHYLAB13"u8:"PHYLAB12"u8); w.Write(JointEditingEnabled?13u:12u); w.Write((uint)LabScenario.MutableBodies); w.Write(paused ? (byte)1 : (byte)0); w.Write(nextSequence);
        WriteToken(w, deleted); WriteToken(w, pendingDeletion);
        if(JointEditingEnabled){WriteJointToken(w,deletedJoint);WriteJointToken(w,pendingJointDeletion);}
        w.Write(current.Length); w.Write(current); w.Flush();
        var payload = stream.ToArray(); if (payload.Length + 32 > MaximumSaveBytes) throw new InvalidDataException("LAB_SAVE_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    internal static (MutableLabOwner Owner, bool Paused) Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYLAB14"u8))return LoadAuthoring(bytes);
        if (bytes.Length is < 59 or > MaximumSaveBytes || !SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new InvalidDataException("LAB_SAVE_HASH");
        var r = new Reader(bytes[..^32]);
        var magic=r.Bytes(8);uint version=r.UInt();bool jointFormat=magic.SequenceEqual("PHYLAB13"u8)&&version==13;
        if (!(jointFormat||magic.SequenceEqual("PHYLAB12"u8)&&version==12)|| r.UInt() != (uint)LabScenario.MutableBodies) throw new InvalidDataException("LAB_SAVE_VERSION");
        bool paused = r.Flag(); uint sequence = r.UInt(); if (sequence == 0) throw new InvalidDataException("LAB_MUTABLE_SEQUENCE");
        var deleted = r.Token(); var pending = r.Token();var jointDeleted=jointFormat?r.JointToken():null;var jointPending=jointFormat?r.JointToken():null;int length = checked((int)r.UInt());
        if (length is <= 0 or > 16 * 1024 * 1024 || r.Remaining != length) throw new InvalidDataException("LAB_SAVE_COUNTS");
        var owner = new MutableLabOwner(); owner.game = (PhysicsMutableGame)owner.game.Load(r.Bytes(length).ToArray());
        if(owner.JointEditingEnabled!=jointFormat)throw new InvalidDataException("LAB_MUTABLE_JOINT_PROFILE");
        owner.nextSequence = sequence; owner.deleted = deleted; owner.pendingDeletion = pending;owner.deletedJoint=jointDeleted;owner.pendingJointDeletion=jointPending;
        var session=owner.Session;
        if(deleted is {} d)
        {
            if(!owner.game.CommittedBodyDeletions.Contains(Observation(d))||session.Entities.Any(e=>e.Id==d.Entity&&e.Handle==d.Handle))
                throw new InvalidDataException("LAB_MUTABLE_DELETED_TOKEN");
        }
        if (pending is { } p)
        {
            if(!owner.game.PendingBodyDeletions.Contains(Observation(p)))throw new InvalidDataException("LAB_MUTABLE_PENDING_TOKEN");
            var entity = session.Get(p.Entity);var bodies=session.Physics.Bodies.Where(b=>b.State.Definition.Id==p.Collider).ToArray();
            if (entity.Handle != p.Handle || session.GetColliderId(p.Entity) != p.Collider||bodies.Length!=1||bodies[0].IsStatic||Shape(bodies[0])!=p.Shape) throw new InvalidDataException("LAB_MUTABLE_PENDING_TOKEN");
        }
        if(jointDeleted is {} jd&&(!owner.game.CommittedJointDeletions.Any(d=>d.Handle==jd)||owner.JointBindings.Any(j=>j.Handle==jd)))throw new InvalidDataException("LAB_MUTABLE_JOINT_DELETED_TOKEN");
        if(jointPending is {} jp&&(!owner.game.PendingJointDeletions.Any(d=>d.Handle==jp)||!owner.JointBindings.Any(j=>j.Handle==jp)))throw new InvalidDataException("LAB_MUTABLE_JOINT_PENDING_TOKEN");
        if (!owner.Save(paused).AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("LAB_SAVE_CANONICAL");
        return (owner, paused);
    }
    private static BodyDeletionObservation Observation(MutableLabToken t)=>new(t.Entity,t.Handle,t.Collider,t.Shape);
    private static RigidGeometryKind Shape(ContactBody body)=>body.Geometry?.ShapeKind??(body.State.Definition.Shape==RigidShape.Sphere?RigidGeometryKind.Sphere:RigidGeometryKind.Box);
    private static void WriteToken(BinaryWriter w, MutableLabToken? token)
    {
        w.Write(token is null ? (byte)0 : (byte)1); if (token is not { } t) return;
        w.Write(Encoding.ASCII.GetBytes(t.Entity.ToString())); w.Write(t.Handle.Index); w.Write(t.Handle.Generation); w.Write(t.Collider); w.Write((uint)t.Shape);
    }
    private static void WriteJointToken(BinaryWriter w,MutableJointHandle? token)
    {w.Write(token is null?(byte)0:(byte)1);if(token is not {} t)return;w.Write(t.Id);w.Write(t.Generation);}
    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> data = bytes;
        internal readonly int Remaining => data.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        { if (count < 0 || count > data.Length) throw new InvalidDataException("LAB_SAVE_TRUNCATED"); var result = data[..count]; data = data[count..]; return result; }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal ulong ULong()=>BinaryPrimitives.ReadUInt64LittleEndian(Bytes(8));
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new InvalidDataException("LAB_SAVE_FLAG") };
        internal MutableLabToken? Token(bool authoring=false)
        {
            if (!Flag()) return null;
            var raw = Bytes(36); foreach(byte value in raw)if(value>127)throw new InvalidDataException("LAB_MUTABLE_TOKEN");
            if (!EntityId.TryParse(Encoding.ASCII.GetString(raw), out var id)) throw new InvalidDataException("LAB_MUTABLE_TOKEN");
            int index = checked((int)UInt()); uint generation = UInt(), collider = UInt(); var shape = (RigidGeometryKind)UInt();
            if (index < 0 || index>=EcsWorld.MaximumEntities || generation == 0 || collider == 0 || !authoring&&collider>=100 || shape is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)) throw new InvalidDataException("LAB_MUTABLE_TOKEN");
            return new(id, new(index, generation), collider, shape);
        }
        internal MutableJointHandle? JointToken()
        {if(!Flag())return null;uint id=UInt();ulong generation=ULong();if(id==0||generation==0)throw new InvalidDataException("LAB_MUTABLE_JOINT_TOKEN");return new(id,generation);}
    }
}
