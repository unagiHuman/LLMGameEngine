using System.Numerics;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Simulation;

// Standalone consumer of engine DLLs: no engine ProjectReference, sample inheritance, or private API.
string output = Path.GetFullPath(args.Single());
if (Directory.Exists(output) || File.Exists(output)) throw new Exception("OUTPUT_EXISTS");
Directory.CreateDirectory(output);
var template = new SceneGraph();
template.Create("body", Matrix4x4.Identity, components: [new SceneComponent("game.health", 1, "{\"hp\":100}")]);
template.Create("arm", Matrix4x4.CreateScale(.25f, .8f, .25f) * Matrix4x4.CreateTranslation(.7f, .6f, 0), "body");
var prefab = ScenePrefabAsset.FromJson(ScenePrefabAsset.Capture(template, "body").ToJson());
var level = new SceneGraph();
var first = prefab.Instantiate(level, "first", Matrix4x4.CreateTranslation(-1.5f, 1, 0));
var second = prefab.Instantiate(level, "second", Matrix4x4.CreateTranslation(1.5f, 1, 0));
level.SetLocalTransform(first.NodeIds["body"], Matrix4x4.CreateRotationY(.4f) * Matrix4x4.CreateTranslation(-1.5f, 1, 0));
File.WriteAllText(Path.Combine(output, "hierarchy.json"), level.ToJson());

// Reuse the existing schema-driven ECS. ID allocation and render-to-simulation binding remain explicit.
var health = ComponentId.Parse("30000000-0000-4000-8000-000000000020");
var hp = FieldId.Parse("40000000-0000-4000-8000-000000000020");
var world = new EcsWorld([new(health, "health", 1, [new(hp, "hp", EcsValueKind.Int64, EcsValue.FromInt64(100), 0, 100)])]);
var templateId = EntityId.Parse("10000000-0000-4000-8000-000000000020");
var ecsPrefab = world.DefinePrefab([new(templateId, "actor", [new(health, [new(hp, EcsValue.FromInt64(100))])])]);
foreach (string identity in new[] { "10000000-0000-4000-8000-000000000021", "10000000-0000-4000-8000-000000000022" })
    world.InstantiatePrefab(ecsPrefab, new Dictionary<EntityId, EntityId> { [templateId] = EntityId.Parse(identity) });
File.WriteAllBytes(Path.Combine(output, "ecs-prefab.bin"), ecsPrefab.Save());
byte[] savedWorld = world.Save();
File.WriteAllBytes(Path.Combine(output, "world.bin"), savedWorld);
if (!EcsWorld.Load(savedWorld).Save().AsSpan().SequenceEqual(savedWorld)) throw new Exception("SAVE_MISMATCH");

// The existing renderer consumes the World of each hierarchy node.
var render = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("cube"))
    .AddOpaqueMaterial("first", new(.15f, .65f, .8f, 1)).AddOpaqueMaterial("second", new(.8f, .35f, .12f, 1))
    .AddCamera("main", ForwardCamera.Game);
uint objectId = 1;
foreach (var node in level.Nodes)
    render.AddInstance(node.Id, "cube", node.Id.StartsWith("first/", StringComparison.Ordinal) ? "first" : "second", node.WorldTransform, objectId++);
string state = Convert.ToHexStringLower(savedWorld), hash = GameFormat.Hash(state);
var frame = render.BuildFrame(new("scene-prefab-starter", GameFormat.Hash("ScenePrefabStarter-v1"), state, hash, GameFormat.Hash(prefab.ToJson()), 0, 1, 1), "main");
var document = RenderSceneDocument.FromScene(frame.ToForwardFrameInput().Scene);
File.WriteAllText(Path.Combine(output, "render-scene.json"), document.CanonicalJson);
Console.WriteLine($"Created {level.Count} hierarchy nodes, {world.Count} ECS actors, {frame.InstanceCount} render instances.");
Console.WriteLine("Hierarchy, prefab, ECS save/resume and render document completed through public DLL APIs. GPU display was not executed.");
Console.WriteLine(output);
