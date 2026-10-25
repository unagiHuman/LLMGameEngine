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

if(args.Length is <3 or >4||args.Length==4&&args[3]!="--self-test")throw new ArgumentException("shaders Fox.glb new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),model=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);bool test=args.Length==4;GameFormat.NewDirectory(output);
var nativeBefore=WindowsTextRasterizer.NativeObservation();var cache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string value,int width,int height)=>cache.GetOrCook(value,new(FontSize:22,Width:width,Height:height)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(20,20,850,126),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(12,8,826,110),Text("1: Idle / 2: Walk / 3: Run / Space: Dash単発\nP: 停止・再開 / R: Reset cut / F5保存 / F9復元 / F10終了\n右drag: 自由視点 / WASD・QE: Camera / Shift: 加速",826,110),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(590,226),new(-20,-20)),new(.015f,.035f,.025f,.95f));var status=doc.AddImage("status",UiRectTransform.Fixed(12,8,566,210),Text("準備中",566,210),hud);
var bindings=FreeCameraController.DefaultBindings.Concat(new[]{new InputActionBinding("pause",InputSource.Keyboard,"p"),new InputActionBinding("dash",InputSource.Keyboard,"space"),new InputActionBinding("reset",InputSource.Keyboard,"r"),new InputActionBinding("speed.0",InputSource.Keyboard,"1"),new InputActionBinding("speed.1",InputSource.Keyboard,"2"),new InputActionBinding("speed.2",InputSource.Keyboard,"3"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Animation State Machine | 1/2/3 locomotion Space Dash | RMB + WASD | F10 close"));
using var world=new AnimationStateWorld(model);var main=new GltfAnimationStateMachine(world.Asset,StateLabDefinition.Create(),StateLabDefinition.Markers());var second=new GltfAnimationPlayer(world.Asset,settings:new(){Speed=.7});
var free=new FreeCameraController(new(4,3,7),new(0,.65f,0));var authored=ForwardCamera.Create(new(4,3,7),new(0,.65f,0),new(5,8,4),Vector3.Zero)with{Ambient=.45f};
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previousTime=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;
int frame=0,pauses=0,plays=0,changes=0,dashes=0,cuts=0,saves=0,loads=0,failed=0,eventCount=0,footsteps=0;bool restoredExactly=false,queuedObserved=false;
byte[]? savedMain=null,savedSecond=null;string? savedPose=null;string lastStatus="",lastEvent="none";
var trace=new List<string>();var eventTrace=new List<string>();var changeTrace=new List<string>();var captures=new List<string>();var poses=new HashSet<string>();var cameras=new HashSet<string>();var presentMs=new List<double>();var poseMs=new List<double>();var seenStates=new HashSet<string>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);StateNative.Focus(window.Handle);
    if(test){StateNative.Foreground(window.Handle);window.PumpEvents();window.TakePointerEvents();StateNative.Focus(0);StateNative.Focus(window.Handle);if(!window.Focused)throw new Exception("SELF_TEST_WINDOW_FOCUS_REQUIRED");}
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame is 12 or 160)Tap(0x32);if(frame==65)Tap(0x33);if(frame==170)Tap(0x31);if(frame is 18 or 80 or 92)Tap(0x20);if(frame==82)Tap(0x52);if(frame is 38 or 44)Tap(0x50);if(frame==24)Tap(0x74);if(frame==30)Tap(0x78);
            if(frame==128)free=new(new(-1.1f,1.3f,3.4f),new(-1.1f,.6f,0));if(frame==132)Key(0x44,true);if(frame==140)Key(0x44,false);if(frame is >=132 and <=140)Drag(6,0);if(frame==146)free=new(new(5,4,10),new(0,.6f,0));
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(sizeRevision!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        double now=timer.Elapsed.TotalSeconds,dt=test?1d/30:Math.Clamp(now-previousTime,0,.1);previousTime=now;long poseStart=Stopwatch.GetTimestamp();
        if(snapshot["pause"].Pressed){if(main.Frame.Mix.Paused){main.Play();plays++;}else{main.Pause();pauses++;}}
        for(int i=0;i<3;i++)if(snapshot["speed."+i].Pressed)main.SetNumber("speed",i);
        if(snapshot["dash"].Pressed)main.SetTrigger("dash");bool cutting=snapshot["reset"].Pressed&&main.Frame.Mix.Incoming is not null;
        if(snapshot["reset"].Pressed){main.SetNumber("speed",0);main.SetTrigger("reset");}
        bool restored=false;
        if(snapshot["load"].Pressed&&savedMain is not null){main.Restore(savedMain);second.Restore(savedSecond!);main.Apply(world.Main);second.Apply(world.Second);restoredExactly=main.Save().SequenceEqual(savedMain)&&second.Save().SequenceEqual(savedSecond!)&&world.Main.PoseJson==savedPose&&main.Frame.Events.Count==0&&main.Frame.Change is null;loads++;restored=true;}
        if(!restored){main.Advance(dt);second.Advance(dt);main.Apply(world.Main);second.Apply(world.Second);}
        if(main.Frame.Change is {} change){changes++;if(change.To=="Dash")dashes++;if(cutting&&change.To=="Idle")cuts++;changeTrace.Add($"{frame}:{change.From}:{change.To}:{change.TransitionIndex}");}
        if(test&&frame==18){queuedObserved=main.Frame.State=="Walk"&&main.IsTriggerSet("dash");if(!queuedObserved)throw new Exception("TRIGGER_NOT_QUEUED_DURING_FADE");}
        foreach(var e in main.Frame.Events){eventCount++;if(e.Name.StartsWith("foot.",StringComparison.Ordinal))footsteps+=e.Value;lastEvent=$"{e.Name} / weight {e.Weight:F2}";eventTrace.Add(FormattableString.Invariant($"{frame}:{e.ClipIndex}:{e.CycleIndex}:{e.Reversed}:{e.ClipSeconds:R}:{e.Name}:{e.Value}:{e.Weight:R}"));}
        if(test&&frame==34){var accepted=main.Save();var oldFrame=main.Frame;try{main.SetBoolean("speed",true);throw new Exception("WRONG_TYPE_ACCEPTED");}catch(GameException e)when(e.Code=="ANIMATION_PARAMETER_TYPE"){if(!main.Save().SequenceEqual(accepted)||!ReferenceEquals(main.Frame,oldFrame))throw new Exception("FAILED_PARAMETER_MUTATED");failed++;}}
        if(test&&frame==60){var accepted=main.Save();var bad=accepted.ToArray();bad[110]^=1;try{main.Restore(bad);throw new Exception("CORRUPT_ACCEPTED");}catch(GameException e)when(e.Code=="ANIMATION_STATE_SNAPSHOT_HASH"){if(!main.Save().SequenceEqual(accepted))throw new Exception("FAILED_RESTORE_MUTATED");failed++;}}
        if(snapshot["save"].Pressed){savedMain=main.Save();savedSecond=second.Save();savedPose=world.Main.PoseJson;File.WriteAllBytes(Path.Combine(output,"saved-main.bin"),savedMain);File.WriteAllBytes(Path.Combine(output,"saved-second.bin"),savedSecond);File.WriteAllText(Path.Combine(output,"saved-pose.json"),savedPose);saves++;}
        poseMs.Add(Stopwatch.GetElapsedTime(poseStart).TotalMilliseconds);free.Update(snapshot,(float)dt);
        var camera=new CameraLens(Far:100).Apply(authored,new(free.Position,free.Direction,Vector3.Normalize(Vector3.UnitY-free.Direction*Vector3.Dot(Vector3.UnitY,free.Direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);
        cameras.Add(FormattableString.Invariant($"{camera.Eye}:{camera.ViewDirection}"));poses.Add(GameFormat.Hash(world.Main.PoseJson));seenStates.Add(main.Frame.State);
        var active=main.Frame.Mix.Incoming??main.Frame.Mix.Primary;
        string text=FormattableString.Invariant($"左: {main.Frame.PreviousState??"-"} → {main.Frame.State} / w={main.Frame.Mix.Weight:F2}\nstate {main.Frame.StateSeconds:F3}s / {active.Clock.State}\nspeed={main.GetNumber("speed")} / dash待機={main.IsTriggerSet("dash")}\n変更: {changes} / event: {eventCount} / 足: {footsteps}\n{lastEvent}\n右: 独立Survey / 保存復元: {restoredExactly}");
        if(text!=lastStatus){doc.SetImage(status,Text(text,566,210));lastStatus=text;}
        trace.Add(FormattableString.Invariant($"{frame}:{main.Frame.State}:{main.Frame.PreviousState}:{main.Frame.StateSeconds:R}:{main.Frame.Mix.Weight:R}:{main.Frame.Mix.Paused}:{main.IsTriggerSet("dash")}:{GameFormat.Hash(world.Main.PoseJson)}"));
        string? capture=test?frame switch{4=>"idle",16=>"walk-fade",18=>"queued-trigger",24=>"saved-fade",30=>"restored-fade",40=>"paused",59=>"walk",74=>"run",82=>"interrupt-cut",100=>"dash",128=>"near",136=>"travel",146=>"far",174=>"idle-fade",_=>null}:null;
        long started=Stopwatch.GetTimestamp();var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);presentMs.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);captures.Add(capture);}
        if(test&&frame>=180){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=180||changes<8||dashes!=3||cuts!=1||pauses!=1||plays!=1||saves!=1||loads!=1||failed!=2||!restoredExactly||!queuedObserved||seenStates.Count!=4||eventCount<5||footsteps<4||poses.Count<100||cameras.Count<8||captures.Count!=14))throw new Exception($"STATE_SELF_TEST {consumer.PresentCount}/{changes}/{dashes}/{cuts}/{saves}/{loads}/{failed}/{restoredExactly}/{queuedObserved}/{seenStates.Count}/{eventCount}/{footsteps}/{poses.Count}/{cameras.Count}");
File.WriteAllBytes(Path.Combine(output,"main.bin"),main.Save());File.WriteAllBytes(Path.Combine(output,"second.bin"),second.Save());File.WriteAllText(Path.Combine(output,"pose.json"),world.Main.PoseJson);File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"events.txt"),string.Join('\n',eventTrace));File.WriteAllText(Path.Combine(output,"changes.txt"),string.Join('\n',changeTrace));presentMs.Sort();poseMs.Sort();
using(var stream=File.Create(Path.Combine(output,"animation-state.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("changes",changes);w.WriteNumber("dashEntries",dashes);w.WriteNumber("interruptCuts",cuts);w.WriteNumber("pauses",pauses);w.WriteNumber("plays",plays);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedCandidates",failed);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteBoolean("queuedTriggerObserved",queuedObserved);w.WriteNumber("events",eventCount);w.WriteNumber("footsteps",footsteps);w.WriteNumber("poseCount",poses.Count);w.WriteNumber("cameraCount",cameras.Count);w.WriteNumber("statesSeen",seenStates.Count);w.WriteNumber("joints",world.Asset.Skins[0].Joints.Count);w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("poseUpdateCpuMedianMs",poseMs.Count>0?poseMs[poseMs.Count/2]:0);w.WriteNumber("cpuPresentMedianMs",presentMs.Count>0?presentMs[presentMs.Count/2]:0);w.WriteNull("gpuMilliseconds");w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Animation state window: {consumer.PresentCount} Present; {changes} changes; {eventCount} events; resources {resources.Created}/{resources.Destroyed}.");
void Key(uint code,bool down)=>StateNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>StateNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class StateNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SetForegroundWindow")]internal static partial int Foreground(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
