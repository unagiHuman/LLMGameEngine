using System.Diagnostics;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record PreparedReuseCase(string Id, Fixture Fixture, BatchedSolverSettings Settings, int Ticks);
    private readonly record struct PreparedReuseTick(int Tick, string SaveSha256, BatchedSolverStatistics Statistics, Quality? Quality);
    private readonly record struct PreparedReuseSuffix(int Tick, string SaveSha256, BatchedSolverStatistics Loaded, BatchedSolverStatistics Fork);
    private static PreparedReuseCase[] OctagonCostCases()
    {
        var point = SurfaceSettings(BatchedContactSolveMode.PointRows);
        return [new("point-dense64", Make("dense64"), point, Ticks),
            new("point-ragdoll4", Make("ragdoll4"), point, Ticks),
            new("point-dense64-friction0", Make("dense64"), point with { FrictionRaw = 0 }, Ticks)];
    }
    private static void WritePreparedReuseCase(Utf8JsonWriter writer, PreparedReuseCase test)
    {
        writer.WriteString("id", test.Id); StageFixtureFields(writer, test.Fixture);
        WriteSurfaceSettings(writer, test.Settings, 4); writer.WriteNumber("frictionRaw", test.Settings.FrictionRaw);
        writer.WriteNumber("plannedTicks", test.Ticks);
    }
    private static void WritePreparedReuseStatistics(Utf8JsonWriter writer, BatchedSolverStatistics statistics)
    {
        // Existing writers cover all preceding 23 fields; recovery is field 24.
        WriteBudgetStatistics(writer, statistics); writer.WriteNumber("recoveryRetryCount", statistics.RecoveryRetryCount);
    }
    private static void WritePreparedReuseTick(Utf8JsonWriter writer, PreparedReuseTick tick, Sample? sample = null)
    {
        writer.WriteStartObject(); writer.WriteNumber("tick", tick.Tick); writer.WriteString("saveSha256", tick.SaveSha256);
        writer.WriteStartObject("statistics"); WritePreparedReuseStatistics(writer, tick.Statistics); writer.WriteEndObject();
        if (tick.Quality is Quality quality) { writer.WriteStartObject("quality"); WriteQuality(writer, quality); writer.WriteEndObject(); }
        if (sample is Sample measured)
        {
            writer.WriteNumber("milliseconds", measured.Milliseconds); writer.WriteNumber("allocatedBytes", measured.Bytes);
            writer.WriteStartArray("collections"); writer.WriteNumberValue(measured.Gen0); writer.WriteNumberValue(measured.Gen1);
            writer.WriteNumberValue(measured.Gen2); writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }
    private static void PreparedReuseQuality(Quality quality, BatchedSolverStatistics statistics)
    {
        Require(Within(quality), "octagon-independent-fresh-quality");
        Require(statistics.ContactCount >= 0 && statistics.RecoveryRetryCount >= 0, "octagon-actual-contact-and-retry-counts");
    }

    private static bool VerifyOctagonReuse(Utf8JsonWriter writer)
    {
        var tests = new List<PreparedReuseCase>(OctagonCostCases())
        {
            new("point-sliding-box", SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 8),
            new("surface-sliding-box-control", SurfaceFixture("surface-sliding-box"), SurfaceSettings(), 8)
        };
        return VerifyPreparedReuse(writer, tests,
            "PointRows dense64/ragdoll4/friction0 plus short moving-box Point/Surface control; real World paths, existing quality bounds, complete Load/Fork suffix, existing Point late bounds/drain/repaired input and two-sphere exhausted recovery holding. No kernel mirror, old RigidDynamics comparison or whole prior suite.");
    }

    private static bool VerifyPreparedReuse(Utf8JsonWriter writer, IEnumerable<PreparedReuseCase> tests, string scope, bool allowJointOnly = false)
    {
        bool passed = true; writer.WriteNumber("statisticsFieldCount", 24); writer.WriteStartArray("fixtures");
        foreach (var test in tests)
        {
            writer.WriteStartObject(); WritePreparedReuseCase(writer, test);
            var saves = new List<byte[]>(); var ticks = new List<PreparedReuseTick>(); var suffix = new List<PreparedReuseSuffix>();
            string? initialHash = null, failure = null; bool? failedSaveHeld = null, failedStatisticsHeld = null; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var world = StageWorld(test.Fixture, test.Settings);
                byte[] held = world.Save(); initialHash = Hash(held); var previousStatistics = world.LastStatistics;
                Require(held.AsSpan().SequenceEqual(BatchedRigidWorld.Load(held).Save()), "octagon-initial-codec-exact");
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    try { world.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick)); }
                    catch
                    {
                        failedSaveHeld = held.AsSpan().SequenceEqual(world.Save()); failedStatisticsHeld = previousStatistics == world.LastStatistics;
                        throw;
                    }
                    held = world.Save(); previousStatistics = world.LastStatistics; saves.Add(held);
                    ticks.Add(new(tick + 1, Hash(held), previousStatistics, null));
                    var quality = Inspect(test.Fixture, world.Bodies); ticks[^1] = ticks[^1] with { Quality = quality };
                    maximum = MergeQuality(maximum, quality); PreparedReuseQuality(quality, previousStatistics);
                }
                Require(ticks.Any(t => t.Statistics.ContactCount > 0 || allowJointOnly && test.Fixture.Joints.Length > 0
                    && t.Statistics.ConstraintCount >= test.Fixture.Joints.Length && t.Statistics.RowCount >= 3 * test.Fixture.Joints.Length),
                    "prepared-reuse-real-contact-or-allowed-joint-rows-observed");
                int prefix = test.Ticks - Math.Min(8, test.Ticks / 2);
                var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); var fork = loaded.Fork();
                Require(saves[prefix - 1].AsSpan().SequenceEqual(loaded.Save()) && saves[prefix - 1].AsSpan().SequenceEqual(fork.Save()),
                    "octagon-load-fork-full-warm-authority");
                for (int tick = prefix; tick < test.Ticks; tick++)
                {
                    byte[] forkHeld = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                    Require(forkHeld.AsSpan().SequenceEqual(fork.Save()), "octagon-fork-owner-independent");
                    fork.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick)); byte[] save = loaded.Save();
                    Require(save.AsSpan().SequenceEqual(saves[tick]) && save.AsSpan().SequenceEqual(fork.Save()), "octagon-load-fork-complete-suffix");
                    Require(loaded.LastStatistics == fork.LastStatistics, "octagon-restarted-owners-all-statistics");
                    Require((loaded.LastStatistics with { ScheduleReused = false }) == (ticks[tick].Statistics with { ScheduleReused = false }),
                        "octagon-suffix-statistics-except-derived-schedule-reuse");
                    suffix.Add(new(tick + 1, Hash(save), loaded.LastStatistics, fork.LastStatistics));
                }
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("initialSaveSha256", initialHash); writer.WriteNumber("completedTicks", ticks.Count);
            if (ticks.Count > 0) writer.WriteString("finalSaveSha256", ticks[^1].SaveSha256);
            writer.WriteStartArray("ticks"); foreach (var tick in ticks) WritePreparedReuseTick(writer, tick); writer.WriteEndArray();
            writer.WriteStartArray("loadForkSuffix"); foreach (var row in suffix)
            {
                writer.WriteStartObject(); writer.WriteNumber("tick", row.Tick); writer.WriteString("saveSha256", row.SaveSha256);
                writer.WriteStartObject("loadedStatistics"); WritePreparedReuseStatistics(writer, row.Loaded); writer.WriteEndObject();
                writer.WriteStartObject("forkStatistics"); WritePreparedReuseStatistics(writer, row.Fork); writer.WriteEndObject(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); WriteQuality(writer, maximum);
            if (failedSaveHeld is bool saveHeld) writer.WriteBoolean("failedSaveHeld", saveHeld);
            if (failedStatisticsHeld is bool statisticsHeld) writer.WriteBoolean("failedStatisticsHeld", statisticsHeld);
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("lateBoundsHeldDrainAndRepairedRetry");
        try { VerifyStageFailure(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject(); writer.WriteStartObject("boundedRecoveryRefusal");
        try { using var scheduler = new JobScheduler(4); CrowdExhaustedRecovery(writer, scheduler); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject();
        writer.WriteString("statisticsComparison", "Every baseline/candidate Tick exposes all24 raw LastStatistics fields. Load/Fork compare complete bytes and all fields between restarted owners; only ScheduleReused is excluded against the already-warm original trace and remains present unmodified in JSON.");
        writer.WriteString("scope", scope);
        return passed;
    }

    private static bool CostOctagonReuse(Utf8JsonWriter writer) => CostPreparedReuse(writer, OctagonCostCases());

    private static bool CostPreparedReuse(Utf8JsonWriter writer, IEnumerable<PreparedReuseCase> tests)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured);
        writer.WriteNumber("statisticsFieldCount", 24); writer.WriteStartArray("windows");
        foreach (var test in tests)
        {
            writer.WriteStartObject(); WritePreparedReuseCase(writer, test);
            var samples = new Sample[Measured]; var statistics = new BatchedSolverStatistics[test.Ticks]; var ticks = new List<PreparedReuseTick>();
            int completed = 0, measured = 0; Sample? failedSample = null; Quality maximum = default;
            string? failure = null, replayFailure = null, initialHash = null, finalHash = null; bool finalSaveExact = false;
            BatchedRigidWorld? world = null; byte[]? final = null;
            using var scheduler = new JobScheduler(4);
            try
            {
                world = StageWorld(test.Fixture, test.Settings); initialHash = Hash(world.Save());
                for (int tick = 0; tick < Warm; tick++)
                { world.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick)); statistics[tick] = world.LastStatistics; completed++; }
                for (int tick = Warm; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick);
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2);
                    long clock = Stopwatch.GetTimestamp();
                    try { world.StepJobs(scheduler, input); }
                    catch
                    {
                        failedSample = new(Stopwatch.GetElapsedTime(clock).TotalMilliseconds, GC.GetTotalAllocatedBytes(false)-bytes,
                            GC.CollectionCount(0)-a, GC.CollectionCount(1)-b, GC.CollectionCount(2)-c); throw;
                    }
                    double milliseconds = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples[measured++] = new(milliseconds, GC.GetTotalAllocatedBytes(false)-bytes,
                        GC.CollectionCount(0)-a, GC.CollectionCount(1)-b, GC.CollectionCount(2)-c);
                    statistics[tick] = world.LastStatistics; completed++;
                }
            }
            catch (Exception error) { failure = Error(error); }
            // No Save/Body getters, oracle or JSON was interleaved with the Step
            // sequence. LastStatistics is copied outside each clock. Emit every
            // Tick's authority from a separate exact replay.
            try
            {
                if (world is not null) { final = world.Save(); finalHash = Hash(final); }
                var replay = StageWorld(test.Fixture, test.Settings);
                for (int tick = 0; tick < completed; tick++)
                {
                    replay.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick)); byte[] save = replay.Save();
                    ticks.Add(new(tick + 1, Hash(save), replay.LastStatistics, null));
                    Require(replay.LastStatistics == statistics[tick], "octagon-cost-replay-all-statistics-exact");
                    var quality = Inspect(test.Fixture, replay.Bodies); ticks[^1] = ticks[^1] with { Quality = quality };
                    maximum = MergeQuality(maximum, quality); PreparedReuseQuality(quality, replay.LastStatistics);
                }
                finalSaveExact = final is not null && final.AsSpan().SequenceEqual(replay.Save());
                Require(finalSaveExact, "octagon-cost-replay-complete-final-authority");
                if (failure is not null)
                {
                    byte[] held = replay.Save(); var heldStatistics = replay.LastStatistics; string? repeated = null;
                    try { replay.StepJobs(scheduler, BodyAccessInput(test.Fixture, completed)); } catch (Exception error) { repeated = Error(error); }
                    Require(repeated == failure && held.AsSpan().SequenceEqual(replay.Save()) && heldStatistics == replay.LastStatistics,
                        "octagon-cost-interruption-reproduced-and-authority-held");
                }
            }
            catch (Exception error) { replayFailure = Error(error); }
            if (failure is not null || replayFailure is not null) passed = false;
            writer.WriteString("initialSaveSha256", initialHash); writer.WriteString("finalSaveSha256", finalHash);
            writer.WriteNumber("completedTicks", completed); writer.WriteNumber("completedMeasuredTicks", measured);
            writer.WriteBoolean("untimedReplayFinalSaveByteExact", finalSaveExact);
            if (measured > 0)
            {
                var times = samples.Take(measured).Select(s => s.Milliseconds).Order().ToArray();
                writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", (times[(measured-1)/2]+times[measured/2])/2);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95*measured)-1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("stepAllocatedBytes", samples.Take(measured).Sum(s => s.Bytes));
                writer.WriteStartArray("stepCollections"); writer.WriteNumberValue(samples.Take(measured).Sum(s => s.Gen0));
                writer.WriteNumberValue(samples.Take(measured).Sum(s => s.Gen1)); writer.WriteNumberValue(samples.Take(measured).Sum(s => s.Gen2)); writer.WriteEndArray();
            }
            writer.WriteStartArray("ticks"); foreach (var tick in ticks)
                WritePreparedReuseTick(writer, tick, tick.Tick > Warm && tick.Tick-Warm <= measured ? samples[tick.Tick-Warm-1] : null);
            writer.WriteEndArray();
            if (failedSample is Sample failed)
            {
                writer.WriteStartObject("failedAttempt"); writer.WriteNumber("tick", completed+1); writer.WriteNumber("milliseconds", failed.Milliseconds);
                writer.WriteNumber("allocatedBytes", failed.Bytes); writer.WriteStartArray("collections"); writer.WriteNumberValue(failed.Gen0);
                writer.WriteNumberValue(failed.Gen1); writer.WriteNumberValue(failed.Gen2); writer.WriteEndArray(); writer.WriteEndObject();
            }
            WriteQuality(writer, maximum); writer.WriteString("failure", failure); writer.WriteString("replayFailure", replayFailure);
            writer.WriteString("status", failure is null && replayFailure is null ? "passed" : "failed"); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("timingScope", "Batched Jobs4 Step only, warm16/measure16, clocks OFF, natural GC/JIT. Preallocated samples/statistics; no Body/Save getters, Inspect or JSON between timed Steps. LastStatistics struct copied outside each clock. Per-Step all-thread allocation/GC samples. Separate untimed32Tick replay exposes every complete Save hash, all24 statistics and independent quality; every timed statistic and full final Save compare exactly. Failed windows retain completed samples and failed-attempt diagnostics. Compare the same compiled consumer/Core with only Physics DLL changed.");
        return passed;
    }
}
