using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.CostProbe;

// The previous controller fixture supplies only its public-authored terrain and
// full numeric writer. Its old full suite and new-API-presence runner are not run.
public static class StaticEmptyPositionChecks
{
    private const long S = Fix64.Scale;
    private const string LegacyVariable = "ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly PropertyInfo? Counter = typeof(RigidDynamicsWorld).GetProperty("LastStaticEmptyPositionIterationCount");
    private static readonly FieldInfo ControllerWorld = typeof(CapsuleControllerWorld).GetField("_world", Private)!;
    private sealed record Observation(string Scene, int Workers, long Tick, int? Skipped);

    private static object Fixture(string name, params object?[] arguments)
        => typeof(LargeCapsuleControllerChecks).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;
    private static RigidDynamicsWorld Terrain(int count = 3, bool step = false, bool bound = false)
        => (RigidDynamicsWorld)Fixture("Terrain", count, count == 4000 ? RigidWorldScaleProfile.Test4096 : RigidWorldScaleProfile.Test1024, step, bound);
    private static CapsuleControllerWorld Controller(int count = 3, bool step = false, bool bound = false)
        => CapsuleControllerWorld.CreateLargeWorld(Terrain(count, step, bound), new(1));
    private static RigidDynamicsWorld Owned(CapsuleControllerWorld owner) => (RigidDynamicsWorld)ControllerWorld.GetValue(owner)!;
    private static string Numeric(CapsuleControllerWorld owner, CapsuleControllerStepResult result) => (string)Fixture("Numeric", owner, result);
    private static CapsuleControllerInput Walk(int tick) => tick < 3 ? new(new(S / 32, 0, S / 64)) : new(new(0, 0, S / 64), true);
    private static int? Count(RigidDynamicsWorld world) => Counter is null ? null : Convert.ToInt32(Counter.GetValue(world));
    private static ContactBody Ball(uint id, PhysicsVector3 position, bool isStatic = true)
        => new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), position, default, PhysicsQuaternion.Identity, default), isStatic);
    private static RigidDynamicsWorld Triggers()
        => new([Ball(1, default), Ball(2, default)], collision: new([new(1, 1, 1, true), new(2, 1, 1)], scaleProfile: RigidWorldScaleProfile.Test1024), scaleProfile: RigidWorldScaleProfile.Test1024);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> values)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        var rows = values.ToArray(); writer.Write(rows.Length); foreach (string row in rows) writer.Write(row); writer.Flush(); return Hash(stream.ToArray());
    }
    private static string Events(DynamicsStepResult result) => Hash(ComparisonRunner.Events(result));
    private static string Json(Action<Utf8JsonWriter> action)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) { action(writer); writer.Flush(); }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Failure(Action action)
    {
        try { action(); return ""; }
        catch (Exception error)
        {
            while ((error is TargetInvocationException or JobExecutionException) && error.InnerException is not null) error = error.InnerException;
            return error is RigidBodyException rigid ? rigid.Code : error.GetType().Name + ":" + error.Message;
        }
    }
    private static void WriteObservation(Utf8JsonWriter writer, Observation row)
    {
        writer.WriteStartObject(); writer.WriteString("scene", row.Scene); writer.WriteNumber("workers", row.Workers); writer.WriteNumber("tick", row.Tick);
        if (row.Skipped is { } skipped) writer.WriteNumber("staticEmptyPositionPassesSkipped", skipped); else writer.WriteNull("staticEmptyPositionPassesSkipped"); writer.WriteEndObject();
    }

    public static string Checks()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>(); var observations = new List<Observation>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void New(bool value, string name) { if (Counter is not null) { Require(value, name); newChecks.Add(name); } }
        void Observe(string name, RigidDynamicsWorld world, int workers, int expected)
        {
            New(Count(world) == expected, name + "-successful-counter-" + expected); observations.Add(new(name, workers, world.Tick, Count(world)));
        }
        void ControllerTrace(string name, bool step, int ticks)
        {
            var owner = Controller(step: step); var trace = new List<string>();
            for (int tick = 1; tick <= ticks; tick++)
            {
                owner.SetInput(step ? new(new(tick == 1 ? S / 32 : S / 256, 0, 0)) : Walk(tick)); byte[] pending = owner.Save();
                var replay = CapsuleControllerWorld.Load(pending); Check(pending.AsSpan().SequenceEqual(replay.Save()), name + "-pending-load-canonical-tick" + tick);
                var result = owner.Step(); var replayResult = replay.Step(); byte[] accepted = owner.Save();
                Check(accepted.AsSpan().SequenceEqual(replay.Save()) && Numeric(owner, result) == Numeric(replay, replayResult), name + "-pending-suffix-complete-save-hits-events-tick" + tick);
                if (step && tick == 1) Check(owner.State.StepProgress is not null && owner.State.Stepped, "controller-public-step-progress-established");
                if (!step && tick == 1) Check(owner.State.Grounded, "controller-ground-retained");
                if (!step && tick == 2) Check(result.Hits.Any(hit => hit.TargetId == 100), "controller-wall-hit-retained");
                if (!step && tick == 3) Check(!owner.State.Grounded && owner.State.VerticalSpeedRaw > 0, "controller-ground-jump-retained");
                trace.AddRange([Hash(pending), Hash(accepted), Numeric(owner, result)]); Observe(name, Owned(owner), 0, 60);
                if (!step && tick == 1) hashes.Add("controller-first-tick", HashStrings([Hash(pending), Hash(accepted), Numeric(owner, result)]));
            }
            byte[] final = owner.Save(); Check(final.AsSpan().SequenceEqual(CapsuleControllerWorld.Load(final).Save()), name + "-final-full-canonical"); hashes.Add(name, HashStrings(trace));
        }
        ControllerTrace("controller-ground-wall-jump", false, 3);
        ControllerTrace("controller-step-progress", true, 2);

        var boundary = Controller(bound: true); boundary.Step(); boundary.SetInput(new(new(S / 32, 0, 0))); byte[] pendingBoundary = boundary.Save(); int? previous = Count(Owned(boundary));
        string boundaryError = Failure(() => boundary.Step()); Check(boundaryError == "QUERY_BOUNDS", "controller-late-query-bound-error;actual=" + boundaryError);
        Check(pendingBoundary.AsSpan().SequenceEqual(boundary.Save()) && boundary.PendingInput is not null, "controller-late-query-bound-full-save-and-pending-held");
        New(previous == Count(Owned(boundary)) && previous == 60, "controller-late-query-bound-last-success-counter-held"); hashes.Add("controller-late-query-bound", Hash(pendingBoundary)); errors.Add("controller-late-query-bound", boundaryError);

        byte[] rawInitial = Triggers().Save(); var raw = RigidDynamicsWorld.Load(rawInitial); var rawSteps = new List<(string Save, string Events)>();
        for (int tick = 1; tick <= 2; tick++)
        {
            var result = raw.Step(); byte[] accepted = raw.Save(); rawSteps.Add((Hash(accepted), Events(result)));
            Check(result.Events.Length == 0 && result.TriggerEvents.Length == 1 && result.TriggerEvents[0].Kind == (tick == 1 ? TriggerEventKind.Enter : TriggerEventKind.Stay), "all-static-trigger-enter-stay-tick" + tick);
            Observe("all-static-trigger", raw, 0, 60);
        }
        hashes.Add("all-static-trigger", HashStrings(rawSteps.SelectMany(row => new[] { row.Save, row.Events })));
        byte[] parent = raw.Save(); var fork = raw.Fork(); New(Count(fork) == Count(raw), "all-static-public-fork-copies-successful-counter");
        var forkResult = fork.Step(); Check(parent.AsSpan().SequenceEqual(raw.Save()) && !parent.AsSpan().SequenceEqual(fork.Save()) && forkResult.TriggerEvents.Single().Kind == TriggerEventKind.Stay, "all-static-fork-step-parent-independent");
        Observe("all-static-fork", fork, 0, 60); hashes.Add("all-static-fork", HashStrings([Hash(parent), Hash(fork.Save()), Events(forkResult)]));
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var jobs = RigidDynamicsWorld.Load(rawInitial);
            for (int tick = 1; tick <= 2; tick++)
            {
                var result = jobs.StepJobs(scheduler); Check(Hash(jobs.Save()) == rawSteps[tick - 1].Save && Events(result) == rawSteps[tick - 1].Events, "all-static-jobs" + workers + "-complete-save-events-tick" + tick);
                Observe("all-static-jobs", jobs, workers, 0);
            }
        }
        void Reject(string name, RigidDynamicsWorld world, Action action, string expectedPrefix)
        {
            byte[] before = world.Save(); int? count = Count(world); string actual = Failure(action);
            Check(actual.StartsWith(expectedPrefix, StringComparison.Ordinal), name + ";expected=" + expectedPrefix + ";actual=" + (actual.Length == 0 ? "<no exception>" : actual));
            Check(before.AsSpan().SequenceEqual(world.Save()), name + "-complete-state-held"); New(Count(world) == count, name + "-successful-counter-held"); errors.Add(name, actual); hashes.Add(name, Hash(before));
        }
        var guarded = RigidDynamicsWorld.Load(rawInitial); using (var scheduler = new JobScheduler(1)) guarded.StepJobs(scheduler);
        var disposed = new JobScheduler(1); disposed.Dispose(); Reject("all-static-disposed-scheduler", guarded, () => guarded.StepJobs(disposed), "ObjectDisposedException:");
        using (var scheduler = new JobScheduler(2))
        {
            using var release = new ManualResetEventSlim(); var graph = new JobGraph(); graph.Add(() => release.Wait()); var completion = scheduler.Schedule(graph);
            try { Reject("all-static-busy-scheduler", guarded, () => guarded.StepJobs(scheduler), "InvalidOperationException:The scheduler already has an active graph."); }
            finally { release.Set(); completion.Complete(); }
            var reentry = new JobGraph(); reentry.Add(() => guarded.StepJobs(scheduler)); Reject("all-static-worker-scheduler-reentry", guarded, () => scheduler.Schedule(reentry).Complete(), "InvalidOperationException:Job workers cannot schedule, complete, or dispose a scheduler.");
        }
        New(Count(guarded) == 0, "all-static-scheduler-rejections-keep-original-jobs-counter-zero");
        Reject("all-static-wrench-first-static-input", raw, () => raw.Step([new(1, new(129 * S, 0, 0), default)]), "DYNAMICS_STATIC_INPUT");
        Reject("all-static-zero-impulse", raw, () => raw.Step(impulses: [new(1, default, default)]), "DYNAMICS_STATIC_INPUT");
        foreach (bool dynamic in new[] { false, true })
        {
            var world = new RigidDynamicsWorld([Ball(1, new(0, 2 * S, 0), !dynamic)], scaleProfile: dynamic ? RigidWorldScaleProfile.Test1024 : null); var result = world.Step();
            Observe(dynamic ? "guard-outside-dynamic" : "guard-outside-old-small", world, 0, 0); hashes.Add(dynamic ? "guard-outside-dynamic" : "guard-outside-old-small", HashStrings([Hash(world.Save()), Events(result)]));
        }
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteBoolean("counterAvailable", Counter is not null);
            writer.WriteStartObject("semanticHashes"); foreach (var row in hashes) writer.WriteString(row.Key, row.Value); writer.WriteEndObject();
            writer.WriteStartObject("rejections"); foreach (var row in errors) writer.WriteString(row.Key, row.Value); writer.WriteEndObject();
            writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray(); writer.WriteStartArray("newChecks"); foreach (string name in newChecks) writer.WriteStringValue(name); writer.WriteEndArray();
            writer.WriteStartArray("observations"); foreach (var row in observations) WriteObservation(writer, row); writer.WriteEndArray();
            writer.WriteString("scope", "Small explicit LargeController ground/wall/jump and StepProgress/pending suffix, all-static Trigger Enter/Stay, public Fork ownership, jobs1/2/4 complete bytes/events and scheduler lifetime/busy/reentry, static-input diagnostic precedence and dynamic/old-small guard fallback. Optional successful counter is outside authority hashes. No prior6.3 full suite, headers, 128Ticks, host/GPU or accepted-cache mutation."); writer.WriteEndObject();
        });
    }

    public static string LegacyChecks()
    {
        Require(Environment.GetEnvironmentVariable(LegacyVariable) == "1", "static-empty-legacy-explicit-switch");
        var owner = Controller(); owner.SetInput(Walk(1)); byte[] pending = owner.Save(); var result = owner.Step(); byte[] accepted = owner.Save();
        Require(accepted.AsSpan().SequenceEqual(CapsuleControllerWorld.Load(accepted).Save()), "static-empty-legacy-full-canonical");
        int? skipped = Count(Owned(owner)); if (Counter is not null) Require(skipped == 0, "static-empty-legacy-counter-zero");
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("semanticHash", HashStrings([Hash(pending), Hash(accepted), Numeric(owner, result)]));
            if (skipped is { } value) writer.WriteNumber("staticEmptyPositionPassesSkipped", value); else writer.WriteNull("staticEmptyPositionPassesSkipped");
            writer.WriteString("scope", "One small explicit LargeController first tick in a separate product ALC, process-fixed Legacy preparation switch; complete pending/accepted Save, hits/events/numeric state equal the ordinary path. No additional performance window."); writer.WriteEndObject();
        });
    }

    public static string Measure(int count)
    {
        Require(count is 1000 or 4000, "static-empty-performance-count"); var owner = Controller(count); owner.SetInput(new(new(0, 0, S / 256))); owner.Step();
        var samples = new List<(long Tick, double Ms, long Bytes, int G0, int G1, int G2, int? Skipped)>(); var trace = new List<string>();
        for (int i = 0; i < 2; i++)
        {
            owner.SetInput(new(new(0, 0, S / 256))); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            var result = owner.Step(); long end = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int collections0 = GC.CollectionCount(0) - g0, collections1 = GC.CollectionCount(1) - g1, collections2 = GC.CollectionCount(2) - g2;
            int? skipped = Count(Owned(owner)); if (Counter is not null) Require(skipped == 60, "filtered-terrain-measured-static-empty-counter60");
            samples.Add((owner.Tick, (end - start) * 1000.0 / Stopwatch.Frequency, bytes, collections0, collections1, collections2, skipped)); trace.Add(Numeric(owner, result));
        }
        byte[] saved = owner.Save(); Require(saved.AsSpan().SequenceEqual(CapsuleControllerWorld.Load(saved).Save()), "filtered-terrain-measured-full-canonical");
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteNumber("bodies", count); writer.WriteNumber("warmTicks", 1); writer.WriteNumber("measuredTicks", 2); writer.WriteNumber("snapshotBytes", saved.Length);
            writer.WriteString("controllerSha256", Hash(saved)); writer.WriteString("movementSha256", HashStrings(trace)); writer.WriteStartArray("samples");
            foreach (var row in samples)
            {
                writer.WriteStartObject(); writer.WriteNumber("tick", row.Tick); writer.WriteNumber("milliseconds", row.Ms); writer.WriteNumber("coordinatorAllocatedBytes", row.Bytes); writer.WriteNumber("gen0Collections", row.G0); writer.WriteNumber("gen1Collections", row.G1); writer.WriteNumber("gen2Collections", row.G2);
                if (row.Skipped is { } skipped) writer.WriteNumber("staticEmptyPositionPassesSkipped", skipped); else writer.WriteNull("staticEmptyPositionPassesSkipped"); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteString("scope", "Same explicit LargeController1000/4000, sole kinematic Capsule and fixed Sphere/Box/Plane, serial grounded Z-walk. Remote Body Layer2/Mask2 is excluded by ControllerQuery Layer1/Mask1; only nearby Box/Sphere/Plane is eligible. Capacity/filtered-terrain window, not general4000-candidate narrowphase. One warm1/timed2 window per product in AB order. Input, construction, hashes/counters and explicit final Save/Load are outside Step time/allocation; natural GC reported. No host/GPU/tail guarantee."); writer.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    {
        protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; }
    }
    private static JsonElement Call(Type type, string name, params object[] arguments)
    {
        using var json = JsonDocument.Parse((string)type.GetMethod(name)!.Invoke(null, arguments)!); return json.RootElement.Clone();
    }
    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || !Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use fixed JIT, absolute products and a new output directory.");
        Type Load(string directory) { var context = new ProductContext(directory); return context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")).GetType(typeof(StaticEmptyPositionChecks).FullName!, true)!; }
        var beforeType = Load(beforeDirectory); var afterType = Load(afterDirectory); var before = Call(beforeType, "Checks"); var after = Call(afterType, "Checks");
        foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.GetProperty(property).GetRawText() == after.GetProperty(property).GetRawText(), "static-empty-before-after-exact-" + property);
        Require(!before.GetProperty("counterAvailable").GetBoolean() && after.GetProperty("counterAvailable").GetBoolean(), "static-empty-success-counter-only-after");
        JsonElement beforeLegacy, afterLegacy; string? previousLegacy = Environment.GetEnvironmentVariable(LegacyVariable);
        try
        {
            Environment.SetEnvironmentVariable(LegacyVariable, "1"); beforeLegacy = Call(Load(beforeDirectory), "LegacyChecks"); afterLegacy = Call(Load(afterDirectory), "LegacyChecks");
        }
        finally { Environment.SetEnvironmentVariable(LegacyVariable, previousLegacy); }
        string firstTick = before.GetProperty("semanticHashes").GetProperty("controller-first-tick").GetString()!;
        Require(beforeLegacy.GetProperty("semanticHash").GetString() == firstTick && afterLegacy.GetProperty("semanticHash").GetString() == firstTick, "static-empty-explicit-legacy-full-save-hits-events-equal-ordinary");
        var performance = new List<(int Count, JsonElement Before, JsonElement After)>();
        foreach (int count in new[] { 1000, 4000 })
        {
            var a = Call(beforeType, "Measure", count); var b = Call(afterType, "Measure", count);
            foreach (string property in new[] { "snapshotBytes", "controllerSha256", "movementSha256" }) Require(a.GetProperty(property).GetRawText() == b.GetProperty(property).GetRawText(), "filtered-terrain" + count + "-measured-exact-" + property);
            performance.Add((count, a, b));
        }
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("mode", "large-static-position"); writer.WriteString("baseline", "7ffff85"); writer.WritePropertyName("beforeChecks"); before.WriteTo(writer); writer.WritePropertyName("afterChecks"); after.WriteTo(writer); writer.WritePropertyName("beforeLegacy"); beforeLegacy.WriteTo(writer); writer.WritePropertyName("afterLegacy"); afterLegacy.WriteTo(writer); writer.WriteStartArray("controllerPerformance");
            foreach (var row in performance) { writer.WriteStartObject(); writer.WriteNumber("bodies", row.Count); writer.WritePropertyName("before"); row.Before.WriteTo(writer); writer.WritePropertyName("after"); row.After.WriteTo(writer); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteString("scope", "Same-source independent old/new ALCs, exact complete Save/hits/events/error semantics, optional success counter outside authority hashes; one AB warm1/timed2 filtered-terrain1000/4000 Controller window. No previous full suite or general4000 narrowphase/host/GPU certification."); writer.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunStaticEmptyPosition(string beforeDirectory, string afterDirectory, string outputDirectory) => StaticEmptyPositionChecks.Run(beforeDirectory, afterDirectory, outputDirectory);
}
