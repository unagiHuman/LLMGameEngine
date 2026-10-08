using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class EditableControllerSession
{
    public const int MaximumSnapshotBytes=MutableRigidSession.MaximumSnapshotBytes+4096;
    private static readonly UTF8Encoding Utf8=new(false,true);
    private static byte[] Fingerprint=>SHA256.HashData(Utf8.GetBytes(ContractId+"|"+SupportContractId+"|"
        +MutableRigidSession.EditableControllerContractId+"|"+DynamicCapsuleControllerWorld.ContractId+"|"
        +JointCapsuleControllerWorld.ContractId+"|"+JointCapsuleControllerWorld.ExecutionContractId+"|"
        +RigidDynamicsWorld.StabilizationV19ContractId+"|"+EcsWorld.ContractId));
    public byte[] Save(){Outside();return _acceptedSnapshot.ToArray();}
    private byte[] EncodeSnapshot()
    {
        byte[] nested=_session.Save();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Utf8,true);
        writer.Write("MUTEDT22"u8);writer.Write(22u);writer.Write(Fingerprint);writer.Write(_lineage);
        writer.Write((int)Profile);writer.Write(StabilizationV19Enabled);writer.Write(ActorId);writer.Write(SkinRaw);
        WriteEntity(writer,ControllerEntity);WriteHandle(writer,_controllerHandle);
        writer.Write(_groundId);WriteVector(writer,_groundNormal);WriteVector(writer,_displacement);
        writer.Write(_input is not null);if(_input is {} input){WriteVector(writer,input.Translation);writer.Write(input.Jump);}
        WriteEntity(writer,_ground.Entity);WriteHandle(writer,_ground.Handle);writer.Write(_ground.ColliderId);writer.Write((uint)_ground.Kind);
        writer.Write(Convert.FromHexString(_ground.DefinitionSha256));writer.Write(nested.Length);writer.Write(nested);writer.Flush();
        byte[] payload=stream.ToArray();if(payload.Length+32>MaximumSnapshotBytes)throw new EcsException("EDITCTL_SNAPSHOT_SIZE");
        return [..payload,..SHA256.HashData(payload)];
    }
    public static EditableControllerSession Load(byte[] bytes){ArgumentNullException.ThrowIfNull(bytes);return Load(bytes.AsSpan());}
    public static EditableControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<309||bytes.Length>MaximumSnapshotBytes)throw new EcsException("EDITCTL_SNAPSHOT_SIZE");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..]))throw new EcsException("EDITCTL_SNAPSHOT_HASH");
        var reader=new EditableReader(bytes[..^32]);
        if(!reader.Bytes(8).SequenceEqual("MUTEDT22"u8)||reader.UInt()!=22||!reader.Bytes(32).SequenceEqual(Fingerprint))throw new EcsException("EDITCTL_SNAPSHOT_FORMAT");
        byte[] lineage=reader.Bytes(32).ToArray();var profile=(EditableControllerProfile)reader.UInt();bool stabilized=reader.Flag();
        uint actorId=reader.UInt();long skinRaw=reader.Raw();var entity=reader.Entity();var handle=reader.Handle();
        uint groundId=reader.UInt();var normal=reader.Vector();var displacement=reader.Vector();
        CapsuleControllerInput? input=reader.Flag()?new(reader.Vector(),reader.Flag()):null;
        var support=new EditableControllerSupport(reader.Entity(),reader.Handle(),reader.UInt(),(PhysicsEntityColliderKind)reader.UInt(),Convert.ToHexStringLower(reader.Bytes(32)));
        int length=reader.Count(MutableRigidSession.MaximumSnapshotBytes);
        if(reader.Remaining!=length)throw new EcsException("EDITCTL_SNAPSHOT_LENGTH");
        var nested=reader.Bytes(length);
        if(nested.Length<12||!nested[..8].SequenceEqual("RIGSES22"u8)||BinaryPrimitives.ReadUInt32LittleEndian(nested[8..])!=22)throw new EcsException("EDITCTL_SESSION_PROFILE");
        var result=new EditableControllerSession(MutableRigidSession.Load(nested),profile,stabilized,actorId,skinRaw,
            entity,handle,groundId,normal,displacement,input,support,lineage);
        if(!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes))throw new EcsException("EDITCTL_SNAPSHOT_CANONICAL");
        return result;
    }
    public EditableControllerSession Fork(){Outside();return Load(_acceptedSnapshot);}
    public void Restore(byte[] bytes){ArgumentNullException.ThrowIfNull(bytes);Restore(bytes.AsSpan());}
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();_busy=true;
        try
        {
            var candidate=Load(bytes);
            if(Profile!=candidate.Profile||StabilizationV19Enabled!=candidate.StabilizationV19Enabled||ActorId!=candidate.ActorId
                ||SkinRaw!=candidate.SkinRaw||ControllerEntity!=candidate.ControllerEntity||_controllerHandle!=candidate._controllerHandle
                ||!_lineage.AsSpan().SequenceEqual(candidate._lineage))throw new EcsException("EDITCTL_RESTORE_PROFILE");
            var session=MutableRigidSession.Load(_session.Save());session.Restore(candidate._session.Save());
            Commit(new(session,Profile,StabilizationV19Enabled,ActorId,SkinRaw,ControllerEntity,_controllerHandle,
                candidate._groundId,candidate._groundNormal,candidate._displacement,candidate._input,candidate._ground,_lineage));
        }
        finally{_busy=false;}
    }
    private static void WriteEntity(BinaryWriter writer,EntityId entity)=>writer.Write(Encoding.ASCII.GetBytes(entity.ToString()));
    private static void WriteHandle(BinaryWriter writer,EcsEntityHandle handle){writer.Write(handle.Index);writer.Write(handle.Generation);}
    private static void WriteVector(BinaryWriter writer,PhysicsVector3 value){writer.Write(value.XRaw);writer.Write(value.YRaw);writer.Write(value.ZRaw);}
    private ref struct EditableReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining=bytes;
        internal readonly int Remaining=>remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if(count<0||count>remaining.Length)throw new EcsException("EDITCTL_SNAPSHOT_LENGTH");
            var result=remaining[..count];remaining=remaining[count..];return result;
        }
        internal uint UInt()=>BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw()=>BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum){uint value=UInt();if(value>maximum)throw new EcsException("EDITCTL_SNAPSHOT_LENGTH");return (int)value;}
        internal bool Flag()=>Bytes(1)[0] switch{0=>false,1=>true,_=>throw new EcsException("EDITCTL_SNAPSHOT_FLAG")};
        internal PhysicsVector3 Vector()=>new(Raw(),Raw(),Raw());
        internal EntityId Entity()=>EntityId.Parse(Utf8.GetString(Bytes(36)));
        internal EcsEntityHandle Handle()=>new(Count(EcsWorld.MaximumEntities-1),UInt());
    }
}
