using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// Shared by the existing showcase host and game samples; no per-frame image marshaling.
internal static class GraphicsShowcaseConsumer
{
    internal static RenderPresentMode RequestedPresentMode(string? value) => value switch
    {
        null or "fifo" => RenderPresentMode.Fifo,
        "mailbox" => RenderPresentMode.Mailbox,
        "immediate" => RenderPresentMode.Immediate,
        _ => throw new RenderContractException("LIVE_PRESENT_ARGUMENT", "expected fifo, mailbox or immediate")
    };
    internal static double? RequestedFrameCap(string? value, out bool enabled)
    {
        enabled = value is not (null or "off");
        if (!enabled || value == "display") return null;
        if (!double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double rate)
            || !double.IsFinite(rate) || rate < 20_000_000d / long.MaxValue || rate > Stopwatch.Frequency)
            throw new RenderContractException("LIVE_FPS_CAP_ARGUMENT", "expected display, off or a representable positive frame rate");
        return rate;
    }
    private static void Write(StreamWriter writer, ShowcaseMessage message)
    { writer.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); writer.Flush(); }
    private static ShowcaseMessage Read(StreamReader reader, bool pump = false, ShowcasePeerLease? lease = null)
    {
        var read = reader.ReadLineAsync(); var clock = Stopwatch.StartNew();
        while (!read.IsCompleted)
        { if (lease is null ? clock.Elapsed.TotalSeconds > 30 : lease.Expired()) throw new TimeoutException("SHOWCASE_PEER_TIMEOUT"); if (pump) ShowcaseWindow.Pump(); Thread.Sleep(1); }
        return JsonSerializer.Deserialize(read.GetAwaiter().GetResult() ?? throw new IOException("SHOWCASE_PEER_EOF"), ShowcaseJson.Default.ShowcaseMessage)
            ?? throw new IOException("SHOWCASE_PEER_MESSAGE");
    }
    internal static int Run(string output)
    {
        bool observe=Environment.GetEnvironmentVariable("ENGINE_RENDER_FRAME_TIMINGS")=="1";
        string? requestedContexts=Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_GPU_PRESENT_CONTEXTS");
        int presentContexts=string.IsNullOrWhiteSpace(requestedContexts)||requestedContexts=="1"?1:
            requestedContexts=="2"?2:throw new RenderContractException("SHOWCASE_PRESENT_CONTEXTS");
        SharedGpuPresenter? presenter = null; ShowcaseWindow? window = null;
        var reader = new StreamReader(Console.OpenStandardInput()); var writer = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        try
        {
            var initial = Read(reader);
            var connection = initial.Connection ?? throw new IOException("SHOWCASE_CONNECT");
            if (connection.ConsumerProcessId != Environment.ProcessId) throw new IOException("SHOWCASE_CONSUMER_PID");
            var requestedMode = RequestedPresentMode(initial.RequestedPresentMode);
            _ = RequestedFrameCap(initial.RequestedFrameCap, out _);
            window = new(); window.ConfigureCamera(initial.FreeCamera); Write(writer, new("handles-adopted"));
            presenter = initial.RequestedPresentMode is null ? new(window.Image, connection) : new(window.Image, connection, requestedMode);
            Write(writer, new("ready", Present: initial.RequestedPresentMode is null && initial.RequestedFrameCap is null ? null : presenter.Observation(), Window: window.Inspect()) {
                CameraInput = window.TakeCameraInput(), FocusLossCount = window.FocusLossCount,
                RequestedPresentMode = initial.RequestedPresentMode, RequestedFrameCap = initial.RequestedFrameCap });
            bool keyboard = initial.Title is not null;
            window.KeyboardMode = keyboard;
            using var lease = new ShowcasePeerLease(connection.ProducerProcessId);
            for (;;)
            {
                var message = Read(reader, true, lease); if (message.Kind == "close") break;
                if (message.Kind is "work-begin" or "work-pulse" or "work-end")
                { lease.Update(message); Write(writer, new("working") { Work = message.Work }); continue; }
                lease.OrdinaryMessage();
                if (message.ComponentInspectorText is { } componentText) window.SetComponentInspectorText(componentText);
                if (message.ShowComponentInspector) window.ShowComponentInspector();
                if (message.SessionState is { } sessionState) window.SetSessionState(sessionState);
                if (message.ShowSessionWindow) window.ShowSessionWindow();
                ShowcaseSessionUiTestObservation? sessionTest = message.SessionUiTestAction is { } test ? window.CheckSessionUi(test) : null;
                if (message.Kind == "reconnect")
                {
                    var candidate = message.Connection ?? throw new IOException("SHOWCASE_RECONNECT");
                    if (candidate.ConsumerProcessId != Environment.ProcessId || candidate.ProducerProcessId != connection.ProducerProcessId)
                        throw new IOException("SHOWCASE_RECONNECT_PID");
                    Write(writer, new("handles-adopted"));
                    if (message.TestFault == "exit-after-adoption") Environment.Exit(91);
                    try
                    {
                        presenter.ReplaceConnection(candidate);
                        if (message.TestFault == "bad-json-after-adoption") { writer.WriteLine("{invalid-json"); writer.Flush(); }
                        else Write(writer, new("ready", Window: window.Inspect()));
                    }
                    catch (Exception error) { Write(writer, new("rejected", Failure: error.ToString())); }
                    continue;
                }
                if (message.Kind == "poll")
                {
                    ShowcaseWindow.Pump(); Write(writer, new("state", Paused: window.Paused, Close: window.CloseRequested,
                        Capture: window.TakeCaptureRequest()) { Input = keyboard ? window.TakeInput() : null, CameraInput = window.TakeCameraInput(), FocusLossCount = window.FocusLossCount }); continue;
                }
                var frame = message.Frame ?? throw new IOException("SHOWCASE_FRAME");
                long received=observe?Stopwatch.GetTimestamp():0;
                long presentStarted=observe?Stopwatch.GetTimestamp():0;
                var release = presentContexts==1 ? presenter.Present(frame, message.Capture)
                    : presenter.PresentPipelined(frame, message.Capture, presentContexts); string? path = null;
                long presentReturned=observe?Stopwatch.GetTimestamp():0;
                if (message.Capture)
                {
                    var rgba = presenter.CaptureDiagnosticRgba(); path = Path.Combine(output, "aureole-" + frame.Sequence + ".png");
                    PngCapture.Write(path, rgba, (int)frame.Width, (int)frame.Height);
                }
                long diagnosticDone=observe?Stopwatch.GetTimestamp():0;
                ShowcaseWindow.Pump(); var observation = presenter.Observation();
                window.Title(message.Title ?? ("LLM Game Engine | Vulkan 1920 x 1080 | " + (window.EffectivePreviewPaused ? "Paused" : "Playing") + " | " + window.CameraHelp + " | K: Comparison | I: Shader components | Space: pause | C: capture | Esc: release/close"));
                long uiDone=observe?Stopwatch.GetTimestamp():0;
                if (message.TestFault == "missing-reply") continue;
                Write(writer, new("presented", Release: message.TestFault == "missing-release" ? null : release, Present: observation, CapturePath: path,
                    Paused: window.Paused, Close: window.CloseRequested, Capture: window.TakeCaptureRequest()){
                    FocusLossCount = window.FocusLossCount,
                    Input = keyboard ? window.TakeInput() : null,
                    CameraInput = window.TakeCameraInput(), SessionCommand = window.TakeSessionCommand(), SessionUiTest = sessionTest,
                    FrameTiming=observe?new(frame.Sequence,received,presentStarted,presentReturned,diagnosticDone,uiDone,Stopwatch.GetTimestamp(),Stopwatch.Frequency,presenter.LastFrameTiming):null});
            }
            // Exact source Release still follows the draw/copy Fence. Close also observes all
            // queued maintenance1 Present retirement Fences, independently of that Release.
            var finalPresent=presenter.DrainPresents();
            presenter.Dispose(); var resources = presenter.Resources(); presenter = null; window.Dispose(); window = null;
            Write(writer, new("closed", Resources: resources, Present: finalPresent)); return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        }
        catch (Exception error) { try { Write(writer, new("failed", Failure: error.ToString())); } catch (IOException) { } return 1; }
        finally
        {
            if (presenter is not null)
            {
                presenter.Dispose();
                File.WriteAllText(Path.Combine(output, "failure-resources.json"), JsonSerializer.Serialize(presenter.Resources(), ShowcaseJson.Default.SharedGpuResources));
            }
            window?.Dispose();
        }
    }

}

internal sealed class ShowcasePausePolicy(bool continueUnfocused)
{
    internal bool Paused { get; private set; }
    internal long FocusLossCount { get; private set; }
    internal void LoseFocus(bool keyboardMode)
    {
        FocusLossCount++;
        if (!keyboardMode && !continueUnfocused) Paused = true;
    }
    internal void SetPaused(bool value) => Paused = value;
    internal static bool AdvanceClock(bool windowPaused, bool previewPaused) => !windowPaused && !previewPaused;
}

internal sealed record ShowcaseMessage(string Kind, SharedGpuConnection? Connection = null, SharedGpuFrame? Frame = null,
    SharedGpuRelease? Release = null, SharedGpuResources? Resources = null, SharedGpuPresentObservation? Present = null,
    string? CapturePath = null, bool Capture = false, bool Paused = false, bool Close = false, string? Failure = null,
    ShowcaseWindowInfo? Window = null)
{
    public long FocusLossCount { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ShowcaseConsumerFrameTiming? FrameTiming { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool FreeCamera { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseCameraInput? CameraInput { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ComponentInspectorText { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShowComponentInspector { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionState? SessionState { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShowSessionWindow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionCommand? SessionCommand { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionUiTestAction? SessionUiTestAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionUiTestObservation? SessionUiTest { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ShowcaseInput? Input { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Title { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ShowcaseWork? Work { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? TestFault { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? RequestedPresentMode { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? RequestedFrameCap { get; init; }
}
internal sealed record ShowcaseWork(Guid Id, string Kind, int LeaseMilliseconds = 10000);
internal sealed record ShowcaseKeyEvent(string Kind, int Key = 0, bool Active = true, int X=32768, int Y=32768);
internal sealed record ShowcaseInput(int[] Held, ShowcaseKeyEvent[] Events, bool Active)
{ public int PointerX {get;init;}=32768;public int PointerY {get;init;}=32768;public bool PointerInside {get;init;} }
// The lease is renewed by transport heartbeats, bounded by an absolute five-minute operation budget.
internal sealed class ShowcasePeerLease(int producerId) : IDisposable
{
    private readonly Process producer = Process.GetProcessById(producerId);
    private long deadline = Stopwatch.GetTimestamp() + 30 * Stopwatch.Frequency, operationLimit;
    private Guid operation;
    internal bool Expired() => producer.HasExited || Stopwatch.GetTimestamp() >= deadline;
    internal void OrdinaryMessage() { if (operation == Guid.Empty) deadline = Stopwatch.GetTimestamp() + 30 * Stopwatch.Frequency; }
    internal void Update(ShowcaseMessage message)
    {
        var work = message.Work ?? throw new IOException("SHOWCASE_WORK_REQUIRED"); long now = Stopwatch.GetTimestamp();
        if (work.Id == Guid.Empty || work.Kind is not ("preparing" or "capture" or "drawing" or "closing") || work.LeaseMilliseconds is < 1000 or > 15000)
            throw new IOException("SHOWCASE_WORK_CONTRACT");
        if (message.Kind == "work-begin")
        {
            if (operation != Guid.Empty) throw new IOException("SHOWCASE_WORK_ACTIVE");
            operation = work.Id; operationLimit = now + 300 * Stopwatch.Frequency;
        }
        else if (operation != work.Id) throw new IOException("SHOWCASE_WORK_ID");
        if (message.Kind == "work-end") { operation = Guid.Empty; OrdinaryMessage(); return; }
        if (now >= operationLimit) throw new IOException("SHOWCASE_WORK_EXPIRED");
        deadline = Math.Min(operationLimit, now + work.LeaseMilliseconds * Stopwatch.Frequency / 1000);
    }
    public void Dispose() => producer.Dispose();
}
internal sealed record ShowcaseConsumerFrameTiming(long Sequence,long ReceivedTicks,long PresentStartedTicks,long PresentReturnedTicks,
    long DiagnosticCompletedTicks,long UiCompletedTicks,long ReplyReadyTicks,long Frequency,SharedGpuFrameTiming? Native);
internal sealed record ShowcaseWindowInfo(string ParentHandle, string ImageHandle, bool ParentVisible, bool ImageVisible,
    int Left, int Top, int Right, int Bottom, string Station, string Desktop)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseComponentInspectorInfo? ComponentInspector { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionWindowInfo? SessionWindow { get; init; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ShowcaseMessage))]

internal sealed partial class ShowcaseJson : JsonSerializerContext;

internal sealed partial class ShowcaseWindow : IDisposable
{
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll")] private static extern nint GetProcessWindowStation();
    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW")]
    private static extern int GetUserObjectInformation(nint handle, int index, nint buffer, uint length, out uint required);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint Procedure(nint hwnd, uint message, nuint wp, nint lp);
    private static readonly Dictionary<nint, ShowcaseWindow> Windows = [];
    private readonly Procedure procedure = Route;
    private readonly string className = "Aureole-" + Guid.NewGuid().ToString("N");
    private readonly nint instance = NativeDemo.Module(null);
    private nint parent;
    private bool registered, capture;
    private readonly HashSet<int> held = [];
    private readonly List<ShowcaseKeyEvent> events = [];
    private bool active = true, primaryHeld, pointerInside;
    private int pointerX=32768,pointerY=32768;
    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window,out NativeDemo.Rect rect);
    internal bool KeyboardMode { get; set; }
    internal nint Image { get; private set; }
    private readonly ShowcasePausePolicy pausePolicy = new(Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_CONTINUE_UNFOCUSED") == "1");
    internal bool Paused { get => pausePolicy.Paused; private set => pausePolicy.SetPaused(value); }
    internal long FocusLossCount => pausePolicy.FocusLossCount;
    internal bool CloseRequested { get; private set; }
    internal ShowcaseWindow()
    {
        try
        {
            NativeDemo.Dpi(-4); nint name = Marshal.StringToHGlobalUni(className);
            try
            {
                var wc = new NativeDemo.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = instance, ClassName = name };
                if (NativeDemo.Register(ref wc) == 0) throw new InvalidOperationException("SHOWCASE_REGISTER_WINDOW"); registered = true;
            }
            finally { Marshal.FreeHGlobal(name); }
            parent = NativeDemo.Create(0, className, "LLM Game Engine | Vulkan 1080p | Space: pause | C: capture | Esc: close",
                0x10ca0000, 120, 80, 1456, 849, 0, 0, instance, 0);
            if (parent == 0) throw new InvalidOperationException("SHOWCASE_CREATE_WINDOW"); Windows.Add(parent, this);
            Image = NativeDemo.Create(0, className, "Aureole GPU View", 0x50000000, 0, 0, 1440, 810, parent, 0, instance, 0);
            if (Image == 0) throw new InvalidOperationException("SHOWCASE_CREATE_VIEW"); Windows.Add(Image, this);
            NativeDemo.Show(parent, 5);
            // The first ShowWindow call may obey the hidden launcher's STARTUPINFO.
            // The explicit second call shows this interactive window independently of it.
            NativeDemo.Show(parent, 5); NativeDemo.Show(Image, 5); NativeDemo.Update(parent); NativeDemo.Foreground(parent); Pump();
        }
        catch { Dispose(); throw; }
    }
    internal void Title(string text) => NativeDemo.Text(parent, text);
    internal ShowcaseWindowInfo Inspect()
    {
        NativeDemo.WindowRect(parent, out var rect);
        return new(parent.ToString("X"), Image.ToString("X"), NativeDemo.Visible(parent) != 0, NativeDemo.Visible(Image) != 0,
            rect.Left, rect.Top, rect.Right, rect.Bottom, ObjectName(GetProcessWindowStation()), ObjectName(GetThreadDesktop(GetCurrentThreadId())))
            { ComponentInspector = InspectComponentWindow(), SessionWindow = InspectSessionWindow() };
    }
    private static string ObjectName(nint handle)
    {
        nint buffer = Marshal.AllocHGlobal(1024);
        try { return GetUserObjectInformation(handle, 2, buffer, 1024, out _) != 0 ? Marshal.PtrToStringUni(buffer) ?? "" : "unknown"; }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    internal bool TakeCaptureRequest() { bool value = capture; capture = false; return value; }
    internal ShowcaseInput TakeInput()
    { var input = new ShowcaseInput(held.Order().ToArray(), events.ToArray(), active){PointerX=pointerX,PointerY=pointerY,PointerInside=pointerInside}; events.Clear(); return input; }
    internal static void Pump()
    { while (NativeDemo.Peek(out var message, 0, 0, 0, 1) != 0) { if (HideSessionOnEscape(message)) continue; NativeDemo.Translate(ref message); NativeDemo.Dispatch(ref message); } }
    private static nint Route(nint hwnd, uint message, nuint wp, nint lp)
    {
        if (Windows.TryGetValue(hwnd, out var window))
        {
            if (message == 0x1c && window.active != (wp != 0))
            {
                window.active = wp != 0;
                if (!window.active) { window.held.Clear();window.primaryHeld=false;window.pointerInside=false; window.pausePolicy.LoseFocus(window.KeyboardMode); }
                if (window.KeyboardMode) window.events.Add(new("focus", Active: window.active));
            }
            if(window.KeyboardMode&&hwnd==window.Image&&message is 0x200 or 0x201 or 0x202)
            {
                int x=(short)((long)lp&65535),y=(short)(((long)lp>>16)&65535);
                if(GetClientRect(hwnd,out var rect)&&rect.Right>0&&rect.Bottom>0)
                {
                    window.pointerInside=x>=0&&y>=0&&x<rect.Right&&y<rect.Bottom;
                    window.pointerX=(int)Math.Clamp((long)x*65535/rect.Right,0,65535);window.pointerY=(int)Math.Clamp((long)y*65535/rect.Bottom,0,65535);
                    if(message==0x201&&!window.primaryHeld&&window.active&&window.pointerInside)
                    { if(window.events.Count>=1024)throw new InvalidDataException("INPUT_EVENT_BUDGET");window.events.Add(new("primary",X:window.pointerX,Y:window.pointerY)); }
                }
                if(message==0x201){window.primaryHeld=true;SetCapture(hwnd);}if(message==0x202){window.primaryHeld=false;ReleaseCapture();}return 0;
            }
            if(message==0x215)window.primaryHeld=false;
            if (window.KeyboardMode && message == 0x101) { window.held.Remove((int)wp); return 0; }
            if (window.KeyboardMode && message == 0x100)
            {
                if (!window.active) return 0;
                if (window.held.Add((int)wp) && ((long)lp & (1L << 30)) == 0) window.events.Add(new("press", (int)wp));
                if (wp == 0x1b) window.CloseRequested = true;
                return 0;
            }
            if (window.RouteComponentInspector(hwnd, message, wp, lp)) return 0;
            if (window.RouteSessionWindow(hwnd, message, wp, lp)) return 0;
            if (!window.KeyboardMode && window.RouteCamera(message, wp, lp)) return message == 0x20 ? 1 : 0;
            if (message == 0x10) { window.CloseRequested = true; return 0; }
            if (message == 0x100)
            {
                if (wp == 0x1b) window.CloseRequested = true;
                if (wp == 0x20 && ((long)lp & (1L << 30)) == 0)
                {
                    if (!window.QueueSessionInput(window.EffectivePreviewPaused ? 3102 : 3101)) window.Paused = !window.Paused;
                }
                if (wp == 0x43) window.capture = true;
                if (wp == 0x49 && ((long)lp & (1L << 30)) == 0) window.ToggleComponentInspector();
                if (wp == 0x4b && ((long)lp & (1L << 30)) == 0) window.ToggleSessionWindow();
                return 0;
            }
            if (message == 0x14) return 1;
        }
        return NativeDemo.Default(hwnd, message, wp, lp);
    }
    public void Dispose()
    {
        ResetCameraInput();
        CloseComponentInspector();
        CloseSessionWindow();
        if (Image != 0) { Windows.Remove(Image); NativeDemo.Destroy(Image); Image = 0; }
        if (parent != 0) { Windows.Remove(parent); NativeDemo.Destroy(parent); parent = 0; }
        if (registered) { NativeDemo.Unregister(className, instance); registered = false; }
        GC.KeepAlive(procedure);
    }
}
