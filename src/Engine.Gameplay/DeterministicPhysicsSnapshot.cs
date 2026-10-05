using Engine.Core.Numerics.Prototypes;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay;

public sealed partial class DeterministicPhysicsWorld
{
    public const int MaximumSnapshotBytes = 1_048_576;
    private const int MaximumContacts = MaximumSpheres * (MaximumSpheres - 1) / 2 + MaximumSpheres * MaximumBoxes + MaximumSpheres;
    private static ReadOnlySpan<byte> SnapshotMagic => "PHYSFR01"u8;

    public byte[] Save() { Owner(); return Encode(_tick, _bodies, _boxes, _contacts, _settings); }
    public string SnapshotHash() { Owner(); return Convert.ToHexStringLower(SHA256.HashData(Save())); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Owner(); var candidate = Load(bytes);
        if (_settings != candidate._settings || !_boxes.SequenceEqual(candidate._boxes) ||
            !_bodies.Select(b => b with { Position = default, Velocity = default }).SequenceEqual(
                candidate._bodies.Select(b => b with { Position = default, Velocity = default })))
            throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_TOPOLOGY");
        _tick = candidate._tick; _settings = candidate._settings; _bodies = candidate._bodies; _boxes = candidate._boxes; _contacts = candidate._contacts;
    }
    public static DeterministicPhysicsWorld Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 64 || bytes.Length > MaximumSnapshotBytes) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_BOUNDS");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_HASH");
        try
        {
            using var stream = new MemoryStream(bytes[..^32].ToArray(), writable: false); using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            if (!reader.ReadBytes(8).AsSpan().SequenceEqual(SnapshotMagic) || reader.ReadInt32() != 1 || reader.ReadString() != Contract) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_CONTRACT");
            long tick = reader.ReadInt64(); if (tick < 0) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_TICK");
            var gravity = Vector(reader); byte floorByte = reader.ReadByte(); if (floorByte > 1) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_BOOLEAN");
            var settings = new PhysicsFoundationSettings(gravity, floorByte == 1, reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
            int sphereCount = Count(reader, MaximumSpheres); var spheres = new PhysicsSphere[sphereCount];
            for (int i = 0; i < spheres.Length; i++) spheres[i] = new(reader.ReadUInt32(), Vector(reader), Vector(reader), reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
            int boxCount = Count(reader, MaximumBoxes); var boxes = new PhysicsStaticBox[boxCount];
            for (int i = 0; i < boxes.Length; i++) boxes[i] = new(reader.ReadUInt32(), Vector(reader), Vector(reader), reader.ReadInt64(), reader.ReadInt64());
            int contactCount = Count(reader, MaximumContacts); var contacts = new PhysicsFoundationContact[contactCount];
            for (int i = 0; i < contacts.Length; i++) contacts[i] = new(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadInt32(), Vector(reader), Vector(reader), reader.ReadInt64(), reader.ReadInt64(), Vector(reader));
            if (stream.Position != stream.Length) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_TRAILING");
            var world = new DeterministicPhysicsWorld(spheres, boxes, settings) { _tick = tick, _contacts = contacts };
            ValidateCache(world);
            if (!world.Save().AsSpan().SequenceEqual(bytes)) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_CANONICAL");
            return world;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or FormatException or OverflowException or ArgumentException)
        { throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_INVALID"); }
    }
    private static int Count(BinaryReader reader, int maximum)
    {
        int value = reader.ReadInt32(); if (value < 0 || value > maximum) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_COUNT"); return value;
    }
    private static RawVector Vector(BinaryReader reader) => new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
    private static void Vector(BinaryWriter writer, RawVector value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static byte[] Encode(long tick, PhysicsSphere[] spheres, PhysicsStaticBox[] boxes, PhysicsFoundationContact[] contacts, PhysicsFoundationSettings settings)
    {
        using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(SnapshotMagic); writer.Write(1); writer.Write(Contract); writer.Write(tick);
            Vector(writer, settings.Gravity); writer.Write(settings.FloorEnabled); writer.Write(settings.FloorHeightRaw); writer.Write(settings.FloorRestitutionRaw); writer.Write(settings.FloorFrictionRaw);
            writer.Write(spheres.Length); foreach (var body in spheres) { writer.Write(body.Id); Vector(writer, body.Position); Vector(writer, body.Velocity); writer.Write(body.RadiusRaw); writer.Write(body.MassRaw); writer.Write(body.RestitutionRaw); writer.Write(body.FrictionRaw); }
            writer.Write(boxes.Length); foreach (var box in boxes) { writer.Write(box.Id); Vector(writer, box.Center); Vector(writer, box.Half); writer.Write(box.RestitutionRaw); writer.Write(box.FrictionRaw); }
            writer.Write(contacts.Length); foreach (var contact in contacts) { writer.Write(contact.SphereId); writer.Write(contact.ColliderId); writer.Write(contact.Feature); Vector(writer, contact.Normal); Vector(writer, contact.Point); writer.Write(contact.PenetrationRaw); writer.Write(contact.NormalImpulseRaw); Vector(writer, contact.TangentImpulse); }
        }
        byte[] payload = stream.ToArray(); if (payload.Length + 32 > MaximumSnapshotBytes) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_BOUNDS");
        byte[] result = new byte[payload.Length + 32]; payload.CopyTo(result, 0); SHA256.HashData(payload).CopyTo(result, payload.Length); return result;
    }
    private static void ValidateCache(DeterministicPhysicsWorld world)
    {
        PhysicsPair previous = default;
        foreach (var contact in world._contacts)
        {
            int sphereIndex = Find(world._bodies, contact.SphereId);
            if (sphereIndex < 0 || contact.SphereId == contact.ColliderId || contact.Feature is < 0 or > 6 || contact.PenetrationRaw < 0 || contact.PenetrationRaw > MaximumPositionRaw * 4 || contact.NormalImpulseRaw < 0 || contact.NormalImpulseRaw > Fix64.Scale * 2048 || !PhysicsFixedMath.Bounded(contact.Point, MaximumPositionRaw * 2)) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_CONTACT");
            long normalLength = PhysicsFixedMath.Length(contact.Normal); if (Int128.Abs((Int128)normalLength - Fix64.Scale) > MaximumPenetrationRaw) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_NORMAL");
            long friction;
            if (contact.ColliderId == 0) { if (!world._settings.FloorEnabled || contact.Feature != 0 || contact.Normal != new RawVector(0, Fix64.Scale, 0)) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_CONTACT"); friction = world._settings.FloorFrictionRaw; }
            else
            {
                int otherSphere = Find(world._bodies, contact.ColliderId);
                if (otherSphere >= 0) { if (contact.SphereId >= contact.ColliderId || contact.Feature != 0) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_CONTACT"); friction = world._bodies[otherSphere].FrictionRaw; }
                else { int boxIndex = Array.FindIndex(world._boxes, box => box.Id == contact.ColliderId); if (boxIndex < 0) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_CONTACT"); friction = world._boxes[boxIndex].FrictionRaw; }
            }
            friction = Math.Min(friction, world._bodies[sphereIndex].FrictionRaw);
            if (PhysicsFixedMath.Length(contact.TangentImpulse) > PhysicsFixedMath.Mul(friction, contact.NormalImpulseRaw) + 4 || Int128.Abs(PhysicsFixedMath.Dot(contact.TangentImpulse, contact.Normal)) > MaximumPenetrationRaw) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_FRICTION");
            var pair = PhysicsFixedMath.Pair(contact.SphereId, contact.ColliderId);
            if (pair.First < previous.First || pair.First == previous.First && pair.Second <= previous.Second) throw new PhysicsFoundationException("PHYSICS_SNAPSHOT_ORDER");
            previous = pair;
        }
    }
}
