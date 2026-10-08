using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

public sealed partial class DevelopmentPresentation : IDevGpuConnectionReplacementProvider
{
    private DevelopmentGpuRenderOwner? _replacementGpu;
    private bool _replacementImported;
    private SharedGpuConnection? _replacementConnection;
    private bool _replacementRetired;
    private long _replacementEpoch, _replacementCode, _replacementSim;
    private string? _replacementManifest, _replacementBranch;

    public string PrepareGpuReplacement(DevGpuConnect connect, DevSnapshot snapshot)
    {
        if(!_stagedGpuPending||_stagedRenderers is null||_gpuRenderer is null||_gpuConnection is null
            ||_replacementGpu is not null||_retiredGpuRenderer is not null)throw new GameException("DEV_GPU_REPLACEMENT_NOT_READY");
        ValidateSnapshot(snapshot); CacheVisual(snapshot.State.Visual,snapshot.State.RenderEpoch);
        if(_gpuConnection.ConsumerProcessId!=connect.ConsumerProcessId||_gpuConnection.Width!=connect.Width||_gpuConnection.Height!=connect.Height
            ||_gpuRenderer.SharedGpuProducerObservation().OutstandingSlots!=0)throw new GameException("DEV_GPU_REPLACEMENT_RELEASE_REQUIRED");
        DevelopmentGpuRenderOwner? next=null;
        try
        {
            next=DevelopmentGpuRenderOwner.TakeCandidate(_stagedRenderers,1,GpuRenderHost,GpuFrameCapacity);
            if(next.HasColorHistory||next.InspectRenderMotion() is not null)next.ResetTemporalHistory("pipeline-candidate");
            var connection=next.ConfigureGpuSharing(connect.ConsumerProcessId,(uint)connect.Width,(uint)connect.Height);
            _replacementGpu=next;_replacementConnection=connection;_replacementImported=false;
            _replacementEpoch=snapshot.State.RenderEpoch;_replacementManifest=snapshot.State.Visual.ManifestSha256;
            _replacementCode=snapshot.State.CodeEpoch;_replacementSim=snapshot.State.SimEpoch;_replacementBranch=snapshot.State.BranchId;
            return JsonSerializer.Serialize(connection,DevelopmentGpuNativeJson.Default.SharedGpuConnection);
        }
        catch
        {
            if(next is not null)
            {if(next.IsThreaded)next.Dispose(next.SharedGpuProducerObservation().ConnectionId);else _stagedRenderers.RejectCandidate(1,next.SharedGpuProducerObservation().ConnectionId);}
            _stagedGpuPending=false;_stagedRenderers.Dispose();throw;
        }
    }
    public void CommitGpuReplacement(string connectionId,string retiredConnectionId,DevSnapshot snapshot)
    {
        if(_replacementGpu is null||_replacementConnection is null||_gpuRenderer is null||_gpuConnection is null
            ||connectionId!=_replacementConnection.Id.ToString("D")||retiredConnectionId!=_gpuConnection.Id.ToString("D"))throw new GameException("DEV_GPU_REPLACEMENT_ID");
        if(snapshot.State.RenderEpoch!=_replacementEpoch||snapshot.State.Visual.ManifestSha256!=_replacementManifest
            ||snapshot.State.CodeEpoch!=_replacementCode||snapshot.State.SimEpoch!=_replacementSim||snapshot.State.BranchId!=_replacementBranch)
            throw new GameException("DEV_GPU_REPLACEMENT_STALE");
        if(!_replacementImported)throw new GameException("GPU_SHARED_IMPORT_ACK_REQUIRED");
        if(_gpuRenderer.SharedGpuProducerObservation().OutstandingSlots!=0)throw new GameException("DEV_GPU_REPLACEMENT_RELEASE_REQUIRED");
        if(!_replacementGpu.IsThreaded)_stagedRenderers!.AcceptCandidate(1);
        _retiredGpuRenderer=_gpuRenderer;_retiredGpuConnection=_gpuConnection.Id;_retiredGpuEpoch=_gpuEpoch;
        _replacementRetired=true;
        _gpuRenderer=_replacementGpu;_gpuConnection=_replacementConnection;_gpuEpoch=snapshot.State.RenderEpoch;
        _gpuHistoryBranch=snapshot.State.BranchId;_gpuHistorySimEpoch=snapshot.State.SimEpoch;_gpuHistoryTick=snapshot.State.Game.State.Tick;
        _replacementGpu=null;_replacementConnection=null;_stagedGpuPending=false;
    }
    public void RetireGpuReplacement(string retiredConnectionId)
    {
        if(_retiredGpuRenderer is null||_retiredGpuConnection is not{} old||retiredConnectionId!=old.ToString("D"))throw new GameException("DEV_GPU_REPLACEMENT_RETIRE_ID");
        if(_retiredGpuRenderer.IsThreaded)Retire(_retiredGpuRenderer,_retiredGpuEpoch,"gpu-replacement-retired",old);
        else _stagedRenderers!.CommitRetire(1,_retiredGpuRenderer.Inline,old);
        _retiredGpuRenderer=null;_retiredGpuConnection=null;_replacementRetired=false;CollectBackgroundRetirements();
    }
    public void CancelGpuReplacement(string connectionId)
    {
        if(_replacementGpu is null||_replacementConnection is null||connectionId!=_replacementConnection.Id.ToString("D"))throw new GameException("DEV_GPU_REPLACEMENT_ID");
        if(_replacementGpu.IsThreaded)Retire(_replacementGpu,_replacementEpoch,"gpu-replacement-cancelled",_replacementConnection.Id);
        else _stagedRenderers!.RejectCandidate(1,_replacementConnection.Id);
        _replacementGpu=null;_replacementConnection=null;_stagedGpuPending=false;
        _stagedRenderers!.Dispose();CollectBackgroundRetirements();
    }
}
