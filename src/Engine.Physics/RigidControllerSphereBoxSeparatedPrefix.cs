using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Keep a future real closing candidate for an initially separated pair.
    // This is deliberately distinct from initial-band recovery and cannot
    // return a null band-depth skip. Only an exact full separated-path proof can
    // return null. Existing Yaw recovery must run first.
    private static bool TryControllerSphereBoxSeparatedRecovery(Motion a, Motion b, Leaf la, Leaf lb,
        long duration, bool started, Func<long, long, Distance> sample,
        Func<long> initialDepth, out ShapeSweepHit? hit)
    {
        hit = null;
        if (started || duration <= 0 || duration > H) return false;
        var initial = sample(0, duration);
        if (initial.Inside || initial.Upper <= ContactBandRaw) return false;

        // The whole-prefix supporting-face polynomial bounds every original
        // pose, including the separated starting pose. Initial depth zero does
        // not replace that interval certificate with an endpoint assumption.
        long depth = initialDepth();
        // This null result proves actual positive separation for every original
        // pose, beyond all rounded-geometry error. It is NOT a band-depth skip.
        if (CertifiedControllerSphereBoxBand(a,b,la,lb,duration,depth,requireSeparation:true,fixedNormal:initial.Normal)) return true;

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
            if ((Fix64.FromRaw(duration) * Fix64.FromRaw(fraction)).Raw != prefix) continue;
            // Use the original four-component normalized-Euler trajectory.
            // Never restart the proof's Motion at the eventual candidate pose.


            var distance = sample(prefix, duration - prefix);
            if (!distance.Inside && distance.Upper > ContactBandRaw) continue;
            var candidate = Hit(a, b, la, lb, duration, prefix, prefix, distance, false, true);
            var contact = new RigidContact(candidate.BodyA, candidate.BodyB, candidate.FeatureId,
                candidate.Point, candidate.Normal, 0, candidate.ChildA, candidate.ChildB);
            var atA = a.At(prefix); var atB = b.At(prefix);
            if (RigidContactSolver.NormalVelocity(atA, atB, contact).Raw >= -S / 65536) continue;

            hit = candidate;
            return true;
        }
        // No actual finite closing witness: the original advance/refusal stays
        // authoritative. Do not suppress sampling, pose or quality exceptions.
        return false;
    }
}
