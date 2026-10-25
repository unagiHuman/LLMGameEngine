using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if(args[0]=="cube-contract")
{
    var plan=WebGpuCubeRecipe.Build();var supported=RenderTargetSupport.Check(plan,"windows").CanExecute;if(!supported)throw new Exception("Common Cube Windows contract is not executable");
    using var file=File.Create(args[1]);using var json=new Utf8JsonWriter(file);json.WriteStartObject();json.WriteString("status","passed");json.WriteBoolean("windowsCanExecute",supported);json.WriteString("planSha256",plan.Sha256);json.WriteString("scope","Exact common Cube target predicate corrected in CubeProbe; actual SSGI Cube execution is covered separately.");json.WriteEndObject();return;
}
if(args[0]=="capacity")
{
    var cap=RenderAuthoringPlanJson.Load(args[1]).InspectPasses().Single(p=>p.Id=="gi-offscreen").Program!;
    using var cook=new ShaderDevelopmentCooker(args[2],args[3]);var product=cook.Cook(cap,RenderShaderKind.Compute);
    long bytes=Directory.GetFiles(args[3],"*.spv",SearchOption.AllDirectories).Select(p=>new FileInfo(p).Length).Max();if(bytes>1048576)throw new Exception("Capacity shader exceeds unchanged 1 MiB budget");
    using var file=File.Create(args[4]);using var json=new Utf8JsonWriter(file);json.WriteStartObject();json.WriteString("status","passed");json.WriteNumber("triangles",96);json.WriteNumber("rays",32);json.WriteNumber("nodes",cap.Nodes.Length);json.WriteNumber("nativeFunctions",cap.NativeFunctions.Length);json.WriteNumber("spirvBytes",bytes);json.WriteString("irSha256",product.Package.Manifest.IrSha256);json.WriteString("scope","Maximum authoring configuration and actual SPIR-V Cook; finite GPU demo uses 24 triangles / 8 rays.");json.WriteEndObject();return;
}
if(args[0]=="legacy")
{
    var expected=RenderAuthoringPlanJson.Load(args[1]);var actual=Legacy.SurfaceRecipe.Plan();if(actual.Sha256!=expected.Sha256)throw new Exception("Legacy sphere fallback graph changed");
    using var file=File.Create(args[2]);using var json=new Utf8JsonWriter(file);json.WriteStartObject();json.WriteString("status","passed");json.WriteString("expectedSha256",expected.Sha256);json.WriteString("actualSha256",actual.Sha256);json.WriteString("scope","Old importance preset authored against the new SDK DLL; complete sphere fallback graph unchanged.");json.WriteEndObject();return;
}
// Focused public-API fixture: fixed receiver normal makes preconvolved Cube sampling independently observable.
if(args[0]=="export")
{
    var output=args[1];Directory.CreateDirectory(output);
    foreach(var encoding in Enum.GetValues<ScreenGiProbeEncoding>())
    {
        var b=new RenderAuthoringBuilder();b.Shadow(Generated.SurfaceGame.SurfaceRecipe.Shadow());
        b.MaterialProgram("surface",Generated.SurfaceGame.SurfaceRecipe.Fragment());b.MaterialProgram("emitter",Generated.SurfaceGame.SurfaceRecipe.EmitterFragment());
        var surface=b.GBuffer("surface",RenderGBufferLayout.StandardHalf);
        var light=b.GBufferLightingBound("lighting",surface,Generated.SurfaceGame.SurfaceRecipe.LightingProgram(),Generated.SurfaceGame.SurfaceRecipe.LightingBinding());
        Vector3[] colors=[new(1,0,0),new(0,0,1),new(0,1,0),new(0,0,1),new(1,1,0),new(0,1,1)];
        var cube=new TextureCubeAsset(1,colors.Select(v=>new[]{v.X,v.Y,v.Z,1f}).ToArray());
        var scene=new ScreenGiMeshScene([],new(Vector3.Zero,40,cube,encoding));var fallback=scene.CreateFallback(b);
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv",ShaderSemantic.None);
        var n=g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal);
        var receiver=new ShaderViewSurface(g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),g.Constant(1f),g.Constant(1f),g.Constant(true));
        var signal=fallback.Builder(new(g,receiver,n,n,uv,g.Constant(0f),8,.15f));
        var buffer=b.StorageBuffer("probe-proof",new(8,8));b.Compute("probe-proof",g.Build("probeProof",signal),buffer,uniforms:fallback.Uniforms,samples:fallback.Samples);
        var q=new ShaderGraphBuilder();var value=q.Sample(q.StorageBuffer("signal"),q.Input<ShaderFloat2>("uv",ShaderSemantic.None),q.Constant(0f));
        q.EnsureNative(new("proofColour",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("v",ShaderValueType.Float4,ShaderSemantic.None)],"v",[ShaderStage.Compute],["float32"]));
        var color=b.Shader("proof",light,q.Build("proofOutput",q.Call<ShaderFloat4>("proofColour",null,ShaderValue.From(value))),samples:new Dictionary<string,RenderAuthoringSample>{{"signal",RenderAuthoringSample.Buffer(buffer,TextureFilter.Nearest)}});
        var plan=b.Build(b.ToneMap("tone",color));
        var path=Path.Combine(output,encoding.ToString());Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"plan.json"),plan.CanonicalJson);
        var demo=new Generated.SurfaceGame.SceneDemo();var input=demo.Input(demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0));
        File.WriteAllText(Path.Combine(path,"scene.json"),RenderSceneDocument.FromScene(input.Scene,shadowEnabled:true,shadowSceneId:Generated.SurfaceGame.SurfaceRecipe.SceneId).CanonicalJson);
    }
    return;
}
if(args[0]=="device")
{
    using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateGpuPresentationRenderer();using var deviceStream=File.Create(args[2]);using var w=new Utf8JsonWriter(deviceStream);w.WriteStartObject();w.WriteString("name",renderer.DeviceInfo.Name);w.WriteNumber("vendorId",renderer.DeviceInfo.VendorId);w.WriteNumber("deviceId",renderer.DeviceInfo.DeviceId);w.WriteNumber("driverVersionRaw",renderer.DeviceInfo.DriverVersionRaw);w.WriteString("scope","Actual accepted CoreCLR SDK game Cook DPV, instantiated after exclusive drawing tests with the same default adapter selection.");w.WriteEndObject();return;
}
if(args[0]!="native")throw new ArgumentException("export, device or native");
var root=args[1];var checks=new List<string>();void Check(bool ok,string message){if(!ok)throw new Exception(message);checks.Add(message);}
var demo2=new Generated.SurfaceGame.SceneDemo();var frame=demo2.Input(demo2.Frame(new(6,4,8),-.55f,-.3f,16f/9,0));
float[]? previousDepth=null;uint[]? previousIds=null;var signals=new Dictionary<ScreenGiProbeEncoding,float[]>();
foreach(var encoding in Enum.GetValues<ScreenGiProbeEncoding>())
{
    var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(root,encoding.ToString(),"cooked/native/surface.dpv"))).CreateRenderer();
    try{
        var image=renderer.CapturePipelineDevelopment(frame);signals[encoding]=renderer.ReadPipelineTensor("user-buffer-probe-proof");
        if(previousDepth is not null)Check(previousDepth.SequenceEqual(image.Depth)&&previousIds!.SequenceEqual(image.ObjectIds),"probe encoding preserves exact Depth and ID");
        previousDepth=image.Depth;previousIds=image.ObjectIds;
    }finally{renderer.Dispose();}
    Check(renderer.Resources().Live==0,encoding+" renderer releases GPU resources");
}
var diffuse=signals[ScreenGiProbeEncoding.DiffuseIrradianceOverPi];var radiance=signals[ScreenGiProbeEncoding.Radiance];float maximumError=0;int covered=0;
for(int i=0;i<diffuse.Length;i+=4){if(diffuse[i+3]>0)covered++;maximumError=Math.Max(maximumError,Math.Max(Math.Abs(diffuse[i]),Math.Max(Math.Abs(diffuse[i+2]),Math.Abs(diffuse[i+1]-diffuse[i+3]))));}
Check(covered>0&&maximumError<1e-6f,"normal +Y samples green irradiance/pi exactly once times offscreen coverage");
Check(radiance.Where((v,i)=>i%4 is 0 or 2).Any(v=>v>0),"radiance encoding samples ray directions rather than the fixed normal");
using var stream=File.Create(Path.Combine(root,"native.json"));using var writer=new Utf8JsonWriter(stream);writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("coveredPixels",covered);writer.WriteNumber("maximumError",maximumError);writer.WriteStartArray("checks");foreach(var c in checks)writer.WriteStringValue(c);writer.WriteEndArray();writer.WriteEndObject();
