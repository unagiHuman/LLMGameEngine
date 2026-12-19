namespace Engine.Physics.SoftStep;

public sealed partial class SoftWorld
{
    // ------------------------------------------------------------------ contact solver

    private void WarmStart(SoftBodyColumns b)
    {
        var f = b.F;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        float[] im = f[SoftBodyColumns.InvMass];
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref SoftSolverManifold m = ref manifolds[mi];
            int a = m.A, bb = m.B;
            if (m.Rolling > 0f)
            {
                var sc = scratch;
                float lx = m.T1x * m.RollImpulse1 + m.T2x * m.RollImpulse2;
                float ly = m.T1y * m.RollImpulse1 + m.T2y * m.RollImpulse2;
                float lz = m.T1z * m.RollImpulse1 + m.T2z * m.RollImpulse2;
                wx[a] = wx[a] - (sc.I00[a] * lx + sc.I01[a] * ly + sc.I02[a] * lz);
                wy[a] = wy[a] - (sc.I01[a] * lx + sc.I11[a] * ly + sc.I12[a] * lz);
                wz[a] = wz[a] - (sc.I02[a] * lx + sc.I12[a] * ly + sc.I22[a] * lz);
                wx[bb] = wx[bb] + (sc.I00[bb] * lx + sc.I01[bb] * ly + sc.I02[bb] * lz);
                wy[bb] = wy[bb] + (sc.I01[bb] * lx + sc.I11[bb] * ly + sc.I12[bb] * lz);
                wz[bb] = wz[bb] + (sc.I02[bb] * lx + sc.I12[bb] * ly + sc.I22[bb] * lz);
            }
            for (int k = m.First, end = m.First + m.Count; k < end; k++)
            {
                ref SoftSolverPoint p = ref points[k];
                float px = m.Nx * p.NormalImpulse + m.T1x * p.TangentImpulse1 + m.T2x * p.TangentImpulse2;
                float py = m.Ny * p.NormalImpulse + m.T1y * p.TangentImpulse1 + m.T2y * p.TangentImpulse2;
                float pz = m.Nz * p.NormalImpulse + m.T1z * p.TangentImpulse1 + m.T2z * p.TangentImpulse2;
                ApplyPair(vx, vy, vz, wx, wy, wz, im, a, bb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, px, py, pz);
            }
        }
    }

    // Applies -P at A and +P at B (linear and angular through the world inverse inertia).
    private void ApplyPair(float[] vx, float[] vy, float[] vz, float[] wx, float[] wy, float[] wz, float[] im, int a, int b,
        float rax, float ray, float raz, float rbx, float rby, float rbz, float px, float py, float pz)
    {
        var sc = scratch;
        float ima = im[a], imb = im[b];
        vx[a] = vx[a] - px * ima; vy[a] = vy[a] - py * ima; vz[a] = vz[a] - pz * ima;
        vx[b] = vx[b] + px * imb; vy[b] = vy[b] + py * imb; vz[b] = vz[b] + pz * imb;
        float cax = ray * pz - raz * py, cay = raz * px - rax * pz, caz = rax * py - ray * px;
        float cbx = rby * pz - rbz * py, cby = rbz * px - rbx * pz, cbz = rbx * py - rby * px;
        wx[a] = wx[a] - (sc.I00[a] * cax + sc.I01[a] * cay + sc.I02[a] * caz);
        wy[a] = wy[a] - (sc.I01[a] * cax + sc.I11[a] * cay + sc.I12[a] * caz);
        wz[a] = wz[a] - (sc.I02[a] * cax + sc.I12[a] * cay + sc.I22[a] * caz);
        wx[b] = wx[b] + (sc.I00[b] * cbx + sc.I01[b] * cby + sc.I02[b] * cbz);
        wy[b] = wy[b] + (sc.I01[b] * cbx + sc.I11[b] * cby + sc.I12[b] * cbz);
        wz[b] = wz[b] + (sc.I02[b] * cbx + sc.I12[b] * cby + sc.I22[b] * cbz);
    }

    // Current separation from the delta position and current rotation of both bodies.
    // Reference 0: fixed world normal with the start-of-tick offset. Reference 1 or 2:
    // the normal turns with that body (a spinning face keeps its constraint).
    private float Separation(in SoftSolverManifold m, in SoftSolverPoint p)
        => Separation(m, p, out _, out _, out _, out _, out _, out _);

    // The same, with the current lever arms (R L) of both anchors.
    private float Separation(in SoftSolverManifold m, in SoftSolverPoint p,
        out float cax, out float cay, out float caz, out float cbx, out float cby, out float cbz)
    {
        var sc = scratch;
        int a = m.A, b = m.B;
        float nx = m.Nx, ny = m.Ny, nz = m.Nz;
        cax = sc.R00[a] * p.LAx + sc.R01[a] * p.LAy + sc.R02[a] * p.LAz;
        cay = sc.R10[a] * p.LAx + sc.R11[a] * p.LAy + sc.R12[a] * p.LAz;
        caz = sc.R20[a] * p.LAx + sc.R21[a] * p.LAy + sc.R22[a] * p.LAz;
        cbx = sc.R00[b] * p.LBx + sc.R01[b] * p.LBy + sc.R02[b] * p.LBz;
        cby = sc.R10[b] * p.LBx + sc.R11[b] * p.LBy + sc.R12[b] * p.LBz;
        cbz = sc.R20[b] * p.LBx + sc.R21[b] * p.LBy + sc.R22[b] * p.LBz;
        float dx = (sc.Dx[b] + cbx) - (sc.Dx[a] + cax);
        float dy = (sc.Dy[b] + cby) - (sc.Dy[a] + cay);
        float dz = (sc.Dz[b] + cbz) - (sc.Dz[a] + caz);
        if (m.Reference == 0) return (dx * nx + dy * ny + dz * nz) + p.AdjustedSeparation;
        int r = m.Reference == 1 ? a : b;
        float cx = sc.R00[r] * m.NLx + sc.R01[r] * m.NLy + sc.R02[r] * m.NLz;
        float cy = sc.R10[r] * m.NLx + sc.R11[r] * m.NLy + sc.R12[r] * m.NLz;
        float cz = sc.R20[r] * m.NLx + sc.R21[r] * m.NLy + sc.R22[r] * m.NLz;
        return (m.BaseX + dx) * cx + (m.BaseY + dy) * cy + (m.BaseZ + dz) * cz;
    }

    // One Gauss-Seidel pass over every manifold: normal rows first, then friction.
    // useBias: soft push-out of penetration; without it (relax) only the speculative
    // gap closing remains, which removes the push-out velocity.
    // Mean-anchor pass of one manifold (rigid rows only). An impulse P at the mean anchor
    // equals P/n at every point (same force and torque), so it is added to every point's
    // accumulator. A flat face that lands or rests evenly is then stopped as a whole
    // before the point rows, which only correct the differences; a single sequential pass
    // over the points would leave a spin from the order of the points.
    // Rolling resistance: the relative angular velocity about the two tangents is stopped,
    // with the accumulated angular impulse limited to resistance x radius x normal impulse.
    private void RollingRow(ref SoftSolverManifold m, float[] wx, float[] wy, float[] wz)
    {
        var sc = scratch;
        int a = m.A, bb = m.B;
        float dwx = wx[bb] - wx[a], dwy = wy[bb] - wy[a], dwz = wz[bb] - wz[a];
        float w1 = dwx * m.T1x + dwy * m.T1y + dwz * m.T1z;
        float w2 = dwx * m.T2x + dwy * m.T2y + dwz * m.T2z;
        float load = 0f;
        for (int k = m.First, end = m.First + m.Count; k < end; k++) load += points[k].NormalImpulse;
        float limit = m.Rolling * m.RollRadius * load;
        float r1 = m.RollImpulse1 - m.RollMass1 * w1;
        float r2 = m.RollImpulse2 - m.RollMass2 * w2;
        float l2 = r1 * r1 + r2 * r2;
        if (l2 > limit * limit)
        {
            float scale = l2 > 0f ? limit / SoftMath.Sqrt(l2) : 0f;
            r1 = r1 * scale;
            r2 = r2 * scale;
        }
        float d1 = r1 - m.RollImpulse1, d2 = r2 - m.RollImpulse2;
        m.RollImpulse1 = r1;
        m.RollImpulse2 = r2;
        float lx = m.T1x * d1 + m.T2x * d2, ly = m.T1y * d1 + m.T2y * d2, lz = m.T1z * d1 + m.T2z * d2;
        wx[a] = wx[a] - (sc.I00[a] * lx + sc.I01[a] * ly + sc.I02[a] * lz);
        wy[a] = wy[a] - (sc.I01[a] * lx + sc.I11[a] * ly + sc.I12[a] * lz);
        wz[a] = wz[a] - (sc.I02[a] * lx + sc.I12[a] * ly + sc.I22[a] * lz);
        wx[bb] = wx[bb] + (sc.I00[bb] * lx + sc.I01[bb] * ly + sc.I02[bb] * lz);
        wy[bb] = wy[bb] + (sc.I01[bb] * lx + sc.I11[bb] * ly + sc.I12[bb] * lz);
        wz[bb] = wz[bb] + (sc.I02[bb] * lx + sc.I12[bb] * ly + sc.I22[bb] * lz);
    }

    private void CentroidRow(ref SoftSolverManifold m, float[] vx, float[] vy, float[] vz, float[] wx, float[] wy, float[] wz, float[] im, float target)
    {
        int a = m.A, bb = m.B;
        float dvx = (vx[bb] + (wy[bb] * m.CBz - wz[bb] * m.CBy)) - (vx[a] + (wy[a] * m.CAz - wz[a] * m.CAy));
        float dvy = (vy[bb] + (wz[bb] * m.CBx - wx[bb] * m.CBz)) - (vy[a] + (wz[a] * m.CAx - wx[a] * m.CAz));
        float dvz = (vz[bb] + (wx[bb] * m.CBy - wy[bb] * m.CBx)) - (vz[a] + (wx[a] * m.CAy - wy[a] * m.CAx));
        float vn = dvx * m.Nx + dvy * m.Ny + dvz * m.Nz;
        float per = -m.CentroidMass * (vn - target) / m.Count;
        int end = m.First + m.Count;
        if (per < 0f)
        {
            float least = float.MaxValue;
            for (int k = m.First; k < end; k++) least = SoftMath.Min(least, points[k].NormalImpulse);
            per = SoftMath.Max(per, -least);
        }
        if (per == 0f) return;
        for (int k = m.First; k < end; k++)
        {
            ref SoftSolverPoint p = ref points[k];
            p.NormalImpulse = p.NormalImpulse + per;
            p.MaxNormalImpulse = SoftMath.Max(p.MaxNormalImpulse, per);
        }
        float total = per * m.Count;
        ApplyPair(vx, vy, vz, wx, wy, wz, im, a, bb, m.CAx, m.CAy, m.CAz, m.CBx, m.CBy, m.CBz, m.Nx * total, m.Ny * total, m.Nz * total);
    }

    private void Solve(SoftBodyColumns b, float h, bool useBias)
    {
        var f = b.F;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        float[] im = f[SoftBodyColumns.InvMass];
        float invH = 1f / h;
        float slop = settings.LinearSlop, maxPush = settings.MaxPushOutSpeed;
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref SoftSolverManifold m = ref manifolds[mi];
            int a = m.A, bb = m.B;
            float nx = m.Nx, ny = m.Ny, nz = m.Nz;
            int end = m.First + m.Count;
            // The depth is constant within a pass (positions move only between passes).
            float gap = 0f; bool rigid = true;
            for (int k = m.First; k < end; k++)
            {
                float s = Separation(m, points[k]);
                points[k].CurrentSeparation = s;
                if (s > 0f) gap += s;
                else if (useBias) rigid = false;
            }
            // Rigid rows only: the relax pass, or every point still apart (speculative).
            if (rigid && m.Count >= 2) CentroidRow(ref m, vx, vy, vz, wx, wy, wz, im, -gap * invH / m.Count);
            for (int k = m.First; k < end; k++)
            {
                ref SoftSolverPoint p = ref points[k];
                float s = p.CurrentSeparation;
                float bias, massScale, impulseScale;
                if (s > 0f) { bias = s * invH; massScale = 1f; impulseScale = 0f; }
                else if (useBias)
                {
                    bias = SoftMath.Max(m.BiasRate * SoftMath.Min(0f, s + slop), -maxPush);
                    massScale = m.MassScale;
                    impulseScale = m.ImpulseScale;
                }
                else { bias = 0f; massScale = 1f; impulseScale = 0f; }
                float dvx = (vx[bb] + (wy[bb] * p.RBz - wz[bb] * p.RBy)) - (vx[a] + (wy[a] * p.RAz - wz[a] * p.RAy));
                float dvy = (vy[bb] + (wz[bb] * p.RBx - wx[bb] * p.RBz)) - (vy[a] + (wz[a] * p.RAx - wx[a] * p.RAz));
                float dvz = (vz[bb] + (wx[bb] * p.RBy - wy[bb] * p.RBx)) - (vz[a] + (wx[a] * p.RAy - wy[a] * p.RAx));
                float vn = dvx * nx + dvy * ny + dvz * nz;
                float impulse = -p.NormalMass * massScale * (vn + bias) - impulseScale * p.NormalImpulse;
                float total = SoftMath.Max(p.NormalImpulse + impulse, 0f);
                impulse = total - p.NormalImpulse;
                p.NormalImpulse = total;
                p.MaxNormalImpulse = SoftMath.Max(p.MaxNormalImpulse, impulse);
                ApplyPair(vx, vy, vz, wx, wy, wz, im, a, bb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, nx * impulse, ny * impulse, nz * impulse);
            }
            if (m.Rolling > 0f) RollingRow(ref m, wx, wy, wz);
            float mu = m.Friction;
            if (!(mu > 0f)) continue;
            for (int k = m.First; k < end; k++)
            {
                ref SoftSolverPoint p = ref points[k];
                float dvx = (vx[bb] + (wy[bb] * p.RBz - wz[bb] * p.RBy)) - (vx[a] + (wy[a] * p.RAz - wz[a] * p.RAy));
                float dvy = (vy[bb] + (wz[bb] * p.RBx - wx[bb] * p.RBz)) - (vy[a] + (wz[a] * p.RAx - wx[a] * p.RAz));
                float dvz = (vz[bb] + (wx[bb] * p.RBy - wy[bb] * p.RBx)) - (vz[a] + (wx[a] * p.RAy - wy[a] * p.RAx));
                float vt1 = dvx * m.T1x + dvy * m.T1y + dvz * m.T1z;
                float vt2 = dvx * m.T2x + dvy * m.T2y + dvz * m.T2z;
                float n1, n2;
                if (useBias && m.Anchored != 0)
                {
                    // Static friction at position level: the two body-fixed copies of the
                    // anchor are pulled together like the soft normal row (tangent part only).
                    var sc = scratch;
                    float ax = sc.R00[a] * p.FAx + sc.R01[a] * p.FAy + sc.R02[a] * p.FAz;
                    float ay = sc.R10[a] * p.FAx + sc.R11[a] * p.FAy + sc.R12[a] * p.FAz;
                    float az = sc.R20[a] * p.FAx + sc.R21[a] * p.FAy + sc.R22[a] * p.FAz;
                    float bx = sc.R00[bb] * p.FBx + sc.R01[bb] * p.FBy + sc.R02[bb] * p.FBz;
                    float by = sc.R10[bb] * p.FBx + sc.R11[bb] * p.FBy + sc.R12[bb] * p.FBz;
                    float bz = sc.R20[bb] * p.FBx + sc.R21[bb] * p.FBy + sc.R22[bb] * p.FBz;
                    float ex = (m.BaseX + (sc.Dx[bb] - sc.Dx[a])) + (bx - ax);
                    float ey = (m.BaseY + (sc.Dy[bb] - sc.Dy[a])) + (by - ay);
                    float ez = (m.BaseZ + (sc.Dz[bb] - sc.Dz[a])) + (bz - az);
                    float b1 = SoftMath.Max(SoftMath.Min(m.BiasRate * (ex * m.T1x + ey * m.T1y + ez * m.T1z), maxPush), -maxPush);
                    float b2 = SoftMath.Max(SoftMath.Min(m.BiasRate * (ex * m.T2x + ey * m.T2y + ez * m.T2z), maxPush), -maxPush);
                    n1 = p.TangentImpulse1 - p.TangentMass1 * m.MassScale * (vt1 + b1) - m.ImpulseScale * p.TangentImpulse1;
                    n2 = p.TangentImpulse2 - p.TangentMass2 * m.MassScale * (vt2 + b2) - m.ImpulseScale * p.TangentImpulse2;
                }
                else
                {
                    n1 = p.TangentImpulse1 - p.TangentMass1 * vt1;
                    n2 = p.TangentImpulse2 - p.TangentMass2 * vt2;
                }
                float limit = mu * p.NormalImpulse;
                float l2 = n1 * n1 + n2 * n2;
                if (l2 > limit * limit)
                {
                    float scale = l2 > 0f ? limit / SoftMath.Sqrt(l2) : 0f;
                    n1 = n1 * scale;
                    n2 = n2 * scale;
                    if (!useBias) p.Slipped = 1;
                }
                float d1 = n1 - p.TangentImpulse1, d2 = n2 - p.TangentImpulse2;
                p.TangentImpulse1 = n1;
                p.TangentImpulse2 = n2;
                ApplyPair(vx, vy, vz, wx, wy, wz, im, a, bb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz,
                    m.T1x * d1 + m.T2x * d2, m.T1y * d1 + m.T2y * d2, m.T1z * d1 + m.T2z * d2);
            }
        }
    }

    private void ApplyRestitution(SoftBodyColumns b)
    {
        var f = b.F;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        float[] im = f[SoftBodyColumns.InvMass];
        float threshold = settings.RestitutionThreshold;
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref SoftSolverManifold m = ref manifolds[mi];
            float e = m.Restitution;
            if (!(e > 0f)) continue;
            int a = m.A, bb = m.B;
            if (m.Count >= 2)
            {
                bool all = true; float rel = 0f;
                for (int k = m.First, end = m.First + m.Count; k < end; k++)
                {
                    ref SoftSolverPoint p = ref points[k];
                    if (!(p.RelativeVelocity < -threshold) || !(p.MaxNormalImpulse > 0f)) { all = false; break; }
                    rel += p.RelativeVelocity;
                }
                if (all) CentroidRow(ref m, vx, vy, vz, wx, wy, wz, im, -e * rel / m.Count);
            }
            for (int k = m.First, end = m.First + m.Count; k < end; k++)
            {
                ref SoftSolverPoint p = ref points[k];
                if (!(p.RelativeVelocity < -threshold) || !(p.MaxNormalImpulse > 0f)) continue;
                float dvx = (vx[bb] + (wy[bb] * p.RBz - wz[bb] * p.RBy)) - (vx[a] + (wy[a] * p.RAz - wz[a] * p.RAy));
                float dvy = (vy[bb] + (wz[bb] * p.RBx - wx[bb] * p.RBz)) - (vy[a] + (wz[a] * p.RAx - wx[a] * p.RAz));
                float dvz = (vz[bb] + (wx[bb] * p.RBy - wy[bb] * p.RBx)) - (vz[a] + (wx[a] * p.RAy - wy[a] * p.RAx));
                float vn = dvx * m.Nx + dvy * m.Ny + dvz * m.Nz;
                float impulse = -p.NormalMass * (vn + e * p.RelativeVelocity);
                float total = SoftMath.Max(p.NormalImpulse + impulse, 0f);
                impulse = total - p.NormalImpulse;
                p.NormalImpulse = total;
                ApplyPair(vx, vy, vz, wx, wy, wz, im, a, bb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, m.Nx * impulse, m.Ny * impulse, m.Nz * impulse);
            }
        }
    }

    private void StoreImpulses()
    {
        var next = nextContacts;
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref SoftSolverManifold m = ref manifolds[mi];
            int baseSlot = m.Pair * 4;
            for (int q = 0; q < m.Count; q++)
            {
                ref SoftSolverPoint p = ref points[m.First + q];
                ref SoftStoredPoint s = ref next.Points[baseSlot + q];
                s.Feature = p.Feature;
                s.NormalImpulse = p.NormalImpulse;
                s.FrictionImpulse = new(
                    m.T1x * p.TangentImpulse1 + m.T2x * p.TangentImpulse2,
                    m.T1y * p.TangentImpulse1 + m.T2y * p.TangentImpulse2,
                    m.T1z * p.TangentImpulse1 + m.T2z * p.TangentImpulse2);
                // A point that slid (or carries no load) takes a new anchor next tick.
                s.HasAnchor = (byte)(m.Anchored != 0 && p.Slipped == 0 && p.NormalImpulse > 0f ? 1 : 0);
                s.AnchorA = new(p.FAx, p.FAy, p.FAz);
                s.AnchorB = new(p.FBx, p.FBy, p.FBz);
            }
        }
    }

    private void MeasurePenetration(SoftBodyColumns b, out int carry, out float maxPenetration)
    {
        carry = 0;
        float deepest = 0f, limit = -2f * settings.LinearSlop;
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref SoftSolverManifold m = ref manifolds[mi];
            for (int k = m.First, end = m.First + m.Count; k < end; k++)
            {
                float s = Separation(m, points[k]);
                if (s < deepest) deepest = s;
                if (s < limit) carry++;
            }
        }
        maxPenetration = -deepest;
    }

    private static void ClearForces(SoftBodyColumns b, int n)
    {
        for (int c = SoftBodyColumns.Fx; c <= SoftBodyColumns.Tz; c++) Array.Clear(b.F[c], 0, n);
    }

    private static bool AllFinite(SoftBodyColumns b, int n)
    {
        var f = b.F;
        for (int c = SoftBodyColumns.Px; c <= SoftBodyColumns.Wz; c++)
        {
            float[] col = f[c];
            for (int i = 0; i < n; i++)
                if (!SoftMath.IsFinite(col[i])) return false;
        }
        return true;
    }
}

/// <summary>One contact point of the last accepted tick, for diagnostics.</summary>
public readonly record struct SoftContactPoint(uint BodyA, uint BodyB, uint Feature, SoftVector3 Normal, SoftVector3 AnchorA, float Separation, float NormalImpulse, bool Speculative, float InitialSeparation);

public sealed partial class SoftWorld
{
    /// <summary>
    /// Contact points of the last accepted tick with their end-of-tick separation
    /// (negative = penetration). A diagnostic entry: it reads the solver's last manifolds
    /// and changes nothing. BodyA is the plane id for plane contacts. Pairs of two sleeping or
    /// static bodies are not solved; their points are measured from the current poses
    /// (separation = initial separation) with the remembered normal impulse.
    /// </summary>
    public SoftContactPoint[] ContactDiagnostics()
    {
        var list = new List<SoftContactPoint>(pointCount);
        var keys = contacts.Keys;
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref readonly SoftSolverManifold m = ref manifolds[mi];
            ulong key = keys[m.Pair];
            for (int k = m.First; k < m.First + m.Count; k++)
            {
                ref readonly SoftSolverPoint p = ref points[k];
                list.Add(new((uint)(key >> 32), (uint)key, p.Feature, new(m.Nx, m.Ny, m.Nz), new(p.RAx, p.RAy, p.RAz),
                    Separation(m, p), p.NormalImpulse, p.InitialSeparation > 0f, p.InitialSeparation));
            }
        }
        AddFrozenPairDiagnostics(list);
        return list.ToArray();
    }
}

public sealed partial class SoftWorld
{
    /// <summary>Diagnostic: pair keys of the last accepted tick (ascending) and their point counts.</summary>
    internal (ulong Key, int Points)[] PairsForDiagnostics()
    {
        var r = new (ulong, int)[contacts.Count];
        for (int i = 0; i < contacts.Count; i++) r[i] = (contacts.Keys[i], contacts.PointCount[i]);
        return r;
    }

    /// <summary>Diagnostic: fat box of a body.</summary>
    internal (SoftVector3 Min, SoftVector3 Max) FatBoxForDiagnostics(uint id)
    {
        int i = Find(id);
        var f = bodies.F;
        return (new(f[SoftBodyColumns.FatMinX][i], f[SoftBodyColumns.FatMinY][i], f[SoftBodyColumns.FatMinZ][i]),
                new(f[SoftBodyColumns.FatMaxX][i], f[SoftBodyColumns.FatMaxY][i], f[SoftBodyColumns.FatMaxZ][i]));
    }
}
