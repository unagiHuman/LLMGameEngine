using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Only the initial-band Box/UnitY Plane recovery. A positive prefix is
    // certified for every original rounded pose before a real closing sample.
    private static bool TryControllerBoxPlanePrefixRecovery(Motion box, Leaf leaf, Leaf other,
        RigidPlane plane, long duration, bool started, Func<long,long,Distance> sample,
        Func<long> initialDepth, out ShapeSweepHit? hit)
    {
        hit = null;
        if (duration <= 0 || duration > H || plane.Normal != PhysicsVector3.UnitY
            || !ControllerBandCenteredPrimitive(box,leaf,RigidGeometryKind.Box)) return false;
        var initial = sample(0,duration);
        if (!initial.Inside && initial.Upper > ContactBandRaw) return false;
        long depth = initialDepth();
        var planeBody = new ContactBody(new(new(plane.Id,RigidShape.Sphere,S,new(S/8,0,0)),
            default,default,PhysicsQuaternion.Identity,default),true);
        // Search the greatest certified original-motion prefix. A narrow real
        // near/closing interval can lie between two dyadic half samples.
        long lower = 0, upper = duration;
        for (int iteration = 0; iteration < MaximumBisectionIterations && upper-lower>1; iteration++)
        {
            long prefix = lower + (upper-lower)/2;
            if (!CertifiedControllerBoxPlaneBand(box,leaf,plane,prefix,depth)) { upper=prefix; continue; }
            lower=prefix;
            long fraction = Fraction(prefix,duration);
            if (fraction<=0 || fraction>S
                || (Fix64.FromRaw(duration)*Fix64.FromRaw(fraction)).Raw != prefix) continue;

            var distance = sample(prefix,duration-prefix);
            if (!distance.Inside && distance.Upper > ContactBandRaw) continue;
            var candidate = Hit(box,null,leaf,other,duration,prefix,prefix,distance,started,true);
            var contact = new RigidContact(candidate.BodyA,candidate.BodyB,candidate.FeatureId,
                candidate.Point,candidate.Normal,0,candidate.ChildA,candidate.ChildB);
            if (RigidContactSolver.NormalVelocity(box.At(prefix),planeBody,contact).Raw >= -S/65536) continue;
            hit = candidate; return true;
        }
        return false;
    }
}
