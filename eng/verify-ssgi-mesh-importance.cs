using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var output=args[1];Directory.CreateDirectory(output);
var demo=new Generated.SurfaceGame.SceneDemo();var input=demo.Input(demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0));
ScreenGiMeshScene ProofScene(bool overlap=false)=>new(new[]{
 ScreenGiMesh.FromMesh(Quality.SurfaceRecipe.EmitterMesh(),Matrix4x4.CreateTranslation(Quality.SurfaceRecipe.EmitterCenter),Quality.SurfaceRecipe.EmitterRadiance),
 ScreenGiMesh.FromMesh(Quality.SurfaceRecipe.WallMesh(),Matrix4x4.CreateTranslation(Quality.SurfaceRecipe.WallCenter),Vector3.Zero)}.Concat(overlap?new[]{ScreenGiMesh.FromMesh(Quality.SurfaceRecipe.EmitterMesh(),Matrix4x4.CreateTranslation(Quality.SurfaceRecipe.EmitterCenter),new Vector3(240))}:Array.Empty<ScreenGiMesh>()),null,32);
if(args[0]=="export")
{
 var views=new List<string>();foreach(var view in new[]{("near",new Vector3(6,4,8),-.55f,-.3f),("far",new Vector3(16,10,24),-.55f,-.3f),("mouse",new Vector3(5,4,7),-.4f,-.2f)})views.Add("\""+view.Item1+"\":"+("{\"frame\":"+new RenderWebScene(demo.Input(demo.Frame(view.Item2,view.Item3,view.Item4,16f/9,0)),Quality.SurfaceRecipe.Plan(),Quality.SurfaceRecipe.SceneId).FrameJson+"}"));
 File.WriteAllText(Path.Combine(output,"views.json"),"{"+string.Join(",",views)+"}");
 foreach(var mode in new[]{"reference","candidate","overlap"})
 {
  var path=Path.Combine(output,mode);Directory.CreateDirectory(path);
  File.WriteAllText(Path.Combine(path,"plan.json"),Quality.SurfaceRecipe.Plan(true,true,mode!="reference").CanonicalJson);
  File.WriteAllText(Path.Combine(path,"scene.json"),RenderSceneDocument.FromScene(input.Scene,shadowEnabled:true,shadowSceneId:Quality.SurfaceRecipe.SceneId).CanonicalJson);
  var b=new RenderAuthoringBuilder();b.Shadow(Quality.SurfaceRecipe.Shadow());b.MaterialProgram("surface",Quality.SurfaceRecipe.Fragment());b.MaterialProgram("emitter",Quality.SurfaceRecipe.EmitterFragment());
  var surface=b.GBuffer("surface",RenderGBufferLayout.StandardHalf);var light=b.GBufferLightingBound("lighting",surface,Quality.SurfaceRecipe.LightingProgram(),Quality.SurfaceRecipe.LightingBinding());
  var scene=ProofScene(mode=="overlap");var fallback=mode!="reference"?scene.CreateImportanceFallback(b):scene.CreateFallback(b);
  var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var n=g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal);
  var receiver=new ShaderViewSurface(g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),g.Constant(1f),g.Constant(1f),g.Constant(true));
  var value=fallback.Builder(new(g,receiver,n,n,uv,g.Uniform<ShaderFloat>("proofPhase"),8,.15f));
  var values=fallback.Uniforms.ToDictionary(p=>p.Key,p=>p.Value);values.Add("proofPhase",[0]);
  var buffer=b.StorageBuffer("proof",new(64,64));b.Compute("proof",g.Build("proofOutput",value),buffer,uniforms:values,samples:fallback.Samples);
  var q=new ShaderGraphBuilder();var read=q.Sample(q.StorageBuffer("proof"),q.Input<ShaderFloat2>("uv"),q.Constant(0f));
  q.EnsureNative(new("proofColour",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("v",ShaderValueType.Float4,ShaderSemantic.None)],"v",[ShaderStage.Compute],["float32"]));
  var color=b.Shader("proof-colour",light,q.Build("proofResolve",q.Call<ShaderFloat4>("proofColour",null,ShaderValue.From(read))),samples:new Dictionary<string,RenderAuthoringSample>{{"proof",RenderAuthoringSample.Buffer(buffer,TextureFilter.Nearest)}});
  var proof=Path.Combine(output,mode+"-proof");Directory.CreateDirectory(proof);File.WriteAllText(Path.Combine(proof,"plan.json"),b.Build(b.ToneMap("tone",color)).CanonicalJson);File.Copy(Path.Combine(path,"scene.json"),Path.Combine(proof,"scene.json"),true);
 }
 // Independent midpoint area quadrature, using the double precision nearest triangle oracle for visibility.
 double sum=0;const int steps=512;var origin=new Vector3(0,.075f,0);var scene2=ProofScene();
 for(int y=0;y<steps;y++)for(int z=0;z<steps;z++)
 {
  var target=Quality.SurfaceRecipe.EmitterCenter+new Vector3(0,-2.25f+4.5f*(y+.5f)/steps,-2.25f+4.5f*(z+.5f)/steps);var delta=target-origin;var direction=Vector3.Normalize(delta);var hit=scene2.TraceRay(origin,direction,.3f);
  if(hit.Hit&&hit.Radiance.X>0)sum+=24d*Math.Max(direction.Y,0)*Math.Abs(direction.X)/(Math.PI*delta.LengthSquared());
 }
 var expected=sum*20.25/(steps*steps);File.WriteAllText(Path.Combine(output,"oracle.json"),"{\"expectedRed\":"+expected.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",\"areaSteps\":512,\"rays\":8}");
 return;
}
if(args[0]!="native")throw new ArgumentException("export or native");
using var stream=File.Create(Path.Combine(output,"native.json"));using var json=new Utf8JsonWriter(stream);json.WriteStartObject();json.WriteString("status","passed");
foreach(var mode in new[]{"reference","candidate","overlap"})
{
 var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(output,mode+"-proof/cooked/native/surface.dpv"))).CreateRenderer();
 try{renderer.CapturePipelineDevelopment(input);var tensor=renderer.ReadPipelineTensor("user-buffer-proof");File.WriteAllBytes(Path.Combine(output,mode+".f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(tensor.AsSpan()).ToArray());}finally{renderer.Dispose();}
 if(renderer.Resources().Live!=0)throw new Exception("GPU resources not released");json.WriteNumber(mode+"Resources",renderer.Resources().Live);
}
json.WriteEndObject();
