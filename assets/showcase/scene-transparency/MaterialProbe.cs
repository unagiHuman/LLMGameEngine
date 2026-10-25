using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Diagnostic executable: <repository> <SDK shaders> <new output>.
string root=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);Directory.CreateDirectory(output);
var checks=new List<string>();
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
void Reject(Action action,string code){try{action();}catch(RenderContractException e)when(e.Code==code){checks.Add(code);return;}throw new Exception("Expected "+code);}
var program=MaterialShaderAuthoring.StraightAlphaFragment();var vertex=MaterialShaderAuthoring.Vertex();
Check(ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256,"straight alpha owned IR roundtrip");
var parameters=new Dictionary<string,Vector4>{{"sampled",new(.5f,.25f,.75f,.4f)},{"factor",new(1,.5f,1,.5f)},{"metallic",Vector4.Zero},{"roughness",new(.5f)},{"worldNormal",new(0,0,1,0)}};
Check(ShaderEvaluator.EvaluateSurface(program,parameters).BaseColor==new Vector4(.5f,.125f,.75f,.2f),"RGB remains straight; coverage multiplies linearly");
Check(!ShaderCompiler.Generate(program,bindingAbi:MaterialShaderAuthoring.SurfaceBindingAbi).Success,"opaque ABI cannot erase straight coverage");
Check(!ShaderCompiler.Generate(MaterialShaderAuthoring.SurfaceFragment(),bindingAbi:MaterialShaderAuthoring.StraightAlphaSurfaceBindingAbi).Success,"straight ABI cannot relabel opaque IR");
Reject(()=>MaterialShaderAuthoring.ValidateGBuffer(program,vertex,RenderGBufferLayout.StandardHalf),"GBUFFER_STRAIGHT_ALPHA_SURFACE_UNSUPPORTED");
Reject(()=>MaterialShaderAuthoring.Validate(program,MaterialShaderAuthoring.Vertex("stretch")),"MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED");
string forward=File.ReadAllText(Path.Combine(root,"assets/shaders/w66-forward/forward.slang")),hdr=File.ReadAllText(Path.Combine(root,"assets/shaders/pipeline/hdr.slang"));
Reject(()=>MaterialShaderAuthoring.WrapScreenData(program,vertex,forward,hdr),"MATERIAL_STRAIGHT_ALPHA_SCREEN_DATA_UNSUPPORTED");
string wrapped=MaterialShaderAuthoring.Wrap(program,vertex,forward,hdr);
Check(wrapped.Contains("float4(max(linear,0),_engineAuthoredSurface.baseColor.w)"),"HDR output carries straight RGB and coverage");
string S(string p)=>Path.Combine(shaders,p);
var package=MaterialShaderPackage.Load(S("material-alpha/package.json"));
Check(MaterialShaderPackage.Load(S("material-default/package.json")).Manifest.BindingAbi==MaterialShaderAuthoring.BindingAbi,"old default package remains loadable");
var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("hdr-alpha.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("hdr-alpha.frag.spv.reflection.json")){MaterialPackage=package};
Check(package.SupportsIndependentBaseSampler,"package retains version2 sampler contract");
string hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
byte[] pixels=[255,32,16,255,16,64,255,64,16,255,64,64,255,192,16,255];
var observations=new List<(string Name,float Error,Vector4 Expected,Vector4 Actual)>();
float[] Render(Texture2DAsset texture,Vector2 uv,float coverage,ForwardMaterialBlend blend,out ForwardNativeResources resources)
{
    ForwardVertex V(float x,float y)=>new(new(x,y,.5f),Vector3.UnitZ,uv);
    var mesh=new ForwardMesh("quad",[V(-1,-1),V(1,-1),V(1,1),V(-1,1)],[0,1,2,0,2,3],hash,"MaterialProbe.quad");
    var material=new ForwardMaterial("coverage",new(1,1,1,coverage),0,.5f,[255,255,255,255],hash,"MaterialProbe.material"){BaseTexture=texture,Blend=blend};
    var scene=new ForwardScene([mesh],[material],[new(1,0,0,Matrix4x4.Identity,false,"quad")],ForwardCamera.Patch with{Ambient=1,LightIntensity=0});
    using var renderer=new ForwardRenderer(paths,new RenderPipelineSettings(64,64,64,64),new RenderPipelineShaderPaths(S("effects.comp.spv")));
    var input=new ForwardFrameInput(new("alpha-linear-probe",hash,"{}",hash,hash,0,1,1),scene,"Desktop",false,true,[]);
    renderer.DrawPipeline(input);float[] tensor=renderer.ReadPipelineTensor("extracted");
    var accepted=renderer.ReadPipelineTensor("extracted");
    Reject(()=>renderer.DrawPipeline(input with{Scene=scene with{Camera=scene.Camera with{Exposure=float.NaN}}}),"CAMERA_LIGHT_INVALID");
    Check(accepted.SequenceEqual(renderer.ReadPipelineTensor("extracted")),"rejected frame preserves accepted linear tensor");
    renderer.Dispose();resources=renderer.Resources();Check(resources.Live==0,"probe native resources released");return tensor;
}
var linear=new Texture2DAsset(2,2,pixels,filter:TextureFilter.Linear);
var nearest=new Texture2DAsset(2,2,pixels,filter:TextureFilter.Nearest);
var repeat=new Texture2DAsset(2,2,pixels,filter:TextureFilter.Linear,address:TextureAddress.Repeat);
var independent=new Texture2DAsset(2,2,pixels,TextureColorSpace.Srgb,new(TextureFilter.Linear,TextureFilter.Nearest,TextureMipFilter.None,TextureWrap.Clamp,TextureWrap.Repeat));
var baseline=Render(linear,new(.5f),0,ForwardMaterialBlend.AlphaBlend,out _);int offset=(32*64+32)*4;
foreach(var test in new[]{("Linear clamp",linear,new Vector2(.5f),ForwardMaterialBlend.AlphaBlend),("Nearest",nearest,new Vector2(.5f),ForwardMaterialBlend.AlphaBlend),("Linear repeat",repeat,new Vector2(1.1f,-.2f),ForwardMaterialBlend.AlphaBlend),("Additive Linear",linear,new Vector2(.5f),ForwardMaterialBlend.AlphaAdditive),("Independent sampler",independent,new Vector2(.5f),ForwardMaterialBlend.AlphaBlend)})
{
    var sampled=test.Item2.Sample(test.Item3);float coverage=sampled.W*.5f;var bg=new Vector3(baseline[offset],baseline[offset+1],baseline[offset+2]);
    var expected=new Vector4(new Vector3(sampled.X,sampled.Y,sampled.Z)*coverage+bg*(test.Item4==ForwardMaterialBlend.AlphaAdditive?1:1-coverage),1);
    var tensor=Render(test.Item2,test.Item3,.5f,test.Item4,out _);var actual=new Vector4(tensor[offset],tensor[offset+1],tensor[offset+2],tensor[offset+3]);
    float error=Vector4.Abs(actual-expected).AsSpanMax();
    Check(error<.002f,test.Item1+" GPU decode-before-filter and blend matches CPU");observations.Add((test.Item1,error,expected,actual));
}
Reject(()=>new ForwardRenderer(paths).Dispose(),"MATERIAL_SURFACE_HDR_REQUIRED");
using(var file=File.Create(Path.Combine(output,"report.json")))using(var w=new Utf8JsonWriter(file,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteStartArray("checks");foreach(string check in checks)w.WriteStringValue(check);w.WriteEndArray();w.WriteStartArray("samples");
    foreach(var o in observations){w.WriteStartObject();w.WriteString("name",o.Name);w.WriteNumber("maximumError",o.Error);foreach(var v in new[]{("expected",o.Expected),("actual",o.Actual)}){w.WriteStartArray(v.Item1);foreach(float n in new[]{v.Item2.X,v.Item2.Y,v.Item2.Z,v.Item2.W})w.WriteNumberValue(n);w.WriteEndArray();}w.WriteEndObject();}
    w.WriteEndArray();w.WriteEndObject();
}
Console.WriteLine("passed: "+checks.Count+" checks, "+observations.Count+" GPU samples");
static class VectorHelpers{public static float AsSpanMax(this Vector4 v)=>MathF.Max(MathF.Max(v.X,v.Y),MathF.Max(v.Z,v.W));}
