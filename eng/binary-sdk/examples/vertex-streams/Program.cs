using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length is not (3 or 4)) throw new ArgumentException("Pass the SDK, fixture directory and a new output directory.");
string sdk = Path.GetFullPath(args[0]), fixtures = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
GameFormat.NewDirectory(output);
const int width = 1920, height = 1080;

var source = ForwardGeometry.Quad("base", 0);
Vector4[] colors = [new(.96f,.16f,.22f,1), new(.18f,.78f,.31f,1), new(.23f,.32f,.93f,1), new(.86f,.73f,.18f,1)];
var raster = source with { Id = "vertex-color-mesh", VertexColors = colors };
var custom = source with
{
    Id = "vertex-attribute-mesh",
    VertexAttributes =
    [
        new ForwardAttribute("heightOffset", new float[] { 0, -.25f, .36f, .12f }),
        new ForwardAttribute("shift", new Vector2[] { new(-.05f,0), new(.16f,0), new(.16f,0), new(-.05f,0) }),
        new ForwardAttribute("paint", colors.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray()),
        new ForwardAttribute("gain", new Vector4[] { new(.8f), new(1), new(.8f), new(1) })
    ]
};
ForwardMaterial Surface(string id) => new(id, Vector4.One, 0, .8f, [255,255,255,255], new string('0',64), "VertexStreams");
var paint = Surface("vertex-colors") with { VertexColors = true };

var author = new RenderShaderBuilder(RenderShaderKind.Material);
var vertexGraph = new ShaderGraphBuilder();
var vertexGlsl = GlslInputs.Vertex(vertexGraph, vertexGraph.Constant(0f));
var vertex = vertexGraph.BuildVertex(vertexGlsl.CompileVertex("""
    attribute float heightOffset;
    in vec2 shift;
    attribute vec3 paint;
    attribute vec4 gain;
    varying vec3 vTint;
    void main() {
        transformed = position + vec3(shift.x, heightOffset + shift.y, 0.4 * heightOffset);
        vTint = paint * gain.x;
    }
    """, displacementBound: .8f, module: "vertex-streams.vert"));
var g = author.Graph;
var fragment = GlslInputs.Material(g, g.Constant(0f)).CompileLitMaterial("""
    varying vec3 vTint;
    void main() {
        materialBaseColor = vTint;
        materialRoughness = 0.8;
    }
    """, "vertex-streams.frag", vertex);
var definition = author.BuildSurface("vertexStreams", fragment);
string shaderDirectory = args.Length == 4 ? Path.GetFullPath(args[3]) : Path.Combine(sdk, "shaders");
string Shader(string name) => Path.Combine(shaderDirectory, name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var pipeline = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
var job = new RenderAuthoringJob(cooker);
using var probe = job.CreateSession(paths, new(320, 180, 320, 180), pipeline);
var build = job.Build(composer =>
{
    composer.Material("vertexStreams", definition, vertex, null);
    composer.SetToneMap(ToneMapOperator.None, 1);
    return composer.Forward("main", "world", "view").Color;
}, RenderTargetProfile.WindowsLight, probe.Capabilities);
if (!build.Succeeded) throw new InvalidOperationException(string.Join("\n", build.Diagnostics.Select(d => d.Message)));
var package = probe.MaterialPackage;
probe.Dispose();
using var renderer = new ForwardRenderer(paths with { MaterialPackage = package, MaterialPrograms = build.MaterialPrograms },
    new(width, height, width, height), pipeline with { ColorPipeline = build.RequirePlan() }, gpuPresentation: true);

string Fixture(string name) => Path.Combine(fixtures, name + ".glb");
var gltf = GltfSceneImporter.ImportFile(Fixture("colors"));
var material = Surface("vertex-attributes") with { ProgramBinding = definition.MaterialBinding("vertexStreams") };
const string state = "{}";
string hash = GameFormat.Hash(state);
var stamp = new ForwardBinding("vertex-streams", hash, state, hash, hash, 0, 1, 1);
ForwardFrameInput Frame(int view, ForwardMesh right)
{
    float u = view / 3f;
    Vector3 eye = Vector3.Lerp(new(.5f, .9f, 8f), new(-.75f, .28f, 3.5f), u);
    Vector3 aim = Vector3.Lerp(Vector3.Zero, new(-.3f, 0, 0), u);
    var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
    proj.M22 = -proj.M22;
    var camera = ForwardCamera.Create(eye, aim, new(3,5,6), Vector3.Zero) with
    {
        ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * proj,
        Ambient = .34f, LightIntensity = 1.15f, LightColor = Vector3.One
    };
    var scene = new RenderSceneBuilder().AddCamera("view", camera).AddMesh(raster).AddMesh(right).AddMaterial(paint).AddMaterial(material);
    scene.AddInstance("vertex-colors", raster.Id, paint.Id, Matrix4x4.CreateScale(.8f) * Matrix4x4.CreateTranslation(-2.25f, 0, 0), 1);
    scene.AddInstance("vertex-attributes", right.Id, material.Id, Matrix4x4.CreateScale(.8f) * Matrix4x4.CreateTranslation(2.25f, 0, 0), 2);
    gltf.Declare(scene, "gltf-colors", Matrix4x4.Identity, 3);
    return scene.BuildFrame(stamp, "view", shadowEnabled: false).ToForwardFrameInput();
}
for (int i = 0; i < 4; i++)
{
    var frame = Frame(i, custom);
    var capture = renderer.CapturePipeline(frame);
    if (i == 0)
    {
        var document = RenderSceneDocument.FromScene(frame.Scene);
        var restored = RenderSceneDocumentJson.Parse(document.CanonicalJson);
        var legacy = RenderSceneDocument.FromScene(frame.Scene with
        {
            Materials = frame.Scene.Materials.Select(material => material with { RasterState = default }).ToArray()
        });
        var restoredLegacy = RenderSceneDocumentJson.Parse(legacy.CanonicalJson);
        if (legacy.JsonSchemaVersion != 12 || restoredLegacy.CanonicalJson != legacy.CanonicalJson ||
            document.JsonSchemaVersion != 14 || restored.CanonicalJson != document.CanonicalJson ||
            !renderer.CapturePipeline(frame with { Scene = restored.ToForwardScene() }).ColorRgba.AsSpan().SequenceEqual(capture.ColorRgba))
            throw new InvalidOperationException("Vertex streams did not round-trip.");
        var absent = custom with { VertexAttributes = null };
        try
        {
            renderer.CapturePipeline(Frame(i, absent));
            throw new InvalidOperationException("Missing attribute was not diagnosed.");
        }
        catch (RenderContractException exception) when (exception.Code == "MATERIAL_VERTEX_ATTRIBUTE_BINDING")
        {
            Console.WriteLine(exception.Message);
        }
        if (!renderer.CapturePipeline(frame).ColorRgba.AsSpan().SequenceEqual(capture.ColorRgba))
            throw new InvalidOperationException("Rejected inputs changed the accepted frame.");
        Console.WriteLine("Scene schema 12 and candidate rejection preserved color bytes.");
    }
    Save($"view-{i}", capture);
}

var importCamera = Frame(0, custom).Scene.Camera;
RenderSceneBuilder ImportScene() => new RenderSceneBuilder().AddCamera("view", importCamera);
ForwardFrameInput ImportFrame(RenderSceneBuilder scene, bool shadows = false)
    => scene.BuildFrame(stamp, "view", shadowEnabled: shadows).ToForwardFrameInput();

var uncolored = ImportScene();
GltfSceneImporter.ImportFile(Fixture("plain")).Declare(uncolored, "panel", Matrix4x4.Identity, 1);
var white = ImportScene();
GltfSceneImporter.ImportFile(Fixture("white")).Declare(white, "panel", Matrix4x4.Identity, 1);
if (!renderer.CapturePipeline(ImportFrame(uncolored)).ColorRgba.AsSpan().SequenceEqual(renderer.CapturePipeline(ImportFrame(white)).ColorRgba))
    throw new InvalidOperationException("All-white glTF colors changed the image.");
Console.WriteLine("All-white glTF colors preserve the ordinary uncolored image.");

var registered = ImportScene();
using (var resource = GltfRenderBinding.Register(gltf, registered, "color-check"))
using (var instance = resource.Instantiate("color-check", firstObjectId: 1))
{
    var declared = ImportScene();
    gltf.Declare(declared, "color-check", Matrix4x4.Identity, 1);
    var imported = renderer.CapturePipeline(ImportFrame(registered));
    if (!imported.ColorRgba.AsSpan().SequenceEqual(renderer.CapturePipeline(ImportFrame(declared)).ColorRgba))
        throw new InvalidOperationException("Static glTF registration and declaration differ.");
    var cut = ImportScene();
    GltfSceneImporter.ImportFile(Fixture("cutout")).Declare(cut, "cutout", Matrix4x4.Identity, 1);
    var covered = renderer.CapturePipeline(ImportFrame(cut, shadows: true));
    if (covered.ColorRgba.AsSpan().SequenceEqual(imported.ColorRgba))
        throw new InvalidOperationException("The glTF vertex alpha did not affect cutout.");
    Save("gltf-cutout", covered);
}

var rigScene = ImportScene();
var rig = GltfSceneImporter.ImportFile(Fixture("skin"), new(IncludeSkinsAndAnimations: true));
using (var animation = GltfAnimatedInstance.Register(rig, rigScene, "animated-colors"))
{
    var before = renderer.CapturePipeline(ImportFrame(rigScene));
    animation.ApplyClip(0, .8);
    var after = renderer.CapturePipeline(ImportFrame(rigScene));
    if (before.ColorRgba.AsSpan().SequenceEqual(after.ColorRgba) ||
        !ImportFrame(rigScene).Scene.Meshes[0].VertexColors!.SequenceEqual(rig.Primitives[0].Mesh.VertexColors!))
        throw new InvalidOperationException("The skinned glTF did not retain vertex colors during the pose change.");
    Save("gltf-skinned", after);
}
Console.WriteLine("Static registration, default declaration, cutout and animated glTF reached the GPU.");

renderer.Dispose();
var resources = renderer.Resources();
Console.WriteLine(resources);
if (resources.Created != resources.Destroyed || resources.Live != 0 || resources.AllocationBytes != 0)
    throw new InvalidOperationException("GPU resources remain live.");

void Save(string name, PipelineFrameCapture image)
{
    using var file = File.Create(Path.Combine(output, name + ".ppm"));
    file.Write(Encoding.ASCII.GetBytes($"P6\n{image.OutputWidth} {image.OutputHeight}\n255\n"));
    byte[] rgb = new byte[image.OutputWidth * image.OutputHeight * 3];
    for (int i = 0; i < rgb.Length / 3; i++) image.ColorRgba.AsSpan(i * 4, 3).CopyTo(rgb.AsSpan(i * 3, 3));
    file.Write(rgb);
}
