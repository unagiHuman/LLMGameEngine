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
        => File.WriteAllText(Path.Combine(output, "scene.json"), JsonSerializer.Serialize(report, ShowcaseReportJson.Default.ShowcaseReport) + "\n");
    private static void RecordStage(string output, ShowcaseReport report, string name, Stopwatch clock)
    {
        report.StartupMilliseconds[name] = clock.Elapsed.TotalMilliseconds;
        Console.Error.WriteLine($"[startup] {name}: {clock.Elapsed.TotalMilliseconds:F1} ms");
        SaveReport(output, report);
    }
    private static int Consume(string output) => GraphicsShowcaseConsumer.Run(output);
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

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ShowcaseReport))]
internal sealed partial class ShowcaseReportJson : JsonSerializerContext;
