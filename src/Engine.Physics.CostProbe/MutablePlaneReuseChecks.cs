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

// Same source for90a0acb and the candidate. Expected Plane rows always run the
// public full narrowphase; no cached rows, spatial index or receipt is an oracle.
public static class MutablePlaneReuseChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000, Wall = 999_999;
    private const string LegacyVariable = "ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly PropertyInfo? Builds = typeof(RigidDynamicsWorld).GetProperty("LastPlaneContactRowBuildCount"), Reuses = typeof(RigidDynamicsWorld).GetProperty("LastPlaneContactRowReuseCount");
    private static readonly FieldInfo? Rows = typeof(RigidDynamicsWorld).GetField("_planeContactRows", Private);
    private static EntityId Entity(uint id) => EntityId.Parse($"7bc10000-0000-4000-8000-{id:x12}");
    private static ContactBody Body(uint id, RigidShape shape, PhysicsVector3 position, bool geometry = false, bool stationary = false)
    { var dimensions = shape == RigidShape.Box ? new PhysicsVector3(S / 4, S / 4, S / 4) : new PhysicsVector3(S / 8, 0, 0); return new(new(new(id, shape, S, dimensions), position, default, PhysicsQuaternion.Identity, default), stationary, geometry ? shape == RigidShape.Box ? RigidGeometry.Box(dimensions) : RigidGeometry.Sphere(S / 8) : null); }
    private static RigidDynamicsWorld Mixed(bool sleep = false)
        => new([Body(1, RigidShape.Sphere, new(0, S / 8, 0)), Body(2, RigidShape.Box, new(2 * S, S / 4, 0)), Body(3, RigidShape.Box, new(4 * S, S / 4, 0), true), Body(4, RigidShape.Sphere, new(6 * S, 2 * S, 0)), Body(5, RigidShape.Box, new(10 * S, S / 4, 0), stationary: true)],
            [new(Floor, PhysicsVector3.UnitY, 0), new(Wall, PhysicsVector3.UnitZ, -4 * S)], new(default, FrictionRaw: S / 2), sleep: sleep ? new(QuietTicks: 2) : null, scaleProfile: RigidWorldScaleProfile.Test1024);
    private static RigidDynamicsWorld Sleeping() { var world = Mixed(true); world.Step(); world.Step(); return world; }
    private static BodyImpulse[] Inputs(int tick) => tick == 1 ? [new(4, default, default)] : [new(tick == 2 ? 1u : 2u, new(S / 8, 0, 0), default)];
    private static ColliderCollisionFilter Metadata(RigidDynamicsWorld world, uint id)
        => world.CollisionConfiguration?.Filters.FirstOrDefault(f => f.Id == id) is { Id: not 0 } found ? found : new(id, 1, uint.MaxValue);
    private static bool Allowed(RigidDynamicsWorld world, uint body, uint plane)
    { var a = Metadata(world, body); var b = Metadata(world, plane); return !a.IsTrigger && !b.IsTrigger && (a.Layer & b.Mask) != 0 && (b.Layer & a.Mask) != 0 && world.CollisionConfiguration?.DisabledPairs.Any(p => p.ColliderA == Math.Min(body, plane) && p.ColliderB == Math.Max(body, plane)) != true; }
    private static RigidContact[] Oracle(RigidDynamicsWorld world)
    {
        var rows = new List<RigidContact>();
        // All fixture Bodies are separated. Enumerate every eligible Body/Plane,
        // including empty rows. Primitive and explicit Geometry take their old
        // public full AgainstPlane paths and numeric validation independently.
        foreach (var body in world.Bodies) if (!body.IsStatic) foreach (var plane in world.Planes) if (Allowed(world, body.State.Definition.Id, plane.Id))
            rows.AddRange(body.Geometry is null ? RigidCollision.AgainstPlane(body.State, plane) : RigidShapeCollision.AgainstPlane(body, plane));
        return rows.OrderBy(c => c.BodyA).ThenBy(c => c.BodyB).ThenBy(c => c.ChildA).ThenBy(c => c.ChildB).ThenBy(c => c.FeatureId).ToArray();
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> values)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); var rows = values.ToArray(); w.Write(rows.Length); foreach (string row in rows) w.Write(row); w.Flush(); return Hash(stream.ToArray()); }
    private static string ContactHash(RigidContact[] contacts)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); w.Write(contacts.Length);
        foreach (var c in contacts) { w.Write(c.BodyA); w.Write(c.BodyB); w.Write(c.FeatureId); w.Write(c.ChildA); w.Write(c.ChildB); w.Write(c.Point.XRaw); w.Write(c.Point.YRaw); w.Write(c.Point.ZRaw); w.Write(c.Normal.XRaw); w.Write(c.Normal.YRaw); w.Write(c.Normal.ZRaw); w.Write(c.PenetrationRaw); } w.Flush(); return Hash(stream.ToArray());
    }
    private static string Events(DynamicsStepResult result) => Hash(ComparisonRunner.Events(result));
    private static string Events(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); byte[] dynamics = ComparisonRunner.Events(result.Dynamics); w.Write(dynamics.Length); w.Write(dynamics); w.Write(result.TopologyEvents.Length);
        foreach (var e in result.TopologyEvents) { w.Write(e.Physics.Tick); w.Write(e.Physics.Pair.ColliderA); w.Write(e.Physics.Pair.ColliderB); w.Write((uint)e.Physics.Kind); w.Write(e.EntityA.ToString()); w.Write(e.HandleA.Index); w.Write(e.HandleA.Generation); w.Write(e.EntityB.ToString()); w.Write(e.HandleB.Index); w.Write(e.HandleB.Generation); } w.Flush(); return Hash(stream.ToArray());
    }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception e) { while ((e is TargetInvocationException or JobExecutionException) && e.InnerException is not null) e = e.InnerException; return e.GetType().Name + ":" + e.Message; } }
    private static long? Count(RigidDynamicsWorld world, PropertyInfo? property) => property is null ? null : (long)property.GetValue(world)!;
    private static object? Dictionary(RigidDynamicsWorld world) { object? rows = Rows?.GetValue(world); return rows?.GetType().GetField("_rows", Private)?.GetValue(rows); }
    private static RigidDynamicsWorld StateChange(RigidDynamicsWorld source, uint id, Func<FreeRigidBody, FreeRigidBody> change)
    { var body = source.Bodies.Single(b => b.State.Definition.Id == id).State; return source.WithBodyStateChanges([new(id, body, change(body))]).World; }
    private sealed record Observation(string Name, int Workers, long Tick, long? Build, long? Reuse, int Skipped);
    private static MutableRigidSession Session()
    { var world = Mixed(true); return new(world, world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Concat(world.Planes.Select(p => new PhysicsEntityBinding(Entity(p.Id), p.Id))), seed: 0x50314e45, systems: [new("rng", usesRandom: true), new("drain")]); }
    private static RigidDynamicsWorld Owned(MutableRigidSession session) => (RigidDynamicsWorld)typeof(MutableRigidSession).GetField("_physics", Private)!.GetValue(session)!;
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];

    public static string Checks()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>(); var observations = new List<Observation>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void New(bool value, string name) { if (Builds is not null) { Require(value, name); newChecks.Add(name); } }
        string Contacts(RigidDynamicsWorld world, string name)
        { var expected = Oracle(world); var actual = world.Contacts; Require(actual.SequenceEqual(expected), name + "-full-againstplane-oracle"); var again = world.Contacts; Require(again.SequenceEqual(expected), name + "-repeat-owned-contacts"); if (actual.Length != 0) actual[0] = default; Require(world.Contacts.SequenceEqual(expected), name + "-caller-array-does-not-mutate-rows"); return ContactHash(expected); }
        void Observe(RigidDynamicsWorld world, string name, int workers)
        { long? built = Count(world, Builds), reused = Count(world, Reuses); New(built >= 0 && reused >= 0, name + "-successful-plane-row-observation"); Check(world.LastNoChangePositionIterationCount is >= 0 and <= 60, name + "-no-change-count-bounded-and-reset"); observations.Add(new(name, workers, world.Tick, built, reused, world.LastNoChangePositionIterationCount)); }
        void Trace(string name, Func<RigidDynamicsWorld> factory)
        {
            byte[] initial = factory().Save(); var serial = RigidDynamicsWorld.Load(initial); var expected = new List<(string Save, string Events, string Contacts)>();
            BodyImpulse[] Kicks(int tick) => name == "sleep-active" && tick == 1 ? [new(4, new(S / 8, 0, 0), default)] : Inputs(tick);
            bool observedReuse = false;
            // A completed whole-contact result can satisfy an unchanged Tick
            // without calling any Plane provider. Zero build/reuse is valid;
            // require adoption only across this trace with changed inputs.
            for (int tick = 1; tick <= 3; tick++) { var result = serial.Step(impulses: Kicks(tick)); observedReuse |= Count(serial, Reuses).GetValueOrDefault() > 0; Observe(serial, name + "-tick" + tick, 0); expected.Add((Hash(serial.Save()), Events(result), Contacts(serial, name + "-serial-tick" + tick))); }
            New(observedReuse, name + "-changed-input-trace-observes-plane-row-reuse");
            hashes.Add(name, HashStrings(expected.SelectMany(row => new[] { row.Save, row.Events, row.Contacts })));
            foreach (int workers in new[] { 1, 2, 4 })
            {
                using var jobs = new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial);
                for (int tick = 1; tick <= 3; tick++) { var result = world.StepJobs(jobs, impulses: Kicks(tick)); var row = expected[tick - 1]; Check(Hash(world.Save()) == row.Save && Events(result) == row.Events && Contacts(world, name + "-jobs" + workers + "-tick" + tick) == row.Contacts, name + "-jobs" + workers + "-complete-save-events-contacts-tick" + tick); Observe(world, name + "-tick" + tick, workers); }
            }
            Check(true, name + "-serial-and-workers-full-row-oracle-repeat-callerownership");
            if (name == "sleep-active") Check(serial.SleepStates.Count(s => s.IsSleeping) == 1 && serial.SleepStates.Single(s => s.BodyId == 3).IsSleeping, "sleep-active-alternating-wake-keeps-other-island-asleep");
        }
        Trace("mixed-plane", () => Mixed()); Trace("sleep-active", Sleeping);

        var boundaries = new List<string>();
        foreach (bool geometry in new[] { false, true }) foreach (long gap in new long[] { -RigidContactWorld.SlopRaw - 1, -1, 0, 1, 64, 65 })
        {
            var world = new RigidDynamicsWorld([Body(1, RigidShape.Sphere, new(0, S / 8 + gap, 0), geometry)], [new(Floor, PhysicsVector3.UnitY, 0)], scaleProfile: RigidWorldScaleProfile.Test1024);
            boundaries.Add(Contacts(world, "boundary-" + geometry + "-" + gap)); var result = world.Step(); boundaries.Add(Hash(world.Save())); boundaries.Add(Events(result)); boundaries.Add(Contacts(world, "boundary-after-" + geometry + "-" + gap));
        }
        Check(true, "skin-and-slop12-public-fullinput-states-before-after-plane-oracle");
        hashes.Add("skin-and-slop-fullinput-boundaries", HashStrings(boundaries));

        var parent = Mixed(); parent.Step(); _ = Contacts(parent, "fork-parent"); byte[] parentBefore = parent.Save(); var child = parent.Fork(); var sibling = parent.Fork(); object? oldDictionary = Dictionary(parent);
        New(Rows?.GetValue(parent) is not null && !ReferenceEquals(Rows!.GetValue(parent), Rows!.GetValue(child)) && ReferenceEquals(oldDictionary, Dictionary(child)), "plane-fork-independent-wrappers-share-immutable-row-dictionary");
        parent.Step(impulses: [new(1, new(S / 8, 0, 0), default)]); Check(parentBefore.AsSpan().SequenceEqual(child.Save()) && parentBefore.AsSpan().SequenceEqual(sibling.Save()), "plane-parent-step-keeps-fork-and-sibling"); New(!ReferenceEquals(oldDictionary, Dictionary(parent)) && ReferenceEquals(oldDictionary, Dictionary(child)), "plane-parent-first-write-detaches-row-dictionary");
        byte[] parentChanged = parent.Save(); child.Step(impulses: [new(4, new(S / 8, 0, 0), default)]); Check(parentChanged.AsSpan().SequenceEqual(parent.Save()) && parentBefore.AsSpan().SequenceEqual(sibling.Save()), "plane-child-step-keeps-parent-and-sibling");
        hashes.Add("fork-parent", HashStrings([Hash(parent.Save()), Contacts(parent, "fork-parent-changed")])); hashes.Add("fork-child", HashStrings([Hash(child.Save()), Contacts(child, "fork-child-changed")]));
        var changed = StateChange(child, 2, state => state with { Velocity = new(S / 16, 0, 0), AngularMomentum = new(0, S / 256, 0) });
        hashes.Add("velocity-momentum-full-witness", HashStrings([Hash(changed.Save()), Contacts(changed, "velocity-momentum-changed")])); Check(parentChanged.AsSpan().SequenceEqual(parent.Save()), "state-edit-parent-kept");
        var definition = changed.WithBodyDefinitionChanges([new(3, new(RigidGeometryKind.Box, new(S / 4, S / 4, S / 4), S), new(RigidGeometryKind.Box, new(S / 4, S / 4, S / 4), 2 * S))]).World;
        hashes.Add("geometry-mass-full-witness", HashStrings([Hash(definition.Save()), Contacts(definition, "geometry-mass-changed")]));
        var material = definition.WithMaterialChanges([new(Floor, null, new(S / 2, S / 4))]); var materialStep = material.Step(); hashes.Add("material-candidate", HashStrings([Hash(material.Save()), Contacts(material, "material-changed"), Events(materialStep)]));
        var removed = parent.WithTerrainChanges([], [], [Floor]).World; hashes.Add("plane-removed", HashStrings([Hash(removed.Save()), Contacts(removed, "plane-removed")]));
        var plane = removed.WithTerrainChanges([new(new(Floor, PhysicsVector3.UnitY, 64))], [], []).World; hashes.Add("plane-offset-reused-id", HashStrings([Hash(plane.Save()), Contacts(plane, "plane-offset-reused-id")]));
        var filtered = removed.WithTerrainChanges([new(new(Floor, PhysicsVector3.UnitY, 0), new(Floor, 1, 0))], [], []).World; hashes.Add("plane-filter-reused-id", HashStrings([Hash(filtered.Save()), Contacts(filtered, "plane-filter-mask-zero")]));
        Check(filtered.Contacts.Length == 0, "plane-filter-applied-before-each-cached-row");
        var withoutBody = parent.WithBodyChanges([], [1]).World; var reusedId = withoutBody.WithBodyChanges([new(Body(1, RigidShape.Box, new(0, S / 4, 0), true, true))], []).World;
        hashes.Add("body-kind-static-reused-id", HashStrings([Hash(reusedId.Save()), Contacts(reusedId, "body-kind-static-reused-id")])); Check(reusedId.Contacts.All(c => c.BodyA != 1), "body-id-reuse-new-static-flags-excluded");
        Check(true, "public-edit-and-topology-candidates-full-plane-oracle-repeat-callerownership");

        var bad = new RigidDynamicsWorld([Body(1, RigidShape.Sphere, new(0, S / 8 - RigidContactWorld.MaximumOverlapRaw - 1, 0), true)], [new(Floor, PhysicsVector3.UnitY, 0)], scaleProfile: RigidWorldScaleProfile.Test1024);
        byte[] badBefore = bad.Save(); string deep = Failure(() => bad.Step()); Check(deep == "RigidBodyException:DYNAMICS_DEEP_OVERLAP" && badBefore.AsSpan().SequenceEqual(bad.Save()), "deep-overlap-old-rejection-save-held"); hashes.Add("deep-overlap-held", Hash(badBefore)); errors.Add("deep-overlap", deep);
        byte[] inputBefore = parent.Save(); long? buildsBefore = Count(parent, Builds), reusesBefore = Count(parent, Reuses); string duplicate = Failure(() => parent.Step(impulses: [new(1, default, default), new(1, default, default)]));
        Check(duplicate == "RigidBodyException:DYNAMICS_INPUT_ID" && inputBefore.AsSpan().SequenceEqual(parent.Save()), "duplicate-input-old-rejection-save-held"); New(Count(parent, Builds) == buildsBefore && Count(parent, Reuses) == reusesBefore, "failed-input-last-success-row-observations-held"); errors.Add("duplicate-input", duplicate);

        var session = Session(); session.StepChanges(systems: Good()); session.StepChanges(systems: Good()); session.QueueCreateBody(new(Entity(20), "plane/late-body"), new(Body(20, RigidShape.Sphere, new(20 * S, 2 * S, 0)))); session.QueueCreate(new(Entity(50), "plane/late-note"));
        byte[] beforeFailure = session.Save(); ulong cursor = session.World.RngCursor; int drains = 0; long? oldBuilds = Count(Owned(session), Builds), oldReuses = Count(Owned(session), Reuses); string beforeContacts = Contacts(Owned(session), "session-before-failure");
        using (var jobs = new JobScheduler(4))
        {
            string error = Failure(() => session.StepChangesJobs(jobs, systems: [new("rng", c => { c.NextRandomUInt32(); throw new InvalidOperationException("plane-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
            Check(error == "InvalidOperationException:plane-late-ecs" && drains == 1 && beforeFailure.AsSpan().SequenceEqual(session.Save()) && session.PendingCount == 2 && session.World.RngCursor == cursor && Contacts(Owned(session), "session-after-failure") == beforeContacts, "late-ecs-fullsave-row-state-rng-fifo-drain-held");
            New(Count(Owned(session), Builds) == oldBuilds && Count(Owned(session), Reuses) == oldReuses, "late-ecs-accepted-row-observations-held");
            var replay = MutableRigidSession.Load(beforeFailure); var expected = replay.StepChanges(systems: Good()); var actual = session.StepChangesJobs(jobs, systems: Good());
            Check(Hash(session.Save()) == Hash(replay.Save()) && Events(actual) == Events(expected) && Contacts(Owned(session), "session-retry") == ContactHash(Oracle(Owned(replay))), "late-ecs-retry-complete-save-events-contacts"); Observe(Owned(session), "pending-session-retry", 4);
            hashes.Add("session-pending-held", Hash(beforeFailure)); hashes.Add("session-retry", Hash(session.Save())); hashes.Add("session-retry-events", Events(actual)); errors.Add("late-ecs", error);
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("planeRowApiAvailable", Builds is not null && Reuses is not null); w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("rejections"); foreach (var row in errors) w.WriteString(row.Key, row.Value); w.WriteEndObject();
            w.WriteStartArray("checks"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteStartArray("newChecks"); foreach (string name in newChecks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("observations"); foreach (var row in observations) { w.WriteStartObject(); w.WriteString("name", row.Name); w.WriteNumber("workers", row.Workers); w.WriteNumber("tick", row.Tick); if (row.Build is { } built) w.WriteNumber("planeRowsBuilt", built); else w.WriteNull("planeRowsBuilt"); if (row.Reuse is { } reused) w.WriteNumber("planeRowsReused", reused); else w.WriteNull("planeRowsReused"); w.WriteNumber("noChangePositionPassesSkipped", row.Skipped); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Independent full public AgainstPlane rows for separated primitive Sphere/Box and explicit Box Geometry, empty/hit rows, static flags and skin64/slop raw boundaries. Public Steps, alternating wake and Fork owners; velocity/momentum, mass/Geometry, Material, Plane offset/filter and removed-ID reuse. Complete worker1/2/4 Save/event/row traces, old deep/input refusals and late ECS drain/RNG/FIFO held. Cached dictionary reflection is read-only ownership evidence; new counts are successful-owner observations excluded from authority hashes. No private cache/proof or accepted input is forged; prior54/70/126/header/128Tick suites are not repeated."); w.WriteEndObject();
        });
    }
    public static string LegacyCheck()
    {
        Require(Environment.GetEnvironmentVariable(LegacyVariable) == "1", "plane-legacy-independent-alc"); var world = RigidDynamicsWorld.Load(Mixed().Save()); var trace = new List<string>();
        for (int tick = 1; tick <= 3; tick++) { var result = world.Step(impulses: Inputs(tick)); Require(world.Contacts.SequenceEqual(Oracle(world)) && world.LastNoChangePositionIterationCount == 0 && Count(world, Builds) == 0 && Count(world, Reuses) == 0, "plane-legacy-full-rows-no-reuse"); trace.Add(Hash(world.Save())); trace.Add(Events(result)); trace.Add(ContactHash(Oracle(world))); }
        return Json(w => { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mixedPlaneSha256", HashStrings(trace)); w.WriteEndObject(); });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, Type MeasureType, JsonElement Checks);
    private static JsonElement Call(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }
    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || Environment.GetEnvironmentVariable(LegacyVariable) == "1") throw new ArgumentException("Use DOTNET_TieredCompilation=0 and normal preparation.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        Product Load(string name, string directory) { var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")); return new(name, assembly.GetType(typeof(MutableSleepChecks).FullName!, true)!, Call(assembly.GetType(typeof(MutablePlaneReuseChecks).FullName!, true)!, "Checks")); }
        var before = Load("before", beforeDirectory); var after = Load("after", afterDirectory);
        foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.Checks.GetProperty(property).GetRawText() == after.Checks.GetProperty(property).GetRawText(), "plane-complete-exact-" + property);
        Require(!before.Checks.GetProperty("planeRowApiAvailable").GetBoolean() && after.Checks.GetProperty("planeRowApiAvailable").GetBoolean(), "plane-observation-only-after"); JsonElement legacy; string? prior = Environment.GetEnvironmentVariable(LegacyVariable);
        try { Environment.SetEnvironmentVariable(LegacyVariable, "1"); var context = new ProductContext(afterDirectory); var assembly = context.LoadFromAssemblyPath(Path.Combine(afterDirectory, "Engine.Physics.CostProbe.dll")); legacy = Call(assembly.GetType(typeof(MutablePlaneReuseChecks).FullName!, true)!, "LegacyCheck"); }
        finally { Environment.SetEnvironmentVariable(LegacyVariable, prior); }
        Require(legacy.GetProperty("mixedPlaneSha256").GetString() == after.Checks.GetProperty("semanticHashes").GetProperty("mixed-plane").GetString(), "plane-legacy-normal-authority-exact"); var blocks = new List<(string Product, JsonElement Result)>();
        foreach (int active in new[] { 128, 256 })
        {
            JsonElement? expected = null; foreach (var product in new[] { before, after }) { var result = Call(product.MeasureType, "Measure", 4000, active, "mutable-session"); if (expected is null) expected = result; foreach (string property in new[] { "physicsSha256", "sessionSha256", "eventsSha256", "physicsSnapshotBytes", "sessionSnapshotBytes" }) Require(result.GetProperty(property).GetRawText() == expected.Value.GetProperty(property).GetRawText(), "plane-large-exact-" + active + "-" + property); blocks.Add((product.Name, result)); }
        }
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-plane-reuse"); w.WriteString("baseline", "90a0acb"); w.WritePropertyName("beforeChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterChecks"); after.Checks.WriteTo(w); w.WritePropertyName("afterLegacyControl"); legacy.WriteTo(w); w.WriteStartArray("blocks"); foreach (var row in blocks) { w.WriteStartObject(); w.WriteString("product", row.Product); w.WritePropertyName("result"); row.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Stage5.3 two4000 partial Session cells active128/256, same public MutableSleepChecks.Measure canonical seed and warm1/measured2 window once per product. Complete end Save/event/length exact; new Plane row build/reuse counters are read only on focused successful owners, not inferred on the opaque measured owner. Independent-ALC Legacy control restores the environment in finally. Existing255 floor fixture would require the old six-scene initialization and is Test256 outside the new gate, so no extra floor benchmark or previous idle/cold/header/burst suites are run. No general dense/CCD/Controller/tail or64Hz claim."); w.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunPlaneReuse(string beforeDirectory, string afterDirectory, string outputDirectory) => MutablePlaneReuseChecks.Run(beforeDirectory, afterDirectory, outputDirectory);
}
