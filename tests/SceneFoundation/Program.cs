using System.Numerics;
using Engine.Gameplay;
using Engine.Rendering;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    checks++; Console.WriteLine("PASS: " + name);
}
void Near(Vector3 actual, Vector3 expected, string name) => Check(Vector3.Distance(actual, expected) < .0001f, name);
void Reject(Action action, string code, SceneGraph? graph = null)
{
    string? before = graph?.ToJson(); long revision = graph?.Revision ?? 0;
    try { action(); throw new Exception("Expected " + code); }
    catch (GameException error) when (error.Code == code) { Check(true, code); }
    if (graph is not null) Check(graph.ToJson() == before && graph.Revision == revision, code + " preserves state/revision");
}
Vector3 Origin(SceneGraph graph, string id) => Vector3.Transform(Vector3.Zero, graph.Get(id).WorldTransform);

var graph = new SceneGraph();
graph.AddNodes([
    new("hand", "arm", Matrix4x4.CreateTranslation(0, 1, 0)),
    new("robot", null, SceneTransform.Trs(new(10, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new(2, 3, 4))),
    new("arm", "robot", Matrix4x4.CreateTranslation(1, 0, 0))]);
Near(Origin(graph, "arm"), new(10, 2, 0), "parent rotation and nonuniform scale");
Near(Origin(graph, "hand"), new(7, 2, 0), "grandchild composition, child declared first");
var originalHand = graph.Get("hand");
graph.SetLocalTransform("robot", Matrix4x4.CreateTranslation(2, 0, 0));
Near(Origin(graph, "hand"), new(3, 1, 0), "ancestor change updates descendants");
Near(Vector3.Transform(Vector3.Zero, originalHand.WorldTransform), new(7, 2, 0), "owned observation survives edits");
Reject(() => graph.Attach("robot", "hand", false), "SCENE_HIERARCHY_CYCLE", graph);
Reject(() => graph.Attach("arm", "arm", false), "SCENE_HIERARCHY_CYCLE", graph);
graph.Create("other", SceneTransform.Trs(new(-4, 1, 2), Quaternion.CreateFromAxisAngle(Vector3.UnitY, .4f), new(2, 3, 4)));
Vector3 beforeMove = Origin(graph, "hand");
graph.Attach("arm", "other"); Near(Origin(graph, "hand"), beforeMove, "attach preserves world under rotated nonuniform scale");
graph.Detach("arm"); Near(Origin(graph, "hand"), beforeMove, "detach preserves world");
graph.Attach("arm", "robot", false); Near(Origin(graph, "hand"), beforeMove + new Vector3(2, 0, 0), "attach preserves local when requested");
graph.SetWorldTransform("hand", Matrix4x4.CreateTranslation(5, 6, 7));
Near(Origin(graph, "hand"), new(5, 6, 7), "set world derives local");
graph.Create("zero", Matrix4x4.CreateScale(0));
Reject(() => graph.Attach("hand", "zero"), "SCENE_PARENT_SINGULAR", graph);
Reject(() => graph.SetLocalTransform("robot", Matrix4x4.CreateTranslation(float.NaN, 0, 0)), "SCENE_TRANSFORM_NONFINITE", graph);
Reject(() => graph.AddNodes([new("new", null, Matrix4x4.Identity), new("bad", "missing", Matrix4x4.Identity)]), "SCENE_NODE_MISSING", graph);
Reject(() => graph.AddNodes(Reentrant()), "SCENE_REENTRANT_MUTATION", graph);
IEnumerable<SceneNodeDefinition> Reentrant()
{
    graph.Create("reenter", Matrix4x4.Identity); yield return new("new", null, Matrix4x4.Identity);
}

// Preserve every basis vector, including shear introduced by rotated nonuniform parents.
var shear = new SceneGraph();
shear.Create("parent", SceneTransform.Trs(new(2.3f, -1.4f, .3f), Quaternion.CreateFromYawPitchRoll(.23f, -.37f, .79f), new(.73f, 1.43f, 2.17f)));
shear.Create("child", SceneTransform.Trs(new(.7f, .8f, -.2f), Quaternion.CreateFromYawPitchRoll(-.41f, .31f, .16f), new(1.1f, .7f, .5f)));
Matrix4x4 originalBasis = shear.Get("child").WorldTransform;
shear.Attach("child", "parent");
foreach (var point in new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
    Near(Vector3.Transform(point, shear.Get("child").WorldTransform), Vector3.Transform(point, originalBasis), "affine keep-world basis " + point);
shear.Detach("child");
Near(Vector3.Transform(Vector3.One, shear.Get("child").WorldTransform), Vector3.Transform(Vector3.One, originalBasis), "shear keep-world detach");

graph.SetComponent("robot", new("game.health", 1, "{\"maximum\":100,\"current\":75}"));
graph.SetComponent("robot", new("game.link", 1, "{}", new Dictionary<string, string> { ["hand"] = "hand" }));
Reject(() => graph.RemoveSubtree("arm"), "SCENE_REFERENCE_UNRESOLVED", graph);
string canonical = graph.ToJson();
Check(SceneGraph.FromJson(canonical).ToJson() == canonical, "hierarchy/components/matrices canonical roundtrip");
Reject(() => SceneGraph.FromJson(canonical.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1")), "JSON_DUPLICATE_PROPERTY");
Reject(() => SceneGraph.FromJson(canonical.Replace("\"schemaVersion\":1", "\"schemaVersion\":2")), "SCENE_JSON_SCHEMA");
Reject(() => SceneGraph.FromJson(canonical.Replace("\"format\":\"scene-graph-v1\"", "\"extra\":true,\"format\":\"scene-graph-v1\"")), "SCENE_JSON_SCHEMA");

var prefab = ScenePrefabAsset.Capture(graph, "robot");
string prefabJson = prefab.ToJson();
Check(ScenePrefabAsset.FromJson(prefabJson).ToJson() == prefabJson, "prefab canonical roundtrip");
var destination = new SceneGraph(); destination.Create("level", Matrix4x4.CreateTranslation(0, 0, 10));
var a = prefab.Instantiate(destination, "a", Matrix4x4.CreateTranslation(20, 0, 0), "level");
var b = prefab.Instantiate(destination, "b", Matrix4x4.CreateTranslation(-20, 0, 0), "level");
Check(a.NodeIds["hand"] == "a/hand" && b.NodeIds["hand"] == "b/hand", "instance identity remapping");
Check(destination.Get(a.RootId).Component("game.link").References["hand"] == "a/hand", "component references remap within instance");
Near(Origin(destination, "a/hand"), new(25, 6, 17), "prefab root placement and destination parent");
Vector3 untouchedB = Origin(destination, "b/hand");
destination.SetLocalTransform("a/arm", Matrix4x4.CreateTranslation(42, 0, 0));
Near(Origin(destination, "b/hand"), untouchedB, "instance transforms independent");
Check(prefab.ToJson() == prefabJson, "instance edits preserve template");
Reject(() => prefab.Instantiate(destination, "a"), "SCENE_NODE_DUPLICATE", destination);
Reject(() => prefab.Instantiate(destination, new string('x', 128)), "SCENE_ID", destination);
graph.SetComponent("arm", new("game.owner", 1, "{}", new Dictionary<string, string> { ["owner"] = "robot" }));
Reject(() => ScenePrefabAsset.Capture(graph, "arm"), "PREFAB_EXTERNAL_REFERENCE");

// Existing public rendering API consumes hierarchy World; no renderer internals or special sample types.
var builder = new RenderSceneBuilder();
var mesh = new ForwardMesh("triangle", [new(new(-.1f, 0, 0), Vector3.UnitZ, Vector2.Zero),
    new(new(.1f, 0, 0), Vector3.UnitZ, Vector2.UnitX), new(new(0, .1f, 0), Vector3.UnitZ, Vector2.UnitY)],
    [0, 1, 2], new string('0', 64), "SceneFoundation.Tests");
builder.AddMesh(mesh);
builder.AddOpaqueMaterial("white", Vector4.One);
builder.AddCamera("view", ForwardCamera.Patch);
builder.AddInstance("arm", mesh.Id, "white", graph.Get("arm").WorldTransform, 1);
string hash = GameFormat.Hash("{}");
var frame = builder.BuildFrame(new("scene-foundation", hash, "{}", hash, hash, 0, 1, 1), "view");
Near(Vector3.Transform(Vector3.Zero, frame.ToForwardFrameInput().Scene.Instances[0].World), Origin(graph, "arm"), "public RenderSceneBuilder receives hierarchy World");

// Deep hierarchies are iterative; malformed/overflow candidates never replace accepted state.
var deep = new SceneGraph();
deep.AddNodes(Enumerable.Range(0, SceneGraph.MaximumNodes).Select(i => new SceneNodeDefinition("n" + i,
    i == 0 ? null : "n" + (i - 1), Matrix4x4.CreateTranslation(1, 0, 0))));
Near(Origin(deep, "n4095"), new(4096, 0, 0), "4096-node chain without recursive traversal");
Reject(() => deep.Create("overflow", Matrix4x4.Identity), "SCENE_NODE_CAPACITY", deep);
checks += EcsPrefabChecks.Run();
Console.WriteLine($"Scene foundation: {checks} checks passed (CPU, Windows CoreCLR; GPU/SDK/other targets not run).");
