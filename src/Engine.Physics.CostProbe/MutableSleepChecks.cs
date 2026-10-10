using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.CostProbe;

/// <summary>Same source for7dc1248 and the candidate. New observation APIs are optional reflection.</summary>
public static class MutableSleepChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const ulong Seed = 0x51ee7;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly PropertyInfo? IdleSkipped = typeof(RigidDynamicsWorld).GetProperty("LastIdleTickSkipped");
    private static readonly PropertyInfo? LengthReused = typeof(RigidDynamicsWorld).GetProperty("LastSnapshotLengthReused");
    private static readonly MethodInfo LengthMethod = typeof(RigidDynamicsWorld).GetMethod("MeasureSnapshotLength", Private)!;
    private static readonly Dictionary<int, byte[]> WorldSeeds = [], SessionSeeds = [];
    private static EntityId Entity(uint id) => EntityId.Parse($"7b910000-0000-4000-8000-{id:x12}");
    private static ContactBody Body(uint id, PhysicsVector3 position, RigidShape shape = RigidShape.Sphere, bool isStatic = false)
        => new(new(new(id, shape, S, shape == RigidShape.Box ? new(S / 4, S / 4, S / 4) : new(S / 8, 0, 0)),
            position, default, PhysicsQuaternion.Identity, default), isStatic);
    private static RigidDynamicsWorld SleepWorld(int count, bool trigger = false, bool staticBody = false)
    {
        var bodies = Enumerable.Range(1, count).Select(i => Body((uint)i, new((i - 1) % 64 * 2 * S, 4 * S, (i - 1) / 64 * 2 * S))).ToList();
        if (trigger) bodies.Add(Body(800000, new(0, 4 * S, 0), isStatic: true));
        if (staticBody) bodies.Add(Body(99, new(16 * S, 4 * S, 0), isStatic: true));
        var profile = count > 1024 ? RigidWorldScaleProfile.Test4096 : count > 255 ? RigidWorldScaleProfile.Test1024 : RigidWorldScaleProfile.Test256;
        return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2), sleep: new(QuietTicks: 2),
            collision: trigger ? new RigidCollisionConfiguration([new(800000, 1, uint.MaxValue, true)], scaleProfile: profile) : null, scaleProfile: profile);
    }
    private static MutableRigidSession Session(RigidDynamicsWorld world, IEnumerable<EcsSystemDefinition>? systems = null)
        => new(world, world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(Floor), Floor)), seed: Seed, systems: systems);
    private static RigidDynamicsWorld Owned(MutableRigidSession session) => (RigidDynamicsWorld)typeof(MutableRigidSession).GetField("_physics", Private)!.GetValue(session)!;
    private static RigidDynamicsWorld Settled(int count = 4, bool trigger = false, bool staticBody = false)
    { var world = SleepWorld(count, trigger, staticBody); world.Step(); world.Step(); return world; }
    private static void AuthorSleepingSeed(RigidDynamicsWorld world)
    {
        // Fixture construction only. No proof is forged. External full Save/Load
        // below validates every authored sleep graph, body, count and codec.
        var states = (BodySleepState[])typeof(RigidDynamicsWorld).GetField("_sleepStates", Private)!.GetValue(world)!;
        for (int i = 0; i < states.Length; i++) states[i] = states[i] with { QuietTicks = 2, IsSleeping = true };
        typeof(RigidDynamicsWorld).GetProperty("Tick")!.SetValue(world, 2L);
    }
    private static byte[] SleepingSeed(int count, bool sessionSeed)
    {
        var seeds = sessionSeed ? SessionSeeds : WorldSeeds; if (seeds.TryGetValue(count, out var cached)) return cached;
        byte[] bytes;
        if (sessionSeed)
        {
            var session = Session(SleepWorld(count)); AuthorSleepingSeed(Owned(session));
            var ecs = (EcsWorld)typeof(MutableRigidSession).GetField("_ecs", Private)!.GetValue(session)!;
            // The ECS owns cached bytes for its accepted Storage. Author its
            // Tick through authenticated Restore so the storage and receipt
            // both describe Tick2; directly changing Storage.Tick would leave
            // the serialized child at Tick0.
            byte[] ecsSeed = ecs.Save(); int tickOffset = ecsSeed.AsSpan(0, 8).SequenceEqual("ECSWRL02"u8) ? 96 : 48;
            BinaryPrimitives.WriteInt64LittleEndian(ecsSeed.AsSpan(tickOffset, 8), 2L);
            SHA256.HashData(ecsSeed.AsSpan(0, ecsSeed.Length - 32)).CopyTo(ecsSeed, ecsSeed.Length - 32);
            ecs.Restore(ecsSeed);
            Require(ecs.Tick == Owned(session).Tick && EcsWorld.Load(ecs.Save()).Tick == Owned(session).Tick, "authored-session-owned-and-serialized-child-ticks-agree");
            bytes = session.Save(); Require(bytes.AsSpan().SequenceEqual(MutableRigidSession.Load(bytes).Save()), "authored-session-sleep-seed-canonical");
        }
        else
        {
            var world = SleepWorld(count); AuthorSleepingSeed(world); bytes = world.Save();
            Require(bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()), "authored-world-sleep-seed-canonical");
        }
        seeds.Add(count, bytes); return bytes;
    }
    private static RigidDynamicsWorld Islands(int count, bool large)
        => new(Enumerable.Range(1, count).Select(i => Body((uint)(i * 3 + 1), new((i - 1) * 2 * S, S / 4, 0), RigidShape.Box)),
            [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -4 * S, 0), FrictionRaw: S / 2), scaleProfile: large ? RigidWorldScaleProfile.Test1024 : RigidWorldScaleProfile.Test256);
    private static RigidDynamicsWorld StaticSupport()
    {
        var support = new ContactBody(new(new(99, RigidShape.Box, S, new(4 * S, S / 4, 4 * S)), default, default, PhysicsQuaternion.Identity, default), true);
        return new([Body(1, new(-S, S / 2, 0), RigidShape.Box), Body(7, new(0, 4 * S, 0)), Body(19, new(S, S / 2, 0), RigidShape.Box), support],
            settings: new(new(0, -4 * S, 0), FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test256);
    }
    private static bool? Observation(RigidDynamicsWorld world, PropertyInfo? property) => property is null ? null : (bool)property.GetValue(world)!;
    private static int? Range(RigidSolverJobStatistics stats, string name) => typeof(RigidSolverJobStatistics).GetProperty(name)?.GetValue(stats) is { } value ? Convert.ToInt32(value) : null;
    private static int MeasureLength(RigidDynamicsWorld world) => (int)LengthMethod.Invoke(world, null)!;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> values)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); var array = values.ToArray(); w.Write(array.Length); foreach (string value in array) w.Write(value); w.Flush(); return Hash(stream.ToArray()); }
    private static string Events(DynamicsStepResult result) => Hash(ComparisonRunner.Events(result));
    private static string Events(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); byte[] dynamics = ComparisonRunner.Events(result.Dynamics);
        w.Write(dynamics.Length); w.Write(dynamics); w.Write(result.TopologyEvents.Length);
        foreach (var e in result.TopologyEvents)
        { w.Write(e.Physics.Tick); w.Write(e.Physics.Pair.ColliderA); w.Write(e.Physics.Pair.ColliderB); w.Write((uint)e.Physics.Kind); w.Write(e.EntityA.ToString()); w.Write(e.HandleA.Index); w.Write(e.HandleA.Generation); w.Write(e.EntityB.ToString()); w.Write(e.HandleB.Index); w.Write(e.HandleB.Generation); }
        w.Flush(); return Hash(stream.ToArray());
    }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception e) { while ((e is TargetInvocationException or JobExecutionException) && e.InnerException is not null) e = e.InnerException; return e.GetType().Name + ":" + e.Message; } }
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];

    public static string Checks()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>();
        var errors = new SortedDictionary<string, string>(); var jobRows = new List<(string Name, int Workers, int Tick, RigidSolverJobStatistics Stats)>();
        var coldRows = new List<(long Tick, double Milliseconds, long Allocated, int Sleeping)>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void New(bool value, string name) { if (IdleSkipped is not null) { Require(value, name); newChecks.Add(name); } }
        void State(string name, RigidDynamicsWorld world, DynamicsStepResult? result = null)
        { hashes.Add(name + "-save", Hash(world.Save())); if (result is { } observed) hashes.Add(name + "-events", Events(observed)); }
        void Rejected(string name, RigidDynamicsWorld subject, Action action, string? code = null)
        {
            byte[] before = subject.Save(); bool? priorSkip = Observation(subject, IdleSkipped); string error = Failure(action);
            Check(error.Length != 0 && (code is null || error.EndsWith(":" + code, StringComparison.Ordinal)), name + "-diagnostic");
            Check(before.AsSpan().SequenceEqual(subject.Save()), name + "-save-held"); New(Observation(subject, IdleSkipped) == priorSkip, name + "-last-success-observation-held");
            errors.Add(name, error); hashes.Add(name + "-held", Hash(before));
        }
        void Parallel(string name, RigidDynamicsWorld source, int islandCount, bool batched)
        {
            byte[] initial = source.Save(); var expected = new List<(string Save, string Events)>(); var serial = RigidDynamicsWorld.Load(initial);
            for (int tick = 1; tick <= 3; tick++) { var result = serial.Step(); expected.Add((Hash(serial.Save()), Events(result))); }
            foreach (int workers in new[] { 1, 2, 4 })
            {
                using var jobs = new JobScheduler(workers); var subject = RigidDynamicsWorld.Load(initial);
                for (int tick = 1; tick <= 3; tick++)
                {
                    var result = subject.StepJobs(jobs); var stats = subject.LastSolverJobStatistics;
                    Check(Hash(subject.Save()) == expected[tick - 1].Save && Events(result) == expected[tick - 1].Events, name + "-workers" + workers + "-tick" + tick + "-fullsave-events");
                    Check(stats.WorkerCount == workers && stats.MaxIslandCount == islandCount && stats.VelocityIslandJobs > 0, name + "-actual-islands-workers" + workers + "-tick" + tick);
                    int? velocityRanges = Range(stats, "VelocityJobRanges"), positionRanges = Range(stats, "PositionJobRanges");
                    if (velocityRanges is not null)
                    {
                        int jobsPerPhase = batched ? Math.Min(workers, islandCount) : islandCount;
                        Require(stats.VelocityIslandJobs % islandCount == 0 && velocityRanges == stats.VelocityIslandJobs / islandCount * jobsPerPhase, name + "-velocity-scheduled-ranges");
                        Require(stats.PositionIslandJobs % islandCount == 0 && positionRanges == stats.PositionIslandJobs / islandCount * jobsPerPhase, name + "-position-scheduled-ranges");
                        newChecks.Add(name + "-range-stats-workers" + workers + "-tick" + tick);
                    }
                    jobRows.Add((name, workers, tick, stats));
                }
            }
            hashes.Add(name + "-three-tick-trace", HashStrings(expected.SelectMany(row => new[] { row.Save, row.Events })));
        }
        Parallel("large-islands15", Islands(15, true), 15, false);
        Parallel("large-islands16", Islands(16, true), 16, true);
        Parallel("large-islands17-uneven", Islands(17, true), 17, true);
        Parallel("legacy-islands16", Islands(16, false), 16, false);
        Parallel("shared-static-noncontiguous-closure", StaticSupport(), 2, false);

        var source = Settled(); byte[] asleep = source.Save(); int exact = MeasureLength(source);
        Check(exact == asleep.Length && source.SleepStates.All(s => s.IsSleeping), "idle-normal-step-exact-measured-length-and-sleep");
        var fork = source.Fork(); var forkResult = fork.Step(); State("public-fork-next-idle", fork, forkResult); New(Observation(fork, IdleSkipped) == true, "public-fork-next-idle-inherits-proof");
        Check(asleep.AsSpan().SequenceEqual(source.Save()), "public-fork-idle-source-held");
        Check(MeasureLength(fork) == exact && fork.Save().Length == exact, "idle-fork-cached-length-exact"); New(Observation(fork, LengthReused) == true, "idle-fork-measured-length-reused");
        var loaded = RigidDynamicsWorld.Load(asleep); State("loaded-first-idle", loaded, loaded.Step()); New(Observation(loaded, IdleSkipped) == false, "load-first-idle-has-no-proof");
        State("loaded-second-idle", loaded, loaded.Step()); New(Observation(loaded, IdleSkipped) == true, "load-successful-step-reissues-proof");
        var restored = fork.Fork(); restored.Restore(asleep); State("restore-first-idle", restored, restored.Step()); New(Observation(restored, IdleSkipped) == false, "restore-first-idle-has-no-proof");
        State("restore-second-idle", restored, restored.Step()); New(Observation(restored, IdleSkipped) == true, "restore-successful-step-reissues-proof");
        var privateCopy = source.WithMaterialChanges([]); State("private-noop-material-copy", privateCopy, privateCopy.Step()); New(Observation(privateCopy, IdleSkipped) == false, "private-noop-edit-copy-does-not-inherit-proof");
        Check(MeasureLength(privateCopy) == privateCopy.Save().Length, "private-edit-length-exact");
        var materialSource = Settled(); byte[] materialParent = materialSource.Save();
        var materialEdit = materialSource.WithMaterialChanges([new(1, null, new(S / 2, S / 4, 0))]); State("private-real-material-edit", materialEdit, materialEdit.Step());
        Check(materialParent.AsSpan().SequenceEqual(materialSource.Save()) && MeasureLength(materialEdit) == materialEdit.Save().Length, "private-material-edit-parent-held-and-length-exact");
        New(Observation(materialEdit, IdleSkipped) == false, "private-real-material-edit-wakes-and-has-no-proof");

        var child = source.Fork(); byte[] childBefore = child.Save(); var childLoad = RigidDynamicsWorld.Load(childBefore); BodyImpulse[] childKick = [new(2, new(S / 8, 0, 0), default)];
        var childWake = child.Step(impulses: childKick); var childExpected = childLoad.Step(impulses: childKick);
        Check(Hash(child.Save()) == Hash(childLoad.Save()) && Events(childWake) == Events(childExpected) && asleep.AsSpan().SequenceEqual(source.Save()), "fork-child-wake-parent-held-and-load-equivalent");
        Check(child.SleepStates.Count(s => !s.IsSleeping) == 1 && child.SleepStates.Single(s => s.BodyId == 2).IsSleeping == false, "fork-child-only-requested-island-wakes"); New(Observation(child, IdleSkipped) == false, "wake-disables-idle-skip");
        byte[] childAccepted = child.Save(); var parentLoad = RigidDynamicsWorld.Load(asleep); BodyImpulse[] parentKick = [new(3, new(0, 0, S / 8), default)];
        var parentWake = source.Step(impulses: parentKick); var parentExpected = parentLoad.Step(impulses: parentKick);
        Check(Hash(source.Save()) == Hash(parentLoad.Save()) && Events(parentWake) == Events(parentExpected) && childAccepted.AsSpan().SequenceEqual(child.Save()), "fork-parent-wake-child-held-and-load-equivalent");
        State("fork-child-woken", child, childWake); State("fork-parent-woken", source, parentWake);

        var zero = Settled(); var zeroLoad = RigidDynamicsWorld.Load(zero.Save()); var zeroResult = zero.Step([new(1, default, default)], [new(2, default, default)]);
        var zeroExpected = zeroLoad.Step([new(1, default, default)], [new(2, default, default)]);
        Check(Hash(zero.Save()) == Hash(zeroLoad.Save()) && Events(zeroResult) == Events(zeroExpected), "zero-inputs-preserve-old-step-values");
        New(Observation(zero, IdleSkipped) == false, "nonempty-zero-inputs-keep-normal-path");
        var input = Settled(staticBody: true); input.Step();
        Rejected("idle-unknown-zero-wrench", input, () => input.Step([new(77, default, default)]), "DYNAMICS_UNKNOWN_BODY");
        Rejected("idle-static-zero-impulse", input, () => input.Step(impulses: [new(99, default, default)]), "DYNAMICS_STATIC_INPUT");
        Rejected("idle-duplicate-zero-input", input, () => input.Step([new(1, default, default), new(1, default, default)]), "DYNAMICS_INPUT_ID");
        Rejected("idle-input-count", input, () => input.Step(Enumerable.Repeat(new BodyWrench(1, default, default), input.BodyCapacity + 1)), "DYNAMICS_INPUT_COUNT");
        Rejected("idle-input-bounds", input, () => input.Step([new(1, new(128 * S + 1, 0, 0), default)]));
        var disposed = new JobScheduler(1); disposed.Dispose(); Rejected("idle-disposed-scheduler", input, () => input.StepJobs(disposed));
        using (var jobs = new JobScheduler(2))
        {
            using var release = new ManualResetEventSlim(); var busy = new JobGraph(); busy.Add(() => release.Wait()); var completion = jobs.Schedule(busy);
            try { Rejected("idle-busy-scheduler", input, () => input.StepJobs(jobs)); } finally { release.Set(); completion.Complete(); }
            var reentry = new JobGraph(); reentry.Add(() => input.StepJobs(jobs)); Rejected("idle-worker-scheduler-reentry", input, () => jobs.Schedule(reentry).Complete());
        }
        var max = Settled(); typeof(RigidDynamicsWorld).GetProperty("Tick")!.SetValue(max, long.MaxValue);
        Rejected("idle-runtime-tick-max", max, () => max.Step(), "DYNAMICS_TICK");

        var trigger = Settled(trigger: true); Check(trigger.TriggerPairs.Length == 1, "sleep-static-trigger-pair-established");
        for (int tick = 3; tick <= 5; tick++)
        {
            var result = trigger.Step(); Check(result.TriggerEvents.Length == 1 && result.TriggerEvents[0].Kind == TriggerEventKind.Stay && result.TriggerEvents[0].Tick == tick, "sleep-trigger-stay-tick" + tick);
            State("sleep-trigger-tick" + tick, trigger, result); New(Observation(trigger, IdleSkipped) == true, "sleep-trigger-stay-idle-proof-tick" + tick);
        }
        Check(MeasureLength(trigger) == trigger.Save().Length, "trigger-stay-exact-snapshot-length");
        var corrupt = Settled(); _ = MeasureLength(corrupt); corrupt.Step(); _ = MeasureLength(corrupt); byte[] valid = corrupt.Save();
        var states = (BodySleepState[])typeof(RigidDynamicsWorld).GetField("_sleepStates", Private)!.GetValue(corrupt)!; states[0] = states[0] with { IsSleeping = false };
        string badSave = Failure(() => _ = corrupt.Save()); Check(badSave.EndsWith(":ACTIVITY_STATE", StringComparison.Ordinal), "explicit-save-still-fully-validates-same-length-sleep-state");
        errors.Add("explicit-save-same-length-invalid-sleep", badSave); hashes.Add("explicit-save-prior-valid", Hash(valid));

        var session = Session(SleepWorld(4), [new("rng", usesRandom: true), new("drain")]); session.StepChanges(systems: Good()); session.StepChanges(systems: Good());
        session.QueueCreate(new(Entity(50000), "late/note")); byte[] beforeFailure = session.Save(); ulong cursor = session.World.RngCursor; int drained = 0;
        using (var jobs = new JobScheduler(4))
        {
            string error = Failure(() => session.StepChangesJobs(jobs, systems: [new("rng", c => { c.NextRandomUInt32(); throw new InvalidOperationException("sleep-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drained))]));
            Check(error.EndsWith(":sleep-late-ecs", StringComparison.Ordinal) && Volatile.Read(ref drained) == 1, "idle-late-ecs-failure-independent-job-drained");
            Check(beforeFailure.AsSpan().SequenceEqual(session.Save()) && session.PendingCount == 1 && session.World.RngCursor == cursor, "idle-late-ecs-fullsave-fifo-rng-held");
            var replay = MutableRigidSession.Load(beforeFailure); var expected = replay.StepChanges(systems: Good()); var actual = session.StepChangesJobs(jobs, systems: Good());
            Check(Hash(session.Save()) == Hash(replay.Save()) && Events(actual) == Events(expected), "idle-late-retry-jobs4-load-serial-fullsave-events");
            hashes.Add("idle-late-retry-save", Hash(session.Save())); hashes.Add("idle-late-retry-events", Events(actual)); errors.Add("idle-late-ecs", error);
            New(Observation(Owned(session), IdleSkipped) == true, "idle-late-retry-success-uses-accepted-proof");
        }

        var addRanges = typeof(RigidDynamicsWorld).GetMethod("AddSolverIslandJobs", Private);
        if (addRanges is not null)
        {
            using var jobs = new JobScheduler(4); using var highFailed = new ManualResetEventSlim(); var world = Islands(17, true); byte[] before = world.Save(); var calls = new int[17];
            Action[] actions = Enumerable.Range(0, 17).Select(i => (Action)(() =>
            {
                Interlocked.Increment(ref calls[i]);
                if (i == 9) { highFailed.Set(); throw new RigidBodyException("DIAGNOSTIC_ISLAND_9"); }
                if (i == 2) { if (!highFailed.Wait(TimeSpan.FromSeconds(5))) throw new InvalidOperationException("range-failure-gate-timeout"); throw new RigidBodyException("DIAGNOSTIC_ISLAND_2"); }
            })).ToArray();
            var graph = new JobGraph(); int ranges = (int)addRanges.Invoke(world, [graph, actions, 4])!; string error = Failure(() => jobs.Schedule(graph).Complete());
            Require(ranges == 4 && error.EndsWith(":DIAGNOSTIC_ISLAND_2", StringComparison.Ordinal) && calls.Take(2).All(n => n == 1) && calls[2] == 1 && calls[3] == 0
                && calls.Skip(4).Take(4).All(n => n == 1) && calls[8] == 1 && calls[9] == 1 && calls[10] == 0 && calls[11] == 0 && calls.Skip(12).All(n => n == 1), "range-failure-minimum-island-and-independent-ranges-drain");
            Require(before.AsSpan().SequenceEqual(world.Save()), "range-failure-synthetic-actions-do-not-mutate-world"); newChecks.Add("private-range-helper-api-only-first-island-failure-and-drain");
        }
        if (IdleSkipped is not null)
        {
            var cold = SleepWorld(4000);
            for (int i = 0; i < 2; i++)
            {
                long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp(); cold.Step();
                double milliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                coldRows.Add((cold.Tick, milliseconds, allocatedBytes, cold.SleepStates.Count(s => s.IsSleeping)));
            }
            Require(cold.SleepStates.All(s => s.IsSleeping) && Observation(cold, IdleSkipped) == false, "current-only-cold4000-becomes-sleeping-by-two-normal-steps");
            byte[] coldBytes = cold.Save(); Require(coldBytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(coldBytes).Save()), "current-only-cold4000-final-canonical");
            newChecks.Add("current-only-cold4000-two-normal-steps-functional-not-baseline-ratio");
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("idleApiAvailable", IdleSkipped is not null); w.WriteBoolean("lengthApiAvailable", LengthReused is not null);
            w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("rejections"); foreach (var row in errors) w.WriteString(row.Key, row.Value); w.WriteEndObject();
            w.WriteStartArray("checks"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteStartArray("newChecks"); foreach (string name in newChecks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("jobs"); foreach (var row in jobRows) { w.WriteStartObject(); w.WriteString("scene", row.Name); w.WriteNumber("workers", row.Workers); w.WriteNumber("tick", row.Tick); WriteJobs(w, row.Stats); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteStartArray("currentOnlyCold4000"); foreach (var row in coldRows) { w.WriteStartObject(); w.WriteNumber("tick", row.Tick); w.WriteNumber("wallMilliseconds", row.Milliseconds); w.WriteNumber("coordinatorAllocatedBytes", row.Allocated); w.WriteNumber("sleepingBodies", row.Sleeping); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Small complete Save/event worker1/2/4 comparisons: large15/16/17-island boundaries, legacy16 and shared-static sparse-ID closure. Sleep proof public Fork inheritance versus Load/Restore/private noop edit; bidirectional wake, old input/scheduler diagnostics, Trigger Stay, runtime Tick overflow, late ECS worker drain, exact counting length and explicit Save full validation. Synthetic private range-helper failures are API-only observations, not physical numeric failures. New observations are excluded from cross-product authority hashes."); w.WriteEndObject();
        });
    }

    private static void WriteJobs(Utf8JsonWriter w, RigidSolverJobStatistics s)
    {
        w.WriteNumber("workerCount", s.WorkerCount); w.WriteNumber("velocityIslandJobs", s.VelocityIslandJobs); w.WriteNumber("positionIslandJobs", s.PositionIslandJobs); w.WriteNumber("maxIslandCount", s.MaxIslandCount);
        w.WriteNumber("serialVelocityPhases", s.SerialVelocityPhases); w.WriteNumber("serialPositionIterations", s.SerialPositionIterations); w.WriteNumber("fallbackReasons", (int)s.FallbackReasons);
        if (Range(s, "VelocityJobRanges") is { } v) w.WriteNumber("velocityJobRanges", v); else w.WriteNull("velocityJobRanges");
        if (Range(s, "PositionJobRanges") is { } p) w.WriteNumber("positionJobRanges", p); else w.WriteNull("positionJobRanges");
    }
    private sealed record Sample(long Tick, double Milliseconds, long Allocated, int Gen0, int Gen1, int Gen2, int Active, bool? Skipped, bool? Reused, int ComponentChanges, RigidSolverJobStatistics Jobs);
    public static string Measure(int count, int active, string layer)
    {
        Require(count is 1000 or 4000 && (active == 0 || count == 4000 && active is 128 or 256) && layer is "raw-world" or "mutable-session", "sleep-measure-cell");
        MutableRigidSession? session = layer == "mutable-session" ? MutableRigidSession.Load(SleepingSeed(count, true)) : null;
        var world = session is null ? RigidDynamicsWorld.Load(SleepingSeed(count, false)) : Owned(session);
        if (session is null) { world.Step(); _ = MeasureLength(world); world = world.Fork(); } else { session.StepChanges(); world = Owned(session); }
        Require(world.SleepStates.Count(s => s.IsSleeping) == count, "canonical-sleep-seed-normal-step-retains-sleep");
        if (active != 0)
        {
            var kicks = Enumerable.Range(1, active).Select(i => new BodyImpulse((uint)i, new(S / 8, 0, 0), default)).ToArray();
            if (session is null) world.Step(impulses: kicks); else session.StepChanges(impulses: kicks);
        }
        int warm = active == 0 ? 2 : 1, measured = active == 0 ? 4 : 2; var samples = new List<Sample>(); var eventHashes = new List<string>();
        for (int i = 0; i < warm + measured; i++)
        {
            long allocation = GC.GetAllocatedBytesForCurrentThread(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long start = Stopwatch.GetTimestamp();
            MutableRigidStepChangesResult? pair = null; DynamicsStepResult result;
            if (session is null) result = world.Step(); else { pair = session.StepChanges(); result = pair.Dynamics; }
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
            int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;
            if (session is not null) world = Owned(session); int awake = world.SleepStates.Count(s => !s.IsSleeping);
            Require(awake == active, "large-sleep-real-active-count");
            if (i >= warm)
            {
                eventHashes.Add(pair is null ? Events(result) : Events(pair)); samples.Add(new(world.Tick, ms, bytes, d0, d1, d2, awake, Observation(world, IdleSkipped), Observation(world, LengthReused), pair?.Ecs.ComponentChanges.Length ?? 0, world.LastSolverJobStatistics));
                if (IdleSkipped is not null) Require(Observation(world, IdleSkipped) == (active == 0), "large-sleep-only-idle-skipped");
                if (pair is not null && active == 0) Require(pair.Ecs.CreatedEntities.Length == 0 && pair.Ecs.DestroyedEntities.Length == 0 && pair.Ecs.ComponentChanges.Length == 0, "large-idle-compact-empty-difference");
            }
        }
        byte[] physics = world.Save(); byte[]? sessionBytes = session?.Save();
        Require(physics.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(physics).Save()), "large-sleep-final-world-canonical");
        if (sessionBytes is not null) Require(sessionBytes.AsSpan().SequenceEqual(MutableRigidSession.Load(sessionBytes).Save()), "large-sleep-final-session-canonical");
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteNumber("bodyCount", count); w.WriteNumber("activeBodyCount", active); w.WriteString("layer", layer); w.WriteNumber("warmTicks", warm); w.WriteNumber("measuredTicks", measured);
            w.WriteString("physicsSha256", Hash(physics)); if (sessionBytes is null) w.WriteNull("sessionSha256"); else w.WriteString("sessionSha256", Hash(sessionBytes)); w.WriteString("eventsSha256", HashStrings(eventHashes));
            w.WriteNumber("physicsSnapshotBytes", physics.Length); if (sessionBytes is not null) w.WriteNumber("sessionSnapshotBytes", sessionBytes.Length);
            w.WriteStartArray("samples"); foreach (var s in samples)
            {
                w.WriteStartObject(); w.WriteNumber("tick", s.Tick); w.WriteNumber("wallMilliseconds", s.Milliseconds); w.WriteNumber("coordinatorAllocatedBytes", s.Allocated); w.WriteNumber("gen0", s.Gen0); w.WriteNumber("gen1", s.Gen1); w.WriteNumber("gen2", s.Gen2); w.WriteNumber("activeBodies", s.Active); w.WriteNumber("componentChanges", s.ComponentChanges);
                if (s.Skipped is { } skipped) w.WriteBoolean("idleTickSkipped", skipped); else w.WriteNull("idleTickSkipped"); if (s.Reused is { } reused) w.WriteBoolean("snapshotLengthReused", reused); else w.WriteNull("snapshotLengthReused"); WriteJobs(w, s.Jobs); w.WriteEndObject();
            } w.WriteEndArray(); w.WriteString("scope", "Natural-GC short Step window after a canonical alreadySleeping Tick2 fixture seed and one successful normal Step; raw then public Fork. Fixture-only authored Sleep/Tick passes full external Save/Load, with no forged proof. Current-only cold awake4000 settling is recorded separately. Partial128/256 are sparse free Sphere islands woken once by fixed impulses; actual active counts are checked. Timer and allocation exclude seed construction, normal proof establishment, wake, event hashes and final public Save/Load. Full snapshots occur only after the window. Coordinator allocation excludes worker/retained peak. Contact-free partial measurements do not certify contact/island speed, dense worlds, tails or64Hz."); w.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, Type Type, JsonElement Checks);
    private static JsonElement Call(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }
    public static int RunSleep(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Set DOTNET_TieredCompilation=0.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        Product Load(string name, string directory)
        { var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")); var type = assembly.GetType(typeof(MutableSleepChecks).FullName!, true)!; return new(name, type, Call(type, "Checks")); }
        var before = Load("before", beforeDirectory); var after = Load("after", afterDirectory);
        foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.Checks.GetProperty(property).GetRawText() == after.Checks.GetProperty(property).GetRawText(), "stage5-small-exact-" + property);
        Require(!before.Checks.GetProperty("idleApiAvailable").GetBoolean() && after.Checks.GetProperty("idleApiAvailable").GetBoolean() && after.Checks.GetProperty("lengthApiAvailable").GetBoolean(), "stage5-new-idle-observations-present");
        var blocks = new List<(int Pair, int Order, string Product, JsonElement Result)>();
        void Cell(int count, int active, string layer)
        {
            JsonElement? expected = null;
            for (int pair = 0; pair < (active == 0 ? 2 : 1); pair++)
            {
                Product[] order = pair == 0 ? [before, after] : [after, before];
                for (int index = 0; index < order.Length; index++)
                {
                    var result = Call(order[index].Type, "Measure", count, active, layer);
                    if (expected is null) expected = result;
                    foreach (string property in new[] { "physicsSha256", "sessionSha256", "eventsSha256", "physicsSnapshotBytes" }) Require(result.GetProperty(property).GetRawText() == expected.Value.GetProperty(property).GetRawText(), "stage5-large-exact-" + count + "-" + active + "-" + layer + "-" + property);
                    blocks.Add((pair, index, order[index].Name, result));
                }
            }
        }
        foreach (int count in new[] { 1000, 4000 }) foreach (string layer in new[] { "raw-world", "mutable-session" }) Cell(count, 0, layer);
        foreach (int active in new[] { 128, 256 }) Cell(4000, active, "mutable-session");
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-sleep"); w.WriteString("baseline", "7dc1248"); w.WriteNumber("seed", Seed);
            w.WritePropertyName("beforeChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterChecks"); after.Checks.WriteTo(w);
            w.WriteStartArray("blocks"); foreach (var b in blocks) { w.WriteStartObject(); w.WriteNumber("pair", b.Pair); w.WriteNumber("order", b.Order); w.WriteString("product", b.Product); w.WritePropertyName("result"); b.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Stage5 proof/compact-island acceptance. Four idle cells1000/4000 raw/Session with warm2/measured4 AB/BA, eight samples per product/cell. Two partial4000 Session cells active128/256 with one warm1/measured2 window per product. Fixed-seed complete end Save and event hashes compare across products; small focused comparisons include workers1/2/4, ownership, external Load/Restore, input and scheduler failures, explicit Save validation and late rollback. Previous burst,128-Tick trace, header and13-cell suites are not repeated. No tail latency/64Hz or all-active certification."); w.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunSleep(string beforeDirectory, string afterDirectory, string outputDirectory) => MutableSleepChecks.RunSleep(beforeDirectory, afterDirectory, outputDirectory);
}
