using Engine.Core.Numerics.Prototypes;
using System.Numerics;

namespace Engine.Physics.Batched;

/// <summary>Checked Q32 symmetric 2x2 solve and conservative circular impulse projection.</summary>
internal static class BatchedSurfaceFriction
{
    internal static bool TryInvert(long xx, long xy, long yy, out long inverseXX, out long inverseXY, out long inverseYY)
    {
        inverseXX = inverseXY = inverseYY = 0;
        if (xx <= 0 || yy <= 0) return false;
        Int128 determinant = checked((Int128)xx * yy - (Int128)xy * xy);
        // Tiny/non-positive pivots fall back to scalar centroid friction, never an unchecked inverse.
        if (determinant <= (Int128)Math.Max(xx, yy) * 64) return false;
        Int128 scaleSquared = (Int128)Fix64.Scale * Fix64.Scale;
        inverseXX = Divide(checked((Int128)yy * scaleSquared), determinant);
        inverseXY = Divide(checked(-(Int128)xy * scaleSquared), determinant);
        inverseYY = Divide(checked((Int128)xx * scaleSquared), determinant);
        return true;
    }

    internal static void Multiply(long xx, long xy, long yy, long x, long y, out long deltaX, out long deltaY)
    {
        deltaX = RoundProductSum(checked((Int128)xx * x + (Int128)xy * y));
        deltaY = RoundProductSum(checked((Int128)xy * x + (Int128)yy * y));
    }

    internal static void ClampDisk(ref long x, ref long y, long radius)
    {
        if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (radius == 0) { x = y = 0; return; }
        UInt128 ax = Magnitude(x), ay = Magnitude(y), r = (ulong)radius;
        UInt128 squared = checked(ax * ax + ay * ay);
        if (squared <= r * r) return;
        UInt128 length = Sqrt(squared);
        if (length * length < squared) length++;
        // Round toward zero and use ceil(length), keeping the impulse inside the disk.
        x = Signed(ax * r / length, x < 0); y = Signed(ay * r / length, y < 0);
    }

    internal static long CoordinateBound(long radius, long other)
    {
        if (radius < 0 || Magnitude(other) > (ulong)radius) throw new ArgumentOutOfRangeException(nameof(radius));
        UInt128 r = (ulong)radius, value = Magnitude(other);
        return checked((long)Sqrt(r * r - value * value));
    }

    private static UInt128 Sqrt(UInt128 value)
    {
        if (value == 0) return 0;
        ulong high = (ulong)(value >> 64);
        int bits = high == 0 ? 64 - BitOperations.LeadingZeroCount((ulong)value)
            : 128 - BitOperations.LeadingZeroCount(high);
        UInt128 current = (UInt128)1 << ((bits + 1) / 2);
        while (true)
        {
            UInt128 next = (current + value / current) >> 1;
            if (next >= current) return current;
            current = next;
        }
    }
    private static UInt128 Magnitude(long value) => value < 0 ? (UInt128)(-(Int128)value) : (ulong)value;
    private static long Signed(UInt128 value, bool negative)
    {
        if (negative && value == (UInt128)1 << 63) return long.MinValue;
        long magnitude = checked((long)value); return negative ? checked(-magnitude) : magnitude;
    }
    private static long Divide(Int128 numerator, Int128 denominator)
    {
        bool negative = numerator < 0;
        UInt128 n = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator, d = (UInt128)denominator;
        UInt128 q = n / d, remainder = n - q * d;
        if (remainder > d - remainder || remainder == d - remainder && (q & 1) != 0) q++;
        return Signed(q, negative);
    }
    private static long RoundProductSum(Int128 numerator)
    {
        bool negative = numerator < 0;
        UInt128 magnitude = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator;
        UInt128 quotient = magnitude >> 32, remainder = magnitude & uint.MaxValue;
        if (remainder > (UInt128)1 << 31 || remainder == (UInt128)1 << 31 && (quotient & 1) != 0) quotient++;
        return Signed(quotient, negative);
    }
}
