using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    private int ValidateSnapshotSizeCandidate(EcsWorld ecs, RigidDynamicsWorld physics, Command[] pending,
        Dictionary<uint, ulong>? jointLifetimes = null, ulong? nextJointGeneration = null)
    {
        var lifetimes = jointLifetimes ?? _jointLifetimes; ulong next = nextJointGeneration ?? _nextJointGeneration;
        ValidateSnapshotMetadata(ecs, physics, pending, lifetimes, next);
        int ecsLength = ecs.SnapshotLengthAcceptedForOwner(); int physicsLength = physics.MeasureSnapshotLength();
        using var stream = new SnapshotCountingStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        // The exact same outer writer encodes metadata and every pending payload.
        // Children already passed their own complete checks and exact size caps.
        WriteSnapshotPayload(writer, physics, pending, ecsLength, physicsLength,
            _ => { stream.Advance(ecsLength); stream.Advance(physicsLength); }, lifetimes, next);
        writer.Flush(); long length = stream.Length + 32;
        if (length > MaximumSnapshotBytes) throw new EcsException("MUTABLE_SNAPSHOT_SIZE");
        return checked((int)length);
    }
}
