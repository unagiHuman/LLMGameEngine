using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering.Vulkan;
namespace Engine.DebugConsole;

internal sealed record DevelopmentGpuConsumerRetirement(int ProducerProcessId,Guid ConnectionId,SharedGpuResources Resources,SharedGpuPresentObservation Observation);
internal sealed partial class DevelopmentGameViewHost
{
    private nint gpuWindow;
    private int gpuWidth=1920,gpuHeight=1080;
    private SharedGpuPresenter? gpuPresenter;
    private SharedGpuConnection? gpuConnection;
    private DevelopmentClient? gpuClient;
    private long gpuRenderEpoch,lastPresentedGpu;
    private readonly List<DevelopmentGpuConsumerRetirement> gpuRetirements=[];
    private List<long>? gpuPresentTimes;
    private long gpuPresentReceiptCursor;
    private long gpuRateStarted,gpuRateSampleStarted,gpuRateInitialPresents,gpuRateSamplePresents;
    private string gpuRateText="Present retirement receipts/s: waiting for Play";
    private void ResetGpuPresentRate()
    {
        if(!config.GpuDisplay||gpuPresenter is null)return;
        gpuRateStarted=gpuRateSampleStarted=System.Diagnostics.Stopwatch.GetTimestamp();
        gpuRateInitialPresents=gpuRateSamplePresents=gpuPresenter.Observation().PresentCount;
        gpuRateText="Present retirement receipts/s: measuring";
    }
    private void UpdateGpuPresentRate()
    {
        if(!playing||gpuRateStarted==0||gpuPresenter is null)return;
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        double seconds=(double)(now-gpuRateSampleStarted)/System.Diagnostics.Stopwatch.Frequency;
        if(seconds<1)return;
        long presents=gpuPresenter.Observation().PresentCount;
        if(presents<gpuRateSamplePresents){ResetGpuPresentRate();return;}
        double totalSeconds=(double)(now-gpuRateStarted)/System.Diagnostics.Stopwatch.Frequency;
        gpuRateText=FormattableString.Invariant($"Present retirement receipts/s: {(presents-gpuRateSamplePresents)/seconds:F1}  |  Average: {(presents-gpuRateInitialPresents)/totalSeconds:F1} ({totalSeconds:F1}s)");
        NativeWindow.Text(window,"C# Game Development Console | 1920x1080 | "+gpuRateText);
        gpuRateSampleStarted=now;gpuRateSamplePresents=presents;
    }
    internal void EnableGpuPresentTimingForProbe(){gpuPresentTimes=[];gpuPresentReceiptCursor=gpuPresenter?.Observation().PresentFenceCompletions??0;}
    internal long[] GpuPresentTimesForProbe()=>gpuPresentTimes?.ToArray()??[];
    private void RecordGpuPresentCompletions(SharedGpuPresenter presenter)
    {
        if(gpuPresentTimes is null)return; // Ordinary display never copies the bounded receipt ring.
        long completed=presenter.Observation().PresentFenceCompletions,delta=completed-gpuPresentReceiptCursor;
        if(delta==0)return;var receipts=presenter.LastPresentCompletions();
        if(delta<0||delta>receipts.Length)throw new GameException("DEV_GPU_PRESENT_RECEIPT_WINDOW");
        for(int i=receipts.Length-(int)delta;i<receipts.Length;i++)
            if(receipts[i].QueuePresentResult is 0 or 1000001003)gpuPresentTimes.Add(receipts[i].ObservedAtTicks); // VK_SUCCESS / VK_SUBOPTIMAL_KHR.
        gpuPresentReceiptCursor=completed;
    }
    private void PollGpuPresents()
    {if(config.GpuPresentContexts!=0&&gpuPresenter is{} presenter){presenter.PollPresentCompletions();RecordGpuPresentCompletions(presenter);UpdateGpuPresentRate();}}
    private void DrainGpuPresents()
    {if(gpuPresenter is{} presenter){presenter.DrainPresents();RecordGpuPresentCompletions(presenter);}}
    internal void DrainGpuPresentsForProbe()
    {
        bool resume=playing;playing=false;
        try{WaitPending();DrainGpuPresents();}finally{playing=resume&&LastError is null&&!Controller.Client.Exited;}
    }
    internal SharedGpuPresentObservation? GpuObservation=>gpuPresenter?.Observation();
    internal SharedGpuDiagnosticObservation? GpuDiagnostics=>gpuPresenter?.DiagnosticObservation();
    internal Guid? GpuConnectionId=>gpuConnection?.Id;
    internal void RefreshGpuForProbe()=>Publish();
    internal void PickGpuForProbe(int x,int y){NativeWindow.Send(gpuWindow,0x0201,0,(nint)((y<<16)|(x&0xffff)));WaitPending();}
    internal int GpuSlot=>gpuPresenter?.Observation().LastSlot??-1;
    internal void AdvanceGpuForProbe(int count){Controller.Client.AdvancePlayback(count).GetAwaiter().GetResult();Publish();}
    internal void LayoutGpuView(int width,int height)
    {
        if(gpuWindow==0)return;int availableW=Math.Max(16,width-485),availableH=Math.Max(16,height-120);
        int w=Math.Min(1920,Math.Min(availableW,availableH*16/9)),h=Math.Max(16,w*9/16);w=Math.Max(16,w);ResizeGpuView(w,h);
        int side=w+25;NativeWindow.Move(projectEditor,side,visibilityEditor==0?95:108,450,26,1);NativeWindow.Move(inspector,side,visibilityEditor==0?130:140,450,visibilityEditor==0?320:310,1);NativeWindow.Move(sourceEditor,side,465,450,410,1);
        if(probeEditor!=0){NativeWindow.Move(controls[ProbeId],side,8,130,34,1);NativeWindow.Move(probeEditor,side,48,450,26,1);}
        if(visibilityEditor!=0)NativeWindow.Move(visibilityEditor,side,78,450,26,1);
    }
    internal string CaptureGpuDiagnostic(string directory)
    {
        PublishGpu(true);var bytes=gpuPresenter!.CaptureDiagnosticRgba();var observation=gpuPresenter.DiagnosticObservation();
        if(observation.Width!=1920||observation.Height!=1080||bytes.Length!=1920*1080*4||observation.LastSequence!=lastPresentedGpu)throw new GameException("DEV_GPU_DIAGNOSTIC_BINDING");
        Directory.CreateDirectory(directory);File.WriteAllBytes(Path.Combine(directory,"game-view-1920x1080.rgba"),bytes);
        File.WriteAllText(Path.Combine(directory,"gpu-diagnostic.json"),JsonSerializer.Serialize(observation,DevelopmentGpuViewJson.Default.SharedGpuDiagnosticObservation),DevelopmentFormat.Utf8);
        byte[] bitmap=new byte[54+bytes.Length];bitmap[0]=(byte)'B';bitmap[1]=(byte)'M';System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(2),bitmap.Length);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(10),54);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(14),40);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(18),1920);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(22),-1080);System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(26),1);System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(28),32);
        for(int i=0;i<bytes.Length;i+=4){bitmap[54+i]=bytes[i+2];bitmap[55+i]=bytes[i+1];bitmap[56+i]=bytes[i];bitmap[57+i]=bytes[i+3];}File.WriteAllBytes(Path.Combine(directory,"game-view-1920x1080.bmp"),bitmap);return GameFormat.Hash(bytes);
    }
    internal IReadOnlyList<DevelopmentGpuConsumerRetirement> GpuRetirements=>gpuRetirements;
    internal void ResizeGpuView(int width,int height)
    {
        if(!config.GpuDisplay||width<16||height<16)return;
        if(NativeWindow.Move(gpuWindow,10,100,width,height,1)==0)throw new GameException("DEV_GPU_VIEW_RESIZE");
        gpuWidth=width;gpuHeight=height;gpuPresenter?.Resize((uint)width,(uint)height);
        if(gpuPresenter is{} presenter)RecordGpuPresentCompletions(presenter);
    }
    private void PublishGpu(bool captureDiagnostic=false)
    {
        var client=Controller.Client;
        if((gpuPresenter is null||gpuClient!=client||gpuRenderEpoch!=client.CurrentView.RenderEpoch)&&!TryReuseGpuConnection(client))
        {
            RetireGpuPresenter();gpuClient=client;
            var connected=client.GpuCommand("gpuConnect",connect:new(Environment.ProcessId)).GetAwaiter().GetResult();
            var connection=JsonSerializer.Deserialize(connected.ConnectionJson!,DevelopmentGpuViewJson.Default.SharedGpuConnection)??throw new GameException("DEV_GPU_CONNECTION_JSON");
            try
            {
                if(connection.ProducerProcessId!=client.ProcessId||connection.ConsumerProcessId!=Environment.ProcessId||connection.Width!=1920||connection.Height!=1080)throw new GameException("DEV_GPU_CONNECTION_PID");
                // Receipt transfers ownership before import. On constructor failure, the consumer closes duplicates.
                client.GpuCommand("gpuImported",token:connection.Id.ToString("D")).GetAwaiter().GetResult();
            }
            catch{client.Kill();SharedGpuConnection.CloseUnimportedHandles(connection);throw;}
            gpuConnection=connection;gpuPresenter=new(gpuWindow,connection);gpuRenderEpoch=client.CurrentView.RenderEpoch;lastPresentedGpu=0;
            gpuPresentReceiptCursor=0;if(config.GpuPresentContexts!=0)gpuPresenter.PreparePipelinedPresentation(config.GpuPresentContexts);
        }
        var reply=client.GpuReply;
        if(captureDiagnostic||reply?.Frame is null)reply=client.GpuCommand("gpuFrame").GetAwaiter().GetResult();
        var frame=reply.Frame??throw new GameException("DEV_GPU_FRAME_MISSING");
        var shared=JsonSerializer.Deserialize(frame.SharedFrameJson,DevelopmentGpuViewJson.Default.SharedGpuFrame)??throw new GameException("DEV_GPU_FRAME_JSON");
        if(shared.ConnectionId!=gpuConnection!.Id||shared.Sequence!=frame.Key.FrameSequence||shared.Sequence<lastPresentedGpu)throw new GameException("DEV_GPU_PRESENT_BINDING");
        if(shared.Sequence==lastPresentedGpu)return; // A binary ready semaphore is consumed exactly once.
        var presenter=gpuPresenter!;
        var release=config.GpuPresentContexts==0?presenter.Present(shared,captureDiagnostic):presenter.PresentPipelined(shared,captureDiagnostic,config.GpuPresentContexts);
        RecordGpuPresentCompletions(presenter);client.PendingGpuRelease=JsonSerializer.Serialize(release,DevelopmentGpuViewJson.Default.SharedGpuRelease);lastPresentedGpu=shared.Sequence;UpdateGpuPresentRate();
    }
    private void RetireGpuPresenter()
    {
        if(gpuPresenter is null)return;
        var old=gpuPresenter;var connection=gpuConnection!;gpuPresenter=null;gpuConnection=null;
        old.Dispose();RecordGpuPresentCompletions(old);gpuRetirements.Add(new(connection.ProducerProcessId,connection.Id,old.Resources(),old.Observation()));
        Directory.CreateDirectory(config.Output);File.WriteAllText(Path.Combine(config.Output,"gpu-consumer-retirements.json"),JsonSerializer.Serialize(gpuRetirements.ToArray(),DevelopmentGpuViewJson.Default.DevelopmentGpuConsumerRetirementArray),DevelopmentFormat.Utf8);
        if(gpuClient is{} client&&!client.Exited)
        {
            // Dispose above destroys both the active and any prepared imports. Acknowledge each exact
            // producer generation before the ordinary active-connection disconnect.
            if(pendingGpuReplacement is{} pending)client.GpuCommand("gpuReplaceCancel",token:pending.ToString("D")).GetAwaiter().GetResult();
            if(retiringGpuReplacement is{} retiring)client.GpuCommand("gpuReplaceRetire",retiredConnection:retiring.ToString("D")).GetAwaiter().GetResult();
            client.GpuCommand("gpuDisconnect").GetAwaiter().GetResult();
        }
        if(gpuClient is{} retiredClient)Controller.CompleteGpuRetirement(retiredClient);
        pendingGpuReplacement=null;retiringGpuReplacement=null;gpuClient=null;
    }
    private void PickGpu(int x,int y)
    {
        var frame=Accepted.Frame;if(frame is null)return;
        int px=Math.Clamp((int)((long)x*frame.Width/gpuWidth),0,frame.Width-1),py=Math.Clamp((int)((long)y*frame.Height/gpuHeight),0,frame.Height-1);
        var ids=Convert.FromBase64String(frame.ObjectIdsUInt32LittleEndianBase64);uint id=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan((py*frame.Width+px)*4));
        if(id!=0){selected=id;UpdateInspector();}
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(SharedGpuConnection))]
[JsonSerializable(typeof(SharedGpuFrame))]
[JsonSerializable(typeof(SharedGpuRelease))]
[JsonSerializable(typeof(SharedGpuResources))]
[JsonSerializable(typeof(SharedGpuDiagnosticObservation))]
[JsonSerializable(typeof(SharedGpuPresentObservation))]
[JsonSerializable(typeof(DevelopmentGpuConsumerRetirement[]))]
internal partial class DevelopmentGpuViewJson:JsonSerializerContext;
internal static partial class NativeWindow
{
    [LibraryImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW",StringMarshalling=StringMarshalling.Utf16,SetLastError=true)]internal static partial nint CreateWakeup(nint attributes,string? name,uint flags,uint access);
    [LibraryImport("kernel32.dll",EntryPoint="SetWaitableTimer",SetLastError=true)]internal static partial int ArmWakeup(nint timer,in long due,int period,nint callback,nint argument,int resume);
    [LibraryImport("user32.dll",EntryPoint="MsgWaitForMultipleObjectsEx",SetLastError=true)]internal static unsafe partial uint WaitForInput(uint count,nint* handles,uint milliseconds,uint mask,uint flags);
    [LibraryImport("user32.dll",EntryPoint="MoveWindow")]internal static partial int Move(nint window,int x,int y,int width,int height,int repaint);
    [LibraryImport("user32.dll",EntryPoint="GetClientRect")]internal static partial int ClientRect(nint window,out Rect rect);
}
