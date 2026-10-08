using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct YawBoxCarrySettings(uint ActorId, uint FloorId,
    PhysicsVector3 LocalAnchor, long SkinRaw = Fix64.Scale / 4096);
public readonly record struct YawBoxCarryTarget(PhysicsQuaternion Orientation, int DurationTicks);
public readonly record struct YawBoxCarryPlan(PhysicsQuaternion Source, PhysicsQuaternion Target,
    long StartedTick, int DurationTicks);
public readonly record struct YawBoxCarryState(uint GroundId, PhysicsVector3 GroundNormal,
    PhysicsQuaternion FloorOrientation, PhysicsVector3 ActorPosition, PhysicsVector3 Carry);
public readonly record struct YawBoxCarryStepResult(long Tick, YawBoxCarryState State, RigidQueryHit[] SupportHits);

/// <summary>
/// Opt-in geometric carry on a finite, fixed-COM, pure-yaw Box. Tick is the outer
/// prescribed-motion clock. QueryWorld is an independent all-static Tick-0 view;
/// no rigid integration, Impulse, walking, translation or continuous Trigger runs.
/// The initial profile admits only static Sphere/Box/Capsule obstacles.
/// </summary>
public sealed partial class YawBoxCarryWorld
{
    public const string ContractId = "physics-yawboxcarry-only-absolutetick-nlerp-forwardanchor-norm8-guard20-cylinder-fullsave-v17";
    public const int MaximumDurationTicks = 4096;
    private const long S = Fix64.Scale, MatrixGuardRaw = 20;
    private RigidDynamicsWorld _queryWorld;
    private YawBoxCarryState _state;
    private long _tick;
    private YawBoxCarryTarget? _pendingTarget;
    private YawBoxCarryPlan? _plan;
    private readonly PhysicsVector3 _floorCenter;
    private readonly byte[] _sceneIdentity;
    private bool _busy;

    public YawBoxCarrySettings Settings { get; }
    public long Tick { get { Outside(); return _tick; } }
    public YawBoxCarryState State { get { Outside(); return _state; } }
    public YawBoxCarryTarget? PendingTarget { get { Outside(); return _pendingTarget; } }
    public YawBoxCarryPlan? Plan { get { Outside(); return _plan; } }
    public PhysicsVector3 FloorCenter { get { Outside(); return _floorCenter; } }
    public string SceneSha256 { get { Outside(); return Convert.ToHexString(_sceneIdentity).ToLowerInvariant(); } }
    public RigidDynamicsWorld QueryWorld { get { Outside(); return RigidDynamicsWorld.Load(_queryWorld.Save()); } }
    public PhysicsAabb ActorOrbitBounds { get { Outside(); return Orbit().ActorBounds; } }
    public PhysicsAabb FloorOrbitBounds { get { Outside(); return Orbit().FloorBounds; } }

    public YawBoxCarryWorld(RigidDynamicsWorld world, YawBoxCarrySettings settings)
    {
        ArgumentNullException.ThrowIfNull(world); ValidateSettings(settings); ValidateProfile(world, settings);
        Settings = settings; _queryWorld = RigidDynamicsWorld.Load(world.Save());
        var floor = Body(settings.FloorId); var actor = Body(settings.ActorId);
        _floorCenter = floor.State.Position;
        _state = new(settings.FloorId, PhysicsVector3.UnitY, floor.State.Orientation, actor.State.Position, default);
        _sceneIdentity = ComputeSceneIdentity(); ValidateComplete();
    }

    // Only the complete decoder calls this constructor; every field and all
    // geometry certificates are independently checked before returning an owner.
    private YawBoxCarryWorld(RigidDynamicsWorld world, YawBoxCarrySettings settings,
        YawBoxCarryState state, long tick, YawBoxCarryTarget? pending, YawBoxCarryPlan? plan,
        ReadOnlySpan<byte> sceneIdentity)
    {
        Settings = settings; _queryWorld = world; _state = state; _tick = tick;
        _pendingTarget = pending; _plan = plan;
        ValidateSettings(settings); ValidateProfile(world, settings);
        _floorCenter = Body(settings.FloorId).State.Position;
        _sceneIdentity = ComputeSceneIdentity();
        if (!_sceneIdentity.AsSpan().SequenceEqual(sceneIdentity)) throw new RigidBodyException("YAW_SCENE_IDENTITY");
        ValidateComplete();
    }

    private void Outside() { if (_busy) throw new RigidBodyException("YAW_REENTRANT"); }
    private ContactBody Body(uint id) => _queryWorld.Bodies.Single(b => b.State.Definition.Id == id);

    private static void ValidateSettings(YawBoxCarrySettings settings)
    {
        if (settings.ActorId == 0 || settings.FloorId == 0 || settings.ActorId == settings.FloorId
            || settings.SkinRaw < S / 4096 || settings.SkinRaw > S / 1024)
            throw new RigidBodyException("YAW_SETTINGS");
        if (settings.LocalAnchor.YRaw != 0 || Int128.Abs((Int128)settings.LocalAnchor.XRaw) > 4 * S
            || Int128.Abs((Int128)settings.LocalAnchor.ZRaw) > 4 * S)
            throw new RigidBodyException("YAW_ANCHOR_BOUNDS");
    }

    private static void ValidateProfile(RigidDynamicsWorld world, YawBoxCarrySettings settings)
    {
        if (world.ScaleProfileEnabled) throw new RigidBodyException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if(world.JointTypesProfileEnabled)throw new RigidBodyException("YAW_CARRY_JOINT_TYPES_PROFILE");
        if (world.Planes.Length != 0) throw new RigidBodyException("YAW_PLANE_UNSUPPORTED");
        if (world.Meshes.Length != 0) throw new RigidBodyException("YAW_MESH_UNSUPPORTED");
        if (world.Tick != 0 || world.ContactManifoldCcdProfile || world.KinematicBodies.Length != 0
            || world.PendingKinematicTargets.Length != 0 || world.ContinuousBodies.Length != 0
            || world.Joints.Length != 0 || world.JointStates.Length != 0 || world.ContactCache.Length != 0
            || world.TriggerPairs.Length != 0 || world.SleepStates.Length != 0
            || world.SleepConfiguration is not null || world.CollisionConfiguration is not null
            || world.Settings.Gravity != default || world.Settings.RestitutionRaw != 0 || world.Settings.FrictionRaw != 0)
            throw new RigidBodyException("YAW_WORLD_PROFILE");
        var bodies = world.Bodies;
        foreach (var body in bodies)
        {
            if (!body.IsStatic || body.IsKinematic || body.State.Velocity != default || body.State.AngularMomentum != default)
                throw new RigidBodyException("YAW_WORLD_PROFILE");
            if (body.Geometry is null) throw new RigidBodyException("YAW_BODY_GEOMETRY");
            if (body.Geometry.ShapeKind == RigidGeometryKind.Compound) throw new RigidBodyException("YAW_COMPOUND_UNSUPPORTED");
            if (body.Geometry.ShapeKind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
                throw new RigidBodyException("YAW_BODY_GEOMETRY");
        }
        var actor = Array.Find(bodies, b => b.State.Definition.Id == settings.ActorId);
        var floor = Array.Find(bodies, b => b.State.Definition.Id == settings.FloorId);
        if (actor.Geometry is not { ShapeKind: RigidGeometryKind.Capsule }
            || actor.State.Orientation != PhysicsQuaternion.Identity) throw new RigidBodyException("YAW_ACTOR_PROFILE");
        if (floor.Geometry is not { ShapeKind: RigidGeometryKind.Box }) throw new RigidBodyException("YAW_FLOOR_PROFILE");
        ValidateYaw(floor.State.Orientation);
    }

    private static void ValidateYaw(PhysicsQuaternion q)
    {
        if (q.XRaw != 0 || q.ZRaw != 0) throw new RigidBodyException("YAW_ORIENTATION");
        // The bound also prevents a malicious raw component from overflowing the
        // quaternion polynomial before the norm check can reject it.
        if (Int128.Abs((Int128)q.YRaw) > S + 8 || Int128.Abs((Int128)q.WRaw) > S + 8
            || Int128.Abs((Int128)q.SquaredNormRaw() - S) > 8) throw new RigidBodyException("YAW_ORIENTATION");
        if (q != q.Canonicalize()) throw new RigidBodyException("YAW_ORIENTATION_CANONICAL");
        var m = q.ToMatrix3();
        Int128 scaleSquared = (Int128)m.M11Raw * m.M11Raw + (Int128)m.M13Raw * m.M13Raw;
        if (scaleSquared < (Int128)(S - MatrixGuardRaw) * (S - MatrixGuardRaw)
            || scaleSquared > (Int128)(S + MatrixGuardRaw) * (S + MatrixGuardRaw)
            || m.M12Raw != 0 || m.M21Raw != 0 || m.M23Raw != 0 || m.M32Raw != 0
            || m.M22Raw != S || m.M33Raw != m.M11Raw || m.M31Raw != -m.M13Raw)
            throw new RigidBodyException("YAW_MATRIX_BOUND");
    }

    private PhysicsVector3 PositionFor(PhysicsQuaternion q)
    {
        var actor = Body(Settings.ActorId).Geometry!.Dimensions;
        var floor = Body(Settings.FloorId).Geometry!.Dimensions;
        var horizontal = _floorCenter + q.Rotate(Settings.LocalAnchor);
        return horizontal with { YRaw = checked(_floorCenter.YRaw + floor.YRaw + actor.YRaw + actor.XRaw + Settings.SkinRaw) };
    }

    private static long Ceiling(Int128 numerator, long denominator)
        => checked((long)((numerator + denominator - 1) / denominator));
    private static long CeilingLength(long x, long z)
    {
        UInt128 squared = checked((UInt128)((Int128)x * x) + (UInt128)((Int128)z * z));
        long root = PhysicsMath.SqrtNearest(squared);
        if ((UInt128)((Int128)root * root) < squared) root = checked(root + 1);
        return root;
    }
    private readonly record struct OrbitCertificate(PhysicsAabb ActorBounds, long ActorRadius,
        PhysicsAabb FloorBounds, long FloorRadius);
    private OrbitCertificate Orbit()
    {
        var actor = Body(Settings.ActorId).Geometry!.Dimensions;
        var floor = Body(Settings.FloorId).Geometry!.Dimensions;
        long margin = checked(Ceiling(((Int128)actor.XRaw + Settings.SkinRaw + 1) * S, S - MatrixGuardRaw) + 1);
        if ((Int128)floor.XRaw - Int128.Abs((Int128)Settings.LocalAnchor.XRaw) < margin
            || (Int128)floor.ZRaw - Int128.Abs((Int128)Settings.LocalAnchor.ZRaw) < margin)
            throw new RigidBodyException("YAW_SUPPORT_MARGIN");
        long rho = CeilingLength(Settings.LocalAnchor.XRaw, Settings.LocalAnchor.ZRaw);
        long actorRadius = checked(Ceiling((Int128)(S + MatrixGuardRaw) * rho, S) + 1 + actor.XRaw + Settings.SkinRaw);
        long floorRadius = checked(Ceiling((Int128)(S + MatrixGuardRaw) * CeilingLength(floor.XRaw, floor.ZRaw), S) + Settings.SkinRaw);
        long actorHeight = checked(actor.YRaw + actor.XRaw + Settings.SkinRaw);
        long actorY = checked(_floorCenter.YRaw + floor.YRaw + actor.YRaw + actor.XRaw + Settings.SkinRaw);
        long floorHeight = checked(floor.YRaw + Settings.SkinRaw);
        var a = new PhysicsAabb(new(checked(_floorCenter.XRaw - actorRadius), checked(actorY - actorHeight), checked(_floorCenter.ZRaw - actorRadius)),
            new(checked(_floorCenter.XRaw + actorRadius), checked(actorY + actorHeight), checked(_floorCenter.ZRaw + actorRadius)));
        var f = new PhysicsAabb(new(checked(_floorCenter.XRaw - floorRadius), checked(_floorCenter.YRaw - floorHeight), checked(_floorCenter.ZRaw - floorRadius)),
            new(checked(_floorCenter.XRaw + floorRadius), checked(_floorCenter.YRaw + floorHeight), checked(_floorCenter.ZRaw + floorRadius)));
        Bound(a.Min); Bound(a.Max); Bound(f.Min); Bound(f.Max);
        return new(a, actorRadius, f, floorRadius);
    }
    private static void Bound(PhysicsVector3 value)
    {
        if (Int128.Abs((Int128)value.XRaw) > 1024 * S || Int128.Abs((Int128)value.YRaw) > 1024 * S
            || Int128.Abs((Int128)value.ZRaw) > 1024 * S) throw new RigidBodyException("YAW_WORLD_BOUNDS");
    }

    private static bool CylinderClear(PhysicsAabb cylinder, PhysicsVector3 center, long radius, PhysicsAabb obstacle)
    {
        if (cylinder.Max.YRaw < obstacle.Min.YRaw || obstacle.Max.YRaw < cylinder.Min.YRaw) return true;
        Int128 dx = center.XRaw < obstacle.Min.XRaw ? (Int128)obstacle.Min.XRaw - center.XRaw
            : center.XRaw > obstacle.Max.XRaw ? (Int128)center.XRaw - obstacle.Max.XRaw : 0;
        Int128 dz = center.ZRaw < obstacle.Min.ZRaw ? (Int128)obstacle.Min.ZRaw - center.ZRaw
            : center.ZRaw > obstacle.Max.ZRaw ? (Int128)center.ZRaw - obstacle.Max.ZRaw : 0;
        return dx * dx + dz * dz > (Int128)radius * radius;
    }
    private void RequireWholeOrbit()
    {
        var orbit = Orbit();
        foreach (var obstacle in _queryWorld.Bodies)
        {
            uint id = obstacle.State.Definition.Id;
            if (id == Settings.ActorId || id == Settings.FloorId) continue;
            foreach (var leaf in RigidQueryGeometry.Leaves(obstacle))
            {
                // The outward bounds are those of the actual rounded affine
                // query primitive, not an ideal orthogonal Box approximation.
                var bounds = RigidQueryGeometry.Bounds(leaf);
                if (!CylinderClear(orbit.ActorBounds, _floorCenter, orbit.ActorRadius, bounds))
                    throw new RigidBodyException("YAW_ORBIT_ACTOR", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (!CylinderClear(orbit.FloorBounds, _floorCenter, orbit.FloorRadius, bounds))
                    throw new RigidBodyException("YAW_ORBIT_FLOOR", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    private RigidQueryHit[] ProbeSupport()
    {
        var actor = Body(Settings.ActorId); var floor = Body(Settings.FloorId);
        var a = actor.Geometry!.Dimensions;
        if (_queryWorld.Overlap(actor, new RigidQueryFilter(1, uint.MaxValue, Settings.ActorId, false)).Length != 0)
            throw new RigidBodyException("YAW_CURRENT_ACTOR_OVERLAP");
        if (_queryWorld.Overlap(floor, new RigidQueryFilter(1, uint.MaxValue, Settings.FloorId, false)).Length != 0)
            throw new RigidBodyException("YAW_CURRENT_FLOOR_OVERLAP");
        var bottom = actor.State.Position with { YRaw = checked(actor.State.Position.YRaw - a.YRaw - a.XRaw) };
        var hits = _queryWorld.Raycast(bottom, -PhysicsVector3.UnitY, checked(Settings.SkinRaw + 1),
            new RigidQueryFilter(1, uint.MaxValue, Settings.ActorId, false));
        if (hits.Length == 0 || hits[0].TargetId != Settings.FloorId || hits[0].Normal != PhysicsVector3.UnitY
            || hits[0].StartedInside || hits[0].ProximityBand || hits[0].DistanceRaw != Settings.SkinRaw)
            throw new RigidBodyException("YAW_CURRENT_SUPPORT");
        return hits;
    }

    private static long RationalRne(Int128 numerator, int denominator)
    {
        bool negative = numerator < 0; Int128 magnitude = Int128.Abs(numerator);
        Int128 quotient = magnitude / denominator, remainder = magnitude % denominator;
        if (2 * remainder > denominator || 2 * remainder == denominator && (quotient & 1) != 0) quotient++;
        return checked((long)(negative ? -quotient : quotient));
    }
    private static PhysicsQuaternion Sample(YawBoxCarryPlan plan, int elapsed)
    {
        if (elapsed == 0 || plan.Source == plan.Target) return plan.Source;
        if (elapsed == plan.DurationTicks) return plan.Target;
        var target = (Int128)plan.Source.YRaw * plan.Target.YRaw + (Int128)plan.Source.WRaw * plan.Target.WRaw < 0
            ? -plan.Target : plan.Target;
        long y = RationalRne((Int128)(plan.DurationTicks - elapsed) * plan.Source.YRaw + (Int128)elapsed * target.YRaw, plan.DurationTicks);
        long w = RationalRne((Int128)(plan.DurationTicks - elapsed) * plan.Source.WRaw + (Int128)elapsed * target.WRaw, plan.DurationTicks);
        if (!new PhysicsQuaternion(0, y, 0, w).TryNormalize(out var q)) throw new RigidBodyException("YAW_SAMPLER_ZERO");
        q = q.Canonicalize(); ValidateYaw(q); return q;
    }
    private static void ValidateDuration(int duration)
    {
        if (duration < 1 || duration > MaximumDurationTicks) throw new RigidBodyException("YAW_TARGET_DURATION");
    }
    private static void CarryBound(PhysicsVector3 carry)
    {
        if (carry.YRaw != 0 || Int128.Abs((Int128)carry.XRaw) > S / 8 || Int128.Abs((Int128)carry.ZRaw) > S / 8)
            throw new RigidBodyException("YAW_CARRY_BOUNDS");
    }
    private void Preflight(YawBoxCarryPlan plan)
    {
        ValidateYaw(plan.Source); ValidateYaw(plan.Target); ValidateDuration(plan.DurationTicks);
        if (plan.StartedTick < 0 || (Int128)plan.StartedTick + plan.DurationTicks > long.MaxValue)
            throw new RigidBodyException("YAW_PLAN_TICK");
        if (plan.Source != plan.Target) RequireWholeOrbit();
        var previous = PositionFor(plan.Source); Bound(previous);
        for (int k = 1; k <= plan.DurationTicks; k++)
        {
            var position = PositionFor(Sample(plan, k)); Bound(position);
            CarryBound(position - previous); previous = position;
        }
    }
    private bool Terminal() => _plan is { } p && (Int128)_tick - p.StartedTick == p.DurationTicks;
    private void ValidateComplete()
    {
        ValidateSettings(Settings); ValidateProfile(_queryWorld, Settings); _ = Orbit();
        if (_tick < 0) throw new RigidBodyException("YAW_STATE_TICK");
        if (_state.GroundId != Settings.FloorId || _state.GroundNormal != PhysicsVector3.UnitY
            || _state.FloorOrientation != Body(Settings.FloorId).State.Orientation
            || _state.ActorPosition != Body(Settings.ActorId).State.Position
            || _state.ActorPosition != PositionFor(_state.FloorOrientation)) throw new RigidBodyException("YAW_STATE_POSE");
        if (_plan is { } plan)
        {
            Preflight(plan); Int128 elapsed = (Int128)_tick - plan.StartedTick;
            if (elapsed < 1 || elapsed > plan.DurationTicks) throw new RigidBodyException("YAW_PLAN_TICK");
            int k = (int)elapsed;
            if (_state.FloorOrientation != Sample(plan, k)
                || _state.Carry != PositionFor(Sample(plan, k)) - PositionFor(Sample(plan, k - 1)))
                throw new RigidBodyException("YAW_PLAN_STATE");
        }
        else if (_state.Carry != default) throw new RigidBodyException("YAW_STATE_CARRY");
        CarryBound(_state.Carry);
        if (_pendingTarget is { } pending)
        {
            if (_plan is not null && !Terminal()) throw new RigidBodyException("YAW_TARGET_BUSY");
            Preflight(new(_state.FloorOrientation, pending.Orientation, _tick, pending.DurationTicks));
        }
        _ = ProbeSupport();
    }

    public void SetTarget(YawBoxCarryTarget target)
    {
        Outside(); _busy = true;
        try
        {
            if (_plan is not null && !Terminal()) throw new RigidBodyException("YAW_TARGET_BUSY");
            ValidateYaw(target.Orientation); ValidateDuration(target.DurationTicks);
            var candidate = Load(EncodeSnapshot()); candidate._pendingTarget = target;
            Commit(Load(candidate.EncodeSnapshot()));
        }
        finally { _busy = false; }
    }
    public void ClearTarget()
    {
        Outside(); _busy = true;
        try
        {
            var candidate = Load(EncodeSnapshot()); candidate._pendingTarget = null;
            Commit(Load(candidate.EncodeSnapshot()));
        }
        finally { _busy = false; }
    }
    public YawBoxCarryStepResult Step()
    {
        Outside(); _busy = true;
        try
        {
            if (_tick == long.MaxValue) throw new RigidBodyException("YAW_STATE_TICK");
            var candidate = Load(EncodeSnapshot());
            if (candidate._pendingTarget is { } pending)
            {
                candidate._plan = new(candidate._state.FloorOrientation, pending.Orientation, candidate._tick, pending.DurationTicks);
                candidate._pendingTarget = null;
            }
            else if (candidate.Terminal()) candidate._plan = null;
            long nextTick = candidate._tick + 1;
            var q = candidate._plan is { } plan ? Sample(plan, checked((int)(nextTick - plan.StartedTick))) : candidate._state.FloorOrientation;
            var position = candidate.PositionFor(q); var carry = position - candidate._state.ActorPosition; CarryBound(carry);
            var bodies = candidate._queryWorld.Bodies;
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i].State.Definition.Id == Settings.ActorId)
                    bodies[i] = bodies[i] with { State = bodies[i].State with { Position = position } };
                else if (bodies[i].State.Definition.Id == Settings.FloorId)
                    bodies[i] = bodies[i] with { State = bodies[i].State with { Orientation = q } };
            }
            candidate._queryWorld = new RigidDynamicsWorld(bodies, settings: candidate._queryWorld.Settings);
            candidate._tick = nextTick; candidate._state = new(Settings.FloorId, PhysicsVector3.UnitY, q, position, carry);
            var accepted = Load(candidate.EncodeSnapshot());
            var result = new YawBoxCarryStepResult(accepted._tick, accepted._state, accepted.ProbeSupport());
            Commit(accepted); return result;
        }
        finally { _busy = false; }
    }
    public YawBoxCarryWorld Fork() => Load(Save());

    private bool SameScene(YawBoxCarryWorld candidate)
    {
        if (Settings != candidate.Settings || _floorCenter != candidate._floorCenter
            || _queryWorld.Settings != candidate._queryWorld.Settings
            || !_sceneIdentity.AsSpan().SequenceEqual(candidate._sceneIdentity)) return false;
        var ours = _queryWorld.Bodies; var theirs = candidate._queryWorld.Bodies;
        if (ours.Length != theirs.Length) return false;
        for (int i = 0; i < ours.Length; i++)
        {
            var a = ours[i]; var b = theirs[i]; uint id = a.State.Definition.Id;
            if (a.State.Definition != b.State.Definition || a.IsStatic != b.IsStatic || a.IsKinematic != b.IsKinematic
                || !a.Geometry!.Equals(b.Geometry) || a.State.Velocity != b.State.Velocity || a.State.AngularMomentum != b.State.AngularMomentum
                || id != Settings.ActorId && a.State.Position != b.State.Position
                || id != Settings.FloorId && a.State.Orientation != b.State.Orientation) return false;
        }
        return true;
    }
    private void Commit(YawBoxCarryWorld candidate)
    {
        if (!SameScene(candidate)) throw new RigidBodyException("YAW_RESTORE_SCENE");
        _queryWorld = candidate._queryWorld; _state = candidate._state; _tick = candidate._tick;
        _pendingTarget = candidate._pendingTarget; _plan = candidate._plan;
    }
}
