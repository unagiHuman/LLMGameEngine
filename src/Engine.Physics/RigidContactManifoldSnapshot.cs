using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string ContactManifoldCcdContractId = "physics-ccd-certified-primitiveface-satinitial-projectedrest-band4096-basis32-fullnormal-pospath4096-v13";
    private static byte[] ContactManifoldFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContactManifoldCcdContractId + "|" + JointCcdContractId));
    public RigidDynamicsWorld WithContactManifoldCcd()
    {
        var candidate = Load(Save()); candidate.ContactManifoldCcdProfile = true;
        return Load(candidate.Save());
    }
    private byte[] SaveContactManifoldCcd()
    {
        var nested = SaveLegacyProfile();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYPAT13"u8); writer.Write(13u); writer.Write(ContactManifoldFingerprint);
        writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray(); return [.. payload, .. SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadContactManifoldCcd(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 80 || bytes.Length > MaximumKinematicSnapshotBytes + 80) throw new RigidBodyException("CCD_MANIFOLD_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("CCD_MANIFOLD_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYPAT13"u8) || reader.UInt() != 13 || !reader.Bytes(32).SequenceEqual(ContactManifoldFingerprint)) throw new RigidBodyException("CCD_MANIFOLD_SNAPSHOT_FORMAT");
        var nested = reader.Bytes(reader.Count(MaximumKinematicSnapshotBytes));
        if (nested.Length >= 8 && nested[..8].SequenceEqual("PHYSCL31"u8)) throw new RigidBodyException("WORLD_SCALE_LEGACY_NESTED");
        if (reader.Remaining != 0 || nested.Length >= 8 && (nested[..8].SequenceEqual("PHYPAT13"u8) || nested[..8].SequenceEqual("PHYSTB19"u8))) throw new RigidBodyException("CCD_MANIFOLD_SNAPSHOT_NESTED");
        var world = Load(nested);
        if (!world.SaveLegacyProfile().AsSpan().SequenceEqual(nested)) throw new RigidBodyException("CCD_MANIFOLD_SNAPSHOT_CANONICAL");
        world.ContactManifoldCcdProfile = true; return world;
    }
}
