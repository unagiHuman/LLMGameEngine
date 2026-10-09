using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

/// <summary>Only a 3 or 5 DOF local system; factorization has Q32 nearest-even arithmetic.</summary>
internal static class BatchedLocalBlock
{
    internal const int MaximumDimension = 5, MaximumElements = MaximumDimension * MaximumDimension;

    /// <summary>
    /// Symmetric LDL factorization and inverse, with no pivot permutation. A nonpositive
    /// quantized pivot returns false and clears the result. Overflow remains a checked failure.
    /// The caller may overlap input and output; input is copied before result clearing.
    /// </summary>
    internal static bool TryInvertSymmetric(ReadOnlySpan<long> matrix, int dimension, Span<long> inverse)
    {
        CheckMatrixDimensions(matrix.Length, dimension, inverse.Length);
        Span<long> metric = stackalloc long[MaximumElements]; matrix.CopyTo(metric); inverse.Clear();
        for (int i = 0; i < dimension; i++)
            for (int j = 0; j < i; j++)
                if (metric[i * dimension + j] != metric[j * dimension + i])
                    throw new ArgumentException("The local metric must be exactly symmetric.", nameof(matrix));
        Span<long> lower = stackalloc long[MaximumElements]; lower.Clear();
        Span<long> diagonal = stackalloc long[MaximumDimension];
        for (int i = 0; i < dimension; i++)
        {
            long pivot = metric[i * dimension + i];
            for (int k = 0; k < i; k++)
            {
                long l = lower[i * dimension + k];
                pivot = checked(pivot - Product(Product(l, l), diagonal[k]));
            }
            if (pivot <= 0) return false;
            diagonal[i] = pivot; lower[i * dimension + i] = Fix64.Scale;
            for (int j = i + 1; j < dimension; j++)
            {
                long coefficient = metric[j * dimension + i];
                for (int k = 0; k < i; k++)
                    coefficient = checked(coefficient - Product(Product(lower[j * dimension + k], lower[i * dimension + k]), diagonal[k]));
                lower[j * dimension + i] = Quotient(coefficient, pivot);
            }
        }
        Span<long> result = stackalloc long[MaximumElements];
        Span<long> forward = stackalloc long[MaximumDimension];
        Span<long> scaled = stackalloc long[MaximumDimension];
        Span<long> solution = stackalloc long[MaximumDimension];
        for (int column = 0; column < dimension; column++)
        {
            for (int i = 0; i < dimension; i++)
            {
                Int128 sum = 0;
                for (int k = 0; k < i; k++) sum = checked(sum + (Int128)lower[i * dimension + k] * forward[k]);
                forward[i] = checked((i == column ? Fix64.Scale : 0) - RoundShift(sum, Fix64.FractionalBits));
                scaled[i] = Quotient(forward[i], diagonal[i]);
            }
            for (int i = dimension - 1; i >= 0; i--)
            {
                Int128 sum = 0;
                for (int k = i + 1; k < dimension; k++) sum = checked(sum + (Int128)lower[k * dimension + i] * solution[k]);
                solution[i] = checked(scaled[i] - RoundShift(sum, Fix64.FractionalBits));
                result[i * dimension + column] = solution[i];
            }
        }
        // Independent triangular solves can differ by a raw bit. Fix a symmetric inverse
        // explicitly, rather than depending on whichever half a hot consumer happens to read.
        for (int i = 0; i < dimension; i++)
            for (int j = 0; j < i; j++)
            {
                long value = SymmetricAverage(result[i * dimension + j], result[j * dimension + i]);
                result[i * dimension + j] = result[j * dimension + i] = value;
            }
        result[..(dimension * dimension)].CopyTo(inverse); return true;
    }

    /// <summary>One checked Int128 product sum and one nearest-even rounding per row; no division or allocation.</summary>
    internal static void Multiply(ReadOnlySpan<long> inverse, int dimension, ReadOnlySpan<long> residual, Span<long> delta)
    {
        CheckMatrixDimensions(inverse.Length, dimension, inverse.Length);
        if (residual.Length != dimension || delta.Length != dimension)
            throw new ArgumentException("The local vectors must have the exact system dimension.");
        Span<long> result = stackalloc long[MaximumDimension];
        for (int i = 0; i < dimension; i++)
        {
            Int128 sum = 0;
            for (int j = 0; j < dimension; j++) sum = checked(sum + (Int128)inverse[i * dimension + j] * residual[j]);
            result[i] = RoundShift(sum, Fix64.FractionalBits);
        }
        // The residual and output may be the same span without changing a later row's input.
        result[..dimension].CopyTo(delta);
    }

    internal static long SymmetricAverage(long first, long second) => RoundShift((Int128)first + second, 1);
    private static long Product(long first, long second) => (Fix64.FromRaw(first) * Fix64.FromRaw(second)).Raw;
    private static long Quotient(long numerator, long denominator) => (Fix64.FromRaw(numerator) / Fix64.FromRaw(denominator)).Raw;
    private static void CheckMatrixDimensions(int inputLength, int dimension, int outputLength)
    {
        if (dimension is not (3 or 5) || inputLength != dimension * dimension || outputLength != dimension * dimension)
            throw new ArgumentException("Only exact 3x3 and 5x5 local systems are supported.");
    }
    private static long RoundShift(Int128 value, int bits)
    {
        bool negative = value < 0;
        UInt128 magnitude = negative ? (UInt128)(-(value + 1)) + 1 : (UInt128)value;
        UInt128 quotient = magnitude >> bits, remainder = magnitude & (((UInt128)1 << bits) - 1);
        UInt128 half = (UInt128)1 << (bits - 1);
        if (remainder > half || remainder == half && (quotient & 1) != 0) quotient++;
        if (negative && quotient == (UInt128)1 << 63) return long.MinValue;
        long raw = checked((long)quotient); return negative ? checked(-raw) : raw;
    }
}
