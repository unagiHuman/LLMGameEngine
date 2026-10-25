using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.PipelineProbe;

internal sealed record ShowcaseSessionCommand(string Id, long ExpectedRevision, string Command,
    string? Name = null, string? Other = null, float? Time = null,
    float StartTime = 0, float StepSeconds = 1f / 60, int WarmupFrames = 60);
internal sealed record ShowcaseSessionState(long Revision, float Clock, bool Paused, bool Busy,
    string StatusText, string? ReplyId, string? ReplyStatus, string? ComparisonPath,
    bool? SetWindowPause = null, bool? SetFreeCamera = null);
internal sealed record ShowcaseSessionWindowInfo(string ParentHandle, bool Visible, string StatusHandle,
    int NativeStatusChars, string NativeStatusSha256, string? PendingCommandId,
    string[] EnabledCommands, string? Failure);
internal sealed record ShowcaseSessionUiTestAction(string Id, int ButtonId = 0,
    Dictionary<string, string>? Fields = null, bool DoubleClick = false, bool? Visible = null, bool Space = false);
internal sealed record ShowcaseSessionUiTestObservation(string Id, string? CommandId,
    Dictionary<string, string> Fields, string[] EnabledCommands, bool WindowPaused, bool FreeInput, string ClockText, string? Failure);

internal static class ShowcaseSessionControls
{
    internal static ShowcaseSessionCommand Create(int id, long revision, string command, string name,
        string time, string start, string step, string warmup)
    {
        float Number(string value) => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float n)
            && float.IsFinite(n) ? n : throw new InvalidDataException("LIVE_SESSION_UI_NUMBER");
        float? seek = command == "seek" ? Number(time) : null;
        float first = command == "capture" ? Number(start) : 0;
        float delta = command == "capture" ? Number(step) : 1f / 60;
        int frames = command == "capture" ? int.TryParse(warmup, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            ? n : throw new InvalidDataException("LIVE_SESSION_UI_WARMUP") : 60;
        return new("ui-" + Guid.NewGuid().ToString("N"), revision, command,
            command is "bookmark-save" or "bookmark-restore" ? name : command is "capture" or "compare" ? id == 3107 ? "B" : "A" : null,
            command == "compare" ? "B" : null, seek, first, delta, frames);
    }
    internal static bool PendingCompleted(string? pending, ShowcaseSessionState state)
        => pending is not null && state.ReplyId == pending
            && (state.ReplyStatus is "rejected" or "completed" || state.ReplyStatus == "accepted" && !state.Busy);
    internal static bool CanOpenComparison(string? path) => path is not null && Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetFileName(path), "comparison.html", StringComparison.Ordinal)
        && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "session", StringComparison.Ordinal)
        && File.Exists(path);
}

internal sealed partial class ShowcaseWindow
{
    private nint sessionWindow, sessionStatus, sessionClock;
    private readonly Dictionary<int, nint> sessionButtons = [];
    private readonly Dictionary<string, nint> sessionFields = new(StringComparer.Ordinal);
    private ShowcaseSessionState? sessionState;
    private ShowcaseSessionCommand? sessionCommand;
    private string? sessionPending, sessionFailure;
    private string sessionDisplay = "This host has no comparison Session. Use the Live authoring host.";
    private bool sessionWindowChanged;

    internal bool EffectivePreviewPaused => Paused || sessionState?.Paused == true;
    internal void SetSessionState(ShowcaseSessionState state)
    {
        if (state.Revision < 1 || !float.IsFinite(state.Clock) || state.StatusText.Length > 16384
            || state.ReplyId?.Length > 48 || state.ReplyStatus?.Length > 32)
            throw new InvalidDataException("SHOWCASE_SESSION_STATE_BOUNDS");
        bool controlsChanged = sessionState is null || sessionState.Busy != state.Busy
            || sessionState.Paused != state.Paused || sessionState.Revision != state.Revision;
        sessionState = state;
        if (state.SetWindowPause is { } pause) Paused = pause;
        if (state.SetFreeCamera is { } enabled)
        {
            if (freeCamera != enabled) ResetCameraInput(); freeCamera = enabled;
        }
        if (ShowcaseSessionControls.PendingCompleted(sessionPending, state))
        { sessionPending = null; controlsChanged = true; }
        if (state.StatusText != sessionDisplay)
        {
            sessionDisplay = state.StatusText;
            if (sessionStatus != 0) _ = NativeDemo.Text(sessionStatus, sessionDisplay);
            sessionWindowChanged = true;
        }
        if (sessionClock != 0) _ = NativeDemo.Text(sessionClock,
            $"Clock {state.Clock.ToString("F3", CultureInfo.InvariantCulture)} s | revision {state.Revision} | {(state.Busy ? "Capturing" : state.Paused ? "Paused" : "Playing")}");
        if (controlsChanged) sessionWindowChanged = true;
        UpdateSessionControls();
    }
    internal ShowcaseSessionCommand? TakeSessionCommand()
    { var command = sessionCommand; sessionCommand = null; return command; }
    internal ShowcaseWindowInfo? TakeAuthoringWindowObservation()
    {
        bool changed = sessionWindowChanged; sessionWindowChanged = false;
        return TakeComponentInspectorWindowObservation() ?? (changed ? Inspect() : null);
    }
    internal void ShowSessionWindow()
    {
        ResetCameraInput();
        try
        {
            if (sessionWindow == 0)
            {
                sessionWindow = NativeDemo.Create(0, className, "Comparison Session | Live authoring",
                    0x00cf0000, 190, 100, 1050, 850, parent, 0, instance, 0);
                if (sessionWindow == 0) throw new InvalidOperationException("SHOWCASE_SESSION_WINDOW");
                Windows.Add(sessionWindow, this);
                sessionClock = SessionControl("STATIC", "Waiting for Live Session", 18, 12, 990, 24, 0, 0x50000000);
                AddSessionButton(3101, "Pause", 18, 46); AddSessionButton(3102, "Play", 124, 46);
                SessionLabel("Seek time (s)", 242, 52); AddSessionField("time", "0", 352, 48, 100, 32);
                AddSessionButton(3103, "Seek", 466, 46);
                SessionLabel("Bookmark", 18, 94); AddSessionField("name", "view", 124, 90, 220, 48);
                AddSessionButton(3104, "Save view", 356, 88); AddSessionButton(3105, "Restore view", 466, 88, 132);
                SessionLabel("Capture start", 18, 136); AddSessionField("start", "0", 124, 132, 110, 32);
                SessionLabel("Step (s)", 250, 136); AddSessionField("step", "0.016666668", 330, 132, 160, 32);
                SessionLabel("Warmup frames", 504, 136); AddSessionField("warmup", "60", 640, 132, 94, 4);
                AddSessionButton(3106, "Capture A", 18, 172, 126); AddSessionButton(3107, "Capture B", 154, 172, 126);
                AddSessionButton(3108, "Compare A/B", 290, 172, 140); AddSessionButton(3111, "View A/B", 440, 172, 126);
                AddSessionButton(3109, "Authored camera", 18, 214, 164); AddSessionButton(3110, "Free camera input", 192, 214, 174);
                sessionStatus = SessionControl("EDIT", sessionDisplay, 18, 264, 990, 510, 0, 0x503018c4, 0x200);
                NativeDemo.Send(sessionStatus, 0xc5, 16384, 0);
            }
            NativeDemo.Show(sessionWindow, 5);
            NativeDemo.Update(sessionWindow); sessionWindowChanged = true; UpdateSessionControls();
        }
        catch (InvalidOperationException error) { sessionFailure = error.Message; CloseSessionWindow(); sessionWindowChanged = true; }
    }
    private nint SessionControl(string kind, string text, int x, int y, int width, int height, int id, uint style, uint extended = 0)
    {
        nint handle = NativeDemo.Create(extended, kind, text, style, x, y, width, height, sessionWindow, id, instance, 0);
        if (handle == 0) throw new InvalidOperationException("SHOWCASE_SESSION_CONTROL");
        NativeDemo.Send(handle, 0x30, (nuint)ComponentNative.StockObject(17), 1); return handle;
    }
    private void SessionLabel(string text, int x, int y) => _ = SessionControl("STATIC", text, x, y, 130, 24, 0, 0x50000000);
    private void AddSessionButton(int id, string text, int x, int y, int width = 96)
        => sessionButtons.Add(id, SessionControl("BUTTON", text, x, y, width, 32, id, 0x50010000));
    private void AddSessionField(string name, string text, int x, int y, int width, int limit)
    {
        nint edit = SessionControl("EDIT", text, x, y, width, 26, 0, 0x50010080, 0x200);
        NativeDemo.Send(edit, 0xc5, (nuint)limit, 0); sessionFields.Add(name, edit);
    }
    private string SessionField(string name)
    {
        var text = new StringBuilder(64); _ = ComponentNative.ReadText(sessionFields[name], text, text.Capacity); return text.ToString();
    }
    private void UpdateSessionControls()
    {
        bool enabled = sessionState is not null && !sessionState.Busy && sessionPending is null;
        foreach (var button in sessionButtons)
            _ = SessionNative.Enable(button.Value, button.Key == 3111 ? ShowcaseSessionControls.CanOpenComparison(sessionState?.ComparisonPath) ? 1 : 0 : enabled ? 1 : 0);
        foreach (var field in sessionFields.Values) _ = SessionNative.Enable(field, enabled ? 1 : 0);
    }
    private void QueueSessionButton(int id)
    {
        if (id == 3111)
        {
            if (ShowcaseSessionControls.CanOpenComparison(sessionState?.ComparisonPath))
            {
                nint result = SessionNative.Open(sessionWindow, "open", sessionState!.ComparisonPath!, null, null, 5);
                if (result <= 32) { sessionFailure = "SHOWCASE_SESSION_COMPARE_OPEN"; sessionWindowChanged = true; }
            }
            return;
        }
        if (sessionState is null || sessionState.Busy || sessionPending is not null) return;
        string? command = id switch { 3101 => "pause", 3102 => "play", 3103 => "seek", 3104 => "bookmark-save",
            3105 => "bookmark-restore", 3106 or 3107 => "capture", 3108 => "compare", 3109 => "camera-authored", 3110 => "camera-free", _ => null };
        if (command is null) return;
        try
        {
            string Field(string key, string fallback) => sessionFields.ContainsKey(key) ? SessionField(key) : fallback;
            sessionCommand = ShowcaseSessionControls.Create(id, sessionState.Revision, command, Field("name", "view"),
                Field("time", "0"), Field("start", "0"), Field("step", "0.016666668"), Field("warmup", "60"));
            sessionPending = sessionCommand.Id; sessionFailure = null;
        }
        catch (InvalidDataException error)
        {
            sessionFailure = error.Message;
            _ = NativeDemo.Text(sessionStatus, sessionFailure + "\r\n" + sessionDisplay);
        }
        sessionWindowChanged = true; UpdateSessionControls();
    }
    private bool QueueSessionInput(int id)
    {
        if (sessionState is null) return false;
        QueueSessionButton(id); return true;
    }
    private bool RouteSessionWindow(nint hwnd, uint message, nuint wp, nint lp)
    {
        if (hwnd != sessionWindow || sessionWindow == 0) return false;
        if (message == 0x10 || message == 0x100 && wp == 0x1b)
        { NativeDemo.Show(sessionWindow, 0); sessionWindowChanged = true; return true; }
        if (message == 0x111 && ((wp >> 16) & 0xffff) == 0)
        {
            int id = (int)(wp & 0xffff);
            if (sessionButtons.TryGetValue(id, out var owned) && lp == owned) QueueSessionButton(id);
            return true;
        }
        if (message == 5 && sessionStatus != 0)
        {
            long size = (long)lp;
            _ = ComponentNative.Move(sessionStatus, 18, 264, Math.Max(120, (int)(size & 0xffff) - 36),
                Math.Max(100, (int)((size >> 16) & 0xffff) - 282), 1); return true;
        }
        // Inspector keyboard never becomes gameplay camera input or Space-pause.
        return message is 0x100 or 0x101 or 0x104 or 0x105;
    }
    private void ToggleSessionWindow()
    {
        if (sessionWindow != 0 && NativeDemo.Visible(sessionWindow) != 0)
        { NativeDemo.Show(sessionWindow, 0); sessionWindowChanged = true; }
        else ShowSessionWindow();
    }
    private static bool HideSessionOnEscape(NativeDemo.Message message)
    {
        if (message.Id != 0x100 || message.WParam != 0x1b) return false;
        foreach (var window in Windows.Values)
            if (window.sessionWindow != 0 && (message.Window == window.sessionWindow
                || SessionNative.Child(window.sessionWindow, message.Window) != 0))
            {
                NativeDemo.Show(window.sessionWindow, 0); window.sessionWindowChanged = true; return true;
            }
        return false;
    }
    private ShowcaseSessionWindowInfo? InspectSessionWindow()
    {
        if (sessionWindow == 0 && sessionState is null && sessionFailure is null) return null;
        var text = new StringBuilder(16385);
        if (sessionStatus != 0) _ = ComponentNative.ReadText(sessionStatus, text, text.Capacity);
        string[] commands = sessionButtons.Where(b => SessionNative.Enabled(b.Value) != 0).Select(b => b.Key.ToString(CultureInfo.InvariantCulture)).ToArray();
        return new(sessionWindow.ToString("X"), sessionWindow != 0 && NativeDemo.Visible(sessionWindow) != 0,
            sessionStatus.ToString("X"), text.Length, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))),
            sessionPending, commands, sessionFailure);
    }
    private void CloseSessionWindow()
    {
        if (sessionWindow != 0) { Windows.Remove(sessionWindow); NativeDemo.Destroy(sessionWindow); }
        sessionWindow = sessionStatus = sessionClock = 0; sessionButtons.Clear(); sessionFields.Clear();
    }
    internal ShowcaseSessionUiTestObservation CheckSessionUi(ShowcaseSessionUiTestAction action)
    {
        if (Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_SESSION_UI_CHECKS") != "1")
            throw new InvalidOperationException("LIVE_SESSION_UI_TEST_DISABLED");
        if (string.IsNullOrEmpty(action.Id) || action.Id.Length > 48 || !action.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new InvalidDataException("LIVE_SESSION_UI_TEST_ID");
        if (action.Visible == true) ShowSessionWindow();
        if (sessionWindow == 0) throw new InvalidOperationException("LIVE_SESSION_UI_TEST_WINDOW");
        if (action.Fields is { } fields)
            foreach (var field in fields)
            {
                if (!sessionFields.TryGetValue(field.Key, out var handle) || field.Value.Length > 48)
                    throw new InvalidDataException("LIVE_SESSION_UI_TEST_FIELD");
                _ = NativeDemo.Text(handle, field.Value);
            }
        if (action.Space) _ = NativeDemo.Send(parent, 0x100, 0x20, 0);
        if (action.ButtonId != 0)
        {
            if (!sessionButtons.TryGetValue(action.ButtonId, out var button) || action.ButtonId == 3111)
                throw new InvalidDataException("LIVE_SESSION_UI_TEST_BUTTON");
            _ = NativeDemo.Send(button, 0xf5, 0, 0); // BM_CLICK through the actual owned BUTTON/WM_COMMAND path.
            if (action.DoubleClick) _ = NativeDemo.Send(button, 0xf5, 0, 0);
        }
        if (action.Visible == false) _ = NativeDemo.Send(sessionWindow, 0x10, 0, 0);
        var clockText = new StringBuilder(256); _ = ComponentNative.ReadText(sessionClock, clockText, clockText.Capacity);
        return new(action.Id, sessionPending, sessionFields.ToDictionary(p => p.Key, p => SessionField(p.Key)),
            sessionButtons.Where(b => SessionNative.Enabled(b.Value) != 0).Select(b => b.Key.ToString(CultureInfo.InvariantCulture)).ToArray(),
            Paused, freeCamera, clockText.ToString(), sessionFailure);
    }
}

internal static partial class SessionNative
{
    [LibraryImport("user32.dll", EntryPoint = "IsChild")] internal static partial int Child(nint parent, nint window);
    [LibraryImport("user32.dll", EntryPoint = "EnableWindow")] internal static partial int Enable(nint window, int enable);
    [LibraryImport("user32.dll", EntryPoint = "IsWindowEnabled")] internal static partial int Enabled(nint window);
    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint Open(nint window, string verb, string path, string? parameters, string? directory, int show);
}
