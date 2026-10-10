using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private static BatchedRigidWorld FreshQualityWorld(Fixture fixture, bool legacy)
    {
        var world = StageWorld(fixture, ScheduleSettings()); world.SetLegacyFreshQualityForProbe(legacy); return world;
    }
    private static BatchedSolverStatistics FreshQualityComparable(BatchedSolverStatistics statistics, bool restart = false) =>
        restart ? statistics with { ScheduledJobCount = 0, ScheduleReused = false }
            : statistics with { ScheduledJobCount = 0 };
    private static void FreshQualityTrace(IncrementalHash trace, ReadOnlySpan<RigidContact> contacts)
    {
        void Append(ulong value)
        {
            Span<byte> bytes = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(bytes, value); trace.AppendData(bytes);
        }
        Append((ulong)contacts.Length);
        foreach (var contact in contacts)
        {
            Append(contact.BodyA); Append(contact.BodyB); Append(contact.FeatureId); Append(contact.ChildA); Append(contact.ChildB);
            Append(unchecked((ulong)contact.Point.XRaw)); Append(unchecked((ulong)contact.Point.YRaw)); Append(unchecked((ulong)contact.Point.ZRaw));
            Append(unchecked((ulong)contact.Normal.XRaw)); Append(unchecked((ulong)contact.Normal.YRaw)); Append(unchecked((ulong)contact.Normal.ZRaw));
            Append(unchecked((ulong)contact.PenetrationRaw));
        }
    }
    private static void WriteFreshQualityWork(Utf8JsonWriter writer, BatchedFreshQualityWork work)
    {
        writer.WriteBoolean("legacy", work.Legacy); writer.WriteNumber("candidatePairs", work.CandidatePairs);
        writer.WriteNumber("excludedPairs", work.ExcludedPairs); writer.WriteNumber("boxBoxPairs", work.BoxBoxPairs);
        writer.WriteNumber("genericPairs", work.GenericPairs); writer.WriteNumber("boxPlanePairs", work.BoxPlanePairs);
        writer.WriteNumber("genericPlanePairs", work.GenericPlanePairs); writer.WriteNumber("preparedBoxes", work.PreparedBoxes);
        writer.WriteNumber("contactCount", work.ContactCount);
    }
    private static void FreshQualityCounters(BatchedRigidWorld world)
    {
        var statistics = world.LastStatistics;
        Require(statistics.Substeps == 1 && statistics.VelocityIterations == 8 && statistics.SolverNarrowphasePasses == 1
            && statistics.QualityNarrowphasePasses == 1 && statistics.NarrowphasePasses == 2 && statistics.BroadphaseBuilds == 2,
            "fresh-quality-existing-budget-and-independent-final-pass");
        var work = world.FreshQualityWorkForProbe;
        if (!work.Legacy)
            Require(work.ExcludedPairs + work.BoxBoxPairs + work.GenericPairs == work.CandidatePairs
                && work.PreparedBoxes <= statistics.BodyCount && work.ContactCount >= 0,
                "fresh-quality-actual-final-work-accounting");
    }
    private static void VerifyFreshQualityBoundaries(Utf8JsonWriter writer)
    {
        int cases = 0, boxPairs = 0, boxPlanes = 0;
        using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        writer.WriteStartArray("cases");
        try { foreach (bool geometryOwned in new[] { false, true }) foreach (long gap in new[] { -1L, 0L, 63L, 64L, 65L, 66L })
        {
            var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            var a = RigidShapeMassProperties.CreateBody(13, 2 * S, geometry, new(0, S / 8 + gap, 0), isStatic: true);
            var b = RigidShapeMassProperties.CreateBody(2, 3 * S, geometry, new(S / 4 + gap, S / 8 + gap, 0));
            if (!geometryOwned) { a = a with { Geometry = null }; b = b with { Geometry = null }; }
            var fixture = new Fixture("fresh-quality-boundary", [a, b], [new(1, new(0, S + 1, 0), 0)], [], default, [], 0);
            var old = FreshQualityWorld(fixture, true); var current = FreshQualityWorld(fixture, false);
            old.Step(); current.Step();
            var expected = old.FreshQualityContactsForProbe; var actual = current.FreshQualityContactsForProbe;
            Require(expected.AsSpan().SequenceEqual(actual) && old.Save().AsSpan().SequenceEqual(current.Save())
                && old.LastStatistics == current.LastStatistics, "fresh-quality-full-contact-fields-and-boundary-authority-exact");
            FreshQualityCounters(current); FreshQualityTrace(trace, actual);
            var work = current.FreshQualityWorkForProbe; boxPairs += work.BoxBoxPairs; boxPlanes += work.BoxPlanePairs;
            writer.WriteStartObject(); writer.WriteBoolean("geometryOwned", geometryOwned); writer.WriteNumber("initialGapRaw", gap);
            WriteFreshQualityWork(writer, work); writer.WriteString("status", "passed"); writer.WriteEndObject(); cases++;
        } }
        finally { writer.WriteEndArray(); }
        Require(boxPairs > 0 && boxPlanes > 0, "fresh-quality-both-current-pose-box-kernels-observed");
        writer.WriteNumber("comparedCases", cases); writer.WriteString("completeContactTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset()));
    }

    internal static bool VerifyFreshQualityStages(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        writer.WriteStartObject("focusedCurrentPoseBoundaries");
        try { VerifyFreshQualityBoundaries(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject(); writer.WriteStartArray("fixtures");
        foreach (var test in new[] { (Fixture: Make("dense64"), Ticks: 16), (Fixture: ScheduleMixedFixture(), Ticks: 8), (Fixture: Make("ragdoll4"), Ticks: 8) })
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, ScheduleSettings(), 4); writer.WriteNumber("ticks", test.Ticks);
            if (!passed) { writer.WriteString("status", "not-run"); writer.WriteEndObject(); continue; }
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var old = FreshQualityWorld(test.Fixture, true); var current = FreshQualityWorld(test.Fixture, false);
                byte[] initial = old.Save(); Require(initial.AsSpan().SequenceEqual(current.Save()), "fresh-quality-initial-authority-exact");
                var saves = new byte[test.Ticks][]; var statistics = new BatchedSolverStatistics[test.Ticks];
                using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); int totalBoxPairs = 0, totalBoxPlanes = 0, totalGenericPairs = 0;
                writer.WriteStartArray("freshFinalWorkTicks");
                try { for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); old.StepJobs(scheduler, input); current.StepJobs(scheduler, input);
                    saves[tick] = old.Save(); statistics[tick] = old.LastStatistics;
                    Require(saves[tick].AsSpan().SequenceEqual(current.Save()) && statistics[tick] == current.LastStatistics,
                        "fresh-quality-every-complete-save-and-all-public-statistics-exact");
                    var expected = old.FreshQualityContactsForProbe; var actual = current.FreshQualityContactsForProbe;
                    Require(expected.AsSpan().SequenceEqual(actual), "fresh-quality-every-current-pose-complete-contact-field-exact");
                    FreshQualityTrace(trace, actual); FreshQualityCounters(current);
                    var quality = Inspect(test.Fixture, current.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "fresh-quality-independent-generic-quality");
                    var work = current.FreshQualityWorkForProbe; totalBoxPairs += work.BoxBoxPairs; totalBoxPlanes += work.BoxPlanePairs; totalGenericPairs += work.GenericPairs;
                    writer.WriteStartObject(); writer.WriteNumber("tick", tick + 1); WriteFreshQualityWork(writer, work); writer.WriteEndObject(); completed++; compared++;
                } }
                finally { writer.WriteEndArray(); }
                if (test.Fixture.Name == "dense64")
                {
                    Require(totalBoxPairs > 0 && totalBoxPlanes > 0, "fresh-quality-dense-both-box-targets-observed");
                    foreach (int workers in new[] { 1, 2 })
                    {
                        using var worker = new JobScheduler(workers); var alternative = FreshQualityWorld(test.Fixture, false);
                        for (int tick = 0; tick < 4; tick++)
                        {
                            alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick));
                            Require(saves[tick].AsSpan().SequenceEqual(alternative.Save())
                                && FreshQualityComparable(statistics[tick]) == FreshQualityComparable(alternative.LastStatistics), "fresh-quality-workers1-2-exact"); workerCompared++;
                        }
                    }
                }
                if (test.Fixture.Name is "dense64" or "schedule-rotated-mixed-pairs")
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); loaded.SetLegacyFreshQualityForProbe(false);
                    var fork = loaded.Fork(); fork.SetLegacyFreshQualityForProbe(false);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); var input = BodyAccessInput(test.Fixture, tick); loaded.StepJobs(scheduler, input);
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "fresh-quality-independent-fork-owner"); fork.Step(input);
                        foreach (var owner in new[] { loaded, fork })
                            Require(saves[tick].AsSpan().SequenceEqual(owner.Save())
                                && FreshQualityComparable(statistics[tick], true) == FreshQualityComparable(owner.LastStatistics, true), "fresh-quality-load-fork-full-suffix"); suffixCompared += 2;
                    }
                }
                writer.WriteNumber("actualBoxBoxPairs", totalBoxPairs); writer.WriteNumber("actualBoxPlanePairs", totalBoxPlanes); writer.WriteNumber("actualGenericPairs", totalGenericPairs);
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves));
                writer.WriteString("completeFreshContactTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset())); writer.WriteString("finalSaveSha256", Hash(current.Save()));
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedCompleteSaves", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure);
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("freshFinalCapacityFailureDrainAndRetry");
        if (passed) try { VerifyFreshQualityFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaves", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("scope", "Fresh final current-pose Box/Box and Box/Plane use their own prepared poses and sequential workspace. Existing final Sync/PairsBounded, exact candidate order, exclusions, full fields and stable complete-key tie ordering remain. Solver candidate/contact/warm state is never the final quality proof. Twelve small raw/Geometry boundary worlds and focused dense16/mixed8/ragdoll8 compare complete fresh contacts, Save and every public statistic. Jobs1/2 exclude only job count; restart/serial suffix excludes job count and derived ScheduleReused. No previous bulk kernel suite or energy gate rerun, new numerical settings, Speculative mode, CCD/Sleep or stable64Hz certification.");
        return passed;
    }

    private static void VerifyFreshQualityFailure(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("variants");
        try { foreach (bool legacy in new[] { true, false })
        {
            writer.WriteStartObject(); writer.WriteString("freshQuality", legacy ? "LegacyArrays" : "PreparedBoxScratch");
            try
            {
                var fixture = Make("dense64"); using var scheduler = new JobScheduler(4); var world = FreshQualityWorld(fixture, legacy);
                byte[] held = world.Save(); var statistics = world.LastStatistics; world.SetFreshQualityContactLimitForProbe(0);
                string? failure = null; try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
                Require(failure == "SHAPE_CONTACT_COUNT" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()),
                    "fresh-quality-after-solver-capacity-failure-complete-authority-held");
                var work = world.FreshQualityWorkForProbe;
                if (!legacy) Require(work.BoxBoxPairs > 0 && work.PreparedBoxes > 0, "fresh-quality-real-current-pose-box-work-before-failed-final-capacity");
                int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete();
                Require(completed == 1, "fresh-quality-final-failure-drained-scheduler-reusable");
                world.SetFreshQualityContactLimitForProbe(BatchedRigidWorld.MaximumContacts);
                var reference = BatchedRigidWorld.Load(held); reference.SetLegacyFreshQualityForProbe(!legacy);
                world.StepJobs(scheduler); reference.Step();
                Require(world.Save().AsSpan().SequenceEqual(reference.Save())
                    && FreshQualityComparable(world.LastStatistics, true) == FreshQualityComparable(reference.LastStatistics, true)
                    && world.FreshQualityContactsForProbe.AsSpan().SequenceEqual(reference.FreshQualityContactsForProbe),
                    "fresh-quality-failed-scratch-count-discarded-opposite-serial-retry-exact");
                writer.WriteString("observedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed);
                writer.WriteStartObject("rejectedFinalWork"); WriteFreshQualityWork(writer, work); writer.WriteEndObject();
                writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save())); writer.WriteString("status", "passed");
            }
            finally { writer.WriteEndObject(); }
        } }
        finally { writer.WriteEndArray(); }
    }

    internal static bool CostFreshQualityStages(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured);
        writer.WriteNumber("separateProfileTicks", 8); WriteSurfaceSettings(writer, ScheduleSettings(), 4);
        foreach (bool profile in new[] { false, true })
        {
            writer.WriteStartArray(profile ? "separateProfileWindows" : "pairedWindows");
            if (passed) foreach (string name in new[] { "dense64", "ragdoll4" })
            {
                writer.WriteStartObject(); writer.WriteString("fixture", name); string? failure = null;
                try { FreshQualityCostWindow(writer, Make(name), profile); } catch (Exception error) { passed = false; failure = Error(error); }
                writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
            }
            writer.WriteEndArray();
        }
        writer.WriteString("scope", "No verification gate rerun. Same product and existing selected1x8 budget, paired LegacyArrays/PreparedBoxScratch warm16/measure16, alternating precedence, naturalGC and exact all-thread allocation queries outside Step clocks. Save/getters/full-contact comparisons/quality/JSON are outside all timed windows. Opposite-mode serial replay validates every measured public statistic except actual job count and exact final complete Save/contact fields with generic fresh quality at every measured Tick. Separate paired warm16/profile8; fresh diagnostics count only the actual final build. No timing-based quality selection or stable64Hz/host/512ragdoll claim.");
        return passed;
    }

    private static void FreshQualityCostWindow(Utf8JsonWriter writer, Fixture fixture, bool profile)
    {
        using var scheduler = new JobScheduler(4); BatchedRigidWorld[] worlds = [FreshQualityWorld(fixture, true), FreshQualityWorld(fixture, false)];
        var samples = new[] { new List<Sample>(Measured), new List<Sample>(Measured) };
        var statistics = new[] { new List<BatchedSolverStatistics>(Measured), new List<BatchedSolverStatistics>(Measured) };
        var diagnostics = new[] { new List<BatchedFreshQualityWork>(Measured), new List<BatchedFreshQualityWork>(Measured) };
        var phases = new[] { new List<double[]>(8), new List<double[]>(8) }; int measured = profile ? 8 : Measured;
        _ = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp()).TotalMilliseconds;
        for (int tick = 0; tick < Warm; tick++)
        { int first = tick & 1; worlds[first].StepJobs(scheduler, BodyAccessInput(fixture, tick)); worlds[1 - first].StepJobs(scheduler, BodyAccessInput(fixture, tick)); }
        if (profile) foreach (var world in worlds) world.EnablePhaseClockForProbe();
        for (int index = 0; index < measured; index++)
        {
            int tick = Warm + index, first = index & 1;
            for (int order = 0; order < 2; order++)
            {
                int variant = order == 0 ? first : 1 - first; var world = worlds[variant]; var input = BodyAccessInput(fixture, tick);
                long bytes = profile ? 0 : GC.GetTotalAllocatedBytes(true); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2);
                long clock = Stopwatch.GetTimestamp(); world.StepJobs(scheduler, input); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                long allocated = profile ? 0 : GC.GetTotalAllocatedBytes(true) - bytes;
                samples[variant].Add(new(elapsed, allocated, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                if (profile)
                {
                    var phaseClock = world.PhaseClockForProbe!; var row = new double[9]; row[0] = phaseClock.TotalMilliseconds;
                    foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) row[(int)phase + 1] = phaseClock.Milliseconds(phase); phases[variant].Add(row);
                }
            }
            for (int variant = 0; variant < 2; variant++)
            { FreshQualityCounters(worlds[variant]); statistics[variant].Add(worlds[variant].LastStatistics); diagnostics[variant].Add(worlds[variant].FreshQualityWorkForProbe); }
        }
        writer.WriteStartArray("variants");
        try { for (int variant = 0; variant < 2; variant++)
        {
            byte[] final = worlds[variant].Save(); var replay = FreshQualityWorld(fixture, variant != 0); Quality maximum = default;
            for (int tick = 0; tick < Warm + measured; tick++)
            {
                replay.Step(BodyAccessInput(fixture, tick)); if (tick < Warm) continue;
                var quality = Inspect(fixture, replay.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "fresh-quality-cost-independent-every-measured-quality");
                Require(FreshQualityComparable(statistics[variant][tick - Warm]) == FreshQualityComparable(replay.LastStatistics),
                    "fresh-quality-cost-opposite-comparison-serial-every-measured-statistic");
            }
            Require(final.AsSpan().SequenceEqual(replay.Save()), "fresh-quality-cost-opposite-comparison-complete-final-save");
            var finalContacts = worlds[variant].FreshQualityContactsForProbe;
            Require(finalContacts.AsSpan().SequenceEqual(replay.FreshQualityContactsForProbe), "fresh-quality-cost-opposite-complete-final-contact-fields");
            using var finalTrace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); FreshQualityTrace(finalTrace, finalContacts);
            writer.WriteStartObject(); writer.WriteString("freshQuality", variant == 0 ? "LegacyArrays" : "PreparedBoxScratch");
            writer.WriteString("completeFinalContactTraceSha256", Convert.ToHexStringLower(finalTrace.GetHashAndReset()));
            var times = samples[variant].Select(sample => sample.Milliseconds).Order().ToArray();
            writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(times.Length - 1) / 2]);
            writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * times.Length) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
            writer.WriteNumber("untimedMeasuredQualityTicks", measured); WriteQuality(writer, maximum); writer.WriteString("finalSaveSha256", Hash(final));
            if (!profile)
            {
                long allocation = samples[variant].Sum(sample => sample.Bytes); writer.WriteNumber("allThreadAllocatedBytes", allocation);
                writer.WriteNumber("allocatedBytesPerTick", (double)allocation / measured); writer.WriteStartArray("collections");
                writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen0)); writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen1));
                writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen2)); writer.WriteEndArray();
            }
            writer.WriteStartArray("ticks"); for (int index = 0; index < measured; index++)
            {
                var sample = samples[variant][index]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + index + 1); writer.WriteNumberValue(sample.Milliseconds);
                writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteStartArray("measuredStatistics"); foreach (var row in statistics[variant])
            { writer.WriteStartObject(); WriteBudgetStatistics(writer, row); writer.WriteEndObject(); } writer.WriteEndArray();
            if (variant == 0) writer.WriteNull("actualFreshBoxBoxPairs"); else writer.WriteNumber("actualFreshBoxBoxPairs", diagnostics[variant].Sum(row => row.BoxBoxPairs));
            if (variant == 0) writer.WriteNull("actualFreshBoxPlanePairs"); else writer.WriteNumber("actualFreshBoxPlanePairs", diagnostics[variant].Sum(row => row.BoxPlanePairs));
            if (variant == 0) writer.WriteNull("actualFreshGenericPairs"); else writer.WriteNumber("actualFreshGenericPairs", diagnostics[variant].Sum(row => row.GenericPairs));
            writer.WriteStartArray("lastFreshFinalWorkTicks"); foreach (var row in diagnostics[variant])
            { writer.WriteStartObject(); WriteFreshQualityWork(writer, row); writer.WriteEndObject(); } writer.WriteEndArray();
            if (profile)
            {
                writer.WriteNumber("meanPhaseClockTotalMilliseconds", phases[variant].Average(row => row[0])); writer.WriteStartObject("meanPhaseMilliseconds");
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phases[variant].Average(row => row[(int)phase + 1]));
                writer.WriteEndObject(); writer.WriteStartArray("phaseTicks"); foreach (var row in phases[variant])
                { writer.WriteStartArray(); foreach (double milliseconds in row) writer.WriteNumberValue(milliseconds); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            writer.WriteString("status", "passed"); writer.WriteEndObject();
        } }
        finally { writer.WriteEndArray(); }
        writer.WriteString("executionOrder", "Legacy first on even measured indices; prepared scratch first on odd. Warmup alternates identically.");
    }
}
