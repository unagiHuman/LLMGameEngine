using System.Collections;
using System.Diagnostics;
using System.Numerics;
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

/// <summary>Independent enumeration oracle: no Body spatial tree is used by the expected side.</summary>
public static class SpatialIndexChecks
{
    private const long S = Fix64.Scale;
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags Statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Type QueryGeometry = typeof(RigidDynamicsWorld).Assembly.GetType("Engine.Physics.RigidQueryGeometry", true)!;
    private static readonly Type Primitive = QueryGeometry.GetNestedType("Primitive", BindingFlags.NonPublic)!;
    private static readonly MethodInfo LeavesMethod = QueryGeometry.GetMethod("Leaves", Statics, null, [typeof(ContactBody)], null)!;
    private static readonly MethodInfo ExactBounds = QueryGeometry.GetMethod("Bounds", Statics, null, [Primitive], null)!;
    private static readonly MethodInfo ContactsMethod = typeof(RigidDynamicsWorld).GetMethod("ContactsFor", Members, null, [typeof(ContactBody[])], null)!;
    private static readonly FieldInfo? PhysicalIndex = typeof(RigidDynamicsWorld).GetField("_physicalBodyIndex", Members);
    private static readonly FieldInfo? QueryIndex = typeof(RigidDynamicsWorld).GetField("_queryBodyIndex", Members);
    private static readonly Dictionary<string, MutableRigidSession> Sources = [];
    private static readonly Dictionary<string, (string[] Saves, string[] Events)> Expected = [];
    private static readonly string[] Scenes = ["SparseSameX255", "FilterSparse255", "floor255"];
    private static EntityId Entity(uint id) => EntityId.Parse($"7b610000-0000-4000-8000-{id:x12}");
    private static object Read(object value, string name) => value.GetType().GetProperty(name, Members)?.GetValue(value)
        ?? value.GetType().GetField(name, Members)?.GetValue(value) ?? throw new InvalidOperationException("missing-member:" + name);
    private static object? Invoke(object owner, string name, params object?[] args) => owner.GetType().GetMethod(name, Members)!.Invoke(owner, args);
    private static object[] Leaves(ContactBody body) => ((IEnumerable)LeavesMethod.Invoke(null, [body])!).Cast<object>().ToArray();
    private static bool Intersects(object first, object second) => (bool)QueryGeometry.GetMethod("Intersects", Statics, null, [Primitive, second.GetType()], null)!.Invoke(null, [first, second])!;
    private static PhysicsAabb Union(PhysicsAabb a, PhysicsAabb b) => new(new(Math.Min(a.Min.XRaw, b.Min.XRaw), Math.Min(a.Min.YRaw, b.Min.YRaw), Math.Min(a.Min.ZRaw, b.Min.ZRaw)),
        new(Math.Max(a.Max.XRaw, b.Max.XRaw), Math.Max(a.Max.YRaw, b.Max.YRaw), Math.Max(a.Max.ZRaw, b.Max.ZRaw)));
    private static PhysicsAabb QueryBounds(ContactBody body)
    { var leaves = Leaves(body); var box = (PhysicsAabb)ExactBounds.Invoke(null, [leaves[0]])!; foreach (var leaf in leaves.Skip(1)) box = Union(box, (PhysicsAabb)ExactBounds.Invoke(null, [leaf])!); return box; }
    private static PhysicsAabb PhysicalBounds(ContactBody body) => body.Geometry is null ? RigidCollision.Bounds(body.State) : RigidShapeCollision.Bounds(body);
    private static bool Closed(PhysicsAabb a, PhysicsAabb b) => a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw
        && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
    private static CollisionPair[] AllPairs(ContactBody[] bodies, bool includeStatic = false)
    {
        // Deliberately visit EVERY unordered pair. Bounds are the unchanged public
        // numeric geometry functions, not tree witnesses, fat boxes, or queries.
        var boxes = bodies.Select(PhysicalBounds).ToArray(); var pairs = new List<CollisionPair>();
        for (int i = 0; i < bodies.Length; i++) for (int j = i + 1; j < bodies.Length; j++)
            if ((includeStatic || !bodies[i].IsStatic || !bodies[j].IsStatic) && Closed(boxes[i], boxes[j]))
                pairs.Add(new(Math.Min(bodies[i].State.Definition.Id, bodies[j].State.Definition.Id), Math.Max(bodies[i].State.Definition.Id, bodies[j].State.Definition.Id)));
        return pairs.OrderBy(p => p.BodyA).ThenBy(p => p.BodyB).ToArray();
    }
    private static RigidContactWorld ContactWorld(ContactBody[] bodies) => (RigidContactWorld)typeof(RigidContactWorld).GetConstructor(Members, null,
        [typeof(IEnumerable<ContactBody>), typeof(IEnumerable<RigidPlane>), typeof(ContactSettings), typeof(bool), typeof(int)], null)!.Invoke([bodies, null, default(ContactSettings), true, 256]);
    private static ColliderCollisionFilter Metadata(RigidDynamicsWorld world, uint id) => world.CollisionConfiguration?.Filters.FirstOrDefault(f => f.Id == id) is { Id: not 0 } found ? found : new(id, 1, uint.MaxValue);
    private static bool PairAllowed(RigidDynamicsWorld world, uint a, uint b, bool physical)
    {
        var x = Metadata(world, a); var y = Metadata(world, b);
        return (x.Layer & y.Mask) != 0 && (y.Layer & x.Mask) != 0 && (!physical || !x.IsTrigger && !y.IsTrigger)
            && world.CollisionConfiguration?.DisabledPairs.Any(p => p.ColliderA == Math.Min(a, b) && p.ColliderB == Math.Max(a, b)) != true
            && (!physical || !world.Joints.Any(j => j.BodyA == a && j.BodyB == b || j.BodyA == b && j.BodyB == a));
    }
    private static bool QueryAllowed(RigidDynamicsWorld world, uint id, RigidQueryFilter? filter)
    {
        var f = filter ?? new RigidQueryFilter(1, uint.MaxValue); var target = Metadata(world, id);
        return id != f.SourceId && (f.IncludeTriggers || !target.IsTrigger) && (f.Layer & target.Mask) != 0 && (target.Layer & f.Mask) != 0
            && (f.SourceId == 0 || world.CollisionConfiguration?.DisabledPairs.Any(p => p.ColliderA == Math.Min(id, f.SourceId) && p.ColliderB == Math.Max(id, f.SourceId)) != true);
    }
    private static RigidContact[] ContactOracle(RigidDynamicsWorld world)
    {
        var bodies = world.Bodies; var contacts = new List<RigidContact>();
        // No candidate index: every eligible unordered Body pair enters the old
        // public narrowphase. Planes and Mesh use their existing public geometry.
        for (int i = 0; i < bodies.Length; i++) for (int j = i + 1; j < bodies.Length; j++)
            if ((!bodies[i].IsStatic || !bodies[j].IsStatic) && PairAllowed(world, bodies[i].State.Definition.Id, bodies[j].State.Definition.Id, true))
                contacts.AddRange(RigidShapeCollision.Between(bodies[i], bodies[j]));
        foreach (var body in bodies) if (!body.IsStatic)
        {
            foreach (var plane in world.Planes) if (PairAllowed(world, body.State.Definition.Id, plane.Id, true)) contacts.AddRange(RigidShapeCollision.AgainstPlane(body, plane));
            foreach (var mesh in world.Meshes) if (PairAllowed(world, body.State.Definition.Id, mesh.Id, true)) contacts.AddRange(RigidMeshCollision.AgainstMesh(body, mesh));
        }
        return contacts.OrderBy(c => c.BodyA).ThenBy(c => c.BodyB).ThenBy(c => c.ChildA).ThenBy(c => c.ChildB).ThenBy(c => c.FeatureId).ToArray();
    }
    private static RigidMeshTriangle Placed(RigidMeshTriangle t, PhysicsVector3 position) => t with { A = t.A + position, B = t.B + position, C = t.C + position };
    private static bool Overlaps(ContactBody a, ContactBody b) => Leaves(a).Any(x => Leaves(b).Any(y => Intersects(x, y)));
    private static TriggerPair[] TriggerOracle(RigidDynamicsWorld world)
    {
        var bodies = world.Bodies; var pairs = new List<TriggerPair>();
        bool Eligible(uint a, uint b) => (Metadata(world, a).IsTrigger || Metadata(world, b).IsTrigger) && PairAllowed(world, a, b, false);
        void Add(uint a, uint b) => pairs.Add(new(Math.Min(a, b), Math.Max(a, b)));
        for (int i = 0; i < bodies.Length; i++)
        {
            uint id = bodies[i].State.Definition.Id;
            // Static/static stays eligible for Trigger. Mesh triangles are fully
            // enumerated here, so the expected Trigger side uses no BVH either.
            for (int j = i + 1; j < bodies.Length; j++) if (Eligible(id, bodies[j].State.Definition.Id) && Overlaps(bodies[i], bodies[j])) Add(id, bodies[j].State.Definition.Id);
            foreach (var plane in world.Planes) if (Eligible(id, plane.Id) && Leaves(bodies[i]).Any(x => Intersects(x, plane))) Add(id, plane.Id);
            foreach (var mesh in world.Meshes) if (Eligible(id, mesh.Id) && Leaves(bodies[i]).Any(x => mesh.Mesh.Triangles.Any(t => Intersects(x, Placed(t, mesh.Position))))) Add(id, mesh.Id);
        }
        return pairs.OrderBy(p => p.ColliderA).ThenBy(p => p.ColliderB).ToArray();
    }
    private static RigidQueryHit[] OverlapOracle(RigidDynamicsWorld world, ContactBody source, RigidQueryFilter? filter)
    {
        var hits = new List<RigidQueryHit>(); var leaves = Leaves(source);
        void Add(uint target, uint child, uint triangle, uint sourceChild) => hits.Add(new(target, child, triangle, sourceChild, triangle, 0, 0, default, default, true, false));
        foreach (var body in world.Bodies) if (QueryAllowed(world, body.State.Definition.Id, filter))
            foreach (var x in leaves) foreach (var y in Leaves(body)) if (Intersects(x, y)) Add(body.State.Definition.Id, (uint)Read(y, "ChildId"), 0, (uint)Read(x, "ChildId"));
        foreach (var plane in world.Planes) if (QueryAllowed(world, plane.Id, filter)) foreach (var leaf in leaves) if (Intersects(leaf, plane)) Add(plane.Id, 0, 0, (uint)Read(leaf, "ChildId"));
        foreach (var mesh in world.Meshes) if (QueryAllowed(world, mesh.Id, filter)) foreach (var leaf in leaves) foreach (var triangle in mesh.Mesh.Triangles)
            if (Intersects(leaf, Placed(triangle, mesh.Position))) Add(mesh.Id, 0, triangle.Id, (uint)Read(leaf, "ChildId"));
        return OrderHits(hits, false);
    }
    private static long Round(BigInteger n, BigInteger d)
    { var q = BigInteger.DivRem(BigInteger.Abs(n), d, out var r); if (r > d - r || r == d - r && !q.IsEven) q++; return checked((long)(n.Sign < 0 ? -q : q)); }
    private static RigidQueryHit[] RayOracle(RigidDynamicsWorld world, PhysicsVector3 origin, PhysicsVector3 axis, long distance, RigidQueryFilter? filter)
    {
        // All diagnostic rays use exact unit axes: no new normalization code.
        var travel = axis * Fix64.FromRaw(distance); var hits = new List<RigidQueryHit>();
        void Add(uint id, uint child, uint triangle, object? ray)
        {
            if (ray is null) return; var fraction = Read(ray, "Fraction"); var n = (BigInteger)Read(fraction, "N"); var d = (BigInteger)Read(fraction, "D");
            PhysicsVector3 point = new(Round((BigInteger)origin.XRaw * d + (BigInteger)travel.XRaw * n, d), Round((BigInteger)origin.YRaw * d + (BigInteger)travel.YRaw * n, d), Round((BigInteger)origin.ZRaw * d + (BigInteger)travel.ZRaw * n, d));
            hits.Add(new(id, child, triangle, 0, triangle, Round(n * S, d), Round(n * distance, d), point, (PhysicsVector3)Read(ray, "Normal"), (bool)Read(ray, "Inside"), false));
        }
        object? Ray(object value, RigidMeshSidedness? sidedness = null) => sidedness is { } side
            ? QueryGeometry.GetMethod("Ray", Statics, null, [value.GetType(), typeof(RigidMeshSidedness), typeof(PhysicsVector3), typeof(PhysicsVector3)], null)!.Invoke(null, [value, side, origin, travel])
            : QueryGeometry.GetMethod("Ray", Statics, null, [value.GetType(), typeof(PhysicsVector3), typeof(PhysicsVector3)], null)!.Invoke(null, [value, origin, travel]);
        foreach (var body in world.Bodies) if (QueryAllowed(world, body.State.Definition.Id, filter)) foreach (var leaf in Leaves(body)) Add(body.State.Definition.Id, (uint)Read(leaf, "ChildId"), 0, Ray(leaf));
        foreach (var plane in world.Planes) if (QueryAllowed(world, plane.Id, filter)) Add(plane.Id, 0, 0, Ray(plane));
        foreach (var mesh in world.Meshes) if (QueryAllowed(world, mesh.Id, filter)) foreach (var triangle in mesh.Mesh.Triangles) Add(mesh.Id, 0, triangle.Id, Ray(Placed(triangle, mesh.Position), mesh.Mesh.Sidedness));
        return OrderHits(hits, true);
    }
    private static RigidQueryHit[] OrderHits(IEnumerable<RigidQueryHit> hits, bool distance) => (distance ? hits.OrderBy(h => h.FractionRaw).ThenBy(h => h.TargetId) : hits.OrderBy(h => h.TargetId))
        .ThenBy(h => h.ChildId).ThenBy(h => h.TriangleId).ThenBy(h => h.SourceChildId).ThenBy(h => h.FeatureId).ToArray();
    private static ContactBody Body(uint id, PhysicsVector3 position, bool stationary = false, PhysicsVector3 velocity = default, RigidGeometry? geometry = null, PhysicsQuaternion? orientation = null)
        => geometry is null ? new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), position, velocity, orientation ?? PhysicsQuaternion.Identity, default), stationary)
            : RigidShapeMassProperties.CreateBody(id, S, geometry, position, velocity, orientation ?? PhysicsQuaternion.Identity, default, stationary);
    private static MutableRigidSession Session(RigidDynamicsWorld physics, IEnumerable<EcsSystemDefinition>? systems = null)
        => new(physics, physics.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Concat(physics.Planes.Select(p => new PhysicsEntityBinding(Entity(p.Id), p.Id))).Concat(physics.Meshes.Select(m => new PhysicsEntityBinding(Entity(m.Id), m.Id))), seed: 0x5363616c65, systems: systems);
    private static RigidDynamicsWorld Owned(MutableRigidSession session) => (RigidDynamicsWorld)typeof(MutableRigidSession).GetField("_physics", Members)!.GetValue(session)!;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string ValueHash(IEnumerable<string> values)
    {
        var items = values.ToArray(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(items.Length); foreach (string value in items) writer.Write(value); writer.Flush(); return Hash(stream.ToArray());
    }
    private static string ValueHash(IEnumerable<RigidQueryHit[]> values)
    {
        var arrays = values.ToArray(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        writer.Write(arrays.Length);
        foreach (var hits in arrays)
        {
            writer.Write(hits.Length);
            foreach (var hit in hits)
            {
                writer.Write(hit.TargetId); writer.Write(hit.ChildId); writer.Write(hit.TriangleId); writer.Write(hit.SourceChildId); writer.Write(hit.FeatureId);
                writer.Write(hit.FractionRaw); writer.Write(hit.DistanceRaw); Vector(hit.Point); Vector(hit.Normal); writer.Write(hit.StartedInside); writer.Write(hit.ProximityBand);
            }
        }
        writer.Flush(); return Hash(stream.ToArray());
    }
    private static void Require(bool passed, string name) { if (!passed) throw new InvalidOperationException(name); }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) { action(writer); writer.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception error) { while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException; return error.GetType().Name + ":" + error.Message; } }

    private static RigidDynamicsWorld MixedFixture()
    {
        var rotate = new PhysicsQuaternion(0, 0, 3_037_000_500, 3_037_000_500).Canonicalize();
        var cube = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
        var hull = RigidGeometry.ConvexHull(RigidConvexHull.Cook(Enumerable.Range(0, 8).Select(i => new PhysicsVector3((i & 1) == 0 ? -S / 4 : S / 4, (i & 2) == 0 ? -S / 4 : S / 4, (i & 4) == 0 ? -S / 4 : S / 4))));
        var compound = RigidGeometry.Compound([new(7, RigidGeometry.Sphere(S / 8), new(-S / 4, 0, 0), PhysicsQuaternion.Identity, S), new(9, cube, new(S / 4, 0, 0), rotate, S)]);
        ContactBody[] bodies = [Body(1, new(-8 * S, 4 * S, 0), geometry: cube, orientation: rotate), Body(2, new(-8 * S, 4 * S, 0), true),
            Body(3, new(0, 4 * S, 0), velocity: new(S / 64, 0, 0)), Body(4, new(S / 4, 4 * S, 0), true),
            Body(5, new(4 * S, 4 * S, 0), true), Body(6, new(4 * S, 4 * S, 0), true, geometry: cube),
            Body(7, new(8 * S, 4 * S, 0), true, geometry: cube), Body(8, new(12 * S, 4 * S, 0), geometry: RigidGeometry.Capsule(S / 8, S), orientation: rotate),
            Body(9, new(16 * S, 4 * S, 0), true, geometry: hull), Body(10, new(20 * S, 4 * S, 0), geometry: compound),
            Body(11, new(24 * S, 4 * S, 0)), Body(12, new(24 * S + S / 4, 4 * S, 0), true), Body(14, new(8 * S, 4 * S, 0), true)];
        var mesh = RigidStaticMesh.Cook([new(1, new(-S, 0, -S), new(0, 0, S), new(S, 0, -S))], RigidMeshSidedness.FrontOnly);
        var collision = new RigidCollisionConfiguration([new(3, 1, 2), new(4, 2, 1), new(5, 1, uint.MaxValue, true), new(11, 1, 2), new(12, 2, 1), new(14, 2, 0)], [new(11, 12)], RigidWorldScaleProfile.Test256);
        return new(bodies, [new(900, PhysicsVector3.UnitY, 0)], joints: [new(80, JointKind.BallSocket, 1, 2, default, default, default, default, default, default)],
            meshes: [new(901, mesh, new(28 * S, 0, 0))], collision: collision, kinematicBodies: [7], scaleProfile: RigidWorldScaleProfile.Test256);
    }
    private static MutableRigidSession PerformanceFixture(string scene)
    {
        var bodies = Enumerable.Range(1, 255).Select(i => scene == "floor255"
            ? new ContactBody(new(new((uint)i, RigidShape.Box, S, new(S / 4, S / 4, S / 4)), new((i - 1) % 16 * 2 * S, S / 4, (i - 1) / 16 * 2 * S), default, PhysicsQuaternion.Identity, default))
            : Body((uint)i, new(0, 4 * S + (i - 1) % 16 * 2 * S, (i - 1) / 16 * 2 * S), velocity: new(0, 0, S / 64))).ToArray();
        var filters = scene == "FilterSparse255" ? new RigidCollisionConfiguration(bodies.Select(b => new ColliderCollisionFilter(b.State.Definition.Id, b.State.Definition.Id % 2 == 0 ? 1u : 2u, 0)), scaleProfile: RigidWorldScaleProfile.Test256) : null;
        return Session(new(bodies, [new(900, PhysicsVector3.UnitY, 0)], new(scene == "floor255" ? new(0, -4 * S, 0) : default, FrictionRaw: S / 2), collision: filters, scaleProfile: RigidWorldScaleProfile.Test256));
    }

    public static string Run()
    {
        Sources.Clear(); Expected.Clear(); var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var proofs = new List<(string Name, object Data)>();
        void Check(bool passed, string name) { Require(passed, name); checks.Add(name); }
        void SaveHash(string name, RigidDynamicsWorld world) => hashes.Add(name, Hash(world.Save()));
        void Observe(RigidDynamicsWorld world, string name, bool triggers = true)
        {
            var bodies = world.Bodies; var pairs = AllPairs(bodies); Check(ContactWorld(bodies).CandidatePairs.SequenceEqual(pairs), name + "-allunordered-tightclosed-pairs");
            var expectedContacts = ContactOracle(world); var actualContacts = (RigidContact[])ContactsMethod.Invoke(world, [bodies])!;
            Check(actualContacts.SequenceEqual(expectedContacts), name + "-all-narrowphase-contact-order");
            if (triggers && world.Tick != 0) Check(world.TriggerPairs.SequenceEqual(TriggerOracle(world)), name + "-allunordered-exact-trigger-pairs");
            if (PhysicalIndex?.GetValue(world) is { } physical)
            {
                var unfiltered = (CollisionPair[])Invoke(physical, "Pairs", null, false)!; Check(unfiltered.SequenceEqual(pairs), name + "-owner-index-tight-pairs");
                Check(bodies.All(body => (PhysicsAabb)Invoke(physical, "BoundsFor", body.State.Definition.Id)! == PhysicalBounds(body)), name + "-all-physical-tight-bounds");
            }
        }
        string Queries(RigidDynamicsWorld world, string name)
        {
            var values = new List<RigidQueryHit[]>(); bool overlapsEqual = true, raysEqual = true, rootsEqual = true, boundsEqual = true;
            var filters = new RigidQueryFilter?[] { null, RigidQueryFilter.Solid(), RigidQueryFilter.IncludingTriggers(2, 1), RigidQueryFilter.Excluding(world.Bodies[0].State.Definition.Id) };
            foreach (var body in world.Bodies)
            {
                var source = Body(9999, body.State.Position); var origin = body.State.Position - new PhysicsVector3(2 * S, 0, 0);
                foreach (var filter in filters)
                {
                    var overlap = world.Overlap(source, filter); overlapsEqual &= overlap.SequenceEqual(OverlapOracle(world, source, filter)); values.Add(overlap);
                    var ray = world.Raycast(origin, PhysicsVector3.UnitX, 4 * S, filter); raysEqual &= ray.SequenceEqual(RayOracle(world, origin, PhysicsVector3.UnitX, 4 * S, filter)); values.Add(ray);
                }
                if (QueryIndex?.GetValue(world) is { } query)
                {
                    var box = QueryBounds(source); var expectedIds = world.Bodies.Where(b => Closed(box, QueryBounds(b))).Select(b => b.State.Definition.Id).Order().ToArray();
                    rootsEqual &= ((uint[])Invoke(query, "Query", box)!).SequenceEqual(expectedIds);
                    boundsEqual &= (PhysicsAabb)Invoke(query, "BoundsFor", body.State.Definition.Id)! == QueryBounds(body);
                }
            }
            Check(overlapsEqual, name + "-all-exact-leaf-overlap-hits"); Check(raysEqual, name + "-all-exact-leaf-ray-hits");
            if (QueryIndex is not null) { Check(rootsEqual, name + "-all-exact-root-queries"); Check(boundsEqual, name + "-all-query-exact-bounds"); }
            foreach (var mesh in world.Meshes)
            {
                var origin = mesh.Position + new PhysicsVector3(0, S, 0); var axis = -PhysicsVector3.UnitY;
                var ray = world.Raycast(origin, axis, 2 * S); Check(ray.SequenceEqual(RayOracle(world, origin, axis, 2 * S, null)), name + "-all-triangle-front-ray"); values.Add(ray);
                var overlap = world.Overlap(Body(9999, mesh.Position)); Check(overlap.SequenceEqual(OverlapOracle(world, Body(9999, mesh.Position), null)), name + "-all-triangle-two-sided-overlap"); values.Add(overlap);
            }
            return ValueHash(values);
        }

        foreach (long gap in new long[] { 0, 1, 64, 128, 129 })
        {
            var world = new RigidDynamicsWorld([Body(1, default), Body(2, new(S / 4 + gap, 0, 0), true)]); var pairs = AllPairs(world.Bodies);
            Check(pairs.Length == (gap <= 128 ? 1 : 0), "skin-gap" + gap + "-candidate-boundary"); Observe(world, "skin-gap" + gap, false);
            Check(RigidCollision.Between(world.Bodies[0].State, world.Bodies[1].State).Length == (gap <= 64 ? 1 : 0), "skin-gap" + gap + "-narrow-boundary");
            var touching = world.Overlap(Body(9999, default), RigidQueryFilter.Excluding(1)); Check(touching.Length == (gap == 0 ? 1 : 0), "skin-gap" + gap + "-exact-overlap-boundary");
            hashes.Add("skin-gap" + gap, Queries(world, "skin-gap" + gap));
        }
        var rotated = new RigidDynamicsWorld([Body(1, default, true, geometry: RigidGeometry.Capsule(S / 8, S), orientation: new PhysicsQuaternion(0, 0, 3_037_000_500, 3_037_000_500)), Body(2, new(S + S / 4, 0, 0))]);
        Observe(rotated, "rotated-capsule", false); hashes.Add("rotated-capsule-query", Queries(rotated, "rotated-capsule"));

        var mixed = MixedFixture(); var resumed = RigidDynamicsWorld.Load(mixed.Save()); var trace = new List<string>();
        Check(mixed.Save().AsSpan().SequenceEqual(resumed.Save()), "mixed-initial-canonical-fullsave");
        for (int tick = 0; tick < 6; tick++)
        {
            void Input(RigidDynamicsWorld world) { var body = world.Bodies.Single(b => b.State.Definition.Id == 7); world.SetKinematicTargets([new(7, body.State.Position + new PhysicsVector3(S / 64, 0, 0), body.State.Orientation)]); }
            Input(mixed); Input(resumed); var a = mixed.Step(); var b = resumed.Step();
            Check(mixed.Save().AsSpan().SequenceEqual(resumed.Save()) && ComparisonRunner.Events(a).AsSpan().SequenceEqual(ComparisonRunner.Events(b)), "mixed-midpoint-resume-tick" + tick);
            Observe(mixed, "mixed-tick" + tick); var queryHash = Queries(mixed, "mixed-tick" + tick);
            Check(mixed.TriggerPairs.Contains(new(5, 6)), "mixed-static-static-trigger-tick" + tick);
            trace.Add(Hash(mixed.Save())); trace.Add(Hash(ComparisonRunner.Events(a))); trace.Add(queryHash);
            if (tick == 2) resumed = RigidDynamicsWorld.Load(mixed.Save());
        }
        hashes.Add("mixed-six-tick-save-event-query", ValueHash(trace));

        var parent = new RigidDynamicsWorld([Body(1, default, velocity: new(S, 0, 0)), Body(2, new(4 * S, 0, 0), true)]);
        var parentQuery = Queries(parent, "fork-parent-before"); byte[] parentSave = parent.Save(); var left = parent.Fork(); var right = parent.Fork();
        left.Step([new(1, new(S, 0, 0), default)]); right.Step(impulses: [new(1, new(-S, 0, 0), default)]);
        Check(parent.Save().AsSpan().SequenceEqual(parentSave) && Queries(parent, "fork-parent-held") == parentQuery, "fork-child-refit-parent-query-held");
        string leftQuery = Queries(left, "fork-left"), rightQuery = Queries(right, "fork-right"); var leftSave = left.Save(); var rightSave = right.Save(); parent.Step();
        Check(left.Save().AsSpan().SequenceEqual(leftSave) && right.Save().AsSpan().SequenceEqual(rightSave)
            && Queries(left, "fork-left-held") == leftQuery && Queries(right, "fork-right-held") == rightQuery, "fork-parent-refit-children-query-held");
        SaveHash("fork-parent", parent); SaveHash("fork-left", left); SaveHash("fork-right", right);

        var lateWorld = new RigidDynamicsWorld([Body(1, default, velocity: new(S, 0, 0)), Body(2, default, true, geometry: RigidGeometry.Sphere(S / 4))],
            collision: new RigidCollisionConfiguration([new(2, 2, 1, true)]));
        var late = Session(lateWorld, [new("late", reads: [EcsPhysicsSession.PoseComponentId], usesRandom: true), new("drain")]);
        EcsSystemInvocation[] Good() => [new("late", c => _ = c.NextRandomUInt32()), new("drain", _ => { })]; late.Step(systems: Good());
        var latePhysics = Owned(late); byte[] lateBytes = late.Save(); string lateQueries = Queries(latePhysics, "late-before"); int drains = 0; bool reached = false;
        var boundary = latePhysics.Bodies[0].State.Position - new PhysicsVector3(S / 8, 0, 0);
        var boundaryBefore = latePhysics.Raycast(boundary, PhysicsVector3.UnitX, 0, new RigidQueryFilter(1, 1));
        Check(boundaryBefore.Length == 1 && boundaryBefore[0].TargetId == 1, "late-before-zero-length-boundary-ray");
        using (var jobs = new JobScheduler(4))
        {
            var error = Failure(() => late.StepJobs(jobs, systems: [new("late", c => { reached = c.Tick == 2; c.NextRandomUInt32(); throw new InvalidOperationException("spatial-late-after-refit"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
            Check(error.Length != 0 && reached && Volatile.Read(ref drains) == 1, "late-refit-failure-drains-wave");
            Check(late.Save().AsSpan().SequenceEqual(lateBytes) && Queries(Owned(late), "late-held") == lateQueries, "late-refit-failedstep-fullsave-and-query-held");
            Check(Owned(late).Raycast(boundary, PhysicsVector3.UnitX, 0, new RigidQueryFilter(1, 1)).SequenceEqual(boundaryBefore), "late-after-failure-zero-length-boundary-ray-held");
            var retry = MutableRigidSession.Load(lateBytes); var a = retry.Step(systems: Good()); var b = late.StepJobs(jobs, systems: Good());
            Check(late.Save().AsSpan().SequenceEqual(retry.Save()) && MutableScaleRunner.SpatialEvents(a) == MutableScaleRunner.SpatialEvents(b), "late-refit-retry-fullsave-events-serial-jobs4");
        }
        hashes.Add("late-refit-retry", Hash(late.Save())); hashes.Add("late-refit-query", Queries(Owned(late), "late-retry"));

        var topology = Session(new([Body(1, default), Body(2, new(4 * S, 0, 0))])); topology.Step(); var oldQuery = Queries(Owned(topology), "topology-before");
        Check(topology.TryGetHandle(Entity(2), out var oldHandle), "topology-old-handle"); topology.QueueDestroy(oldHandle); topology.Step();
        topology.QueueCreateBody(new(Entity(2), "recreated"), new(Body(2, new(8 * S, 0, 0)))); var topologyResult = topology.Step();
        Check(topology.TryGetHandle(Entity(2), out var newHandle) && newHandle.Index == oldHandle.Index && newHandle.Generation != oldHandle.Generation, "topology-reuse-full-generation");
        Check(!Owned(topology).Overlap(Body(9999, new(4 * S, 0, 0))).Any(h => h.TargetId == 2) && Owned(topology).Overlap(Body(9999, new(8 * S, 0, 0))).Any(h => h.TargetId == 2), "topology-reused-id-proxy-old-position-removed");
        hashes.Add("topology-reuse", Hash(topology.Save())); hashes.Add("topology-reuse-events", MutableScaleRunner.SpatialEvents(topologyResult)); hashes.Add("topology-reuse-query", Queries(Owned(topology), "topology-after"));
        _ = oldQuery;

        foreach (string scene in Scenes)
        {
            var source = PerformanceFixture(scene); Sources.Add(scene, source); var world = Owned(source);
            Check(ContactWorld(world.Bodies).CandidatePairs.SequenceEqual(AllPairs(world.Bodies)), scene + "-samex255-candidate-oracle");
            _ = ContactsMethod.Invoke(world, [world.Bodies]);
            int exclusions = (int)Read(typeof(RigidDynamicsWorld).GetField("_physicalExcluded", Members)!.GetValue(world)!, "Count");
            var proof = new Dictionary<string, object> { ["bodyCount"] = 255, ["allUnorderedBodyPairs"] = 32385, ["physicalExclusionCount"] = exclusions };
            if (PhysicalIndex?.GetValue(world) is { } index)
            {
                var pairs = (CollisionPair[])Invoke(index, "Pairs", null, false)!; Check(pairs.SequenceEqual(AllPairs(world.Bodies)), scene + "-index-allunordered-equal");
                var stats = Read(index, "Statistics"); foreach (var name in new[] { "ChangedLeaves", "RebuiltTrees", "BranchTests", "LeafTests", "PairCount" }) proof.Add(name, Read(stats, name));
                if (scene != "floor255") Check(Convert.ToInt64(Read(stats, "LeafTests")) < 32385 && Convert.ToInt64(Read(stats, "BranchTests")) < 32385, scene + "-index-prunes-branch-and-leaf-tests");
                if (scene == "FilterSparse255") Check(exclusions == 0, "filter-many-zero-mask-no-allpair-exclusions");
            }
            proofs.Add((scene, proof)); var companion = MutableRigidSession.Load(source.Save()); var saves = new string[6]; var events = new string[6];
            for (int i = 0; i < 6; i++) { var result = companion.Step(); saves[i] = Hash(companion.Save()); events[i] = MutableScaleRunner.SpatialEvents(result); }
            Expected.Add(scene, (saves, events)); hashes.Add(scene + "-six-tick-saves", ValueHash(saves)); hashes.Add(scene + "-six-tick-events", ValueHash(events));
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteBoolean("spatialIndexAvailable", PhysicalIndex is not null && QueryIndex is not null);
            w.WriteStartObject("semanticHashes"); foreach (var hash in hashes) w.WriteString(hash.Key, hash.Value); w.WriteEndObject();
            w.WriteStartArray("checks"); foreach (var check in checks) w.WriteStringValue(check); w.WriteEndArray();
            w.WriteStartArray("proofs"); foreach (var proof in proofs)
            {
                w.WriteStartObject(); w.WriteString("name", proof.Name); w.WriteStartObject("data");
                foreach (var item in (Dictionary<string, object>)proof.Data) w.WriteNumber(item.Key, Convert.ToInt64(item.Value));
                w.WriteEndObject(); w.WriteEndObject();
            } w.WriteEndArray();
            w.WriteString("oracleScope", "Every unordered Body pair is enumerated; expected Physics uses unchanged public numeric Bounds and narrowphase, expected Query/Trigger directly enumerate exact rational leaves and all Mesh triangles. No Body index, tree, fat AABB, index witness, Pairs, or Query enters the expected side. Public Mesh contact helpers retain the pre-existing triangle BVH. QueryCast and CCD retain production legacy paths and are not accelerated or timed here."); w.WriteEndObject();
        });
    }

    public static string Measure(string scene)
    {
        Require(Sources.ContainsKey(scene), "spatial-measure-initialized-scene"); var session = MutableRigidSession.Load(Sources[scene].Save()); var expected = Expected[scene];
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); var samples = new List<(long Tick, double Ms, long Bytes, int G0, int G1, int G2)>();
        for (int i = 0; i < 6; i++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long start = Stopwatch.GetTimestamp(); var result = session.Step();
            double elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;
            Require(Hash(session.Save()) == expected.Saves[i] && MutableScaleRunner.SpatialEvents(result) == expected.Events[i], "spatial-measured-fullsave-events-tick");
            if (i >= 2) samples.Add((session.Tick, elapsed, bytes, d0, d1, d2));
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("scene", scene); w.WriteNumber("bodyCount", 255); w.WriteString("layer", "mutable-session"); w.WriteNumber("workers", 0); w.WriteStartArray("samples");
            foreach (var sample in samples) { w.WriteStartObject(); w.WriteNumber("tick", sample.Tick); w.WriteNumber("wallMilliseconds", sample.Ms); w.WriteNumber("coordinatorAllocatedBytes", sample.Bytes); w.WriteNumber("gen0", sample.G0); w.WriteNumber("gen1", sample.G1); w.WriteNumber("gen2", sample.G2); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject();
        });
    }
    public static void Close() { Sources.Clear(); Expected.Clear(); }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, Type Runner, Type Spatial, JsonElement Manifest, JsonElement Checks);
    private static JsonElement Call(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }
    public static int RunSpatial(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Set DOTNET_TieredCompilation=0.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        var closes = new List<Type>();
        try
        {
            Product Load(string name, string directory)
            {
                var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
                var runner = assembly.GetType(typeof(MutableScaleRunner).FullName!, true)!; var spatial = assembly.GetType(typeof(SpatialIndexChecks).FullName!, true)!; closes.Add(runner); closes.Add(spatial);
                return new(name, runner, spatial, Call(runner, "Initialize"), Call(spatial, "Run"));
            }
            var before = Load("before64bcf1b", beforeDirectory); var after = Load("after-spatial", afterDirectory);
            Require(before.Manifest.GetRawText() == after.Manifest.GetRawText(), "stage3-existing-six-fixture-fullsave-events-manifest");
            Require(before.Checks.GetProperty("semanticHashes").GetRawText() == after.Checks.GetProperty("semanticHashes").GetRawText(), "stage3-all-focused-save-event-query-semantics");
            Require(after.Checks.GetProperty("spatialIndexAvailable").GetBoolean(), "stage3-physical-and-query-indices-present");
            var blocks = new List<(string Product, int Pair, int Order, JsonElement Result)>();
            foreach (var product in new[] { before, after }) foreach (string scene in Scenes) _ = Call(product.Spatial, "Measure", scene);
            foreach (string scene in Scenes) for (int pair = 0; pair < 2; pair++)
            { Product[] order = pair == 0 ? [before, after] : [after, before]; for (int i = 0; i < order.Length; i++) blocks.Add((order[i].Name, pair, i, Call(order[i].Spatial, "Measure", scene))); }
            Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
            {
                w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-spatial"); w.WriteString("baseline", "64bcf1b"); w.WritePropertyName("beforeManifest"); before.Manifest.WriteTo(w);
                w.WritePropertyName("beforeSpatialChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterSpatialChecks"); after.Checks.WriteTo(w); w.WriteStartArray("blocks");
                foreach (var block in blocks) { w.WriteStartObject(); w.WriteString("product", block.Product); w.WriteNumber("pair", block.Pair); w.WriteNumber("order", block.Order); w.WritePropertyName("result"); block.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
                w.WriteString("scope", "Only three255-Body full Mutable Session serial cells, AB/BA two pairs, warm2/measured4 each. Existing six-fixture initialization retains Raw/Session, Jobs4 and Tick3 resume without repeating earlier timed suites. Complete Save/events observed outside timing/allocation intervals can influence later GC. Filter construction is outside ordinary Step timing; sparse-exclusion counts prove representation, not constructor timing. Allocation covers coordinator Step, excludes workers, observers and retained peak. No1000/4000 or p95/p99/64Hz certification. Cast/CCD remain legacy."); w.WriteEndObject();
            }), new UTF8Encoding(false)); return 0;
        }
        finally { foreach (var type in closes) type.GetMethod("Close")!.Invoke(null, null); }
    }
}

public static partial class MutableScaleRunner
{
    internal static string SpatialEvents(MutableRigidStepResult result) => EventHash(result);
    public static int RunSpatial(string beforeDirectory, string afterDirectory, string outputDirectory) => SpatialIndexChecks.RunSpatial(beforeDirectory, afterDirectory, outputDirectory);
}
