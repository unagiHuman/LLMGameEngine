using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // Call-local receipt from the Future-only canonical order to its immediate
    // support call. Within this interval active slots only append, their keys
    // and endpoints stay fixed, and impulse writes do not advance gate epochs.
    // Cold graph construction and direct private callers retain the full scan.
    private ulong[] adaptiveSupportRosterSeeds = [];
    private bool adaptiveSupportRosterReceiptValid;
    private int adaptiveSupportRosterRankedCount, adaptiveSupportRosterOldCount;
    private int adaptiveSupportRosterCount, adaptiveSupportRosterNewCount, adaptiveSupportRosterNewSeen;
    private int adaptiveSupportRosterMinChangedRank, adaptiveSupportRosterTopologyGeneration;
    private long adaptiveSupportRosterGeneration, adaptiveSupportRosterStepRaw;
    private long adaptiveSupportRosterReceiptCalls, adaptiveSupportRosterReceiptRows, adaptiveSupportRankPrefixReuses;

    private void InvalidateAdaptiveSupportRosterReceipt() => adaptiveSupportRosterReceiptValid = false;

    private bool BeginAdaptiveSupportRosterReceipt(GrainScalar dt, int newCount)
    {
        InvalidateAdaptiveSupportRosterReceipt();
        if (SolverMode != RiceSolverMode.SphereAdaptive || !adaptiveSupportCacheValid
            || !adaptiveSupportTopologyValid || !adaptiveSupportVelocityTrackingValid
            || adaptiveSupportStepRaw != dt.Raw || newCount <= 0
            || adaptiveSupportRosterRankedCount + newCount != activePersistentCount) return false;
        if (adaptiveSupportRosterSeeds.Length == 0)
            adaptiveSupportRosterSeeds = new ulong[(PersistentContactCapacity + 63) / 64];
        else Array.Clear(adaptiveSupportRosterSeeds);
        adaptiveSupportRosterOldCount = adaptiveSupportRosterRankedCount;
        adaptiveSupportRosterCount = activePersistentCount;
        adaptiveSupportRosterNewCount = newCount;
        adaptiveSupportRosterNewSeen = 0;
        adaptiveSupportRosterMinChangedRank = activePersistentCount;
        adaptiveSupportRosterTopologyGeneration = adaptiveSupportTopologyGeneration;
        adaptiveSupportRosterGeneration = adaptiveSupportGeneration;
        adaptiveSupportRosterStepRaw = dt.Raw;
        return true;
    }

    private void RecordAdaptiveSupportRosterRank(int index, int rank)
    {
        bool member = adaptiveSupportTopologyMembership[index] == adaptiveSupportTopologyGeneration;
        if (!member)
        {
            // Future excludes already-active slots. Its sorted new-row list
            // prepares every new active slot, setting Dirty before support.
            adaptiveSupportRosterNewSeen++;
            adaptiveSupportRosterMinChangedRank = Math.Min(adaptiveSupportRosterMinChangedRank, rank);
        }
        else if (adaptiveSupportRanks[index] != rank)
            adaptiveSupportRosterMinChangedRank = Math.Min(adaptiveSupportRosterMinChangedRank, rank);
        if (!member || adaptiveSupportDirty[index] || adaptiveSupportUnsafe[index] || AdaptiveSupportGateChanged(index))
            adaptiveSupportRosterSeeds[rank >> 6] |= 1UL << (rank & 63);
    }

    private bool FinishAdaptiveSupportRosterReceipt()
    {
        // A front insertion has no rank prefix to reuse. Keep its complete
        // old path, as well as any unexpected deletion/duplicate roster.
        return adaptiveSupportRosterReceiptValid = adaptiveSupportRosterMinChangedRank > 0
            && adaptiveSupportRosterNewSeen == adaptiveSupportRosterNewCount
            && adaptiveSupportRosterCount == activePersistentCount;
    }

    private bool ConsumeAdaptiveSupportRosterReceipt(GrainScalar dt, int newCount, bool prepared)
    {
        bool valid = prepared && adaptiveSupportRosterReceiptValid && adaptiveSupportCacheValid
            && adaptiveSupportTopologyValid && adaptiveSupportVelocityTrackingValid
            && adaptiveSupportStepRaw == dt.Raw && adaptiveSupportRosterStepRaw == dt.Raw
            && adaptiveSupportRosterGeneration == adaptiveSupportGeneration
            && adaptiveSupportRosterTopologyGeneration == adaptiveSupportTopologyGeneration
            && adaptiveSupportRosterCount == activePersistentCount
            && adaptiveSupportRosterNewCount == newCount
            && adaptiveSupportRosterOldCount == adaptiveSupportRosterRankedCount;
        InvalidateAdaptiveSupportRosterReceipt();
        return valid;
    }

    private void PrepareAdaptiveSupportRosterFromReceipt(int newCount)
    {
        // Only the suffix changes when sorted new slots insert into an active
        // roster with no removals. The old prefix already has exact ranks.
        for (int rank = adaptiveSupportRosterMinChangedRank; rank < activePersistentCount; rank++)
            adaptiveSupportRanks[activePersistent[rank]] = rank;
        // adaptiveNewRows is canonical sorted before Order, matching the old
        // full scan's new-edge insertion order and therefore each chain.
        for (int at = 0; at < newCount; at++)
        {
            int index = adaptiveNewRows[at]; ref var row = ref sphereNormalRows[index];
            adaptiveSupportNextA[index] = adaptiveSupportHeads[row.A]; adaptiveSupportHeads[row.A] = index;
            if (row.B >= 0)
            { adaptiveSupportNextB[index] = adaptiveSupportHeads[row.B]; adaptiveSupportHeads[row.B] = index; }
            adaptiveSupportTopologyMembership[index] = adaptiveSupportTopologyGeneration;
        }
        // Preserve the original logical graph and topology work. No checked
        // operation or impulse occurs before all of these registration counts.
        adaptiveSupportTopologyBuildRows += newCount;
        adaptiveSupportTopologyReuseRows += adaptiveSupportRosterOldCount;
        for (int word = 0; word < (activePersistentCount + 63) / 64; word++)
        {
            ulong bits = adaptiveSupportRosterSeeds[word];
            while (bits != 0)
            {
                int rank = (word << 6) + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                SeedAdaptiveSupport(adaptiveSupportCurrent, rank);
            }
        }
        adaptiveSupportRosterReceiptCalls++;
        adaptiveSupportRosterReceiptRows += activePersistentCount;
        adaptiveSupportRankPrefixReuses += adaptiveSupportRosterMinChangedRank;
    }
}
