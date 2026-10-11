using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    // Current-roster ranks, never contact-slot or snapshot identities. A set bit
    // certifies precisely the old Future early exit: Active + activated row.
    private ulong[] adaptivePreparedPairRanks = [];
    private long adaptiveFuturePreparedSkips, adaptiveFutureRankWords;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void UpdateAdaptivePreparedPairRank(ref AdaptivePairSlot pair)
    {
        if (adaptiveRosterGeneration == 0 || pair.Roster != adaptiveRosterGeneration) return;
        int rank = pair.RosterIndex, word = rank >> 6;
        ulong bit = 1UL << (rank & 63);
        bool prepared = pair.State == AdaptivePairState.Active && pair.ContactSlot >= 0
            && activePersistentFlags[pair.ContactSlot];
        if (prepared) adaptivePreparedPairRanks[word] |= bit;
        else adaptivePreparedPairRanks[word] &= ~bit;
    }

    private bool NextAdaptiveDenseFutureRank(ref int word, ref ulong remaining, out int rank)
    {
        while (remaining == 0)
        {
            word++;
            if (word >= (pairCount + 63) / 64) { rank = -1; return false; }
            ulong mask = ulong.MaxValue;
            if ((word + 1) * 64 > pairCount) mask >>= 64 - (pairCount & 63);
            ulong prepared = adaptivePreparedPairRanks[word] & mask;
            remaining = ~prepared & mask;
            adaptiveFutureRankWords++;
            adaptiveFuturePreparedSkips += BitOperations.PopCount(prepared);
            // The following guard still needs these Active ranks. Collect them
            // once wordwise while selecting Future's complement; expired and
            // Unknown ranks are added by the original Future loop.
            AddAdaptiveSubsetWord(word, prepared);
        }
        int bit = BitOperations.TrailingZeroCount(remaining);
        remaining &= remaining - 1;
        rank = (word << 6) + bit;
        return true;
    }
}
