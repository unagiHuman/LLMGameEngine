using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct IntegratedPlatformMotion(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    long StartTick, int DurationTicks, PhysicsVector3 StartPosition, PhysicsVector3 TargetPosition,
    PhysicsQuaternion Orientation, long YawSpeedRaw);
public sealed record IntegratedControllerStepResult(CapsuleControllerState State, DynamicsStepResult Dynamics,
    EcsStepResult Ecs, MutableRigidTopologyEvent[] TopologyEvents, EditableControllerImpulseEvent[] ImpulseEvents);

/// <summary>One mutable RIGSES22 authority for walking, Jump, translating/yaw platforms,
/// primitive dynamic contacts and Ball/Hinge responses. Plans are saved primary inputs.</summary>
public sealed partial class IntegratedControllerSession : IControllerSceneAuthoring
{
    public const string ContractId = "integrated-controller-single-rigid-ecs-fullhandle-platform-absolute-translation-yaw-rate-euler-joint32-atomic-v24";
    public const int MaximumPlatformMotions = 63, MaximumMotionDurationTicks = 65536;
    private const long S = Fix64.Scale;
    private MutableRigidSession _session;
    private CapsuleControllerState _state;
    private CapsuleControllerInput? _input;
    private IntegratedPlatformMotion[] _motions = [];
    private MutableControllerKinematicTarget[] _targets = [];
    private readonly EcsEntityHandle _controllerHandle;
    private readonly byte[] _lineage;
    private byte[] _acceptedSnapshot = null!;
    private bool _busy;
    public CapsuleControllerSettings Settings { get; }
    public EntityId ControllerEntity { get; }
    public EcsEntityHandle ControllerHandle => _controllerHandle;
    public long Tick => _session.Tick;
    public int PendingCount => _session.PendingCount;
    public CapsuleControllerState State => _state;
    public CapsuleControllerInput? PendingInput => _input;
    public MutableControllerSupport? Ground => Support(_state.GroundId);
    public MutableControllerSupport? StepTarget => Support(_state.StepProgress?.TargetId ?? 0);
    public MutableRigidSession Session { get { Outside(); return MutableRigidSession.Load(_session.Save()); } }
    public RigidDynamicsWorld Physics { get { Outside(); return _session.Physics; } }
    public EcsWorld World { get { Outside(); return _session.World; } }
    public EcsEntityState[] Entities { get { Outside(); return _session.Entities; } }
    public EcsComponentSchema[] Schemas => _session.Schemas;
    public EcsSystemDefinition[] Systems => _session.Systems;
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return _session.PhysicsBindings; } }
    public MutableJointBinding[] JointBindings { get { Outside(); return _session.JointBindings; } }
    public IntegratedPlatformMotion[] PlatformMotions { get { Outside(); return _motions.ToArray(); } }
    public MutableControllerKinematicTarget[] PendingKinematicTargets { get { Outside(); return _targets.ToArray(); } }

    public IntegratedControllerSession(RigidDynamicsWorld world, IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity, CapsuleControllerSettings settings, IEnumerable<EcsComponentSchema>? extraSchemas = null,
        ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        if(world.PendingKinematicTargets.Length!=0)throw new EcsException("INTCTL_INITIAL_TARGETS_USE_SESSION_API");
        Settings = settings; ControllerEntity = controllerEntity;
        _session = new(world, bindings, extraSchemas, seed, systems, editableController: true);
        _controllerHandle = _session.Get(controllerEntity).Handle;
        _state = IntegratedCapsuleController.Initialize(_session.Physics, Settings);
        _lineage = InitialLineage();
        Validate(); _acceptedSnapshot = EncodeSnapshot();
    }
    private IntegratedControllerSession(MutableRigidSession session, CapsuleControllerSettings settings, EntityId entity,
        EcsEntityHandle handle, CapsuleControllerState state, CapsuleControllerInput? input,
        IntegratedPlatformMotion[] motions, MutableControllerKinematicTarget[] targets, byte[] lineage)
    {
        _session = session; Settings = settings; ControllerEntity = entity; _controllerHandle = handle;
        _state = state; _input = input; _motions = motions.ToArray(); _targets = targets.ToArray(); _lineage = lineage.ToArray();
        Validate(); _acceptedSnapshot = EncodeSnapshot();
    }
    private IntegratedControllerSession(IntegratedControllerSession accepted)
    {
        _session = MutableRigidSession.Load(accepted._session.Save()); Settings = accepted.Settings;
        ControllerEntity = accepted.ControllerEntity; _controllerHandle = accepted._controllerHandle;
        _state = accepted._state; _input = accepted._input; _motions = accepted._motions.ToArray();
        _targets = accepted._targets.ToArray(); _lineage = accepted._lineage.ToArray(); _acceptedSnapshot = accepted._acceptedSnapshot;
    }
    private void Outside() { if (_busy) throw new EcsException("INTCTL_REENTRANT"); }
    private void Commit(IntegratedControllerSession accepted)
    { _session = accepted._session; _state = accepted._state; _input = accepted._input; _motions = accepted._motions; _targets = accepted._targets; _acceptedSnapshot = accepted._acceptedSnapshot; }
    private void Edit(Action<IntegratedControllerSession> edit)
    {
        Outside(); _busy = true;
        try { var candidate = new IntegratedControllerSession(this); edit(candidate); candidate.Validate(); candidate._acceptedSnapshot = candidate.EncodeSnapshot(); Commit(candidate); }
        finally { _busy = false; }
    }
    private void Validate()
    {
        if (_session.MaterialsEnabled || _session.JointTypesEnabled) throw new EcsException("CONTROLLER_MATERIAL_PROFILE_UNSUPPORTED");
        if (_lineage.Length != 32 || !_session.EditableControllerEnabled || !ControllerEntity.IsValid
            || _session.Get(_controllerHandle).Id != ControllerEntity || _session.GetColliderId(ControllerEntity) != Settings.BodyId)
            throw new EcsException("INTCTL_CONTROLLER_OWNER");
        _session.ValidateIntegratedControllerCommands(ControllerEntity, _controllerHandle, Settings);
        if(_session.Physics.PendingKinematicTargets.Length!=0)throw new EcsException("INTCTL_NESTED_TARGETS_UNSUPPORTED");
        IntegratedCapsuleController.ValidateState(_session.Physics, Settings, _state);
        if (_input is {} input) CapsuleControllerWorld.ValidateInput(input);
        if (_motions.Length + _targets.Length > 63 || !_motions.Select(m => m.Entity).SequenceEqual(_motions.Select(m => m.Entity).Order())
            || _motions.Select(m => m.Entity).Distinct().Count() != _motions.Length || _motions.Select(m => m.Handle).Distinct().Count() != _motions.Length)
            throw new EcsException("INTCTL_TARGET_ORDER_COUNT");
        foreach (var motion in _motions) ValidateMotion(motion, false);
        _ = IntegratedCapsuleController.ValidateYawRates(_session.Physics,Settings,_motions.Where(m=>m.YawSpeedRaw!=0).Select(m=>new KinematicYawRate(m.ColliderId,m.YawSpeedRaw)));
        if (!_targets.Select(t => t.Entity).SequenceEqual(_targets.Select(t => t.Entity).Order()) || _targets.Select(t => t.Entity).Distinct().Count() != _targets.Length)
            throw new EcsException("INTCTL_TARGET_ORDER_COUNT");
        var physics = _session.Physics;
        foreach (var target in _targets)
        {
            _ = PlatformBody(target.Entity, target.Handle);
            if (_motions.Any(m => m.Entity == target.Entity || m.Handle == target.Handle)) throw new EcsException("INTCTL_MOTION_TARGET_CONFLICT");
        }
        physics.SetKinematicTargets(_targets.Select(t => new KinematicTarget(_session.GetColliderId(t.Entity), t.Position, t.Orientation)));
    }
    public bool TryGetHandle(EntityId entity, out EcsEntityHandle handle) { Outside(); return _session.TryGetHandle(entity, out handle); }
    public EcsEntityState Get(EntityId entity) { Outside(); return _session.Get(entity); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _session.Get(handle); }
    public uint GetColliderId(EntityId entity) { Outside(); return _session.GetColliderId(entity); }
    public MutableJointHandle GetJointHandle(uint id) { Outside(); return _session.GetJointHandle(id); }
    public EcsComponent GetComponent(EntityId entity, ComponentId component) { Outside(); return _session.GetComponent(entity, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _session.Query(components); }
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition) => Edit(c => c._session.QueueCreateBody(entity, addition));
    public void QueueDestroy(EcsEntityHandle handle) => Edit(c => c._session.QueueDestroy(handle));
    public void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition) => Edit(c => c._session.QueueCreatePlane(entity, addition));
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition) => Edit(c => c._session.QueueCreateMesh(entity, addition));
    public void QueueDestroyTerrain(EcsEntityHandle handle) => Edit(c => c._session.QueueDestroyTerrain(handle));
    public void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement) => Edit(c => c._session.QueueEditBody(handle, expected, replacement));
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB) => Edit(c => c._session.QueueCreateJoint(definition, bodyA, bodyB));
    public void QueueDestroyJoint(MutableJointHandle handle) => Edit(c => c._session.QueueDestroyJoint(handle));
    public void QueueCreate(EcsEntityDefinition entity) => Edit(c => c._session.QueueCreate(entity));
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) => Edit(c => c._session.QueueAdd(handle, component));
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) => Edit(c => c._session.QueueSet(handle, component));
    public void QueueRemove(EcsEntityHandle handle, ComponentId component) => Edit(c => c._session.QueueRemove(handle, component));
    public void ClearCommands() => Edit(c => c._session.ClearPending());
    public uint NextRandomUInt32() { uint result = 0; Edit(c => result = c._session.NextRandomUInt32()); return result; }
    private void InputOwner(EcsEntityHandle handle)
    { Outside(); if (handle != _controllerHandle || _session.Get(handle).Id != ControllerEntity) throw new EcsException("INTCTL_INPUT_OWNER"); }
    public void SetInput(EcsEntityHandle handle, CapsuleControllerInput input) { InputOwner(handle); CapsuleControllerWorld.ValidateInput(input); Edit(c => c._input = input); }
    public void ClearInput(EcsEntityHandle handle) { InputOwner(handle); Edit(c => c._input = null); }
    public void SetPlatformMotion(EntityId entity, EcsEntityHandle handle, PhysicsVector3 target, int durationTicks, long yawSpeedRaw = 0)
    {
        Edit(c =>
        {
            var body = c.PlatformBody(entity, handle);
            if (c._targets.Any(t => t.Entity == entity || t.Handle == handle)) throw new EcsException("INTCTL_MOTION_TARGET_CONFLICT");
            c._motions = c._motions.Where(m => m.Entity != entity).Append(new(entity, handle, body.State.Definition.Id, c.Tick,
                durationTicks, body.State.Position, target, body.State.Orientation, yawSpeedRaw)).OrderBy(m => m.Entity).ToArray();
        });
    }
    public void ClearPlatformMotion(EntityId entity, EcsEntityHandle handle)
    { Edit(c => { _ = c.PlatformBody(entity, handle); c._motions = c._motions.Where(m => m.Entity != entity).ToArray(); }); }
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    { ArgumentNullException.ThrowIfNull(targets); Edit(c => c._targets = targets.Take(64).OrderBy(t => t.Entity).ToArray()); }
    public IntegratedControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var c = new IntegratedControllerSession(this); c.Validate();
            var targets = c._targets.Concat(c._motions.Select(m => new MutableControllerKinematicTarget(m.Entity, m.Handle, Sample(m, checked(c.Tick + 1)), m.Orientation))).ToArray();
            var rates = c._motions.Where(m => m.YawSpeedRaw != 0).Select(m => new KinematicYawRate(m.ColliderId, m.YawSpeedRaw)).OrderBy(r => r.BodyId).ToArray();
            var result = c._session.StepIntegratedController(ControllerEntity, _controllerHandle, Settings, _state, _input, targets, rates, systems);
            c._state = result.State; c._input = null; c._targets = [];
            c._motions = c._motions.Select(m => m with { Orientation = c.PlatformBody(m.Entity, m.Handle).State.Orientation }).ToArray();
            foreach (var motion in c._motions) c.ValidateMotion(motion, true);
            c._motions = c._motions.Where(m => c.Tick < EndTick(m)).ToArray();
            c.Validate(); c._acceptedSnapshot = c.EncodeSnapshot(); Commit(c); return result;
        }
        finally { _busy = false; }
    }
    private ContactBody PlatformBody(EntityId entity, EcsEntityHandle handle)
    {
        if (!entity.IsValid || handle == ControllerHandle || _session.Get(handle).Id != entity) throw new EcsException("INTCTL_PLATFORM_OWNER");
        uint id = _session.GetColliderId(entity); var body = _session.Physics.Bodies.Single(b => b.State.Definition.Id == id);
        if (!body.IsStatic || !body.IsKinematic) throw new EcsException("INTCTL_PLATFORM_KINEMATIC_REQUIRED"); return body;
    }
    private void ValidateMotion(IntegratedPlatformMotion m, bool terminal)
    {
        if (m.StartTick < 0 || m.StartTick > Tick || m.DurationTicks is < 1 or > MaximumMotionDurationTicks
            || m.StartTick > long.MaxValue - m.DurationTicks || Tick > EndTick(m) || !terminal && Tick == EndTick(m)) throw new EcsException("INTCTL_MOTION_TIME");
        var body = PlatformBody(m.Entity, m.Handle);
        if (body.State.Definition.Id != m.ColliderId || body.State.Position != Sample(m, Tick) || body.State.Orientation != m.Orientation) throw new EcsException("INTCTL_MOTION_STATE");
        void Axis(long a, long b)
        { var distance = Int128.Abs((Int128)b - a); if (Int128.Abs((Int128)a) > 1024 * S || Int128.Abs((Int128)b) > 1024 * S || (distance + m.DurationTicks - 1) / m.DurationTicks > S / 8) throw new EcsException("INTCTL_MOTION_DISTANCE"); }
        Axis(m.StartPosition.XRaw, m.TargetPosition.XRaw); Axis(m.StartPosition.YRaw, m.TargetPosition.YRaw); Axis(m.StartPosition.ZRaw, m.TargetPosition.ZRaw);
        if (Int128.Abs((Int128)m.YawSpeedRaw) > 4 * S || m.YawSpeedRaw != 0 && (body.Geometry?.ShapeKind != RigidGeometryKind.Box || m.Orientation.XRaw != 0 || m.Orientation.ZRaw != 0)) throw new EcsException("INTCTL_YAW_PROFILE");
    }
    private static long EndTick(IntegratedPlatformMotion m) => checked(m.StartTick + m.DurationTicks);
    private static PhysicsVector3 Sample(IntegratedPlatformMotion m, long tick)
    {
        long elapsed = checked(tick - m.StartTick); if (elapsed < 0 || elapsed > m.DurationTicks) throw new EcsException("INTCTL_MOTION_TIME");
        if (elapsed == 0) return m.StartPosition; if (elapsed == m.DurationTicks) return m.TargetPosition;
        long Axis(long a, long b) => checked((long)((Int128)a + ((Int128)b - a) * elapsed / m.DurationTicks));
        return new(Axis(m.StartPosition.XRaw, m.TargetPosition.XRaw), Axis(m.StartPosition.YRaw, m.TargetPosition.YRaw), Axis(m.StartPosition.ZRaw, m.TargetPosition.ZRaw));
    }
    private MutableControllerSupport? Support(uint id)
    {
        Outside(); if (id == 0) return null; var owner = _session.PhysicsBindings.Single(b => b.ColliderId == id);
        var physics = _session.Physics; var body = physics.Bodies.Where(b => b.State.Definition.Id == id).ToArray();
        var kind = body.Length != 0 ? PhysicsEntityColliderKind.Body : physics.Planes.Any(p => p.Id == id) ? PhysicsEntityColliderKind.Plane : PhysicsEntityColliderKind.Mesh;
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("integrated24-support-definition-v1"u8); writer.Write((uint)kind); writer.Write(id);
        if (body.Length != 0)
        {
            var b = body[0]; var d = b.State.Definition;
            writer.Write((uint)d.Shape); writer.Write(d.MassRaw); WriteVector(writer, d.Dimensions);
            writer.Write(b.IsStatic); writer.Write(b.IsKinematic); WriteQuaternion(writer, b.State.Orientation);
            if (!b.IsKinematic) WriteVector(writer, b.State.Position);
            writer.Write(physics.ContinuousBodies.Contains(id));
        }
        else if (kind == PhysicsEntityColliderKind.Plane)
        { var p = physics.Planes.Single(p => p.Id == id); WriteVector(writer, p.Normal); writer.Write(p.OffsetRaw); }
        else
        { var m = physics.Meshes.Single(m => m.Id == id); WriteVector(writer, m.Position); writer.Write(Convert.FromHexString(m.Mesh.AssetHash)); }
        var filter = physics.CollisionConfiguration?.Filters.SingleOrDefault(f => f.Id == id) ?? default;
        if (filter.Id == 0) filter = new(id, 1, uint.MaxValue);
        writer.Write(filter.Layer); writer.Write(filter.Mask); writer.Write(filter.IsTrigger);
        var disabled = (physics.CollisionConfiguration?.DisabledPairs ?? []).Where(p => p.ColliderA == id || p.ColliderB == id).ToArray();
        writer.Write(disabled.Length); foreach (var p in disabled) { writer.Write(p.ColliderA); writer.Write(p.ColliderB); }
        writer.Flush();
        return new(owner.EntityId, _session.Get(owner.EntityId).Handle, id, kind, Convert.ToHexStringLower(SHA256.HashData(stream.ToArray())));
    }
}
