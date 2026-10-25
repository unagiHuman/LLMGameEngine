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
var nativeBefore=WindowsTextRasterizer.NativeObservation();var cache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string value,int w,int h)=>cache.GetOrCook(value,new(FontSize:20,Width:w,Height:h)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(16,16,1000,112),new(.01f,.025f,.04f,.96f));
doc.AddImage("controls",UiRectTransform.Fixed(10,6,980,100),Text("← →: 移動 / Space: Jump / P: 停止 / WASD・右drag・wheel・QE: Camera\n左click: 配置 / X: 消去切替 / 1〜4: 素材 / R: 90° / F: 反転 / L: Layer / V: 装飾表示\nG: 壁を追加・削除 / B: 衝突再生成・プレイヤー初期化 / F5: 保存 / F9: 読込 / F10: 終了",980,100),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(510,166),new(-16,-16)),new(.01f,.025f,.04f,.96f));var status=doc.AddImage("status",UiRectTransform.Fixed(10,6,490,154),Text("準備中",490,154),hud);
var bindings=Camera2DController.DefaultBindings.Concat(new[]{new InputActionBinding("left",InputSource.Keyboard,"left"),new InputActionBinding("right",InputSource.Keyboard,"right"),new InputActionBinding("jump",InputSource.Keyboard,"space"),new InputActionBinding("pause",InputSource.Keyboard,"p"),new InputActionBinding("erase",InputSource.Keyboard,"x"),new InputActionBinding("rotate",InputSource.Keyboard,"r"),new InputActionBinding("flip",InputSource.Keyboard,"f"),new InputActionBinding("layer",InputSource.Keyboard,"l"),new InputActionBinding("visible",InputSource.Keyboard,"v"),new InputActionBinding("geometry",InputSource.Keyboard,"g"),new InputActionBinding("bake",InputSource.Keyboard,"b"),new InputActionBinding("brush1",InputSource.Keyboard,"1"),new InputActionBinding("brush2",InputSource.Keyboard,"2"),new InputActionBinding("brush3",InputSource.Keyboard,"3"),new InputActionBinding("brush4",InputSource.Keyboard,"4"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Tilemap | Left click paint Arrows move Space jump | F10 close"));
var world=new TilemapLabWorld();var camera=new Camera2DController(new(new(0,1.25f),8),new(MinimumSize:2,MaximumSize:14));
string Shader(string name)=>Path.Combine(shaders,name);
var shaderset=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(shaderset,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds,accumulator=0;
int frame=0,pauses=0,paints=0,erases=0,visibility=0,rebakes=0,staleFrames=0,saves=0,loads=0,failed=0,failedBakes=0,enters=0,stays=0,exits=0,jumps=0,landings=0,wallHits=0,pixelChecks=0,posePixelChecks=0,maxVisible=0;
long sizeRevision=window.SizeRevision;bool paused=false,erase=false,flip=false,restoredExactly=false,wasGrounded=true;int turns=0,brush=0,activeLayer=0;string[] brushes=["arrow","grass","brick","sensor"],layerNames=["decor","ground","sensor"];
string? savedMap=null;byte[]? savedPhysics=null,savedCamera=null;Vector2? anchor=null;string lastStatus="";var trace=new List<string>();var captures=new List<string>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);TileNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame is 1 or 65)Key(0x27,true);if(frame==5)Tap(0x20);if(frame is 20 or 24)Tap(0x50);
            if(frame==36)Tap(0x32);if(frame==40)Click(-4.5f,2.5f);if(frame==44){Tap(0x52);Tap(0x46);}if(frame==45)Click(-5.5f,2.5f);
            if(frame==48){Tap(0x58);Click(-3.5f,2.5f);}if(frame==60)Tap(0x74);if(frame==62){Tap(0x58);Tap(0x31);Click(.5f,3.5f);}if(frame==64)Tap(0x78);
            if(frame==68){var old=world.Map.ToJson();try{world.Map.Restore(old.Replace("\"schema\":1","\"schema\":1,\"schema\":1"),[world.Atlas]);throw new Exception("MALFORMED_ACCEPTED");}catch(GameException e)when(e.Code=="TILEMAP_JSON_FORMAT"){if(old!=world.Map.ToJson())throw new Exception("FAILED_MAP_CHANGED");failed++;}}
            if(frame==69)
            {
                string old=world.Map.ToJson();byte[] bytes=world.Physics.Save();var changed=TilemapMap.FromJson(old,[world.Atlas]);changed.SetCell(new("ground",5,0),"brick");
                try{world.Restore(changed.ToJson(),bytes);throw new Exception("MISMATCH_ACCEPTED");}catch(GameException e)when(e.Code=="TILEMAP_CHECKPOINT_PHYSICS"){if(world.Map.ToJson()!=old||!world.Physics.Save().SequenceEqual(bytes))throw new Exception("MISMATCH_CHANGED_OWNER");failed++;}
            }
            if(frame==70)
            {
                string old=world.Map.ToJson();byte[] bytes=world.Physics.Save();var handle=world.Physics.Character;world.Map.SetCell(new("ground",-4,0),"brick");
                try{world.Rebake();throw new Exception("OCCUPIED_SPAWN_ACCEPTED");}catch(RigidBodyException){if(!world.Physics.IsAlive(handle)||!world.Physics.Save().SequenceEqual(bytes))throw new Exception("FAILED_BAKE_CHANGED_OWNER");failedBakes++;}
                world.Map.Restore(old,[world.Atlas]);
            }
            if(frame is 80 or 84)Tap(0x56);if(frame==202)camera.Reset(new(world.Physics.Get(world.Physics.Character).Position.ToVector2(),4));if(frame==210)camera.Reset(new(new(0,1.25f),12));if(frame==214)Key(0x27,false);
            if(frame==216)Tap(0x47);if(frame==218)Tap(0x42);
            if(frame==226){Mouse(0x204,2,700,450);Mouse(0x200,2,730,438);Mouse(0x205,0,730,438);}if(frame==228)Wheel(-120);if(frame==230)Key(0x45,true);if(frame==234)Key(0x45,false);if(frame==250)camera.Reset(new(new(52,10),14));
        }
        var snapshot=window.PumpEvents();var pointers=window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["pause"].Pressed){paused=!paused;pauses++;accumulator=0;}
        if(snapshot["erase"].Pressed)erase=!erase;if(snapshot["rotate"].Pressed)turns=(turns+1)%4;if(snapshot["flip"].Pressed)flip=!flip;if(snapshot["layer"].Pressed)activeLayer=(activeLayer+1)%3;
        for(int i=0;i<4;i++)if(snapshot["brush"+(i+1)].Pressed)brush=i;
        if(snapshot["visible"].Pressed){var decorLayer=world.Map.Layers.Single(l=>l.Id=="decor");world.Map.SetLayer(decorLayer with{Visible=!decorLayer.Visible});visibility++;}
        if(snapshot["geometry"].Pressed){var cell=new TilemapCellKey("ground",5,0);world.Map.SetCell(cell,world.Map.TryGetCell(cell,out _)?null:"brick");}
        if(snapshot["bake"].Pressed)
        {
            try{world.Rebake();wasGrounded=world.Physics.State.Grounded;accumulator=0;rebakes++;}
            catch(Exception e)when(e is GameException or RigidBodyException){Console.WriteLine("再生成できません。開始位置・配置・Collider予算を確認してください。 "+e.Message);}
        }
        bool restored=false;
        if(snapshot["load"].Pressed&&savedMap is not null)
        {
            var stagedCamera=Camera2D.FromBytes(savedCamera!);var old=world.Map.Resolve(new("ground",0,-1));world.Restore(savedMap,savedPhysics!);camera.Reset(stagedCamera);input.Cancel();accumulator=0;wasGrounded=world.Physics.State.Grounded;loads++;restored=true;
            restoredExactly=!world.Map.IsAlive(old)&&world.Map.ToJson()==savedMap&&world.Physics.Save().SequenceEqual(savedPhysics!)&&camera.Frame.Save().SequenceEqual(savedCamera!);if(test&&!restoredExactly)throw new Exception("RESTORE_CHANGED");
        }
        double now=timer.Elapsed.TotalSeconds;float dt=test?1f/64:(float)Math.Clamp(now-previous,0,.1);previous=now;foreach(var p in pointers)if(p.Kind==PointerEventKind.Move)anchor=p.Position;
        camera.Update(snapshot,dt,Viewport(),anchor);
        foreach(var p in pointers)if(p.Kind==PointerEventKind.Down&&p.Button==PointerButton.Primary)
        {
            var layout=doc.Layout(window.Width,window.Height);if(layout.HitTest(p.Position) is not null)continue;
            var cell=world.Map.ScreenToCell(layerNames[activeLayer],camera.Frame,p.Position,Viewport());if(world.Map.SetCell(cell,erase?null:brushes[brush],new(turns,flip))){if(erase)erases++;else paints++;}
        }
        bool current=world.Bake.IsCurrent(world.Map);if(!current){accumulator=0;staleFrames++;}
        if(!restored&&!paused&&current)
        {
            accumulator+=dt;bool jump=snapshot["jump"].Pressed;long move=(snapshot["right"].Active?TilemapSamples.S/32:0)-(snapshot["left"].Active?TilemapSamples.S/32:0);
            while(accumulator>=1d/64){Observe(world.Advance(move,jump));jump=false;accumulator-=1d/64;}
        }
        if(snapshot["save"].Pressed&&current){savedMap=world.Map.ToJson();savedPhysics=world.Physics.Save();savedCamera=camera.Frame.Save();File.WriteAllText(Path.Combine(output,"saved-map.json"),savedMap);File.WriteAllBytes(Path.Combine(output,"saved-physics.bin"),savedPhysics);File.WriteAllBytes(Path.Combine(output,"saved-camera.bin"),savedCamera);saves++;}
        var tiles=world.Map.Build(camera.Frame,window.Width,window.Height,480);maxVisible=Math.Max(maxVisible,tiles.Draws.Count);
        string text=$"{world.Map.Count} cells / visible {tiles.Draws.Count} / {world.Bake.Colliders.Count} colliders\n{layerNames[activeLayer]} : {brushes[brush]} / 消去 {erase} / 回転 {turns*90}°\nTrigger {enters}/{stays}/{exits} / tick {world.Physics.Tick}\n"+(current?(paused?"停止中":"衝突データは現在の配置と一致"):"配置変更：Bで衝突を再生成してください");
        if(text!=lastStatus){doc.SetImage(status,Text(text,490,154));lastStatus=text;}
        var pose=world.Physics.Get(world.Physics.Character).Position;trace.Add($"{frame}:{world.Physics.Tick}:{pose.XRaw}:{pose.YRaw}:{world.Map.ContentSha256}:{current}:{enters}:{stays}:{exits}");
        string? capture=test?frame switch{4=>"baseline",10=>"jump",40=>"paint",45=>"rotate",60=>"saved",64=>"restored",200=>"wall",204=>"near",212=>"far",220=>"rebaked",230=>"travel",256=>"remote",_=>null}:null;
        var layer=UiLayer.Compose(tiles.Layer,world.Hero.Build(camera.Frame,window.Width,window.Height).Layer,doc.Layout(window.Width,window.Height).Draw(interaction));
        var presented=presenter.Present(world.Background(camera.Frame,window.Width,window.Height,frame).ToForwardFrameInput()with{Overlay=layer},capture is not null);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){var pixels=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),pixels,1920,1080);captures.Add(capture);if(frame==4)foreach(int x in new[]{-6,-1,-4,-3})CheckMarker(pixels,tiles,x);if(frame is 200 or 204)CheckPose(pixels,pose.ToVector2());}
        if(test&&frame>=270){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=270||pauses!=2||paints!=3||erases!=1||visibility!=2||rebakes!=1||staleFrames!=2||saves!=1||loads!=1||failed!=2||failedBakes!=1||!restoredExactly||enters!=1||stays<1||exits!=1||jumps!=1||landings<1||wallHits<1||pixelChecks!=4||posePixelChecks!=2||maxVisible<300||captures.Count!=12))throw new Exception($"TILEMAP_SELF_TEST frames={consumer.PresentCount} pauses={pauses} paint/erase={paints}/{erases} visible={visibility} bake={rebakes} stale={staleFrames} save/load={saves}/{loads} failed={failed}/{failedBakes} exact={restoredExactly} trigger={enters}/{stays}/{exits} jump/land={jumps}/{landings} wall={wallHits} pixels={pixelChecks}/{posePixelChecks} max={maxVisible}");
File.WriteAllText(Path.Combine(output,"map.json"),world.Map.ToJson());File.WriteAllText(Path.Combine(output,"atlas.json"),world.Atlas.ToJson());File.WriteAllBytes(Path.Combine(output,"physics.bin"),world.Physics.Save());File.WriteAllBytes(Path.Combine(output,"camera.bin"),camera.Frame.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
using(var stream=File.Create(Path.Combine(output,"tilemap.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("pauses",pauses);w.WriteNumber("paints",paints);w.WriteNumber("erases",erases);w.WriteNumber("visibility",visibility);w.WriteNumber("rebakes",rebakes);w.WriteNumber("staleFrames",staleFrames);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedLoads",failed);w.WriteNumber("failedBakes",failedBakes);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("enters",enters);w.WriteNumber("stays",stays);w.WriteNumber("exits",exits);w.WriteNumber("jumps",jumps);w.WriteNumber("landings",landings);w.WriteNumber("wallHits",wallHits);w.WriteNumber("pixelChecks",pixelChecks);w.WriteNumber("posePixelChecks",posePixelChecks);w.WriteNumber("maxVisible",maxVisible);w.WriteNumber("sourceCells",world.Map.Count);w.WriteNumber("colliders",world.Bake.Colliders.Count);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Tilemap window: {consumer.PresentCount} Present; paint/erase {paints}/{erases}; trigger {enters}/{stays}/{exits}; wall {wallHits}; visible {maxVisible}; resources {resources.Created}/{resources.Destroyed}.");
void Observe(Physics2DStep step)
{
    foreach(var e in step.Triggers){if(e.Kind==TriggerEventKind.Enter)enters++;if(e.Kind==TriggerEventKind.Stay)stays++;if(e.Kind==TriggerEventKind.Exit)exits++;}
    _=GameplayEventAdapters.Physics2D(world.Physics,step);if(wasGrounded&&!step.Character.Grounded&&step.Character.VerticalSpeedRaw>0)jumps++;if(!wasGrounded&&step.Character.Grounded)landings++;wasGrounded=step.Character.Grounded;
    if(step.Hits.Any(h=>world.Bake.TryGetRegion(h.Target.Entity,out var region)&&region.X==2))wallHits++;
}
ScreenViewport Viewport()=>new(0,0,Math.Max(1,window.Width),Math.Max(1,window.Height));
void CheckMarker(byte[] pixels,TilemapFrame rendered,int x)
{
    var d=rendered.Draws.Single(d=>d.Cell.Handle.Cell==new TilemapCellKey("decor",x,2));var p=new Vector2(.0625f);var t=d.Cell.Transform;if(t.FlipX)p.X=1-p.X;if(t.FlipY)p.Y=1-p.Y;p=t.QuarterTurns switch{1=>new(p.Y,1-p.X),2=>Vector2.One-p,3=>new(1-p.Y,p.X),_=>p};
    p=camera.Frame.WorldToScreen(new(x+p.X,3-p.Y),Viewport());var hit=rendered.HitTest(p,true);if(hit?.Cell!=d.Cell.Handle)throw new Exception("TILEMAP_GPU_HIT_MAPPING");var color=Pixel(pixels,p);if(color.X<252||color.Y>3||color.Z>3)throw new Exception($"TILEMAP_GPU_UV {x} {color}");pixelChecks++;
}
void CheckPose(byte[] pixels,Vector2 position){var c=Pixel(pixels,camera.Frame.WorldToScreen(position,Viewport()));if(c.X>3||c.Y<252||c.Z<252)throw new Exception("TILEMAP_GPU_PHYSICS_POSE");posePixelChecks++;}
Vector3 Pixel(byte[] pixels,Vector2 p){int x=(int)MathF.Floor(p.X*1920/window.Width),y=(int)MathF.Floor(p.Y*1080/window.Height);if(x<0||x>=1920||y<0||y>=1080)throw new Exception("PROBE_OUTSIDE");int at=(y*1920+x)*4;return new(pixels[at],pixels[at+1],pixels[at+2]);}
void Key(uint code,bool down)=>TileNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Click(float x,float y){var p=camera.Frame.WorldToScreen(new(x,y),Viewport());Mouse(0x201,1,(int)p.X,(int)p.Y);Mouse(0x202,0,(int)p.X,(int)p.Y);}
void Mouse(uint message,nuint button,int x,int y)=>TileNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Wheel(int delta)=>TileNative.Send(window.Handle,0x20a,unchecked((nuint)((uint)delta<<16)),0);
internal static partial class TileNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
