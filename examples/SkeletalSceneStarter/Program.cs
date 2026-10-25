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

if(args.Length is <3 or >4||args.Length==4&&args[3]!="--self-test")throw new ArgumentException("shaders model.glb new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),model=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);bool test=args.Length==4;GameFormat.NewDirectory(output);
var nativeBefore=WindowsTextRasterizer.NativeObservation();var cache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string value,int width,int height)=>cache.GetOrCook(value,new(FontSize:22,Width:width,Height:height)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(20,20,800,126),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(12,8,776,110),Text("Space: 再生・停止 / R: 最初から / C: 取消 / J: Seek\n1・2・3: 速度0.5・1・2 / F5: 保存 / F9: 復元 / F10: 終了\n右drag: 視点 / WASD・QE: Camera移動 / Shift: 加速",776,110),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(520,160),new(-20,-20)),new(.015f,.035f,.025f,.95f));var status=doc.AddImage("status",UiRectTransform.Fixed(12,8,496,144),Text("準備中",496,144),hud);
var bindings=FreeCameraController.DefaultBindings.Concat(new[]{new InputActionBinding("toggle",InputSource.Keyboard,"space"),new InputActionBinding("restart",InputSource.Keyboard,"r"),new InputActionBinding("cancel",InputSource.Keyboard,"c"),new InputActionBinding("seek",InputSource.Keyboard,"j"),new InputActionBinding("speed.0",InputSource.Keyboard,"1"),new InputActionBinding("speed.1",InputSource.Keyboard,"2"),new InputActionBinding("speed.2",InputSource.Keyboard,"3"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Skeleton / Skin / Clip | Space pause 1/2/3 speed | RMB + WASD camera | F10 close"));
using var world=new SkeletalLabWorld(model);var main=new GltfAnimationPlayer(world.Asset);var second=new GltfAnimationPlayer(world.Asset,settings:new(){Speed=.5,Loop=TweenLoopMode.PingPong});
var free=new FreeCameraController(new(3,2.2f,5),new(0,.9f,0));var authored=ForwardCamera.Create(new(3,2.2f,5),new(0,.9f,0),new(5,8,4),Vector3.Zero)with{Ambient=.45f};
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,pauses=0,plays=0,seeks=0,speeds=0,saves=0,loads=0,failed=0;bool restoredExactly=false;
byte[]? savedMain=null,savedSecond=null;string? savedPose=null,savedSecondPose=null;string lastStatus="";var trace=new List<string>();var captures=new List<string>();var poses=new HashSet<string>();var cameras=new HashSet<string>();var presentMs=new List<double>();var poseMs=new List<double>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);SkinNative.Focus(window.Handle);
    if(test)
    {
        SkinNative.Foreground(window.Handle);window.PumpEvents();window.TakePointerEvents();
        SkinNative.Focus(0);SkinNative.Focus(window.Handle);
        if(!window.Focused)throw new Exception("SELF_TEST_WINDOW_FOCUS_REQUIRED");
    }
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame is 20 or 26)Tap(0x20);if(frame==30)Tap(0x33);if(frame==36)Tap(0x31);if(frame==40)Tap(0x4a);if(frame==45)Tap(0x32);if(frame==50)Tap(0x74);if(frame==56)Tap(0x78);
            if(frame==80)free=new(new(-.9f,1.15f,2.25f),new(-.9f,.95f,0));if(frame==84)Key(0x44,true);if(frame==92)Key(0x44,false);if(frame is >=84 and <=92)Drag(6,0);if(frame==96)free=new(new(4,3.2f,8),new(0,.8f,0));
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(sizeRevision!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        double now=timer.Elapsed.TotalSeconds,dt=test?1d/30:Math.Clamp(now-previous,0,.1);previous=now;
        long poseStart=Stopwatch.GetTimestamp();if(snapshot["toggle"].Pressed){if(main.Frame.Clock.State==TweenPlaybackState.Playing){main.Pause();pauses++;}else{main.Play();plays++;}}
        if(snapshot["restart"].Pressed)main.Restart();if(snapshot["cancel"].Pressed)main.Cancel();if(snapshot["seek"].Pressed){main.Seek(world.Asset.Animations[0].Duration*.37);seeks++;}
        for(int i=0;i<3;i++)if(snapshot["speed."+i].Pressed){main.SetSpeed(i==0?.5:i==1?1:2);speeds++;}
        bool restored=false;if(snapshot["load"].Pressed&&savedMain is not null){main.Restore(savedMain);second.Restore(savedSecond!);main.Apply(world.Main);second.Apply(world.Second);restoredExactly=main.Save().SequenceEqual(savedMain)&&second.Save().SequenceEqual(savedSecond!)&&world.Main.PoseJson==savedPose&&world.Second.PoseJson==savedSecondPose;loads++;restored=true;}
        if(!restored){main.Advance(dt);second.Advance(dt);main.Apply(world.Main);second.Apply(world.Second);}
        if(test&&frame==60){byte[] accepted=main.Save(),bad=accepted.ToArray();bad[90]^=1;try{main.Restore(bad);throw new Exception("CORRUPT_ACCEPTED");}catch(GameException e)when(e.Code=="ANIMATION_SNAPSHOT_HASH"){if(!main.Save().SequenceEqual(accepted))throw new Exception("FAILED_RESTORE_MUTATED");failed++;}}
        if(test&&frame==65){string accepted=world.Main.PoseJson;long revision=world.Builder.Revision;var bad=world.Main.CreatePose();bad.RemoveSubtree(world.Asset.Skins[0].Joints[0]);try{world.Main.ApplyPose(bad);throw new Exception("BROKEN_POSE_ACCEPTED");}catch(GameException e)when(e.Code=="SCENE_NODE_MISSING"){if(world.Main.PoseJson!=accepted||world.Builder.Revision!=revision)throw new Exception("FAILED_POSE_MUTATED");failed++;}}
        if(snapshot["save"].Pressed){savedMain=main.Save();savedSecond=second.Save();savedPose=world.Main.PoseJson;savedSecondPose=world.Second.PoseJson;File.WriteAllBytes(Path.Combine(output,"saved-main.bin"),savedMain);File.WriteAllBytes(Path.Combine(output,"saved-second.bin"),savedSecond);File.WriteAllText(Path.Combine(output,"saved-pose.json"),savedPose);saves++;}
        poseMs.Add(Stopwatch.GetElapsedTime(poseStart).TotalMilliseconds);free.Update(snapshot,(float)dt);var camera=new CameraLens(Far:100).Apply(authored,new(free.Position,free.Direction,Vector3.Normalize(Vector3.UnitY-free.Direction*Vector3.Dot(Vector3.UnitY,free.Direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);
        cameras.Add(FormattableString.Invariant($"{camera.Eye}:{camera.ViewDirection}"));poses.Add(GameFormat.Hash(world.Main.PoseJson));
        string text=FormattableString.Invariant($"{world.Asset.Skins[0].Joints.Count} Joint / {main.Clip.Tracks.Count} Channel / 2 instances\nleft: {main.Frame.ClipSeconds:F3}s / x{main.Frame.Speed:F1} / {main.Frame.Clock.State}\nright: {second.Frame.ClipSeconds:F3}s / PingPong\n保存から復元: {restoredExactly}");if(text!=lastStatus){doc.SetImage(status,Text(text,496,144));lastStatus=text;}
        trace.Add(FormattableString.Invariant($"{frame}:{main.Frame.ClipSeconds:R}:{second.Frame.ClipSeconds:R}:{main.Frame.Clock.State}:{GameFormat.Hash(world.Main.PoseJson)}"));
        string? capture=test?frame switch{4=>"initial",15=>"motion",22=>"paused",40=>"seek",50=>"saved",56=>"restored",65=>"failed-pose",80=>"near",88=>"travel",96=>"far",110=>"overview",_=>null}:null;
        long started=Stopwatch.GetTimestamp();var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);presentMs.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);captures.Add(capture);}
        if(test&&frame>=120){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=120||pauses!=1||plays!=1||seeks!=1||speeds!=3||saves!=1||loads!=1||failed!=2||!restoredExactly||poses.Count<40||cameras.Count<8||captures.Count!=11))throw new Exception($"SKELETAL_SELF_TEST {consumer.PresentCount}/{pauses}/{plays}/{seeks}/{speeds}/{saves}/{loads}/{failed}/{restoredExactly}/{poses.Count}/{cameras.Count}");
File.WriteAllBytes(Path.Combine(output,"main.bin"),main.Save());File.WriteAllBytes(Path.Combine(output,"second.bin"),second.Save());File.WriteAllText(Path.Combine(output,"pose.json"),world.Main.PoseJson);File.WriteAllText(Path.Combine(output,"second-pose.json"),world.Second.PoseJson);File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));presentMs.Sort();poseMs.Sort();
using(var stream=File.Create(Path.Combine(output,"skeletal.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("pauses",pauses);w.WriteNumber("plays",plays);w.WriteNumber("seeks",seeks);w.WriteNumber("speedChanges",speeds);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedCandidates",failed);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("poseCount",poses.Count);w.WriteNumber("cameraCount",cameras.Count);w.WriteNumber("joints",world.Asset.Skins[0].Joints.Count);w.WriteNumber("channels",world.Asset.Animations[0].Tracks.Count);w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("poseUpdateCpuMedianMs",poseMs[poseMs.Count/2]);w.WriteNumber("cpuPresentMedianMs",presentMs[presentMs.Count/2]);w.WriteNull("gpuMilliseconds");w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Skeletal window: {consumer.PresentCount} Present; poses {poses.Count}; cameras {cameras.Count}; resources {resources.Created}/{resources.Destroyed}.");
void Key(uint code,bool down)=>SkinNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>SkinNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class SkinNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SetForegroundWindow")]internal static partial int Foreground(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
