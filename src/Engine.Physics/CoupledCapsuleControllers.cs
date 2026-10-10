using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct KinematicAngularRate(uint BodyId, PhysicsVector3 AngularVelocity);
public readonly record struct CoupledControllerActor(CapsuleControllerSettings Settings,
    CapsuleControllerState State, CapsuleControllerInput Input);
public readonly record struct CoupledControllerResult(RigidDynamicsWorld World, CapsuleControllerState[] States,
    DynamicsStepResult Dynamics, RigidQueryHit[] Hits);

/// <summary>All upright prescribed actors plan from one starting world, then share one
/// Rigid Tick. Dynamic supports retain their real mass, velocity, contacts and joints.</summary>
public static class CoupledCapsuleControllers
{
    public const string ContractId = "physics-coupled-controller26-batch64-upright-infinite-response-general-rate4-box-plane-splitproof-startvelocitycarry-postsupport-oneworld-v1|"
        + RigidDynamicsWorld.CoupledControllerCcdContractId;
    public const string ConvexHullContractId = ContractId+"|controller-convex30-owned-solid-flat-hull-static-obstacle-face-support-prescribedtranslation-dynamic-nonrotating-support-explicitangularreject-finiteboundary-seed-guard1024-v2|"+RigidDynamicsWorld.ConvexHullQueryContractId+"|"+RigidDynamicsWorld.ConvexHullSweepContractId;
    /// <summary>Actor geometry remains upright Capsule. Convex geometry is admitted only as terrain or finite-mass response bodies.</summary>
    public static bool SupportsTerrainGeometry(RigidGeometry? geometry)=>geometry is not null&&(geometry.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule||geometry.ContainsConvexHull);
    public const int MaximumControllers = 64;
    public const long MaximumAngularSpeedRaw = 4 * Fix64.Scale;
    private const long S = Fix64.Scale, TickDuration = S / 64;

    private static CapsuleControllerSettings[] Settings(IEnumerable<CapsuleControllerSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(settings); var rows = settings.Take(MaximumControllers + 1).OrderBy(s => s.BodyId).ToArray();
        if (rows.Length is < 1 or > MaximumControllers || rows.Select(s => s.BodyId).Distinct().Count() != rows.Length)
            throw new RigidBodyException("COUPLED_ACTOR_COUNT_ID"); return rows;
    }
    public static void ValidateProfile(RigidDynamicsWorld world, IEnumerable<CapsuleControllerSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(world); var rows = Settings(settings);
        if (world.StabilizationV19Enabled) throw new RigidBodyException("COUPLED_STABILIZATION_UNSUPPORTED");
        foreach (var row in rows) IntegratedCapsuleController.ValidateProfile(world, row,world.ConvexHullProfileEnabled);
        var actors = rows.Select(r => Body(world, r.BodyId)).ToArray();
        for (int i = 0; i < actors.Length; i++) for (int j = i + 1; j < actors.Length; j++)
            if (world.QueryAllows(actors[j].State.Definition.Id, Filter(world, actors[i].State.Definition.Id))
                && RigidShapeCollision.Between(actors[i], actors[j]).Any(c => c.PenetrationRaw > 0))
                throw new RigidBodyException("COUPLED_ACTOR_OVERLAP");
    }
    public static KinematicAngularRate[] ValidateAngularRates(RigidDynamicsWorld world,
        IEnumerable<CapsuleControllerSettings> all, IEnumerable<KinematicAngularRate>? rates)
    {
        ArgumentNullException.ThrowIfNull(world); var ids = Settings(all).Select(s => s.BodyId).ToHashSet();
        var result = (rates ?? []).Take(65).OrderBy(r => r.BodyId).ToArray();
        if (result.Length > 64 || result.Select(r => r.BodyId).Distinct().Count() != result.Length) throw new RigidBodyException("COUPLED_ANGULAR_COUNT_ID");
        foreach (var rate in result)
        {
            var found = world.Bodies.Where(b => b.State.Definition.Id == rate.BodyId).ToArray();
            if(found.Length==1&&found[0].Geometry?.ContainsConvexHull==true&&rate.AngularVelocity!=default)
                throw new RigidBodyException("COUPLED_HULL_ANGULAR_RATE_UNSUPPORTED",$"collider={rate.BodyId}");
            if (rate.BodyId == 0 || ids.Contains(rate.BodyId) || found.Length != 1 || !found[0].IsKinematic
                || !(found[0].Geometry?.ShapeKind == RigidGeometryKind.Box||rate.AngularVelocity==default&&found[0].Geometry?.ContainsConvexHull==true)
                || RigidShapeGeometry.LengthCeiling(rate.AngularVelocity) > MaximumAngularSpeedRaw)
                throw new RigidBodyException("COUPLED_ANGULAR_RATE");
            if (world.CollisionConfiguration?.For(rate.BodyId).IsTrigger == true) throw new RigidBodyException("COUPLED_ANGULAR_TRIGGER");
        }
        return result;
    }
    public static CapsuleControllerState Initialize(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        IEnumerable<CapsuleControllerSettings> all)
    {
        var rows = Settings(all); Own(settings, rows); ValidateProfile(world, rows);
        if (Body(world, settings.BodyId).State.Velocity != default) throw new RigidBodyException("COUPLED_INITIAL_VELOCITY");
        var ground = CapsuleControllerWorld.ProbeIntegrated(world, Query(world, settings.BodyId, rows, includeDynamic: true), settings);
        var state = new CapsuleControllerState(ground is not null, ground?.TargetId ?? 0, ground?.Normal ?? default, 0, false, default, default);
        ValidateState(world, settings, state, rows); return state;
    }
    public static CapsuleControllerState Reprobe(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        CapsuleControllerState state, IEnumerable<CapsuleControllerSettings> all)
    {
        var rows = Settings(all); Own(settings, rows); ValidateProfile(world, rows);
        var ground = CapsuleControllerWorld.ProbeIntegrated(world, Query(world, settings.BodyId, rows, includeDynamic: true), settings);
        var next = state with { Grounded = ground is not null, GroundId = ground?.TargetId ?? 0, GroundNormal = ground?.Normal ?? default,
            VerticalSpeedRaw = ground is not null ? 0 : state.VerticalSpeedRaw, Stepped = false, StepProgress = null };
        ValidateState(world, settings, next, rows); return next;
    }
    public static void ValidateState(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        CapsuleControllerState state, IEnumerable<CapsuleControllerSettings> all)
    {
        var rows = Settings(all); Own(settings, rows); ValidateProfile(world, rows);
        CapsuleControllerWorld.ValidateIntegratedState(world, Query(world, settings.BodyId, rows, includeDynamic: true), settings, state);
    }
    private static void Own(CapsuleControllerSettings settings, CapsuleControllerSettings[] rows)
    { if (!rows.Contains(settings)) throw new RigidBodyException("COUPLED_ACTOR_SETTINGS"); }

    public static CoupledControllerResult Step(RigidDynamicsWorld world, IEnumerable<CoupledControllerActor> actors,
        IEnumerable<KinematicAngularRate>? rates = null, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null)
    {
        ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(actors);
        var inputs = actors.Take(MaximumControllers + 1).OrderBy(a => a.Settings.BodyId).ToArray();
        var rows = Settings(inputs.Select(a => a.Settings)); ValidateProfile(world, rows);
        foreach (var actor in inputs) { ValidateState(world, actor.Settings, actor.State, rows); CapsuleControllerWorld.ValidateInput(actor.Input); }
        if (world.Tick == long.MaxValue) throw new RigidBodyException("DYNAMICS_TICK");
        var angular = ValidateAngularRates(world, rows, rates); var candidate = RigidDynamicsWorld.Load(world.Save());
        var terrainTargets = candidate.PendingKinematicTargets.ToDictionary(t => t.BodyId);
        if (terrainTargets.Count + rows.Length > 64) throw new RigidBodyException("COUPLED_TARGET_COUNT");
        var actorIds = rows.Select(s => s.BodyId).ToHashSet();
        var future = candidate.Bodies.Select(b => Predicted(b, terrainTargets, angular)).ToArray();
        var plans = new CapsuleControllerWorld.IntegratedPlan[rows.Length]; var evidence = new List<RigidQueryHit>();
        for (int i = 0; i < inputs.Length; i++)
        {
            var row = inputs[i]; var initial = Body(candidate, row.Settings.BodyId); PhysicsVector3 carry = default;
            if (row.State.Grounded)
            {
                var support = candidate.Bodies.Where(b => b.State.Definition.Id == row.State.GroundId).ToArray();
                if (support.Length != 0 && (!support[0].IsStatic || support[0].IsKinematic))
                {
                    var body = support[0]; var next = future.Single(b => b.State.Definition.Id == body.State.Definition.Id);
                    var omega = body.IsKinematic ? angular.FirstOrDefault(r => r.BodyId == body.State.Definition.Id).AngularVelocity : RigidContactSolver.AngularVelocity(body);
                    if(body.Geometry?.ContainsConvexHull==true&&omega!=default)
                        throw new RigidBodyException("COUPLED_HULL_ROTATING_SUPPORT_UNSUPPORTED",$"actor={row.Settings.BodyId};collider={body.State.Definition.Id}");
                    var translation = body.IsKinematic && terrainTargets.TryGetValue(body.State.Definition.Id, out var target)
                        ? target.Position - body.State.Position : body.IsStatic ? default : body.State.Velocity * Fix64.FromRaw(TickDuration);
                    carry = translation + PhysicsVector3.Cross(omega, initial.State.Position - body.State.Position) * Fix64.FromRaw(TickDuration);
                    if (body.Geometry?.ShapeKind == RigidGeometryKind.Box)
                        carry = ProjectBoxSupport(initial, body, next, row.Settings, row.State.GroundNormal, carry);
                }
            }
            Bound(carry, "COUPLED_CARRY_DISTANCE");
            var query = Query(candidate, row.Settings.BodyId, rows, poses: future, dynamicSupport: row.State.Grounded ? row.State.GroundId : 0);
            plans[i] = CapsuleControllerWorld.PlanIntegrated(candidate, query, row.Settings, row.State, row.Input, carry);
            var delta = plans[i].Target.State.Position - initial.State.Position; Bound(delta, "COUPLED_TARGET_DISTANCE");
            evidence.AddRange(plans[i].Hits);
            CertifyTerrain(candidate, row.Settings, initial, delta, actorIds, terrainTargets, angular, evidence);
        }
        bool mayClamp = terrainTargets.Count == 0 && angular.All(r => r.AngularVelocity == default)
            && inputs.All(a => !a.State.Grounded || !candidate.Bodies.Any(b => b.State.Definition.Id == a.State.GroundId && !b.IsStatic));
        long commonFraction = S;
        for (int i = 0; i < inputs.Length; i++) for (int j = i + 1; j < inputs.Length; j++)
        {
            uint aid = rows[i].BodyId, bid = rows[j].BodyId;
            if (!candidate.QueryAllows(bid, Filter(candidate, aid))) continue;
            var a = Body(candidate, aid); var b = Body(candidate, bid);
            var relative = plans[i].Target.State.Position - a.State.Position - (plans[j].Target.State.Position - b.State.Position);
            if (relative == default || AxisSeparates(a, b, relative)) continue;
            var query = SingleQuery(candidate, aid, bid);
            var hits = query.ControllerShapeCast(a, relative, Filter(candidate, aid)); evidence.AddRange(hits);
            foreach (var hit in hits)
            {
                if (!mayClamp) throw new RigidBodyException("COUPLED_ACTOR_PATH", $"actors={aid}/{bid}");
                long closing = -PhysicsVector3.Dot(relative, hit.Normal).Raw;
                long fraction = 0;
                if (!hit.StartedInside && hit.Normal != default && closing > 0)
                {
                    Int128 numerator = (Int128)(Math.Max(rows[i].SkinRaw, rows[j].SkinRaw) + 64) * S;
                    long retreat = checked((long)((numerator + closing - 1) / closing));
                    fraction = Math.Max(0, checked(hit.FractionRaw - retreat));
                }
                commonFraction = Math.Min(commonFraction, fraction);
            }
        }
        if (commonFraction < S)
        {
            for (int i = 0; i < plans.Length; i++)
            {
                var initial = Body(candidate, rows[i].BodyId); var plan = plans[i];
                var delta = (plan.Target.State.Position - initial.State.Position) * Fix64.FromRaw(commonFraction);
                plans[i] = plan with { Target = plan.Target with { State = plan.Target.State with { Position = initial.State.Position + delta } },
                    State = plan.State with { Displacement = delta, VerticalSpeedRaw = (Fix64.FromRaw(plan.State.VerticalSpeedRaw) * Fix64.FromRaw(commonFraction)).Raw } };
                CertifyTerrain(candidate, rows[i], initial, delta, actorIds, terrainTargets, angular, evidence);
            }
            for (int i = 0; i < plans.Length; i++) for (int j = i + 1; j < plans.Length; j++)
            {
                var a = Body(candidate, rows[i].BodyId); var b = Body(candidate, rows[j].BodyId);
                if (!candidate.QueryAllows(rows[j].BodyId, Filter(candidate, rows[i].BodyId))) continue;
                var relative = plans[i].Target.State.Position - a.State.Position - (plans[j].Target.State.Position - b.State.Position);
                if (relative == default || AxisSeparates(a, b, relative)) continue;
                var hits = SingleQuery(candidate, rows[i].BodyId, rows[j].BodyId).ControllerShapeCast(a, relative, Filter(candidate, rows[i].BodyId));
                evidence.AddRange(hits);
                if (hits.Length != 0) throw new RigidBodyException("COUPLED_ACTOR_CLAMP_PATH", $"actors={rows[i].BodyId}/{rows[j].BodyId}");
            }
        }
        candidate.SetKinematicTargets(candidate.PendingKinematicTargets.Concat(plans.Select((p, i) =>
            new KinematicTarget(rows[i].BodyId, p.Target.State.Position, p.Target.State.Orientation))));
        var dynamics = candidate.StepWithCoupledControllerContacts(angular, wrenches, impulses);
        var states = new CapsuleControllerState[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            if (Body(candidate, rows[i].BodyId).State.Position != plans[i].Target.State.Position) throw new RigidBodyException("COUPLED_ACTOR_DRIFT");
            var next = plans[i].State;
            var ground = CapsuleControllerWorld.ProbeIntegrated(candidate, Query(candidate, rows[i].BodyId, rows, includeDynamic: true), rows[i]);
            if (next.VerticalSpeedRaw > 0) ground = null;
            next = next with { Grounded = ground is not null, GroundId = ground?.TargetId ?? 0, GroundNormal = ground?.Normal ?? default,
                VerticalSpeedRaw = ground is not null ? 0 : next.VerticalSpeedRaw, Stepped = next.Stepped && (ground is not null || next.StepProgress is not null) };
            ValidateState(candidate, rows[i], next, rows); states[i] = next;
        }
        _ = candidate.Save(); return new(candidate, states, dynamics, evidence.ToArray());
    }
    private static ContactBody Predicted(ContactBody body, Dictionary<uint, KinematicTarget> targets, KinematicAngularRate[] rates)
    {
        var velocity = body.IsKinematic ? targets.TryGetValue(body.State.Definition.Id, out var t)
            ? (t.Position - body.State.Position) * Fix64.FromInt64(64) : default : body.State.Velocity;
        var omega = body.IsKinematic ? rates.FirstOrDefault(r => r.BodyId == body.State.Definition.Id).AngularVelocity : RigidContactSolver.AngularVelocity(body);
        var q = body.State.Orientation;
        if (!body.IsStatic || body.IsKinematic)
            for (int i = 0; i < 4 && omega != default; i++)
            {
                var derivative = new PhysicsQuaternion(omega.XRaw, omega.YRaw, omega.ZRaw, 0) * q;
                q += derivative * Fix64.FromRaw(S / 512);
                if (!q.TryNormalize(out q)) throw new RigidBodyException("COUPLED_PREDICTED_ORIENTATION"); q = q.Canonicalize();
            }
        return body with { State = body.State with { Position = body.State.Position + velocity * Fix64.FromRaw(TickDuration), Orientation = q } };
    }
    private static PhysicsVector3 ProjectBoxSupport(ContactBody actor, ContactBody start, ContactBody support,
        CapsuleControllerSettings settings, PhysicsVector3 groundNormal, PhysicsVector3 carry)
    {
        PhysicsVector3 axis = default; long alignment = long.MinValue, extent = 0;
        foreach (var local in new[] { PhysicsVector3.UnitX, PhysicsVector3.UnitY, PhysicsVector3.UnitZ })
        {
            var direction = start.State.Orientation.Rotate(local);
            if (!direction.TryNormalize(out direction)) throw new RigidBodyException("COUPLED_SUPPORT_NORMAL");
            long dot = PhysicsVector3.Dot(direction, groundNormal).Raw;
            if (Math.Abs(dot) <= alignment) continue;
            alignment = Math.Abs(dot); axis = dot < 0 ? -local : local;
            extent = local.XRaw != 0 ? support.Geometry!.Dimensions.XRaw : local.YRaw != 0 ? support.Geometry!.Dimensions.YRaw : support.Geometry!.Dimensions.ZRaw;
        }
        if (alignment < S - 1024) throw new RigidBodyException("COUPLED_SUPPORT_FACE");
        var normal = support.State.Orientation.Rotate(axis);
        // A face crossing the walkable threshold still supplies geometry for
        // this Tick; ProbeGround releases it. Do not preserve Grounded artificially.
        if (!normal.TryNormalize(out normal) || normal.YRaw < S / 4) throw new RigidBodyException("COUPLED_SUPPORT_PROJECTION");
        var dimensions = actor.Geometry!.Dimensions; var center = actor.State.Position + carry;
        var relative = center - support.State.Position;
        var gap = PhysicsVector3.Dot(normal, relative).Raw - extent - dimensions.XRaw
            - (Fix64.FromRaw(dimensions.YRaw) * Fix64.FromRaw(normal.YRaw)).Raw;
        long rise = (Fix64.FromRaw(checked(settings.SkinRaw + 16 - gap)) / Fix64.FromRaw(normal.YRaw)).Raw;
        return carry + new PhysicsVector3(0, rise, 0);
    }
    private static bool AxisSeparates(ContactBody a, ContactBody b, PhysicsVector3 relativeDelta)
    {
        var p = a.State.Position - b.State.Position; var ad = a.Geometry!.Dimensions; var bd = b.Geometry!.Dimensions;
        long radius = checked(ad.XRaw + bd.XRaw), height = checked(radius + ad.YRaw + bd.YRaw);
        bool Axis(long start, long delta, long span) => Int128.Abs((Int128)start) >= span
            && (start >= 0 ? delta >= 0 : delta <= 0);
        return Axis(p.XRaw, relativeDelta.XRaw, radius) || Axis(p.ZRaw, relativeDelta.ZRaw, radius)
            || Axis(p.YRaw, relativeDelta.YRaw, height);
    }
    private static void Bound(PhysicsVector3 delta, string code)
    {
        if (Int128.Abs((Int128)delta.XRaw) > S / 8 || Int128.Abs((Int128)delta.YRaw) > S / 8 || Int128.Abs((Int128)delta.ZRaw) > S / 8)
            throw new RigidBodyException(code);
    }
    private static ContactBody Body(RigidDynamicsWorld world, uint id) => world.Bodies.Single(b => b.State.Definition.Id == id);
    private static RigidQueryFilter Filter(RigidDynamicsWorld world, uint actor)
    { var f = world.CollisionConfiguration?.For(actor) ?? new(actor, 1, uint.MaxValue); return new(f.Layer, f.Mask, actor, false); }
    // These views contain geometry only; no query view is integrated or saved as authority.
    private static RigidDynamicsWorld Query(RigidDynamicsWorld world, uint actor, CapsuleControllerSettings[] all,
        ContactBody[]? poses = null, bool includeDynamic = false, uint dynamicSupport = 0)
    {
        var ids = all.Select(s => s.BodyId).ToHashSet(); var source = poses ?? world.Bodies;
        var allowed = source.Where(b => (!ids.Contains(b.State.Definition.Id) || b.State.Definition.Id == actor)
            && (b.IsStatic || includeDynamic || b.State.Definition.Id == dynamicSupport)).Select(b => b.State.Definition.Id).ToHashSet();
        allowed.UnionWith(world.Planes.Select(p => p.Id)); allowed.UnionWith(world.Meshes.Select(m => m.Id)); allowed.Add(actor);
        return GeometricQuery(world, source, allowed);
    }
    private static RigidDynamicsWorld SingleQuery(RigidDynamicsWorld world, uint actor, uint target) => GeometricQuery(world, world.Bodies, [actor, target]);
    private static RigidDynamicsWorld GeometricQuery(RigidDynamicsWorld world, ContactBody[] source, HashSet<uint> allowed)
    {
        var ids = source.Select(b => b.State.Definition.Id).Concat(world.Planes.Select(p => p.Id)).Concat(world.Meshes.Select(m => m.Id));
        var filters = ids.Select(id => { var f = world.CollisionConfiguration?.For(id) ?? new(id, 1, uint.MaxValue); return allowed.Contains(id) ? f : f with { Mask = 0 }; });
        return new(source.Select(b => new ContactBody(b.State with { Velocity = default, AngularMomentum = default }, true, b.Geometry)),
            world.Planes, world.Settings, meshes: world.Meshes, collision: new RigidCollisionConfiguration(filters, world.CollisionConfiguration?.DisabledPairs));
    }
    private static void CertifyTerrain(RigidDynamicsWorld world, CapsuleControllerSettings settings, ContactBody actor,
        PhysicsVector3 delta, HashSet<uint> actorIds, Dictionary<uint, KinematicTarget> targets, KinematicAngularRate[] rates, List<RigidQueryHit> evidence)
    {
        var terrain = world.Bodies.Where(b => b.IsStatic && !actorIds.Contains(b.State.Definition.Id)).Select(b => b.State.Definition.Id)
            .Concat(world.Planes.Select(p => p.Id)).Concat(world.Meshes.Select(m => m.Id));
        foreach (uint id in terrain)
        {
            if (!world.QueryAllows(id, Filter(world, settings.BodyId))) continue;
            var floor = world.Bodies.Where(b => b.State.Definition.Id == id).ToArray();
            var translation = targets.TryGetValue(id, out var target) ? target.Position - floor[0].State.Position : default;
            var omega = rates.FirstOrDefault(r => r.BodyId == id).AngularVelocity;
            if (omega != default)
            {
                var moving = floor[0] with { CoupledControllerContext = true, KinematicAngularVelocity = omega,
                    State = floor[0].State with { Velocity = translation * Fix64.FromInt64(64) } };
                var controlled = actor with { CoupledControllerContext = true, State = actor.State with { Velocity = delta * Fix64.FromInt64(64) } };
                if (!RigidShapeSweep.CoupledPrescribedCapsuleBoxClear(controlled, moving, TickDuration))
                    throw new RigidBodyException("COUPLED_ROTATING_ACTOR_PATH", $"actor={settings.BodyId};floor={id}");
                continue;
            }
            var hits = SingleQuery(world, settings.BodyId, id).ControllerShapeCast(actor, delta - translation, Filter(world, settings.BodyId));
            evidence.AddRange(hits);
            if (hits.Length != 0) throw new RigidBodyException("COUPLED_STRAIGHT_PATH", $"actor={settings.BodyId};collider={id}");
        }
    }
}
