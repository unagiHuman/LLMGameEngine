using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Session;
using Samples.PhysicsController;

namespace Engine.Physics.CostProbe;

// Loaded independently with each product's Engine assemblies. Only primitive
// parameters and completed JSON strings cross the host's ALC boundary.
public static class ComparisonRunner
{
    private const long SourceTick = 64, AcceptedTick = 90;
    private const int WarmTicks = 2, TimedTicks = 8, TotalTicks = WarmTicks + TimedTicks;
    private sealed record Expected(string Pair, string Events);
    private static RagdollEcsSession? _acceptedSource;
    private static Dictionary<long, Expected>? _expected;
    private static string[]? _referencePhysics;
    private static JobScheduler? _scheduler4;
    private static int _busy;
    private const BindingFlags DiagnosticMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? ContactPreparationCounter = typeof(RigidDynamicsWorld).GetField("_coupledContactPreparationBatches", DiagnosticMembers);
    private static readonly FieldInfo SessionBridge = typeof(RagdollEcsSession).GetField("_bridge", DiagnosticMembers)!;
    private static readonly PropertyInfo SessionAcceptedPhysics = typeof(RagdollPoseBridge).GetProperty("PhysicsAcceptedForSession", DiagnosticMembers)!;

    private readonly record struct TickSample(long Tick, double WallMilliseconds,
        int Gen0, int Gen1, int Gen2, double GcPauseMilliseconds, long CoordinatorAllocatedBytes,
        int? PositionIterations, int? CoupledFallbacks, RigidSolverJobStatistics Jobs, RigidStepTiming? Phases);

    public static string Initialize(string checkpoint64, string originalReport)
    {
        Enter();
        try
        {
            if (_acceptedSource is not null) throw new InvalidOperationException("cost-probe-already-initialized");
            byte[] checkpoint = Read(checkpoint64, RagdollEcsSession.MaximumSnapshotBytes);
            byte[] reportBytes = Read(originalReport, 1024 * 1024);
            using var report = JsonDocument.Parse(reportBytes);
            Require(report.RootElement.GetProperty("status").GetString() == "passed", "original-report-not-passed");
            var expected = report.RootElement.GetProperty("ticks").EnumerateArray().ToDictionary(
                t => t.GetProperty("tick").GetInt64(), t => new Expected(
                    t.GetProperty("stateHash").GetString()!, t.GetProperty("eventHash").GetString()!));
            Require(Enumerable.Range(0, checked((int)(AcceptedTick - SourceTick)) + TotalTicks + 1)
                .All(i => expected.ContainsKey(SourceTick + i)), "original-report-incomplete-64-through100");
            var source = RagdollEcsSession.Load(checkpoint);
            string checkpointHash = Hash(checkpoint);
            Require(source.Tick == SourceTick && source.EcsTick == SourceTick && source.Mode == RagdollPoseMode.Physics,
                "checkpoint-is-not-physics-pair-at64");
            Require(checkpointHash == expected[SourceTick].Pair && Hash(source.Save()) == checkpointHash,
                "checkpoint-canonical-pair-does-not-match-original");
            var systems = RagdollMixedScene.Systems();
            int preparationPairChecks = 0, preparationEventChecks = 0;
            while (source.Tick < AcceptedTick)
            {
                var result = source.Step(systems: systems);
                long tick = source.Tick;
                Require(Hash(source.Save()) == expected[tick].Pair, $"prepare-pair-tick{tick}");
                Require(Hash(Events(result.Dynamics)) == expected[tick].Events, $"prepare-events-tick{tick}");
                preparationPairChecks++; preparationEventChecks++;
            }
            string acceptedPair = Hash(source.Save());
            string acceptedPhysics = Hash(source.Physics.Save());
            var referencePhysics = new string[TotalTicks];
            var replay = source.Fork();
            int companionPairChecks = 0, companionEventChecks = 0;
            for (int i = 0; i < TotalTicks; i++)
            {
                var result = replay.Step(systems: systems);
                long tick = AcceptedTick + i + 1;
                Require(replay.Tick == tick && replay.EcsTick == tick, $"companion-clock-tick{tick}");
                Require(Hash(replay.Save()) == expected[tick].Pair, $"companion-pair-tick{tick}");
                Require(Hash(Events(result.Dynamics)) == expected[tick].Events, $"companion-events-tick{tick}");
                referencePhysics[i] = Hash(replay.Physics.Save());
                companionPairChecks++; companionEventChecks++;
            }
            Require(source.Tick == AcceptedTick && Hash(source.Save()) == acceptedPair, "companion-mutated-accepted-source");
            // Keep the accepted Tick90 owner and small immutable validation
            // hashes, never measured dynamics or telemetry from a prior block.
            _acceptedSource = source; _expected = expected; _referencePhysics = referencePhysics;
            return Json(writer =>
            {
                writer.WriteStartObject(); writer.WriteString("status", "passed");
                writer.WriteString("fixture", "ragdoll-paired-cost-64-to90-v1");
                writer.WriteNumber("sourceTick", SourceTick); writer.WriteNumber("acceptedTick", AcceptedTick);
                writer.WriteString("checkpointSha256", checkpointHash); writer.WriteString("originalReportSha256", Hash(reportBytes));
                writer.WriteString("acceptedPairSha256", acceptedPair); writer.WriteString("acceptedPhysicsSha256", acceptedPhysics);
                writer.WriteNumber("preparationPairChecks", preparationPairChecks); writer.WriteNumber("preparationEventChecks", preparationEventChecks);
                writer.WriteNumber("untimedCompanionPairChecks", companionPairChecks); writer.WriteNumber("untimedCompanionEventChecks", companionEventChecks);
                writer.WriteString("validationScope", "Preparation64-to90 and one untimed Session companion91-to100 compare every complete pair and event to the unchanged passed original. Companion raw hashes are derived from these checked pairs. They do not claim direct inspection of measured intermediate states.");
                writer.WriteStartArray("untimedCompanionTicks");
                for (int i = 0; i < TotalTicks; i++)
                {
                    long tick = AcceptedTick + i + 1;
                    writer.WriteStartObject(); writer.WriteNumber("tick", tick);
                    writer.WriteString("pairSha256", expected[tick].Pair); writer.WriteString("eventSha256", expected[tick].Events);
                    writer.WriteString("physicsSha256", referencePhysics[i]); writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            });
        }
        finally { Exit(); }
    }

    public static string Measure(string layer, int workers, bool collectBeforeBlock, bool legacyObservers, bool phaseTiming = false)
    {
        Enter();
        try
        {
            var source = _acceptedSource ?? throw new InvalidOperationException("cost-probe-not-initialized");
            var expected = _expected!; var referencePhysics = _referencePhysics!;
            if (layer is not "raw-world" and not "shared-ecs-session") throw new ArgumentException("cost-probe-layer");
            if (workers is not 0 and not 4) throw new ArgumentException("cost-probe-workers");
            if (phaseTiming && layer != "raw-world") throw new ArgumentException("cost-probe-phases-raw-only");
            JobScheduler? scheduler = workers == 0 ? null : _scheduler4 ??= new(workers);
            RigidDynamicsWorld? raw = layer == "raw-world" ? source.Physics : null;
            RagdollEcsSession? session = layer == "shared-ecs-session" ? source.Fork() : null;
            raw?.EnableStepTiming(phaseTiming);
            var systems = RagdollMixedScene.Systems();
            DynamicsStepResult Step()
            {
                if (raw is not null) return scheduler is null ? raw.Step() : raw.StepJobs(scheduler);
                return scheduler is null ? session!.Step(systems: systems).Dynamics : session!.StepJobs(scheduler, systems: systems).Dynamics;
            }
            void Observe(long tick, DynamicsStepResult dynamics, int referenceIndex)
            {
                // Deliberately reproduce the old post-Tick public Physics
                // fork/Save, event encoding and pair/hash observer workload.
                var observed = raw ?? session!.Physics;
                Require(Hash(observed.Save()) == referencePhysics[referenceIndex], $"observer-physics-tick{tick}");
                Require(Hash(Events(dynamics)) == expected[tick].Events, $"observer-events-tick{tick}");
                if (session is not null) Require(Hash(session.Save()) == expected[tick].Pair, $"observer-pair-tick{tick}");
            }
            int warmEventChecks = 0;
            for (int i = 0; i < WarmTicks; i++)
            {
                var dynamics = Step();
                long tick = AcceptedTick + i + 1;
                Require(Hash(Events(dynamics)) == expected[tick].Events, $"warm-events-tick{tick}");
                warmEventChecks++;
                if (legacyObservers) Observe(tick, dynamics, i);
            }
            var samples = new TickSample[TimedTicks]; var retained = new DynamicsStepResult[TimedTicks];
            using var process = Process.GetCurrentProcess();
            _ = process.TotalProcessorTime; // Warm the OS handle/query before measured boundaries.
            _ = GC.GetTotalPauseDuration();
            _ = GC.GetAllocatedBytesForCurrentThread();
            _ = GC.GetTotalAllocatedBytes(precise: true);
            if (collectBeforeBlock)
            {
                // Setup and warm91/92 are complete; measured owners and buffers
                // remain live while their preparatory garbage is collected.
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            }
            int blockGen0 = GC.CollectionCount(0), blockGen1 = GC.CollectionCount(1), blockGen2 = GC.CollectionCount(2);
            TimeSpan blockPauseBefore = GC.GetTotalPauseDuration();
            TimeSpan cpuBefore = process.TotalProcessorTime;
            long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            long blockBegan = Stopwatch.GetTimestamp();
            for (int i = 0; i < TimedTicks; i++)
            {
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                TimeSpan pauseBefore = GC.GetTotalPauseDuration();
                long coordinatorBefore = GC.GetAllocatedBytesForCurrentThread();
                long began = Stopwatch.GetTimestamp();
                var dynamics = Step();
                long finished = Stopwatch.GetTimestamp();
                long coordinatorAllocated = GC.GetAllocatedBytesForCurrentThread() - coordinatorBefore;
                TimeSpan pause = GC.GetTotalPauseDuration() - pauseBefore;
                int collected0 = GC.CollectionCount(0) - gen0, collected1 = GC.CollectionCount(1) - gen1, collected2 = GC.CollectionCount(2) - gen2;
                retained[i] = dynamics;
                samples[i] = new(AcceptedTick + WarmTicks + i + 1, Stopwatch.GetElapsedTime(began, finished).TotalMilliseconds,
                    collected0, collected1, collected2, pause.TotalMilliseconds, coordinatorAllocated,
                    raw?.LastConvergedPositionIterationCount, raw?.LastCoupledPositionFallbackCount,
                    raw?.LastSolverJobStatistics ?? session!.LastSolverJobStatistics,
                    phaseTiming ? raw!.LastStepTiming : null);
                if (legacyObservers) Observe(samples[i].Tick, dynamics, i + WarmTicks);
            }
            long blockFinished = Stopwatch.GetTimestamp();
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
            TimeSpan cpu = process.TotalProcessorTime - cpuBefore;
            TimeSpan blockPause = GC.GetTotalPauseDuration() - blockPauseBefore;
            int blockCollected0 = GC.CollectionCount(0) - blockGen0, blockCollected1 = GC.CollectionCount(1) - blockGen1, blockCollected2 = GC.CollectionCount(2) - blockGen2;
            double blockWall = Stopwatch.GetElapsedTime(blockBegan, blockFinished).TotalMilliseconds;
            // A public Session.Physics getter forks the World and intentionally
            // omits transient diagnostics. Read only the actual accepted owner,
            // after every measured boundary, without an extra per-Tick probe.
            int? finalContactPreparationBatches = ContactPreparationBatches(raw ?? AcceptedPhysics(session!));
            // No snapshot or event encoder runs in the clean measured block.
            // Retained events allow direct verification of all eight measured
            // results; current World/Session exposes only the actual endpoint.
            var observedFinal = raw ?? session!.Physics;
            string finalPhysics = Hash(observedFinal.Save());
            string? finalPair = session is null ? null : Hash(session.Save());
            Require(observedFinal.Tick == AcceptedTick + TotalTicks && finalPhysics == referencePhysics[^1], "measured-endpoint-physics");
            if (session is not null) Require(session.Tick == AcceptedTick + TotalTicks && session.EcsTick == session.Tick
                && finalPair == expected[session.Tick].Pair, "measured-endpoint-complete-pair");
            var eventHashes = new string[TimedTicks];
            for (int i = 0; i < TimedTicks; i++)
            {
                eventHashes[i] = Hash(Events(retained[i]));
                Require(eventHashes[i] == expected[samples[i].Tick].Events, $"measured-events-tick{samples[i].Tick}");
            }
            Require(source.Tick == AcceptedTick && Hash(source.Save()) == expected[AcceptedTick].Pair, "measurement-mutated-accepted-source");
            return Json(writer =>
            {
                writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("fixture", "ragdoll-paired-cost-block-v1");
                writer.WriteString("layer", layer); writer.WriteNumber("workers", workers);
                writer.WriteBoolean("collectBeforeBlock", collectBeforeBlock); writer.WriteBoolean("legacyObservers", legacyObservers);
                writer.WriteBoolean("phaseTiming", phaseTiming); writer.WriteNumber("acceptedTick", AcceptedTick);
                writer.WriteNumber("warmTicks", WarmTicks); writer.WriteNumber("timedTicks", TimedTicks);
                writer.WriteString("tieredCompilationEnvironment", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"));
                writer.WriteString("warmupScope", "Host must first run one discarded full Measure block per layer/worker path in every context to warm all93-to100 code paths. Each subsequent block forks accepted90, then warms91/92 again.");
                writer.WriteString("gcScope", collectBeforeBlock
                    ? "Collect/WaitForPendingFinalizers/Collect after setup+warm91/92 and before measured93-to100. Controlled-heap diagnostic; not natural-GC trial performance."
                    : "No forced collection by this block. Natural GC is included and observed; other host blocks may have previously forced collection.");
                writer.WriteString("allocationScope", legacyObservers
                    ? "All-thread block managed allocation includes Step, scalar counters, and post-Tick legacy observer Physics fork/Save/event encoding/pair+raw hash checks. Coordinator per-Tick allocation covers Step only and excludes worker-thread allocations and observers."
                    : "All-thread block managed allocation includes typed Step and scalar counter/array bookkeeping only. Save, event encoding, hash checks and JSON are outside the block. Coordinator per-Tick allocation covers Step only and excludes worker-thread allocations.");
                writer.WriteString("wallScope", "Per-Tick Wall surrounds typed Step only. Block Wall includes eight Steps plus scalar probes/bookkeeping and, when selected, post-Tick legacy observers. Process CPU is a whole-process block observation across all ALCs/threads, not per-Tick CPU or an isolated context counter.");
                writer.WriteString("phaseScope", phaseTiming
                    ? "Raw diagnostic timing is enabled. Coordinator phase Wall and summed worker subphase elapsed observations can overlap; do not add subphases to total. Narrow timing adds observer work."
                    : "Raw phase/narrow timing is disabled for this main comparison.");
                writer.WriteString("verificationScope", "Actual measured events93-to100 and actual terminal physics100 are checked. Session additionally checks actual complete pair100. All intermediate pair states91-to100 were checked in Initialize's separate untimed companion; clean measured intermediate states were not directly captured. Legacy observers explicitly verify each measured current state.");
                writer.WriteNumber("blockWallMilliseconds", blockWall); writer.WriteNumber("blockProcessCpuMilliseconds", cpu.TotalMilliseconds);
                writer.WriteNumber("blockGen0Collections", blockCollected0); writer.WriteNumber("blockGen1Collections", blockCollected1);
                writer.WriteNumber("blockGen2Collections", blockCollected2); writer.WriteNumber("blockGcPauseMilliseconds", blockPause.TotalMilliseconds);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTimedTick", allocated / (double)TimedTicks);
                writer.WriteNumber("warmEventChecks", warmEventChecks); writer.WriteNumber("measuredEventChecks", TimedTicks);
                writer.WriteNumber("measuredFinalPhysicsChecks", 1); writer.WriteNumber("measuredFinalPairChecks", session is null ? 0 : 1);
                if (finalContactPreparationBatches is { } finalBatches)
                    writer.WriteNumber("finalAcceptedContactPreparationBatches", finalBatches);
                else writer.WriteNull("finalAcceptedContactPreparationBatches");
                writer.WriteString("contactPreparationCounterScope", "Diagnostic reflection reads only the actual accepted Tick100 World after measured Wall/CPU/allocation/GC boundaries. This is the last Tick count, not a measured-block total; absent on an older product is null. Session uses its private accepted World, not the public diagnostic-dropping fork.");
                writer.WriteString("finalPhysicsSha256", finalPhysics); writer.WriteString("finalPairSha256", finalPair);
                writer.WriteStartArray("ticks");
                for (int i = 0; i < TimedTicks; i++)
                {
                    var sample = samples[i]; writer.WriteStartObject(); writer.WriteNumber("tick", sample.Tick);
                    writer.WriteNumber("wallMilliseconds", sample.WallMilliseconds); writer.WriteNumber("gen0Collections", sample.Gen0);
                    writer.WriteNumber("gen1Collections", sample.Gen1); writer.WriteNumber("gen2Collections", sample.Gen2);
                    writer.WriteNumber("gcPauseMilliseconds", sample.GcPauseMilliseconds);
                    writer.WriteNumber("coordinatorAllocatedBytes", sample.CoordinatorAllocatedBytes);
                    writer.WriteString("eventSha256", eventHashes[i]); writer.WriteNumber("events", retained[i].Events.Length);
                    writer.WriteNumber("warmContactCount", retained[i].WarmContactCount); writer.WriteNumber("continuousImpactCount", retained[i].ContinuousImpactCount);
                    writer.WriteNumber("discardedJointWarmStartCount", retained[i].DiscardedJointWarmStartCount);
                    writer.WriteNumber("discardedContactWarmStartCount", retained[i].DiscardedContactWarmStartCount);
                    if (sample.PositionIterations is { } iterations) writer.WriteNumber("positionIterations", iterations);
                    if (sample.CoupledFallbacks is { } fallbacks) writer.WriteNumber("coupledFallbacks", fallbacks);
                    WriteJobs(writer, sample.Jobs);
                    if (sample.Phases is { } phases) WritePhases(writer, phases);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            });
        }
        finally { Exit(); }
    }

    public static string VerifyCoupledContinuation(string originalReport)
    {
        Enter();
        try
        {
            if (_acceptedSource is null) throw new InvalidOperationException("cost-probe-not-initialized");
            var expected = _expected!;
            using var original = JsonDocument.Parse(Read(originalReport, 1024 * 1024));
            Require(original.RootElement.GetProperty("status").GetString() == "passed", "continuation-original-not-passed");
            var serial = RagdollMixedScene.Create(converged: true, coupled: true);
            serial.EnterPhysics(serial.WorldBoneStates);
            var parallel = RagdollEcsSession.Load(serial.Save());
            var parallel2 = RagdollEcsSession.Load(serial.Save());
            RagdollEcsSession? resumed = null;
            using var scheduler = new JobScheduler(4);
            using var scheduler2 = new JobScheduler(2);
            var systems = RagdollMixedScene.Systems();
            var ticks = new (int Tick, string Pair, string Events, int Iterations, int Fallbacks)[128];
            int pairChecks = 0, eventChecks = 0, iterations = 0, fallbacks = 0, maximumIterations = 0;
            int? jobs2ContactBatches = ContactPreparationCounter is null ? null : 0;
            int? jobs4ContactBatches = ContactPreparationCounter is null ? null : 0;
            for (int tick = 1; tick <= 128; tick++)
            {
                if (tick == 65) resumed = RagdollEcsSession.Load(serial.Save());
                BodyImpulse[] impulses = tick == 1 ? [RagdollMixedScene.BoxHit] : [];
                var dynamics = serial.Step(impulses: impulses, systems: systems).Dynamics;
                var jobDynamics = parallel.StepJobs(scheduler, impulses: impulses, systems: systems).Dynamics;
                var jobDynamics2 = parallel2.StepJobs(scheduler2, impulses: impulses, systems: systems).Dynamics;
                string pairHash = Hash(serial.Save()), eventHash = Hash(Events(dynamics));
                Require(pairHash == expected[tick].Pair, $"continuation-original-pair-{tick}");
                Require(eventHash == expected[tick].Events, $"continuation-original-events-{tick}");
                Require(Hash(parallel.Save()) == pairHash, $"continuation-jobs-pair-{tick}");
                Require(Hash(Events(jobDynamics)) == eventHash, $"continuation-jobs-events-{tick}");
                Require(Hash(parallel2.Save()) == pairHash, $"continuation-jobs2-pair-{tick}");
                Require(Hash(Events(jobDynamics2)) == eventHash, $"continuation-jobs2-events-{tick}");
                pairChecks += 3; eventChecks += 3;
                if (ContactPreparationCounter is not null)
                {
                    int count2 = ContactPreparationBatches(AcceptedPhysics(parallel2))!.Value;
                    int count4 = ContactPreparationBatches(AcceptedPhysics(parallel))!.Value;
                    Require(count2 >= 0 && count4 >= 0, $"continuation-contact-preparation-counts-{tick}");
                    jobs2ContactBatches = checked(jobs2ContactBatches!.Value + count2);
                    jobs4ContactBatches = checked(jobs4ContactBatches!.Value + count4);
                }
                if (resumed is not null)
                {
                    var replay = resumed.Step(systems: systems).Dynamics;
                    Require(Hash(resumed.Save()) == pairHash, $"continuation-restored-pair-{tick}");
                    Require(Hash(Events(replay)) == eventHash, $"continuation-restored-events-{tick}");
                    pairChecks++; eventChecks++;
                }
                var physics = serial.Physics;
                int count = physics.LastConvergedPositionIterationCount;
                int fallback = physics.LastCoupledPositionFallbackCount;
                Require(count is >= 4 and <= 256 && fallback is >= 0 and <= 256, $"continuation-position-diagnostics-{tick}");
                iterations += count; fallbacks += fallback; maximumIterations = Math.Max(maximumIterations, count);
                ticks[tick - 1] = (tick, pairHash, eventHash, count, fallback);
            }
            Require(iterations == original.RootElement.GetProperty("positionIterationsAcross128Ticks").GetInt32()
                && maximumIterations == original.RootElement.GetProperty("maximumPositionIterationsPerTick").GetInt32()
                && fallbacks == original.RootElement.GetProperty("coupledFallbacksAcross128Ticks").GetInt32(), "continuation-original-position-work");
            if (ContactPreparationCounter is not null)
                Require(jobs2ContactBatches!.Value > 0 && jobs4ContactBatches!.Value > 0, "continuation-real-contact-jobs-exercised-workers2-and4");
            return Json(writer =>
            {
                writer.WriteStartObject(); writer.WriteString("status", "passed");
                writer.WriteString("fixture", "coupled-projection-128-original-jobs-resume-v1");
                writer.WriteString("scope", "Fresh mixed Scene serial, two-worker and four-worker complete pairs/events each Tick1-to128 against the unchanged original report; resumed Tick64 pair suffix65-to128 also matches. Actual accepted private World counters sum completed contact preparation Job batches across all 128 Ticks and must be positive for each worker path when present. No performance timings, Game/GPU/native suite or new failure-atomicity claim.");
                writer.WriteNumber("originalPairComparisons", 128); writer.WriteNumber("originalEventComparisons", 128);
                writer.WriteNumber("totalPairComparisons", pairChecks); writer.WriteNumber("totalEventComparisons", eventChecks);
                if (jobs2ContactBatches is { } jobs2Batches) writer.WriteNumber("twoWorkerContactPreparationBatchesAcross128Ticks", jobs2Batches);
                else writer.WriteNull("twoWorkerContactPreparationBatchesAcross128Ticks");
                if (jobs4ContactBatches is { } jobs4Batches) writer.WriteNumber("fourWorkerContactPreparationBatchesAcross128Ticks", jobs4Batches);
                else writer.WriteNull("fourWorkerContactPreparationBatchesAcross128Ticks");
                writer.WriteNumber("positionIterationsAcross128Ticks", iterations); writer.WriteNumber("maximumPositionIterationsPerTick", maximumIterations);
                writer.WriteNumber("coupledFallbacksAcross128Ticks", fallbacks); writer.WriteStartArray("ticks");
                foreach (var tick in ticks)
                {
                    writer.WriteStartObject(); writer.WriteNumber("tick", tick.Tick); writer.WriteString("pairSha256", tick.Pair);
                    writer.WriteString("eventSha256", tick.Events); writer.WriteNumber("positionIterations", tick.Iterations);
                    writer.WriteNumber("coupledFallbacks", tick.Fallbacks); writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            });
        }
        finally { Exit(); }
    }

    public static string Close()
    {
        Enter();
        try
        {
            _scheduler4?.Dispose(); _scheduler4 = null;
            _acceptedSource = null; _expected = null; _referencePhysics = null;
            return "{\"status\":\"closed\"}";
        }
        finally { Exit(); }
    }

    private static void Enter()
    { if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("cost-probe-context-busy"); }
    private static void Exit() => Volatile.Write(ref _busy, 0);
    private static RigidDynamicsWorld AcceptedPhysics(RagdollEcsSession session)
        => (RigidDynamicsWorld)SessionAcceptedPhysics.GetValue(SessionBridge.GetValue(session)!)!;
    private static int? ContactPreparationBatches(RigidDynamicsWorld world)
        => ContactPreparationCounter is null ? null : (int)ContactPreparationCounter.GetValue(world)!;
    private static void Require(bool condition, string name)
    { if (!condition) throw new InvalidOperationException("cost-probe-check:" + name); }
    private static byte[] Read(string path, int maximum)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("cost-probe-absolute-input-required");
        var info = new FileInfo(path);
        if (!info.Exists || info.Length is < 1 || info.Length > maximum) throw new ArgumentException("cost-probe-input-missing-or-oversized");
        return File.ReadAllBytes(path);
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) { write(writer); writer.Flush(); }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }
    internal static byte[] Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount);
        writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length);
        foreach (var e in result.Events)
        {
            writer.Write(e.Substep); var c = e.Contact;
            writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.ChildA); writer.Write(c.ChildB); writer.Write(c.FeatureId);
            Vector(writer, c.Point); Vector(writer, c.Normal); writer.Write(c.PenetrationRaw);
            writer.Write(e.NormalImpulseRaw); Vector(writer, e.TangentImpulse); writer.Write(e.Continuous); writer.Write(e.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length);
        foreach (var e in result.TriggerEvents)
        { writer.Write(e.Tick); writer.Write(e.Pair.ColliderA); writer.Write(e.Pair.ColliderB); writer.Write((uint)e.Kind); }
        return stream.ToArray();
    }
    private static void Vector(BinaryWriter writer, PhysicsVector3 value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void WriteJobs(Utf8JsonWriter writer, RigidSolverJobStatistics statistics)
    {
        writer.WriteStartObject("jobs"); writer.WriteNumber("workerCount", statistics.WorkerCount);
        writer.WriteNumber("velocityIslandJobs", statistics.VelocityIslandJobs); writer.WriteNumber("positionIslandJobs", statistics.PositionIslandJobs);
        writer.WriteNumber("maxIslandCount", statistics.MaxIslandCount); writer.WriteNumber("serialVelocityPhases", statistics.SerialVelocityPhases);
        writer.WriteNumber("serialPositionIterations", statistics.SerialPositionIterations); writer.WriteString("fallbackReasons", statistics.FallbackReasons.ToString());
        writer.WriteEndObject();
    }
    private static void WritePhases(Utf8JsonWriter writer, RigidStepTiming phases)
    {
        writer.WriteStartObject("phaseMilliseconds"); writer.WriteNumber("preparation", phases.PreparationMilliseconds);
        writer.WriteNumber("velocity", phases.VelocityMilliseconds); writer.WriteNumber("drift", phases.DriftMilliseconds);
        writer.WriteNumber("position", phases.PositionMilliseconds); writer.WriteNumber("validation", phases.ValidationMilliseconds);
        writer.WriteNumber("total", phases.TotalMilliseconds); writer.WriteNumber("positionJoint", phases.PositionJointMilliseconds);
        writer.WriteNumber("positionGeometry", phases.PositionGeometryMilliseconds); writer.WriteNumber("positionCorrection", phases.PositionCorrectionMilliseconds);
        writer.WriteNumber("capsuleBox", phases.CapsuleBoxMilliseconds); writer.WriteNumber("capsuleCapsule", phases.CapsuleCapsuleMilliseconds);
        writer.WriteNumber("capsuleSphere", phases.CapsuleSphereMilliseconds); writer.WriteNumber("plane", phases.PlaneMilliseconds);
        writer.WriteNumber("shapeBounds", phases.ShapeBoundsMilliseconds); writer.WriteEndObject();
    }
}
