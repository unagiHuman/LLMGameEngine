using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Attaches one caller-owned Win32 window to this owner-thread renderer. Dispose the presenter before the renderer/window.
    /// Uses dedicated same-process external images; the existing cross-process API still rejects self PIDs.</summary>
    public ForwardWindowPresenter CreateWindowPresenter(nint window)
        => CreateWindowPresenter(window, RenderPresentMode.Fifo);
    /// <summary>Attaches a window with an explicit surface presentation mode.</summary>
    public ForwardWindowPresenter CreateWindowPresenter(nint window, RenderPresentMode presentMode)
        => CreateWindowPresenter(window, presentMode, false);
    /// <summary>Optionally declare compatible present modes for live selection without swapchain replacement.</summary>
    public ForwardWindowPresenter CreateWindowPresenter(nint window, RenderPresentMode presentMode, bool enableDynamicPresentModes)
        => CreateWindowPresenter(window, presentMode, enableDynamicPresentModes, false);
    /// <summary>Optionally collect initialization timings while enabling live mode selection.</summary>
    public ForwardWindowPresenter CreateWindowPresenter(nint window, RenderPresentMode presentMode, bool enableDynamicPresentModes, bool profileInitialization)
    {
        Own(); if (!_gpuPresentation) throw new RenderContractException("GPU_PRESENT_RENDERER_REQUIRED");
        if (window == 0 || LocalWindowNative.IsWindow(window) == 0) throw new ArgumentException("WINDOW_HANDLE", nameof(window));
        uint thread = LocalWindowNative.WindowThread(window, out uint process);
        if (process != (uint)Environment.ProcessId || thread != LocalWindowNative.CurrentThread()) throw new RenderContractException("WINDOW_OWNER_THREAD");
        var connection = ConfigureLocalGpuSharing();
        // This private path produces all metadata and transfers the complete nine-handle set to the
        // importing constructor. Its failure cleanup closes pending/imported handles, so the producer
        // must not revoke those same NT handle values a second time.
        ConnectionImported(connection.Id);
        try { return new(this, new SharedGpuPresenter(window, connection, true, presentMode, false, enableDynamicPresentModes, profileInitialization)); }
        catch { DisconnectGpuSharing(); throw; }
    }
}

internal static partial class LocalWindowNative
{
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint="IsWindow")] internal static partial int IsWindow(nint window);
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint="GetWindowThreadProcessId")] internal static partial uint WindowThread(nint window, out uint process);
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", EntryPoint="GetCurrentThreadId")] internal static partial uint CurrentThread();
}

/// <summary>Synchronous local-window presentation. Ordinary frames never read an image into CPU memory.</summary>
public sealed class ForwardWindowPresenter : IDisposable
{
    private ForwardRenderer renderer;
    private readonly SharedGpuPresenter presenter;
    private long sequence;
    private bool disposed, pendingPresent;
    private readonly bool distributionAuditRegistered;
    internal ForwardWindowPresenter(ForwardRenderer renderer, SharedGpuPresenter presenter)
    { this.renderer = renderer; this.presenter = presenter; distributionAuditRegistered=DistributionResourceAudit.Enabled; if(distributionAuditRegistered) DistributionResourceAudit.PresenterStarted(); }
    /// <summary>Submit a validated authoring frame and return before the GPU finishes it, so the caller can prepare the
    /// next frame meanwhile. EndPresent waits for it, shows it and acknowledges its release; the next BeginPresent,
    /// Present, Resize or capture does that first. Any renderer call made in between first completes the frame, so it
    /// sees the same state as after Present. Renderers whose frame cannot be split draw synchronously here.</summary>
    public void BeginPresent(RenderSceneFrame frame, string sceneId)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var prepared = pendingPresent && presenter.IsImmediate
            ? renderer.PrepareNextSharedViewFrame(frame, sceneId)
            : null;
        // Copy retirement is independent of the producer's native preparation budget.
        // A prepared CPU frame with an explicit budget still submits through the GPU1 split path.
        if (prepared is not null && prepared.Snapshot.Input.Overlay is not { Quads.Count: > 0 })
        {
            pendingPresent = false;
            var previous = renderer.EndDrawSharedGpuFrame();
            presenter.PresentBeforeNextLocalFrame(previous, release =>
            {
                renderer.AcknowledgeSharedGpuRelease(release);
                renderer.BeginDrawSharedGpuFrame(frame, sceneId, ++sequence, prepared, skip: null);
                pendingPresent = true;
            });
            return;
        }
        CompletePresent(captureDiagnostic: false, nextFrame: true);
        renderer.BeginDrawSharedGpuFrame(frame, sceneId, ++sequence, prepared,
            presenter.IsImmediate ? null : "present-mode"); pendingPresent = true;
    }
    /// <summary>Wait for the frame submitted by BeginPresent and show it. Returns null when no frame is pending.</summary>
    public SharedGpuPresentObservation? EndPresent(bool captureDiagnostic = false)
        => CompletePresent(captureDiagnostic, nextFrame: false);

    private SharedGpuPresentObservation? CompletePresent(bool captureDiagnostic, bool nextFrame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!pendingPresent) return null;
        pendingPresent = false;
        var publication = renderer.EndDrawSharedGpuFrame();
        var release = nextFrame ? presenter.PresentBeforeNextLocalFrame(publication)
            : presenter.Present(publication, captureDiagnostic);
        renderer.AcknowledgeSharedGpuRelease(release);
        return nextFrame ? null : presenter.Observation();
    }
    public bool PresentPending => pendingPresent;
    public SharedGpuPresentObservation Present(RenderSceneFrame frame, string sceneId, bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); EndPresent();
        var publication = renderer.DrawSharedGpuFrame(frame, sceneId, ++sequence);
        var release = presenter.Present(publication, captureDiagnostic);
        renderer.AcknowledgeSharedGpuRelease(release); return presenter.Observation();
    }
    /// <summary>Present a validated authoring frame on a renderer without a target declaration. Its completed
    /// mesh and vertex validation is reused through the renderer's private copy.</summary>
    public SharedGpuPresentObservation Present(RenderSceneFrame frame, bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); EndPresent();
        var publication = renderer.DrawSharedGpuFrame(frame, ++sequence);
        var release = presenter.Present(publication, captureDiagnostic);
        renderer.AcknowledgeSharedGpuRelease(release); return presenter.Observation();
    }
    public SharedGpuPresentObservation Present(ForwardFrameInput frame, bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); EndPresent();
        var publication = renderer.DrawSharedGpuFrame(frame, ++sequence);
        var release = presenter.Present(publication, captureDiagnostic);
        renderer.AcknowledgeSharedGpuRelease(release); return presenter.Observation();
    }
    /// <summary>Present one ordinary frame and return CPU intervals and GPU pass timestamps. The measurements
    /// use the existing draw and presentation fences and do not capture image data.</summary>
    public WindowFrameTimings PresentWithTimings(ForwardFrameInput frame)
        => PresentMeasured(frame, null, null);

    /// <summary>Measure an ordinary presentation using the validated author's scene snapshot.</summary>
    public WindowFrameTimings PresentWithTimings(RenderSceneFrame frame, string sceneId)
        => PresentMeasured(null, frame, sceneId);

    private WindowFrameTimings PresentMeasured(ForwardFrameInput? input, RenderSceneFrame? scene, string? sceneId)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        EndPresent();
        var draw = renderer.MeasureWindowDraw(input, scene, sceneId, ++sequence);
        long start = Stopwatch.GetTimestamp();
        var release = presenter.Present(draw.Frame);
        double present = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        renderer.AcknowledgeSharedGpuRelease(release);
        return new(draw.PreparationMs, draw.FenceMs, present, draw.Passes);
    }
    public void Resize(uint width, uint height)
    { ObjectDisposedException.ThrowIf(disposed, this); if (width == 0 || height == 0) throw new ArgumentException("WINDOW_EXTENT"); EndPresent(); presenter.Resize(width, height); }
    /// <summary>Reject unsupported modes before changing the active mode.</summary>
    public void SetPresentMode(RenderPresentMode mode)
    { ObjectDisposedException.ThrowIf(disposed, this); EndPresent(); presenter.SetPresentMode(mode); }
    /// <summary>Try a same-process renderer with an explicitly supported presentation extent.
    /// The previous renderer remains caller-owned and is returned only after a successful trial and adoption.</summary>
    public ForwardRenderer ReplaceRenderer(ForwardRenderer candidate, ForwardFrameInput frame)
        => ReplaceRenderer(candidate, frame, null);

    /// <summary>Validate the candidate's first rendered frame before publishing or committing its connection.</summary>
    public ForwardRenderer ReplaceRenderer(ForwardRenderer candidate, ForwardFrameInput frame, Action<ForwardRenderer>? validateCandidate)
    {
        ObjectDisposedException.ThrowIf(disposed, this);ArgumentNullException.ThrowIfNull(candidate);ArgumentNullException.ThrowIfNull(frame);
        if(ReferenceEquals(renderer,candidate))throw new RenderContractException("GPU_SHARED_RECONNECT_SAME_RENDERER");
        EndPresent();
        presenter.AssertCanPrepareLocal();
        var connection=candidate.ConfigureLocalGpuSharing();candidate.ConnectionImported(connection.Id);bool prepared=false,committed=false;
        try
        {
            presenter.PrepareLocalConnection(connection);prepared=true;
            var publication=candidate.DrawSharedGpuFrame(frame,1);
            validateCandidate?.Invoke(candidate);
            var release=presenter.PresentPreparedLocal(publication);candidate.AcknowledgeSharedGpuRelease(release);
            presenter.CommitPreparedConnection();committed=true;
            var previous=renderer;renderer=candidate;sequence=1;return previous;
        }
        catch{if(prepared&&!committed)presenter.CancelPreparedConnection();throw;}
    }
    public SharedGpuResources Resources() => presenter.Resources();
    public SharedGpuPresentObservation Observation() => presenter.Observation();
    /// <summary>Optional CPU wall-time observations of presenter initialization.</summary>
    public RendererInitializationTiming[] InitializationTimings() => presenter.InitializationTimings();
    public SharedGpuDiagnosticObservation DiagnosticObservation() => presenter.DiagnosticObservation();
    public byte[] CaptureDiagnosticRgba()
    { ObjectDisposedException.ThrowIf(disposed, this); EndPresent(); return presenter.CaptureDiagnosticRgba(); }
    public void Dispose()
    {
        if (disposed) return;
        try { EndPresent(); }
        finally { presenter.Dispose(); renderer.DisconnectGpuSharing(); disposed = true; }
        if(distributionAuditRegistered){var audit=presenter.Resources();DistributionResourceAudit.PresenterFinished(audit.Live,audit.AllocationBytes,audit.NtHandlesOpened,audit.NtHandlesClosed,audit.DeviceDestroyed,audit.IdleResult);}
    }
}

/// <summary>CPU wall times and available GPU pass timestamps from a measured local-window frame.</summary>
public sealed record WindowFrameTimings(double ProducerPreparationMs, double ProducerFenceMs,
    double PresentMs, ForwardPassTiming[] Passes);
