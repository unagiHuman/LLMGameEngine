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
Texture2DAsset Text(string value,int w,int h)=>textCache.GetOrCook(value,new(FontSize:24,Width:w,Height:h)).Texture;
var doc=new UiDocument();var help=doc.AddPanel("help",UiRectTransform.Fixed(24,24,550,220),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(14,10,522,200),Text("Space: 再生・停止 / R: 再開 / C: 取消\n1・2・3: 速度 0.5 / 1 / 2\nJ: Seek / X: Flip / 左click: 選択\nWASD・右drag・wheel・QE: Camera\nF5: 保存 / F9: 読込 / F10: 終了",522,200),help);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.One,Vector2.One,new(550,160),new(-24,-24)),new(.015f,.035f,.025f,.95f));
var status=doc.AddImage("status",UiRectTransform.Fixed(14,10,522,140),Text("準備中",522,140),hud);
var bindings=Camera2DController.DefaultBindings.Concat(new[]{new InputActionBinding("toggle",InputSource.Keyboard,"space"),new InputActionBinding("restart",InputSource.Keyboard,"r"),new InputActionBinding("cancel",InputSource.Keyboard,"c"),new InputActionBinding("slow",InputSource.Keyboard,"1"),new InputActionBinding("normal",InputSource.Keyboard,"2"),new InputActionBinding("fast",InputSource.Keyboard,"3"),new InputActionBinding("seek",InputSource.Keyboard,"j"),new InputActionBinding("flip",InputSource.Keyboard,"x"),new InputActionBinding("save",InputSource.Keyboard,"key-74"),new InputActionBinding("load",InputSource.Keyboard,"key-78"),new InputActionBinding("app.exit",InputSource.Keyboard,"key-79")});
var input=new InputActionMap(bindings);using var window=new GameWindow(input,new("Flipbook | Space pause/play R restart C cancel 1/2/3 speed J seek | F10 close"));
var world=new FlipbookLabWorld();var mainSettings=new SpriteFlipbookSettings();var pingSettings=new SpriteFlipbookSettings{Speed=1.5,Loop=TweenLoopMode.PingPong};var reverseSettings=new SpriteFlipbookSettings{Speed=.5,Iterations=3,Reverse=true};
var main=new SpriteFlipbookPlayer(world.Variable,mainSettings);var ping=new SpriteFlipbookPlayer(world.Variable,pingSettings);var reverse=new SpriteFlipbookPlayer(world.Uniform,reverseSettings);var camera=new Camera2DController(new(Vector2.Zero,10));
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
{MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,pauses=0,plays=0,speedChanges=0,seeks=0,cancels=0,flips=0,saves=0,loads=0,failed=0,clicks=0,pixelChecks=0,changed=0,reverseCompleted=0;
string? savedScene=null;byte[]? savedMain=null,savedPing=null,savedReverse=null,savedCamera=null;bool restoredExactly=false;Vector2? anchor=null;string selected="なし",lastStatus="";
var seen=new HashSet<int>();var captures=new List<string>();var trace=new List<string>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);FlipNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame is 14 or 20 or 58)Tap(0x20);if(frame==24)Tap(0x33);if(frame==30)Tap(0x31);if(frame==34)Tap(0x32);if(frame==36)Tap(0x4a);if(frame==40)Tap(0x74);
            if(frame==42){main.Seek(0);main.SetSpeed(2);Tap(0x58);camera.Reset(new(new(.5f),6,.2f));}if(frame==44)Tap(0x78);
            if(frame==46){byte[] before=main.Save();string sceneBefore=world.Sprites.ToJson();byte[] bad=before.ToArray();bad[8]^=1;SHA256.HashData(bad.AsSpan(0,168)).CopyTo(bad.AsSpan(168));try{main.Restore(bad);throw new Exception("ACCEPTED_BAD_CLIP");}catch(GameException e)when(e.Code=="FLIPBOOK_SNAPSHOT_CLIP"){if(!main.Save().SequenceEqual(before)||world.Sprites.ToJson()!=sceneBefore)throw new Exception("FAILED_LOAD_CHANGED_STATE");failed++;}}
            if(frame==52)Tap(0x43);if(frame==60)Tap(0x58);if(frame==66)camera.Reset(new(new(-1.3f,.7f),4));
            if(frame==70){Mouse(0x204,2,700,450);Mouse(0x200,2,715,442);Mouse(0x205,0,715,442);}if(frame==72)Wheel(-120);if(frame==73)Key(0x45,true);if(frame==75)Key(0x45,false);if(frame==78)camera.Reset(new(Vector2.Zero,12));
            if(frame==82){var p=camera.Frame.WorldToScreen(new(-2,0),Viewport());Mouse(0x201,1,(int)p.X,(int)p.Y);Mouse(0x202,0,(int)p.X,(int)p.Y);}
        }
        var snapshot=window.PumpEvents();var pointers=window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        if(snapshot["toggle"].Pressed){if(main.Frame.Clock.State==TweenPlaybackState.Playing){main.Pause();pauses++;}else{main.Play();plays++;}}
        if(snapshot["restart"].Pressed)main.Restart();if(snapshot["cancel"].Pressed){main.Cancel();cancels++;}
        if(snapshot["slow"].Pressed){main.SetSpeed(.5);speedChanges++;}if(snapshot["normal"].Pressed){main.SetSpeed(1);speedChanges++;}if(snapshot["fast"].Pressed){main.SetSpeed(2);speedChanges++;}
        bool scrubbed=snapshot["seek"].Pressed;if(scrubbed){main.Seek(.4375);seeks++;}if(snapshot["flip"].Pressed){world.Flip();flips++;}
        bool restored=false;
        if(snapshot["load"].Pressed&&savedScene is not null)
        {
            _=SpriteScene.FromJson(savedScene,[world.Atlas]);var stagedCamera=new Camera2DController(Camera2D.FromBytes(savedCamera!));
            var stagedMain=new SpriteFlipbookPlayer(world.Variable,mainSettings);var stagedPing=new SpriteFlipbookPlayer(world.Variable,pingSettings);var stagedReverse=new SpriteFlipbookPlayer(world.Uniform,reverseSettings);
            stagedMain.Restore(savedMain!);stagedPing.Restore(savedPing!);stagedReverse.Restore(savedReverse!);
            world.Sprites.Restore(savedScene,[world.Atlas]);main.Restore(stagedMain.Save());ping.Restore(stagedPing.Save());reverse.Restore(stagedReverse.Save());camera.Reset(stagedCamera.Frame);restored=true;loads++;input.Cancel();
            restoredExactly=world.Sprites.ToJson()==savedScene&&main.Save().SequenceEqual(savedMain!)&&ping.Save().SequenceEqual(savedPing!)&&reverse.Save().SequenceEqual(savedReverse!)&&camera.Frame.Save().SequenceEqual(savedCamera!);if(test&&!restoredExactly)throw new Exception("FLIPBOOK_RESTORE_CHANGED");
        }
        double now=timer.Elapsed.TotalSeconds;float dt=test?.0625f:(float)Math.Clamp(now-previous,0,.1);previous=now;foreach(var p in pointers)if(p.Kind==PointerEventKind.Move)anchor=p.Position;
        if(!restored){camera.Update(snapshot,dt,Viewport(),anchor);if(!scrubbed)main.Advance(dt);ping.Advance(dt);reverse.Advance(dt);if(main.Frame.FrameChanged)changed++;if(reverse.Frame.Clock.JustCompleted)reverseCompleted++;world.Apply(main,ping,reverse);}
        seen.Add(main.Frame.FrameIndex);
        if(snapshot["save"].Pressed){savedScene=world.Sprites.ToJson();savedMain=main.Save();savedPing=ping.Save();savedReverse=reverse.Save();savedCamera=camera.Frame.Save();File.WriteAllText(Path.Combine(output,"saved-scene.json"),savedScene);File.WriteAllBytes(Path.Combine(output,"saved-main.bin"),savedMain);File.WriteAllBytes(Path.Combine(output,"saved-ping.bin"),savedPing);File.WriteAllBytes(Path.Combine(output,"saved-reverse.bin"),savedReverse);File.WriteAllBytes(Path.Combine(output,"saved-camera.bin"),savedCamera);saves++;}
        var sprites=world.Sprites.Build(camera.Frame,window.Width,window.Height);foreach(var p in pointers)if(p.Kind==PointerEventKind.Down&&p.Button==PointerButton.Primary){var hit=sprites.HitTest(p.Position,true);if(hit is not null&&world.Sprites.IsAlive(hit.Handle)){selected=hit.Id;clicks++;}}
        string text=FormattableString.Invariant($"walk: {main.Frame.FrameIndex} / {main.Frame.Speed:F1} / {main.Frame.Clock.State}\nping: {ping.Frame.FrameIndex} / reverse {ping.Frame.Clock.Reversed}\n有限逆再生: {reverse.Frame.FrameIndex} / {reverse.Frame.Clock.State}\n選択: {selected}");
        if(text!=lastStatus){doc.SetImage(status,Text(text,522,140));lastStatus=text;}
        trace.Add(FormattableString.Invariant($"{frame}:{main.Frame.FrameIndex}:{main.Frame.Clock.ElapsedSeconds:R}:{main.Frame.Speed:R}:{main.Frame.Clock.State}:{ping.Frame.FrameIndex}:{reverse.Frame.FrameIndex}:{selected}"));
        string? capture=test?frame switch{4=>"frame-1",10=>"frame-3",18=>"paused",36=>"seek",40=>"saved",44=>"restored",54=>"cancelled",61=>"flipped",68=>"near",76=>"travel",80=>"far",84=>"picked",_=>null}:null;
        var layer=UiLayer.Compose(sprites.Layer,doc.Layout(window.Width,window.Height).Draw(interaction));var presented=presenter.Present(world.Background(camera.Frame,window.Width,window.Height,frame).ToForwardFrameInput()with{Overlay=layer},capture is not null);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if(capture is not null){byte[] pixels=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),pixels,1920,1080);captures.Add(capture);if(frame is 4 or 10 or 36 or 61)CheckMarker(pixels);}
        if(test&&frame>=100){Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(consumer.PresentCount!=100||pauses!=1||plays!=2||speedChanges!=3||seeks!=1||cancels!=1||flips!=2||saves!=1||loads!=1||failed!=1||!restoredExactly||seen.Count!=4||changed<10||reverseCompleted!=1||clicks!=1||selected!="walk"||pixelChecks!=4||captures.Count!=12))throw new Exception($"FLIPBOOK_SELF_TEST frames={consumer.PresentCount};pause/play={pauses}/{plays};speed={speedChanges};seek={seeks};cancel={cancels};flip={flips};save/load={saves}/{loads};failed={failed};coverage={seen.Count};changes={changed};complete={reverseCompleted};click={clicks}/{selected};pixels={pixelChecks}");
File.WriteAllText(Path.Combine(output,"atlas.json"),world.Atlas.ToJson());File.WriteAllText(Path.Combine(output,"variable-clip.json"),world.Variable.ToJson());File.WriteAllText(Path.Combine(output,"uniform-clip.json"),world.Uniform.ToJson());File.WriteAllText(Path.Combine(output,"scene.json"),world.Sprites.ToJson());File.WriteAllBytes(Path.Combine(output,"main.bin"),main.Save());File.WriteAllBytes(Path.Combine(output,"ping.bin"),ping.Save());File.WriteAllBytes(Path.Combine(output,"reverse.bin"),reverse.Save());File.WriteAllBytes(Path.Combine(output,"camera.bin"),camera.Frame.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
using(var stream=File.Create(Path.Combine(output,"flipbook.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("pauses",pauses);w.WriteNumber("plays",plays);w.WriteNumber("speedChanges",speedChanges);w.WriteNumber("seeks",seeks);w.WriteNumber("cancels",cancels);w.WriteNumber("flips",flips);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedLoads",failed);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("frameCoverage",seen.Count);w.WriteNumber("frameChanges",changed);w.WriteNumber("reverseCompleted",reverseCompleted);w.WriteNumber("clicks",clicks);w.WriteString("selected",selected);w.WriteNumber("pixelChecks",pixelChecks);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Flipbook window: {consumer.PresentCount} Present; frames={seen.Count}; changes={changed}; reverse completed={reverseCompleted}; pixels={pixelChecks}; resources {resources.Created}/{resources.Destroyed}.");
ScreenViewport Viewport()=>new(0,0,Math.Max(1,window.Width),Math.Max(1,window.Height));
void CheckMarker(byte[] pixels)
{
    var d=world.Sprites.Get(world.Sprites.Resolve("walk")).Description;var size=d.Sprite.WorldSize;var local=new Vector2((.0625f-d.Sprite.Pivot.X)*size.X,(1-d.Sprite.Pivot.Y-.0625f)*size.Y);if(d.FlipX)local.X=-local.X;if(d.FlipY)local.Y=-local.Y;
    var p=camera.Frame.WorldToScreen(Vector2.Transform(local,d.Transform),Viewport());int x=(int)MathF.Floor(p.X*1920/window.Width),y=(int)MathF.Floor(p.Y*1080/window.Height);if(x<0||x>=1920||y<0||y>=1080)throw new Exception("MARKER_OUTSIDE");int at=(y*1920+x)*4;var actual=new Vector3(pixels[at],pixels[at+1],pixels[at+2])/255;
    if(Vector3.Distance(actual,FlipbookSamples.MarkerColors[main.Frame.FrameIndex])>.02f)throw new Exception($"FLIPBOOK_GPU_FRAME {main.Frame.FrameIndex}: {actual}");pixelChecks++;
}
void Key(uint code,bool down)=>FlipNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>FlipNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Wheel(int delta)=>FlipNative.Send(window.Handle,0x20a,unchecked((nuint)((uint)delta<<16)),0);
internal static partial class FlipNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}
