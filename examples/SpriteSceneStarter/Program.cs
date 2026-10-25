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
Texture2DAsset Text(string s,int width,int height)=>textCache.GetOrCook(s,new(FontSize:24,Width:width,Height:height)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(24,24,550,220),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(14,10,522,200),Text("WASD・右drag: Pan / wheel: Zoom\nQE: Camera回転 / Shift: 加速\nX・Y: Flip / O: 重なり順 / B: Frame\n左click: alphaで選択\nF5: 保存 / F9: 読込 / F10: 終了",522,200),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(550,130),new(-24,-24)),new(.015f,.035f,.025f,.95f));
var status=doc.AddImage("status",UiRectTransform.Fixed(14,10,522,110),Text("準備中",522,110),hud);
var bindings=Camera2DController.DefaultBindings.Concat(new[]{new InputActionBinding("flip.x",InputSource.Keyboard,"x"),new InputActionBinding("flip.y",InputSource.Keyboard,"y"),new InputActionBinding("order",InputSource.Keyboard,"o"),new InputActionBinding("frame",InputSource.Keyboard,"b"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Sprite / Atlas / 2D Camera | X Y Flip O sort B frame | F10 close"));
var world=new SpriteLabWorld();var camera=new Camera2DController(new(Vector2.Zero,10));var tweenSettings=new TweenSettings{Duration=2,Iterations=0,Loop=TweenLoopMode.PingPong,Ease=TweenEase.InOutSine};var tween=new TweenPlayer(tweenSettings);
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
{MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var clock=Stopwatch.StartNew();double previous=clock.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,flips=0,orders=0,frameChanges=0,saves=0,loads=0,failed=0,clicks=0,recycled=0,pixelChecks=0,maxQuads=0,maxTextures=0;ulong maxTextureBytes=0;
string? savedScene=null;byte[]? savedCamera=null,savedTween=null;bool restoredExactly=false;Vector2? mouseAnchor=null;string selected="なし",lastStatus="";var captures=new List<string>();var trace=new List<string>();var cpuPresent=new List<double>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);SpriteNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame==15)Tap(0x4f);if(frame==24)Tap(0x58);if(frame==28)Tap(0x59);if(frame==40)Tap(0x74);
            if(frame==43){Tap(0x42);camera.Reset(new(new(.5f),6,.2f));world.Set("quad",world.Get("quad") with{ColorLinear=new(0,1,1,1)});}
            if(frame==45)Tap(0x78);
            if(frame==47){string before=world.Sprites.ToJson();try{world.Sprites.Restore(before.Replace(world.Atlas.ContentSha256,new string('0',64)),[world.Atlas]);throw new Exception("ACCEPTED_BAD_ATLAS");}catch(GameException e)when(e.Code=="SPRITE_ATLAS_MISSING"){if(world.Sprites.ToJson()!=before)throw new Exception("FAILED_RESTORE_CHANGED_SCENE");failed++;}}
            if(frame==50)camera.Reset(new(new(-.8f,.6f),4));
            if(frame==56){Mouse(0x204,2,700,450);Mouse(0x200,2,715,442);Mouse(0x205,0,715,442);}if(frame==58)Wheel(-120);
            if(frame==60)Key(0x45,true);if(frame==63)Key(0x45,false);if(frame==66)camera.Reset(new(Vector2.Zero,12));
            if(frame==70){var p=camera.Frame.WorldToScreen(new(2,0),Viewport());Mouse(0x201,1,(int)p.X,(int)p.Y);Mouse(0x202,0,(int)p.X,(int)p.Y);}
            if(frame==75){var old=world.Sprites.Resolve("quad");var value=world.Sprites.Get(old).Description;world.Sprites.Remove(old);var next=world.Sprites.Create("quad",value);if(world.Sprites.IsAlive(old)||!world.Sprites.IsAlive(next))throw new Exception("SPRITE_LIFETIME");recycled++;}
        }
        var snapshot=window.PumpEvents();var pointers=window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["flip.x"].Pressed){world.Set("quad",world.Get("quad") with{FlipX=!world.Get("quad").FlipX});flips++;}if(snapshot["flip.y"].Pressed){world.Set("quad",world.Get("quad") with{FlipY=!world.Get("quad").FlipY});flips++;}
        if(snapshot["order"].Pressed){world.SwapOrder();orders++;}if(snapshot["frame"].Pressed){world.SwapFrame();frameChanges++;}
        bool restored=false;
        if(snapshot["load"].Pressed&&savedScene is not null)
        {
            _=SpriteScene.FromJson(savedScene,[world.Atlas]);var candidateCamera=new Camera2DController(Camera2D.FromBytes(savedCamera!));var candidateTween=new TweenPlayer(tweenSettings);candidateTween.Restore(savedTween!);
            world.Sprites.Restore(savedScene,[world.Atlas]);camera.Reset(candidateCamera.Frame);tween.Restore(candidateTween.Save());restored=true;loads++;input.Cancel();
            restoredExactly=world.Sprites.ToJson()==savedScene&&camera.Frame.Save().SequenceEqual(savedCamera!)&&tween.Save().SequenceEqual(savedTween!);if(test&&!restoredExactly)throw new Exception("SPRITE_RESTORE_CHANGED");
        }
        double now=clock.Elapsed.TotalSeconds;float dt=test?.05f:(float)Math.Clamp(now-previous,0,.1);previous=now;
        foreach(var p in pointers)if(p.Kind==PointerEventKind.Move)mouseAnchor=p.Position;
        if(!restored){camera.Update(snapshot,dt,Viewport(),mouseAnchor);if(!test||frame>=36)world.Animate(tween.Advance(dt));}
        if(snapshot["save"].Pressed){savedScene=world.Sprites.ToJson();savedCamera=camera.Frame.Save();savedTween=tween.Save();File.WriteAllText(Path.Combine(output,"saved-scene.json"),savedScene);File.WriteAllBytes(Path.Combine(output,"saved-camera.bin"),savedCamera);File.WriteAllBytes(Path.Combine(output,"saved-tween.bin"),savedTween);saves++;}
        var sprites=world.Sprites.Build(camera.Frame,window.Width,window.Height);
        foreach(var p in pointers)if(p.Kind==PointerEventKind.Down&&p.Button==PointerButton.Primary){var hit=sprites.HitTest(p.Position,true);if(hit is not null&&world.Sprites.IsAlive(hit.Handle)){selected=hit.Id;clicks++;}}
        string text=FormattableString.Invariant($"Sprite {sprites.Draws.Count} / Texture 1\nZoom {camera.Frame.VerticalSize:F2} / 選択 {selected}\nFlip {world.Get("quad").FlipX}/{world.Get("quad").FlipY}");
        if(text!=lastStatus){doc.SetImage(status,Text(text,522,110));lastStatus=text;}
        trace.Add(FormattableString.Invariant($"{frame}:{camera.Frame.Position.X:R},{camera.Frame.Position.Y:R},{camera.Frame.VerticalSize:R},{camera.Frame.RotationRadians:R}:{selected}:{world.Get("quad").Transform.M31:R}:{world.Get("quad").Transform.M11:R}"));
        string? capture=test?frame switch{5=>"blue-front",18=>"red-front",25=>"flip-x",30=>"flip-xy",40=>"saved",45=>"restored",48=>"failed-restore",52=>"near",64=>"travel",68=>"far",72=>"picked",78=>"recycled",_=>null}:null;
        var layer=UiLayer.Compose(sprites.Layer,doc.Layout(window.Width,window.Height).Draw(interaction));long started=Stopwatch.GetTimestamp();
        var presented=presenter.Present(world.Background(camera.Frame,window.Width,window.Height,frame).ToForwardFrameInput()with{Overlay=layer},capture is not null);
        if(frame>10&&capture is null)cpuPresent.Add((Stopwatch.GetTimestamp()-started)*1000d/Stopwatch.Frequency);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        var ui=renderer.UiObservation();maxQuads=Math.Max(maxQuads,ui.Quads);maxTextures=Math.Max(maxTextures,ui.Textures);maxTextureBytes=Math.Max(maxTextureBytes,ui.CachedTextureBytes);
        if(capture is not null)
        {
            byte[] pixels=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),pixels,1920,1080);captures.Add(capture);
            if(frame is 5 or 18){var bg=Pixel(pixels,new(5,2));float alpha=128/255f;var expected=new Vector3(Decode(bg.X),Decode(bg.Y),Decode(bg.Z))*((1-alpha)*(1-alpha));if(frame==5)expected+=new Vector3(alpha*(1-alpha),0,alpha);else expected+=new Vector3(alpha,0,alpha*(1-alpha));CheckPixel(Pixel(pixels,new(2,0)),expected);}
            if(frame is 25 or 30)CheckPixel(Pixel(pixels,new(-1.5f,.5f)),frame==25?Vector3.UnitX:Vector3.UnitZ);
        }
        if(test&&frame>=90){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=90||flips!=2||orders!=1||frameChanges!=1||saves!=1||loads!=1||failed!=1||clicks!=1||selected!="red"||recycled!=1||pixelChecks!=4||!restoredExactly||captures.Count!=12))throw new Exception($"SPRITE_SELF_TEST frames={consumer.PresentCount};flip={flips};order={orders};frame={frameChanges};save/load={saves}/{loads};failed={failed};click={clicks}/{selected};pixels={pixelChecks}");
File.WriteAllText(Path.Combine(output,"atlas.json"),world.Atlas.ToJson());File.WriteAllText(Path.Combine(output,"scene.json"),world.Sprites.ToJson());File.WriteAllBytes(Path.Combine(output,"camera.bin"),camera.Frame.Save());File.WriteAllBytes(Path.Combine(output,"tween.bin"),tween.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
cpuPresent.Sort();double? median=cpuPresent.Count>0?cpuPresent[cpuPresent.Count/2]:null;
using(var stream=File.Create(Path.Combine(output,"sprite.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("flips",flips);w.WriteNumber("orders",orders);w.WriteNumber("frameChanges",frameChanges);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedRestores",failed);w.WriteNumber("clicks",clicks);w.WriteString("selected",selected);w.WriteNumber("recycled",recycled);w.WriteNumber("pixelChecks",pixelChecks);w.WriteBoolean("restoredExactly",restoredExactly);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("maximumOverlayQuads",maxQuads);w.WriteNumber("maximumOverlayTextures",maxTextures);w.WriteNumber("maximumOverlayTextureBytes",maxTextureBytes);if(median is not null)w.WriteNumber("cpuPresentMedianMs",median.Value);w.WriteNull("spriteGpuMilliseconds");w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Sprite window: {consumer.PresentCount} Present; pixel checks={pixelChecks}; picked={selected}; restore={restoredExactly}; resources {resources.Created}/{resources.Destroyed}.");
ScreenViewport Viewport()=>new(0,0,Math.Max(1,window.Width),Math.Max(1,window.Height));
Vector3 Pixel(byte[] pixels,Vector2 worldPoint){var p=camera.Frame.WorldToScreen(worldPoint,Viewport());int x=(int)MathF.Floor(p.X*1920/window.Width),y=(int)MathF.Floor(p.Y*1080/window.Height);if(x<0||x>=1920||y<0||y>=1080)throw new Exception("PIXEL_PROBE_OUTSIDE");int at=(y*1920+x)*4;return new Vector3(pixels[at],pixels[at+1],pixels[at+2])/255;}
void CheckPixel(Vector3 actual,Vector3 expected){var decoded=new Vector3(Decode(actual.X),Decode(actual.Y),Decode(actual.Z));if(Vector3.Distance(decoded,expected)>.025f)throw new Exception($"SPRITE_GPU_PIXEL: {decoded} expected {expected}");pixelChecks++;}
float Decode(float value)=>value<=.04045f?value/12.92f:MathF.Pow((value+.055f)/1.055f,2.4f);
void Key(uint code,bool down)=>SpriteNative.Send(window.Handle,down?0x100u:0x101u,code,0);
void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>SpriteNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Wheel(int delta)=>SpriteNative.Send(window.Handle,0x20a,unchecked((nuint)((uint)delta<<16)),0);
internal static partial class SpriteNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
