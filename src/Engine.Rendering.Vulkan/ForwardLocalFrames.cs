using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private bool _preparingLocalFrame;
    // Set while a local frame whose declarations match the accepted pipeline configuration is admitted.
    private PipelineSceneConfiguration? _localPipelineConfiguration;
    private bool _localRecordingRejected;
    private string? _localSlotsUnavailable;
    private readonly bool _traceLocalFrameFallbacks =
        Environment.GetEnvironmentVariable("ENGINE_LOCAL_FRAME_FALLBACKS") == "1";
    private string? _lastLocalFrameFallbackTrace;
    private long _localFrameRequest, _localFenceWaitCount, _localFenceWaitTicks;
    private readonly Dictionary<string, (long Count, long Ticks, long Requested, long Waited)> _localFenceWaits = new(StringComparer.Ordinal);
    private bool RecordingLocalFrame => _recordingGpuFrame?.Local == true;
    private bool HasLocalSlots => _gpuFrames.Count != 0 && _gpuFrames[0].Local;
    internal bool HasLocalDeformation => _gpuSkins.Count != 0;

    /// <summary>The next local frame: an immutable authoring snapshot, or a caller-owned value input whose
    /// bytes are validated and copied into the slot before the submission returns.</summary>
    internal readonly record struct LocalFrameSource(RenderSceneFrame? Snapshot, ForwardFrameInput? Values)
    {
        internal ForwardFrameInput Input => Values ?? Snapshot!.BorrowForRendering().Input;
    }

    internal string? LocalFrameFallback(LocalFrameSource frame)
    {
        CheckOwner();
        var scene = frame.Input.Scene;
        List<string>? reasons = _traceLocalFrameFallbacks ? [] : null;
        if (_localSlotsUnavailable is not null && Reject(_localSlotsUnavailable)) return _localSlotsUnavailable;
        if ((IsDeferred || _neuralModel is not null) &&
            Reject("frames-in-flight-forward-pipeline")) return "frames-in-flight-forward-pipeline";
        if (DevelopmentNonfiniteMarkers || _legacySharedCopy || _legacyCpuPreparation || _legacyFrameMetadata || _legacyUniformPreparation)
            if (Reject("frames-in-flight-synchronous-renderer")) return "frames-in-flight-synchronous-renderer";
        if (_gpuProfileEnabled && _gpuFrameTimingDirectory is null && Reject("frames-in-flight-full-profile"))
            return "frames-in-flight-full-profile";
        if ((HasGeneratedGeometry || !CanShareLocalGeometry(scene)) &&
            Reject("frames-in-flight-geometry-validation"))
            return "frames-in-flight-geometry-validation";
        if (_inlineTransientValidationIds.Count != 0 && Reject("frames-in-flight-inline-validation"))
            return "frames-in-flight-inline-validation";
        if (scene.Views is { OutputViews.Count: > 0 } && Reject("frames-in-flight-output-viewports"))
            return "frames-in-flight-output-viewports";
        if ((scene.Views?.ColorSchedule is not null || _resizedTargets is not null) && Reject("frames-in-flight-color-schedule"))
            return "frames-in-flight-color-schedule";
        if ((scene.Views?.CubeCapture is { } cube
            ? WillCaptureCube(cube) || scene.Environment?.ViewCaptureId is not null || _forwardCube?.Environment is not null
            : _forwardCube is not null) && Reject("frames-in-flight-cube-update"))
            return "frames-in-flight-cube-update";
        // Populate persistent meshes, textures and packed rows with the usual first-frame
        // upload. The pump allocates its slots for subsequent updates.
        if ((_pipelineSettings is null ? _readbackResult is null && _localReadbackSerial is null : !_pipelineFrameAvailable) &&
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

    // Local presentation has one owner thread and at most two outstanding frames.
    // Keep its receipt separate from the native slot: a fence can retire the slot
    // before the presenter consumes the corresponding publication.
    internal sealed class LocalCompletion
    {
        internal LocalGpuFrame? Frame;
        // The shared slot the draw was submitted to. It is known before the fence.
        internal LocalGpuFrame Submitted;
        internal System.Runtime.ExceptionServices.ExceptionDispatchInfo? Error;
    }

    internal bool SubmitLocalFrame(LocalFrameSource source, string? sceneId, long sequence, long started, LocalCompletion ticket)
    {
        CheckOwner();
        var plan = _pipelinePaths?.ColorPipeline;
        var snapshot = source.Snapshot?.BorrowForRendering();
        var input = source.Input;
        long preparationStarted = FrameTimingClock();
        _preparingLocalFrame = true;
        _localFrameRequest = sequence;
        _localRecordingRejected = false;
        try
        {
            if (sceneId is not null)
                ValidateCompositionFrame(plan ?? throw new RenderContractException("TARGET_DECLARATION_REQUIRED"), source.Snapshot!, sceneId);
            else if (plan?.Composition is not null)
                throw new RenderContractException("TARGET_SCENE_ID_REQUIRED", "Present the frame with the scene id of the pipeline's target declaration.");
            var prepared = sceneId is null ? null : PrepareNextSharedViewFrame(source.Snapshot!, sceneId);
            if (prepared is not null) _renderViewProgramBindings = prepared.ViewBindings;
            else
            {
                // Unchanged declarations reuse the accepted configuration, as the GPU1 path does in
                // ExecutePipelineCore. Their view contract and material programs were validated when it
                // was accepted; a changed declaration has no reusable configuration and is validated in full.
                _localPipelineConfiguration = ReusablePipelineConfiguration(input, snapshot?.BorrowsSnapshot == true);
                _renderViewProgramBindings = _localPipelineConfiguration is { } configuration
                    ? PreparePipelineViewContract(input.Scene, configuration)
                    : RenderViewProgramBindings(input.Scene);
            }
            ticket.Frame = null;
            ticket.Error = null;
            SubmitGpuFrame(input, sequence, [], [], 0, started, snapshot,
                preparationStarted, null, null, sharedPreparation: prepared, localTicket: ticket);
            AcceptSharedPreparation(prepared);
            _lastSharedPreparationSkip = null;
            return true;
        }
        catch (RenderContractException error) when (!_poisoned &&
            (ShadowOptionalAllocationUnavailable(error) || error.Code == "GPU_FRAMES_UPLOAD_BUDGET"))
        {
            RetireRejectedLocalSlots("frames-in-flight-budget");
            return false;
        }
        catch
        {
            if (_localRecordingRejected && !_poisoned) RetireRejectedLocalSlots("frames-in-flight-rejected-frame");
            throw;
        }
        finally
        {
            _preparingLocalFrame = false;
            _localFrameRequest = 0;
            _renderViewProgramBindings = null;
            _localPipelineConfiguration = null;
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

    private void RecordLocalFenceWait(string reason, long ticks, long requested, long waited)
    {
        var previous = _localFenceWaits.GetValueOrDefault(reason);
        _localFenceWaits[reason] = (previous.Count + 1, previous.Ticks + ticks, requested, waited);
        _localFenceWaitCount++;
        _localFenceWaitTicks += ticks;
    }

    internal LocalFramePacingObservation InspectLocalFramePacing(int limit, string? fallback)
    {
        CheckOwner();
        return new(limit, fallback, _gpuFramesSubmitted, _gpuFramesPeak, _localFenceWaitCount, _temporalResetDrains)
        {
            OwnerFenceWaitMilliseconds = _localFenceWaitTicks * 1000d / Stopwatch.Frequency,
            OwnerFenceWaitReasons = _localFenceWaits.Count == 0 ? null : _localFenceWaits.Select(entry =>
                new LocalFrameFenceWaitObservation(entry.Key, entry.Value.Count, entry.Value.Ticks * 1000d / Stopwatch.Frequency,
                    entry.Value.Requested == 0 ? null : entry.Value.Requested, entry.Value.Waited)).ToArray()
        };
    }

    internal void TraceLocalFramePacing(int limit, string? fallback)
    {
        if (!_traceLocalFrameFallbacks) return;
        var pacing = InspectLocalFramePacing(limit, fallback);
        string reasons = pacing.OwnerFenceWaitReasons is null ? "none" :
            string.Join(',', pacing.OwnerFenceWaitReasons.Select(wait => FormattableString.Invariant(
                $"{wait.Reason}/{wait.Count}/{wait.Milliseconds:F3}ms/request={wait.LastRequestingSequence?.ToString() ?? "none"}/waited={wait.LastWaitedSequence}")));
        Console.WriteLine($"RENDER_LOCAL_FRAME_PACING max={pacing.MaxFramesInFlight} fallback={pacing.FallbackReason ?? "none"} " +
            $"submitted={pacing.SubmittedFrames} peakPending={pacing.PeakPendingFrames} " +
            FormattableString.Invariant($"ownerFenceWaits={pacing.OwnerFenceWaits} ownerFenceWaitMs={pacing.OwnerFenceWaitMilliseconds:F3} ") +
            $"ownerFenceWaitReasons={reasons} temporalResetDrains={pacing.TemporalResetDrains}");
    }

    internal void RecordLocalFrameFallback(string? reason) => _lastSharedPreparationSkip = reason;

    internal LocalGpuFrame CompleteLocalFrame(LocalCompletion completion, string reason, long requestingSequence)
    {
        CheckOwner();
        if (completion.Frame is null && completion.Error is null) WaitForOldestGpuFrame(reason, requestingSequence);
        completion.Error?.Throw();
        return completion.Frame ?? throw new RenderContractException("GPU_LOCAL_FRAME_INCOMPLETE");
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
