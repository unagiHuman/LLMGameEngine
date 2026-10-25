using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if(args.Length is <2 or >3||args.Length==3&&args[2]!="--self-test")throw new ArgumentException("shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3;GameFormat.NewDirectory(output);
var nativeBefore=WindowsTextRasterizer.NativeObservation();var cache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string s,int height=150)=>cache.GetOrCook(s,new(FontSize:22,Width:700,Height:height)).Texture;
var doc=new UiDocument();var panel=doc.AddPanel("help",UiRectTransform.Fixed(20,20,730,175),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(12,10,700,150),Text("Spawn / Wave   青→黄・赤→緑の3Wave\nG:第2Wave許可 / B:配置を塞ぐ / T:自動削除\nK:最古を削除 / C:全敵削除 / P:停止 / R:Reset\nF5保存・F9復元 / 右drag・WASD/QE / F10終了"),panel);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(730,155),new(-20,-20)),new(.015f,.025f,.04f,.95f));var status=doc.AddImage("status",UiRectTransform.Fixed(12,10,700,130),Text("準備中",130),hud);
var bindings=FreeCameraController.DefaultBindings.Concat(new[]{new InputActionBinding("gate",InputSource.Keyboard,"g"),new InputActionBinding("block",InputSource.Keyboard,"b"),new InputActionBinding("auto",InputSource.Keyboard,"t"),new InputActionBinding("oldest",InputSource.Keyboard,"k"),new InputActionBinding("clear",InputSource.Keyboard,"c"),new InputActionBinding("pause",InputSource.Keyboard,"p"),new InputActionBinding("reset",InputSource.Keyboard,"r"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("G6 Spawn Wave | G gate B placement T despawn | RMB camera | F10 close"));
var world=new WaveLabWorld();var free=new FreeCameraController(new(-8,8,11),new(0,.5f,0));var authored=ForwardCamera.Create(new(-8,8,11),new(0,.5f,0),new(-4,8,6),Vector3.Zero)with{Ambient=.5f};
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,pauses=0,saves=0,loads=0,failed=0,capacityFrames=0,conditionFrames=0,placementFrames=0,peakAlive=0,started=0,completed=0;bool restoredExactly=false,savedMidWave=false;
byte[]? saved=null;string lastStatus="";var cameras=new HashSet<string>();var captures=new List<string>();var trace=new List<string>();var events=new List<string>();var updateMs=new List<double>();var presentMs=new List<double>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            FocusTestWindow();if(frame is 3 or 8)Tap(0x42);if(frame is 16 or 20)Tap(0x50);if(frame==24)Tap(0x74);if(frame==28)Tap(0x78);if(frame==65)Tap(0x47);
            if(frame==114){var live=world.Arena.Director.Live.FirstOrDefault(l=>l.Entity.IsCurrent(world.Arena.Physics));var p=live is null?Vector3.Zero:WaveLabWorld.Float(world.Arena.Physics.Physics.Bodies.Single(b=>b.State.Definition.Id==world.Arena.Physics.GetColliderId(live.Entity.Id)).State.Position);free=new(p+new Vector3(3,2.4f,4),p);}
            if(frame is >=115 and <122)Key(0x44,true);if(frame==122)Key(0x44,false);if(frame is >=115 and <=122)Drag(6,0);if(frame==124)free=new(new(9,9,12),new(0,.5f,0));
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["reset"].Pressed)world.Arena=new();if(snapshot["pause"].Pressed){if(world.Arena.Director.Paused)world.Arena.Director.Resume();else world.Arena.Director.Pause();pauses++;}
        if(snapshot["save"].Pressed){saved=world.Arena.Save();savedMidWave=world.Arena.Director.Live.Count>0&&world.Arena.Director.Frame.Phase!=SpawnWavePhase.Completed;File.WriteAllBytes(Path.Combine(output,"saved-arena.bin"),saved);File.WriteAllBytes(Path.Combine(output,"saved-director.bin"),world.Arena.Director.Save());saves++;}
        bool restored=false;if(snapshot["load"].Pressed&&saved is not null){world.Arena=WaveArena.Restore(saved);loads++;restored=true;restoredExactly=saved.SequenceEqual(world.Arena.Save());if(!restoredExactly||world.Arena.Director.Frame.Events.Count!=0)throw new Exception("WAVE_RESTORE_CHANGED");}
        if(test&&frame is 75 or 76)
        {
            byte[] accepted=world.Arena.Save(),bad=accepted.ToArray();if(frame==75)bad[^1]^=1;
            else
            {
                using var reader=new BinaryReader(new MemoryStream(bad));reader.ReadBytes(8);for(int i=0;i<2;i++){int length=reader.ReadInt32();reader.BaseStream.Position+=length;}int n=reader.ReadInt32();bad[(int)reader.BaseStream.Position+n-1]^=1;SHA256.HashData(bad.AsSpan(0,bad.Length-32)).CopyTo(bad,bad.Length-32);
            }
            try{world.Arena=WaveArena.Restore(bad);throw new Exception("BAD_SAVE_ACCEPTED");}catch(Exception e)when(e.Message=="WAVE_LAB_SNAPSHOT"||e is GameException g&&g.Code=="SPAWN_SNAPSHOT"){failed++;}
            if(!accepted.SequenceEqual(world.Arena.Save()))throw new Exception("FAILED_RESTORE_MUTATED_DOMAINS");
        }
        long tickBefore=world.Arena.Director.Frame.Tick;var update=Stopwatch.StartNew();if(!restored)world.Arena=world.Arena.Step(snapshot["gate"].Pressed,snapshot["block"].Pressed,snapshot["auto"].Pressed,snapshot["oldest"].Pressed,snapshot["clear"].Pressed);update.Stop();updateMs.Add(update.Elapsed.TotalMilliseconds);
        var current=world.Arena.Director.Frame;bool advanced=current.Tick!=tickBefore;
        if(advanced)
        {
            if(current.Blocked.HasFlag(SpawnBlockReason.Capacity))capacityFrames++;if(current.Blocked.HasFlag(SpawnBlockReason.Condition))conditionFrames++;if(current.Blocked.HasFlag(SpawnBlockReason.Placement))placementFrames++;
            foreach(var e in current.Events){events.Add($"{frame}:{current.Tick}:{e.Name}:{e.Phase}:{e.Target?.Id}:{e.Target?.Lifetime}");if(e.Name=="wave.started")started++;if(e.Name=="wave.completed")completed++;}
        }
        int alive=world.Arena.Director.Live.Count(l=>l.Entity.IsCurrent(world.Arena.Physics));peakAlive=Math.Max(peakAlive,alive);world.Synchronize();double now=timer.Elapsed.TotalSeconds;float dt=test?.05f:(float)Math.Clamp(now-previous,0,.1);previous=now;free.Update(snapshot,dt);var direction=free.Direction;
        var camera=new CameraLens(Far:100).Apply(authored,new(free.Position,direction,Vector3.Normalize(Vector3.UnitY-direction*Vector3.Dot(Vector3.UnitY,direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);cameras.Add(free.Position+"/"+direction);
        string text=$"Wave {Math.Min(current.Wave+1,3)}/3 {current.Phase} / 敵 {alive}/4 / 保留 {world.Arena.Director.Pending.Count}\n生成 {current.Accepted}/15 / 削除 {world.Arena.Despawned} / slot再利用 {world.Arena.ColliderReuses}\nGate{(world.Arena.GateOpen?1:0)} 配置閉鎖{(world.Arena.BlockPlacement?1:0)} 自動削除{(world.Arena.AutoDespawn?1:0)} / {current.Blocked}\n保存{saves}・復元{loads} / 停止{(world.Arena.Director.Paused?1:0)}";
        if(text!=lastStatus){doc.SetImage(status,Text(text,130));lastStatus=text;}
        trace.Add($"{frame}:{current.Tick}:{current.Wave}:{current.Phase}:{current.Issued}:{current.Accepted}:{current.Retired}:{alive}:{current.Blocked}:{world.Arena.ColliderReuses}");
        string? capture=test?frame switch{2=>"initial",6=>"blocked",14=>"capacity",24=>"saved",28=>"restore",60=>"waiting",114=>"near",118=>"travel",124=>"far",170=>"complete",_=>null}:null;
        var present=Stopwatch.StartNew();var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);present.Stop();presentMs.Add(present.Elapsed.TotalMilliseconds);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);File.WriteAllBytes(Path.Combine(output,capture+"-arena.bin"),world.Arena.Save());captures.Add(capture);}
        if(test&&frame>=180){FocusTestWindow();Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
File.WriteAllBytes(Path.Combine(output,"arena.bin"),world.Arena.Save());File.WriteAllBytes(Path.Combine(output,"director.bin"),world.Arena.Director.Save());File.WriteAllBytes(Path.Combine(output,"physics.bin"),world.Arena.Physics.Save());File.WriteAllBytes(Path.Combine(output,"logic.bin"),world.Arena.Logic.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"events.txt"),string.Join('\n',events));
if(test&&(consumer.PresentCount!=180||world.Arena.Director.Frame.Phase!=SpawnWavePhase.Completed||world.Arena.Stats.Read(world.Arena.Spawned.Value)!=15||world.Arena.Stats.Read(world.Arena.Completed.Value)!=3||world.Arena.Despawned!=15||world.Arena.ColliderReuses<8||peakAlive!=4||capacityFrames==0||conditionFrames==0||placementFrames==0||started!=3||completed!=3||pauses!=2||saves!=1||loads!=1||failed!=2||!restoredExactly||!savedMidWave||captures.Count!=10||cameras.Count<8))throw new Exception($"WAVE_SELF_TEST frames={consumer.PresentCount};phase={world.Arena.Director.Frame.Phase};spawn={world.Arena.Director.Frame.Accepted};despawn={world.Arena.Despawned};reuse={world.Arena.ColliderReuses};peak={peakAlive};cap={capacityFrames};condition={conditionFrames};placement={placementFrames};started={started};complete={completed};pause={pauses};save={saves};load={loads};failed={failed};savedMid={savedMidWave};camera={cameras.Count}");
updateMs.Sort();presentMs.Sort();using(var stream=File.Create(Path.Combine(output,"spawn-wave.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("spawned",world.Arena.Director.Frame.Accepted);w.WriteNumber("despawned",world.Arena.Despawned);w.WriteNumber("colliderReuses",world.Arena.ColliderReuses);w.WriteNumber("peakAlive",peakAlive);w.WriteNumber("wavesStarted",started);w.WriteNumber("wavesCompleted",completed);w.WriteNumber("capacityFrames",capacityFrames);w.WriteNumber("conditionFrames",conditionFrames);w.WriteNumber("placementFrames",placementFrames);w.WriteNumber("placementRejected",world.Arena.PlacementRejected);w.WriteNumber("pauses",pauses);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedCandidates",failed);w.WriteBoolean("savedMidWave",savedMidWave);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("cameraCount",cameras.Count);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("gameUpdateCpuMedianMs",updateMs.Count>0?updateMs[updateMs.Count/2]:0);w.WriteNumber("cpuPresentMedianMs",presentMs.Count>0?presentMs[presentMs.Count/2]:0);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Spawn Wave: {consumer.PresentCount} Present; spawned={world.Arena.Director.Frame.Accepted}; waves={completed}; collider reuse={world.Arena.ColliderReuses}; renderer {resources.Created}/{resources.Destroyed}.");
void FocusTestWindow()
{
    for(int attempt=0;attempt<3;attempt++)
    {
        window.PumpEvents();window.TakePointerEvents();
        uint own=WaveNative.CurrentThread(),other=WaveNative.WindowThread(WaveNative.Active(),out _);
        bool attached=other!=0&&other!=own&&WaveNative.Attach(own,other,1)!=0;
        try
        {
            WaveNative.Show(window.Handle,9);WaveNative.Raise(window.Handle);WaveNative.Foreground(window.Handle);
            if(!window.Focused)WaveNative.Focus(0);WaveNative.Focus(window.Handle);
        }
        finally{if(attached)WaveNative.Attach(own,other,0);}
        if(!window.Focused)WaveNative.Focus(0);WaveNative.Focus(window.Handle);
        window.PumpEvents();window.TakePointerEvents();
        if(window.Focused&&WaveNative.Active()==window.Handle)return;
    }
    throw new Exception($"SELF_TEST_WINDOW_FOCUS_REQUIRED focused={window.Focused} active={WaveNative.Active()} handle={window.Handle}");
}
void Key(uint code,bool down)=>WaveNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>WaveNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class WaveNative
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



