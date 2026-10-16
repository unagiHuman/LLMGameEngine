using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
namespace Engine.DebugConsole;

internal sealed record DevelopmentGpuPerformance(string Runtime,int WarmupSeconds,int MeasuredSeconds,double ActualSeconds,int Presents,double PresentsPerSecond,bool Target60Met,long Ticks,double TicksPerSecond,double MeanGapMilliseconds,double P95GapMilliseconds,double MaximumGapMilliseconds,int GapsOver100Milliseconds,long ImageReadbackBytes,long CpuImageTransferBytes,long DiagnosticBytes,string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentGpuPerformance))]
internal partial class DevelopmentGpuProbeJson:JsonSerializerContext;

internal static class DevelopmentGpuGameViewProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures,bool performance,string? pipeline)
    {
        void Check(string name,bool passed,string detail=""){checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_GPU_PROBE_"+name);}
        Check("ready-without-image",controller.Client.Accepted.Frame is null&&controller.Client.Accepted.Capabilities.SharedGpuPresentation==true);
        using(var host=new DevelopmentGameViewHost(config,controller,false))
        {
            host.DrainGpuPresentsForProbe();
            Check("actual-console-child-1080p-present",host.HasNativeWindow&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:1},"Real child HWND swapchain and vkQueuePresentKHR, separate Runner PID.");
            var initialObservation=host.GpuObservation??throw new GameException("DEV_GPU_INITIAL_OBSERVATION");
            Check("explicit-present-context-mode",initialObservation.PresentContextCount==(config.GpuPresentContexts==0?1:config.GpuPresentContexts)&&initialObservation.PendingPresentCount==0&&initialObservation.PresentationMode==(config.GpuPresentContexts==0?"synchronous":"pipelined-present-synchronous-draw"));
            Check("same-gpu-uuid",host.GpuObservation!.DeviceUuid.Length==32&&host.GpuObservation.DriverUuid.Length==32);
            bool wrongImport=false;try{controller.Client.GpuCommand("gpuImported",token:Guid.NewGuid().ToString("D")).GetAwaiter().GetResult();}catch(GameException error){wrongImport=error.Code=="DEV_GPU_IMPORT_ID";}
            Check("invalid-import-keeps-live-connection",wrongImport&&!controller.Client.Exited);
            controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();var slots=new HashSet<int>();
            for(int i=0;i<9;i++){host.AdvanceGpuForProbe(1);slots.Add(host.GpuSlot);}
            Check("three-slot-ring",slots.SetEquals([0,1,2])&&controller.Client.CurrentView.Game.Tick==9);
            Check("normal-image-transfer-zero",host.GpuObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuDiagnostics is{ReadbackBytes:0,Captures:0});
            var validRelease=controller.Client.PendingGpuRelease;var before=controller.Client.CurrentView;
            for(int i=0;i<4;i++)
            {
                bool rejected=false;try{controller.Client.GpuCommand("gpuAdvance",0).GetAwaiter().GetResult();}catch(GameException error){rejected=error.Code=="DEV_ADVANCE_BOUNDS";}
                Check("invalid-ticks-retain-release-"+i,rejected&&!controller.Client.Exited&&controller.Client.CurrentView==before&&controller.Client.PendingGpuRelease==validRelease);
            }
            host.AdvanceGpuForProbe(1);Check("display-after-request-rejection",controller.Client.CurrentView.Game.Tick==10);
            host.ResizeGpuView(1280,720);host.AdvanceGpuForProbe(1);Check("actual-resized-present",host.GpuObservation is{Width:1280,Height:720});
            host.ResizeGpuView(1920,1080);host.AdvanceGpuForProbe(1);Check("actual-restored-1080-present",host.GpuObservation is{Width:1920,Height:1080});
            host.Click(DevelopmentGameViewHost.PauseId);long tick=host.CurrentGameState.Tick;
            Check("on-demand-complete-diagnostics",host.Accepted.Frame is{Width:256,Height:256}&&host.Accepted.Snapshot.State.Game.State.Tick==tick&&host.Accepted.Snapshot.State.CommandJournal.Count(r=>r.Action=="tick")==tick);
            var pickFrame=host.Accepted.Frame!;byte[] ids=Convert.FromBase64String(pickFrame.ObjectIdsUInt32LittleEndianBase64);int pixel=Enumerable.Range(0,pickFrame.Width*pickFrame.Height).First(i=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan(i*4,4))==1);host.PickGpuForProbe((int)((pixel%pickFrame.Width+.5)*1920/pickFrame.Width),(int)((pixel/pickFrame.Width+.5)*1080/pickFrame.Height));
            Check("normalized-gpu-window-picking",host.InspectorText.Contains("Selected 1:",StringComparison.Ordinal));
            host.Click(DevelopmentGameViewHost.SelectSphereId);host.Click(DevelopmentGameViewHost.SourceId);host.Click(DevelopmentGameViewHost.CaptureId);
            captures.AddRange(host.Captures);string firstCapture=host.Captures.Last();string originalHash=GameFormat.Hash(File.ReadAllBytes(Path.Combine(firstCapture,"game-view-1920x1080.rgba")));
            Check("requested-native-1080-diagnostic",host.GpuDiagnostics is{ReadbackBytes:8294400,Captures:1}&&host.SourceText.Contains("CreateScene",StringComparison.Ordinal)&&new FileInfo(Path.Combine(firstCapture,"snapshot.json")).Length<=DevelopmentFormat.MaximumBytes,"Explicit 8,294,400-byte display artifact is outside bounded Snapshot/IPC; bounded depth/IDs/source remain available.");
            var connection=host.GpuConnectionId;int pid=controller.Client.ProcessId;string state=DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot);
            host.Click(DevelopmentGameViewHost.RestartId);
            host.DrainGpuPresentsForProbe();Check("actual-runner-restart-reconnect",controller.Client.ProcessId!=pid&&host.GpuConnectionId!=connection&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0}&&DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot)==state);
            string restoredHash=host.CaptureGpuDiagnostic(Path.Combine(config.Output,"restart-display"));Check("restart-display-pixels-identical",restoredHash==originalHash);
            connection=host.GpuConnectionId;long epoch=controller.Client.CurrentView.RenderEpoch;host.Click(DevelopmentGameViewHost.TextureId);
            Check("visual-reload-reconnect",host.GpuConnectionId!=connection&&controller.Client.CurrentView.RenderEpoch==epoch+1&&host.CurrentGameState.Tick==tick);
            string changedHash=host.CaptureGpuDiagnostic(Path.Combine(config.Output,"texture-display"));Check("visual-reload-actual-pixels-change",changedHash!=restoredHash);
            pid=controller.Client.ProcessId;var failed=controller.Rebuild("public static class ReloadGameplay { broken syntax }","exact").GetAwaiter().GetResult();
            Check("failed-build-keeps-runner",failed.Status=="failed"&&controller.Client.ProcessId==pid&&!controller.Client.Exited);
            Check("failed-build-keeps-display",host.CaptureGpuDiagnostic(Path.Combine(config.Output,"failed-build-display"))==changedHash);
            // Stop Runner acquires the latest complete checkpoint before process termination.
            controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();pid=controller.Client.ProcessId;host.AdvanceGpuForProbe(3);tick=host.CurrentGameState.Tick;host.Click(DevelopmentGameViewHost.KillId);
            Check("stop-runner-current-state-saved",controller.Client.Exited&&host.Accepted.Snapshot.State.Game.State.Tick==tick);
            host.Click(DevelopmentGameViewHost.RestartId);host.DrainGpuPresentsForProbe();Check("stopped-runner-redisplay",controller.Client.ProcessId!=pid&&host.CurrentGameState.Tick==tick&&host.GpuObservation is{PresentCount:>0});
            if(pipeline is not null)
            {
                connection=host.GpuConnectionId;var reply=controller.Client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(DevelopmentPipelineProbe.ReadPayload(pipeline),controller.Client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
                Check("pipeline-exchange",reply.Status=="ok");host.RefreshGpuForProbe();
                Check("native-1080-pipeline-display",host.GpuConnectionId!=connection&&host.GpuObservation is{Width:1920,Height:1080}&&reply.Frame!.Width<=256&&reply.Frame.Height<=256);
                captures.Add(Path.Combine(config.Output,"pipeline-display"));host.CaptureGpuDiagnostic(captures.Last());
            }
            if(performance)Measure();
            Check("all-normal-presents-image-zero",host.GpuObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuRetirements.All(r=>r.Observation.ImageReadbackBytes==0&&r.Observation.CpuImageTransferBytes==0));
            Check("gpu-display-uses-no-gdi-image",host.GdiScanlines==0);

            void Measure()
            {
                host.EnableGpuPresentTimingForProbe();host.Click(DevelopmentGameViewHost.PlayId);host.WaitPending();
                var warm=Stopwatch.StartNew();while(warm.Elapsed.TotalSeconds<5){Pump();Thread.Sleep(1);}
                host.DrainGpuPresentsForProbe();long start=Stopwatch.GetTimestamp();int initial=(int)host.GpuObservation!.PresentCount;long initialTick=host.CurrentGameState.Tick;long diagnostics=host.GpuDiagnostics!.ReadbackBytes;
                var watch=Stopwatch.StartNew();while(watch.Elapsed.TotalSeconds<55)
                {
                    Pump();Thread.Sleep(1);
                }
                host.StopAutomaticForProbe();long end=Stopwatch.GetTimestamp();int presents=(int)host.GpuObservation!.PresentCount-initial;long ticks=host.CurrentGameState.Tick-initialTick;
                long[] times=host.GpuPresentTimesForProbe().Where(t=>t>start&&t<=end).ToArray();
                if(times.Length!=presents||times.Length<2||host.GpuObservation!.PendingPresentCount!=0)throw new GameException("DEV_GPU_PERFORMANCE_COUNT");
                double seconds=(end-start)/(double)Stopwatch.Frequency;double[] gaps=times.Zip(times.Skip(1),(a,b)=>(b-a)*1000.0/Stopwatch.Frequency).Order().ToArray();var obs=host.GpuObservation!;
                var report=new DevelopmentGpuPerformance(config.Runtime,5,55,seconds,presents,presents/seconds,presents/seconds>=60,ticks,ticks/seconds,gaps.Average(),gaps[(int)Math.Ceiling(gaps.Length*.95)-1],gaps[^1],gaps.Count(g=>g>100),obs.ImageReadbackBytes,obs.CpuImageTransferBytes,host.GpuDiagnostics!.ReadbackBytes-diagnostics,$"Successful vkQueuePresentKHR plus observed maintenance1 resource-retirement Fence receipts. Final drain is timed; no extra measurement frame. These fences do not prove physical presentation/scanout completion. Fixed {SpherePhysics.TicksPerSecond(host.CurrentGameState.PhysicsContract)} Hz simulation, 4096 idle tape; 60 receipts/s target retained.");
                File.WriteAllText(Path.Combine(config.Output,"gpu-performance.json"),JsonSerializer.Serialize(report,DevelopmentGpuProbeJson.Default.DevelopmentGpuPerformance),DevelopmentFormat.Utf8);
                Check("continuous-present-observed",presents>0&&ticks>0&&report.ImageReadbackBytes==0&&report.CpuImageTransferBytes==0&&report.DiagnosticBytes==0);
                host.Click(DevelopmentGameViewHost.PauseId);host.Click(DevelopmentGameViewHost.CaptureId);captures.Add(host.Captures.Last());
                Check("long-complete-checkpoint",host.Accepted.Snapshot.State.CommandJournal.Count(r=>r.Action=="tick")==host.CurrentGameState.Tick);
                void Pump(){host.PumpMessages();host.TimerMessage();if(host.LastError is not null)throw new GameException(host.LastError);}
            }
        }
        var retirements=JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(config.Output,"gpu-consumer-retirements.json")),DevelopmentGpuViewJson.Default.DevelopmentGpuConsumerRetirementArray)!;
        Check("all-consumer-resources-reclaimed",retirements.Length>=4&&retirements.All(r=>r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}&&r.Resources.Created==r.Resources.Destroyed&&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed&&r.Observation.PendingPresentCount==0&&r.Observation.QueuedPresentCount==r.Observation.PresentCount&&r.Observation.PresentFenceCompletions>=r.Observation.PresentCount&&r.Observation.PresentFenceWaits<=r.Observation.PresentFenceCompletions));
    }
}
