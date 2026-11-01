using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly Vector4 HistoryInitial=new(.1f,.2f,.3f,.4f),HistoryOtherInitial=new(.9f,.8f,.7f,.6f);
    private static ShaderProgram HistoryProgram(bool invalid=false)
    {
        var b=new ShaderGraphBuilder();var uv=b.Input<ShaderFloat2>("uv");if(invalid)uv=b.Divide(uv,b.Constant(Vector2.Zero));
        var previous=b.Sample(b.ColorBuffer("previous"),uv,b.Constant(0f));var other=b.Sample(b.ColorBuffer("other"),uv,b.Constant(0f));
        return b.Build("historyColor",b.Add(b.Lerp(b.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),previous,b.Uniform<ShaderFloat>("weight")),b.Scale(other,b.Constant(.125f))));
    }
    private static ColorPipelinePlan HistoryPlan(PostShaderPackage package,float weight=.5f)
    {
        var b=new ColorPipelineBuilder();var h=b.History("trail",initial:HistoryInitial);var other=b.History("next-trail",initial:HistoryOtherInitial);
        var output=b.Shader("blend",b.SceneColor,package,Uniform("weight",weight),samples:new Dictionary<string,ColorSampleBinding>{{"previous",ColorSampleBinding.History(h,TextureFilter.Nearest)},{"other",ColorSampleBinding.History(other,TextureFilter.Nearest)}});
        b.StoreHistory(h,output);b.StoreHistory(other,b.SceneColor);return b.Build(b.ToneMap("encode",output));
    }
    private static void HistoryCpuChecks(PostShaderPackage package,string output)
    {
        File.WriteAllText(Path.Combine(output,"history-alternate-plan.json"),ColorPipelineJson.Write(HistoryPlan(package,.75f)),new UTF8Encoding(false));
        var plan=HistoryPlan(package);Check("history-distinct-resources",plan.InspectHistory().Select(h=>h.Resource).Distinct().Count()==2,"Ambiguous raw IDs trail / next-trail have disjoint read and write namespaces.");
        var selected=new ColorPipelinePlan(plan.Passes,plan.OutputResource,plan.Histories.Select(h=>h.Id=="trail"?h with{ResetScope=RenderHistoryResetScope.PreserveAppearance}:h),plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy);
        var selectedJson=ColorPipelineJson.Write(selected);var selectedRoundtrip=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(selectedJson),output);
        Check("history-preserve-appearance-roundtrip",selectedJson.Contains("\"schemaVersion\": 37",StringComparison.Ordinal)&&selectedRoundtrip.InspectHistory().Single(h=>h.Id=="trail").ResetScope==RenderHistoryResetScope.PreserveAppearance
            &&!selected.CheckTarget("webgpu").CanExecute&&plan.InspectHistory().All(h=>h.ResetScope==RenderHistoryResetScope.Shared),"Only explicit selection changes schema and unsupported WebGPU is rejected.");
        int jsonChecks=DevelopmentColorPipelinePackageChecks.VerifyHistoryManifest(plan,output);Check("history-manifest-contract",jsonChecks==7,"Schema3 preserves history bindings, initialization and store source; invalid references/space/schema rejected.");
        var b=new ColorPipelineBuilder();var h=b.History("held");var tone=b.ToneMap("encode",b.SceneColor);
        Reject("history-missing-store",()=>b.Build(tone));Reject("history-foreign-store",()=>new ColorPipelineBuilder().StoreHistory(h,b.SceneColor));
        Reject("history-store-space",()=>b.StoreHistory(h,tone));b.StoreHistory(h,b.SceneColor);Reject("history-store-duplicate",()=>b.StoreHistory(h,b.SceneColor));
        var held=b.Build(tone);b.History("later");Check("history-declaration-owned",held.InspectHistory().Length==1,"Subsequent builder additions cannot mutate a built plan.");
        Reject("history-initial-nonfinite",()=>new ColorPipelineBuilder().History("bad",initial:new(float.NaN,0,0,0)));
        Reject("history-space-noncolor",()=>new ColorPipelineBuilder().History("bad",ShaderSemantic.None));
        var foreign=new ColorPipelineBuilder();var own=new ColorPipelineBuilder();var ownHistory=own.History("mine");
        Reject("history-sample-owner",()=>foreign.Shader("foreign",foreign.SceneColor,package,Uniform("weight",.5f),samples:new Dictionary<string,ColorSampleBinding>{{"previous",ColorSampleBinding.History(ownHistory)},{"other",ColorSampleBinding.History(ownHistory)}}));
        var budget=new ColorPipelineBuilder();for(int i=0;i<4;i++){var value=budget.History("h"+i);budget.StoreHistory(value,budget.SceneColor);}Reject("history-capacity",()=>budget.History("fifth"));
        var last=budget.SceneColor;for(int i=0;i<12;i++)last=budget.Bloom("pass"+i,last);var encoded=budget.ToneMap("encode",last);_=budget.Build(encoded);budget.Fxaa("too-much",encoded);Reject("history-graph-budget",()=>budget.Build(encoded));
    }
    private static float[] HistoryExpected(float[] scene,float[] previous,float[] other,float weight)
    {var result=new float[scene.Length];for(int i=0;i<result.Length;i++)result[i]=scene[i]*(1-weight)+previous[i]*weight+other[i]*.125f;return result;}
    private static float[] HistoryFill(Vector4 value,int pixels)=>Enumerable.Range(0,pixels).SelectMany(_=>new[]{value.X,value.Y,value.Z,value.W}).ToArray();
    private static void PortableColorFixtures(PostShaderPackage package,PostShaderPackage invalid,string output)
    {
        var image=ColorSampleBinding.TextureFile(Path.Combine(output,"sample-image.ftx2"));var data=ColorSampleBinding.TextureFile(Path.Combine(output,"sample-data.ftx2"));
        File.Copy(Path.Combine(output,"sample-plan.json"),Path.Combine(output,"portable-plan.json"));
        var alternate=SamplingPlan(package,image,data,new(.17f,-.13f));
        // Preserve the same shader/resource topology while updating only its declared numeric values.
        string text=ColorPipelineJson.Write(alternate);var json=System.Text.Json.Nodes.JsonNode.Parse(text)!;json["passes"]![0]!["uniforms"]!["weight"]=new System.Text.Json.Nodes.JsonArray(.8f);
        File.WriteAllText(Path.Combine(output,"portable-alternate-plan.json"),json.ToJsonString(),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output,"portable-failure-plan.json"),ColorPipelineJson.Write(SamplingPlan(invalid,image,data,Vector2.Zero)),new UTF8Encoding(false));
    }
    private static void HistoryGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,PostShaderPackage package,PostShaderPackage invalid,PostShaderPackage encodedPackage,PipelineReport report,string output)
    {
        var plan=ColorPipelineJson.Load(Path.Combine(output,"history-plan.json"));var settings=new RenderPipelineSettings(32,24,32,24);var input=SceneBuilderInput(report.BuildHash) with{Ui=[]};
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan}))
        {
            report.Device=renderer.DeviceInfo;var initial=renderer.InspectColorHistory();
            Check("history-cold-state",initial.All(h=>!h.Valid&&h.Frames==0&&h.Generation==1&&h.ResetReason=="created"),"Cold cache contains initial RGBA, independent of Simulation Tick.");
            Close("history-rgba-initial",HistoryFill(HistoryInitial,32*24),renderer.ReadColorHistory("trail"));
            Close("history-other-initial",HistoryFill(HistoryOtherInitial,32*24),renderer.ReadColorHistory("next-trail"));
            var previous=HistoryFill(HistoryInitial,32*24);var other=HistoryFill(HistoryOtherInitial,32*24);byte[] first=[];
            for(int frame=1;frame<=3;frame++)
            {
                var capture=renderer.CapturePipeline(input);if(frame==1)first=capture.ColorRgba.ToArray();var scene=renderer.ReadPipelineTensor("extracted");var expected=HistoryExpected(scene,previous,other,.5f);
                Close("history-recurrence-"+frame,expected,renderer.ReadPipelineTensor("user-color-blend"));Close("history-stored-output-"+frame,expected,renderer.ReadColorHistory("trail"));Close("history-independent-source-"+frame,scene,renderer.ReadColorHistory("next-trail"));
                var state=renderer.InspectColorHistory();Check("history-swap-"+frame,state.All(h=>h.Valid&&h.Frames==frame&&h.Generation==1)&&state[0].ReadBuffer==(frame%2==1?initial[0].WriteBuffer:initial[0].ReadBuffer),"Both cache buffers swap only after the completed submission; same Tick still advances the render frame.");
                Check("history-graph-"+frame,capture.Graph.Passes.Count(p=>p.Id.StartsWith("history-store-",StringComparison.Ordinal))==2&&capture.ExecutedBarriers.Length==capture.Graph.Barriers.Length&&capture.Graph.Barriers.Any(b=>b.ResourceId==initial[0].Resource&&b.SourceMask=="transfer-write"&&b.DestinationMask=="shader-read")&&capture.Graph.Barriers.Any(b=>b.BeforePass=="history-store-trail"&&b.PreviousAccess=="compute-read"&&b.NextAccess=="transfer-write"),"Graph records previous write/read and pending reuse; all barriers execute against the active physical buffers.");
                Check("history-readback-request-only-"+frame,renderer.LastReadbackObservation()!.Copies.Length==1&&renderer.LastReadbackObservation()!.Copies[0].ResourceId=="output","History copy stays GPU-only; final-image diagnostics are explicitly requested.");
                previous=expected;other=scene;
            }
            Reject("history-diagnostic-tensor-alias",()=>renderer.ReadPipelineTensor(initial[0].Resource));
            long created=renderer.Resources().Created;var draw=renderer.DrawPipeline(input);Check("history-gpu-only-draw",draw.ColorRgba.Length==0&&!draw.Graph.Passes.Any(p=>p.Id is "readback-pass" or "host-pass")&&renderer.LastReadbackObservation()!.HostMappedBytes==0&&renderer.InspectColorHistory()[0].Frames==4,"GPU-only draw advances history with no image CPU transfer.");Check("history-steady-native-reuse",renderer.Resources().Created==created,"Regular draw swaps/rebinds existing buffers without native allocation.");
            renderer.SetColorUniforms("user-blend",Uniform("weight",.25f));var exported=renderer.ExportColorPipeline();Check("history-export-current-uniform",exported.Inspect()[0].Uniforms["weight"][0]==.25f&&plan.Inspect()[0].Uniforms["weight"][0]==.5f&&exported.InspectHistory().Length==2,"Export owns current parameters, keeps declarations and excludes derived GPU cache contents.");
            renderer.SetColorUniforms("user-blend",Uniform("weight",.5f));renderer.ResetColorHistory("camera-cut");Close("history-reset-initial",HistoryFill(HistoryInitial,32*24),renderer.ReadColorHistory("trail"));Check("history-reset-generation",renderer.InspectColorHistory().All(h=>!h.Valid&&h.Frames==0&&h.Generation==2&&h.ResetReason=="camera-cut"),"Reset initializes both buffers after fence completion.");
            Check("history-reset-first-frame",renderer.CapturePipeline(input).ColorRgba.SequenceEqual(first),"Reset draw matches cold renderer first frame exactly.");
            var heldFrame=renderer.CapturePipeline(input);SaveCompositionCapture("history-after-reset",heldFrame,report,output,renderer.InspectColorHistory());renderer.Dispose();Check("history-dispose",renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"Both cache slots and all descriptors/graphs reclaimed once.");report.Teardowns.Add(renderer.Resources());
        }
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan}))
        {
            var cold=renderer.CapturePipelineDevelopment(input);Check("history-development-cold",renderer.InspectColorHistory().All(h=>h.Frames==1&&h.Generation==1),"Development starts from declared initial cache.");
            var advance=input with{Binding=input.Binding with{Tick=input.Binding.Tick+1}};
            var preview=renderer.CapturePipelineDevelopmentPreview(advance);var ownedColor=preview.ColorRgba.ToArray();var before=renderer.InspectColorHistory();
            preview.ColorRgba[0]^=1;preview.Graph.Passes[0].Accesses[0]=new("public-mutation","transfer-read");preview.PassTimings[0]=preview.PassTimings[0] with{PassId="public-mutation"};
            var fullInput=advance with{Binding=advance.Binding with{CanonicalState="full-state",StateSha256=ForwardReloadPayload.Hash(System.Text.Encoding.UTF8.GetBytes("full-state"))}};
            var full=renderer.CapturePipelineDevelopment(fullInput);
            Check("history-preview-full-retained-color",full.ColorRgba.SequenceEqual(ownedColor)&&full.Binding==fullInput.Binding&&renderer.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer)).SequenceEqual(before.Select(h=>(h.Frames,h.Generation,h.ReadBuffer))),"Preview and full bindings differ, but same drawing reuses completed GPU frame without History advancement.");
            Check("history-preview-full-copy-graph",full.Graph.Passes.Select(p=>p.Id).SequenceEqual(new[]{"readback-pass","diagnostic-copy-pass","host-pass"})&&full.ExecutedBarriers.Length==full.Graph.Barriers.Length&&full.Depth.SequenceEqual(cold.Depth)&&full.ObjectIds.SequenceEqual(cold.ObjectIds)&&full.ShadowDepth.SequenceEqual(cold.ShadowDepth),"Only retained attachment copies execute; native diagnostic planes belong to that draw.");
            var again=renderer.CapturePipelineDevelopment(fullInput);Check("history-full-repeat-cache",again.ColorRgba.SequenceEqual(full.ColorRgba)&&renderer.InspectColorHistory()[0].Frames==2,"Pause/capture/selection do not accumulate another frame.");
            renderer.SetColorUniforms("user-blend",Uniform("weight",.25f));_=renderer.CapturePipelineDevelopment(fullInput);Check("history-uniform-invalidates",renderer.InspectColorHistory()[0].Frames==3,"Uniform updates draw a new frame even at the same Tick.");
            renderer.ResetColorHistory("camera-cut");renderer.SetColorUniforms("user-blend",Uniform("weight",.5f));var reset=renderer.CapturePipelineDevelopment(fullInput);Check("history-development-reset-cold",reset.ColorRgba.SequenceEqual(cold.ColorRgba)&&renderer.InspectColorHistory()[0].Frames==1&&renderer.InspectColorHistory()[0].Generation==2,"Explicit reset invalidates retained image and restores cold output.");
            var branch=fullInput with{Binding=fullInput.Binding with{SimEpoch=fullInput.Binding.SimEpoch+1}};_=renderer.CapturePipelineDevelopment(branch);Check("history-development-sim-reset",renderer.InspectColorHistory().All(h=>h.Frames==1&&h.Generation==3&&h.ResetReason=="simulation-discontinuity"),"Simulation discontinuity initializes both slots before next drawing.");
            var camera=branch with{Scene=branch.Scene with{Camera=branch.Scene.Camera with{Exposure=branch.Scene.Camera.Exposure*1.1f}}};_=renderer.CapturePipelineDevelopment(camera);Check("history-development-dynamic-change",renderer.InspectColorHistory()[0].Frames==2,"A changed dynamic drawing input at the same Tick is not mistaken for diagnostics.");
            renderer.Dispose();Check("history-development-dispose",renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"Retained diagnostics and cache resources reclaimed.");report.Teardowns.Add(renderer.Resources());
        }
        using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=plan}))
        using(var control=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan}))
        {
            for(int i=0;i<2;i++){_=session.Capture(input);_=control.CapturePipeline(input);}var rejected=session.TryApply(session.Revision,settings,effects with{ColorPipeline=HistoryPlan(invalid)},input);
            Check("history-failed-candidate",!rejected.Applied&&rejected.Code=="COLOR_PASS_NONFINITE_RESULT"&&rejected.CandidateTeardown?.Live==0,"Invalid candidate history lives in its own renderer and is reclaimed.");
            Check("history-old-cache-held",session.Capture(input).ColorRgba.SequenceEqual(control.CapturePipeline(input).ColorRgba),"Failure keeps warm cache, not only declarations, in the original renderer.");if(rejected.CandidateTeardown is {} failed)report.Teardowns.Add(failed);
            session.Dispose();control.Dispose();report.Teardowns.Add(session.Resources());report.Teardowns.Add(control.Resources());
        }
        var zeroBuilder=new ColorPipelineBuilder();var zero=zeroBuilder.History("encoded",ShaderSemantic.SrgbColor);var tone=zeroBuilder.ToneMap("tone",zeroBuilder.SceneColor);
        var copy=zeroBuilder.Shader("copy",tone,encodedPackage,samples:new Dictionary<string,ColorSampleBinding>{{"encoded",ColorSampleBinding.History(zero)}});zeroBuilder.StoreHistory(zero,tone);
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=zeroBuilder.Build(copy)}))
        {
            Close("history-zero-fill",new float[32*24*4],renderer.ReadColorHistory("encoded"));renderer.CapturePipeline(input);Close("history-encoded-cold",new float[32*24*4],renderer.ReadPipelineTensor("user-color-copy"));
            var previousTone=renderer.ReadPipelineTensor("user-color-tone");renderer.CapturePipeline(input);Close("history-encoded-no-decode",previousTone,renderer.ReadPipelineTensor("user-color-copy"));
            renderer.ResetColorHistory();Close("history-zero-reset",new float[32*24*4],renderer.ReadColorHistory("encoded"));renderer.Dispose();Check("history-zero-dispose",renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"Zero fill, encoded cache and reset resources reclaimed.");report.Teardowns.Add(renderer.Resources());
        }
    }
}
