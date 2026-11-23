using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Core.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length is < 2 or > 3)
    throw new ArgumentException("Usage: <SDK folder> <new output folder> [capture|perf|furnace]");
string sdk = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
string Shader(string name) => Path.Combine(sdk, "shaders", name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
    Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var budget = new RenderBudgetPolicy(nativeBytes: 384 * 1024 * 1024, inputBytes: 24 * 1024 * 1024);
var options = new EnvironmentCookOptions(SpecularSize: 256);
string hdr = Path.Combine(output, "studio.hdr");
StudioHdr.Write(hdr);
var source = EnvironmentImageCooker.Load(hdr, budget);
string cache = Path.Combine(output, "environment-cache");
var watch = Stopwatch.StartNew();
var cooked = EnvironmentLighting.Cook(source, options, budget, cache);
Console.WriteLine(FormattableString.Invariant($"cook256Ms={watch.Elapsed.TotalMilliseconds:F2} hash={cooked.Lighting.ContentSha256}"));
var cached = EnvironmentLighting.Cook(source, options, budget, cache);
if (cooked.CacheHit || !cached.CacheHit || cooked.Lighting.ContentSha256 != cached.Lighting.ContentSha256)
    throw new InvalidOperationException("Environment cook cache mismatch.");
var environment = new ForwardEnvironment(cooked.Lighting);
var background = new ForwardEnvironmentBackground(cooked.Lighting.SpecularCube, Intensity: .8f);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "shaders"));
var job = new RenderAuthoringJob(cooker);
const int width = 512, height = 288;
var size = new RenderPipelineSettings(width, height, width, height);
RenderColor Compose(RenderAuthoringComposer composer)
{
    composer.Resources.UseDeviceBudget(budget);
    composer.SetToneMap(ToneMapOperator.AcesFilmic, 1);
    return composer.Forward("geometry", "world", "view").Color;
}
var camera = Camera(new(0, .4f, 10), new(0, .4f, 0));
if (args.Length == 3 && args[2] == "furnace")
{
    using var furnaceSession = job.CreateSession(paths, size, effects);
    var white = new TextureCubeAsset(1, Enumerable.Range(0, 6).Select(_ => new float[] { 1, 1, 1, 1 }).ToArray());
    var whiteLighting = EnvironmentLighting.Cook(white, new(SpecularSize: 32)).Lighting;
    var furnaceScene = Scene(camera, includeFox: false, furnace: true).WithEnvironment(new(whiteLighting));
    var result = job.TryApply(furnaceSession, furnaceSession.Revision, furnaceScene, "world", size, effects, composer =>
    {
        composer.Resources.UseDeviceBudget(budget);
        composer.SetToneMap(ToneMapOperator.None, StudioFurnace.Exposure);
        return composer.Forward("geometry", "world", "view").Color;
    }, RenderTargetProfile.WindowsLight);
    if (!result.Applied) throw new InvalidOperationException(string.Join("\n", result.Diagnostics.Select(d => d.Message)));
    var furnaceCapture = result.Application!.Frame!;
    Save("furnace", furnaceCapture);
    StudioFurnace.Verify(furnaceCapture, camera);
    furnaceSession.Dispose();
    VerifyResources(furnaceSession.Resources());
    return;
}
var frame = Scene(camera, includeFox: true);
var studio = frame.WithEnvironment(environment, background);
if (args.Length == 3 && args[2] == "perf")
{
    using var probe = job.CreateSession(paths, size, effects);
    var plan = job.Build(Compose, RenderTargetProfile.WindowsLight, probe.Capabilities).RequirePlan();
    probe.Dispose();
    using var renderer = new ForwardRenderer(paths, new(1920, 1080, 1920, 1080), effects with { ColorPipeline = plan }, gpuPresentation: true);
    Console.WriteLine(renderer.DeviceInfo);
    var measure = Scene(camera, includeFox: false);
    foreach (var (name, view) in new[] { ("off", measure), ("on", measure.WithEnvironment(environment)) })
    {
        var input = view.ToForwardFrameInput();
        var samples = new List<double>();
        for (int i = 0; i < 20; i++)
        {
            var capture = renderer.CapturePipeline(input);
            var stamp = capture.PassTimings.Single(p => p.PassId == "forward-pass");
            if (i >= 4 && stamp.GpuMilliseconds is { } ms) samples.Add(ms);
        }
        samples.Sort();
        Console.WriteLine(FormattableString.Invariant($"gpuForward {name} count={samples.Count} medianMs={samples[samples.Count / 2]:F4} p95Ms={samples[(int)Math.Ceiling(samples.Count * .95) - 1]:F4} cubeBytes={renderer.EnvironmentCubeAllocationBytes}"));
    }
    renderer.Dispose();
    Console.WriteLine(renderer.Resources());
    return;
}

using var session = job.CreateSession(paths, size, effects);
PipelineApplyResult Apply(RenderSceneFrame next, Func<RenderAuthoringComposer, RenderColor>? compose = null)
{
    var build = job.Build(compose ?? Compose, RenderTargetProfile.WindowsLight, session.Capabilities);
    if (!build.Succeeded) throw new InvalidOperationException(string.Join("\n", build.Diagnostics.Select(d => d.Message)));
    return session.TryApplyAuthoring(session.Revision, build.RequirePlan(), size, effects, next, "world", build.MaterialPrograms);
}

var initial = Apply(studio);
if (!initial.Applied) throw new InvalidOperationException(string.Join("\n", initial.AuthoringDiagnostics.Select(d => d.Message)));
Save("studio", initial.Frame!);
Save("compare", session.Capture(Scene(camera, includeFox: false).WithEnvironment(environment, background).ToForwardFrameInput()));
var mid = studio.WithCamera(Camera(new(1.1f, .4f, 7.8f), new(1.1f, .4f, 0)));
Save("studio-mid", session.Capture(mid.ToForwardFrameInput()));
var near = studio.WithCamera(Camera(new(2.6f, .4f, 5.2f), new(2.6f, .4f, 0)));
Save("studio-near", session.Capture(near.ToForwardFrameInput()));
var blurred = studio.WithEnvironment(environment, background with { Blurriness = .5f });
Save("studio-blur", session.Capture(blurred.ToForwardFrameInput()));
var blending = new RenderSceneBuilder(budget).AddMesh(ForwardGeometry.Quad())
    .AddCamera("view", Camera(new(0, 0, 4), Vector3.Zero));
var alphaTexture = new Texture2DAsset(2, 2,
    [255,255,255,255, 255,255,255,0, 255,255,255,0, 255,255,255,255]);
blending.AddMaterial(new ForwardMaterial("mask", new(1, .4f, .18f, 1), 0, .45f,
    [255,255,255,255], GameFormat.Hash("studio-environment-mask"), "Studio.Mask")
    { AlphaCutoff = .5f, BaseTexture = alphaTexture });
blending.AddMaterial(new ForwardMaterial("alpha", new(.18f, .6f, 1, .5f), 1, .25f,
    [255,255,255,255], GameFormat.Hash("studio-environment-alpha"), "Studio.Alpha")
    { Blend = ForwardMaterialBlend.AlphaBlend, EnvironmentIntensity = .5f });
blending.AddInstance("mask", "quad", "mask", Matrix4x4.CreateTranslation(-.6f, 0, 0), 1);
blending.AddInstance("alpha", "quad", "alpha", Matrix4x4.CreateTranslation(.6f, 0, 0), 2, castShadow: false);
Save("studio-alpha", session.Capture(Frame(blending, true).WithEnvironment(environment, background).ToForwardFrameInput()));
_ = session.Capture(studio.ToForwardFrameInput());

var atmosphere = new AtmosphereModel(new() { SunDirection = Vector3.Normalize(new(.2f, .4f, .9f)), SolarIrradiance = new(12) });
var sky = AtmosphereSky.Create(atmosphere);
var skyLighting = EnvironmentLighting.Cook(sky.Radiance, new(SpecularSize: 32), budget).Lighting;
var skyScene = Scene(Camera(new(0, .4f, 4), new(0, .4f, 0)), includeFox: false, singleSphere: true)
    .WithEnvironment(new(skyLighting));
RenderColor Atmosphere(RenderAuthoringComposer composer)
{
    composer.Resources.UseDeviceBudget(budget);
    composer.SetToneMap(ToneMapOperator.AcesFilmic, 1);
    var view = composer.Forward("geometry", "world", "view");
    return AtmosphereSkyAuthoring.Build(composer, view, view.Color, "studioAtmosphere", sky).Output;
}
var conflict = Apply(skyScene.WithEnvironment(new(skyLighting), background), Atmosphere);
if (conflict.Applied || conflict.Code != "ENVIRONMENT_BACKGROUND_ATMOSPHERE_CONFLICT")
    throw new InvalidOperationException($"Unexpected atmosphere conflict result: {conflict.Code}");
var afterConflict = session.Capture(studio.ToForwardFrameInput());
if (!afterConflict.ColorRgba.AsSpan().SequenceEqual(initial.Frame!.ColorRgba))
    throw new InvalidOperationException("Previous picture changed after background candidate was rejected.");
var skyResult = Apply(skyScene, Atmosphere);
if (!skyResult.Applied) throw new InvalidOperationException($"Atmosphere apply failed: {skyResult.Code}");
Save("atmosphere", skyResult.Frame!);

StudioHdr.Write(hdr, changed: true);
var changed = EnvironmentLighting.Cook(EnvironmentImageCooker.Load(hdr, budget), options, budget, cache);
var changedFrame = frame.WithEnvironment(new(changed.Lighting), background with { Cube = changed.Lighting.SpecularCube });
var replacement = Apply(changedFrame);
if (!replacement.Applied || replacement.Frame!.ColorRgba.AsSpan().SequenceEqual(initial.Frame!.ColorRgba))
    throw new InvalidOperationException("HDR replacement did not produce a new picture.");
Save("studio-reloaded", replacement.Frame!);
File.WriteAllBytes(hdr, "#?RADIANCE\n"u8.ToArray());
Expect("ENVIRONMENT_HDR_HEADER", () => EnvironmentImageCooker.Load(hdr, budget));
var retained = session.Capture(changedFrame.ToForwardFrameInput());
if (!retained.ColorRgba.AsSpan().SequenceEqual(replacement.Frame!.ColorRgba))
    throw new InvalidOperationException("Previous picture changed after HDR parse failure.");
Expect("ENVIRONMENT_HDR_RLE_TRUNCATED", () => EnvironmentImageCooker.ReadRadiance(
    "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 4 +X 8\n\u0002\u0002\u0000\u0008"u8));
Expect("ENVIRONMENT_HDR_NONFINITE", () => EnvironmentImageCooker.ReadRadiance(
    "#?RADIANCE\nEXPOSURE=NaN\nFORMAT=32-bit_rle_rgbe\n\n-Y 4 +X 8\n"u8));
Expect("ENVIRONMENT_IMAGE_SIZE", () => EnvironmentImageCooker.ReadRadiance(
    "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 8192 +X 16384\n"u8));
Expect("ENVIRONMENT_EXR_UNSUPPORTED", () => EnvironmentImageCooker.Load(Path.ChangeExtension(hdr, ".exr")));
StudioHdr.Write(hdr);

var graphEnvironment = EnvironmentLighting.Cook(source);
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var surface = shader.MaterialSurface();
var material = shader.BuildSurface("studioEnvironmentGraph", surface with
{
    LightingRadiance = MaterialEnvironment.Radiance(graphEnvironment, shader, surface)
});
var legacy = EnvironmentLighting.Bake(new TextureCubeAsset(1,
    Enumerable.Range(0, 6).Select(_ => new float[] { 1, 1, 1, 1 }).ToArray()));
Expect("ENVIRONMENT_FILTERED_COOK_REQUIRED", () => MaterialEnvironment.Radiance(new EnvironmentCookResult(legacy, false), shader, surface));
var graphResult = Apply(Scene(camera, includeFox: false, graphMaterial: material)
    .WithEnvironment(null, new(graphEnvironment.Lighting.SpecularCube, Intensity: .8f)), composer =>
{
    composer.Material("studioGraph", material);
    return Compose(composer);
});
if (!graphResult.Applied)
    throw new InvalidOperationException(graphResult.Code + "\n" + string.Join("\n", graphResult.AuthoringDiagnostics.Select(d => d.Message)));
Save("studio-graph", graphResult.Frame!);
session.Dispose();
VerifyResources(session.Resources());

static ForwardCamera Camera(Vector3 eye, Vector3 target)
{
    var view = ForwardCamera.Create(eye, target, new(3, 6, 4), Vector3.Zero);
    var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9, .1f, 100);
    projection.M22 = -projection.M22;
    return view with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = 0, LightIntensity = 0 };
}

RenderSceneFrame Scene(ForwardCamera view, bool includeFox, bool singleSphere = false, bool furnace = false,
    RenderShaderDefinition? graphMaterial = null)
{
    var scene = new RenderSceneBuilder(budget).AddMesh(Sphere()).AddCamera("view", view);
    if (singleSphere)
    {
        scene.CreateOpaqueMaterial("metal", new(.83f, .66f, .4f, 1), 1, .12f);
        scene.AddInstance("metal", "sphere", "metal", Matrix4x4.CreateScale(1.2f), 1, castShadow: false);
    }
    else
    {
        for (int metal = furnace ? 1 : 0; metal < 2; metal++)
        for (int column = 0; column < 6; column++)
        {
            string id = $"sphere-{metal}-{column}";
            scene.CreateOpaqueMaterial(id, furnace ? Vector4.One : new(.83f, .66f, .4f, 1), metal, Math.Max(.045f, column / 5f));
            if (graphMaterial is not null) scene.BindMaterialProgram(id, graphMaterial.MaterialBinding("studioGraph"));
            scene.AddInstance(id, "sphere", id, Matrix4x4.CreateScale(.68f) *
                Matrix4x4.CreateTranslation((column - 2.5f) * 1.62f, metal == 0 ? 1.15f : -.45f, 0), (uint)(1 + metal * 6 + column), castShadow: false);
        }
    }
    if (!includeFox) return Frame(scene);
    var asset = GltfSceneImporter.ImportFile(Path.Combine(sdk, "templates", "scene-animation-mixer", "Content", "Fox.glb"),
        new(IncludeSkinsAndAnimations: true));
    using var fox = GltfAnimatedInstance.Register(asset, scene, "fox",
        Matrix4x4.CreateScale(.022f) * Matrix4x4.CreateRotationY(.6f) * Matrix4x4.CreateTranslation(0, -2.15f, 0), firstObjectId: 100);
    return Frame(scene);
}

static ForwardMesh Sphere()
{
    const int rows = 32, columns = 48;
    var vertices = new List<ForwardVertex>();
    var triangles = new List<uint>();
    for (int y = 0; y <= rows; y++)
    for (int x = 0; x <= columns; x++)
    {
        float phi = MathF.PI * y / rows, theta = 2 * MathF.PI * x / columns;
        var normal = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
        vertices.Add(new(normal, normal, new((float)x / columns, (float)y / rows)));
    }
    for (uint y = 0; y < rows; y++)
    for (uint x = 0; x < columns; x++)
    {
        uint a = y * (columns + 1) + x, b = a + columns + 1;
        if (y != 0) triangles.AddRange([a, b, a + 1]);
        if (y != rows - 1) triangles.AddRange([a + 1, b, b + 1]);
    }
    return new("sphere", vertices.ToArray(), triangles.ToArray(), GameFormat.Hash("studio-uv-sphere"), "Scene.Sphere");
}

static RenderSceneFrame Frame(RenderSceneBuilder scene, bool shadows = false)
    => scene.BuildFrame(new("studio", new string('0', 64), "capture", GameFormat.Hash("capture"), GameFormat.Hash("studio-assets"), 0, 1, 1),
        "view", shadowEnabled: shadows);

void Save(string filename, PipelineFrameCapture frame)
{
    using var file = File.Create(Path.Combine(output, filename + ".ppm"));
    file.Write(Encoding.ASCII.GetBytes($"P6\n{frame.OutputWidth} {frame.OutputHeight}\n255\n"));
    for (int i = 0; i < frame.ColorRgba.Length; i += 4) file.Write(frame.ColorRgba.AsSpan(i, 3));
    Console.WriteLine($"{filename} sha256={Convert.ToHexStringLower(SHA256.HashData(frame.ColorRgba))}");
}

static void Expect(string code, Action action)
{
    try { action(); }
    catch (RenderContractException error) when (error.Code == code) { Console.WriteLine(code); return; }
    catch (AssetImportException error) when (error.Code == code) { Console.WriteLine(code); return; }
    throw new InvalidOperationException($"Expected {code}.");
}

static void VerifyResources(ForwardNativeResources resources)
{
    if (resources.Live != 0 || resources.AllocationBytes != 0 || resources.Created != resources.Destroyed)
        throw new InvalidOperationException("GPU resources were not released.");
    Console.WriteLine(resources);
}
