using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GuideBufferRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool present=false;
        for(int i=0;i<args.Length;i++)
        {if(args[i]=="--present"){present=true;continue;}if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(options.Count!=3)return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new TransientReuseReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        try
        {
            var abiGraph=new ShaderGraphBuilder();var roughness=abiGraph.SampleRoughness(abiGraph.RoughnessBuffer("roughness"),abiGraph.Constant(new System.Numerics.Vector2(.5f)));
            var abiProgram=abiGraph.Build("guideAbiWitness",abiGraph.Scale(abiGraph.Constant(System.Numerics.Vector4.One,ShaderSemantic.LinearColor),roughness));
            Check("guide-buffer-old-abi-rejected",!ShaderCompiler.Generate(abiProgram,bindingAbi:ColorShaderAuthoring.SurfaceSampledBindingAbi).Success
                &&ColorShaderAuthoring.Generate(abiProgram).Success&&ColorShaderAuthoring.Generate(abiProgram,true).Success,"A Buffer descriptor cannot claim the old sampled Image ABI, including constant UV programs.");
            Check("guide-buffer-ir16-roundtrip",abiProgram.IrSchemaVersion==16&&ShaderProgram.ParseJson(abiProgram.CanonicalJson).IrSha256==abiProgram.IrSha256,"New resource contract is explicit in canonical IR.");
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var paths=DeferredPaths(options["--shaders"],cooker.CookMaterial(DeferredSurface()).Package);
            var effects=new RenderPipelineShaderPaths(Path.Combine(options["--shaders"],"effects.comp.spv"));
            var settings=new RenderPipelineSettings(64,48,64,48);var job=new RenderAuthoringJob(cooker);
            string sceneHash=Hash("buffer-guide-screen"u8);var baseline=new List<Dictionary<string,byte[]>>();
            foreach(bool buffer in new[]{false,true})
            {
                string mode=buffer?"buffer":"image";
                using var session=job.CreateSession(paths,settings,effects);
                try
                {
                    var fixture=new DeferredGuideFixture(sceneHash);
                    var recipe=DeferredGuideOptions with{GuideStorage=buffer?ScreenSurfaceGuideStorage.Buffer:ScreenSurfaceGuideStorage.Image,IntermediateLifetime=RenderResourceLifetime.FrameTransient};
                    var applied=job.TryApply(session,session.Revision,fixture.Frame(0),"world",settings,effects,c=>DeferredGuideCompose(c,_=>{},recipe),DeferredGuideProfile);
                    if(applied.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
                    if(applied.Application?.CandidateTeardown is {} failed)report.Teardowns.Add(failed);
                    Check("guide-buffer-public-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Explicit Deferred guide storage, unchanged AO16/SSR16+4/4History.");
                    var plan=applied.Build!.RequirePlan();
                    bool copy=plan.Composition!.InspectPasses().Any(p=>p.Id=="deferred-guide-copy");
                    Check("guide-buffer-composition-"+mode,copy!=buffer&&plan.InspectHistory().Length==4&&plan.Composition.InspectResources().Any(r=>r.Id==RenderSurfaceSampling.ResourceId)!=buffer,
                        "Buffer selection removes only the guide Image/copy, and declares the actual same-frame producer read.");
                    var bufferPrograms=plan.Inspect().Where(p=>p.Samples.Any(s=>RenderSurfaceSampling.IsBufferResource(s.Kind))).ToArray();
                    Check("guide-buffer-cooked-abi-"+mode,buffer?bufferPrograms.Length==3&&bufferPrograms.All(p=>plan.ShaderPackage(p.Id).Program.IrSchemaVersion==16):bufferPrograms.Length==0,
                        "Normal/Roughness Buffer kinds have explicit cooked ABI/IR identity; original image products stay on their ABI.");
                    byte[] payload=job.SaveCurrent(session);string packagePath=Path.Combine(output,mode+".dpv");File.WriteAllBytes(packagePath,payload);
                    report.ScreenPackages.Add(new(mode,packagePath,payload.Length,Hash(payload)));
                    var owned=DevelopmentPipelinePackage.Load(payload);
                    Check("guide-buffer-owned-"+mode,payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.ColorPipeline!.Inspect().SelectMany(p=>p.Samples).Any(s=>RenderSurfaceSampling.IsBufferResource(s.Kind))==buffer,
                        "Owned declaration/products restore without Cook within 512KiB.");
                    var recompiled=RenderTargetCompositionBuilder.Recompile(owned.ColorPipeline!,DeferredGuideProfile,session.Capabilities);
                    Check("guide-buffer-target-recompile-"+mode,recompiled.Inspect().SelectMany(p=>p.Samples).Any(s=>RenderSurfaceSampling.IsBufferResource(s.Kind))==buffer,
                        "Explicit storage selection survives Target recompilation.");
                    using(var renderer=owned.CreateRenderer())
                    {
                        try
                        {
                            Check("guide-buffer-cold-"+mode,renderer.InspectColorHistory().All(h=>!h.Valid&&h.Frames==0),"Pixels are not saved.");
                            var sceneFixture=new DeferredGuideFixture(sceneHash,true);
                            for(int frame=0;frame<3;frame++)
                            {
                                var scene=sceneFixture.Frame(frame,frame<2?.5f:.58f);var drawn=renderer.DrawComposition(scene,"world");
                                Check("guide-buffer-gpu-only-"+mode+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}
                                    &&drawn.Graph.Passes.Any(p=>p.Id=="deferred-guide-copy")!=buffer,"Actual Graph and GPU-only normal path match the declaration.");
                                var history=renderer.InspectColorHistory();var motion=renderer.InspectRenderMotion();
                                var values=ReadTransientScreenSnapshot(renderer,owned.ColorPipeline!,scene.ToForwardFrameInput());
                                Check("guide-buffer-no-diagnostic-advance-"+mode+frame,history.SequenceEqual(renderer.InspectColorHistory())&&motion!.Frames==renderer.InspectRenderMotion()!.Frames,"Requested capture preserves History/Motion.");
                                report.ScreenSnapshots.Add(new(mode,frame,values.ToDictionary(p=>p.Key,p=>Hash(p.Value),StringComparer.Ordinal)));
                                if(!buffer)baseline.Add(values);
                                else Check("guide-buffer-all-retained-bits-"+frame,values.Count==baseline[frame].Count&&values.All(p=>baseline[frame][p.Key].AsSpan().SequenceEqual(p.Value)),
                                    "All retained Compute/Color/Guide/4History/Color bytes/Depth/exact IDs match over cold/warm/moving frames.");
                            }
                        }
                        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                    }
                    if(buffer)
                    {
                        _=session.Draw(fixture.Frame(1).ToForwardFrameInput());var before=session.ReadPipelineTensor("scaled");var beforeHistory=session.InspectColorHistory();long revision=session.Revision;
                        var bad=job.TryApply(session,revision,fixture.Frame(1),"world",settings,effects,c=>DeferredGuideCompose(c,_=>{},recipe,invalidLighting:true),DeferredGuideProfile);
                        if(bad.Application?.CandidateTeardown is {} rejected)report.Teardowns.Add(rejected);
                        Check("guide-buffer-failed-candidate-keeps-warm",!bad.Applied&&session.Revision==revision&&beforeHistory.SequenceEqual(session.InspectColorHistory())
                            &&MemoryMarshal.AsBytes(session.ReadPipelineTensor("scaled").AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(before.AsSpan())),"Nonfinite candidate cannot replace accepted guide storage/History.");
                    }
                    var displayScene=new DeferredGuideFixture(sceneHash,true).Frame(4,.62f);
                    using(var renderer=owned.CreateGpuPresentationRenderer())
                    {
                        try
                        {
                            _=renderer.DrawComposition(displayScene,"world");report.ScreenResources.Add(renderer.Resources());
                            Check("guide-buffer-1080p-transfer-zero-"+mode,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Actual owned 1920x1080, no normal image transfer.");
                        }
                        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                    }
                    if(present)
                    {
                        var measured=GpuSharingProbe.Performance(packagePath,Path.Combine(output,mode+"-1080p"),()=>displayScene.ToForwardFrameInput(),0,"screen",3);
                        report.ScreenPerformance.Add(measured);if(measured.ProducerResources is {} producer)report.Teardowns.Add(producer);
                        Check("guide-buffer-present-"+mode,measured.Status=="passed"&&measured.Signals is{AoOccludedPixels:>0,SsrHitPixels:>0},"2s warmup + 3s actual Present with full GPU timing and recovery.");
                    }
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            }
            Check("guide-buffer-actual-memory",report.ScreenResources[0].AllocationBytes-report.ScreenResources[1].AllocationBytes>=1920L*1080*16
                &&report.ScreenResources[1].PeakAllocationBytes<report.ScreenResources[0].PeakAllocationBytes,"Declared 1080p RGBA32F Image and copy removed; actual resident and peak savings include driver-specific Image padding.");
            Check("guide-buffer-all-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"Accepted/restored/rejected/shared GPU resources reclaimed.");
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,TransientReuseJson.Default.TransientReuseReport)+"\n");Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
