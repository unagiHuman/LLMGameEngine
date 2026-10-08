using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
namespace Engine.DebugConsole;

// Focused production-path check: real 1080p display, requested diagnostics, asset exchange and exact restart.
internal static class DevelopmentGpuPipelineMemoryProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures,string? pipeline)
    {
        void Check(string name,bool passed,string detail=""){checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_GPU_MEMORY_"+name);}
        if(pipeline is null)throw new GameException("DEV_GPU_MEMORY_PIPELINE_REQUIRED");
        byte[] payload=DevelopmentPipelineProbe.ReadPayload(pipeline);
        var applied=controller.Client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(payload,controller.Client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
        Check("owned-pipeline-complete-diagnostics",applied.Status=="ok"&&applied.Frame is{Width:<=256,Height:<=256},"Default device-local Pipeline; full requested diagnostics and tensor finite checks succeeded.");
        using(var host=new DevelopmentGameViewHost(config,controller,false))
        {
            host.DrainGpuPresentsForProbe();
            Check("default-native-1080p-present",host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
            if(config.Runtime=="CoreCLR")Measure();
            else{controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();for(int i=0;i<9;i++)host.AdvanceGpuForProbe(1);host.Click(DevelopmentGameViewHost.PauseId);}
            Check("complete-pause-checkpoint",host.Accepted.Frame is not null&&host.Accepted.Snapshot.State.CommandJournal.Count(r=>r.Action=="tick")==host.CurrentGameState.Tick);
            string state=DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot);long tick=host.CurrentGameState.Tick;
            string before=host.CaptureGpuDiagnostic(Path.Combine(config.Output,"before-restart"));captures.Add(Path.Combine(config.Output,"before-restart"));
            var connection=host.GpuConnectionId;int pid=controller.Client.ProcessId;host.Click(DevelopmentGameViewHost.RestartId);
            Check("restart-state-and-connection",controller.Client.ProcessId!=pid&&host.GpuConnectionId!=connection&&DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot)==state);
            Check("restart-1080p-pixels-identical",host.CaptureGpuDiagnostic(Path.Combine(config.Output,"after-restart"))==before);captures.Add(Path.Combine(config.Output,"after-restart"));
            connection=host.GpuConnectionId;long epoch=controller.Client.CurrentView.RenderEpoch;
            var reloaded=controller.Client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(payload,epoch)).GetAwaiter().GetResult();host.RefreshGpuForProbe();host.DrainGpuPresentsForProbe();
            Check("pipeline-reload-reconnect",reloaded.Status=="ok"&&controller.Client.CurrentView.RenderEpoch==epoch+1&&host.GpuConnectionId!=connection&&host.CurrentGameState.Tick==tick&&host.GpuObservation is{PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
            epoch=controller.Client.CurrentView.RenderEpoch;connection=host.GpuConnectionId;byte[] bad=payload.ToArray();bad[0]^=1;
            var rejected=controller.Client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(bad,epoch)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
            Check("invalid-pipeline-keeps-state-and-display",rejected.Status=="rejected"&&!controller.Client.Exited&&controller.Client.CurrentView.RenderEpoch==epoch&&host.GpuConnectionId==connection&&host.CurrentGameState.Tick==tick&&host.GpuObservation is{PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
            Check("gpu-display-no-gdi-copy",host.GdiScanlines==0);
            void Measure()
            {
                host.EnableGpuPresentTimingForProbe();host.Click(DevelopmentGameViewHost.PlayId);host.WaitPending();
                var warm=Stopwatch.StartNew();while(warm.Elapsed.TotalSeconds<2){Pump();Thread.Sleep(1);}
                host.DrainGpuPresentsForProbe();long start=Stopwatch.GetTimestamp();int initial=(int)host.GpuObservation!.PresentCount;long initialTick=host.CurrentGameState.Tick;
                var clock=Stopwatch.StartNew();while(clock.Elapsed.TotalSeconds<8)
                {
                    Pump();Thread.Sleep(1);
                }
                host.StopAutomaticForProbe();long end=Stopwatch.GetTimestamp();long[] times=host.GpuPresentTimesForProbe().Where(t=>t>start&&t<=end).ToArray();int presents=(int)host.GpuObservation!.PresentCount-initial;long ticks=host.CurrentGameState.Tick-initialTick;double seconds=(end-start)/(double)Stopwatch.Frequency;
                if(times.Length!=presents||times.Length<2||host.GpuObservation!.PendingPresentCount!=0)throw new GameException("DEV_GPU_MEMORY_PRESENT_RECEIPTS");
                double[] gaps=times.Zip(times.Skip(1),(a,b)=>(b-a)*1000.0/Stopwatch.Frequency).Order().ToArray();var obs=host.GpuObservation!;
                var report=new DevelopmentGpuPerformance(config.Runtime,2,8,seconds,presents,presents/seconds,presents/seconds>=60,ticks,ticks/seconds,gaps.Average(),gaps[(int)Math.Ceiling(gaps.Length*.95)-1],gaps[^1],gaps.Count(g=>g>100),obs.ImageReadbackBytes,obs.CpuImageTransferBytes,host.GpuDiagnostics!.ReadbackBytes,"Production device-local buffers without profiling output; successful vkQueuePresentKHR plus observed maintenance1 resource-retirement Fence receipts, with final drain inside the measured duration. Short 8-second observation; these fences do not prove physical presentation/scanout completion or sustained-60.");
                File.WriteAllText(Path.Combine(config.Output,"gpu-memory-performance.json"),JsonSerializer.Serialize(report,DevelopmentGpuProbeJson.Default.DevelopmentGpuPerformance),DevelopmentFormat.Utf8);
                Check("normal-automatic-display-zero-images",presents>0&&ticks>0&&report.ImageReadbackBytes==0&&report.CpuImageTransferBytes==0&&report.DiagnosticBytes==0);
                Console.WriteLine("GPU memory production Present/s: "+report.PresentsPerSecond.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));host.Click(DevelopmentGameViewHost.PauseId);
                void Pump(){host.PumpMessages();host.TimerMessage();if(host.LastError is not null)throw new GameException(host.LastError);}
            }
        }
        Check("consumer-resources-reclaimed",JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(config.Output,"gpu-consumer-retirements.json")),DevelopmentGpuViewJson.Default.DevelopmentGpuConsumerRetirementArray) is {} retired&&retired.Length==3&&retired.All(r=>r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}&&r.Resources.Created==r.Resources.Destroyed&&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed));
    }
}
