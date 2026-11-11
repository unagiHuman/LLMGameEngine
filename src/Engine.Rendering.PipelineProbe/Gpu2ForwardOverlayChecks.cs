using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int Gpu2ForwardOverlayRun(string[] args)
    {
        if(args.Length is < 2 or > 3||args.Length==3&&args[2]!="fxaa"||Directory.Exists(args[1]))return 2;
        Directory.CreateDirectory(args[1]);
        try
        {
            string shaders=args[0];string S(string name)=>Path.Combine(shaders,name);
            var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"))
            { MaterialPackage=MaterialShaderPackage.Load(S("material-default/package.json")),OverlayShaders=new(S("ui-overlay.vert.spv"),S("ui-overlay.frag.spv")) };
            if(args.Length==3)paths=paths with{DefaultFxaaCompute=S("forward-fxaa.comp.spv")};
            var input=Input(Hash("forward-overlay-fixture"u8));
            var red=new Texture2DAsset(1,1,[255,32,16,192],TextureColorSpace.Srgb);
            var green=new Texture2DAsset(1,1,[16,255,32,160],TextureColorSpace.Srgb);
            var first=new UiCanvas(1920,1080).AddImage(red,new(20,30,100,90)).AddImage(green,new(55,60,100,90)).Build();
            var second=new UiCanvas(1920,1080).AddImage(green,new(30,25,115,95)).Build();
            GpuSharingProbe.Gpu2ForwardOverlayFixture(paths,[input with{Overlay=first},input with{Overlay=second},input with{Overlay=null}],args[1]);
            return 0;
        }
        catch(Exception error){File.WriteAllText(Path.Combine(args[1],"error.txt"),error.ToString());Console.Error.WriteLine(error);return 1;}
    }
}

internal static partial class GpuSharingProbe
{
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="presenter")]
    private static extern ref SharedGpuPresenter WindowConsumer(RenderThreadWindowPresenter owner);
    internal static void Gpu2ForwardOverlayFixture(ForwardShaderPaths paths,ForwardFrameInput[] inputs,string output)
    {
        bool unavailable=false,invalidMode=false;
        try{_=SharedGpuPresenter.SelectPresentMode(RenderPresentMode.Mailbox,[PresentModeKHR.FifoKhr],"device","driver");}
        catch(RenderContractException error)when(error.Code=="GPU_PRESENT_MODE_UNSUPPORTED"&&error.Message.Contains("Mailbox")&&error.Message.Contains("device")){unavailable=true;}
        try{_=SharedGpuPresenter.SelectPresentMode((RenderPresentMode)99,[PresentModeKHR.FifoKhr],"device","driver");}
        catch(RenderContractException error)when(error.Code=="GPU_PRESENT_MODE_INVALID"){invalidMode=true;}
        if(!unavailable||!invalidMode)throw new Exception("FORWARD_MODE_DIAGNOSTIC");
        using var window=new GpuShareWindow(1920,1080);
        var expected=new List<byte[]>();
        using(var baseline=ForwardRenderer.CreateDefault(paths,gpuPresentation:true))
        using(var presenter=baseline.CreateWindowPresenter(window.Child))
        {
            foreach(var input in inputs){presenter.Present(input,true);expected.Add(presenter.CaptureDiagnosticRgba());}
        }
        var candidate=RenderThreadWindowPresenter.CreateDefault(window.Child,paths,new(2,Path.Combine(output,"timing")));
        try
        {
            for(int index=0;index<inputs.Length;index++)
            {
                if(!candidate.TrySubmit(inputs[index]))throw new Exception("FORWARD_SUBMIT_FAILED");
                if(!candidate.TryPresentNext(true,out _,true))throw new Exception("FORWARD_PRESENT_FAILED");
                var actual=candidate.CaptureDiagnosticRgba();
                if(!expected[index].AsSpan().SequenceEqual(actual))throw new Exception("FORWARD_IMAGE_MISMATCH_"+index);
            }
            if(!candidate.TrySubmit(inputs[0])||!candidate.TrySubmit(inputs[1]))throw new Exception("FORWARD_TWO_SUBMISSIONS");
            if(!candidate.TryPresentNext(true,out _)||!candidate.TryPresentNext(true,out _,true))throw new Exception("FORWARD_TWO_PRESENTS");
            if(!expected[1].AsSpan().SequenceEqual(candidate.CaptureDiagnosticRgba()))throw new Exception("FORWARD_QUEUED_TEXTURE_MISMATCH");
            var mutableInstances=inputs[1].Scene.Instances.ToArray();
            var snapshot=inputs[1] with{Scene=inputs[1].Scene with{Instances=mutableInstances}};
            if(!candidate.TrySubmit(inputs[0])||!candidate.TrySubmit(snapshot)||candidate.TrySubmit(inputs[0]))throw new Exception("FORWARD_CAPACITY");
            mutableInstances[0]=mutableInstances[0] with{World=Matrix4x4.CreateTranslation(1000,1000,1000)};
            candidate.WaitForFrameSlot();
            if(candidate.Pending!=1)throw new Exception("FORWARD_WAIT_SLOT");
            if(!candidate.TryPresentNext(true,out _,true)||!expected[1].AsSpan().SequenceEqual(candidate.CaptureDiagnosticRgba()))throw new Exception("FORWARD_WAIT_SLOT_SNAPSHOT");
            if(!candidate.TrySubmit(inputs[0])||!candidate.TrySubmit(inputs[0]))throw new Exception("FORWARD_WAIT_SLOT_REFILL_SETUP");
            candidate.WaitForFrameSlot();
            if(candidate.Pending!=1||!candidate.TrySubmit(inputs[1])||candidate.Pending!=2)throw new Exception("FORWARD_WAIT_SLOT_REFILL");
            if(!candidate.TryPresentNext(true,out _))throw new Exception("FORWARD_WAIT_SLOT_FIRST");
            if(!candidate.TryPresentNext(true,out _,true)||!expected[1].AsSpan().SequenceEqual(candidate.CaptureDiagnosticRgba()))throw new Exception("FORWARD_WAIT_SLOT_ORDER");
            candidate.WaitForFrameSlot();if(candidate.Pending!=0)throw new Exception("FORWARD_WAIT_SLOT_EMPTY");
            if(!candidate.TrySubmit(inputs[0])||!candidate.TrySubmit(inputs[0]))throw new Exception("FORWARD_RESIZE_PENDING");
            candidate.Resize(1280,720);
            if(candidate.Pending!=0)throw new Exception("FORWARD_RESIZE_DRAIN");
            var localConsumer=WindowConsumer(candidate);
            if(localConsumer.Observation().PresentWaitStatus=="available")
            {
                // Inject an OUT_OF_DATE wait result, but recreate and present on the real device.
                if(!candidate.TrySubmit(inputs[0])||!candidate.TryPresentNext(true,out _))throw new Exception("FORWARD_PRESENT_WAIT_SETUP");
                localConsumer.HandlePresentWaitResult(Result.ErrorOutOfDateKhr);
                if(!candidate.TrySubmit(inputs[1])||!candidate.TryPresentNext(true,out _,true)||!expected[1].AsSpan().SequenceEqual(candidate.CaptureDiagnosticRgba()))throw new Exception("FORWARD_PRESENT_WAIT_OUT_OF_DATE_RECOVERY");
                File.WriteAllText(Path.Combine(output,"present-wait-out-of-date.txt"),"synthetic OUT_OF_DATE; real swapchain recreation and matching next image: passed\n");
            }
            else File.WriteAllText(Path.Combine(output,"present-wait-out-of-date.txt"),"skipped: present wait unavailable on this device\n");
            var inflight=candidate.InspectGpuInFlight();
            if(inflight.Capacity!=2||inflight.SubmittedFrames<5||inflight.CompletedFrames<5)throw new Exception("FORWARD_GPU2_OBSERVATION");
            File.WriteAllText(Path.Combine(output,"gpu2-observation.txt"),inflight.ToString());
            bool rejected=false;
            try{using var invalid=RenderThreadWindowPresenter.CreateDefault(window.Child,paths,new(3));}
            catch(RenderContractException e)when(e.Code=="GPU_FRAMES_CAPACITY"){rejected=true;}
            if(!rejected||!candidate.TrySubmit(inputs[0])||!candidate.TryPresentNext(true,out _))throw new Exception("FORWARD_CANDIDATE_RETENTION");
            bool nativeRejected=false;
            try{using var invalid=RenderThreadWindowPresenter.CreateDefault(window.Child,paths with{OverlayShaders=new("missing-overlay-vertex.spv","missing-overlay-fragment.spv")},new());}
            catch(Exception error)when(error.Data["RendererCandidateTeardown"] is ForwardNativeResources resources && resources.Created>0 && resources.Live==0 && resources.AllocationBytes==0 && resources.Created==resources.Destroyed){nativeRejected=true;}
            if(!nativeRejected||!candidate.TrySubmit(inputs[0])||!candidate.TryPresentNext(true,out _))throw new Exception("FORWARD_NATIVE_CANDIDATE_RETENTION");
            if(!candidate.TrySubmit(inputs[0])||!candidate.TrySubmit(inputs[0])||candidate.Pending!=2)throw new Exception("FORWARD_CLOSE_PENDING_REQUIRED");
        }
        finally{candidate.Dispose();}
        if(candidate.Retirement?.Resources is not {Live:0,AllocationBytes:0} producer || producer.Created!=producer.Destroyed
            || candidate.ConsumerRetirement is not {Live:0,AllocationBytes:0} consumer || consumer.Created!=consumer.Destroyed
            || consumer.NtHandlesOpened!=consumer.NtHandlesClosed)throw new Exception("FORWARD_RESOURCES_RETAINED");
        File.WriteAllText(Path.Combine(output,"retirement.txt"),$"producer={producer.Created}/{producer.Destroyed}; consumer={consumer.Created}/{consumer.Destroyed}; nt={consumer.NtHandlesOpened}/{consumer.NtHandlesClosed}\n");
        var noOverlayPaths=paths with{OverlayShaders=null};bool synchronousRejected=false,threadedRejected=false;
        using(var renderer=ForwardRenderer.CreateDefault(noOverlayPaths,gpuPresentation:true))
        using(var presenter=renderer.CreateWindowPresenter(window.Child))
        {
            try{presenter.Present(inputs[0]);}catch(RenderContractException error)when(error.Code=="UI_OVERLAY_SHADERS_REQUIRED"){synchronousRejected=true;}
        }
        var missingShaders=RenderThreadWindowPresenter.CreateDefault(window.Child,noOverlayPaths,new());
        try
        {
            if(!missingShaders.TrySubmit(inputs[0]))throw new Exception("FORWARD_MISSING_SHADER_NOT_ACCEPTED");
            try{missingShaders.TryPresentNext(true,out _);}catch(RenderContractException error)when(error.Code=="UI_OVERLAY_SHADERS_REQUIRED"){threadedRejected=true;}
            if(!threadedRejected||!missingShaders.TrySubmit(inputs[2])||!missingShaders.TryPresentNext(true,out _))throw new Exception("FORWARD_SHADER_REJECTION_RECOVERY");
        }
        finally{missingShaders.Dispose();}
        if(!synchronousRejected||!threadedRejected||missingShaders.Retirement?.Resources is not {Live:0,AllocationBytes:0}
            ||missingShaders.ConsumerRetirement is not {Live:0,AllocationBytes:0} missingConsumer
            ||missingConsumer.NtHandlesOpened!=missingConsumer.NtHandlesClosed)throw new Exception("FORWARD_SHADER_DIAGNOSTIC");
        var modes=new List<string>();
        foreach(var mode in new[]{RenderPresentMode.Fifo,RenderPresentMode.Mailbox,RenderPresentMode.Immediate})
        {
            try
            {
                using var renderer=ForwardRenderer.CreateDefault(paths,gpuPresentation:true);
                using var presenter=renderer.CreateWindowPresenter(window.Child,mode);
                var observation=presenter.Present(inputs[0],true);
                if(observation.PresentMode!=mode.ToString().ToUpperInvariant()||!presenter.CaptureDiagnosticRgba().AsSpan().SequenceEqual(expected[0]))throw new Exception("FORWARD_PRESENT_MODE_"+mode);
                presenter.Resize(1280,720);
                if(presenter.Present(inputs[0]).PresentMode!=mode.ToString().ToUpperInvariant())throw new Exception("FORWARD_RESIZED_PRESENT_MODE_"+mode);
                modes.Add(mode+": supported and matched");
            }
            catch(RenderContractException error)when(error.Code=="GPU_PRESENT_MODE_UNSUPPORTED"){modes.Add(mode+": explicitly unsupported: "+error.Message);}
        }
        File.WriteAllText(Path.Combine(output,"checks.txt"),"GPU1/GPU2 image equality: 3/3, including queued changed textures\ncapacity, resize drain, native candidate rejection and recovery, retirement: passed\nmissing overlay shaders: same GPU1/GPU2 diagnostic, followed by GPU2 recovery\nunsupported and invalid modes: passed with synthetic available modes\npresent mode retained on swapchain recreation\n"+string.Join("\n",modes)+"\n");
    }
}
