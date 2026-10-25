using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Public authoring example with an actual 1080p Vulkan producer and external-image Win32 presenter.</summary>
internal static class GraphicsShowcase
{
    internal static int Run(string[] args)
    {
        var options = new Dictionary<string, string>(); bool consumer = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--consumer") { consumer = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders" or "--frames" or "--cook-cache" or "--pipeline-cache" or "--fixed-time" or "--free-camera") ||
                !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output")) return 2;
        if (options.TryGetValue("--free-camera", out var cameraOption) && cameraOption is not ("true" or "false")) return 2;
        if (consumer) return Consume(options["--output"]);
        if (!options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        int frames = options.TryGetValue("--frames", out var value) ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (frames < 0 || frames > 4096) return 2;
        if (options.TryGetValue("--fixed-time", out var time) && (!float.TryParse(time, System.Globalization.CultureInfo.InvariantCulture, out var fixedTime) || !float.IsFinite(fixedTime) || fixedTime < 0)) return 2;
        return Produce(options, frames);
    }
    private static void Write(StreamWriter writer, ShowcaseMessage message)
    { writer.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); writer.Flush(); }
    private static ShowcaseMessage Read(StreamReader reader, bool pump = false)
    {
        var read = reader.ReadLineAsync(); var clock = Stopwatch.StartNew();
        while (!read.IsCompleted)
        { if (clock.Elapsed.TotalSeconds > 30) throw new TimeoutException("SHOWCASE_PEER_TIMEOUT"); if (pump) ShowcaseWindow.Pump(); Thread.Sleep(1); }
        var message = JsonSerializer.Deserialize(read.GetAwaiter().GetResult() ?? throw new IOException("SHOWCASE_PEER_EOF"),
            ShowcaseJson.Default.ShowcaseMessage) ?? throw new IOException("SHOWCASE_PEER_MESSAGE");
        if (message.Kind == "failed") throw new IOException(message.Failure); return message;
    }
    private static int Produce(Dictionary<string, string> options, int limit)
    {
        string output = Path.GetFullPath(options["--output"]);
        if (File.Exists(output) || Directory.Exists(output)) return 2;
        Directory.CreateDirectory(output); Directory.CreateDirectory(Path.Combine(output, "consumer"));
        var report = new ShowcaseReport { Status = "preparing", ProducerPid = Environment.ProcessId,
            Output = output, Features = ["authored Deferred PBR", "3 x 1024 PCF cascades", "7 lights", "static sky GGX IBL",
                "AO16 / SSR16+4 / spatial filters", "height volume fog16 (single scattering, shadowless)", "HDR sky / Bloom / Tone / FXAA"],
            Width = 1920, Height = 1080, Temporal = false };
        ForwardRenderer? renderer = null; Process? child = null; Task<string>? childError = null;
        var startup = Stopwatch.StartNew(); var stage = Stopwatch.StartNew();
        try
        {
            string entryProduct = RuntimeFeature.IsDynamicCodeSupported
                ? Path.Combine(AppContext.BaseDirectory, typeof(GraphicsShowcase).Assembly.GetName().Name + ".dll") : Environment.ProcessPath!;
            var scene = new GraphicsShowcaseScene(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(
                entryProduct))));
            report.Objects = scene.Objects; var first = scene.Frame(0).ToForwardFrameInput();
            report.Meshes = first.Scene.Meshes.Length; report.Materials = first.Scene.Materials.Length;
            report.VisibleTriangleInput = first.Scene.Instances.Sum(i => (long)first.Scene.Meshes[i.MeshIndex].Indices.Length / 3);
            RecordStage(output, report, "scene", stage); stage.Restart();
            string? cookCache = options.TryGetValue("--cook-cache", out var cache) && cache == "off" ? null
                : Path.GetFullPath(options.GetValueOrDefault("--cook-cache", Path.Combine(options["--engine-root"], ".cache/shader-authoring-v1")));
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"), cookCache);
            var material = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package;
            RecordStage(output, report, "base-material", stage); stage.Restart();
            string shaders = Path.GetFullPath(options["--shaders"]);
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json")) { MaterialPackage = material };
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            RenderDeviceCapabilities capabilities;
            using (var discovery = new ForwardRenderer(paths, new(16, 16, 16, 16), effects))
            { capabilities = discovery.Capabilities; discovery.Dispose(); report.DiscoveryTeardown = discovery.Resources(); }
            RecordStage(output, report, "device-discovery", stage); stage.Restart();
            var job = new RenderAuthoringJob(cooker);
            var authored = job.Build(c => GraphicsShowcasePipeline.Compose(c, scene.Camera, scene.Lighting, scene.Environment,
                milliseconds => report.StartupMilliseconds["environment-bake"] = milliseconds),
                RenderTargetProfile.WindowsDeferred, capabilities, defaultSurface: material.Fragment);
            if (!authored.Succeeded) throw new InvalidOperationException(string.Join("\n", authored.Diagnostics.Select(d => d.Code + ": " + d.Message)));
            var plan = authored.RequirePlan(); report.PassIds = plan.Inspect().Select(p => p.Id).ToArray();
            report.CookCount = cooker.CookCount; report.CacheHits = cooker.CacheHits;
            report.PersistentCacheHits = cooker.PersistentCacheHits; report.PersistentCacheRejected = cooker.PersistentCacheRejected;
            report.CompilerStarts = cooker.CompilerStarts; report.CompilerVerifications = cooker.CompilerVerifications;
            report.PersistentCacheDiagnostic = cooker.PersistentCacheLastDiagnostic;
            report.StartupMilliseconds["compiler-processes"] = cooker.CompilerMilliseconds;
            report.StartupMilliseconds["compiler-verification"] = cooker.CompilerVerificationMilliseconds;
            report.StartupMilliseconds["cache-read"] = cooker.PersistentCacheReadMilliseconds;
            report.StartupMilliseconds["cache-write"] = cooker.PersistentCacheWriteMilliseconds;
            cooker.Dispose();
            RecordStage(output, report, "authoring-job", stage); stage.Restart();
            var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080, true, .65f, .32f, .90f, 1.08f, 1.12f, true);
            string? driverCache = options.GetValueOrDefault("--pipeline-cache") == "off" ? null
                : Path.GetFullPath(options.GetValueOrDefault("--pipeline-cache", Path.Combine(options["--engine-root"], ".cache/vulkan-pipeline-v1")));
            renderer = new(paths with { MaterialPrograms = authored.MaterialPrograms }, settings, effects with { ColorPipeline = plan }, gpuPresentation: true, profileInitialization: true, pipelineCacheDirectory: driverCache);
            report.Device = renderer.DeviceInfo.Name;
            report.InitializationTimings = renderer.InitializationTimings();
            report.DriverPipelineCache = renderer.DriverPipelineCacheObservation();
            RecordStage(output, report, "renderer", stage); stage.Restart();
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(entryProduct);
            foreach (var arg in new[] { "graphics-showcase", "--consumer", "--output", Path.Combine(output, "consumer") }) start.ArgumentList.Add(arg);
            child = Process.Start(start) ?? throw new IOException("SHOWCASE_START_PRESENTER"); childError = child.StandardError.ReadToEndAsync(); report.ConsumerPid = child.Id;
            var connection = renderer.ConfigureGpuSharing(child.Id);
            Write(child.StandardInput, new("connect", Connection: connection) { FreeCamera = options.GetValueOrDefault("--free-camera") == "true" });
            if (Read(child.StandardOutput).Kind != "handles-adopted") throw new IOException("SHOWCASE_HANDLE_ADOPTION");
            renderer.ConnectionImported(connection.Id);
            var ready = Read(child.StandardOutput);
            if (ready.Kind != "ready") throw new IOException("SHOWCASE_PRESENTER_READY");
            report.Window = ready.Window;
            var freeCamera = new ShowcaseFreeCamera();
            var cameraInput = ready.CameraInput;
            RecordStage(output, report, "presenter", stage);
            float? fixedAnimation = options.TryGetValue("--fixed-time", out var fixedValue) ? float.Parse(fixedValue, System.Globalization.CultureInfo.InvariantCulture) : null;
            var clock = Stopwatch.StartNew(); double last = 0; float animation = 0; bool paused = false, capture = true;
            for (long sequence = 1; ; sequence++)
            {
                if (File.Exists(Path.Combine(output, "close.request"))) break;
                double now = clock.Elapsed.TotalSeconds; float cameraDelta = (float)Math.Min(.1, now - last);
                if (!paused) animation += cameraDelta; last = now;
                if (paused && sequence > 1 && !capture)
                {
                    Write(child.StandardInput, new("poll")); var control = Read(child.StandardOutput);
                    if (control.Kind != "state") throw new IOException("SHOWCASE_CONTROL");
                    paused = control.Paused; capture = control.Capture;
                    cameraInput = control.CameraInput;
                    if (control.Close) break;
                    if (paused && !capture && cameraInput is not { Enabled: true }) { Thread.Sleep(30); sequence--; continue; }
                }
                var snapshot = scene.Frame(fixedAnimation ?? animation);
                bool wasFree = freeCamera.Enabled;
                var camera = freeCamera.Apply(snapshot.Camera, cameraInput, cameraDelta);
                if (freeCamera.Enabled) snapshot = snapshot.WithCamera(camera, preserveDirectionalShadowSelection: true);
                if (wasFree != freeCamera.Enabled) snapshot = snapshot.WithTemporalReset("showcase-camera-mode");
                report.FreeCameraEnabled = freeCamera.Enabled;
                var input = snapshot.ToForwardFrameInput();
                var frame = renderer.DrawSharedGpuFrame(input, sequence);
                var mapped = renderer.LastReadbackObservation();
                if (mapped is null || mapped.HostMappedBytes != 0 || mapped.Copies.Length != 0) throw new InvalidOperationException("SHOWCASE_NORMAL_IMAGE_READBACK");
                bool diagnostic = sequence == 8 || capture && sequence > 8 || limit > 0 && sequence == limit;
                Write(child.StandardInput, new("frame", Frame: frame, Capture: diagnostic));
                var presented = Read(child.StandardOutput);
                if (presented.Kind != "presented" || presented.Release is null) throw new IOException("SHOWCASE_PRESENT");
                renderer.AcknowledgeSharedGpuRelease(presented.Release); paused = presented.Paused; capture = presented.Capture;
                cameraInput = presented.CameraInput;
                report.Frames = sequence; report.Present = presented.Present; report.Resources = renderer.Resources();
                if (sequence == 1) { report.StartupMilliseconds["first-present"] = startup.Elapsed.TotalMilliseconds; SaveReport(output, report); }
                if (diagnostic)
                { report.CapturePath = presented.CapturePath; report.Status = "running"; SaveReport(output, report); }
                if (presented.Close || limit > 0 && sequence >= limit) break;
            }
            Write(child.StandardInput, new("close")); var closed = Read(child.StandardOutput);
            if (closed.Kind != "closed") throw new IOException("SHOWCASE_CLOSE"); report.ConsumerTeardown = closed.Resources;
            if (!child.WaitForExit(10000) || child.ExitCode != 0) throw new IOException("SHOWCASE_PRESENTER_EXIT");
            report.Status = "closed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        finally
        {
            if (child is not null)
            {
                try { if (!child.HasExited) { Write(child.StandardInput, new("close")); if (!child.WaitForExit(5000)) child.Kill(true); } }
                catch (Exception error) { report.CleanupFailure = error.Message; }
                if (childError is not null && child.HasExited) File.WriteAllText(Path.Combine(output, "consumer.stderr.log"), childError.GetAwaiter().GetResult());
                child.Dispose();
            }
            if (renderer is not null)
            {
                try { renderer.Dispose(); report.ProducerTeardown = renderer.Resources(); report.SharingTeardown = renderer.SharedGpuProducerObservation(); }
                catch (Exception error) { report.CleanupFailure = error.Message; }
            }
            SaveReport(output, report);
        }
        return report.Status == "closed" && report.CleanupFailure is null && report.ProducerTeardown is { Live: 0, AllocationBytes: 0 } &&
            report.ConsumerTeardown is { Live: 0, AllocationBytes: 0 } ? 0 : 1;
    }
    private static void SaveReport(string output, ShowcaseReport report)
        => File.WriteAllText(Path.Combine(output, "scene.json"), JsonSerializer.Serialize(report, ShowcaseJson.Default.ShowcaseReport) + "\n");
    private static void RecordStage(string output, ShowcaseReport report, string name, Stopwatch clock)
    {
        report.StartupMilliseconds[name] = clock.Elapsed.TotalMilliseconds;
        Console.Error.WriteLine($"[startup] {name}: {clock.Elapsed.TotalMilliseconds:F1} ms");
        SaveReport(output, report);
    }
    private static int Consume(string output)
    {
        bool observe=Environment.GetEnvironmentVariable("ENGINE_RENDER_FRAME_TIMINGS")=="1";
        string? requestedContexts=Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_GPU_PRESENT_CONTEXTS");
        int presentContexts=string.IsNullOrWhiteSpace(requestedContexts)||requestedContexts=="1"?1:
            requestedContexts=="2"?2:throw new RenderContractException("SHOWCASE_PRESENT_CONTEXTS");
        SharedGpuPresenter? presenter = null; ShowcaseWindow? window = null;
        var reader = new StreamReader(Console.OpenStandardInput()); var writer = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        try
        {
            var connect = Read(reader);
            var connection = connect.Connection ?? throw new IOException("SHOWCASE_CONNECT");
            if (connection.ConsumerProcessId != Environment.ProcessId) throw new IOException("SHOWCASE_CONSUMER_PID");
            window = new(); window.ConfigureCamera(connect.FreeCamera);
            Write(writer, new("handles-adopted")); presenter = new(window.Image, connection);
            Write(writer, new("ready", Window: window.Inspect()) { CameraInput = window.TakeCameraInput() });
            for (;;)
            {
                var message = Read(reader, true); if (message.Kind == "close") break;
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
                    try { presenter.ReplaceConnection(candidate); Write(writer, new("ready", Window: window.Inspect())); }
                    catch (Exception error) { Write(writer, new("rejected", Failure: error.ToString())); }
                    continue;
                }
                if (message.Kind == "poll")
                {
                    ShowcaseWindow.Pump(); Write(writer, new("state", Paused: window.Paused, Close: window.CloseRequested,
                        Capture: window.TakeCaptureRequest()) { CameraInput = window.TakeCameraInput() }); continue;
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
                window.Title("LLM Game Engine | Vulkan 1920 x 1080 | " + (window.EffectivePreviewPaused ? "Paused" : "Playing") + " | " + window.CameraHelp + " | K: Comparison | I: Shader components | Space: pause | C: capture | Esc: release/close");
                long uiDone=observe?Stopwatch.GetTimestamp():0;
                Write(writer, new("presented", Release: release, Present: observation, CapturePath: path,
                    Paused: window.Paused, Close: window.CloseRequested, Capture: window.TakeCaptureRequest(),
                    Window: window.TakeAuthoringWindowObservation()){
                    CameraInput = window.TakeCameraInput(),
                    SessionCommand = window.TakeSessionCommand(), SessionUiTest = sessionTest,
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

internal sealed class ShowcaseReport
{
    public bool FreeCameraEnabled { get; set; }
    public string Status { get; set; } = "failed";
    public string Output { get; set; } = "";
    public string Device { get; set; } = "";
    public string[] Features { get; set; } = [];
    public string[] PassIds { get; set; } = [];
    public int ProducerPid { get; set; }
    public int ConsumerPid { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Temporal { get; set; }
    public ShowcaseWindowInfo? Window { get; set; }
    public int Objects { get; set; }
    public int Meshes { get; set; }
    public int Materials { get; set; }
    public long VisibleTriangleInput { get; set; }
    public long Frames { get; set; }
    public int CookCount { get; set; }
    public int CacheHits { get; set; }
    public int PersistentCacheHits { get; set; }
    public int PersistentCacheRejected { get; set; }
    public int CompilerStarts { get; set; }
    public int CompilerVerifications { get; set; }
    public string? PersistentCacheDiagnostic { get; set; }
    public Dictionary<string, double> StartupMilliseconds { get; set; } = new(StringComparer.Ordinal);
    public RendererInitializationTiming[] InitializationTimings { get; set; } = [];
    public DriverPipelineCacheObservation? DriverPipelineCache { get; set; }
    public string? CapturePath { get; set; }
    public ForwardNativeResources? Resources { get; set; }
    public SharedGpuPresentObservation? Present { get; set; }
    public ForwardNativeResources? DiscoveryTeardown { get; set; }
    public ForwardNativeResources? ProducerTeardown { get; set; }
    public SharedGpuResources? ConsumerTeardown { get; set; }
    public SharedGpuProducerObservation? SharingTeardown { get; set; }
    public string? Failure { get; set; }
    public string? CleanupFailure { get; set; }
}
internal sealed record ShowcaseMessage(string Kind, SharedGpuConnection? Connection = null, SharedGpuFrame? Frame = null,
    SharedGpuRelease? Release = null, SharedGpuResources? Resources = null, SharedGpuPresentObservation? Present = null,
    string? CapturePath = null, bool Capture = false, bool Paused = false, bool Close = false, string? Failure = null,
    ShowcaseWindowInfo? Window = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool FreeCamera { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseCameraInput? CameraInput { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseConsumerFrameTiming? FrameTiming { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ComponentInspectorText { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShowComponentInspector { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionState? SessionState { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShowSessionWindow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionCommand? SessionCommand { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionUiTestAction? SessionUiTestAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShowcaseSessionUiTestObservation? SessionUiTest { get; init; }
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
[JsonSerializable(typeof(ShowcaseReport))]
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
    internal static void Pump()
    { while (NativeDemo.Peek(out var message, 0, 0, 0, 1) != 0) { if (HideSessionOnEscape(message)) continue; NativeDemo.Translate(ref message); NativeDemo.Dispatch(ref message); } }
    private static nint Route(nint hwnd, uint message, nuint wp, nint lp)
    {
        if (Windows.TryGetValue(hwnd, out var window))
        {
            if (window.RouteComponentInspector(hwnd, message, wp, lp)) return 0;
            if (window.RouteSessionWindow(hwnd, message, wp, lp)) return 0;
            if (window.RouteCamera(message, wp, lp)) return message == 0x20 ? 1 : 0;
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
