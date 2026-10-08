using System.Numerics;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Private mathematical trial only. Direction-time poses propose a fixed
    // outside-axis mask; acceptance proves that SAME mask over the full original
    // normalized-Euler interval. No pose sample proves safety or a first TOI.
    private static bool CertifiedControllerSphereBoxDistanceSquared(Motion a, Motion? b,
        Leaf la, Leaf lb, long duration, long initialDepth, bool requireSeparation, long directionTime)
    {
        if (b is null || duration <= 0 || duration > H || directionTime < 0 || directionTime > duration
            || initialDepth < 0 || initialDepth > ContactBandRaw - DistanceGuardRaw) return false;
        Motion box, sphere; Leaf boxLeaf, sphereLeaf;
        if (la.Kind == RigidGeometryKind.Box && lb.Kind == RigidGeometryKind.Sphere)
        { box = a; boxLeaf = la; sphere = b; sphereLeaf = lb; }
        else if (lb.Kind == RigidGeometryKind.Box && la.Kind == RigidGeometryKind.Sphere)
        { box = b; boxLeaf = lb; sphere = a; sphereLeaf = la; }
        else return false;
        if (!ControllerBandCenteredPrimitive(box, boxLeaf, RigidGeometryKind.Box)
            || !ControllerBandCenteredPrimitive(sphere, sphereLeaf, RigidGeometryKind.Sphere)) return false;
        try
        {
            var proposedBox = box.At(directionTime).State;
            var proposedSphere = sphere.At(directionTime).State;
            var local = proposedBox.Orientation.ToMatrix3().Transpose()
                .Transform(proposedSphere.Position - proposedBox.Position);
            var dimensions = boxLeaf.Dimensions;
            // Rounded local coordinates select candidates only. Their signs
            // are independently proved against the exact ideal rotation below.
            int[] signs = new int[3]; int selected = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                long coordinate = Component(local, axis), extent = Component(dimensions, axis);
                signs[axis] = coordinate > extent ? 1 : coordinate < -extent ? -1 : 0;
                if (signs[axis] != 0) selected++;
            }
            if (selected == 0) return false;

            var q = box.Body.State.Orientation;
            if (Int128.Abs((Int128)Norm(q) - S) > 8) return false;
            // The rounded Hamilton derivative is exactly Motion.At's input.
            var dq = new PhysicsQuaternion(box.Omega.XRaw, box.Omega.YRaw, box.Omega.ZRaw, 0) * q;
            BigInteger preError = YawCeil(BigInteger.Abs(dq.XRaw) + BigInteger.Abs(dq.YRaw)
                + BigInteger.Abs(dq.ZRaw) + BigInteger.Abs(dq.WRaw), 2 * (BigInteger)S) + 2;
            if (preError > S / 8) return false;
            BigInteger qError = 8 * preError + 16;
            BigInteger matrixError = YawCeil(8 * (BigInteger)S * qError + 4 * qError * qError, S) + 1;
            BigInteger extents = (BigInteger)dimensions.XRaw + dimensions.YRaw + dimensions.ZRaw;
            BigInteger vertexError = YawCeil(matrixError * extents, S) + 1;
            BigInteger sphereError = YawCeil(8 * (BigInteger)sphereLeaf.Dimensions.XRaw, S) + 1;
            // A componentwise vertex error has Euclidean norm <2*error.
            // Relative COM integration RNE has norm <2raw; the extra 2 inside
            // the factor and +16 conservatively preserve numerical uncertainty.
            BigInteger threshold = (BigInteger)sphereLeaf.Dimensions.XRaw
                + 2 * (vertexError + 2 + sphereError) + 16
                + (requireSeparation ? 1 : -(ContactBandRaw - DistanceGuardRaw));
            // Squaring a nonpositive threshold would not imply the intended
            // distance bound. Fail closed instead of changing the band budget.
            if (threshold.Sign <= 0) return false;

            BigInteger l = 2 * (BigInteger)S;
            BigInteger[] x = [l * q.XRaw, (BigInteger)dq.XRaw * duration];
            BigInteger[] y = [l * q.YRaw, (BigInteger)dq.YRaw * duration];
            BigInteger[] z = [l * q.ZRaw, (BigInteger)dq.ZRaw * duration];
            BigInteger[] w = [l * q.WRaw, (BigInteger)dq.WRaw * duration];
            var xx = YawMultiply(x, x); var yy = YawMultiply(y, y);
            var zz = YawMultiply(z, z); var ww = YawMultiply(w, w);
            var denominator = YawAdd(YawAdd(xx, yy), YawAdd(zz, ww));
            var normProof = (BigInteger[])denominator.Clone();
            BigInteger minimumNorm = l * (S / 2);
            normProof[0] -= minimumNorm * minimumNorm;
            if (!YawBernsteinNonnegative(normProof)) return false;
            var xy = YawMultiply(x, y); var xz = YawMultiply(x, z); var xw = YawMultiply(x, w);
            var yz = YawMultiply(y, z); var yw = YawMultiply(y, w); var zw = YawMultiply(z, w);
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
            var delta = sphere.Body.State.Position - box.Body.State.Position;
            var velocity = sphere.Body.State.Velocity - box.Body.State.Velocity;
            BigInteger[][] relative = [
                [(BigInteger)S * delta.XRaw, (BigInteger)velocity.XRaw * duration],
                [(BigInteger)S * delta.YRaw, (BigInteger)velocity.YRaw * duration],
                [(BigInteger)S * delta.ZRaw, (BigInteger)velocity.ZRaw * duration]
            ];
            BigInteger[] squaredNumerator = [0];
            for (int axis = 0; axis < 3; axis++)
            {
                if (signs[axis] == 0) continue;
                var projection = YawAdd(YawAdd(YawMultiply(columns[axis * 3], relative[0]),
                    YawMultiply(columns[axis * 3 + 1], relative[1])),
                    YawMultiply(columns[axis * 3 + 2], relative[2]));
                var excess = YawAdd(YawScale(projection, signs[axis]),
                    YawScale(denominator, -(BigInteger)Component(dimensions, axis) * S));
                // N_i/(S*D) is this signed local coordinate minus its extent.
                // Each selected excess must stay nonnegative for EVERY u.
                if (!CertifiedControllerPolynomialNonnegative(excess)) return false;
                squaredNumerator = YawAdd(squaredNumerator, YawMultiply(excess, excess));
            }
            // Ideal rotation is orthogonal: point-to-Box distance squared is
            // at least the selected excess sum, even if other axes are omitted.
            // All coefficients are exact integers; this polynomial has degree6.
            var distanceProof = YawAdd(squaredNumerator,
                YawScale(YawMultiply(denominator, denominator), -threshold * threshold * S * S));
            return CertifiedControllerPolynomialNonnegative(distanceProof);
        }
        catch (RigidBodyException) { return false; }
        catch (ArithmeticException) { return false; }
        catch (ArgumentException) { return false; }
    }
}
