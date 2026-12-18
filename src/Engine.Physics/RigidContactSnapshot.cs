using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidContactWorld
{
    private static readonly byte[] Magic = "PHYCOL00"u8.ToArray();
    private static readonly byte[] Fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + RigidContactSolver.ContractId + "|" + RigidCollision.ContractId + "|" + FreeRigidBodyWorld.ContractId + "|" + Fix64.ContractId));
    public byte[] Save()
    {
        if (_bodies.Any(b => b.Geometry is not null)) throw new RigidBodyException("CONTACT_NEW_SHAPE_USE_DYNAMICS");
        // This nested format is the unchanged free-body v0 schema with Tick zero;
        // the outer format owns its Tick, static flags, planes and settings.
        byte[] free = new FreeRigidBodyWorld(_bodies.Select(x => x.State)).Save();
        byte[] bytes = new byte[96 + _bodies.Length + free.Length + 36 * _planes.Length + 32];
        var payload = bytes.AsSpan(0, bytes.Length - 32); Magic.CopyTo(payload);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[8..], 1); Fingerprint.CopyTo(payload[12..]);
        BinaryPrimitives.WriteInt64LittleEndian(payload[44..], Tick); int offset = 52;
        WriteVector(payload, ref offset, _settings.Gravity); WriteRaw(payload, ref offset, _settings.RestitutionRaw);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[84..], (uint)_bodies.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[88..], (uint)_planes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[92..], (uint)free.Length); offset = 96;
        foreach (var body in _bodies) payload[offset++] = body.IsStatic ? (byte)1 : (byte)0;
        free.CopyTo(payload[offset..]); offset += free.Length;
        foreach (var plane in _planes)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload[offset..], plane.Id); offset += 4;
            WriteVector(payload, ref offset, plane.Normal); WriteRaw(payload, ref offset, plane.OffsetRaw);
        }
        SHA256.HashData(payload, bytes.AsSpan(bytes.Length - 32)); return bytes;
    }
    public static RigidContactWorld Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 216 || !bytes[..8].SequenceEqual(Magic) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 1 || !bytes.Slice(12, 32).SequenceEqual(Fingerprint))
            throw new RigidBodyException("CONTACT_SNAPSHOT_FORMAT");
        long tick = BinaryPrimitives.ReadInt64LittleEndian(bytes[44..]);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(bytes[84..]), planesCount = BinaryPrimitives.ReadUInt32LittleEndian(bytes[88..]), freeLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[92..]);
        if (tick < 0 || count > MaximumBodies || planesCount > MaximumPlanes || freeLength != 88 + 144 * count || bytes.Length != 128 + count + freeLength + 36 * planesCount)
            throw new RigidBodyException("CONTACT_SNAPSHOT_FORMAT");
        Span<byte> digest = stackalloc byte[32]; SHA256.HashData(bytes[..^32], digest);
        if (!digest.SequenceEqual(bytes[^32..])) throw new RigidBodyException("CONTACT_SNAPSHOT_HASH");
        int offset = 52; var gravity = ReadVector(bytes, ref offset); long restitution = ReadRaw(bytes, ref offset);
        var settings = new ContactSettings(gravity, restitution);
        offset = 96; var flags = bytes.Slice(offset, (int)count); offset += (int)count;
        if (flags.ContainsAnyExcept((byte)0, (byte)1)) throw new RigidBodyException("CONTACT_SNAPSHOT_FORMAT");
        var free = FreeRigidBodyWorld.Load(bytes.Slice(offset, (int)freeLength)); offset += (int)freeLength;
        var states = free.Bodies;
        if (free.Tick != 0 || states.Length != (int)count) throw new RigidBodyException("CONTACT_SNAPSHOT_FORMAT");
        var bodies = new ContactBody[count]; for (int i = 0; i < bodies.Length; i++) bodies[i] = new(states[i], flags[i] == 1);
        var planes = new RigidPlane[planesCount]; uint previous = 0;
        for (int i = 0; i < planes.Length; i++)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]); offset += 4;
            if (id <= previous) throw new RigidBodyException("CONTACT_SNAPSHOT_ORDER"); previous = id;
            planes[i] = new(id, ReadVector(bytes, ref offset), ReadRaw(bytes, ref offset));
        }
        return new(bodies, planes, settings) { Tick = tick };
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        if (_settings != candidate._settings || !_planes.SequenceEqual(candidate._planes)
            || !_bodies.Select(FixedDefinition).SequenceEqual(candidate._bodies.Select(FixedDefinition)))
            throw new RigidBodyException("CONTACT_SNAPSHOT_TOPOLOGY");
        _bodies = candidate._bodies; Tick = candidate.Tick;
        LastStatistics = default;
    }
    private static (RigidBodyDefinition Definition, bool IsStatic, PhysicsVector3 Position, PhysicsQuaternion Orientation) FixedDefinition(ContactBody b) =>
        (b.State.Definition, b.IsStatic, b.IsStatic ? b.State.Position : default, b.IsStatic ? b.State.Orientation : default);
    private static void WriteRaw(Span<byte> bytes, ref int offset, long value) { BinaryPrimitives.WriteInt64LittleEndian(bytes[offset..], value); offset += 8; }
    private static void WriteVector(Span<byte> bytes, ref int offset, PhysicsVector3 v) { WriteRaw(bytes, ref offset, v.XRaw); WriteRaw(bytes, ref offset, v.YRaw); WriteRaw(bytes, ref offset, v.ZRaw); }
    private static long ReadRaw(ReadOnlySpan<byte> bytes, ref int offset) { long value = BinaryPrimitives.ReadInt64LittleEndian(bytes[offset..]); offset += 8; return value; }
    private static PhysicsVector3 ReadVector(ReadOnlySpan<byte> bytes, ref int offset) => new(ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset));
}
