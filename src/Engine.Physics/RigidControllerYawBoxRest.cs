using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// Controller-policy yaw rest/prefix proof. The legacy dynamic Box/kinematic
// Capsule route is unchanged; Integrated24 adds prescribed Box/dynamic rounds.
public static partial class RigidShapeSweep
{
    // Return false: unchanged rejection/CCD path remains authoritative.
    // Return true + null: one moving supporting plane has a nondecreasing ideal
    // gap throughout the entire remainder and raw uncertainty fits the old band.
    // Return true + hit: only [0, positive prefix] is certified. Resolve this
    // actual sampled candidate, then recompute from the post-impulse state.
    private static bool TryControllerYawBoxRecovery(Motion a, Motion b, Leaf la, Leaf lb,
        long duration, bool startedOverlap, Func<long, long, Distance> sample,
        Func<long> initialDepth, out ShapeSweepHit? continuation)
    {
        continuation = null;
        if (duration <= 0 || duration > H) return false;
        Motion box, capsule; Leaf boxLeaf, capsuleLeaf;
        if (la.Kind == RigidGeometryKind.Box && (lb.Kind == RigidGeometryKind.Capsule || lb.Kind == RigidGeometryKind.Sphere && a.Body.KinematicYawRateRaw!=0))
        { box = a; boxLeaf = la; capsule = b; capsuleLeaf = lb; }
        else if (lb.Kind == RigidGeometryKind.Box && (la.Kind == RigidGeometryKind.Capsule || la.Kind == RigidGeometryKind.Sphere && b.Body.KinematicYawRateRaw!=0))
        { box = b; boxLeaf = lb; capsule = a; capsuleLeaf = la; }
        else return false;
        bool legacyPair=!box.Body.IsStatic && !box.Body.IsKinematic && capsule.Body.IsKinematic
            && capsule.Body.IsStatic && capsule.Body.State.Orientation==PhysicsQuaternion.Identity && capsule.Omega==default;
        bool integratedPair=box.Body.IsKinematic && box.Body.KinematicYawRateRaw!=0 && !capsule.Body.IsStatic
            && (capsuleLeaf.Kind==RigidGeometryKind.Sphere
                || capsule.Body.State.Orientation==PhysicsQuaternion.Identity && capsule.Omega==default);
        if ((!legacyPair && !integratedPair) || box.Omega.XRaw != 0 || box.Omega.ZRaw != 0
            || box.Body.State.Orientation.XRaw != 0 || box.Body.State.Orientation.ZRaw != 0
            || boxLeaf.Id != 0 || capsuleLeaf.Id != 0
            || boxLeaf.LocalPosition != default || capsuleLeaf.LocalPosition != default
            || boxLeaf.LocalOrientation != PhysicsQuaternion.Identity
            || capsuleLeaf.LocalOrientation != PhysicsQuaternion.Identity
            || box.Body.Geometry is { ShapeKind: RigidGeometryKind.Compound }
            || capsule.Body.Geometry is { ShapeKind: RigidGeometryKind.Compound }
            || initialDepth() > ContactBandRaw - DistanceGuardRaw) return false;

        // Match Motion.At's rounded Hamilton derivative, rather than substituting
        // ideal omega*q. q(t)'s half-step and multiply are bounded separately.
        var q = box.Body.State.Orientation;
        var dq = new PhysicsQuaternion(0, box.Omega.YRaw, 0, 0) * q;
        if (dq.XRaw != 0 || dq.ZRaw != 0) return false;
        BigInteger preError = YawCeil(BigInteger.Abs(dq.YRaw) + BigInteger.Abs(dq.WRaw), 2 * (BigInteger)S) + 2;
        if (preError > S / 8) return false; // Failed proof prerequisite, not a new motion budget.
        BigInteger qError = 8 * preError + 16;
        BigInteger matrixError = YawCeil(4 * (BigInteger)S * qError + 2 * qError * qError, S) + 1;
        BigInteger geometryError = 2 // Two independently rounded relative COM coordinates.
            + 2 * (YawCeil(matrixError * ((BigInteger)boxLeaf.Dimensions.XRaw + boxLeaf.Dimensions.ZRaw), S) + 1)
            + 2 * (YawCeil(8 * (BigInteger)capsuleLeaf.Dimensions.XRaw, S) + 1)
            + 8; // Support/dot/witness rounding remains inside the existing guard.
        BigInteger budget = ContactBandRaw - DistanceGuardRaw - geometryError;
        if (budget.Sign <= 0) return false;

        // Integrated24 may start separated and approach, then retreat, without
        // ever touching. A nonmonotone gap cannot use the old monotone rest
        // shortcut. Prove strict positive separation on the ORIGINAL complete
        // rounded motion instead: every ideal gap must exceed all geometry
        // uncertainty. An allowed-band certificate is insufficient here.
        if(integratedPair)
            for(int face=0;face<4;face++)
                if(YawGapProof(box,capsule,boxLeaf,capsuleLeaf,dq,duration,face,-geometryError-1,false))return true;

        // Each of four horizontal Box faces is a valid supporting plane at all
        // times, even if the finite closest feature switches to an edge/corner.
        // A fixed normal/endpoint/chord test is deliberately not used.
        for (int face = 0; face < 4; face++)
            if (YawGapProof(box, capsule, boxLeaf, capsuleLeaf, dq, duration, face, budget,
                requireNondecreasing: true)) return true;

        if(integratedPair)
        {
            // InitialFaceImpact already recovered every real closing finite
            // manifold before this initial-band branch. A full original-path
            // gap certificate may keep the remainder inside the SAME existing
            // band; a separated starting pose cannot use that null result.
            var initial=sample(0,duration);
            bool ProvedPrefix(long prefixTime)
            {
                for(int face=0;face<4;face++)
                    if(YawGapProof(box,capsule,boxLeaf,capsuleLeaf,dq,prefixTime,face,budget,false))return true;
                return false;
            }
            bool fullPrefix=ProvedPrefix(duration);
            if((initial.Inside || initial.Upper<=ContactBandRaw) && fullPrefix)return true;
            // Seek the greatest original safe prefix, rather than repeatedly
            // halving away from a future near interval. The actual finite face
            // manifold owns the closing witness; GJK's rounded midpoint need
            // not have the same closing surface-point velocity.
            long lower=0,upper=duration;
            for(int iteration=0;iteration<MaximumBisectionIterations && upper-lower>1;iteration++)
            {
                long candidateTime=lower+(upper-lower)/2;
                if(!ProvedPrefix(candidateTime)){upper=candidateTime;continue;}
                lower=candidateTime;
                long fraction=Fraction(candidateTime,duration);
                if(fraction<=0 || (Engine.Core.Numerics.Prototypes.Fix64.FromRaw(duration)*Engine.Core.Numerics.Prototypes.Fix64.FromRaw(fraction)).Raw!=candidateTime)continue;
                var distance=sample(candidateTime,duration-candidateTime);
                if(!distance.Inside && distance.Upper>ContactBandRaw)continue;
                var atA=new Motion(a.At(candidateTime));var atB=new Motion(b.At(candidateTime));
                var closing=InitialFaceImpact(atA,atB,la,lb,null,startedOverlap,true);
                if(closing is not {} actual)continue;
                continuation=actual with {FractionRaw=fraction,LowerFractionRaw=fraction};return true;
            }
            return false;
        }

        // Keep the old 32-iteration numerical limit. Each accepted prefix is
        // positive and is certified over the entire interval by a polynomial
        // convex-hull bound. A failed proof never turns into a skip.
        long prefix = duration / 2;
        for (int iteration = 0; iteration < MaximumBisectionIterations && prefix > 0;
            iteration++, prefix /= 2)
        {
            bool proved = false;
            for (int face = 0; face < 4 && !proved; face++)
                proved = YawGapProof(box, capsule, boxLeaf, capsuleLeaf, dq, prefix, face, budget,
                    requireNondecreasing: false);
            if (!proved) continue;
            var atPrefix = sample(prefix, duration - prefix);
            // A separating/remote witness cannot masquerade as a contact. The
            // actual rounded finite-feature/GJK result owns point/normal/feature.
            if (!atPrefix.Inside && atPrefix.Upper > ContactBandRaw) return false;
            if (Fraction(prefix, duration) <= 0) return false;
            continuation=Hit(a,b,la,lb,duration,prefix,prefix,atPrefix,startedOverlap,true);
            return true;
        }
        return false;
    }

    private static bool YawGapProof(Motion box, Motion capsule, Leaf boxLeaf, Leaf capsuleLeaf,
        PhysicsQuaternion derivative, long prefix, int face, BigInteger budget, bool requireNondecreasing)
    {
        // u in [0,1], L=2S. Y,W are unnormalized raw quaternion coordinates
        // scaled by L, with exact coefficients. D is always positive if proved.
        BigInteger l = 2 * (BigInteger)S;
        BigInteger[] y = [l * box.Body.State.Orientation.YRaw, (BigInteger)derivative.YRaw * prefix];
        BigInteger[] w = [l * box.Body.State.Orientation.WRaw, (BigInteger)derivative.WRaw * prefix];
        var yy = YawMultiply(y, y); var ww = YawMultiply(w, w);
        var denominator = YawAdd(yy, ww);
        var minimumNorm = (l * (S / 2)) * (l * (S / 2));
        var normProof = (BigInteger[])denominator.Clone(); normProof[0] -= minimumNorm;
        if (!YawBernsteinNonnegative(normProof)) return false;
        var cosine = YawAdd(ww, YawScale(yy, -1));
        var minusSine = YawScale(YawMultiply(y, w), -2);
        var delta = capsule.Body.State.Position - box.Body.State.Position;
        var velocity = capsule.Body.State.Velocity - box.Body.State.Velocity;
        BigInteger[] dx = [(BigInteger)S * delta.XRaw, (BigInteger)velocity.XRaw * prefix];
        BigInteger[] dz = [(BigInteger)S * delta.ZRaw, (BigInteger)velocity.ZRaw * prefix];
        bool xFace = face < 2; int sign = (face & 1) == 0 ? -1 : 1;
        var numerator = xFace
            ? YawAdd(YawMultiply(cosine, dx), YawMultiply(minusSine, dz))
            : YawAdd(YawMultiply(YawScale(minusSine, -1), dx), YawMultiply(cosine, dz));
        numerator = YawScale(numerator, sign);
        long extent = xFace ? boxLeaf.Dimensions.XRaw : boxLeaf.Dimensions.ZRaw;
        // gap_raw = numerator/(S*D) - extent - radius.
        var gapProof = YawAdd(numerator, YawScale(denominator,
            -(BigInteger)S * ((BigInteger)extent + capsuleLeaf.Dimensions.XRaw - budget)));
        if (!YawBernsteinNonnegative(gapProof)) return false;
        if (!requireNondecreasing) return true;
        // Exact sign of derivative of numerator/D. Ideal future closing makes
        // whole-rest fail even when all endpoint positions look acceptable.
        var derivativeProof = YawAdd(YawMultiply(YawDerivative(numerator), denominator),
            YawScale(YawMultiply(numerator, YawDerivative(denominator)), -1));
        return YawBernsteinNonnegative(derivativeProof);
    }

    private static BigInteger YawCeil(BigInteger value, BigInteger divisor) => (value + divisor - 1) / divisor;
    private static BigInteger[] YawAdd(BigInteger[] a, BigInteger[] b)
    {
        var result = new BigInteger[Math.Max(a.Length, b.Length)];
        for (int i = 0; i < result.Length; i++) result[i] = (i < a.Length ? a[i] : 0) + (i < b.Length ? b[i] : 0);
        return result;
    }
    private static BigInteger[] YawScale(BigInteger[] a, BigInteger scale) => a.Select(v => v * scale).ToArray();
    private static BigInteger[] YawMultiply(BigInteger[] a, BigInteger[] b)
    {
        var result = new BigInteger[a.Length + b.Length - 1];
        for (int i = 0; i < a.Length; i++) for (int j = 0; j < b.Length; j++) result[i + j] += a[i] * b[j];
        return result;
    }
    private static BigInteger[] YawDerivative(BigInteger[] a)
    {
        if (a.Length <= 1) return [0];
        var result = new BigInteger[a.Length - 1];
        for (int i = 1; i < a.Length; i++) result[i - 1] = i * a[i];
        return result;
    }
    private static BigInteger YawChoose(int n, int k)
    {
        BigInteger result = 1;
        for (int i = 1; i <= k; i++) result = result * (n - i + 1) / i;
        return result;
    }
    private static bool YawBernsteinNonnegative(BigInteger[] power)
    {
        // b_i = sum(k<=i) a_k C(i,k)/C(n,k). n! is a common integer
        // denominator; no coefficient is rounded and no time sample is used.
        int degree = power.Length - 1; BigInteger common = 1;
        for (int i = 2; i <= degree; i++) common *= i;
        for (int i = 0; i <= degree; i++)
        {
            BigInteger coefficient = 0;
            for (int k = 0; k <= i; k++) coefficient += power[k] * YawChoose(i, k) * (common / YawChoose(degree, k));
            if (coefficient.Sign < 0) return false;
        }
        return true;
    }
}
