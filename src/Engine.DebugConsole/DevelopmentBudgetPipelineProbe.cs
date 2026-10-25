using System.Diagnostics;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

/// <summary>新予算と旧presetのConsole表示、候補拒否、保存状態の別process復元を短く確認する。</summary>
internal static class DevelopmentBudgetPipelineProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures,string path)
    {
        void Check(string name,bool passed,string detail=""){checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_BUDGET_PROBE_"+name,detail);}
        var bytes=RenderPipelineArchive.Read(path,DevRenderPipelineBudget.InputBytes);
        var package=RenderPipelineArchive.Load(bytes,DevRenderPipelineBudget.InputBytes);
        bool modern=RenderPipelineArchive.RequiresBudget(bytes);
        var client=controller.Client;var initial=client.Accepted;
        var candidate=DevelopmentProbePipelineAssets.PipelineCandidate(bytes,initial.Snapshot.State.RenderEpoch);
        var applied=client.Request("asset",asset:candidate).GetAwaiter().GetResult();
        Check("Consoleから所有Pipelineを受理",applied.Status=="ok"&&applied.AssetUpdate is {Applied:true},applied.Code??"");
        Check("公開encodingと保存payload",applied.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline").EncodingVersion==(bytes.AsSpan().StartsWith("TPB3"u8)?6:modern?5:1));
        using var host=new DevelopmentGameViewHost(config,controller,false);
        host.SetAutomaticTicksForProbe(false);host.SetAutomaticGiPollingForProbe(false);host.DrainGpuPresentsForProbe();
        Check("Consoleの実GPU表示",host.HasNativeWindow&&host.GpuObservation is {PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
        string Capture(string label){string output=Path.Combine(config.Output,label);if(!captures.Contains(output))captures.Add(output);return host.CaptureGpuDiagnostic(output);}
        string Warm(string label)
        {
            var hashes=new List<string>();string previous="";int stable=0;
            // この代表は0.5のHistory補間。float32の仮数24bitと8frameの余裕を取り、hash列を残す。
            for(int i=0;i<32;i++)
            {
                string hash=Capture(label);hashes.Add(hash);stable=hash==previous?stable+1:0;previous=hash;
                File.WriteAllLines(Path.Combine(config.Output,label+"-hashes.txt"),hashes);
                if(package.ColorPipeline?.InspectHistory().Length==0||stable>=2)return hash;
            }
            throw new GameException("DEV_BUDGET_HISTORY_NOT_SETTLED", "静止した代表のHistoryが32回以内に収束しませんでした。");
        }
        string before=Warm("accepted");
        var snapshot=DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);int pid=client.ProcessId;long epoch=client.CurrentView.RenderEpoch;
        if(modern)
        {
            byte[] rejected=package.WithDeviceBudget(new(nativeBytes:1,inputBytes:DevRenderPipelineBudget.InputBytes!.Value));
            var refused=client.Request("asset",asset:DevelopmentProbePipelineAssets.PipelineCandidate(rejected,epoch)).GetAwaiter().GetResult();
            Check("native超過候補を拒否",refused.Status=="rejected"&&refused.Code?.StartsWith("DEVICE_BUDGET",StringComparison.Ordinal)==true,refused.Code??"");
            Check("拒否で旧Sceneとrevision保持",client.ProcessId==pid&&client.CurrentView.RenderEpoch==epoch&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==snapshot);
            Check("拒否で旧画素保持",Capture("after-rejection")==before);
        }
        host.SetPipelineReloadFile(path);host.Click(DevelopmentGameViewHost.PipelineReloadId);
        var clock=Stopwatch.StartNew();
        while(host.PipelineReloadInProgress)
        {
            host.PumpMessages();host.TimerMessage();
            if(host.LastError is not null)throw new GameException(host.LastError);
            if(clock.Elapsed.TotalSeconds>90)throw new GameException("DEV_BUDGET_RELOAD_TIMEOUT");
            Thread.Sleep(1);
        }
        host.DrainGpuPresentsForProbe();client=controller.Client;
        Check("同じrunnerでReload",host.LastPipelineReloadStatus=="applied"&&client.ProcessId==pid&&client.CurrentView.RenderEpoch==epoch+1,host.LastPipelineReloadCode??"");
        snapshot=DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);
        host.Click(DevelopmentGameViewHost.RestartId);host.DrainGpuPresentsForProbe();client=controller.Client;
        Check("別processで保存状態復元",client.ProcessId!=pid&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==snapshot);
        Check("復元した実画素",Warm("after-restart")==before);
        host.Dispose();controller.Dispose();
        Check("consumerと共有handle全回収",host.GpuRetirements.Count>0&&host.GpuRetirements.All(t=>t.Resources.Live==0&&t.Resources.AllocationBytes==0&&t.Resources.NtHandlesOpened==t.Resources.NtHandlesClosed), "producerの全回収原本は各runner/renderer-evidenceへ保存。");
    }
}
