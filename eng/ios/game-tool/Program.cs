using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.LanternTrail;
using Samples.Scene;

string root = Path.GetFullPath(args[0]), shaders = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
if (Directory.Exists(output)) throw new IOException("OUTPUT_EXISTS: " + output);
Directory.CreateDirectory(output);

// The game's own plan (glow material, tint, bloom, tone map, FXAA), compiled here because an iPhone never compiles shaders.
string S(string name) => Path.Combine(shaders, name);
var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"));
var settings = new RenderPipelineSettings(512, 288, 512, 288, BloomThreshold: .8f, BloomIntensity: .3f);
var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
var game = new TrailGame(); var scene = new TrailScene(game.State, new string('0', 64)); var look = TrailLook.Day;
var plan = TrailLook.BuildPlan(RenderFeatureBindings.Empty.With(TrailLook.Input, look));
var input = scene.Bind(game.Capture(), look, game.World.Save()).ToForwardFrameInput();
byte[] package;
using (var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook")))
{
    var job = new RenderAuthoringJob(cooker);
    using var session = job.CreateSession(paths, settings, effects);
    var applied = job.TryApply(session, session.Revision, plan, settings, effects, input);
    if (!applied.Applied) throw new Exception(string.Join("; ", applied.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    package = DevelopmentPipelinePackage.Create(session.MaterialPackage!, null, settings with { RenderWidth = 256, RenderHeight = 144, OutputWidth = 256, OutputHeight = 144 },
        paths, effects.EffectsCompute, session.ExportColorPipeline(), session.MaterialPrograms);
}
Directory.Delete(Path.Combine(output, "cook"), true);
File.WriteAllBytes(Path.Combine(output, "trail.dpv"), package);
foreach (var (width, height) in new[] { (1920, 1080), (2868, 1320) })
{
    using var renderer = DevelopmentPipelinePackage.Load(package).CreateGpuPresentationRenderer(width, height);
    var sized = scene.Bind(game.Capture(), look, game.World.Save(), aspect: width == 1920 ? null : (float)width / height).ToForwardFrameInput();
    var image = renderer.CapturePipeline(sized);
    Png.Write(Path.Combine(output, $"first-{width}.png"), image.ColorRgba, image.OutputWidth, image.OutputHeight);
    for (int n = 0; n < 8; n++) image = renderer.CapturePipeline(sized);
    foreach (var pass in image.PassTimings) Console.WriteLine($"  {pass.PassId} gpu {pass.GpuMilliseconds:F2} ms");
    Console.WriteLine($"PIPELINE {width}x{height} color {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image.ColorRgba))[..12]}");
}
Console.WriteLine($"PACKAGE {package.Length} bytes");

// The output device: play, pause, resume, drop what is queued, and give everything back.
File.WriteAllBytes(Path.Combine(output, "music.wav"), AudioAssets.Music()); File.WriteAllBytes(Path.Combine(output, "effect.wav"), AudioAssets.Effect());
var mixer = new AudioMixer(); mixer.AddBus("music", 60); mixer.AddBus("sfx", 60);
var cache = new AssetCache(output, Path.Combine(output, "cache"), new(64 * 1024 * 1024, 64 * 1024 * 1024));
var music = Engine.Assets.WaveAudioImport.ImportCached(cache, "music.wav").Clip; var effect = Engine.Assets.WaveAudioImport.ImportCached(cache, "effect.wav").Clip;
var audio = new WindowsAudioOutput(mixer);
mixer.Play(music, new(Loop: true, Bus: "music")); mixer.Play(effect, new(Bus: "sfx"));
// A Mac that has been silent can take more than a second to start its output device; the measured time begins with the first sound.
var start = System.Diagnostics.Stopwatch.StartNew(); while (audio.Observation().PlayedFrames == 0 && start.ElapsedMilliseconds < 5000) Thread.Sleep(5);
long started = start.ElapsedMilliseconds; Thread.Sleep(1200);
long playing = audio.Observation().PlayedFrames;
audio.Pause(); Thread.Sleep(150); long paused = audio.Observation().PlayedFrames; Thread.Sleep(400); long still = audio.Observation().PlayedFrames;
audio.Resume(); Thread.Sleep(600); long resumed = audio.Observation().PlayedFrames;
audio.StopAndFlush(); long flushed = audio.Observation().PlayedFrames; int pending = audio.Observation().QueuedBlocks;
mixer.Play(effect, new(Bus: "sfx")); bool drained = audio.Drain(); long afterDrain = audio.Observation().PlayedFrames;
audio.Dispose(); var end = audio.Observation();
Console.WriteLine($"AUDIO start {started} ms played {playing} paused {paused}/{still} resumed {resumed} flushed {flushed} drained {drained} {afterDrain} end {end.Status} blocks {end.SubmittedBlocks}={end.CompletedBlocks}+{end.CancelledBlocks} handles {end.HandlesOpened}/{end.HandlesClosed} memory {end.Allocations}/{end.Frees} prepared {end.Prepared}/{end.Unprepared} fault {end.Fault}");
bool good = playing is > 38000 and < 60000 && paused == still && resumed > paused + 15000 && flushed >= resumed && pending == 0 && drained && afterDrain > flushed && end.Status == "closed"
    && end.SubmittedBlocks == end.CompletedBlocks + end.CancelledBlocks && end.HandlesOpened == end.HandlesClosed && end.Allocations == end.Frees && end.Prepared == end.Unprepared && end.Fault is null;
if (!good) Console.WriteLine(started >= 5000 ? "AUDIO_NO_START: the output device of this Mac played nothing for 5 s" : "AUDIO_CHECK: a value in the AUDIO line above is out of range");
Console.WriteLine(good ? "GAME_TOOL PASS" : "GAME_TOOL FAIL"); return good ? 0 : 1;
