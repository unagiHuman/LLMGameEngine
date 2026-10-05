using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// Candidate physics numerics. Scalar arithmetic retains the existing Fix64 contract;
/// vector dot/cross products accumulate raw products before one nearest-even rounding.
/// This version does not certify another CPU or provide a general rigid-body solver.
/// </summary>
public static class PhysicsMath
{
    public const string ContractId = "physics-q32.32-vector-rne-checked-v0";

    /// <summary>Returns the nearest raw Q32.32 square root without a floating-point conversion.</summary>
    public static Fix64 Sqrt(Fix64 value)
    {
        if (value.Raw < 0) throw new ArgumentOutOfRangeException(nameof(value), "A square root requires a nonnegative value.");
        return Fix64.FromRaw(SqrtNearest((UInt128)value.Raw * (UInt128)Fix64.Scale));
    }

    /// <summary>
    /// Returns the nearest integer square root. Integer radicands cannot produce an
    /// exact halfway root; results beyond positive Int64 range throw OverflowException.
    /// </summary>
    public static long SqrtNearest(UInt128 value)
    {
        UInt128 remainder = value, root = 0, bit = (UInt128)1 << 126;
        while (bit > remainder) bit >>= 2;
        while (bit != 0)
        {
            if (remainder >= root + bit)
            {
                remainder -= root + bit;
                root = (root >> 1) + bit;
            }
            else root >>= 1;
            bit >>= 2;
        }

        // At this point remainder == value - root * root. Rounding up is required
        // exactly when remainder > root, including at UInt128.MaxValue.
        if (remainder > root) root++;
        return checked((long)root);
    }

    /// <summary>Quantizes a signed Q64.64 accumulator once to signed Q32.32 raw.</summary>
    internal static long RoundProductSum(Int128 numerator)
    {
        bool negative = numerator < 0;
        // Add one before negation so Int128.MinValue also has a safe magnitude.
        UInt128 magnitude = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator;
        UInt128 denominator = (UInt128)Fix64.Scale;
        UInt128 quotient = magnitude / denominator, remainder = magnitude % denominator;
        // Compare remainder against its complement instead of doubling it.
        UInt128 complement = denominator - remainder;
        if (remainder > complement || remainder == complement && (quotient & 1) != 0) quotient++;

        if (negative)
        {
            UInt128 minimumMagnitude = (UInt128)1 << 63;
            if (quotient > minimumMagnitude) throw new OverflowException();
            if (quotient == minimumMagnitude) return long.MinValue;
            return checked(-(long)quotient);
        }
        return checked((long)quotient);
    }
}

/// <summary>
/// Three signed Q32.32 raw components. Operations are checked and never saturate.
/// Dot sums X then Y then Z in Int128; intermediate accumulator overflow is rejected.
/// </summary>
public readonly record struct PhysicsVector3(long XRaw, long YRaw, long ZRaw)
{
    public static PhysicsVector3 Zero => new(0, 0, 0);
    public static PhysicsVector3 UnitX => new(Fix64.Scale, 0, 0);
    public static PhysicsVector3 UnitY => new(0, Fix64.Scale, 0);
    public static PhysicsVector3 UnitZ => new(0, 0, Fix64.Scale);

    public static PhysicsVector3 operator +(PhysicsVector3 left, PhysicsVector3 right) =>
        new(checked(left.XRaw + right.XRaw), checked(left.YRaw + right.YRaw), checked(left.ZRaw + right.ZRaw));
    public static PhysicsVector3 operator -(PhysicsVector3 left, PhysicsVector3 right) =>
        new(checked(left.XRaw - right.XRaw), checked(left.YRaw - right.YRaw), checked(left.ZRaw - right.ZRaw));
    public static PhysicsVector3 operator -(PhysicsVector3 value) =>
        new(checked(-value.XRaw), checked(-value.YRaw), checked(-value.ZRaw));
    public static PhysicsVector3 operator *(PhysicsVector3 value, Fix64 scale) =>
        new((Fix64.FromRaw(value.XRaw) * scale).Raw, (Fix64.FromRaw(value.YRaw) * scale).Raw, (Fix64.FromRaw(value.ZRaw) * scale).Raw);
    public static PhysicsVector3 operator *(Fix64 scale, PhysicsVector3 value) => value * scale;
    public static PhysicsVector3 operator /(PhysicsVector3 value, Fix64 divisor) =>
        new((Fix64.FromRaw(value.XRaw) / divisor).Raw, (Fix64.FromRaw(value.YRaw) / divisor).Raw, (Fix64.FromRaw(value.ZRaw) / divisor).Raw);

    /// <summary>Accumulates three exact raw products and rounds the sum only once.</summary>
    public static Fix64 Dot(PhysicsVector3 left, PhysicsVector3 right)
    {
        Int128 sum = checked(checked((Int128)left.XRaw * right.XRaw + (Int128)left.YRaw * right.YRaw) + (Int128)left.ZRaw * right.ZRaw);
        return Fix64.FromRaw(PhysicsMath.RoundProductSum(sum));
    }

    /// <summary>Right-handed cross product; each component rounds its raw difference once.</summary>
    public static PhysicsVector3 Cross(PhysicsVector3 left, PhysicsVector3 right) => new(
        PhysicsMath.RoundProductSum(checked((Int128)left.YRaw * right.ZRaw - (Int128)left.ZRaw * right.YRaw)),
        PhysicsMath.RoundProductSum(checked((Int128)left.ZRaw * right.XRaw - (Int128)left.XRaw * right.ZRaw)),
        PhysicsMath.RoundProductSum(checked((Int128)left.XRaw * right.YRaw - (Int128)left.YRaw * right.XRaw)));

    /// <summary>Rounds the square root of the unquantized raw squared magnitude once.</summary>
    public long LengthRaw()
    {
        UInt128 x = (UInt128)((Int128)XRaw * XRaw), y = (UInt128)((Int128)YRaw * YRaw), z = (UInt128)((Int128)ZRaw * ZRaw);
        return PhysicsMath.SqrtNearest(checked(checked(x + y) + z));
    }

    public Fix64 Length() => Fix64.FromRaw(LengthRaw());

    /// <summary>
    /// Returns false only for the zero vector, with zero output. Other vectors use
    /// the nearest integer raw length and component nearest-even division; overflow
    /// propagates. Quantized results, especially tiny vectors, need not have exact unit length.
    /// </summary>
    public bool TryNormalize(out PhysicsVector3 normalized)
    {
        if (this == Zero) { normalized = Zero; return false; }
        normalized = this / Length();
        return true;
    }
}
