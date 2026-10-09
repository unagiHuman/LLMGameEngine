using System.Diagnostics;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record BodyAccessCase(Fixture Fixture, BatchedSolverSettings Settings, int Ticks,
        bool ForceFallback = false);
    private static BatchedRigidWorld BodyAccessWorld(BodyAccessCase test, bool legacy)
    {
        var world = StageWorld(test.Fixture, test.Settings);
        ConfigureBodyAccess(world, legacy, test.ForceFallback);
        return world;
    }
    private static void ConfigureBodyAccess(BatchedRigidWorld world, bool legacy, bool fallback)
    {
        world.SetLegacySurfaceBodyAccessForProbe(legacy);
        if (fallback) world.ForceSurfaceFallbackForProbe();
    }
    private static Fixture StaticSurfaceFixture(bool staticFirst, bool spheres)
    {
        uint floorId = staticFirst ? 1u : 1000u;
        var floor = RigidShapeMassProperties.CreateBody(floorId, S, RigidGeometry.Box(new(4 * S, S / 8, 2 * S)), new(0, -S / 8, 0), isStatic: true);
        var bodies = new List<ContactBody> { floor };
        for (int i = 0; i < 32; i++)
        {
            var shape = spheres ? RigidGeometry.Sphere(S / 8) : RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            bodies.Add(RigidShapeMassProperties.CreateBody((uint)i + (staticFirst ? 2u : 1u), S, shape,
                new((i % 8 - 4) * S / 2, S / 8 - S / 2048, (i / 8 - 2) * S / 2), new(S / 8, 0, S / 16)));
        }
        return new("static-" + (staticFirst ? "a" : "b") + (spheres ? "-single-point" : "-multiple-points"),
            bodies.ToArray(), [], [], new(0, -2 * S, 0), Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray(), 0);
    }
    private static bool SameBodyAccessStatistics(BatchedSolverStatistics a, BatchedSolverStatistics b) =>
        (a with { ScheduledJobCount = 0 }) == (b with { ScheduledJobCount = 0 });
    private static BodyImpulse[] BodyAccessInput(Fixture fixture, int tick) => tick < fixture.Inputs.Length ? fixture.Inputs[tick] : [];

    private static bool VerifyBodyAccess(Utf8JsonWriter writer)
    {
        var tests = new List<BodyAccessCase>();
        foreach (string name in new[] { "dense64", "ragdoll4", "surface-stack", "surface-sliding-box", "surface-spinning-box", "rest-box-min" })
            tests.Add(new(SurfaceFixture(name), SurfaceSettings(), name == "dense64" ? 32 : name is "ragdoll4" or "surface-stack" ? 16 : 8));
        foreach (string name in new[] { "manifold-mixed-pairs", "surface-separated-no-friction" })
            tests.Add(new(SurfaceFixture(name), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 8));
        foreach (bool first in new[] { true, false }) foreach (bool spheres in new[] { true, false })
            tests.Add(new(StaticSurfaceFixture(first, spheres), SurfaceSettings(), 8));
        tests.Add(new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(), 8, true));
        tests.Add(new(ManifoldFixture("manifold-rotation-fallback"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 1));
        tests.Add(new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 8));
        int compared = 0, workerCompared = 0, suffixCompared = 0; bool passed = true;
        writer.WriteStartArray("fixtures");
        foreach (var test in tests)
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, test.Settings, 4);
            writer.WriteBoolean("forcedPreparedFrictionFallback", test.ForceFallback); writer.WriteNumber("ticks", test.Ticks);
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4);
                var old = BodyAccessWorld(test, true); var current = BodyAccessWorld(test, false);
                byte[] initial = old.Save(); Require(initial.AsSpan().SequenceEqual(current.Save()), "body-access-initial-authority");
                var saves = new byte[test.Ticks][]; var stats = new BatchedSolverStatistics[test.Ticks];
                int fallbackSteps = 0, frictionFallbacks = 0, maxJobs = 0, maxFeatures = 0;
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); old.Step(input); current.StepJobs(scheduler, input);
                    saves[tick] = old.Save(); stats[tick] = old.LastStatistics;
                    Require(saves[tick].AsSpan().SequenceEqual(current.Save()) && SameBodyAccessStatistics(stats[tick], current.LastStatistics), "body-access-full-save-and-statistics-tick" + (tick + 1));
                    var quality = Inspect(test.Fixture, current.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "body-access-fresh-quality");
                    if (test.Fixture.Name == "rest-box-min") Require(quality.Contact <= S / 1024, "body-access-small-support-unchanged-bound");
                    fallbackSteps += stats[tick].ManifoldFallbackCount; frictionFallbacks += stats[tick].SurfaceFrictionFallbackCount;
                    maxJobs = Math.Max(maxJobs, current.LastStatistics.ScheduledJobCount); maxFeatures = Math.Max(maxFeatures, stats[tick].ContactCount);
                    completed++; compared++;
                }
                if (test.ForceFallback) Require(frictionFallbacks > 0, "body-access-actual-local-coordinate-fallback-exercised");
                if (test.Fixture.Name == "manifold-rotation-fallback") Require(fallbackSteps == 1, "body-access-real-speculative-reset-retry");
                if (test.Fixture.Name.StartsWith("static-", StringComparison.Ordinal))
                {
                    Require(maxJobs > 0 && maxFeatures >= 32, "body-access-shared-static-in-real-job-ranges");
                    Require(test.Fixture.Name.EndsWith("single-point", StringComparison.Ordinal) ? maxFeatures == 32 : maxFeatures > 32, "body-access-static-point-count-observed");
                    var after = current.Bodies; var before = test.Fixture.Bodies.Single(b => b.IsStatic);
                    Require(after.Single(b => b.IsStatic) == before, "body-access-static-body-never-written");
                }
                if (test.Fixture.Name == "dense64")
                    foreach (int workers in new[] { 1, 2 })
                    {
                        using var worker = new JobScheduler(workers); var alternative = BodyAccessWorld(test, false);
                        for (int tick = 0; tick < test.Ticks; tick++)
                        { alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick)); Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()), "body-access-worker-count-full-save"); workerCompared++; }
                    }
                if (test.Ticks >= 8)
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); ConfigureBodyAccess(loaded, false, test.ForceFallback);
                    var fork = loaded.Fork(); ConfigureBodyAccess(fork, false, test.ForceFallback);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "body-access-fork-owner-independent");
                        fork.Step(BodyAccessInput(test.Fixture, tick)); Require(saves[tick].AsSpan().SequenceEqual(loaded.Save()) && saves[tick].AsSpan().SequenceEqual(fork.Save()), "body-access-load-fork-exact-suffix"); suffixCompared += 2;
                    }
                }
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves));
                writer.WriteString("finalSha256", Hash(current.Save())); writer.WriteNumber("maximumScheduledJobs", maxJobs);
                writer.WriteNumber("maximumContactFeatures", maxFeatures);
                writer.WriteNumber("actualManifoldFallbacks", fallbackSteps); writer.WriteNumber("actualSurfaceFrictionFallbacks", frictionFallbacks);
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedCompleteSaves", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure);
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
            if (failure is not null) break;
        }
        writer.WriteEndArray(); writer.WriteStartObject("lateFailureDrainAndRetry");
        try { Require(passed, "body-access-fixtures-before-failure-check"); VerifySurfaceFailure(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaves", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("scope", "Differential change only: same prepared rows, Q32 operations and row order. Legacy serial vs local Jobs4 complete Save+deterministic statistics every Tick; dense additionally Jobs1/2. Static A/B in actual parallel ranges, one/multiple feature points, coupled/twist, positive-gap normal-only scatter, Speculative reset/retry, forced actual prepared coordinate fallback, Point control, Load/Fork and held late failure. No repeat of prior math/codec/full Surface suites; same fixed quality bounds, no long-term or64Hz claim.");
        return passed;
    }

    private static bool CostBodyAccess(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "ragdoll4" })
        foreach (bool legacy in new[] { true, false })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("bodyAccess", legacy ? "LegacyRows" : "LocalSurface");
            var test = new BodyAccessCase(Make(name), SurfaceSettings(), Ticks); var samples = new List<Sample>(); string? failure = null;
            try
            {
                using var scheduler = new JobScheduler(4); var world = BodyAccessWorld(test, legacy);
                for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.StepJobs(scheduler, test.Fixture.Inputs[tick]); double ms = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(ms, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                }
                long allocated = GC.GetTotalAllocatedBytes(true) - allocation; var times = samples.Select(s => s.Milliseconds).Order().ToArray();
                writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteStartArray("collections"); foreach (int n in new[] { GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2 }) writer.WriteNumberValue(n); writer.WriteEndArray();
                byte[] final = world.Save(); var replay = BodyAccessWorld(test, !legacy); Quality maximum = default;
                for (int tick = 0; tick < Ticks; tick++)
                {
                    replay.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                    if (tick >= Warm) { var q = Inspect(test.Fixture, replay.Bodies); Require(Within(q), "body-access-cost-independent-measured-quality"); maximum = MergeQuality(maximum, q); }
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()), "body-access-cost-opposite-access-final-save-exact");
                WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, world.LastStatistics); writer.WriteString("finalSaveSha256", Hash(final));
                writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var s = samples[i]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + i + 1); writer.WriteNumberValue(s.Milliseconds); writer.WriteNumberValue(s.Bytes); writer.WriteNumberValue(s.Gen0); writer.WriteNumberValue(s.Gen1); writer.WriteNumberValue(s.Gen2); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
            if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (bool legacy in new[] { true, false })
        {
            var test = new BodyAccessCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var world = BodyAccessWorld(test, legacy);
            for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
            world.EnablePhaseClockForProbe(); var phaseTotals = new double[8]; double total = 0; writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("bodyAccess", legacy ? "LegacyRows" : "LocalSurface");
            writer.WriteStartArray("ticks");
            for (int tick = Warm; tick < Warm + 8; tick++)
            {
                world.StepJobs(scheduler, test.Fixture.Inputs[tick]); var clock = world.PhaseClockForProbe!; total += clock.TotalMilliseconds;
                writer.WriteStartArray(); writer.WriteNumberValue(tick + 1); writer.WriteNumberValue(clock.TotalMilliseconds);
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) { double ms = clock.Milliseconds(phase); phaseTotals[(int)phase] += ms; writer.WriteNumberValue(ms); }
                writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteNumber("meanTotalMilliseconds", total / 8); writer.WriteStartObject("meanPhaseMilliseconds");
            foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phaseTotals[(int)phase] / 8);
            writer.WriteEndObject(); writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "Same frozen product LegacyRows→LocalSurface, both Surface/Swept/LocalBlocks/Colored Jobs4, warm16/measure16, naturalGC/JIT. Clocks disabled in main cost; per-Tick raw samples and all-thread allocation. Opposite-access exact final replay and independent every measured Tick quality run outside timing. Separate diagnostic warm16/profile8 aggregates include scheduler wait in Solver and fresh final checks in FinalQuality; no pure arithmetic/scheduler attribution or long-term certification.");
        return passed;
    }
}
