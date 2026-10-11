using Engine.Core.Numerics.Prototypes;
using System.Runtime.CompilerServices;

namespace Engine.Physics;

/// <summary>
/// Candidate physics numerics. Scalar arithmetic retains the existing Fix64 contract;
/// vector dot/cross products accumulate raw products before one nearest-even rounding.
/// This version does not certify another CPU or provide a general rigid-body solver.
/// </summary>
public static class PhysicsMath
{
    public const string ContractId = "physics-q32.32-vector-rne-checked-v0";

    /// <summary>Returns the nearest raw Q32.32 square root, certified by integer arithmetic.</summary>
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
        => RigidSolverPreparationPolicy.Legacy ? SqrtNearestLegacyRestoring(value) : SqrtNearestNewton(value);

    private static long SqrtNearestNewton(UInt128 value)
    {
        if (value == 0) return 0;
        // Unit-length vectors and small quaternion corrections often round to
        // exactly Scale. These inclusive integer bounds prove that result:
        // nearestRoot(n) == r iff r*r-r+1 <= n <= r*r+r (integer n, r > 0).
        UInt128 unitSquare = (UInt128)1 << 64;
        if (value >= unitSquare - (UInt128)Fix64.Scale + 1
            && value <= unitSquare + (UInt128)Fix64.Scale) return Fix64.Scale;
        ulong high = (ulong)(value >> 64);
        if (high == 0) return SqrtNearestUInt64((ulong)value);
        int highest = 64 + System.Numerics.BitOperations.Log2(high);
        // An integer upper bound. The largest initial root is 2^64, so its
        // square must not be evaluated until Newton has reached the floor root.
        UInt128 root = (UInt128)1 << ((highest + 2) / 2);
        while (true)
        {
            UInt128 next = (root + value / root) >> 1;
            // Integer Newton can alternate between floor and ceiling (e.g. 3).
            // Stop at the first nondecrease, retaining the exact floor root.
            if (next >= root) break;
            root = next;
        }
        UInt128 remainder = value - root * root;
        if (remainder > root) root++;
        return checked((long)root);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long SqrtNearestUInt64(ulong value)
    {
        if (value == 0) return 0;
        // Floating sqrt is only a search hint. Adjacent integer squares prove
        // the exact floor before rounding, independent of hint/CPU rounding.
        // Near UInt64.MaxValue the hint may be 2^32; clamp before squaring.
        ulong root = Math.Min((ulong)Math.Sqrt(value), uint.MaxValue);
        while (root * root > value) root--;
        while (root < uint.MaxValue && (root + 1) * (root + 1) <= value) root++;
        // An integer radicand cannot equal (root + 1/2)^2, whose fraction is .25.
        // The nearest result can be 2^32, still within the public Int64 range.
        if (value - root * root > root) root++;
        return checked((long)root);
    }

    private static long SqrtNearestLegacyRestoring(UInt128 value)
    {
        if (value == 0) return 0;
        ulong high = (ulong)(value >> 64);
        int highest = high != 0 ? 64 + System.Numerics.BitOperations.Log2(high)
            : System.Numerics.BitOperations.Log2((ulong)value);
        // Exactly the first base-4 bit reached by the previous preparatory loop.
        UInt128 remainder = value, root = 0, bit = (UInt128)1 << (highest & ~1);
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
        // The Q64.64 -> Q32.32 denominator is exactly 2^32.
        UInt128 quotient = magnitude >> Fix64.FractionalBits;
        uint remainder = (uint)(magnitude & (UInt128)(Fix64.Scale - 1));
        const uint half = 1u << (Fix64.FractionalBits - 1);
        if (remainder > half || remainder == half && (quotient & 1) != 0) quotient++;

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
        // A single surviving product has the same one-round scalar contract;
        // omitted products and prefix additions are exactly zero and cannot overflow.
        if (left.YRaw == 0 && left.ZRaw == 0) return Fix64.FromRaw(left.XRaw) * Fix64.FromRaw(right.XRaw);
        if (left.XRaw == 0 && left.ZRaw == 0) return Fix64.FromRaw(left.YRaw) * Fix64.FromRaw(right.YRaw);
        if (left.XRaw == 0 && left.YRaw == 0) return Fix64.FromRaw(left.ZRaw) * Fix64.FromRaw(right.ZRaw);
        if (right.YRaw == 0 && right.ZRaw == 0) return Fix64.FromRaw(left.XRaw) * Fix64.FromRaw(right.XRaw);
        if (right.XRaw == 0 && right.ZRaw == 0) return Fix64.FromRaw(left.YRaw) * Fix64.FromRaw(right.YRaw);
        if (right.XRaw == 0 && right.YRaw == 0) return Fix64.FromRaw(left.ZRaw) * Fix64.FromRaw(right.ZRaw);
        Int128 sum = checked(checked((Int128)left.XRaw * right.XRaw + (Int128)left.YRaw * right.YRaw) + (Int128)left.ZRaw * right.ZRaw);
        return Fix64.FromRaw(PhysicsMath.RoundProductSum(sum));
    }

    /// <summary>Right-handed cross product; each component rounds its raw difference once.</summary>
    public static PhysicsVector3 Cross(PhysicsVector3 left, PhysicsVector3 right)
    {
        if (left == default || right == default) return default;
        return new(PhysicsMath.RoundProductSum(checked((Int128)left.YRaw * right.ZRaw - (Int128)left.ZRaw * right.YRaw)),
            PhysicsMath.RoundProductSum(checked((Int128)left.ZRaw * right.XRaw - (Int128)left.XRaw * right.ZRaw)),
            PhysicsMath.RoundProductSum(checked((Int128)left.XRaw * right.YRaw - (Int128)left.YRaw * right.XRaw)));
    }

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
