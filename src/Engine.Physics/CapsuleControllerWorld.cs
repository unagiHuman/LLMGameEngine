using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct CapsuleControllerSettings(uint BodyId,
    long GravityRaw = -8 * Fix64.Scale, long SkinRaw = Fix64.Scale / 4096,
    long StepHeightRaw = Fix64.Scale / 16, long GroundSnapRaw = Fix64.Scale / 64,
    long MinimumGroundNormalYRaw = 3 * Fix64.Scale / 4,
    long MaximumFallSpeedRaw = 4 * Fix64.Scale, long JumpSpeedRaw = 2 * Fix64.Scale);
public readonly record struct CapsuleControllerInput(PhysicsVector3 Translation, bool Jump = false);
/// <summary>A certified bounded step destination. Actual movement is cast separately each tick.</summary>
public readonly record struct CapsuleControllerStepProgress(PhysicsVector3 Origin, PhysicsVector3 Target,
    uint TargetId, long StartedTick, PhysicsVector3 Direction);
public readonly record struct CapsuleControllerState(bool Grounded, uint GroundId, PhysicsVector3 GroundNormal,
    long VerticalSpeedRaw, bool Stepped, PhysicsVector3 Carry, PhysicsVector3 Displacement)
{
    public CapsuleControllerStepProgress? StepProgress { get; init; }
}
public readonly record struct CapsuleControllerStepResult(DynamicsStepResult Dynamics,
    CapsuleControllerState State, RigidQueryHit[] Hits);

/// <summary>
/// A bounded upright capsule controller. Terrain is static or translation-only
/// kinematic; terrain carry precedes a frozen-terrain walk/slide/step/snap path.
/// The owned dynamics world records the final target and endpoint triggers.
/// </summary>
public sealed partial class CapsuleControllerWorld
{
    public const string ContractId = "physics-controller-upright-capsule-slide4-step1over16-serialcarry-stagedstep64-pending-fullsave-v9";
    private const long S = Fix64.Scale, Band = RigidShapeSweep.ContactBandRaw;
    private RigidDynamicsWorld _world;
    private CapsuleControllerState _state;
    private CapsuleControllerInput? _pendingInput;
    public CapsuleControllerSettings Settings { get; }
    public CapsuleControllerState State => _state;
    public CapsuleControllerInput? PendingInput => _pendingInput;
    public long Tick => _world.Tick;
    /// <summary>Independent complete copy. Mutating it never changes this controller.</summary>
    public RigidDynamicsWorld World => RigidDynamicsWorld.Load(_world.Save());

    public CapsuleControllerWorld(RigidDynamicsWorld world, CapsuleControllerSettings settings)
        : this(world, settings, false) { }
    private CapsuleControllerWorld(RigidDynamicsWorld world, CapsuleControllerSettings settings, bool largeWorldEnabled)
    {
        ArgumentNullException.ThrowIfNull(world); ValidateSettings(settings); Settings = settings;
        _largeWorldEnabled = largeWorldEnabled;
        _world = RigidDynamicsWorld.Load(world.Save()); ValidateProfile(_world);
        if (Controller(_world).State.Velocity != default) throw new RigidBodyException("CONTROLLER_INITIAL_VELOCITY");
        var query = QueryView(_world); var body = Controller(_world); ValidateClearance(query, body);
        if (ProbeGround(query, body) is { } ground) _state = new(true, ground.TargetId, ground.Normal, 0, false, default, default);
        ValidateState();
    }
    private CapsuleControllerWorld(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        CapsuleControllerState state, CapsuleControllerInput? input, bool largeWorldEnabled = false)
    {
        _largeWorldEnabled = largeWorldEnabled;
        ValidateSettings(settings); Settings = settings; _world = world; _state = state; _pendingInput = input;
        ValidateProfile(_world); ValidateState();
    }
    // Only an already accepted controller can supply this private copy. Its numeric
    // world is independently decoded; Settings/State/input keep that owner's proof.
    // No caller-provided World or State can enter this constructor.
    private CapsuleControllerWorld(CapsuleControllerWorld accepted)
    {
        Settings = accepted.Settings; _world = RigidDynamicsWorld.Load(accepted._world.Save());
        _largeWorldEnabled = accepted._largeWorldEnabled;
        _state = accepted._state; _pendingInput = accepted._pendingInput;
    }
    private static void ValidateSettings(CapsuleControllerSettings s)
    {
        if (s.BodyId == 0 || s.GravityRaw < -32 * S || s.GravityRaw > 0 || s.SkinRaw < S / 4096 || s.SkinRaw > S / 1024
            || s.StepHeightRaw < 0 || s.StepHeightRaw > S / 16 || s.GroundSnapRaw < 0 || s.GroundSnapRaw > S / 64
            || s.MinimumGroundNormalYRaw < S / 2 || s.MinimumGroundNormalYRaw > S
            || s.MaximumFallSpeedRaw <= 0 || s.MaximumFallSpeedRaw > 4 * S || s.JumpSpeedRaw < 0 || s.JumpSpeedRaw > 2 * S)
            throw new RigidBodyException("CONTROLLER_SETTINGS");
    }
    private ContactBody Controller(RigidDynamicsWorld world)
        => world.Bodies.Single(b => b.State.Definition.Id == Settings.BodyId);
    private void ValidateProfile(RigidDynamicsWorld world)
    {
        if (_largeWorldEnabled) _ = RequireLargeProfile(world.ScaleProfile);
        else if (world.ScaleProfileEnabled) throw new RigidBodyException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if (world.DiscreteJointPosition64Enabled) throw new RigidBodyException("CONTROLLER_JOINT_POSITION64_UNSUPPORTED");
        if(world.JointTypesProfileEnabled)throw new RigidBodyException("CONTROLLER_JOINT_TYPES_PROFILE");
        if (world.StabilizationV19Enabled) throw new RigidBodyException("CONTROLLER_STABILIZATION_UNSUPPORTED");
        var bodies = world.Bodies;
        if (bodies.Any(b => !b.IsStatic) || world.Joints.Length != 0) throw new RigidBodyException("CONTROLLER_WORLD_PROFILE");
        var found = bodies.Where(b => b.State.Definition.Id == Settings.BodyId).ToArray();
        if (found.Length != 1 || !found[0].IsKinematic || found[0].Geometry is not { ShapeKind: RigidGeometryKind.Capsule }
            || found[0].State.Orientation != PhysicsQuaternion.Identity || found[0].State.AngularMomentum != default)
            throw new RigidBodyException("CONTROLLER_BODY");
        if (_largeWorldEnabled) ValidateLargeTerrainProfile(world, bodies);
        if (world.CollisionConfiguration?.For(Settings.BodyId).IsTrigger == true) throw new RigidBodyException("CONTROLLER_BODY_TRIGGER");
        if (world.PendingKinematicTargets.Any(t => t.BodyId == Settings.BodyId)) throw new RigidBodyException("CONTROLLER_PENDING_TARGET");
    }
    /// <summary>Validate only the translation range of an input value. This does not validate or
    /// certify a World, controller state, entity owner, support or terrain target.</summary>
    public static void ValidateInput(CapsuleControllerInput input)
    {
        if (input.Translation.YRaw != 0 || Int128.Abs((Int128)input.Translation.XRaw) > S / 32 || Int128.Abs((Int128)input.Translation.ZRaw) > S / 32)
            throw new RigidBodyException("CONTROLLER_INPUT");
    }
    public void SetInput(CapsuleControllerInput input) { ValidateInput(input); _pendingInput = input; }
    /// <summary>Atomically replace the terrain target batch. The capsule target belongs to Step.</summary>
    public void SetKinematicTargets(IEnumerable<KinematicTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets); var batch = targets.Take(65).ToArray();
        if (batch.Any(t => t.BodyId == Settings.BodyId)) throw new RigidBodyException("CONTROLLER_PENDING_TARGET");
        var candidate = RigidDynamicsWorld.Load(_world.Save()); candidate.SetKinematicTargets(batch);
        _world = candidate;
    }
    private RigidQueryFilter QueryFilter(RigidDynamicsWorld world)
    {
        var f = world.CollisionConfiguration?.For(Settings.BodyId) ?? new(Settings.BodyId, 1, uint.MaxValue);
        return new(f.Layer, f.Mask, Settings.BodyId, false);
    }
    private RigidDynamicsWorld QueryView(RigidDynamicsWorld world, ContactBody[]? bodies = null, uint ignored = 0)
    {
        var authored = (bodies ?? world.Bodies).Select(b => new ContactBody(b.State with { Velocity = default, AngularMomentum = default }, true, b.Geometry)).ToArray();
        var collision = world.CollisionConfiguration;
        if (ignored != 0)
        {
            var original = collision?.For(ignored) ?? new ColliderCollisionFilter(ignored, 1, uint.MaxValue);
            collision = new((collision?.Filters ?? []).Where(f => f.Id != ignored).Append(original with { Mask = 0 }), collision?.DisabledPairs,
                scaleProfile: _largeWorldEnabled ? world.ScaleProfile : null);
        }
        return new(authored, world.Planes, world.Settings, meshes: world.Meshes, collision: collision,
            scaleProfile: _largeWorldEnabled ? world.ScaleProfile : null);
    }
    private void ValidateClearance(RigidDynamicsWorld query, ContactBody body)
    {
        if (query.Overlap(body, QueryFilter(query)).Length != 0) throw new RigidBodyException("CONTROLLER_INITIAL_OVERLAP");
    }
    private void ValidateState()
    {
        if (_pendingInput is { } input) ValidateInput(input);
        if (_world.Tick == 0 && (_state.VerticalSpeedRaw != 0 || _state.Stepped || _state.Carry != default || _state.Displacement != default || _state.StepProgress is not null))
            throw new RigidBodyException("CONTROLLER_STATE_TICK");
        if (_state.VerticalSpeedRaw < -Settings.MaximumFallSpeedRaw || _state.VerticalSpeedRaw > Settings.JumpSpeedRaw
            || Int128.Abs((Int128)_state.Carry.XRaw) > S / 8 || Int128.Abs((Int128)_state.Carry.YRaw) > S / 8 || Int128.Abs((Int128)_state.Carry.ZRaw) > S / 8
            || Int128.Abs((Int128)_state.Displacement.XRaw) > S / 8 || Int128.Abs((Int128)_state.Displacement.YRaw) > S / 8 || Int128.Abs((Int128)_state.Displacement.ZRaw) > S / 8)
            throw new RigidBodyException("CONTROLLER_STATE");
        var body = Controller(_world); var query = QueryView(_world); ValidateClearance(query, body);
        if (body.State.Velocity != new PhysicsVector3(checked(_state.Displacement.XRaw * 64), checked(_state.Displacement.YRaw * 64), checked(_state.Displacement.ZRaw * 64)))
            throw new RigidBodyException("CONTROLLER_STATE_VELOCITY");
        var ground = _state.Grounded || _world.Tick == 0 ? ProbeGround(query, body) : null;
        if (_world.Tick == 0 && (_state.Grounded != (ground is not null) || _state.GroundId != (ground?.TargetId ?? 0) || _state.GroundNormal != (ground?.Normal ?? default)))
            throw new RigidBodyException("CONTROLLER_STATE_GROUND");
        if (_state.Grounded)
        {
            if (_state.GroundId == 0 || _state.VerticalSpeedRaw != 0 || ground is not { } hit || hit.TargetId != _state.GroundId || hit.Normal != _state.GroundNormal)
                throw new RigidBodyException("CONTROLLER_STATE_GROUND");
        }
        else if (_state.GroundId != 0 || _state.GroundNormal != default || (_state.Stepped && _state.StepProgress is null)) throw new RigidBodyException("CONTROLLER_STATE_GROUND");
        if (_state.StepProgress is { } progress) ValidateStepProgress(query, body, progress);
    }
    public CapsuleControllerStepResult Step()
    {
        if (_world.Tick == long.MaxValue) throw new RigidBodyException("DYNAMICS_TICK");
        // This owner is accepted by construction or by the previous complete Step/Restore.
        // SetInput validates its value, and SetKinematicTargets changes future targets only.
        // The owned current geometry has not changed; movement and the new state are
        // fully checked below before either layer is published.
        var candidate = RigidDynamicsWorld.Load(_world.Save()); ValidateProfile(candidate);
        var initial = Controller(candidate); var input = _pendingInput ?? new CapsuleControllerInput(default); ValidateInput(input);
        var hits = new List<RigidQueryHit>();
        var endBodies = PredictedBodies(candidate); var carry = CarryTerrain(candidate, initial, endBodies, hits);
        var query = QueryView(candidate, endBodies); var carried = At(initial, initial.State.Position + carry);
        ValidateClearance(query, carried);
        var next = MoveFrozen(query, carried, input, hits); var displacement = next.Body.State.Position - initial.State.Position;
        if (Int128.Abs((Int128)displacement.XRaw) > S / 8 || Int128.Abs((Int128)displacement.YRaw) > S / 8 || Int128.Abs((Int128)displacement.ZRaw) > S / 8)
            throw new RigidBodyException("CONTROLLER_TARGET_DISTANCE");
        var targets = candidate.PendingKinematicTargets.Append(new KinematicTarget(Settings.BodyId, next.Body.State.Position, initial.State.Orientation));
        candidate.SetKinematicTargets(targets); var dynamics = candidate.Step();
        var state = new CapsuleControllerState(next.Ground is not null, next.Ground?.TargetId ?? 0, next.Ground?.Normal ?? default,
            next.VerticalSpeed, next.Stepped, carry, displacement) { StepProgress = next.Progress };
        // Validate all saved invariants on private authority before publishing either layer.
        var accepted = new CapsuleControllerWorld(candidate, Settings, state, null, _largeWorldEnabled);
        var ownedHits = hits.ToArray();
        _world = accepted._world; _state = accepted._state; _pendingInput = null;
        return new(dynamics, state, ownedHits);
    }
    private static ContactBody At(ContactBody body, PhysicsVector3 position)
        => body with { State = body.State with { Position = position, Velocity = default, AngularMomentum = default } };
}
