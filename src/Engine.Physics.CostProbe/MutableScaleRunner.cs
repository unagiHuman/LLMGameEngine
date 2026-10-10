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

// Same diagnostic source is built with both products. Only completed JSON and
// primitive parameters cross their independent AssemblyLoadContext boundaries.
public static partial class MutableScaleRunner
{
    private const long S = Fix64.Scale;
    private const ulong Seed = 0x5363616c65;
    private const int WarmTicks = 2, MeasuredTicks = 4, TotalTicks = WarmTicks + MeasuredTicks;
    private static readonly string[] Scenes = ["sparseSphere", "independentBoxPlane", "sleepSphere"];
    private static readonly Dictionary<string, MutableRigidSession> Sources = [];
    private static readonly Dictionary<string, (string[] Session, string[] Physics, string[] Events, string[] Dynamics)> Expected = [];
    private static JobScheduler? _workers4;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo PhysicsField = typeof(MutableRigidSession).GetField("_physics", PrivateInstance)!;
    private static readonly FieldInfo EcsField = typeof(MutableRigidSession).GetField("_ecs", PrivateInstance)!;

    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            string path = Path.Combine(directory, name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
    }
    private sealed record Product(string Name, Type Runner, JsonElement Manifest);

    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0")
            throw new ArgumentException("Set DOTNET_TieredCompilation=0 for the fixed-JIT comparison.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(outputDirectory)
            || afterDirectory.Length != 0 && !Path.IsPathFullyQualified(afterDirectory) || Path.Exists(outputDirectory))
            throw new ArgumentException("Use absolute product/output paths and a new output directory.");
        var products = new List<Product>();
        var blocks = new List<(string Experiment, int Pair, int Order, string Product, JsonElement Result)>();
        try
        {
            Product Load(string name, string directory)
            {
                var context = new ProductContext(directory);
                var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
                var type = assembly.GetType(typeof(MutableScaleRunner).FullName!, true)!;
                var product = new Product(name, type, InvokeJson(type, "Initialize"));
                products.Add(product); return product;
            }
            var before = Load("before", beforeDirectory);
            var after = afterDirectory.Length == 0 ? null : Load("after", afterDirectory);
            if (after is not null) Require(before.Manifest.GetRawText() == after.Manifest.GetRawText(), "before-after-complete-untimed-manifest");
            // One discarded whole-path block per product/cell warms JIT. A
            // retained block itself starts with two unmeasured simulation Ticks.
            foreach (var product in products)
            foreach (var scene in Scenes)
            foreach (int count in new[] { 64, 255 })
            foreach (string layer in new[] { "raw-world", "mutable-session" })
                _ = InvokeJson(product.Runner, "Measure", scene, count, layer, 0);
            void Pair(string scene, int count, string layer, int workers)
            {
                for (int pair = 0; pair < (after is null ? 1 : 2); pair++)
                {
                    Product[] order = after is null ? [before] : pair == 0 ? [before, after] : [after, before];
                    for (int i = 0; i < order.Length; i++)
                        blocks.Add(("controlled-short-step", pair, i, order[i].Name,
                            InvokeJson(order[i].Runner, "Measure", scene, count, layer, workers)));
                }
            }
            foreach (var scene in Scenes)
            foreach (int count in new[] { 64, 255 })
            foreach (string layer in new[] { "raw-world", "mutable-session" }) Pair(scene, count, layer, 0);
            foreach (var product in products) _ = InvokeJson(product.Runner, "Measure", "independentBoxPlane", 255, "mutable-session", 4);
            Pair("independentBoxPlane", 255, "mutable-session", 4);
            var checks = products.Select(p => (p.Name, Result: InvokeJson(p.Runner, "Checks"))).ToArray();
            if (after is not null) Require(checks.Single(c => c.Name == "after").Result.GetProperty("batchApiAvailable").GetBoolean(), "after-batch-api-required");
            var phases = InvokeJson(before.Runner, "ObservePhases");
            // Burst timing is independently prepared; Queue, flush-Step and
            // explicit Save/Load remain separate operations in the report.
            var bursts = new List<(int Pair, int Order, string Product, JsonElement Result)>();
            for (int pair = 0; pair < (after is null ? 1 : 2); pair++)
            {
                Product[] order = after is null ? [before] : pair == 0 ? [before, after] : [after, before];
                for (int i = 0; i < order.Length; i++) bursts.Add((pair, i, order[i].Name, InvokeJson(order[i].Runner, "MeasureBurst", false)));
            }
            JsonElement? batchBurst = after is null ? null : InvokeJson(after.Runner, "MeasureBurst", true);
            string[] burstFields = ["queuedCreateSha256", "afterCreateSha256", "createEventSha256", "queuedDestroySha256", "afterDestroySha256", "destroyEventSha256"];
            var burstReference = bursts[0].Result;
            foreach (var b in bursts) foreach (string field in burstFields)
                Require(b.Result.GetProperty(field).GetString() == burstReference.GetProperty(field).GetString(), "before-after-burst-" + field);
            if (batchBurst is { } batchResult) foreach (string field in burstFields)
                Require(batchResult.GetProperty(field).GetString() == burstReference.GetProperty(field).GetString(), "batch-single-burst-" + field);
            Directory.CreateDirectory(outputDirectory);
            File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
            {
                w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-scale");
                w.WriteString("scope", "Short Test256/CoreCLR diagnosis at64/255 dynamic Bodies plus one Plane/ECS Entity. Warm2/measured4 Ticks; serial AB/BA two pairs, one255 independentBox Session/four-worker cell. Complete Save and event hashes are checked outside every Step interval. Explicit observers can affect later GC. These are not1000/4000 capacity, general tail latency, Console response, or real-time certification.");
                w.WriteNumber("seed", Seed); w.WriteString("runtime", Environment.Version.ToString());
                w.WriteString("architecture", System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString());
                w.WriteNumber("logicalProcessors", Environment.ProcessorCount); w.WriteNumber("warmTicks", WarmTicks); w.WriteNumber("measuredTicks", MeasuredTicks);
                w.WritePropertyName("beforeManifest"); before.Manifest.WriteTo(w);
                w.WriteStartArray("checks"); foreach (var check in checks) { w.WriteStartObject(); w.WriteString("product", check.Name); w.WritePropertyName("result"); check.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
                w.WriteStartArray("blocks"); foreach (var b in blocks) { w.WriteStartObject(); w.WriteString("experiment", b.Experiment); w.WriteNumber("pair", b.Pair); w.WriteNumber("order", b.Order); w.WriteString("product", b.Product); w.WritePropertyName("result"); b.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
                w.WritePropertyName("beforePhaseObservation"); phases.WriteTo(w);
                w.WriteStartArray("singleQueueBursts"); foreach (var b in bursts) { w.WriteStartObject(); w.WriteNumber("pair", b.Pair); w.WriteNumber("order", b.Order); w.WriteString("product", b.Product); w.WritePropertyName("result"); b.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
                if (batchBurst is { } batch) { w.WritePropertyName("afterBatchBurst"); batch.WriteTo(w); }
                w.WriteEndObject();
            }), new UTF8Encoding(false));
            return 0;
        }
        finally { foreach (var product in products) product.Runner.GetMethod("Close")!.Invoke(null, null); }
    }

    public static string Initialize()
    {
        Require(Sources.Count == 0, "mutable-scale-already-initialized");
        var traces = new List<(string Scene, int Count, string Initial, string[] Session, string[] Physics, string[] Events, int Sleeping)>();
        foreach (string scene in Scenes)
        foreach (int count in new[] { 64, 255 })
        {
            var source = Fixture(scene, count); byte[] initial = source.Save();
            Require(initial.AsSpan().SequenceEqual(MutableRigidSession.Load(initial).Save()), "initial-fullsave-canonical");
            var session = MutableRigidSession.Load(initial); var raw = source.Physics;
            var jobs = scene == "sparseSphere" && count == 64 ? MutableRigidSession.Load(initial) : null; _workers4 ??= new JobScheduler(4);
            var states = new string[TotalTicks]; var physics = new string[TotalTicks]; var events = new string[TotalTicks]; var dynamicsHashes = new string[TotalTicks];
            MutableRigidSession? resumed = null; RigidDynamicsWorld? rawResumed = null;
            for (int i = 0; i < TotalTicks; i++)
            {
                var result = session.Step(); var rawResult = raw.Step();
                states[i] = Hash(session.Save()); physics[i] = Hash(OwnedPhysics(session).Save()); events[i] = EventHash(result);
                dynamicsHashes[i] = Hash(ComparisonRunner.Events(result.Dynamics));
                Require(physics[i] == Hash(raw.Save()) && Hash(ComparisonRunner.Events(rawResult)) == Hash(ComparisonRunner.Events(result.Dynamics)), "untimed-raw-session-tick");
                if (jobs is not null) { var jobsResult = jobs.StepJobs(_workers4); Require(states[i] == Hash(jobs.Save()) && events[i] == EventHash(jobsResult), "untimed-serial-jobs-fullsave-event-tick"); }
                if (resumed is not null)
                {
                    Require(EventHash(resumed.Step()) == events[i] && Hash(resumed.Save()) == states[i], "midpoint-session-resume");
                    var r = rawResumed!.Step(); Require(Hash(rawResumed.Save()) == physics[i] && Hash(ComparisonRunner.Events(r)) == Hash(ComparisonRunner.Events(result.Dynamics)), "midpoint-raw-resume");
                }
                if (i == 2) { resumed = MutableRigidSession.Load(session.Save()); rawResumed = RigidDynamicsWorld.Load(raw.Save()); }
            }
            int sleeping = OwnedPhysics(session).SleepStates.Count(s => s.IsSleeping);
            if (scene == "sleepSphere") Require(sleeping == count, "sleep-fixture-really-sleeping");
            string key = Key(scene, count); Sources.Add(key, source); Expected.Add(key, (states, physics, events, dynamicsHashes));
            traces.Add((scene, count, Hash(initial), states, physics, events, sleeping));
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("fixture", "mutable-test256-grid-plane-seed-v1"); w.WriteNumber("seed", Seed);
            w.WriteStartArray("scenes"); foreach (var t in traces)
            {
                w.WriteStartObject(); w.WriteString("scene", t.Scene); w.WriteNumber("bodyCount", t.Count); w.WriteNumber("ecsEntityCount", t.Count + 1); w.WriteNumber("planeCount", 1);
                w.WriteString("initialSha256", t.Initial); w.WriteNumber("sleepingAtFinal", t.Sleeping); w.WriteStartArray("ticks");
                for (int i = 0; i < TotalTicks; i++) { w.WriteStartObject(); w.WriteNumber("tick", i + 1); w.WriteString("sessionSha256", t.Session[i]); w.WriteString("physicsSha256", t.Physics[i]); w.WriteString("eventSha256", t.Events[i]); w.WriteEndObject(); }
                w.WriteEndArray(); w.WriteEndObject();
            } w.WriteEndArray(); w.WriteEndObject();
        });
    }

    public static string Measure(string scene, int count, string layer, int workers)
    {
        Require(layer is "raw-world" or "mutable-session" && workers is 0 or 4, "mutable-scale-cell");
        string key = Key(scene, count); var expected = Expected[key]; var source = Sources[key];
        MutableRigidSession? session = layer == "mutable-session" ? MutableRigidSession.Load(source.Save()) : null;
        RigidDynamicsWorld? raw = layer == "raw-world" ? source.Physics : null;
        JobScheduler? scheduler = workers == 4 ? _workers4 ??= new JobScheduler(4) : null;
        var samples = new List<(long Tick, double Ms, long Allocated, int Gen0, int Gen1, int Gen2, int Events, RigidSolverJobStatistics Jobs)>();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        for (int i = 0; i < TotalTicks; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long start = Stopwatch.GetTimestamp(); MutableRigidStepResult? pair = null; DynamicsStepResult dynamics;
            if (raw is not null) dynamics = scheduler is null ? raw.Step() : raw.StepJobs(scheduler);
            else { pair = scheduler is null ? session!.Step() : session!.StepJobs(scheduler); dynamics = pair.Dynamics; }
            double ms = Elapsed(start); long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;
            var world = raw ?? OwnedPhysics(session!);
            // Full canonical observations lie after the stopwatch/allocator
            // boundaries. Their allocations may influence subsequent Ticks.
            Require(Hash(world.Save()) == expected.Physics[i], "measured-physics-fullsave-tick");
            if (pair is not null) Require(Hash(session!.Save()) == expected.Session[i] && EventHash(pair) == expected.Events[i], "measured-session-fullsave-events-tick");
            else Require(Hash(ComparisonRunner.Events(dynamics)) == expected.Dynamics[i], "measured-raw-events-tick");
            if (i >= WarmTicks) samples.Add((world.Tick, ms, bytes, d0, d1, d2, dynamics.Events.Length, world.LastSolverJobStatistics));
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("scene", scene); w.WriteNumber("bodyCount", count); w.WriteString("layer", layer); w.WriteNumber("workers", workers);
            w.WriteString("allocationScope", "Coordinator-thread Step only; worker allocation, observers, initial cloning and private scratch peak excluded.");
            w.WriteStartArray("samples"); foreach (var t in samples)
            {
                w.WriteStartObject(); w.WriteNumber("tick", t.Tick); w.WriteNumber("wallMilliseconds", t.Ms); w.WriteNumber("coordinatorAllocatedBytes", t.Allocated);
                w.WriteNumber("gen0", t.Gen0); w.WriteNumber("gen1", t.Gen1); w.WriteNumber("gen2", t.Gen2); w.WriteNumber("impulseEventCount", t.Events); WriteJobs(w, t.Jobs); w.WriteEndObject();
            } w.WriteEndArray(); w.WriteEndObject();
        });
    }

    public static string ObservePhases()
    {
        var rows = new List<(string Scene, int Count, double EcsSave, double PhysicsSave, double SessionSave, double EcsLoad, double PhysicsLoad, double SessionLoad, double Mirror, long MirrorAllocated, RigidStepTiming Timing)>();
        var bindingsMethod = typeof(MutableRigidSession).GetMethod("Bindings", BindingFlags.Static | BindingFlags.NonPublic)!;
        var poseMethod = typeof(MutableRigidSession).GetMethod("Pose", BindingFlags.Static | BindingFlags.NonPublic,
            binder: null, types: [typeof(uint), typeof(RigidDynamicsWorld)], modifiers: null)!;
        foreach (var scene in Scenes)
        foreach (int count in new[] { 64, 255 })
        {
            var source = Sources[Key(scene, count)]; var ecs = (EcsWorld)EcsField.GetValue(source)!; var physics = OwnedPhysics(source);
            var eb = ecs.Save(); var pb = physics.Save(); var sb = source.Save();
            double es = Timed(() => _ = ecs.Save()), ps = Timed(() => _ = physics.Save()), ss = Timed(() => _ = source.Save());
            double el = Timed(() => _ = EcsWorld.Load(eb)), pl = Timed(() => _ = RigidDynamicsWorld.Load(pb)), sl = Timed(() => _ = MutableRigidSession.Load(sb));
            var mirror = EcsWorld.Load(eb); var bindings = (PhysicsEntityBinding[])bindingsMethod.Invoke(null, [mirror])!;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            double m = Timed(() => { foreach (var b in bindings) if (poseMethod.Invoke(null, [b.ColliderId, physics]) is EcsComponent pose) mirror.Set(mirror.Get(b.EntityId).Handle, pose); });
            long ma = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var raw = RigidDynamicsWorld.Load(pb); raw.EnableStepTiming(); raw.Step();
            rows.Add((scene, count, es, ps, ss, el, pl, sl, m, ma, raw.LastStepTiming));
            Require(Hash(source.Save()) == Hash(sb), "phase-companion-does-not-mutate-source");
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("scope", "Before-only independent companion observations, once per cell. Save intervals observe public encoding/copy; Load intervals observe complete validation. Session Save/Load contain child work and overlap ECS/Physics observations: do not sum. Mirror reproduces the old per-pose ECS.Set loop on a detached ECS owner, with per-body MethodInfo.Invoke overhead; it is not an instrumented Session Step breakdown. Raw phases use the existing opt-in timing on a detached World and include instrumentation overhead.");
            w.WriteStartArray("rows"); foreach (var r in rows)
            {
                w.WriteStartObject(); w.WriteString("scene", r.Scene); w.WriteNumber("bodyCount", r.Count);
                w.WriteNumber("ecsSaveMilliseconds", r.EcsSave); w.WriteNumber("physicsSaveMilliseconds", r.PhysicsSave); w.WriteNumber("sessionSaveMilliseconds", r.SessionSave);
                w.WriteNumber("ecsLoadMilliseconds", r.EcsLoad); w.WriteNumber("physicsLoadMilliseconds", r.PhysicsLoad); w.WriteNumber("sessionLoadMilliseconds", r.SessionLoad);
                w.WriteNumber("legacyMirrorMilliseconds", r.Mirror); w.WriteNumber("legacyMirrorCoordinatorAllocatedBytes", r.MirrorAllocated);
                w.WriteStartObject("rawStepPhaseMilliseconds"); w.WriteNumber("preparation", r.Timing.PreparationMilliseconds); w.WriteNumber("velocity", r.Timing.VelocityMilliseconds); w.WriteNumber("drift", r.Timing.DriftMilliseconds); w.WriteNumber("position", r.Timing.PositionMilliseconds); w.WriteNumber("validation", r.Timing.ValidationMilliseconds); w.WriteNumber("total", r.Timing.TotalMilliseconds); w.WriteEndObject(); w.WriteEndObject();
            } w.WriteEndArray(); w.WriteEndObject();
        });
    }

    public static void Close() { _workers4?.Dispose(); _workers4 = null; Sources.Clear(); Expected.Clear(); }
    private static string Key(string scene, int count) => scene + ":" + count;
    private static EntityId Entity(uint id) => EntityId.Parse($"7a510000-0000-4000-8000-{id:x12}");
    private static ContactBody Body(uint id, RigidShape shape = RigidShape.Sphere, PhysicsVector3? position = null, bool isStatic = false, PhysicsVector3? velocity = null)
        => new(new(new(id, shape, S, shape == RigidShape.Box ? new(S / 4, S / 4, S / 4) : new(S / 4, 0, 0)), position ?? new((id - 1) % 16 * 2 * S, 4 * S, (id - 1) / 16 * 2 * S), velocity ?? default, PhysicsQuaternion.Identity, default), isStatic);
    private static MutableRigidSession Fixture(string scene, int count, IEnumerable<EcsSystemDefinition>? systems = null)
    {
        Require(Scenes.Contains(scene) && count is >= 1 and <= 255, "mutable-scale-fixture");
        var bodies = Enumerable.Range(1, count).Select(i => Body((uint)i, scene == "independentBoxPlane" ? RigidShape.Box : RigidShape.Sphere,
            new((i - 1) % 16 * 2 * S, scene == "independentBoxPlane" ? S / 4 : 4 * S, (i - 1) / 16 * 2 * S), velocity: scene == "sparseSphere" ? new(S / 64, 0, 0) : default)).ToArray();
        var world = new RigidDynamicsWorld(bodies, [new(900, PhysicsVector3.UnitY, 0)],
            new(scene == "independentBoxPlane" ? new(0, -4 * S, 0) : default, FrictionRaw: S / 2),
            sleep: scene == "sleepSphere" ? new(QuietTicks: 2) : null, scaleProfile: RigidWorldScaleProfile.Test256);
        return new(world, bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(900), 900)), seed: Seed, systems: systems);
    }
    private static RigidDynamicsWorld OwnedPhysics(MutableRigidSession session) => (RigidDynamicsWorld)PhysicsField.GetValue(session)!;
    private static string EventHash(MutableRigidStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        var dynamics = ComparisonRunner.Events(result.Dynamics); writer.Write(dynamics.Length); writer.Write(dynamics); writer.Write(result.TopologyEvents.Length);
        foreach (var e in result.TopologyEvents)
        {
            writer.Write(e.Physics.Tick); writer.Write(e.Physics.Pair.ColliderA); writer.Write(e.Physics.Pair.ColliderB); writer.Write((uint)e.Physics.Kind);
            writer.Write(e.EntityA.ToString()); writer.Write(e.HandleA.Index); writer.Write(e.HandleA.Generation); writer.Write(e.EntityB.ToString()); writer.Write(e.HandleB.Index); writer.Write(e.HandleB.Generation);
        }
        return Hash(stream.ToArray());
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Require(bool passed, string name) { if (!passed) throw new InvalidOperationException(name); }
    private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
    private static double Timed(Action action) { long start = Stopwatch.GetTimestamp(); action(); return Elapsed(start); }
    private static string Json(Action<Utf8JsonWriter> action)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) { action(writer); writer.Flush(); }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }
    private static JsonElement InvokeJson(Type type, string method, params object[] arguments)
    {
        using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, arguments)!); return json.RootElement.Clone();
    }
    private static void WriteJobs(Utf8JsonWriter w, RigidSolverJobStatistics jobs)
    {
        w.WriteStartObject("jobs"); w.WriteNumber("workerCount", jobs.WorkerCount); w.WriteNumber("velocityIslandJobs", jobs.VelocityIslandJobs); w.WriteNumber("positionIslandJobs", jobs.PositionIslandJobs); w.WriteNumber("maxIslandCount", jobs.MaxIslandCount); w.WriteString("fallbackReasons", jobs.FallbackReasons.ToString()); w.WriteEndObject();
    }
}
