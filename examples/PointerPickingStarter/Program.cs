using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Simulation;
using Samples.Scene;

if(args.Length is <2 or >3)throw new Exception("Usage: PointerPickingStarter shaders-directory new-output-directory [--self-test]");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3&&args[2]=="--self-test";
if(args.Length==3&&!test)throw new Exception("OPTION");if(Directory.Exists(output)||File.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
var actions=new InputActionMap(FreeCameraController.DefaultBindings.Append(new InputActionBinding("app.exit",InputSource.Keyboard,"escape")));
using var window=new GameWindow(actions,new("Select objects | Drag purple cube | RMB/WASD: camera | Esc: close"));
var game=SceneGame.Create();for(int n=0;n<400;n++)game.Session.Step();
var visualEntity=SceneGame.Entity(10);game.Session.QueueCreate(new(visualEntity,"draggable",[new(SceneGame.HealthId,[new(SceneGame.ValueId,EcsValue.FromInt64(100))])]));game.Session.Step();
var camera=new FreeCameraController(new(5,3.5f,7),new(0,.8f,0));
var authored=ForwardCamera.Create(camera.Position,new(0,.8f,0),new(5,7,4),Vector3.Zero)with{Ambient=.35f};
var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,16f/9,.1f,100);projection.M22=-projection.M22;
authored=authored with{ViewProjection=Matrix4x4.CreateLookAt(authored.Eye,authored.Eye-authored.ViewDirection,Vector3.UnitY)*projection};
var builder=new RenderSceneBuilder().AddCamera("main",authored);using var physics=game.Bind(builder,"primitives");
var graph=new SceneGraph();Vector3 initialDecor=new(0,1.7f,-2),decorPosition=initialDecor;
graph.AddNodes([new("draggable",null,Matrix4x4.CreateTranslation(decorPosition))]);
ForwardMaterial Material(string id,Vector4 color)=>new(id,color,0,.6f,[255,255,255,255],new string('0',64),"PointerPickingStarter");
var decorMesh=builder.CreateGeometry(PrimitiveFactory.Box("draggable",Fix64.Parse("0.8"),Fix64.Parse("0.8"),Fix64.Parse("0.8")).Mesh);
var decorMaterial=builder.CreateMaterial(Material("purple",new(.65f,.12f,.8f,1)));
var decor=builder.CreateInstance("drag-visual",decorMesh,decorMaterial,graph.Get("draggable").WorldTransform,100,false);
if(!game.Session.TryGetHandle(visualEntity,out var visualLifetime))throw new Exception("VISUAL_ENTITY_MISSING");
var markerMesh=builder.CreateGeometry(PrimitiveFactory.Sphere("marker",Fix64.Parse("0.08")).Mesh);
var markerMaterial=builder.CreateMaterial(Material("selection",new(1,.8f,.03f,1)));
var marker=builder.CreateInstance("selection",markerMesh,markerMaterial,Matrix4x4.CreateTranslation(0,-1000,0),200,false);
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var interaction=new PointerInteraction();var counts=new Dictionary<PointerInteractionKind,int>();var captures=new List<string>();
bool resolved=false,visualResolved=false,positionOnUp=false,viewportMetadata=true,overflowCancelled=false,staleCancelled=false;int frame=0;long sizeRevision=window.SizeRevision;
int cameraTravelFrames=0;
EntityId? clickedEntity=null;
Vector2 pressPoint=default;var clock=System.Diagnostics.Stopwatch.StartNew();double lastTime=clock.Elapsed.TotalSeconds;
var lastFrame=Build();var lastPicker=lastFrame.CreatePicker();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);PointerNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame==3){var point=Pixel(1);Send(0x201,1,point);Send(0x202,0,point);}
            if(frame==5){pressPoint=Pixel(100);Send(0x201,1,pressPoint);}
            if(frame==6)Send(0x200,1,pressPoint+new Vector2(80,15));
            if(frame==7)Send(0x200,1,pressPoint);
            if(frame==8){Send(0x202,0,pressPoint+new Vector2(60,0));var point=window.PointerPosition;positionOnUp=point.X==(int)pressPoint.X+60&&point.Y==(int)pressPoint.Y;}
            if(frame==10){pressPoint=Pixel(100);Send(0x201,1,pressPoint);}
            if(frame==11)PointerNative.Focus(0);
            if(frame==12){PointerNative.Focus(window.Handle);Send(0x202,0,pressPoint);}
            if(frame==13)PointerNative.Size(window.Handle,0,0,0,1000,600,0x16);
            if(frame==16){pressPoint=Pixel(100);Send(0x201,1,pressPoint);}
            if(frame==17){builder.Remove(decor);decor=builder.CreateInstance("drag-visual",decorMesh,decorMaterial,graph.Get("draggable").WorldTransform,100,false);}
            if(frame==18)Send(0x202,0,pressPoint);
            if(frame==20)for(int n=0;n<4500;n++)Send(0x200,0,new(n%800,50));
            if(frame is >=23 and <=28){float t=(frame-22)/6f;camera.Reset(Vector3.Lerp(new(5,3.5f,7),new(10,8,16),t),new(0,.8f,0));cameraTravelFrames++;}
        }
        var input=window.PumpEvents();var samples=window.TakePointerEvents();if(!window.IsOpen)break;
        if(input["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Apply(interaction.CancelAll());continue;}
        bool step=false;
        foreach(var sample in samples)
        {
            viewportMetadata &= sample.SurfaceWidth>0&&sample.SurfaceHeight>0;
            var surface=sample.SurfaceWidth>0&&sample.SurfaceHeight>0?new ScreenViewport(0,0,sample.SurfaceWidth,sample.SurfaceHeight):Viewport();
            foreach(var action in interaction.Process(sample,lastPicker,surface,Pickable))
            {
                Apply([action]);
                if(action.Kind==PointerInteractionKind.Click&&physics.TryResolve(action.Target,out var target))
                {
                    resolved=true;clickedEntity=target.Entity;var component=game.Session.GetComponent(target.Entity,SceneGame.HealthId);
                    game.Session.QueueSet(target.Handle,new(SceneGame.HealthId,[new(SceneGame.ValueId,EcsValue.FromInt64(Math.Max(0,component.Get(SceneGame.ValueId).Raw-1)))]));step=true;
                    builder.SetTransform(marker,Matrix4x4.CreateTranslation(action.WorldPosition+action.Hit!.Value.Normal*.12f));
                }
            }
            if(test&&frame==20)overflowCancelled=samples.Length==1&&sample.Kind==PointerEventKind.CancelAll&&window.DroppedPointerSamples>=4500;
        }
        if(step){game.Session.Step();physics.Synchronize();}
        double now=clock.Elapsed.TotalSeconds;camera.Update(input,test?1f/60:(float)Math.Clamp(now-lastTime,0,.1));lastTime=now;
        var current=Build();int oldCancels=Count(PointerInteractionKind.Cancel);Apply(interaction.Refresh(current.CreatePicker(),Viewport(),Pickable));
        if(frame==17)staleCancelled=Count(PointerInteractionKind.Cancel)>oldCancels;
        if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        string? capture=test?frame switch{4=>"selected",9=>"dragged",22=>"near",25=>"travel",28=>"far",_=>null}:null;
        var observation=presenter.Present(current.ToForwardFrameInput(),capture is not null);
        if(observation.ImageReadbackBytes!=0||observation.CpuImageTransferBytes!=0)throw new Exception("CPU_IMAGE_TRANSFER");
        if(capture is not null){var rgba=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),rgba,1920,1080);captures.Add(capture);}
        lastFrame=current;lastPicker=current.CreatePicker();
        if(test&&frame>=28){window.Close();break;}
    }
}
finally{Apply(interaction.CancelAll());presenter?.Dispose();renderer.Dispose();}
if(presenter is null)throw new Exception("NO_PRESENTER");var r=renderer.Resources();var p=presenter.Resources();
if(r.Live!=0||r.AllocationBytes!=0||p.Live!=0||p.AllocationBytes!=0||p.NtHandlesOpened!=p.NtHandlesClosed)throw new Exception("RESOURCES_RETAINED");
long? finalHealth=clickedEntity is{} selected?game.Session.GetComponent(selected,SceneGame.HealthId).Get(SceneGame.ValueId).Raw:null;
if(test&&(!resolved||!visualResolved||clickedEntity!=SceneGame.Entity(1)||finalHealth!=99||!positionOnUp||!viewportMetadata||!overflowCancelled||!staleCancelled||Count(PointerInteractionKind.Click)!=1||Count(PointerInteractionKind.DragStart)!=1
    ||Count(PointerInteractionKind.DragEnd)!=1||Count(PointerInteractionKind.Cancel)<2||Vector3.Distance(decorPosition,initialDecor)<.1f||captures.Count!=5||cameraTravelFrames!=6))throw new Exception("POINTER_WINDOW_SELF_TEST");
File.WriteAllBytes(Path.Combine(output,"session.bin"),game.Session.Save());File.WriteAllText(Path.Combine(output,"scene-graph.json"),graph.ToJson());
using(var stream=File.Create(Path.Combine(output,"picking.json")))using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteBoolean("automatedWin32Messages",test);writer.WriteNumber("frames",p.PresentCount);
    writer.WriteNumber("cameraTravelFrames",cameraTravelFrames);
    writer.WriteBoolean("entityResolved",resolved);writer.WriteBoolean("pointerPositionOnUp",positionOnUp);writer.WriteBoolean("viewportMetadata",viewportMetadata);
    writer.WriteBoolean("visualEntityResolved",visualResolved);if(clickedEntity is{} clicked)writer.WriteString("clickedEntity",clicked.ToString());else writer.WriteNull("clickedEntity");
    writer.WriteString("draggableEntity",visualEntity.ToString());if(finalHealth is{} health)writer.WriteNumber("clickedEntityHealth",health);else writer.WriteNull("clickedEntityHealth");
    writer.WriteBoolean("overflowCancelled",overflowCancelled);writer.WriteBoolean("staleCaptureCancelled",staleCancelled);writer.WriteNumber("droppedPointerSamples",window.DroppedPointerSamples);
    writer.WriteStartObject("events");foreach(var count in counts)writer.WriteNumber(count.Key.ToString(),count.Value);writer.WriteEndObject();
    writer.WriteStartArray("decorPosition");writer.WriteNumberValue(decorPosition.X);writer.WriteNumberValue(decorPosition.Y);writer.WriteNumberValue(decorPosition.Z);writer.WriteEndArray();
    writer.WriteNumber("ordinaryImageReadbackBytes",0);writer.WriteNumber("cpuImageTransferBytes",0);writer.WriteNumber("diagnosticCaptures",presenter.DiagnosticObservation().Captures);
    writer.WriteNumber("rendererCreated",r.Created);writer.WriteNumber("rendererDestroyed",r.Destroyed);writer.WriteNumber("presenterCreated",p.Created);writer.WriteNumber("presenterDestroyed",p.Destroyed);
    writer.WriteNumber("handlesOpened",p.NtHandlesOpened);writer.WriteNumber("handlesClosed",p.NtHandlesClosed);writer.WriteNumber("tick",game.Session.Tick);writer.WriteEndObject();
}
Console.WriteLine($"Picking: {p.PresentCount} Present; click={Count(PointerInteractionKind.Click)}, drag={Count(PointerInteractionKind.DragEnd)}, cancel={Count(PointerInteractionKind.Cancel)}, entity={resolved}.");
bool Pickable(RenderPickIdentity key)=>key.ObjectId is 1 or 2 or 3 or 100;
int Count(PointerInteractionKind kind)=>counts.GetValueOrDefault(kind);
void Apply(IEnumerable<PointerInteractionEvent> events)
{
    foreach(var e in events)
    {
        counts[e.Kind]=Count(e.Kind)+1;
        bool currentVisual=e.Target.ObjectId==100&&builder.GetPickIdentity(decor)==e.Target&&game.Session.TryGetHandle(visualEntity,out var now)&&now==visualLifetime;
        if(currentVisual&&e.Kind==PointerInteractionKind.Down)visualResolved=true;
        if(e.Kind==PointerInteractionKind.Drag&&currentVisual)
        {decorPosition+=e.WorldDelta;graph.SetLocalTransform("draggable",Matrix4x4.CreateTranslation(decorPosition));builder.SetTransform(decor,graph.Get("draggable").WorldTransform);}
    }
}
ScreenViewport Viewport()=>new(0,0,window.Width,window.Height);
RenderSceneFrame Build()
{
    builder.SetCamera("main",camera.Apply(authored));string state="{\"tick\":"+game.Session.Tick+"}",hash=GameFormat.Hash(state);
    return builder.BuildFrame(new("picking-starter",hash,state,hash,hash,checked((int)game.Session.Tick),1,1),"main",shadowEnabled:false);
}
Vector2 Pixel(uint id)
{
    var instance=lastFrame.ToForwardFrameInput().Scene.Instances.Single(i=>i.ObjectId==id);
    ScreenRay.Project(lastFrame.Camera,instance.World.Translation,Viewport(),out var pixel);
    return new((int)MathF.Round(pixel.X),(int)MathF.Round(pixel.Y));
}
void Send(uint message,nuint key,Vector2 point)=>PointerNative.Send(window.Handle,message,key,(nint)(((int)point.Y<<16)|((int)point.X&0xffff)));
internal static partial class PointerNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint hwnd);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint hwnd,uint message,nuint key,nint parameter);
    [LibraryImport("user32.dll",EntryPoint="SetWindowPos")]internal static partial int Size(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
}
