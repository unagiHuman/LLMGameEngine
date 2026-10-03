using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentLongDistribution(int Count, double? Mean, double? P95, double? Maximum);
internal sealed record DevelopmentLongBoundary(int PlannedSecond, long Timestamp, long Tick);
internal sealed record DevelopmentLongProcessMemory(int ProcessId, long? AllocatedBytes, long? ManagedBytes,
    int? Gen0, int? Gen1, int? Gen2, long WorkingSetBytes, long PrivateBytes);
internal sealed record DevelopmentLongMemorySample(string Stage, long Timestamp, double Seconds, long Tick,
    DevelopmentLongProcessMemory Console, DevelopmentLongProcessMemory Runner, int? RunnerMemorySequence,
    long? RunnerMemoryTick);
internal sealed record DevelopmentLongWindow(int StartSecond, int EndSecond, double ObservedSeconds,
    long Ticks, double TicksPerSecond, int UniquePaints, double PaintsPerSecond, bool PaintGoalMet,
    DevelopmentLongDistribution RoundTripMilliseconds, DevelopmentLongDistribution ServerMilliseconds,
    DevelopmentLongDistribution PaintGapMilliseconds, int PaintGapsOver100Milliseconds);
internal sealed record DevelopmentLongRealtimeReport(int SchemaVersion, string Status, string? Failure,
    string Runtime, bool Gpu, string InputFile, string InputTapeSha256, int TapeFrames, long ClockFrequency,
    int WarmupSeconds, int PlannedMeasuredSeconds, double MeasuredSeconds, long MeasuredTicks,
    double TicksPerSecond, int UniquePaints, double PaintsPerSecond, double PaintGoalPerSecond,
    bool AveragePaintGoalMet, bool AllWindowsPaintGoalMet, long MaximumTickDebt,
    DevelopmentLongDistribution RoundTripMilliseconds, DevelopmentLongDistribution ServerMilliseconds,
    DevelopmentLongDistribution PaintGapMilliseconds, int PaintGapsOver100Milliseconds,
    DevelopmentLongWindow[] Windows, DevelopmentLongBoundary[] Boundaries,
    DevelopmentLongMemorySample[] MemorySamples, long[] UniquePaintTimestamps,
    bool PaintTimestampCapacityExceeded, long? FinalCheckpointTick, string? FinalCheckpointSha256, string Scope);

/// <summary>A bounded wall-clock observation inside the existing 4096 fixed-tick input contract.</summary>
internal static class DevelopmentLongRealtimeProbe
{
    private const int WarmupSeconds = 5, MeasuredSeconds = 55, TapeFrames = 4096;

    internal static DevelopmentConfiguration PrepareConfiguration(DevelopmentConfiguration config)
    {
        var source = InputRouter.Read(config.Input);
        var tape = new InputTape(1, source.Profile with { Bindings = [..source.Profile.Bindings] },
            source.BindingSha256, [], Enumerable.Range(1, TapeFrames).Select(tick => new InputFrame(tick, [])).ToArray());
        InputRouter.ValidateTape(tape);
        string folder = Path.Combine(config.Output, "long-input");
        GameFormat.NewDirectory(folder);
        string path = Path.Combine(folder, "idle-4096.json");
        File.WriteAllText(path, JsonSerializer.Serialize(tape, GameJson.Default.InputTape) + "\n", DevelopmentFormat.Utf8);
        return config with { Input = path };
    }

    internal static void Run(DevelopmentController controller, DevelopmentConfiguration config,
        List<GameCheck> checks, List<string> captures)
    {
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new(name, passed, detail));
            if (!passed) throw new GameException("DEV_LONG_REALTIME_" + name);
        }
        var tape = InputRouter.Read(config.Input);
        string tapeHash = InputRouter.TapeHash(tape);
        var boundaries = new List<DevelopmentLongBoundary>();
        var memory = new List<DevelopmentLongMemorySample>();
        var windows = new List<DevelopmentLongWindow>();
        string? failure = null, checkpointHash = null;
        long? checkpointTick = null;
        long origin = 0;
        (DevelopmentPreviewExchange Exchange, double ServerMilliseconds)[]? receiptCache = null;
        using var host = new DevelopmentGameViewHost(config, controller, false);
        host.EnablePaintTimingForProbe();
        using var consoleProcess = Process.GetCurrentProcess();
        using var runnerProcess = Process.GetProcessById(controller.Client.ProcessId);
        try
        {
            Check("long-idle-fixture", tape.Frames.Length == TapeFrames && tape.RawPackets.Length == 0 &&
                tape.Frames.All(frame => frame.Events.Length == 0), "4096 idle frames retain the original validated profile/binding; Physics, goal and fixed 64 Hz contracts are unchanged.");
            Check("long-preview-capability", controller.Client.Accepted.Capabilities.LightweightPreview == true,
                "The actual Runner must support compact preview and its process-local GC receipt.");
            host.Click(DevelopmentGameViewHost.PlayId);
            var startup = Stopwatch.StartNew();
            while (host.Preview?.Memory is null || host.RealtimeSeconds == 0)
            {
                Pump();
                if (startup.Elapsed > TimeSpan.FromSeconds(30)) throw new GameException("DEV_LONG_REALTIME_START_TIMEOUT");
                Thread.Sleep(1);
            }
            origin = Stopwatch.GetTimestamp();
            TakeBoundary(0, "start");
            for (int second = 5; second <= WarmupSeconds + MeasuredSeconds; second += 5)
            {
                long target = origin + checked((long)second * Stopwatch.Frequency);
                while (Stopwatch.GetTimestamp() < target)
                {
                    Pump();
                    Thread.Sleep(1);
                }
                TakeBoundary(second, second == WarmupSeconds ? "warmup-end" : second == WarmupSeconds + MeasuredSeconds ? "measured-end" : "window-end");
            }
            Check("long-paint-timestamp-bound", !host.PaintTimingCapacityExceeded,
                "Opt-in unique WM_PAINT timestamps remain within the bounded 8192-entry observation.");
            // Stop scheduling and drain the one existing request after the timed interval, before a strict operation.
            host.StopAutomaticForProbe();
            var finalPreview = host.Preview ?? throw new GameException("DEV_LONG_REALTIME_FINAL_PREVIEW");
            Check("long-idle-state", finalPreview.View.Game is { Phase: "playing", GateOpen: false, HeldDriveRaw: 0, InputSequence: 0 } &&
                finalPreview.View.Game.Tick is > 0 and < TapeFrames && finalPreview.View.Game.InputTapeSha256 == tapeHash,
                "Idle input remained inside its fixed tape and did not reach goal or modify input/physics contracts.");
            host.Click(DevelopmentGameViewHost.PauseId);
            var paused = host.Accepted;
            checkpointTick = paused.Snapshot.State.Game.State.Tick;
            checkpointHash = paused.StateSha256;
            Check("long-pause-full-snapshot", host.Preview is null && paused.Snapshot.State.RunMode == "paused" &&
                paused.Snapshot.State.Game.State == finalPreview.View.Game &&
                paused.Snapshot.State.Game.StateSha256 == finalPreview.View.GameStateSha256 &&
                InputRouter.TapeHash(paused.Snapshot.State.Game.InputTape) == tapeHash &&
                (config.Cpu || paused.Frame?.Key.ColorSha256 == finalPreview.Frame?.Key.ColorSha256),
                "Outside the measurement interval, Pause acquired the current complete Snapshot/diagnostic frame with the latest preview GameState and Color.");
            Check("long-per-tick-history", paused.Snapshot.State.CommandJournal.Count(row => row.Action == "tick") == checkpointTick &&
                paused.Snapshot.State.Game.Pending is [{ Tick: var pendingTick }] && pendingTick == checkpointTick + 1,
                "Complete checkpoint retains every simulated tick journal entry and the next pending recorded frame.");
            host.Click(DevelopmentGameViewHost.CaptureId);
            captures.AddRange(host.Captures);
            var captured = DevelopmentFormat.ReadSnapshot(Path.Combine(host.Captures.Last(), "snapshot.json"));
            Check("long-capture-checkpoint", captured.StateSha256 == checkpointHash,
                "Explicit final Capture saves the same strict paused checkpoint; full acquisition and file export are outside playback timing.");
            Check("long-preview-log-journals",true,controller.Client.VerifyPreviewLogs());
            using(var peer=controller.StartPeer(paused.Snapshot).GetAwaiter().GetResult())
                Check("long-new-process-full-restore",peer.ProcessId!=controller.Client.ProcessId&&DevelopmentFormat.SnapshotJson(peer.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(paused.Snapshot)&&
                    (config.Cpu||peer.Accepted.Frame?.Key.ColorSha256==paused.Frame?.Key.ColorSha256),
                    "A separate real process restores the long complete checkpoint, journal and Color using compact Ready within the unchanged wire bound; outside playback timing.");
            BuildWindows();
            Check("long-observation-complete", windows.Count == MeasuredSeconds / 5 &&
                boundaries[^1].Timestamp > boundaries[1].Timestamp && windows.All(window => window.Ticks > 0) &&
                (config.Cpu || windows.All(window => window.UniquePaints > 0)),
                "All eleven measured windows observed simulation and, in GPU mode, actual unique WM_PAINT frames. The 60 paint/s target is reported separately from functional checks.");
        }
        catch (Exception error)
        {
            failure = error.GetType().Name + ":" + error.Message;
            throw;
        }
        finally
        {
            try
            {
                if (windows.Count == 0) BuildWindows();
                WriteReport();
            }
            catch (Exception reportError) when (failure is not null)
            {
                File.WriteAllText(Path.Combine(config.Output, "long-realtime-report-failure.log"), reportError.ToString(), DevelopmentFormat.Utf8);
            }
        }

        void Pump()
        {
            host.PumpMessages();
            if (host.LastError is not null) throw new GameException(host.LastError);
            if (controller.Client.Exited || !host.HasNativeWindow) throw new GameException("DEV_LONG_REALTIME_DISCONNECTED");
            if (origin != 0 && (host.CurrentGameState.Phase != "playing" || controller.Client.CurrentView.RunMode != "playing" ||
                host.CurrentGameState.Tick >= TapeFrames || host.CurrentGameState.InputTapeSha256 != tapeHash)) throw new GameException("DEV_LONG_REALTIME_PHASE");
            if (origin == 0 && host.CurrentGameState.Phase is not ("playing" or "title")) throw new GameException("DEV_LONG_REALTIME_START_PHASE");
            if (controller.Client.ProcessId != runnerProcess.Id) throw new GameException("DEV_LONG_REALTIME_RUNNER_CHANGED");
        }
        void TakeBoundary(int second, string stage)
        {
            long timestamp = Stopwatch.GetTimestamp();
            var preview = host.Preview;
            var gc = preview?.Memory;
            if (gc is null) throw new GameException("DEV_LONG_REALTIME_RUNNER_MEMORY");
            boundaries.Add(new(second, timestamp, host.CurrentGameState.Tick));
            consoleProcess.Refresh(); runnerProcess.Refresh();
            memory.Add(new(stage, timestamp, (timestamp - origin) / (double)Stopwatch.Frequency, host.CurrentGameState.Tick,
                new(consoleProcess.Id, GC.GetTotalAllocatedBytes(false), GC.GetTotalMemory(false),
                    GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), consoleProcess.WorkingSet64, consoleProcess.PrivateMemorySize64),
                new(runnerProcess.Id, gc.AllocatedBytes, gc.ManagedBytes, gc.Gen0, gc.Gen1, gc.Gen2,
                    runnerProcess.WorkingSet64, runnerProcess.PrivateMemorySize64), preview!.Sequence, preview.View.Game.Tick));
        }
        (DevelopmentPreviewExchange Exchange, double ServerMilliseconds)[] ReceiptTimings()
        {
            controller.Client.FlushPreviewLogs();
            return receiptCache ??= controller.Client.PreviewExchanges.Select(exchange =>
            {
                var reply = DevelopmentFormat.Parse(controller.Client.ReadPreviewReceipt(exchange), DevelopmentJson.Default.DevPreviewReply);
                if (reply.Sequence != exchange.Sequence || reply.ProcessId != runnerProcess.Id || reply.Status != "ok") throw new GameException("DEV_LONG_REALTIME_RECEIPT");
                return (exchange, reply.Timings.Single().Milliseconds);
            }).ToArray();
        }
        void BuildWindows()
        {
            if (boundaries.Count < 3) return;
            var receipts = ReceiptTimings();
            for (int index = 1; index + 1 < boundaries.Count; index++)
            {
                var before = boundaries[index]; var after = boundaries[index + 1];
                var selected = receipts.Where(row => row.Exchange.Completed >= before.Timestamp && row.Exchange.Completed < after.Timestamp).ToArray();
                int paints = host.PaintTimingTimestamps.Count(timestamp => timestamp >= before.Timestamp && timestamp < after.Timestamp);
                double seconds = (after.Timestamp - before.Timestamp) / (double)Stopwatch.Frequency;
                long ticks = after.Tick - before.Tick;
                double[] gaps = PaintGaps(before.Timestamp, after.Timestamp);
                windows.Add(new(before.PlannedSecond, after.PlannedSecond, seconds, ticks, ticks / seconds, paints, paints / seconds, paints / seconds >= 60,
                    Distribution(selected.Select(row => (row.Exchange.Completed - row.Exchange.Started) * 1000.0 / row.Exchange.Frequency)),
                    Distribution(selected.Select(row => row.ServerMilliseconds)), Distribution(gaps), gaps.Count(gap => gap > 100)));
            }
        }
        double[] PaintGaps(long start, long end)
        {
            // Include the observed leading/trailing silence, so a stalled final frame cannot disappear from the metric.
            long previous = start; var gaps = new List<double>();
            foreach (long timestamp in host.PaintTimingTimestamps.Where(timestamp => timestamp >= start && timestamp < end))
            { gaps.Add((timestamp - previous) * 1000.0 / Stopwatch.Frequency); previous = timestamp; }
            gaps.Add((end - previous) * 1000.0 / Stopwatch.Frequency);
            return gaps.ToArray();
        }
        void WriteReport()
        {
            long start = boundaries.Count > 1 ? boundaries[1].Timestamp : origin;
            long end = boundaries.Count > 1 ? boundaries[^1].Timestamp : origin;
            double seconds = end > start ? (end - start) / (double)Stopwatch.Frequency : 0;
            long ticks = boundaries.Count > 1 ? boundaries[^1].Tick - boundaries[1].Tick : 0;
            int paints = host.PaintTimingTimestamps.Count(timestamp => timestamp >= start && timestamp < end);
            var receipts = boundaries.Count > 1 ? ReceiptTimings().Where(row => row.Exchange.Completed >= start && row.Exchange.Completed < end).ToArray() : [];
            double[] gaps = seconds > 0 ? PaintGaps(start, end) : [];
            var report = new DevelopmentLongRealtimeReport(1, failure is null ? "passed" : "failed", failure,
                config.Runtime, !config.Cpu, config.Input, tapeHash, tape.Frames.Length, Stopwatch.Frequency,
                WarmupSeconds, MeasuredSeconds, seconds, ticks, seconds > 0 ? ticks / seconds : 0, paints,
                seconds > 0 ? paints / seconds : 0, 60, !config.Cpu && seconds > 0 && paints / seconds >= 60,
                !config.Cpu && windows.Count == MeasuredSeconds / 5 && windows.All(window => window.PaintGoalMet), host.MaximumTickDebt,
                Distribution(receipts.Select(row => (row.Exchange.Completed - row.Exchange.Started) * 1000.0 / row.Exchange.Frequency)),
                Distribution(receipts.Select(row => row.ServerMilliseconds)), Distribution(gaps), gaps.Count(gap => gap > 100),
                windows.ToArray(), boundaries.ToArray(), memory.ToArray(), host.PaintTimingTimestamps.ToArray(),
                host.PaintTimingCapacityExceeded, checkpointTick, checkpointHash,
                "Actual visible Win32 Console + one separate Runner. First accepted preview is followed by 5 s warmup and 55 s wall-clock observation, sampled in nominal 5 s windows. Unique WM_PAINT is not physical monitor Present FPS. Paint gaps include interval-edge silence and are not GC pause measurements. Console/Runner managed and GC counters are process-local; Runner counters identify their latest accepted reply, while OS memory is sampled at the boundary. No forced GC. 4096-frame tape validation/hash/copy work differs from the short 112-tick fixture. Complete Pause/Capture and report aggregation happen after the timed interval; no indefinite-session or other-platform certification.");
            File.WriteAllText(Path.Combine(config.Output, "long-realtime-report.json"), JsonSerializer.Serialize(report, DevelopmentConsoleJson.Default.DevelopmentLongRealtimeReport) + "\n", DevelopmentFormat.Utf8);
        }
    }

    private static DevelopmentLongDistribution Distribution(IEnumerable<double> values)
    {
        double[] sorted = values.Order().ToArray();
        if (sorted.Length == 0) return new(0, null, null, null);
        return new(sorted.Length, sorted.Average(), sorted[(int)Math.Ceiling(sorted.Length * .95) - 1], sorted[^1]);
    }
}
