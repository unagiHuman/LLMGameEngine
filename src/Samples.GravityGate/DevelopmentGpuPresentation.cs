using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
namespace Samples.GravityGate;

public sealed partial class DevelopmentPresentation : IDevGpuPresentationProvider
{
    private ForwardRenderer? _gpuRenderer;
    private SharedGpuConnection? _gpuConnection;
    private long _gpuEpoch;
    private string? _gpuHistoryBranch;private long _gpuHistorySimEpoch,_gpuHistoryTick;
    public string ConnectGpu(DevGpuConnect connect,DevSnapshot snapshot)
    {
        if(_replacementGpu is not null||_replacementRetired)throw new GameException("DEV_GPU_REPLACEMENT_ACK_REQUIRED");
        DisconnectGpu();if(!_stagedGpuPending)RecoverFailedStagedGpuProducer();ValidateSnapshot(snapshot);CacheVisual(snapshot.State.Visual,snapshot.State.RenderEpoch);
        ForwardRenderer? candidate=null;
        bool staged=_stagedGpuPending&&_stagedRenderers is not null;
        try
        {
            var asset=snapshot.State.Visual.Assets.Single(a=>a.Kind=="forward-fragment");var paths=_paths with{InitialForwardFragmentPayload=Convert.FromBase64String(asset.PayloadBase64),InitialForwardFragmentSourceSha256=asset.SourceSha256};
            candidate=staged?_stagedRenderers!.TakeCandidate(1):_pipelinePackage?.CreateGpuPresentationRenderer()??new ForwardRenderer(paths,null,null,null,true);
            if(staged&&(candidate.HasColorHistory||candidate.InspectRenderMotion() is not null))candidate.ResetTemporalHistory("pipeline-candidate");
            var connection=candidate.ConfigureGpuSharing(connect.ConsumerProcessId,(uint)connect.Width,(uint)connect.Height);
            if(staged)
            {
                if(_retiredGpuRenderer is{} previous)_stagedRenderers!.CommitRetire(1,previous,_retiredGpuConnection);
                else throw new GameException("DEV_STAGED_GPU_PREVIOUS_MISSING");
                _retiredGpuRenderer=null;_retiredGpuConnection=null;_stagedGpuPending=false;
            }
            _gpuRenderer=candidate;_gpuConnection=connection;_gpuEpoch=snapshot.State.RenderEpoch;_gpuHistoryBranch=snapshot.State.BranchId;_gpuHistorySimEpoch=snapshot.State.SimEpoch;_gpuHistoryTick=snapshot.State.Game.State.Tick;
            return JsonSerializer.Serialize(connection,DevelopmentGpuNativeJson.Default.SharedGpuConnection);
        }
        catch
        {
            if(staged&&_stagedGpuPending)
            {
                _stagedGpuPending=false;
                try{_stagedRenderers!.RejectCandidate(1);}finally{_stagedRenderers!.Dispose();}
                RecoverFailedStagedGpuProducer();
            }
            else candidate?.Dispose();
            throw;
        }
    }
    private void RecoverFailedStagedGpuProducer()
    {
        if(_replacementRetired)throw new GameException("DEV_GPU_REPLACEMENT_ACK_REQUIRED");
        if(_retiredGpuRenderer is not{} previous)return;
        var sharing=previous.SharedGpuProducerObservation();
        if(_retiredGpuConnection is not{} connection||sharing.ConnectionId!=connection||sharing.OutstandingSlots!=0)
            throw new GameException("GPU_SHARED_RETIRE_ACK_REQUIRED");
        Retire(previous,_gpuEpoch,"gpu-background-setup-rejected");
        _retiredGpuRenderer=null;_retiredGpuConnection=null;
        File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-producer-handles-"+_retirements.Count.ToString("D4")+".json"),JsonSerializer.Serialize(previous.SharedGpuProducerObservation(),DevelopmentGpuNativeJson.Default.SharedGpuProducerObservation),DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-display-dispose-"+_retirements.Count.ToString("D4")+".json"),JsonSerializer.Serialize(previous.DevelopmentObservation(),ForwardReloadJson.Default.ForwardReloadObservation),DevelopmentFormat.Utf8);
    }
    public void ConfirmGpuImport(string connectionId)
    {if(!Guid.TryParseExact(connectionId,"D",out var id))throw new GameException("DEV_GPU_IMPORT_ID");if(_replacementGpu is{} pending&&_replacementConnection?.Id==id){pending.ConnectionImported(id);_replacementImported=true;return;}if(_gpuRenderer is null||_gpuConnection is null)throw new GameException("DEV_GPU_NOT_CONNECTED");if(id!=_gpuConnection.Id)throw new GameException("DEV_GPU_IMPORT_ID");_gpuRenderer.ConnectionImported(id);}
    public void ReleaseGpuFrame(string releaseJson)
    {
        var release=JsonSerializer.Deserialize(releaseJson,DevelopmentGpuNativeJson.Default.SharedGpuRelease)??throw new GameException("DEV_GPU_RELEASE");
        try{(_gpuRenderer??throw new GameException("DEV_GPU_NOT_CONNECTED")).AcknowledgeSharedGpuRelease(release);}catch(RenderContractException error){throw new GameException(error.Code);}
    }
    public DevGpuFrame CaptureGpu(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene)
    {
        if(_gpuRenderer is null||_gpuConnection is null||_gpuEpoch!=view.RenderEpoch||_cachedVisualHash!=view.VisualManifestSha256||context.ProcessId!=Environment.ProcessId||scene.SceneSha256!=view.Game.SceneSha256||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game)))throw new GameException("DEV_GPU_VIEW_BINDING");
        string canonical=DevelopmentFormat.PreviewBindingCanonical(view),hash=DevelopmentFormat.PreviewHash(view);
        var binding=new ForwardBinding(context.RunId,context.BuildHash,canonical,hash,view.VisualManifestSha256,checked((int)view.Game.Tick),checked((uint)view.SimEpoch),checked((uint)view.RenderEpoch));
        var input=Input(view.Game,scene,view.GoalThresholdRaw,binding);
        if(_gpuRenderer.HasColorHistory&&(_gpuHistoryBranch!=view.BranchId||_gpuHistorySimEpoch!=view.SimEpoch||view.Game.Tick<_gpuHistoryTick))_gpuRenderer.ResetColorHistory("simulation-discontinuity");
        _gpuHistoryBranch=view.BranchId;_gpuHistorySimEpoch=view.SimEpoch;_gpuHistoryTick=view.Game.Tick;
        UpdateWaterTime(_gpuRenderer,input);var shared=_gpuRenderer.DrawSharedGpuFrame(input,context.PreviewFrameSequence);
        var readback=_gpuRenderer.LastReadbackObservation()??throw new GameException("DEV_GPU_READBACK_OBSERVATION");
        if(readback.HostMappedBytes!=0||readback.Copies.Length!=0)throw new GameException("DEV_GPU_PIXEL_TRANSFER");
        var key=new DevGpuFrameKey(context.RunId,context.RunnerGeneration,context.ProcessId,context.RequestSequence,context.PreviewFrameSequence,view.Game.Tick,hash,view.GameStateSha256,context.BuildHash,view.VisualManifestSha256,view.CodeEpoch,view.SimEpoch,view.RenderEpoch);
        return new(key,JsonSerializer.Serialize(shared,DevelopmentGpuNativeJson.Default.SharedGpuFrame),0,0);
    }
    public void DisconnectGpu()
    {
        if(_replacementGpu is not null||_replacementRetired)throw new GameException("DEV_GPU_REPLACEMENT_ACK_REQUIRED");
        if(_gpuRenderer is null)return;
        var renderer=_gpuRenderer;_gpuRenderer=null;_gpuConnection=null;
        if(_stagedGpuPending)
        {
            if(_retiredGpuRenderer is not null)throw new GameException("DEV_STAGED_GPU_RETIREMENT_BUSY");
            _retiredGpuRenderer=renderer;_retiredGpuConnection=renderer.SharedGpuProducerObservation().ConnectionId;return;
        }
        Retire(renderer,_gpuEpoch,"gpu-display-disconnect");
        File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-producer-handles-"+_retirements.Count.ToString("D4")+".json"),JsonSerializer.Serialize(renderer.SharedGpuProducerObservation(),DevelopmentGpuNativeJson.Default.SharedGpuProducerObservation),DevelopmentFormat.Utf8);
        Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-display-dispose-"+_retirements.Count.ToString("D4")+".json"),JsonSerializer.Serialize(renderer.DevelopmentObservation(),ForwardReloadJson.Default.ForwardReloadObservation),DevelopmentFormat.Utf8);
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(SharedGpuProducerObservation))]
[JsonSerializable(typeof(SharedGpuConnection))]
[JsonSerializable(typeof(SharedGpuFrame))]
[JsonSerializable(typeof(SharedGpuRelease))]
public partial class DevelopmentGpuNativeJson:JsonSerializerContext;
