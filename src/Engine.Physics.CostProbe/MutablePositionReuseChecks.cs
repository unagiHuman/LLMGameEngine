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

public static class MutablePositionReuseChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const string LegacyVariable = "ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly PropertyInfo? Counter = typeof(RigidDynamicsWorld).GetProperty("LastNoChangePositionIterationCount");
    private static readonly FieldInfo? ReceiptUsed = typeof(RigidDynamicsWorld).GetField("_lastTickValidationReceiptUsed", Private);
    private static readonly PropertyInfo? CurrentReceipt = typeof(RigidDynamicsWorld).Assembly.GetType("Engine.Physics.RigidBodyValidationReceipt")?.GetProperty("Current", BindingFlags.Static | BindingFlags.NonPublic);
    private static EntityId Entity(uint id) => EntityId.Parse($"7ba10000-0000-4000-8000-{id:x12}");
    private static ContactBody Body(uint id, PhysicsVector3 position, RigidShape shape = RigidShape.Sphere, bool geometry = false, bool isStatic = false, PhysicsVector3 velocity = default)
    {
        var dimensions = shape == RigidShape.Box ? new PhysicsVector3(S / 4, S / 4, S / 4) : new PhysicsVector3(S / 8, 0, 0);
        return new(new(new(id, shape, S, dimensions), position, velocity, PhysicsQuaternion.Identity, default), isStatic,
            geometry ? shape == RigidShape.Box ? RigidGeometry.Box(dimensions) : RigidGeometry.Sphere(S / 8) : null);
    }
    private static RigidDynamicsWorld Sparse(RigidShape shape, bool geometry, bool sleep = false)
        => new(Enumerable.Range(1, 3).Select(i => Body((uint)i, new((i - 1) * 2 * S, 4 * S, 0), shape, geometry, velocity: new(S / 16, 0, 0))),
            [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2), sleep: sleep ? new(QuietTicks: 2) : null, scaleProfile: RigidWorldScaleProfile.Test1024);
    private static RigidDynamicsWorld FloorContact(RigidShape shape, bool geometry, long penetration)
        => new([Body(1, new(0, (shape == RigidShape.Box ? S / 4 : S / 8) - penetration, 0), shape, geometry)],
            [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024);
    private static RigidDynamicsWorld Sleeping()
    {
        var world = new RigidDynamicsWorld(Enumerable.Range(1, 3).Select(i => Body((uint)i, new((i - 1) * 2 * S, 4 * S, 0))),
            [new(Floor, PhysicsVector3.UnitY, 0)], sleep: new(QuietTicks: 2), scaleProfile: RigidWorldScaleProfile.Test1024);
        world.Step(); world.Step(); return world;
    }
    private static RigidDynamicsWorld LockedChain()
        => new(Enumerable.Range(0, 8).Select(i => Body((uint)(i + 1), new(i * (S / 4 - S / 32), 0, 0), isStatic: i is 0 or 7)),
            scaleProfile: RigidWorldScaleProfile.Test1024);
    private static MutableRigidSession Session(RigidDynamicsWorld world)
        => new(world, world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(Floor), Floor)), seed: 0x505247,
            systems: [new("rng", usesRandom: true), new("drain")]);
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private static RigidDynamicsWorld Owned(MutableRigidSession session) => (RigidDynamicsWorld)typeof(MutableRigidSession).GetField("_physics", Private)!.GetValue(session)!;
    private static int? Count(RigidDynamicsWorld world) => Counter is null ? null : (int)Counter.GetValue(world)!;
    private static bool? Used(RigidDynamicsWorld world) => ReceiptUsed is null ? null : (bool)ReceiptUsed.GetValue(world)!;
    private static object? Current() => CurrentReceipt?.GetValue(null);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> values)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); var rows = values.ToArray(); w.Write(rows.Length); foreach (string row in rows) w.Write(row); w.Flush(); return Hash(stream.ToArray()); }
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
    private static (string Code, string Text) Failure(Action action)
    { try { action(); return ("", ""); } catch (Exception e) { while ((e is TargetInvocationException or JobExecutionException) && e.InnerException is not null) e = e.InnerException; return (e is RigidBodyException rigid ? rigid.Code : e.GetType().Name, e.GetType().Name + ":" + e.Message); } }
    private sealed record Observation(string Scene, int Workers, long Tick, int? Skipped, bool? Receipt, int SerialPositionIterations, int IslandJobs, int Active);

    public static string Checks()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>(); var observations = new List<Observation>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void New(bool value, string name) { if (Counter is not null) { Require(value, name); newChecks.Add(name); } }
        void Observe(string name, RigidDynamicsWorld world, int workers, bool activity)
        {
            int? skipped = Count(world); New(skipped is >= 0 and <= 60, name + "-bounded-skipped-passes"); New(Used(world) == true, name + "-tick-validation-scope-used");
            if (workers != 0 && !activity) New(skipped == 0, name + "-no-activity-jobs-keeps-original-position-route");
            if (activity || workers == 0) New(skipped > 0, name + "-exact-unchanged-pass-adopted");
            var jobs = world.LastSolverJobStatistics; observations.Add(new(name, workers, world.Tick, skipped, Used(world), jobs.SerialPositionIterations, jobs.PositionIslandJobs, world.SleepStates.Count(s => !s.IsSleeping)));
        }
        void Trace(string name, Func<RigidDynamicsWorld> factory, bool activity = false, bool wake = false)
        {
            byte[] initial = factory().Save(); var serial = RigidDynamicsWorld.Load(initial); var expected = new List<(string Save, string Events)>();
            BodyImpulse[]? Inputs(int tick) => wake && tick == 1 ? [new(1, new(S / 8, 0, 0), default)] : null;
            for (int tick = 1; tick <= 2; tick++)
            {
                object? receipt = Current(); var result = serial.Step(impulses: Inputs(tick)); Check(ReferenceEquals(receipt, Current()), name + "-serial-receipt-restored-tick" + tick);
                expected.Add((Hash(serial.Save()), Events(result))); Observe(name, serial, 0, activity);
            }
            hashes.Add(name, HashStrings(expected.SelectMany(row => new[] { row.Save, row.Events })));
            foreach (int workers in new[] { 1, 2, 4 })
            {
                using var scheduler = new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial);
                for (int tick = 1; tick <= 2; tick++)
                {
                    object? receipt = Current(); var result = world.StepJobs(scheduler, impulses: Inputs(tick));
                    Check(Hash(world.Save()) == expected[tick - 1].Save && Events(result) == expected[tick - 1].Events && ReferenceEquals(receipt, Current()), name + "-jobs" + workers + "-tick" + tick + "-fullsave-events-receipt"); Observe(name, world, workers, activity);
                }
            }
            if (wake) Check(serial.SleepStates.Single(s => s.BodyId == 1).IsSleeping == false && serial.SleepStates.Count(s => s.IsSleeping) == 2, "sleep-wake-target-state-changes-and-other-islands-held");
        }
        Trace("primitive-sphere", () => Sparse(RigidShape.Sphere, false));
        Trace("primitive-box", () => Sparse(RigidShape.Box, false));
        Trace("geometry-sphere", () => Sparse(RigidShape.Sphere, true));
        Trace("geometry-box", () => Sparse(RigidShape.Box, true));
        Trace("sleep-wake", Sleeping, activity: true, wake: true);

        var correcting = FloorContact(RigidShape.Sphere, false, S / 32); byte[] beforeCorrection = correcting.Save(); var moved = correcting.Step();
        Check(!beforeCorrection.AsSpan().SequenceEqual(correcting.Save()) && correcting.Bodies[0].State.Position.YRaw > S / 8 - S / 32, "moving-position-pass-corrects-before-reuse");
        New(Count(correcting) is >= 0 and < 60, "moving-position-pass-misses-exact-no-change-receipt");
        hashes.Add("moving-floor-correction", Hash(correcting.Save())); hashes.Add("moving-floor-events", Events(moved)); observations.Add(new("moving-floor", 0, correcting.Tick, Count(correcting), Used(correcting), 0, 0, 1));
        foreach (bool geometry in new[] { false, true }) foreach (int gap in new[] { 1, 2, 3, 5 })
        {
            var world = FloorContact(RigidShape.Sphere, geometry, RigidContactWorld.SlopRaw + gap); var result = world.Step(); var bytes = world.Save();
            Check(bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()), "rounding-canonical-" + geometry + "-" + gap);
            hashes.Add("rounding-" + geometry + "-" + gap, HashStrings([Hash(bytes), Events(result)]));
        }
        void Reject(string name, RigidDynamicsWorld world, string code)
        {
            byte[] before = world.Save(); int? counter = Count(world); bool? used = Used(world); object? receipt = Current(); var error = Failure(() => world.Step());
            Check(error.Code == code && before.AsSpan().SequenceEqual(world.Save()) && ReferenceEquals(receipt, Current()), name + "-final-diagnostic-save-and-receipt-held");
            New(counter == Count(world) && used == Used(world), name + "-last-success-observations-held"); hashes.Add(name, Hash(before)); errors.Add(name, error.Text);
        }
        Reject("deep-plane-overlap", FloorContact(RigidShape.Sphere, true, RigidContactWorld.MaximumOverlapRaw + 1), "DYNAMICS_DEEP_OVERLAP");
        Reject("locked-chain-final-residual", LockedChain(), "DYNAMICS_CONTACT_RESIDUAL");

        var session = Session(Sparse(RigidShape.Sphere, false, true)); session.StepChanges(systems: Good()); session.StepChanges(systems: Good());
        session.QueueCreate(new(Entity(50000), "position/late-note")); byte[] failureBefore = session.Save(); ulong cursor = session.World.RngCursor; int? beforeCount = Count(Owned(session)); bool? beforeUsed = Used(Owned(session)); object? beforeReceipt = Current(); int drains = 0;
        using (var jobs = new JobScheduler(4))
        {
            var error = Failure(() => session.StepChangesJobs(jobs, systems: [new("rng", c => { c.NextRandomUInt32(); throw new InvalidOperationException("position-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
            Check(error.Text.EndsWith(":position-late-ecs", StringComparison.Ordinal) && Volatile.Read(ref drains) == 1 && failureBefore.AsSpan().SequenceEqual(session.Save())
                && session.PendingCount == 1 && session.World.RngCursor == cursor && ReferenceEquals(beforeReceipt, Current()), "position-late-ecs-fullsave-rng-fifo-and-drained-receipt-held");
            New(beforeCount == Count(Owned(session)) && beforeUsed == Used(Owned(session)), "position-late-failure-last-success-observations-held");
            var replay = MutableRigidSession.Load(failureBefore); var expected = replay.StepChanges(systems: Good()); var actual = session.StepChangesJobs(jobs, systems: Good());
            Check(Hash(session.Save()) == Hash(replay.Save()) && Events(actual) == Events(expected), "position-late-retry-serial-jobs-fullsave-events");
            Observe("pending-session-retry", Owned(session), 4, true); hashes.Add("session-pending-held", Hash(failureBefore)); hashes.Add("session-retry", Hash(session.Save())); hashes.Add("session-retry-events", Events(actual)); errors.Add("late-ecs", error.Text);
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("counterAvailable", Counter is not null);
            w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("rejections"); foreach (var row in errors) w.WriteString(row.Key, row.Value); w.WriteEndObject();
            w.WriteStartArray("checks"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteStartArray("newChecks"); foreach (string name in newChecks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("observations"); foreach (var row in observations)
            {
                w.WriteStartObject(); w.WriteString("scene", row.Scene); w.WriteNumber("workers", row.Workers); w.WriteNumber("tick", row.Tick); if (row.Skipped is { } skipped) w.WriteNumber("noChangePositionPassesSkipped", skipped); else w.WriteNull("noChangePositionPassesSkipped");
                if (row.Receipt is { } used) w.WriteBoolean("tickValidationReceiptUsed", used); else w.WriteNull("tickValidationReceiptUsed"); w.WriteNumber("actualSerialPositionIterations", row.SerialPositionIterations); w.WriteNumber("logicalPositionIslandJobs", row.IslandJobs); w.WriteNumber("activeSleepBodies", row.Active); w.WriteEndObject();
            } w.WriteEndArray(); w.WriteString("scope", "Small successful public Steps only establish position evidence. Primitive/explicit Sphere and Box, moving correction and raw1/2/3/5 rounding, complete worker1/2/4 Save/events, Sleep wake, deep-overlap/final residual rejection, pending late ECS failure and RNG/FIFO/drain/receipt recovery. New counters and receipt use are derived observations, excluded from authority hashes. No private memo/proof is forged and no previous Sleep suite/cold4000 is repeated."); w.WriteEndObject();
        });
    }
    public static string LegacyCheck()
    {
        Require(Environment.GetEnvironmentVariable(LegacyVariable) == "1", "legacy-control-must-start-in-independent-alc"); var hashes = new SortedDictionary<string, string>(); var rows = new List<(string Name, int? Count, bool? Receipt)>();
        foreach (var item in new[] { (Name: "primitive-sphere", Shape: RigidShape.Sphere, Geometry: false), (Name: "geometry-box", Shape: RigidShape.Box, Geometry: true) })
        {
            var world = Sparse(item.Shape, item.Geometry); var values = new List<string>();
            for (int tick = 1; tick <= 2; tick++) { var result = world.Step(); values.Add(Hash(world.Save())); values.Add(Events(result)); if (Counter is not null) Require(Count(world) == 0 && Used(world) == false, "legacy-no-new-position-or-tick-reuse"); }
            hashes.Add(item.Name, HashStrings(values)); rows.Add((item.Name, Count(world), Used(world)));
        }
        return Json(w => { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartArray("observations"); foreach (var row in rows) { w.WriteStartObject(); w.WriteString("scene", row.Name); if (row.Count is { } count) w.WriteNumber("noChangePositionPassesSkipped", count); else w.WriteNull("noChangePositionPassesSkipped"); if (row.Receipt is { } used) w.WriteBoolean("tickValidationReceiptUsed", used); else w.WriteNull("tickValidationReceiptUsed"); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject(); });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, string Directory, Type ChecksType, Type MeasureType, JsonElement Checks);
    private static JsonElement Call(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }
    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || Environment.GetEnvironmentVariable(LegacyVariable) == "1") throw new ArgumentException("Use DOTNET_TieredCompilation=0 and the normal preparation policy.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        Product Load(string name, string directory)
        { var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")); var checks = assembly.GetType(typeof(MutablePositionReuseChecks).FullName!, true)!; return new(name, directory, checks, assembly.GetType(typeof(MutableSleepChecks).FullName!, true)!, Call(checks, "Checks")); }
        var before = Load("before", beforeDirectory); var after = Load("after", afterDirectory);
        foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.Checks.GetProperty(property).GetRawText() == after.Checks.GetProperty(property).GetRawText(), "position-reuse-complete-exact-" + property);
        Require(!before.Checks.GetProperty("counterAvailable").GetBoolean() && after.Checks.GetProperty("counterAvailable").GetBoolean(), "position-reuse-counter-only-after");
        JsonElement legacy; string? priorLegacy = Environment.GetEnvironmentVariable(LegacyVariable);
        try
        {
            Environment.SetEnvironmentVariable(LegacyVariable, "1"); var context = new ProductContext(afterDirectory); var assembly = context.LoadFromAssemblyPath(Path.Combine(afterDirectory, "Engine.Physics.CostProbe.dll"));
            legacy = Call(assembly.GetType(typeof(MutablePositionReuseChecks).FullName!, true)!, "LegacyCheck");
        }
        finally { Environment.SetEnvironmentVariable(LegacyVariable, priorLegacy); }
        foreach (var hash in legacy.GetProperty("semanticHashes").EnumerateObject()) Require(after.Checks.GetProperty("semanticHashes").GetProperty(hash.Name).GetString() == hash.Value.GetString(), "legacy-normal-authority-exact-" + hash.Name);
        var blocks = new List<(string Product, JsonElement Result)>();
        foreach (int active in new[] { 128, 256 })
        {
            JsonElement? expected = null;
            foreach (var product in new[] { before, after })
            {
                var result = Call(product.MeasureType, "Measure", 4000, active, "mutable-session"); if (expected is null) expected = result;
                foreach (string property in new[] { "physicsSha256", "sessionSha256", "eventsSha256", "physicsSnapshotBytes", "sessionSnapshotBytes" }) Require(result.GetProperty(property).GetRawText() == expected.Value.GetProperty(property).GetRawText(), "position-reuse-large-exact-" + active + "-" + property);
                blocks.Add((product.Name, result));
            }
        }
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-position-reuse"); w.WriteString("baseline", "b9bce15"); w.WritePropertyName("beforeChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterChecks"); after.Checks.WriteTo(w); w.WritePropertyName("afterLegacyControl"); legacy.WriteTo(w);
            w.WriteStartArray("blocks"); foreach (var row in blocks) { w.WriteStartObject(); w.WriteString("product", row.Product); w.WritePropertyName("result"); row.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Stage5.1: two4000 partial Session cells active128/256, same public MutableSleepChecks.Measure canonical seed and warm1/measured2 window once per product. Complete end Save/events/length compare exactly. Position skipped-pass and Tick receipt adoption are read from small focused successful owners, not inferred counters on the opaque measured owner. Independent-ALC Legacy control restores the process environment in finally. No previous all-idle/cold4000/burst/header suite, optional floor benchmark, dense world, tails or64Hz claim."); w.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunPositionReuse(string beforeDirectory, string afterDirectory, string outputDirectory) => MutablePositionReuseChecks.Run(beforeDirectory, afterDirectory, outputDirectory);
}
