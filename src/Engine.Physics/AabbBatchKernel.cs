using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Engine.Physics;

internal enum AabbKernelMode { Scalar, Vector128, Vector256, Auto }

/// <summary>
/// Exact signed Q32.32 bounds comparisons. Six contiguous columns and a caller-owned
/// result buffer; no World access, allocation, dictionary, or authoritative state.
/// This scan is an experiment, not a replacement for the spatial tree traversal.
/// </summary>
internal static class AabbBatchKernel
{
    // The byte view used for overlap validation also has an Int32 span length.
    internal const int MaximumCount = int.MaxValue / sizeof(long);

    internal static int Scan(ReadOnlySpan<long> minX, ReadOnlySpan<long> minY, ReadOnlySpan<long> minZ,
        ReadOnlySpan<long> maxX, ReadOnlySpan<long> maxY, ReadOnlySpan<long> maxZ,
        long queryMinX, long queryMinY, long queryMinZ, long queryMaxX, long queryMaxY, long queryMaxZ,
        Span<byte> hits, AabbKernelMode mode)
    {
        int count = minX.Length;
        // All validation precedes the first write, including on empty inputs.
        if (count > MaximumCount) throw new ArgumentOutOfRangeException(nameof(minX), "AABB column byte length is too large.");
        if (minY.Length != count || minZ.Length != count || maxX.Length != count
            || maxY.Length != count || maxZ.Length != count)
            throw new ArgumentException("AABB columns must have equal lengths.");
        if (hits.Length < count) throw new ArgumentException("The result buffer is too short.", nameof(hits));
        if (MemoryMarshal.AsBytes(minX).Overlaps(hits) || MemoryMarshal.AsBytes(minY).Overlaps(hits)
            || MemoryMarshal.AsBytes(minZ).Overlaps(hits) || MemoryMarshal.AsBytes(maxX).Overlaps(hits)
            || MemoryMarshal.AsBytes(maxY).Overlaps(hits) || MemoryMarshal.AsBytes(maxZ).Overlaps(hits))
            throw new ArgumentException("AABB input and output buffers must not overlap.", nameof(hits));
        mode = Resolve(mode);
        int i = 0, total = 0;
        if (mode == AabbKernelMode.Vector256)
        {
            var qMinX = Vector256.Create(queryMinX); var qMinY = Vector256.Create(queryMinY);
            var qMinZ = Vector256.Create(queryMinZ); var qMaxX = Vector256.Create(queryMaxX);
            var qMaxY = Vector256.Create(queryMaxY); var qMaxZ = Vector256.Create(queryMaxZ);
            for (; i <= count - Vector256<long>.Count; i += Vector256<long>.Count)
            {
                var mask = Vector256.LessThanOrEqual(Load256(minX, i), qMaxX)
                    & Vector256.LessThanOrEqual(qMinX, Load256(maxX, i))
                    & Vector256.LessThanOrEqual(Load256(minY, i), qMaxY)
                    & Vector256.LessThanOrEqual(qMinY, Load256(maxY, i))
                    & Vector256.LessThanOrEqual(Load256(minZ, i), qMaxZ)
                    & Vector256.LessThanOrEqual(qMinZ, Load256(maxZ, i));
                uint bits = mask.ExtractMostSignificantBits();
                hits[i] = (byte)(bits & 1); hits[i + 1] = (byte)((bits >> 1) & 1);
                hits[i + 2] = (byte)((bits >> 2) & 1); hits[i + 3] = (byte)((bits >> 3) & 1);
                total += BitOperations.PopCount(bits);
            }
        }
        else if (mode == AabbKernelMode.Vector128)
        {
            var qMinX = Vector128.Create(queryMinX); var qMinY = Vector128.Create(queryMinY);
            var qMinZ = Vector128.Create(queryMinZ); var qMaxX = Vector128.Create(queryMaxX);
            var qMaxY = Vector128.Create(queryMaxY); var qMaxZ = Vector128.Create(queryMaxZ);
            for (; i <= count - Vector128<long>.Count; i += Vector128<long>.Count)
            {
                var mask = Vector128.LessThanOrEqual(Load128(minX, i), qMaxX)
                    & Vector128.LessThanOrEqual(qMinX, Load128(maxX, i))
                    & Vector128.LessThanOrEqual(Load128(minY, i), qMaxY)
                    & Vector128.LessThanOrEqual(qMinY, Load128(maxY, i))
                    & Vector128.LessThanOrEqual(Load128(minZ, i), qMaxZ)
                    & Vector128.LessThanOrEqual(qMinZ, Load128(maxZ, i));
                uint bits = mask.ExtractMostSignificantBits();
                hits[i] = (byte)(bits & 1); hits[i + 1] = (byte)((bits >> 1) & 1);
                total += BitOperations.PopCount(bits);
            }
        }
        for (; i < count; i++)
        {
            byte hit = (byte)(minX[i] <= queryMaxX && queryMinX <= maxX[i]
                && minY[i] <= queryMaxY && queryMinY <= maxY[i]
                && minZ[i] <= queryMaxZ && queryMinZ <= maxZ[i] ? 1 : 0);
            hits[i] = hit; total += hit;
        }
        return total;
    }

    internal static AabbKernelMode Resolve(AabbKernelMode mode) => mode switch
    {
        AabbKernelMode.Scalar => mode,
        AabbKernelMode.Vector128 when Vector128.IsHardwareAccelerated => mode,
        AabbKernelMode.Vector256 when Vector256.IsHardwareAccelerated => mode,
        AabbKernelMode.Auto => Vector256.IsHardwareAccelerated ? AabbKernelMode.Vector256
            : Vector128.IsHardwareAccelerated ? AabbKernelMode.Vector128 : AabbKernelMode.Scalar,
        AabbKernelMode.Vector128 or AabbKernelMode.Vector256 => throw new PlatformNotSupportedException("Requested SIMD width is unavailable."),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<long> Load128(ReadOnlySpan<long> column, int index)
        => Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(column), (nuint)index);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<long> Load256(ReadOnlySpan<long> column, int index)
        => Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(column), (nuint)index);
}
