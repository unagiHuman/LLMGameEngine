using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Stabilization opt-in full-interval certificate. Advance's initial-band/nonclosing
    // controller branch invokes this proof, after the existing manifold gate.
    // False preserves the existing rotation-proximity refusal and CCD fallback.
    private static bool CertifiedControllerSphereBoxBand(Motion a, Motion? b, Leaf la, Leaf lb,
        long duration, long initialDepth, bool requireSeparation = false, PhysicsVector3 fixedNormal = default)
    {
        if (b is null || duration <= 0 || duration > H || initialDepth < 0 || initialDepth > ContactBandRaw - DistanceGuardRaw) return false;
        if (CertifiedControllerSphereBoxDistanceSquared(a, b, la, lb, duration, initialDepth, requireSeparation, 0)
            || CertifiedControllerSphereBoxDistanceSquared(a, b, la, lb, duration, initialDepth, requireSeparation, duration / 2)
            || CertifiedControllerSphereBoxDistanceSquared(a, b, la, lb, duration, initialDepth, requireSeparation, duration)) return true;
        if (fixedNormal != default && CertifiedControllerSphereBoxFixedNormal(a,b,la,lb,duration,initialDepth,fixedNormal,requireSeparation)) return true;
        if (b is null || duration<=0 || duration>H || initialDepth<0 || initialDepth>ContactBandRaw-DistanceGuardRaw) return false; var startDirection=ControllerSphereBoxSupportNormal(a,b,la,lb,0);
        if(startDirection!=default&&CertifiedControllerSphereBoxFixedNormal(a,b,la,lb,duration,initialDepth,startDirection,requireSeparation))return true;
        if(CertifiedControllerSphereBoxMovingSupport(a,b,la,lb,duration,initialDepth,requireSeparation,0)
            ||CertifiedControllerSphereBoxMovingSupport(a,b,la,lb,duration,initialDepth,requireSeparation,duration/2)
            ||CertifiedControllerSphereBoxMovingSupport(a,b,la,lb,duration,initialDepth,requireSeparation,duration))return true;
        var endDirection=ControllerSphereBoxSupportNormal(a,b,la,lb,duration);
        if(endDirection!=default&&CertifiedControllerSphereBoxFixedNormal(a,b,la,lb,duration,initialDepth,endDirection,requireSeparation))return true;
        if (b is null || duration <= 0 || duration > H || initialDepth < 0
            || initialDepth > ContactBandRaw - DistanceGuardRaw)
            return false;
        Motion box, sphere; Leaf boxLeaf, sphereLeaf;
        if (la.Kind == RigidGeometryKind.Box && lb.Kind == RigidGeometryKind.Sphere)
        { box = a; boxLeaf = la; sphere = b; sphereLeaf = lb; }
        else if (lb.Kind == RigidGeometryKind.Box && la.Kind == RigidGeometryKind.Sphere)
        { box = b; boxLeaf = lb; sphere = a; sphereLeaf = la; }
        else return false;
        if (!ControllerBandCenteredPrimitive(box, boxLeaf, RigidGeometryKind.Box)
            || !ControllerBandCenteredPrimitive(sphere, sphereLeaf, RigidGeometryKind.Sphere))
            return false;

        try
        {
            // Exactly Motion.At's already rounded Hamilton derivative. The
            // polynomial does not replace it with an ideal omega*q product.
            var q = box.Body.State.Orientation;
            if (Int128.Abs((Int128)Norm(q) - S) > 8) return false;
            var dq = new PhysicsQuaternion(box.Omega.XRaw, box.Omega.YRaw, box.Omega.ZRaw, 0) * q;
            BigInteger preError = YawCeil(BigInteger.Abs(dq.XRaw) + BigInteger.Abs(dq.YRaw)
                + BigInteger.Abs(dq.ZRaw) + BigInteger.Abs(dq.WRaw), 2 * (BigInteger)S) + 2;
            if (preError > S / 8) return false;
            // Four-coordinate perturbation has norm <=2*preError. With ideal
            // norm >=S/2, normalized coordinate error <=8*preError. +16 covers
            // maximum rescaling, nearest root, division and time-zero norm8.
            BigInteger qError = 8 * preError + 16;
            BigInteger matrixError = YawCeil(8 * (BigInteger)S * qError + 4 * qError * qError, S) + 1;
            BigInteger extents = (BigInteger)boxLeaf.Dimensions.XRaw
                + boxLeaf.Dimensions.YRaw + boxLeaf.Dimensions.ZRaw;
            BigInteger vertexError = YawCeil(matrixError * extents, S) + 1;
            BigInteger sphereError = YawCeil(8 * (BigInteger)sphereLeaf.Dimensions.XRaw, S) + 1;
            var delta = sphere.Body.State.Position - box.Body.State.Position;
            var velocity = sphere.Body.State.Velocity - box.Body.State.Velocity;
            BigInteger comEnvelope = BigInteger.Abs(delta.XRaw) + BigInteger.Abs(delta.YRaw)
                + BigInteger.Abs(delta.ZRaw) + YawCeil((BigInteger)duration
                    * (BigInteger.Abs(velocity.XRaw) + BigInteger.Abs(velocity.YRaw)
                        + BigInteger.Abs(velocity.ZRaw)), S);
            BigInteger witnessEnvelope = comEnvelope + 3 + 3 * (extents + vertexError)
                + 3 * ((BigInteger)sphereLeaf.Dimensions.XRaw + sphereError);
            // Normalize a rounded ideal unit face: each coordinate differs by
            // <8raw. Bound its dot error over the entire relative witness span;
            // +16 is additional one-round dot/support/midpoint uncertainty.
            BigInteger dotGuard = YawCeil(8 * witnessEnvelope, S) + 16;
            // ||ideal unit face||1 <2; factor3 is deliberately conservative.
            BigInteger geometryError = 3 * vertexError + 3 * sphereError + 3 + dotGuard;
            // Exact separated-path policy reserves ALL raw uncertainty plus one
            // raw of positive gap. A numerical band certificate cannot skip a
            // separated pair's future physical impact.
            BigInteger budget = requireSeparation ? -geometryError - 1
                : ContactBandRaw - DistanceGuardRaw - geometryError;
            if (!requireSeparation && budget.Sign <= 0) return false;


            BigInteger l = 2 * (BigInteger)S;
            BigInteger[] x = [l * q.XRaw, (BigInteger)dq.XRaw * duration];
            BigInteger[] y = [l * q.YRaw, (BigInteger)dq.YRaw * duration];
            BigInteger[] z = [l * q.ZRaw, (BigInteger)dq.ZRaw * duration];
            BigInteger[] w = [l * q.WRaw, (BigInteger)dq.WRaw * duration];
            var xx = YawMultiply(x, x); var yy = YawMultiply(y, y);
            var zz = YawMultiply(z, z); var ww = YawMultiply(w, w);
            var denominator = YawAdd(YawAdd(xx, yy), YawAdd(zz, ww));
            var normProof = (BigInteger[])denominator.Clone();
            var minimumNorm = l * (S / 2);
            normProof[0] -= minimumNorm * minimumNorm;
            if (!YawBernsteinNonnegative(normProof)) return false;

            // Private, unaccepted error-bound diagnostic: keep the original
            // Motion polynomial and the mandatory norm >= S/2 proof above.
            // Prove a tighter ORIGINAL ideal norm on the entire interval first;
            // false keeps every old error bound below unchanged.
            var tightNormProof = (BigInteger[])denominator.Clone();
            BigInteger tightNorm = S - 16;
            BigInteger minimumTightNorm = l * tightNorm;
            tightNormProof[0] -= minimumTightNorm * minimumTightNorm;
            if (YawBernsteinNonnegative(tightNormProof))
            {
                // Motion.At rounds time/2 (<= 1/2 raw) then dq_i*timeHalf
                // (<= 1/2 raw), so each pre-normalized coordinate differs by
                // <= |dq_i|/(2*S) + 1/2 from q_i + dq_i*t/(2*S).
                BigInteger maximumDerivative = BigInteger.Max(
                    BigInteger.Max(BigInteger.Abs(dq.XRaw), BigInteger.Abs(dq.YRaw)),
                    BigInteger.Max(BigInteger.Abs(dq.ZRaw), BigInteger.Abs(dq.WRaw)));
                BigInteger coordinatePreError = YawCeil(maximumDerivative + S, 2 * (BigInteger)S);
                // The four-coordinate perturbation norm is <= 2*E. At ideal
                // norm >= R, normalization changes each coordinate by at most
                // 4*S*E/R. TryNormalize's max-rescale RNE changes direction by
                // <= 2 raw (scaled norm >= S); nearest-root and final RNE add
                // <= 1 raw. +4 is outward slack; max8 covers At(0)'s unmodified
                // input whose one-round squared norm is within 8 raw of S.
                BigInteger tightQuaternionError = BigInteger.Max(8,
                    YawCeil(4 * (BigInteger)S * coordinatePreError, tightNorm) + 4);
                if (tightQuaternionError < qError)
                {
                    qError = tightQuaternionError;
                    matrixError = YawCeil(8 * (BigInteger)S * qError + 4 * qError * qError, S) + 1;
                    vertexError = YawCeil(matrixError * extents, S) + 1;
                    witnessEnvelope = comEnvelope + 3 + 3 * (extents + vertexError)
                        + 3 * ((BigInteger)sphereLeaf.Dimensions.XRaw + sphereError);
                    dotGuard = YawCeil(8 * witnessEnvelope, S) + 16;
                    geometryError = 3 * vertexError + 3 * sphereError + 3 + dotGuard;
                    budget = requireSeparation ? -geometryError - 1
                        : ContactBandRaw - DistanceGuardRaw - geometryError;
                }
            }

            var xy = YawMultiply(x, y); var xz = YawMultiply(x, z); var xw = YawMultiply(x, w);
            var yz = YawMultiply(y, z); var yw = YawMultiply(y, w); var zw = YawMultiply(z, w);
            // Columns of the exact ideal unit-quaternion active rotation. Each
            // coefficient is an integer polynomial; denominator is common D.
            BigInteger[][] columns = [
                YawAdd(denominator, YawScale(YawAdd(yy, zz), -2)),
                YawScale(YawAdd(xy, zw), 2),
                YawScale(YawAdd(xz, YawScale(yw, -1)), 2),
                YawScale(YawAdd(xy, YawScale(zw, -1)), 2),
                YawAdd(denominator, YawScale(YawAdd(xx, zz), -2)),
                YawScale(YawAdd(yz, xw), 2),
                YawScale(YawAdd(xz, yw), 2),
                YawScale(YawAdd(yz, YawScale(xw, -1)), 2),
                YawAdd(denominator, YawScale(YawAdd(xx, yy), -2))
            ];
            BigInteger[][] relative = [
                [(BigInteger)S * delta.XRaw, (BigInteger)velocity.XRaw * duration],
                [(BigInteger)S * delta.YRaw, (BigInteger)velocity.YRaw * duration],
                [(BigInteger)S * delta.ZRaw, (BigInteger)velocity.ZRaw * duration]
            ];
            for (int face = 0; face < 6; face++)
            {
                int axis = face / 2, sign = (face & 1) == 0 ? -1 : 1;
                var numerator = YawScale(YawAdd(YawAdd(
                    YawMultiply(columns[axis * 3], relative[0]),
                    YawMultiply(columns[axis * 3 + 1], relative[1])),
                    YawMultiply(columns[axis * 3 + 2], relative[2])), sign);
                long extent = Component(boxLeaf.Dimensions, axis);
                // gap_raw = numerator/(S*D) - extent - sphereRadius.
                // Prove one fixed moving face for ALL u in [0,1]. A different
                // face cannot be substituted halfway, and no sample is taken.
                var gapProof = YawAdd(numerator, YawScale(denominator,
                    -(BigInteger)S * ((BigInteger)extent + sphereLeaf.Dimensions.XRaw - budget)));
                if (YawBernsteinNonnegative(gapProof)) return true;
            }
            return CertifiedControllerSphereBoxIntervals(a,b,la,lb,duration,initialDepth,requireSeparation);
        }
        catch (RigidBodyException) { return false; }
        catch (ArithmeticException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static bool ControllerBandCenteredPrimitive(Motion motion, Leaf leaf, RigidGeometryKind kind) =>
        (!motion.Body.IsStatic && !motion.Body.IsKinematic
            || motion.Body.CoupledControllerContext && motion.Body.IsKinematic && kind == RigidGeometryKind.Box) && motion.Leaves.Length == 1
        && leaf.Kind == kind && leaf.Id == 0 && leaf.LocalPosition == default
        && leaf.LocalOrientation == PhysicsQuaternion.Identity
        && (motion.Body.Geometry is null || motion.Body.Geometry.ShapeKind == kind);
}
