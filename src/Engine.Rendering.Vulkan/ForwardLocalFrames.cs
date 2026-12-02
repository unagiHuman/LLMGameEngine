using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private bool _preparingLocalFrame;
    private bool _localRecordingRejected;
    private string? _localSlotsUnavailable;
    private bool RecordingLocalFrame => _recordingGpuFrame?.Local == true;
    private bool HasLocalSlots => _gpuFrames.Count != 0 && _gpuFrames[0].Local;

    internal string? LocalFrameFallback(RenderSceneFrame frame)
    {
        CheckOwner();
        var scene = frame.BorrowForRendering().Input.Scene;
        var plan = _pipelinePaths?.ColorPipeline;
        if (_localSlotsUnavailable is not null) return _localSlotsUnavailable;
        if (IsDeferred || _pipelineSettings is not null && plan is null) return "frames-in-flight-forward-pipeline";
        if (DevelopmentNonfiniteMarkers || _legacySharedCopy || _legacyCpuPreparation || _legacyFrameMetadata || _legacyUniformPreparation)
            return "frames-in-flight-synchronous-renderer";
        if (_gpuProfileEnabled && _gpuFrameTimingDirectory is null) return "frames-in-flight-full-profile";
        if (UsesForwardTaa || UsesTransparentTemporal || plan?.UsesViewHistory == true)
            return "frames-in-flight-temporal-completion";
        if (HasGeneratedGeometry ||
            scene.Meshes.Any(mesh => mesh.UsesGpuDeformation || mesh.FixedTopologyMotion))
            return "frames-in-flight-geometry-validation";
        if (_inlineTransientValidationIds.Count != 0) return "frames-in-flight-inline-validation";
        if (_directionalShadows.Count != 0)
            return "frames-in-flight-shadow-bindings";
        if (scene.Views is { } views &&
            (views.OutputViews.Count != 0 || views.PostInputs.Count != 0))
            return "frames-in-flight-view-bindings";
        if (scene.Views?.CubeCapture is { } cube
            ? WillCaptureCube(cube) || scene.Environment?.ViewCaptureId is not null || _forwardCube?.Environment is not null
            : _forwardCube is not null)
            return "frames-in-flight-cube-update";
        // Populate persistent meshes, textures and packed rows with the usual first-frame
        // upload. The pump allocates its slots for subsequent updates.
        if (_pipelineSettings is null ? _lastReadbackObservation is null : !_pipelineFrameAvailable)
            return "frames-in-flight-initial-frame";
        return null;
    }

    internal bool TryCreateLocalFrameSlots()
    {
        CheckOwner();
        if (HasLocalSlots) return true;
        try { ConfigureGpuFramesInFlight(2, local: true); return true; }
        catch (RenderContractException error) when (ShadowOptionalAllocationUnavailable(error))
        {
            DestroyGpuFrameCommands();
            _lastSharedPreparationSkip = _localSlotsUnavailable = "frames-in-flight-budget";
            return false;
        }
    }

    internal Task<RenderFrameCompletion>? SubmitLocalFrame(RenderSceneFrame scene, string? sceneId, long sequence, long started)
    {
        CheckOwner();
        var plan = _pipelinePaths?.ColorPipeline;
        var snapshot = scene.BorrowForRendering();
        long preparationStarted = FrameTimingClock();
        _preparingLocalFrame = true;
        _localRecordingRejected = false;
        try
        {
            if (sceneId is not null)
                ValidateCompositionFrame(plan ?? throw new RenderContractException("TARGET_DECLARATION_REQUIRED"), scene, sceneId);
            else if (plan?.Composition is not null)
                throw new RenderContractException("TARGET_SCENE_ID_REQUIRED", "Present the frame with the scene id of the pipeline's target declaration.");
            var prepared = sceneId is null ? null : PrepareNextSharedViewFrame(scene, sceneId);
            _renderViewProgramBindings = prepared?.ViewBindings ?? RenderViewProgramBindings(snapshot.Input.Scene);
            var ticket = SubmitGpuFrame(snapshot.Input, sequence, [], [], 0, started, snapshot,
                preparationStarted, null, null, sharedPreparation: prepared);
            AcceptSharedPreparation(prepared);
            _lastSharedPreparationSkip = null;
            return ticket;
        }
        catch (RenderContractException error) when (!_poisoned &&
            (ShadowOptionalAllocationUnavailable(error) || error.Code == "GPU_FRAMES_UPLOAD_BUDGET"))
        {
            RetireRejectedLocalSlots("frames-in-flight-budget");
            return null;
        }
        catch
        {
            if (_localRecordingRejected && !_poisoned) RetireRejectedLocalSlots("frames-in-flight-rejected-frame");
            throw;
        }
        finally
        {
            _preparingLocalFrame = false;
            _renderViewProgramBindings = null;
            _sharedPreparationSkip = null;
        }
    }

    private void RetireRejectedLocalSlots(string reason)
    {
        PauseLocalFrames();
        DestroyGpuFrameCommands();
        _localSlotsUnavailable = _lastSharedPreparationSkip = reason;
        _acceptedSharedPreparation = null;
        foreach (var target in _renderViewTargets)
        {
            target.InstanceSource = null;
            target.UploadedInstanceRows = null;
        }
        foreach (var shadow in _shadows.Values) shadow.PackedRanges = null;
        foreach (var shadows in _localShadowTargets.Values)
            foreach (var layer in shadows.Layers) layer.Depth.PackedRanges = null;
    }

    internal long LocalFrameTimingClock() => FrameTimingClock();

    internal void RecordLocalFrameFallback(string? reason) => _lastSharedPreparationSkip = reason;

    internal SharedGpuFrame CompleteLocalFrame(Task<RenderFrameCompletion> completion)
    {
        CheckOwner();
        if (!completion.IsCompleted) WaitForOldestGpuFrame();
        return completion.GetAwaiter().GetResult().Frame;
    }

    internal void PauseLocalFrames()
    {
        if (!HasLocalSlots) return;
        bool preparing = _preparingLocalFrame;
        _preparingLocalFrame = true;
        try
        {
            Wait();
            ClearScheduledTemporal();
            RestoreRenderViewProgramImages();
        }
        finally { _preparingLocalFrame = preparing; }
    }

    private void DrainLocalFramesForOwner()
    {
        if (HasLocalSlots && !_preparingLocalFrame) PauseLocalFrames();
    }
}
