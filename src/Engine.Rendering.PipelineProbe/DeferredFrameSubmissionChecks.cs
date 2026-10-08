using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static int DeferredFrameSubmissionRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--payload" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=2)return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        const string variable="ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION",stageVariable="ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS";
        string? previous=Environment.GetEnvironmentVariable(variable),previousStages=Environment.GetEnvironmentVariable(stageVariable);
        try
        {
            Environment.SetEnvironmentVariable(stageVariable,null);
            var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"]));
            var plan=owned.ColorPipeline??throw new RenderContractException("VERIFY_DEFERRED_FRAME_PAYLOAD_REQUIRED");
            if(owned.Deferred is null||plan.Composition is not{SceneId:"world",ViewId:"view"}||plan.InspectHistory().Length!=4)
                throw new RenderContractException("VERIFY_DEFERRED_FRAME_PAYLOAD_REQUIRED");
            var baseline=new Dictionary<(bool Typed,int Stage),Dictionary<string,byte[]>>();
            foreach(bool legacy in new[]{true,false})foreach(bool typed in new[]{false,true})
            {
                Environment.SetEnvironmentVariable(variable,legacy?"1":null);
                using var renderer=owned.CreateRenderer();report.Device=renderer.DeviceInfo;
                try
                {
                    var fixture=new DeferredGuideFixture(report.BuildHash,true);
                    fixture.Builder.AddUi(new(0,0,.08f,.08f,new(0,1,0,1)));
                    var perspective=SfxCamera(true);var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,4f/3,.1f,10);projection.M22=-projection.M22;
                    ForwardCamera FpsCamera(float offset,float turn)
                    {
                        var eye=new Vector3(offset,.01f*offset,4);var direction=Vector3.Normalize(new Vector3(turn,0,-1));
                        return perspective with{Eye=eye,ViewDirection=direction,ViewProjection=Matrix4x4.CreateLookAt(eye,eye+direction,Vector3.UnitY)*projection};
                    }
                    var stages=new List<RenderSceneFrame>{fixture.Frame(0,.5f,FpsCamera(0,0)),fixture.Frame(1,.5f,FpsCamera(0,0)),fixture.Frame(2,.5f,FpsCamera(.03f,.005f)),
                        fixture.Frame(3,.57f,FpsCamera(.06f,.01f)),fixture.Frame(4,.57f,FpsCamera(.09f,.015f)),
                        fixture.Frame(5,.57f,FpsCamera(.12f,.02f)).WithTemporalReset("fps-camera-cut")};
                    fixture.Builder.SetMaterialValues("plane",new(.4f,.6f,.8f,1),.35f,.3f);
                    stages.Add(fixture.Frame(6,.57f,FpsCamera(.15f,.025f)));
                    stages.Add(fixture.Frame(7,.57f,FpsCamera(.18f,.03f)));
                    Check("deferred-frame-mode-"+legacy+"-"+typed,renderer.DeferredFrameSubmissionMode==(legacy?"source-post":"frame-batch"),
                        "Comparison is fixed at owner construction; stagewise source comparison remains a separate environment setting.");
                    for(int stage=0;stage<stages.Count;stage++)
                    {
                        var frame=stages[stage];var before=renderer.Resources();
                        var drawn=typed?renderer.DrawComposition(frame,"world"):renderer.DrawPipeline(frame.ToForwardFrameInput());
                        var after=renderer.Resources();
                        Check("deferred-frame-transfer-"+legacy+"-"+typed+"-"+stage,drawn.ColorRgba.Length==0
                            &&renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal Draw has no image readback or image transfer.");
                        if(stage is 1 or 2 or 3 or 4 or 7)
                            Check("deferred-frame-submission-count-"+legacy+"-"+typed+"-"+stage,after.SubmittedSerial-before.SubmittedSerial==(legacy?2:1)
                                &&after.CompletedSerial==after.SubmittedSerial,"Stationary and moving perspective Camera use "+(legacy?"two":"one")+" completed owner submissions; resets are counted separately.");
                        var captured=typed?renderer.CaptureComposition(frame,"world"):renderer.CapturePipeline(frame.ToForwardFrameInput());
                        var values=CpuPreparationValues(renderer,plan);values.Add("color",captured.ColorRgba);
                        if(legacy)baseline.Add((typed,stage),values);
                        else Check("deferred-frame-all-bits-"+typed+"-"+stage,values.Count==baseline[(typed,stage)].Count
                            &&values.All(p=>baseline[(typed,stage)][p.Key].AsSpan().SequenceEqual(p.Value)),
                            "Source/Post fusion agrees with the same Product two-submit path in every retained G-buffer, depth, exact ID, tensor, History and RGBA bit through translation/yaw, pose, UI, material and explicit cut.");
                        Check("deferred-frame-complete-source-"+legacy+"-"+typed+"-"+stage,renderer.InspectDeferredGeometry().DrawRevision==renderer.InspectDeferredLighting().SourceDrawRevision,
                            "Lighting refers to the fully completed same-source Geometry generation after the owner Fence.");
                    }
                    var stable=CpuPreparationValues(renderer,plan);var resources=renderer.Resources();var history=renderer.InspectColorHistory();
                    var invalid=stages[^1].ToForwardFrameInput();var vertex=invalid.Scene.Meshes[0].Vertices[0];vertex.Position.X=float.NaN;invalid.Scene.Meshes[0].Vertices[0]=vertex;
                    Reject("deferred-frame-invalid-input-"+legacy+"-"+typed,()=>renderer.DrawPipeline(invalid));
                    var refused=renderer.Resources();
                    Check("deferred-frame-reject-before-submit-"+legacy+"-"+typed,refused.SubmittedSerial==resources.SubmittedSerial&&refused.Created==resources.Created
                        &&history.SequenceEqual(renderer.InspectColorHistory()),"Invalid mutable input cannot submit, create an accepted Source generation, or advance the old warm History.");
                    var retained=CpuPreparationValues(renderer,plan);
                    Check("deferred-frame-rejection-retains-all-bits-"+legacy+"-"+typed,stable.Count==retained.Count
                        &&stable.All(p=>retained[p.Key].AsSpan().SequenceEqual(p.Value)),"A pre-submit rejection preserves every accepted retained value.");
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            Check("deferred-frame-reclaimed",report.Teardowns.Count==4&&report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),
                "All four owners reclaim source Uniform/descriptor and every existing native resource.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable(variable,previous);Environment.SetEnvironmentVariable(stageVariable,previousStages);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
}
