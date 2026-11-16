using Engine.Rendering;
using Engine.Rendering.Vulkan;
using SdkExamples;
using Samples.Scene;

// Copy this program, CoastalWaterParts.cs, CoastalFoamDetail.cs and Png.cs into a generated scene-window game.
// The SDK root contains both the fixed shaders and the development Cook tool root.
try
{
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
OceanFftTemporalFieldComposition? waves = null; WaterCoastComposition? shore = null; WaterSurfaceComposition? water = null; RenderShaderParameter<ShaderFloat>? detailTime = null;
DevelopmentPipelinePackage? saved = null;
byte[]? referenceFrame = null;
try
{
    var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
        c => CoastalWaterParts.Compose(c, ocean, (w, s, v, t) => { waves = w; shore = s; water = v; detailTime = t; }), RenderTargetProfile.WindowsDeferred);
    if (!applied.Applied) throw new InvalidOperationException(string.Join("; ", applied.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    if (waves is null || shore is null || water is null || detailTime is null) throw new InvalidOperationException("COASTAL_ANIMATION_BINDING_MISSING");
    for (int frameIndex = 0; frameIndex < 8; frameIndex++)
    {
        float time = frameIndex / 60f;
        job.SetParameters(session, session.Revision, waves.TimePassId, waves.WithTime(time));
        job.SetParameters(session, session.Revision, shore.Foam.PassId, shore.WithTime(time));
        job.SetParameters(session, session.Revision, water.SignalPassId, water.SignalShader.WithParameter(detailTime, time));
        session.Draw(scene.ToForwardFrameInput());
    }
    // A same-clock capture from the actual development session, separate from
    // the 1920x1080 presentation renderer used for the distance review.
    var developmentFrame = session.Capture(scene.ToForwardFrameInput());
    referenceFrame = developmentFrame.ColorRgba;
    Png.Write(Path.Combine(result, "development-session.png"), developmentFrame.ColorRgba,
        developmentFrame.OutputWidth, developmentFrame.OutputHeight);
    var caustics=session.ReadPipelineTensor("user-buffer-caustic-field");
    var samples=caustics.Where((_,index)=>index%4==0).ToArray();
    Console.WriteLine($"Caustics enhancement: min={samples.Min():G6}, max={samples.Max():G6}, mean={samples.Average():G6}, nonzero={samples.Count(value=>value>0)} / {samples.Length}");
    // The explicit DeviceBudget selects DPV7; the legacy 512 KiB limit is unchanged.
    const long archiveBudget = 32L * 1024 * 1024;
    var archive = job.SaveCurrent(session);
    string archivePath = Path.Combine(result,"pipeline.dpv"); File.WriteAllBytes(archivePath,archive);
    saved = RenderPipelineArchive.Load(RenderPipelineArchive.Read(archivePath,archiveBudget),archiveBudget);
    Console.WriteLine($"Saved and restored {archive.Length} bytes; magic={System.Text.Encoding.ASCII.GetString(archive,0,4)}");
    Console.WriteLine($"Cooked shader products: {cooker.CookCount}");
}
finally
{
    session.Dispose();
    Console.WriteLine($"Released: live={session.Resources().Live}, allocation={session.Resources().AllocationBytes}");
}
using var restored = saved!.CreateRenderer();
try
{
    for(int i=0;i<8;i++) {
        float time=i/60f;
        restored.SetColorUniforms("user-"+waves!.TimePassId,waves.WithTime(time).Uniforms);
        restored.SetColorUniforms(shore!.Foam.PassId,shore.WithTime(time).Uniforms);
        restored.SetColorUniforms("user-"+water!.SignalPassId,water.SignalShader.WithParameter(detailTime!,time).Uniforms);
        restored.DrawComposition(scene,"world");
    }
    var restoredFrame=restored.CaptureComposition(scene,"world");
    if(!restoredFrame.ColorRgba.SequenceEqual(referenceFrame!)) throw new InvalidOperationException("COASTAL_RESTORE_IMAGE_MISMATCH");
    Console.WriteLine("Restored development capture matches");
}
finally { restored.Dispose(); Console.WriteLine($"Restored released: live={restored.Resources().Live}, allocation={restored.Resources().AllocationBytes}"); }
using var display = saved.CreateGpuPresentationRenderer();
try
{
    // A new renderer starts History cold. Advance its clocks on this renderer,
    // rather than assuming the earlier development session's foam survives.
    using var timeline = new StreamWriter(Path.Combine(result, "foam-timeline.csv"));
    timeline.WriteLine("seconds,nonfinite,foamMin,foamMax,foamMean,foamGe098,total,wetMin,wetMax,wetMean,foamA,wetA,foamB,wetB,foamC,wetC");
    for(int i=0;i<=1800;i++)
    {
        float time=i/30f;
        display.SetColorUniforms("user-"+waves!.TimePassId,waves.WithTime(time).Uniforms);
        display.SetColorUniforms(shore!.Foam.PassId,shore.WithTime(time).Uniforms);
        display.SetColorUniforms("user-"+water!.SignalPassId,water.SignalShader.WithParameter(detailTime!,time).Uniforms);
        display.DrawComposition(CoastalWaterParts.Scene(ocean,2),"world");
        if(i%30==0)
        {
            var field=display.ReadPipelineTensor(shore!.Field.ResourceId);
            var samples=field.Where((_,index)=>index%4==0).ToArray();
            var wet=field.Where((_,index)=>index%4==2).ToArray();
            // Cell centres in the local field: A=(-12,-15), B=(-12,0), C=(-12,15).
            int Cell(float x,float z) => ((int)((z-CoastalWaterParts.CoastOrigin.Z)/CoastalWaterParts.CoastSize.Y*CoastalWaterParts.CoastResolution)*CoastalWaterParts.CoastResolution
                +(int)((x-CoastalWaterParts.CoastOrigin.X)/CoastalWaterParts.CoastSize.X*CoastalWaterParts.CoastResolution));
            int a=Cell(-12,-15),b=Cell(-12,0),c=Cell(-12,15);
            timeline.WriteLine($"{time},{field.Count(v=>!float.IsFinite(v))},{samples.Min():R},{samples.Max():R},{samples.Average():R},{samples.Count(v=>v>=.98f)},{samples.Length},{wet.Min():R},{wet.Max():R},{wet.Average():R},{samples[a]:R},{wet[a]:R},{samples[b]:R},{wet[b]:R},{samples[c]:R},{wet[c]:R}");
            if(i==150 || i==300 || i==600)
            {
                using var histogram = new StreamWriter(Path.Combine(result, $"foam-histogram-{time:00}.csv"));
                histogram.WriteLine("minInclusive,maxExclusive,count");
                for(int bin=0;bin<10;bin++) histogram.WriteLine($"{bin/10f:R},{(bin+1)/10f:R},{samples.Count(v=>v>=bin/10f && (bin==9?v<=1:v<(bin+1)/10f))}");
            }
        }
        if(i==150 || i==300 || i==600)
            foreach(int view in new[]{1,2,9,3})
            {
                var frame=display.CaptureComposition(CoastalWaterParts.Scene(ocean,view),"world");
                Png.Write(Path.Combine(result,$"after-view{view}-t{time:00}.png"),frame.ColorRgba,frame.OutputWidth,frame.OutputHeight);
                if(i==600 && (view==2 || view==9)) {
                    const int width=640,height=360; int left=640,top=360; var crop=new byte[width*height*4];
                    for(int y=0;y<height;y++) Buffer.BlockCopy(frame.ColorRgba,((top+y)*frame.OutputWidth+left)*4,crop,y*width*4,width*4);
                    Png.Write(Path.Combine(result,$"crop-view{view}-t20.png"),crop,width,height);
                }
                if(i==600 && view==2) foreach(var timing in frame.PassTimings)
                    Console.WriteLine($"pass={timing.PassId} gpuMs={timing.GpuMilliseconds} cpuRecordMs={timing.CpuRecordMilliseconds}");
            }
        if(i>=570 && i<=630 && i%15==0)
        {
            var frame=display.CaptureComposition(CoastalWaterParts.Scene(ocean,9),"world");
            Png.Write(Path.Combine(result,$"after-drying-{i:D4}.png"),frame.ColorRgba,frame.OutputWidth,frame.OutputHeight);
        }
        if(i==600) foreach(int step in new[]{1,2,3,4,5})
        {
            var frame=display.CaptureComposition(CoastalWaterParts.Scene(ocean,2,step*.2f),"world");
            Png.Write(Path.Combine(result,$"after-move-{step}.png"),frame.ColorRgba,frame.OutputWidth,frame.OutputHeight);
        }
        if(i>=600 && i<=1800 && i%150==0) {
            var frame=display.CaptureComposition(CoastalWaterParts.Scene(ocean,2),"world");
            Png.Write(Path.Combine(result,$"drying-view2-t{time:00}.png"),frame.ColorRgba,frame.OutputWidth,frame.OutputHeight);
        }
    }
}
finally
{
    display.Dispose();
    Console.WriteLine($"Display released: live={display.Resources().Live}, allocation={display.Resources().AllocationBytes}");
}
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}
