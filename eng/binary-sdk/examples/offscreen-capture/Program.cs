using Engine.Rendering.Vulkan;
using SdkExamples;

// Copy this Program and ../state-checkpoint/StateCheckpoint.cs into a scene-window game.
// Arguments: SDK shaders, new output directory. No GameWindow or InputActionMap is constructed.
if(args.Length!=2)throw new ArgumentException("Pass SDK shaders and a new output directory.");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
Engine.Gameplay.GameFormat.NewDirectory(output);
var game=new StateCheckpoint();
game.Step(actionDown:true,pauseDown:false);
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json"))};
var renderer=ForwardRenderer.CreateDefault(paths);
try
{
    var limits=renderer.QueryExtentLimits();
    var frame=renderer.Capture(game.BuildFrame());
    File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);
    File.WriteAllText(Path.Combine(output,"extent.txt"),$"{frame.Width}x{frame.Height}; {limits.Device}; {limits.Profile}");
    File.WriteAllText(Path.Combine(output,"inspect.json"),game.Inspect());
    File.WriteAllBytes(Path.Combine(output,"state.json"),game.Save());
}
finally{renderer.Dispose();}
if(renderer.Resources().Live!=0||renderer.Resources().AllocationBytes!=0)throw new Exception("OFFSCREEN_RESOURCES_RETAINED");
