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

    private bool PrepareAdaptiveFutureRows(GrainBowlPose pose, GrainScalar dt, ref int tests, bool predictionPrepared = false)
    {
        long profile = ProfileStamp();
        if (predictionPrepared) ReuseAdaptiveCoveragePrediction();
        else UpdateAdaptivePendingMovement(dt);
        if (!adaptiveMappingValid || adaptiveMappingRevision != pairRevision) SyncAdaptivePairMapping();
        PrepareAdaptivePairSubset(future: true);
        bool subset = !adaptiveSubsetDense;
        var cursor = new AdaptiveSubsetCursor { Root = adaptiveSubsetRoot };
        int denseWord = -1;
        ulong denseRemaining = 0;
        int count = 0;
        while (true)
        {
            int p;
            if (subset)
            { if (!NextAdaptiveSubsetPair(ref cursor, out p)) break; }
            else
            {
                if (!NextAdaptiveDenseFutureRank(ref denseWord, ref denseRemaining, out p)) break;
                adaptiveSubsetRosterVisits++;
            }
            adaptiveFuturePairVisits++;
            var (a, b) = pairs[p];
            int slot = adaptivePairMapping[p]; ref var pair = ref adaptivePairSlots[slot];
            if (pair.State == AdaptivePairState.Separated
                && checked(adaptiveMovementClocks[a] + adaptivePendingMovement[a]) < pair.ExpiryA
                && checked(adaptiveMovementClocks[b] + adaptivePendingMovement[b]) < pair.ExpiryB) continue;
            // The dense future pass already visits the complete roster. Keep
            // its remaining ranks, including prepared Active pairs, for the
            // following guard without a second full collection pass.
            if (!subset) AddAdaptiveSubsetPair(p);
            if (pair.State == AdaptivePairState.Active && pair.ContactSlot >= 0
                && activePersistentFlags[pair.ContactSlot]) continue;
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
            if (!subset)
            {
                adaptiveSubsetDense = false;
                adaptiveFutureSubsetIncludesActive = true;
            }
            // Caller can reuse this endpoint collection only before any pose,
            // velocity, mapping, state or expiry mutation. Every such frontier
            // operation invalidates it; pendingPrepared verifies the caller's
            // immediate zero-row phase as well.
            adaptiveFutureSubsetReady = true; adaptiveFutureSubsetStepRaw = dt.Raw;
            adaptiveFutureSubsetMappingRevision = adaptiveMappingRevision;
            adaptiveFutureSubsetRosterGeneration = adaptiveRosterGeneration;
            adaptiveFutureSubsetPairCount = pairCount;
            long elapsed = ProfileElapsed(profile);
            profilingPreparation += elapsed; profilingContactDiscovery += elapsed;
            profilingFutureDiscovery += elapsed;
            return false;
        }
        adaptiveFutureRows += count; adaptiveLocalUpdates++;
        Array.Sort(adaptiveNewRows, 0, count, persistentActiveComparer);
        bool supportRosterPrepared = OrderSphereActiveContactsWithSupportReceipt(dt, count);
        try
        {
            long discovery = ProfileElapsed(profile);
            profilingPreparation += discovery; profilingContactDiscovery += discovery;
            profilingFutureDiscovery += discovery;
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
            SolveAdaptiveSupportTrackedWithRosterReceipt(dt, count, supportRosterPrepared);
            profilingVelocity += ProfileElapsed(profile);
            return true;
        }
        finally { InvalidateAdaptiveSupportRosterReceipt(); }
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
    private bool AdaptiveSphereMotionFits(GrainScalar dt, long clock, long start, bool pendingPrepared = false)
        => AdaptiveSphereMotionFitsAtWidth(dt, clock, start, pendingPrepared, checked((int)(dt.Raw * 64)));

    private bool AdaptiveSphereMotionFitsAtWidth(GrainScalar dt, long clock, long start, bool pendingPrepared, int clockWidth)
    {
        long budget = Radius / 2 - 4;
        if (!pendingPrepared) UpdateAdaptivePendingMovement(dt);
        bool mapped = adaptiveMappingValid && adaptiveMappingRevision == pairRevision;
        bool reuse = pendingPrepared && adaptiveFutureSubsetReady && mapped
            && adaptiveFutureSubsetStepRaw == dt.Raw && adaptiveFutureSubsetMappingRevision == adaptiveMappingRevision
            && adaptiveFutureSubsetRosterGeneration == adaptiveRosterGeneration && adaptiveFutureSubsetPairCount == pairCount;
        bool subset = false;
        if (mapped)
        {
            if (reuse)
            {
                if (!adaptiveSubsetDense)
                {
                    if (!adaptiveFutureSubsetIncludesActive) AddAdaptiveActiveSubset(future: false);
                    adaptiveGuardSubsetReuses++;
                }
            }
            else PrepareAdaptivePairSubset(future: false);
            subset = !adaptiveSubsetDense;
        }
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        var cursor = new AdaptiveSubsetCursor { Root = adaptiveSubsetRoot };
        int linear = 0, provedThrough = 0;
        while (true)
        {
            int p;
            if (subset)
            {
                if (!NextAdaptiveSubsetPair(ref cursor, out p)) break;
                // Every gap is a current unexpired Separated pair. Preserve
                // the old reuse count even if this candidate fails the guard.
                adaptiveGuardProofReuses += p - provedThrough; provedThrough = p + 1;
            }
            else
            {
                if (linear == pairCount) break;
                p = linear++; adaptiveSubsetRosterVisits++;
            }
            adaptiveGuardPairVisits++;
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
        // The old loop counts the complete pair prefix before testing walls,
        // including when a subsequent floor or bowl guard refuses the width.
        if (subset) adaptiveGuardProofReuses += pairCount - provedThrough;
        var first = FixedPoseAt(clock, start); var last = FixedPoseAt(clock + clockWidth, start);
        long angleRate = 0, du = 0;
        if (FixedTossActive(clock, start))
        {
            long keyWidth = FixedTossKeyWidth;
            int key = (int)((clock - start * S) / keyWidth);
            long tilt = Math.Abs(TossTilt[key + 1] - TossTilt[key]);
            angleRate = 32 * tilt;
            du = (tilt * clockWidth + keyWidth - 1) / keyWidth + 1;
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
            long relative = FixedTicksPerSecond == 64
                ? MultiplyCeiling(Manhattan(candidateVelocity[i] - first.LinearVelocity), dt.Raw)
                : Manhattan(move - (last.Position - first.Position));
            long rotationTime = FixedTicksPerSecond == 64 ? dt.Raw : (clockWidth + 49L) / 50;
            long rotation = MultiplyCeiling(MultiplyCeiling(angleRate, lever), rotationTime);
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
