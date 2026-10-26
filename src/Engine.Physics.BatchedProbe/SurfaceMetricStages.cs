using System.Diagnostics;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record SurfaceMetricCase(Fixture Fixture, BatchedSolverSettings Settings, int Ticks, bool ForceFallback = false);
    private static string SurfaceMetricName(bool legacy) => legacy ? "LegacySelfMetric" : "ReuseRowDiagonal";
    private static void ConfigureSurfaceMetric(BatchedRigidWorld world, bool legacy, bool fallback)
    {
        world.SetLegacySurfaceDiagonalForProbe(legacy);
        if (fallback) world.ForceSurfaceFallbackForProbe();
    }
    private static BatchedRigidWorld SurfaceMetricWorld(SurfaceMetricCase test, bool legacy)
    {
        var world = StageWorld(test.Fixture, test.Settings); ConfigureSurfaceMetric(world, legacy, test.ForceFallback); return world;
    }
    private static void RequireSurfaceMetricRoute(BatchedRigidWorld old, BatchedRigidWorld current)
    {
        Require(old.SurfaceDiagonalReuseCountForProbe == 0 && current.SurfaceDiagonalLegacyMetricCountForProbe == 0
            && old.SurfaceDiagonalLegacyMetricCountForProbe == current.SurfaceDiagonalReuseCountForProbe,
            "surface-metric-matched-final-prepare-routing");
        if (old.Settings.ContactSolveMode == BatchedContactSolveMode.PointRows)
            Require(old.SurfaceDiagonalLegacyMetricCountForProbe == 0 && current.SurfaceDiagonalReuseCountForProbe == 0,
                "surface-metric-point-no-op-control");
    }
    private static void WriteSurfaceMetricCounters(Utf8JsonWriter writer, BatchedRigidWorld world)
    {
        writer.WriteNumber("finalPrepareDiagonalReuseCount", world.SurfaceDiagonalReuseCountForProbe);
        writer.WriteNumber("finalPrepareLegacySelfMetricCount", world.SurfaceDiagonalLegacyMetricCountForProbe);
    }

    private static bool VerifySurfaceMetric(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        SurfaceMetricCase[] tests = [
            new(Make("dense64"), SurfaceSettings(), 16), new(Make("ragdoll4"), SurfaceSettings(), 8),
            new(SurfaceFixture("surface-spinning-box"), SurfaceSettings(), 4), new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(), 4),
            new(BulkBoxMixedFixture(), SurfaceSettings(), 8), new(StaticSurfaceFixture(true, false), SurfaceSettings(), 4),
            new(StaticSurfaceFixture(false, false), SurfaceSettings(), 4),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 4),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(), 4, true),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings() with { SoftnessRaw = 0 }, 4),
            new(ManifoldFixture("manifold-rotation-fallback"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 1)
        ];
        writer.WriteStartArray("fixtures");
        foreach (var test in tests)
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, test.Settings, 4);
            writer.WriteNumber("ticks", test.Ticks); writer.WriteNumber("softnessRaw", test.Settings.SoftnessRaw); writer.WriteBoolean("forcedPreparedFrictionFallback", test.ForceFallback);
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var old = SurfaceMetricWorld(test, true); var current = SurfaceMetricWorld(test, false);
                byte[] initial = old.Save(); Require(initial.AsSpan().SequenceEqual(current.Save()), "surface-metric-initial-authority");
                var saves = new byte[test.Ticks][]; var statistics = new BatchedSolverStatistics[test.Ticks];
                int fallbacks = 0, frictionFallbacks = 0, maximumJobs = 0, maximumFeatures = 0;
                long oldSelfMetric = 0, newReuse = 0;
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); old.StepJobs(scheduler, input); current.StepJobs(scheduler, input);
                    saves[tick] = old.Save(); statistics[tick] = old.LastStatistics;
                    Require(saves[tick].AsSpan().SequenceEqual(current.Save()) && statistics[tick] == current.LastStatistics,
                        "surface-metric-full-save-and-every-statistic-tick" + (tick + 1));
                    RequireSurfaceMetricRoute(old, current); SurfaceCounters(current);
                    oldSelfMetric += old.SurfaceDiagonalLegacyMetricCountForProbe; newReuse += current.SurfaceDiagonalReuseCountForProbe;
                    var quality = Inspect(test.Fixture, current.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "surface-metric-independent-fresh-quality");
                    fallbacks += statistics[tick].ManifoldFallbackCount; frictionFallbacks += statistics[tick].SurfaceFrictionFallbackCount;
                    maximumJobs = Math.Max(maximumJobs, statistics[tick].ScheduledJobCount); maximumFeatures = Math.Max(maximumFeatures, statistics[tick].ContactCount);
                    completed++; compared++;
                }
                if (test.Settings.ContactSolveMode == BatchedContactSolveMode.PointRows)
                    Require(oldSelfMetric == 0 && newReuse == 0, "surface-metric-point-control-no-surface-preparation");
                else if (test.Fixture.Name is not ("ragdoll4" or "manifold-rotation-fallback"))
                    Require(oldSelfMetric > 0 && newReuse > 0, "surface-metric-real-eligible-diagonals-exercised");
                if (test.ForceFallback) Require(frictionFallbacks > 0, "surface-metric-real-prepared-coordinate-fallback-exercised");
                if (test.Fixture.Name == "manifold-rotation-fallback") Require(fallbacks == 1, "surface-metric-real-speculative-reset-retry");
                foreach (var body in test.Fixture.Bodies.Where(body => body.IsStatic))
                    Require(old.Bodies.Single(currentBody => currentBody.State.Definition.Id == body.State.Definition.Id) == body
                        && current.Bodies.Single(currentBody => currentBody.State.Definition.Id == body.State.Definition.Id) == body,
                        "surface-metric-shared-static-body-held");
                if (test.Fixture.Name.StartsWith("static-", StringComparison.Ordinal))
                    Require(maximumJobs > 0 && maximumFeatures > 32, "surface-metric-static-a-b-real-parallel-multiple-features");
                if (test.Fixture.Name == "dense64") foreach (int workers in new[] { 1, 2 })
                {
                    using var worker = new JobScheduler(workers); var alternative = SurfaceMetricWorld(test, false);
                    for (int tick = 0; tick < 4; tick++)
                    {
                        alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()) && statistics[tick] == alternative.LastStatistics,
                            "surface-metric-worker-count-full-save-and-every-statistic"); workerCompared++;
                    }
                }
                if (test.Fixture.Name is "dense64" or "bulk-box-rotated-raw-geometry" || test.ForceFallback)
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(prefix == 0 ? initial : saves[prefix - 1]); ConfigureSurfaceMetric(loaded, false, test.ForceFallback);
                    var fork = loaded.Fork(); ConfigureSurfaceMetric(fork, false, test.ForceFallback);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "surface-metric-fork-independent-owner");
                        fork.Step(BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(loaded.Save()) && saves[tick].AsSpan().SequenceEqual(fork.Save()), "surface-metric-load-fork-complete-save-suffix");
                        Require(loaded.SurfaceDiagonalLegacyMetricCountForProbe == 0 && fork.SurfaceDiagonalLegacyMetricCountForProbe == 0,
                            "surface-metric-load-fork-uses-new-diagonal-route"); suffixCompared += 2;
                    }
                }
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves)); writer.WriteString("finalSha256", Hash(current.Save()));
                writer.WriteNumber("sumOfFinalPrepareLegacySelfMetricCounts", oldSelfMetric); writer.WriteNumber("sumOfFinalPrepareDiagonalReuseCounts", newReuse);
                writer.WriteNumber("maximumScheduledJobs", maximumJobs); writer.WriteNumber("maximumContactFeatures", maximumFeatures);
                writer.WriteNumber("actualManifoldFallbacks", fallbacks); writer.WriteNumber("actualSurfaceFrictionFallbacks", frictionFallbacks);
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedCompleteSaveAndEveryStatisticTicks", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure);
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartObject("lateFailureDrainAndRetry");
        if (passed) try { VerifySurfaceMetricFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaveAndEveryStatisticTicks", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("counterScope", "Diagnostic counters are the accepted solver's last successful Prepare phase only, not a sum of four substeps or abandoned Speculative attempts. Per-fixture sums add this last-phase sample for each completed Tick. Counters are not Save or Statistics authority.");
        writer.WriteString("scope", "Differential surface-diagonal preparation only. LegacySelfMetric versus ReuseRowDiagonal complete Save and every deterministic statistic each Tick including actual ScheduledJobCount. Both retain new local frames/fused narrow Jobs/prepared Box/local surface Body access. Short dense64/ragdoll4, spinning/sliding/rotated raw-geometry, shared static A/B, zero softness, Point no-op, actual prepared coordinate fallback and Speculative reset/retry, dense Jobs1/2 controls, dense/rotated/forced fallback Load/Fork complete suffix and both-variant late bounds held/drain/retry. Independent fresh fixed quality bounds. No whole prior math/codec/Box/Surface suite repetition, crossCPU/long-term/host64Hz claim.");
        return passed;
    }

    private static void VerifySurfaceMetricFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 3 * S), new(S / 8, 0, 0)));
        var test = new SurfaceMetricCase(chain with { Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] }, SurfaceSettings(), 1);
        writer.WriteStartArray("variants");
        try
        {
            foreach (bool legacy in new[] { true, false })
            {
                writer.WriteStartObject(); writer.WriteString("surfaceMetric", SurfaceMetricName(legacy));
                try
                {
                    var world = SurfaceMetricWorld(test, legacy); byte[] held = world.Save(); var statistics = world.LastStatistics;
                    Require(world.Contacts.Length > 1, "surface-metric-failure-has-multiple-features");
                    using var scheduler = new JobScheduler(4); string? failure = null;
                    try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
                    Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()),
                        "surface-metric-late-failed-candidate-complete-authority-held");
                    int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete();
                    Require(completed == 1, "surface-metric-late-failed-workers-drained-scheduler-reused");
                    var reference = BatchedRigidWorld.Load(held); ConfigureSurfaceMetric(reference, !legacy, false);
                    BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)]; world.StepJobs(scheduler, retry); reference.Step(retry);
                    Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "surface-metric-failed-workspace-discarded-opposite-variant-retry-exact"); SurfaceCounters(world);
                    Require(world.LastStatistics.MaximumColorWidth >= 17 && world.LastStatistics.ScheduledJobCount > 0 && world.LastStatistics.ContactManifoldCount > 0,
                        "surface-metric-retry-real-wide-jobs-and-surface");
                    if (legacy) RequireSurfaceMetricRoute(world, reference); else RequireSurfaceMetricRoute(reference, world);
                    writer.WriteString("lateObservedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed);
                    writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save())); WriteSurfaceMetricCounters(writer, world); writer.WriteString("status", "passed");
                }
                finally { writer.WriteEndObject(); }
            }
        }
        finally { writer.WriteEndArray(); }
        writer.WriteString("failureScope", "Both preparation variants fail after solving and retain complete public authority/statistics. Scheduler is reused after drain; retry matches the opposite preparation route's serial complete Save. Retry schedule reuse differs from a fresh serial reference, so derived statistics are not compared for this failure case.");
    }

    private static bool CostSurfaceMetric(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (bool legacy in new[] { true, false })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("surfaceMetric", SurfaceMetricName(legacy));
            var test = new SurfaceMetricCase(Make(name), SurfaceSettings(), Ticks); var samples = new List<Sample>(); string? failure = null;
            try
            {
                using var scheduler = new JobScheduler(4); var world = SurfaceMetricWorld(test, legacy);
                for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long sampledReuse = 0, sampledLegacy = 0;
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.StepJobs(scheduler, test.Fixture.Inputs[tick]); double ms = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(ms, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                    sampledReuse += world.SurfaceDiagonalReuseCountForProbe; sampledLegacy += world.SurfaceDiagonalLegacyMetricCountForProbe;
                }
                long allocated = GC.GetTotalAllocatedBytes(true) - allocation; var times = samples.Select(sample => sample.Milliseconds).Order().ToArray();
                writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteNumber("sumOfMeasuredFinalPrepareDiagonalReuseCounts", sampledReuse); writer.WriteNumber("sumOfMeasuredFinalPrepareLegacySelfMetricCounts", sampledLegacy);
                writer.WriteBoolean("measuredFinalPrepareSamplesHaveNoEligibleSurfaceDiagonals", sampledReuse + sampledLegacy == 0);
                writer.WriteStartArray("collections"); foreach (int n in new[] { GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2 }) writer.WriteNumberValue(n); writer.WriteEndArray();
                byte[] final = world.Save(); var replay = SurfaceMetricWorld(test, !legacy); Quality maximum = default;
                for (int tick = 0; tick < Ticks; tick++)
                {
                    replay.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                    if (tick >= Warm) { var quality = Inspect(test.Fixture, replay.Bodies); Require(Within(quality), "surface-metric-cost-independent-measured-quality"); maximum = MergeQuality(maximum, quality); }
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()) && world.LastStatistics == replay.LastStatistics, "surface-metric-cost-opposite-variant-final-save-and-every-statistic-exact");
                if (legacy) RequireSurfaceMetricRoute(world, replay); else RequireSurfaceMetricRoute(replay, world);
                if (name == "dense64") Require(legacy ? sampledLegacy > 0 && sampledReuse == 0 : sampledReuse > 0 && sampledLegacy == 0, "surface-metric-cost-actual-eligible-diagonal-route");
                WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, world.LastStatistics); WriteSurfaceMetricCounters(writer, world); writer.WriteString("finalSaveSha256", Hash(final));
                writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var sample = samples[i]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + i + 1); writer.WriteNumberValue(sample.Milliseconds); writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (bool legacy in new[] { true, false })
        {
            var test = new SurfaceMetricCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var world = SurfaceMetricWorld(test, legacy);
            for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
            world.EnablePhaseClockForProbe(); var phaseTotals = new double[8]; double total = 0;
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("surfaceMetric", SurfaceMetricName(legacy)); writer.WriteStartArray("ticks");
            for (int tick = Warm; tick < Warm + 8; tick++)
            {
                world.StepJobs(scheduler, test.Fixture.Inputs[tick]); var clock = world.PhaseClockForProbe!; total += clock.TotalMilliseconds;
                writer.WriteStartArray(); writer.WriteNumberValue(tick + 1); writer.WriteNumberValue(clock.TotalMilliseconds);
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) { double ms = clock.Milliseconds(phase); phaseTotals[(int)phase] += ms; writer.WriteNumberValue(ms); } writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteNumber("meanTotalMilliseconds", total / 8); writer.WriteStartObject("meanPhaseMilliseconds");
            foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phaseTotals[(int)phase] / 8);
            writer.WriteEndObject(); WriteSurfaceMetricCounters(writer, world); writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("counterScope", "FinalPrepare counters sample the accepted solver's last successful Prepare phase, not full Tick work. Main window sums add that sample per measured Tick. Counters stay outside Save/Statistics.");
        writer.WriteString("scope", "Same frozen product LegacySelfMetric→ReuseRowDiagonal, both Surface/Swept/LocalBlocks/Colored Jobs4, new local frames/fused Jobs/prepared Box/local Body access retained, warm16/measure16 naturalGC/JIT. Main clocks disabled; raw samples/all-thread allocation/actual counters retained. Opposite-variant exact final Save/statistics replay and independent every measured-Tick quality outside timing. Separate warm16/profile8 diagnosis: ConstraintPreparation includes WarmStart, Solver includes scheduler wait and warm-state finish, FinalQuality remains legacy fresh geometry. Rag4 samples without eligible contact diagonals are a no-op negative control; their time difference cannot establish benefit from diagonal reuse. Exact Q32 row diagonals replace only repeated surface XX/YY self metrics; cross metrics/inverse/fallback stay unchanged. No pure arithmetic attribution, SIMD or long-term/host64Hz certification.");
        return passed;
    }
}
