using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class DynamicCapsuleControllerWorld
{
    // PHYPAT13 owns a bounded full PHYKIN08 underneath it. Outer metadata stays
    // below 512 bytes, including the nullable input and SHA256.
    public const int MaximumWorldSnapshotBytes = RigidDynamicsWorld.MaximumKinematicSnapshotBytes + 80;
    public const int MaximumSnapshotBytes = MaximumWorldSnapshotBytes + 512;
    public const int MaximumStabilizedWorldSnapshotBytes = RigidDynamicsWorld.MaximumStabilizationSnapshotBytes;
    public const int MaximumStabilizedSnapshotBytes = MaximumStabilizedWorldSnapshotBytes + 512;
    private static byte[] StabilizedFingerprint => SHA256.HashData([.. Fingerprint,
        .. Encoding.UTF8.GetBytes(RigidDynamicsWorld.StabilizationV19ContractId)]);
    private static byte[] Fingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|"
        + RigidDynamicsWorld.KinematicContractId + "|" + RigidDynamicsWorld.ControllerCcdContractId + "|"
        + RigidDynamicsWorld.ContactManifoldCcdContractId + "|"
        + RigidDynamicsWorld.QueryContractId + "|" + RigidDynamicsWorld.ShapeContractId));

    public byte[] Save() { Outside(); ValidateProfile(_world); ValidateState(); return EncodeSnapshot(); }
    private byte[] EncodeSnapshot()
    {
        var nested = _world.Save();
        bool stabilized = _world.StabilizationV19Enabled;
        if (nested.Length > (stabilized ? MaximumStabilizedWorldSnapshotBytes : MaximumWorldSnapshotBytes))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_LENGTH");
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(stabilized ? "DYNSTB19"u8 : "DYNCTL16"u8);
        writer.Write(stabilized ? 19u : 16u); writer.Write(stabilized ? StabilizedFingerprint : Fingerprint);
        writer.Write(Settings.BodyId); writer.Write(Settings.SkinRaw);
        writer.Write(_state.GroundId); WriteVector(writer, _state.GroundNormal); WriteVector(writer, _state.Displacement);
        writer.Write(_pendingInput is null ? (byte)0 : (byte)1);
        if (_pendingInput is { } input) { WriteVector(writer, input.Translation); writer.Write(input.Jump ? (byte)1 : (byte)0); }
        writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray();
        if (payload.Length + 32 > (stabilized ? MaximumStabilizedSnapshotBytes : MaximumSnapshotBytes))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }

    public static DynamicCapsuleControllerWorld Load(ReadOnlySpan<byte> bytes)
    {
        // 145 fixed outer bytes, plus the full nested World and optional 25-byte
        // input. Nested decoder supplies its own complete minimum/maximum rules.
        bool stabilized = bytes.Length >= 8 && bytes[..8].SequenceEqual("DYNSTB19"u8);
        if (bytes.Length < 145 || bytes.Length > (stabilized ? MaximumStabilizedSnapshotBytes : MaximumSnapshotBytes))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_HASH");
        var reader = new DynamicControllerReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual(stabilized ? "DYNSTB19"u8 : "DYNCTL16"u8)
            || reader.UInt() != (stabilized ? 19u : 16u)
            || !reader.Bytes(32).SequenceEqual(stabilized ? StabilizedFingerprint : Fingerprint))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_FORMAT");
        var settings = new DynamicCapsuleControllerSettings(reader.UInt(), reader.Raw());
        var state = new DynamicCapsuleControllerState(reader.UInt(), reader.Vector(), reader.Vector());
        CapsuleControllerInput? input = reader.Flag() ? new CapsuleControllerInput(reader.Vector(), reader.Flag()) : null;
        int count = reader.Count(stabilized ? MaximumStabilizedWorldSnapshotBytes : MaximumWorldSnapshotBytes);
        if (reader.Remaining != count) throw new RigidBodyException("DYNCTL_SNAPSHOT_LENGTH");
        var nested = reader.Bytes(count);
        if (nested.Length < 8 || !nested[..8].SequenceEqual(stabilized ? "PHYSTB19"u8 : "PHYPAT13"u8))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_NESTED");
        var world = RigidDynamicsWorld.Load(nested);
        if (world.StabilizationV19Enabled != stabilized) throw new RigidBodyException("DYNCTL_SNAPSHOT_NESTED");
        var result = new DynamicCapsuleControllerWorld(world, settings, state, input);
        if (!result.EncodeSnapshot().AsSpan().SequenceEqual(bytes))
            throw new RigidBodyException("DYNCTL_SNAPSHOT_CANONICAL");
        return result;
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = Load(bytes);
            if (candidate.Settings != Settings || candidate._world.StabilizationV19Enabled != _world.StabilizationV19Enabled)
                throw new RigidBodyException("DYNCTL_RESTORE_PROFILE");
            // Compare full topology/settings/filter/CCD modes on a private copy.
            // Never mutate authority merely to test whether Restore is legal.
            var compatible = RigidDynamicsWorld.Load(_world.Save()); compatible.Restore(candidate._world.Save());
            _ = candidate.EncodeSnapshot();
            _world = candidate._world; _state = candidate._state; _pendingInput = candidate._pendingInput;
        }
        finally { _busy = false; }
    }
    private ref struct DynamicControllerReader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new RigidBodyException("DYNCTL_SNAPSHOT_FORMAT");
            var result = _remaining[..count]; _remaining = _remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum)
        { uint count = UInt(); if (count > maximum) throw new RigidBodyException("DYNCTL_SNAPSHOT_LENGTH"); return (int)count; }
        internal bool Flag() => Bytes(1)[0] switch
        { 0 => false, 1 => true, _ => throw new RigidBodyException("DYNCTL_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
    }
}
