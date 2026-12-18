using System.Diagnostics;

namespace Engine.Physics.SoftStep;

public sealed partial class SoftWorld
{
    private int statRefits, statNewPairs, statRemovedPairs, statSpeculative, statWarm;
    private int statLinearClamps, statAngularClamps, statPositionClamps;
    private float statMaxLinear, statMaxAngular;

    /// <summary>
    /// Advances one tick. All or nothing: when a non-finite value appears (internal
    /// contradiction) the tick throws SOFT_INTERNAL_NONFINITE and the world keeps the
    /// state, contacts and statistics of the last accepted tick.
    /// </summary>
    public SoftStepStatistics Step()
    {
        long t0 = Stopwatch.GetTimestamp();
        var b = working;
        b.CopyFrom(bodies);
        b.ClearWorldSlot();
        int n = b.Count;
        scratch.Reserve(b.Capacity);
        statRefits = statNewPairs = statRemovedPairs = statSpeculative = statWarm = 0;
        statLinearClamps = statAngularClamps = statPositionClamps = 0;
        statMaxLinear = statMaxAngular = 0f;

        float dt = 1f / settings.TickRate;
        BeginTick(b, n);
        long t1 = Stopwatch.GetTimestamp();
        int pairCount = BroadPhase(b, n, dt);
        long t2 = Stopwatch.GetTimestamp();
        NarrowPhase(b, pairCount, dt);
        long t3 = Stopwatch.GetTimestamp();
        Prepare(b);
        long t4 = Stopwatch.GetTimestamp();

        int substeps = settings.Substeps;
        float h = dt / substeps;
        long integrateTicks = 0, solveTicks = 0;
        for (int s = 0; s < substeps; s++)
        {
            long a = Stopwatch.GetTimestamp();
            IntegrateVelocities(b, n, h);
            long c = Stopwatch.GetTimestamp();
            WarmStart(b);
            Solve(b, h, true);
            long d = Stopwatch.GetTimestamp();
            IntegratePositions(b, n, h);
            long e = Stopwatch.GetTimestamp();
            Solve(b, h, false);
            long g = Stopwatch.GetTimestamp();
            integrateTicks += (c - a) + (e - d);
            solveTicks += (d - c) + (g - e);
        }
        long t5 = Stopwatch.GetTimestamp();
        ApplyRestitution(b);
        StoreImpulses();
        MeasurePenetration(b, out int carry, out float maxPenetration);
        ClearForces(b, n);
        if (!AllFinite(b, n))
            throw new SoftPhysicsException("SOFT_INTERNAL_NONFINITE", $"tick {tick + 1}: a non-finite body value appeared; the world keeps tick {tick}.");
        long t6 = Stopwatch.GetTimestamp();

        // Accept: swap the state copies and the contact sets.
        (bodies, working) = (working, bodies);
        (contacts, nextContacts) = (nextContacts, contacts);
        tick++;
        LastStatistics = new SoftStepStatistics(tick, n, pairCount, statNewPairs, statRemovedPairs, statRefits, manifoldCount, pointCount,
            statSpeculative, statWarm, statLinearClamps, statAngularClamps, statPositionClamps, carry, maxPenetration, statMaxLinear, statMaxAngular,
            t2 - t1, t3 - t2, (t4 - t3) + (t1 - t0), solveTicks + (t6 - t5), integrateTicks, t6 - t0);
        return LastStatistics;
    }

    // ------------------------------------------------------------------ start of tick

    private void BeginTick(SoftBodyColumns b, int n)
    {
        var f = b.F;
        var sc = scratch;
        for (int i = 0; i <= n; i++)
        {
            var q = new SoftQuaternion(f[SoftBodyColumns.Qx][i], f[SoftBodyColumns.Qy][i], f[SoftBodyColumns.Qz][i], f[SoftBodyColumns.Qw][i]);
            SoftMatrix3 r = SoftMatrix3.FromRotation(q);
            sc.R00[i] = r.M00; sc.R01[i] = r.M01; sc.R02[i] = r.M02;
            sc.R10[i] = r.M10; sc.R11[i] = r.M11; sc.R12[i] = r.M12;
            sc.R20[i] = r.M20; sc.R21[i] = r.M21; sc.R22[i] = r.M22;
            SoftMatrix3 inv = WorldInverseInertia(b, i, r);
            sc.I00[i] = inv.M00; sc.I01[i] = inv.M01; sc.I02[i] = inv.M02;
            sc.I11[i] = inv.M11; sc.I12[i] = inv.M12; sc.I22[i] = inv.M22;
            sc.Dx[i] = 0f; sc.Dy[i] = 0f; sc.Dz[i] = 0f;
            float hx = f[SoftBodyColumns.HalfX][i], hy = f[SoftBodyColumns.HalfY][i], hz = f[SoftBodyColumns.HalfZ][i];
            sc.Radius[i] = b.Kind[i] == (byte)SoftShapeKind.Sphere ? hx : SoftMath.Sqrt(hx * hx + hy * hy + hz * hz);
            sc.Shape[i] = new SoftShapeInfo
            {
                Kind = (SoftShapeKind)b.Kind[i],
                Center = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]),
                Rotation = r,
                Extent = new(hx, hy, hz),
            };
        }
    }

    // ------------------------------------------------------------------ broad phase

    // Refit fat boxes that no longer contain the swept tight box, insertion-sort the
    // persistent order by (fat min x, id), sweep, add plane candidates, sort by pair key.
    private int BroadPhase(SoftBodyColumns b, int n, float dt)
    {
        var f = b.F;
        float spec = settings.SpeculativeDistance, margin = settings.AabbMargin;
        float[] minX = f[SoftBodyColumns.FatMinX], minY = f[SoftBodyColumns.FatMinY], minZ = f[SoftBodyColumns.FatMinZ];
        float[] maxX = f[SoftBodyColumns.FatMaxX], maxY = f[SoftBodyColumns.FatMaxY], maxZ = f[SoftBodyColumns.FatMaxZ];
        for (int i = 0; i < n; i++)
        {
            if (b.Static[i] != 0) continue;
            TightBox(b, i, scratch.Shape[i].Rotation, out SoftVector3 lo, out SoftVector3 hi);
            float wx = f[SoftBodyColumns.Wx][i], wy = f[SoftBodyColumns.Wy][i], wz = f[SoftBodyColumns.Wz][i];
            float grow = spec + SoftMath.Sqrt(wx * wx + wy * wy + wz * wz) * scratch.Radius[i] * dt;
            float mx = f[SoftBodyColumns.Vx][i] * dt, my = f[SoftBodyColumns.Vy][i] * dt, mz = f[SoftBodyColumns.Vz][i] * dt;
            float rx0 = lo.X + SoftMath.Min(0f, mx) - grow, ry0 = lo.Y + SoftMath.Min(0f, my) - grow, rz0 = lo.Z + SoftMath.Min(0f, mz) - grow;
            float rx1 = hi.X + SoftMath.Max(0f, mx) + grow, ry1 = hi.Y + SoftMath.Max(0f, my) + grow, rz1 = hi.Z + SoftMath.Max(0f, mz) + grow;
            if (rx0 >= minX[i] && ry0 >= minY[i] && rz0 >= minZ[i] && rx1 <= maxX[i] && ry1 <= maxY[i] && rz1 <= maxZ[i]) continue;
            minX[i] = rx0 - margin; minY[i] = ry0 - margin; minZ[i] = rz0 - margin;
            maxX[i] = rx1 + margin; maxY[i] = ry1 + margin; maxZ[i] = rz1 + margin;
            statRefits++;
        }

        // Insertion sort: cheap when the order barely changes, and the result is the
        // unique (min x, id) order whatever the history.
        uint[] ids = b.Id;
        for (int k = 1; k < n; k++)
        {
            int item = order[k];
            float key = minX[item];
            uint id = ids[item];
            int j = k - 1;
            while (j >= 0)
            {
                int o = order[j];
                float ok = minX[o];
                if (ok < key || (ok == key && ids[o] < id)) break;
                order[j + 1] = o;
                j--;
            }
            order[j + 1] = item;
        }

        int count = 0;
        for (int oi = 0; oi < n; oi++)
        {
            int i = order[oi];
            float xi = maxX[i];
            bool si = b.Static[i] != 0;
            for (int oj = oi + 1; oj < n; oj++)
            {
                int j = order[oj];
                if (minX[j] > xi) break;
                if (si && b.Static[j] != 0) continue;
                if (minY[j] > maxY[i] || minY[i] > maxY[j] || minZ[j] > maxZ[i] || minZ[i] > maxZ[j]) continue;
                int lowA = ids[i] < ids[j] ? i : j, highB = ids[i] < ids[j] ? j : i;
                AddCandidate(ref count, ((ulong)ids[lowA] << 32) | ids[highB], lowA, highB, -1);
            }
        }
        for (int p = 0; p < planes.Length; p++)
        {
            SoftPlane plane = planes[p];
            SoftVector3 pn = plane.Normal;
            for (int i = 0; i < n; i++)
            {
                if (b.Static[i] != 0) continue;
                float cx = (minX[i] + maxX[i]) * 0.5f, cy = (minY[i] + maxY[i]) * 0.5f, cz = (minZ[i] + maxZ[i]) * 0.5f;
                float ex = (maxX[i] - minX[i]) * 0.5f, ey = (maxY[i] - minY[i]) * 0.5f, ez = (maxZ[i] - minZ[i]) * 0.5f;
                float lowest = pn.X * cx + pn.Y * cy + pn.Z * cz - (SoftMath.Abs(pn.X) * ex + SoftMath.Abs(pn.Y) * ey + SoftMath.Abs(pn.Z) * ez);
                if (lowest > plane.Offset) continue;
                AddCandidate(ref count, ((ulong)plane.Id << 32) | ids[i], n, i, p);
            }
        }

        // Pair keys are unique, so any correct sort gives the same order.
        for (int k = 0; k < count; k++) candidateSort[k] = k;
        Array.Sort(candidateKeys, candidateSort, 0, count);
        return count;
    }

    private void AddCandidate(ref int count, ulong key, int a, int b, int plane)
    {
        if (count == candidateKeys.Length)
        {
            int capacity = count * 2;
            Array.Resize(ref candidateKeys, capacity);
            Array.Resize(ref candidateA, capacity);
            Array.Resize(ref candidateB, capacity);
            Array.Resize(ref candidatePlane, capacity);
            Array.Resize(ref candidateSort, capacity);
        }
        candidateKeys[count] = key;
        candidateA[count] = a;
        candidateB[count] = b;
        candidatePlane[count] = plane;
        count++;
    }

    // ------------------------------------------------------------------ narrow phase

    private void NarrowPhase(SoftBodyColumns b, int pairCount, float dt)
    {
        var f = b.F;
        var next = nextContacts;
        next.Reserve(pairCount);
        next.Count = pairCount;
        manifoldCount = 0;
        pointCount = 0;
        if (manifolds.Length < pairCount) manifolds = new SoftSolverManifold[pairCount * 2];
        if (points.Length < pairCount * 4) points = new SoftSolverPoint[pairCount * 8];
        var old = contacts;
        int oldIndex = 0;
        float spec = settings.SpeculativeDistance;
        SoftManifoldOut m = default;
        for (int k = 0; k < pairCount; k++)
        {
            ulong key = candidateKeys[k];
            int slot = candidateSort[k];
            int ia = candidateA[slot], ib = candidateB[slot], plane = candidatePlane[slot];
            // Merge walk over the previous (sorted) pairs: removed pairs, matching pair.
            while (oldIndex < old.Count && old.Keys[oldIndex] < key) { oldIndex++; statRemovedPairs++; }
            int previous = -1;
            if (oldIndex < old.Count && old.Keys[oldIndex] == key) previous = oldIndex++;
            else statNewPairs++;

            // Speculative margin: base distance plus the relative motion bound of the tick.
            float rvx = f[SoftBodyColumns.Vx][ib] - f[SoftBodyColumns.Vx][ia];
            float rvy = f[SoftBodyColumns.Vy][ib] - f[SoftBodyColumns.Vy][ia];
            float rvz = f[SoftBodyColumns.Vz][ib] - f[SoftBodyColumns.Vz][ia];
            float wa = SoftMath.Sqrt(f[SoftBodyColumns.Wx][ia] * f[SoftBodyColumns.Wx][ia] + f[SoftBodyColumns.Wy][ia] * f[SoftBodyColumns.Wy][ia] + f[SoftBodyColumns.Wz][ia] * f[SoftBodyColumns.Wz][ia]);
            float wb = SoftMath.Sqrt(f[SoftBodyColumns.Wx][ib] * f[SoftBodyColumns.Wx][ib] + f[SoftBodyColumns.Wy][ib] * f[SoftBodyColumns.Wy][ib] + f[SoftBodyColumns.Wz][ib] * f[SoftBodyColumns.Wz][ib]);
            float motion = (SoftMath.Sqrt(rvx * rvx + rvy * rvy + rvz * rvz) + wa * scratch.Radius[ia] + wb * scratch.Radius[ib]) * dt;
            float margin = SoftMath.Min(spec + motion, 1f);

            ref readonly SoftShapeInfo sb = ref scratch.Shape[ib];
            int reference = 0;
            if (plane >= 0)
            {
                SoftPlane p = planes[plane];
                if (sb.Kind == SoftShapeKind.Box) SoftCollide.PlaneBox(p.Normal, p.Offset, sb, margin, ref m);
                else SoftCollide.PlaneSphere(p.Normal, p.Offset, sb, margin, ref m);
            }
            else
            {
                ref readonly SoftShapeInfo sa = ref scratch.Shape[ia];
                if (sa.Kind == SoftShapeKind.Box && sb.Kind == SoftShapeKind.Box)
                {
                    SoftCollide.BoxBox(sa, sb, margin, ref m);
                    reference = m.Count > 0 && (m.Feature[0] & SoftCollide.FlagReferenceB) != 0 ? 2 : 1;
                }
                else if (sa.Kind == SoftShapeKind.Sphere && sb.Kind == SoftShapeKind.Sphere) SoftCollide.SphereSphere(sa, sb, margin, ref m);
                else if (sa.Kind == SoftShapeKind.Box) { SoftCollide.BoxSphere(sa, sb, true, margin, ref m); reference = 1; }
                else { SoftCollide.BoxSphere(sb, sa, false, margin, ref m); reference = 2; }
            }

            next.Keys[k] = key;
            next.PointCount[k] = (byte)m.Count;
            if (m.Count == 0) continue;

            float friction, restitution;
            if (plane >= 0)
            {
                SoftPlane p = planes[plane];
                friction = SoftMath.Sqrt(p.Material.Friction * f[SoftBodyColumns.Friction][ib]);
                restitution = SoftMath.Max(p.Material.Restitution, f[SoftBodyColumns.Restitution][ib]);
            }
            else
            {
                friction = SoftMath.Sqrt(f[SoftBodyColumns.Friction][ia] * f[SoftBodyColumns.Friction][ib]);
                restitution = SoftMath.Max(f[SoftBodyColumns.Restitution][ia], f[SoftBodyColumns.Restitution][ib]);
            }
            ref SoftSolverManifold sm = ref manifolds[manifoldCount++];
            sm.A = ia; sm.B = ib; sm.First = pointCount; sm.Count = m.Count; sm.Pair = k;
            sm.Nx = m.Normal.X; sm.Ny = m.Normal.Y; sm.Nz = m.Normal.Z;
            sm.Friction = friction; sm.Restitution = restitution;
            sm.Reference = reference;
            sm.BaseX = f[SoftBodyColumns.Px][ib] - f[SoftBodyColumns.Px][ia];
            sm.BaseY = f[SoftBodyColumns.Py][ib] - f[SoftBodyColumns.Py][ia];
            sm.BaseZ = f[SoftBodyColumns.Pz][ib] - f[SoftBodyColumns.Pz][ia];
            // Tangent basis: a fixed function of the normal.
            SoftVector3 nn = m.Normal;
            SoftVector3 t1 = SoftMath.Abs(nn.X) >= 0.57735f ? new SoftVector3(nn.Y, -nn.X, 0f) : new SoftVector3(0f, nn.Z, -nn.Y);
            t1 = t1.NormalizeOr(new SoftVector3(1f, 0f, 0f));
            SoftVector3 t2 = SoftVector3.Cross(nn, t1);
            sm.T1x = t1.X; sm.T1y = t1.Y; sm.T1z = t1.Z;
            sm.T2x = t2.X; sm.T2y = t2.Y; sm.T2z = t2.Z;
            for (int q = 0; q < m.Count; q++)
            {
                ref SoftSolverPoint sp = ref points[pointCount++];
                sp = default;
                SoftVector3 x = m.Point[q];
                sp.Feature = m.Feature[q];
                sp.RAx = x.X - f[SoftBodyColumns.Px][ia]; sp.RAy = x.Y - f[SoftBodyColumns.Py][ia]; sp.RAz = x.Z - f[SoftBodyColumns.Pz][ia];
                sp.RBx = x.X - f[SoftBodyColumns.Px][ib]; sp.RBy = x.Y - f[SoftBodyColumns.Py][ib]; sp.RBz = x.Z - f[SoftBodyColumns.Pz][ib];
                float s0 = m.Separation[q];
                sp.InitialSeparation = s0;
                sp.AdjustedSeparation = s0 - ((sp.RBx - sp.RAx) * nn.X + (sp.RBy - sp.RAy) * nn.Y + (sp.RBz - sp.RAz) * nn.Z);
                if (s0 > 0f) statSpeculative++;
                if (previous >= 0)
                {
                    int pc = old.PointCount[previous];
                    for (int r = 0; r < pc; r++)
                    {
                        ref readonly SoftStoredPoint op = ref old.Points[previous * 4 + r];
                        if (op.Feature != sp.Feature) continue;
                        sp.NormalImpulse = op.NormalImpulse;
                        sp.TangentImpulse1 = SoftVector3.Dot(op.FrictionImpulse, t1);
                        sp.TangentImpulse2 = SoftVector3.Dot(op.FrictionImpulse, t2);
                        statWarm++;
                        break;
                    }
                }
            }
        }
        while (oldIndex < old.Count) { oldIndex++; statRemovedPairs++; }
    }

    // ------------------------------------------------------------------ prepare

    private void Prepare(SoftBodyColumns b)
    {
        var f = b.F;
        var sc = scratch;
        float h = 1f / (settings.TickRate * settings.Substeps);
        Softness(settings.ContactHertz, h, out float biasRate, out float massScale, out float impulseScale);
        Softness(settings.ContactHertz * 2f, h, out float staticBias, out float staticMass, out float staticImpulse);
        float[] im = f[SoftBodyColumns.InvMass];
        for (int mi = 0; mi < manifoldCount; mi++)
        {
            ref SoftSolverManifold m = ref manifolds[mi];
            int a = m.A, bb = m.B;
            float ima = im[a], imb = im[bb];
            bool stat = ima == 0f || imb == 0f;
            m.BiasRate = stat ? staticBias : biasRate;
            m.MassScale = stat ? staticMass : massScale;
            m.ImpulseScale = stat ? staticImpulse : impulseScale;
            float nx = m.Nx, ny = m.Ny, nz = m.Nz;
            if (m.Reference != 0)
            {
                int r = m.Reference == 1 ? a : bb;
                m.NLx = sc.R00[r] * nx + sc.R10[r] * ny + sc.R20[r] * nz;
                m.NLy = sc.R01[r] * nx + sc.R11[r] * ny + sc.R21[r] * nz;
                m.NLz = sc.R02[r] * nx + sc.R12[r] * ny + sc.R22[r] * nz;
            }
            float vax = f[SoftBodyColumns.Vx][a], vay = f[SoftBodyColumns.Vy][a], vaz = f[SoftBodyColumns.Vz][a];
            float wax = f[SoftBodyColumns.Wx][a], way = f[SoftBodyColumns.Wy][a], waz = f[SoftBodyColumns.Wz][a];
            float vbx = f[SoftBodyColumns.Vx][bb], vby = f[SoftBodyColumns.Vy][bb], vbz = f[SoftBodyColumns.Vz][bb];
            float wbx = f[SoftBodyColumns.Wx][bb], wby = f[SoftBodyColumns.Wy][bb], wbz = f[SoftBodyColumns.Wz][bb];
            for (int k = m.First, end = m.First + m.Count; k < end; k++)
            {
                ref SoftSolverPoint p = ref points[k];
                // Body-space anchors for the depth update: Rᵀ r. With a turning normal the
                // anchors are the two surface points (midpoint ∓ s0/2 n), so the depth is
                // n(t)·(surface point of B − surface point of A).
                float half = m.Reference != 0 ? 0.5f * p.InitialSeparation : 0f;
                float qax = p.RAx - nx * half, qay = p.RAy - ny * half, qaz = p.RAz - nz * half;
                float qbx = p.RBx + nx * half, qby = p.RBy + ny * half, qbz = p.RBz + nz * half;
                p.LAx = sc.R00[a] * qax + sc.R10[a] * qay + sc.R20[a] * qaz;
                p.LAy = sc.R01[a] * qax + sc.R11[a] * qay + sc.R21[a] * qaz;
                p.LAz = sc.R02[a] * qax + sc.R12[a] * qay + sc.R22[a] * qaz;
                p.LBx = sc.R00[bb] * qbx + sc.R10[bb] * qby + sc.R20[bb] * qbz;
                p.LBy = sc.R01[bb] * qbx + sc.R11[bb] * qby + sc.R21[bb] * qbz;
                p.LBz = sc.R02[bb] * qbx + sc.R12[bb] * qby + sc.R22[bb] * qbz;
                p.NormalMass = EffectiveMass(a, bb, ima, imb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, nx, ny, nz);
                p.TangentMass1 = EffectiveMass(a, bb, ima, imb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, m.T1x, m.T1y, m.T1z);
                p.TangentMass2 = EffectiveMass(a, bb, ima, imb, p.RAx, p.RAy, p.RAz, p.RBx, p.RBy, p.RBz, m.T2x, m.T2y, m.T2z);
                float dvx = (vbx + (wby * p.RBz - wbz * p.RBy)) - (vax + (way * p.RAz - waz * p.RAy));
                float dvy = (vby + (wbz * p.RBx - wbx * p.RBz)) - (vay + (waz * p.RAx - wax * p.RAz));
                float dvz = (vbz + (wbx * p.RBy - wby * p.RBx)) - (vaz + (wax * p.RAy - way * p.RAx));
                p.RelativeVelocity = dvx * nx + dvy * ny + dvz * nz;
            }
        }
    }

    private float EffectiveMass(int a, int b, float ima, float imb, float rax, float ray, float raz, float rbx, float rby, float rbz, float dx, float dy, float dz)
    {
        var sc = scratch;
        // (r x d) for each side, then dᵀ(...)d through the world inverse inertia.
        float cax = ray * dz - raz * dy, cay = raz * dx - rax * dz, caz = rax * dy - ray * dx;
        float cbx = rby * dz - rbz * dy, cby = rbz * dx - rbx * dz, cbz = rbx * dy - rby * dx;
        float iax = sc.I00[a] * cax + sc.I01[a] * cay + sc.I02[a] * caz;
        float iay = sc.I01[a] * cax + sc.I11[a] * cay + sc.I12[a] * caz;
        float iaz = sc.I02[a] * cax + sc.I12[a] * cay + sc.I22[a] * caz;
        float ibx = sc.I00[b] * cbx + sc.I01[b] * cby + sc.I02[b] * cbz;
        float iby = sc.I01[b] * cbx + sc.I11[b] * cby + sc.I12[b] * cbz;
        float ibz = sc.I02[b] * cbx + sc.I12[b] * cby + sc.I22[b] * cbz;
        float k = ima + imb + (cax * iax + cay * iay + caz * iaz) + (cbx * ibx + cby * iby + cbz * ibz);
        return k > 0f ? 1f / k : 0f;
    }

    // Soft constraint coefficients from stiffness (Hz) and damping ratio for a substep h.
    private void Softness(float hertz, float h, out float biasRate, out float massScale, out float impulseScale)
    {
        float capped = SoftMath.Min(hertz, 0.25f / h);
        float zeta = settings.ContactDampingRatio;
        float omega = SoftMath.TwoPi * capped;
        float a1 = 2f * zeta + h * omega;
        float a2 = h * omega * a1;
        float a3 = 1f / (1f + a2);
        biasRate = omega / a1;
        massScale = a2 * a3;
        impulseScale = a3;
    }
}
