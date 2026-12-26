using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Gameplay;
using Engine.Core.Timing;
namespace Engine.Gameplay.Windows;
public sealed record GameViewImage(int Width,int Height,byte[] Rgba);
public sealed record NativeUiObservation(uint Message,int ControlId,string Action,string BeforeCanonicalState,string AfterCanonicalState,bool Applied,string? Code);
public sealed record ControllerObservation(uint UserIndex,uint Result,uint Packet,short LeftX,ushort Buttons,string Scope);
public sealed record NativeControlCapture(string Role,int ControlId,long WindowHandle,uint Message,string Text,int X,int Y,int Width,int Height,int DistinctRgbColors);
public sealed record NativeWindowCapture(string Api,int Width,int Height,string CoordinateSpace,int GameViewX,int GameViewY,int GameViewWidth,int GameViewHeight,int GpuSourceWidth,int GpuSourceHeight,string GpuSourceRgbaSha256,string GpuDisplayRgbSha256,int NonzeroRgbPixels,int ComparedGpuPixels,int MatchingGpuPixels,bool GpuRgbExact,int PrintClientCalls,bool StateHeld,NativeControlCapture[] Controls);
public sealed record WindowObservation(string Status,int ProcessId,long WindowHandle,bool Visible,NativeUiObservation[] Ui,ControllerObservation[] Controllers,SoundObservation[] Sounds,string FinalCanonicalState,string ScreenshotPath,string ScreenshotSha256,string[] Unverified)
{public uint SelectedObjectId{get;init;} public string InspectorText{get;init;}="";public NativeWindowCapture? Capture{get;init;}}
/// <summary>Windows host for engine-owned fixed updates; rendering never supplies simulation time.</summary>
public sealed unsafe partial class WindowsGameView:IDisposable
{
    private static readonly Dictionary<nint,WindowsGameView> Views=[];
    private readonly IGameModule module; private readonly string savePath; private readonly Func<GameSession,GameViewImage> render; private readonly bool visible; private readonly Func<uint,bool,string>? inspect;
    private readonly string className="GravityGate-"+Guid.NewGuid().ToString("N"); private readonly nint instance=NativeGame.Module(null); private nint window,heading,inspector; private readonly Dictionary<int,nint> buttons=[];
    private GameSession session; private InputRouter router; private List<InputFrame> frames; private bool left,right,controllerA; private int priorAxis; private bool disposed;
    private GameViewImage? image; private readonly List<NativeUiObservation> ui=[]; private readonly List<ControllerObservation> controllers=[]; private readonly List<SoundObservation> sounds=[]; private FixedStepLoop fixedLoop=new(); private string? error; private string lastUi="";private bool syntheticKey;private uint selected=1;
    private int printClientCalls;
    private readonly GameSmokeSession smoke = new();
    private readonly HashSet<string> smokeKeys = new(StringComparer.Ordinal);
    private static int SmokeKey(string control) => control.Length == 1 ? char.ToUpperInvariant(control[0]) : control switch
    { "space"=>32,"enter"=>13,"escape"=>27,"left"=>37,"up"=>38,"right"=>39,"down"=>40,_=>throw new ArgumentException("GAME_SMOKE_KEY: unsupported legacy control "+control) };
    private readonly Func<bool> fixedUpdate;
    public GameSession Session=>session;
    public WindowsGameView(IGameModule module,Func<GameSession,GameViewImage> render,string savePath,bool visible,Func<uint,bool,string>? inspect=null)
    {
        this.module=module;this.render=render;this.savePath=savePath;this.visible=visible;this.inspect=inspect;fixedUpdate=TryFixedUpdate;
        var empty=new InputTape(1,InputRouter.Default,new InputRouter(InputRouter.Default).BindingSha256,[],[]);session=new(module,empty,true);router=new(empty.Profile);frames=[];
        fixed(char* name=className){var wc=new NativeGame.WindowClass{Procedure=(nint)(delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nint>)&Procedure,Instance=instance,ClassName=(nint)name,Background=6};if(NativeGame.Register(ref wc)==0)throw new GameException("WINDOW_REGISTER");}
        window=NativeGame.Create(0,className,"Gravity Gate",0x00cf0000,100,100,820,710,0,0,instance,0); if(window==0)throw new GameException("WINDOW_CREATE"); Views[window]=this;
        heading=NativeGame.Create(0,"STATIC","",0x50000000,12,10,760,64,window,0,instance,0);inspector=NativeGame.Create(0,"EDIT","Select an object to inspect its fields and game source.",0x50200804,12,600,768,64,window,0,instance,0);Refresh();if(visible)NativeGame.Show(window,5);NativeGame.Update(window);
        RebaseFixedClock(Stopwatch.GetTimestamp());
    }
    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static nint Procedure(nint hwnd,uint message,nuint wp,nint lp)
    {
        if(Views.TryGetValue(hwnd,out var view)) try {if(message==NativeGame.Command){view.Route((int)(wp&0xffff),message);return 0;} if(message==0x100||message==0x101){view.Keyboard((int)wp,message==0x100,lp);return 0;} if(message is 0x246 or 0x245 or 0x247){view.Pointer((uint)(wp&0xffff),message);return 0;} if(message==NativeGame.Paint){view.Paint();return 0;} if(message==0x318){view.printClientCalls++;view.Draw((nint)wp);return 0;} if(message==NativeGame.Destroy){Views.Remove(hwnd);view.window=0;return 0;}} catch(Exception e){view.error=e is GameException g?g.Code:e.GetType().Name;return 0;}
        return NativeGame.Default(hwnd,message,wp,lp);
    }
    private void Refresh()
    {
        string uiShape=string.Join("|",session.Ui().Select(x=>x.Id+":"+x.Label));if(uiShape!=lastUi){foreach(nint child in buttons.Values)NativeGame.DestroyWindow(child);buttons.Clear();int y=90;foreach(var element in session.Ui()){nint button=NativeGame.Create(0,"BUTTON",element.Label,0x50010000,550,y,230,34,window,element.Id,instance,0);if(button==0)throw new GameException("WINDOW_BUTTON");buttons[element.Id]=button;y+=44;}foreach(var item in new[]{(201,"Select sphere"),(202,"Select gate"),(203,"Select goal"),(204,"Jump to game source")}){nint button=NativeGame.Create(0,"BUTTON",item.Item2,0x50010000,550,450+(item.Item1-201)*36,230,30,window,item.Item1,instance,0);buttons[item.Item1]=button;}lastUi=uiShape;}
        string phase=session.State.Phase;NativeGame.Text(heading,(phase=="title"?"GRAVITY GATE":phase=="goal"?"CLEAR!":"Gravity Gate — "+phase)+"\r\nMove: Left / "+(session.State.Settings.MoveKey==68?"D":"Right")+"   G: open gate   P / Escape: pause   Reach the blue goal."+(phase is not ("title" or "goal")&&session.RecordingFull?"\r\nThe input recording is full: save, load or restart.":""));
        image=render(session);NativeGame.Invalidate(window,0,1);NativeGame.Update(window);
    }
    private void Route(int id,uint message)
    {
        if(id is >=201 and <=204){string canonical=GameFormat.Canonical(session.State);if(id<204)selected=id==201?1u:id==202?3u:4u;string? text=inspect?.Invoke(selected,id==204);if(text is not null)NativeGame.Text(inspector,text);ui.Add(new(message,id,id==204?"code-jump":"select",canonical,GameFormat.Canonical(session.State),true,null));Refresh();return;}
        var element=session.Ui().SingleOrDefault(x=>x.Id==id);if(element is null)throw new GameException("UI_CONTROL_UNKNOWN");string before=GameFormat.Canonical(session.State);GameResult result;
        if(element.Action=="load") {if(!File.Exists(savePath))result=new(false,"SAVE_MISSING",before,GameFormat.Hash(before));else{try{var save=GameSaveStore.Read(savePath);result=session.Restore(save);if(result.Applied){router=new(save.InputTape.Profile);foreach(var packet in save.InputTape.RawPackets)router.Route(packet);frames=save.InputTape.Frames.ToList();left=right=false;priorAxis=0;}}catch(GameException e){result=new(false,e.Code,before,GameFormat.Hash(before));}}}
        else {result=session.Handle(new(session.NextUiSequence,element.Action,element.Value));if(result.Applied&&element.Action=="save")try{GameSaveStore.Write(savePath,session.Snapshot());}catch(GameException e){result=result with{Applied=false,Code=e.Code};}if(result.Applied&&element.Action=="reset"){var empty=new InputTape(1,InputRouter.Default,new InputRouter(InputRouter.Default).BindingSha256,[],[]);session=new(module,empty,true);router=new(empty.Profile);frames=[];left=right=false;priorAxis=0;}}
        ui.Add(new(message,id,element.Action,before,GameFormat.Canonical(session.State),result.Applied,result.Code));Refresh();RebaseFixedClock(Stopwatch.GetTimestamp());
    }
    public void Click(int id){if(!buttons.TryGetValue(id,out var button))throw new GameException("UI_CONTROL_MISSING");NativeGame.Send(button,NativeGame.ButtonClick,0,0);if(error is not null)throw new GameException(error);}
    public void SyntheticKeyboard(int key,bool down){syntheticKey=true;try{NativeGame.Send(window,down?0x100u:0x101u,(nuint)key,down?1:unchecked((nint)0xc0000001));}finally{syntheticKey=false;}if(error is not null)throw new GameException(error);}
    private void Keyboard(int key,bool down,nint lp)
    {
        if(down&&(key==27||key==80)){if(session.State.Phase=="playing")Click(103);else if(session.State.Phase=="paused")Click(104);return;}
        string device=syntheticKey?"explicit-synthetic-WM_KEY-message":"win32-keyboard";int flags=unchecked((int)lp);if(key==37||key==65||key==session.State.Settings.MoveKey){if(key==37||key==65)left=down;else right=down;Record("keyboard",device,"right",(right?1:0)-(left?1:0),"sample",flags,Math.Max(1,flags&0xffff),0,0,0,key,down?1:0);}
        else if(key==71)Record("keyboard",device,"gate",down?1:0,down?"down":"up",flags,Math.Max(1,flags&0xffff),0,0,0,key,down?1:0);
    }
    private void Pointer(uint id,uint message)
    {
        if(NativeDevices.Touch(id,out var info)==0)return;bool up=message==0x247;int value=up?0:Math.Clamp((info.Pointer.Pixel.X-500)*128,-32768,32767);string control=info.Pointer.Pixel.Y<250?"gate":"drive";if(control=="gate")value=up?0:1;
        Record("touch","win32-pointer",control,value,up?"up":message==0x246?"down":"sample",unchecked((int)info.Pointer.Flags),1,(int)id,info.Pointer.Pixel.X,info.Pointer.Pixel.Y,(int)message,(int)info.Pressure);
    }
    public void SyntheticTouch(int axis,bool gate){Record("touch","explicit-synthetic-touch","drive",axis,"sample");if(gate)Record("touch","explicit-synthetic-touch","gate",1,"down");}
    private void Record(string source,string device,string control,int value,string edge,int nativeFlags=0,int repeats=1,int pointer=0,int x=0,int y=0,int nativeCode=0,int nativeValue=0)
    {
        if(session.State.Phase is "title" or "goal"||session.RecordingFull)return;
        long tick=session.State.Tick+1;var packet=new RawInputPacket(router.Sequence+1,tick,source,device,control,value,edge,nativeFlags,repeats,pointer,x,y,nativeCode,nativeValue);var action=router.Route(packet);
        while(frames.Count<tick)frames.Add(new(frames.Count+1,[]));if(action is not null)frames[(int)tick-1]=frames[(int)tick-1] with{Events=[..frames[(int)tick-1].Events,action]};
        var tape=new InputTape(1,InputRouter.Default,router.BindingSha256,router.CaptureRaw(),frames.ToArray());var result=session.BindRecording(tape);if(!result.Applied)throw new GameException(result.Code!);
    }
    public ControllerObservation PollController()
    {
        uint result=NativeDevices.Controller(0,out var s);var observation=new ControllerObservation(0,result,s.Packet,s.Pad.LeftX,s.Pad.Buttons,"actual XInputGetState; hardware connection not assumed");controllers.Add(observation);
        if(result==0&&session.State.Phase=="playing"){if(s.Pad.LeftX!=priorAxis||s.Pad.LeftX!=0){Record("controller","xinput-user-0","leftX",s.Pad.LeftX,"sample",nativeFlags:s.Pad.Buttons,nativeCode:(int)s.Packet);priorAxis=s.Pad.LeftX;} bool a=(s.Pad.Buttons&0x1000)!=0;if(a!=controllerA){Record("controller","xinput-user-0","a",a?1:0,a?"down":"up",nativeFlags:s.Pad.Buttons,nativeCode:(int)s.Packet);controllerA=a;}}return observation;
    }
    public void Tick()
    {
        if(session.State.Phase!="playing")return;
        FixedTick();Refresh();RebaseFixedClock(Stopwatch.GetTimestamp());
    }
    private bool FixedTick()
    {
        if(session.State.Phase!="playing")return false;
        // A full recording pauses the game (as the browser host does); saving, loading and restarting stay available.
        if(session.RecordingFull){session.Handle(new(session.NextUiSequence,"pause"));return false;}
        var old=session.State;
        if(frames.Count==old.Tick)frames.Add(new(old.Tick+1,[]));var bind=session.BindRecording(new(1,InputRouter.Default,router.BindingSha256,router.CaptureRaw(),frames.ToArray()));if(!bind.Applied)throw new GameException(bind.Code!);var step=session.Advance();if(!step.Applied)throw new GameException(step.Code!);
        Cue(old,session.State);return true;
    }
    private void RebaseFixedClock(long timestamp)
    {
        if(fixedLoop.TickHz!=session.FixedTicksPerSecond)fixedLoop=new(Stopwatch.Frequency,session.FixedTicksPerSecond);
        fixedLoop.Reset(timestamp,session.State.Phase!="playing");
    }
    private bool TryFixedUpdate()
    {
        if(window==0||session.State.Phase!="playing")return false;
        PollController();return FixedTick();
    }
    private void Cue(GameState before,GameState after){if(!before.Body.Grounded&&after.Body.Grounded)sounds.Add(WindowsAudio.Play("floor",220,after.Settings));if(before.GateOpen!=after.GateOpen)sounds.Add(WindowsAudio.Play("gate",660,after.Settings));if(before.Phase!="goal"&&after.Phase=="goal")sounds.Add(WindowsAudio.Play("clear",880,after.Settings));}
    public void Run()
    {
        while(window!=0)
        {
            while(PeekMessage(out var message,0,0,0,1)!=0)
            {if(message.Id is 0x100 or 0x101){Keyboard((int)message.WParam,message.Id==0x100,message.LParam);continue;}NativeGame.Translate(ref message);NativeGame.Dispatch(ref message);}
            if(window==0)break;
            if(error is not null)throw new GameException(error);
            if(smoke.Enabled)
            {
                if(!smoke.TryBeginFrame()){NativeGame.DestroyWindow(window);break;}
                foreach(string key in smokeKeys.Except(smoke.Keys))SyntheticKeyboard(SmokeKey(key),false);
                foreach(string key in smoke.Keys.Except(smokeKeys))SyntheticKeyboard(SmokeKey(key),true);
                smokeKeys.Clear();smokeKeys.UnionWith(smoke.Keys);
                if(session.State.Phase=="playing")Tick();else Refresh();continue;
            }
            long timestamp=Stopwatch.GetTimestamp();bool playing=session.State.Phase=="playing";
            if(fixedLoop.TickHz!=session.FixedTicksPerSecond||fixedLoop.IsPaused==playing)RebaseFixedClock(timestamp);
            if(playing)
            {
                var frame=fixedLoop.Advance(timestamp,session.FixedTicksPerSecond,fixedUpdate);
                // A catch-up batch renders its final accepted pose once.
                if(frame.StepCount>0||session.State.Phase!="playing")Refresh();
                if(session.State.Phase!="playing")RebaseFixedClock(Stopwatch.GetTimestamp());
            }
            Thread.Sleep(1);
        }
    }
    [LibraryImport("user32.dll",EntryPoint="PeekMessageW")] private static partial int PeekMessage(out NativeGame.Message message,nint window,uint minimum,uint maximum,uint remove);
    private void Draw(nint dc){if(image is not null){byte[] bgra=new byte[image.Rgba.Length];for(int i=0;i<bgra.Length;i+=4){bgra[i]=image.Rgba[i+2];bgra[i+1]=image.Rgba[i+1];bgra[i+2]=image.Rgba[i];bgra[i+3]=image.Rgba[i+3];}var info=new NativeGame.BitmapInfo{Size=40,Width=image.Width,Height=-image.Height,Planes=1,Bits=32,ImageBytes=(uint)bgra.Length};fixed(byte* bytes=bgra)NativeGame.Stretch(dc,12,84,512,512,0,0,image.Width,image.Height,bytes,ref info,0,0xcc0020);}} private void Paint(){nint dc=NativeGame.BeginPaint(window,out var paint);try{Draw(dc);}finally{NativeGame.EndPaint(window,ref paint);}}
    public WindowObservation Capture(string path)
    {
        const int w=820,h=710,gx=12,gy=84,gw=512,gh=512;const uint print=0x317;
        var source=image??throw new GameException("WINDOW_CAPTURE_NO_GPU_IMAGE");string stateBefore=GameFormat.Canonical(session.State);int priorPrints=printClientCalls;
        nint dc=NativeGame.CreateDc(0);if(dc==0)throw new GameException("WINDOW_CAPTURE_GDI");nint bitmap=0,old=0;
        try
        {
            var info=new NativeGame.BitmapInfo{Size=40,Width=w,Height=-h,Planes=1,Bits=32,ImageBytes=w*h*4};bitmap=NativeGame.CreateBitmap(dc,ref info,0,out nint bits,0,0);if(bitmap==0||bits==0)throw new GameException("WINDOW_CAPTURE_GDI");old=NativeGame.SelectObject(dc,bitmap);if(old==0||old==(nint)(-1))throw new GameException("WINDOW_CAPTURE_GDI");
            NativeGame.StretchMode(dc,3); // COLORONCOLOR: the frozen 256->512 GameView preserves each GPU RGB pixel in an integer 2x block.
            // PrintWindow may return success with black pixels for hidden HWNDs. Dispatch real native print messages instead.
            // Parent DefWindowProc sends WM_PRINTCLIENT to our ordinary GPU-to-GDI paint handler. No visibility predicate is requested.
            NativeGame.Send(window,print,(nuint)dc,0x0c);
            if(printClientCalls-priorPrints!=1||error is not null)throw new GameException(error??"WINDOW_CAPTURE_PRINTCLIENT");
            var controls=new List<NativeControlCapture>();
            void PrintControl(string role,int id,nint child)
            {
                if(NativeGame.WindowRect(child,out var rect)==0)throw new GameException("WINDOW_CAPTURE_CONTROL");var point=new NativeGame.Point{X=rect.Left,Y=rect.Top};if(NativeGame.ToClient(window,ref point)==0)throw new GameException("WINDOW_CAPTURE_CONTROL");int cw=rect.Right-rect.Left,ch=rect.Bottom-rect.Top;int saved=NativeGame.SaveDc(dc);if(saved==0)throw new GameException("WINDOW_CAPTURE_GDI");
                try{NativeGame.Viewport(dc,point.X,point.Y,out _);NativeGame.Clip(dc,0,0,cw,ch);NativeGame.Send(child,print,(nuint)dc,0x0e);}finally{NativeGame.RestoreDc(dc,saved);}
                controls.Add(new(role,id,child,print,ControlText(child),point.X,point.Y,cw,ch,0));
            }
            // DefWindowProc's PRF_CHILDREN skips children whose hidden ancestor makes them nonvisible. Enumerate our live standard controls explicitly.
            PrintControl("heading",0,heading);PrintControl("inspector",0,inspector);foreach(var button in buttons.OrderBy(x=>x.Key))PrintControl("button",button.Key,button.Value);
            if(NativeGame.Flush()==0)throw new GameException("WINDOW_CAPTURE_GDI");byte[] pixels=new byte[w*h*4];Marshal.Copy(bits,pixels,0,pixels.Length);
            for(int n=0;n<controls.Count;n++){var c=controls[n];var colors=new HashSet<int>();for(int y=Math.Max(0,c.Y+3);y<Math.Min(h,c.Y+c.Height-3);y++)for(int x=Math.Max(0,c.X+3);x<Math.Min(w,c.X+c.Width-3);x++){int p=(y*w+x)*4;colors.Add(pixels[p]|pixels[p+1]<<8|pixels[p+2]<<16);}controls[n]=c with{DistinctRgbColors=colors.Count};}
            int nonzero=0,matching=0;for(int p=0;p<pixels.Length;p+=4)if((pixels[p]|pixels[p+1]|pixels[p+2])!=0)nonzero++;
            byte[] displayedRgb=new byte[gw*gh*3];for(int y=0;y<gh;y++)for(int x=0;x<gw;x++){int p=((gy+y)*w+gx+x)*4,q=(y*gw+x)*3,s=((y*source.Height/gh)*source.Width+x*source.Width/gw)*4;displayedRgb[q]=pixels[p+2];displayedRgb[q+1]=pixels[p+1];displayedRgb[q+2]=pixels[p];if(pixels[p+2]==source.Rgba[s]&&pixels[p+1]==source.Rgba[s+1]&&pixels[p]==source.Rgba[s+2])matching++;}
            string stateAfter=GameFormat.Canonical(session.State);var observation=new NativeWindowCapture("SendMessageW(WM_PRINT->WM_PRINTCLIENT)+live standard child WM_PRINT -> GDI DIBSECTION",w,h,"client coordinates on 820x710 offscreen native DC; no desktop visibility required",gx,gy,gw,gh,source.Width,source.Height,GameFormat.Hash(source.Rgba),GameFormat.Hash(displayedRgb),nonzero,gw*gh,matching,matching==gw*gh,printClientCalls-priorPrints,stateBefore==stateAfter,controls.ToArray());
            using(var file=File.Create(path))using(var writer=new BinaryWriter(file)){writer.Write((ushort)0x4d42);writer.Write(54+pixels.Length);writer.Write(0);writer.Write(54);writer.Write(40);writer.Write(w);writer.Write(-h);writer.Write((ushort)1);writer.Write((ushort)32);writer.Write(0);writer.Write(pixels.Length);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(pixels);}
            bool passed=nonzero>0&&observation.GpuRgbExact&&observation.StateHeld&&controls.All(c=>string.IsNullOrEmpty(c.Text)||c.DistinctRgbColors>1);
            return new(passed?"passed":"failed",Environment.ProcessId,window,visible,ui.ToArray(),controllers.ToArray(),sounds.ToArray(),stateAfter,Path.GetFullPath(path),GameFormat.Hash(File.ReadAllBytes(path)),["human visible gameplay not certified","physical touch/controller hardware not certified","audio audibility not certified"]){SelectedObjectId=selected,InspectorText=InspectorText(),Capture=observation};
        }
        finally{if(old!=0&&old!=(nint)(-1))NativeGame.SelectObject(dc,old);if(bitmap!=0)NativeGame.DeleteObject(bitmap);NativeGame.DeleteDc(dc);}
    }
    private static string ControlText(nint child){char* chars=stackalloc char[4096];int length=NativeGame.GetText(child,chars,4096);return new string(chars,0,Math.Clamp(length,0,4095));}
    private string InspectorText()=>ControlText(inspector);
    public void Dispose(){if(disposed)return;disposed=true;if(window!=0)NativeGame.DestroyWindow(window);NativeGame.Unregister(className,instance);}
}
