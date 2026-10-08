using System.Buffers.Binary;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string CompoundHullContractId = "physics-flatcompound8-hull32-weightedcentral-tensor-childquery-contact-ccd-full-unilateral-normalrows32-canonicalvertices-v30";
    public bool ConvexHullProfileEnabled => _bodies.Any(b=>b.Geometry?.ContainsConvexHull==true);
    public bool CompoundHullProfileEnabled => _bodies.Any(b=>b.Geometry is {ShapeKind:RigidGeometryKind.Compound,ContainsConvexHull:true});
    // Geometry: 32 root bytes + 8*(96 child bytes + 4 vertex count + 32*24 vertex bytes).
    public const int MaximumCompoundHullGeometryBytes = 6976;
    public const int MaximumCompoundHullSnapshotBytes = MaximumShapeSnapshotBytes + 64*(MaximumCompoundHullGeometryBytes-800);
    public const int MaximumCompoundHullActivitySnapshotBytes = MaximumCompoundHullSnapshotBytes+2048;

    // Profile detection only. Callers still validate hashes, contracts, canonical
    // payload and complete ownership before accepting the nested world.
    private static bool IsCompoundHullSnapshot(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<8)return false;
        if(bytes[..8].SequenceEqual("PHYCVX30"u8))return true;
        if(bytes.Length<60||!bytes[..8].SequenceEqual("PHYACT03"u8)&&!bytes[..8].SequenceEqual("PHYCCD04"u8))return false;
        int length=BinaryPrimitives.ReadInt32LittleEndian(bytes[44..]);
        return length>=8&&length<=bytes.Length-52&&bytes.Slice(52,8).SequenceEqual("PHYCVX30"u8);
    }
}
