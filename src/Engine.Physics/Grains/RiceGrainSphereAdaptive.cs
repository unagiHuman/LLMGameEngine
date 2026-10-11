namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private GrainScalar adaptiveDiscoveryStep;
    private GrainBowlPose adaptiveDiscoveryEndPose;
    private long adaptiveDiscoveryCurve;
    private GrainPersistentContact[] adaptiveTrialWarm = [];
    private int adaptiveTrialWarmCount;

    private int[] adaptiveNewRows = [];
    private long adaptiveFutureRows, adaptiveLocalUpdates;

    private bool AdaptiveFutureImpact(GrainVector delta, GrainVector move)
    {
        long distance = Manhattan(move);
        if (distance + 64 < S / 10) return false;
        // The old lower bound subtracts ceil(|move|/S)+4 from a floored
        // distance. L1 bounds |move|; one separated coordinate can reject
        // that same neighborhood before the Int128 closest-point division.
        long threshold = 2 * Radius + 16 + (distance + S - 1) / S + 5;
        var end = delta + move;
        if (Math.Min(delta.XRaw, end.XRaw) > threshold || Math.Max(delta.XRaw, end.XRaw) < -threshold
            || Math.Min(delta.YRaw, end.YRaw) > threshold || Math.Max(delta.YRaw, end.YRaw) < -threshold
            || Math.Min(delta.ZRaw, end.ZRaw) > threshold || Math.Max(delta.ZRaw, end.ZRaw) < -threshold) return false;
        return SphereSweepDistanceLower(delta, move) <= 2 * Radius + 16;
    }

    private bool AdaptiveFuturePairNeedsPreparation(int a, int b, GrainScalar dt, int knownSlot = -2, bool currentChecked = false)
    {
        int slot = knownSlot == -2 ? FindPersistent(a, b, 0) : knownSlot;
        if (slot >= 0 && activePersistentFlags[slot]) return false;
        var delta = candidatePosition[b] - candidatePosition[a];
        long reach = 2 * Radius + S / 10;
        if (!currentChecked && Math.Abs(delta.XRaw) <= reach + 4 && Math.Abs(delta.YRaw) <= reach + 4 && Math.Abs(delta.ZRaw) <= reach + 4
            && (Squared(delta) <= (ulong)(reach * reach) || slot >= 0 && PersistentPairDriftValid(slot, delta))) return true;
        var move = (candidateVelocity[b] - candidateVelocity[a]) * dt;
        return AdaptiveFutureImpact(delta, move);
    }

    private bool PrepareAdaptiveFutureRows(GrainBowlPose pose, GrainScalar dt, ref int tests)
    {
        long profile = ProfileStamp();
        UpdateAdaptivePendingMovement(dt);
        if (!adaptiveMappingValid || adaptiveMappingRevision != pairRevision) SyncAdaptivePairMapping();
        int count = 0;
        for (int p = 0; p < pairCount; p++)
        {
            var (a, b) = pairs[p];
            int slot = adaptivePairMapping[p]; ref var pair = ref adaptivePairSlots[slot];
            if (pair.State == AdaptivePairState.Separated
                && checked(adaptiveMovementClocks[a] + adaptivePendingMovement[a]) < pair.ExpiryA
                && checked(adaptiveMovementClocks[b] + adaptivePendingMovement[b]) < pair.ExpiryB) continue;
            if (!AdaptiveFuturePairNeedsPreparation(a, b, dt, pair.ContactSlot,
                currentChecked: pair.State != AdaptivePairState.Unknown)) continue;
            int knownSlot = pair.ContactSlot == -2 ? FindPersistent(a, b, 0) : pair.ContactSlot;
            var delta = candidatePosition[b] - candidatePosition[a];
            pair.ContactSlot = AppendPersistentPair(a, b, 0, candidatePosition[a], candidatePosition[b], delta, knownSlot);
            SetAdaptiveActive(slot, AdaptivePairState.Active);
            adaptiveNewRows[count++] = pair.ContactSlot;
            adaptivePairRechecks++; manifoldRefreshes++; tests++;
        }
        if (count == 0)
        {
            long elapsed = ProfileElapsed(profile);
            profilingPreparation += elapsed; profilingContactDiscovery += elapsed;
            return false;
        }
        adaptiveFutureRows += count; adaptiveLocalUpdates++;
        Array.Sort(adaptiveNewRows, 0, count, persistentActiveComparer);
        OrderSphereActiveContacts();
        long discovery = ProfileElapsed(profile);
        profilingPreparation += discovery; profilingContactDiscovery += discovery;
        profile = ProfileStamp();
        var ratio = workingPersistentStepRaw == 0 ? GrainScalar.Zero : dt / F(workingPersistentStepRaw);
        var response = F(1024 * S) / (F(2 * S) + dt * F(1024 * S));
        long speedScale = SphereGapSpeedScale(dt);
        for (int at = 0; at < count; at++)
            PrepareSphereCcdRow(adaptiveNewRows[at], pose, dt, ratio, response, speedScale);
        long preparation = ProfileElapsed(profile);
        profilingPreparation += preparation; profilingContactRows += preparation;
        profile = ProfileStamp();
        for (int at = 0; at < count; at++)
        {
            int index = adaptiveNewRows[at];
            SolveSphereNormal(index, GrainScalar.One, false);
            SolveSphereCcdFrictionRow(index);
        }
        SolveAdaptiveSupport(dt);
        profilingVelocity += ProfileElapsed(profile);
        return true;
    }

    private void SolveAdaptiveSupport(GrainScalar dt)
    {
        // Propagate dangerous closing support with compact normal rows, without
        // repeating discovery, friction preparation or body integration.
        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            for (int at = 0; at < activePersistentCount; at++)
            {
                adaptiveSupportRowChecks++;
                int index = activePersistent[at]; ref var row = ref sphereNormalRows[index];
                long speed = GrainVector.Dot((row.B >= 0 ? candidateVelocity[row.B] : row.WallVelocity)
                    - candidateVelocity[row.A], row.Direction).Raw;
                if (speed >= row.TargetRaw
                    || checked(persistentGaps[index] + (F(speed) * dt).Raw) >= -InternalDepth / 2) continue;
                long before = row.ImpulseRaw;
                SolveSphereNormal(index, GrainScalar.One, false);
                adaptiveSupportSolves++;
                changed |= row.ImpulseRaw != before;
            }
            // These corrections only increase normal support, so the existing
            // tangent impulses remain inside its Coulomb circle. End relaxation
            // still removes bias energy and clamps against the relaxed support.
            if (!changed) break;
        }
    }

    private void BackupAdaptiveTrialWarm()
    {
        if (adaptiveTrialWarm.Length == 0) adaptiveTrialWarm = new GrainPersistentContact[PersistentContactCapacity];
        adaptiveTrialWarmCount = workingPersistentContactCount;
        workingPersistentContacts.AsSpan(0, adaptiveTrialWarmCount).CopyTo(adaptiveTrialWarm);
    }

    private void RestoreAdaptiveTrialWarm()
    {
        adaptiveTrialWarm.AsSpan(0, adaptiveTrialWarmCount).CopyTo(workingPersistentContacts);
        for (int i = adaptiveTrialWarmCount; i < workingPersistentContactCount; i++)
        {
            ref var contact = ref workingPersistentContacts[i];
            contact.NormalImpulse = contact.TangentImpulse0 = contact.TangentImpulse1 = contact.PreviousStep = 0;
        }
    }

    private static long AdaptiveBowlCurve(GrainScalar dt, long clock, long start)
    {
        if (start < 0 || clock < start * S || clock >= (start + 32) * S) return 0;
        int key = (int)((clock - start * S) / (4 * S));
        long du = (Math.Abs(TossTilt[key + 1] - TossTilt[key]) * dt.Raw * 64 + 4 * S - 1) / (4 * S) + 1;
        return (long)(((Int128)BowlRadius * du * du + 2 * S * S - 1) / (2 * S * S));
    }

    private bool AdaptiveFutureBowlContact(int body, GrainVector point, GrainBowlPose first)
    {
        var end = point + candidateVelocity[body] * adaptiveDiscoveryStep;
        var c0 = first.Position + first.Rotate(new(0, BowlRadius, 0));
        var c1 = adaptiveDiscoveryEndPose.Position + adaptiveDiscoveryEndPose.Rotate(new(0, BowlRadius, 0));
        return Math.Max(LengthCeiling(point - c0), LengthCeiling(end - c1)) + adaptiveDiscoveryCurve + 152
            >= BowlRadius - Radius - S / 10;
    }

    // v9 permits coarse support intervals when the complete sweep is safe.
    // A speed bound remains the fallback for new / uncertified impacts.
    private bool AdaptiveSphereMotionFits(GrainScalar dt, long clock, long start)
    {
        long budget = Radius / 2 - 4;
        UpdateAdaptivePendingMovement(dt);
        bool mapped = adaptiveMappingValid && adaptiveMappingRevision == pairRevision;
        for (int p = 0; p < pairCount; p++)
        {
            if (mapped)
            {
                ref var proof = ref adaptivePairSlots[adaptivePairMapping[p]];
                if (proof.State == AdaptivePairState.Separated
                    && checked(adaptiveMovementClocks[proof.A] + adaptivePendingMovement[proof.A]) < proof.ExpiryA
                    && checked(adaptiveMovementClocks[proof.B] + adaptivePendingMovement[proof.B]) < proof.ExpiryB)
                { adaptiveGuardProofReuses++; continue; }
            }
            var (a, b) = pairs[p];
            var delta = candidatePosition[b] - candidatePosition[a];
            var move = (candidateVelocity[b] - candidateVelocity[a]) * dt;
            if (Manhattan(move) + 8 <= budget) continue;
            int slot = mapped ? adaptivePairSlots[adaptivePairMapping[p]].ContactSlot : FindPersistent(a, b, 0);
            if (slot >= 0 && activePersistentFlags[slot])
            {
                var normal = workingPersistentContacts[slot].Normal;
                // A saved/fresh unit normal with rounded squared norm <= S+4
                // has true norm <S+4. Bound both line endpoints' projections;
                // eight raw covers dot and relative-integration rounding.
                long norm = GrainVector.Dot(normal, normal).Raw;
                long required = MultiplyCeiling(2 * Radius - InternalDepth, S + 4) + 8;
                if (norm >= S - 4 && norm <= S + 4
                    && Math.Min(GrainVector.Dot(delta, normal).Raw, GrainVector.Dot(delta + move, normal).Raw) >= required)
                    continue;
            }
            // RNE(vB*dt)-RNE(vA*dt) differs from RNE((vB-vA)*dt)
            // by at most one raw/component. Four raw covers its L2 norm.
            Int128 dot = (Int128)delta.XRaw * move.XRaw + (Int128)delta.YRaw * move.YRaw
                + (Int128)delta.ZRaw * move.ZRaw;
            if (dot >= 0 && LengthFloor(delta) - 4 >= 2 * Radius - InternalDepth) continue;
            long lower = SphereSweepDistanceLower(delta, move);
            if (lower > 2 * Radius + 16) continue;
            if (slot >= 0 && activePersistentFlags[slot]
                && lower >= 2 * Radius - InternalDepth) continue;
            return false;
        }
        var first = PoseAt(clock, start); var last = PoseAt(clock + dt.Raw * 64, start);
        long angleRate = 0, du = 0;
        if (start >= 0 && clock >= start * S && clock < (start + 32) * S)
        {
            int key = (int)((clock - start * S) / (4 * S));
            long tilt = Math.Abs(TossTilt[key + 1] - TossTilt[key]);
            angleRate = 32 * tilt;
            du = (tilt * dt.Raw * 64 + 4 * S - 1) / (4 * S) + 1;
        }
        long curve = (long)(((Int128)BowlRadius * du * du + 2 * S * S - 1) / (2 * S * S));
        var center0 = first.Position + first.Rotate(new(0, BowlRadius, 0));
        var center1 = last.Position + last.Rotate(new(0, BowlRadius, 0));
        long translation = LengthCeiling(last.Position - first.Position);
        for (int i = 0; i < Count; i++)
        {
            var point = candidatePosition[i]; var move = candidateVelocity[i] * dt; var end = point + move;
            long floorMinimum = Math.Min(point.YRaw, end.YRaw);
            if (floorMinimum < -4 * S + Radius + 16 && Math.Abs(move.YRaw) + 4 > budget)
            {
                int floorSlot = sphereWallContactSlots[i * 2 + 1];
                bool prepared = floorSlot >= 0 && activePersistentFlags[floorSlot];
                if (!(floorMinimum >= -4 * S + Radius - InternalDepth + 4 && (move.YRaw >= 0 || prepared)))
                    return false;
            }
            long initialRadius = LengthCeiling(point - center0);
            long radius = Math.Max(initialRadius, LengthCeiling(end - center1));
            // The same chord/metric bound as v8, now allowing bounded contact
            // penetration for an already prepared inner-wall support row.
            // This closed-ball proof remains sufficient across the open lip.
            if (radius + curve + 152 <= BowlRadius - Radius) continue;
            int bowlSlot = sphereWallContactSlots[i * 2];
            if (initialRadius <= BowlRadius && bowlSlot >= 0 && activePersistentFlags[bowlSlot]
                && radius + curve + 152 <= BowlRadius - Radius + InternalDepth) continue;
            if (SphereSweepDistanceLower(point - center0, move - (center1 - center0)) - curve - 152
                > BowlRadius + 3 * Radius + 16) continue;
            long lever = LengthCeiling(point - first.Position) + Radius + 8 + LengthCeiling(move) + translation;
            long relative = MultiplyCeiling(Manhattan(candidateVelocity[i] - first.LinearVelocity), dt.Raw);
            long rotation = MultiplyCeiling(MultiplyCeiling(angleRate, lever), dt.Raw);
            long rounding = angleRate == 0 ? 0 : 8 * ((lever + S - 1) / S);
            if (translation != 0) rounding += 4;
            long wallMove = checked(relative + rotation + rounding + 8);
            long localY = first.InverseRotate(point - first.Position).YRaw;
            if (localY - Radius - wallMove > BowlDepth) continue;
            if (wallMove > budget) return false;
        }
        return true;
    }
}
