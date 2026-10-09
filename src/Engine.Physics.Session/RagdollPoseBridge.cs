using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;

namespace Engine.Physics.Session;

/// <summary>A rigid frame. Orientation maps its local coordinates into its parent's space.</summary>
public readonly record struct FixedBonePose(PhysicsVector3 Position, PhysicsQuaternion Orientation)
{
    public static FixedBonePose Identity => new(default, PhysicsQuaternion.Identity);
}
/// <summary>Fixed world frame, velocity of this bone origin, and world angular velocity. All raw values are Q32.32.</summary>
public readonly record struct FixedBoneState(uint BoneId, FixedBonePose WorldPose,
    PhysicsVector3 WorldLinearVelocity = default, PhysicsVector3 WorldAngularVelocity = default);
/// <summary>
/// The bone frame expressed in its rigid body's local space, including an offset from COM.
/// ParentBoneId=0 identifies the single root; IDs are caller-owned, not array indices.
/// </summary>
public readonly record struct RagdollBoneBinding(uint BoneId, uint ParentBoneId, uint BodyId, FixedBonePose BodyLocalBonePose);
/// <summary>Child pose is relative to ParentBoneId. The root's ParentBoneId=0 pose is in world space.</summary>
public readonly record struct FixedBoneLocalPose(uint BoneId, uint ParentBoneId, FixedBonePose ParentLocalPose);
public enum RagdollPoseMode : uint { Animation = 1, Physics = 2, Recovery = 3 }

/// <summary>
/// Owns fixed animation data, a discrete rigid world, its body/bone mapping, and recovery presentation state.
/// The default requires every dynamic body to have one bone and freezes physics during recovery.
/// Explicit shared-world mapping permits unmapped dynamic bodies and continues one common numeric
/// world in every presentation mode. Mapping is immutable; no float rendering pose is accepted.
/// </summary>
public sealed partial class RagdollPoseBridge
{
    public const string ContractId = "ragdoll-fixed-bones32-one-root-full-dynamic-map-offset-omega-inertia-owned-generation-discrete-nlerp-recovery-fullsave-v1";
    public const string SharedWorldContractId = "ragdoll-fixed-bones32-one-root-subset-currenttick-mapped-cas-incidentcold-sharedstep-live-numeric-recovery-fullsave-v1";
    public const int MaximumBones = 32, MaximumSnapshotBytes = 4 * 1024 * 1024;
    private const long S = Fix64.Scale;
    private readonly RagdollBoneBinding[] _bindings;
    private readonly RigidDynamicsWorld _prototype;
    private readonly byte[] _prototypeSnapshot;
    private readonly bool _sharedWorldEnabled;
    private RigidDynamicsWorld _physics;
    private FixedBoneState[] _animation;
    private FixedBoneState[] _recoverySource = [], _recoveryTarget = [];
    private long _recoveryWeight;
    // Successful reads belong to this private World and exact Tick. Public views
    // still copy; a different candidate or decoded World must establish its own receipt.
    private bool _prototypeValidated;
    private RigidDynamicsWorld? _definitionReceipt, _captureReceipt;
    private long _definitionReceiptTick, _captureReceiptTick;
    private FixedBoneState[]? _capturedStates, _validatedAnimation, _validatedRecoverySource, _validatedRecoveryTarget;
    public uint InstanceId { get; }
    public bool SharedWorldEnabled => _sharedWorldEnabled;
    public ulong SimulationGeneration { get; private set; }
    public RagdollPoseMode Mode { get; private set; } = RagdollPoseMode.Animation;
    public long Tick => _physics.Tick;
    public Fix64 RecoveryWeight => Fix64.FromRaw(_recoveryWeight);
    public RagdollBoneBinding[] BoneBindings => (RagdollBoneBinding[])_bindings.Clone();
    /// <summary>An independent complete clone. Editing or stepping it does not alter this bridge.</summary>
    public RigidDynamicsWorld Physics => _physics.Fork();
    internal RigidDynamicsWorld PhysicsAcceptedForSession => _physics;
    internal ReadOnlySpan<RagdollBoneBinding> AcceptedBindings => _bindings;
    public RigidSolverJobStatistics LastSolverJobStatistics => _physics.LastSolverJobStatistics;
    public FixedBoneState[] WorldBoneStates => Mode switch
    {
        RagdollPoseMode.Animation => (FixedBoneState[])_animation.Clone(),
        RagdollPoseMode.Physics => ReadPhysics(),
        RagdollPoseMode.Recovery => Blend(_recoverySource, _recoveryTarget, _recoveryWeight),
        _ => throw new RigidBodyException("RAGDOLL_MODE")
    };

    /// <summary>
    /// The initial World must be at Tick0. Supports primitive Sphere/Box/Capsule and BallSocket/Hinge
    /// in ordinary discrete worlds, optional fixed planes/materials and Test256 static capacity.
    /// CCD, kinematics, Sleep, stabilization, meshes and advanced joints are explicitly rejected.
    /// </summary>
    public RagdollPoseBridge(RigidDynamicsWorld worldAtTickZero, IEnumerable<RagdollBoneBinding> bindings, uint instanceId = 1)
        : this(worldAtTickZero, bindings, instanceId, false) { }

    /// <summary>
    /// Explicit subset mapping in one common discrete world. Mapped and unmapped bodies remain
    /// dynamic while presentation is Animation or Recovery. Recovery fixes its display source;
    /// it does not freeze colliders, drive an animation pose into physics, or implement get-up.
    /// </summary>
    public static RagdollPoseBridge CreateSharedWorld(RigidDynamicsWorld worldAtTickZero,
        IEnumerable<RagdollBoneBinding> bindings, uint instanceId = 1)
        => new(worldAtTickZero, bindings, instanceId, true);

    private RagdollPoseBridge(RigidDynamicsWorld worldAtTickZero, IEnumerable<RagdollBoneBinding> bindings,
        uint instanceId, bool sharedWorldEnabled, bool largeSharedWorldEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(worldAtTickZero); ArgumentNullException.ThrowIfNull(bindings);
        if (instanceId == 0) throw new RigidBodyException("RAGDOLL_INSTANCE_ID");
        ValidateProfile(worldAtTickZero);
        if (largeSharedWorldEnabled) _ = LargeSharedBodyCapacity(worldAtTickZero.ScaleProfile);
        if (worldAtTickZero.Tick != 0) throw new RigidBodyException("RAGDOLL_INITIAL_TICK");
        _bindings = bindings.Take(MaximumBones + 1).OrderBy(b => b.BoneId).ToArray();
        _sharedWorldEnabled = sharedWorldEnabled;
        _largeSharedWorldEnabled = largeSharedWorldEnabled;
        ValidateBindings(worldAtTickZero, _bindings, sharedWorldEnabled);
        InstanceId = instanceId; _prototype = worldAtTickZero.Fork();
        _physics = worldAtTickZero.Fork();
        _animation = Capture(_physics.Bodies, _bindings);
        ValidateComplete(usePrototypeSnapshot: false);
        // Only retain bytes after the complete initial state has passed validation.
        // Neither this private prototype nor its snapshot is ever edited or exposed.
        _prototypeSnapshot = _prototype.Save();
    }

    private RagdollPoseBridge(RagdollPoseBridge accepted)
    {
        // These private arrays are replaced wholesale by every edit and never
        // exposed. Sharing them cannot share mutable authority between forks.
        _bindings = accepted._bindings;
        // Prototype is private, never stepped or replaced, and exposes no mutable authority.
        _prototype = accepted._prototype; _prototypeSnapshot = accepted._prototypeSnapshot;
        _sharedWorldEnabled = accepted._sharedWorldEnabled;
        _largeSharedWorldEnabled = accepted._largeSharedWorldEnabled;
        _physics = accepted._physics.ForkAcceptedRagdollCandidate(); _animation = accepted._animation;
        _recoverySource = accepted._recoverySource;
        _recoveryTarget = accepted._recoveryTarget; _recoveryWeight = accepted._recoveryWeight;
        InstanceId = accepted.InstanceId; SimulationGeneration = accepted.SimulationGeneration; Mode = accepted.Mode;
        _prototypeValidated = accepted._prototypeValidated;
        _validatedAnimation = accepted._validatedAnimation; _validatedRecoverySource = accepted._validatedRecoverySource;
        _validatedRecoveryTarget = accepted._validatedRecoveryTarget;
        if (ReferenceEquals(accepted._definitionReceipt, accepted._physics) && accepted._definitionReceiptTick == accepted.Tick)
        { _definitionReceipt = _physics; _definitionReceiptTick = accepted.Tick; }
        if (ReferenceEquals(accepted._captureReceipt, accepted._physics) && accepted._captureReceiptTick == accepted.Tick)
        { _captureReceipt = _physics; _captureReceiptTick = accepted.Tick; _capturedStates = accepted._capturedStates; }
    }

    /// <summary>Independent accepted state for a transaction; external bytes still require full Load validation.</summary>
    public RagdollPoseBridge Fork() => new(this);

    public void SetAnimation(IEnumerable<FixedBoneState> fixedWorldBoneStates)
    {
        RequireMode(RagdollPoseMode.Animation);
        var candidate = OwnStates(fixedWorldBoneStates); _animation = candidate;
    }

    /// <summary>
    /// Starts a new complete numeric lifetime from fixed world bone states. Bone origin speed v is
    /// converted to COM speed v-omega×arm; world inertia maps omega to world angular momentum.
    /// Body definitions, adjacent filters, materials, static terrain and instance identity are preserved.
    /// Shared mode retains the current Tick and every unmapped body's current state; only mapped
    /// touching warm state becomes cold. The default starts a fresh Tick0 world as before.
    /// The initial joint anchors/axes/limits must already satisfy the unchanged numeric residual budget.
    /// All validation completes before mode/world/generation is published; failures retain the old owner.
    /// </summary>
    public void EnterPhysics(IEnumerable<FixedBoneState> fixedWorldBoneStates)
    {
        RequireMode(RagdollPoseMode.Animation);
        var states = OwnStates(fixedWorldBoneStates); var byBone = states.ToDictionary(s => s.BoneId);
        var byBody = _bindings.ToDictionary(b => b.BodyId); var bodies = (_sharedWorldEnabled ? _physics : _prototype).Bodies;
        var changes = new List<BodyStateChange>(_bindings.Length);
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].IsStatic || !byBody.TryGetValue(bodies[i].State.Definition.Id, out var binding)) continue;
            var prior = bodies[i].State; var bone = byBone[binding.BoneId];
            var pose = RagdollFixedMath.Compose(bone.WorldPose, RagdollFixedMath.Inverse(binding.BodyLocalBonePose));
            var arm = pose.Orientation.Rotate(binding.BodyLocalBonePose.Position);
            var velocity = bone.WorldLinearVelocity - PhysicsVector3.Cross(bone.WorldAngularVelocity, arm);
            var momentum = pose.Orientation.Rotate(RigidShapeMassProperties.BodyInertia(bodies[i])
                .Transform(pose.Orientation.Conjugate().Rotate(bone.WorldAngularVelocity)));
            bodies[i] = bodies[i] with { State = bodies[i].State with
            { Position = pose.Position, Orientation = pose.Orientation, Velocity = velocity, AngularMomentum = momentum } };
            if (_sharedWorldEnabled) changes.Add(new(prior.Definition.Id, prior, bodies[i].State));
        }
        var candidate = _sharedWorldEnabled ? _physics.WithBodyStateChanges(changes).World : CreateWorld(bodies);
        ValidateDefinitions(candidate); ValidateEntryJoints(candidate);
        _ = candidate.Save(); ulong generation = checked(SimulationGeneration + 1);
        _physics = candidate; _animation = states; SimulationGeneration = generation; Mode = RagdollPoseMode.Physics;
        _recoverySource = []; _recoveryTarget = []; _recoveryWeight = 0;
    }

    public DynamicsStepResult Step(IEnumerable<BodyWrench>? wrenches = null, IEnumerable<BodyImpulse>? impulses = null)
    {
        if (!_sharedWorldEnabled) RequireMode(RagdollPoseMode.Physics);
        var candidate = _physics.Fork(); var result = candidate.Step(wrenches, impulses);
        ValidateDefinitions(candidate); _ = CaptureAccepted(candidate); _ = candidate.Save();
        _physics = candidate; return result;
    }

    /// <summary>Steps the same complete owned world once, using the caller-owned Solver pool.</summary>
    public DynamicsStepResult StepJobs(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        if (!_sharedWorldEnabled) RequireMode(RagdollPoseMode.Physics);
        var candidate = _physics.Fork(); var result = candidate.StepJobs(scheduler, wrenches, impulses);
        ValidateDefinitions(candidate); _ = CaptureAccepted(candidate); _ = candidate.Save();
        _physics = candidate; return result;
    }

    // The pair owner calls this only on its independently forked, unpublished bridge.
    // It validates complete semantics and exact snapshot size before publishing either side.
    // Public Step retains its own transaction boundary for independent bridge callers.
    internal DynamicsStepResult StepSharedOwnedCandidate(JobScheduler? scheduler,
        IEnumerable<BodyWrench>? wrenches, IEnumerable<BodyImpulse>? impulses)
    {
        if (!_sharedWorldEnabled) throw new RigidBodyException("RAGDOLL_SHARED_WORLD_REQUIRED");
        if (!Enum.IsDefined(Mode)) throw new RigidBodyException("RAGDOLL_MODE");
        var result = scheduler is null ? _physics.Step(wrenches, impulses) : _physics.StepJobs(scheduler, wrenches, impulses);
        ValidateDefinitions(_physics); _ = CaptureAccepted(_physics);
        return result;
    }

    /// <summary>Reads fixed world frames and bone-origin velocities from the owned numeric world.</summary>
    public FixedBoneState[] ReadPhysics()
    { if (!_sharedWorldEnabled) RequireMode(RagdollPoseMode.Physics); return (FixedBoneState[])CaptureAccepted(_physics).Clone(); }

    public FixedBoneLocalPose[] ReadLocalPoses()
    {
        var byBone = WorldBoneStates.ToDictionary(b => b.BoneId);
        return _bindings.Select(b => new FixedBoneLocalPose(b.BoneId, b.ParentBoneId,
            b.ParentBoneId == 0 ? byBone[b.BoneId].WorldPose : RagdollFixedMath.Compose(
                RagdollFixedMath.Inverse(byBone[b.ParentBoneId].WorldPose), byBone[b.BoneId].WorldPose))).ToArray();
    }

    /// <summary>Captures the presentation source. Default mode freezes physics; shared mode may keep stepping it.</summary>
    public void BeginRecovery()
    {
        RequireMode(RagdollPoseMode.Physics); var source = CaptureAccepted(_physics);
        _recoverySource = source; _recoveryTarget = (FixedBoneState[])source.Clone(); _recoveryWeight = 0; Mode = RagdollPoseMode.Recovery;
    }

    /// <summary>
    /// Alpha must be 0..1 Q32.32. Position and fixed velocities are interpolated; rotation uses
    /// shortest-hemisphere normalized linear interpolation. Endpoints return exact input raw frames.
    /// These velocity values are presentation state, not the derivative of the blend or a physics update.
    /// </summary>
    public FixedBoneState[] BlendRecovery(IEnumerable<FixedBoneState> targetWorldBoneStates, Fix64 alpha)
    {
        RequireMode(RagdollPoseMode.Recovery);
        if (alpha.Raw < 0 || alpha.Raw > S) throw new RigidBodyException("RAGDOLL_RECOVERY_WEIGHT");
        var target = OwnStates(targetWorldBoneStates); var output = Blend(_recoverySource, target, alpha.Raw);
        _recoveryTarget = target; _recoveryWeight = alpha.Raw; return output;
    }

    public void FinishRecovery()
    {
        RequireMode(RagdollPoseMode.Recovery);
        if (_recoveryWeight != S) throw new RigidBodyException("RAGDOLL_RECOVERY_INCOMPLETE");
        _animation = (FixedBoneState[])_recoveryTarget.Clone(); _recoverySource = []; _recoveryTarget = [];
        _recoveryWeight = 0; Mode = RagdollPoseMode.Animation;
    }

    private void RequireMode(RagdollPoseMode mode)
    { if (Mode != mode) throw new RigidBodyException("RAGDOLL_MODE"); }
    private FixedBoneState[] OwnStates(IEnumerable<FixedBoneState> states)
    {
        ArgumentNullException.ThrowIfNull(states); var owned = states.Take(MaximumBones + 1).OrderBy(s => s.BoneId).ToArray();
        if (owned.Length != _bindings.Length || !owned.Select(s => s.BoneId).SequenceEqual(_bindings.Select(b => b.BoneId)))
            throw new RigidBodyException("RAGDOLL_POSE_COVERAGE");
        foreach (var state in owned) RagdollFixedMath.ValidateState(state); return owned;
    }
    private RigidDynamicsWorld CreateWorld(ContactBody[] bodies)
    {
        var candidate = new RigidDynamicsWorld(bodies, _prototype.Planes, _prototype.Settings,
            _prototype.Joints, collision: _prototype.CollisionConfiguration,
            materials: _prototype.MaterialProfileEnabled ? _prototype.MaterialBindings : null, scaleProfile: _prototype.ScaleProfile);
        return _prototype.CoupledJointPosition64Enabled ? candidate.WithCoupledJointPosition64()
            : _prototype.ConvergedJointPosition64Enabled ? candidate.WithConvergedJointPosition64()
            : _prototype.DiscreteJointPosition64Enabled ? candidate.WithDiscreteJointPosition64() : candidate;
    }

    internal static FixedBoneState[] Capture(ContactBody[] bodies, RagdollBoneBinding[] bindings)
    { ArgumentNullException.ThrowIfNull(bodies); return Capture(bodies.AsSpan(), bindings); }
    private static FixedBoneState[] Capture(ReadOnlySpan<ContactBody> bodies, RagdollBoneBinding[] bindings)
    {
        var byBody = new Dictionary<uint, ContactBody>(bodies.Length);
        foreach (var body in bodies) byBody.Add(body.State.Definition.Id, body);
        var states = new FixedBoneState[bindings.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            var binding = bindings[i];
            var body = byBody[binding.BodyId]; var bodyPose = new FixedBonePose(body.State.Position, body.State.Orientation);
            var pose = RagdollFixedMath.Compose(bodyPose, binding.BodyLocalBonePose);
            var omega = RigidContactSolver.AngularVelocity(body);
            var state = new FixedBoneState(binding.BoneId, pose,
                body.State.Velocity + PhysicsVector3.Cross(omega, body.State.Orientation.Rotate(binding.BodyLocalBonePose.Position)), omega);
            RagdollFixedMath.ValidateState(state); states[i] = state;
        }
        return states;
    }
    private FixedBoneState[] CaptureAccepted(RigidDynamicsWorld physics)
    {
        if (ReferenceEquals(_captureReceipt, physics) && _captureReceiptTick == physics.Tick) return _capturedStates!;
        var captured = Capture(physics.AcceptedRagdollBodies, _bindings);
        _capturedStates = captured; _captureReceipt = physics; _captureReceiptTick = physics.Tick;
        return captured;
    }
    private static void ValidateProfile(RigidDynamicsWorld world)
    {
        if (world.ConvergedBoxPosition16Enabled) throw new RigidBodyException("RAGDOLL_WORLD_PROFILE_UNSUPPORTED");
        if (world.ContinuousBodies.Length != 0 || world.ContactManifoldCcdProfile || world.StabilizationV19Enabled
            || world.KinematicBodies.Length != 0 || world.PendingKinematicTargets.Length != 0 || world.SleepConfiguration is not null
            || world.Meshes.Length != 0 || world.JointTypesProfileEnabled || UnsupportedJoints(world.AcceptedRagdollJoints)
            || UnsupportedBodies(world.AcceptedRagdollBodies))
            throw new RigidBodyException("RAGDOLL_WORLD_PROFILE_UNSUPPORTED");
    }
    private static bool UnsupportedJoints(ReadOnlySpan<JointDefinition> joints)
    { foreach (var joint in joints) if (joint.Kind is not JointKind.BallSocket and not JointKind.Hinge) return true; return false; }
    private static bool UnsupportedBodies(ReadOnlySpan<ContactBody> bodies)
    { foreach (var body in bodies) if (body.State.Definition.Shape is not RigidShape.Sphere and not RigidShape.Box and not RigidShape.Capsule) return true; return false; }
    private static void ValidateBindings(RigidDynamicsWorld world, RagdollBoneBinding[] bindings, bool sharedWorldEnabled = false)
    {
        if (bindings.Length is 0 or > MaximumBones) throw new RigidBodyException("RAGDOLL_BONE_COUNT");
        var byBone = new Dictionary<uint, RagdollBoneBinding>(); var bodyIds = new HashSet<uint>();
        var dynamicIds = new HashSet<uint>();
        foreach (var body in world.AcceptedRagdollBodies) if (!body.IsStatic) dynamicIds.Add(body.State.Definition.Id);
        foreach (var binding in bindings)
        {
            if (binding.BoneId == 0 || !byBone.TryAdd(binding.BoneId, binding) || !bodyIds.Add(binding.BodyId) || !dynamicIds.Contains(binding.BodyId))
                throw new RigidBodyException("RAGDOLL_MAPPING");
            RagdollFixedMath.ValidatePose(binding.BodyLocalBonePose, 16 * S);
        }
        if (!sharedWorldEnabled && !bodyIds.SetEquals(dynamicIds)) throw new RigidBodyException("RAGDOLL_MAPPING_COVERAGE");
        if (bindings.Count(b => b.ParentBoneId == 0) != 1) throw new RigidBodyException("RAGDOLL_ROOT");
        foreach (var binding in bindings)
        {
            var visited = new HashSet<uint>(); var current = binding;
            while (current.ParentBoneId != 0)
            {
                if (!visited.Add(current.BoneId) || !byBone.TryGetValue(current.ParentBoneId, out current))
                    throw new RigidBodyException("RAGDOLL_PARENT_TREE");
            }
        }
    }
    private void ValidateDefinitions(RigidDynamicsWorld world)
    {
        if (ReferenceEquals(_definitionReceipt, world) && _definitionReceiptTick == world.Tick) return;
        ValidateProfile(world); var a = _prototype.AcceptedRagdollBodies; var b = world.AcceptedRagdollBodies;
        bool geometrySame(ContactBody x, ContactBody y) => (x.Geometry is null) == (y.Geometry is null)
            && (x.Geometry is null || x.Geometry.ShapeKind == y.Geometry!.ShapeKind && x.Geometry.Dimensions == y.Geometry.Dimensions);
        bool collisionSame = (_prototype.CollisionConfiguration is null) == (world.CollisionConfiguration is null);
        if (collisionSame && _prototype.CollisionConfiguration is { } pc && world.CollisionConfiguration is { } wc)
            collisionSame = pc.ScaleProfile == wc.ScaleProfile && pc.Filters.SequenceEqual(wc.Filters) && pc.DisabledPairs.SequenceEqual(wc.DisabledPairs);
        if (world.ScaleProfile != _prototype.ScaleProfile || world.DiscreteJointPosition64Enabled != _prototype.DiscreteJointPosition64Enabled
            || world.ConvergedJointPosition64Enabled != _prototype.ConvergedJointPosition64Enabled
            || world.CoupledJointPosition64Enabled != _prototype.CoupledJointPosition64Enabled
            || world.Settings != _prototype.Settings || !world.AcceptedRagdollPlanes.SequenceEqual(_prototype.AcceptedRagdollPlanes)
            || !world.AcceptedRagdollJoints.SequenceEqual(_prototype.AcceptedRagdollJoints) || !collisionSame || world.MaterialProfileEnabled != _prototype.MaterialProfileEnabled
            || !world.MaterialBindings.SequenceEqual(_prototype.MaterialBindings) || a.Length != b.Length)
            throw new RigidBodyException("RAGDOLL_WORLD_DEFINITION");
        for (int i = 0; i < a.Length; i++)
            if (a[i].State.Definition != b[i].State.Definition || a[i].IsStatic != b[i].IsStatic || a[i].IsKinematic != b[i].IsKinematic
                || !geometrySame(a[i], b[i]) || a[i].IsStatic && a[i].State != b[i].State)
                throw new RigidBodyException("RAGDOLL_BODY_DEFINITION");
        _definitionReceipt = world; _definitionReceiptTick = world.Tick;
    }
    private static void ValidateEntryJoints(RigidDynamicsWorld world)
    {
        var bodies = world.Bodies.ToDictionary(b => b.State.Definition.Id);
        foreach (var joint in world.Joints)
        {
            var diagnostic = RigidJointSolver.Evaluate(joint, bodies[joint.BodyA], bodies[joint.BodyB]);
            if (diagnostic.AnchorErrorRaw > S / 1024 || diagnostic.AxisErrorRaw > S / 1024
                || RigidJointSolver.LimitViolationRaw(joint, diagnostic.AngleRaw) > S / 512)
                throw new RigidBodyException("RAGDOLL_INITIAL_JOINT_RESIDUAL");
        }
    }
    private static FixedBoneState[] Blend(FixedBoneState[] source, FixedBoneState[] target, long weight)
    {
        if (weight == 0) return (FixedBoneState[])source.Clone();
        if (weight == S) return (FixedBoneState[])target.Clone();
        var alpha = Fix64.FromRaw(weight);
        return source.Select((state, i) => new FixedBoneState(state.BoneId,
            new(state.WorldPose.Position + (target[i].WorldPose.Position - state.WorldPose.Position) * alpha,
                RagdollFixedMath.Nlerp(state.WorldPose.Orientation, target[i].WorldPose.Orientation, alpha)),
            state.WorldLinearVelocity + (target[i].WorldLinearVelocity - state.WorldLinearVelocity) * alpha,
            state.WorldAngularVelocity + (target[i].WorldAngularVelocity - state.WorldAngularVelocity) * alpha)).ToArray();
    }
    private void ValidateComplete(bool usePrototypeSnapshot = true)
    {
        if (_largeSharedWorldEnabled)
        {
            _ = LargeSharedBodyCapacity(_prototype.ScaleProfile);
            if (!_sharedWorldEnabled || _physics.ScaleProfile != _prototype.ScaleProfile)
                throw new RigidBodyException("RAGDOLL_SCALE_PROFILE");
        }
        if (!_prototypeValidated)
        {
            ValidateProfile(_prototype); ValidateProfile(_physics); ValidateBindings(_prototype, _bindings, _sharedWorldEnabled);
            ValidateDefinitions(_physics); _prototypeValidated = true;
        }
        else ValidateDefinitions(_physics);
        if (_prototype.Tick != 0 || InstanceId == 0 || !Enum.IsDefined(Mode) || _recoveryWeight < 0 || _recoveryWeight > S)
            throw new RigidBodyException("RAGDOLL_STATE");
        if (!ReferenceEquals(_validatedAnimation, _animation)) { _ = OwnStates(_animation); _validatedAnimation = _animation; }
        if (Mode == RagdollPoseMode.Recovery)
        {
            if (!ReferenceEquals(_validatedRecoverySource, _recoverySource)) { _ = OwnStates(_recoverySource); _validatedRecoverySource = _recoverySource; }
            if (!ReferenceEquals(_validatedRecoveryTarget, _recoveryTarget)) { _ = OwnStates(_recoveryTarget); _validatedRecoveryTarget = _recoveryTarget; }
            if (!_sharedWorldEnabled && !_recoverySource.SequenceEqual(CaptureAccepted(_physics))) throw new RigidBodyException("RAGDOLL_RECOVERY_SOURCE");
        }
        else if (_recoverySource.Length != 0 || _recoveryTarget.Length != 0 || _recoveryWeight != 0)
            throw new RigidBodyException("RAGDOLL_RECOVERY_STATE");
        if (SimulationGeneration == 0 && (Mode != RagdollPoseMode.Animation || !_sharedWorldEnabled && (_physics.Tick != 0
            || !_physics.Save().AsSpan().SequenceEqual(usePrototypeSnapshot ? _prototypeSnapshot : _prototype.Save()))))
            throw new RigidBodyException("RAGDOLL_GENERATION");
        _ = CaptureAccepted(_physics);
    }
}

internal static class RagdollFixedMath
{
    private const long S = Fix64.Scale;
    internal static void Bound(PhysicsVector3 vector, long bound)
    {
        if (Int128.Abs(vector.XRaw) > bound || Int128.Abs(vector.YRaw) > bound || Int128.Abs(vector.ZRaw) > bound)
            throw new RigidBodyException("RAGDOLL_FIXED_RANGE");
    }
    internal static void ValidatePose(FixedBonePose pose, long bound = 2048 * S)
    {
        Bound(pose.Position, bound);
        if (pose.Orientation != pose.Orientation.Canonicalize()) throw new RigidBodyException("RAGDOLL_FIXED_ORIENTATION");
        try { _ = pose.Orientation.ToMatrix3(); }
        catch (ArgumentException) { throw new RigidBodyException("RAGDOLL_FIXED_ORIENTATION"); }
    }
    internal static void ValidateState(FixedBoneState state)
    {
        if (state.BoneId == 0) throw new RigidBodyException("RAGDOLL_BONE_ID");
        ValidatePose(state.WorldPose); Bound(state.WorldLinearVelocity, 512 * S);
        if (state.WorldAngularVelocity.LengthRaw() > 16 * S) throw new RigidBodyException("RAGDOLL_FIXED_ANGULAR_SPEED");
    }
    internal static PhysicsQuaternion Rotation(PhysicsQuaternion value)
    {
        if (!value.TryNormalize(out var normalized)) throw new RigidBodyException("RAGDOLL_FIXED_ORIENTATION");
        normalized = normalized.Canonicalize(); _ = normalized.ToMatrix3(); return normalized;
    }
    internal static FixedBonePose Compose(FixedBonePose parent, FixedBonePose local)
        => new(parent.Position + parent.Orientation.Rotate(local.Position), Rotation(parent.Orientation * local.Orientation));
    internal static FixedBonePose Inverse(FixedBonePose pose)
    {
        var rotation = pose.Orientation.Conjugate().Canonicalize();
        return new(rotation.Rotate(-pose.Position), rotation);
    }
    internal static PhysicsQuaternion Nlerp(PhysicsQuaternion a, PhysicsQuaternion b, Fix64 alpha)
    {
        Int128 dot = (Int128)a.XRaw * b.XRaw + (Int128)a.YRaw * b.YRaw + (Int128)a.ZRaw * b.ZRaw + (Int128)a.WRaw * b.WRaw;
        if (dot < 0) b = -b; return Rotation(a + (b - a) * alpha);
    }
}
