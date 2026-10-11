namespace Engine.Physics.Grains;

internal struct GrainPairKernel
{
    internal long AA, BB, C, Denominator;
    internal Int128 ExactDenominator;
    internal bool Exact;
    internal int EndpointS;
}

public sealed partial class RiceGrainWorld
{
    private bool PreparedGeometryUnchanged()
    {
        var common = candidatePosition[0] - preparedPositions[0];
        for (int i = 0; i < Count; i++)
            if (candidateAxis[i] != preparedAxes[i] || candidatePosition[i] - preparedPositions[i] != common) return false;
        return true;
    }

    private bool PositionPairSeparated(int a, int b)
    {
        var delta = candidatePosition[b] - candidatePosition[a];
        long x = Math.Max(0, Math.Abs(delta.XRaw) - Math.Abs(halfAxes[a].XRaw) - Math.Abs(halfAxes[b].XRaw) - 4);
        long y = Math.Max(0, Math.Abs(delta.YRaw) - Math.Abs(halfAxes[a].YRaw) - Math.Abs(halfAxes[b].YRaw) - 4);
        long z = Math.Max(0, Math.Abs(delta.ZRaw) - Math.Abs(halfAxes[a].ZRaw) - Math.Abs(halfAxes[b].ZRaw) - 4);
        long target = 2 * Radius - PositionSlop;
        return Squared(new(x, y, z)) >= (ulong)(target * target);
    }

    private static long DotRaw(GrainVector x, GrainVector y)
        => checked(x.XRaw * y.XRaw + x.YRaw * y.YRaw + x.ZRaw * y.ZRaw);

    private long ClampedDivide(Int128 n, Int128 d)
    {
        bool negative = n < 0; n = Int128.Abs(n);
        // The result is clamped to the segment before use. Outside this
        // interval the expensive wide quotient cannot affect the witness.
        if (n >= d * Half) return negative ? -Half : Half;
        var (q, r) = Int128.DivRem(n, d);
        if (r > d - r || r == d - r && (q & 1) != 0) q++;
        return (long)Int128.Clamp(negative ? -q : q, -Half, Half);
    }

    private long ClampedDivide64(long n, long d)
    {
        long magnitude = Math.Abs(n);
        if (magnitude >= checked(d * Half)) return n < 0 ? -Half : Half;
        return Math.Clamp(Divide(n, d), -Half, Half);
    }

    private long SegmentSecondParameter(long n, long d)
    {
        // Prove a strict endpoint branch without evaluating its discarded
        // quotient. Keep the one-LSB rounding boundary on the original route.
        long outer = checked(d * (Half + 1));
        if (n >= outer) return Half + 1;
        if (n <= -outer) return -Half - 1;
        return Divide(n, d);
    }

    // Axes remain unchanged during COM-only projection. Cache their dot products
    // once, including the exact near-parallel branch, instead of in every sweep.
    private void PreparePairKernels()
    {
        if (CollisionShape == RiceCollisionShape.Sphere) { pairKernelRevision = pairRevision; return; }
        for (int i = 0; i < Count; i++)
        {
            axisNorm20[i] = Dot20(candidateAxis[i], candidateAxis[i]);
            axisNormRaw[i] = DotRaw(candidateAxis[i], candidateAxis[i]);
        }
        for (int i = 0; i < pairCount; i++)
        {
            var (a, b) = pairs[i]; var aa = candidateAxis[a]; var bb = candidateAxis[b];
            ref var k = ref pairKernels[i];
            k.EndpointS = 0;
            k.AA = axisNorm20[a]; k.BB = axisNorm20[b]; k.C = Dot20(aa, bb);
            k.Denominator = checked(k.AA * k.BB - k.C * k.C); k.Exact = k.Denominator < 1L << 31;
            if (!k.Exact) continue;
            k.AA = axisNormRaw[a]; k.BB = axisNormRaw[b]; k.C = DotRaw(aa, bb);
            k.ExactDenominator = (Int128)k.AA * k.BB - (Int128)k.C * k.C;
        }
        pairKernelRevision = pairRevision;
    }

    private void ClosestPrepared(int pair, int ia, int ib, out GrainVector a, out GrainVector b)
    {
        if (CollisionShape == RiceCollisionShape.Sphere) { a = candidatePosition[ia]; b = candidatePosition[ib]; return; }
        var pa = candidatePosition[ia]; var pb = candidatePosition[ib];
        var aa = candidateAxis[ia]; var ab = candidateAxis[ib]; var delta = pa - pb;
        ref var k = ref pairKernels[pair];
        long d = k.Exact ? DotRaw(aa, delta) : Dot20(aa, delta);
        long e = k.Exact ? DotRaw(ab, delta) : Dot20(ab, delta);
        long m = checked(e * S), s, t;
        // Whatever the initial s in [-Half, Half], this proves that t will
        // clamp. The discarded line/line quotient is then irrelevant.
        long outside = checked(Math.Abs(k.C) * Half + k.BB * Half + k.BB / 2);
        if (Math.Abs(m) > outside)
        {
            t = m < 0 ? -Half : Half;
            s = ClampedDivide64(checked(k.C * t - d * S), k.AA);
            goto Witness;
        }
        // RNE(t) has residual at most BB/2. Reserve |C|/2 in this
        // numerator guard so an endpoint/interior reuse is bit-identical,
        // even for nearly parallel axes. Ambiguous boundaries stay fresh.
        if (k.EndpointS != 0 && (k.Exact ? k.ExactDenominator > 0 : k.Denominator > 0))
        {
            s = k.EndpointS * Half;
            t = SegmentSecondParameter(checked(k.C * s + m), k.BB);
            long gradient = checked(d * S + k.AA * s - k.C * t);
            if (t > -Half && t < Half && k.EndpointS * gradient <= -(Math.Abs(k.C) + 1) / 2) goto Witness;
        }
        s = k.Exact ? k.ExactDenominator > 0 ? ClampedDivide(((Int128)k.C * e - (Int128)k.BB * d) * S, k.ExactDenominator) : 0
            : ClampedDivide64(checked(checked(k.C * e - k.BB * d) * S), k.Denominator);
        t = SegmentSecondParameter(checked(k.C * s + m), k.BB);
        if (t < -Half || t > Half)
        {
            t = Math.Clamp(t, -Half, Half);
            s = k.Exact ? ClampedDivide((Int128)k.C * t - (Int128)d * S, k.AA)
                : ClampedDivide64(checked(k.C * t - d * S), k.AA);
        }
        Witness:
        k.EndpointS = s == Half ? 1 : s == -Half ? -1 : 0;
        a = pa + aa * F(s); b = pb + ab * F(t);
    }
}
