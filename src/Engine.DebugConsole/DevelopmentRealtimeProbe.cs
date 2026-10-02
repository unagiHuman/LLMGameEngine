using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentRealtimeReport(string Runtime, long Ticks, double Seconds,
    double TicksPerSecond, int UniquePreviewPaints, double PreviewPaintsPerSecond, long MaximumTickDebt,
    bool WithinOneBatchOfRealtime, string Scope);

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
        Until(()=>host.Accepted.Snapshot.State.Game.State.Phase=="goal");
        // Process the final completion before measuring the stopped play clock.
        host.TimerMessage();host.PumpMessages();
        long ticks=host.RealtimeTicks;double seconds=host.RealtimeSeconds;
        int paints=host.UniqueFramePaints-paintStart;
        Check("fixed-goal112",host.Accepted.Snapshot.State.Game.State is{Tick:112,Phase:"goal"},"No fixed physics tick/input was skipped; existing goal boundary preserved.");
        Check("actual-preview",config.Cpu||paints>0,"Counts unique WM_PAINT frame pairs, not monitor presentation FPS.");
        var report=new DevelopmentRealtimeReport(config.Runtime,ticks,seconds,ticks/seconds,paints,paints/seconds,host.MaximumTickDebt,
            seconds<=ticks/64.0+DevelopmentSession.MaximumAdvanceTicks/64.0,
            "Actual visible Win32 Console + separate Runner; fixed64Hz simulation and unique preview paints measured independently. Physical display FPS and long-session performance unverified.");
        File.WriteAllText(Path.Combine(config.Output,"realtime-report.json"),JsonSerializer.Serialize(report,DevelopmentConsoleJson.Default.DevelopmentRealtimeReport)+"\n",DevelopmentFormat.Utf8);

        host.Click(DevelopmentGameViewHost.ResetId);host.Click(DevelopmentGameViewHost.PlayId);
        Until(()=>host.Accepted.Snapshot.State.Game.State.Tick>=32);
        host.Click(DevelopmentGameViewHost.PauseId);var paused=host.Accepted;
        Check("pause-batch-boundary",paused.Snapshot.State.RunMode=="paused"&&paused.Snapshot.State.Game.State.Phase=="playing","Pause waits at most the current bounded batch; no concurrent Simulation/GPU owner.");
        var hold=Stopwatch.StartNew();while(hold.ElapsedMilliseconds<120){host.PumpMessages();Thread.Sleep(1);}
        Check("pause-held",host.Accepted.StateSha256==paused.StateSha256,"No automatic catch-up while paused.");
        host.Click(DevelopmentGameViewHost.CaptureId);captures.AddRange(host.Captures);
        var saved=DevelopmentFormat.ReadSnapshot(Path.Combine(host.Captures.Last(),"snapshot.json"));
        Check("capture-pair",saved.StateSha256==paused.StateSha256&&(paused.Frame is null||paused.Frame.Key.Tick==saved.State.Game.State.Tick),"Capture uses the accepted whole State/frame boundary.");
        if(!config.Cpu)
        {
            string game=JsonSerializer.Serialize(paused.Snapshot.State.Game,GameJson.Default.GameSave);
            host.Click(DevelopmentGameViewHost.TextureId);var changed=host.Accepted;
            Check("asset-after-batch",changed.Status=="ok"&&changed.Frame!.Key.ColorSha256!=paused.Frame!.Key.ColorSha256&&JsonSerializer.Serialize(changed.Snapshot.State.Game,GameJson.Default.GameSave)==game,"Actual texture replacement retains Simulation; strict frame/resource checks remain active.");
        }
        var before=host.Accepted;host.Click(DevelopmentGameViewHost.RestartId);var after=host.Accepted;
        Check("restart-latest-batch",before.ProcessId!=after.ProcessId&&DevelopmentFormat.SnapshotJson(before.Snapshot)==DevelopmentFormat.SnapshotJson(after.Snapshot)&&(before.Frame is null||before.Frame.Key.ColorSha256==after.Frame!.Key.ColorSha256),"Real rebuild/new PID restores latest accepted batch, pending input, journal and visual state.");
    }
}
