using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using static CoastScene;

if (args.Length != 4 || args[0] is not ("capture" or "stats" or "stats-no-post-depth"))
    throw new ArgumentException("Pass capture, stats or stats-no-post-depth, the source root, the cooked shader directory and a new output directory.");
string root = Path.GetFullPath(args[1]);
string shaders = Path.GetFullPath(args[2]);
string output = Path.GetFullPath(args[3]);
if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Choose a new output directory.");
Directory.CreateDirectory(output);
bool timing = args[0] is "stats" or "stats-no-post-depth";

using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
var postModule = new PostModule("coast");
var vertex = MaterialModule.BuildWaterVertex();
var water = cooker.CookMaterial(MaterialModule.BuildWater(vertex), vertex).Package;
var sand = cooker.CookMaterial(MaterialModule.BuildSand()).Package;
var postProgram = args[0] == "stats-no-post-depth" ? PostModule.BuildDepthTimingControl() : postModule.BuildShader();
var post = cooker.Cook(postProgram, RenderShaderKind.Color).Package;
var composition = AuthorShaderComposition.Create(shaders, new(Shader("forward.vert.spv"), Shader("forward.frag.spv"),
    Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json")) { MaterialPackage = MaterialShaderPackage.Load(Shader("material-default/package.json")) },
    null, post, null, builder => postModule.ConfigureTargets(builder, program => cooker.Cook(program, RenderShaderKind.Compute).Package),
    [new("water", water), new("sand", sand)]);

if (timing) Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY", Path.Combine(output, "profile"));
using var renderer = ForwardRenderer.CreatePipeline(composition.Forward, new(Width, Height, Width, Height),
    composition.Pipeline, gpuPresentation: true);
Console.WriteLine(renderer.DeviceInfo);
var scene = new RenderSceneBuilder();
Describe(scene);
scene.AddCamera("main", Camera((float)Width / Height));
string identity = composition.Pipeline.ColorPipeline!.Composition!.Identity;
string stateHash = Convert.ToHexStringLower(SHA256.HashData("coast"u8));
var input = scene.BuildFrameInAuthorOrder(new("glsl-targets-coast", identity, "coast", stateHash, identity, 0, 1, 1),
    "main", shadowEnabled: false).ToForwardFrameInput();
var newWaves = Replacement();
long skyExecutions = 0;

if (timing) Measure();
else Capture();
renderer.Dispose();
if (renderer.Resources() is not { Live: 0, AllocationBytes: 0, Poisoned: false })
    throw new InvalidOperationException("GPU resources remained after teardown.");
Console.WriteLine("live=0 allocationBytes=0");

string Shader(string name) => Path.Combine(shaders, name);

ForwardFrameInput Update(long frame)
{
    composition.BeginFrameValues();
    composition.QueueShaderValue("foam", "phase", ShaderValueType.Float, new(Phase(frame), 0, 0, 0));
    if (frame == 0) composition.QueueMaterialShaderValue("water", "waveHeight", ShaderValueType.Float, new(WaveHeight, 0, 0, 0));
    if (frame == SunChange) composition.QueueShaderValue("sky", "sunDirection", ShaderValueType.Float3, new(MovedSun, 0));
    if (frame == WaveChange)
    {
        long before = Stopwatch.GetTimestamp();
        renderer.ReplaceDataTexture("waveField", newWaves);
        Console.WriteLine(FormattableString.Invariant($"WAVE_REPLACEMENT frame={frame} bytes={newWaves.Length * sizeof(float)} cpuMs={Stopwatch.GetElapsedTime(before).TotalMilliseconds:F6}"));
    }
    return composition.ApplyFrameValues(renderer, frame, input with { Binding = input.Binding with { Tick = checked((int)frame) } });
}

void CheckSky(long frame)
{
    var sky = renderer.InspectComputeReuse().Single(value => value.PassId == "user-sky");
    long executions = sky.Executions - skyExecutions;
    long expected = frame is 0 or SunChange ? 1 : 0;
    if (executions != expected) throw new InvalidOperationException($"Sky bake at frame {frame}: expected {expected}, got {executions} ({sky.LastReason}).");
    skyExecutions = sky.Executions;
    if (frame is 0 or 1 or FirstImage or SecondImage or WaveChange or SunChange - 1 or SunChange or SunChange + 1 or LastImage)
        Console.WriteLine($"SKY frame={frame} runs={executions} total={skyExecutions} reason={sky.LastReason}");
}

void Capture()
{
    for (int frame = 0; frame <= LastImage; frame++)
    {
        var value = Update(frame);
        if (frame is FirstImage or SecondImage or LastImage)
        {
            var image = renderer.CapturePipeline(value);
            Samples.Scene.Png.Write(Path.Combine(output, $"frame-{frame:D3}.png"), image.ColorRgba, image.OutputWidth, image.OutputHeight);
        }
        else renderer.DrawPipeline(value);
        if (frame == 0) composition.ValidateInitial(renderer);
        CheckSky(frame);
        var history = renderer.InspectColorHistory().Single();
        if (history.Frames != frame + 1)
            throw new InvalidOperationException($"Foam history discontinuity at frame {frame}: {history.Frames}");
    }
}

void Measure()
{
    using var window = new GameWindow(new InputActionMap([new("exit", InputSource.Keyboard, "escape")]),
        new("GLSL targets coast", Width, Height));
    using var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate);
    if (!renderer.IsGpuProfilingEnabled) throw new InvalidOperationException("Producer GPU profile is required.");
    var clock = Stopwatch.StartNew();
    var duration = TimeSpan.FromSeconds(30);
    int frame = 0;
    while (clock.Elapsed < duration)
    {
        window.PumpEvents();
        if (!window.IsOpen) throw new InvalidOperationException("Window closed before GPU timing finished.");
        _ = presenter.Present(Update(frame));
        CheckSky(frame++);
    }
    var elapsed = clock.Elapsed.TotalSeconds;
    var observation = presenter.Observation();
    if (observation.PresentCount != frame || observation.ImageReadbackBytes != 0 || observation.CpuImageTransferBytes != 0 ||
        observation.PresentMode != "IMMEDIATE" || frame <= LastImage || skyExecutions != 2)
        throw new InvalidOperationException("Expected 30 seconds of Immediate GPU presentation, the scheduled updates and zero image readback.");
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"STATS frames={frame} seconds={elapsed:F6} meanFrameMs={1000 * elapsed / frame:F3} present={observation.PresentMode}"));
}
