using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct JointCapsuleControllerSettings(uint BodyId, long SkinRaw = Fix64.Scale / 4096);
/// <summary>This profile is supported throughout its horizontal trajectory by
/// an infinite static Plane with exact UnitY normal. Finite support is refused.</summary>
public readonly record struct JointCapsuleControllerState(uint GroundId, PhysicsVector3 GroundNormal,
    PhysicsVector3 Displacement);
public readonly record struct JointCapsuleControllerStepResult(DynamicsStepResult Dynamics,
    JointCapsuleControllerState State, RigidQueryHit[] StaticHits);

/// <summary>
/// A single upright prescribed capsule pushes primitive dynamic bodies along one
/// certified horizontal straight target above an infinite static UnitY Plane.
/// Meshes and static primitives are obstacles only; finite support is refused.
/// Dynamic response belongs exclusively to
/// the existing kinematic relative CCD/contact solver, including angular impulse,
/// friction, warm state, wake and bounded Ball/Hinge joint projection. The
/// capsule cannot itself be a Joint endpoint. The configured capsule mass is not an inverse
/// response mass: the existing kinematic mode has infinite response mass.
/// </summary>
public sealed partial class JointCapsuleControllerWorld
{
    public const string ContractId = "physics-jointcontroller-infinite-unitY-plane-support-horizontal-straighttarget-primitive-explicitccd-ballhinge32-jointcontactclosure-fullsave-v18";
    public const string ExecutionContractId = RigidDynamicsWorld.ControllerCcdContractId + "|"
        + RigidDynamicsWorld.JointControllerCcdContractId + "|" + RigidDynamicsWorld.JointCcdContractId + "|"
        + RigidJointSolver.ContractId + "|" + RigidShapeJointProjection.ContractId;
    public const string StabilizedContractId = ContractId + "|" + RigidDynamicsWorld.StabilizationV19ContractId;
    public bool StabilizationV19Enabled => _world.StabilizationV19Enabled;
    public string ActiveContractId => StabilizationV19Enabled ? StabilizedContractId : ContractId;
    public string ActiveExecutionContractId => StabilizationV19Enabled
        ? ExecutionContractId + "|" + RigidDynamicsWorld.StabilizationV19ContractId : ExecutionContractId;
    private const long S = Fix64.Scale;
    private RigidDynamicsWorld _world;
    private JointCapsuleControllerState _state;
    private CapsuleControllerInput? _pendingInput;
    private bool _busy;
    public JointCapsuleControllerSettings Settings { get; }
    public JointCapsuleControllerState State => _state;
    public CapsuleControllerInput? PendingInput => _pendingInput;
    public long Tick => _world.Tick;
    public RigidDynamicsWorld World { get { Outside(); return RigidDynamicsWorld.Load(_world.Save()); } }

    public JointCapsuleControllerWorld(RigidDynamicsWorld world, JointCapsuleControllerSettings settings)
        : this(world, settings, false) { }

    /// <summary>Explicitly opt into the separately serialized v19 execution policy.</summary>
    public static JointCapsuleControllerWorld CreateStabilized(RigidDynamicsWorld world, JointCapsuleControllerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(world);
        return new(world.StabilizationV19Enabled ? RigidDynamicsWorld.Load(world.Save())
            : world.WithStabilizationV19(), settings, true);
    }

    private JointCapsuleControllerWorld(RigidDynamicsWorld world, JointCapsuleControllerSettings settings, bool allowStabilized)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.StabilizationV19Enabled && !allowStabilized)
            throw new RigidBodyException("JNTCTL_STABILIZATION_FACTORY_REQUIRED");
        ValidateSettings(settings); Settings = settings;
        _world = RigidDynamicsWorld.Load(world.Save()); ValidateProfile(_world);
        var actor = Actor(_world);
        if (actor.State.Velocity != default) throw new RigidBodyException("JNTCTL_INITIAL_VELOCITY");
        var query = StaticQuery(_world); ValidateStaticClearance(query, actor);
        var ground = RequireFlatGround(query, actor);
        _state = new(ground.TargetId, ground.Normal, default);
        ValidateState(); _ = EncodeSnapshot();
    }

    // The supplied authority is already private to this class or its caller's
    // private Step candidate. Public Resume/Load construct independent worlds.
    private JointCapsuleControllerWorld(RigidDynamicsWorld world, JointCapsuleControllerSettings settings,
        JointCapsuleControllerState state, CapsuleControllerInput? input)
    {
        ValidateSettings(settings); Settings = settings;
        _world = world; _state = state; _pendingInput = input;
        ValidateProfile(_world); ValidateState();
    }

    private void Outside() { if (_busy) throw new RigidBodyException("JNTCTL_REENTRANT"); }
    private static void ValidateSettings(JointCapsuleControllerSettings settings)
    {
        if (settings.BodyId == 0 || settings.SkinRaw < S / 4096 || settings.SkinRaw > S / 1024)
            throw new RigidBodyException("JNTCTL_SETTINGS");
    }
    public static void ValidateInput(CapsuleControllerInput input)
    {
        if (input.Jump) throw new RigidBodyException("JNTCTL_JUMP_UNSUPPORTED");
        if (input.Translation.YRaw != 0 || Int128.Abs((Int128)input.Translation.XRaw) > S / 32
            || Int128.Abs((Int128)input.Translation.ZRaw) > S / 32)
            throw new RigidBodyException("JNTCTL_INPUT");
    }
    public void SetInput(CapsuleControllerInput input) { Outside(); ValidateInput(input); _pendingInput = input; }
    public void ClearInput() { Outside(); _pendingInput = null; }

    private ContactBody Actor(RigidDynamicsWorld world) => world.Bodies.Single(b => b.State.Definition.Id == Settings.BodyId);
    private void ValidateProfile(RigidDynamicsWorld world)
    {
        if (world.ScaleProfileEnabled) throw new RigidBodyException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if (world.DiscreteJointPosition64Enabled) throw new RigidBodyException("CONTROLLER_JOINT_POSITION64_UNSUPPORTED");
        if(world.JointTypesProfileEnabled)throw new RigidBodyException("JNTCTL_JOINT_TYPES_PROFILE");
        var bodies = world.Bodies;
        if (!world.ContactManifoldCcdProfile) throw new RigidBodyException("JNTCTL_MANIFOLD_CCD_REQUIRED");
        if (!world.KinematicBodies.AsSpan().SequenceEqual(new[] { Settings.BodyId }))
            throw new RigidBodyException("JNTCTL_KINEMATIC_PROFILE");
        if (world.PendingKinematicTargets.Length != 0) throw new RigidBodyException("JNTCTL_EXTERNAL_TARGET_UNSUPPORTED");
        if (bodies.Any(b => b.Geometry is null || b.Geometry.ShapeKind is not
            (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)))
            throw new RigidBodyException("JNTCTL_PRIMITIVE_PROFILE");
        var found = bodies.Where(b => b.State.Definition.Id == Settings.BodyId).ToArray();
        if (found.Length != 1 || !found[0].IsStatic || !found[0].IsKinematic
            || found[0].Geometry?.ShapeKind != RigidGeometryKind.Capsule
            || found[0].State.Orientation != PhysicsQuaternion.Identity || found[0].State.AngularMomentum != default)
            throw new RigidBodyException("JNTCTL_BODY");
        if (world.CollisionConfiguration?.For(Settings.BodyId).IsTrigger == true)
            throw new RigidBodyException("JNTCTL_BODY_TRIGGER");
        var dynamicIds = bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).Order().ToArray();
        if (!world.ContinuousBodies.AsSpan().SequenceEqual(dynamicIds))
            throw new RigidBodyException("JNTCTL_DYNAMIC_CCD_REQUIRED");
        ValidateJoints(world, Settings.BodyId);
        ValidateContactBudget(world);
    }

    private static void ValidateJoints(RigidDynamicsWorld world, uint actorId)
    {
        var bodies = world.Bodies.ToDictionary(b => b.State.Definition.Id);
        int rows = 0;
        foreach (var joint in world.Joints)
        {
            if (joint.BodyA == actorId || joint.BodyB == actorId)
                throw new RigidBodyException("JNTCTL_ACTOR_ENDPOINT", $"joint={joint.Id}");
            if (!bodies.TryGetValue(joint.BodyA, out var a) || !bodies.TryGetValue(joint.BodyB, out var b))
                throw new RigidBodyException("JNTCTL_JOINT_BODY_ENDPOINT", $"joint={joint.Id}");
            if (a.IsKinematic || b.IsKinematic)
                throw new RigidBodyException("JNTCTL_JOINT_KINEMATIC_ENDPOINT", $"joint={joint.Id}");
            if (world.CollisionConfiguration?.For(joint.BodyA).IsTrigger == true
                || world.CollisionConfiguration?.For(joint.BodyB).IsTrigger == true)
                throw new RigidBodyException("JNTCTL_TRIGGER_ENDPOINT", $"joint={joint.Id}");
            if (a.IsStatic && b.IsStatic)
                throw new RigidBodyException("JNTCTL_JOINT_STATIC_ENDPOINTS", $"joint={joint.Id}");
            RigidJointSolver.Validate(joint, a, b);
            rows = checked(rows + RigidJointSolver.MaximumConstraintRows(joint));
            if (rows > RigidShapeJointProjection.MaximumJointRows)
                throw new RigidBodyException("JNTCTL_JOINT_ROW_BUDGET", $"rows={rows},limit=32");
        }
    }

    // No dynamic pose is treated as stationary terrain or supporting ground.
    // Author every Query body static, retain immutable filters/disabled pairs,
    // then set only dynamic target masks to zero in this ephemeral Query World.
    // No changes enter the owned dynamics authority, its Tick or its metadata.
    private RigidDynamicsWorld StaticQuery(RigidDynamicsWorld world)
    {
        var bodies = world.Bodies;
        var dynamicIds = bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).ToHashSet();
        var collision = world.CollisionConfiguration;
        var filters = (collision?.Filters ?? []).Where(f => !dynamicIds.Contains(f.Id))
            .Concat(dynamicIds.Select(id => (collision?.For(id) ?? new ColliderCollisionFilter(id, 1, uint.MaxValue))
                with { Mask = 0 }));
        var queryBodies = bodies.Select(b => new ContactBody(b.State with { Velocity = default, AngularMomentum = default }, true, b.Geometry));
        return new(queryBodies, world.Planes, world.Settings, meshes: world.Meshes,
            collision: new RigidCollisionConfiguration(filters, collision?.DisabledPairs));
    }
    private RigidQueryFilter ActorFilter(RigidDynamicsWorld query)
    {
        var f = query.CollisionConfiguration?.For(Settings.BodyId) ?? new(Settings.BodyId, 1, uint.MaxValue);
        return new(f.Layer, f.Mask, Settings.BodyId, false);
    }
    private void ValidateStaticClearance(RigidDynamicsWorld query, ContactBody body)
    {
        if (query.Overlap(body, ActorFilter(query)).Length != 0)
            throw new RigidBodyException("JNTCTL_STATIC_OVERLAP");
    }
    private static void ValidateContactBudget(RigidDynamicsWorld world)
    {
        // Unlike static controller terrain, dynamic touching is a valid solver
        // contact. Admit only the existing engine residual budget, never a new
        // controller depenetration/MTD or relaxed bound.
        if (world.Contacts.Any(c => c.PenetrationRaw > RigidContactWorld.MaximumResidualRaw))
            throw new RigidBodyException("JNTCTL_CONTACT_RESIDUAL");
    }
    private RigidQueryHit[] StaticCast(RigidDynamicsWorld query, ContactBody actor, PhysicsVector3 delta)
    {
        // Reuse the existing complete fixed-orientation separating-plane query.
        // This type belongs to Engine.Physics and uses this
        // existing internal API; it introduces no new trusted query shortcut.
        var hits = query.ControllerShapeCast(actor, delta, ActorFilter(query));
        if (hits.Any(h => h.StartedInside || h.Normal == default))
            throw new RigidBodyException("JNTCTL_QUERY_INITIAL");
        return hits;
    }
    private RigidQueryHit RequireFlatGround(RigidDynamicsWorld query, ContactBody actor)
    {
        long probe = checked(2 * Settings.SkinRaw + 2 * RigidShapeSweep.ContactBandRaw + 128);
        var hits = StaticCast(query, actor, new(0, -probe, 0));
        if (hits.Length == 0) throw new RigidBodyException("JNTCTL_STATIC_GROUND_REQUIRED");
        var first = hits[0];
        if (first.Normal != PhysicsVector3.UnitY) throw new RigidBodyException("JNTCTL_FLAT_GROUND_REQUIRED");
        var planes = query.Planes;
        var support = planes.Where(p => p.Id == first.TargetId).ToArray();
        if (support.Length != 1)
            throw new RigidBodyException("JNTCTL_FINITE_GROUND_UNSUPPORTED", $"collider={first.TargetId}");
        if (support[0].Normal != PhysicsVector3.UnitY)
            throw new RigidBodyException("JNTCTL_UNIT_Y_PLANE_REQUIRED", $"collider={first.TargetId}");
        if (first.DistanceRaw > Settings.SkinRaw + RigidShapeSweep.ContactBandRaw + 128)
            throw new RigidBodyException("JNTCTL_STATIC_GROUND_REQUIRED");
        return first;
    }
    private static void RequireSameGroundHeight(RigidDynamicsWorld startWorld, RigidQueryHit start,
        RigidDynamicsWorld endWorld, RigidQueryHit end)
    {
        // RequireFlatGround already certified each ID as an exact UnitY Plane.
        // With that normal, OffsetRaw is its constant world Y. Distinct coplanar
        // IDs are equivalent supports, but an implicit height change is refused.
        var initial = startWorld.Planes.Single(p => p.Id == start.TargetId);
        var final = endWorld.Planes.Single(p => p.Id == end.TargetId);
        if (initial.Normal != PhysicsVector3.UnitY || final.Normal != PhysicsVector3.UnitY
            || initial.OffsetRaw != final.OffsetRaw)
            throw new RigidBodyException("JNTCTL_GROUND_HEIGHT_CHANGE");
    }
    private long SafeFraction(PhysicsVector3 delta, RigidQueryHit hit)
    {
        long closing = -PhysicsVector3.Dot(delta, hit.Normal).Raw;
        if (closing <= 0) throw new RigidBodyException("JNTCTL_NONCLOSING_STATIC_HIT");
        Int128 numerator = (Int128)(Settings.SkinRaw + 64) * S;
        long retreat = checked((long)((numerator + closing - 1) / closing));
        return Math.Max(0, checked(hit.FractionRaw - retreat));
    }
    private static ContactBody At(ContactBody body, PhysicsVector3 position)
        => body with { State = body.State with { Position = position, Velocity = default, AngularMomentum = default } };

    private void ValidateState()
    {
        if (_pendingInput is { } input) ValidateInput(input);
        var displacement = _state.Displacement;
        if (_state.GroundId == 0 || _state.GroundNormal != PhysicsVector3.UnitY || displacement.YRaw != 0
            || Int128.Abs((Int128)displacement.XRaw) > S / 32 || Int128.Abs((Int128)displacement.ZRaw) > S / 32
            || _world.Tick == 0 && displacement != default)
            throw new RigidBodyException("JNTCTL_STATE");
        var actor = Actor(_world);
        if (actor.State.Velocity != new PhysicsVector3(checked(displacement.XRaw * 64), 0, checked(displacement.ZRaw * 64)))
            throw new RigidBodyException("JNTCTL_STATE_VELOCITY");
        var query = StaticQuery(_world); ValidateStaticClearance(query, actor);
        var ground = RequireFlatGround(query, actor);
        if (_state.GroundId != ground.TargetId || _state.GroundNormal != ground.Normal)
            throw new RigidBodyException("JNTCTL_STATE_GROUND");
        ValidateContactBudget(_world);
    }

    public JointCapsuleControllerStepResult Step()
    {
        Outside(); _busy = true;
        try
        {
            if (_world.Tick == long.MaxValue) throw new RigidBodyException("DYNAMICS_TICK");
            ValidateProfile(_world); ValidateState();
            var candidate = _world.ForkAcceptedJointControllerCandidate();
            var actor = Actor(candidate); var input = _pendingInput ?? new CapsuleControllerInput(default);
            ValidateInput(input);
            var query = StaticQuery(candidate); var initialGround = RequireFlatGround(query, actor);
            var hits = StaticCast(query, actor, input.Translation);
            var displacement = hits.Length == 0 ? input.Translation
                : input.Translation * Fix64.FromRaw(SafeFraction(input.Translation, hits[0]));
            var target = actor.State.Position + displacement;
            if (target.YRaw != actor.State.Position.YRaw) throw new RigidBodyException("JNTCTL_GROUND_HEIGHT_CHANGE");
            var placed = At(actor, target); ValidateStaticClearance(query, placed);
            var targetGround = RequireFlatGround(query, placed);
            RequireSameGroundHeight(query, initialGround, query, targetGround);
            candidate.SetKinematicTargets([new(Settings.BodyId, target, actor.State.Orientation)]);
            var dynamics = candidate.StepWithJointControllerContacts(); // one Tick, no synthetic impulses or extra Step
            var finalActor = Actor(candidate);
            if (finalActor.State.Position != target || finalActor.State.Orientation != PhysicsQuaternion.Identity)
                throw new RigidBodyException("JNTCTL_TARGET_STATE");
            var finalQuery = StaticQuery(candidate); var ground = RequireFlatGround(finalQuery, finalActor);
            RequireSameGroundHeight(query, initialGround, finalQuery, ground);
            var state = new JointCapsuleControllerState(ground.TargetId, ground.Normal, displacement);
            var accepted = new JointCapsuleControllerWorld(candidate, Settings, state, null);
            _ = accepted.EncodeSnapshot(); // complete accepted snapshot before authority exchange
            var result = new JointCapsuleControllerStepResult(dynamics, state, hits.ToArray());
            _world = accepted._world; _state = accepted._state; _pendingInput = null;
            return result;
        }
        finally { _busy = false; }
    }

    public static JointCapsuleControllerWorld Resume(RigidDynamicsWorld world, JointCapsuleControllerSettings settings,
        JointCapsuleControllerState state, CapsuleControllerInput? pendingInput = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.StabilizationV19Enabled) throw new RigidBodyException("JNTCTL_STABILIZATION_FACTORY_REQUIRED");
        var result = new JointCapsuleControllerWorld(RigidDynamicsWorld.Load(world.Save()), settings, state, pendingInput);
        _ = result.EncodeSnapshot(); return result;
    }
    public static JointCapsuleControllerWorld ResumeStabilized(RigidDynamicsWorld world, JointCapsuleControllerSettings settings,
        JointCapsuleControllerState state, CapsuleControllerInput? pendingInput = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var owned = world.StabilizationV19Enabled ? RigidDynamicsWorld.Load(world.Save()) : world.WithStabilizationV19();
        var result = new JointCapsuleControllerWorld(owned, settings, state, pendingInput);
        _ = result.EncodeSnapshot(); return result;
    }
    public JointCapsuleControllerWorld Fork() { Outside(); return Load(Save()); }

    /// <summary>Same-Tick authoring candidate. The caller remains responsible for
    /// the complete ECS support owner/generation witness. This numeric class
    /// probes current static support and validates all current dynamic contacts.</summary>
    public JointCapsuleControllerWorld WithTopologyChanges(RigidDynamicsWorld world)
    {
        Outside(); ArgumentNullException.ThrowIfNull(world);
        if (world.StabilizationV19Enabled != _world.StabilizationV19Enabled)
            throw new RigidBodyException("STABILIZATION_TOPOLOGY_MODE");
        if (world.Tick != Tick || world.Settings != _world.Settings)
            throw new RigidBodyException("JNTCTL_TOPOLOGY_TICK_SETTINGS");
        var copy = RigidDynamicsWorld.Load(world.Save()); ValidateProfile(copy);
        var query = StaticQuery(copy); var actor = Actor(copy); ValidateStaticClearance(query, actor);
        var ground = RequireFlatGround(query, actor);
        var state = _state with { GroundId = ground.TargetId, GroundNormal = ground.Normal };
        var result = new JointCapsuleControllerWorld(copy, Settings, state, _pendingInput);
        _ = result.EncodeSnapshot(); return result;
    }
}
