using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class EcsPhysicsSession
{
    private static byte[] Fingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + EcsWorld.ContractId + "|" + PhysicsSession.ContractId));
    public byte[] Save() { Outside(); Validate(_world, _physics); return SaveCandidate(_world, _physics); }
    private static byte[] SaveCandidate(EcsWorld world, PhysicsSession physics)
    {
        var ecs = world.Save(); var body = physics.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("ECSPHY11"u8); writer.Write(11u); writer.Write(Fingerprint); writer.Write(ecs.Length); writer.Write(body.Length); writer.Write(ecs); writer.Write(body);
        writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new EcsException("ECS_PHYSICS_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static EcsPhysicsSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static EcsPhysicsSession Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 84 || bytes.Length > MaximumSnapshotBytes) throw new EcsException("ECS_PHYSICS_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new EcsException("ECS_PHYSICS_SNAPSHOT_HASH");
        if (!bytes[..8].SequenceEqual("ECSPHY11"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 11
            || !bytes.Slice(12, 32).SequenceEqual(Fingerprint)) throw new EcsException("ECS_PHYSICS_SNAPSHOT_FORMAT");
        uint ecsLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[44..]), physicsLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[48..]);
        if (ecsLength == 0 || physicsLength == 0 || ecsLength > EcsWorld.MaximumSnapshotBytes || physicsLength > PhysicsSession.MaximumSnapshotBytes
            || (long)ecsLength + physicsLength != bytes.Length - 84) throw new EcsException("ECS_PHYSICS_SNAPSHOT_LENGTH");
        var ecs = bytes.Slice(52, (int)ecsLength); var physics = bytes.Slice(52 + (int)ecsLength, (int)physicsLength);
        if (ecs.Length < 8 || physics.Length < 8 || !ecs[..8].SequenceEqual("ECSWRL01"u8) || !physics[..8].SequenceEqual("PHYSES10"u8)) throw new EcsException("ECS_PHYSICS_SNAPSHOT_NESTED");
        var session = new EcsPhysicsSession(EcsWorld.Load(ecs), PhysicsSession.Load(physics));
        if (!session.Save().AsSpan().SequenceEqual(bytes)) throw new EcsException("ECS_PHYSICS_SNAPSHOT_CANONICAL");
        return session;
    }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); var candidate = Load(bytes);
        var ecs = EcsWorld.Load(_world.Save()); ecs.Restore(candidate._world.Save());
        var physics = PhysicsSession.Load(_physics.Save()); physics.Restore(candidate._physics.Save());
        Validate(ecs, physics); _ = SaveCandidate(ecs, physics);
        _world = ecs; _physics = physics;
    }
}
