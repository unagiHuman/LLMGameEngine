using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int TemporalEffectsRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            TemporalEffectsCpu();
            if(gpu){var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));TemporalEffectsGpu(options["--shaders"],output,report,cooker,new(cooker));report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void TemporalEffectsGpu(string shaders,string output,PipelineReport report,ShaderDevelopmentCooker cooker,RenderAuthoringJob job)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(TemporalWidth,TemporalHeight,TemporalWidth,TemporalHeight);
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        var fixture=new TemporalEffectsFixture(report.BuildHash);var scene=fixture.Frame(0);var definitions=new TemporalEffectsDefinitions();
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>TemporalEffectsCompose(c,definitions),RenderTargetProfile.WindowsLight);
        Check("temporal-effects-public-gpu-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");
        if(applied.Application?.PreviousTeardown is {} initial)report.Teardowns.Add(initial);
        var owned=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));
        Check("temporal-effects-owned-four-histories",owned.ColorPipeline!.InspectHistory().Length==4&&owned.ColorPipeline.InspectHistory().Count(h=>h.Space==ShaderSemantic.None)==3
            &&owned.ColorPipeline.Inspect().Count(p=>p.ShaderCacheKey is not null)<=16&&owned.ColorPipeline.ShaderPackage("user-identity").Program.IrSchemaVersion==11,"One typed declaration owns Guide, exact Identity and AO numeric histories plus reflection color History within existing limits.");
        using(var renderer=owned.CreateRenderer())
        {
            var ownedFixture=new TemporalEffectsFixture(report.BuildHash,true);var previous=ownedFixture.Frame(0).ToForwardFrameInput();
            var cold=renderer.CapturePipelineDevelopment(previous);var oldGuide=renderer.ReadColorHistory("guide");var oldId=renderer.ReadColorHistory("identity");var oldAo=renderer.ReadColorHistory("ao");var oldReflection=renderer.ReadColorHistory("reflection");
            var currentAo=renderer.ReadPipelineTensor("user-buffer-ao-current");var currentReflection=renderer.ReadPipelineTensor("user-color-reflection-current");
            Close("temporal-effects-cold-ao-current",currentAo,oldAo);
            Check("temporal-effects-cold-decision",renderer.ReadPipelineTensor("user-buffer-decision").Where((_,i)=>i%4==2).All(v=>v==0),"All signals start cold, without previous Camera or pixels.");
            TemporalEffectsIdentityCheck(cold,oldId,"cold");
            Check("temporal-effects-real-ao-ssr-inputs",currentAo.Where((_,i)=>i%4==0).Any(v=>v<.995f)&&currentReflection.Where((_,i)=>i%4==3).Any(v=>v>.1f),"Real public hemisphere AO and ray-marched SSR supply nontrivial current signal inputs.");
            var fields=new float[oldGuide.Length];for(int i=0;i<oldGuide.Length;i+=4){fields[i]=oldGuide[i+1];fields[i+1]=oldGuide[i+2];fields[i+2]=oldGuide[i+3];fields[i+3]=oldGuide[i];}
            var rawAoReference=AoOracle(fields,previous.Scene.Camera,.8f,.02f,16);
            Check("temporal-effects-real-ao-oracle",Enumerable.Range(0,currentAo.Length/4).All(i=>MathF.Abs(rawAoReference[i*4]-currentAo[i*4])<=.003f),"Real visibility still agrees with the independent world-space AO oracle.");
            var rawSsrReference=SsrOracle(fields,previous.Scene.Camera,2.4f,.08f,.5f,32);
            Check("temporal-effects-real-ssr-confidence-oracle",Enumerable.Range(0,currentReflection.Length/4).All(i=>MathF.Abs(rawSsrReference[i*4+3]-currentReflection[i*4+3])<=.003f),"Real SSR confidence still agrees with the independent world-ray oracle.");
            for(int step=1;step<=3;step++)
            {
                var camera=step==1?SfxCamera():CameraJitter.ApplyPixels(SfxCamera(),new(.25f,-.3f),TemporalWidth,TemporalHeight);
                var current=ownedFixture.Frame(step,step==3?1.8f:step==2?.58f:.5f,camera).ToForwardFrameInput();
                var capture=renderer.CapturePipelineDevelopment(current);var guide=renderer.ReadPipelineTensor("user-buffer-guide");var id=renderer.ReadPipelineTensor("user-buffer-identity");
                var ao=renderer.ReadPipelineTensor("user-buffer-ao-current");var reflection=renderer.ReadPipelineTensor("user-color-reflection-current");
                var motion=TemporalMotionOracle(current,previous,capture.Depth,capture.ObjectIds);
                Close("temporal-effects-independent-motion-"+step,motion,renderer.ReadPipelineTensor("user-buffer-motion"));
                var expected=TemporalEffectsOracle(guide,id,ao,reflection,oldGuide,oldId,oldAo,oldReflection,motion);
                Close("temporal-effects-independent-decision-"+step,expected.Decision,renderer.ReadPipelineTensor("user-buffer-decision"));
                Close("temporal-effects-independent-ao-"+step,expected.Ao,renderer.ReadPipelineTensor("user-buffer-ao-resolved"));
                Close("temporal-effects-independent-reflection-"+step,expected.Reflection,renderer.ReadPipelineTensor("user-color-reflection-resolved"));
                Check("temporal-effects-history-accepted-"+step,expected.Accepted>100,"Depth, world Normal, exact donor ID and Motion generation admit matching surfaces.");
                TemporalEffectsIdentityCheck(capture,id,"warm-"+step);
                if(step==3)
                {
                    int dropped=0;var resolved=renderer.ReadPipelineTensor("user-color-reflection-resolved");
                    for(int i=0;i<reflection.Length;i+=4)if(oldReflection[i+3]>0&&reflection[i+3]==0&&resolved.AsSpan(i,4).SequenceEqual(new float[4]))dropped++;
                    Check("temporal-effects-current-miss-drops-old-hit",dropped>10,"Moving the reflection source out of the screen drops old hits instead of leaving a cached reflection.");
                }
                Check("temporal-effects-guide-store-exact-"+step,renderer.ReadColorHistory("guide").SequenceEqual(guide)&&renderer.ReadColorHistory("identity").SequenceEqual(id),"Guide and identity stores share the completed frame with both resolved effect signals.");
                Check("temporal-effects-typed-composite-alpha-"+step,renderer.ReadPipelineTensor("extracted").Where((_,i)=>i%4==3).SequenceEqual(renderer.ReadPipelineTensor("user-color-composite").Where((_,i)=>i%4==3)),"Stored AO/reflection compose through typed C# helpers and preserve scene alpha.");
                PngCapture.Write(Path.Combine(output,"temporal-effects-"+step+".png"),capture.ColorRgba,TemporalWidth,TemporalHeight);
                previous=current;oldGuide=guide;oldId=id;oldAo=expected.Ao;oldReflection=expected.Reflection;
            }
            var changed=TemporalEffectsNormal(ownedFixture.Frame(4).ToForwardFrameInput(),Vector3.UnitX);var normalFrame=renderer.CapturePipelineDevelopment(changed);
            var normalResult=TemporalEffectsOracle(renderer.ReadPipelineTensor("user-buffer-guide"),renderer.ReadPipelineTensor("user-buffer-identity"),renderer.ReadPipelineTensor("user-buffer-ao-current"),renderer.ReadPipelineTensor("user-color-reflection-current"),oldGuide,oldId,oldAo,oldReflection,TemporalMotionOracle(changed,previous,normalFrame.Depth,normalFrame.ObjectIds));
            Check("temporal-effects-normal-change-rejected",normalResult.NormalRejected>100,"A changed authored World Normal rejects old signal history while rigid Motion and identity remain valid.");
            Close("temporal-effects-normal-gate-gpu",normalResult.Decision,renderer.ReadPipelineTensor("user-buffer-decision"));
            TemporalEffectsCoplanar(renderer,ownedFixture,report);
            var before=ownedFixture.Frame(20).ToForwardFrameInput();renderer.CapturePipelineDevelopment(before);
            var generation=before with{Binding=before.Binding with{Tick=21},Scene=before.Scene with{Instances=before.Scene.Instances.Select(i=>i.ObjectId==0x80000000u?i with{MotionIdentity=i.MotionIdentity+"-replacement"}:i).ToArray()}};
            var replaced=renderer.CapturePipelineDevelopment(generation);var decisionData=renderer.ReadPipelineTensor("user-buffer-decision");
            Check("temporal-effects-registration-rejected",replaced.ObjectIds.Select((id,i)=>(id,i)).Where(p=>p.id==0x80000000u).All(p=>decisionData[p.i*4+2]==0),"The same uint ID with a new registration does not borrow the old pose or signals.");
            var cut=generation with{TemporalResetReason="camera-cut",Binding=generation.Binding with{Tick=22}};renderer.CapturePipelineDevelopment(cut);
            Close("temporal-effects-cut-ao-cold",renderer.ReadPipelineTensor("user-buffer-ao-current"),renderer.ReadPipelineTensor("user-buffer-ao-resolved"));
            Check("temporal-effects-cut-common-reset",renderer.InspectColorHistory().All(h=>h.Frames==1)&&renderer.InspectRenderMotion() is {Frames:1,ReprojectionValid:false},"Camera cut resets all four histories and previous Camera/pose together.");
            var previewInput=cut with{TemporalResetReason=null,Binding=cut.Binding with{Tick=23}};var preview=renderer.CapturePipelineDevelopmentPreview(previewInput);var state=renderer.InspectColorHistory();long frames=renderer.InspectRenderMotion()!.Frames;
            Check("temporal-effects-retained-preview-full",renderer.CapturePipelineDevelopment(previewInput).ColorRgba.SequenceEqual(preview.ColorRgba)&&renderer.InspectRenderMotion()!.Frames==frames
                &&renderer.InspectColorHistory().Select(h=>(h.Frames,h.ReadBuffer)).SequenceEqual(state.Select(h=>(h.Frames,h.ReadBuffer))),"Full diagnostics copy the accepted preview without accumulating signals a second time.");
            long created=renderer.Resources().Created;var draw=renderer.DrawPipeline(previewInput with{Binding=previewInput.Binding with{Tick=24}});
            Check("temporal-effects-steady-gpu-only",draw.ColorRgba.Length==0&&renderer.LastReadbackObservation()!.Copies.Length==0&&renderer.Resources().Created==created,"Normal drawing transfers no image to CPU and allocates no new native resources.");
            renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        session.Capture(fixture.Frame(1).ToForwardFrameInput());
        foreach(var bad in new[]{(Weight:1.1f,Normal:.9f),(Weight:.8f,Normal:1.1f)})
        {
            var histories=new[]{"guide","identity","ao","reflection"}.ToDictionary(id=>id,session.ReadColorHistory);var state=session.InspectColorHistory();var motion=session.InspectRenderMotion()!;long revision=session.Revision;
            var rejected=job.TryApply(session,revision,fixture.Frame(2),"world",settings,effects,c=>TemporalEffectsCompose(c,new(),bad.Weight,bad.Normal),RenderTargetProfile.WindowsLight);
            Check("temporal-effects-invalid-candidate-"+bad.Weight+"-"+bad.Normal,!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT")&&session.Revision==revision
                &&histories.All(pair=>session.ReadColorHistory(pair.Key).SequenceEqual(pair.Value))&&session.InspectRenderMotion()!.Frames==motion.Frames
                &&session.InspectColorHistory().Select(h=>(h.Frames,h.ReadBuffer)).SequenceEqual(state.Select(h=>(h.Frames,h.ReadBuffer))),"Cold invalid configuration rejects the candidate and preserves the old warm signals. "+string.Join(",",rejected.Diagnostics.Select(d=>d.Code)));
            if(rejected.Application?.CandidateTeardown is {} dead)report.Teardowns.Add(dead);
        }
        int cooks=cooker.CookCount;long native=session.Resources().Created;
        job.SetParameters(session,session.Revision,"ao-resolved",definitions.Ao.WithParameter(definitions.AoWeight,.7f));
        job.SetParameters(session,session.Revision,"reflection-resolved",definitions.Reflection.WithParameter(definitions.ReflectionWeight,.6f));
        Check("temporal-effects-value-update-retains",cooker.CookCount==cooks&&session.Resources().Created==native,"Independent effect weights update without Cook or GPU resource recreation.");
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"temporal-effects.dpv"),saved);var accepted=DevelopmentPipelinePackage.Load(saved);
        Check("temporal-effects-owned-current-values",accepted.ColorPipeline!.Inspect().Single(p=>p.Id=="user-ao-resolved").Uniforms["weight"][0]==.7f&&accepted.ColorPipeline.Inspect().Single(p=>p.Id=="user-reflection-resolved").Uniforms["weight"][0]==.6f,"Owned package stores the current independent AO and SSR weights, not warm pixels.");
        byte[] coldPixels;
        using(var restored=accepted.CreateRenderer())
        {
            coldPixels=restored.CaptureComposition(new TemporalEffectsFixture(report.BuildHash,true).Frame(0),"world").ColorRgba;
            Check("temporal-effects-owned-cold-restore",restored.InspectColorHistory().All(h=>h.Frames==1)&&restored.InspectRenderMotion() is {ReprojectionValid:false},"Owned products start new temporal caches cold without original C# or Cook folders.");
            restored.Dispose();report.Teardowns.Add(restored.Resources());
        }
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(var arg in new[]{"temporal-effects-restore","--package",Path.Combine(output,"temporal-effects.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(arg);
        using(var child=Process.Start(start)!){var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());Check("temporal-effects-separate-pid-cold",child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(coldPixels),"A fresh process restores the same cold effect pixels from owned products.");}
        TemporalEffectsNoiseGpu(job,session,paths,settings,effects,report);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("temporal-effects-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Normal renderer and failed candidate resources are fully reclaimed.");
    }
    private static void TemporalEffectsIdentityCheck(ForwardFrameCapture capture,float[] identities,string suffix)
    {
        bool exact=Enumerable.Range(0,capture.ObjectIds.Length).All(i=>identities[i*4]==(capture.ObjectIds[i]&65535u)&&identities[i*4+1]==(capture.ObjectIds[i]>>16)&&identities[i*4+2]==0&&identities[i*4+3]==(capture.ObjectIds[i]==0?0:1));
        Check("temporal-effects-integer-identity-"+suffix,exact&&capture.ObjectIds.Contains(0x80000000u)&&capture.ObjectIds.Contains(0xffffffffu),"Exact uint-to-two16bit packing includes the largest uint and retains cold surface validity.");
    }
    private static void TemporalEffectsCoplanar(ForwardRenderer renderer,TemporalEffectsFixture fixture,PipelineReport report)
    {
        renderer.ResetTemporalHistory("coplanar-fixture");
        var previous=TemporalEffectsNormal(fixture.Frame(10).ToForwardFrameInput(),Vector3.UnitZ);
        previous=previous with{Scene=previous.Scene with{Instances=previous.Scene.Instances.Select(i=>i.ObjectId==0xffffffffu?i with{World=Matrix4x4.CreateScale(.65f,1,1)*Matrix4x4.CreateTranslation(-.6f,0,0)}:i).ToArray()}};
        var first=renderer.CapturePipelineDevelopment(previous);var oldGuide=renderer.ReadColorHistory("guide");var oldIds=renderer.ReadColorHistory("identity");var oldAo=renderer.ReadColorHistory("ao");var oldReflection=renderer.ReadColorHistory("reflection");
        Check("temporal-effects-coplanar-donor-setup",!first.ObjectIds.Contains(0xffffffffu),"A smaller same-depth target is hidden by the first drawn plane, while its rigid pose exists.");
        var current=previous with{Binding=previous.Binding with{Tick=11},Scene=previous.Scene with{Instances=previous.Scene.Instances.Select(i=>i.ObjectId==0x80000000u?i with{World=Matrix4x4.CreateScale(1.4f,1.8f,1)*Matrix4x4.CreateTranslation(1.2f,0,0)}:i).ToArray()}};
        var frame=renderer.CapturePipelineDevelopment(current);var guide=renderer.ReadPipelineTensor("user-buffer-guide");var id=renderer.ReadPipelineTensor("user-buffer-identity");var motion=TemporalMotionOracle(current,previous,frame.Depth,frame.ObjectIds);
        var expected=TemporalEffectsOracle(guide,id,renderer.ReadPipelineTensor("user-buffer-ao-current"),renderer.ReadPipelineTensor("user-color-reflection-current"),oldGuide,oldIds,oldAo,oldReflection,motion);
        Check("temporal-effects-coplanar-exact-id-rejection",expected.IdRejected>100,"Depth and Normal agree, but another same-depth ObjectId occupied the donor; its history is rejected.");
        Close("temporal-effects-coplanar-gpu-decision",expected.Decision,renderer.ReadPipelineTensor("user-buffer-decision"));
    }
    private static void TemporalEffectsNoiseGpu(RenderAuthoringJob job,PipelineDevelopmentSession session,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report)
    {
        var built=job.Build(c=>TemporalEffectsCompose(c,new(),synthetic:true),RenderTargetProfile.WindowsLight,session.Capabilities);Check("temporal-effects-controlled-noise-build",built.Succeeded,built.Diagnostics.FirstOrDefault()?.Code??"Built");
        using var renderer=new ForwardRenderer(paths with{MaterialPackage=session.MaterialPackage,MaterialPrograms=built.MaterialPrograms},settings,effects with{ColorPipeline=built.RequirePlan()});
        var fixture=new TemporalEffectsFixture(report.BuildHash,true);var previous=fixture.Frame(0).ToForwardFrameInput();renderer.CapturePipelineDevelopment(previous);
        var oldGuide=renderer.ReadColorHistory("guide");var oldIds=renderer.ReadColorHistory("identity");var oldAo=renderer.ReadColorHistory("ao");var oldReflection=renderer.ReadColorHistory("reflection");
        var priorRawAo=renderer.ReadPipelineTensor("user-buffer-ao-current");var priorRawReflection=renderer.ReadPipelineTensor("user-color-reflection-current");double raw=0,filtered=0,rawSsr=0,filteredSsr=0;
        for(int step=1;step<=8;step++)
        {
            float phase=step%2==0?1:-1;renderer.SetColorUniforms("user-ao-current",new Dictionary<string,float[]>{{"phase",[phase]}});renderer.SetColorUniforms("user-reflection-current",new Dictionary<string,float[]>{{"phase",[phase]}});
            var current=fixture.Frame(step).ToForwardFrameInput();var frame=renderer.CapturePipelineDevelopment(current);var guide=renderer.ReadPipelineTensor("user-buffer-guide");var ids=renderer.ReadPipelineTensor("user-buffer-identity");var ao=renderer.ReadPipelineTensor("user-buffer-ao-current");var reflection=renderer.ReadPipelineTensor("user-color-reflection-current");
            var expected=TemporalEffectsOracle(guide,ids,ao,reflection,oldGuide,oldIds,oldAo,oldReflection,TemporalMotionOracle(current,previous,frame.Depth,frame.ObjectIds));
            var actualAo=renderer.ReadPipelineTensor("user-buffer-ao-resolved");var actualReflection=renderer.ReadPipelineTensor("user-color-reflection-resolved");
            Close("temporal-effects-controlled-ao-reference-"+step,expected.Ao,actualAo);Close("temporal-effects-controlled-reflection-reference-"+step,expected.Reflection,actualReflection);
            if(step>=3)for(int i=0;i<ao.Length;i+=4)if(expected.Decision[i+2]==1&&ao[i+3]==1)
            {raw+=Math.Pow(ao[i]-priorRawAo[i],2);filtered+=Math.Pow(actualAo[i]-oldAo[i],2);rawSsr+=Math.Pow(reflection[i]-priorRawReflection[i],2);filteredSsr+=Math.Pow(actualReflection[i]-oldReflection[i],2);}
            previous=current;oldGuide=guide;oldIds=ids;oldAo=actualAo;oldReflection=actualReflection;priorRawAo=ao;priorRawReflection=reflection;
        }
        Check("temporal-effects-controlled-variation-reduced",raw>1&&rawSsr>1&&filtered<raw*.25&&filteredSsr<rawSsr*.25,"Controlled stationary signal squared-difference ratio: AO="+(filtered/raw)+", SSR="+(filteredSsr/rawSsr)+". This fixture is not broad video-quality certification.");
        renderer.Dispose();report.Teardowns.Add(renderer.Resources());
    }
    private static int TemporalEffectsRestore(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||args[i] is not("--package" or "--output" or "--build-hash")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--package")||!options.ContainsKey("--output")||!options.ContainsKey("--build-hash"))return 2;string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        try
        {
            var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--package"]));using var renderer=package.CreateRenderer();
            var frame=renderer.CaptureComposition(new TemporalEffectsFixture(options["--build-hash"],true).Frame(0),"world");File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);
            renderer.Dispose();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(renderer.Resources(),PipelineJson.Default.ForwardNativeResources)+"\n");return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
