using System.Security.Cryptography;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableRigidScaleLimits(int EntityCapacity, int PendingCapacity,
    int PendingPayloadByteCapacity, int SnapshotByteCapacity);

public sealed partial class MutableRigidSession
{
    public const string LargeWorldScaleContractId = "rigid-ecs-test1024-4096-entities2048-8192-fifo1024-4096-pending4m-8m-session32m-48m-limits-fullsave-v37";
    private readonly MutableRigidScaleLimits _scaleLimits;
    public bool LargeScaleProfileEnabled => _physics.LargeScaleProfileEnabled;
    public int EntityCapacity => _scaleLimits.EntityCapacity;
    public int PendingCapacity => _scaleLimits.PendingCapacity;
    public int PendingPayloadByteCapacity => _scaleLimits.PendingPayloadByteCapacity;
    public int SnapshotByteCapacity => _scaleLimits.SnapshotByteCapacity;

    public static MutableRigidScaleLimits GetScaleLimits(RigidWorldScaleProfile? profile) => profile switch
    {
        null or RigidWorldScaleProfile.Test256 => new(EcsWorld.MaximumEntities, MaximumPendingCommands, MaximumSnapshotBytes, MaximumSnapshotBytes),
        RigidWorldScaleProfile.Test1024 => new(2048, 1024, 4 * 1024 * 1024, 32 * 1024 * 1024),
        RigidWorldScaleProfile.Test4096 => new(8192, 4096, 8 * 1024 * 1024, 48 * 1024 * 1024),
        _ => throw new EcsException("MUTABLE_SCALE_PROFILE")
    };

    private static EcsScaleProfile? EcsProfileFor(RigidWorldScaleProfile? profile) => profile switch
    {
        null or RigidWorldScaleProfile.Test256 => null,
        RigidWorldScaleProfile.Test1024 => EcsScaleProfile.Test2048,
        RigidWorldScaleProfile.Test4096 => EcsScaleProfile.Test8192,
        _ => throw new EcsException("MUTABLE_SCALE_PROFILE")
    };

    private static byte[] LargeScaleFingerprint(RigidWorldScaleProfile profile)
    {
        var limits = GetScaleLimits(profile);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(ScaleFingerprint);
        WriteString(writer, LargeWorldScaleContractId + "|" + RigidDynamicsWorld.LargeWorldScaleContractId + "|" + EcsWorld.ScaleContractId);
        writer.Write((uint)profile); WriteScaleLimits(writer, limits); writer.Flush();
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }
    private static void WriteScaleLimits(BinaryWriter writer, MutableRigidScaleLimits limits)
    {
        writer.Write(limits.EntityCapacity); writer.Write(limits.PendingCapacity);
        writer.Write(limits.PendingPayloadByteCapacity); writer.Write(limits.SnapshotByteCapacity);
    }

    private long PendingPayloadLength(Command[] pending)
    {
        using var stream = new SnapshotCountingStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        foreach (var command in pending) WritePendingCommand(writer, command);
        writer.Flush(); return stream.Length;
    }
    private long PendingCommandLength(Command command)
    {
        using var stream = new SnapshotCountingStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        WritePendingCommand(writer, command); writer.Flush(); return stream.Length;
    }
    private void CheckPendingPayloadLength(long length)
    {
        if (LargeScaleProfileEnabled && length > PendingPayloadByteCapacity)
            throw new EcsException("MUTABLE_PENDING_PAYLOAD_SIZE");
    }
}
