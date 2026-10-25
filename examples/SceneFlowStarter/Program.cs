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

if (args.Length is < 3 or > 4 || args.Length == 4 && args[3] != "--self-test") throw new ArgumentException("shaders overlay-shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]), overlays=Path.GetFullPath(args[1]), output=Path.GetFullPath(args[2]); bool test=args.Length==4;
GameFormat.NewDirectory(output); var nativeBefore=WindowsTextRasterizer.NativeObservation();
Texture2DAsset Text(string text,int width=400,int height=55,float size=25)=>WindowsTextRasterizer.Cook(text,new(FontSize:size,Width:width,Height:height)).Texture;
var doc=new UiDocument(); var panel=doc.AddPanel("menu",UiRectTransform.Fixed(24,24,450,600),new(.012f,.022f,.04f,.96f));
var heading=doc.AddImage("phase",UiRectTransform.Fixed(20,10,410,60),Text("Title",410,60,32),panel);
var primary=doc.AddButton("primary",UiRectTransform.Fixed(20,80,410,64),Text("開始"),panel);
var pause=doc.AddButton("pause",UiRectTransform.Fixed(20,160,410,64),Text("一時停止"),panel);
var next=doc.AddButton("next",UiRectTransform.Fixed(20,240,410,64),Text("別のシーンへ (N)"),panel);
var save=doc.AddButton("save",UiRectTransform.Fixed(20,320,410,64),Text("保存"),panel);
var load=doc.AddButton("load",UiRectTransform.Fixed(20,400,410,64),Text("保存から再開"),panel);
var title=doc.AddButton("title",UiRectTransform.Fixed(20,480,410,64),Text("タイトルへ"),panel);
doc.AddImage("hint",UiRectTransform.Fixed(20,550,410,45),Text("右drag / WASD / QE。B:読込失敗",410,45,18),panel);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(480,120),new(-24,-24)),new(.02f,.04f,.03f,.95f));
var status=doc.AddImage("status",UiRectTransform.Fixed(12,12,456,95),Text("",456,95),hud);
var input=new InputActionMap(FreeCameraController.DefaultBindings.Concat(UiInteraction.DefaultBindings).Concat(new[]{new InputActionBinding("app.exit",InputSource.Keyboard,"key-79"),new InputActionBinding("scene.next",InputSource.Keyboard,"n"),new InputActionBinding("scene.fail",InputSource.Keyboard,"b")}));
using var window=new GameWindow(input,new("Scene Flow | Title / Play / Pause / GameOver / Retry | RMB camera | F10 close"));
using var flow=new GameplaySceneFlow<FlowLevel>(FlowLevel.Definitions().Concat(new[]{new GameplaySceneDefinition<FlowLevel>("broken",1,()=>new(2),bytes=>new(2,bytes),_=>throw new GameException("DEMO_SCENE_REJECTED"))}),"blue");
var interaction=new UiInteraction(); var worldPointer=new PointerInteraction();
var camera=new FreeCameraController(new(5,3.5f,7),new(0,.8f,0));
var authored=ForwardCamera.Create(camera.Position,new(0,.8f,0),new(5,7,4),Vector3.Zero) with {Ambient=.35f};
var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,16f/9,.1f,100); projection.M22=-projection.M22;
authored=authored with {ViewProjection=Matrix4x4.CreateLookAt(authored.Eye,authored.Eye-authored.ViewDirection,Vector3.UnitY)*projection};
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
{MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Path.Combine(overlays,"ui-overlay.vert.spv"),Path.Combine(overlays,"ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true); ForwardWindowPresenter? presenter=null;
byte[]? checkpoint=null, pauseBytes=null; int frame=0, commands=0, saves=0, restores=0, failures=0, cancelled=0, stopped=0, gameovers=0;
long seenRevision=-1,seenScore=-1; string seenKey=""; GameplayPhase seenPhase=(GameplayPhase)(-1); var trace=new List<string>();
var clock=Stopwatch.StartNew(); double previous=clock.Elapsed.TotalSeconds; var captures=new List<string>(); bool staleReleaseSafe=false; long sizeRevision=window.SizeRevision;
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle); FlowNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame is 2 or 12 or 44 or 51)Click(100,135);
            if(frame==8)Click(100,215); if(frame is 11 or 20)Click(100,375);
            if(frame==17)Click(100,295); if(frame==24)Click(100,455); if(frame==49)Click(100,535);
            if(frame==27)Mouse(0x204,2,700,450);
            if(frame==28){Mouse(0x200,2,735,460);Mouse(0x205,0,735,460);}
            if(frame==30){Key(0x53,true);Key(0x10,true);} if(frame==36){Key(0x53,false);Key(0x10,false);}
            if(frame==38)Tap(0x42);
            if(frame==52)Mouse(0x201,1,100,375); if(frame==53)Tap(0x4e); if(frame==54)Mouse(0x202,0,100,375);
        }
        var snapshot=window.PumpEvents(); var pointers=window.TakePointerEvents(); if(!window.IsOpen)break;
        if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}
        if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        UpdateUi(); var viewport=new UiViewport(window.Width,window.Height); var layout=doc.Layout(Math.Max(1,window.Width),Math.Max(1,window.Height));
        var events=new List<UiEvent>(); events.AddRange(interaction.Refresh(layout,viewport).Events);
        foreach(var pointer in pointers)
        {
            var pointerResult=interaction.ProcessPointer(pointer,layout,viewport); events.AddRange(pointerResult.Events);
            if(!pointerResult.Handled) worldPointer.Process(pointer,flow.Current.Frame(camera.Apply(authored)).CreatePicker(),new(0,0,Math.Max(1,window.Width),Math.Max(1,window.Height)));
        }
        events.AddRange(interaction.ProcessActions(snapshot,layout,viewport).Events);
        long before=flow.Revision;
        var activated=events.Where(e=>e.Kind==UiEventKind.Activated).Select(e=>(UiEvent?)e).FirstOrDefault();
        if(activated is not null)
        {
            commands++; string command=activated.Value.Target.Name; trace.Add(frame+":ui:"+command);
            if(command=="primary") { if(flow.Phase==GameplayPhase.Title)flow.Start(); else if(flow.Phase==GameplayPhase.Pause)flow.Resume(); else if(flow.Phase==GameplayPhase.GameOver)flow.Retry(); }
            if(command=="pause")flow.Pause();
            if(command=="next")flow.Switch(flow.SceneKey=="blue"?"red":"blue");
            if(command=="title")flow.ReturnToTitle();
            if(command=="save"){checkpoint=flow.Save();saves++;File.WriteAllBytes(Path.Combine(output,"checkpoint.bin"),checkpoint);}
            if(command=="load"&&checkpoint is not null){flow.Restore(checkpoint);restores++;}
        }
        if(snapshot["scene.next"].Pressed)flow.Switch(flow.SceneKey=="blue"?"red":"blue");
        if(snapshot["scene.fail"].Pressed)
        {
            var owner=flow.Current; byte[] bytes=flow.Save();
            try { flow.Switch("broken"); throw new Exception("FAILED_SCENE_ACCEPTED"); }
            catch(GameException e) when(e.Code=="DEMO_SCENE_REJECTED") { if(!ReferenceEquals(owner,flow.Current)||!bytes.SequenceEqual(flow.Save()))throw new Exception("ACCEPTED_SCENE_CHANGED"); failures++; }
        }
        bool boundary=flow.Revision!=before || activated?.Target==load;
        if(!boundary && activated is null)
        {
            if(!flow.Step(level=>level.Tick()))stopped++;
            if(flow.Phase==GameplayPhase.Play&&flow.Current.TimeLeft==0){flow.EndGame();gameovers++;boundary=true;}
        }
        if(boundary)
        {
            var reset=interaction.CancelAll(); cancelled+=reset.Events.Count(e=>e.Kind==UiEventKind.Cancelled); worldPointer.CancelAll(); input.Cancel();
            trace.Add(frame+":flow:"+flow.SceneKey+":"+flow.Phase+":"+flow.Revision+":"+flow.Activation);
        }
        if(test&&frame==8)pauseBytes=flow.Save();
        if(test&&frame==10&&!flow.Save().SequenceEqual(pauseBytes!))throw new Exception("PAUSE_ADVANCED");
        if(test&&frame==54)staleReleaseSafe=saves==2;
        double now=clock.Elapsed.TotalSeconds; float dt=test?(frame is >=30 and <=35?.1f:1f/60):(float)Math.Clamp(now-previous,0,.1); previous=now;
        if(!boundary)camera.Update(snapshot,dt); UpdateUi(); layout=doc.Layout(Math.Max(1,window.Width),Math.Max(1,window.Height)); interaction.Refresh(layout,viewport);
        string? capture=test?frame switch{1=>"title",10=>"pause",18=>"near",32=>"travel",38=>"failed-candidate",43=>"game-over",45=>"retry",60=>"far",_=>null}:null;
        var presented=presenter.Present(flow.Current.Frame(camera.Apply(authored)).ToForwardFrameInput() with{Overlay=layout.Draw(interaction)},capture is not null);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);captures.Add(capture);}
        if(test&&frame>=60){window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources(); var consumer=presenter!.Resources(); var native=WindowsTextRasterizer.NativeObservation();
File.WriteAllBytes(Path.Combine(output,"final.bin"),flow.Save()); File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
string result=$"scene={flow.SceneKey};phase={flow.Phase};score={flow.Current.Score};time={flow.Current.TimeLeft};physics={flow.Current.Physics.Tick};revision={flow.Revision};activation={flow.Activation}";
File.WriteAllText(Path.Combine(output,"result.txt"),result); flow.Dispose();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live||FlowLevel.Created!=FlowLevel.Disposed)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=60||commands!=10||saves!=2||restores!=1||failures!=1||gameovers!=1||!staleReleaseSafe||cancelled!=1||captures.Count!=8||flow.LastCleanupError is not null))throw new Exception($"FLOW_SELF_TEST commands={commands};saves={saves};restores={restores};failures={failures};over={gameovers};stale={staleReleaseSafe};cancel={cancelled};result={result}");
using(var stream=File.Create(Path.Combine(output,"flow.json")))using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    writer.WriteStartObject(); writer.WriteString("status","passed");writer.WriteString("result",result);writer.WriteNumber("frames",consumer.PresentCount);
    writer.WriteNumber("commands",commands);writer.WriteNumber("saves",saves);writer.WriteNumber("restores",restores);writer.WriteNumber("failedCandidates",failures);writer.WriteNumber("gameovers",gameovers);writer.WriteBoolean("staleReleaseSafe",staleReleaseSafe);writer.WriteNumber("cancelled",cancelled);writer.WriteNumber("stoppedFrames",stopped);
    writer.WriteNumber("sceneCreated",FlowLevel.Created);writer.WriteNumber("sceneDisposed",FlowLevel.Disposed);writer.WriteNumber("rendererCreated",resources.Created);writer.WriteNumber("rendererDestroyed",resources.Destroyed);writer.WriteNumber("presenterCreated",consumer.Created);writer.WriteNumber("presenterDestroyed",consumer.Destroyed);writer.WriteNumber("handlesOpened",consumer.NtHandlesOpened);writer.WriteNumber("handlesClosed",consumer.NtHandlesClosed);writer.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);writer.WriteNumber("fontReleased",native.Released-nativeBefore.Released);writer.WriteNumber("ordinaryImageReadbackBytes",0);writer.WriteNumber("cpuImageTransferBytes",0);writer.WriteEndObject();
}
Console.WriteLine($"Scene flow: {consumer.PresentCount} Present; {result}; scene {FlowLevel.Created}/{FlowLevel.Disposed}; renderer {resources.Created}/{resources.Destroyed}.");
void UpdateUi()
{
    if(seenPhase!=flow.Phase){doc.SetImage(heading,Text(flow.Phase.ToString(),410,60,32));doc.SetImage(primary,Text(flow.Phase switch{GameplayPhase.Pause=>"再開",GameplayPhase.GameOver=>"リトライ",_=>"開始"}));doc.SetEnabled(primary,flow.Phase!=GameplayPhase.Play);doc.SetEnabled(pause,flow.Phase==GameplayPhase.Play);seenPhase=flow.Phase;}
    doc.SetEnabled(load,checkpoint is not null);
    if(seenRevision!=flow.Revision||seenScore!=flow.Current.Score||seenKey!=flow.SceneKey){doc.SetImage(status,Text($"{flow.SceneKey} / Score {flow.Current.Score}\n残り {flow.Current.TimeLeft} tick",456,95));seenRevision=flow.Revision;seenScore=flow.Current.Score;seenKey=flow.SceneKey;}
}
void Key(uint code,bool down)=>FlowNative.Send(window.Handle,down?0x100u:0x101u,code,0);
void Tap(uint code){Key(code,true);Key(code,false);}
void Click(int x,int y){Mouse(0x201,1,x,y);Mouse(0x202,0,x,y);}
void Mouse(uint message,nuint button,int x,int y)=>FlowNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
internal static partial class FlowNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
