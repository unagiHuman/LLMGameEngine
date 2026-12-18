using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct FrictionImpactResult(ContactBody BodyA, ContactBody BodyB, long NormalImpulseRaw, PhysicsVector3 TangentImpulse);
public readonly record struct PersistentContact(uint BodyA, uint BodyB, ulong FeatureId,
    PhysicsVector3 LocalAnchorA, PhysicsVector3 LocalAnchorB, PhysicsVector3 Normal,
    long NormalImpulseRaw, PhysicsVector3 TangentImpulse, uint ChildA = 0, uint ChildB = 0);
public readonly record struct DynamicsSettings(PhysicsVector3 Gravity, long RestitutionRaw = 0, long FrictionRaw = 0, bool WarmStart = true);
public readonly record struct DynamicsImpulseEvent(int Substep, RigidContact Contact, long NormalImpulseRaw, PhysicsVector3 TangentImpulse, bool Continuous = false, bool ProximityBand = false);

internal static class DynamicsMath
{
    internal static long Divide(Int128 numerator, Int128 denominator)
    {
        if (denominator <= 0) throw new RigidBodyException("DYNAMICS_DENOMINATOR");
        bool negative = numerator < 0;
        UInt128 n = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator, d = (UInt128)denominator;
        UInt128 q, r;
        if ((d & (d - 1)) == 0)
        {
            ulong high = (ulong)(d >> 64);
            int shift = high != 0 ? 64 + System.Numerics.BitOperations.Log2(high)
                : System.Numerics.BitOperations.Log2((ulong)d);
            q = n >> shift; r = n & (d - 1);
        }
        else
        {
            // Contact determinants and their Q32 numerators often share an
            // exact 2^32 factor. Cancel it before the wide division: the
            // rational value, quotient and nearest-even decision are identical.
            // The unsigned magnitude also covers Int128.MinValue safely.
            if ((n & uint.MaxValue) == 0 && (d & uint.MaxValue) == 0)
            {
                n >>= 32;
                d >>= 32;
            }
            q = n / d;
            // q*d <= n, so this exact remainder needs no second wide divide.
            r = n - q * d;
        }
        if (r > d - r || r == d - r && (q & 1) != 0) q++;
        if (negative && q == (UInt128)1 << 63) return long.MinValue;
        long magnitude = checked((long)q); return negative ? checked(-magnitude) : magnitude;
    }
    internal static PhysicsVector3 Unit(PhysicsVector3 v)
    {
        long max = Math.Max(Math.Abs(v.XRaw), Math.Max(Math.Abs(v.YRaw), Math.Abs(v.ZRaw)));
        if (max == 0) throw new RigidBodyException("DYNAMICS_ZERO_AXIS");
        var scaled = v / Fix64.FromRaw(max); return scaled / scaled.Length();
    }
    internal static void Bound(PhysicsVector3 v, long bound, string field = "vector", uint? body = null)
    {
        if (v.XRaw < -bound || v.XRaw > bound || v.YRaw < -bound || v.YRaw > bound || v.ZRaw < -bound || v.ZRaw > bound)
            throw new RigidBodyException("DYNAMICS_BOUNDS", $"body={body?.ToString() ?? "see activeProfile/caller"}; field={field}; actualRaw=({v.XRaw},{v.YRaw},{v.ZRaw}); minimumRaw={-bound}; maximumRaw={bound}; units=Q32.32");
    }
}

/// <summary>Two tangent directions with a circular accumulated Coulomb constraint.</summary>
public static class RigidFrictionSolver
{
    public const string ContractId = "physics-friction-disk2-rne-v1";
    private const long S = Fix64.Scale;
    public static (PhysicsVector3 First, PhysicsVector3 Second) Tangents(PhysicsVector3 normal)
    {
        long x = Math.Abs(normal.XRaw), y = Math.Abs(normal.YRaw), z = Math.Abs(normal.ZRaw);
        var axis = x <= y && x <= z ? PhysicsVector3.UnitX : y <= z ? PhysicsVector3.UnitY : PhysicsVector3.UnitZ;
        var first = DynamicsMath.Unit(PhysicsVector3.Cross(normal, axis));
        return (first, DynamicsMath.Unit(PhysicsVector3.Cross(normal, first)));
    }
    // These values live only in one velocity phase: impulses preserve pose and mass.
    internal readonly record struct PreparedMetric(PhysicsVector3 X, PhysicsVector3 Y,
        long Kxx, long Kyy, long Kxy, Int128 Determinant);
    private static PreparedMetric PrepareMetric(ContactBody a, ContactBody b, RigidContact c,
        PhysicsVector3 x, PhysicsVector3 y)
    {
        long kxx = MetricDiagonal(a, b, c, x), kyy = MetricDiagonal(a, b, c, y), kxy = Metric(a, b, c, x, y);
        return new(x, y, kxx, kyy, kxy, 0);
    }
    internal static PhysicsVector3 RelativeVelocity(ContactBody a, ContactBody b, RigidContact c) =>
        b.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(b), c.Point - b.State.Position)
        - a.State.Velocity - PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(a), c.Point - a.State.Position);
    internal static long Metric(ContactBody a, ContactBody b, RigidContact c, PhysicsVector3 x, PhysicsVector3 y)
    {
        var xa = PhysicsVector3.Cross(c.Point - a.State.Position, x); var xb = PhysicsVector3.Cross(c.Point - b.State.Position, x);
        var ya = PhysicsVector3.Cross(c.Point - a.State.Position, y); var yb = PhysicsVector3.Cross(c.Point - b.State.Position, y);
        return ((RigidContactSolver.InverseMass(a) + RigidContactSolver.InverseMass(b)) * PhysicsVector3.Dot(x, y)
            + PhysicsVector3.Dot(xa, RigidContactSolver.WorldInverseInertia(a, ya))
            + PhysicsVector3.Dot(xb, RigidContactSolver.WorldInverseInertia(b, yb))).Raw;
    }
    private static long MetricDiagonal(ContactBody a, ContactBody b, RigidContact c, PhysicsVector3 direction)
    {
        var armA = PhysicsVector3.Cross(c.Point - a.State.Position, direction);
        var armB = PhysicsVector3.Cross(c.Point - b.State.Position, direction);
        // The old diagonal Metric computed these same checked arms twice.
        // Reuse only their successful values; keep the mass, transform and
        // rounded sum order identical to Metric(direction, direction).
        return ((RigidContactSolver.InverseMass(a) + RigidContactSolver.InverseMass(b)) * PhysicsVector3.Dot(direction, direction)
            + PhysicsVector3.Dot(armA, RigidContactSolver.WorldInverseInertia(a, armA))
            + PhysicsVector3.Dot(armB, RigidContactSolver.WorldInverseInertia(b, armB))).Raw;
    }
    internal static PhysicsVector3 Clamp(PhysicsVector3 tangent, PhysicsVector3 normal, long normalRaw, long frictionRaw)
    {
        tangent = ProjectTangent(tangent, normal);
        long radius = (Fix64.FromRaw(normalRaw) * Fix64.FromRaw(frictionRaw)).Raw;
        long length = tangent.LengthRaw();
        if (length > radius) tangent = new(DynamicsMath.Divide((Int128)tangent.XRaw * radius, length),
            DynamicsMath.Divide((Int128)tangent.YRaw * radius, length), DynamicsMath.Divide((Int128)tangent.ZRaw * radius, length));
        return tangent;
    }
    private static PhysicsVector3 ProjectTangent(PhysicsVector3 tangent, PhysicsVector3 normal)
    {
        // For an exact signed coordinate axis, square is S*S and each
        // nonzero numerator is tangentAxis*S*S. Even long.MinValue fits
        // Int128 exactly; RNE returns that same raw component. Its checked
        // subtraction is zero, while the other components subtract zero.
        if (normal.YRaw == 0 && normal.ZRaw == 0 && (normal.XRaw == S || normal.XRaw == -S))
            return new(0, tangent.YRaw, tangent.ZRaw);
        if (normal.XRaw == 0 && normal.ZRaw == 0 && (normal.YRaw == S || normal.YRaw == -S))
            return new(tangent.XRaw, 0, tangent.ZRaw);
        if (normal.XRaw == 0 && normal.YRaw == 0 && (normal.ZRaw == S || normal.ZRaw == -S))
            return new(tangent.XRaw, tangent.YRaw, 0);
        Int128 dot = checked((Int128)tangent.XRaw * normal.XRaw + (Int128)tangent.YRaw * normal.YRaw + (Int128)tangent.ZRaw * normal.ZRaw);
        Int128 square = checked((Int128)normal.XRaw * normal.XRaw + (Int128)normal.YRaw * normal.YRaw + (Int128)normal.ZRaw * normal.ZRaw);
        tangent -= new PhysicsVector3(DynamicsMath.Divide(checked((Int128)normal.XRaw * dot), square),
            DynamicsMath.Divide(checked((Int128)normal.YRaw * dot), square), DynamicsMath.Divide(checked((Int128)normal.ZRaw * dot), square));
        return tangent;
    }
    public static PhysicsVector3 ProjectImpulse(PhysicsVector3 tangent, PhysicsVector3 normal, long normalImpulseRaw, long frictionRaw)
    {
        if (normalImpulseRaw < 0 || normalImpulseRaw > 512 * S || frictionRaw < 0 || frictionRaw > 2 * S
            || Int128.Abs((Int128)PhysicsVector3.Dot(normal, normal).Raw - S) > 64) throw new RigidBodyException("DYNAMICS_FRICTION_PROJECTION");
        DynamicsMath.Bound(tangent, 512 * S); return Clamp(tangent, normal, normalImpulseRaw, frictionRaw);
    }
    // A trial that can cancel slip inside the static cone sticks. Otherwise
    // the accumulated trial is projected into the smaller dynamic cone.
    internal static PhysicsVector3 ClampMaterial(PhysicsVector3 proposal, PhysicsVector3 normal, long normalRaw,
        long staticFrictionRaw, long dynamicFrictionRaw)
    {
        if (staticFrictionRaw == dynamicFrictionRaw) return Clamp(proposal, normal, normalRaw, staticFrictionRaw);
        proposal = ProjectTangent(proposal, normal);
        long capacity = (Fix64.FromRaw(normalRaw) * Fix64.FromRaw(staticFrictionRaw)).Raw;
        return Clamp(proposal, normal, normalRaw, proposal.LengthRaw() <= capacity ? staticFrictionRaw : dynamicFrictionRaw);
    }
    internal static void SolveMaterial(ref ContactBody a, ref ContactBody b, RigidContact c, long normalRaw,
        long staticFrictionRaw, long dynamicFrictionRaw, ref PhysicsVector3 accumulated, bool deferAngularSpeed = false)
    {
        PreparedMetric prepared = default; SolveMaterial(ref a, ref b, c, normalRaw, staticFrictionRaw, dynamicFrictionRaw, ref accumulated, deferAngularSpeed, ref prepared);
    }
    internal static void SolveMaterial(ref ContactBody a, ref ContactBody b, RigidContact c, long normalRaw,
        long staticFrictionRaw, long dynamicFrictionRaw, ref PhysicsVector3 accumulated, bool deferAngularSpeed, ref PreparedMetric prepared)
    {
        if (staticFrictionRaw == dynamicFrictionRaw)
        { Solve(ref a, ref b, c, normalRaw, staticFrictionRaw, ref accumulated, deferAngularSpeed, ref prepared); return; }
        var (x, y) = prepared.Determinant == 0 ? Tangents(c.Normal) : (prepared.X, prepared.Y);
        var relative = RelativeVelocity(a, b, c);
        var metric = prepared.Determinant == 0 ? PrepareMetric(a, b, c, x, y) : prepared;
        long kxx = metric.Kxx, kyy = metric.Kyy, kxy = metric.Kxy;
        long vx = PhysicsVector3.Dot(relative, x).Raw, vy = PhysicsVector3.Dot(relative, y).Raw;
        Int128 determinant = prepared.Determinant == 0 ? checked((Int128)kxx * kyy - (Int128)kxy * kxy) : prepared.Determinant;
        if (determinant <= 0) throw new RigidBodyException("DYNAMICS_TANGENT_MASS");
        prepared = metric with { Determinant = determinant };
        long dx = DynamicsMath.Divide(checked(((Int128)vy * kxy - (Int128)vx * kyy) * S), determinant);
        long dy = DynamicsMath.Divide(checked(((Int128)vx * kxy - (Int128)vy * kxx) * S), determinant);
        var next = ClampMaterial(accumulated + x * Fix64.FromRaw(dx) + y * Fix64.FromRaw(dy), c.Normal, normalRaw, staticFrictionRaw, dynamicFrictionRaw);
        DynamicsMath.Bound(next, 512 * S); var change = next - accumulated;
        a = RigidContactSolver.Apply(a, -change, c.Point, deferAngularSpeed); b = RigidContactSolver.Apply(b, change, c.Point, deferAngularSpeed); accumulated = next;
    }
    public static FrictionImpactResult ResolveMaterialImpact(ContactBody a, ContactBody b, RigidContact c, PhysicsMaterial material)
        => ResolveMaterialImpact(a, b, c, material, null);

    internal static FrictionImpactResult ResolveMaterialImpact(ContactBody a, ContactBody b, RigidContact c, PhysicsMaterial material, AngularClampTracker? tracker)
    {
        material.Validate(); var normal = RigidContactSolver.ResolveNormalCandidate(a, b, c, material.RestitutionRaw);
        a = normal.BodyA; b = normal.BodyB;
        if (normal.ImpulseRaw > 512 * S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
        PhysicsVector3 tangent = default;
        SolveMaterial(ref a, ref b, c, normal.ImpulseRaw, material.StaticFrictionRaw, material.DynamicFrictionRaw, ref tangent, true);
        return new(RigidAngularLimit.Finish(a, tracker), RigidAngularLimit.Finish(b, tracker), normal.ImpulseRaw, tangent);
    }
    internal static void Solve(ref ContactBody a, ref ContactBody b, RigidContact c, long normalRaw, long frictionRaw, ref PhysicsVector3 accumulated, bool deferAngularSpeed = false)
    {
        PreparedMetric prepared = default; Solve(ref a, ref b, c, normalRaw, frictionRaw, ref accumulated, deferAngularSpeed, ref prepared);
    }
    internal static void Solve(ref ContactBody a, ref ContactBody b, RigidContact c, long normalRaw, long frictionRaw, ref PhysicsVector3 accumulated, bool deferAngularSpeed, ref PreparedMetric prepared)
    {
        var (x, y) = prepared.Determinant == 0 ? Tangents(c.Normal) : (prepared.X, prepared.Y);
        var relative = RelativeVelocity(a, b, c);
        var metric = prepared.Determinant == 0 ? PrepareMetric(a, b, c, x, y) : prepared;
        long kxx = metric.Kxx, kyy = metric.Kyy, kxy = metric.Kxy;
        long vx = PhysicsVector3.Dot(relative, x).Raw, vy = PhysicsVector3.Dot(relative, y).Raw;
        Int128 determinant = prepared.Determinant == 0 ? checked((Int128)kxx * kyy - (Int128)kxy * kxy) : prepared.Determinant;
        if (determinant <= 0) throw new RigidBodyException("DYNAMICS_TANGENT_MASS");
        prepared = metric with { Determinant = determinant };
        long dx = DynamicsMath.Divide(checked(((Int128)vy * kxy - (Int128)vx * kyy) * S), determinant);
        long dy = DynamicsMath.Divide(checked(((Int128)vx * kxy - (Int128)vy * kxx) * S), determinant);
        var next = Clamp(accumulated + x * Fix64.FromRaw(dx) + y * Fix64.FromRaw(dy), c.Normal, normalRaw, frictionRaw);
        DynamicsMath.Bound(next, 512 * S);
        var change = next - accumulated;
        a = RigidContactSolver.Apply(a, -change, c.Point,deferAngularSpeed); b = RigidContactSolver.Apply(b, change, c.Point,deferAngularSpeed); accumulated = next;
    }
    public static FrictionImpactResult ResolveImpact(ContactBody a, ContactBody b, RigidContact c, long restitutionRaw, long frictionRaw)
        => ResolveImpact(a, b, c, restitutionRaw, frictionRaw, null);

    internal static FrictionImpactResult ResolveImpact(ContactBody a, ContactBody b, RigidContact c, long restitutionRaw, long frictionRaw, AngularClampTracker? tracker)
    {
        if (frictionRaw < 0 || frictionRaw > 2 * S) throw new RigidBodyException("DYNAMICS_FRICTION");
        var normal = RigidContactSolver.ResolveNormalCandidate(a, b, c, restitutionRaw); a = normal.BodyA; b = normal.BodyB;
        if (normal.ImpulseRaw > 512 * S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
        PhysicsVector3 tangent = default; Solve(ref a, ref b, c, normal.ImpulseRaw, frictionRaw, ref tangent, true);
        return new(RigidAngularLimit.Finish(a, tracker), RigidAngularLimit.Finish(b, tracker), normal.ImpulseRaw, tangent);
    }
}
