using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class CoupledControllerSession
{
    public const int MaximumSnapshotBytes=MutableRigidSession.MaximumSnapshotBytes+64*1024;
    private static readonly UTF8Encoding Utf8=new(false,true);
    private static byte[] Fingerprint=>SHA256.HashData(Utf8.GetBytes(ContractId+"|"+CoupledCapsuleControllers.ContractId+"|"+MutableRigidSession.EditableControllerContractId));
    private static byte[] MaterialFingerprint=>SHA256.HashData([..Fingerprint,..Utf8.GetBytes(MaterialContractId+"|"+MutableRigidSession.MaterialContractId+"|"+RigidDynamicsWorld.MaterialContractId)]);
    private static byte[] JointTypesFingerprint=>SHA256.HashData([..MaterialFingerprint,..Utf8.GetBytes(JointTypesContractId+"|"+MutableRigidSession.JointTypesContractId+"|"+RigidDynamicsWorld.JointTypesContractId)]);
    private static byte[] ConvexHullFingerprint=>SHA256.HashData([..JointTypesFingerprint,..Utf8.GetBytes(ConvexHullContractId+"|"+CoupledCapsuleControllers.ConvexHullContractId+"|"+RigidDynamicsWorld.CompoundHullContractId)]);
    private byte[] InitialLineage()
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Utf8,true);w.Write(_session.Save());
        foreach(var a in _controllers){WriteSettings(w,a.Settings);WriteEntity(w,a.Entity);WriteHandle(w,a.Handle);}w.Flush();return SHA256.HashData(stream.ToArray());
    }
    public byte[] Save(){Outside();return _acceptedSnapshot.ToArray();}
    public CoupledControllerSession Fork(){Outside();return new(this);}
    private byte[] EncodeSnapshot()
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Utf8,true);
        w.Write(ConvexHullEnabled?"CPLSES30"u8:JointTypesEnabled?"CPLSES28"u8:MaterialsEnabled?"CPLSES27"u8:"CPLSES26"u8);w.Write(ConvexHullEnabled?30u:JointTypesEnabled?28u:MaterialsEnabled?27u:26u);w.Write(ConvexHullEnabled?ConvexHullFingerprint:JointTypesEnabled?JointTypesFingerprint:MaterialsEnabled?MaterialFingerprint:Fingerprint);w.Write(_lineage);if(ConvexHullEnabled){w.Write(MaterialsEnabled);w.Write(JointTypesEnabled);}else if(JointTypesEnabled)w.Write(MaterialsEnabled);w.Write(_controllers.Length);
        foreach(var a in _controllers)
        {WriteEntity(w,a.Entity);WriteHandle(w,a.Handle);WriteSettings(w,a.Settings);WriteState(w,a.State);w.Write(a.PendingInput is not null);if(a.PendingInput is {} input){WriteVector(w,input.Translation);w.Write(input.Jump);}}
        w.Write(_motions.Length);foreach(var m in _motions)
        {WriteEntity(w,m.Entity);WriteHandle(w,m.Handle);w.Write(m.ColliderId);w.Write(m.StartTick);w.Write(m.DurationTicks);WriteVector(w,m.StartPosition);WriteVector(w,m.TargetPosition);WriteQuaternion(w,m.Orientation);WriteVector(w,m.AngularVelocity);}
        w.Write(_targets.Length);foreach(var t in _targets){WriteEntity(w,t.Entity);WriteHandle(w,t.Handle);WriteVector(w,t.Position);WriteQuaternion(w,t.Orientation);}
        w.Write(_impulses.Length);foreach(var i in _impulses){WriteEntity(w,i.Entity);WriteHandle(w,i.Handle);WriteVector(w,i.Impulse);WriteVector(w,i.WorldOffset);}
        var nested=_session.Save();w.Write(nested.Length);w.Write(nested);w.Flush();var payload=stream.ToArray();
        if(payload.Length+32>MaximumSnapshotBytes)throw new EcsException("CPLCTL_SNAPSHOT_SIZE");return [..payload,..SHA256.HashData(payload)];
    }
    public static CoupledControllerSession Load(byte[] bytes){ArgumentNullException.ThrowIfNull(bytes);return Load(bytes.AsSpan());}
    public static CoupledControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <500 or >MaximumSnapshotBytes)throw new EcsException("CPLCTL_SNAPSHOT_SIZE");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..]))throw new EcsException("CPLCTL_SNAPSHOT_HASH");
        var r=new CoupledReader(bytes[..^32]);var magic=r.Bytes(8);bool convexHull=magic.SequenceEqual("CPLSES30"u8);bool jointTypes=magic.SequenceEqual("CPLSES28"u8);bool materials=magic.SequenceEqual("CPLSES27"u8);
        if(!convexHull&&!jointTypes&&!materials&&!magic.SequenceEqual("CPLSES26"u8)||r.UInt()!=(convexHull?30u:jointTypes?28u:materials?27u:26u)||!r.Bytes(32).SequenceEqual(convexHull?ConvexHullFingerprint:jointTypes?JointTypesFingerprint:materials?MaterialFingerprint:Fingerprint))throw new EcsException("CPLCTL_SNAPSHOT_FORMAT");
        var lineage=r.Bytes(32).ToArray();if(convexHull){materials=r.Flag();jointTypes=r.Flag();}else if(jointTypes)materials=r.Flag();var actors=new CoupledControllerActorState[r.Count(64)];
        for(int i=0;i<actors.Length;i++)
        {var entity=r.Entity();var handle=r.Handle();var settings=r.Settings();var state=r.State();CapsuleControllerInput? input=r.Flag()?new(r.Vector(),r.Flag()):null;actors[i]=new(entity,handle,settings,state,input);}
        var motions=new CoupledPlatformMotion[r.Count(64)];
        for(int i=0;i<motions.Length;i++)motions[i]=new(r.Entity(),r.Handle(),r.UInt(),r.Raw(),r.Count(MaximumMotionDurationTicks),r.Vector(),r.Vector(),r.Quaternion(),r.Vector());
        var targets=new MutableControllerKinematicTarget[r.Count(64)];for(int i=0;i<targets.Length;i++)targets[i]=new(r.Entity(),r.Handle(),r.Vector(),r.Quaternion());
        var impulses=new CoupledBodyImpulse[r.Count(64)];for(int i=0;i<impulses.Length;i++)impulses[i]=new(r.Entity(),r.Handle(),r.Vector(),r.Vector());
        int length=r.Count(MutableRigidSession.MaximumSnapshotBytes);if(r.Remaining!=length)throw new EcsException("CPLCTL_SNAPSHOT_LENGTH");
        var session=MutableRigidSession.Load(r.Bytes(length));
        if(jointTypes!=session.JointTypesEnabled)throw new EcsException("CPLCTL_JOINT_TYPES_PROFILE");
        if(materials!=session.MaterialsEnabled)throw new EcsException("CPLCTL_MATERIAL_PROFILE");
        var result=new CoupledControllerSession(session,actors,motions,targets,impulses,lineage,convexHull);
        if(!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes))throw new EcsException("CPLCTL_SNAPSHOT_CANONICAL");return result;
    }
    public void Restore(byte[] bytes){ArgumentNullException.ThrowIfNull(bytes);Restore(bytes.AsSpan());}
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();_busy=true;
        try
        {
            var decoded=Load(bytes);
            // Explicit restoration can replay the first successful Hull edit or
            // reset to its primitive checkpoint. Ordinary edits keep the bit sticky.
            if(JointTypesEnabled!=decoded.JointTypesEnabled||MaterialsEnabled!=decoded.MaterialsEnabled||!_lineage.AsSpan().SequenceEqual(decoded._lineage)||!_controllers.Select(a=>(a.Entity,a.Handle,a.Settings)).SequenceEqual(decoded._controllers.Select(a=>(a.Entity,a.Handle,a.Settings))))throw new EcsException("CPLCTL_RESTORE_PROFILE");
            var session=MutableRigidSession.Load(_session.Save());session.Restore(decoded._session.Save());
            Commit(new(session,decoded._controllers,decoded._motions,decoded._targets,decoded._impulses,_lineage,decoded.ConvexHullEnabled));
        }
        finally{_busy=false;}
    }
    private static void WriteSettings(BinaryWriter w, CapsuleControllerSettings s)
    { w.Write(s.BodyId); w.Write(s.GravityRaw); w.Write(s.SkinRaw); w.Write(s.StepHeightRaw); w.Write(s.GroundSnapRaw); w.Write(s.MinimumGroundNormalYRaw); w.Write(s.MaximumFallSpeedRaw); w.Write(s.JumpSpeedRaw); }
    private static void WriteState(BinaryWriter w, CapsuleControllerState s)
    {
        w.Write(s.Grounded); w.Write(s.GroundId); WriteVector(w, s.GroundNormal); w.Write(s.VerticalSpeedRaw); w.Write(s.Stepped); WriteVector(w, s.Carry); WriteVector(w, s.Displacement);
        w.Write(s.StepProgress is not null); if (s.StepProgress is {} p) { WriteVector(w, p.Origin); WriteVector(w, p.Target); w.Write(p.TargetId); w.Write(p.StartedTick); WriteVector(w, p.Direction); }
    }
    private static void WriteEntity(BinaryWriter w, EntityId e) => w.Write(Encoding.ASCII.GetBytes(e.ToString()));
    private static void WriteHandle(BinaryWriter w, EcsEntityHandle h) { w.Write(h.Index); w.Write(h.Generation); }
    private static void WriteVector(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private static void WriteQuaternion(BinaryWriter w, PhysicsQuaternion q) { w.Write(q.XRaw); w.Write(q.YRaw); w.Write(q.ZRaw); w.Write(q.WRaw); }
    private ref struct CoupledReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        internal readonly int Remaining => remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count) { if (count < 0 || count > remaining.Length) throw new EcsException("CPLCTL_SNAPSHOT_LENGTH"); var result = remaining[..count]; remaining = remaining[count..]; return result; }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint value = UInt(); if (value > maximum) throw new EcsException("CPLCTL_SNAPSHOT_COUNT"); return (int)value; }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new EcsException("CPLCTL_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal PhysicsQuaternion Quaternion() => new(Raw(), Raw(), Raw(), Raw());
        internal EcsEntityHandle Handle() => new(Count(EcsWorld.MaximumEntities - 1), UInt());
        internal EntityId Entity() { string text = Encoding.ASCII.GetString(Bytes(36)); if (!EntityId.TryParse(text, out var e) || !e.IsValid || e.ToString() != text) throw new EcsException("CPLCTL_SNAPSHOT_ENTITY"); return e; }
        internal CapsuleControllerSettings Settings() => new(UInt(), Raw(), Raw(), Raw(), Raw(), Raw(), Raw(), Raw());
        internal CapsuleControllerState State()
        {
            var state = new CapsuleControllerState(Flag(), UInt(), Vector(), Raw(), Flag(), Vector(), Vector());
            if (Flag()) state = state with { StepProgress = new CapsuleControllerStepProgress(Vector(), Vector(), UInt(), Raw(), Vector()) }; return state;
        }
    }
}
