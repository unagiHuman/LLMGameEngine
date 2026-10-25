using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Rendering.PipelineProbe;

// Main-lane DTO cache. No renderer, module or callback is retained by this UI bridge.
internal sealed class LiveSessionUi
{
    private ShowcaseSessionState? state;
    private string? comparison;
    internal bool ShowPending, Dirty = true;
    internal ShowcaseSessionUiTestAction? TestPending;
    private long nextClock;
    private long pendingSequence;
    internal string? PendingCommandId { get; private set; }
    internal void TrackCommand(string id, long sequence) { PendingCommandId = id; pendingSequence = sequence; }
    internal void ObserveWindow(ShowcaseSessionWindowInfo? window, long sequence)
    {
        if (window is not null && window.PendingCommandId is null && sequence > pendingSequence)
            PendingCommandId = null;
    }
    internal void Refresh(LiveComparisonSession session, LiveShowcaseReport report, bool? windowPause = null, bool? free = null)
    {
        var reply = session.LastReply;
        if (reply?.Status == "accepted" && ShowcaseSessionControls.CanOpenComparison(reply.Path)) comparison = reply.Path;
        var text = new StringBuilder("Live comparison Session\r\n");
        text.AppendLine($"Accepted revision {report.Revision}. Commands {session.RequestCount}/256; bookmarks {session.Bookmarks.Length}/16; images {session.Images.Length}/8.");
        text.AppendLine("Capture draws Start + index * Step, including Warmup + 1 final frame, then stays paused.");
        text.AppendLine("GPU History starts cold. Module reset-hook status is recorded; general simulation rollback is unavailable.");
        text.AppendLine("Camera controls: authored view / free input. A saved view keeps current lighting and exposure.");
        text.AppendLine("Generation numbers identify individual runs; they need not match between A and B.");
        text.AppendLine();
        text.AppendLine(reply is null ? "No Session command yet." : $"Latest {reply.Id}: {reply.Status} | {reply.Code ?? "OK"} | revision {reply.Revision}");
        text.AppendLine("Bookmarks: " + string.Join(", ", session.Bookmarks.Select(b => b.Name)));
        foreach (var image in session.Images)
        {
            var capture = image.Capture;
            text.AppendLine($"Image {capture.Label}: revision {capture.Revision}, sequence {image.Sequence}, {image.Width}x{image.Height}");
            text.AppendLine($"  Source {capture.SourceSha256}");
            text.AppendLine($"  Start {capture.StartTime:R}; Step {capture.StepSeconds:R}; Warmup {capture.WarmupFrames}; Time {capture.Time:R}; moduleReset {capture.ModuleReset}");
            if (capture.GenerationSnapshot is { } snapshot)
            {
                text.AppendLine($"  Clock {snapshot.ClockPolicy}; cold {snapshot.Cold.Time:R}; final sequence {snapshot.Completed?.Sequence}");
                foreach (var history in snapshot.Cold.Histories)
                {
                    var end = snapshot.Completed?.Histories.FirstOrDefault(h => h.Id == history.Id);
                    text.AppendLine($"  {history.Id}: generation {history.Generation}->{end?.Generation}; frames {history.Frames}->{end?.Frames}");
                }
            }
            else text.AppendLine("  Generation metadata unavailable (legacy receipt).");
        }
        if (comparison is not null) text.AppendLine("Comparison: " + comparison);
        string display = text.ToString();
        if (display.Length > 16384) display = display[..16260] + "\r\nPreview capped; complete capture receipts are in session/*.json.\r\n";
        state = new(report.Revision, 0, session.Paused, session.Busy, display, reply?.Id, reply?.Status, comparison,
            windowPause ?? state?.SetWindowPause, free ?? state?.SetFreeCamera);
        Dirty = true;
    }
    internal ShowcaseSessionState? Take(long now, float clock, bool paused, bool busy, bool visible)
    {
        if (state is null || !Dirty && (!visible || now < nextClock)) return null;
        nextClock = now + 250; Dirty = false;
        var update = state with { Clock = clock, Paused = paused, Busy = busy };
        state = state with { SetWindowPause = null, SetFreeCamera = null };
        return update;
    }
}

internal static partial class LiveShowcaseProgram
{
    private static void ReadSessionUiRequests(string output, LiveShowcaseReport report)
    {
        var ui = report.SessionUi!;
        if (TakeRequest(output, "session-ui.show.request")) ui.ShowPending = true;
        if (Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_SESSION_UI_CHECKS") != "1") return;
        string path = Path.Combine(output, "session-ui.test.request.json");
        if (!File.Exists(path) || ui.TestPending is not null) return;
        if (new FileInfo(path).Length > 4096) throw new InvalidDataException("LIVE_SESSION_UI_TEST_SIZE");
        ui.TestPending = JsonSerializer.Deserialize(File.ReadAllText(path), LiveSessionUiJson.Default.ShowcaseSessionUiTestAction)
            ?? throw new InvalidDataException("LIVE_SESSION_UI_TEST_REQUEST");
        File.Delete(path);
    }
    private static void AcceptSessionUiCommand(LivePresentationState state, LiveShowcaseReport report,
        ShowcaseSessionCommand? command, long sequence)
    {
        if (command is null) return;
        if (state.SessionCommands.Count >= 4) throw new InvalidDataException("LIVE_SESSION_UI_COMMAND_CAPACITY");
        state.SessionCommands.Enqueue(command);
        report.SessionUi!.TrackCommand(command.Id, sequence);
    }
    private static void RefreshSessionCommandUi(LiveComparisonSession session, LiveShowcaseReport report,
        LivePresentationState presentation, string? acceptedCommand)
    {
        bool? pause = acceptedCommand switch { "pause" => true, "play" => false, _ => null };
        bool? free = acceptedCommand switch { "camera-authored" => false, "camera-free" => true, _ => null };
        if (pause is { } paused) presentation.Paused = paused;
        report.SessionUi!.Refresh(session, report, pause, free);
        presentation.SaveRequested = true;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ShowcaseSessionUiTestAction))]
internal sealed partial class LiveSessionUiJson : JsonSerializerContext;
