namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private bool ProjectPair(int pair, int a, int b)
    {
        ClosestPrepared(pair, a, b, out var pa, out var pb);
        var delta = pb - pa;
        long length = delta.LengthRaw(), depth = 2 * Radius - length;
        if (depth <= PositionSlop) return false;
        if (length > 4)
        {
            var shift = delta * (F(depth - PositionSlop + 2) * F(3 * S / 2) / F(2 * length));
            candidatePosition[a] -= shift; candidatePosition[b] += shift;
            return true;
        }
        var reference = Math.Abs(candidateAxis[a].XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitZ;
        var n = length > 4 ? delta / F(length) : Normalize(GrainVector.Cross(candidateAxis[a], reference));
        var k = F(2 * S) * GrainVector.Dot(n, n);
        var impulse = F(depth - PositionSlop + 2) * F(3 * S / 2) / k;
        candidatePosition[a] -= n * impulse; candidatePosition[b] += n * impulse;
        return true;
    }

    private bool ProjectRefinedPair(int pair, int a, int b)
    {
        ClosestPrepared(pair, a, b, out var pa, out var pb);
        var delta = pb - pa;
        long length = delta.LengthRaw(), depth = 2 * Radius - length;
        if (depth <= PositionSlop) return false;
        if (length > 4)
        {
            var shift = delta * (F(depth - PositionSlop + 2) * F(S) / F(2 * length));
            candidatePosition[a] -= shift; candidatePosition[b] += shift;
            return true;
        }
        var reference = Math.Abs(candidateAxis[a].XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitZ;
        var n = length > 4 ? delta / F(length) : Normalize(GrainVector.Cross(candidateAxis[a], reference));
        var k = F(2 * S) * GrainVector.Dot(n, n);
        var impulse = F(depth - PositionSlop + 2) * F(S) / k;
        candidatePosition[a] -= n * impulse; candidatePosition[b] += n * impulse;
        return true;
    }

    private void ProjectBowl(int a, GrainVector arm, GrainVector n, long depth)
    {
        if (depth <= PositionSlop) return;
        var k = GrainVector.Dot(n, n);
        var impulse = F(depth - PositionSlop + 2) / k;
        candidatePosition[a] -= n * impulse;
    }
}
