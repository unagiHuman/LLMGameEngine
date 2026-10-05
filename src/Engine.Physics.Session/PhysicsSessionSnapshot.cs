using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;

namespace Engine.Physics.Session;

public sealed partial class PhysicsSession
{
    public const int MaximumSnapshotBytes = CapsuleControllerWorld.MaximumSnapshotBytes + 4096;
    private static byte[] SessionFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + CapsuleControllerWorld.ContractId));
    public byte[] Save()
    {
        var nested = _controller.Save();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write("PHYSES10"u8); w.Write(10u); w.Write(SessionFingerprint); w.Write((uint)_bindings.Length); w.Write(nested.Length);
        foreach (var binding in _bindings)
        { w.Write(Encoding.ASCII.GetBytes(binding.EntityId.ToString())); w.Write(binding.ColliderId); }
        w.Write(nested); w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new RigidBodyException("SESSION_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static PhysicsSession Load(ReadOnlySpan<byte> bytes)
    {
        // Header52 + one binding40 + smallest controller671 + SHA32.
        if (bytes.Length < 795 || bytes.Length > MaximumSnapshotBytes) throw new RigidBodyException("SESSION_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("SESSION_SNAPSHOT_HASH");
        var r = new SessionReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual("PHYSES10"u8) || r.UInt() != 10 || !r.Bytes(32).SequenceEqual(SessionFingerprint))
            throw new RigidBodyException("SESSION_SNAPSHOT_FORMAT");
        uint count = r.UInt(), nestedLength = r.UInt();
        if (count == 0 || count > MaximumBindings || nestedLength > CapsuleControllerWorld.MaximumSnapshotBytes
            || r.Remaining != (long)count * 40 + nestedLength) throw new RigidBodyException("SESSION_SNAPSHOT_LENGTH");
        var bindings = new PhysicsEntityBinding[(int)count]; string? previous = null;
        for (int i = 0; i < bindings.Length; i++)
        {
            var uuid = r.Bytes(36);
            foreach (byte c in uuid) if (c > 127) throw new RigidBodyException("SESSION_SNAPSHOT_UUID");
            string text = Encoding.ASCII.GetString(uuid);
            if (!EntityId.TryParse(text, out var entity)) throw new RigidBodyException("SESSION_SNAPSHOT_UUID");
            if (previous is not null && StringComparer.Ordinal.Compare(previous, text) >= 0) throw new RigidBodyException("SESSION_SNAPSHOT_ORDER");
            previous = text; bindings[i] = new(entity, r.UInt());
        }
        var nested = r.Bytes((int)nestedLength);
        if (nested.Length < 8 || !nested[..8].SequenceEqual("PHYCTL09"u8)) throw new RigidBodyException("SESSION_SNAPSHOT_NESTED");
        var session = new PhysicsSession(CapsuleControllerWorld.Load(nested), bindings);
        if (!session.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("SESSION_SNAPSHOT_CANONICAL");
        return session;
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        if (!_bindings.AsSpan().SequenceEqual(candidate._bindings)) throw new RigidBodyException("SESSION_RESTORE_TOPOLOGY");
        var topology = CapsuleControllerWorld.Load(_controller.Save()); topology.Restore(candidate._controller.Save());
        _controller = candidate._controller;
    }
    private ref struct SessionReader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new RigidBodyException("SESSION_SNAPSHOT_LENGTH");
            var result = _remaining[..count]; _remaining = _remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
    }
}
