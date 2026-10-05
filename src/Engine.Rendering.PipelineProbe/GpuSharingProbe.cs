using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class GpuSharingProbe
{
    internal static int Run(string[] args,Func<ForwardFrameInput>? input=null)
    {
        if(args.Length<1)return 2;bool consumer=args[0]=="--consumer";if(!consumer&&args[0]!="producer")return 2;var options=new Dictionary<string,string>(StringComparer.Ordinal);for(int i=1;i<args.Length;i++){if(i+1>=args.Length||args[i] is not("--payload" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;}if(!options.ContainsKey("--output")||!consumer&&!options.ContainsKey("--payload"))return 2;
        return consumer?Consumer(options["--output"]):Producer(options["--payload"],options["--output"],input);
    }
    private static void Write(StreamWriter writer,GpuShareMessage message){writer.WriteLine(JsonSerializer.Serialize(message,GpuShareJson.Default.GpuShareMessage));writer.Flush();}
    private static GpuShareMessage Read(StreamReader reader,bool pump=false)
    {
        var task=reader.ReadLineAsync();
        if(!pump)
        {
            // This is the headless producer side of the probe. Completion wakes the wait
            // directly; adding a one-millisecond poll here distorted protocol measurements.
            try{_=task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();}
            catch(TimeoutException){throw new TimeoutException("GPU_SHARE_PROBE_PROTOCOL_TIMEOUT");}
        }
        else
        {
            // The consumer owns a HWND and must continue dispatching its UI messages.
            var clock=Stopwatch.StartNew();while(!task.IsCompleted){if(clock.ElapsedMilliseconds>30_000)throw new TimeoutException("GPU_SHARE_PROBE_PROTOCOL_TIMEOUT");Pump();Thread.Sleep(1);}
        }
        string line=task.GetAwaiter().GetResult()??throw new IOException("GPU_SHARE_PROBE_PEER_EOF");var message=JsonSerializer.Deserialize(line,GpuShareJson.Default.GpuShareMessage)??throw new IOException("GPU_SHARE_PROBE_EMPTY_MESSAGE");if(message.Kind=="failed")throw new InvalidOperationException("GPU_SHARE_PROBE_PEER: "+message.Failure);return message;
    }
    private static int Producer(string payloadPath,string outputPath,Func<ForwardFrameInput>? input=null)
    {
        string output=Path.GetFullPath(outputPath);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);string consumerOutput=Path.Combine(output,"consumer");Directory.CreateDirectory(consumerOutput);var report=new GpuShareProbeReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProducerProcessId=Environment.ProcessId};ForwardRenderer? renderer=null;Process? child=null;bool childClosed=false;
        void Check(string name,bool passed,string detail){report.Checks.Add(new(name,passed,detail));if(!passed)throw new RenderContractException("GPU_SHARE_VERIFY_"+name);}
        try
        {
            byte[] bytes=File.ReadAllBytes(payloadPath);var package=DevelopmentPipelinePackage.Load(bytes);report.PayloadSha256=package.PayloadSha256;renderer=package.CreateGpuPresentationRenderer();var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};if(string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath),"dotnet",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,typeof(GpuSharingProbe).Assembly.GetName().Name+".dll"));start.ArgumentList.Add("gpu-share-probe");start.ArgumentList.Add("--consumer");start.ArgumentList.Add("--output");start.ArgumentList.Add(consumerOutput);child=Process.Start(start)??throw new IOException("GPU_SHARE_PROBE_START_CHILD");var stderr=child.StandardError.ReadToEndAsync();report.ConsumerProcessId=child.Id;var connection=renderer.ConfigureGpuSharing(child.Id,1920,1080);report.Connection=connection;
            Write(child.StandardInput,new("connect",Connection:connection));var adopted=Read(child.StandardOutput);Check("handle-adoption-before-import",adopted.Kind=="handles-adopted"&&adopted.ConnectionId==connection.Id,"Consumer adopts duplicated NT handles before attempting import.");renderer.ConnectionImported(connection.Id);var ready=Read(child.StandardOutput);Check("consumer-import-ready",ready.Kind=="ready"&&ready.Resources?.NtHandlesOpened==9&&ready.Resources.NtHandlesClosed==9,"All three image and six semaphore duplicates imported and closed.");Check("different-process",child.Id!=Environment.ProcessId&&connection.ConsumerProcessId==child.Id,"Same executable, separate PID.");Check("same-device-and-driver",ready.Observation?.DeviceUuid==connection.DeviceUuid&&ready.Observation.DriverUuid==connection.DriverUuid,"Exact physical-device and driver UUID match.");Check("three-slots",connection.Slots.Length==3&&connection.Slots.Select(s=>s.Index).SequenceEqual(new[]{0,1,2}),"Bounded three-slot ring.");
            var elapsed=Stopwatch.StartNew();for(int sequence=1;sequence<=12;sequence++)
            {
                if(sequence==5||sequence==9){uint width=sequence==5?1280u:1920u,height=sequence==5?720u:1080u;Write(child.StandardInput,new("resize",Width:width,Height:height));var resized=Read(child.StandardOutput);Check("resize-"+width,resized.Kind=="resized"&&resized.Observation?.Width==width&&resized.Observation.Height==height,"Actual HWND and swapchain extent changed after idle.");}
                var frame=renderer.DrawSharedGpuFrame(input?.Invoke()??PipelineDemoScene.Create(package.PayloadSha256,sequence*.05f),sequence);var readback=renderer.LastReadbackObservation();Check("producer-no-image-readback-"+sequence,readback is not null&&readback.HostMappedBytes==0&&readback.Copies.Length==0,"Scene and effects stay on GPU before shared blit.");Write(child.StandardInput,new("frame",Frame:frame,CaptureDiagnostic:sequence==12));var presented=Read(child.StandardOutput);Check("present-"+sequence,presented.Kind=="presented"&&presented.Release is not null&&presented.Observation?.PresentCount==sequence,"Actual vkQueuePresentKHR completed; release fence proof returned.");if(sequence==12){report.Diagnostic=presented.Diagnostic;report.DiagnosticSha256=presented.DiagnosticSha256;Check("explicit-1080p-diagnostic",presented.Diagnostic is{LastSequence:12,Width:1920,Height:1080,ReadbackBytes:8294400,Captures:1}&&presented.DiagnosticSha256?.Length==64&&presented.DiagnosticNonConstant,"Requested RGBA8 snapshot copied from shared GPU image before release;8MiB localartifact outside4MiBwire.");}renderer.AcknowledgeSharedGpuRelease(presented.Release!);report.SlotSequence.Add(frame.Slot);report.LastObservation=presented.Observation;
            }
            report.ElapsedMilliseconds=elapsed.Elapsed.TotalMilliseconds;Check("ring-cycles",report.SlotSequence.SequenceEqual(Enumerable.Range(0,12).Select(i=>i%3)),"Four complete slot cycles without overwrite.");Check("1080p-present",report.LastObservation is{Width:1920,Height:1080,PresentCount:12},"Final actual swapchain image extent1920x1080.");Check("present-fence-proof",report.LastObservation is{PresentFenceWaits:12}&&report.LastObservation.PresentFenceExtension is "VK_KHR_swapchain_maintenance1" or "VK_EXT_swapchain_maintenance1","Maintenance1 present-fence completion before semaphore reuse and swapchain retirement.");Check("zero-normal-pixel-transfer",report.LastObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0},"No image-to-buffer copy or CPU pixel payload in normal display path; requesteddiagnostic separatelycounted.");Write(child.StandardInput,new("close"));var closed=Read(child.StandardOutput);report.ConsumerResources=closed.Resources;Check("consumer-dispose",closed.Kind=="closed"&&closed.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0,NtHandlesOpened:9,NtHandlesClosed:9},"Imported images, semaphores, swapchain, surface, device and all imported NT handles reclaimed.");if(!child.WaitForExit(10_000))throw new TimeoutException("GPU_SHARE_PROBE_CHILD_EXIT");childClosed=true;Check("consumer-exit",child.ExitCode==0,"Normal child shutdown.");File.WriteAllText(Path.Combine(output,"consumer.stderr.log"),stderr.GetAwaiter().GetResult());renderer.Dispose();report.ProducerResources=renderer.Resources();report.ProducerSharing=renderer.SharedGpuProducerObservation();Check("producer-dispose",report.ProducerResources.Live==0&&report.ProducerResources.AllocationBytes==0,"Producer shared images/semaphores and scene renderer reclaimed.");Check("producer-nt-handles",report.ProducerSharing is{ExportHandlesOpened:9,ExportHandlesClosed:9,ProcessHandlesOpened:1,ProcessHandlesClosed:1,RemoteHandlesDuplicated:9,RemoteHandlesAdopted:9,RemoteHandlesRevoked:0,SlotCount:0},"All local exported handles and consumer-process handle closed; all remote duplicates adopted and closed by consumer.");report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        finally
        {
            if(child is not null&&!childClosed){try{if(!child.HasExited){Write(child.StandardInput,new("close"));if(!child.WaitForExit(5_000))child.Kill(true);}}catch(Exception error){report.CleanupFailure=error.GetType().Name+": "+error.Message;}}
            if(renderer is not null){try{renderer.Dispose();report.ProducerResources=renderer.Resources();report.ProducerSharing=renderer.SharedGpuProducerObservation();}catch(Exception error){report.CleanupFailure=error.GetType().Name+": "+error.Message;}}child?.Dispose();
        }
        string path=Path.Combine(output,"report.json");File.WriteAllText(path,JsonSerializer.Serialize(report,GpuShareJson.Default.GpuShareProbeReport)+"\n");Console.WriteLine(JsonSerializer.Serialize(new GpuShareProbeResult(report.Status,path,report.Checks.Count,report.Failure),GpuShareJson.Default.GpuShareProbeResult));return report.Status=="passed"?0:1;
    }
    private static int Consumer(string output)
    {
        SharedGpuPresenter? presenter=null;GpuShareWindow? window=null;var report=new GpuShareConsumerReport{ProcessId=Environment.ProcessId};var reader=new StreamReader(Console.OpenStandardInput());var writer=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};try
        {
            var connect=Read(reader);var connection=connect.Connection??throw new RenderContractException("GPU_SHARE_PROBE_CONNECT");if(connect.Kind!="connect"||connection.ConsumerProcessId!=Environment.ProcessId)throw new RenderContractException("GPU_SHARE_PROBE_PID");Write(writer,new("handles-adopted",ConnectionId:connection.Id));window=new(1920,1080);presenter=new(window.Child,connection);report.Connection=connection;Write(writer,new("ready",Resources:presenter.Resources(),Observation:presenter.Observation()));
            for(;;)
            {
                var message=Read(reader,true);if(message.Kind=="close")break;if(message.Kind=="resize"){window.Resize(message.Width,message.Height);presenter.Resize(message.Width,message.Height);Write(writer,new("resized",Observation:presenter.Observation()));continue;}if(message.Kind!="frame"||message.Frame is null)throw new RenderContractException("GPU_SHARE_PROBE_FRAME");var release=presenter.Present(message.Frame,message.CaptureDiagnostic);report.Frames++;report.LastObservation=presenter.Observation();string? diagnosticHash=null;bool nonconstant=false;if(message.CaptureDiagnostic){byte[] rgba=presenter.CaptureDiagnosticRgba();report.Diagnostic=presenter.DiagnosticObservation();report.DiagnosticSha256=diagnosticHash=Convert.ToHexStringLower(SHA256.HashData(rgba));for(int i=4;i<rgba.Length;i+=4)if(!rgba.AsSpan(i,4).SequenceEqual(rgba.AsSpan(0,4))){nonconstant=true;break;}File.WriteAllBytes(Path.Combine(output,"capture-"+message.Frame.Sequence+".rgba"),rgba);PngCapture.Write(Path.Combine(output,"capture-"+message.Frame.Sequence+".png"),rgba,(int)connection.Width,(int)connection.Height);}Write(writer,new("presented",Release:release,Observation:report.LastObservation,Diagnostic:message.CaptureDiagnostic?report.Diagnostic:null,DiagnosticSha256:diagnosticHash,DiagnosticNonConstant:nonconstant));Pump();
            }
            presenter.Dispose();report.Resources=presenter.Resources();presenter=null;window.Dispose();window=null;report.Status="passed";Write(writer,new("closed",Resources:report.Resources,Observation:report.LastObservation));
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;try{Write(writer,new("failed",Failure:report.Failure));}catch(IOException){}}
        finally{if(presenter is not null){try{presenter.Dispose();report.Resources=presenter.Resources();}catch(Exception error){report.CleanupFailure=error.GetType().Name+": "+error.Message;}}window?.Dispose();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,GpuShareJson.Default.GpuShareConsumerReport)+"\n");}
        return report.Status=="passed"?0:1;
    }
    private static void Pump(){while(NativeDemo.Peek(out var message,0,0,0,1)!=0){NativeDemo.Translate(ref message);NativeDemo.Dispatch(ref message);}}
    private sealed partial class GpuShareWindow:IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]private delegate nint Procedure(nint hwnd,uint message,nuint wp,nint lp);
        private readonly Procedure procedure=Route;private readonly string className="GpuShareProbe-"+Guid.NewGuid().ToString("N");private readonly nint instance=NativeDemo.Module(null);private nint parent;internal nint Child{get;private set;}private bool registered;
        [LibraryImport("user32.dll",EntryPoint="SetWindowPos")]private static partial int Position(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
        internal GpuShareWindow(uint width,uint height)
        {
            try{NativeDemo.Dpi(-4);nint name=Marshal.StringToHGlobalUni(className);try{var wc=new NativeDemo.WindowClass{Procedure=Marshal.GetFunctionPointerForDelegate(procedure),Instance=instance,ClassName=name};if(NativeDemo.Register(ref wc)==0)throw new InvalidOperationException("GPU_SHARE_PROBE_REGISTER_WINDOW");registered=true;}finally{Marshal.FreeHGlobal(name);}parent=NativeDemo.Create(0,className,"LLM Game Engine | GPU Sharing1080p Prototype",0x10ca0000,0,0,(int)width+16,(int)height+39,0,0,instance,0);if(parent==0)throw new InvalidOperationException("GPU_SHARE_PROBE_CREATE_WINDOW");Child=NativeDemo.Create(0,className,"GPU Game View",0x50000000,0,0,(int)width,(int)height,parent,0,instance,0);if(Child==0)throw new InvalidOperationException("GPU_SHARE_PROBE_CREATE_CHILD");NativeDemo.Show(parent,5);NativeDemo.Show(Child,5);NativeDemo.Update(parent);NativeDemo.Update(Child);Pump();}catch{Dispose();throw;}
        }
        private static nint Route(nint hwnd,uint message,nuint wp,nint lp){if(message==0x14)return 1;return NativeDemo.Default(hwnd,message,wp,lp);}
        internal void Resize(uint width,uint height){if(Position(parent,0,0,0,(int)width+16,(int)height+39,0x16)==0||Position(Child,0,0,0,(int)width,(int)height,0x16)==0)throw new InvalidOperationException("GPU_SHARE_PROBE_RESIZE_WINDOW");Pump();}
        public void Dispose(){if(Child!=0){NativeDemo.Destroy(Child);Child=0;}if(parent!=0){NativeDemo.Destroy(parent);parent=0;}if(registered){NativeDemo.Unregister(className,instance);registered=false;}GC.KeepAlive(procedure);}
    }
}
internal sealed record GpuShareMessage(string Kind,SharedGpuConnection? Connection=null,Guid? ConnectionId=null,SharedGpuFrame? Frame=null,SharedGpuRelease? Release=null,SharedGpuResources? Resources=null,SharedGpuPresentObservation? Observation=null,uint Width=0,uint Height=0,string? Failure=null,bool CaptureDiagnostic=false,SharedGpuDiagnosticObservation? Diagnostic=null,string? DiagnosticSha256=null,bool DiagnosticNonConstant=false);
internal sealed record GpuShareProbeCheck(string Name,bool Passed,string Detail);
internal sealed record GpuShareProbeResult(string Status,string ReportPath,int Checks,string? Failure);
internal sealed class GpuShareProbeReport
{public string Status{get;set;}="failed";public string Runtime{get;set;}="";public int ProducerProcessId{get;set;}public int ConsumerProcessId{get;set;}public string? PayloadSha256{get;set;}public SharedGpuConnection? Connection{get;set;}public List<GpuShareProbeCheck> Checks{get;set;}=[];public List<int> SlotSequence{get;set;}=[];public SharedGpuPresentObservation? LastObservation{get;set;}public SharedGpuResources? ConsumerResources{get;set;}public ForwardNativeResources? ProducerResources{get;set;}public SharedGpuProducerObservation? ProducerSharing{get;set;}public SharedGpuDiagnosticObservation? Diagnostic{get;set;}public string? DiagnosticSha256{get;set;}public double ElapsedMilliseconds{get;set;}public string? Failure{get;set;}public string? CleanupFailure{get;set;}}
internal sealed class GpuShareConsumerReport
{public string Status{get;set;}="failed";public int ProcessId{get;set;}public int Frames{get;set;}public SharedGpuConnection? Connection{get;set;}public SharedGpuPresentObservation? LastObservation{get;set;}public SharedGpuResources? Resources{get;set;}public SharedGpuDiagnosticObservation? Diagnostic{get;set;}public string? DiagnosticSha256{get;set;}public string? Failure{get;set;}public string? CleanupFailure{get;set;}}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(GpuShareMessage))]
[JsonSerializable(typeof(GpuShareProbeReport))]
[JsonSerializable(typeof(GpuShareConsumerReport))]
[JsonSerializable(typeof(GpuShareProbeResult))]
internal sealed partial class GpuShareJson:JsonSerializerContext;

