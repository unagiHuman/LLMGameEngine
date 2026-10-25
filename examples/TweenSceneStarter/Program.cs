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
var nativeBefore=WindowsTextRasterizer.NativeObservation();var textCache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string s,int width,int height,float size=24)=>textCache.GetOrCook(s,new(FontSize:size,Width:width,Height:height)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(24,24,500,220),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(14,10,470,200),Text("Space: 再生・一時停止 / R: 最初から\nC: 取消 / J: 0.6秒へSeek\nF5: Tween保存 / F9: 読込\n右drag: 視点 / WASD・QE: Camera\nShift: 加速 / F10: 終了",470,200),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(630,180),new(-24,-24)),new(.015f,.035f,.025f,.95f));
var status=doc.AddImage("status",UiRectTransform.Fixed(14,10,602,120),Text("準備中",602,120),hud);
doc.AddPanel("bar-background",UiRectTransform.Fixed(14,139,600,22),new(.05f,.08f,.09f,1),hud);
var bar=doc.AddPanel("bar",UiRectTransform.Fixed(14,139,1,22),new(.1f,.65f,.8f,1),hud);
var bindings=FreeCameraController.DefaultBindings.Concat(new[]{new InputActionBinding("toggle",InputSource.Keyboard,"space"),new InputActionBinding("restart",InputSource.Keyboard,"r"),new InputActionBinding("cancel",InputSource.Keyboard,"c"),new InputActionBinding("seek",InputSource.Keyboard,"j"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Tween / Curve | Space pause/play | R restart C cancel J seek | F10 close"));
var world=new TweenLabWorld();var player=new TweenPlayer(new(){Duration=.75,Delay=.25,Iterations=3,Loop=TweenLoopMode.PingPong,Ease=TweenEase.InOutCubic});
var free=new FreeCameraController(new(7,5,9),new(0,.7f,0));var authored=ForwardCamera.Create(new(7,5,9),new(0,.7f,0),new(5,8,4),Vector3.Zero)with{Ambient=.35f};
var lens=new CameraLens(Far:100);
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
{MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var clock=Stopwatch.StartNew();double previous=clock.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,pauses=0,plays=0,restarts=0,cancels=0,seeks=0,saves=0,loads=0,completed=0;long cycles=0;
byte[]? saved=null;string? savedGraph=null;string lastStatus="";var captures=new List<string>();var trace=new List<string>();bool restoredExactly=false;
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);TweenNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame==5)Tap(0x52);if(frame is 15 or 21 or 65)Tap(0x20);if(frame==27)Tap(0x4a);if(frame==35)Tap(0x74);
            if(frame==40)player.Seek(3);if(frame==45)Tap(0x78);if(frame==60)Tap(0x43);
            if(frame==83)free.Reset(new(4,3,5),new(2,.9f,-1));if(frame==88)free.Reset(new(6,4,8),new(0,.9f,0));
            if(frame is >=88 and <=90){Mouse(0x204,2,700,450);Mouse(0x200,2,705,452);Mouse(0x205,0,705,452);}
            if(frame==98)free.Reset(new(8,6,10),new(0,.7f,0));
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["toggle"].Pressed){if(player.Frame.State==TweenPlaybackState.Playing){player.Pause();pauses++;}else{player.Play();plays++;}}
        if(snapshot["restart"].Pressed){player.Restart();restarts++;}if(snapshot["cancel"].Pressed){player.Cancel();cancels++;}if(snapshot["seek"].Pressed){player.Seek(.6);seeks++;}
        bool restored=false;if(snapshot["load"].Pressed&&saved is not null){player.Restore(saved);loads++;restored=true;}
        double now=clock.Elapsed.TotalSeconds;float dt=test?.05f:(float)Math.Clamp(now-previous,0,.1);previous=now;
        var pose=restored?player.Frame:player.Advance(dt);cycles+=pose.CyclesCrossed;if(pose.JustCompleted)completed++;
        world.Apply(pose);
        if(restored){restoredExactly=player.Save().SequenceEqual(saved!)&&world.Graph.ToJson()==savedGraph;if(test&&!restoredExactly)throw new Exception("TWEEN_RESTORE_CHANGED");}
        if(snapshot["save"].Pressed){saved=player.Save();savedGraph=world.Graph.ToJson();File.WriteAllBytes(Path.Combine(output,"saved-tween.bin"),saved);File.WriteAllText(Path.Combine(output,"saved-graph.json"),savedGraph);saves++;}
        free.Update(snapshot,dt);
        var up=Vector3.Normalize(Vector3.UnitY-free.Direction*Vector3.Dot(Vector3.UnitY,free.Direction));
        var camera=lens.Apply(authored,new(free.Position,free.Direction,up,CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);
        float numeric=TweenInterpolation.Scalar(0,100,pose.Value);
        string text=FormattableString.Invariant($"{pose.State} / {pose.ElapsedSeconds:F2}s / cycle {pose.CycleIndex}\n数値 {numeric:F1} / Curve高さ {world.CurveHeight:F2}\n青: TRS / 緑: 回転 / 橙: Hermite");
        if(text!=lastStatus){doc.SetImage(status,Text(text,602,120));lastStatus=text;}doc.SetTransform(bar,UiRectTransform.Fixed(14,139,Math.Max(1,numeric*6),22));
        trace.Add(FormattableString.Invariant($"{frame}:{pose.ElapsedSeconds:R}:{pose.State}:{pose.Value:R}:{pose.CycleIndex}:{pose.CyclesCrossed}:{pose.JustCompleted}"));
        string? capture=test?frame switch{10=>"motion",18=>"paused",29=>"seek",35=>"saved",41=>"seek-end",45=>"restore",62=>"cancelled",85=>"near",93=>"travel",101=>"far",119=>"completed",130=>"overview",_=>null}:null;
        var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);captures.Add(capture);}
        if(test&&frame>=140){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=140||pauses!=1||plays!=2||restarts!=1||cancels!=1||seeks!=1||saves!=1||loads!=1||!restoredExactly||completed!=1||cycles<3||captures.Count!=12||player.Frame.State!=TweenPlaybackState.Completed))throw new Exception($"TWEEN_SELF_TEST frames={consumer.PresentCount};pause={pauses};play={plays};restart={restarts};cancel={cancels};seek={seeks};save={saves};load={loads};completed={completed};cycles={cycles}");
File.WriteAllBytes(Path.Combine(output,"tween.bin"),player.Save());File.WriteAllText(Path.Combine(output,"graph.json"),world.Graph.ToJson());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
using(var stream=File.Create(Path.Combine(output,"tween.json")))using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("frames",consumer.PresentCount);writer.WriteNumber("pauses",pauses);writer.WriteNumber("plays",plays);writer.WriteNumber("restarts",restarts);writer.WriteNumber("cancels",cancels);writer.WriteNumber("seeks",seeks);writer.WriteNumber("saves",saves);writer.WriteNumber("loads",loads);writer.WriteNumber("completed",completed);writer.WriteNumber("cycles",cycles);writer.WriteBoolean("restoredExactly",restoredExactly);
    writer.WriteNumber("rendererCreated",resources.Created);writer.WriteNumber("rendererDestroyed",resources.Destroyed);writer.WriteNumber("presenterCreated",consumer.Created);writer.WriteNumber("presenterDestroyed",consumer.Destroyed);writer.WriteNumber("handlesOpened",consumer.NtHandlesOpened);writer.WriteNumber("handlesClosed",consumer.NtHandlesClosed);writer.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);writer.WriteNumber("fontReleased",native.Released-nativeBefore.Released);writer.WriteNumber("ordinaryImageReadbackBytes",0);writer.WriteNumber("cpuImageTransferBytes",0);writer.WriteEndObject();
}
Console.WriteLine($"Tween scene: {consumer.PresentCount} Present; pause/play={pauses}/{plays}; restore={restoredExactly}; completed={completed}; resources {resources.Created}/{resources.Destroyed}.");
void Key(uint code,bool down)=>TweenNative.Send(window.Handle,down?0x100u:0x101u,code,0);
void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>TweenNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
internal static partial class TweenNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
