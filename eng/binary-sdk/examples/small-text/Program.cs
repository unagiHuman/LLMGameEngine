using System.Numerics;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using SdkExamples;

if(args.Length is <2 or >3)throw new ArgumentException("SDK shaders, new output, optional --capture");
bool capture=args.Length==3&&args[2]=="--capture";
if(args.Length==3&&!capture)throw new ArgumentException("Unknown mode");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
var game=new StateCheckpoint();
int width=capture?256:1920,height=capture?256:1080;
var options=new TextCookOptions(FontSize:capture?20:32,Width:capture?224:640,Height:capture?72:96,Wrap:true);
var measured=WindowsTextRasterizer.Measure(game.DisplayLabel,options);
var advice=WindowsTextRasterizer.FitWithCanvasAdvice(game.DisplayLabel,options,minimumFontSize:capture?14:24);
if(!advice.Fits)
{
    var proposed=advice.SuggestedCanvasOptions;
    if(proposed is null||proposed.Width>width-32||proposed.Height>height-32)throw new InvalidOperationException(advice.Message);
    options=proposed; // explicit author adoption, after the viewport check
}
else options=advice.Options;
var text=WindowsTextRasterizer.Cook(game.DisplayLabel,options);
var overlay=new UiCanvas(width,height).AddPanel(new(8,8,options.Width+16,options.Height+16),new(.02f,.02f,.03f,1))
    .AddImage(text.Texture,new(16,16,options.Width,options.Height),Vector4.One).Build();
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),
     OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=ForwardRenderer.CreateDefault(paths,gpuPresentation:!capture);
ForwardWindowPresenter? presenter=null;
try
{
    var frame=game.BuildFrame() with { Overlay=overlay };
    if(capture)
    {
        var image=renderer.Capture(frame);
        File.WriteAllBytes(Path.Combine(output,"color.rgba"),image.ColorRgba);
    }
    else
    {
        var input=new InputActionMap([new("exit",InputSource.Keyboard,"escape")]);
        using var window=new GameWindow(input,new("Text target pixels | Esc closes"));
        presenter=renderer.CreateWindowPresenter(window.Handle);
        bool captured=false;long revision=window.SizeRevision;
        while(window.IsOpen)
        {
            var actions=window.PumpEvents();if(!window.IsOpen)break;
            if(actions["exit"].Pressed){window.Close();break;}
            if(window.Width==0||window.Height==0)continue;
            if(revision!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);revision=window.SizeRevision;}
            presenter.Present(frame,!captured);
            if(!captured){File.WriteAllBytes(Path.Combine(output,"color.rgba"),presenter.CaptureDiagnosticRgba());captured=true;}
        }
    }
    File.WriteAllText(Path.Combine(output,"extent.txt"),$"{width}x{height}; text={options.Width}x{options.Height}; font={options.FontSize}; measuredInitiallyFits={measured.Fits}");
}
finally{presenter?.Dispose();renderer.Dispose();}
if(renderer.Resources().Live!=0||renderer.Resources().AllocationBytes!=0||presenter is not null&&(presenter.Resources().Live!=0||presenter.Resources().AllocationBytes!=0))
    throw new Exception("TEXT_EXAMPLE_RESOURCES_RETAINED");
