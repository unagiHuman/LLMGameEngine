using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit local-window frame capacity. The existing synchronous presenter remains the default.</summary>
public sealed record RenderWindowPresentationOptions(int GpuFramesInFlight = 2,string? GpuFrameTimingDirectory = null)
{
    /// <summary>Optional renderer-owned driver cache directory; null preserves the uncached default.</summary>
    public string? PipelineCacheDirectory { get; init; }
    /// <summary>Optional producer timestamp collector for a statistics run.</summary>
    public GpuFrameStatistics? GpuStatistics { get; init; }
    /// <summary>Surface presentation mode; FIFO remains the default.</summary>
    public RenderPresentMode PresentMode { get; init; } = RenderPresentMode.Fifo;
    /// <summary>Optional fixed image-overlay shaders, separate from the owned pipeline package.</summary>
    public UiOverlayShaderPaths? OverlayShaders { get; init; }
    /// <summary>Default Forward output width in pixels.</summary>
    public int Width { get; init; } = 1920;
    /// <summary>Default Forward output height in pixels.</summary>
    public int Height { get; init; } = 1080;
    /// <summary>Optional backend that records into every frame after the Forward graph (for example the WebGL2 backend).
    /// Null, the default, leaves the device and each frame unchanged.</summary>
    public ForwardFrameRecorder? FrameRecorder { get; init; }
}

public sealed partial class DevelopmentPipelinePackage
{
    /// <summary>Create an opt-in, bounded local-window presenter. Call and dispose it on the window's thread.
    /// The package is never modified; failed creation does not replace an existing renderer.</summary>
    public RenderThreadWindowPresenter CreateThreadedWindowPresenter(nint window, RenderWindowPresentationOptions options)
        => CreateThreadedWindowPresenter(window, options, null);
    // Test observer receives candidate retirement evidence without changing ownership or public behavior.
    internal RenderThreadWindowPresenter CreateThreadedWindowPresenter(nint window, RenderWindowPresentationOptions options,
        Action<RenderThreadHostObservation>? observeFailedCandidate)
    {
        ArgumentNullException.ThrowIfNull(options);
        if(options.GpuFramesInFlight != 2)throw new RenderContractException("GPU_FRAMES_CAPACITY");
        if(window == 0 || LocalWindowNative.IsWindow(window) == 0)throw new ArgumentException("WINDOW_HANDLE",nameof(window));
        uint thread=LocalWindowNative.WindowThread(window,out uint process);
        if(process!=(uint)Environment.ProcessId || thread!=LocalWindowNative.CurrentThread())throw new RenderContractException("WINDOW_OWNER_THREAD");
        var host=new RenderThreadHost(frameCapacity:2);RenderThreadRenderer? renderer=null;SharedGpuConnection? connection=null;
        try
        {
            renderer=host.CreateRendererWithTimingAsync(this,true,options.PipelineCacheDirectory,2,options.GpuFrameTimingDirectory,options.OverlayShaders,options.GpuStatistics).GetAwaiter().GetResult();
            connection=renderer.ConfigureLocalGpuSharingAsync().GetAwaiter().GetResult();
            // As with the synchronous presenter, the importing constructor owns all duplicated
            // handles, including its failure cleanup. Do not revoke those handles twice.
            renderer.ConnectionImportedAsync(connection.Id).GetAwaiter().GetResult();
            var presenter=new SharedGpuPresenter(window,connection,true,options.PresentMode,true);
            return new(host,renderer,presenter,connection.Id);
        }
        catch
        {
            if(renderer is not null)
            {
                try { renderer.DisposeAsync(connection?.Id).GetAwaiter().GetResult(); } catch { }
            }
            try { observeFailedCandidate?.Invoke(host.Inspect()); } catch { }
            try { host.Dispose(); } catch { }
            throw;
        }
    }
}

/// <summary>Two accepted frames at most, including frames awaiting exact local presentation and release.
/// A false TrySubmit does not accept a packet or consume a sequence. No image is read back normally.</summary>
public sealed class RenderThreadWindowPresenter : IDisposable
{
    /// <summary>Create an explicit two-frame presenter for the default Forward renderer. Call and dispose on the window thread.</summary>
    public static RenderThreadWindowPresenter CreateDefault(nint window,ForwardShaderPaths paths,RenderWindowPresentationOptions options)
    {
        ArgumentNullException.ThrowIfNull(paths);ArgumentNullException.ThrowIfNull(options);
        if(options.GpuFramesInFlight!=2)throw new RenderContractException("GPU_FRAMES_CAPACITY");
        if(window==0||LocalWindowNative.IsWindow(window)==0)throw new ArgumentException("WINDOW_HANDLE",nameof(window));
        uint thread=LocalWindowNative.WindowThread(window,out uint process);
        if(process!=(uint)Environment.ProcessId||thread!=LocalWindowNative.CurrentThread())throw new RenderContractException("WINDOW_OWNER_THREAD");
        var host=new RenderThreadHost(frameCapacity:2);RenderThreadRenderer? renderer=null;SharedGpuConnection? connection=null;
        try
        {
            var descriptor=new RenderThreadRendererDescriptor(paths with{OverlayShaders=options.OverlayShaders??paths.OverlayShaders},null,null,true,false,options.PipelineCacheDirectory,2,options.GpuFrameTimingDirectory)
            {
                WindowExtent = options.Width == 1920 && options.Height == 1080 ? null : (options.Width, options.Height),
                GpuStatistics = options.GpuStatistics,
                FrameRecorder = options.FrameRecorder
            };
            renderer=host.CreateRendererAsync(descriptor).GetAwaiter().GetResult();
            connection=renderer.ConfigureLocalGpuSharingAsync().GetAwaiter().GetResult();
            renderer.ConnectionImportedAsync(connection.Id).GetAwaiter().GetResult();
            var consumer=new SharedGpuPresenter(window,connection,true,options.PresentMode,true);
            return new(host,renderer,consumer,connection.Id);
        }
        catch
        {
            if(renderer is not null){try{renderer.DisposeAsync(connection?.Id).GetAwaiter().GetResult();}catch{}}
            try{host.Dispose();}catch{}
            throw;
        }
    }
    private readonly int owner=Environment.CurrentManagedThreadId;
    private readonly RenderThreadHost host;
    private RenderThreadRenderer renderer;
    private readonly SharedGpuPresenter presenter;
    private Guid connection;
    private readonly Queue<Task<RenderFrameCompletion>> pending=new();
    private long sequence;
    private bool disposed;
    public RenderThreadRendererRetirement? Retirement { get; private set; }
    public SharedGpuResources? ConsumerRetirement { get; private set; }
    internal RenderThreadWindowPresenter(RenderThreadHost host,RenderThreadRenderer renderer,SharedGpuPresenter presenter,Guid connection)
    {this.host=host;this.renderer=renderer;this.presenter=presenter;this.connection=connection;}
    private void Own()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(Environment.CurrentManagedThreadId!=owner)throw new RenderContractException("GPU_SHARED_PRESENT_THREAD");
    }
    public int Pending { get { Own();return pending.Count; } }
    /// <summary>Before sampling input, wait until one of the two frame slots is available.
    /// Presents and acknowledges the oldest accepted frame when its producer Fence has completed;
    /// if both slots are full, waits for that frame. At most one frame is presented per call.
    /// Call on the owning window thread. This does not reserve a slot or change frame snapshots.</summary>
    public void WaitForFrameSlot()
    {
        Own();
        if(pending.Count!=0&&pending.Peek().IsCompletedSuccessfully)presenter.PaceReadyFrame();
        if(pending.Count==2){if(!TryPresentNext(true,out _))throw new RenderContractException("GPU_SHARED_FRAME_SLOT_UNAVAILABLE");}
        else if(pending.Count!=0)TryPresentNext(false,out _);
    }
    public bool TrySubmit(ForwardFrameInput input)
    {
        Own();ArgumentNullException.ThrowIfNull(input);
        if(pending.Count==2)return false;
        var packet=new RenderForwardFramePacket(input,checked(sequence+1));
        if(!renderer.TrySubmit(packet,out var task))return false;
        sequence++;pending.Enqueue(task!);return true;
    }
    public bool TrySubmit(RenderSceneFrame scene,string sceneId)
    {
        Own();ArgumentNullException.ThrowIfNull(scene);
        if(pending.Count==2)return false;
        var packet=new RenderFramePacket(scene,sceneId,checked(sequence+1));
        if(!renderer.TrySubmit(packet,out var task))return false;
        sequence++;pending.Enqueue(task!);return true;
    }
    /// <summary>Present the oldest accepted frame, optionally waiting. Release is acknowledged on the owner before returning.</summary>
    public bool TryPresentNext(bool wait,out SharedGpuPresentObservation? observation,bool captureDiagnostic=false)
    {
        Own();observation=null;if(pending.Count==0)return false;
        var task=pending.Peek();if(!wait&&!task.IsCompleted)return false;
        RenderFrameCompletion completed;
        try{completed=task.GetAwaiter().GetResult();}
        catch{pending.Dequeue();throw;}
        var release=presenter.Present(completed.Frame,captureDiagnostic);
        renderer.AcknowledgeSharedGpuReleaseAsync(release).GetAwaiter().GetResult();
        pending.Dequeue();observation=presenter.Observation();return true;
    }
    public void Drain()
    {
        Own();Exception? failure=null;
        while(pending.Count!=0)
        {
            int before=pending.Count;
            try{TryPresentNext(true,out _);}catch(Exception error){failure??=error;if(pending.Count==before)break;}
        }
        if(failure is not null)throw failure;
    }
    public void Resize(uint width,uint height) { Own();Drain();presenter.Resize(width,height); }

    /// <summary>Retire submitted frames while the native window is minimized or changing size.</summary>
    public void DiscardPendingFrames()
    {
        Own();
        while (pending.TryDequeue(out var task))
        {
            var frame = task.GetAwaiter().GetResult().Frame;
            renderer.AcknowledgeSharedGpuReleaseAsync(presenter.Discard(frame)).GetAwaiter().GetResult();
        }
    }

    /// <summary>Stage the new Forward output on the render thread and accept it after its first Present.</summary>
    public string[] ReplaceWindowResolution(int width, int height, RenderSceneFrame frame, string? sceneId = null)
    {
        Own();
        ArgumentNullException.ThrowIfNull(frame);
        if (!ForwardRenderer.IsWindowResizeExtent(width, height))
            throw new RenderContractException("GPU_PRESENT_WINDOW_EXTENT", $"requested {width}x{height}; minimum 16x16.");
        presenter.ValidatePresentationExtent((uint)width, (uint)height);
        DiscardPendingFrames();
        var previous = renderer;
        var previousConnection = connection;
        var candidate = host.CreateWindowResizeCandidateAsync(previous.Id, width, height).GetAwaiter().GetResult();
        SharedGpuConnection? candidateConnection = null;
        bool prepared = false, beganTrial = false;
        string[] histories;
        try
        {
            candidateConnection = candidate.ConfigureLocalGpuSharingAsync().GetAwaiter().GetResult();
            candidate.ConnectionImportedAsync(candidateConnection.Id).GetAwaiter().GetResult();
            presenter.PrepareLocalConnection(candidateConnection);
            prepared = true;
            beganTrial = true;
            var publication = host.Control(candidate.Id, owner => sceneId is null
                ? owner.DrawSharedGpuFrame(frame, 1) : owner.DrawSharedGpuFrame(frame, sceneId, 1)).GetAwaiter().GetResult();
            histories = host.Control(candidate.Id, owner => owner.ResolutionHistories()).GetAwaiter().GetResult();
            host.PrepareWindowResizeAssetsAsync(previous.Id, candidate.Id).GetAwaiter().GetResult();
            var release = presenter.PresentPreparedLocal(publication, resizeSwapchain: true, resolutionChange: true);
            candidate.AcknowledgeSharedGpuReleaseAsync(release).GetAwaiter().GetResult();
            presenter.CommitPreparedConnection();
        }
        catch
        {
            if (prepared) presenter.CancelPreparedConnection();
            candidate.DisposeAsync(candidateConnection?.Id).GetAwaiter().GetResult();
            if (beganTrial)
                host.Control(previous.Id, owner => { owner.RestoreFixedInputsAfterResizeRejection(); return true; }).GetAwaiter().GetResult();
            throw;
        }
        host.AdoptWindowResizeAssetsAsync(previous.Id, candidate.Id).GetAwaiter().GetResult();
        renderer = candidate;
        connection = candidateConnection.Id;
        sequence = 1;
        previous.DisposeAsync(previousConnection).GetAwaiter().GetResult();
        return histories;
    }

    /// <summary>Recreate the surface after a rejected native resize and retain the accepted output's aspect.</summary>
    public void RestoreWindowSurface(uint width, uint height)
    {
        DiscardPendingFrames();
        presenter.FitOutputToSurface();
        presenter.Resize(width, height);
    }

    /// <summary>Aspect-fit a rendered output when the surface is constrained to a different size.</summary>
    public void PreserveOutputAspect()
    { Own(); presenter.FitOutputToSurface(); }
    public RenderGpuInFlightObservation InspectGpuInFlight()
    {Own();return renderer.InspectGpuInFlightAsync().GetAwaiter().GetResult();}
    public string? InspectGpuFrameTimingFailure()
    {Own();return renderer.InspectGpuFrameTimingFailureAsync().GetAwaiter().GetResult();}
    /// <summary>Reports cache load and rejection diagnostics on the renderer's owning thread.</summary>
    public DriverPipelineCacheObservation InspectDriverPipelineCache()
    {Own();return renderer.DriverPipelineCacheObservationAsync().GetAwaiter().GetResult();}
    public ColorPassInspection[] InspectColorPipeline()
    {Own();Drain();return renderer.InspectColorPipelineAsync().GetAwaiter().GetResult();}
    public ColorHistoryState[] InspectColorHistory()
    {Own();Drain();return renderer.InspectColorHistoryAsync().GetAwaiter().GetResult();}
    /// <summary>Explicit diagnostic readback of the completed History; normal display never calls this.</summary>
    public float[] ReadColorHistory(string id)
    {Own();Drain();return renderer.ReadColorHistoryAsync(id).GetAwaiter().GetResult();}
    public void SetDeferredLighting(RenderGBufferLightingDefinition values)
    {Own();ArgumentNullException.ThrowIfNull(values);Drain();renderer.SetDeferredLightingAsync(values).GetAwaiter().GetResult();}
    public SharedGpuPresentObservation Observation() { Own();return presenter.Observation(); }
    public SharedGpuDiagnosticObservation DiagnosticObservation() { Own();return presenter.DiagnosticObservation(); }
    public byte[] CaptureDiagnosticRgba() { Own();Drain();return presenter.CaptureDiagnosticRgba(); }
    public void Dispose()
    {
        if(disposed)return;Own();Exception? failure=null;
        try{Drain();}catch(Exception error){failure=error;}
        // Do not invent Release for failed frames. RequireRetirement will preserve producer
        // resources if an imported publication lacks the exact consumer acknowledgement.
        bool consumerRetired=false;
        try{presenter.Dispose();ConsumerRetirement=presenter.Resources();consumerRetired=true;}catch(Exception error){failure??=error;}
        try{Retirement=renderer.DisposeAsync(consumerRetired?connection:null).GetAwaiter().GetResult();}catch(Exception error){failure??=error;}
        try{host.Dispose();}catch(Exception error){failure??=error;}
        disposed=true;if(failure is not null)throw failure;
    }
}
