using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if(args.Length is <2 or >3||args.Length==3&&args[2]!="--self-test")throw new ArgumentException("shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3;GameFormat.NewDirectory(output);
var nativeBefore=WindowsTextRasterizer.NativeObservation();var textCache=new TextAssetCache();var uiInteraction=new UiInteraction();
Texture2DAsset Text(string s,int width=490,int height=58,float size=24)=>textCache.GetOrCook(s,new(FontSize:size,Width:width,Height:height)).Texture;
var doc=new UiDocument();var panel=doc.AddPanel("help",UiRectTransform.Fixed(24,24,520,240),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(14,10,490,220),Text("1 Follow / 2 FPS / 3 TPS\n4 Orbit / 5 Top / 0 Free\n右drag: 視点 / wheel: 拡大縮小\nWASD・QE: 対象を動かす\nF5: Rig保存 / F9: 読込 / F10: 終了",490,220,24),panel);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(560,125),new(-24,-24)),new(.015f,.035f,.025f,.95f));
var status=doc.AddImage("status",UiRectTransform.Fixed(14,12,532,100),Text("準備中",532,100),hud);
var bindings=FreeCameraController.DefaultBindings.Concat(CameraRigController.DefaultBindings.Where(b=>b.Action=="camera.zoom")).Concat(Enumerable.Range(0,6).Select(i=>new InputActionBinding("mode."+i,InputSource.Keyboard,i.ToString()))).Concat(new[]{new InputActionBinding("app.exit",InputSource.Keyboard,"key-79"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Camera Rigs | 1 Follow 2 FPS 3 TPS 4 Orbit 5 Top 0 Free | F10 close"));
var world=new CameraLabWorld();byte[] physicalBefore=world.Obstacles.Save();
var rig=new CameraRigController(new(){TargetOffset=new(0,.7f,0),Distance=6,TopDownDistance=12,MaximumDistance=24});
var free=new FreeCameraController(new(7,5,9),new(0,.9f,0));int selected=1;
var authored=ForwardCamera.Create(new(7,5,9),new(0,.9f,0),new(5,8,4),Vector3.Zero)with{Ambient=.35f};
var perspective=new CameraLens(Far:100);var topLens=new CameraLens(Orthographic:true,OrthographicHeight:10,Far:100);
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
{MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var clock=Stopwatch.StartNew();double previous=clock.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,blocked=0,cuts=0,lost=0,savedCount=0,loadedCount=0;bool reacquired=false;
var modes=new HashSet<int>();var captures=new List<string>();var trace=new List<string>();byte[]? saved=null;string lastStatus="";
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);CameraNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame==2)Key(0x44,true);if(frame==10)Key(0x44,false);
            if(frame is 11 or 21 or 31 or 41)Tap((uint)('1'+frame/10));if(frame==51)Tap(0x30);if(frame==61)Tap(0x34);
            if(frame==33)Drag(80,0);if(frame==36)Drag(300,0);if(frame==42)Wheel(120);if(frame==43)Wheel(-120);if(frame==44)Drag(80,0);
            if(frame==52){Key(0x53,true);Key(0x10,true);}if(frame==57){Key(0x53,false);Key(0x10,false);}
            if(frame==62)Wheel(600);if(frame is >=66 and <=74)Drag(45,0);if(frame is 68 or 72 or 76)Wheel(-360);
            if(frame==80)Tap(0x74);if(frame==81){Drag(40,15);Wheel(120);}if(frame==85)Tap(0x78);
            if(frame==88)world.RemoveTarget();if(frame==89)world.RecreateTarget();
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        for(int i=0;i<6;i++)if(snapshot["mode."+i].Pressed){selected=i;input.Cancel();}
        bool restored=false;
        if(snapshot["save"].Pressed){saved=rig.Save();File.WriteAllBytes(Path.Combine(output,"saved-camera.bin"),saved);savedCount++;}
        if(snapshot["load"].Pressed&&saved is not null){rig.Restore(saved);selected=(int)rig.Frame!.Mode+1;loadedCount++;restored=true;input.Cancel();}
        double now=clock.Elapsed.TotalSeconds;float dt=test?(selected==0?.05f:1f/60):(float)Math.Clamp(now-previous,0,.1);previous=now;
        ForwardCamera camera;
        if(selected==0){free.Update(snapshot,dt);var reference=perspective.Apply(authored,new(free.Position,free.Direction,Vector3.Normalize(Vector3.UnitY-free.Direction*Vector3.Dot(Vector3.UnitY,free.Direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);camera=reference;}
        else
        {
            if(!restored){world.Move(snapshot,dt);rig.Update((CameraRigMode)(selected-1),world.Target,snapshot,dt,p=>CameraPhysicsObstruction.Resolve(world.Obstacles,p));}
            var pose=rig.Frame!;camera=(pose.Mode==CameraRigMode.TopDown?topLens:perspective).Apply(authored,pose,window.Width/(float)window.Height);
            if(pose.Obstructed)blocked++;if(pose.Cut)cuts++;if(!pose.HasTarget)lost++;if(frame==89)reacquired=pose.Cut&&pose.HasTarget;
            if(test&&frame==85&&!rig.Save().SequenceEqual(saved!))throw new Exception("CAMERA_RESTORE_CHANGED");
        }
        modes.Add(selected);world.Synchronize(selected==2);var current=rig.Frame;
        string text=selected==0?"Free / WASD・QE: カメラを動かす":$"{current!.Mode} / 距離 {current.ActualDistance:F2} / 壁 {(current.Obstructed?1:0)}\n対象 {(current.HasTarget?1:0)} / cut {(current.Cut?1:0)}";
        if(text!=lastStatus){doc.SetImage(status,Text(text,532,100));lastStatus=text;}
        trace.Add(frame+":"+selected+":"+(current?.HasTarget??false)+":"+(current?.Obstructed??false));
        string? capture=test?frame switch{5=>"follow",15=>"fps",25=>"tps",38=>"orbit",45=>"top-down",55=>"free",64=>"near",70=>"travel",78=>"far",85=>"restore",88=>"missing",89=>"reacquired",_=>null}:null;
        var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(uiInteraction)},capture is not null);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);captures.Add(capture);}
        if(test&&frame>=100){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(!physicalBefore.SequenceEqual(world.Obstacles.Save()))throw new Exception("CAMERA_MUTATED_PHYSICS");
if(test&&(consumer.PresentCount!=100||modes.Count!=6||blocked==0||lost!=1||!reacquired||savedCount!=1||loadedCount!=1||captures.Count!=12))throw new Exception($"CAMERA_SELF_TEST frames={consumer.PresentCount};modes={modes.Count};blocked={blocked};lost={lost};reacquire={reacquired};save={savedCount};load={loadedCount}");
File.WriteAllBytes(Path.Combine(output,"camera.bin"),rig.Save());File.WriteAllText(Path.Combine(output,"graph.json"),world.Graph.ToJson());File.WriteAllBytes(Path.Combine(output,"physics.bin"),physicalBefore);File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
using(var stream=File.Create(Path.Combine(output,"camera.json")))using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("frames",consumer.PresentCount);writer.WriteNumber("modes",modes.Count);writer.WriteNumber("blocked",blocked);writer.WriteNumber("cuts",cuts);writer.WriteNumber("lost",lost);writer.WriteBoolean("reacquired",reacquired);writer.WriteNumber("saves",savedCount);writer.WriteNumber("loads",loadedCount);
    writer.WriteNumber("rendererCreated",resources.Created);writer.WriteNumber("rendererDestroyed",resources.Destroyed);writer.WriteNumber("presenterCreated",consumer.Created);writer.WriteNumber("presenterDestroyed",consumer.Destroyed);writer.WriteNumber("handlesOpened",consumer.NtHandlesOpened);writer.WriteNumber("handlesClosed",consumer.NtHandlesClosed);writer.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);writer.WriteNumber("fontReleased",native.Released-nativeBefore.Released);writer.WriteNumber("ordinaryImageReadbackBytes",0);writer.WriteNumber("cpuImageTransferBytes",0);writer.WriteEndObject();
}
Console.WriteLine($"Camera rigs: {consumer.PresentCount} Present; modes={modes.Count}; blocked={blocked}; cuts={cuts}; lost={lost}; scene resources {resources.Created}/{resources.Destroyed}.");
void Key(uint code,bool down)=>CameraNative.Send(window.Handle,down?0x100u:0x101u,code,0);
void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>CameraNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,700,450);Mouse(0x200,2,700+dx,450+dy);Mouse(0x205,0,700+dx,450+dy);}
void Wheel(int delta)=>CameraNative.Send(window.Handle,0x20a,unchecked((nuint)((uint)delta<<16)),0);
internal static partial class CameraNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
