using System.Diagnostics;
namespace Engine.Gameplay.Development;

public sealed partial class DevelopmentServer
{
    private readonly bool deferInitialDiagnostics;
    private long gpuFrameSequence;
    private string? gpuConnection;
    private DevelopmentLogJournal? gpuLog;
    public DevGpuReply ExecuteGpu(DevRequest request)
    {
        Owner();var before=session.PreviewState();var clock=Stopwatch.StartNew();string? connection=null;DevGpuFrame? frame=null;int ticks=0;bool mutated=false,releaseConsumed=false;
        try
        {
            ValidateRequest(request);if(assets is not IDevGpuPresentationProvider provider)throw new GameException("DEV_GPU_UNSUPPORTED");
            if(request.Action is "gpuSubmit" or "gpuComplete" or "gpuRelease")
            {
                // Validate capacity/ticket identity before consuming an exact shared Release.
                if(request.Action=="gpuSubmit"&&OutstandingGpuFrames>=2&&request.GpuReleaseJson is null)throw new GameException("DEV_GPU_FRAME_CAPACITY");
                if(request.Action=="gpuComplete"&&(!gpuPendingFrames.TryPeek(out var oldest)||oldest.Submission.TicketId!=request.GpuFrameTicket))throw new GameException("DEV_GPU_TICKET_FIFO");
                if(request.GpuReleaseJson is{} asyncRelease){ConsumeGpuRelease(provider,asyncRelease);releaseConsumed=true;}
                return ExecuteGpuTicket(request,before,clock,releaseConsumed);
            }
            if(request.GpuReleaseJson is{} release){ConsumeGpuRelease(provider,release);releaseConsumed=true;}
            if(request.Action=="gpuConnect")
            {var options=request.GpuConnect!;if(options.ConsumerProcessId<=0||options.ConsumerProcessId==Environment.ProcessId||options.Width!=1920||options.Height!=1080)throw new GameException("DEV_GPU_CONNECT");connection=provider.ConnectGpu(options,session.Snapshot());gpuConnection=connection;gpuFrameSequence=0;}
            else if(request.Action=="gpuReplacePrepare")
            {
                if(provider is not IDevGpuConnectionReplacementProvider replacement)throw new GameException("DEV_GPU_REPLACEMENT_UNSUPPORTED");
                var options=request.GpuConnect!;
                if(options.ConsumerProcessId<=0||options.ConsumerProcessId==Environment.ProcessId||options.Width!=1920||options.Height!=1080)throw new GameException("DEV_GPU_CONNECT");
                connection=replacement.PrepareGpuReplacement(options,session.Snapshot());
            }
            else if(request.Action=="gpuReplaceCommit")
            {
                if(provider is not IDevGpuConnectionReplacementProvider replacement)throw new GameException("DEV_GPU_REPLACEMENT_UNSUPPORTED");
                replacement.CommitGpuReplacement(request.GpuToken!,request.GpuRetiredConnectionId!,session.Snapshot());
                gpuConnection=request.GpuToken;gpuFrameSequence=0;
            }
            else if(request.Action=="gpuReplaceRetire")
            {
                if(provider is not IDevGpuConnectionReplacementProvider replacement)throw new GameException("DEV_GPU_REPLACEMENT_UNSUPPORTED");
                replacement.RetireGpuReplacement(request.GpuRetiredConnectionId!);
            }
            else if(request.Action=="gpuReplaceCancel")
            {
                if(provider is not IDevGpuConnectionReplacementProvider replacement)throw new GameException("DEV_GPU_REPLACEMENT_UNSUPPORTED");
                replacement.CancelGpuReplacement(request.GpuToken!);
            }
            else if(request.Action=="gpuImported")provider.ConfirmGpuImport(request.GpuToken!);
            else if(request.Action=="gpuDisconnect"){provider.DisconnectGpu();gpuConnection=null;}
            else if(request.Action is "gpuPlay" or "gpuPause")
            {var prepared=session.PrepareCommand(request.Action=="gpuPlay"?"play":"pause");session.CommitPrepared(prepared);}
            else if(request.Action is "gpuFrame" or "gpuAdvance")
            {
                if(gpuConnection is null)throw new GameException("DEV_GPU_NOT_CONNECTED");
                DevPreparedPreview? prepared=request.Action=="gpuAdvance"?session.PreparePreviewTicks(request.TickCount!.Value):null;
                var view=prepared?.View??session.PreviewState();var scene=prepared?.Scene??session.Snapshot().State.RuntimeScene;
                var context=new DevPreviewCaptureContext(runId,generation,Environment.ProcessId,request.Sequence,gpuFrameSequence+1,build.BuildHash,source.SourceScopeSha256);
                mutated=true;frame=provider.CaptureGpu(context,view,scene);ValidateGpuFrame(frame,context,view);
                if(prepared is not null){session.CommitPreview(prepared);ticks=prepared.AdvancedTicks;}gpuFrameSequence++;mutated=false;
            }
            else throw new GameException("DEV_IPC_ACTION");
            clock.Stop();return SaveGpu(new(1,request.Sequence,runId,generation,Environment.ProcessId,"ok",null,build.BuildHash,source.SourceScopeSha256,before.GameStateSha256,session.PreviewState(),connection,frame,[new(request.Action,clock.Elapsed.TotalMilliseconds,"GPU shared image metadata; no image readback or CPU pixel transfer",ticks)],releaseConsumed){ConsumedReleaseJson=releaseConsumed?request.GpuReleaseJson:null});
        }
        catch(GameException error)when(!mutated)
        {clock.Stop();return SaveGpu(new(1,request.Sequence,runId,generation,Environment.ProcessId,"rejected",error.Code,build.BuildHash,source.SourceScopeSha256,before.GameStateSha256,session.PreviewState(),null,null,[new(request.Action,clock.Elapsed.TotalMilliseconds,"old simulation retained",0)],releaseConsumed){ConsumedReleaseJson=releaseConsumed?request.GpuReleaseJson:null});}
    }
    private DevGpuReply SaveGpu(DevGpuReply reply)
    {gpuLog??=new(Path.Combine(output,"gpu-metadata.ndjson"));metadataWriter.AppendJson(gpuLog,reply,DevelopmentJson.Default.DevGpuReply);if(reply.Status!="ok")gpuLog.Flush();return reply;}
    public static void ValidateGpuFrame(DevGpuFrame frame,DevPreviewCaptureContext context,DevPreviewState view)
    {
        var key=frame.Key;
        if(key.RunId!=context.RunId||key.RunnerGeneration!=context.RunnerGeneration||key.ProcessId!=context.ProcessId||key.RequestSequence!=context.RequestSequence||key.FrameSequence!=context.PreviewFrameSequence||key.Tick!=view.Game.Tick||key.PreviewStateSha256!=DevelopmentFormat.PreviewHash(view)||key.GameStateSha256!=view.GameStateSha256||key.BuildHash!=context.BuildHash||key.VisualManifestSha256!=view.VisualManifestSha256||key.CodeEpoch!=view.CodeEpoch||key.SimEpoch!=view.SimEpoch||key.RenderEpoch!=view.RenderEpoch||frame.ImageReadbackBytes!=0||frame.CpuImageTransferBytes!=0||frame.SharedFrameJson.Length>4096)throw new GameException("DEV_GPU_FRAME_BINDING");
    }
}
