using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

/// <summary>Explicit whole owned-Pipeline reload using the generic staged Asset transaction.
/// The file is read only when the user presses Reload; both water optics passes are one candidate.</summary>
internal sealed partial class DevelopmentGameViewHost
{
    internal const int PipelineReloadId=424;
    private nint pipelineReloadEditor;
    private string? pipelineReloadToken;
    private DevelopmentClient? pipelineReloadClient;
    private bool pipelineReloadStarting;
    private long pipelineReloadNextPoll;
    internal bool PipelineReloadInProgress=>pipelineReloadStarting||pipelineReloadToken is not null;
    internal string? LastPipelineReloadStatus{get;private set;}
    internal string? LastPipelineReloadCode{get;private set;}
    private string PipelineReloadStatus=>pipelineReloadEditor==0?"":"\r\nPipeline Reload: "+(LastPipelineReloadStatus??"Ready")+" "+LastPipelineReloadCode;

    private void CreatePipelineReloadControls()
    {
        if(config.PipelineReloadPath is null)return;
        pipelineReloadEditor=Child("EDIT",config.PipelineReloadPath,1390,8,390,30,435,0x00800000);
        controls.Add(PipelineReloadId,Child("BUTTON","Reload Pipeline",1790,8,135,34,PipelineReloadId));
    }
    internal void SetPipelineReloadFile(string path)
    {if(pipelineReloadEditor==0)throw new GameException("DEV_PIPELINE_RELOAD_NOT_CONFIGURED");NativeWindow.Text(pipelineReloadEditor,Path.GetFullPath(path));}
    private void StartPipelineReload()
    {
        if(PipelineReloadInProgress||AutomaticGiPending||ProbeAuthoringBackgroundPending)throw new GameException("DEV_PIPELINE_RELOAD_BUSY");
        byte[] payload=DevelopmentPipelineProbe.ReadPayload(Path.GetFullPath(ReadText(pipelineReloadEditor)));
        var client=Controller.Client;
        if(client.Accepted.Capabilities.StagedAssetReload!=true)throw new GameException("DEV_STAGED_ASSET_UNSUPPORTED");
        pipelineReloadStarting=true;pipelineReloadClient=client;LastPipelineReloadStatus="Preparing";LastPipelineReloadCode=null;
        DevStagedAssetReply? response=null;
        Begin(async()=>response=await client.StagedAssetCommand("assetPrepare",asset:DevelopmentPipelineProbe.Candidate(payload,client.CurrentView.RenderEpoch)),
            automatic:true,completed:()=>
            {
                pipelineReloadStarting=false;
                if(response?.Status=="ok")pipelineReloadToken=response.Token;
                else{LastPipelineReloadStatus="rejected";LastPipelineReloadCode=response?.Code;}
                UpdateInspector();
            });
    }
    private void PollPipelineReload()
    {
        if(pipelineReloadToken is not{} token||pending is not null||disposed||Environment.TickCount64<pipelineReloadNextPoll)return;
        pipelineReloadNextPoll=Environment.TickCount64+25;
        var client=pipelineReloadClient!;
        if(!ReferenceEquals(client,Controller.Client)||client.Exited)
        {pipelineReloadToken=null;LastPipelineReloadStatus="canceled";LastPipelineReloadCode="DEV_STAGED_ASSET_GENERATION_CHANGED";return;}
        DevStagedAssetReply? poll=null;DevReply? committed=null;
        Begin(async()=>
        {
            poll=await client.StagedAssetCommand("assetPoll",token:token);
            if(poll.Status=="ok"&&poll.Preparation is{Ready:true})
            {
                committed=await client.Request("assetCommit",token:token);
                if(committed.Status!="ok")await client.StagedAssetCommand("assetCancel",token:token);
            }
            else if(poll.Status!="ok"||poll.Preparation is{Finished:true,Ready:false})
                await client.StagedAssetCommand("assetCancel",token:token);
        },automatic:true,completed:()=>
        {
            if(committed is not null)
            {pipelineReloadToken=null;LastPipelineReloadStatus=committed.AssetUpdate is{Applied:true}?"applied":"rejected";LastPipelineReloadCode=committed.Code??committed.AssetUpdate?.Code;}
            else if(poll?.Status!="ok"||poll.Preparation is{Finished:true,Ready:false})
            {pipelineReloadToken=null;LastPipelineReloadStatus="rejected";LastPipelineReloadCode=poll?.Code??poll?.Preparation?.Code;}
            UpdateInspector();
        });
    }
}
