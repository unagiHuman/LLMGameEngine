namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private struct GrainPoseRow
    {
        internal int A, B;
        internal GrainVector Normal, JacobianA, JacobianB, ResponseA, ResponseB;
        internal GrainScalar Depth, Diagonal;
    }
    private GrainPoseRow LocalPoseRow(int index, GrainBowlPose pose)
    {
        ref var c = ref workingPersistentContacts[index];
        long gap = PersistentGap(ref c, pose, out var armA, out var armB, out _);
        var ja = GrainVector.Cross(armA, c.Normal); var jb = GrainVector.Cross(armB, c.Normal);
        if (CollisionShape == RiceCollisionShape.Sphere) ja = jb = default;
        var ra = Response(ja, candidateAxis[c.A]); var rb = c.B >= 0 ? Response(jb, candidateAxis[c.B]) : default;
        return new() { A = c.A, B = c.B, Normal = c.Normal, JacobianA = ja, JacobianB = jb, ResponseA = ra, ResponseB = rb,
            Depth = gap < -InternalDepth ? F(-gap - PositionSlop + 2) : GrainScalar.Zero,
            Diagonal = F(c.B >= 0 ? 2 * S : S) * GrainVector.Dot(c.Normal, c.Normal) + GrainVector.Dot(ja, ra) + GrainVector.Dot(jb, rb) };
    }
    private void ProjectLocalContacts(GrainBowlPose pose)
    {
        for (int at = 0; at < activePersistentCount; at++)
        {
            int first = activePersistent[at]; var r0 = LocalPoseRow(first, pose);
            if (at + 1 < activePersistentCount)
            {
                int second = activePersistent[at + 1]; var c0 = workingPersistentContacts[first]; var c1 = workingPersistentContacts[second];
                if (c0.A == c1.A && c0.B == c1.B && (c0.Feature & 1) == 0 && c1.Feature == c0.Feature + 1)
                {
                    var r1 = LocalPoseRow(second, pose);
                    var cross = F(r0.B >= 0 ? 2 * S : S) * GrainVector.Dot(r0.Normal, r1.Normal)
                        + (GrainVector.Dot(r0.JacobianA, r1.ResponseA) + GrainVector.Dot(r1.JacobianA, r0.ResponseA)
                        + GrainVector.Dot(r0.JacobianB, r1.ResponseB) + GrainVector.Dot(r1.JacobianB, r0.ResponseB)) * F(S / 2);
                    var block = new GrainPairVelocityBlock { K00 = r0.Diagonal, K01 = cross, K11 = r1.Diagonal };
                    var diagonal = block.K00 * block.K11; block.Determinant = diagonal - cross * cross;
                    if (block.Determinant.Raw > Math.Max(8, diagonal.Raw / 1024) && PairLcp(ref block, r0.Depth, r1.Depth, out var p, out var q))
                    { ApplyLocalPoseBlock(r0, r1, p, q); at++; continue; }
                }
            }
            if (r0.Depth.Raw > 0 && r0.Diagonal.Raw > 0) ApplyLocalPoseBlock(r0, default, r0.Depth / r0.Diagonal, GrainScalar.Zero);
        }
    }
    private void ApplyLocalPoseBlock(GrainPoseRow a, GrainPoseRow b, GrainScalar p, GrainScalar q)
    {
        if (p.Raw == 0 && q.Raw == 0) return;
        // Bounded local NGS pose response. It does not inject velocity or alter angular momentum.
        p = F(Math.Min(Radius / 4, p.Raw)); q = F(Math.Min(Radius / 4, q.Raw));
        var shift = a.Normal * p + b.Normal * q;
        localPoseSweeps[a.A].Include(candidatePosition[a.A], 0);
        candidatePosition[a.A] -= shift;
        localPoseSweeps[a.A].Include(candidatePosition[a.A], 0);
        var turn = -(a.ResponseA * p + b.ResponseA * q);
        var oldAxis = candidateAxis[a.A];
        localPoseExtent[a.A] = MaximumComponents(localPoseExtent[a.A], LocalShapeExtent(oldAxis, MultiplyCeiling(2 * Half, Manhattan(turn)) + 16));
        if (CollisionShape != RiceCollisionShape.Sphere)
            candidateAxis[a.A] = Normalize(candidateAxis[a.A] + GrainVector.Cross(turn, candidateAxis[a.A]));
        localPoseMovement[a.A] += Manhattan(shift) + MultiplyCeiling(Half, Manhattan(candidateAxis[a.A] - oldAxis)) + 4;
        halfAxes[a.A] = candidateAxis[a.A] * F(Half); solverOmega[a.A] = Response(candidateMomentum[a.A], candidateAxis[a.A]);
        if (a.B < 0) return;
        localPoseSweeps[a.B].Include(candidatePosition[a.B], 0);
        candidatePosition[a.B] += shift;
        localPoseSweeps[a.B].Include(candidatePosition[a.B], 0);
        turn = a.ResponseB * p + b.ResponseB * q;
        oldAxis = candidateAxis[a.B];
        localPoseExtent[a.B] = MaximumComponents(localPoseExtent[a.B], LocalShapeExtent(oldAxis, MultiplyCeiling(2 * Half, Manhattan(turn)) + 16));
        if (CollisionShape != RiceCollisionShape.Sphere)
            candidateAxis[a.B] = Normalize(candidateAxis[a.B] + GrainVector.Cross(turn, candidateAxis[a.B]));
        localPoseMovement[a.B] += Manhattan(shift) + MultiplyCeiling(Half, Manhattan(candidateAxis[a.B] - oldAxis)) + 4;
        halfAxes[a.B] = candidateAxis[a.B] * F(Half); solverOmega[a.B] = Response(candidateMomentum[a.B], candidateAxis[a.B]);
    }
}
