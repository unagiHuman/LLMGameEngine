using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // The false mode is the previous public recipe, not a failed-candidate fallback.
    private static int ScreenFetchRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false,present=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}if(args[i]=="--present"){gpu=true;present=true;continue;}
            if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||gpu&&(!options.ContainsKey("--engine-root")||!options.ContainsKey("--shaders")))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new TransientReuseReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        try
        {
            ScreenFetchCpu();
            if(gpu)
            {
                using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                ScreenFetchGpu(cooker,options["--shaders"],output,report,present);
                Check("screen-fetch-all-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),
                    "Accepted, owned, rejected and presentation Renderer resources are reclaimed.");
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,TransientReuseJson.Default.TransientReuseReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }

    private static void ScreenFetchCpu()
    {
        ShaderProgram Ao(bool? conditional)
        {
            var g=new ShaderGraphBuilder();var depth=g.Depth2D("depth");var normal=g.Normal2D("normal");var radius=g.Constant(.8f);var bias=g.Constant(.02f);
            var visibility=conditional is {} enabled?ScreenSpaceAmbientOcclusion.Visibility(g,depth,normal,radius,bias,16,enabled)
                :ScreenSpaceAmbientOcclusion.Visibility(g,depth,normal,radius,bias,16);
            return g.Build("aoFetchWitness",g.Compose(g.Broadcast(visibility),g.Constant(1f)));
        }
        var legacyAo=Ao(null);var explicitAo=Ao(false);var conditionalAo=Ao(true);
        Check("screen-fetch-legacy-ao-ir-preserved",legacyAo.IrSchemaVersion==9&&legacyAo.IrSha256==explicitAo.IrSha256,
            "The original helper and explicit comparison mode preserve the original schema9 declaration.");
        Check("screen-fetch-ao-conditional16",conditionalAo.IrSchemaVersion==12
            &&conditionalAo.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Name=="depth")==16
            &&new[]{legacyAo,conditionalAo}.All(p=>p.Nodes.Count(n=>n.Operation=="Native"&&n.Name=="screenAoContribution")==16),
            "Only the 16 irrelevant-fetch gates change; the kernel, contribution order and sample count stay explicit.");
        Check("screen-fetch-ao-generated-branch",ComputeShaderAuthoring.Generate(conditionalAo) is{Success:true} generatedAo
            &&generatedAo.GeneratedSource.Contains("[branch] if",StringComparison.Ordinal),"The new public expression emits an actual fetch branch.");
        Check("screen-fetch-ao-owned-ir",ShaderProgram.ParseJson(conditionalAo.CanonicalJson).IrSha256==conditionalAo.IrSha256,
            "Conditional AO is represented by the existing owned IR12 operation.");

        ShaderProgram Ssr(bool? conditional,bool relative)
        {
            var g=new ShaderGraphBuilder();var color=g.ColorBuffer("color");var depth=g.Depth2D("depth");var normal=g.Normal2D("normal");var rough=g.Roughness2D("roughness");
            var hierarchy=relative?new ShaderScreenDepthLevel(g.StorageBuffer("hiz"),2)
                :new ShaderScreenDepthLevel(g.StorageBuffer("hiz"),new ScreenDepthExtent(65,49),2);
            var distance=g.Constant(2.4f);var thickness=g.Constant(.08f);var maximumRoughness=g.Constant(.5f);
            var hit=conditional is {} enabled?ScreenSpaceReflectionQuality.TraceRefined(g,color,depth,normal,rough,distance,thickness,maximumRoughness,16,4,hierarchy,enabled)
                :ScreenSpaceReflectionQuality.TraceRefined(g,color,depth,normal,rough,distance,thickness,maximumRoughness,16,4,hierarchy);
            return g.Build("ssrFetchWitness",g.Compose(hit.Radiance,hit.Confidence));
        }
        foreach(bool relative in new[]{false,true})
        {
            var legacy=Ssr(null,relative);var baseline=Ssr(false,relative);var conditional=Ssr(true,relative);
            Check("screen-fetch-legacy-ssr-ir-preserved-"+relative,legacy.IrSha256==baseline.IrSha256&&legacy.IrSchemaVersion==12,
                "The original refined SSR helper preserves its fixed-march/first-bracket/coarse-fallback declaration.");
            Check("screen-fetch-ssr-hierarchy16-"+relative,baseline.Nodes.Count(n=>n.Operation=="Sample2D"&&n.Name=="hiz")==16
                &&conditional.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Name=="hiz")==16
                &&conditional.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Name=="depth")==16,
                "Hierarchy fetches now use projected.Valid && !found; existing conditional fine Depth reads remain.");
            Check("screen-fetch-ssr-generated-and-owned-"+relative,ColorShaderAuthoring.Generate(conditional).Success
                &&ShaderProgram.ParseJson(conditional.CanonicalJson).IrSha256==conditional.IrSha256,
                "Fixed and Render-relative hierarchy gates share the existing Shader/owned pipeline.");
        }
        // Reuse the independent true/false callback and invalid UV/fallback checks for the underlying public operation.
        ScreenQualityCpu();
    }

    private static void ScreenFetchGpu(ShaderDevelopmentCooker cooker,string shaders,string output,TransientReuseReport report,bool present)
    {
        var paths=DeferredPaths(shaders,cooker.CookMaterial(DeferredSurface()).Package);
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var job=new RenderAuthoringJob(cooker);
        string sceneHash=Hash("screen-fetch-parity"u8);
        foreach(var extent in new[]{(Width:64,Height:48),(Width:65,Height:49)})
        {
            var settings=new RenderPipelineSettings(extent.Width,extent.Height,extent.Width,extent.Height);
            List<Dictionary<string,byte[]>>? baseline=null;
            foreach(bool conditional in new[]{false,true})
            {
                string mode=(conditional?"conditional":"legacy")+"-"+extent.Width+"x"+extent.Height;
                string modeOutput=Path.Combine(output,mode);Directory.CreateDirectory(modeOutput);
                using var session=job.CreateSession(paths,settings,effects);
                try
                {
                    var fixture=new DeferredGuideFixture(sceneHash);
                    var recipe=DeferredGuideOptions with{GuideStorage=ScreenSurfaceGuideStorage.Buffer,ConditionalEffectFetches=conditional};
                    var applied=job.TryApply(session,session.Revision,fixture.Frame(0),"world",settings,effects,c=>DeferredGuideCompose(c,_=>{},recipe),DeferredGuideProfile);
                    if(applied.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
                    if(applied.Application?.CandidateTeardown is {} failed)report.Teardowns.Add(failed);
                    Check("screen-fetch-public-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");
                    var plan=applied.Build!.RequirePlan();
                    Check("screen-fetch-production-shader-selection-"+mode,
                        plan.ShaderPackage("user-screen-ao-raw").Program.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Name=="depth")== (conditional?16:0)
                        &&plan.ShaderPackage("user-screen-reflection-raw").Program.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Name=="hiz")== (conditional?16:0)
                        &&plan.InspectHistory().Length==4,"The production recipe explicitly selects the requested fetches and retains all four History stores.");
                    byte[] payload=job.SaveCurrent(session);string packagePath=Path.Combine(modeOutput,"screen.dpv");File.WriteAllBytes(packagePath,payload);
                    report.ScreenPackages.Add(new(mode,packagePath,payload.Length,Hash(payload)));
                    var owned=DevelopmentPipelinePackage.Load(payload);
                    Check("screen-fetch-owned-limit-"+mode,payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.ColorPipeline!.InspectHistory().Length==4,
                        "Owned current declarations and products load without raising the 512KiB boundary.");
                    var recompiled=RenderTargetCompositionBuilder.Recompile(owned.ColorPipeline!,DeferredGuideProfile,session.Capabilities);
                    Check("screen-fetch-target-recompile-"+mode,recompiled.ShaderPackage("user-screen-ao-raw").Program.IrSha256==plan.ShaderPackage("user-screen-ao-raw").Program.IrSha256,
                        "Target recompilation preserves the explicit Shader declaration.");
                    var snapshots=new List<Dictionary<string,byte[]>>();
                    using(var renderer=owned.CreateRenderer())
                    {
                        try
                        {
                            var restoredFixture=new DeferredGuideFixture(sceneHash,true);
                            Check("screen-fetch-owned-cold-"+mode,renderer.InspectColorHistory().All(h=>!h.Valid&&h.Frames==0),"No warm pixels are saved.");
                            for(int frame=0;frame<4;frame++)
                            {
                                var scene=restoredFixture.Frame(frame,frame<2?.5f:.58f,frame==3?SfxCamera(true):null);
                                _=renderer.DrawComposition(scene,"world");
                                Check("screen-fetch-normal-transfer-zero-"+mode+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                                    "Normal draw remains GPU-only; the following snapshots are explicit diagnostics.");
                                var histories=renderer.InspectColorHistory();var motion=renderer.InspectRenderMotion();
                                var values=ReadTransientScreenSnapshot(renderer,owned.ColorPipeline!,scene.ToForwardFrameInput());
                                Check("screen-fetch-diagnostics-nonadvance-"+mode+frame,histories.SequenceEqual(renderer.InspectColorHistory())
                                    &&motion!.Frames==renderer.InspectRenderMotion()!.Frames,"Requested full capture preserves the completed History/Motion.");
                                snapshots.Add(values);report.ScreenSnapshots.Add(new(mode,frame,values.ToDictionary(p=>p.Key,p=>Hash(p.Value),StringComparer.Ordinal)));
                                string frameOutput=Path.Combine(modeOutput,"frame-"+frame);Directory.CreateDirectory(frameOutput);
                                foreach(var value in values)File.WriteAllBytes(Path.Combine(frameOutput,value.Key+".raw"),value.Value);
                                if(baseline is not null)Check("screen-fetch-all-retained-bits-"+extent.Width+"x"+extent.Height+"-"+frame,
                                    values.Count==baseline[frame].Count&&values.All(p=>baseline[frame].TryGetValue(p.Key,out var expected)&&p.Value.AsSpan().SequenceEqual(expected)),
                                    "Cold, warm, moved and perspective frames preserve every retained Tensor, 4History, Color, Depth and exact ID bit.");
                            }
                        }
                        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                    }
                    baseline??=snapshots;
                    if(conditional)
                    {
                        _=session.Draw(fixture.Frame(1).ToForwardFrameInput());var before=session.ReadPipelineTensor("scaled");var history=session.InspectColorHistory();long revision=session.Revision;
                        foreach(bool relative in new[]{false,true})
                        {
                            var rejected=job.TryApply(session,revision,fixture.Frame(1),"world",settings,effects,
                                c=>ScreenFetchInvalidHierarchy(c,extent.Width,extent.Height,relative),DeferredGuideProfile);
                            if(rejected.Application?.CandidateTeardown is {} candidate)report.Teardowns.Add(candidate);
                            Check("screen-fetch-disabled-nan-coordinate-rejected-"+mode+relative,!rejected.Applied
                                &&rejected.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal)),
                                string.Join(",",rejected.Diagnostics.Select(d=>d.Code)));
                            Check("screen-fetch-rejection-keeps-warm-"+mode+relative,session.Revision==revision&&history.SequenceEqual(session.InspectColorHistory())
                                &&MemoryMarshal.AsBytes(session.ReadPipelineTensor("scaled").AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(before.AsSpan())),
                                "Disabled fetch cannot hide a NaN coordinate or replace the accepted warm renderer.");
                        }
                    }
                    if(present&&extent.Width==64)
                    {
                        var displayScene=new DeferredGuideFixture(sceneHash,true).Frame(8,.58f);
                        var measured=GpuSharingProbe.Performance(packagePath,Path.Combine(modeOutput,"present1080"),()=>displayScene.ToForwardFrameInput(),0,"screen",3);
                        report.ScreenPerformance.Add(measured);if(measured.ProducerResources is {} producer)report.Teardowns.Add(producer);
                        Check("screen-fetch-present-"+mode,measured.Status=="passed"&&measured.Signals is{AoOccludedPixels:>0,SsrHitPixels:>0},
                            "Same-quality AO16/SSR16+4 actual 1080p Present; 2s warmup + 3s measured, full GPU receipts and recovery.");
                    }
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            }
        }
    }

    private static RenderColor ScreenFetchInvalidHierarchy(RenderAuthoringComposer c,int width,int height,bool relative)
    {
        var source=DeferredGuideSource(c);var levels=ScreenDepthHierarchyAuthoring.BuildRender(c,"hiz",source.Depth,3);
        var shader=new RenderShaderBuilder();var g=shader.Graph;
        g.RegisterNative(new("invalidHierarchyUv",ShaderValueType.Float2,ShaderSemantic.None,[],"float2(asfloat(2143289344),0.5)",[ShaderStage.Compute],[]));
        var uv=g.Call<ShaderFloat2>("invalidHierarchyUv");var sampled=shader.Buffer("hiz",levels[2],TextureFilter.Nearest);
        var range=relative?ScreenDepthHierarchy.SampleViewWhen(g,sampled,uv,2,g.Constant(false))
            :ScreenDepthHierarchy.SampleWhen(g,sampled,uv,new ScreenDepthExtent(width,height),2,g.Constant(false));
        return c.Color("invalid-hierarchy",source.Color,shader.Build("invalidHierarchy",
            g.Scale(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),range.Minimum)));
    }
}
