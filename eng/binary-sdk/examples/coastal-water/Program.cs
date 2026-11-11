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
var ocean = CoastalWaterParts.CreateOcean(); var scene = CoastalWaterParts.Scene(ocean, 2);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(result, "cook"));
var job = new RenderAuthoringJob(cooker); var session = job.CreateSession(basePaths, settings, effects);
OceanFftTemporalFieldComposition? waves = null; WaterFoamComposition? foam = null;
byte[] owned;
try
{
    var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
        c => CoastalWaterParts.Compose(c, ocean, (w, f) => { waves = w; foam = f; }), RenderTargetProfile.WindowsDeferred);
    if (!applied.Applied) throw new InvalidOperationException(string.Join("; ", applied.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    if (waves is null || foam is null) throw new InvalidOperationException("COASTAL_ANIMATION_BINDING_MISSING");
    for (int frameIndex = 0; frameIndex < 8; frameIndex++)
    {
        float time = frameIndex / 60f;
        job.SetParameters(session, session.Revision, waves.TimePassId, waves.WithTime(time));
        job.SetParameters(session, session.Revision, foam.PassId, foam.WithTime(time));
        session.Draw(scene.ToForwardFrameInput());
    }
    var caustics=session.ReadPipelineTensor("user-buffer-caustic-field");
    var samples=caustics.Where((_,index)=>index%4==0).ToArray();
    Console.WriteLine($"Caustics enhancement: min={samples.Min():G6}, max={samples.Max():G6}, mean={samples.Average():G6}, nonzero={samples.Count(value=>value>0)} / {samples.Length}");
    owned = job.SaveCurrent(session);
    Console.WriteLine($"Cooked shader products: {cooker.CookCount}");
}
finally
{
    session.Dispose();
    Console.WriteLine($"Released: live={session.Resources().Live}, allocation={session.Resources().AllocationBytes}");
}
using var display = DevelopmentPipelinePackage.Load(owned).CreateGpuPresentationRenderer();
try
{
    // Owned-pipeline restore starts History cold. Advance its clocks on this renderer,
    // rather than assuming the earlier development session's foam survives the restore.
    for(int i=0;i<=300;i++)
    {
        float time=i/30f;
        display.SetColorUniforms("user-"+waves!.TimePassId,waves.WithTime(time).Uniforms);
        display.SetColorUniforms(foam!.PassId,foam.WithTime(time).Uniforms);
        display.DrawComposition(CoastalWaterParts.Scene(ocean,2),"world");
        if(i==11)
        {
            var early=display.CaptureComposition(CoastalWaterParts.Scene(ocean,2),"world");
            Png.Write(Path.Combine(result,"coast-early.png"),early.ColorRgba,early.OutputWidth,early.OutputHeight);
        }
    }
    foreach (int view in new[] { 1, 2, 3 })
    {
        var frame = display.CaptureComposition(CoastalWaterParts.Scene(ocean, view), "world");
        Png.Write(Path.Combine(result, $"coast-view{view}.png"), frame.ColorRgba, frame.OutputWidth, frame.OutputHeight);
        if(view==2) foreach(var timing in frame.PassTimings)
            Console.WriteLine($"pass={timing.PassId} gpuMs={timing.GpuMilliseconds} cpuRecordMs={timing.CpuRecordMilliseconds}");
    }
    var foamField=display.ReadPipelineTensor(foam!.Field.ResourceId);
    var foamValues=foamField.Where((_,index)=>index%4==0).ToArray();
    Console.WriteLine($"Foam after 10s: nonfinite={foamField.Count(value=>!float.IsFinite(value))}, mean={foamValues.Average():G6}, max={foamValues.Max():G6}");
    for(int i=0;i<5;i++)
    {
        float time=(301+i)/30f;
        display.SetColorUniforms("user-"+waves!.TimePassId,waves.WithTime(time).Uniforms);
        display.SetColorUniforms(foam!.PassId,foam.WithTime(time).Uniforms);
        var frame = display.CaptureComposition(CoastalWaterParts.Scene(ocean, 2, i*.2f), "world");
        Png.Write(Path.Combine(result, $"coast-move{i}.png"), frame.ColorRgba, frame.OutputWidth, frame.OutputHeight);
    }
}
finally
{
    display.Dispose();
    Console.WriteLine($"Display released: live={display.Resources().Live}, allocation={display.Resources().AllocationBytes}");
}
