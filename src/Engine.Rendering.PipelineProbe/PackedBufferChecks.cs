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
    private static RenderShaderDefinition PackedBufferData(bool invalidDiscarded=false)
    {
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;var uv=g.Input<ShaderFloat2>("uv");
        g.RegisterNative(new("packedNumericValue",ShaderValueType.Float4,ShaderSemantic.None,[new("coord",ShaderValueType.Float2)],
            invalidDiscarded?"float4(coord.x*4.0-2.0,coord.y*8.0-4.0,coord.x+coord.y,asfloat(2143289344))":"float4(coord.x*4.0-2.0,coord.y*8.0-4.0,coord.x+coord.y,-0.25)",[ShaderStage.Compute],[]));
        return shader.Build("packedNumericData",g.Call<ShaderFloat4>("packedNumericValue",null,ShaderValue.From(uv)));
    }
    private static RenderColor PackedBufferCompose(RenderAuthoringComposer c,bool packed,bool invalidDiscarded=false)
    {
        // The comparison owns several distinct products; choose the existing compressed
        // Extended closure for both modes instead of raising the legacy DPV2 budget.
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);
        var scene=c.Forward("geometry","main-scene","main-view");RenderStorageBuffer? scalar=null,pair=null;
        foreach(int channels in new[]{1,2,4})
        {
            var data=c.Resources.StorageBuffer("data-"+channels,RenderBufferExtent.Render,format:packed?(RenderBufferFormat)channels:RenderBufferFormat.Rgba32Float);
            c.Compute("write-"+channels,data,PackedBufferData(invalidDiscarded&&channels==1));
            var sampled=c.Resources.StorageBuffer("sample-"+channels,RenderBufferExtent.Render);
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;
            c.Compute("sample-"+channels,sampled,shader.Build("packedNumericSample"+channels,g.Sample(shader.Buffer("source",data,TextureFilter.Nearest),g.Input<ShaderFloat2>("uv"),g.Constant(0f))));
            if(channels==1)scalar=data;if(channels==2)pair=data;
        }
        var copied=c.Resources.StorageBuffer("copied",RenderBufferExtent.Render,format:scalar!.Format);c.Resources.Copy("copy",scalar,copied);
        var copySample=c.Resources.StorageBuffer("copy-sampled",RenderBufferExtent.Render);var copyShader=new RenderShaderBuilder(RenderShaderKind.Compute);var copyGraph=copyShader.Graph;
        c.Compute("sample-copy",copySample,copyShader.Build("packedCopySample",copyGraph.Sample(copyShader.Buffer("source",copied,TextureFilter.Nearest),copyGraph.Input<ShaderFloat2>("uv"),copyGraph.Constant(0f))));
        var color=new RenderShaderBuilder();var cg=color.Graph;var value=cg.Sample(color.Buffer("pair",pair!,TextureFilter.Nearest),cg.Input<ShaderFloat2>("uv"),cg.Constant(0f));
        cg.RegisterNative(new("packedNumericDisplay",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("record",ShaderValueType.Float4)],"float4(0.4+record.x*0.05,0.5+record.y*0.05,0.2,1.0)",[ShaderStage.Compute],[]));
        var output=c.Color("display",scene.Color,color.Build("packedDisplay",cg.Call<ShaderFloat4>("packedNumericDisplay",null,ShaderValue.From(value))));
        var history=c.Resources.History("trail");c.Resources.StoreHistory(history,output);return output;
    }
    private static int PackedBufferRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false,present=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}if(args[i]=="--present"){gpu=present=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PackedBufferReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            var retained=job.Build(c=>PackedBufferCompose(c,false),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            var packed=job.Build(c=>PackedBufferCompose(c,true),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            Check("packed-public-build",retained.Succeeded&&packed.Succeeded,string.Join(",",retained.Diagnostics.Concat(packed.Diagnostics).Select(d=>d.Code)));
            var plan=packed.RequirePlan();
            // Cook cache products are owned in memory; their PackagePath is not necessarily a disk reference.
            // Materialize exact exported products only for this file-backed declaration roundtrip.
            string Reference(PostShaderPackage package)
            {
                string directory=Path.Combine(output,"roundtrip-products",package.Manifest.CacheKey);Directory.CreateDirectory(directory);
                foreach(var file in package.ExportFiles())File.WriteAllBytes(Path.Combine(directory,file.Key),file.Value);
                return Path.Combine(directory,"package.json");
            }
            string json=ColorPipelineJson.Write(plan,Reference,_=>throw new RenderContractException("VERIFY_PACKED_NO_TEXTURE")),path=Path.Combine(output,"packed-plan.json");File.WriteAllText(path,json);
            using(var doc=JsonDocument.Parse(json))Check("packed-plan12",doc.RootElement.GetProperty("schemaVersion").GetInt32()==12,"Nondefault numerical formats require explicit schema12 declarations.");
            var restored=ColorPipelineJson.Load(path);Check("packed-json-roundtrip",json==ColorPipelineJson.Write(restored)&&plan.InspectBuffers().SequenceEqual(restored.InspectBuffers()),"Formats, usage, ownership and producers survive canonical reload.");
            var recompiled=RenderTargetCompositionBuilder.Recompile(plan,RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            Check("packed-target-recompile",recompiled.InspectBuffers().SequenceEqual(plan.InspectBuffers()),"Offline Target recompilation preserves numerical format declarations.");
            Check("packed-old-generator-source-stable",retained.RequirePlan().ShaderPackage("user-write-1").Manifest.BindingAbi==ComputeShaderAuthoring.BindingAbi&&!ComputeShaderAuthoring.UsesPackedBuffers(retained.RequirePlan().ShaderPackage("user-sample-1").Manifest.BindingAbi),"RGBA-only default declarations still use the old exact products and source.");
            Check("packed-abi-owned",ComputeShaderAuthoring.UsesPackedBuffers(plan.ShaderPackage("user-write-1").Manifest.BindingAbi)&&ComputeShaderAuthoring.UsesPackedBuffers(plan.ShaderPackage("user-display").Manifest.BindingAbi),"Both numerical producers and Color readers have explicit packed product identities.");
            var first=plan.ShaderPackage("user-write-1");var old=retained.RequirePlan().ShaderPackage("user-write-1");
            var b=new ColorPipelineBuilder();var source=b.StorageBuffer("source",RenderBufferExtent.Render,format:RenderBufferFormat.R32Float);b.Compute("source-write",first,source);
            SurfaceReject("packed-copy-format-rejected",()=>b.Copy("invalid-copy",source,b.StorageBuffer("wrong",RenderBufferExtent.Render)),"RENDER_BUFFER_COPY_FORMAT");
            SurfaceReject("packed-history-rejected",()=>b.StoreHistory(b.NumericHistory("numeric"),source),"COLOR_HISTORY_BUFFER_FORMAT_UNSUPPORTED");
            SurfaceReject("packed-image-rejected",()=>b.Image("image",source,RenderImageFormat.R32Float),"RENDER_IMAGE_PACKED_BUFFER_UNSUPPORTED");
            SurfaceReject("packed-old-abi-rejected",()=>b.Compute("old-write",old,b.StorageBuffer("old",RenderBufferExtent.Render,format:RenderBufferFormat.Rg32Float)),"RENDER_COMPUTE_ABI");
            SurfaceReject("packed-unknown-format-rejected",()=>b.StorageBuffer("unknown",RenderBufferExtent.Render,format:(RenderBufferFormat)3),"RENDER_BUFFER_FORMAT");
            if(gpu)PackedBufferGpu(job,cooker,retained.RequirePlan(),plan,options["--shaders"],output,report,present);
            Check("packed-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"All accepted, failed and restored Renderer native resources are reclaimed.");report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PackedBufferJson.Default.PackedBufferReport)+"\n");Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static void PackedBufferGpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,ColorPipelinePlan retained,ColorPipelinePlan packed,string shaders,string output,PackedBufferReport report,bool present)
    {
        var material=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment("surface-glow")).Package;var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(40,26,40,26);var scene=TargetScene(Hash("packed"u8));
        byte[]? referenceColor=null,referenceHistory=null;var originals=new Dictionary<string,float[]>(StringComparer.Ordinal);
        foreach(var item in new[]{(Name:"retained",Plan:retained),(Name:"packed",Plan:packed)})
        {
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                var accepted=session.TryApplyComposition(session.Revision,item.Plan,settings,effects,scene,"main-scene");if(accepted.PreviousTeardown is {} previous)report.Teardowns.Add(previous);Check("packed-apply-"+item.Name,accepted.Applied,accepted.Code??"Applied");
                byte[] payload=job.SaveCurrent(session);string packagePath=Path.Combine(output,item.Name+".dpv");File.WriteAllBytes(packagePath,payload);var owned=DevelopmentPipelinePackage.Load(payload);
                Check("packed-owned-size-"+item.Name,payload.Length<=DevelopmentPipelinePackage.MaximumBytes,"Unchanged owned512KiB budget.");
                var detached=DevelopmentPipelinePackage.Load(owned.RecompileTarget(RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities()));
                using(var renderer=detached.CreateRenderer())
                {
                    try
                    {
                        for(int frame=0;frame<3;frame++)
                        {
                            var input=scene.ToForwardFrameInput() with{Binding=scene.ToForwardFrameInput().Binding with{Tick=frame}};_=renderer.DrawPipeline(input);
                            Check("packed-zero-transfer-"+item.Name+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Ordinary GPU execution transfers no image bytes.");
                            renderer.ValidatePipelineFiniteOutputs();renderer.ValidatePipelineFiniteOutputs(Path.Combine(shaders,"finite-validation.comp.spv"));var capture=renderer.CapturePipelineDevelopment(input);
                            foreach(int channels in new[]{1,2,4})
                            {
                                float[] source=renderer.ReadPipelineTensor("user-buffer-data-"+channels),sample=renderer.ReadPipelineTensor("user-buffer-sample-"+channels);int stored=item.Name=="packed"?channels:4;
                                Check("packed-length-"+item.Name+frame+"-"+channels,source.Length==40*26*stored&&sample.Length==40*26*4,"ReadTensor returns the actual declared channel count.");
                                if(item.Name=="retained")originals["data-"+channels]=source;
                                var expected=new float[40*26*4];for(int pixel=0;pixel<40*26;pixel++)for(int component=0;component<4;component++)expected[pixel*4+component]=component<stored?source[pixel*stored+component]:0;
                                Check("packed-sample-bits-"+item.Name+frame+"-"+channels,MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(sample.AsSpan())),"Nearest sampling preserves every stored IEEEbit; missing numerical components are zero including alpha.");
                                if(item.Name=="packed")Check("packed-source-bits-"+frame+"-"+channels,Enumerable.Range(0,source.Length).All(i=>BitConverter.SingleToUInt32Bits(source[i])==BitConverter.SingleToUInt32Bits(originals["data-"+channels][i/channels*4+i%channels])),"FirstN channels match the allRGBA reference exactly.");
                            }
                            var copied=renderer.ReadPipelineTensor("user-buffer-copied");Check("packed-copy-bits-"+item.Name+frame,MemoryMarshal.AsBytes(copied.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-data-1").AsSpan())),"vkCmdCopyBuffer copies exactly the packed source bytes.");
                            byte[] history=MemoryMarshal.AsBytes(renderer.ReadColorHistory("trail").AsSpan()).ToArray();referenceColor??=capture.ColorRgba;referenceHistory??=history;
                            Check("packed-color-history-exact-"+item.Name+frame,referenceColor.AsSpan().SequenceEqual(capture.ColorRgba)&&referenceHistory.AsSpan().SequenceEqual(history),"AllColor bytes and retainedHistory values remain identical.");
                        }
                    }
                    finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                }
                using(var renderer=owned.CreateGpuPresentationRenderer())
                {
                    try{_=renderer.DrawPipeline(scene.ToForwardFrameInput());Check("packed-1080-zero-transfer-"+item.Name,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Actual1080p GPU execution.");report.DisplayResources.Add(renderer.Resources());}
                    finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                }
                if(item.Name=="packed")
                {
                    var color=session.Capture(scene.ToForwardFrameInput()).ColorRgba;byte[] history=MemoryMarshal.AsBytes(session.ReadColorHistory("trail").AsSpan()).ToArray();long revision=session.Revision;
                    var rejected=job.TryApply(session,revision,scene,"main-scene",settings,effects,c=>PackedBufferCompose(c,true,true),RenderTargetProfile.WindowsLight);
                    if(rejected.Application?.CandidateTeardown is {} candidate)report.Teardowns.Add(candidate);
                    Check("packed-discarded-nan-rejected",!rejected.Applied&&session.Revision==revision&&rejected.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal)),"NaN in discarded authoredw is guarded beforeR32 storage.");
                    Check("packed-failed-old-warm-kept",color.AsSpan().SequenceEqual(session.Capture(scene.ToForwardFrameInput()).ColorRgba)&&history.AsSpan().SequenceEqual(MemoryMarshal.AsBytes(session.ReadColorHistory("trail").AsSpan())),"Failedcandidate preserves oldRenderer, revision and warmHistory.");
                }
                if(present)report.Performance.Add(GpuSharingProbe.Performance(packagePath,Path.Combine(output,item.Name+"-1080p"),()=>scene.ToForwardFrameInput(),0,measureSeconds:3));
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        Check("packed-actual-resident-peak-reduced",report.DisplayResources[1].AllocationBytes<report.DisplayResources[0].AllocationBytes&&report.DisplayResources[1].PeakAllocationBytes<report.DisplayResources[0].PeakAllocationBytes,"Actual native allocations and initializationpeak fall; logical budgets are not substituted for measurements.");
    }
}
internal sealed class PackedBufferReport
{
    public string Runtime{get;set;}="";public int ProcessId{get;set;}public string Status{get;set;}="running";public string? Failure{get;set;}public PipelineCheck[] Checks{get;set;}=[];
    public List<ForwardNativeResources> DisplayResources{get;set;}=[];public List<ForwardNativeResources> Teardowns{get;set;}=[];public List<GpuPerformanceCase> Performance{get;set;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(PackedBufferReport))]
internal partial class PackedBufferJson:JsonSerializerContext;
