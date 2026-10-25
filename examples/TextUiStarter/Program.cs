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
using Samples.Scene;

if(args.Length is <3 or >4||args.Length==4&&args[3]!="--self-test")throw new ArgumentException("base-shaders overlay-shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),overlayShaders=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);bool test=args.Length==4;
GameFormat.NewDirectory(output);string assetDirectory=Path.Combine(output,"text-assets");Directory.CreateDirectory(assetDirectory);
var nativeBefore=WindowsTextRasterizer.NativeObservation();
TextAsset Cook(string name,string text,TextCookOptions options)
{
    var asset=WindowsTextRasterizer.Cook(text,options);string path=Path.Combine(assetDirectory,name+".texta");asset.Save(path);
    var restored=TextAsset.Load(path);if(!asset.ToBytes().SequenceEqual(restored.ToBytes()))throw new Exception("TEXT_ASSET_ROUNDTRIP");return restored;
}
var title=Cook("title","日本語UI・Font",new(FontSize:42,Width:840,Height:80));
var body=Cook("body","文字サイズ・改行・折返しに対応。\n右ドラッグで視点、WASDで移動。\nSpaceキーでScoreが増えます。",new(FontSize:28,Width:840,Height:160));
var wrapping=Cook("wrapping","日本語の文章を幅に合わせて折り返します。小さい文字も大きい文字も同じ公開APIから表示できます。",new(FontSize:26,Width:480,Height:180));
var small=Cook("small","16px: ABC / 日本語",new(FontSize:16,Width:500,Height:50));
var large=Cook("large","48px 日本語",new(FontSize:48,Width:500,Height:85));
var unicode=Cook("unicode","A\u0301 / Á / 𠮷 / 😀",new(FontFamily:"Segoe UI",FontSize:34,Width:700,Height:80));
var rtl=Cook("rtl","العربية سلام",new(FontFamily:"Segoe UI",FontSize:34,Width:700,Height:80,Direction:TextDirection.RightToLeft));
var scoreOptions=new TextCookOptions(FontFamily:"Segoe UI",FontSize:38,Width:500,Height:75);
var scoreText=Cook("score-initial","Score 0",scoreOptions);long previousScore=0;
var actions=new InputActionMap(FreeCameraController.DefaultBindings.Concat(new InputActionBinding[]{new("game.confirm",InputSource.Keyboard,"space"),new("app.exit",InputSource.Keyboard,"escape")}));
using var window=new GameWindow(actions,new("Japanese UI / Text / Font | RMB look, WASD/QE move, Space score, Esc close"));
int selfChecks=SceneGame.SelfCheck();var game=SceneGame.Create();for(int i=0;i<400;i++)game.Session.Step();var logic=new WindowGameLogic();
var camera=new FreeCameraController(new(5,3.5f,7),new(0,.8f,0));
var authored=ForwardCamera.Create(camera.Position,new(0,.8f,0),new(5,7,4),Vector3.Zero)with{Ambient=.35f};
var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,16f/9,.1f,100);projection.M22=-projection.M22;
authored=authored with{ViewProjection=Matrix4x4.CreateLookAt(authored.Eye,authored.Eye-authored.ViewDirection,Vector3.UnitY)*projection};
var builder=new RenderSceneBuilder().AddCamera("main",authored);using var physics=game.Bind(builder,"primitives");
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Path.Combine(overlayShaders,"ui-overlay.vert.spv"),Path.Combine(overlayShaders,"ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var clock=Stopwatch.StartNew();double last=clock.Elapsed.TotalSeconds;int frame=0;long sizeRevision=window.SizeRevision;var captures=new List<string>();
var canvas=Canvas();bool gamma=false;int maxTextures=0;ulong maxTextureBytes=0;
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);TextUiNative.Focus(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            if(frame<=36){Key(0x20,true);Key(0x20,false);}
            if(frame==14)Send(0x204,2,400,300);
            if(frame==15){Send(0x200,2,440,315);Send(0x205,0,440,315);}
            if(frame==23){Key(0x53,true);Key(0x10,true);}
            if(frame==29){Key(0x53,false);Key(0x10,false);}
        }
        var input=window.PumpEvents();_=window.TakePointerEvents();if(!window.IsOpen)break;
        if(input["app.exit"].Pressed){window.Close();break;}
        double now=clock.Elapsed.TotalSeconds;float dt=test?(frame is >=23 and <=28?.1f:1f/60):(float)Math.Clamp(now-last,0,.1);last=now;
        camera.Update(input,dt);logic.Step(input,[]);game.Session.Step();physics.Synchronize();
        if(logic.Score!=previousScore)
        {
            scoreText=WindowsTextRasterizer.Cook("Score "+logic.Score,scoreOptions);previousScore=logic.Score;canvas=Canvas();
        }
        builder.SetCamera("main",camera.Apply(authored));string state="{\"tick\":"+game.Session.Tick+"}",hash=GameFormat.Hash(state);
        var scene=builder.BuildFrame(new("text-ui",hash,state,hash,hash,checked((int)game.Session.Tick),1,1),"main",shadowEnabled:false);
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}
        if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        string? capture=test?frame switch{2=>"near",12=>"score",16=>"mouse-look",27=>"travel",40=>"far",_=>null}:null;
        var observation=presenter.Present(scene.ToForwardFrameInput()with{Overlay=canvas},capture is not null);
        if(observation.ImageReadbackBytes!=0||observation.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        var ui=renderer.UiObservation();maxTextures=Math.Max(maxTextures,ui.Textures);maxTextureBytes=Math.Max(maxTextureBytes,ui.CachedTextureBytes);
        if(capture is not null)
        {
            byte[] rgba=presenter.CaptureDiagnosticRgba();Png.Write(Path.Combine(output,capture+".png"),rgba,1920,1080);captures.Add(capture);
            int pixel=(80*1920+1800)*4;gamma=rgba[pixel] is >=187 and <=190&&rgba[pixel+1] is >=187 and <=190&&rgba[pixel+2] is >=187 and <=190;
            if(!gamma)throw new Exception("UI_LINEAR_ALPHA_BLEND");
        }
        if(test&&frame>=40){window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
if(presenter is null)throw new Exception("PRESENTER_MISSING");var r=renderer.Resources();var p=presenter.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(r.Live!=0||r.AllocationBytes!=0||p.Live!=0||p.AllocationBytes!=0||p.NtHandlesOpened!=p.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
if(test&&(p.PresentCount!=40||logic.Score!=36||captures.Count!=5||!gamma||maxTextures>UiCanvas.MaximumTextures))throw new Exception("TEXT_UI_SELF_TEST");
scoreText.Save(Path.Combine(assetDirectory,"score-final.texta"));File.WriteAllBytes(Path.Combine(output,"session.bin"),game.Session.Save());File.WriteAllBytes(Path.Combine(output,"logic.bin"),logic.World.Save());
using(var stream=File.Create(Path.Combine(output,"text-ui.json")))using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("frames",p.PresentCount);writer.WriteNumber("score",logic.Score);writer.WriteNumber("selfChecks",selfChecks);
    writer.WriteBoolean("linearAlphaProbe",gamma);writer.WriteNumber("maximumTextures",maxTextures);writer.WriteNumber("maximumTextureBytes",maxTextureBytes);writer.WriteNumber("uiQuads",canvas.Quads.Count);
    writer.WriteNumber("ordinaryImageReadbackBytes",0);writer.WriteNumber("cpuImageTransferBytes",0);writer.WriteNumber("diagnosticCaptures",presenter.DiagnosticObservation().Captures);
    writer.WriteNumber("rendererCreated",r.Created);writer.WriteNumber("rendererDestroyed",r.Destroyed);writer.WriteNumber("presenterCreated",p.Created);writer.WriteNumber("presenterDestroyed",p.Destroyed);
    writer.WriteNumber("handlesOpened",p.NtHandlesOpened);writer.WriteNumber("handlesClosed",p.NtHandlesClosed);writer.WriteNumber("nativeTextAcquired",native.Acquired-nativeBefore.Acquired);writer.WriteNumber("nativeTextReleased",native.Released-nativeBefore.Released);
    writer.WriteStartArray("images");foreach(string name in captures)writer.WriteStringValue(name);writer.WriteEndArray();writer.WriteEndObject();
}
Console.WriteLine($"Text UI: {p.PresentCount} Present; score={logic.Score}, textures<={maxTextures}, native text {native.Acquired-nativeBefore.Acquired}/{native.Released-nativeBefore.Released}, renderer {r.Created}/{r.Destroyed}.");
UiLayer Canvas()
{
    var ui=new UiCanvas(1920,1080).AddPanel(new(24,24,900,370),new(.015f,.025f,.05f,.94f));
    Add(title,40,40,new(.6f,.82f,1,1));Add(body,40,125,Vector4.One);Add(scoreText,40,305,new(1,.8f,.18f,1));
    ui.AddPanel(new(1070,24,530,430),new(.025f,.015f,.04f,.9f));Add(wrapping,1090,40,new(.82f,.9f,1,1));Add(small,1090,240,Vector4.One);Add(large,1090,310,new(.8f,1,.8f,1));
    ui.AddPanel(new(24,835,900,220),new(.02f,.025f,.035f,.92f));Add(unicode,40,850,Vector4.One);Add(rtl,40,945,new(1,.85f,.7f,1));
    ui.AddPanel(new(1760,40,100,100),new(1,1,1,.5f));
    // Real crop through the large label: destination and UVs are clipped together.
    ui.AddImage(large.Texture,new(1100,900,500,85),new(.5f,.9f,1,1),clip:new(1100,900,175,85));
    return ui.Build();
    void Add(TextAsset text,float x,float y,Vector4 color)=>ui.AddImage(text.Texture,new(x,y,text.Texture.Width,text.Texture.Height),color);
}
void Key(uint code,bool down)=>TextUiNative.Send(window.Handle,down?0x100u:0x101u,code,0);
void Send(uint message,nuint button,int x,int y)=>TextUiNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
internal static partial class TextUiNative
{
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint hwnd);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint hwnd,uint message,nuint key,nint parameter);
}
