using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owner observation without draining. Scheduled state is not a successful GPU receipt.</summary>
public sealed record RenderGpuTemporalObservation(int Pending,long ScheduledHistoryFrames,long CompletedHistoryFrames,
    long HistoryGeneration,int? ScheduledTick,int? CompletedTick,long ScheduledMotionFrames,long CompletedMotionFrames,
    long GeometryReceiptBytes,bool HistoryParity);

public sealed unsafe partial class ForwardRenderer
{
    private bool _scheduledTemporalValid,_scheduledHistoryParity;
    private long _scheduledHistoryFrames,_scheduledMotionFrames;
    private RenderMotionFrame? _scheduledMotionPrevious;
    private CompletedTemporalBinding? _scheduledTemporalBinding;
    private byte[]? _scheduledAppearance;
    private byte[]? _scheduledTaaAppearanceIdentity;
    private RenderViews? _scheduledTaaViews;
    private RigidMotionFrame? _scheduledRigidMotion;
    private ForwardCamera? _scheduledTransparentCamera;
    private long _temporalResetDrains;
    private readonly Dictionary<string,(NativeBuffer Read,NativeBuffer Write)> _completedHistoryBuffers=new(StringComparer.Ordinal);
    private RenderMotionFrame? TemporalMotionPrevious=>_scheduledTemporalValid?_scheduledMotionPrevious:_motionPrevious;
    private CompletedTemporalBinding? TemporalBindingPrevious=>_scheduledTemporalValid?_scheduledTemporalBinding:_completedTemporalBinding;
    private byte[]? TemporalAppearancePrevious=>_scheduledTemporalValid?_scheduledAppearance:_completedAppearance;
    private byte[]? TemporalTaaAppearanceIdentity=>_scheduledTemporalValid?_scheduledTaaAppearanceIdentity:_completedTaaAppearanceIdentity;

    internal RenderGpuTemporalObservation InspectGpuTemporal()
    {
        Own();return CaptureGpuTemporalState();
    }
    // Owner-only immutable terminal receipt, also callable after poison/disposal; no GPU access.
    internal RenderGpuTemporalObservation CaptureGpuTemporalState()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        return new(_pendingGpuFrames.Count,_scheduledTemporalValid?_scheduledHistoryFrames:_historyFrames,_historyFrames,
            _historyGeneration,TemporalBindingPrevious?.Tick,_completedTemporalBinding?.Tick,
            _scheduledTemporalValid?_scheduledMotionFrames:_motionFrames,_motionFrames,
            _gpuFrames.Sum(s=>s.GeometryReceipts.Values.Sum(b=>(long)b.Bytes)),_scheduledHistoryParity);
    }
    private void ClearScheduledTemporal()
    {
        _scheduledTemporalValid=false;_scheduledHistoryFrames=0;_scheduledMotionFrames=0;_scheduledHistoryParity=false;
        _scheduledMotionPrevious=null;_scheduledTemporalBinding=null;_scheduledAppearance=null;_scheduledAppearanceDetails=null;
        _scheduledTaaAppearanceIdentity=null;
        _scheduledTaaViews=null;
        _scheduledRigidMotion=null;
        _scheduledTransparentCamera=null;
    }
    private Dictionary<string,(NativeBuffer Read,NativeBuffer Write)> ScheduleTemporalFrame(
        RenderMotionFrame? motion,ForwardBinding binding,byte[]? appearance,Dictionary<string,AppearanceDetail>? appearanceDetails,
        byte[]? taaAppearanceIdentity,RenderViews? taaViews,RigidMotionFrame? rigidMotion,
        ForwardCamera camera)
    {
        long history=_scheduledTemporalValid?_scheduledHistoryFrames:_historyFrames;
        long motionFrames=_scheduledTemporalValid?_scheduledMotionFrames:_motionFrames;
        var result=new Dictionary<string,(NativeBuffer Read,NativeBuffer Write)>(StringComparer.Ordinal);
        if(!_usesMotion&&_colorHistories.Count==0&&!UsesTransparentTemporal)return result;
        foreach(var h in _colorHistories.Values)
        {
            (_pipelineBuffers[h.Resource],_pipelineBuffers[h.NextResource])=(_pipelineBuffers[h.NextResource],_pipelineBuffers[h.Resource]);
            result.Add(h.Id,(_pipelineBuffers[h.Resource],_pipelineBuffers[h.NextResource]));
        }
        _scheduledHistoryFrames=history+(_colorHistories.Count==0?0:1);_scheduledMotionFrames=motionFrames+(motion is null?0:1);
        if(_colorHistories.Count!=0)_scheduledHistoryParity=!_scheduledHistoryParity;
        _scheduledMotionPrevious=motion;_scheduledAppearance=appearance;_scheduledAppearanceDetails=appearanceDetails;
        _scheduledTaaAppearanceIdentity=taaAppearanceIdentity;
        _scheduledTaaViews=taaViews;
        _scheduledRigidMotion=rigidMotion;
        if(UsesTransparentTemporal)_scheduledTransparentCamera=camera;
        if(_usesMotion||_colorHistories.Count!=0)
            _scheduledTemporalBinding=new(binding.RunId,binding.BuildHash,binding.AssetHash,binding.Tick,binding.SimEpoch,binding.RenderEpoch);
        _scheduledTemporalValid=true;return result;
    }
    private void CommitScheduledHistories(Dictionary<string,(NativeBuffer Read,NativeBuffer Write)> histories,long frames)
    {
        if(histories.Count==0)return;
        foreach(var h in histories)_completedHistoryBuffers[h.Key]=h.Value;
        _historyValid=true;_historyFrames=frames;foreach(var receipt in _historyReceipts.Values){receipt.Valid=true;receipt.Frames++;}
        // The scheduling map may already point at a later accepted frame. Do not swap it here.
    }
    private void ResetFrameTemporalHistory(string reason,bool viewOnly=false,bool appearanceOnly=false,
        bool preserveTaa=false,bool taaOnly=false)
    {
        // With no selected history, an appearance change only resets unpreserved
        // motion and the transparent camera. If neither applies, draining the
        // previous frame would serialize an otherwise empty reset.
        if(RecordingLocalFrame&&appearanceOnly&&_colorHistories.Count!=0&&
            (preserveTaa||!_usesMotion)&&!UsesTransparentTemporal&&
            !_colorHistories.Values.Any(history=>ShouldResetColorHistory(history,viewOnly,appearanceOnly,preserveTaa,taaOnly)))
            return;

        void Reset()
        {
            if((appearanceOnly||taaOnly)&&_colorHistories.Count>0)
                ResetColorHistories(reason,viewOnly,appearanceOnly,preserveTaa,taaOnly);
            else if(viewOnly)ResetViewHistory(reason);
            else ResetTemporalHistory(reason);
        }
        if(_recordingGpuFrame is null){Reset();return;}
        var slot=_recordingGpuFrame;var command=_command;var fence=_fence;
        _recordingGpuFrame=null;_command=_baseCommandForFrames;_fence=_baseFenceForFrames;
        try
        {
            if(HasPendingGpuFrames)_temporalResetDrains++;
            DrainGpuFrames("temporal-reset");
            Reset();
        }
        finally{_recordingGpuFrame=slot;_command=command;_fence=fence;}
    }
}
