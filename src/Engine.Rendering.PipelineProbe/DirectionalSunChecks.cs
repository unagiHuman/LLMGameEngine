using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static (ForwardCamera Camera,RenderLight Light) DirectionalSunCamera(float x,float y,float z)
    {
        var camera=ForwardCamera.Create(new(0,0,4),Vector3.Zero,new(x,y,z),Vector3.Zero);
        var light=RenderLight.Directional("sun",camera.DirectionToLight,Vector3.One,2,true);
        return (camera with{DirectionToLight=light.DirectionToLight},light);
    }
    private static int DirectionalSunRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try{AuthoringCatalogCpuChecks();DirectionalSunGpu(options["--engine-root"],options["--shaders"],output,report);report.Status="passed";report.GpuStatus="passed";}
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));return report.Status=="passed"?0:1;
    }
    private static void DirectionalSunGpu(string engine,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(128,128,128,128);
        using var cooker=new ShaderDevelopmentCooker(engine,Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        var (camera,light)=DirectionalSunCamera(2,3,8);RenderDirectionalShadow? original=null;RenderShaderDefinition? material=null;
        var build=job.Build(c=>
        {
            original=c.DirectionalShadow("sunMap","world",light,camera.LightViewProjection,128,.001f,1);
            material=ShadowMaterial(original,new RenderLighting([light]));c.Material("shadowed",material);
            var view=c.Forward("geometry","world","view");var reader=new RenderShaderBuilder();var rg=reader.Graph;var ruv=rg.Input<ShaderFloat2>("uv");var depth=rg.SampleDepth(reader.Depth("sceneDepth",view.Depth),ruv);
            var position=RenderViewShader.Reconstruct(rg,ruv,depth).WorldPosition;var shadow=reader.Shadow("sunDepth",original);var visibility=rg.ShadowVisibility(shadow,position);
            var shaded=c.Color("sun-shared-reader",view.Color,reader.Build("sunSharedReader",rg.Scale(rg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),rg.Add(rg.Constant(.5f),rg.Scale(visibility,rg.Constant(.5f))))));
            var history=c.Resources.History("sun-history");var b=new RenderShaderBuilder();var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");var mix=b.Uniform("mixWeight",0f);
            var color=c.Color("sun-history",shaded,b.Build("sunHistory",g.Lerp(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),g.Sample(b.History("previous",history,TextureFilter.Nearest),uv,g.Constant(0f)),mix.Expression)));c.Resources.StoreHistory(history,color);return color;
        },RenderTargetProfile.WindowsLight,session.Capabilities);
        Check("sun-build",build.Succeeded,string.Join(';',build.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        var scene=ShadowScene(report.BuildHash,material).WithCamera(camera);var applied=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,scene,"world",build.MaterialPrograms);
        Check("sun-apply",applied.Applied,applied.Code??"Applied");if(applied.PreviousTeardown is{} previous)report.Teardowns.Add(previous);
        _=session.Capture(scene.ToForwardFrameInput());var oldCapture=session.Capture(scene.ToForwardFrameInput());var oldImage=session.ReadPipelineTensor("extracted");var oldHistory=session.ReadColorHistory("sun-history");var oldHistoryState=session.InspectColorHistory().Single();var oldShadow=session.InspectDirectionalShadows().Single();long oldRevision=session.Revision;
        var (camera2,light2)=DirectionalSunCamera(-3,2,8);var next=new RenderDirectionalShadow("sunMap","world",light2,camera2.LightViewProjection,128,.001f,1);var nextFrame=scene.WithCamera(camera2);
        VolumeFogReject("sun-old-setter-direction",()=>job.SetDirectionalShadowValues(session,session.Revision,next,nextFrame),"RENDER_SHADOW_VALUES_LAYOUT");
        var lightOnly=material!.MaterialBinding("shadowed").WithLighting(new RenderLighting([light2]));
        VolumeFogReject("sun-old-light-only",()=>MaterialShaderAuthoring.ValidateBinding(material.Program,lightOnly),"MATERIAL_SHADOW_LIGHT");
        VolumeFogReject("sun-mismatched-pair",()=>_=new RenderDirectionalSunValues(original!,light,next),"RENDER_SUN_DIRECTION_MISMATCH");
        var foreignOwner=new RenderDirectionalShadow("sunMap","world",light,camera.LightViewProjection,128,.001f,1);
        VolumeFogReject("sun-foreign-owner",()=>job.SetDirectionalSunValues(session,session.Revision,new(foreignOwner,light2,next),nextFrame),"RENDER_SUN_OWNER");
        var resized=new RenderDirectionalShadow("sunMap","world",light2,camera2.LightViewProjection,129,.001f,1);
        VolumeFogReject("sun-layout",()=>job.SetDirectionalSunValues(session,session.Revision,new(original!,light2,resized),nextFrame),"RENDER_SHADOW_VALUES_LAYOUT");
        var dependencies=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"sun-history",new Dictionary<string,float[]>{{"mixWeight",[.4f]}}}};
        session.SetDirectionalSunWriteFaultForTests(n=>{if(n==4)throw new InvalidOperationException("injected sun write failure");});bool failed=false;
        try{_=job.SetDirectionalSunValues(session,session.Revision,new(original!,light2,next),nextFrame,dependencies);}catch(InvalidOperationException e)when(e.Message=="injected sun write failure"){failed=true;}finally{session.SetDirectionalSunWriteFaultForTests(null);}
        var afterFault=session.InspectDirectionalShadows().Single();
        bool sameOwner=(afterFault with{ViewProjection=Array.Empty<float>()})==(oldShadow with{ViewProjection=Array.Empty<float>()})&&afterFault.ViewProjection.SequenceEqual(oldShadow.ViewProjection);
        bool sameHistory=session.InspectColorHistory().Single()==oldHistoryState&&session.ReadColorHistory("sun-history").SequenceEqual(oldHistory);
        bool sameOutput=session.ReadPipelineTensor("extracted").SequenceEqual(oldImage);
        bool sameUniform=session.ExportColorPipeline().Inspect().Single(p=>p.Id=="user-sun-history").Uniforms["mixWeight"][0]==0f;
        Check("sun-rollback",failed&&session.Revision==oldRevision&&sameOwner&&sameHistory&&sameOutput&&sameUniform,$"Injected failure after Shadow, Light, shared reader and Uniform writes: fault={failed}, revision={session.Revision==oldRevision}, owner={sameOwner}, history={sameHistory}, output={sameOutput}, uniform={sameUniform}.");
        var afterCapture=session.Capture(scene.ToForwardFrameInput());
        Check("sun-rollback-image",afterCapture.ColorRgba.SequenceEqual(oldCapture.ColorRgba),"A new draw after rollback has the same pixels with history weight zero.");
        oldHistoryState=session.InspectColorHistory().Single();
        long created=session.Resources().Created,allocation=session.Resources().AllocationBytes,cooks=cooker.CookCount;
        var receipt=job.SetDirectionalSunValues(session,session.Revision,new(original!,light2,next),nextFrame,dependencies);
        Check("sun-receipt",receipt.Revision==oldRevision+1&&receipt.Diagnostics.Any(d=>d.Code=="RENDER_SUN_DEPENDENCIES_UNVERIFIED")&&session.InspectColorHistory().Single()==oldHistoryState,"Explicit transaction reports independent dependencies and preserves warm History.");
        var image=session.Capture(nextFrame.ToForwardFrameInput());var observed=session.InspectDirectionalShadows().Single();
        Check("sun-update",observed.ContentSha256==next.ContentSha256&&observed.Image==oldShadow.Image&&session.Resources().Created==created&&session.Resources().AllocationBytes==allocation&&cooker.CookCount==cooks,"Sun and named shadow use the existing map, pipeline and Cook products.");
        Check("sun-shared-reader",session.ExportColorPipeline().Inspect().Single(p=>p.Id=="user-sun-shared-reader").Samples.Single(s=>s.Kind.Contains("shadow",StringComparison.OrdinalIgnoreCase)).ContentSha256==next.ContentSha256,"A generic Color reader retains the same producer and accepted shadow metadata.");
        Check("sun-uniform",session.ExportColorPipeline().Inspect().Single(p=>p.Id=="user-sun-history").Uniforms["mixWeight"][0]==.4f,"Explicit dependent Color uniform was committed.");
        VolumeFogReject("sun-old-setter-after-rotation",()=>job.SetDirectionalShadowValues(session,session.Revision,original!,scene),"RENDER_SHADOW_VALUES_LAYOUT");
        var current=new RenderDirectionalSunValues(original!,light2,next);var watch=new Stopwatch();double total=0;var gpu=new List<double>();
        for(int i=0;i<120;i++)
        {
            var (cam,sun)=DirectionalSunCamera(-3+6f*i/119,2,8);var map=new RenderDirectionalShadow("sunMap","world",sun,cam.LightViewProjection,128,.001f,1);var moving=scene.WithCamera(cam);
            watch.Restart();_=job.SetDirectionalSunValues(session,session.Revision,new(current.Owner,sun,map),moving);watch.Stop();total+=watch.Elapsed.TotalMilliseconds;
            var draw=session.Capture(moving.ToForwardFrameInput());var stamps=draw.GpuTimestamps;
            if(stamps.Length>0&&stamps[0].StartTicks is{} start&&stamps[^1].EndTicks is{} end&&stamps[0].ValidBits>0)
            {int bits=(int)stamps[0].ValidBits;ulong mask=bits>=64?ulong.MaxValue:(1UL<<bits)-1;gpu.Add(((end-start)&mask)*stamps[0].PeriodNanoseconds/1_000_000.0);}
            current=new(original!,sun,map);
            if(session.Resources().Created!=created||session.Resources().AllocationBytes!=allocation||cooker.CookCount!=cooks)throw new RenderContractException("VERIFY_SUN_WARM_ALLOCATIONS");
        }
        using(var stream=File.Create(Path.Combine(output,"timing.json")))using(var json=new Utf8JsonWriter(stream))
        {json.WriteStartObject();json.WriteNumber("frames",120);json.WriteNumber("cpuUpdateMeanMilliseconds",total/120);json.WriteNumber("gpuPipelineSamples",gpu.Count);if(gpu.Count==0)json.WriteNull("gpuPipelineMeanMilliseconds");else json.WriteNumber("gpuPipelineMeanMilliseconds",gpu.Average());json.WriteString("note","GPU spans the first-to-last pipeline query including shadow, drawing and capture, not an isolated CPU value update.");json.WriteEndObject();}
        Check("sun-continuous",session.Resources().Created==created&&session.Resources().AllocationBytes==allocation&&cooker.CookCount==cooks,"120 warm updates created no native resource or Cook product.");
        session.Dispose();report.Teardowns.Add(session.Resources());Check("sun-reclaimed",session.Resources().Live==0&&session.Resources().AllocationBytes==0,"All renderer resources reclaimed.");
        DirectionalSunUnsupportedGpu(cooker,shaders,report);
    }

    private static void DirectionalSunUnsupportedGpu(ShaderDevelopmentCooker cooker,string shaders,PipelineReport report)
    {
        var surface=DeferredSurface();var material=cooker.CookMaterial(surface,screenData:true).Package;var geometry=cooker.CookGBuffer(surface,RenderGBufferLayout.Standard).Package;
        var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(FogWidth,FogHeight,FogWidth,FogHeight);
        var shadow=ShadowFogMap(false);var b=new RenderGBufferLightingBuilder(geometry.Layout);var handle=b.Shadow("sunDepth",shadow);
        var definition=b.BuildRadiance("sunStandalone",b.Graph.Scale(b.Graph.Constant(Vector3.One,ShaderSemantic.LinearColor),b.Graph.ShadowVisibility(handle,b.Pixel.WorldPosition)),false);
        var package=cooker.CookGBufferLighting(definition).Package;var scene=ShadowFogScene(report.BuildHash);
        using(var renderer=new ForwardRenderer(paths,settings,effects))
        {
            var geometryOwner=renderer.CreateGBufferProducer("sunStandaloneGeometry","world","view",geometry,null,FogWidth,FogHeight);
            var lightingOwner=renderer.CreateGBufferLightingProducer("sunStandaloneLighting",geometryOwner,package,definition.Binding);var before=renderer.InspectGBufferLightingShadows(lightingOwner).Single();var resources=renderer.Resources();
            VolumeFogReject("sun-standalone",()=>renderer.SetDirectionalSunValues(new(shadow,FogSun,shadow),scene.ToForwardFrameInput()),"RENDER_SUN_STANDALONE_UNSUPPORTED");
            var after=renderer.InspectGBufferLightingShadows(lightingOwner).Single();Check("sun-standalone-retained",before.Image==after.Image&&before.ContentSha256==after.ContentSha256&&renderer.Resources().Created==resources.Created,"Independent owner and native resources were retained.");
            renderer.ReleaseGBufferLightingProducer(lightingOwner);renderer.ReleaseGBufferProducer(geometryOwner);renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        var job=new RenderAuthoringJob(cooker);using(var deferred=job.CreateSession(paths,settings,effects))
        {
            RenderDirectionalShadow? declared=null;var applied=job.TryApply(deferred,deferred.Revision,scene,"world",settings,effects,c=>ShadowFogCompose(c,true,false,8,(_,s)=>declared=s),FogDeferredProfile);
            Check("sun-deferred-setup",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Deferred setup applied.");if(applied.Application?.PreviousTeardown is{} old)report.Teardowns.Add(old);
            var before=deferred.Capture(scene.ToForwardFrameInput());long revision=deferred.Revision;var resources=deferred.Resources();
            VolumeFogReject("sun-deferred",()=>job.SetDirectionalSunValues(deferred,deferred.Revision,new(declared!,FogSun,declared!),scene),"RENDER_SUN_DEFERRED_BINDING_REQUIRED");
            var after=deferred.Capture(scene.ToForwardFrameInput());Check("sun-deferred-retained",deferred.Revision==revision&&before.ColorRgba.SequenceEqual(after.ColorRgba)&&deferred.Resources().Created==resources.Created,"Deferred rejection preserves its owner, revision and image.");
            deferred.Dispose();report.Teardowns.Add(deferred.Resources());
        }
        Check("sun-unsupported-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"Forward, independent and Deferred owners reclaim all native resources.");
    }
}
