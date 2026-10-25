using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // Fuse the two sparse-pass incident walks. No arithmetic
    // solve, generation, current-seed order or public logical work is changed.
#if RICE_SUPPORT_UNION_AUDIT
    private const bool SupportUnionAuditCompiled = true;
#else
    private const bool SupportUnionAuditCompiled = false;
#endif
    private bool adaptiveSupportUnionEnabled = true;
    private bool adaptiveSupportUnionPassActive;
    private long auditLoadNextSupportLegacyPostpassLinkedVisits;
    private long auditLoadNextSupportUnionCandidateEdges, auditLoadNextSupportUnionPostpassRows;
    private long auditLoadNextSupportUnionDuplicateEdges, auditLoadNextSupportUnionWords;
    private long auditLoadNextSupportUnionPasses, auditLoadNextSupportUnionClearWords;

    private void ResetAdaptiveSupportUnionWork()
    {
        _ = SupportUnionAuditCompiled; // Metadata for the external focused consumer; no primary IL cost.
        auditLoadNextSupportLegacyPostpassLinkedVisits = 0;
        auditLoadNextSupportUnionCandidateEdges = auditLoadNextSupportUnionPostpassRows = 0;
        auditLoadNextSupportUnionDuplicateEdges = auditLoadNextSupportUnionWords = 0;
        auditLoadNextSupportUnionPasses = auditLoadNextSupportUnionClearWords = 0;
        adaptiveSupportUnionPassActive = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void BeginAdaptiveSupportUnionPass(int words)
    {
        adaptiveSupportUnionPassActive = adaptiveSupportUnionEnabled;
        if (!adaptiveSupportUnionPassActive) return;
        // The call already consumed/invalidated its roster receipt and, on a
        // hit, PrepareAdaptiveSupportRosterFromReceipt read all seed words.
        // Each later valid receipt collection clears this array before use.
        // Clear only the active prefix; no higher rank is read or written here.
        Array.Clear(adaptiveSupportRosterSeeds, 0, words);
        AuditAdaptiveSupportUnionClear(words);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RecordAdaptiveSupportUnionRank(int rank)
    {
        int word = rank >> 6; ulong bit = 1UL << (rank & 63);
        // Conditional removes the duplicate test and its array read from the
        // primary product along with the diagnostic method call.
        AuditAdaptiveSupportUnionCandidate((adaptiveSupportRosterSeeds[word] & bit) != 0);
        // Provisional candidates do NOT call SeedAdaptiveSupport and therefore
        // cannot suppress or add a logical seed. Existing Unsafe Next seeds
        // and the final GateChanged filter retain their original 0->1 counts.
        adaptiveSupportRosterSeeds[word] |= bit;
    }

    private void CompleteAdaptiveSupportUnionPass(int words)
    {
        AuditAdaptiveSupportUnionPass();
        for (int word = 0; word < words; word++)
        {
            AuditAdaptiveSupportUnionWord();
            ulong bits = adaptiveSupportRosterSeeds[word];
            while (bits != 0)
            {
                int rank = (word << 6) + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                int index = activePersistent[rank];
                AuditAdaptiveSupportUnionRow();
                if (AdaptiveSupportGateChanged(index)) SeedAdaptiveSupport(adaptiveSupportNext, rank);
            }
        }
    }

    // A separately built audit product measures actual management work. All
    // calls, including diagnostic-only arguments, vanish from the primary IL.
    [Conditional("RICE_SUPPORT_UNION_AUDIT")]
    private void AuditAdaptiveSupportUnionClear(int words)
    { unchecked { auditLoadNextSupportUnionClearWords += words; } }

    [Conditional("RICE_SUPPORT_UNION_AUDIT")]
    private void AuditAdaptiveSupportUnionCandidate(bool duplicate)
    {
        unchecked
        {
            auditLoadNextSupportUnionCandidateEdges++;
            if (duplicate) auditLoadNextSupportUnionDuplicateEdges++;
        }
    }

    [Conditional("RICE_SUPPORT_UNION_AUDIT")]
    private void AuditAdaptiveSupportUnionPass()
    { unchecked { auditLoadNextSupportUnionPasses++; } }

    [Conditional("RICE_SUPPORT_UNION_AUDIT")]
    private void AuditAdaptiveSupportUnionWord()
    { unchecked { auditLoadNextSupportUnionWords++; } }

    [Conditional("RICE_SUPPORT_UNION_AUDIT")]
    private void AuditAdaptiveSupportUnionRow()
    { unchecked { auditLoadNextSupportUnionPostpassRows++; } }

    [Conditional("RICE_SUPPORT_UNION_AUDIT")]
    private void AuditAdaptiveSupportUnionLegacyVisit()
    { unchecked { auditLoadNextSupportLegacyPostpassLinkedVisits++; } }

}
