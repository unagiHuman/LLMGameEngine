using System.Globalization;
using System.Numerics;

namespace Engine.Core.Numerics.Prototypes;

/// <summary>
/// W2 signed Q32.32 prototype, used by the limited Windows foundation under ADR 0004.
/// Cross-CPU and production physics contracts remain unvalidated.
/// </summary>
/// <remarks>
/// The raw value represents <c>Raw / 4294967296</c>. Multiplication, division, and decimal
/// parsing round to nearest with ties to even. Arithmetic throws on an out-of-range result;
/// no floating-point conversion participates in this candidate.
/// </remarks>
public readonly struct Fix64 : IEquatable<Fix64>, IComparable<Fix64>, IComparable
{
    public const int FractionalBits = 32;
    public const long Scale = 4_294_967_296L;
    public const string ContractId = "fix64-q32.32-rne-checked-v1-prototype";

    private const int MaximumDecimalDigits = 128;
    private static readonly BigInteger DecimalFractionMultiplier = BigInteger.Pow(5, FractionalBits);

    private Fix64(long raw) => Raw = raw;

    public long Raw { get; }

    public static Fix64 Zero => FromRaw(0);
    public static Fix64 One => FromRaw(Scale);
    public static Fix64 MinValue => FromRaw(long.MinValue);
    public static Fix64 MaxValue => FromRaw(long.MaxValue);

    public static Fix64 FromRaw(long raw) => new(raw);

    /// <summary>Converts an integer exactly, throwing if it lies outside the candidate range.</summary>
    public static Fix64 FromInt64(long value) => FromRaw(checked(value * Scale));

    /// <summary>
    /// Parses ASCII <c>[-]digits[.digits]</c>, with at most 128 total digits, without locale
    /// or floating-point conversion. The range check follows ties-to-even quantization.
    /// </summary>
    /// <exception cref="ArgumentNullException">The input is null.</exception>
    /// <exception cref="FormatException">The input does not match the decimal grammar.</exception>
    /// <exception cref="OverflowException">The quantized raw value is outside the signed 64-bit range.</exception>
    public static Fix64 Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            throw new FormatException("A decimal value requires at least one integer digit.");
        }

        var index = 0;
        var negative = text[0] == '-';
        if (negative)
        {
            index++;
        }

        var significand = BigInteger.Zero;
        var digits = 0;
        var integerDigits = 0;
        while (index < text.Length && IsAsciiDigit(text[index]))
        {
            AddDigit(text[index++], ref significand, ref digits);
            integerDigits++;
        }

        if (integerDigits == 0)
        {
            throw new FormatException("A decimal value requires at least one integer digit.");
        }

        var fractionalDigits = 0;
        if (index < text.Length && text[index] == '.')
        {
            index++;
            while (index < text.Length && IsAsciiDigit(text[index]))
            {
                AddDigit(text[index++], ref significand, ref digits);
                fractionalDigits++;
            }

            if (fractionalDigits == 0)
            {
                throw new FormatException("A decimal point requires at least one fractional digit.");
            }
        }

        if (index != text.Length)
        {
            throw new FormatException("Only ASCII [-]digits[.digits] is accepted.");
        }

        var numerator = significand * Scale;
        var denominator = BigInteger.Pow(10, fractionalDigits);
        var raw = BigInteger.DivRem(numerator, denominator, out var remainder);
        var midpointComparison = (remainder * 2).CompareTo(denominator);
        if (midpointComparison > 0 || (midpointComparison == 0 && !raw.IsEven))
        {
            raw++;
        }

        if (negative)
        {
            raw = -raw;
        }

        return FromRaw(checked((long)raw));
    }

    /// <summary>
    /// Returns the exact, invariant decimal value with no redundant fractional zeros.
    /// Parsing this output restores the complete raw value, including at both range limits.
    /// </summary>
    public override string ToString()
    {
        var magnitude = BigInteger.Abs(new BigInteger(Raw));
        var integerPart = BigInteger.DivRem(magnitude, Scale, out var fractionalRaw);
        var sign = Raw < 0 ? "-" : string.Empty;
        var integerText = integerPart.ToString(CultureInfo.InvariantCulture);
        if (fractionalRaw.IsZero)
        {
            return sign + integerText;
        }

        // r / 2^32 = (r * 5^32) / 10^32; this is the exact finite decimal expansion.
        var fractionalText = (fractionalRaw * DecimalFractionMultiplier)
            .ToString(CultureInfo.InvariantCulture)
            .PadLeft(FractionalBits, '0')
            .TrimEnd('0');
        return sign + integerText + "." + fractionalText;
    }

    public static Fix64 operator +(Fix64 left, Fix64 right) => FromRaw(checked(left.Raw + right.Raw));
    public static Fix64 operator -(Fix64 left, Fix64 right) => FromRaw(checked(left.Raw - right.Raw));
    public static Fix64 operator -(Fix64 value) => FromRaw(checked(-value.Raw));
    public static Fix64 operator +(Fix64 value) => value;

    public static Fix64 operator *(Fix64 left, Fix64 right)
    {
        if (left.Raw == 0 || right.Raw == 0) return Zero;
        if (left.Raw == Scale) return right;
        if (right.Raw == Scale) return left;
        if (left.Raw == -Scale) return -right;
        if (right.Raw == -Scale) return -left;
        // A signed 64-bit product fits within Int128 before candidate quantization.
        var numerator = (Int128)left.Raw * right.Raw;
        // Scale is exactly 2^32: preserve signed nearest-even quantization without
        // a general Int128 divide/remainder for every scalar product.
        bool negative = numerator < 0;
        UInt128 magnitude = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator;
        UInt128 quotient = magnitude >> FractionalBits;
        uint remainder = (uint)(magnitude & (UInt128)(Scale - 1));
        const uint half = 1u << (FractionalBits - 1);
        if (remainder > half || remainder == half && (quotient & 1) != 0) quotient++;
        if (negative && quotient == (UInt128)1 << 63) return FromRaw(long.MinValue);
        long raw = checked((long)quotient);
        return FromRaw(negative ? checked(-raw) : raw);
    }

    public static Fix64 operator /(Fix64 left, Fix64 right)
    {
        if (right.Raw == 0)
        {
            throw new DivideByZeroException();
        }

        if (left.Raw == 0) return Zero;
        if (right.Raw == Scale) return left;
        if (right.Raw == -Scale) return -left;

        // This exact numerator fits in UInt64. Keep the general Int128 path
        // for larger inputs, and preserve signed nearest-even rounding and
        // the inclusive negative Int64 boundary after the unsigned division.
        if (left.Raw >= -(long)uint.MaxValue && left.Raw <= uint.MaxValue)
        {
            ulong magnitude = (ulong)(left.Raw < 0 ? -left.Raw : left.Raw) << FractionalBits;
            ulong denominator = right.Raw < 0 ? (ulong)(-(right.Raw + 1)) + 1 : (ulong)right.Raw;
            var (quotient, remainder) = ulong.DivRem(magnitude, denominator);
            // Compare r against d-r rather than doubling r: d may be 2^63
            // when the original denominator is Int64.MinValue.
            ulong remaining = denominator - remainder;
            if (remainder > remaining || remainder == remaining && (quotient & 1) != 0) quotient++;
            bool negative = (left.Raw < 0) != (right.Raw < 0);
            if (negative && quotient == 1UL << 63) return MinValue;
            long raw = checked((long)quotient);
            return FromRaw(negative ? checked(-raw) : raw);
        }

        var numerator = (Int128)left.Raw * Scale;
        return FromRaw(checked((long)RoundQuotient(numerator, right.Raw)));
    }

    public static bool operator ==(Fix64 left, Fix64 right) => left.Raw == right.Raw;
    public static bool operator !=(Fix64 left, Fix64 right) => left.Raw != right.Raw;
    public static bool operator <(Fix64 left, Fix64 right) => left.Raw < right.Raw;
    public static bool operator >(Fix64 left, Fix64 right) => left.Raw > right.Raw;
    public static bool operator <=(Fix64 left, Fix64 right) => left.Raw <= right.Raw;
    public static bool operator >=(Fix64 left, Fix64 right) => left.Raw >= right.Raw;

    public bool Equals(Fix64 other) => Raw == other.Raw;
    public override bool Equals(object? obj) => obj is Fix64 other && Equals(other);
    public override int GetHashCode() => Raw.GetHashCode();
    public int CompareTo(Fix64 other) => Raw.CompareTo(other.Raw);

    int IComparable.CompareTo(object? obj) => obj switch
    {
        null => 1,
        Fix64 other => CompareTo(other),
        _ => throw new ArgumentException("The compared value must be a Fix64.", nameof(obj))
    };

    private static bool IsAsciiDigit(char value) => value is >= '0' and <= '9';

    private static void AddDigit(char value, ref BigInteger significand, ref int digits)
    {
        digits++;
        if (digits > MaximumDecimalDigits)
        {
            throw new FormatException("A decimal value may contain at most 128 digits.");
        }

        significand = significand * 10 + (value - '0');
    }

    private static Int128 RoundQuotient(Int128 numerator, Int128 denominator)
    {
        // Callers supply denominators in the signed 64-bit range or Scale. Normalizing
        // their sign, and doubling the remainder, are therefore safe in Int128.
        if (denominator < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        // Compute the same signed quotient/remainder together; two independent
        // 128-bit divisions are unnecessary before nearest-even rounding.
        var (quotient, remainder) = Int128.DivRem(numerator, denominator);
        var remainderMagnitude = remainder < 0 ? -remainder : remainder;
        var doubledRemainder = remainderMagnitude * 2;
        if (doubledRemainder > denominator ||
            (doubledRemainder == denominator && (quotient & 1) != 0))
        {
            quotient += numerator < 0 ? -1 : 1;
        }

        return quotient;
    }
}
