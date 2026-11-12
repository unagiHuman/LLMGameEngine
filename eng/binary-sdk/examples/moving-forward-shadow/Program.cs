using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Copy into a freshly generated scene-window game. Pass SDK shaders and a new output folder.
if(args.Length!=2)throw new ArgumentException("Pass SDK shaders and a new output directory.");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
string Shader(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json"))};

// Create recomputes BOTH the light direction and its projection; the view is unchanged.
var eye=new Vector3(7,6,9);var target=new Vector3(0,.5f,0);
var firstCamera=ForwardCamera.Create(eye,target,new(5,9,4),Vector3.Zero);
var secondCamera=ForwardCamera.Create(eye,target,new(-5,9,4),Vector3.Zero);
firstCamera.Validate();secondCamera.Validate();
var builder=new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground()).AddMesh(ForwardGeometry.Cube())
    .AddOpaqueMaterial("ground",new(.55f,.55f,.52f,1)).AddOpaqueMaterial("box",new(.8f,.32f,.12f,1))
    .AddInstance("ground","ground","ground",Matrix4x4.Identity,1,false)
    .AddInstance("box","cube","box",Matrix4x4.CreateScale(.5f)*Matrix4x4.CreateTranslation(0,.5f,0),2,true)
    .AddCamera("view",firstCamera);
const string state="moving-forward-shadow";string stateHash=GameFormat.Hash(state);
var frame=builder.BuildFrame(new("shadow-example",new string('0',64),state,stateHash,GameFormat.Hash("shadow-assets"),0,1,1),"view",shadowEnabled:true);
var changed=frame.WithCamera(secondCamera);

// The separately authored named-shadow API has a stricter layout contract.
RenderDirectionalShadow Named(ForwardCamera camera)=>new("sunMap","world",
    RenderLight.Directional("sun",camera.DirectionToLight,Vector3.One,2,true),camera.LightViewProjection,128);
var oldNamed=Named(firstCamera);var newNamed=Named(secondCamera);
if(oldNamed.HasSameLayout(newNamed))throw new InvalidOperationException("Expected a changed named-shadow layout.");

var renderer=ForwardRenderer.CreateDefault(paths);
try
{
    var before=renderer.Capture(frame.ToForwardFrameInput());
    var after=renderer.Capture(changed.ToForwardFrameInput());
    if(before.ColorRgba.SequenceEqual(after.ColorRgba))throw new InvalidOperationException("Light change produced identical captures.");
    if(before.ShadowDepth.SequenceEqual(after.ShadowDepth))throw new InvalidOperationException("Light change produced identical shadow maps.");
    void WritePpm(string name,byte[] rgba,int width,int height)
    {
        using var stream=File.Create(Path.Combine(output,name));var header=Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");stream.Write(header);
        for(int i=0;i<rgba.Length;i+=4){stream.WriteByte(rgba[i]);stream.WriteByte(rgba[i+1]);stream.WriteByte(rgba[i+2]);}
    }
    WritePpm("before.ppm",before.ColorRgba,before.Width,before.Height);
    WritePpm("after.ppm",after.ColorRgba,after.Width,after.Height);
    Console.WriteLine($"before={Convert.ToHexStringLower(SHA256.HashData(before.ColorRgba))} after={Convert.ToHexStringLower(SHA256.HashData(after.ColorRgba))}; named-shadow-layout-changed=true");
}
finally {renderer.Dispose();}
if(renderer.Resources().Live!=0||renderer.Resources().AllocationBytes!=0)throw new InvalidOperationException("Renderer resources retained.");
