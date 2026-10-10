using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string FrontLoadedBoxVelocityContractId = "physics-discrete-ownedbox-plane-nojoint-noccd-nosleep-nokin-nomesh-sub4-velocity4-2-2-2-position16-explicit-v1";
    public const int FrontLoadedBoxVelocityFirstSubstepIterations = 4;
    public const int FrontLoadedBoxVelocityLaterSubstepIterations = 2;
    public const int FrontLoadedBoxVelocityTotalIterationBudget = FrontLoadedBoxVelocityFirstSubstepIterations + 3 * FrontLoadedBoxVelocityLaterSubstepIterations;
    public const int MaximumFrontLoadedBoxVelocitySnapshotBytes = MaximumScaleSnapshotBytes + 80;
    public const int MaximumLargeFrontLoadedBoxVelocitySnapshotBytes = MaximumLargeScaleSnapshotBytes + 80;
    private static readonly byte[] FrontLoadedBoxVelocityFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(FrontLoadedBoxVelocityContractId));
    private bool _frontLoadedBoxVelocityEnabled;
    public bool FrontLoadedBoxVelocityEnabled => _frontLoadedBoxVelocityEnabled;
    /// <summary>Selected velocity iteration upper budget across four substeps of the last successful mode Tick. This is not an actual row or iteration execution count. Zero for other modes and after Load/Restore; not saved.</summary>
    public int LastFrontLoadedBoxVelocityIterationBudget { get; private set; }

    /// <summary>
    /// Explicit trial for owned Box geometry and fixed Plane contacts without Joint,
    /// CCD, Sleep, Mesh or kinematic/controller execution. Keeps four substeps and
    /// sixteen position iterations, with fixed velocity iteration budgets [4,2,2,2].
    /// Enable only at Tick0; raw results can differ from the twelve-iteration default.
    /// </summary>
    public RigidDynamicsWorld WithFrontLoadedBoxVelocity()
    {
        if (Tick != 0) throw new RigidBodyException("FRONT_BOX_VELOCITY_INITIAL_TICK");
        // Ownership copies reset transient cursors; reject execution on the source.
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0
            || _kinematicStepMoving is not null)
            throw new RigidBodyException("FRONT_BOX_VELOCITY_PROFILE_UNSUPPORTED");
        var candidate = new RigidDynamicsWorld(this) { _frontLoadedBoxVelocityEnabled = true };
        candidate.ValidateFrontLoadedBoxVelocityProfile();
        _ = candidate.Save();
        return candidate;
    }

    private void ValidateFrontLoadedBoxVelocityProfile()
    {
        if (!_frontLoadedBoxVelocityEnabled) return;
        if (_joints.Length != 0 || _jointStates.Length != 0 || _continuousBodies.Length != 0
            || ContactManifoldCcdProfile || _sleepSettings is not null || _sleepStates.Length != 0
            || _meshes.Length != 0 || _kinematicBodies.Length != 0 || _pendingKinematicTargets.Length != 0
            || _stabilizationV19Enabled || _jointTypesProfileEnabled || _convergedBoxPosition16Enabled
            || _discreteJointPosition64Enabled || _convergedJointPosition64Enabled || _coupledJointPosition64Enabled
            || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0)
            throw new RigidBodyException("FRONT_BOX_VELOCITY_PROFILE_UNSUPPORTED");
        foreach (var body in _bodies)
        {
            var geometry = body.Geometry;
            if (body.State.Definition.Shape != RigidShape.Box || geometry is null
                || geometry.ShapeKind != RigidGeometryKind.Box || geometry.Hull is not null || geometry.ChildSpan.Length != 0
                || body.IsKinematic || body.KinematicYawRateRaw != 0 || body.KinematicAngularVelocity != default
                || body.CoupledControllerContext)
                throw new RigidBodyException("FRONT_BOX_VELOCITY_PROFILE_UNSUPPORTED");
        }
    }

    private int VelocityIterationBudget(int substep) => !_frontLoadedBoxVelocityEnabled ? VelocityIterations
        : substep == 0 ? FrontLoadedBoxVelocityFirstSubstepIterations : FrontLoadedBoxVelocityLaterSubstepIterations;

    private void PreserveFrontLoadedBoxVelocity(RigidDynamicsWorld candidate)
    {
        candidate._frontLoadedBoxVelocityEnabled = _frontLoadedBoxVelocityEnabled;
        candidate.ValidateFrontLoadedBoxVelocityProfile();
    }

    private byte[] SaveFrontLoadedBoxVelocity()
    {
        ValidateFrontLoadedBoxVelocityProfile();
        var inner = new RigidDynamicsWorld(this) { _frontLoadedBoxVelocityEnabled = false };
        var nested = inner.Save();
        int capacity = LargeScaleProfileEnabled ? MaximumLargeFrontLoadedBoxVelocitySnapshotBytes : MaximumFrontLoadedBoxVelocitySnapshotBytes;
        if (nested.Length > capacity - 80) throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_SIZE");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYBFV01"u8); writer.Write(1u); writer.Write(FrontLoadedBoxVelocityFingerprint);
        writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray();
        if (payload.Length + 32 > capacity) throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    private static RigidDynamicsWorld LoadFrontLoadedBoxVelocity(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 80 || bytes.Length > MaximumLargeFrontLoadedBoxVelocitySnapshotBytes)
            throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))
            throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYBFV01"u8) || reader.UInt() != 1
            || !reader.Bytes(32).SequenceEqual(FrontLoadedBoxVelocityFingerprint))
            throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_FORMAT");
        int length = reader.Count(MaximumLargeScaleSnapshotBytes);
        if (reader.Remaining != length) throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_SIZE");
        var nested = reader.Bytes(length);
        if (IsFrontLoadedBoxVelocitySnapshot(nested) || IsConvergedBoxPosition16Snapshot(nested) || IsJointPosition64Snapshot(nested))
            throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_NESTED");
        var world = Load(nested);
        int capacity = world.LargeScaleProfileEnabled ? MaximumLargeFrontLoadedBoxVelocitySnapshotBytes : MaximumFrontLoadedBoxVelocitySnapshotBytes;
        if (bytes.Length > capacity) throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_SIZE");
        world._frontLoadedBoxVelocityEnabled = true;
        world.ValidateFrontLoadedBoxVelocityProfile();
        if (!world.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("FRONT_BOX_VELOCITY_SNAPSHOT_CANONICAL");
        return world;
    }

    private static bool IsFrontLoadedBoxVelocitySnapshot(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYBFV01"u8);
}
