using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // A bounded comparison of one public Deferred composition. Each Cook owns the same
    // author declarations, while only the buffer-fetch wrapper differs.
    private static int VectorSamplingPerformanceRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders" or "--legacy-package")||!options.TryAdd(args[i],args[++i]))return 2;
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        var report=new VectorSamplingPerformanceReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        string? previous=Environment.GetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING");
        try
        {
            ScreenQualityCpu();
            if(options.TryGetValue("--legacy-package",out var legacy))
            {
                Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING",null);
                var retained=DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacy));
                Check("vector-previous-owned-load",retained.ColorPipeline is not null,"Previous scalar-buffer owned products load under the default vector wrapper without Cook or an environment override.");
            }
            var scalar=CookCase(true);
            var vector=CookCase(false);
            Check("vector-identical-author-ir",scalar.Declarations.SequenceEqual(vector.Declarations),"Every pass retains the same canonical IR, binding ABI and author-facing resource declarations.");
            Check("vector-four-frame-all-values",scalar.Snapshots.Count==4&&scalar.Snapshots.Zip(vector.Snapshots).All(pair=>
                pair.First.Count==pair.Second.Count&&pair.First.All(p=>pair.Second.TryGetValue(p.Key,out var bytes)&&p.Value.AsSpan().SequenceEqual(bytes))),
                "All readable Tensor outputs, all four History signals, Color, Depth and exact ID match complete raw bits over the same cold/warm moving-scene frames.");
            Check("vector-fewer-buffer-load-instructions",report.Cases[0].Instructions.Sum(s=>s.ScalarLoads+s.VectorLoads)>
                report.Cases[1].Instructions.Sum(s=>s.ScalarLoads+s.VectorLoads),"Compare actual storage-buffer OpLoad instructions in freshly cooked SPIR-V, rather than generated line count.");
            foreach(var item in report.Cases)
            {
                var fixture=new DeferredGuideFixture(report.BuildHash,true);
                var scene=fixture.Frame(4,.62f).ToForwardFrameInput();
                item.Performance=GpuSharingProbe.Performance(item.PackagePath,Path.Combine(output,item.Mode+"-1080p"),()=>scene,0,"screen",3);
            }
            Check("vector-all-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"All normal, restored and rejected candidate Renderers reclaim their tracked native allocations.");
            report.Status="passed";

            (List<string> Declarations,List<Dictionary<string,byte[]>> Snapshots) CookCase(bool scalarBuffers)
            {
                string mode=scalarBuffers?"scalar":"vector";
                Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING",scalarBuffers?"1":null);
                using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,mode+"-cook"));
                var material=cooker.CookMaterial(DeferredSurface()).Package;
                var paths=DeferredPaths(options["--shaders"],material);
                var settings=new RenderPipelineSettings(64,48,64,48);
                var effects=new RenderPipelineShaderPaths(Path.Combine(options["--shaders"],"effects.comp.spv"));
                var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);
                var item=new VectorSamplingPerformanceCase{Mode=mode};report.Cases.Add(item);
                var fixture=new DeferredGuideFixture(report.BuildHash);
                try
                {
                    var applied=job.TryApply(session,session.Revision,fixture.Frame(0),"world",settings,effects,c=>DeferredGuideCompose(c,_=>{}),DeferredGuideProfile);
                    if(applied.Application?.PreviousTeardown is{} old)report.Teardowns.Add(old);
                    Check("vector-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Public Deferred, guide, AO16, SSR16/4, spatial and four History composition applied.");
                    var plan=applied.Build!.RequirePlan();
                    var declarations=new List<string>();
                    foreach(var pass in plan.Inspect().Where(p=>p.ShaderCacheKey is not null))
                    {
                        var package=plan.ShaderPackage(pass.Id);
                        declarations.Add(pass.Id+":"+package.Program.IrSha256+":"+package.Manifest.BindingAbi);
                        item.Instructions.AddRange(VectorSamplingInstructions(package,pass.Id));
                    }
                    Check("vector-load-shape-"+mode,item.Instructions.Count>0&&item.Instructions.Sum(s=>s.ScalarLoads+s.VectorLoads)>0
                        &&item.Instructions.All(s=>scalarBuffers?s.VectorLoads==0:s.ScalarLoads==0),
                        "Buffer OpLoad result types are exact float32 scalars or exact float32x4 vectors for this wrapper.");
                    byte[] payload=job.SaveCurrent(session);item.PackagePath=Path.Combine(output,mode+".dpv");File.WriteAllBytes(item.PackagePath,payload);
                    item.PackageBytes=payload.Length;item.PayloadSha256=Hash(payload);item.CookCount=cooker.CookCount;
                    Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING",scalarBuffers?null:"1");
                    var owned=DevelopmentPipelinePackage.Load(payload);
                    Check("vector-owned-independent-mode-"+mode,owned.Deferred?.Guides is not null&&owned.ColorPipeline!.InspectHistory().Length==4,
                        "Owned load accepts the exact scalar/vector source and reflection even with the opposite Cook comparison switch.");
                    Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING",scalarBuffers?"1":null);
                    var snapshots=new List<Dictionary<string,byte[]>>();
                    using(var restored=owned.CreateRenderer())
                    {
                        try
                        {
                            var restoredFixture=new DeferredGuideFixture(report.BuildHash,true);
                            string[] outputs=owned.ColorPipeline!.Inspect().Select(p=>p.Output).Concat(["extracted","deferred-guide-buffer","scaled"]).Distinct(StringComparer.Ordinal).ToArray();
                            for(int frame=0;frame<4;frame++)
                            {
                                var scene=restoredFixture.Frame(frame,frame<2?.5f:frame==2?.58f:.62f);
                                _=restored.DrawComposition(scene,"world");
                                Check("vector-normal-transfer-zero-"+mode+"-"+frame,restored.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Only explicit diagnostics below copy retained images or values.");
                                var before=restored.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).ToArray();
                                var capture=restored.CapturePipelineDevelopment(scene.ToForwardFrameInput());
                                var values=new Dictionary<string,byte[]>(StringComparer.Ordinal){["color"]=capture.ColorRgba,["depth"]=MemoryMarshal.AsBytes(capture.Depth.AsSpan()).ToArray(),["ids"]=MemoryMarshal.AsBytes(capture.ObjectIds.AsSpan()).ToArray()};
                                foreach(string id in outputs)values.Add("tensor-"+id,MemoryMarshal.AsBytes(restored.ReadPipelineTensor(id).AsSpan()).ToArray());
                                foreach(var history in restored.InspectColorHistory())values.Add("history-"+history.Id,MemoryMarshal.AsBytes(restored.ReadColorHistory(history.Id).AsSpan()).ToArray());
                                Check("vector-diagnostics-nonadvance-"+mode+"-"+frame,before.SequenceEqual(restored.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer))),"Full diagnostics and retained Tensor/History reads preserve the completed frame.");
                                snapshots.Add(values);item.Frames.Add(new(frame,values.ToDictionary(p=>p.Key,p=>Hash(p.Value),StringComparer.Ordinal)));
                            }
                        }
                        finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
                    }
                    long revision=session.Revision;
                    var beforeHistory=session.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).ToArray();
                    var bad=job.TryApply(session,revision,fixture.Frame(5),"world",settings,effects,c=>{
                        var source=DeferredGuideSource(c);var b=new RenderShaderBuilder();var g=b.Graph;
                        g.RegisterNative(new("invalidCoordinate",ShaderValueType.Float2,ShaderSemantic.None,[],"float2(asfloat(2143289344),0)",[ShaderStage.Compute],[]));
                        return c.Color("invalid-sample",source.Color,b.Build("invalidFetch",g.SampleWhen(b.Color("source",source.Color,TextureFilter.Nearest),g.Call<ShaderFloat2>("invalidCoordinate"),g.Constant(0f),g.Constant(false),g.Constant(Vector4.One,ShaderSemantic.LinearColor))));
                    },DeferredGuideProfile);
                    if(bad.Application?.CandidateTeardown is{} failed)report.Teardowns.Add(failed);
                    Check("vector-disabled-nan-sample-rejected-"+mode,!bad.Applied&&session.Revision==revision&&beforeHistory.SequenceEqual(session.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer))),
                        "A disabled conditional fetch still rejects nonfinite coordinates and retains the accepted Renderer/History; "+string.Join(",",bad.Diagnostics.Select(d=>d.Code)));
                    return(declarations,snapshots);
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            }
        }
        catch(Exception error){report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING",previous);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,VectorSamplingPerformanceJson.Default.VectorSamplingPerformanceReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }

    private static IEnumerable<VectorSamplingInstructionCount> VectorSamplingInstructions(PostShaderPackage package,string pass)
    {
        var buffers=package.Program.Resources.Select((r,i)=>(Resource:r,Binding:(uint)(5+i))).Where(r=>r.Resource.Kind is "colorBuffer" or "storageBuffer").ToArray();
        if(buffers.Length==0)return [];
        byte[] bytes=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(package.PackagePath)!,"post.comp.spv"));
        var words=new uint[bytes.Length/4];for(int i=0;i<words.Length;i++)words[i]=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i*4,4));
        var types=new Dictionary<uint,int>();var bindings=new Dictionary<uint,uint>();var roots=new Dictionary<uint,uint>();var counts=new Dictionary<uint,(int Scalar,int Vector)>();
        for(int at=5;at<words.Length;)
        {
            int count=(int)(words[at]>>16),opcode=(int)(words[at]&65535);if(count<=0||at+count>words.Length)throw new RenderContractException("VERIFY_VECTOR_SPIRV");
            if(opcode==22&&words[at+2]==32)types[words[at+1]]=1;
            else if(opcode==23&&types.GetValueOrDefault(words[at+2])==1)types[words[at+1]]=(int)words[at+3];
            else if(opcode==71&&words[at+2]==33)bindings[words[at+1]]=words[at+3];
            else if(opcode==59)roots[words[at+2]]=words[at+2];
            else if(opcode is 65 or 66 or 67)roots[words[at+2]]=roots.GetValueOrDefault(words[at+3],words[at+3]);
            else if(opcode==61)
            {
                uint root=roots.GetValueOrDefault(words[at+3],words[at+3]);
                if(bindings.TryGetValue(root,out uint binding)&&buffers.Any(b=>b.Binding==binding))
                {
                    var value=counts.GetValueOrDefault(binding);int shape=types.GetValueOrDefault(words[at+1]);
                    if(shape==1)value.Scalar++;else if(shape==4)value.Vector++;else throw new RenderContractException("VERIFY_VECTOR_LOAD_TYPE");counts[binding]=value;
                }
            }
            at+=count;
        }
        return buffers.Select(b=>new VectorSamplingInstructionCount(pass,b.Resource.Name,b.Binding,counts.GetValueOrDefault(b.Binding).Scalar,counts.GetValueOrDefault(b.Binding).Vector)).ToArray();
    }
}

internal sealed record VectorSamplingInstructionCount(string PassId,string Resource,uint Binding,int ScalarLoads,int VectorLoads);
internal sealed record VectorSamplingFrameHashes(int Frame,Dictionary<string,string> Hashes);
internal sealed class VectorSamplingPerformanceCase
{
    public string Mode{get;set;}="";public string PackagePath{get;set;}="";public string PayloadSha256{get;set;}="";public int PackageBytes{get;set;}public int CookCount{get;set;}
    public List<VectorSamplingInstructionCount> Instructions{get;set;}=[];public List<VectorSamplingFrameHashes> Frames{get;set;}=[];public GpuPerformanceCase? Performance{get;set;}
}
internal sealed class VectorSamplingPerformanceReport
{
    public string Status{get;set;}="failed";public string? Failure{get;set;}public string Runtime{get;set;}="";public string BuildHash{get;set;}="";public int ProcessId{get;set;}
    public string Scope{get;set;}="Identical public Deferred/AO16/SSR16+4/spatial/4 History; scalar versus vector buffer loads; 4 complete cold/warm frame comparisons; 1080p actual Present, 2s warmup + 3s representative timing; no quality reduction or stable60 claim.";
    public List<VectorSamplingPerformanceCase> Cases{get;set;}=[];public List<ForwardNativeResources> Teardowns{get;set;}=[];public PipelineCheck[] Checks{get;set;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VectorSamplingPerformanceReport))]
internal partial class VectorSamplingPerformanceJson:JsonSerializerContext;
