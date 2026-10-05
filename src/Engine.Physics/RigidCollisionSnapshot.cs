using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const int MaximumCollisionSnapshotBytes = MaximumMeshSnapshotBytes + 96*13 + 2*4560*8 + 128;
    private static byte[] CollisionFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(CollisionContractId + "|" + QueryContractId + "|" + Convert.ToHexString(MeshFingerprint)));
    private void ValidateTriggerState()
    {
        var expected = Tick == 0 ? [] : FindTriggerPairs(_bodies);
        if (!_triggerPairs.SequenceEqual(expected)) throw new RigidBodyException("TRIGGER_SNAPSHOT_STATE");
    }
    private byte[] SaveCollision()
    {
        ValidateTriggerState();
        var nested = SaveWithoutCollision();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream,Encoding.UTF8,true);
        var filters = _collision!.Filters; var disabled = _collision.DisabledPairs;
        w.Write("PHYQRY07"u8); w.Write(7u); w.Write(CollisionFingerprint);
        w.Write(filters.Length); w.Write(disabled.Length); w.Write(_triggerPairs.Length); w.Write(nested.Length);
        foreach (var f in filters) { w.Write(f.Id); w.Write(f.Layer); w.Write(f.Mask); w.Write(f.IsTrigger?(byte)1:(byte)0); }
        foreach (var p in disabled) { w.Write(p.ColliderA); w.Write(p.ColliderB); }
        foreach (var p in _triggerPairs) { w.Write(p.ColliderA); w.Write(p.ColliderB); }
        w.Write(nested); w.Flush(); var payload = stream.ToArray();
        if (payload.Length+32 > MaximumCollisionSnapshotBytes) throw new RigidBodyException("FILTER_SNAPSHOT_LENGTH");
        return [..payload,..SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadCollision(ReadOnlySpan<byte> bytes,KinematicBodyMode[]? kinematics=null)
    {
        if (bytes.Length < 92 || bytes.Length > MaximumCollisionSnapshotBytes) throw new RigidBodyException("FILTER_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("FILTER_SNAPSHOT_HASH");
        var r = new DynamicsReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual("PHYQRY07"u8) || r.UInt()!=7 || !r.Bytes(32).SequenceEqual(CollisionFingerprint)) throw new RigidBodyException("FILTER_SNAPSHOT_FORMAT");
        int nf=r.Count(96),nd=r.Count(4560),np=r.Count(4560),nl=r.Count(MaximumMeshSnapshotBytes);
        if (r.Remaining != 13*nf+8*nd+8*np+nl) throw new RigidBodyException("FILTER_SNAPSHOT_LENGTH");
        var filters = new ColliderCollisionFilter[nf]; uint prior=0;
        for (int i=0;i<nf;i++)
        {
            var f = new ColliderCollisionFilter(r.UInt(),r.UInt(),r.UInt(),r.Flag());
            if (f.Id<=prior) throw new RigidBodyException("FILTER_SNAPSHOT_ORDER"); filters[i]=f;prior=f.Id;
        }
        var disabled = new DisabledCollisionPair[nd]; (uint,uint) previous=default;
        for (int i=0;i<nd;i++)
        {
            uint a=r.UInt(),b=r.UInt(); var key=(a,b);
            if (a==0 || a>=b || Comparer<(uint,uint)>.Default.Compare(key,previous)<=0) throw new RigidBodyException("FILTER_SNAPSHOT_ORDER");
            disabled[i]=new(a,b);previous=key;
        }
        var pairs = new TriggerPair[np];previous=default;
        for (int i=0;i<np;i++)
        {
            uint a=r.UInt(),b=r.UInt(); var key=(a,b);
            if (a==0 || a>=b || Comparer<(uint,uint)>.Default.Compare(key,previous)<=0) throw new RigidBodyException("FILTER_SNAPSHOT_ORDER");
            pairs[i]=new(a,b);previous=key;
        }
        var config = new RigidCollisionConfiguration(filters,disabled);
        var world = LoadWithoutCollision(r.Bytes(nl),config,kinematics);
        world._triggerPairs=pairs;world.ValidateTriggerState();
        if (!world.SaveCollision().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("FILTER_SNAPSHOT_CANONICAL");
        return world;
    }
}
