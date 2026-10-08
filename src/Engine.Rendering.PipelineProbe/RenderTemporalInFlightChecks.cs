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
    private static int RenderTemporalInFlightApiRun()
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try
        {
            var input=Input(Hash("uniform-packet"u8));var source=new float[]{.25f,.5f};
            var values=new Dictionary<string,float[]>{{"value",source}};
            var updates=new[]{new RenderShaderUniformUpdate("user-vertices",values)};
            var packet=new RenderForwardFramePacket(input,17,updates);
            source[0]=float.NaN;values.Clear();updates[0]=new("changed",new Dictionary<string,float[]>());
            var exported=packet.UniformUpdates;exported[0].Values["value"][1]=float.NaN;
            var frame=packet.Export();var vertex=frame.Scene.Meshes[0].Vertices[0];vertex.Position.X=float.NaN;frame.Scene.Meshes[0].Vertices[0]=vertex;
            var owned=packet.UniformUpdates;ForwardFrameValidation.Validate(packet.Export());
            Check("temporal-packet-uniform-ownership",packet.Sequence==17&&owned.Length==1&&owned[0].PassId=="user-vertices"
                &&owned[0].Values["value"].SequenceEqual(new[]{.25f,.5f})&&packet.OwnedUniformUpdates[0].Values["value"].SequenceEqual(new[]{.25f,.5f}),
                "Caller dictionary, source arrays, update list, exported uniforms and exported frame cannot mutate the accepted packet.");
            void ParametersReject(string name,IReadOnlyDictionary<string,float[]> invalid)
            {
                try{_=new RenderForwardFramePacket(Input(Hash("uniform-invalid"u8)),18,[new("user-vertices",invalid)]);}
                catch(RenderContractException error)when(error.Code=="RENDER_THREAD_PARAMETERS"){Check(name,true,error.Code);return;}
                throw new RenderContractException("VERIFY_"+name);
            }
            ParametersReject("temporal-packet-null-map",null!);
            ParametersReject("temporal-packet-null-array",new Dictionary<string,float[]>{{"value",null!}});
            ParametersReject("temporal-packet-key-bound",new Dictionary<string,float[]>{{new string('k',129),[1f]}});
            ParametersReject("temporal-packet-map-bound",Enumerable.Range(0,1025).ToDictionary(i=>"v"+i,_=>new[]{1f}));
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));return report.Status=="passed"?0:1;
    }

    private static int RenderTemporalGuardRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(!options.ContainsKey("--engine-root")||!options.ContainsKey("--shaders")||!options.ContainsKey("--output"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new RenderTemporalGuardReport{ProcessId=Environment.ProcessId,Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        RenderThreadHost? host=null;
        try
        {
            host=new RenderThreadHost();string shaders=options["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var settings=new RenderPipelineSettings(64,48,64,48);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var discovery=host.CreateRendererAsync(new(paths,settings,effects)).GetAwaiter().GetResult();var caps=discovery.Capabilities;
            var retired=discovery.DisposeAsync().GetAwaiter().GetResult();report.Discovery=retired.Resources;
            Check("temporal-guard-discovery-recovered",retired.Resources is{Live:0,AllocationBytes:0}&&retired.Resources.Created==retired.Resources.Destroyed,"Capability discovery retires before the tested GPU2 owner is created.");
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            paths=paths with{MaterialPackage=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),screenData:true).Package};
            var grid=new OceanGridDefinition(4,4,new(2,2),Vector3.Zero);
            var compute=new RenderShaderBuilder(RenderShaderKind.Compute);var g=compute.Graph;var clock=compute.HistoryClockUniform("vertexClock",0f);
            g.RegisterNative(new("guardVertexData",ShaderValueType.Float4,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("t",ShaderValueType.Float)],
                "frac(floor(uv.x*8.0)*0.5)<0.25?float4((floor(floor(uv.x*8.0)*0.5)/3.0-0.5)*2.0,0.0,(floor(uv.y*4.0)/3.0-0.5)*2.0,0.0):float4((t>0.005&&t<0.015)?0.0:1.0,0.0,floor(floor(uv.x*8.0)*0.5)/3.0,floor(uv.y*4.0)/3.0)",[ShaderStage.Compute],["float32"]));
            var shader=compute.Build("guardVertices",g.Call<ShaderFloat4>("guardVertexData",null,ShaderValue.From(g.Input<ShaderFloat2>("uv")),ShaderValue.From(clock.Expression)));
            var light=new RenderGBufferLightingBuilder(RenderGBufferLayout.StandardHalf);
            var lighting=light.BuildRadiance("guardLighting",light.Graph.Rgb(light.Surface.BaseColor),addEmission:false);
            var job=new RenderAuthoringJob(cooker);
            var build=job.Build(c=>
            {
                var v=c.Resources.StorageBuffer("guardVertices",grid.BufferExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
                c.Compute("guardVertices",v,shader);c.Resources.GeometryVertices("guardMesh",v,new(new(-1.1f,-.1f,-1.1f),new(1.1f,.1f,1.1f)));
                var root=c.Deferred("guardGeometry","world","view",lighting,memoryBudget:256L*1024*1024,guideStorage:RenderDeferredGuideStorage.GBufferImage);
                var h=c.Resources.History("trail");var b=new RenderShaderBuilder();var bg=b.Graph;
                var outputColor=c.Color("trail",root.Color,b.Build("guardTrail",bg.Lerp(bg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),bg.Sample(b.History("previous",h),bg.Input<ShaderFloat2>("uv"),bg.Constant(0f)),bg.Constant(.25f))));
                c.Resources.StoreHistory(h,outputColor);return outputColor;
            },RenderTargetProfile.WindowsDeferred,caps,defaultSurface:paths.MaterialPackage!.Fragment);
            var plan=build.RequirePlan();
            var displaySettings=settings with{RenderWidth=1920,RenderHeight=1080,OutputWidth=1920,OutputHeight=1080};
            var renderer=host.CreateRendererAsync(new(paths with{MaterialPrograms=build.MaterialPrograms},displaySettings,effects with{ColorPipeline=plan},gpuPresentation:true,gpuFramesInFlight:2)).GetAwaiter().GetResult();
            var builder=new RenderSceneBuilder().AddMesh(OceanGeometryAuthoring.CreateGeometry(grid,"guardMesh"))
                .AddOpaqueMaterial("guardMaterial",new(.25f,.5f,.75f,1),0,.5f).AddInstance("guardInstance","guardMesh","guardMaterial",Matrix4x4.Identity,1,false)
                .AddCamera("view",ForwardCamera.Create(new(0,2,3),Vector3.Zero,new(-3,8,4),Vector3.Zero));
            var binding=Input(Hash("temporal-guard"u8)).Binding;
            RenderFramePacket Packet(long sequence,float time)=>new(builder.BuildFrame(binding with{Tick=(int)sequence},"view",shadowEnabled:false,instanced:false),"world",sequence,[new("user-guardVertices",shader.WithParameter(clock,time))]);
            GpuSharingProbe.RenderTemporalGuard(host,renderer,Packet,report,output);
            report.Status="passed";
        }
        catch(Exception error){report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally
        {
            if(host is not null){try{host.Dispose();}catch(Exception error){report.HostCloseFailure=error.ToString();}report.Host=host.Inspect();}
        }
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,RenderTemporalGuardJson.Default.RenderTemporalGuardReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    internal static void TemporalGuardCheck(string name,bool passed,string detail)=>Check(name,passed,detail);
}

internal static partial class GpuSharingProbe
{
    internal static void RenderTemporalGuard(RenderThreadHost host,RenderThreadRenderer renderer,Func<long,float,RenderFramePacket> packet,
        RenderTemporalGuardReport report,string output)
    {
        string consumerOutput=Path.Combine(output,"consumer");Directory.CreateDirectory(consumerOutput);
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath),"dotnet",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,typeof(GpuSharingProbe).Assembly.GetName().Name+".dll"));
        foreach(string argument in new[]{"gpu-share-probe","--consumer","--output",consumerOutput})start.ArgumentList.Add(argument);
        using var child=Process.Start(start)??throw new IOException("TEMPORAL_GUARD_START_CHILD");var stderr=child.StandardError.ReadToEndAsync();report.ConsumerProcessId=child.Id;bool closed=false;
        void Check(string id,bool passed,string detail)=>Program.TemporalGuardCheck(id,passed,detail);
        RenderFrameCompletion Await(Task<RenderFrameCompletion> ticket)=>ticket.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        string? Present(RenderFrameCompletion frame,bool capture)
        {
            Check("temporal-guard-normal-transfer-"+frame.Frame.Sequence,frame.Readback is{HostMappedBytes:0,Copies.Length:0},"Ordinary producer frame transfers no image or tensor.");
            Write(child.StandardInput,new("frame",Frame:frame.Frame,CaptureDiagnostic:capture));var presented=Read(child.StandardOutput);
            Check("temporal-guard-present-"+frame.Frame.Sequence,presented.Kind=="presented"&&presented.Release?.Sequence==frame.Frame.Sequence,"Only a successful completed Frame is published.");
            renderer.AcknowledgeSharedGpuReleaseAsync(presented.Release!).GetAwaiter().GetResult();return presented.DiagnosticSha256;
        }
        try
        {
            var connection=renderer.ConfigureGpuSharingAsync(child.Id).GetAwaiter().GetResult();Write(child.StandardInput,new("connect",Connection:connection));
            var adoption=Read(child.StandardOutput);Check("temporal-guard-adoption",adoption.Kind=="handles-adopted"&&adoption.ConnectionId==connection.Id,"Remote duplicate adoption precedes import.");
            renderer.ConnectionImportedAsync(connection.Id).GetAwaiter().GetResult();var ready=Read(child.StandardOutput);Check("temporal-guard-import",ready.Kind=="ready","GPU submission uses the required imported shared connection.");
            var firstPacket=packet(1,0);var secondPacket=packet(2,0);
            bool firstAccepted=renderer.TrySubmit(firstPacket,out var firstTicket),secondAccepted=renderer.TrySubmit(secondPacket,out var secondTicket);
            Check("temporal-guard-two-healthy-admitted",firstAccepted&&secondAccepted,"Two owned packets are accepted before caller awaits either result.");
            var barrier=host.BarrierAsync();
            string? cold=Present(Await(firstTicket!),true);_=Present(Await(secondTicket!),false);
            barrier.GetAwaiter().GetResult();report.BeforeReset=renderer.InspectGpuTemporalAsync().GetAwaiter().GetResult();
            Check("temporal-guard-barrier",report.BeforeReset is{Pending:0}&&report.BeforeReset.ScheduledHistoryFrames==report.BeforeReset.CompletedHistoryFrames,"Barrier submitted after pair admission, before caller adoption, drains earlier accepted native work.");
            renderer.ResetTemporalHistoryAsync("focused-inflight-reset").GetAwaiter().GetResult();report.AfterReset=renderer.InspectGpuTemporalAsync().GetAwaiter().GetResult();
            Check("temporal-guard-reset",report.AfterReset is{Pending:0,CompletedHistoryFrames:0}&&report.AfterReset.HistoryGeneration>report.BeforeReset.HistoryGeneration,"Explicit Reset starts a new empty History generation after drain.");
            Check("temporal-guard-third-admitted",renderer.TrySubmit(packet(3,0),out var thirdTicket),"Owner accepts a healthy frame after Reset.");
            string? reset=Present(Await(thirdTicket!),true);Check("temporal-guard-reset-cold-image",cold?.Length==64&&cold==reset,"Consumer captures first cold and post-Reset cold pixels without extra producer Draw.");
            report.LastSuccess=renderer.InspectGpuTemporalAsync().GetAwaiter().GetResult();
            var badPacket=packet(4,.01f);var successorPacket=packet(5,.02f);
            bool badAccepted=renderer.TrySubmit(badPacket,out var badTicket),successorAccepted=renderer.TrySubmit(successorPacket,out var successorTicket);
            Check("temporal-guard-failing-pair-admitted",badAccepted&&successorAccepted,"Finite zero-normal Compute and its healthy successor are owned before caller adoption.");
            Exception Failure(Task<RenderFrameCompletion> ticket)
            {
                try{_=Await(ticket);}catch(Exception error)when(error is not TimeoutException){return error;}
                throw new RenderContractException("VERIFY_TEMPORAL_GUARD_EXPECTED_TICKET_FAILURE");
            }
            report.GuardFailure=Failure(badTicket!).ToString();report.SuccessorFailure=Failure(successorTicket!).ToString();
            Check("temporal-guard-late-rejection",report.GuardFailure.Contains("RENDER_GEOMETRY_GPU_INVALID",StringComparison.Ordinal),"The finite generated stream is rejected by native post-Fence geometry inspection, not CPU finite validation.");
            Check("temporal-guard-successor-failed",successorTicket!.IsFaulted,"A later already accepted ticket never completes successfully after terminal guard failure.");
            try{host.Completion.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();}catch(Exception error)when(error is not TimeoutException){report.HostCloseFailure=error.ToString();}
            report.Terminal=renderer.TerminalTemporalState;
            Check("temporal-guard-last-completed-metadata",report.Terminal is{}terminal&&terminal.CompletedHistoryFrames==report.LastSuccess.CompletedHistoryFrames
                &&terminal.CompletedTick==report.LastSuccess.CompletedTick&&terminal.CompletedMotionFrames==report.LastSuccess.CompletedMotionFrames&&terminal.HistoryGeneration==report.LastSuccess.HistoryGeneration,
                "Terminal owned metadata retains the last successful receipt; overwritten GPU History pixels are not claimed retained.");
            Check("temporal-guard-owner-terminal",host.Inspect() is{Closed:true,TerminalFailure:not null}&&!renderer.TrySubmit(packet(6,.03f),out var refused)&&refused is null,"Failed owner closes and refuses reuse without a ticket.");
            report.ProducerResources=renderer.ResourcesAsync().GetAwaiter().GetResult();report.ProducerSharing=renderer.SharedGpuProducerObservationAsync().GetAwaiter().GetResult();
            report.ProcessExitRequired=renderer.ResourcesPreserved;
            Check("temporal-guard-unpublished-import-preserved",report.ProcessExitRequired&&report.ProducerResources.Live>0&&report.ProducerResources.AllocationBytes>0,
                "Imported unpublished failure has no exact consumer Release: producer resources are intentionally retained until this private producer process exits.");
            Write(child.StandardInput,new("close"));var result=Read(child.StandardOutput);closed=true;report.ConsumerResources=result.Resources;
            Check("temporal-guard-consumer-recovered",result.Kind=="closed"&&result.Resources is{Live:0,AllocationBytes:0}&&result.Resources.Created==result.Resources.Destroyed&&result.Resources.NtHandlesOpened==result.Resources.NtHandlesClosed,"Consumer retires all three healthy Presents/imports. This is not a producer retirement proof for unpublished failed slots.");
            if(!child.WaitForExit(5000))throw new TimeoutException("TEMPORAL_GUARD_CONSUMER_EXIT");Check("temporal-guard-consumer-exit",child.ExitCode==0,"The generated consumer process exits normally.");
        }
        finally
        {
            if(!child.HasExited&&!closed){try{Write(child.StandardInput,new("close"));_=Read(child.StandardOutput);}catch(Exception error){report.ConsumerCleanupFailure=error.ToString();}}
            if(!child.HasExited&&!child.WaitForExit(5000)){child.Kill(entireProcessTree:true);child.WaitForExit();report.ConsumerCleanupFailure??="Generated consumer timed out and was terminated.";}
            File.WriteAllText(Path.Combine(output,"consumer-stderr.txt"),stderr.GetAwaiter().GetResult());
        }
    }
}

internal sealed class RenderTemporalGuardReport
{
    public string Status{get;set;}="failed";public string Runtime{get;set;}="";public int ProcessId{get;set;}public int ConsumerProcessId{get;set;}
    public PipelineCheck[] Checks{get;set;}=[];public RenderGpuTemporalObservation? BeforeReset{get;set;}public RenderGpuTemporalObservation? AfterReset{get;set;}
    public RenderGpuTemporalObservation? LastSuccess{get;set;}public RenderGpuTemporalObservation? Terminal{get;set;}public RenderThreadHostObservation? Host{get;set;}
    public ForwardNativeResources? Discovery{get;set;}public ForwardNativeResources? ProducerResources{get;set;}public SharedGpuProducerObservation? ProducerSharing{get;set;}public SharedGpuResources? ConsumerResources{get;set;}
    public bool ProcessExitRequired{get;set;}public string? GuardFailure{get;set;}public string? SuccessorFailure{get;set;}public string? HostCloseFailure{get;set;}public string? ConsumerCleanupFailure{get;set;}public string? Failure{get;set;}
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RenderTemporalGuardReport))]
internal sealed partial class RenderTemporalGuardJson:JsonSerializerContext;
