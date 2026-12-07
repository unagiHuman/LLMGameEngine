using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private bool _preparingLocalFrame;
    private bool _localRecordingRejected;
    private string? _localSlotsUnavailable;
    private readonly bool _traceLocalFrameFallbacks =
        Environment.GetEnvironmentVariable("ENGINE_LOCAL_FRAME_FALLBACKS") == "1";
    private string? _lastLocalFrameFallbackTrace;
    private bool RecordingLocalFrame => _recordingGpuFrame?.Local == true;
    private bool HasLocalSlots => _gpuFrames.Count != 0 && _gpuFrames[0].Local;

    internal string? LocalFrameFallback(RenderSceneFrame frame)
    {
        CheckOwner();
        var scene = frame.BorrowForRendering().Input.Scene;
        var plan = _pipelinePaths?.ColorPipeline;
        List<string>? reasons = _traceLocalFrameFallbacks ? [] : null;
        if (_localSlotsUnavailable is not null && Reject(_localSlotsUnavailable)) return _localSlotsUnavailable;
        if ((IsDeferred || _pipelineSettings is not null && plan is null) &&
            Reject("frames-in-flight-forward-pipeline")) return "frames-in-flight-forward-pipeline";
        if (DevelopmentNonfiniteMarkers || _legacySharedCopy || _legacyCpuPreparation || _legacyFrameMetadata || _legacyUniformPreparation)
            if (Reject("frames-in-flight-synchronous-renderer")) return "frames-in-flight-synchronous-renderer";
        if (_gpuProfileEnabled && _gpuFrameTimingDirectory is null && Reject("frames-in-flight-full-profile"))
            return "frames-in-flight-full-profile";
        if ((HasGeneratedGeometry || scene.Meshes.Any(mesh => mesh.UsesGpuDeformation || mesh.FixedTopologyMotion)) &&
            Reject("frames-in-flight-geometry-validation"))
            return "frames-in-flight-geometry-validation";
        if (_inlineTransientValidationIds.Count != 0 && Reject("frames-in-flight-inline-validation"))
            return "frames-in-flight-inline-validation";
        if (scene.Views is { OutputViews.Count: > 0 } && Reject("frames-in-flight-output-viewports"))
            return "frames-in-flight-output-viewports";
        if (scene.Views is { PostInputs.Count: > 0 } && Reject("frames-in-flight-post-view-bindings"))
            return "frames-in-flight-post-view-bindings";
        if (scene.Views?.ColorSchedule is not null && Reject("frames-in-flight-color-schedule"))
            return "frames-in-flight-color-schedule";
        if ((scene.Views?.CubeCapture is { } cube
            ? WillCaptureCube(cube) || scene.Environment?.ViewCaptureId is not null || _forwardCube?.Environment is not null
            : _forwardCube is not null) && Reject("frames-in-flight-cube-update"))
            return "frames-in-flight-cube-update";
        // Populate persistent meshes, textures and packed rows with the usual first-frame
        // upload. The pump allocates its slots for subsequent updates.
        if ((_pipelineSettings is null ? _lastReadbackObservation is null : !_pipelineFrameAvailable) &&
            Reject("frames-in-flight-initial-frame"))
            return "frames-in-flight-initial-frame";
        if (reasons is null) return null;
        string trace = reasons.Count == 0 ? "none" : string.Join(',', reasons);
        if (trace != _lastLocalFrameFallbackTrace)
        {
            Console.WriteLine($"RENDER_LOCAL_FRAME_FALLBACKS {trace}");
            _lastLocalFrameFallbackTrace = trace;
        }
        return reasons.Count == 0 ? null : reasons[0];

        bool Reject(string reason)
        {
            if (reasons is null) return true;
            reasons.Add(reason);
            return false;
        }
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

    internal LocalFramePacingObservation InspectLocalFramePacing(int limit, string? fallback)
    {
        CheckOwner();
        return new(limit, fallback, _gpuFramesSubmitted, _gpuFramesPeak, _gpuFrameWaits, _temporalResetDrains);
    }

    internal void TraceLocalFramePacing(int limit, string? fallback)
    {
        if (!_traceLocalFrameFallbacks) return;
        var pacing = InspectLocalFramePacing(limit, fallback);
        Console.WriteLine($"RENDER_LOCAL_FRAME_PACING max={pacing.MaxFramesInFlight} fallback={pacing.FallbackReason ?? "none"} " +
            $"submitted={pacing.SubmittedFrames} peakPending={pacing.PeakPendingFrames} " +
            $"ownerFenceWaits={pacing.OwnerFenceWaits} temporalResetDrains={pacing.TemporalResetDrains}");
    }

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
