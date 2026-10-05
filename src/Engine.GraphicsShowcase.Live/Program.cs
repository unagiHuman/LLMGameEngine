using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class LiveShowcaseProgram
{
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "graphics-showcase") args = args[1..];
        if (args.Length == 3 && args[0] == "compiler-check" && args[1] == "--output") return LiveCompilerChecks.Run(args[2]);
        if (args.Contains("--consumer")) return GraphicsShowcase.Run(args);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--watch") continue;
            if (i + 1 >= args.Length || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        int status = Run(options, out var report, out var retired);
        if (status == 2) return status;
        CollectRetired(retired); report.RetiredContexts = retired.Count; report.LiveRetiredContexts = retired.Count(w => w.IsAlive);
        Save(Path.GetFullPath(options["--output"]), report);
        return report.LiveRetiredContexts == 0 ? status : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(Dictionary<string, string> options, out LiveShowcaseReport report, out List<WeakReference> retired)
    {
        string output = Path.GetFullPath(options["--output"]), root = Path.GetFullPath(options["--engine-root"]);
        report = new LiveShowcaseReport { ProducerPid = Environment.ProcessId }; retired = [];
        if (File.Exists(output) || Directory.Exists(output)) return 2;
        Directory.CreateDirectory(output); Directory.CreateDirectory(Path.Combine(output, "consumer"));
        Process? child = null; Task<string>? childError = null; ForwardRenderer? active = null; RenderLiveCandidate? module = null;
        var startup = Stopwatch.StartNew();
        try
        {
            var source = Sources(options, root);
            report.SourcePaths = source.Files;
            string initialFingerprint = Fingerprint(source.Files);
            bool finiteReference = options.GetValueOrDefault("--finite-reference") == "true";
            using var compiler = new RenderLiveCompiler(source.Files, source.Type);
            string? cache = options.GetValueOrDefault("--cook-cache") == "off" ? null
                : options.GetValueOrDefault("--cook-cache", Path.Combine(root, ".cache/shader-authoring-v1"));
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), cache);
            var material = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package;
            string shaders = Path.GetFullPath(options["--shaders"]);
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json")) { MaterialPackage = material };
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080, true, .65f, .32f, .90f, 1.08f, 1.12f, true);
            string? driverCache = options.GetValueOrDefault("--pipeline-cache") == "off" ? null
                : options.GetValueOrDefault("--pipeline-cache", Path.Combine(root, ".cache/vulkan-pipeline-v1"));
            RenderDeviceCapabilities capabilities;
            using (var discovery = new ForwardRenderer(paths, new(16, 16, 16, 16), effects))
            { capabilities = discovery.Capabilities; discovery.Dispose(); report.DiscoveryTeardown = discovery.Resources(); }
            var initial = Prepare(compiler, cooker, paths, settings, effects, capabilities, driverCache, 0, 1, output, finiteReference, out module, out active);
            report.Reloads.Add(initial);
            if (initial.ContextToAudit is not null) retired.Add(initial.ContextToAudit);
            if (!initial.Applied || module is null || active is null) throw new InvalidOperationException(initial.Failure);
            report.Revision = 1;
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(typeof(LiveShowcaseProgram).Assembly.Location);
            foreach (string arg in new[] { "graphics-showcase", "--consumer", "--output", Path.Combine(output, "consumer") }) start.ArgumentList.Add(arg);
            child = Process.Start(start) ?? throw new IOException("LIVE_PRESENTER_START"); childError = child.StandardError.ReadToEndAsync(); report.ConsumerPid = child.Id;
            var connection = active.ConfigureGpuSharing(child.Id);
            Write(child, new("connect", Connection: connection));
            if (Read(child).Kind != "handles-adopted") throw new IOException("LIVE_HANDLE_ADOPTION");
            active.ConnectionImported(connection.Id);
            var ready = Read(child); if (ready.Kind != "ready") throw new IOException("LIVE_READY"); report.Window = ready.Window;
            string observed = initialFingerprint, attempted = initialFingerprint; long changedAt = 0, nextPoll = 0;
            var clock = Stopwatch.StartNew(); double last = 0; float animation = 0; bool paused = false, requestedCapture = false; LiveReloadRecord? pendingPresent = null;
            float? fixedTime = options.TryGetValue("--fixed-time", out var time) ? float.Parse(time, System.Globalization.CultureInfo.InvariantCulture) : null;
            int limit = options.TryGetValue("--frames", out var frames) ? int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture) : 0;
            report.Status = "running"; Save(output, report);
            for (long sequence = 1; ; sequence++)
            {
                if (File.Exists(Path.Combine(output, "close.request"))) break;
                double now = clock.Elapsed.TotalSeconds; if (!paused) animation += (float)Math.Min(.1, now - last); last = now;
                bool forced = TakeRequest(output, "reload.request");
                if (clock.ElapsedMilliseconds >= nextPoll || forced)
                {
                    nextPoll = clock.ElapsedMilliseconds + 100;
                    string current = Fingerprint(source.Files);
                    if (observed != current) { observed = current; changedAt = clock.ElapsedMilliseconds; }
                    if (forced || current != attempted && clock.ElapsedMilliseconds - changedAt >= 150)
                    {
                        attempted = current;
                        var result = Reload(compiler, cooker, paths, settings, effects, capabilities, driverCache, fixedTime ?? animation,
                            report.Revision + 1, output, finiteReference, child, ref module, ref active, retired, report);
                        report.Reloads.Add(result); if (result.Applied) report.Revision++;
                        if (result.Applied) pendingPresent = result;
                        Save(output, report);
                        Console.Error.WriteLine($"[live] {(result.Applied ? "applied" : "retained")}: C# {result.CompileMilliseconds:F1} ms, total {result.TotalMilliseconds:F1} ms; {result.Failure}");
                    }
                }
                bool capture = sequence == 8 || requestedCapture || TakeRequest(output, "capture.request") || limit > 0 && sequence == limit;
                var presentation = pendingPresent is null ? null : Stopwatch.StartNew();
                var frame = active!.DrawSharedGpuFrame(module!.Instance.Frame(fixedTime ?? animation).ToForwardFrameInput(), sequence);
                var mapped = active.LastReadbackObservation();
                if (mapped is null || mapped.HostMappedBytes != 0 || mapped.Copies.Length != 0) throw new InvalidOperationException("LIVE_NORMAL_READBACK");
                Write(child, new("frame", Frame: frame, Capture: capture)); var presented = Read(child);
                if (presented.Kind != "presented" || presented.Release is null) throw new IOException("LIVE_PRESENT");
                active.AcknowledgeSharedGpuRelease(presented.Release); paused = presented.Paused; report.Frames = sequence;
                requestedCapture = presented.Capture;
                if (pendingPresent is not null) { pendingPresent.FirstNewPresentMilliseconds = pendingPresent.TotalMilliseconds + presentation!.Elapsed.TotalMilliseconds; pendingPresent = null; Save(output, report); }
                report.Present = presented.Present; report.Window = ready.Window;
                if (sequence == 1) report.FirstPresentMilliseconds = startup.Elapsed.TotalMilliseconds;
                if (capture) { report.CapturePath = presented.CapturePath; report.CaptureRevision = report.Revision; Save(output, report); }
                if (presented.Close || limit > 0 && sequence >= limit) break;
            }
            Write(child, new("close")); var closed = Read(child); if (closed.Kind != "closed") throw new IOException("LIVE_CLOSE");
            report.ConsumerTeardown = closed.Resources;
            if (!child.WaitForExit(10000) || child.ExitCode != 0) throw new IOException("LIVE_CONSUMER_EXIT");
            report.CompilerVerifications = cooker.CompilerVerifications; report.Status = "closed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        finally
        {
            if (child is not null)
            {
                try { if (!child.HasExited) { Write(child, new("close")); if (!child.WaitForExit(5000)) child.Kill(true); } }
                catch (Exception error) { report.CleanupFailure = error.Message; }
                if (childError is not null && child.HasExited) File.WriteAllText(Path.Combine(output, "consumer.stderr.log"), childError.GetAwaiter().GetResult());
                child.Dispose();
            }
            try
            {
                if (active is not null) { active.Dispose(); report.ProducerTeardowns.Add(active.Resources()); report.SharingTeardowns.Add(active.SharedGpuProducerObservation()); }
                if (module is not null) { retired.Add(module.LoadContextWeakReference); module.Dispose(); module = null; }
                report.RetiredContexts = retired.Count;
            }
            catch (Exception error) { report.CleanupFailure = error.ToString(); }
            Save(output, report);
        }
        return report.Status == "closed" && report.CleanupFailure is null && report.LiveRetiredContexts == 0
            && report.ProducerTeardowns.All(r => r.Live == 0 && r.AllocationBytes == 0)
            && report.ConsumerTeardown is { Live: 0, AllocationBytes: 0 } ? 0 : 1;
    }

    private static LiveReloadRecord Prepare(RenderLiveCompiler compiler, ShaderDevelopmentCooker cooker, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, RenderDeviceCapabilities capabilities, string? driverCache,
        float elapsed, long revision, string output, bool finiteReference, out RenderLiveCandidate? candidate, out ForwardRenderer? renderer)
    {
        candidate = null; renderer = null; var total = Stopwatch.StartNew();
        var result = compiler.Compile(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("live-" + revision))));
        var compilation = new LiveCompileObservation(result.Succeeded, revision, result.SourceSha256, result.CompileMilliseconds,
            result.InstantiationMilliseconds, result.EmitReused, result.Diagnostics);
        string compileFile = Path.Combine(output, "live-compile.json");
        File.WriteAllText(compileFile + ".pending", JsonSerializer.Serialize(compilation, LiveJson.Default.LiveCompileObservation) + "\n");
        File.Move(compileFile + ".pending", compileFile, true);
        Console.Error.WriteLine($"[live-compile] {(result.Succeeded ? "passed" : "failed")}: {result.CompileMilliseconds:F1} ms");
        foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity == "Error"))
            Console.Error.WriteLine($"{diagnostic.File}({diagnostic.Line},{diagnostic.Column}): {diagnostic.Code}: {diagnostic.Message}");
        var record = new LiveReloadRecord { Revision = revision, CompileMilliseconds = result.CompileMilliseconds,
            SourceSha256 = result.SourceSha256, EmitReused = result.EmitReused, Diagnostics = result.Diagnostics,
            InstantiationMilliseconds = result.InstantiationMilliseconds, ContextToAudit = result.RejectedLoadContext };
        int cook = cooker.CookCount, starts = cooker.CompilerStarts, hits = cooker.PersistentCacheHits;
        try
        {
            if (!result.Succeeded || result.Candidate is null) { record.Failure = "RENDER_LIVE_COMPILE"; return record; }
            candidate = result.Candidate;
            var scene = candidate.Instance.Frame(elapsed);
            cooker.BeginJob(); var stage = Stopwatch.StartNew();
            var build = new RenderAuthoringJob(cooker).Build(candidate.Instance.Compose, RenderTargetProfile.WindowsDeferred, capabilities, defaultSurface: paths.MaterialPackage!.Fragment);
            record.AuthoringMilliseconds = stage.Elapsed.TotalMilliseconds;
            if (!build.Succeeded) throw new RenderContractException(string.Join("\n", build.Diagnostics.Select(d => d.Code + ": " + d.Message)));
            stage.Restart();
            renderer = new(paths with { MaterialPrograms = build.MaterialPrograms }, settings, effects with { ColorPipeline = build.RequirePlan() },
                gpuPresentation: true, pipelineCacheDirectory: driverCache);
            record.RendererMilliseconds = stage.Elapsed.TotalMilliseconds; stage.Restart();
            renderer.DrawComposition(scene, candidate.Instance.SceneId);
            RenderContractException? finiteFailure = null;
            try { renderer.ValidatePipelineFiniteOutputs(Path.Combine(Path.GetDirectoryName(effects.EffectsCompute)!, "finite-validation.comp.spv")); }
            catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT", StringComparison.Ordinal)) { finiteFailure = error; }
            record.GpuValidationMilliseconds = stage.Elapsed.TotalMilliseconds;
            record.FiniteReadbackBytes = renderer.LastPipelineTensorReadbackObservation() is { } finiteObservation ? checked((long)finiteObservation.HostMappedBytes) : -1;
            if (record.FiniteReadbackBytes != 16) throw new RenderContractException("LIVE_FINITE_READBACK_BYTES");
            if (finiteReference)
            {
                stage.Restart(); RenderContractException? referenceFailure = null;
                try { renderer.ValidatePipelineFiniteOutputs(); }
                catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT", StringComparison.Ordinal)) { referenceFailure = error; }
                record.FiniteReferenceMilliseconds = stage.Elapsed.TotalMilliseconds;
                if (finiteFailure?.Message != referenceFailure?.Message) throw new RenderContractException("LIVE_FINITE_VALIDATOR_MISMATCH");
                record.FiniteReferenceMatched = true;
            }
            if (finiteFailure is not null) throw finiteFailure;
            record.Applied = true;
        }
        catch (Exception error)
        {
            record.Failure = error.ToString();
            renderer?.Dispose(); record.RejectedTeardown = renderer?.Resources(); renderer = null;
            if (candidate is not null) { record.ContextToAudit = candidate.LoadContextWeakReference; candidate.Dispose(); candidate = null; }
        }
        finally
        {
            record.CookCount = cooker.CookCount - cook; record.CompilerStarts = cooker.CompilerStarts - starts;
            record.PersistentCacheHits = cooker.PersistentCacheHits - hits; record.TotalMilliseconds = total.Elapsed.TotalMilliseconds;
        }
        return record;
    }

    // Separate stack frame prevents retired ALC references from surviving in the animation loop.
    private static LiveReloadRecord Reload(RenderLiveCompiler compiler, ShaderDevelopmentCooker cooker, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, RenderDeviceCapabilities capabilities, string? driverCache,
        float elapsed, long revision, string output, bool finiteReference, Process child, ref RenderLiveCandidate? module, ref ForwardRenderer? active,
        List<WeakReference> retired, LiveShowcaseReport report)
    {
        var clock = Stopwatch.StartNew();
        var result = Prepare(compiler, cooker, paths, settings, effects, capabilities, driverCache, elapsed, revision, output, finiteReference, out var candidate, out var renderer);
        if (!result.Applied || candidate is null || renderer is null)
        { if (result.ContextToAudit is not null) retired.Add(result.ContextToAudit); return result; }
        try
        {
            var connection = renderer.ConfigureGpuSharing(child.Id); Write(child, new("reconnect", Connection: connection));
            if (Read(child).Kind != "handles-adopted") throw new IOException("LIVE_HANDLE_ADOPTION"); renderer.ConnectionImported(connection.Id);
            var ready = Read(child); if (ready.Kind != "ready") throw new RenderContractException(ready.Failure ?? "LIVE_RECONNECT");
            report.Window = ready.Window;
        }
        catch (Exception error)
        {
            result.Applied = false; result.Failure = error.ToString(); renderer.Dispose(); result.RejectedTeardown = renderer.Resources();
            retired.Add(candidate.LoadContextWeakReference); candidate.Dispose(); result.TotalMilliseconds = clock.Elapsed.TotalMilliseconds;
            if (error is IOException or TimeoutException) throw new IOException("LIVE_RECONNECT_RESTART_REQUIRED", error);
            return result;
        }
        var old = active!; active = renderer;
        var oldModule = module!; module = candidate;
        old.Dispose(); report.ProducerTeardowns.Add(old.Resources()); report.SharingTeardowns.Add(old.SharedGpuProducerObservation());
        retired.Add(oldModule.LoadContextWeakReference); oldModule.Dispose();
        result.TotalMilliseconds = clock.Elapsed.TotalMilliseconds;
        return result;
    }

    private static LiveSources Sources(Dictionary<string, string> options, string root)
    {
        if (options.TryGetValue("--live-source", out var file))
        {
            file = Path.GetFullPath(file); if (new FileInfo(file).Length > 65536) throw new InvalidDataException("LIVE_MANIFEST_BYTES");
            var sources = JsonSerializer.Deserialize(File.ReadAllText(file), LiveJson.Default.LiveSources) ?? throw new InvalidDataException("LIVE_MANIFEST");
            return sources with { Files = sources.Files.Select(p => Path.GetFullPath(p, Path.GetDirectoryName(file)!)).ToArray() };
        }
        return new("Engine.Rendering.PipelineProbe.AureoleLiveModule", [Path.Combine(root, "src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs"),
            Path.Combine(root, "src/Engine.Rendering.PipelineProbe/GraphicsShowcasePipeline.cs"), Path.Combine(root, "assets/showcase/aureole/AureoleLiveModule.cs")]);
    }
    private static string Fingerprint(string[] files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file));
            try { if (new FileInfo(file).Length > 1024 * 1024) hash.AppendData("oversize"u8); else hash.AppendData(File.ReadAllBytes(file)); }
            catch (IOException) { hash.AppendData("unavailable"u8); }
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static bool TakeRequest(string output, string name)
    { string path = Path.Combine(output, name); if (!File.Exists(path)) return false; File.Delete(path); return true; }
    private static void CollectRetired(List<WeakReference> retired)
    { for (int i = 0; i < 3 && retired.Any(w => w.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); } }
    internal static void Write(Process child, ShowcaseMessage message)
    { child.StandardInput.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); child.StandardInput.Flush(); }
    internal static ShowcaseMessage Read(Process child)
    {
        var line = child.StandardOutput.ReadLineAsync(); if (!line.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("LIVE_PEER_TIMEOUT");
        var result = JsonSerializer.Deserialize(line.Result ?? throw new IOException("LIVE_PEER_EOF"), ShowcaseJson.Default.ShowcaseMessage)
            ?? throw new IOException("LIVE_PEER_MESSAGE");
        if (result.Kind == "failed") throw new IOException(result.Failure); return result;
    }
    private static void Save(string output, LiveShowcaseReport report)
    {
        string file = Path.Combine(output, "live.json"), pending = file + ".pending";
        File.WriteAllText(pending, JsonSerializer.Serialize(report, LiveJson.Default.LiveShowcaseReport) + "\n"); File.Move(pending, file, true);
    }
}

internal sealed record LiveSources(string Type, string[] Files);
internal sealed record LiveCompileObservation(bool Succeeded, long CandidateRevision, string SourceSha256,
    double CompileMilliseconds, double InstantiationMilliseconds, bool EmitReused, RenderLiveDiagnostic[] Diagnostics);
internal sealed class LiveReloadRecord
{
    public long Revision { get; set; }
    public bool Applied { get; set; }
    public string SourceSha256 { get; set; } = "";
    public bool EmitReused { get; set; }
    public double CompileMilliseconds { get; set; }
    public double InstantiationMilliseconds { get; set; }
    public double AuthoringMilliseconds { get; set; }
    public double RendererMilliseconds { get; set; }
    public double GpuValidationMilliseconds { get; set; }
    public double FiniteReferenceMilliseconds { get; set; }
    public bool FiniteReferenceMatched { get; set; }
    public long FiniteReadbackBytes { get; set; }
    public double TotalMilliseconds { get; set; }
    public double FirstNewPresentMilliseconds { get; set; }
    public int CookCount { get; set; }
    public int CompilerStarts { get; set; }
    public int PersistentCacheHits { get; set; }
    public RenderLiveDiagnostic[] Diagnostics { get; set; } = [];
    public string? Failure { get; set; }
    public ForwardNativeResources? RejectedTeardown { get; set; }
    [JsonIgnore] public WeakReference? ContextToAudit { get; set; }
}
internal sealed class LiveShowcaseReport
{
    public string Status { get; set; } = "preparing";
    public int ProducerPid { get; set; }
    public int ConsumerPid { get; set; }
    public string[] SourcePaths { get; set; } = [];
    public long Revision { get; set; }
    public long Frames { get; set; }
    public double FirstPresentMilliseconds { get; set; }
    public ShowcaseWindowInfo? Window { get; set; }
    public SharedGpuPresentObservation? Present { get; set; }
    public string? CapturePath { get; set; }
    public long CaptureRevision { get; set; }
    public int CompilerVerifications { get; set; }
    public List<LiveReloadRecord> Reloads { get; set; } = [];
    public ForwardNativeResources? DiscoveryTeardown { get; set; }
    public List<ForwardNativeResources> ProducerTeardowns { get; set; } = [];
    public List<SharedGpuProducerObservation> SharingTeardowns { get; set; } = [];
    public SharedGpuResources? ConsumerTeardown { get; set; }
    public int RetiredContexts { get; set; }
    public int LiveRetiredContexts { get; set; }
    public string? Failure { get; set; }
    public string? CleanupFailure { get; set; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(LiveShowcaseReport))]
[JsonSerializable(typeof(LiveSources))]
[JsonSerializable(typeof(LiveCompileObservation))]
[JsonSerializable(typeof(LiveCompilerCheckReport))]
internal sealed partial class LiveJson : JsonSerializerContext;
