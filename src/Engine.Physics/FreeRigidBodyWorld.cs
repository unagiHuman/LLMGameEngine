using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public enum RigidShape : uint { Sphere = 1, Box = 2, Capsule = 3, Compound = 4, ConvexHull = 5 }
/// <summary>Sphere dimensions=(radius,0,0); Box dimensions are half extents, in metres.</summary>
public readonly record struct RigidBodyDefinition(uint Id, RigidShape Shape, long MassRaw, PhysicsVector3 Dimensions);
/// <summary>Orientation maps local to world; AngularMomentum is in world space.</summary>
public readonly record struct FreeRigidBody(RigidBodyDefinition Definition, PhysicsVector3 Position,
    PhysicsVector3 Velocity, PhysicsQuaternion Orientation, PhysicsVector3 AngularMomentum);
public readonly record struct BodyWrench(uint BodyId, PhysicsVector3 Force, PhysicsVector3 Torque);
public readonly record struct BodyImpulse(uint BodyId, PhysicsVector3 Impulse, PhysicsVector3 WorldOffset);

public sealed class RigidBodyException(string code, string? detail = null) : Exception(detail is null ? code : code + " [" + detail + "]")
{
    public string Code { get; } = code;
    private string? Detail { get; } = detail;
    // Add diagnostic context once; keep every distinct local value, without nested copies of Code/cause.
    internal RigidBodyException WithContext(string context)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var parts = new List<string>();
        foreach (string part in (context + ";" + Detail).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (!part.Contains('=') || seen.Add(part)) parts.Add(part);
        return new(Code, string.Join("; ", parts));
    }
}

/// <summary>
/// Bounded free rigid bodies, without contacts. A Tick is committed only after every
/// candidate body/substep succeeds. No renderer, clock or floating-point state is used.
/// </summary>
public sealed class FreeRigidBodyWorld
{
    public const string ContractId = "physics-free-rigid-q32.32-sub4-momentum-v0";
    public const int MaximumBodies = 64;
    private const long S = Fix64.Scale;
    private static readonly Fix64 H = Fix64.FromRaw(S / 256), HalfH = Fix64.FromRaw(S / 512), HalfHSquared = Fix64.FromRaw(S / 131072);
    private static readonly byte[] Magic = "PHYROT00"u8.ToArray();
    private static readonly byte[] Fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + PhysicsQuaternion.ContractId + "|" + PhysicsMath.ContractId + "|" + Fix64.ContractId));
    private FreeRigidBody[] _bodies;
    public long Tick { get; private set; }
    public FreeRigidBody[] Bodies => (FreeRigidBody[])_bodies.Clone();

    public FreeRigidBodyWorld(IEnumerable<FreeRigidBody> bodies)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        // Bound enumeration too: an unbounded authoring enumerable cannot exhaust memory.
        _bodies = bodies.Take(MaximumBodies + 1).OrderBy(b => b.Definition.Id).ToArray();
        if (_bodies.Length > MaximumBodies) throw new RigidBodyException("RIGID_BODY_COUNT");
        uint previous = 0;
        for (int i = 0; i < _bodies.Length; i++)
        {
            var b = _bodies[i];
            if (b.Definition.Id <= previous) throw new RigidBodyException("RIGID_BODY_ID");
            previous = b.Definition.Id;
            b = b with { Orientation = b.Orientation.Canonicalize() };
            Validate(b); _bodies[i] = b;
        }
    }

    public static PhysicsVector3 BodyInertia(RigidBodyDefinition definition)
    {
        ValidateDefinition(definition);
        var m = Fix64.FromRaw(definition.MassRaw);
        var d = definition.Dimensions;
        var x2 = Fix64.FromRaw(d.XRaw) * Fix64.FromRaw(d.XRaw);
        if (definition.Shape == RigidShape.Sphere)
        {
            long inertia = (m * x2 * (Fix64.FromInt64(2) / Fix64.FromInt64(5))).Raw;
            return new(inertia, inertia, inertia);
        }
        var y2 = Fix64.FromRaw(d.YRaw) * Fix64.FromRaw(d.YRaw);
        var z2 = Fix64.FromRaw(d.ZRaw) * Fix64.FromRaw(d.ZRaw);
        var three = Fix64.FromInt64(3);
        return new((m * (y2 + z2) / three).Raw, (m * (x2 + z2) / three).Raw, (m * (x2 + y2) / three).Raw);
    }

    public static PhysicsVector3 BodyInverseInertia(RigidBodyDefinition definition)
    {
        var inertia = BodyInertia(definition);
        return new((Fix64.One / Fix64.FromRaw(inertia.XRaw)).Raw,
            (Fix64.One / Fix64.FromRaw(inertia.YRaw)).Raw, (Fix64.One / Fix64.FromRaw(inertia.ZRaw)).Raw);
    }

    public PhysicsVector3 AngularVelocity(uint bodyId)
    {
        int index = Index(bodyId); return AngularVelocity(_bodies[index]);
    }

    internal static PhysicsVector3 AngularVelocity(FreeRigidBody body)
    {
        var inverse = BodyInverseInertia(body.Definition);
        if (body.Definition.Shape == RigidShape.Sphere) return body.AngularMomentum * Fix64.FromRaw(inverse.XRaw);
        var rotation = body.Orientation.ToMatrix3();
        return rotation.Transform(PhysicsMatrix3.Diagonal(inverse.XRaw, inverse.YRaw, inverse.ZRaw)
            .Transform(rotation.Transpose().Transform(body.AngularMomentum)));
    }

    public RigidStepStatistics LastStatistics { get; private set; }

    public void Step(IEnumerable<BodyWrench>? wrenches = null, IEnumerable<BodyImpulse>? impulses = null)
    {
        if (Tick == long.MaxValue) throw new RigidBodyException("RIGID_TICK");
        // Inputs are fully materialized/validated before any candidate calculation.
        var forces = (wrenches ?? []).Take(MaximumBodies + 1).OrderBy(x => x.BodyId).ToArray();
        var kicks = (impulses ?? []).Take(MaximumBodies + 1).OrderBy(x => x.BodyId).ToArray();
        if (forces.Length > MaximumBodies || kicks.Length > MaximumBodies) throw new RigidBodyException("RIGID_INPUT_COUNT");
        uint previous = 0;
        foreach (var input in forces)
        {
            if (input.BodyId <= previous) throw new RigidBodyException("RIGID_INPUT_ID");
            previous = input.BodyId; _ = Index(input.BodyId);
            Bound(input.Force, 128 * S); Bound(input.Torque, 128 * S);
        }
        previous = 0;
        foreach (var input in kicks)
        {
            if (input.BodyId <= previous) throw new RigidBodyException("RIGID_INPUT_ID");
            previous = input.BodyId; _ = Index(input.BodyId);
            Bound(input.Impulse, 32 * S); Bound(input.WorldOffset, 16 * S);
        }
        var candidate = (FreeRigidBody[])_bodies.Clone();
        foreach (var input in kicks)
        {
            int index = Index(input.BodyId); var b = candidate[index];
            b = b with
            {
                Velocity = b.Velocity + input.Impulse / Fix64.FromRaw(b.Definition.MassRaw),
                AngularMomentum = b.AngularMomentum + PhysicsVector3.Cross(input.WorldOffset, input.Impulse)
            };
            Validate(b); candidate[index] = b;
        }
        var clamps = new AngularClampTracker();
        foreach (var input in forces) RigidAngularLimit.ValidateTorque(new(candidate[Index(input.BodyId)]), input.Torque);
        int forceIndex = 0;
        for (int i = 0; i < candidate.Length; i++)
        {
            var b = candidate[i]; var force = PhysicsVector3.Zero; var torque = PhysicsVector3.Zero;
            if (forceIndex < forces.Length && forces[forceIndex].BodyId == b.Definition.Id)
            { force = forces[forceIndex].Force; torque = forces[forceIndex].Torque; forceIndex++; }
            var acceleration = force / Fix64.FromRaw(b.Definition.MassRaw);
            for (int substep = 0; substep < 4; substep++)
            {
                b = AdvanceSubstep(b, acceleration, torque, clamps);
            }
            candidate[i] = b;
        }
        _bodies = candidate; Tick++; LastStatistics = clamps.Result;
    }

    private int Index(uint id)
    {
        int lo = 0, hi = _bodies.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2; uint candidate = _bodies[mid].Definition.Id;
            if (candidate == id) return mid;
            if (candidate < id) lo = mid + 1; else hi = mid - 1;
        }
        throw new RigidBodyException("RIGID_UNKNOWN_BODY");
    }

    internal static RigidBodyException AngularSpeedError(FreeRigidBody body, PhysicsVector3 omega, string profile) =>
        new("RIGID_ANGULAR_SPEED", $"body={body.Definition.Id}; actualRaw={omega.LengthRaw()}; maximumRaw={16 * S}; maximum=16 rad/s; omegaRaw=({omega.XRaw},{omega.YRaw},{omega.ZRaw}); profile={profile}; authored input exceeds the angular speed limit; reduce input momentum, offset or torque");

    private static void ValidateDefinition(RigidBodyDefinition d)
    {
        if (d.Id == 0 || d.MassRaw < S || d.MassRaw > 16 * S) throw new RigidBodyException("RIGID_DEFINITION");
        static bool Extent(long x) => x >= S / 8 && x <= 8 * S;
        if (!Extent(d.Dimensions.XRaw) || (d.Shape == RigidShape.Sphere
            ? d.Dimensions.YRaw != 0 || d.Dimensions.ZRaw != 0
            : d.Shape != RigidShape.Box || !Extent(d.Dimensions.YRaw) || !Extent(d.Dimensions.ZRaw)))
            throw new RigidBodyException("RIGID_DEFINITION");
    }
    private static void Bound(PhysicsVector3 v, long maximum)
    {
        if (v.XRaw < -maximum || v.XRaw > maximum || v.YRaw < -maximum || v.YRaw > maximum || v.ZRaw < -maximum || v.ZRaw > maximum)
            throw new RigidBodyException("RIGID_BOUNDS");
    }
    internal static void Validate(FreeRigidBody b, bool validateAngularSpeed = true)
    {
        ValidateDefinition(b.Definition); Bound(b.Position, 1024 * S); Bound(b.Velocity, 32 * S); Bound(b.AngularMomentum, 4096 * S);
        PhysicsMatrix3 rotation;
        try
        {
            rotation = b.Orientation.ToMatrix3();
            if (b.Orientation != b.Orientation.Canonicalize()) throw new RigidBodyException("RIGID_ORIENTATION");
        }
        catch (ArgumentException) { throw new RigidBodyException("RIGID_ORIENTATION"); }
        if (!validateAngularSpeed || b.AngularMomentum == default) return;
        // The accepted definition guarantees strictly positive principal
        // inertias. Reuse the validated matrix and preserve both roundings.
        var inverse = BodyInverseInertia(b.Definition);
        var omega = b.Definition.Shape == RigidShape.Sphere
            ? b.AngularMomentum * Fix64.FromRaw(inverse.XRaw)
            : rotation.Transform(PhysicsMatrix3.Diagonal(inverse.XRaw, inverse.YRaw, inverse.ZRaw)
                .Transform(rotation.Transpose().Transform(b.AngularMomentum)));
        // Nearest integer sqrt(n) <= L iff n <= L^2 + L. Keep the
        // original failing length calculation (including its overflow).
        if (RigidAngularLimit.Exceeds(omega)) throw AngularSpeedError(b, omega, "free-rigid");
    }

    internal static FreeRigidBody AdvanceSubstep(FreeRigidBody b, PhysicsVector3 acceleration, PhysicsVector3 torque, AngularClampTracker clamps)
    {
        b = b with
        {
            Position = b.Position + b.Velocity * H + acceleration * HalfHSquared,
            Velocity = b.Velocity + acceleration * H,
            AngularMomentum = b.AngularMomentum + torque * H
        };
        b = RigidAngularLimit.Finish(new(b), clamps).State;
        var omega = AngularVelocity(b);
        var derivative = new PhysicsQuaternion(omega.XRaw, omega.YRaw, omega.ZRaw, 0) * b.Orientation;
        var q = b.Orientation + derivative * HalfH;
        if (!q.TryNormalize(out q)) throw new RigidBodyException("RIGID_ORIENTATION");
        b = RigidAngularLimit.Finish(new(b with { Orientation = q.Canonicalize() }), clamps).State;
        Validate(b); return b;
    }

    public byte[] Save()
    {
        byte[] bytes = new byte[56 + _bodies.Length * 144 + 32]; var payload = bytes.AsSpan(0, bytes.Length - 32);
        Magic.CopyTo(payload); BinaryPrimitives.WriteUInt32LittleEndian(payload[8..], 1); Fingerprint.CopyTo(payload[12..]);
        BinaryPrimitives.WriteInt64LittleEndian(payload[44..], Tick); BinaryPrimitives.WriteUInt32LittleEndian(payload[52..], (uint)_bodies.Length);
        int offset = 56;
        foreach (var body in _bodies)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload[offset..], body.Definition.Id); offset += 4;
            BinaryPrimitives.WriteUInt32LittleEndian(payload[offset..], (uint)body.Definition.Shape); offset += 4;
            WriteRaw(payload, ref offset, body.Definition.MassRaw);
            WriteVector(payload, ref offset, body.Definition.Dimensions); WriteVector(payload, ref offset, body.Position); WriteVector(payload, ref offset, body.Velocity);
            WriteRaw(payload, ref offset, body.Orientation.XRaw); WriteRaw(payload, ref offset, body.Orientation.YRaw);
            WriteRaw(payload, ref offset, body.Orientation.ZRaw); WriteRaw(payload, ref offset, body.Orientation.WRaw);
            WriteVector(payload, ref offset, body.AngularMomentum);
        }
        SHA256.HashData(payload, bytes.AsSpan(bytes.Length - 32)); return bytes;
    }

    public static FreeRigidBodyWorld Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 88 || !bytes[..8].SequenceEqual(Magic) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 1
            || !bytes.Slice(12, 32).SequenceEqual(Fingerprint)) throw new RigidBodyException("RIGID_SNAPSHOT_FORMAT");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(bytes[52..]);
        long tick = BinaryPrimitives.ReadInt64LittleEndian(bytes[44..]);
        if (count > MaximumBodies || tick < 0 || bytes.Length != 88 + (int)count * 144) throw new RigidBodyException("RIGID_SNAPSHOT_FORMAT");
        Span<byte> digest = stackalloc byte[32]; SHA256.HashData(bytes[..^32], digest);
        if (!digest.SequenceEqual(bytes[^32..])) throw new RigidBodyException("RIGID_SNAPSHOT_HASH");
        var bodies = new FreeRigidBody[count]; int offset = 56; uint previous = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]); offset += 4;
            var shape = (RigidShape)BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]); offset += 4;
            var definition = new RigidBodyDefinition(id, shape, ReadRaw(bytes, ref offset), ReadVector(bytes, ref offset));
            var position = ReadVector(bytes, ref offset); var velocity = ReadVector(bytes, ref offset);
            var q = new PhysicsQuaternion(ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset));
            var body = new FreeRigidBody(definition, position, velocity, q, ReadVector(bytes, ref offset));
            if (id <= previous) throw new RigidBodyException("RIGID_SNAPSHOT_ORDER"); previous = id;
            Validate(body); bodies[i] = body;
        }
        return new FreeRigidBodyWorld(bodies) { Tick = tick };
    }

    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        if (!_bodies.Select(x => x.Definition).SequenceEqual(candidate._bodies.Select(x => x.Definition)))
            throw new RigidBodyException("RIGID_SNAPSHOT_TOPOLOGY");
        _bodies = candidate._bodies; Tick = candidate.Tick;
        LastStatistics = default;
    }
    private static void WriteRaw(Span<byte> bytes, ref int offset, long value)
    { BinaryPrimitives.WriteInt64LittleEndian(bytes[offset..], value); offset += 8; }
    private static void WriteVector(Span<byte> bytes, ref int offset, PhysicsVector3 value)
    { WriteRaw(bytes, ref offset, value.XRaw); WriteRaw(bytes, ref offset, value.YRaw); WriteRaw(bytes, ref offset, value.ZRaw); }
    private static long ReadRaw(ReadOnlySpan<byte> bytes, ref int offset)
    { long value = BinaryPrimitives.ReadInt64LittleEndian(bytes[offset..]); offset += 8; return value; }
    private static PhysicsVector3 ReadVector(ReadOnlySpan<byte> bytes, ref int offset) => new(ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset), ReadRaw(bytes, ref offset));
}
