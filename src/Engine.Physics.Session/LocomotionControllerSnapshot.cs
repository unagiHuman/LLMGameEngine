using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class LocomotionControllerSession
{
    public const int MaximumSnapshotBytes = MutableControllerSession.MaximumSnapshotBytes + 16 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static byte[] Fingerprint => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + MutableControllerSession.ContractId
        + "|" + MutableControllerSession.DefinitionContractId + "|" + MutableRigidSession.AuthoringContractId
        + "|" + CapsuleControllerWorld.ContractId + "|" + CapsuleControllerWorld.TopologyContractId
        + "|" + RigidDynamicsWorld.KinematicContractId));

    private byte[] InitialLineage()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(Utf8.GetBytes(ContractId)); writer.Write(_session.Save()); writer.Flush();
        return SHA256.HashData(stream.ToArray());
    }

    public byte[] Save() { Outside(); return _acceptedSnapshot.ToArray(); }
    private byte[] EncodeSnapshot()
    {
        byte[] nested = _session.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("LOCSES23"u8); writer.Write(23u); writer.Write(Fingerprint); writer.Write(_lineage); writer.Write(_motions.Length);
        foreach (var motion in _motions)
        {
            writer.Write(Encoding.ASCII.GetBytes(motion.Entity.ToString())); writer.Write(motion.Handle.Index); writer.Write(motion.Handle.Generation);
            writer.Write(motion.ColliderId); writer.Write(motion.StartTick); writer.Write(motion.DurationTicks);
            WriteVector(writer, motion.StartPosition); WriteVector(writer, motion.TargetPosition); WriteQuaternion(writer, motion.Orientation);
        }
        writer.Write(nested.Length); writer.Write(nested); writer.Flush(); byte[] payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new EcsException("LOCCTL_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    public static LocomotionControllerSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static LocomotionControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 550 or > MaximumSnapshotBytes) throw new EcsException("LOCCTL_SNAPSHOT_SIZE");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new EcsException("LOCCTL_SNAPSHOT_HASH");
        var reader = new LocomotionReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("LOCSES23"u8) || reader.UInt() != 23 || !reader.Bytes(32).SequenceEqual(Fingerprint))
            throw new EcsException("LOCCTL_SNAPSHOT_FORMAT");
        byte[] lineage = reader.Bytes(32).ToArray();
        var motions = new LocomotionPlatformMotion[reader.Count(MaximumPlatformMotions)];
        for (int i = 0; i < motions.Length; i++)
            motions[i] = new(reader.Entity(), reader.Handle(), reader.UInt(), reader.Raw(), reader.Count(MaximumMotionDurationTicks),
                reader.Vector(), reader.Vector(), reader.Quaternion());
        int length = reader.Count(MutableControllerSession.MaximumSnapshotBytes);
        if (reader.Remaining != length) throw new EcsException("LOCCTL_SNAPSHOT_LENGTH");
        var nested = reader.Bytes(length);
        if (nested.Length < 12 || !nested[..8].SequenceEqual("MUTCTL15"u8) || BinaryPrimitives.ReadUInt32LittleEndian(nested[8..]) != 15)
            throw new EcsException("LOCCTL_SESSION_PROFILE");
        var result = new LocomotionControllerSession(MutableControllerSession.Load(nested), motions, lineage);
        if (!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("LOCCTL_SNAPSHOT_CANONICAL");
        return result;
    }

    public LocomotionControllerSession Fork() { Outside(); return new(this); }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var decoded = Load(bytes);
            if (!_lineage.AsSpan().SequenceEqual(decoded._lineage)) throw new EcsException("LOCCTL_RESTORE_PROFILE");
            var session = _session.Fork(); session.Restore(decoded._session.Save());
            Commit(new LocomotionControllerSession(session, decoded._motions, _lineage));
        }
        finally { _busy = false; }
    }

    private static void WriteVector(BinaryWriter writer, PhysicsVector3 value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void WriteQuaternion(BinaryWriter writer, PhysicsQuaternion value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); writer.Write(value.WRaw); }

    private ref struct LocomotionReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        internal readonly int Remaining => remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > remaining.Length) throw new EcsException("LOCCTL_SNAPSHOT_LENGTH");
            var result = remaining[..count]; remaining = remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint count = UInt(); if (count > maximum) throw new EcsException("LOCCTL_SNAPSHOT_COUNT"); return (int)count; }
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal PhysicsQuaternion Quaternion() => new(Raw(), Raw(), Raw(), Raw());
        internal EcsEntityHandle Handle() => new(Count(EcsWorld.MaximumEntities - 1), UInt());
        internal EntityId Entity()
        {
            var encoded = Bytes(36); string text = Encoding.ASCII.GetString(encoded);
            if (!EntityId.TryParse(text, out var entity) || !entity.IsValid || entity.ToString() != text
                || !encoded.SequenceEqual(Encoding.ASCII.GetBytes(text))) throw new EcsException("LOCCTL_SNAPSHOT_ENTITY");
            return entity;
        }
    }
}
