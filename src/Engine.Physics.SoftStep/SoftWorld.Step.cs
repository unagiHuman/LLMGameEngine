using System.Diagnostics;

namespace Engine.Physics.SoftStep;

public sealed partial class SoftWorld
{
    private int statRefits, statNewPairs, statRemovedPairs, statSpeculative, statWarm, statRefreshed;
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
        // Every dynamic body asleep: nothing can move or touch, and the full tick would give
        // the same state (spec §10.1). Only the tick advances.
        if (settings.SleepEnabled && !AnyAwakeDynamic(bodies)) return StepAllAsleep(t0);
        var b = working;
        b.CopyFrom(bodies);
        b.ClearWorldSlot();
        int n = b.Count;
        scratch.Reserve(b.Capacity);
        statRefits = statNewPairs = statRemovedPairs = statSpeculative = statWarm = statRefreshed = 0;
        statLinearClamps = statAngularClamps = statPositionClamps = 0;
        statMaxLinear = statMaxAngular = 0f;
        statWokenIslands = statSleptIslands = 0;

        float dt = 1f / settings.TickRate;
        BeginTick(b, n);
        long t1 = Stopwatch.GetTimestamp();
        int pairCount = BroadPhase(b, n, dt);
        long t2 = Stopwatch.GetTimestamp();
        // A contact (one point or more) between an awake and a sleeping body wakes the
        // sleeping island; the narrow phase is repeated until no island wakes (spec §10.1).
        while (true)
        {
            wakeCount = 0;
            NarrowPhase(b, pairCount, dt);
            if (wakeCount == 0) break;
            WakeMarked(b, n);
        }
        long t3 = Stopwatch.GetTimestamp();
        Prepare(b);
        long t4 = Stopwatch.GetTimestamp();

        int substeps = settings.Substeps;
        float h = dt / substeps;
        long integrateTicks = 0, solveTicks = 0, refreshTicks = 0;
        for (int s = 0; s < substeps; s++)
        {
            long a = Stopwatch.GetTimestamp();
            IntegrateVelocities(b, n, h);
            long c = Stopwatch.GetTimestamp();
            WarmStart(b);
            Solve(b, h, true);
            long d = Stopwatch.GetTimestamp();
            IntegratePositions(b, n, h);
            long e0 = Stopwatch.GetTimestamp();
            RefreshFastPairs(b, n, pairCount, SoftMath.Max(substeps - 1 - s, 1) * h, dt);
            long e = Stopwatch.GetTimestamp();
            refreshTicks += e - e0;
            Solve(b, h, false);
            long g = Stopwatch.GetTimestamp();
            integrateTicks += (c - a) + (e0 - d);
            solveTicks += (d - c) + (g - e);
        }
        long t5 = Stopwatch.GetTimestamp();
        ApplyRestitution(b);
        StoreImpulses();
        MeasurePenetration(b, out int carry, out float maxPenetration);
        ClearForces(b, n);
        int awake = settings.SleepEnabled ? UpdateSleep(b, n) : CountAwakeDynamic(b);
        if (!AllFinite(b, n))
            throw new SoftPhysicsException("SOFT_INTERNAL_NONFINITE", $"tick {tick + 1}: a non-finite body value appeared; the world keeps tick {tick}.");
        long t6 = Stopwatch.GetTimestamp();

        // Accept: swap the state copies and the contact sets.
        (bodies, working) = (working, bodies);
        (contacts, nextContacts) = (nextContacts, contacts);
        tick++;
        LastStatistics = new SoftStepStatistics(tick, n, pairCount, statNewPairs, statRemovedPairs, statRefits, manifoldCount, pointCount,
            statSpeculative, statWarm, statLinearClamps, statAngularClamps, statPositionClamps, carry, maxPenetration, statMaxLinear, statMaxAngular,
            t2 - t1, (t3 - t2) + refreshTicks, (t4 - t3) + (t1 - t0), solveTicks + (t6 - t5), integrateTicks, t6 - t0, statRefreshed, refreshTicks,
            awake, statWokenIslands, statSleptIslands);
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
            sc.Frozen[i] = (byte)(b.Static[i] | b.Asleep[i]);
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
        byte[] frozen = scratch.Frozen;
        for (int i = 0; i < n; i++)
        {
            if (frozen[i] != 0) continue;   // static or asleep: the fat box stays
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
            bool si = frozen[i] != 0;
            for (int oj = oi + 1; oj < n; oj++)
            {
                int j = order[oj];
                if (minX[j] > xi) break;
                if (si && frozen[j] != 0) continue;   // static/asleep pairs: carried below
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
                if (frozen[i] != 0) continue;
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
        // Pairs of two frozen bodies (asleep or static, or a plane and an asleep body) keep
        // their remembered contacts: merge them in from the last tick's list.
        if (settings.SleepEnabled) count = MergeCarriedPairs(b, n, count);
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
        if (pairManifold.Length < pairCount) pairManifold = new int[pairCount * 2];
        var old = contacts;
        int oldIndex = 0;
        float spec = settings.SpeculativeDistance;
        byte[] frozen = scratch.Frozen, asleep = b.Asleep;
        statNewPairs = statRemovedPairs = statWarm = statSpeculative = 0;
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

            if (frozen[ia] != 0 && frozen[ib] != 0)
            {
                // Both asleep or static: keep the remembered points as they are.
                int keep = previous >= 0 ? old.PointCount[previous] : 0;
                next.Keys[k] = key;
                next.PointCount[k] = (byte)keep;
                if (keep > 0) Array.Copy(old.Points, previous * 4, next.Points, k * 4, 4);
                pairManifold[k] = -1;
                continue;
            }

            float margin = SoftMath.Min(spec + PairMotion(f, ia, ib) * dt, 1f);
            int prefer = previous >= 0 && old.PointCount[previous] > 0 ? Preferred(old.Points[previous * 4].Feature) : -1;
            int reference = Collide(ia, ib, plane, margin, ref m, prefer);
            next.Keys[k] = key;
            next.PointCount[k] = (byte)m.Count;
            pairManifold[k] = -1;
            if (m.Count == 0) continue;
            if (asleep[ia] != 0) MarkWake(b.Island[ia]);
            if (asleep[ib] != 0) MarkWake(b.Island[ib]);

            int mi = manifoldCount++;
            pairManifold[k] = mi;
            FillManifold(f, mi, k, ia, ib, plane, ref m, reference);
            ref SoftSolverManifold sm = ref manifolds[mi];
            pointCount += m.Count;
            if (previous < 0) continue;
            // Warm start: impulses of the previous tick with the same feature id.
            SoftVector3 t1 = new(sm.T1x, sm.T1y, sm.T1z), t2 = new(sm.T2x, sm.T2y, sm.T2z);
            int pc = old.PointCount[previous];
            for (int q = 0; q < sm.Count; q++)
            {
                ref SoftSolverPoint sp = ref points[sm.First + q];
                for (int r = 0; r < pc; r++)
                {
                    ref readonly SoftStoredPoint op = ref old.Points[previous * 4 + r];
                    if (op.Feature != sp.Feature) continue;
                    sp.NormalImpulse = op.NormalImpulse;
                    sp.TangentImpulse1 = SoftVector3.Dot(op.FrictionImpulse, t1);
                    sp.TangentImpulse2 = SoftVector3.Dot(op.FrictionImpulse, t2);
                    if (sm.Anchored != 0 && op.HasAnchor != 0)
                    {
                        sp.FAx = op.AnchorA.X; sp.FAy = op.AnchorA.Y; sp.FAz = op.AnchorA.Z;
                        sp.FBx = op.AnchorB.X; sp.FBy = op.AnchorB.Y; sp.FBz = op.AnchorB.Z;
                    }
                    statWarm++;
                    break;
                }
            }
        }
        while (oldIndex < old.Count) { oldIndex++; statRemovedPairs++; }
    }

    // Relative motion bound of a pair per second: linear speed plus each ω × bounding radius.
    private float PairMotion(float[][] f, int ia, int ib)
    {
        float rvx = f[SoftBodyColumns.Vx][ib] - f[SoftBodyColumns.Vx][ia];
        float rvy = f[SoftBodyColumns.Vy][ib] - f[SoftBodyColumns.Vy][ia];
        float rvz = f[SoftBodyColumns.Vz][ib] - f[SoftBodyColumns.Vz][ia];
        return SoftMath.Sqrt(rvx * rvx + rvy * rvy + rvz * rvz) + AngularSweep(f, ia) + AngularSweep(f, ib);
    }

    private float AngularSweep(float[][] f, int i)
    {
        float wx = f[SoftBodyColumns.Wx][i], wy = f[SoftBodyColumns.Wy][i], wz = f[SoftBodyColumns.Wz][i];
        return SoftMath.Sqrt(wx * wx + wy * wy + wz * wz) * scratch.Radius[i];
    }

    // Contact manifold of one pair from scratch.Shape (start of tick or refreshed). Returns
    // the depth-update reference: 0 fixed normal, 1 turns with A, 2 turns with B.
    private static int Preferred(uint feature) =>
        (feature & SoftCollide.FlagEdge) != 0 ? -1 : (feature & SoftCollide.FlagReferenceB) != 0 ? 1 : 0;

    private int Collide(int ia, int ib, int plane, float margin, ref SoftManifoldOut m, int prefer)
    {
        ref readonly SoftShapeInfo sb = ref scratch.Shape[ib];
        if (plane >= 0)
        {
            SoftPlane p = planes[plane];
            if (sb.Kind == SoftShapeKind.Box) SoftCollide.PlaneBox(p.Normal, p.Offset, sb, margin, ref m);
            else SoftCollide.PlaneSphere(p.Normal, p.Offset, sb, margin, ref m);
            return 0;
        }
        ref readonly SoftShapeInfo sa = ref scratch.Shape[ia];
        if (sa.Kind == SoftShapeKind.Box && sb.Kind == SoftShapeKind.Box)
        {
            SoftCollide.BoxBox(sa, sb, margin, ref m, prefer);
            return m.Count > 0 && (m.Feature[0] & SoftCollide.FlagReferenceB) != 0 ? 2 : 1;
        }
        if (sa.Kind == SoftShapeKind.Sphere && sb.Kind == SoftShapeKind.Sphere) { SoftCollide.SphereSphere(sa, sb, margin, ref m); return 0; }
        if (sa.Kind == SoftShapeKind.Box) { SoftCollide.BoxSphere(sa, sb, true, margin, ref m); return 1; }
        SoftCollide.BoxSphere(sb, sa, false, margin, ref m);
        return 2;
    }

    // Writes manifold mi (points at mi * 4) from a collision result at the current positions.
    // The depth terms are relative to the current delta positions, so the same code serves
    // the start of the tick (delta 0) and a refresh within the substeps.
    private void FillManifold(float[][] f, int mi, int k, int ia, int ib, int plane, ref SoftManifoldOut m, int reference)
    {
        var sc = scratch;
        float friction, restitution, rolling;
        if (plane >= 0)
        {
            SoftPlane p = planes[plane];
            friction = SoftMath.Sqrt(p.Material.Friction * f[SoftBodyColumns.Friction][ib]);
            restitution = SoftMath.Max(p.Material.Restitution, f[SoftBodyColumns.Restitution][ib]);
            rolling = SoftMath.Max(p.Material.RollingResistance, f[SoftBodyColumns.RollingResistance][ib]);
        }
        else
        {
            friction = SoftMath.Sqrt(f[SoftBodyColumns.Friction][ia] * f[SoftBodyColumns.Friction][ib]);
            restitution = SoftMath.Max(f[SoftBodyColumns.Restitution][ia], f[SoftBodyColumns.Restitution][ib]);
            rolling = SoftMath.Max(f[SoftBodyColumns.RollingResistance][ia], f[SoftBodyColumns.RollingResistance][ib]);
        }
        ref SoftSolverManifold sm = ref manifolds[mi];
        sm.A = ia; sm.B = ib; sm.First = mi * 4; sm.Count = m.Count; sm.Pair = k;
        sm.Nx = m.Normal.X; sm.Ny = m.Normal.Y; sm.Nz = m.Normal.Z;
        sm.Friction = friction; sm.Restitution = restitution;
        sm.Reference = reference;
        sm.Anchored = sc.Shape[ib].Kind != SoftShapeKind.Sphere && (plane >= 0 || sc.Shape[ia].Kind != SoftShapeKind.Sphere) ? 1 : 0;
        // Rolling radius: the sphere's (the mean of both for two spheres).
        bool sphereA = plane < 0 && sc.Shape[ia].Kind == SoftShapeKind.Sphere, sphereB = sc.Shape[ib].Kind == SoftShapeKind.Sphere;
        sm.Rolling = sphereA || sphereB ? rolling : 0f;
        sm.RollRadius = sphereA && sphereB ? 0.5f * (sc.Radius[ia] + sc.Radius[ib]) : sphereA ? sc.Radius[ia] : sphereB ? sc.Radius[ib] : 0f;
        sm.RollImpulse1 = 0f; sm.RollImpulse2 = 0f;
        float ddx = sc.Dx[ib] - sc.Dx[ia], ddy = sc.Dy[ib] - sc.Dy[ia], ddz = sc.Dz[ib] - sc.Dz[ia];
        sm.BaseX = (f[SoftBodyColumns.Px][ib] - f[SoftBodyColumns.Px][ia]) - ddx;
        sm.BaseY = (f[SoftBodyColumns.Py][ib] - f[SoftBodyColumns.Py][ia]) - ddy;
        sm.BaseZ = (f[SoftBodyColumns.Pz][ib] - f[SoftBodyColumns.Pz][ia]) - ddz;
        // Tangent basis: a fixed function of the normal.
        SoftVector3 nn = m.Normal;
        SoftVector3 t1 = SoftMath.Abs(nn.X) >= 0.57735f ? new SoftVector3(nn.Y, -nn.X, 0f) : new SoftVector3(0f, nn.Z, -nn.Y);
        t1 = t1.NormalizeOr(new SoftVector3(1f, 0f, 0f));
        SoftVector3 t2 = SoftVector3.Cross(nn, t1);
        sm.T1x = t1.X; sm.T1y = t1.Y; sm.T1z = t1.Z;
        sm.T2x = t2.X; sm.T2y = t2.Y; sm.T2z = t2.Z;
        for (int q = 0; q < m.Count; q++)
        {
            ref SoftSolverPoint sp = ref points[sm.First + q];
            sp = default;
            SoftVector3 x = m.Point[q];
            sp.Feature = m.Feature[q];
            sp.RAx = x.X - f[SoftBodyColumns.Px][ia]; sp.RAy = x.Y - f[SoftBodyColumns.Py][ia]; sp.RAz = x.Z - f[SoftBodyColumns.Pz][ia];
            sp.RBx = x.X - f[SoftBodyColumns.Px][ib]; sp.RBy = x.Y - f[SoftBodyColumns.Py][ib]; sp.RBz = x.Z - f[SoftBodyColumns.Pz][ib];
            // Friction anchors: the point in both body spaces (replaced by remembered ones).
            sp.FAx = sc.R00[ia] * sp.RAx + sc.R10[ia] * sp.RAy + sc.R20[ia] * sp.RAz;
            sp.FAy = sc.R01[ia] * sp.RAx + sc.R11[ia] * sp.RAy + sc.R21[ia] * sp.RAz;
            sp.FAz = sc.R02[ia] * sp.RAx + sc.R12[ia] * sp.RAy + sc.R22[ia] * sp.RAz;
            sp.FBx = sc.R00[ib] * sp.RBx + sc.R10[ib] * sp.RBy + sc.R20[ib] * sp.RBz;
            sp.FBy = sc.R01[ib] * sp.RBx + sc.R11[ib] * sp.RBy + sc.R21[ib] * sp.RBz;
            sp.FBz = sc.R02[ib] * sp.RBx + sc.R12[ib] * sp.RBy + sc.R22[ib] * sp.RBz;
            float s0 = m.Separation[q];
            sp.InitialSeparation = s0;
            sp.AdjustedSeparation = s0 - ((ddx + sp.RBx - sp.RAx) * nn.X + (ddy + sp.RBy - sp.RAy) * nn.Y + (ddz + sp.RBz - sp.RAz) * nn.Z);
            if (s0 > 0f) statSpeculative++;
        }
    }

    // Mid-tick refresh (spec §2): after the positions of every substep, pairs whose
    // relative motion (linear speed plus rotation sweep) exceeds ContactRefreshDistance per
    // tick get a new manifold from the current poses, so a corner that turns or slides in
    // during the tick has a point. Impulses carry over by feature id. Pairs are visited in
    // key order; new manifolds are appended.
    private void RefreshFastPairs(SoftBodyColumns b, int n, int pairCount, float remaining, float dt)
    {
        var f = b.F;
        var sc = scratch;
        float limit = settings.ContactRefreshDistance;
        float spec = settings.SpeculativeDistance;
        // Current shapes (positions and rotations of this substep).
        for (int i = 0; i < n; i++)
        {
            if (b.Static[i] != 0) continue;
            ref SoftShapeInfo s = ref sc.Shape[i];
            s.Center = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
            s.Rotation = new SoftMatrix3(sc.R00[i], sc.R01[i], sc.R02[i], sc.R10[i], sc.R11[i], sc.R12[i], sc.R20[i], sc.R21[i], sc.R22[i]);
        }
        Span<SoftSolverPoint> keep = stackalloc SoftSolverPoint[4];
        float keepRollZ = 0f;
        Span<SoftVector3> keepFriction = stackalloc SoftVector3[4];
        SoftManifoldOut m = default;
        var next = nextContacts;
        for (int k = 0; k < pairCount; k++)
        {
            int slot = candidateSort[k];
            int ia = candidateA[slot], ib = candidateB[slot], plane = candidatePlane[slot];
            // A pair with a sleeping body has no points (it would have woken): it waits for
            // the next tick's narrow phase rather than pushing a sleeping body mid-tick.
            if (b.Asleep[ia] != 0 || b.Asleep[ib] != 0) continue;
            float sweep = PairMotion(f, ia, ib) * dt;
            if (!(sweep > limit) && limit != 0f) continue;
            float margin = SoftMath.Min(spec + PairMotion(f, ia, ib) * remaining, 1f);
            int mi = pairManifold[k];
            int prefer = mi >= 0 && manifolds[mi].Count > 0 ? Preferred(points[manifolds[mi].First].Feature) : -1;
            int reference = Collide(ia, ib, plane, margin, ref m, prefer);
            int kept = 0;
            float roll1 = 0f, roll2 = 0f; keepRollZ = 0f;
            if (mi >= 0)
            {
                ref SoftSolverManifold old = ref manifolds[mi];
                kept = old.Count;
                roll1 = old.RollImpulse1; roll2 = old.RollImpulse2;
                // Keep the world angular impulse through the new tangents.
                float lx = old.T1x * roll1 + old.T2x * roll2, ly = old.T1y * roll1 + old.T2y * roll2, lz = old.T1z * roll1 + old.T2z * roll2;
                roll1 = lx; roll2 = ly; keepRollZ = lz;
                for (int q = 0; q < kept; q++)
                {
                    keep[q] = points[old.First + q];
                    keepFriction[q] = new SoftVector3(
                        old.T1x * keep[q].TangentImpulse1 + old.T2x * keep[q].TangentImpulse2,
                        old.T1y * keep[q].TangentImpulse1 + old.T2y * keep[q].TangentImpulse2,
                        old.T1z * keep[q].TangentImpulse1 + old.T2z * keep[q].TangentImpulse2);
                }
                pointCount -= kept;
            }
            else
            {
                if (m.Count == 0) continue;
                mi = manifoldCount++;
                pairManifold[k] = mi;
            }
            statRefreshed++;
            next.PointCount[k] = (byte)m.Count;
            if (m.Count == 0) { manifolds[mi].Count = 0; continue; }
            FillManifold(f, mi, k, ia, ib, plane, ref m, reference);
            ref SoftSolverManifold sm = ref manifolds[mi];
            pointCount += m.Count;
            SoftVector3 t1 = new(sm.T1x, sm.T1y, sm.T1z), t2 = new(sm.T2x, sm.T2y, sm.T2z);
            PrepareManifold(f, mi);
            sm.RollImpulse1 = roll1 * sm.T1x + roll2 * sm.T1y + keepRollZ * sm.T1z;
            sm.RollImpulse2 = roll1 * sm.T2x + roll2 * sm.T2y + keepRollZ * sm.T2z;
            keepRollZ = 0f;
            for (int q = 0; q < sm.Count; q++)
            {
                ref SoftSolverPoint sp = ref points[sm.First + q];
                for (int r = 0; r < kept; r++)
                {
                    if (keep[r].Feature != sp.Feature) continue;
                    sp.NormalImpulse = keep[r].NormalImpulse;
                    sp.TangentImpulse1 = SoftVector3.Dot(keepFriction[r], t1);
                    sp.TangentImpulse2 = SoftVector3.Dot(keepFriction[r], t2);
                    sp.MaxNormalImpulse = keep[r].MaxNormalImpulse;
                    sp.RelativeVelocity = keep[r].RelativeVelocity;   // approach speed before the impact (restitution)
                    sp.FAx = keep[r].FAx; sp.FAy = keep[r].FAy; sp.FAz = keep[r].FAz;
                    sp.FBx = keep[r].FBx; sp.FBy = keep[r].FBy; sp.FBz = keep[r].FBz;
                    sp.Slipped = keep[r].Slipped;
                    break;
                }
            }
        }
    }

    // ------------------------------------------------------------------ prepare

    private void Prepare(SoftBodyColumns b)
    {
        var f = b.F;
        float h = 1f / (settings.TickRate * settings.Substeps);
        Softness(settings.ContactHertz, h, out softBias, out softMass, out softImpulse);
        Softness(settings.ContactHertz * 2f, h, out staticBias, out staticMass, out staticImpulse);
        for (int mi = 0; mi < manifoldCount; mi++) PrepareManifold(f, mi);
    }

    private void PrepareManifold(float[][] f, int mi)
    {
        var sc = scratch;
        float[] im = f[SoftBodyColumns.InvMass];
        ref SoftSolverManifold m = ref manifolds[mi];
        int a = m.A, bb = m.B;
        float ima = im[a], imb = im[bb];
        bool stat = ima == 0f || imb == 0f;
        m.BiasRate = stat ? staticBias : softBias;
        m.MassScale = stat ? staticMass : softMass;
        m.ImpulseScale = stat ? staticImpulse : softImpulse;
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
        if (m.Rolling > 0f)
        {
            m.RollMass1 = AngularMass(a, bb, m.T1x, m.T1y, m.T1z);
            m.RollMass2 = AngularMass(a, bb, m.T2x, m.T2y, m.T2z);
        }
        if (m.Count >= 2)
        {
            float cax = 0f, cay = 0f, caz = 0f, cbx = 0f, cby = 0f, cbz = 0f;
            for (int k = m.First, end = m.First + m.Count; k < end; k++)
            {
                ref SoftSolverPoint p = ref points[k];
                cax += p.RAx; cay += p.RAy; caz += p.RAz; cbx += p.RBx; cby += p.RBy; cbz += p.RBz;
            }
            float inv = 1f / m.Count;
            m.CAx = cax * inv; m.CAy = cay * inv; m.CAz = caz * inv; m.CBx = cbx * inv; m.CBy = cby * inv; m.CBz = cbz * inv;
            m.CentroidMass = EffectiveMass(a, bb, ima, imb, m.CAx, m.CAy, m.CAz, m.CBx, m.CBy, m.CBz, nx, ny, nz);
        }
    }

    // 1 / (t (IA^-1 + IB^-1) t): angular mass about the axis t.
    private float AngularMass(int a, int b, float tx, float ty, float tz)
    {
        var sc = scratch;
        float ia = tx * (sc.I00[a] * tx + sc.I01[a] * ty + sc.I02[a] * tz) + ty * (sc.I01[a] * tx + sc.I11[a] * ty + sc.I12[a] * tz) + tz * (sc.I02[a] * tx + sc.I12[a] * ty + sc.I22[a] * tz);
        float ib = tx * (sc.I00[b] * tx + sc.I01[b] * ty + sc.I02[b] * tz) + ty * (sc.I01[b] * tx + sc.I11[b] * ty + sc.I12[b] * tz) + tz * (sc.I02[b] * tx + sc.I12[b] * ty + sc.I22[b] * tz);
        float k = ia + ib;
        return k > 0f ? 1f / k : 0f;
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
