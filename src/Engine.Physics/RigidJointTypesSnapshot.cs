using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const int MaximumJointTypesSnapshotBytes = MaximumMaterialSnapshotBytes + MaximumJoints*JointDefinitionCodec.MaximumBytes + MaximumJoints*164 + 4096;
    private static byte[] JointTypesFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(JointTypesContractId));
    private static JointDefinition JointTransportDefinition(JointDefinition d) => RigidJointSolver.AdvancedKind(d.Kind)
        ? new(d.Id,JointKind.BallSocket,d.BodyA,d.BodyB,d.LocalAnchorA,d.LocalAnchorB,default,default,default,default) : d;
    private byte[] SaveJointTypes()
    {
        ValidateState(_bodies,_cache,_jointStates);ValidateActivity(_bodies,_sleepStates,Tick);ValidateTriggerState();
        // A non-stepped legacy surrogate preserves endpoints, connected-pair
        // exclusions and sleep island membership. Genuine definitions and all
        // warm rows belong exclusively to this outer profile.
        var inner=new RigidDynamicsWorld(this){_jointTypesProfileEnabled=false};
        for(int i=0;i<inner._joints.Length;i++){inner._joints[i]=JointTransportDefinition(_joints[i]);inner._jointStates[i]=new(_joints[i].Id,default,default,0,0);}
        var nested=inner.Save();using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        w.Write("PHYJNT28"u8);w.Write(28u);w.Write(JointTypesFingerprint);w.Write(_joints.Length);w.Write(nested.Length);
        foreach(var d in _joints){var descriptor=JointDefinitionCodec.Save(d);w.Write(descriptor.Length);w.Write(descriptor);}
        foreach(var s in _jointStates)
        {
            w.Write(s.JointId);Write(w,s.LinearImpulse);Write(w,s.AlignmentImpulse);w.Write(s.LimitImpulseRaw);w.Write(s.MotorImpulseRaw);
            Write(w,s.Advanced.HardLinearImpulse);Write(w,s.Advanced.HardAngularImpulse);Write(w,s.Advanced.DriveLinearImpulse);Write(w,s.Advanced.DriveAngularImpulse);
        }
        w.Write(nested);w.Flush();var payload=stream.ToArray();if(payload.Length+32>MaximumJointTypesSnapshotBytes)throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_LENGTH");
        return [..payload,..SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadJointTypes(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<84||bytes.Length>MaximumJointTypesSnapshotBytes)throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_LENGTH");
        if(!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_HASH");
        var r=new DynamicsReader(bytes[..^32]);if(!r.Bytes(8).SequenceEqual("PHYJNT28"u8)||r.UInt()!=28||!r.Bytes(32).SequenceEqual(JointTypesFingerprint))throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_FORMAT");
        int count=r.Count(MaximumJoints),length=r.Count(MaximumMaterialSnapshotBytes);var definitions=new JointDefinition[count];var states=new JointState[count];uint previous=0;
        for(int i=0;i<count;i++){definitions[i]=JointDefinitionCodec.Load(r.Bytes(r.Count(JointDefinitionCodec.MaximumBytes)));if(definitions[i].Id<=previous)throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_ORDER");previous=definitions[i].Id;}
        for(int i=0;i<count;i++)states[i]=new(r.UInt(),r.Vector(),r.Vector(),r.Raw(),r.Raw()){Advanced=new(r.Vector(),r.Vector(),r.Vector(),r.Vector())};
        var nested=r.Bytes(length);if(r.Remaining!=0||nested.Length>=8&&nested[..8].SequenceEqual("PHYJNT28"u8))throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_NESTED");
        if(nested.Length>=8&&nested[..8].SequenceEqual("PHYSCL31"u8))throw new RigidBodyException("WORLD_SCALE_LEGACY_NESTED");
        var world=Load(nested);if(world._jointTypesProfileEnabled||!world.Save().AsSpan().SequenceEqual(nested)||world._joints.Length!=count)throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_CANONICAL");
        for(int i=0;i<count;i++)
        {
            if(world._joints[i]!=JointTransportDefinition(definitions[i])||world._jointStates[i]!=new JointState(definitions[i].Id,default,default,0,0))throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_TRANSPORT");
            world._joints[i]=definitions[i];
        }
        world._jointTypesProfileEnabled=true;world._jointStates=states;
        world.ValidateState(world._bodies,world._cache,states);world.ValidateActivity(world._bodies,world._sleepStates,world.Tick);world.ValidateTriggerState();
        if(!world.SaveJointTypes().AsSpan().SequenceEqual(bytes))throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_CANONICAL");return world;
    }
}
