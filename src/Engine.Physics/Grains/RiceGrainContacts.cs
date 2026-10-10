using System.Diagnostics;

namespace Engine.Physics.Grains;

internal struct GrainContactPlane
{
    internal int A, B, VelocityIndex;
    internal GrainVector Normal, ArmA, ArmB, WallVelocity;
    internal long Support, Slop;
    internal bool VelocityPrepared;
}

public sealed partial class RiceGrainWorld
{
    // A quarter of the unchanged final 0.25 mm cap. Avoid propagating one-LSB
    // position corrections through an otherwise converged pile.
    private const long PositionSlop = MaximumDepth / 4;
    private const long InternalDepth = MaximumDepth - 8;

    public void Step(bool toss = false)
    {
        if (SolverMode == RiceSolverMode.Legacy) { StepLegacy(toss); return; }
        if (SolverMode == RiceSolverMode.SphereCcd) { StepSphereCcd(toss); return; }
        if (SolverMode is RiceSolverMode.PersistentContacts or RiceSolverMode.SphereContacts) { StepPersistent(toss); return; }
        if (SolverMode == RiceSolverMode.LocalContacts) { StepLocal(toss, null); return; }
        StepContacts(toss);
    }

    private void StepContacts(bool toss)
    {
        if (stepping) throw new RigidBodyException("RICE_REENTRANT");
        stepping = true;
        try
        {
            long profileTotal = ProfileStamp();
            profilingIntegration = profilingPreparation = profilingVelocity = profilingPosition = profilingGeometry = 0;
            if (Tick > long.MaxValue / S - 64) throw new RigidBodyException("RICE_CLOCK");
            long proposedToss = toss && (tossStart < 0 || Tick - tossStart >= 32) ? Tick : tossStart;
            // Retain the incoming-motion refusal before private integration.
            _ = SelectSubsteps(proposedToss);
            int substeps = 0, clock = 0, segmentRetries = 0;
            position.CopyTo(candidatePosition, 0); axis.CopyTo(candidateAxis, 0);
            velocity.CopyTo(candidateVelocity, 0); momentum.CopyTo(candidateMomentum, 0);
            contactCount = 0; velocitySolveCount = 0;
            int maximumPairs = 0, maximumIterations = 0, refinements = 0, geometryChecks = 0, tests = 0;
            GrainBowlPose pose = acceptedBowl;
            GrainScalar dt = default;
            long profile = ProfileStamp(); BuildPairs(candidatePosition); profilingPreparation += ProfileElapsed(profile);
            for (int part = 0; clock < S; part++)
            {
                int width = SuggestedSegmentWidth(clock, proposedToss);
                candidateVelocity.CopyTo(segmentVelocity, 0); candidateMomentum.CopyTo(segmentMomentum, 0);
                candidatePosition.CopyTo(previousPosition, 0); candidateAxis.CopyTo(previousAxis, 0);
                GrainBowlPose startPose;
                while (true)
                {
                    profile = ProfileStamp();
                    dt = F(width / 64);
                    startPose = PoseAt(Tick * S + clock, proposedToss);
                    pose = PoseAt(Tick * S + clock + width, proposedToss);
                    var middle = PoseAt(Tick * S + clock + width / 2, proposedToss);
                    pose = pose with { LinearVelocity = (pose.Position - startPose.Position) / dt, AngularVelocity = middle.AngularVelocity };
                    for (int i = 0; i < Count; i++)
                    {
                        candidateVelocity[i] += new GrainVector(0, -981 * S, 0) * dt;
                        halfAxes[i] = candidateAxis[i] * F(Half);
                        solverOmega[i] = Response(candidateMomentum[i], candidateAxis[i]);
                    }
                    profilingIntegration += ProfileElapsed(profile);
                    profile = ProfileStamp();
                    bool refresh = part == 0 || PairMarginExhausted() || !PreparedGeometryUnchanged();
                    if (refresh)
                    {
                        BuildPairs(candidatePosition); maximumPairs = Math.Max(maximumPairs, pairCount);
                        PreparePlanes(ref tests, true, dt);
                    }
                    else
                    {
                        for (int c = 0; c < planeCount; c++)
                        {
                            ref var row = ref contactPlanes[c];
                            // Impulses accumulate within one velocity solve, not
                            // across elapsed physical microsteps without reapplying.
                            ResetVelocityImpulses(row.VelocityIndex);
                            if (row.VelocityPrepared) UpdateTarget(ref row, dt);
                            else PrepareVelocity(ref row, dt);
                        }
                    }
                    PrepareBowlPlanes(startPose with { LinearVelocity = pose.LinearVelocity, AngularVelocity = pose.AngularVelocity }, dt);
                    profilingPreparation += ProfileElapsed(profile); profile = ProfileStamp();
                    const int normalPasses = 4;
                    for (int pass = 0; pass < normalPasses; pass++)
                    {
                        SolveBowlVelocity(pass == normalPasses - 1);
                        SolvePairVelocity(pass == normalPasses - 1);
                    }
                    profilingVelocity += ProfileElapsed(profile);
                    if (SegmentMotionFits(dt, pose, Tick * S + clock, proposedToss)) break;
                    if (width == S / 32) throw new RigidBodyException("RICE_SWEEP_SPEED");
                    segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                    width /= 2; segmentRetries++;
                }
                profile = ProfileStamp();
                for (int i = 0; i < Count; i++)
                {
                    candidatePosition[i] += candidateVelocity[i] * dt;
                    candidateAxis[i] = Normalize(candidateAxis[i] + GrainVector.Cross(Response(candidateMomentum[i], candidateAxis[i]), candidateAxis[i]) * dt);
                    halfAxes[i] = candidateAxis[i] * F(Half);
                }
                profilingIntegration += ProfileElapsed(profile); profile = ProfileStamp();
                for (int i = 0; i < Count; i++) SolveBowl(i, startPose, pose, false);
                profilingPosition += ProfileElapsed(profile);
                clock += width; substeps++;
                profile = ProfileStamp(); EnsurePairs(ref maximumPairs); PreparePairKernels(); profilingPreparation += ProfileElapsed(profile);
                Array.Fill(positionDirty, true);
                int target = 2;
                for (int iteration = 0; ; iteration++)
                {
                    profile = ProfileStamp();
                    if (PairMarginExhausted()) { BuildPairs(candidatePosition); maximumPairs = Math.Max(maximumPairs, pairCount); PreparePairKernels(); Array.Fill(positionDirty, true); }
                    if (pairKernelRevision != pairRevision) PreparePairKernels();
                    profilingPreparation += ProfileElapsed(profile); profile = ProfileStamp();
                    Array.Clear(nextPositionDirty);
                    for (int c = 0; c < pairCount; c++)
                    {
                        var (a, b) = pairs[c];
                        if (!positionDirty[a] && !positionDirty[b] && !nextPositionDirty[a] && !nextPositionDirty[b]) continue;
                        if (PositionPairSeparated(a, b)) continue;
                        tests++;
                        if (!ProjectPair(c, a, b)) continue;
                        nextPositionDirty[a] = nextPositionDirty[b] = true; contactCount++;
                    }
                    for (int i = 0; i < Count; i++)
                    {
                        if (!positionDirty[i] && !nextPositionDirty[i]) continue;
                        var before = candidatePosition[i]; SolveBowl(i, startPose, pose, false);
                        if (before != candidatePosition[i]) nextPositionDirty[i] = true;
                    }
                    (positionDirty, nextPositionDirty) = (nextPositionDirty, positionDirty);
                    profilingPosition += ProfileElapsed(profile);
                    if (iteration + 1 < target) continue;
                    if (clock < S) { maximumIterations = Math.Max(maximumIterations, iteration + 1); break; }
                    maximumIterations = Math.Max(maximumIterations, iteration + 1);
                    profile = ProfileStamp(); var residual = ContactResidual(pose, ref maximumPairs, ref tests); geometryChecks++;
                    profilingGeometry += ProfileElapsed(profile);
                    if (residual.Pair <= InternalDepth && residual.Bowl <= InternalDepth) break;
                    if (target == 128) throw ResidualException(residual.Pair, residual.Bowl, iteration + 1);
                    refinements++; target *= 2;
                    Array.Fill(positionDirty, true);
                }
            }
            profile = ProfileStamp(); var final = ContactResidual(pose, ref maximumPairs, ref tests); geometryChecks++;
            profilingGeometry += ProfileElapsed(profile);
            if (final.Pair > InternalDepth || final.Bowl > InternalDepth) throw ResidualException(final.Pair, final.Bowl, maximumIterations);
            int escaped = 0, airborne = 0;
            for (int i = 0; i < Count; i++)
            {
                Bound(candidatePosition[i], 64 * S, "RICE_POSITION"); Bound(candidateVelocity[i], 400 * S, "RICE_SPEED");
                Bound(Response(candidateMomentum[i], candidateAxis[i]), 512 * S, "RICE_ANGULAR_SPEED");
                if (Math.Abs(GrainVector.Dot(candidateAxis[i], candidateAxis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                var local = pose.InverseRotate(candidatePosition[i] - pose.Position);
                var direction = pose.InverseRotate(candidateAxis[i]) * F(Half);
                long depth = Math.Max(InsideDepth(local + direction), InsideDepth(local - direction));
                if (local.YRaw > BowlDepth || candidateVelocity[i].YRaw > 5 * S && depth == 0) airborne++;
                if (local.YRaw < BowlDepth && (local - new GrainVector(0, BowlRadius, 0)).LengthRaw() > BowlRadius + Radius) escaped++;
            }
            candidatePosition.CopyTo(position, 0); candidateAxis.CopyTo(axis, 0);
            candidateVelocity.CopyTo(velocity, 0); candidateMomentum.CopyTo(momentum, 0);
            tossStart = proposedToss; Tick = checked(Tick + 1); acceptedBowl = PoseAt(Tick * S, proposedToss);
            LastStatistics = new(substeps, contactCount, maximumPairs, final.Pair << 16, final.Bowl << 16,
                escaped, airborne, maximumIterations, 0, tests, velocitySolveCount, geometryChecks, refinements, segmentRetries);
            LastTimings = new(Stopwatch.Frequency, profilingIntegration, profilingPreparation, profilingVelocity,
                profilingPosition, profilingGeometry, ProfileElapsed(profileTotal));
        }
        finally { stepping = false; }
    }

    private RigidBodyException ResidualException(long pair, long bowl, int iterations)
    {
        var error = new RigidBodyException("RICE_CONTACT_RESIDUAL");
        if (CollectTimings)
        {
            error.Data["PairRaw"] = pair; error.Data["BowlRaw"] = bowl; error.Data["Iterations"] = iterations;
            error.Data["Preparation"] = profilingPreparation; error.Data["Velocity"] = profilingVelocity;
            error.Data["Position"] = profilingPosition; error.Data["Geometry"] = profilingGeometry;
        }
        return error;
    }

    private void EnsurePairs(ref int maximumPairs)
    {
        // CCD candidates cover the complete pending interval, including pairs
        // absent from the static grid. Do not overwrite them before integration.
        if (!sphereSweptPairs && PairMarginExhausted()) BuildPairs(candidatePosition);
        maximumPairs = Math.Max(maximumPairs, pairCount);
    }

    private void PreparePlanes(ref int tests, bool velocityRows = false, GrainScalar dt = default)
    {
        candidateAxis.CopyTo(preparedAxes, 0);
        candidatePosition.CopyTo(preparedPositions, 0);
        PreparePairKernels();
        planeCount = 0; const long skin = S / 10;
        long reach = 2 * Radius + skin;
        for (int p = 0; p < pairCount; p++)
        {
            var (a, b) = pairs[p]; var delta = candidatePosition[b] - candidatePosition[a];
            if (Math.Abs(delta.XRaw) > Math.Abs(halfAxes[a].XRaw) + Math.Abs(halfAxes[b].XRaw) + reach + 4
                || Math.Abs(delta.YRaw) > Math.Abs(halfAxes[a].YRaw) + Math.Abs(halfAxes[b].YRaw) + reach + 4
                || Math.Abs(delta.ZRaw) > Math.Abs(halfAxes[a].ZRaw) + Math.Abs(halfAxes[b].ZRaw) + reach + 4) continue;
            if (velocityRows && TryParallelPairWitnesses(a, b, reach, ref tests, out var pa0, out var pb0, out var pa1, out var pb1))
            {
                AppendPairVelocityPlane(a, b, pa0, pb0, true, dt);
                AppendPairVelocityPlane(a, b, pa1, pb1, true, dt);
                continue;
            }
            tests++; ClosestPrepared(p, a, b, out var pa, out var pb);
            delta = pb - pa; if (Squared(delta) > (ulong)(reach * reach)) continue;
            AppendPairVelocityPlane(a, b, pa, pb, velocityRows, dt);
        }
        if (velocityRows) PreparePairVelocityBlocks();
    }

    private static ulong Squared(GrainVector v) => checked(checked((ulong)checked(v.XRaw * v.XRaw) + (ulong)checked(v.YRaw * v.YRaw)) + (ulong)checked(v.ZRaw * v.ZRaw));

    private (long Pair, long Bowl) ContactResidual(GrainBowlPose pose, ref int maximumPairs, ref int tests)
    {
        EnsurePairs(ref maximumPairs);
        ulong minimum = (ulong)(4 * Radius * Radius), maximumWall = 0;
        long maximumFloor = 0;
        for (int p = 0; p < pairCount; p++)
        {
            var (a, b) = pairs[p]; var delta = candidatePosition[b] - candidatePosition[a];
            long x = Math.Max(0, Math.Abs(delta.XRaw) - Math.Abs(halfAxes[a].XRaw) - Math.Abs(halfAxes[b].XRaw) - 4);
            long y = Math.Max(0, Math.Abs(delta.YRaw) - Math.Abs(halfAxes[a].YRaw) - Math.Abs(halfAxes[b].YRaw) - 4);
            long z = Math.Max(0, Math.Abs(delta.ZRaw) - Math.Abs(halfAxes[a].ZRaw) - Math.Abs(halfAxes[b].ZRaw) - 4);
            if (Squared(new(x, y, z)) >= minimum) continue;
            tests++; ClosestGrain(candidatePosition[a], candidateAxis[a], candidatePosition[b], candidateAxis[b], out var pa, out var pb);
            minimum = Math.Min(minimum, Squared(pb - pa));
        }
        for (int i = 0; i < Count; i++)
        {
            for (int end = -1; end <= 1; end += 2)
            {
                var point = pose.InverseRotate(candidatePosition[i] + halfAxes[i] * F(end * S) - pose.Position);
                if (point.YRaw > BowlDepth) continue;
                ulong square = Squared(point - new GrainVector(0, BowlRadius, 0));
                long outer = BowlRadius + 3 * Radius;
                if (square <= (ulong)(outer * outer + outer)) maximumWall = Math.Max(maximumWall, square);
            }
            maximumFloor = Math.Max(maximumFloor, -4 * S - (candidatePosition[i].YRaw - Math.Abs(halfAxes[i].YRaw) - Radius));
        }
        long wall = maximumWall == 0 ? 0 : Math.Max(0, GrainVector.Root(maximumWall) - (BowlRadius - Radius));
        return (Math.Max(0, 2 * Radius - GrainVector.Root(minimum)), Math.Max(wall, maximumFloor));
    }

    // Q20 dot products retain the measured (non-exact-unit) axis norm. Pair
    // deltas are bounded by the broadphase skin, so all intermediates fit Int64.
    private void ClosestGrain(GrainVector pa, GrainVector aa, GrainVector pb, GrainVector ab,
        out GrainVector a, out GrainVector b)
    {
        if (CollisionShape == RiceCollisionShape.Sphere) { a = pa; b = pb; return; }
        var delta = pa - pb;
        long aa2 = Dot20(aa, aa), bb2 = Dot20(ab, ab), c = Dot20(aa, ab);
        long d = Dot20(aa, delta), e = Dot20(ab, delta), denominator = checked(aa2 * bb2 - c * c);
        if (denominator < 1L << 31)
        {
            ClosestParallel(pa, aa, pb, ab, out a, out b); return;
        }
        long s = denominator > 4 * (aa2 + bb2) ? Divide(checked(checked(c * e - bb2 * d) * S), denominator) : 0;
        s = Math.Clamp(s, -Half, Half);
        long t = Divide(checked(c * s + e * S), bb2);
        if (t < -Half) { t = -Half; s = Math.Clamp(Divide(checked(c * t - d * S), aa2), -Half, Half); }
        else if (t > Half) { t = Half; s = Math.Clamp(Divide(checked(c * t - d * S), aa2), -Half, Half); }
        a = pa + aa * F(s); b = pb + ab * F(t);
    }
    private void ClosestParallel(GrainVector pa, GrainVector aa, GrainVector pb, GrainVector ab,
        out GrainVector a, out GrainVector b)
    {
        var delta = pa - pb;
        long aa2 = DotRaw(aa, aa), bb2 = DotRaw(ab, ab), c = DotRaw(aa, ab), d = DotRaw(aa, delta), e = DotRaw(ab, delta);
        Int128 denominator = (Int128)aa2 * bb2 - (Int128)c * c;
        long s = denominator > 0 ? ClampedDivide(((Int128)c * e - (Int128)bb2 * d) * S, denominator) : 0;
        long t = Divide(checked(c * s + e * S), bb2);
        if (t < -Half) { t = -Half; s = ClampedDivide((Int128)c * t - (Int128)d * S, aa2); }
        else if (t > Half) { t = Half; s = ClampedDivide((Int128)c * t - (Int128)d * S, aa2); }
        a = pa + aa * F(s); b = pb + ab * F(t);
    }
    private static long Dot20(GrainVector a, GrainVector b)
    {
        long raw = checked(checked(a.XRaw * b.XRaw + a.YRaw * b.YRaw) + a.ZRaw * b.ZRaw);
        long floor = raw >> 12, remainder = raw & 4095;
        return floor + (remainder > 2048 || remainder == 2048 && (floor & 1) != 0 ? 1 : 0);
    }
    private static long Divide(long numerator, long denominator)
    {
        bool negative = numerator < 0;
        long q = Math.DivRem(Math.Abs(numerator), denominator, out long remainder);
        if (remainder > denominator - remainder || remainder == denominator - remainder && (q & 1) != 0) q++;
        return negative ? -q : q;
    }
}
