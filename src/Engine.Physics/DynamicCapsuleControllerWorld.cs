using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct DynamicCapsuleControllerSettings(uint BodyId, long SkinRaw = Fix64.Scale / 4096);
/// <summary>This profile is supported throughout its horizontal trajectory by
/// an infinite static Plane with exact UnitY normal. Finite support is refused.</summary>
public readonly record struct DynamicCapsuleControllerState(uint GroundId, PhysicsVector3 GroundNormal,
    PhysicsVector3 Displacement);
public readonly record struct DynamicCapsuleControllerStepResult(DynamicsStepResult Dynamics,
    DynamicCapsuleControllerState State, RigidQueryHit[] StaticHits);

/// <summary>
/// A single upright prescribed capsule pushes primitive dynamic bodies along one
/// certified horizontal straight target above an infinite static UnitY Plane.
/// Meshes and static primitives are obstacles only; finite support is refused.
/// Dynamic response belongs exclusively to
/// the existing kinematic relative CCD/contact solver, including angular impulse,
/// friction, warm state and wake. The configured capsule mass is not an inverse
/// response mass: the existing kinematic mode has infinite response mass.
/// </summary>
public sealed partial class DynamicCapsuleControllerWorld
{
    public const string ContractId = "physics-dynamiccontroller-infinite-unitY-plane-support-horizontal-straighttarget-kinematicccd-primitive-explicitccd-fullsave-v16";
    public const string StabilizedContractId = ContractId + "|" + RigidDynamicsWorld.StabilizationV19ContractId;
    public bool StabilizationV19Enabled => _world.StabilizationV19Enabled;
    public string ActiveContractId => StabilizationV19Enabled ? StabilizedContractId : ContractId;
    private const long S = Fix64.Scale;
    private RigidDynamicsWorld _world;
    private DynamicCapsuleControllerState _state;
    private CapsuleControllerInput? _pendingInput;
    private bool _busy;
    public DynamicCapsuleControllerSettings Settings { get; }
    public DynamicCapsuleControllerState State => _state;
    public CapsuleControllerInput? PendingInput => _pendingInput;
    public long Tick => _world.Tick;
    public RigidDynamicsWorld World { get { Outside(); return RigidDynamicsWorld.Load(_world.Save()); } }

    public DynamicCapsuleControllerWorld(RigidDynamicsWorld world, DynamicCapsuleControllerSettings settings)
        : this(world, settings, false) { }

    /// <summary>Explicitly opt into the separately serialized v19 execution policy.</summary>
    public static DynamicCapsuleControllerWorld CreateStabilized(RigidDynamicsWorld world, DynamicCapsuleControllerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(world);
        return new(world.StabilizationV19Enabled ? RigidDynamicsWorld.Load(world.Save())
            : world.WithStabilizationV19(), settings, true);
    }

    private DynamicCapsuleControllerWorld(RigidDynamicsWorld world, DynamicCapsuleControllerSettings settings, bool allowStabilized)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.StabilizationV19Enabled && !allowStabilized)
            throw new RigidBodyException("DYNCTL_STABILIZATION_FACTORY_REQUIRED");
        ValidateSettings(settings); Settings = settings;
        _world = RigidDynamicsWorld.Load(world.Save()); ValidateProfile(_world);
        var actor = Actor(_world);
        if (actor.State.Velocity != default) throw new RigidBodyException("DYNCTL_INITIAL_VELOCITY");
        var query = StaticQuery(_world); ValidateStaticClearance(query, actor);
        var ground = RequireFlatGround(query, actor);
        _state = new(ground.TargetId, ground.Normal, default);
        ValidateState(); _ = EncodeSnapshot();
    }

    // The supplied authority is already private to this class or its caller's
    // private Step candidate. Public Resume/Load construct independent worlds.
    private DynamicCapsuleControllerWorld(RigidDynamicsWorld world, DynamicCapsuleControllerSettings settings,
        DynamicCapsuleControllerState state, CapsuleControllerInput? input)
    {
        ValidateSettings(settings); Settings = settings;
        _world = world; _state = state; _pendingInput = input;
        ValidateProfile(_world); ValidateState();
    }

    private void Outside() { if (_busy) throw new RigidBodyException("DYNCTL_REENTRANT"); }
    private static void ValidateSettings(DynamicCapsuleControllerSettings settings)
    {
        if (settings.BodyId == 0 || settings.SkinRaw < S / 4096 || settings.SkinRaw > S / 1024)
            throw new RigidBodyException("DYNCTL_SETTINGS");
    }
    public static void ValidateInput(CapsuleControllerInput input)
    {
        if (input.Jump) throw new RigidBodyException("DYNCTL_JUMP_UNSUPPORTED");
        if (input.Translation.YRaw != 0 || Int128.Abs((Int128)input.Translation.XRaw) > S / 32
            || Int128.Abs((Int128)input.Translation.ZRaw) > S / 32)
            throw new RigidBodyException("DYNCTL_INPUT");
    }
    public void SetInput(CapsuleControllerInput input) { Outside(); ValidateInput(input); _pendingInput = input; }
    public void ClearInput() { Outside(); _pendingInput = null; }

    private ContactBody Actor(RigidDynamicsWorld world) => world.Bodies.Single(b => b.State.Definition.Id == Settings.BodyId);
    private void ValidateProfile(RigidDynamicsWorld world)
    {
        if (world.ScaleProfileEnabled) throw new RigidBodyException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if (world.DiscreteJointPosition64Enabled) throw new RigidBodyException("CONTROLLER_JOINT_POSITION64_UNSUPPORTED");
        if(world.JointTypesProfileEnabled)throw new RigidBodyException("DYNCTL_JOINT_TYPES_PROFILE");
        var bodies = world.Bodies;
        if (!world.ContactManifoldCcdProfile) throw new RigidBodyException("DYNCTL_MANIFOLD_CCD_REQUIRED");
        if (world.Joints.Length != 0) throw new RigidBodyException("DYNCTL_JOINT_UNSUPPORTED");
        if (!world.KinematicBodies.AsSpan().SequenceEqual(new[] { Settings.BodyId }))
            throw new RigidBodyException("DYNCTL_KINEMATIC_PROFILE");
        if (world.PendingKinematicTargets.Length != 0) throw new RigidBodyException("DYNCTL_EXTERNAL_TARGET_UNSUPPORTED");
        if (bodies.Any(b => b.Geometry is null || b.Geometry.ShapeKind is not
            (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)))
            throw new RigidBodyException("DYNCTL_PRIMITIVE_PROFILE");
        var found = bodies.Where(b => b.State.Definition.Id == Settings.BodyId).ToArray();
        if (found.Length != 1 || !found[0].IsStatic || !found[0].IsKinematic
            || found[0].Geometry?.ShapeKind != RigidGeometryKind.Capsule
            || found[0].State.Orientation != PhysicsQuaternion.Identity || found[0].State.AngularMomentum != default)
            throw new RigidBodyException("DYNCTL_BODY");
        if (world.CollisionConfiguration?.For(Settings.BodyId).IsTrigger == true)
            throw new RigidBodyException("DYNCTL_BODY_TRIGGER");
        var dynamicIds = bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).Order().ToArray();
        if (!world.ContinuousBodies.AsSpan().SequenceEqual(dynamicIds))
            throw new RigidBodyException("DYNCTL_DYNAMIC_CCD_REQUIRED");
        ValidateContactBudget(world);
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
            throw new RigidBodyException("DYNCTL_STATIC_OVERLAP");
    }
    private static void ValidateContactBudget(RigidDynamicsWorld world)
    {
        // Unlike static controller terrain, dynamic touching is a valid solver
        // contact. Admit only the existing engine residual budget, never a new
        // controller depenetration/MTD or relaxed bound.
        if (world.Contacts.Any(c => c.PenetrationRaw > RigidContactWorld.MaximumResidualRaw))
            throw new RigidBodyException("DYNCTL_CONTACT_RESIDUAL");
    }
    private RigidQueryHit[] StaticCast(RigidDynamicsWorld query, ContactBody actor, PhysicsVector3 delta)
    {
        // Reuse the existing complete fixed-orientation separating-plane query.
        // This type belongs to Engine.Physics and uses this
        // existing internal API; it introduces no new trusted query shortcut.
        var hits = query.ControllerShapeCast(actor, delta, ActorFilter(query));
        if (hits.Any(h => h.StartedInside || h.Normal == default))
            throw new RigidBodyException("DYNCTL_QUERY_INITIAL");
        return hits;
    }
    private RigidQueryHit RequireFlatGround(RigidDynamicsWorld query, ContactBody actor)
    {
        long probe = checked(2 * Settings.SkinRaw + 2 * RigidShapeSweep.ContactBandRaw + 128);
        var hits = StaticCast(query, actor, new(0, -probe, 0));
        if (hits.Length == 0) throw new RigidBodyException("DYNCTL_STATIC_GROUND_REQUIRED");
        var first = hits[0];
        if (first.Normal != PhysicsVector3.UnitY) throw new RigidBodyException("DYNCTL_FLAT_GROUND_REQUIRED");
        var planes = query.Planes;
        var support = planes.Where(p => p.Id == first.TargetId).ToArray();
        if (support.Length != 1)
            throw new RigidBodyException("DYNCTL_FINITE_GROUND_UNSUPPORTED", $"collider={first.TargetId}");
        if (support[0].Normal != PhysicsVector3.UnitY)
            throw new RigidBodyException("DYNCTL_UNIT_Y_PLANE_REQUIRED", $"collider={first.TargetId}");
        if (first.DistanceRaw > Settings.SkinRaw + RigidShapeSweep.ContactBandRaw + 128)
            throw new RigidBodyException("DYNCTL_STATIC_GROUND_REQUIRED");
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
            throw new RigidBodyException("DYNCTL_GROUND_HEIGHT_CHANGE");
    }
    private long SafeFraction(PhysicsVector3 delta, RigidQueryHit hit)
    {
        long closing = -PhysicsVector3.Dot(delta, hit.Normal).Raw;
        if (closing <= 0) throw new RigidBodyException("DYNCTL_NONCLOSING_STATIC_HIT");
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
            throw new RigidBodyException("DYNCTL_STATE");
        var actor = Actor(_world);
        if (actor.State.Velocity != new PhysicsVector3(checked(displacement.XRaw * 64), 0, checked(displacement.ZRaw * 64)))
            throw new RigidBodyException("DYNCTL_STATE_VELOCITY");
        var query = StaticQuery(_world); ValidateStaticClearance(query, actor);
        var ground = RequireFlatGround(query, actor);
        if (_state.GroundId != ground.TargetId || _state.GroundNormal != ground.Normal)
            throw new RigidBodyException("DYNCTL_STATE_GROUND");
        ValidateContactBudget(_world);
    }

    public DynamicCapsuleControllerStepResult Step()
    {
        Outside(); _busy = true;
        try
        {
            if (_world.Tick == long.MaxValue) throw new RigidBodyException("DYNAMICS_TICK");
            ValidateProfile(_world); ValidateState();
            var candidate = RigidDynamicsWorld.Load(_world.Save());
            var actor = Actor(candidate); var input = _pendingInput ?? new CapsuleControllerInput(default);
            ValidateInput(input);
            var query = StaticQuery(candidate); var initialGround = RequireFlatGround(query, actor);
            var hits = StaticCast(query, actor, input.Translation);
            var displacement = hits.Length == 0 ? input.Translation
                : input.Translation * Fix64.FromRaw(SafeFraction(input.Translation, hits[0]));
            var target = actor.State.Position + displacement;
            if (target.YRaw != actor.State.Position.YRaw) throw new RigidBodyException("DYNCTL_GROUND_HEIGHT_CHANGE");
            var placed = At(actor, target); ValidateStaticClearance(query, placed);
            var targetGround = RequireFlatGround(query, placed);
            RequireSameGroundHeight(query, initialGround, query, targetGround);
            candidate.SetKinematicTargets([new(Settings.BodyId, target, actor.State.Orientation)]);
            var dynamics = candidate.StepWithControllerContacts(); // one Tick, no synthetic impulses or extra Step
            var finalActor = Actor(candidate);
            if (finalActor.State.Position != target || finalActor.State.Orientation != PhysicsQuaternion.Identity)
                throw new RigidBodyException("DYNCTL_TARGET_STATE");
            var finalQuery = StaticQuery(candidate); var ground = RequireFlatGround(finalQuery, finalActor);
            RequireSameGroundHeight(query, initialGround, finalQuery, ground);
            var state = new DynamicCapsuleControllerState(ground.TargetId, ground.Normal, displacement);
            var accepted = new DynamicCapsuleControllerWorld(candidate, Settings, state, null);
            _ = accepted.EncodeSnapshot(); // complete accepted snapshot before authority exchange
            var result = new DynamicCapsuleControllerStepResult(dynamics, state, hits.ToArray());
            _world = accepted._world; _state = accepted._state; _pendingInput = null;
            return result;
        }
        finally { _busy = false; }
    }

    public static DynamicCapsuleControllerWorld Resume(RigidDynamicsWorld world, DynamicCapsuleControllerSettings settings,
        DynamicCapsuleControllerState state, CapsuleControllerInput? pendingInput = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.StabilizationV19Enabled) throw new RigidBodyException("DYNCTL_STABILIZATION_FACTORY_REQUIRED");
        var result = new DynamicCapsuleControllerWorld(RigidDynamicsWorld.Load(world.Save()), settings, state, pendingInput);
        _ = result.EncodeSnapshot(); return result;
    }
    public static DynamicCapsuleControllerWorld ResumeStabilized(RigidDynamicsWorld world, DynamicCapsuleControllerSettings settings,
        DynamicCapsuleControllerState state, CapsuleControllerInput? pendingInput = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var owned = world.StabilizationV19Enabled ? RigidDynamicsWorld.Load(world.Save()) : world.WithStabilizationV19();
        var result = new DynamicCapsuleControllerWorld(owned, settings, state, pendingInput);
        _ = result.EncodeSnapshot(); return result;
    }
    public DynamicCapsuleControllerWorld Fork() { Outside(); return Load(Save()); }

    /// <summary>Same-Tick authoring candidate. The caller remains responsible for
    /// the complete ECS support owner/generation witness. This numeric class
    /// probes current static support and validates all current dynamic contacts.</summary>
    public DynamicCapsuleControllerWorld WithTopologyChanges(RigidDynamicsWorld world)
    {
        Outside(); ArgumentNullException.ThrowIfNull(world);
        if (world.StabilizationV19Enabled != _world.StabilizationV19Enabled)
            throw new RigidBodyException("STABILIZATION_TOPOLOGY_MODE");
        if (world.Tick != Tick || world.Settings != _world.Settings)
            throw new RigidBodyException("DYNCTL_TOPOLOGY_TICK_SETTINGS");
        var copy = RigidDynamicsWorld.Load(world.Save()); ValidateProfile(copy);
        var query = StaticQuery(copy); var actor = Actor(copy); ValidateStaticClearance(query, actor);
        var ground = RequireFlatGround(query, actor);
        var state = _state with { GroundId = ground.TargetId, GroundNormal = ground.Normal };
        var result = new DynamicCapsuleControllerWorld(copy, Settings, state, _pendingInput);
        _ = result.EncodeSnapshot(); return result;
    }
}
