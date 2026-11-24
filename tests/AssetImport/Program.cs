using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;

string output = Path.GetFullPath(args[0]); Directory.CreateDirectory(output); int checks = 0;
void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
void Near(Vector3 actual, Vector3 expected, string name) => Check(Vector3.Distance(actual, expected) < 1e-5f, name);
void Reject(Action action, string code, RenderSceneBuilder? builder = null)
{
    string? before = builder is null ? null : Inspect(builder); long revision = builder?.Revision ?? 0;
    try { action(); throw new Exception("Expected " + code); }
    catch (AssetImportException error) when (error.Code == code) { Check(true, code); }
    if (builder is not null) Check(before == Inspect(builder) && revision == builder.Revision, code + " retains accepted renderer state");
}
string Inspect(RenderSceneBuilder builder) => string.Join('\n', builder.InspectAuthoring().Elements.Select(e => e.Kind + ":" + e.Id + ":" + e.Generation));
byte[] Resolve(string uri) => uri switch { "geometry.bin" => Fixtures.Geometry, "paint.png" => Fixtures.Png, _ => throw new Exception(uri) };
var png = ImageAssetCooker.Cook(Fixtures.Png);
Check(png.Width == 2 && png.Height == 2 && png.Rgba.AsSpan().SequenceEqual(Fixtures.Pixels), "PNG exact unassociated RGBA and top-left origin");
byte[] pixels = png.Rgba; pixels[0] = 0;
Check(png.Rgba[0] == 255 && png.ToTexture().MipCount == 2, "image ownership and existing linear-light mips");
Check(png.ToTexture(ignoreAlpha: true).Opaque && !png.ToTexture().Opaque, "opaque alpha policy is explicit");
Reject(() => ImageAssetCooker.Cook(new byte[8]), "IMAGE_FORMAT");
Reject(() => ImageAssetCooker.Cook(Fixtures.Png.AsSpan(0, 24)), "IMAGE_DECODE");
bool repeat = true;
for (int i = 0; i < 16; i++) repeat &= ImageAssetCooker.Cook(Fixtures.Png).PixelSha256 == png.PixelSha256;
Check(repeat, "repeated cook initializes/releases WIC ownership");
var jpeg = ImageAssetCooker.CookFile(Path.Combine(AppContext.BaseDirectory, "fixtures/solid.jpg"));
Check(jpeg.Width == 8 && jpeg.Height == 8 && Math.Abs(jpeg.Rgba[0] - 40) <= 3 && Math.Abs(jpeg.Rgba[1] - 120) <= 3 && Math.Abs(jpeg.Rgba[2] - 210) <= 3
    && jpeg.Rgba[3] == 255, "JPEG decode against independently authored RGB fixture");

JsonObject model = Fixtures.Model(); byte[] json = Fixtures.Json(model); int calls = 0;
var imported = GltfSceneImporter.Import(json, uri => { calls++; return Resolve(uri); });
Check(calls == 2 && imported.Dependencies.Count == 2, "external image/buffer dependency receipts");
Check(imported.Primitives.Count == 2 && imported.Materials.Count == 2 && imported.Placements.Count == 4, "multiple primitives/materials and repeated mesh instances");
Check(imported.Primitives[0].Mesh.Vertices[2].Uv == Vector2.One && imported.Primitives[1].Mesh.Indices.AsSpan().SequenceEqual(new uint[] { 0, 2, 3 }), "strided accessor offsets, UV, uint16 indices");
var hierarchy = imported.CreateHierarchy();
Near(Vector3.Transform(Vector3.Zero, hierarchy.Get("node/1").WorldTransform), new(3, 0, 0), "imported parent translation");
Near(Vector3.Transform(Vector3.UnitX, hierarchy.Get("node/1").WorldTransform), new(3, 2, 0), "glTF TRS column/row convention");
var changedMesh = imported.Primitives[0].Mesh; changedMesh.Vertices[0].Position = new(99);
Check(imported.Primitives[0].Mesh.Vertices[0].Position.X == -.5f, "imported mesh owned snapshots");
Check(GltfSceneImporter.Import(json, Resolve).ContentSha256 == imported.ContentSha256, "same inputs produce same asset identity");
File.WriteAllBytes(Path.Combine(output, "scene.gltf"), json); File.WriteAllBytes(Path.Combine(output, "geometry.bin"), Fixtures.Geometry); File.WriteAllBytes(Path.Combine(output, "paint.png"), Fixtures.Png);
Check(GltfSceneImporter.ImportFile(Path.Combine(output, "scene.gltf")).ContentSha256 == imported.ContentSha256, "file importer uses the same cook pipeline");
byte[] glb = Fixtures.Glb(model); File.WriteAllBytes(Path.Combine(output, "scene.glb"), glb);
var binary = GltfSceneImporter.Import(glb);
Check(binary.Dependencies.Count == 0 && binary.Textures[0].Image.PixelSha256 == png.PixelSha256
    && binary.Primitives[1].Mesh.AssetSha256 == imported.Primitives[1].Mesh.AssetSha256, "GLB embedded PNG and binary geometry match glTF");
Check(binary.CreateHierarchy().ToJson() == hierarchy.ToJson(), "GLB/glTF hierarchy identical");

var sparse = model.DeepClone().AsObject(); byte[] sparseBuffer = new byte[52];
for (int i = 0; i < 4; i++) { sparseBuffer[i] = (byte)i; Fixtures.Geometry.AsSpan(i * 32, 12).CopyTo(sparseBuffer.AsSpan(4 + i * 12)); }
sparse["buffers"]!.AsArray().Add((JsonNode)new JsonObject { ["byteLength"] = 52, ["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(sparseBuffer) });
sparse["bufferViews"]!.AsArray().Add((JsonNode)new JsonObject { ["buffer"] = 1, ["byteOffset"] = 0, ["byteLength"] = 4 });
sparse["bufferViews"]!.AsArray().Add((JsonNode)new JsonObject { ["buffer"] = 1, ["byteOffset"] = 4, ["byteLength"] = 48 });
sparse["accessors"]![0]!.AsObject().Remove("bufferView");
sparse["accessors"]![0]!["sparse"] = JsonNode.Parse("{\"count\":4,\"indices\":{\"bufferView\":3,\"componentType\":5121},\"values\":{\"bufferView\":4}}");
Check(GltfSceneImporter.Import(Fixtures.Json(sparse), Resolve).Primitives[0].Mesh.AssetSha256 == imported.Primitives[0].Mesh.AssetSha256, "sparse zero-base accessors and second buffer reproduce exact geometry");
sparseBuffer[1] = 0; sparse["buffers"]![1]!["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(sparseBuffer);
Reject(() => GltfSceneImporter.Import(Fixtures.Json(sparse), Resolve), "GLTF_SPARSE_INDEX_ORDER");
var strip = model.DeepClone().AsObject(); strip["meshes"]![0]!["primitives"]![0]!["mode"] = 5;
Check(GltfSceneImporter.Import(Fixtures.Json(strip), Resolve).Primitives[0].Mesh.Indices.AsSpan().SequenceEqual(new uint[] { 0, 1, 2 }), "triangle-strip conversion preserves winding");
var flat = model.DeepClone().AsObject(); foreach (var p in flat["meshes"]![0]!["primitives"]!.AsArray()) p!["attributes"]!.AsObject().Remove("NORMAL");
Check(GltfSceneImporter.Import(Fixtures.Json(flat), Resolve).Primitives[0].Mesh.Vertices.All(v => v.Normal == Vector3.UnitZ), "missing normals generate flat face normals");

var dataUri = model.DeepClone().AsObject(); dataUri["buffers"]![0]!["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(Fixtures.Geometry);
dataUri["images"]![0]!["uri"] = "data:image/png;base64," + Convert.ToBase64String(Fixtures.Png);
Check(GltfSceneImporter.Import(Fixtures.Json(dataUri)).Primitives.Count == 2, "data URI resources require no external resolver");
var matrix = model.DeepClone().AsObject(); matrix["nodes"]![0]!.AsObject().Remove("translation");
matrix["nodes"]![0]!["matrix"] = JsonNode.Parse("[1,0,0,0,0,1,0,0,0,0,1,0,2,0,0,1]");
Check(GltfSceneImporter.Import(Fixtures.Json(matrix), Resolve).CreateHierarchy().ToJson() == hierarchy.ToJson(), "matrix and TRS equivalent import");
var bad = model.DeepClone().AsObject(); bad["nodes"]![1]!["children"] = new JsonArray(0);
Reject(() => GltfSceneImporter.Import(Fixtures.Json(bad), Resolve), "GLTF_HIERARCHY");
bad = model.DeepClone().AsObject(); bad["accessors"]![0]!["byteOffset"] = 124;
Reject(() => GltfSceneImporter.Import(Fixtures.Json(bad), Resolve), "GLTF_ACCESSOR_BOUNDS");
bad = model.DeepClone().AsObject(); bad["meshes"]![0]!["primitives"]![0]!["attributes"]!.AsObject().Remove("TEXCOORD_0");
Reject(() => GltfSceneImporter.Import(Fixtures.Json(bad), Resolve), "GLTF_TEXTURE_COORDINATE_MISSING");
bad = model.DeepClone().AsObject(); bad["extensionsRequired"] = new JsonArray("KHR_draco_mesh_compression");
Reject(() => GltfSceneImporter.Import(Fixtures.Json(bad), Resolve), "GLTF_EXTENSION_REQUIRED");
bad = model.DeepClone().AsObject(); bad["buffers"]![0]!["uri"] = "../outside.bin";
File.WriteAllBytes(Path.Combine(output, "escape.gltf"), Fixtures.Json(bad));
Reject(() => GltfSceneImporter.ImportFile(Path.Combine(output, "escape.gltf")), "ASSET_PATH_ESCAPE");
byte[] truncated = glb[..^1]; Reject(() => GltfSceneImporter.Import(truncated), "GLB_HEADER");
Reject(() => GltfSceneImporter.Import(Encoding.UTF8.GetBytes("{\"asset\":{},\"asset\":{}}")), "ASSET_JSON");

var builder = new RenderSceneBuilder().AddCamera("main", ForwardCamera.Game);
using var binding = GltfRenderBinding.Register(imported, builder, "painted");
using var a = binding.Instantiate("a", Matrix4x4.Identity, 1);
using var b = binding.Instantiate("b", Matrix4x4.CreateTranslation(0, 0, -2), 10);
string hash = GameFormat.Hash("{}"); var source = new ForwardBinding("gltf-import", hash, "{}", hash, hash, 0, 1, 1);
var frame = builder.BuildFrame(source, "main");
Check(frame.MeshCount == 2 && frame.MaterialCount == 2 && frame.InstanceCount == 8, "shared imported geometry and materials, two prefab instances");
Check(frame.ToForwardFrameInput().Scene.Materials.All(m => m.BaseTexture is { Opaque: true }) && frame.ToForwardFrameInput().Scene.Materials[1].BaseColorLinear.W == 1,
    "glTF OPAQUE ignores alpha without losing source image data");
a.Hierarchy.SetLocalTransform(a.Identity.NodeIds["node/0"], Matrix4x4.CreateTranslation(5, 0, 0)); a.UpdateTransforms();
var newFrame = builder.BuildFrame(source, "main").ToForwardFrameInput();
Check(newFrame.Scene.Instances.Single(i => i.SourceEntityId == "a/draw/0").World.M41 == 6 && newFrame.Scene.Instances.Single(i => i.SourceEntityId == "b/draw/0").World.M41 == 3,
    "hierarchy update reaches renderer and preserves other instance");
Matrix4x4 accepted = a.Hierarchy.Get(a.Identity.NodeIds["node/1"]).LocalTransform;
a.Hierarchy.SetLocalTransform(a.Identity.NodeIds["node/1"], Matrix4x4.CreateScale(1e10f));
Reject(a.UpdateTransforms, "GLTF_BINDING_REJECTED", builder);
a.Hierarchy.SetLocalTransform(a.Identity.NodeIds["node/1"], accepted);
Reject(() => binding.Instantiate("duplicate", firstObjectId: 1), "GLTF_BINDING_REJECTED", builder);
Reject(binding.Dispose, "GLTF_BINDING_IN_USE", builder);
bad = model.DeepClone().AsObject(); bad["materials"]![0]!["normalTexture"] = new JsonObject { ["index"] = 0 };
var fullMaterial = GltfSceneImporter.Import(Fixtures.Json(bad), Resolve);
Check(fullMaterial.Materials[0].NormalTexture is not null, "normal-map input retained for material authoring");
using (var normalBinding = GltfRenderBinding.Register(fullMaterial, builder, "normal"))
using (var normalInstance = normalBinding.Instantiate("normal-instance", firstObjectId: 100))
{
    var importedNormal = builder.BuildFrame(source, "main").ToForwardFrameInput().Scene.Materials.Single(m => m.Id == "normal/material/0");
    Check(importedNormal.PbrMaps?.Normal?.Texture.ColorSpace == TextureColorSpace.Data, "default adapter draws the retained normal map as linear data");
    Check(importedNormal.PbrMaps?.NormalScale == Vector2.One, "glTF normal strength defaults to one on both axes");
}
var document = RenderSceneDocument.FromScene(newFrame.Scene);
File.WriteAllText(Path.Combine(output, "render-scene.json"), document.CanonicalJson);
Check(RenderSceneDocumentJson.Parse(document.CanonicalJson).Sha256 == document.Sha256, "imported meshes/textures survive existing render-document roundtrip");
a.Dispose(); b.Dispose(); binding.Dispose();
Check(builder.InspectAuthoring().Elements.All(e => e.Kind == RenderSceneElementKind.Camera), "instance and shared resource unregistration");
SamplerChecks.Run(Check,output);
Console.WriteLine($"Asset import: {checks} checks passed (Windows/WIC CPU; GPU and SDK separate).");
