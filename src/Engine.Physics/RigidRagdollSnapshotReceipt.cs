namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Derived validation identity only. No bytes, numeric cache or public state
    // are retained; fresh forks and decoded worlds establish their own receipt.
    private long _ragdollSnapshotReceiptTick = -1;
    private ContactBody[]? _ragdollSnapshotReceiptBodies;
    private PersistentContact[]? _ragdollSnapshotReceiptCache;
    private JointState[]? _ragdollSnapshotReceiptJoints;
    private TriggerPair[]? _ragdollSnapshotReceiptTriggers;

    private void ClearRagdollSnapshotReceipt()
    {
        _ragdollSnapshotReceiptTick = -1;
        _ragdollSnapshotReceiptBodies = null; _ragdollSnapshotReceiptCache = null;
        _ragdollSnapshotReceiptJoints = null; _ragdollSnapshotReceiptTriggers = null;
    }

    private void StampRagdollSnapshotReceipt()
    {
        _ragdollSnapshotReceiptTick = Tick;
        _ragdollSnapshotReceiptBodies = _bodies;
        _ragdollSnapshotReceiptCache = _cache;
        _ragdollSnapshotReceiptJoints = _jointStates;
        _ragdollSnapshotReceiptTriggers = _triggerPairs;
    }

    internal bool TryRagdollSnapshotVariableLength(out long bytes)
    {
        bytes = 0;
        if (_ragdollSnapshotReceiptTick != Tick
            || !ReferenceEquals(_ragdollSnapshotReceiptBodies, _bodies)
            || !ReferenceEquals(_ragdollSnapshotReceiptCache, _cache)
            || !ReferenceEquals(_ragdollSnapshotReceiptJoints, _jointStates)
            || !ReferenceEquals(_ragdollSnapshotReceiptTriggers, _triggerPairs))
            return false;
        return TryRagdollPrototypeSnapshotVariableLength(out bytes);
    }

    // The Session calls this only on its immutable prototype, whose complete
    // snapshot was eagerly validated before publication. Counts alone do not
    // certify an arbitrary world's numerical state or make a public Save cheap.
    internal bool TryRagdollPrototypeSnapshotVariableLength(out long bytes)
    {
        bytes = 0;
        if (!RagdollSnapshotLengthProfile()) return false;
        bool shape = false;
        foreach (var body in _bodies) shape |= body.Geometry is not null;
        long cacheStride = ScaleProfileEnabled || _materialProfileEnabled || shape ? 128L : 120L;
        bytes = checked(cacheStride * _cache.Length + 8L * _triggerPairs.Length);
        return true;
    }

    private bool RagdollSnapshotLengthProfile()
    {
        // This is the primitive discrete subset accepted by RagdollPoseBridge,
        // plus writer busy/count guards. Other/future formats keep eager Save.
        if (_convergedBoxPosition16Enabled || _scaleProfile is not null and not RigidWorldScaleProfile.Test256
            || _continuousBodies.Length != 0 || ContactManifoldCcdProfile || _stabilizationV19Enabled
            || _kinematicBodies.Length != 0 || _pendingKinematicTargets.Length != 0
            || _sleepSettings is not null || _sleepStates.Length != 0 || _meshes.Length != 0 || _jointTypesProfileEnabled
            || _controllerContactRecovery || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0
            || _kinematicStepMoving is not null || _bodies.Length > BodyCapacity
            || _planes.Length > RigidContactWorld.MaximumPlanes || _joints.Length > MaximumJoints
            || _jointStates.Length != _joints.Length || _cache.Length > MaximumCache
            || _triggerPairs.Length > CollisionPairCapacity || _materialBindings.Length > ColliderCapacity
            || _convergedJointPosition64Enabled && !_discreteJointPosition64Enabled
            || _coupledJointPosition64Enabled && !_convergedJointPosition64Enabled)
            return false;
        foreach (var joint in _joints)
            if (joint.Kind is not JointKind.BallSocket and not JointKind.Hinge || joint.Advanced is not null)
                return false;
        foreach (var body in _bodies)
        {
            if (body.IsKinematic || body.State.Definition.Shape is not RigidShape.Sphere and not RigidShape.Box and not RigidShape.Capsule)
                return false;
            if (body.Geometry is { } geometry
                && (geometry.ShapeKind is not RigidGeometryKind.Sphere and not RigidGeometryKind.Box and not RigidGeometryKind.Capsule
                    || geometry.Hull is not null || geometry.ChildSpan.Length != 0))
                return false;
            if (_discreteJointPosition64Enabled && body.Geometry is null) return false;
        }
        return !_discreteJointPosition64Enabled || _joints.Length != 0;
    }

    internal void ValidateRagdollSnapshotChildLength(long completeLength)
    {
        // Under the guarded non-scale primitive subset, the inner shape is at
        // most 1,077,453 bytes, collision 1,151,753 and material 1,155,297. These
        // bounds include the full 8,192-row cache, 64 joints, 96 filters/materials
        // and both 4,560-pair regions, and are below their existing writer caps.
        // The immutable prototype accounts for every structural byte exactly.
        long innerLength = completeLength;
        if (_discreteJointPosition64Enabled)
        {
            if (completeLength > (LargeScaleProfileEnabled ? MaximumLargeDiscreteJointPositionSnapshotBytes : MaximumDiscreteJointPositionSnapshotBytes))
                throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
            innerLength -= 80;
        }
        if (ScaleProfileEnabled)
        {
            if (innerLength > ScaleSnapshotByteCapacity)
                throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
        }
        else if (_materialProfileEnabled && innerLength > MaximumMaterialSnapshotBytes)
            throw new RigidBodyException("MATERIAL_SNAPSHOT_LENGTH");
    }
}
