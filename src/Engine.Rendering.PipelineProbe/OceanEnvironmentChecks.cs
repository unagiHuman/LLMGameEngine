using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void OceanEnvironmentGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var recipe=PriorityFft(n:16,chop:.3f);var scene=WaterScene(report.BuildHash,recipe);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        var model=new AtmosphereModel(new(){ObserverAltitudeMetres=1000,MetresPerWorldUnit=100,SolarIrradiance=new Vector3(30),SunDirection=Vector3.Normalize(new Vector3(.15f,.9f,.1f))});
        var sky=AtmosphereSky.Create(model,8);var cloud=new OceanReflectionCloud{MaximumDistanceWorldUnits=32,Medium=new(){LayerMinimum=new(-20,1,-20),LayerMaximum=new(20,8,20),Coverage=.8f,SunDirection=model.Parameters.SunDirection,SolarIrradiance=model.DirectSunIrradiance}};
        using var session=job.CreateSession(paths,settings,effects);OceanEnvironmentReflectionComposition? reflection=null;
        RenderColor Compose(RenderAuthoringComposer c,OceanEnvironmentReflectionOptions options,OceanReflectionCloud? selectedCloud)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);recipe.Compose(c,"fft","water");
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:RenderGBufferLayout.StandardHalf),
                memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:RenderGBufferLayout.StandardHalf))]);
            reflection=OceanEnvironmentReflectionAuthoring.Build(c,view,"environment",sky,options,selectedCloud);
            var background=AtmosphereSkyAuthoring.Build(c,view,view.Layers["background"].Color,"sky",sky).Output;
            return WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",new(){FoamStrength=0},reflection.Output,background).Color;
        }
        try
        {
            float[]? mirror=null;
            foreach(var mode in new[]{"mirror","ggx","cloud"})
            {
                var options=mode=="ggx"?new OceanEnvironmentReflectionOptions{Quality=OceanEnvironmentReflectionQuality.Ggx8,Roughness=.2f}:new();
                var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,options,mode=="cloud"?cloud:null),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(result,report);Check("ocean-environment-apply-"+mode,result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                session.Draw(input);var hdr=session.ReadPipelineTensor(reflection!.Output.ResourceId);
                Check("ocean-environment-finite-"+mode,hdr.All(float.IsFinite)&&hdr.Where((_,i)=>i%4!=3).Any(v=>v>0),"Actual same-view Sky/Sun incident radiance and optional reflected-ray cloud are finite HDR.");
                if(mode=="mirror")mirror=hdr;
                else Check("ocean-environment-distinct-"+mode,!hdr.SequenceEqual(mirror!),"GGX and world-ray cloud produce measurable results on the current deformed water.");
                if(mode=="ggx")
                {
                    int cooked=cooker.CookCount;long created=session.Resources().Created;
                    job.SetParameters(session,session.Revision,reflection.SkyPassId,reflection.WithRoughness(.35f));session.Draw(input);
                    Check("ocean-environment-roughness-update",cooker.CookCount==cooked&&session.Resources().Created==created&&!hdr.SequenceEqual(session.ReadPipelineTensor(reflection.Output.ResourceId)),"Fixed GGX Shader accepts numeric roughness without Cook or resource allocation.");
                }
                var capture=session.Capture(input);PngCapture.Write(Path.Combine(output,"environment-"+mode+".png"),capture.ColorRgba,OceanWidth,OceanHeight);
                var owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"environment-"+mode+".dpv"),owned);
                using(var cold=DevelopmentPipelinePackage.Load(owned).CreateRenderer())
                {try{Check("ocean-environment-owned-"+mode,cold.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(capture.ColorRgba),"Sky/source/cloud resources restore compiler-free from the same owned candidate.");}finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}}
            }
            long revision=session.Revision;var before=session.Capture(input);var invalid=job.TryApply(session,revision,scene,"world",settings,effects,
                c=>Compose(c,new(){Quality=OceanEnvironmentReflectionQuality.Ggx8,Roughness=.2f},cloud),RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(invalid,report);Check("ocean-environment-filtered-cloud-rejected",!invalid.Applied&&invalid.Diagnostics.Any(d=>d.Code=="OCEAN_REFLECTION_FILTERED_CLOUD_UNSUPPORTED")&&session.Revision==revision&&session.Capture(input).ColorRgba.SequenceEqual(before.ColorRgba),"Unfiltered cloud over filtered Sky requires explicit opt-in; failed candidate retains old output.");
            var ordinary=session.Draw(input);Check("ocean-environment-ordinary",ordinary.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal display transfers no image or tensor.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
