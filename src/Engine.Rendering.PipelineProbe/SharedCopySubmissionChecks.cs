using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // The supplied owned product is the public DeferredGuide/Screen recipe, for example
    // ScreenSpatialCenterRun's original/screen.dpv. No new Cook or shader policy is needed.
    internal static int SharedCopySubmissionRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--payload" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=2)return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new SharedCopySubmissionReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        string? previous=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHARED_COPY");
        try
        {
            var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"]));
            Check("shared-copy-focused-owned-deferred",package.Deferred is not null&&package.ColorPipeline!.InspectHistory().Length==4,
                "This focused comparison uses the public DeferredGuide/Screen fixture with four History stores.");
            foreach(bool legacy in new[]{true,false})
            {
                Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHARED_COPY",legacy?"1":null);
                var fixture=new DeferredGuideFixture(Hash("shared-copy-submit-fixture"u8),true);
                var mode=GpuSharingProbe.SharedCopySubmissionCase(package,Path.Combine(output,legacy?"separate":"post"),
                    sequence=>fixture.Frame((int)sequence,sequence<5?.5f:.58f,sequence==5?SfxCamera(true):null).ToForwardFrameInput(),legacy);
                report.Modes.Add(mode);
                Check("shared-copy-protocol-"+mode.Mode,mode.Protocol.Status=="passed",mode.Protocol.Failure??"Five actual Presents, exact release/reconnect checks and native/NT cleanup.");
                Check("shared-copy-steady-submissions-"+mode.Mode,mode.DrawSubmissions[1]==mode.ExpectedSteadySubmissions&&mode.DrawSubmissions[2]==mode.ExpectedSteadySubmissions
                    &&mode.DrawSubmissions[3]==mode.ExpectedSteadySubmissions,"Renderer mode="+mode.DeferredFrameSubmissionMode+"; shared copy="+(legacy?"separate":"integrated")
                    +". Every stationary warm frame must use exactly "+mode.ExpectedSteadySubmissions+" completed owner Submit/Fence; explicit reset and diagnostic submissions are separate.");
            }
            Check("shared-copy-same-frame-mode",report.Modes[0].DeferredFrameSubmissionMode==report.Modes[1].DeferredFrameSubmissionMode,
                "Both copy variants record the actual owner frame-submission mode. Only shared-copy placement changes within this comparison.");
            Check("shared-copy-full-rgba-identical",report.Modes[0].DiagnosticSha256.SequenceEqual(report.Modes[1].DiagnosticSha256)
                &&report.Modes[0].DiagnosticSha256.Length==2&&report.Modes[0].DiagnosticSha256.All(h=>h.Length==64),
                "Full shared-image RGBA matches at reused slot frame4 and reconnected/camera-changed frame5.");
            Check("shared-copy-normal-transfer-zero",report.Modes.All(m=>m.Protocol.LastObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0}),
                "Explicit diagnostic snapshots are separate from normal display transfer counters.");
            Check("shared-copy-native-reclaimed",report.Modes.All(m=>m.Protocol.ProducerResources is{Live:0,AllocationBytes:0}&&m.Protocol.ConsumerResources is{Live:0,AllocationBytes:0}),
                "Both producer variants and imported consumer resources are reclaimed.");
            report.Status="passed";
        }
        catch(Exception error){report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHARED_COPY",previous);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,SharedCopySubmissionJson.Default.SharedCopySubmissionReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}

internal static partial class GpuSharingProbe
{
    internal static SharedCopySubmissionMode SharedCopySubmissionCase(DevelopmentPipelinePackage package,string output,
        Func<long,ForwardFrameInput> input,bool legacy)
    {
        Directory.CreateDirectory(output);string consumerOutput=Path.Combine(output,"consumer");Directory.CreateDirectory(consumerOutput);
        var report=new GpuShareProbeReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProducerProcessId=Environment.ProcessId,PresentContexts=1,
            PayloadSha256=package.PayloadSha256};
        var result=new SharedCopySubmissionMode{Mode=legacy?"separate":"post",Protocol=report};
        var counts=new List<long>();var hashes=new List<string>();ForwardRenderer? renderer=null;Process? child=null;bool childClosed=false;
        void Verify(string name,bool passed,string detail){report.Checks.Add(new(name,passed,detail));if(!passed)throw new RenderContractException("GPU_SHARE_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {
            try{action();}catch(RenderContractException error)when(error.Code==code){Verify(name,true,code);return;}
            throw new RenderContractException("GPU_SHARE_VERIFY_REJECTION_"+name);
        }
        try
        {
            renderer=package.CreateGpuPresentationRenderer();
            result.DeferredFrameSubmissionMode=renderer.DeferredFrameSubmissionMode;
            int frameSubmissions=result.DeferredFrameSubmissionMode switch
            {
                "frame-batch"=>1,
                "source-post"=>2,
                "serial-source"=>3+package.Deferred!.Outputs.Count
                    +(package.Deferred.GuideStorage==RenderDeferredGuideStorage.Decoded&&package.ColorPipeline!.Inspect().Any(p=>p.ReadsSurface)?1:0),
                _=>throw new RenderContractException("GPU_SHARE_VERIFY_DEFERRED_FRAME_MODE")
            };
            result.ExpectedSteadySubmissions=frameSubmissions+(legacy?1:0);
            var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            if(string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath),"dotnet",StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,typeof(GpuSharingProbe).Assembly.GetName().Name+".dll"));
            start.ArgumentList.Add("gpu-share-probe");start.ArgumentList.Add("--consumer");start.ArgumentList.Add("--output");start.ArgumentList.Add(consumerOutput);
            child=Process.Start(start)??throw new IOException("GPU_SHARE_PROBE_START_CHILD");var stderr=child.StandardError.ReadToEndAsync();
            report.ConsumerProcessId=child.Id;var connection=renderer.ConfigureGpuSharing(child.Id,1920,1080);report.Connection=connection;report.Connections.Add(connection);
            Write(child.StandardInput,new("connect",Connection:connection));var adoption=Read(child.StandardOutput);
            Verify("handles-adopted",adoption.Kind=="handles-adopted"&&adoption.ConnectionId==connection.Id,"Consumer adopted all duplicated handles before import.");
            if(!legacy)
            {
                var before=renderer.Resources();var history=renderer.InspectColorHistory();var sharing=renderer.SharedGpuProducerObservation();
                Reject("import-ack-required-before-draw","GPU_SHARED_IMPORT_ACK_REQUIRED",()=>renderer.DrawSharedGpuFrame(input(1),1));
                Verify("import-rejection-no-draw",before==renderer.Resources()&&history.SequenceEqual(renderer.InspectColorHistory())&&sharing==renderer.SharedGpuProducerObservation(),
                    "An unacknowledged connection cannot submit Source/Post, advance History or mutate slot state.");
            }
            renderer.ConnectionImported(connection.Id);var ready=Read(child.StandardOutput);
            Verify("consumer-ready",ready.Kind=="ready"&&ready.Resources is{NtHandlesOpened:9,NtHandlesClosed:9},"All image/semaphore imports are ready and NT duplicates are closed.");
            var held=new List<SharedGpuRelease>();
            for(long sequence=1;sequence<=5;sequence++)
            {
                if(sequence==4)
                {
                    if(!legacy)
                    {
                        var before=renderer.Resources();var history=renderer.InspectColorHistory();var sharing=renderer.SharedGpuProducerObservation();
                        Reject("all-slots-busy-before-draw","GPU_SHARED_SLOTS_BUSY",()=>renderer.DrawSharedGpuFrame(input(4),4));
                        Verify("busy-rejection-no-draw",before==renderer.Resources()&&history.SequenceEqual(renderer.InspectColorHistory())&&sharing==renderer.SharedGpuProducerObservation(),
                            "Three outstanding slots reject the fourth frame before Source/Post/History or publication changes.");
                    }
                    var unchanged=renderer.SharedGpuProducerObservation();var first=held[0];
                    Reject("wrong-release-connection","GPU_SHARED_RELEASE_CONNECTION",()=>renderer.AcknowledgeSharedGpuRelease(first with{ConnectionId=Guid.NewGuid()}));
                    Reject("wrong-release-sequence","GPU_SHARED_RELEASE_SEQUENCE",()=>renderer.AcknowledgeSharedGpuRelease(first with{Sequence=first.Sequence+1}));
                    Verify("release-rejection-no-mutation",unchanged==renderer.SharedGpuProducerObservation(),"Wrong connection/sequence cannot release an outstanding slot.");
                    foreach(var release in held)renderer.AcknowledgeSharedGpuRelease(release);
                    unchanged=renderer.SharedGpuProducerObservation();
                    Reject("duplicate-release","GPU_SHARED_RELEASE_SEQUENCE",()=>renderer.AcknowledgeSharedGpuRelease(first));
                    Verify("duplicate-release-no-mutation",unchanged==renderer.SharedGpuProducerObservation(),"Each exact release Ack is accepted once.");
                }
                if(sequence==5)
                {
                    var old=connection;renderer.DisconnectGpuSharing();connection=renderer.ConfigureGpuSharing(child.Id,1920,1080);report.Connections.Add(connection);
                    Write(child.StandardInput,new("reconnect",Connection:connection));adoption=Read(child.StandardOutput);
                    Verify("reconnect-adoption",adoption.Kind=="handles-adopted"&&adoption.ConnectionId==connection.Id,"New connection handles are adopted explicitly.");
                    renderer.ConnectionImported(connection.Id);ready=Read(child.StandardOutput);
                    Verify("reconnect-complete",ready.Kind=="ready"&&ready.Resources is{NtHandlesOpened:18,NtHandlesClosed:18}
                        &&ready.Observation is{PresentCount:4,LastSequence:0,PendingPresentCount:0},"Old imports and Present resources retire before accepting the new connection.");
                    var unchanged=renderer.SharedGpuProducerObservation();
                    Reject("old-connection-release","GPU_SHARED_RELEASE_CONNECTION",()=>renderer.AcknowledgeSharedGpuRelease(new(old.Id,0,4,child.Id)));
                    Verify("old-release-no-mutation",unchanged==renderer.SharedGpuProducerObservation(),"Old exact connection IDs cannot alter new slots.");
                }
                long submitted=renderer.Resources().SubmittedSerial;
                var frame=renderer.DrawSharedGpuFrame(input(sequence),sequence);var resources=renderer.Resources();counts.Add(resources.SubmittedSerial-submitted);
                Verify("completed-source-post-copy-"+sequence,resources.SubmittedSerial==resources.CompletedSerial&&!resources.Poisoned,
                    "The returned publication includes the completed owner Fence; no CPU/GPU frame overlap is implied.");
                Verify("producer-normal-transfer-zero-"+sequence,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal shared rendering remains GPU-only.");
                Write(child.StandardInput,new("frame",Frame:frame,CaptureDiagnostic:sequence>=4));var presented=Read(child.StandardOutput);
                Verify("exact-present-release-"+sequence,presented.Kind=="presented"&&presented.Release is {} releaseAck&&releaseAck.ConnectionId==connection.Id
                    &&releaseAck.Sequence==sequence&&releaseAck.Slot==frame.Slot&&presented.Observation?.PresentCount==sequence,
                    "Consumer draw and Present retirement complete before it acknowledges this exact connection/slot/sequence.");
                if(sequence<4)held.Add(presented.Release!);else renderer.AcknowledgeSharedGpuRelease(presented.Release!);
                report.SlotSequence.Add(frame.Slot);report.LastObservation=presented.Observation;
                if(sequence>=4)hashes.Add(presented.DiagnosticSha256??throw new RenderContractException("GPU_SHARE_DIAGNOSTIC_MISSING"));
                if(sequence==4&&!legacy)
                {
                    var before=renderer.Resources();var history=renderer.InspectColorHistory();var sharing=renderer.SharedGpuProducerObservation();
                    Reject("duplicate-frame-before-draw","GPU_SHARED_FRAME_SEQUENCE",()=>renderer.DrawSharedGpuFrame(input(4),4));
                    Verify("sequence-rejection-no-draw",before==renderer.Resources()&&history.SequenceEqual(renderer.InspectColorHistory())&&sharing==renderer.SharedGpuProducerObservation(),
                        "A duplicate sequence cannot submit work, advance warm History or change the release-Ack/cursor state.");
                }
            }
            Verify("ring-reuse-and-reconnect",report.SlotSequence.SequenceEqual(new[]{0,1,2,0,0}),"Three slots are filled, exact-Ack reused once, then a fresh connection begins at slot0.");
            Verify("no-normal-pixel-transfer",report.LastObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0,PendingPresentCount:0,PresentCount:5},
                "The two requested full diagnostic reads are separately counted from normal display.");
            Write(child.StandardInput,new("close"));var closed=Read(child.StandardOutput);report.ConsumerResources=closed.Resources;
            Verify("consumer-reclaimed",closed.Kind=="closed"&&closed.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,NtHandlesOpened:18,NtHandlesClosed:18},
                "Both imported generations, all Present resources and NT handles are reclaimed.");
            if(!child.WaitForExit(10_000))throw new TimeoutException("GPU_SHARE_PROBE_CHILD_EXIT");childClosed=true;
            Verify("consumer-exit",child.ExitCode==0,"Normal consumer shutdown.");File.WriteAllText(Path.Combine(output,"consumer.stderr.log"),stderr.GetAwaiter().GetResult());
            renderer.Dispose();report.ProducerResources=renderer.Resources();report.ProducerSharing=renderer.SharedGpuProducerObservation();
            Verify("producer-reclaimed",report.ProducerResources is{Live:0,AllocationBytes:0}&&report.ProducerResources.Created==report.ProducerResources.Destroyed,
                "Scene and shared native resources are reclaimed after all exact release Acks.");
            Verify("producer-nt-reclaimed",report.ProducerSharing is{RemoteHandlesRevoked:0,SlotCount:0,ExportHandlesOpened:18,ExportHandlesClosed:18,
                ProcessHandlesOpened:2,ProcessHandlesClosed:2,RemoteHandlesDuplicated:18,RemoteHandlesAdopted:18},"Both export/import connection generations have balanced handles.");
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        finally
        {
            if(child is not null&&!childClosed){try{if(!child.HasExited){Write(child.StandardInput,new("close"));if(!child.WaitForExit(5_000))child.Kill(true);}}catch(Exception error){report.CleanupFailure=error.ToString();}}
            if(renderer is not null){try{renderer.Dispose();report.ProducerResources=renderer.Resources();report.ProducerSharing=renderer.SharedGpuProducerObservation();}catch(Exception error){report.CleanupFailure=error.ToString();}}
            child?.Dispose();result.DrawSubmissions=counts.ToArray();result.DiagnosticSha256=hashes.ToArray();
        }
        return result;
    }
}

internal sealed class SharedCopySubmissionMode
{
    public string Mode{get;set;}="";
    public string DeferredFrameSubmissionMode{get;set;}="";
    public int ExpectedSteadySubmissions{get;set;}
    public GpuShareProbeReport Protocol{get;set;}=new();
    public long[] DrawSubmissions{get;set;}=[];
    public string[] DiagnosticSha256{get;set;}=[];
}
internal sealed class SharedCopySubmissionReport
{
    public string Runtime{get;set;}="";
    public string Status{get;set;}="failed";
    public string? Failure{get;set;}
    public List<SharedCopySubmissionMode> Modes{get;set;}=[];
    public PipelineCheck[] Checks{get;set;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(SharedCopySubmissionReport))]
internal partial class SharedCopySubmissionJson:JsonSerializerContext;
