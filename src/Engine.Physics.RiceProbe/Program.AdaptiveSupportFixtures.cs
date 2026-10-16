using System.Reflection;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveSupportFixture(bool Passed, int Graphs, int Calls, long FullScanChecks,
    long DirtyChecks, int ReducedCalls, int ClampedNoChangeSolves, int CutoffCases = 0,
    int CutoffFallbackCases = 0, int CutoffOverflowCases = 0);

internal static partial class Program
{
    // Differential dependency test. The reference always scans every row in
    // canonical order, without reading dirty flags, adjacency or work bitsets.
    // The reference uses the legacy normal kernel; the candidate reuses the
    // same rounded gate speed in its hard response. This compares dependency,
    // order and response, not the separately verified physical geometry.
    private static RiceAdaptiveSupportFixture RunAdaptiveSupportFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const int count = 73, rows = 137, graphs = 16, callsPerGraph = 6;
        const long s = FixtureUnit;
        Type worldType = typeof(RiceGrainWorld);
        FieldInfo Field(string name) => worldType.GetField(name, flags)!;
        Type rowType = worldType.GetNestedType("GrainSphereNormalRow", BindingFlags.NonPublic)!;
        FieldInfo RowField(string name) => rowType.GetField(name, flags)!;
        var aField = RowField("A"); var bField = RowField("B"); var directionField = RowField("Direction");
        var wallField = RowField("WallVelocity"); var targetField = RowField("TargetRaw"); var impulseField = RowField("ImpulseRaw");
        var solve = worldType.GetMethod("SolveSphereNormal", flags)!;
        var support = worldType.GetMethod("SolveAdaptiveSupport", flags)!;
        long internalDepth = (long)worldType.GetField("InternalDepth", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
        var cutoff = RunAdaptiveSupportCutoffFixture(internalDepth);
        bool passed = cutoff.Passed; int reducedCalls = 0, clamped = 0;
        long fullChecks = 0, dirtyChecks = 0;
        for (int seed = 0; seed < graphs; seed++)
        {
            var random = new Random(0x52494345 + seed);
            var actual = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
            var reference = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
            var actualRows = (Array)Field("sphereNormalRows").GetValue(actual)!;
            var referenceRows = (Array)Field("sphereNormalRows").GetValue(reference)!;
            var actualVelocity = (GrainVector[])Field("candidateVelocity").GetValue(actual)!;
            var referenceVelocity = (GrainVector[])Field("candidateVelocity").GetValue(reference)!;
            var actualRanks = (int[])Field("activePersistent").GetValue(actual)!;
            var referenceRanks = (int[])Field("activePersistent").GetValue(reference)!;
            var actualGaps = (long[])Field("persistentGaps").GetValue(actual)!;
            var referenceGaps = (long[])Field("persistentGaps").GetValue(reference)!;
            var dirty = (bool[])Field("adaptiveSupportDirty").GetValue(actual)!;
            for (int body = 0; body < count; body++)
                actualVelocity[body] = referenceVelocity[body] = new(random.Next(-12, 13) * s + body,
                    random.Next(-12, 13) * s - body, random.Next(-12, 13) * s);
            for (int index = 0; index <= rows; index++)
            {
                // Chains, cross-links and wall rows cross both 64-bit word
                // boundaries. Alternate signs include backward propagation.
                int a = index % count, b = index % 7 == 0 ? -1 : (a + 1 + index / count) % count;
                GrainVector direction = (index % 4) switch
                { 0 => GrainVector.UnitX, 1 => -GrainVector.UnitX, 2 => GrainVector.UnitY, _ => new(46341, 46341, 0) };
                object row = Activator.CreateInstance(rowType)!;
                aField.SetValue(row, a); bField.SetValue(row, b); directionField.SetValue(row, direction);
                wallField.SetValue(row, new GrainVector(0, s / 3, 0));
                targetField.SetValue(row, random.Next(0, 13) * s + index % 2);
                impulseField.SetValue(row, index % 5 == 0 ? 512 * s : index % 3 == 0 ? 256 * s : 0L);
                var inverse = GrainScalar.One / (new GrainScalar(b >= 0 ? 2 * s : s) * GrainVector.Dot(direction, direction));
                RowField("InverseMassRaw").SetValue(row, inverse.Raw); RowField("Prepared").SetValue(row, true);
                actualRows.SetValue(row, index); referenceRows.SetValue(row, index);
                actualGaps[index] = referenceGaps[index] = index % 3 == 0 ? 512 : -128;
                actualRanks[index] = referenceRanks[index] = index;
            }
            int activeCount = rows; long referenceSolves = 0;
            for (int call = 0; call < callsPerGraph; call++)
            {
                var dt = new GrainScalar(call == 5 ? s / 2 : s);
                if (call == 2)
                {
                    int body = (seed * 13) % count;
                    actualVelocity[body] += new GrainVector(-7 * s - 1, 5 * s + 1, 0);
                    referenceVelocity[body] = actualVelocity[body];
                }
                if (call == 3)
                {
                    // A local row insertion shifts every later canonical rank.
                    Array.Copy(actualRanks, 64, actualRanks, 65, activeCount - 64);
                    Array.Copy(referenceRanks, 64, referenceRanks, 65, activeCount - 64);
                    actualRanks[64] = referenceRanks[64] = rows; activeCount++; dirty[rows] = true;
                }
                if (call == 4)
                {
                    int index = 63;
                    object actualRow = actualRows.GetValue(index)!, referenceRow = referenceRows.GetValue(index)!;
                    targetField.SetValue(actualRow, 14 * s + 1); targetField.SetValue(referenceRow, 14 * s + 1);
                    actualRows.SetValue(actualRow, index); referenceRows.SetValue(referenceRow, index); dirty[index] = true;
                }
                if (call == 5) Field("adaptiveSupportCacheValid").SetValue(actual, false);
                Field("activePersistentCount").SetValue(actual, activeCount);
                Field("activePersistentCount").SetValue(reference, activeCount);
                long fullBefore = fullChecks, dirtyBefore = (long)Field("adaptiveSupportRowChecks").GetValue(actual)!;
                for (int pass = 0; pass < 4; pass++)
                {
                    bool changed = false;
                    for (int rank = 0; rank < activeCount; rank++)
                    {
                        int index = referenceRanks[rank]; object row = referenceRows.GetValue(index)!; fullChecks++;
                        int a = (int)aField.GetValue(row)!, b = (int)bField.GetValue(row)!;
                        long speed = GrainVector.Dot((b >= 0 ? referenceVelocity[b] : (GrainVector)wallField.GetValue(row)!)
                            - referenceVelocity[a], (GrainVector)directionField.GetValue(row)!).Raw;
                        if (speed >= (long)targetField.GetValue(row)!
                            || checked(referenceGaps[index] + (new GrainScalar(speed) * dt).Raw) >= -internalDepth / 2) continue;
                        long before = (long)impulseField.GetValue(row)!;
                        solve.Invoke(reference, [index, GrainScalar.One, false]); referenceSolves++;
                        long after = (long)impulseField.GetValue(referenceRows.GetValue(index)!)!;
                        changed |= after != before;
                        if (before == 512 * s && after == before) clamped++;
                    }
                    if (!changed) break;
                }
                support.Invoke(actual, [dt]);
                long checks = (long)Field("adaptiveSupportRowChecks").GetValue(actual)! - dirtyBefore;
                dirtyChecks += checks; if (checks < fullChecks - fullBefore) reducedCalls++;
                passed &= actualVelocity.AsSpan().SequenceEqual(referenceVelocity)
                    && (int)Field("velocitySolveCount").GetValue(actual)! == (int)Field("velocitySolveCount").GetValue(reference)!
                    && (long)Field("adaptiveSupportSolves").GetValue(actual)! == referenceSolves;
                for (int index = 0; index <= rows; index++)
                    passed &= (long)impulseField.GetValue(actualRows.GetValue(index)!)!
                        == (long)impulseField.GetValue(referenceRows.GetValue(index)!)!;
            }
        }
        passed &= reducedCalls > 0 && clamped > 0 && dirtyChecks < fullChecks;
        return new(passed, graphs, graphs * callsPerGraph, fullChecks, dirtyChecks, reducedCalls, clamped,
            cutoff.Cases, cutoff.FallbackCases, cutoff.OverflowCases);
    }

    // Predicate oracle retains the old checked Int64 product, RNE and gap
    // addition, including its Target short circuit and overflow behavior.
    private static (bool Passed, int Cases, int FallbackCases, int OverflowCases) RunAdaptiveSupportCutoffFixture(long internalDepth)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const long s = FixtureUnit, safeSpeed = long.MaxValue / s;
        var world = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        Type type = typeof(RiceGrainWorld);
        var rows = (Array)type.GetField("sphereNormalRows", flags)!.GetValue(world)!;
        var gaps = (long[])type.GetField("persistentGaps", flags)!.GetValue(world)!;
        var valid = (bool[])type.GetField("adaptiveSupportCutoffValid", flags)!.GetValue(world)!;
        var rowType = type.GetNestedType("GrainSphereNormalRow", BindingFlags.NonPublic)!;
        var targetField = rowType.GetField("TargetRaw", flags)!;
        var prepare = type.GetMethod("PrepareAdaptiveSupportCutoff", flags)!;
        var predicate = type.GetMethod("AdaptiveSupportUnsafeAtSpeed", flags)!;
        long h = -internalDepth / 2;
        bool passed = true; int cases = 0, fallbackCases = 0, overflowCases = 0, fastCases = 0;

        void Check(long dtRaw, long gap, long target, long speed)
        {
            var dt = new GrainScalar(dtRaw);
            object row = rows.GetValue(0)!;
            targetField.SetValue(row, target); rows.SetValue(row, 0); gaps[0] = gap;
            // Even extreme rows must not add a preparation-time rejection.
            prepare.Invoke(world, [0, dt]);
            bool fast = valid[0] && unchecked((ulong)(speed + safeSpeed)) <= 2UL * (ulong)safeSpeed;
            if (fast) fastCases++; else fallbackCases++;
            bool expected = false, actual = false, expectedOverflow = false, actualOverflow = false;
            try { expected = speed < target && checked(gap + (new GrainScalar(speed) * dt).Raw) < h; }
            catch (OverflowException) { expectedOverflow = true; }
            try { actual = (bool)predicate.Invoke(world, [0, speed, dt])!; }
            catch (TargetInvocationException exception) when (exception.InnerException is OverflowException)
            { actualOverflow = true; }
            passed &= expectedOverflow == actualOverflow && (expectedOverflow || expected == actual);
            if (expectedOverflow && actualOverflow) overflowCases++;
            cases++;
        }

        long[] gapsAtBoundary = [h - 3, h - 2, h - 1, h, h + 1, h + 2, h + 3, -s, -1, 0, 1, s];
        for (long dtRaw = s; dtRaw > 0; dtRaw /= 2)
        {
            long divisor = s / dtRaw;
            foreach (long gap in gapsAtBoundary)
            {
                // Exercise both signs and parities at the half tie and its
                // adjacent raw speeds. k=1 uses its exact integer boundary.
                long boundary = (h - gap) * divisor - divisor / 2;
                for (long speed = boundary - 2; speed <= boundary + 2; speed++)
                {
                    Check(dtRaw, gap, boundary - 1, speed);
                    Check(dtRaw, gap, boundary, speed);
                    Check(dtRaw, gap, boundary + 1, speed);
                    Check(dtRaw, gap, long.MinValue, speed);
                    Check(dtRaw, gap, long.MaxValue, speed);
                }
            }
        }

        // Invalid dt, formula overflow, safe-product edges and gap-addition
        // overflow all use the original predicate. Target==speed verifies
        // that an otherwise overflowing operation still short-circuits.
        long[] steps = [s, s / 2, 1, 0, -1, 3, 5, s + 1, long.MinValue, long.MaxValue];
        long[] extremeGaps = [long.MinValue, long.MinValue + 1, long.MinValue + safeSpeed,
            long.MaxValue - safeSpeed, long.MaxValue - 1, long.MaxValue, 0];
        long[] extremeSpeeds = [long.MinValue, -safeSpeed - 2, -safeSpeed - 1, -safeSpeed,
            -s, -1, 0, 1, s, safeSpeed, safeSpeed + 1, long.MaxValue - 1, long.MaxValue];
        foreach (long dtRaw in steps)
            foreach (long gap in extremeGaps)
                foreach (long speed in extremeSpeeds)
                {
                    Check(dtRaw, gap, long.MaxValue, speed);
                    Check(dtRaw, gap, speed, speed);
                }
        passed &= fastCases > 0 && fallbackCases > 0 && overflowCases > 0;
        return (passed, cases, fallbackCases, overflowCases);
    }
}
