using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;
internal static partial class Program
{
    private static int DeferredPipelineRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        string output=options["--output"];if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try{DeferredPipelineGpu(new(options["--engine-root"],Path.Combine(output,"cook")),options["--shaders"],output,report);report.Status="passed";report.GpuStatus="passed";}
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static (RenderShaderDefinition Shader,RenderShaderParameter<ShaderFloat> Gain) DeferredColor(float gain=.8f)
    {
        var b=new RenderShaderBuilder();var value=b.Uniform("postGain",gain);
        return(b.Build("deferredPost",b.Graph.Scale(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),value.Expression)),value);
    }
    private static RenderColor DeferredCompose(RenderAuthoringComposer c,RenderGBufferLightingDefinition lighting,RenderShaderDefinition color,RenderShaderDefinition? material=null,bool history=false)
    {
        if(material is not null)c.Material("authored",material);
        var root=c.Deferred("geometry","world","view",lighting,256L*1024*1024);
        var output=c.Color("grade",root.Color,color);
        if(history){var h=c.Resources.History("trail");var b=new RenderShaderBuilder();var uv=b.Graph.Input<ShaderFloat2>("uv");output=c.Color("temporal",output,b.Build("deferredTrail",b.Graph.Lerp(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Graph.Sample(b.History("previous",h),uv,b.Graph.Constant(0f)),b.Graph.Constant(.25f))));c.Resources.StoreHistory(h,output);}
        return output;
    }
    private static void DeferredPipelineGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var surface=DeferredSurface();var material=cooker.CookMaterial(surface).Package;var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(65,49,65,49,true,1,.3f,1.1f,1,1,true);
        var light=DeferredDirect(RenderGBufferLayout.Standard,DeferredRig());var post=DeferredColor();var job=new RenderAuthoringJob(cooker);
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;var scene=GBufferScene(report.BuildHash,null);var input=scene.ToForwardFrameInput();
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>DeferredCompose(c,light.Definition,post.Shader),RenderTargetProfile.WindowsDeferred);
        Check("df-job-apply",applied.Applied&&applied.Build!.Plan!.Deferred is not null,"Public C# auto-Cook connects Surface, authored Compute lighting and Post.");report.Teardowns.Add(applied.Application!.PreviousTeardown!);
        var frame=session.Capture(input);var hdr=session.ReadPipelineTensor("extracted");DeferredOracle("df-hdr-independent",hdr,(p,c,m,r)=>LightOracle(DeferredRig(),p,c,m,r)*.75f,DeferredEmission);
        Check("df-no-forward-or-extract",frame.Graph.Passes.All(p=>p.Id is not("forward-pass" or "shadow-pass" or "extract-pass"))&&frame.Graph.Passes.Any(p=>p.Id=="gbuffer-geometry-raster")&&frame.Graph.Passes.Any(p=>p.Id=="gbuffer-lighting-geometry-compute"),"Executed stages contain Surface raster and authored lighting, with no legacy lit pass.");
        Check("df-aliased-hdr",session.InspectDeferredLighting().OutputBuffer!=0&&frame.Graph.Resources.Count(r=>r.Id=="extracted")==1,"One dedicated HDR allocation is the Post root.");
        float[] cpu=hdr.Select(v=>v*.8f).ToArray();Close("df-authored-color",cpu,session.ReadPipelineTensor("user-color-grade"));cpu=RenderPipelineReference.Bloom(cpu,65,49,settings);Close("df-bloom",cpu,session.ReadPipelineTensor("user-color-target-bloom"));cpu=RenderPipelineReference.ToneColor(cpu,65,49,settings);Close("df-tone",cpu,session.ReadPipelineTensor("user-color-target-tone"));cpu=RenderPipelineReference.Fxaa(cpu,65,49);Close("df-fxaa",cpu,session.ReadPipelineTensor("user-color-target-fxaa"));
        Check("df-packed-output",RenderPipelineReference.ToRgba8(cpu,65,49).Zip(frame.ColorRgba,(a,b)=>Math.Abs(a-b)).Max()<=2,"Post and final packed output match the CPU reference.");
        var draw=session.Draw(input);Check("df-gpu-only",draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal drawing transfers no image to the CPU.");
        var geometryBefore=session.InspectDeferredGeometry();var lightingBeforeRead=session.InspectDeferredLighting();var roi=session.ReadDeferredLighting(20,20,3,2);var ids=session.ReadDeferredGBuffer("objectId",20,20,3,2);
        var geometryAfter=session.InspectDeferredGeometry();var lightingAfterRead=session.InspectDeferredLighting();
        Check("df-integrated-roi-copy-only",roi.Values.Length==24&&ids.ObjectIds.Length==6&&geometryAfter.DrawRevision==geometryBefore.DrawRevision&&geometryAfter.Images.SequenceEqual(geometryBefore.Images)&&lightingAfterRead.Revision==lightingBeforeRead.Revision&&lightingAfterRead.SourceDrawRevision==lightingBeforeRead.SourceDrawRevision&&lightingAfterRead.OutputBuffer==lightingBeforeRead.OutputBuffer,"Public integrated ROI read copies retained G-buffer/HDR without redrawing or advancing revisions; diagnostic staging may be allocated.");
        var ui=session.Capture(input with{Ui=[new(0,0,.25f,.25f,new(0,1,0,1))]});Check("df-ui-final",ui.ColorRgba[0]==0&&ui.ColorRgba[1]==255&&ui.ColorRgba[2]==0,"UI composites after authored Color and effects.");
        int cooked=cooker.CookCount;long created=session.Resources().Created;session.SetDeferredLighting(session.Revision,light.Definition.WithParameter(light.Gain,.5f));job.SetParameters(session,session.Revision,"grade",post.Shader.WithParameter(post.Gain,.6f));_=session.Capture(input);
        DeferredOracle("df-light-current-value",session.ReadPipelineTensor("extracted"),(p,c,m,r)=>LightOracle(DeferredRig(),p,c,m,r)*.5f,DeferredEmission);
        Check("df-values-no-cook-allocation",cooker.CookCount==cooked&&session.Resources().Created==created&&session.ExportColorPipeline().Deferred!.Binding.Uniforms["gain"][0]==.5f,"Accepted lighting and Color values update existing native bindings and export current values.");
        var updatedLights=new RenderLighting([RenderLight.Directional("replacement",Vector3.UnitZ,new(1,.4f,.2f),.8f)]);
        job.SetDeferredLighting(session,session.Revision,light.Definition.WithParameter(light.Gain,.5f).WithLighting(updatedLights));_=session.Capture(input);
        Check("df-current-light-no-cook",session.InspectDeferredLighting().LightCount==1&&session.Resources().Created==created&&cooker.CookCount==cooked,"Changing accepted Light count and values reuses the compiled program and native resources.");
        var stable=session.Capture(input).ColorRgba;byte[] payload=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"pipeline.dpv"),payload);DeferredOwnedCpuChecks(payload);
        Check("df-save-current-repeat",job.SaveCurrent(session).SequenceEqual(payload),"Repeated production SaveCurrent preserves the accepted owned bytes.");
        var loaded=DevelopmentPipelinePackage.Load(payload);Check("df-owned-current-values",loaded.Deferred!.Binding.Uniforms["gain"][0]==.5f&&loaded.ColorPipeline!.Inspect().Single(p=>p.Id=="user-grade").Uniforms["postGain"][0]==.6f,"DPV5 saves accepted values, not original declarations.");
        Check("df-owned-current-light",loaded.Deferred!.Binding.Lighting!.ContentSha256==updatedLights.ContentSha256,"DPV5 owns the current Light count and values after editing.");
        using(var restored=loaded.CreateRenderer()){Check("df-owned-render-exact",restored.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(stable),"Owned products restore exact final pixels.");Reject("df-full-diagnostic-refusal",()=>restored.CapturePipelineDevelopment(input));restored.Dispose();report.Teardowns.Add(restored.Resources());}
        DeferredPipelineChild(output,report.BuildHash,stable);
        // A higher-level API and a low-level Graph reach the same accepted pixels.
        var graph=new RenderTargetCompositionBuilder();var root=graph.Deferred("geometry","world","view",loaded.Deferred);var colored=graph.Colors.Shader("grade",root.Color,loaded.ColorPipeline!.ShaderPackage("user-grade"),new Dictionary<string,float[]>{{"postGain",[.6f]}});var plan=graph.Compile(colored,RenderTargetProfile.WindowsDeferred,session.Capabilities);
        using(var control=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan})){Check("df-public-graph-equivalent",control.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(stable),"Convenience Job and public Graph share execution contracts.");control.Dispose();report.Teardowns.Add(control.Resources());}
        var wrong=job.Build(c=>DeferredCompose(c,light.Definition,post.Shader),RenderTargetProfile.WindowsStandard,session.Capabilities,defaultSurface:surface);Check("df-profile-explicit",!wrong.Succeeded&&wrong.Diagnostics.Length==1,"A Forward-only Profile cannot silently replace Deferred.");
        var guide=job.Build(c=>{var root=c.Deferred("geometry","world","view",light.Definition);var b=new RenderShaderBuilder();return c.Color("guide",root.Color,b.Build("guideReader",b.Graph.Scale(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Graph.Input<ShaderFloat>("cameraDistance"))));},RenderTargetProfile.WindowsDeferred,session.Capabilities,defaultSurface:surface);
        Check("df-depth-view-guide-build",guide.Succeeded,"Depth/View guide readers compile against the same Deferred G-buffer instead of stale Forward attachments.");
        var tiny=new RenderDeferredPipelineDefinition("geometry","world","view",loaded.Deferred.DefaultGeometry,loaded.Deferred.Lighting,loaded.Deferred.Binding,memoryBudget:1048576);var tinyGraph=new RenderTargetCompositionBuilder();var tinyRoot=tinyGraph.Deferred("geometry","world","view",tiny);var tinyPlan=tinyGraph.Compile(tinyRoot.Color,RenderTargetProfile.WindowsDeferred,session.Capabilities);
        var tinyPackage=DevelopmentPipelinePackage.Load(DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,tinyPlan));
        using(var low=tinyPackage.CreateRenderer()){low.Dispose();report.Teardowns.Add(low.Resources());}
        Reject("df-1080p-budget-refusal",()=>tinyPackage.CreateGpuPresentationRenderer());
        var temporal=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>DeferredCompose(c,light.Definition,post.Shader,history:true),RenderTargetProfile.WindowsDeferred);Check("df-history-apply",temporal.Applied,"Color History composes after Deferred HDR.");report.Teardowns.Add(temporal.Application!.PreviousTeardown!);_=session.Capture(input);
        DeferredGraphBudgetCheck(job,session,cooker,settings,effects,scene);
        var historyBefore=session.InspectColorHistory().Single();var lightingBefore=session.InspectDeferredLighting();long revision=session.Revision;
        var badBuilder=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);var divisor=badBuilder.Uniform("divisor",1f);var bad=badBuilder.BuildRadiance("badDeferred",badBuilder.Graph.Scale(badBuilder.Graph.Rgb(badBuilder.Surface.BaseColor),badBuilder.Graph.Divide(badBuilder.Graph.Constant(1f),divisor.Expression)),false).WithParameter(divisor,0f);
        var rejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>DeferredCompose(c,bad,post.Shader,history:true),RenderTargetProfile.WindowsDeferred);
        Check("df-invalid-candidate-retains-warm",!rejected.Applied&&session.Revision==revision&&session.InspectColorHistory().Single()==historyBefore&&session.InspectDeferredLighting()==lightingBefore&&rejected.Application!.CandidateTeardown!.Live==0,"Nonfinite candidate GPU output leaves accepted renderer, Revision and warm History untouched.");report.Teardowns.Add(rejected.Application!.CandidateTeardown!);
        Check("df-lighting-failure-path",rejected.Diagnostics.Single().Code=="DEFERRED_LIGHTING_NONFINITE_RESULT"&&rejected.Diagnostics.Single().Subject=="pass:gbuffer-lighting-geometry-compute"&&rejected.Diagnostics.Single().ConnectionPath.SequenceEqual(new[]{"pass:gbuffer-lighting-geometry-compute","resource:extracted"}),"Failed lighting names the actual authored GPU stage and HDR output for repair.");
        var temporalBytes=job.SaveCurrent(session);using(var cold=DevelopmentPipelinePackage.Load(temporalBytes).CreateRenderer()){Check("df-history-cold-owned",!cold.InspectColorHistory().Single().Valid&&cold.InspectColorHistory().Single().Frames==0,"Saved declaration/current bindings restore with cold History.");_=cold.CaptureComposition(scene,"world");Check("df-history-reaccumulates",cold.InspectColorHistory().Single().Frames==1,"Restored History advances only after successful draw.");cold.Dispose();report.Teardowns.Add(cold.Resources());}
        var named=GBufferMaterial();var namedScene=GBufferScene(report.BuildHash,named.MaterialBinding("authored"));var namedApply=job.TryApply(session,session.Revision,namedScene,"world",settings,effects,c=>DeferredCompose(c,DeferredEnvironment(RenderGBufferLayout.Standard),post.Shader,named),RenderTargetProfile.WindowsDeferred);Check("df-named-cube-apply",namedApply.Applied,"Named bound Surface and Cube IBL enter the public Deferred Job.");report.Teardowns.Add(namedApply.Application!.PreviousTeardown!);_=session.Capture(namedScene.ToForwardFrameInput());byte[] namedPayload=job.SaveCurrent(session);var namedLoaded=DevelopmentPipelinePackage.Load(namedPayload);Check("df-owned-named-cube",namedLoaded.Deferred!.GeometryPrograms.Count==1&&namedLoaded.Deferred.Binding.Cubes.Count==2&&namedLoaded.MaterialPrograms!.Defaults.ContainsKey("authored"),"DPV5 owns named Geometry and current Material defaults plus lighting Cubes.");
        using(var namedRestore=namedLoaded.CreateRenderer()){Check("df-named-owned-exact",namedRestore.CaptureComposition(namedScene,"world").ColorRgba.SequenceEqual(session.Capture(namedScene.ToForwardFrameInput()).ColorRgba),"Bound Surface/Cube products restore exact final pixels.");namedRestore.Dispose();report.Teardowns.Add(namedRestore.Resources());}
        File.WriteAllBytes(Path.Combine(output,"named.dpv"),namedPayload);
        var namedChanged=GBufferMaterial(.123f);var changedScene=GBufferScene(report.BuildHash,namedChanged.MaterialBinding("authored"));_=session.Capture(changedScene.ToForwardFrameInput());var currentNamed=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));Check("df-material-current-save",currentNamed.MaterialPrograms!.Defaults["authored"].Uniforms["rawRoughness"][0]==.123f,"Current accepted Material binding is saved alongside matching named Geometry.");
        using(var restoredNamed=currentNamed.CreateRenderer()){Check("df-material-current-restore",restoredNamed.CaptureComposition(changedScene,"world").ColorRgba.SequenceEqual(session.Capture(changedScene.ToForwardFrameInput()).ColorRgba),"Current Material values redraw exact pixels after owned restore.");restoredNamed.Dispose();report.Teardowns.Add(restoredNamed.Resources());}
        var shadowScene=ShadowScene(report.BuildHash,null);var shadow=job.TryApply(session,session.Revision,shadowScene,"world",settings,effects,c=>{
            var sun=RenderLight.Directional("sun",Vector3.UnitZ,new(1,0,0),2,castShadow:true);var map=c.DirectionalShadow("sunMap","world",sun,ShadowProjection,32,.001f,1);var b=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);b.SetLighting(new([sun]));var handle=b.Shadow("sunDepth",map);return c.Color("grade",c.Deferred("geometry","world","view",b.BuildRadiance("shadowLight",MaterialLighting.Direct(b.Graph,b.Surface,handle)),256L*1024*1024).Color,post.Shader);
        },RenderTargetProfile.WindowsDeferred);
        Check("df-shadow-job-apply",shadow.Applied&&session.Composition!.InspectPasses().Any(p=>p.LoweredPasses.Contains("gbuffer-lighting-geometry-shadow-producer")),"Lighting-owned Shadow is declared, Cooked and executed without a Forward Material shadow library.");report.Teardowns.Add(shadow.Application!.PreviousTeardown!);var shadowPixels=session.Capture(shadowScene.ToForwardFrameInput()).ColorRgba;byte[] shadowBytes=job.SaveCurrent(session);var shadowLoaded=DevelopmentPipelinePackage.Load(shadowBytes);Check("df-shadow-owned",shadowLoaded.Deferred!.Binding.Shadows.Count==1&&shadowLoaded.MaterialPrograms is null,"Dedicated Shadow survives owned closure without an unused Forward shadow allocation.");
        using(var restoredShadow=shadowLoaded.CreateRenderer()){Check("df-shadow-owned-exact",restoredShadow.CaptureComposition(shadowScene,"world").ColorRgba.SequenceEqual(shadowPixels),"Shadow declaration and current Light binding restore exact final pixels.");restoredShadow.Dispose();report.Teardowns.Add(restoredShadow.Resources());}
        PngCapture.Write(Path.Combine(output,"deferred.png"),stable,65,49);session.Dispose();report.Teardowns.Add(session.Resources());Check("df-native-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"All producer/candidate/restored native resources are reclaimed.");
        int present=GpuSharingProbe.Run(["producer","--payload",Path.Combine(output,"pipeline.dpv"),"--output",Path.Combine(output,"present")],()=>input);Check("df-1080p-present",present==0,"DPV5 alone creates 1920×1080 Deferred/Post and a separate-process actual swapchain Present, with normal image transfer zero and full native/NT cleanup.");
    }
    private static void DeferredPipelineChild(string output,string hash,byte[] expected)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));foreach(string a in new[]{"deferred-pipeline-restore","--payload",Path.Combine(output,"pipeline.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",hash})start.ArgumentList.Add(a);
        using var child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"child.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(output,"child.stderr.log"),stderr.GetAwaiter().GetResult());Check("df-owned-another-pid",child.Id!=Environment.ProcessId&&child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(expected),"A different PID restores all rendering products with no fixed-shader or Cook path argument.");
    }
    private static int DeferredPipelineRestore(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++)options.Add(args[i],args[++i]);try{Directory.CreateDirectory(options["--output"]);var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"]));using var renderer=package.CreateRenderer();File.WriteAllBytes(Path.Combine(options["--output"],"color.rgba"),renderer.CaptureComposition(GBufferScene(options["--build-hash"],null),"world").ColorRgba);renderer.Dispose();File.WriteAllText(Path.Combine(options["--output"],"resources.json"),JsonSerializer.Serialize(renderer.Resources(),PipelineJson.Default.ForwardNativeResources));return renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
