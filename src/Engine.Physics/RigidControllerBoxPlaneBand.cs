using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Private trial: all eight Box vertices stay above the existing numerical
    // band during the ORIGINAL normalized Euler trajectory, including RNE.
    private static bool CertifiedControllerBoxPlaneBand(Motion box, Leaf leaf, RigidPlane plane,
        long duration, long initialDepth)
    {
        if (duration <= 0 || duration > H || plane.Normal != PhysicsVector3.UnitY
            || initialDepth < 0 || initialDepth > ContactBandRaw - DistanceGuardRaw
            || !ControllerBandCenteredPrimitive(box, leaf, RigidGeometryKind.Box)) return false;
        try
        {
            var q = box.Body.State.Orientation;
            if (Int128.Abs((Int128)Norm(q) - S) > 8) return false;
            var dq = new PhysicsQuaternion(box.Omega.XRaw, box.Omega.YRaw, box.Omega.ZRaw, 0) * q;
            BigInteger preError = YawCeil(BigInteger.Abs(dq.XRaw) + BigInteger.Abs(dq.YRaw)
                + BigInteger.Abs(dq.ZRaw) + BigInteger.Abs(dq.WRaw), 2 * (BigInteger)S) + 2;
            if (preError > S / 8) return false;
            BigInteger qError = 8 * preError + 16;
            BigInteger matrixError = YawCeil(8 * (BigInteger)S * qError + 4 * qError * qError, S) + 1;
            BigInteger extents = (BigInteger)leaf.Dimensions.XRaw + leaf.Dimensions.YRaw + leaf.Dimensions.ZRaw;
            BigInteger vertexError = YawCeil(matrixError * extents, S) + 1;
            // One COM-coordinate RNE and an extra conservative sixteen raw for
            // support/contact calculations. UnitY dot and offset are exact.
            BigInteger budget = ContactBandRaw - DistanceGuardRaw - vertexError - 1 - 16;
            if (budget.Sign <= 0) return false;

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
            // Row 2 of ToMatrix3, as exact unit quaternion numerator / D.
            var rowX = YawScale(YawAdd(YawMultiply(x, y), YawMultiply(z, w)), 2);
            var rowY = YawAdd(denominator, YawScale(YawAdd(xx, zz), -2));
            var rowZ = YawScale(YawAdd(YawMultiply(y, z), YawScale(YawMultiply(x, w), -1)), 2);
            BigInteger[] com = [(BigInteger)S * ((BigInteger)box.Body.State.Position.YRaw - plane.OffsetRaw),
                (BigInteger)box.Body.State.Velocity.YRaw * duration];
            var comNumerator = YawMultiply(denominator, com);
            for (int corner = 0; corner < 8; corner++)
            {
                long ex = (corner & 1) == 0 ? -leaf.Dimensions.XRaw : leaf.Dimensions.XRaw;
                long ey = (corner & 2) == 0 ? -leaf.Dimensions.YRaw : leaf.Dimensions.YRaw;
                long ez = (corner & 4) == 0 ? -leaf.Dimensions.ZRaw : leaf.Dimensions.ZRaw;
                var rotated = YawAdd(YawAdd(YawScale(rowX, ex), YawScale(rowY, ey)), YawScale(rowZ, ez));
                var gapProof = YawAdd(YawAdd(comNumerator, YawScale(rotated, S)),
                    YawScale(denominator, budget * S));
                if (!YawBernsteinNonnegative(gapProof)) return false;
            }
            return true;
        }
        catch (RigidBodyException) { return false; }
        catch (ArithmeticException) { return false; }
        catch (ArgumentException) { return false; }
    }
}
