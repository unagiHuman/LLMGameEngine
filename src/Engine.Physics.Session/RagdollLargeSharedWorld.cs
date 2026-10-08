using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics.Session;

public sealed partial class RagdollPoseBridge
{
    public const string LargeSharedWorldContractId = "ragdoll-sharedworld-explicit-test1024-4096-bones32-physics16m-plus80-bridge32m-plus64k-limits-fullsave-v37";
    public const int MaximumLargeSharedPhysicsSnapshotBytes = RigidDynamicsWorld.MaximumLargeScaleSnapshotBytes + 80;
    public const int MaximumLargeSharedSnapshotBytes = 32 * 1024 * 1024 + 64 * 1024;
    private const int LargeSharedSnapshotHeaderBytes = 20;
    private readonly bool _largeSharedWorldEnabled;

    public bool LargeSharedWorldEnabled => _largeSharedWorldEnabled;
    public RigidWorldScaleProfile? ScaleProfile => _prototype.ScaleProfile;
    public int BodyCapacity => _prototype.BodyCapacity;
    public int BoneCapacity => MaximumBones;
    public int PhysicsSnapshotByteCapacity => _largeSharedWorldEnabled ? MaximumLargeSharedPhysicsSnapshotBytes : MaximumSnapshotBytes;
    public int SnapshotByteCapacity => _largeSharedWorldEnabled ? MaximumLargeSharedSnapshotBytes : MaximumSnapshotBytes;

    /// <summary>Explicit larger shared-world ownership and codec. Requires Test1024 or Test4096.
    /// Existing CreateSharedWorld retains its original codec and byte limits.</summary>
    public static RagdollPoseBridge CreateLargeSharedWorld(RigidDynamicsWorld worldAtTickZero,
        IEnumerable<RagdollBoneBinding> bindings, uint instanceId = 1)
        => new(worldAtTickZero, bindings, instanceId, true, true);

    private static int LargeSharedBodyCapacity(RigidWorldScaleProfile? profile) => profile switch
    {
        RigidWorldScaleProfile.Test1024 => 1024,
        RigidWorldScaleProfile.Test4096 => 4096,
        _ => throw new RigidBodyException("RAGDOLL_SCALE_PROFILE")
    };

    private static void WriteLargeSharedHeader(BinaryWriter writer, RigidWorldScaleProfile profile)
    {
        writer.Write((uint)profile); writer.Write(LargeSharedBodyCapacity(profile)); writer.Write(MaximumBones);
        writer.Write(MaximumLargeSharedPhysicsSnapshotBytes); writer.Write(MaximumLargeSharedSnapshotBytes);
    }

    private static RigidWorldScaleProfile ReadLargeSharedHeader(ref RagdollSnapshotReader reader)
    {
        var profile = (RigidWorldScaleProfile)reader.UInt(); int bodies = LargeSharedBodyCapacity(profile);
        if (reader.UInt() != bodies || reader.UInt() != MaximumBones
            || reader.UInt() != MaximumLargeSharedPhysicsSnapshotBytes || reader.UInt() != MaximumLargeSharedSnapshotBytes)
            throw new RigidBodyException("RAGDOLL_SCALE_LIMITS");
        return profile;
    }

    private static readonly byte[] LargeSharedFingerprintBase = SHA256.HashData(Encoding.UTF8.GetBytes(
        LargeSharedWorldContractId + "|" + PhysicsQuaternion.ContractId + "|" + PhysicsMath.ContractId + "|" + Engine.Core.Numerics.Prototypes.Fix64.ContractId));
    private static byte[] LargeSharedFingerprint(RigidWorldScaleProfile profile)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(LargeSharedFingerprintBase); WriteLargeSharedHeader(writer, profile); writer.Flush();
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }
}
