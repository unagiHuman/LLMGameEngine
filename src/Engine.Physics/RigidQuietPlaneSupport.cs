using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Explicit stabilization v19 only. Common translations retain the existing
    // geometric corridor proof and cumulative CCD position budget.
    private void SettleQuietPlaneSupports(ContactBody[] candidate, BodySleepState[]? activity,
        int substep, List<DynamicsImpulseEvent>? events, BodyWrench[]? forces, BodyImpulse[]? kicks)
    {
        if (!_stabilizationV19Enabled || !ManifoldCcdActive || _sleepSettings is null || activity is null || _meshes.Length != 0
            || substep < 0 || events is null || forces is null || kicks is null
            || _ccdPositionPath is null || _settings.Gravity.XRaw != 0 || _settings.Gravity.ZRaw != 0
            || _settings.Gravity.YRaw >= 0)
            return;
        if (!events.Any(e => e.Substep == substep && e.Continuous && e.ProximityBand
            && e.NormalImpulseRaw > 0 && e.TangentImpulse == default
            && e.Contact.Normal == -PhysicsVector3.UnitY))
            return;

        uint[][] islands;
        HashSet<uint> driven;
        try
        {
            // This is an eligibility proof, not a reused position graph. The
            // existing position loop regenerates its graph after any movement.
            var contacts = ContactsFor(candidate);
            islands = BuildIslands(candidate, contacts);
            driven = KinematicAffected(candidate, contacts);
        }
        catch (RigidBodyException) { return; }
        catch (ArithmeticException) { return; }
        catch (ArgumentException) { return; }

        foreach (var ids in islands)
        {
            ContactBody[] before, after;
            try
            {
                if (!TryQuietPlaneTranslation(candidate, activity, ids, driven, substep, events,
                    forces, kicks, out before, out after))
                    continue;
            }
            catch (RigidBodyException) { continue; }
            catch (ArithmeticException) { continue; }
            catch (ArgumentException) { continue; }

            // Do not swallow this existing budget refusal. All eligibility and
            // collision proofs completed without modifying candidate or state.
            GuardCcdPosition(before, after);
            foreach (var body in after) Store(candidate, body);
        }
    }

    private bool TryQuietPlaneTranslation(ContactBody[] candidate, BodySleepState[] activity,
        uint[] ids, HashSet<uint> driven, int substep, List<DynamicsImpulseEvent> events,
        BodyWrench[] forces, BodyImpulse[] kicks, out ContactBody[] before, out ContactBody[] after)
    {
        before = []; after = [];
        if (ids.Length == 0) return false;
        var members = ids.ToHashSet();
        foreach (uint id in ids)
        {
            int i = _indices[id]; var body = candidate[i];
            if (body.IsStatic || body.IsKinematic || activity[i].IsSleeping
                || body.State.Velocity != default || body.State.AngularMomentum != default
                || !QuietPlanePrimitive(body) || driven.Contains(id)
                || forces.Any(f => f.BodyId == id && (f.Force != default || f.Torque != default))
                || kicks.Any(k => k.BodyId == id && k.Impulse != default))
                return false;
        }

        var joints = _joints.Where(j => members.Contains(j.BodyA) || members.Contains(j.BodyB)).ToArray();
        foreach (var joint in joints)
            if (joint.MotorEnabled || !members.Contains(joint.BodyA) || !members.Contains(joint.BodyB)
                || candidate[_indices[joint.BodyA]].IsStatic || candidate[_indices[joint.BodyB]].IsStatic)
                return false;

        uint planeId = 0;
        long commonGap = 0;
        foreach (uint id in ids)
        {
            uint supportId = 0;
            foreach (var impulse in events)
            {
                if (impulse.Substep != substep
                    || impulse.NormalImpulseRaw <= 0 && impulse.TangentImpulse == default
                    || impulse.Contact.BodyA != id && impulse.Contact.BodyB != id)
                    continue;

                var contact = impulse.Contact;
                // A positive support must be a real, current-substep CCD
                // proximity response. Ordinary/foreign/tangent reactions are
                // deliberately not sufficient for this narrow proof.
                if (contact.BodyA != id || !impulse.Continuous || !impulse.ProximityBand
                    || impulse.NormalImpulseRaw <= 0 || impulse.TangentImpulse != default
                    || contact.ChildA != 0 || contact.ChildB != 0
                    || contact.Normal != -PhysicsVector3.UnitY
                    || !PhysicalPairAllowed(id, contact.BodyB))
                    return false;
                int pi = Array.FindIndex(_planes, p => p.Id == contact.BodyB);
                if (pi < 0 || _planes[pi].Normal != PhysicsVector3.UnitY)
                    return false;
                if (supportId != 0 && supportId != contact.BodyB) return false;
                supportId = contact.BodyB;
            }
            if (supportId == 0 || planeId != 0 && planeId != supportId) return false;
            var support = _planes[Array.FindIndex(_planes, p => p.Id == supportId)];
            long gap = QuietPlaneGap(candidate[_indices[id]], support);
            if (gap <= RigidCollision.ContactMarginRaw || gap > RigidShapeSweep.DistanceGuardRaw
                || planeId != 0 && commonGap != gap)
                return false;
            planeId = supportId; commonGap = gap;
        }

        var plane = _planes[Array.FindIndex(_planes, p => p.Id == planeId)];
        var translation = new PhysicsVector3(0, checked(-commonGap), 0);
        before = ids.Select(id => candidate[_indices[id]]).ToArray();
        after = before.Select(b => b with
        {
            State = b.State with { Position = b.State.Position + translation }
        }).ToArray();

        for (int i = 0; i < before.Length; i++)
        {
            var first = before[i]; var last = after[i];
            RigidContactSolver.Validate(last);
            if (QuietPlaneGap(last, plane) != 0) return false;
            // The same collision implementation must expose actual discrete
            // contact after the move. No cache/event/quiet counter is fabricated.
            var supportContacts = RigidShapeCollision.AgainstPlane(last, plane);
            if (supportContacts.Length == 0 || supportContacts.Any(c => c.PenetrationRaw != 0
                || c.Normal != -PhysicsVector3.UnitY || c.ChildA != 0 || c.ChildB != 0))
                return false;

            var startBounds = RigidShapeCollision.Bounds(first);
            var endBounds = RigidShapeCollision.Bounds(last);
            var swept = QuietPlaneUnion(startBounds, endBounds);
            foreach (var other in candidate)
            {
                if (members.Contains(other.State.Definition.Id)) continue;
                // Includes static, kinematic, dynamic, trigger, disabled, and
                // connected-pair colliders. Each bound already includes the
                // existing 64-raw geometry margin; touching is ambiguous.
                if (!QuietPlaneDisjoint(swept, RigidShapeCollision.Bounds(other))) return false;
            }
            foreach (var otherPlane in _planes)
            {
                if (otherPlane.Id == planeId) continue;
                // Translation is only along Y at fixed orientation. Every
                // exact normalized plane support gap is monotone along this
                // segment, so safe endpoints prove the intervening segment.
                // Reject even the existing 64-raw contact margin, irrespective
                // of filters/trigger metadata. This also prevents an introduced
                // Plane-trigger touch; existing overlaps retain their old repair.
                if (RigidShapeCollision.AgainstPlane(first, otherPlane).Length != 0
                    || RigidShapeCollision.AgainstPlane(last, otherPlane).Length != 0)
                    return false;
            }
        }

        foreach (var joint in joints)
        {
            var oldA = before[Array.FindIndex(before, b => b.State.Definition.Id == joint.BodyA)];
            var oldB = before[Array.FindIndex(before, b => b.State.Definition.Id == joint.BodyB)];
            var newA = after[Array.FindIndex(after, b => b.State.Definition.Id == joint.BodyA)];
            var newB = after[Array.FindIndex(after, b => b.State.Definition.Id == joint.BodyB)];
            if (RigidJointSolver.Evaluate(joint, oldA, oldB) != RigidJointSolver.Evaluate(joint, newA, newB))
                return false;
        }
        return true;
    }

    private static bool QuietPlanePrimitive(ContactBody body) => body.Geometry is { } geometry
        ? geometry.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule
        : body.State.Definition.Shape is RigidShape.Sphere or RigidShape.Box;

    // Uses the collision implementation's actual rounded vertices/endpoints,
    // not an outward-rounded AABB as a support witness.
    private static long QuietPlaneGap(ContactBody body, RigidPlane plane)
    {
        var kind = body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape;
        var dimensions = body.Geometry?.Dimensions ?? body.State.Definition.Dimensions;
        var state = body.State;
        var orientation = body.Geometry is null ? state.Orientation.Canonicalize() : state.Orientation;
        long lowest;
        if (kind == RigidGeometryKind.Sphere)
            lowest = checked(state.Position.YRaw - dimensions.XRaw);
        else if (kind == RigidGeometryKind.Capsule)
        {
            var offset = orientation.Rotate(new(0, dimensions.YRaw, 0));
            lowest = checked(Math.Min(checked(state.Position.YRaw - offset.YRaw),
                checked(state.Position.YRaw + offset.YRaw)) - dimensions.XRaw);
        }
        else
        {
            var rotation = orientation.ToMatrix3();
            lowest = long.MaxValue;
            for (int bits = 0; bits < 8; bits++)
            {
                var vertex = state.Position + rotation.Transform(new(
                    (bits & 1) != 0 ? dimensions.XRaw : checked(-dimensions.XRaw),
                    (bits & 2) != 0 ? dimensions.YRaw : checked(-dimensions.YRaw),
                    (bits & 4) != 0 ? dimensions.ZRaw : checked(-dimensions.ZRaw)));
                lowest = Math.Min(lowest, vertex.YRaw);
            }
        }
        return checked(lowest - plane.OffsetRaw);
    }

    private static PhysicsAabb QuietPlaneUnion(PhysicsAabb first, PhysicsAabb last) => new(
        new(Math.Min(first.Min.XRaw, last.Min.XRaw), Math.Min(first.Min.YRaw, last.Min.YRaw),
            Math.Min(first.Min.ZRaw, last.Min.ZRaw)),
        new(Math.Max(first.Max.XRaw, last.Max.XRaw), Math.Max(first.Max.YRaw, last.Max.YRaw),
            Math.Max(first.Max.ZRaw, last.Max.ZRaw)));

    private static bool QuietPlaneDisjoint(PhysicsAabb a, PhysicsAabb b) =>
        a.Max.XRaw < b.Min.XRaw || b.Max.XRaw < a.Min.XRaw
        || a.Max.YRaw < b.Min.YRaw || b.Max.YRaw < a.Min.YRaw
        || a.Max.ZRaw < b.Min.ZRaw || b.Max.ZRaw < a.Min.ZRaw;
}
