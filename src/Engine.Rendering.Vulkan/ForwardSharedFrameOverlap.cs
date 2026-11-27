using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Synchronous (GPU1) shared presentation split into submit and completion. BeginDrawSharedGpuFrame records and
// submits one frame exactly as the synchronous path does, but returns before its owner Fence. The work that needs
// the completed frame (History, compute reuse, motion, geometry receipts, mesh copy commit) stays pending until
// EndDrawSharedGpuFrame or the next owner call: Own() first waits for the Fence and runs it. A caller therefore
// observes the same committed renderer state as after the synchronous call; only its own CPU work in between
// (for example the next Simulation step and scene declaration) overlaps the GPU. Frames that the synchronous
// path cannot defer (Deferred, profile, legacy, frames-in-flight, metadata) are drawn synchronously.
public sealed unsafe partial class ForwardRenderer
{
    private sealed class PendingSharedFrame
    {
        internal SharedGpuPublication Publication;
        internal SharedGpuFrame? SynchronousFrame;
        internal Action? Completion;
        internal bool Completed;
        internal long SubmitSerial;
    }
    private PendingSharedFrame? _pendingSharedFrame;
    private bool _splitSharedRequested, _splitSharedRecording;
    private long _splitSharedSubmissions, _splitSharedFallbacks;

    private bool SplitSharedEligible
        => _splitSharedRequested && _pipelineSettings is not null && !_legacySharedCopy && !IsDeferred && !_gpuProfileEnabled
            && !DevelopmentNonfiniteMarkers && !_legacyFrameMetadata && !_legacyCpuPreparation && _recordingGpuFrame is null && !HasPendingGpuFrames;

    internal void BeginDrawSharedGpuFrame(RenderSceneFrame scene, string sceneId, long sequence)
    {
        Own();
        if (_pendingSharedFrame is not null)
            throw new RenderContractException("GPU_SHARED_SPLIT_PENDING", "End the submitted frame before drawing the next one.");
        _splitSharedRequested = true;
        try
        {
            var frame = DrawSharedGpuFrame(scene, sceneId, sequence);
            if (_pendingSharedFrame is null) { _pendingSharedFrame = new() { SynchronousFrame = frame, Completed = true }; _splitSharedFallbacks++; }
            else _splitSharedSubmissions++;
        }
        finally { _splitSharedRequested = false; }
    }

    internal SharedGpuFrame EndDrawSharedGpuFrame()
    {
        Own();
        var pending = _pendingSharedFrame ?? throw new RenderContractException("GPU_SHARED_SPLIT_NOT_PENDING");
        _pendingSharedFrame = null;
        if (pending.SynchronousFrame is { } synchronous) return synchronous;
        // Later owner work (for example the first frame's finite check) may have submitted and completed more
        // work after this publication; its own submission serial is what must be complete.
        try { return CommitSharedGpuPublication(pending.Publication, pending.SubmitSerial); }
        catch { PoisonSubmittedSharedPublication(pending.Publication); throw; }
    }

    // Called by Wait() after the owner Fence was observed (or found already complete).
    private void CompletePendingSharedFrame()
    {
        if (_pendingSharedFrame is not { Completed: false } pending || _splitSharedRecording) return;
        var completion = pending.Completion; pending.Completion = null; pending.Completed = true;
        try { completion?.Invoke(); }
        catch { AbortComputeReuse(); PoisonSubmittedSharedPublication(pending.Publication); throw; }
    }

    // Observed by the overlap probe and the skeleton's tests; not part of the public observation records.
    internal (long Submissions, long Fallbacks, bool Pending) InspectSplitShared() => (_splitSharedSubmissions, _splitSharedFallbacks, _pendingSharedFrame is not null);
}
