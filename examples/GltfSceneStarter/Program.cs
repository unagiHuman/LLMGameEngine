using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 4) throw new Exception("Usage: GltfSceneStarter model.gltf|glb shaders-directory new-output-directory material-package.json|authoring-engine-root");
string shaders = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
if (Directory.Exists(output) || File.Exists(output)) throw new Exception("OUTPUT_EXISTS");
Directory.CreateDirectory(output);
var asset = GltfSceneImporter.ImportFile(args[0]);
var builder = new RenderSceneBuilder().AddCamera("main", Camera(new(2.5f, 0, 5)));
using var binding = GltfRenderBinding.Register(asset, builder, "imported");
using var instance = binding.Instantiate("object", firstObjectId: 1);
string hash = GameFormat.Hash("{}"); var identity = new ForwardBinding("gltf-scene-starter", hash, "{}", hash, asset.ContentSha256, 0, 1, 1);
string Shader(string name) => Path.Combine(shaders, name);
var materialPackage = File.Exists(args[3]) ? MaterialShaderPackage.Load(args[3])
    : ShaderDevelopmentCooker.CookMaterialToDirectory(MaterialShaderAuthoring.Fragment(), MaterialShaderAuthoring.Vertex(), args[3], Path.Combine(output, "material"));
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("forward.frag.spv"), Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json")) { MaterialPackage = materialPackage };
var renderer = new ForwardRenderer(paths);
var records = new List<string>();
int nearPixels, farPixels;
try
{
    var near = Draw("near", new(2.5f, 0, 5)); nearPixels = near.ObjectIds.Count(i => i != 0);
    var far = Draw("far", new(2.5f, 0, 10)); farPixels = far.ObjectIds.Count(i => i != 0);
    if (farPixels == 0 || nearPixels <= farPixels) throw new Exception("GPU_IMPORTED_GEOMETRY_NOT_VISIBLE");
    for (int i = 0; i < 16; i++)
    {
        float phase = i / 15f;
        instance.Hierarchy.SetLocalTransform(instance.Identity.RootId, Matrix4x4.CreateRotationY(.2f * MathF.Sin(phase * MathF.PI)));
        instance.UpdateTransforms();
        _ = Draw("travel-" + i.ToString("D2", CultureInfo.InvariantCulture), new(2.5f + .5f * MathF.Sin(phase * 2 * MathF.PI), .3f * MathF.Sin(phase * MathF.PI), 5 + 5 * phase));
    }
}
finally { renderer.Dispose(); }
var resources = renderer.Resources();
if (resources.Live != 0 || resources.AllocationBytes != 0) throw new Exception("GPU_RESOURCE_RETAINED");
File.WriteAllText(Path.Combine(output, "gpu.json"), "{\"status\":\"passed\",\"origin\":\"vulkan-gpu-attachment-readback\",\"width\":256,\"height\":256,\"frames\":18,\"nearPixels\":"
    + nearPixels + ",\"farPixels\":" + farPixels + ",\"created\":" + resources.Created + ",\"destroyed\":" + resources.Destroyed
    + ",\"allocationBytes\":0,\"peakAllocationBytes\":" + resources.PeakAllocationBytes + ",\"assetSha256\":\"" + asset.ContentSha256 + "\",\"captures\":[" + string.Join(',', records) + "]}");
Console.WriteLine($"GPU imported scene: 18 frames, near {nearPixels} / far {farPixels} covered pixels, {resources.Created}/{resources.Destroyed} native resources released.");
Console.WriteLine(output);

ForwardCamera Camera(Vector3 eye) => ForwardCamera.Create(eye, new(2.5f, 0, 0), new(5, 6, 4), new(2.5f, 0, 0)) with { Ambient = .4f };
ForwardFrameCapture Draw(string label, Vector3 eye)
{
    builder.SetCamera("main", Camera(eye)); var frame = builder.BuildFrame(identity, "main", shadowEnabled: false);
    var capture = renderer.Capture(frame.ToForwardFrameInput());
    double? gpu = capture.PassTimings.Length > 0 && capture.PassTimings.All(t => t.GpuMilliseconds.HasValue)
        ? capture.PassTimings.Sum(t => t.GpuMilliseconds!.Value) : null;
    Png.Write(Path.Combine(output, label + ".png"), capture.ColorRgba, capture.Width, capture.Height);
    var document = RenderSceneDocument.FromScene(frame.ToForwardFrameInput().Scene);
    if (label == "near") File.WriteAllText(Path.Combine(output, "render-scene.json"), document.CanonicalJson);
    records.Add("{\"name\":\"" + label + "\",\"sceneSha256\":\"" + document.Sha256 + "\",\"rgbaSha256\":\"" + GameFormat.Hash(capture.ColorRgba)
        + "\",\"gpuPassSumMilliseconds\":" + (gpu?.ToString("R", CultureInfo.InvariantCulture) ?? "null") + ",\"drawCalls\":" + capture.DrawCalls
        + ",\"eye\":[" + eye.X.ToString("R", CultureInfo.InvariantCulture) + "," + eye.Y.ToString("R", CultureInfo.InvariantCulture) + "," + eye.Z.ToString("R", CultureInfo.InvariantCulture) + "]}");
    return capture;
}
