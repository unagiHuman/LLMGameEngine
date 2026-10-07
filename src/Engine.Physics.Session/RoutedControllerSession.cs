using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

public enum PlatformRouteMode : uint { Once = 1, Loop = 2, PingPong = 3 }
public readonly record struct PlatformRouteLeg(PhysicsVector3 TargetPosition, int DurationTicks, long YawSpeedRaw = 0);
public sealed record PlatformRoutePlan(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    long StartTick, PhysicsVector3 StartPosition, PlatformRouteMode Mode, PlatformRouteLeg[] Legs);

/// <summary>Saved routes schedule ordinary Integrated24 motions at successful tick boundaries.
/// The nested session remains the sole simulation authority.</summary>
public sealed partial class RoutedControllerSession : IControllerSceneAuthoring
{
    public const string ContractId = "routed-controller-integrated24-single-authority-fullhandle-absolute-phase-once-loop-pingpong-atomic-v25";
    public const int MaximumPlatformRoutes = 63, MaximumRouteLegs = 8;
    public const int MaximumPlatformMotions = IntegratedControllerSession.MaximumPlatformMotions;
    public const int MaximumMotionDurationTicks = IntegratedControllerSession.MaximumMotionDurationTicks;
    private const long S = Fix64.Scale;
    private IntegratedControllerSession _inner;
    private PlatformRoutePlan[] _routes = [];
    private readonly byte[] _lineage;
    private byte[] _acceptedSnapshot = null!;
    private bool _busy;

    public CapsuleControllerSettings Settings => _inner.Settings;
    public EntityId ControllerEntity => _inner.ControllerEntity;
    public EcsEntityHandle ControllerHandle => _inner.ControllerHandle;
    public long Tick => _inner.Tick;
    public int PendingCount => _inner.PendingCount;
    public CapsuleControllerState State => _inner.State;
    public CapsuleControllerInput? PendingInput => _inner.PendingInput;
    public MutableControllerSupport? Ground { get { Outside(); return _inner.Ground; } }
    public MutableControllerSupport? StepTarget { get { Outside(); return _inner.StepTarget; } }
    public IntegratedControllerSession IntegratedSession { get { Outside(); return _inner.Fork(); } }
    public MutableRigidSession Session { get { Outside(); return _inner.Session; } }
    public RigidDynamicsWorld Physics { get { Outside(); return _inner.Physics; } }
    public EcsWorld World { get { Outside(); return _inner.World; } }
    public EcsEntityState[] Entities { get { Outside(); return _inner.Entities; } }
    public EcsComponentSchema[] Schemas { get { Outside(); return _inner.Schemas; } }
    public EcsSystemDefinition[] Systems { get { Outside(); return _inner.Systems; } }
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return _inner.PhysicsBindings; } }
    public MutableJointBinding[] JointBindings { get { Outside(); return _inner.JointBindings; } }
    public IntegratedPlatformMotion[] PlatformMotions { get { Outside(); return _inner.PlatformMotions; } }
    public MutableControllerKinematicTarget[] PendingKinematicTargets { get { Outside(); return _inner.PendingKinematicTargets; } }
    public PlatformRoutePlan[] Routes { get { Outside(); return CopyRoutes(_routes); } }

    public RoutedControllerSession(RigidDynamicsWorld world, IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity, CapsuleControllerSettings settings, IEnumerable<EcsComponentSchema>? extraSchemas = null,
        ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
        : this(new IntegratedControllerSession(world, bindings, controllerEntity, settings, extraSchemas, seed, systems)) { }

    public RoutedControllerSession(IntegratedControllerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _inner = session.Fork(); _lineage = InitialLineage(); Validate(); _acceptedSnapshot = EncodeSnapshot();
    }
    private RoutedControllerSession(IntegratedControllerSession inner, PlatformRoutePlan[] routes, byte[] lineage)
    {
        _inner = inner; _routes = CopyRoutes(routes); _lineage = lineage.ToArray();
        Validate(); _acceptedSnapshot = EncodeSnapshot();
    }
    private RoutedControllerSession(RoutedControllerSession accepted)
    {
        _inner = accepted._inner.Fork(); _routes = CopyRoutes(accepted._routes);
        _lineage = accepted._lineage.ToArray(); _acceptedSnapshot = accepted._acceptedSnapshot;
    }
    private static PlatformRoutePlan[] CopyRoutes(PlatformRoutePlan[] routes) =>
        routes.Select(r => r with { Legs = r.Legs.ToArray() }).ToArray();
    private void Outside() { if (_busy) throw new EcsException("ROUCTL_REENTRANT"); }
    private void Commit(RoutedControllerSession candidate)
    { _inner = candidate._inner; _routes = candidate._routes; _acceptedSnapshot = candidate._acceptedSnapshot; }
    private void Edit(Action<RoutedControllerSession> edit)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = new RoutedControllerSession(this); edit(candidate); candidate.Validate();
            candidate._acceptedSnapshot = candidate.EncodeSnapshot(); Commit(candidate);
        }
        finally { _busy = false; }
    }

    public bool TryGetHandle(EntityId entity, out EcsEntityHandle handle) { Outside(); return _inner.TryGetHandle(entity, out handle); }
    public EcsEntityState Get(EntityId entity) { Outside(); return _inner.Get(entity); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _inner.Get(handle); }
    public uint GetColliderId(EntityId entity) { Outside(); return _inner.GetColliderId(entity); }
    public MutableJointHandle GetJointHandle(uint id) { Outside(); return _inner.GetJointHandle(id); }
    public EcsComponent GetComponent(EntityId entity, ComponentId component) { Outside(); return _inner.GetComponent(entity, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _inner.Query(components); }
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition) => Edit(c => c._inner.QueueCreateBody(entity, addition));
    public void QueueDestroy(EcsEntityHandle handle) => Edit(c => c._inner.QueueDestroy(handle));
    public void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition) => Edit(c => c._inner.QueueCreatePlane(entity, addition));
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition) => Edit(c => c._inner.QueueCreateMesh(entity, addition));
    public void QueueDestroyTerrain(EcsEntityHandle handle) => Edit(c => c._inner.QueueDestroyTerrain(handle));
    public void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement) => Edit(c => c._inner.QueueEditBody(handle, expected, replacement));
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB) => Edit(c => c._inner.QueueCreateJoint(definition, bodyA, bodyB));
    public void QueueDestroyJoint(MutableJointHandle handle) => Edit(c => c._inner.QueueDestroyJoint(handle));
    public void QueueCreate(EcsEntityDefinition entity) => Edit(c => c._inner.QueueCreate(entity));
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) => Edit(c => c._inner.QueueAdd(handle, component));
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) => Edit(c => c._inner.QueueSet(handle, component));
    public void QueueRemove(EcsEntityHandle handle, ComponentId component) => Edit(c => c._inner.QueueRemove(handle, component));
    public void ClearCommands() => Edit(c => c._inner.ClearCommands());
    public uint NextRandomUInt32() { uint result = 0; Edit(c => result = c._inner.NextRandomUInt32()); return result; }
    public void SetInput(EcsEntityHandle handle, CapsuleControllerInput input) => Edit(c => c._inner.SetInput(handle, input));
    public void ClearInput(EcsEntityHandle handle) => Edit(c => c._inner.ClearInput(handle));

    public void SetPlatformRoute(EntityId entity, EcsEntityHandle handle, IEnumerable<PlatformRouteLeg> legs, PlatformRouteMode mode)
    {
        ArgumentNullException.ThrowIfNull(legs);
        Edit(c =>
        {
            var body = c.PlatformBody(entity, handle);
            var existing = c._routes.SingleOrDefault(r => r.Entity == entity || r.Handle == handle);
            if (existing is not null && (existing.Entity != entity || existing.Handle != handle)) throw new EcsException("ROUCTL_ROUTE_OWNER");
            if (c._inner.PendingKinematicTargets.Any(t => t.Entity == entity || t.Handle == handle)
                || c._inner.PlatformMotions.Any(m => (m.Entity == entity || m.Handle == handle) && existing is null))
                throw new EcsException("ROUCTL_ROUTE_MOTION_CONFLICT");
            var route = new PlatformRoutePlan(entity, handle, body.State.Definition.Id, c.Tick, body.State.Position,
                mode, legs.Take(MaximumRouteLegs + 1).ToArray());
            c.ValidateDefinition(route);
            if (existing is not null) c._inner.ClearPlatformMotion(entity, handle);
            c._routes = c._routes.Where(r => r.Entity != entity).Append(route).OrderBy(r => r.Entity).ToArray();
            c.Schedule(route);
        });
    }
    public void ClearPlatformRoute(EntityId entity, EcsEntityHandle handle)
    {
        Edit(c =>
        {
            _ = c.PlatformBody(entity, handle);
            var route = c._routes.SingleOrDefault(r => r.Entity == entity || r.Handle == handle);
            if (route is null) return;
            if (route.Entity != entity || route.Handle != handle) throw new EcsException("ROUCTL_ROUTE_OWNER");
            c._inner.ClearPlatformMotion(entity, handle); c._routes = c._routes.Where(r => r.Entity != entity).ToArray();
        });
    }
    public void SetPlatformMotion(EntityId entity, EcsEntityHandle handle, PhysicsVector3 target, int durationTicks, long yawSpeedRaw = 0)
    {
        Edit(c =>
        {
            if (c._routes.Any(r => r.Entity == entity || r.Handle == handle)) throw new EcsException("ROUCTL_ROUTE_MOTION_CONFLICT");
            c._inner.SetPlatformMotion(entity, handle, target, durationTicks, yawSpeedRaw);
        });
    }
    public void ClearPlatformMotion(EntityId entity, EcsEntityHandle handle)
    {
        Edit(c =>
        {
            c._inner.ClearPlatformMotion(entity, handle);
            c._routes = c._routes.Where(r => r.Entity != entity && r.Handle != handle).ToArray();
        });
    }
    public void ClearAllPlatformMotions()
    {
        Edit(c =>
        {
            foreach (var motion in c._inner.PlatformMotions) c._inner.ClearPlatformMotion(motion.Entity, motion.Handle);
            c._inner.SetKinematicTargets([]);
            c._routes = [];
        });
    }
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        Edit(c =>
        {
            var batch = targets.Take(MaximumPlatformRoutes + 1).ToArray();
            if (batch.Any(t => c._routes.Any(r => r.Entity == t.Entity || r.Handle == t.Handle))) throw new EcsException("ROUCTL_ROUTE_TARGET_CONFLICT");
            c._inner.SetKinematicTargets(batch);
        });
    }
    public IntegratedControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = new RoutedControllerSession(this); candidate.Validate();
            var priorLegs = candidate._routes.Select(r => candidate.Phase(r)).ToArray();
            var result = candidate._inner.Step(systems);
            var retained = new List<PlatformRoutePlan>();
            for (int i = 0; i < candidate._routes.Length; i++)
            {
                var route = candidate._routes[i]; var body = candidate.PlatformBody(route.Entity, route.Handle);
                if (body.State.Definition.Id != route.ColliderId) throw new EcsException("ROUCTL_ROUTE_OWNER");
                if (candidate.Tick == checked(priorLegs[i].StartTick + priorLegs[i].DurationTicks))
                {
                    if (route.Mode == PlatformRouteMode.Once && candidate.Tick - route.StartTick == Period(route)) continue;
                    candidate.Schedule(route);
                }
                retained.Add(route);
            }
            candidate._routes = retained.ToArray(); candidate.Validate(); candidate._acceptedSnapshot = candidate.EncodeSnapshot();
            Commit(candidate); return result;
        }
        finally { _busy = false; }
    }

    private ContactBody PlatformBody(EntityId entity, EcsEntityHandle handle)
    {
        if (!entity.IsValid || handle == ControllerHandle || _inner.Get(handle).Id != entity) throw new EcsException("ROUCTL_PLATFORM_OWNER");
        uint id = _inner.GetColliderId(entity); var body = _inner.Physics.Bodies.Single(b => b.State.Definition.Id == id);
        if (!body.IsStatic || !body.IsKinematic) throw new EcsException("ROUCTL_PLATFORM_KINEMATIC_REQUIRED"); return body;
    }
    private void Validate()
    {
        if (_lineage.Length != 32 || _routes.Length > MaximumPlatformRoutes
            || !_routes.Select(r => r.Entity).SequenceEqual(_routes.Select(r => r.Entity).Order())
            || _routes.Select(r => r.Entity).Distinct().Count() != _routes.Length
            || _routes.Select(r => r.Handle).Distinct().Count() != _routes.Length)
            throw new EcsException("ROUCTL_ROUTE_ORDER_COUNT");
        var motions = _inner.PlatformMotions;
        foreach (var route in _routes)
        {
            ValidateDefinition(route); var phase = Phase(route);
            var motion = motions.SingleOrDefault(m => m.Entity == route.Entity);
            if (motion.Entity != route.Entity || motion.Handle != route.Handle || motion.ColliderId != route.ColliderId
                || motion.StartTick != phase.StartTick || motion.DurationTicks != phase.DurationTicks
                || motion.StartPosition != phase.StartPosition || motion.TargetPosition != phase.TargetPosition
                || motion.YawSpeedRaw != phase.YawSpeedRaw) throw new EcsException("ROUCTL_ROUTE_SUBPLAN");
        }
    }
    private void ValidateDefinition(PlatformRoutePlan route)
    {
        var body = PlatformBody(route.Entity, route.Handle);
        if (body.State.Definition.Id != route.ColliderId) throw new EcsException("ROUCTL_ROUTE_OWNER");
        if (route.StartTick < 0 || route.StartTick > Tick || route.Legs.Length is < 1 or > MaximumRouteLegs
            || route.Mode is not (PlatformRouteMode.Once or PlatformRouteMode.Loop or PlatformRouteMode.PingPong))
            throw new EcsException("ROUCTL_ROUTE_DEFINITION");
        var position = route.StartPosition;
        foreach (var leg in route.Legs)
        {
            if (leg.DurationTicks is < 1 or > IntegratedControllerSession.MaximumMotionDurationTicks) throw new EcsException("ROUCTL_ROUTE_DURATION");
            void Axis(long a, long b)
            {
                var distance = Int128.Abs((Int128)b - a);
                if (Int128.Abs((Int128)a) > 1024 * S || Int128.Abs((Int128)b) > 1024 * S
                    || (distance + leg.DurationTicks - 1) / leg.DurationTicks > S / 8) throw new EcsException("ROUCTL_ROUTE_DISTANCE");
            }
            Axis(position.XRaw, leg.TargetPosition.XRaw); Axis(position.YRaw, leg.TargetPosition.YRaw); Axis(position.ZRaw, leg.TargetPosition.ZRaw);
            if (Int128.Abs((Int128)leg.YawSpeedRaw) > IntegratedCapsuleController.MaximumYawRateRaw
                || leg.YawSpeedRaw != 0 && (body.Geometry?.ShapeKind != RigidGeometryKind.Box || body.State.Orientation.XRaw != 0 || body.State.Orientation.ZRaw != 0))
                throw new EcsException("ROUCTL_ROUTE_YAW_PROFILE");
            position = leg.TargetPosition;
        }
        long nonzeroYaw = route.Legs.FirstOrDefault(l => l.YawSpeedRaw != 0).YawSpeedRaw;
        if (nonzeroYaw != 0)
            _ = IntegratedCapsuleController.ValidateYawRates(_inner.Physics, Settings, [new KinematicYawRate(route.ColliderId, nonzeroYaw)]);
        if (route.Mode == PlatformRouteMode.Loop && position != route.StartPosition) throw new EcsException("ROUCTL_ROUTE_LOOP_OPEN");
        long period = Period(route);
        if (route.Mode == PlatformRouteMode.Once && route.StartTick > long.MaxValue - period) throw new EcsException("ROUCTL_ROUTE_TIME");
    }
    private static long Period(PlatformRoutePlan route)
    {
        long duration = route.Legs.Sum(l => (long)l.DurationTicks);
        return route.Mode == PlatformRouteMode.PingPong ? checked(duration * 2) : duration;
    }
    private readonly record struct RoutePhase(long StartTick, int DurationTicks, PhysicsVector3 StartPosition,
        PhysicsVector3 TargetPosition, long YawSpeedRaw);
    private RoutePhase Phase(PlatformRoutePlan route)
    {
        long elapsed = checked(Tick - route.StartTick), period = Period(route);
        if (elapsed < 0 || route.Mode == PlatformRouteMode.Once && elapsed >= period) throw new EcsException("ROUCTL_ROUTE_TIME");
        long offset = elapsed % period;
        for (int i = 0; i < route.Legs.Length; i++)
        {
            var leg = route.Legs[i];
            if (offset < leg.DurationTicks) return Make(route, i, false, offset);
            offset -= leg.DurationTicks;
        }
        if (route.Mode == PlatformRouteMode.PingPong)
        {
            for (int i = route.Legs.Length - 1; i >= 0; i--)
            {
                var leg = route.Legs[i];
                if (offset < leg.DurationTicks) return Make(route, i, true, offset);
                offset -= leg.DurationTicks;
            }
        }
        throw new EcsException("ROUCTL_ROUTE_TIME");
    }
    private RoutePhase Make(PlatformRoutePlan route, int index, bool reverse, long offset)
    {
        var leg = route.Legs[index]; var previous = index == 0 ? route.StartPosition : route.Legs[index - 1].TargetPosition;
        long start = checked(Tick - offset);
        if (start > long.MaxValue - leg.DurationTicks) throw new EcsException("ROUCTL_ROUTE_TIME");
        return new(start, leg.DurationTicks, reverse ? leg.TargetPosition : previous,
            reverse ? previous : leg.TargetPosition, reverse ? -leg.YawSpeedRaw : leg.YawSpeedRaw);
    }
    private void Schedule(PlatformRoutePlan route)
    {
        var phase = Phase(route);
        if (phase.StartTick != Tick || PlatformBody(route.Entity, route.Handle).State.Position != phase.StartPosition)
            throw new EcsException("ROUCTL_ROUTE_BOUNDARY");
        _inner.SetPlatformMotion(route.Entity, route.Handle, phase.TargetPosition, phase.DurationTicks, phase.YawSpeedRaw);
    }
}
