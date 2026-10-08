using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderSceneFrame ScreenPerformanceScene(string hash,bool owned=false)
    {
        var camera=SfxCamera();var projection=Matrix4x4.CreateOrthographic(3f*16/9,3,.1f,10);projection.M22=-projection.M22;
        return QualityScene(hash,owned:owned,camera:camera with{ViewProjection=Matrix4x4.CreateLookAt(camera.Eye,Vector3.Zero,Vector3.UnitY)*projection},targetDepth:-.4f);
    }
    private static RenderColor ScreenPerformanceCompose(RenderAuthoringComposer c,bool effects,QualityDefinitions definitions)
    {
        c.Material("plane",QualityMaterial());c.Material("target",SfxMaterial(target:true));
        var scene=c.Forward("scene","world","view");if(!effects)return scene.Color;
        c.Resources.StorageBudget(256L*1024*1024);
        var levels=ScreenDepthHierarchyAuthoring.BuildRender(c,"hiz",scene.Depth,3);
        definitions.Levels=levels;
        var guide=c.Resources.StorageBuffer("guide",RenderBufferExtent.Render);
        var ids=c.Resources.StorageBuffer("identity",RenderBufferExtent.Render);
        var gb=new RenderShaderBuilder(RenderShaderKind.Compute);var guv=gb.Graph.Input<ShaderFloat2>("uv");
        c.Compute("guide",guide,gb.Build("guide",TemporalScreenSpaceEffects.SurfaceGuideRecord(gb.Graph,gb.Graph.SampleDepth(gb.Depth("depth",scene.Depth),guv),gb.Graph.SampleNormal(gb.Normal("normal",scene.Normal),guv))));
        var ib=new RenderShaderBuilder(RenderShaderKind.Compute);
        c.Compute("identity",ids,ib.Build("identity",RenderMotionShader.SurfaceIdentity(ib.Graph,ib.Motion("motion",scene.Motion),ib.Graph.Input<ShaderFloat2>("uv"))));
        var rawAo=c.Resources.StorageBuffer("ao-raw",RenderBufferExtent.Render);
        var ao=new RenderShaderBuilder(RenderShaderKind.Compute);var ag=ao.Graph;var auv=ag.Input<ShaderFloat2>("uv");
        var visibility=ScreenSpaceAmbientOcclusion.Visibility(ag,ao.Depth("depth",scene.Depth),ao.Normal("normal",scene.Normal),ao.Uniform("radius",.8f).Expression,ao.Uniform("bias",.02f).Expression,16);
        c.Compute("ao-raw",rawAo,ao.Build("aoRaw",TemporalScreenSpaceEffects.AmbientOcclusionRecord(ag,visibility,ag.Sample(ao.Buffer("guide",guide,TextureFilter.Nearest),auv,ag.Constant(0f)))));
        var ssr=new RenderShaderBuilder();var g=ssr.Graph;
        var hit=ScreenSpaceReflectionQuality.TraceRefined(g,ssr.Color("source",scene.Color,TextureFilter.Nearest),ssr.Depth("depth",scene.Depth),ssr.Normal("normal",scene.Normal),ssr.Roughness("rough",scene.Roughness),
            ssr.Uniform("distance",2.4f).Expression,ssr.Uniform("thickness",.02f).Expression,ssr.Uniform("maxRoughness",.5f).Expression,16,4,ScreenDepthHierarchyAuthoring.BindRender(ssr,"hiz",levels[2],2));
        var rawSsr=c.Color("reflection-raw",scene.Color,ssr.Build("refinedReflection",TemporalScreenSpaceEffects.ReflectionRecord(g,hit)));
        var filteredAo=c.Resources.StorageBuffer("ao-filtered",RenderBufferExtent.Render);
        var af=new RenderShaderBuilder(RenderShaderKind.Compute);
        c.Compute("ao-filtered",filteredAo,af.Build("spatialAo",ScreenSpaceDenoise.AmbientOcclusion(af.Graph,af.Buffer("signal",rawAo,TextureFilter.Nearest),af.Buffer("guide",guide,TextureFilter.Nearest),af.Buffer("identity",ids,TextureFilter.Nearest),af.Uniform("depthTolerance",.06f).Expression,af.Uniform("normalCos",.9f).Expression)));
        var rf=new RenderShaderBuilder();
        var filteredSsr=c.Color("reflection-filtered",rawSsr,rf.Build("spatialReflection",ScreenSpaceDenoise.Reflection(rf.Graph,rf.Color("signal",rawSsr,TextureFilter.Nearest),rf.Buffer("guide",guide,TextureFilter.Nearest),rf.Buffer("identity",ids,TextureFilter.Nearest),rf.Uniform("depthTolerance",.06f).Expression,rf.Uniform("normalCos",.9f).Expression)));
        var final=new RenderShaderBuilder();var fg=final.Graph;var uv=fg.Input<ShaderFloat2>("uv");var color=fg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var shaded=TemporalScreenSpaceEffects.ApplyAmbientOcclusion(fg,color,fg.Sample(final.Buffer("ao",filteredAo,TextureFilter.Nearest),uv,fg.Constant(0f)),fg.Constant(.6f));
        return c.Color("composite",scene.Color,final.Build("composite",TemporalScreenSpaceEffects.AddReflection(fg,shaded,fg.Sample(final.Color("reflection",filteredSsr,TextureFilter.Nearest),uv,fg.Constant(0f)),fg.Constant(.6f))));
    }
    private static int ScreenPerformanceRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders" or "--legacy-package")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||!options.ContainsKey("--shaders"))return 2;string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new ScreenPerformanceReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        var hash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));report.BuildHash=hash;
        try
        {
            var shaders=Path.GetFullPath(options["--shaders"]);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(16,16,16,16);
            var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            foreach(bool enabled in new[]{false,true})
            {
                string name=enabled?"quality16":"forward";using var session=job.CreateSession(paths,settings,effects);
                var scene=ScreenPerformanceScene(hash);var definitions=new QualityDefinitions();var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ScreenPerformanceCompose(c,enabled,definitions),RenderTargetProfile.WindowsLight);
                Check("performance-build-"+name,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is{}old)report.Teardowns.Add(old);
                if(enabled)
                {
                    RenderRelativePlanChecks(applied.Build!.RequirePlan(),output);
                    _=session.Capture(scene.ToForwardFrameInput());var guide=session.ReadPipelineTensor("user-buffer-guide");
                    DepthHierarchyCompare("relative-gpu-hiz",Enumerable.Range(0,16*16).Select(i=>guide[i*4]).ToArray(),new(16,16),definitions.Levels,session.ReadPipelineTensor);
                }
                var saveClock=Stopwatch.StartNew();byte[] bytes=job.SaveCurrent(session);double saveMs=saveClock.Elapsed.TotalMilliseconds;string packagePath=Path.Combine(output,name+".dpv");File.WriteAllBytes(packagePath,bytes);
                var owned=DevelopmentPipelinePackage.Load(bytes);Check("performance-owned-budget-"+name,bytes.Length<=DevelopmentPipelinePackage.MaximumBytes,"Unchanged 512 KiB compressed, 8 MiB expanded and 1 MiB per-file bounds.");
                if(!enabled&&options.TryGetValue("--legacy-package",out var legacyPath))
                {using var legacy=DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacyPath)).CreateRenderer();Check("performance-old-owned-load",legacy.CaptureComposition(QualityScene(hash,owned:true),"world").ColorRgba.Length==16*16*4,"Previously saved O1 / DPV3 products load without author source or Cook.");legacy.Dispose();report.Teardowns.Add(legacy.Resources());}
                session.Dispose();report.Teardowns.Add(session.Resources());
                var measured=GpuSharingProbe.Performance(packagePath,Path.Combine(output,name),()=>ScreenPerformanceScene(hash,owned:true).ToForwardFrameInput(),saveMs);
                measured.PackageBytes=bytes.Length;measured.ExpandedBytes=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));measured.SaveMilliseconds=saveMs;report.Cases.Add(measured);
            }
            report.Status="passed";
        }
        catch(Exception error){report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,ScreenPerformanceJson.Default.ScreenPerformanceReport)+"\n");Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
}

internal static partial class GpuSharingProbe
{
    internal static GpuPerformanceCase Performance(string packagePath,string output,Func<ForwardFrameInput> input,double saveMilliseconds,string? effectPrefix=null,double measureSeconds=6,bool pipelined=false,int contextCount=3)
    {
        if(!double.IsFinite(measureSeconds)||measureSeconds is <1 or >30)throw new RenderContractException("PERFORMANCE_DURATION");
        if(pipelined&&(contextCount is <2 or >3))throw new RenderContractException("PERFORMANCE_PRESENT_CONTEXT_COUNT");
        Directory.CreateDirectory(output);string profileDirectory=Path.Combine(output,"profiles"),consumerOutput=Path.Combine(output,"consumer");Directory.CreateDirectory(consumerOutput);
        string? previousProfile=Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY");Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",profileDirectory);
        var result=new GpuPerformanceCase{Pipelined=pipelined,PresentContexts=pipelined?contextCount:1,CompletionScope=(pipelined?"Frame RPC duration ends after draw Fence/source release. ":"Frame RPC duration includes the current Present Fence. ")+"PresentPerSecond counts successful QueuePresentKHR calls with observed maintenance1 resource-retirement Fences, including boundary-drain time; it does not prove physical presentation or scanout completion."};ForwardRenderer? renderer=null;Process? child=null;bool closed=false;
        var frames=new List<GpuPerformanceFrame>();var stderr=Task.FromResult("");
        void Require(bool good,string code){if(!good)throw new RenderContractException(code);}
        try
        {
            var payload=File.ReadAllBytes(packagePath);var package=DevelopmentPipelinePackage.Load(payload);result.PayloadSha256=package.PayloadSha256;
            result.PackageBytes=payload.Length;result.ExpandedBytes=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4));result.SaveMilliseconds=saveMilliseconds;
            renderer=package.CreateGpuPresentationRenderer();result.Device=renderer.DeviceInfo;result.Memory=renderer.PipelineMemoryObservation();
            var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));foreach(string arg in new[]{"gpu-share-probe","--consumer","--output",consumerOutput})start.ArgumentList.Add(arg);
            child=Process.Start(start)??throw new IOException("PERFORMANCE_CHILD");stderr=child.StandardError.ReadToEndAsync();result.ConsumerProcessId=child.Id;
            var connection=renderer.ConfigureGpuSharing(child.Id,1920,1080);Write(child.StandardInput,new("connect",Connection:connection,Pipelined:pipelined,ContextCount:contextCount));
            var adopted=Read(child.StandardOutput);Require(adopted.Kind=="handles-adopted"&&adopted.ConnectionId==connection.Id,"PERFORMANCE_HANDLE_ADOPTION");renderer.ConnectionImported(connection.Id);
            var ready=Read(child.StandardOutput);Require(ready.Kind=="ready"&&ready.Resources?.NtHandlesClosed==9&&ready.Observation?.PresentContextCount==(pipelined?contextCount:1),"PERFORMANCE_IMPORT");
            long sequence=0;var overall=Stopwatch.StartNew();var warm=Stopwatch.StartNew();
            void Frame(bool measured,bool capture=false)
            {
                var frameInput=input();long allocationStart=GC.GetAllocatedBytesForCurrentThread();
                long begin=Stopwatch.GetTimestamp();var frame=renderer.DrawSharedGpuFrame(frameInput,++sequence);long drawn=Stopwatch.GetTimestamp();
                long allocated=GC.GetAllocatedBytesForCurrentThread()-allocationStart;
                var readback=renderer.LastReadbackObservation();Require(readback is {HostMappedBytes:0}&&readback.Copies.Length==0,"PERFORMANCE_NORMAL_READBACK");
                Write(child.StandardInput,new("frame",Frame:frame,CaptureDiagnostic:capture,Pipelined:pipelined,ContextCount:contextCount));var presented=Read(child.StandardOutput);long end=Stopwatch.GetTimestamp();
                Require(presented.Kind=="presented"&&presented.Release is{}release&&release.Sequence==sequence&&release.ConnectionId==connection.Id&&release.Slot==frame.Slot&&presented.Resources is{}resources&&resources.Submitted==resources.Completed&&presented.Observation is{}observation&&observation.QueuedPresentCount==sequence&&observation.PresentCount<=sequence&&observation.PendingPresentCount<=(pipelined?contextCount:1)&&(pipelined&&!capture||observation.PresentCount==sequence),"PERFORMANCE_PRESENT");renderer.AcknowledgeSharedGpuRelease(presented.Release!);
                result.Present=presented.Observation;
                if(!capture)Require(presented.Observation!.ImageReadbackBytes==0&&presented.Observation.CpuImageTransferBytes==0,"PERFORMANCE_CONSUMER_IMAGE_TRANSFER");
                else {Require(presented.DiagnosticNonConstant&&presented.Diagnostic is{Captures:1},"PERFORMANCE_DIAGNOSTIC");result.Diagnostic=presented.Diagnostic;result.DiagnosticSha256=presented.DiagnosticSha256;}
                if(measured)frames.Add(new(sequence,overall.Elapsed.TotalMilliseconds,(end-begin)*1000.0/Stopwatch.Frequency,(drawn-begin)*1000.0/Stopwatch.Frequency,(end-drawn)*1000.0/Stopwatch.Frequency){ProducerAllocatedBytes=allocated});
            }
            SharedGpuPresentObservation Drain()
            {
                Write(child.StandardInput,new("drain"));var completed=Read(child.StandardOutput);
                Require(completed.Kind=="drained"&&completed.Observation is{PendingPresentCount:0}&&completed.Observation.PresentCount==sequence&&completed.Observation.QueuedPresentCount==sequence&&completed.Observation.LastCompletedSequence==sequence&&completed.Resources is{}resources&&resources.Submitted==resources.Completed&&resources.Submitted==sequence,"PERFORMANCE_PRESENT_DRAIN");
                var observation=completed.Observation??throw new InvalidOperationException("PERFORMANCE_PRESENT_DRAIN_OBSERVATION");
                result.Present=observation;return observation;
            }
            while(warm.Elapsed.TotalSeconds<2)Frame(false);result.MeasurementStartPresentCount=Drain().PresentCount;result.WarmupFrames=sequence;result.WarmupMilliseconds=warm.Elapsed.TotalMilliseconds;
            var measure=Stopwatch.StartNew();while(measure.Elapsed.TotalSeconds<measureSeconds)Frame(true);result.EnqueueMilliseconds=measure.Elapsed.TotalMilliseconds;
            var drainClock=Stopwatch.StartNew();result.MeasurementPresent=Drain();result.FinalDrainMilliseconds=drainClock.Elapsed.TotalMilliseconds;result.MeasuredMilliseconds=measure.Elapsed.TotalMilliseconds;result.Frames=frames.ToArray();
            result.MeasurementEndPresentCount=result.MeasurementPresent.PresentCount;result.RetiredMeasuredPresents=result.MeasurementEndPresentCount-result.MeasurementStartPresentCount;
            Require(result.RetiredMeasuredPresents==frames.Count,"PERFORMANCE_RETIRED_PRESENT_COUNT");
            result.PresentPerSecond=result.RetiredMeasuredPresents*1000.0/result.MeasuredMilliseconds;result.Frame=GpuPerformanceStats.Create(frames.Select(f=>f.TotalMilliseconds));result.Producer=GpuPerformanceStats.Create(frames.Select(f=>f.ProducerMilliseconds));result.ProtocolAndPresent=GpuPerformanceStats.Create(frames.Select(f=>f.ConsumerAndProtocolMilliseconds));
            Frame(false,true);
            string rawReflectionId=effectPrefix is null?"user-reflection-raw":"user-"+effectPrefix+"-reflection-raw";
            string rawAoId=effectPrefix is null?"user-buffer-ao-raw":"user-buffer-"+effectPrefix+"-ao-raw";
            if(package.ColorPipeline!.Inspect().Any(p=>p.Id==rawReflectionId))
            {
                // Explicit tensor diagnostics are outside the timed region; do not benchmark a
                // reflection-miss-only fixture as a representative hit workload.
                string aoResource=package.ColorPipeline.InspectBuffers().Any(b=>b.Resource==rawAoId&&b.Lifetime==RenderResourceLifetime.FrameTransient)
                    ?"user-buffer-"+(effectPrefix is null?"ao-resolved":effectPrefix+"-ao-resolved"):rawAoId;
                var ao=renderer.ReadPipelineTensor(aoResource);var ssr=renderer.ReadPipelineTensor("user-color-"+(effectPrefix is null?"reflection-raw":effectPrefix+"-reflection-raw"));
                int aoPixels=0,occluded=0,hits=0;float minimum=1,maximumConfidence=0;
                for(int at=0;at<ao.Length;at+=4){if(ao[at+3]>0){aoPixels++;minimum=MathF.Min(minimum,ao[at]);if(ao[at]<.995f)occluded++;}if(ssr[at+3]>0){hits++;maximumConfidence=MathF.Max(maximumConfidence,ssr[at+3]);}}
                result.Signals=new(aoPixels,occluded,minimum,hits,maximumConfidence,((long)ao.Length+ssr.Length)*4){AoResource=aoResource};
                Require(occluded>0&&hits>0,"PERFORMANCE_EFFECT_SIGNAL");
            }
            Write(child.StandardInput,new("close"));var ended=Read(child.StandardOutput);Require(ended.Kind=="closed"&&ended.Resources is{Live:0,AllocationBytes:0}&&ended.Resources.NtHandlesOpened==ended.Resources.NtHandlesClosed,"PERFORMANCE_CONSUMER_RECOVERY");result.ConsumerResources=ended.Resources;
            Require(child.WaitForExit(30_000)&&child.ExitCode==0,"PERFORMANCE_CHILD_EXIT");closed=true;
            renderer.Dispose();result.ProducerResources=renderer.Resources();result.Sharing=renderer.SharedGpuProducerObservation();Require(result.ProducerResources.Live==0&&result.ProducerResources.AllocationBytes==0&&result.Sharing.ExportHandlesOpened==result.Sharing.ExportHandlesClosed&&result.Sharing.ProcessHandlesOpened==result.Sharing.ProcessHandlesClosed&&result.Sharing.OutstandingSlots==0,"PERFORMANCE_PRODUCER_RECOVERY");
            var selected=frames.Select(f=>f.Sequence).ToHashSet();var profiles=File.ReadLines(Path.Combine(profileDirectory,"producer-"+Environment.ProcessId+".ndjson")).Select(line=>JsonSerializer.Deserialize(line,ScreenPerformanceJson.Default.GpuProducerFrameProfile)!).Where(p=>selected.Contains(p.Sequence)).ToArray();
            Require(profiles.Length==frames.Count&&profiles.All(p=>p.Width==1920&&p.Height==1080&&p.Passes.All(t=>t.GpuMilliseconds.HasValue)&&p.Timestamps.All(t=>t.QueryResult==0)),"PERFORMANCE_TIMESTAMPS");
            result.PipelineGpu=GpuPerformanceStats.Create(profiles.Select(p=>p.Passes.Sum(t=>t.GpuMilliseconds!.Value)));
            if(package.Deferred is not null)
            {
                Require(profiles.All(p=>p.DeferredStages.Length>0&&p.GpuStageMilliseconds.HasValue&&p.GpuFrameSpanMilliseconds.HasValue&&p.DeferredStages.All(s=>s.Timestamp.QueryResult==0&&s.Milliseconds.HasValue)),"PERFORMANCE_DEFERRED_TIMESTAMPS");
                result.DeferredGpu=GpuPerformanceStats.Create(profiles.Select(p=>p.GpuStageMilliseconds!.Value));
                result.DeferredFrameSpan=GpuPerformanceStats.Create(profiles.Select(p=>p.GpuFrameSpanMilliseconds!.Value));
            }
            result.Passes=profiles.SelectMany(p=>p.Passes).GroupBy(p=>p.PassId).Select(g=>new GpuPerformancePass(g.Key,GpuPerformanceStats.Create(g.Select(p=>p.GpuMilliseconds!.Value)),GpuPerformanceStats.Create(g.Select(p=>p.CpuRecordMilliseconds)))).ToArray();
            result.Status="passed";
        }
        catch(Exception error){result.Failure=error.GetType().Name+": "+error.Message;throw;}
        finally
        {
            if(child is not null&&!closed){try{child.Kill(true);child.WaitForExit(5000);}catch(InvalidOperationException){} }
            if(renderer is not null){renderer.Dispose();result.ProducerResources=renderer.Resources();result.Sharing=renderer.SharedGpuProducerObservation();}
            File.WriteAllText(Path.Combine(output,"consumer.stderr.log"),stderr.GetAwaiter().GetResult());child?.Dispose();Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",previousProfile);
            File.WriteAllText(Path.Combine(output,"measurement.json"),JsonSerializer.Serialize(result,ScreenPerformanceJson.Default.GpuPerformanceCase)+"\n");
        }
        return result;
    }
}

internal sealed record GpuPerformanceFrame(long Sequence,double CompletionMilliseconds,double TotalMilliseconds,double ProducerMilliseconds,double ConsumerAndProtocolMilliseconds)
{public long ProducerAllocatedBytes{get;init;}}
internal sealed record GpuPerformanceStats(double Mean,double P50,double P95,double Maximum)
{
    internal static GpuPerformanceStats Create(IEnumerable<double> values){var a=values.Order().ToArray();if(a.Length==0)throw new RenderContractException("PERFORMANCE_NO_FRAMES");return new(a.Average(),a[(int)Math.Ceiling(a.Length*.5)-1],a[(int)Math.Ceiling(a.Length*.95)-1],a[^1]);}
}
internal sealed record GpuPerformancePass(string PassId,GpuPerformanceStats Gpu,GpuPerformanceStats CpuRecording);
internal sealed record GpuPerformanceSignals(int AoSurfacePixels,int AoOccludedPixels,float MinimumAoVisibility,int SsrHitPixels,float MaximumReflectionConfidence,long ExplicitTensorReadbackBytes)
{public string AoResource{get;init;}="";}
internal sealed class GpuPerformanceCase
{
    public string Status{get;set;}="failed";public string? Failure{get;set;}public string? PayloadSha256{get;set;}public int PackageBytes{get;set;}public int ExpandedBytes{get;set;}public double SaveMilliseconds{get;set;}
    public VulkanDeviceInfo? Device{get;set;}public int ConsumerProcessId{get;set;}public long WarmupFrames{get;set;}public double WarmupMilliseconds{get;set;}public double MeasuredMilliseconds{get;set;}public double PresentPerSecond{get;set;}
    public bool Pipelined{get;set;}public int PresentContexts{get;set;}public long MeasurementStartPresentCount{get;set;}public long MeasurementEndPresentCount{get;set;}public long RetiredMeasuredPresents{get;set;}public double EnqueueMilliseconds{get;set;}public double FinalDrainMilliseconds{get;set;}public string CompletionScope{get;set;}="";public SharedGpuPresentObservation? MeasurementPresent{get;set;}
    public GpuPerformanceFrame[] Frames{get;set;}=[];public GpuPerformanceStats? Frame{get;set;}public GpuPerformanceStats? Producer{get;set;}public GpuPerformanceStats? ProtocolAndPresent{get;set;}public GpuPerformanceStats? PipelineGpu{get;set;}public GpuPerformanceStats? DeferredGpu{get;set;}public GpuPerformanceStats? DeferredFrameSpan{get;set;}public GpuPerformancePass[] Passes{get;set;}=[];
    public GpuPerformanceSignals? Signals{get;set;}public GpuProfileMemory[] Memory{get;set;}=[];public SharedGpuPresentObservation? Present{get;set;}public SharedGpuDiagnosticObservation? Diagnostic{get;set;}public string? DiagnosticSha256{get;set;}public SharedGpuResources? ConsumerResources{get;set;}public ForwardNativeResources? ProducerResources{get;set;}public SharedGpuProducerObservation? Sharing{get;set;}
}
internal sealed class ScreenPerformanceReport
{
    public string Status{get;set;}="failed";public string? Failure{get;set;}public string Runtime{get;set;}="";public int ProcessId{get;set;}public string BuildHash{get;set;}="";
    public string Composition{get;set;}="full 1920x1080; AO16 samples; SSR16 steps/4 refinement; Hi-Z 3 levels; spatial 3x3 AO/SSR; current-frame only; no inspection-only passes; two opaque quads; target z=-0.4; orthographic 16:9";
    public List<GpuPerformanceCase> Cases{get;set;}=[];public List<ForwardNativeResources> Teardowns{get;set;}=[];public PipelineCheck[] Checks{get;set;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ScreenPerformanceReport))]
[JsonSerializable(typeof(GpuPerformanceCase))]
[JsonSerializable(typeof(GpuProducerFrameProfile))]
internal partial class ScreenPerformanceJson:JsonSerializerContext;
