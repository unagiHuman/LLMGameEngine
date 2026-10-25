using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

if(args.Length!=2)throw new ArgumentException("SDK root, new output directory");
string sdk=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
if(Directory.Exists(output))throw new IOException("Output exists");Directory.CreateDirectory(output);
var checks=new List<string>();
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
void Reject(Action action,string name){bool refused=false;try{action();}catch(ShaderBuildException){refused=true;}Check(refused,name);}
var nearest=new ShaderGraphBuilder();var nearestMap=nearest.ShadowMap2D("sun");
Reject(()=>nearest.ShadowVisibility(nearestMap,nearest.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),nearest.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal)),"nearest filter rejects receiver-plane overload");
var bad=new ShaderGraphBuilder();var badMap=bad.ShadowMap2D("sun",RenderShadowFilter.Interpolated);
Reject(()=>{var v=bad.ShadowVisibility(badMap,bad.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),bad.Constant(Vector3.UnitY));bad.Build("badNormal",bad.Scale(bad.Constant(Vector4.One),v));},"normal requires WorldNormal semantic");
var foreign=new ShaderGraphBuilder();
Reject(()=>bad.ShadowVisibility(badMap,bad.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),foreign.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal)),"normal expression has graph ownership");
var gb=new ShaderGraphBuilder();var buffer=gb.GBufferSurface();
Reject(()=>foreign.GeometricNormal(buffer),"G-buffer geometric normal has resource ownership");
Check(MaterialShaderAuthoring.ShadowMetadata(new("single","scene",RenderLight.Directional("sun",-Vector3.UnitZ,Vector3.One,1,true),Matrix4x4.Identity,32)).Length==80,"single-map uniform ABI remains 80 bytes");
using var cook=new WebGpuShaderCooker(Path.Combine(sdk,"tools/surface-cook/root/.tools/slang-2026.19/bin/slangc.exe"),Path.Combine(output,"cache"));
foreach(bool cascade in new[]{false,true})foreach(bool compute in new[]{false,true})for(int mode=0;mode<3;mode++)
{
    string name=(cascade?"cascades":"single")+"-"+(compute?"compute":"color")+"-"+new[]{"legacy","receiver","mixed"}[mode];
    var sun=RenderLight.Directional("sun",-Vector3.UnitZ,Vector3.One,1,true);
    var declaration=cascade?new RenderDirectionalShadow("map","scene",sun,Matrix4x4.Identity,[new("near",Matrix4x4.Identity,32,0,1),new("far",Matrix4x4.Identity,16,1,3)],.1f,RenderShadowFilter.Interpolated)
        :new RenderDirectionalShadow("map","scene",sun,Matrix4x4.Identity,32,filter:RenderShadowFilter.Interpolated);
    var g=new ShaderGraphBuilder();var map=cascade?g.ShadowCascades2D("sun",RenderShadowFilter.Interpolated):g.ShadowMap2D("sun",RenderShadowFilter.Interpolated);
    var point=g.Constant(new Vector3(.1f,.2f,.3f),ShaderSemantic.WorldPosition);var normal=g.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal);
    var visibility=mode==0?g.ShadowVisibility(map,point):g.ShadowVisibility(map,point,normal);
    if(mode==2)visibility=g.Scale(g.Add(visibility,g.ShadowVisibility(map,point)),g.Constant(.5f));
    var shader=g.Build("receiverPlane",g.Compose(g.Scale(g.Constant(Vector3.One,compute?ShaderSemantic.None:ShaderSemantic.LinearColor),visibility),g.Constant(1f)));
    var b=new RenderAuthoringBuilder();var owned=b.Shadow(declaration);var samples=new Dictionary<string,RenderAuthoringSample>{{"sun",RenderAuthoringSample.Shadow(owned)}};
    RenderAuthoringColor color=b.SceneColor;
    if(compute)b.Compute("sample",shader,b.StorageBuffer("result",new(16,16)),samples:samples);
    else color=b.Shader("sample",color,shader,samples:samples);
    var plan=b.Build(b.ToneMap("tone",color));var pass=plan.InspectPasses().Single(p=>p.Id=="sample");
    var result=await cook.CookAuthoringProgramAsync(pass);
    Check(result.Wgsl.Length>100&&result.Wgsl.Contains("texture_2d_array"),name+" cooks through shared Shadow array lowering");
    File.WriteAllText(Path.Combine(output,name+".wgsl"),result.Wgsl);
}
using var file=File.Create(Path.Combine(output,"report.json"));using var w=new Utf8JsonWriter(file);
w.WriteStartObject();w.WriteString("status","passed");w.WriteStartArray("checks");foreach(string check in checks)w.WriteStringValue(check);w.WriteEndArray();w.WriteEndObject();
Console.WriteLine($"{checks.Count} receiver-plane API / Web Cook checks passed");
