using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics;
#if WORLD_SESSION_CHECKS
using Engine.Physics.Session;
#endif

namespace Engine.Physics.WorldProbe;

internal static class WorldResidualCost
{
    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2);
    internal static void Measure(Utf8JsonWriter writer, string runtime, bool poolOnly = false)
    {
        const int warm = 32, count = 32;
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("timingEnabled", false);
        writer.WriteStartArray("windows");
        (string Name, int Workers, bool Explicit)[] cells = [("dense64", 0, false), ("dense64", 4, false), ("dense64", 4, true), ("dense64-moving", 0, false), ("dense64-moving", 4, false)];
        if (poolOnly) cells = [("dense64", 4, false), ("dense64-moving", 4, false)];
        foreach (var cell in cells)
        {
            // Native's three position windows are the necessary comparison;
            // moving Narrowphase cost is measured once on CoreCLR only.
            if (runtime == "NativeAOT" && cell.Name == "dense64-moving") continue;
            using var scheduler = cell.Workers == 0 ? null : new JobScheduler(cell.Workers);
            var world = WorldResidualChecks.Fixture(cell.Name); byte[] initial = world.Save();
            for (int i = 0; i < warm; i++) WorldResidualChecks.Step(world, scheduler, cell.Explicit);
            byte[] start = world.Save(); var samples = new Sample[count]; var stats = new RigidSolverJobStatistics[count];
            long totalAllocated = GC.GetTotalAllocatedBytes(true); int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
            long window = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long allocation = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long clock = Stopwatch.GetTimestamp(); _ = WorldResidualChecks.Step(world, scheduler, cell.Explicit);
                double wall = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                samples[i] = new(wall, GC.GetTotalAllocatedBytes(false) - allocation, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
                // A readonly derived struct is retained, while public-property
                // reflection and all adoption assertions remain outside Step.
                stats[i] = world.LastSolverJobStatistics;
            }
            double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - totalAllocated;
            int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
            if (cell.Name == "dense64-moving" && scheduler is not null)
                Program.Require(stats.All(WorldResidualChecks.NarrowAdopted), "moving-cost-real-narrow-adopted-every-measured-tick");
            if (cell.Explicit && WorldResidualChecks.HasPositionStep)
                Program.Require(stats.All(WorldResidualChecks.PositionAdopted), "position-cost-trial-adopted-every-measured-tick");
            byte[] final = world.Save(); var replay = RigidDynamicsWorld.Load(start);
            using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int i = 0; i < count; i++) events.AppendData(Program.Events(replay.Step()));
            Program.Require(final.AsSpan().SequenceEqual(replay.Save()), "cost14-untimed-full-replay-" + cell.Name);
            writer.WriteStartObject(); writer.WriteString("fixture", cell.Name); writer.WriteNumber("workers", cell.Workers);
            writer.WriteBoolean("explicitPosition", cell.Explicit); writer.WriteNumber("bodies", world.Bodies.Length);
            writer.WriteString("initialSaveSha256", Program.Hash(initial)); writer.WriteString("startSaveSha256", Program.Hash(start));
            writer.WriteString("finalSaveSha256", Program.Hash(final)); writer.WriteString("untimedEventTraceSha256", Convert.ToHexStringLower(events.GetHashAndReset()));
            Aggregate(writer, samples, elapsed, allocated, collections);
            if (scheduler is not null) WorldResidualChecks.Statistics(writer, stats[^1]);
            writer.WriteBoolean("allMeasuredNarrowphaseAdopted", cell.Name == "dense64-moving" && scheduler is not null && stats.All(WorldResidualChecks.NarrowAdopted));
            writer.WriteBoolean("allMeasuredPositionWavesAdopted", cell.Explicit && WorldResidualChecks.HasPositionStep && stats.All(WorldResidualChecks.PositionAdopted));
            writer.WriteEndObject();
        }
#if WORLD_SESSION_CHECKS
        if (!poolOnly && runtime == "CoreCLR") SessionWindow(writer, warm, count);
#endif
        writer.WriteEndArray();
        writer.WriteString("scope", (poolOnly
            ? "Stage14 v3 witness-capacity pool follow-up only: Core default denseJobs4/movingJobs4 two cells, Native default denseJobs4 one cell. No repeated Numeric/Session or serial/trial cost windows; v2 failures/regressions retained. "
            : "Stage14 first timing-OFF natural-GC/JIT window: five CoreCLR World cells and three NativeAOT position cells; same moving Scene serial/Jobs4 on CoreCLR is a whole-Tick result, not an isolated Narrowphase gain. Extra real65-body Mutable Session Jobs4 pose-mirror window on CoreCLR. ")
            + "Warm32/measured32, constructor, Save/Load/getters, derived-property reflection/adoption, JSON/hash and serial replay outside Step timing. Fixed-signature public trial method resolved once into typed open-instance delegate, no per-Tick reflection/argument-array allocation. Per-Tick clocks/all-thread GC accounting and derived-stat struct capture add window bookkeeping. Every measured moving Jobs Tick has actual Narrow jobs; candidate trial Tick has position waves. Measured events discarded; final Save matches full untimed serial replay and replay result hashes compare old/new. No forced GC, phase profile, repeat search for faster runs, old143, GPU/host/64Hz or long-play certification.");
    }
    private static void Aggregate(Utf8JsonWriter writer, Sample[] samples, double elapsed, long allocated, int[] collections)
    {
        var ordered = samples.Select(s => s.Wall).Order().ToArray();
        writer.WriteNumber("windowMilliseconds", elapsed); writer.WriteNumber("meanMilliseconds", samples.Average(s => s.Wall));
        writer.WriteNumber("medianMilliseconds", ordered[(ordered.Length - 1) / 2]);
        writer.WriteNumber("p95Milliseconds", ordered[(int)Math.Ceiling(.95 * ordered.Length) - 1]); writer.WriteNumber("maxMilliseconds", ordered[^1]);
        writer.WriteNumber("exceed15_625", ordered.Count(t => t > 15.625)); writer.WriteNumber("hostManagedAllThreadAllocatedBytes", allocated);
        writer.WriteNumber("allocatedBytesPerTick", (double)allocated / samples.Length);
        writer.WriteStartArray("collections"); foreach (int g in collections) writer.WriteNumberValue(g); writer.WriteEndArray();
        writer.WriteStartArray("ticks"); foreach (var item in samples)
        {
            writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", item.Wall); writer.WriteNumber("allocatedBytes", item.Allocated);
            writer.WriteNumber("gen0", item.Gen0); writer.WriteNumber("gen1", item.Gen1); writer.WriteNumber("gen2", item.Gen2); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
#if WORLD_SESSION_CHECKS
    private static void SessionWindow(Utf8JsonWriter writer, int warm, int count)
    {
        var session = WorldNumericChecks.SessionFixture();
        using var scheduler = new JobScheduler(4);
        for (int i = 0; i < warm; i++) session.StepChangesJobs(scheduler);
        byte[] start = session.Save(); var samples = new Sample[count];
        long totalAllocated = GC.GetTotalAllocatedBytes(true); int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
        long window = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++)
        {
            long allocation = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long clock = Stopwatch.GetTimestamp(); _ = session.StepChangesJobs(scheduler);
            double wall = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
            samples[i] = new(wall, GC.GetTotalAllocatedBytes(false) - allocation, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
        }
        double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - totalAllocated;
        int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
        byte[] final = session.Save(); var replay = MutableRigidSession.Load(start); using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < count; i++) events.AppendData(System.Text.Encoding.UTF8.GetBytes(WorldNumericChecks.SessionResultHash(replay.StepChanges())));
        Program.Require(final.AsSpan().SequenceEqual(replay.Save()), "session65-cost-full-serial-replay");
        writer.WriteStartObject(); writer.WriteString("fixture", "session65-pose"); writer.WriteNumber("workers", 4); writer.WriteBoolean("explicitPosition", false);
        writer.WriteNumber("bodies", 65); writer.WriteString("startSaveSha256", Program.Hash(start)); writer.WriteString("finalSaveSha256", Program.Hash(final));
        writer.WriteString("untimedEventTraceSha256", Convert.ToHexStringLower(events.GetHashAndReset())); Aggregate(writer, samples, elapsed, allocated, collections);
        writer.WriteEndObject();
    }
#endif
}
