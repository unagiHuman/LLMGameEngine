using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>New CPU UI-contract cases only. No native window, Cook, GPU, source Build or old Session suite.</summary>
internal static class LiveSessionUiChecks
{
    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var checks = new List<string>(); string? failure = null;
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        void Reject(Action action, string code, string name)
        {
            try { action(); }
            catch (InvalidDataException error) when (error.Message == code) { checks.Add(name); return; }
            throw new InvalidOperationException(name);
        }
        ShowcaseSessionCommand Create(int id, string command, string time = "0", string start = "0", string step = "0.016666668", string warmup = "60")
            => ShowcaseSessionControls.Create(id, 7, command, "saved-view", time, start, step, warmup);
        try
        {
            var priorCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                var seek = Create(3103, "seek", time: "1.25");
                var capture = Create(3106, "capture", start: "2.5", step: "0.025", warmup: "2");
                Check(seek.Time == 1.25f && capture.StartTime == 2.5f && capture.StepSeconds == .025f && capture.WarmupFrames == 2,
                    "UI parses decimal numbers with invariant culture even under a comma-decimal current culture");
                Reject(() => Create(3103, "seek", time: "1,25"), "LIVE_SESSION_UI_NUMBER", "localized comma-decimal input is rejected instead of reinterpreted");
            }
            finally { CultureInfo.CurrentCulture = priorCulture; }
            Reject(() => Create(3103, "seek", time: "NaN"), "LIVE_SESSION_UI_NUMBER", "nonfinite seek text is rejected before creating a command");
            Reject(() => Create(3106, "capture", start: "Infinity"), "LIVE_SESSION_UI_NUMBER", "nonfinite replay start text is rejected");
            Reject(() => Create(3106, "capture", step: "1e100"), "LIVE_SESSION_UI_NUMBER", "float overflow in replay step is rejected");
            Reject(() => Create(3106, "capture", warmup: "2.0"), "LIVE_SESSION_UI_WARMUP", "fractional warmup text is rejected");
            Reject(() => Create(3106, "capture", warmup: "2147483648"), "LIVE_SESSION_UI_WARMUP", "integer overflow in warmup text is rejected");
            Reject(() => Create(3106, "capture", warmup: "-1"), "LIVE_SESSION_UI_WARMUP", "signed negative warmup text is rejected by UI integer parsing");
            var captureA = Create(3106, "capture", start: "1", step: "0.02", warmup: "3");
            var captureB = Create(3107, "capture", start: "1", step: "0.02", warmup: "3");
            var compare = Create(3108, "compare");
            Check(captureA.Name == "A" && captureB.Name == "B" && compare.Name == "A" && compare.Other == "B"
                && captureA.StartTime == captureB.StartTime && captureA.StepSeconds == captureB.StepSeconds && captureA.WarmupFrames == captureB.WarmupFrames,
                "A and B buttons produce their fixed labels with the same schedule and Compare selects A/B");
            Check(captureA.Id != captureB.Id && captureA.Id.StartsWith("ui-", StringComparison.Ordinal)
                && captureA.Id.Length <= 48 && captureA.ExpectedRevision == 7 && captureB.ExpectedRevision == 7,
                "each UI action receives a distinct bounded ID and preserves the displayed expected revision");
            var bookmark = Create(3104, "bookmark-save");
            Check(bookmark.Name == "saved-view" && bookmark.Other is null && bookmark.Time is null,
                "bookmark controls preserve their name independently of the fixed capture labels");
            var pause = Create(3101, "pause", time: "NaN", start: "NaN", step: "NaN", warmup: "bad");
            Check(pause.Time is null && pause.StartTime == 0 && pause.StepSeconds == 1f / 60 && pause.WarmupFrames == 60,
                "commands unrelated to numeric fields do not parse or forward those draft values");

            ShowcaseSessionState Reply(string? id, string? status, bool busy)
                => new(7, 1, true, busy, "fixture", id, status, null);
            Check(!ShowcaseSessionControls.PendingCompleted(captureA.Id, Reply(captureA.Id, "accepted", true)),
                "accepted Capture retains its pending ID while replay is Busy");
            Check(!ShowcaseSessionControls.PendingCompleted(captureA.Id, Reply(captureB.Id, "completed", false))
                && !ShowcaseSessionControls.PendingCompleted(captureA.Id, Reply(captureB.Id, "rejected", false)),
                "another command ID cannot release the pending UI command");
            Check(ShowcaseSessionControls.PendingCompleted(captureA.Id, Reply(captureA.Id, "completed", false))
                && ShowcaseSessionControls.PendingCompleted(captureA.Id, Reply(captureA.Id, "rejected", false)),
                "matching completed or rejected Capture acknowledgement releases pending controls");
            Check(ShowcaseSessionControls.PendingCompleted(pause.Id, Reply(pause.Id, "accepted", false))
                && !ShowcaseSessionControls.PendingCompleted(null, Reply(pause.Id, "accepted", false))
                && !ShowcaseSessionControls.PendingCompleted(pause.Id, Reply(pause.Id, "queued", false)),
                "ordinary accepted commands complete when idle and unknown statuses do not release pending controls");

            ShowcaseSessionWindowInfo Window(string? pending)
                => new("fixture-parent", true, "fixture-status", 0, "fixture-hash", pending, [], null);
            var pendingUi = new LiveSessionUi();
            Check(pendingUi.PendingCommandId is null, "a new host UI bridge permits CLI requests before any UI command is tracked");
            pendingUi.TrackCommand(captureA.Id, 100);
            Check(pendingUi.PendingCommandId == captureA.Id,
                "tracking a UI command exposes its pending ID so independent CLI requests wait for its window acknowledgement");
            pendingUi.ObserveWindow(Window(null), 99);
            pendingUi.ObserveWindow(Window(null), 100);
            Check(pendingUi.PendingCommandId == captureA.Id,
                "old or equal frame sequence cannot release a tracked command from a previously clear window");
            pendingUi.ObserveWindow(null, 101);
            Check(pendingUi.PendingCommandId == captureA.Id,
                "an unknown window observation cannot release a tracked command even at a later sequence");
            pendingUi.ObserveWindow(Window(captureA.Id), 101);
            pendingUi.ObserveWindow(Window(captureB.Id), 102);
            Check(pendingUi.PendingCommandId == captureA.Id,
                "later observations with a pending window command keep CLI requests gated");
            pendingUi.ObserveWindow(Window(null), 103);
            Check(pendingUi.PendingCommandId is null,
                "a later observed clear window releases the tracked ID and permits independent CLI requests again");
            pendingUi.TrackCommand(captureB.Id, 200);
            pendingUi.ObserveWindow(Window(null), 104);
            bool heldNewCommand = pendingUi.PendingCommandId == captureB.Id;
            pendingUi.ObserveWindow(Window(null), 201);
            Check(heldNewCommand && pendingUi.PendingCommandId is null,
                "tracking a subsequent command replaces the sequence barrier so a prior clear acknowledgement cannot release it");

            var session = new LiveComparisonSession(Path.Combine(output, "host"));
            var report = new LiveShowcaseReport { Revision = 7 }; var ui = new LiveSessionUi();
            Check(ui.Take(0, 1, false, false, true) is null, "UI cache supplies no packet before an explicit metadata refresh");
            ui.Refresh(session, report, windowPause: true, free: false);
            var first = ui.Take(100, 2.5f, true, false, false)!;
            Check(first is { Revision: 7, Clock: 2.5f, Paused: true, Busy: false, SetWindowPause: true, SetFreeCamera: false }
                && first.StatusText.Contains("Commands 0/256", StringComparison.Ordinal),
                "initial dirty metadata reaches a hidden window and carries explicit one-shot controls");
            Check(ui.Take(101, 2.6f, true, false, false) is null,
                "clean hidden window emits no extra packet immediately after metadata delivery");
            Check(ui.Take(349, 3, false, true, true) is null, "visible clock update waits for the declared 250ms interval");
            Check(ui.Take(350, 3.25f, false, true, false) is null,
                "clean hidden window emits no periodic clock packet after the timer interval");
            var tick = ui.Take(351, 3.25f, false, true, true)!;
            Check(tick is { Clock: 3.25f, Paused: false, Busy: true, SetWindowPause: null, SetFreeCamera: null }
                && tick.StatusText == first.StatusText,
                "visible clock packet updates observations without replaying pause/free mutations or rebuilding metadata");
            Check(ui.Take(600, 3.5f, false, true, true) is null && ui.Take(601, 3.75f, false, true, true)?.Clock == 3.75f,
                "successive visible clock packets retain the 250ms cadence");
            ui.Refresh(session, report, windowPause: false, free: true);
            var controls = ui.Take(602, 4, false, false, false)!;
            var controlsTick = ui.Take(852, 4.25f, false, false, true)!;
            Check(controls is { SetWindowPause: false, SetFreeCamera: true }
                && controlsTick is { SetWindowPause: null, SetFreeCamera: null },
                "a later explicit play/free update is delivered once and cleared from subsequent clock packets");
            ui.Refresh(session, report);
            var pureMetadata = ui.Take(853, 4.5f, false, false, false)!;
            Check(pureMetadata is { SetWindowPause: null, SetFreeCamera: null },
                "metadata-only refresh does not invent a pause or camera mutation");
            var coalesced = new LiveSessionUi();
            coalesced.Refresh(session, report, windowPause: true, free: true);
            coalesced.Refresh(session, report);
            var preserved = coalesced.Take(1000, 4.5f, false, false, false)!;
            Check(preserved is { SetWindowPause: true, SetFreeCamera: true },
                "metadata refresh preserves both explicit controls until their first packet is taken");
            coalesced.Refresh(session, report, windowPause: true, free: true);
            coalesced.Refresh(session, report, windowPause: false, free: false);
            coalesced.Refresh(session, report);
            var replaced = coalesced.Take(1001, 4.5f, false, false, false)!;
            Check(replaced is { SetWindowPause: false, SetFreeCamera: false },
                "later explicit false replaces an unsent true and survives a following metadata refresh");
            coalesced.Refresh(session, report);
            var consumed = coalesced.Take(1002, 4.5f, false, false, false)!;
            var consumedClock = coalesced.Take(1252, 4.5f, false, false, true)!;
            Check(consumed is { SetWindowPause: null, SetFreeCamera: null }
                && consumedClock is { SetWindowPause: null, SetFreeCamera: null },
                "after Take neither later metadata nor visible clock updates resend consumed controls");

            int resets = 0;
            bool Process(ShowcaseSessionCommand value) => session.ProcessRequest(new(value.Id, value.ExpectedRevision, value.Command,
                value.Name, value.Other, value.Time, value.StartTime, value.StepSeconds, value.WarmupFrames), 4.5f,
                ForwardCamera.Game, 7, "fixture-source", _ => resets++, null);
            var staleSeek = Create(3103, "seek", time: "3") with { ExpectedRevision = 6 };
            Check(!Process(staleSeek) && session.LastReply is { Id: var staleId, Status: "rejected", Code: "LIVE_SESSION_REVISION" }
                && staleId == staleSeek.Id && resets == 0 && session.Elapsed(4.5f) == 4.5f,
                "typed UI command reaches common revision validation and rejection retains its identity without mutation");
            var excessiveWarmup = Create(3106, "capture", warmup: "241");
            Check(!Process(excessiveWarmup) && session.LastReply is { Id: var warmupId, Status: "rejected", Code: "LIVE_SESSION_REPLAY_SCHEDULE" }
                && warmupId == excessiveWarmup.Id && resets == 0 && !session.Busy,
                "parsable UI values still use the common replay-range validator before History reset");
            ui.Refresh(session, report);
            var rejected = ui.Take(854, 4.5f, false, false, false)!;
            Check(rejected.ReplyId == excessiveWarmup.Id && rejected.ReplyStatus == "rejected"
                && rejected.StatusText.Contains("LIVE_SESSION_REPLAY_SCHEDULE", StringComparison.Ordinal)
                && rejected.SetWindowPause is null && rejected.SetFreeCamera is null,
                "rejected common request refresh exposes its repair code and matching ID without UI state mutations");

            var comparisonDirectory = Path.Combine(output, "session"); Directory.CreateDirectory(comparisonDirectory);
            var comparisonPath = Path.Combine(comparisonDirectory, "comparison.html"); File.WriteAllText(comparisonPath, "<!doctype html><title>fixture</title>");
            var anotherDirectory = Path.Combine(output, "other"); Directory.CreateDirectory(anotherDirectory);
            var otherPath = Path.Combine(anotherDirectory, "comparison.html"); File.WriteAllText(otherPath, "fixture");
            var otherName = Path.Combine(comparisonDirectory, "other.html"); File.WriteAllText(otherName, "fixture");
            Check(ShowcaseSessionControls.CanOpenComparison(comparisonPath), "View A/B accepts the existing absolute session/comparison.html artifact");
            Check(!ShowcaseSessionControls.CanOpenComparison(null)
                && !ShowcaseSessionControls.CanOpenComparison(Path.GetRelativePath(output, comparisonPath))
                && !ShowcaseSessionControls.CanOpenComparison(otherPath) && !ShowcaseSessionControls.CanOpenComparison(otherName)
                && !ShowcaseSessionControls.CanOpenComparison(Path.Combine(output, "missing", "session", "comparison.html")),
                "View A/B rejects missing, relative, wrong-directory and other HTML artifacts");

            var stateMessage = new ShowcaseMessage("frame") { SessionState = controls, ShowSessionWindow = true };
            var stateJson = JsonSerializer.Serialize(stateMessage, ShowcaseJson.Default.ShowcaseMessage);
            var decodedState = JsonSerializer.Deserialize(stateJson, ShowcaseJson.Default.ShowcaseMessage)!;
            Check(decodedState.SessionState == controls && decodedState.ShowSessionWindow && decodedState.SessionCommand is null,
                "generated ShowcaseJson roundtrip preserves state and one-shot pause/free controls separately from commands");
            var commandMessage = new ShowcaseMessage("presented") { SessionCommand = captureB };
            var commandJson = JsonSerializer.Serialize(commandMessage, ShowcaseJson.Default.ShowcaseMessage);
            var decodedCommand = JsonSerializer.Deserialize(commandJson, ShowcaseJson.Default.ShowcaseMessage)!;
            Check(decodedCommand.SessionCommand is { } restoredCommand && restoredCommand == captureB && decodedCommand.SessionState is null
                && restoredCommand.Id == captureB.Id && restoredCommand.ExpectedRevision == 7,
                "generated ShowcaseJson roundtrip preserves exact command ID, label, revision and replay schedule");
            var clockMessage = new ShowcaseMessage("frame") { SessionState = controlsTick };
            var decodedClock = JsonSerializer.Deserialize(JsonSerializer.Serialize(clockMessage, ShowcaseJson.Default.ShowcaseMessage), ShowcaseJson.Default.ShowcaseMessage)!;
            Check(decodedClock.SessionState is { SetWindowPause: null, SetFreeCamera: null } && decodedClock.SessionCommand is null
                && !decodedClock.ShowSessionWindow, "a generated clock-only packet contains no command, focus-show request or pause/free mutation");
            File.WriteAllText(Path.Combine(output, "state-message.json"), stateJson);
            File.WriteAllText(Path.Combine(output, "command-message.json"), commandJson);
        }
        catch (Exception error) { failure = error.ToString(); }
        var result = new LiveSessionUiCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure,
            "New CPU UI parser, pending acknowledgement, dirty/visible 250ms cache, one-shot controls, common typed-request rejection, comparison artifact path and generated IPC serialization. No native UI, Cook, GPU, source Build or old suite certification.");
        File.WriteAllText(Path.Combine(output, "checks.json"), JsonSerializer.Serialize(result, LiveSessionUiChecksJson.Default.LiveSessionUiCheckReport));
        Console.WriteLine("Live Session UI checks: " + checks.Count + "; " + (failure is null ? "passed" : failure));
        return failure is null ? 0 : 1;
    }
}

internal sealed record LiveSessionUiCheckReport(string Status, string[] Checks, string? Failure, string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveSessionUiCheckReport))]
internal sealed partial class LiveSessionUiChecksJson : JsonSerializerContext;
