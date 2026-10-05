using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal sealed record PipelineMemoryCheck(string Name,bool Passed,string Detail);
internal sealed record PipelineMemoryTensor(string Id,int Floats,string Sha256,ForwardReadbackObservation Readback);
internal sealed record PipelineMemorySession(string Case,string Allocation,bool Completed,string? Device,
    string? ColorSha256,int Captures,int NonHostVisibleTensorSources,GpuProfileMemory[] BeforeTensorReadback,
    GpuProfileMemory[] AfterTensorReadback,PipelineMemoryTensor[] Tensors,ForwardNativeResources? Resources,
    bool DeviceDestroyed,int? DeviceWaitIdleResult);
internal sealed class PipelineMemoryReport
{
    public string Status {get;set;}="failed";
    public string? Failure {get;set;}
    public string Runtime {get;set;}=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
    public int ProcessId {get;set;}=Environment.ProcessId;
    public string? HostSha256 {get;set;}
    public string? ModelSha256 {get;set;}
    public bool Neural {get;set;}
    public string Scope {get;set;}="Windows x64 direct Vulkan Pipeline memory roles. Exact RGBA8 and f32 tensor bits versus profiling-only host-visible reference; full explicit staged tensor export, three captures per session, normal Dispose. No payload/schema change, performance target, physical Present, whole legacy regression or other Target certification.";
    public List<PipelineMemoryCheck> Checks {get;set;}=[];
    public List<PipelineMemorySession> Sessions {get;set;}=[];
    public Dictionary<string,string> ShaderSha256 {get;set;}=new(StringComparer.Ordinal);
}

internal static class PipelineMemoryProbe
{
    private sealed record Snapshot(byte[] Color,Dictionary<string,byte[]> Tensors);
    private static readonly string[] CpuRoles=["frame-uniform","frame-instances","frame-ui","frame-readback","pipeline-ui","pipeline-readback"];
    private static bool Flag(GpuProfileMemory memory,string flag)=>memory.Properties.Split(',',StringSplitOptions.TrimEntries).Contains(flag,StringComparer.Ordinal);
    private static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static int Run(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++){if(i+1>=args.Length||args[i] is not("--output" or "--shaders" or "--model" or "--post")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineMemoryReport{Neural=options.ContainsKey("--model")};
        string? oldDirectory=Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY"),oldLegacy=Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS"),oldLocal=Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS");
        void Check(string name,bool passed,string detail=""){report.Checks.Add(new(name,passed,detail));if(!passed)throw new RenderContractException("PIPELINE_MEMORY_"+name);}
        try
        {
            report.HostSha256=Hash(File.ReadAllBytes(Environment.ProcessPath??throw new IOException("HOST_PATH")));
            string shaders=Path.GetFullPath(options["--shaders"]);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"),Path.Combine(shaders,"neural.comp.spv"));
            foreach(string name in new[]{"forward.vert.spv","hdr.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","effects.comp.spv"})report.ShaderSha256.Add(name,Hash(File.ReadAllBytes(Path.Combine(shaders,name))));
            if(options.TryGetValue("--post",out string? post))effects=effects with{AuthoredPost=PostShaderPackage.Load(post)};
            FsrcnnModel? model=options.TryGetValue("--model",out string? modelPath)?FsrcnnModel.Load(modelPath):null;
            if(model is not null){report.ModelSha256=model.WeightSha256;report.ShaderSha256.Add("neural.comp.spv",Hash(File.ReadAllBytes(effects.NeuralCompute!)));}
            var settings=new RenderPipelineSettings(32,24,64,48,true,1,.35f,1.1f,1.05f,.9f,true);
            var input=PipelineDemoScene.Create(new string('a',64),.4f) with{Ui=[new(.01f,.01f,.2f,.08f,new(.05f,.8f,.2f,1))]};
            Compare("hdr-bloom-fxaa",null);
            if(model is not null)Compare("neural-bloom-fxaa",model);
            report.Status="passed";

            void Compare(string name,FsrcnnModel? selected)
            {
                var production=CaptureSession(name,false,selected);var reference=CaptureSession(name,true,selected);
                Check(name+"-exact-color",production.Color.AsSpan().SequenceEqual(reference.Color),"Byte-for-byte final GPU RGBA8; same scene/settings/shaders, allocation policy is the only renderer difference.");
                Check(name+"-exact-all-tensor-bits",production.Tensors.Count==reference.Tensors.Count&&production.Tensors.All(pair=>reference.Tensors.TryGetValue(pair.Key,out var other)&&pair.Value.AsSpan().SequenceEqual(other)),"All readable intermediate tensors compared as raw f32 bytes, including every trained layer when selected.");
            }
            Snapshot CaptureSession(string name,bool legacy,FsrcnnModel? selected)
            {
                Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",legacy?Path.Combine(output,"reference-profile"):null);
                Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS",legacy?"1":null);
                Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS",null);
                ForwardRenderer? renderer=null;GpuProfileMemory[] before=[],after=[];var tensorRecords=new List<PipelineMemoryTensor>();byte[] color=[];var tensors=new Dictionary<string,byte[]>(StringComparer.Ordinal);int captures=0,nonHost=0;bool completed=false;string? device=null;
                string prefix=name+"-"+(legacy?"host-reference":"device-local");
                try
                {
                    renderer=new(paths,settings,effects,selected);device=renderer.DeviceInfo.Name;
                    var frame=renderer.CapturePipeline(input);captures++;
                    Check(prefix+"-frame",frame.Binding==input.Binding&&frame.ColorRgba.Length==64*48*4&&frame.Resources.SubmittedSerial==frame.Resources.CompletedSerial&&frame.ModelHash==selected?.WeightSha256);
                    color=frame.ColorRgba.ToArray();before=renderer.PipelineMemoryObservation();
                    Check(prefix+"-staging-lazy",before.All(m=>m.Resource!="tensor-readback")&&renderer.LastPipelineTensorReadbackObservation() is null);
                    var ids=new List<string>{"extracted","bloom","tone","fxaa"};if(selected is not null){ids.Add("neural-y");ids.AddRange(selected.Layers.Select(layer=>"neural-conv"+(layer.Index+1)));}ids.Add("scaled");
                    var gpuIds=ids.Append("packed").ToHashSet(StringComparer.Ordinal);
                    Check(prefix+"-gpu-output-memory",before.Where(m=>gpuIds.Contains(m.Resource)).Count()==gpuIds.Count&&before.Where(m=>gpuIds.Contains(m.Resource)).All(m=>legacy?Flag(m,"HostVisibleBit")&&Flag(m,"HostCoherentBit"):Flag(m,"DeviceLocalBit")),"GPU storage uses DEVICE_LOCAL by default; only explicit profiling reference requests CPU-mapped storage.");
                    string[] cpu=selected is null?CpuRoles:[..CpuRoles,"neural-weights"];
                    Check(prefix+"-cpu-upload-readback-memory",cpu.All(id=>before.Any(m=>m.Resource==id&&Flag(m,"HostVisibleBit")&&Flag(m,"HostCoherentBit"))),"CPU upload/readback roles remain mapped/coherent, separate from shader outputs.");
                    foreach(string id in ids)
                    {
                        float[] values=renderer.ReadPipelineTensor(id);byte[] raw=MemoryMarshal.AsBytes(values.AsSpan()).ToArray();var observation=renderer.LastPipelineTensorReadbackObservation()??throw new RenderContractException("PIPELINE_MEMORY_TENSOR_OBSERVATION");
                        var source=before.Single(m=>m.Resource==id);var staging=renderer.PipelineMemoryObservation().Single(m=>m.Resource=="tensor-readback");if(!Flag(source,"HostVisibleBit"))nonHost++;
                        Check(prefix+"-full-staged-"+id,raw.Length>0&&(ulong)raw.Length==source.Bytes&&values.All(float.IsFinite)&&observation.Copies is[{BufferOffset:0} copy]&&copy.ResourceId==id&&copy.Bytes==source.Bytes&&observation.HostMappedBytes==source.Bytes&&observation.SubmittedSerial==observation.CompletedSerial&&observation.SubmittedSerial>frame.Resources.SubmittedSerial&&staging.Bytes>=source.Bytes&&Flag(staging,"HostVisibleBit")&&Flag(staging,"HostCoherentBit"));
                        tensors.Add(id,raw);tensorRecords.Add(new(id,values.Length,Hash(raw),observation));
                    }
                    Check(prefix+"-nontrivial-hdr",MemoryMarshal.Cast<byte,float>(tensors["extracted"]).ToArray().Any(v=>v>1),"The scene exercises unclipped HDR rather than an empty output.");
                    after=renderer.PipelineMemoryObservation();long stagingCreated=renderer.Resources().Created;
                    for(int repeat=0;repeat<2;repeat++)
                    {
                        var repeated=renderer.CapturePipeline(input);captures++;
                        bool exact=repeated.ColorRgba.AsSpan().SequenceEqual(color);
                        foreach(string id in ids)exact&=MemoryMarshal.AsBytes(renderer.ReadPipelineTensor(id).AsSpan()).SequenceEqual(tensors[id]);
                        Check(prefix+"-repeat-"+repeat,exact&&renderer.Resources().Created==stagingCreated,"Repeated frame and full tensor exports reuse staging capacity without native allocation growth.");
                    }
                    var exposed=renderer.LastPipelineTensorReadbackObservation()!;exposed.Copies[0]=new("mutated",0,0);
                    Check(prefix+"-readback-observation-owned",renderer.LastPipelineTensorReadbackObservation()!.Copies[0].ResourceId==ids[^1]);
                    File.WriteAllBytes(Path.Combine(output,prefix+".rgba"),color);completed=true;return new(color,tensors);
                }
                finally
                {
                    ForwardNativeResources? resources=null;bool destroyed=false;int? idle=null;
                    if(renderer is not null){renderer.Dispose();resources=renderer.Resources();var observation=renderer.DevelopmentObservation();destroyed=observation.DeviceDestroyed;idle=observation.DeviceWaitIdleResult;}
                    report.Sessions.Add(new(name,legacy?"host-reference":"device-local",completed,device,color.Length==0?null:Hash(color),captures,nonHost,before,after,tensorRecords.ToArray(),resources,destroyed,idle));
                    if(renderer is not null)Check(prefix+"-dispose",resources is{Live:0,AllocationBytes:0,Poisoned:false}&&resources.Created==resources.Destroyed&&destroyed&&idle==0);
                }
            }
        }
        catch(Exception error){report.Failure=error.GetType().Name+":"+error.Message;}
        finally{Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",oldDirectory);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS",oldLegacy);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS",oldLocal);}
        string json=JsonSerializer.Serialize(report,PipelineMemoryJson.Default.PipelineMemoryReport);File.WriteAllText(Path.Combine(output,"report.json"),json+"\n",new UTF8Encoding(false));Console.WriteLine(json);return report.Status=="passed"?0:1;
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PipelineMemoryReport))]
internal partial class PipelineMemoryJson:JsonSerializerContext;
