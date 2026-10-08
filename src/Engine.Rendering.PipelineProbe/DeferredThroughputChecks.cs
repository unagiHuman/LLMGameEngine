using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int DeferredThroughputRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--payload" or "--output" or "--shadow-payload")||!options.TryAdd(args[i],args[++i]))return 2;
        if(!options.ContainsKey("--payload")||!options.ContainsKey("--output"))return 2;
        string output=Path.GetFullPath(options["--output"]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new TransientReuseReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        string[] variables=["ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS","ENGINE_RENDER_LEGACY_TRANSIENT_SCAN","ENGINE_RENDER_LEGACY_DEFERRED_DRAWS"];
        var previous=variables.Select(Environment.GetEnvironmentVariable).ToArray();
        var baseline=new List<Dictionary<string,byte[]>>();
        try
        {
            var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"]));
            for(int mode=0;mode<4;mode++)
            {
                Environment.SetEnvironmentVariable(variables[0],mode==0?"1":null);
                Environment.SetEnvironmentVariable(variables[1],mode<2?"1":null);
                Environment.SetEnvironmentVariable(variables[2],mode<3?"1":null);
                using var renderer=owned.CreateRenderer();
                try
                {
                    var fixture=new DeferredGuideFixture(Hash("ordered-deferred-fixture"u8),true);
                    // Consecutive coplanar objects deliberately use IDs in reverse numerical order.
                    // Their original order is observable in the exact ObjectId plane.
                    for(int i=0;i<12;i++)fixture.Builder.AddInstance("z-overlap-"+i.ToString("D2",System.Globalization.CultureInfo.InvariantCulture),"quad","plane",
                        Matrix4x4.CreateScale(.22f,.22f,1)*Matrix4x4.CreateTranslation(-.6f,.1f,.1f),(uint)(900-i),true);
                    for(int i=0;i<4;i++)fixture.Builder.AddInstance("outside-"+i,"quad","plane",Matrix4x4.CreateTranslation(100+i,0,0),(uint)(1000+i),true);
                    _=renderer.DrawPipeline(fixture.Frame(0).ToForwardFrameInput());
                    for(int frame=0;frame<4;frame++)
                    {
                        var scene=fixture.Frame(frame,frame<2?.5f:.58f);
                        var input=scene.ToForwardFrameInput() with{Instanced=frame!=3};
                        long serial=renderer.Resources().SubmittedSerial;
                        var observation=renderer.DrawPipeline(input);
                        long submissions=renderer.Resources().SubmittedSerial-serial;
                        Check("deferred-submissions-"+mode+"-"+frame,submissions==(mode==0?4:2),"Geometry/Lighting/Guide merged; Post remains separate.");
                        Check("deferred-normal-zero-"+mode+"-"+frame,renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"No normal image transfer.");
                        var inspection=renderer.InspectDeferredGeometry();
                        Check("deferred-draw-order-"+mode+"-"+frame,mode<3?inspection.DrawCalls==18:inspection.CulledCount==4&&inspection.VisibleCount==14&&inspection.DrawCalls==(frame==3?14:3),"Conservative culling and only contiguous original-index instancing. Visible="+inspection.VisibleCount+", culled="+inspection.CulledCount+", draws="+inspection.DrawCalls);
                        var histories=renderer.InspectColorHistory();
                        var values=ReadTransientScreenSnapshot(renderer,owned.ColorPipeline!,input);
                        foreach(var attachment in owned.Deferred!.Layout.Attachments)
                            values.Add("gbuffer-"+attachment.Id,System.Runtime.InteropServices.MemoryMarshal.AsBytes(renderer.ReadDeferredGBuffer(attachment.Id).Values.AsSpan()).ToArray());
                        Check("deferred-diagnostic-nonadvance-"+mode+"-"+frame,histories.SequenceEqual(renderer.InspectColorHistory()),"Retained diagnostics preserve all History.");
                        if(mode==0)baseline.Add(values);
                        else Check("deferred-all-retained-identical-"+mode+"-"+frame,values.Count==baseline[frame].Count&&values.All(p=>baseline[frame][p.Key].AsSpan().SequenceEqual(p.Value)),"Color/all retained tensors/4History/Depth/exact IDs match.");
                        report.ScreenSnapshots.Add(new("mode-"+mode,frame,values.ToDictionary(p=>p.Key,p=>Hash(p.Value))));
                        // A caller can mutate its graph without corrupting the private cached graph.
                        string passId=observation.Graph.Passes[0].Id;
                        observation.Graph.Passes[0]=observation.Graph.Passes[0] with{Id="caller-mutation",Accesses=[]};
                        Check("deferred-graph-snapshot-"+mode+"-"+frame,renderer.DrawPipeline(input).Graph.Passes[0].Id==passId,"Next public graph is independent.");
                    }
                    report.ScreenAllocations.Add(renderer.InspectTransientBufferReuse());
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            Check("transient-inline-count-decreased",report.ScreenAllocations[2].InlineFiniteScans<report.ScreenAllocations[1].InlineFiniteScans,"Final slot occupants use complete candidate validation.");
            if(options.TryGetValue("--shadow-payload",out var shadowPayload))ShadowBatchComparison(shadowPayload,report);
            Check("deferred-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"No native leak.");
            report.Status="passed";
        }
        catch(Exception e){report.Failure=e.ToString();Console.Error.WriteLine(e);}
        finally{for(int i=0;i<variables.Length;i++)Environment.SetEnvironmentVariable(variables[i],previous[i]);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,TransientReuseJson.Default.TransientReuseReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static void ShadowBatchComparison(string payload,TransientReuseReport report)
    {
        var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(payload));
        var baseline=new List<Dictionary<string,byte[]>>();
        foreach(bool legacy in new[]{true,false})
        {
            Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS",legacy?"1":null);
            Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_DEFERRED_DRAWS",legacy?"1":null);
            using var renderer=package.CreateRenderer();
            try
            {
                var shadow=package.Deferred!.Binding.Shadows.Values.Single();
                for(int stage=0;stage<3;stage++)
                {
                    var camera=ShadowProjectionCamera(stage);
                    var input=ShadowProjectionScene(Hash("batch-shadow-fixture"u8),stage).ToForwardFrameInput();
                    var outside=input.Scene.Instances[1] with{ObjectId=99,SourceEntityId="outside-caster",
                        World=Matrix4x4.CreateScale(.6f,.6f,1)*Matrix4x4.CreateTranslation(2.2f,0,.8f)};
                    input=input with{Binding=input.Binding with{Tick=stage},
                        Scene=input.Scene with{Instances=input.Scene.Instances.Append(outside).ToArray()}};
                    shadow=shadow.Refit(camera,3);
                    renderer.SetDirectionalShadowValues(shadow,input);
                    var capture=renderer.CapturePipelineDevelopment(input);
                    var values=new Dictionary<string,byte[]>{["color"]=capture.ColorRgba};
                    foreach(string id in package.ColorPipeline!.Inspect().Select(p=>p.Output).Prepend("extracted").Append("scaled").Distinct())
                        values.Add(id,System.Runtime.InteropServices.MemoryMarshal.AsBytes(renderer.ReadPipelineTensor(id).AsSpan()).ToArray());
                    for(int index=0;index<shadow.CascadeCount;index++)
                        values.Add("shadow-"+index,System.Runtime.InteropServices.MemoryMarshal.AsBytes(renderer.ReadDeferredShadow(index).AsSpan()).ToArray());
                    foreach(var attachment in package.Deferred.Layout.Attachments)
                        values.Add("gbuffer-"+attachment.Id,System.Runtime.InteropServices.MemoryMarshal.AsBytes(renderer.ReadDeferredGBuffer(attachment.Id).Values.AsSpan()).ToArray());
                    foreach(var history in renderer.InspectColorHistory())
                        values.Add("history-"+history.Id,System.Runtime.InteropServices.MemoryMarshal.AsBytes(renderer.ReadColorHistory(history.Id).AsSpan()).ToArray());
                    Check("batch-shadow-all-casters-"+legacy+stage,renderer.InspectDeferredLighting().ShadowCasterDraws>=2,"Screen culling leaves camera-outside shadow casters in original instance storage.");
                    Check("batch-shadow-current-provenance-"+legacy+stage,
                        capture.Graph.Passes.Where(p=>p.SourceSymbol=="ForwardRenderer.DrawGBufferLighting"&&p.Accesses.Any(a=>a.Access=="depth-write")).All(p=>p.ShaderSha256==shadow.ContentSha256),
                        "Cached Graph follows the accepted updated projection hash.");
                    if(legacy)baseline.Add(values);
                    else Check("batch-shadow-moving-all-bits-"+stage,values.Count==baseline[stage].Count&&values.All(p=>baseline[stage][p.Key].AsSpan().SequenceEqual(p.Value)),
                        "Moving/refit camera, outside caster, all G-buffer/Fog/Color/History and all cascade maps are exact.");
                }
            }
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        }
    }
}
