using System.Numerics;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.Scene;

if(args.Length!=4)throw new ArgumentException("base-shaders overlay-shaders effects.spv new-output");
string shaders=Path.GetFullPath(args[0]),overlay=Path.GetFullPath(args[1]),effects=Path.GetFullPath(args[2]),output=Path.GetFullPath(args[3]);GameFormat.NewDirectory(output);
int checks=0;void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
var text=WindowsTextRasterizer.Cook("日本語UI\nScore 1",new(FontSize:26,Width:220,Height:96));
var canvas=new UiCanvas(256,256).AddPanel(new(4,4,248,110),new(.01f,.02f,.04f,.9f)).AddImage(text.Texture,new(12,10,220,96))
    .AddPanel(new(200,170,40,40),new(.25f,.5f,.75f,1)).AddPanel(new(200,215,40,30),new(1,1,1,.5f)).Build();
var game=SceneGame.Create();for(int i=0;i<400;i++)game.Session.Step();var builder=new RenderSceneBuilder().AddCamera("main",ForwardCamera.Patch);using var binding=game.Bind(builder,"primitives");
string hash=GameFormat.Hash("{}");var frame=builder.BuildFrame(new("ui-pipeline",hash,"{}",hash,hash,400,1,1),"main",shadowEnabled:false).ToForwardFrameInput();
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Path.Combine(overlay,"ui-overlay.vert.spv"),Path.Combine(overlay,"ui-overlay.frag.spv"))};
int Pixel(int x,int y)=>(y*256+x)*4;
void ColorChecks(byte[] baseline,byte[] actual,string label)
{
    int solid=Pixel(220,190),half=Pixel(220,230);
    float[] tint=[.25f,.5f,.75f];
    for(int c=0;c<3;c++)
    {
        int expected=(int)MathF.Round(RenderMath.EncodeSrgb(tint[c])*255);
        Check(Math.Abs(actual[solid+c]-expected)<=1,label+" opaque linear tint channel "+c);
        expected=(int)MathF.Round(RenderMath.EncodeSrgb(.5f+.5f*RenderMath.DecodeSrgb(baseline[half+c]/255f))*255);
        Check(Math.Abs(actual[half+c]-expected)<=2,label+" alpha in linear light channel "+c);
    }
    int unchanged=Pixel(170,150);Check(actual.AsSpan(unchanged,4).SequenceEqual(baseline.AsSpan(unchanged,4)),label+" outside UI unchanged");
}
var direct=new ForwardRenderer(paths);byte[] directBaseline,directUi;
try
{
    var baseline=direct.Capture(frame);var result=direct.Capture(frame with{Overlay=canvas});directBaseline=baseline.ColorRgba;directUi=result.ColorRgba;
    ColorChecks(directBaseline,directUi,"Forward");
    Check(result.Depth.SequenceEqual(baseline.Depth)&&result.ObjectIds.SequenceEqual(baseline.ObjectIds),"UI preserves world depth / IDs");
    Check(direct.UiObservation().Graph?.Passes.Length==3,"UI readback graph is explicit");
    Png.Write(Path.Combine(output,"forward.png"),directUi,256,256);
}
finally{direct.Dispose();}Check(direct.Resources().Live==0&&direct.Resources().AllocationBytes==0,"Forward resources recovered");
var hdr=new ForwardRenderer(paths,new RenderPipelineSettings(Bloom:true,Exposure:.3f,Contrast:.8f,Saturation:0),new(effects));
try
{
    var baseline=hdr.CapturePipeline(frame);var result=hdr.CapturePipeline(frame with{Overlay=canvas});
    ColorChecks(baseline.ColorRgba,result.ColorRgba,"HDR / tone / bloom");
    int solid=Pixel(220,190);Check(result.ColorRgba.AsSpan(solid,4).SequenceEqual(directUi.AsSpan(solid,4)),"UI is after color processing");
    Png.Write(Path.Combine(output,"hdr.png"),result.ColorRgba,256,256);
}
finally{hdr.Dispose();}Check(hdr.Resources().Live==0&&hdr.Resources().AllocationBytes==0,"HDR resources recovered");
using(var without=new ForwardRenderer(paths with{OverlayShaders=null}))
{
    try{_=without.Capture(frame with{Overlay=canvas});throw new Exception("UI_SHADERS_SILENTLY_IGNORED");}
    catch(RenderContractException error)when(error.Code=="UI_OVERLAY_SHADERS_REQUIRED"){checks++;}
}
var map=new InputActionMap([new("exit",InputSource.Keyboard,"escape")]);using var window=new GameWindow(map,new("UI post / shared publication",400,300));
var shared=new ForwardRenderer(paths,new RenderPipelineSettings(1920,1080,1920,1080,Bloom:true),new(effects),gpuPresentation:true);ForwardWindowPresenter? presenter=null;
try
{
    presenter=shared.CreateWindowPresenter(window.Handle);
    for(int i=0;i<4;i++)
    {
        _=window.PumpEvents();_=window.TakePointerEvents();
        var observation=presenter.Present(frame with{Overlay=canvas},i==3);
        Check(observation.ImageReadbackBytes==0&&observation.CpuImageTransferBytes==0,"shared UI ordinary transfer0 "+i);
    }
    var bytes=presenter.CaptureDiagnosticRgba();Check(bytes.Length==1920*1080*4,"shared output extent");Png.Write(Path.Combine(output,"shared-hdr.png"),bytes,1920,1080);
}
finally{presenter?.Dispose();shared.Dispose();}
Check(shared.Resources().Live==0&&shared.Resources().AllocationBytes==0&&presenter!.Resources().Live==0,"shared HDR UI resources recovered");
File.WriteAllText(Path.Combine(output,"result.txt"),$"checks={checks}\nforward={GameFormat.Hash(directUi)}\n");Console.WriteLine($"UI GPU pipeline: {checks} checks passed.");
