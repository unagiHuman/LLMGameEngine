using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class LiveReloadPreparationChecks
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    internal static int Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var report = new LiveReloadPreparationCheckReport();
        try
        {
            BoundedAndResident(Path.Combine(directory, "bounded"), report);
            FailureAndAffinity(Path.Combine(directory, "failure"), report);
            CloseActive(Path.Combine(directory, "closing"), report);
            AmbientContext(Path.Combine(directory, "ambient"), report);
            GenericFactory(Path.Combine(directory, "factory"), report);
            var retired = CandidateContexts(Path.Combine(directory, "contexts"), report)
                .Concat(MarkerBeforeConstructor(Path.Combine(directory, "marker"), report)).ToArray();
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            report.LiveRetiredContexts = retired.Count(value => value.IsAlive);
            Check(report, report.LiveRetiredContexts == 0, "candidate-contexts-unloaded",
                "Taken, superseded-ready and closing-ready candidates leave only weak audit references while the worker is idle or closed.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Failure = error.ToString(); }
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, LiveReloadPreparationCheckJson.Default.LiveReloadPreparationCheckReport));
        Console.WriteLine($"Live reload preparation: {report.Status}, {report.Checks.Count} checks");
        return report.Status == "passed" ? 0 : 1;
    }

    private static void Check(LiveReloadPreparationCheckReport report, bool success, string name, string detail)
    {
        report.Checks.Add(new(name, success, detail));
        if (!success) throw new InvalidOperationException("VERIFY_LIVE_RELOAD_" + name);
    }

    private static LiveCpuPreparedReload Result(LiveReloadRequest request)
        => new(request, new() { Revision = request.Revision }, null, null);

    private static LiveCpuPreparedReload Ready(LiveReloadPreparation preparation)
    {
        long end = Stopwatch.GetTimestamp() + checked((long)(Timeout.TotalSeconds * Stopwatch.Frequency));
        while (Stopwatch.GetTimestamp() < end)
        {
            if (preparation.TryTakeReady(out var result)) return result!;
            if (preparation.Inspect().Closed) throw new InvalidOperationException("VERIFY_LIVE_RELOAD_WORKER_CLOSED");
            Thread.Sleep(1);
        }
        throw new TimeoutException("VERIFY_LIVE_RELOAD_READY");
    }

    private static void Await(ManualResetEventSlim signal)
    { if (!signal.Wait(Timeout)) throw new TimeoutException("VERIFY_LIVE_RELOAD_SIGNAL"); }

    private static void BoundedAndResident(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory);
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        int callbacks = 0, maximumConcurrent = 0, concurrent = 0; ShaderDevelopmentCooker? firstCooker = null;
        bool sameCooker = true; int authoringThread = 0;
        using var preparation = new LiveReloadPreparation(directory, Path.Combine(directory, "cook"), null, (cooker, request) =>
        {
            int running = Interlocked.Increment(ref concurrent); maximumConcurrent = Math.Max(maximumConcurrent, running);
            authoringThread = Environment.CurrentManagedThreadId;
            if (firstCooker is null) firstCooker = cooker;
            else sameCooker &= ReferenceEquals(firstCooker, cooker);
            Interlocked.Increment(ref callbacks);
            try { if (request.Revision == 1) { entered.Set(); Await(release); } return Result(request); }
            finally { Interlocked.Decrement(ref concurrent); }
        });
        try
        {
            preparation.Request(new("same-source", 0, 1)); Await(entered);
            for (int revision = 2; revision <= 256; revision++) preparation.Request(new("same-source", 0, revision));
            var blocked = preparation.Inspect();
            Check(report, blocked.Active && blocked.Pending && !blocked.Ready && blocked.Requests == 256
                && blocked.SupersededRequests == 254 && blocked.MaximumPendingRequests == 1,
                "active-plus-latest-one", "A blocked callback leaves one pending scalar request after 255 replacements; Main never waits for its callback.");
            release.Set(); using var last = Ready(preparation);
            Check(report, last.Request.Revision == 256 && callbacks == 2 && maximumConcurrent == 1
                && preparation.Inspect().DiscardedResults == 1,
                "obsolete-active-discarded", "The old active result is discarded and only the newest pending request is prepared and published.");
            preparation.Request(new("same-source", 1, 257, ForceGeneration: 1)); using var forced = Ready(preparation);
            Check(report, forced.Request.Revision == 257 && forced.Request.ForceGeneration == 1 && callbacks == 3
                && sameCooker && authoringThread != Environment.CurrentManagedThreadId,
                "same-source-force-resident-cooker", "A same-fingerprint force prepares a fresh result on the same dedicated thread and cooker.");
            var before = preparation.Inspect();
            Check(report, before.Completed == 3 && before.Taken == 2 && before.CookCount == 0 && before.CompilerStarts == 0,
                "cpu-only-no-tool-start", "The scheduling fixture creates no GPU owner and starts no shader compiler.");
        }
        finally { release.Set(); preparation.Dispose(); firstCooker = null; }
        Closed(preparation, report, "bounded");
    }

    private static void FailureAndAffinity(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory);
        using var preparation = new LiveReloadPreparation(directory, Path.Combine(directory, "cook"), null,
            (_, request) => request.Revision == 1 ? throw new InvalidOperationException("fixture-failure") : Result(request));
        preparation.Request(new("source", 0, 1)); using var failed = Ready(preparation);
        Check(report, failed.Candidate is null && failed.Record.Failure?.Contains("fixture-failure", StringComparison.Ordinal) == true,
            "callback-failure-private", "A callback exception publishes string diagnostics without retaining an exception or changing an accepted module.");
        preparation.Request(new("source", 0, 2)); using var recovered = Ready(preparation);
        Check(report, recovered.Record.Failure is null && preparation.Inspect().Errors == 1,
            "callback-failure-continues", "The same worker remains usable after a rejected preparation.");
        string? affinityFailure = null;
        var outsider = new Thread(() =>
        {
            try { preparation.Request(new("source", 0, 3)); }
            catch (InvalidOperationException error) { affinityFailure = error.Message; }
        }); outsider.Start(); if (!outsider.Join(Timeout)) throw new TimeoutException("VERIFY_LIVE_RELOAD_AFFINITY_JOIN");
        Check(report, affinityFailure == "LIVE_RELOAD_MAIN_AFFINITY", "main-affinity",
            "An unrelated thread cannot submit, take or close the authoring service.");
        preparation.Dispose(); bool rejected = false;
        try { preparation.Request(new("source", 0, 4)); } catch (ObjectDisposedException) { rejected = true; }
        Check(report, rejected, "closed-request-rejected", "Close rejects future requests and does not resurrect a cooker or candidate.");
        Closed(preparation, report, "failure");
    }

    private static void CloseActive(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory);
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        bool callbackFinished = false;
        using var preparation = new LiveReloadPreparation(directory, Path.Combine(directory, "cook"), null, (_, request) =>
        { entered.Set(); Await(release); callbackFinished = true; return Result(request); });
        preparation.Request(new("source", 0, 1)); Await(entered); preparation.Request(new("newer-source", 0, 2));
        var releaser = new Thread(() => { Thread.Sleep(20); release.Set(); }); releaser.Start();
        try { preparation.Dispose(); }
        finally { release.Set(); if (!releaser.Join(Timeout)) throw new TimeoutException("VERIFY_LIVE_RELOAD_RELEASE_JOIN"); }
        var closed = preparation.Inspect();
        Check(report, callbackFinished && closed.Started == 1 && closed.Completed == 1 && closed.DiscardedResults == 1 && closed.Taken == 0,
            "close-waits-active-discards-pending", "Close waits for the current private callback, disposes its result, and never starts the newer pending request.");
        Closed(preparation, report, "closing");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PlaceAmbient(AsyncLocal<object?> ambient)
    { var value = new object(); ambient.Value = value; return new(value); }

    private static void AmbientContext(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory); var ambient = new AsyncLocal<object?>(); var weak = PlaceAmbient(ambient);
        bool inherited = true;
        using var preparation = new LiveReloadPreparation(directory, Path.Combine(directory, "cook"), null, (_, request) =>
        { inherited = ambient.Value is not null; return Result(request); });
        ambient.Value = null; preparation.Request(new("source", 0, 1)); using var value = Ready(preparation);
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        Check(report, !inherited && !weak.IsAlive && !ExecutionContext.IsFlowSuppressed(), "ambient-context-not-retained",
            "The dedicated worker does not inherit a caller AsyncLocal value, and constructor restores caller context flow.");
        preparation.Dispose(); Closed(preparation, report, "ambient");
    }

    private static void GenericFactory(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory); int thread = 0; var ambient = new AsyncLocal<object?> { Value = new object() };
        bool inherited = true;
        Func<CancellationToken, PreparedRendererDeclarationRequest[]> factory = _ =>
        { thread = Environment.CurrentManagedThreadId; inherited = ambient.Value is not null; throw new InvalidOperationException("fixture-before-device"); };
        using (var set = new PreparedRendererSet(1, factory))
        {
            set.Completion.WaitAsync(Timeout).GetAwaiter().GetResult(); var observation = set.Inspect();
            Check(report, observation.Stage == PreparedRendererSetStage.Failed && observation.Finished
                && observation.Setups.Length == 0 && observation.Retirements.Length == 0 && thread != Environment.CurrentManagedThreadId && !inherited,
                "generic-factory-no-device-cleanup", "The descriptor factory executes off Main without ambient context; failure before device creation completes and releases its global lease.");
        }
        ambient.Value = null;
        using var entered = new ManualResetEventSlim();
        Func<CancellationToken, PreparedRendererDeclarationRequest[]> cancelFactory = cancellation =>
        { entered.Set(); if (!cancellation.WaitHandle.WaitOne(Timeout)) throw new TimeoutException("fixture-cancel"); cancellation.ThrowIfCancellationRequested(); return []; };
        using var canceled = new PreparedRendererSet(1, cancelFactory); Await(entered);
        bool busy = false;
        try { using var competing = new PreparedRendererSet(1, factory); }
        catch (RenderContractException error) when (error.Code == "RENDER_BACKGROUND_BUSY") { busy = true; }
        Check(report, busy, "generic-factory-one-gpu-lease", "The descriptor route shares the existing bounded preparation lease with saved-package requests.");
        canceled.Dispose(); canceled.Completion.WaitAsync(Timeout).GetAwaiter().GetResult();
        Check(report, canceled.Inspect().Stage == PreparedRendererSetStage.Canceled && canceled.Inspect().Setups.Length == 0,
            "generic-factory-cancellation", "Cancellation completes before any descriptor/device is created and retains no factory callback.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CandidateContexts(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory); string source = Path.Combine(directory, "Module.cs");
        File.WriteAllText(source, """
            using Engine.Rendering;
            using Engine.Rendering.Vulkan;
            using Engine.Rendering.Live;
            public sealed class BackgroundFixture : IRenderLiveBackgroundModule {
                private readonly string identity;
                public BackgroundFixture(string identity) { this.identity = identity; }
                public string SceneId => identity;
                public RenderSceneFrame Frame(float elapsed) => throw new System.InvalidOperationException("unused");
                public RenderColor Compose(RenderAuthoringComposer composer) => throw new System.InvalidOperationException("unused");
            }
            """);
        using var compiler = new RenderLiveCompiler([source], "BackgroundFixture"); var retired = new List<WeakReference>();
        using var preparation = new LiveReloadPreparation(directory, Path.Combine(directory, "cook"), null, (_, request) =>
        {
            var compilation = compiler.Compile("fixture-" + request.Revision, requireBackgroundHandoff: true);
            if (!compilation.Succeeded) throw new InvalidOperationException(string.Join(";", compilation.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            return new(request, new() { Revision = request.Revision, EmitReused = compilation.EmitReused }, compilation.Candidate, null);
        });
        preparation.Request(new("same-source", 0, 1));
        using (var first = Ready(preparation))
        {
            var candidate = first.TakeCandidate(); retired.Add(candidate.LoadContextWeakReference);
            Check(report, candidate.Instance is IRenderLiveBackgroundModule && candidate.Instance.SceneId == "fixture-1" && first.Candidate is null,
                "candidate-exclusive-take", "Main takes the explicitly marked candidate; disposing the CPU result no longer owns or unloads it.");
            first.Dispose(); Check(report, !candidate.IsDisposed, "taken-candidate-remains-owned", "Result cleanup preserves a transferred candidate.");
            candidate.Dispose();
        }
        preparation.Request(new("same-source", 0, 2, 1));
        if (!SpinWait.SpinUntil(() => preparation.Inspect().Ready, Timeout)) throw new TimeoutException("VERIFY_LIVE_RELOAD_REPLACED_READY");
        preparation.Request(new("same-source", 0, 3, 2));
        using (var third = Ready(preparation))
        {
            Check(report, third.Record.EmitReused && compiler.EmitCount == 1,
                "same-source-fresh-alc-cached-emit", "Forced preparations reuse emission while constructing distinct private candidates.");
            retired.Add(third.Candidate!.LoadContextWeakReference); third.Dispose();
        }
        retired.AddRange(preparation.TakeRetiredContexts());
        preparation.Request(new("same-source", 0, 4, 3));
        if (!SpinWait.SpinUntil(() => preparation.Inspect().Ready, Timeout)) throw new TimeoutException("VERIFY_LIVE_RELOAD_CLOSING_READY");
        preparation.Dispose(); retired.AddRange(preparation.TakeRetiredContexts());
        Check(report, retired.Count == 4 && preparation.Inspect().DiscardedResults == 2 && preparation.Inspect().DroppedRetiredContexts == 0,
            "discard-and-close-weak-audit", "The replaced-ready and closing-ready candidates are unloaded and their weak contexts are drained exactly once.");
        Closed(preparation, report, "contexts"); return retired.ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] MarkerBeforeConstructor(string directory, LiveReloadPreparationCheckReport report)
    {
        Directory.CreateDirectory(directory); string source = Path.Combine(directory, "Module.cs");
        string sentinel = Path.Combine(directory, "constructor-thread.txt"), literal = sentinel.Replace("\"", "\"\"");
        File.WriteAllText(source, $$"""
            using Engine.Rendering;
            using Engine.Rendering.Vulkan;
            using Engine.Rendering.Live;
            public sealed class MainFixture : IRenderLiveModule {
                public MainFixture(string identity) { System.IO.File.WriteAllText(@"{{literal}}", System.Environment.CurrentManagedThreadId.ToString()); }
                public string SceneId => "main-fixture";
                public RenderSceneFrame Frame(float elapsed) => throw new System.InvalidOperationException("unused");
                public RenderColor Compose(RenderAuthoringComposer composer) => throw new System.InvalidOperationException("unused");
            }
            """);
        using var compiler = new RenderLiveCompiler([source], "MainFixture"); var retired = new List<WeakReference>();
        using var preparation = new LiveReloadPreparation(directory, Path.Combine(directory, "cook"), null, (_, request) =>
        {
            var compilation = compiler.Compile("background", requireBackgroundHandoff: true);
            bool main = compilation.Diagnostics.Any(d => d.Code == "LIVE_BACKGROUND_HANDOFF_NOT_DECLARED");
            if (compilation.Candidate is not null) compilation.Candidate.Dispose();
            return new(request, new() { Revision = request.Revision, SourceSha256 = compilation.SourceSha256,
                Diagnostics = compilation.Diagnostics, ContextToAudit = compilation.RejectedLoadContext }, null, null,
                requiresMainAuthoring: main);
        });
        preparation.Request(new("source", 0, 1)); using var result = Ready(preparation);
        Check(report, result.RequiresMainAuthoring && result.Candidate is null && result.RendererRequest is null
            && !File.Exists(sentinel) && result.Record.Diagnostics.Any(d => d.Code == "LIVE_BACKGROUND_HANDOFF_NOT_DECLARED"),
            "unmarked-constructor-never-worker", "The marker is checked before constructor invocation, so an unmarked module performs no authoring side effect on the worker.");
        if (result.Record.ContextToAudit is { } context) retired.Add(context);
        var main = compiler.Compile("main");
        Check(report, main.Succeeded && main.EmitReused && main.SourceSha256 == result.Record.SourceSha256
            && File.ReadAllText(sentinel) == Environment.CurrentManagedThreadId.ToString() && compiler.EmitCount == 1,
            "unmarked-explicit-main-retry", "An explicit legacy retry runs its constructor on Main using the already compiled emission.");
        if (main.Candidate is { } candidate) { retired.Add(candidate.LoadContextWeakReference); candidate.Dispose(); }
        preparation.Dispose(); Closed(preparation, report, "marker"); return retired.ToArray();
    }

    private static void Closed(LiveReloadPreparation preparation, LiveReloadPreparationCheckReport report, string prefix)
    {
        var observation = preparation.Inspect(); report.Observations.Add(observation);
        Check(report, observation.Closed && observation.Closing && !observation.Active && !observation.Pending
            && !observation.Ready && preparation.Completion.IsCompletedSuccessfully,
            prefix + "-closed-joined", "Close joins worker execution and cooker cleanup; only scalar observations and weak audits remain.");
    }
}

internal sealed record LiveReloadPreparationCheck(string Name, bool Passed, string Detail);
internal sealed class LiveReloadPreparationCheckReport
{
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public int LiveRetiredContexts { get; set; }
    public List<LiveReloadPreparationCheck> Checks { get; set; } = [];
    public List<LiveReloadPreparationObservation> Observations { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveReloadPreparationCheckReport))]
internal sealed partial class LiveReloadPreparationCheckJson : JsonSerializerContext;
