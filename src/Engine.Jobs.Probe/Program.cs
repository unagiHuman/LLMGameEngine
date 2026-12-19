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
    private static readonly List<string> Checks = [];
    private static readonly Dictionary<string, string> Hashes = [];
    private static readonly ComponentId[] Components = Enumerable.Range(1, 4)
        .Select(i => ComponentId.Parse($"81000000-0000-4000-8000-{i:000000000000}")).ToArray();
    private static readonly FieldId[] Fields = Enumerable.Range(1, 4)
        .Select(i => FieldId.Parse($"82000000-0000-4000-8000-{i:000000000000}")).ToArray();
    private static readonly EcsComponentSchema[] Schemas = Components.Select((id, i) => new EcsComponentSchema(id, $"counter-{i}", 1,
        [new(Fields[i], "value", EcsValueKind.Int64, EcsValue.FromInt64(0))])).ToArray();
    private static readonly EntityId Primary = Entity(1), Lifecycle = Entity(99);

    private static int MainEntry()
    {
        try
        {
            RuntimeChecks(); ReuseChecks(); EcsChecks(); PhysicsChecks(); FixedPhysicsChecks(); WriteSummary(true, null); return 0;
        }
        catch (Exception error) { WriteSummary(false, error); return 1; }
    }
    private static int Main(string[] args) => MainEntry();
    private static EntityId Entity(int id) => EntityId.Parse($"83000000-0000-4000-8000-{id:000000000000}");
    private static EcsComponent Value(int component, long value) => new(Components[component], [new(Fields[component], EcsValue.FromInt64(value))]);
    private static EcsEntityDefinition Definition(EntityId id, long value = 0) => new(id, "entity/" + id, Components.Select((_, i) => Value(i, value)));
    private static long Read(EcsSystemContext context, EntityId id, int component) => context.Get(id, Components[component]).Get(Fields[component]).Raw;
    private static void Check(string name, bool passed)
    {
        if (!passed) throw new InvalidOperationException("Check failed: " + name);
        Checks.Add(name);
    }
    private static T Throws<T>(string name, Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { Checks.Add(name); return error; }
        throw new InvalidOperationException("Expected " + typeof(T).Name + ": " + name);
    }
    private static void Same(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
    private static void Hash(string name, byte[] bytes) => Hashes.Add(name, Convert.ToHexStringLower(SHA256.HashData(bytes)));

    private static void RuntimeChecks()
    {
        foreach (int workers in new[] { 2, 4 })
        {
            using var scheduler = new JobScheduler(workers);
            using var allStarted = new CountdownEvent(workers);
            var threads = new HashSet<int>(); var gate = new object(); int active = 0, peak = 0;
            var graph = new JobGraph();
            for (int i = 0; i < workers; i++) graph.Add(() =>
            {
                lock (gate) { threads.Add(Environment.CurrentManagedThreadId); active++; peak = Math.Max(peak, active); }
                allStarted.Signal();
                if (!allStarted.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Workers did not overlap.");
                lock (gate) active--;
            });
            scheduler.Schedule(graph).Complete();
            Check($"workers-{workers}-real-overlap", peak == workers && threads.Count == workers && active == 0);
            int[] values = new int[13]; int rangeCalls = 0; var ranges = new JobGraph();
            var join = ranges.AddParallelFor(values.Length, 3, (start, count) =>
            {
                Interlocked.Increment(ref rangeCalls);
                for (int n = start; n < start + count; n++) values[n] = n * n;
            });
            bool published = false;
            ranges.Add(() => published = values.SequenceEqual(Enumerable.Range(0, values.Length).Select(n => n * n)), join);
            scheduler.Schedule(ranges).Complete();
            Check($"workers-{workers}-parallel-for-join", published && rangeCalls == 5);
        }
        using var reusable = new JobScheduler(4);
        var dependencies = new JobGraph(); int left = 0, right = 0, sum = 0;
        var a = dependencies.Add(() => left = 17); var b = dependencies.Add(() => right = 25);
        dependencies.Add(() => sum = left + right, a, b);
        var completion = reusable.Schedule(dependencies); completion.Complete(); completion.Complete();
        Check("dependency-visibility-and-idempotent-complete", sum == 42);
        var other = new JobGraph(); var foreign = other.Add(() => { });
        Throws<ArgumentException>("default-handle-rejected", () => dependencies.Add(() => { }, default(JobHandle)));
        Throws<ArgumentException>("foreign-handle-rejected", () => dependencies.Add(() => { }, foreign));

        using var failedTogether = new CountdownEvent(2);
        int independentFinished = 0, descendantRan = 0; var failing = new JobGraph();
        var first = failing.Add(() =>
        {
            failedTogether.Signal();
            if (!failedTogether.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Failure peer not started.");
            throw new InvalidOperationException("first failure");
        });
        failing.Add(() =>
        {
            failedTogether.Signal();
            if (!failedTogether.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Failure peer not started.");
            throw new InvalidOperationException("second failure");
        });
        failing.Add(() => Interlocked.Increment(ref descendantRan), first);
        failing.Add(() => Interlocked.Increment(ref independentFinished));
        var failure = Throws<JobExecutionException>("job-failure-reported", () => reusable.Schedule(failing).Complete());
        Check("lowest-index-failure-and-drain", failure.JobIndex == 0 && failure.InnerException?.Message == "first failure"
            && independentFinished == 1 && descendantRan == 0);
        var recovery = new JobGraph(); int recovered = 0; recovery.Add(() => recovered++);
        reusable.Schedule(recovery).Complete(); Check("scheduler-reusable-after-failure", recovered == 1);
        reusable.Schedule(new JobGraph()).Complete(); Check("empty-graph-completes", true);
        var emptyRange = new JobGraph(); bool emptyRan = false;
        var emptyJoin = emptyRange.AddParallelFor(0, 1, (_, _) => throw new InvalidOperationException("Empty callback ran."));
        emptyRange.Add(() => emptyRan = true, emptyJoin); reusable.Schedule(emptyRange).Complete();
        Check("empty-range-join-completes", emptyRan);
        var bounded = new JobGraph();
        Throws<InvalidOperationException>("huge-range-rejected", () => bounded.AddParallelFor(int.MaxValue, 1, (_, _) => { }));
        Check("huge-range-rejection-atomic", bounded.Count == 0);
        using (var release = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        {
            var snapshot = new JobGraph(); int firstRun = 0, laterRun = 0;
            snapshot.Add(() => { began.Set(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Snapshot gate."); firstRun++; });
            var running = reusable.Schedule(snapshot);
            if (!began.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Snapshot worker not started.");
            try
            {
                Throws<InvalidOperationException>("active-scheduler-rejects-second-graph", () => reusable.Schedule(new JobGraph()));
                snapshot.Add(() => laterRun++);
            }
            finally { release.Set(); }
            running.Complete(); Check("submitted-graph-snapshot-is-owned", firstRun == 1 && laterRun == 0);
            reusable.Schedule(snapshot).Complete(); Check("later-graph-append-submit", firstRun == 2 && laterRun == 1);
        }
        var workerGuards = new JobGraph(); int rejected = 0;
        workerGuards.Add(() =>
        {
            try { reusable.Schedule(new JobGraph()); } catch (InvalidOperationException) { rejected++; }
            try { completion.Complete(); } catch (InvalidOperationException) { rejected++; }
            try { reusable.Dispose(); } catch (InvalidOperationException) { rejected++; }
        });
        reusable.Schedule(workerGuards).Complete(); Check("worker-nested-scheduler-calls-rejected", rejected == 3);
        var disposed = new JobScheduler(1); disposed.Dispose(); disposed.Dispose();
        Throws<ObjectDisposedException>("disposed-scheduler-rejected", () => disposed.Schedule(new JobGraph()));
        using var activeScheduler = new JobScheduler(2);
        using var activeBegan = new ManualResetEventSlim(); using var disposeEntered = new ManualResetEventSlim();
        using var activeRelease = new ManualResetEventSlim(); bool activeFinished = false; Exception? disposeFailure = null;
        var activeGraph = new JobGraph();
        activeGraph.Add(() =>
        {
            activeBegan.Set();
            if (!activeRelease.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Active dispose release gate.");
            activeFinished = true;
        });
        var activeCompletion = activeScheduler.Schedule(activeGraph);
        var disposer = new Thread(() =>
        {
            disposeEntered.Set();
            try { activeScheduler.Dispose(); } catch (Exception failureDuringDispose) { disposeFailure = failureDuringDispose; }
        }) { IsBackground = true };
        try
        {
            if (!activeBegan.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Active dispose worker did not start.");
            disposer.Start();
            if (!disposeEntered.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Disposer did not start.");
            var disposalProbe = new JobGraph();
            if (!SpinWait.SpinUntil(() =>
            {
                try { activeScheduler.Schedule(disposalProbe); return false; }
                catch (ObjectDisposedException) { return true; }
                catch (InvalidOperationException) { return false; }
            }, TimeSpan.FromSeconds(5))) throw new TimeoutException("Disposing state was not entered while the graph was active.");
        }
        finally { activeRelease.Set(); }
        if (!disposer.Join(TimeSpan.FromSeconds(5))) throw new TimeoutException("Disposer did not drain the active graph.");
        activeCompletion.Complete();
        Check("dispose-active-graph-drains-and-completion-survives", activeFinished && disposeFailure is null);
        Throws<ObjectDisposedException>("active-disposed-scheduler-rejected", () => activeScheduler.Schedule(new JobGraph()));
    }

    // jobs zero-alloc: ScheduleAndComplete keeps the graph's run state; results, failures and guards equal Schedule().Complete().
    private static int s_reuseCount;
    private static void ReuseChecks()
    {
        foreach (var workers in new[] { 0, 2, 6 })
        {
            using var scheduler = workers == 0 ? JobScheduler.CreateInline() : new JobScheduler(workers);
            string tag = workers == 0 ? "inline" : $"workers-{workers}";
            // A graph like SoftStep's: ranges, a join, a job after the join that reads what the ranges wrote.
            var values = new long[8]; long total = 0;
            var graph = new JobGraph();
            var join = graph.AddParallelFor(values.Length, 2, (start, count) => { for (int i = start; i < start + count; i++) values[i] += i + 1; });
            graph.Add(() => { long t = 0; foreach (var v in values) t += v; total = t; Interlocked.Increment(ref s_reuseCount); }, join);
            s_reuseCount = 0;
            scheduler.ScheduleAndComplete(graph); scheduler.ScheduleAndComplete(graph);
            long before = GC.GetTotalAllocatedBytes(true);
            for (int k = 0; k < 200; k++) scheduler.ScheduleAndComplete(graph);
            long allocated = GC.GetTotalAllocatedBytes(true) - before;
            Check($"reuse-{tag}-results", s_reuseCount == 202 && total == 202L * 36);
            Check($"reuse-{tag}-no-allocation", allocated == 0);
            if (allocated != 0) Console.Error.WriteLine($"reuse-{tag}: {allocated} B over 200 runs");
            // A graph changed after a run gets a new copy (the Schedule snapshot rule).
            int later = 0; graph.Add(() => later++);
            scheduler.ScheduleAndComplete(graph);
            Check($"reuse-{tag}-changed-graph", later == 1 && s_reuseCount == 203);
            // Failures: the same report as Schedule().Complete(), every time.
            var failing = new JobGraph(); int independent = 0, descendant = 0;
            var first = failing.Add(() => throw new InvalidOperationException("first failure"));
            failing.Add(() => throw new InvalidOperationException("second failure"));
            failing.Add(() => Interlocked.Increment(ref descendant), first);
            failing.Add(() => Interlocked.Increment(ref independent));
            var viaSchedule = Throws<JobExecutionException>($"reuse-{tag}-schedule-failure", () => scheduler.Schedule(failing).Complete());
            var once = Throws<JobExecutionException>($"reuse-{tag}-failure", () => scheduler.ScheduleAndComplete(failing));
            var twice = Throws<JobExecutionException>($"reuse-{tag}-failure-again", () => scheduler.ScheduleAndComplete(failing));
            Check($"reuse-{tag}-failure-report", once.JobIndex == viaSchedule.JobIndex && twice.JobIndex == 0 && once.Message == viaSchedule.Message
                && once.InnerException?.Message == "first failure" && twice.InnerException?.Message == "first failure" && independent == 3 && descendant == 0);
            scheduler.ScheduleAndComplete(graph); Check($"reuse-{tag}-after-failure", s_reuseCount == 204);
            scheduler.ScheduleAndComplete(new JobGraph()); Check($"reuse-{tag}-empty-graph", true);
            // A job may not schedule (the worker guard).
            var guard = new JobGraph(); int rejected = 0;
            guard.Add(() => { try { scheduler.ScheduleAndComplete(new JobGraph()); } catch (InvalidOperationException) { rejected++; } });
            scheduler.ScheduleAndComplete(guard); Check($"reuse-{tag}-worker-call-rejected", rejected == 1);
        }
        // An active Schedule rejects ScheduleAndComplete with the same exception.
        using (var scheduler = new JobScheduler(2))
        using (var release = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        {
            var gated = new JobGraph(); gated.Add(() => { began.Set(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Reuse gate."); });
            var running = scheduler.Schedule(gated);
            if (!began.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Reuse worker not started.");
            try { Throws<InvalidOperationException>("reuse-active-scheduler-rejected", () => scheduler.ScheduleAndComplete(new JobGraph())); }
            finally { release.Set(); }
            running.Complete();
        }
        // One graph on two schedulers at the same time: each submission has its own run state.
        using (var a = new JobScheduler(1))
        using (var b = new JobScheduler(1))
        using (var both = new CountdownEvent(2))
        {
            int ran = 0; var shared = new JobGraph();
            shared.Add(() => { Interlocked.Increment(ref ran); both.Signal(); if (!both.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Second submission did not run alongside."); });
            Exception? other = null;
            var thread = new Thread(() => { try { a.ScheduleAndComplete(shared); } catch (Exception e) { other = e; } }) { IsBackground = true };
            thread.Start();
            b.ScheduleAndComplete(shared);
            if (!thread.Join(TimeSpan.FromSeconds(5))) throw new TimeoutException("First submission did not finish.");
            Check("reuse-one-graph-two-schedulers", ran == 2 && other is null);
        }
        var disposed = new JobScheduler(1); disposed.Dispose();
        Throws<ObjectDisposedException>("reuse-disposed-scheduler-rejected", () => disposed.ScheduleAndComplete(new JobGraph()));
    }

    private static EcsSystemDefinition[] Definitions() =>
    [
        new("a", writes: [Components[0]]),
        new("b", writes: [Components[1]]),
        new("c", reads: [Components[0]], writes: [Components[2]]),
        new("random-a", writes: [Components[0]], usesRandom: true),
        new("random-b", writes: [Components[1]], usesRandom: true),
        new("structures", writes: Components, allowsStructure: true),
        new("combine", reads: Components[..3], writes: [Components[3]])
    ];
    private static EcsSystemInvocation[] Invocations() =>
    [
        new("a", context => { foreach (var id in context.Query(Components[0])) context.Set(id, Value(0, Read(context, id, 0) + context.Tick)); }),
        new("b", context => { foreach (var id in context.Query(Components[1])) context.Set(id, Value(1, Read(context, id, 1) + 3 * context.Tick)); }),
        new("c", context => { foreach (var id in context.Query(Components[0], Components[2])) context.Set(id, Value(2, 2 * Read(context, id, 0))); }),
        new("random-a", context => { foreach (var id in context.Query(Components[0])) context.Set(id, Value(0, Read(context, id, 0) + context.NextRandomUInt32())); }),
        new("random-b", context => { foreach (var id in context.Query(Components[1])) context.Set(id, Value(1, Read(context, id, 1) + context.NextRandomUInt32())); }),
        new("structures", context => context.Queue(new(EcsCommandKind.Set, new(0, 1), Component: Value(0, 1000 + context.Tick)))),
        new("combine", context => { foreach (var id in context.Query(Components)) context.Set(id, Value(3, Read(context, id, 0) + Read(context, id, 1) + Read(context, id, 2))); })
    ];
    private static EcsWorld Fixture()
    {
        var world = new EcsWorld(Schemas, Definitions(), seed: 0x123456789abcdef0);
        world.Create(Definition(Primary)); world.Create(Definition(Entity(2), 2)); world.Create(Definition(Entity(3), 3)); world.Create(Definition(Lifecycle, 99));
        return world;
    }
    private static void Prepare(EcsWorld world, int tick)
    {
        if (tick % 4 != 0) return;
        world.QueueDestroy(world.Get(Lifecycle).Handle); world.QueueCreate(Definition(Lifecycle, tick));
        world.QueueSet(world.Get(Primary).Handle, Value(0, -tick));
    }
    private static void EcsChecks()
    {
        var serial = Fixture(); var initial = serial.Save(); var plan = serial.DescribeJobs();
        Check("ecs-independent-same-wave", plan[0].Wave == plan[1].Wave);
        Check("ecs-conflict-rng-structure-dependencies", plan[2].Dependencies.Contains(0)
            && plan[4].Dependencies.Contains(3) && plan[5].Dependencies.Length == 5 && plan[6].Dependencies.Contains(5));
        var beforeLife = serial.Get(Lifecycle).Handle;
        var history = new List<byte[]> { initial };
        for (int tick = 1; tick <= 32; tick++) { Prepare(serial, tick); serial.Step(Invocations()); history.Add(serial.Save()); }
        Check("ecs-fifo-generation", serial.Get(Primary).Handle == new EcsEntityHandle(0, 1)
            && serial.GetComponent(Primary, Components[0]).Get(Fields[0]).Raw == 1032
            && serial.Get(Lifecycle).Handle.Index == beforeLife.Index && serial.Get(Lifecycle).Handle.Generation == beforeLife.Generation + 8);
        Hash("ecs-serial-32", serial.Save());
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var candidate = EcsWorld.Load(initial);
            for (int tick = 1; tick <= 32; tick++)
            {
                Prepare(candidate, tick); candidate.StepJobs(scheduler, Invocations());
                Same($"ecs-workers-{workers}-tick-{tick}-full-bytes", history[tick], candidate.Save());
            }
            Hash($"ecs-workers-{workers}-32", candidate.Save());
        }
        using (var scheduler = new JobScheduler(2))
        {
            var resumed = EcsWorld.Load(history[16]);
            for (int tick = 17; tick <= 32; tick++) { Prepare(resumed, tick); resumed.StepJobs(scheduler, Invocations()); }
            Same("ecs-load-resume-workers-change", serial.Save(), resumed.Save());
        }
        EcsGuards(); EcsConcurrency(); EcsReadBeforeWrite();
    }

    private static void EcsGuards()
    {
        var world = new EcsWorld(Schemas, [new("write", writes: [Components[0]]), new("other", writes: [Components[1]])]);
        world.Create(Definition(Primary)); byte[] before = world.Save();
        using var scheduler = new JobScheduler(2); EcsSystemContext? retained = null; int finished = 0;
        var error = Throws<InvalidOperationException>("ecs-failed-callback", () => world.StepJobs(scheduler,
        [new("write", context => { retained = context; context.Set(Primary, Value(0, 11)); throw new InvalidOperationException("rollback"); }),
         new("other", context => { context.Set(Primary, Value(1, 22)); Interlocked.Increment(ref finished); })]));
        Check("ecs-failure-drained", error.Message == "rollback" && finished == 1);
        Same("ecs-failure-retains-full-state", before, world.Save());
        Check("ecs-expired-context", Throws<EcsException>("ecs-expired-context-rejected", () => _ = retained!.Tick).Code == "ECS_SYSTEM_CONTEXT_EXPIRED");
        var calls = new[] { new EcsSystemInvocation("write", _ => { }), new EcsSystemInvocation("other", _ => { }) };
        calls[0] = new("write", context => _ = context.Get(Primary, Components[1]));
        Check("ecs-read-declaration-guard", Throws<EcsException>("ecs-read-guard-rejected", () => world.StepJobs(scheduler, calls)).Code == "ECS_SYSTEM_READ");
        calls[0] = new("write", context => context.Set(Primary, Value(1, 1)));
        Check("ecs-write-declaration-guard", Throws<EcsException>("ecs-write-guard-rejected", () => world.StepJobs(scheduler, calls)).Code == "ECS_SYSTEM_WRITE");
        calls[0] = new("write", context => _ = context.NextRandomUInt32());
        Check("ecs-rng-declaration-guard", Throws<EcsException>("ecs-rng-guard-rejected", () => world.StepJobs(scheduler, calls)).Code == "ECS_SYSTEM_RNG");
        calls[0] = new("write", context => context.Queue(new(EcsCommandKind.Set, new(0, 1), Component: Value(0, 1))));
        Check("ecs-structure-declaration-guard", Throws<EcsException>("ecs-structure-guard-rejected", () => world.StepJobs(scheduler, calls)).Code == "ECS_SYSTEM_STRUCTURE");
        calls[0] = new("write", context => { _ = world.Save(); });
        Check("ecs-reentrancy-guard", Throws<EcsException>("ecs-reentrancy-rejected", () => world.StepJobs(scheduler, calls)).Code == "ECS_REENTRANT_MUTATION");
        Same("ecs-rejected-access-retains-full-state", before, world.Save());
        string? threadError = null;
        calls[0] = new("write", context =>
        {
            var thread = new Thread(() => { try { _ = context.Tick; } catch (EcsException denied) { threadError = denied.Code; } });
            thread.Start(); if (!thread.Join(TimeSpan.FromSeconds(5))) throw new TimeoutException("Context thread did not return.");
        });
        world.StepJobs(scheduler, calls); Check("ecs-context-worker-affinity", threadError == "ECS_SYSTEM_CONTEXT_THREAD");
    }

    private static void EcsConcurrency()
    {
        var world = new EcsWorld(Schemas, [new("left", writes: [Components[0]]), new("right", writes: [Components[1]])]);
        world.Create(Definition(Primary)); using var scheduler = new JobScheduler(2); using var started = new CountdownEvent(2);
        var ids = new HashSet<int>(); var gate = new object();
        void Run(EcsSystemContext context, int component)
        {
            lock (gate) ids.Add(Environment.CurrentManagedThreadId);
            started.Signal(); if (!started.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("ECS independent systems did not overlap.");
            context.Set(Primary, Value(component, component + 10));
        }
        world.StepJobs(scheduler, [new("left", context => Run(context, 0)), new("right", context => Run(context, 1))]);
        Check("ecs-real-parallel-private-merge", ids.Count == 2 && world.GetComponent(Primary, Components[0]).Get(Fields[0]).Raw == 10
            && world.GetComponent(Primary, Components[1]).Get(Fields[1]).Raw == 11);
    }

    private static void EcsReadBeforeWrite()
    {
        EcsSystemDefinition[] definitions =
        [new("read", reads: [Components[0]], writes: [Components[1]]), new("write", writes: [Components[0]]),
         new("independent", writes: [Components[2]]), new("gather", reads: [Components[1], Components[2]], writes: [Components[3]])];
        EcsSystemInvocation[] calls =
        [new("read", context => context.Set(Primary, Value(1, Read(context, Primary, 0)))),
         new("write", context => context.Set(Primary, Value(0, 8))),
         new("independent", context => context.Set(Primary, Value(2, 9))),
         new("gather", context => context.Set(Primary, Value(3, Read(context, Primary, 1) + Read(context, Primary, 2))))];
        var serial = new EcsWorld(Schemas, definitions); serial.Create(Definition(Primary, 7)); byte[] initial = serial.Save();
        var plan = serial.DescribeJobs(); serial.Step(calls);
        using var scheduler = new JobScheduler(4); var candidate = EcsWorld.Load(initial); candidate.StepJobs(scheduler, calls);
        Same("ecs-war-noncontiguous-wave-full-bytes", serial.Save(), candidate.Save());
        Check("ecs-war-dependency-observable", plan[1].Dependencies.Contains(0) && plan[0].Wave == plan[2].Wave
            && candidate.GetComponent(Primary, Components[1]).Get(Fields[1]).Raw == 7
            && candidate.GetComponent(Primary, Components[3]).Get(Fields[3]).Raw == 16);
    }

    private static MutableRigidSession PhysicsFixture()
    {
        long s = Fix64.Scale;
        var body = new ContactBody(new FreeRigidBody(new(1, RigidShape.Box, s, new(s / 2, s / 2, s / 2)),
            new(0, s / 2, 0), new(s / 4, 0, 0), PhysicsQuaternion.Identity, default));
        var physics = new RigidDynamicsWorld([body], [new(10, PhysicsVector3.UnitY, 0)], new(new(0, -8 * s, 0), 0, s / 2, true));
        var session = new MutableRigidSession(physics, [new(Primary, 1), new(Entity(10), 10)], Schemas,
            systems: [new("pose-a", reads: [EcsPhysicsSession.PoseComponentId], writes: [Components[0]]),
                      new("pose-b", reads: [EcsPhysicsSession.PoseComponentId], writes: [Components[1]])]);
        var handle = session.Get(Primary).Handle; session.QueueAdd(handle, Value(0, 0)); session.QueueAdd(handle, Value(1, 0));
        return session;
    }
    private static EcsSystemInvocation[] PhysicsInvocations() =>
    [
        new("pose-a", context => { foreach (var id in context.Query(EcsPhysicsSession.PoseComponentId, Components[0]))
            context.Set(id, Value(0, context.Get(id, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw + context.Tick)); }),
        new("pose-b", context => { foreach (var id in context.Query(EcsPhysicsSession.PoseComponentId, Components[1]))
            context.Set(id, Value(1, context.Get(id, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.VelocityXField).Raw - context.Tick)); })
    ];
    private static void PhysicsChecks()
    {
        var serial = PhysicsFixture(); byte[] initial = serial.Save(); var history = new List<byte[]>(); var results = new List<MutableRigidStepResult>();
        for (int tick = 1; tick <= 8; tick++) { results.Add(serial.Step(systems: PhysicsInvocations())); history.Add(serial.Save()); }
        Check("physics-fixture-real-contact", results.Any(r => r.Dynamics.Events.Length > 0));
        Hash("mutable-serial-8", serial.Save());
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var candidate = MutableRigidSession.Load(initial);
            for (int tick = 1; tick <= 8; tick++)
            {
                var actual = candidate.StepJobs(scheduler, systems: PhysicsInvocations()); var expected = results[tick - 1];
                Same($"mutable-workers-{workers}-tick-{tick}-full-bytes", history[tick - 1], candidate.Save());
                Check($"mutable-workers-{workers}-tick-{tick}-events", actual.Dynamics.Events.SequenceEqual(expected.Dynamics.Events)
                    && actual.Dynamics.TriggerEvents.SequenceEqual(expected.Dynamics.TriggerEvents)
                    && actual.Dynamics.WarmContactCount == expected.Dynamics.WarmContactCount
                    && actual.Dynamics.ContinuousImpactCount == expected.Dynamics.ContinuousImpactCount
                    && actual.Dynamics.DiscardedJointWarmStartCount == expected.Dynamics.DiscardedJointWarmStartCount
                    && actual.Dynamics.DiscardedContactWarmStartCount == expected.Dynamics.DiscardedContactWarmStartCount
                    && actual.TopologyEvents.SequenceEqual(expected.TopologyEvents));
            }
            Hash($"mutable-workers-{workers}-8", candidate.Save());
        }
        using var failedScheduler = new JobScheduler(2); var failed = MutableRigidSession.Load(initial);
        var calls = PhysicsInvocations(); calls[0] = new("pose-a", _ => throw new InvalidOperationException("postphysics failure"));
        Throws<InvalidOperationException>("mutable-postphysics-failure", () => failed.StepJobs(failedScheduler, systems: calls));
        Same("mutable-failure-retains-physics-ecs-pending", initial, failed.Save());
        failed.StepJobs(failedScheduler, systems: PhysicsInvocations());
        Same("mutable-retry-after-failure", history[0], failed.Save());
    }

    private static void FixedPhysicsChecks()
    {
        long s = Fix64.Scale;
        var body = RigidShapeMassProperties.CreateBody(1, s, RigidGeometry.Capsule(s / 8, s / 4),
            new(0, 3 * s / 8 + s / 4096, 0), isStatic: true);
        var world = new RigidDynamicsWorld([body], [new(10, PhysicsVector3.UnitY, 0)], kinematicBodies: [1]);
        var physics = new PhysicsSession(new CapsuleControllerWorld(world, new(1)), [new(Primary, 1), new(Entity(10), 10)]);
        var serial = new EcsPhysicsSession(physics, Schemas,
            systems: [new("pose-a", reads: [EcsPhysicsSession.PoseComponentId], writes: [Components[0]]),
                      new("pose-b", reads: [EcsPhysicsSession.PoseComponentId], writes: [Components[1]])]);
        serial.TryGetHandle(Primary, out var handle); serial.QueueAdd(handle, Value(0, 0)); serial.QueueAdd(handle, Value(1, 0));
        var history = new List<byte[]> { serial.Save() };
        static void Input(EcsPhysicsSession session)
        {
            var pending = session.Physics; pending.SetInput(Primary, new(new(Fix64.Scale / 128, 0, 0))); session.SynchronizePending(pending);
        }
        for (int tick = 1; tick <= 4; tick++) { Input(serial); serial.Step(PhysicsInvocations()); history.Add(serial.Save()); }
        using var scheduler = new JobScheduler(2); var candidate = EcsPhysicsSession.Load(history[0]);
        for (int tick = 1; tick <= 4; tick++)
        {
            Input(candidate); candidate.StepJobs(scheduler, PhysicsInvocations());
            Same($"fixed-physics-workers-2-tick-{tick}-full-bytes", history[tick], candidate.Save());
        }
        var resumed = EcsPhysicsSession.Load(history[2]); using var resumeScheduler = new JobScheduler(1);
        for (int tick = 3; tick <= 4; tick++) { Input(resumed); resumed.StepJobs(resumeScheduler, PhysicsInvocations()); }
        Same("fixed-physics-load-resume-worker-change", serial.Save(), resumed.Save());
        Check("fixed-physics-moving-mirror", candidate.Physics.GetPose(Primary).Position.XRaw > 0
            && candidate.GetComponent(Primary, Components[0]).Get(Fields[0]).Raw == candidate.Physics.GetPose(Primary).Position.XRaw + 4);
        Hash("fixed-physics-serial-4", serial.Save()); Hash("fixed-physics-workers-2-4", candidate.Save());
    }

    private static void WriteSummary(bool passed, Exception? error)
    {
        using var stream = Console.OpenStandardOutput(); using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject(); json.WriteString("contract", "deterministic-jobs-focused-v1"); json.WriteBoolean("passed", passed);
        json.WriteNumber("checkCount", Checks.Count); json.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        json.WriteStartArray("checks"); foreach (string check in Checks) json.WriteStringValue(check); json.WriteEndArray();
        json.WriteStartObject("stateHashes"); foreach (var hash in Hashes) json.WriteString(hash.Key, hash.Value); json.WriteEndObject();
        if (error is not null) { json.WriteString("errorType", error.GetType().FullName); json.WriteString("error", error.Message); }
        json.WriteEndObject(); json.Flush();
    }
}
