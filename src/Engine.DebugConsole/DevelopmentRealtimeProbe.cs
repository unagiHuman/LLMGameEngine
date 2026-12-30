using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentRealtimeReport(string Runtime, long Ticks, double Seconds,
    double TicksPerSecond, int UniquePreviewPaints, double PreviewPaintsPerSecond, long MaximumTickDebt,
    bool WithinOneBatchOfRealtime, string Scope, int PreviewReplies, double MeanPreviewReplyBytes, int MaximumPreviewReplyBytes);

/// <summary>Scoped native UI/actual Runner check; performance observations are separate from correctness.</summary>
internal static class DevelopmentRealtimeProbe
{
    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<GameCheck> checks, List<string> captures)
    {
        void Check(string name, bool passed, string detail)
        {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_REALTIME_"+name);}
        using var host=new DevelopmentGameViewHost(config,controller,false);
        void Until(Func<bool> complete)
        {
            var timeout=Stopwatch.StartNew();
            while(!complete())
            {
                host.PumpMessages();
                if(host.LastError is not null)throw new GameException(host.LastError);
                if(timeout.Elapsed>TimeSpan.FromSeconds(30))throw new GameException("DEV_REALTIME_TIMEOUT");
                Thread.Sleep(1);
            }
            host.PumpMessages();
        }
        int paintStart=host.UniqueFramePaints;
        host.Click(DevelopmentGameViewHost.PlayId);
        Until(()=>host.CurrentGameState.Phase=="goal");
        // Process the final completion before measuring the stopped play clock.
        host.TimerMessage();host.PumpMessages();
        long ticks=host.RealtimeTicks;double seconds=host.RealtimeSeconds;
        int paints=host.UniqueFramePaints-paintStart;
        Check("fixed-goal103",ticks==103&&host.CurrentGameState is
            {PhysicsContract:SpherePhysics.Fixed50Contract,Tick:103,Phase:"goal",InputCursor:103,InputSequence:2,Body.Position.XRaw:12970801235},
            "Default 50 Hz open fixture stops at x >= 3 before release113.");
        int hz=SpherePhysics.TicksPerSecond(host.CurrentGameState.PhysicsContract);
        Check("actual-preview",config.Cpu||paints>0,"Counts unique WM_PAINT frame pairs, not monitor presentation FPS.");
        var report=new DevelopmentRealtimeReport(config.Runtime,ticks,seconds,ticks/seconds,paints,paints/seconds,host.MaximumTickDebt,
            seconds<=(ticks+DevelopmentSession.MaximumAdvanceTicks)/(double)hz,
            "Actual visible Win32 Console + separate Runner; play clock stops on accepted goal preview. Full diagnostic acquisition happens outside this playback interval. Unique WM_PAINT counts are not physical display FPS; long-session performance unverified.",
            controller.Client.PreviewExchanges.Count,controller.Client.PreviewExchanges.Count==0?0:controller.Client.PreviewExchanges.Average(x=>x.ReplyBytes),
            controller.Client.PreviewExchanges.Count==0?0:controller.Client.PreviewExchanges.Max(x=>x.ReplyBytes));
        File.WriteAllText(Path.Combine(config.Output,"realtime-report.json"),JsonSerializer.Serialize(report,DevelopmentConsoleJson.Default.DevelopmentRealtimeReport)+"\n",DevelopmentFormat.Utf8);

        var stopped=host.CurrentGameState;var goalPreview=host.Preview;host.Click(DevelopmentGameViewHost.CaptureId);
        Check("goal-full-checkpoint",host.Preview is null&&host.Accepted.Snapshot.State.Game is {State:{Tick:103,Phase:"goal"},Pending:[]}&&host.Accepted.Snapshot.State.Game.State==stopped&&
            (goalPreview?.Frame is null||host.Accepted.Frame?.Key.ColorSha256==goalPreview.Frame.Key.ColorSha256),"Latest preview is reacquired as a real complete Snapshot/frame, never reconstructed from a display receipt.");
        host.Click(DevelopmentGameViewHost.ResetId);host.Click(DevelopmentGameViewHost.PlayId);
        Until(()=>host.CurrentGameState.Tick>=32);
        host.StopAutomaticForProbe();
        if(controller.Client.Preview is not null)
        {
            PreviewControls(controller.Client,Check);
            foreach(int invalidTicks in new[]{0,-1,DevelopmentSession.MaximumAdvanceTicks+1})
            {
                var heldPreview=controller.Client.Preview;bool rejected=false;
                try{controller.Client.AdvancePlayback(invalidTicks).GetAwaiter().GetResult();}catch(GameException error){rejected=error.Code=="DEV_ADVANCE_BOUNDS";}
                Check("preview-real-rejection-keeps-runner-"+invalidTicks,rejected&&!controller.Client.Exited&&ReferenceEquals(heldPreview,controller.Client.Preview),"Actual invalid count is rejected; current preview/checkpoint and original Runner remain available.");
            }
        }
        host.Click(DevelopmentGameViewHost.PauseId);var paused=host.Accepted;
        Check("pause-batch-boundary",paused.Snapshot.State.RunMode=="paused"&&paused.Snapshot.State.Game.State.Phase=="playing","Pause waits at most the current bounded batch; no concurrent Simulation/GPU owner.");
        var hold=Stopwatch.StartNew();while(hold.ElapsedMilliseconds<120){host.PumpMessages();Thread.Sleep(1);}
        Check("pause-held",host.Accepted.StateSha256==paused.StateSha256,"No automatic catch-up while paused.");
        if(!config.Cpu)
        {
            host.Click(DevelopmentGameViewHost.SelectSphereId);host.Click(DevelopmentGameViewHost.SourceId);
            Check("selection-current-diagnostics",host.Preview is null&&host.SourceText.Contains("namespace",StringComparison.Ordinal)&&host.Accepted.Frame?.Key.Tick==paused.Snapshot.State.Game.State.Tick,"Selection/source uses current strict ObjectIds and provenance, not old IDs paired with a preview color.");
        }
        host.Click(DevelopmentGameViewHost.CaptureId);captures.AddRange(host.Captures);
        var saved=DevelopmentFormat.ReadSnapshot(Path.Combine(host.Captures.Last(),"snapshot.json"));
        Check("capture-pair",saved.StateSha256==paused.StateSha256&&(paused.Frame is null||paused.Frame.Key.Tick==saved.State.Game.State.Tick),"Capture uses the accepted whole State/frame boundary.");
        Check("preview-log-journals",true,controller.Client.VerifyPreviewLogs());
        if(!config.Cpu)
        {
            string game=JsonSerializer.Serialize(paused.Snapshot.State.Game,GameJson.Default.GameSave);
            host.Click(DevelopmentGameViewHost.TextureId);var changed=host.Accepted;
            Check("asset-after-batch",changed.Status=="ok"&&changed.Frame!.Key.ColorSha256!=paused.Frame!.Key.ColorSha256&&JsonSerializer.Serialize(changed.Snapshot.State.Game,GameJson.Default.GameSave)==game,"Actual texture replacement retains Simulation; strict frame/resource checks remain active.");
            host.Click(DevelopmentGameViewHost.PlayId);Until(()=>host.CurrentGameState.Tick>changed.Snapshot.State.Game.State.Tick);host.StopAutomaticForProbe();
            var refreshedPreview=host.Preview;host.Click(DevelopmentGameViewHost.PauseId);
            Check("asset-updated-prepared-preview",refreshedPreview?.Frame is{} refreshedFrame&&host.Accepted.Frame?.Key.ColorSha256==refreshedFrame.Key.ColorSha256,"After asset replacement the new prepared preview cache renders and matches the complete checkpoint at the same tick.");
        }
        Check("preview-log-journals-before-restart",true,controller.Client.VerifyPreviewLogs());
        var before=host.Accepted;host.Click(DevelopmentGameViewHost.RestartId);var after=host.Accepted;
        Check("restart-latest-batch",before.ProcessId!=after.ProcessId&&DevelopmentFormat.SnapshotJson(before.Snapshot)==DevelopmentFormat.SnapshotJson(after.Snapshot)&&(before.Frame is null||before.Frame.Key.ColorSha256==after.Frame!.Key.ColorSha256),"Real rebuild/new PID restores latest accepted batch, pending input, journal and visual state.");
        var failed=controller.Rebuild(DevelopmentGoalSource.Create(after.Snapshot.State.Goal.GoalThresholdRaw)+"\n#error expected preview rebuild failure control\n","exact").GetAwaiter().GetResult();
        Check("failed-rebuild-old-game-held",failed.Status=="failed"&&!controller.Client.Exited&&controller.Client.ProcessId==after.ProcessId&&controller.Client.Accepted.StateSha256==after.StateSha256,"Actual failing build preserves the current complete Snapshot/frame and old process.");
    }
    private static void PreviewControls(DevelopmentClient client,Action<string,bool,string> check)
    {
        var old=client.Preview!;var game=old.View.Game with{Tick=old.View.Game.Tick+1,InputCursor=old.View.Game.InputCursor+1};
        var view=old.View with{Game=game,GameStateSha256=GameFormat.Hash(GameFormat.Canonical(game))};
        int sequence=old.Sequence+1;
        var frame=old.Frame is null?null:old.Frame with{Key=old.Frame.Key with{RequestSequence=sequence,
            PreviewFrameSequence=old.Frame.Key.PreviewFrameSequence+1,Tick=game.Tick,GameStateSha256=view.GameStateSha256,
            PreviewStateSha256=DevelopmentFormat.PreviewHash(view)}};
        var valid=old with{Sequence=sequence,BeforeGameStateSha256=old.View.GameStateSha256,View=view,Frame=frame,
            Timings=[new("previewAdvance",0,"synthetic validation control; never executed",1)]};
        string held=client.Accepted.StateSha256;client.ValidatePreviewControl(valid,sequence,1);
        check("preview-control-positive",ReferenceEquals(client.Preview,old)&&client.Accepted.StateSha256==held,"Plausible synthetic receipt passes binding validation without publishing state; it is not GPU/Physics execution evidence.");
        if(old.Frame is{} heldFrame)
        {
            var rejected=old with{Sequence=sequence,Status="rejected",Code="DEV_ADVANCE_BOUNDS",BeforeGameStateSha256=old.View.GameStateSha256,Timings=[new("previewAdvance",0,"synthetic rejected receipt",0)]};
            client.ValidatePreviewControl(rejected,sequence,0);bool corruptionRejected=false;
            var invalid=heldFrame with{ColorRgbaBase64=heldFrame.ColorRgbaBytes is null?Convert.ToBase64String(new byte[heldFrame.Width*heldFrame.Height*4]):"",ColorRgbaBytes=heldFrame.ColorRgbaBytes is null?null:new byte[heldFrame.Width*heldFrame.Height*4]};
            try{client.ValidatePreviewControl(rejected with{Frame=invalid},sequence,0);}catch(GameException){corruptionRejected=true;}
            check("preview-rejected-body-validation",corruptionRejected&&ReferenceEquals(client.Preview,old)&&client.Accepted.StateSha256==held,"Even a rejected receipt must contain the held color bytes matching its SHA; invalid raw body is never ignored.");
        }
        var controls=new List<DevPreviewReply>{valid with{RunId=Guid.NewGuid().ToString("D")},valid with{ProcessId=valid.ProcessId+1},
            valid with{Sequence=sequence-1},valid with{BuildHash=new string('0',64)},valid with{SourceScopeSha256=new string('0',64)},
            valid with{BeforeGameStateSha256=new string('0',64)},valid with{View=view with{GameStateSha256=new string('0',64)}},
            valid with{View=view with{RenderEpoch=view.RenderEpoch+1}}};
        if(frame is not null)controls.AddRange([valid with{Frame=frame with{Key=frame.Key with{ActiveCodeSha256=new string('0',64)}}},
            valid with{Frame=frame with{ColorRgbaBase64=frame.ColorRgbaBytes is null?Convert.ToBase64String(new byte[frame.Width*frame.Height*4]):"",ColorRgbaBytes=frame.ColorRgbaBytes is null?null:new byte[frame.Width*frame.Height*4]}},
            valid with{Frame=frame with{Key=frame.Key with{PreviewFrameSequence=frame.Key.PreviewFrameSequence+1}}}]);
        int n=0;foreach(var candidate in controls)
        {
            bool rejected=false;try{client.ValidatePreviewControl(candidate,sequence,1);}catch(GameException){rejected=true;}
            check("preview-binding-control-"+(++n),rejected&&ReferenceEquals(client.Preview,old)&&client.Accepted.StateSha256==held,
                "Synthetic stale/mixed/hash-invalid receipt rejected without changing preview or full checkpoint.");
        }
    }
}
