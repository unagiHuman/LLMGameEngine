using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
namespace Samples.GravityGate;

public sealed partial class DevelopmentPresentation : IDevAsyncGpuPresentationProvider
{
    private DevelopmentGpuRenderOwner? _gpuRenderer;
    private readonly bool _renderThreadGpu = Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_RENDER_THREAD") == "1";
    private readonly bool _asyncGpu = Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_ASYNC_GPU") == "1"
        && Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_RENDER_THREAD") == "1";
    public int GpuFrameCapacity=>_asyncGpu?2:1;
    private RenderThreadHost? _gpuRenderHost;
    private readonly List<(DevelopmentGpuRenderOwner Owner,long Epoch,string Reason)> _gpuUnrecoveredOwners = [];
    private RenderThreadHost? GpuRenderHost => _renderThreadGpu ? _gpuRenderHost ??= new() : null;
    private SharedGpuConnection? _gpuConnection;
    private long _gpuEpoch;
    private string? _gpuHistoryBranch;private long _gpuHistorySimEpoch,_gpuHistoryTick;
    public string ConnectGpu(DevGpuConnect connect,DevSnapshot snapshot)
    {
        if(_replacementGpu is not null||_replacementRetired)throw new GameException("DEV_GPU_REPLACEMENT_ACK_REQUIRED");
        DisconnectGpu();if(!_stagedGpuPending)RecoverFailedStagedGpuProducer();ValidateSnapshot(snapshot);CacheVisual(snapshot.State.Visual,snapshot.State.RenderEpoch);
        DevelopmentGpuRenderOwner? candidate=null;
        bool staged=_stagedGpuPending&&_stagedRenderers is not null;
        try
        {
            var asset=snapshot.State.Visual.Assets.Single(a=>a.Kind=="forward-fragment");var paths=_paths with{InitialForwardFragmentPayload=Convert.FromBase64String(asset.PayloadBase64),InitialForwardFragmentSourceSha256=asset.SourceSha256};
            candidate=staged?DevelopmentGpuRenderOwner.TakeCandidate(_stagedRenderers!,1,GpuRenderHost,GpuFrameCapacity)
                :DevelopmentGpuRenderOwner.Create(GpuRenderHost,_pipelinePackage,paths,Path.Combine(_evidenceDirectory,"driver-cache"),GpuFrameCapacity);
            if(staged&&(candidate.HasColorHistory||candidate.InspectRenderMotion() is not null))candidate.ResetTemporalHistory("pipeline-candidate");
            var connection=candidate.ConfigureGpuSharing(connect.ConsumerProcessId,(uint)connect.Width,(uint)connect.Height);
            if(staged)
            {
                if(_retiredGpuRenderer is{} previous)
                {
                    if(previous.IsThreaded)Retire(previous,_retiredGpuEpoch,"gpu-background-replaced",_retiredGpuConnection);
                    else _stagedRenderers!.CommitRetire(1,previous.Inline,_retiredGpuConnection);
                }
                else throw new GameException("DEV_STAGED_GPU_PREVIOUS_MISSING");
                _retiredGpuRenderer=null;_retiredGpuConnection=null;_stagedGpuPending=false;
            }
            _gpuRenderer=candidate;_gpuConnection=connection;_gpuEpoch=snapshot.State.RenderEpoch;_gpuHistoryBranch=snapshot.State.BranchId;_gpuHistorySimEpoch=snapshot.State.SimEpoch;_gpuHistoryTick=snapshot.State.Game.State.Tick;
            WriteGpuRenderThreadObservation();
            return JsonSerializer.Serialize(connection,DevelopmentGpuNativeJson.Default.SharedGpuConnection);
        }
        catch
        {
            if(staged&&_stagedGpuPending)
            {
                _stagedGpuPending=false;
                try{if(candidate?.IsThreaded==true)candidate.Dispose();else _stagedRenderers!.RejectCandidate(1);}finally{_stagedRenderers!.Dispose();}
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
        Retire(previous,_retiredGpuEpoch,"gpu-background-setup-rejected",connection);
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
        var(input,hash)=PrepareGpuInput(context,view,scene);
        UpdateWaterTime(_gpuRenderer!,input);var shared=_gpuRenderer!.DrawSharedGpuFrame(input,context.PreviewFrameSequence);AcceptGpuInput(view);
        return CompleteGpuFrame(context,view,hash,shared,_gpuRenderer.LastReadbackObservation());
    }
    private (ForwardFrameInput Input,string Hash) PrepareGpuInput(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene)
    {
        if(_gpuRenderer is null||_gpuConnection is null||_gpuEpoch!=view.RenderEpoch||_cachedVisualHash!=view.VisualManifestSha256||context.ProcessId!=Environment.ProcessId||scene.SceneSha256!=view.Game.SceneSha256||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game)))throw new GameException("DEV_GPU_VIEW_BINDING");
        string canonical=DevelopmentFormat.PreviewBindingCanonical(view),hash=DevelopmentFormat.PreviewHash(view);
        var binding=new ForwardBinding(context.RunId,context.BuildHash,canonical,hash,view.VisualManifestSha256,checked((int)view.Game.Tick),checked((uint)view.SimEpoch),checked((uint)view.RenderEpoch));
        var input=Input(view.Game,scene,view.GoalThresholdRaw,binding);
        if(_gpuRenderer.HasColorHistory&&(_gpuHistoryBranch!=view.BranchId||_gpuHistorySimEpoch!=view.SimEpoch||view.Game.Tick<_gpuHistoryTick))_gpuRenderer.ResetColorHistory("simulation-discontinuity");
        return(input,hash);
    }
    private void AcceptGpuInput(DevPreviewState view)
    {_gpuHistoryBranch=view.BranchId;_gpuHistorySimEpoch=view.SimEpoch;_gpuHistoryTick=view.Game.Tick;}
    private DevGpuFrame CompleteGpuFrame(DevPreviewCaptureContext context,DevPreviewState view,string hash,SharedGpuFrame shared,ForwardReadbackObservation? observation)
    {
        var readback=observation??throw new GameException("DEV_GPU_READBACK_OBSERVATION");
        if(readback.HostMappedBytes!=0||readback.Copies.Length!=0)throw new GameException("DEV_GPU_PIXEL_TRANSFER");
        var key=new DevGpuFrameKey(context.RunId,context.RunnerGeneration,context.ProcessId,context.RequestSequence,context.PreviewFrameSequence,view.Game.Tick,hash,view.GameStateSha256,context.BuildHash,view.VisualManifestSha256,view.CodeEpoch,view.SimEpoch,view.RenderEpoch);
        return new(key,JsonSerializer.Serialize(shared,DevelopmentGpuNativeJson.Default.SharedGpuFrame),0,0);
    }
    public bool TrySubmitGpu(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene,out IDevGpuFrameTicket? ticket)
    {
        if(!_asyncGpu)throw new GameException("DEV_GPU_ASYNC_UNSUPPORTED");
        var(input,hash)=PrepareGpuInput(context,view,scene);
        var updates=WaterFrameParameters(_gpuRenderer!,input);
        if(!_gpuRenderer!.TrySubmit(input,context.PreviewFrameSequence,updates,out var completion)){ticket=null;return false;}
        if(_waterConfiguration is not null)_gpuWaterTimeReceipts.GetValue(_gpuRenderer,_=>new()).Tick=input.Binding.Tick;
        AcceptGpuInput(view);
        ticket=new GpuFrameTicket(this,context,view,hash,completion!);return true;
    }
    private sealed class GpuFrameTicket(DevelopmentPresentation presentation,DevPreviewCaptureContext context,DevPreviewState view,string hash,Task<RenderFrameCompletion> completion):IDevGpuFrameTicket
    {
        public bool IsCompleted=>completion.IsCompleted;
        public DevGpuFrame Complete()
        {var result=completion.GetAwaiter().GetResult();return presentation.CompleteGpuFrame(context,view,hash,result.Frame,result.Readback) with
            {Execution=new(result.EnqueuedTicks,result.StartedTicks,result.CompletedTicks,System.Diagnostics.Stopwatch.Frequency,result.ParameterUpdateCount)};}
    }
    public void DisconnectGpu()
    {
        if(_replacementGpu is not null||_replacementRetired)throw new GameException("DEV_GPU_REPLACEMENT_ACK_REQUIRED");
        if(_gpuRenderer is null)return;
        var renderer=_gpuRenderer;var connection=_gpuConnection;_gpuRenderer=null;_gpuConnection=null;
        if(_stagedGpuPending)
        {
            if(_retiredGpuRenderer is not null)throw new GameException("DEV_STAGED_GPU_RETIREMENT_BUSY");
            _retiredGpuRenderer=renderer;_retiredGpuConnection=renderer.SharedGpuProducerObservation().ConnectionId;_retiredGpuEpoch=_gpuEpoch;return;
        }
        Retire(renderer,_gpuEpoch,"gpu-display-disconnect",connection?.Id);
        Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-display-dispose-"+_retirements.Count.ToString("D4")+".json"),JsonSerializer.Serialize(renderer.DevelopmentObservation(),ForwardReloadJson.Default.ForwardReloadObservation),DevelopmentFormat.Utf8);
    }
    private void Retire(DevelopmentGpuRenderOwner renderer,long epoch,string reason,Guid? retiredConnection=null)
    {
        DevelopmentGpuFrameOwnerObservation? frames=null;
        if(_asyncGpu&&renderer.IsThreaded)
        {
            try{frames=new(renderer.InspectGpuInFlight(),renderer.InspectGpuTemporal(),null);}
            catch(Exception error){frames=new(null,null,error.Message);} // Inspection cannot suppress strict disposal.
        }
        try{renderer.Dispose(retiredConnection);}
        catch{if(renderer.IsThreaded&&_gpuUnrecoveredOwners.Count<8&&!_gpuUnrecoveredOwners.Any(e=>ReferenceEquals(e.Owner,renderer)))_gpuUnrecoveredOwners.Add((renderer,epoch,reason));throw;}
        var observation=renderer.DevelopmentObservation();
        _retirements.Add(new(Environment.ProcessId,epoch,reason,renderer.Resources(),observation.DeviceWaitIdleResult,observation.DeviceDestroyed));
        Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"renderer-retirements.json"),JsonSerializer.Serialize(_retirements.ToArray(),DevelopmentReadbackJson.Default.DevelopmentRendererRetirementArray)+"\n",DevelopmentFormat.Utf8);
        if(reason.StartsWith("gpu-",StringComparison.Ordinal))
            File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-producer-handles-"+_retirements.Count.ToString("D4")+".json"),JsonSerializer.Serialize(renderer.SharedGpuProducerObservation(),DevelopmentGpuNativeJson.Default.SharedGpuProducerObservation),DevelopmentFormat.Utf8);
        if(frames is not null)File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-frame-owner-"+_retirements.Count.ToString("D4")+".json"),
            JsonSerializer.Serialize(frames,DevelopmentGpuNativeJson.Default.DevelopmentGpuFrameOwnerObservation),DevelopmentFormat.Utf8);
    }
    private void WriteGpuRenderThreadObservation()
    {
        if(_gpuRenderHost is null)return;
        Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-render-thread.json"),
            JsonSerializer.Serialize(new DevelopmentGpuThreadObservation(Environment.ProcessId,Environment.CurrentManagedThreadId,
                "dedicated-gpu-owner",_gpuRenderHost.Inspect()),DevelopmentGpuNativeJson.Default.DevelopmentGpuThreadObservation)+"\n",DevelopmentFormat.Utf8);
    }
    private void DisposeGpuRenderThread()
    {
        if(_gpuRenderHost is null)return;
        try{_gpuRenderHost.Dispose();}
        finally
        {
            WriteGpuRenderThreadObservation();
            if(_gpuUnrecoveredOwners.Count>0)
            {
                var observations=_gpuUnrecoveredOwners.Select(e=>
                {
                    try{return new DevelopmentGpuUnrecoveredOwnerObservation(e.Epoch,e.Reason,e.Owner.Resources(),e.Owner.SharedGpuProducerObservation(),null);}
                    catch(Exception error){return new DevelopmentGpuUnrecoveredOwnerObservation(e.Epoch,e.Reason,null,null,error.Message);}
                }).ToArray();
                File.WriteAllText(Path.Combine(_evidenceDirectory,"gpu-unrecovered-owners.json"),
                    JsonSerializer.Serialize(observations,DevelopmentGpuNativeJson.Default.DevelopmentGpuUnrecoveredOwnerObservationArray)+"\n",DevelopmentFormat.Utf8);
            }
        }
    }
}
public sealed record DevelopmentGpuThreadObservation(int ProcessId,int CallerThreadId,string Mode,RenderThreadHostObservation Host);
public sealed record DevelopmentGpuUnrecoveredOwnerObservation(long RenderEpoch,string Reason,ForwardNativeResources? Resources,SharedGpuProducerObservation? Sharing,string? Failure);
public sealed record DevelopmentGpuFrameOwnerObservation(RenderGpuInFlightObservation? Gpu,RenderGpuTemporalObservation? Temporal,string? Failure);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(SharedGpuProducerObservation))]
[JsonSerializable(typeof(SharedGpuConnection))]
[JsonSerializable(typeof(SharedGpuFrame))]
[JsonSerializable(typeof(SharedGpuRelease))]
[JsonSerializable(typeof(DevelopmentGpuThreadObservation))]
[JsonSerializable(typeof(DevelopmentGpuUnrecoveredOwnerObservation[]))]
[JsonSerializable(typeof(DevelopmentGpuFrameOwnerObservation))]
public partial class DevelopmentGpuNativeJson:JsonSerializerContext;
