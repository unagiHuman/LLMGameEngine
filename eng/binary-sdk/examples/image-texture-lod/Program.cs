using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 2) throw new ArgumentException("Pass the SDK root and a new output directory.");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
const int width = 1920, height = 1080, textureSize = 256;
var pixels = new byte[textureSize * textureSize * 4];
for (int y = 0; y < textureSize; y++)
for (int x = 0; x < textureSize; x++)
{
    int start = (y * textureSize + x) * 4;
    bool stripe = (x / 4 + y / 4) % 2 == 0;
    bool guide = y % 32 < 2;
    pixels[start] = stripe ? (byte)231 : (byte)42;
    pixels[start + 1] = guide ? (byte)160 : stripe ? (byte)232 : (byte)55;
    pixels[start + 2] = guide ? (byte)54 : stripe ? (byte)231 : (byte)70;
    pixels[start + 3] = 255;
}
File.WriteAllBytes(Path.Combine(output, "grid.rgba"), pixels);
var sampler = new TextureSampler(TextureFilter.Linear, TextureFilter.Linear, TextureMipFilter.Linear, TextureWrap.Repeat, TextureWrap.Repeat);
var noMip = new Texture2DAsset(textureSize, textureSize, pixels, TextureColorSpace.Srgb, sampler with { MipFilter = TextureMipFilter.None });
var mip = new Texture2DAsset(textureSize, textureSize, pixels, TextureColorSpace.Srgb, sampler);
var anisotropic = new Texture2DAsset(textureSize, textureSize, pixels, TextureColorSpace.Srgb, sampler with { Anisotropy = 16 });
if (ForwardTexturePayload.Decode(ForwardTexturePayload.Encode(anisotropic)).ContentSha256 != anisotropic.ContentSha256)
    throw new InvalidOperationException("The sampler did not round-trip.");

RenderShaderDefinition Surface(string entry, string sample)
{
    var author = new RenderShaderBuilder(RenderShaderKind.Material);
    var graph = author.Graph;
    var glsl = GlslInputs.Material(graph, graph.Constant(0f), author.Texture("grid", mip));
    var rgba = glsl.CompileMaterial("uniform sampler2D colorMap; void main(){gl_FragColor=" + sample + ";}");
    return author.BuildSurface(entry, GlslOutputs.Material(graph, rgba));
}
var implicitSurface = Surface("implicitGrid", "texture(colorMap,vUv)");
var explicitSurface = Surface("explicitGrid", "textureLod(colorMap,vUv,0.0)");
string Shader(string name) => Path.Combine(sdk, "shaders", name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var extent = new RenderPipelineSettings(width, height, width, height);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
var job = new RenderAuthoringJob(cooker);
using var probe = job.CreateSession(paths, new(320, 180, 320, 180), effects);
var capabilities = probe.Capabilities;
Console.WriteLine($"Device={capabilities.DeviceName}; MaxTextureAnisotropy={capabilities.MaxTextureAnisotropy}");

RenderColor Compose(RenderAuthoringComposer composer)
{
    composer.Material("implicitGrid", implicitSurface);
    composer.Material("explicitGrid", explicitSurface);
    composer.SetToneMap(ToneMapOperator.None, 1);
    return composer.Forward("geometry", "world", "view").Color;
}

ForwardCamera Camera(Vector3 eye, Vector3 aim)
{
    var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 120);
    projection.M22 = -projection.M22;
    return ForwardCamera.Create(eye, aim, new Vector3(2, 4, 3), Vector3.Zero) with
    {
        ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * projection
    };
}

RenderSceneFrame Frame(Texture2DAsset map, string program, int move, bool near = false)
{
    var ground = ForwardGeometry.Quad("ground", 0);
    var vertices = ground.Vertices.Select(v => v with { Uv = v.Uv * new Vector2(6, 20) }).ToArray();
    ground = ground with
    {
        Vertices = vertices,
        AssetSha256 = GameFormat.Hash(MemoryMarshal.AsBytes(vertices.AsSpan()))
    };
    var eye = near ? new Vector3(0, 2.7f, 6) : new Vector3(move * .0125f, 1.15f, 7.6f - move * .023f);
    var target = near ? new Vector3(0, 0, 0) : new Vector3(0, -.48f, -8);
    var binding = new MaterialProgramBinding(program, textures: new Dictionary<string, Texture2DAsset> { ["grid"] = map });
    var scene = new RenderSceneBuilder().AddMesh(ground).AddCamera("view", Camera(eye, target));
    scene.AddMaterial(new ForwardMaterial("grid", Vector4.One, 0, 1, [255, 255, 255, 255], GameFormat.Hash("grid"), "Grid")
        { ProgramBinding = binding });
    scene.AddInstance("ground", "ground", "grid", Matrix4x4.CreateScale(28, 78, 1)
        * Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0, -31), 1, castShadow: false);
    return scene.BuildFrame(new("textureLod", new string('0', 64), "capture", GameFormat.Hash("capture"), GameFormat.Hash("grid"), 0, 1, 1), "view");
}

void Save(string name, PipelineFrameCapture frame)
{
    using var file = File.Create(Path.Combine(output, name + ".ppm"));
    file.Write(Encoding.ASCII.GetBytes($"P6\n{frame.OutputWidth} {frame.OutputHeight}\n255\n"));
    for (int i = 0; i < frame.ColorRgba.Length; i += 4) file.Write(frame.ColorRgba.AsSpan(i, 3));
}

var build = job.Build(Compose, RenderTargetProfile.WindowsLight, capabilities);
if (!build.Succeeded)
    throw new InvalidOperationException(string.Join(Environment.NewLine, build.Diagnostics.Select(d => d.Code + " " + d.Message)));
var materialPackage = probe.MaterialPackage;
probe.Dispose();
using var renderer = new ForwardRenderer(paths with { MaterialPackage = materialPackage, MaterialPrograms = build.MaterialPrograms },
    extent, effects with { ColorPipeline = build.RequirePlan() }, gpuPresentation: true);
foreach (var (name, map, program) in new[]
{
    ("lod0", mip, "explicitGrid"), ("implicit", mip, "implicitGrid"),
    ("no-mip", noMip, "implicitGrid"), ("no-mip-explicit", noMip, "explicitGrid"),
    ("anisotropic16", anisotropic, "implicitGrid")
})
{
    if (map.Sampler.Anisotropy > capabilities.MaxTextureAnisotropy) continue;
    var timings = new List<double>();
    for (int i = 0; i < 20; i++)
    {
        var capture = renderer.CapturePipeline(Frame(map, program, i).ToForwardFrameInput());
        if (i >= 4 && capture.PassTimings.Single(timing => timing.PassId == "forward-pass").GpuMilliseconds is { } time)
            timings.Add(time);
        if (i is 0 or 5 or 10 or 15)
            Save(i == 0 ? name : $"{name}-{i}", capture);
    }
    Save(name + "-near", renderer.CapturePipeline(Frame(map, program, 0, near: true).ToForwardFrameInput()));
    timings.Sort();
    if (timings.Count != 0)
        Console.WriteLine(FormattableString.Invariant($"{name} gpuForward count={timings.Count} medianMs={timings[timings.Count / 2]:F4} p95Ms={timings[(int)Math.Ceiling(timings.Count * .95) - 1]:F4}"));
}
renderer.Dispose();
var resources = renderer.Resources();
if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("GPU resources are still live.");
Console.WriteLine(resources);
