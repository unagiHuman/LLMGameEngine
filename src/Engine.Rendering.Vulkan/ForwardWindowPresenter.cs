using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Bound the number of submitted local Forward frames. Set 1 for synchronous frame ordering.</summary>
public sealed record RenderFramePacing(int MaxFramesInFlight = 2)
{
    internal static RenderFramePacing Default() =>
        Environment.GetEnvironmentVariable("ENGINE_MAX_FRAMES_IN_FLIGHT") == "1" ? new(1) : new();
}

/// <summary>Local producer pacing counters and the reason the last frame used a single submission.</summary>
public sealed record LocalFramePacingObservation(int MaxFramesInFlight, string? FallbackReason,
    long SubmittedFrames, int PeakPendingFrames, long OwnerFenceWaits, long TemporalResetDrains)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double OwnerFenceWaitMilliseconds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LocalFrameFenceWaitObservation[]? OwnerFenceWaitReasons { get; init; }
}

/// <summary>Waits on unsignaled local producer fences. A drain outside a submission has no requesting sequence.</summary>
public sealed record LocalFrameFenceWaitObservation(string Reason, long Count, double Milliseconds,
    long? LastRequestingSequence, long LastWaitedSequence);

public sealed unsafe partial class ForwardRenderer
{
#if SHADER_DEVELOPMENT_WORKER
    internal void RetireDevelopmentFrameSlots()
    {
        Own();
        if (HasLocalSlots) DestroyGpuFrameCommands();
    }
#endif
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
        => CreateWindowPresenter(window, presentMode, RenderFramePacing.Default(), enableDynamicPresentModes, profileInitialization);

    /// <summary>Attaches a window with an explicit limit on local Forward submissions.</summary>
    /// <summary>J7: a window presenter whose output size follows the window (<see cref="WindowOutputSize.FollowClient"/>):
    /// the output becomes the client size times <paramref name="outputScale"/> now, and again whenever
    /// <see cref="ForwardWindowPresenter.Resize"/> reports a new client. <see cref="WindowOutputSize.Fixed"/> is the
    /// default presenter. outputScale is a diagnostic override of the device pixel ratio (1: the client's own pixels).</summary>
    public ForwardWindowPresenter CreateWindowPresenter(nint window, RenderPresentMode presentMode, WindowOutputSize outputSize,
        double outputScale = 1, bool enableDynamicPresentModes = false)
    {
        if (outputSize == WindowOutputSize.Fixed) return CreateWindowPresenter(window, presentMode, enableDynamicPresentModes);
        Own();
        if (outputSize != WindowOutputSize.FollowClient) throw new ArgumentOutOfRangeException(nameof(outputSize));
        if (!double.IsFinite(outputScale) || outputScale <= 0) throw new RenderContractException("GPU_PRESENT_OUTPUT_SCALE", $"outputScale {outputScale}; a finite value above 0.");
        if (OutputResizeUnsupported() is { } reason) throw new RenderContractException("GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED", reason);
        if (window == 0 || LocalWindowNative.IsWindow(window) == 0) throw new ArgumentException("WINDOW_HANDLE", nameof(window));
        var client = LocalWindowNative.ClientSize(window);
        ResizeRecorderOutput(ForwardWindowPresenter.Scaled(client.Width, outputScale), ForwardWindowPresenter.Scaled(client.Height, outputScale));
        var presenter = CreateWindowPresenter(window, presentMode, enableDynamicPresentModes);
        presenter.FollowClient(outputScale);
        return presenter;
    }

    public ForwardWindowPresenter CreateWindowPresenter(nint window, RenderPresentMode presentMode, RenderFramePacing pacing,
        bool enableDynamicPresentModes = false, bool profileInitialization = false)
    {
        Own(); if (!_gpuPresentation) throw new RenderContractException("GPU_PRESENT_RENDERER_REQUIRED");
        ArgumentNullException.ThrowIfNull(pacing);
        if (pacing.MaxFramesInFlight is not (1 or 2)) throw new RenderContractException("GPU_FRAMES_CAPACITY");
        if (window == 0 || LocalWindowNative.IsWindow(window) == 0) throw new ArgumentException("WINDOW_HANDLE", nameof(window));
        uint thread = LocalWindowNative.WindowThread(window, out uint process);
        if (process != (uint)Environment.ProcessId || thread != LocalWindowNative.CurrentThread()) throw new RenderContractException("WINDOW_OWNER_THREAD");
        if (_windowPresentPath == WindowPresentPath.DxgiFlip)
        {
            // J7 F2: a DXGI flip-model swapchain on this adapter; its shared textures become the output slots.
            if (!_gpuSharingSupported) throw new RenderContractException("GPU_PRESENT_DXGI_UNSUPPORTED", "The device lacks VK_KHR_external_memory_win32 / VK_KHR_external_semaphore_win32.");
            if (_deviceLuid == 0) throw new RenderContractException("GPU_PRESENT_DXGI_ADAPTER", "The Vulkan device reports no LUID.");
            var extent = LocalSharingExtent();
            var dxgi = new DxgiFlipSwapchain(window, _deviceLuid, extent.Width, extent.Height, presentMode == RenderPresentMode.Immediate);
            try
            {
                var dxgiConnection = ConfigureLocalGpuSharing(dxgi);
                ConnectionImported(dxgiConnection.Id);
                return new(this, new SharedGpuPresenter(window, dxgiConnection, RendererPresentContext(), dxgi, presentMode, enableDynamicPresentModes, profileInitialization), pacing, window);
            }
            catch { dxgi.Dispose(); if (_sharedConnection is not null) DisconnectGpuSharing(); throw; }
        }
        ChoosePlainSlots(presentMode, enableDynamicPresentModes);
        var connection = ConfigureLocalGpuSharing();
        if (_windowPresentPath == WindowPresentPath.RendererDevice)
        {
            // J7: the renderer's device and queue copy and present; the slots are this device's plain images.
            ConnectionImported(connection.Id);
            try { return new(this, new SharedGpuPresenter(window, connection, RendererPresentContext(), presentMode, enableDynamicPresentModes, profileInitialization), pacing, window); }
            catch { DisconnectGpuSharing(); throw; }
        }
        // This private path produces all metadata and transfers the complete nine-handle set to the
        // importing constructor. Its failure cleanup closes pending/imported handles, so the producer
        // must not revoke those same NT handle values a second time.
        ConnectionImported(connection.Id);
        try { return new(this, new SharedGpuPresenter(window, connection, true, presentMode, false, enableDynamicPresentModes, profileInitialization), pacing, window); }
        catch { DisconnectGpuSharing(); throw; }
    }
}

internal static unsafe partial class LocalWindowNative
{
#if ENGINE_ANDROID
    // The host holds one ANativeWindow reference until detach or disposal.
    // Only the renderer thread touches Vulkan.
    [System.Runtime.InteropServices.LibraryImport("libandroid.so", EntryPoint="ANativeWindow_getWidth")]
    private static partial int AndroidWidth(nint window);
    [System.Runtime.InteropServices.LibraryImport("libandroid.so", EntryPoint="ANativeWindow_getHeight")]
    private static partial int AndroidHeight(nint window);
    internal static (int Width, int Height) ClientSize(nint window) => (AndroidWidth(window), AndroidHeight(window));
    internal static int IsWindow(nint window) => window != 0 ? 1 : 0;
    internal static uint WindowThread(nint window, out uint process)
    {
        process = (uint)Environment.ProcessId;
        return CurrentThread();
    }
    internal static uint CurrentThread() => (uint)Environment.CurrentManagedThreadId;
#else
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint="GetClientRect")] private static partial int GetClientRect(nint window, int* rect);
    // macOS and iOS: the handle is the window's CAMetalLayer, owned by the creating thread; its pixel size is bounds x contentsScale.
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private readonly record struct CGRect(double X, double Y, double Width, double Height);
    [System.Runtime.InteropServices.LibraryImport(ObjC, EntryPoint="sel_registerName", StringMarshalling=System.Runtime.InteropServices.StringMarshalling.Utf8)] private static partial nint Selector(string name);
    [System.Runtime.InteropServices.LibraryImport(ObjC, EntryPoint="objc_msgSend")] private static partial CGRect SendRect(nint target, nint selector);
    [System.Runtime.InteropServices.LibraryImport(ObjC, EntryPoint="objc_msgSend")] private static partial double SendDouble(nint target, nint selector);
    internal static (int Width, int Height) ClientSize(nint window)
    {
        if (AppleHost.IsCurrent)
        {
            var bounds = SendRect(window, Selector("bounds")); double scale = SendDouble(window, Selector("contentsScale"));
            return ((int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale));
        }
        int* r = stackalloc int[4]; if (GetClientRect(window, r) == 0) return (0, 0); return (r[2] - r[0], r[3] - r[1]); }
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint="IsWindow")] private static partial int NativeIsWindow(nint window);
    internal static int IsWindow(nint window) => AppleHost.IsCurrent ? window != 0 ? 1 : 0 : NativeIsWindow(window);
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint="GetWindowThreadProcessId")] private static partial uint NativeWindowThread(nint window, out uint process);
    internal static uint WindowThread(nint window, out uint process)
    {
        if (!AppleHost.IsCurrent) return NativeWindowThread(window, out process);
        process = (uint)Environment.ProcessId; return CurrentThread();
    }
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", EntryPoint="GetCurrentThreadId")] private static partial uint NativeCurrentThread();
    internal static uint CurrentThread() => AppleHost.IsCurrent ? (uint)Environment.CurrentManagedThreadId : NativeCurrentThread();
#endif
}

/// <summary>Local-window presentation. Ordinary frames never read an image into CPU memory.</summary>
public sealed partial class ForwardWindowPresenter : IDisposable
{
    private ForwardRenderer renderer;
    private readonly SharedGpuPresenter presenter;
#if ENGINE_ANDROID
    private nint window => presenter.AndroidWindow;
#else
    private readonly nint window;
#endif
    private readonly RenderFramePacing pacing;
    private readonly Queue<ForwardRenderer.LocalCompletion> localFrames = new(2);
    private readonly ForwardRenderer.LocalCompletion[] receipts = [new(), new()];
    private int nextReceipt;
    private long sequence;
    private bool disposed, pendingPresent;
    private string? localFrameFallback;
    private readonly bool distributionAuditRegistered;
    internal ForwardWindowPresenter(ForwardRenderer renderer, SharedGpuPresenter presenter, RenderFramePacing pacing, nint window)
    {
        this.renderer = renderer; this.presenter = presenter; this.pacing = pacing;
#if !ENGINE_ANDROID
        this.window = window;
#endif
        distributionAuditRegistered=DistributionResourceAudit.Enabled; if(distributionAuditRegistered) DistributionResourceAudit.PresenterStarted();
    }

    /// <summary>Enable collection before submitting the first frame.</summary>
    public void MeasureGpuFrames(GpuFrameStatistics statistics)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(statistics);
        if (sequence != 0) throw new InvalidOperationException("Enable GPU frame statistics before the first frame.");
        renderer.SetProductGpuStatistics(statistics);
    }
    /// <summary>Submit a validated authoring frame and return before the GPU finishes it, so the caller can prepare the
    /// next frame meanwhile. EndPresent waits for it, shows it and acknowledges its release; the next BeginPresent,
    /// Present, Resize or capture does that first. Any renderer call made in between first completes the frame, so it
    /// sees the same state as after Present. Renderers whose frame cannot be split draw synchronously here.</summary>
    public void BeginPresent(RenderSceneFrame frame, string sceneId)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (TryBeginLocalFrame(new(frame, null), sceneId, out var fallback)) return;
        BeginSplitFrame(frame, sceneId, fallback);
    }

    private AuthorShaderComposition.PresentationMaterials[]? materialSlots;
    private int nextMaterialSlot;

    /// <summary>Apply a named multi-view composition and submit it directly. Returns false without
    /// consuming updates for frames that need the skeleton's separate probe or material path.</summary>
    public bool TryBeginAuthorPresent(RenderSceneFrame frame, AuthorShaderComposition composition, long tick,
        RenderFrameAllocationStatistics? statistics)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (frame.PrivateViews is null || !composition.HasNamedMaterialPrograms) return false;
        // At most two accepted frames are outstanding. Rotate only after successful submission.
        materialSlots ??= [new(), new(), new()];
        try
        {
            var bound = materialSlots[nextMaterialSlot].Apply(composition, renderer, tick, frame);
            statistics?.EndApply();
            BeginPresent(bound, AuthorShaderComposition.SceneId);
            nextMaterialSlot = (nextMaterialSlot + 1) % materialSlots.Length;
            return true;
        }
        catch
        {
            materialSlots = null;
            throw;
        }
    }

    // PresentBeforeNextLocalFrame calls back synchronously on this owner. Reuse the delegate.
    private Action<LocalGpuRelease>? startSplit;
    private RenderSceneFrame? splitFrame;
    private string? splitScene, splitSkip;
    private ForwardRenderer.PreparedSharedViewFrame? splitPrepared;

    private void StartSplit(LocalGpuRelease release)
    {
        renderer.AcknowledgeSplitRelease(release);
        renderer.BeginDrawSharedGpuFrame(splitFrame!, splitScene!, ++sequence, splitPrepared, skip: splitSkip);
        pendingPresent = true;
    }

    private void BeginSplitFrame(RenderSceneFrame frame, string sceneId, string? fallback)
    {
        localFrameFallback = pacing.MaxFramesInFlight == 1 ? "frames-in-flight-limit-one" : fallback;
        CompleteLocalFrames(captureDiagnostic: false);
        var prepared = pendingPresent && presenter.IsImmediate
            ? renderer.PrepareNextSharedViewFrame(frame, sceneId)
            : null;
        // Copy retirement is independent of the producer's native preparation budget.
        // A prepared CPU frame with an explicit budget still submits through the GPU1 split path.
        if (prepared is not null && prepared.Snapshot.Input.Overlay is not { Quads.Count: > 0 })
        {
            pendingPresent = false;
            var previous = renderer.EndDrawSharedGpuFrame();
            splitFrame = frame;
            splitScene = sceneId;
            splitPrepared = prepared;
            splitSkip = fallback;
            try { presenter.PresentBeforeNextLocalFrame(previous, startSplit ??= StartSplit); }
            finally
            {
                splitFrame = null;
                splitScene = null;
                splitPrepared = null;
                splitSkip = null;
            }
            return;
        }
        CompletePresent(captureDiagnostic: false, nextFrame: true);
        renderer.BeginDrawSharedGpuFrame(frame, sceneId, ++sequence, prepared,
            fallback ?? (presenter.IsImmediate ? null : "present-mode")); pendingPresent = true;
    }

    /// <summary>Submit an immutable scene on a renderer without a target declaration.</summary>
    public void BeginPresent(RenderSceneFrame frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (TryBeginLocalFrame(new(frame, null), null, out var fallback)) return;
        Present(frame);
        localFrameFallback = pacing.MaxFramesInFlight == 1 ? "frames-in-flight-limit-one" : fallback;
        renderer.RecordLocalFrameFallback(fallback);
    }

    /// <summary>Submit a value input on a renderer without a target declaration and return before the GPU
    /// finishes it. The input is validated and its bytes are copied before this returns, so its arrays may be
    /// edited afterwards. EndPresent shows the outstanding frames. Frames that cannot overlap are drawn and shown
    /// here as Present does; InspectFramePacing().FallbackReason names the cause.</summary>
    public void BeginPresent(ForwardFrameInput frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ObjectDisposedException.ThrowIf(disposed, this);
        if (TryBeginLocalFrame(new(null, frame), null, out var fallback)) return;
        Present(frame);
        localFrameFallback = pacing.MaxFramesInFlight == 1 ? "frames-in-flight-limit-one" : fallback;
        renderer.RecordLocalFrameFallback(fallback);
    }

    private bool TryBeginLocalFrame(ForwardRenderer.LocalFrameSource frame, string? sceneId, out string? fallback)
    {
        fallback = null;
        if (pacing.MaxFramesInFlight == 1) return false;
        long started = renderer.LocalFrameTimingClock();
        fallback = renderer.LocalFrameFallback(frame);
        if (fallback is not null) return false;
        if (renderer.TryCreateLocalFrameSlots())
        {
            if (pendingPresent) CompletePresent(captureDiagnostic: false, nextFrame: true);
            if (presenter.QueuesLocalFrames)
            {
                // Every earlier copy is queued behind its own draw. Only slot reuse waits for the older one.
                if (localFrames.Count == 2) CompleteQueuedFrame("local-slot-reuse", checked(sequence + 1));
                if (!SubmitLocalFrame(frame, sceneId, started)) return BudgetFallback(out fallback);
                presenter.QueueLocalFrame(submittedFrame);
                if (localFrames.Count == 2 && renderer.HasLocalDeformation) CompleteQueuedFrame("skin-frame-present", sequence);
                return true;
            }
            if (localFrames.Count < 2)
            {
                if (!SubmitLocalFrame(frame, sceneId, started)) return BudgetFallback(out fallback);
                // A pose change must wait for all readers of the current vertex buffers.
                // Show the older frame after submitting its successor so that the next
                // pose update encounters at most one outstanding draw.
                if (localFrames.Count == 2 && renderer.HasLocalDeformation)
                {
                    var ready = TakeLocalFrame("skin-frame-present", sequence);
                    renderer.AcknowledgeLocalFrameRelease(presenter.PresentBeforeNextLocalFrame(ready));
                }
                return true;
            }
            var previous = TakeLocalFrame("local-slot-reuse", checked(sequence + 1));
            if (presenter.IsImmediate)
            {
                if (SubmitOverlapping(previous, frame, sceneId, started)) return true;
            }
            else
            {
                renderer.AcknowledgeLocalFrameRelease(presenter.PresentBeforeNextLocalFrame(previous));
                if (SubmitLocalFrame(frame, sceneId, started)) return true;
            }
        }
        return BudgetFallback(out fallback);

        static bool BudgetFallback(out string? reason)
        {
            reason = "frames-in-flight-budget";
            return false;
        }
    }

    // PresentCore calls back synchronously on this owner. Reuse the delegate
    // and drop the borrowed scene even when presentation or submission fails.
    private Action? recordNext;
    private ForwardRenderer.LocalFrameSource nextFrame;
    private string? nextScene;
    private long nextStarted;
    private bool submittedNext;
    private ExceptionDispatchInfo? rejectedNext;

    private void RecordNext()
    {
        try { submittedNext = SubmitLocalFrame(nextFrame, nextScene, nextStarted); }
        catch (Exception error) { rejectedNext = ExceptionDispatchInfo.Capture(error); }
    }

    private bool SubmitOverlapping(LocalGpuFrame previous, ForwardRenderer.LocalFrameSource frame, string? sceneId, long started)
    {
        nextFrame = frame;
        nextScene = sceneId;
        nextStarted = started;
        submittedNext = false;
        try
        {
            var release = presenter.PresentOverlappingLocalFrame(previous, recordNext ??= RecordNext);
            try { renderer.AcknowledgeLocalFrameRelease(release); }
            finally { rejectedNext?.Throw(); }
            return submittedNext;
        }
        finally
        {
            nextFrame = default;
            nextScene = null;
            rejectedNext = null;
        }
    }

    private bool SubmitLocalFrame(ForwardRenderer.LocalFrameSource frame, string? sceneId, long started)
    {
        var completion = receipts[nextReceipt];
        if (!renderer.SubmitLocalFrame(frame, sceneId, checked(sequence + 1), started, completion)) return false;
        nextReceipt ^= 1;
        localFrameFallback = null;
        sequence++;
        localFrames.Enqueue(completion);
        submittedFrame = completion.Submitted;
        return true;
    }

    private LocalGpuFrame submittedFrame;

    private void CompleteQueuedFrame(string reason, long requestingSequence = 0, bool capture = false)
    {
        var frame = TakeLocalFrame(reason, requestingSequence);
        var release = presenter.CompleteQueuedFrame(frame);
        if (capture) presenter.CaptureQueuedFrame(frame);
        renderer.AcknowledgeLocalFrameRelease(release);
    }

    private LocalGpuFrame TakeLocalFrame(string reason, long requestingSequence = 0)
        => renderer.CompleteLocalFrame(localFrames.Dequeue(), reason, requestingSequence);

    private SharedGpuPresentObservation? CompleteLocalFrames(bool captureDiagnostic)
    {
        if (localFrames.Count == 0) return null;
        while (localFrames.Count != 0)
        {
            if (presenter.QueuesLocalFrames)
            {
                CompleteQueuedFrame(captureDiagnostic ? "capture-readback" : "present-drain", capture: captureDiagnostic && localFrames.Count == 1);
                continue;
            }
            var publication = TakeLocalFrame(captureDiagnostic ? "capture-readback" : "present-drain");
            var release = presenter.PresentLocal(publication, captureDiagnostic && localFrames.Count == 0);
            renderer.AcknowledgeLocalFrameRelease(release);
        }
        renderer.PauseLocalFrames();
        return presenter.Observation();
    }
    /// <summary>Wait for the frame submitted by BeginPresent and show it. Returns null when no frame is pending.</summary>
    public SharedGpuPresentObservation? EndPresent(bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return CompleteLocalFrames(captureDiagnostic) ?? CompletePresent(captureDiagnostic, nextFrame: false);
    }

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
    public bool PresentPending => pendingPresent || localFrames.Count != 0;

    /// <summary>Finish the producer's queued frames and the window's submitted copies before pausing.</summary>
    public void DrainForPause()
    {
        EndPresent();
        presenter.DrainPresents();
    }

    /// <summary>Before an app loses the screen: finish the GPU work that was submitted, show nothing more. Unlike
    /// <see cref="DrainForPause"/> it waits for no image of the display, which gives none while the app leaves.</summary>
    public void DiscardForPause()
    {
        DiscardPendingFrames();
        presenter.DrainPresents();
    }

    public SharedGpuPresentObservation Present(RenderSceneFrame frame, string sceneId, bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); EndPresent();
        localFrameFallback = "frames-in-flight-explicit-present";
        var publication = renderer.DrawSharedGpuFrame(frame, sceneId, ++sequence);
        var release = presenter.Present(publication, captureDiagnostic);
        renderer.AcknowledgeSharedGpuRelease(release); return presenter.Observation();
    }
    /// <summary>Present a validated authoring frame on a renderer without a target declaration. Its completed
    /// mesh and vertex validation is reused through the renderer's private copy.</summary>
    public SharedGpuPresentObservation Present(RenderSceneFrame frame, bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); EndPresent();
        localFrameFallback = "frames-in-flight-explicit-present";
        var publication = renderer.DrawSharedGpuFrame(frame, ++sequence);
        var release = presenter.Present(publication, captureDiagnostic);
        renderer.AcknowledgeSharedGpuRelease(release); return presenter.Observation();
    }
    public SharedGpuPresentObservation Present(ForwardFrameInput frame, bool captureDiagnostic = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); EndPresent();
        localFrameFallback = "frames-in-flight-explicit-present";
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

#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Release the local slots and their pipeline descriptors before preparing a shader
    /// replacement. The next ordinary frame recreates slots for the accepted pipeline.</summary>
    public void DrainForDevelopmentChange()
    {
        DrainForPause();
        renderer.RetireDevelopmentFrameSlots();
    }

    /// <summary>Use product submission with the accepted renderer for a development timing sample.</summary>
    public IDisposable BeginProductPacingSample()
        => BeginDevelopmentFrameSample(null, productPacing: true);

    /// <summary>Collect producer timestamps for a bounded session sample. Only explicit product
    /// comparisons use the product output pack and suspend development markers.</summary>
    public IDisposable BeginDevelopmentFrameSample(GpuFrameStatistics? statistics, bool productPacing)
    {
        EndPresent();
        var owner = renderer;
        var previous = owner.ProductGpuStatistics;
        if (productPacing) owner.SetProductPacingSample(true);
        try
        {
            if (statistics is not null) owner.SetProductGpuStatistics(statistics);
            return new ProductPacingScope(this, productPacing, previous);
        }
        catch
        {
            if (productPacing) owner.SetProductPacingSample(false);
            throw;
        }
    }

    private sealed class ProductPacingScope(ForwardWindowPresenter window, bool productPacing, GpuFrameStatistics? previous) : IDisposable
    {
        private bool ended;

        public void Dispose()
        {
            if (ended) return;
            ended = true;
            try { window.EndPresent(); }
            finally
            {
                // A window resize can have transferred the collector to a new renderer.
                window.renderer.ProductGpuStatistics = previous;
                if (productPacing) window.renderer.SetProductPacingSample(false);
            }
        }
    }

    /// <summary>Sample detailed GPU counters on a synchronous frame outside the frame pacing interval.</summary>
    public WindowFrameTimings PresentWithGpuProfile(RenderSceneFrame frame, string? sceneId)
        => PresentMeasured(null, frame, sceneId, profile: true);
#endif

    private WindowFrameTimings PresentMeasured(ForwardFrameInput? input, RenderSceneFrame? scene, string? sceneId,
        bool profile = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        EndPresent();
        localFrameFallback = "frames-in-flight-synchronous-stats";
        var draw = renderer.MeasureWindowDraw(input, scene, sceneId, ++sequence, profile);
        long start = Stopwatch.GetTimestamp();
        var release = presenter.Present(draw.Frame);
        double present = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        renderer.AcknowledgeSharedGpuRelease(release);
        return new(draw.PreparationMs, draw.FenceMs, present, draw.Passes)
        { ShadowPasses = draw.ShadowPasses, GpuProfile = draw.GpuProfile };
    }
    /// <summary>The window client changed size: the swapchain follows it, and with <see cref="WindowOutputSize.FollowClient"/>
    /// the output too (<see cref="ResizeOutput"/>).</summary>
    public void Resize(uint width, uint height)
    {
        ObjectDisposedException.ThrowIf(disposed, this); if (width == 0 || height == 0) throw new ArgumentException("WINDOW_EXTENT"); EndPresent(); presenter.Resize(width, height);
        if (outputSize == WindowOutputSize.FollowClient) ResizeOutput(Scaled((int)width, outputScale), Scaled((int)height, outputScale));
    }

    private WindowOutputSize outputSize;
    private double outputScale = 1;
    internal void FollowClient(double scale) { outputSize = WindowOutputSize.FollowClient; outputScale = scale; }
    internal static int Scaled(int pixels, double scale) => (int)Math.Round(pixels * scale, MidpointRounding.AwayFromZero);
    /// <summary>How the output size relates to the window (set at creation).</summary>
    public WindowOutputSize OutputSize => outputSize;
    /// <summary>The diagnostic device pixel ratio override given at creation (1 by default).</summary>
    public double OutputScale => outputScale;
    /// <summary>The size the renderer draws at.</summary>
    public (int Width, int Height) OutputExtent => renderer.OutputExtent;

    /// <summary>J7: change the output size in place: the same renderer object, its frame recorder and resources stay;
    /// the output targets, the three output slots (and DxgiFlip's buffers) are replaced after the queued frames are
    /// shown. Needs a whole-frame recorder renderer and WindowPresentPath.RendererDevice or DxgiFlip. A size the device
    /// or the DeviceBudget rejects throws after returning to the previous size.</summary>
    public void ResizeOutput(int width, int height)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        renderer.ValidateOutputResize(width, height);
        if (!presenter.RendererDevice) throw new RenderContractException("GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED", "Use WindowPresentPath.RendererDevice or DxgiFlip.");
        if (renderer.OutputExtent == (width, height)) return;
        EndPresent(); presenter.DrainPresents();
        var previous = renderer.OutputExtent;
        try { ResizeOutputCore(width, height); }
        catch (Exception error)
        {
            try { ResizeOutputCore(previous.Width, previous.Height); }
            catch (Exception restore) { throw new AggregateException("GPU_PRESENT_OUTPUT_RESIZE_RESTORE_FAILED", error, restore); }
            throw;
        }
    }
    private void ResizeOutputCore(int width, int height)
    {
        presenter.ReleaseBorrowedSlots();
        renderer.DisconnectGpuSharing();
        renderer.ResizeRecorderOutput(width, height);
        if (presenter.Dxgi is { } dxgi && (dxgi.Width, dxgi.Height) != ((uint)width, (uint)height)) dxgi.Resize((uint)width, (uint)height);
        var connection = renderer.ConfigureLocalGpuSharing(presenter.Dxgi);
        renderer.ConnectionImported(connection.Id);
        presenter.RebindBorrowedSlots(connection, renderer.RendererPresentContext());
    }

    /// <summary>Retire queued producer frames without touching the window surface, including when it is minimized.</summary>
    public void DiscardPendingFrames()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        while (localFrames.Count != 0)
        {
            // A queued frame's copy and present were submitted with its draw: only its end is awaited, no further image is taken.
            if (presenter.QueuesLocalFrames) CompleteQueuedFrame("discard-drain");
            else renderer.AcknowledgeLocalFrameRelease(presenter.Discard(TakeLocalFrame("discard-drain").Export()));
        }
        renderer.PauseLocalFrames();
        if (pendingPresent)
        {
            pendingPresent = false;
            renderer.AcknowledgeSharedGpuRelease(presenter.Discard(renderer.EndDrawSharedGpuFrame()));
        }
    }

    /// <summary>Prepare and validate the new output on the window's existing GPU. On success the previous
    /// renderer is returned to its owner for disposal. The scene callback receives the private candidate.</summary>
    public ForwardRenderer ReplaceWindowResolution(int width, int height, Func<ForwardRenderer, RenderSceneFrame> build,
        string? sceneId, Action<ForwardRenderer>? validate, bool resizeSwapchain, out string[] resetHistories)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(build);
        if (presenter.RendererDevice)
            throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_REPLACE", "A renderer replacement needs WindowPresentPath.SeparateDevice: the swapchain belongs to the current renderer's device.");
        if (!ForwardRenderer.IsWindowResizeExtent(width, height))
            throw new RenderContractException("GPU_PRESENT_WINDOW_EXTENT", $"requested {width}x{height}; minimum 16x16.");
        presenter.ValidatePresentationExtent((uint)width, (uint)height);
        DiscardPendingFrames();
        var previous = renderer;
        var candidate = previous.CreateWindowResizeCandidate(width, height);
        bool beganTrial = false;
        try
        {
            var scene = build(candidate);
            resetHistories = candidate.ResolutionHistories();
            return ReplaceRendererCore(candidate, scene.Binding, owner =>
            {
                beganTrial = true;
                return sceneId is null ? owner.DrawSharedGpuFrame(scene, 1) : owner.DrawSharedGpuFrame(scene, sceneId, 1);
            }, validate, resizeSwapchain, resolutionChange: true);
        }
        catch
        {
            candidate.Dispose();
            if (beganTrial) previous.RestoreFixedInputsAfterResizeRejection();
            throw;
        }
    }

    /// <summary>Recreate the window swapchain and aspect-fit the accepted output after a rejected native resize.</summary>
    public void RestoreWindowSurface(uint width, uint height)
    {
        DiscardPendingFrames();
        presenter.FitOutputToSurface();
        presenter.Resize(width, height);
    }

    /// <summary>Aspect-fit a rendered output when the surface is constrained to a different size.</summary>
    public void PreserveOutputAspect()
    { ObjectDisposedException.ThrowIf(disposed, this); presenter.FitOutputToSurface(); }

    /// <summary>The renderer currently connected to the window.</summary>
    public ForwardRenderer ActiveRenderer => renderer;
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
        ArgumentNullException.ThrowIfNull(frame);
        return ReplaceRendererCore(candidate, frame.Binding, owner => owner.DrawSharedGpuFrame(frame, 1), validateCandidate);
    }

#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Try the same transaction using the immutable Scene's existing validation receipts.</summary>
    public ForwardRenderer ReplaceRenderer(ForwardRenderer candidate, RenderSceneFrame scene, string sceneId,
        Action<ForwardRenderer>? validateCandidate)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return ReplaceRendererCore(candidate, scene.Binding, owner => owner.DrawSharedGpuFrame(scene, sceneId, 1), validateCandidate);
    }
#endif

    private ForwardRenderer ReplaceRendererCore(ForwardRenderer candidate, ForwardBinding binding,
        Func<ForwardRenderer, SharedGpuFrame> draw, Action<ForwardRenderer>? validateCandidate,
        bool resizeSwapchain = false, bool resolutionChange = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);ArgumentNullException.ThrowIfNull(candidate);
        if(ReferenceEquals(renderer,candidate))throw new RenderContractException("GPU_SHARED_RECONNECT_SAME_RENDERER");
        EndPresent();
        presenter.AssertCanPrepareLocal();
        SharedGpuConnection connection;
#if SHADER_DEVELOPMENT_WORKER
        using (candidate.FirstFrameStage(DevelopmentFirstFrameTiming.Stage.Connection))
#endif
        {
            connection = candidate.ConfigureLocalGpuSharing();
            candidate.ConnectionImported(connection.Id);
        }
        bool prepared = false, committed = false;
        try
        {
#if SHADER_DEVELOPMENT_WORKER
            using (candidate.FirstFrameStage(DevelopmentFirstFrameTiming.Stage.Connection))
#endif
                presenter.PrepareLocalConnection(connection);
            prepared = true;
#if SHADER_DEVELOPMENT_WORKER
            if (!resolutionChange) candidate.CopyDevelopmentHistories(binding);
#endif
            var publication = draw(candidate);
            validateCandidate?.Invoke(candidate);
            candidate.PrepareDevelopmentAssetTransfer(renderer);
            var release=presenter.PresentPreparedLocal(publication, resizeSwapchain, resolutionChange);
            candidate.AcknowledgeSharedGpuRelease(release);
            presenter.CommitPreparedConnection();committed=true;
            candidate.AdoptDevelopmentAssets(renderer);
            var previous=renderer;renderer=candidate;sequence=1;return previous;
        }
        catch{if(prepared&&!committed)presenter.CancelPreparedConnection();throw;}
    }
    public SharedGpuResources Resources() => presenter.Resources();
    public SharedGpuPresentObservation Observation() => presenter.Observation();
    /// <summary>Diagnostics of the DXGI flip path (WindowPresentPath.DxgiFlip): presentation mode counts (DWM composed,
    /// overlay, independent flip) and refreshes per present so far; null on the other present paths.</summary>
    public DxgiPresentationStatistics? DxgiPresentation() => presenter.Dxgi?.Statistics();
    /// <summary>Observe pacing without waiting for the next frame's fence.</summary>
    public LocalFramePacingObservation InspectFramePacing()
        => renderer.InspectLocalFramePacing(pacing.MaxFramesInFlight, localFrameFallback);
    /// <summary>Optional CPU wall-time observations of presenter initialization.</summary>
    public RendererInitializationTiming[] InitializationTimings() => presenter.InitializationTimings();
    public SharedGpuDiagnosticObservation DiagnosticObservation() => presenter.DiagnosticObservation();
    public byte[] CaptureDiagnosticRgba()
    { ObjectDisposedException.ThrowIf(disposed, this); EndPresent(); return presenter.CaptureDiagnosticRgba(); }
    public void Dispose()
    {
        if (disposed) return;
        try
        {
            // Older hosts can destroy the HWND with a BeginPresent still outstanding.
            // Retire the submitted work without acquiring another image from a lost surface.
            if ((pendingPresent || localFrames.Count != 0) && LocalWindowNative.IsWindow(window) == 0)
                DiscardPendingFrames();
            else EndPresent();
            renderer.TraceLocalFramePacing(pacing.MaxFramesInFlight, localFrameFallback);
        }
        finally { disposed = true; try { presenter.Dispose(); } finally { renderer.DisconnectGpuSharingForDisposal(); } }
        if(distributionAuditRegistered){var audit=presenter.Resources();DistributionResourceAudit.PresenterFinished(audit.Live,audit.AllocationBytes,audit.NtHandlesOpened,audit.NtHandlesClosed,audit.DeviceDestroyed,audit.IdleResult);}
    }
}

/// <summary>CPU wall times and available GPU pass timestamps from a measured local-window frame.</summary>
public sealed record WindowFrameTimings(double ProducerPreparationMs, double ProducerFenceMs,
    double PresentMs, ForwardPassTiming[] Passes)
{
    public GpuProfileShadowWork[] ShadowPasses { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WindowGpuProfile? GpuProfile { get; init; }
}

/// <summary>GPU query results from the synchronous diagnostic frame of a pacing sample.</summary>
public sealed record WindowGpuProfile(ForwardGpuTimestamp[] DetailTimestamps,
    GpuProfileShadowStatisticsReport ShadowStatistics, GpuProfileColorStatisticsReport ColorStatistics);
