using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 3) throw new ArgumentException("Pass the SDK, generated fixture directory, and a new output directory.");
string sdk = Path.GetFullPath(args[0]), fixtures = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
GameFormat.NewDirectory(output);
const int width = 1920, height = 1080;

var hdrPath = Path.Combine(output, "studio.hdr");
StudioHdr.Write(hdrPath);
var studio = EnvironmentLighting.Cook(EnvironmentImageCooker.Load(hdrPath)).Lighting;
var environment = new ForwardEnvironment(studio);
var background = new ForwardEnvironmentBackground(studio.SpecularCube, Intensity: .8f);

ForwardCamera Camera(int step)
{
    float time = step / 12f;
    var eye = Vector3.Lerp(new(2.1f, 2.6f, 7.4f), new(-1.62f, 1.82f, 3.28f), time);
    var aim = Vector3.Lerp(new(0, .94f, 0), new(-1.05f, 1.13f, .05f), time);
    var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
    projection.M22 = -projection.M22;
    return ForwardCamera.Create(eye, aim, new(3, 5, 4), Vector3.Zero) with
    {
        ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * projection,
        Ambient = 0, LightIntensity = 2.2f, LightColor = new(1, .93f, .82f)
    };
}

RenderSceneBuilder Scene()
{
    var builder = new RenderSceneBuilder().AddCamera("view", Camera(0)).AddMesh(ForwardGeometry.Quad("ground", 0));
    builder.CreateOpaqueMaterial("floor", new(.25f, .24f, .22f, 1), 0, .9f);
    return builder.AddInstance("floor", "ground", "floor", Matrix4x4.CreateScale(12) * Matrix4x4.CreateRotationX(-MathF.PI / 2), 1, false);
}

string Shader(string name) => Path.Combine(sdk, "shaders", name);
string Fixture(string name) => Path.Combine(fixtures, name + ".glb");
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
    Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var extent = new RenderPipelineSettings(width, height, width, height);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
var job = new RenderAuthoringJob(cooker);
using var probe = job.CreateSession(paths, new(320, 180, 320, 180), effects);
var build = job.Build(composer =>
{
    composer.SetToneMap(ToneMapOperator.AcesFilmic, 1);
    return composer.Forward("geometry", "world", "view").Color;
}, RenderTargetProfile.WindowsLight, probe.Capabilities);
if (!build.Succeeded) throw new InvalidOperationException(string.Join("\n", build.Diagnostics.Select(d => d.Message)));
var materialPackage = probe.MaterialPackage;
probe.Dispose();
using var renderer = new ForwardRenderer(paths with { MaterialPackage = materialPackage },
    extent, effects with { ColorPipeline = build.RequirePlan() }, gpuPresentation: true);

string hash = GameFormat.Hash("g3-gltf");
ForwardFrameInput Frame(RenderSceneBuilder builder)
{
    var receipt = new ForwardBinding("gltfPbr", hash, "render", GameFormat.Hash("render"), hash, 0, 1, 1);
    return builder.BuildFrame(receipt, "view", shadowEnabled: true).WithEnvironment(environment, background).ToForwardFrameInput();
}

void Save(string name, PipelineFrameCapture frame)
{
    using var file = File.Create(Path.Combine(output, name + ".ppm"));
    file.Write(Encoding.ASCII.GetBytes($"P6\n{frame.OutputWidth} {frame.OutputHeight}\n255\n"));
    byte[] rgb = new byte[frame.OutputWidth * frame.OutputHeight * 3];
    for (int i = 0; i < rgb.Length / 3; i++) frame.ColorRgba.AsSpan(i * 4, 3).CopyTo(rgb.AsSpan(i * 3, 3));
    file.Write(rgb);
}

void Require(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

void Reject(Action candidate, string code, string location, string detail)
{
    try { candidate(); }
    catch (AssetImportException error)
    {
        if (error.Code != code || error.Location != location || !error.Detail.Contains(detail, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected {code} at {location} with '{detail}', got {error.Message}", error);
        Console.WriteLine(error.Message);
        return;
    }
    throw new InvalidOperationException($"Candidate was accepted. Expected {code} at {location} with '{detail}'.");
}

var staticScene = Scene();
var asset = GltfSceneImporter.ImportFile(Fixture("mapped"));
var flat = GltfSceneImporter.ImportFile(Fixture("flat-tangents")).Primitives[0];
Require(flat.Tangents.Count != 0 && flat.Mesh.Tangents is null,
    "Tangents supplied without normals belong to import metadata, not the flat-normal draw.");
Console.WriteLine("Flat-normal geometry retains source tangents for inspection and derives the shading frame.");
using (var binding = GltfRenderBinding.Register(asset, staticScene, "mapped"))
using (var instance = binding.Instantiate("model", firstObjectId: 2))
{
    var initial = Frame(staticScene);
    var material = initial.Scene.Materials.Single(m => m.Id == "mapped/material/0");
    var maps = material.PbrMaps!;
    Require(material.BaseTexture?.ColorSpace == TextureColorSpace.Srgb &&
        maps.Normal?.Texture.ColorSpace == TextureColorSpace.Data && maps.NormalScale == new Vector2(.7f) &&
        maps.MetallicRoughness?.Texture.ColorSpace == TextureColorSpace.Data &&
        maps.Occlusion?.Texture.ColorSpace == TextureColorSpace.Data && maps.OcclusionStrength == .76f &&
        maps.Emission?.Texture.ColorSpace == TextureColorSpace.Srgb && maps.EmissionStrength == 1.8f &&
        maps.BaseTransform?.Offset == new Vector2(.13f, .08f) && maps.BaseTransform?.Rotation == .31f &&
        initial.Scene.Meshes.Any(m => m.Tangents is not null) && initial.Scene.Meshes.Count(m => m.Tangents is null) >= 2,
        "Imported maps or tangents differ from the glTF inputs.");
    Require(initial.Scene.Materials.Single(m => m.Id == "mapped/material/1").AlphaCutoff == .47f &&
        initial.Scene.Materials.Single(m => m.Id == "mapped/material/2").Blend == ForwardMaterialBlend.AlphaBlend &&
        !initial.Scene.Instances.Single(i => i.ObjectId == 5).CastShadow, "glTF alpha and shadow contract not applied.");
    var web = RenderSceneDocument.Check(initial.Scene, "webgpu");
    Require(!web.CanExecute && web.Diagnostics.Any(d => d.Code == "TARGET_STANDARD_PBR_MAPS_FORWARD"),
        "WebGPU must reject the Windows-only standard maps.");
    Console.WriteLine("TARGET_STANDARD_PBR_MAPS_FORWARD");

    var accepted = renderer.CapturePipeline(initial);
    Save("wide", accepted);
    long revision = staticScene.Revision;
    Reject(() => GltfSceneImporter.ImportFile(Fixture("unknown-required")), "GLTF_EXTENSION_REQUIRED", "extensionsRequired", "KHR_materials_transmission");
    Reject(() => GltfSceneImporter.ImportFile(Fixture("uv1")), "GLTF_UV_SET_UNSUPPORTED", "meshes[0].primitives[0]", "TEXCOORD_1");
    Reject(() => GltfRenderBinding.Register(GltfSceneImporter.ImportFile(Fixture("optional-transmission")), staticScene, "refused"),
        "GLTF_FORWARD_MATERIAL_CAPABILITY", "materials[0]", "KHR_materials_transmission");
    Require(staticScene.Revision == revision && renderer.CapturePipeline(Frame(staticScene)).ColorRgba.AsSpan().SequenceEqual(accepted.ColorRgba),
        "Rejected glTF asset changed the previous Forward frame.");
    Console.WriteLine("Three rejected imports preserved the prior revision and all RGBA bytes.");
    Require(material.RasterState.Side == ForwardSide.Front && material.RasterState.ShadowSide is null,
        "Single-sided glTF must use Front in color and the default shadow policy.");
    var doubleScene = Scene();
    using (var doubleBinding = GltfRenderBinding.Register(GltfSceneImporter.ImportFile(Fixture("double-sided")), doubleScene, "double"))
    using (var doubleInstance = doubleBinding.Instantiate("model", firstObjectId: 2))
    {
        var doubleMaterial = Frame(doubleScene).Scene.Materials.Single(m => m.Id == "double/material/0");
        Require(doubleMaterial.RasterState.Side == ForwardSide.Double && doubleMaterial.RasterState.ShadowSide is null,
            "Double-sided glTF must use Double in color and the default shadow policy.");
    }
    for (int step = 1; step <= 12; step++)
    {
        staticScene.SetCamera("view", Camera(step));
        var capture = renderer.CapturePipeline(Frame(staticScene));
        if (step is 4 or 8 or 12) Save(step == 12 ? "near" : "move-" + step, capture);
    }
}

var skinScene = Scene();
var rig = GltfSceneImporter.ImportFile(Fixture("skinned"), new(IncludeSkinsAndAnimations: true));
using (var instance = GltfAnimatedInstance.Register(rig, skinScene, "skin", Matrix4x4.CreateTranslation(0, 1.05f, 0), 2))
{
    var bind = Frame(skinScene);
    var bindTangent = bind.Scene.Meshes.Single(m => m.Id == "skin/mesh/0").Tangents![0];
    instance.ApplyClip(0, 1);
    var pose = Frame(skinScene);
    var posedMesh = pose.Scene.Meshes.Single(m => m.Id == "skin/mesh/0");
    var original = pose.Scene.Materials.Single(m => m.Id == "skin/material/0");
    Require(posedMesh.Tangents![0] != bindTangent && original.PbrMaps?.Normal is not null,
        "Skinned default material or transformed tangents are missing.");
    var active = renderer.CapturePipeline(pose);
    Save("skin-default", active);

    long revision = skinScene.Revision;
    var invalid = original with { PbrMaps = original.PbrMaps! with { Normal = new(original.BaseTexture!) } };
    Reject(() => instance.SetMaterial(0, invalid), "GLTF_ANIMATION_RENDER_REJECTED", "Scene", "MATERIAL_PBR_MAP_COLOR_SPACE");
    Require(skinScene.Revision == revision && renderer.CapturePipeline(Frame(skinScene)).ColorRgba.AsSpan().SequenceEqual(active.ColorRgba),
        "Rejected skeletal material changed the previous Forward frame.");
    instance.SetMaterial(0, original with { Blend = ForwardMaterialBlend.AlphaBlend, BaseColorLinear = new(.32f, .87f, 1, .53f) });
    instance.ApplyClip(0, 1);
    var changed = Frame(skinScene);
    Require(!changed.Scene.Instances.Single(i => i.ObjectId == 2).CastShadow, "Blended skeletal draw still casts a shadow.");
    var result = renderer.CapturePipeline(changed);
    Require(!result.ColorRgba.AsSpan().SequenceEqual(active.ColorRgba), "Skeletal material replacement did not reach the renderer.");
    Save("skin-replaced", result);
    Console.WriteLine("Skinned pose, default maps, rejected replacement and accepted blended replacement verified.");
}
// A separate procedural fixture gives image-space assertions independent of the studio HDR.
var orientationEye = new Vector3(0, 0, 6);
var orientationProjection = Matrix4x4.CreateOrthographic(6.4f, 3.6f, .1f, 100);
orientationProjection.M22 = -orientationProjection.M22;
var orientationCamera = ForwardCamera.Create(orientationEye, Vector3.Zero, new(0, 3, 3), Vector3.Zero) with
{
    ViewProjection = Matrix4x4.CreateLookAt(orientationEye, Vector3.Zero, Vector3.UnitY) * orientationProjection,
    Orthographic = true, Ambient = 0, LightIntensity = 2
};
var orientationScene = new RenderSceneBuilder().AddCamera("view", orientationCamera);
using (var binding = GltfRenderBinding.Register(GltfSceneImporter.ImportFile(Fixture("orientation")), orientationScene, "orientation"))
using (var instance = binding.Instantiate("orientation", firstObjectId: 1))
{
    var receipt = new ForwardBinding("gltfOrientation", hash, "render", GameFormat.Hash("render"), hash, 0, 1, 1);
    var capture = renderer.CapturePipeline(orientationScene.BuildFrame(receipt, "view", shadowEnabled: false).ToForwardFrameInput());
    (byte R, byte B) Sample(float worldX, float worldY)
    {
        int x = (int)(width * .5f + worldX * width / 6.4f);
        int y = (int)(height * .5f - worldY * height / 3.6f);
        int pixel = (y * width + x) * 4;
        return (capture.ColorRgba[pixel], capture.ColorRgba[pixel + 2]);
    }
    var rotation = Sample(-1.45f, .9f + 1.55f / 4);
    Require(rotation.R > 150 && rotation.B < 25, "Positive glTF texture rotation must select the red texels.");
    byte geometry = Sample(-1.45f, -.9f).R;
    byte explicitTangent = Sample(0, .9f).R;
    byte derived = Sample(1.45f, .9f).R;
    byte mirroredTangent = Sample(0, -.9f).R;
    byte mirroredDerived = Sample(1.45f, -.9f).R;
    Require(geometry > 100 && Math.Abs(explicitTangent - geometry) <= 3 && Math.Abs(derived - explicitTangent) <= 3 &&
        Math.Abs(mirroredTangent - geometry) <= 3 && Math.Abs(mirroredDerived - mirroredTangent) <= 3,
        $"Normal maps must face the same light as the +Y geometry, including mirrored UVs: {geometry}, {explicitTangent}, {derived}, {mirroredTangent}, {mirroredDerived}.");
    Save("orientation", capture);
    Console.WriteLine($"glTF UV rotation red/blue={rotation.R}/{rotation.B}; normal +Y reference/explicit/derived/mirrored explicit/mirrored derived={geometry}/{explicitTangent}/{derived}/{mirroredTangent}/{mirroredDerived}.");
}
renderer.Dispose();
Console.WriteLine(renderer.Resources());
Require(renderer.Resources().Live == 0 && renderer.Resources().AllocationBytes == 0, "GPU resources remain live.");
