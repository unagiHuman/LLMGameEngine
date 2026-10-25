using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering.Vulkan;
using SdkExamples;

// Copy these two example files into a generated scene-window game.
if(args.Length!=2)throw new ArgumentException("Pass SDK shaders and a new run output directory; use run-game.ps1.");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
var game=new StateCheckpoint();
InputActionBinding[] bindings=[
    new("activate",InputSource.Keyboard,"space"),new("pause",InputSource.Keyboard,"p"),
    new("save",InputSource.Keyboard,"key-74"),new("load",InputSource.Keyboard,"key-78"),
    new("exit",InputSource.Keyboard,"escape")];
// Preflight the complete proposed array before constructing the map/window.
InputActionMap.ValidateBindingCount(bindings.Length);
var input=new InputActionMap(bindings);
using var window=new GameWindow(input,new("State checkpoint | Space: count | P: pause | F5/F9: save/load | Esc: close"));
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json"))};
var renderer=ForwardRenderer.CreateDefault(paths,gpuPresentation:true);
ForwardWindowPresenter? presenter=null;
long size=window.SizeRevision;string checkpoint=Path.Combine(output,"checkpoint.json");
try
{
    // Query the actual renderer/device/profile before choosing UI or capture extents.
    var limits=renderer.QueryExtentLimits();
    File.WriteAllText(Path.Combine(output,"extent.txt"),$"{limits.Device}; {limits.Profile}; output={limits.OutputWidth}x{limits.OutputHeight}; capture={limits.CaptureMethod}");
    presenter=renderer.CreateWindowPresenter(window.Handle);
    while(window.IsOpen)
    {
        var actions=window.PumpEvents();if(!window.IsOpen)break;
        if(actions["exit"].Pressed){window.Close();break;}
        if(actions["save"].Pressed)File.WriteAllBytes(checkpoint,game.Save());
        if(actions["load"].Pressed&&File.Exists(checkpoint)&&!game.TryLoad(File.ReadAllBytes(checkpoint)))
            Console.Error.WriteLine("STATE_EXAMPLE_LOAD_REJECTED: accepted state retained.");
        game.Step(actions["activate"].Active,actions["pause"].Active);
        if(window.Width==0||window.Height==0)continue;
        if(size!=window.SizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);size=window.SizeRevision;}
        presenter.Present(game.BuildFrame());
        if(actions["activate"].Pressed||actions["pause"].Pressed)Console.WriteLine(game.DisplayLabel);
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var surface=presenter?.Resources();
if(resources.Live!=0||resources.AllocationBytes!=0||surface is not null&&(surface.Live!=0||surface.AllocationBytes!=0))
    throw new Exception("STATE_EXAMPLE_RESOURCES_RETAINED");
File.WriteAllBytes(Path.Combine(output,"final.json"),game.Save());
File.WriteAllText(Path.Combine(output,"inspect.json"),game.Inspect());
Console.WriteLine(game.DisplayLabel);
