using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int TemporalRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            TemporalCpuChecks();
            if(gpu){var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));TemporalGpu(options["--shaders"],output,report,cooker,new(cooker));report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void TemporalGpu(string shaders,string output,PipelineReport report,ShaderDevelopmentCooker cooker,RenderAuthoringJob job)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(TemporalWidth,TemporalHeight,TemporalWidth,TemporalHeight);
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        var authored=new TemporalFixture(report.BuildHash);var scene=authored.Frame(0);var definitions=new TemporalDefinitions();
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>TemporalCompose(c,definitions),RenderTargetProfile.WindowsLight);
        Check("temporal-gpu-authoring-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");
        if(applied.Application?.PreviousTeardown is {} old)report.Teardowns.Add(old);
        byte[] initialSave=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(initialSave);
        Check("temporal-owned-plan-and-depth-history",package.ColorPipeline!.InspectHistory().Any(h=>h.Space==ShaderSemantic.None)
            &&ColorPipelineJson.Write(package.ColorPipeline).Contains("\"schemaVersion\": 8",StringComparison.Ordinal)
            &&package.ColorPipeline.Inspect().Any(p=>p.Samples.Any(s=>s.Kind==RenderMotionSampling.Kind)),"Owned Plan8 retains Motion and explicit numeric depth History.");
        using(var renderer=package.CreateRenderer())
        {
            var fixture=new TemporalFixture(report.BuildHash,owned:true);var previous=fixture.Frame(0).ToForwardFrameInput();
            var cold=renderer.CapturePipelineDevelopment(previous);var previousColor=renderer.ReadPipelineTensor("user-color-resolve");var previousDepth=renderer.ReadPipelineTensor("user-buffer-depth-record");
            Close("temporal-cold-uses-current",renderer.ReadPipelineTensor("extracted"),previousColor);
            Check("temporal-cold-motion-invalid",renderer.ReadPipelineTensor("user-buffer-motion").All(v=>v==0),"First draw has no previous completed camera or object identity.");
            Check("temporal-cold-frame-state",renderer.InspectRenderMotion() is {Frames:1,ReprojectionValid:false},"First completed render frame commits its pose after evaluating cold Motion.");
            Check("temporal-depth-store-exact",renderer.ReadColorHistory("depth").SequenceEqual(previousDepth),"Current numeric depth and validity are stored with color at the same completed fence.");
            foreach(int step in new[]{1,2,3})
            {
                var camera=SfxCamera(true);
                if(step>=2)
                {
                    var eye=new Vector3(.08f,0,4);var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,4f/3,.1f,10);projection.M22=-projection.M22;
                    camera=camera with{Eye=eye,ViewProjection=Matrix4x4.CreateLookAt(eye,new(.08f,0,0),Vector3.UnitY)*projection};
                }
                camera=CameraJitter.ApplyPixels(camera,CameraJitter.Halton8(step),TemporalWidth,TemporalHeight);
                var current=fixture.Frame(step,camera,step>=2?.16f:0,step>=2?.31f:.22f,step>=3?.52f:-.42f).ToForwardFrameInput();
                var capture=renderer.CapturePipelineDevelopment(current);var actualMotion=renderer.ReadPipelineTensor("user-buffer-motion");
                var expectedMotion=TemporalMotionOracle(current,previous,capture.Depth,capture.ObjectIds);Close("temporal-perspective-rigid-motion-oracle-"+step,expectedMotion,actualMotion);
                Check("temporal-exact-uint-motion-"+step,actualMotion.Where((_,i)=>i%4==3).Any(v=>v==1)&&capture.ObjectIds.Any(id=>id==0xf1234567u)&&capture.ObjectIds.Any(id=>id==0xfffffffeu),"R32_UINT lookup retains both high-bit object identities, including a NaN float bit pattern.");
                var source=renderer.ReadPipelineTensor("extracted");var resolved=renderer.ReadPipelineTensor("user-color-resolve");var expected=TemporalResolveOracle(source,previousColor,previousDepth,expectedMotion);
                Close("temporal-resolve-independent-reference-"+step,expected.Color,resolved);
                Check("temporal-history-used-"+step,expected.Accepted>100,"Depth-valid donors are reprojected and clamped to the current 3x3 neighborhood.");
                if(step==3)Check("temporal-disocclusion-rejected",expected.Rejected>10,"Moving foreground reveals surfaces whose old depth disagrees, so old colors are rejected.");
                Check("temporal-current-alpha-"+step,source.Where((_,i)=>i%4==3).SequenceEqual(resolved.Where((_,i)=>i%4==3)),"Resolve preserves current alpha.");
                PngCapture.Write(Path.Combine(output,"taa-"+step+".png"),capture.ColorRgba,TemporalWidth,TemporalHeight);
                previous=current;previousColor=resolved;previousDepth=renderer.ReadPipelineTensor("user-buffer-depth-record");
            }
            // A new logical registration using the same integer ID must not borrow the old pose.
            var changed=previous with{Binding=previous.Binding with{Tick=4},Scene=previous.Scene with{Instances=previous.Scene.Instances.Select(i=>i.ObjectId==0xf1234567u?i with{MotionIdentity=i.MotionIdentity+"-replacement"}:i).ToArray()}};
            var replaced=renderer.CapturePipelineDevelopment(changed);var replacementMotion=renderer.ReadPipelineTensor("user-buffer-motion");
            Check("temporal-object-generation-invalidated",replaced.ObjectIds.Select((id,i)=>(id,i)).Where(p=>p.id==0xf1234567u).All(p=>replacementMotion[p.i*4+3]==0),"Same ObjectId and mesh bytes with a changed registration identity produce invalid Motion.");
            var cut=changed with{TemporalResetReason="camera-cut",Binding=changed.Binding with{Tick=5}};
            renderer.CapturePipelineDevelopment(cut);Close("temporal-cut-cold-output",renderer.ReadPipelineTensor("extracted"),renderer.ReadPipelineTensor("user-color-resolve"));
            Check("temporal-cut-invalid-motion",renderer.ReadPipelineTensor("user-buffer-motion").All(v=>v==0),"Camera cut resets camera/poses and both numeric/color History slots together.");
            var beforeInvalid=renderer.ReadColorHistory("color");var beforeDepth=renderer.ReadColorHistory("depth");
            Reject("temporal-invalid-camera-before-reset",()=>renderer.CapturePipelineDevelopment(cut with{TemporalResetReason="invalid-camera-cut",Scene=cut.Scene with{Camera=cut.Scene.Camera with{ViewProjection=new Matrix4x4()}}}));
            Check("temporal-invalid-camera-keeps-history",renderer.ReadColorHistory("color").SequenceEqual(beforeInvalid)&&renderer.ReadColorHistory("depth").SequenceEqual(beforeDepth),"Invalid camera is rejected before resetting accepted state.");
            var rewind=changed with{Binding=changed.Binding with{Tick=0}};renderer.CapturePipelineDevelopment(rewind);
            Close("temporal-rewind-cold-output",renderer.ReadPipelineTensor("extracted"),renderer.ReadPipelineTensor("user-color-resolve"));
            var previewInput=rewind with{Binding=rewind.Binding with{Tick=1}};var preview=renderer.CapturePipelineDevelopmentPreview(previewInput);var state=renderer.InspectColorHistory();
            var motionState=renderer.InspectRenderMotion()!;
            var full=renderer.CapturePipelineDevelopment(previewInput);
            Check("temporal-preview-full-does-not-advance",preview.ColorRgba.SequenceEqual(full.ColorRgba)&&renderer.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer)).SequenceEqual(state.Select(h=>(h.Frames,h.Generation,h.ReadBuffer))),"Retained full diagnostics reuse the completed preview, without storing History again.");
            Check("temporal-preview-full-pose-retained",renderer.InspectRenderMotion()!.Frames==motionState.Frames&&renderer.InspectRenderMotion()!.CurrentViewProjection.SequenceEqual(motionState.CurrentViewProjection),"Copy-only diagnostics cannot commit a new previous pose.");
            motionState.CurrentViewProjection[0]=float.NaN;Check("temporal-inspect-owned",renderer.InspectRenderMotion()!.CurrentViewProjection.All(float.IsFinite),"Public inspection arrays cannot mutate the private previous Camera.");
            long created=renderer.Resources().Created;var drawing=previewInput with{Binding=previewInput.Binding with{Tick=2}};var draw=renderer.DrawPipeline(drawing);
            Check("temporal-steady-gpu-only",draw.ColorRgba.Length==0&&renderer.LastReadbackObservation()!.Copies.Length==0&&renderer.Resources().Created==created,"Regular temporal drawing uses no image readback and creates no native resources.");
            renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        // The authoring candidate transaction must keep an already warm accepted renderer intact.
        var warmScene=authored.Frame(1,CameraJitter.ApplyPixels(SfxCamera(true),new(.25f,-.2f),TemporalWidth,TemporalHeight));
        session.Capture(warmScene.ToForwardFrameInput());var held=session.ReadColorHistory("color");var heldDepth=session.ReadColorHistory("depth");var heldState=session.InspectColorHistory();long revision=session.Revision;
        var heldMotion=session.InspectRenderMotion()!;
        var failed=job.TryApply(session,revision,warmScene,"world",settings,effects,c=>TemporalCompose(c,new(),1.1f),RenderTargetProfile.WindowsLight);
        Check("temporal-failed-candidate-keeps-warm",!failed.Applied&&failed.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT")&&session.Revision==revision
            &&session.ReadColorHistory("color").SequenceEqual(held)&&session.ReadColorHistory("depth").SequenceEqual(heldDepth)
            &&session.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer)).SequenceEqual(heldState.Select(h=>(h.Frames,h.Generation,h.ReadBuffer)))
            &&session.InspectRenderMotion()!.Frames==heldMotion.Frames&&session.InspectRenderMotion()!.CurrentViewProjection.SequenceEqual(heldMotion.CurrentViewProjection),"Nonfinite evaluated candidate cannot replace the old temporal state. Diagnostics: "+string.Join(",",failed.Diagnostics.Select(d=>d.Code)));
        if(failed.Application?.CandidateTeardown is {} rejected)report.Teardowns.Add(rejected);
        int cookCount=cooker.CookCount;long native=session.Resources().Created;
        job.SetParameters(session,session.Revision,"resolve",definitions.Resolve.WithParameter(definitions.Weight,.7f));
        Check("temporal-value-update-no-cook",cooker.CookCount==cookCount&&session.Resources().Created==native,"Changing history weight retains the same IR, GPU resources and owned bindings.");
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"temporal.dpv"),saved);var acceptedPackage=DevelopmentPipelinePackage.Load(saved);
        Check("temporal-saves-current-weight",acceptedPackage.ColorPipeline!.Inspect().Single(p=>p.Id=="user-resolve").Uniforms["historyWeight"][0]==.7f,"Owned restore stores current values and excludes warm pixels or previous poses.");
        byte[] coldPixels;
        using(var restored=acceptedPackage.CreateRenderer())
        {
            var current=new TemporalFixture(report.BuildHash,owned:true).Frame(0);coldPixels=restored.CaptureComposition(current,"world").ColorRgba;
            Close("temporal-owned-restore-cold",restored.ReadPipelineTensor("extracted"),restored.ReadPipelineTensor("user-color-resolve"));
            restored.Dispose();report.Teardowns.Add(restored.Resources());
        }
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(var arg in new[]{"temporal-restore","--package",Path.Combine(output,"temporal.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(arg);
        using(var child=Process.Start(start)!){var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());Check("temporal-separate-process-cold-restore",child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(coldPixels),"Fresh Runtime process restores owned products and current values, starting temporal state cold.");}
        TemporalMotionOnlyGpu(job,session,paths,settings,effects,authored,report);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("temporal-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"All renderer, candidate, table and history native resources reclaimed.");
    }
    private static void TemporalMotionOnlyGpu(RenderAuthoringJob job,PipelineDevelopmentSession session,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,TemporalFixture fixture,PipelineReport report)
    {
        var built=job.Build(c=>
        {
            c.Material("plane",TemporalMaterial());c.Material("foreground",TemporalMaterial(true));var scene=c.Forward("scene","world","view");
            var shader=new RenderShaderBuilder();var g=shader.Graph;var uv=g.Input<ShaderFloat2>("uv");var data=g.SampleMotion(shader.Motion("motion",scene.Motion),uv);
            g.RegisterNative(new("motionView",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("data",ShaderValueType.Float4)],"float4(data.xy,data.w,1)",[ShaderStage.Compute],[]));
            return c.Color("motion-only",scene.Color,shader.Build("motionOnly",g.Call<ShaderFloat4>("motionView",null,ShaderValue.From(data))));
        },RenderTargetProfile.WindowsLight,session.Capabilities);
        Check("temporal-motion-without-history-built",built.Succeeded&&built.RequirePlan().InspectHistory().Length==0,"Public Motion can be used by an ordinary Color Pass independently of TAA and History.");
        using var renderer=new ForwardRenderer(paths with{MaterialPackage=session.MaterialPackage,MaterialPrograms=built.MaterialPrograms},settings,effects with{ColorPipeline=built.RequirePlan()});
        var initial=fixture.Frame(0).ToForwardFrameInput();_=renderer.CapturePipelineDevelopment(initial);
        var next=fixture.Frame(1,CameraJitter.ApplyPixels(SfxCamera(true),new(.2f,.1f),TemporalWidth,TemporalHeight)).ToForwardFrameInput();
        var preview=renderer.CapturePipelineDevelopmentPreview(next);var before=renderer.InspectRenderMotion()!;
        var full=renderer.CapturePipelineDevelopment(next);
        Check("temporal-motion-only-retained-diagnostics",before.Frames==2&&renderer.InspectRenderMotion()!.Frames==2&&preview.ColorRgba.SequenceEqual(full.ColorRgba),"Motion-only Preview/full shares one completed frame rather than advancing the camera twice.");
        renderer.ResetTemporalHistory("camera-cut");_=renderer.CapturePipelineDevelopment(next);
        Check("temporal-motion-only-explicit-reset",renderer.InspectRenderMotion() is {Frames:1,ReprojectionValid:false},"Explicit reset is available even without Color History.");
        renderer.Dispose();report.Teardowns.Add(renderer.Resources());
    }
    private static int TemporalRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--package"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try
        {
            string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
            using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();var scene=new TemporalFixture(args[5],owned:true).Frame(0);
            File.WriteAllBytes(Path.Combine(output,"color.rgba"),renderer.CaptureComposition(scene,"world").ColorRgba);
            renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
