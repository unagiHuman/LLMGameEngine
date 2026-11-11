using Engine.Rendering;
using Engine.Rendering.Vulkan;
using SdkExamples;
using Samples.Scene;

// Copy this program, CoastalWaterParts.cs and Png.cs into a generated scene-window game.
// The SDK root contains both the fixed shaders and the development Cook tool root.
if (args.Length != 2) throw new ArgumentException("Pass the SDK root and a new output directory.");
string sdk = Path.GetFullPath(args[0]), result = Path.GetFullPath(args[1]);
string Shader(string name) => Path.Combine(sdk, "shaders", name);
if (!File.Exists(Shader("geometry-validate.comp.spv")))
{
    Console.Error.WriteLine("COASTAL_SDK_GEOMETRY_VALIDATOR_MISSING: SDK shaders/geometry-validate.comp.spv is required for FFT compute geometry.");
    Environment.ExitCode = 1;
    return;
}
Engine.Gameplay.GameFormat.NewDirectory(result);
var basePaths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("forward.frag.spv"),
    Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var settings = new RenderPipelineSettings();
var ocean = CoastalWaterParts.CreateOcean(); var scene = CoastalWaterParts.Scene(ocean, false);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(result, "cook"));
var job = new RenderAuthoringJob(cooker); var session = job.CreateSession(basePaths, settings, effects);
OceanFftComposition? waves = null; WaterFoamComposition? foam = null;
try
{
    var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
        c => CoastalWaterParts.Compose(c, ocean, (w, f) => { waves = w; foam = f; }), RenderTargetProfile.WindowsDeferred);
    if (!applied.Applied) throw new InvalidOperationException(string.Join("; ", applied.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    if (waves is null || foam is null) throw new InvalidOperationException("COASTAL_ANIMATION_BINDING_MISSING");
    for (int frameIndex = 0; frameIndex < 32; frameIndex++)
    {
        float time = frameIndex / 60f;
        job.SetParameters(session, session.Revision, waves.TimePassId, waves.WithTime(time));
        job.SetParameters(session, session.Revision, foam.PassId, foam.WithTime(time));
        session.Draw(scene.ToForwardFrameInput());
        if (frameIndex is 0 or 15)
        {
            var sample = session.Capture(CoastalWaterParts.Scene(ocean, true).ToForwardFrameInput());
            Png.Write(Path.Combine(result, frameIndex == 0 ? "coast-near-start.png" : "coast-near-middle.png"), sample.ColorRgba, settings.OutputWidth, settings.OutputHeight);
        }
    }
    foreach (bool near in new[] { false, true })
    {
        var frame = session.Capture(CoastalWaterParts.Scene(ocean, near).ToForwardFrameInput());
        Png.Write(Path.Combine(result, near ? "coast-near.png" : "coast-far.png"), frame.ColorRgba, settings.OutputWidth, settings.OutputHeight);
    }
    Console.WriteLine($"Cooked shader products: {cooker.CookCount}");
}
finally
{
    session.Dispose();
    Console.WriteLine($"Released: live={session.Resources().Live}, allocation={session.Resources().AllocationBytes}");
}
