using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveSupportTrackingFixtureReport(bool Passed, string Scope,
    int Calls, int CancellationCases, int LifecycleCases, int OverflowCases, int PartialWriteCases,
    long FullBodyChecks, long TrackedBodyChecks, long FullCopyBodies, long TrackedCopyBodies,
    RiceAdaptiveSupportFixture SupportReference, string[] Failures);
[JsonSerializable(typeof(RiceAdaptiveSupportTrackingFixtureReport))]
internal partial class RiceSupportTrackingJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunAdaptiveSupportTrackingFixtures(string output)
    {
        var failures = new List<string>(); var access = new PreparationAccess();
        const int count = 130, rows = 133; const long s = FixtureUnit;
        var actual = access.World(count); var reference = access.World(count);
        byte[] authority = actual.Save(); var statistics = actual.LastStatistics;
        var publicWork = actual.LastAdaptiveWork;
        var actualRows = access.Get<Array>(actual, "sphereNormalRows");
        var referenceRows = access.Get<Array>(reference, "sphereNormalRows");
        var actualRanks = access.Get<int[]>(actual, "activePersistent");
        var referenceRanks = access.Get<int[]>(reference, "activePersistent");
        var actualVelocity = access.Get<GrainVector[]>(actual, "candidateVelocity");
        var referenceVelocity = access.Get<GrainVector[]>(reference, "candidateVelocity");
        Array.Clear(actualVelocity); Array.Clear(referenceVelocity);
        int active = rows, calls = 0, cancellation = 0, lifecycle = 0, overflow = 0, partial = 0;
        void Check(string name, bool passed) => PreparationCheck(failures, name, passed);

        object Row(int a, int b, GrainVector direction, long target = 0)
        {
            object row = Activator.CreateInstance(access.RowType)!;
            access.Row("A").SetValue(row, a); access.Row("B").SetValue(row, b);
            access.Row("Direction").SetValue(row, direction); access.Row("TargetRaw").SetValue(row, target);
            access.Row("InverseMassRaw").SetValue(row, (GrainScalar.One
                / (new GrainScalar(b >= 0 ? 2 * s : s) * GrainVector.Dot(direction, direction))).Raw);
            access.Row("Prepared").SetValue(row, true);
            return row;
        }
        void Seed(int slot, int a, int b, GrainVector direction, long target, long gap)
        {
            object row = Row(a, b, direction, target);
            actualRows.SetValue(row, slot); referenceRows.SetValue(row, slot);
            access.Get<long[]>(actual, "persistentGaps")[slot] = access.Get<long[]>(reference, "persistentGaps")[slot] = gap;
        }
        for (int rank = 0; rank < rows; rank++)
        {
            int slot = rank * 2 + 7; actualRanks[rank] = referenceRanks[rank] = slot;
            if (rank == 63) Seed(slot, 0, 1, GrainVector.UnitX, 0, -128);
            else if (rank == 64) Seed(slot, 1, 64, GrainVector.UnitX, 0, -128);
            else if (rank == 65) Seed(slot, 129, -1, GrainVector.UnitY, 0, -128);
            else Seed(slot, rank % count, -1, GrainVector.UnitZ, -s, 0);
        }
        void Normal(int a, int b, GrainVector direction, long impulse)
        {
            object row = Row(a, b, direction);
            access.Invoke(actual, "ApplySphereNormal", row, new GrainScalar(impulse));
            access.Invoke(reference, "ApplySphereNormal", row, new GrainScalar(impulse));
        }
        int TouchedCount() => access.Get<ulong[]>(actual, "adaptiveSupportVelocityTouched").Sum(x => BitOperations.PopCount(x));
        bool Same()
        {
            bool passed = actualVelocity.AsSpan().SequenceEqual(referenceVelocity)
                && actual.Save().AsSpan().SequenceEqual(authority) && actual.LastStatistics == statistics
                && actual.LastAdaptiveWork == publicWork;
            foreach (string name in new[] { "candidateMomentum", "solverOmega", "adaptiveSupportLastVelocity" })
                passed &= access.Get<GrainVector[]>(actual, name).AsSpan().SequenceEqual(access.Get<GrainVector[]>(reference, name));
            foreach (string name in new[] { "adaptiveSupportBodyGeneration", "adaptiveSupportGateGeneration", "adaptiveSupportCutoff" })
                passed &= access.Get<long[]>(actual, name).AsSpan().SequenceEqual(access.Get<long[]>(reference, name));
            foreach (string name in new[] { "adaptiveSupportDirty", "adaptiveSupportUnsafe", "adaptiveSupportCutoffValid" })
                passed &= access.Get<bool[]>(actual, name).AsSpan().SequenceEqual(access.Get<bool[]>(reference, name));
            foreach (string name in new[] { "adaptiveSupportGeneration", "adaptiveSupportRowChecks", "adaptiveSupportSolves",
                "adaptiveSupportSeeds", "adaptiveSupportGraphRows", "adaptiveSupportTopologyBuildRows", "adaptiveSupportTopologyReuseRows",
                "adaptiveSupportCutoffDivisorReuses" })
                passed &= access.Get<long>(actual, name) == access.Get<long>(reference, name);
            passed &= access.Get<int>(actual, "velocitySolveCount") == access.Get<int>(reference, "velocitySolveCount");
            for (int rank = 0; rank < active; rank++)
                passed &= actualRows.GetValue(actualRanks[rank])!.Equals(referenceRows.GetValue(referenceRanks[rank])!);
            return passed;
        }
        void Call(string name, GrainScalar dt, int expectedChecks = -1, int expectedCopies = -1, bool legacy = false)
        {
            access.Set(actual, "activePersistentCount", active); access.Set(reference, "activePersistentCount", active);
            long checks = access.Get<long>(actual, "adaptiveSupportVelocityBodyChecks");
            long copies = access.Get<long>(actual, "adaptiveSupportVelocityCopyBodies");
            access.Invoke(actual, legacy ? "SolveAdaptiveSupport" : "SolveAdaptiveSupportTracked", dt);
            access.Invoke(reference, "SolveAdaptiveSupport", dt);
            bool passed = Same() && TouchedCount() == 0;
            if (expectedChecks >= 0) passed &= access.Get<long>(actual, "adaptiveSupportVelocityBodyChecks") - checks == expectedChecks;
            if (expectedCopies >= 0) passed &= access.Get<long>(actual, "adaptiveSupportVelocityCopyBodies") - copies == expectedCopies;
            Check(name, passed); calls++;
        }
        var full = new GrainScalar(s);
        Call("tracking-cold-dense", full, 0, count); lifecycle++;
        Call("tracking-empty-sparse", full, 0, 0);
        // Register in reverse order across three bitset words. Body generations
        // and all old work must still equal the ascending full-body reference.
        Normal(129, -1, GrainVector.UnitX, s); Normal(64, -1, GrainVector.UnitY, s); Normal(2, -1, GrainVector.UnitX, s);
        Check("tracking-reverse-registration-unique", TouchedCount() == 3);
        Call("tracking-body-ascending-invalidation", full, 3);
        long generation = access.Get<long>(actual, "adaptiveSupportGeneration");
        Normal(5, -1, GrainVector.UnitX, 3 * s); Normal(5, -1, GrainVector.UnitX, -3 * s);
        Call("tracking-cancelled-write", full, 1, 1);
        Check("tracking-cancelled-generation-unchanged", access.Get<long>(actual, "adaptiveSupportGeneration") == generation); cancellation++;
        for (int i = 0; i < 5; i++) Normal(3, -1, GrainVector.UnitX, 1);
        Check("tracking-repeated-body-deduplicated", TouchedCount() == 1);
        Call("tracking-repeated-body-one-check", full, 1, 1);
        Normal(0, -1, GrainVector.UnitX, -4 * s);
        Call("tracking-support-generated-endpoint-union", full, 1);
        Call("tracking-propagated-snapshot-no-external-change", full, 0);
        // Local canonical insertion crosses an existing 64-bit rank boundary.
        const int inserted = 999;
        Array.Copy(actualRanks, 64, actualRanks, 65, active - 64);
        Array.Copy(referenceRanks, 64, referenceRanks, 65, active - 64);
        actualRanks[64] = referenceRanks[64] = inserted; active++;
        Seed(inserted, 2, 3, GrainVector.UnitY, 0, -128);
        access.Get<bool[]>(actual, "adaptiveSupportDirty")[inserted] = access.Get<bool[]>(reference, "adaptiveSupportDirty")[inserted] = true;
        Normal(2, -1, GrainVector.UnitY, -2 * s);
        Call("tracking-canonical-rank-insertion", full, 1);

        // Bulk writes are allowed only at a cold boundary, never certified by
        // an old touched receipt. A width change takes the dense full copy.
        actualVelocity[100] = referenceVelocity[100] = new(7, 8, 9);
        Call("tracking-dt-change-bulk-write", new(s / 2), 0, count); lifecycle++;
        foreach (var world in new[] { actual, reference })
        {
            access.Set(world, "activePersistentCount", 0);
            access.Invoke(world, "PrepareSphereCcdRows", new GrainBowlPose(default, s, 0, default, default), new GrainScalar(s / 2));
        }
        Check("tracking-full-preparation-revokes-receipt", !access.Get<bool>(actual, "adaptiveSupportVelocityTrackingValid"));
        actualVelocity[101] = referenceVelocity[101] = new(10, 11, 12);
        Call("tracking-full-preparation-bulk-write", new(s / 2), 0, count); lifecycle++;
        foreach (var world in new[] { actual, reference }) access.Invoke(world, "BeginAdaptivePairFrontier", false);
        Check("tracking-retry-begin-revokes-receipt", !access.Get<bool>(actual, "adaptiveSupportVelocityTrackingValid") && TouchedCount() == 0);
        actualVelocity[102] = referenceVelocity[102] = new(13, 14, 15);
        Call("tracking-begin-false-cold-copy", full, 0, count); lifecycle++;
        actualVelocity[103] = referenceVelocity[103] = new(16, 17, 18);
        Call("tracking-legacy-direct-write-fallback", full, count, count, legacy: true);
        Check("tracking-legacy-no-receipt", !access.Get<bool>(actual, "adaptiveSupportVelocityTrackingValid"));
        Call("tracking-after-legacy-full-fallback", full, count, count); lifecycle++;
        Call("tracking-reestablished-empty-receipt", full, 0);

        // A successful A velocity assignment precedes an angular/response
        // product failure. B is registered before its legacy negation failure.
        foreach (int scenario in new[] { 0, 1, 2 })
        {
            var axis = new GrainVelocityAxis { Direction = GrainVector.UnitX };
            if (scenario == 0) axis.JacobianA = new(long.MaxValue, 0, 0);
            else if (scenario == 1) axis.ResponseA = new(long.MaxValue, 0, 0);
            else axis.JacobianA = new(long.MinValue / 2, 0, 0);
            const int a = 117, b = 122;
            var beforeA = actualVelocity[a]; var beforeB = actualVelocity[b];
            string? actualError = PreparationError(() => access.Invoke(actual, "ApplySphereFrictionPrepared", a, b, axis, new GrainScalar(2)));
            string? referenceError = PreparationError(() => access.Invoke(reference, "ApplySphereFrictionPrepared", a, b, axis, new GrainScalar(2)));
            int expected = scenario == 2 ? 2 : 1;
            Check($"tracking-friction-partial-write-{scenario}", actualError == nameof(OverflowException) && actualError == referenceError
                && TouchedCount() == expected && actualVelocity[a] == beforeA - new GrainVector(2, 0, 0)
                && actualVelocity[b] == (scenario == 2 ? beforeB + new GrainVector(2, 0, 0) : beforeB));
            Call($"tracking-friction-partial-write-recovery-{scenario}", full, expected); partial++;
        }

        // An overflowing B vector assignment has not written B, while A's
        // completed assignment must survive and be tracked for the next gate.
        {
            var a = access.World(2); var b = access.World(2);
            var va = access.Get<GrainVector[]>(a, "candidateVelocity");
            var vb = access.Get<GrainVector[]>(b, "candidateVelocity");
            va[1] = vb[1] = new(long.MaxValue, 0, 0);
            access.Invoke(a, "SolveAdaptiveSupportTracked", full); access.Invoke(b, "SolveAdaptiveSupport", full);
            object row = Row(0, 1, GrainVector.UnitX);
            string? ae = PreparationError(() => access.Invoke(a, "ApplySphereNormal", row, new GrainScalar(1)));
            string? be = PreparationError(() => access.Invoke(b, "ApplySphereNormal", row, new GrainScalar(1)));
            var bits = access.Get<ulong[]>(a, "adaptiveSupportVelocityTouched");
            bool passed = ae == nameof(OverflowException) && ae == be && bits[0] == 1
                && va[0] == new GrainVector(-1, 0, 0) && va[1] == new GrainVector(long.MaxValue, 0, 0);
            access.Invoke(a, "SolveAdaptiveSupportTracked", full); access.Invoke(b, "SolveAdaptiveSupport", full);
            Check("tracking-normal-b-write-overflow", passed && va.AsSpan().SequenceEqual(vb)
                && access.Get<GrainVector[]>(a, "adaptiveSupportLastVelocity").AsSpan()
                    .SequenceEqual(access.Get<GrainVector[]>(b, "adaptiveSupportLastVelocity"))
                && access.Get<long[]>(a, "adaptiveSupportBodyGeneration").AsSpan()
                    .SequenceEqual(access.Get<long[]>(b, "adaptiveSupportBodyGeneration")));
            partial++;
        }

        // Checked generation overflow must occur for the same ascending Body,
        // with identical partial generations/impulses and accepted authority.
        Normal(129, -1, GrainVector.UnitX, 1); Normal(64, -1, GrainVector.UnitX, 1);
        foreach (var world in new[] { actual, reference }) access.Set(world, "adaptiveSupportGeneration", long.MaxValue - 1);
        string? trackedError = PreparationError(() => access.Invoke(actual, "SolveAdaptiveSupportTracked", full));
        string? oldError = PreparationError(() => access.Invoke(reference, "SolveAdaptiveSupport", full));
        Check("tracking-generation-overflow-order", trackedError == nameof(OverflowException) && trackedError == oldError && Same()
            && !access.Get<bool>(actual, "adaptiveSupportVelocityTrackingValid") && TouchedCount() == 0); overflow++;
        // Restore the cold trial boundary, not the partially changed gates.
        foreach (var world in new[] { actual, reference }) access.Invoke(world, "BeginAdaptiveSupport");
        Call("tracking-after-error-cold-copy", full, 0, count); lifecycle++;
        // Load has no tracking receipt or private trial snapshot authority.
        var loaded = RiceGrainWorld.Load(authority);
        Check("tracking-load-cold", !access.Get<bool>(loaded, "adaptiveSupportVelocityTrackingValid")
            && access.Get<ulong[]>(loaded, "adaptiveSupportVelocityTouched").All(x => x == 0)
            && loaded.Save().AsSpan().SequenceEqual(authority)); lifecycle++;

        // Preserve old CCD: it never establishes an Adaptive tracking receipt.
        var ccd = new RiceGrainWorld(2, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64);
        object ccdRow = Row(0, 1, GrainVector.UnitX);
        access.Invoke(ccd, "ApplySphereNormal", ccdRow, new GrainScalar(1));
        Check("tracking-old-ccd-no-work", access.Get<long>(ccd, "adaptiveSupportVelocityBodyChecks") == 0
            && access.Get<long>(ccd, "adaptiveSupportVelocityCopyBodies") == 0
            && access.Get<long>(ccd, "adaptiveSupportVelocityTrackedCalls") == 0
            && !access.Get<bool>(ccd, "adaptiveSupportVelocityTrackingValid"));
        var support = RunAdaptiveSupportFixture(); Check("tracking-existing-full-row-reference", support.Passed);
        var report = new RiceAdaptiveSupportTrackingFixtureReport(failures.Count == 0,
            "Touched-vs-full Body comparison/snapshot with identical canonical support and partial checked state; no timing claim.",
            calls, cancellation, lifecycle, overflow, partial,
            access.Get<long>(reference, "adaptiveSupportVelocityBodyChecks"), access.Get<long>(actual, "adaptiveSupportVelocityBodyChecks"),
            access.Get<long>(reference, "adaptiveSupportVelocityCopyBodies"), access.Get<long>(actual, "adaptiveSupportVelocityCopyBodies"),
            support, failures.ToArray());
        string json = JsonSerializer.Serialize(report, RiceSupportTrackingJson.Default.RiceAdaptiveSupportTrackingFixtureReport);
        File.WriteAllText(Path.Combine(output, "support-tracking-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }
}
