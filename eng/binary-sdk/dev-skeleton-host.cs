// Compiled only into the development host; normal game products do not include it.
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

// A command that runs on the window thread (a capture that advances many ticks, a combined update
// that installs its candidate) reports each completed step here. The count is published to
// host-progress.txt at most twice per second; the session client treats a changed count as progress,
// so a working command is not discarded by the no-progress limit and a stopped one still is.
internal static class DevelopmentCommandProgress
{
    private static long count, lastWrite;

    internal static void Advance(string control)
    {
        count++;
        long now = Stopwatch.GetTimestamp();
        if (lastWrite != 0 && Stopwatch.GetElapsedTime(lastWrite, now).TotalMilliseconds < 500) return;
        lastWrite = now;
        string path = Path.Combine(control, "host-progress.txt"), temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(temporary, path, true);
        }
        catch (IOException) { lastWrite = 0; }
        catch (UnauthorizedAccessException) { lastWrite = 0; }
    }
}

internal static class DevelopmentStartupTiming
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("ENGINE_BUILD_TIMING") == "1";

    internal static bool MeasureScene { get; set; }

    internal static void Scene(string stage, long start)
    {
        if (start != 0)
            Console.WriteLine(FormattableString.Invariant(
                $"GAME_DEV_STARTUP_SCENE {stage} {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3}ms"));
    }

    [ModuleInitializer]
    internal static void Enter()
    {
        Mark("module-initializer");
        if (Environment.GetEnvironmentVariable("ENGINE_DEV_HOST_TRACE") == "1")
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) RecordAssembly(assembly);
            AppDomain.CurrentDomain.AssemblyLoad += (_, args) => RecordAssembly(args.LoadedAssembly);
        }
        DevelopmentSkeletonHost.BeginInitialCompilation();
    }

    private static void RecordAssembly(Assembly assembly)
        => Console.WriteLine(FormattableString.Invariant($"GAME_DEV_ASSEMBLY_LOADED timestamp={Stopwatch.GetTimestamp()} name={assembly.GetName().Name}"));

    internal static void Mark(string phase)
    {
        if (!Enabled) return;
        using var process = Process.GetCurrentProcess();
        Console.WriteLine(FormattableString.Invariant(
            $"GAME_DEV_MANAGED_STARTUP {phase} timestamp={Stopwatch.GetTimestamp()} cpuMs={process.TotalProcessorTime.TotalMilliseconds:F3} jitMs={JitInfo.GetCompilationTime().TotalMilliseconds:F3} jitMethods={JitInfo.GetCompiledMethodCount()} assemblies={AppDomain.CurrentDomain.GetAssemblies().Length}"));
    }
}

internal sealed class DevelopmentUpdateTiming
{
    private readonly Dictionary<string, (long Start, long End)> stages = new(StringComparer.Ordinal);
    internal Engine.Rendering.Live.ShaderDevelopmentTiming? Material { get; set; }
    internal Engine.Rendering.Live.ShaderDevelopmentTiming? Post { get; set; }
    internal Engine.Rendering.RenderSceneBuilder.DevelopmentReuse? Registrations { get; set; }
    internal bool SharedThreeSetup { get; set; }
    internal int CaptureGeometryReused { get; set; }
    internal Engine.Rendering.Vulkan.RendererInitializationTiming[]? Renderer { get; set; }
    internal IReadOnlyDictionary<string, Engine.Rendering.Vulkan.DevelopmentFirstFrameStage>? CandidateFirstFrame { get; set; }
    internal Engine.Rendering.Vulkan.DriverPipelineCacheObservation? PipelineCache { get; set; }
    internal Engine.Rendering.Vulkan.DevelopmentCandidateReuse? CandidateReuse { get; set; }
    internal Engine.Rendering.Vulkan.RenderRuntimeBudgetInspection? CandidateMemory { get; set; }
    internal Engine.Rendering.Vulkan.ColorShaderReplacementResult? ReusedPipeline { get; set; }
    internal long Started { get; } = System.Diagnostics.Stopwatch.GetTimestamp();

    internal void Record(string stage, long start, long end = 0)
        => stages[stage] = (start, end == 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : end);

    internal void Write(System.Text.Json.Utf8JsonWriter writer)
    {
        foreach (var (stage, (start, end)) in stages)
        {
            writer.WriteStartObject(stage);
            writer.WriteNumber("startMs", System.Diagnostics.Stopwatch.GetElapsedTime(Started, start).TotalMilliseconds);
            writer.WriteNumber("durationMs", System.Diagnostics.Stopwatch.GetElapsedTime(start, end).TotalMilliseconds);
            writer.WriteEndObject();
        }
        var options = new System.Text.Json.JsonSerializerOptions
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        };
        if (Material is not null) WriteValue("materialModule", Material);
        if (Post is not null) WriteValue("postModule", Post);
        if (Registrations is not null) WriteValue("registrations", Registrations);
        if (SharedThreeSetup) writer.WriteBoolean("sharedThreeSetup", true);
        if (CaptureGeometryReused != 0) writer.WriteNumber("captureGeometryReused", CaptureGeometryReused);
        if (Renderer is not null) WriteValue("rendererInitialization", Renderer);
        if (CandidateFirstFrame is not null) WriteValue("candidateFirstFrame", CandidateFirstFrame);
        if (PipelineCache is not null) WriteValue("driverPipelineCache", PipelineCache);
        if (CandidateReuse is not null) WriteValue("candidateReuse", CandidateReuse);
        if (CandidateMemory is not null) WriteValue("candidateMemory", CandidateMemory);
        if (ReusedPipeline is { } reuse)
            WriteValue("residentPipeline", new
            {
                reuse.Supported, reuse.Applied, reuse.Code, reuse.PassId, reuse.PreparationMilliseconds,
                reuse.ValidationMilliseconds, reuse.CommitMilliseconds, reuse.ReplayedPasses, reuse.ValidatedResources
            });

        void WriteValue<T>(string name, T value)
        {
            writer.WritePropertyName(name);
            System.Text.Json.JsonSerializer.Serialize(writer, value, options);
        }
    }
}

internal sealed class CombinedShell : IDisposable
{
    internal GameShell? Value { get; set; }
    public void Dispose() => Value?.Dispose();
}

internal sealed class DevelopmentFrameSample(int seconds, bool productPacing = false)
{
    private sealed class PassSample
    {
        internal int Frames, GpuFrames;
        internal double CpuTotal, GpuTotal;
    }

    private readonly long started = System.Diagnostics.Stopwatch.GetTimestamp();
    private readonly List<double> intervals = [];
    private readonly Dictionary<string, PassSample> passes = new(StringComparer.Ordinal);
    private double lastMs, sceneBuild, producerPreparation, producerFence, present, gpuTotal;
    private int gpuFrames;
    private Engine.Rendering.Vulkan.GpuProfileShadowWork[] shadowPasses = [];

    internal bool Complete => System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds >= seconds;

    internal void Add(double sceneBuildMs, Engine.Rendering.Vulkan.WindowFrameTimings? timing = null)
    {
        double now = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        intervals.Add(now - lastMs);
        lastMs = now;
        sceneBuild += sceneBuildMs;
        if (timing is null) return;
        shadowPasses = timing.ShadowPasses;
        producerPreparation += timing.ProducerPreparationMs;
        producerFence += timing.ProducerFenceMs;
        present += timing.PresentMs;
        double frameGpu = 0;
        bool completeGpu = timing.Passes.Length > 0;
        foreach (var pass in timing.Passes)
        {
            if (!passes.TryGetValue(pass.PassId, out var sample))
                passes.Add(pass.PassId, sample = new PassSample());
            sample.Frames++;
            sample.CpuTotal += pass.CpuRecordMilliseconds;
            if (pass.GpuMilliseconds is not { } gpu)
            {
                completeGpu = false;
                continue;
            }
            sample.GpuFrames++;
            sample.GpuTotal += gpu;
            frameGpu += gpu;
        }
        if (completeGpu)
        {
            gpuFrames++;
            gpuTotal += frameGpu;
        }
    }

    internal byte[] Response(int width, int height, string presentMode, Engine.Rendering.Vulkan.LocalFramePacingObservation? framePacing = null)
    {
        int count = intervals.Count;
        if (count == 0)
            return System.Text.Encoding.UTF8.GetBytes("ERROR GAME_DEV_STATS_NO_FRAMES: keep the game window open and visible.");
        intervals.Sort();
        double Percentile(double fraction) => intervals[(int)Math.Ceiling(count * fraction) - 1];
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            requestedSeconds = seconds, seconds = lastMs / 1000, frames = count,
            width, height, presentMode, framePacing, fps = count * 1000 / lastMs,
            measurement = productPacing ? "product-submission" : "synchronous-profile",
            differenceFactors = productPacing
                ? new[] { "debug-coreclr", "iteration-shaders", framePacing?.FallbackReason }.OfType<string>().ToArray()
                : new[] { "debug-coreclr", "iteration-shaders", "frames-in-flight-synchronous-stats" },
            meanMs = lastMs / count, p50Ms = Percentile(.50), p95Ms = Percentile(.95), p99Ms = Percentile(.99),
            cpu = new
            {
                sceneBuildMs = sceneBuild / count,
                producerPreparationMs = productPacing ? (double?)null : producerPreparation / count,
                producerFenceMs = productPacing ? (double?)null : producerFence / count,
                presentMs = productPacing ? (double?)null : present / count
            },
            gpuFrames, gpuPassTotalMs = gpuFrames == 0 ? (double?)null : gpuTotal / gpuFrames,
            shadowPasses,
            gpuPasses = passes.Select(pair => new
            {
                id = pair.Key, frames = pair.Value.Frames, gpuFrames = pair.Value.GpuFrames,
                cpuRecordMs = pair.Value.CpuTotal / pair.Value.Frames,
                gpuMs = pair.Value.GpuFrames == 0 ? (double?)null : pair.Value.GpuTotal / pair.Value.GpuFrames
            }).ToArray()
        }, new System.Text.Json.JsonSerializerOptions
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        });
    }
}

internal sealed class DevelopmentProductTiming : IDisposable
{
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
    };

    private readonly IDisposable pacing;
    private readonly Engine.Rendering.Vulkan.GpuFrameStatistics gpuStatistics = new();
    private readonly bool productPacing;
    private readonly Action<string?> setView;
    private readonly string?[] views;
    private readonly int seconds;
    private readonly string presentMode;
    private readonly bool markerPipeline;
    private readonly List<object> results = [];
    private readonly List<double> intervals = [];
    private readonly Stopwatch commandClock = Stopwatch.StartNew();
    internal Engine.Rendering.RenderFrameAllocationStatistics? Allocations { get; private set; }
    private long warmupStarted, started, last;
    private double sceneBuild;
    private int index;
    private object? sample;

    internal DevelopmentProductTiming(Engine.Rendering.Vulkan.ForwardWindowPresenter window,
        int seconds, string?[] views, bool markerPipeline, Action<string?> setView, bool productPacing = true)
    {
        this.seconds = seconds;
        this.views = views;
        this.markerPipeline = markerPipeline;
        this.setView = setView;
        presentMode = window.Observation().PresentMode;
        this.productPacing = productPacing;
        pacing = window.BeginDevelopmentFrameSample(gpuStatistics, productPacing);
        try { setView(views[0]); }
        catch { pacing.Dispose(); throw; }
    }

    internal bool ProfileNextFrame => sample is not null;
    internal bool Expired => commandClock.Elapsed.TotalSeconds > 80;

    internal void RecordFrame(double sceneBuildMs, int width, int height,
        Engine.Rendering.Vulkan.ForwardWindowPresenter window)
    {
        long now = Stopwatch.GetTimestamp();
        if (warmupStarted == 0) { warmupStarted = now; return; }
        if (started == 0)
        {
            if (Stopwatch.GetElapsedTime(warmupStarted, now).TotalSeconds < 1) return;
            Allocations = new();
            started = last = now;
            return;
        }

        intervals.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
        last = now;
        sceneBuild += sceneBuildMs;
        double elapsed = Stopwatch.GetElapsedTime(started, now).TotalSeconds;
        if (elapsed < seconds) return;

        var allocation = Allocations!.Finish(intervals, elapsed * 1000 / intervals.Count);
        Allocations = null;
        int[] gcCollections = [allocation.Gen0, allocation.Gen1, allocation.Gen2];
        intervals.Sort();
        int count = intervals.Count;
        double Percentile(double fraction) => intervals[(int)Math.Ceiling(count * fraction) - 1];
        var framePacing = window.InspectFramePacing();
        // Match SkeletonProductStats. GPU samples belong to the interval in which
        // their fence was observed. The final drain and detailed profile are outside it.
        var (gpuIntervalMeanMs, gpuIntervalP95Ms, gpuMeanMs, gpuP95Ms) = gpuStatistics.Summarize(started, last);
        sample = new
        {
            view = views[index], requestedSeconds = seconds, seconds = elapsed,
            warmupSeconds = Stopwatch.GetElapsedTime(warmupStarted, started).TotalSeconds,
            frames = count, width, height, presentMode, framePacing, fps = count / elapsed,
            startQpc = started, endQpc = last, qpcFrequency = Stopwatch.Frequency,
            gpuIntervalMeanMs, gpuIntervalP95Ms, gpuMeanMs, gpuP95Ms,
            measurement = "product-submission",
            meanMs = elapsed * 1000 / count, p50Ms = Percentile(.50), p95Ms = Percentile(.95), p99Ms = Percentile(.99),
            allocation.MaxMs, allocation.OverTwiceMean,
            cpu = new { sceneBuildMs = sceneBuild / count, allocation.AllocatedBytes, gcCollections,
                allocation.BytesPerFrame, allocation.PauseMs, allocation.CallbackBytes,
                allocation.PreparationBytes, allocation.OtherBytes, allocation.SceneBytes, allocation.ApplyBytes,
                allocation.SubmitBytes, allocation.DrawPlanBytes, allocation.FrameValuesBytes,
                allocation.BuilderBytes, allocation.PackingBytes, allocation.PhaseSamples },
            differenceFactors = new[] { "coreclr-dev-host", productPacing ? "product-parity-iteration-shaders" : "iteration-shaders",
                markerPipeline ? "development-pipeline-layout" : null, framePacing.FallbackReason }
                .OfType<string>().ToArray()
        };
    }

    internal byte[]? RecordProfile(Engine.Rendering.Vulkan.WindowFrameTimings profile)
    {
        var gpu = profile.GpuProfile;
        results.Add(new
        {
            stats = sample,
            gpuProfile = new
            {
                measurement = "separate-synchronous-frame",
                gpuPasses = profile.Passes,
                profile.ShadowPasses,
                gpuViews = gpu?.DetailTimestamps.Where(timing => timing.PassId == "view-main" ||
                    timing.PassId.StartsWith("view-offscreen-", StringComparison.Ordinal))
                    .Select(timing => new { timing.PassId, gpuMilliseconds = GpuMilliseconds(timing) }).ToArray(),
                gpu?.DetailTimestamps,
                gpu?.ShadowStatistics,
                gpu?.ColorStatistics
            }
        });
        if (++index == views.Length)
            return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                new { elapsedMs = commandClock.Elapsed.TotalMilliseconds, samples = results }, JsonOptions);

        setView(views[index]);
        warmupStarted = started = 0;
        sceneBuild = 0;
        intervals.Clear();
        sample = null;
        return null;
    }

    private static double? GpuMilliseconds(Engine.Rendering.ForwardGpuTimestamp timing)
    {
        if (timing.QueryResult != 0 || timing.StartTicks is not { } start || timing.EndTicks is not { } end ||
            timing.ValidBits is 0 or > 64) return null;
        ulong mask = ulong.MaxValue >> (64 - (int)timing.ValidBits);
        return (unchecked(end - start) & mask) * (double)timing.PeriodNanoseconds / 1_000_000;
    }

    public void Dispose()
    {
        try { pacing.Dispose(); }
        finally { setView(null); }
    }
}

internal sealed class DevelopmentSkeletonHost : IDisposable
{
    private readonly string game;
    private readonly string adapter;
    private readonly Type ownerType;
    private object referenceSet;
    private readonly string[] referencePaths;
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
    };
    private object owner;
    private Dictionary<string, string> accepted;
    private Task<Preparation>? pending;
    private Func<Preparation>? deferredVerification;
    private readonly object retiredGate = new();
    private readonly Queue<WeakReference> retired = new();
    private readonly Queue<WeakReference> retiredAssemblies = new();
    private readonly Queue<WeakReference> retiredRules = new();
    private readonly Queue<WeakReference> retiredOwners = new();
    private bool disposed;

    internal sealed record Preparation(object? Owner, Dictionary<string, string>? Sources, int Tier, string Reason, string? RuleHash, object? Delta = null, object? ReferenceSet = null, Dictionary<string, string>? InputHashes = null)
    {
        internal long BuildStarted { get; init; }
        internal long BuildFinished { get; init; }
        internal long AnalysisStarted { get; init; }
        internal long AnalysisFinished { get; init; }
        internal string SetupDecision { get; init; } = "unknown";
        internal string SetupReason { get; init; } = "C# compilation or reference set unavailable";
        internal bool LegacyPreserveSetup { get; init; }
        internal bool PreserveSetup => SetupDecision == "unaffected" && (Delta is not null || LegacyPreserveSetup);
        internal string? SetupPath => Owner is null ? null : Delta is null ? "newOwner" : PreserveSetup ? "retained" : "inPlace";
        internal string SetupPathReason { get; init; } = "A different reference set requires a new rules owner";
    }
    internal sealed record DeltaRecovery(Dictionary<string, string> Sources, Dictionary<string, string> FailedSources, byte[] Checkpoint);
    private DeltaRecovery? recovery;
    private Dictionary<string, string>? quarantinedSources;
    internal sealed class Transaction(object oldOwner, Dictionary<string, string> oldSources, object oldReferenceSet, GameShell backup, Dictionary<string, string>? inputHashes)
    {
        internal object? OldOwner = oldOwner;
        internal Dictionary<string, string>? OldSources = oldSources;
        internal object? OldReferenceSet = oldReferenceSet;
        internal Dictionary<string, string>? InputHashes = inputHashes;
        internal GameShell? Backup = backup;
        internal bool Finished;
    }

    private static Task<DevelopmentSkeletonHost>? initialCompilation;

    internal static void BeginInitialCompilation()
    {
        if (Environment.GetEnvironmentVariable("SKELETON_DEV_STARTUP_INPUTS") is not { Length: > 0 } gate) return;
        initialCompilation = Task.Run(() =>
        {
            long started = Stopwatch.GetTimestamp();
            while (!File.Exists(gate))
            {
                if (Stopwatch.GetElapsedTime(started).TotalSeconds >= 30)
                    throw new InvalidOperationException("GAME_DEV_STARTUP_INPUT_TIMEOUT");
                Thread.Sleep(5);
            }
            return new DevelopmentSkeletonHost(
                Environment.GetEnvironmentVariable("SKELETON_DEV_GAME")!,
                Environment.GetEnvironmentVariable("SKELETON_DEV_ADAPTER")!,
                Environment.GetEnvironmentVariable("SKELETON_DEV_COMPILER")!,
                Environment.GetEnvironmentVariable("SKELETON_DEV_STANDARD")!);
        });
    }

    internal static DevelopmentSkeletonHost FinishInitialCompilation(string game, string adapter, string compiler, string standardRules)
        => Interlocked.Exchange(ref initialCompilation, null)?.GetAwaiter().GetResult()
            ?? new DevelopmentSkeletonHost(game, adapter, compiler, standardRules);

    public DevelopmentSkeletonHost(string game, string adapter, string compiler, string standardRules)
    {
        DevelopmentStartupTiming.Mark("rules-compiler-entry");
        if (Environment.GetEnvironmentVariable("LLM_GAME_SCRIPT_RECEIPT") is not null || Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_FRAMES") is not null)
            throw new InvalidOperationException("GAME_DEV_TIER3_REQUIRED: scripted window host is not supported by the development input queue");
        this.game = Path.GetFullPath(game); this.adapter = Path.GetFullPath(adapter);
        string compilerPath = Path.GetFullPath(compiler), compilerDirectory = Path.GetDirectoryName(compilerPath)!;
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            string path = Path.Combine(compilerDirectory, name.Name + ".dll");
            return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
        };
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(compilerPath);
        ownerType = assembly.GetType("Engine.Reload.CoreClr.DevelopmentDelta", true)!;
        referencePaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        referenceSet = ownerType.GetMethod("CreateReferenceSet")!.Invoke(null, [referencePaths])!;
        DevelopmentStartupTiming.Mark("rules-compiler-references");
        accepted = ReadSources(out _);
        owner = CreateOwner(accepted, preflightSkeletonScene: true);
        GameShell.DevelopmentFactory = Factory(owner);
        DevelopmentStartupTiming.Mark("rules-compiler-ready");
    }

    private Dictionary<string, string> ReadSources(out Dictionary<string, string> hashes)
    {
        hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        bool three = File.Exists(Path.Combine(game, "AuthorShaders", "ThreeScene.cs"));
        bool assetsAreContent = File.ReadAllText(Path.Combine(game, "Program.cs")).Contains("SKELETON_DEV_ASSETS_V1", StringComparison.Ordinal);
        var directories = new Stack<string>(); directories.Push(game);
        while (directories.TryPop(out string? directory))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                string relative = Path.GetRelativePath(game, path).Replace('\\', '/');
                if (relative.Equals("work", StringComparison.OrdinalIgnoreCase) || relative.Equals("reference", StringComparison.OrdinalIgnoreCase)) continue;
                if (assetsAreContent && relative.Equals("assets", StringComparison.OrdinalIgnoreCase)) continue;
                if (relative.Split('/').Any(p => p is "bin" or "obj" or ".git" or ".build" or ".runs" or ".cache")) continue;
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("GAME_PRODUCT_SOURCE_LINK");
                if ((attributes & FileAttributes.Directory) != 0) { directories.Push(path); continue; }
                if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || relative is "Program.cs" or "GameShell.cs" or "SceneDraw.cs") continue;
                int limit = three && relative.StartsWith("AuthorShaders/", StringComparison.OrdinalIgnoreCase)
                    ? Array.MaxLength : 1_048_576;
                if (new FileInfo(path).Length > limit) throw new InvalidOperationException($"LIVE_SOURCE_SIZE: {relative}, limit {limit} bytes.");
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length > limit) throw new InvalidOperationException($"LIVE_SOURCE_SIZE: {relative}, limit {limit} bytes.");
                hashes.Add(relative, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
                using var stream = new MemoryStream(bytes, writable: false);
                using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
                sources.Add(relative, reader.ReadToEnd());
            }
        }
        bool shellPolicy = ReadHostPolicy("GameShell.cs", "SHELL", hashes, sources);
        bool programPolicy = ReadHostPolicy("Program.cs", "PROGRAM", hashes, sources);
        if (shellPolicy != programPolicy) throw new InvalidOperationException("GAME_DEV_HOST_POLICY_PAIR");
        bool retainedScene = File.ReadAllText(Path.Combine(game, "GameShell.cs"))
            .Contains("IRetainedSceneRules? RetainedScene", StringComparison.Ordinal);
        bool productViews = typeof(ISkeletonDevelopmentRules).GetProperty("ProductOptions") is not null;
        sources.Add("__development/adapter.cs", (shellPolicy ? "#define SKELETON_HOST_POLICY\n" : "") +
            (retainedScene ? "#define SKELETON_RETAINED_SCENE\n" : "") +
            (productViews ? "#define SKELETON_PRODUCT_VIEWS\n" : "") + File.ReadAllText(adapter));
        sources.Add("__development/global-usings.cs", "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;");
        return sources;
    }
    private bool ReadHostPolicy(string filename, string kind, Dictionary<string, string> hashes, Dictionary<string, string> sources)
    {
        string path = Path.Combine(game, filename);
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length > 1_048_576) throw new InvalidOperationException("LIVE_SOURCE_SIZE");
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        string text = reader.ReadToEnd(), begin = "// SKELETON_HOT_" + kind + "_BEGIN", end = "// SKELETON_HOT_" + kind + "_END";
        int start = text.IndexOf(begin, StringComparison.Ordinal), stop = text.IndexOf(end, StringComparison.Ordinal);
        if (start < 0 && stop < 0) return false;
        if (start < 0 || stop < start + begin.Length || text.IndexOf(begin, start + begin.Length, StringComparison.Ordinal) >= 0 ||
            text.IndexOf(end, stop + end.Length, StringComparison.Ordinal) >= 0) throw new InvalidOperationException("GAME_DEV_HOST_POLICY_MARKER");
        hashes.Add(filename, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
        sources.Add("__development/" + kind.ToLowerInvariant() + "-policy.cs", text.Substring(start + begin.Length, stop - start - begin.Length));
        return true;
    }
    private Dictionary<string, string> ReadInputs()
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var directories = new Stack<string>(); directories.Push(game);
        while (directories.TryPop(out string? directory))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                string relative = Path.GetRelativePath(game, path).Replace('\\', '/');
                if (relative.Split('/').Any(p => p.Equals("bin", StringComparison.OrdinalIgnoreCase) || p.Equals("obj", StringComparison.OrdinalIgnoreCase)
                    || p.Equals(".git", StringComparison.OrdinalIgnoreCase) || p.Equals(".build", StringComparison.OrdinalIgnoreCase)
                    || p.Equals(".runs", StringComparison.OrdinalIgnoreCase) || p.Equals(".cache", StringComparison.OrdinalIgnoreCase))) continue;
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("GAME_PRODUCT_SOURCE_LINK");
                if ((attributes & FileAttributes.Directory) != 0) { directories.Push(path); continue; }
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                hashes.Add(relative, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)));
            }
        }
        return hashes;
    }

    private object CreateOwner(Dictionary<string, string> sources, object? candidateReferences = null, bool preflightSkeletonScene = false)
        => Activator.CreateInstance(ownerType, "SkeletonRules_" + Guid.NewGuid().ToString("N"), sources, candidateReferences ?? referenceSet, preflightSkeletonScene)!;
    private Assembly OwnerAssembly(object value) => (Assembly)ownerType.GetProperty("Assembly")!.GetValue(value)!;
    public string? GuiInitializer(string declaringType, string member) =>
        (string?)ownerType.GetMethod("GuiInitializer")!.Invoke(owner, [declaringType, member]);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private Func<ISkeletonDevelopmentRules> Factory(object value, bool testBadType = false)
    {
        Type type = OwnerAssembly(value).GetType(testBadType ? "GameRules+StateData" : "SkeletonDevelopmentRulesAdapter", true)!;
        if (!typeof(ISkeletonDevelopmentRules).IsAssignableFrom(type) || type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
            throw new InvalidOperationException("GAME_DEV_RULES_CONTRACT");
        return () => (ISkeletonDevelopmentRules)Activator.CreateInstance(type)!;
    }
    private static string Unwrap(Exception e)
    {
        while (e is TargetInvocationException { InnerException: { } inner }) e = inner;
        string detail = e.GetType().Name + ": " + e.Message;
        return e.Message.StartsWith("GAME_DEV_BASELINE_COMPILE:", StringComparison.Ordinal) ? "GAME_DEV_COMPILE_FAILED: " + detail : detail;
    }
    private static void DisposeOwner(object? value) { if (value is IDisposable owner) owner.Dispose(); }
    private void TrackRetired(Queue<WeakReference> queue, WeakReference weak)
    {
        lock (retiredGate)
        {
            queue.Enqueue(weak);
            while (queue.Count > 64) queue.Dequeue();
        }
    }
    private int CountAlive(Queue<WeakReference> queue)
    {
        lock (retiredGate) return queue.Count(value => value.IsAlive);
    }
    private void RetireOwner(object value)
    {
        if (Environment.GetEnvironmentVariable("SKELETON_DEV_MEMORY_DIAGNOSTIC") == "1")
        {
            TrackRetired(retiredOwners, new WeakReference(value));
            try { TrackRetired(retiredAssemblies, new WeakReference(OwnerAssembly(value))); }
            catch (TargetInvocationException) { }
        }
        var weak = (WeakReference)ownerType.GetProperty("ContextWeakReference")!.GetValue(value)!;
        DisposeOwner(value); TrackRetired(retired, weak);
    }
    private void RetireCandidate(ref object? candidate)
    {
        object? value = candidate; candidate = null;
        if (value is not null) RetireOwner(value);
    }
    public int RetiredTracked { get { lock (retiredGate) return retired.Count; } }
    public int RetiredAlive => CountAlive(retired);
    public bool MemoryDiagnosticsEnabled => Environment.GetEnvironmentVariable("SKELETON_DEV_MEMORY_DIAGNOSTIC") == "1";
    public int RetiredAssembliesAlive => CountAlive(retiredAssemblies);
    public int RetiredRulesAlive => CountAlive(retiredRules);
    public int RetiredOwnersAlive => CountAlive(retiredOwners);
    public void CollectRetired()
    {
        // Collectible contexts can require another finalizer/collection cycle
        // after their assemblies have become unreachable. Keep the observation
        // bounded and still report any context that remains live.
        for (int cycle = 0; cycle < 4; cycle++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
            if (RetiredAlive == 0) break;
        }
    }
    private static bool HashesEqual(Dictionary<string, string> expected, Dictionary<string, string> actual) =>
        expected.Count == actual.Count && expected.All(pair => actual.TryGetValue(pair.Key, out var hash) &&
            StringComparer.OrdinalIgnoreCase.Equals(pair.Value, hash));

    internal Engine.Rendering.Live.DevelopmentThreeDeclaration? PendingThreeDeclaration()
    {
        if (pending is not { } build || !accepted.ContainsKey("AuthorShaders/ThreeScene.cs")) return null;
        return new(() =>
        {
            var candidate = build.GetAwaiter().GetResult();
            if (candidate is not { Owner: { } next, Delta: null, Sources: { } sources } ||
                OwnerAssembly(next).GetType("ThreeScene") is not { } scene) return null;
            return (scene, sources);
        });
    }

    public void BeginUpdate(string expectedSourceHashes, bool supportsSetupDelta = false, bool combined = false,
        DevelopmentSkeletonShaders? preview = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pending is not null || deferredVerification is not null) throw new InvalidOperationException("GAME_DEV_COMMAND_PENDING");
        var expected = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(expectedSourceHashes, JsonOptions)
            ?? throw new InvalidOperationException("GAME_DEV_SOURCE_HASH");
        if (expected.Any(pair => pair.Value is null || pair.Value.Length != 64 || pair.Value.Any(c => !Uri.IsHexDigit(c))))
            throw new InvalidOperationException("GAME_DEV_SOURCE_HASH");
        var next = ReadSources(out var actual);
        if (!HashesEqual(expected, actual)) throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        if (quarantinedSources is not null && SourcesEqual(quarantinedSources, next))
            throw new InvalidOperationException("GAME_DEV_GENERATION_QUARANTINED: edit the failed source before retrying");
        var previous = accepted;
        preview?.PrepareSwap(previous, next);
        // The preview needs only the two snapshots. Start the usual P88b
        // compilation after the swap, including when the preview fell back.
        if (preview is null) pending = Task.Run(Build);
        else deferredVerification = Build;
        Preparation Build()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            // Never execute an in-place delta on a compiler thread. A combined
            // Three edit needs a private type for the CPU declaration and callbacks.
            var prepared = combined && next.ContainsKey("AuthorShaders/ThreeScene.cs")
                ? PrepareThreeOwner(next, expectedSourceHashes)
                : Prepare(previous, next, expectedSourceHashes, supportsSetupDelta);
            return prepared with { BuildStarted = started, BuildFinished = System.Diagnostics.Stopwatch.GetTimestamp() };
        }
    }
    public void BeginVerification()
    {
        pending = Task.Run(deferredVerification ?? throw new InvalidOperationException("GAME_DEV_NO_VERIFICATION"));
        deferredVerification = null;
    }
    private Preparation PrepareThreeOwner(Dictionary<string, string> next, string hashes)
    {
        try
        {
            var privateOwner = Activator.CreateInstance(ownerType, "SkeletonRules_" + Guid.NewGuid().ToString("N"),
                next, referenceSet, false, true)!;
            return new(privateOwner, next, 2, "logic assembly replacement", hashes)
            {
                SetupDecision = "affected", SetupReason = "Shared Three scene sources",
                SetupPathReason = "Declare the combined edit on a private rules owner"
            };
        }
        catch (Exception e) { return new(null, null, 2, Unwrap(e), hashes); }
    }
    // The caller must authenticate the package closure and retain its read locks.
    // This prepares a private owner; it never alters the current generation.
    public void BeginPackageUpdate(string expectedSourceHashes, string isolatedAssemblyHashes, string expectedInputHashes)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pending is not null) throw new InvalidOperationException("GAME_DEV_COMMAND_PENDING");
        if (isolatedAssemblyHashes.Length > 1_048_576 || expectedInputHashes.Length > 1_048_576) throw new InvalidOperationException("GAME_DEV_PACKAGE_INPUT_SIZE");
        var expected = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(expectedSourceHashes, JsonOptions)
            ?? throw new InvalidOperationException("GAME_DEV_SOURCE_HASH");
        var isolated = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(isolatedAssemblyHashes, JsonOptions)
            ?? throw new InvalidOperationException("GAME_DEV_PACKAGE_HASH");
        var inputs = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(expectedInputHashes, JsonOptions)
            ?? throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        if (expected.Any(pair => pair.Value is null || pair.Value.Length != 64 || pair.Value.Any(c => !Uri.IsHexDigit(c)))) throw new InvalidOperationException("GAME_DEV_SOURCE_HASH");
        var next = ReadSources(out var actual);
        if (!HashesEqual(expected, actual)) throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        if (!HashesEqual(inputs, ReadInputs())) throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        if (quarantinedSources is not null && SourcesEqual(quarantinedSources, next)) throw new InvalidOperationException("GAME_DEV_GENERATION_QUARANTINED");
        pending = Task.Run(() => PreparePackage(next, expectedSourceHashes, isolated, inputs));
    }
    private Preparation PreparePackage(Dictionary<string, string> sources, string ruleHash, Dictionary<string, string> isolated, Dictionary<string, string> inputs)
    {
        object? candidate = null;
        try
        {
            object nextReferences = ownerType.GetMethod("CreateReferenceSetWithIsolatedAssemblies")!.Invoke(null, [referencePaths, isolated])!;
            candidate = CreateOwner(sources, nextReferences);
            return new(candidate, sources, 2, "managed dependency assembly replacement", ruleHash, ReferenceSet: nextReferences, InputHashes: inputs);
        }
        catch (Exception e) { RetireCandidate(ref candidate); return new(null, null, 2, Unwrap(e), ruleHash); }
    }
    private Preparation Prepare(Dictionary<string, string> previous, Dictionary<string, string> next, string ruleHash,
        bool supportsSetupDelta)
    {
        object? candidate = null;
        string decision = "unknown", setupReason = "C# source set or host policy changed";
        string pathReason = setupReason;
        string? staticStateReason = null;
        bool declarationsChanged = false;
        long analysisStarted = 0, analysisFinished = 0;
        try
        {
            bool sameFiles = previous.Keys.Order(StringComparer.Ordinal).SequenceEqual(next.Keys.Order(StringComparer.Ordinal));
            bool policyChanged = next.Any(pair => pair.Key.EndsWith("-policy.cs", StringComparison.Ordinal) &&
                (!previous.TryGetValue(pair.Key, out string? old) || !StringComparer.Ordinal.Equals(old, pair.Value)));
            if (sameFiles && !policyChanged)
            {
                analysisStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                var setup = ownerType.GetMethod("AnalyzeSetupScene")!.Invoke(owner, [next])!;
                analysisFinished = System.Diagnostics.Stopwatch.GetTimestamp();
                decision = (string)setup.GetType().GetProperty("Decision")!.GetValue(setup)!;
                setupReason = (string)setup.GetType().GetProperty("Reason")!.GetValue(setup)!;
                staticStateReason = (string?)setup.GetType().GetProperty("StaticStateReason")?.GetValue(setup);
                declarationsChanged = (bool?)setup.GetType().GetProperty("DeclarationShapeChanged")?.GetValue(setup) == true;
                // The closed ThreeScene.Create() is invoked by the engine's
                // generic scene factory. Its source is also a Cook input.
                string? threeSource = next.ContainsKey("AuthorShaders/ThreeScene.cs")
                    ? next.Keys.FirstOrDefault(path => path.StartsWith("AuthorShaders/", StringComparison.OrdinalIgnoreCase) &&
                        path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && next[path] != previous[path])
                    : null;
                if (decision == "unaffected" && threeSource is not null)
                {
                    decision = "affected";
                    setupReason = threeSource;
                }
            }
            if (staticStateReason is not null) pathReason = staticStateReason;
            else if (declarationsChanged) pathReason = "C# declarations or static initializers require an assembly replacement";
            else if (sameFiles && !policyChanged)
            {
                object prepared = ownerType.GetMethod("Prepare")!.Invoke(owner, [next])!;
                string classification = (string)prepared.GetType().GetProperty("Classification")!.GetValue(prepared)!;
                if (classification == "compile-failed")
                {
                    var diagnostics = (System.Collections.IEnumerable)prepared.GetType().GetProperty("Diagnostics")!.GetValue(prepared)!;
                    string details = string.Join("; ", diagnostics.Cast<object>().Select(x => x.ToString()));
                    RetireCandidate(ref candidate); return new(null, null, 1, "GAME_DEV_COMPILE_FAILED: " + details, ruleHash);
                }
                if (classification == "method-body" && (decision == "unaffected" || supportsSetupDelta && decision == "affected"))
                    return new(owner, next, 1, "method-body delta", ruleHash, prepared)
                    {
                        SetupDecision = decision, SetupReason = setupReason,
                        AnalysisStarted = analysisStarted, AnalysisFinished = analysisFinished,
                        SetupPathReason = decision == "affected" ? "Method-body delta requires SetupScene" : "SetupScene is independent of the method-body delta"
                    };
                if (classification == "unchanged") { RetireCandidate(ref candidate); return new(null, null, 1, "GAME_DEV_UNCHANGED", ruleHash); }
                pathReason = classification switch
                {
                    "method-body" when decision == "unknown" => "SetupScene dependencies could not be determined",
                    "method-body" => "The development host requires a private rules owner",
                    "initialization-changed" => "Constructor body changed",
                    _ => "C# declarations or method bodies require an assembly replacement"
                };
            }
            RetireCandidate(ref candidate); candidate = CreateOwner(next);
            return new(candidate, next, 2, "logic assembly replacement", ruleHash)
            {
                SetupDecision = decision, SetupReason = setupReason, SetupPathReason = pathReason, LegacyPreserveSetup = !supportsSetupDelta,
                AnalysisStarted = analysisStarted, AnalysisFinished = analysisFinished
            };
        }
        catch (Exception e) { RetireCandidate(ref candidate); return new(null, null, 2, Unwrap(e), ruleHash); }
    }
    public bool TryTake(out Preparation? result)
    {
        result = null;
        if (pending is null || !pending.IsCompleted) return false;
        result = pending.GetAwaiter().GetResult(); pending = null; return true;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public GameShell PrepareCandidate(Preparation preparation, byte[] checkpoint)
    {
        if (preparation.Owner is null || preparation.Sources is null) throw new InvalidOperationException(preparation.Reason);
        ValidateSources(preparation);
        var old = GameShell.DevelopmentFactory;
        try
        {
            GameShell.DevelopmentFactory = Factory(preparation.Owner, Environment.GetEnvironmentVariable("SKELETON_DEV_TEST_BAD_TYPE") == "1");
            var candidate = GameShell.Create();
            try { candidate.Load(checkpoint); return candidate; }
            catch (Exception e) { candidate.Dispose(); throw new InvalidOperationException("GAME_DEV_STATE_INCOMPATIBLE: " + Unwrap(e), e); }
        }
        finally { GameShell.DevelopmentFactory = old; }
    }
    private void ValidateSources(Preparation preparation)
    {
        if (preparation.Sources is null || !SourcesEqual(preparation.Sources, ReadSources(out var hashes)) ||
            !HashesEqual(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(preparation.RuleHash!, JsonOptions)!, hashes))
            throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        if (preparation.InputHashes is not null && !HashesEqual(preparation.InputHashes, ReadInputs())) throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
    }
    public void ApplyDelta(Preparation preparation, GameShell game) => ApplyDelta(preparation, game, game.Save());

    public DeltaRecovery? ApplyDelta(Preparation preparation, GameShell game, byte[] checkpoint)
    {
        if (preparation.Delta is null || !ReferenceEquals(preparation.Owner, owner)) throw new InvalidOperationException("GAME_DEV_DELTA_STALE");
        ValidateSources(preparation);
        var previousRecovery = recovery;
        recovery = new DeltaRecovery(accepted, preparation.Sources!, checkpoint);
        try { ownerType.GetMethod("CommitMethod")!.Invoke(owner, [preparation.Delta]); }
        catch (Exception e) { RestoreDelta(game); throw new InvalidOperationException("GAME_DEV_DELTA_RESTORED: " + Unwrap(e), e); }
        return previousRecovery;
    }
    public void CompleteDelta(Preparation preparation)
    {
        accepted = preparation.Sources ?? throw new InvalidOperationException("GAME_DEV_SOURCE_HASH");
    }
    public void ValidateDelta(Preparation preparation) => ValidateSources(preparation);

    // The combined candidate used a private shell and renderer. Restore code in
    // the accepted owner before the live rules instance can run another callback.
    public void RejectCombinedDelta(GameShell game, DeltaRecovery? previousRecovery)
    {
        try
        {
            var reverse = ownerType.GetMethod("Prepare")!.Invoke(owner, [accepted]);
            ownerType.GetMethod("CommitMethod")!.Invoke(owner, [reverse]);
            recovery = previousRecovery;
        }
        catch (Exception) { RestoreDelta(game); }
    }

    // Called on the window thread after the private renderer has validated and presented
    // the candidate. Between validation and this call the game cannot advance a tick.
    public void AcceptPrivateCandidate(Preparation preparation, GameShell game, GameShell candidate)
    {
        if (preparation.Delta is not null)
        {
            game.AdoptDevelopmentLogic(candidate);
            CompleteDelta(preparation);
            return;
        }
        var retired = owner;
        game.AdoptDevelopmentLogic(candidate);
        owner = preparation.Owner!;
        accepted = preparation.Sources!;
        GameShell.DevelopmentFactory = Factory(owner);
        recovery = null;
        RetireOwner(retired);
    }
    public bool CanRestoreDelta => recovery is not null;
    public void RestoreDelta(GameShell game)
    {
        var saved = recovery ?? throw new InvalidOperationException("GAME_DEV_NO_CHECKPOINT");
        object failed = owner;
        ownerType.GetMethod("Quarantine")!.Invoke(failed, null);
        object restored = CreateOwner(saved.Sources);
        GameShell? shell = null;
        try
        {
            var factory = Factory(restored);
            GameShell.DevelopmentFactory = factory;
            shell = GameShell.Create(); shell.Load(saved.Checkpoint);
            game.RestoreDevelopmentLogic(shell);
            owner = restored; accepted = saved.Sources; quarantinedSources = saved.FailedSources; recovery = null;
            shell.Dispose(); shell = null;
            RetireOwner(failed);
        }
        catch { shell?.Dispose(); RetireOwner(restored); throw; }
    }
    public void AbortPending()
    {
        if (pending is null) return;
        var result = pending.GetAwaiter().GetResult(); pending = null;
        Reject(result);
    }
    public void Adopt(Preparation preparation, GameShell game, GameShell candidate)
    {
        var transaction = BeginAdopt(preparation, game, candidate, game.Save());
        Complete(transaction);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public Transaction BeginAdopt(Preparation preparation, GameShell game, GameShell candidate, byte[] checkpoint)
    {
        if (preparation.Owner is null || preparation.Sources is null) throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        ValidateSources(preparation);
        var nextFactory = Factory(preparation.Owner);
        var backup = GameShell.Create();
        try
        {
            backup.Load(checkpoint);
            if (Environment.GetEnvironmentVariable("SKELETON_DEV_MEMORY_DIAGNOSTIC") == "1")
            {
                TrackRetired(retiredRules, new WeakReference(game.Rules));
            }
            game.AdoptDevelopmentLogic(candidate);
            var transaction = new Transaction(owner, accepted, referenceSet, backup, preparation.InputHashes);
            owner = preparation.Owner; accepted = preparation.Sources; referenceSet = preparation.ReferenceSet ?? referenceSet; GameShell.DevelopmentFactory = nextFactory;
            return transaction;
        }
        catch { backup.Dispose(); throw; }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public void Complete(Transaction transaction)
    {
        if (transaction.Finished) throw new InvalidOperationException("GAME_DEV_TRANSACTION_FINISHED");
        if (transaction.InputHashes is not null && !HashesEqual(transaction.InputHashes, ReadInputs())) throw new InvalidOperationException("GAME_DEV_INPUT_CHANGED");
        transaction.Finished = true;
        var backup = transaction.Backup!; var oldOwner = transaction.OldOwner!;
        transaction.Backup = null; transaction.OldOwner = null; transaction.OldSources = null; transaction.OldReferenceSet = null; transaction.InputHashes = null;
        backup.Dispose(); recovery = null; RetireOwner(oldOwner);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public void Rollback(Transaction transaction, GameShell game)
    {
        if (transaction.Finished) throw new InvalidOperationException("GAME_DEV_TRANSACTION_FINISHED");
        var backup = transaction.Backup!;
        game.AdoptDevelopmentLogic(backup);
        object failed = owner; owner = transaction.OldOwner!; accepted = transaction.OldSources!; referenceSet = transaction.OldReferenceSet!;
        transaction.Backup = null; transaction.OldOwner = null; transaction.OldSources = null; transaction.OldReferenceSet = null; transaction.InputHashes = null;
        GameShell.DevelopmentFactory = Factory(owner); transaction.Finished = true;
        backup.Dispose(); RetireOwner(failed);
    }
    public void Reject(Preparation preparation) { if (preparation.Owner is not null && preparation.Delta is null) RetireOwner(preparation.Owner); }
    private static bool SourcesEqual(Dictionary<string, string> a, Dictionary<string, string> b)
        => a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var value) && value == pair.Value);
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (pending is not null) { var result = pending.GetAwaiter().GetResult(); DisposeOwner(result.Owner); pending = null; }
        GameShell.DevelopmentFactory = null; DisposeOwner(owner);
    }
}

// Experimental development-only window handoff. The renderer remains owned by
// each window's process; a candidate is never given the old renderer or HWND.
internal static class DevelopmentWindowHandoff
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(nint window, out Rect rectangle);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    internal static bool IsForeground(nint window) => GetForegroundWindow() == window;

    internal static nint ReadHandle(string path)
    {
        if (!long.TryParse(File.ReadAllText(path), out long value) || value <= 0) throw new InvalidOperationException("GAME_DEV_HANDOFF_WINDOW");
        return checked((nint)value);
    }
    internal static void ShowAt(nint candidate, nint old)
    {
        if (!GetWindowRect(old, out var bounds) || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top ||
            !SetWindowPos(candidate, old, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x0010))
            throw new InvalidOperationException("GAME_DEV_HANDOFF_POSITION");
        ShowWindow(candidate, 4); // SW_SHOWNOACTIVATE; the old process transfers focus explicitly.
    }
    internal static bool FocusIfOwned(nint source, nint target)
    {
        nint before = GetForegroundWindow();
        // Never steal focus from another application. If the old game is not
        // foreground, no desktop keyboard input is being routed to it.
        if (before != source) return false;
        bool accepted = SetForegroundWindow(target); nint after = GetForegroundWindow();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (accepted && after != target && clock.ElapsedMilliseconds < 1000)
        { Thread.Sleep(1); after = GetForegroundWindow(); }
        if (!accepted || after != target) throw new InvalidOperationException($"GAME_DEV_HANDOFF_FOCUS: source={source} target={target} before={before} after={after} accepted={accepted}");
        return true;
    }
}

// Development-only HWND subclass. Synchronous focus/capture notifications must
// be acknowledged promptly, but their effect on the input map must stay after
// already queued keyboard/pointer messages. A registered posted marker keeps
// that ordering without changing the 4096-entry game input queue.
internal sealed class DevelopmentFocusRelay : IDisposable
{
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)]
    private delegate nint WindowProcedure(nint window, uint message, nuint key, nint parameter);
    private readonly nint window;
    private readonly WindowProcedure callback;
    private readonly nint callbackPointer;
    private readonly nint previous;
    private readonly uint marker;
    private bool deferring = true, disposed;
    private Exception? failure;
    internal bool Quiesced { get; private set; }
    internal uint Marker => marker;
    internal void Quiesce() => Quiesced = true;

    internal DevelopmentFocusRelay(nint handle)
    {
        window = handle;
        marker = RegisterWindowMessage("LLMGameEngine.DevelopmentFocusRelay.v1");
        if (marker == 0) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(), "GAME_DEV_FOCUS_MARKER");
        callback = Route;
        callbackPointer = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(callback);
        previous = SetWindowLongPtr(window, -4, callbackPointer);
        if (previous == 0) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(), "GAME_DEV_FOCUS_SUBCLASS");
    }
    private nint Route(nint handle, uint message, nuint key, nint parameter)
    {
        try
        {
            if (message == marker) return CallWindowProc(previous, handle, checked((uint)key), unchecked((nuint)parameter), 0);
            if (deferring && (message is 7 or 8 or 0x1f or 0x215 || message == 0x1c && key == 0))
            {
                Quiesced = true;
                // Posted notifications reached here in FIFO order. Applying one
                // immediately preserves its position before later posted keys.
                // A sent notification can overtake queued input, so only it
                // needs a marker after the messages already in that queue.
                if ((InSendMessageEx(0) & 7) == 0) return CallWindowProc(previous, handle, message, key, parameter);
                if (PostMessage(handle, marker, message, unchecked((nint)key)) == 0)
                    throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(), "GAME_DEV_FOCUS_POST");
                return DefaultWindowProc(handle, message, key, parameter);
            }
            return CallWindowProc(previous, handle, message, key, parameter);
        }
        catch (Exception error) { failure ??= error; return DefaultWindowProc(handle, message, key, parameter); }
    }
    internal void ThrowIfFailed()
    { if (failure is { } error) throw new InvalidOperationException("GAME_DEV_FOCUS_RELAY", error); }
    internal void CompleteDeferral() { ThrowIfFailed(); deferring = false; }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (IsWindow(window) == 0) return;
        if (GetWindowLongPtr(window, -4) != callbackPointer) throw new InvalidOperationException("GAME_DEV_FOCUS_RELAY_OWNERSHIP");
        if (SetWindowLongPtr(window, -4, previous) == 0) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(), "GAME_DEV_FOCUS_RESTORE");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string value);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint handle, int index, nint value);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint handle, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern nint CallWindowProc(nint previous, nint handle, uint message, nuint key, nint parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern nint DefaultWindowProc(nint handle, uint message, nuint key, nint parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    private static extern int PostMessage(nint handle, uint message, nuint key, nint parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int IsWindow(nint handle);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint InSendMessageEx(nint reserved);
}

// Development host only. Dispatch one Win32 message at a time so several edges
// accumulated while a swap is at its commit boundary are not collapsed by a
// single InputActionSnapshot. When full, leave remaining messages in Win32's
// queue until a fixed tick frees a slot; never discard an accepted entry.
internal sealed class DevelopmentSkeletonInput
{
    private const int Capacity = 4096;
    internal readonly record struct Entry(Input Value, bool Save, bool Load);
    private readonly Queue<Entry> entries = new();
    private static readonly FieldInfo CallbackError = typeof(Engine.Platform.Windows.GameWindow).GetField("callbackError", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("GAME_DEV_WINDOW_CALLBACK_CONTRACT");
    private Input last;
    public int Count => entries.Count;
    public bool Full => entries.Count >= Capacity;
    public Entry Dequeue() => entries.Dequeue();
    public Entry[] Snapshot() => entries.ToArray();
    private sealed class Transfer
    {
        public Transfer() { }
        public int Version { get; set; } = 1;
        public Input Last { get; set; }
        public Input Pending { get; set; }
        public bool Submitted { get; set; }
        public Entry[] Entries { get; set; } = [];
    }
    private static readonly System.Text.Json.JsonSerializerOptions TransferJson = new()
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };
    public byte[] Export(bool submitted, Input pending)
    {
        byte[] payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Transfer
        { Last = last, Pending = pending, Submitted = submitted, Entries = entries.ToArray() }, TransferJson);
        if (payload.Length > 1_048_544) throw new InvalidOperationException("GAME_DEV_INPUT_TRANSFER_SIZE");
        return [..payload, ..System.Security.Cryptography.SHA256.HashData(payload)];
    }
    public bool Import(byte[] bytes, out Input pending)
    {
        if (entries.Count != 0) throw new InvalidOperationException("GAME_DEV_INPUT_TRANSFER_NOT_EMPTY");
        if (bytes.Length is < 33 or > 1_048_576 ||
            !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Security.Cryptography.SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)), bytes.AsSpan(bytes.Length - 32)))
            throw new InvalidOperationException("GAME_DEV_INPUT_TRANSFER_HASH");
        using var strict = Engine.Gameplay.GameFormat.ParseStrict(bytes.AsSpan(0, bytes.Length - 32).ToArray());
        var candidate = System.Text.Json.JsonSerializer.Deserialize<Transfer>(bytes.AsSpan(0, bytes.Length - 32), TransferJson)
            ?? throw new InvalidOperationException("GAME_DEV_INPUT_TRANSFER_STATE");
        if (candidate.Version != 1 || candidate.Entries is null || candidate.Entries.Length > Capacity ||
            candidate.Last.PrimaryPressed || candidate.Last.ResetPressed || candidate.Last.PointerPressed ||
            !Valid(candidate.Last) || !Valid(candidate.Pending) || candidate.Entries.Any(entry => !Valid(entry.Value)))
            throw new InvalidOperationException("GAME_DEV_INPUT_TRANSFER_STATE");
        pending = candidate.Pending; last = candidate.Last; foreach (var entry in candidate.Entries) entries.Enqueue(entry);
        return candidate.Submitted;
    }
    private static bool Valid(Input input) => input.MoveX is >= -1 and <= 1 && input.MoveZ is >= -1 and <= 1;

    public void Record(Engine.Gameplay.InputActionSnapshot snapshot, Engine.Platform.Windows.GameWindow window)
    {
        if (snapshot["exit"].Pressed) { window.Close(); return; }
        var pointer = window.PointerPosition;
        var input = new Input((snapshot["right"].Active ? 1 : 0) - (snapshot["left"].Active ? 1 : 0),
            (snapshot["forward"].Active ? 1 : 0) - (snapshot["back"].Active ? 1 : 0),
            snapshot["primary"].Active, snapshot["reset"].Active, snapshot["primary"].Pressed, snapshot["reset"].Pressed,
            pointer.X, pointer.Y, snapshot["pointer"].Active, snapshot["pointer"].Pressed);
        bool save = snapshot["save"].Pressed, load = snapshot["load"].Pressed;
        var held = input with { PrimaryPressed = false, ResetPressed = false, PointerPressed = false };
        if (held != last || input.PrimaryPressed || input.ResetPressed || input.PointerPressed || save || load)
        {
            if (Full) throw new InvalidOperationException("GAME_DEV_INPUT_QUEUE_FULL");
            entries.Enqueue(new(input, save, load));
        }
        last = held;
    }

    public void DrainWindow(Engine.Platform.Windows.GameWindow window, Engine.Gameplay.InputActionMap map,
        Action<Engine.Gameplay.PointerSample[], double>? presentation = null)
    {
        void DrainSnapshot()
        {
            var snapshot = map.TakeSnapshot();
            Record(snapshot, window);
            var pointers = window.TakePointerEvents();
            presentation?.Invoke(pointers, -snapshot["orbit-wheel"].Value / 120d);
        }
        while (!Full && window.IsOpen && Peek(out var message, window.Handle, 0, 0, 1) != 0)
        {
            Translate(ref message); Dispatch(ref message);
            if (CallbackError.GetValue(window) is Exception error)
            {
                CallbackError.SetValue(window, null);
                throw new InvalidOperationException("WINDOW_CALLBACK", error);
            }
            if (!window.IsOpen) break;
            DrainSnapshot();
        }
        if (!Full && window.IsOpen) DrainSnapshot();
    }

    public void DispatchSentWindowMessages(Engine.Platform.Windows.GameWindow window, DevelopmentFocusRelay relay)
    {
        // PM_NOREMOVE also dispatches sent messages. The relay acknowledges
        // those while deferring focus effects as FIFO markers behind earlier
        // queued input. Never skip past the first posted input or marker.
        if (DevelopmentWindowHandoff.IsForeground(window.Handle)) relay.Quiesce();
        int present = Peek(out var next, window.Handle, 0, 0, 0);
        relay.ThrowIfFailed();
        if (relay.Quiesced || present == 0) return;
        if (next.Id == relay.Marker || next.Id is >= 0x00ff and <= 0x0109 or >= 0x0200 and <= 0x020e or >= 0x0240 and <= 0x024f)
        { relay.Quiesce(); return; }
        if (Peek(out var message, window.Handle, 0, 0, 1) != 0)
        { Translate(ref message); Dispatch(ref message); }
        relay.ThrowIfFailed();
        if (CallbackError.GetValue(window) is Exception error)
        {
            CallbackError.SetValue(window, null);
            throw new InvalidOperationException("WINDOW_CALLBACK", error);
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window; public uint Id; public nuint WParam; public nint LParam;
        public uint Time; public int X, Y; public uint Private;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern int Peek(out Message message, nint window, uint min, uint max, uint remove);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "TranslateMessage")]
    private static extern int Translate(ref Message message);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint Dispatch(ref Message message);
}
internal sealed class DevelopmentShaderInputDiagnostics
{
    private readonly Dictionary<string, (string Message, long Tick, long Count)> rejections = new(StringComparer.Ordinal);

    public void Record(long tick, Engine.Rendering.RenderContractException error)
        => rejections[error.Code] = (error.Message, tick, rejections.GetValueOrDefault(error.Code).Count + 1);

    public void Write(System.Text.Json.Utf8JsonWriter writer)
    {
        if (rejections.Count == 0) return;
        writer.WriteStartArray("shaderInputRejections");
        foreach (var (code, rejection) in rejections)
        {
            writer.WriteStartObject();
            writer.WriteString("code", code);
            writer.WriteString("message", rejection.Message);
            writer.WriteNumber("tick", rejection.Tick);
            writer.WriteNumber("count", rejection.Count);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    public static void WriteMaterialPrograms(System.Text.Json.Utf8JsonWriter writer,
        (string Id, string[] MaterialIds, string[] FrameMaterialIds)[] programs)
    {
        writer.WriteStartArray("materialPrograms");
        foreach (var program in programs)
        {
            writer.WriteStartObject();
            writer.WriteString("id", program.Id);
            WriteIds("materialIds", program.MaterialIds);
            WriteIds("frameMaterialIds", program.FrameMaterialIds);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("unusedMaterialPrograms");
        foreach (var program in programs)
            if (program.FrameMaterialIds.Length == 0) writer.WriteStringValue(program.Id);
        writer.WriteEndArray();

        void WriteIds(string key, string[] ids)
        {
            writer.WriteStartArray(key);
            foreach (var id in ids) writer.WriteStringValue(id);
            writer.WriteEndArray();
        }
    }
}
