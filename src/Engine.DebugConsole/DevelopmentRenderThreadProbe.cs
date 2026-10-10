using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

/// <summary>Short real Console/Runner integration; wire exchange stays serial and optional frame tickets are bounded separately.</summary>
internal static class DevelopmentRenderThreadProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,
        List<string> captures,string pipelinePath)
    {
        void Check(string name,bool passed,string detail="")
        {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_RENDER_THREAD_CONSOLE_"+name);}
        Check("explicit-threaded-fixed-product-scope",config.Runtime=="CoreCLR"&&!config.Cpu&&config.GpuDisplay&&config.BuiltRunner is not null
            &&Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_RENDER_THREAD")=="1",
            "Explicit probe uses a private copy of built CoreCLR products; no Restore/Build, current Source inventory remains a mutation guard.");
        byte[] baseline=DevelopmentPipelineProbe.ReadPayload(pipelinePath);
        bool asyncFrames=Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_ASYNC_GPU")=="1";
        var package=DevelopmentPipelinePackage.Load(baseline);
        Check("bounded-owned-pipeline",package.Settings.RenderWidth<=256&&package.Settings.RenderHeight<=256,
            "Diagnostic package dimensions retain existing limits; shared producer owns separate 1920x1080 resources.");
        if(config.Water is not null)Check("water-four-history-coverage",package.ColorPipeline?.InspectHistory().Length==4,
            asyncFrames?"Foam, previous vertices, packed surface and HDR exercise real temporal GPU capacity two.":"Foam, previous vertices, packed surface and HDR exercise the ordinary single-GPU-frame path.");
        var client=controller.Client;
        Check("real-separate-producer",client.ProcessId!=Environment.ProcessId&&client.Accepted.ProcessId==client.ProcessId);
        var applied=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(baseline,client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
        Check("initial-owned-asset-applied",applied.Status=="ok"&&applied.AssetUpdate is{Applied:true},applied.Code??"");
        using var host=new DevelopmentGameViewHost(config,controller,false);
        if(asyncFrames)host.SetAutomaticTicksForProbe(false); // Finite ticket schedule; the real window/Present stays enabled.
        host.SetAutomaticGiPollingForProbe(false);host.DrainGpuPresentsForProbe();
        Check("actual-console-1080p-present",host.HasNativeWindow&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0}
            &&host.GdiScanlines==0);
        Owner(client,false,"initial-owner");

        host.Click(DevelopmentGameViewHost.PlayId);host.WaitPending();client=controller.Client;
        long initialTick=client.CurrentView.Game.Tick;
        var slots=new HashSet<int>();
        if(asyncFrames)
        {
            Check("async-capability-two",client.AsyncGpuFrames&&client.Accepted.Capabilities.AsyncGpuFrameCapacity==2);
            int overlap=0;
            for(int pair=0;pair<3;pair++)
            {
                var displayed=client.CurrentView;
                var first=client.SubmitGpuFrame(1).GetAwaiter().GetResult();
                var second=client.SubmitGpuFrame(1).GetAwaiter().GetResult();
                Check("two-owned-scenes-before-completion-"+pair,client.PendingGpuFrames==2&&client.OutstandingGpuFrames==2
                    &&client.CurrentView==displayed&&client.ScheduledView.Game.Tick==displayed.Game.Tick+2
                    &&first.Submission?.SubmitSequence<second.Submission?.SubmitSequence);
                var scheduled=client.ScheduledView;bool capacityRejected=false;
                try{client.SubmitGpuFrame(1).GetAwaiter().GetResult();}catch(GameException error)when(error.Code=="DEV_GPU_FRAME_CAPACITY"){capacityRejected=true;}
                Check("third-ticket-rejected-keeps-authority-"+pair,capacityRejected&&!client.Exited&&client.PendingGpuFrames==2
                    &&client.ScheduledView==scheduled&&client.CurrentView==displayed);
                Check("first-exact-fifo-completion-"+pair,host.CompleteAsyncGpuForProbe()&&client.PendingGpuFrames==1
                    &&client.CurrentView.Game.Tick==displayed.Game.Tick+1&&client.ScheduledView==scheduled&&client.OutstandingGpuFrames==2);
                slots.Add(host.GpuSlot);
                var firstExecution=client.GpuReply!.Frame!.Execution!;
                if(second.Submission!.SubmittedAtTicks<firstExecution.CompletedTicks)overlap++;
                Check("owned-water-clock-packet-"+pair,config.Water is null||firstExecution.ParameterUpdates==2);
                Check("second-exact-fifo-completion-"+pair,host.CompleteAsyncGpuForProbe()&&client.PendingGpuFrames==0
                    &&client.CurrentView==scheduled);slots.Add(host.GpuSlot);
                client.FlushGpuReleases().GetAwaiter().GetResult();
                Check("exact-release-returns-both-reservations-"+pair,client.OutstandingGpuFrames==0&&client.PendingGpuRelease is null);
            }
            Check("runner-authoring-overlaps-gpu-fence",overlap>0,"Second submit begins before the first owner Fence completion; bounded metadata timestamps, not scanout timing.");
            // A reliable UI control must drain both admitted scenes rather than dropping
            // either scene/slot or synchronizing a newer Snapshot with an older Frame.
            long controlTick=client.ScheduledView.Game.Tick;
            host.SubmitAsyncGpuForProbe(1);host.SubmitAsyncGpuForProbe(1);
            host.Click(DevelopmentGameViewHost.PauseId);
            Check("pause-control-drains-two-and-releases",client.PendingGpuFrames==0&&client.OutstandingGpuFrames==0
                &&client.PendingGpuRelease is null&&client.CurrentView.Game.Tick==controlTick+2
                &&client.Accepted.Snapshot.State.Game.State.Tick==controlTick+2&&client.CurrentView.RunMode=="paused"
                &&client.PeakOutstandingGpuFrames==2);
        }
        else for(int i=0;i<6;i++){host.AdvanceGpuForProbe(1);slots.Add(host.GpuSlot);}
        host.StopAutomaticForProbe();host.Click(DevelopmentGameViewHost.PauseId);host.DrainGpuPresentsForProbe();
        Check("play-six-ticks-three-slots-zero-images",client.CurrentView.Game.Tick>=initialTick+6&&slots.SetEquals([0,1,2])
            &&host.GpuObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuDiagnostics is{Captures:0,ReadbackBytes:0}
            &&host.GdiScanlines==0,asyncFrames?"Two admitted temporal sea scenes use separate completion metadata and exact Present/Release, with no normal pixel transfer.":"The Console still waits for each completed producer reply; this does not certify overlapping Console GPU frames.");
        string firstCapture=Path.Combine(config.Output,"threaded-play-display");_=host.CaptureGpuDiagnostic(firstCapture);captures.Add(firstCapture);
        Check("explicit-diagnostic-separated",host.GpuDiagnostics is{Captures:1,ReadbackBytes:8294400});

        var held=client.Accepted;string heldState=DevelopmentFormat.SnapshotJson(held.Snapshot);
        string heldFrame=JsonSerializer.Serialize(held.Frame,DevelopmentJson.Default.DevFrameBundle);
        Guid? heldConnection=host.GpuConnectionId;byte[] malformed=baseline.ToArray();malformed[0]^=1;
        var rejected=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(malformed,client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
        Check("failed-asset-keeps-old-state-frame-connection",rejected.Status=="rejected"&&DevelopmentFormat.SnapshotJson(rejected.Snapshot)==heldState
            &&JsonSerializer.Serialize(rejected.Frame,DevelopmentJson.Default.DevFrameBundle)==heldFrame&&host.GpuConnectionId==heldConnection&&!client.Exited,
            rejected.Code??"Malformed complete candidate is rejected without replacing the accepted owner.");

        long epoch=client.CurrentView.RenderEpoch;int pid=client.ProcessId;
        host.SetPipelineReloadFile(pipelinePath);host.Click(DevelopmentGameViewHost.PipelineReloadId);
        var clock=Stopwatch.StartNew();
        while(host.PipelineReloadInProgress)
        {
            host.PumpMessages();host.TimerMessage();
            if(host.LastError is not null)throw new GameException(host.LastError);
            if(clock.Elapsed>TimeSpan.FromSeconds(90))throw new GameException("DEV_RENDER_THREAD_CONSOLE_RELOAD_TIMEOUT");
            Thread.Sleep(1);
        }
        host.StopAutomaticForProbe();host.DrainGpuPresentsForProbe();client=controller.Client;
        Check("staged-reload-reconnect-same-producer",host.LastPipelineReloadStatus=="applied"&&client.ProcessId==pid&&client.CurrentView.RenderEpoch==epoch+1
            &&host.GpuConnectionId!=heldConnection&&Convert.FromBase64String(client.Accepted.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline").PayloadBase64).SequenceEqual(baseline),
            host.LastPipelineReloadCode??"Private staged preparation hands the idle candidate to the permanent GPU owner; the old producer retires there.");
        Owner(client,false,"replacement-owner");
        if(package.ColorPipeline?.InspectHistory().Length==4)
        {
            using var observation=JsonDocument.Parse(client.Accepted.Frame!.RendererObservationJson);
            Check("diagnostic-four-history-reload",observation.RootElement.GetProperty("computeHistory").GetArrayLength()==4,
                "Diagnostic metadata observes four declared histories; GPU producer ownership is checked separately.");
        }

        string snapshot=DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot);
        string? coldHash=null;
        for(int restart=1;restart<=2;restart++)
        {
            pid=client.ProcessId;heldConnection=host.GpuConnectionId;
            host.Click(DevelopmentGameViewHost.RestartId);host.DrainGpuPresentsForProbe();client=controller.Client;
            Check("exact-cold-restart-"+restart,client.ProcessId!=pid&&host.GpuConnectionId!=heldConnection
                &&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==snapshot
                &&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
            Owner(client,false,"cold-owner-"+restart);
            string capture=Path.Combine(config.Output,"threaded-cold-display-"+restart);string hash=host.CaptureGpuDiagnostic(capture);captures.Add(capture);
            if(coldHash is not null)Check("two-cold-schedules-pixels-identical",hash==coldHash,
                "Two fresh owners render the exact restored Snapshot with the same cold schedule; warm History pixels are not persisted.");
            coldHash=hash;
        }
        if(asyncFrames)
        {
            host.Click(DevelopmentGameViewHost.PlayId);host.WaitPending();
            long closeTick=client.CurrentView.Game.Tick;
            _=client.SubmitGpuFrame(1).GetAwaiter().GetResult();
            var finalSubmit=client.SubmitGpuFrame(1).GetAwaiter().GetResult();
            Check("close-starts-with-two-admitted-tickets",client.PendingGpuFrames==2&&client.OutstandingGpuFrames==2);
            // A real UI Timer starts the asynchronous oldest Complete wire operation.
            // Close then waits that actual Task before publishing/releasing the last
            // completion and draining its successor; no artificial GPU delay or reply.
            host.TimerMessage();host.Dispose();
            Check("close-completion-and-successor-present-release",client.PendingGpuFrames==0&&client.OutstandingGpuFrames==0
                &&client.PendingGpuRelease is null&&client.CurrentView.Game.Tick==closeTick+2
                &&host.GpuRetirements[^1].Observation.LastSequence==finalSubmit.Submission!.FrameSequence,
                "Dispose waited the real in-progress completion route, presented both admitted frames and consumed exact Releases before disconnect.");
        }
        else host.Dispose();
        Check("old-runner-retirement-completed-after-consumer",controller.PendingGpuRetirementCount==0,
            "Successful Restart retains the old connected process until UI-thread consumer disposal and exact Release/gpuDisconnect complete; only then may the old Runner exit.");
        Check("consumer-native-nt-reclaimed",host.GpuRetirements.Count>=3&&host.GpuRetirements.All(r=>
            r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}&&r.Resources.Created==r.Resources.Destroyed
            &&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed&&r.Resources.Submitted==r.Resources.Completed
            &&r.Observation.PendingPresentCount==0&&r.Observation.ImageReadbackBytes==0&&r.Observation.CpuImageTransferBytes==0));

        string[] connections=Directory.EnumerateDirectories(config.Output,"connection-*").Order(StringComparer.Ordinal).ToArray();
        Check("three-actual-runner-generations",connections.Length==3);
        int gpuRetirements=0,handleObservations=0,overlappingOwners=0;
        foreach(string connection in connections)
        {
            using(var shutdown=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(connection,"shutdown.json"))))
                Check("graceful-shutdown-"+Path.GetFileName(connection),shutdown.RootElement.GetProperty("exited").GetBoolean()
                    &&shutdown.RootElement.GetProperty("exitCode").GetInt32()==0&&shutdown.RootElement.GetProperty("operation").GetString()=="graceful exit");
            string evidence=Path.Combine(connection,"runner","renderer-evidence");
            OwnerFile(Path.Combine(evidence,"gpu-render-thread.json"),true,"closed-"+Path.GetFileName(connection));
            Check("no-unrecovered-owner-"+Path.GetFileName(connection),!File.Exists(Path.Combine(evidence,"gpu-unrecovered-owners.json")));
            using(var retired=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(evidence,"renderer-retirements.json"))))
            {
                int localGpu=0;
                foreach(var receipt in retired.RootElement.EnumerateArray())
                {
                    var resource=receipt.GetProperty("resources");
                    Check("producer-native-"+Path.GetFileName(connection)+"-"+resource.GetProperty("created").GetInt64(),NativeClosed(resource)
                        &&receipt.GetProperty("deviceDestroyed").GetBoolean()&&receipt.GetProperty("deviceWaitIdleResult").GetInt32()==0);
                    if(receipt.GetProperty("reason").GetString()!.StartsWith("gpu-",StringComparison.Ordinal))localGpu++;
                }
                Check("producer-gpu-retirement-"+Path.GetFileName(connection),localGpu>0);gpuRetirements+=localGpu;
            }
            foreach(string file in Directory.EnumerateFiles(evidence,"gpu-producer-handles-*.json"))
            {
                using var handles=JsonDocument.Parse(File.ReadAllBytes(file));var value=handles.RootElement;
                Check("producer-export-nt-"+Path.GetFileName(connection)+"-"+Path.GetFileName(file),value.GetProperty("connectionId").ValueKind==JsonValueKind.Null
                    &&value.GetProperty("slotCount").GetInt32()==0&&value.GetProperty("outstandingSlots").GetInt32()==0
                    &&value.GetProperty("exportHandlesOpened").GetInt64()==value.GetProperty("exportHandlesClosed").GetInt64()
                    &&value.GetProperty("processHandlesOpened").GetInt64()==value.GetProperty("processHandlesClosed").GetInt64()
                    &&value.GetProperty("remoteHandlesDuplicated").GetInt64()==value.GetProperty("remoteHandlesAdopted").GetInt64()+value.GetProperty("remoteHandlesRevoked").GetInt64());
                handleObservations++;
            }
            if(asyncFrames)foreach(string file in Directory.EnumerateFiles(evidence,"gpu-frame-owner-*.json"))
            {
                using var receipt=JsonDocument.Parse(File.ReadAllBytes(file));var value=receipt.RootElement;
                var gpu=value.GetProperty("gpu");var temporal=value.GetProperty("temporal");
                Check("temporal-owner-drained-"+Path.GetFileName(connection)+"-"+Path.GetFileName(file),value.GetProperty("failure").ValueKind==JsonValueKind.Null
                    &&gpu.GetProperty("capacity").GetInt32()==2&&gpu.GetProperty("pending").GetInt32()==0
                    &&gpu.GetProperty("submittedFrames").GetInt64()==gpu.GetProperty("completedFrames").GetInt64()
                    &&temporal.GetProperty("pending").GetInt32()==0
                    &&temporal.GetProperty("scheduledHistoryFrames").GetInt64()==temporal.GetProperty("completedHistoryFrames").GetInt64()
                    &&temporal.GetProperty("scheduledTick").GetRawText()==temporal.GetProperty("completedTick").GetRawText());
                if(gpu.GetProperty("peakPending").GetInt32()==2)overlappingOwners++;
            }
        }
        Check("closed-producer-recovery-observations",gpuRetirements>=4&&handleObservations>=4,
            "Per-owner recovery observations can overlap background ledgers; they are not summed as independent native lifetimes.");
        if(asyncFrames)Check("actual-native-gpu-two-pending",overlappingOwners>0,"Retired real Console producer observed peak native pending two, separately from client reservation capacity.");
        Check("focused-console-scope",true,
            asyncFrames?"Windows CoreCLR explicit owner plus async GPU2: real temporal sea, two admitted scenes, capacity rejection, exact FIFO completed State/Frame, queued Pause drain, owned clock packets, explicit Capture, failed Asset old retention, staged Reload/reconnect, two cold Restarts, exact image comparison, Close during the real Complete Task with two admitted frames, zero normal transfer and closed producer/consumer/NT recovery. One wire request/reply at a time; no stable60, arbitrary consumer kill, NativeAOT, SDK or other Target certification.":"Windows CoreCLR explicit dedicated-owner opt-in: real 1080p Game View, six Play ticks, explicit Capture, rejected Asset retention, staged owned Reload/reconnect, two cold Restarts, exact image comparison, normal image transfer zero, producer/consumer/NT recovery and closed owner evidence. Console IPC completes one request at a time and uses GPU capacity one. No Console CPU/GPU overlap, stable60, arbitrary consumer kill, NativeAOT, SDK or other Target certification.");

        void Owner(DevelopmentClient owner,bool closed,string stage)=>OwnerFile(Path.Combine(owner.RunnerOutput,"renderer-evidence","gpu-render-thread.json"),closed,stage,owner.ProcessId);
        void OwnerFile(string file,bool closed,string stage,int? expectedPid=null)
        {
            using var document=JsonDocument.Parse(File.ReadAllBytes(file));var value=document.RootElement;var thread=value.GetProperty("host");
            Check("dedicated-owner-"+stage,value.GetProperty("mode").GetString()=="dedicated-gpu-owner"
                &&(!expectedPid.HasValue||value.GetProperty("processId").GetInt32()==expectedPid.Value)
                &&thread.GetProperty("ownerThreadId").GetInt32()>0&&thread.GetProperty("ownerThreadId").GetInt32()!=value.GetProperty("callerThreadId").GetInt32()
                &&thread.GetProperty("closed").GetBoolean()==closed&&thread.GetProperty("terminalFailure").ValueKind==JsonValueKind.Null,
                file);
            if(closed)Check("owner-drained-"+stage,thread.GetProperty("activeFrames").GetInt32()==0&&thread.GetProperty("queuedFrames").GetInt32()==0
                &&thread.GetProperty("activeControls").GetInt32()==0&&thread.GetProperty("queuedControls").GetInt32()==0&&thread.GetProperty("pendingIdleCandidates").GetInt32()==0
                &&thread.GetProperty("candidateTeardowns").EnumerateArray().All(NativeClosed));
        }
    }

    private static bool NativeClosed(JsonElement resource)=>resource.GetProperty("live").GetInt64()==0&&resource.GetProperty("allocationBytes").GetInt64()==0
        &&resource.GetProperty("created").GetInt64()==resource.GetProperty("destroyed").GetInt64()&&!resource.GetProperty("poisoned").GetBoolean();
}
