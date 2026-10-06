using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // A certified original-motion prefix ending at a real closing candidate.
    // The caller must preserve InitialFaceImpact first and gate this helper to
    // its explicit controller initial-band recovery branch. Never use it as
    // the early-separated recovery callback or as a full-duration null proof.
    private static bool TryControllerSphereBoxPrefixRecovery(Motion a, Motion b, Leaf la, Leaf lb,
        long duration, bool started, Func<long, long, Distance> sample,
        Func<long> initialDepth, out ShapeSweepHit? hit)
    {
        hit = null;
        if (duration <= 0 || duration > H) return false;
        // Defend the integration boundary as well as documenting it: a distant
        // initial witness still belongs to the existing future-impact sweep.
        var initial = sample(0, duration);
        if (!initial.Inside && initial.Upper > ContactBandRaw) return false;

        long depth = initialDepth();
        // Search the greatest certified original-motion prefix. A narrow real
        // near/closing interval can lie between two dyadic half samples.
        long lower = 0, upper = duration;
        for (int iteration = 0; iteration < MaximumBisectionIterations && upper-lower>1; iteration++)
        {
            long prefix = lower + (upper-lower)/2;
            if (!CertifiedControllerSphereBoxBand(a, b, la, lb, prefix, depth,fixedNormal:initial.Normal)) { upper=prefix; continue; }
            lower=prefix;
            long fraction = Fraction(prefix, duration);
            if (fraction <= 0 || fraction > S) continue;
            // World PoseAt/advance reconstructs time by this same RNE product.
            // A prefix whose serialized fraction selects another raw instant
            // cannot publish a witness/proof for that other instant.
            if ((Fix64.FromRaw(duration) * Fix64.FromRaw(fraction)).Raw != prefix) continue;
            // Reuse the complete four-quaternion interval proof on the ORIGINAL
            // Motion. Reconstructing Motion from At(prefix) would change the
            // normalized-Euler path and would not certify this elapsed prefix.


            var distance = sample(prefix, duration - prefix);
            if (!distance.Inside && distance.Upper > ContactBandRaw) continue;
            var candidate = Hit(a, b, la, lb, duration, prefix, prefix, distance, started, true);
            var contact = new RigidContact(candidate.BodyA, candidate.BodyB, candidate.FeatureId,
                candidate.Point, candidate.Normal, 0, candidate.ChildA, candidate.ChildB);
            // Match Select's shared midpoint, current COM/orientation/inertia
            // and RNE normal velocity, rather than the two GJK witness arms.
            var atA = a.At(prefix); var atB = b.At(prefix);
            if (RigidContactSolver.NormalVelocity(atA, atB, contact).Raw >= -S / 65536) continue;

            hit = candidate;
            return true;
        }
        // No positive closing candidate: preserve the caller's old refusal or
        // sweep fallback. Sampling/pose/contact exceptions are not suppressed.
        return false;
    }
}
