using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsWalk;

internal sealed record WalkUiEvent(int Control,string Action,long BeforeTick,long AfterTick,bool Applied,string? Failure);
internal sealed record WalkWindowReport(long Handle,bool Visible,int Frames,int Paints,string RgbaHash,WalkUiEvent[] Events,
    ForwardNativeResources Resources,VulkanDeviceInfo Device,string? Failure);

internal sealed unsafe class PhysicsWalkWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint window,uint message,nuint wp,nint lp);
    private static readonly Dictionary<nint,PhysicsWalkWindow> Views=[];
    private readonly WindowProcedure procedure=Route;
    private readonly string className="PhysicsWalk-"+Guid.NewGuid().ToString("N");
    private readonly nint instance=NativeWalk.Module(null);
    private readonly ForwardRenderer renderer;
    private readonly ForwardPreparedPreview prepared;
    private readonly PhysicsWalkPresentation presentation;
    private readonly string output;
    private readonly Dictionary<int,nint> controls=[];
    private readonly List<WalkUiEvent> events=[];
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private PhysicsWalkGame game=new();
    private nint window,hud,status;
    private long handle;
    private bool registered,disposed,visible,paused=true,left,right,front,back;
    private double scheduled,nextFrame;
    private int frames,paints;
    private byte[] rgba=[],bgra=[];
    private string? failure;
    internal const int RunId=100,StepId=101,JumpId=102,WalkId=103,SaveId=104,LoadId=105,ReplayId=106,ResetId=107,FloorId=108;
    internal PhysicsWalkWindow(ForwardShaderPaths shaders,string build,string output,PhysicsWalkGame? initial=null)
    {
        this.output=output;game=initial is null?new():PhysicsWalkGame.Load(initial.Save());presentation=new(build);renderer=new(shaders);
        try
        {
            rgba=renderer.CaptureDevelopment(presentation.Frame(game)).ColorRgba;SetPixels();frames=1;prepared=renderer.PrepareDevelopmentPreview();
            NativeWalk.Dpi(-4);nint name=Marshal.StringToHGlobalUni(className);
            try{var wc=new NativeWalk.WindowClass{Procedure=Marshal.GetFunctionPointerForDelegate(procedure),Instance=instance,Background=6,ClassName=name};if(NativeWalk.Register(ref wc)==0)throw new InvalidOperationException("WALK_WINDOW_REGISTER");registered=true;}finally{Marshal.FreeHGlobal(name);}
            window=NativeWalk.Create(0,className,"Physics Walk | reach the raised step",0x00ca0000,80,60,1050,730,0,0,instance,0);
            if(window==0)throw new InvalidOperationException("WALK_WINDOW_CREATE");Views.Add(window,this);handle=(long)window;
            Child("STATIC","PHYSICS WALK — walk from the moving floor onto the raised step",12,10,1008,25,0);
            string[] labels=["Run / Pause","Step","Jump","Walk +X","Save","Load","Replay","Reset"];
            for(int i=0;i<labels.Length;i++)controls[100+i]=Child("BUTTON",labels[i],12+i*110,42,102,32,100+i);
            hud=Child("STATIC","",552,96,460,350,0);status=Child("STATIC","",552,456,460,115,0);
            controls[FloorId]=Child("BUTTON","Move floor",552,584,210,32,FloorId);
            Child("STATIC","Arrows: hold to move | Space: jump | P: run/pause | N: step | F: floor\r\nS/L: save/load | R: replay | Home: reset | Escape: close",12,624,1008,46,0);
            if(NativeWalk.ClientRect(window,out var client)==0||client.Right<1024||client.Bottom<682)throw new InvalidOperationException("WALK_LAYOUT_CLIPPED");
            Refresh();NativeWalk.Show(window,5);NativeWalk.Update(window);NativeWalk.Foreground(window);visible=NativeWalk.Visible(window)!=0;
            if(!visible)throw new InvalidOperationException("WALK_NOT_VISIBLE");
        }
        catch{Dispose();throw;}
    }
    private nint Child(string type,string text,int x,int y,int width,int height,int id)
    {var child=NativeWalk.Create(0,type,text,0x50010000,x,y,width,height,window,id,instance,0);if(child==0)throw new InvalidOperationException("WALK_CONTROL_CREATE");return child;}
    private static nint Route(nint h,uint m,nuint w,nint l)=>Views.TryGetValue(h,out var view)?view.Message(h,m,w,l):NativeWalk.Default(h,m,w,l);
    private nint Message(nint h,uint m,nuint w,nint l)
    {
        try
        {
            if(m==0x111){Action((int)(w&0xffff));return 0;}
            if(m is 0x100 or 0x101){Key((int)w,m==0x100,l);return 0;}
            if(m==0x0f){var dc=NativeWalk.BeginPaint(h,out var p);try{Paint(dc);}finally{NativeWalk.EndPaint(h,ref p);}return 0;}
            if(m==0x318){Paint((nint)w);return 0;}
            if(m==0x10){File.WriteAllBytes(Path.Combine(output,"final.phywalk"),game.Save());Capture("window.png");NativeWalk.Destroy(h);return 0;}
            if(m==2){Views.Remove(h);window=0;return 0;}
            if(m==0x08){left=right=front=back=false;return 0;}
            if((m==0x1c&&w==0)||(m==6&&(w&0xffff)==0))
            {if(left||right||front||back){ClearKeys();QueueDirection();}return 0;}
        }
        catch(Exception e){failure=e.Message;paused=true;if(m==0x10)NativeWalk.Destroy(h);else Refresh();return 0;}
        return NativeWalk.Default(h,m,w,l);
    }
    private void QueueDirection()
    {game.QueueInput(new(new(((right?1:0)-(left?1:0))*Fix64.Scale/64,0,((front?1:0)-(back?1:0))*Fix64.Scale/64),game.Session.PendingInput?.Input.Jump??false));}
    private void Key(int key,bool down,nint flags)
    {
        if(key is >=37 and <=40)
        {switch(key){case 37:left=down;break;case 39:right=down;break;case 38:front=down;break;case 40:back=down;break;}QueueDirection();Refresh();return;}
        if(!down||((long)flags&(1L<<30))!=0)return;
        int id=key switch{80=>RunId,78=>StepId,32=>JumpId,83=>SaveId,76=>LoadId,82=>ReplayId,36=>ResetId,70=>FloorId,_=>0};
        if(key==27)NativeWalk.Send(window,0x10,0,0);else if(id!=0)Action(id);
    }
    private void Action(int id)
    {
        long before=game.Tick;string action=id switch{100=>"run/pause",101=>"step",102=>"jump",103=>"walk",104=>"save",105=>"load",106=>"replay",107=>"reset",108=>"floor",_=>"unknown"};
        try
        {
            switch(id)
            {
                case RunId:paused=!paused;break;
                case StepId:paused=true;game.Step();break;
                case JumpId:game.QueueJump();break;
                case WalkId:game.QueueInput(new(new(Fix64.Scale/64,0,0),game.Session.PendingInput?.Input.Jump??false));break;
                case FloorId:game.QueueFloor();break;
                case SaveId:WriteSave();break;
                case LoadId:var info=new FileInfo(SavePath);if(!info.Exists||info.Length>PhysicsWalkGame.MaximumSaveBytes)throw new InvalidDataException("WALK_SAVE_SIZE");game.Restore(File.ReadAllBytes(SavePath));ClearKeys();paused=true;break;
                case ReplayId:game.Replay();ClearKeys();paused=true;break;
                case ResetId:game=new();ClearKeys();paused=true;break;
                default:return;
            }
            scheduled=clock.Elapsed.TotalSeconds;failure=null;events.Add(new(id,action,before,game.Tick,true,null));Draw();
        }
        catch(Exception e){paused=true;scheduled=clock.Elapsed.TotalSeconds;failure=e.Message;events.Add(new(id,action,before,game.Tick,false,failure));Refresh();}
    }
    private void ClearKeys(){left=right=front=back=false;}
    private string SavePath=>Path.Combine(output,"game.phywalk");
    private void WriteSave(){string pending=SavePath+".pending";File.WriteAllBytes(pending,game.Save());File.Move(pending,SavePath,true);}
    private void Refresh()
    {
        var s=game.Session;var p=s.GetPose(PhysicsWalkScene.ActorEntity);var c=s.Controller.State;
        string goal=game.GoalReached?"CLEAR — reached the raised step":"GOAL — stand on the raised step";
        NativeWalk.Text(hud,$"{goal}\r\nTick {game.Tick}/4096 | {(paused?"PAUSED":"RUNNING")} | 64Hz\r\nActor {s.ControllerEntity}\r\nGround {s.GroundEntity?.ToString()??"air"}\r\nPosition {(double)p.Position.XRaw/Fix64.Scale:F3}, {(double)p.Position.YRaw/Fix64.Scale:F3}, {(double)p.Position.ZRaw/Fix64.Scale:F3} m\r\nPending {game.PendingCount} | applied records {game.TapeCount}\r\nJump {s.PendingInput?.Input.Jump??false} | stage {c.StepProgress is not null}\r\nTrigger {string.Join(',',(game.LastStep?.TriggerEvents??[]).Select(e=>$"{e.Kind}:{e.ColliderA}/{e.ColliderB}"))}");
        NativeWalk.Text(status,failure is null?"Orange: capsule | Yellow: moving floor\r\nGrey: raised step and wall | Green: trigger\r\nWalk / Jump / Floor are recorded per Tick.\r\nSave preserves unapplied inputs.\r\nReplay checks the complete physics state.":"Operation rejected; game state retained\r\n"+failure);
    }
    private void SetPixels(){bgra=new byte[rgba.Length];for(int i=0;i<rgba.Length;i+=4){bgra[i]=rgba[i+2];bgra[i+1]=rgba[i+1];bgra[i+2]=rgba[i];bgra[i+3]=rgba[i+3];}}
    private void Draw(){rgba=renderer.CaptureDevelopmentPreview(prepared,presentation.Preview(game)).ColorRgba;SetPixels();frames++;Refresh();NativeWalk.Invalidate(window,0,0);NativeWalk.Update(window);}
    private void Paint(nint dc){if(bgra.Length==0)return;paints++;var info=new NativeWalk.BitmapInfo{Size=40,Width=256,Height=-256,Planes=1,Bits=32,ImageBytes=256*256*4};NativeWalk.StretchMode(dc,3);fixed(byte* p=bgra)NativeWalk.Stretch(dc,12,96,512,512,0,0,256,256,p,ref info,0,0x00cc0020);}
    private void Pump(){while(NativeWalk.Peek(out var m,0,0,0,1)!=0){if(m.Id is 0x100 or 0x101){Key((int)m.WParam,m.Id==0x100,m.LParam);continue;}NativeWalk.Translate(ref m);NativeWalk.Dispatch(ref m);}}
    internal void Run()
    {
        scheduled=clock.Elapsed.TotalSeconds;nextFrame=scheduled;
        while(window!=0)
        {
            Pump();if(window==0)break;double now=clock.Elapsed.TotalSeconds;
            if(paused)scheduled=now;
            else try{int catchup=0;while(now-scheduled>=1.0/64&&catchup++<4){if(game.Session.PendingInput is null&&(left||right||front||back))QueueDirection();game.Step();scheduled+=1.0/64;}if(now-scheduled>.1)scheduled=now;}
            catch(Exception e){paused=true;failure=e.Message;Refresh();}
            if(now>=nextFrame){try{Draw();}catch(Exception e){paused=true;failure=e.Message;Refresh();}nextFrame=now+1.0/30;}
            Thread.Sleep(1);
        }
    }
    private void Click(int id){NativeWalk.Send(controls[id],0x00f5,0,0);Pump();if(failure is not null)throw new InvalidOperationException(failure);}
    internal void Smoke()
    {
        Pump();Click(RunId);Click(RunId);
        NativeWalk.Send(window,0x100,39,1);NativeWalk.Send(window,0x1c,0,0);
        if(game.Session.PendingInput?.Input.Translation!=default(PhysicsVector3))throw new InvalidOperationException("WALK_GPU_FOCUS_RELEASE");
        NativeWalk.Send(window,0x101,39,unchecked((nint)0xc0000001));
        Click(WalkId);Click(FloorId);Click(SaveId);var pending=game.Save();File.WriteAllBytes(Path.Combine(output,"gpu-pending.phywalk"),pending);
        Capture("pending-window.png");Click(StepId);Click(LoadId);if(!pending.AsSpan().SequenceEqual(game.Save()))throw new InvalidOperationException("WALK_GPU_PENDING_LOAD");
        bool enter=false,exit=false,stepped=false;long carry=0;
        for(int i=0;i<80;i++)
        {Click(WalkId);Click(StepId);var result=game.LastStep!.Value;enter|=result.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Enter);exit|=result.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Exit);stepped|=result.Controller.State.Stepped;carry+=result.Controller.State.Carry.XRaw;}
        if(!game.GoalReached||!enter||!exit||!stepped||carry!=Fix64.Scale/4)throw new InvalidOperationException("WALK_GPU_GOAL");
        Capture("goal-window.png");Click(JumpId);Click(FloorId);Click(SaveId);pending=game.Save();Click(StepId);Click(LoadId);
        if(!pending.AsSpan().SequenceEqual(game.Save()))throw new InvalidOperationException("WALK_GPU_JUMP_PENDING");Click(StepId);
        var final=game.Save();Click(ReplayId);if(!final.AsSpan().SequenceEqual(game.Save()))throw new InvalidOperationException("WALK_GPU_REPLAY");
        File.WriteAllBytes(Path.Combine(output,"gpu-final.phywalk"),final);PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        NativeWalk.Send(window,0x10,0,0);Pump();if(window!=0)throw new InvalidOperationException("WALK_GPU_CLOSE");Dispose();
    }
    private void Capture(string name)
    {
        if(NativeWalk.WindowRect(window,out var r)==0)throw new InvalidOperationException("WALK_CAPTURE_RECT");int width=r.Right-r.Left,height=r.Bottom-r.Top;
        if(width is <1 or >2048||height is <1 or >2048)throw new InvalidOperationException("WALK_CAPTURE_BOUNDS");
        var info=new NativeWalk.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=(uint)(width*height*4)};
        nint dc=NativeWalk.CreateDc(0),bitmap=0,old=0;
        try{if(dc==0)throw new InvalidOperationException("WALK_CAPTURE_DC");bitmap=NativeWalk.CreateBitmap(dc,ref info,0,out var bits,0,0);if(bitmap==0||bits==0)throw new InvalidOperationException("WALK_CAPTURE_BITMAP");old=NativeWalk.SelectObject(dc,bitmap);NativeWalk.Send(window,0x317,(nuint)dc,0x1e);NativeWalk.Flush();var bytes=new byte[width*height*4];Marshal.Copy(bits,bytes,0,bytes.Length);for(int i=0;i<bytes.Length;i+=4){(bytes[i],bytes[i+2])=(bytes[i+2],bytes[i]);bytes[i+3]=255;}PngCapture.Write(Path.Combine(output,name),bytes,width,height);}
        finally{if(old!=0)NativeWalk.SelectObject(dc,old);if(bitmap!=0)NativeWalk.DeleteObject(bitmap);if(dc!=0)NativeWalk.DeleteDc(dc);}
    }
    internal WalkWindowReport Report()=>new(handle,visible,frames,paints,Program.Hash(rgba),events.ToArray(),renderer.Resources(),renderer.DeviceInfo,failure);
    public void Dispose()
    {if(disposed)return;disposed=true;try{if(window!=0)NativeWalk.Destroy(window);}finally{try{renderer.Dispose();}finally{if(registered){NativeWalk.Unregister(className,instance);registered=false;}GC.KeepAlive(procedure);}}}
}
