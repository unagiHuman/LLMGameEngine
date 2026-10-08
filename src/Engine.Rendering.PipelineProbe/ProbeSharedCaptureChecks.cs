using System.Diagnostics;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void SceneTuningCompareBaseline(string folder,string name,StaticProbePairBakeResult pair)
    {
        var oldProbe=File.ReadAllBytes(Path.Combine(folder,name+".spb"));
        var oldVisibility=File.ReadAllBytes(Path.Combine(folder,name+".spv"));
        Check("shared-capture-old-full-bytes-"+name,oldProbe.AsSpan().SequenceEqual(pair.Probe.Save())&&oldVisibility.AsSpan().SequenceEqual(pair.Visibility.Save()),
            "The fixed old Capture package, Scene binding and recipe produce identical complete SPB1/SPV1 owners, including all Cubes and provenance.");
    }

    private static void SceneTuningSharedDiffuse(DevelopmentPipelinePackage package,ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options,string output,PipelineReport report,SceneTuningSummary summary)
    {
        var budget=SceneTuningExactBudget(StaticProbePairBakePlanning.Estimate(options));
        SceneTuningSharedCompatibility("diffuse",package,source,budget,
            ()=>StaticProbeBakePlanning.Bake(package,source,options,budget.Probe),
            ()=>StaticProbePairBakePlanning.Bake(package,source,options,budget),output,report,summary);
    }

    private static void SceneTuningSharedShadow(string packageFile,string hash,string output,PipelineReport report,SceneTuningSummary summary)
    {
        var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(packageFile));
        var map=package.MaterialPrograms!.DeclaredShadows.Values.Single();
        Check("shared-capture-shadow-fixed-source",map.IsCascaded&&map.Cascades.Length==3,
            "The existing fixed owned Capture package supplies the three-Cascade/PCF1 producer without another Cook.");
        var source=ProbeCaptureScene(hash,ProbeCaptureMaterial(map,true),ProbeCaptureMaterial(map,false)).ToForwardFrameInput();
        var options=new StaticSpecularProbeCaptureOptions("room",Vector3.Zero,.6f,16,StaticDiffuseProbeSource.DirectAndEmissionOnly)
        {DiffuseSize=3,SpecularSize=8,Samples=32,IncludeDeclaredShadows=true};
        var budget=SceneTuningExactBudget(StaticProbePairBakePlanning.Estimate(options));
        var pair=SceneTuningSharedCompatibility("cascade",package,source,budget,
            ()=>StaticProbeBakePlanning.Bake(package,source,options,budget.Probe),
            ()=>StaticProbePairBakePlanning.Bake(package,source,options,budget),output,report,summary);
        var moved=source with{Scene=source.Scene with{Camera=source.Scene.Camera with{Eye=source.Scene.Camera.Eye+Vector3.UnitX},
            DirectionalShadowSelectionCamera=source.Scene.Camera}};
        Check("shared-capture-shadow-selection-pinned",StaticProbePairBakePlanning.AssessUpdate(pair.Probe,pair.Visibility,package,moved)==StaticProbeUpdateState.Current,
            "Changing the overridden Raster Camera retains the explicit original Cascade selection view and current Source proof.");
        Check("shared-capture-shadow-caster-stale",StaticProbePairBakePlanning.AssessUpdate(pair.Probe,pair.Visibility,package,ProbeCaptureWithoutCasterShadow(source))==StaticProbeUpdateState.RebakeRequired,
            "The actual CastShadow edit still invalidates the shared pair.");
        VisibilityReject("shared-capture-shadow-default-reject",()=>StaticProbePairBakePlanning.Bake(package,source,options with{IncludeDeclaredShadows=false},budget),"PROBE_CAPTURE_SHADOW_UNSUPPORTED");
    }

    private static StaticProbePairBakeResult SceneTuningSharedCompatibility(string name,DevelopmentPipelinePackage package,ForwardFrameInput source,
        StaticProbePairBakeBudget budget,Func<StaticProbeRebakeResult> separateProbe,Func<StaticProbePairBakeResult> sharedBake,
        string output,PipelineReport report,SceneTuningSummary summary)
    {
        long before=Stopwatch.GetTimestamp();var probe=separateProbe();report.Teardowns.Add(probe.Teardown);
        var visibility=new StaticProbeVisibilityBakeJob().Bake(probe.Asset,package,source,budget.Visibility);report.Teardowns.Add(visibility.Teardown);
        double separateMilliseconds=Stopwatch.GetElapsedTime(before).TotalMilliseconds;
        var pair=sharedBake();report.Teardowns.Add(pair.CaptureTeardown);
        var probeBytes=probe.Asset.Save();var visibilityBytes=visibility.Asset.Save();
        Check("shared-capture-separate-full-bytes-"+name,probeBytes.AsSpan().SequenceEqual(pair.Probe.Save())&&visibilityBytes.AsSpan().SequenceEqual(pair.Visibility.Save())
            &&probe.CapturedRadiance.ContentSha256==pair.ProbeBake.CapturedRadiance.ContentSha256,
            "Standalone Probe/Visibility paths and the shared pair retain all captured radiance, saved Cubes and creation receipts.");
        Check("shared-capture-single-owner-"+name,probe.CapturedFaces+visibility.CapturedFaces==12&&pair.TotalCaptureFaces==6&&pair.DedicatedCaptureRenderers==1
            &&pair.VisibilityBake.CapturedFaces==0&&ReferenceEquals(pair.CaptureTeardown,pair.VisibilityBake.Teardown)
            &&pair.CaptureTeardown.Created<probe.Teardown.Created+visibility.Teardown.Created,
            "One real native owner is counted once; nested observations identify that same teardown rather than two independent owners.");
        Check("shared-capture-timings-"+name,pair.Timings.CaptureMilliseconds>0&&pair.Timings.ConvolutionMilliseconds>=0&&pair.Timings.VisibilityMilliseconds>=0
            &&pair.Timings.CaptureMilliseconds+pair.Timings.ConvolutionMilliseconds<=pair.Timings.RadianceMilliseconds+.01,
            "Capture and convolution describe the new Radiance stage; wall observations are not deadlines.");
        pair.Visibility.RequireCurrentSource(pair.Probe,package,source);
        File.WriteAllBytes(Path.Combine(output,name+"-shared.spb"),pair.Probe.Save());File.WriteAllBytes(Path.Combine(output,name+"-shared.spv"),pair.Visibility.Save());
        summary.Compatibility.Add(new(name,separateMilliseconds,pair.Timings,probe.Asset.ContentSha256,visibility.Asset.ContentSha256,
            pair.Probe.ContentSha256,pair.Visibility.ContentSha256,12,6,probe.Teardown.Created+visibility.Teardown.Created,pair.CaptureTeardown.Created));
        return pair;
    }
}

internal sealed record SceneTuningCompatibilityMetric(string Name,double SeparateCaptureMilliseconds,StaticProbePairBakeTimings SharedTimings,
    string SeparateProbeSha256,string SeparateVisibilitySha256,string SharedProbeSha256,string SharedVisibilitySha256,
    int SeparateCaptureFaces,int SharedCaptureFaces,long SeparateCreatedResources,long SharedCreatedResources);
