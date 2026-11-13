using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_vertexReceiptReuses")]
    private static extern ref long VertexReceiptReuses(ForwardRenderer renderer);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="_vertexReceiptScans")]
    private static extern ref long VertexReceiptScans(ForwardRenderer renderer);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="ValidateIsolatedVertices")]
    private static extern void ValidateIsolatedVertices(ForwardRenderer renderer,ForwardFrameInput input);
    internal static int CpuPreparationGpuRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--payload" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(!options.ContainsKey("--payload")||!options.ContainsKey("--output"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        const string variable="ENGINE_RENDER_LEGACY_CPU_PREPARATION";string? previous=Environment.GetEnvironmentVariable(variable);
        var baseline=new List<Dictionary<string,byte[]>>();
        try
        {
            var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"]));
            if(owned.Deferred is null)throw new RenderContractException("VERIFY_CPU_PREPARATION_DEFERRED_REQUIRED");
            foreach(bool legacy in new[]{true,false})
            {
                Environment.SetEnvironmentVariable(variable,legacy?"1":null);
                using var renderer=owned.CreateRenderer();report.Device=renderer.DeviceInfo;
                try
                {
                    var fixture=new DeferredGuideFixture(report.BuildHash,true);var input=fixture.Frame(0).ToForwardFrameInput();
                    for(int stage=0;stage<6;stage++)
                    {
                        input=input with{Binding=input.Binding with{Tick=stage}};
                        if(stage==2)input.Scene.Instances[1]=input.Scene.Instances[1] with{World=input.Scene.Instances[1].World*Matrix4x4.CreateTranslation(.075f,0f,0f)};
                        if(stage==3)input.Scene.Materials[0]=input.Scene.Materials[0] with{BaseColorLinear=new(.4f,.6f,.8f,1f),Metallic=.35f,Roughness=.3f};
                        if(stage==4)
                        {
                            // Preserve the advertised AssetSha and the same outer records. Actual mutable contents
                            // must still be validated and compared; object identity is not a preparation proof.
                            var vertex=input.Scene.Meshes[0].Vertices[0];vertex.Position.X+=.08f;input.Scene.Meshes[0].Vertices[0]=vertex;
                        }
                        if(stage==5)input.Scene.Materials[0].BaseColorSrgbRgba[0]^=32;
                        var before=renderer.InspectCpuPreparation();long created=renderer.Resources().Created;
                        long beforeReuses=VertexReceiptReuses(renderer),beforeScans=VertexReceiptScans(renderer);
                        var normal=renderer.DrawPipeline(input);var after=renderer.InspectCpuPreparation();
                        if(!legacy&&stage==1)Check("vertex-receipt-unchanged",VertexReceiptReuses(renderer)>beforeReuses,
                            "An exact isolated mesh, world and camera reuse only the prior completed per-vertex checks.");
                        if(!legacy&&stage==2)Check("vertex-receipt-changed-pose",VertexReceiptReuses(renderer)>beforeReuses,
                            "A changed pose is proven from the current matrices and byte-matched private mesh; image and retained data are compared to the complete path below.");
                        if(!legacy&&stage==4)Check("vertex-receipt-changed-mesh",VertexReceiptScans(renderer)>beforeScans,
                            "Changed mutable vertex bytes run the original per-vertex loop.");
                        Check("cpu-preparation-draw-input-checks-"+legacy+"-"+stage,
                            after.FrameValidations-before.FrameValidations==(legacy?2:1)&&after.MaterialValidations-before.MaterialValidations==(legacy?2:1)
                            &&(legacy?after.PreparedSourceReuses==0:after.PreparedSourceReuses>before.PreparedSourceReuses),
                            "Every Draw checks current mutable input. Only the exact private same-Draw snapshot skips duplicate Geometry validation/asset preparation.");
                        Check("cpu-preparation-normal-zero-"+legacy+"-"+stage,normal.ColorRgba.Length==0
                            &&renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                            "Ordinary Draw has no image transfer, including material and mutable asset changes.");
                        if(stage is 1 or 2)Check("cpu-preparation-unchanged-native-zero-"+legacy+"-"+stage,
                            renderer.Resources().Created==created,
                            "Unchanged inputs and pose-only changes create no native resource; material changes follow the existing material asset replacement contract.");
                        var mesh=input.Scene.Meshes[0];string expected=Hash(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray()
                            .Concat(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray()).ToArray());
                        Check("cpu-preparation-old-mesh-hash-"+legacy+"-"+stage,after.MeshContentSha256[mesh.Id]==expected,
                            "Native Mesh identity remains SHA256(vertex bytes followed by u32 index bytes), including mutable content changes.");
                        if(!legacy&&stage==1)Check("cpu-preparation-unchanged-byte-reuse",after.MeshHashes==before.MeshHashes
                            &&after.MeshByteReuses>before.MeshByteReuses&&after.InstancePacks==before.InstancePacks
                            &&after.InstancePackReuses>before.InstancePackReuses,
                            "Unchanged frame uses exact private Mesh byte comparisons and at most two exact Instance packing snapshots; no repeated mesh SHA or matrix packing.");
                        var capture=renderer.CapturePipeline(input);var values=CpuPreparationValues(renderer,owned.ColorPipeline!);
                        values.Add("color",capture.ColorRgba);
                        if(legacy)baseline.Add(values);
                        else Check("cpu-preparation-all-retained-bits-"+stage,values.Count==baseline[stage].Count
                            &&values.All(p=>baseline[stage][p.Key].AsSpan().SequenceEqual(p.Value)),
                            "Cold/unchanged, pose, material factors, caller-mutated mesh and caller-mutated RGBA reproduce all G-buffer, Color, retained tensors and History bits from the same Product legacy path.");
                        File.WriteAllBytes(Path.Combine(output,(legacy?"legacy":"optimized")+"-"+stage+"-color.rgba"),capture.ColorRgba);
                    }
                    var accepted=CpuPreparationValues(renderer,owned.ColorPipeline!);var geometry=renderer.InspectDeferredGeometry();
                    foreach(string kind in new[]{"mesh-nan","index-outside","material-alpha"})
                    {
                        var bad=input with{Scene=input.Scene with{Meshes=input.Scene.Meshes.Select(m=>m with{Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),
                            Materials=input.Scene.Materials.Select(m=>m with{BaseColorSrgbRgba=m.BaseColorSrgbRgba.ToArray()}).ToArray()}};
                        string code;
                        if(kind=="mesh-nan"){var vertex=bad.Scene.Meshes[0].Vertices[0];vertex.Position.X=float.NaN;bad.Scene.Meshes[0].Vertices[0]=vertex;code="MESH_NONFINITE";}
                        else if(kind=="index-outside"){bad.Scene.Meshes[0].Indices[0]=uint.MaxValue;code="MESH_INDEX";}
                        else{bad.Scene.Materials[0].BaseColorSrgbRgba[3]=0;code="MATERIAL_UNSUPPORTED";}
                        var native=renderer.Resources();var state=renderer.InspectCpuPreparation();
                        try{_=renderer.DrawPipeline(bad);throw new RenderContractException("VERIFY_CPU_PREPARATION_INVALID_ACCEPTED");}
                        catch(RenderContractException error){Check("cpu-preparation-reject-"+legacy+"-"+kind,error.Code==code,error.Code);}
                        var rejected=renderer.Resources();
                        Check("cpu-preparation-failure-retains-"+legacy+"-"+kind,rejected.SubmittedSerial==native.SubmittedSerial
                            &&rejected.CompletedSerial==native.CompletedSerial&&rejected.Created==native.Created&&rejected.Destroyed==native.Destroyed,
                            "Malformed mutable input is rejected before GPU submission or native asset replacement.");
                        var retained=CpuPreparationValues(renderer,owned.ColorPipeline!);var next=renderer.InspectCpuPreparation();
                        Check("cpu-preparation-failed-frame-keeps-data-"+legacy+"-"+kind,
                            renderer.Resources().Created==native.Created&&renderer.InspectDeferredGeometry().DrawRevision==geometry.DrawRevision
                            &&accepted.Count==retained.Count&&accepted.All(p=>retained[p.Key].AsSpan().SequenceEqual(p.Value))
                            &&state.MeshContentSha256.All(p=>next.MeshContentSha256[p.Key]==p.Value),
                            "Rejected mutable arrays preserve completed G-buffer, all retained outputs/History, native resource count and validated Mesh contents.");
                    }
                    if(!legacy)
                    {
                        var camera=input.Scene.Camera;
                        var cameras=new[]{camera with{Eye=camera.Eye+new Vector3(.01f,0,0)},
                            camera with{ViewProjection=camera.ViewProjection*Matrix4x4.CreateTranslation(.01f,0,0)},
                            camera with{LightViewProjection=camera.LightViewProjection*Matrix4x4.CreateTranslation(.01f,0,0)},
                            camera with{Orthographic=!camera.Orthographic}};
                        for(int c=0;c<cameras.Length;c++)
                        {
                            long scans=VertexReceiptScans(renderer),reuses=VertexReceiptReuses(renderer);
                            var current=input with{Scene=input.Scene with{Camera=cameras[c]}};
                            ForwardFrameValidation.Validate(current);
                            _=renderer.DrawPipeline(current);
                            Check("vertex-receipt-camera-changed-"+c,VertexReceiptScans(renderer)>scans||VertexReceiptReuses(renderer)>reuses,
                                "The current camera passes the original complete validator and every instance takes a fresh conservative proof or the original loop.");
                        }
                        var translated=input with{Scene=input.Scene with{Instances=input.Scene.Instances.Select((item,i)=>
                            item with{World=Matrix4x4.CreateTranslation(i*.25f,0,0)}).ToArray()}};
                        ValidateIsolatedVertices(renderer,translated);
                        var moved=translated with{Scene=translated.Scene with{Camera=translated.Scene.Camera with
                            {Eye=translated.Scene.Camera.Eye+new Vector3(.01f,0,0)}}};
                        long boundReuses=VertexReceiptReuses(renderer),boundScans=VertexReceiptScans(renderer);
                        ValidateIsolatedVertices(renderer,moved);
                        Check("vertex-receipt-bounds-camera",VertexReceiptReuses(renderer)-boundReuses==translated.Scene.Instances.Length
                            &&VertexReceiptScans(renderer)==boundScans,
                            "The private isolated renderer proves a changed Camera using exact prior vertex bytes and World.");
                        var rotated=moved with{Scene=moved.Scene with{Instances=moved.Scene.Instances.Select((item,i)=>
                            item with{World=Matrix4x4.CreateScale(.75f,1.25f,2f)*Matrix4x4.CreateRotationY(.13f+i*.01f)*Matrix4x4.CreateTranslation(i*.25f,0,0)}).ToArray()}};
                        ForwardFrameValidation.Validate(rotated);boundReuses=VertexReceiptReuses(renderer);boundScans=VertexReceiptScans(renderer);
                        ValidateIsolatedVertices(renderer,rotated);
                        Check("vertex-receipt-rotating-pose",VertexReceiptReuses(renderer)-boundReuses==rotated.Scene.Instances.Length
                            &&VertexReceiptScans(renderer)==boundScans,
                            "Changed rotations and nonuniform scales are freshly proven against the same byte-matched private meshes and pass the complete public validator.");
                        var invalidCamera=moved with{Scene=moved.Scene with{Camera=moved.Scene.Camera with{Eye=new(float.NaN,0,0)}}};
                        string expected="accepted",actual="accepted";
                        try{ForwardFrameValidation.Validate(invalidCamera);}catch(RenderContractException e){expected=e.Code;}
                        try{ValidateIsolatedVertices(renderer,invalidCamera);}catch(RenderContractException e){actual=e.Code;}
                        Check("vertex-receipt-bounds-rejection",expected=="CAMERA_LIGHT_INVALID"&&actual==expected,
                            "Non-finite camera input preserves the original diagnostic and cannot publish a candidate receipt.");
                        boundReuses=VertexReceiptReuses(renderer);ValidateIsolatedVertices(renderer,moved);
                        Check("vertex-receipt-bounds-rejection-retains",VertexReceiptReuses(renderer)>boundReuses,
                            "A rejected camera retains the previous valid isolated receipt.");
                        // A default explicit DeviceBudget accepts this scene without changing any
                        // capacity. Private copies ensure this tool cannot mutate a saved receipt.
                        var privateScene=input.Scene with{Meshes=input.Scene.Meshes.Select(m=>m with
                            {Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),Instances=input.Scene.Instances.ToArray()};
                        var seed=input with{Scene=privateScene};ValidateIsolatedVertices(renderer,seed);
                        var first=privateScene.Instances[0];
                        var many=Enumerable.Range(0,4097).Select(i=>first with
                            {ObjectId=i==0?first.ObjectId:(uint)i,SourceEntityId="receipt-large-"+i}).ToArray();
                        var large=seed with{Scene=privateScene with{Instances=many,DeviceBudget=new RenderBudgetPolicy()}};
                        long beforeLargeReuse=VertexReceiptReuses(renderer),beforeLargeScans=VertexReceiptScans(renderer);
                        ValidateIsolatedVertices(renderer,large);ValidateIsolatedVertices(renderer,large);
                        Check("vertex-receipt-large-fallback",VertexReceiptReuses(renderer)==beforeLargeReuse
                            &&VertexReceiptScans(renderer)-beforeLargeScans==2L*many.Length,
                            "An accepted default DeviceBudget scene above the optional cache bound fully scans twice, without changing its input limit.");
                    }
                    // Constructor-selected comparison behavior cannot change midway through an owner.
                    Environment.SetEnvironmentVariable(variable,legacy?null:"1");
                    Check("cpu-preparation-constructor-mode-"+legacy,renderer.InspectCpuPreparation().Mode==(legacy?"legacy-comparison":"isolated-frame-and-exact-bytes"),
                        "Comparison environment variable is read once when the renderer is constructed.");
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            Check("cpu-preparation-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"Both comparison owners reclaim all tracked native resources.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable(variable,previous);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static Dictionary<string,byte[]> CpuPreparationValues(ForwardRenderer renderer,ColorPipelinePlan plan)
    {
        var result=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        var transient=plan.InspectBuffers().Where(b=>b.Lifetime==RenderResourceLifetime.FrameTransient).Select(b=>b.Resource).ToHashSet(StringComparer.Ordinal);
        foreach(string id in plan.Inspect().Select(p=>p.Output).Concat(["extracted","deferred-guide-buffer","scaled"]).Distinct(StringComparer.Ordinal).Where(id=>!transient.Contains(id)))
            result.Add("tensor-"+id,MemoryMarshal.AsBytes(renderer.ReadPipelineTensor(id).AsSpan()).ToArray());
        foreach(var attachment in plan.Deferred!.Layout.Attachments)
            result.Add("gbuffer-"+attachment.Id,MemoryMarshal.AsBytes(renderer.ReadDeferredGBuffer(attachment.Id).Values.AsSpan()).ToArray());
        result.Add("depth",MemoryMarshal.AsBytes(renderer.ReadDeferredGBuffer("depth").Values.AsSpan()).ToArray());
        result.Add("ids",MemoryMarshal.AsBytes(renderer.ReadDeferredGBuffer("objectId").ObjectIds.AsSpan()).ToArray());
        foreach(var history in renderer.InspectColorHistory())result.Add("history-"+history.Id,MemoryMarshal.AsBytes(renderer.ReadColorHistory(history.Id).AsSpan()).ToArray());
        return result;
    }
}
