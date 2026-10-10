using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct LocomotionPlatformMotion(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    long StartTick, int DurationTicks, PhysicsVector3 StartPosition, PhysicsVector3 TargetPosition,
    PhysicsQuaternion Orientation);

/// <summary>Reusable upright locomotion over an owned mutable scene. The v15
/// session remains the sole physics/ECS authority; absolute translation plans
/// supply owned one-tick terrain targets before its single controller Step.</summary>
public sealed partial class LocomotionControllerSession : IControllerSceneAuthoring
{
    public const string ContractId = "locomotion-controller-v15-fullowner-absoluteplatform64-duration65536-int128trunc-atomic-fullsave-v23";
    public const int MaximumPlatformMotions = 64, MaximumMotionDurationTicks = 65536;
    private const long S = Fix64.Scale;
    private MutableControllerSession _session;
    private LocomotionPlatformMotion[] _motions = [];
    private readonly byte[] _lineage;
    private byte[] _acceptedSnapshot;
    private bool _busy;

    public LocomotionControllerSession(RigidDynamicsWorld world, IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity, CapsuleControllerSettings settings, IEnumerable<EcsComponentSchema>? extraSchemas = null,
        ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
        : this(new MutableControllerSession(world, bindings, controllerEntity, settings, extraSchemas, seed, systems)) { }

    public LocomotionControllerSession(MutableControllerSession owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _session = owner.Fork(); _lineage = InitialLineage(); Validate(); _acceptedSnapshot = EncodeSnapshot();
    }

    private LocomotionControllerSession(MutableControllerSession session, LocomotionPlatformMotion[] motions,
        ReadOnlySpan<byte> lineage)
    {
        _session = session; _motions = motions.ToArray(); _lineage = lineage.ToArray();
        Validate(); _acceptedSnapshot = EncodeSnapshot();
    }

    private LocomotionControllerSession(LocomotionControllerSession accepted)
    {
        _session = accepted._session.Fork(); _motions = accepted._motions.ToArray();
        _lineage = accepted._lineage.ToArray(); _acceptedSnapshot = accepted._acceptedSnapshot;
    }

    public CapsuleControllerSettings Settings => _session.Settings;
    public EntityId ControllerEntity => _session.ControllerEntity;
    public EcsEntityHandle ControllerHandle => _session.ControllerHandle;
    public long Tick => _session.Tick;
    public int PendingCount => _session.PendingCount;
    public CapsuleControllerState State => _session.State;
    public CapsuleControllerInput? PendingInput => _session.PendingInput;
    public MutableControllerSupport? Ground => _session.Ground;
    public MutableControllerSupport? StepTarget => _session.StepTarget;
    public MutableRigidSession Session { get { Outside(); return _session.Session; } }
    public CapsuleControllerWorld Controller { get { Outside(); return _session.Controller; } }
    public RigidDynamicsWorld Physics { get { Outside(); return _session.Physics; } }
    public EcsWorld World { get { Outside(); return _session.World; } }
    public EcsEntityState[] Entities { get { Outside(); return _session.Entities; } }
    public EcsComponentSchema[] Schemas { get { Outside(); return _session.Schemas; } }
    public EcsSystemDefinition[] Systems { get { Outside(); return _session.Systems; } }
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return _session.PhysicsBindings; } }
    public MutableJointBinding[] JointBindings { get { Outside(); return []; } }
    public MutableControllerKinematicTarget[] PendingKinematicTargets { get { Outside(); return _session.PendingKinematicTargets; } }
    public LocomotionPlatformMotion[] PlatformMotions { get { Outside(); return _motions.ToArray(); } }

    private void Outside() { if (_busy) throw new EcsException("LOCCTL_REENTRANT"); }
    private void Commit(LocomotionControllerSession accepted)
    { _session = accepted._session; _motions = accepted._motions; _acceptedSnapshot = accepted._acceptedSnapshot; }

    private void Edit(Action<LocomotionControllerSession> edit)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = new LocomotionControllerSession(this); edit(candidate);
            candidate.Validate(); candidate._acceptedSnapshot = candidate.EncodeSnapshot(); Commit(candidate);
        }
        finally { _busy = false; }
    }

    public bool TryGetHandle(EntityId entity, out EcsEntityHandle handle) { Outside(); return _session.TryGetHandle(entity, out handle); }
    public EcsEntityState Get(EntityId entity) { Outside(); return _session.Get(entity); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _session.Get(handle); }
    public uint GetColliderId(EntityId entity) { Outside(); return _session.GetColliderId(entity); }
    public MutableJointHandle GetJointHandle(uint id) { Outside(); throw new EcsException("LOCCTL_JOINT_UNSUPPORTED"); }
    public EcsComponent GetComponent(EntityId entity, ComponentId component) { Outside(); return _session.GetComponent(entity, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _session.Query(components); }
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition) => Edit(c => c._session.QueueCreateBody(entity, addition));
    public void QueueDestroy(EcsEntityHandle handle) => Edit(c => c._session.QueueDestroy(handle));
    public void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition) => Edit(c => c._session.QueueCreatePlane(entity, addition));
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition) => Edit(c => c._session.QueueCreateMesh(entity, addition));
    public void QueueDestroyTerrain(EcsEntityHandle handle) => Edit(c => c._session.QueueDestroyTerrain(handle));
    public void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement)
        => Edit(c => c._session.QueueEditBody(handle, expected, replacement));
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB)
    { Outside(); throw new EcsException("LOCCTL_JOINT_UNSUPPORTED"); }
    public void QueueDestroyJoint(MutableJointHandle handle) { Outside(); throw new EcsException("LOCCTL_JOINT_UNSUPPORTED"); }
    public void QueueCreate(EcsEntityDefinition entity) => Edit(c => c._session.QueueCreate(entity));
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) => Edit(c => c._session.QueueAdd(handle, component));
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) => Edit(c => c._session.QueueSet(handle, component));
    public void QueueRemove(EcsEntityHandle handle, ComponentId component) => Edit(c => c._session.QueueRemove(handle, component));
    public void ClearCommands() => Edit(c => c._session.ClearCommands());
    public uint NextRandomUInt32() { uint result = 0; Edit(c => result = c._session.NextRandomUInt32()); return result; }
    public void SetInput(EcsEntityHandle handle, CapsuleControllerInput input) => Edit(c => c._session.SetInput(handle, input));
    public void ClearInput(EcsEntityHandle handle) => Edit(c => c._session.ClearInput(handle));

    /// <summary>Replace a current platform owner's plan from its exact accepted pose.
    /// An existing plan for that same lifetime may be redirected without accumulating drift.</summary>
    public void SetPlatformMotion(EntityId entity, EcsEntityHandle handle, PhysicsVector3 target, int durationTicks)
    {
        Edit(candidate =>
        {
            var body = candidate.PlatformBody(entity, handle);
            uint collider = body.State.Definition.Id;
            if (candidate._session.PendingKinematicTargets.Any(t => t.Entity == entity || t.Handle == handle))
                throw new EcsException("LOCCTL_MOTION_TARGET_CONFLICT");
            var motion = new LocomotionPlatformMotion(entity, handle, collider, candidate.Tick, durationTicks,
                body.State.Position, target, body.State.Orientation);
            candidate._motions = candidate._motions.Where(m => m.Entity != entity).Append(motion).OrderBy(m => m.Entity).ToArray();
        });
    }

    public void ClearPlatformMotion(EntityId entity, EcsEntityHandle handle)
    {
        Edit(candidate =>
        {
            _ = candidate.PlatformBody(entity, handle);
            if (candidate._motions.Any(m => m.Entity == entity && m.Handle != handle))
                throw new EcsException("LOCCTL_MOTION_OWNER");
            candidate._motions = candidate._motions.Where(m => m.Entity != entity).ToArray();
        });
    }

    /// <summary>Replace only manual one-tick targets. Scheduled owners cannot also
    /// have a manual target; plans and pending targets remain distinct saved inputs.</summary>
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        Edit(candidate =>
        {
            var batch = targets.Take(65).ToArray();
            if (batch.Any(t => candidate._motions.Any(m => m.Entity == t.Entity || m.Handle == t.Handle)))
                throw new EcsException("LOCCTL_MOTION_TARGET_CONFLICT");
            candidate._session.SetKinematicTargets(batch);
        });
    }

    public MutableControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = new LocomotionControllerSession(this); candidate.Validate();
            var scheduled = candidate._motions.Select(m => new MutableControllerKinematicTarget(m.Entity, m.Handle,
                Sample(m, checked(candidate.Tick + 1)), m.Orientation));
            var targets = candidate._session.PendingKinematicTargets.Concat(scheduled).ToArray();
            candidate._session.SetKinematicTargets(targets);
            var result = candidate._session.Step(systems);
            // Check owners even for plans finishing this Tick. Deleting/recreating
            // a platform in the same FIFO must not escape its saved lifetime check.
            foreach (var motion in candidate._motions) candidate.ValidateMotion(motion, terminalAllowed: true);
            candidate._motions = candidate._motions.Where(m => candidate.Tick < EndTick(m)).ToArray();
            candidate.Validate(); candidate._acceptedSnapshot = candidate.EncodeSnapshot(); Commit(candidate); return result;
        }
        finally { _busy = false; }
    }

    private ContactBody PlatformBody(EntityId entity, EcsEntityHandle handle)
    {
        if (!entity.IsValid || handle == ControllerHandle || _session.Get(handle).Id != entity)
            throw new EcsException("LOCCTL_MOTION_OWNER");
        uint collider = _session.GetColliderId(entity);
        var bodies = _session.Physics.Bodies.Where(b => b.State.Definition.Id == collider).ToArray();
        if (bodies.Length != 1 || !bodies[0].IsStatic || !bodies[0].IsKinematic)
            throw new EcsException("LOCCTL_MOTION_KINEMATIC_BODY_REQUIRED");
        return bodies[0];
    }

    private void Validate()
    {
        if (_lineage.Length != 32 || _motions.Length > MaximumPlatformMotions
            || !_motions.Select(m => m.Entity).SequenceEqual(_motions.Select(m => m.Entity).Order())
            || _motions.Select(m => m.Entity).Distinct().Count() != _motions.Length
            || _motions.Select(m => m.Handle).Distinct().Count() != _motions.Length
            || _motions.Select(m => m.ColliderId).Distinct().Count() != _motions.Length)
            throw new EcsException("LOCCTL_MOTION_COUNT_ORDER");
        var manual = _session.PendingKinematicTargets;
        if (manual.Length + _motions.Length > 64) throw new EcsException("LOCCTL_TARGET_COUNT");
        foreach (var motion in _motions)
        {
            ValidateMotion(motion, terminalAllowed: false);
            if (manual.Any(t => t.Entity == motion.Entity || t.Handle == motion.Handle))
                throw new EcsException("LOCCTL_MOTION_TARGET_CONFLICT");
        }
    }

    private void ValidateMotion(LocomotionPlatformMotion motion, bool terminalAllowed)
    {
        if (motion.StartTick < 0 || motion.StartTick > Tick || motion.DurationTicks is < 1 or > MaximumMotionDurationTicks
            || motion.StartTick > long.MaxValue - motion.DurationTicks)
            throw new EcsException("LOCCTL_MOTION_TIME");
        long end = EndTick(motion);
        if (Tick > end || !terminalAllowed && Tick == end) throw new EcsException("LOCCTL_MOTION_TIME");
        void Axis(long start, long target)
        {
            if (Int128.Abs((Int128)start) > 1024 * S || Int128.Abs((Int128)target) > 1024 * S)
                throw new EcsException("LOCCTL_MOTION_POSITION");
            var distance = Int128.Abs((Int128)target - start);
            if ((distance + motion.DurationTicks - 1) / motion.DurationTicks > S / 8)
                throw new EcsException("LOCCTL_MOTION_SPEED");
        }
        Axis(motion.StartPosition.XRaw, motion.TargetPosition.XRaw);
        Axis(motion.StartPosition.YRaw, motion.TargetPosition.YRaw);
        Axis(motion.StartPosition.ZRaw, motion.TargetPosition.ZRaw);
        var body = PlatformBody(motion.Entity, motion.Handle);
        if (body.State.Definition.Id != motion.ColliderId || body.State.Orientation != motion.Orientation
            || body.State.Position != Sample(motion, Tick)) throw new EcsException("LOCCTL_MOTION_STATE");
    }

    private static long EndTick(LocomotionPlatformMotion motion) => checked(motion.StartTick + motion.DurationTicks);
    private static PhysicsVector3 Sample(LocomotionPlatformMotion motion, long tick)
    {
        long elapsed = checked(tick - motion.StartTick);
        if (elapsed is < 0 || elapsed > motion.DurationTicks) throw new EcsException("LOCCTL_MOTION_TIME");
        if (elapsed == 0) return motion.StartPosition;
        if (elapsed == motion.DurationTicks) return motion.TargetPosition;
        long Axis(long start, long target) => checked((long)((Int128)start + ((Int128)target - start) * elapsed / motion.DurationTicks));
        return new(Axis(motion.StartPosition.XRaw, motion.TargetPosition.XRaw),
            Axis(motion.StartPosition.YRaw, motion.TargetPosition.YRaw), Axis(motion.StartPosition.ZRaw, motion.TargetPosition.ZRaw));
    }
}
