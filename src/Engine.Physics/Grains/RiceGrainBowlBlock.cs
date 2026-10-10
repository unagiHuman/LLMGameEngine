namespace Engine.Physics.Grains;

internal struct GrainBowlVelocityBlock
{
    internal int Start, Count;
    internal GrainScalar K00, K01, K11, Determinant;
    internal bool Prepared;
}

public sealed partial class RiceGrainWorld
{
    // At most one group per grain: PrepareBowlPlanes appends all of its endpoints
    // consecutively. This bounded scratch is derived and never enters Save.
    private readonly GrainBowlVelocityBlock[] bowlVelocityBlocks = new GrainBowlVelocityBlock[1000];
    private int bowlVelocityBlockCount;

    private void PrepareBowlVelocityBlocks()
    {
        bowlVelocityBlockCount = 0;
        for (int start = 0; start < bowlPlaneCount;)
        {
            int end = start + 1;
            while (end < bowlPlaneCount && bowlPlanes[end].A == bowlPlanes[start].A) end++;
            ref var block = ref bowlVelocityBlocks[bowlVelocityBlockCount++];
            block = new() { Start = start, Count = end - start };
            if (block.Count == 2 && bowlPlanes[start].B == -1 && bowlPlanes[start + 1].B == -1)
            {
                EnsureNormalPrepared(bowlPlanes[start].VelocityIndex);
                EnsureNormalPrepared(bowlPlanes[start + 1].VelocityIndex);
                ref var first = ref normalVelocity[bowlPlanes[start].VelocityIndex];
                ref var second = ref normalVelocity[bowlPlanes[start + 1].VelocityIndex];
                block.K00 = first.Axis.Denominator; block.K11 = second.Axis.Denominator;
                // Response is self-adjoint analytically. Average both Q16 RNE
                // evaluations to define a symmetric matrix explicitly.
                var cross01 = GrainVector.Dot(first.Axis.Direction, second.Axis.Direction)
                    + GrainVector.Dot(first.Axis.JacobianA, second.Axis.ResponseA);
                var cross10 = GrainVector.Dot(second.Axis.Direction, first.Axis.Direction)
                    + GrainVector.Dot(second.Axis.JacobianA, first.Axis.ResponseA);
                block.K01 = (cross01 + cross10) * F(S / 2);
                var diagonal = block.K00 * block.K11;
                block.Determinant = diagonal - block.K01 * block.K01;
                // Nearly dependent endpoint normals retain the existing scalar
                // route instead of amplifying fixed-point matrix roundoff.
                block.Prepared = block.K00.Raw > 0 && block.K11.Raw > 0
                    && block.Determinant.Raw > Math.Max(8, diagonal.Raw / 1024);
            }
            start = end;
        }
    }

    private void SolveBowlVelocity(bool friction)
    {
        for (int g = 0; g < bowlVelocityBlockCount; g++)
        {
            ref var block = ref bowlVelocityBlocks[g];
            if (block.Prepared && SolveBowlNormalBlock(ref block))
            {
                if (friction)
                {
                    SolvePreparedFriction(ref bowlPlanes[block.Start]);
                    SolvePreparedFriction(ref bowlPlanes[block.Start + 1]);
                }
            }
            else
                for (int c = block.Start; c < block.Start + block.Count; c++) SolvePreparedVelocity(ref bowlPlanes[c], friction);
        }
    }

    private bool SolveBowlNormalBlock(ref GrainBowlVelocityBlock block)
    {
        ref var first = ref normalVelocity[bowlPlanes[block.Start].VelocityIndex];
        ref var second = ref normalVelocity[bowlPlanes[block.Start + 1].VelocityIndex];
        var old0 = first.Axis.Impulse; var old1 = second.Axis.Impulse;
        // Current velocities already include the accumulated lambda. Subtract
        // that contribution to formulate K*lambda - rhs >= 0, lambda >= 0.
        var rhs0 = first.Target - RelativeSpeed(first.A, first.B, first.WallVelocity, ref first.Axis)
            + block.K00 * old0 + block.K01 * old1;
        var rhs1 = second.Target - RelativeSpeed(second.A, second.B, second.WallVelocity, ref second.Axis)
            + block.K01 * old0 + block.K11 * old1;
        if (!BowlLcp(ref block, rhs0, rhs1, out var lambda0, out var lambda1)) return false;
        velocitySolveCount += 2;
        first.Axis.Impulse = lambda0; second.Axis.Impulse = lambda1;
        var change0 = lambda0 - old0; var change1 = lambda1 - old1;
        if (change0.Raw != 0) ApplyPrepared(first.A, first.B, ref first.Axis, change0);
        if (change1.Raw != 0) ApplyPrepared(second.A, second.B, ref second.Axis, change1);
        return true;
    }

    private static bool BowlLcp(ref GrainBowlVelocityBlock block, GrainScalar rhs0, GrainScalar rhs1,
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
