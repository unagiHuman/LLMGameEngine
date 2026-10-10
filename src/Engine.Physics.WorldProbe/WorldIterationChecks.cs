using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.WorldProbe;

// Stage15 steps one/two are exact-result optimizations. This common diagnostic
// is overlaid unchanged onto each immutable predecessor/candidate pair.
internal static class WorldIterationChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    // Fixed-name public metadata is observed only outside timing. The exact
    // predecessor has no property and reports zero without private reflection.
    private static readonly PropertyInfo? PoseReuseProperty = typeof(RigidSolverJobStatistics).GetProperty("VelocityPoseValidationReuses");
    private static long PoseReuses(RigidSolverJobStatistics statistics)
        => PoseReuseProperty?.GetValue(statistics) is { } number ? Convert.ToInt64(number, System.Globalization.CultureInfo.InvariantCulture) : 0;
    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2);
    private static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? jobs)
        => jobs is null ? world.Step() : world.StepJobs(jobs);

    private static ContactBody Box(uint id, PhysicsVector3 position, bool isStatic = false)
        => RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), position, isStatic: isStatic);

    internal static RigidDynamicsWorld Fixture(string name)
    {
        if (name is "dense64" or "joint-fallback") return Program.Fixture(name == "dense64" ? name : "coupled6");
        if (name == "dense64-moving")
        {
            var seed = Program.Fixture("dense64");
            return new(seed.Bodies.Select(body => body with { State = body.State with { Velocity = new(S / 64, 0, 0) } }),
                seed.Planes, new(default, FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024);
        }
        if (name == "geometry-plane-static")
        {
            var world = new RigidDynamicsWorld([Box(11, new(0, S / 8, 0)),
                Box(71, new(S / 4 - RigidContactWorld.SlopRaw / 2, S / 8, 0), true)],
                [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2));
            Program.Require(world.Contacts.Any(c => c.BodyB == Floor) && world.Contacts.Any(c => c.BodyB == 71),
                "iterations15-geometry-plane-and-static-contacts");
            return world;
        }
        if (name == "rotated-geometry-plane")
        {
            var q = new PhysicsQuaternion(S / 4, S / 5, S / 7, S);
            Program.Require(q.TryNormalize(out q), "iterations15-rotation-normalize"); q = q.Canonicalize();
            var matrix = q.ToMatrix3();
            long height = PhysicsVector3.Dot(new(Math.Abs(matrix.M21Raw), Math.Abs(matrix.M22Raw), Math.Abs(matrix.M23Raw)),
                new(S / 8, S / 8, S / 8)).Raw - RigidContactWorld.SlopRaw / 2;
            var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            var world = new RigidDynamicsWorld([RigidShapeMassProperties.CreateBody(17, S, geometry, new(0, height, 0),
                orientation: q, angularMomentum: new(S / 4096, S / 8192, S / 12288))],
                [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2));
            Program.Require(world.Contacts.Any(c => c.BodyB == Floor), "iterations15-rotated-plane-contact"); return world;
        }
        if (name == "raw-fallback")
        {
            ContactBody Raw(uint id, long x) => new(new(new(id, RigidShape.Box, S, new(S / 8, S / 8, S / 8)),
                new(x, S / 8, 0), default, PhysicsQuaternion.Identity, default));
            return new([Raw(13, 0), Raw(79, S / 4 - RigidContactWorld.SlopRaw / 2)],
                [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2));
        }
        throw new ArgumentException(name);
    }

    internal static void Verify(Utf8JsonWriter writer)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var observations = new List<(string Fixture, int Workers, int Tick, long PoseReuses)>();
        void Check(bool valid, string name) { Program.Require(valid, name); checks.Add(name); }
        foreach (string name in new[] { "dense64", "geometry-plane-static", "rotated-geometry-plane", "raw-fallback", "joint-fallback" })
        {
            var seed = Fixture(name); byte[] initial = seed.Save();
            Check(initial.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(initial).Save()), name + "-initial-codec");
            var reference = RigidDynamicsWorld.Load(initial); var expected = new (byte[] Save, byte[] Events)[2];
            hashes[name + "/initial"] = Program.Hash(initial);
            for (int tick = 0; tick < 2; tick++)
            {
                var result = reference.Step(); expected[tick] = (reference.Save(), Program.Events(result));
                hashes[name + "/tick" + tick + "/save"] = Program.Hash(expected[tick].Save);
                hashes[name + "/tick" + tick + "/events"] = Program.Hash(expected[tick].Events);
            }
            foreach (int workers in new[] { 1, 2, 4 })
            {
                using var scheduler = new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial);
                for (int tick = 0; tick < 2; tick++)
                {
                    var actual = world.StepJobs(scheduler);
                    Check(world.Save().AsSpan().SequenceEqual(expected[tick].Save)
                        && Program.Events(actual).AsSpan().SequenceEqual(expected[tick].Events), name + "-worker" + workers + "-tick" + tick);
                    var statistics = world.LastSolverJobStatistics;
                    long poseReuses = PoseReuses(statistics); observations.Add((name, workers, tick, poseReuses));
                    if (PoseReuseProperty is not null && workers == 1 && name is ("dense64" or "rotated-geometry-plane"))
                        Check(poseReuses > 0,
                            name + "-pose-validation-single-worker-gate" + workers + "-tick" + tick);
                    if (workers > 1 || name is "raw-fallback" or "joint-fallback")
                        Check(poseReuses == 0, name + "-pose-validation-fallback-worker" + workers + "-tick" + tick);
                    Check(statistics.PositionWaves == 0 && statistics.PositionWaveJobRanges == 0 && statistics.PositionWaveGroups == 0,
                        name + "-default-position-waves-disabled-worker" + workers + "-tick" + tick);
                    if (tick == 0)
                    {
                        byte[] middle = world.Save(); world = RigidDynamicsWorld.Load(middle);
                        Check(middle.AsSpan().SequenceEqual(world.Save()), name + "-mid-load-worker" + workers);
                    }
                }
            }
            var fork = seed.Fork(); var forkResult = fork.Step();
            Check(seed.Save().AsSpan().SequenceEqual(initial) && fork.Save().AsSpan().SequenceEqual(expected[0].Save)
                && Program.Events(forkResult).AsSpan().SequenceEqual(expected[0].Events), name + "-fork-held");
        }
        var edge = RigidShapeMassProperties.CreateBody(71, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            new(1024 * S - S / 512, 4 * S, 0), velocity: new(S, 0, 0));
        var failureSeed = new RigidDynamicsWorld([edge], settings: new(default, FrictionRaw: S / 2));
        byte[] before = failureSeed.Save(); hashes["late-bound/initial"] = Program.Hash(before);
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = RigidDynamicsWorld.Load(before);
            string? code = null; try { Step(world, scheduler); } catch (RigidBodyException error) { code = error.Code; }
            Check(code == "DYNAMICS_BOUNDS" && before.AsSpan().SequenceEqual(world.Save()), "late-bound-held-worker" + workers);
            world = world.WithBodyStateChanges([new(71, edge.State, edge.State with { Velocity = default })]).World;
            var reference = RigidDynamicsWorld.Load(world.Save()); var expected = reference.Step(); var actual = Step(world, scheduler);
            Check(reference.Save().AsSpan().SequenceEqual(world.Save()) && Program.Events(expected).AsSpan().SequenceEqual(Program.Events(actual)),
                "late-bound-retry-worker" + workers);
            if (workers == 0)
            {
                hashes["late-bound/code"] = code!; hashes["late-bound/retry-save"] = Program.Hash(world.Save());
                hashes["late-bound/retry-events"] = Program.Hash(Program.Events(actual));
            }
        }
        writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
        writer.WriteStartArray("observations"); foreach (var observation in observations)
        {
            writer.WriteStartObject(); writer.WriteString("fixture", observation.Fixture); writer.WriteNumber("workers", observation.Workers);
            writer.WriteNumber("tick", observation.Tick); writer.WriteNumber("velocityPoseValidationReuses", observation.PoseReuses); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartObject("authorityHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Stage15 exact optimization steps1/2 only: five GeometryBox/rotatedBox/Plane/Static/raw/Joint fixtures, serial reference and workers1/2/4 for two Ticks, midpoint Load and Fork, late-bound owner Save held and repaired-input retry. Full Save/events across predecessor/candidate; ordinary position waves stay disabled. Step1 v2 uses the revised owner serial/worker1 validation-reuse policy: Geometry Box worker1 adopts, workers2/4 and raw/Joint retain zero. Prior v1 Jobs regressions remain in their original frozen output; this is a changed eligibility policy, not repeated timing of the same candidate. No early-exit numeric mode, private reflection/receipt/cache mutation, old143/Numeric/Session/GPU/Console or long-play certification.");
    }

    internal static void Measure(Utf8JsonWriter writer, bool serialOnly = false)
    {
        const int warm = 32, count = 32;
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("timingEnabled", false);
        writer.WriteString("costScope", serialOnly ? "Serial" : "All");
        writer.WriteStartArray("windows");
        (string Name, int Workers)[] cells = serialOnly ? [("dense64", 0)] : [("dense64", 0), ("dense64", 4), ("dense64-moving", 4)];
        foreach (var cell in cells)
        {
            using var scheduler = cell.Workers == 0 ? null : new JobScheduler(cell.Workers);
            var world = Fixture(cell.Name); byte[] initial = world.Save();
            for (int i = 0; i < warm; i++) Step(world, scheduler);
            byte[] start = world.Save(); var samples = new Sample[count];
            long totalAllocated = GC.GetTotalAllocatedBytes(true); int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
            long window = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long allocation = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long clock = Stopwatch.GetTimestamp(); _ = Step(world, scheduler);
                double wall = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                samples[i] = new(wall, GC.GetTotalAllocatedBytes(false) - allocation, GC.CollectionCount(0) - g0,
                    GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
            }
            double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - totalAllocated;
            int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
            byte[] final = world.Save(); var reference = RigidDynamicsWorld.Load(start); var replay = RigidDynamicsWorld.Load(start);
            using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); bool narrowAdopted = cell.Name == "dense64-moving";
            long replayPoseReuses = 0; bool allReplayPoseReuses = PoseReuseProperty is not null && scheduler is not null;
            for (int i = 0; i < count; i++)
            {
                var expected = reference.Step(); var actual = Step(replay, scheduler); byte[] expectedEvents = Program.Events(expected);
                Program.Require(expectedEvents.AsSpan().SequenceEqual(Program.Events(actual)), "cost15-untimed-event-replay-" + cell.Name);
                events.AppendData(expectedEvents);
                var statistics = replay.LastSolverJobStatistics;
                long poseReuses = PoseReuses(statistics); replayPoseReuses += poseReuses; allReplayPoseReuses &= poseReuses > 0;
                if (PoseReuseProperty is not null && scheduler is not null)
                    Program.Require(scheduler.WorkerCount == 1 ? poseReuses > 0 : poseReuses == 0,
                        "cost15-pose-validation-single-worker-gate-untimed-replay");
                Program.Require(statistics.PositionWaves == 0 && statistics.PositionWaveJobRanges == 0 && statistics.PositionWaveGroups == 0,
                    "cost15-default-position-waves-disabled");
                if (cell.Name == "dense64-moving") narrowAdopted &= statistics.NarrowphaseBodyPairs > 0 && statistics.NarrowphaseJobRanges > 0;
            }
            Program.Require(final.AsSpan().SequenceEqual(reference.Save()) && final.AsSpan().SequenceEqual(replay.Save()),
                "cost15-untimed-full-replay-" + cell.Name);
            if (cell.Name == "dense64-moving") Program.Require(narrowAdopted, "cost15-moving-real-narrow-jobs-untimed-replay");
            writer.WriteStartObject(); writer.WriteString("fixture", cell.Name); writer.WriteNumber("workers", cell.Workers);
            writer.WriteNumber("bodies", world.Bodies.Length); writer.WriteString("initialSaveSha256", Program.Hash(initial));
            writer.WriteString("startSaveSha256", Program.Hash(start)); writer.WriteString("finalSaveSha256", Program.Hash(final));
            writer.WriteString("untimedEventTraceSha256", Convert.ToHexStringLower(events.GetHashAndReset()));
            var ordered = samples.Select(sample => sample.Wall).Order().ToArray();
            writer.WriteNumber("windowMilliseconds", elapsed); writer.WriteNumber("meanMilliseconds", samples.Average(sample => sample.Wall));
            writer.WriteNumber("medianMilliseconds", ordered[(count - 1) / 2]); writer.WriteNumber("p95Milliseconds", ordered[(int)Math.Ceiling(.95 * count) - 1]);
            writer.WriteNumber("maxMilliseconds", ordered[^1]); writer.WriteNumber("exceed15_625", ordered.Count(value => value > 15.625));
            writer.WriteNumber("hostManagedAllThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / count);
            writer.WriteStartArray("collections"); foreach (int collection in collections) writer.WriteNumberValue(collection); writer.WriteEndArray();
            writer.WriteStartArray("ticks"); foreach (var sample in samples)
            {
                writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", sample.Wall); writer.WriteNumber("allocatedBytes", sample.Allocated);
                writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteBoolean("allUntimedReplayNarrowphaseAdopted", narrowAdopted);
            writer.WriteNumber("untimedReplayVelocityPoseValidationReuses", replayPoseReuses);
            writer.WriteBoolean("allUntimedReplayVelocityPoseValidationReuses", allReplayPoseReuses); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", (serialOnly
            ? "Stage15 revised Step1 v2 eligibility policy, one dense64 serial whole-Tick cell. The prior v1 Jobs regressions stay in their original frozen output; the revised candidate is limited to owner serial/worker1, not repeated timing of the same candidate. "
            : "Stage15 three whole-Tick cells only: dense64 serial/normalJobs4 and moving normalJobs4. ")
            + "Warm32/measured32, timingOFF natural GC/JIT. No getter, Save/Load, JSON/hash, derived statistics, constructor or replay inside measured window. Clock/all-thread GC accounting adds diagnostic bookkeeping. Measured event arrays are discarded; measured final full Save equals both untimed serial and same-route replay, whose complete events are compared. Narrowphase adoption checked on every untimed same-scene replay Tick, not directly observed during measured Ticks. No forced GC, phase profile, repeat search for faster results, early-exit mode, old143/Numeric/Session/GPU/Console/SDK, host64Hz or long-play certification.");
    }
}
