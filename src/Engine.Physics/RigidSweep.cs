using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct SweepHit(uint TargetId, long FractionRaw, PhysicsVector3 Point, PhysicsVector3 Normal);

/// <summary>
/// Linear moving-sphere sweeps. OBB distance is evaluated piecewise against its
/// true rounded faces/edges/corners; an expanded AABB corner is never a hit oracle.
/// Quadratic discriminants use exact managed integers, without floating point.
/// </summary>
public static class RigidSweep
{
    public const string ContractId = "physics-sphere-linear-rounded-obb-sweep-q32.32-v1";
    public const long ContactBandRaw = 4096;
    private const long S = Fix64.Scale;
    private readonly record struct Fraction(BigInteger Numerator, BigInteger Denominator) : IComparable<Fraction>
    {
        public static Fraction Make(BigInteger numerator, BigInteger denominator)
        {
            if (denominator.IsZero) throw new DivideByZeroException();
            if (denominator.Sign < 0) { numerator = -numerator; denominator = -denominator; }
            var gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
            return new(numerator / gcd, denominator / gcd);
        }
        public int CompareTo(Fraction other) => (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);
        public long Raw() => Round(Numerator * S, Denominator);
    }

    public static SweepHit? SphereAgainstPlane(FreeRigidBody sphere, PhysicsVector3 displacement, RigidPlane target)
    {
        sphere = ValidateSphere(sphere, displacement); RigidCollision.ValidatePlane(target); Different(sphere, target.Id);
        long authoredLength = target.Normal.LengthRaw();
        var n = Normalize(target.Normal);
        long offset = (Fix64.FromRaw(target.OffsetRaw) / Fix64.FromRaw(authoredLength)).Raw;
        long gap = checked(Dot(n, sphere.Position) - offset - sphere.Definition.Dimensions.XRaw);
        long fraction;
        if (gap <= 0) fraction = 0;
        else
        {
            long velocity = Dot(n, displacement);
            // Preserve an exact TOI even if a positive starting gap is tiny. Band
            // authoring has no earlier-time promise and only supplements a miss.
            if (velocity < 0 && (Int128)gap <= -(Int128)velocity) fraction = Round((BigInteger)gap * S, -velocity);
            else if (gap <= ContactBandRaw) fraction = 0;
            else
            {
                if (velocity >= 0) return null;
                long enteringGap = checked(gap - ContactBandRaw);
                if ((Int128)enteringGap > -(Int128)velocity) return null;
                fraction = Round((BigInteger)enteringGap * S, -velocity);
            }
            if (fraction < 0 || fraction > S) return null;
        }
        var center = At(sphere.Position, displacement, fraction);
        var witness = center - n * Fix64.FromRaw(sphere.Definition.Dimensions.XRaw);
        long signedGap = checked(Dot(n, center) - offset - sphere.Definition.Dimensions.XRaw);
        return new(target.Id, fraction, Midpoint(witness, witness - n * Fix64.FromRaw(signedGap)), -n);
    }

    public static SweepHit? SphereAgainstSphere(FreeRigidBody sphere, PhysicsVector3 displacement,
        FreeRigidBody target, PhysicsVector3 targetDisplacement = default)
    {
        sphere = ValidateSphere(sphere, displacement); target = ValidateSphere(target, targetDisplacement); Different(sphere, target.Definition.Id);
        var relative = sphere.Position - target.Position; var delta = displacement - targetDisplacement;
        BigInteger a = ExactDot(delta, delta), b = ExactDot(relative, delta);
        long radius = checked(sphere.Definition.Dimensions.XRaw + target.Definition.Dimensions.XRaw);
        BigInteger c = ExactDot(relative, relative) - (BigInteger)radius * radius;
        long bandRadius = checked(radius + ContactBandRaw);
        BigInteger bandC = ExactDot(relative, relative) - (BigInteger)bandRadius * bandRadius;
        long? fraction = EnteringRoot(a, b, c) ?? (bandC <= 0 ? 0 : EnteringRoot(a, b, bandC));
        if (fraction is null) return null;
        var center = At(sphere.Position, displacement, fraction.Value);
        var targetCenter = At(target.Position, targetDisplacement, fraction.Value);
        var separation = targetCenter - center;
        var normal = separation == default ? PhysicsVector3.UnitX : Normalize(separation);
        return new(target.Definition.Id, fraction.Value, Midpoint(center + normal * Fix64.FromRaw(sphere.Definition.Dimensions.XRaw),
            targetCenter - normal * Fix64.FromRaw(target.Definition.Dimensions.XRaw)), normal);
    }

    public static SweepHit? SphereAgainstStaticBox(FreeRigidBody sphere, PhysicsVector3 displacement, FreeRigidBody target)
    {
        sphere = ValidateSphere(sphere, displacement);
        target = target with { Orientation = target.Orientation.Canonicalize() }; FreeRigidBodyWorld.Validate(target); Different(sphere, target.Definition.Id);
        if (target.Definition.Shape != RigidShape.Box || target.Velocity != default || target.AngularMomentum != default)
            throw new RigidBodyException("SWEEP_STATIC_BOX");
        var matrix = target.Orientation.ToMatrix3();
        var start = matrix.Transpose().Transform(sphere.Position - target.Position);
        var travel = matrix.Transpose().Transform(displacement);
        long radius = sphere.Definition.Dimensions.XRaw;
        var extents = target.Definition.Dimensions;
        var startClosest = new PhysicsVector3(Math.Clamp(start.XRaw, -extents.XRaw, extents.XRaw),
            Math.Clamp(start.YRaw, -extents.YRaw, extents.YRaw), Math.Clamp(start.ZRaw, -extents.ZRaw, extents.ZRaw));
        long bandRadius = checked(radius + ContactBandRaw);
        bool startInBand = ExactDot(start - startClosest, start - startClosest) <= (BigInteger)bandRadius * bandRadius;
        long? earliest = RoundedBoxFraction(start, travel, extents, radius)
            ?? (startInBand ? 0 : RoundedBoxFraction(start, travel, extents, bandRadius));
        if (earliest is null) return null;
        var center = At(sphere.Position, displacement, earliest.Value);
        var local = matrix.Transpose().Transform(center - target.Position);
        var closest = new PhysicsVector3(Math.Clamp(local.XRaw, -extents.XRaw, extents.XRaw),
            Math.Clamp(local.YRaw, -extents.YRaw, extents.YRaw), Math.Clamp(local.ZRaw, -extents.ZRaw, extents.ZRaw));
        var witness = target.Position + matrix.Transform(closest);
        var separation = witness - center;
        if (local == closest || separation == default)
        {
            // An initial interior overlap uses the same explicit nearest-exit
            // convention as discrete geometry, including its shared witness point.
            var overlap = sphere with { Position = center };
            var contact = RigidCollision.Between(overlap, target)[0];
            var normal = contact.BodyA == sphere.Definition.Id ? contact.Normal : -contact.Normal;
            return new(target.Definition.Id, earliest.Value, contact.Point, normal);
        }
        else
        {
            var normal = Normalize(separation);
            return new(target.Definition.Id, earliest.Value, Midpoint(center + normal * Fix64.FromRaw(radius), witness), normal);
        }
    }

    // First search the original radius; a second call with radius+ContactBandRaw
    // supplies only a missing near-tangent/finite-path band hit. The true shape
    // witnesses above retain the original radius in both cases.
    private static long? RoundedBoxFraction(PhysicsVector3 start, PhysicsVector3 travel, PhysicsVector3 extents, long radius)
    {
        var cuts = new List<Fraction> { new(0, 1), new(1, 1) };
        for (int axis = 0; axis < 3; axis++)
        {
            long velocity = Component(travel, axis); if (velocity == 0) continue;
            long extent = Component(extents, axis);
            foreach (long boundary in new[] { -extent, extent })
            {
                var f = Fraction.Make((BigInteger)boundary - Component(start, axis), velocity);
                if (f.Numerator > 0 && f.Numerator < f.Denominator) cuts.Add(f);
            }
        }
        cuts.Sort();
        var unique = new List<Fraction>(cuts.Count);
        foreach (var cut in cuts) if (unique.Count == 0 || unique[^1].CompareTo(cut) != 0) unique.Add(cut);
        long? earliest = null;
        for (int segment = 0; segment + 1 < unique.Count; segment++)
        {
            var left = unique[segment]; var right = unique[segment + 1];
            var middle = Fraction.Make(left.Numerator * right.Denominator + right.Numerator * left.Denominator,
                2 * left.Denominator * right.Denominator);
            BigInteger a = 0, b = 0, c = -(BigInteger)radius * radius;
            for (int axis = 0; axis < 3; axis++)
            {
                long p = Component(start, axis), v = Component(travel, axis), extent = Component(extents, axis);
                BigInteger coordinate = (BigInteger)p * middle.Denominator + (BigInteger)v * middle.Numerator;
                long sign = coordinate < -(BigInteger)extent * middle.Denominator ? -1 : coordinate > (BigInteger)extent * middle.Denominator ? 1 : 0;
                if (sign == 0) continue;
                long adjusted = checked(p - sign * extent);
                a += (BigInteger)v * v; b += (BigInteger)adjusted * v; c += (BigInteger)adjusted * adjusted;
            }
            // A segment starting within the rounded box enters at its left cut.
            BigInteger atLeft = a * left.Numerator * left.Numerator + 2 * b * left.Numerator * left.Denominator + c * left.Denominator * left.Denominator;
            long? candidate = atLeft <= 0 ? left.Raw() : EnteringRoot(a, b, c);
            if (candidate is null) continue;
            long lo = left.Raw(), hi = right.Raw();
            if (candidate.Value < lo - 1 || candidate.Value > hi + 1) continue;
            earliest = Math.Clamp(candidate.Value, 0, S); break;
        }
        return earliest;
    }

    private static long? EnteringRoot(BigInteger a, BigInteger b, BigInteger c)
    {
        if (c.Sign <= 0) return 0;
        if (a.IsZero || b.Sign >= 0) return null;
        BigInteger discriminant = b * b - a * c;
        if (discriminant.Sign < 0) return null;
        // Scale the radicand before integer sqrt, retaining a full raw fraction
        // even for a one-raw displacement. Taking sqrt first loses that precision.
        BigInteger root = SqrtFloor(discriminant * S * S);
        BigInteger numerator = -b * S - root;
        if (numerator.Sign < 0 || numerator > a * S) return null;
        long raw = Round(numerator, a);
        return raw >= 0 && raw <= S ? raw : null;
    }
    private static BigInteger SqrtFloor(BigInteger value)
    {
        if (value.IsZero) return 0;
        var root = BigInteger.One << checked((int)((value.GetBitLength() + 1) / 2));
        while (true) { var next = (root + value / root) >> 1; if (next >= root) return root; root = next; }
    }
    private static FreeRigidBody ValidateSphere(FreeRigidBody body, PhysicsVector3 displacement)
    {
        body = body with { Orientation = body.Orientation.Canonicalize() }; FreeRigidBodyWorld.Validate(body);
        if (body.Definition.Shape != RigidShape.Sphere) throw new RigidBodyException("SWEEP_MOVING_SHAPE");
        if (displacement.XRaw < -64 * S || displacement.XRaw > 64 * S || displacement.YRaw < -64 * S || displacement.YRaw > 64 * S
            || displacement.ZRaw < -64 * S || displacement.ZRaw > 64 * S) throw new RigidBodyException("SWEEP_DISPLACEMENT");
        return body;
    }
    private static void Different(FreeRigidBody body, uint target) { if (target == 0 || body.Definition.Id == target) throw new RigidBodyException("SWEEP_TARGET_ID"); }
    private static PhysicsVector3 At(PhysicsVector3 start, PhysicsVector3 delta, long fraction) => new(
        Round((BigInteger)start.XRaw * S + (BigInteger)delta.XRaw * fraction, S),
        Round((BigInteger)start.YRaw * S + (BigInteger)delta.YRaw * fraction, S),
        Round((BigInteger)start.ZRaw * S + (BigInteger)delta.ZRaw * fraction, S));
    private static PhysicsVector3 Midpoint(PhysicsVector3 a, PhysicsVector3 b) => new(Round((BigInteger)a.XRaw + b.XRaw, 2),
        Round((BigInteger)a.YRaw + b.YRaw, 2), Round((BigInteger)a.ZRaw + b.ZRaw, 2));
    private static PhysicsVector3 Normalize(PhysicsVector3 vector)
    {
        long maximum = Math.Max(Math.Abs(vector.XRaw), Math.Max(Math.Abs(vector.YRaw), Math.Abs(vector.ZRaw)));
        if (maximum == 0) throw new RigidBodyException("SWEEP_NORMAL");
        var scaled = vector / Fix64.FromRaw(maximum); var unit = scaled / scaled.Length();
        if (Int128.Abs((Int128)Dot(unit, unit) - S) > 8) throw new RigidBodyException("SWEEP_NORMAL");
        return unit;
    }
    private static BigInteger ExactDot(PhysicsVector3 a, PhysicsVector3 b) => (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw;
    private static long Round(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0) throw new DivideByZeroException();
        var q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var r);
        if (r > denominator - r || r == denominator - r && !q.IsEven) q++;
        return checked((long)(numerator.Sign < 0 ? -q : q));
    }
    private static long Dot(PhysicsVector3 a, PhysicsVector3 b) => PhysicsVector3.Dot(a, b).Raw;
    private static long Component(PhysicsVector3 v, int axis) => axis switch { 0 => v.XRaw, 1 => v.YRaw, 2 => v.ZRaw, _ => throw new ArgumentOutOfRangeException(nameof(axis)) };
}
