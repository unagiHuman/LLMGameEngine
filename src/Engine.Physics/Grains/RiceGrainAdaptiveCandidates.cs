using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

/// <summary>Accepted v9 candidate work. CurrentCandidates describes the last discovery roster.
/// Derived observations, never snapshot authority.</summary>
public readonly record struct RiceAdaptiveCandidateWork(long DirtyBodies, long IncidentVisits,
    long PairRechecks, int StoredCandidates, int CurrentCandidates, long CandidateSyncs,
    long CandidateMappings, long NegativeProofReuses, long ActivePairVisits, long DensePairVisits, long GuardProofReuses, long SupportRowChecks, long SupportSolves, long FutureRows, long LocalUpdates,
    long SupportGraphRows = 0, long SupportSeeds = 0, long SubsetBodyChecks = 0, long SubsetIncidentVisits = 0,
    long SubsetActiveVisits = 0, long SubsetDenseFallbacks = 0, long SubsetRosterVisits = 0,
    long FuturePairVisits = 0, long GuardPairVisits = 0, long GuardSubsetReuses = 0,
    long FrictionRosterRows = 0, long FrictionSolveRows = 0,
    long FuturePreparedSkips = 0, long FutureRankWords = 0,
    long CurrentAllowanceEvaluations = 0, long CurrentAllowanceReuses = 0,
    long PairLengthSquareReuses = 0,
    long FrictionLinearReuses = 0, long SupportTopologyBuildRows = 0,
    long SupportTopologyReuseRows = 0, long SupportCutoffDivisorReuses = 0,
    long SupportVelocityBodyChecks = 0, long SupportVelocityCopyBodies = 0, long SupportVelocityTrackedCalls = 0, long SupportRosterReceiptCalls = 0, long SupportRosterReceiptRows = 0, long SupportRankPrefixReuses = 0);

public sealed partial class RiceGrainWorld
{
    private const int AdaptivePairCapacity = 65536, AdaptivePairHashCapacity = 131072;
    private enum AdaptivePairState : byte { Unknown, Active, Separated }
    private struct AdaptivePairSlot
    {
        internal int A, B, Key, ContactSlot, NextA, NextB, ActiveIndex, Roster, RosterIndex;
        internal AdaptivePairState State;
        internal long Margin, ExpiryA, ExpiryB;
        internal GrainVector RelativePosition;
    }

    private AdaptivePairSlot[] adaptivePairSlots = [];
    private int[] adaptivePairKeys = [], adaptivePairHashSlots = [], adaptivePairMapping = [];
    private int[] adaptiveIncidentHeads = [], adaptiveActivePairs = [], adaptivePairQueue = [], adaptiveQueuedAt = [];
    private GrainVector[] adaptiveLastPositions = [], adaptiveMovements = [];
    private long[] adaptiveMovementClocks = [], adaptiveMinimumExpiry = [], adaptivePendingMovement = [];
    private bool[] adaptiveExpiryChanged = [];
    private long[] adaptiveCurrentAllowances = [];
    private bool[] adaptiveCurrentAllowanceValid = [];
    private int adaptivePairCount, adaptiveActiveCount, adaptiveQueueCount, adaptiveQueueGeneration;
    private int adaptiveRosterGeneration, adaptiveMappingRevision, adaptiveMappedPairCount, adaptiveCurrentSeparated;
    private bool adaptiveFrontierBegun, adaptiveMappingValid;
    private long adaptiveDirtyBodies, adaptiveIncidentVisits, adaptivePairRechecks;
    private long adaptiveCandidateSyncs, adaptiveCandidateMappings, adaptiveNegativeProofReuses, adaptiveActivePairVisits, adaptiveDensePairVisits, adaptiveGuardProofReuses, adaptiveSupportRowChecks, adaptiveSupportSolves;
    private ulong[] adaptiveSubsetBits = [], adaptiveSubsetGroups = [];
    private int[] adaptiveSubsetBitGenerations = [], adaptiveSubsetDirtyBodies = [];
    private ulong adaptiveSubsetRoot;
    private int adaptiveSubsetGeneration;
    private bool adaptiveSubsetDense, adaptiveFutureSubsetReady, adaptiveFutureSubsetIncludesActive;
    private long adaptiveFutureSubsetStepRaw;
    private int adaptiveFutureSubsetMappingRevision, adaptiveFutureSubsetRosterGeneration, adaptiveFutureSubsetPairCount;
    private long adaptiveSubsetBodyChecks, adaptiveSubsetIncidentVisits, adaptiveSubsetActiveVisits;
    private long adaptiveSubsetDenseFallbacks, adaptiveSubsetRosterVisits, adaptiveFuturePairVisits, adaptiveGuardPairVisits, adaptiveGuardSubsetReuses;
    private long adaptiveCurrentAllowanceEvaluations, adaptiveCurrentAllowanceReuses, adaptivePairLengthSquareReuses;
    // Prepared normal rows survive accepted Ticks but are cold after Load.
    // Their actual first-preparation count is private cache performance data,
    // not public replay / Load work or snapshot authority.
    private long adaptiveNormalMassFastRows;
    private long adaptiveFrictionLinearReuses;
    private long adaptiveSupportTopologyBuildRows, adaptiveSupportTopologyReuseRows, adaptiveSupportCutoffDivisorReuses;

    private struct AdaptiveSubsetCursor
    {
        internal ulong Root, Group, Pairs;
        internal int GroupIndex, WordIndex;
    }

    public RiceAdaptiveCandidateWork LastAdaptiveWork { get; private set; }

    private void BeginAdaptivePairFrontier(bool resetWork = true)
    {
        if (CollisionShape != RiceCollisionShape.Sphere) throw new RigidBodyException("RICE_ADAPTIVE_SHAPE");
        if (adaptivePairSlots.Length == 0)
        {
            adaptivePairSlots = new AdaptivePairSlot[AdaptivePairCapacity];
            adaptivePairKeys = new int[AdaptivePairHashCapacity];
            adaptivePairHashSlots = new int[AdaptivePairHashCapacity];
            adaptivePairMapping = new int[AdaptivePairCapacity];
            adaptiveActivePairs = new int[AdaptivePairCapacity];
            adaptivePairQueue = new int[AdaptivePairCapacity];
            adaptiveNewRows = new int[PersistentContactCapacity];
            adaptiveQueuedAt = new int[AdaptivePairCapacity];
            adaptiveIncidentHeads = new int[Count];
            adaptiveLastPositions = new GrainVector[Count];
            adaptiveMovements = new GrainVector[Count];
            adaptiveMovementClocks = new long[Count];
            adaptiveMinimumExpiry = new long[Count];
            adaptivePendingMovement = new long[Count];
            adaptiveExpiryChanged = new bool[Count];
            adaptiveCurrentAllowances = new long[Count];
            adaptiveCurrentAllowanceValid = new bool[Count];
            adaptiveSubsetBits = new ulong[AdaptivePairCapacity / 64];
            adaptiveSubsetGroups = new ulong[AdaptivePairCapacity / (64 * 64)];
            adaptiveSubsetBitGenerations = new int[AdaptivePairCapacity / 64];
            adaptiveSubsetDirtyBodies = new int[Count];
            adaptivePreparedPairRanks = new ulong[AdaptivePairCapacity / 64];
        }
        Array.Clear(adaptivePairKeys);
        Array.Clear(adaptiveQueuedAt);
        Array.Fill(adaptiveIncidentHeads, -1);
        Array.Clear(adaptiveMovementClocks);
        Array.Clear(adaptiveCurrentAllowanceValid);
        Array.Fill(adaptiveMinimumExpiry, long.MaxValue);
        candidatePosition.CopyTo(adaptiveLastPositions, 0);
        adaptivePairCount = adaptiveActiveCount = adaptiveQueueCount = adaptiveQueueGeneration = 0;
        adaptiveRosterGeneration = adaptiveMappedPairCount = adaptiveCurrentSeparated = 0;
        adaptiveMappingValid = false; adaptiveFrontierBegun = true;
        adaptiveSubsetRoot = 0; adaptiveSubsetGeneration = 0;
        adaptiveSubsetDense = adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        Array.Clear(adaptiveSubsetBitGenerations);
        Array.Clear(adaptivePreparedPairRanks);
        BeginAdaptiveSupport();
        if (resetWork)
        {
            adaptiveDirtyBodies = adaptiveIncidentVisits = adaptivePairRechecks = 0;
            adaptiveCandidateSyncs = adaptiveCandidateMappings = adaptiveNegativeProofReuses = adaptiveActivePairVisits = adaptiveDensePairVisits = adaptiveGuardProofReuses = adaptiveSupportRowChecks = adaptiveSupportSolves = 0;
            adaptiveFutureRows = adaptiveLocalUpdates = 0;
            adaptiveSupportGraphRows = adaptiveSupportSeeds = 0;
            adaptiveSubsetBodyChecks = adaptiveSubsetIncidentVisits = adaptiveSubsetActiveVisits = 0;
            adaptiveSubsetDenseFallbacks = adaptiveSubsetRosterVisits = adaptiveFuturePairVisits = adaptiveGuardPairVisits = adaptiveGuardSubsetReuses = 0;
            sphereFrictionRosterRows = sphereFrictionSolveRows = 0;
            adaptiveFuturePreparedSkips = adaptiveFutureRankWords = 0;
            adaptiveCurrentAllowanceEvaluations = adaptiveCurrentAllowanceReuses = adaptivePairLengthSquareReuses = 0;
            adaptiveNormalMassFastRows = adaptiveFrictionLinearReuses = 0;
            adaptiveSupportTopologyBuildRows = adaptiveSupportTopologyReuseRows = adaptiveSupportCutoffDivisorReuses = 0;
            adaptiveSupportVelocityBodyChecks = adaptiveSupportVelocityCopyBodies = adaptiveSupportVelocityTrackedCalls = adaptiveSupportRosterReceiptCalls = adaptiveSupportRosterReceiptRows = adaptiveSupportRankPrefixReuses = 0;
        }
        // LastAdaptiveWork remains the last accepted Tick on a rejected trial.
    }

    private void PublishAdaptivePairFrontierWork()
        => LastAdaptiveWork = new(adaptiveDirtyBodies, adaptiveIncidentVisits, adaptivePairRechecks,
            adaptivePairCount, adaptiveMappedPairCount, adaptiveCandidateSyncs, adaptiveCandidateMappings,
            adaptiveNegativeProofReuses, adaptiveActivePairVisits, adaptiveDensePairVisits, adaptiveGuardProofReuses, adaptiveSupportRowChecks, adaptiveSupportSolves, adaptiveFutureRows, adaptiveLocalUpdates,
            adaptiveSupportGraphRows, adaptiveSupportSeeds, adaptiveSubsetBodyChecks, adaptiveSubsetIncidentVisits,
            adaptiveSubsetActiveVisits, adaptiveSubsetDenseFallbacks, adaptiveSubsetRosterVisits,
            adaptiveFuturePairVisits, adaptiveGuardPairVisits, adaptiveGuardSubsetReuses,
            sphereFrictionRosterRows, sphereFrictionSolveRows, adaptiveFuturePreparedSkips, adaptiveFutureRankWords,
            adaptiveCurrentAllowanceEvaluations, adaptiveCurrentAllowanceReuses, adaptivePairLengthSquareReuses,
            adaptiveFrictionLinearReuses, adaptiveSupportTopologyBuildRows,
            adaptiveSupportTopologyReuseRows, adaptiveSupportCutoffDivisorReuses,
            adaptiveSupportVelocityBodyChecks, adaptiveSupportVelocityCopyBodies, adaptiveSupportVelocityTrackedCalls, adaptiveSupportRosterReceiptCalls, adaptiveSupportRosterReceiptRows, adaptiveSupportRankPrefixReuses);

    // Caller clears active persistent rows and synchronizes broadphase first.
    // This is a discovery proof at the current pose, not an interval/CCD proof:
    // the post-Impulse coverage and complete interval guards remain mandatory.
    private void PrepareAdaptivePairContacts(ref int tests)
        => PrepareAdaptivePairContactsWithCoveragePrediction(ref tests, false);

    private void PrepareAdaptivePairContactsWithCoveragePrediction(ref int tests, bool predictionPrepared)
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        if (!adaptiveFrontierBegun) throw new RigidBodyException("RICE_ADAPTIVE_FRONTIER");
        // This receipt belongs only to this current-discovery call. Velocity,
        // width, clocks and mappings are refreshed before its first use, and
        // future/guard paths never consume it.
        Array.Clear(adaptiveCurrentAllowanceValid);
        // The caller just cleared activePersistentFlags. Recheck will set only
        // ranks whose current contact has actually been activated again.
        Array.Clear(adaptivePreparedPairRanks, 0, (adaptiveMappedPairCount + 63) / 64);
        UpdateAdaptiveMovementClocks();
        // Keep the original checked clock updates ahead of receipt consumption.
        // The immediate caller has the same velocity and dt as successful
        // Coverage; direct private callers keep the original preparation path.
        if (predictionPrepared) ReuseAdaptiveCurrentPrediction();
        else UpdateAdaptivePendingMovement(adaptiveDiscoveryStep);
        if (!adaptiveMappingValid || adaptiveMappingRevision != pairRevision) SyncAdaptivePairMapping();
        Array.Clear(adaptiveExpiryChanged);
        int dirty = 0;
        for (int body = 0; body < Count; body++)
            if (adaptiveMinimumExpiry[body] != long.MaxValue
                && CurrentAdaptiveAllowance(body) >= adaptiveMinimumExpiry[body]) dirty++;
        if (dirty > Count / 4)
        {
            PrepareDenseAdaptivePairs(ref tests, dirty);
            return;
        }
        if (adaptiveQueueGeneration == int.MaxValue)
        { Array.Clear(adaptiveQueuedAt); adaptiveQueueGeneration = 0; }
        adaptiveQueueGeneration++; adaptiveQueueCount = 0;
        int initiallySeparated = adaptiveCurrentSeparated;

        // Only current positive/unknown candidates need visiting unconditionally.
        // Negative slots are reached through exhausted endpoint allowances below.
        for (int at = 0; at < adaptiveActiveCount; at++)
        {
            QueueAdaptivePair(adaptiveActivePairs[at]);
            adaptiveActivePairVisits++;
        }
        for (int body = 0; body < Count; body++)
        {
            if (adaptiveMinimumExpiry[body] == long.MaxValue
                || CurrentAdaptiveAllowance(body) < adaptiveMinimumExpiry[body]) continue;
            adaptiveDirtyBodies++; adaptiveExpiryChanged[body] = true;
            for (int slot = adaptiveIncidentHeads[body]; slot >= 0;)
            {
                ref var pair = ref adaptivePairSlots[slot]; adaptiveIncidentVisits++;
                int next = body == pair.A ? pair.NextA : pair.NextB;
                if (pair.Roster == adaptiveRosterGeneration && pair.State == AdaptivePairState.Separated
                    && (CurrentAdaptiveAllowance(pair.A) >= pair.ExpiryA
                        || CurrentAdaptiveAllowance(pair.B) >= pair.ExpiryB))
                    QueueAdaptivePair(slot);
                slot = next;
            }
        }
        // Discovery writes disjoint pair-owned witnesses, without applying any
        // impulse. The caller orders ALL active rows canonically before solving.
        // Sorting this discovery queue would not change authority.
        int separatedVisits = 0;
        for (int at = 0; at < adaptiveQueueCount; at++)
        {
            int slot = adaptivePairQueue[at];
            if (adaptivePairSlots[slot].State == AdaptivePairState.Separated) separatedVisits++;
            RecheckAdaptivePair(slot, ref tests);
        }
        long retained = initiallySeparated - separatedVisits;
        adaptiveNegativeProofReuses += retained;
        sphereSeparationProofReuses = checked(sphereSeparationProofReuses + (int)retained);
        // Reproof/removal may raise an endpoint's minimum. Scan each affected
        // body's incident list once after all canonical updates, not per pair.
        for (int body = 0; body < Count; body++)
            if (adaptiveExpiryChanged[body]) RecomputeAdaptiveMinimumExpiry(body);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long CurrentAdaptiveAllowance(int body)
    {
        if (adaptiveCurrentAllowanceValid[body])
        {
            adaptiveCurrentAllowanceReuses++;
            return adaptiveCurrentAllowances[body];
        }
        // Nonparticipating bodies are not evaluated eagerly. If an endpoint
        // was absent from the body gate, retain this original checked callsite.
        adaptiveCurrentAllowanceEvaluations++;
        long allowance = checked(adaptiveMovementClocks[body] + adaptivePendingMovement[body]);
        adaptiveCurrentAllowances[body] = allowance;
        adaptiveCurrentAllowanceValid[body] = true;
        return allowance;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void PrepareDenseAdaptivePairs(ref int tests, int dirty)
    {
        // Dense changed regions favor one linear roster pass over repeated
        // incident walks. Retain unexpired negative proofs in that pass.
        adaptiveDirtyBodies += dirty;
        adaptiveActivePairVisits += adaptiveActiveCount;
        Array.Fill(adaptiveMinimumExpiry, long.MaxValue);
        for (int p = 0; p < adaptiveMappedPairCount; p++)
        {
            int slot = adaptivePairMapping[p]; ref var pair = ref adaptivePairSlots[slot];
            adaptiveDensePairVisits++;
            if (pair.State == AdaptivePairState.Separated
                && CurrentAdaptiveAllowance(pair.A) < pair.ExpiryA
                && CurrentAdaptiveAllowance(pair.B) < pair.ExpiryB)
            { adaptiveNegativeProofReuses++; sphereSeparationProofReuses++; }
            else RecheckAdaptivePair(slot, ref tests);
            // Recheck changes only this pair's state/expiry. Fold the endpoint
            // minimum rebuild into the same ordered discovery pass.
            if (pair.State != AdaptivePairState.Separated) continue;
            adaptiveMinimumExpiry[pair.A] = Math.Min(adaptiveMinimumExpiry[pair.A], pair.ExpiryA);
            adaptiveMinimumExpiry[pair.B] = Math.Min(adaptiveMinimumExpiry[pair.B], pair.ExpiryB);
        }
    }

    private void UpdateAdaptiveMovementClocks()
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        long x = 0, y = 0, z = 0;
        for (int body = 0; body < Count; body++)
        {
            var movement = candidatePosition[body] - adaptiveLastPositions[body];
            adaptiveMovements[body] = movement;
            x = checked(x + movement.XRaw); y = checked(y + movement.YRaw); z = checked(z + movement.ZRaw);
        }
        // Any one shared translation cancels exactly from pair deltas. Measure
        // already-rounded actual COM increments; no unrounded velocity estimate
        // or tolerance can undercount movement at this discovery boundary.
        var common = new GrainVector(x / Count, y / Count, z / Count);
        for (int body = 0; body < Count; body++)
        {
            adaptiveMovementClocks[body] = checked(adaptiveMovementClocks[body]
                + Manhattan(adaptiveMovements[body] - common));
            adaptiveLastPositions[body] = candidatePosition[body];
        }
    }

    private void UpdateAdaptivePendingMovement(GrainScalar dt)
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        long x = 0, y = 0, z = 0;
        for (int body = 0; body < Count; body++)
        {
            x = checked(x + candidateVelocity[body].XRaw);
            y = checked(y + candidateVelocity[body].YRaw);
            z = checked(z + candidateVelocity[body].ZRaw);
        }
        var common = new GrainVector(x / Count, y / Count, z / Count);
        for (int body = 0; body < Count; body++)
            // The two endpoints' separately rounded residual increments differ
            // from their relative sweep by <=1 raw/component. Reserve 8 raw.
            adaptivePendingMovement[body] = checked(Manhattan((candidateVelocity[body] - common) * dt) + 8);
    }

    private void SyncAdaptivePairMapping()
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        // Within one complete coverage epoch, domains only append candidates.
        // Keep the existing prefix mapping, active set and endpoint minima.
        int first = adaptiveMappingValid ? adaptiveMappedPairCount : 0;
        if (first > pairCount) throw new RigidBodyException("RICE_ADAPTIVE_ROSTER");
        if (!adaptiveMappingValid)
        {
            Array.Clear(adaptivePreparedPairRanks);
            adaptiveRosterGeneration = checked(adaptiveRosterGeneration + 1);
            adaptiveActiveCount = adaptiveCurrentSeparated = 0;
            Array.Fill(adaptiveMinimumExpiry, long.MaxValue);
        }
        adaptiveCandidateSyncs++;
        for (int p = first; p < pairCount; p++)
        {
            var (a, b) = pairs[p];
            if (a < 0 || b >= Count || a >= b) throw new RigidBodyException("RICE_ADAPTIVE_PAIR");
            int key = checked(a * 1024 + b + 1);
            int hash = (int)(unchecked((uint)key * 2654435761U) >> 15);
            while (adaptivePairKeys[hash] != 0 && adaptivePairKeys[hash] != key)
                hash = (hash + 1) & (AdaptivePairHashCapacity - 1);
            int slot;
            if (adaptivePairKeys[hash] == key) slot = adaptivePairHashSlots[hash];
            else
            {
                if (adaptivePairCount == AdaptivePairCapacity)
                    throw new RigidBodyException("RICE_ADAPTIVE_CANDIDATE_COUNT");
                slot = adaptivePairCount++;
                adaptivePairSlots[slot] = new() { A = a, B = b, Key = key, ContactSlot = -2,
                    NextA = adaptiveIncidentHeads[a], NextB = adaptiveIncidentHeads[b], ActiveIndex = -1 };
                adaptiveIncidentHeads[a] = adaptiveIncidentHeads[b] = slot;
                adaptivePairKeys[hash] = key; adaptivePairHashSlots[hash] = slot;
            }
            ref var pair = ref adaptivePairSlots[slot];
            if (pair.Roster == adaptiveRosterGeneration) throw new RigidBodyException("RICE_ADAPTIVE_DUPLICATE_PAIR");
            pair.Roster = adaptiveRosterGeneration; pair.RosterIndex = p;
            adaptivePairMapping[p] = slot; adaptiveCandidateMappings++;
            UpdateAdaptivePreparedPairRank(ref pair);
            if (pair.State == AdaptivePairState.Separated)
            {
                pair.ActiveIndex = -1; adaptiveCurrentSeparated++;
                adaptiveMinimumExpiry[a] = Math.Min(adaptiveMinimumExpiry[a], pair.ExpiryA);
                adaptiveMinimumExpiry[b] = Math.Min(adaptiveMinimumExpiry[b], pair.ExpiryB);
            }
            else
            {
                pair.ActiveIndex = adaptiveActiveCount;
                adaptiveActivePairs[adaptiveActiveCount++] = slot;
            }
        }
        adaptiveMappingRevision = pairRevision; adaptiveMappedPairCount = pairCount; adaptiveMappingValid = true;
    }

    private void PrepareAdaptivePairSubset(bool future)
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        if (adaptiveSubsetGeneration == int.MaxValue)
        { Array.Clear(adaptiveSubsetBitGenerations); adaptiveSubsetGeneration = 0; }
        adaptiveSubsetGeneration++; adaptiveSubsetRoot = 0; adaptiveSubsetDense = false;
        int dirty = 0;
        // A changed mean velocity changes pending motion even for untouched
        // Bodies. Preserve the complete endpoint gate before following edges.
        for (int body = 0; body < Count; body++)
        {
            adaptiveSubsetBodyChecks++;
            if (adaptiveMinimumExpiry[body] != long.MaxValue
                && checked(adaptiveMovementClocks[body] + adaptivePendingMovement[body]) >= adaptiveMinimumExpiry[body])
                adaptiveSubsetDirtyBodies[dirty++] = body;
        }
        if (dirty > Count / 4)
        {
            // Dense endpoint changes favor the old linear, ordered traversal
            // over walking the same incident edge from both endpoints.
            adaptiveSubsetDense = true; adaptiveSubsetDenseFallbacks++;
            return;
        }
        AddAdaptiveActiveSubset(future);
        for (int at = 0; at < dirty; at++)
        {
            int body = adaptiveSubsetDirtyBodies[at]; long minimum = long.MaxValue;
            for (int slot = adaptiveIncidentHeads[body]; slot >= 0;)
            {
                ref var pair = ref adaptivePairSlots[slot]; adaptiveSubsetIncidentVisits++;
                bool endpointA = body == pair.A;
                if (pair.Roster == adaptiveRosterGeneration && pair.State == AdaptivePairState.Separated)
                {
                    minimum = Math.Min(minimum, endpointA ? pair.ExpiryA : pair.ExpiryB);
                    if (checked(adaptiveMovementClocks[pair.A] + adaptivePendingMovement[pair.A]) >= pair.ExpiryA
                        || checked(adaptiveMovementClocks[pair.B] + adaptivePendingMovement[pair.B]) >= pair.ExpiryB)
                        AddAdaptiveSubsetPair(pair.RosterIndex);
                }
                slot = endpointA ? pair.NextA : pair.NextB;
            }
            // Sep removals leave a conservative old low minimum. Refresh it
            // during the incident walk already required by that low value.
            adaptiveMinimumExpiry[body] = minimum;
        }
    }

    private void AddAdaptiveActiveSubset(bool future)
    {
        for (int at = 0; at < adaptiveActiveCount; at++)
        {
            ref var pair = ref adaptivePairSlots[adaptiveActivePairs[at]]; adaptiveSubsetActiveVisits++;
            if (future && pair.State == AdaptivePairState.Active && pair.ContactSlot >= 0
                && activePersistentFlags[pair.ContactSlot]) continue;
            AddAdaptiveSubsetPair(pair.RosterIndex);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AddAdaptiveSubsetPair(int index)
        => AddAdaptiveSubsetWord(index >> 6, 1UL << (index & 63));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AddAdaptiveSubsetWord(int word, ulong bits)
    {
        if (bits == 0) return;
        if (adaptiveSubsetBitGenerations[word] != adaptiveSubsetGeneration)
        {
            adaptiveSubsetBitGenerations[word] = adaptiveSubsetGeneration; adaptiveSubsetBits[word] = 0;
            int group = word >> 6; ulong rootBit = 1UL << group;
            if ((adaptiveSubsetRoot & rootBit) == 0)
            { adaptiveSubsetRoot |= rootBit; adaptiveSubsetGroups[group] = 0; }
            adaptiveSubsetGroups[group] |= 1UL << (word & 63);
        }
        adaptiveSubsetBits[word] |= bits;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool NextAdaptiveSubsetPair(ref AdaptiveSubsetCursor cursor, out int index)
    {
        // Cursor words are private copies: a zero-row future collection can be
        // augmented with Active pairs and reused by the following guard.
        while (true)
        {
            if (cursor.Pairs != 0)
            {
                int bit = BitOperations.TrailingZeroCount(cursor.Pairs);
                cursor.Pairs &= cursor.Pairs - 1; index = (cursor.WordIndex << 6) + bit; return true;
            }
            if (cursor.Group != 0)
            {
                int bit = BitOperations.TrailingZeroCount(cursor.Group);
                cursor.Group &= cursor.Group - 1; cursor.WordIndex = (cursor.GroupIndex << 6) + bit;
                cursor.Pairs = adaptiveSubsetBits[cursor.WordIndex]; continue;
            }
            if (cursor.Root != 0)
            {
                cursor.GroupIndex = BitOperations.TrailingZeroCount(cursor.Root);
                cursor.Root &= cursor.Root - 1; cursor.Group = adaptiveSubsetGroups[cursor.GroupIndex]; continue;
            }
            index = -1; return false;
        }
    }

    private void QueueAdaptivePair(int slot)
    {
        if (adaptiveQueuedAt[slot] == adaptiveQueueGeneration) return;
        if (adaptiveQueueCount == AdaptivePairCapacity) throw new RigidBodyException("RICE_ADAPTIVE_FRONTIER_COUNT");
        adaptiveQueuedAt[slot] = adaptiveQueueGeneration;
        adaptivePairQueue[adaptiveQueueCount++] = slot;
    }

    private void RecheckAdaptivePair(int slot, ref int tests)
    {
        adaptivePairRechecks++;
        ref var pair = ref adaptivePairSlots[slot];
        int a = pair.A, b = pair.B; long reach = 2 * Radius + S / 10;
        var delta = candidatePosition[b] - candidatePosition[a];
        bool axisNear = Math.Abs(delta.XRaw) <= reach + 4 && Math.Abs(delta.YRaw) <= reach + 4 && Math.Abs(delta.ZRaw) <= reach + 4;
        ulong? currentSquare = axisNear ? Squared(delta) : null;
        bool currentContact = axisNear && currentSquare.GetValueOrDefault() <= (ulong)(reach * reach);
        bool futureContact = false;
        if (!futureContact && !currentContact)
        {
            var predicted = (candidateVelocity[b] - candidateVelocity[a]) * adaptiveDiscoveryStep;
            // Outside the current skin, a smaller move cannot reach the
            // narrower future-impact neighborhood. Avoid an Int128 projection.
            futureContact = AdaptiveFutureImpact(delta, predicted);
        }
        if (!futureContact && !axisNear)
        {
            CertifyAdaptiveSeparatedPair(slot, delta, reach);
            return;
        }
        int first = pair.ContactSlot;
        if (first == -2) pair.ContactSlot = first = FindPersistent(a, b, 0);
        // Positive warm correspondence always precedes a negative proof.
        if (first >= 0 && PersistentPairDriftValid(first, delta))
        {
            reusedManifolds++; ActivatePersistent(first);
            SetAdaptiveActive(slot, AdaptivePairState.Active); return;
        }
        if (!futureContact && pair.State == AdaptivePairState.Separated
            && Manhattan(delta - pair.RelativePosition) < pair.Margin)
        {
            adaptiveNegativeProofReuses++; sphereSeparationProofReuses++;
            CertifyAdaptiveSeparatedPair(slot, delta, reach); return;
        }
        manifoldRefreshes++; tests++;
        if (futureContact || currentContact)
        {
            pair.ContactSlot = AppendPersistentPair(a, b, 0, candidatePosition[a], candidatePosition[b], delta, first, currentSquare);
            SetAdaptiveActive(slot, AdaptivePairState.Active);
        }
        else CertifyAdaptiveSeparatedPair(slot, delta, reach);
    }

    private void CertifyAdaptiveSeparatedPair(int slot, GrainVector delta, long reach)
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        ref var pair = ref adaptivePairSlots[slot];
        long margin = checked(LengthFloor(delta) - reach - 64);
        if (margin <= 0) { SetAdaptiveActive(slot, AdaptivePairState.Unknown); return; }
        // L1 of relative drift <= the sum of both endpoint clock increments.
        // With integral clocks and strict expiry tests, each endpoint can spend
        // its quota inclusively and their sum is at most Margin-1.
        long allowance = margin - 1, quotaA = allowance / 2, quotaB = allowance - quotaA;
        pair.ExpiryA = checked(adaptiveMovementClocks[pair.A] + quotaA + 1);
        pair.ExpiryB = checked(adaptiveMovementClocks[pair.B] + quotaB + 1);
        pair.Margin = margin; pair.RelativePosition = delta;
        adaptiveExpiryChanged[pair.A] = adaptiveExpiryChanged[pair.B] = true;
        if (pair.State != AdaptivePairState.Separated)
        {
            RemoveAdaptiveActive(slot);
            pair.State = AdaptivePairState.Separated; adaptiveCurrentSeparated++;
        }
        UpdateAdaptivePreparedPairRank(ref pair);
    }

    private void SetAdaptiveActive(int slot, AdaptivePairState state)
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        ref var pair = ref adaptivePairSlots[slot];
        if (pair.State == AdaptivePairState.Separated)
        {
            adaptiveCurrentSeparated--;
            adaptiveExpiryChanged[pair.A] = adaptiveExpiryChanged[pair.B] = true;
        }
        pair.State = state; pair.Margin = 0;
        UpdateAdaptivePreparedPairRank(ref pair);
        if (pair.ActiveIndex < 0)
        {
            if (adaptiveActiveCount == AdaptivePairCapacity) throw new RigidBodyException("RICE_ADAPTIVE_ACTIVE_COUNT");
            pair.ActiveIndex = adaptiveActiveCount; adaptiveActivePairs[adaptiveActiveCount++] = slot;
        }
    }

    private void RemoveAdaptiveActive(int slot)
    {
        ref var pair = ref adaptivePairSlots[slot];
        if (pair.ActiveIndex < 0) return;
        int moved = adaptiveActivePairs[--adaptiveActiveCount];
        adaptiveActivePairs[pair.ActiveIndex] = moved;
        adaptivePairSlots[moved].ActiveIndex = pair.ActiveIndex;
        pair.ActiveIndex = -1;
    }

    private void RecomputeAdaptiveMinimumExpiry(int body)
    {
        long minimum = long.MaxValue;
        for (int slot = adaptiveIncidentHeads[body]; slot >= 0;)
        {
            ref var pair = ref adaptivePairSlots[slot]; adaptiveIncidentVisits++;
            bool endpointA = body == pair.A;
            if (pair.Roster == adaptiveRosterGeneration && pair.State == AdaptivePairState.Separated)
                minimum = Math.Min(minimum, endpointA ? pair.ExpiryA : pair.ExpiryB);
            slot = endpointA ? pair.NextA : pair.NextB;
        }
        adaptiveMinimumExpiry[body] = minimum;
    }
}
