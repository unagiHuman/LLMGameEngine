using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using SdkExamples;

// scene-windowで生成後、このProgram.csとstate-checkpoint/StateCheckpoint.csをゲームへコピーする。
if(args.Length is not(2 or 4))throw new ArgumentException("SDK shaders、新規出力先、任意の --restore archive を指定してください。");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
Engine.Gameplay.GameFormat.NewDirectory(output);
const long inputBytes=8L*1024*1024;
string S(string name)=>Path.Combine(shaders,name);
var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"))
    {MaterialPackage=MaterialShaderPackage.Load(S("material-default/package.json"))};
var settings=new RenderPipelineSettings(16,16,16,16);
var effects=new RenderPipelineShaderPaths(S("effects.comp.spv"));
var state=new StateCheckpoint();
state.Step(true,false);
ColorPipelinePlan Plan(RenderResourceProfile profile)
{
    var b=new ColorPipelineBuilder(profile);
    if(profile==RenderResourceProfile.DeviceBudget)b.UseDeviceBudget(new(nativeBytes:256L*1024*1024,inputBytes:inputBytes));
    RenderColor last=b.SceneColor;
    // 独立した小さい組込Pass。ShaderのCookもエンジンSourceも不要。
    for(int i=0;i<130;i++)last=b.Bloom("branch"+i,b.SceneColor);
    return b.Build(b.ToneMap("tone",last));
}
ColorPipelinePlan plan;
ForwardRenderer renderer;
if(args.Length==4)
{
    if(args[2]!="--restore")throw new ArgumentException("--restoreを指定してください。");
    var package=RenderPipelineArchive.Load(RenderPipelineArchive.Read(args[3],inputBytes),inputBytes);
    plan=package.ColorPipeline!;renderer=package.CreateRenderer();
}
else
{
    try{_=Plan(RenderResourceProfile.ExtendedGeometry);throw new Exception("旧presetが過大な構成を受理しました。");}
    catch(RenderContractException){}
    plan=Plan(RenderResourceProfile.DeviceBudget);
    var archive=DevelopmentPipelinePackage.Create(paths.MaterialPackage!,null,settings,paths,effects.EffectsCompute,plan);
    File.WriteAllBytes(Path.Combine(output,"pipeline.dpv"),archive);
    renderer=new(paths,settings,effects with{ColorPipeline=plan});
}
int resources=0,passes=0;string hash="";RenderRuntimeBudgetInspection? budget=null;
try
{
    var frame=renderer.CapturePipeline(state.BuildFrame());
    resources=frame.Graph.Resources.Length;passes=frame.Graph.Passes.Length;
    if(resources<=128)throw new Exception("128資源超の構成になっていません。");
    hash=Convert.ToHexStringLower(SHA256.HashData(frame.ColorRgba));
    File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);
    var support=RenderBudgetSupport.Query(renderer);budget=support.Ownership;
    if(support.DeviceLimits.MaxBoundDescriptorSets<1||budget.ApplicationLimitBytes!=256L*1024*1024)throw new Exception("予算取得に失敗しました。");
}
finally{renderer.Dispose();}
var released=renderer.Resources();
if(released.Live!=0||released.AllocationBytes!=0)throw new Exception("GPU資源が未回収です。");
using var stream=File.Create(Path.Combine(output,"report.json"));using var w=new Utf8JsonWriter(stream,new(){Indented=true});
w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("resources",resources);w.WriteNumber("passes",passes);
w.WriteNumber("nativeBytes",budget!.NativeAllocationBytes);w.WriteNumber("nativeBudget",budget.ApplicationLimitBytes!.Value);
w.WriteString("colorSha256",hash);w.WriteNumber("live",released.Live);w.WriteNumber("allocationBytes",released.AllocationBytes);w.WriteEndObject();
