using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation;

string output = Path.GetFullPath(args[0]); Directory.CreateDirectory(output); int checks = 0;
void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
void Reject(Action action, string code)
{
    try { action(); throw new Exception("Expected " + code); }
    catch (AssetImportException e) when (e.Code == code) { Check(true, code); }
    catch (EcsException e) when (e.Code == code) { Check(true, code); }
}
Fix64 F(string value) => Fix64.Parse(value);
PhysicsVector3 P(long x, long y, long z) => new(x * Fix64.Scale, y * Fix64.Scale, z * Fix64.Scale);
float Float(long raw) => (float)(raw / (double)Fix64.Scale);
EntityId E(int n) => EntityId.Parse("00000000-0000-0000-0000-" + n.ToString("D12"));
var box = PrimitiveFactory.Box("box", F("1"), F("1"), F("1"));
var sphere = PrimitiveFactory.Sphere("sphere", F("0.5"));
long SphereCounter(string name) => (long)typeof(PrimitiveFactory).GetField(name,
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
long hits = SphereCounter("sphereCacheHits"), misses = SphereCounter("sphereCacheMisses");
var cachedSphere = PrimitiveFactory.Sphere("sphere", F("0.5"));
Check(SphereCounter("sphereCacheHits") == hits + 1 && !ReferenceEquals(sphere,cachedSphere)
    && sphere.GeometrySha256 == cachedSphere.GeometrySha256, "sphere exact input cache hit returns independent asset");
var changedMesh = cachedSphere.Mesh; changedMesh.Vertices[0].Position = new(123); changedMesh.Indices[0] = uint.MaxValue;
Check(sphere.Mesh.Vertices[0].Position.X != 123 && PrimitiveFactory.Sphere("sphere", F("0.5")).Mesh.Indices[0] != uint.MaxValue,
    "sphere cache never exposes owned vertex or index storage");
var differentRadius = PrimitiveFactory.Sphere("sphere", F("0.6"));
var differentSegments = PrimitiveFactory.Sphere("sphere", F("0.5"), 16, 16);
var differentId = PrimitiveFactory.Sphere("sphere-other", F("0.5"));
Check(SphereCounter("sphereCacheMisses") >= misses + 3 && differentRadius.GeometrySha256 != sphere.GeometrySha256
    && differentSegments.GeometrySha256 != sphere.GeometrySha256 && differentId.Id == "sphere-other",
    "changed sphere dimensions, tessellation or identity take original construction");
Reject(() => PrimitiveFactory.Sphere("sphere", F("0")), "PRIMITIVE_DIMENSION");
Reject(() => PrimitiveFactory.Sphere("sphere", F("0.5"), 2, 16), "PRIMITIVE_TESSELLATION");
Reject(() => PrimitiveFactory.Sphere(" ", F("0.5")), "PRIMITIVE_ID");
var capsule = PrimitiveFactory.Capsule("capsule", F("0.5"), F("2"));
var plane = PrimitiveFactory.Plane("plane", F("8"), F("6"));
var sphereCapsule = PrimitiveFactory.Capsule("zero-segment", F("0.5"), F("1"));
var extrudeWithHole = PrimitiveFactory.Extrude("hole",
    [new(-1,-1), new(1,-1), new(1,1), new(-1,1)],
    [[new(-.4f,-.4f), new(.4f,-.4f), new(.4f,.4f), new(-.4f,.4f)]]);
var moreShapes = new[]
{
    PrimitiveFactory.Cylinder("frustum", .42f, .72f, 2, 16, 2, thetaStart: .2f, thetaLength: 5.13f),
    PrimitiveFactory.Cone("cone", radialSegments: 16, heightSegments: 4),
    PrimitiveFactory.Torus("torus", arc: 5.5f),
    PrimitiveFactory.Circle("disk", thetaLength: 4.5f),
    PrimitiveFactory.Ring("annulus", phiSegments: 2),
    PrimitiveFactory.Lathe("lathe"),
    PrimitiveFactory.Extrude("beveled"), extrudeWithHole,
    PrimitiveFactory.Tube("tube", radius: .12f),
    PrimitiveFactory.Tube("closedTube", t => new(MathF.Cos(t * MathF.Tau), MathF.Sin(t * MathF.Tau), 0), radius: .1f, closed: true),
    PrimitiveFactory.Capsule("visualCapsule"),
    PrimitiveFactory.Icosahedron("ico", detail: 3),
    PrimitiveFactory.Octahedron("oct"), PrimitiveFactory.Dodecahedron("dod"), PrimitiveFactory.Tetrahedron("tet")
};
foreach (var shape in moreShapes)
{
    var mesh = shape.Mesh;
    bool outward = true, hasArea = false;
    for (int i = 0; i < mesh.Indices.Length; i += 3)
    {
        var a = mesh.Vertices[mesh.Indices[i]];
        var b = mesh.Vertices[mesh.Indices[i + 1]];
        var c = mesh.Vertices[mesh.Indices[i + 2]];
        Vector3 cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
        if (cross.LengthSquared() < 1e-14f) continue; // coincident pole vertices in Three.js topology
        outward &= Vector3.Dot(cross, a.Normal + b.Normal + c.Normal) > 0;
        hasArea = true;
    }
    Check(outward && hasArea && mesh.Vertices.All(v => MathF.Abs(v.Normal.LengthSquared() - 1) < 1e-5f),
        shape.Id + " outward triangles and unit normals");
}
float capArea = 0;
var holed = extrudeWithHole.Mesh;
for (int i = 0; i < holed.Indices.Length; i += 3)
{
    var a = holed.Vertices[holed.Indices[i]];
    var b = holed.Vertices[holed.Indices[i + 1]];
    var c = holed.Vertices[holed.Indices[i + 2]];
    if (a.Position.Z == -.2f && b.Position.Z == -.2f && c.Position.Z == -.2f)
        capArea += Vector3.Cross(b.Position - a.Position, c.Position - a.Position).Length() * .5f;
}
Check(MathF.Abs(capArea - (4 - .64f)) < 1e-5f, "extrusion cap area excludes the hole");
Reject(() => PrimitiveFactory.Extrude("cross", [new(0,0), new(2,1), new(0,2), new(1,0)]), "PRIMITIVE_CONTOUR");
Reject(() => PrimitiveFactory.Cylinder("tooLarge", radialSegments: int.MaxValue, heightSegments: int.MaxValue), "PRIMITIVE_TESSELLATION");
Reject(() => PrimitiveFactory.Icosahedron("tooLarge", detail: int.MaxValue), "PRIMITIVE_TESSELLATION");
foreach (var primitive in new[] { box, sphere, capsule, plane, sphereCapsule })
{
    var mesh = primitive.Mesh; bool topology = true, normals = true;
    for (int i = 0; i < mesh.Indices.Length; i += 3)
    {
        var a = mesh.Vertices[mesh.Indices[i]]; var b = mesh.Vertices[mesh.Indices[i + 1]]; var c = mesh.Vertices[mesh.Indices[i + 2]];
        topology &= Vector3.Dot(Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal + b.Normal + c.Normal) > 1e-9f;
    }
    foreach (var v in mesh.Vertices) normals &= MathF.Abs(v.Normal.LengthSquared() - 1) < 1e-5f && v.Uv.X is >= 0 and <= 1 && v.Uv.Y is >= 0 and <= 1;
    Check(topology && normals, primitive.Id + " nondegenerate outward triangles, unit normals and bounded UV");
    mesh.Vertices[0].Position = new(100); mesh.Indices[0] = uint.MaxValue;
    Check(primitive.Mesh.Vertices[0].Position.X != 100 && primitive.Mesh.Indices[0] != uint.MaxValue, primitive.Id + " owns geometry");
}
Check(box.Dimensions == new PrimitiveDimensions(F("0.5").Raw, F("0.5").Raw, F("0.5").Raw), "exact fixed box half extents");
Check(capsule.Dimensions == new PrimitiveDimensions(F("0.5").Raw, F("0.5").Raw, 0), "capsule total height becomes half straight segment");
Check(sphereCapsule.Dimensions.YRaw == 0 && sphereCapsule.IndexCount == sphere.IndexCount, "zero-segment capsule becomes sphere without degenerate equator");
Check(PrimitiveFactory.Box("same", F("1"), F("1"), F("1")).GeometrySha256 == box.GeometrySha256, "content hash independent of asset name");
Check(PrimitiveFactory.Box("odd", Fix64.FromRaw(5), F("1"), F("1")).Dimensions.XRaw == 2, "odd raw dimension uses nearest even half");
foreach (var primitive in new[] { sphere, capsule, sphereCapsule })
{
    var mesh = primitive.Mesh; bool seam = true, surface = true; int stride = 33;
    for (int row = 0; row < mesh.Vertices.Length / stride; row++)
    {
        var a = mesh.Vertices[row * stride]; var b = mesh.Vertices[row * stride + 32];
        seam &= a.Position == b.Position && a.Normal == b.Normal && a.Uv.X == 0 && b.Uv.X == 1;
    }
    foreach (var v in mesh.Vertices)
    {
        float dy = MathF.Max(0, MathF.Abs(v.Position.Y) - Float(primitive.Dimensions.YRaw));
        surface &= MathF.Abs(new Vector3(v.Position.X, dy, v.Position.Z).Length() - .5f) < 1e-6f;
    }
    Check(seam && surface, primitive.Id + " exact UV seam and analytic collider surface");
}
Reject(() => PrimitiveFactory.Sphere("bad", F("0")), "PRIMITIVE_DIMENSION");
Reject(() => PrimitiveFactory.Capsule("bad", F("1"), F("1")), "PRIMITIVE_CAPSULE_HEIGHT");
Reject(() => PrimitiveFactory.Capsule("bad", F("1"), F("2"), int.MaxValue, int.MaxValue), "PRIMITIVE_TESSELLATION");
Reject(() => PrimitiveFactory.Sphere("bad", F("1"), 2, 16), "PRIMITIVE_TESSELLATION");
Reject(() => PrimitiveFactory.Plane("bad", Fix64.FromRaw(1), F("1")), "PRIMITIVE_DIMENSION");
Reject(() => PrimitivePhysics.CreateBody(plane, 1, F("1"), default), "PRIMITIVE_PHYSICS_BODY");
var rotation = new PhysicsQuaternion(0, 0, F("0.7071067812").Raw, F("0.7071067812").Raw);
var transform = PhysicsPresentation.World(P(3, 4, 5), rotation);
Check(Vector3.Distance(Vector3.Transform(Vector3.UnitX, transform), new(3, 5, 5)) < 1e-5f, "fixed column rotation becomes row presentation without reversal");
var tilted = PrimitivePhysics.CreatePlane(plane, 9, P(1, 2, 3), rotation);
bool meshMatches = true;
var visual = plane.Mesh; var physical = tilted.Mesh.Triangles;
foreach (var p in physical.SelectMany(t => new[] { t.A, t.B, t.C }))
{
    Vector3 v = new(Float(p.XRaw), Float(p.YRaw), Float(p.ZRaw));
    meshMatches &= visual.Vertices.Any(a => Vector3.Distance(Vector3.TransformNormal(a.Position, PhysicsPresentation.World(default, rotation)), v) < 2e-5f);
}
Check(meshMatches && tilted.Mesh.Bounds.Max.YRaw - tilted.Mesh.Bounds.Min.YRaw == F("8").Raw, "finite rotated plane collider matches visible corners on mesh cook grid");

var componentId = ComponentId.Parse("20000000-0000-0000-0000-000000000001");
var hp = FieldId.Parse("30000000-0000-0000-0000-000000000001"); var target = FieldId.Parse("30000000-0000-0000-0000-000000000002");
var schema = new EcsComponentSchema(componentId, "game.state", 1, [new(hp, "hp", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 100),
    new(target, "target", EcsValueKind.EntityReference, EcsValue.FromEntity(null))]);
EcsComponent State(int health, EntityId? reference = null) => new(componentId, [new(hp, EcsValue.FromInt64(health)), new(target, EcsValue.FromEntity(reference))]);
var entityGraph = new EcsWorld([schema]);
EcsEntityDefinition[] cycle = [new(E(1), "one", [State(10, E(2))]), new(E(2), "two", [State(20, E(1))])];
Reject(() => entityGraph.CreateEntities(cycle), "ECS_REFERENCE_UNRESOLVED");
Check(entityGraph.Entities.Length == 0, "old prefix creation semantics and atomic rejection preserved");
Check(entityGraph.CreateEntityGraph(cycle).Length == 2 && entityGraph.Tick == 0, "complete entity graph accepts cyclic references without advancing clock");
byte[] graphBefore = entityGraph.Save();
Reject(() => entityGraph.CreateEntityGraph([new(E(3), "bad", [State(10, E(9))])]), "ECS_REFERENCE_UNRESOLVED");
Check(entityGraph.Save().AsSpan().SequenceEqual(graphBefore), "complete graph rejection preserves allocator, RNG and accepted entities");
ForwardMaterial Material(string id, Vector4 color) => new(id, color, 0, .45f, [255,255,255,255], new string('0', 64), "PrimitiveScene.Tests");
var definitions = new PrimitiveSceneObject[] {
    new(new(E(1), "box", [State(90, E(2))]), box, Material("red", new(1,.2f,.1f,1)), P(-2,3,0)),
    new(new(E(2), "sphere", [State(80, E(1))]), sphere, Material("blue", new(.1f,.4f,1,1)), P(0,3,0)),
    new(new(E(3), "capsule", [State(70, E(3))]), capsule, Material("green", new(.2f,1,.3f,1)), P(2,3,0)),
    new(new(E(4), "floor"), plane, Material("floor", new(.5f,.5f,.5f,1)), default, isStatic:true)
};
var scene = PrimitiveScene.Create(definitions, new(P(0,-10,0), FrictionRaw: F("0.5").Raw), [schema]);
Check(scene.Session.Tick == 0 && scene.Session.Get(E(1)).Name == "box" && scene.Session.GetComponent(E(1), componentId).Get(hp).Raw == 90,
    "one scene creates collider, gameplay components and authored name at tick zero");
Check(scene.Session.GetComponent(E(1), componentId).Get(target).Reference == E(2)
    && scene.Session.GetComponent(E(2), componentId).Get(target).Reference == E(1), "initial forward/cyclic component references resolve together");
Check(scene.Session.Physics.Meshes.Single().Mesh.Bounds.Max.XRaw == F("4").Raw, "displayed floor uses finite 8 metre collider");
byte[] originalPhysics = scene.Session.Physics.Save();
var extra = MutableRigidSession.CreateWithInitialEntities(scene.Session.Physics, scene.Session.PhysicsBindings,
    [new(E(5), "unbound", [State(15, E(1))]), new(E(1), "named", [State(20, E(5))])], [schema]);
Check(extra.Entities.Length == 5 && extra.GetComponent(E(1), componentId).Get(target).Reference == E(5), "initial unbound gameplay entity may reference bound entity and vice versa");
Reject(() => MutableRigidSession.CreateWithInitialEntities(scene.Session.Physics, scene.Session.PhysicsBindings,
    [new(E(1), "bad", [State(50, E(9))])], [schema]), "ECS_REFERENCE_UNRESOLVED");
Reject(() => MutableRigidSession.CreateWithInitialEntities(scene.Session.Physics, scene.Session.PhysicsBindings,
    [new(E(1), "a"), new(E(1), "b")], [schema]), "MUTABLE_INITIAL_ENTITY_DUPLICATE");
Reject(() => MutableRigidSession.CreateWithInitialEntities(scene.Session.Physics, scene.Session.PhysicsBindings,
    [new(E(1), "bad", [scene.Session.GetComponent(E(1), EcsPhysicsSession.PoseComponentId)])], [schema]), "MUTABLE_PROTECTED_COMPONENT");
Check(scene.Session.Physics.Save().AsSpan().SequenceEqual(originalPhysics), "failed initial construction preserves supplied physics");
Reject(() => extra.Restore(scene.Session.Save()), "MUTABLE_RESTORE_PROFILE");

var builder = new RenderSceneBuilder().AddCamera("view", ForwardCamera.Create(new(7,5,9), new(0,1,0), new(5,7,4), Vector3.Zero));
string hash = GameFormat.Hash("{}"); var identity = new ForwardBinding("primitive-scene", hash, "{}", hash, hash, 0, 1, 1);
ForwardScene Frame() => builder.BuildFrame(identity, "view", shadowEnabled:false).ToForwardFrameInput().Scene;
string Inspect() => string.Join('\n', builder.InspectAuthoring().Elements.Select(e => e.Kind + ":" + e.Id + ":" + e.Generation));
using var binding = scene.Bind(builder, "test");
Check(Frame().Instances.Length == 4, "single public binding registers all four primitive types");
long revision = builder.Revision; string accepted = Inspect();
Reject(() => scene.Bind(builder, "test"), "PRIMITIVE_BINDING_REJECTED");
Check(builder.Revision == revision && Inspect() == accepted, "failed registration preserves resources, instances and revision");
var beforeSync = scene.Session.Save(); binding.Synchronize();
Check(scene.Session.Save().AsSpan().SequenceEqual(beforeSync), "presentation never writes simulation state");
for (int i = 0; i < 400; i++) scene.Session.Step();
binding.Synchronize(); var landed = scene.Session.Physics.Bodies;
Check(landed.All(b => Math.Abs(Float(b.State.Position.YRaw) - (b.State.Definition.Id == 3 ? 1 : .5f)) < .03f), "box sphere capsule fall and settle on finite floor");
bool match = true;
foreach (var body in landed)
    match &= Frame().Instances.Single(i => i.ObjectId == body.State.Definition.Id).World == PhysicsPresentation.World(body.State.Position, body.State.Orientation);
Check(match, "live render transforms equal authoritative physical poses");
byte[] save = scene.Session.Save();
for (int i = 0; i < 12; i++) scene.Session.Step(); byte[] future = scene.Session.Save();
scene.Session.Restore(save); for (int i = 0; i < 12; i++) scene.Session.Step();
Check(scene.Session.Save().AsSpan().SequenceEqual(future), "existing full session snapshot replays exactly");
scene.Session.Restore(save); scene.Session.TryGetHandle(E(2), out var peer); scene.Session.QueueSet(peer, State(80));
scene.Session.TryGetHandle(E(1), out var doomed); scene.Session.QueueDestroy(doomed); scene.Session.Step(); binding.Synchronize();
Check(Frame().Instances.Length == 3, "destroyed entity loses its draw at next synchronization");
scene.Session.QueueCreateBody(new(E(1), "changed", [State(90)]),
    new(PrimitivePhysics.CreateBody(PrimitiveFactory.Sphere("changed", F("1")), 1, F("1"), P(-2,3,0))));
scene.Session.Step(); revision = builder.Revision; accepted = Inspect();
Reject(binding.Synchronize, "PRIMITIVE_BINDING_SHAPE_CHANGED");
Check(builder.Revision == revision && Inspect() == accepted, "changed collider cannot silently retain a mismatched visible shape");
scene.Session.Restore(save); binding.Synchronize();
Check(Frame().Instances.Length == 4, "restore resolves current UUID bindings and recreates draw");
File.WriteAllBytes(Path.Combine(output, "session.bin"), save);
File.WriteAllText(Path.Combine(output, "scene.json"), RenderSceneDocument.FromScene(Frame()).CanonicalJson);
binding.Dispose();
Check(builder.InspectAuthoring().Elements.Length == 1, "binding releases owned geometry material and instances, preserves caller camera");
var share = PrimitiveScene.Create([new(new(E(1), "first"), box, Material("first", Vector4.One), P(-1,3,0)),
    new(new(E(6), "other"), box, Material("other", Vector4.One), P(1,3,0))]);
var sharedBuilder = new RenderSceneBuilder(); using var sharedBinding = share.Bind(sharedBuilder, "shared");
Check(sharedBuilder.InspectAuthoring().Elements.Count(e => e.Kind.ToString() == "Geometry") == 1, "identical primitive geometry is shared across entities");
File.WriteAllText(Path.Combine(output, "checks.json"), "{\"status\":\"passed\",\"checks\":" + checks + ",\"ticks\":400,\"gpuExecuted\":false}");

void RenderReject(Action action,string code,string detail)
{
    try{action();throw new Exception("render acceptedScene invalid candidate");}
    catch(RenderContractException e)when(e.Code==code){Check(e.Message.Contains(detail)&&e.Message.Contains("objectId="),"scene diagnostic "+detail);}
}
var diagnostics=new RenderSceneBuilder().AddCamera("main",ForwardCamera.Patch);
diagnostics.AddMesh(ForwardGeometry.Quad("generic")).AddOpaqueMaterial("plain",Vector4.One)
    .AddInstance("existing","generic","plain",Matrix4x4.Identity,17,false);
RenderReject(()=>diagnostics.AddInstance("duplicate","generic","plain",Matrix4x4.Identity,17,false),"SCENE_BUILDER_OBJECT_ID","existingInstance=existing");
RenderReject(()=>diagnostics.AddInstance("zero","generic","plain",Matrix4x4.Identity,0,false),"SCENE_BUILDER_OBJECT_ID","reason=zero");
RenderReject(()=>diagnostics.SetTransform("existing",default),"INSTANCE_INVALID","non-invertible");
var nonfinite=Matrix4x4.Identity;nonfinite.M11=float.NaN;
RenderReject(()=>diagnostics.SetTransform("existing",nonfinite),"INSTANCE_INVALID","non-finite");
var renderBinding=new ForwardBinding("generic",new string('0',64),"state",GameFormat.Hash("state"),new string('0',64),0,1,1);
var acceptedScene=diagnostics.BuildFrame(renderBinding,"main",shadowEnabled:false).ToForwardFrameInput().Scene;
Check(acceptedScene.Instances[0].World==Matrix4x4.Identity&&acceptedScene.Instances.Length==1,"rejected edits preserve acceptedScene transform and topology");
var invalidScene=acceptedScene with{Instances=[acceptedScene.Instances[0] with{World=default}]};
RenderReject(()=>invalidScene.Validate(),"INSTANCE_INVALID","instance=existing");
RenderReject(()=>(acceptedScene with{Instances=[acceptedScene.Instances[0],acceptedScene.Instances[0]]}).Validate(),"INSTANCE_INVALID","duplicate objectId");
RenderReject(()=>(acceptedScene with{Instances=[acceptedScene.Instances[0] with{MeshIndex=9}]}).Validate(),"INSTANCE_INVALID","meshIndex=9");
Console.WriteLine($"Primitive scene: {checks} checks passed.");
