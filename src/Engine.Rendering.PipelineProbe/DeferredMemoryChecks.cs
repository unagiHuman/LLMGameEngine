using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record DeferredMemorySnapshot(byte[] Color,byte[] Depth,byte[] ObjectIds,byte[] Shadow,Dictionary<string,byte[]> Tensors,Dictionary<string,byte[]> Histories);
    private static int DeferredMemoryRun(string[] args)
    {
        void Check(string name,bool passed,string detail="")=>Program.Check(name,passed,detail);
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++){if(i+1>=args.Length||args[i] is not("--output" or "--payload")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--payload"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new DeferredMemoryReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        string? previous=Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_ALLOCATIONS"),profile=Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY");
        string? previousHistory=Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION"),previousStaging=Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING");
        try
        {
            Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",null);
            Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_ALLOCATIONS",null);
            byte[] payload=File.ReadAllBytes(options["--payload"]);var package=DevelopmentPipelinePackage.Load(payload);report.PayloadSha256=package.PayloadSha256;report.PayloadBytes=payload.Length;
            Check("memory-owned-dpv5-guides",payload.AsSpan(0,4).SequenceEqual("DPV5"u8)&&package.Deferred is{Guides:not null}&&package.ColorPipeline?.InspectHistory().Length==4,"Same previously-owned products; no Cook/compiler fixture regeneration.");
            var baseline=Capture(true);var optimized=Capture(false);
            Check("memory-exact-four-frame-colors",baseline.Count==4&&baseline.Zip(optimized).All(p=>p.First.Color.AsSpan().SequenceEqual(p.Second.Color)),"Same moving opaque scene, camera, current values and equal cold History sequence; complete RGBA8 bytes.");
            Check("memory-exact-full-diagnostic-planes",baseline.Zip(optimized).All(p=>p.First.Depth.AsSpan().SequenceEqual(p.Second.Depth)
                &&p.First.ObjectIds.AsSpan().SequenceEqual(p.Second.ObjectIds)&&p.First.Shadow.AsSpan().SequenceEqual(p.Second.Shadow)),"Complete same-frame Depth f32, exact uint ID and explicitly absent legacy Shadow clear-one planes.");
            Check("memory-exact-all-readable-tensors",baseline.Zip(optimized).All(p=>p.First.Tensors.Count==p.Second.Tensors.Count&&p.First.Tensors.All(t=>p.Second.Tensors.TryGetValue(t.Key,out var other)&&t.Value.AsSpan().SequenceEqual(other))),"Every publicly readable intermediate exported as complete raw f32 bits at each frame, not only final Color.");
            Check("memory-exact-four-signal-histories",baseline.Zip(optimized).All(p=>p.First.Histories.Count==4&&p.First.Histories.All(h=>p.Second.Histories.TryGetValue(h.Key,out var other)&&h.Value.AsSpan().SequenceEqual(other))),"Read-only diagnostics retain all four numerical/color History images without advancing Motion/History.");
            Check("memory-exact-retained-rois",report.Sessions[0].Rois.Select(r=>(r.Frame,r.Resource,r.Sha256)).SequenceEqual(report.Sessions[1].Rois.Select(r=>(r.Frame,r.Resource,r.Sha256))),"HDR, numeric Guide and geometry ROI exports retain identical raw bytes.");
            Check("memory-ordinary-unused-ui-reduction",report.Sessions.Count==2&&report.Sessions[1].AfterDrawAllocationBytes<report.Sessions[0].AfterDrawAllocationBytes,"First GPU-only Draw is measured before any diagnostics; unused compatibility UI shrinks while every public image, Tensor and eight History buffers remain allocated.");
            Check("memory-diagnostic-current-reduction",report.Sessions[1].AfterDiagnosticAllocationBytes<report.Sessions[0].AfterDiagnosticAllocationBytes,"Actual current native allocation after equal HDR/Guide/Geometry ROI, all Tensor and History reads; diagnostic capacity is separate from normal display.");
            Check("memory-warm-reset-transient-reduction",report.Sessions[0].WarmReset is{} oldReset&&report.Sessions[1].WarmReset is{} newReset
                &&newReset.UploadBytes<oldReset.UploadBytes&&newReset.UploadAllocationBytes<oldReset.UploadAllocationBytes
                &&newReset.WithUploadsAllocationBytes-newReset.BeforeAllocationBytes<oldReset.WithUploadsAllocationBytes-oldReset.BeforeAllocationBytes,
                "Warm reset records its actual temporary upload peak separately from ordinary and diagnostic current capacity.");
            Check("memory-exact-reset-initial-values",report.Sessions[0].ResetHistoryHashes.Select(h=>(h.Id,h.Sha256)).SequenceEqual(report.Sessions[1].ResetHistoryHashes.Select(h=>(h.Id,h.Sha256))),"Every declared float4 lane at every pixel after warm reset is bit-identical for full upload and raw-seed initialization.");
            Check("memory-exact-warm-values-before-reset",report.Sessions[0].WarmHistoryHashes.Select(h=>(h.Id,h.Sha256)).SequenceEqual(report.Sessions[1].WarmHistoryHashes.Select(h=>(h.Id,h.Sha256))),"All four complete retained History signals match immediately before the warm reset.");
            CapturePresentation(true);CapturePresentation(false);
            var presentationBaseline=report.PresentationSessions[0];var presentationOptimized=report.PresentationSessions[1];
            Check("memory-1080p-ordinary-reduction",presentationOptimized.AfterDrawAllocationBytes<presentationBaseline.AfterDrawAllocationBytes,"1080p presentation Renderer current native allocations measured after one GPU-only draw and before diagnostics.");
            Check("memory-1080p-diagnostic-current-reduction",presentationOptimized.AfterDiagnosticAllocationBytes<presentationBaseline.AfterDiagnosticAllocationBytes,"Three 1MiB private ROI buffers are replaced by the existing largest Tensor/History staging pool; actual native bytes include the ordinary UI reduction.");
            Check("memory-1080p-exact-roi-tensor-history",presentationBaseline.Rois.Select(r=>(r.Resource,r.Bytes,r.Sha256)).SequenceEqual(presentationOptimized.Rois.Select(r=>(r.Resource,r.Bytes,r.Sha256)))
                &&presentationBaseline.Tensors.Select(t=>(t.Id,t.Floats,t.Sha256)).SequenceEqual(presentationOptimized.Tensors.Select(t=>(t.Id,t.Floats,t.Sha256)))
                &&presentationBaseline.WarmHistoryHashes.Select(h=>(h.Id,h.Sha256)).SequenceEqual(presentationOptimized.WarmHistoryHashes.Select(h=>(h.Id,h.Sha256))),
                "Same owned payload, Scene/Game Camera and one cold frame retain identical complete ROI, maximum Tensor and four History raw hashes at 1920×1080.");
            Check("memory-1080p-exact-reset-initial-values",presentationBaseline.ResetHistoryHashes.Select(h=>(h.Id,h.Sha256)).SequenceEqual(presentationOptimized.ResetHistoryHashes.Select(h=>(h.Id,h.Sha256))),"All four complete 1080p initial float4 signals match after warm reset.");
            Check("memory-1080p-warm-reset-transient-reduction",presentationBaseline.WarmReset is{} oldPresentationReset&&presentationOptimized.WarmReset is{} newPresentationReset
                &&newPresentationReset.UploadBytes<oldPresentationReset.UploadBytes&&newPresentationReset.UploadAllocationBytes<oldPresentationReset.UploadAllocationBytes
                &&newPresentationReset.WithUploadsAllocationBytes-newPresentationReset.BeforeAllocationBytes<oldPresentationReset.WithUploadsAllocationBytes-oldPresentationReset.BeforeAllocationBytes,
                "Warm 1080p reset records full-image reference upload bytes and actual transient native peak versus deduplicated 16byte seeds.");
            report.Status="passed";

            void CapturePresentation(bool legacy)
            {
                const int width=1920,height=1080,roiSize=256;const long pixels=(long)width*height;
                Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION",legacy?"1":null);
                Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING",legacy?"1":null);
                string name=legacy?"baseline-1080p":"optimized-1080p";ForwardRenderer? renderer=null;var record=new DeferredMemorySession{Allocation=name};report.PresentationSessions.Add(record);
                try
                {
                    renderer=package.CreateGpuPresentationRenderer();record.Device=renderer.DeviceInfo.Name;
                    record.BeforeDrawAllocationBytes=renderer.Resources().AllocationBytes;record.MemoryBeforeDraw=renderer.PipelineMemoryObservation();record.CreatedHistoryInitialization=renderer.LastColorHistoryInitialization();record.DiagnosticStagingMode=renderer.DeferredDiagnosticStagingMode;
                    var fixture=new DeferredGuideFixture(new string('a',64),true);var scene=fixture.Frame(0,.5f,ForwardCamera.Game);var frame=renderer.DrawComposition(scene,"world");
                    Check(name+"-gpu-only-draw",frame.ColorRgba.Length==0&&renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"One actual GPU-only 1080p draw; this capacity case does not claim a consumer Present or a frame-rate measurement.");
                    record.AfterDrawAllocationBytes=renderer.Resources().AllocationBytes;record.MemoryBeforeDiagnostic=renderer.PipelineMemoryObservation();
                    var geometry=renderer.InspectDeferredGeometry();var lighting=renderer.InspectDeferredLighting();var guides=renderer.InspectDeferredGuides();var motion=renderer.InspectRenderMotion();var histories=renderer.InspectColorHistory();
                    string[] readable=package.ColorPipeline!.Inspect().Select(p=>p.Output).Concat(["extracted","deferred-guide-buffer","scaled"]).Distinct(StringComparer.Ordinal).OrderByDescending(id=>record.MemoryBeforeDiagnostic.Single(m=>m.Resource==id).Bytes).ThenBy(id=>id,StringComparer.Ordinal).ToArray();
                    record.TensorIds=[readable[0]];
                    Check(name+"-full-resource-contract",geometry.Width==width&&geometry.Height==height&&readable.Length==16&&histories.Length==4
                        &&histories.All(h=>h.Width==width&&h.Height==height&&h.Valid&&h.Frames==1)&&histories.SelectMany(h=>new[]{h.ReadBuffer,h.WriteBuffer}).Distinct().Count()==8,
                        "Presentation extent retains all sixteen public outputs and eight independent native History buffers.");
                    int x=(width-roiSize)/2,y=(height-roiSize)/2;var attachment=package.Deferred!.Layout.Attachments[0].Id;
                    var hdr=renderer.ReadDeferredLighting(x,y,roiSize,roiSize);long createdAfterHdr=renderer.Resources().Created;
                    var guide=renderer.ReadDeferredGuides(x,y,roiSize,roiSize);var surface=renderer.ReadDeferredGBuffer(attachment,x,y,roiSize,roiSize);
                    Check(name+"-bounded-roi-shared-pool",hdr.Values.Length==roiSize*roiSize*4&&guide.Values.Length==hdr.Values.Length&&surface.Values.Length==hdr.Values.Length
                        &&(legacy||renderer.Resources().Created==createdAfterHdr),"Three equal 256×256 RGBA float ROI reads, exactly 1MiB each and below the unchanged 4MiB ROI limit.");
                    foreach(var roi in new[]{("hdr",hdr.Values),("guide",guide.Values),("surface-"+attachment,surface.Values)})
                    {var raw=MemoryMarshal.AsBytes(roi.Item2.AsSpan());record.Rois.Add(new(0,roi.Item1,x,y,roiSize,roiSize,raw.Length,Hash(raw)));}
                    record.AfterRoiAllocationBytes=renderer.Resources().AllocationBytes;
                    var maximumTensor=renderer.ReadPipelineTensor(readable[0]);var tensorRaw=MemoryMarshal.AsBytes(maximumTensor.AsSpan());var tensorRead=renderer.LastPipelineTensorReadbackObservation()!;var tensorMemory=record.MemoryBeforeDiagnostic.Single(m=>m.Resource==readable[0]);
                    Check(name+"-maximum-tensor-full",(ulong)tensorRaw.Length==tensorMemory.Bytes&&maximumTensor.All(float.IsFinite)&&tensorRead.HostMappedBytes==tensorMemory.Bytes
                        &&tensorRead.SubmittedSerial==tensorRead.CompletedSerial,"Only the largest declared Tensor is exported; complete float bits and completed readback bytes are recorded.");
                    record.Tensors.Add(new(0,readable[0],maximumTensor.Length,Hash(tensorRaw),tensorRead));record.AfterTensorAllocationBytes=renderer.Resources().AllocationBytes;long stableCreated=renderer.Resources().Created;bool accumulated=false;
                    foreach(var h in histories)
                    {
                        var values=renderer.ReadColorHistory(h.Id);var raw=MemoryMarshal.AsBytes(values.AsSpan());var initial=MemoryMarshal.AsBytes(h.InitialRgba.AsSpan());
                        Check(name+"-full-history-"+h.Id,values.Length==pixels*4&&values.All(float.IsFinite),"One full retained 1080p float4 History, without an extra frame.");
                        for(int offset=0;offset<raw.Length;offset+=16)if(!raw.Slice(offset,16).SequenceEqual(initial)){accumulated=true;break;}
                        record.WarmHistoryHashes.Add(new(0,h.Id,Hash(raw)));
                    }
                    _=renderer.ReadDeferredLighting(x,y,roiSize,roiSize);_=renderer.ReadDeferredGuides(x,y,roiSize,roiSize);_=renderer.ReadDeferredGBuffer(attachment,x,y,roiSize,roiSize);
                    Check(name+"-diagnostic-nonadvance-reuse",renderer.Resources().Created==stableCreated&&renderer.InspectDeferredGeometry().DrawRevision==geometry.DrawRevision
                        &&renderer.InspectDeferredLighting().Revision==lighting.Revision&&renderer.InspectDeferredGuides().Revision==guides.Revision
                        &&renderer.InspectRenderMotion()?.Frames==motion?.Frames&&renderer.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).SequenceEqual(histories.Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer))),
                        "ROI/maximum Tensor/History requests and subsequent ROI reuse leave all retained source revisions and History handles unchanged.");
                    Check(name+"-reset-actually-warm",accumulated,"An actual stored signal differs from its initial value before resetting the one-frame cache.");
                    record.AfterDiagnosticAllocationBytes=renderer.Resources().AllocationBytes;record.MemoryAfterDiagnostic=renderer.PipelineMemoryObservation();
                    renderer.ResetColorHistory("memory-1080p-warm-reset");record.WarmReset=renderer.LastColorHistoryInitialization();var reset=renderer.InspectColorHistory();record.ResetPixelCount=pixels;record.ResetNonPowerOfTwo=(pixels&(pixels-1))!=0;
                    var nonzeroSeeds=reset.Where(h=>h.InitialRgba.Any(v=>BitConverter.SingleToInt32Bits(v)!=0)).Select(h=>h.InitialRgba.Select(BitConverter.SingleToInt32Bits).ToArray()).ToArray();int nonzero=nonzeroSeeds.Length,uploads=legacy?nonzero:nonzeroSeeds.Select(v=>(v[0],v[1],v[2],v[3])).Distinct().Count();var initialization=record.WarmReset!;
                    Check(name+"-warm-reset-observation",nonzero>0&&initialization.Mode==(legacy?"full-upload-reference":"seed-copy")&&initialization.TargetBuffers==8&&initialization.TargetBytes==(ulong)(pixels*16*8)
                        &&initialization.UploadBuffers==uploads&&initialization.NonzeroHistories==nonzero&&initialization.UploadBytes==(ulong)(uploads*(legacy?pixels*16:16))
                        &&initialization.WithUploadsAllocationBytes-initialization.BeforeAllocationBytes==checked((long)initialization.UploadAllocationBytes)&&initialization.AfterAllocationBytes==initialization.BeforeAllocationBytes&&initialization.CompletedSubmission>0,
                        "1080p initial uploads and completed transient native peak are separate from ordinary and diagnostic current allocations.");
                    Check(name+"-warm-reset-state-and-handles",reset.All(h=>!h.Valid&&h.Frames==0&&h.Generation==histories.Single(old=>old.Id==h.Id).Generation+1
                        &&h.ReadBuffer==histories.Single(old=>old.Id==h.Id).ReadBuffer&&h.WriteBuffer==histories.Single(old=>old.Id==h.Id).WriteBuffer)&&reset.SelectMany(h=>new[]{h.ReadBuffer,h.WriteBuffer}).Distinct().Count()==8&&renderer.InspectRenderMotion() is null,
                        "Warm reset retains all eight exact handles while invalidating the derived temporal cache once.");
                    foreach(var h in reset)
                    {
                        var values=renderer.ReadColorHistory(h.Id);var raw=MemoryMarshal.AsBytes(values.AsSpan());var initial=MemoryMarshal.AsBytes(h.InitialRgba.AsSpan());bool exact=raw.Length==pixels*16;
                        for(int offset=0;offset<raw.Length&&exact;offset+=16)exact=raw.Slice(offset,16).SequenceEqual(initial);
                        Check(name+"-reset-full-raw-"+h.Id,exact,"All 2,073,600 initial float4 pixels, including the expansion tail, match raw authored lane bits; only a hash is stored.");record.ResetHistoryHashes.Add(new(-1,h.Id,Hash(raw)));
                    }
                    Check(name+"-reset-read-nonadvance",renderer.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).SequenceEqual(reset.Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer))),"Reading reset values does not submit another render frame or swap History.");
                    record.Completed=true;
                }
                finally
                {
                    if(renderer is not null)
                    {
                        renderer.Dispose();record.Resources=renderer.Resources();var end=renderer.DevelopmentObservation();record.DeviceDestroyed=end.DeviceDestroyed;record.DeviceWaitIdleResult=end.DeviceWaitIdleResult;
                        Check(name+"-normal-dispose",record.Resources is{Live:0,AllocationBytes:0,Poisoned:false}&&record.Resources.Created==record.Resources.Destroyed&&end.DeviceDestroyed&&end.DeviceWaitIdleResult==0,"1080p producer GPU/native resources and presentation handles are reclaimed.");
                    }
                }
            }

            List<DeferredMemorySnapshot> Capture(bool legacy)
            {
                Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION",legacy?"1":null);
                Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING",legacy?"1":null);
                string name=legacy?"baseline":"optimized";ForwardRenderer? renderer=null;var record=new DeferredMemorySession{Allocation=name};report.Sessions.Add(record);
                var snapshots=new List<DeferredMemorySnapshot>();
                try
                {
                    renderer=package.CreateRenderer();record.Device=renderer.DeviceInfo.Name;
                    record.BeforeDrawAllocationBytes=renderer.Resources().AllocationBytes;record.MemoryBeforeDraw=renderer.PipelineMemoryObservation();
                    record.CreatedHistoryInitialization=renderer.LastColorHistoryInitialization();
                    record.DiagnosticStagingMode=renderer.DeferredDiagnosticStagingMode;
                    Check(name+"-explicit-allocation-policy",record.DiagnosticStagingMode==(legacy?"private-reference":"shared-renderer")
                        &&record.CreatedHistoryInitialization?.Mode==(legacy?"full-upload-reference":"seed-copy"),"Both comparison switches use the same previous optimized persistent allocation policy.");
                    var fixture=new DeferredGuideFixture(new string('a',64),true);
                    var plan=package.ColorPipeline!;
                    string[] ids=plan.Inspect().Select(p=>p.Output).Concat(["extracted","deferred-guide-buffer","scaled"]).Distinct(StringComparer.Ordinal)
                        .OrderByDescending(id=>renderer.PipelineMemoryObservation().Single(m=>m.Resource==id).Bytes).ThenBy(id=>id,StringComparer.Ordinal).ToArray();
                    record.TensorIds=ids;
                    Check(name+"-public-output-capacity",ids.Length==16&&renderer.InspectColorHistory().Length==4&&renderer.InspectColorHistory().SelectMany(h=>new[]{h.ReadBuffer,h.WriteBuffer}).Distinct().Count()==8,"All sixteen readable Tensor outputs and four ping-pong History declarations remain exposed.");
                    for(int frame=0;frame<4;frame++)
                    {
                        // The current owned Cascade fixture freezes the Game selection View. Use the
                        // same public camera instead of substituting the screen-space test camera.
                        var scene=fixture.Frame(frame,frame==2?.58f:frame==3?.62f:.5f,ForwardCamera.Game);var input=scene.ToForwardFrameInput();
                        var gpu=renderer.DrawComposition(scene,"world");var drawReadback=renderer.LastReadbackObservation();
                        Check(name+"-gpu-only-before-diagnostics-"+frame,gpu.ColorRgba.Length==0&&drawReadback is{HostMappedBytes:0,Copies.Length:0},"Actual Scene → world GPU-only draw precedes every same-frame export.");
                        if(frame==0){record.AfterDrawAllocationBytes=renderer.Resources().AllocationBytes;record.MemoryBeforeDiagnostic=renderer.PipelineMemoryObservation();}
                        var motion=renderer.InspectRenderMotion();var history=renderer.InspectColorHistory();var geometry=renderer.InspectDeferredGeometry();var lighting=renderer.InspectDeferredLighting();var guides=renderer.InspectDeferredGuides();
                        if(frame==0)
                        {
                            var vertices=input.Scene.Meshes[0].Vertices.ToArray();vertices[0].Position.X+=.01f;var meshes=input.Scene.Meshes.ToArray();meshes[0]=meshes[0] with{Vertices=vertices};
                            var materials=input.Scene.Materials.ToArray();materials[0]=materials[0] with{Roughness=materials[0].Roughness==.6f?.5f:.6f};
                            foreach(var candidate in new[]{("mesh",input with{Scene=input.Scene with{Meshes=meshes}}),("material",input with{Scene=input.Scene with{Materials=materials}})})
                            {
                                long candidateCreated=renderer.Resources().Created;string? code=null;
                                try{_=renderer.CapturePipelineDevelopment(candidate.Item2);}catch(RenderContractException error){code=error.Code;}
                                Check(name+"-retained-static-asset-rejection-"+candidate.Item1,code=="RELOAD_UNANNOUNCED_ASSET"&&Retained()&&renderer.Resources().Created==candidateCreated,
                                    "Same Binding with an unannounced "+candidate.Item1+" edit is explicitly rejected before GPU work, retaining source revisions and all eight History handles; code="+code);
                            }
                            foreach(var pass in gpu.Graph.Passes)for(int index=0;index<pass.Accesses.Length;index++)
                                if(pass.Accesses[index].ResourceId is "output" or "depth" or "objectId")pass.Accesses[index]=pass.Accesses[index] with{ResourceId="invalid-public-frame-resource"};
                            gpu.Graph.Passes[0]=gpu.Graph.Passes[0] with{Accesses=[new("invalid-public-pass-resource","transfer-write")]};
                        }
                        ReadRois(frame,false);
                        var drawn=renderer.CapturePipelineDevelopment(input);var tensors=new Dictionary<string,byte[]>(StringComparer.Ordinal);var histories=new Dictionary<string,byte[]>(StringComparer.Ordinal);
                        if(frame==0)Check(name+"-public-frame-metadata-isolated",Retained()&&drawn.Graph.Passes.Length==3
                            &&drawn.Graph.Passes.All(p=>p.Id is "readback-pass" or "diagnostic-copy-pass" or "host-pass")
                            &&drawn.Graph.Passes.SelectMany(p=>p.Accesses).All(a=>!a.ResourceId.StartsWith("invalid-public-",StringComparison.Ordinal)),
                            "Mutating both public Passes and nested Accesses cannot alter private retained Graph authority or cause another render frame.");
                        byte[] depth=MemoryMarshal.AsBytes(drawn.Depth.AsSpan()).ToArray(),objectIds=MemoryMarshal.AsBytes(drawn.ObjectIds.AsSpan()).ToArray(),shadow=MemoryMarshal.AsBytes(drawn.ShadowDepth.AsSpan()).ToArray();
                        Check(name+"-full-diagnostic-coverage-"+frame,drawn.Depth.Any(d=>d<1)&&drawn.ObjectIds.Any(id=>id!=0)&&drawn.ShadowDepth.All(v=>v==1f));
                        foreach(string id in ids)
                        {
                            float[] values=renderer.ReadPipelineTensor(id);byte[] raw=MemoryMarshal.AsBytes(values.AsSpan()).ToArray();var memory=record.MemoryBeforeDiagnostic.Single(m=>m.Resource==id);
                            var read=renderer.LastPipelineTensorReadbackObservation()!;
                            Check(name+"-full-tensor-"+frame+"-"+id,raw.Length==(long)memory.Bytes&&values.All(float.IsFinite)&&read.HostMappedBytes==memory.Bytes
                                &&read.Copies is[{BufferOffset:0}copy]&&copy.ResourceId==id&&copy.Bytes==memory.Bytes&&read.SubmittedSerial==read.CompletedSerial);
                            tensors.Add(id,raw);record.Tensors.Add(new(frame,id,values.Length,Hash(raw),read));
                        }
                        foreach(var h in history)
                        {
                            var values=renderer.ReadColorHistory(h.Id);byte[] raw=MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
                            Check(name+"-full-history-"+frame+"-"+h.Id,values.Length==package.Settings.RenderWidth*package.Settings.RenderHeight*4&&values.All(float.IsFinite));
                            histories.Add(h.Id,raw);record.HistoryHashes.Add(new(frame,h.Id,Hash(raw)));
                        }
                        Check(name+"-diagnostics-nonadvance-"+frame,Retained(),"ROI, full planes, every Tensor and History read preserve geometry/lighting/Guide revisions and retained Temporal state.");
                        var retained=renderer.CapturePipelineDevelopment(input);
                        Check(name+"-retained-full-nonadvance-"+frame,retained.ColorRgba.AsSpan().SequenceEqual(drawn.ColorRgba)&&retained.Depth.AsSpan().SequenceEqual(drawn.Depth)
                            &&retained.ObjectIds.AsSpan().SequenceEqual(drawn.ObjectIds)&&retained.ShadowDepth.AsSpan().SequenceEqual(drawn.ShadowDepth)
                            &&Retained());
                        long created=renderer.Resources().Created;ReadRois(frame,true);_ =renderer.ReadPipelineTensor(ids[0]);_ =renderer.ReadColorHistory(history[0].Id);
                        Check(name+"-diagnostic-staging-reused-"+frame,renderer.Resources().Created==created,"Largest tensor is exported first; subsequent whole-buffer diagnostic reads reuse staging.");
                        record.ColorHashes.Add(Hash(drawn.ColorRgba));record.DiagnosticHashes.Add(new(frame,Hash(depth),Hash(objectIds),Hash(shadow)));
                        snapshots.Add(new(drawn.ColorRgba,depth,objectIds,shadow,tensors,histories));

                        bool Retained()=>renderer.InspectDeferredGeometry().DrawRevision==geometry.DrawRevision
                            &&renderer.InspectDeferredLighting().Revision==lighting.Revision&&renderer.InspectDeferredLighting().SourceDrawRevision==lighting.SourceDrawRevision
                            &&renderer.InspectDeferredGuides().Revision==guides.Revision&&renderer.InspectDeferredGuides().SourceDrawRevision==guides.SourceDrawRevision
                            &&renderer.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).SequenceEqual(history.Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)))
                            &&renderer.InspectRenderMotion()?.Frames==motion?.Frames&&renderer.InspectRenderMotion()?.Generation==motion?.Generation;
                    }
                    long stableCreated=renderer.Resources().Created;
                    var gpuFrame=renderer.DrawComposition(fixture.Frame(4,.65f,ForwardCamera.Game),"world");var readback=renderer.LastReadbackObservation();
                    Check(name+"-normal-gpu-no-readback-after-diagnostic",gpuFrame.ColorRgba.Length==0&&readback is{HostMappedBytes:0}&&readback.Copies.Length==0
                        &&renderer.Resources().Created==stableCreated&&renderer.InspectColorHistory().All(h=>h.Frames==5)&&renderer.InspectRenderMotion()?.Frames==5);
                    record.AfterDiagnosticAllocationBytes=renderer.Resources().AllocationBytes;record.MemoryAfterDiagnostic=renderer.PipelineMemoryObservation();
                    var warm=renderer.InspectColorHistory();bool hasAccumulatedValue=false;
                    foreach(var h in warm)
                    {
                        var values=renderer.ReadColorHistory(h.Id);byte[] raw=MemoryMarshal.AsBytes(values.AsSpan()).ToArray();byte[] initial=MemoryMarshal.AsBytes(h.InitialRgba.AsSpan()).ToArray();
                        for(int offset=0;offset<raw.Length;offset+=16)if(!raw.AsSpan(offset,16).SequenceEqual(initial)){hasAccumulatedValue=true;break;}
                        record.WarmHistoryHashes.Add(new(4,h.Id,Hash(raw)));
                    }
                    Check(name+"-reset-actually-warm",hasAccumulatedValue,"At least one retained History contains an actual accumulated signal different from its authored initial value before reset.");
                    renderer.ResetColorHistory("memory-warm-reset");record.WarmReset=renderer.LastColorHistoryInitialization();var reset=renderer.InspectColorHistory();
                    Check(name+"-warm-reset-state",warm.All(h=>h.Valid&&h.Frames==5)&&reset.All(h=>!h.Valid&&h.Frames==0&&h.ResetReason=="memory-warm-reset")
                        &&reset.All(h=>h.Generation==warm.Single(old=>old.Id==h.Id).Generation+1&&h.ReadBuffer==warm.Single(old=>old.Id==h.Id).ReadBuffer&&h.WriteBuffer==warm.Single(old=>old.Id==h.Id).WriteBuffer)
                        &&reset.SelectMany(h=>new[]{h.ReadBuffer,h.WriteBuffer}).Distinct().Count()==8&&renderer.InspectRenderMotion() is null,
                        "Warm reset clears derived caches, advances generation once and retains all eight exact native handles.");
                    var nonzeroSeeds=reset.Where(h=>h.InitialRgba.Any(v=>BitConverter.SingleToInt32Bits(v)!=0)).Select(h=>h.InitialRgba.Select(BitConverter.SingleToInt32Bits).ToArray()).ToArray();
                    int nonzero=nonzeroSeeds.Length,uploadCount=legacy?nonzero:nonzeroSeeds.Select(v=>(v[0],v[1],v[2],v[3])).Distinct().Count();long pixels=(long)package.Settings.RenderWidth*package.Settings.RenderHeight;
                    record.ResetPixelCount=pixels;record.ResetNonPowerOfTwo=(pixels&(pixels-1))!=0;
                    var initialization=record.WarmReset!;
                    Check(name+"-warm-reset-upload-observation",nonzero>0&&initialization.Mode==(legacy?"full-upload-reference":"seed-copy")&&initialization.TargetBuffers==8&&initialization.NonzeroHistories==nonzero&&initialization.TargetBytes==(ulong)(8*pixels*16)
                        &&initialization.UploadBuffers==uploadCount&&initialization.UploadBytes==(ulong)(uploadCount*(legacy?pixels*16:16))
                        &&initialization.WithUploadsAllocationBytes-initialization.BeforeAllocationBytes==checked((long)initialization.UploadAllocationBytes)
                        &&initialization.AfterAllocationBytes==initialization.BeforeAllocationBytes&&initialization.CompletedSubmission>0
                        &&initialization.FillCommands==2*(4-nonzero)&&initialization.CopyCommands>=2*nonzero,
                        "Completed raw float4 initialization records only transient uploads; initial zero fills and complete read/write targets are retained.");
                    foreach(var h in reset)
                    {
                        var values=renderer.ReadColorHistory(h.Id);byte[] raw=MemoryMarshal.AsBytes(values.AsSpan()).ToArray();byte[] initial=MemoryMarshal.AsBytes(h.InitialRgba.AsSpan()).ToArray();bool exact=raw.Length==pixels*16;
                        for(int offset=0;offset<raw.Length&&exact;offset+=16)exact=raw.AsSpan(offset,16).SequenceEqual(initial);
                        Check(name+"-warm-reset-full-raw-"+h.Id,exact,"Every initial float4 lane is copied bit-for-bit through the final pixel; pixels="+pixels+"; non-power-of-two="+record.ResetNonPowerOfTwo);record.ResetHistoryHashes.Add(new(-1,h.Id,Hash(raw)));
                    }
                    Check(name+"-warm-reset-read-nonadvance",renderer.InspectColorHistory().Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).SequenceEqual(reset.Select(h=>(h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer))),"Reset diagnostic export never advances or swaps History.");
                    record.Completed=true;return snapshots;

                    void ReadRois(int frame,bool repeat)
                    {
                        int width=Math.Min(2,package.Settings.RenderWidth),height=Math.Min(2,package.Settings.RenderHeight);
                        int x=Math.Max(0,package.Settings.RenderWidth/2-width/2),y=Math.Max(0,package.Settings.RenderHeight/2-height/2);
                        long createdBefore=renderer.Resources().Created;var hdr=renderer.ReadDeferredLighting(x,y,width,height);long createdAfterHdr=renderer.Resources().Created;
                        var guide=renderer.ReadDeferredGuides(x,y,width,height);var attachment=package.Deferred!.Layout.Attachments[0].Id;var surface=renderer.ReadDeferredGBuffer(attachment,x,y,width,height);
                        var depth=renderer.ReadDeferredGBuffer("depth",x,y,width,height);var ids=renderer.ReadDeferredGBuffer("objectId",x,y,width,height);
                        Check(name+"-roi-bounds-"+frame+(repeat?"-repeat":""),hdr.Values.Length==width*height*4&&guide.Values.Length==width*height*4&&surface.Values.Length==width*height*4
                            &&depth.Values.Length==width*height&&ids.ObjectIds.Length==width*height&&hdr.Values.All(float.IsFinite)&&guide.Values.All(float.IsFinite)&&surface.Values.All(float.IsFinite),"HDR/Guide/Surface/depth/exact ID retain equal small ROI dimensions.");
                        if(!legacy)Check(name+"-roi-shared-pool-"+frame+(repeat?"-repeat":""),renderer.Resources().Created==createdAfterHdr,"Equal or smaller Guide and geometry requests share the completed HDR staging pool.");
                        if(repeat)Check(name+"-roi-after-max-tensor-no-allocation-"+frame,renderer.Resources().Created==createdBefore,"Largest Tensor capacity is reused by every later ROI and History diagnostic.");
                        else foreach(var roi in new[]{("hdr",MemoryMarshal.AsBytes(hdr.Values.AsSpan()).ToArray()),("guide",MemoryMarshal.AsBytes(guide.Values.AsSpan()).ToArray()),("surface-"+attachment,MemoryMarshal.AsBytes(surface.Values.AsSpan()).ToArray()),("depth",MemoryMarshal.AsBytes(depth.Values.AsSpan()).ToArray()),("objectId",MemoryMarshal.AsBytes(ids.ObjectIds.AsSpan()).ToArray())})
                            record.Rois.Add(new(frame,roi.Item1,x,y,width,height,roi.Item2.Length,Hash(roi.Item2)));
                    }
                }
                finally
                {
                    if(renderer is not null)
                    {
                        renderer.Dispose();record.Resources=renderer.Resources();var end=renderer.DevelopmentObservation();record.DeviceDestroyed=end.DeviceDestroyed;record.DeviceWaitIdleResult=end.DeviceWaitIdleResult;
                        Check(name+"-normal-dispose",record.Resources is{Live:0,AllocationBytes:0,Poisoned:false}&&record.Resources.Created==record.Resources.Destroyed&&end.DeviceDestroyed&&end.DeviceWaitIdleResult==0);
                    }
                }
            }
        }
        catch(Exception error){report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_ALLOCATIONS",previous);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",profile);
            Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION",previousHistory);Environment.SetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING",previousStaging);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,DeferredMemoryJson.Default.DeferredMemoryReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
}

internal sealed class DeferredMemorySession
{
    public string Allocation{get;set;}="";public bool Completed{get;set;}public string? Device{get;set;}public long BeforeDrawAllocationBytes{get;set;}public long AfterDrawAllocationBytes{get;set;}
    public string[] TensorIds{get;set;}=[];public List<string> ColorHashes{get;set;}=[];public List<DeferredMemoryTensor> Tensors{get;set;}=[];public List<DeferredMemoryHistoryHash> HistoryHashes{get;set;}=[];
    public List<DeferredMemoryDiagnosticHashes> DiagnosticHashes{get;set;}=[];
    public long AfterDiagnosticAllocationBytes{get;set;}public List<DeferredMemoryRoi> Rois{get;set;}=[];public List<DeferredMemoryHistoryHash> ResetHistoryHashes{get;set;}=[];
    public long AfterRoiAllocationBytes{get;set;}public long AfterTensorAllocationBytes{get;set;}
    public List<DeferredMemoryHistoryHash> WarmHistoryHashes{get;set;}=[];
    public ColorHistoryInitializationObservation? CreatedHistoryInitialization{get;set;}public ColorHistoryInitializationObservation? WarmReset{get;set;}
    public string? DiagnosticStagingMode{get;set;}
    public long ResetPixelCount{get;set;}public bool ResetNonPowerOfTwo{get;set;}
    public GpuProfileMemory[] MemoryBeforeDraw{get;set;}=[];public GpuProfileMemory[] MemoryBeforeDiagnostic{get;set;}=[];public GpuProfileMemory[] MemoryAfterDiagnostic{get;set;}=[];public ForwardNativeResources? Resources{get;set;}
    public bool DeviceDestroyed{get;set;}public int? DeviceWaitIdleResult{get;set;}
}
internal sealed record DeferredMemoryHistoryHash(int Frame,string Id,string Sha256);
internal sealed record DeferredMemoryDiagnosticHashes(int Frame,string DepthSha256,string ObjectIdsSha256,string LegacyShadowSha256);
internal sealed record DeferredMemoryTensor(int Frame,string Id,int Floats,string Sha256,ForwardReadbackObservation Readback);
internal sealed record DeferredMemoryRoi(int Frame,string Resource,int X,int Y,int Width,int Height,int Bytes,string Sha256);
internal sealed class DeferredMemoryReport
{
    public string Status{get;set;}="failed";public string? Failure{get;set;}public string Runtime{get;set;}="";public int ProcessId{get;set;}
    public string? PayloadSha256{get;set;}public int PayloadBytes{get;set;}public PipelineCheck[] Checks{get;set;}=[];public List<DeferredMemorySession> Sessions{get;set;}=[];
    public List<DeferredMemorySession> PresentationSessions{get;set;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DeferredMemoryReport))]
internal partial class DeferredMemoryJson:JsonSerializerContext;
