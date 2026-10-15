using System.Diagnostics;
using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private bool SphereCcdFamily => SolverMode is RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive;
    private bool SphereLowIteration => SolverMode == RiceSolverMode.SphereContacts || SphereCcdFamily;
    private bool sphereSweptPairs;
    private bool sphereStaticCoverage;
    private GrainSweepBox[] sphereSweeps = [];
    private int[] sphereSweepOrder = [];
    private ulong[] sphereSweepMembers = [];
    private IComparer<int>? sphereSweepComparer;
    private int spherePredictionRestarts;
    private int sphereCandidateExpansions;

    private int SuggestedSphereCcdWidth(int clock, long start, int limit)
    {
        if (FixedTicksPerSecond == 50) return SuggestedFixed50CcdWidth(clock, start, limit);
        int remaining = 1 << BitOperations.Log2((uint)(S - clock));
        if (SolverMode == RiceSolverMode.SphereAdaptive && clock == 0) return Math.Min(limit, remaining);
        // A saved warm step supplies a deterministic hint after Load as well.
        // Grow only when the incoming relative sweeps already fit; the actual
        // post-Impulse guard remains authoritative in either case.
        int hint = workingPersistentStepRaw == 0 ? (int)S / 4
            : Math.Max((int)S / 32, checked((int)workingPersistentStepRaw * 64));
        int width = Math.Min(Math.Min(limit, remaining), hint);
        while (width * 2 <= limit && width * 2 <= remaining
            && SphereCcdMotionFits(F(width * 2 / 64), Tick * S + clock, start, RiceCcdSubdivisionContext.WidthGrowth)) width *= 2;
        return width;
    }

    private bool StaticSphereSweepCovered(GrainScalar dt)
    {
        // Static candidates include every origin pair up to Cell. All starts
        // and projected ends inside one common-translation ball of S/12 imply
        // every omitted pair stays >Cell-2*S/12-64 >2R+skin throughout the line.
        var shift = candidatePosition[0] - pairOrigin[0];
        var common = candidateVelocity[0];
        const long radius = S / 12 - 4;
        for (int i = 0; i < Count; i++)
        {
            var p = candidatePosition[i] - pairOrigin[i] - shift;
            if (Squared(p) > (ulong)(radius * radius)
                || Squared(p + (candidateVelocity[i] - common) * dt) > (ulong)(radius * radius)) return false;
        }
        return true;
    }

    private bool PrepareSphereCoverage(GrainScalar dt, bool reset)
    {
        if (SolverMode == RiceSolverMode.SphereAdaptive) return PrepareAdaptiveCoverage(dt);
        if (reset)
        {
            if (!sphereStaticCoverage) BuildPairs(candidatePosition);
            sphereStaticCoverage = true;
            if (StaticSphereSweepCovered(dt)) { sphereSweptPairs = true; return true; }
            sphereStaticCoverage = false;
            return BuildSphereSweeps(dt, true, out _, out _);
        }
        return BuildSphereSweeps(dt, false, out _, out _);
    }

    private bool CheckSphereCoverage(GrainScalar dt, out bool added, out bool needsReplay)
    {
        if (SolverMode == RiceSolverMode.SphereAdaptive) return CheckAdaptiveCoverage(dt, out added, out needsReplay);
        added = needsReplay = false;
        if (sphereStaticCoverage)
        {
            if (StaticSphereSweepCovered(dt)) return true;
            // Keep every prepared static pair before adding the post-Impulse
            // sweep. Changing scratch pair indexes would invalidate row caches.
            InitializeSphereSweeps(); Array.Clear(sphereSweepMembers);
            int stride = (Count + 63) / 64;
            for (int p = 0; p < pairCount; p++)
            { var (a, b) = pairs[p]; sphereSweepMembers[a * stride + b / 64] |= 1UL << (b % 64); }
            sphereStaticCoverage = false;
        }
        return BuildSphereSweeps(dt, false, out added, out needsReplay);
    }

    private void InitializeSphereSweeps()
    {
        if (sphereSweeps.Length == Count) return;
        sphereSweeps = new GrainSweepBox[Count]; sphereSweepOrder = new int[Count];
        sphereSweepMembers = new ulong[Count * ((Count + 63) / 64)];
        if (SolverMode == RiceSolverMode.SphereAdaptive) InitializeSphereBoundsSimd();
        sphereSweepComparer = Comparer<int>.Create((a, b) =>
        {
            int order = sphereSweeps[a].Minimum.XRaw.CompareTo(sphereSweeps[b].Minimum.XRaw);
            return order == 0 ? a.CompareTo(b) : order;
        });
    }

    // All COM trajectories share one clock. Subtracting one linear common
    // translation preserves pair distances and avoids broadphase inflation
    // when the pan transports the pile. The 16 raw padding covers endpoint
    // rounding; the extra skin prepares the same speculative rows as v7.
    private bool BuildSphereSweeps(GrainScalar dt, bool reset, out bool added, out bool needsReplay)
        => BuildSphereSweepsCore(dt, reset, out added, out needsReplay, false);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private bool BuildSphereSweepsCore(GrainScalar dt, bool reset, out bool added, out bool needsReplay,
        bool prepareCurrentPrediction)
    {
        InitializeSphereSweeps(); added = needsReplay = false;
        if (reset) { Array.Clear(sphereSweepMembers); pairCount = 0; pairRevision = unchecked(pairRevision + 1); }
        long x = 0, y = 0, z = 0;
        for (int i = 0; i < Count; i++)
        { x = checked(x + candidateVelocity[i].XRaw); y = checked(y + candidateVelocity[i].YRaw); z = checked(z + candidateVelocity[i].ZRaw); }
        var common = new GrainVector(x / Count, y / Count, z / Count);
        long extent = Radius + S / 20 + 16;
        if (SolverMode == RiceSolverMode.SphereAdaptive) extent += AdaptiveDomainPadding;
        for (int i = 0; i < Count; i++)
        {
            var p = candidatePosition[i]; var move = (candidateVelocity[i] - common) * dt; var q = p + move;
            // Each checked Q16 product already succeeded above, so the rounded
            // components are in [-2^47, 2^47] and Manhattan(move)+8 cannot throw.
            // Partial writes are never reusable: only complete Coverage returns
            // its local receipt, and the direct / old CCD wrapper stays false.
            if (prepareCurrentPrediction) adaptivePendingMovement[i] = checked(Manhattan(move) + 8);
            sphereSweeps[i] = new() { Minimum = new(Math.Min(p.XRaw, q.XRaw) - extent, Math.Min(p.YRaw, q.YRaw) - extent, Math.Min(p.ZRaw, q.ZRaw) - extent),
                Maximum = new(Math.Max(p.XRaw, q.XRaw) + extent, Math.Max(p.YRaw, q.YRaw) + extent, Math.Max(p.ZRaw, q.ZRaw) + extent) };
            sphereSweepOrder[i] = i;
        }
        Array.Sort(sphereSweepOrder, sphereSweepComparer);
        if (SolverMode == RiceSolverMode.SphereAdaptive && SphereBoundsSimdAvailable)
        {
            if (!EnumerateSphereSweepBounds(true, ref added, ref needsReplay)) return false;
        }
        else
        {
            int stride = (Count + 63) / 64;
            for (int at = 0; at < Count; at++)
            {
                int i = sphereSweepOrder[at]; ref readonly var a = ref sphereSweeps[i];
                for (int next = at + 1; next < Count; next++)
                {
                    int j = sphereSweepOrder[next]; ref readonly var b = ref sphereSweeps[j];
                    if (b.Minimum.XRaw > a.Maximum.XRaw) break;
                    if (b.Minimum.YRaw > a.Maximum.YRaw || a.Minimum.YRaw > b.Maximum.YRaw
                        || b.Minimum.ZRaw > a.Maximum.ZRaw || a.Minimum.ZRaw > b.Maximum.ZRaw) continue;
                    int first = Math.Min(i, j), second = Math.Max(i, j), slot = first * stride + second / 64;
                    ulong bit = 1UL << (second % 64);
                    if ((sphereSweepMembers[slot] & bit) != 0) continue;
                    if (pairCount == pairs.Length) return false;
                    sphereSweepMembers[slot] |= bit; pairs[pairCount++] = (first, second); added = true;
                    // Preparation always rejects a start witness outside this axis
                    // reach, including cached warm rows. Such a future partner can
                    // change coverage but cannot change this interval's impulses.
                    var delta = candidatePosition[second] - candidatePosition[first];
                    long reach = 2 * Radius + S / 10 + 4;
                    needsReplay |= SolverMode == RiceSolverMode.SphereAdaptive
                        || Math.Abs(delta.XRaw) <= reach && Math.Abs(delta.YRaw) <= reach && Math.Abs(delta.ZRaw) <= reach;
                }
            }
        }
        if (added && !reset) pairRevision = unchecked(pairRevision + 1);
        sphereSweptPairs = true;
        return true;
    }

    // Exact unscaled dot products choose a closest-point parameter. Flooring
    // that parameter and rounding the point can only overestimate the true
    // minimum by ceil(|move|/S)+4 raw; subtract it before certifying separation.
    private static long SphereSweepDistanceLower(GrainVector delta, GrainVector move)
    {
        if (!SphereSweepProjectionFitsInt64(delta, move)) return SphereSweepDistanceLowerWide(delta, move);
        // |move_i|<=2^16 gives square<=3*2^32. |delta_i|<=2^24
        // gives |dot|<=3*2^40 and |-dot*S|<=3*2^56<2^58. Every
        // product, left-associated sum, negation and division fits Int64.
        long square = move.XRaw * move.XRaw + move.YRaw * move.YRaw + move.ZRaw * move.ZRaw;
        if (square == 0) return LengthFloor(delta);
        long t = SphereSweepClosestParameterBounded(delta, move, square);
        return SphereSweepDistanceLowerProjected(delta, move, t);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static bool SphereSweepProjectionFitsInt64(GrainVector delta, GrainVector move)
        // Modular unsigned range tests reject both Int64 extremes without an
        // Abs/negation overflow. These pure guards add no rejection exception.
        => unchecked((ulong)(delta.XRaw + (1L << 24))) <= 2UL * (1UL << 24)
            && unchecked((ulong)(delta.YRaw + (1L << 24))) <= 2UL * (1UL << 24)
            && unchecked((ulong)(delta.ZRaw + (1L << 24))) <= 2UL * (1UL << 24)
            && unchecked((ulong)(move.XRaw + (1L << 16))) <= 2UL * (1UL << 16)
            && unchecked((ulong)(move.YRaw + (1L << 16))) <= 2UL * (1UL << 16)
            && unchecked((ulong)(move.ZRaw + (1L << 16))) <= 2UL * (1UL << 16);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static long SphereSweepClosestParameterBounded(GrainVector delta, GrainVector move, long square)
    {
        long dot = delta.XRaw * move.XRaw + delta.YRaw * move.YRaw + delta.ZRaw * move.ZRaw;
        // square>0 and the bounded numerator cannot overflow. These endpoints
        // equal the original toward-zero division followed by [0,S] clamping.
        if (dot >= 0) return 0;
        if (dot <= -square) return S;
        // -square<dot<0 proves the remaining quotient is already in [0,S).
        return -dot * S / square;
    }

    // Preserve the original wide arithmetic for all unproved inputs and for
    // the focused differential oracle, including its unchecked Int128 behavior.
    private static long SphereSweepDistanceLowerWide(GrainVector delta, GrainVector move)
    {
        Int128 square = (Int128)move.XRaw * move.XRaw + (Int128)move.YRaw * move.YRaw + (Int128)move.ZRaw * move.ZRaw;
        if (square == 0) return LengthFloor(delta);
        Int128 dot = (Int128)delta.XRaw * move.XRaw + (Int128)delta.YRaw * move.YRaw + (Int128)delta.ZRaw * move.ZRaw;
        long t = (long)Int128.Clamp(-dot * S / square, 0, S);
        return SphereSweepDistanceLowerProjected(delta, move, t);
    }

    private static long SphereSweepDistanceLowerProjected(GrainVector delta, GrainVector move, long t)
        // Retain the original rounded product, checked point addition, first
        // LengthFloor, then LengthCeiling. A zero move never reaches this tail.
        => LengthFloor(delta + move * F(t)) - (LengthCeiling(move) + S - 1) / S - 4;

    private static long LengthFloor(GrainVector value)
    {
        ulong square = Squared(value); long root = GrainVector.Root(square);
        return (ulong)(root * root) > square ? root - 1 : root;
    }

    private bool SphereCcdMotionFits(GrainScalar dt, long clock, long start,
        RiceCcdSubdivisionContext context = RiceCcdSubdivisionContext.PostImpulse, bool adaptivePendingPrepared = false)
    {
        if (SolverMode == RiceSolverMode.SphereAdaptive) return AdaptiveSphereMotionFits(dt, clock, start, adaptivePendingPrepared);
        if (collectingCcdSubdivisionDiagnostics) RecordCcdSubdivisionCall(context);
        long budget = Radius / 2 - 4;
        for (int p = 0; p < pairCount; p++)
        {
            var (a, b) = pairs[p]; var delta = candidatePosition[b] - candidatePosition[a];
            var move = (candidateVelocity[b] - candidateVelocity[a]) * dt;
            // The near bound is relative, rather than absolute grain speed.
            if (Manhattan(move) + 8 <= budget) continue;
            if (SphereSweepDistanceLower(delta, move) > 2 * Radius + 16) continue;
            if (collectingCcdSubdivisionDiagnostics)
                RecordCcdSubdivisionFailure(context, RiceCcdSubdivisionKind.Pair, a, b, clock, dt, delta, move,
                    LengthFloor(delta) - 2 * Radius, Manhattan(move) + 8, budget);
            return false;
        }
        var first = PoseAt(clock, start); var last = PoseAt(clock + dt.Raw * 64, start);
        long angleRate = 0, du = 0;
        if (start >= 0 && clock >= start * S && clock < (start + 32) * S)
        {
            int key = (int)((clock - start * S) / (4 * S));
            angleRate = 32 * Math.Abs(TossTilt[key + 1] - TossTilt[key]);
            du = (Math.Abs(TossTilt[key + 1] - TossTilt[key]) * dt.Raw * 64 + 4 * S - 1) / (4 * S) + 1;
        }
        long curve = (long)(((Int128)BowlRadius * du * du + 2 * S * S - 1) / (2 * S * S));
        var center0 = first.Position + first.Rotate(new(0, BowlRadius, 0));
        var center1 = last.Position + last.Rotate(new(0, BowlRadius, 0));
        long translation = LengthCeiling(last.Position - first.Position);
        for (int i = 0; i < Count; i++)
        {
            var point = candidatePosition[i]; var move = candidateVelocity[i] * dt; var end = point + move;
            // A linear sphere sweep cannot cross the floor if both ends clear it.
            if (Math.Min(point.YRaw, end.YRaw) < -4 * S + Radius + 16
                && Math.Abs(move.YRaw) + 4 > budget)
            {
                if (collectingCcdSubdivisionDiagnostics)
                    RecordCcdSubdivisionFailure(context, RiceCcdSubdivisionKind.Floor, i, -1, clock, dt,
                        new(0, point.YRaw + 4 * S, 0), move, point.YRaw - Radius + 4 * S,
                        Math.Abs(move.YRaw) + 4, budget);
                return false;
            }
            // |C''(u)| <= 4*BowlRadius, hence chord deviation <= R*du^2/2.
            // 152 raw covers PoseAt rounding AND the Q16 inverse-rotation metric.
            long radius = Math.Max(LengthCeiling(point - center0), LengthCeiling(end - center1));
            if (radius + curve + 152 <= BowlRadius - Radius) continue;
            if (SphereSweepDistanceLower(point - center0, move - (center1 - center0)) - curve - 152 > BowlRadius + 3 * Radius + 16)
                continue; // outside the existing finite membrane neighborhood for the entire interval
            long lever = LengthCeiling(point - first.Position) + Radius + 8 + LengthCeiling(move) + translation;
            long relative = MultiplyCeiling(Manhattan(candidateVelocity[i] - first.LinearVelocity), dt.Raw);
            long rotation = MultiplyCeiling(MultiplyCeiling(angleRate, lever), dt.Raw);
            long rounding = angleRate == 0 ? 0 : 8 * ((lever + S - 1) / S);
            if (translation != 0) rounding += 4;
            long wallMove = checked(relative + rotation + rounding + 8);
            // Do not rely on endpoint-only open-lip tests. The same relative
            // transform bound proves that the entire sphere stays above it.
            long localY = first.InverseRotate(point - first.Position).YRaw;
            if (localY - Radius - wallMove > BowlDepth) continue;
            if (wallMove > budget)
            {
                if (collectingCcdSubdivisionDiagnostics)
                {
                    var delta = point - center0; var relativeMove = move - (center1 - center0);
                    RecordCcdSubdivisionFailure(context, RiceCcdSubdivisionKind.Bowl, i, -1, clock, dt,
                        delta, relativeMove, BowlRadius - Radius - LengthFloor(delta), wallMove, budget,
                        curve, relative, rotation, rounding);
                }
                return false;
            }
        }
        return true;
    }

    private void StepSphereCcd(bool toss)
    {
        ResetAdaptiveSupportUnionWork();
        BeginCcdSubdivisionDiagnostics();
        long total = ProfileStamp(), integration = 0, preparation = 0, velocityTime = 0, positionTime = 0, geometry = 0;
        long coverageTime = 0, discoveryTime = 0, rowsTime = 0;
        RiceGrainTimings detailTotals = default;
        for (int limit = (int)S, retry = 0; ; limit /= 2, retry++)
        {
            try
            {
                StepPersistent(toss, limit);
                LastStatistics = LastStatistics with { RetryCount = retry, BodyIntegrations = LastStatistics.Substeps * Count };
                LastTimings = WithSphereDetailTimings(new(Stopwatch.Frequency, integration + profilingIntegration, preparation + profilingPreparation,
                    velocityTime + profilingVelocity, positionTime + profilingPosition, geometry + profilingGeometry, ProfileElapsed(total))
                { CandidateCoverage = coverageTime + profilingCandidateCoverage,
                    ContactDiscovery = discoveryTime + profilingContactDiscovery, ContactRows = rowsTime + profilingContactRows },
                    AddSphereDetailTimings(detailTotals, CaptureSphereDetailTimings()));
                PublishCcdSubdivisionDiagnostics();
                if (SolverMode == RiceSolverMode.SphereAdaptive)
                { PublishAdaptivePairFrontierWork(); PublishAdaptiveCoverageWork(); PublishAdaptiveGeometryWork(); }
                return;
            }
            catch (RigidBodyException e) when (e.Code == "RICE_CONTACT_RESIDUAL" && limit > S / 32)
            {
                // Accepted bodies, warm state, clock, statistics and timings have
                // not been published. BeginPersistentContacts resets trial caches.
                integration += profilingIntegration; preparation += profilingPreparation; velocityTime += profilingVelocity;
                positionTime += profilingPosition; geometry += profilingGeometry;
                coverageTime += profilingCandidateCoverage; discoveryTime += profilingContactDiscovery; rowsTime += profilingContactRows;
                detailTotals = AddSphereDetailTimings(detailTotals, CaptureSphereDetailTimings());
            }
        }
    }
}
