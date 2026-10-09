using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string ConvergedBoxPosition16ContractId = "physics-discrete-ownedbox-plane-nojoint-noccd-nosleep-nokin-nomesh-position16-completeiteration-joinedjobs-currentallcontacts-stop3scale8192-finalscale2048-sub4-velocity12-explicit-v1";
    public const long ConvergedBoxPosition16StopResidualRaw = 3 * S / 8192;
    public const int MaximumConvergedBoxPositionSnapshotBytes = MaximumScaleSnapshotBytes + 80;
    public const int MaximumLargeConvergedBoxPositionSnapshotBytes = MaximumLargeScaleSnapshotBytes + 80;
    private static readonly byte[] ConvergedBoxPosition16Fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ConvergedBoxPosition16ContractId));
    private bool _convergedBoxPosition16Enabled;
    public bool ConvergedBoxPosition16Enabled => _convergedBoxPosition16Enabled;
    /// <summary>Actual completed position iterations across four phases of the last successful Box-mode Tick. Zero for other modes and freshly loaded snapshots; not saved.</summary>
    public int LastConvergedBoxPositionIterationCount { get; private set; }

    /// <summary>
    /// Explicit trial for owned Box geometry and fixed Plane contacts, without Joint, CCD,
    /// Sleep, Mesh or kinematic/controller execution. A complete position iteration can
    /// finish a phase only after fresh current contacts satisfy the fixed stop bound.
    /// Keeps four substeps, twelve velocity iterations and a maximum of sixteen position
    /// iterations per phase. Enable only at Tick0; raw results can differ from the old mode.
    /// </summary>
    public RigidDynamicsWorld WithConvergedBoxPosition16()
    {
        if (Tick != 0) throw new RigidBodyException("BOX_POSITION16_INITIAL_TICK");
        // The ownership clone resets transient execution cursors. Check them on
        // the original before cloning so an executing controller cannot lose its policy.
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0
            || _kinematicStepMoving is not null)
            throw new RigidBodyException("BOX_POSITION16_PROFILE_UNSUPPORTED");
        var candidate = new RigidDynamicsWorld(this) { _convergedBoxPosition16Enabled = true };
        candidate.ValidateConvergedBoxPosition16Profile();
        _ = candidate.Save();
        return candidate;
    }

    private void ValidateConvergedBoxPosition16Profile()
    {
        if (!_convergedBoxPosition16Enabled) return;
        if (_joints.Length != 0 || _jointStates.Length != 0 || _continuousBodies.Length != 0
            || ContactManifoldCcdProfile || _sleepSettings is not null || _sleepStates.Length != 0
            || _meshes.Length != 0 || _kinematicBodies.Length != 0 || _pendingKinematicTargets.Length != 0
            || _stabilizationV19Enabled || _jointTypesProfileEnabled
            || _discreteJointPosition64Enabled || _convergedJointPosition64Enabled || _coupledJointPosition64Enabled
            || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0)
            throw new RigidBodyException("BOX_POSITION16_PROFILE_UNSUPPORTED");
        foreach (var body in _bodies)
        {
            var geometry = body.Geometry;
            if (body.State.Definition.Shape != RigidShape.Box || geometry is null
                || geometry.ShapeKind != RigidGeometryKind.Box || geometry.Hull is not null || geometry.ChildSpan.Length != 0
                || body.IsKinematic || body.KinematicYawRateRaw != 0 || body.KinematicAngularVelocity != default
                || body.CoupledControllerContext)
                throw new RigidBodyException("BOX_POSITION16_PROFILE_UNSUPPORTED");
        }
    }

    private void PreserveConvergedBoxPosition16(RigidDynamicsWorld candidate)
    {
        candidate._convergedBoxPosition16Enabled = _convergedBoxPosition16Enabled;
        candidate.ValidateConvergedBoxPosition16Profile();
    }

    private bool CertifyConvergedBoxPosition16(ContactBody[] candidate)
    {
        // Only called after the complete correction iteration and all Job joins.
        // Requery current geometry so new pairs absent from that iteration are included.
        long geometryStarted = StartPositionTiming();
        var contacts = ContactsFor(candidate);
        FinishPositionTiming(geometryStarted, ref _positionGeometryTicks);
        bool certified = true;
        foreach (var contact in contacts)
            if (contact.PenetrationRaw > ConvergedBoxPosition16StopResidualRaw) certified = false;
        return certified;
    }

    private byte[] SaveConvergedBoxPosition16()
    {
        ValidateConvergedBoxPosition16Profile();
        var inner = new RigidDynamicsWorld(this) { _convergedBoxPosition16Enabled = false };
        var nested = inner.Save();
        int capacity = LargeScaleProfileEnabled ? MaximumLargeConvergedBoxPositionSnapshotBytes : MaximumConvergedBoxPositionSnapshotBytes;
        if (nested.Length > capacity - 80) throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_SIZE");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYBPC01"u8); writer.Write(1u); writer.Write(ConvergedBoxPosition16Fingerprint);
        writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray();
        if (payload.Length + 32 > capacity) throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    private static RigidDynamicsWorld LoadConvergedBoxPosition16(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 80 || bytes.Length > MaximumLargeConvergedBoxPositionSnapshotBytes)
            throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))
            throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYBPC01"u8) || reader.UInt() != 1
            || !reader.Bytes(32).SequenceEqual(ConvergedBoxPosition16Fingerprint))
            throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_FORMAT");
        int length = reader.Count(MaximumLargeScaleSnapshotBytes);
        if (reader.Remaining != length) throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_SIZE");
        var nested = reader.Bytes(length);
        if (IsConvergedBoxPosition16Snapshot(nested) || IsJointPosition64Snapshot(nested))
            throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_NESTED");
        var world = Load(nested);
        int capacity = world.LargeScaleProfileEnabled ? MaximumLargeConvergedBoxPositionSnapshotBytes : MaximumConvergedBoxPositionSnapshotBytes;
        if (bytes.Length > capacity) throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_SIZE");
        world._convergedBoxPosition16Enabled = true;
        world.ValidateConvergedBoxPosition16Profile();
        if (!world.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("BOX_POSITION16_SNAPSHOT_CANONICAL");
        return world;
    }

    private static bool IsConvergedBoxPosition16Snapshot(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYBPC01"u8);
}
