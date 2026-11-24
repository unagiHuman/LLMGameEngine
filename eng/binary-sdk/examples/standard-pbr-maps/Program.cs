using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length is < 2 or > 3) throw new ArgumentException("Pass the SDK, an output directory and optionally a fixed shader directory.");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
string shaders = args.Length == 3 ? Path.GetFullPath(args[2]) : Path.Combine(sdk, "shaders");
GameFormat.NewDirectory(output);
const int width = 1920, height = 1080, side = 128;

Texture2DAsset Image(TextureColorSpace colorSpace, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
{
    var bytes = new byte[side * side * 4];
    for (int y = 0; y < side; y++)
    for (int x = 0; x < side; x++)
    {
        int offset = (y * side + x) * 4;
        (bytes[offset], bytes[offset + 1], bytes[offset + 2], bytes[offset + 3]) = pixel(x, y);
    }
    return new(side, side, bytes, colorSpace, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
}
var baseImage = Image(TextureColorSpace.Srgb, (x, y) => ((byte)(92 + (x / 16 + y / 16) % 2 * 103), (byte)(60 + y), (byte)(36 + x / 3), 255));
var normal = Image(TextureColorSpace.Data, (x, y) => ((byte)(128 + 53 * MathF.Sin(x * MathF.Tau / 16)), (byte)(128 + 42 * MathF.Cos(y * MathF.Tau / 16)), 239, 255));
var metallicRoughness = Image(TextureColorSpace.Data, (x, y) => (255, (byte)(55 + y), (byte)(40 + x), 255));
var occlusion = Image(TextureColorSpace.Data, (x, y) => (x % 16 < 3 || y % 16 < 3 ? (byte)128 : (byte)245, 0, 0, 255));
var emission = Image(TextureColorSpace.Srgb, (x, y) => (x % 32 <= 2 || y % 32 <= 2 ? (byte)205 : (byte)0, 30, 11, 255));
var alpha = Image(TextureColorSpace.Srgb, (x, y) => (80, 200, 210, x % 32 < 10 || y % 32 < 10 ? (byte)20 : (byte)235));
var maps = new ForwardPbrMaps
{
    BaseTransform = new(new(.11f, .12f), new(2, 2), .22f),
    Normal = new(normal, new(new(.12f, 0), new(3, 2), -.16f)),
    NormalScale = new(.78f, .88f),
    MetallicRoughness = new(metallicRoughness),
    Occlusion = new(occlusion), OcclusionStrength = .72f,
    Emission = new(emission), EmissionColorLinear = new(.46f, .13f, .05f), EmissionStrength = 1.35f
};
var sphere = PrimitiveFactory.Sphere("sphere", Fix64.FromInt64(1), 48, 24).Mesh;
var sphereWithTangents = RenderMeshTangents.GenerateMikkTSpace(sphere with { Id = "tangent-sphere" });
// MikkTSpace follows increasing V. This normal map is authored for positive Y toward decreasing V.
sphereWithTangents = sphereWithTangents with { Tangents = sphereWithTangents.Tangents!
    .Select(t => new Vector4(t.X, t.Y, t.Z, -t.W)).ToArray() };
var ground = ForwardGeometry.Quad("ground", 0);
var plate = ForwardGeometry.Quad("plate", 0);
var surface = new ForwardMaterial("mapped", new(.8f, .82f, .88f, 1), .75f, .8f, [255, 255, 255, 255], GameFormat.Hash("maps"), "Mapped")
    { BaseTexture = baseImage, PbrMaps = maps };
var cutout = new ForwardMaterial("cutout", Vector4.One, 0, .7f, [255, 255, 255, 255], GameFormat.Hash("cutout"), "Mask")
    { BaseTexture = alpha, AlphaCutoff = .5f, PbrMaps = new() { BaseTransform = new(new(.1f, 0), new(2, 2), .19f) } };
var blend = cutout with { Id = "blend", AlphaCutoff = null, Blend = ForwardMaterialBlend.AlphaBlend, BaseColorLinear = new(.65f, 1, .75f, .53f) };
var hdrPath = Path.Combine(output, "studio.hdr");
StudioHdr.Write(hdrPath);
var light = EnvironmentLighting.Cook(EnvironmentImageCooker.Load(hdrPath)).Lighting;
var environment = new ForwardEnvironment(light);
var background = new ForwardEnvironmentBackground(light.SpecularCube, Intensity: .8f);

ForwardCamera Camera(int step)
{
    float t = step / 12f;
    var eye = Vector3.Lerp(new(2.35f, 2.42f, 6.6f), new(-1.5f, 1.72f, 3), t);
    var aim = Vector3.Lerp(new(0, .85f, 0), new(-1, .94f, 0), t);
    var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
    projection.M22 = -projection.M22;
    return ForwardCamera.Create(eye, aim, new(3, 5, 4), Vector3.Zero) with
    {
        ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * projection,
        Ambient = .04f, LightIntensity = 2.2f, LightColor = new(1, .93f, .82f)
    };
}

RenderSceneFrame Build(ForwardMaterial material, int move, bool plates)
{
    var scene = new RenderSceneBuilder().AddCamera("view", Camera(move)).AddMesh(sphere).AddMesh(sphereWithTangents).AddMesh(ground);
    scene.CreateOpaqueMaterial("floor", new(.25f, .24f, .22f, 1), 0, .9f);
    scene.AddMaterial(material);
    scene.AddInstance("floor", "ground", "floor", Matrix4x4.CreateScale(12) * Matrix4x4.CreateRotationX(-MathF.PI / 2), 1, false);
    scene.AddInstance("attribute", "tangent-sphere", material.Id, Matrix4x4.CreateTranslation(-1.13f, 1, 0), 2);
    scene.AddInstance("derivative", "sphere", material.Id, Matrix4x4.CreateTranslation(1.13f, 1, 0), 3);
    if (plates)
    {
        scene.AddMesh(plate).AddMaterial(cutout).AddMaterial(blend);
        scene.AddInstance("mask", "plate", "cutout", Matrix4x4.CreateScale(1.4f) * Matrix4x4.CreateTranslation(0, .75f, 1.52f), 4);
        scene.AddInstance("blend", "plate", "blend", Matrix4x4.CreateScale(1.2f) * Matrix4x4.CreateTranslation(.75f, .9f, 2.1f), 5, false);
    }
    return scene.BuildFrame(new("standardPbr", new string('0', 64), "capture", GameFormat.Hash("capture"),
        GameFormat.Hash("maps"), 0, 1, 1), "view", shadowEnabled: true).WithEnvironment(environment, background);
}

string Shader(string name) => Path.Combine(shaders, name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
    Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var extent = new RenderPipelineSettings(width, height, width, height);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
var job = new RenderAuthoringJob(cooker);
using var probe = job.CreateSession(paths, new(320, 180, 320, 180), effects);
var artist = new RenderShaderBuilder(RenderShaderKind.Material);
var graph = artist.Graph;
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
glsl.BindResource("normalTex", artist.Texture("normalTex", normal));
var authored = artist.BuildSurface("glslPbr", glsl.CompileLitMaterial("""
    uniform sampler2D normalTex;
    void main() {
        vec2 mapUv = vUv * 3.0;
        vec3 detail = texture(normalTex, mapUv).xyz * 2.0 - 1.0;
        vec3 n = normalize(vNormal);
        vec3 position = vWorldPosition.xyz;
        vec3 dx = dFdx(position);
        vec3 dy = dFdy(position);
        vec2 uvDx = dFdx(mapUv);
        vec2 uvDy = dFdy(mapUv);
        vec3 dyPerp = cross(dy, n);
        vec3 dxPerp = cross(n, dx);
        vec3 t = dyPerp * uvDx.x + dxPerp * uvDy.x;
        vec3 b = dyPerp * uvDx.y + dxPerp * uvDy.y;
        float greatest = max(dot(t, t), dot(b, b));
        float orientation = dot(cross(dx, dy), n) < 0.0 ? -1.0 : 1.0;
        materialWorldNormal = n;
        if (greatest > 1e-20) {
            vec3 mappedNormal = ((t * detail.x * 0.3 - b * detail.y * 0.3)
                * (orientation / sqrt(greatest))) + n * detail.z;
            if (dot(mappedNormal, mappedNormal) > 0.0) materialWorldNormal = normalize(mappedNormal);
        }
        materialBaseColor = vec3(0.27, 0.48, 0.76);
        materialMetallic = 0.35;
        materialRoughness = 0.43;
    }
    """));
var build = job.Build(composer =>
{
    composer.Material("glslPbr", authored);
    composer.SetToneMap(ToneMapOperator.AcesFilmic, 1);
    return composer.Forward("geometry", "world", "view").Color;
}, RenderTargetProfile.WindowsLight, probe.Capabilities);
if (!build.Succeeded) throw new InvalidOperationException(string.Join("\n", build.Diagnostics.Select(d => d.Message)));
var materialPackage = probe.MaterialPackage;
probe.Dispose();
using var renderer = new ForwardRenderer(paths with { MaterialPackage = materialPackage, MaterialPrograms = build.MaterialPrograms },
    extent, effects with { ColorPipeline = build.RequirePlan() }, gpuPresentation: true);

void Save(string name, PipelineFrameCapture capture)
{
    using var file = File.Create(Path.Combine(output, name + ".ppm"));
    file.Write(Encoding.ASCII.GetBytes($"P6\n{capture.OutputWidth} {capture.OutputHeight}\n255\n"));
    byte[] rgb = new byte[capture.OutputWidth * capture.OutputHeight * 3];
    for (int i = 0; i < rgb.Length / 3; i++) capture.ColorRgba.AsSpan(i * 4, 3).CopyTo(rgb.AsSpan(i * 3, 3));
    file.Write(rgb);
}

var initial = Build(surface, 0, true).ToForwardFrameInput();
var edit = new RenderSceneBuilder().AddMaterial(surface);
foreach (var (invalid, expected) in new[]
{
    (maps with { Normal = new(normal, new(Vector2.Zero, Vector2.One, TexCoord: 1)) }, "MATERIAL_TEXTURE_UV_SET"),
    (maps with { Normal = new(baseImage) }, "MATERIAL_PBR_MAP_COLOR_SPACE")
})
{
    long revision = edit.Revision;
    var refusal = edit.TryEdit(revision, staged => staged.SetMaterial(surface.Id, surface with { PbrMaps = invalid }));
    if (refusal.Applied || refusal.Diagnostics.Single().Code != expected || edit.Revision != revision)
        throw new InvalidOperationException($"Missed invalid candidate: {expected}.");
    Console.WriteLine($"{expected} preserved revision {revision}: {refusal.Diagnostics.Single().Message}");
}
var captured = renderer.CapturePipeline(initial);
Save("wide", captured);
for (int step = 1; step <= 12; step++)
{
    var frame = renderer.CapturePipeline(Build(surface, step, true).ToForwardFrameInput());
    if (step is 4 or 8 or 12) Save(step == 12 ? "near" : "move-" + step, frame);
}
var saved = RenderSceneDocument.FromScene(initial.Scene, shadowEnabled: true);
var restored = RenderSceneDocumentJson.Parse(saved.CanonicalJson);
if (saved.JsonSchemaVersion != 11 || restored.CanonicalJson != saved.CanonicalJson)
    throw new InvalidOperationException("Standard material maps and tangents did not round-trip.");
var restoredScene = restored.ToForwardScene() with { Environment = environment, EnvironmentBackground = background };
if (!renderer.CapturePipeline(initial with { Scene = restoredScene }).ColorRgba.AsSpan().SequenceEqual(captured.ColorRgba))
    throw new InvalidOperationException("Restored Forward image differs.");
Save("glsl-normal", renderer.CapturePipeline(Build(surface with
    { PbrMaps = null, BaseTexture = null, ProgramBinding = authored.MaterialBinding("glslPbr") }, 5, false).ToForwardFrameInput()));

foreach (var (name, material) in new[] { ("without-maps", surface with { PbrMaps = null, BaseTexture = null }), ("mapped", surface) })
{
    var frame = Build(material, 0, false).ToForwardFrameInput();
    var timings = new List<double>();
    for (int i = 0; i < 20; i++)
    {
        var capture = renderer.CapturePipeline(frame);
        if (i >= 4 && capture.PassTimings.Single(p => p.PassId == "forward-pass").GpuMilliseconds is { } time) timings.Add(time);
        if (i == 0) Save(name, capture);
    }
    timings.Sort();
    if (timings.Count != 0)
        Console.WriteLine(FormattableString.Invariant($"{name} count={timings.Count} medianMs={timings[timings.Count / 2]:F4} p95Ms={timings[(int)Math.Ceiling(timings.Count * .95) - 1]:F4}"));
}
renderer.Dispose();
Console.WriteLine(renderer.Resources());
if (renderer.Resources().Live != 0 || renderer.Resources().AllocationBytes != 0)
    throw new InvalidOperationException("GPU resources remain live.");
