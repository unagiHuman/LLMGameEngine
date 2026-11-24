using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 2) throw new ArgumentException("Pass the SDK root and a new output directory.");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
const int width = 1920, height = 1080, gridSize = 128;
var pixels = new byte[gridSize * gridSize * 4];
for (int y = 0; y < gridSize; y++)
for (int x = 0; x < gridSize; x++)
{
    var rgb = y < 5 ? (239, 71, 58) : x < 5 ? (57, 176, 236)
        : x % 16 < 2 || y % 16 < 2 ? (43, 52, 64)
        : (x / 16 + y / 16) % 2 == 0 ? (223, 225, 214) : (152, 161, 150);
    int offset = (y * gridSize + x) * 4;
    (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]) =
        ((byte)rgb.Item1, (byte)rgb.Item2, (byte)rgb.Item3, 255);
}
var sampler = new TextureSampler(TextureFilter.Nearest, TextureFilter.Nearest, TextureMipFilter.None, TextureWrap.Repeat, TextureWrap.Repeat);
var grid = new Texture2DAsset(gridSize, gridSize, pixels, TextureColorSpace.Srgb, sampler);
var material = new ForwardMaterial("grid", Vector4.One, 0, .8f, [255,255,255,255], grid.ContentSha256, "PrimitiveSurfaces")
    { BaseTexture = grid };
var outline = new Vector2[] { new(-.72f,-.65f), new(.72f,-.65f), new(.72f,.65f), new(-.72f,.65f) };
var hole = new Vector2[] { new(-.32f,-.28f), new(.32f,-.28f), new(.32f,.28f), new(-.32f,.28f) };
PrimitiveAsset[] shapes =
[
    PrimitiveFactory.Cylinder("cylinder", .42f, .72f, 1.5f, 24, 2, thetaStart: .2f, thetaLength: 5.7f),
    PrimitiveFactory.Cone("cone", .69f, 1.5f, 24, 2),
    PrimitiveFactory.Torus("torus", .55f, .2f, 12, 48, arc: 5.55f),
    PrimitiveFactory.Circle("circle", .71f, 32, .16f, 5.8f),
    PrimitiveFactory.Ring("ring", .35f, .73f, 32, 2),
    PrimitiveFactory.Lathe("lathe", [new(.45f,-.7f),new(.63f,-.42f),new(.47f,.08f),new(.28f,.55f),new(.43f,.72f)], 28),
    PrimitiveFactory.Extrude("extrude", outline, [hole], depth: .35f, bevelThickness: .09f, bevelSize: .07f),
    PrimitiveFactory.Tube("tube", t => new(1.6f * t * t - .8f, .65f - 1.3f * (1-t) * (1-t), 0), 40, .17f, 12),
    PrimitiveFactory.Icosahedron("icosahedron", .76f, 2),
    PrimitiveFactory.Capsule("capsule", .48f, .62f, 5, 24)
];

Vector3 light = new(3, 5, 6);
var scene = new RenderSceneBuilder();
ForwardFrameInput Frame(Vector3 eye, Vector3 target)
{
    Matrix4x4 projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
    projection.M22 = -projection.M22;
    var camera = ForwardCamera.Create(eye, target, light, Vector3.Zero) with
    {
        ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
        Ambient = .34f, LightIntensity = 1.15f, LightColor = Vector3.One
    };
    scene.Declare(draw =>
    {
        draw.AddCamera("view", camera).AddMaterial(material);
        for (int i = 0; i < shapes.Length; i++)
        {
            var shape = shapes[i];
            var world = Matrix4x4.CreateTranslation((i % 5 - 2) * 1.9f, i < 5 ? 1 : -1, 0);
            draw.AddMesh(shape.Mesh).AddInstance(shape.Id, shape.Id, material.Id, world, (uint)i + 1, castShadow: false);
        }
    });
    return AcceptedFrame();
}

ForwardFrameInput AcceptedFrame()
{
    const string state = "{}";
    string hash = GameFormat.Hash(state);
    return scene.BuildFrame(new("primitive-surfaces", hash, state, hash, hash, 0, 1, 1), "view", shadowEnabled: false).ToForwardFrameInput();
}

string Shader(string name) => Path.Combine(sdk, "shaders", name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
using var renderer = new ForwardRenderer(paths, new(width, height, width, height), effects, gpuPresentation: true);
Vector3 from = new(1, 1.05f, 8.35f), to = new(-1.2f, -.08f, 3.25f), nearAim = new(-1.2f,-.72f,0);
for (int i = 0; i < 4; i++)
{
    float t = i / 3f;
    var capture = renderer.CapturePipeline(Frame(Vector3.Lerp(from, to, t), nearAim * t));
    if (i == 0)
    {
        long revision = scene.Revision;
        byte[] expected = capture.ColorRgba.ToArray();
        try
        {
            scene.Declare(draw => draw.AddMesh(PrimitiveFactory.Torus("too-many", radialSegments: 1024, tubularSegments: 1024).Mesh));
            throw new InvalidOperationException("The invalid primitive was accepted.");
        }
        catch (AssetImportException error) when (error.Code == "PRIMITIVE_TESSELLATION")
        {
            Console.WriteLine(error.Message);
        }
        if (scene.Revision != revision || !renderer.CapturePipeline(AcceptedFrame()).ColorRgba.AsSpan().SequenceEqual(expected))
            throw new InvalidOperationException("The rejected declaration changed the accepted frame.");
        Console.WriteLine("Rejected geometry preserved the revision and the color image.");
    }
    using var file = File.Create(Path.Combine(output, $"view-{i}.ppm"));
    file.Write(Encoding.ASCII.GetBytes($"P6\n{capture.OutputWidth} {capture.OutputHeight}\n255\n"));
    byte[] rgb = new byte[capture.OutputWidth * capture.OutputHeight * 3];
    for (int px = 0; px < rgb.Length / 3; px++)
        capture.ColorRgba.AsSpan(px * 4, 3).CopyTo(rgb.AsSpan(px * 3, 3));
    file.Write(rgb);
}
renderer.Dispose();
var resources = renderer.Resources();
Console.WriteLine(resources);
if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("GPU resources remain live.");
