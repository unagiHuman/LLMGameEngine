using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;
using Samples.LanternTrail;
using Samples.LanternTrail.Browser;

if(args.Length!=2)throw new ArgumentException("<new-export-directory> <source-hash>");
string output=Path.GetFullPath(args[0]),sourceHash=args[1]; if(Directory.Exists(output))throw new IOException("OUTPUT_EXISTS");Directory.CreateDirectory(output);
var model=new TrailBrowserModel(sourceHash);
var original=TrailLook.BuildPlan(RenderFeatureBindings.Empty.With(TrailLook.Input,TrailLook.Day));
// Explicit target fallback: retain the Surface, tint and Tone; diagnose omitted shadows, Bloom and FXAA.
var b=new RenderAuthoringBuilder();b.MaterialProgram("lanternGlow",TrailLook.Glow());
var shader=new ShaderGraphBuilder();var color=shader.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
var program=shader.Build("trailTint",shader.Multiply(color,shader.Uniform<ShaderFloat4>("tint")));
var tint=b.Shader("look",b.SceneColor,program,new Dictionary<string,float[]>{{"tint",[TrailLook.Day.Tint.X,TrailLook.Day.Tint.Y,TrailLook.Day.Tint.Z,1]}});
var portable=b.Build(b.ToneMap("tone",tint));
File.WriteAllText(Path.Combine(output,"plan.json"),portable.CanonicalJson);
var scene=model.Scene.Bind(model.Game.Capture(),model.Look,model.Game.World.Save()).ToForwardFrameInput().Scene;
var pages=scene.Instances.Chunk(32).Select(p=>RenderSceneDocument.FromScene(scene with{Instances=p},shadowEnabled:false)).ToArray();
foreach(var (page,i) in pages.Select((p,i)=>(p,i)))File.WriteAllText(Path.Combine(output,$"scene-{i}.json"),page.CanonicalJson);
File.WriteAllText(Path.Combine(output,"scene.json"),pages[0].CanonicalJson);
var options=new JsonSerializerOptions{WriteIndented=true,IncludeFields=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
File.WriteAllText(Path.Combine(output,"target-diagnostics.json"),JsonSerializer.Serialize(new{profile="lantern-trail-paged-v1",originalPlan=WebGpuRenderAuthoring.Check(original),originalScene=RenderSceneDocument.Check(scene,original,"webgpu",WebGpuRenderAuthoring.Profile,true),portablePlan=WebGpuRenderAuthoring.Check(portable),pageCount=pages.Length,pageCapacity=32,maxPages=4,disabled=new[]{"directional-shadow","bloom","fxaa"}},options));
var trace=new List<TrailInput>();
void Drive(long x,long z){for(int i=0;i<256;i++){var p=model.Game.Capture().Get("player");long dx=x-p.Read(model.Game.State.X),dz=z-p.Read(model.Game.State.Z);if(Math.Abs(dx)<=64&&Math.Abs(dz)<=64||model.Game.Capture().Get("progress").Read(model.Game.State.Won))return;var input=new TrailInput(Math.Abs(dx)<=64?0:Math.Sign(dx),Math.Abs(dz)<=64?0:Math.Sign(dz));trace.Add(input);model.Game.Step(input);}throw new InvalidOperationException("TRAIL_ROUTE");}
string initial=model.State(),initialSave=model.Save();
foreach(var target in TrailGame.ItemPositions)Drive(target.X,target.Z);Drive(0,3500);
File.WriteAllText(Path.Combine(output,"coreclr.json"),JsonSerializer.Serialize(new{sourceHash,initial,initialSave,trace,final=model.State(),save=model.Save()},options));
Console.WriteLine(output);
