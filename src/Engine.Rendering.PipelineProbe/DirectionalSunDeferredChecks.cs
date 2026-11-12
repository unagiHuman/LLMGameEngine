using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int DirectionalSunDeferredRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try{DirectionalSunDeferredGpu(options["--engine-root"],options["--shaders"],output,report);report.Status="passed";report.GpuStatus="passed";}
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));return report.Status=="passed"?0:1;
    }

    private static void DirectionalSunDeferredGpu(string engine,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(128,128,128,128);
        using var cooker=new ShaderDevelopmentCooker(engine,Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        static (ForwardCamera,RenderLight) View(float x,float y)
        {var camera=ForwardCamera.Create(new(6,4,8),Vector3.Zero,new(x,y,4),Vector3.Zero);var sun=RenderLight.Directional("sun",camera.DirectionToLight,new(1,.7f,.4f),2,true);return(camera with{DirectionToLight=sun.DirectionToLight},sun);}
        static RenderDirectionalShadow Fit(ForwardCamera camera,RenderLight sun)=>RenderShadowCascadeFitting.Fit("sunMaps","world",sun,camera,.1f,[5f,15f,40f],[64,64,64]);
        var (camera,light)=View(5,9);var rig=new RenderLighting([light,RenderLight.Directional("fill",Vector3.UnitY,new(.1f,.8f,.3f),.6f)]);
        var medium=new VolumetricCloudParameters{LayerMinimum=new(-8,2,-8),LayerMaximum=new(8,5,8),ExtinctionPerWorldUnit=new(.2f,.3f,.4f),Coverage=.6f,SunDirection=light.DirectionToLight};
        var fitted=Fit(camera,light);RenderDirectionalShadow? owner=null;var recipe=new GroundRecipe();
        var scene=GroundScene(report.BuildHash,geometryShadow:true).WithCamera(camera);
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
        {
            c.Material("groundMaterial",GroundSurface());owner=c.DirectionalCascades(fitted.Id,"world",light,camera,fitted.Cascades,fitted.BlendFraction);
            var main=GroundLighting(rig,medium,shadow:owner);recipe.Main=main.Composition;recipe.MainDefinition=main.Definition;
            recipe.Outputs["transmission"]=GroundLighting(rig,medium,"transmission",shadow:owner);
            recipe.Outputs["other"]=GroundLighting(rig,medium,"other",shadow:owner);
            recipe.Source=c.Deferred("ground","world","view",main.Definition,outputs:recipe.Outputs.ToDictionary(p=>p.Key,p=>p.Value.Definition));
            var history=c.Resources.History("sun2-history");var b=new RenderShaderBuilder();var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");var mix=b.Uniform("mixWeight",0f);
            var result=c.Color("sun2-history",recipe.Source.Color,b.Build("sun2History",g.Lerp(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),g.Sample(b.History("previous",history,TextureFilter.Nearest),uv,g.Constant(0f)),mix.Expression)));
            c.Resources.StoreHistory(history,result);return result;
        },RenderTargetProfile.WindowsDeferred);
        Check("sun2-deferred-cloud-cascade-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Deferred cloud with three fitted cascades applied.");if(applied.Application?.PreviousTeardown is{} previous)report.Teardowns.Add(previous);
        ForwardRenderer? profiled=null;
        if(Environment.GetEnvironmentVariable("SUN2_TEST_PROFILE")=="1")
        {
            // Probe-only activation of the existing opt-in source-stage queries; no rendering checks or synchronization are changed.
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            profiled=(ForwardRenderer)(typeof(PipelineDevelopmentSession).GetField("current",flags)?.GetValue(session)??throw new InvalidOperationException("Profile renderer missing."));
            if(!profiled.IsGpuProfilingEnabled)throw new InvalidOperationException("Enable the existing GPU profile directory before creating the renderer.");
            (typeof(ForwardRenderer).GetField("_gpuProfileActive",flags)??throw new InvalidOperationException("Profile activation missing.")).SetValue(profiled,true);
        }
        _=session.Capture(scene.ToForwardFrameInput());var oldCapture=session.Capture(scene.ToForwardFrameInput());var oldPixels=session.ReadPipelineTensor("extracted");var oldTransmission=session.ReadPipelineTensor(recipe.Source.Lighting["transmission"].ResourceId);var oldOther=session.ReadPipelineTensor(recipe.Source.Lighting["other"].ResourceId);var oldHistory=session.ReadColorHistory("sun2-history");var history=session.InspectColorHistory().Single();var oldShadows=session.InspectDeferredShadows();var oldLighting=session.InspectDeferredLighting().BindingSha256;var oldOutputs=recipe.Outputs.Keys.ToDictionary(k=>k,k=>session.InspectDeferredOutput(k).BindingSha256);long revision=session.Revision;
        var (camera2,light2)=View(-5,5);var next=Fit(camera2,light2);var nextFrame=scene.WithCamera(camera2);var nextRig=rig.WithLight(light2);var nextMedium=medium with{SunDirection=light2.DirectionToLight};
        RenderDirectionalSunDeferredValues Values(RenderLighting lights,VolumetricCloudParameters cloud,RenderDirectionalShadow map)
            =>new(recipe.Main.WithSource(recipe.MainDefinition,lights,cloud,map),recipe.Outputs.ToDictionary(p=>p.Key,p=>p.Value.Composition.WithSource(p.Value.Definition,lights,cloud,map)));
        var candidate=Values(nextRig,nextMedium,next);
        var staleCloud=candidate.Main!.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);staleCloud["cloudGroundSun"]=[medium.SunDirection.X,medium.SunDirection.Y,medium.SunDirection.Z];
        var staleDefinition=candidate.Main.WithBinding(candidate.Main.Binding.WithUniforms(staleCloud));
        VolumeFogReject("sun2-stale-cloud-uniform",()=>job.SetDirectionalSunValues(session,revision,new(owner!,light2,next),nextFrame,new(staleDefinition,candidate.Outputs),null),"CLOUD_GROUND_SUN_DIRECTION");
        var staleEnergy=candidate.Main.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);staleEnergy["cloudGroundRadiance"]=[0,0,0];
        var staleEnergyDefinition=candidate.Main.WithBinding(candidate.Main.Binding.WithUniforms(staleEnergy));
        VolumeFogReject("sun2-stale-cloud-radiance",()=>job.SetDirectionalSunValues(session,revision,new(owner!,light2,next),nextFrame,new(staleEnergyDefinition,candidate.Outputs),null),"CLOUD_GROUND_SOLAR_RADIANCE");
        var invalidCloud=candidate.Main.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);invalidCloud["cloudGroundCoverage"]=[2f];
        var invalidCloudDefinition=candidate.Main.WithBinding(candidate.Main.Binding.WithUniforms(invalidCloud));
        VolumeFogReject("sun2-invalid-cloud-medium",()=>job.SetDirectionalSunValues(session,revision,new(owner!,light2,next),nextFrame,new(invalidCloudDefinition,candidate.Outputs),null),"CLOUD_DENSITY_VALUES");
        VolumeFogReject("sun2-old-light-only",()=>_=recipe.MainDefinition.WithLighting(recipe.MainDefinition.Lighting!.WithLight(light2.WithIntensity(0))),"GBUFFER_LIGHTING_SHADOW_LIGHT");
        VolumeFogReject("sun2-old-shadow-only",()=>job.SetDirectionalShadowValues(session,revision,next,nextFrame),"RENDER_SHADOW_VALUES_LAYOUT");
        VolumeFogReject("sun2-cloud-direction",()=>_=recipe.Main.WithSource(recipe.MainDefinition,nextRig,medium,next),"CLOUD_GROUND_SUN_DIRECTION");
        VolumeFogReject("sun2-cloud-shadow-direction",()=>_=recipe.Main.WithSource(recipe.MainDefinition,nextRig,nextMedium,owner),"CLOUD_GROUND_GEOMETRY_SHADOW");
        VolumeFogReject("sun2-missing-closure",()=>job.SetDirectionalSunValues(session,revision,new(owner!,light2,next),nextFrame,new(candidate.Main),null),"RENDER_SUN_DEFERRED_BINDING_REQUIRED");
        var foreign=Fit(camera,light);VolumeFogReject("sun2-foreign-owner",()=>job.SetDirectionalSunValues(session,revision,new(foreign,light2,next),nextFrame,candidate,null),"RENDER_SUN_OWNER");
        var sizeChange=RenderShadowCascadeFitting.Fit("sunMaps","world",light2,camera2,.1f,[5f,15f,40f],[64,64,128]);
        VolumeFogReject("sun2-cascade-shape",()=>job.SetDirectionalSunValues(session,revision,new(owner!,light2,sizeChange),nextFrame,candidate,null),"RENDER_SHADOW_VALUES_LAYOUT");
        var uniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"sun2-history",new Dictionary<string,float[]>{{"mixWeight",[.4f]}}}};
        foreach(int stopAfter in new[]{5,10})
        {
            session.SetDirectionalSunWriteFaultForTests(n=>{if(n==stopAfter)throw new InvalidOperationException("injected deferred sun failure");});bool fault=false;
            try{_=job.SetDirectionalSunValues(session,revision,new(owner!,light2,next),nextFrame,candidate,uniforms);}catch(InvalidOperationException e)when(e.Message=="injected deferred sun failure"){fault=true;}finally{session.SetDirectionalSunWriteFaultForTests(null);}
            var afterShadows=session.InspectDeferredShadows();
            Check("sun2-rollback-"+stopAfter,fault&&session.Revision==revision&&session.ReadPipelineTensor("extracted").SequenceEqual(oldPixels)&&session.ReadPipelineTensor(recipe.Source.Lighting["transmission"].ResourceId).SequenceEqual(oldTransmission)&&session.ReadPipelineTensor(recipe.Source.Lighting["other"].ResourceId).SequenceEqual(oldOther)&&session.ReadColorHistory("sun2-history").SequenceEqual(oldHistory)&&session.InspectColorHistory().Single()==history&&session.InspectDeferredLighting().BindingSha256==oldLighting&&oldOutputs.All(p=>session.InspectDeferredOutput(p.Key).BindingSha256==p.Value)&&afterShadows.Select(s=>s.Image).SequenceEqual(oldShadows.Select(s=>s.Image))&&afterShadows.Select(s=>s.ContentSha256).SequenceEqual(oldShadows.Select(s=>s.ContentSha256)),"Partial Deferred upload restores every output, shadow, light, owner, revision and History.");
        }
        Check("sun2-rollback-image",session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(oldCapture.ColorRgba),"Redraw after injected failure retains exact image.");
        long created=session.Resources().Created,allocated=session.Resources().AllocationBytes,cooks=cooker.CookCount;double cpu=0;var watch=new Stopwatch();var gpu=new List<double>();var sourceGpu=new List<double>();var sourcePostSpan=new List<double>();
        for(int i=0;i<120;i++)
        {
            var (cam,sun)=View(5-10f*i/119,9-6f*i/119);var map=Fit(cam,sun);var lights=rig.WithLight(sun);var cloud=medium with{SunDirection=sun.DirectionToLight};var prepared=Values(lights,cloud,map);var frame=scene.WithCamera(cam);
            watch.Restart();var receipt=job.SetDirectionalSunValues(session,session.Revision,new(owner!,sun,map),frame,prepared,null);watch.Stop();cpu+=watch.Elapsed.TotalMilliseconds;
            Check("sun2-update-warning-"+i,receipt.Diagnostics.Any(d=>d.Code=="RENDER_SUN_DEPENDENCIES_UNVERIFIED"),"Unknown authored dependencies remain explicit.");
            var captured=session.Capture(frame.ToForwardFrameInput());var stamps=captured.GpuTimestamps;
            if(stamps.Length>0&&stamps[0].StartTicks is{} start&&stamps[^1].EndTicks is{} end&&stamps[0].ValidBits>0){int bits=(int)stamps[0].ValidBits;ulong mask=bits>=64?ulong.MaxValue:(1UL<<bits)-1;gpu.Add(((end-start)&mask)*stamps[0].PeriodNanoseconds/1_000_000.0);}
            if(profiled is not null)
            {
                var stages=profiled.LastDeferredGpuStageTimings();
                if(stages.Length>0&&stages.All(s=>s.Milliseconds.HasValue))sourceGpu.Add(stages.Sum(s=>s.Milliseconds!.Value));
                if(stages.Length>0&&stamps.Length>0&&stages[0].Timestamp.StartTicks is{} sourceStart&&stamps[^1].EndTicks is{} postEnd&&stages[0].Timestamp.QueryResult==0&&stamps[^1].QueryResult==0&&stages[0].Timestamp.ValidBits==stamps[^1].ValidBits&&stages[0].Timestamp.PeriodNanoseconds==stamps[^1].PeriodNanoseconds&&stages[0].Timestamp.ValidBits>0)
                {int bits=(int)stages[0].Timestamp.ValidBits;ulong mask=bits>=64?ulong.MaxValue:(1UL<<bits)-1;sourcePostSpan.Add(((postEnd-sourceStart)&mask)*stages[0].Timestamp.PeriodNanoseconds/1_000_000.0);}
            }
            if(i==119){var exported=session.ExportColorPipeline().Deferred!;var expected=new[]{sun.Direction.X,sun.Direction.Y,sun.Direction.Z};Check("sun2-cloud-closure",exported.Binding.Uniforms["cloudGroundSun"].SequenceEqual(expected)&&exported.Outputs.Values.All(o=>o.Binding.Uniforms["cloudGroundSun"].SequenceEqual(expected))&&exported.Binding.Shadows.Values.Single().ContentSha256==map.ContentSha256,"Every Deferred cloud medium and the fitted shadow use the same exact Sun direction.");}
            if(session.Resources().Created!=created||session.Resources().AllocationBytes!=allocated||cooker.CookCount!=cooks)throw new RenderContractException("VERIFY_SUN2_WARM_ALLOCATIONS");
        }
        using(var stream=File.Create(Path.Combine(output,"timing.json")))using(var json=new Utf8JsonWriter(stream)){json.WriteStartObject();json.WriteNumber("frames",120);json.WriteNumber("cpuUpdateMeanMilliseconds",cpu/120);json.WriteNumber("gpuFrameSamples",gpu.Count);if(gpu.Count>0)json.WriteNumber("gpuFrameMeanMilliseconds",gpu.Average());else json.WriteNull("gpuFrameMeanMilliseconds");json.WriteString("gpuScope","Deferred Post timestamps only; source stages and update excluded");json.WriteNumber("gpuSourceSamples",sourceGpu.Count);if(sourceGpu.Count>0)json.WriteNumber("gpuSourceStageSumMeanMilliseconds",sourceGpu.Average());else json.WriteNull("gpuSourceStageSumMeanMilliseconds");json.WriteNumber("gpuSourcePostSpanSamples",sourcePostSpan.Count);if(sourcePostSpan.Count>0)json.WriteNumber("gpuSourcePostSpanMeanMilliseconds",sourcePostSpan.Average());else json.WriteNull("gpuSourcePostSpanMeanMilliseconds");json.WriteString("profilingScope","Opt-in existing source queries enabled by the probe; source stage sum can include overlap; source-to-Post span includes GPU gaps, not isolated update");json.WriteNumber("nativeCreatedAfterWarmup",session.Resources().Created-created);json.WriteNumber("allocationByteChange",session.Resources().AllocationBytes-allocated);json.WriteNumber("cooksAfterWarmup",cooker.CookCount-cooks);json.WriteEndObject();}
        if(profiled is not null)Check("sun2-source-gpu-samples",sourceGpu.Count==120&&sourcePostSpan.Count==120,"Source stages and source-to-Post timestamp spans are available for every measured update.");
        session.Dispose();report.Teardowns.Add(session.Resources());Check("sun2-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"All Deferred, cloud and cascade resources reclaimed.");
    }
}
