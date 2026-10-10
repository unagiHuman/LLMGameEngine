using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

/// <summary>Focused actual Console/Runner water integration. No long-term FPS or general water quality claim.</summary>
internal static class DevelopmentWaterProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,
        List<string> captures,string? baselinePath,string? alternatePath)
    {
        void Check(string name,bool passed,string detail="")
        {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_WATER_PROBE_"+name);}
        if(config.Cpu||!config.GpuDisplay||config.Runtime!="CoreCLR"||config.Water is null||baselinePath is null||alternatePath is null)
            throw new GameException("DEV_WATER_PROBE_INPUT");
        using var waterConfiguration=JsonDocument.Parse(File.ReadAllBytes(config.Water));
        var water=waterConfiguration.RootElement;
        string timePassId=water.TryGetProperty("timePassId",out var timePass)?timePass.GetString()!:"fft-spectrum";
        string? foamTimePassId=water.TryGetProperty("foamTimePassId",out var foamPass)?foamPass.GetString():null;
        bool deformationTemporal=water.TryGetProperty("deformationTemporal",out var temporalFlag)&&temporalFlag.GetBoolean();
        float secondsPerTick=water.TryGetProperty("secondsPerTick",out var timeStep)?timeStep.GetSingle():1f/64f;
        var historySnapshots=new List<FoamHistorySnapshot>();
        byte[] baseline=DevelopmentPipelineProbe.ReadPayload(baselinePath),alternate=DevelopmentPipelineProbe.ReadPayload(alternatePath);
        var package=DevelopmentPipelinePackage.Load(baseline);var alternatePackage=DevelopmentPipelinePackage.Load(alternate);
        string? foamHistoryId=foamTimePassId is null?null:package.ColorPipeline!.InspectHistory().Single(h=>
            h.Source==package.ColorPipeline.Inspect().Single(p=>p.Id=="user-"+foamTimePassId).Output).Id;
        Check("water-owned-same-topology-optics-fixtures",package.Settings.RenderWidth<=256&&package.Settings.RenderHeight<=256
            &&package.ColorPipeline!.InspectGeometryInputs().Single().MeshId=="game-sphere"&&package.Deferred!.Layers.Count==1
            &&package.Deferred.Layout.ContentSha256==alternatePackage.Deferred!.Layout.ContentSha256
            &&package.ColorPipeline.InspectGeometryInputs().SequenceEqual(alternatePackage.ColorPipeline!.InspectGeometryInputs())
            &&!baseline.SequenceEqual(alternate),"Diagnostic DPV remains bounded; the shared producer creates its own real 1920x1080 resources.");
        if(deformationTemporal)
        {
            Check("water-owned-four-history-world-grid",package.ColorPipeline!.InspectHistory().Length==4
                &&package.ColorPipeline.InspectGeometryInputs().Single().WorldGrid is{ObjectId:1}
                &&package.Deferred!.Layout.Attachments.Any(a=>a.Id=="surface-uv"&&a.StorageFormat==RenderGBufferAttachmentFormat.Rg32Float)
                &&package.ColorPipeline.InspectHistory().Count(h=>h.Space==ShaderSemantic.LinearColor)==1,
                "Foam, successful previous vertices, packed surface and linear HDR use four existing History slots; no new capacity is enabled.");
            var passes=package.ColorPipeline.Inspect();var hdr=package.ColorPipeline.InspectHistory().Single(h=>h.Space==ShaderSemantic.LinearColor);
            var tone=passes.Single(p=>p.Id=="user-target-tone"&&p.Kind=="tone");var bloom=passes.SingleOrDefault(p=>p.Id=="user-target-bloom"&&p.Kind=="bloom");
            var resolve=passes.Single(p=>p.Output==hdr.Source);
            Check("water-owned-hdr-history-before-target-post",hdr.Source==(bloom?.Input??tone.Input)
                &&hdr.Source!=package.ColorPipeline.OutputResource&&resolve.Kind=="shader"&&resolve.OutputSpace==ShaderSemantic.LinearColor
                &&resolve.Samples.Any(s=>s.Kind=="colorBuffer"&&s.Resource==hdr.Resource),
                "HDR History stores the authored resolve before Target Bloom/Tone/FXAA; the final display resource is sRGB and follows the validated Target chain.");
        }
        var client=controller.Client;
        Check("water-opt-in-scene-owned-visual",client.Accepted.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="mesh"&&a.StableId=="game-sphere")
            .SourceDescriptor.StartsWith("water-recipe:",StringComparison.Ordinal));
        var applied=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(baseline,client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
        Check("water-initial-owned-asset",applied.Status=="ok"&&applied.AssetUpdate is{Applied:true},applied.Code??"");
        var firstHistory=ReadFoamHistory(applied,"initial-owner");
        var initialTemporal=ReadTemporalHistories(applied,"initial-owner");
        using var host=new DevelopmentGameViewHost(config,controller,false);
        host.SetAutomaticGiPollingForProbe(false);host.DrainGpuPresentsForProbe();
        Check("water-console-real-1080p-present",host.HasNativeWindow&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
        host.Click(DevelopmentGameViewHost.PlayId);host.WaitPending();client=controller.Client;
        long initialTick=client.CurrentView.Game.Tick;
        for(int i=0;i<6;i++)host.AdvanceGpuForProbe(1);
        host.DrainGpuPresentsForProbe();
        Check("water-animated-shared-ticks-zero-images",client.CurrentView.Game.Tick>=initialTick+6&&host.GpuObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0}
            &&host.GpuDiagnostics is{Captures:0,ReadbackBytes:0}&&host.GdiScanlines==0);
        var diagnostic=client.Synchronize().GetAwaiter().GetResult();
        CheckTime(diagnostic);
        var animatedTemporal=ReadTemporalHistories(diagnostic,"animated-owner");
        if(initialTemporal is not null&&animatedTemporal is not null)
            Check("water-deformation-clock-keeps-four-diagnostic-histories",animatedTemporal.All(h=>
                initialTemporal.Any(old=>old.Id==h.Id&&h.Valid&&h.Generation==old.Generation&&h.Frames>old.Frames&&h.ResetReason==old.ResetReason)),
                "The diagnostic owner advances moving wave/Camera frames without an appearance reset. Shared producer transfer and presentation are observed separately.");
        if(ReadFoamHistory(diagnostic,"animated-owner") is{} animated&&firstHistory is{} initial)
            Check("water-foam-clock-keeps-diagnostic-history-warm",animated.Valid&&animated.Tick>initial.Tick
                &&animated.Generation==initial.Generation&&animated.Frames>initial.Frames
                &&animated.ResetReason==initial.ResetReason,
                "The diagnostic owner advances the explicit FFT/foam clocks without an appearance-change reset; shared producer frame contents are checked separately.");
        using(var observation=JsonDocument.Parse(diagnostic.Frame!.RendererObservationJson))
        {
            var source=observation.RootElement.GetProperty("deferred");var primary=source.GetProperty("geometry");
            var layer=source.GetProperty("layers")[0];
            Check("water-console-same-source-frame-named-layer",layer.GetProperty("selection").GetString()=="Exclude"
                &&layer.GetProperty("objectIds")[0].GetUInt32()==1
                &&layer.GetProperty("geometry").GetProperty("drawRevision").GetInt64()==primary.GetProperty("drawRevision").GetInt64()
                &&layer.GetProperty("lighting").GetProperty("sourceDrawRevision").GetInt64()==primary.GetProperty("drawRevision").GetInt64()
                &&primary.GetProperty("sourceCompletedSubmission").GetInt64()>0
                &&layer.GetProperty("completedSubmission").GetInt64()==primary.GetProperty("sourceCompletedSubmission").GetInt64()
                &&layer.GetProperty("geometry").GetProperty("sourceCompletedSubmission").GetInt64()==primary.GetProperty("sourceCompletedSubmission").GetInt64()
                &&observation.RootElement.GetProperty("computeGeometry")[0].GetProperty("meshId").GetString()=="game-sphere",
                "Primary and selected Layer share the source frame submission; later diagnostic reads and export copies are separate submissions.");
        }
        long beforeEpoch=client.CurrentView.RenderEpoch,beforeTick=client.CurrentView.Game.Tick;
        Guid? beforeConnection=host.GpuConnectionId;long beforePresent=host.GpuObservation!.PresentCount;
        bool oldProgress=false;host.SetPipelineReloadFile(alternatePath);host.Click(DevelopmentGameViewHost.PipelineReloadId);
        var clock=Stopwatch.StartNew();
        while(host.PipelineReloadInProgress)
        {
            // Drive the normal UI lane; its polling and automatic Play ticks own client requests.
            host.PumpMessages();host.TimerMessage();
            if(host.LastError is not null)throw new GameException(host.LastError);
            if(client.CurrentView.RenderEpoch==beforeEpoch&&host.GpuConnectionId==beforeConnection&&client.CurrentView.Game.Tick>beforeTick
                &&host.GpuObservation!.PresentCount>beforePresent)oldProgress=true;
            if(clock.Elapsed>TimeSpan.FromSeconds(90))throw new GameException("DEV_WATER_RELOAD_TIMEOUT");
            Thread.Sleep(1);
        }
        host.StopAutomaticForProbe();host.Click(DevelopmentGameViewHost.PauseId);host.DrainGpuPresentsForProbe();client=controller.Client;
        Check("water-staged-optics-old-play-progress",oldProgress,"Normal UI automatic Play keeps the old water owner ticking and Presenting while both replacement optics passes prepare privately.");
        Check("water-complete-optics-reload-and-reconnect",host.LastPipelineReloadStatus=="applied"&&client.CurrentView.RenderEpoch==beforeEpoch+1
            &&host.GpuConnectionId!=beforeConnection&&Convert.FromBase64String(client.Accepted.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline").PayloadBase64).SequenceEqual(alternate),host.LastPipelineReloadCode??"");
        CheckTime(client.Accepted);
        if(ReadFoamHistory(client.Accepted,"reload-owner") is{} reloadedHistory)
            Check("water-foam-complete-reload-starts-new-cold-cache",reloadedHistory.Valid&&reloadedHistory.Frames>0
                &&reloadedHistory.ResetReason is "pipeline-candidate" or "created",
                "A complete owned replacement starts new derived History; warm GPU cache contents are not transferred with the DPV.");
        var reloadTemporal=ReadTemporalHistories(client.Accepted,"reload-owner");
        if(reloadTemporal is not null)
            Check("water-four-cache-reload-starts-cold",reloadTemporal.All(h=>h.Valid&&h.Frames>0&&h.ResetReason is "pipeline-candidate" or "created"));
        using(var observation=JsonDocument.Parse(client.Accepted.Frame!.RendererObservationJson))
        {
            var actual=observation.RootElement.GetProperty("currentRenderParameters").EnumerateArray().ToDictionary(p=>p.GetProperty("passId").GetString()!,p=>p.GetProperty("uniforms"));
            var optics=alternatePackage.ColorPipeline!.Inspect().Where(p=>p.Id=="user-water-signal"||p.Id=="user-water-colour").ToArray();
            Check("water-both-typed-optics-passes-current",optics.Length==2&&optics.All(p=>p.Uniforms.All(u=>actual[p.Id].GetProperty(u.Key).EnumerateArray().Select(v=>v.GetSingle()).SequenceEqual(u.Value))));
        }
        string image=Path.Combine(config.Output,"water-reloaded-display");string color=host.CaptureGpuDiagnostic(image);captures.Add(image);
        Check("water-explicit-capture-separated",host.GpuDiagnostics is{Captures:1,ReadbackBytes:8294400});
        var held=client.Accepted;string heldState=DevelopmentFormat.SnapshotJson(held.Snapshot),heldFrame=JsonSerializer.Serialize(held.Frame,DevelopmentJson.Default.DevFrameBundle);
        var heldConnection=host.GpuConnectionId;byte[] malformed=alternate.ToArray();malformed[0]^=1;
        var refused=client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(malformed,client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();host.RefreshGpuForProbe();
        Check("water-failed-reload-old-state-pixels-connection",refused.Status=="rejected"&&DevelopmentFormat.SnapshotJson(refused.Snapshot)==heldState
            &&JsonSerializer.Serialize(refused.Frame,DevelopmentJson.Default.DevFrameBundle)==heldFrame&&host.GpuConnectionId==heldConnection);
        string snapshotPath=Path.Combine(config.Output,"water-snapshot.json");DevelopmentFormat.WriteSnapshot(snapshotPath,held.Snapshot);
        int oldPid=client.ProcessId;host.Click(DevelopmentGameViewHost.RestartId);host.DrainGpuPresentsForProbe();client=controller.Client;
        Check("water-exact-restart-owned-recipe-and-current-time",client.ProcessId!=oldPid&&host.GpuConnectionId!=heldConnection
            &&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==heldState&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0});
        CheckTime(client.Accepted);
        if(ReadFoamHistory(client.Accepted,"restart-owner") is{} restartHistory)
            Check("water-foam-restart-created-cold-history",restartHistory.Valid&&restartHistory.Frames==1
                &&restartHistory.ResetReason=="created",
                "The new diagnostic owner completed its first cold frame. Snapshot preserves the clock and owned plan, not accumulated foam cache bytes.");
        var restartTemporal=ReadTemporalHistories(client.Accepted,"restart-owner");
        if(restartTemporal is not null)
            Check("water-four-cache-restart-created-cold",restartTemporal.All(h=>h.Valid&&h.Frames==1&&h.ResetReason=="created"));
        string restarted=Path.Combine(config.Output,"water-restarted-display");string restartedColor=host.CaptureGpuDiagnostic(restarted);captures.Add(restarted);
        if(foamTimePassId is null)Check("water-exact-restart-display-identical",restartedColor==color);
        else if(deformationTemporal)
        {
            // HDR Temporal advances with completed rendering frames even at an unchanged foam
            // clock. Compare two fresh owners with the same cold schedule, not warm/cold caches.
            int restartedPid=client.ProcessId;var restartedConnection=host.GpuConnectionId;
            host.Click(DevelopmentGameViewHost.RestartId);host.DrainGpuPresentsForProbe();client=controller.Client;
            CheckTime(client.Accepted);
            var secondCold=ReadTemporalHistories(client.Accepted,"second-restart-owner");
            string secondPath=Path.Combine(config.Output,"water-second-cold-restarted-display");
            string secondColor=host.CaptureGpuDiagnostic(secondPath);captures.Add(secondPath);
            Check("water-four-cache-two-cold-restart-exact",client.ProcessId!=restartedPid&&host.GpuConnectionId!=restartedConnection
                &&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==heldState&&secondColor==restartedColor
                &&secondCold is not null&&secondCold.All(h=>h.Valid&&h.Frames==1&&h.ResetReason=="created"),
                "Both fresh GPU owners restore the exact owned DPV and Snapshot Tick, then render the same cold schedule. This is not a warm-cache persistence or same-clock HDR idempotence claim.");
        }
        else
        {
            string repeated=Path.Combine(config.Output,"water-restarted-same-clock-display");string repeatedColor=host.CaptureGpuDiagnostic(repeated);captures.Add(repeated);
            Check("water-foam-restarted-same-clock-no-double-accumulation",repeatedColor==restartedColor
                &&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==heldState,
                "Two actual shared 1080p frames at the same restored clock are identical; old warm and newly restored cold fields intentionally have different accumulation schedules.");
        }
        Check("water-verified-source-selection",client.Accepted.Frame!.Objects.Any(o=>o.ObjectId==1&&o.Name=="FFT Water"
            &&o.SourceSymbol=="DevelopmentPresentation.WaterInput"&&File.Exists(o.SourcePath)));
        host.Dispose();
        Check("water-consumer-native-nt-reclaimed",host.GpuRetirements.Count>=2&&host.GpuRetirements.All(r=>
            r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}&&r.Resources.Created==r.Resources.Destroyed
            &&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed&&r.Resources.Submitted==r.Resources.Completed
            &&r.Observation.PendingPresentCount==0&&r.Observation.ImageReadbackBytes==0&&r.Observation.CpuImageTransferBytes==0));
        Check("water-focused-scope",true,"Windows CoreCLR immutable FFT recipe, derived fixed-tick FFT/optional foam clocks, opt-in fixed-grid deformation Motion/packed surface/HDR Temporal, whole owned optics Reload, same-frame Layer, 1080p shared Present, explicit diagnostic, exact Snapshot Restart with cold derived caches and consumer teardown. No 60FPS/NativeAOT/SDK/general water-quality certification.");
        if(historySnapshots.Count>0)
        {
            using var stream=File.Create(Path.Combine(config.Output,"water-foam-history-snapshots.json"));
            using var writer=new Utf8JsonWriter(stream);writer.WriteStartArray();
            foreach(var history in historySnapshots)
            {
                writer.WriteStartObject();writer.WriteString("stage",history.Stage);writer.WriteNumber("processId",history.ProcessId);
                writer.WriteNumber("renderEpoch",history.RenderEpoch);writer.WriteNumber("tick",history.Tick);writer.WriteBoolean("valid",history.Valid);
                writer.WriteNumber("frames",history.Frames);writer.WriteNumber("generation",history.Generation);
                writer.WriteString("resetReason",history.ResetReason);writer.WriteNumber("width",history.Width);writer.WriteNumber("height",history.Height);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }

        void CheckTime(DevReply reply)
        {
            using var observation=JsonDocument.Parse(reply.Frame!.RendererObservationJson);
            var parameters=observation.RootElement.GetProperty("currentRenderParameters").EnumerateArray().ToArray();
            var pass=parameters.Single(p=>p.GetProperty("passId").GetString()=="user-"+timePassId);
            float expected=checked((float)(reply.Snapshot.State.Game.State.Tick*(double)secondsPerTick));
            Check("water-derived-current-time-"+reply.ProcessId+"-"+reply.Sequence,MathF.Abs(pass.GetProperty("uniforms").GetProperty("oceanFftTime")[0].GetSingle()-expected)<1e-6f);
            if(foamTimePassId is not null)
            {
                var foam=parameters.Single(p=>p.GetProperty("passId").GetString()=="user-"+foamTimePassId);
                Check("water-foam-derived-current-time-"+reply.ProcessId+"-"+reply.Sequence,
                    MathF.Abs(foam.GetProperty("uniforms").GetProperty("waterFoamTime")[0].GetSingle()-expected)<1e-6f
                    &&foam.GetProperty("historyClockUniforms").EnumerateArray().Select(c=>c.GetString()).SequenceEqual(["waterFoamTime"])
                    &&pass.GetProperty("historyClockUniforms").EnumerateArray().Select(c=>c.GetString()).SequenceEqual(["oceanFftTime"]));
            }
        }

        FoamHistorySnapshot? ReadFoamHistory(DevReply reply,string stage)
        {
            if(foamHistoryId is null)return null;
            using var observation=JsonDocument.Parse(reply.Frame!.RendererObservationJson);
            var history=observation.RootElement.GetProperty("computeHistory").EnumerateArray().Single(h=>h.GetProperty("id").GetString()==foamHistoryId);
            var snapshot=new FoamHistorySnapshot(stage,reply.ProcessId,reply.Snapshot.State.RenderEpoch,reply.Snapshot.State.Game.State.Tick,
                history.GetProperty("valid").GetBoolean(),history.GetProperty("frames").GetInt64(),history.GetProperty("generation").GetInt64(),
                history.GetProperty("resetReason").GetString()!,history.GetProperty("width").GetInt32(),history.GetProperty("height").GetInt32());
            historySnapshots.Add(snapshot);return snapshot;
        }

        TemporalHistorySnapshot[]? ReadTemporalHistories(DevReply reply,string stage)
        {
            if(!deformationTemporal)return null;
            using var observation=JsonDocument.Parse(reply.Frame!.RendererObservationJson);
            var sources=observation.RootElement.GetProperty("historySources").EnumerateArray().ToArray();
            var histories=observation.RootElement.GetProperty("computeHistory").EnumerateArray().Select(h=>new TemporalHistorySnapshot(
                h.GetProperty("id").GetString()!,h.GetProperty("valid").GetBoolean(),h.GetProperty("frames").GetInt64(),
                h.GetProperty("generation").GetInt64(),h.GetProperty("resetReason").GetString()!)).ToArray();
            var correspondence=observation.RootElement.GetProperty("computeGeometry")[0].GetProperty("worldGrid");
            Check("water-four-cache-metadata-"+stage,histories.Length==4&&sources.Length==4
                &&histories.All(h=>sources.Any(s=>s.GetProperty("id").GetString()==h.Id))
                &&correspondence.GetProperty("objectId").GetUInt32()==1
                &&correspondence.GetProperty("width").GetInt32()>=2&&correspondence.GetProperty("height").GetInt32()>=2);
            return histories;
        }
    }

    private sealed record FoamHistorySnapshot(string Stage,int ProcessId,long RenderEpoch,long Tick,bool Valid,
        long Frames,long Generation,string ResetReason,int Width,int Height);
    private sealed record TemporalHistorySnapshot(string Id,bool Valid,long Frames,long Generation,string ResetReason);
}
