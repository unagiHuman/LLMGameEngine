using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Diagnostics;

namespace Engine.DebugConsole;

internal sealed unsafe class DiagnosticGameViewHost:IDisposable
{
    internal const int PlayId=301,PauseId=302,StepId=303,ResetId=304,CaptureId=305,RunId=306,CheckpointId=307,RestoreId=308,KillId=309,PingId=310;
    private static readonly Dictionary<nint,DiagnosticGameViewHost> Hosts=[];
    private readonly Dictionary<int,nint> controls=[];private readonly string className="LlmDiagnosticView-"+Guid.NewGuid().ToString("N");
    private readonly nint module;private readonly string output;private nint window,inspector;private Task<RunnerReply>? pending;private int captures;
    private bool playing;private CourseCheckpoint? checkpoint;
    internal DiagnosticClient Client {get;}
    internal byte[] Rgba {get;private set;}=[];
    internal int PaintCalls {get;private set;}
    internal int NativePaintDcCount {get;private set;}
    internal int GdiCopiedScanlines {get;private set;}
    internal int PingCount {get;private set;}
    internal int ControlCount=>controls.Count+1;
    internal bool HasNativeWindow=>window!=0&&NativeWindow.IsWindow(window)!=0;
    internal string? LastError {get;private set;}
    internal List<string> Captures {get;}=[];
    internal Dictionary<int,int> RoutedCommands {get;}=[];
    internal DiagnosticGameViewHost(string runner,string? dotnet,string scene,string input,string vertex,string fragment,string directory,bool hidden)
    {
        output=directory;Client=new(runner,dotnet,scene,input,vertex,fragment,output);module=NativeWindow.Module(null);nint name=Marshal.StringToHGlobalUni(className);
        try
        {
            var cls=new NativeWindow.WindowClass {Procedure=(nint)(delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nint>)&Procedure,Instance=module,ClassName=name,Background=(nint)6};
            if(NativeWindow.Register(ref cls)==0)throw new DiagnosticException("WINDOW_REGISTER");window=NativeWindow.Create(hidden?0x08000000u:0,className,"C# Engine Diagnostics — separate Runner",0x02cf0000,100,100,1100,650,0,0,module,0);
            if(window==0)throw new DiagnosticException("WINDOW_CREATE");Hosts.Add(window,this);
            string[] buttons=["Play","Pause","Step","Reset","Capture","Run input","Checkpoint","Restore","Kill Runner","Ping UI"];
            for(int i=0;i<buttons.Length;i++)controls.Add(PlayId+i,Child("BUTTON",buttons[i],10+i*106,10,100,35,PlayId+i));
            inspector=Child("STATIC","Waiting for separate Runner...",750,70,320,512,311);
            nint scope=Child("STATIC","Runner owns live State and GPU.\r\nLow-frequency validated readback.\r\n\r\nReference replay is separate from\r\nobserved live prefix.\r\n\r\nglTF mesh/material cook is CPU-only;\r\nthis canvas draws W11 course boxes.",10,70,200,512,312);controls.Add(312,scope);
            Begin("hello");if(!hidden){NativeWindow.Show(window,1);NativeWindow.SetTimer(window,1,16,0);NativeWindow.Update(window);}
            if(hidden)WaitPending();
        }
        catch{Dispose();throw;}finally{Marshal.FreeHGlobal(name);}
    }
    private nint Child(string type,string text,int x,int y,int width,int height,int id)
    {nint child=NativeWindow.Create(0,type,text,0x50000000,x,y,width,height,window,(nint)id,module,0);if(child==0)throw new DiagnosticException("CONTROL_CREATE");return child;}
    private void Begin(string action,CourseCheckpoint? restore=null)
    {if(pending is not null)throw new DiagnosticException("IPC_BUSY");pending=Client.Request(action,restore);}
    private void Poll()
    {
        if(pending is not null&&pending.IsCompleted)
        {
            var completed=pending;pending=null;RunnerReply reply=completed.GetAwaiter().GetResult();if(reply.Checkpoint is not null)checkpoint=reply.Checkpoint;
            Rgba=Convert.FromBase64String(reply.Frame!.RgbaBase64);UpdateInspector();NativeWindow.Invalidate(window,0,0);NativeWindow.Update(window);
        }
        if(Client.Exited){playing=false;Client.SaveStderr();UpdateInspector();return;}
        if(playing&&pending is null&&Client.LastFrame is not null)
        {using var document=System.Text.Json.JsonDocument.Parse(Client.LastFrame.CanonicalState);if(document.RootElement.GetProperty("status").GetString()=="RUNNING")Begin("step");else playing=false;}
    }
    internal void WaitPending()
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();while(pending is not null)
        {NativeWindow.Send(window,NativeWindow.Timer,1,0);if(watch.Elapsed>TimeSpan.FromSeconds(35))throw new DiagnosticException("IPC_TIMEOUT");if(LastError is not null)throw new DiagnosticException(LastError);Thread.Sleep(5);}
    }
    internal void Click(int id){NativeWindow.Send(controls[id],NativeWindow.ButtonClick,0,0);if(id!=PlayId)WaitPending();}
    internal void TimerMessage()=>NativeWindow.Send(window,NativeWindow.Timer,1,0);
    internal void PaintMessage()=>NativeWindow.Send(window,NativeWindow.Paint,0,0);
    private void Route(int id)
    {
        RoutedCommands[id]=RoutedCommands.TryGetValue(id,out int value)?value+1:1;
        switch(id)
        {
            case PlayId:playing=true;break;case PauseId:playing=false;break;
            case StepId:playing=false;Begin("step");break;case ResetId:playing=false;Begin("reset");break;
            case CaptureId:if(pending is not null)throw new DiagnosticException("IPC_BUSY");string directory=Path.Combine(output,"capture-"+(++captures).ToString("D4",CultureInfo.InvariantCulture));Client.SaveLastFrame(directory);Captures.Add(directory);break;
            case RunId:playing=false;Begin("run");break;case CheckpointId:playing=false;Begin("checkpoint");break;
            case RestoreId:playing=false;if(checkpoint is null)throw new DiagnosticException("CHECKPOINT_MISSING");Begin("restore",checkpoint);break;
            case KillId:playing=false;Client.Kill();break;case PingId:PingCount++;break;
        }
        UpdateInspector();
    }
    private void UpdateInspector()
    {
        var frame=Client.LastFrame;NativeWindow.Text(inspector,$"Separate Runner PID {Client.ProcessId}\r\nConsole PID {Environment.ProcessId}\r\nRunner {(Client.Exited?"stopped":"alive")}\r\nTick {frame?.Tick}\r\nFrame {frame?.FrameNumber}\r\nSequence {frame?.Sequence}\r\n\r\nBuild {Client.BuildHash}\r\nState {frame?.StateSha256}\r\n\r\nLive complete: {frame?.LiveTraceComplete}\r\nReference replay: complete validation data\r\n\r\nLast frame retained after Runner stop.\r\nError: {LastError}");
    }
    private void PaintWindow()
    {
        nint dc=NativeWindow.BeginPaint(window,out NativeWindow.PaintData paint);PaintCalls++;
        try
        {
            if(dc==0)throw new DiagnosticException("PAINT_DC");NativePaintDcCount++;if(Rgba.Length==0)return;byte[] bgra=Rgba.ToArray();for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);
            var bitmap=new NativeWindow.BitmapInfo{Size=40,Width=256,Height=-256,Planes=1,Bits=32,ImageBytes=(uint)bgra.Length};nint memory=NativeWindow.CreateDc(dc);if(memory==0)throw new DiagnosticException("PAINT_MEMORY_DC");nint dib=0,previous=0;
            try
            {
                var surface=new NativeWindow.BitmapInfo{Size=40,Width=512,Height=-512,Planes=1,Bits=32,ImageBytes=512*512*4};dib=NativeWindow.CreateBitmap(memory,ref surface,0,out _,0,0);if(dib==0)throw new DiagnosticException("PAINT_DIB");previous=NativeWindow.SelectObject(memory,dib);int copied;
                fixed(byte* data=bgra)copied=NativeWindow.Stretch(memory,0,0,512,512,0,0,256,256,data,ref bitmap,0,0x00cc0020);if(copied<=0)throw new DiagnosticException("PAINT_SCANLINES");GdiCopiedScanlines+=copied;
                if(NativeWindow.Copy(dc,220,70,512,512,memory,0,0,0x00cc0020)==0)throw new DiagnosticException("PAINT_COPY");
            }
            finally{if(previous!=0)NativeWindow.SelectObject(memory,previous);if(dib!=0)NativeWindow.DeleteObject(dib);NativeWindow.DeleteDc(memory);}
        }
        finally{NativeWindow.EndPaint(window,ref paint);}
    }
    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static nint Procedure(nint window,uint message,nuint wParam,nint lParam)
    {
        if(!Hosts.TryGetValue(window,out DiagnosticGameViewHost? host))return NativeWindow.Default(window,message,wParam,lParam);
        try
        {
            if(message==NativeWindow.Command&&(wParam>>16)==0){int id=(int)(wParam&0xffff);if(id is >=PlayId and <=PingId){host.Route(id);return 0;}}
            if(message==NativeWindow.Timer){host.Poll();return 0;}if(message==NativeWindow.Paint){host.PaintWindow();return 0;}if(message==NativeWindow.Destroy){NativeWindow.Quit(0);return 0;}
        }
        catch(Exception error){host.LastError=error.GetType().Name+":"+error.Message;host.playing=false;try{host.UpdateInspector();}catch(Exception){}}
        return NativeWindow.Default(window,message,wParam,lParam);
    }
    internal void MessageLoop()
    {while(true){int result=NativeWindow.GetMessage(out NativeWindow.Message message,0,0,0);if(result==0)break;if(result<0)throw new DiagnosticException("MESSAGE_LOOP");NativeWindow.Translate(ref message);NativeWindow.Dispatch(ref message);}}
    public void Dispose()
    {if(window!=0){NativeWindow.KillTimer(window,1);NativeWindow.DestroyWindow(window);Hosts.Remove(window);window=0;}NativeWindow.Unregister(className,module);Client.Dispose();}
}
