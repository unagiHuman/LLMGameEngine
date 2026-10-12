using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

/// <summary>Accepted v9 coverage work. ExpandedDomains counts expansion events, not distinct Bodies.
/// DomainPairTests counts partner leaf overlap tests after the initial swept broadphase.
/// GlobalQueries counts full-roster queries (zero with the tree). TreeNodeVisits includes
/// rejected nodes; TreeLeafVisits counts reached leaves and TreeRefits changed bounds.</summary>
public readonly record struct RiceAdaptiveCoverageWork(long CoverageChecks, long ExpandedDomains,
    long DomainPairTests, long GlobalQueries, long TreeNodeVisits = 0, long TreeLeafVisits = 0, long TreeRefits = 0,
    long DenseExpansionBatches = 0, long PredictionBodies = 0, long PredictionReuseCalls = 0,
    long PredictionReuseBodies = 0, long BoundsSimdBuilds = 0, long BoundsCopiedBodies = 0,
    long BoundsSimdBatches = 0, long BoundsScalarTests = 0,
    long CurrentPredictionReuseCalls = 0, long CurrentPredictionReuseBodies = 0);

public sealed partial class RiceGrainWorld
{
    private const long AdaptiveDomainPadding = S / 40;
    private GrainSweepBox[] adaptiveCoverageDomains = [];
    private GrainVector[] adaptiveCoverageOrigins = [];
    private int[] adaptiveCoverageExpandedBodies = [];
    private struct AdaptiveCoverageNode
    {
        internal GrainSweepBox Bounds;
        internal int Left, Right, Parent, Body;
    }
    private AdaptiveCoverageNode[] adaptiveCoverageTree = [];
    private int[] adaptiveCoverageLeaves = [], adaptiveCoverageQueryStack = [];
    private uint[] adaptiveCoverageMortonKeys = [];
    private IComparer<int>? adaptiveCoverageMortonComparer;
    private int adaptiveCoverageTreeCount;
    private bool adaptiveCoverageInitialized, adaptiveCoverageOverflowed;
    private long adaptiveCoverageChecks, adaptiveCoverageExpansionCount, adaptiveCoveragePairTests, adaptiveCoverageGlobalQueries;
    private long adaptiveCoverageNodeVisits, adaptiveCoverageLeafVisits, adaptiveCoverageRefits;
    private long adaptiveCoverageDenseExpansionBatches;
    private long adaptivePredictionBodies, adaptivePredictionReuseCalls, adaptivePredictionReuseBodies;
    private long adaptiveCurrentPredictionReuseCalls, adaptiveCurrentPredictionReuseBodies;

    public RiceAdaptiveCoverageWork LastAdaptiveCoverageWork { get; private set; }

    // Called at construction as well as trial begin, so Tick traversal adds no arrays.
    private void BeginAdaptiveCoverage(bool resetWork = true)
    {
        InitializeSphereSweeps();
        if (adaptiveCoverageDomains.Length != Count)
        {
            adaptiveCoverageDomains = new GrainSweepBox[Count];
            adaptiveCoverageOrigins = new GrainVector[Count];
            adaptiveCoverageExpandedBodies = new int[Count];
            adaptiveCoverageTree = new AdaptiveCoverageNode[2 * Count - 1];
            adaptiveCoverageLeaves = new int[Count];
            adaptiveCoverageQueryStack = new int[2 * Count - 1];
            adaptiveCoverageMortonKeys = new uint[Count];
            adaptiveCoverageMortonComparer = Comparer<int>.Create((a, b) =>
            {
                int order = adaptiveCoverageMortonKeys[a].CompareTo(adaptiveCoverageMortonKeys[b]);
                return order == 0 ? a.CompareTo(b) : order;
            });
        }
        adaptiveCoverageInitialized = adaptiveCoverageOverflowed = false;
        adaptiveCoverageTreeCount = 0;
        if (resetWork)
        {
            adaptiveCoverageChecks = adaptiveCoverageExpansionCount = adaptiveCoveragePairTests = adaptiveCoverageGlobalQueries = 0;
            adaptiveCoverageNodeVisits = adaptiveCoverageLeafVisits = adaptiveCoverageRefits = 0;
            adaptiveCoverageDenseExpansionBatches = 0;
            adaptivePredictionBodies = adaptivePredictionReuseCalls = adaptivePredictionReuseBodies = 0;
            adaptiveCurrentPredictionReuseCalls = adaptiveCurrentPredictionReuseBodies = 0;
            sphereBoundsSimdBuilds = sphereBoundsCopiedBodies = sphereBoundsSimdBatches = sphereBoundsScalarTests = 0;
        }
        // Public work remains the most recent accepted Tick after any refusal.
    }

    private void PublishAdaptiveCoverageWork()
        => LastAdaptiveCoverageWork = new(adaptiveCoverageChecks, adaptiveCoverageExpansionCount,
            adaptiveCoveragePairTests, adaptiveCoverageGlobalQueries, adaptiveCoverageNodeVisits,
            adaptiveCoverageLeafVisits, adaptiveCoverageRefits, adaptiveCoverageDenseExpansionBatches,
            adaptivePredictionBodies, adaptivePredictionReuseCalls, adaptivePredictionReuseBodies,
            sphereBoundsSimdBuilds, sphereBoundsCopiedBodies, sphereBoundsSimdBatches, sphereBoundsScalarTests,
            adaptiveCurrentPredictionReuseCalls, adaptiveCurrentPredictionReuseBodies);

    private bool PrepareAdaptiveCoverage(GrainScalar dt)
        => UpdateAdaptiveCoverage(dt, out _, false, out _);

    // The Tick caller consumes this local receipt at the immediately following
    // current discovery, before either normal or friction changes velocity.
    private bool PrepareAdaptiveCoverageForCurrent(GrainScalar dt, out bool currentPredictionPrepared)
        => UpdateAdaptiveCoverageCore(dt, out _, false, out currentPredictionPrepared, true);

    private bool CheckAdaptiveCoverage(GrainScalar dt, out bool added, out bool needsReplay)
    {
        // v9 discovers and prepares future rows in its canonical local-update
        // phase. Coverage supplies the complete roster, not replay decisions.
        needsReplay = false;
        return UpdateAdaptiveCoverage(dt, out added, false, out _);
    }

    private bool CheckAdaptiveCoverage(GrainScalar dt, out bool added, out bool needsReplay, out bool predictionPrepared)
    {
        needsReplay = false;
        return UpdateAdaptiveCoverage(dt, out added, true, out predictionPrepared);
    }

    private bool UpdateAdaptiveCoverage(GrainScalar dt, out bool added, bool preparePrediction, out bool predictionPrepared)
        => UpdateAdaptiveCoverageCore(dt, out added, preparePrediction, out predictionPrepared, false);

    private bool UpdateAdaptiveCoverageCore(GrainScalar dt, out bool added, bool preparePrediction,
        out bool predictionPrepared, bool prepareCurrentPrediction)
    {
        adaptiveCoverageChecks++; added = predictionPrepared = false;
        // A failed query can leave expanded domains and a partial candidate union.
        // Containment cannot certify that union until the caller restarts the trial.
        if (adaptiveCoverageOverflowed) return false;
        if (!adaptiveCoverageInitialized)
        {
            adaptiveMappingValid = false;
            if (!BuildSphereSweepsCore(dt, true, out added, out _, prepareCurrentPrediction))
            { adaptiveCoverageOverflowed = true; return false; }
            sphereSweeps.CopyTo(adaptiveCoverageDomains, 0);
            candidatePosition.CopyTo(adaptiveCoverageOrigins, 0);
            long treeProfile = ProfileStamp(); BuildAdaptiveCoverageTree();
            profilingCoverageTreeBuild += ProfileElapsed(treeProfile);
            adaptiveCoverageInitialized = true;
            predictionPrepared = prepareCurrentPrediction;
            return true;
        }

        long shiftX = 0, shiftY = 0, shiftZ = 0, speedX = 0, speedY = 0, speedZ = 0;
        for (int i = 0; i < Count; i++)
        {
            var displacement = candidatePosition[i] - adaptiveCoverageOrigins[i];
            shiftX = checked(shiftX + displacement.XRaw); shiftY = checked(shiftY + displacement.YRaw);
            shiftZ = checked(shiftZ + displacement.ZRaw);
            speedX = checked(speedX + candidateVelocity[i].XRaw); speedY = checked(speedY + candidateVelocity[i].YRaw);
            speedZ = checked(speedZ + candidateVelocity[i].ZRaw);
        }
        var shift = new GrainVector(shiftX / Count, shiftY / Count, shiftZ / Count);
        var common = new GrainVector(speedX / Count, speedY / Count, speedZ / Count);
        long extent = Radius + S / 20 + 16;
        int expandedCount = 0;
        for (int i = 0; i < Count; i++)
        {
            // The same constant shift and linear common motion apply to every
            // Body. Relative distances therefore keep the existing sweep proof.
            var p = candidatePosition[i] - shift;
            var move = (candidateVelocity[i] - common) * dt;
            var q = p + move;
            // A checked Int64 product rounded by Q16 is in [-2^47, 2^47].
            // Its three-component Manhattan +8 therefore cannot overflow.
            // Prepare the existing pending column here without another array
            // or Future loop. Only a successful immediate caller may reuse it.
            if (preparePrediction || prepareCurrentPrediction) adaptivePendingMovement[i] = checked(Manhattan(move) + 8);
            var box = new GrainSweepBox
            {
                Minimum = new(Math.Min(p.XRaw, q.XRaw) - extent, Math.Min(p.YRaw, q.YRaw) - extent, Math.Min(p.ZRaw, q.ZRaw) - extent),
                Maximum = new(Math.Max(p.XRaw, q.XRaw) + extent, Math.Max(p.YRaw, q.YRaw) + extent, Math.Max(p.ZRaw, q.ZRaw) + extent)
            };
            ref var domain = ref adaptiveCoverageDomains[i];
            if (domain.Contains(box.Minimum) && domain.Contains(box.Maximum)) continue;
            // Reserve movement room only after a complete overlap query of the
            // expanded domain. Containment may then amortize small pose changes.
            domain.Include(box.Minimum, AdaptiveDomainPadding); domain.Include(box.Maximum, AdaptiveDomainPadding);
            adaptiveCoverageExpandedBodies[expandedCount++] = i;
            adaptiveCoverageExpansionCount++;
        }
        if (preparePrediction) adaptivePredictionBodies += Count;
        if (expandedCount == 0)
        { sphereSweptPairs = true; predictionPrepared = preparePrediction || prepareCurrentPrediction; return true; }

        if (expandedCount > Count / 8) adaptiveCoverageDenseExpansionBatches++;
        // All domains expand before any tree query. Monotone union refits are
        // complete before discovery, including expansion/expansion overlaps.
        long refitProfile = ProfileStamp();
        for (int at = 0; at < expandedCount; at++)
            RefitAdaptiveCoverageLeaf(adaptiveCoverageExpandedBodies[at]);
        profilingCoverageTreeRefit += ProfileElapsed(refitProfile);
        bool complete = true;
        long queryProfile = ProfileStamp();
        for (int at = 0; at < expandedCount; at++)
        {
            if (QueryAdaptiveCoverageDomain(adaptiveCoverageExpandedBodies[at], ref added)) continue;
            complete = false; break;
        }
        profilingCoverageTreeQuery += ProfileElapsed(queryProfile);
        if (added) pairRevision = unchecked(pairRevision + 1);
        sphereSweptPairs = true;
        if (!complete) adaptiveCoverageOverflowed = true;
        predictionPrepared = complete && (preparePrediction || prepareCurrentPrediction);
        return complete;
    }

    private void ReuseAdaptiveCoveragePrediction()
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        adaptivePredictionReuseCalls++;
        adaptivePredictionReuseBodies += Count;
    }

    private void ReuseAdaptiveCurrentPrediction()
    {
        adaptiveFutureSubsetReady = adaptiveFutureSubsetIncludesActive = false;
        adaptiveCurrentPredictionReuseCalls++;
        adaptiveCurrentPredictionReuseBodies += Count;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void BuildAdaptiveCoverageTree()
    {
        adaptiveCoverageTreeCount = 0;
        long lowX = long.MaxValue, lowY = long.MaxValue, lowZ = long.MaxValue;
        long highX = long.MinValue, highY = long.MinValue, highZ = long.MinValue;
        for (int body = 0; body < Count; body++)
        {
            var center = AdaptiveCoverageDoubledCentroid(in adaptiveCoverageDomains[body]);
            lowX = Math.Min(lowX, center.XRaw); highX = Math.Max(highX, center.XRaw);
            lowY = Math.Min(lowY, center.YRaw); highY = Math.Max(highY, center.YRaw);
            lowZ = Math.Min(lowZ, center.ZRaw); highZ = Math.Max(highZ, center.ZRaw);
        }
        long rangeX = checked(highX - lowX), rangeY = checked(highY - lowY), rangeZ = checked(highZ - lowZ);
        for (int body = 0; body < Count; body++)
        {
            var center = AdaptiveCoverageDoubledCentroid(in adaptiveCoverageDomains[body]);
            uint x = QuantizeAdaptiveCoverageCentroid(center.XRaw, lowX, rangeX);
            uint y = QuantizeAdaptiveCoverageCentroid(center.YRaw, lowY, rangeY);
            uint z = QuantizeAdaptiveCoverageCentroid(center.ZRaw, lowZ, rangeZ);
            adaptiveCoverageMortonKeys[body] = SpreadAdaptiveCoverageMortonBits(x)
                | SpreadAdaptiveCoverageMortonBits(y) << 1 | SpreadAdaptiveCoverageMortonBits(z) << 2;
        }
        // The existing initial minX scan has already registered every overlap.
        // Its order scratch is free after that scan. Morton keys group nearby
        // centroids in all three axes; Body breaks quantization ties. Median
        // splits keep bounded depth even if every key is identical.
        Array.Sort(sphereSweepOrder, adaptiveCoverageMortonComparer);
        BuildAdaptiveCoverageNode(0, Count, -1);
    }

    private static GrainVector AdaptiveCoverageDoubledCentroid(in GrainSweepBox bounds)
        => new(checked(bounds.Minimum.XRaw + bounds.Maximum.XRaw), checked(bounds.Minimum.YRaw + bounds.Maximum.YRaw),
            checked(bounds.Minimum.ZRaw + bounds.Maximum.ZRaw));

    private static uint QuantizeAdaptiveCoverageCentroid(long center, long minimum, long range)
        // Doubled centroids retain half-raw centers without rounding. Finite
        // Rice domains are many orders below Int64; checked operations also
        // reject any unexpected sum/range/product overflow rather than wrap.
        => range == 0 ? 0 : checked((uint)((center - minimum) * 1023 / range));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SpreadAdaptiveCoverageMortonBits(uint value)
    {
        value &= 0x000003ff;
        value = (value | value << 16) & 0x030000ff;
        value = (value | value << 8) & 0x0300f00f;
        value = (value | value << 4) & 0x030c30c3;
        return (value | value << 2) & 0x09249249;
    }

    private int BuildAdaptiveCoverageNode(int first, int length, int parent)
    {
        int index = adaptiveCoverageTreeCount++;
        ref var node = ref adaptiveCoverageTree[index];
        node.Parent = parent;
        if (length == 1)
        {
            int body = sphereSweepOrder[first];
            node.Body = body; node.Left = node.Right = -1;
            node.Bounds = adaptiveCoverageDomains[body];
            adaptiveCoverageLeaves[body] = index;
        }
        else
        {
            int leftLength = length / 2;
            node.Body = -1;
            node.Left = BuildAdaptiveCoverageNode(first, leftLength, index);
            node.Right = BuildAdaptiveCoverageNode(first + leftLength, length - leftLength, index);
            node.Bounds = adaptiveCoverageTree[node.Left].Bounds;
            node.Bounds.Include(adaptiveCoverageTree[node.Right].Bounds.Minimum, 0);
            node.Bounds.Include(adaptiveCoverageTree[node.Right].Bounds.Maximum, 0);
        }
        return index;
    }

    private void RefitAdaptiveCoverageLeaf(int body)
    {
        int leaf = adaptiveCoverageLeaves[body];
        var bounds = adaptiveCoverageDomains[body];
        adaptiveCoverageTree[leaf].Bounds = bounds;
        adaptiveCoverageRefits++;
        for (int index = adaptiveCoverageTree[leaf].Parent; index >= 0; index = adaptiveCoverageTree[index].Parent)
        {
            ref var node = ref adaptiveCoverageTree[index];
            // Domains never shrink during an epoch. Unioning this leaf into
            // each ancestor therefore equals refitting all descendant bounds.
            // Once an ancestor contains it, higher ancestors remain complete.
            if (node.Bounds.Contains(bounds.Minimum) && node.Bounds.Contains(bounds.Maximum)) break;
            node.Bounds.Include(bounds.Minimum, 0); node.Bounds.Include(bounds.Maximum, 0);
            adaptiveCoverageRefits++;
        }
    }

    private bool QueryAdaptiveCoverageDomain(int body, ref bool added)
    {
        int stackCount = 0;
        adaptiveCoverageQueryStack[stackCount++] = 0;
        ref readonly var domain = ref adaptiveCoverageDomains[body];
        while (stackCount != 0)
        {
            int index = adaptiveCoverageQueryStack[--stackCount];
            ref readonly var node = ref adaptiveCoverageTree[index];
            adaptiveCoverageNodeVisits++;
            if (node.Body >= 0) adaptiveCoverageLeafVisits++;
            if (node.Body >= 0 && node.Body != body) adaptiveCoveragePairTests++;
            if (!AdaptiveCoverageBoundsOverlap(in domain, in node.Bounds)) continue;
            if (node.Body >= 0)
            {
                // This inclusive leaf gate has already proved domain overlap.
                // Collecting candidates applies no impulses; the caller orders
                // the later row phases canonically. No hit buffer is required.
                if (node.Body != body && !AppendAdaptiveDomainPair(body, node.Body, ref added))
                    return false;
                continue;
            }
            adaptiveCoverageQueryStack[stackCount++] = node.Right;
            adaptiveCoverageQueryStack[stackCount++] = node.Left;
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AdaptiveCoverageBoundsOverlap(in GrainSweepBox a, in GrainSweepBox b)
        => b.Minimum.XRaw <= a.Maximum.XRaw && a.Minimum.XRaw <= b.Maximum.XRaw
            && b.Minimum.YRaw <= a.Maximum.YRaw && a.Minimum.YRaw <= b.Maximum.YRaw
            && b.Minimum.ZRaw <= a.Maximum.ZRaw && a.Minimum.ZRaw <= b.Maximum.ZRaw;

    private bool AppendAdaptiveDomainPair(int i, int j, ref bool added)
    {
        // Called only after the tree's inclusive leaf overlap test.
        int first = Math.Min(i, j), second = Math.Max(i, j), stride = (Count + 63) / 64;
        int slot = first * stride + second / 64; ulong bit = 1UL << (second % 64);
        if ((sphereSweepMembers[slot] & bit) != 0) return true;
        if (pairCount == pairs.Length) return false;
        sphereSweepMembers[slot] |= bit; pairs[pairCount++] = (first, second); added = true;
        return true;
    }
}
