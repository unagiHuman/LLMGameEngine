using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // A custom game recipe, with no engine effect branches. Nonoverlapping copies share a slot;
    // a late read extends an earlier lifetime and must prevent that reuse.
    private static RenderColor TransientCompose(RenderAuthoringComposer c,bool transient,bool invalid=false,bool lateRead=false,bool invalidTail=false)
    {
        var scene=c.Forward("geometry","main-scene","main-view");
        c.Resources.StorageBudget(256L*1024*1024);
        var source=c.Resources.StorageBuffer("source",RenderBufferExtent.Render);
        c.Compute("source-fill",source,ImageDataDefinition());
        RenderStorageBuffer? first=null,last=null;
        for(int i=0;i<3;i++)
        {
            var temporary=c.Resources.StorageBuffer("temporary-"+i,RenderBufferExtent.Render,
                lifetime:transient?RenderResourceLifetime.FrameTransient:RenderResourceLifetime.Retained);
            if(i==0&&invalid||i==2&&invalidTail)c.Compute("temporary-invalid-"+i,temporary,ImageDataDefinition(invalid:true));
            else c.Resources.Copy("temporary-copy-"+i,source,temporary);
            if(i==1)continue; // Deliberately finite diagnostic-only intermediate; it still participates in validation.
            var kept=c.Resources.StorageBuffer("kept-"+i,RenderBufferExtent.Render);
            // For the failing candidate a later finite producer overwrites the entire slot, including NaN.
            // Do not propagate that NaN to retained outputs: only the inline transient scan can reject it.
            if(i==0&&invalid||i==2&&invalidTail)c.Resources.Copy("kept-copy-"+i,source,kept);
            else c.Resources.Copy("kept-copy-"+i,temporary,kept);
            first??=temporary;last=kept;
        }
        if(lateRead)
        {
            var late=c.Resources.StorageBuffer("late",RenderBufferExtent.Render);
            c.Resources.Copy("late-copy",first!,late);
        }
        var history=c.Resources.NumericHistory("checkpoint");c.Resources.StoreHistory(history,last!);
        var image=c.Resources.Image("present-image",last!,RenderImageFormat.Rgba32Float,ShaderSemantic.LinearColor);
        var shader=new RenderShaderBuilder();var g=shader.Graph;
        return c.Color("display",scene.Color,shader.Build("transientDisplay",
            g.Sample(shader.Image("values",image),g.Input<ShaderFloat2>("uv"),g.Constant(0f))));
    }
    private static int TransientReuseRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool present=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--present"){present=true;continue;}
            if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(options.Count!=3)return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new TransientReuseReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        try
        {
            AuthoringCatalogCpuChecks();using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            var material=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment("surface-glow")).Package;
            var paths=DeferredPaths(options["--shaders"],material);var effects=new RenderPipelineShaderPaths(Path.Combine(options["--shaders"],"effects.comp.spv"));
            var settings=new RenderPipelineSettings(40,26,40,26);var scene=TargetScene(Hash("transient"u8));
            byte[]? expectedColor=null;Dictionary<string,byte[]>? expectedValues=null;
            foreach(bool transient in new[]{false,true})
            {
                string mode=transient?"transient":"retained";using var session=job.CreateSession(paths,settings,effects);
                try
                {
                    var applied=job.TryApply(session,session.Revision,scene,"main-scene",settings,effects,c=>TransientCompose(c,transient),RenderTargetProfile.WindowsLight);
                    if(applied.Application?.PreviousTeardown is {} old)report.Teardowns.Add(old);
                    Check("transient-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");
                    var observed=session.InspectTransientBufferReuse();report.SmallAllocations.Add(observed);
                    Check("transient-slots-"+mode,transient?observed is{LogicalBuffers:3,PhysicalBuffers:1}&&observed.SavedAllocationBytes>0&&observed.Buffers.Select(b=>b.BufferHandle).Distinct().Count()==1:observed.LogicalBuffers==0,"Only nonoverlapping author-selected buffers share one actual VkBuffer.");
                    byte[] payload=job.SaveCurrent(session);string packagePath=Path.Combine(output,mode+".dpv");File.WriteAllBytes(packagePath,payload);
                    var package=DevelopmentPipelinePackage.Load(payload);
                    Check("transient-owned-size-"+mode,payload.Length<=DevelopmentPipelinePackage.MaximumBytes,"All products remain owned inside the unchanged 512KiB limit.");
                    if(transient)
                    {
                        var legacy=DevelopmentPipelinePackage.Load(TransientWithoutValidator(payload));
                        var rewritten=DevelopmentPipelinePackage.Load(legacy.RecompileTarget(RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities()));
                        using var oldRenderer=rewritten.CreateRenderer();
                        try
                        {
                            Check("transient-old-owned-recompile-retains-allocations",oldRenderer.InspectTransientBufferReuse().LogicalBuffers==0,"A pre-validator owned closure loads and recompiles without source files; its physical buffers remain retained.");
                            var oldFrame=oldRenderer.CapturePipelineDevelopment(scene.ToForwardFrameInput());
                            Check("transient-old-owned-image-identical",oldFrame.ColorRgba.AsSpan().SequenceEqual(expectedColor),"Legacy fallback preserves the same owned output.");
                        }
                        finally{oldRenderer.Dispose();report.Teardowns.Add(oldRenderer.Resources());}
                    }
                    using(var renderer=package.CreateRenderer())
                    {
                        try
                        {
                            for(int frame=0;frame<3;frame++)
                            {
                                var input=scene.ToForwardFrameInput();input=input with{Binding=input.Binding with{Tick=frame}};
                                _=renderer.DrawPipeline(input);Check("transient-normal-transfer-zero-"+mode+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Inline scan and slot reuse are entirely GPU-side; only explicit validation reads the 16-byte flag.");
                                renderer.ValidatePipelineFiniteOutputs();renderer.ValidatePipelineFiniteOutputs(Path.Combine(options["--shaders"],"finite-validation.comp.spv"));
                                var color=renderer.CapturePipelineDevelopment(input).ColorRgba;
                                var values=new Dictionary<string,byte[]>();foreach(string id in new[]{"source","kept-0","kept-2"})values.Add(id,MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-"+id).AsSpan()).ToArray());
                                values.Add("history",MemoryMarshal.AsBytes(renderer.ReadColorHistory("checkpoint").AsSpan()).ToArray());
                                if(expectedValues is null){expectedValues=values;expectedColor=color;}
                                Check("transient-all-retained-bits-"+mode+frame,expectedColor!.AsSpan().SequenceEqual(color)&&expectedValues.All(p=>values[p.Key].AsSpan().SequenceEqual(p.Value)),"Final Color, every retained float and stored History match the all-retained recipe over repeated frames and cold owned restoration.");
                            }
                            if(transient)SurfaceReject("transient-public-read-rejected",()=>renderer.ReadPipelineTensor("user-buffer-temporary-0"),"PIPELINE_RESOURCE_TRANSIENT: user-buffer-temporary-0");
                        }
                        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                    }
                    if(transient)
                    {
                        long revision=session.Revision;_=session.Capture(scene.ToForwardFrameInput());var history=session.InspectColorHistory();var before=session.ReadColorHistory("checkpoint");
                        var bad=job.TryApply(session,revision,scene,"main-scene",settings,effects,c=>TransientCompose(c,true,true),RenderTargetProfile.WindowsLight);
                        if(bad.Application?.CandidateTeardown is {} rejected)report.Teardowns.Add(rejected);
                        Check("transient-overwritten-nan-rejected",!bad.Applied&&session.Revision==revision&&bad.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal)),"Transient NaN is rejected even though later finite producers overwrite its slot and every retained output is finite.");
                        Check("transient-old-warm-history-kept",history.SequenceEqual(session.InspectColorHistory())&&MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(session.ReadColorHistory("checkpoint").AsSpan())),"Candidate failure retains the original Renderer, revision, History metadata and all warm pixels.");
                        var badTail=job.TryApply(session,revision,scene,"main-scene",settings,effects,c=>TransientCompose(c,true,invalidTail:true),RenderTargetProfile.WindowsLight);
                        if(badTail.Application?.CandidateTeardown is {} tailRejected)report.Teardowns.Add(tailRejected);
                        Check("transient-final-occupant-nan-rejected",!badTail.Applied&&session.Revision==revision&&badTail.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal))&&history.SequenceEqual(session.InspectColorHistory()),"Final slot is not scanned inline but complete candidate validation still rejects it before exchange.");
                        var late=job.TryApply(session,revision,scene,"main-scene",settings,effects,c=>TransientCompose(c,true,lateRead:true),RenderTargetProfile.WindowsLight);
                        if(late.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
                        Check("transient-late-read-prevents-reuse",late.Applied&&session.InspectTransientBufferReuse() is{LogicalBuffers:3,PhysicalBuffers:2},"A declared late consumer prevents aliasing across the extended lifetime.");
                    }
                    using(var renderer=package.CreateGpuPresentationRenderer())
                    {
                        try
                        {
                            report.DisplayAllocations.Add(renderer.InspectTransientBufferReuse());report.DisplayResources.Add(renderer.Resources());
                            _=renderer.DrawPipeline(scene.ToForwardFrameInput());Check("transient-1080p-no-transfer-"+mode,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Actual 1920x1080 GPU execution, no image readback.");
                            renderer.ValidatePipelineFiniteOutputs(Path.Combine(options["--shaders"],"finite-validation.comp.spv"));
                        }
                        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                    }
                    if(present)report.Performance.Add(GpuSharingProbe.Performance(packagePath,Path.Combine(output,mode+"-1080p"),()=>scene.ToForwardFrameInput(),0,measureSeconds:3));
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            }
            Check("transient-1080p-native-memory-decreased",report.DisplayResources[1].AllocationBytes<report.DisplayResources[0].AllocationBytes&&report.DisplayResources[1].PeakAllocationBytes<report.DisplayResources[0].PeakAllocationBytes,"Both actual resident and initialization peak decrease; flag/storage overhead is included, not only logical buffer arithmetic.");
            TransientScreenGpu(cooker,options["--shaders"],output,report,present);
            Check("transient-all-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"Every accepted/restored/rejected Renderer has zero native allocations and balanced resource creation/destruction.");
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,TransientReuseJson.Default.TransientReuseReport)+"\n");Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static byte[] TransientWithoutValidator(byte[] payload)
    {
        // Recreate the former DPV6 wire closure with the optional fixed validator absent.
        if(!payload.AsSpan(0,4).SequenceEqual("DPV6"u8))throw new RenderContractException("VERIFY_TRANSIENT_LEGACY_ENCODING");
        int length=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4));var raw=new byte[length];
        using(var decoder=new System.IO.Compression.BrotliDecoder())
            if(decoder.Decompress(payload.AsSpan(12),raw,out int consumed,out int written)!=System.Buffers.OperationStatus.Done||written!=length||consumed!=payload.Length-12)throw new RenderContractException("VERIFY_TRANSIENT_LEGACY_DECODE");
        using var input=new MemoryStream(raw);using var reader=new BinaryReader(input);byte[] magic=reader.ReadBytes(4);int settingsLength=reader.ReadInt32();byte[] settings=reader.ReadBytes(settingsLength);int count=reader.ReadInt32();
        var files=new List<(byte[] Name,byte[] Bytes)>();
        for(int i=0;i<count;i++){int names=reader.ReadUInt16();byte[] name=reader.ReadBytes(names);int bytes=reader.ReadInt32();byte[] data=reader.ReadBytes(bytes);if(System.Text.Encoding.UTF8.GetString(name)!="finite-validation.comp.spv")files.Add((name,data));}
        if(files.Count!=count-1||input.Position!=input.Length)throw new RenderContractException("VERIFY_TRANSIENT_LEGACY_FILES");
        using var output=new MemoryStream();using(var writer=new BinaryWriter(output,System.Text.Encoding.UTF8,true))
        {writer.Write(magic);writer.Write(settings.Length);writer.Write(settings);writer.Write(files.Count);foreach(var f in files){writer.Write((ushort)f.Name.Length);writer.Write(f.Name);writer.Write(f.Bytes.Length);writer.Write(f.Bytes);}}
        var dataBytes=output.ToArray();var compressed=new byte[System.IO.Compression.BrotliEncoder.GetMaxCompressedLength(dataBytes.Length)];
        if(!System.IO.Compression.BrotliEncoder.TryCompress(dataBytes,compressed,out int compressedCount,5,22))throw new RenderContractException("VERIFY_TRANSIENT_LEGACY_ENCODE");
        var result=new byte[compressedCount+12];"DPV6"u8.CopyTo(result);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),dataBytes.Length);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),compressedCount);compressed.AsSpan(0,compressedCount).CopyTo(result.AsSpan(12));return result;
    }
}
internal sealed class TransientReuseReport
{
    public string Runtime{get;set;}="";public int ProcessId{get;set;}public string Status{get;set;}="running";public string? Failure{get;set;}
    public List<TransientBufferReuseObservation> SmallAllocations{get;set;}=[];public List<TransientBufferReuseObservation> DisplayAllocations{get;set;}=[];
    public List<ForwardNativeResources> DisplayResources{get;set;}=[];public List<ForwardNativeResources> Teardowns{get;set;}=[];public List<GpuPerformanceCase> Performance{get;set;}=[];public PipelineCheck[] Checks{get;set;}=[];
    public List<TransientScreenSnapshot> ScreenSnapshots{get;set;}=[];public List<TransientScreenOwnedProduct> ScreenPackages{get;set;}=[];
    public List<TransientBufferReuseObservation> ScreenAllocations{get;set;}=[];public List<ForwardNativeResources> ScreenResources{get;set;}=[];public List<GpuPerformanceCase> ScreenPerformance{get;set;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(TransientReuseReport))]
internal partial class TransientReuseJson:JsonSerializerContext;
