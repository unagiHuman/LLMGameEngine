using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string DiscreteJointPosition64ContractId = "physics-discrete-ballhinge-position64-existing-schur32-sequentialfallback-postpose-limitwarm-refresh-fixed-residuals-v1";
    public const int MaximumDiscreteJointPositionSnapshotBytes = MaximumScaleSnapshotBytes + 80;
    private bool _discreteJointPosition64Enabled;
    public bool DiscreteJointPosition64Enabled => _discreteJointPosition64Enabled;
    private static readonly byte[] DiscreteJointPositionFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(DiscreteJointPosition64ContractId));
    /// <summary>
    /// Explicit opt-in to 64 position iterations for discrete primitive Ball/Hinge chains.
    /// Velocity iterations, 32-row projection capacity and every residual/body bound stay unchanged.
    /// The old default retains 16 iterations and its exact snapshot bytes. Enable only at Tick0.
    /// </summary>
    public RigidDynamicsWorld WithDiscreteJointPosition64()
    {
        if (Tick != 0) throw new RigidBodyException("JOINT_POSITION64_INITIAL_TICK");
        var candidate = new RigidDynamicsWorld(this) { _discreteJointPosition64Enabled = true };
        candidate.ValidateDiscreteJointPosition64();
        _ = candidate.Save(); return candidate;
    }
    private void ValidateDiscreteJointPosition64()
    {
        if (!_discreteJointPosition64Enabled) return;
        if (_joints.Length == 0 || _joints.Any(j => j.Kind is not JointKind.BallSocket and not JointKind.Hinge)
            || _continuousBodies.Length != 0 || ContactManifoldCcdProfile || KinematicProfile || _sleepSettings is not null
            || _stabilizationV19Enabled || _jointTypesProfileEnabled || _meshes.Length != 0
            || _bodies.Any(b => b.Geometry?.ShapeKind is not RigidGeometryKind.Sphere and not RigidGeometryKind.Box and not RigidGeometryKind.Capsule))
            throw new RigidBodyException("JOINT_POSITION64_PROFILE_UNSUPPORTED");
    }
    private void PreserveDiscreteJointPosition64(RigidDynamicsWorld candidate)
    {
        candidate._discreteJointPosition64Enabled = _discreteJointPosition64Enabled;
        candidate.ValidateDiscreteJointPosition64();
    }
    private byte[] SaveDiscreteJointPosition64()
    {
        ValidateDiscreteJointPosition64();
        var inner = new RigidDynamicsWorld(this) { _discreteJointPosition64Enabled = false };
        var nested = inner.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYJP641"u8); writer.Write(1u); writer.Write(DiscreteJointPositionFingerprint); writer.Write(nested.Length);
        writer.Write(nested); writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumDiscreteJointPositionSnapshotBytes) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadDiscreteJointPosition64(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 80 || bytes.Length > MaximumDiscreteJointPositionSnapshotBytes) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYJP641"u8) || reader.UInt() != 1 || !reader.Bytes(32).SequenceEqual(DiscreteJointPositionFingerprint))
            throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_FORMAT");
        int length = reader.Count(MaximumScaleSnapshotBytes);
        if (reader.Remaining != length) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        var nested = reader.Bytes(length);
        if (nested.Length >= 8 && nested[..8].SequenceEqual("PHYJP641"u8)) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_NESTED");
        var world = Load(nested); world._discreteJointPosition64Enabled = true;
        world.ValidateDiscreteJointPosition64();
        if (!world.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_CANONICAL");
        return world;
    }
}
