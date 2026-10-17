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
    private static void Write(StreamWriter writer, ShowcaseMessage message)
    { writer.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); writer.Flush(); }
    private static ShowcaseMessage Read(StreamReader reader, bool pump = false)
    {
        var read = reader.ReadLineAsync(); var clock = Stopwatch.StartNew();
        while (!read.IsCompleted)
        { if (clock.Elapsed.TotalSeconds > 30) throw new TimeoutException("SHOWCASE_PEER_TIMEOUT"); if (pump) ShowcaseWindow.Pump(); Thread.Sleep(1); }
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
            window = new(); Write(writer, new("handles-adopted")); presenter = new(window.Image, connection); Write(writer, new("ready", Window: window.Inspect()));
            bool keyboard = initial.Title is not null;
            window.KeyboardMode = keyboard;
            for (;;)
            {
                var message = Read(reader, true); if (message.Kind == "close") break;
                if (message.Kind == "reconnect")
                {
                    var candidate = message.Connection ?? throw new IOException("SHOWCASE_RECONNECT");
                    if (candidate.ConsumerProcessId != Environment.ProcessId || candidate.ProducerProcessId != connection.ProducerProcessId)
                        throw new IOException("SHOWCASE_RECONNECT_PID");
                    Write(writer, new("handles-adopted"));
                    try { presenter.ReplaceConnection(candidate); Write(writer, new("ready", Window: window.Inspect())); }
                    catch (Exception error) { Write(writer, new("rejected", Failure: error.ToString())); }
                    continue;
                }
                if (message.Kind == "poll")
                {
                    ShowcaseWindow.Pump(); Write(writer, new("state", Paused: window.Paused, Close: window.CloseRequested,
                        Capture: window.TakeCaptureRequest()) { Input = keyboard ? window.TakeInput() : null }); continue;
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
                window.Title(message.Title ?? ("LLM Game Engine | Vulkan 1920 x 1080 | " + (window.Paused ? "Paused" : "Playing") + " | Space: pause | C: capture | Esc: close"));
                long uiDone=observe?Stopwatch.GetTimestamp():0;
                Write(writer, new("presented", Release: release, Present: observation, CapturePath: path,
                    Paused: window.Paused, Close: window.CloseRequested, Capture: window.TakeCaptureRequest()){
                    Input = keyboard ? window.TakeInput() : null,
                    FrameTiming=observe?new(frame.Sequence,received,presentStarted,presentReturned,diagnosticDone,uiDone,Stopwatch.GetTimestamp(),Stopwatch.Frequency,presenter.LastFrameTiming):null});
            }
            // Exact source Release still follows the draw/copy Fence. Close also observes all
            // queued maintenance1 Present retirement Fences, independently of that Release.
            var finalPresent=presenter.DrainPresents();
            presenter.Dispose(); var resources = presenter.Resources(); presenter = null; window.Dispose(); window = null;
            Write(writer, new("closed", Resources: resources, Present: finalPresent)); return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        }
        catch (Exception error) { try { Write(writer, new("failed", Failure: error.ToString())); } catch (IOException) { } return 1; }
        finally { presenter?.Dispose(); window?.Dispose(); }
    }

}

internal sealed record ShowcaseMessage(string Kind, SharedGpuConnection? Connection = null, SharedGpuFrame? Frame = null,
    SharedGpuRelease? Release = null, SharedGpuResources? Resources = null, SharedGpuPresentObservation? Present = null,
    string? CapturePath = null, bool Capture = false, bool Paused = false, bool Close = false, string? Failure = null,
    ShowcaseWindowInfo? Window = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ShowcaseConsumerFrameTiming? FrameTiming { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ShowcaseInput? Input { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Title { get; init; }
}
internal sealed record ShowcaseInput(int[] Held, int[] Pressed);
internal sealed record ShowcaseConsumerFrameTiming(long Sequence,long ReceivedTicks,long PresentStartedTicks,long PresentReturnedTicks,
    long DiagnosticCompletedTicks,long UiCompletedTicks,long ReplyReadyTicks,long Frequency,SharedGpuFrameTiming? Native);
internal sealed record ShowcaseWindowInfo(string ParentHandle, string ImageHandle, bool ParentVisible, bool ImageVisible,
    int Left, int Top, int Right, int Bottom, string Station, string Desktop);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ShowcaseMessage))]

internal sealed partial class ShowcaseJson : JsonSerializerContext;

internal sealed class ShowcaseWindow : IDisposable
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
    private readonly HashSet<int> held = [], pressed = [];
    internal bool KeyboardMode { get; set; }
    internal nint Image { get; private set; }
    internal bool Paused { get; private set; }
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
            rect.Left, rect.Top, rect.Right, rect.Bottom, ObjectName(GetProcessWindowStation()), ObjectName(GetThreadDesktop(GetCurrentThreadId())));
    }
    private static string ObjectName(nint handle)
    {
        nint buffer = Marshal.AllocHGlobal(1024);
        try { return GetUserObjectInformation(handle, 2, buffer, 1024, out _) != 0 ? Marshal.PtrToStringUni(buffer) ?? "" : "unknown"; }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    internal bool TakeCaptureRequest() { bool value = capture; capture = false; return value; }
    internal ShowcaseInput TakeInput()
    { var input = new ShowcaseInput(held.Order().ToArray(), pressed.Order().ToArray()); pressed.Clear(); return input; }
    internal static void Pump()
    { while (NativeDemo.Peek(out var message, 0, 0, 0, 1) != 0) { NativeDemo.Translate(ref message); NativeDemo.Dispatch(ref message); } }
    private static nint Route(nint hwnd, uint message, nuint wp, nint lp)
    {
        if (Windows.TryGetValue(hwnd, out var window))
        {
            if (message == 0x10) { window.CloseRequested = true; return 0; }
            if (message == 0x1c && wp == 0)
            { window.held.Clear(); if (window.KeyboardMode) window.pressed.Add(-1); else window.Paused = true; }
            if (message == 0x101) { window.held.Remove((int)wp); return 0; }
            if (message == 0x100)
            {
                if (window.held.Add((int)wp)) window.pressed.Add((int)wp);
                if (wp == 0x1b) window.CloseRequested = true;
                if (!window.KeyboardMode && wp == 0x20 && ((long)lp & (1L << 30)) == 0) window.Paused = !window.Paused;
                if (!window.KeyboardMode && wp == 0x43) window.capture = true;
                return 0;
            }
            if (message == 0x14) return 1;
        }
        return NativeDemo.Default(hwnd, message, wp, lp);
    }
    public void Dispose()
    {
        if (Image != 0) { Windows.Remove(Image); NativeDemo.Destroy(Image); Image = 0; }
        if (parent != 0) { Windows.Remove(parent); NativeDemo.Destroy(parent); parent = 0; }
        if (registered) { NativeDemo.Unregister(className, instance); registered = false; }
        GC.KeepAlive(procedure);
    }
}
