using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // The sorted scan only needs minX and the two Y/Z intervals. Keep its
    // 5*Count Int64 scratch columns out of snapshot authority and Tick allocation.
    private long[] sphereBoundsMinX = [], sphereBoundsMinY = [], sphereBoundsMaxY = [];
    private long[] sphereBoundsMinZ = [], sphereBoundsMaxZ = [];
    private long sphereBoundsSimdBuilds, sphereBoundsCopiedBodies, sphereBoundsSimdBatches, sphereBoundsScalarTests;

    // Four partners require at least five Bodies. Other CPUs retain the scalar
    // scan, including its original X break and short-circuited Y/Z comparisons.
    private bool SphereBoundsSimdAvailable => Avx2.IsSupported && Count >= 5;

    private void InitializeSphereBoundsSimd()
    {
        if (!SphereBoundsSimdAvailable || sphereBoundsMinX.Length == Count) return;
        sphereBoundsMinX = new long[Count]; sphereBoundsMinY = new long[Count]; sphereBoundsMaxY = new long[Count];
        sphereBoundsMinZ = new long[Count]; sphereBoundsMaxZ = new long[Count];
    }

    private void CopySortedSphereBounds()
    {
        sphereBoundsSimdBuilds++; sphereBoundsCopiedBodies += Count;
        for (int rank = 0; rank < Count; rank++)
        {
            ref readonly var box = ref sphereSweeps[sphereSweepOrder[rank]];
            sphereBoundsMinX[rank] = box.Minimum.XRaw;
            sphereBoundsMinY[rank] = box.Minimum.YRaw; sphereBoundsMaxY[rank] = box.Maximum.YRaw;
            sphereBoundsMinZ[rank] = box.Minimum.ZRaw; sphereBoundsMaxZ[rank] = box.Maximum.ZRaw;
        }
    }

    // Internal so the friend Probe can compare both enumeration paths with an
    // independent old scalar oracle, including ref outputs on checked failure.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal bool EnumerateSphereSweepBounds(bool useSimd, ref bool added, ref bool needsReplay)
    {
        bool vectorized = useSimd && SphereBoundsSimdAvailable;
        if (vectorized)
        {
            // Adaptive construction already owns these columns. The friend
            // Probe may also request this path on a CCD world for its oracle.
            InitializeSphereBoundsSimd();
            CopySortedSphereBounds();
        }
        int stride = (Count + 63) / 64;
        for (int at = 0; at < Count; at++)
        {
            int i = sphereSweepOrder[at]; ref readonly var a = ref sphereSweeps[i];
            int next = at + 1;
            if (vectorized)
            {
                var minY = Vector256.Create(a.Minimum.YRaw); var maxY = Vector256.Create(a.Maximum.YRaw);
                var minZ = Vector256.Create(a.Minimum.ZRaw); var maxZ = Vector256.Create(a.Maximum.ZRaw);
                // Sorted minX makes the fourth lane sufficient for the whole
                // batch's X prefix. A partial prefix uses the exact scalar tail.
                for (; next <= Count - 4 && sphereBoundsMinX[next + 3] <= a.Maximum.XRaw; next += 4)
                {
                    sphereBoundsSimdBatches++;
                    uint hits = SphereBoundsOverlapMask4(next, minY, maxY, minZ, maxZ);
                    while (hits != 0)
                    {
                        int lane = BitOperations.TrailingZeroCount(hits);
                        hits &= hits - 1;
                        if (!AppendSphereSweepPair(i, sphereSweepOrder[next + lane], stride, ref added, ref needsReplay)) return false;
                    }
                }
            }
            for (; next < Count; next++)
            {
                sphereBoundsScalarTests++;
                int j = sphereSweepOrder[next]; ref readonly var b = ref sphereSweeps[j];
                if (b.Minimum.XRaw > a.Maximum.XRaw) break;
                if (b.Minimum.YRaw > a.Maximum.YRaw || a.Minimum.YRaw > b.Maximum.YRaw
                    || b.Minimum.ZRaw > a.Maximum.ZRaw || a.Minimum.ZRaw > b.Maximum.ZRaw) continue;
                if (!AppendSphereSweepPair(i, j, stride, ref added, ref needsReplay)) return false;
            }
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint SphereBoundsOverlapMask4(int next, Vector256<long> minY, Vector256<long> maxY,
        Vector256<long> minZ, Vector256<long> maxZ)
    {
        var rejected = Avx2.CompareGreaterThan(Vector256.LoadUnsafe(ref sphereBoundsMinY[0], (nuint)next), maxY);
        rejected = Avx2.Or(rejected, Avx2.CompareGreaterThan(minY, Vector256.LoadUnsafe(ref sphereBoundsMaxY[0], (nuint)next)));
        rejected = Avx2.Or(rejected, Avx2.CompareGreaterThan(Vector256.LoadUnsafe(ref sphereBoundsMinZ[0], (nuint)next), maxZ));
        rejected = Avx2.Or(rejected, Avx2.CompareGreaterThan(minZ, Vector256.LoadUnsafe(ref sphereBoundsMaxZ[0], (nuint)next)));
        // The double view only extracts sign bits; no floating arithmetic or
        // conversion participates in these exact inclusive Int64 comparisons.
        return ~(uint)Avx.MoveMask(rejected.AsDouble()) & 15u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool AppendSphereSweepPair(int i, int j, int stride, ref bool added, ref bool needsReplay)
    {
        int first = Math.Min(i, j), second = Math.Max(i, j), slot = first * stride + second / 64;
        ulong bit = 1UL << (second % 64);
        if ((sphereSweepMembers[slot] & bit) != 0) return true;
        if (pairCount == pairs.Length) return false;
        sphereSweepMembers[slot] |= bit; pairs[pairCount++] = (first, second); added = true;
        // Keep membership, capacity, append and checked delta/Math.Abs in the
        // old order. A later lane must not change state before this lane refuses.
        var delta = candidatePosition[second] - candidatePosition[first];
        long reach = 2 * Radius + S / 10 + 4;
        needsReplay |= SolverMode == RiceSolverMode.SphereAdaptive
            || Math.Abs(delta.XRaw) <= reach && Math.Abs(delta.YRaw) <= reach && Math.Abs(delta.ZRaw) <= reach;
        return true;
    }
}
