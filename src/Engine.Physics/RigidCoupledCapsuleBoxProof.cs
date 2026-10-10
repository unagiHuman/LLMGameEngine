using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // This whole-Tick certificate encloses every allowed subdivision of the
    // prescribed kinematic Euler drift. No endpoint or sampled chord replaces it.
    internal static bool CoupledPrescribedCapsuleBoxClear(ContactBody capsule, ContactBody box, long duration)
    {
        if (!capsule.IsKinematic || !box.IsKinematic || !capsule.CoupledControllerContext || !box.CoupledControllerContext
            || duration <= 0 || duration > S / 64) return false;
        return CoupledCapsuleBoxCertificate(new Motion(box), new Motion(capsule), duration, true, true);
    }

    private static bool TryCoupledCapsuleBoxRecovery(Motion a, Motion b, Leaf la, Leaf lb, long duration,
        bool started, Func<long, long, Distance> sample, Func<long> initialDepth, out ShapeSweepHit? continuation)
    {
        continuation = null;
        if (!a.Body.CoupledControllerContext || !b.Body.CoupledControllerContext || duration <= 0 || duration > H
            || initialDepth() > ContactBandRaw - DistanceGuardRaw) return false;
        Motion box, capsule;
        if (la.Kind == RigidGeometryKind.Box && lb.Kind == RigidGeometryKind.Capsule) { box = a; capsule = b; }
        else if (lb.Kind == RigidGeometryKind.Box && la.Kind == RigidGeometryKind.Capsule) { box = b; capsule = a; }
        else return false;
        if (CoupledCapsuleBoxCertificate(box, capsule, duration, true, false)) return true;
        var initial = sample(0, duration);
        if ((initial.Inside || initial.Upper <= ContactBandRaw)
            && CoupledCapsuleBoxCertificate(box, capsule, duration, false, false)) return true;
        long lower = 0, upper = duration;
        for (int i = 0; i < MaximumBisectionIterations && upper - lower > 1; i++)
        {
            long time = lower + (upper - lower) / 2;
            if (!CoupledCapsuleBoxCertificate(box, capsule, time, false, false)) { upper = time; continue; }
            lower = time; long fraction = Fraction(time, duration);
            if (fraction <= 0 || (Fix64.FromRaw(duration) * Fix64.FromRaw(fraction)).Raw != time) continue;
            var distance = sample(time, duration - time);
            if (!distance.Inside && distance.Upper > ContactBandRaw) continue;
            // Only the finite manifold at the ORIGINAL motion's pose owns a
            // closing witness. The new Motion here is not an interval proof.
            var closing = InitialFaceImpact(new Motion(a.At(time)), new Motion(b.At(time)), la, lb, null, started, true);
            if (closing is not {} hit) continue;
            continuation = hit with { FractionRaw = fraction, LowerFractionRaw = fraction }; return true;
        }
        return false;
    }

    private static bool CoupledCapsuleBoxCertificate(Motion box, Motion capsule, long duration, bool separated, bool splitGuard)
    {
        if (box.Leaves.Length != 1 || capsule.Leaves.Length != 1 || box.Leaves[0].Kind != RigidGeometryKind.Box
            || capsule.Leaves[0].Kind != RigidGeometryKind.Capsule || box.Leaves[0].Id != 0 || capsule.Leaves[0].Id != 0
            || box.Leaves[0].LocalPosition != default || capsule.Leaves[0].LocalPosition != default
            || box.Leaves[0].LocalOrientation != PhysicsQuaternion.Identity || capsule.Leaves[0].LocalOrientation != PhysicsQuaternion.Identity
            || capsule.Body.State.Orientation != PhysicsQuaternion.Identity || capsule.Omega != default) return false;
        try
        {
            var q = box.Body.State.Orientation; if (Int128.Abs((Int128)Norm(q) - S) > 8) return false;
            var omega = box.Omega;
            var dq = new PhysicsQuaternion(omega.XRaw, omega.YRaw, omega.ZRaw, 0) * q;
            BigInteger l = 2 * (BigInteger)S;
            BigInteger[] x = [l * q.XRaw, (BigInteger)dq.XRaw * duration], y = [l * q.YRaw, (BigInteger)dq.YRaw * duration];
            BigInteger[] z = [l * q.ZRaw, (BigInteger)dq.ZRaw * duration], w = [l * q.WRaw, (BigInteger)dq.WRaw * duration];
            var xx = YawMultiply(x, x); var yy = YawMultiply(y, y); var zz = YawMultiply(z, z); var ww = YawMultiply(w, w);
            var denominator = YawAdd(YawAdd(xx, yy), YawAdd(zz, ww));
            var normProof = (BigInteger[])denominator.Clone(); normProof[0] -= l * l * (S - 16) * (S - 16);
            if (!YawBernsteinNonnegative(normProof)) return false;
            BigInteger maximumDerivative = BigInteger.Max(BigInteger.Max(BigInteger.Abs(dq.XRaw), BigInteger.Abs(dq.YRaw)),
                BigInteger.Max(BigInteger.Abs(dq.ZRaw), BigInteger.Abs(dq.WRaw)));
            BigInteger preError = YawCeil(maximumDerivative + S, 2 * (BigInteger)S);
            BigInteger qError = BigInteger.Max(8, YawCeil(4 * (BigInteger)S * preError, S - 16) + 4);
            if (splitGuard)
            {
                // Four substeps, each with at most eight certified impacts:
                // <=36 positive Euler drifts. The exact constant-axis Euler
                // maps are scaled orthogonal and do not amplify direction
                // error in L2. 128raw/coordinate/drift bounds Hamilton/time/
                // normalize rounding, hence 256raw is the four-coordinate L2
                // bound. atan(x)>=x-x^3/3 bounds the angle difference between
                // any subdivision and this original one-segment Euler curve.
                BigInteger speed = RigidShapeGeometry.LengthCeiling(omega);
                BigInteger angleError = YawCeil(BigInteger.Pow(speed, 3) * BigInteger.Pow(duration, 3), 12 * BigInteger.Pow(S, 5));
                qError += 36 * 256 + angleError;
            }
            BigInteger matrixError = YawCeil(8 * (BigInteger)S * qError + 4 * qError * qError, S) + 1;
            var dims = box.Leaves[0].Dimensions; var cap = capsule.Leaves[0].Dimensions;
            BigInteger extents = (BigInteger)dims.XRaw + dims.YRaw + dims.ZRaw;
            BigInteger vertexError = YawCeil(matrixError * extents, S) + 1;
            BigInteger sphereError = YawCeil(8 * (BigInteger)cap.XRaw, S) + 1;
            var delta = capsule.Body.State.Position - box.Body.State.Position;
            var velocity = capsule.Body.State.Velocity - box.Body.State.Velocity;
            BigInteger comEnvelope = BigInteger.Abs(delta.XRaw) + BigInteger.Abs(delta.YRaw) + BigInteger.Abs(delta.ZRaw) + cap.YRaw
                + YawCeil((BigInteger)duration * (BigInteger.Abs(velocity.XRaw) + BigInteger.Abs(velocity.YRaw) + BigInteger.Abs(velocity.ZRaw)), S);
            BigInteger witness = comEnvelope + 3 + 3 * (extents + vertexError) + 3 * ((BigInteger)cap.XRaw + sphereError);
            BigInteger geometryError = 3 * vertexError + 3 * sphereError + 3 + YawCeil(8 * witness, S) + 16;
            BigInteger budget = separated ? -geometryError - 1 : ContactBandRaw - DistanceGuardRaw - geometryError;
            if (!separated && budget.Sign <= 0) return false;
            var xy = YawMultiply(x, y); var xz = YawMultiply(x, z); var xw = YawMultiply(x, w);
            var yz = YawMultiply(y, z); var yw = YawMultiply(y, w); var zw = YawMultiply(z, w);
            BigInteger[][] columns = [
                YawAdd(denominator, YawScale(YawAdd(yy, zz), -2)), YawScale(YawAdd(xy, zw), 2), YawScale(YawAdd(xz, YawScale(yw, -1)), 2),
                YawScale(YawAdd(xy, YawScale(zw, -1)), 2), YawAdd(denominator, YawScale(YawAdd(xx, zz), -2)), YawScale(YawAdd(yz, xw), 2),
                YawScale(YawAdd(xz, yw), 2), YawScale(YawAdd(yz, YawScale(xw, -1)), 2), YawAdd(denominator, YawScale(YawAdd(xx, yy), -2)) ];
            BigInteger[][] relative = [[(BigInteger)S * delta.XRaw, (BigInteger)velocity.XRaw * duration],
                [(BigInteger)S * delta.YRaw, (BigInteger)velocity.YRaw * duration], [(BigInteger)S * delta.ZRaw, (BigInteger)velocity.ZRaw * duration]];
            for (int face = 0; face < 6; face++)
            {
                int axis = face / 2, sign = (face & 1) == 0 ? -1 : 1;
                var normalY = YawScale(columns[axis * 3 + 1], sign);
                int endpoint = YawBernsteinNonnegative(normalY) ? -1
                    : YawBernsteinNonnegative(YawScale(normalY, -1)) ? 1 : 0;
                if (endpoint == 0) continue;
                var shiftedY = (BigInteger[])relative[1].Clone(); shiftedY[0] += (BigInteger)S * endpoint * cap.YRaw;
                var numerator = YawScale(YawAdd(YawAdd(YawMultiply(columns[axis * 3], relative[0]),
                    YawMultiply(columns[axis * 3 + 1], shiftedY)), YawMultiply(columns[axis * 3 + 2], relative[2])), sign);
                var gap = YawAdd(numerator, YawScale(denominator, -(BigInteger)S * ((BigInteger)Component(dims, axis) + cap.XRaw - budget)));
                if (YawBernsteinNonnegative(gap)) return true;
            }
            return false;
        }
        catch (RigidBodyException) { return false; }
        catch (ArithmeticException) { return false; }
        catch (ArgumentException) { return false; }
    }
}
