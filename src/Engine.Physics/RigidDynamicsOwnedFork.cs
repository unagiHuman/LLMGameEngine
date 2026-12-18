namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // JointCapsuleControllerWorld.Step uses this candidate after its own profile
    // checks. Public Fork uses the same accepted ownership ledger; external Load,
    // Restore and initial authoring retain complete codec validation.
    internal RigidDynamicsWorld ForkAcceptedJointControllerCandidate()
    {
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Legacy)
            throw new RigidBodyException("JNTCTL_REENTRANT");
        return new RigidDynamicsWorld(this);
    }

    // Share frozen accepted slots, detach every container still edited in place,
    // and reset every unserialized Step cursor to the fresh-Load state.
    private RigidDynamicsWorld(RigidDynamicsWorld accepted)
    {
        LastStatistics = accepted.LastStatistics;
        _bodyPages = accepted._bodyPages;
        _planes = accepted._planes;
        _settings = accepted._settings;
        _scaleProfile = accepted._scaleProfile;
        _discreteJointPosition64Enabled = accepted._discreteJointPosition64Enabled;
        _convergedJointPosition64Enabled = accepted._convergedJointPosition64Enabled;
        _coupledJointPosition64Enabled = accepted._coupledJointPosition64Enabled;
        _convergedBoxPosition16Enabled = accepted._convergedBoxPosition16Enabled;
        LastConvergedPositionIterationCount = accepted.LastConvergedPositionIterationCount;
        LastConvergedBoxPositionIterationCount = accepted.LastConvergedBoxPositionIterationCount;
        LastCoupledPositionFallbackCount = accepted.LastCoupledPositionFallbackCount;
        _jointTypesProfileEnabled = accepted._jointTypesProfileEnabled;
        _materialProfileEnabled = accepted._materialProfileEnabled;
        _materialBindings = accepted._materialBindings;
        _joints = (JointDefinition[])accepted._joints.Clone();
        _jointStates = (JointState[])accepted._jointStates.Clone();
        _cache = accepted._cache;
        _continuousBodies = accepted._continuousBodies;
        _indices = accepted._indices;
        _connected = accepted._connected;
        ContactManifoldCcdProfile = accepted.ContactManifoldCcdProfile;
        _stabilizationV19Enabled = accepted._stabilizationV19Enabled;
        Tick = accepted.Tick;
        _stepTimingEnabled = accepted._stepTimingEnabled; LastStepTiming = accepted.LastStepTiming;

        // Replacement-only accepted arrays and topology maps are frozen and
        // shared. Joint arrays and Sleep states still have in-place edit paths
        // and therefore remain detached above/below. Scratch is always fresh.
        _collision = accepted._collision;
        _physicalExcluded = accepted._physicalExcluded;
        _physicalBodyIndex = accepted._physicalBodyIndex.Fork();
        _queryBodyIndex = accepted._queryBodyIndex.Fork();
        _planeContactRows = accepted._planeContactRows?.Fork();
        _triggerPairs = accepted._triggerPairs;
        _sleepSettings = accepted._sleepSettings;
        _sleepStates = (BodySleepState[])accepted._sleepStates.Clone();
        _kinematicBodies = accepted._kinematicBodies;
        _pendingKinematicTargets = accepted._pendingKinematicTargets;
        _meshes = accepted._meshes;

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
