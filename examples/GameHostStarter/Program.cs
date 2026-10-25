using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;

if(args.Length is <2 or >3||args.Length==3&&args[2]!="--self-test")throw new Exception("shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3;
if(Directory.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
var bindings=FreeCameraController.DefaultBindings.Concat(new InputActionBinding[]{new("fire",InputSource.Keyboard,"space"),new("pause",InputSource.Keyboard,"p"),new("save",InputSource.Keyboard,"key-74"),new("load",InputSource.Keyboard,"key-78"),new("app.exit",InputSource.Keyboard,"key-79")}).ToArray();
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("G7 Game Host | Space impulse | P pause | RMB camera | F10 close"));
var nativeBefore=WindowsTextRasterizer.NativeObservation();var game=new HostGame(window,shaders,output,test);
using var host=new GameHost(game,bindings,new(test?192000:Stopwatch.Frequency));var driver=new WindowsGameHost(window,host);
long timestamp=0;int frame=0,pauses=0,loads=0,failed=0,focusStops=0,cappedFrames=0;bool paused=false,exact=false;byte[]? saved=null;
try
{
    while(window.IsOpen)
    {
        frame++;game.DisplayFrame=frame;
        if(test)
        {
            PrepareTestFrame();timestamp+=(frame%5) switch{0=>6000,1=>1500,2=>0,3=>4500,_=>0};
            if(frame is 2 or 3 or 80 or 90)Tap(0x20);if(frame is 30 or 35)Tap(0x50);if(frame==60)Tap(0x74);if(frame==75)Tap(0x78);if(frame==100)timestamp+=192000;
            if(frame==40)HostNative.Focus(0);
            if(frame==110)game.Camera=new(new(4,3,6),new(0,.8f,0));if(frame is >=111 and <=118){Key(0x44,true);Drag(6,0);}
            if(frame==125)game.Camera=new(new(7,5.5f,10),new(0,.8f,0));if(frame==140)game.Camera=new(new(10,8,15),new(0,.8f,0));
        }
        else timestamp=Stopwatch.GetTimestamp();
        var snapshot=test?input.TakeSnapshot():window.PumpEvents();if(!window.IsOpen)break;
        if(snapshot["pause"].Pressed){paused=!paused;host.SetPaused(timestamp,paused);pauses++;}
        if(snapshot["save"].Pressed){saved=game.Save();File.WriteAllBytes(Path.Combine(output,"saved.bin"),saved);}
        if(snapshot["load"].Pressed&&saved is not null){game.Restore(File.ReadAllBytes(Path.Combine(output,"saved.bin")));exact=saved.SequenceEqual(game.Save());host.Reset(timestamp,game.Tick);paused=false;loads++;}
        if(test&&frame==95)
        {
            byte[] before=game.Save(),bad=before.ToArray();bad[^1]^=1;
            try{game.Restore(bad);throw new Exception("BAD_RESTORE_ACCEPTED");}catch(Exception e)when(e.Message=="HOST_LAB_SAVE"){failed++;}
            if(!before.SequenceEqual(game.Save()))throw new Exception("FAILED_RESTORE_MUTATED");
        }
        game.Capture=test?frame switch{4=>"batched-taps",31=>"paused",40=>"unfocused",60=>"saved",75=>"restored",100=>"capped",110=>"near",114=>"mouse-travel",125=>"middle",140=>"far",180=>"final",_=>null}:null;
        var result=driver.PumpAt(timestamp,snapshot);if(result is null)break;
        if(test&&frame==40){if(!result.Paused||result.Steps!=0)throw new Exception("FOCUS_DID_NOT_PAUSE");focusStops++;}
        if(result.DiscardedElapsedSeconds>0)cappedFrames++;
        if(test&&frame%30==0)Console.WriteLine($"Host window frame {frame}; tick={game.Tick}; steps={result.Steps}.");
        if(test&&frame==180){FocusTestWindow();Tap(0x79);if(driver.PumpAt(timestamp,input.TakeSnapshot())is not null||window.IsOpen)throw new Exception("F10_EXIT_NOT_BOUND");break;}
        if(!test&&(window.Width==0||!window.Focused))Thread.Sleep(10);
    }
}
finally{host.Dispose();}
game.WriteResult(exact,failed,pauses,loads,focusStops,cappedFrames);
var native=WindowsTextRasterizer.NativeObservation();if(native.Live!=nativeBefore.Live)throw new Exception("FONT_RESOURCE_RETAINED");
File.WriteAllText(Path.Combine(output,"font.txt"),$"acquired={native.Acquired-nativeBefore.Acquired}\nreleased={native.Released-nativeBefore.Released}\nlive={native.Live-nativeBefore.Live}");

void PrepareTestFrame(){FocusTestWindow();input.Cancel();input.TakeSnapshot();window.TakePointerEvents();}
void FocusTestWindow()
{
    for(int attempt=0;attempt<40;attempt++)
    {
        window.PumpEvents();window.TakePointerEvents();if(window.Focused&&HostNative.Active()==window.Handle)return;
        uint own=HostNative.CurrentThread(),other=HostNative.WindowThread(HostNative.Active(),out _);bool attached=other!=0&&other!=own&&HostNative.Attach(own,other,1)!=0;
        try{HostNative.Show(window.Handle,9);HostNative.Raise(window.Handle);HostNative.Foreground(window.Handle);if(!window.Focused)HostNative.Focus(0);HostNative.Focus(window.Handle);}
        finally{if(attached)HostNative.Attach(own,other,0);}
        window.PumpEvents();window.TakePointerEvents();if(window.Focused&&HostNative.Active()==window.Handle)return;Thread.Sleep(25);
    }
    throw new Exception($"SELF_TEST_WINDOW_FOCUS_REQUIRED focused={window.Focused} active={HostNative.Active()} handle={window.Handle}");
}
void Key(uint code,bool down)=>HostNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>HostNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class HostNative
{
    [LibraryImport("kernel32.dll",EntryPoint="GetCurrentThreadId")]internal static partial uint CurrentThread();
    [LibraryImport("user32.dll",EntryPoint="GetWindowThreadProcessId")]internal static partial uint WindowThread(nint window,out uint process);
    [LibraryImport("user32.dll",EntryPoint="AttachThreadInput")]internal static partial int Attach(uint own,uint other,int attach);
    [LibraryImport("user32.dll",EntryPoint="ShowWindow")]internal static partial int Show(nint window,int command);
    [LibraryImport("user32.dll",EntryPoint="BringWindowToTop")]internal static partial int Raise(nint window);
    [LibraryImport("user32.dll",EntryPoint="GetForegroundWindow")]internal static partial nint Active();
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SetForegroundWindow")]internal static partial int Foreground(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
