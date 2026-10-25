using System.Globalization;
using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Simulation;

if (args.Length != 3) throw new Exception("Usage: PrimitiveSceneStarter shaders-directory new-output-directory material-package.json");
string shaders = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
if (Directory.Exists(output) || File.Exists(output)) throw new Exception("OUTPUT_EXISTS");
Directory.CreateDirectory(output);
Fix64 F(string value) => Fix64.Parse(value);
PhysicsVector3 P(long x, long y, long z) => new(x * Fix64.Scale, y * Fix64.Scale, z * Fix64.Scale);
EntityId E(int n) => EntityId.Parse("00000000-0000-0000-0000-" + n.ToString("D12"));
ForwardMaterial Material(string id, Vector4 color, float roughness) => new(id, color, .05f, roughness, [255,255,255,255], new string('0',64), "PrimitiveSceneStarter");
var healthId = ComponentId.Parse("20000000-0000-0000-0000-000000000001");
var valueId = FieldId.Parse("30000000-0000-0000-0000-000000000001");
var health = new EcsComponentSchema(healthId, "game.health", 1, [new(valueId, "value", EcsValueKind.Int64, EcsValue.FromInt64(100), 0, 100)]);
EcsEntityDefinition Entity(int id, string name) => new(E(id), name, [new(healthId, [new(valueId, EcsValue.FromInt64(100))])]);
var scene = PrimitiveScene.Create([
    new(Entity(1,"box"), PrimitiveFactory.Box("box",F("1"),F("1"),F("1")), Material("red",new(.8f,.12f,.045f,1),.4f), P(-2,3,0)),
    new(Entity(2,"sphere"), PrimitiveFactory.Sphere("sphere",F("0.5")), Material("blue",new(.06f,.32f,.9f,1),.25f), P(0,3,0)),
    new(Entity(3,"capsule"), PrimitiveFactory.Capsule("capsule",F("0.5"),F("2")), Material("green",new(.08f,.65f,.22f,1),.35f), P(2,3,0)),
    new(Entity(4,"floor"), PrimitiveFactory.Plane("floor",F("8"),F("6")), Material("floor",new(.35f,.4f,.46f,1),.7f), default,isStatic:true)
], new(P(0,-10,0), FrictionRaw:F("0.5").Raw), [health]);
var builder = new RenderSceneBuilder().AddCamera("main", Camera(new(5,4,8), new(0,1,0)));
using var binding = scene.Bind(builder,"primitives");
string hash = GameFormat.Hash("{}"); var identity = new ForwardBinding("primitive-starter",hash,"{}",hash,hash,0,1,1);
string Shader(string name) => Path.Combine(shaders,name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")) { MaterialPackage = MaterialShaderPackage.Load(args[2]) };
var renderer = new ForwardRenderer(paths); var records = new List<string>(); int nearPixels, farPixels;
try
{
    byte[] initial = scene.Session.Save();
    for (int i=0; i<400; i++) scene.Session.Step(); binding.Synchronize();
    var near = Draw("near",new(5,3.5f,7),new(0,.8f,0)); nearPixels = near.ObjectIds.Count(i=>i!=0);
    var far = Draw("far",new(10,8,16),new(0,.8f,0)); farPixels = far.ObjectIds.Count(i=>i!=0);
    _ = Draw("capsule-close",new(3.7f,2,3.4f),new(2,1,0));
    if (nearPixels <= farPixels || farPixels == 0 || Enumerable.Range(1,4).Any(id=>!near.ObjectIds.Contains((uint)id)))
        throw new Exception("GPU_PRIMITIVE_NOT_VISIBLE");
    for (int i=0; i<12; i++)
    {
        float t=i/11f; _ = Draw("travel-"+i.ToString("D2"),new(5+5*t,3.5f+4.5f*t,7+9*t),new(0,.8f,0));
    }
    scene.Session.Restore(initial);
    for (int i=0; i<16; i++)
    {
        binding.Synchronize(); _ = Draw("fall-"+i.ToString("D2"),new(5,4,8),new(0,1,0));
        for(int step=0;step<24;step++) scene.Session.Step();
    }
    File.WriteAllBytes(Path.Combine(output,"final-session.bin"),scene.Session.Save());
}
finally { renderer.Dispose(); }
var resources=renderer.Resources();
if(resources.Live!=0||resources.AllocationBytes!=0)throw new Exception("GPU_RESOURCE_RETAINED");
File.WriteAllText(Path.Combine(output,"gpu.json"),"{\"status\":\"passed\",\"origin\":\"vulkan-gpu-attachment-readback\",\"width\":256,\"height\":256,\"frames\":31,\"nearPixels\":"
    +nearPixels+",\"farPixels\":"+farPixels+",\"created\":"+resources.Created+",\"destroyed\":"+resources.Destroyed+",\"allocationBytes\":0,\"captures\":["+string.Join(',',records)+"]}");
Console.WriteLine($"GPU primitive scene: 31 frames, near {nearPixels} / far {farPixels} pixels, {resources.Created}/{resources.Destroyed} native resources released.");
ForwardCamera Camera(Vector3 eye,Vector3 target)=>ForwardCamera.Create(eye,target,new(5,7,4),Vector3.Zero) with {Ambient=.35f};
ForwardFrameCapture Draw(string label,Vector3 eye,Vector3 target)
{
    string sessionHash=GameFormat.Hash(scene.Session.Save());
    string state="{\"sessionSha256\":\""+sessionHash+"\",\"tick\":"+scene.Session.Tick+"}";
    builder.SetCamera("main",Camera(eye,target));
    var frame=builder.BuildFrame(identity with { CanonicalState=state,StateSha256=GameFormat.Hash(state),Tick=checked((int)scene.Session.Tick) },"main",shadowEnabled:false);
    var capture=renderer.Capture(frame.ToForwardFrameInput()); Png.Write(Path.Combine(output,label+".png"),capture.ColorRgba,capture.Width,capture.Height);
    var document=RenderSceneDocument.FromScene(frame.ToForwardFrameInput().Scene);
    if(label=="near")File.WriteAllText(Path.Combine(output,"render-scene.json"),document.CanonicalJson);
    records.Add("{\"name\":\""+label+"\",\"tick\":"+scene.Session.Tick+",\"sessionSha256\":\""+sessionHash+"\",\"sceneSha256\":\""+document.Sha256
        +"\",\"rgbaSha256\":\""+GameFormat.Hash(capture.ColorRgba)+"\",\"eye\":["+eye.X.ToString("R",CultureInfo.InvariantCulture)+","+eye.Y.ToString("R",CultureInfo.InvariantCulture)+","+eye.Z.ToString("R",CultureInfo.InvariantCulture)+"]}");
    return capture;
}
