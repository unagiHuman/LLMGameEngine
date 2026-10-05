using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class CapsuleControllerWorld
{
    public const int MaximumMovementHits = 32768;
    public const int MaximumStepTicks = 64;
    private readonly record struct SlideResult(ContactBody Body, bool WallBlocked, bool CeilingBlocked);
    private readonly record struct MoveResult(ContactBody Body, RigidQueryHit? Ground, long VerticalSpeed, bool Stepped,
        CapsuleControllerStepProgress? Progress = null);
    private ContactBody[] PredictedBodies(RigidDynamicsWorld world)
    {
        var targets = world.PendingKinematicTargets.ToDictionary(t => t.BodyId);
        return world.Bodies.Select(b => targets.TryGetValue(b.State.Definition.Id, out var t) ? At(b, t.Position) : At(b, b.State.Position)).ToArray();
    }
    private static PhysicsAabb BodyBounds(ContactBody body)
    {
        var leaves = RigidQueryGeometry.Leaves(body);
        var bounds = RigidQueryGeometry.Bounds(leaves[0]);
        foreach (var leaf in leaves.Skip(1)) bounds = RigidShapeGeometry.Union(bounds, RigidQueryGeometry.Bounds(leaf));
        return bounds;
    }
    private static bool BoundsTouch(PhysicsAabb a, PhysicsAabb b)
        => a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw
            && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
    private PhysicsVector3 CarryTerrain(RigidDynamicsWorld world, ContactBody capsule, ContactBody[] endBodies, List<RigidQueryHit> hits)
    {
        var starts = world.Bodies; uint support = _state.Grounded ? _state.GroundId : 0; PhysicsVector3 carry = default;
        var target = world.PendingKinematicTargets.FirstOrDefault(t => t.BodyId == support);
        if (target.BodyId != 0) carry = target.Position - starts.Single(b => b.State.Definition.Id == support).State.Position;
        var capsulePath = RigidShapeGeometry.Union(BodyBounds(capsule), BodyBounds(At(capsule, capsule.State.Position + carry)));
        var startQuery = QueryView(world); var filter = QueryFilter(startQuery);
        // A swept AABB is a deliberately conservative certificate for moving
        // terrain not carrying the capsule. No endpoint-only crossing claim.
        for (int i = 0; i < starts.Length; i++)
        {
            var body = starts[i]; uint id = body.State.Definition.Id;
            if (id == Settings.BodyId || id == support || body.State.Position == endBodies[i].State.Position || !startQuery.QueryAllows(id, filter)) continue;
            var terrainPath = RigidShapeGeometry.Union(BodyBounds(At(body, body.State.Position)), BodyBounds(endBodies[i]));
            if (BoundsTouch(capsulePath, terrainPath)) throw new RigidBodyException("CONTROLLER_MOVING_TERRAIN_PATH", $"collider={id}");
        }
        if (carry == default) return carry;
        var relative = QueryView(world, ignored: support);
        if (Cast(relative, capsule, carry, hits).Length != 0) throw new RigidBodyException("CONTROLLER_CARRY_BLOCKED");
        return carry;
    }
    private RigidQueryHit[] Cast(RigidDynamicsWorld query, ContactBody body, PhysicsVector3 delta, List<RigidQueryHit>? evidence = null)
    {
        var result = query.ControllerShapeCast(body, delta, QueryFilter(query));
        if (result.Any(h => h.StartedInside || h.Normal == default)) throw new RigidBodyException("CONTROLLER_QUERY_INITIAL");
        if (evidence is not null)
        {
            if (evidence.Count + result.Length > MaximumMovementHits) throw new RigidBodyException("CONTROLLER_HIT_COUNT");
            evidence.AddRange(result);
        }
        return result;
    }
    private bool Walkable(PhysicsVector3 normal) => normal.YRaw >= Settings.MinimumGroundNormalYRaw;
    private long SafeFraction(PhysicsVector3 delta, RigidQueryHit hit)
    {
        long closing = -PhysicsVector3.Dot(delta, hit.Normal).Raw;
        if (closing <= 0) throw new RigidBodyException("CONTROLLER_NONCLOSING_HIT");
        // Retreat in the contact normal metric, including a small fixed integer
        // guard for the two rounded point/normal projections.
        Int128 numerator = (Int128)(Settings.SkinRaw + 64) * S;
        long retreat = checked((long)((numerator + closing - 1) / closing));
        return Math.Max(0, checked(hit.FractionRaw - retreat));
    }
    private static PhysicsVector3 ProjectPlane(PhysicsVector3 vector, PhysicsVector3 normal)
    {
        long square = PhysicsVector3.Dot(normal, normal).Raw, dot = PhysicsVector3.Dot(vector, normal).Raw;
        if (square <= 0) throw new RigidBodyException("CONTROLLER_SLIDE_NORMAL");
        long Component(long v, long n) => checked(v - RigidShapeGeometry.Round((BigInteger)n * dot, square));
        return new(Component(vector.XRaw, normal.XRaw), Component(vector.YRaw, normal.YRaw), Component(vector.ZRaw, normal.ZRaw));
    }
    private static PhysicsVector3 ClipCone(PhysicsVector3 wished, List<PhysicsVector3> normals)
    {
        var candidates = new List<PhysicsVector3> { wished };
        foreach (var n in normals) candidates.Add(ProjectPlane(wished, n));
        for (int i = 0; i < normals.Count; i++) for (int j = i + 1; j < normals.Count; j++)
        {
            var axis = PhysicsVector3.Cross(normals[i], normals[j]); long square = PhysicsVector3.Dot(axis, axis).Raw;
            if (square <= 64) continue;
            long amount = PhysicsVector3.Dot(wished, axis).Raw;
            candidates.Add(new(RigidShapeGeometry.Round((BigInteger)axis.XRaw * amount, square),
                RigidShapeGeometry.Round((BigInteger)axis.YRaw * amount, square), RigidShapeGeometry.Round((BigInteger)axis.ZRaw * amount, square)));
        }
        candidates.Add(default); PhysicsVector3 best = default; Int128 error = Int128.MaxValue;
        foreach (var v in candidates)
        {
            // Independently rounded tangent components can leave a few raw
            // units in a stored plane. This is below the fixed 64raw retreat
            // guard; the next complete segment still passes the cast certificate.
            if (normals.Any(n => PhysicsVector3.Dot(v, n).Raw < -4)) continue;
            var difference = v - wished;
            Int128 distance = (Int128)difference.XRaw * difference.XRaw + (Int128)difference.YRaw * difference.YRaw + (Int128)difference.ZRaw * difference.ZRaw;
            if (distance < error) { error = distance; best = v; }
        }
        return best;
    }
    private SlideResult Slide(RigidDynamicsWorld query, ContactBody initial, PhysicsVector3 delta, bool horizontal, List<RigidQueryHit> hits)
    {
        var body = initial; var remaining = delta; var normals = new List<PhysicsVector3>(); bool wall = false, ceiling = false;
        for (int iteration = 0; iteration < 4 && remaining != default; iteration++)
        {
            var found = Cast(query, body, remaining, hits);
            if (found.Length == 0) { body = At(body, body.State.Position + remaining); remaining = default; break; }
            var first = found[0]; long fraction = SafeFraction(remaining, first);
            var advance = remaining * Fix64.FromRaw(fraction); body = At(body, body.State.Position + advance);
            remaining -= advance; var normal = first.Normal;
            if (!Walkable(normal)) wall = true; if (normal.YRaw < 0) ceiling = true;
            if (horizontal && normal.YRaw > 0 && !Walkable(normal)) normal = new(normal.XRaw, 0, normal.ZRaw);
            if (normal == default) throw new RigidBodyException("CONTROLLER_SLIDE_NORMAL");
            if (!normals.Contains(normal)) normals.Add(normal);
            remaining = ClipCone(remaining, normals);
        }
        // Four planes may stop motion. Any accepted segment was individually cast;
        // unused wish is discarded rather than advanced without a certificate.
        ValidateClearance(query, body); return new(body, wall, ceiling);
    }
    private RigidQueryHit? ProbeGround(RigidDynamicsWorld query, ContactBody body)
    {
        long probe = checked(2 * Settings.SkinRaw + 2 * Band + 128);
        var found = Cast(query, body, new(0, -probe, 0));
        if (found.Length == 0 || !Walkable(found[0].Normal)) return null;
        var hit = found[0];
        long normalDistance = (Fix64.FromRaw(hit.DistanceRaw) * Fix64.FromRaw(hit.Normal.YRaw)).Raw;
        return normalDistance <= Settings.SkinRaw + Band + 128 ? hit : null;
    }
    private bool TryStepLanding(RigidDynamicsWorld query, ContactBody ahead, long originY, List<RigidQueryHit>? hits,
        out ContactBody landed, out RigidQueryHit? support)
    {
        landed = ahead; support = null;
        long downDistance = checked(Settings.StepHeightRaw + Settings.GroundSnapRaw);
        var down = new PhysicsVector3(0, -downDistance, 0); var ground = Cast(query, ahead, down, hits);
        if (ground.Length == 0 || !Walkable(ground[0].Normal)) return false;
        long fraction = SafeFraction(down, ground[0]); landed = At(ahead, ahead.State.Position + down * Fix64.FromRaw(fraction));
        long rise = landed.State.Position.YRaw - originY;
        if (rise < 0 || rise > Settings.StepHeightRaw + Band + 128) return false;
        if (query.Overlap(landed, QueryFilter(query)).Length != 0) return false;
        support = ProbeGround(query, landed); return support is not null;
    }
    private bool TryStep(RigidDynamicsWorld query, ContactBody start, PhysicsVector3 wish, ContactBody ordinary,
        List<RigidQueryHit> hits, out MoveResult result)
    {
        result = new(ordinary, null, 0, false);
        if (Settings.StepHeightRaw == 0 || wish == default) return false;
        var up = new PhysicsVector3(0, Settings.StepHeightRaw, 0);
        if (Cast(query, start, up, hits).Length != 0) return false;
        var raised = At(start, start.State.Position + up);
        if (Cast(query, raised, wish, hits).Length != 0) return false;
        var ahead = At(raised, raised.State.Position + wish);
        long progress = PhysicsVector3.Dot(ahead.State.Position - start.State.Position, wish).Raw;
        long original = PhysicsVector3.Dot(ordinary.State.Position - start.State.Position, wish).Raw;
        if (progress <= original + 64) return false;
        if (TryStepLanding(query, ahead, start.State.Position.YRaw, hits, out var landed, out var support))
        { result = new(landed, support, 0, true); return true; }

        // The future destination is a proof only. This tick moves no farther
        // than the fully cast up + actual wish, even for a very small wish.
        var direction = RigidQueryGeometry.Unit(RigidQueryGeometry.Point.Of(wish));
        var lookahead = direction * Fix64.FromRaw(S / 8);
        if (Cast(query, raised, lookahead, hits).Length != 0) return false;
        var future = At(raised, raised.State.Position + lookahead);
        if (!TryStepLanding(query, future, start.State.Position.YRaw, hits, out var target, out var targetSupport)) return false;
        if (PhysicsVector3.Dot(target.State.Position - ahead.State.Position, direction).Raw <= 0) return false;
        ValidateClearance(query, ahead);
        var stage = new CapsuleControllerStepProgress(start.State.Position, target.State.Position, targetSupport!.Value.TargetId,
            checked(_world.Tick + 1), direction);
        result = new(ahead, null, 0, true, stage); return true;
    }
    private bool StepGeometry(RigidDynamicsWorld query, ContactBody body, CapsuleControllerStepProgress stage)
    {
        var origin = At(body, stage.Origin);
        if (query.Overlap(origin, QueryFilter(query)).Length != 0 || ProbeGround(query, origin) is null) return false;
        var up = new PhysicsVector3(0, Settings.StepHeightRaw, 0);
        if (Cast(query, origin, up).Length != 0) return false;
        var raisedOrigin = At(origin, origin.State.Position + up);
        var raisedTarget = At(body, new(stage.Target.XRaw, checked(stage.Origin.YRaw + Settings.StepHeightRaw), stage.Target.ZRaw));
        if (query.Overlap(raisedTarget, QueryFilter(query)).Length != 0) return false;
        if (Cast(query, raisedOrigin, raisedTarget.State.Position - raisedOrigin.State.Position).Length != 0) return false;
        var remaining = raisedTarget.State.Position - body.State.Position;
        if (Cast(query, body, remaining).Length != 0) return false;
        return TryStepLanding(query, raisedTarget, stage.Origin.YRaw, null, out var landed, out var support)
            && landed.State.Position == stage.Target && support!.Value.TargetId == stage.TargetId;
    }
    private static bool ControllerPositionBound(PhysicsVector3 p)
        => Int128.Abs((Int128)p.XRaw) <= 1024 * S && Int128.Abs((Int128)p.YRaw) <= 1024 * S && Int128.Abs((Int128)p.ZRaw) <= 1024 * S;
    private void ValidateStepProgress(RigidDynamicsWorld query, ContactBody body, CapsuleControllerStepProgress stage)
    {
        if (_state.Grounded || _state.VerticalSpeedRaw != 0 || !_state.Stepped || Settings.StepHeightRaw == 0
            || stage.StartedTick <= 0 || stage.StartedTick > _world.Tick || _world.Tick - stage.StartedTick >= MaximumStepTicks
            || stage.TargetId == 0 || !ControllerPositionBound(stage.Origin) || !ControllerPositionBound(stage.Target)
            || stage.Direction.YRaw != 0 || Int128.Abs((Int128)stage.Direction.XRaw) > S + 64 || Int128.Abs((Int128)stage.Direction.ZRaw) > S + 64
            || body.State.Position.YRaw != checked(stage.Origin.YRaw + Settings.StepHeightRaw))
            throw new RigidBodyException("CONTROLLER_STEP_STATE");
        if (Int128.Abs((Int128)PhysicsVector3.Dot(stage.Direction, stage.Direction).Raw - S) > 64)
            throw new RigidBodyException("CONTROLLER_STEP_STATE");
        var target = new PhysicsVector3(stage.Target.XRaw - stage.Origin.XRaw, 0, stage.Target.ZRaw - stage.Origin.ZRaw);
        var current = new PhysicsVector3(body.State.Position.XRaw - stage.Origin.XRaw, 0, body.State.Position.ZRaw - stage.Origin.ZRaw);
        long total = PhysicsVector3.Dot(target, stage.Direction).Raw, advanced = PhysicsVector3.Dot(current, stage.Direction).Raw;
        long rise = stage.Target.YRaw - stage.Origin.YRaw;
        if (total <= 0 || total > S / 8 + 64 || advanced < 0 || advanced > total + 64
            || Int128.Abs((Int128)PhysicsVector3.Cross(target, stage.Direction).YRaw) > 64
            || Int128.Abs((Int128)PhysicsVector3.Cross(current, stage.Direction).YRaw) > 256
            || rise < 0 || rise > Settings.StepHeightRaw + Band + 128)
            throw new RigidBodyException("CONTROLLER_STEP_STATE");
        if (!StepGeometry(query, body, stage)) throw new RigidBodyException("CONTROLLER_STEP_GEOMETRY");
    }
    private bool ContinueStep(RigidDynamicsWorld query, ContactBody initial, CapsuleControllerInput input,
        CapsuleControllerStepProgress stage, List<RigidQueryHit> hits, out MoveResult result)
    {
        result = default;
        // Cancellation never teleports to the proof destination or lifts again.
        if (input.Jump || input.Translation == default || _world.Tick - stage.StartedTick >= MaximumStepTicks - 1
            || PhysicsVector3.Dot(input.Translation, stage.Direction).Raw <= 0
            || Int128.Abs((Int128)PhysicsVector3.Cross(input.Translation, stage.Direction).YRaw) > 4) return false;
        if (!StepGeometry(query, initial, stage)) throw new RigidBodyException("CONTROLLER_STEP_GEOMETRY");
        var remaining = new PhysicsVector3(stage.Target.XRaw - initial.State.Position.XRaw, 0, stage.Target.ZRaw - initial.State.Position.ZRaw);
        var delta = input.Translation;
        if (PhysicsVector3.Dot(delta, stage.Direction).Raw >= PhysicsVector3.Dot(remaining, stage.Direction).Raw) delta = remaining;
        if (Cast(query, initial, delta, hits).Length != 0) return false;
        var ahead = At(initial, initial.State.Position + delta); ValidateClearance(query, ahead);
        if (TryStepLanding(query, ahead, stage.Origin.YRaw, hits, out var landed, out var support))
        { result = new(landed, support, 0, true); return true; }
        if (ahead.State.Position.XRaw == stage.Target.XRaw && ahead.State.Position.ZRaw == stage.Target.ZRaw)
            throw new RigidBodyException("CONTROLLER_STEP_GEOMETRY");
        result = new(ahead, null, 0, true, stage); return true;
    }
    private MoveResult MoveFrozen(RigidDynamicsWorld query, ContactBody initial, CapsuleControllerInput input, List<RigidQueryHit> hits)
    {
        bool canceledStage = _state.StepProgress is not null;
        if (_state.StepProgress is { } stage && ContinueStep(query, initial, input, stage, hits, out var continued)) return continued;
        bool onGround = ProbeGround(query, initial) is not null; bool jump = input.Jump && onGround && Settings.JumpSpeedRaw > 0;
        var walking = Slide(query, initial, input.Translation, true, hits); var body = walking.Body; bool stepped = false;
        if (onGround && !jump && !canceledStage && walking.WallBlocked && TryStep(query, initial, input.Translation, body, hits, out var step))
        {
            if (step.Progress is not null) return step;
            body = step.Body; stepped = true;
        }
        long speed = jump ? Settings.JumpSpeedRaw : _state.VerticalSpeedRaw;
        speed = Math.Max(-Settings.MaximumFallSpeedRaw, checked(speed + (Fix64.FromRaw(Settings.GravityRaw) * Fix64.FromRaw(S / 64)).Raw));
        if (stepped) speed = 0;
        else
        {
            var vertical = new PhysicsVector3(0, (Fix64.FromRaw(speed) * Fix64.FromRaw(S / 64)).Raw, 0);
            var fall = Slide(query, body, vertical, false, hits); body = fall.Body;
            if (speed > 0 && fall.CeilingBlocked) speed = 0;
        }
        var ground = !jump && speed <= 0 ? ProbeGround(query, body) : null;
        if (ground is null && !jump && speed <= 0 && Settings.GroundSnapRaw > 0)
        {
            var snap = new PhysicsVector3(0, -Settings.GroundSnapRaw, 0); var found = Cast(query, body, snap, hits);
            if (found.Length != 0 && Walkable(found[0].Normal))
            {
                var snapped = At(body, body.State.Position + snap * Fix64.FromRaw(SafeFraction(snap, found[0])));
                ValidateClearance(query, snapped); var supported = ProbeGround(query, snapped);
                if (supported is not null) { body = snapped; ground = supported; }
            }
        }
        if (ground is not null) speed = 0;
        ValidateClearance(query, body); return new(body, ground, speed, stepped && ground is not null);
    }
}
