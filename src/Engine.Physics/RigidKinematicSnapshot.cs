using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const int MaximumKinematicSnapshotBytes=MaximumCollisionSnapshotBytes+64*36+64*60+128;
    private static byte[] KinematicFingerprint=>SHA256.HashData(Encoding.UTF8.GetBytes(KinematicContractId+"|"+Convert.ToHexString(CollisionFingerprint)));
    private byte[] SaveKinematics()
    {
        ValidateKinematicTargets(_pendingKinematicTargets);
        var nested=SaveWithoutKinematics();
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        w.Write("PHYKIN08"u8);w.Write(8u);w.Write(KinematicFingerprint);w.Write(_kinematicBodies.Length);w.Write(_pendingKinematicTargets.Length);w.Write(nested.Length);
        foreach(uint id in _kinematicBodies){w.Write(id);Write(w,_bodies[_indices[id]].State.Orientation);}
        foreach(var t in _pendingKinematicTargets){w.Write(t.BodyId);Write(w,t.Position);Write(w,t.Orientation);}
        w.Write(nested);w.Flush();var payload=stream.ToArray();
        if(payload.Length+32>MaximumKinematicSnapshotBytes)throw new RigidBodyException("KINEMATIC_SNAPSHOT_LENGTH");
        return [..payload,..SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadKinematics(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<124||bytes.Length>MaximumKinematicSnapshotBytes)throw new RigidBodyException("KINEMATIC_SNAPSHOT_LENGTH");
        if(!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new RigidBodyException("KINEMATIC_SNAPSHOT_HASH");
        var r=new DynamicsReader(bytes[..^32]);
        if(!r.Bytes(8).SequenceEqual("PHYKIN08"u8)||r.UInt()!=8||!r.Bytes(32).SequenceEqual(KinematicFingerprint))throw new RigidBodyException("KINEMATIC_SNAPSHOT_FORMAT");
        int count=r.Count(64),nt=r.Count(64),nl=r.Count(MaximumCollisionSnapshotBytes);
        if(count==0||r.Remaining!=36*count+60*nt+nl)throw new RigidBodyException("KINEMATIC_SNAPSHOT_LENGTH");
        var modes=new KinematicBodyMode[count];uint prior=0;
        for(int i=0;i<count;i++){uint id=r.UInt();if(id<=prior)throw new RigidBodyException("KINEMATIC_SNAPSHOT_ORDER");modes[i]=new(id,ReadQuaternion(ref r));prior=id;}
        var pending=new KinematicTarget[nt];prior=0;
        for(int i=0;i<nt;i++){uint id=r.UInt();if(id<=prior)throw new RigidBodyException("KINEMATIC_SNAPSHOT_ORDER");pending[i]=new(id,r.Vector(),ReadQuaternion(ref r));prior=id;}
        var world=LoadWithoutKinematics(r.Bytes(nl),modes);
        if(!world._kinematicBodies.SequenceEqual(modes.Select(m=>m.Id)))throw new RigidBodyException("KINEMATIC_SNAPSHOT_BODY");
        world.SetKinematicTargets(pending);
        if(!world.SaveKinematics().AsSpan().SequenceEqual(bytes))throw new RigidBodyException("KINEMATIC_SNAPSHOT_CANONICAL");
        return world;
    }
}
