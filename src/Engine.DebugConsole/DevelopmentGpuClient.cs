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
    internal string? PendingGpuRelease {get;set;}
    internal long GpuMetadataBytes {get;private set;}
    internal int GpuReplies {get;private set;}
    internal bool GpuDisplay=>gpuDisplay;
    internal bool HasGpuConnection{get;private set;}
    internal async Task<DevGpuReply> GpuCommand(string action,int? ticks=null,DevGpuConnect? connect=null,string? token=null,string? retiredConnection=null)
    {
        if(disconnected||child.HasExited)throw new GameException("DEV_CONSOLE_DISCONNECTED");
        if(Interlocked.CompareExchange(ref inFlight,1,0)!=0)throw new GameException("DEV_CONSOLE_BUSY");
        string? rejected=null;DevGpuReply? acceptedReply=null;
        try
        {
            var before=CurrentView;int next=checked(++sequence);
            string? release=action is "gpuFrame" or "gpuAdvance" or "gpuDisconnect" or "gpuReplacePrepare"?PendingGpuRelease:null;
            var request=new DevRequest(1,next,RunId,Generation,action,TickCount:ticks,GpuConnect:connect,GpuToken:token,GpuReleaseJson:release,GpuRetiredConnectionId:retiredConnection);
            var bytes=requestWriter.StageJsonLine(request,DevelopmentJson.Default.DevRequest,65536,"DEV_GPU_REQUEST_BOUNDS");
            try{await child.StandardInput.BaseStream.WriteAsync(bytes);await child.StandardInput.BaseStream.FlushAsync();}
            finally{requestWriter.ReleaseStagedJson();}
            var metadata=await reader.ReadJson().WaitAsync(TimeSpan.FromSeconds(30));if(metadata.Length>65536)throw new GameException("DEV_GPU_REPLY_BOUNDS");
            var reply=DevelopmentFormat.Parse(metadata,DevelopmentJson.Default.DevGpuReply);var view=reply.View;
            if(reply.SchemaVersion!=1||reply.Sequence!=next||reply.RunId!=RunId||reply.RunnerGeneration!=Generation||reply.ProcessId!=ProcessId||reply.BuildHash!=buildHash||reply.SourceScopeSha256!=sourceHash||reply.BeforeGameStateSha256!=before.GameStateSha256||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game))||view.Game.GameId!=before.Game.GameId||view.Game.LogicId!=before.Game.LogicId||view.Game.PhysicsContract!=before.Game.PhysicsContract||view.Game.InputTapeSha256!=before.Game.InputTapeSha256||view.Game.BindingSha256!=before.Game.BindingSha256||view.CodeEpoch!=before.CodeEpoch||view.SimEpoch!=before.SimEpoch||view.RenderEpoch!=before.RenderEpoch||view.ActiveCodeSha256!=before.ActiveCodeSha256||view.VisualManifestSha256!=before.VisualManifestSha256||view.DataRevision<before.DataRevision||view.DataRevision>10000||reply.Status is not("ok" or "rejected")||reply.Timings.Length!=1)throw new GameException("DEV_GPU_REPLY_BINDING");
            int advanced=reply.Timings[0].ActualAdvancedTicks??0;
            if(view.Game.Tick-before.Game.Tick!=advanced||advanced<0||action=="gpuAdvance"&&advanced>ticks||action!="gpuAdvance"&&advanced!=0)throw new GameException("DEV_GPU_REPLY_TICKS");
            if(reply.Status=="rejected"&&view!=before)throw new GameException("DEV_GPU_REJECTION_STATE");
            if(reply.Frame is{} frame)
            {
                DevelopmentServer.ValidateGpuFrame(frame,new(RunId,Generation,ProcessId,next,gpuSequence+1,buildHash,sourceHash),view);gpuSequence++;
            }
            if(reply.ConnectionJson is not null){if(action is not("gpuConnect" or "gpuReplacePrepare")||reply.ConnectionJson.Length>8192)throw new GameException("DEV_GPU_CONNECTION_REPLY");if(action=="gpuConnect")gpuSequence=0;}
            if(action=="gpuReplaceCommit"&&reply.Status=="ok")gpuSequence=0;
            gpuReceipts??=new(Path.Combine(output,"gpu-replies.ndjson"));gpuReceipts.Append(metadata);GpuMetadataBytes+=metadata.Length+1;GpuReplies++;
            if(reply.ReleaseConsumed&&release is null||reply.Status=="ok"&&release is not null&&!reply.ReleaseConsumed)throw new GameException("DEV_GPU_RELEASE_RECEIPT");
            if(reply.ReleaseConsumed)PendingGpuRelease=null;
            if(reply.Status!="ok")rejected=reply.Code??"DEV_GPU_REJECTED";else
            {
                if(action=="gpuConnect")HasGpuConnection=true;
                if(action=="gpuDisconnect")HasGpuConnection=false;
                GpuReply=reply;acceptedReply=reply;
            }
        }
        catch{disconnected=true;Kill();throw;}
        finally{Volatile.Write(ref inFlight,0);}
        if(rejected is not null)throw new GameException(rejected);return acceptedReply!;
    }
}
