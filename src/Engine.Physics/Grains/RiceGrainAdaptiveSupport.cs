using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // A support gate depends on its two linear velocities and prepared row data.
    // Keep slot flags across local insertions; canonical ranks can then change.
    private int[] adaptiveSupportHeads = [], adaptiveSupportNextA = [], adaptiveSupportNextB = [], adaptiveSupportRanks = [];
    private int[] adaptiveSupportTopologyMembership = [];
    private int adaptiveSupportTopologyGeneration;
    private bool adaptiveSupportTopologyValid;
    private bool[] adaptiveSupportDirty = [], adaptiveSupportUnsafe = [];
    private long[] adaptiveSupportBodyGeneration = [], adaptiveSupportGateGeneration = [];
    private long[] adaptiveSupportCutoff = [];
    private bool[] adaptiveSupportCutoffValid = [];
    // This range proves the old checked product safe for every admitted dt.
    // Keep the original predicate for larger synthetic / refused velocities.
    private const long AdaptiveSupportMaximumSafeSpeed = long.MaxValue / S;
    private long adaptiveSupportGeneration;
    private bool[] adaptiveSupportChangedBody = [];
    private int[] adaptiveSupportChangedBodies = [];
    private int adaptiveSupportChangedCount;
    private GrainVector[] adaptiveSupportLastVelocity = [];
    private ulong[] adaptiveSupportCurrent = [], adaptiveSupportNext = [];
    private bool adaptiveSupportCacheValid;
    private long adaptiveSupportStepRaw;
    private long adaptiveSupportGraphRows, adaptiveSupportSeeds;

    private void BeginAdaptiveSupport()
    {
        adaptiveSupportUnionPassActive = false;
        if (adaptiveSupportHeads.Length == 0)
        {
            adaptiveSupportHeads = new int[Count];
            adaptiveSupportNextA = new int[PersistentContactCapacity];
            adaptiveSupportNextB = new int[PersistentContactCapacity];
            adaptiveSupportRanks = new int[PersistentContactCapacity];
            adaptiveSupportTopologyMembership = new int[PersistentContactCapacity];
            adaptiveSupportDirty = new bool[PersistentContactCapacity];
            adaptiveSupportUnsafe = new bool[PersistentContactCapacity];
            adaptiveSupportBodyGeneration = new long[Count];
            adaptiveSupportGateGeneration = new long[PersistentContactCapacity];
            adaptiveSupportCutoff = new long[PersistentContactCapacity];
            adaptiveSupportCutoffValid = new bool[PersistentContactCapacity];
            adaptiveSupportChangedBody = new bool[Count];
            adaptiveSupportChangedBodies = new int[Count];
            adaptiveSupportLastVelocity = new GrainVector[Count];
            adaptiveSupportCurrent = new ulong[(PersistentContactCapacity + 63) / 64];
            adaptiveSupportNext = new ulong[adaptiveSupportCurrent.Length];
            adaptiveSupportRosterSeeds = new ulong[adaptiveSupportCurrent.Length];
        }
        adaptiveSupportCacheValid = false;
        adaptiveSupportTopologyValid = false;
        Array.Clear(adaptiveSupportDirty);
        Array.Clear(adaptiveSupportUnsafe);
        Array.Clear(adaptiveSupportBodyGeneration);
        adaptiveSupportGeneration = 0;
        adaptiveSupportStepRaw = 0;
        ResetAdaptiveSupportVelocityTracking(false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SeedAdaptiveSupport(ulong[] ranks, int rank)
    {
        int word = rank >> 6; ulong bit = 1UL << (rank & 63);
        if ((ranks[word] & bit) == 0) { ranks[word] |= bit; adaptiveSupportSeeds++; }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool AdaptiveSupportGateChanged(int index)
    {
        ref var row = ref sphereNormalRows[index];
        long gate = adaptiveSupportGateGeneration[index];
        return gate < adaptiveSupportBodyGeneration[row.A]
            || row.B >= 0 && gate < adaptiveSupportBodyGeneration[row.B];
    }

    private static bool TryAdaptiveSupportCutoff(long target, long gap, GrainScalar dt, out long cutoff)
        // S is a power of two: every positive power-of-two step <=S divides
        // it exactly. Invalid steps retain the original false/fallback path.
        => TryAdaptiveSupportCutoffDivisor(target, gap, SphereGapSpeedScale(dt), out cutoff);

    private static bool TryAdaptiveSupportCutoffDivisor(long target, long gap, long divisor, out long cutoff)
    {
        cutoff = 0;
        if (divisor == 0) return false;
        // In the fast speed range, |RNE(speed*dt)| <= MaximumSafeSpeed.
        // This also proves the original checked gap addition cannot overflow.
        if (gap < long.MinValue + AdaptiveSupportMaximumSafeSpeed
            || gap > long.MaxValue - AdaptiveSupportMaximumSafeSpeed) return false;
        try
        {
            long limit = checked(-InternalDepth / 2 - gap);
            // RNE(speed/k) < limit crosses limit-1/2. At the tie an odd
            // limit rounds down to limit-1, while an even limit rounds up.
            // k=1 has no integral half tie and its cutoff is simply limit.
            long depthCutoff = divisor == 1 ? limit
                : checked(checked(divisor * limit - divisor / 2) + (limit & 1));
            cutoff = Math.Min(target, depthCutoff);
            return true;
        }
        catch (OverflowException)
        {
            // Preparation must not reject a row whose old predicate would
            // short-circuit before evaluating its checked arithmetic.
            return false;
        }
    }

    private void PrepareAdaptiveSupportCutoff(int index, GrainScalar dt)
        => adaptiveSupportCutoffValid[index] = TryAdaptiveSupportCutoff(sphereNormalRows[index].TargetRaw,
            persistentGaps[index], dt, out adaptiveSupportCutoff[index]);

    private void PrepareAdaptiveSupportCutoffWithDivisor(int index, long divisor)
    {
        adaptiveSupportCutoffValid[index] = TryAdaptiveSupportCutoffDivisor(sphereNormalRows[index].TargetRaw,
            persistentGaps[index], divisor, out adaptiveSupportCutoff[index]);
        if (divisor != 0 && SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportCutoffDivisorReuses++;
    }

    private void BeginAdaptiveSupportTopology()
    {
        if (adaptiveSupportTopologyValid) return;
        Array.Fill(adaptiveSupportHeads, -1);
        if (adaptiveSupportTopologyGeneration == int.MaxValue)
        {
            Array.Clear(adaptiveSupportTopologyMembership);
            adaptiveSupportTopologyGeneration = 1;
        }
        else adaptiveSupportTopologyGeneration++;
        adaptiveSupportTopologyValid = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool AdaptiveSupportUnsafeAtSpeed(int index, long speed, GrainScalar dt)
    {
        if (adaptiveSupportCutoffValid[index]
            && unchecked((ulong)(speed + AdaptiveSupportMaximumSafeSpeed)) <= 2UL * (ulong)AdaptiveSupportMaximumSafeSpeed)
            return speed < adaptiveSupportCutoff[index];
        return speed < sphereNormalRows[index].TargetRaw
            && checked(persistentGaps[index] + (F(speed) * dt).Raw) < -InternalDepth / 2;
    }

    private void InvalidateAdaptiveSupportBody(int body, int currentRank)
    {
        adaptiveSupportBodyGeneration[body] = adaptiveSupportGeneration = checked(adaptiveSupportGeneration + 1);
        // During an ascending pass, the first change already queues every
        // later incident row. They stay queued until visited, so subsequent
        // changes of this Body need no repeated adjacency walk this pass.
        if (currentRank >= 0)
        {
            if (adaptiveSupportChangedBody[body]) return;
            adaptiveSupportChangedBody[body] = true;
            adaptiveSupportChangedBodies[adaptiveSupportChangedCount++] = body;
        }
        for (int index = adaptiveSupportHeads[body]; index >= 0;)
        {
            ref var row = ref sphereNormalRows[index];
            int rank = adaptiveSupportRanks[index];
            if (rank > currentRank) SeedAdaptiveSupport(adaptiveSupportCurrent, rank);
            // Only pass-time first changes participate. Entry comparison uses
            // currentRank=-1 before this scratch lifetime and remains unchanged.
            if (adaptiveSupportUnionPassActive && currentRank >= 0) RecordAdaptiveSupportUnionRank(rank);
            index = body == row.A ? adaptiveSupportNextA[index] : adaptiveSupportNextB[index];
        }
    }

    private void SolveAdaptiveSupport(GrainScalar dt)
    {
        // Private fixtures may write candidateVelocity directly. Their legacy
        // entrance always compares and copies all Bodies, without a receipt.
        ResetAdaptiveSupportVelocityTracking(false);
        SolveAdaptiveSupportCore(dt, false);
    }

    private void SolveAdaptiveSupportTracked(GrainScalar dt)
        => SolveAdaptiveSupportTrackedCore(dt, 0, false);

    private void SolveAdaptiveSupportTrackedWithRosterReceipt(GrainScalar dt, int newCount, bool rosterPrepared)
        => SolveAdaptiveSupportTrackedCore(dt, newCount, rosterPrepared);

    private void SolveAdaptiveSupportTrackedCore(GrainScalar dt, int newCount, bool rosterPrepared)
    {
        try { SolveAdaptiveSupportCoreWithRoster(dt, true, newCount, rosterPrepared); }
        catch
        {
            // Partial impulses or generation updates cannot establish a new
            // complete snapshot. Begin/full preparation also starts cold.
            ResetAdaptiveSupportVelocityTracking(false);
            throw;
        }
    }

    private void SolveAdaptiveSupportCore(GrainScalar dt, bool trackVelocity)
        => SolveAdaptiveSupportCoreWithRoster(dt, trackVelocity, 0, false);

    private void SolveAdaptiveSupportCoreWithRoster(GrainScalar dt, bool trackVelocity, int newCount, bool rosterPrepared)
    {
        adaptiveSupportUnionPassActive = false;
        try
        {
            if (adaptiveSupportStepRaw != dt.Raw)
            {
                adaptiveSupportStepRaw = dt.Raw;
                adaptiveSupportCacheValid = false;
                adaptiveSupportTopologyValid = false;
                ResetAdaptiveSupportVelocityTracking(false);
            }
            bool reuseRoster = ConsumeAdaptiveSupportRosterReceipt(dt, newCount, rosterPrepared);
            // Full preparation changes every row and velocity. Sequential rank
            // visits are cheaper there than a dense adjacency work queue; after
            // pass1, skip gates whose dependencies stayed safe and unchanged.
            if (!adaptiveSupportCacheValid)
            {
                adaptiveSupportTopologyValid = false;
                SolveDenseAdaptiveSupport(dt);
                ResetAdaptiveSupportVelocityTracking(trackVelocity);
                return;
            }
            bool reuseTrackedVelocities = trackVelocity && adaptiveSupportVelocityTrackingValid;
            BeginAdaptiveSupportTopology();
            long cutoffDivisor = SphereGapSpeedScale(dt);
            Array.Clear(adaptiveSupportCurrent); Array.Clear(adaptiveSupportNext);
            if (reuseRoster) PrepareAdaptiveSupportRosterFromReceipt(newCount);
            else for (int rank = 0; rank < activePersistentCount; rank++)
            {
                int index = activePersistent[rank]; ref var row = ref sphereNormalRows[index];
                adaptiveSupportRanks[index] = rank;
                // Local updates only add slots with stable endpoint keys. Reuse
                // their adjacency, but refresh ranks after every canonical insert.
                // Chain order supplies a bitset union, never the solve order.
                if (adaptiveSupportTopologyMembership[index] != adaptiveSupportTopologyGeneration)
                {
                    adaptiveSupportNextA[index] = adaptiveSupportHeads[row.A]; adaptiveSupportHeads[row.A] = index;
                    if (row.B >= 0)
                    { adaptiveSupportNextB[index] = adaptiveSupportHeads[row.B]; adaptiveSupportHeads[row.B] = index; }
                    adaptiveSupportTopologyMembership[index] = adaptiveSupportTopologyGeneration;
                    if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportTopologyBuildRows++;
                }
                else if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportTopologyReuseRows++;
                if (!adaptiveSupportCacheValid || adaptiveSupportDirty[index] || adaptiveSupportUnsafe[index]
                    || AdaptiveSupportGateChanged(index))
                    SeedAdaptiveSupport(adaptiveSupportCurrent, rank);
            }
            adaptiveSupportGraphRows += activePersistentCount;
            if (adaptiveSupportCacheValid)
            {
                if (reuseTrackedVelocities) CompareAdaptiveSupportTouchedVelocities();
                else
                {
                    for (int body = 0; body < Count; body++)
                    {
                        if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportVelocityBodyChecks++;
                        if (candidateVelocity[body] != adaptiveSupportLastVelocity[body])
                            InvalidateAdaptiveSupportBody(body, -1);
                    }
                }
            }

            int words = (activePersistentCount + 63) / 64;
            for (int pass = 0; pass < 4; pass++)
            {
                Array.Clear(adaptiveSupportChangedBody); adaptiveSupportChangedCount = 0;
                BeginAdaptiveSupportUnionPass(words);
                bool changed = false;
                for (int word = 0; word < words; word++)
                    // Reload the word after each row: an impulse can insert a later
                    // neighbor into the same word during this pass.
                    while (adaptiveSupportCurrent[word] != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(adaptiveSupportCurrent[word]);
                        adaptiveSupportCurrent[word] &= ~(1UL << bit);
                        int rank = (word << 6) + bit, index = activePersistent[rank];
                        ref var row = ref sphereNormalRows[index];
                        if ((adaptiveSupportCacheValid || pass != 0) && !adaptiveSupportDirty[index]
                            && !adaptiveSupportUnsafe[index] && !AdaptiveSupportGateChanged(index)) continue;
                        if (adaptiveSupportDirty[index]) PrepareAdaptiveSupportCutoffWithDivisor(index, cutoffDivisor);
                        adaptiveSupportDirty[index] = false;
                        adaptiveSupportGateGeneration[index] = adaptiveSupportGeneration;
                        adaptiveSupportRowChecks++;
                        long speed = GrainVector.Dot((row.B >= 0 ? candidateVelocity[row.B] : row.WallVelocity)
                            - candidateVelocity[row.A], row.Direction).Raw;
                        bool unsafeRow = AdaptiveSupportUnsafeAtSpeed(index, speed, dt);
                        adaptiveSupportUnsafe[index] = unsafeRow;
                        if (!unsafeRow) continue;
                        // Even a clamped/no-change solve is repeated by the full
                        // scan if any other impulse changes. Retain that work too.
                        SeedAdaptiveSupport(adaptiveSupportNext, rank);
                        long before = row.ImpulseRaw;
                        SolveAdaptiveSupportNormal(index, speed); adaptiveSupportSolves++;
                        if (row.ImpulseRaw == before) continue;
                        changed = true;
                        InvalidateAdaptiveSupportBody(row.A, rank);
                        if (row.B >= 0) InvalidateAdaptiveSupportBody(row.B, rank);
                    }
                if (!changed) { adaptiveSupportUnionPassActive = false; break; }
                // Both paths visit the same incident union at final pass generations.
                // Unsafe Next seeds remain above; only duplicate linked traversal is
                // replaced. Pass4 still performs this invalidation for the next call.
                if (adaptiveSupportUnionPassActive) CompleteAdaptiveSupportUnionPass(words);
                else for (int at = 0; at < adaptiveSupportChangedCount; at++)
                {
                    int body = adaptiveSupportChangedBodies[at];
                    for (int index = adaptiveSupportHeads[body]; index >= 0;)
                    {
                        AuditAdaptiveSupportUnionLegacyVisit();
                        ref var row = ref sphereNormalRows[index];
                        if (AdaptiveSupportGateChanged(index)) SeedAdaptiveSupport(adaptiveSupportNext, adaptiveSupportRanks[index]);
                        index = body == row.A ? adaptiveSupportNextA[index] : adaptiveSupportNextB[index];
                    }
                }
                adaptiveSupportUnionPassActive = false;
                (adaptiveSupportCurrent, adaptiveSupportNext) = (adaptiveSupportNext, adaptiveSupportCurrent);
                Array.Clear(adaptiveSupportNext);
            }
            // Pending gate generations and still-unsafe slots survive for the next
            // local update. Full row preparation invalidates the whole cache.
            if (reuseTrackedVelocities) CopyAdaptiveSupportTouchedVelocities();
            else
            {
                candidateVelocity.CopyTo(adaptiveSupportLastVelocity, 0);
                if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportVelocityCopyBodies += Count;
                ResetAdaptiveSupportVelocityTracking(trackVelocity);
            }
            adaptiveSupportRosterRankedCount = trackVelocity ? activePersistentCount : 0;
            adaptiveSupportCacheValid = true;
            // Support only increases normal impulse; existing tangents remain in
            // its Coulomb circle. End relaxation still removes bias and clamps.
        }
        finally { adaptiveSupportUnionPassActive = false; }
    }

    private void SolveDenseAdaptiveSupport(GrainScalar dt)
    {
        long cutoffDivisor = SphereGapSpeedScale(dt);
        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            for (int rank = 0; rank < activePersistentCount; rank++)
            {
                int index = activePersistent[rank]; ref var row = ref sphereNormalRows[index];
                if (pass != 0 && !adaptiveSupportUnsafe[index] && !AdaptiveSupportGateChanged(index)) continue;
                if (pass == 0) PrepareAdaptiveSupportCutoffWithDivisor(index, cutoffDivisor);
                adaptiveSupportDirty[index] = false;
                adaptiveSupportGateGeneration[index] = adaptiveSupportGeneration;
                adaptiveSupportRowChecks++;
                long speed = GrainVector.Dot((row.B >= 0 ? candidateVelocity[row.B] : row.WallVelocity)
                    - candidateVelocity[row.A], row.Direction).Raw;
                bool unsafeRow = AdaptiveSupportUnsafeAtSpeed(index, speed, dt);
                adaptiveSupportUnsafe[index] = unsafeRow;
                if (!unsafeRow) continue;
                long before = row.ImpulseRaw;
                SolveAdaptiveSupportNormal(index, speed); adaptiveSupportSolves++;
                if (row.ImpulseRaw == before) continue;
                changed = true;
                adaptiveSupportGeneration = checked(adaptiveSupportGeneration + 1);
                adaptiveSupportBodyGeneration[row.A] = adaptiveSupportGeneration;
                if (row.B >= 0) adaptiveSupportBodyGeneration[row.B] = adaptiveSupportGeneration;
            }
            if (!changed) break;
        }
        candidateVelocity.CopyTo(adaptiveSupportLastVelocity, 0);
        if (SolverMode == RiceSolverMode.SphereAdaptive) adaptiveSupportVelocityCopyBodies += Count;
        adaptiveSupportCacheValid = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SolveAdaptiveSupportNormal(int index, long speed)
    {
        // The gate already measured this exact rounded Dot, and established
        // speed < Target. This is the hard m=One kernel with a positive
        // correction; no intervening operation changes either velocity.
        ref var row = ref sphereNormalRows[index]; var old = F(row.ImpulseRaw);
        if (EnsureSphereNormalPrepared(ref row) && SolverMode == RiceSolverMode.SphereAdaptive)
            adaptiveNormalMassFastRows++;
        var value = old + F(row.InverseMassRaw) * (F(row.TargetRaw) - F(speed));
        row.ImpulseRaw = Math.Clamp(value.Raw, 0, 512 * S);
        var change = F(row.ImpulseRaw) - old;
        if (change.Raw != 0) ApplySphereNormal(ref row, change);
        velocitySolveCount++;
    }
}
