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

// Same source for eb86d72 and the candidate. The expected sweep side visits
// every target through the unchanged public RigidSweep; it uses no index.
public static class RawSphereCcdCandidateChecks
{
    private const long S = Fix64.Scale, H = S / 256;
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type? Candidates = typeof(RigidDynamicsWorld).Assembly.GetType("Engine.Physics.RigidRawSphereCcdCandidates");
    private static readonly string[] CounterNames = ["LastRawSphereCcdIndexBuildCount", "LastRawSphereCcdQueryCount", "LastRawSphereCcdCandidateCount", "LastRawSphereCcdNarrowPhaseCount"];
    private static readonly PropertyInfo?[] Counters = CounterNames.Select(name => typeof(RigidDynamicsWorld).GetProperty(name)).ToArray();
    private static EntityId Entity(uint id) => EntityId.Parse($"7bd10000-0000-4000-8000-{id:x12}");
    private static ContactBody Sphere(uint id, PhysicsVector3 position, PhysicsVector3 velocity = default, bool stationary = false, bool geometry = false)
        => new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), position, velocity, PhysicsQuaternion.Identity, default), stationary, geometry ? RigidGeometry.Sphere(S / 8) : null);
    private static ContactBody Box(uint id, PhysicsVector3 position, bool stationary = true)
        => new(new(new(id, RigidShape.Box, S, new(S / 8, S / 8, S / 8)), position, default, PhysicsQuaternion.Identity, default), stationary);
    private static RigidDynamicsWorld Crossing(RigidWorldScaleProfile profile = RigidWorldScaleProfile.Test1024, bool geometry = false, bool filtered = false)
        => new([Sphere(1, default, new(32 * S, 0, 0), geometry: geometry), Sphere(2, new(7 * S / 16, 0, 0), new(-32 * S, 0, 0))], continuousBodies: [1],
            collision: filtered ? new RigidCollisionConfiguration([new(1, 1, 0)], scaleProfile: profile) : null, scaleProfile: profile);
    private static RigidDynamicsWorld Band(int k)
        => new([Sphere(1, default, new(65792, 0, 0)), Sphere(10, new(S / 4 + RigidSweep.ContactBandRaw + 257 + k, 0, 0), stationary: true)], continuousBodies: [1], scaleProfile: RigidWorldScaleProfile.Test1024);
    private static RigidDynamicsWorld Ties()
        => new([Sphere(1, default, new(32 * S, 0, 0)), Sphere(3, new(0, 2 * S, 0), new(32 * S, 0, 0)), Sphere(10, new(3 * S / 8, 0, 0), stationary: true), Sphere(20, new(3 * S / 8, 2 * S, 0), stationary: true)],
            settings: new(default, S), continuousBodies: [3, 1], scaleProfile: RigidWorldScaleProfile.Test1024);
    private static RigidDynamicsWorld StaticBoxMaterial()
        => new([Sphere(1, new(-S / 2, 0, 0), new(32 * S, 0, 0)), Box(10, default), Box(30, new(32 * S, 0, 0))], continuousBodies: [1], materials: [new(10, new(0, 0, S))], scaleProfile: RigidWorldScaleProfile.Test1024);
    private static ColliderCollisionFilter Metadata(RigidDynamicsWorld world, uint id)
        => world.CollisionConfiguration?.Filters.FirstOrDefault(f => f.Id == id) is { Id: not 0 } found ? found : new(id, 1, uint.MaxValue);
    private static bool Allowed(RigidDynamicsWorld world, uint a, uint b)
    { var x = Metadata(world, a); var y = Metadata(world, b); return !x.IsTrigger && !y.IsTrigger && (x.Layer & y.Mask) != 0 && (y.Layer & x.Mask) != 0 && world.CollisionConfiguration?.DisabledPairs.Any(p => p.ColliderA == Math.Min(a, b) && p.ColliderB == Math.Max(a, b)) != true; }
    private static (uint Moving, SweepHit Hit)[] FullSphereSweeps(RigidDynamicsWorld world, long duration)
    {
        var result = new List<(uint, SweepHit)>(); var bodies = world.Bodies; var time = Fix64.FromRaw(duration);
        foreach (uint id in world.ContinuousBodies)
        {
            var moving = bodies.Single(b => b.State.Definition.Id == id);
            foreach (var target in bodies) if (target.State.Definition.Id != id && target.State.Definition.Shape == RigidShape.Sphere && Allowed(world, id, target.State.Definition.Id))
            {
                // Every eligible Sphere enters the full old public sweep. The
                // expected side never consults candidate bounds or a tree.
                var hit = RigidSweep.SphereAgainstSphere(moving.State, moving.State.Velocity * time, target.State, target.IsStatic ? default : target.State.Velocity * time);
                if (hit is { } value) result.Add((id, value));
            }
        }
        return result.OrderBy(row => row.Item1).ThenBy(row => row.Item2.TargetId).ToArray();
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> values)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); var rows = values.ToArray(); w.Write(rows.Length); foreach (string row in rows) w.Write(row); w.Flush(); return Hash(stream.ToArray()); }
    private static string SweepHash((uint Moving, SweepHit Hit)[] rows)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); w.Write(rows.Length); foreach (var row in rows) { w.Write(row.Moving); w.Write(row.Hit.TargetId); w.Write(row.Hit.FractionRaw); w.Write(row.Hit.Point.XRaw); w.Write(row.Hit.Point.YRaw); w.Write(row.Hit.Point.ZRaw); w.Write(row.Hit.Normal.XRaw); w.Write(row.Hit.Normal.YRaw); w.Write(row.Hit.Normal.ZRaw); } w.Flush(); return Hash(stream.ToArray()); }
    private static string Events(DynamicsStepResult result) => Hash(ComparisonRunner.Events(result));
    private static string Events(MutableRigidStepChangesResult result)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); byte[] physics = ComparisonRunner.Events(result.Dynamics); w.Write(physics.Length); w.Write(physics); w.Write(result.TopologyEvents.Length); foreach (var e in result.TopologyEvents) { w.Write(e.Physics.Tick); w.Write(e.Physics.Pair.ColliderA); w.Write(e.Physics.Pair.ColliderB); w.Write((uint)e.Physics.Kind); w.Write(e.EntityA.ToString()); w.Write(e.HandleA.Index); w.Write(e.HandleA.Generation); w.Write(e.EntityB.ToString()); w.Write(e.HandleB.Index); w.Write(e.HandleB.Generation); } w.Flush(); return Hash(stream.ToArray()); }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception e) { while ((e is TargetInvocationException or JobExecutionException) && e.InnerException is not null) e = e.InnerException; return e.GetType().Name + ":" + e.Message; } }
    private static long?[] Statistics(RigidDynamicsWorld world) => Counters.Select(p => p is null ? (long?)null : (long)p.GetValue(world)!).ToArray();
    private static object CandidateIndex(RigidDynamicsWorld world, long duration)
        => Candidates!.GetConstructor(Members, null, [typeof(ContactBody[]), typeof(long)], null)!.Invoke([world.Bodies, duration]);
    private static uint[] Query(object index, ContactBody moving) => (uint[])Candidates!.GetMethod("QueryTargets", Members)!.Invoke(index, [moving])!;
    private static RigidDynamicsWorld Owned(MutableRigidSession session) => (RigidDynamicsWorld)typeof(MutableRigidSession).GetField("_physics", Members)!.GetValue(session)!;
    private static MutableRigidSession Session(RigidDynamicsWorld world, bool systems = false)
        => new(world, world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Concat(world.Planes.Select(p => new PhysicsEntityBinding(Entity(p.Id), p.Id))), seed: 0x5cc61001, systems: systems ? [new("rng", usesRandom: true), new("drain")] : null);
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private sealed record Observation(string Scene, int Workers, long Tick, long?[] Counts);
    private static void WriteCounts(Utf8JsonWriter w, long?[] counts)
    { for (int i = 0; i < CounterNames.Length; i++) { if (counts[i] is { } value) w.WriteNumber(CounterNames[i], value); else w.WriteNull(CounterNames[i]); } }

    public static string Checks()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>(); var observations = new List<Observation>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void New(bool value, string name) { if (Candidates is not null) { Require(value, name); newChecks.Add(name); } }
        void Coverage(string name, RigidDynamicsWorld world)
        {
            var hits = FullSphereSweeps(world, H); hashes.Add(name + "-full-sweep", SweepHash(hits));
            if (Candidates is null) return; var index = CandidateIndex(world, H);
            foreach (uint id in world.ContinuousBodies)
            {
                var moving = world.Bodies.Single(b => b.State.Definition.Id == id); uint[] actual = Query(index, moving);
                New(actual.SequenceEqual(actual.Order()) && actual.Distinct().Count() == actual.Length && hits.Where(h => h.Moving == id).All(h => actual.Contains(h.Hit.TargetId)), name + "-all-full-sweep-hits-covered-and-candidate-order");
                New(world.Bodies.Where(b => b.State.Definition.Shape == RigidShape.Box).All(b => actual.Contains(b.State.Definition.Id)), name + "-every-box-kept-at-any-distance");
            }
        }
        var crossing = Crossing(); var crossHits = FullSphereSweeps(crossing, H); Check(crossHits.Length == 1 && crossHits[0].Moving == 1 && crossHits[0].Hit.TargetId == 2 && crossHits[0].Hit.FractionRaw == 3 * S / 4, "relative-motion-nonccd-target-full-sweep-fraction-three-quarters"); Coverage("relative", crossing);
        var changedBodies = crossing.Bodies; changedBodies[1] = changedBodies[1] with { State = changedBodies[1].State with { Velocity = new(32 * S, 0, 0) } }; var samePose = new RigidDynamicsWorld(changedBodies, continuousBodies: [1], scaleProfile: RigidWorldScaleProfile.Test1024);
        Check(crossing.Bodies.Select(b => b.State.Position).SequenceEqual(samePose.Bodies.Select(b => b.State.Position)) && FullSphereSweeps(samePose, H).Length == 0, "same-pose-changed-target-velocity-full-sweep-miss"); Coverage("velocity-only", samePose);
        if (Candidates is not null)
        {
            var prior = CandidateIndex(crossing, H); var after = CandidateIndex(samePose, H); var bound = Candidates.GetMethod("BoundsFor", Members)!;
            New((PhysicsAabb)bound.Invoke(prior, [2u])! != (PhysicsAabb)bound.Invoke(after, [2u])! && Query(prior, crossing.Bodies[0]).Contains(2u) && !Query(after, samePose.Bodies[0]).Contains(2u), "same-pose-velocity-new-round-bounds-and-candidates-change");
        }
        foreach (int k in new[] { -1, 0, 1 }) { var world = Band(k); var hits = FullSphereSweeps(world, H); Check(k == 1 ? hits.Length == 0 : hits.Length == 1 && (k != 0 || hits[0].Hit.FractionRaw == S), "band4096-endpoint257-plus-" + k + "-first-substep-full-sweep"); Coverage("band" + k, world); }
        var ties = Ties(); Check(FullSphereSweeps(ties, H).Select(row => (row.Moving, row.Hit.TargetId, row.Hit.FractionRaw)).SequenceEqual(new[] { (1u, 10u, S), (3u, 20u, S) }), "two-independent-endpoint-full-sweeps-tie"); Coverage("endpoint-ties", ties); Coverage("all-static-boxes", StaticBoxMaterial());
        void Trace(string name, Func<RigidDynamicsWorld> factory, bool workers = false, bool fallback = false)
        {
            byte[] initial = factory().Save(); var serial = RigidDynamicsWorld.Load(initial); var result = serial.Step(); byte[] expected = serial.Save(); string events = Events(result); Check(expected.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(expected).Save()), name + "-complete-save-canonical");
            hashes.Add(name + "-step", HashStrings([Hash(initial), Hash(expected), events])); var counts = Statistics(serial); observations.Add(new(name, 0, serial.Tick, counts));
            New(counts.All(c => c >= 0) && (fallback ? counts.All(c => c == 0) : counts[0] > 0 && counts[1] > 0), name + "-successful-index-observation");
            if (name == "relative") Check(result.ContinuousImpactCount == 1 && result.Events.Count(e => e.Continuous) == 1, "relative-nonccd-target-impact-retained");
            if (name == "endpoint-ties") Check(result.Events.Where(e => e.Continuous).Select(e => (e.Substep, e.Contact.BodyA, e.Contact.BodyB)).SequenceEqual(new[] { (0, 1u, 10u), (0, 3u, 20u) }), "endpoint-duration-zero-keeps-second-tied-impact-and-id-order");
            if (name == "filtered") Check(result.ContinuousImpactCount == 0 && result.Events.Length == 0, "filtered-physical-sweep-eligibility-retained");
            if (workers) foreach (int count in new[] { 1, 2, 4 }) { using var jobs = new JobScheduler(count); var world = RigidDynamicsWorld.Load(initial); var actual = world.StepJobs(jobs); Check(expected.AsSpan().SequenceEqual(world.Save()) && Events(actual) == events, name + "-worker" + count + "-full-save-events"); observations.Add(new(name, count, world.Tick, Statistics(world))); }
        }
        Trace("relative", () => Crossing(), true); Trace("endpoint-ties", Ties, true); Trace("all-static-boxes", StaticBoxMaterial, true);
        foreach (int k in new[] { -1, 0, 1 }) Trace("band" + k, () => Band(k)); Trace("filtered", () => Crossing(filtered: true)); Trace("legacy256", () => Crossing(RigidWorldScaleProfile.Test256), fallback: true); Trace("geometry-fallback", () => Crossing(geometry: true), fallback: true);
        var parent = Crossing(); var child = parent.Fork(); var sibling = parent.Fork(); byte[] initialParent = parent.Save(); var parentResult = parent.Step(); byte[] acceptedParent = parent.Save(); Check(initialParent.AsSpan().SequenceEqual(child.Save()) && initialParent.AsSpan().SequenceEqual(sibling.Save()), "ccd-parent-step-fork-and-sibling-held");
        var childResult = child.Step(impulses: [new(1, new(-16 * S, 0, 0), default)]); Check(acceptedParent.AsSpan().SequenceEqual(parent.Save()) && initialParent.AsSpan().SequenceEqual(sibling.Save()), "ccd-child-input-step-parent-and-sibling-held"); hashes.Add("fork-parent", HashStrings([Hash(acceptedParent), Events(parentResult)])); hashes.Add("fork-child", HashStrings([Hash(child.Save()), Events(childResult)]));
        string farBox = Failure(() => _ = new RigidDynamicsWorld([Sphere(1, default), Box(999, new(100 * S, 0, 0), false)], continuousBodies: [1], scaleProfile: RigidWorldScaleProfile.Test1024)); Check(farBox == "RigidBodyException:DYNAMICS_CCD_DYNAMIC_BOX", "far-dynamic-box-old-constructor-refusal"); errors.Add("far-dynamic-box", farBox);
        var corridor = new RigidDynamicsWorld([Sphere(1, new(S / 8, 0, 0), new(32 * S, 0, 0))], [new(10, PhysicsVector3.UnitX, 0), new(11, -PhysicsVector3.UnitX, -(S / 4 + S / 10000))], new(default, S), continuousBodies: [1], scaleProfile: RigidWorldScaleProfile.Test1024); byte[] corridorBefore = corridor.Save(); var beforeCounts = Statistics(corridor); string limit = Failure(() => corridor.Step());
        Check(limit == "RigidBodyException:DYNAMICS_CCD_IMPACT_LIMIT" && corridorBefore.AsSpan().SequenceEqual(corridor.Save()), "old-eight-impact-limit-complete-state-held"); New(beforeCounts.SequenceEqual(Statistics(corridor)), "failed-ccd-last-success-statistics-held"); hashes.Add("impact-limit-held", Hash(corridorBefore)); errors.Add("impact-limit", limit);
        var session = Session(Crossing(), true); session.QueueCreate(new(Entity(100), "ccd/pending-note")); byte[] beforeFailure = session.Save(); var oldCounts = Statistics(Owned(session)); int drains = 0;
        using (var jobs = new JobScheduler(4))
        {
            string error = Failure(() => session.StepChangesJobs(jobs, systems: [new("rng", c => { c.NextRandomUInt32(); throw new InvalidOperationException("raw-ccd-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
            Check(error == "InvalidOperationException:raw-ccd-late-ecs" && drains == 1 && beforeFailure.AsSpan().SequenceEqual(session.Save()) && session.PendingCount == 1 && session.World.RngCursor == 0, "ccd-impact-then-late-ecs-drain-rng-fifo-full-state-held"); New(oldCounts.SequenceEqual(Statistics(Owned(session))), "late-ecs-accepted-ccd-statistics-held");
            var replay = MutableRigidSession.Load(beforeFailure); var expected = replay.StepChanges(systems: Good()); var actual = session.StepChangesJobs(jobs, systems: Good()); Check(session.Save().AsSpan().SequenceEqual(replay.Save()) && Events(actual) == Events(expected), "ccd-pending-resume-retry-serial-worker-full-save-events");
            hashes.Add("session-pending-held", Hash(beforeFailure)); hashes.Add("session-retry", Hash(session.Save())); hashes.Add("session-retry-events", Events(actual)); errors.Add("late-ecs", error);
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("candidateApiAvailable", Candidates is not null && Counters.All(p => p is not null)); w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("rejections"); foreach (var row in errors) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartArray("checks"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteStartArray("newChecks"); foreach (string name in newChecks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("observations"); foreach (var row in observations) { w.WriteStartObject(); w.WriteString("scene", row.Scene); w.WriteNumber("workers", row.Workers); w.WriteNumber("tick", row.Tick); WriteCounts(w, row.Counts); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Small raw Sphere relative motion/nonCCD target,4096band257 endpoint boundaries, independent ties including duration0, new-round same-pose velocity bounds, every Box merged, filter/material, Legacy256/Geometry fallback, Fork and worker1/2/4 complete Save/events, old farDynamicBox/8impact refusals and pending late ECS drain/RNG/FIFO. Full public Sphere sweep visits all targets without an index oracle. Standalone index reflection receives validated public World.Bodies and creates a new instance per motion state; it never edits an accepted world/cache/proof. Candidate/counter observations are excluded from authority hashes. No cheap valid raw NoProgress fixture is asserted, nor prior5.x/header/burst/128Tick suites."); w.WriteEndObject();
        });
    }
    private static RigidDynamicsWorld Sparse(int count)
    {
        Require(count is 1000 or 4000, "ccd-sparse-count"); var bodies = Enumerable.Range(1, count).Select(i => Sphere((uint)i, new((i - 1) % 64 * S / 2, 4 * S, (i - 1) / 64 * S / 2), i <= 32 ? new(S / 8, 0, 0) : default));
        return new(bodies, continuousBodies: Enumerable.Range(1, 32).Select(i => (uint)i), scaleProfile: count == 1000 ? RigidWorldScaleProfile.Test1024 : RigidWorldScaleProfile.Test4096);
    }
    public static string Measure(int count)
    {
        var source = Session(Sparse(count)); byte[] initial = source.Save(); var session = MutableRigidSession.Load(initial); Require(initial.AsSpan().SequenceEqual(session.Save()), "ccd-sparse-initial-canonical"); session.StepChanges(); var eventHashes = new List<string>(); var samples = new List<(long Tick, double Ms, long Bytes, int G0, int G1, int G2, long?[] Counts)>();
        for (int tick = 0; tick < 2; tick++)
        {
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long allocation = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp(); var result = session.StepChanges(); long end = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
            Require(result.Dynamics.ContinuousImpactCount == 0 && result.Dynamics.Events.Length == 0, "ccd-sparse-measured-no-impact"); eventHashes.Add(Events(result)); samples.Add((session.Tick, (end - start) * 1000.0 / Stopwatch.Frequency, bytes, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2, Statistics(Owned(session))));
        }
        byte[] saved = session.Save(), physics = Owned(session).Save(); Require(saved.AsSpan().SequenceEqual(MutableRigidSession.Load(saved).Save()) && physics.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(physics).Save()), "ccd-sparse-final-complete-canonical");
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteNumber("count", count); w.WriteNumber("continuousBodies", 32); w.WriteString("layer", "mutable-session"); w.WriteNumber("warmTicks", 1); w.WriteNumber("measuredTicks", 2); w.WriteString("initialSessionSha256", Hash(initial)); w.WriteString("sessionSha256", Hash(saved)); w.WriteString("physicsSha256", Hash(physics)); w.WriteString("eventsSha256", HashStrings(eventHashes)); w.WriteNumber("sessionSnapshotBytes", saved.Length); w.WriteNumber("physicsSnapshotBytes", physics.Length);
            w.WriteStartArray("samples"); foreach (var row in samples) { w.WriteStartObject(); w.WriteNumber("tick", row.Tick); w.WriteNumber("milliseconds", row.Ms); w.WriteNumber("coordinatorAllocatedBytes", row.Bytes); w.WriteNumber("gen0Collections", row.G0); w.WriteNumber("gen1Collections", row.G1); w.WriteNumber("gen2Collections", row.G2); WriteCounts(w, row.Counts); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "One serial Session StepChanges window warm1/measured2 after full canonical1000/4000 construction/load.32 explicitly CCD raw Spheres, radius1/8 spacing1/2, first32 velocity1/8 alongX, gravity0 and no impacts. Construction, event hashes, observations and final full Save/Load are outside Step time/allocation. Natural GC/actual coordinator bytes/counters are reported; workers/retained peak, dense contacts/impacts, tails and64Hz are not certified."); w.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, Type Runner, JsonElement Checks);
    private static JsonElement Call(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }
    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Use DOTNET_TieredCompilation=0."); if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        Product Load(string name, string directory) { var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")); var type = assembly.GetType(typeof(RawSphereCcdCandidateChecks).FullName!, true)!; return new(name, type, Call(type, "Checks")); }
        var before = Load("before", beforeDirectory); var after = Load("after", afterDirectory); foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.Checks.GetProperty(property).GetRawText() == after.Checks.GetProperty(property).GetRawText(), "raw-ccd-complete-exact-" + property); Require(!before.Checks.GetProperty("candidateApiAvailable").GetBoolean() && after.Checks.GetProperty("candidateApiAvailable").GetBoolean(), "raw-ccd-candidate-api-only-after"); var blocks = new List<(string Product, JsonElement Result)>();
        foreach (int count in new[] { 1000, 4000 }) { JsonElement? expected = null; foreach (var product in new[] { before, after }) { var result = Call(product.Runner, "Measure", count); if (expected is null) expected = result; foreach (string property in new[] { "initialSessionSha256", "physicsSha256", "sessionSha256", "eventsSha256", "physicsSnapshotBytes", "sessionSnapshotBytes" }) Require(result.GetProperty(property).GetRawText() == expected.Value.GetProperty(property).GetRawText(), "raw-ccd-large-exact-" + count + "-" + property); blocks.Add((product.Name, result)); } }
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w => { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "large-sphere-ccd"); w.WriteString("baseline", "eb86d72"); w.WritePropertyName("beforeChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterChecks"); after.Checks.WriteTo(w); w.WriteStartArray("blocks"); foreach (var row in blocks) { w.WriteStartObject(); w.WriteString("product", row.Product); w.WritePropertyName("result"); row.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray(); w.WriteString("scope", "Stage6.1 restricted rawSphereCCD candidate selection. Same-source independent product ALCs compare complete small Step Save/events/refusals plus sparse1000/4000 Session32CCD warm1/measured2 each product once. New candidate/counter observations are separate from authority hashes. No prior5.x suite, general shape/Joint/ControllerCCD, dense solver,128Tick/header/burst, performance-tail or realtime certification."); w.WriteEndObject(); }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunRawSphereCcd(string beforeDirectory, string afterDirectory, string outputDirectory) => RawSphereCcdCandidateChecks.Run(beforeDirectory, afterDirectory, outputDirectory);
}
