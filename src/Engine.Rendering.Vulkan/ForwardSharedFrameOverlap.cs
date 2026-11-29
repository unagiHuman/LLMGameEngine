using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Synchronous (GPU1) shared presentation split into submit and completion. BeginDrawSharedGpuFrame records and
// submits one frame exactly as the synchronous path does, but returns before its owner Fence. The work that needs
// the completed frame (History, compute reuse, motion, geometry receipts, mesh copy commit) stays pending until
// EndDrawSharedGpuFrame or the next owner call: Own() first waits for the Fence and runs it. A caller therefore
// observes the same committed renderer state as after the synchronous call; only its own CPU work in between
// (for example the next Simulation step and scene declaration) overlaps the GPU. Frames that the synchronous
// path cannot defer (Deferred, legacy, frames-in-flight, metadata) are drawn synchronously.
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
        => _splitSharedRequested && _pipelineSettings is not null && !_legacySharedCopy && !IsDeferred
            && !DevelopmentNonfiniteMarkers && !_legacyFrameMetadata && !_legacyCpuPreparation && _recordingGpuFrame is null && !HasPendingGpuFrames;

    internal sealed record PreparedSharedViewFrame(RenderSceneFrame.RenderInput Snapshot,
        Dictionary<string, MaterialProgramBinding>? ViewBindings, RenderViewInputs? ColorView,
        Dictionary<string, IReadOnlyDictionary<string, float[]>> Uniforms, float[] Displacement,
        PreparedOffscreenView[] Views, double PreparationMilliseconds);

    private PreparedRenderWorld? _nextSharedCull;
    private const int SharedViewCullCapacity = 4096;

    // Reason recorded for the profile and stats when the next frame's preparation could not move before the fence.
    private string? _sharedPreparationSkip;

    private string? SharedPreparationSkip(RenderSceneFrame? scene)
    {
        if (_pendingSharedFrame is not { Completed: false }) return "no-pending-frame";
        if (_legacyOwnedMeshCopies) return "legacy-owned-mesh-copies";
        if (_usesMotion) return "motion-vectors";
        if (_pipelinePaths?.ColorPipeline is not { } plan) return "no-color-pipeline";
        if (plan.Composition?.Profile.HasForwardTaa == true) return "forward-taa";
        if (scene?.PrivateViews is not { } views || views.Views.Count == 0) return "no-additional-views";
        if (views.OutputViews.Count != 0) return "output-views";
        if (views.Views.Count > RenderViews.DefaultViewCount) return "view-count";
        // A declared cube that already holds its completed capture (Update false, CaptureIfMissing satisfied) is only
        // sampled this frame; the capture pass and its resources run after the fence as before. A frame that captures
        // the cube keeps the original order.
        if (views.CubeCapture is { } cube && WillCaptureCube(cube)) return "cube-capture";
        return null;
    }

    internal PreparedSharedViewFrame? PrepareNextSharedViewFrame(RenderSceneFrame scene, string sceneId)
    {
        CheckOwner();
        _sharedPreparationSkip = SharedPreparationSkip(scene);
        if (_sharedPreparationSkip is not null) return null;
        var plan = _pipelinePaths!.ColorPipeline!;
        var views = scene.PrivateViews!;

        long started = _gpuProfileEnabled ? Stopwatch.GetTimestamp() : 0;
        ValidateCompositionFrame(plan, scene, sceneId);
        var snapshot = scene.BorrowForRendering();
        var input = snapshot.Input;
        // Keep the extra CPU work arrays within the stock workspace size. Larger DeviceBudget
        // scenes still go through the same render and capacity checks after the fence.
        if (input.Scene.Instances.Length > SharedViewCullCapacity) { _sharedPreparationSkip = "instance-capacity"; return null; }

        snapshot.Require(input);
        ValidateRenderViews(input.Scene);
        var bindings = RenderViewProgramBindings(input.Scene);
        _renderViewProgramBindings = bindings;
        try
        {
            var (view, uniforms) = ValidatePipelineFrameValues(input);
            var displacement = ForwardDisplacementBounds(input.Scene, resolveIncoming: true);

            // The retiring draw still owns its inspection data and Vulkan state. This scratch
            // contains only author-frame data and is consumed after that draw is presented.
            Dictionary<ForwardMesh, ForwardClipBounds>? changedBounds = null;
            ForwardClipBounds? IncomingBounds(ForwardMesh mesh)
            {
                if (_meshes.TryGetValue(mesh.Id, out var target) && ReferenceEquals(target.OwnedSource, mesh))
                    return target.ClipBounds;
                changedBounds ??= new(ReferenceEqualityComparer.Instance);
                if (!changedBounds.TryGetValue(mesh, out var bounds))
                {
                    bounds = ForwardClipBounds.Capture(mesh.Vertices);
                    changedBounds.Add(mesh, bounds);
                }
                return bounds;
            }

            (_nextSharedCull ??= new(SharedViewCullCapacity)).Extract(input.Scene, displacement, true, IncomingBounds);
            var offscreen = views.Views.Select(v => PrepareOffscreenView(input, views, v, displacement, IncomingBounds)).ToArray();
            double milliseconds = started == 0 ? 0 : Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return new(snapshot, bindings, view, uniforms, displacement, offscreen, milliseconds);
        }
        finally { _renderViewProgramBindings = null; }
    }

    internal void BeginDrawSharedGpuFrame(RenderSceneFrame scene, string sceneId, long sequence,
        PreparedSharedViewFrame? prepared = null)
    {
        Own();
        if (_pendingSharedFrame is not null)
            throw new RenderContractException("GPU_SHARED_SPLIT_PENDING", "End the submitted frame before drawing the next one.");
        _splitSharedRequested = true;
        try
        {
            var frame = prepared is null
                ? DrawSharedGpuFrame(scene, sceneId, sequence)
                : ProfiledDrawSharedGpuFrame(prepared.Snapshot.Input, sequence, prepared.Snapshot, sharedPreparation: prepared);
            if (_pendingSharedFrame is null) { _pendingSharedFrame = new() { SynchronousFrame = frame, Completed = true }; _splitSharedFallbacks++; }
            else _splitSharedSubmissions++;
        }
        finally { _splitSharedRequested = false; _sharedPreparationSkip = null; }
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
