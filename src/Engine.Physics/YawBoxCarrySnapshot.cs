using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class YawBoxCarryWorld
{
    public const int MaximumWorldSnapshotBytes = RigidDynamicsWorld.MaximumShapeSnapshotBytes;
    public const int MaximumSnapshotBytes = MaximumWorldSnapshotBytes + 512;
    private static readonly byte[] Fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|"
        + PhysicsQuaternion.ContractId + "|" + PhysicsMath.ContractId + "|" + Fix64.ContractId + "|"
        + RigidGeometry.ContractId + "|" + RigidShapeMassProperties.ContractId + "|"
        + RigidDynamicsWorld.ShapeContractId + "|" + RigidDynamicsWorld.QueryContractId));

    public byte[] Save() { Outside(); ValidateComplete(); return EncodeSnapshot(); }
    private byte[] EncodeSnapshot()
    {
        var nested = _queryWorld.Save();
        if (nested.Length > MaximumWorldSnapshotBytes) throw new RigidBodyException("YAW_SNAPSHOT_LENGTH");
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("YAWCTL17"u8); writer.Write(17u); writer.Write(Fingerprint); writer.Write(_sceneIdentity);
        WriteSettings(writer, Settings); writer.Write(_tick);
        writer.Write(_state.GroundId); WriteVector(writer, _state.GroundNormal); WriteQuaternion(writer, _state.FloorOrientation);
        WriteVector(writer, _state.ActorPosition); WriteVector(writer, _state.Carry);
        writer.Write(_pendingTarget is null ? (byte)0 : (byte)1);
        if (_pendingTarget is { } target) { WriteQuaternion(writer, target.Orientation); writer.Write(target.DurationTicks); }
        writer.Write(_plan is null ? (byte)0 : (byte)1);
        if (_plan is { } plan)
        {
            WriteQuaternion(writer, plan.Source); WriteQuaternion(writer, plan.Target);
            writer.Write(plan.StartedTick); writer.Write(plan.DurationTicks);
        }
        writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new RigidBodyException("YAW_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void WriteQuaternion(BinaryWriter writer, PhysicsQuaternion value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); writer.Write(value.WRaw); }
    private static void WriteSettings(BinaryWriter writer, YawBoxCarrySettings settings)
    {
        writer.Write(settings.ActorId); writer.Write(settings.FloorId);
        WriteVector(writer, settings.LocalAnchor); writer.Write(settings.SkinRaw);
    }

    private byte[] ComputeSceneIdentity()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(Fingerprint); WriteSettings(writer, Settings);
        var settings = _queryWorld.Settings; WriteVector(writer, settings.Gravity);
        writer.Write(settings.RestitutionRaw); writer.Write(settings.FrictionRaw); writer.Write(settings.WarmStart ? (byte)1 : (byte)0);
        var bodies = _queryWorld.Bodies; writer.Write(bodies.Length);
        foreach (var body in bodies)
        {
            var state = body.State; var definition = state.Definition; var geometry = body.Geometry!;
            writer.Write(definition.Id); writer.Write((uint)definition.Shape); writer.Write(definition.MassRaw);
            WriteVector(writer, definition.Dimensions); writer.Write(body.IsStatic ? (byte)1 : (byte)0); writer.Write(body.IsKinematic ? (byte)1 : (byte)0);
            writer.Write((uint)geometry.ShapeKind); WriteVector(writer, geometry.Dimensions);
            WriteVector(writer, definition.Id == Settings.ActorId ? default : state.Position);
            WriteQuaternion(writer, definition.Id == Settings.FloorId ? PhysicsQuaternion.Identity : state.Orientation);
            WriteVector(writer, state.Velocity); WriteVector(writer, state.AngularMomentum);
        }
        writer.Flush(); return SHA256.HashData(stream.ToArray());
    }

    /// <summary>Full canonical external decode, including both current exact
    /// queries and every retained/pending plan's complete-curve certificate.</summary>
    public static YawBoxCarryWorld Load(ReadOnlySpan<byte> bytes)
    {
        // Fixed outer overhead is 270 bytes, before the nested canonical world;
        // pending input adds 36 and a retained plan adds 76 bytes.
        if (bytes.Length < 270 || bytes.Length > MaximumSnapshotBytes) throw new RigidBodyException("YAW_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("YAW_SNAPSHOT_HASH");
        var reader = new YawReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("YAWCTL17"u8) || reader.UInt() != 17 || !reader.Bytes(32).SequenceEqual(Fingerprint))
            throw new RigidBodyException("YAW_SNAPSHOT_FORMAT");
        var identity = reader.Bytes(32);
        var settings = new YawBoxCarrySettings(reader.UInt(), reader.UInt(), reader.Vector(), reader.Raw());
        long tick = reader.Raw();
        var state = new YawBoxCarryState(reader.UInt(), reader.Vector(), reader.Quaternion(), reader.Vector(), reader.Vector());
        YawBoxCarryTarget? pending = reader.Flag() ? new YawBoxCarryTarget(reader.Quaternion(), reader.Int()) : null;
        YawBoxCarryPlan? plan = reader.Flag() ? new YawBoxCarryPlan(reader.Quaternion(), reader.Quaternion(), reader.Raw(), reader.Int()) : null;
        int count = reader.Count(MaximumWorldSnapshotBytes);
        if (reader.Remaining != count) throw new RigidBodyException("YAW_SNAPSHOT_LENGTH");
        var nested = reader.Bytes(count);
        if (nested.Length < 8 || !nested[..8].SequenceEqual("PHYSHAP2"u8)) throw new RigidBodyException("YAW_SNAPSHOT_NESTED");
        var result = new YawBoxCarryWorld(RigidDynamicsWorld.Load(nested), settings, state, tick, pending, plan, identity);
        if (!result.EncodeSnapshot().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("YAW_SNAPSHOT_CANONICAL");
        return result;
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try { var candidate = Load(bytes); Commit(candidate); }
        finally { _busy = false; }
    }
    private ref struct YawReader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new RigidBodyException("YAW_SNAPSHOT_FORMAT");
            var result = _remaining[..count]; _remaining = _remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal int Int() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum)
        {
            uint count = UInt(); if (count > maximum) throw new RigidBodyException("YAW_SNAPSHOT_LENGTH"); return (int)count;
        }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new RigidBodyException("YAW_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal PhysicsQuaternion Quaternion() => new(Raw(), Raw(), Raw(), Raw());
    }
}
