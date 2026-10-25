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
var nativeBefore=WindowsTextRasterizer.NativeObservation();var cache=new TextAssetCache();var interaction=new UiInteraction();var doc=new UiDocument();
Texture2DAsset Text(string value,int width,int height)=>cache.GetOrCook(value,new(FontSize:18,Width:width,Height:height,Padding:0)).Texture;
var help=doc.AddPanel("help",UiRectTransform.Fixed(20,20,650,145),new(.015f,.025f,.04f,.95f));doc.AddImage("controls",UiRectTransform.Fixed(12,10,625,125),Text("Dialogue / Choice / 分岐・表示\nT:話しかける / Space:全文表示・次へ / 1～4:選択\n選択肢クリック・Tab→Enter / Escape:会話を閉じる\nL:結晶を拾う / B:受取停止 / P:停止 / R:Reset\nF5保存・F9復元 / 右drag・WASD/QE / F10終了",625,125),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.UnitX,Vector2.UnitX,new(490,150),new(-20,20)),new(.015f,.025f,.04f,.95f));var status=doc.AddImage("status",UiRectTransform.Fixed(12,10,465,130),Text("準備中",465,130),hud);var panel=new DialoguePanel(doc,"talk",cache);
var keys=new Dictionary<string,string>{{"talk","t"},{"next","space"},{"cancel","escape"},{"pickup","l"},{"block","b"},{"pause","p"},{"reset","r"},{"save","key-74"},{"load","key-78"},{"app.exit","key-79"},{"ui.next","tab"},{"ui.previous","up"},{"ui.submit","enter"},{"ui.cancel","escape"},{"ui.reverse","shift"}};
for(int i=1;i<=4;i++)keys.Add("choice"+i,i.ToString());var input=new InputActionMap(FreeCameraController.DefaultBindings.Concat(keys.Select(p=>new InputActionBinding(p.Key,InputSource.Keyboard,p.Value))));using var window=new GameWindow(input,new("G6 Dialogue | T talk Space next | Click choices | RMB camera | F10 close"));
var world=new DialogueLabWorld();var free=new FreeCameraController(new(-5,4.7f,8),new(0,.4f,0));var authored=ForwardCamera.Create(new(-5,4.7f,8),new(0,.4f,0),new(-4,8,6),Vector3.Zero)with{Ambient=.5f};
string Shader(string name)=>Path.Combine(shaders,name);var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,pauses=0,saves=0,loads=0,failed=0,rejected=0,started=0,choices=0,completed=0,cancelled=0,gifts=0,opened=0,pickups=0,pointerActivated=0,keyboardActivated=0;bool restoredExactly=false,savedRevealing=false;
byte[]? saved=null;string lastStatus="",message="Tで灯台守に話しかける";var cameras=new HashSet<string>();var captures=new List<string>();var trace=new List<string>();var events=new List<string>();var updateMs=new List<double>();var presentMs=new List<double>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            FocusTestWindow();if(frame is 3 or 13 or 55 or 65 or 75 or 85)Tap(0x54);
            if(frame is 5 or 7 or 9 or 15 or 17 or 19 or 23 or 25 or 27 or 45 or 47 or 51 or 53 or 57 or 59 or 61 or 67 or 69 or 71 or 77 or 79 or 81 or 87 or 89 or 91 or 144 or 146 or 148)Tap(0x20);
            if(frame==11)Tap(0x33);if(frame==21){var b=doc.Layout(window.Width,window.Height).Nodes.Single(n=>n.Handle.Name=="talk.choice1");int x=(int)(b.Bounds.X+b.Bounds.Width/2),y=(int)(b.Bounds.Y+b.Bounds.Height/2);Mouse(0x201,1,x,y);Mouse(0x202,0,x,y);}
            if(frame==29)Tap(0x4C);if(frame is 31 or 35)Tap(0x42);if(frame is 33 or 41)Tap(0x31);if(frame is 37 or 39)Tap(0x50);if(frame==43)Tap(0x74);if(frame==49)Tap(0x78);if(frame is 63 or 73)Tap(0x34);if(frame==83)Tap(0x1B);if(frame==140)Tap(0x09);if(frame==142)Tap(0x0D);
            if(frame==110)free=new(new(-4.1f,3.4f,5.5f),new(-.5f,0,0));if(frame is >=111 and <118)Key(0x44,true);if(frame==118)Key(0x44,false);if(frame is >=111 and <=118)Drag(6,0);if(frame==120)free=new(new(8,9,12),new(0,0,0));
        }
        var snapshot=window.PumpEvents();var pointer=window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["reset"].Pressed){world.Arena=new();interaction.CancelAll();}if(snapshot["pause"].Pressed&&world.Arena.Dialogue.Status==DialogueStatus.Active){world.Arena.Dialogue.SetPaused(!world.Arena.Dialogue.Paused);pauses++;}
        if(snapshot["save"].Pressed){saved=world.Arena.Save();var v=world.Arena.View();savedRevealing=v.Node=="thanks"&&!v.Revealed&&v.Text.Length>0;File.WriteAllBytes(Path.Combine(output,"saved-arena.bin"),saved);File.WriteAllBytes(Path.Combine(output,"saved-dialogue.bin"),world.Arena.Dialogue.Save());saves++;}
        bool restored=false;if(snapshot["load"].Pressed&&saved is not null){world.Arena=DialogueArena.Restore(saved);interaction.CancelAll();loads++;restored=true;restoredExactly=saved.SequenceEqual(world.Arena.Save());if(!restoredExactly||world.Arena.Events.Count!=0)throw new Exception("DIALOGUE_RESTORE_CHANGED");message="会話と報酬を復元";}
        if(test&&frame is 95 or 96)
        {
            byte[] accepted=world.Arena.Save(),bad=accepted.ToArray();if(frame==95)bad[^1]^=1;
            else{using var reader=new BinaryReader(new MemoryStream(bad));reader.ReadBytes(9);for(int i=0;i<3;i++){int n=reader.ReadInt32();reader.BaseStream.Position+=n;}int length=reader.ReadInt32();bad[(int)reader.BaseStream.Position+length-1]^=1;SHA256.HashData(bad.AsSpan(0,bad.Length-32)).CopyTo(bad,bad.Length-32);}
            try{world.Arena=DialogueArena.Restore(bad);throw new Exception("BAD_SAVE_ACCEPTED");}catch(Exception e)when(e.Message=="DIALOGUE_LAB_SNAPSHOT"||e is GameException g&&g.Code=="DIALOGUE_SNAPSHOT"){failed++;}if(!accepted.SequenceEqual(world.Arena.Save()))throw new Exception("FAILED_RESTORE_MUTATED_DOMAINS");
        }
        var view=world.Arena.View();panel.Refresh(view,interaction);var layout=doc.Layout(window.Width,window.Height);var uiEvents=new List<UiEvent>();
        foreach(var p in pointer){var result=interaction.ProcessPointer(p,layout,new(window.Width,window.Height));pointerActivated+=result.Events.Count(e=>e.Kind==UiEventKind.Activated);uiEvents.AddRange(result.Events);}
        var keyboard=interaction.ProcessActions(snapshot,layout,new(window.Width,window.Height));keyboardActivated+=keyboard.Events.Count(e=>e.Kind==UiEventKind.Activated);uiEvents.AddRange(keyboard.Events);var uiCommand=panel.Resolve(uiEvents);
        string? selected=uiCommand?.Choice?.Id;for(int i=1;i<=4;i++)if(snapshot["choice"+i].Pressed&&view.Choices.Count>=i)selected=view.Choices[i-1].Handle.Id;
        var action=new DialogueInput(snapshot["talk"].Pressed,snapshot["next"].Pressed||uiCommand?.Kind==DialogueUiCommandKind.Next,selected,selected is null?null:view.Revision,snapshot["cancel"].Pressed||uiCommand?.Kind==DialogueUiCommandKind.Close,snapshot["pickup"].Pressed,snapshot["block"].Pressed);
        long tickBefore=world.Arena.Physics.Tick;var update=Stopwatch.StartNew();if(!restored)
        {
            var accepted=world.Arena.Save();try{world.Arena=world.Arena.Step(action);}catch(GameException e){if(!accepted.SequenceEqual(world.Arena.Save()))throw new Exception("FAILED_ACTION_CHANGED_ARENA");rejected++;message=e.Code;}
        }
        update.Stop();updateMs.Add(update.Elapsed.TotalMilliseconds);if(world.Arena.Physics.Tick!=tickBefore)
        {
            foreach(var e in world.Arena.Events)
            {
                events.Add($"{frame}:{world.Arena.Physics.Tick}:{e.Name}:{e.Phase}:{e.ValueRaw}");if(e.Name=="dialogue.started")started++;if(e.Name=="dialogue.choice")choices++;if(e.Name=="dialogue.completed")completed++;if(e.Name=="dialogue.cancelled")cancelled++;if(e.Name=="dialogue.signal"&&e.Phase=="quest.deliver")gifts++;if(e.Name=="dialogue.signal"&&e.Phase=="gate.open")opened++;if(e.Name=="game.pickup")pickups++;
            }
        }
        world.Synchronize();view=world.Arena.View();panel.Refresh(view,interaction);double now=timer.Elapsed.TotalSeconds;free.Update(snapshot,test?.05f:(float)Math.Clamp(now-previous,0,.1));previous=now;var direction=free.Direction;
        var camera=new CameraLens(Far:100).Apply(authored,new(free.Position,direction,Vector3.Normalize(Vector3.UnitY-direction*Vector3.Dot(Vector3.UnitY,direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);cameras.Add(free.Position+"/"+direction);
        string text=$"会話 {view.Status} / {view.Node}\n信頼{world.Arena.Dialogue.Value("trust").Raw} / 訪問{world.Arena.Dialogue.Value("visits").Raw}\n所持 {string.Join(" / ",world.Arena.Bag.Slots.Where(s=>s is not null).Select(s=>s!.Item+"×"+s.Count))}\n薬の報酬{world.Arena.Stats.Read(world.Arena.Gifts.Value)} / 扉{world.Arena.Stats.Read(world.Arena.Gates.Value)} / 受取停止{(world.Arena.BlockRewards?1:0)}\n保存{saves} 復元{loads} 停止{(world.Arena.Dialogue.Paused?1:0)} / {message}";
        if(text!=lastStatus){doc.SetImage(status,Text(text,465,130));lastStatus=text;}
        trace.Add($"{frame}:{world.Arena.Physics.Tick}:{view.Revision}:{view.Node}:{view.Text}:{world.Arena.Dialogue.Value("trust").Raw}:{world.Arena.Stats.Read(world.Arena.Gifts.Value)}:{world.Arena.Stats.Read(world.Arena.Gates.Value)}");
        string? capture=test?frame switch{4=>"revealing",10=>"disabled",22=>"hint",30=>"enabled",34=>"rejected",43=>"saved",49=>"restore",64=>"gate-open",110=>"near",114=>"travel",120=>"far",170=>"final",_=>null}:null;
        var present=Stopwatch.StartNew();var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);present.Stop();presentMs.Add(present.Elapsed.TotalMilliseconds);if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);File.WriteAllBytes(Path.Combine(output,capture+"-arena.bin"),world.Arena.Save());captures.Add(capture);}
        if(test&&frame>=180){FocusTestWindow();Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
File.WriteAllBytes(Path.Combine(output,"arena.bin"),world.Arena.Save());File.WriteAllBytes(Path.Combine(output,"dialogue.bin"),world.Arena.Dialogue.Save());File.WriteAllBytes(Path.Combine(output,"inventory.bin"),world.Arena.Bag.Save());File.WriteAllBytes(Path.Combine(output,"physics.bin"),world.Arena.Physics.Save());File.WriteAllBytes(Path.Combine(output,"logic.bin"),world.Arena.Logic.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"events.txt"),string.Join('\n',events));
if(test&&(consumer.PresentCount!=180||started!=6||choices!=6||completed!=5||cancelled!=1||gifts!=1||opened!=1||pickups!=1||world.Arena.Stats.Read(world.Arena.Gifts.Value)!=2||world.Arena.Stats.Read(world.Arena.Gates.Value)!=1||world.Arena.Bag.Slots.Where(s=>s?.Item=="potion").Sum(s=>s!.Count)!=2||world.Arena.Physics.TryGetHandle(DialogueArena.Id(5),out _)||pointerActivated!=1||keyboardActivated!=1||rejected!=1||pauses!=2||saves!=1||loads!=1||failed!=2||!restoredExactly||!savedRevealing||captures.Count!=12||cameras.Count<8))throw new Exception($"DIALOGUE_SELF_TEST frames={consumer.PresentCount};start={started};choice={choices};end={completed};cancel={cancelled};gift={gifts};gate={opened};pickup={pickups};pointer={pointerActivated};keyboard={keyboardActivated};reject={rejected};pauses={pauses};saves={saves};loads={loads};failed={failed};saved={savedRevealing};camera={cameras.Count}");
updateMs.Sort();presentMs.Sort();using(var stream=File.Create(Path.Combine(output,"dialogue.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("started",started);w.WriteNumber("choices",choices);w.WriteNumber("completed",completed);w.WriteNumber("cancelled",cancelled);w.WriteNumber("rewardSignals",gifts);w.WriteNumber("gateSignals",opened);w.WriteNumber("pickups",pickups);w.WriteNumber("pointerActivated",pointerActivated);w.WriteNumber("keyboardActivated",keyboardActivated);w.WriteNumber("rejected",rejected);w.WriteNumber("pauses",pauses);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedCandidates",failed);w.WriteBoolean("savedRevealing",savedRevealing);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("cameraCount",cameras.Count);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("gameUpdateCpuMedianMs",updateMs[updateMs.Count/2]);w.WriteNumber("cpuPresentMedianMs",presentMs[presentMs.Count/2]);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Dialogue: {consumer.PresentCount} Present; choices={choices}; gift={gifts}; gate={opened}; renderer {resources.Created}/{resources.Destroyed}.");
void FocusTestWindow()
{
    for(int attempt=0;attempt<3;attempt++)
    {
        window.PumpEvents();window.TakePointerEvents();
        uint own=DialogueNative.CurrentThread(),other=DialogueNative.WindowThread(DialogueNative.Active(),out _);
        bool attached=other!=0&&other!=own&&DialogueNative.Attach(own,other,1)!=0;
        try
        {
            DialogueNative.Show(window.Handle,9);DialogueNative.Raise(window.Handle);DialogueNative.Foreground(window.Handle);
            if(!window.Focused)DialogueNative.Focus(0);DialogueNative.Focus(window.Handle);
        }
        finally{if(attached)DialogueNative.Attach(own,other,0);}
        if(!window.Focused)DialogueNative.Focus(0);DialogueNative.Focus(window.Handle);
        window.PumpEvents();window.TakePointerEvents();
        if(window.Focused&&DialogueNative.Active()==window.Handle)return;
    }
    throw new Exception($"SELF_TEST_WINDOW_FOCUS_REQUIRED focused={window.Focused} active={DialogueNative.Active()} handle={window.Handle}");
}
void Key(uint code,bool down)=>DialogueNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>DialogueNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class DialogueNative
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



