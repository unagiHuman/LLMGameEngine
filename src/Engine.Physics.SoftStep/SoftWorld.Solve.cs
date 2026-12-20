using System.Runtime.CompilerServices;
namespace Engine.Physics.SoftStep;

public sealed partial class SoftWorld
{
    // ------------------------------------------------------------------ contact solver

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void WarmStartManifold(int mi)
    {
        ref SoftSolverManifold m = ref solveManifolds[mi];
        ref SoftSolverBody A = ref solverBodies[m.A], B = ref solverBodies[m.B];
        if (m.Rolling > 0f)
        {
            float lx = m.T1x * m.RollImpulse1 + m.T2x * m.RollImpulse2;
            float ly = m.T1y * m.RollImpulse1 + m.T2y * m.RollImpulse2;
            float lz = m.T1z * m.RollImpulse1 + m.T2z * m.RollImpulse2;
            AddAngular(ref A, ref B, lx, ly, lz);
            if (m.SpinImpulse != 0f) AddAngular(ref A, ref B, m.Nx * m.SpinImpulse, m.Ny * m.SpinImpulse, m.Nz * m.SpinImpulse);
        }
        for (int k = m.First, end = m.First + m.Count; k < end; k++)
        {
            ref SoftSolverPoint p = ref solvePoints[k];
            float px = m.Nx * p.NormalImpulse + m.T1x * p.TangentImpulse1 + m.T2x * p.TangentImpulse2;
            float py = m.Ny * p.NormalImpulse + m.T1y * p.TangentImpulse1 + m.T2y * p.TangentImpulse2;
            float pz = m.Nz * p.NormalImpulse + m.T1z * p.TangentImpulse1 + m.T2z * p.TangentImpulse2;
            ApplyPair(ref A, ref B, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, px, py, pz);
        }
    }

    // Applies -P at A and +P at B (linear and angular through the world inverse inertia).
    // A frozen side (static; sleeping bodies are never solved) is not written: pairs of
    // different colours may share it and run at the same time.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ApplyPair(ref SoftSolverBody A, ref SoftSolverBody B,
        float rax, float ray, float raz, float rbx, float rby, float rbz, float px, float py, float pz)
    {
        if (A.Dynamic != 0)
        {
            float ima = A.InvMass;
            A.Vx = A.Vx - px * ima; A.Vy = A.Vy - py * ima; A.Vz = A.Vz - pz * ima;
            float cax = ray * pz - raz * py, cay = raz * px - rax * pz, caz = rax * py - ray * px;
            A.Wx = A.Wx - (A.I00 * cax + A.I01 * cay + A.I02 * caz);
            A.Wy = A.Wy - (A.I01 * cax + A.I11 * cay + A.I12 * caz);
            A.Wz = A.Wz - (A.I02 * cax + A.I12 * cay + A.I22 * caz);
        }
        if (B.Dynamic != 0)
        {
            float imb = B.InvMass;
            B.Vx = B.Vx + px * imb; B.Vy = B.Vy + py * imb; B.Vz = B.Vz + pz * imb;
            float cbx = rby * pz - rbz * py, cby = rbz * px - rbx * pz, cbz = rbx * py - rby * px;
            B.Wx = B.Wx + (B.I00 * cbx + B.I01 * cby + B.I02 * cbz);
            B.Wy = B.Wy + (B.I01 * cbx + B.I11 * cby + B.I12 * cbz);
            B.Wz = B.Wz + (B.I02 * cbx + B.I12 * cby + B.I22 * cbz);
        }
    }

    // Current separation from the delta position and current rotation of both bodies.
    // Reference 0: fixed world normal with the start-of-tick offset. Reference 1 or 2:
    // the normal turns with that body (a spinning face keeps its constraint).
    private float Separation(in SoftSolverManifold m, in SoftSolverPoint p)
        => Separation(m, p, out _, out _, out _, out _, out _, out _);

    // The same, with the current lever arms (R L) of both anchors.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private float Separation(in SoftSolverManifold m, in SoftSolverPoint p,
        out float cax, out float cay, out float caz, out float cbx, out float cby, out float cbz)
    {
        ref readonly SoftSolverPose A = ref solverPoses[m.A], B = ref solverPoses[m.B];
        float nx = m.Nx, ny = m.Ny, nz = m.Nz;
        cax = A.R00 * p.LAx + A.R01 * p.LAy + A.R02 * p.LAz;
        cay = A.R10 * p.LAx + A.R11 * p.LAy + A.R12 * p.LAz;
        caz = A.R20 * p.LAx + A.R21 * p.LAy + A.R22 * p.LAz;
        cbx = B.R00 * p.LBx + B.R01 * p.LBy + B.R02 * p.LBz;
        cby = B.R10 * p.LBx + B.R11 * p.LBy + B.R12 * p.LBz;
        cbz = B.R20 * p.LBx + B.R21 * p.LBy + B.R22 * p.LBz;
        float dx = (B.Dx + cbx) - (A.Dx + cax);
        float dy = (B.Dy + cby) - (A.Dy + cay);
        float dz = (B.Dz + cbz) - (A.Dz + caz);
        if (m.Reference == 0) return (dx * nx + dy * ny + dz * nz) + p.AdjustedSeparation;
        ref readonly SoftSolverPose R = ref m.Reference == 1 ? ref A : ref B;
        float cx = R.R00 * m.NLx + R.R01 * m.NLy + R.R02 * m.NLz;
        float cy = R.R10 * m.NLx + R.R11 * m.NLy + R.R12 * m.NLz;
        float cz = R.R20 * m.NLx + R.R21 * m.NLy + R.R22 * m.NLz;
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
    // J24c: then the spin about the normal, with the same limit on its own (a ball spinning
    // in place on the floor otherwise never stops and never sleeps).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RollingRow(ref SoftSolverManifold m, ref SoftSolverBody A, ref SoftSolverBody B)
    {
        float dwx = B.Wx - A.Wx, dwy = B.Wy - A.Wy, dwz = B.Wz - A.Wz;
        float w1 = dwx * m.T1x + dwy * m.T1y + dwz * m.T1z;
        float w2 = dwx * m.T2x + dwy * m.T2y + dwz * m.T2z;
        float load = 0f;
        for (int k = m.First, end = m.First + m.Count; k < end; k++) load += solvePoints[k].NormalImpulse;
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
        AddAngular(ref A, ref B, lx, ly, lz);
        float wn = (B.Wx - A.Wx) * m.Nx + (B.Wy - A.Wy) * m.Ny + (B.Wz - A.Wz) * m.Nz;
        float s = SoftMath.Clamp(m.SpinImpulse - m.SpinMass * wn, -limit, limit);
        float ds = s - m.SpinImpulse;
        m.SpinImpulse = s;
        if (ds != 0f) AddAngular(ref A, ref B, m.Nx * ds, m.Ny * ds, m.Nz * ds);
    }

    // -I_A L at A and +I_B L at B; a frozen side is not written.
    private static void AddAngular(ref SoftSolverBody A, ref SoftSolverBody B, float lx, float ly, float lz)
    {
        if (A.Dynamic != 0)
        {
            A.Wx = A.Wx - (A.I00 * lx + A.I01 * ly + A.I02 * lz);
            A.Wy = A.Wy - (A.I01 * lx + A.I11 * ly + A.I12 * lz);
            A.Wz = A.Wz - (A.I02 * lx + A.I12 * ly + A.I22 * lz);
        }
        if (B.Dynamic != 0)
        {
            B.Wx = B.Wx + (B.I00 * lx + B.I01 * ly + B.I02 * lz);
            B.Wy = B.Wy + (B.I01 * lx + B.I11 * ly + B.I12 * lz);
            B.Wz = B.Wz + (B.I02 * lx + B.I12 * ly + B.I22 * lz);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void CentroidRow(ref SoftSolverManifold m, ref SoftSolverBody A, ref SoftSolverBody B, float target)
    {
        float dvx = (B.Vx + (B.Wy * m.CBz - B.Wz * m.CBy)) - (A.Vx + (A.Wy * m.CAz - A.Wz * m.CAy));
        float dvy = (B.Vy + (B.Wz * m.CBx - B.Wx * m.CBz)) - (A.Vy + (A.Wz * m.CAx - A.Wx * m.CAz));
        float dvz = (B.Vz + (B.Wx * m.CBy - B.Wy * m.CBx)) - (A.Vz + (A.Wx * m.CAy - A.Wy * m.CAx));
        float vn = dvx * m.Nx + dvy * m.Ny + dvz * m.Nz;
        float per = -m.CentroidMass * (vn - target) / m.Count;
        int end = m.First + m.Count;
        if (per < 0f)
        {
            float least = float.MaxValue;
            for (int k = m.First; k < end; k++) least = SoftMath.Min(least, solvePoints[k].NormalImpulse);
            per = SoftMath.Max(per, -least);
        }
        if (per == 0f) return;
        for (int k = m.First; k < end; k++)
        {
            ref SoftSolverPoint p = ref solvePoints[k];
            p.NormalImpulse = p.NormalImpulse + per;
            p.MaxNormalImpulse = SoftMath.Max(p.MaxNormalImpulse, per);
        }
        float total = per * m.Count;
        ApplyPair(ref A, ref B, m.CAx, m.CAy, m.CAz, m.CBx, m.CBy, m.CBz, m.Nx * total, m.Ny * total, m.Nz * total);
    }

    // S4 (spec §11.1): the friction anchors pull with half the contact bias rate. At the full rate the side contacts
    // of a resting pyramid kept a growing oscillation when the rows were solved in colour order (S3's order held).
    private const float AnchorBiasScale = 0.5f;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveManifold(int mi, float h, bool useBias)
    {
        float invH = 1f / h;
        float slop = settings.LinearSlop, maxPush = settings.MaxPushOutSpeed;
        {
            ref SoftSolverManifold m = ref solveManifolds[mi];
            int a = m.A, bb = m.B;
            ref SoftSolverBody A = ref solverBodies[a], B = ref solverBodies[bb];
            float nx = m.Nx, ny = m.Ny, nz = m.Nz;
            int end = m.First + m.Count;
            // The depth is constant within a pass (positions move only between passes).
            float gap = 0f; bool rigid = true;
            for (int k = m.First; k < end; k++)
            {
                float s = Separation(m, solvePoints[k]);
                solvePoints[k].CurrentSeparation = s;
                if (s > 0f) gap += s;
                else if (useBias) rigid = false;
            }
            // Rigid rows only: the relax pass, or every point still apart (speculative).
            if (rigid && m.Count >= 2) CentroidRow(ref m, ref A, ref B, -gap * invH / m.Count);
            for (int k = m.First; k < end; k++)
            {
                ref SoftSolverPoint p = ref solvePoints[k];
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
                float dvx = (B.Vx + (B.Wy * p.RBz - B.Wz * p.RBy)) - (A.Vx + (A.Wy * p.RAz - A.Wz * p.RAy));
                float dvy = (B.Vy + (B.Wz * p.RBx - B.Wx * p.RBz)) - (A.Vy + (A.Wz * p.RAx - A.Wx * p.RAz));
                float dvz = (B.Vz + (B.Wx * p.RBy - B.Wy * p.RBx)) - (A.Vz + (A.Wx * p.RAy - A.Wy * p.RAx));
                float vn = dvx * nx + dvy * ny + dvz * nz;
                float impulse = -p.NormalMass * massScale * (vn + bias) - impulseScale * p.NormalImpulse;
                float total = SoftMath.Max(p.NormalImpulse + impulse, 0f);
                impulse = total - p.NormalImpulse;
                p.NormalImpulse = total;
                p.MaxNormalImpulse = SoftMath.Max(p.MaxNormalImpulse, impulse);
                ApplyPair(ref A, ref B, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, nx * impulse, ny * impulse, nz * impulse);
            }
            if (m.Rolling > 0f) RollingRow(ref m, ref A, ref B);
            float mu = m.Friction;
            if (!(mu > 0f)) return;
            for (int k = m.First; k < end; k++)
            {
                ref SoftSolverPoint p = ref solvePoints[k];
                float dvx = (B.Vx + (B.Wy * p.RBz - B.Wz * p.RBy)) - (A.Vx + (A.Wy * p.RAz - A.Wz * p.RAy));
                float dvy = (B.Vy + (B.Wz * p.RBx - B.Wx * p.RBz)) - (A.Vy + (A.Wz * p.RAx - A.Wx * p.RAz));
                float dvz = (B.Vz + (B.Wx * p.RBy - B.Wy * p.RBx)) - (A.Vz + (A.Wx * p.RAy - A.Wy * p.RAx));
                float vt1 = dvx * m.T1x + dvy * m.T1y + dvz * m.T1z;
                float vt2 = dvx * m.T2x + dvy * m.T2y + dvz * m.T2z;
                float n1, n2;
                if (useBias && m.Anchored != 0)
                {
                    // Static friction at position level: the two body-fixed copies of the
                    // anchor are pulled together like the soft normal row (tangent part only).
                    ref readonly SoftSolverPose PA = ref solverPoses[a], PB = ref solverPoses[bb];
                    float ax = PA.R00 * p.FAx + PA.R01 * p.FAy + PA.R02 * p.FAz;
                    float ay = PA.R10 * p.FAx + PA.R11 * p.FAy + PA.R12 * p.FAz;
                    float az = PA.R20 * p.FAx + PA.R21 * p.FAy + PA.R22 * p.FAz;
                    float bx = PB.R00 * p.FBx + PB.R01 * p.FBy + PB.R02 * p.FBz;
                    float by = PB.R10 * p.FBx + PB.R11 * p.FBy + PB.R12 * p.FBz;
                    float bz = PB.R20 * p.FBx + PB.R21 * p.FBy + PB.R22 * p.FBz;
                    float ex = (m.BaseX + (PB.Dx - PA.Dx)) + (bx - ax);
                    float ey = (m.BaseY + (PB.Dy - PA.Dy)) + (by - ay);
                    float ez = (m.BaseZ + (PB.Dz - PA.Dz)) + (bz - az);
                    float b1 = SoftMath.Max(SoftMath.Min(AnchorBiasScale * m.BiasRate * (ex * m.T1x + ey * m.T1y + ez * m.T1z), maxPush), -maxPush);
                    float b2 = SoftMath.Max(SoftMath.Min(AnchorBiasScale * m.BiasRate * (ex * m.T2x + ey * m.T2y + ez * m.T2z), maxPush), -maxPush);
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
                ApplyPair(ref A, ref B, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz,
                    m.T1x * d1 + m.T2x * d2, m.T1y * d1 + m.T2y * d2, m.T1z * d1 + m.T2z * d2);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RestitutionManifold(int mi)
    {
        float threshold = settings.RestitutionThreshold;
        {
            ref SoftSolverManifold m = ref solveManifolds[mi];
            float e = m.Restitution;
            if (!(e > 0f)) return;
            ref SoftSolverBody A = ref solverBodies[m.A], B = ref solverBodies[m.B];
            if (m.Count >= 2)
            {
                bool all = true; float rel = 0f;
                for (int k = m.First, end = m.First + m.Count; k < end; k++)
                {
                    ref SoftSolverPoint p = ref solvePoints[k];
                    if (!(p.RelativeVelocity < -threshold) || !(p.MaxNormalImpulse > 0f)) { all = false; break; }
                    rel += p.RelativeVelocity;
                }
                if (all) CentroidRow(ref m, ref A, ref B, -e * rel / m.Count);
            }
            for (int k = m.First, end = m.First + m.Count; k < end; k++)
            {
                ref SoftSolverPoint p = ref solvePoints[k];
                if (!(p.RelativeVelocity < -threshold) || !(p.MaxNormalImpulse > 0f)) continue;
                float dvx = (B.Vx + (B.Wy * p.RBz - B.Wz * p.RBy)) - (A.Vx + (A.Wy * p.RAz - A.Wz * p.RAy));
                float dvy = (B.Vy + (B.Wz * p.RBx - B.Wx * p.RBz)) - (A.Vy + (A.Wz * p.RAx - A.Wx * p.RAz));
                float dvz = (B.Vz + (B.Wx * p.RBy - B.Wy * p.RBx)) - (A.Vz + (A.Wx * p.RAy - A.Wy * p.RAx));
                float vn = dvx * m.Nx + dvy * m.Ny + dvz * m.Nz;
                float impulse = -p.NormalMass * (vn + e * p.RelativeVelocity);
                float total = SoftMath.Max(p.NormalImpulse + impulse, 0f);
                impulse = total - p.NormalImpulse;
                p.NormalImpulse = total;
                ApplyPair(ref A, ref B, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, m.Nx * impulse, m.Ny * impulse, m.Nz * impulse);
            }
        }
    }

    // Remembered impulses of solve positions start..end-1 (the next tick's warm start), the penetration at the end of
    // the tick, and the manifold and point counts. S6: also the manifolds and points back to the pair-indexed arrays
    // (diagnostics, islands and edits read them after the tick).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void StoreAndMeasure(int start, int end, int w)
    {
        var next = nextContacts;
        float deepest = 0f, limit = -2f * settings.LinearSlop;
        int carry = 0, manifoldTotal = 0, pointTotal = 0;
        for (int i = start; i < end; i++)
        {
            ref SoftSolverManifold m = ref solveManifolds[i];
            int mi = colorPairs[i];
            if (m.Count == 0) { manifolds[mi].Count = 0; continue; }
            ref SoftSolverManifold home = ref manifolds[mi];
            home = m;
            home.First = mi * 4;
            Array.Copy(solvePoints, m.First, points, home.First, m.Count);
            manifoldTotal++;
            pointTotal += m.Count;
            int baseSlot = mi * 4;
            for (int q = 0; q < m.Count; q++)
            {
                ref SoftSolverPoint p = ref solvePoints[m.First + q];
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
                float sep = Separation(m, p);
                if (sep < deepest) deepest = sep;
                if (sep < limit) carry++;
            }
        }
        AddStat(w, StatCarry, carry);
        AddStat(w, StatManifolds, manifoldTotal);
        AddStat(w, StatPoints, pointTotal);
        MinFloatStat(w, FloatDeepest, deepest);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ClearForces(SoftBodyColumns b, int start, int end)
    {
        for (int c = SoftBodyColumns.Fx; c <= SoftBodyColumns.Tz; c++) Array.Clear(b.F[c], start, end - start);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool AllFinite(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        for (int c = SoftBodyColumns.Px; c <= SoftBodyColumns.Wz; c++)
        {
            float[] col = f[c];
            for (int i = start; i < end; i++)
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
        var list = new List<SoftContactPoint>(LastStatistics.PointCount);
        var keys = contacts.Keys;
        for (int mi = 0; mi < solvedPairs; mi++)
        {
            ref readonly SoftSolverManifold m = ref manifolds[mi];
            if (m.Count == 0) continue;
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
