using System.Diagnostics;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record PreparationCase(Fixture Fixture, BatchedSolverSettings Settings, int Ticks);
    private sealed record PreparationVariant(string Name, bool LegacyFrames, bool LegacyGraph);
    private static PreparationVariant[] PreparationVariants() => [new("LegacyBoth", true, true), new("LocalFrames", false, true), new("LocalFramesAndFused", false, false)];
    private static void ConfigurePreparationWorld(BatchedRigidWorld world, PreparationVariant variant) =>
        world.SetLegacyPreparationAndJobsForProbe(variant.LegacyFrames, variant.LegacyGraph);
    private static BatchedRigidWorld PreparationWorld(PreparationCase test, PreparationVariant variant)
    {
        var world = StageWorld(test.Fixture, test.Settings); ConfigurePreparationWorld(world, variant); return world;
    }
    private static Fixture PreparationHybridFixture()
    {
        var floor = StaticSurfaceFixture(false, false); var joints = new JointDefinition[16];
        for (int pair = 0; pair < joints.Length; pair++)
            joints[pair] = new((uint)pair + 1, JointKind.BallSocket, (uint)(2 * pair + 1), (uint)(2 * pair + 2),
                new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default);
        return floor with { Name = "preparation-shared-static-hybrid-colors", Joints = joints };
    }
    private static void RequirePreparationHybrid(BatchedSolverStatistics statistics)
    {
        // All32 independent floor manifolds reserve color0. The16 adjacent-pair
        // Ball blocks reserve color1; joint endpoints are excluded from collision.
        Require(statistics.ContactManifoldCount == 32 && statistics.LocalBlockCount == 16 && statistics.ConstraintCount == 48
            && statistics.ColorCount == 2 && statistics.MaximumColorWidth == 32, "preparation-hybrid-actual-wide32-narrow16-colors");
    }

    private static bool VerifyPreparationJobs(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        var variants = PreparationVariants(); var tests = new List<PreparationCase>
        {
            new(Make("dense64"), SurfaceSettings(), 16), new(Make("ragdoll4"), SurfaceSettings(), 16),
            new(SurfaceFixture("surface-spinning-box"), SurfaceSettings(), 8), new(BulkBoxMixedFixture(), SurfaceSettings(), 8),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 8),
            new(ManifoldFixture("manifold-rotation-fallback"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 1),
            new(StaticSurfaceFixture(true, false), SurfaceSettings(), 8), new(StaticSurfaceFixture(false, false), SurfaceSettings(), 8),
            new(PreparationHybridFixture(), SurfaceSettings(), 8)
        };
        writer.WriteStartArray("fixtures");
        foreach (var test in tests)
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, test.Settings, 4); writer.WriteNumber("ticks", test.Ticks);
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var worlds = variants.Select(variant => PreparationWorld(test, variant)).ToArray();
                byte[] initial = worlds[0].Save(); Require(worlds.All(world => initial.AsSpan().SequenceEqual(world.Save())), "preparation-variants-initial-authority");
                var saves = new byte[test.Ticks][]; var statistics = new BatchedSolverStatistics[test.Ticks]; var maximumJobs = new int[variants.Length]; int fallbackSteps = 0;
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick);
                    for (int variant = 0; variant < variants.Length; variant++) worlds[variant].StepJobs(scheduler, input);
                    saves[tick] = worlds[0].Save(); statistics[tick] = worlds[0].LastStatistics;
                    for (int variant = 1; variant < variants.Length; variant++)
                    {
                        Require(saves[tick].AsSpan().SequenceEqual(worlds[variant].Save()) && SameBodyAccessStatistics(statistics[tick], worlds[variant].LastStatistics), "preparation-full-save-and-statistics-" + variants[variant].Name + "-tick" + (tick + 1));
                        compared++;
                    }
                    var quality = Inspect(test.Fixture, worlds[2].Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "preparation-independent-fresh-quality");
                    for (int variant = 0; variant < variants.Length; variant++) maximumJobs[variant] = Math.Max(maximumJobs[variant], worlds[variant].LastStatistics.ScheduledJobCount);
                    fallbackSteps += statistics[tick].ManifoldFallbackCount;
                    if (test.Fixture.Name == "preparation-shared-static-hybrid-colors")
                    {
                        foreach (var world in worlds) RequirePreparationHybrid(world.LastStatistics);
                        Require(worlds[0].LastStatistics.ScheduledJobCount == worlds[1].LastStatistics.ScheduledJobCount
                            && worlds[2].LastStatistics.ScheduledJobCount > 0 && worlds[2].LastStatistics.ScheduledJobCount < worlds[0].LastStatistics.ScheduledJobCount,
                            "preparation-hybrid-real-wide-parallel-narrow-fused-job-reduction");
                    }
                    completed++;
                }
                if (test.Fixture.Name == "manifold-rotation-fallback") Require(fallbackSteps == 1, "preparation-real-speculative-reset-retry");
                foreach (var body in test.Fixture.Bodies.Where(body => body.IsStatic))
                    Require(worlds.All(world => world.Bodies.Single(current => current.State.Definition.Id == body.State.Definition.Id) == body), "preparation-shared-static-body-held");
                if (test.Fixture.Name == "dense64") foreach (int workers in new[] { 1, 2 })
                {
                    using var worker = new JobScheduler(workers); var alternative = PreparationWorld(test, variants[2]);
                    for (int tick = 0; tick < 4; tick++)
                    {
                        alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()) && SameBodyAccessStatistics(statistics[tick], alternative.LastStatistics), "preparation-worker-count-full-save-and-statistics"); workerCompared++;
                    }
                }
                if (test.Ticks >= 8)
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); ConfigurePreparationWorld(loaded, variants[2]);
                    var fork = loaded.Fork(); ConfigurePreparationWorld(fork, variants[2]);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "preparation-fork-independent-owner");
                        fork.Step(BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(loaded.Save()) && saves[tick].AsSpan().SequenceEqual(fork.Save()), "preparation-load-fork-exact-suffix"); suffixCompared += 2;
                    }
                }
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves)); writer.WriteString("finalSha256", Hash(worlds[2].Save()));
                writer.WriteNumber("actualManifoldFallbacks", fallbackSteps); writer.WriteStartObject("maximumScheduledJobs");
                for (int variant = 0; variant < variants.Length; variant++) writer.WriteNumber(variants[variant].Name, maximumJobs[variant]); writer.WriteEndObject();
                if (test.Fixture.Name == "preparation-shared-static-hybrid-colors")
                { writer.WriteNumber("observedWideColorWidth", 32); writer.WriteNumber("observedNarrowColorWidth", 16); }
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedLegacyToBothVariantsTicks", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
            if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartObject("scheduledFailureDrainAndRetry");
        if (passed) try { VerifyPreparationScheduledFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteStartObject("lateFailureDrainAndRetry");
        if (passed) try { VerifySurfaceFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaveAndStatisticsPairs", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("scope", "Differential preparation/Jobs change only. LegacyBoth versus LocalFrames and LocalFramesAndFused complete Save/statistics every Tick, excluding only ScheduledJobCount. Cached conjugate matrices are derived phase state; the same Q32 Transform and canonical order remain. Independent fresh quality, Sphere/Box/Capsule ragdoll, rotating raw/geometry, Surface/Point, shared static A/B, real Speculative rewind, Jobs1/2 short controls and Load/Fork. Hybrid has actual wide32 parallel ranges and narrow16 single range; fused range/finish job reduction is required. Forced first/last-ordinal failures exercise real range catches and canonical color finish, held authority, scheduler drain and retry; this does not certify natural arithmetic overflow. Existing math/codec suites are not repeated; no SIMD, general parallel/long-term/host64Hz claim.");
        return passed;
    }

    private static void VerifyPreparationScheduledFailure(Utf8JsonWriter writer)
    {
        var test = new PreparationCase(PreparationHybridFixture(), SurfaceSettings(), 1); var variants = PreparationVariants();
        writer.WriteStartArray("cases");
        try
        {
        foreach (bool wide in new[] { true, false })
        {
            string? firstCode = null;
            foreach (var variant in new[] { variants[0], variants[2] })
            {
                writer.WriteStartObject(); writer.WriteString("variant", variant.Name); writer.WriteString("colorRange", wide ? "WideParallel" : "NarrowSingleRange");
                try
                {
                using var scheduler = new JobScheduler(4); var world = PreparationWorld(test, variant); byte[] held = world.Save(); var statistics = world.LastStatistics;
                world.SetScheduledFaultColorForProbe(wide ? 17 : 2, wide ? BatchedRigidWorld.MaximumContacts + BatchedRigidWorld.MaximumJoints : 16);
                string? failure = null; try { world.StepJobs(scheduler); } catch (RigidBodyException error) { failure = error.Code; }
                string? expected = world.ScheduledFaultExpectedCodeForProbe; int selectedWidth = world.ScheduledFaultWidthForProbe;
                Require(expected is not null && failure == expected && selectedWidth == (wide ? 32 : 16), "preparation-first-canonical-failure-selected-after-real-color-drain");
                if (firstCode is null) firstCode = failure; else Require(firstCode == failure, "preparation-legacy-and-fused-select-same-first-failure-code");
                Require(world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()), "preparation-scheduled-failed-candidate-complete-authority-held");
                int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete(); Require(completed == 1, "preparation-failed-worker-drain-and-scheduler-reuse");
                world.SetScheduledFaultColorForProbe(0, 0); var reference = PreparationWorld(test, variants[2]); world.StepJobs(scheduler); reference.Step();
                Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "preparation-failed-workspace-discarded-and-retry-complete-save-exact"); RequirePreparationHybrid(world.LastStatistics);
                Require(world.LastStatistics.ScheduledJobCount > 0, "preparation-failed-color-retry-adopts-real-jobs");
                writer.WriteNumber("observedSelectedWidth", selectedWidth); writer.WriteString("observedFirstCanonicalFailure", failure); writer.WriteString("expectedFirstCanonicalFailure", expected);
                writer.WriteNumber("drainProbeCompletedJobs", completed); writer.WriteNumber("retryScheduledJobs", world.LastStatistics.ScheduledJobCount);
                writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save())); writer.WriteString("status", "passed");
                }
                finally { writer.WriteEndObject(); }
            }
        }
        }
        finally { writer.WriteEndArray(); }
        writer.WriteString("failureScope", "Probe injects failures at the selected color's first and last canonical ordinals inside ExecuteScheduledRange; actual catch/FinishScheduledColor selects the first code. Wide color uses independent ranges; narrow color uses old range+finish or fused callback. Complete candidate authority/statistics held, then disable and retry. Retry schedule reuse may differ from a freshly constructed serial reference; only complete authoritative Save is required equal after retry.");
    }

    private static bool CostPreparationJobs(Utf8JsonWriter writer)
    {
        bool passed = true; var variants = PreparationVariants(); writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (var variant in variants)
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("preparationAndJobs", variant.Name);
            var test = new PreparationCase(Make(name), SurfaceSettings(), Ticks); var samples = new List<Sample>(); string? failure = null;
            try
            {
                using var scheduler = new JobScheduler(4); var world = PreparationWorld(test, variant);
                for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.StepJobs(scheduler, test.Fixture.Inputs[tick]); double ms = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(ms, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                }
                long allocated = GC.GetTotalAllocatedBytes(true) - allocation; var times = samples.Select(sample => sample.Milliseconds).Order().ToArray();
                writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteStartArray("collections"); foreach (int n in new[] { GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2 }) writer.WriteNumberValue(n); writer.WriteEndArray();
                byte[] final = world.Save(); var replay = PreparationWorld(test, variant.LegacyFrames ? variants[2] : variants[0]); Quality maximum = default;
                for (int tick = 0; tick < Ticks; tick++)
                {
                    replay.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                    if (tick >= Warm) { var quality = Inspect(test.Fixture, replay.Bodies); Require(Within(quality), "preparation-cost-independent-measured-quality"); maximum = MergeQuality(maximum, quality); }
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()), "preparation-cost-opposite-variant-final-save-exact");
                WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, world.LastStatistics); writer.WriteString("finalSaveSha256", Hash(final));
                writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var sample = samples[i]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + i + 1); writer.WriteNumberValue(sample.Milliseconds); writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (var variant in variants)
        {
            var test = new PreparationCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var world = PreparationWorld(test, variant);
            for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
            world.EnablePhaseClockForProbe(); var phaseTotals = new double[8]; double total = 0; writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("preparationAndJobs", variant.Name); writer.WriteStartArray("ticks");
            for (int tick = Warm; tick < Warm + 8; tick++)
            {
                world.StepJobs(scheduler, test.Fixture.Inputs[tick]); var clock = world.PhaseClockForProbe!; total += clock.TotalMilliseconds;
                writer.WriteStartArray(); writer.WriteNumberValue(tick + 1); writer.WriteNumberValue(clock.TotalMilliseconds);
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) { double ms = clock.Milliseconds(phase); phaseTotals[(int)phase] += ms; writer.WriteNumberValue(ms); } writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteNumber("meanTotalMilliseconds", total / 8); writer.WriteStartObject("meanPhaseMilliseconds");
            foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phaseTotals[(int)phase] / 8);
            writer.WriteEndObject(); writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "Same frozen product LegacyBoth→LocalFrames→LocalFramesAndFused, Surface/Swept/LocalBlocks/Colored Jobs4, scalar prepared Box collision and local Body access unchanged; warm16/measure16 naturalGC/JIT. Main clocks disabled, raw samples/all-thread allocation and actual jobs retained. Opposite-variant replay and independent every measured-Tick quality outside timing. Separate warm16/profile8 diagnosis: ConstraintPreparation includes WarmStart, Solver includes scheduler wait and warm-state finish, FinalQuality remains legacy fresh geometry. Local matrices share exact conjugate Transform inside a phase; single-range colors fuse range/finish callbacks, wide colors and the old graph-budget fallback retain their former structure. No SIMD, pure arithmetic/scheduler attribution or long-term/host64Hz certification.");
        return passed;
    }
}
