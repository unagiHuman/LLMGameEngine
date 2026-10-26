using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

public sealed partial class BatchedRigidWorld
{
    public const int MaximumSnapshotBytes = 32 * 1024 * 1024;
    private const string LegacyContractId = "physics-batched-local-q32-bias-softness-sub4-v1-experimental";
    private const string LegacyContractIdV2 = "physics-batched-block-color-swept-q32-v2-experimental";
    private const string LegacyContractIdV3 = "physics-batched-speculative-manifold-q32-v3-experimental";
    private const string LegacyContractIdV4 = "physics-batched-surface-friction-q32-v4-experimental";
    private static byte[] Fingerprint => ContractFingerprint(ContractId);
    private static byte[] VersionFingerprint(int version) => ContractFingerprint(version switch
    { 1 => LegacyContractId, 2 => LegacyContractIdV2, 3 => LegacyContractIdV3, 4 => LegacyContractIdV4, _ => ContractId });
    private static byte[] ContractFingerprint(string contract) => SHA256.HashData(Encoding.UTF8.GetBytes(contract + "|" + Fix64.ContractId
        + "|" + PhysicsMath.ContractId + "|" + PhysicsQuaternion.ContractId + "|" + RigidShapeCollision.ContractId
        + "|" + RigidCollision.ContractId + "|" + RigidJointSolver.ContractId));

    /// <summary>Complete new-backend authority, including contact and Joint warm state; derived scratch is excluded.</summary>
    public byte[] Save()
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _accepted.RefreshAdapter();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("BATCHQ01"u8); writer.Write(_snapshotVersion);
        writer.Write(VersionFingerprint(_snapshotVersion)); writer.Write(Tick);
        writer.Write(_settings.Substeps); writer.Write(_settings.VelocityIterations);
        writer.Write(_settings.CorrectionFractionRaw); writer.Write(_settings.SoftnessRaw); writer.Write(_settings.MaximumRecoverySpeedRaw);
        writer.Write(_settings.FrictionRaw); writer.Write(_settings.RestitutionRaw);
        if (_snapshotVersion >= 2)
        {
            writer.Write((int)_settings.JointSolveMode); writer.Write((int)_settings.ConstraintSchedule); writer.Write((int)_settings.CollisionMode);
        }
        if (_snapshotVersion >= 4) writer.Write((int)_settings.ContactSolveMode);
        WriteVector(writer, _gravity);
        writer.Write(_accepted.Count); writer.Write(_planes.Length); writer.Write(_joints.Length);
        foreach (var body in _accepted.Adapter)
        {
            var state = body.State; var definition = state.Definition;
            writer.Write(definition.Id); writer.Write((uint)definition.Shape); writer.Write(definition.MassRaw); WriteVector(writer, definition.Dimensions);
            WriteVector(writer, state.Position); WriteVector(writer, state.Velocity);
            writer.Write(state.Orientation.XRaw); writer.Write(state.Orientation.YRaw); writer.Write(state.Orientation.ZRaw); writer.Write(state.Orientation.WRaw);
            WriteVector(writer, state.AngularMomentum); writer.Write(body.IsStatic ? (byte)1 : (byte)0);
            writer.Write(body.Geometry is null ? 0u : (uint)body.Geometry.ShapeKind);
            if (body.Geometry is { } geometry) WriteVector(writer, geometry.Dimensions);
        }
        foreach (var plane in _planes) { writer.Write(plane.Id); WriteVector(writer, plane.Normal); writer.Write(plane.OffsetRaw); }
        foreach (var joint in _joints)
        {
            writer.Write(joint.Id); writer.Write((uint)joint.Kind); writer.Write(joint.BodyA); writer.Write(joint.BodyB);
            WriteVector(writer, joint.LocalAnchorA); WriteVector(writer, joint.LocalAnchorB); WriteVector(writer, joint.LocalAxisA);
            WriteVector(writer, joint.LocalAxisB); WriteVector(writer, joint.LocalReferenceA); WriteVector(writer, joint.LocalReferenceB);
            writer.Write(joint.LowerAngleRaw); writer.Write(joint.UpperAngleRaw); writer.Write(joint.MotorSpeedRaw); writer.Write(joint.MaximumMotorTorqueRaw);
            writer.Write(joint.LimitEnabled ? (byte)1 : (byte)0); writer.Write(joint.MotorEnabled ? (byte)1 : (byte)0);
        }
        _acceptedSolver.WriteState(writer); writer.Flush();
        if (stream.Length > MaximumSnapshotBytes - 32) throw new RigidBodyException("BATCHED_SNAPSHOT_CAPACITY");
        var payload = stream.ToArray(); var result = new byte[payload.Length + 32]; payload.CopyTo(result, 0);
        SHA256.HashData(payload).CopyTo(result, payload.Length); return result;
    }

    public static BatchedRigidWorld Load(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is < 168 or > MaximumSnapshotBytes
            || !SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length - 32)))
            throw new RigidBodyException("BATCHED_SNAPSHOT_HASH");
        try
        {
            // Own the caller bytes; no retained mutable input or lazy reader escapes.
            using var stream = new MemoryStream(bytes.AsSpan(0, bytes.Length - 32).ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (!reader.ReadBytes(8).AsSpan().SequenceEqual("BATCHQ01"u8)) throw new RigidBodyException("BATCHED_SNAPSHOT_VERSION");
            int version = reader.ReadInt32();
            if (version is not (1 or 2 or 3 or 4 or 5) || !reader.ReadBytes(32).AsSpan().SequenceEqual(VersionFingerprint(version)))
                throw new RigidBodyException("BATCHED_SNAPSHOT_VERSION");
            long tick = reader.ReadInt64(); if (tick < 0) throw new RigidBodyException("BATCHED_SNAPSHOT_TICK");
            var settings = new BatchedSolverSettings { Substeps = reader.ReadInt32(), VelocityIterations = reader.ReadInt32(),
                CorrectionFractionRaw = reader.ReadInt64(), SoftnessRaw = reader.ReadInt64(), MaximumRecoverySpeedRaw = reader.ReadInt64(),
                FrictionRaw = reader.ReadInt64(), RestitutionRaw = reader.ReadInt64(), JointSolveMode = BatchedJointSolveMode.ScalarRows };
            if (version >= 2) settings = settings with { JointSolveMode = (BatchedJointSolveMode)reader.ReadInt32(),
                ConstraintSchedule = (BatchedConstraintSchedule)reader.ReadInt32(), CollisionMode = (BatchedCollisionMode)reader.ReadInt32() };
            if (version >= 4) settings = settings with { ContactSolveMode = (BatchedContactSolveMode)reader.ReadInt32() };
            settings.Validate(); var gravity = ReadVector(reader);
            if (version < 3 && settings.CollisionMode == BatchedCollisionMode.SpeculativeManifold)
                throw new RigidBodyException("BATCHED_SNAPSHOT_MODE");
            int bodyCount = ReadCount(reader, MaximumBodies), planeCount = ReadCount(reader, RigidContactWorld.MaximumPlanes), jointCount = ReadCount(reader, MaximumJoints);
            if ((long)bodyCount * 149 + (long)planeCount * 36 + (long)jointCount * 194 > stream.Length - stream.Position)
                throw new RigidBodyException("BATCHED_SNAPSHOT_COUNTS");
            var bodies = new ContactBody[bodyCount]; uint previous = 0;
            for (int i = 0; i < bodies.Length; i++)
            {
                uint id = ReadOrderedId(reader, ref previous); var shape = (RigidShape)reader.ReadUInt32(); long mass = reader.ReadInt64(); var dimensions = ReadVector(reader);
                var position = ReadVector(reader); var velocity = ReadVector(reader);
                var orientation = new PhysicsQuaternion(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
                var momentum = ReadVector(reader); bool isStatic = ReadFlag(reader); var kind = (RigidGeometryKind)reader.ReadUInt32();
                RigidGeometry? geometry = kind == 0 ? null : new(kind, ReadVector(reader));
                if (orientation != orientation.Canonicalize()) throw new RigidBodyException("BATCHED_SNAPSHOT_ORIENTATION");
                bodies[i] = new(new(new(id, shape, mass, dimensions), position, velocity, orientation, momentum), isStatic, geometry);
            }
            var planes = new RigidPlane[planeCount]; previous = 0;
            for (int i = 0; i < planes.Length; i++) planes[i] = new(ReadOrderedId(reader, ref previous), ReadVector(reader), reader.ReadInt64());
            var joints = new JointDefinition[jointCount]; previous = 0;
            for (int i = 0; i < joints.Length; i++)
                joints[i] = new(ReadOrderedId(reader, ref previous), (JointKind)reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(),
                    ReadVector(reader), ReadVector(reader), ReadVector(reader), ReadVector(reader), ReadVector(reader), ReadVector(reader),
                    reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(), ReadFlag(reader), ReadFlag(reader));
            var world = new BatchedRigidWorld(bodies, planes, joints, gravity, settings);
            world._acceptedSolver.ReadState(reader);
            if (stream.Position != stream.Length) throw new RigidBodyException("BATCHED_SNAPSHOT_TRAILING");
            world.Tick = tick; world._snapshotVersion = version; return world;
        }
        catch (EndOfStreamException) { throw new RigidBodyException("BATCHED_SNAPSHOT_TRUNCATED"); }
    }

    private static int ReadCount(BinaryReader reader, int maximum)
    { int count = reader.ReadInt32(); if (count < 0 || count > maximum) throw new RigidBodyException("BATCHED_SNAPSHOT_COUNT"); return count; }
    private static uint ReadOrderedId(BinaryReader reader, ref uint previous)
    { uint id = reader.ReadUInt32(); if (id <= previous) throw new RigidBodyException("BATCHED_SNAPSHOT_ID"); previous = id; return id; }
    private static bool ReadFlag(BinaryReader reader)
        => reader.ReadByte() switch { 0 => false, 1 => true, _ => throw new RigidBodyException("BATCHED_SNAPSHOT_FLAG") };
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static PhysicsVector3 ReadVector(BinaryReader reader) => new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
}
