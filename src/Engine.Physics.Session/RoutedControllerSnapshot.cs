using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class RoutedControllerSession
{
    public const int MaximumSnapshotBytes = IntegratedControllerSession.MaximumSnapshotBytes + 32 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static byte[] Fingerprint => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + IntegratedControllerSession.ContractId
        + "|" + IntegratedCapsuleController.ContractId + "|" + MutableRigidSession.EditableControllerContractId));
    private byte[] InitialLineage()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(Utf8.GetBytes(ContractId)); writer.Write(_inner.Save()); writer.Flush(); return SHA256.HashData(stream.ToArray());
    }
    public byte[] Save() { Outside(); return _acceptedSnapshot.ToArray(); }
    public RoutedControllerSession Fork() { Outside(); return new(this); }
    private byte[] EncodeSnapshot()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("ROUSES25"u8); writer.Write(25u); writer.Write(Fingerprint); writer.Write(_lineage); writer.Write(_routes.Length);
        foreach (var route in _routes)
        {
            writer.Write(Encoding.ASCII.GetBytes(route.Entity.ToString())); writer.Write(route.Handle.Index); writer.Write(route.Handle.Generation);
            writer.Write(route.ColliderId); writer.Write(route.StartTick); WriteVector(writer, route.StartPosition); writer.Write((uint)route.Mode); writer.Write(route.Legs.Length);
            foreach (var leg in route.Legs) { WriteVector(writer, leg.TargetPosition); writer.Write(leg.DurationTicks); writer.Write(leg.YawSpeedRaw); }
        }
        byte[] nested = _inner.Save(); writer.Write(nested.Length); writer.Write(nested); writer.Flush(); byte[] payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new EcsException("ROUCTL_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static RoutedControllerSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static RoutedControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 616 or > MaximumSnapshotBytes) throw new EcsException("ROUCTL_SNAPSHOT_SIZE");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new EcsException("ROUCTL_SNAPSHOT_HASH");
        var reader = new RouteReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("ROUSES25"u8) || reader.UInt() != 25 || !reader.Bytes(32).SequenceEqual(Fingerprint))
            throw new EcsException("ROUCTL_SNAPSHOT_FORMAT");
        byte[] lineage = reader.Bytes(32).ToArray(); var routes = new PlatformRoutePlan[reader.Count(MaximumPlatformRoutes)];
        for (int i = 0; i < routes.Length; i++)
        {
            var entity = reader.Entity(); var handle = reader.Handle(); uint collider = reader.UInt(); long tick = reader.Raw(); var start = reader.Vector();
            var mode = (PlatformRouteMode)reader.UInt(); var legs = new PlatformRouteLeg[reader.Count(MaximumRouteLegs)];
            for (int j = 0; j < legs.Length; j++) legs[j] = new(reader.Vector(), reader.Count(IntegratedControllerSession.MaximumMotionDurationTicks), reader.Raw());
            routes[i] = new(entity, handle, collider, tick, start, mode, legs);
        }
        int length = reader.Count(IntegratedControllerSession.MaximumSnapshotBytes);
        if (reader.Remaining != length) throw new EcsException("ROUCTL_SNAPSHOT_LENGTH");
        var result = new RoutedControllerSession(IntegratedControllerSession.Load(reader.Bytes(length)), routes, lineage);
        if (!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("ROUCTL_SNAPSHOT_CANONICAL"); return result;
    }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var decoded = Load(bytes);
            if (!_lineage.AsSpan().SequenceEqual(decoded._lineage)) throw new EcsException("ROUCTL_RESTORE_PROFILE");
            var inner = _inner.Fork(); inner.Restore(decoded._inner.Save());
            Commit(new RoutedControllerSession(inner, decoded._routes, _lineage));
        }
        finally { _busy = false; }
    }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private ref struct RouteReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        internal readonly int Remaining => remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > remaining.Length) throw new EcsException("ROUCTL_SNAPSHOT_LENGTH");
            var result = remaining[..count]; remaining = remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint value = UInt(); if (value > maximum) throw new EcsException("ROUCTL_SNAPSHOT_COUNT"); return (int)value; }
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal EcsEntityHandle Handle() => new(Count(EcsWorld.MaximumEntities - 1), UInt());
        internal EntityId Entity()
        {
            string text = Encoding.ASCII.GetString(Bytes(36));
            if (!EntityId.TryParse(text, out var entity) || !entity.IsValid || entity.ToString() != text) throw new EcsException("ROUCTL_SNAPSHOT_ENTITY"); return entity;
        }
    }
}
