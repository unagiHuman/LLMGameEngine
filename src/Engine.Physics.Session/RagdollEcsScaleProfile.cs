using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class RagdollEcsSession
{
    public const string LargeContractId = "ragdoll-sharedworld-explicit-test1024-4096-ecs2048-8192-fixedroots-protectedpose-atomicpair-limits-fullsave-v37";
    private const int LargeSnapshotHeaderBytes = 24;
    public const int MaximumLargeSnapshotBytes = RagdollPoseBridge.MaximumLargeSharedSnapshotBytes + 16 * 1024 * 1024 + 40 * 8192 + 112;
    private readonly bool _largeSharedWorldEnabled;
    private readonly SharedScaleLimits _scaleLimits;

    public bool LargeSharedWorldEnabled { get { Outside(); return _largeSharedWorldEnabled; } }
    public RigidWorldScaleProfile? ScaleProfile { get { Outside(); return _scaleLimits.PhysicsProfile; } }
    public EcsScaleProfile? EcsProfile { get { Outside(); return _world.ScaleProfile; } }
    public int RootCapacity { get { Outside(); return _scaleLimits.Roots; } }
    public int RagdollSnapshotByteCapacity { get { Outside(); return _scaleLimits.BridgeBytes; } }
    public int EcsSnapshotByteCapacity { get { Outside(); return _scaleLimits.EcsBytes; } }
    public int SnapshotByteCapacity { get { Outside(); return _scaleLimits.SnapshotBytes; } }

    private readonly record struct SharedScaleLimits(RigidWorldScaleProfile? PhysicsProfile,
        EcsScaleProfile? EcsProfile, int Roots, int BridgeBytes, int EcsBytes, int SnapshotBytes);

    private static SharedScaleLimits LimitsForBridge(RagdollPoseBridge bridge)
        => bridge.LargeSharedWorldEnabled ? LargeScaleLimits(bridge.ScaleProfile)
            : new(bridge.ScaleProfile, null, EcsWorld.MaximumEntities,
                RagdollPoseBridge.MaximumSnapshotBytes, EcsWorld.MaximumSnapshotBytes, MaximumSnapshotBytes);

    private static SharedScaleLimits LargeScaleLimits(RigidWorldScaleProfile? profile)
    {
        EcsScaleProfile ecsProfile = profile switch
        {
            RigidWorldScaleProfile.Test1024 => EcsScaleProfile.Test2048,
            RigidWorldScaleProfile.Test4096 => EcsScaleProfile.Test8192,
            _ => throw new EcsException("RAGDOLL_ECS_SCALE_PROFILE")
        };
        var ecs = EcsWorld.GetScaleLimits(ecsProfile);
        long total = checked(112L + 40L * ecs.EntityCapacity + RagdollPoseBridge.MaximumLargeSharedSnapshotBytes + ecs.SnapshotByteCapacity);
        return new(profile, ecsProfile, ecs.EntityCapacity, RagdollPoseBridge.MaximumLargeSharedSnapshotBytes,
            ecs.SnapshotByteCapacity, checked((int)total));
    }

    private void ValidateLargePairProfile(RagdollPoseBridge bridge, EcsWorld world)
    {
        // Do not apply these new matching rules to either accepted old codec,
        // including RAGECS01 with a small canonical ECSWRL02 child.
        if (_largeSharedWorldEnabled && (!bridge.LargeSharedWorldEnabled
            || bridge.ScaleProfile != _scaleLimits.PhysicsProfile || world.ScaleProfile != _scaleLimits.EcsProfile))
            throw new EcsException("RAGDOLL_ECS_SCALE_PROFILE");
    }

    private static void WriteLargeHeader(BinaryWriter writer, SharedScaleLimits limits)
    {
        writer.Write((uint)limits.PhysicsProfile!.Value); writer.Write((uint)limits.EcsProfile!.Value);
        writer.Write(limits.Roots); writer.Write(limits.BridgeBytes); writer.Write(limits.EcsBytes); writer.Write(limits.SnapshotBytes);
    }

    private static SharedScaleLimits ReadLargeHeader(ReadOnlySpan<byte> bytes)
    {
        var limits = LargeScaleLimits((RigidWorldScaleProfile)BinaryPrimitives.ReadUInt32LittleEndian(bytes[44..]));
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[48..]) != (uint)limits.EcsProfile!.Value)
            throw new EcsException("RAGDOLL_ECS_SCALE_PROFILE");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[52..]) != limits.Roots
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[56..]) != limits.BridgeBytes
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[60..]) != limits.EcsBytes
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[64..]) != limits.SnapshotBytes)
            throw new EcsException("RAGDOLL_ECS_SCALE_LIMITS");
        return limits;
    }

    private static readonly byte[] LargeFingerprintBase = SHA256.HashData(Encoding.UTF8.GetBytes(
        LargeContractId + "|" + EcsWorld.ScaleContractId + "|" + RagdollPoseBridge.LargeSharedWorldContractId));
    private static byte[] LargeFingerprint(SharedScaleLimits limits)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(LargeFingerprintBase); WriteLargeHeader(writer, limits); writer.Flush();
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }

    private static RagdollEcsSession LoadLarge(ReadOnlySpan<byte> bytes)
    {
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 37) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_FORMAT");
        var limits = ReadLargeHeader(bytes);
        if (!bytes.Slice(12, 32).SequenceEqual(LargeFingerprint(limits))) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_FORMAT");
        int roots = ReadCount(bytes[68..], limits.Roots), ragdollLength = ReadCount(bytes[72..], limits.BridgeBytes),
            ecsLength = ReadCount(bytes[76..], limits.EcsBytes);
        long required = checked(112L + 40L * roots + ragdollLength + ecsLength);
        if (roots == 0 || required != bytes.Length || required > limits.SnapshotBytes)
            throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        var bindings = new PhysicsEntityBinding[roots]; int offset = 80;
        for (int i = 0; i < bindings.Length; i++, offset += 40)
        {
            string id = Encoding.ASCII.GetString(bytes.Slice(offset, 36));
            if (!EntityId.TryParse(id, out var entity)) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_ENTITY");
            bindings[i] = new(entity, BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 36, 4)));
        }
        var bridge = RagdollPoseBridge.Load(bytes.Slice(offset, ragdollLength)); offset += ragdollLength;
        var world = EcsWorld.Load(bytes.Slice(offset, ecsLength));
        if (!bridge.LargeSharedWorldEnabled || bridge.ScaleProfile != limits.PhysicsProfile || world.ScaleProfile != limits.EcsProfile)
            throw new EcsException("RAGDOLL_ECS_SCALE_PROFILE");
        var session = new RagdollEcsSession(bridge, world, bindings, []);
        session.ValidatePair(bridge, world);
        var snapshot = session.Encode(bridge, world);
        if (!snapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_CANONICAL");
        session._snapshot = snapshot; session._snapshotLength = snapshot.Length;
        session._pairDefinitions = session.PrepareDefinitions(bridge);
        return session;
    }
}
