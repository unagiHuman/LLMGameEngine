using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

// An already-owned Plan is the input. No special AO/SSR branch exists in the game renderer.
internal static class DevelopmentScreenPipelineProbe
{
    internal static Task Run(DevelopmentController controller,DevelopmentConfiguration config,
        List<GameCheck> checks,List<string> captures,string? pipeline,bool deferred=false)
    {
        void Check(string name,bool passed,string detail="")
        {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_SCREEN_PIPELINE_"+name);}
        if(config.Cpu||!config.GpuDisplay||pipeline is null)throw new GameException("DEV_SCREEN_PIPELINE_GPU_PAYLOAD_REQUIRED");
        byte[] payload=DevelopmentPipelineProbe.ReadPayload(pipeline);
        var package=DevelopmentPipelinePackage.Load(payload);var plan=package.ColorPipeline??throw new GameException("DEV_SCREEN_PIPELINE_PLAN_REQUIRED");
        using(var declaration=JsonDocument.Parse(ColorPipelineJson.Write(plan)))
            Check(deferred?"deferred-owned-plan10":"screen-owned-plan9",package.PayloadVersion==(deferred?4:3)&&declaration.RootElement.GetProperty("schemaVersion").GetInt32()==(deferred?10:9)&&payload.Length<=524288);
        if(deferred)Check("deferred-owned-same-gbuffer-guides",package.Deferred is{Guides:not null}&&payload.AsSpan(0,4).SequenceEqual("DPV5"u8));
        var histories=plan.InspectHistory();
        Check("screen-four-signal-guide-histories",histories.Length==4&&histories.Count(h=>h.Space==ShaderSemantic.None)==3&&histories.Count(h=>h.Space==ShaderSemantic.LinearColor)==1);
        Check("screen-relative-resource-and-motion",plan.InspectBuffers().Any(b=>b.Extent.RelativeLevel>0)&&plan.Inspect().Any(p=>p.Samples.Any(s=>s.Kind==RenderMotionSampling.Kind)));
        Check("screen-bounded-diagnostic-settings",package.Settings.OutputWidth<=256&&package.Settings.OutputHeight<=256&&package.Settings.RenderWidth<=256&&package.Settings.RenderHeight<=256);
        var client=controller.Client;var initial=client.Accepted;int originalPid=client.ProcessId;
        string Game(DevReply reply)=>JsonSerializer.Serialize(reply.Snapshot.State.Game,GameJson.Default.GameSave);
        JsonDocument Observation(DevReply reply)=>JsonDocument.Parse(reply.Frame?.RendererObservationJson??throw new GameException("DEV_SCREEN_PIPELINE_FRAME_REQUIRED"));
        long[] HistoryFrames(DevReply reply)
        {using var d=Observation(reply);return d.RootElement.GetProperty("temporalHistory").GetProperty("caches").EnumerateArray().Select(h=>h.GetProperty("frames").GetInt64()).ToArray();}
        bool HasMotion(DevReply reply,bool cold)
        {
            using var d=Observation(reply);var h=d.RootElement.GetProperty("temporalHistory");
            return h.TryGetProperty("motion",out var m)&&m.GetProperty("frames").GetInt64()>0&&m.GetProperty("objectCount").GetInt32()>0
                &&m.GetProperty("reprojectionValid").GetBoolean()!=cold&&(cold||m.GetProperty("matchedObjects").GetInt32()>0);
        }
        void Owned(DevReply reply)
        {
            var asset=reply.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline");
            Check("screen-owned-asset-"+reply.ProcessId,asset.EncodingVersion==1&&asset.LogicalBytes==payload.Length&&Convert.FromBase64String(asset.PayloadBase64).AsSpan().SequenceEqual(payload));
            using var d=Observation(reply);var root=d.RootElement;var actual=root.GetProperty("colorPlan");
            bool exact=root.GetProperty("pipelinePayloadSha256").GetString()==package.PayloadSha256&&root.GetProperty("pipelinePayloadVersion").GetInt32()==package.PayloadVersion
                &&actual.GetProperty("storageBufferBudget").GetInt64()==plan.StorageBufferBudget
                &&actual.GetProperty("passes").EnumerateArray().Select(p=>p.GetProperty("id").GetString()).SequenceEqual(plan.Inspect().Select(p=>p.Id));
            var observed=actual.GetProperty("buffers").EnumerateArray().ToArray();var expected=plan.InspectBuffers();exact&=observed.Length==expected.Length;
            for(int i=0;exact&&i<expected.Length;i++)exact=observed[i].GetProperty("resource").GetString()==expected[i].Resource
                &&observed[i].GetProperty("renderLevel").GetInt32()==expected[i].Extent.RelativeLevel&&observed[i].GetProperty("width").GetInt32()==expected[i].Extent.Width&&observed[i].GetProperty("height").GetInt32()==expected[i].Extent.Height;
            Check("screen-plan-resource-provenance-"+reply.ProcessId,exact);
            if(deferred)
            {
                var source=package.Deferred!;var observedSource=root.GetProperty("deferred");
                bool matches=observedSource.GetProperty("geometryKind").GetString()=="Deferred"
                    &&observedSource.GetProperty("geometryId").GetString()==source.Id&&observedSource.GetProperty("sceneId").GetString()==source.SceneId&&observedSource.GetProperty("viewId").GetString()==source.ViewId
                    &&observedSource.GetProperty("layoutSha256").GetString()==source.Layout.ContentSha256&&observedSource.GetProperty("defaultGeometryCacheKey").GetString()==source.DefaultGeometry.Manifest.CacheKey
                    &&observedSource.GetProperty("lightingCacheKey").GetString()==source.Lighting.Manifest.CacheKey&&observedSource.GetProperty("guidesCacheKey").GetString()==source.Guides!.Manifest.CacheKey
                    &&observedSource.GetProperty("guidesEnabled").GetBoolean();
                Check("deferred-producer-and-layout-provenance-"+reply.ProcessId,matches);
                var geometry=observedSource.GetProperty("geometry");var lighting=observedSource.GetProperty("lighting");var guides=observedSource.GetProperty("guides");
                long drawRevision=geometry.GetProperty("drawRevision").GetInt64();
                Check("deferred-same-completed-frame-producers-"+reply.ProcessId,drawRevision>0&&geometry.GetProperty("completedSubmission").GetInt64()>0
                    &&geometry.GetProperty("id").GetString()==source.Id&&geometry.GetProperty("width").GetInt32()==package.Settings.RenderWidth&&geometry.GetProperty("height").GetInt32()==package.Settings.RenderHeight
                    &&lighting.GetProperty("sourceDrawRevision").GetInt64()==drawRevision&&guides.GetProperty("sourceDrawRevision").GetInt64()==drawRevision
                    &&lighting.GetProperty("sourceId").GetString()==source.Id&&guides.GetProperty("sourceId").GetString()==source.Id
                    &&lighting.GetProperty("packageCacheKey").GetString()==source.Lighting.Manifest.CacheKey&&guides.GetProperty("packageCacheKey").GetString()==source.Guides!.Manifest.CacheKey
                    &&lighting.GetProperty("outputBuffer").GetUInt64()!=0&&guides.GetProperty("outputBuffer").GetUInt64()!=0
                    &&geometry.GetProperty("images").EnumerateArray().All(i=>i.GetProperty("image").GetUInt64()!=0&&i.GetProperty("view").GetUInt64()!=0));
                byte[] depth=Convert.FromBase64String(reply.Frame!.DepthFloat32LittleEndianBase64),ids=Convert.FromBase64String(reply.Frame.ObjectIdsUInt32LittleEndianBase64);
                bool covered=false;for(int i=0;i<depth.Length;i+=4)covered|=System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(depth.AsSpan(i))<1f&&System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan(i))!=0;
                Check("deferred-full-diagnostic-gbuffer-coverage-"+reply.ProcessId,covered&&observedSource.GetProperty("diagnosticShadowKind").GetString()=="legacy-absent-clear-one");
            }
            Check("screen-history-policy-"+reply.ProcessId,root.GetProperty("temporalHistory").GetProperty("persistence").GetString()=="plan-only-reset-on-renderer-create"&&!root.GetProperty("temporalHistory").GetProperty("crossRunnerColorIdentity").GetBoolean());
        }
        // SharedGpuPresenter and the HWND belong to this calling thread. Awaiting runner I/O
        // inside the probe would resume on a pool thread and violate their production contract.
        var applied=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(payload,initial.Snapshot.State.RenderEpoch)).GetAwaiter().GetResult();
        Check("screen-real-asset-exchange",applied.Status=="ok"&&applied.AssetUpdate is{Applied:true}&&client.ProcessId==originalPid&&applied.Snapshot.State.RenderEpoch==initial.Snapshot.State.RenderEpoch+1,applied.Code??"Owned candidate applied");
        Check("screen-simulation-held",Game(applied)==Game(initial)&&applied.Snapshot.State.CodeEpoch==initial.Snapshot.State.CodeEpoch&&applied.Snapshot.State.SimEpoch==initial.Snapshot.State.SimEpoch);
        Check("screen-initial-cache-and-motion-cold",HistoryFrames(applied).All(f=>f==1)&&HasMotion(applied,true));Owned(applied);
        using(var host=new DevelopmentGameViewHost(config,controller,false))
        {
            host.DrainGpuPresentsForProbe();
            string GpuState()=> $"runner={controller.Client.ProcessId}; Tick={host.CurrentGameState.Tick}; connection={host.GpuConnectionId}; size={host.GpuObservation?.Width}x{host.GpuObservation?.Height}; Present={host.GpuObservation?.PresentCount}; imageReadback={host.GpuObservation?.ImageReadbackBytes}; imageTransfer={host.GpuObservation?.CpuImageTransferBytes}; captures={host.GpuDiagnostics?.Captures}; diagnosticReadback={host.GpuDiagnostics?.ReadbackBytes}";
            Check("screen-console-1080p-present",host.HasNativeWindow&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0},GpuState());
            int switchesBeforePlay=controller.Switches.Count;var clientBeforePlay=client;
            controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();host.DrainGpuPresentsForProbe();
            // Play may rebuild an exact candidate when the current products or source inventory
            // changed. Its accepted client and the new consumer have their own Present counter.
            client=controller.Client;int activePid=client.ProcessId;
            int playSwitches=ReferenceEquals(clientBeforePlay,client)?0:1;
            Check("screen-play-preserved-state-and-active-runner",controller.Switches.Count-switchesBeforePlay==playSwitches&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(applied.Snapshot),$"originalRunner={originalPid}; activeRunner={activePid}; exactPlaySwitches={playSwitches}; {GpuState()}");
            long playbackInitialTick=host.CurrentGameState.Tick;long playbackInitialPresents=host.GpuObservation!.PresentCount;
            for(int i=0;i<3;i++)host.AdvanceGpuForProbe(1);
            host.DrainGpuPresentsForProbe();
            Check("screen-moving-gpu-display-zero-transfer",host.CurrentGameState.Tick-playbackInitialTick==3&&host.GpuObservation!.PresentCount-playbackInitialPresents==3&&host.GpuObservation is{Width:1920,Height:1080,ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuDiagnostics is{Captures:0,ReadbackBytes:0},$"initialTick={playbackInitialTick}; initialPresent={playbackInitialPresents}; requiredTickDelta=3; requiredPresentDelta=3; {GpuState()}");
            if(deferred)
            {
                // This changes the actual child HWND/swapchain extent. The shared producer
                // remains 1920x1080 and the consumer scales it into the Game View region.
                var resizeConnection=host.GpuConnectionId;long resizePresents=host.GpuObservation!.PresentCount;
                host.ResizeGpuView(1280,720);host.AdvanceGpuForProbe(1);host.DrainGpuPresentsForProbe();
                Check("deferred-game-view-resized-present",host.GpuConnectionId==resizeConnection&&host.GpuObservation is{Width:1280,Height:720,ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuObservation.PresentCount==resizePresents+1,GpuState());
                host.ResizeGpuView(1920,1080);host.AdvanceGpuForProbe(1);host.DrainGpuPresentsForProbe();
                Check("deferred-game-view-restored-1080p-present",host.GpuConnectionId==resizeConnection&&host.GpuObservation is{Width:1920,Height:1080,ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuObservation.PresentCount==resizePresents+2,GpuState());
            }
            host.Click(DevelopmentGameViewHost.PauseId);var paused=host.Accepted;
            var before=HistoryFrames(paused);var captured=client.Request("capture").GetAwaiter().GetResult();
            Check("screen-diagnostic-same-frame-nonadvance",HistoryFrames(captured).SequenceEqual(before)&&captured.Frame!.Key.ColorSha256==paused.Frame!.Key.ColorSha256&&HasMotion(captured,false),$"pausedHistory=[{string.Join(',',before)}]; capturedHistory=[{string.Join(',',HistoryFrames(captured))}]; motionWarm={HasMotion(captured,false)}; pausedColor={paused.Frame?.Key.ColorSha256}; capturedColor={captured.Frame?.Key.ColorSha256}");
            Owned(captured);DevelopmentClient.ValidatePlanesAndSource(captured.Frame!);
            string savePath=Path.Combine(config.Output,"screen-pipeline-snapshot.json");DevelopmentFormat.WriteSnapshot(savePath,captured.Snapshot);
            var saved=DevelopmentFormat.ReadSnapshot(savePath);string savedState=DevelopmentFormat.SnapshotJson(saved);
            Check("screen-complete-saved-state",savedState==DevelopmentFormat.SnapshotJson(captured.Snapshot)&&new FileInfo(savePath).Length<=DevelopmentFormat.MaximumBytes&&saved.State.CommandJournal.Count(r=>r.Action=="tick")==3+(deferred?2:0));
            using(var peer=controller.StartPeer(saved).GetAwaiter().GetResult())
            using(var coldPeer=controller.StartPeer(saved).GetAwaiter().GetResult())
            {
                var a=peer.Synchronize().GetAwaiter().GetResult();var b=coldPeer.Synchronize().GetAwaiter().GetResult();
                Check("screen-independent-cold-processes",peer.ProcessId!=activePid&&coldPeer.ProcessId!=activePid&&peer.ProcessId!=coldPeer.ProcessId&&DevelopmentFormat.SnapshotJson(a.Snapshot)==savedState&&DevelopmentFormat.SnapshotJson(b.Snapshot)==savedState,$"activeRunner={activePid}; peer={peer.ProcessId}; coldPeer={coldPeer.ProcessId}");
                Check("screen-cold-history-not-pixels-checkpoint",HistoryFrames(a).All(f=>f==1)&&HistoryFrames(b).All(f=>f==1)&&HasMotion(a,true)&&HasMotion(b,true));
                Check("screen-cold-image-reproducible",a.Frame!.Key.ColorSha256==b.Frame!.Key.ColorSha256&&a.Frame.Key.DepthSha256==captured.Frame!.Key.DepthSha256&&a.Frame.Key.ObjectIdsSha256==captured.Frame.Key.ObjectIdsSha256);
                Owned(a);Owned(b);_=peer.Request("exit").GetAwaiter().GetResult();_=coldPeer.Request("exit").GetAwaiter().GetResult();
            }
            string warmPath=Path.Combine(config.Output,"screen-warm-display");_=host.CaptureGpuDiagnostic(warmPath);captures.Add(warmPath);
            Check("screen-requested-display-diagnostic",host.GpuDiagnostics is{Captures:1,ReadbackBytes:8294400},GpuState());
            var oldConnection=host.GpuConnectionId;long epoch=client.CurrentView.RenderEpoch;long tick=host.CurrentGameState.Tick;
            var reloaded=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(payload,epoch)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
            Check("screen-successful-reload-cold-reconnect",reloaded.Status=="ok"&&reloaded.Snapshot.State.RenderEpoch==epoch+1&&host.GpuConnectionId!=oldConnection&&host.CurrentGameState.Tick==tick&&HistoryFrames(reloaded).All(f=>f==1),$"status={reloaded.Status}; priorEpoch={epoch}; epoch={reloaded.Snapshot.State.RenderEpoch}; priorConnection={oldConnection}; priorTick={tick}; history=[{string.Join(',',HistoryFrames(reloaded))}]; {GpuState()}");
            string reloadPath=Path.Combine(config.Output,"screen-reload-cold-display");string coldDisplay=host.CaptureGpuDiagnostic(reloadPath);captures.Add(reloadPath);
            oldConnection=host.GpuConnectionId;int oldPid=controller.Client.ProcessId;string restartState=DevelopmentFormat.SnapshotJson(controller.Client.Accepted.Snapshot);
            host.Click(DevelopmentGameViewHost.RestartId);
            Check("screen-restart-state-reconnect",controller.Client.ProcessId!=oldPid&&host.GpuConnectionId!=oldConnection&&DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot)==restartState&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0},$"priorRunner={oldPid}; priorConnection={oldConnection}; snapshotSame={DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot)==restartState}; {GpuState()}");
            Check("screen-restart-diagnostic-cold",HistoryFrames(host.Accepted).All(f=>f==1)&&HasMotion(host.Accepted,true));
            string restartPath=Path.Combine(config.Output,"screen-restart-cold-display");Check("screen-restart-cold-display-reproducible",host.CaptureGpuDiagnostic(restartPath)==coldDisplay,"Compare equal cold accumulation schedules, never a warm frame against restored cold pixels.");captures.Add(restartPath);
            client=controller.Client;var held=client.Accepted;string state=DevelopmentFormat.SnapshotJson(held.Snapshot);string frame=JsonSerializer.Serialize(held.Frame,DevelopmentJson.Default.DevFrameBundle);var history=HistoryFrames(held);oldConnection=host.GpuConnectionId;epoch=client.CurrentView.RenderEpoch;
            byte[] malformed=payload.ToArray();malformed[0]^=1;
            var rejected=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(malformed,epoch)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
            Check("screen-invalid-candidate-old-state-and-cache",rejected.Status=="rejected"&&!client.Exited&&DevelopmentFormat.SnapshotJson(rejected.Snapshot)==state&&JsonSerializer.Serialize(rejected.Frame,DevelopmentJson.Default.DevFrameBundle)==frame&&HistoryFrames(rejected).SequenceEqual(history));
            Check("screen-invalid-candidate-keeps-gpu-connection",host.GpuConnectionId==oldConnection&&client.CurrentView.RenderEpoch==epoch&&host.GpuObservation is{PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0},$"priorConnection={oldConnection}; priorEpoch={epoch}; epoch={client.CurrentView.RenderEpoch}; {GpuState()}");
            Check("screen-gpu-no-gdi-copy",host.GdiScanlines==0);host.Dispose();
            Check("screen-consumer-resources-reclaimed",host.GpuRetirements.Count==3+playSwitches&&host.GpuRetirements.All(r=>r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}&&r.Resources.Created==r.Resources.Destroyed&&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed),$"expectedConsumers={3+playSwitches}; actualConsumers={host.GpuRetirements.Count}; retirements="+string.Join("; ",host.GpuRetirements.Select(r=>$"pid={r.ProducerProcessId}, live={r.Resources.Live}, allocation={r.Resources.AllocationBytes}, created/destroyed={r.Resources.Created}/{r.Resources.Destroyed}, handles={r.Resources.NtHandlesOpened}/{r.Resources.NtHandlesClosed}, idle={r.Resources.IdleResult}, destroyed={r.Resources.DeviceDestroyed}")));
        }
        return Task.CompletedTask;
    }
}
