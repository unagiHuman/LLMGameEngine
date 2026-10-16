using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceCurrentPredictionFixtureReport(bool Passed, string Scope, int Cases,
    int InitialCases, int ContainedCases, int SparseExpansionCases, int DenseExpansionCases,
    int RefusalCases, int OverflowCases, int MovementOrderCases, int ResetCases,
    bool OldCcdNoReceipt, RiceAdaptivePredictionFixture FuturePrediction, string[] Failures);
[JsonSerializable(typeof(RiceCurrentPredictionFixtureReport))]
internal partial class RiceCurrentPredictionJson : JsonSerializerContext { }

internal static partial class Program
{
    private delegate bool CurrentCoverageFixture(GrainScalar dt, out bool receipt);

    // Only the successful immediate caller may consume a receipt. The twin
    // uses the original coverage and current-discovery wrappers throughout.
    private static int RunCurrentPredictionFixtures(string output)
    {
        var access = new PreparationAccess(); var failures = new List<string>();
        var future = RunAdaptivePredictionFixture();
        if (!future.Passed) failures.Add("legacy-future-prediction-16");
        int cases = 0, initial = 0, contained = 0, sparse = 0, dense = 0;
        int refusals = 0, overflows = 0, movementOrder = 0, resets = 0;
        void Check(string label, bool passed) { PreparationCheck(failures, label, passed); cases++; }
        CurrentCoverageFixture Bind(RiceGrainWorld world)
            => access.Method("PrepareAdaptiveCoverageForCurrent", 2).CreateDelegate<CurrentCoverageFixture>(world);
        RiceGrainWorld World(int count, RiceSolverMode solver = RiceSolverMode.SphereAdaptive)
        {
            var world = new RiceGrainWorld(count, solver, RiceCollisionShape.Sphere, 64);
            access.Invoke(world, "BeginPersistentContacts");
            var positions = access.Get<GrainVector[]>(world, "candidatePosition");
            for (int body = 0; body < count; body++) positions[body] = new(body * 3L * FixtureUnit, 4 * FixtureUnit, 0);
            Array.Fill(access.Get<GrainVector[]>(world, "candidateAxis"), GrainVector.UnitY);
            if (solver == RiceSolverMode.SphereAdaptive)
            {
                access.Invoke(world, "BeginAdaptivePairFrontier", true);
                access.Invoke(world, "BeginAdaptiveCoverage", true);
            }
            return world;
        }
        void Velocities(RiceGrainWorld world, long common)
        {
            var velocity = access.Get<GrainVector[]>(world, "candidateVelocity");
            for (int body = 0; body < world.Count; body++)
                velocity[body] = new(common + 2 * body - 7, -common + 3 * body - 10, common + body % 3 - 1);
        }
        bool Authority(RiceGrainWorld world, byte[] accepted, RiceGrainStatistics statistics)
            => world.Save().AsSpan().SequenceEqual(accepted) && world.LastStatistics == statistics;
        bool SamePairs(RiceGrainWorld a, RiceGrainWorld b)
        {
            int n = access.Get<int>(a, "pairCount");
            return n == access.Get<int>(b, "pairCount")
                && access.Get<(int A, int B)[]>(a, "pairs").AsSpan(0, n).SequenceEqual(access.Get<(int A, int B)[]>(b, "pairs").AsSpan(0, n))
                && access.Get<ulong[]>(a, "sphereSweepMembers").AsSpan().SequenceEqual(access.Get<ulong[]>(b, "sphereSweepMembers"))
                && access.Get<int[]>(a, "sphereSweepOrder").AsSpan().SequenceEqual(access.Get<int[]>(b, "sphereSweepOrder"))
                && access.Get<int>(a, "pairRevision") == access.Get<int>(b, "pairRevision")
                && access.Get<bool>(a, "sphereSweptPairs") == access.Get<bool>(b, "sphereSweptPairs");
        }
        bool Consume(RiceGrainWorld actual, RiceGrainWorld reference, GrainScalar dt, bool receipt,
            long expectedCalls, bool persistent = false)
        {
            long[] expected = CurrentPendingOracle(access.Get<GrainVector[]>(actual, "candidateVelocity"), dt.Raw);
            foreach (var world in new[] { actual, reference })
            {
                access.Set(world, "adaptiveDiscoveryStep", dt);
                access.Set(world, "adaptiveFutureSubsetReady", true);
                access.Set(world, "adaptiveFutureSubsetIncludesActive", true);
            }
            object?[] actualArgs, referenceArgs;
            if (persistent)
            {
                var pose = new GrainBowlPose(default, FixtureUnit, 0, default, default);
                actualArgs = [pose, 0, 0, receipt]; referenceArgs = [pose, 0, 0];
                access.Method("PreparePersistentContactsWithCoveragePrediction", 4).Invoke(actual, actualArgs);
                access.Method("PreparePersistentContacts", 3).Invoke(reference, referenceArgs);
            }
            else
            {
                actualArgs = [0, receipt]; referenceArgs = [0];
                access.Method("PrepareAdaptivePairContactsWithCoveragePrediction", 2).Invoke(actual, actualArgs);
                access.Method("PrepareAdaptivePairContacts", 1).Invoke(reference, referenceArgs);
            }
            access.Invoke(actual, "PublishAdaptiveCoverageWork"); access.Invoke(reference, "PublishAdaptiveCoverageWork");
            var aWork = actual.LastAdaptiveCoverageWork;
            var withoutCurrent = aWork with { CurrentPredictionReuseCalls = 0, CurrentPredictionReuseBodies = 0 };
            bool passed = withoutCurrent == reference.LastAdaptiveCoverageWork
                && aWork.CurrentPredictionReuseCalls == expectedCalls && aWork.CurrentPredictionReuseBodies == expectedCalls * actual.Count
                && reference.LastAdaptiveCoverageWork.CurrentPredictionReuseCalls == 0
                && reference.LastAdaptiveCoverageWork.CurrentPredictionReuseBodies == 0
                && SamePairs(actual, reference)
                && access.Get<long[]>(actual, "adaptivePendingMovement").AsSpan().SequenceEqual(expected)
                && access.Get<long[]>(reference, "adaptivePendingMovement").AsSpan().SequenceEqual(expected)
                && access.Get<long[]>(actual, "adaptiveMovementClocks").AsSpan().SequenceEqual(access.Get<long[]>(reference, "adaptiveMovementClocks"))
                && access.Get<GrainVector[]>(actual, "adaptiveLastPositions").AsSpan().SequenceEqual(access.Get<GrainVector[]>(reference, "adaptiveLastPositions"))
                && !access.Get<bool>(actual, "adaptiveFutureSubsetReady") && !access.Get<bool>(actual, "adaptiveFutureSubsetIncludesActive")
                && access.Get<int>(actual, "workingPersistentContactCount") == access.Get<int>(reference, "workingPersistentContactCount")
                && actual.Save().AsSpan().SequenceEqual(reference.Save()) && actual.LastStatistics == reference.LastStatistics;
            passed &= persistent ? (int)actualArgs[1]! == (int)referenceArgs[1]! && (int)actualArgs[2]! == (int)referenceArgs[2]!
                : (int)actualArgs[0]! == (int)referenceArgs[0]!;
            return passed;
        }

        long[] widths = [1, 1024, 32768, 65536];
        for (int widthIndex = 0; widthIndex < widths.Length; widthIndex++)
        {
            var actual = World(8); var reference = World(8); var coverage = Bind(actual);
            byte[] accepted = actual.Save(); var statistics = actual.LastStatistics;
            for (int stage = 0; stage < 4; stage++)
            {
                long common = stage switch { 0 => 0, 1 => 131073, 2 => -131073, _ => 16777216 };
                foreach (var world in new[] { actual, reference })
                {
                    Velocities(world, common);
                    if (stage == 2) access.Get<GrainVector[]>(world, "candidatePosition")[0] += new GrainVector(2 * (FixtureUnit / 40), 0, 0);
                    if (stage == 3) access.Get<GrainVector[]>(world, "candidatePosition")[0] += new GrainVector(FixtureUnit / 2, 0, 0);
                }
                var dt = new GrainScalar(widths[(widthIndex + (stage & 1)) % widths.Length]);
                long before = access.Get<long>(actual, "adaptiveCoverageExpansionCount");
                bool receipt = false, covered = coverage(dt, out receipt);
                bool oldCovered = (bool)access.Invoke(reference, "PrepareAdaptiveCoverage", dt)!;
                long expanded = access.Get<long>(actual, "adaptiveCoverageExpansionCount") - before;
                bool passed = covered && oldCovered && receipt && SamePairs(actual, reference)
                    && access.Get<long[]>(actual, "adaptivePendingMovement").AsSpan()
                        .SequenceEqual(CurrentPendingOracle(access.Get<GrainVector[]>(actual, "candidateVelocity"), dt.Raw))
                    && expanded == (stage == 2 ? 1 : stage == 3 ? 8 : 0)
                    && Consume(actual, reference, dt, receipt, stage + 1, stage == 0)
                    && Authority(actual, accepted, statistics);
                Check($"current-prediction-{widthIndex}-{stage}", passed);
                if (stage == 0) initial++; else if (stage == 1) contained++; else if (stage == 2) sparse++; else dense++;
            }
        }

        // Refusal cannot authorize an old pending column, including a failed
        // expanded-domain union. The explicit false consumer recomputes it.
        foreach (bool capacity in new[] { false, true })
        {
            var actual = World(8); var reference = World(8); var coverage = Bind(actual);
            var dt = new GrainScalar(1024); bool receipt;
            _ = coverage(dt, out receipt); access.Invoke(reference, "PrepareAdaptiveCoverage", dt);
            foreach (var world in new[] { actual, reference })
            {
                Velocities(world, -131073);
                if (capacity)
                {
                    Array.Clear(access.Get<GrainVector[]>(world, "candidatePosition"));
                    access.Set(world, "pairCount", access.Get<(int A, int B)[]>(world, "pairs").Length);
                }
                else access.Set(world, "adaptiveCoverageOverflowed", true);
            }
            dt = new(32768); receipt = true;
            bool covered = coverage(dt, out receipt);
            bool oldCovered = (bool)access.Invoke(reference, "PrepareAdaptiveCoverage", dt)!;
            foreach (var world in new[] { actual, reference })
            {
                if (capacity) { access.Set(world, "pairCount", 0); access.Set(world, "adaptiveMappingValid", false); }
            }
            Check($"current-refusal-fallback-{capacity}", !covered && !oldCovered && !receipt
                && access.Get<bool>(actual, "adaptiveCoverageOverflowed") && Consume(actual, reference, dt, receipt, 0));
            refusals++;
        }

        // The first roster can also exceed capacity. It is never certified by
        // merely completing pending writes for all Bodies.
        {
            var world = World(363); var coverage = Bind(world);
            Array.Clear(access.Get<GrainVector[]>(world, "candidatePosition"));
            bool receipt = true; bool covered = coverage(new(1024), out receipt);
            Check("current-initial-capacity-refusal", !covered && !receipt && access.Get<bool>(world, "adaptiveCoverageOverflowed")
                && !access.Get<bool>(world, "adaptiveCoverageInitialized") && access.Get<long>(world, "adaptiveCurrentPredictionReuseCalls") == 0);
            refusals++;
        }

        // Typed closed delegates preserve the out assignment even on throw;
        // MethodInfo.Invoke ref copy-back is not relied on for this assertion.
        foreach (bool product in new[] { false, true })
        {
            var actual = World(3); var reference = World(3); var coverage = Bind(actual);
            foreach (var world in new[] { actual, reference })
            {
                var velocity = access.Get<GrainVector[]>(world, "candidateVelocity");
                if (product)
                {
                    long v = long.MaxValue / FixtureUnit;
                    velocity[0] = new(1, 0, 0); velocity[1] = new(v + 1, 0, 0); velocity[2] = new(-v - 1, 0, 0);
                }
                else { velocity[0] = new(long.MaxValue, 0, 0); velocity[1] = new(1, 0, 0); }
            }
            byte[] accepted = actual.Save(); var statistics = actual.LastStatistics;
            bool receipt = true;
            string? actualError = PreparationError(() => coverage(GrainScalar.One, out receipt));
            string? oldError = PreparationError(() => access.Invoke(reference, "PrepareAdaptiveCoverage", GrainScalar.One));
            string? oracleError = PreparationError(() => CurrentPendingOracle(access.Get<GrainVector[]>(actual, "candidateVelocity"), FixtureUnit));
            Check($"current-checked-overflow-{product}", actualError == nameof(OverflowException) && actualError == oldError
                && oracleError == actualError && !receipt && access.Get<long>(actual, "adaptiveCurrentPredictionReuseCalls") == 0
                && Authority(actual, accepted, statistics));
            overflows++;
        }

        {
            var actual = World(8); var reference = World(8); var coverage = Bind(actual);
            var dt = new GrainScalar(1024); bool receipt;
            _ = coverage(dt, out receipt); access.Invoke(reference, "PrepareAdaptiveCoverage", dt);
            byte[] accepted = actual.Save(); var statistics = actual.LastStatistics;
            foreach (var world in new[] { actual, reference })
            {
                access.Set(world, "adaptiveDiscoveryStep", dt);
                // Corrupt only the previous-position scratch, leaving the
                // successful Coverage's current pose/velocity/dt untouched.
                access.Get<GrainVector[]>(world, "adaptiveLastPositions")[0] = new(long.MinValue, 0, 0);
            }
            object?[] actualArgs = [0, receipt], oldArgs = [0];
            string? actualError = PreparationError(() => access.Method("PrepareAdaptivePairContactsWithCoveragePrediction", 2).Invoke(actual, actualArgs));
            string? oldError = PreparationError(() => access.Method("PrepareAdaptivePairContacts", 1).Invoke(reference, oldArgs));
            Check("current-movement-clock-before-reuse", receipt && actualError == nameof(OverflowException) && actualError == oldError
                && access.Get<long>(actual, "adaptiveCurrentPredictionReuseCalls") == 0
                && access.Get<long>(actual, "adaptiveCurrentPredictionReuseBodies") == 0 && Authority(actual, accepted, statistics));
            movementOrder++;
        }

        {
            var actual = World(8); var reference = World(8); var coverage = Bind(actual);
            long expectedCalls = 0;
            foreach (bool resetWork in new[] { false, false, true })
            {
                foreach (var world in new[] { actual, reference })
                {
                    access.Invoke(world, "BeginAdaptiveCoverage", resetWork);
                    Velocities(world, resetWork ? -131073 : 131073);
                }
                if (resetWork) expectedCalls = 0;
                var dt = new GrainScalar(resetWork ? 32768 : 1024); bool receipt;
                bool covered = coverage(dt, out receipt);
                bool oldCovered = (bool)access.Invoke(reference, "PrepareAdaptiveCoverage", dt)!;
                Check($"current-trial-reset-{resets}-{resetWork}", covered && oldCovered && receipt
                    && Consume(actual, reference, dt, receipt, ++expectedCalls));
                resets++;
            }
        }

        bool oldCcdNoReceipt;
        {
            var actual = World(8, RiceSolverMode.SphereCcd); var reference = World(8, RiceSolverMode.SphereCcd);
            foreach (var world in new[] { actual, reference }) Velocities(world, -131073);
            var dt = new GrainScalar(32768); bool receipt = false;
            object?[] sweepA = [dt, true, false, false], sweepB = [dt, true, false, false];
            bool covered = (bool)access.Method("BuildSphereSweeps", 4).Invoke(actual, sweepA)!;
            bool oldCovered = (bool)access.Method("BuildSphereSweeps", 4).Invoke(reference, sweepB)!;
            var pose = new GrainBowlPose(default, FixtureUnit, 0, default, default);
            object?[] currentA = [pose, 0, 0, receipt], currentB = [pose, 0, 0];
            access.Method("PreparePersistentContactsWithCoveragePrediction", 4).Invoke(actual, currentA);
            access.Method("PreparePersistentContacts", 3).Invoke(reference, currentB);
            oldCcdNoReceipt = covered && oldCovered && !receipt && SamePairs(actual, reference)
                && (bool)sweepA[2]! == (bool)sweepB[2]! && (bool)sweepA[3]! == (bool)sweepB[3]!
                && access.Get<long[]>(actual, "adaptivePendingMovement").Length == 0
                && access.Get<long>(actual, "adaptiveCurrentPredictionReuseCalls") == 0
                && access.Get<long>(actual, "adaptivePredictionReuseCalls") == 0
                && (int)currentA[1]! == (int)currentB[1]! && (int)currentA[2]! == (int)currentB[2]!
                && actual.Save().AsSpan().SequenceEqual(reference.Save()) && actual.LastStatistics == reference.LastStatistics;
            Check("current-old-ccd-false-wrapper", oldCcdNoReceipt);
        }
        var report = new RiceCurrentPredictionFixtureReport(failures.Count == 0,
            "Immediate private-phase differential fixtures and independent Q16 pending oracle; no Step timing or whole-scene quality claim.",
            cases, initial, contained, sparse, dense, refusals, overflows, movementOrder, resets, oldCcdNoReceipt, future, failures.ToArray());
        string json = JsonSerializer.Serialize(report, RiceCurrentPredictionJson.Default.RiceCurrentPredictionFixtureReport);
        File.WriteAllText(Path.Combine(output, "current-prediction-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    // Independent arithmetic: explicit checked signed sums and subtraction,
    // truncating common-speed division, checked Q16 products, BigInteger RNE.
    private static long[] CurrentPendingOracle(GrainVector[] velocity, long dtRaw)
    {
        long x = 0, y = 0, z = 0;
        foreach (var v in velocity)
        {
            x = PreparationChecked((BigInteger)x + v.XRaw);
            y = PreparationChecked((BigInteger)y + v.YRaw);
            z = PreparationChecked((BigInteger)z + v.ZRaw);
        }
        x /= velocity.Length; y /= velocity.Length; z /= velocity.Length;
        var pending = new long[velocity.Length];
        for (int body = 0; body < velocity.Length; body++)
        {
            var v = velocity[body];
            long dx = PreparationChecked((BigInteger)v.XRaw - x), dy = PreparationChecked((BigInteger)v.YRaw - y), dz = PreparationChecked((BigInteger)v.ZRaw - z);
            long mx = PreparationRound(PreparationChecked((BigInteger)dx * dtRaw));
            long my = PreparationRound(PreparationChecked((BigInteger)dy * dtRaw));
            long mz = PreparationRound(PreparationChecked((BigInteger)dz * dtRaw));
            pending[body] = PreparationChecked(BigInteger.Abs(mx) + BigInteger.Abs(my) + BigInteger.Abs(mz) + 8);
        }
        return pending;
    }
}
