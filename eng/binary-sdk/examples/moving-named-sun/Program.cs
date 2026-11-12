using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Copy into a freshly generated scene-window game. Pass the SDK root and a new output directory.
if(args.Length!=2)throw new ArgumentException("Pass SDK root and a new output directory.");
string sdk=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);GameFormat.NewDirectory(output);
string Shader(string name)=>Path.Combine(sdk,"shaders",name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"));
var settings=new RenderPipelineSettings(256,256,256,256);var effects=new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var wideEye=new Vector3(8,6,9);var closeEye=new Vector3(2,1.8f,3);var target=new Vector3(0,.4f,0);
static Vector3 LightEye(float progress){float a=(65f-50f*progress)*MathF.PI/180f;return new(12*MathF.Cos(a),12*MathF.Sin(a),4);}
static (ForwardCamera Camera,RenderLight Sun) View(Vector3 eye,Vector3 target,Vector3 lightEye)
{
    var camera=ForwardCamera.Create(eye,target,lightEye,Vector3.Zero);
    var sun=RenderLight.Directional("sun",camera.DirectionToLight,Vector3.One,2,true);
    return (camera with{DirectionToLight=sun.DirectionToLight},sun);
}
var (firstCamera,firstSun)=View(wideEye,target,LightEye(0));
using var cooker=new ShaderDevelopmentCooker(Path.Combine(sdk,"tools/surface-cook/root"),Path.Combine(output,"cook"));
var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);
// This scene uses a coarse shadow map: bias in device-depth units suppresses self-shadowing on the box.
RenderDirectionalShadow? owner=null;RenderShaderDefinition? material=null;
var build=job.Build(c=>
{
    owner=c.DirectionalShadow("sunMap","world",firstSun,firstCamera.LightViewProjection,256,.02f,1);
    var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();var map=b.Shadow("sunDepth",owner);b.SetLighting(new RenderLighting([firstSun]));
    material=b.BuildSurface("movingSunSurface",surface with{LightingRadiance=MaterialLighting.Direct(b.Graph,surface,map),Emission=b.Graph.Constant(new Vector3(.015f),ShaderSemantic.LinearColor)});
    c.Material("sunMaterial",material);return c.Forward("geometry","world","view").Color;
},RenderTargetProfile.WindowsLight,session.Capabilities);
if(!build.Succeeded)throw new InvalidOperationException(string.Join("; ",build.Diagnostics.Select(d=>d.Code+": "+d.Message)));
var binding=material!.MaterialBinding("sunMaterial");
ForwardMaterial Material(string id,Vector4 color)=>new(id,color,0,.7f,[255,255,255,255],GameFormat.Hash(id),"moving-named-sun"){ProgramBinding=binding};
var builder=new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground()).AddMesh(ForwardGeometry.Cube())
    .AddMaterial(Material("ground",new(.55f,.58f,.48f,1))).AddMaterial(Material("box",new(.72f,.35f,.18f,1)))
    .AddInstance("ground","ground","ground",Matrix4x4.Identity,1,false)
    .AddInstance("box","cube","box",Matrix4x4.CreateScale(.7f)*Matrix4x4.CreateTranslation(0,.7f,0),2,true)
    .AddCamera("view",firstCamera);
const string state="moving-named-sun";var scene=builder.BuildFrame(new("sun-example",new string('0',64),state,GameFormat.Hash(state),GameFormat.Hash("sun-assets"),0,1,1),"view",shadowEnabled:false);
var applied=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,scene,"world",build.MaterialPrograms);
if(!applied.Applied)throw new InvalidOperationException(applied.Code??"Sun composition was rejected.");
for(int i=0;i<3;i++)_=session.Capture(scene.ToForwardFrameInput());
long created=session.Resources().Created,allocated=session.Resources().AllocationBytes,cooks=cooker.CookCount;double cpuMs=0;var gpuMs=new List<double>();var watch=new Stopwatch();
void Save(string name,PipelineFrameCapture image)
{
    using var stream=File.Create(Path.Combine(output,name+".ppm"));var header=Encoding.ASCII.GetBytes($"P6\n{image.OutputWidth} {image.OutputHeight}\n255\n");stream.Write(header);
    for(int i=0;i<image.ColorRgba.Length;i+=4){stream.WriteByte(image.ColorRgba[i]);stream.WriteByte(image.ColorRgba[i+1]);stream.WriteByte(image.ColorRgba[i+2]);}
}
for(int i=0;i<120;i++)
{
    float time=i/119f;var lightEye=LightEye(time);var (camera,sun)=View(wideEye,target,lightEye);
    var shadow=new RenderDirectionalShadow("sunMap","world",sun,camera.LightViewProjection,256,.02f,1);var frame=scene.WithCamera(camera);
    watch.Restart();var receipt=job.SetDirectionalSunValues(session,session.Revision,new(owner!,sun,shadow),frame);watch.Stop();cpuMs+=watch.Elapsed.TotalMilliseconds;
    if(i==0)foreach(var diagnostic in receipt.Diagnostics)Console.WriteLine(diagnostic.Code+": "+diagnostic.Message);
    var capture=session.Capture(frame.ToForwardFrameInput());var stamps=capture.GpuTimestamps;
    if(stamps.Length>0&&stamps[0].StartTicks is{} start&&stamps[^1].EndTicks is{} end&&stamps[0].ValidBits>0)
    {int bits=(int)stamps[0].ValidBits;ulong mask=bits>=64?ulong.MaxValue:(1UL<<bits)-1;gpuMs.Add(((end-start)&mask)*stamps[0].PeriodNanoseconds/1_000_000.0);}
    if(session.Resources().Created!=created||session.Resources().AllocationBytes!=allocated||cooker.CookCount!=cooks)throw new InvalidOperationException("Warm Sun update allocated a native resource or cooked a product.");
    if(i is 0 or 60 or 119)
    {
        string angle=i==0?"high":i==60?"middle":"low";Save(angle+"-wide",capture);
        var (close,_) = View(closeEye,target,lightEye);close=close with{DirectionToLight=sun.DirectionToLight};Save(angle+"-near",session.Capture(scene.WithCamera(close).ToForwardFrameInput()));
    }
}
var lastLight=LightEye(1);
for(int i=0;i<8;i++){var (camera,sun)=View(Vector3.Lerp(closeEye,wideEye,i/7f),target,lastLight);camera=camera with{DirectionToLight=sun.DirectionToLight};Save("camera-"+i.ToString("D2"),session.Capture(scene.WithCamera(camera).ToForwardFrameInput()));}
using(var stream=File.Create(Path.Combine(output,"timing.json")))using(var json=new Utf8JsonWriter(stream))
{json.WriteStartObject();json.WriteNumber("frames",120);json.WriteNumber("cpuUpdateMeanMilliseconds",cpuMs/120);json.WriteNumber("gpuFrameSamples",gpuMs.Count);if(gpuMs.Count==0)json.WriteNull("gpuFrameMeanMilliseconds");else json.WriteNumber("gpuFrameMeanMilliseconds",gpuMs.Average());json.WriteString("gpuScope","first-to-last pipeline timestamps including shadow, rendering and readback; not an isolated update");json.WriteNumber("nativeCreatedAfterWarmup",session.Resources().Created-created);json.WriteNumber("nativeAllocationByteChange",session.Resources().AllocationBytes-allocated);json.WriteNumber("cooksAfterWarmup",cooker.CookCount-cooks);json.WriteEndObject();}
session.Dispose();var resources=session.Resources();if(resources.Live!=0||resources.AllocationBytes!=0)throw new InvalidOperationException("Renderer resources retained.");
Console.WriteLine("Moving Sun completed; inspect near, wide and camera-sequence images.");
