using System.Runtime.CompilerServices;
using System.Diagnostics;

namespace Engine.Physics.SoftStep;

// One tick (spec §2, §10, §11). The parallel part runs as one program on every worker
// (SoftWorld.Workers.cs): stages of fixed blocks separated by barriers. A block's result depends
// only on its inputs and it writes only its own slots, so the result is the same bits for every
// worker count. Within a tick, manifold k belongs to candidate pair k (key order); its points are
// the slots 4k..4k+3.
//
// J24b: the per-tick methods carry AggressiveOptimization. Under CoreCLR's tiered JIT they otherwise ran as tier-0 code
// for the first ~40 ticks in which a path is hot (10,000 boxes collapsing at once: 28-35 ms per tick instead of 10-14 ms,
// the narrow phase 8 ms instead of 1.5 ms), because each newly compiled method delays the tier-up. The cost is the dynamic
// PGO of these methods (about 5% of a later tick). The code and its float results are the same; NativeAOT ignores it.
public sealed partial class SoftWorld
{
    private int statNewPairs, statRemovedPairs;
    // Per-tick shared inputs of the worker program.
    private SoftBodyColumns tickBodies = null!;
    private int tickN, tickPairs;
    private float tickDt;
    private bool repeatNarrow;
    // Previous-tick pair of each candidate (-1: new pair) and the wake marks of the narrow phase.
    private int[] pairPrevious = new int[256];
    private byte[] pairWake = new byte[256];
    // Non-zero while manifold k has points (the solver reads this instead of the manifold): S7, 1..4 the count, 5 rolling.
    private byte[] pairActive = new byte[256];
    // Candidate pairs of the last accepted tick (the manifold arrays describe them; diagnostics).
    private int solvedPairs;
    // Solver copies of the bodies (index n: the world slot), see SoftSolverBody.
    private SoftSolverBody[] solverBodies = new SoftSolverBody[64];
    private SoftSolverPose[] solverPoses = new SoftSolverPose[64];
    // Phase times of the running tick, written by worker 0 after the barriers.
    private long tOrder, tSweep;
    private long tBegin, tBroad, tNarrow, tColor, tPrepare, tSubsteps, tEnd, integrateTicks, solveTicks, refreshTicks;

    /// <summary>
    /// Advances one tick. All or nothing: when a non-finite value appears (internal
    /// contradiction) the tick throws SOFT_INTERNAL_NONFINITE and the world keeps the
    /// state, contacts and statistics of the last accepted tick.
    /// </summary>
    public SoftStepStatistics Step() => StepScaled(default, default);

    /// <summary>
    /// As <see cref="ScaleVelocities(ReadOnlySpan{float}, ReadOnlySpan{float})"/> followed by <see cref="Step"/> (the same
    /// bits), with the scaling part of the tick: when the tick is rejected, the velocities stay unscaled.
    /// </summary>
    public SoftStepStatistics StepScaled(ReadOnlySpan<float> linearFactors, ReadOnlySpan<float> angularFactors)
    {
        long t0 = Stopwatch.GetTimestamp();
        // Every dynamic body asleep: nothing can move or touch, and the full tick would give
        // the same state (spec §10.1). Only the tick advances.
        if (settings.SleepEnabled && !AnyAwakeDynamic(bodies)) return StepAllAsleep(t0);
        CheckVelocityFactors(bodies, linearFactors, angularFactors);
        var b = working;
        b.CopyFrom(bodies);
        ScaleVelocities(b, linearFactors, angularFactors);
        b.ClearWorldSlot();
        int n = b.Count;
        scratch.Reserve(b.Capacity);
        if (solverBodies.Length < b.Capacity) { solverBodies = new SoftSolverBody[b.Capacity]; solverPoses = new SoftSolverPose[b.Capacity]; }
        statWokenIslands = statSleptIslands = 0;
        statNewPairs = statRemovedPairs = 0;
        tickBodies = b; tickN = n; tickDt = 1f / settings.TickRate;
        integrateTicks = solveTicks = refreshTicks = 0;
        solvedPairs = 0;   // the manifold arrays are rewritten now: no diagnostics from them until accepted
        ReserveParts(b);
        WakeJointed(b);   // J24d: before the frozen marks (a joint to a moving body wakes a sleeping island)
        SetSoftness();   // S7: before the workers (the in-place preparation reads it while one worker colours)
        BeginSleep(n);
        RunTick();
        int matchedPairs = SumStat(StatMatched);
        statNewPairs = tickPairs - matchedPairs;
        statRemovedPairs = contacts.Count - matchedPairs;
        int refits = SumStat(StatRefits), speculative = SumStat(StatSpeculative), warm = SumStat(StatWarm);
        int linearClamps = SumStat(StatLinearClamps), angularClamps = SumStat(StatAngularClamps), positionClamps = SumStat(StatPositionClamps);
        int refreshed = SumStat(StatRefreshed), carry = SumStat(StatCarry), manifoldCount = SumStat(StatManifolds), pointCount = SumStat(StatPoints);
        bool finite = SumStat(StatNonFinite) == 0;
        float maxLinear = MaxStat(FloatMaxLinear), maxAngular = MaxStat(FloatMaxAngular), maxPenetration = -MinStat(FloatDeepest);
        long t5 = Stopwatch.GetTimestamp();
        int awake = settings.SleepEnabled ? UpdateSleep(b, n) : CountAwakeDynamic(b);
        if (!finite)
            throw new SoftPhysicsException("SOFT_INTERNAL_NONFINITE", $"tick {tick + 1}: a non-finite body value appeared; the world keeps tick {tick}.");
        long t6 = Stopwatch.GetTimestamp();

        // Accept: swap the state copies and the contact sets.
        (bodies, working) = (working, bodies);
        (contacts, nextContacts) = (nextContacts, contacts);
        if (jointTick) (jointImpulse, jointWork) = (jointWork, jointImpulse);   // J24d
        solvedPairs = tickPairs;
        tick++;
        LastStatistics = new SoftStepStatistics(tick, n, tickPairs, statNewPairs, statRemovedPairs, refits, manifoldCount, pointCount,
            speculative, warm, linearClamps, angularClamps, positionClamps, carry, maxPenetration, maxLinear, maxAngular,
            tBroad - tBegin, (tNarrow - tBroad) + refreshTicks, (tBegin - t0) + (tPrepare - tNarrow), solveTicks + (tEnd - tSubsteps) + (t6 - t5),
            integrateTicks, t6 - t0, refreshed, refreshTicks, awake, statWokenIslands, statSleptIslands)
        {
            Workers = workers, ColorCount = colorUsed, OverflowPairCount = overflowEmpty - colorStart[MaxColors], EmptyPairCount = colorStart[MaxColors + 1] - overflowEmpty,
            ColorTicks = tColor - tNarrow,
            BroadOrderTicks = tOrder - tBegin, BroadSweepTicks = tSweep - tOrder, BroadFinishTicks = tBroad - tSweep,
            BeginTicks = tBegin - t0, EndTicks = tEnd - tSubsteps, SleepTicks = t6 - t5,
        };
        return LastStatistics;
    }

    // ------------------------------------------------------------------ the worker program

    // Runs on every worker (worker 0 alone with one worker). Each stage takes fixed blocks; the
    // barrier after a stage makes its writes visible to the next.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void TickProgram(int w)
    {
        var b = tickBodies;
        int n = tickN;
        float dt = tickDt;
        int phase = 0;
        ClearWorkerStats(w);

        // Start of tick: rotation, inertia, shape per body; refit of the fat boxes.
        for (int blk = Claim(), blocks = Blocks(n + 1, BodyBlock); blk < blocks; blk = Claim())
        {
            int s = blk * BodyBlock, e = Math2.Min(s + BodyBlock, n + 1);
            BeginTick(b, s, e);
            Refit(b, s, Math2.Min(e, n), dt, w);
            if (partRanges.Length != 0) BeginParts(b, s, Math2.Min(e, n), dt);
        }
        Barrier(ref phase);
        if (w == 0) tBegin = Stopwatch.GetTimestamp();

        // Broad phase: the order (one worker); the sweep and plane tests per block into per-worker lists; then the
        // key sort, carried pairs and previous pairs (one worker). Keys are unique, so the sort gives one order
        // whatever list a candidate was found in.
        if (ClaimSingle()) SortOrder(b, n);
        Barrier(ref phase);
        for (int blk = Claim(), blocks = Blocks(n, StripBlock); blk < blocks; blk = Claim()) StripCountBlock(b, n, blk);
        Barrier(ref phase);
        if (ClaimSingle()) StripPrefix(n);
        Barrier(ref phase);
        for (int blk = Claim(), blocks = Blocks(n, StripBlock); blk < blocks; blk = Claim()) StripFillBlock(b, n, blk);
        Barrier(ref phase);
        if (w == 0) tOrder = Stopwatch.GetTimestamp();
        workerCandidates[w].Count = 0;
        int sweepBlocks = Blocks(sweepEntries, BodyBlock);
        for (int blk = Claim(), blocks = sweepBlocks + Blocks(n, BodyBlock); blk < blocks; blk = Claim())
        {
            if (blk < sweepBlocks)
            {
                int s = blk * BodyBlock;
                SweepBlock(b, s, Math2.Min(s + BodyBlock, sweepEntries), workerCandidates[w]);
            }
            else
            {
                int s = (blk - sweepBlocks) * BodyBlock;
                PlaneBlock(b, n, s, Math2.Min(s + BodyBlock, n), workerCandidates[w]);
            }
        }
        workerCandidates[w].Sort();   // this worker's list is complete: no block is left
        Barrier(ref phase);
        if (w == 0) tSweep = Stopwatch.GetTimestamp();
        // Merge of the workers' sorted lists in key ranges (the merged list is unique: the ranges change only who writes).
        // With sleeping bodies, the same stage also finds which previous pairs are carried (both sides frozen).
        long st0 = w == 0 ? Stopwatch.GetTimestamp() : 0;
        if (ClaimSingle()) SplitCandidates(b, n);
        Barrier(ref phase);
        long st1 = w == 0 ? Stopwatch.GetTimestamp() : 0;
        int mergeJobs = MergeParts + carriedBlocks;
        for (int p = Claim(); p < mergeJobs; p = Claim())
        {
            if (p < MergeParts) MergePart(p);
            else CarriedBlock(n, p - MergeParts);
        }
        Barrier(ref phase);
        long st2 = w == 0 ? Stopwatch.GetTimestamp() : 0;
        if (ClaimSingle()) BroadFinish(b, n);
        Barrier(ref phase);
        if (w == 0) { long st3 = Stopwatch.GetTimestamp(); StageTicks[0] += st1 - st0; StageTicks[1] += st2 - st1; StageTicks[2] += st3 - st2; }
        if (w == 0) tBroad = Stopwatch.GetTimestamp();
        int pairs = tickPairs;

        // Narrow phase; repeated while it wakes sleeping islands (spec §10.1). S7: the first round also finds each pair's
        // index in the previous tick (per block).
        for (bool first = true; ; first = false)
        {
            SetStat(w, StatWarm, 0); SetStat(w, StatSpeculative, 0);
            for (int blk = Claim(), blocks = Blocks(pairs, NarrowBlock); blk < blocks; blk = Claim())
            {
                int s = blk * NarrowBlock, e = Math2.Min(s + NarrowBlock, pairs);
                if (first) PreviousBlock(s, e, w);
                int cursor = s;   // S7: the block's pairs with points take its first slots of the manifold arrays
                for (int k = s; k < e; k++) NarrowPair(b, k, dt, w, ref cursor);
                ClassifyBlock(b, blk, s, e);
            }
            Barrier(ref phase);
            if (ClaimSingle())
            {
                repeatNarrow = GatherWakes(b, n, pairs);
                if (!repeatNarrow) ClassPrefix(pairs);
            }
            Barrier(ref phase);
            if (!repeatNarrow) break;
        }
        if (w == 0) tNarrow = Stopwatch.GetTimestamp();

        // S7: the colours of the solved pairs on one worker (block 0) while the others prepare the solved manifolds in
        // place, in pair order (the preparation does not depend on the colour or the position).
        var f = b.F;
        for (int blk = Claim(), blocks = 1 + Blocks(pairs, NarrowBlock); blk < blocks; blk = Claim())
        {
            if (blk == 0) { ColorPairs(b, n, pairs); PlanWide(); }
            else
            {
                int s = (blk - 1) * NarrowBlock, e = Math2.Min(s + NarrowBlock, pairs);
                PreparePairs(b, blk - 1);
                PlaceEmpty(blk - 1, s, e);
            }
        }
        Barrier(ref phase);
        if (w == 0) tColor = Stopwatch.GetTimestamp();
        int solvedCount = colorStart[MaxColors + 1];
        // S7: the colours by groups of four positions (gathered, then packed into the lane arrays), then the overflow.
        int groupBlocks = Blocks(wideGroups, GroupBlock), overflowStart = colorStart[MaxColors];
        for (int blk = Claim(), blocks = groupBlocks + Blocks(solvedCount - overflowStart, PairBlock); blk < blocks; blk = Claim())
        {
            if (blk < groupBlocks)
            {
                int g = blk * GroupBlock;
                PrepareGroups(f, g, Math2.Min(g + GroupBlock, wideGroups));
            }
            else
            {
                int s = overflowStart + (blk - groupBlocks) * PairBlock, e = Math2.Min(s + PairBlock, solvedCount);
                Gather(s, e);
            }
        }
        Barrier(ref phase);
        if (w == 0) tPrepare = Stopwatch.GetTimestamp();
        if (jointTick) { if (ClaimSingle()) PrepareJoints(b); Barrier(ref phase); }   // J24d

        int substeps = settings.Substeps;
        float h = dt / substeps;
        for (int sub = 0; sub < substeps; sub++)
        {
            long a = w == 0 ? Stopwatch.GetTimestamp() : 0;
            for (int blk = Claim(), blocks = Blocks(n, IntegrateBlock); blk < blocks; blk = Claim())
            {
                int s = blk * IntegrateBlock, e = Math2.Min(s + IntegrateBlock, n);
                if (sub > 0) UnpackVelocities(b, s, e);
                IntegrateVelocities(b, s, e, h, w);
                PackVelocities(b, s, e);
            }
            Barrier(ref phase);
            long c = w == 0 ? Stopwatch.GetTimestamp() : 0;
            SolveColors(b, ref phase, w, SolvePass.WarmStart, h, false);
            SolveColors(b, ref phase, w, SolvePass.Bias, h, false);
            long d = w == 0 ? Stopwatch.GetTimestamp() : 0;
            for (int blk = Claim(), blocks = Blocks(n, IntegrateBlock); blk < blocks; blk = Claim())
            {
                int s = blk * IntegrateBlock, e = Math2.Min(s + IntegrateBlock, n);
                UnpackVelocities(b, s, e);
                IntegratePositions(b, s, e, h, w);
                UpdateShapes(b, s, e);
                PackPoses(s, e);
                BodyMotion(b, s, e);
            }
            Barrier(ref phase);
            long e0 = w == 0 ? Stopwatch.GetTimestamp() : 0;
            float remaining = SoftMath.Max(substeps - 1 - sub, 1) * h;
            for (int blk = Claim(), blocks = Blocks(pairs, RefreshBlock); blk < blocks; blk = Claim())
            {
                int s = blk * RefreshBlock, e = Math2.Min(s + RefreshBlock, pairs);
                RefreshFastPairs(b, s, e, remaining, dt, w);
            }
            Barrier(ref phase);
            long e1 = w == 0 ? Stopwatch.GetTimestamp() : 0;
            SolveColors(b, ref phase, w, SolvePass.Relax, h, sub == substeps - 1);
            if (w == 0)
            {
                long g = Stopwatch.GetTimestamp();
                integrateTicks += (c - a) + (e0 - d);
                solveTicks += (d - c) + (g - e1);
                refreshTicks += e1 - e0;
            }
        }
        if (w == 0) tSubsteps = Stopwatch.GetTimestamp();
        SolveColors(b, ref phase, w, SolvePass.Restitution, h, false);

        // End of tick: remembered impulses, penetration, forces, finite check.
        // Pair blocks and body blocks share this stage (they touch different data): blocks
        // 0..P-1 are pairs, P.. are bodies.
        int pairBlocks = Blocks(solvedCount, EndBlock);
        for (int blk = Claim(), blocks = pairBlocks + Blocks(n, IntegrateBlock); blk < blocks; blk = Claim())
        {
            if (blk < pairBlocks)
            {
                int s = blk * EndBlock;
                StoreAndMeasure(s, Math2.Min(s + EndBlock, solvedCount), w);
            }
            else
            {
                int s = (blk - pairBlocks) * IntegrateBlock, e = Math2.Min(s + IntegrateBlock, n);
                UnpackVelocities(b, s, e);
                ClearForces(b, s, e);
                if (!AllFinite(b, s, e)) AddStat(w, StatNonFinite, 1);
                if (sleepTick) QuietBlock(b, s, e);
            }
        }
        Barrier(ref phase);
        if (sleepTick)
        {
            // S7: the contacts of the islands (spec §16): edges between bodies ready to sleep, and the marks of ready
            // bodies that touch a body that is not.
            for (int blk = Claim(), blocks = Blocks(solvedCount, PairBlock); blk < blocks; blk = Claim())
                SleepEdges(blk, Math2.Min(blk * PairBlock + PairBlock, solvedCount));
            Barrier(ref phase);
        }
        if (w == 0) tEnd = Stopwatch.GetTimestamp();
    }

    private enum SolvePass { WarmStart, Bias, Relax, Restitution }

    // S6 diagnostic: stopwatch ticks of worker 0 per solver pass kind (summed over the ticks; the probe reads it).
    internal readonly long[] PassTicks = new long[4];
    internal readonly long[] StageTicks = new long[3];   // S6 diagnostic: the broad phase finish (split, merge, finish)

    // One pass: the overflow pairs on one worker in key order, then the colours from the last to the first (each
    // colour in fixed blocks).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveColors(SoftBodyColumns b, ref int phase, int w, SolvePass pass, float h, bool last)
    {
        long t0 = w == 0 ? Stopwatch.GetTimestamp() : 0;
        SolveColorsCore(b, ref phase, pass, h, last);
        // J24d: the joints again after the contacts (a contact impulse that hits a jointed body, a landing, reaches its
        // partner within the pass: the lock pair's landing error 3.6 cm → 0.9 cm, spec §19.2).
        if (jointTick && (pass == SolvePass.Bias || pass == SolvePass.Relax)) { if (ClaimSingle()) SolveJoints(pass, h); Barrier(ref phase); }
        if (w == 0) PassTicks[(int)pass] += Stopwatch.GetTimestamp() - t0;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveColorsCore(SoftBodyColumns b, ref int phase, SolvePass pass, float h, bool last)
    {
        // S6 (spec §14.4): the overflow first, then the colours from the last to the first. A pair that has just met
        // (a box landing on a stack) is in the overflow or in a high colour, and the pairs under it were coloured
        // earlier: solved first, its impulse reaches the stack below within the same pass, so the impact is shared
        // before the bodies move instead of a pass later (which tipped frictionless columns, P1flat Q6).
        if (jointTick && pass != SolvePass.Restitution) { if (ClaimSingle()) SolveJoints(pass, h); Barrier(ref phase); }   // J24d: joints first
        SolveOverflow(ref phase, pass, h);
        if (wideTick && pass != SolvePass.Restitution)
        {
            // S7: the same colours in the same order, four manifolds per lane group (spec §16).
            for (int c = colorUsed - 1; c >= 0; c--)
            {
                int first = wideBase[c], count = wideBase[c + 1] - first;
                for (int blk = Claim(), blocks = Blocks(count, WideBlock); blk < blocks; blk = Claim())
                {
                    int g = first + blk * WideBlock;
                    SolveGroups(g, Math2.Min(g + WideBlock, first + count), pass, h, last);
                }
                Barrier(ref phase);
            }
            return;
        }
        for (int c = colorUsed - 1; c >= 0; c--)
        {
            int start = colorStart[c], count = colorStart[c + 1] - start;
            for (int blk = Claim(), blocks = Blocks(count, SolveBlock); blk < blocks; blk = Claim())
            {
                int s = start + blk * SolveBlock, e = Math2.Min(s + SolveBlock, start + count);
                SolveRange(s, e, pass, h);
            }
            Barrier(ref phase);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveOverflow(ref int phase, SolvePass pass, float h)
    {
        int os = colorStart[MaxColors], oe = colorStart[MaxColors + 1];
        if (oe > os)
        {
            if (ClaimSingle())
            {
                SolveRange(os, overflowEmpty, pass, h);
                // Points appear only in the refresh, which runs just before the relax pass of each substep.
                if (pass == SolvePass.Relax) GatherLate(oe - overflowEmpty);   // positions
                for (int i = 0; i < lateCount; i++) SolvePair(late[i], pass, h);
            }
            Barrier(ref phase);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void GatherLate(int empty)
    {
        // S7: the refresh blocks listed their late positions (in key order, which is the position order of the pairs
        // without points); joined here in block order.
        if (late.Length < empty) late = new int[empty * 2];
        lateCount = 0;
        for (int blk = 0, blocks = Blocks(tickPairs, RefreshBlock); blk < blocks; blk++)
        {
            int count = lateBlock[blk];
            if (count == 0) continue;
            Array.Copy(lateAt, blk * RefreshBlock, late, lateCount, count);
            lateCount += count;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveRange(int s, int e, SolvePass pass, float h)
    {
        for (int i = s; i < e; i++) SolvePair(i, pass, h);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolvePair(int k, SolvePass pass, float h)   // k: the solve position
    {
        {
            if (solveManifolds[k].Count == 0) return;
            switch (pass)
            {
                case SolvePass.WarmStart: WarmStartManifold(k); break;
                case SolvePass.Bias: SolveManifold(k, h, true); break;
                case SolvePass.Relax: SolveManifold(k, h, false); break;
                default: RestitutionManifold(k); break;
            }
        }
    }

    // ------------------------------------------------------------------ start of tick

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BeginTick(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        var sc = scratch;
        for (int i = start; i < end; i++)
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
            sc.Motion[i] = 0f;
            sc.Frozen[i] = (byte)(b.Static[i] | b.Asleep[i]);
            sc.Kin[i] = b.Static[i] == 2 && (f[SoftBodyColumns.Vx][i] != 0f || f[SoftBodyColumns.Vy][i] != 0f || f[SoftBodyColumns.Vz][i] != 0f
                || f[SoftBodyColumns.Wx][i] != 0f || f[SoftBodyColumns.Wy][i] != 0f || f[SoftBodyColumns.Wz][i] != 0f) ? (byte)1 : (byte)0;
            solverPoses[i] = new SoftSolverPose { R00 = r.M00, R01 = r.M01, R02 = r.M02, R10 = r.M10, R11 = r.M11, R12 = r.M12, R20 = r.M20, R21 = r.M21, R22 = r.M22 };
            ref SoftSolverBody body = ref solverBodies[i];
            body.InvMass = f[SoftBodyColumns.InvMass][i];
            body.I00 = inv.M00; body.I01 = inv.M01; body.I02 = inv.M02; body.I11 = inv.M11; body.I12 = inv.M12; body.I22 = inv.M22;
            body.Dynamic = sc.Frozen[i] == 0 ? 1 : 0;
            body.Vx = f[SoftBodyColumns.Vx][i]; body.Vy = f[SoftBodyColumns.Vy][i]; body.Vz = f[SoftBodyColumns.Vz][i];
            body.Wx = f[SoftBodyColumns.Wx][i]; body.Wy = f[SoftBodyColumns.Wy][i]; body.Wz = f[SoftBodyColumns.Wz][i];
            float hx = f[SoftBodyColumns.HalfX][i], hy = f[SoftBodyColumns.HalfY][i], hz = f[SoftBodyColumns.HalfZ][i];
            sc.Radius[i] = b.Kind[i] == (byte)SoftShapeKind.Sphere ? hx
                : b.Kind[i] == (byte)SoftShapeKind.Cylinder ? SoftMath.Sqrt(SoftMath.Max(hx, hz) * SoftMath.Max(hx, hz) + hy * hy)
                : SoftMath.Sqrt(hx * hx + hy * hy + hz * hz);
            sc.Shape[i] = new SoftShapeInfo
            {
                Kind = (SoftShapeKind)b.Kind[i],
                Center = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]),
                Rotation = r,
                Extent = new(hx, hy, hz),
                Segments = b.Segments[i],
                Convex = b.Convex[i],
            };
        }
    }

    // Velocities between the columns and the solver copies (bodies start..end-1).
    // S6: the per-body motion bound of the refresh (|v| + |ω| r; a pair's motion is at most the sum of its two bodies').
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BodyMotion(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        float[] motion = scratch.Motion, radius = scratch.Radius;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        for (int i = start; i < end; i++)
            motion[i] = SoftMath.Sqrt(vx[i] * vx[i] + vy[i] * vy[i] + vz[i] * vz[i]) + SoftMath.Sqrt(wx[i] * wx[i] + wy[i] * wy[i] + wz[i] * wz[i]) * radius[i];
    }

    // S6: the solver's copy of the rotation and delta position after the positions of a substep.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PackPoses(int start, int end)
    {
        var sc = scratch;
        for (int i = start; i < end; i++)
        {
            ref SoftSolverPose p = ref solverPoses[i];
            p.R00 = sc.R00[i]; p.R01 = sc.R01[i]; p.R02 = sc.R02[i];
            p.R10 = sc.R10[i]; p.R11 = sc.R11[i]; p.R12 = sc.R12[i];
            p.R20 = sc.R20[i]; p.R21 = sc.R21[i]; p.R22 = sc.R22[i];
            p.Dx = sc.Dx[i]; p.Dy = sc.Dy[i]; p.Dz = sc.Dz[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PackVelocities(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        for (int i = start; i < end; i++)
        {
            ref SoftSolverBody body = ref solverBodies[i];
            body.Vx = vx[i]; body.Vy = vy[i]; body.Vz = vz[i];
            body.Wx = wx[i]; body.Wy = wy[i]; body.Wz = wz[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void UnpackVelocities(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        for (int i = start; i < end; i++)
        {
            ref SoftSolverBody body = ref solverBodies[i];
            vx[i] = body.Vx; vy[i] = body.Vy; vz[i] = body.Vz;
            wx[i] = body.Wx; wy[i] = body.Wy; wz[i] = body.Wz;
        }
    }

    // ------------------------------------------------------------------ broad phase

    // Refit fat boxes that no longer contain the swept tight box.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Refit(SoftBodyColumns b, int start, int end, float dt, int w)
    {
        var f = b.F;
        float spec = settings.SpeculativeDistance, margin = settings.AabbMargin;
        float[] minX = f[SoftBodyColumns.FatMinX], minY = f[SoftBodyColumns.FatMinY], minZ = f[SoftBodyColumns.FatMinZ];
        float[] maxX = f[SoftBodyColumns.FatMaxX], maxY = f[SoftBodyColumns.FatMaxY], maxZ = f[SoftBodyColumns.FatMaxZ];
        byte[] frozen = scratch.Frozen, kin = scratch.Kin;
        int refits = 0;
        for (int i = start; i < end; i++)
        {
            if (frozen[i] != 0 && kin[i] == 0) continue;   // static or asleep: the fat box stays
            TightBox(b, i, scratch.Shape[i].Rotation, out SoftVector3 lo, out SoftVector3 hi);
            float wx = f[SoftBodyColumns.Wx][i], wy = f[SoftBodyColumns.Wy][i], wz = f[SoftBodyColumns.Wz][i];
            float grow = spec + SoftMath.Sqrt(wx * wx + wy * wy + wz * wz) * scratch.Radius[i] * dt;
            float mx = f[SoftBodyColumns.Vx][i] * dt, my = f[SoftBodyColumns.Vy][i] * dt, mz = f[SoftBodyColumns.Vz][i] * dt;
            float rx0 = lo.X + SoftMath.Min(0f, mx) - grow, ry0 = lo.Y + SoftMath.Min(0f, my) - grow, rz0 = lo.Z + SoftMath.Min(0f, mz) - grow;
            float rx1 = hi.X + SoftMath.Max(0f, mx) + grow, ry1 = hi.Y + SoftMath.Max(0f, my) + grow, rz1 = hi.Z + SoftMath.Max(0f, mz) + grow;
            if (rx0 >= minX[i] && ry0 >= minY[i] && rz0 >= minZ[i] && rx1 <= maxX[i] && ry1 <= maxY[i] && rz1 <= maxZ[i]) continue;
            minX[i] = rx0 - margin; minY[i] = ry0 - margin; minZ[i] = rz0 - margin;
            maxX[i] = rx1 + margin; maxY[i] = ry1 + margin; maxZ[i] = rz1 + margin;
            refits++;
        }
        AddStat(w, StatRefits, refits);
    }

    // Insertion-sort the persistent order by (fat min x, id): cheap when the order barely changes, and the result
    // is the unique (min x, id) order whatever the history.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SortOrder(SoftBodyColumns b, int n)
    {
        float[] minX = b.F[SoftBodyColumns.FatMinX];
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
        float[] minZ = b.F[SoftBodyColumns.FatMinZ], maxZ = b.F[SoftBodyColumns.FatMaxZ];
        byte[] frozen = scratch.Frozen;

        // S6: strips along z. The sweep along x only meets the bodies of the same strip; a body is in every strip its
        // fat box touches, and a pair is reported only in its home strip (the strip of the larger of the two min z,
        // which both boxes touch when they overlap in z). So the candidate set is the one of a single sweep, whatever
        // the strips: the strips change only the work. Strips span the z range of the moving bodies (others are
        // clamped into the end strips).
        int strips = Math2.Min(Math2.Max(n / StripBodies, 1), MaxStrips);
        float zLo = float.MaxValue, zHi = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            if (frozen[i] != 0) continue;
            zLo = SoftMath.Min(zLo, minZ[i]); zHi = SoftMath.Max(zHi, maxZ[i]);
        }
        if (!(zHi > zLo)) strips = 1;
        stripCount = strips;
        stripLow = strips > 1 ? zLo : 0f;
        stripScale = strips > 1 ? strips / (zHi - zLo) : 0f;
        int blocks = Blocks(n, StripBlock);
        if (stripBlockAt.Length < blocks * MaxStrips) stripBlockAt = new int[blocks * MaxStrips * 2];
    }

    // S7: the strip entries of the order positions of block blk (StripBlock positions) are counted per strip (in
    // parallel), the counts become positions (one worker, StripPrefix), and each block writes its entries (in parallel).
    // Within a strip the entries are in order position, as the single loop of S6 wrote them.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void StripCountBlock(SoftBodyColumns b, int n, int blk)
    {
        float[] minZ = b.F[SoftBodyColumns.FatMinZ], maxZ = b.F[SoftBodyColumns.FatMaxZ];
        Span<int> count = stripBlockAt.AsSpan(blk * MaxStrips, MaxStrips);
        count.Clear();
        for (int k = blk * StripBlock, e = Math2.Min(k + StripBlock, n); k < e; k++)
        {
            int i = order[k];
            int s0 = Strip(minZ[i]), s1 = Strip(maxZ[i]);
            for (int s = s0; s <= s1; s++) count[s]++;
        }
    }

    private void StripPrefix(int n)
    {
        int strips = stripCount, blocks = Blocks(n, StripBlock), at = 0;
        for (int s = 0; s < strips; s++)
        {
            stripStart[s] = at;
            for (int blk = 0; blk < blocks; blk++)
            {
                ref int c = ref stripBlockAt[blk * MaxStrips + s];
                int count = c;
                c = at;
                at += count;
            }
        }
        stripStart[strips] = at;
        if (sweepBoxes.Length < at) sweepBoxes = new SweepBox[Math2.Max(at, sweepBoxes.Length * 2)];
        sweepEntries = at;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void StripFillBlock(SoftBodyColumns b, int n, int blk)
    {
        float[] minX = b.F[SoftBodyColumns.FatMinX], maxX = b.F[SoftBodyColumns.FatMaxX];
        float[] minY = b.F[SoftBodyColumns.FatMinY], maxY = b.F[SoftBodyColumns.FatMaxY];
        float[] minZ = b.F[SoftBodyColumns.FatMinZ], maxZ = b.F[SoftBodyColumns.FatMaxZ];
        byte[] frozen = scratch.Frozen;
        Span<int> fill = stripBlockAt.AsSpan(blk * MaxStrips, MaxStrips);
        for (int k = blk * StripBlock, e = Math2.Min(k + StripBlock, n); k < e; k++)
        {
            int i = order[k];
            int s0 = Strip(minZ[i]), s1 = Strip(maxZ[i]);
            for (int s = s0; s <= s1; s++)
                sweepBoxes[fill[s]++] = new SweepBox(minX[i], maxX[i], minY[i], maxY[i], minZ[i], maxZ[i], i, frozen[i] != 0, s);
        }
    }

    // S6: about this many bodies per strip, at most MaxStrips strips.
    private const int StripBodies = 512, MaxStrips = 64;
    private int stripCount = 1, sweepEntries;
    private float stripLow, stripScale;
    private readonly int[] stripStart = new int[MaxStrips + 1];
    private int[] stripBlockAt = [];   // S7: per order block and strip: the count, then the first entry position
    private const int StripBlock = 1024;

    // The strip of a z value: monotonic in z (the same float steps for every caller), clamped to the strips.
    private int Strip(float z)
    {
        if (stripCount == 1) return 0;
        float t = (z - stripLow) * stripScale;
        return t < 0f ? 0 : t >= stripCount ? stripCount - 1 : (int)t;
    }

    // J24c: one fat box of the sweep, in the broad-phase order (S6: per strip).
    private readonly struct SweepBox(float minX, float maxX, float minY, float maxY, float minZ, float maxZ, int body, bool frozen, int strip)
    {
        public readonly float MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY, MinZ = minZ, MaxZ = maxZ;
        public readonly int Body = body;
        public readonly int Strip = strip;
        public readonly bool Frozen = frozen;
    }

    // Sweep candidates of strip entries start..end-1 (S6: each entry meets the later entries of its strip).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SweepBlock(SoftBodyColumns b, int start, int end, SoftCandidateList list)
    {
        byte[] kin = scratch.Kin, asleep = b.Asleep;
        uint[] ids = b.Id, group = b.Group, mask = b.Mask;
        SweepBox[] boxes = sweepBoxes;
        bool strips = stripCount > 1, parts = HasCompounds;
        for (int oi = start; oi < end; oi++)
        {
            ref readonly SweepBox bi = ref boxes[oi];
            int i = bi.Body, strip = bi.Strip;
            int last = stripStart[strip + 1];
            float xi = bi.MaxX;
            bool si = bi.Frozen;
            for (int oj = oi + 1; oj < last; oj++)
            {
                ref readonly SweepBox bj = ref boxes[oj];
                if (bj.MinX > xi) break;
                int j = bj.Body;
                if (si && bj.Frozen && ((kin[i] & asleep[j]) | (kin[j] & asleep[i])) == 0) continue;   // static/asleep pairs: carried below (a moving kinematic body meets sleeping ones)
                if (bj.MinY > bi.MaxY || bi.MinY > bj.MaxY || bj.MinZ > bi.MaxZ || bi.MinZ > bj.MaxZ) continue;
                if (strips && Strip(SoftMath.Max(bi.MinZ, bj.MinZ)) != strip) continue;   // reported in its home strip only
                if ((group[i] & mask[j]) == 0 || (group[j] & mask[i]) == 0) continue;   // J24b: collision filter
                if (parts && (b.Compound[i] is not null || b.Compound[j] is not null)) { AddPartPairs(b, i, j, list); continue; }
                int lowA = ids[i] < ids[j] ? i : j, highB = ids[i] < ids[j] ? j : i;
                list.Add(((ulong)ids[lowA] << 32) | ids[highB], lowA, highB, -1);
            }
        }
    }

    // Plane candidates of bodies start..end-1.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PlaneBlock(SoftBodyColumns b, int n, int start, int end, SoftCandidateList list)
    {
        var f = b.F;
        float[] minX = f[SoftBodyColumns.FatMinX], minY = f[SoftBodyColumns.FatMinY], minZ = f[SoftBodyColumns.FatMinZ];
        float[] maxX = f[SoftBodyColumns.FatMaxX], maxY = f[SoftBodyColumns.FatMaxY], maxZ = f[SoftBodyColumns.FatMaxZ];
        byte[] frozen = scratch.Frozen;
        uint[] ids = b.Id, group = b.Group, mask = b.Mask;
        bool parts = HasCompounds;
        for (int p = 0; p < planes.Length; p++)
        {
            SoftPlane plane = planes[p];
            SoftVector3 pn = plane.Normal;
            for (int i = start; i < end; i++)
            {
                if (frozen[i] != 0) continue;
                if ((plane.FilterGroup & mask[i]) == 0 || (group[i] & plane.FilterMask) == 0) continue;   // J24b
                float cx = (minX[i] + maxX[i]) * 0.5f, cy = (minY[i] + maxY[i]) * 0.5f, cz = (minZ[i] + maxZ[i]) * 0.5f;
                float ex = (maxX[i] - minX[i]) * 0.5f, ey = (maxY[i] - minY[i]) * 0.5f, ez = (maxZ[i] - minZ[i]) * 0.5f;
                float lowest = pn.X * cx + pn.Y * cy + pn.Z * cz - (SoftMath.Abs(pn.X) * ex + SoftMath.Abs(pn.Y) * ey + SoftMath.Abs(pn.Z) * ez);
                if (lowest > plane.Offset) continue;
                if (parts && b.Compound[i] is not null) { AddPartPlanes(b, n, i, p, list); continue; }
                list.Add(((ulong)plane.Id << 32) | ids[i], n, i, p);
            }
        }
        if (meshes.Length > 0) MeshBlock(b, n, start, end, list);   // J24d
    }

    // The workers' candidates in one list, sorted by pair key; the carried pairs merged in; then the per-pair
    // arrays of this tick and the merge walk over the previous (sorted) pairs (one worker).
    // Key ranges of the merge: MergeParts ranges split at the high word (lower body id or plane id) by the sorted body
    // ids; for each range and worker list the first entry, and where the range starts in the merged list.
    private const int MergeParts = 64;
    private int[] partStart = new int[(MergeParts + 1) * 4];
    private readonly int[] partOut = new int[MergeParts + 1];
    private int mergedCount;

    private const int CarriedBlock_ = 512;
    private int carriedBlocks;
    private int[] carriedA = new int[256], carriedB = new int[256], carriedPlane = new int[256];
    private int[] carriedList = new int[256], carriedCount = new int[16];   // S7: the carried old indices; per block, how many

    // Previous pairs r of the block: carriedA[r] the dense index of side A (the world slot for planes), or -1 when the
    // pair is not carried (a side is gone or awake).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void CarriedBlock(int n, int block)
    {
        var old = contacts;
        byte[] frozen = scratch.Frozen, kin = scratch.Kin, asleep = tickBodies.Asleep;
        int s = block * CarriedBlock_, e = Math2.Min(s + CarriedBlock_, old.Count);
        // S6: the keys are sorted, so side A repeats (one lookup per run), and side B is looked up only when A is frozen
        // (carriedB is read only for carried pairs).
        uint lastHigh = 0; int lastA = -1; bool haveLast = false;
        int found = 0;
        for (int r = s; r < e; r++)
        {
            ulong key = old.Keys[r];
            uint high = (uint)(key >> 32), low = (uint)key;
            int plane = PairPlane(high);   // J24d: -2 - offset for a mesh triangle
            int ia;
            if (plane != -1) ia = n;
            else
            {
                if (!haveLast || high != lastHigh) { lastHigh = high; lastA = FindOwner(high); haveLast = true; }
                ia = lastA;
            }
            int ib = -1;
            bool carried = false;
            if (ia >= 0 && frozen[ia] != 0)
            {
                ib = FindOwner(low);
                carried = ib >= 0 && frozen[ib] != 0 && ((kin[ia] & asleep[ib]) | (kin[ib] & asleep[ia])) == 0
                    && Passes(ia, ib, plane);   // J24b: a filter changed since (SetCollision wakes, so this is only a guard)
            }
            carriedA[r] = carried ? ia : -1;
            carriedB[r] = ib;
            carriedPlane[r] = plane;
            if (carried) found++;
        }
        carriedCount[block] = found;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SplitCandidates(SoftBodyColumns b, int n)
    {
        carriedBlocks = 0;
        if (settings.SleepEnabled)
        {
            bool any = false;
            for (int i = 0; i < n && !any; i++) any = b.Asleep[i] != 0;
            int oldCount = contacts.Count;
            if (any && oldCount > 0)
            {
                if (carriedA.Length < oldCount) { carriedA = new int[oldCount * 2]; carriedB = new int[oldCount * 2]; carriedPlane = new int[oldCount * 2]; carriedList = new int[oldCount * 2]; }
                if (carriedCount.Length < (oldCount + CarriedBlock_ - 1) / CarriedBlock_) carriedCount = new int[(oldCount * 2 + CarriedBlock_ - 1) / CarriedBlock_];
                carriedBlocks = (oldCount + CarriedBlock_ - 1) / CarriedBlock_;
            }
        }
        int total = 0;
        for (int w = 0; w < workers; w++) total += workerCandidates[w].Count;
        if (candidateKeys.Length < total)
        {
            int capacity = Math2.Max(total, candidateKeys.Length * 2);
            Array.Resize(ref candidateKeys, capacity);
            Array.Resize(ref candidateA, capacity);
            Array.Resize(ref candidateB, capacity);
            Array.Resize(ref candidatePlane, capacity);
            Array.Resize(ref candidateSort, capacity);
        }
        if (partStart.Length < (MergeParts + 1) * workers) partStart = new int[(MergeParts + 1) * workers];
        int at = 0;
        for (int p = 0; p <= MergeParts; p++)
        {
            partOut[p] = p == MergeParts ? total : at;
            if (p == MergeParts)
            {
                for (int w = 0; w < workers; w++) partStart[p * workers + w] = workerCandidates[w].Count;
                break;
            }
            ulong split = p == 0 || n == 0 ? 0UL : (ulong)lookupIds[(int)((long)n * p / MergeParts)] << 32;
            for (int w = 0; w < workers; w++)
            {
                var list = workerCandidates[w];
                int lo = 0, hi = list.Count;   // first key >= split
                while (lo < hi) { int mid = (lo + hi) >> 1; if (list.Keys[mid] < split) lo = mid + 1; else hi = mid; }
                partStart[p * workers + w] = lo;
            }
            if (p > 0)
            {
                int below = 0;
                for (int w = 0; w < workers; w++) below += partStart[p * workers + w];
                partOut[p] = at = below;
            }
        }
        // Splits are ascending (sorted ids), so the ranges are in order and cover every list.
        mergedCount = total;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MergePart(int p)
    {
        int o = partOut[p];
        Span<int> head = stackalloc int[workers], end = stackalloc int[workers];
        for (int w = 0; w < workers; w++) { head[w] = partStart[p * workers + w]; end[w] = partStart[(p + 1) * workers + w]; }
        while (true)
        {
            int best = -1;
            ulong bestKey = 0;
            for (int w = 0; w < workers; w++)
            {
                if (head[w] < end[w] && (best < 0 || workerCandidates[w].Keys[head[w]] < bestKey)) { best = w; bestKey = workerCandidates[w].Keys[head[w]]; }
            }
            if (best < 0) break;
            var l = workerCandidates[best];
            int at = l.Order[head[best]++];
            candidateKeys[o] = bestKey;
            candidateA[o] = l.A[at];
            candidateB[o] = l.B[at];
            candidatePlane[o] = l.Plane[at];
            candidateSort[o] = o;
            o++;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BroadFinish(SoftBodyColumns b, int n)
    {
        int count = mergedCount;
        if (settings.SleepEnabled) count = MergeCarriedPairs(b, n, count);

        // Per-pair arrays of this tick, and the merge walk over the previous (sorted) pairs.
        var next = nextContacts;
        next.Reserve(count);
        next.Count = count;
        if (manifolds.Length < count) manifolds = new SoftSolverManifold[count * 2];
        if (points.Length < count * 4) points = new SoftSolverPoint[count * 8];
        if (solveManifolds.Length < count) { solveManifolds = new SoftSolverManifold[count * 2]; slotOf = new int[count * 2]; }
        if (solvePoints.Length < count * 4) solvePoints = new SoftSolverPoint[count * 8];
        if (lateAt.Length < count) { lateAt = new int[count * 2]; lateBlock = new int[count * 2 / RefreshBlock + 1]; }
        if (pairPrevious.Length < count) { pairPrevious = new int[count * 2]; pairWake = new byte[count * 2]; pairActive = new byte[count * 2]; pairColor = new int[count * 2]; colorPairs = new int[count * 2]; }
        if (colorList.Length < count) { colorList = new int[count * 2]; pairSlot = new int[count * 2]; }
        if (classActive.Length < Blocks(count, NarrowBlock)) { classActive = new int[count * 2 / NarrowBlock + 1]; classEmpty = new int[count * 2 / NarrowBlock + 1]; }
        tickPairs = count;
    }

    // S7: the previous tick's index of pairs start..end-1 (both key lists are sorted and unique: a binary search for
    // the first key, then the merge walk; the same indices as one walk over all pairs). Matched pairs counted per worker.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PreviousBlock(int start, int end, int w)
    {
        var old = contacts;
        ulong[] oldKeys = old.Keys;
        int oldCount = old.Count, lo = 0, hi = oldCount;
        ulong firstKey = candidateKeys[start];
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (oldKeys[mid] < firstKey) lo = mid + 1; else hi = mid;
        }
        int oldIndex = lo, matched = 0;
        for (int k = start; k < end; k++)
        {
            ulong key = candidateKeys[k];
            while (oldIndex < oldCount && oldKeys[oldIndex] < key) oldIndex++;
            if (oldIndex < oldCount && oldKeys[oldIndex] == key) { pairPrevious[k] = oldIndex++; matched++; }
            else pairPrevious[k] = -1;
        }
        AddStat(w, StatMatched, matched);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void NarrowPair(SoftBodyColumns b, int k, float dt, int w, ref int cursor)
    {
        var f = b.F;
        var next = nextContacts;
        var old = contacts;
        byte[] frozen = scratch.Frozen, asleep = b.Asleep;
        ulong key = candidateKeys[k];
        int slot = candidateSort[k];
        int ia = candidateA[slot], ib = candidateB[slot], plane = candidatePlane[slot];
        int previous = pairPrevious[k];
        next.Keys[k] = key;
        pairWake[k] = 0;
        slotOf[k] = -1;
        byte[] kin = scratch.Kin;
        if (frozen[ia] != 0 && frozen[ib] != 0 && ((kin[ia] & asleep[ib]) | (kin[ib] & asleep[ia])) == 0)
        {
            // Both asleep or static: keep the remembered points as they are.
            int keep = previous >= 0 ? old.PointCount[previous] : 0;
            next.PointCount[k] = (byte)keep;
            if (keep > 0) Array.Copy(old.Points, previous * 4, next.Points, k * 4, 4);
            pairActive[k] = 0;
            return;
        }
        if (noCollide.Length != 0 && plane == -1 && NoCollide(b, ia, ib, key)) { next.PointCount[k] = 0; pairActive[k] = 0; return; }   // J24d

        SoftManifoldOut m = default;
        ref readonly SoftShapeInfo sa = ref ShapeOf(b, ia, (uint)(key >> 32));
        ref readonly SoftShapeInfo sb = ref ShapeOf(b, ib, (uint)key);
        if ((b.Sensor[ia] | b.Sensor[ib]) != 0 || (plane >= 0 && planes[plane].IsSensor) || PartSensor(b, ia, ib, key))
        {
            SensorPair(k, ia, ib, sa, sb, plane, ref m);
            return;
        }
        float margin = SoftMath.Min(settings.SpeculativeDistance + PairMotion(f, ia, ib) * dt, 1f);
        int prefer = previous >= 0 && old.PointCount[previous] > 0 ? Preferred(old.Points[previous * 4].Feature) : -1;
        HeldFeatures held = default;   // J24d: the last points' features (hull pairs keep near-tied choices)
        if (previous >= 0) for (int r = 0; r < old.PointCount[previous]; r++) held.Add(old.Points[previous * 4 + r].Feature);
        int reference = Collide(sa, sb, plane, margin, ref m, prefer, held);
        next.PointCount[k] = (byte)m.Count;
        if (m.Count == 0) { pairActive[k] = 0; return; }
        if (asleep[ia] != 0) pairWake[k] |= 1;
        if (asleep[ib] != 0) pairWake[k] |= 2;
        if ((asleep[ia] | asleep[ib]) != 0) wakeSeen = 1;

        int si = cursor++;
        pairSlot[k] = si;
        FillManifold(b, k, ia, ib, sa, sb, plane, ref m, reference, w, manifolds, points, si);
        if (previous < 0) return;
        ref SoftSolverManifold sm = ref manifolds[si];
        // Warm start: impulses of the previous tick with the same feature id.
        SoftVector3 t1 = new(sm.T1x, sm.T1y, sm.T1z), t2 = new(sm.T2x, sm.T2y, sm.T2z);
        int pc = old.PointCount[previous];
        int warm = 0;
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
                if (sm.Anchored != 0 && op.HasAnchor == 1)
                {
                    sp.FAx = op.AnchorA.X; sp.FAy = op.AnchorA.Y; sp.FAz = op.AnchorA.Z;
                    sp.FBx = op.AnchorB.X; sp.FBy = op.AnchorB.Y; sp.FBz = op.AnchorB.Z;
                }
                warm++;
                break;
            }
        }
        AddStat(w, StatWarm, warm);
    }

    // J24b: a pair with a sensor (a body or plane without response). The overlap at the start of the tick (points with
    // separation <= 0) is remembered as stored points for the touching pairs: HasAnchor 2, AnchorA the world point,
    // AnchorB the normal (A to B), no impulses. The pair is never solved (no manifold points) and joins no island; an
    // overlap wakes a sleeping side as a contact does. A pair whose sensor flag is cleared later starts from zero
    // impulses (HasAnchor 2 is not an anchor).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SensorPair(int k, int ia, int ib, in SoftShapeInfo sa, in SoftShapeInfo sb, int plane, ref SoftManifoldOut m)
    {
        pairActive[k] = 0;
        Collide(sa, sb, plane, 0f, ref m, -1);
        var next = nextContacts;
        int count = 0;
        for (int q = 0; q < m.Count; q++)
        {
            if (!(m.Separation[q] <= 0f)) continue;
            ref SoftStoredPoint sp = ref next.Points[k * 4 + count];
            sp.Feature = m.Feature[q];
            sp.NormalImpulse = 0f;
            sp.FrictionImpulse = default;
            sp.HasAnchor = 2;
            sp.AnchorA = m.Point[q];
            sp.AnchorB = m.Normal;
            if (++count == 4) break;
        }
        next.PointCount[k] = (byte)count;
        if (count == 0) return;
        byte[] asleep = tickBodies.Asleep;
        if (asleep[ia] != 0) pairWake[k] |= 1;
        if (asleep[ib] != 0) pairWake[k] |= 2;
        if ((asleep[ia] | asleep[ib]) != 0) wakeSeen = 1;
    }

    // J24b: the collision filter of a pair (ia the world slot for a plane pair).
    private bool Passes(int ia, int ib, int plane)
    {
        var b = tickBodies;
        uint ga, ma;
        if (plane >= 0) { ga = planes[plane].FilterGroup; ma = planes[plane].FilterMask; }
        else if (plane < -1) { var mesh = MeshOfPair(plane); ga = mesh.FilterGroup; ma = mesh.FilterMask; }   // J24d
        else { ga = b.Group[ia]; ma = b.Mask[ia]; }
        return (ga & b.Mask[ib]) != 0 && (b.Group[ib] & ma) != 0;
    }

    // The wake marks of the narrow phase in pair order; true when an island woke (the narrow
    // phase is repeated with the woken bodies).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool GatherWakes(SoftBodyColumns b, int n, int pairs)
    {
        wakeCount = 0;
        // S7: wakeSeen is 1 when some pair marked a wake this round (every writer writes 1); no scan without one.
        if (wakeSeen == 0) return false;
        wakeSeen = 0;
        for (int k = 0; k < pairs; k++)
        {
            byte mark = pairWake[k];
            if (mark == 0) continue;
            int slot = candidateSort[k];
            if ((mark & 1) != 0) MarkWake(b.Island[candidateA[slot]]);
            if ((mark & 2) != 0) MarkWake(b.Island[candidateB[slot]]);
        }
        if (wakeCount == 0) return false;
        WakeMarked(b, n);
        return true;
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int Collide(in SoftShapeInfo sa, in SoftShapeInfo sb, int plane, float margin, ref SoftManifoldOut m, int prefer, in HeldFeatures held = default)
    {
        if (plane < -1) { CollideTriangle(plane, sb, margin, ref m, held); return 0; }   // J24d: a mesh triangle
        if (plane >= 0)
        {
            SoftPlane p = planes[plane];
            if (sb.Kind == SoftShapeKind.Box) SoftCollide.PlaneBox(p.Normal, p.Offset, sb, margin, ref m);
            else if (sb.Kind is SoftShapeKind.Cylinder or SoftShapeKind.Convex) SoftHull.PlaneHull(p.Normal, p.Offset, sb, margin, ref m, held);
            else SoftCollide.PlaneSphere(p.Normal, p.Offset, sb, margin, ref m);
            return 0;
        }
        if (sa.Kind == SoftShapeKind.Convex || sb.Kind == SoftShapeKind.Convex)
        {
            // J24c: pairs with a convex polyhedron.
            if (sb.Kind == SoftShapeKind.Sphere) { SoftHull.HullSphere(sa, sb, true, margin, ref m); return 1; }
            if (sa.Kind == SoftShapeKind.Sphere) { SoftHull.HullSphere(sb, sa, false, margin, ref m); return 2; }
            SoftHull.HullHullGeneral(sa, sb, margin, ref m, held);
            return m.Count > 0 && (m.Feature[0] & SoftCollide.FlagReferenceB) != 0 ? 2 : 1;
        }
        if (sa.Kind == SoftShapeKind.Cylinder || sb.Kind == SoftShapeKind.Cylinder)
        {
            // J24b: pairs with a cylinder go through the hull code.
            if (sb.Kind == SoftShapeKind.Sphere) { SoftHull.HullSphere(sa, sb, true, margin, ref m); return 1; }
            if (sa.Kind == SoftShapeKind.Sphere) { SoftHull.HullSphere(sb, sa, false, margin, ref m); return 2; }
            SoftHull.HullHull(sa, sb, margin, ref m, held);
            return m.Count > 0 && (m.Feature[0] & SoftCollide.FlagReferenceB) != 0 ? 2 : 1;
        }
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

    // Writes manifold k (points at 4k) from a collision result at the current positions.
    // The depth terms are relative to the current delta positions, so the same code serves
    // the start of the tick (delta 0) and a refresh within the substeps.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void FillManifold(SoftBodyColumns b, int k, int ia, int ib, in SoftShapeInfo sa, in SoftShapeInfo sb, int plane, ref SoftManifoldOut m, int reference, int w,
        SoftSolverManifold[] manifolds, SoftSolverPoint[] points, int at)
    {
        var sc = scratch;
        var f = b.F;
        float friction, restitution, rolling;
        if (plane >= 0)
        {
            SoftPlane p = planes[plane];
            friction = SoftMath.Sqrt(p.Material.Friction * f[SoftBodyColumns.Friction][ib]);
            restitution = SoftMath.Max(p.Material.Restitution, f[SoftBodyColumns.Restitution][ib]);
            rolling = SoftMath.Max(p.Material.RollingResistance, f[SoftBodyColumns.RollingResistance][ib]);
        }
        else if (plane < -1)
        {
            // J24d: a mesh triangle
            SoftMaterial mm = MeshOfPair(plane).Material;
            friction = SoftMath.Sqrt(mm.Friction * f[SoftBodyColumns.Friction][ib]);
            restitution = SoftMath.Max(mm.Restitution, f[SoftBodyColumns.Restitution][ib]);
            rolling = SoftMath.Max(mm.RollingResistance, f[SoftBodyColumns.RollingResistance][ib]);
        }
        else
        {
            friction = SoftMath.Sqrt(f[SoftBodyColumns.Friction][ia] * f[SoftBodyColumns.Friction][ib]);
            restitution = SoftMath.Max(f[SoftBodyColumns.Restitution][ia], f[SoftBodyColumns.Restitution][ib]);
            rolling = SoftMath.Max(f[SoftBodyColumns.RollingResistance][ia], f[SoftBodyColumns.RollingResistance][ib]);
        }
        if (pairFriction is { } pf)
        {
            // J24: the pair table replaces the combined friction and restitution (classes are fixed during the tick).
            int e = (plane >= 0 ? planes[plane].MaterialClass : plane < -1 ? MeshOfPair(plane).MaterialClass : MaterialClassOf(b, ia, (uint)(candidateKeys[k] >> 32))) * PairClasses + MaterialClassOf(b, ib, (uint)candidateKeys[k]);
            friction = pf[e];
            restitution = pairRestitution![e];
        }
        ref SoftSolverManifold sm = ref manifolds[at];
        sm.A = ia; sm.B = ib; sm.First = at * 4; sm.Count = m.Count; sm.Pair = k;
        pairActive[k] = 1;
        sm.Nx = m.Normal.X; sm.Ny = m.Normal.Y; sm.Nz = m.Normal.Z;
        sm.Friction = friction; sm.Restitution = restitution;
        sm.Reference = reference;
        sm.Anchored = sb.Kind != SoftShapeKind.Sphere && (plane != -1 || sa.Kind != SoftShapeKind.Sphere) ? 1 : 0;
        // Rolling radius: the sphere's (the mean of both for two spheres).
        bool sphereA = plane == -1 && sa.Kind == SoftShapeKind.Sphere, sphereB = sb.Kind == SoftShapeKind.Sphere;
        sm.Rolling = sphereA || sphereB ? rolling : 0f;
        pairActive[k] = (byte)(sm.Rolling > 0f ? 5 : m.Count);   // S7: 1..4 points, 5 rolling (the colour order, spec §16)
        sm.RollRadius = sphereA && sphereB ? 0.5f * (sa.Extent.X + sb.Extent.X) : sphereA ? sa.Extent.X : sphereB ? sb.Extent.X : 0f;
        sm.RollImpulse1 = 0f; sm.RollImpulse2 = 0f; sm.SpinImpulse = 0f;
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
        int speculative = 0;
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
            if (s0 > 0f) speculative++;
        }
        AddStat(w, StatSpeculative, speculative);
    }

    // Current shapes (positions and rotations of this substep) for the refresh.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void UpdateShapes(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        var sc = scratch;
        for (int i = start; i < end; i++)
        {
            if (b.Static[i] != 0 && sc.Kin[i] == 0) continue;
            ref SoftShapeInfo s = ref sc.Shape[i];
            s.Center = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
            s.Rotation = new SoftMatrix3(sc.R00[i], sc.R01[i], sc.R02[i], sc.R10[i], sc.R11[i], sc.R12[i], sc.R20[i], sc.R21[i], sc.R22[i]);
            if (partRanges.Length != 0 && b.Compound[i] is not null) PlaceParts(b, i, s.Rotation);
        }
    }

    // Mid-tick refresh (spec §2): after the positions of every substep, pairs whose
    // relative motion (linear speed plus rotation sweep) exceeds ContactRefreshDistance per
    // tick get a new manifold from the current poses, so a corner that turns or slides in
    // during the tick has a point. Impulses carry over by feature id.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RefreshFastPairs(SoftBodyColumns b, int start, int end, float remaining, float dt, int w)
    {
        var f = b.F;
        float limit = settings.ContactRefreshDistance;
        float spec = settings.SpeculativeDistance;
        float[] motion = scratch.Motion;
        Span<SoftSolverPoint> keep = stackalloc SoftSolverPoint[4];
        Span<SoftVector3> keepFriction = stackalloc SoftVector3[4];
        var next = nextContacts;
        int refreshed = 0;
        for (int k = start; k < end; k++)
        {
            int slot = candidateSort[k];
            int ia = candidateA[slot], ib = candidateB[slot], plane = candidatePlane[slot];
            // A pair with a sleeping body has no points (it would have woken): it waits for
            // the next tick's narrow phase rather than pushing a sleeping body mid-tick.
            // Pairs of two static bodies are never candidates.
            if (b.Asleep[ia] != 0 || b.Asleep[ib] != 0) continue;
            int at = slotOf[k];
            if (at < 0) continue;   // not solved this tick (both sides frozen): never the case for an awake pair
            // S6: the bodies' bound first (|vB - vA| <= |vA| + |vB|; 0.1 % below the limit for the float rounding), so the
            // exact test below decides every pair it could pass.
            if ((motion[ia] + motion[ib]) * dt < limit * 0.999f) continue;
            float sweep = PairMotion(f, ia, ib) * dt;
            if (!(sweep > limit) && limit != 0f) continue;
            if ((b.Sensor[ia] | b.Sensor[ib]) != 0 || (plane >= 0 && planes[plane].IsSensor)) continue;   // J24b: sensors are tested once a tick
            if (PartSensor(b, ia, ib, candidateKeys[k])) continue;
            if (noCollide.Length != 0 && plane == -1 && NoCollide(b, ia, ib, candidateKeys[k])) continue;   // J24d: the two bodies of a joint that does not collide
            float margin = SoftMath.Min(spec + PairMotion(f, ia, ib) * remaining, 1f);
            var manifolds = solveManifolds;
            var points = solvePoints;
            int wl = WideLaneOf(k, at);   // S7: the lane owns the impulses during the substeps
            if (wl >= 0) UnpackLane(wl >> 2, wl & 3);
            ref SoftSolverManifold old = ref manifolds[at];
            int kept = old.Count;
            int prefer = kept > 0 ? Preferred(points[old.First].Feature) : -1;
            HeldFeatures held = default;
            for (int r = 0; r < kept; r++) held.Add(points[old.First + r].Feature);
            SoftManifoldOut m = default;
            ref readonly SoftShapeInfo sa = ref ShapeOf(b, ia, (uint)(candidateKeys[k] >> 32));
            ref readonly SoftShapeInfo sb = ref ShapeOf(b, ib, (uint)candidateKeys[k]);
            int reference = Collide(sa, sb, plane, margin, ref m, prefer, held);
            if (kept == 0 && m.Count == 0) continue;
            float roll1 = 0f, roll2 = 0f, rollZ = 0f, spin = 0f;
            if (kept > 0)
            {
                // Keep the world angular impulse through the new tangents.
                float r1 = old.RollImpulse1, r2 = old.RollImpulse2;
                roll1 = old.T1x * r1 + old.T2x * r2; roll2 = old.T1y * r1 + old.T2y * r2; rollZ = old.T1z * r1 + old.T2z * r2;
                spin = old.SpinImpulse;
                for (int q = 0; q < kept; q++)
                {
                    keep[q] = points[old.First + q];
                    keepFriction[q] = new SoftVector3(
                        old.T1x * keep[q].TangentImpulse1 + old.T2x * keep[q].TangentImpulse2,
                        old.T1y * keep[q].TangentImpulse1 + old.T2y * keep[q].TangentImpulse2,
                        old.T1z * keep[q].TangentImpulse1 + old.T2z * keep[q].TangentImpulse2);
                }
            }
            refreshed++;
            next.PointCount[k] = (byte)m.Count;
            if (m.Count == 0) { manifolds[at].Count = 0; pairActive[k] = 0; if (wl >= 0) PackLane(wl >> 2, wl & 3, at); continue; }
            FillManifold(b, k, ia, ib, sa, sb, plane, ref m, reference, w, manifolds, points, at);
            ref SoftSolverManifold sm = ref manifolds[at];
            SoftVector3 t1 = new(sm.T1x, sm.T1y, sm.T1z), t2 = new(sm.T2x, sm.T2y, sm.T2z);
            PrepareManifold(f, manifolds, points, at);
            sm.RollImpulse1 = roll1 * sm.T1x + roll2 * sm.T1y + rollZ * sm.T1z;
            sm.RollImpulse2 = roll1 * sm.T2x + roll2 * sm.T2y + rollZ * sm.T2z;
            if (sm.Rolling > 0f) sm.SpinImpulse = spin;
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
            if (wl >= 0) PackLane(wl >> 2, wl & 3, at);
        }
        AddStat(w, StatRefreshed, refreshed);
        // S7: the overflow's late pairs of this block: solved pairs without points at colouring (positions from
        // overflowEmpty) that have points now. Read by GatherLate after the barrier.
        int lateHere = 0, firstEmpty = overflowEmpty;
        for (int k = start; k < end; k++)
        {
            int at = slotOf[k];
            if (at >= firstEmpty && pairActive[k] != 0) lateAt[start + lateHere++] = at;
        }
        lateBlock[start / RefreshBlock] = lateHere;
    }

    // ------------------------------------------------------------------ prepare

    // S7: the manifolds of narrow block blk that will be solved (ClassifyBlock listed them: not asleep, not both frozen,
    // with points), prepared in place in the narrow phase's pair-indexed arrays.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PreparePairs(SoftBodyColumns b, int blk)
    {
        var f = b.F;
        for (int j = blk * NarrowBlock, je = j + classActive[blk]; j < je; j++)
            PrepareManifold(f, manifolds, points, pairSlot[colorList[j]]);
    }

    // S6: solve positions start..end-1: the pair's manifold and (prepared, S7) points copied from the narrow phase's
    // pair-indexed arrays into solve order (pairs without points: an empty manifold).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Gather(int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            int k = colorPairs[i];
            slotOf[k] = i;
            ref SoftSolverManifold sm = ref solveManifolds[i];
            if (pairActive[k] == 0) { sm.Count = 0; sm.Pair = k; continue; }
            int si = pairSlot[k];
            sm = manifolds[si];
            sm.First = i * 4;
            Array.Copy(points, si * 4, solvePoints, i * 4, sm.Count);
        }
    }

    private void SetSoftness()
    {
        float h = 1f / (settings.TickRate * settings.Substeps);
        Softness(settings.ContactHertz, h, out softBias, out softMass, out softImpulse);
        Softness(settings.ContactHertz * 2f, h, out staticBias, out staticMass, out staticImpulse);
    }

    // S7: the rotations and inverse inertias are read from the solver copies (one cache line per body; the same bits as
    // the scratch columns: BeginTick writes both, and PackPoses copies the rotation before every refresh).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PrepareManifold(float[][] f, SoftSolverManifold[] manifolds, SoftSolverPoint[] points, int mi)
    {
        float[] im = f[SoftBodyColumns.InvMass];
        ref SoftSolverManifold m = ref manifolds[mi];
        int a = m.A, bb = m.B;
        float ima = im[a], imb = im[bb];
        ref readonly SoftSolverBody A = ref solverBodies[a], B = ref solverBodies[bb];
        ref readonly SoftSolverPose PA = ref solverPoses[a], PB = ref solverPoses[bb];
        bool stat = ima == 0f || imb == 0f;
        m.BiasRate = stat ? staticBias : softBias;
        m.MassScale = stat ? staticMass : softMass;
        m.ImpulseScale = stat ? staticImpulse : softImpulse;
        float nx = m.Nx, ny = m.Ny, nz = m.Nz;
        if (m.Reference != 0)
        {
            ref readonly SoftSolverPose R = ref m.Reference == 1 ? ref PA : ref PB;
            m.NLx = R.R00 * nx + R.R10 * ny + R.R20 * nz;
            m.NLy = R.R01 * nx + R.R11 * ny + R.R21 * nz;
            m.NLz = R.R02 * nx + R.R12 * ny + R.R22 * nz;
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
            p.LAx = PA.R00 * qax + PA.R10 * qay + PA.R20 * qaz;
            p.LAy = PA.R01 * qax + PA.R11 * qay + PA.R21 * qaz;
            p.LAz = PA.R02 * qax + PA.R12 * qay + PA.R22 * qaz;
            p.LBx = PB.R00 * qbx + PB.R10 * qby + PB.R20 * qbz;
            p.LBy = PB.R01 * qbx + PB.R11 * qby + PB.R21 * qbz;
            p.LBz = PB.R02 * qbx + PB.R12 * qby + PB.R22 * qbz;
            float rax = p.RAx, ray = p.RAy, raz = p.RAz, rbx = p.RBx, rby = p.RBy, rbz = p.RBz;
            p.NormalMass = EffectiveMass(A, B, ima, imb, rax, ray, raz, rbx, rby, rbz, nx, ny, nz);
            p.TangentMass1 = EffectiveMass(A, B, ima, imb, rax, ray, raz, rbx, rby, rbz, m.T1x, m.T1y, m.T1z);
            p.TangentMass2 = EffectiveMass(A, B, ima, imb, rax, ray, raz, rbx, rby, rbz, m.T2x, m.T2y, m.T2z);
            float dvx = (vbx + (wby * rbz - wbz * rby)) - (vax + (way * raz - waz * ray));
            float dvy = (vby + (wbz * rbx - wbx * rbz)) - (vay + (waz * rax - wax * raz));
            float dvz = (vbz + (wbx * rby - wby * rbx)) - (vaz + (wax * ray - way * rax));
            p.RelativeVelocity = dvx * nx + dvy * ny + dvz * nz;
        }
        if (m.Rolling > 0f)
        {
            m.RollMass1 = AngularMass(A, B, m.T1x, m.T1y, m.T1z);
            m.RollMass2 = AngularMass(A, B, m.T2x, m.T2y, m.T2z);
            m.SpinMass = AngularMass(A, B, m.Nx, m.Ny, m.Nz);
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
            m.CentroidMass = EffectiveMass(A, B, ima, imb, m.CAx, m.CAy, m.CAz, m.CBx, m.CBy, m.CBz, nx, ny, nz);
        }
    }

    // 1 / (t (IA^-1 + IB^-1) t): angular mass about the axis t.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float AngularMass(in SoftSolverBody a, in SoftSolverBody b, float tx, float ty, float tz)
    {
        float ia = tx * (a.I00 * tx + a.I01 * ty + a.I02 * tz) + ty * (a.I01 * tx + a.I11 * ty + a.I12 * tz) + tz * (a.I02 * tx + a.I12 * ty + a.I22 * tz);
        float ib = tx * (b.I00 * tx + b.I01 * ty + b.I02 * tz) + ty * (b.I01 * tx + b.I11 * ty + b.I12 * tz) + tz * (b.I02 * tx + b.I12 * ty + b.I22 * tz);
        float k = ia + ib;
        return k > 0f ? 1f / k : 0f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float EffectiveMass(in SoftSolverBody a, in SoftSolverBody b, float ima, float imb, float rax, float ray, float raz, float rbx, float rby, float rbz, float dx, float dy, float dz)
    {
        // (r x d) for each side, then dᵀ(...)d through the world inverse inertia.
        float cax = ray * dz - raz * dy, cay = raz * dx - rax * dz, caz = rax * dy - ray * dx;
        float cbx = rby * dz - rbz * dy, cby = rbz * dx - rbx * dz, cbz = rbx * dy - rby * dx;
        float iax = a.I00 * cax + a.I01 * cay + a.I02 * caz;
        float iay = a.I01 * cax + a.I11 * cay + a.I12 * caz;
        float iaz = a.I02 * cax + a.I12 * cay + a.I22 * caz;
        float ibx = b.I00 * cbx + b.I01 * cby + b.I02 * cbz;
        float iby = b.I01 * cbx + b.I11 * cby + b.I12 * cbz;
        float ibz = b.I02 * cbx + b.I12 * cby + b.I22 * cbz;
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
