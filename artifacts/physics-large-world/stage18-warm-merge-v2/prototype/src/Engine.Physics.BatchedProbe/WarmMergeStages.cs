using System.Diagnostics;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record WarmMergeVariant(string Name, bool LegacyContacts, bool LegacySurfaces);
    private static WarmMergeVariant[] WarmMergeVariants() =>
    [
        new("LegacyDictionaries", true, true), new("ContactMerge", false, true), new("ContactAndSurfaceMerge", false, false)
    ];
    private sealed record WarmMergeCase(Fixture Fixture, BatchedSolverSettings Settings, int Ticks, bool ForceFallback = false);
    private static void ConfigureWarmMerge(BatchedRigidWorld world, WarmMergeVariant variant, bool fallback = false)
    {
        world.SetLegacyWarmLookupForProbe(variant.LegacyContacts, variant.LegacySurfaces);
        if (fallback) world.ForceSurfaceFallbackForProbe();
    }
    private static BatchedRigidWorld WarmMergeWorld(WarmMergeCase test, WarmMergeVariant variant)
    {
        var world = StageWorld(test.Fixture, test.Settings); ConfigureWarmMerge(world, variant, test.ForceFallback); return world;
    }
    private static void RequireWarmMergeRoute(BatchedRigidWorld world, WarmMergeVariant variant)
    {
        var d = world.WarmLookupDiagnosticsForProbe;
        Require(variant.LegacyContacts ? d.ContactMergeComparisons == 0 : d.ContactLegacyEntries == 0,
            "warm-merge-contact-lookup-route");
        Require(variant.LegacySurfaces ? d.SurfaceMergeComparisons == 0 : d.SurfaceLegacyEntries == 0,
            "warm-merge-surface-lookup-route");
        if (world.Settings.ContactSolveMode == BatchedContactSolveMode.PointRows)
            Require(d.SurfaceLegacyEntries == 0 && d.SurfaceLookups == 0 && d.SurfaceHits == 0 && d.SurfaceMergeComparisons == 0,
                "warm-merge-point-control-no-surface-lookup");
    }
    private static void RequireWarmMergeMatchingLookups(BatchedWarmLookupDiagnostics expected, BatchedWarmLookupDiagnostics actual)
    {
        Require(expected.ContactLookups == actual.ContactLookups && expected.ContactHits == actual.ContactHits
            && expected.SurfaceLookups == actual.SurfaceLookups && expected.SurfaceHits == actual.SurfaceHits,
            "warm-merge-same-actual-lookup-and-key-match-counts");
    }
    private static BatchedWarmLookupDiagnostics AddWarmMergeDiagnostics(BatchedWarmLookupDiagnostics a, BatchedWarmLookupDiagnostics b) => new(
        checked(a.ContactLegacyEntries + b.ContactLegacyEntries), checked(a.ContactLookups + b.ContactLookups),
        checked(a.ContactHits + b.ContactHits), checked(a.ContactMergeComparisons + b.ContactMergeComparisons),
        checked(a.SurfaceLegacyEntries + b.SurfaceLegacyEntries), checked(a.SurfaceLookups + b.SurfaceLookups),
        checked(a.SurfaceHits + b.SurfaceHits), checked(a.SurfaceMergeComparisons + b.SurfaceMergeComparisons));
    private static void WriteWarmMergeDiagnostics(Utf8JsonWriter writer, BatchedWarmLookupDiagnostics d)
    {
        writer.WriteNumber("contactLegacyEntries", d.ContactLegacyEntries); writer.WriteNumber("contactLookups", d.ContactLookups);
        writer.WriteNumber("contactHits", d.ContactHits); writer.WriteNumber("contactMergeComparisons", d.ContactMergeComparisons);
        writer.WriteNumber("surfaceLegacyEntries", d.SurfaceLegacyEntries); writer.WriteNumber("surfaceLookups", d.SurfaceLookups);
        writer.WriteNumber("surfaceHits", d.SurfaceHits); writer.WriteNumber("surfaceMergeComparisons", d.SurfaceMergeComparisons);
    }

    private static bool VerifyWarmMerge(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        writer.WriteStartObject("preparedWarmTransitions");
        try
        {
            writer.WriteNumber("comparedPreparedTransitionCases", BatchedRigidWorld.VerifyWarmMergeTransitionsForProbe()); writer.WriteString("status", "passed");
        }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject();
        WarmMergeCase[] tests = [
            new(Make("dense64"), SurfaceSettings(), 16), new(Make("ragdoll4"), SurfaceSettings(), 8),
            new(BulkBoxMixedFixture(), SurfaceSettings(), 8), new(StaticSurfaceFixture(true, false), SurfaceSettings(), 4),
            new(StaticSurfaceFixture(false, false), SurfaceSettings(), 4),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 4),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(), 4),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(), 4, true),
            new(ManifoldFixture("manifold-rotation-fallback"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 1),
            new(SurfaceFixture("surface-separated-no-friction"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 4),
            new(SurfaceFixture("manifold-mixed-pairs"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 4)
        ];
        writer.WriteStartArray("fixtures");
        if (passed) foreach (var test in tests)
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, test.Settings, 4);
            writer.WriteNumber("ticks", test.Ticks); writer.WriteBoolean("forcedPreparedFrictionFallback", test.ForceFallback);
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var variants = WarmMergeVariants();
                var worlds = variants.Select(variant => WarmMergeWorld(test, variant)).ToArray();
                byte[] initial = worlds[0].Save(); foreach (var world in worlds) Require(initial.AsSpan().SequenceEqual(world.Save()), "warm-merge-initial-authority");
                var saves = new byte[test.Ticks][]; var statistics = new BatchedSolverStatistics[test.Ticks];
                var sampled = new BatchedWarmLookupDiagnostics[variants.Length]; bool separatedSkipped = false;
                int fallbacks = 0, frictionFallbacks = 0, maximumJobs = 0, maximumFeatures = 0;
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); foreach (var world in worlds) world.StepJobs(scheduler, input);
                    saves[tick] = worlds[0].Save(); statistics[tick] = worlds[0].LastStatistics;
                    for (int variant = 1; variant < worlds.Length; variant++)
                    {
                        Require(saves[tick].AsSpan().SequenceEqual(worlds[variant].Save()) && statistics[tick] == worlds[variant].LastStatistics,
                            "warm-merge-full-save-and-every-statistic-tick" + (tick + 1)); compared++;
                        RequireWarmMergeMatchingLookups(worlds[0].WarmLookupDiagnosticsForProbe, worlds[variant].WarmLookupDiagnosticsForProbe);
                    }
                    for (int variant = 0; variant < worlds.Length; variant++)
                    {
                        SurfaceCounters(worlds[variant]); RequireWarmMergeRoute(worlds[variant], variants[variant]);
                        sampled[variant] = AddWarmMergeDiagnostics(sampled[variant], worlds[variant].WarmLookupDiagnosticsForProbe);
                    }
                    if (test.Fixture.Name == "surface-separated-no-friction" && tick == 0)
                    {
                        var d = worlds[^1].WarmLookupDiagnosticsForProbe;
                        Require(statistics[tick].SpeculativeContactCount > 0 && d.ContactLookups == 0 && d.SurfaceLookups == 0,
                            "warm-merge-positive-gap-rows-skip-contact-and-surface-lookups"); separatedSkipped = true;
                    }
                    var quality = Inspect(test.Fixture, worlds[^1].Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "warm-merge-independent-fresh-quality");
                    fallbacks += statistics[tick].ManifoldFallbackCount; frictionFallbacks += statistics[tick].SurfaceFrictionFallbackCount;
                    maximumJobs = Math.Max(maximumJobs, statistics[tick].ScheduledJobCount); maximumFeatures = Math.Max(maximumFeatures, statistics[tick].ContactCount); completed++;
                }
                if (test.ForceFallback) Require(frictionFallbacks > 0, "warm-merge-real-prepared-coordinate-fallback-exercised");
                if (test.Fixture.Name == "dense64")
                    Require(sampled[0].ContactLegacyEntries > 0 && sampled[0].SurfaceLegacyEntries > 0
                        && sampled[1].ContactMergeComparisons > 0 && sampled[^1].SurfaceMergeComparisons > 0
                        && sampled[^1].ContactHits > 0 && sampled[^1].SurfaceHits > 0, "warm-merge-dense-real-dictionary-and-merge-matches-exercised");
                if (test.Fixture.Name == "manifold-rotation-fallback") Require(fallbacks == 1, "warm-merge-real-speculative-reset-retry");
                foreach (var body in test.Fixture.Bodies.Where(body => body.IsStatic)) foreach (var world in worlds)
                    Require(world.Bodies.Single(currentBody => currentBody.State.Definition.Id == body.State.Definition.Id) == body, "warm-merge-shared-static-body-held");
                if (test.Fixture.Name.StartsWith("static-", StringComparison.Ordinal))
                    Require(maximumJobs > 0 && maximumFeatures > 32, "warm-merge-static-a-b-real-parallel-multiple-features");
                if (test.Fixture.Name == "dense64") foreach (int workers in new[] { 1, 2 })
                {
                    using var worker = new JobScheduler(workers); var alternative = WarmMergeWorld(test, variants[^1]);
                    for (int tick = 0; tick < 4; tick++)
                    {
                        alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()) && statistics[tick] == alternative.LastStatistics,
                            "warm-merge-worker-count-full-save-and-every-statistic"); RequireWarmMergeRoute(alternative, variants[^1]); workerCompared++;
                    }
                }
                if (test.Fixture.Name is "dense64" or "bulk-box-rotated-raw-geometry" || test.ForceFallback)
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(prefix == 0 ? initial : saves[prefix - 1]); ConfigureWarmMerge(loaded, variants[^1], test.ForceFallback);
                    var fork = loaded.Fork(); ConfigureWarmMerge(fork, variants[^1], test.ForceFallback);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "warm-merge-fork-independent-owner"); fork.Step(BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(loaded.Save()) && saves[tick].AsSpan().SequenceEqual(fork.Save()), "warm-merge-load-fork-complete-save-suffix");
                        RequireWarmMergeRoute(loaded, variants[^1]); RequireWarmMergeRoute(fork, variants[^1]); suffixCompared += 2;
                    }
                }
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves)); writer.WriteString("finalSha256", Hash(worlds[^1].Save()));
                writer.WriteNumber("maximumScheduledJobs", maximumJobs); writer.WriteNumber("maximumContactFeatures", maximumFeatures);
                writer.WriteNumber("actualManifoldFallbacks", fallbacks); writer.WriteNumber("actualSurfaceFrictionFallbacks", frictionFallbacks);
                writer.WriteBoolean("positiveGapNoFrictionLookupSkipObserved", separatedSkipped);
                writer.WriteStartArray("sumOfFinalPrepareLookupSamples"); for (int variant = 0; variant < variants.Length; variant++)
                {
                    writer.WriteStartObject(); writer.WriteString("warmLookup", variants[variant].Name); WriteWarmMergeDiagnostics(writer, sampled[variant]); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("completedTicksPerVariant", completed); writer.WriteNumber("comparedCompleteSaveAndEveryStatisticTicks", 2 * completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure);
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartObject("lateFailureDrainAndRetry");
        if (passed) try { VerifyWarmMergeFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaveAndEveryStatisticTicks", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("counterScope", "Diagnostics are the accepted solver's last successful Prepare phase only, not all substeps or rejected/retry work. Per-fixture sums add this sample for each completed Tick. Lookup/key-hit counts must match across variants. Counters are not Save or Statistics authority.");
        writer.WriteString("scope", "Differential warm lookup only: LegacyDictionaries versus ContactMerge and ContactAndSurfaceMerge complete Save and every deterministic statistic each Tick, including actual Jobs. All retain phase-local frames/fused narrow Jobs/surface diagonal reuse/prepared Box/local surface Body access. Short dense/ragdoll/rotated raw-geometry/shared static A/B/Point/sliding/forced coordinate fallback/actual Spec rewind and positive gap/mixed Spec paths. Dense workers1/2 and dense/rotated/fallback Load/Fork suffixes, all-variant late bounds held/drain/retry. Independent fresh fixed quality bounds. No prior whole math/codec/Box/Surface suite repetition, crossCPU/long-term/host64Hz claim.");
        return passed;
    }

    private static void VerifyWarmMergeFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 3 * S), new(S / 8, 0, 0)));
        var test = new WarmMergeCase(chain with { Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] }, SurfaceSettings(), 1);
        writer.WriteStartArray("variants");
        try
        {
            foreach (var variant in WarmMergeVariants())
            {
                writer.WriteStartObject(); writer.WriteString("warmLookup", variant.Name);
                try
                {
                    var world = WarmMergeWorld(test, variant); byte[] held = world.Save(); var statistics = world.LastStatistics;
                    Require(world.Contacts.Length > 1, "warm-merge-failure-has-multiple-features");
                    using var scheduler = new JobScheduler(4); string? failure = null;
                    try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
                    Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()),
                        "warm-merge-late-failed-candidate-complete-authority-held");
                    int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete();
                    Require(completed == 1, "warm-merge-late-failed-workers-drained-scheduler-reused");
                    var opposite = variant.LegacyContacts ? WarmMergeVariants()[^1] : WarmMergeVariants()[0];
                    var reference = BatchedRigidWorld.Load(held); ConfigureWarmMerge(reference, opposite);
                    BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)]; world.StepJobs(scheduler, retry); reference.Step(retry);
                    Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "warm-merge-failed-workspace-discarded-opposite-variant-retry-exact"); SurfaceCounters(world);
                    RequireWarmMergeRoute(world, variant); RequireWarmMergeRoute(reference, opposite); RequireWarmMergeMatchingLookups(world.WarmLookupDiagnosticsForProbe, reference.WarmLookupDiagnosticsForProbe);
                    Require(world.LastStatistics.MaximumColorWidth >= 17 && world.LastStatistics.ScheduledJobCount > 0 && world.LastStatistics.ContactManifoldCount > 0,
                        "warm-merge-retry-real-wide-jobs-and-surface");
                    writer.WriteString("lateObservedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed);
                    writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save())); WriteWarmMergeDiagnostics(writer, world.WarmLookupDiagnosticsForProbe); writer.WriteString("status", "passed");
                }
                finally { writer.WriteEndObject(); }
            }
        }
        finally { writer.WriteEndArray(); }
        writer.WriteString("failureScope", "All three warm variants fail after solving and retain complete public authority/statistics. Scheduler is reused after drain; retry matches the opposite warm route's serial complete Save. Retry schedule reuse differs from a fresh serial reference, so derived statistics are not compared for this failure case.");
    }

    private static bool CostWarmMerge(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (var variant in WarmMergeVariants())
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("warmLookup", variant.Name);
            var test = new WarmMergeCase(Make(name), SurfaceSettings(), Ticks); var samples = new List<Sample>(); string? failure = null;
            try
            {
                using var scheduler = new JobScheduler(4); var world = WarmMergeWorld(test, variant);
                for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                BatchedWarmLookupDiagnostics sampled = default;
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.StepJobs(scheduler, test.Fixture.Inputs[tick]); double ms = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(ms, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                    sampled = AddWarmMergeDiagnostics(sampled, world.WarmLookupDiagnosticsForProbe);
                }
                long allocated = GC.GetTotalAllocatedBytes(true) - allocation; var times = samples.Select(sample => sample.Milliseconds).Order().ToArray();
                writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteStartObject("sumOfMeasuredFinalPrepareLookupSamples"); WriteWarmMergeDiagnostics(writer, sampled); writer.WriteEndObject();
                writer.WriteBoolean("measuredFinalPrepareSamplesHaveNoEligibleWarmLookups", sampled.ContactLookups + sampled.SurfaceLookups == 0);
                writer.WriteStartArray("collections"); foreach (int n in new[] { GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2 }) writer.WriteNumberValue(n); writer.WriteEndArray();
                byte[] final = world.Save(); var opposite = variant.LegacyContacts ? WarmMergeVariants()[^1] : WarmMergeVariants()[0]; var replay = WarmMergeWorld(test, opposite); Quality maximum = default;
                for (int tick = 0; tick < Ticks; tick++)
                {
                    replay.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                    if (tick >= Warm) { var quality = Inspect(test.Fixture, replay.Bodies); Require(Within(quality), "warm-merge-cost-independent-measured-quality"); maximum = MergeQuality(maximum, quality); }
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()) && world.LastStatistics == replay.LastStatistics, "warm-merge-cost-opposite-variant-final-save-and-every-statistic-exact");
                RequireWarmMergeRoute(world, variant); RequireWarmMergeRoute(replay, opposite); RequireWarmMergeMatchingLookups(world.WarmLookupDiagnosticsForProbe, replay.WarmLookupDiagnosticsForProbe);
                if (name == "dense64") Require(sampled.ContactHits > 0 && sampled.SurfaceHits > 0
                    && (variant.LegacyContacts ? sampled.ContactLegacyEntries > 0 && sampled.ContactMergeComparisons == 0 : sampled.ContactLegacyEntries == 0 && sampled.ContactMergeComparisons > 0)
                    && (variant.LegacySurfaces ? sampled.SurfaceLegacyEntries > 0 && sampled.SurfaceMergeComparisons == 0 : sampled.SurfaceLegacyEntries == 0 && sampled.SurfaceMergeComparisons > 0),
                    "warm-merge-cost-real-warm-lookup-routes");
                WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, world.LastStatistics); writer.WriteStartObject("finalPrepareLookups"); WriteWarmMergeDiagnostics(writer, world.WarmLookupDiagnosticsForProbe); writer.WriteEndObject(); writer.WriteString("finalSaveSha256", Hash(final));
                writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var sample = samples[i]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + i + 1); writer.WriteNumberValue(sample.Milliseconds); writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (var variant in WarmMergeVariants())
        {
            var test = new WarmMergeCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var world = WarmMergeWorld(test, variant);
            for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
            world.EnablePhaseClockForProbe(); var phaseTotals = new double[8]; double total = 0;
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("warmLookup", variant.Name); writer.WriteStartArray("ticks");
            for (int tick = Warm; tick < Warm + 8; tick++)
            {
                world.StepJobs(scheduler, test.Fixture.Inputs[tick]); var clock = world.PhaseClockForProbe!; total += clock.TotalMilliseconds;
                writer.WriteStartArray(); writer.WriteNumberValue(tick + 1); writer.WriteNumberValue(clock.TotalMilliseconds);
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) { double ms = clock.Milliseconds(phase); phaseTotals[(int)phase] += ms; writer.WriteNumberValue(ms); } writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteNumber("meanTotalMilliseconds", total / 8); writer.WriteStartObject("meanPhaseMilliseconds");
            foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phaseTotals[(int)phase] / 8);
            writer.WriteEndObject(); RequireWarmMergeRoute(world, variant); writer.WriteStartObject("finalPrepareLookups"); WriteWarmMergeDiagnostics(writer, world.WarmLookupDiagnosticsForProbe); writer.WriteEndObject(); writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteString("counterScope", "FinalPrepare counters sample the accepted solver's last successful Prepare phase, not full Tick work. Main window sums add that sample per measured Tick. Counters stay outside Save/Statistics.");
        writer.WriteString("scope", "Same frozen product LegacyDictionaries→ContactMerge→ContactAndSurfaceMerge, all Surface/Swept/LocalBlocks/Colored Jobs4 with earlier exact optimizations retained, warm16/measure16 naturalGC/JIT. Main clocks disabled; raw samples/all-thread allocation retained. Opposite-variant exact final Save/all-statistics replay and independent every measured-Tick quality outside timing. Separate warm16/profile8 diagnosis: ConstraintPreparation includes WarmStart, Solver includes scheduler wait and warm-state finish, FinalQuality remains legacy fresh geometry. Rag4 without eligible contacts is a no-op negative control. Canonical ascending merge replaces only dictionary warm indexing/lookup, numerical acceptance/order/fallback stay unchanged. No pure arithmetic attribution, SIMD or long-term/host64Hz certification.");
        return passed;
    }
}
