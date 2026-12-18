using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    private static readonly byte[] Magic = "PHYDYN01"u8.ToArray();
    private static byte[] Fingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + RigidFrictionSolver.ContractId + "|" + RigidJointSolver.ContractId + "|" + RigidSweep.ContractId + "|" + RigidContactWorld.ContractId + "|" + PhysicsMath.ContractId + "|" + PhysicsQuaternion.ContractId));
    public byte[] Save() => _convergedBoxPosition16Enabled ? SaveConvergedBoxPosition16() : _discreteJointPosition64Enabled ? SaveDiscreteJointPosition64() : ScaleProfileEnabled ? SaveScale() : _jointTypesProfileEnabled ? SaveJointTypes() : _materialProfileEnabled ? SaveMaterials() : SaveWithoutMaterials();
    private byte[] SaveWithoutMaterials()
        => _stabilizationV19Enabled ? SaveStabilizationV19() : ContactManifoldCcdProfile ? SaveContactManifoldCcd() : SaveLegacyProfile();
    private byte[] SaveLegacyProfile() => KinematicProfile ? SaveKinematics() : SaveWithoutKinematics();
    private byte[] SaveWithoutKinematics() => _collision is not null ? SaveCollision() : SaveWithoutCollision();
    private byte[] SaveWithoutCollision() => _meshes.Length != 0 ? SaveMeshes() : SaveWithoutMesh();
    private byte[] SaveWithoutMesh() => ExtendedProfile ? SaveActivity() : SaveBaseline();
    private byte[] SaveBaseline()
    {
        if (_bodies.Any(b => b.Geometry is not null)) return SaveShapes();
        // A strict v0 nested snapshot owns body/plane authoring; this outer format
        // owns the new solver settings, hidden accumulators, CCD and Tick.
        var nested = new RigidContactWorld(_bodies, _planes, new(_settings.Gravity, _settings.RestitutionRaw)).Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(Magic); writer.Write(1u); writer.Write(Fingerprint); writer.Write(Tick);
        writer.Write(_settings.FrictionRaw); writer.Write(_settings.WarmStart ? (byte)1 : (byte)0);
        writer.Write(nested.Length); writer.Write(_joints.Length); writer.Write(_continuousBodies.Length); writer.Write(_cache.Length); writer.Write(nested);
        foreach (var j in _joints)
        {
            writer.Write(j.Id); writer.Write((uint)j.Kind); writer.Write(j.BodyA); writer.Write(j.BodyB);
            Write(writer, j.LocalAnchorA); Write(writer, j.LocalAnchorB); Write(writer, j.LocalAxisA); Write(writer, j.LocalAxisB); Write(writer, j.LocalReferenceA); Write(writer, j.LocalReferenceB);
            writer.Write(j.LowerAngleRaw); writer.Write(j.UpperAngleRaw); writer.Write(j.MotorSpeedRaw); writer.Write(j.MaximumMotorTorqueRaw);
            writer.Write(j.LimitEnabled ? (byte)1 : (byte)0); writer.Write(j.MotorEnabled ? (byte)1 : (byte)0);
        }
        foreach (var s in _jointStates)
        { writer.Write(s.JointId); Write(writer, s.LinearImpulse); Write(writer, s.AlignmentImpulse); writer.Write(s.LimitImpulseRaw); writer.Write(s.MotorImpulseRaw); }
        foreach (uint id in _continuousBodies) writer.Write(id);
        foreach (var p in _cache)
        {
            writer.Write(p.BodyA); writer.Write(p.BodyB); writer.Write(p.FeatureId); Write(writer, p.LocalAnchorA); Write(writer, p.LocalAnchorB); Write(writer, p.Normal);
            writer.Write(p.NormalImpulseRaw); Write(writer, p.TangentImpulse);
        }
        writer.Flush(); var payload = stream.ToArray(); return [.. payload, .. SHA256.HashData(payload)];
    }
    private static void Write(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private ref struct DynamicsReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _remaining = bytes;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new RigidBodyException("DYNAMICS_SNAPSHOT_FORMAT");
            var value = _remaining[..count]; _remaining = _remaining[count..]; return value;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal int Count(int max) { uint c = UInt(); if (c > max) throw new RigidBodyException("DYNAMICS_SNAPSHOT_COUNT"); return (int)c; }
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new RigidBodyException("DYNAMICS_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
    }
    [ThreadStatic] private static int _snapshotLoadDepth;
    public static RigidDynamicsWorld Load(ReadOnlySpan<byte> bytes)
    {
        // Explicit position modes are outermost complete profiles. Reject before
        // recursively decoding an old wrapper containing either position envelope.
        if (_snapshotLoadDepth != 0 && IsJointPosition64Snapshot(bytes))
            throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_NESTED");
        if (_snapshotLoadDepth != 0 && IsConvergedBoxPosition16Snapshot(bytes))
            throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_NESTED");
        _snapshotLoadDepth++;
        try { return LoadProfiles(bytes); }
        finally { _snapshotLoadDepth--; }
    }
    private static RigidDynamicsWorld LoadProfiles(ReadOnlySpan<byte> bytes)
    {
        if(IsConvergedBoxPosition16Snapshot(bytes))return LoadConvergedBoxPosition16(bytes);
        if(IsJointPosition64Snapshot(bytes))return LoadDiscreteJointPosition64(bytes);
        if(IsScaleSnapshot(bytes))return LoadScale(bytes);
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYJNT28"u8))return LoadJointTypes(bytes);
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYMTL27"u8))return LoadMaterials(bytes);
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYSTB19"u8))return LoadStabilizationV19(bytes);
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYPAT13"u8))return LoadContactManifoldCcd(bytes);
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYKIN08"u8))return LoadKinematics(bytes);
        return LoadWithoutKinematics(bytes,null);
    }
    private static RigidDynamicsWorld LoadWithoutKinematics(ReadOnlySpan<byte> bytes,KinematicBodyMode[]? kinematics)
    {
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYKIN08"u8))throw new RigidBodyException("KINEMATIC_SNAPSHOT_NESTED");
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYQRY07"u8))return LoadCollision(bytes,kinematics);
        return LoadWithoutCollision(bytes,null,kinematics);
    }
    private static RigidDynamicsWorld LoadWithoutCollision(ReadOnlySpan<byte> bytes, RigidCollisionConfiguration? collision,KinematicBodyMode[]? kinematics=null)
    {
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYQRY07"u8)) throw new RigidBodyException("FILTER_SNAPSHOT_NESTED");
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYMESH5"u8)) return LoadMeshes(bytes, true, collision,kinematics);
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYMESH6"u8)) return LoadMeshes(bytes, false, collision,kinematics);
        return LoadCore(bytes, null, collision,kinematics);
    }
    private static RigidDynamicsWorld LoadCore(ReadOnlySpan<byte> bytes, RigidStaticMeshCollider[]? meshContext, RigidCollisionConfiguration? collision = null,KinematicBodyMode[]? kinematics=null)
    {
        if (IsScaleSnapshot(bytes)) throw new RigidBodyException("WORLD_SCALE_LEGACY_NESTED");
        if (bytes.Length >= 8 && (bytes[..8].SequenceEqual("PHYMESH5"u8) || bytes[..8].SequenceEqual("PHYMESH6"u8))) throw new RigidBodyException("MESH_SNAPSHOT_NESTED");
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYQRY07"u8)) throw new RigidBodyException("FILTER_SNAPSHOT_NESTED");
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYACT03"u8)) return LoadActivity(bytes, meshContext, collision,kinematics);
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYCCD04"u8)) return LoadActivity(bytes, meshContext, collision,kinematics);
        if (bytes.Length >= 8 && (bytes[..8].SequenceEqual("PHYSHAP2"u8) || bytes[..8].SequenceEqual("PHYCVX29"u8) || bytes[..8].SequenceEqual("PHYCVX30"u8))) return LoadShapes(bytes, meshContext, collision,kinematics);
        if(kinematics is not null)throw new RigidBodyException("KINEMATIC_SNAPSHOT_GEOMETRY");
        if (bytes.Length < 325 || bytes.Length > 1100000) throw new RigidBodyException("DYNAMICS_SNAPSHOT_FORMAT");
        Span<byte> digest = stackalloc byte[32]; SHA256.HashData(bytes[..^32], digest);
        if (!digest.SequenceEqual(bytes[^32..])) throw new RigidBodyException("DYNAMICS_SNAPSHOT_HASH");
        var r = new DynamicsReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual(Magic) || r.UInt() != 1 || !r.Bytes(32).SequenceEqual(Fingerprint)) throw new RigidBodyException("DYNAMICS_SNAPSHOT_FORMAT");
        long tick = r.Raw(), friction = r.Raw(); bool warm = r.Flag();
        if (tick < 0) throw new RigidBodyException("DYNAMICS_TICK");
        int nestedLength = r.Count(10072), jointCount = r.Count(MaximumJoints), ccdCount = r.Count(64), cacheCount = r.Count(MaximumCache);
        var nested = RigidContactWorld.Load(r.Bytes(nestedLength));
        if (nested.Tick != 0) throw new RigidBodyException("DYNAMICS_SNAPSHOT_NESTED_TICK");
        // 194 bytes/definition + 68/state + 4/CCD ID + 120/cache point.
        if (r.Remaining != 262 * jointCount + 4 * ccdCount + 120 * cacheCount) throw new RigidBodyException("DYNAMICS_SNAPSHOT_FORMAT");
        var joints = new JointDefinition[jointCount]; uint previous = 0;
        for (int i = 0; i < jointCount; i++)
        {
            uint id = r.UInt(); if (id <= previous) throw new RigidBodyException("DYNAMICS_SNAPSHOT_ORDER"); previous = id;
            var kind = (JointKind)r.UInt(); uint a = r.UInt(), b = r.UInt();
            joints[i] = new(id, kind, a, b, r.Vector(), r.Vector(), r.Vector(), r.Vector(), r.Vector(), r.Vector(), r.Raw(), r.Raw(), r.Raw(), r.Raw(), r.Flag(), r.Flag());
        }
        var states = new JointState[jointCount];
        for (int i = 0; i < jointCount; i++) states[i] = new(r.UInt(), r.Vector(), r.Vector(), r.Raw(), r.Raw());
        var continuous = new uint[ccdCount]; previous = 0;
        for (int i = 0; i < ccdCount; i++) { continuous[i] = r.UInt(); if (continuous[i] <= previous) throw new RigidBodyException("DYNAMICS_SNAPSHOT_ORDER"); previous = continuous[i]; }
        var cache = new PersistentContact[cacheCount];
        for (int i = 0; i < cacheCount; i++) cache[i] = new(r.UInt(), r.UInt(), (ulong)r.Raw(), r.Vector(), r.Vector(), r.Vector(), r.Raw(), r.Vector());
        if (r.Remaining != 0) throw new RigidBodyException("DYNAMICS_SNAPSHOT_FORMAT");
        var world = new RigidDynamicsWorld(nested.Bodies, nested.Planes, new(nested.Settings.Gravity, nested.Settings.RestitutionRaw, friction, warm), joints, continuous, meshes: meshContext, collision: collision);
        world.ValidateState(world._bodies, cache, states); world._cache = cache; world._jointStates = states; world.Tick = tick;
        return world;
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        if (_convergedBoxPosition16Enabled != candidate._convergedBoxPosition16Enabled)
            throw new RigidBodyException("DYNAMICS_SNAPSHOT_TOPOLOGY");
        if (_discreteJointPosition64Enabled != candidate._discreteJointPosition64Enabled || _convergedJointPosition64Enabled != candidate._convergedJointPosition64Enabled || _coupledJointPosition64Enabled != candidate._coupledJointPosition64Enabled || _scaleProfile != candidate._scaleProfile || _jointTypesProfileEnabled != candidate._jointTypesProfileEnabled || _materialProfileEnabled != candidate._materialProfileEnabled || !_materialBindings.SequenceEqual(candidate._materialBindings) || _stabilizationV19Enabled != candidate._stabilizationV19Enabled || ContactManifoldCcdProfile != candidate.ContactManifoldCcdProfile || !_kinematicBodies.SequenceEqual(candidate._kinematicBodies) || (_collision is null) != (candidate._collision is null) || _collision is not null && !_collision.Same(candidate._collision!) || _settings != candidate._settings || _sleepSettings != candidate._sleepSettings || !_planes.SequenceEqual(candidate._planes) || !_meshes.SequenceEqual(candidate._meshes) || !_joints.SequenceEqual(candidate._joints) || !_continuousBodies.SequenceEqual(candidate._continuousBodies)
            || !_bodies.Select(Topology).SequenceEqual(candidate._bodies.Select(Topology))) throw new RigidBodyException("DYNAMICS_SNAPSHOT_TOPOLOGY");
        _planeContactRows = null;
        _bodies = candidate._bodies; _jointStates = candidate._jointStates; _cache = candidate._cache; _sleepStates=candidate._sleepStates; _triggerPairs=candidate._triggerPairs; _pendingKinematicTargets=candidate._pendingKinematicTargets; Tick = candidate.Tick;
        LastStatistics = default;
        ClearRagdollSnapshotReceipt();
        ClearIdleTickProof();
    }
    private static (RigidBodyDefinition, bool, PhysicsVector3, PhysicsQuaternion, RigidGeometry?) Topology(ContactBody b) =>
        (b.State.Definition, b.IsStatic, b.IsStatic && !b.IsKinematic ? b.State.Position : default, b.IsStatic ? b.State.Orientation : default, b.Geometry);
}
