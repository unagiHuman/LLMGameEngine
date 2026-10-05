using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay;

public sealed partial class DeterministicPhysicsWorld
{
    /// <summary>Read-only overlap against current discrete state, in ascending BodyId order.</summary>
    public uint[] OverlapSphere(RawVector center, long radiusRaw)
    {
        Owner();
        if (!PhysicsFixedMath.Bounded(center, MaximumPositionRaw) || radiusRaw < Fix64.Scale / 8 || radiusRaw > Fix64.Scale * 8) throw new PhysicsFoundationException("PHYSICS_QUERY_BOUNDS");
        var ids = new List<uint>();
        if (_settings.FloorEnabled && center.YRaw - radiusRaw <= _settings.FloorHeightRaw) ids.Add(0);
        foreach (var body in _bodies)
            if (PhysicsFixedMath.Length(PhysicsFixedMath.Sub(center, body.Position)) <= radiusRaw + body.RadiusRaw) ids.Add(body.Id);
        foreach (var box in _boxes)
        {
            var bounds = Bounds(box);
            var closest = new RawVector(Math.Clamp(center.XRaw, bounds.Minimum.XRaw, bounds.Maximum.XRaw), Math.Clamp(center.YRaw, bounds.Minimum.YRaw, bounds.Maximum.YRaw), Math.Clamp(center.ZRaw, bounds.Minimum.ZRaw, bounds.Maximum.ZRaw));
            if (PhysicsFixedMath.Length(PhysicsFixedMath.Sub(center, closest)) <= radiusRaw) ids.Add(box.Id);
        }
        return ids.Order().ToArray();
    }

    /// <summary>First hit, with equal quantized distance resolved by smaller BodyId; this is not CCD.</summary>
    public PhysicsRayHit? Raycast(RawVector origin, RawVector direction, long maximumDistanceRaw)
    {
        Owner();
        if (!PhysicsFixedMath.Bounded(origin, MaximumPositionRaw) || !PhysicsFixedMath.Bounded(direction, Fix64.Scale) || Int128.Abs((Int128)PhysicsFixedMath.Length(direction) - Fix64.Scale) > 4 || maximumDistanceRaw < 0 || maximumDistanceRaw > MaximumPositionRaw) throw new PhysicsFoundationException("PHYSICS_QUERY_BOUNDS");
        PhysicsRayHit? best = null;
        void Hit(uint id, long distance, RawVector normal)
        {
            if (distance < 0 || distance > maximumDistanceRaw || best is not null && (distance > best.Value.DistanceRaw || distance == best.Value.DistanceRaw && id >= best.Value.BodyId)) return;
            best = new(id, distance, PhysicsFixedMath.Add(origin, PhysicsFixedMath.Scale(direction, distance)), normal);
        }
        if (_settings.FloorEnabled)
        {
            if (origin.YRaw <= _settings.FloorHeightRaw) Hit(0, 0, new(0, Fix64.Scale, 0));
            else if (direction.YRaw < 0) Hit(0, Ratio(_settings.FloorHeightRaw - origin.YRaw, direction.YRaw), new(0, Fix64.Scale, 0));
        }
        foreach (var body in _bodies)
        {
            var delta = PhysicsFixedMath.Sub(origin, body.Position);
            long a = PhysicsFixedMath.Dot(direction, direction), b = PhysicsFixedMath.Dot(delta, direction), c = checked(PhysicsFixedMath.Dot(delta, delta) - PhysicsFixedMath.Mul(body.RadiusRaw, body.RadiusRaw));
            if (c <= 0) { Hit(body.Id, 0, PhysicsFixedMath.Scale(direction, -Fix64.Scale)); continue; }
            long discriminant = checked(PhysicsFixedMath.Mul(b, b) - PhysicsFixedMath.Mul(a, c));
            if (discriminant < 0 || b >= 0) continue;
            long root = checked((long)SpherePhysics.SqrtNearest((UInt128)discriminant * (ulong)Fix64.Scale));
            long distance = PhysicsFixedMath.Div(checked(-b - root), a);
            if (distance < 0 || distance > maximumDistanceRaw) continue;
            var point = PhysicsFixedMath.Add(origin, PhysicsFixedMath.Scale(direction, distance)); var normalDelta = PhysicsFixedMath.Sub(point, body.Position);
            long length = PhysicsFixedMath.Length(normalDelta); if (length == 0) continue;
            Hit(body.Id, distance, PhysicsFixedMath.Normalize(normalDelta, length));
        }
        foreach (var box in _boxes)
        {
            var bounds = Bounds(box);
            if (origin.XRaw >= bounds.Minimum.XRaw && origin.XRaw <= bounds.Maximum.XRaw && origin.YRaw >= bounds.Minimum.YRaw && origin.YRaw <= bounds.Maximum.YRaw && origin.ZRaw >= bounds.Minimum.ZRaw && origin.ZRaw <= bounds.Maximum.ZRaw)
            { Hit(box.Id, 0, PhysicsFixedMath.Scale(direction, -Fix64.Scale)); continue; }
            long near = 0, far = maximumDistanceRaw; RawVector normal = default; bool intersects = true;
            long[] positions = [origin.XRaw, origin.YRaw, origin.ZRaw], directions = [direction.XRaw, direction.YRaw, direction.ZRaw], minimum = [bounds.Minimum.XRaw, bounds.Minimum.YRaw, bounds.Minimum.ZRaw], maximum = [bounds.Maximum.XRaw, bounds.Maximum.YRaw, bounds.Maximum.ZRaw];
            for (int axis = 0; axis < 3; axis++)
            {
                if (directions[axis] == 0) { if (positions[axis] < minimum[axis] || positions[axis] > maximum[axis]) { intersects = false; break; } continue; }
                long t1 = Ratio(minimum[axis] - positions[axis], directions[axis]), t2 = Ratio(maximum[axis] - positions[axis], directions[axis]);
                long entry = Math.Min(t1, t2), exit = Math.Max(t1, t2);
                if (entry > near)
                {
                    near = entry; long sign = directions[axis] > 0 ? -Fix64.Scale : Fix64.Scale;
                    normal = axis switch { 0 => new(sign, 0, 0), 1 => new(0, sign, 0), _ => new(0, 0, sign) };
                }
                far = Math.Min(far, exit); if (near > far) { intersects = false; break; }
            }
            if (intersects) Hit(box.Id, near, normal);
        }
        return best;
    }
    // Ray slab ratios may exceed Fix64 even for a valid almost-parallel direction. Saturating
    // comparison-only distance outside the bounded ray avoids overflowing a read-only query.
    private static long Ratio(long numerator, long denominator)
    {
        Int128 n = (Int128)numerator * Fix64.Scale, d = denominator;
        if (d < 0) { n = -n; d = -d; }
        Int128 quotient = n / d, remainder = n % d, magnitude = Int128.Abs(remainder);
        if (magnitude * 2 > d || magnitude * 2 == d && (quotient & 1) != 0) quotient += n < 0 ? -1 : 1;
        return quotient > long.MaxValue ? long.MaxValue : quotient < long.MinValue ? long.MinValue : (long)quotient;
    }
}
