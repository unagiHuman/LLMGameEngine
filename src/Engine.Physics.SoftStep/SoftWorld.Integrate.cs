using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Engine.Physics.SoftStep;

// Integration of all bodies, written twice: one body at a time, and four bodies per
// Vector128 lane group. Both use the same operations in the same order, so they produce
// the same bits (checked by the determinism bench, spec/physics-softstep-numeric-v1.md).
// Static and sleeping bodies (scratch.Frozen) are skipped.
public sealed partial class SoftWorld
{
    // Bodies start..end-1 (a block). The vector path takes groups of four from start; the
    // scalar path the rest. Clamp counts and maxima go to worker w.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void IntegrateVelocities(SoftBodyColumns b, int start, int end, float h, int wk)
    {
        if (SimdMode == SoftSimdMode.Vector128) start = IntegrateVelocitiesVector(b, start, end, h, wk);
        IntegrateVelocitiesScalar(b, start, end, h, wk);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void IntegrateVelocitiesScalar(SoftBodyColumns b, int start, int n, float h, int wk)
    {
        var f = b.F;
        var sc = scratch;
        float gx = settings.Gravity.X, gy = settings.Gravity.Y, gz = settings.Gravity.Z;
        float maxL = settings.MaxLinearSpeed, maxA = settings.MaxAngularSpeed;
        float maxL2 = maxL * maxL, maxA2 = maxA * maxA;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        float[] fx = f[SoftBodyColumns.Fx], fy = f[SoftBodyColumns.Fy], fz = f[SoftBodyColumns.Fz];
        float[] tx = f[SoftBodyColumns.Tx], ty = f[SoftBodyColumns.Ty], tz = f[SoftBodyColumns.Tz];
        float[] im = f[SoftBodyColumns.InvMass];
        for (int i = start; i < n; i++)
        {
            if (sc.Frozen[i] != 0) continue;
            float m = im[i];
            float nvx = vx[i] + h * (gx + fx[i] * m);
            float nvy = vy[i] + h * (gy + fy[i] * m);
            float nvz = vz[i] + h * (gz + fz[i] * m);
            float nwx = wx[i] + h * (sc.I00[i] * tx[i] + sc.I01[i] * ty[i] + sc.I02[i] * tz[i]);
            float nwy = wy[i] + h * (sc.I01[i] * tx[i] + sc.I11[i] * ty[i] + sc.I12[i] * tz[i]);
            float nwz = wz[i] + h * (sc.I02[i] * tx[i] + sc.I12[i] * ty[i] + sc.I22[i] * tz[i]);
            float v2 = nvx * nvx + nvy * nvy + nvz * nvz;
            if (v2 > maxL2)
            {
                float s = maxL / SoftMath.Sqrt(v2);
                AddStat(wk, StatLinearClamps, 1);
                MaxFloatStat(wk, FloatMaxLinear, SoftMath.Sqrt(v2));
                nvx = nvx * s; nvy = nvy * s; nvz = nvz * s;
            }
            float w2 = nwx * nwx + nwy * nwy + nwz * nwz;
            if (w2 > maxA2)
            {
                float s = maxA / SoftMath.Sqrt(w2);
                AddStat(wk, StatAngularClamps, 1);
                MaxFloatStat(wk, FloatMaxAngular, SoftMath.Sqrt(w2));
                nwx = nwx * s; nwy = nwy * s; nwz = nwz * s;
            }
            vx[i] = nvx; vy[i] = nvy; vz[i] = nvz;
            wx[i] = nwx; wy[i] = nwy; wz[i] = nwz;
        }
    }

    // Returns the first body index left for the scalar tail.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int IntegrateVelocitiesVector(SoftBodyColumns b, int start, int n, float h, int wk)
    {
        var f = b.F;
        var sc = scratch;
        float maxL = settings.MaxLinearSpeed, maxA = settings.MaxAngularSpeed;
        var H = Vector128.Create(h);
        var Gx = Vector128.Create(settings.Gravity.X);
        var Gy = Vector128.Create(settings.Gravity.Y);
        var Gz = Vector128.Create(settings.Gravity.Z);
        var MaxL = Vector128.Create(maxL);
        var MaxA = Vector128.Create(maxA);
        var MaxL2 = Vector128.Create(maxL * maxL);
        var MaxA2 = Vector128.Create(maxA * maxA);
        var One = Vector128.Create(1f);
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        float[] fx = f[SoftBodyColumns.Fx], fy = f[SoftBodyColumns.Fy], fz = f[SoftBodyColumns.Fz];
        float[] tx = f[SoftBodyColumns.Tx], ty = f[SoftBodyColumns.Ty], tz = f[SoftBodyColumns.Tz];
        float[] im = f[SoftBodyColumns.InvMass];
        int i = start;
        for (; i + 4 <= n; i += 4)
        {
            var dyn = DynamicMask(sc.Frozen, i);
            if (dyn == Vector128<float>.Zero) continue;
            var m = L(im, i);
            var Tx = L(tx, i); var Ty = L(ty, i); var Tz = L(tz, i);
            var nvx = L(vx, i) + H * (Gx + L(fx, i) * m);
            var nvy = L(vy, i) + H * (Gy + L(fy, i) * m);
            var nvz = L(vz, i) + H * (Gz + L(fz, i) * m);
            var nwx = L(wx, i) + H * (L(sc.I00, i) * Tx + L(sc.I01, i) * Ty + L(sc.I02, i) * Tz);
            var nwy = L(wy, i) + H * (L(sc.I01, i) * Tx + L(sc.I11, i) * Ty + L(sc.I12, i) * Tz);
            var nwz = L(wz, i) + H * (L(sc.I02, i) * Tx + L(sc.I12, i) * Ty + L(sc.I22, i) * Tz);
            var v2 = nvx * nvx + nvy * nvy + nvz * nvz;
            var overL = Vector128.GreaterThan(v2, MaxL2) & dyn;
            if (overL != Vector128<float>.Zero)
            {
                var root = SoftMath.Sqrt(v2);
                var s = Vector128.ConditionalSelect(overL, MaxL / root, One);
                nvx = nvx * s; nvy = nvy * s; nvz = nvz * s;
                for (int lane = 0; lane < 4; lane++)
                    if (overL.AsInt32().GetElement(lane) != 0) { AddStat(wk, StatLinearClamps, 1); MaxFloatStat(wk, FloatMaxLinear, root.GetElement(lane)); }
            }
            var w2 = nwx * nwx + nwy * nwy + nwz * nwz;
            var overA = Vector128.GreaterThan(w2, MaxA2) & dyn;
            if (overA != Vector128<float>.Zero)
            {
                var root = SoftMath.Sqrt(w2);
                var s = Vector128.ConditionalSelect(overA, MaxA / root, One);
                nwx = nwx * s; nwy = nwy * s; nwz = nwz * s;
                for (int lane = 0; lane < 4; lane++)
                    if (overA.AsInt32().GetElement(lane) != 0) { AddStat(wk, StatAngularClamps, 1); MaxFloatStat(wk, FloatMaxAngular, root.GetElement(lane)); }
            }
            S(vx, i, dyn, nvx); S(vy, i, dyn, nvy); S(vz, i, dyn, nvz);
            S(wx, i, dyn, nwx); S(wy, i, dyn, nwy); S(wz, i, dyn, nwz);
        }
        return i;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void IntegratePositions(SoftBodyColumns b, int start, int end, float h, int wk)
    {
        if (SimdMode == SoftSimdMode.Vector128) start = IntegratePositionsVector(b, start, end, h, wk);
        IntegratePositionsScalar(b, start, end, h, wk);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void IntegratePositionsScalar(SoftBodyColumns b, int start, int n, float h, int wk)
    {
        var f = b.F;
        var sc = scratch;
        float hw = 0.5f * h, bound = settings.WorldHalfExtent;
        float[] px = f[SoftBodyColumns.Px], py = f[SoftBodyColumns.Py], pz = f[SoftBodyColumns.Pz];
        float[] qx = f[SoftBodyColumns.Qx], qy = f[SoftBodyColumns.Qy], qz = f[SoftBodyColumns.Qz], qw = f[SoftBodyColumns.Qw];
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        for (int i = start; i < n; i++)
        {
            if (sc.Frozen[i] != 0 && sc.Kin[i] == 0) continue;
            float mx = h * vx[i], my = h * vy[i], mz = h * vz[i];
            float npx = px[i] + mx, npy = py[i] + my, npz = pz[i] + mz;
            sc.Dx[i] = sc.Dx[i] + mx; sc.Dy[i] = sc.Dy[i] + my; sc.Dz[i] = sc.Dz[i] + mz;
            float ax = wx[i], ay = wy[i], az = wz[i];
            float x = qx[i], y = qy[i], z = qz[i], w = qw[i];
            float nx = x + hw * (ax * w + ay * z - az * y);
            float ny = y + hw * (ay * w + az * x - ax * z);
            float nz = z + hw * (az * w + ax * y - ay * x);
            float nw = w + hw * (-ax * x - ay * y - az * z);
            float inv = 1f / SoftMath.Sqrt(nx * nx + ny * ny + nz * nz + nw * nw);
            nx = nx * inv; ny = ny * inv; nz = nz * inv; nw = nw * inv;
            if (SoftMath.Abs(npx) > bound) { npx = SoftMath.Min(SoftMath.Max(npx, -bound), bound); vx[i] = 0f; AddStat(wk, StatPositionClamps, 1); }
            if (SoftMath.Abs(npy) > bound) { npy = SoftMath.Min(SoftMath.Max(npy, -bound), bound); vy[i] = 0f; AddStat(wk, StatPositionClamps, 1); }
            if (SoftMath.Abs(npz) > bound) { npz = SoftMath.Min(SoftMath.Max(npz, -bound), bound); vz[i] = 0f; AddStat(wk, StatPositionClamps, 1); }
            px[i] = npx; py[i] = npy; pz[i] = npz;
            qx[i] = nx; qy[i] = ny; qz[i] = nz; qw[i] = nw;
            float x2 = nx + nx, y2 = ny + ny, z2 = nz + nz;
            float xx = nx * x2, yy = ny * y2, zz = nz * z2;
            float xy = nx * y2, xz = nx * z2, yz = ny * z2;
            float wxx = nw * x2, wyy = nw * y2, wzz = nw * z2;
            sc.R00[i] = 1f - (yy + zz); sc.R01[i] = xy - wzz; sc.R02[i] = xz + wyy;
            sc.R10[i] = xy + wzz; sc.R11[i] = 1f - (xx + zz); sc.R12[i] = yz - wxx;
            sc.R20[i] = xz - wyy; sc.R21[i] = yz + wxx; sc.R22[i] = 1f - (xx + yy);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int IntegratePositionsVector(SoftBodyColumns b, int start, int n, float h, int wk)
    {
        var f = b.F;
        var sc = scratch;
        var H = Vector128.Create(h);
        var Hw = Vector128.Create(0.5f * h);
        var Bound = Vector128.Create(settings.WorldHalfExtent);
        var NegBound = Vector128.Create(-settings.WorldHalfExtent);
        var One = Vector128.Create(1f);
        float[] px = f[SoftBodyColumns.Px], py = f[SoftBodyColumns.Py], pz = f[SoftBodyColumns.Pz];
        float[] qx = f[SoftBodyColumns.Qx], qy = f[SoftBodyColumns.Qy], qz = f[SoftBodyColumns.Qz], qw = f[SoftBodyColumns.Qw];
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        int i = start;
        for (; i + 4 <= n; i += 4)
        {
            var dyn = MoveMask(sc.Frozen, sc.Kin, i);
            if (dyn == Vector128<float>.Zero) continue;
            var Vx = L(vx, i); var Vy = L(vy, i); var Vz = L(vz, i);
            var mx = H * Vx; var my = H * Vy; var mz = H * Vz;
            var npx = L(px, i) + mx; var npy = L(py, i) + my; var npz = L(pz, i) + mz;
            S(sc.Dx, i, dyn, L(sc.Dx, i) + mx); S(sc.Dy, i, dyn, L(sc.Dy, i) + my); S(sc.Dz, i, dyn, L(sc.Dz, i) + mz);
            var ax = L(wx, i); var ay = L(wy, i); var az = L(wz, i);
            var x = L(qx, i); var y = L(qy, i); var z = L(qz, i); var w = L(qw, i);
            var nx = x + Hw * (ax * w + ay * z - az * y);
            var ny = y + Hw * (ay * w + az * x - ax * z);
            var nz = z + Hw * (az * w + ax * y - ay * x);
            var nw = w + Hw * (-ax * x - ay * y - az * z);
            var inv = One / SoftMath.Sqrt(nx * nx + ny * ny + nz * nz + nw * nw);
            nx = nx * inv; ny = ny * inv; nz = nz * inv; nw = nw * inv;
            var outX = Vector128.GreaterThan(Vector128.Abs(npx), Bound) & dyn;
            var outY = Vector128.GreaterThan(Vector128.Abs(npy), Bound) & dyn;
            var outZ = Vector128.GreaterThan(Vector128.Abs(npz), Bound) & dyn;
            if ((outX | outY | outZ) != Vector128<float>.Zero)
            {
                npx = Vector128.ConditionalSelect(outX, SoftMath.Min(Max(npx, NegBound), Bound), npx);
                npy = Vector128.ConditionalSelect(outY, SoftMath.Min(Max(npy, NegBound), Bound), npy);
                npz = Vector128.ConditionalSelect(outZ, SoftMath.Min(Max(npz, NegBound), Bound), npz);
                S(vx, i, outX, Vector128<float>.Zero); S(vy, i, outY, Vector128<float>.Zero); S(vz, i, outZ, Vector128<float>.Zero);
                for (int lane = 0; lane < 4; lane++)
                    AddStat(wk, StatPositionClamps, (outX.AsInt32().GetElement(lane) != 0 ? 1 : 0) + (outY.AsInt32().GetElement(lane) != 0 ? 1 : 0) + (outZ.AsInt32().GetElement(lane) != 0 ? 1 : 0));
            }
            S(px, i, dyn, npx); S(py, i, dyn, npy); S(pz, i, dyn, npz);
            S(qx, i, dyn, nx); S(qy, i, dyn, ny); S(qz, i, dyn, nz); S(qw, i, dyn, nw);
            var x2 = nx + nx; var y2 = ny + ny; var z2 = nz + nz;
            var xx = nx * x2; var yy = ny * y2; var zz = nz * z2;
            var xy = nx * y2; var xz = nx * z2; var yz = ny * z2;
            var wxx = nw * x2; var wyy = nw * y2; var wzz = nw * z2;
            S(sc.R00, i, dyn, One - (yy + zz)); S(sc.R01, i, dyn, xy - wzz); S(sc.R02, i, dyn, xz + wyy);
            S(sc.R10, i, dyn, xy + wzz); S(sc.R11, i, dyn, One - (xx + zz)); S(sc.R12, i, dyn, yz - wxx);
            S(sc.R20, i, dyn, xz - wyy); S(sc.R21, i, dyn, yz + wxx); S(sc.R22, i, dyn, One - (xx + yy));
        }
        return i;
    }

    private static Vector128<float> Max(Vector128<float> a, Vector128<float> b) => Vector128.ConditionalSelect(Vector128.GreaterThan(a, b), a, b);

    private static Vector128<float> L(float[] a, int i) => Vector128.LoadUnsafe(ref a[i]);

    // Stores the lanes of v where mask is set; other lanes keep their bits.
    private static void S(float[] a, int i, Vector128<float> mask, Vector128<float> v) =>
        Vector128.ConditionalSelect(mask, v, Vector128.LoadUnsafe(ref a[i])).StoreUnsafe(ref a[i]);

    // Bodies whose pose is integrated: awake dynamic ones and moving kinematic ones (J24).
    private static Vector128<float> MoveMask(byte[] frozen, byte[] kin, int i) =>
        Vector128.Equals(Vector128.Create(frozen[i] & (kin[i] ^ 1), frozen[i + 1] & (kin[i + 1] ^ 1), frozen[i + 2] & (kin[i + 2] ^ 1),
            frozen[i + 3] & (kin[i + 3] ^ 1)), Vector128<int>.Zero).AsSingle();

    private static Vector128<float> DynamicMask(byte[] isStatic, int i) =>
        Vector128.Equals(Vector128.Create((int)isStatic[i], isStatic[i + 1], isStatic[i + 2], isStatic[i + 3]), Vector128<int>.Zero).AsSingle();
}
