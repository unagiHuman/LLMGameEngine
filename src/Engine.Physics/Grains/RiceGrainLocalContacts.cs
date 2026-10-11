using Engine.Core.Jobs;
using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private struct GrainSweepBox
    {
        internal GrainVector Minimum, Maximum;
        internal bool Contains(GrainVector p) => p.XRaw >= Minimum.XRaw && p.XRaw <= Maximum.XRaw
            && p.YRaw >= Minimum.YRaw && p.YRaw <= Maximum.YRaw && p.ZRaw >= Minimum.ZRaw && p.ZRaw <= Maximum.ZRaw;
        internal bool Overlaps(GrainSweepBox other, GrainVector extent, GrainVector otherExtent)
            => Minimum.XRaw - extent.XRaw <= other.Maximum.XRaw + otherExtent.XRaw
            && Maximum.XRaw + extent.XRaw >= other.Minimum.XRaw - otherExtent.XRaw
            && Minimum.YRaw - extent.YRaw <= other.Maximum.YRaw + otherExtent.YRaw && Maximum.YRaw + extent.YRaw >= other.Minimum.YRaw - otherExtent.YRaw
            && Minimum.ZRaw - extent.ZRaw <= other.Maximum.ZRaw + otherExtent.ZRaw && Maximum.ZRaw + extent.ZRaw >= other.Minimum.ZRaw - otherExtent.ZRaw;
        internal void Include(GrainVector p, long padding)
        {
            Minimum = new(Math.Min(Minimum.XRaw, p.XRaw - padding), Math.Min(Minimum.YRaw, p.YRaw - padding), Math.Min(Minimum.ZRaw, p.ZRaw - padding));
            Maximum = new(Math.Max(Maximum.XRaw, p.XRaw + padding), Math.Max(Maximum.YRaw, p.YRaw + padding), Math.Max(Maximum.ZRaw, p.ZRaw + padding));
        }
    }

    private GrainSweepBox[] localSweeps = [];
    private GrainSweepBox[] localPoseSweeps = [];
    private GrainVector[] localShapeExtent = [], localPoseExtent = [];
    private GrainVector[] localNumericAxisA = [], localNumericAxisB = [];
    private int[] localParent = [], localBodyGroup = [], localGroupSizes = [], localGroupStarts = [], localBodies = [];
    private int[] localPairGroups = [], localPairStarts = [], localPairCounts = [], localPairs = [];
    private int[] localPairFirst = [], localPairSecond = [], localOrdered = [], localWallSlots = [];
    private bool[] localPublished = [];
    private long[] localAngularMovement = [];
    private long[] localPoseMovement = [], localPairAllowance = [], localWallAllowance = [];
    private int[] localRowEpochs = [];
    private long[] localPreparedParameterA = [], localPreparedParameterB = [];
    private ulong[] localSweepPartners = [];
    private int localSweepWords;
    private int localRowEpoch;
    private int localGroupCount, localOrderedCount, localBodyIntegrations;
    private bool localTopologyChanged;
    private const int LocalMinimumWidth = (int)S / 64;

    /// <summary>Runs the explicit v5 solver using a caller-owned Core scheduler. Worker count cannot change the phase order.</summary>
    public void StepJobs(JobScheduler scheduler, bool toss = false)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        if (SolverMode != RiceSolverMode.LocalContacts) throw new RigidBodyException("RICE_JOBS_SOLVER");
        StepLocal(toss, scheduler);
    }

    private void InitializeLocalStorage()
    {
        if (localSweeps.Length != 0) return;
        localSweeps = new GrainSweepBox[Count]; localPoseSweeps = new GrainSweepBox[Count]; localParent = new int[Count]; localBodyGroup = new int[Count];
        localShapeExtent = new GrainVector[Count]; localPoseExtent = new GrainVector[Count];
        localNumericAxisA = new GrainVector[PersistentContactCapacity]; localNumericAxisB = new GrainVector[PersistentContactCapacity];
        localGroupSizes = new int[Count]; localGroupStarts = new int[Count]; localBodies = new int[Count];
        localPairGroups = new int[pairs.Length]; localPairStarts = new int[Count]; localPairCounts = new int[Count];
        localPairs = new int[pairs.Length]; localPairFirst = new int[pairs.Length]; localPairSecond = new int[pairs.Length];
        localWallSlots = new int[Count * 4]; localOrdered = new int[PersistentContactCapacity];
        localPublished = new bool[PersistentContactCapacity]; localAngularMovement = new long[Count];
        localPoseMovement = new long[Count]; localPairAllowance = new long[pairs.Length]; localWallAllowance = new long[Count * 2];
        localRowEpochs = new int[PersistentContactCapacity];
        localPreparedParameterA = new long[PersistentContactCapacity]; localPreparedParameterB = new long[PersistentContactCapacity];
        localSweepWords = (Count + 63) / 64; localSweepPartners = new ulong[Count * localSweepWords];
    }
    private int LocalRoot(int body)
    {
        while (localParent[body] != body) { localParent[body] = localParent[localParent[body]]; body = localParent[body]; }
        return body;
    }
    private void BuildLocalGroups()
    {
        for (int i = 0; i < Count; i++) localParent[i] = i;
        Array.Clear(localSweepPartners);
        pairCount = 0;
        // Inclusive swept shape boxes include the normalized Euler path, with a sphere fallback for large turns.
        for (int a = 0; a < Count; a++) for (int b = a + 1; b < Count; b++)
        {
            if (!localSweeps[a].Overlaps(localSweeps[b], localShapeExtent[a], localShapeExtent[b])) continue;
            if (pairCount == pairs.Length) throw new RigidBodyException("RICE_PAIR_COUNT");
            pairs[pairCount++] = (a, b);
            localSweepPartners[a * localSweepWords + b / 64] |= 1UL << (b & 63);
            localSweepPartners[b * localSweepWords + a / 64] |= 1UL << (a & 63);
            int ra = LocalRoot(a), rb = LocalRoot(b);
            if (ra != rb) localParent[Math.Max(ra, rb)] = Math.Min(ra, rb);
        }
        pairRevision = unchecked(pairRevision + 1);
        Array.Fill(localBodyGroup, -1); Array.Clear(localGroupSizes); Array.Clear(localPairCounts);
        localGroupCount = 0;
        for (int i = 0; i < Count; i++)
        {
            int root = LocalRoot(i);
            if (localBodyGroup[root] < 0) localBodyGroup[root] = localGroupCount++;
            localBodyGroup[i] = localBodyGroup[root]; localGroupSizes[localBodyGroup[i]]++;
        }
        int start = 0;
        for (int g = 0; g < localGroupCount; g++) { localGroupStarts[g] = start; start += localGroupSizes[g]; }
        Array.Clear(localGroupSizes);
        for (int i = 0; i < Count; i++) { int g = localBodyGroup[i]; localBodies[localGroupStarts[g] + localGroupSizes[g]++] = i; }
        RebuildLocalPairRanges();
        // Hash lookup happens at Tick/topology preparation, never during stable microstep traversal.
        for (int p = 0; p < pairCount; p++) { var (a, b) = pairs[p]; localPairFirst[p] = FindPersistent(a, b, 0); localPairSecond[p] = FindPersistent(a, b, 1); }
        for (int i = 0; i < Count; i++) for (int f = 0; f < 4; f++) localWallSlots[i * 4 + f] = FindPersistent(i, -1, f);
    }

    private void RebuildLocalPairRanges()
    {
        Array.Clear(localPairCounts);
        for (int p = 0; p < pairCount; p++) { int g = localBodyGroup[pairs[p].A]; localPairGroups[p] = g; localPairCounts[g]++; }
        int start = 0;
        for (int g = 0; g < localGroupCount; g++) { localPairStarts[g] = start; start += localPairCounts[g]; }
        Array.Clear(localPairCounts);
        for (int p = 0; p < pairCount; p++) { int g = localPairGroups[p]; localPairs[localPairStarts[g] + localPairCounts[g]++] = p; }
    }

    private void RestoreLocalSegment(int group)
    {
        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
        {
            int i = localBodies[at]; candidateVelocity[i] = segmentVelocity[i]; candidateMomentum[i] = segmentMomentum[i];
            candidatePosition[i] = previousPosition[i]; candidateAxis[i] = previousAxis[i]; halfAxes[i] = candidateAxis[i] * F(Half);
        }
    }

    private bool LocalEnvelopeFits(int group, int clock, GrainScalar dt, bool integrated)
    {
        bool fits = true;
        localTopologyChanged = false;
        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
        {
            int i = localBodies[at]; var end = integrated ? candidatePosition[i] : candidatePosition[i] + candidateVelocity[i] * dt;
            var extent = integrated ? localPoseExtent[i] : LocalShapeExtent(candidateAxis[i], LocalAngularMovement(candidateMomentum[i], candidateAxis[i], dt.Raw));
            var oldExtent = localShapeExtent[i]; localShapeExtent[i] = MaximumComponents(oldExtent, extent);
            bool shapeFits = oldExtent == localShapeExtent[i];
            bool poseFits = !integrated || localSweeps[i].Contains(localPoseSweeps[i].Minimum) && localSweeps[i].Contains(localPoseSweeps[i].Maximum);
            if (localSweeps[i].Contains(end) && poseFits && shapeFits) continue;
            if (!localSweeps[i].Contains(end) || !poseFits)
            {
                localSweeps[i].Include(end, S / 20);
                if (integrated) { localSweeps[i].Include(localPoseSweeps[i].Minimum, S / 20); localSweeps[i].Include(localPoseSweeps[i].Maximum, S / 20); }
                var remaining = F((S - clock) / 64);
                // A larger prediction accelerates convergence; only containment of actual paths is the proof.
                localSweeps[i].Include(end + candidateVelocity[i] * remaining + new GrainVector(0, -981 * S, 0) * remaining * remaining, S / 20);
            }
            // Growing a box is safe at the current clock if its partner set is unchanged.
            // New partners in this group share the same clock; replay this interval after adding them.
            // Cross-group partners require replay of the entire Tick before merging independent clocks.
            for (int j = 0; j < Count; j++)
                if (j != i && (localSweepPartners[i * localSweepWords + j / 64] & (1UL << (j & 63))) == 0
                    && localSweeps[i].Overlaps(localSweeps[j], localShapeExtent[i], localShapeExtent[j]))
                {
                    if (localBodyGroup[j] != group) { fits = false; continue; }
                    if (pairCount == pairs.Length) throw new RigidBodyException("RICE_PAIR_COUNT");
                    int a = Math.Min(i, j), b = Math.Max(i, j), p = pairCount++;
                    pairs[p] = (a, b); localPairFirst[p] = FindPersistent(a, b, 0); localPairSecond[p] = FindPersistent(a, b, 1);
                    separationCertificates[p] = default;
                    localSweepPartners[i * localSweepWords + j / 64] |= 1UL << (j & 63);
                    localSweepPartners[j * localSweepWords + i / 64] |= 1UL << (i & 63);
                    localTopologyChanged = true;
                }
        }
        if (localTopologyChanged) RebuildLocalPairRanges();
        return fits;
    }

    private static GrainVector MaximumComponents(GrainVector a, GrainVector b)
        => new(Math.Max(a.XRaw, b.XRaw), Math.Max(a.YRaw, b.YRaw), Math.Max(a.ZRaw, b.ZRaw));
    private GrainVector LocalShapeExtent(GrainVector direction, long angularMovement)
    {
        if (CollisionShape == RiceCollisionShape.Sphere) return new(Radius + 16, Radius + 16, Radius + 16);
        long sphere = Half + Radius + 16;
        var half = direction * F(Half);
        return new(Math.Min(sphere, Math.Abs(half.XRaw) + Radius + angularMovement),
            Math.Min(sphere, Math.Abs(half.YRaw) + Radius + angularMovement),
            Math.Min(sphere, Math.Abs(half.ZRaw) + Radius + angularMovement));
    }

    private long LocalAngularMovement(GrainVector angularMomentum, GrainVector direction, long dtRaw)
        => CollisionShape == RiceCollisionShape.Sphere ? 16
            : MultiplyCeiling(2 * Half, MultiplyCeiling(Manhattan(GrainVector.Cross(Response(angularMomentum, direction), direction)), dtRaw)) + 16;

    private long LocalRemainingMargin(int pair, int a, int b)
    {
        ref var c = ref separationCertificates[pair];
        if (c.Margin <= 0 || c.Revision != pairRevision) return 0;
        long drift = checked(Manhattan(candidatePosition[b] - candidatePosition[a] - c.RelativePosition)
            + MultiplyCeiling(Half, checked(Manhattan(candidateAxis[a] - c.AxisA) + Manhattan(candidateAxis[b] - c.AxisB))));
        return c.Margin - drift;
    }
    private bool LocalMotionFits(int group, GrainScalar dt, GrainBowlPose pose, long clock, long start)
    {
        var nextPose = PoseAt(clock + dt.Raw * 64, start);
        long translation = LengthCeiling(nextPose.Position - pose.Position), angleRate = 0;
        if (start >= 0 && clock >= start * S && clock < (start + 32) * S)
        { int segment = (int)((clock - start * S) / (4 * S)); angleRate = 32 * Math.Abs(TossTilt[segment + 1] - TossTilt[segment]); }
        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
        {
            int i = localBodies[at];
            long angular = LocalAngularMovement(candidateMomentum[i], candidateAxis[i], dt.Raw);
            localAngularMovement[i] = angular;
            long linear = MultiplyCeiling(Manhattan(candidateVelocity[i]), dt.Raw);
            long floorMove = MultiplyCeiling(Math.Abs(candidateVelocity[i].YRaw), dt.Raw) + angular + 4;
            long floorMargin = candidatePosition[i].YRaw - Math.Abs(halfAxes[i].YRaw) - Radius + 4 * S;
            if (floorMargin <= floorMove && floorMove > Radius / 2 - 4) return false;
            localWallAllowance[i * 2] = floorMargin > floorMove ? floorMargin + Radius - floorMove - 128 : Radius - InternalDepth - 128 - floorMove;
            var local = pose.InverseRotate(candidatePosition[i] - pose.Position);
            long lever = LengthCeiling(candidatePosition[i] - pose.Position) + Half + Radius + 8 + linear + translation;
            long wallMove = MultiplyCeiling(Manhattan(candidateVelocity[i] - pose.LinearVelocity), dt.Raw)
                + MultiplyCeiling(MultiplyCeiling(angleRate, lever), dt.Raw) + angular + (angleRate == 0 ? 0 : 8 * ((lever + S - 1) / S)) + 8;
            long sphereMargin = BowlRadius - (Half + Radius + 16) - LengthCeiling(local - new GrainVector(0, BowlRadius, 0));
            // Above the open lip is safe only when the whole sphere remains above it throughout the interval.
            bool above = local.YRaw - Half - Radius - 16 - wallMove > BowlDepth;
            if (!above && sphereMargin <= wallMove && wallMove > Radius / 2 - 4) return false;
            localWallAllowance[i * 2 + 1] = above ? local.YRaw - Half - Radius - 16 - wallMove - BowlDepth
                : sphereMargin > wallMove ? sphereMargin + Radius - wallMove - 128 : Radius - InternalDepth - 128 - wallMove;
        }
        for (int at = localPairStarts[group]; at < localPairStarts[group] + localPairCounts[group]; at++)
        {
            int p = localPairs[at]; var (a, b) = pairs[p];
            long movement = MultiplyCeiling(Manhattan(candidateVelocity[b] - candidateVelocity[a]), dt.Raw)
                + localAngularMovement[a] + localAngularMovement[b] + 8;
            long margin = LocalRemainingMargin(p, a, b);
            if (margin > movement) { localPairAllowance[p] = margin + 2 * Radius + Radius / 2 - movement - 128; continue; }
            var delta = candidatePosition[b] - candidatePosition[a];
            long reach = 2 * Radius + 16;
            long boxMargin = Math.Max(Math.Abs(delta.XRaw) - Math.Abs(halfAxes[a].XRaw) - Math.Abs(halfAxes[b].XRaw) - reach,
                Math.Max(Math.Abs(delta.YRaw) - Math.Abs(halfAxes[a].YRaw) - Math.Abs(halfAxes[b].YRaw) - reach,
                    Math.Abs(delta.ZRaw) - Math.Abs(halfAxes[a].ZRaw) - Math.Abs(halfAxes[b].ZRaw) - reach));
            if (boxMargin > movement) { localPairAllowance[p] = boxMargin + reach - movement - 128; continue; }
            if (movement > Radius / 2 - 4) return false;
            localPairAllowance[p] = 2 * Radius - InternalDepth - 128 - movement;
        }
        return true;
    }

    private bool LocalRepairMotionFits(int group)
    {
        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
        {
            int i = localBodies[at];
            if (localPoseMovement[i] > localWallAllowance[i * 2] || localPoseMovement[i] > localWallAllowance[i * 2 + 1]) return false;
        }
        for (int at = localPairStarts[group]; at < localPairStarts[group] + localPairCounts[group]; at++)
        {
            int p = localPairs[at]; var (a, b) = pairs[p];
            if (localPoseMovement[a] + localPoseMovement[b] > localPairAllowance[p]) return false;
        }
        return true;
    }

    private void PrepareLocalContacts(int group, GrainBowlPose pose, ref int tests, bool force = false)
    {
        for (int at = 0; at < activePersistentCount; at++) activePersistentFlags[activePersistent[at]] = false;
        activePersistentCount = 0;
        // The post-Impulse relative movement bound is strictly below Radius/2.
        // Only this predictive neighborhood needs rows; the larger swept set remains for coverage.
        long reach = 2 * Radius + Radius / 2;
        for (int at = localPairStarts[group]; at < localPairStarts[group] + localPairCounts[group]; at++)
        {
            int p = localPairs[at]; var (a, b) = pairs[p]; var delta = candidatePosition[b] - candidatePosition[a];
            if (Math.Abs(delta.XRaw) > Math.Abs(halfAxes[a].XRaw) + Math.Abs(halfAxes[b].XRaw) + reach + 4
                || Math.Abs(delta.YRaw) > Math.Abs(halfAxes[a].YRaw) + Math.Abs(halfAxes[b].YRaw) + reach + 4
                || Math.Abs(delta.ZRaw) > Math.Abs(halfAxes[a].ZRaw) + Math.Abs(halfAxes[b].ZRaw) + reach + 4) continue;
            int first = localPairFirst[p], second = localPairSecond[p];
            if (!force && first >= 0 && persistentEnabled[first] && PersistentPairValid(first)
                && (second < 0 || persistentEnabled[second] && PersistentPairValid(second)))
            { ActivatePersistent(first); if (second >= 0) ActivatePersistent(second); reusedManifolds++; continue; }
            if (!force && SeparatedCertificateValid(p, a, b)) continue;
            manifoldRefreshes++;
            if (TryParallelPairWitnesses(a, b, reach, ref tests, out var pa0, out var pb0, out var pa1, out var pb1))
            { AppendPersistentPair(a, b, 0, pa0, pb0); AppendPersistentPair(a, b, 1, pa1, pb1); }
            else
            {
                if (second >= 0) persistentEnabled[second] = false;
                tests++; ClosestGrain(candidatePosition[a], candidateAxis[a], candidatePosition[b], candidateAxis[b], out var pa, out var pb);
                if (Squared(pb - pa) <= (ulong)(reach * reach)) AppendPersistentPair(a, b, 0, pa, pb);
                else CertifySeparatedPair(p, a, b, pb - pa, reach);
            }
            localPairFirst[p] = FindPersistent(a, b, 0); localPairSecond[p] = FindPersistent(a, b, 1);
        }
        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
        {
            int i = localBodies[at];
            for (int end = 0; end < (CollisionShape == RiceCollisionShape.Sphere ? 1 : 2); end++)
            {
                long parameter = end == 0 ? -Half : Half;
                var point = candidatePosition[i] + candidateAxis[i] * F(parameter); var local = pose.InverseRotate(point - pose.Position);
                var radial = local - new GrainVector(0, BowlRadius, 0); long length = radial.LengthRaw();
                if (local.YRaw <= BowlDepth && length > 4 && length <= BowlRadius + 3 * Radius && BowlRadius - Radius - length <= S / 10)
                {
                    int index = StorePersistent(new() { A = i, B = -1, Feature = end, ParameterA = parameter,
                        Normal = Normalize(pose.Rotate(radial)), AxisA = candidateAxis[i], AxisB = GrainVector.UnitZ,
                        PositionA = candidatePosition[i], PositionB = pose.Position });
                    localWallSlots[i * 4 + end] = index; ActivatePersistent(index);
                }
                if (point.YRaw - Radius + 4 * S <= S / 10)
                {
                    int index = localWallSlots[i * 4 + end + 2];
                    if (index < 0) index = StorePersistent(new() { A = i, B = -1, Feature = end + 2, ParameterA = parameter,
                        Normal = -GrainVector.UnitY, AxisA = candidateAxis[i], AxisB = GrainVector.UnitZ, PositionA = candidatePosition[i] });
                    localWallSlots[i * 4 + end + 2] = index; ActivatePersistent(index);
                }
            }
        }
        bool same = localOrderedCount == activePersistentCount;
        for (int at = 0; same && at < localOrderedCount; at++) same = activePersistentFlags[localOrdered[at]];
        if (same) localOrdered.AsSpan(0, localOrderedCount).CopyTo(activePersistent);
        else
        {
            Array.Sort(activePersistent, 0, activePersistentCount, persistentActiveComparer);
            activePersistent.AsSpan(0, activePersistentCount).CopyTo(localOrdered); localOrderedCount = activePersistentCount;
            PrepareContactJobPhases();
        }
    }

    private (long Pair, long Bowl) LocalResidual(int group, GrainBowlPose pose, ref int tests)
    {
        long pair = 0, wall = 0;
        for (int at = localPairStarts[group]; at < localPairStarts[group] + localPairCounts[group]; at++)
        {
            int p = localPairs[at]; var (a, b) = pairs[p]; var delta = candidatePosition[b] - candidatePosition[a];
            if (Math.Abs(delta.XRaw) > Math.Abs(halfAxes[a].XRaw) + Math.Abs(halfAxes[b].XRaw) + 2 * Radius + 4
                || Math.Abs(delta.YRaw) > Math.Abs(halfAxes[a].YRaw) + Math.Abs(halfAxes[b].YRaw) + 2 * Radius + 4
                || Math.Abs(delta.ZRaw) > Math.Abs(halfAxes[a].ZRaw) + Math.Abs(halfAxes[b].ZRaw) + 2 * Radius + 4) continue;
            if (SeparatedCertificateValid(p, a, b)) continue;
            int index = localPairFirst[p];
            if (index >= 0)
            {
                var n = workingPersistentContacts[index].Normal;
                long extent = MultiplyCeiling(Half, Math.Abs(GrainVector.Dot(candidateAxis[a], n).Raw) + Math.Abs(GrainVector.Dot(candidateAxis[b], n).Raw));
                long projection = GrainVector.Dot(delta, n).Raw - extent - 64;
                if (projection > 0)
                {
                    long lowerDistance = (long)((Int128)projection * S / LengthCeiling(n));
                    long depthUpper = 2 * Radius - lowerDistance;
                    if (depthUpper <= InternalDepth) { pair = Math.Max(pair, depthUpper); continue; }
                }
            }
            tests++; ClosestGrain(candidatePosition[a], candidateAxis[a], candidatePosition[b], candidateAxis[b], out var pa, out var pb);
            pair = Math.Max(pair, 2 * Radius - (pb - pa).LengthRaw());
        }
        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
        {
            int i = localBodies[at]; var local = pose.InverseRotate(candidatePosition[i] - pose.Position); var direction = pose.InverseRotate(halfAxes[i]);
            wall = Math.Max(wall, Math.Max(InsideDepth(local + direction), InsideDepth(local - direction)));
            wall = Math.Max(wall, -4 * S - (candidatePosition[i].YRaw - Math.Abs(halfAxes[i].YRaw) - Radius));
        }
        return (pair, wall);
    }

    private void FinishLocalRows(GrainScalar dt)
    {
        for (int at = 0; at < activePersistentCount; at++)
        {
            int i = activePersistent[at]; ref var c = ref workingPersistentContacts[i];
            var direction = normalVelocity[i].Axis.Direction;
            bool prepared = localRowEpochs[i] == localRowEpoch && normalVelocity[i].A == c.A && normalVelocity[i].B == c.B;
            prepared &= Math.Abs(localPreparedParameterA[i] - c.ParameterA) <= S / 25 && Math.Abs(localPreparedParameterB[i] - c.ParameterB) <= S / 25;
            c.NormalImpulse = prepared && GrainVector.Dot(direction, c.Normal).Raw > 19 * S / 20 ? normalVelocity[i].Axis.Impulse.Raw : 0;
            if (prepared && direction == c.Normal)
            {
                ClampPersistentFriction(i);
                c.TangentImpulse0 = tangentVelocity0[i].Impulse.Raw; c.TangentImpulse1 = tangentVelocity1[i].Impulse.Raw;
            }
            else c.TangentImpulse0 = c.TangentImpulse1 = 0;
            c.PreviousStep = dt.Raw;
        }
        workingPersistentStepRaw = dt.Raw;
    }

    private void PrepareLocalRows(GrainBowlPose pose, GrainScalar dt, bool warm = true)
    {
        for (int at = 0; at < activePersistentCount; at++)
        {
            int i = activePersistent[at]; ref var c = ref workingPersistentContacts[i]; ref var row = ref normalVelocity[i];
            var oldNormal = row.Axis.Impulse; var old0 = tangentVelocity0[i].Impulse; var old1 = tangentVelocity1[i].Impulse;
            long gap = PersistentGap(ref c, pose, out var armA, out var armB, out var wall); persistentGaps[i] = gap;
            ref var plane = ref contactPlanes[i];
            bool same = plane.A == c.A && plane.B == c.B && plane.Normal == c.Normal && plane.ArmA == armA && plane.ArmB == armB
                && localNumericAxisA[i] == candidateAxis[c.A] && (c.B < 0 || localNumericAxisB[i] == candidateAxis[c.B]);
            if (!same)
            {
                plane = new() { A = c.A, B = c.B, ArmA = armA, ArmB = armB, Normal = c.Normal };
                row = new() { A = c.A, B = c.B, Axis = new() { Direction = c.Normal,
                    JacobianA = GrainVector.Cross(armA, c.Normal), JacobianB = GrainVector.Cross(armB, c.Normal) } };
                if (CollisionShape == RiceCollisionShape.Sphere) row.Axis.JacobianA = row.Axis.JacobianB = default;
                localNumericAxisA[i] = candidateAxis[c.A]; localNumericAxisB[i] = c.B >= 0 ? candidateAxis[c.B] : default;
                tangentVelocity0[i] = tangentVelocity1[i] = default; frictionPrepared[i] = false;
            }
            row.WallVelocity = wall;
            var ratio = c.PreviousStep == 0 ? GrainScalar.Zero : dt / F(c.PreviousStep);
            row.Axis.Impulse = warm ? F(Math.Clamp((F(c.NormalImpulse) * ratio).Raw, 0, 512 * S)) : oldNormal;
            tangentVelocity0[i].Impulse = warm ? gap <= PositionSlop ? F(c.TangentImpulse0) * ratio : GrainScalar.Zero : old0;
            tangentVelocity1[i].Impulse = warm ? gap <= PositionSlop ? F(c.TangentImpulse1) * ratio : GrainScalar.Zero : old1;
            if (!warm) continue;
            ClampPersistentFriction(i);
            if (row.Axis.Impulse.Raw != 0) { EnsureNormalPrepared(i); ApplyPrepared(c.A, c.B, ref row.Axis, row.Axis.Impulse); warmStartedContacts++; }
            if (tangentVelocity0[i].Impulse.Raw != 0 || tangentVelocity1[i].Impulse.Raw != 0) EnsurePersistentFriction(i);
            if (tangentVelocity0[i].Impulse.Raw != 0) ApplyPrepared(c.A, c.B, ref tangentVelocity0[i], tangentVelocity0[i].Impulse);
            if (tangentVelocity1[i].Impulse.Raw != 0) ApplyPrepared(c.A, c.B, ref tangentVelocity1[i], tangentVelocity1[i].Impulse);
        }
    }
    private void PublishLocalContacts()
    {
        for (int i = 0; i < workingPersistentContactCount; i++) if (localPublished[i]) ValidateSnapshotContact(workingPersistentContacts[i], Count, true, CollisionShape);
        int count = 0;
        for (int i = 0; i < workingPersistentContactCount; i++) if (localPublished[i]) persistentContacts[count++] = workingPersistentContacts[i];
        Array.Sort(persistentContacts, 0, count, PersistentComparer);
        persistentContactCount = count; persistentStepRaw = count == 0 ? 0 : workingPersistentStepRaw;
    }

    private void StepLocal(bool toss, JobScheduler? scheduler)
    {
        if (stepping) throw new RigidBodyException("RICE_REENTRANT");
        stepping = true;
        try
        {
            long total = ProfileStamp(); InitializeLocalStorage();
            profilingIntegration = profilingPreparation = profilingVelocity = profilingPosition = profilingGeometry = 0;
            if (Tick > long.MaxValue / S - 64) throw new RigidBodyException("RICE_CLOCK");
            long proposedToss = toss && (tossStart < 0 || Tick - tossStart >= 32) ? Tick : tossStart;
            for (int i = 0; i < Count; i++)
            {
                localSweeps[i] = new() { Minimum = position[i], Maximum = position[i] };
                localSweeps[i].Include(position[i] + (velocity[i] + new GrainVector(0, -981 * S, 0) * F(S / 64)) * F(S / 64), S / 20);
                localShapeExtent[i] = LocalShapeExtent(axis[i], LocalAngularMovement(momentum[i], axis[i], S / 64));
            }
            localBodyIntegrations = contactJobBatchCount = velocitySolveCount = 0;
            for (int restart = 0; ; restart++)
            {
                if (restart == 16) throw new RigidBodyException("RICE_PREDICTION_RESTART_LIMIT");
                position.CopyTo(candidatePosition, 0); axis.CopyTo(candidateAxis, 0); velocity.CopyTo(candidateVelocity, 0); momentum.CopyTo(candidateMomentum, 0);
                for (int i = 0; i < Count; i++) halfAxes[i] = candidateAxis[i] * F(Half);
                long stamp = ProfileStamp(); BeginPersistentContacts(); activePersistentCount = 0; Array.Clear(localPublished);
                localOrderedCount = -1; BuildLocalGroups(); profilingPreparation += ProfileElapsed(stamp);
                int tests = 0, maximumPairs = pairCount, segments = 0, retries = 0, checks = 0, repairs = 0, phases = 0;
                bool restartTick = false; GrainBowlPose pose = acceptedBowl;
                for (int group = 0; group < localGroupCount && !restartTick; group++)
                {
                    int clock = 0; localOrderedCount = -1;
                    while (clock < S && !restartTick)
                    {
                        int width = 1 << BitOperations.Log2((uint)(S - clock));
                        var startPose = PoseAt(Tick * S + clock, proposedToss);
                        while (width > LocalMinimumWidth && !LocalMotionFits(group, F(width / 64), startPose, Tick * S + clock, proposedToss)) width /= 2;
                        for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
                        {
                            int i = localBodies[at]; segmentVelocity[i] = candidateVelocity[i]; segmentMomentum[i] = candidateMomentum[i];
                            previousPosition[i] = candidatePosition[i]; previousAxis[i] = candidateAxis[i];
                        }
                        while (true)
                        {
                            long rejectedPair = 0, rejectedBowl = 0; bool repairMotion = true;
                            var dt = F(width / 64); pose = PoseAt(Tick * S + clock + width, proposedToss);
                            var middle = PoseAt(Tick * S + clock + width / 2, proposedToss);
                            var moving = startPose with { LinearVelocity = (pose.Position - startPose.Position) / dt, AngularVelocity = middle.AngularVelocity };
                            stamp = ProfileStamp();
                            if (localRowEpoch == int.MaxValue) { Array.Clear(localRowEpochs); localRowEpoch = 0; }
                            localRowEpoch++;
                            for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
                            {
                                int i = localBodies[at]; localPoseMovement[i] = 0;
                                localPoseSweeps[i] = new() { Minimum = candidatePosition[i], Maximum = candidatePosition[i] };
                                localPoseExtent[i] = LocalShapeExtent(candidateAxis[i], 16);
                                candidateVelocity[i] += new GrainVector(0, -981 * S, 0) * dt; solverOmega[i] = Response(candidateMomentum[i], candidateAxis[i]);
                            }
                            profilingIntegration += ProfileElapsed(stamp); stamp = ProfileStamp();
                            PrepareLocalContacts(group, moving, ref tests); PrepareLocalRows(moving, dt); InvalidateContactJobMatrices();
                            for (int at = 0; at < activePersistentCount; at++)
                            {
                                int i = activePersistent[at]; localRowEpochs[i] = localRowEpoch;
                                localPreparedParameterA[i] = workingPersistentContacts[i].ParameterA; localPreparedParameterB[i] = workingPersistentContacts[i].ParameterB;
                            }
                            phases = Math.Max(phases, contactJobPhaseCount); profilingPreparation += ProfileElapsed(stamp); stamp = ProfileStamp();
                            velocitySolveCount += SolveContactJobNormals(dt, true, scheduler); velocitySolveCount += SolveContactJobNormals(dt, true, scheduler);
                            SolveContactJobFriction(scheduler);
                            profilingVelocity += ProfileElapsed(stamp);
                            bool motion = LocalMotionFits(group, dt, moving, Tick * S + clock, proposedToss);
                            if (motion)
                            {
                                if (!LocalEnvelopeFits(group, clock, dt, false)) { restartTick = true; break; }
                                if (localTopologyChanged) { RestoreLocalSegment(group); retries++; continue; }
                                for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
                                {
                                    int i = localBodies[at]; localPoseExtent[i] = MaximumComponents(localPoseExtent[i], LocalShapeExtent(candidateAxis[i], localAngularMovement[i]));
                                }
                                stamp = ProfileStamp();
                                for (int at = localGroupStarts[group]; at < localGroupStarts[group] + localGroupSizes[group]; at++)
                                {
                                    int i = localBodies[at]; candidatePosition[i] += candidateVelocity[i] * dt;
                                    if (CollisionShape != RiceCollisionShape.Sphere)
                                        candidateAxis[i] = Normalize(candidateAxis[i] + GrainVector.Cross(Response(candidateMomentum[i], candidateAxis[i]), candidateAxis[i]) * dt);
                                    halfAxes[i] = candidateAxis[i] * F(Half); solverOmega[i] = Response(candidateMomentum[i], candidateAxis[i]); localBodyIntegrations++;
                                }
                                profilingIntegration += ProfileElapsed(stamp); stamp = ProfileStamp();
                                PrepareLocalRows(pose, dt, false); InvalidateContactJobMatrices();
                                velocitySolveCount += SolveContactJobNormals(dt, false, scheduler); SolveContactJobFriction(scheduler);
                                profilingVelocity += ProfileElapsed(stamp); stamp = ProfileStamp();
                                var residual = LocalResidual(group, pose, ref tests); checks++; profilingGeometry += ProfileElapsed(stamp);
                                for (int pass = 0; (residual.Pair > InternalDepth || residual.Bowl > InternalDepth) && pass < 4; pass++)
                                {
                                    stamp = ProfileStamp(); PrepareLocalContacts(group, pose, ref tests, true); profilingPreparation += ProfileElapsed(stamp); stamp = ProfileStamp();
                                    ProjectLocalContacts(pose); repairs++; profilingPosition += ProfileElapsed(stamp); stamp = ProfileStamp();
                                    residual = LocalResidual(group, pose, ref tests); checks++; profilingGeometry += ProfileElapsed(stamp);
                                }
                                rejectedPair = residual.Pair; rejectedBowl = residual.Bowl; repairMotion = LocalRepairMotionFits(group);
                                if (residual.Pair <= InternalDepth && residual.Bowl <= InternalDepth && repairMotion)
                                {
                                    if (!LocalEnvelopeFits(group, clock + width, dt, true)) { restartTick = true; break; }
                                    if (localTopologyChanged) { RestoreLocalSegment(group); retries++; continue; }
                                    FinishLocalRows(dt); clock += width; segments++; break;
                                }
                            }
                            if (width == LocalMinimumWidth)
                            {
                                var error = new RigidBodyException(!motion ? "RICE_SWEEP_SPEED" : !repairMotion ? "RICE_LOCAL_REPAIR_MOVEMENT" : "RICE_LOCAL_CONTACT_RESIDUAL");
                                error.Data["PairRaw"] = rejectedPair; error.Data["BowlRaw"] = rejectedBowl; error.Data["ClockRaw"] = clock;
                                throw error;
                            }
                            RestoreLocalSegment(group);
                            width /= 2; retries++;
                            PrepareLocalContacts(group, startPose, ref tests, true);
                        }
                    }
                    if (!restartTick) for (int at = 0; at < activePersistentCount; at++) localPublished[activePersistent[at]] = true;
                }
                if (restartTick) continue;
                // An independent fresh static broadphase checks all groups together at the common Tick end.
                stamp = ProfileStamp(); maximumPairs = Math.Max(maximumPairs, pairCount); BuildPairs(candidatePosition); var final = ContactResidual(pose, ref maximumPairs, ref tests); checks++;
                profilingGeometry += ProfileElapsed(stamp);
                if (final.Pair > InternalDepth || final.Bowl > InternalDepth) throw ResidualException(final.Pair, final.Bowl, repairs);
                int airborne = 0, escaped = 0;
                for (int i = 0; i < Count; i++)
                {
                    Bound(candidatePosition[i], 64 * S, "RICE_POSITION"); Bound(candidateVelocity[i], 400 * S, "RICE_SPEED");
                    Bound(Response(candidateMomentum[i], candidateAxis[i]), 512 * S, "RICE_ANGULAR_SPEED");
                    if (Math.Abs(GrainVector.Dot(candidateAxis[i], candidateAxis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                    var local = pose.InverseRotate(candidatePosition[i] - pose.Position); var direction = pose.InverseRotate(halfAxes[i]);
                    long depth = Math.Max(InsideDepth(local + direction), InsideDepth(local - direction));
                    if (local.YRaw > BowlDepth || candidateVelocity[i].YRaw > 5 * S && depth == 0) airborne++;
                    if (local.YRaw < BowlDepth && (local - new GrainVector(0, BowlRadius, 0)).LengthRaw() > BowlRadius + Radius) escaped++;
                }
                PublishLocalContacts(); candidatePosition.CopyTo(position, 0); candidateAxis.CopyTo(axis, 0); candidateVelocity.CopyTo(velocity, 0); candidateMomentum.CopyTo(momentum, 0);
                tossStart = proposedToss; Tick = checked(Tick + 1); acceptedBowl = PoseAt(Tick * S, proposedToss);
                LastStatistics = new(segments, persistentContactCount, maximumPairs, final.Pair << 16, final.Bowl << 16, escaped, airborne, 0, 0,
                    tests, velocitySolveCount, checks, 0, retries)
                { ManifoldRefreshes = manifoldRefreshes, WarmStartedContacts = warmStartedContacts, ReusedManifolds = reusedManifolds,
                    PersistentContacts = persistentContactCount, LocalGroups = localGroupCount, BodyIntegrations = localBodyIntegrations,
                    PredictionRestarts = restart, JobPhases = phases, JobBatches = contactJobBatchCount, PositionRepairs = repairs };
                LastTimings = new(System.Diagnostics.Stopwatch.Frequency, profilingIntegration, profilingPreparation, profilingVelocity,
                    profilingPosition, profilingGeometry, ProfileElapsed(total));
                break;
            }
        }
        finally { stepping = false; }
    }
}
