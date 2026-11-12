using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Copy into a new SDK scene-window game. Pass the SDK root and a new output directory.
if(args.Length!=2)throw new ArgumentException("Pass SDK root and a new output directory.");
string sdk=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);GameFormat.NewDirectory(output);
string Shader(string name)=>Path.Combine(sdk,"shaders",name);
var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("hdr.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"));
var effects=new RenderPipelineShaderPaths(Shader("effects.comp.spv"));var settings=new RenderPipelineSettings(256,256,256,256);
var wideEye=new Vector3(8,6,9);var nearEye=new Vector3(2,1.8f,3);var target=new Vector3(0,.4f,0);
static Vector3 LightEye(float t){float a=(65-50*t)*MathF.PI/180;return new(12*MathF.Cos(a),12*MathF.Sin(a),4);}
static (ForwardCamera Camera,RenderLight Sun) View(Vector3 eye,Vector3 target,Vector3 lightEye)
{var camera=ForwardCamera.Create(eye,target,lightEye,Vector3.Zero);var light=RenderLight.Directional("sun",camera.DirectionToLight,Vector3.One,2,true);return(camera with{DirectionToLight=light.DirectionToLight},light);}
// The 128-pixel cascades need an explicit scene-specific device-depth bias to reduce self-shadowing on the box.
static RenderDirectionalShadow Fit(ForwardCamera camera,RenderLight sun)=>RenderShadowCascadeFitting.Fit("sunMaps","world",sun,camera,.1f,[8f,20f,50f],[128,128,128],depthBias:.02f);
var (initialCamera,initialSun)=View(wideEye,target,LightEye(0));var initial=Fit(initialCamera,initialSun);
var fill=RenderLight.Directional("fill",Vector3.UnitY,new(.25f,.3f,.4f),.25f);var rig=new RenderLighting([initialSun,fill]);
var medium=new VolumetricCloudParameters{LayerMinimum=new(-20,3,-20),LayerMaximum=new(20,5,20),ExtinctionPerWorldUnit=new(.12f,.15f,.18f),Coverage=.35f,SunDirection=initialSun.DirectionToLight};
var surfaceBuilder=new RenderShaderBuilder(RenderShaderKind.Material);var surface=surfaceBuilder.BuildSurface("outdoorSurface",surfaceBuilder.MaterialSurface());var binding=surface.MaterialBinding("outdoorMaterial");
ForwardMaterial Material(string id,Vector4 color)=>new(id,color,0,.7f,[255,255,255,255],GameFormat.Hash(id),"moving-outdoor-sun"){ProgramBinding=binding};
var builder=new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground()).AddMesh(ForwardGeometry.Cube())
    .AddMaterial(Material("ground",new(.35f,.46f,.28f,1))).AddMaterial(Material("box",new(.65f,.42f,.22f,1)))
    .AddInstance("ground","ground","ground",Matrix4x4.Identity,1,false)
    .AddInstance("box","cube","box",Matrix4x4.CreateScale(.7f)*Matrix4x4.CreateTranslation(0,.7f,0),2,true).AddCamera("view",initialCamera);
const string state="moving-outdoor-sun";var scene=builder.BuildFrame(new("outdoor-sun",new string('0',64),state,GameFormat.Hash(state),GameFormat.Hash("outdoor-sun-assets"),0,1,1),"view",shadowEnabled:false);
using var cooker=new ShaderDevelopmentCooker(Path.Combine(sdk,"tools/surface-cook/root"),Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);
RenderDirectionalShadow? owner=null;CloudGroundShadowComposition? cloud=null;RenderGBufferLightingDefinition? definition=null;
var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
{
    c.Material("outdoorMaterial",surface);owner=c.DirectionalCascades(initial.Id,"world",initialSun,initialCamera,initial.Cascades,initial.BlendFraction);
    var lighting=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);cloud=CloudGroundShadowAuthoring.Build(lighting,rig,"sun",medium,geometryShadow:owner);
    var g=lighting.Graph;var terms=cloud.Terms(g.Constant(new Vector3(.03f),ShaderSemantic.LinearColor),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
    definition=lighting.BuildRadiance("outdoorSunLighting",SurfaceLightingComposition.ComposeTotal(g,terms),false);
    return c.Deferred("geometry","world","view",definition).Color;
},RenderTargetProfile.WindowsDeferred);
if(!applied.Applied)throw new InvalidOperationException(string.Join("; ",applied.Diagnostics.Select(d=>d.Code+": "+d.Message)));
for(int i=0;i<3;i++)_=session.Capture(scene.ToForwardFrameInput());
long created=session.Resources().Created,allocation=session.Resources().AllocationBytes,cooks=cooker.CookCount;double cpu=0;var gpu=new List<double>();var watch=new Stopwatch();bool diagnosticsReported=false;
void Save(string name,PipelineFrameCapture image){using var stream=File.Create(Path.Combine(output,name+".ppm"));stream.Write(Encoding.ASCII.GetBytes($"P6\n{image.OutputWidth} {image.OutputHeight}\n255\n"));for(int i=0;i<image.ColorRgba.Length;i+=4){stream.WriteByte(image.ColorRgba[i]);stream.WriteByte(image.ColorRgba[i+1]);stream.WriteByte(image.ColorRgba[i+2]);}}
void Update(ForwardCamera camera,RenderLight sun,bool measure)
{
    var map=Fit(camera,sun);var lights=rig.WithLight(sun);var layer=medium with{SunDirection=sun.DirectionToLight};
    var lighting=cloud!.WithSource(definition!,lights,layer,map);var values=new RenderDirectionalSunDeferredValues(lighting);
    if(measure)watch.Restart();var receipt=job.SetDirectionalSunValues(session,session.Revision,new(owner!,sun,map),scene.WithCamera(camera),values,null);if(measure){watch.Stop();cpu+=watch.Elapsed.TotalMilliseconds;}
    if(measure&&!diagnosticsReported){foreach(var d in receipt.Diagnostics)Console.WriteLine(d.Code+": "+d.Message);diagnosticsReported=true;}
}
for(int i=0;i<120;i++)
{
    var lightEye=LightEye(i/119f);var (camera,sun)=View(wideEye,target,lightEye);Update(camera,sun,true);var capture=session.Capture(scene.WithCamera(camera).ToForwardFrameInput());var stamps=capture.GpuTimestamps;
    if(stamps.Length>0&&stamps[0].StartTicks is{} start&&stamps[^1].EndTicks is{} end&&stamps[0].ValidBits>0){int bits=(int)stamps[0].ValidBits;ulong mask=bits>=64?ulong.MaxValue:(1UL<<bits)-1;gpu.Add(((end-start)&mask)*stamps[0].PeriodNanoseconds/1_000_000.0);}
    if(session.Resources().Created!=created||session.Resources().AllocationBytes!=allocation||cooker.CookCount!=cooks)throw new InvalidOperationException("Warm Sun update created a resource or Cook product.");
    if(i is 0 or 60 or 119){string name=i==0?"high":i==60?"middle":"low";Save(name+"-wide",capture);var (close,nearSun)=View(nearEye,target,lightEye);Update(close,nearSun,false);Save(name+"-near",session.Capture(scene.WithCamera(close).ToForwardFrameInput()));}
}
for(int i=0;i<8;i++){var (camera,sun)=View(Vector3.Lerp(nearEye,wideEye,i/7f),target,LightEye(1));Update(camera,sun,false);Save("camera-"+i.ToString("D2"),session.Capture(scene.WithCamera(camera).ToForwardFrameInput()));}
using(var stream=File.Create(Path.Combine(output,"timing.json")))using(var json=new Utf8JsonWriter(stream)){json.WriteStartObject();json.WriteNumber("frames",120);json.WriteNumber("cpuUpdateMeanMilliseconds",cpu/120);json.WriteNumber("gpuFrameSamples",gpu.Count);if(gpu.Count>0)json.WriteNumber("gpuFrameMeanMilliseconds",gpu.Average());else json.WriteNull("gpuFrameMeanMilliseconds");json.WriteString("gpuScope","Deferred Post timestamps only; excludes Geometry, Shadow, GBuffer Lighting and the Sun update");json.WriteNumber("nativeCreatedAfterWarmup",session.Resources().Created-created);json.WriteNumber("nativeAllocationByteChange",session.Resources().AllocationBytes-allocation);json.WriteNumber("cooksAfterWarmup",cooker.CookCount-cooks);json.WriteEndObject();}
session.Dispose();var resources=session.Resources();if(resources.Live!=0||resources.AllocationBytes!=0)throw new InvalidOperationException("Renderer resources retained.");
Console.WriteLine("Moving Deferred Sun, cascades and cloud ground shadow completed.");
