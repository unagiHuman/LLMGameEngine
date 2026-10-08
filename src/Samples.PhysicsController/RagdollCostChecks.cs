using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

/// <summary>Explicit short CPU diagnosis from an existing accepted checkpoint; no new scene horizon.</summary>
internal static class RagdollCostChecks
{
    private const int WarmTicks = 2, TimedTicks = 8, TotalTicks = WarmTicks + TimedTicks;
    private sealed record Measurement(string Layer, int Workers, double[] Samples, long Allocated,
        double[]? PhaseMeans, long? PositionIterationReuses, long? PositionIterations, long? CoupledFallbacks,
        string FinalPhysicsHash, string? FinalPairHash, string? FinalGameHash);
    internal static int Run(string[] args)
    {
        var options = Parse(args); string output = options["--output"];
        if (Path.Exists(output)) throw new ArgumentException("Output must be new."); Directory.CreateDirectory(output);
        var checks = new List<string>(); var measurements = new List<Measurement>(); string stage = "load-existing-checkpoint";
        byte[]? accepted = null; string? midpointHash = null, baselineHash = null; long acceptedTick = 64, midpointTick = 64; bool converged = false, coupled = false;
        string? costStartHash = null; long costStartTick = 64, preparationTicks = 0;
        void Check(string name, bool valid) { if (!valid) throw new DevelopmentException(name); checks.Add(name); }
        void Same(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
        try
        {
            byte[] midpoint = Read(options["--midpoint"], RagdollEcsSession.MaximumSnapshotBytes);
            byte[] baselineBytes = Read(options["--baseline-report"], 1024 * 1024);
            midpointHash = Hash(midpoint); baselineHash = Hash(baselineBytes);
            using var baseline = JsonDocument.Parse(baselineBytes);
            Check("accepted-baseline-report", baseline.RootElement.GetProperty("status").GetString() == "passed");
            var hashes = baseline.RootElement.GetProperty("ticks").EnumerateArray().ToDictionary(
                t => t.GetProperty("tick").GetInt64(), t => (State: t.GetProperty("stateHash").GetString()!, Events: t.GetProperty("eventHash").GetString()!));
            var initial = RagdollEcsSession.Load(midpoint);
            converged = initial.Physics.ConvergedJointPosition64Enabled;
            coupled = initial.Physics.CoupledJointPosition64Enabled;
            midpointTick = costStartTick = acceptedTick = initial.Tick;
            Check("same-accepted-physics-ecs-checkpoint", initial.Tick == initial.EcsTick && initial.Mode == RagdollPoseMode.Physics
                && hashes.TryGetValue(initial.Tick, out var saved) && saved.State == midpointHash);
            accepted = midpoint;
            byte[] damagedSave = initial.Save(); damagedSave[^1] ^= 1;
            Same("session-returned-save-cannot-change-private-canonical-cache", midpoint, initial.Save());
            var savedFork = initial.Fork(); damagedSave = savedFork.Save(); damagedSave[0] ^= 1;
            Check("fork-returned-save-keeps-both-private-canonical-caches", midpoint.AsSpan().SequenceEqual(savedFork.Save()) && midpoint.AsSpan().SequenceEqual(initial.Save()));
            if (options.TryGetValue("--start-tick", out var startValue))
            {
                stage = "prepare-existing-checkpoint-to-cost-start";
                long requestedStart = long.Parse(startValue, NumberStyles.None, CultureInfo.InvariantCulture);
                Check("cost-start-is-after-accepted-checkpoint-and-within-recorded-suffix", requestedStart >= initial.Tick
                    && requestedStart <= long.MaxValue - TotalTicks && requestedStart <= hashes.Keys.Max() - TotalTicks);
                Check("cost-start-has-complete-recorded-warm-and-timed-suffix", Enumerable.Range(1, TotalTicks).All(i => hashes.ContainsKey(requestedStart + i)));
                var preparationSystems = RagdollMixedScene.Systems();
                while (initial.Tick < requestedStart)
                {
                    var result = initial.Step(systems: preparationSystems); byte[] prepared = initial.Save(); long tick = initial.Tick;
                    Check($"prepare-tick{tick}-baseline-complete-pair", hashes.TryGetValue(tick, out var expected) && expected.State == Hash(prepared));
                    Check($"prepare-tick{tick}-baseline-full-events", expected.Events == Hash(Events(result.Dynamics)));
                    accepted = prepared; acceptedTick = tick; preparationTicks++;
                }
                midpoint = initial.Save(); costStartTick = initial.Tick; costStartHash = Hash(midpoint);
            }
            byte[] gameFixture = GameFixture(midpoint, initial.Tick);
            Same("synthetic-game-wrapper-owns-exact-checkpoint", midpoint, RagdollGame.FromSave(gameFixture).NumericBytes);
            var referencePhysics = new byte[TotalTicks][]; var referenceEvents = new byte[TotalTicks][]; var referencePair = new byte[TotalTicks][];
            int[] workerModes = options.GetValueOrDefault("--workers", "0") == "4" ? [0, 4] : [0];
            foreach (int workers in workerModes)
            {
                using var scheduler = workers == 0 ? null : new JobScheduler(workers);
                foreach (string layer in new[] { "raw-world", "shared-ecs-session", "game-execute-step" })
                {
                    stage = $"{layer}-workers{workers}";
                    RigidDynamicsWorld? raw = layer == "raw-world" ? initial.Physics : null;
                    RagdollEcsSession? session = layer == "shared-ecs-session" ? initial.Fork() : null;
                    RagdollGame? game = layer == "game-execute-step" ? RagdollGame.FromSave(gameFixture) : null;
                    raw?.EnableStepTiming(); game?.UseJobs(scheduler);
                    long initialIterationReuses = raw?.PositionIterationReuses ?? 0;
                    long positionIterations = 0, coupledFallbacks = 0;
                    var systems = RagdollMixedScene.Systems(); var stepCommand = new DevelopmentCommand("step", []);
                    Func<long, long, long> logic = static (s, d) => checked(s + d);
                    var times = new double[TimedTicks]; double[]? phases = raw is null ? null : new double[14]; long allocated = 0;
                    byte[] endPhysics = [], endPair = []; string? gameHash = null;
                    for (int i = 0; i < TotalTicks; i++)
                    {
                        bool timed = i >= WarmTicks; DynamicsStepResult? dynamics = null;
                        long beforeAlloc = timed ? GC.GetTotalAllocatedBytes(precise: true) : 0;
                        long began = timed ? Stopwatch.GetTimestamp() : 0;
                        if (raw is not null) dynamics = scheduler is null ? raw.Step() : raw.StepJobs(scheduler);
                        else if (session is not null) dynamics = scheduler is null ? session.Step(systems: systems).Dynamics : session.StepJobs(scheduler, systems: systems).Dynamics;
                        else game!.Execute(stepCommand, logic);
                        if (timed)
                        {
                            times[i - WarmTicks] = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                            allocated += GC.GetTotalAllocatedBytes(precise: true) - beforeAlloc;
                            if (raw is not null)
                            {
                                var timing = raw.LastStepTiming;
                                phases![0] += timing.PreparationMilliseconds; phases[1] += timing.VelocityMilliseconds;
                                phases[2] += timing.DriftMilliseconds; phases[3] += timing.PositionMilliseconds;
                                phases[4] += timing.ValidationMilliseconds; phases[5] += timing.TotalMilliseconds;
                                phases[6] += timing.PositionJointMilliseconds; phases[7] += timing.PositionGeometryMilliseconds;
                                phases[8] += timing.PositionCorrectionMilliseconds;
                                phases[9] += timing.CapsuleBoxMilliseconds; phases[10] += timing.CapsuleCapsuleMilliseconds;
                                phases[11] += timing.CapsuleSphereMilliseconds; phases[12] += timing.PlaneMilliseconds;
                                phases[13] += timing.ShapeBoundsMilliseconds;
                            }
                        }
                        // Full snapshots, event encoding, hashes and diagnostics remain outside both cost measurements.
                        var observedWorld = raw ?? session?.Physics ?? game!.Physics;
                        endPhysics = observedWorld.Save();
                        if (converged) positionIterations += observedWorld.LastConvergedPositionIterationCount;
                        if (coupled) coupledFallbacks += observedWorld.LastCoupledPositionFallbackCount;
                        if (session is not null) endPair = session.Save(); else if (game is not null) endPair = game.NumericBytes;
                        long tick = initial.Tick + 1 + i;
                        if (workers == 0 && raw is not null) referencePhysics[i] = endPhysics;
                        else Same($"{stage}-tick{tick}-raw-physics-exact", referencePhysics[i], endPhysics);
                        if (dynamics is { } result)
                        {
                            byte[] events = Events(result);
                            if (workers == 0 && raw is not null) referenceEvents[i] = events;
                            else Same($"{stage}-tick{tick}-raw-events-exact", referenceEvents[i], events);
                            Check($"{stage}-tick{tick}-baseline-events", hashes[tick].Events == Hash(events));
                        }
                        if (session is not null)
                        {
                            if (workers == 0) referencePair[i] = endPair;
                            else Same($"{stage}-tick{tick}-serial-pair-exact", referencePair[i], endPair);
                            Check($"{stage}-tick{tick}-baseline-pair", hashes[tick].State == Hash(endPair));
                            accepted = endPair; acceptedTick = tick;
                        }
                        else if (game is not null) Same($"{stage}-tick{tick}-session-pair-exact", referencePair[i], endPair);
                    }
                    if (phases is not null) for (int p = 0; p < phases.Length; p++) phases[p] /= TimedTicks;
                    if (game is not null) gameHash = Hash(game.Save());
                    measurements.Add(new(layer, workers, times, allocated, phases, raw is null ? null : raw.PositionIterationReuses - initialIterationReuses,
                        converged ? positionIterations : null, coupled ? coupledFallbacks : null,
                        Hash(endPhysics), endPair.Length == 0 ? null : Hash(endPair), gameHash));
                }
            }
            Report("passed", null); Console.WriteLine($"Ragdoll cost passed: {checks.Count} checks, {measurements.Count} short routes."); return 0;
        }
        catch (Exception error)
        {
            if (accepted is not null) File.WriteAllBytes(Path.Combine(output, "last-accepted.ragecs"), accepted);
            Report("failed", error); Console.Error.WriteLine($"Ragdoll cost failed at {stage}: {error.Message}"); return 1;
        }
        void Report(string status, Exception? error)
        {
            using var stream = File.Create(Path.Combine(output, "report.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("status", status); writer.WriteString("contract", RagdollEcsSession.ContractId);
            writer.WriteString("stage", stage); writer.WriteNumber("count", checks.Count); writer.WriteNumber("lastAcceptedTick", acceptedTick);
            writer.WriteString("midpointSha256", midpointHash); writer.WriteString("baselineReportSha256", baselineHash);
            writer.WriteNumber("warmTicks", WarmTicks); writer.WriteNumber("timedTicks", TimedTicks); writer.WriteNumber("tickBudgetMilliseconds", 1000.0 / 64);
            writer.WriteBoolean("convergedJointPosition64", converged);
            writer.WriteBoolean("coupledJointPosition64", coupled);
            writer.WriteNumber("midpointTick", midpointTick);
            if (options.ContainsKey("--start-tick"))
            {
                writer.WriteString("originalCheckpointSha256", midpointHash); writer.WriteNumber("originalCheckpointTick", midpointTick);
                writer.WriteNumber("requestedStartTick", long.Parse(options["--start-tick"], NumberStyles.None, CultureInfo.InvariantCulture));
                writer.WriteString("costStartSha256", costStartHash); writer.WriteNumber("costStartTick", costStartTick); writer.WriteNumber("preparationTicks", preparationTicks);
                writer.WriteString("preparationScope", "Advance the accepted shared Session with the same mixed-scene systems and no external inputs. Every preparatory complete pair and full event hash must match the supplied passed baseline. Preparation and its Save/hash checks are outside all route timing and allocation measurements. The supplied checkpoint and baseline are unchanged.");
            }
            writer.WriteString("tieredCompilationEnvironment", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"));
            writer.WriteBoolean("syntheticGameCounters", true); writer.WriteString("scope", $"Same accepted Tick{costStartTick} state, no inputs, warm{costStartTick+1}-{costStartTick+2} and timed{costStartTick+3}-{costStartTick+10}. Raw route explicitly enables phase timing; other routes include their normal transaction/validation. Position joint/geometry/correction times are parts of position, not additional total. Capsule/plane/shape-bounds timings span the full raw Step and overlap its owning phases. Raw iteration reuse is the delta across all10 warm+timed ticks. All-thread managed allocation includes Step only. Save, event encoding, diagnostics, disk and GPU are outside timing. Game clock/score/command counters are synthetic{costStartTick}; its complete numeric pair is checked every tick. Game event output is unavailable and is not compared.");
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            writer.WriteStartArray("routes"); foreach (var route in measurements)
            {
                var sorted = route.Samples.Order().ToArray(); double median = (sorted[3] + sorted[4]) / 2;
                writer.WriteStartObject(); writer.WriteString("layer", route.Layer); writer.WriteNumber("workers", route.Workers);
                writer.WriteNumber("medianMilliseconds", median); writer.WriteNumber("maximumMilliseconds", sorted[^1]); writer.WriteNumber("medianTickBudgetRatio", median / (1000.0 / 64));
                writer.WriteNumber("allThreadAllocatedBytes", route.Allocated); writer.WriteNumber("allocatedBytesPerTimedTick", route.Allocated / (double)TimedTicks);
                writer.WriteStartArray("samplesMilliseconds"); foreach (double sample in route.Samples) writer.WriteNumberValue(sample); writer.WriteEndArray();
                if (route.PhaseMeans is { } phases)
                {
                    writer.WriteStartObject("meanPhaseMilliseconds"); string[] names = ["preparation", "velocity", "drift", "position", "validation", "total", "positionJoint", "positionGeometry", "positionCorrection",
                        "capsuleBox", "capsuleCapsule", "capsuleSphere", "plane", "shapeBounds"];
                    for (int i = 0; i < names.Length; i++) writer.WriteNumber(names[i], phases[i]); writer.WriteEndObject();
                }
                if (route.PositionIterationReuses is { } iterationReuses) writer.WriteNumber("positionIterationReusesAcross10Ticks", iterationReuses);
                if (route.PositionIterations is { } iterations) writer.WriteNumber("positionIterationsAcross10Ticks", iterations);
                if (route.CoupledFallbacks is { } fallbacks) writer.WriteNumber("coupledFallbacksAcross10Ticks", fallbacks);
                writer.WriteString("finalPhysicsSha256", route.FinalPhysicsHash); writer.WriteString("finalPairSha256", route.FinalPairHash); writer.WriteString("finalGameSha256", route.FinalGameHash); writer.WriteEndObject();
            }
            writer.WriteEndArray(); if (error is not null) { writer.WriteString("errorType", error.GetType().FullName); writer.WriteString("error", error.Message); }
            writer.WriteEndObject(); writer.Flush();
        }
    }
    private static Dictionary<string, string> Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool benchmark = false;
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (key == "--benchmark-cost") { if (benchmark) throw new ArgumentException("Duplicate benchmark flag."); benchmark = true; continue; }
            if (key is not "--midpoint" and not "--baseline-report" and not "--output" and not "--workers" and not "--start-tick" || i + 1 == args.Length
                || !options.TryAdd(key, args[++i])) throw new ArgumentException("Unknown, incomplete or duplicate option.");
        }
        if (!benchmark) throw new ArgumentException("Use --benchmark-cost.");
        foreach (string path in new[] { "--midpoint", "--baseline-report", "--output" })
            if (!options.TryGetValue(path, out var value) || !Path.IsPathFullyQualified(value)) throw new ArgumentException($"Use an absolute {path} path.");
        if (options.GetValueOrDefault("--workers", "0") is not "0" and not "4") throw new ArgumentException("Workers must be exactly 0 or 4.");
        if (options.TryGetValue("--start-tick", out var startTick) && (!long.TryParse(startTick, NumberStyles.None, CultureInfo.InvariantCulture, out long parsedStartTick) || parsedStartTick < 0))
            throw new ArgumentException("Start Tick must be a nonnegative decimal integer.");
        return options;
    }
    private static byte[] Read(string path, int maximum)
    { var info = new FileInfo(path); if (!info.Exists || info.Length is < 1 || info.Length > maximum) throw new ArgumentException("Missing or oversized input."); return File.ReadAllBytes(path); }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] GameFixture(byte[] pair, long tick)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write("RAGGAME2"u8); writer.Write(2u); writer.Write(tick); writer.Write(tick); writer.Write(tick); writer.Write(0L);
        writer.Write(pair.Length); writer.Write(0); writer.Write(pair); writer.Flush(); byte[] payload = stream.ToArray();
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static byte[] Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount); writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length); foreach (var e in result.Events)
        {
            writer.Write(e.Substep); var c = e.Contact; writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.ChildA); writer.Write(c.ChildB); writer.Write(c.FeatureId);
            Vector(writer, c.Point); Vector(writer, c.Normal); writer.Write(c.PenetrationRaw); writer.Write(e.NormalImpulseRaw); Vector(writer, e.TangentImpulse); writer.Write(e.Continuous); writer.Write(e.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length); foreach (var e in result.TriggerEvents) { writer.Write(e.Tick); writer.Write(e.Pair.ColliderA); writer.Write(e.Pair.ColliderB); writer.Write((uint)e.Kind); }
        return stream.ToArray();
    }
    private static void Vector(BinaryWriter writer, PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
}
