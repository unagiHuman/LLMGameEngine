using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;

namespace Engine.Physics.CostProbe;

// Existing public LargeWorld shape support only. This oracle enumerates all
// unordered body pairs and dynamic Plane rows without World tree/cache queries.
public static class LargeMixedShapeChecks
{
    private const long S = Fix64.Scale, Depth = S / 65536;
    private const uint Floor = 10000;
    private static readonly PhysicsQuaternion Identity = PhysicsQuaternion.Identity;
    private static readonly RigidGeometry Cube = RigidGeometry.ConvexHull(RigidConvexHull.Cook(CubeVertices()));
    private static PhysicsVector3[] CubeVertices() => Enumerable.Range(0, 8).Select(i => new PhysicsVector3((i & 1) == 0 ? -S / 8 : S / 8, (i & 2) == 0 ? -S / 8 : S / 8, (i & 4) == 0 ? -S / 8 : S / 8)).ToArray();
    private static RigidGeometry Pair(RigidGeometry geometry) => RigidGeometry.Compound([new(11, geometry, new(-S / 4, 0, 0), Identity, S), new(22, geometry, new(S / 4, 0, 0), Identity, S)]);
    private static ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 position, bool isStatic = false)
        => RigidShapeMassProperties.CreateBody(id, S, geometry, position, isStatic: isStatic);
    private static RigidDynamicsWorld ContactsScene()
        => new([Body(1, RigidGeometry.Capsule(S / 8, S / 4), new(-4 * S, 3 * S / 8 - Depth, 0)),
            Body(2, RigidGeometry.Sphere(S / 8), new(-4 * S + S / 4 - Depth, 3 * S / 8 - Depth, 0), true),
            Body(3, Cube, new(0, 2 * S, 0)), Body(4, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(S / 4 - Depth, 2 * S, 0), true),
            Body(5, Pair(Cube), new(4 * S, 2 * S, 0)), Body(6, RigidGeometry.Sphere(S / 8), new(4 * S + S / 2 - Depth, 2 * S, 0), true)],
            [new(Floor, PhysicsVector3.UnitY, 0)], new(default, WarmStart: false), scaleProfile: RigidWorldScaleProfile.Test1024);
    private static RigidContact[] FullNarrow(RigidDynamicsWorld world)
    {
        var bodies = world.Bodies; var rows = new List<RigidContact>();
        for (int a = 0; a < bodies.Length; a++) for (int b = a + 1; b < bodies.Length; b++)
            if (!bodies[a].IsStatic || !bodies[b].IsStatic) rows.AddRange(RigidShapeCollision.Between(bodies[a], bodies[b]));
        foreach (var body in bodies) if (!body.IsStatic) foreach (var plane in world.Planes) rows.AddRange(RigidShapeCollision.AgainstPlane(body, plane));
        return rows.OrderBy(row => row.BodyA).ThenBy(row => row.BodyB).ThenBy(row => row.ChildA).ThenBy(row => row.ChildB).ThenBy(row => row.FeatureId).ToArray();
    }
    private static RigidGeometry[] Recipe()
    {
        var sphere = RigidGeometry.Sphere(S / 8); var box = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        return [sphere, box, RigidGeometry.Capsule(S / 8, S / 4), Cube, Pair(sphere), Pair(Cube)];
    }
    private static RigidDynamicsWorld Sparse(int count, RigidGeometry[] geometry)
        => new(Enumerable.Range(0, count).Select(i => Body((uint)i + 1, geometry[i % geometry.Length], new(i % 64 * 2 * S, 4 * S, i / 64 * 2 * S))),
            [new(Floor, PhysicsVector3.UnitY, 0)], new(default, WarmStart: false), scaleProfile: count == 1000 ? RigidWorldScaleProfile.Test1024 : RigidWorldScaleProfile.Test4096);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Events(DynamicsStepResult result) => Hash(ComparisonRunner.Events(result));
    private static string HashStrings(IEnumerable<string> values)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true); var rows = values.ToArray();
        writer.Write(rows.Length); foreach (string row in rows) writer.Write(row); writer.Flush(); return Hash(stream.ToArray());
    }
    private static void Vector(BinaryWriter writer, PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static string ContactHash(RigidContact[] contacts)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true); writer.Write(contacts.Length);
        foreach (var row in contacts) { writer.Write(row.BodyA); writer.Write(row.BodyB); writer.Write(row.ChildA); writer.Write(row.ChildB); writer.Write(row.FeatureId); Vector(writer, row.Point); Vector(writer, row.Normal); writer.Write(row.PenetrationRaw); }
        writer.Flush(); return Hash(stream.ToArray());
    }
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
    public static string Checks()
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>();
        var scenes = new List<(string Name, int Bodies, int Bytes, string Save, string Events)>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void Error(Action action, string expected, string name)
        {
            string actual = Failure(action); Check(actual == expected, name + ";expected=" + expected + ";actual=" + (actual.Length == 0 ? "<no exception>" : actual)); errors.Add(name, actual);
        }
        void Oracle(string name, RigidDynamicsWorld world)
        {
            var expected = FullNarrow(world); Check(world.Contacts.AsSpan().SequenceEqual(expected), name + "-full-public-unordered-narrow-and-plane-structs"); hashes.Add(name + "-narrow", ContactHash(expected));
        }
        var contact = ContactsScene(); byte[] initial = contact.Save(); Check(initial.AsSpan(0, 8).SequenceEqual("PHYSCL37"u8) && initial.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(initial).Save()), "mixed-contact-Large37-full-canonical-initial");
        var initialRows = FullNarrow(contact); Check(initialRows.Any(row => row.BodyA == 1 && row.BodyB == 2) && initialRows.Any(row => row.BodyA == 3 && row.BodyB == 4)
            && initialRows.Any(row => row.BodyA == 5 && row.BodyB == 6 && row.ChildA == 22) && initialRows.Any(row => row.BodyA == 1 && row.BodyB == Floor), "mixed-independent-capsule-hull-compound-pairs-and-plane-active");
        Check(initialRows.All(row => row.PenetrationRaw <= RigidContactWorld.SlopRaw), "mixed-active-contact-depth-below-existing-slop"); Oracle("mixed-initial", contact);
        var serialSteps = new List<(string Save, string Events)>();
        for (int tick = 1; tick <= 2; tick++)
        {
            var result = contact.Step(); byte[] accepted = contact.Save(); Check(accepted.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(accepted).Save()), "mixed-contact-full-canonical-tick" + tick);
            Oracle("mixed-tick" + tick, contact); serialSteps.Add((Hash(accepted), Events(result)));
        }
        hashes.Add("mixed-contact-step-trace", HashStrings(serialSteps.SelectMany(row => new[] { row.Save, row.Events })));
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial);
            for (int tick = 1; tick <= 2; tick++) { var result = world.StepJobs(scheduler); Check(Hash(world.Save()) == serialSteps[tick - 1].Save && Events(result) == serialSteps[tick - 1].Events, "mixed-small-jobs" + workers + "-complete-save-events-tick" + tick); }
        }
        byte[] parent = contact.Save(); var fork = contact.Fork(); var forkResult = fork.Step(impulses: [new(3, new(S / 64, 0, 0), default)]);
        Check(parent.AsSpan().SequenceEqual(contact.Save()) && !parent.AsSpan().SequenceEqual(fork.Save()), "mixed-contact-Fork-mutation-parent-held");
        byte[] child = fork.Save(); Check(child.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(child).Save()), "mixed-contact-Fork-complete-canonical"); hashes.Add("mixed-Fork", HashStrings([Hash(parent), Hash(child), Events(forkResult)]));
        var geometry = Recipe(); Check(geometry.Select(g => g.ShapeKind).Contains(RigidGeometryKind.Capsule) && geometry.Any(g => g.ContainsConvexHull) && geometry.Length == 6, "sparse-six-shape-shared-recipe");
        foreach (int count in new[] { 1000, 4000 })
        {
            var world = Sparse(count, geometry); var bodies = world.Bodies;
            Check(bodies.All(body => !body.IsStatic) && Enumerable.Range(0, geometry.Length).All(kind => bodies.Skip(64).Any(body => ReferenceEquals(body.Geometry, geometry[kind])))
                && Enumerable.Range(count - geometry.Length, geometry.Length).All(i => ReferenceEquals(bodies[i].Geometry, geometry[i % geometry.Length])), "sparse" + count + "-all-dynamic-shared-kinds-past64-and-final-six");
            byte[] seed = world.Save(); Check(seed.AsSpan(0, 8).SequenceEqual("PHYSCL37"u8) && seed.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(seed).Save()), "sparse" + count + "-complete-initial-canonical");
            var result = world.Step(); byte[] accepted = world.Save(); Check(result.Events.Length == 0 && result.TriggerEvents.Length == 0 && world.ContactCache.Length == 0, "sparse" + count + "-one-normal-numeric-tick-contact-free");
            Check(accepted.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(accepted).Save()), "sparse" + count + "-complete-final-canonical"); hashes.Add("sparse" + count, HashStrings([Hash(seed), Hash(accepted), Events(result)])); scenes.Add(("sparse-six-shape", count, accepted.Length, Hash(accepted), Events(result)));
        }
        Error(() => RigidConvexHull.Cook(Enumerable.Repeat(default(PhysicsVector3), 33)), "HULL_VERTEX_COUNT", "hull33-vertices-old-asset-cap");
        Error(() => RigidGeometry.Compound(Enumerable.Range(1, 9).Select(i => new RigidShapeChild((uint)i, Cube, default, Identity, S))), "SHAPE_CHILD_COUNT", "compound9-children-old-asset-cap");
        Error(() => RigidGeometry.Compound([new(1, Pair(Cube), default, Identity, S)]), "SHAPE_CHILD_ID_KIND", "compound-nesting-old-refusal");
        Error(() => RigidGeometry.Compound([new(1, Cube, new(65, 0, 0), Identity, S)]), "SHAPE_CENTROID", "compound-COM65raw-old-refusal");

        // One maximal public asset is shared by all candidate bodies. No large
        // canonical Load or dense solver is needed to reach the byte-cap guard.
        (int X, int Z)[] ring = [(16, 0), (15, 6), (11, 11), (6, 15), (0, 16), (-6, 15), (-11, 11), (-15, 6), (-16, 0), (-15, -6), (-11, -11), (-6, -15), (0, -16), (6, -15), (11, -11), (15, -6)];
        var maxHull = RigidConvexHull.Cook(ring.SelectMany(point => new[] { new PhysicsVector3(point.X * (S / 128), -S / 8, point.Z * (S / 128)), new PhysicsVector3(point.X * (S / 128), S / 8, point.Z * (S / 128)) }));
        Check(maxHull.Vertices.Length == 32 && maxHull.SourceCenterOfMass == default, "max-hull32-extreme-prism-centred");
        var maxGeometry = RigidGeometry.ConvexHull(maxHull); var maxCompound = RigidGeometry.Compound(Enumerable.Range(1, 8).Select(i => new RigidShapeChild((uint)i, maxGeometry, default, Identity, S)));
        var capParent = new RigidDynamicsWorld([Body(1, maxCompound, default, true)], new RigidPlane[0], new(default, WarmStart: false), scaleProfile: RigidWorldScaleProfile.Test4096); byte[] capBefore = capParent.Save();
        Check(capBefore.Length == 7330 && maxCompound.Children.Length == 8 && maxCompound.Children.All(c => ReferenceEquals(c.Geometry, maxGeometry)), "max-eight-by32-shared-asset-parent7330bytes");
        var additions = Enumerable.Range(2, 2355).Select(i => new BodyTopologyAddition(Body((uint)i, maxCompound, default, true))).ToArray();
        Error(() => capParent.WithBodyChanges(additions, []), "WORLD_SCALE_SNAPSHOT_LENGTH", "max-eight-by32-candidate2356-byte-budget-refusal");
        Check(capBefore.AsSpan().SequenceEqual(capParent.Save()) && capParent.Tick == 0 && capParent.Bodies.Length == 1 && ReferenceEquals(capParent.Bodies[0].Geometry, maxCompound), "max-asset-failed-candidate-parent-one-body-tick-and-bytes-held");
        hashes.Add("max-asset-parent-held", Hash(capBefore));
        var mapped = new RigidDynamicsWorld([Body(1, RigidGeometry.Sphere(S / 8), new(0, 4 * S, 0))], scaleProfile: RigidWorldScaleProfile.Test1024); RagdollBoneBinding[] bindings = [new(1, 0, 1, FixedBonePose.Identity)];
        var bridge = RagdollPoseBridge.CreateLargeSharedWorld(mapped, bindings); byte[] bridgeBefore = bridge.Save();
        var extra = mapped.WithBodyChanges([new(Body(2, Cube, new(4 * S, 4 * S, 0), true))], []).World;
        Error(() => RagdollPoseBridge.CreateLargeSharedWorld(extra, bindings), "RAGDOLL_WORLD_PROFILE_UNSUPPORTED", "ragdoll-unmapped-static-hull-old-profile-refusal");
        Check(bridgeBefore.AsSpan().SequenceEqual(bridge.Save()), "ragdoll-unmapped-hull-refusal-existing-bridge-held"); hashes.Add("ragdoll-old-profile-held", Hash(bridgeBefore));
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
            writer.WriteStartObject("semanticHashes"); foreach (var row in hashes) writer.WriteString(row.Key, row.Value); writer.WriteEndObject(); writer.WriteStartObject("rejections"); foreach (var row in errors) writer.WriteString(row.Key, row.Value); writer.WriteEndObject(); writer.WriteStartArray("largeScenes");
            foreach (var row in scenes) { writer.WriteStartObject(); writer.WriteString("scene", row.Name); writer.WriteNumber("bodies", row.Bodies); writer.WriteNumber("normalTicks", 1); writer.WriteNumber("snapshotBytes", row.Bytes); writer.WriteString("saveSha256", row.Save); writer.WriteString("eventsSha256", row.Events); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteNumber("maxAssetCandidateBodies", 2356); writer.WriteNumber("maxAssetCandidateWireBytes", 16781995); writer.WriteNumber("worldSnapshotByteCapacity", 16777216);
            writer.WriteString("scope", "Single existing product; independent public Narrowphase enumerates all unordered non-static-static pairs and dynamic Plane rows for six active Capsule/Hull/Compound bodies. Full structs/Save/events, Load/Fork and small workers1/2/4;1000/4000 all-dynamic contact-free shared Sphere/Box/Capsule/cubeHull/two-Sphere primitiveCompound/two-Hull Compound recipe runs one normal Tick and canonical codec checks. Existing per-asset vertex/child/nesting/COM and candidate byte caps, unmapped Hull Ragdoll refusal. No new production support, old/new performance rate, full previous suite, headers, 128Ticks, host/GPU or dense max-asset solver/Load."); writer.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    {
        protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; }
    }
    public static int Run(string productDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || !Path.IsPathFullyQualified(productDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use fixed JIT, an absolute current product and new output directory.");
        var context = new ProductContext(productDirectory); var type = context.LoadFromAssemblyPath(Path.Combine(productDirectory, "Engine.Physics.CostProbe.dll")).GetType(typeof(LargeMixedShapeChecks).FullName!, true)!;
        using var checks = JsonDocument.Parse((string)type.GetMethod("Checks")!.Invoke(null, null)!);
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("mode", "large-mixed-shapes"); writer.WriteString("checkpoint", "1b32614"); writer.WriteString("verification", "single-current-product"); writer.WritePropertyName("checks"); checks.RootElement.WriteTo(writer);
            writer.WriteString("scope", "One current six-project product build and single independent ALC check. Existing public math oracle and own canonical persistence, no before mirror or production mutation/comparative performance."); writer.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunLargeMixedShapes(string productDirectory, string outputDirectory) => LargeMixedShapeChecks.Run(productDirectory, outputDirectory);
}
