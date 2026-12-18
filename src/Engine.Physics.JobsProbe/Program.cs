using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

internal static class Program
{
    private const long S = Fix64.Scale;
    private static readonly List<string> Checks = [];
    private static readonly List<ScenarioReport> Scenarios = [];
    private static readonly List<BenchmarkReport> Benchmarks = [];
    private sealed record Frame(long Tick, string StateHash, string EventHash);
    private sealed record ScenarioReport(string Name, List<Frame> Serial, List<JobReport> Jobs);
    private sealed record JobReport(int Workers, int VelocityJobs, int PositionJobs, int MaxIslands, int SerialVelocity, int SerialPosition, string Fallbacks);
    private sealed record BenchmarkReport(string Name, int Workers, double MedianMs, double MaximumMs, double TotalMs,
        long TotalAllocatedBytes, string StateHash, string EventHash);
    private readonly record struct Input(BodyWrench[] Wrenches, BodyImpulse[] Impulses)
    { internal static Input None => new([], []); }
    private sealed record Scenario(string Name, Func<RigidDynamicsWorld> Create, Func<int, Input>? Input = null,
        Action<RigidDynamicsWorld, int>? Prepare = null);

    private static int Main(string[] args)
    {
        bool serialOnly = args.Contains("--serial-only", StringComparer.Ordinal);
#if JOBS_BASELINE
        serialOnly = true;
#endif
        try
        {
#if !JOBS_BASELINE
            if (args.Contains("--benchmark", StringComparer.Ordinal)) { Benchmark(); Write(true, null); return 0; }
#endif
            foreach (var scenario in Fixtures()) RunScenario(scenario, serialOnly);
#if !JOBS_BASELINE
            if (!serialOnly) { WorkerFailure(); MutableChecks(); }
#endif
            Write(true, null); return 0;
        }
        catch (Exception error) { Write(false, error); return 1; }
    }
    private static void Check(string name, bool condition)
    { if (!condition) throw new InvalidOperationException("Check failed: " + name); Checks.Add(name); }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Same(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
    private static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position, PhysicsVector3 velocity = default,
        long mass = S, bool isStatic = false) => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, velocity, isStatic: isStatic);
    private static ContactBody Legacy(uint id, RigidShape shape, PhysicsVector3 dimensions, PhysicsVector3 position,
        PhysicsVector3 velocity = default, long mass = S, bool isStatic = false) =>
        new(new(new(id, shape, mass, dimensions), position, velocity, PhysicsQuaternion.Identity, default), isStatic);
    private static RigidGeometry Hull()
    {
        var vertices = from x in new[] { -1L, 1L } from y in new[] { -1L, 1L } from z in new[] { -1L, 1L }
                       select new PhysicsVector3(x * S / 4, y * S / 4, z * S / 4);
        return RigidGeometry.ConvexHull(RigidConvexHull.Cook(vertices));
    }
    private static Scenario[] Fixtures() =>
    [
        new("floor-box-capsule-hull-legacy-trigger", FloorMixed),
        new("shared-static-ball-hinge", SharedStatic),
        new("dynamic-contact-and-joint-islands", DynamicPairs),
        new("sleep-settle-wake", SleepFixture, tick => tick == 5 ? new([], [new(1, new(0, S / 4, 0), default)]) : Input.None),
        new("drift-contact-island-join", Drift),
        new("ccd-with-independent-discrete-islands", Ccd),
        new("stabilized-velocity-fallback", Stabilized),
        new("sparse-ids-shared-kinematic-and-free-body", SharedKinematic,
            Prepare: (world, tick) => world.SetKinematicTargets([new(97, new(tick * S / 64, 0, 0), PhysicsQuaternion.Identity)]))
    ];
    private static RigidDynamicsWorld FloorMixed() => new(
        [Shape(1, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new(0, S / 4, 0), new(S / 8, 0, 0)),
         Shape(2, RigidGeometry.Capsule(S / 8, S / 4), new(3 * S, 3 * S / 8, 0)),
         Shape(3, Hull(), new(6 * S, S / 4, 0), new(-S / 8, 0, 0)),
         Legacy(4, RigidShape.Sphere, new(S / 4, 0, 0), new(9 * S, S / 4, 0)),
         Shape(99, RigidGeometry.Box(new(S / 2, S / 2, S / 2)), new(0, S / 4, 0), isStatic: true)],
        [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
        collision: new([new(99, 1, uint.MaxValue, true)]));
    private static RigidDynamicsWorld SharedStatic()
    {
        ContactBody[] bodies =
        [Shape(1, RigidGeometry.Sphere(S / 4), new(-2 * S, 2 * S, 0), new(0, -S / 2, 0)),
         Shape(2, RigidGeometry.Sphere(S / 4), new(2 * S, 2 * S, 0)),
         Shape(99, RigidGeometry.Sphere(S / 4), new(0, 2 * S, 0), isStatic: true)];
        JointDefinition[] joints =
        [new(1, JointKind.BallSocket, 99, 1, new(-2 * S, 0, 0), default, default, default, default, default),
         new(2, JointKind.Hinge, 99, 2, new(2 * S, 0, 0), default, PhysicsVector3.UnitZ, PhysicsVector3.UnitZ,
             PhysicsVector3.UnitX, PhysicsVector3.UnitX, MotorSpeedRaw: S / 4, MaximumMotorTorqueRaw: S, MotorEnabled: true)];
        return new(bodies, settings: new(default, 0, 0, true), joints: joints);
    }
    private static RigidDynamicsWorld DynamicPairs() => new(
        [Shape(1, RigidGeometry.Sphere(S / 4), new(0, S / 4, 0), new(S / 8, 0, 0)),
         Shape(2, RigidGeometry.Sphere(S / 4), new(S / 2, S / 4, 0), new(-S / 8, 0, 0)),
         Shape(3, RigidGeometry.Sphere(S / 4), new(4 * S, S / 4, 0)),
         Shape(4, RigidGeometry.Sphere(S / 4), new(9 * S / 2, S / 4, 0))],
        [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
        [new(1, JointKind.BallSocket, 3, 4, new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default)]);
    private static RigidDynamicsWorld SleepFixture() => new(
        [Shape(1, RigidGeometry.Sphere(S / 4), new(0, S / 4, 0)),
         Shape(2, RigidGeometry.Sphere(S / 4), new(3 * S, S / 4, 0)),
         Shape(3, RigidGeometry.Sphere(S / 4), new(6 * S, S / 4, 0))],
        [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true), sleep: new(QuietTicks: 2));
    private static RigidDynamicsWorld Drift() => new(
        [Shape(1, RigidGeometry.Sphere(S / 4), new(0, 2 * S, 0), new(4 * S, 0, 0)),
         Shape(2, RigidGeometry.Sphere(S / 4), new(S, 2 * S, 0), new(-4 * S, 0, 0)),
         Shape(3, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new(6 * S, S / 4, 0))],
        [new(200, PhysicsVector3.UnitY, 0)], new(default, 0, 0, true));
    private static RigidDynamicsWorld Ccd() => new(
        [Shape(1, RigidGeometry.Sphere(S / 8), new(S / 4, 2 * S, 0), new(-32 * S, 0, 0)),
         Shape(2, RigidGeometry.Sphere(S / 4), new(3 * S, S / 4, 0)),
         Shape(3, RigidGeometry.Sphere(S / 4), new(6 * S, S / 4, 0))],
        [new(100, PhysicsVector3.UnitX, 0), new(200, PhysicsVector3.UnitY, 0)], new(default, S, 0, true), continuousBodies: [1], contactManifoldCcd: true);
    private static RigidDynamicsWorld Stabilized() => new RigidDynamicsWorld(
        [Shape(1, RigidGeometry.Sphere(S / 4), new(0, S / 4, 0)), Shape(2, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new(3 * S, S / 4, 0))],
        [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true), contactManifoldCcd: true).WithStabilizationV19();
    private static RigidDynamicsWorld SharedKinematic() => new(
        [Shape(7, RigidGeometry.Sphere(S / 4), new(-2 * S, S / 2, 0)),
         Shape(41, RigidGeometry.Sphere(S / 4), new(12 * S, 3 * S, 0), new(S / 4, 0, S / 8)),
         Shape(97, RigidGeometry.Box(new(4 * S, S / 4, S)), default, isStatic: true),
         Shape(155, RigidGeometry.Sphere(S / 4), new(20 * S, -4 * S, 5 * S), isStatic: true),
         Shape(203, RigidGeometry.Sphere(S / 4), new(2 * S, S / 2, 0))],
        settings: new(new(0, -8 * S, 0), 0, S / 2, true), kinematicBodies: [97]);

    private static void RunScenario(Scenario scenario, bool serialOnly)
    {
        var serial = scenario.Create(); byte[] initial = serial.Save(); int initialIslands = serial.Islands.Length;
        var states = new List<byte[]>(); var events = new List<byte[]>(); var frames = new List<Frame>(); int triggerCount = 0, ccdCount = 0; bool slept = false, woke = false;
        bool sharedKinematic = scenario.Name.StartsWith("sparse-ids", StringComparison.Ordinal);
        var supported = new HashSet<uint>(); bool freeContact = false;
        var initialUnusedStatic = sharedKinematic ? serial.Bodies.Single(b => b.State.Definition.Id == 155).State : default;
        for (int tick = 1; tick <= 8; tick++)
        {
            scenario.Prepare?.Invoke(serial, tick);
            var input = scenario.Input?.Invoke(tick) ?? Input.None; var result = serial.Step(input.Wrenches, input.Impulses);
            var state = serial.Save(); var eventBytes = Events(result); states.Add(state); events.Add(eventBytes);
            frames.Add(new(serial.Tick, Hash(state), Hash(eventBytes))); triggerCount += result.TriggerEvents.Length; ccdCount += result.ContinuousImpactCount;
            if (tick == 4) slept = serial.SleepStates.Length > 0 && serial.SleepStates.All(s => s.IsSleeping);
            if (tick == 5) woke = serial.SleepStates.Any(s => s.BodyId == 1 && !s.IsSleeping) && serial.SleepStates.Where(s => s.BodyId != 1).All(s => s.IsSleeping);
            if (sharedKinematic)
                foreach (var e in result.Events)
                {
                    freeContact |= e.Contact.BodyA == 41 || e.Contact.BodyB == 41;
                    if (e.NormalImpulseRaw > 0 && (e.Contact.BodyA == 97 || e.Contact.BodyB == 97))
                        supported.Add(e.Contact.BodyA == 97 ? e.Contact.BodyB : e.Contact.BodyA);
                }
        }
        if (scenario.Name.Contains("trigger", StringComparison.Ordinal)) Check("fixture-actual-trigger-events", triggerCount > 0);
        if (scenario.Name.StartsWith("shared-static", StringComparison.Ordinal)) Check("fixture-static-anchor-not-island-bridge", initialIslands == 2 && serial.Islands.Length == 2);
        if (scenario.Name.StartsWith("sleep", StringComparison.Ordinal)) Check("fixture-actual-sleep-and-local-wake", slept && woke);
        if (scenario.Name.StartsWith("drift", StringComparison.Ordinal)) Check("fixture-new-contact-merges-islands", initialIslands == 3 && serial.Islands.Length == 2);
        if (scenario.Name.StartsWith("ccd", StringComparison.Ordinal)) Check("fixture-actual-ccd-impact", ccdCount > 0);
        if (sharedKinematic)
        {
            var bodies = serial.Bodies; var support = bodies.Single(b => b.State.Definition.Id == 97);
            var free = bodies.Single(b => b.State.Definition.Id == 41); var unusedStatic = bodies.Single(b => b.State.Definition.Id == 155);
            Check("fixture-sparse-ids-shared-kinematic-not-island-bridge", initialIslands == 3 && serial.Islands.Length == 3
                && bodies.Select(b => b.State.Definition.Id).SequenceEqual(new uint[] { 7, 41, 97, 155, 203 }));
            Check("fixture-kinematic-rate-target-consumed-and-unused-static-held", support.IsStatic && support.IsKinematic
                && support.State.Position == new PhysicsVector3(8 * S / 64, 0, 0) && support.State.Velocity == PhysicsVector3.UnitX
                && support.State.Orientation == PhysicsQuaternion.Identity && support.State.AngularMomentum == default
                && serial.PendingKinematicTargets.Length == 0 && unusedStatic.IsStatic && !unusedStatic.IsKinematic
                && unusedStatic.State == initialUnusedStatic);
            Check("fixture-shared-moving-support-responds-to-both-dynamics", supported.SetEquals(new uint[] { 7, 203 })
                && bodies.Where(b => b.State.Definition.Id is 7 or 203).All(b => b.State.Velocity.XRaw > 0));
            Check("fixture-free-dynamic-advances-without-island-impulses", !freeContact
                && serial.Contacts.All(c => c.BodyA != 41 && c.BodyB != 41)
                && free.State.Position.XRaw == 12 * S + 8 * S / 256 && free.State.Position.ZRaw == 8 * S / 512
                && free.State.Velocity.XRaw == S / 4 && free.State.Velocity.ZRaw == S / 8
                && free.State.AngularMomentum == default);
        }
        var jobReports = new List<JobReport>(); Scenarios.Add(new(scenario.Name, frames, jobReports));
#if !JOBS_BASELINE
        if (serialOnly) return;
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var candidate = RigidDynamicsWorld.Load(initial);
            int velocity = 0, position = 0, maximum = 0, serialVelocity = 0, serialPosition = 0; RigidSolverJobFallback reasons = 0;
            for (int tick = 1; tick <= 8; tick++)
            {
                scenario.Prepare?.Invoke(candidate, tick);
                var input = scenario.Input?.Invoke(tick) ?? Input.None; var result = candidate.StepJobs(scheduler, input.Wrenches, input.Impulses);
                Same($"{scenario.Name}-w{workers}-tick{tick}-state", states[tick - 1], candidate.Save());
                Same($"{scenario.Name}-w{workers}-tick{tick}-events", events[tick - 1], Events(result));
                var stats = candidate.LastSolverJobStatistics;
                Check($"{scenario.Name}-w{workers}-tick{tick}-statistics-owner", stats.WorkerCount == workers);
                velocity += stats.VelocityIslandJobs; position += stats.PositionIslandJobs; maximum = Math.Max(maximum, stats.MaxIslandCount);
                serialVelocity += stats.SerialVelocityPhases; serialPosition += stats.SerialPositionIterations; reasons |= stats.FallbackReasons;
            }
            jobReports.Add(new(workers, velocity, position, maximum, serialVelocity, serialPosition, reasons.ToString()));
            if (!scenario.Name.StartsWith("stabilized", StringComparison.Ordinal)) Check($"{scenario.Name}-w{workers}-actual-island-velocity-jobs", velocity > 0 && maximum >= 2);
            if (sharedKinematic) Check($"{scenario.Name}-w{workers}-only-two-active-dynamic-islands", maximum == 2);
            if (scenario.Name.StartsWith("floor", StringComparison.Ordinal)) Check($"{scenario.Name}-w{workers}-position-jobs", position > 0);
            if (scenario.Name.StartsWith("sleep", StringComparison.Ordinal)) Check($"{scenario.Name}-w{workers}-sleep-position-fallback", reasons.HasFlag(RigidSolverJobFallback.ActivityPosition));
            if (scenario.Name.StartsWith("shared-static", StringComparison.Ordinal)) Check($"{scenario.Name}-w{workers}-joint-position-fallback", reasons.HasFlag(RigidSolverJobFallback.JointPosition));
            if (scenario.Name.StartsWith("ccd", StringComparison.Ordinal)) Check($"{scenario.Name}-w{workers}-ccd-position-fallback", reasons.HasFlag(RigidSolverJobFallback.CcdPosition));
            if (scenario.Name.StartsWith("stabilized", StringComparison.Ordinal)) Check($"{scenario.Name}-w{workers}-stabilized-velocity-fallback", velocity == 0 && reasons.HasFlag(RigidSolverJobFallback.StabilizedVelocity));
        }
#endif
    }
    private static byte[] Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount);
        writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length);
        foreach (var e in result.Events)
        {
            writer.Write(e.Substep); var c = e.Contact; writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.ChildA); writer.Write(c.ChildB); writer.Write(c.FeatureId);
            Vector(writer, c.Point); Vector(writer, c.Normal); writer.Write(c.PenetrationRaw); writer.Write(e.NormalImpulseRaw);
            Vector(writer, e.TangentImpulse); writer.Write(e.Continuous); writer.Write(e.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length);
        foreach (var e in result.TriggerEvents) { writer.Write(e.Tick); writer.Write(e.Pair.ColliderA); writer.Write(e.Pair.ColliderB); writer.Write((uint)e.Kind); }
        return stream.ToArray();
    }
    private static void Vector(BinaryWriter writer, PhysicsVector3 v) { writer.Write(v.XRaw); writer.Write(v.YRaw); writer.Write(v.ZRaw); }

#if !JOBS_BASELINE
    private static RigidDynamicsWorld Impact(bool overflow) => new(
        [Legacy(1, RigidShape.Sphere, new(S / 2, 0, 0), new(10 * S, 0, 0), PhysicsVector3.UnitX),
         Legacy(2, RigidShape.Sphere, new(S / 2, 0, 0), new(11 * S, 0, 0), -PhysicsVector3.UnitX),
         Legacy(3, RigidShape.Box, new(S / 8, S / 8, S / 8), default, overflow ? new(8 * S, 0, 0) : default, mass: 16 * S),
         Legacy(4, RigidShape.Sphere, new(S / 8, 0, 0), new(S / 4, overflow ? 0 : S / 16, 0), new(-32 * S, 0, 0))], settings: new(default, S));
    private static string Fail(Action action)
    { try { action(); } catch (RigidBodyException error) { return error.Code; } throw new InvalidOperationException("Expected physics rejection."); }
    private static void WorkerFailure()
    {
        // J11b: the original off-centre collision now completes on both paths.
        using var scheduler = new JobScheduler(4);
        var limited = Impact(false); var parallel = RigidDynamicsWorld.Load(limited.Save());
        var serialHit = limited.Step(); var jobHit = parallel.StepJobs(scheduler);
        Check("worker-angular-solver-limited", limited.LastStatistics.AngularClampCount > 0 &&
            limited.LastStatistics.MaximumPreClampAngularSpeedRaw > 16 * S &&
            limited.LastStatistics.AngularClampedBodyCount > 0 && parallel.LastStatistics == limited.LastStatistics &&
            parallel.Bodies.All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
        Same("worker-angular-state", limited.Save(), parallel.Save());
        Same("worker-angular-events", Events(serialHit), Events(jobHit));

        // Keep real worker failure, drain and recovery coverage with a head-on
        // elastic collision exceeding the unchanged linear velocity bound.
        var serial = Impact(true); byte[] initial = serial.Save(); string expected = Fail(() => serial.Step());
        Same("worker-failure-serial-state-held", initial, serial.Save());
        Check("worker-failure-real-solver-rejection", expected == "RIGID_BOUNDS");
        var candidate = RigidDynamicsWorld.Load(initial);
        Check("worker-failure-original-diagnostic", Fail(() => candidate.StepJobs(scheduler)) == expected);
        Same("worker-failure-complete-world-held", initial, candidate.Save());
        Check("worker-failure-last-success-statistics-held", candidate.LastSolverJobStatistics == default);
        BodyImpulse[] recovery = [new(4, new(32 * S, 0, 0), default)];
        var expectedResult = serial.Step(impulses: recovery); var actualResult = candidate.StepJobs(scheduler, impulses: recovery);
        Same("worker-failure-recovery-state", serial.Save(), candidate.Save()); Same("worker-failure-recovery-events", Events(expectedResult), Events(actualResult));
    }
    private static readonly ComponentId CounterA = ComponentId.Parse("91000000-0000-4000-8000-000000000001"), CounterB = ComponentId.Parse("91000000-0000-4000-8000-000000000002");
    private static readonly FieldId FieldA = FieldId.Parse("92000000-0000-4000-8000-000000000001"), FieldB = FieldId.Parse("92000000-0000-4000-8000-000000000002");
    private static EntityId Entity(uint id) => EntityId.Parse($"93000000-0000-4000-8000-{id:000000000000}");
    private static EcsComponent Counter(ComponentId id, FieldId field, long value) => new(id, [new(field, EcsValue.FromInt64(value))]);
    private static EcsSystemInvocation[] Systems() =>
    [new("pose-a", c => { foreach (var id in c.Query(CounterA, EcsPhysicsSession.PoseComponentId)) c.Set(id, Counter(CounterA, FieldA, c.Get(id, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw + c.Tick)); }),
     new("pose-b", c => { foreach (var id in c.Query(CounterB, EcsPhysicsSession.PoseComponentId)) c.Set(id, Counter(CounterB, FieldB, c.Get(id, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.VelocityXField).Raw - c.Tick)); })];
    private static void MutableChecks()
    {
        var physics = new RigidDynamicsWorld([Shape(1, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new(0, S / 4, 0)),
            Shape(2, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new(3 * S, S / 4, 0))], [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true));
        EcsComponentSchema[] schemas = [new(CounterA, "counter-a", 1, [new(FieldA, "value", EcsValueKind.Int64, EcsValue.FromInt64(0))]),
            new(CounterB, "counter-b", 1, [new(FieldB, "value", EcsValueKind.Int64, EcsValue.FromInt64(0))])];
        var serial = new MutableRigidSession(physics, [new(Entity(1), 1), new(Entity(2), 2), new(Entity(200), 200)], schemas,
            systems: [new("pose-a", reads: [EcsPhysicsSession.PoseComponentId], writes: [CounterA]), new("pose-b", reads: [EcsPhysicsSession.PoseComponentId], writes: [CounterB])]);
        foreach (uint id in new uint[] { 1, 2 }) { var handle = serial.Get(Entity(id)).Handle; serial.QueueAdd(handle, Counter(CounterA, FieldA, 0)); serial.QueueAdd(handle, Counter(CounterB, FieldB, 0)); }
        byte[] initial = serial.Save(); var states = new List<byte[]>(); var events = new List<byte[]>();
        for (int tick = 1; tick <= 4; tick++) { var result = serial.Step(systems: Systems()); states.Add(serial.Save()); events.Add(Events(result.Dynamics)); }
        using var scheduler = new JobScheduler(2); var candidate = MutableRigidSession.Load(initial);
        for (int tick = 1; tick <= 4; tick++)
        {
            var result = candidate.StepJobs(scheduler, systems: Systems()); Same($"mutable-physics-and-ecs-tick{tick}-state", states[tick - 1], candidate.Save());
            Same($"mutable-physics-and-ecs-tick{tick}-events", events[tick - 1], Events(result.Dynamics));
        }
        var failed = MutableRigidSession.Load(initial); var failedCalls = Systems(); failedCalls[0] = new("pose-a", _ => throw new InvalidOperationException("postphysics rejection"));
        bool rejected = false; try { failed.StepJobs(scheduler, systems: failedCalls); } catch (InvalidOperationException error) when (error.Message == "postphysics rejection") { rejected = true; }
        Check("mutable-postphysics-failure-reported", rejected); Same("mutable-postphysics-failure-all-state-held", initial, failed.Save());
        failed.StepJobs(scheduler, systems: Systems()); Same("mutable-postphysics-retry", states[0], failed.Save());
    }
    private static RigidDynamicsWorld BenchmarkFixture() => new(
        Enumerable.Range(0, 64).Select(i => Shape((uint)i + 1, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new((i % 8) * 3 * S, S / 4, (i / 8) * 3 * S))),
        [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true));
    private static void Benchmark()
    {
        byte[] initial = BenchmarkFixture().Save(); byte[]? referenceState = null, referenceEvents = null;
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial);
            for (int warm = 0; warm < 2; warm++) if (scheduler is null) world.Step(); else world.StepJobs(scheduler);
            var milliseconds = new double[8]; var outputs = new DynamicsStepResult[8]; long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            for (int tick = 0; tick < milliseconds.Length; tick++)
            {
                long began = Stopwatch.GetTimestamp(); outputs[tick] = scheduler is null ? world.Step() : world.StepJobs(scheduler);
                milliseconds[tick] = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            }
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore; byte[] state = world.Save();
            byte[] eventBytes = outputs.SelectMany(Events).ToArray();
            if (referenceState is null) { referenceState = state; referenceEvents = eventBytes; }
            else { Same($"benchmark-w{workers}-state", referenceState, state); Same($"benchmark-w{workers}-events", referenceEvents!, eventBytes); }
            double[] sorted = milliseconds.Order().ToArray(); Benchmarks.Add(new("64 independent Box floor islands; warm2 + timed8", workers,
                (sorted[3] + sorted[4]) / 2, sorted[^1], milliseconds.Sum(), allocated, Hash(state), Hash(eventBytes)));
        }
    }
#endif
    private static void Write(bool passed, Exception? error)
    {
        using var stream = Console.OpenStandardOutput(); using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject(); json.WriteString("contract", "physics-island-jobs-focused-v1"); json.WriteBoolean("passed", passed); json.WriteNumber("checkCount", Checks.Count);
        json.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        json.WriteStartArray("checks"); foreach (string name in Checks) json.WriteStringValue(name); json.WriteEndArray();
        json.WriteStartArray("scenarios"); foreach (var scenario in Scenarios)
        {
            json.WriteStartObject(); json.WriteString("name", scenario.Name); json.WriteStartArray("serialTicks");
            foreach (var frame in scenario.Serial) { json.WriteStartObject(); json.WriteNumber("tick", frame.Tick); json.WriteString("stateHash", frame.StateHash); json.WriteString("eventHash", frame.EventHash); json.WriteEndObject(); }
            json.WriteEndArray(); json.WriteStartArray("jobs"); foreach (var jobs in scenario.Jobs)
            {
                json.WriteStartObject(); json.WriteNumber("workers", jobs.Workers); json.WriteNumber("velocityIslandJobs", jobs.VelocityJobs); json.WriteNumber("positionIslandJobs", jobs.PositionJobs);
                json.WriteNumber("maxIslandCount", jobs.MaxIslands); json.WriteNumber("serialVelocityPhases", jobs.SerialVelocity); json.WriteNumber("serialPositionIterations", jobs.SerialPosition); json.WriteString("fallbackReasons", jobs.Fallbacks); json.WriteEndObject();
            }
            json.WriteEndArray(); json.WriteEndObject();
        }
        json.WriteEndArray(); json.WriteStartArray("benchmarks"); foreach (var benchmark in Benchmarks)
        {
            json.WriteStartObject(); json.WriteString("name", benchmark.Name); json.WriteNumber("workers", benchmark.Workers); json.WriteNumber("medianMs", benchmark.MedianMs);
            json.WriteNumber("maximumMs", benchmark.MaximumMs); json.WriteNumber("totalMs", benchmark.TotalMs); json.WriteNumber("totalManagedAllocatedBytes", benchmark.TotalAllocatedBytes);
            json.WriteString("stateHash", benchmark.StateHash); json.WriteString("eventHash", benchmark.EventHash); json.WriteEndObject();
        }
        json.WriteEndArray(); if (error is not null) { json.WriteString("errorType", error.GetType().FullName); json.WriteString("error", error.Message); }
        json.WriteEndObject(); json.Flush();
    }
}
