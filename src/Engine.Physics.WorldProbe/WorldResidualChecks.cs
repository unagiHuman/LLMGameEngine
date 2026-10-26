using System.Reflection;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.WorldProbe;

// Stage 14 only. The successful stage 13 fixture matrix is not repeated.
internal static class WorldResidualChecks
{
    internal const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private delegate DynamicsStepResult PositionStepCall(RigidDynamicsWorld world, JobScheduler jobs,
        IEnumerable<BodyWrench>? wrenches, IEnumerable<BodyImpulse>? impulses);
    private static readonly PositionStepCall? PositionStep = typeof(RigidDynamicsWorld).GetMethod("StepJobsWithPositionWaves",
        [typeof(JobScheduler), typeof(IEnumerable<BodyWrench>), typeof(IEnumerable<BodyImpulse>)])?.CreateDelegate<PositionStepCall>();
    private static readonly PropertyInfo? Waves = typeof(RigidSolverJobStatistics).GetProperty("PositionWaves");
    private static readonly PropertyInfo? Ranges = typeof(RigidSolverJobStatistics).GetProperty("PositionWaveJobRanges");
    private static readonly PropertyInfo? Groups = typeof(RigidSolverJobStatistics).GetProperty("PositionWaveGroups");
    private static readonly PropertyInfo? NarrowPairs = typeof(RigidSolverJobStatistics).GetProperty("NarrowphaseBodyPairs");
    private static readonly PropertyInfo? NarrowRanges = typeof(RigidSolverJobStatistics).GetProperty("NarrowphaseJobRanges");
    internal static bool HasPositionStep => PositionStep is not null;
    internal static long Observation(RigidSolverJobStatistics value, PropertyInfo? property)
        => property?.GetValue(value) is { } number ? Convert.ToInt64(number, System.Globalization.CultureInfo.InvariantCulture) : 0;
    internal static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? jobs, bool explicitPosition = false)
    {
        if (jobs is null) return world.Step();
        if (explicitPosition && PositionStep is not null) return PositionStep(world, jobs, null, null);
        return world.StepJobs(jobs);
    }
    internal static bool PositionAdopted(RigidSolverJobStatistics stats)
        => Observation(stats, Waves) > 0 && Observation(stats, Ranges) > 0 && Observation(stats, Groups) > 0;
    internal static bool NarrowAdopted(RigidSolverJobStatistics stats)
        => Observation(stats, NarrowPairs) > 0 && Observation(stats, NarrowRanges) > 0;
    internal static void Statistics(Utf8JsonWriter writer, RigidSolverJobStatistics stats)
    {
        writer.WriteStartObject("jobStatistics");
        writer.WriteNumber("positionWaves", Observation(stats, Waves)); writer.WriteNumber("positionWaveJobRanges", Observation(stats, Ranges));
        writer.WriteNumber("positionWaveGroups", Observation(stats, Groups)); writer.WriteNumber("narrowphaseBodyPairs", Observation(stats, NarrowPairs));
        writer.WriteNumber("narrowphaseJobRanges", Observation(stats, NarrowRanges)); writer.WriteEndObject();
    }
    internal static RigidDynamicsWorld Fixture(string name)
    {
        if (name == "dense64") return Program.Fixture(name);
        if (name == "dense64-moving")
        {
            var seed = Program.Fixture("dense64");
            var bodies = seed.Bodies.Select(body => body with { State = body.State with { Velocity = new(S / 64, 0, 0) } }).ToArray();
            return new(bodies, seed.Planes, new(default, FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024);
        }
        if (name == "primitive64")
        {
            long spacing = S / 4 - RigidContactWorld.SlopRaw / 2;
            var bodies = Enumerable.Range(0, 64).Select(i => new ContactBody(new(new((uint)i + 1, RigidShape.Box, S,
                new(S / 8, S / 8, S / 8)), new(i % 8 * spacing, S / 8, i / 8 * spacing), default,
                PhysicsQuaternion.Identity, default))).ToArray();
            return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2),
                scaleProfile: RigidWorldScaleProfile.Test1024);
        }
        if (name == "ladder64")
        {
            // Thirty-two independent lower/upper pairs precede the upper
            // neighbor chain in canonical ID order. The chain connects one
            // Dynamic island while leaving a wide support/pair phase.
            long spacing = S - RigidContactWorld.SlopRaw / 2;
            var sphere = RigidGeometry.Sphere(S / 8);
            var box = RigidGeometry.Box(new(S / 2, S / 8, S / 8));
            var bodies = Enumerable.Range(0, 32).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1, S, sphere,
                new(i * spacing, S / 8, 0))).Concat(Enumerable.Range(0, 32).Select(i =>
                RigidShapeMassProperties.CreateBody((uint)i + 101, S, box, new(i * spacing, 3 * S / 8, 0)))).ToArray();
            return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2),
                scaleProfile: RigidWorldScaleProfile.Test1024);
        }
        throw new ArgumentException(name);
    }
    internal static void Verify(Utf8JsonWriter writer)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var observations = new List<(string Scene, int Workers, bool Explicit, int Tick, RigidSolverJobStatistics Stats)>();
        void Check(bool valid, string name) { Program.Require(valid, name); checks.Add(name); }
        foreach (string name in new[] { "dense64", "primitive64", "ladder64", "dense64-moving" })
        {
            var fixture = Fixture(name); byte[] initial = fixture.Save();
            var serial = RigidDynamicsWorld.Load(initial); var expected = new (byte[] Save, byte[] Events)[2];
            hashes[name + "/initial"] = Program.Hash(initial);
            for (int tick = 0; tick < 2; tick++)
            {
                var result = serial.Step(); expected[tick] = (serial.Save(), Program.Events(result));
                hashes[name + "/tick" + tick + "/save"] = Program.Hash(expected[tick].Save);
                hashes[name + "/tick" + tick + "/events"] = Program.Hash(expected[tick].Events);
            }
            foreach (int workers in new[] { 1, 2, 4 }) foreach (bool explicitPosition in new[] { false, true })
            {
                // The baseline's missing trial API selects its normal Jobs
                // implementation; both products still produce the same public
                // authoritative trace. Trial adoption is a separate assertion.
                using var scheduler = new JobScheduler(workers); var actual = RigidDynamicsWorld.Load(initial);
                for (int tick = 0; tick < 2; tick++)
                {
                    var result = Step(actual, scheduler, explicitPosition); var stats = actual.LastSolverJobStatistics;
                    Check(actual.Save().AsSpan().SequenceEqual(expected[tick].Save)
                        && Program.Events(result).AsSpan().SequenceEqual(expected[tick].Events),
                        name + (explicitPosition ? "-trial" : "-default") + "-worker" + workers + "-tick" + tick);
                    observations.Add((name, workers, explicitPosition, tick, stats));
                    if (PositionStep is not null)
                    {
                        if (workers > 1 && explicitPosition && name is ("dense64" or "primitive64" or "ladder64"))
                            Check(PositionAdopted(stats), name + "-position-adopted-worker" + workers + "-trial" + explicitPosition + "-tick" + tick);
                        if (!explicitPosition || workers == 1)
                            Check(Observation(stats, Waves) == 0 && Observation(stats, Ranges) == 0 && Observation(stats, Groups) == 0,
                                name + "-position-default-or-single-worker" + workers + "-trial" + explicitPosition + "-tick" + tick);
                    }
                    if (name == "dense64-moving" && workers > 1)
                        Check(NarrowAdopted(stats), name + "-real-narrow-worker" + workers + "-tick" + tick);
                    if (tick == 0) actual = RigidDynamicsWorld.Load(actual.Save());
                }
            }
            var fork = fixture.Fork(); fork.Step();
            Check(fixture.Save().AsSpan().SequenceEqual(initial) && fork.Save().AsSpan().SequenceEqual(expected[0].Save), name + "-fork-held");
        }
        // Public failure/retry protects owner publication; pure graph failures
        // separately prove canonical selection and peer drain without forging
        // private World state to force a worker failure.
        var edge = RigidShapeMassProperties.CreateBody(71, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            new(1024 * S - S / 512, 4 * S, 0), velocity: new(S, 0, 0));
        var failureSeed = new RigidDynamicsWorld([edge], settings: new(default, FrictionRaw: S / 2));
        byte[] before = failureSeed.Save(); string? code = null;
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var world = RigidDynamicsWorld.Load(before); string? failure = null;
            try { Step(world, scheduler, true); } catch (RigidBodyException error) { failure = error.Code; }
            code ??= failure;
            Check(failure is not null && failure == code && before.AsSpan().SequenceEqual(world.Save()), "position-entry-late-bound-held-worker" + workers);
            world = world.WithBodyStateChanges([new(71, edge.State, edge.State with { Velocity = default })]).World;
            var serial = RigidDynamicsWorld.Load(world.Save()); var expected = serial.Step(); var actual = Step(world, scheduler, true);
            Check(serial.Save().AsSpan().SequenceEqual(world.Save()) && Program.Events(expected).AsSpan().SequenceEqual(Program.Events(actual)),
                "position-entry-retry-worker" + workers);
        }
        hashes["failure/initial"] = Program.Hash(before); hashes["failure/code"] = code!;
#if WORLD_CONSTRAINT_WAVES
        GraphFaults(Check);
#endif
        writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
        writer.WriteStartArray("observations"); foreach (var item in observations)
        {
            writer.WriteStartObject(); writer.WriteString("scene", item.Scene); writer.WriteNumber("workers", item.Workers);
            writer.WriteBoolean("explicitPosition", item.Explicit); writer.WriteNumber("tick", item.Tick); Statistics(writer, item.Stats); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("authorityHashes");
        foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Stage14 four position/Narrowphase fixtures only, two public Ticks, workers1/2/4, normal and fixed-signature trial entry (missing baseline trial falls back to normal Jobs), midpoint Load and Fork. Full Save/events and late-bound held/retry; linked unchanged pure wave helper verifies first canonical exception after peer drain. Public derived adoption is excluded from common authority hashes. No old143 suite, Legacy/Phase, GPU, private reflection/cache mutation or long-play certification.");
    }
#if WORLD_CONSTRAINT_WAVES
    private static void GraphFaults(Action<bool, string> check)
    {
        var endpoints = new (int A, int B)[64]; endpoints[0] = (0, 1); endpoints[1] = (0, 2); endpoints[2] = (3, 4);
        for (int i = 3; i < endpoints.Length; i++) endpoints[i] = (5 + (i - 3) * 2, 6 + (i - 3) * 2);
        bool[] writable = Enumerable.Repeat(true, 127).ToArray();
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); int drained = 0, sequence = 0, early = 0, canonical = 0; string? failure = null;
            var waves = new RigidConstraintWaves(endpoints, writable, scheduler);
            try
            {
                waves.Execute(row =>
                {
                    if (row == 2) { early = Interlocked.Increment(ref sequence); throw new InvalidOperationException("later-row-early-wave"); }
                    if (row == 1) { canonical = Interlocked.Increment(ref sequence); throw new InvalidOperationException("first-canonical-row"); }
                    if (row >= 3) Interlocked.Increment(ref drained);
                });
            }
            catch (InvalidOperationException error) { failure = error.Message; }
            check(failure == "first-canonical-row" && early > 0 && canonical > early && drained == 61, "position-helper-canonical-fault-drain-worker" + workers);
            scheduler.Schedule(new JobGraph()).Complete();
        }
    }
#endif
}
