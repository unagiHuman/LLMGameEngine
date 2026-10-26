using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentProbeFileResult(string Status,string? Code,string Path,string? AttemptSha256,
    string? AcceptedProbeSha256,string? ArchiveSha256,long RenderEpoch,bool SourceCurrentVerified=false,
    string? VisibilityPath=null,string? AttemptVisibilitySha256=null,string? AcceptedVisibilitySha256=null);

// Shared by the ordinary Console's Apply Probe button and the integration probe.
internal static class DevelopmentProbePipelineAssets
{
    internal static byte[] ReadBounded(string path,int limit)
    {
        using var stream=File.OpenRead(Path.GetFullPath(path));long length=stream.Length;
        if(length is <=0||length>limit)throw new GameException("DEV_PROBE_FILE_BOUNDS");
        byte[] bytes=new byte[(int)length];stream.ReadExactly(bytes);if(stream.ReadByte()!=-1)throw new GameException("DEV_PROBE_FILE_BOUNDS");return bytes;
    }
    internal static DevAssetCandidate PipelineCandidate(byte[] bytes,long epoch)
    {
        int encoding;if(bytes.AsSpan().StartsWith("TPB1"u8)||bytes.AsSpan().StartsWith("TPB2"u8)||bytes.AsSpan().StartsWith("TPB3"u8)){var archive=RenderPipelineArchive.LoadProbe(bytes,DevRenderPipelineBudget.InputBytes);encoding=bytes.AsSpan().StartsWith("TPB3"u8)?6:archive.Inspect().Version+1;}
        else{_=RenderPipelineArchive.Load(bytes,DevRenderPipelineBudget.InputBytes);encoding=bytes.AsSpan().StartsWith("DPV7"u8)?5:1;}
        return Candidate(bytes,epoch,encoding);
    }
    internal static DevAssetCandidate Candidate(byte[] bytes,long epoch,int encoding=0)
    {
        if(encoding==0)encoding=bytes.AsSpan().StartsWith("TPB3"u8)?6:bytes.AsSpan().StartsWith("TPB2"u8)?3:2;
        if(DevRenderPipelineBudget.IsBudgetEncoding(encoding))PipelineArchiveBudget.ValidateCheckpoint(bytes.Length,0,DevelopmentFormat.MaximumBytes);
        return new(Guid.NewGuid().ToString("D"),"render-pipeline","render-pipeline",encoding,GameFormat.Hash(bytes),GameFormat.Hash(bytes),bytes.Length,
            encoding switch{2=>"Owned static Probe Pipeline TPB1",3=>"Owned Probe and visibility Pipeline TPB2",_=>"Portable development Pipeline"},Convert.ToBase64String(bytes),epoch,"Console owned Pipeline candidate");
    }
    internal static StaticProbePipelineAsset Archive(DevReply reply)
    {
        var asset=reply.Snapshot.State.Visual.Assets.SingleOrDefault(a=>a.Kind=="render-pipeline");
        if(asset is null||asset.EncodingVersion is not(2 or 3 or 6))throw new GameException("DEV_PROBE_PIPELINE_REQUIRED");
        var archive=RenderPipelineArchive.LoadProbe(Convert.FromBase64String(asset.PayloadBase64),DevRenderPipelineBudget.InputBytes);
        if((asset.EncodingVersion==6?archive.Inspect().Version!=3:archive.Inspect().Version+1!=asset.EncodingVersion))throw new GameException("DEV_PIPELINE_ENCODING");return archive;
    }
    internal static async Task<DevelopmentProbeFileResult> ApplyFile(DevelopmentClient client,string path,string? visibilityPath=null)
    {
        string full=Path.GetFullPath(path),visibilityFull=visibilityPath is null?"":Path.GetFullPath(visibilityPath);string? attempted=null,attemptedVisibility=null;
        StaticProbeAsset? probe=null;StaticProbeVisibilityAsset? visibility=null;StaticProbePipelineAsset? prior=null,next=null;
        try
        {
            byte[] bytes=ReadBounded(full,StaticProbeAsset.MaximumBytes);attempted=GameFormat.Hash(bytes);probe=StaticProbeAsset.Load(bytes);
            prior=Archive(client.Accepted);
            if(visibilityPath is not null)
            {
                if(prior.Visibilities.Count==0)throw new GameException("DEV_PROBE_VISIBILITY_PIPELINE_REQUIRED");
                byte[] visibilityBytes=ReadBounded(visibilityFull,StaticProbeVisibilityAsset.MaximumBytes);attemptedVisibility=GameFormat.Hash(visibilityBytes);visibility=StaticProbeVisibilityAsset.Load(visibilityBytes);
                visibility.RequireProbe(probe.DiffuseProbe);next=prior.WithProbe(probe,visibility);
            }
            else
            {
                if(prior.Visibilities.Count>0)throw new GameException("DEV_PROBE_VISIBILITY_FILE_REQUIRED");next=prior.WithProbe(probe);
            }
        }
        catch(Exception error)when(error is RenderContractException or GameException or IOException or UnauthorizedAccessException or FormatException or InvalidOperationException or ArgumentException)
        {
            string code=error is RenderContractException contract?contract.Code:error is GameException game?game.Code:error.GetType().Name;
            return new("rejected",code,full,attempted,null,prior?.ContentSha256,client.CurrentView.RenderEpoch,VisibilityPath:visibilityPath is null?null:visibilityFull,AttemptVisibilitySha256:attemptedVisibility);
        }
        if(next is null||prior is null||probe is null)throw new GameException("DEV_PROBE_CANDIDATE_MISSING");
        if(next.ContentSha256==prior.ContentSha256)
            return new("unchanged",null,full,attempted,probe.ContentSha256,prior.ContentSha256,client.CurrentView.RenderEpoch,VisibilityPath:visibilityPath is null?null:visibilityFull,AttemptVisibilitySha256:attemptedVisibility,AcceptedVisibilitySha256:visibility?.ContentSha256);
        // GPU playback may have advanced Simulation since the last complete recovery Snapshot.
        if(client.GpuReply is not null)await client.Synchronize();
        if(Archive(client.Accepted).ContentSha256!=prior.ContentSha256)throw new GameException("DEV_PROBE_PIPELINE_CHANGED");
        var applied=await client.Request("asset",asset:Candidate(next.Save(),client.Accepted.Snapshot.State.RenderEpoch));
        bool accepted=applied.Status=="ok"&&applied.AssetUpdate is{Applied:true};
        return new(accepted?"applied":"rejected",accepted?null:applied.Code??"DEV_PROBE_APPLY",full,attempted,
            accepted?probe.ContentSha256:null,accepted?next.ContentSha256:prior.ContentSha256,applied.Snapshot.State.RenderEpoch,VisibilityPath:visibilityPath is null?null:visibilityFull,AttemptVisibilitySha256:attemptedVisibility,AcceptedVisibilitySha256:accepted?visibility?.ContentSha256:null);
    }
}

internal static class DevelopmentProbePipelineProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures,
        string? pipeline,string? updatePipeline,string? baselineProbe,string? updatedProbe,string? baselineVisibility=null,string? updatedVisibility=null)
    {
        void Check(string name,bool passed,string detail=""){checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_PROBE_PIPELINE_"+name);}
        if(config.Cpu||!config.GpuDisplay||pipeline is null||updatePipeline is null||baselineProbe is null||updatedProbe is null)throw new GameException("DEV_PROBE_PIPELINE_INPUTS");
        bool paired=baselineVisibility is not null||updatedVisibility is not null;
        if(paired&&(baselineVisibility is null||updatedVisibility is null))throw new GameException("DEV_PROBE_VISIBILITY_INPUTS");
        byte[] originalBytes=DevelopmentProbePipelineAssets.ReadBounded(pipeline,StaticProbePipelineAsset.MaximumBytes);
        byte[] updatedBytes=DevelopmentProbePipelineAssets.ReadBounded(updatePipeline,StaticProbePipelineAsset.MaximumBytes);
        byte[] baselineSpb=DevelopmentProbePipelineAssets.ReadBounded(baselineProbe,StaticProbeAsset.MaximumBytes),updatedSpb=DevelopmentProbePipelineAssets.ReadBounded(updatedProbe,StaticProbeAsset.MaximumBytes);
        byte[]? baselineSpv=paired?DevelopmentProbePipelineAssets.ReadBounded(baselineVisibility!,StaticProbeVisibilityAsset.MaximumBytes):null;
        byte[]? updatedSpv=paired?DevelopmentProbePipelineAssets.ReadBounded(updatedVisibility!,StaticProbeVisibilityAsset.MaximumBytes):null;
        var original=StaticProbePipelineAsset.Load(originalBytes);var updated=StaticProbePipelineAsset.Load(updatedBytes);
        int encoding=paired?3:2;
        var baselineProbeAsset=StaticProbeAsset.Load(baselineSpb);var updatedProbeAsset=StaticProbeAsset.Load(updatedSpb);
        var baselineVisibilityAsset=baselineSpv is null?null:StaticProbeVisibilityAsset.Load(baselineSpv);
        var updatedVisibilityAsset=updatedSpv is null?null:StaticProbeVisibilityAsset.Load(updatedSpv);
        var forwardSwap=paired?original.WithProbe(updatedProbeAsset,updatedVisibilityAsset!):original.WithProbe(updatedProbeAsset);
        var reverseSwap=paired?updated.WithProbe(baselineProbeAsset,baselineVisibilityAsset!):updated.WithProbe(baselineProbeAsset);
        Check("probe-owned-deferred-history-fixture",original.Package.Deferred is not null&&original.Package.ColorPipeline!.InspectHistory().Length>0&&
            original.Inspect().Version+1==encoding&&updated.Inspect().Version+1==encoding&&forwardSwap.Save().AsSpan().SequenceEqual(updatedBytes)&&
            reverseSwap.Save().AsSpan().SequenceEqual(originalBytes),"Same placement and Cube shape; cooked declarations stay owned.");
        string Game(DevReply reply)=>JsonSerializer.Serialize(reply.Snapshot.State.Game,GameJson.Default.GameSave);
        long[] History(DevReply reply){using var json=JsonDocument.Parse(reply.Frame!.RendererObservationJson);return json.RootElement.GetProperty("temporalHistory").GetProperty("caches").EnumerateArray().Select(h=>h.GetProperty("frames").GetInt64()).ToArray();}
        void Owned(DevReply reply,StaticProbePipelineAsset expected,string tag)
        {
            var asset=reply.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline");using var json=JsonDocument.Parse(reply.Frame!.RendererObservationJson);
            Check("probe-owned-snapshot-and-inspect-"+tag,asset.EncodingVersion==encoding&&reply.Snapshot.State.Visual.Assets.Length==9&&
                asset.SourceSha256==expected.ContentSha256&&asset.CookedSha256==expected.ContentSha256&&
                Convert.FromBase64String(asset.PayloadBase64).AsSpan().SequenceEqual(expected.Save())&&
                json.RootElement.GetProperty("pipelinePayloadSha256").GetString()==expected.Package.PayloadSha256&&
                json.RootElement.GetProperty("probePipeline").GetRawText()==JsonSerializer.Serialize(expected.Inspect(),DevelopmentProbePipelineJson.Default.StaticProbePipelineAssetInspection),"Complete TPB/SPB/SPV recipes and provenance stay in the Snapshot; current Source is unverified.");
            if(paired)
            {
                var visibilityReceipts=json.RootElement.GetProperty("probePipeline").GetProperty("visibilities");
                bool baseline=expected.ContentSha256==original.ContentSha256;var expectedVisibility=baseline?baselineVisibilityAsset!:updatedVisibilityAsset!;
                Check("probe-owned-visibility-receipt-"+tag,visibilityReceipts.GetArrayLength()==1&&visibilityReceipts[0].GetProperty("contentSha256").GetString()==expectedVisibility.ContentSha256&&
                    visibilityReceipts[0].GetProperty("probeContentSha256").GetString()==(baseline?baselineProbeAsset:updatedProbeAsset).DiffuseProbe.ContentSha256&&
                    !visibilityReceipts[0].GetProperty("sourceCurrentVerified").GetBoolean(),"Exact linked diffuse receipt is saved; current geometry is not asserted.");
            }
        }
        var client=controller.Client;var initial=client.Accepted;var applied=client.Request("asset",asset:DevelopmentProbePipelineAssets.Candidate(originalBytes,initial.Snapshot.State.RenderEpoch)).GetAwaiter().GetResult();
        Check("probe-initial-pipeline-applied",applied.Status=="ok"&&applied.AssetUpdate is{Applied:true}&&Game(applied)==Game(initial)&&applied.Snapshot.State.RenderEpoch==initial.Snapshot.State.RenderEpoch+1);
        Owned(applied,original,"initial");
        string live=Path.Combine(config.Output,"editable-probe.spb");File.WriteAllBytes(live,baselineSpb);
        string? liveVisibility=paired?Path.Combine(config.Output,"editable-visibility.spv"):null;if(liveVisibility is not null)File.WriteAllBytes(liveVisibility,baselineSpv!);
        using(var host=new DevelopmentGameViewHost(config,controller,false,live,liveVisibility))
        {
            host.DrainGpuPresentsForProbe();int consumers=1;
            Check("probe-normal-initial-present",host.HasNativeWindow&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
            string unchanged=DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);var sameConnection=host.GpuConnectionId;int exchanges=client.Exchanges.Count;
            host.Click(DevelopmentGameViewHost.ProbeId);
            Check("probe-same-file-no-op",host.LastProbeFileResult is{Status:"unchanged"}&&client.Exchanges.Count==exchanges&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==unchanged&&host.GpuConnectionId==sameConnection);
            var priorClient=client;controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();host.DrainGpuPresentsForProbe();client=controller.Client;if(!ReferenceEquals(priorClient,client))consumers++;
            for(int i=0;i<3;i++)host.AdvanceGpuForProbe(1);host.DrainGpuPresentsForProbe();host.Click(DevelopmentGameViewHost.PauseId);
            var warm=client.Accepted;Check("probe-baseline-history-warm",History(warm).All(f=>f>1));
            string coldBaseline;
            using(var peer=controller.StartPeer(warm.Snapshot).GetAwaiter().GetResult())
            {var restored=peer.Synchronize().GetAwaiter().GetResult();Owned(restored,original,"baseline-cold-reference");coldBaseline=restored.Frame!.Key.ColorSha256;_=peer.Request("exit").GetAwaiter().GetResult();}
            long epoch=warm.Snapshot.State.RenderEpoch;var connection=host.GpuConnectionId;
            File.WriteAllBytes(live,updatedSpb);if(liveVisibility is not null)File.WriteAllBytes(liveVisibility,updatedSpv!);exchanges=client.Exchanges.Count;
            host.Click(DevelopmentGameViewHost.ProbeId);host.DrainGpuPresentsForProbe();var changed=controller.Client.Accepted;consumers++;
            Check("probe-real-file-update-published",host.LastProbeFileResult is{Status:"applied"}&&changed.Snapshot.State.RenderEpoch==epoch+1&&
                Game(changed)==Game(warm)&&changed.Snapshot.State.CodeEpoch==warm.Snapshot.State.CodeEpoch&&changed.Snapshot.State.SimEpoch==warm.Snapshot.State.SimEpoch&&
                changed.Frame!.Key.ColorSha256!=coldBaseline&&host.GpuConnectionId!=connection&&host.GpuObservation is{PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0},"Compare independent cold baseline with new cold output at the same Simulation Tick.");
            Owned(changed,updated,"updated");
            if(paired)Check("probe-visibility-one-asset-transaction",client.Exchanges.Skip(exchanges).Count(e=>e.Action=="asset")==1&&host.LastProbeFileResult?.AcceptedVisibilitySha256==updatedVisibilityAsset!.ContentSha256,"Both accepted files use exactly one asset request and one RenderEpoch.");
            host.Click(DevelopmentGameViewHost.StepId);host.Click(DevelopmentGameViewHost.StepId);host.DrainGpuPresentsForProbe();var held=client.Accepted;
            Check("probe-updated-history-warm",History(held).All(f=>f>1));
            string state=DevelopmentFormat.SnapshotJson(held.Snapshot),frame=JsonSerializer.Serialize(held.Frame,DevelopmentJson.Default.DevFrameBundle);var history=History(held);connection=host.GpuConnectionId;epoch=held.Snapshot.State.RenderEpoch;exchanges=client.Exchanges.Count;
            if(paired)
            {
                host.Click(DevelopmentGameViewHost.ProbeId);
                Check("probe-same-pair-old-warm-no-op",host.LastProbeFileResult is{Status:"unchanged"}&&client.Exchanges.Count==exchanges&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==state&&
                    JsonSerializer.Serialize(client.Accepted.Frame,DevelopmentJson.Default.DevFrameBundle)==frame&&History(client.Accepted).SequenceEqual(history)&&host.GpuConnectionId==connection&&client.CurrentView.RenderEpoch==epoch,"Both exact saved asset hashes keep the current warm pair without communication.");
            }
            byte[] broken=updatedSpb.ToArray();broken[0]^=1;File.WriteAllBytes(live,broken);bool localRejected=false;
            try{host.Click(DevelopmentGameViewHost.ProbeId);}catch(GameException){localRejected=true;}
            Check("probe-broken-file-old-warm-held",localRejected&&host.LastProbeFileResult is{Status:"rejected",Code:"PROBE_ASSET_MAGIC"}&&client.Exchanges.Count==exchanges&&
                DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==state&&JsonSerializer.Serialize(client.Accepted.Frame,DevelopmentJson.Default.DevFrameBundle)==frame&&History(client.Accepted).SequenceEqual(history)&&host.GpuConnectionId==connection&&client.CurrentView.RenderEpoch==epoch,"Invalid file is an attempted candidate, never an accepted reload.");
            if(paired)
            {
                void RejectPair(string name,byte[] probeBytes,byte[] visibilityBytes,string code)
                {
                    File.WriteAllBytes(live,probeBytes);File.WriteAllBytes(liveVisibility!,visibilityBytes);bool rejectedPair=false;
                    try{host.Click(DevelopmentGameViewHost.ProbeId);}catch(GameException){rejectedPair=true;}
                    Check(name,rejectedPair&&host.LastProbeFileResult is{Status:"rejected"}&&host.LastProbeFileResult.Code==code&&client.Exchanges.Count==exchanges&&
                        DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==state&&JsonSerializer.Serialize(client.Accepted.Frame,DevelopmentJson.Default.DevFrameBundle)==frame&&History(client.Accepted).SequenceEqual(history)&&host.GpuConnectionId==connection&&client.CurrentView.RenderEpoch==epoch,"Rejected pair preserves the whole old warm owner before transport.");
                }
                byte[] brokenVisibility=updatedSpv!.ToArray();brokenVisibility[0]^=1;
                RejectPair("probe-broken-visibility-old-warm-held",updatedSpb,brokenVisibility,"PROBE_VISIBILITY_MAGIC");
                RejectPair("probe-mixed-valid-pair-old-warm-held",updatedSpb,baselineSpv!,"PROBE_VISIBILITY_PROBE_MISMATCH");
                RejectPair("probe-reverse-mixed-pair-old-warm-held",baselineSpb,updatedSpv!,"PROBE_VISIBILITY_PROBE_MISMATCH");
            }
            File.WriteAllBytes(live,baselineSpb);if(liveVisibility is not null)File.WriteAllBytes(liveVisibility,baselineSpv!);host.Click(DevelopmentGameViewHost.ProbeId);host.DrainGpuPresentsForProbe();var retried=client.Accepted;consumers++;
            Check("probe-file-repair-and-retry",host.LastError is null&&host.LastProbeFileResult is{Status:"applied"}&&retried.Snapshot.State.RenderEpoch==epoch+1&&Game(retried)==Game(held)&&host.GpuConnectionId!=connection);
            Owned(retried,original,"retry");
            string save=Path.Combine(config.Output,"probe-pipeline-snapshot.json");DevelopmentFormat.WriteSnapshot(save,retried.Snapshot);var saved=DevelopmentFormat.ReadSnapshot(save);
            Check("probe-complete-snapshot-saved",DevelopmentFormat.SnapshotJson(saved)==DevelopmentFormat.SnapshotJson(retried.Snapshot)&&new FileInfo(save).Length<=DevelopmentFormat.MaximumBytes);
            using(var a=controller.StartPeer(saved).GetAwaiter().GetResult())
            using(var b=controller.StartPeer(saved).GetAwaiter().GetResult())
            {
                var first=a.Synchronize().GetAwaiter().GetResult();var second=b.Synchronize().GetAwaiter().GetResult();Owned(first,original,"cold-peer-a");Owned(second,original,"cold-peer-b");
                Check("probe-independent-cold-restores",a.ProcessId!=b.ProcessId&&a.ProcessId!=client.ProcessId&&b.ProcessId!=client.ProcessId&&
                    DevelopmentFormat.SnapshotJson(first.Snapshot)==DevelopmentFormat.SnapshotJson(saved)&&DevelopmentFormat.SnapshotJson(second.Snapshot)==DevelopmentFormat.SnapshotJson(saved)&&
                    History(first).All(f=>f==1)&&History(second).All(f=>f==1)&&first.Frame!.Key.ColorSha256==second.Frame!.Key.ColorSha256&&first.Frame.Key.ColorSha256==retried.Frame!.Key.ColorSha256);
                _=a.Request("exit").GetAwaiter().GetResult();_=b.Request("exit").GetAwaiter().GetResult();
            }
            string coldDirectory=Path.Combine(config.Output,"probe-retry-cold-display"),coldDisplay=host.CaptureGpuDiagnostic(coldDirectory);captures.Add(coldDirectory);
            connection=host.GpuConnectionId;int oldPid=client.ProcessId;string restartState=DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);
            host.Click(DevelopmentGameViewHost.RestartId);host.DrainGpuPresentsForProbe();client=controller.Client;consumers++;
            Check("probe-exact-restart-and-present",client.ProcessId!=oldPid&&host.GpuConnectionId!=connection&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==restartState&&host.GpuObservation is{PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
            Owned(client.Accepted,original,"restart");string restartDirectory=Path.Combine(config.Output,"probe-restart-cold-display");
            Check("probe-restart-cold-display-reproducible",host.CaptureGpuDiagnostic(restartDirectory)==coldDisplay,"Compare matching cold accumulation schedules, not restored cold against old warm pixels.");captures.Add(restartDirectory);
            host.Click(DevelopmentGameViewHost.StepId);host.Click(DevelopmentGameViewHost.StepId);held=client.Accepted;state=DevelopmentFormat.SnapshotJson(held.Snapshot);frame=JsonSerializer.Serialize(held.Frame,DevelopmentJson.Default.DevFrameBundle);history=History(held);connection=host.GpuConnectionId;epoch=held.Snapshot.State.RenderEpoch;
            byte[] malformed=originalBytes.ToArray();malformed[0]^=1;var rejected=client.Request("asset",asset:DevelopmentProbePipelineAssets.Candidate(malformed,epoch,encoding)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
            Check("probe-broken-archive-old-pair-held",rejected.Status=="rejected"&&DevelopmentFormat.SnapshotJson(rejected.Snapshot)==state&&JsonSerializer.Serialize(rejected.Frame,DevelopmentJson.Default.DevFrameBundle)==frame&&History(rejected).SequenceEqual(history)&&host.GpuConnectionId==connection&&client.CurrentView.RenderEpoch==epoch&&!client.Exited);
            var stale=client.Request("asset",asset:DevelopmentProbePipelineAssets.Candidate(updatedBytes,epoch-1)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
            Check("probe-stale-epoch-old-pair-held",stale.Status=="rejected"&&stale.Code=="DEV_RENDER_EPOCH_STALE"&&DevelopmentFormat.SnapshotJson(stale.Snapshot)==state&&host.GpuConnectionId==connection);
            Check("probe-normal-zero-transfer",host.GdiScanlines==0&&host.GpuObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0});host.Dispose();
            Check("probe-all-consumers-reclaimed",host.GpuRetirements.Count==consumers&&host.GpuRetirements.All(r=>r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}&&r.Resources.Created==r.Resources.Destroyed&&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed),"Normal reconnections and exact restart reclaim every consumer.");
        }
    }
}

internal sealed partial class DevelopmentGameViewHost
{
    internal const int ProbeId=421;
    private nint probeEditor,visibilityEditor;
    private readonly List<DevelopmentProbeFileResult> probeFileResults=[];
    internal DevelopmentProbeFileResult? LastProbeFileResult{get;private set;}
    private string ProbeFileStatus=>(LastProbeFileResult is{} result?$"\r\nProbe {result.Status}: {result.Code}\r\n{result.Path}"+(result.VisibilityPath is{} visibility?$"\r\nVisibility: {visibility}":""):"")+probeAuthorStatus;
    private void CreateProbeControls(string? file,string? visibilityFile)
    {
        if(file is null){if(visibilityFile is not null)throw new GameException("DEV_PROBE_VISIBILITY_FILE_REQUIRES_PROBE");return;}if(!config.GpuDisplay)throw new GameException("DEV_PROBE_FILE_REQUIRES_GPU_VIEW");
        controls.Add(ProbeId,Child("BUTTON","Apply Probe",1945,8,130,34,ProbeId));
        probeEditor=Child("EDIT",Path.GetFullPath(file),1945,48,450,26,433,0x00800000);
        if(visibilityFile is not null)visibilityEditor=Child("EDIT",Path.GetFullPath(visibilityFile),1945,78,450,26,434,0x00800000);
    }
    private async Task ApplyProbeFile()
    {
        if(probeEditor==0)throw new GameException("DEV_PROBE_FILE_CONTROL_MISSING");
        var result=await DevelopmentProbePipelineAssets.ApplyFile(Controller.Client,ReadText(probeEditor),visibilityEditor==0?null:ReadText(visibilityEditor));LastProbeFileResult=result;probeFileResults.Add(result);
        File.WriteAllText(Path.Combine(config.Output,"probe-file-attempts.json"),JsonSerializer.Serialize(probeFileResults.ToArray(),DevelopmentProbePipelineJson.Default.DevelopmentProbeFileResultArray)+"\n",DevelopmentFormat.Utf8);
        if(result.Status=="rejected")throw new GameException(result.Code??"DEV_PROBE_FILE_REJECTED");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=false)]
[JsonSerializable(typeof(StaticProbePipelineAssetInspection))]
[JsonSerializable(typeof(DevelopmentProbeFileResult[]))]
internal partial class DevelopmentProbePipelineJson:JsonSerializerContext;
