using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Engine.Core.Jobs;

namespace Engine.Physics.SoftStep;

// Workers of one tick (spec §11.1). With W workers, one JobScheduler run of W jobs; every job runs
// TickProgram. Work is cut into blocks of fixed size (not derived from W) and taken from one
// shared counter; a barrier separates stages. Each block reads only data finished before its
// stage and writes only its own slots; counts are integer sums and float minima/maxima, which do
// not depend on the order. The result is therefore the same bits for every W and every schedule.
public sealed partial class SoftWorld
{
    private const int BodyBlock = 64, PairBlock = 32, SolveBlock = 16, GroupBlock = 32, WideBlock = 8, IntegrateBlock = 256, RefreshBlock = 256, EndBlock = 128, NarrowBlock = 128;
    /// <summary>Colours of the contact graph; pairs that fit none are solved after them on one worker.</summary>
    internal const int MaxColors = 32;
    /// <summary>A colour with fewer pairs is solved with the overflow (one worker): a barrier costs more than it saves.</summary>
    internal const int MinColorPairs = 64;

    /// <summary>
    /// Worker threads for <see cref="Step"/> (not saved, not part of the result). Null or one worker: the calling
    /// thread. With W workers each tick runs W jobs on the scheduler, which must not run another graph at the same
    /// time. The result is the same bits for every scheduler and worker count (spec §11.1).
    /// </summary>
    public JobScheduler? Scheduler { get; set; }

    private int workers = 1;
    private int claim, barrierArrived, barrierPhase;
    private volatile bool abortTick;
    private Exception? workerFailure;
    private JobGraph? graph;
    private JobScheduler? graphScheduler;

    // Per-worker counters: ints with a stride of 16 (64 bytes), floats with a stride of 16.
    private const int StatRefits = 0, StatSpeculative = 1, StatWarm = 2, StatLinearClamps = 3, StatAngularClamps = 4, StatPositionClamps = 5,
        StatRefreshed = 6, StatCarry = 7, StatManifolds = 8, StatPoints = 9, StatNonFinite = 10, StatMatched = 11, Stride = 16;
    private const int FloatMaxLinear = 0, FloatMaxAngular = 1, FloatDeepest = 2;
    private int[] workerInts = new int[Stride];
    private float[] workerFloats = new float[Stride];

    // Colours of this tick: colorPairs[colorStart[c] .. colorStart[c + 1]) are the pairs of colour c in
    // key order; colour MaxColors is the overflow. colorBits: one bit per body and colour.
    private int[] pairColor = new int[256];
    private int[] colorPairs = new int[256];
    private readonly int[] colorStart = new int[MaxColors + 2];
    private ulong[] colorBits = new ulong[MaxColors];
    private int colorUsed;
    // Overflow pairs without points at colouring: colorPairs[overflowEmpty .. overflow end). Those with points after the
    // last refresh: late[0 .. lateCount), in key order.
    private int overflowEmpty, lateCount;
    private int[] late = new int[256];
    // S7: the late positions found by refresh block j: lateAt[j * RefreshBlock ..] (lateBlock[j] of them).
    private int[] lateAt = new int[256], lateBlock = new int[16];
    private int wakeSeen;

    // Broad-phase candidates found by each worker (the order of the lists does not matter: they are sorted by key).
    private SoftCandidateList[] workerCandidates = [new()];

    private static int Blocks(int count, int size) => count <= 0 ? 0 : (count - 1) / size + 1;

    private int Claim() => Interlocked.Increment(ref claim) - 1;

    // True for exactly one worker in the stage (the stage is then one block).
    private bool ClaimSingle() => Interlocked.Increment(ref claim) == 1;

    // Waits until every worker reached it; the last one resets the block counter.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Barrier(ref int phase)
    {
        int p = phase;
        phase = p + 1;
        if (workers == 1) { claim = 0; return; }
        if (Interlocked.Increment(ref barrierArrived) == workers)
        {
            barrierArrived = 0;
            claim = 0;
            Volatile.Write(ref barrierPhase, p + 1);
            return;
        }
        var spin = new SpinWait();
        while (Volatile.Read(ref barrierPhase) == p)
        {
            if (abortTick) throw new WorkerAbort();
            spin.SpinOnce(-1);
        }
    }

    private sealed class WorkerAbort : Exception;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RunTick()
    {
        var scheduler = Scheduler;
        workers = scheduler is null ? 1 : Math2.Max(1, scheduler.WorkerCount);
        if (workerInts.Length < workers * Stride) { workerInts = new int[workers * Stride]; workerFloats = new float[workers * Stride]; }
        if (workerCandidates.Length < workers)
        {
            int old = workerCandidates.Length;
            Array.Resize(ref workerCandidates, workers);
            for (int i = old; i < workers; i++) workerCandidates[i] = new SoftCandidateList();
        }
        if (workers > 1) for (int i = 0; i < workers; i++) workerCandidates[i].GrowTo = mergedCount + mergedCount / 4;   // capacity only: room for the pair count to rise
        claim = 0; barrierArrived = 0; barrierPhase = 0; abortTick = false; workerFailure = null;
        if (workers == 1) { TickProgram(0); return; }
        if (graph is null || !ReferenceEquals(graphScheduler, scheduler))
        {
            // Built once per scheduler: Schedule copies the graph, the callbacks stay.
            var g = new JobGraph();
            for (int i = 0; i < workers; i++)
            {
                int index = i;
                g.Add(() => WorkerEntry(index));
            }
            graph = g;
            graphScheduler = scheduler;
        }
        scheduler!.ScheduleAndComplete(graph);   // the graph keeps its run state: no allocation per tick
        if (workerFailure is { } failure) ExceptionDispatchInfo.Throw(failure);
    }

    private void WorkerEntry(int w)
    {
        try { TickProgram(w); }
        catch (WorkerAbort) { }
        catch (Exception e)
        {
            Interlocked.CompareExchange(ref workerFailure, e, null);
            abortTick = true;
        }
    }

    private void ClearWorkerStats(int w)
    {
        Array.Clear(workerInts, w * Stride, Stride);
        Array.Clear(workerFloats, w * Stride, Stride);
    }

    private void AddStat(int w, int stat, int value) => workerInts[w * Stride + stat] += value;
    private void SetStat(int w, int stat, int value) => workerInts[w * Stride + stat] = value;
    private void MaxFloatStat(int w, int stat, float value)
    {
        ref float slot = ref workerFloats[w * Stride + stat];
        slot = SoftMath.Max(slot, value);
    }
    private void MinFloatStat(int w, int stat, float value)
    {
        ref float slot = ref workerFloats[w * Stride + stat];
        slot = SoftMath.Min(slot, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int SumStat(int stat)
    {
        int total = 0;
        for (int w = 0; w < workers; w++) total += workerInts[w * Stride + stat];
        return total;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private float MaxStat(int stat)
    {
        float m = 0f;
        for (int w = 0; w < workers; w++) m = SoftMath.Max(m, workerFloats[w * Stride + stat]);
        return m;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private float MinStat(int stat)
    {
        float m = 0f;
        for (int w = 0; w < workers; w++) m = SoftMath.Min(m, workerFloats[w * Stride + stat]);
        return m;
    }

    // Colours (spec §11.1): the pairs that can be solved this tick (no sleeping body; at least one
    // awake body: carried pairs are never solved) in key order, each into the first colour none of
    // whose dynamic bodies it shares. Static bodies and planes take no colour bit. A pair with no
    // points after the narrow phase goes to the overflow (the mid-tick refresh may give it points).
    // Marks the moving sides of a pair in colour c when neither is in it yet.
    private const int WideBuckets = 5;

    // Point count - 1 (0..3), or 4 for a pair with rolling resistance (solved with the scalar rows).
    private int PairBucket(int k) => pairActive[k] - 1;   // pairActive: 1..4 points, 5 rolling (FillManifold)

    private bool TakeColor(int c, int ia, int ib, byte[] frozen, int words)
    {
        bool dynA = frozen[ia] == 0, dynB = frozen[ib] == 0;
        int wa = ia >> 6, wb = ib >> 6, row = c * words;
        ulong ma = 1UL << (ia & 63), mb = 1UL << (ib & 63);
        if ((dynA && (colorBits[row + wa] & ma) != 0) || (dynB && (colorBits[row + wb] & mb) != 0)) return false;
        if (dynA) colorBits[row + wa] |= ma;
        if (dynB) colorBits[row + wb] |= mb;
        return true;
    }

    // S7 (spec §15): the class of pairs start..end-1 of narrow block blk, after their narrow phase (every round; the last
    // round's stays): -1 not solved (asleep, or both frozen), MaxColors no points (the overflow's empty part), -2 to colour
    // (listed in key order at colorList[start..]). The remembered colour of every pair is carried to the new set here.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ClassifyBlock(SoftBodyColumns b, int blk, int start, int end)
    {
        byte[] asleep = b.Asleep, frozen = scratch.Frozen;
        byte[] lastColor = contacts.Color, nextColor = nextContacts.Color;
        int active = 0, empty = 0;
        for (int k = start; k < end; k++)
        {
            int previous = pairPrevious[k];
            int last = previous >= 0 ? lastColor[previous] : SoftContactSet.NoColor;
            nextColor[k] = (byte)last;
            int slot = candidateSort[k];
            int ia = candidateA[slot], ib = candidateB[slot];
            if (asleep[ia] != 0 || asleep[ib] != 0 || (frozen[ia] != 0 && frozen[ib] != 0)) { pairColor[k] = -1; continue; }
            if (pairActive[k] == 0) { pairColor[k] = MaxColors; empty++; continue; }
            pairColor[k] = -2;
            colorList[start + active++] = k;
        }
        classActive[blk] = active;
        classEmpty[blk] = empty;
    }

    // After the last narrow round (one worker): the pairs to colour in all, and where each block's empty pairs go in the
    // overflow (after every pair to colour, in key order). classEmpty[blk] becomes the first of them.
    private void ClassPrefix(int pairs)
    {
        int active = 0, empty = 0;
        for (int blk = 0, blocks = Blocks(pairs, NarrowBlock); blk < blocks; blk++)
        {
            active += classActive[blk];
            int count = classEmpty[blk];
            classEmpty[blk] = empty;
            empty += count;
        }
        classActiveTotal = active;
        classEmptyTotal = empty;
    }

    // The empty pairs of narrow block blk into the overflow's empty part (beside ColorPairs, which writes only the
    // positions before it and only the class of listed pairs).
    private void PlaceEmpty(int blk, int start, int end)
    {
        int at = classActiveTotal + classEmpty[blk];
        for (int k = start; k < end; k++)
            if (pairActive[k] == 0 && pairColor[k] == MaxColors) colorPairs[at++] = k;
    }

    private int[] colorList = [], classActive = [], classEmpty = [];
    // S7: the slot of pair k's manifold (and its four points) in manifolds/points: the narrow block's first slots, in key
    // order (only pairs with points have one).
    private int[] pairSlot = [];
    private int classActiveTotal, classEmptyTotal;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ColorPairs(SoftBodyColumns b, int n, int pairs)
    {
        int words = (n >> 6) + 1;
        if (colorBits.Length < MaxColors * words) colorBits = new ulong[MaxColors * words * 2];
        Array.Clear(colorBits, 0, MaxColors * words);
        Span<int> counts = stackalloc int[MaxColors + 1];
        counts.Clear();
        byte[] frozen = scratch.Frozen;
        byte[] nextColor = nextContacts.Color;
        int used = 0, blocks = Blocks(pairs, NarrowBlock);
        // ClassifyBlock listed the pairs to colour (the others: not solved, or no points yet: the overflow's empty part).
        counts[MaxColors] = classEmptyTotal;
        // 1. In key order: a pair takes the colour it had last tick where that colour is free (the remembered colour
        // stays with pairs that are not solved now: asleep, or without points).
        for (int blk = 0; blk < blocks; blk++)
        for (int j = blk * NarrowBlock, je = j + classActive[blk]; j < je; j++)
        {
            int k = colorList[j];
            int last = nextColor[k];
            int slot = candidateSort[k];
            int ia = candidateA[slot], ib = candidateB[slot];
            if (last < MaxColors && TakeColor(last, ia, ib, frozen, words)) { pairColor[k] = last; counts[last]++; if (last + 1 > used) used = last + 1; }
        }
        // 2. In key order: the other pairs take the first free colour (none free: the overflow).
        for (int blk = 0; blk < blocks; blk++)
        for (int j = blk * NarrowBlock, je = j + classActive[blk]; j < je; j++)
        {
            int k = colorList[j];
            if (pairColor[k] != -2) continue;
            int slot = candidateSort[k];
            int ia = candidateA[slot], ib = candidateB[slot];
            int color = MaxColors;
            for (int c = 0; c < MaxColors; c++)
                if (TakeColor(c, ia, ib, frozen, words)) { color = c; break; }
            pairColor[k] = color;
            nextColor[k] = color < MaxColors ? (byte)color : SoftContactSet.NoColor;
            counts[color]++;
            if (color < MaxColors && color + 1 > used) used = color + 1;
        }
        // Small colours join the overflow; the others keep their order, renumbered from 0. (A rule of the counts only, so
        // the same for every worker count.)
        Span<int> remap = stackalloc int[MaxColors + 1];
        int kept = 0;
        for (int c = 0; c < used; c++)
        {
            if (counts[c] >= MinColorPairs) { remap[c] = kept; counts[kept++] = counts[c]; }
            else { remap[c] = MaxColors; counts[MaxColors] += counts[c]; }
        }
        for (int c = kept; c < MaxColors; c++) counts[c] = 0;
        remap[MaxColors] = MaxColors;
        if (kept != used)
            for (int blk = 0; blk < blocks; blk++)
            for (int j = blk * NarrowBlock, je = j + classActive[blk]; j < je; j++) { int k = colorList[j]; pairColor[k] = remap[pairColor[k]]; }
        used = kept;
        int start = 0;
        for (int c = 0; c <= MaxColors; c++) { colorStart[c] = start; start += counts[c]; }
        colorStart[MaxColors + 1] = start;
        // Colours above the used ones are empty: their start is the overflow's start. The overflow holds first the
        // pairs with points (small colours, colour overflow) in key order, then from overflowEmpty the pairs without
        // points in key order; of those only the ones a refresh gave points are solved (overflowLate).
        // S7 (spec §15): within a colour the pairs are ordered by their point count (1 to 4, then the pairs with rolling
        // resistance), each count in key order, so a lane group of four has the same count in most lanes. The pairs of a
        // colour share no moving body: their order does not change the result.
        Span<int> fill = stackalloc int[(MaxColors + 1) * WideBuckets];
        fill.Clear();
        int empty = classEmptyTotal;
        for (int blk = 0; blk < blocks; blk++)
        for (int j = blk * NarrowBlock, je = j + classActive[blk]; j < je; j++)
        {
            int k = colorList[j];
            int c = pairColor[k];
            if (c == MaxColors) continue;
            fill[c * WideBuckets + PairBucket(k)]++;
        }
        for (int c = 0; c < MaxColors; c++)
        {
            int at = colorStart[c];
            for (int q = 0; q < WideBuckets; q++) { int count = fill[c * WideBuckets + q]; fill[c * WideBuckets + q] = at; at += count; }
        }
        fill[MaxColors * WideBuckets] = colorStart[MaxColors];
        overflowEmpty = colorStart[MaxColors + 1] - empty;   // = classActiveTotal: PlaceEmpty writes the rest
        for (int blk = 0; blk < blocks; blk++)
        for (int j = blk * NarrowBlock, je = j + classActive[blk]; j < je; j++)
        {
            int k = colorList[j];
            int c = pairColor[k];
            if (c == MaxColors) colorPairs[fill[MaxColors * WideBuckets]++] = k;
            else colorPairs[fill[c * WideBuckets + PairBucket(k)]++] = k;
        }
        colorUsed = used;
        lateCount = 0;
        ReserveSleepEdges(colorStart[MaxColors + 1]);
    }
}

internal sealed class SoftCandidateList
{
    internal ulong[] Keys = new ulong[256];
    internal int[] A = new int[256], B = new int[256], Plane = new int[256];
    // After Sort: Keys ascending, Order[k] the entry of A, B, Plane for key k.
    internal int[] Order = new int[256];
    internal int Count;
    // S5: a list that grows takes at least this capacity (the last tick's merged candidates: no list can need more).
    // Which worker claims which block changes from tick to tick, so without it each list grew on its own for hundreds
    // of ticks after the scene had settled. Capacity only: the result does not depend on it.
    internal int GrowTo;

    private ulong[] keyTemp = [];
    private int[] orderTemp = [];

    // S7: a least-significant-digit radix sort (bytes, skipping the bytes all keys share). The keys of a list are
    // unique (a pair is reported once), so the sorted order is the one Array.Sort gives.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void Sort()
    {
        int n = Count;
        if (Order.Length < Keys.Length) Order = new int[Keys.Length];
        for (int k = 0; k < n; k++) Order[k] = k;
        if (n < 2) return;
        if (keyTemp.Length < Keys.Length) { keyTemp = new ulong[Keys.Length]; orderTemp = new int[Keys.Length]; }
        Span<int> histogram = stackalloc int[8 * 256];
        histogram.Clear();
        ulong[] source = Keys, target = keyTemp;
        int[] sourceOrder = Order, targetOrder = orderTemp;
        for (int i = 0; i < n; i++)
        {
            ulong key = source[i];
            for (int d = 0; d < 8; d++) histogram[(d << 8) | (int)((key >> (d << 3)) & 0xFF)]++;
        }
        for (int d = 0; d < 8; d++)
        {
            Span<int> h = histogram.Slice(d << 8, 256);
            int shift = d << 3;
            if (h[(int)((source[0] >> shift) & 0xFF)] == n) continue;   // the same byte in every key
            int sum = 0;
            for (int v = 0; v < 256; v++) { int c = h[v]; h[v] = sum; sum += c; }
            for (int i = 0; i < n; i++)
            {
                ulong key = source[i];
                int at = h[(int)((key >> shift) & 0xFF)]++;
                target[at] = key;
                targetOrder[at] = sourceOrder[i];
            }
            (source, target) = (target, source);
            (sourceOrder, targetOrder) = (targetOrder, sourceOrder);
        }
        // The sorted keys are in source: keep it as Keys (both buffers have the same length).
        Keys = source; keyTemp = target;
        Order = sourceOrder; orderTemp = targetOrder;
    }

    internal void Add(ulong key, int a, int b, int plane)
    {
        if (Count == Keys.Length)
        {
            int capacity = Math2.Max(Count * 2, GrowTo);
            Array.Resize(ref Keys, capacity); Array.Resize(ref A, capacity); Array.Resize(ref B, capacity); Array.Resize(ref Plane, capacity);
        }
        Keys[Count] = key; A[Count] = a; B[Count] = b; Plane[Count] = plane;
        Count++;
    }
}
