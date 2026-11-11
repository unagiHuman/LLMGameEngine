using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int Gpu2ViewLayerRun(string[] args)
    {
        if(args.Length!=4||!int.TryParse(args[3],out int frames)||frames is not (1 or 2))return 2;
        string root=args[0],shaders=args[1],output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        try
        {
            using var host=new RenderThreadHost();
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"))
            {OverlayShaders=new(Path.Combine(shaders,"ui-overlay.vert.spv"),Path.Combine(shaders,"ui-overlay.frag.spv"))};
            var settings=new RenderPipelineSettings(64,48,64,48);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var discovery=host.CreateRendererAsync(new(paths,settings,effects)).GetAwaiter().GetResult();var caps=discovery.Capabilities;
            var discoveryRetired=discovery.DisposeAsync().GetAwaiter().GetResult();
            Check("view-layer-discovery-retired",discoveryRetired.Resources is{Live:0,AllocationBytes:0}&&discoveryRetired.Resources.Created==discoveryRetired.Resources.Destroyed,"Discovery resources retired.");
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            paths=paths with{MaterialPackage=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),screenData:true).Package};
            var mb=new RenderShaderBuilder(RenderShaderKind.Material);var mg=mb.Graph;var tint=mg.Constant(new Vector3(.4f,.3f,.2f),ShaderSemantic.LinearColor);
            var material=mb.BuildPremultipliedSurface("fixtureSurface",new(mg.Compose(tint,mg.Constant(.5f)),mg.Constant(0f),mg.Constant(1f),mg.Constant(Vector3.Zero,ShaderSemantic.LinearColor),mg.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)){LightingRadiance=tint});
            var light=new RenderGBufferLightingBuilder(RenderGBufferLayout.StandardHalf);
            var lighting=light.BuildRadiance("fixtureLighting",light.Graph.Rgb(light.Surface.BaseColor),addEmission:false);
            var job=new RenderAuthoringJob(cooker);
            var profile=new RenderTargetProfile("windows-view-layer-fixture",1,"windows",["deferred-surface-v1","fxaa-v1"],requiredFeatures:[RenderPremultipliedLayerDefinition.Capability]);
            var build=job.Build(c=>
            {
                c.Material("surface",material);
                var rootView=c.Deferred("fixtureGeometry","world","view",lighting,memoryBudget:256L*1024*1024,guideStorage:RenderDeferredGuideStorage.GBufferImage);
                var view=c.Resources.History("viewCache");c.Resources.HistoryResetScope(view,RenderHistoryResetScope.View);
                var shared=c.Resources.History("sharedCache");var b=new RenderShaderBuilder();var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
                var current=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
                var blend=g.Lerp(current,g.Sample(b.History("oldView",view),uv,g.Constant(0f)),g.Constant(.25f));
                var color=c.Color("fixtureTemporal",rootView.Color,b.Build("fixtureTemporal",g.Lerp(blend,g.Sample(b.History("oldShared",shared),uv,g.Constant(0f)),g.Constant(.125f))));
                c.Resources.StoreHistory(view,color);c.Resources.StoreHistory(shared,color);
                return c.PremultipliedLayer("fixtureLayer",color,rootView.Depth,RenderSceneSelection.Include(3u));
            },profile,caps,defaultSurface:paths.MaterialPackage!.Fragment);
            var plan=build.RequirePlan();
            var displaySettings=settings with{RenderWidth=1920,RenderHeight=1080,OutputWidth=1920,OutputHeight=1080};
            var renderer=host.CreateRendererAsync(new(paths with{MaterialPrograms=build.MaterialPrograms},displaySettings,effects with{ColorPipeline=plan},gpuPresentation:true,gpuFramesInFlight:frames)).GetAwaiter().GetResult();
            var scene=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("layers",.6f)).AddMesh(ForwardGeometry.Quad("wall",.8f))
                .AddMaterial(new("transparent",new(0,0,0,1),0,.5f,[0,0,0,255],Hash("fixture"u8),"fixture"){Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=material.MaterialBinding("surface")})
                .AddOpaqueMaterial("wall-material",new(.02f,.03f,.04f,1)).AddInstance("layers-object","layers","transparent",Matrix4x4.Identity,3,false)
                .AddInstance("wall-object","wall","wall-material",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch);
            var binding=Input(Hash("fixture"u8)).Binding;
            RenderFramePacket Packet(int sequence)=>new(scene.BuildFrame(binding with{Tick=sequence},"view",shadowEnabled:false,instanced:false),"world",sequence,[]);
            GpuSharingProbe.Gpu2ViewLayer(host,renderer,Packet,frames,output,()=>
            {
                bool rejected=false;try{_=job.Build(c=>{c.Resources.History("duplicate");c.Resources.History("duplicate");return c.Deferred("bad","world","view",lighting).Color;},RenderTargetProfile.WindowsDeferred,caps,defaultSurface:paths.MaterialPackage!.Fragment).RequirePlan();}catch(RenderContractException){rejected=true;}
                Check("view-layer-bad-candidate-rejected",rejected,"Invalid duplicate resource is rejected before replacing the accepted owner.");
                bool nativeRejected=false;
                try{_=host.CreateRendererAsync(new(paths with{MaterialPrograms=build.MaterialPrograms},settings,effects with{ColorPipeline=plan},gpuPresentation:false,gpuFramesInFlight:2)).GetAwaiter().GetResult();}
                catch(RenderContractException error)when(error.Code=="GPU_FRAMES_FUSED_DEFERRED_REQUIRED"){nativeRejected=true;}
                var candidates=host.Inspect().CandidateTeardowns;
                Check("view-layer-native-candidate-rejected",nativeRejected&&candidates.Length>0&&candidates.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"Invalid GPU2 candidate is rejected after creation and all candidate resources are reclaimed.");
            });
            if(frames==2)
            {
                byte[] encoded=DevelopmentPipelinePackage.Create(paths.MaterialPackage!,null,settings,paths,effects.EffectsCompute,plan,build.MaterialPrograms);
                var package=DevelopmentPipelinePackage.Load(encoded);
                byte[] nonDeferred=DevelopmentPipelinePackage.Create(paths.MaterialPackage!,null,settings,paths,effects.EffectsCompute);
                var invalidGpu2Package=DevelopmentPipelinePackage.Load(nonDeferred);
                byte[] other=DevelopmentPipelinePackage.Create(paths.MaterialPackage!,null,settings with{Exposure=1.25f},paths,effects.EffectsCompute,plan,build.MaterialPrograms);
                var otherPackage=DevelopmentPipelinePackage.Load(other);
                GpuSharingProbe.Gpu2LocalWindowFixture(package,invalidGpu2Package,otherPackage,i=>Packet(i).Scene,output);
                GpuSharingProbe.Gpu2DeferredOverlayFixture(package,paths.OverlayShaders!,i=>Packet(i).Scene,output);
            }
            File.WriteAllText(Path.Combine(output,"checks.json"),JsonSerializer.Serialize(Checks.ToArray(),PipelineJson.Default.PipelineCheckArray));
            return 0;
        }
        catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());Console.Error.WriteLine(error);return 1;}
    }
}

internal static partial class GpuSharingProbe
{
    internal static void Gpu2DeferredOverlayFixture(DevelopmentPipelinePackage package,UiOverlayShaderPaths overlayShaders,Func<int,RenderSceneFrame> scene,string output)
    {
        void Check(string id,bool ok,string detail)=>Program.TemporalGuardCheck(id,ok,detail);
        using var window=new GpuShareWindow(1920,1080);
        var texture=new Texture2DAsset(1,1,[255,70,20,192],TextureColorSpace.Srgb);
        var layer=new UiCanvas(1920,1080).AddImage(texture,new(20,30,100,90)).Build();
        ForwardFrameInput Input(int i)=>scene(i).ToForwardFrameInput() with{Overlay=i==2?null:layer};
        var noShaders=package.CreateThreadedWindowPresenter(window.Child,new());
        try
        {
            bool rejected=false;
            if(noShaders.TrySubmit(Input(1)))try{noShaders.TryPresentNext(true,out _);}catch(RenderContractException error)when(error.Code=="UI_OVERLAY_SHADERS_REQUIRED"){rejected=true;}
            Check("local-deferred-overlay-shaders-required",rejected&&noShaders.TrySubmit(Input(2))&&noShaders.TryPresentNext(true,out _),"Omitting explicit overlay shaders preserves the diagnostic and the owner can continue with no overlay.");
        }
        finally{noShaders.Dispose();}
        var baseline=new List<byte[]>();
        using(var owner=package.CreateGpuPresentationRenderer(overlayShaders))
        using(var present=owner.CreateWindowPresenter(window.Child))
            for(int i=1;i<=3;i++){present.Present(Input(i),true);baseline.Add(present.CaptureDiagnosticRgba());}
        var candidate=package.CreateThreadedWindowPresenter(window.Child,new(){OverlayShaders=overlayShaders});
        try
        {
            for(int i=1;i<=3;i++)
            {
                bool accepted=candidate.TrySubmit(Input(i));
                bool equal=accepted&&candidate.TryPresentNext(true,out _,true)&&candidate.CaptureDiagnosticRgba().AsSpan().SequenceEqual(baseline[i-1]);
                Check("local-deferred-overlay-"+i,equal,"GPU1 and GPU2 image bytes agree with image overlay enabled/disabled and View/Shared History.");
            }
            bool rejected=false;
            try{using var invalid=package.CreateThreadedWindowPresenter(window.Child,new(){OverlayShaders=new("missing-ui-v.spv","missing-ui-f.spv")});}
            catch(Exception error)when(error.Data["RendererCandidateTeardown"] is ForwardNativeResources failed&&failed.Created>0&&failed.Live==0&&failed.AllocationBytes==0){rejected=true;}
            Check("local-deferred-overlay-failed-candidate",rejected&&candidate.TrySubmit(Input(4))&&candidate.TryPresentNext(true,out _),"A failed separate candidate keeps the accepted owner usable.");
        }
        finally{candidate.Dispose();}
        Check("local-deferred-overlay-retirement",candidate.Retirement?.Resources is {Live:0,AllocationBytes:0} r&&r.Created==r.Destroyed
            &&candidate.ConsumerRetirement is {Live:0,AllocationBytes:0} c&&c.Created==c.Destroyed&&c.NtHandlesOpened==c.NtHandlesClosed,
            "Deferred overlay owner and consumer retire normally.");
        File.WriteAllText(Path.Combine(output,"local-deferred-overlay.txt"),"Three GPU1/GPU2 overlay comparisons and retirement are included in checks.json.\n");
    }
    internal static void Gpu2LocalWindowFixture(DevelopmentPipelinePackage package,DevelopmentPipelinePackage invalidGpu2Package,DevelopmentPipelinePackage otherPackage,Func<int,RenderSceneFrame> scene,string output)
    {
        void Check(string id,bool ok,string detail)=>Program.TemporalGuardCheck(id,ok,detail);
        using var window=new GpuShareWindow(1920,1080);
        byte[] baseline;ColorHistoryState[] oldHistory;Dictionary<string,byte[]> oldHistoryBytes;
        using(var renderer=package.CreateGpuPresentationRenderer())
        {
            using var presenter=renderer.CreateWindowPresenter(window.Child);
            for(int i=1;i<=4;i++)presenter.Present(scene(i),"world",captureDiagnostic:i==4);
            baseline=presenter.CaptureDiagnosticRgba();oldHistory=renderer.InspectColorHistory();
            oldHistoryBytes=oldHistory.ToDictionary(h=>h.Id,h=>System.Runtime.InteropServices.MemoryMarshal.AsBytes(renderer.ReadColorHistory(h.Id).AsSpan()).ToArray());
        }
        var cacheDirectory=Path.Combine(output,"driver-cache");
        var options=new RenderWindowPresentationOptions(2,Path.Combine(output,"gpu2-timing")){PipelineCacheDirectory=cacheDirectory};
        var candidate=package.CreateThreadedWindowPresenter(window.Child,options);
        try
        {
            var firstCache=candidate.InspectDriverPipelineCache();
            Check("local-cache-created",firstCache.Enabled&&firstCache.Path is not null&&File.Exists(firstCache.Path)&&firstCache.SavedBytes>0&&!firstCache.Rejected,
                "The GPU2 owner creates an optional package-specific driver cache.");
            for(int i=1;i<=4;i+=2)
            {
                Check("local-submit-"+i,candidate.TrySubmit(scene(i),"world"),"First owned scene accepted.");
                Check("local-submit-"+(i+1),candidate.TrySubmit(scene(i+1),"world"),"Second owned scene accepted.");
                Check("local-capacity-"+i,!candidate.TrySubmit(scene(i+1),"world"),"The third scene is not accepted.");
                Check("local-present-"+i,candidate.TryPresentNext(true,out _),"Oldest completion presented and exactly released.");
                Check("local-present-"+(i+1),candidate.TryPresentNext(true,out _,captureDiagnostic:i==3),"Next completion presented and exactly released.");
            }
            var image=candidate.CaptureDiagnosticRgba();var history=candidate.InspectColorHistory();
            Check("local-gpu1-gpu2-image",baseline.AsSpan().SequenceEqual(image),"Local GPU1 and GPU2 diagnostic RGBA bytes match.");
            File.WriteAllLines(Path.Combine(output,"local-history-receipts.txt"),oldHistory.Select(h=>"GPU1 "+h).Concat(history.Select(h=>"GPU2 "+h)));
            Check("local-gpu1-gpu2-history",oldHistory.Select(h=>h with{ReadBuffer=0,WriteBuffer=0}).SequenceEqual(history.Select(h=>h with{ReadBuffer=0,WriteBuffer=0})),
                "Logical History receipts agree; native buffer handles are local to their separate owners.");
            Check("local-gpu1-gpu2-history-bytes",history.All(h=>oldHistoryBytes.TryGetValue(h.Id,out var expected)
                &&System.Runtime.InteropServices.MemoryMarshal.AsBytes(candidate.ReadColorHistory(h.Id).AsSpan()).SequenceEqual(expected)),
                "Explicit diagnostic readback compares the actual completed History payload bytes.");
            RenderThreadHostObservation? failedObservation=null;bool nativeRejected=false;
            try{_=invalidGpu2Package.CreateThreadedWindowPresenter(window.Child,new(2){PipelineCacheDirectory=cacheDirectory},observation=>failedObservation=observation);}
            catch(RenderContractException e)when(e.Code=="GPU_FRAMES_FUSED_DEFERRED_REQUIRED"){nativeRejected=true;}
            Check("local-native-candidate-rejected",nativeRejected&&failedObservation?.CandidateTeardowns is {Length:>0} retired
                &&retired.All(r=>r.Created>0&&r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),
                "Non-Deferred candidate fails after native creation, and the candidate owner retires all native resources.");
            var retained=candidate.InspectColorHistory();
            Check("local-native-candidate-preserves-history",history.SequenceEqual(retained)
                &&retained.All(h=>oldHistoryBytes.TryGetValue(h.Id,out var bytes)
                    &&System.Runtime.InteropServices.MemoryMarshal.AsBytes(candidate.ReadColorHistory(h.Id).AsSpan()).SequenceEqual(bytes)),
                "Failed native candidate preserves the accepted owner's exact History handles, receipts and bytes.");
            Check("local-native-candidate-old-usable",candidate.TrySubmit(scene(5),"world")&&candidate.TryPresentNext(true,out _),
                "Accepted local owner can submit and present after the native candidate fails.");
            using(var otherWindow=new GpuShareWindow(1920,1080))
            {
                var cacheOptions=new RenderWindowPresentationOptions(2){PipelineCacheDirectory=cacheDirectory};
                var same=package.CreateThreadedWindowPresenter(otherWindow.Child,cacheOptions);
                var warm=same.InspectDriverPipelineCache();same.Dispose();
                Check("local-cache-same-package",warm.Enabled&&!warm.Rejected&&warm.LoadedBytes>0&&warm.Path==firstCache.Path,
                    "The same package and device reload the recorded cache; this is not a per-pipeline hit claim.");
                Check("local-cache-same-retirement",same.Retirement?.Resources is {Live:0,AllocationBytes:0} sameResources&&sameResources.Created==sameResources.Destroyed,
                    "The warm candidate owner retires normally.");
                var otherOwner=otherPackage.CreateThreadedWindowPresenter(otherWindow.Child,cacheOptions);
                var otherCache=otherOwner.InspectDriverPipelineCache();otherOwner.Dispose();
                Check("local-cache-other-package-key",otherPackage.PayloadSha256!=package.PayloadSha256&&otherCache.Path is not null&&otherCache.Path!=firstCache.Path
                    &&otherCache.LoadedBytes==0&&!otherCache.Rejected&&otherCache.Diagnostic?.StartsWith("DRIVER_CACHE_KEY_MISS",StringComparison.Ordinal)==true,
                    "A different owned package has another key and does not load the first package's cache.");
                File.Copy(firstCache.Path!,otherCache.Path!,true);
                var mismatchOwner=otherPackage.CreateThreadedWindowPresenter(otherWindow.Child,cacheOptions);
                var mismatch=mismatchOwner.InspectDriverPipelineCache();mismatchOwner.Dispose();
                Check("local-cache-wrong-package-rejected",mismatch.Rejected&&mismatch.LoadedBytes==0&&mismatch.Diagnostic=="DRIVER_CACHE_IDENTITY",
                    "A cache file copied under another package's key is rejected before driver import.");
                var damaged=File.ReadAllBytes(otherCache.Path!);damaged[^1]^=0x80;File.WriteAllBytes(otherCache.Path!,damaged);
                var corruptOwner=otherPackage.CreateThreadedWindowPresenter(otherWindow.Child,cacheOptions);
                var corrupt=corruptOwner.InspectDriverPipelineCache();corruptOwner.Dispose();
                Check("local-cache-corruption-rejected",corrupt.Rejected&&corrupt.LoadedBytes==0&&corrupt.Diagnostic=="DRIVER_CACHE_DATA",
                    "A damaged cache payload is rejected before driver import.");
                Check("local-cache-candidate-recovery",new[]{otherOwner,mismatchOwner,corruptOwner}.All(x=>x.Retirement?.Resources is {Live:0,AllocationBytes:0} resources&&resources.Created==resources.Destroyed),
                    "All cache test candidates retire their native resources.");
            }
            Check("local-cache-failure-old-usable",candidate.TrySubmit(scene(6),"world")&&candidate.TryPresentNext(true,out _),
                "The accepted owner remains usable after cache misses and rejected cache candidates.");
            Check("local-submit-before-resize",candidate.TrySubmit(scene(5),"world"),"A frame is accepted before Resize.");
            candidate.Resize(1280,720);Check("local-resize-drain",candidate.Pending==0,"Resize presents and releases accepted work first.");
            bool rejected=false;try{_=package.CreateThreadedWindowPresenter(window.Child,new(3));}catch(RenderContractException e)when(e.Code=="GPU_FRAMES_CAPACITY"){rejected=true;}
            Check("local-candidate-rejected-old-kept",rejected&&candidate.TrySubmit(scene(6),"world"),"Rejected candidate leaves the accepted owner usable.");
            candidate.Dispose();
            Check("local-close-recovery",candidate.Retirement?.Resources is {Live:0,AllocationBytes:0} r&&r.Created==r.Destroyed
                &&candidate.ConsumerRetirement is {Live:0,AllocationBytes:0,DeviceDestroyed:true} c&&c.Created==c.Destroyed&&c.NtHandlesOpened==c.NtHandlesClosed,
                "Close drains submitted frames, releases imported handles and retires producer and consumer resources.");
            File.WriteAllText(Path.Combine(output,"local-gpu2-rgba.sha256"),Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image)));
        }
        finally{candidate.Dispose();}
    }
    internal static void Gpu2ViewLayer(RenderThreadHost host,RenderThreadRenderer renderer,Func<int,RenderFramePacket> packet,int count,string output,Action rejectCandidate)
    {
        void Check(string id,bool ok,string detail)=>Program.TemporalGuardCheck(id,ok,detail);
        string consumerOutput=Path.Combine(output,"consumer");Directory.CreateDirectory(consumerOutput);
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath),"dotnet",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,typeof(GpuSharingProbe).Assembly.GetName().Name+".dll"));
        foreach(string arg in new[]{"gpu-share-probe","--consumer","--output",consumerOutput})start.ArgumentList.Add(arg);
        using var child=Process.Start(start)??throw new IOException("VIEW_LAYER_START_CHILD");var stderr=child.StandardError.ReadToEndAsync();bool closed=false;var hashes=new List<string>();
        try
        {
            var connection=renderer.ConfigureGpuSharingAsync(child.Id).GetAwaiter().GetResult();Write(child.StandardInput,new("connect",Connection:connection));
            var adoption=Read(child.StandardOutput);Check("view-layer-adoption",adoption.Kind=="handles-adopted","Consumer adopted handles.");
            renderer.ConnectionImportedAsync(connection.Id).GetAwaiter().GetResult();Check("view-layer-import",Read(child.StandardOutput).Kind=="ready","Consumer imported images.");
            void Present(Task<RenderFrameCompletion> ticket)
            {
                var completed=ticket.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();Write(child.StandardInput,new("frame",Frame:completed.Frame,CaptureDiagnostic:true));
                var presented=Read(child.StandardOutput);Check("view-layer-present-"+completed.Frame.Sequence,presented.Kind=="presented"&&presented.Release?.Sequence==completed.Frame.Sequence&&presented.DiagnosticSha256?.Length==64,"Completed frame is captured and released.");
                hashes.Add(presented.DiagnosticSha256!);renderer.AcknowledgeSharedGpuReleaseAsync(presented.Release!).GetAwaiter().GetResult();
            }
            void Pair(int first)
            {
                Check("view-layer-submit-"+first,renderer.TrySubmit(packet(first),out var a),"First packet accepted.");
                if(count==2){Check("view-layer-submit-"+(first+1),renderer.TrySubmit(packet(first+1),out var b),"Second packet accepted before waiting.");Present(a!);Present(b!);}
                else{Present(a!);Check("view-layer-submit-"+(first+1),renderer.TrySubmit(packet(first+1),out var b),"Second packet accepted.");Present(b!);}
            }
            Pair(1);var before=renderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            Check("view-layer-warm",before.Length==2&&before.All(h=>h.Valid&&h.Frames==2),"Both View and Shared histories advanced.");
            if(count==2)
            {
                var native=renderer.InspectGpuInFlightAsync().GetAwaiter().GetResult();
                Check("view-layer-two-surfaces-serial-native",native.PeakPending==1&&native.SubmissionsBeforeFirstCompletion==1,"View History keeps the two-surface contract and waits for the preceding guard before another native write.");
            }
            rejectCandidate();var retained=renderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            Check("view-layer-candidate-retains-history",before.SequenceEqual(retained),"Rejected candidate leaves accepted History receipts and physical references unchanged.");
            renderer.ResetViewHistoryAsync("fixture-camera-cut").GetAwaiter().GetResult();var reset=renderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            var viewBefore=before.Single(x=>x.Id.Contains("viewCache"));var viewReset=reset.Single(x=>x.Id==viewBefore.Id);
            var sharedBefore=before.Single(x=>x.Id.Contains("sharedCache"));var sharedReset=reset.Single(x=>x.Id==sharedBefore.Id);
            Check("view-layer-reset-scope",!viewReset.Valid&&viewReset.Frames==0&&viewReset.Generation==viewBefore.Generation+1&&sharedReset.Valid&&sharedReset.Frames==sharedBefore.Frames&&sharedReset.Generation==sharedBefore.Generation,"Only View receipt is reset; Shared receipt stays warm.");
            Pair(3);
            Check("view-layer-submit-before-reset",renderer.TrySubmit(packet(5),out var pending),"Frame accepted before View reset control.");
            var pendingReset=renderer.ResetViewHistoryAsync("fixture-pending-camera-cut");Present(pending!);pendingReset.GetAwaiter().GetResult();
            var afterPendingReset=renderer.InspectColorHistoryAsync().GetAwaiter().GetResult();
            Check("view-layer-reset-after-pending",afterPendingReset.Single(h=>h.Id==viewBefore.Id) is{Valid:false,Frames:0,ResetReason:"fixture-pending-camera-cut"}
                &&afterPendingReset.Single(h=>h.Id==sharedBefore.Id).Frames==sharedBefore.Frames+3,"Reset control follows the accepted frame and retains Shared state.");
            Check("view-layer-submit-after-reset",renderer.TrySubmit(packet(6),out var afterReset),"Frame accepted after pending reset.");Present(afterReset!);
            Check("view-layer-close-submit",renderer.TrySubmit(packet(7),out var closingTicket),"Last frame accepted before Close.");
            Check("view-layer-close-request-pending",!closingTicket!.IsCompleted,"Close begins while the accepted frame ticket is not yet complete.");
            // App-level Close must first drain the accepted frame, Present it, and
            // acknowledge its exact Release. Only then can it retire the shared
            // consumer connection and close the producer without inventing an Ack.
            var close=Task.Run(()=>
            {
                Present(closingTicket!);
                Write(child.StandardInput,new("close"));var result=Read(child.StandardOutput);closed=true;
                Check("view-layer-consumer-reclaimed",result.Kind=="closed"&&result.Resources is{Live:0,AllocationBytes:0}&&result.Resources.Created==result.Resources.Destroyed&&result.Resources.NtHandlesOpened==result.Resources.NtHandlesClosed,"Consumer drained and reclaimed.");
                var retirement=renderer.DisposeAsync(connection.Id).GetAwaiter().GetResult();
                Check("view-layer-producer-reclaimed",retirement.Resources is{Live:0,AllocationBytes:0}&&retirement.Resources.Created==retirement.Resources.Destroyed&&retirement.Temporal?.Pending==0,"Producer drained and reclaimed.");
            });
            close.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            File.WriteAllLines(Path.Combine(output,"hashes.txt"),hashes);if(!child.WaitForExit(10000)||child.ExitCode!=0)throw new IOException("VIEW_LAYER_CHILD_EXIT");
        }
        catch(Exception error){File.WriteAllText(Path.Combine(output,"fixture-error.txt"),error.ToString());throw;}
        finally
        {
            if(!child.HasExited&&!closed){try{Write(child.StandardInput,new("close"));_=Read(child.StandardOutput);}catch{}}
            if(!child.HasExited&&!child.WaitForExit(5000)){child.Kill(entireProcessTree:true);child.WaitForExit();}
            File.WriteAllText(Path.Combine(output,"consumer-stderr.txt"),stderr.GetAwaiter().GetResult());
        }
    }
}
