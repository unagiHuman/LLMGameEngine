using System.Numerics;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Copy into a generated scene-window game. Pass the SDK root and a new output folder.
if(args.Length<2||args.Length>3||(args.Length==3&&args[2]!="--self-test"))throw new ArgumentException("Pass SDK root and a new output directory, optionally followed by --self-test.");
string sdk=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);GameFormat.NewDirectory(output);
string Shader(string name)=>Path.Combine(sdk,"shaders",name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"));
var effects=new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var settings=new RenderPipelineSettings(256,256,256,256);
var eye=new Vector3(6,4,8);var target=new Vector3(0,.5f,0);var lightEye=new Vector3(5,9,4);
var camera=ForwardCamera.Create(eye,target,lightEye,Vector3.Zero);
var builder=new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground()).AddMesh(ForwardGeometry.Cube())
    .AddOpaqueMaterial("ground",new(.35f,.46f,.28f,1)).AddOpaqueMaterial("box",new(.65f,.42f,.22f,1))
    .AddInstance("ground","ground","ground",Matrix4x4.Identity,1,false)
    .AddInstance("box","cube","box",Matrix4x4.CreateScale(.5f)*Matrix4x4.CreateTranslation(0,.5f,0),2,true)
    .AddCamera("view",camera);
const string state="outdoor-sky-fog";
var scene=builder.BuildFrame(new("outdoor-example",new string('0',64),state,GameFormat.Hash(state),GameFormat.Hash("outdoor-assets"),0,1,1),"view",shadowEnabled:true);
var atmosphere=new AtmosphereModel(new(){ObserverAltitudeMetres=2,MetresPerWorldUnit=1,SolarIrradiance=new Vector3(30),SunDirection=camera.DirectionToLight});
var sky=AtmosphereSky.Create(atmosphere,8);
if(args.Length==3)
{
    camera.Validate();scene.ToForwardFrameInput().Scene.Validate();
    Console.WriteLine("Outdoor scene and camera CPU validation passed.");return;
}
using var cooker=new ShaderDevelopmentCooker(Path.Combine(sdk,"tools/surface-cook/root"),Path.Combine(output,"cook"));
var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);
var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
{
    c.SetToneMap(ToneMapOperator.AcesFilmic,1f); // explicit operator and exposure
    var view=c.Forward("geometry","world","view");
    var skyColor=AtmosphereSkyAuthoring.Build(c,view,view.Color,"sky",sky).Output;
    return VolumeFogAuthoring.Build(c,view,skyColor,"fog",new VolumeFogOptions
        {Steps=8,MaxDistance=32f,Extinction=.012f,ScatteringRadiance=new(.3f,.4f,.5f)}).Output;
},RenderTargetProfile.WindowsLight);
if(!applied.Applied)throw new InvalidOperationException(string.Join("; ",applied.Diagnostics.Select(d=>d.Code+": "+d.Message)));
var frame=session.Capture(scene.ToForwardFrameInput());
using(var stream=File.Create(Path.Combine(output,"outdoor.ppm")))
{
    var header=Encoding.ASCII.GetBytes($"P6\n{frame.OutputWidth} {frame.OutputHeight}\n255\n");stream.Write(header);
    for(int i=0;i<frame.ColorRgba.Length;i+=4){stream.WriteByte(frame.ColorRgba[i]);stream.WriteByte(frame.ColorRgba[i+1]);stream.WriteByte(frame.ColorRgba[i+2]);}
}
session.Dispose();var resources=session.Resources();
if(resources.Live!=0||resources.AllocationBytes!=0)throw new InvalidOperationException("Renderer resources retained.");
Console.WriteLine("Outdoor sky, fog and tone capture completed; inspect the image.");
