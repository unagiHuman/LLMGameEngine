namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private struct GrainSeparationCertificate
    {
        internal int Revision;
        internal long Margin;
        internal GrainVector RelativePosition, AxisA, AxisB;
    }

    private GrainSeparationCertificate[] separationCertificates = [];

    private static long Manhattan(GrainVector value) => checked(Math.Abs(value.XRaw) + Math.Abs(value.YRaw) + Math.Abs(value.ZRaw));

    private bool SeparatedCertificateValid(int pair, int a, int b)
    {
        if (SolverMode == RiceSolverMode.SphereCcd)
        {
            ref var prepared = ref SphereTickPair(pair);
            if (prepared.Margin <= 0) return false;
            return SeparatedSphereCertificateValid(pair, candidatePosition[b] - candidatePosition[a]);
        }
        ref var certificate = ref separationCertificates[pair];
        if (certificate.Margin <= 0 || certificate.Revision != pairRevision) return false;
        // L1 bounds L2 without a square root. Relative COM motion cancels common transport.
        long movement = Manhattan(candidatePosition[b] - candidatePosition[a] - certificate.RelativePosition);
        if (CollisionShape != RiceCollisionShape.Sphere)
            movement = checked(movement + MultiplyCeiling(Half,
                checked(Manhattan(candidateAxis[a] - certificate.AxisA) + Manhattan(candidateAxis[b] - certificate.AxisB))));
        return movement < certificate.Margin;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private bool SeparatedSphereCertificateValid(int pair, GrainVector relativePosition)
    {
        ref var prepared = ref SphereTickPair(pair);
        if (prepared.Margin <= 0) return false;
        long relativeDrift = Manhattan(relativePosition - prepared.RelativePosition);
        if (relativeDrift >= prepared.Margin) return false;
        sphereSeparationProofReuses++; return true;
    }

    private void CertifySeparatedPair(int pair, int a, int b, GrainVector witnessDirection, long reach)
    {
        if (SolverMode == RiceSolverMode.SphereCcd)
        {
            ref var prepared = ref SphereTickPair(pair);
            prepared.Margin = Math.Max(0, LengthFloor(witnessDirection) - reach - 64);
            prepared.RelativePosition = witnessDirection;
            return;
        }
        ref var certificate = ref separationCertificates[pair];
        certificate.Margin = 0;
        long witnessLength = witnessDirection.LengthRaw();
        if (SphereLowIteration)
        {
            // Sphere witnesses are COMs: floor distance minus L1 relative drift is a
            // separating lower bound. No normal/axis projection needs preparing.
            if ((ulong)(witnessLength * witnessLength) > Squared(witnessDirection)) witnessLength--;
            long sphereMargin = witnessLength - reach - 64;
            if (sphereMargin > 0) certificate = new() { Revision = pairRevision, Margin = sphereMargin,
                RelativePosition = witnessDirection };
            return;
        }
        if (witnessLength <= 4) return;
        var normal = NormalizeTwice(witnessDirection, witnessLength);
        long length = LengthCeiling(normal);
        if (length == 0) return;
        var relative = candidatePosition[b] - candidatePosition[a];
        long extent = MultiplyCeiling(Half, checked(Math.Abs(GrainVector.Dot(candidateAxis[a], normal).Raw)
            + Math.Abs(GrainVector.Dot(candidateAxis[b], normal).Raw)));
        // A separating-axis lower bound, independent of the accuracy of ClosestGrain.
        // Reserve fixed-point dot/endpoint rounding before dividing by an upper normal length.
        long projection = checked(GrainVector.Dot(relative, normal).Raw - extent - 64);
        if (projection <= 0) return;
        long margin = checked((long)((Int128)projection * S / length) - reach - 64);
        if (margin <= 0) return;
        certificate = new() { Revision = pairRevision, Margin = margin, RelativePosition = relative,
            AxisA = candidateAxis[a], AxisB = candidateAxis[b] };
    }
}
