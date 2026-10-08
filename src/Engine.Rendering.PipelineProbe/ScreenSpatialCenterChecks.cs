using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static int ScreenSpatialCenterRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||gpu&&(!options.ContainsKey("--engine-root")||!options.ContainsKey("--shaders")))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new TransientReuseReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        try
        {
            ScreenSpatialCenterCpuChecks();
            if(gpu)
            {
                using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                ScreenSpatialCenterGpu(cooker,options["--shaders"],output,report);
                Check("spatial-center-all-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),
                    "Accepted, owned and rejected candidate Renderer resources are reclaimed.");
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,TransientReuseJson.Default.TransientReuseReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }

    private static ShaderProgram SpatialCenterProgram(bool reflection,bool? reuse)
    {
        var g=new ShaderGraphBuilder();var signal=reflection?g.ColorBuffer("signal"):g.StorageBuffer("signal");
        var guide=g.StorageBuffer("guide");var identity=g.StorageBuffer("identity");
        var tolerance=g.Constant(.06f);var normal=g.Constant(.9f);
        ShaderExpr<ShaderFloat4> result;
        if(reflection)
        {
            result=reuse is {} enabled?ScreenSpaceDenoise.Reflection(g,signal,guide,identity,tolerance,normal,enabled)
                :ScreenSpaceDenoise.Reflection(g,signal,guide,identity,tolerance,normal);
        }
        else
        {
            result=reuse is {} enabled?ScreenSpaceDenoise.AmbientOcclusion(g,signal,guide,identity,tolerance,normal,enabled)
                :ScreenSpaceDenoise.AmbientOcclusion(g,signal,guide,identity,tolerance,normal);
        }
        return g.Build("spatialCenterWitness",result);
    }

    internal static void ScreenSpatialCenterCpuChecks()
    {
        Check("spatial-center-public-default",!new ScreenSpaceEffectsOptions(64L*1024*1024).ReuseSpatialCenterFetches,
            "Spatial center reuse is explicit and defaults to the previous public recipe.");
        foreach(bool reflection in new[]{false,true})
        {
            string role=reflection?"reflection":"ao";
            var legacy=SpatialCenterProgram(reflection,null);var comparison=SpatialCenterProgram(reflection,false);var reused=SpatialCenterProgram(reflection,true);
            Check("spatial-center-old-ir-preserved-"+role,legacy.IrSha256==comparison.IrSha256&&legacy.CanonicalJson==comparison.CanonicalJson,
                "The original helper and explicit false mode have identical canonical declarations.");
            Check("spatial-center-three-fetches-removed-"+role,
                comparison.Nodes.Count(n=>n.Operation=="Sample2D")==30&&reused.Nodes.Count(n=>n.Operation=="Sample2D")==27,
                "Only the center Signal, Guide and Identity fetches are removed; all eight neighbor taps remain.");
            string tap=reflection?"spatialReflectionTap":"spatialAoTap";
            Check("spatial-center-kernel-and-finite-contract-"+role,
                reused.Nodes.Count(n=>n.Operation=="Native"&&n.Name=="spatialWeight")==9
                &&reused.Nodes.Count(n=>n.Operation=="Native"&&n.Name==tap)==9
                &&comparison.NativeFunctions.Select(f=>f.Name+":"+f.Expression).SequenceEqual(reused.NativeFunctions.Select(f=>f.Name+":"+f.Expression)),
                "All nine weighted taps, their iteration/addition order and the complete existing finite/identity/depth/normal functions remain.");
            Check("spatial-center-existing-ir-budget-"+role,reused.IrSchemaVersion==comparison.IrSchemaVersion
                &&reused.Nodes.Length<comparison.Nodes.Length&&reused.Nodes.Length<=ShaderGraphBuilder.MaximumNodes
                &&reused.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions
                &&ShaderProgram.ParseJson(reused.CanonicalJson).IrSha256==reused.IrSha256,
                "Reuse uses existing public expressions and unchanged IR/native/owned bounds.");
            Check("spatial-center-lowering-"+role,reflection?ColorShaderAuthoring.Generate(reused).Success:ComputeShaderAuthoring.Generate(reused).Success,
                "The actual AO Compute or Reflection Color entry lowers successfully.");
        }
    }

    private static void ScreenSpatialCenterGpu(ShaderDevelopmentCooker cooker,string shaders,string output,TransientReuseReport report)
    {
        var paths=DeferredPaths(shaders,cooker.CookMaterial(DeferredSurface()).Package);
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var settings=new RenderPipelineSettings(65,49,65,49);var job=new RenderAuthoringJob(cooker);
        string sceneHash=Hash("spatial-center-npot-parity"u8);
        List<Dictionary<string,byte[]>>? baseline=null;Dictionary<string,string>? baselineIr=null;
        foreach(bool reuse in new[]{false,true})
        {
            string mode=reuse?"reused":"original";string modeOutput=Path.Combine(output,mode);Directory.CreateDirectory(modeOutput);
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                var fixture=new DeferredGuideFixture(sceneHash);
                var recipe=DeferredGuideOptions with{ReuseSpatialCenterFetches=reuse};
                var applied=job.TryApply(session,session.Revision,fixture.Frame(0),"world",settings,effects,
                    c=>DeferredGuideCompose(c,_=>{},recipe),DeferredGuideProfile);
                if(applied.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
                if(applied.Application?.CandidateTeardown is {} failed)report.Teardowns.Add(failed);
                Check("spatial-center-public-apply-"+mode,applied.Applied,string.Join(",",applied.Diagnostics.Select(d=>d.Code)));
                var plan=applied.Build!.RequirePlan();
                var ir=plan.Inspect().Where(p=>p.ShaderCacheKey is not null).ToDictionary(p=>p.Id,p=>plan.ShaderPackage(p.Id).Program.IrSha256,StringComparer.Ordinal);
                if(baselineIr is not null)Check("spatial-center-only-spatial-ir-changes",ir.Count==baselineIr.Count&&ir.All(p=>
                    p.Key is "user-screen-ao-spatial" or "user-screen-reflection-spatial"?p.Value!=baselineIr[p.Key]:p.Value==baselineIr[p.Key]),
                    "Raw AO16, refined SSR16/4, guide, identity, temporal resolve, composite and all four History declarations remain identical.");
                baselineIr??=ir;
                foreach(string pass in new[]{"user-screen-ao-spatial","user-screen-reflection-spatial"})
                    Check("spatial-center-production-fetch-count-"+mode+pass,plan.ShaderPackage(pass).Program.Nodes.Count(n=>n.Operation=="Sample2D")== (reuse?27:30),
                        "The author-selected option reaches both production spatial passes.");
                byte[] payload=job.SaveCurrent(session);string packagePath=Path.Combine(modeOutput,"screen.dpv");File.WriteAllBytes(packagePath,payload);
                report.ScreenPackages.Add(new(mode,packagePath,payload.Length,Hash(payload)));
                var owned=DevelopmentPipelinePackage.Load(payload);
                Check("spatial-center-owned-limit-"+mode,payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.ColorPipeline!.InspectHistory().Length==4,
                    "Owned current declarations and products load within the unchanged 512KiB boundary.");
                var snapshots=new List<Dictionary<string,byte[]>>();
                using(var renderer=owned.CreateRenderer())
                {
                    try
                    {
                        Check("spatial-center-owned-cold-"+mode,renderer.InspectColorHistory().All(h=>!h.Valid&&h.Frames==0),"No warm GPU pixels are persisted.");
                        var restoredFixture=new DeferredGuideFixture(sceneHash,true);
                        for(int frame=0;frame<4;frame++)
                        {
                            var scene=restoredFixture.Frame(frame,frame<2?.5f:.58f,frame==3?SfxCamera(true):null);
                            _=renderer.DrawComposition(scene,"world");
                            Check("spatial-center-normal-transfer-zero-"+mode+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                                "Normal draw is GPU-only; the following all-plane read is an explicit diagnostic.");
                            var histories=renderer.InspectColorHistory();var motion=renderer.InspectRenderMotion();
                            var values=ReadTransientScreenSnapshot(renderer,owned.ColorPipeline!,scene.ToForwardFrameInput());
                            Check("spatial-center-diagnostics-nonadvance-"+mode+frame,histories.SequenceEqual(renderer.InspectColorHistory())
                                &&motion!.Frames==renderer.InspectRenderMotion()!.Frames,"Diagnostic collection preserves completed History/Motion.");
                            snapshots.Add(values);report.ScreenSnapshots.Add(new(mode,frame,values.ToDictionary(p=>p.Key,p=>Hash(p.Value),StringComparer.Ordinal)));
                            string frameOutput=Path.Combine(modeOutput,"frame-"+frame);Directory.CreateDirectory(frameOutput);
                            foreach(var value in values)File.WriteAllBytes(Path.Combine(frameOutput,value.Key+".raw"),value.Value);
                            if(baseline is not null)Check("spatial-center-all-retained-bits-"+frame,values.Count==baseline[frame].Count
                                &&values.All(p=>baseline[frame].TryGetValue(p.Key,out var expected)&&p.Value.AsSpan().SequenceEqual(expected)),
                                "NPOT cold, warm, rigid movement and perspective frames preserve every Tensor, all four History planes, Color, Depth and exact ID bit.");
                        }
                    }
                    finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                }
                baseline??=snapshots;
                if(reuse)
                {
                    var scene=fixture.Frame(4,.58f);_=session.Draw(scene.ToForwardFrameInput());
                    var before=session.ReadPipelineTensor("scaled");var histories=session.InspectColorHistory();long revision=session.Revision;
                    var rejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>SpatialCenterInvalidTolerance(c,recipe),DeferredGuideProfile);
                    if(rejected.Application?.CandidateTeardown is {} candidate)report.Teardowns.Add(candidate);
                    Check("spatial-center-nonfinite-tolerance-rejected",!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal)),
                        string.Join(",",rejected.Diagnostics.Select(d=>d.Code)));
                    Check("spatial-center-failed-candidate-keeps-warm",session.Revision==revision&&histories.SequenceEqual(session.InspectColorHistory())
                        &&MemoryMarshal.AsBytes(session.ReadPipelineTensor("scaled").AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(before.AsSpan())),
                        "Center reuse cannot hide nonfinite filter settings or replace the accepted warm Renderer.");
                }
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
    }

    private static RenderColor SpatialCenterInvalidTolerance(RenderAuthoringComposer c,ScreenSpaceEffectsOptions options)
    {
        var source=DeferredGuideSource(c);
        var screen=ScreenSpaceEffectsAuthoring.Build(c,source,"screen",options with{Temporal=false});
        var output=c.Resources.StorageBuffer("invalid-spatial",RenderBufferExtent.Render);
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        g.RegisterNative(new("invalidSpatialTolerance",ShaderValueType.Float,ShaderSemantic.None,[],"asfloat(2143289344)",[ShaderStage.Compute],[]));
        var filtered=ScreenSpaceDenoise.AmbientOcclusion(g,b.Buffer("signal",screen.RawAmbientOcclusion,TextureFilter.Nearest),
            b.Buffer("guide",screen.Guide,TextureFilter.Nearest),b.Buffer("identity",screen.Identity,TextureFilter.Nearest),
            g.Call<ShaderFloat>("invalidSpatialTolerance"),g.Constant(options.SpatialNormalCosine),true);
        c.Compute("invalid-spatial",output,b.Build("invalidSpatialFilter",filtered));
        var color=new RenderShaderBuilder();var cg=color.Graph;
        var visibility=cg.Dot(cg.Rgb(cg.Sample(color.Buffer("filtered",output,TextureFilter.Nearest),cg.Input<ShaderFloat2>("uv"),cg.Constant(0f))),cg.Constant(Vector3.UnitX));
        return c.Color("invalid-spatial-result",screen.Output,color.Build("invalidSpatialResult",
            cg.Scale(cg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),visibility)));
    }
}
