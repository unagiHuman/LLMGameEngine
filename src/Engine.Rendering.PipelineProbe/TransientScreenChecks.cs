using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // Compare the existing public Deferred recipe; only author-selected numerical lifetimes differ.
    private static void TransientScreenGpu(ShaderDevelopmentCooker cooker,string shaders,string output,TransientReuseReport report,bool present)
    {
        var material=cooker.CookMaterial(DeferredSurface()).Package;
        var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var settings=new RenderPipelineSettings(64,48,64,48);var job=new RenderAuthoringJob(cooker);
        string sceneHash=Hash("transient-screen-guide"u8);
        List<Dictionary<string,byte[]>>? baseline=null;string[]? baselineIr=null;
        foreach(bool transient in new[]{false,true})
        {
            string mode=transient?"transient":"retained";
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                var fixture=new DeferredGuideFixture(sceneHash);
                var options=DeferredGuideOptions with{IntermediateLifetime=transient?RenderResourceLifetime.FrameTransient:RenderResourceLifetime.Retained};
                var applied=job.TryApply(session,session.Revision,fixture.Frame(0),"world",settings,effects,
                    c=>DeferredGuideCompose(c,_=>{},options),DeferredGuideProfile);
                if(applied.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
                if(applied.Application?.CandidateTeardown is {} candidate)report.Teardowns.Add(candidate);
                Check("transient-screen-public-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Public Deferred, AO16, SSR16/4, three-level hierarchy, spatial filters and four History stores.");
                var plan=applied.Build!.RequirePlan();
                string[] ir=plan.Inspect().Where(p=>p.ShaderCacheKey is not null).Select(p=>
                {
                    var shader=plan.ShaderPackage(p.Id);return p.Id+":"+shader.Program.IrSha256+":"+shader.Manifest.BindingAbi;
                }).ToArray();
                baselineIr??=ir;
                Check("transient-screen-same-author-ir-"+mode,ir.SequenceEqual(baselineIr)&&plan.InspectHistory().Length==4,
                    "Every actual author Shader IR, binding ABI and all four History declarations are retained; AO/SSR counts and quality parameters are unchanged.");
                byte[] payload=job.SaveCurrent(session);string packagePath=Path.Combine(output,"screen-"+mode+".dpv");File.WriteAllBytes(packagePath,payload);
                var owned=DevelopmentPipelinePackage.Load(payload);
                Check("transient-screen-owned-closure-"+mode,payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.Deferred?.Guides is not null
                    &&owned.ColorPipeline!.InspectHistory().Length==4&&owned.ColorPipeline.InspectBuffers().Count(b=>b.Lifetime==RenderResourceLifetime.FrameTransient)==(transient?5:0),
                    "Owned Deferred/guide/Shader/current values/lifetime metadata load within the unchanged 512KiB limit: "+payload.Length+" bytes.");
                report.ScreenPackages.Add(new(mode,packagePath,payload.Length,Hash(payload)));
                var snapshots=new List<Dictionary<string,byte[]>>();
                using(var renderer=owned.CreateRenderer())
                {
                    try
                    {
                        Check("transient-screen-owned-starts-cold-"+mode,renderer.InspectColorHistory().All(h=>!h.Valid&&h.Frames==0)&&renderer.InspectRenderMotion() is null,
                            "Owned restoration requires neither author Source nor Cook and begins with cold History/Motion.");
                        var restoredFixture=new DeferredGuideFixture(sceneHash,true);
                        for(int frame=0;frame<3;frame++)
                        {
                            var scene=restoredFixture.Frame(frame,frame<2?.5f:.58f);
                            _=renderer.DrawComposition(scene,"world");
                            Check("transient-screen-normal-transfer-zero-"+mode+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                                "Normal Deferred/guide/Post draw remains GPU-only; retained diagnostics are requested separately below.");
                            var histories=renderer.InspectColorHistory();var motion=renderer.InspectRenderMotion();
                            var values=ReadTransientScreenSnapshot(renderer,owned.ColorPipeline!,scene.ToForwardFrameInput());
                            var motionAfter=renderer.InspectRenderMotion();
                            Check("transient-screen-diagnostics-nonadvance-"+mode+frame,histories.SequenceEqual(renderer.InspectColorHistory())
                                &&motion is not null&&motionAfter is not null&&motion.Frames==motionAfter.Frames&&motion.Generation==motionAfter.Generation
                                &&motion.Valid==motionAfter.Valid&&motion.ReprojectionValid==motionAfter.ReprojectionValid
                                &&MemoryMarshal.AsBytes(motion.CurrentViewProjection.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(motionAfter.CurrentViewProjection.AsSpan()))
                                &&histories.Length==4&&histories.All(h=>h.Frames==frame+1),
                                "Complete retained diagnostics preserve the completed frame, all four History stores and Motion over cold/warm/moving frames.");
                            snapshots.Add(values);report.ScreenSnapshots.Add(new(mode,frame,values.ToDictionary(p=>p.Key,p=>Hash(p.Value),StringComparer.Ordinal)));
                            if(baseline is not null)
                                Check("transient-screen-all-common-retained-bits-"+frame,values.Count==baseline[frame].Count-5
                                    &&values.All(p=>baseline[frame].TryGetValue(p.Key,out var expected)&&p.Value.AsSpan().SequenceEqual(expected)),
                                    "All common retained Tensor values, four complete History float arrays, Color bytes, Depth float bits and exact IDs match the original all-retained recipe.");
                        }
                    }
                    finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                }
                baseline??=snapshots;
                // Fixed producer allocation and an actual draw are checked independently of optional presentation.
                var displayFixture=new DeferredGuideFixture(sceneHash,true);var displayScene=displayFixture.Frame(4,.62f);
                using(var renderer=owned.CreateGpuPresentationRenderer())
                {
                    try
                    {
                        var allocation=renderer.InspectTransientBufferReuse();report.ScreenAllocations.Add(allocation);
                        Check("transient-screen-real-native-slots-"+mode,transient?allocation.LogicalBuffers==5&&allocation.PhysicalBuffers<5&&allocation.SavedAllocationBytes>0:allocation.LogicalBuffers==0,
                            "Inspect records actual VkBuffer handles and nonoverlapping slots rather than a logical-byte estimate.");
                        _=renderer.DrawComposition(displayScene,"world");
                        report.ScreenResources.Add(renderer.Resources());
                        Check("transient-screen-1080p-normal-transfer-zero-"+mode,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                            "Owned 1920x1080 Deferred/guide/AO16/SSR16+4/spatial/four-History execution has no normal image readback or CPU image payload.");
                    }
                    finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                }
                session.Dispose();report.Teardowns.Add(session.Resources());
                if(present)
                {
                    var measured=GpuSharingProbe.Performance(packagePath,Path.Combine(output,"screen-"+mode+"-1080p"),()=>displayScene.ToForwardFrameInput(),0,"screen",3);
                    report.ScreenPerformance.Add(measured);
                    if(measured.ProducerResources is {} producer)report.Teardowns.Add(producer);
                    Check("transient-screen-1080p-present-"+mode,measured.Status=="passed"&&measured.Frames.Length>0&&measured.Signals is{AoOccludedPixels:>0,SsrHitPixels:>0},
                        "Actual 1080p producer/consumer Present, 2s warmup plus 3s measured; full GPU timing, signal-source metadata and GPU/NT/process-handle recovery are retained.");
                }
            }
            finally
            {
                session.Dispose();var resources=session.Resources();if(!report.Teardowns.Contains(resources))report.Teardowns.Add(resources);
            }
        }
        Check("transient-screen-1080p-native-memory-decreased",report.ScreenResources[1].AllocationBytes<report.ScreenResources[0].AllocationBytes
            &&report.ScreenResources[1].PeakAllocationBytes<report.ScreenResources[0].PeakAllocationBytes,
            "Actual resident and initialization peak allocations decrease for the same Deferred quality, including finite-validator overhead and all eight History buffers.");
    }

    private static Dictionary<string,byte[]> ReadTransientScreenSnapshot(ForwardRenderer renderer,ColorPipelinePlan plan,ForwardFrameInput input)
    {
        var capture=renderer.CapturePipelineDevelopment(input);
        var values=new Dictionary<string,byte[]>(StringComparer.Ordinal)
        {
            ["color"]=capture.ColorRgba,["depth"]=MemoryMarshal.AsBytes(capture.Depth.AsSpan()).ToArray(),["ids"]=MemoryMarshal.AsBytes(capture.ObjectIds.AsSpan()).ToArray()
        };
        var transient=plan.InspectBuffers().Where(b=>b.Lifetime==RenderResourceLifetime.FrameTransient).Select(b=>b.Resource).ToHashSet(StringComparer.Ordinal);
        foreach(string resource in plan.Inspect().Select(p=>p.Output).Concat(["extracted","deferred-guide-buffer","scaled"]).Distinct(StringComparer.Ordinal).Where(id=>!transient.Contains(id)))
            values.Add("tensor-"+resource,MemoryMarshal.AsBytes(renderer.ReadPipelineTensor(resource).AsSpan()).ToArray());
        foreach(var history in renderer.InspectColorHistory())
            values.Add("history-"+history.Id,MemoryMarshal.AsBytes(renderer.ReadColorHistory(history.Id).AsSpan()).ToArray());
        return values;
    }
}

internal sealed record TransientScreenSnapshot(string Mode,int Frame,Dictionary<string,string> Sha256);
internal sealed record TransientScreenOwnedProduct(string Mode,string Path,int Bytes,string Sha256);
