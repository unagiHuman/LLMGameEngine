namespace Engine.Physics.Grains;

internal struct GrainPairVelocityBlock
{
    internal int Start, Count;
    internal GrainScalar K00, K01, K11, Determinant;
    internal bool Prepared;
}

public sealed partial class RiceGrainWorld
{
    private readonly GrainPairVelocityBlock[] pairVelocityBlocks = new GrainPairVelocityBlock[65536];
    private int pairVelocityBlockCount;

    private bool TryParallelPairWitnesses(int a, int b, long reach, ref int tests,
        out GrainVector pa0, out GrainVector pb0, out GrainVector pa1, out GrainVector pb1)
    {
        pa0 = pb0 = pa1 = pb1 = default;
        if (CollisionShape == RiceCollisionShape.Sphere) return false;
        var aa = candidateAxis[a]; var bb = candidateAxis[b];
        var a2 = GrainVector.Dot(aa, aa); var b2 = GrainVector.Dot(bb, bb); var cross = GrainVector.Dot(aa, bb);
        long alignment = checked(cross.Raw * cross.Raw), norms = checked(a2.Raw * b2.Raw);
        // cos^2 >= .99 includes antiparallel axes. Keep their actual measured
        // norm in the projection instead of assuming exact Q16 unit length.
        if (a2.Raw <= 0 || b2.Raw <= 0 || alignment < norms - norms / 100) return false;
        var center = GrainVector.Dot(candidatePosition[b] - candidatePosition[a], aa) / a2;
        var extent = F(Half) * F(Math.Abs(cross.Raw)) / a2;
        long low = Math.Max(-Half, checked(center.Raw - extent.Raw));
        long high = Math.Min(Half, checked(center.Raw + extent.Raw));
        if (high - low < Half / 2) return false;

        // Pick both extrema of the common projected interval, then project each
        // onto B and clamp its parameter. Every witness lies on its own finite
        // centerline; use its actual delta rather than an authored plane normal.
        pa0 = candidatePosition[a] + aa * F(low); pa1 = candidatePosition[a] + aa * F(high);
        var t0 = GrainVector.Dot(pa0 - candidatePosition[b], bb) / b2;
        var t1 = GrainVector.Dot(pa1 - candidatePosition[b], bb) / b2;
        pb0 = candidatePosition[b] + bb * F(Math.Clamp(t0.Raw, -Half, Half));
        pb1 = candidatePosition[b] + bb * F(Math.Clamp(t1.Raw, -Half, Half));
        long separation = Half / 3;
        if (Squared(pa1 - pa0) < (ulong)(separation * separation) || Squared(pb1 - pb0) < (ulong)(separation * separation)) return false;
        tests += 2;
        ulong d0 = Squared(pb0 - pa0), d1 = Squared(pb1 - pa1), maximum = (ulong)(reach * reach);
        // A coincident centerline has no unique geometric delta normal. Retain
        // the existing deterministic single-witness fallback in that case.
        return d0 >= 25 && d1 >= 25 && d0 <= maximum && d1 <= maximum;
    }

    private void AppendPairVelocityPlane(int a, int b, GrainVector pa, GrainVector pb, bool velocityRows, GrainScalar dt)
    {
        if (planeCount >= contactPlanes.Length || planeCount >= PairVelocityCapacity) throw new RigidBodyException("RICE_VELOCITY_PLANE_COUNT");
        var delta = pb - pa; long length = delta.LengthRaw();
        var basis = Math.Abs(candidateAxis[a].XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitZ;
        var normal = length > 4 ? delta / F(length) : Normalize(GrainVector.Cross(candidateAxis[a], basis));
        long norm = normal.LengthRaw();
        var support = GrainVector.Dot(candidatePosition[b] - candidatePosition[a] - delta, normal) + F(2 * Radius) * F(norm);
        int c = planeCount++;
        contactPlanes[c] = new() { A = a, B = b, VelocityIndex = c, Normal = normal,
            ArmA = pa + normal * F(Radius) - candidatePosition[a], ArmB = pb - normal * F(Radius) - candidatePosition[b],
            Support = support.Raw + 4, Slop = (F(PositionSlop) * F(norm)).Raw };
        if (velocityRows) PrepareVelocity(ref contactPlanes[c], dt);
    }

    private void PreparePairVelocityBlocks()
    {
        pairVelocityBlockCount = 0;
        for (int start = 0; start < planeCount;)
        {
            int end = start + 1;
            while (end < planeCount && contactPlanes[end].A == contactPlanes[start].A && contactPlanes[end].B == contactPlanes[start].B) end++;
            if (pairVelocityBlockCount == pairVelocityBlocks.Length) throw new RigidBodyException("RICE_VELOCITY_BLOCK_COUNT");
            ref var block = ref pairVelocityBlocks[pairVelocityBlockCount++];
            block = new() { Start = start, Count = end - start };
            if (block.Count == 2)
            {
                EnsureNormalPrepared(contactPlanes[start].VelocityIndex);
                EnsureNormalPrepared(contactPlanes[start + 1].VelocityIndex);
                ref var first = ref normalVelocity[contactPlanes[start].VelocityIndex];
                ref var second = ref normalVelocity[contactPlanes[start + 1].VelocityIndex];
                block.K00 = first.Axis.Denominator; block.K11 = second.Axis.Denominator;
                var cross01 = F(2 * S) * GrainVector.Dot(first.Axis.Direction, second.Axis.Direction)
                    + GrainVector.Dot(first.Axis.JacobianA, second.Axis.ResponseA) + GrainVector.Dot(first.Axis.JacobianB, second.Axis.ResponseB);
                var cross10 = F(2 * S) * GrainVector.Dot(second.Axis.Direction, first.Axis.Direction)
                    + GrainVector.Dot(second.Axis.JacobianA, first.Axis.ResponseA) + GrainVector.Dot(second.Axis.JacobianB, first.Axis.ResponseB);
                block.K01 = (cross01 + cross10) * F(S / 2);
                var diagonal = block.K00 * block.K11;
                block.Determinant = diagonal - block.K01 * block.K01;
                block.Prepared = block.K00.Raw > 0 && block.K11.Raw > 0 && block.Determinant.Raw > Math.Max(8, diagonal.Raw / 1024);
            }
            start = end;
        }
    }

    private void SolvePairVelocity(bool friction)
    {
        for (int g = 0; g < pairVelocityBlockCount; g++)
        {
            ref var block = ref pairVelocityBlocks[g];
            if (block.Prepared && SolvePairNormalBlock(ref block))
            {
                if (friction)
                {
                    SolvePreparedFriction(ref contactPlanes[block.Start]);
                    SolvePreparedFriction(ref contactPlanes[block.Start + 1]);
                }
            }
            else
                for (int c = block.Start; c < block.Start + block.Count; c++) SolvePreparedVelocity(ref contactPlanes[c], friction);
        }
    }

    private bool SolvePairNormalBlock(ref GrainPairVelocityBlock block)
    {
        ref var first = ref normalVelocity[contactPlanes[block.Start].VelocityIndex];
        ref var second = ref normalVelocity[contactPlanes[block.Start + 1].VelocityIndex];
        var old0 = first.Axis.Impulse; var old1 = second.Axis.Impulse;
        var rhs0 = first.Target - RelativeSpeed(first.A, first.B, first.WallVelocity, ref first.Axis)
            + block.K00 * old0 + block.K01 * old1;
        var rhs1 = second.Target - RelativeSpeed(second.A, second.B, second.WallVelocity, ref second.Axis)
            + block.K01 * old0 + block.K11 * old1;
        if (!PairLcp(ref block, rhs0, rhs1, out var lambda0, out var lambda1)) return false;
        velocitySolveCount += 2;
        first.Axis.Impulse = lambda0; second.Axis.Impulse = lambda1;
        var change0 = lambda0 - old0; var change1 = lambda1 - old1;
        if (change0.Raw != 0) ApplyPrepared(first.A, first.B, ref first.Axis, change0);
        if (change1.Raw != 0) ApplyPrepared(second.A, second.B, ref second.Axis, change1);
        return true;
    }

    private static bool PairLcp(ref GrainPairVelocityBlock block, GrainScalar rhs0, GrainScalar rhs1,
        out GrainScalar lambda0, out GrainScalar lambda1)
    {
        lambda0 = (block.K11 * rhs0 - block.K01 * rhs1) / block.Determinant;
        lambda1 = (block.K00 * rhs1 - block.K01 * rhs0) / block.Determinant;
        if (lambda0.Raw >= 0 && lambda1.Raw >= 0) return true;
        lambda0 = rhs0 / block.K00; lambda1 = GrainScalar.Zero;
        if (lambda0.Raw >= 0 && (block.K01 * lambda0 - rhs1).Raw >= 0) return true;
        lambda0 = GrainScalar.Zero; lambda1 = rhs1 / block.K11;
        if (lambda1.Raw >= 0 && (block.K01 * lambda1 - rhs0).Raw >= 0) return true;
        lambda0 = lambda1 = GrainScalar.Zero;
        return rhs0.Raw <= 0 && rhs1.Raw <= 0;
    }
}
