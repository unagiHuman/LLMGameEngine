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
var nativeBefore=WindowsTextRasterizer.NativeObservation();var textCache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string s,int height=150)=>textCache.GetOrCook(s,new(FontSize:22,Width:700,Height:height)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(20,20,730,175),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(12,10,700,150),Text("Combat   青:発射元  赤:標的  黄:壁の後ろの標的\n1/2:発射元 / Space:弾 / E:Hitbox / I:赤を無敵\nH:回復 / P:停止 / R:Reset / F5保存・F9復元\n右drag・WASD/QE:自由Camera / F10:終了"),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(730,135),new(-20,-20)),new(.015f,.025f,.04f,.95f));
var status=doc.AddImage("status",UiRectTransform.Fixed(12,10,700,110),Text("準備中",110),hud);
var bindings=FreeCameraController.DefaultBindings.Concat(new[]{
    new InputActionBinding("source.1",InputSource.Keyboard,"1"),new InputActionBinding("source.2",InputSource.Keyboard,"2"),new InputActionBinding("fire",InputSource.Keyboard,"space"),new InputActionBinding("melee",InputSource.Keyboard,"e"),
    new InputActionBinding("invulnerable",InputSource.Keyboard,"i"),new InputActionBinding("heal",InputSource.Keyboard,"h"),new InputActionBinding("pause",InputSource.Keyboard,"p"),new InputActionBinding("reset",InputSource.Keyboard,"r"),
    new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("G6 Combat | Space projectile E hitbox I invulnerable | RMB camera | F10 close"));
var world=new CombatLabWorld();int source=1;var free=new FreeCameraController(new(-8,7,10),new(-.5f,.6f,0));
var authored=ForwardCamera.Create(new(-8,7,10),new(-.5f,.6f,0),new(-4,8,6),Vector3.Zero)with{Ambient=.5f};
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;
int frame=0,shots=0,jabs=0,rejected=0,wallHits=0,damageHits=0,invulnerableHits=0,deaths=0,pauses=0,saves=0,loads=0,failed=0;bool restoredExactly=false,savedInFlight=false;long maxDisplacement=0;
byte[]? saved=null;string lastStatus="";var cameras=new HashSet<string>();var trace=new List<string>();var eventTrace=new List<string>();var captures=new List<string>();var updateMs=new List<double>();var presentMs=new List<double>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            FocusTestWindow();if(frame is 11 or 41 or 58 or 72 or 112 or 136)Tap(0x20);if(frame is 24 or 25 or 108)Tap(0x45);if(frame is 40 or 56)Tap(0x49);
            if(frame is 28 or 32)Tap(0x50);if(frame==62)Tap(0x74);if(frame==68)Tap(0x78);if(frame==72)Tap(0x32);if(frame==108)Tap(0x31);
            if(frame==130){var p=CombatLabWorld.Float(world.Arena.Physics.Physics.Bodies.Single(b=>b.State.Definition.Id==3).State.Position);free=new(p+new Vector3(3,2.4f,4),p);}
            if(frame is >=132 and <140)Key(0x44,true);if(frame==140)Key(0x44,false);if(frame is >=132 and <=140)Drag(6,0);if(frame==156)free=new(new(8,9,12),new(-.5f,.7f,0));
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        for(int i=1;i<=2;i++)if(snapshot["source."+i].Pressed)source=i;
        if(snapshot["reset"].Pressed)world.Arena=new();
        if(snapshot["invulnerable"].Pressed)world.Arena.Enemy.Write(world.Arena.Health.Invulnerable,!world.Arena.Invulnerable);
        if(snapshot["pause"].Pressed){if(world.Arena.Combat.Paused)world.Arena.Combat.Resume();else world.Arena.Combat.Pause();pauses++;}
        if(snapshot["save"].Pressed){saved=world.Arena.Save();savedInFlight=world.Arena.Combat.Frame.Active.Any(a=>a.Definition=="bolt");File.WriteAllBytes(Path.Combine(output,"saved-arena.bin"),saved);File.WriteAllBytes(Path.Combine(output,"saved-combat.bin"),world.Arena.Combat.Save());saves++;}
        bool restored=false;
        if(snapshot["load"].Pressed&&saved is not null){world.Arena=CombatArena.Restore(saved);loads++;restored=true;restoredExactly=world.Arena.Save().SequenceEqual(saved);if(!restoredExactly||world.Arena.Combat.Frame.Events.Count!=0)throw new Exception("COMBAT_RESTORE_CHANGED");}
        if(test&&frame is 80 or 81)
        {
            byte[] accepted=world.Arena.Save(),bad=accepted.ToArray();
            if(frame==80)bad[^1]^=1;else{bad[^33]^=1;SHA256.HashData(bad.AsSpan(0,bad.Length-32)).CopyTo(bad,bad.Length-32);}
            try{world.Arena=CombatArena.Restore(bad);throw new Exception("BAD_SAVE_ACCEPTED");}
            catch(Exception e)when(e.Message=="COMBAT_DEMO_SNAPSHOT"||e is GameException g&&g.Code=="COMBAT_SNAPSHOT"){failed++;}
            if(!world.Arena.Save().SequenceEqual(accepted))throw new Exception("FAILED_RESTORE_MUTATED_DOMAIN");
        }
        long beforeTick=world.Arena.Combat.Frame.Tick;var updateClock=Stopwatch.StartNew();if(!restored)world.Arena=world.Arena.Step(source,snapshot["fire"].Pressed,snapshot["melee"].Pressed,snapshot["heal"].Pressed);updateClock.Stop();updateMs.Add(updateClock.Elapsed.TotalMilliseconds);
        bool advanced=world.Arena.Combat.Frame.Tick!=beforeTick;var current=world.Arena.Combat.Frame;
        if(advanced)
        {
            shots+=current.Requests.Count(r=>r.Status==CombatRequestStatus.Started&&current.Active.Any(a=>a.Id==r.AttackId&&a.Definition=="bolt"));
            jabs+=current.Requests.Count(r=>r.Status==CombatRequestStatus.Started&&current.Active.Any(a=>a.Id==r.AttackId&&a.Definition=="jab"));rejected+=current.Requests.Count(r=>r.Status==CombatRequestStatus.Cooldown);
            wallHits+=current.Impacts.Count(i=>i.Target.ColliderId==5);damageHits+=current.Hits.Count;
            if(world.Arena.Invulnerable)invulnerableHits+=current.Hits.Count(h=>h.Target.ColliderId==3&&world.Arena.Enemy.Read(world.Arena.Health.LastDamage)==0);
            if(world.Arena.Enemy.Read(world.Arena.Health.Died))deaths++;
            foreach(var h in current.Hits)eventTrace.Add($"{frame}:{current.Tick}:{h.Definition}:{h.Target.Entity}:{h.Damage}:{world.Arena.Enemy.Read(world.Arena.Health.LastDamage)}");
        }
        var enemy=world.Arena.Physics.Physics.Bodies.Single(b=>b.State.Definition.Id==3);maxDisplacement=Math.Max(maxDisplacement,enemy.State.Position.XRaw-CombatArena.F("-2.2").Raw);
        world.Synchronize(advanced);double now=timer.Elapsed.TotalSeconds;float dt=test?.05f:(float)Math.Clamp(now-previous,0,.1);previous=now;free.Update(snapshot,dt);var direction=free.Direction;
        var camera=new CameraLens(Far:100).Apply(authored,new(free.Position,direction,Vector3.Normalize(Vector3.UnitY-direction*Vector3.Dot(Vector3.UnitY,direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);cameras.Add(free.Position+"/"+direction);
        string text=$"発射元 {source} / 赤HP {world.Arena.Hp}/80 / 黄HP {world.Arena.Protected.Read(world.Arena.Health.Value)}/80\n弾 {shots} / Hitbox {jabs} / 壁 {wallHits} / 無敵 {(world.Arena.Invulnerable?1:0)}\n命中 {damageHits} / 拒否 {rejected} / 保存{saves}・復元{loads} / 停止{(world.Arena.Combat.Paused?1:0)}";
        if(text!=lastStatus){doc.SetImage(status,Text(text,110));lastStatus=text;}
        trace.Add($"{frame}:{current.Tick}:{world.Arena.Hp}:{enemy.State.Position.XRaw}:{enemy.State.Velocity.XRaw}:{current.Active.Count}:{current.Hits.Count}:{current.Impacts.Count}");
        string? capture=test?frame switch{10=>"initial",25=>"hitbox",51=>"invulnerable",62=>"in-flight",68=>"restore",94=>"wall",130=>"near",138=>"travel",156=>"far",_=>null}:null;
        var presentClock=Stopwatch.StartNew();var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);presentClock.Stop();presentMs.Add(presentClock.Elapsed.TotalMilliseconds);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);File.WriteAllBytes(Path.Combine(output,capture+"-arena.bin"),world.Arena.Save());captures.Add(capture);}
        if(test&&frame>=180){FocusTestWindow();Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
File.WriteAllBytes(Path.Combine(output,"arena.bin"),world.Arena.Save());File.WriteAllBytes(Path.Combine(output,"combat.bin"),world.Arena.Combat.Save());File.WriteAllBytes(Path.Combine(output,"physics.bin"),world.Arena.Physics.Save());File.WriteAllBytes(Path.Combine(output,"health.bin"),world.Arena.Logic.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"events.txt"),string.Join('\n',eventTrace));
if(test&&(consumer.PresentCount!=180||shots<5||jabs<1||rejected<1||wallHits<1||damageHits<4||invulnerableHits<1||deaths<1||pauses!=2||saves!=1||loads!=1||failed!=2||!restoredExactly||!savedInFlight||maxDisplacement<CombatArena.F("0.3").Raw||captures.Count!=9||cameras.Count<8||world.Arena.Protected.Read(world.Arena.Health.Value)!=80))throw new Exception($"COMBAT_SELF_TEST frames={consumer.PresentCount};shot={shots};jab={jabs};reject={rejected};wall={wallHits};hits={damageHits};invuln={invulnerableHits};death={deaths};pause={pauses};save={saves};load={loads};failed={failed};inFlight={savedInFlight};restore={restoredExactly};displacement={maxDisplacement};cameras={cameras.Count}");
updateMs.Sort();presentMs.Sort();
using(var stream=File.Create(Path.Combine(output,"combat.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("shots",shots);w.WriteNumber("hitboxes",jabs);w.WriteNumber("cooldownRejected",rejected);w.WriteNumber("wallImpacts",wallHits);w.WriteNumber("hits",damageHits);w.WriteNumber("invulnerableHits",invulnerableHits);w.WriteNumber("deaths",deaths);w.WriteNumber("hp",world.Arena.Hp);w.WriteNumber("protectedHp",world.Arena.Protected.Read(world.Arena.Health.Value));w.WriteNumber("pauses",pauses);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedCandidates",failed);w.WriteBoolean("savedInFlight",savedInFlight);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("maxDisplacementRaw",maxDisplacement);w.WriteNumber("cameraCount",cameras.Count);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("combatUpdateCpuMedianMs",updateMs.Count>0?updateMs[updateMs.Count/2]:0);w.WriteNumber("cpuPresentMedianMs",presentMs.Count>0?presentMs[presentMs.Count/2]:0);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Combat: {consumer.PresentCount} Present; shots={shots}; hitboxes={jabs}; hits={damageHits}; wall={wallHits}; HP={world.Arena.Hp}; renderer {resources.Created}/{resources.Destroyed}.");
void FocusTestWindow()
{
    for(int attempt=0;attempt<3;attempt++)
    {
        window.PumpEvents();window.TakePointerEvents();
        uint own=CombatNative.CurrentThread(),other=CombatNative.WindowThread(CombatNative.Active(),out _);
        bool attached=other!=0&&other!=own&&CombatNative.Attach(own,other,1)!=0;
        try
        {
            CombatNative.Show(window.Handle,9);CombatNative.Raise(window.Handle);CombatNative.Foreground(window.Handle);
            if(!window.Focused)CombatNative.Focus(0);CombatNative.Focus(window.Handle);
        }
        finally{if(attached)CombatNative.Attach(own,other,0);}
        if(!window.Focused)CombatNative.Focus(0);CombatNative.Focus(window.Handle);
        window.PumpEvents();window.TakePointerEvents();
        if(window.Focused&&CombatNative.Active()==window.Handle)return;
    }
    throw new Exception($"SELF_TEST_WINDOW_FOCUS_REQUIRED focused={window.Focused} active={CombatNative.Active()} handle={window.Handle}");
}
void Key(uint code,bool down)=>CombatNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>CombatNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class CombatNative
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


