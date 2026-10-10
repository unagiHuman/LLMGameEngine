using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
namespace Engine.DebugConsole;

internal sealed partial class DevelopmentClient
{
    private readonly bool gpuDisplay;
    private long gpuSequence;
    private DevelopmentLogJournal? gpuReceipts;
    internal DevGpuReply? GpuReply {get;private set;}
    private readonly Queue<string> gpuReleases=[];
    private sealed record ClientGpuSubmission(DevGpuSubmission Submission,DevPreviewState View);
    private readonly Queue<ClientGpuSubmission> gpuSubmissions=[];
    private readonly HashSet<long> gpuCompletedAwaitingRelease=[];
    private DevPreviewState? scheduledGpuView;
    private long lastGpuTicket;
    internal string? PendingGpuRelease
    {
        get=>gpuReleases.TryPeek(out var release)?release:null;
        set{if(value is null)throw new GameException("DEV_GPU_RELEASE_CLEAR_WITHOUT_RECEIPT");if(gpuReleases.Count>=2||gpuReleases.Contains(value))throw new GameException("DEV_GPU_RELEASE_CAPACITY");gpuReleases.Enqueue(value);}
    }
    internal bool AsyncGpuFrames=>gpuDisplay&&Accepted.Capabilities.AsyncGpuFrameCapacity==2;
    internal int PendingGpuFrames=>gpuSubmissions.Count;
    internal int OutstandingGpuFrames=>gpuSubmissions.Count+gpuCompletedAwaitingRelease.Count;
    internal int PeakOutstandingGpuFrames{get;private set;}
    internal DevPreviewState ScheduledView=>scheduledGpuView??CurrentView;
    internal async Task FlushGpuReleases()
    {while(PendingGpuRelease is not null)await GpuCommand("gpuRelease");}
    internal Task<DevGpuReply> SubmitGpuFrame(int ticks)=>GpuCommand("gpuSubmit",ticks);
    internal Task<DevGpuReply> CompleteGpuFrame(bool wait)
        =>GpuCommand("gpuComplete",ticket:gpuSubmissions.TryPeek(out var oldest)?oldest.Submission.TicketId:throw new GameException("DEV_GPU_TICKET_FIFO"),wait:wait);
    internal long GpuMetadataBytes {get;private set;}
    internal int GpuReplies {get;private set;}
    internal bool GpuDisplay=>gpuDisplay;
    internal bool HasGpuConnection{get;private set;}
    internal async Task<DevGpuReply> GpuCommand(string action,int? ticks=null,DevGpuConnect? connect=null,string? token=null,string? retiredConnection=null,long? ticket=null,bool? wait=null)
    {
        if(disconnected||child.HasExited)throw new GameException("DEV_CONSOLE_DISCONNECTED");
        if(Interlocked.CompareExchange(ref inFlight,1,0)!=0)throw new GameException("DEV_CONSOLE_BUSY");
        string? rejected=null;DevGpuReply? acceptedReply=null;
        try
        {
            var before=ScheduledView;int next=checked(++sequence);
            string? release=action is "gpuFrame" or "gpuAdvance" or "gpuDisconnect" or "gpuReplacePrepare" or "gpuSubmit" or "gpuComplete" or "gpuRelease"?PendingGpuRelease:null;
            var request=new DevRequest(1,next,RunId,Generation,action,TickCount:ticks,GpuConnect:connect,GpuToken:token,GpuReleaseJson:release,GpuRetiredConnectionId:retiredConnection,GpuFrameTicket:ticket,GpuWaitForCompletion:wait);
            var bytes=requestWriter.StageJsonLine(request,DevelopmentJson.Default.DevRequest,65536,"DEV_GPU_REQUEST_BOUNDS");
            try{await child.StandardInput.BaseStream.WriteAsync(bytes);await child.StandardInput.BaseStream.FlushAsync();}
            finally{requestWriter.ReleaseStagedJson();}
            var metadata=await reader.ReadJson().WaitAsync(TimeSpan.FromSeconds(30));if(metadata.Length>65536)throw new GameException("DEV_GPU_REPLY_BOUNDS");
            var reply=DevelopmentFormat.Parse(metadata,DevelopmentJson.Default.DevGpuReply);var view=reply.View;
            if(reply.SchemaVersion!=1||reply.Sequence!=next||reply.RunId!=RunId||reply.RunnerGeneration!=Generation||reply.ProcessId!=ProcessId||reply.BuildHash!=buildHash||reply.SourceScopeSha256!=sourceHash||reply.BeforeGameStateSha256!=before.GameStateSha256||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game))||view.Game.GameId!=before.Game.GameId||view.Game.LogicId!=before.Game.LogicId||view.Game.PhysicsContract!=before.Game.PhysicsContract||view.Game.InputTapeSha256!=before.Game.InputTapeSha256||view.Game.BindingSha256!=before.Game.BindingSha256||view.CodeEpoch!=before.CodeEpoch||view.SimEpoch!=before.SimEpoch||view.RenderEpoch!=before.RenderEpoch||view.ActiveCodeSha256!=before.ActiveCodeSha256||view.VisualManifestSha256!=before.VisualManifestSha256||view.DataRevision<before.DataRevision||view.DataRevision>10000||reply.Status is not("ok" or "rejected")||reply.Timings.Length!=1)throw new GameException("DEV_GPU_REPLY_BINDING");
            int advanced=reply.Timings[0].ActualAdvancedTicks??0;
            if(view.Game.Tick-before.Game.Tick!=advanced||advanced<0||action is("gpuAdvance" or "gpuSubmit")&&advanced>ticks||action is not("gpuAdvance" or "gpuSubmit")&&advanced!=0)throw new GameException("DEV_GPU_REPLY_TICKS");
            if(reply.Status=="rejected"&&view!=before)throw new GameException("DEV_GPU_REJECTION_STATE");
            if(reply.Frame is{} frame)
            {
                DevelopmentServer.ValidateGpuFrame(frame,new(RunId,Generation,ProcessId,next,gpuSequence+1,buildHash,sourceHash),view);gpuSequence++;
            }
            if(reply.ConnectionJson is not null){if(action is not("gpuConnect" or "gpuReplacePrepare")||reply.ConnectionJson.Length>8192)throw new GameException("DEV_GPU_CONNECTION_REPLY");if(action=="gpuConnect")gpuSequence=0;}
            if(action=="gpuReplaceCommit"&&reply.Status=="ok")gpuSequence=0;
            gpuReceipts??=new(Path.Combine(output,"gpu-replies.ndjson"));gpuReceipts.Append(metadata);GpuMetadataBytes+=metadata.Length+1;GpuReplies++;
            if(reply.ReleaseConsumed&&release is null||reply.Status=="ok"&&release is not null&&!reply.ReleaseConsumed
                ||reply.ConsumedReleaseJson!=(reply.ReleaseConsumed?release:null))throw new GameException("DEV_GPU_RELEASE_RECEIPT");
            if(reply.ReleaseConsumed)
            {
                if(gpuReleases.Dequeue()!=release)throw new GameException("DEV_GPU_RELEASE_RECEIPT");
                using var released=JsonDocument.Parse(release!);gpuCompletedAwaitingRelease.Remove(released.RootElement.GetProperty("sequence").GetInt64());
            }
            if(reply.Status!="ok")rejected=reply.Code??"DEV_GPU_REJECTED";else
            {
                if(action=="gpuConnect")HasGpuConnection=true;
                if(action=="gpuDisconnect")HasGpuConnection=false;
                scheduledGpuView=view;
                if(action=="gpuSubmit")
                {
                    var submitted=reply.Submission??throw new GameException("DEV_GPU_SUBMISSION_MISSING");
                    if(submitted.TicketId<=lastGpuTicket||submitted.SubmitSequence!=next||submitted.FrameSequence!=gpuSequence+1
                        ||submitted.AdvancedTicks!=advanced||submitted.SubmittedAtTicks<=0||submitted.Frequency!=Stopwatch.Frequency
                        ||reply.Completion is not null||reply.Frame is not null)throw new GameException("DEV_GPU_SUBMISSION_BINDING");
                    lastGpuTicket=submitted.TicketId;gpuSequence++;gpuSubmissions.Enqueue(new(submitted,view));
                }
                else if(action=="gpuComplete")
                {
                    if(!gpuSubmissions.TryPeek(out var oldest)||oldest.Submission.TicketId!=ticket||reply.Submission is not null||reply.Frame is not null)throw new GameException("DEV_GPU_TICKET_FIFO");
                    if(reply.Completion is{} completed)
                    {
                        if(completed.Submission!=oldest.Submission||completed.View!=oldest.View||completed.CompletedAtTicks<oldest.Submission.SubmittedAtTicks)
                            throw new GameException("DEV_GPU_COMPLETION_BINDING");
                        DevelopmentServer.ValidateGpuFrame(completed.Frame,new(RunId,Generation,ProcessId,oldest.Submission.SubmitSequence,oldest.Submission.FrameSequence,buildHash,sourceHash),completed.View);
                        var execution=completed.Frame.Execution??throw new GameException("DEV_GPU_EXECUTION_TIMING_MISSING");
                        if(execution.EnqueuedTicks<oldest.Submission.SubmittedAtTicks||execution.StartedTicks<execution.EnqueuedTicks
                            ||execution.CompletedTicks<execution.StartedTicks||execution.CompletedTicks>completed.CompletedAtTicks
                            ||execution.Frequency!=Stopwatch.Frequency||execution.ParameterUpdates is <0 or >128)
                            throw new GameException("DEV_GPU_EXECUTION_TIMING");
                        gpuSubmissions.Dequeue();if(!gpuCompletedAwaitingRelease.Add(completed.Frame.Key.FrameSequence))throw new GameException("DEV_GPU_DUPLICATE_COMPLETION");
                        GpuReply=reply with{View=completed.View,Frame=completed.Frame};
                    }
                }
                else if(action!="gpuRelease")GpuReply=reply;
                if(action is "gpuSubmit" or "gpuComplete" or "gpuRelease")
                {
                    if(reply.PendingFrames!=PendingGpuFrames||reply.OutstandingFrames!=OutstandingGpuFrames||OutstandingGpuFrames>2)
                        throw new GameException("DEV_GPU_CAPACITY_BINDING");
                    PeakOutstandingGpuFrames=Math.Max(PeakOutstandingGpuFrames,OutstandingGpuFrames);
                }
                acceptedReply=reply;
            }
        }
        catch{disconnected=true;Kill();throw;}
        finally{Volatile.Write(ref inFlight,0);}
        if(rejected is not null)throw new GameException(rejected);return acceptedReply!;
    }
}
