namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Only JointCapsuleControllerWorld.Step may use this path, after its current
    // profile/state checks and under its private authority/busy boundary. Public
    // construction, getters, Load, Resume, Restore and Fork keep their codecs.
    internal RigidDynamicsWorld ForkAcceptedJointControllerCandidate()
    {
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Legacy)
            throw new RigidBodyException("JNTCTL_REENTRANT");
        return new RigidDynamicsWorld(this);
    }

    // Copy every persistent slot, own every mutable container, and reset every
    // unserialized Step cursor to the fresh-Load state. The explicit v19 mode
    // extends the ledger to 20 persistent slots plus 7 fresh scratch slots.
    private RigidDynamicsWorld(RigidDynamicsWorld accepted)
    {
        _bodies = (ContactBody[])accepted._bodies.Clone();
        _planes = (RigidPlane[])accepted._planes.Clone();
        _settings = accepted._settings;
        _scaleProfile = accepted._scaleProfile;
        _discreteJointPosition64Enabled = accepted._discreteJointPosition64Enabled;
        _convergedJointPosition64Enabled = accepted._convergedJointPosition64Enabled;
        _coupledJointPosition64Enabled = accepted._coupledJointPosition64Enabled;
        LastConvergedPositionIterationCount = accepted.LastConvergedPositionIterationCount;
        LastCoupledPositionFallbackCount = accepted.LastCoupledPositionFallbackCount;
        _jointTypesProfileEnabled = accepted._jointTypesProfileEnabled;
        _materialProfileEnabled = accepted._materialProfileEnabled;
        _materialBindings = (ColliderMaterialBinding[])accepted._materialBindings.Clone();
        _joints = (JointDefinition[])accepted._joints.Clone();
        _jointStates = (JointState[])accepted._jointStates.Clone();
        _cache = (PersistentContact[])accepted._cache.Clone();
        _continuousBodies = (uint[])accepted._continuousBodies.Clone();
        _indices = new Dictionary<uint, int>(accepted._indices, accepted._indices.Comparer);
        _connected = new HashSet<(uint, uint)>(accepted._connected, accepted._connected.Comparer);
        ContactManifoldCcdProfile = accepted.ContactManifoldCcdProfile;
        _stabilizationV19Enabled = accepted._stabilizationV19Enabled;
        Tick = accepted.Tick;
        _stepTimingEnabled = accepted._stepTimingEnabled; LastStepTiming = accepted.LastStepTiming;

        // Geometry, Mesh, CollisionConfiguration and SleepSettings are sealed
        // immutable owned values. Their containing mutable arrays/sets are not
        // shared. Preserve the constructor's null-collision set alias locally.
        _collision = accepted._collision;
        _physicalExcluded = ReferenceEquals(accepted._physicalExcluded, accepted._connected)
            ? _connected
            : new HashSet<(uint, uint)>(accepted._physicalExcluded, accepted._physicalExcluded.Comparer);
        _triggerPairs = (TriggerPair[])accepted._triggerPairs.Clone();
        _sleepSettings = accepted._sleepSettings;
        _sleepStates = (BodySleepState[])accepted._sleepStates.Clone();
        _kinematicBodies = (uint[])accepted._kinematicBodies.Clone();
        _pendingKinematicTargets = (KinematicTarget[])accepted._pendingKinematicTargets.Clone();
        _meshes = (RigidStaticMeshCollider[])accepted._meshes.Clone();

        // Save/Load carries none of these cursors. Copying them would retain a
        // previous Tick's motion or CCD budget rather than the existing fork.
        _kinematicStarts = [];
        _kinematicDeltas = [];
        _kinematicElapsed = 0;
        _kinematicStepMoving = null;
        _kinematicCcdResponders = null;
        _ccdPositionPath = null;
        _controllerExecutionPolicy = ControllerExecutionPolicy.Legacy;
    }
}
