using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.Scene;

if (args.Length is < 2 or > 3) throw new Exception("Usage: WindowSceneStarter shaders-directory new-output-directory [--self-test]");
string shaders=Path.GetFullPath(args[0]), output=Path.GetFullPath(args[1]); bool test=args.Length==3&&args[2]=="--self-test";
if(args.Length==3&&!test)throw new Exception("OPTION");
if(Directory.Exists(output)||File.Exists(output))throw new Exception("OUTPUT_EXISTS"); Directory.CreateDirectory(output);
var bindings=FreeCameraController.DefaultBindings.Append(new InputActionBinding("app.exit",InputSource.Keyboard,"escape")).ToArray();
var actions=new InputActionMap(bindings);
using var window=new GameWindow(actions,new("LLMGameEngine | RMB drag: look | WASD/QE: move | Shift: fast | Esc: close"));
var game=SceneGame.Create(); for(int n=0;n<400;n++)game.Session.Step();
string stateHash=GameFormat.Hash(game.Session.Save());
var camera=new FreeCameraController(new(5,3.5f,7),new(0,.8f,0));
var authored=ForwardCamera.Create(new(5,3.5f,7),new(0,.8f,0),new(5,7,4),Vector3.Zero) with {Ambient=.35f};
// ForwardCamera.Create defaults to a square viewport. The visible game uses 1920x1080.
var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,16f/9,.1f,100);projection.M22=-projection.M22;
authored=authored with { ViewProjection=Matrix4x4.CreateLookAt(authored.Eye,authored.Eye-authored.ViewDirection,Vector3.UnitY)*projection };
var builder=new RenderSceneBuilder().AddCamera("main",authored);
using var physics=game.Bind(builder,"primitives");
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);
ForwardWindowPresenter? presenter=null; var images=new List<string>(); int frame=0;long sizeRevision=window.SizeRevision;
bool moved=false,rotated=false,released=false,cancelled=false,resized=false,repeat=false;
var clock=Stopwatch.StartNew();double last=clock.Elapsed.TotalSeconds;Vector3 initial=camera.Position,initialDirection=camera.Direction;
try
{
    if(test)
    {
        try{using var invalid=renderer.CreateWindowPresenter(1);throw new Exception("INVALID_HWND_ACCEPTED");}catch(ArgumentException){}
        if(renderer.SharedGpuProducerObservation().SlotCount!=0)throw new Exception("INVALID_HWND_ALLOCATED");
        bool ownerRejected=Task.Run(()=>{try{window.PumpEvents();return false;}catch(InvalidOperationException e)when(e.Message=="WINDOW_OWNER_THREAD"){return true;}}).GetAwaiter().GetResult();
        if(!ownerRejected)throw new Exception("WINDOW_OTHER_THREAD_ACCEPTED");
    }
    // The public cross-process entry continues to reject self process IDs before allocating slots.
    if(test){try{renderer.ConfigureGpuSharing(Environment.ProcessId);throw new Exception("SELF_PID_ACCEPTED");}catch(RenderContractException e)when(e.Code=="GPU_SHARED_CONSUMER_PID"){} }
    presenter=renderer.CreateWindowPresenter(window.Handle);
    if(test){try{using var duplicate=renderer.CreateWindowPresenter(window.Handle);throw new Exception("DUPLICATE_WINDOW_ACCEPTED");}catch(RenderContractException e)when(e.Code=="GPU_SHARED_ALREADY_CONNECTED"){} }
    WindowTestNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame==3)Send(0x204,2,Point(400,300));
            if(frame==4){Send(0x200,2,Point(440,315));Send(0x205,0,Point(440,315));}
            if(frame==5)Send(0x100,0x57,1);
            if(frame==6)Send(0x100,0x57,(nint)(1L<<30));
            if(frame==10)Send(0x101,0x57,0);
            if(frame==11){Send(0x100,0x57,1);WindowTestNative.Focus(0);}
            if(frame==12)WindowTestNative.Focus(window.Handle);
            if(frame==14)WindowTestNative.Size(window.Handle,0,0,0,1000,600,0x16);
            if(frame==18)camera.Reset(new(10,8,16),new(0,.8f,0));
        }
        var input=window.PumpEvents();if(!window.IsOpen)break;
        if(input["app.exit"].Pressed){window.Close();break;}
        double now=clock.Elapsed.TotalSeconds;float dt=test?1f/60:(float)Math.Clamp(now-last,0,.1);last=now;
        camera.Update(input,dt);
        if(test)
        {
            if(frame==4)rotated=Vector3.Distance(camera.Direction,initialDirection)>.1f;
            if(frame==6)repeat=input["camera.forward"].Active&&!input["camera.forward"].Pressed;
            if(frame==9)moved=Vector3.Distance(camera.Position,initial)>.1f;
            if(frame==10)released=input["camera.forward"].Released&&!input["camera.forward"].Active;
            if(frame==11)cancelled=input["camera.forward"].Cancelled&&!input["camera.forward"].Active&&!window.Focused;
        }
        else {game.Session.Step();physics.Synchronize();}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}
        if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;resized=true;}
        builder.SetCamera("main",camera.Apply(authored));
        string state="{\"tick\":"+game.Session.Tick+"}",h=GameFormat.Hash(state);
        var identity=new ForwardBinding("window-starter",h,state,h,h,checked((int)game.Session.Tick),1,1);
        var scene=builder.BuildFrame(identity,"main",shadowEnabled:false);
        string? capture=test?frame switch{2=>"near",4=>"mouse-look",10=>"keyboard-moved",18=>"far",_=>null}:null;
        var observation=presenter.Present(scene.ToForwardFrameInput(),capture is not null);
        if(observation.ImageReadbackBytes!=0||observation.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_CPU_IMAGE_TRANSFER");
        if(capture is not null)
        {
            byte[] rgba=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),rgba,1920,1080);
            images.Add("{\"name\":\""+capture+"\",\"frame\":"+frame+",\"rgbaSha256\":\""+GameFormat.Hash(rgba)+"\",\"eye\":["+Number(camera.Position.X)+","+Number(camera.Position.Y)+","+Number(camera.Position.Z)+"]}");
        }
        if(test&&frame>=28){window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
if(presenter is null)throw new Exception("PRESENTER_MISSING");
var r=renderer.Resources();var p=presenter.Resources();var diagnostic=presenter.DiagnosticObservation();var sharing=renderer.SharedGpuProducerObservation();
if(r.Live!=0||r.AllocationBytes!=0||p.Live!=0||p.AllocationBytes!=0||p.NtHandlesOpened!=p.NtHandlesClosed
    ||sharing.ExportHandlesOpened!=sharing.ExportHandlesClosed||sharing.ProcessHandlesOpened!=sharing.ProcessHandlesClosed)throw new Exception("RESOURCES_RETAINED");
byte[] finalState=game.Session.Save();string finalHash=GameFormat.Hash(finalState);
if(test&&(!moved||!rotated||!released||!cancelled||!resized||!repeat||images.Count!=4||finalHash!=stateHash))throw new Exception("WINDOW_INPUT_SELF_TEST");
File.WriteAllBytes(Path.Combine(output,"session.bin"),finalState);
File.WriteAllText(Path.Combine(output,"window.json"),"{\"status\":\"passed\",\"automatedWin32Messages\":"+(test?"true":"false")+",\"frames\":"+p.PresentCount
    +",\"mouseRotated\":"+Bool(rotated)+",\"keyboardMoved\":"+Bool(moved)+",\"keyReleased\":"+Bool(released)+",\"focusCancelled\":"+Bool(cancelled)+",\"repeatSuppressed\":"+Bool(repeat)+",\"resized\":"+Bool(resized)
    +",\"renderWidth\":1920,\"renderHeight\":1080,\"ordinaryImageReadbackBytes\":0,\"cpuImageTransferBytes\":0,\"diagnosticCaptures\":"+diagnostic.Captures+",\"diagnosticReadbackBytes\":"+diagnostic.ReadbackBytes
    +",\"rendererCreated\":"+r.Created+",\"rendererDestroyed\":"+r.Destroyed+",\"presenterCreated\":"+p.Created+",\"presenterDestroyed\":"+p.Destroyed+",\"consumerHandlesOpened\":"+p.NtHandlesOpened+",\"consumerHandlesClosed\":"+p.NtHandlesClosed
    +",\"tick\":"+game.Session.Tick+",\"sessionSha256\":\""+finalHash+"\",\"images\":["+string.Join(',',images)+"]}");
Console.WriteLine($"Window: {p.PresentCount} Present, mouse={rotated}, keyboard={moved}, focus={cancelled}, native renderer {r.Created}/{r.Destroyed}, presenter {p.Created}/{p.Destroyed}.");
void Send(uint message,nuint key,nint parameter)=>WindowTestNative.Send(window.Handle,message,key,parameter);
static nint Point(int x,int y)=>(nint)((y<<16)|(x&0xffff));
static string Number(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
static string Bool(bool value)=>value?"true":"false";

internal static partial class WindowTestNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")] internal static partial nint Focus(nint hwnd);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")] internal static partial nint Send(nint hwnd,uint message,nuint key,nint parameter);
    [LibraryImport("user32.dll",EntryPoint="SetWindowPos")] internal static partial int Size(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
}
