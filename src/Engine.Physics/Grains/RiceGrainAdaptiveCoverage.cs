namespace Engine.Physics.Grains;

/// <summary>Accepted v9 coverage work. ExpandedDomains counts expansion events, not distinct Bodies.
/// DomainPairTests counts full overlap tests after the initial swept broadphase.</summary>
public readonly record struct RiceAdaptiveCoverageWork(long CoverageChecks, long ExpandedDomains,
    long DomainPairTests, long GlobalQueries);

public sealed partial class RiceGrainWorld
{
    private const long AdaptiveDomainPadding = S / 40;
    private GrainSweepBox[] adaptiveCoverageDomains = [];
    private GrainVector[] adaptiveCoverageOrigins = [];
    private int[] adaptiveCoverageExpandedBodies = [];
    private bool adaptiveCoverageInitialized, adaptiveCoverageOverflowed;
    private long adaptiveCoverageChecks, adaptiveCoverageExpansionCount, adaptiveCoveragePairTests, adaptiveCoverageGlobalQueries;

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
        }
        adaptiveCoverageInitialized = adaptiveCoverageOverflowed = false;
        if (resetWork)
            adaptiveCoverageChecks = adaptiveCoverageExpansionCount = adaptiveCoveragePairTests = adaptiveCoverageGlobalQueries = 0;
        // Public work remains the most recent accepted Tick after any refusal.
    }

    private void PublishAdaptiveCoverageWork()
        => LastAdaptiveCoverageWork = new(adaptiveCoverageChecks, adaptiveCoverageExpansionCount,
            adaptiveCoveragePairTests, adaptiveCoverageGlobalQueries);

    private bool PrepareAdaptiveCoverage(GrainScalar dt)
        => UpdateAdaptiveCoverage(dt, out _, out _);

    private bool CheckAdaptiveCoverage(GrainScalar dt, out bool added, out bool needsReplay)
        => UpdateAdaptiveCoverage(dt, out added, out needsReplay);

    private bool UpdateAdaptiveCoverage(GrainScalar dt, out bool added, out bool needsReplay)
    {
        adaptiveCoverageChecks++; added = needsReplay = false;
        // A failed query can leave expanded domains and a partial candidate union.
        // Containment cannot certify that union until the caller restarts the trial.
        if (adaptiveCoverageOverflowed) return false;
        if (!adaptiveCoverageInitialized)
        {
            adaptiveMappingValid = false;
            if (!BuildSphereSweeps(dt, true, out added, out _))
            { adaptiveCoverageOverflowed = true; return false; }
            sphereSweeps.CopyTo(adaptiveCoverageDomains, 0);
            candidatePosition.CopyTo(adaptiveCoverageOrigins, 0);
            adaptiveCoverageInitialized = true;
            for (int p = 0; p < pairCount; p++)
            {
                var (a, b) = pairs[p];
                needsReplay |= AdaptiveFuturePairNeedsPreparation(a, b, dt);
            }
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
            var p = candidatePosition[i] - shift; var q = p + (candidateVelocity[i] - common) * dt;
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
        if (expandedCount == 0) { sphereSweptPairs = true; return true; }

        bool complete = true;
        if (expandedCount > Count / 8)
        {
            adaptiveCoverageGlobalQueries++;
            adaptiveCoverageDomains.CopyTo(sphereSweeps, 0);
            for (int i = 0; i < Count; i++) sphereSweepOrder[i] = i;
            Array.Sort(sphereSweepOrder, sphereSweepComparer);
            for (int at = 0; at < Count && complete; at++)
            {
                int i = sphereSweepOrder[at];
                for (int next = at + 1; next < Count; next++)
                {
                    int j = sphereSweepOrder[next];
                    if (sphereSweeps[j].Minimum.XRaw > sphereSweeps[i].Maximum.XRaw) break;
                    if (!AppendAdaptiveDomainPair(i, j, dt, ref added, ref needsReplay)) { complete = false; break; }
                }
            }
        }
        else
        {
            // Expand all boxes first: two newly expanded domains must also see
            // each other. The membership bitset deduplicates either traversal.
            for (int at = 0; at < expandedCount && complete; at++)
            {
                int i = adaptiveCoverageExpandedBodies[at];
                for (int j = 0; j < Count; j++)
                {
                    if (j == i) continue;
                    if (!AppendAdaptiveDomainPair(i, j, dt, ref added, ref needsReplay)) { complete = false; break; }
                }
            }
        }
        if (added) pairRevision = unchecked(pairRevision + 1);
        sphereSweptPairs = true;
        if (!complete) adaptiveCoverageOverflowed = true;
        return complete;
    }

    private bool AppendAdaptiveDomainPair(int i, int j, GrainScalar dt, ref bool added, ref bool needsReplay)
    {
        adaptiveCoveragePairTests++;
        ref readonly var a = ref adaptiveCoverageDomains[i]; ref readonly var b = ref adaptiveCoverageDomains[j];
        if (b.Minimum.XRaw > a.Maximum.XRaw || a.Minimum.XRaw > b.Maximum.XRaw
            || b.Minimum.YRaw > a.Maximum.YRaw || a.Minimum.YRaw > b.Maximum.YRaw
            || b.Minimum.ZRaw > a.Maximum.ZRaw || a.Minimum.ZRaw > b.Maximum.ZRaw) return true;
        int first = Math.Min(i, j), second = Math.Max(i, j), stride = (Count + 63) / 64;
        int slot = first * stride + second / 64; ulong bit = 1UL << (second % 64);
        if ((sphereSweepMembers[slot] & bit) != 0) return true;
        if (pairCount == pairs.Length) return false;
        sphereSweepMembers[slot] |= bit; pairs[pairCount++] = (first, second); added = true;
        // Keep every overlap candidate, including broadphase false positives.
        // Replay is required only when the newly discovered partner can supply
        // a current/warm or future physical row that this trial did not prepare.
        needsReplay |= AdaptiveFuturePairNeedsPreparation(first, second, dt);
        return true;
    }
}
