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
        ref var certificate = ref separationCertificates[pair];
        if (certificate.Margin <= 0 || certificate.Revision != pairRevision) return false;
        // L1 bounds L2 without a square root. Relative COM motion cancels common transport.
        long movement = checked(Manhattan(candidatePosition[b] - candidatePosition[a] - certificate.RelativePosition)
            + MultiplyCeiling(Half, checked(Manhattan(candidateAxis[a] - certificate.AxisA) + Manhattan(candidateAxis[b] - certificate.AxisB))));
        return movement < certificate.Margin;
    }

    private void CertifySeparatedPair(int pair, int a, int b, GrainVector witnessDirection, long reach)
    {
        ref var certificate = ref separationCertificates[pair];
        certificate.Margin = 0;
        if (witnessDirection.LengthRaw() <= 4) return;
        var normal = Normalize(Normalize(witnessDirection));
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
