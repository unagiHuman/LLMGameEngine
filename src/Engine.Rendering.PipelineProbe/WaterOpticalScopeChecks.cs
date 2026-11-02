using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int WaterOpticalScopeRun(string[] args)
    {
        if (args.Length != 3) return 2;
        string root=Path.GetFullPath(args[0]), shaders=Path.GetFullPath(args[1]), output=Path.GetFullPath(args[2]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report=new PipelineReport { Runtime="CoreCLR", ProcessId=Environment.ProcessId, HostPath=Environment.ProcessPath! };
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);
            var job=new RenderAuthoringJob(cooker);var fft=WaterFft();var scene=WaterScene(report.BuildHash,fft);var input=scene.ToForwardFrameInput();
            WaterSurfaceComposition? water=null;
            RenderColor Compose(RenderAuthoringComposer c, WaterSignalEvaluation evaluation, bool invalidCoverage=false)
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);fft.Compose(c,"fft","water");
                var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("main"),guideStorage:RenderDeferredGuideStorage.GBufferImage,
                    layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("background"))]);
                var appearance=new WaterSurfaceAppearance
                {
                    FoamCompositing=WaterSurfaceFoamCompositing.IndependentCoverage,
                    SurfaceCoverageFromDonor=(b,donor,foam)=>b.Graph.Constant(invalidCoverage ? -1f : 1f),
                    CompositeRejectedSurfaceWithBackground=true
                };
                water=WaterSurfaceAuthoring.BuildAuthoredShared(c,view,view.Layers["background"],"water",appearance,
                    (b,p,n)=>new(n,b.Graph.Constant(.1f)),shared=>
                    {
                        var b=shared.CreateReflectionShader("water-reflection");var g=b.Graph;
                        return shared.BuildReflection("water-reflection",view.Color,b,"scopeReflection",g.Constant(new Vector4(.1f,.2f,.3f,1),ShaderSemantic.LinearColor));
                    },signalLifetime:RenderResourceLifetime.Retained,options:new(){SignalEvaluation=evaluation});
                return water.Color;
            }
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                byte[]? baseline=null;float[]? baselineSignal=null;
                foreach(var mode in new[]{WaterSignalEvaluation.Eager,WaterSignalEvaluation.Scoped})
                {
                    var apply=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,mode),RenderTargetProfile.WindowsDeferred);
                    AtmosphereTeardowns(apply,report);Check("water-scope-apply-"+mode,apply.Applied,string.Join(";",apply.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                    var capture=session.Capture(input);var signal=session.ReadPipelineTensor(water!.Signal.ResourceId);
                    Check("water-scope-signal-finite-"+mode,signal.All(float.IsFinite),"Signal is finite across the entire frame.");
                    if(baseline is null){baseline=capture.ColorRgba;baselineSignal=signal.ToArray();}
                    else {Check("water-scope-pixels-exact-"+mode,capture.ColorRgba.SequenceEqual(baseline),"The complete captured frame equals eager output.");
                        Check("water-scope-signal-exact-"+mode,signal.SequenceEqual(baselineSignal!),"The complete optical signal equals eager output, including inactive pixels.");}
                    bool rejected=false;try{water.WithOptions(new(){SignalEvaluation=mode==WaterSignalEvaluation.Eager?WaterSignalEvaluation.Scoped:WaterSignalEvaluation.Eager});}catch(RenderContractException){rejected=true;}
                    Check("water-scope-rebuild-"+mode,rejected,"Changing execution scope requires a new candidate.");
                }
                long revision=session.Revision;var saved=job.SaveCurrent(session);
                using var targetPolicy = RenderBuildConfiguration.Own(new Dictionary<string,string?> { ["__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS"] = "webgpu-scoped-v4" });
                var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,WaterSignalEvaluation.Scoped),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(bad,report);
                Check("water-scope-incompatible-policy-retains-old",!bad.Applied&&bad.Diagnostics.Any(d => d.Code == "WATER_SIGNAL_SCOPE_INCOMPATIBLE_TARGET_POLICY")&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved),"Incompatible scoped target policy is rejected without changing the old state.");
            }
            finally {session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("water-scope-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"Every owner is reclaimed.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
}
