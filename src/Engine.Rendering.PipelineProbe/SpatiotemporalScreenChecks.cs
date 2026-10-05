using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly ScreenSpaceEffectsOptions IntegratedOptions=new(256L*1024*1024){ReflectionThickness=.08f};
    private static RenderColor IntegratedCompose(RenderAuthoringComposer c,Action<ScreenSpaceEffectsComposition> capture,ScreenSpaceEffectsOptions? options=null)
    {
        c.Material("plane",TemporalEffectsMaterial());c.Material("target",SfxMaterial(target:true));
        var screen=ScreenSpaceEffectsAuthoring.Build(c,c.Forward("scene","world","view"),"screen",options??IntegratedOptions);
        capture(screen);return screen.Output;
    }
    private static int ScreenIntegratedRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false,present=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(args[i]=="--present"){present=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||(gpu||present)&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            if(!gpu&&!present)throw new RenderContractException("SCREEN_INTEGRATION_REQUIRES_GPU");
            var shaders=options["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(TemporalWidth,TemporalHeight,TemporalWidth,TemporalHeight);
            var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
            try
            {
                var fixture=new TemporalEffectsFixture(report.BuildHash);ScreenSpaceEffectsComposition? screen=null;
                var applied=job.TryApply(session,session.Revision,fixture.Frame(0),"world",settings,effects,c=>IntegratedCompose(c,s=>screen=s),RenderTargetProfile.WindowsLight);
                if(applied.Application?.PreviousTeardown is{} old)report.Teardowns.Add(old);if(applied.Application?.CandidateTeardown is{} candidate)report.Teardowns.Add(candidate);
                Check("integrated-public-candidate",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");
                var declaration=screen!;var plan=applied.Build!.RequirePlan();
                Check("integrated-public-producers",declaration.Passes.Count==12&&plan.InspectHistory().Length==4&&plan.StorageBufferBudget==IntegratedOptions.StorageBufferBudget&&plan.InspectBuffers().Length==8,"All raw/spatial/resolved producers and typed parameters are available; no internal effect branch.");
                using(var renderer=new ForwardRenderer(paths with{MaterialPackage=session.MaterialPackage,MaterialPrograms=applied.Build.MaterialPrograms},settings,effects with{ColorPipeline=plan}))
                {try{IntegratedFrames(renderer,fixture,report);}finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}}
                long revision=session.Revision;var states=session.InspectColorHistory();var pixels=session.ReadColorHistory("screen-ao-history");var motion=session.InspectRenderMotion()!;
                var rejected=job.TryApply(session,revision,fixture.Frame(15),"world",settings,effects,c=>IntegratedCompose(c,_=>{},IntegratedOptions with{AmbientOcclusionHistoryWeight=1.1f}),RenderTargetProfile.WindowsLight);
                Check("integrated-invalid-candidate-preserves-warm",!rejected.Applied&&session.Revision==revision&&session.ReadColorHistory("screen-ao-history").SequenceEqual(pixels)&&session.InspectRenderMotion()!.Frames==motion.Frames&&session.InspectColorHistory().Select(h=>(h.Frames,h.ReadBuffer)).SequenceEqual(states.Select(h=>(h.Frames,h.ReadBuffer))),string.Join(",",rejected.Diagnostics.Select(d=>d.Code)));
                var parameter=declaration.Passes["ao-resolved"];int cooks=cooker.CookCount;long allocations=session.Resources().Created;
                job.SetParameters(session,session.Revision,parameter.Id,parameter.Definition.WithParameter(parameter.Parameters["weight"],.7f));
                Check("integrated-value-change-no-cook",cooker.CookCount==cooks&&session.Resources().Created==allocations,"Weight update keeps compiled products and native resources.");
                var save=Stopwatch.StartNew();var bytes=job.SaveCurrent(session);double milliseconds=save.Elapsed.TotalMilliseconds;string packagePath=Path.Combine(output,"integrated.dpv");File.WriteAllBytes(packagePath,bytes);
                var package=DevelopmentPipelinePackage.Load(bytes);
                Check("integrated-owned-budget",bytes.Length<=DevelopmentPipelinePackage.MaximumBytes&&package.ColorPipeline!.InspectHistory().Length==4,"Owned 16/4/3-level spatial+temporal closure: "+bytes.Length+" bytes, unchanged save limits.");
                Check("integrated-current-values",package.ColorPipeline!.Inspect().Single(p=>p.Id==parameter.Id).Uniforms["weight"][0]==.7f,"Current weight is saved without GPU cache pixels.");
                byte[] cold;
                using(var restored=package.CreateRenderer())
                {
                    cold=restored.CaptureComposition(new TemporalEffectsFixture(report.BuildHash,true).Frame(0),"world").ColorRgba;
                    Check("integrated-owned-cold",restored.InspectColorHistory().All(h=>h.Frames==1)&&restored.InspectRenderMotion() is{ReprojectionValid:false},"A new renderer reconstructs products cold.");
                    restored.Dispose();report.Teardowns.Add(restored.Resources());
                }
                var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
                foreach(var arg in new[]{"screen-integrated-restore","--package",packagePath,"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(arg);
                using(var child=Process.Start(start)!){var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());Check("integrated-separate-pid-cold",child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(cold),"Separate PID has identical cold pixels from owned products.");}
                File.WriteAllText(Path.Combine(output,"package-size.json"),"{\"savedBytes\":"+bytes.Length+",\"expandedBytes\":"+System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4))+",\"saveMilliseconds\":"+milliseconds.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"}");
                session.Dispose();report.Teardowns.Add(session.Resources());
                if(present)
                {
                    var performanceFixture=new TemporalEffectsFixture(report.BuildHash,true);int tick=0;
                    var camera=SfxCamera();var projection=Matrix4x4.CreateOrthographic(3f*16/9,3,.1f,10);projection.M22=-projection.M22;
                    camera=camera with{ViewProjection=Matrix4x4.CreateLookAt(camera.Eye,Vector3.Zero,Vector3.UnitY)*projection};
                    var measured=GpuSharingProbe.Performance(packagePath,Path.Combine(output,"present1080"),()=>performanceFixture.Frame(++tick,camera:camera).ToForwardFrameInput(),milliseconds,"screen");
                    Check("integrated-1080-present",measured.Status=="passed"&&measured.Present is{Width:1920,Height:1080,ImageReadbackBytes:0,CpuImageTransferBytes:0},"Measured "+measured.PresentPerSecond+" actual Present/s; GPU "+measured.PipelineGpu!.Mean+" ms. Short 2s+6s scope.");
                }
                Check("integrated-normal-resources",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"Normal candidate/session/restore renderers reclaimed.");report.GpuStatus="passed";report.Status="passed";
            }
            finally{session.Dispose();if(!report.Teardowns.Any(t=>t==session.Resources()))report.Teardowns.Add(session.Resources());}
        }
        catch(Exception e){report.Failure=e.GetType().Name+": "+e.Message;Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static void IntegratedFrames(ForwardRenderer session,TemporalEffectsFixture fixture,PipelineReport report)
    {
        var previous=fixture.Frame(0).ToForwardFrameInput();session.CapturePipelineDevelopment(previous);
        float[] Tensor(string role,bool color=false)=>session.ReadPipelineTensor((color?"user-color-screen-":"user-buffer-screen-")+role);
        var oldGuide=Tensor("guide");var oldIds=Tensor("identity");var oldAo=Tensor("ao-resolved");var oldReflection=Tensor("reflection-resolved",true);
        Close("integrated-cold-spatial-ao",Tensor("ao-spatial"),oldAo);Close("integrated-cold-spatial-reflection",Tensor("reflection-spatial",true),oldReflection);
        var initialAo=Tensor("ao-raw");var initialReflection=Tensor("reflection-raw",true);int occluded=initialAo.Where((_,i)=>i%4==0).Count(v=>v<.995f),hits=initialReflection.Where((_,i)=>i%4==3).Count(v=>v>0);
        Check("integrated-real-current-signals",occluded>0&&hits>0,"Real AO occluded pixels="+occluded+", SSR hit pixels="+hits+". Fixture explicitly declares thickness0.08.");
        for(int step=1;step<=3;step++)
        {
            var camera=step==1?SfxCamera():CameraJitter.ApplyPixels(SfxCamera(),new(.25f,-.3f),TemporalWidth,TemporalHeight);
            var current=fixture.Frame(step,step==3?1.8f:step==2?.58f:.5f,camera).ToForwardFrameInput();var capture=session.CapturePipelineDevelopment(current);
            var guide=Tensor("guide");var ids=Tensor("identity");var rawAo=Tensor("ao-raw");var rawReflection=Tensor("reflection-raw",true);var spatialAo=Tensor("ao-spatial");var spatialReflection=Tensor("reflection-spatial",true);
            Close("integrated-spatial-ao-independent-"+step,QualityFilterOracle(rawAo,guide,ids,camera,false,IntegratedOptions.SpatialDepthTolerance,TemporalWidth,TemporalHeight),spatialAo);
            Close("integrated-spatial-reflection-independent-"+step,QualityFilterOracle(rawReflection,guide,ids,camera,true,IntegratedOptions.SpatialDepthTolerance,TemporalWidth,TemporalHeight),spatialReflection);
            var expected=TemporalEffectsOracle(guide,ids,spatialAo,spatialReflection,oldGuide,oldIds,oldAo,oldReflection,TemporalMotionOracle(current,previous,capture.Depth,capture.ObjectIds));
            var resolvedAo=Tensor("ao-resolved");var resolvedReflection=Tensor("reflection-resolved",true);
            Close("integrated-temporal-ao-independent-"+step,expected.Ao,resolvedAo);Close("integrated-temporal-reflection-independent-"+step,expected.Reflection,resolvedReflection);
            Check("integrated-matching-history-"+step,expected.Accepted>100,"Same-donor Surface + Motion accepts "+expected.Accepted+" pixels.");
            Check("integrated-stores-completed-frame-"+step,session.ReadColorHistory("screen-guide-history").SequenceEqual(guide)&&session.ReadColorHistory("screen-identity-history").SequenceEqual(ids)&&session.ReadColorHistory("screen-ao-history").SequenceEqual(resolvedAo)&&session.ReadColorHistory("screen-reflection-history").SequenceEqual(resolvedReflection),"All four stores have current guide/ID and resolved signals.");
            Check("integrated-current-miss-"+step,Enumerable.Range(0,rawReflection.Length/4).Where(i=>rawReflection[i*4+3]==0).All(i=>resolvedReflection.AsSpan(i*4,4).SequenceEqual(new float[4])),"Neither spatial nor temporal fills a current SSR miss.");
            Check("integrated-composite-alpha-"+step,session.ReadPipelineTensor("extracted").Where((_,i)=>i%4==3).SequenceEqual(Tensor("composite",true).Where((_,i)=>i%4==3)),"Typed composite preserves source alpha.");
            previous=current;oldGuide=guide;oldIds=ids;oldAo=resolvedAo;oldReflection=resolvedReflection;
        }
        var replacement=previous with{Binding=previous.Binding with{Tick=4},Scene=previous.Scene with{Instances=previous.Scene.Instances.Select(i=>i.ObjectId==0x80000000u?i with{MotionIdentity=i.MotionIdentity+"-replacement"}:i).ToArray()}};
        var replaced=session.CapturePipelineDevelopment(replacement);var decision=TemporalEffectsOracle(Tensor("guide"),Tensor("identity"),Tensor("ao-spatial"),Tensor("reflection-spatial",true),oldGuide,oldIds,oldAo,oldReflection,TemporalMotionOracle(replacement,previous,replaced.Depth,replaced.ObjectIds));
        Check("integrated-registration-motion-rejected",Enumerable.Range(0,replaced.ObjectIds.Length).Where(i=>replaced.ObjectIds[i]==0x80000000u).All(i=>decision.Decision[i*4+2]==0),"New registration with same uint ID cannot borrow old pose/history.");
        Close("integrated-registration-ao",decision.Ao,Tensor("ao-resolved"));
        var cut=replacement with{Binding=replacement.Binding with{Tick=5},TemporalResetReason="camera-cut"};session.CapturePipelineDevelopment(cut);
        Close("integrated-cut-spatial-ao",Tensor("ao-spatial"),Tensor("ao-resolved"));Close("integrated-cut-spatial-reflection",Tensor("reflection-spatial",true),Tensor("reflection-resolved",true));
        Check("integrated-cut-all-history",session.InspectColorHistory().All(h=>h.Frames==1)&&session.InspectRenderMotion() is{Frames:1,ReprojectionValid:false},"Common reset starts every signal and Motion cold.");
        var previewInput=cut with{Binding=cut.Binding with{Tick=6},TemporalResetReason=null};var preview=session.CapturePipelineDevelopmentPreview(previewInput);var state=session.InspectColorHistory();long frames=session.InspectRenderMotion()!.Frames;
        Check("integrated-preview-diagnostic-no-advance",session.CapturePipelineDevelopment(previewInput).ColorRgba.SequenceEqual(preview.ColorRgba)&&session.InspectRenderMotion()!.Frames==frames&&session.InspectColorHistory().Select(h=>(h.Frames,h.ReadBuffer)).SequenceEqual(state.Select(h=>(h.Frames,h.ReadBuffer))),"Full diagnostic copies retained preview without applying effects again.");
        long created=session.Resources().Created;var draw=session.DrawPipeline(previewInput with{Binding=previewInput.Binding with{Tick=7}});
        Check("integrated-steady-gpu-only",draw.ColorRgba.Length==0&&session.LastReadbackObservation()!.Copies.Length==0&&session.Resources().Created==created,"Steady draw has no diagnostic image readback or new native resources.");
    }
    private static int ScreenIntegratedRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--package"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();var frame=renderer.CaptureComposition(new TemporalEffectsFixture(args[5],true).Frame(0),"world");File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
