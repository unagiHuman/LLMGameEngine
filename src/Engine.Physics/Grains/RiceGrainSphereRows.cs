using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // Sphere normal impulses pass through COM. No angular Jacobians or responses
    // belong in the frequently visited normal row; friction keeps its full rows.
    private struct GrainSphereNormalRow
    {
        internal int A, B;
        internal GrainVector Direction, WallVelocity;
        internal long TargetRaw, ImpulseRaw, InverseMassRaw;
        internal bool Prepared;
        // Fills the existing trailing alignment space; the friend Probe checks
        // the managed row size. Zero means no position-owned pair gap.
        internal int GapEpoch;
    }
    private GrainSphereNormalRow[] sphereNormalRows = [];
    private int[] sphereFrictionRows = [];
    private int sphereFrictionCount;
    private long sphereFrictionRosterRows, sphereFrictionSolveRows;

    private void InitializeSphereNormalRows()
    {
        sphereNormalRows = new GrainSphereNormalRow[PersistentContactCapacity];
        sphereFrictionRows = new int[PersistentContactCapacity];
        InitializeAdaptiveGeometry();
    }

    private static long SphereGapSpeedScale(GrainScalar dt)
        => dt.Raw > 0 && dt.Raw <= S && (dt.Raw & (dt.Raw - 1)) == 0 ? S / dt.Raw : 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static GrainScalar SphereGapTarget(long gap, GrainScalar dt, long speedScale)
        // S/dt is integral for the CCD dyadic intervals: no quotient remainder
        // or rounding exists. Keep the general arithmetic for any other dt.
        => speedScale != 0 && gap <= long.MaxValue / S ? F(checked(-gap * speedScale)) : -F(gap) / dt;

    private void PrepareSphereCcdRows(GrainBowlPose pose, GrainScalar dt)
    {
        if (SolverMode == RiceSolverMode.SphereAdaptive)
        {
            adaptiveSupportCacheValid = false;
            adaptiveSupportTopologyValid = false;
        }
        var ratio = workingPersistentStepRaw == 0 ? GrainScalar.Zero : dt / F(workingPersistentStepRaw);
        var response = F(1024 * S) / (F(2 * S) + dt * F(1024 * S));
        long speedScale = SphereGapSpeedScale(dt);
        for (int at = 0; at < activePersistentCount; at++)
            PrepareSphereCcdRow(activePersistent[at], pose, dt, ratio, response, speedScale);
    }

    private void PrepareSphereCcdRow(int index, GrainBowlPose pose, GrainScalar dt,
        GrainScalar ratio, GrainScalar response, long speedScale)
    {
        // Row data and its derived support cutoff are refreshed together at
        // the next support gate; full preparation forces a dense first pass.
        if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportDirty[index] = true;
        ref var contact = ref workingPersistentContacts[index];
        ref var row = ref sphereNormalRows[index]; ref var plane = ref contactPlanes[index];
        // Slot identities can differ after the accepted roster is reseeded.
        // Keep the old coefficient/friction reset rule, invalidating only gap.
        if (row.A != contact.A || row.B != contact.B) row.GapEpoch = 0;
        if (row.Direction != contact.Normal || (row.B >= 0) != (contact.B >= 0))
        {
            var arm = contact.Normal * F(Radius);
            plane = new() { ArmA = arm, ArmB = contact.B >= 0 ? -arm : default, Normal = contact.Normal };
            row = new() { Direction = contact.Normal };
            tangentVelocity0[index] = tangentVelocity1[index] = default;
            frictionPrepared[index] = false;
        }
        plane.A = row.A = contact.A; plane.B = row.B = contact.B;
        long gap = SolverMode == RiceSolverMode.SphereAdaptive && contact.B >= 0
            ? AdaptiveSpherePairGap(index, pose, ref contact, ref row, plane.ArmA, plane.ArmB, true)
            : PersistentSphereGap(ref contact, pose, plane.ArmA, plane.ArmB, true, out row.WallVelocity);
        persistentGaps[index] = gap;
        row.TargetRaw = gap > 0 ? SphereGapTarget(gap, dt, speedScale).Raw
            : (-F(Math.Min(0, gap + PositionSlop)) * response).Raw;
        // The saved normal is already bounded; retain the explicit clamp.
        row.ImpulseRaw = Math.Clamp(ratio.Raw == 0 ? 0 : ratio.Raw == S ? contact.NormalImpulse
            : (F(contact.NormalImpulse) * ratio).Raw, 0, 512 * S);
        if (gap > PositionSlop || ratio.Raw == 0)
            tangentVelocity0[index].Impulse = tangentVelocity1[index].Impulse = GrainScalar.Zero;
        else if (ratio.Raw == S)
        {
            tangentVelocity0[index].Impulse = F(contact.TangentImpulse0);
            tangentVelocity1[index].Impulse = F(contact.TangentImpulse1);
        }
        else
        {
            tangentVelocity0[index].Impulse = F(contact.TangentImpulse0) * ratio;
            tangentVelocity1[index].Impulse = F(contact.TangentImpulse1) * ratio;
        }
        ClampSphereCcdFriction(index);
        if (row.ImpulseRaw != 0)
        {
            if (EnsureSphereNormalPrepared(ref row) && SolverMode == RiceSolverMode.SphereAdaptive)
                adaptiveNormalMassFastRows++;
            ApplySphereNormal(ref row, F(row.ImpulseRaw)); warmStartedContacts++;
        }
        if (tangentVelocity0[index].Impulse.Raw != 0 || tangentVelocity1[index].Impulse.Raw != 0) EnsurePersistentFriction(index);
        if (tangentVelocity0[index].Impulse.Raw != 0) ApplySphereFrictionPrepared(row.A, row.B, ref tangentVelocity0[index], tangentVelocity0[index].Impulse);
        if (tangentVelocity1[index].Impulse.Raw != 0) ApplySphereFrictionPrepared(row.A, row.B, ref tangentVelocity1[index], tangentVelocity1[index].Impulse);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool EnsureSphereNormalPrepared(ref GrainSphereNormalRow row)
    {
        if (row.Prepared) return false;
        long norm = GrainVector.Dot(row.Direction, row.Direction).Raw;
        var denominator = F(row.B >= 0 ? 2 * S : S) * F(norm);
        bool bounded = norm >= S - 32 && norm <= S + 32;
        // For n=S+d, S*S/n = S-d+d*d/(S+d). In this range the
        // nonnegative remainder is <1/2. Pair mass halves that value: an
        // odd d lies just above a half tie and therefore rounds upward.
        // Keep the original checked Dot and denominator before this choice.
        row.InverseMassRaw = bounded ? row.B >= 0 ? (2 * S - norm + 1) / 2 : 2 * S - norm
            : (GrainScalar.One / denominator).Raw;
        row.Prepared = true;
        return bounded;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ApplySphereNormal(ref GrainSphereNormalRow row, GrainScalar change)
    {
        var linear = row.Direction * change;
        candidateVelocity[row.A] -= linear;
        if (row.B >= 0) candidateVelocity[row.B] += linear;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ApplySphereFrictionPrepared(int a, int b, ref GrainVelocityAxis row, GrainScalar change)
    {
        // SphereFrictionAxis gives B=-A and RNE(-x)=-RNE(x). Reuse those rounded
        // products without combining impulses or recomputing angular velocity.
        // Retain the old B-side overflow if an unrounded A product is Int64.Min.
        var linear = row.Direction * change;
        candidateVelocity[a] -= linear;
        var angular = SphereFrictionProduct(row.JacobianA, change, out bool angularOverflow);
        candidateMomentum[a] -= angular;
        var response = SphereFrictionProduct(row.ResponseA, change, out bool responseOverflow);
        solverOmega[a] -= response;
        if (b >= 0)
        {
            candidateVelocity[b] += linear;
            if (angularOverflow) throw new OverflowException();
            candidateMomentum[b] -= angular;
            if (responseOverflow) throw new OverflowException();
            solverOmega[b] -= response;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static GrainVector SphereFrictionProduct(GrainVector vector, GrainScalar change, out bool negationOverflow)
    {
        long x = checked(vector.XRaw * change.Raw), y = checked(vector.YRaw * change.Raw), z = checked(vector.ZRaw * change.Raw);
        negationOverflow = x == long.MinValue || y == long.MinValue || z == long.MinValue;
        return new(GrainScalar.Round(x), GrainScalar.Round(y), GrainScalar.Round(z));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SolveSphereNormal(int index, GrainScalar mass, bool soft)
    {
        ref var row = ref sphereNormalRows[index]; var old = F(row.ImpulseRaw);
        var correction = F(row.TargetRaw) - GrainVector.Dot(
            (row.B >= 0 ? candidateVelocity[row.B] : row.WallVelocity) - candidateVelocity[row.A], row.Direction);
        if (old.Raw == 0 && correction.Raw <= 0) { velocitySolveCount++; return; }
        if (EnsureSphereNormalPrepared(ref row) && SolverMode == RiceSolverMode.SphereAdaptive)
            adaptiveNormalMassFastRows++;
        var inverseMass = F(row.InverseMassRaw);
        // Preserve the two rounded products on the soft branch. The hard and
        // positive-gap branch has m=One, so the removed products are identities.
        var value = soft && persistentGaps[index] <= 0
            ? old + mass * inverseMass * correction - (GrainScalar.One - mass) * old
            : old + inverseMass * correction;
        row.ImpulseRaw = Math.Clamp(value.Raw, 0, 512 * S);
        var change = F(row.ImpulseRaw) - old;
        if (change.Raw != 0) ApplySphereNormal(ref row, change);
        velocitySolveCount++;
    }

    private void SolveSphereCcdNormals(GrainScalar dt)
    {
        var a = dt * F(1024 * S); var mass = a * (F(2 * S) + a);
        mass /= GrainScalar.One + mass;
        sphereFrictionCount = 0;
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; SolveSphereNormal(index, mass, true);
            // Later normal rows change velocity, but cannot change this row's
            // impulse, gap or tangential warm values. Collect the exact friction
            // subset here, retaining the canonical order of the normal pass.
            sphereFrictionRosterRows++;
            if (tangentVelocity0[index].Impulse.Raw != 0 || tangentVelocity1[index].Impulse.Raw != 0
                || sphereNormalRows[index].ImpulseRaw != 0 && persistentGaps[index] <= PositionSlop)
                sphereFrictionRows[sphereFrictionCount++] = index;
        }
    }

    private void ClampSphereCcdFriction(int index)
    {
        ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
        if (t0.Impulse.Raw == 0 && t1.Impulse.Raw == 0) return;
        long cap = (F(sphereNormalRows[index].ImpulseRaw) * F(3 * S / 10)).Raw;
        ulong square = checked((ulong)checked(t0.Impulse.Raw * t0.Impulse.Raw + t1.Impulse.Raw * t1.Impulse.Raw));
        if (square > (ulong)(cap * cap))
        {
            long length = GrainVector.Root(square) + 1;
            t0.Impulse = F(ScaleSphereFriction(t0.Impulse.Raw, cap, length));
            t1.Impulse = F(ScaleSphereFriction(t1.Impulse.Raw, cap, length));
        }
    }

    private void SolveSphereCcdFriction()
    {
        for (int at = 0; at < sphereFrictionCount; at++)
        {
            sphereFrictionSolveRows++;
            SolveSphereCcdFrictionRow(sphereFrictionRows[at]);
        }
    }

    private void SolveSphereCcdFrictionRow(int index)
    {
        ref var normal = ref sphereNormalRows[index];
        ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
        var old0 = t0.Impulse; var old1 = t1.Impulse;
        if (normal.ImpulseRaw == 0 && old0.Raw == 0 && old1.Raw == 0) return;
        if (persistentGaps[index] > PositionSlop && old0.Raw == 0 && old1.Raw == 0) return;
        EnsurePersistentFriction(index);
        if (persistentGaps[index] <= PositionSlop)
        {
            // Both axes read the same linear velocity before either impulse
            // is applied. Keep t0's checked update before evaluating t1.
            var relative = (normal.B >= 0 ? candidateVelocity[normal.B] : normal.WallVelocity) - candidateVelocity[normal.A];
            t0.Impulse -= SphereFrictionRelativeSpeed(normal.A, normal.B, relative, ref t0) * t0.InverseMass;
            t1.Impulse -= SphereFrictionRelativeSpeed(normal.A, normal.B, relative, ref t1) * t1.InverseMass;
            if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveFrictionLinearReuses++;
            ClampSphereCcdFriction(index);
        }
        else t0.Impulse = t1.Impulse = GrainScalar.Zero;
        var change = t0.Impulse - old0; if (change.Raw != 0) ApplySphereFrictionPrepared(normal.A, normal.B, ref t0, change);
        change = t1.Impulse - old1; if (change.Raw != 0) ApplySphereFrictionPrepared(normal.A, normal.B, ref t1, change);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private GrainScalar SphereFrictionRelativeSpeed(int a, int b, GrainVector relative, ref GrainVelocityAxis row)
        => GrainVector.Dot(relative, row.Direction)
            + (b >= 0 ? GrainVector.Dot(solverOmega[b], row.JacobianB) : GrainScalar.Zero)
            - GrainVector.Dot(solverOmega[a], row.JacobianA);

    private void RelaxSphereCcdRows(GrainBowlPose pose, GrainScalar dt)
    {
        long speedScale = SphereGapSpeedScale(dt);
        // Normal solves change velocity only. COM, pose and normal stay fixed,
        // so preparing each gap immediately before its solve preserves ordering.
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var contact = ref workingPersistentContacts[index];
            ref var row = ref sphereNormalRows[index]; ref var plane = ref contactPlanes[index];
            long gap = SolverMode == RiceSolverMode.SphereAdaptive && contact.B >= 0
                ? AdaptiveSpherePairGap(index, pose, ref contact, ref row, plane.ArmA, plane.ArmB, false)
                : PersistentSphereGap(ref contact, pose, plane.ArmA, plane.ArmB, false, out row.WallVelocity);
            persistentGaps[index] = gap;
            row.TargetRaw = gap > 0 ? SphereGapTarget(gap, dt, speedScale).Raw : 0;
            SolveSphereNormal(index, GrainScalar.One, false);
        }
        // Friction still follows ALL normal solves. Saving a row's warm values
        // cannot affect later clamps, which read body velocity and numeric rows.
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var row = ref sphereNormalRows[index];
            ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
            var old0 = t0.Impulse; var old1 = t1.Impulse;
            if (old0.Raw != 0 || old1.Raw != 0)
            {
                if (persistentGaps[index] > PositionSlop) t0.Impulse = t1.Impulse = GrainScalar.Zero;
                else ClampSphereCcdFriction(index);
                var change0 = t0.Impulse - old0; var change1 = t1.Impulse - old1;
                if (change0.Raw != 0 || change1.Raw != 0)
                {
                    EnsurePersistentFriction(index);
                    if (change0.Raw != 0) ApplySphereFrictionPrepared(row.A, row.B, ref t0, change0);
                    if (change1.Raw != 0) ApplySphereFrictionPrepared(row.A, row.B, ref t1, change1);
                }
            }
            ref var contact = ref workingPersistentContacts[index];
            contact.NormalImpulse = row.ImpulseRaw;
            contact.TangentImpulse0 = t0.Impulse.Raw; contact.TangentImpulse1 = t1.Impulse.Raw;
        }
        workingPersistentStepRaw = dt.Raw;
    }
}
