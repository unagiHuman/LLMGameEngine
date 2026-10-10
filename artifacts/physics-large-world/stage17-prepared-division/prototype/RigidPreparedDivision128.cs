namespace Engine.Physics;

// Exact positive-denominator division prepared for repeated friction numerators.
// One reciprocal targets the reduced denominator when it has a common 2^32
// factor. Arbitrary unscaled numerators retain the original full native divide.
internal readonly struct RigidPreparedDivision128
{
    private readonly UInt128 _denominator, _divisor, _reciprocal;
    private readonly int _powerOfTwoShift;
    private readonly bool _reduce32;

    internal RigidPreparedDivision128(Int128 denominator)
    {
        if (denominator <= 0) throw new RigidBodyException("DYNAMICS_DENOMINATOR");
        UInt128 d = (UInt128)denominator;
        _denominator = _divisor = d; _reciprocal = 0;
        _powerOfTwoShift = -1; _reduce32 = false;
        if ((d & (d - 1)) == 0)
        {
            ulong high = (ulong)(d >> 64);
            _powerOfTwoShift = high != 0 ? 64 + System.Numerics.BitOperations.Log2(high)
                : System.Numerics.BitOperations.Log2(unchecked((ulong)d));
            return;
        }
        _reduce32 = (d & uint.MaxValue) == 0;
        _divisor = _reduce32 ? d >> 32 : d;
        // floor(2^128/d) fits for every non-power-of-two positive divisor.
        // Get its remainder without a second division. The d==1 case above
        // prevents an unrepresentable reciprocal of exactly 2^128.
        UInt128 reciprocal = UInt128.MaxValue / _divisor;
        UInt128 remainder = UInt128.MaxValue - reciprocal * _divisor;
        if (remainder == _divisor - 1) reciprocal++;
        _reciprocal = reciprocal;
    }

    internal long Divide(Int128 numerator)
    {
        // A default descriptor keeps the old invalid-denominator behavior.
        if (_denominator == 0) throw new RigidBodyException("DYNAMICS_DENOMINATOR");
        bool negative = numerator < 0;
        UInt128 n = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator, d = _denominator;
        UInt128 q, r;
        if (_powerOfTwoShift >= 0)
        {
            q = n >> _powerOfTwoShift; r = n & (d - 1);
        }
        else if (!_reduce32 || (n & uint.MaxValue) == 0)
        {
            if (_reduce32) { n >>= 32; d = _divisor; }
            // floor(2^128/d) underestimates the quotient by at most one:
            // its reciprocal error times n/2^128 is strictly below one.
            q = MultiplyHigh(n, _reciprocal);
            // q*d <= n, so the product and exact remainder fit in UInt128.
            r = n - q * d;
            if (r >= d) { q++; r -= d; }
        }
        else
        {
            q = n / d; r = n - q * d;
        }
        if (r > d - r || r == d - r && (q & 1) != 0) q++;
        if (negative && q == (UInt128)1 << 63) return long.MinValue;
        long magnitude = checked((long)q); return negative ? checked(-magnitude) : magnitude;
    }

    internal static UInt128 MultiplyHigh(UInt128 left, UInt128 right)
    {
        // The four 64-bit limb products each fit in UInt128. Truncation of
        // their low limbs is intentional even when checked arithmetic is on.
        ulong a0 = unchecked((ulong)left), a1 = (ulong)(left >> 64);
        ulong b0 = unchecked((ulong)right), b1 = (ulong)(right >> 64);
        UInt128 p00 = (UInt128)a0 * b0, p01 = (UInt128)a0 * b1;
        UInt128 p10 = (UInt128)a1 * b0, p11 = (UInt128)a1 * b1;
        UInt128 middle = (p00 >> 64) + unchecked((ulong)p01) + (UInt128)unchecked((ulong)p10);
        // All terms are nonnegative; their sum is the high half of a 256-bit
        // product, hence is representable throughout this ordered addition.
        return checked(p11 + (p01 >> 64) + (p10 >> 64) + (middle >> 64));
    }
}
