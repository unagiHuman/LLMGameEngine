namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    /// <summary>Whether the last successful Step reused a certified all-sleep state. Not saved.</summary>
    public bool LastIdleTickSkipped { get; private set; }
    /// <summary>Whether the last successful internal size check reused a full-writer length. Not saved.</summary>
    public bool LastSnapshotLengthReused { get; private set; }

    private object _idleStateToken = new();
    private IdleTickProof? _idleTickProof;

    private void ClearIdleTickProof()
    {
        _idleStateToken = new();
        _idleTickProof = null;
    }

    // Only a complete successful ordinary Step can establish the residual and
    // sleep-graph proof. Constructor/Load/Save and private editing copies cannot.
    private void StampIdleTickProof()
    {
        _idleTickProof = null;
        if (!IdleTickProfile() || _sleepStates.Length != _bodies.Length) return;
        bool dynamic = false;
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = _bodies[i];
            if (body.IsKinematic || body.KinematicYawRateRaw != 0 || body.KinematicAngularVelocity != default
                || body.CoupledControllerContext || body.State.Definition.Shape is not RigidShape.Sphere and not RigidShape.Box)
                return;
            if (body.Geometry is { } geometry && (geometry.ShapeKind is not RigidGeometryKind.Sphere and not RigidGeometryKind.Box
                || geometry.Hull is not null || geometry.ChildSpan.Length != 0)) return;
            if (body.IsStatic) continue;
            dynamic = true;
            if (!_sleepStates[i].IsSleeping || _sleepStates[i].QuietTicks != _sleepSettings!.QuietTicks
                || body.State.Velocity != default || body.State.AngularMomentum != default) return;
        }
        if (dynamic) _idleTickProof = new(this, _idleStateToken, _bodyPages, Tick, false, null);
    }

    private bool IdleTickProfile() => _scaleProfile is RigidWorldScaleProfile.Test256 or RigidWorldScaleProfile.Test1024 or RigidWorldScaleProfile.Test4096
        && _sleepSettings is not null
        && _joints.Length == 0 && _jointStates.Length == 0 && _cache.Length == 0
        && _continuousBodies.Length == 0 && !ContactManifoldCcdProfile && !_stabilizationV19Enabled
        && _kinematicBodies.Length == 0 && _pendingKinematicTargets.Length == 0 && _meshes.Length == 0
        && !_jointTypesProfileEnabled && !_discreteJointPosition64Enabled && !_convergedJointPosition64Enabled
        && !_coupledJointPosition64Enabled && _controllerExecutionPolicy == ControllerExecutionPolicy.Legacy
        && !_controllerContactRecovery && !_jointControllerContactRecovery
        && _integratedYawRates.Length == 0 && _coupledAngularRates.Length == 0;

    // Public Fork alone may carry the exact accepted proof into the trusted
    // ownership copy. Its mutable Sleep array has been cloned by that constructor;
    // editing helpers use the private constructor directly and retain no proof.
    private void InheritIdleTickProof(RigidDynamicsWorld accepted)
    {
        if (accepted._idleTickProof is not { } proof || !proof.Matches(accepted)
            || !accepted.IdleTickProfile() || accepted._kinematicStepMoving is not null) return;
        _idleTickProof = new(this, _idleStateToken, _bodyPages, Tick, proof.IsIdleSuccessor, proof.MeasuredLength);
    }

    private bool TrySkipIdleTick(StepTimingBuilder? timing, out DynamicsStepResult result)
    {
        result = default;
        if (_idleTickProof is not { } prior || !prior.Matches(this) || !IdleTickProfile()
            || _kinematicStepMoving is not null) return false;
        long nextTick = checked(Tick + 1);
        // No geometry, graph, material, or motion changed. Canonical pairs stay
        // in the same order, and every old pair produces exactly one Stay.
        var events = new TriggerEvent[_triggerPairs.Length];
        for (int i = 0; i < events.Length; i++) events[i] = new(nextTick, _triggerPairs[i], TriggerEventKind.Stay);
        result = new([], 0, 0, 0, 0) { TriggerEvents = events };
        var pages = _bodyPages.AllShared();
        var token = new object();
        var successor = new IdleTickProof(this, token, pages, nextTick, true, prior.MeasuredLength);
        RigidStepTiming? completedTiming = null;
        if (timing is not null)
        {
            timing.Boundary(StepTimingPhase.Preparation);
            completedTiming = timing.Complete();
        }
        // Allocate the complete result and successor evidence before publishing.
        _bodyPages = pages; _idleStateToken = token; Tick = nextTick; _idleTickProof = successor;
        LastConvergedPositionIterationCount = 0; LastCoupledPositionFallbackCount = 0;
        LastNoChangePositionIterationCount = 0; _lastTickValidationReceiptUsed = false;
        LastStaticEmptyPositionIterationCount = 0;
        LastIdleTickSkipped = true; LastSnapshotLengthReused = false;
        if (completedTiming is { } observed) LastStepTiming = observed;
        StampRagdollSnapshotReceipt();
        return true;
    }

    private bool TryIdleSnapshotLength(out int length)
    {
        length = 0;
        if (_idleTickProof is not { IsIdleSuccessor: true, MeasuredLength: { } measured } proof
            || !proof.Matches(this) || !IdleTickProfile() || _kinematicStepMoving is not null) return false;
        length = measured;
        LastSnapshotLengthReused = true;
        return true;
    }

    private void RememberIdleSnapshotLength(int length)
    {
        if (_idleTickProof is { } proof && proof.Matches(this) && IdleTickProfile() && _kinematicStepMoving is null)
            _idleTickProof = new(this, _idleStateToken, _bodyPages, Tick, proof.IsIdleSuccessor, length);
        LastSnapshotLengthReused = false;
    }

    // The body pages contain independently retained raw values. All other bound
    // containers are private: accepted arrays are replacement-only, while the
    // Sleep/Joint arrays are cloned before any edit. The token is revoked on
    // accepted mutation; reference identity alone never admits arbitrary input.
    private sealed class IdleTickProof
    {
        private readonly RigidDynamicsWorld _owner;
        private readonly object _token;
        private readonly FrozenBodyPages _pages;
        private readonly long _tick;
        private readonly BodySleepState[] _sleep;
        private readonly PersistentContact[] _cache;
        private readonly JointState[] _jointStates;
        private readonly TriggerPair[] _triggers;
        private readonly JointDefinition[] _joints;
        private readonly RigidPlane[] _planes;
        private readonly RigidStaticMeshCollider[] _meshes;
        private readonly uint[] _continuous, _kinematic;
        private readonly KinematicTarget[] _targets;
        private readonly ColliderMaterialBinding[] _materials;
        private readonly RigidCollisionConfiguration? _collision;
        private readonly SleepSettings? _sleepSettings;
        private readonly DynamicsSettings _settings;
        private readonly RigidWorldScaleProfile? _profile;
        private readonly bool _materialProfile;
        internal readonly bool IsIdleSuccessor;
        internal readonly int? MeasuredLength;

        internal IdleTickProof(RigidDynamicsWorld owner, object token, FrozenBodyPages pages, long tick, bool idle, int? measuredLength)
        {
            _owner = owner; _token = token; _pages = pages; _tick = tick;
            _sleep = owner._sleepStates; _cache = owner._cache; _jointStates = owner._jointStates;
            _triggers = owner._triggerPairs; _joints = owner._joints; _planes = owner._planes; _meshes = owner._meshes;
            _continuous = owner._continuousBodies; _kinematic = owner._kinematicBodies; _targets = owner._pendingKinematicTargets;
            _materials = owner._materialBindings; _collision = owner._collision; _sleepSettings = owner._sleepSettings;
            _settings = owner._settings; _profile = owner._scaleProfile; _materialProfile = owner._materialProfileEnabled;
            IsIdleSuccessor = idle; MeasuredLength = measuredLength;
        }

        internal bool Matches(RigidDynamicsWorld owner) => ReferenceEquals(_owner, owner)
            && ReferenceEquals(_token, owner._idleStateToken) && _tick == owner.Tick
            && ReferenceEquals(_pages, owner._bodyPages) && ReferenceEquals(_sleep, owner._sleepStates)
            && ReferenceEquals(_cache, owner._cache) && ReferenceEquals(_jointStates, owner._jointStates)
            && ReferenceEquals(_triggers, owner._triggerPairs) && ReferenceEquals(_joints, owner._joints)
            && ReferenceEquals(_planes, owner._planes) && ReferenceEquals(_meshes, owner._meshes)
            && ReferenceEquals(_continuous, owner._continuousBodies) && ReferenceEquals(_kinematic, owner._kinematicBodies)
            && ReferenceEquals(_targets, owner._pendingKinematicTargets) && ReferenceEquals(_materials, owner._materialBindings)
            && ReferenceEquals(_collision, owner._collision) && ReferenceEquals(_sleepSettings, owner._sleepSettings)
            && _settings == owner._settings && _profile == owner._scaleProfile && _materialProfile == owner._materialProfileEnabled;
    }
}
