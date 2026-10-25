using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if(args.Length is <2 or >3||args.Length==3&&args[2]!="--self-test")throw new ArgumentException("shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3;GameFormat.NewDirectory(output);
var nativeBefore=WindowsTextRasterizer.NativeObservation();var textCache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string value,int w,int h)=>textCache.GetOrCook(value,new(FontSize:22,Width:w,Height:h)).Texture;
var doc=new UiDocument();var panel=doc.AddPanel("controls",UiRectTransform.Fixed(16,16,1000,88),new(.015f,.025f,.04f,.94f));
doc.AddImage("help",UiRectTransform.Fixed(12,8,976,72),Text("← → : 移動 / Space: ジャンプ / P: 停止・再開 / F5: 保存 / F9: 読込 / F10: 終了\nWASD・右drag・wheel・QE: Camera / 青: 移動床 / 黄・緑: Trigger / 赤: 壁",976,72),panel);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(470,112),new(-16,-16)),new(.015f,.025f,.04f,.94f));var status=doc.AddImage("status",UiRectTransform.Fixed(12,8,446,96),Text("準備中",446,96),hud);
var bindings=Camera2DController.DefaultBindings.Concat(new[]{new InputActionBinding("hero.left",InputSource.Keyboard,"left"),new InputActionBinding("hero.right",InputSource.Keyboard,"right"),new InputActionBinding("jump",InputSource.Keyboard,"space"),new InputActionBinding("pause",InputSource.Keyboard,"p"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Physics2D | Arrows move Space jump P pause F5 save F9 load | F10 close"));
var world=new Physics2DLabWorld();var camera=new Camera2DController(new(new(0,1.25f),7));
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
{MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds,accumulator=0;long sizeRevision=window.SizeRevision;int frame=0,pauses=0,saves=0,loads=0,failed=0,enters=0,stays=0,exits=0,jumps=0,landings=0,carries=0,wallHits=0,pixelChecks=0,eventFacts=0;
bool paused=false,restoredExactly=false,wasGrounded=world.Physics.State.Grounded;byte[]? savedPhysics=null,savedCamera=null;string? savedSprites=null;Vector2? anchor=null;string lastStatus="";var trace=new List<string>();var captures=new List<string>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);Physics2DNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame is 1 or 65)Key(0x27,true);if(frame==5)Tap(0x20);if(frame is 20 or 24)Tap(0x50);if(frame==60)Tap(0x74);if(frame==64)Tap(0x78);
            if(frame==66){var bytes=world.Physics.Save();var bad=(byte[])bytes.Clone();bad[^1]^=1;try{world.Physics.Restore(bad);throw new Exception("CORRUPT_ACCEPTED");}catch(GameException e)when(e.Code=="PHYSICS2D_SNAPSHOT"){if(!world.Physics.Save().SequenceEqual(bytes))throw new Exception("FAILED_RESTORE_CHANGED");failed++;}}
            if(frame==136){Key(0x27,false);camera.Reset(new(world.Physics.Get(world.Physics.Character).Position.ToVector2(),3));}
            if(frame==148)camera.Reset(new(new(0,1.25f),7));
            if(frame==156){Mouse(0x204,2,700,450);Mouse(0x200,2,730,438);Mouse(0x205,0,730,438);}if(frame==160)Wheel(120);if(frame==162)Key(0x45,true);if(frame==166)Key(0x45,false);
        }
        var snapshot=window.PumpEvents();var pointers=window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["pause"].Pressed){paused=!paused;pauses++;accumulator=0;}
        bool restored=false;
        if(snapshot["load"].Pressed&&savedPhysics is not null)
        {
            _=Physics2DScene.Load(savedPhysics);_=SpriteScene.FromJson(savedSprites!,[world.Atlas]);var stagedCamera=Camera2D.FromBytes(savedCamera!);var old=world.Physics.Character;
            world.Physics.Restore(savedPhysics);world.Sprites.Restore(savedSprites!,[world.Atlas]);camera.Reset(stagedCamera);accumulator=0;wasGrounded=world.Physics.State.Grounded;input.Cancel();loads++;restored=true;
            restoredExactly=!world.Physics.IsAlive(old)&&world.Physics.Save().SequenceEqual(savedPhysics)&&world.Sprites.ToJson()==savedSprites&&camera.Frame.Save().SequenceEqual(savedCamera!);
            if(test&&!restoredExactly)throw new Exception("RESTORE_CHANGED");
        }
        double now=timer.Elapsed.TotalSeconds;float dt=test?1f/64:(float)Math.Clamp(now-previous,0,.1);previous=now;foreach(var p in pointers)if(p.Kind==PointerEventKind.Move)anchor=p.Position;
        camera.Update(snapshot,dt,Viewport(),anchor);
        if(!restored&&!paused)
        {
            accumulator+=dt;bool jump=snapshot["jump"].Pressed;long horizontal=(snapshot["hero.right"].Active?Physics2DSamples.S/32:0)-(snapshot["hero.left"].Active?Physics2DSamples.S/32:0);
            while(accumulator>=1d/64){world.Advance(horizontal,jump,Observe);jump=false;accumulator-=1d/64;}
        }
        if(snapshot["save"].Pressed){savedPhysics=world.Physics.Save();savedSprites=world.Sprites.ToJson();savedCamera=camera.Frame.Save();File.WriteAllBytes(Path.Combine(output,"saved-physics.bin"),savedPhysics);File.WriteAllText(Path.Combine(output,"saved-sprites.json"),savedSprites);File.WriteAllBytes(Path.Combine(output,"saved-camera.bin"),savedCamera);saves++;}
        var body=world.Physics.Get(world.Physics.Character);var state=world.Physics.State;string text=FormattableString.Invariant($"XY: {body.Position.ToVector2().X:F2}, {body.Position.ToVector2().Y:F2} / tick {world.Physics.Tick}\n接地: {state.Grounded} / 停止: {paused}\nTrigger: 入{enters} 継続{stays} 出{exits}");
        if(text!=lastStatus){doc.SetImage(status,Text(text,446,96));lastStatus=text;}
        foreach(var b in world.Physics.Bodies){var t=world.Sprites.Get(world.Sprites.Resolve("body"+b.Handle.ColliderId)).Description.Transform;if(new Vector2(t.M31,t.M32)!=b.Position.ToVector2())throw new Exception("SPRITE_PHYSICS_POSE");}
        trace.Add($"{frame}:{world.Physics.Tick}:{body.Position.XRaw}:{body.Position.YRaw}:{state.Grounded}:{paused}:{enters}:{stays}:{exits}");
        string? capture=test?frame switch{2=>"carry",10=>"jump",22=>"paused",55=>"trigger",60=>"saved",64=>"restored",128=>"wall",140=>"near",150=>"far",164=>"travel",170=>"travel-end",_=>null}:null;
        var sprites=world.Sprites.Build(camera.Frame,window.Width,window.Height);var layer=UiLayer.Compose(sprites.Layer,doc.Layout(window.Width,window.Height).Draw(interaction));
        var present=presenter.Present(world.Background(camera.Frame,window.Width,window.Height,frame).ToForwardFrameInput()with{Overlay=layer},capture is not null);
        if(present.ImageReadbackBytes!=0||present.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){byte[] pixels=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),pixels,1920,1080);captures.Add(capture);if(frame is 2 or 10 or 55 or 128)CheckPixel(pixels,body.Position.ToVector2());}
        if(test&&frame>=180){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=180||pauses!=2||saves!=1||loads!=1||failed!=1||!restoredExactly||enters<1||stays<1||exits<1||jumps!=1||landings<1||carries<1||wallHits<1||pixelChecks!=4||captures.Count!=11||eventFacts!=enters+stays+exits))throw new Exception($"PHYSICS2D_SELF_TEST frames={consumer.PresentCount} pauses={pauses} save/load={saves}/{loads} failed={failed} exact={restoredExactly} trigger={enters}/{stays}/{exits} jumps={jumps} landings={landings} carry={carries} wall={wallHits} pixels={pixelChecks} events={eventFacts}");
File.WriteAllBytes(Path.Combine(output,"physics.bin"),world.Physics.Save());File.WriteAllText(Path.Combine(output,"sprites.json"),world.Sprites.ToJson());File.WriteAllText(Path.Combine(output,"atlas.json"),world.Atlas.ToJson());File.WriteAllBytes(Path.Combine(output,"camera.bin"),camera.Frame.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
using(var stream=File.Create(Path.Combine(output,"physics2d.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("pauses",pauses);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedLoads",failed);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("enters",enters);w.WriteNumber("stays",stays);w.WriteNumber("exits",exits);w.WriteNumber("jumps",jumps);w.WriteNumber("landings",landings);w.WriteNumber("carries",carries);w.WriteNumber("wallHits",wallHits);w.WriteNumber("pixelChecks",pixelChecks);w.WriteNumber("eventFacts",eventFacts);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Physics2D window: {consumer.PresentCount} Present; trigger {enters}/{stays}/{exits}; jump {jumps}; wall {wallHits}; resources {resources.Created}/{resources.Destroyed}.");
void Observe(Physics2DStep step)
{
    foreach(var e in step.Triggers){if(e.Kind==TriggerEventKind.Enter)enters++;if(e.Kind==TriggerEventKind.Stay)stays++;if(e.Kind==TriggerEventKind.Exit)exits++;}
    eventFacts+=GameplayEventAdapters.Physics2D(world.Physics,step).Length;
    if(wasGrounded&&!step.Character.Grounded&&step.Character.VerticalSpeedRaw>0)jumps++;if(!wasGrounded&&step.Character.Grounded)landings++;wasGrounded=step.Character.Grounded;
    if(step.Character.Carry!=default)carries++;if(step.Hits.Any(h=>h.Target.Entity==Physics2DSamples.Id(5)))wallHits++;
}
ScreenViewport Viewport()=>new(0,0,Math.Max(1,window.Width),Math.Max(1,window.Height));
void CheckPixel(byte[] pixels,Vector2 body)
{
    var p=camera.Frame.WorldToScreen(body,Viewport());int x=(int)MathF.Floor(p.X*1920/window.Width),y=(int)MathF.Floor(p.Y*1080/window.Height);if(x<0||x>=1920||y<0||y>=1080)throw new Exception("HERO_OUTSIDE");int at=(y*1920+x)*4;
    if(pixels[at]>3||pixels[at+1]<252||pixels[at+2]<252)throw new Exception($"PHYSICS2D_GPU_POSE {pixels[at]},{pixels[at+1]},{pixels[at+2]}");pixelChecks++;
}
void Key(uint code,bool down)=>Physics2DNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>Physics2DNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Wheel(int delta)=>Physics2DNative.Send(window.Handle,0x20a,unchecked((nuint)((uint)delta<<16)),0);
internal static partial class Physics2DNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
