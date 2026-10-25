using System.Diagnostics;
using System.Runtime.CompilerServices;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal sealed record LiveReloadRequest(string Fingerprint, float Elapsed, long Revision, long ForceGeneration = 0);

/// <summary>A private CPU candidate. The worker owns it until TryTakeReady, then Main exclusively
/// owns it until TakeCandidate or Dispose. The callback must dispose partial candidates if it throws.</summary>
internal sealed class LiveCpuPreparedReload : IDisposable
{
    private RenderLiveCandidate? candidate;
    private bool disposed;

    internal LiveCpuPreparedReload(LiveReloadRequest request, LiveReloadRecord record,
        RenderLiveCandidate? candidate, PreparedRendererDeclarationRequest? rendererRequest,
        bool requiresMainAuthoring = false, LiveDeclarationSnapshot? declarationSnapshot = null)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(record);
        Request = request; Record = record; this.candidate = candidate;
        RendererRequest = rendererRequest; RequiresMainAuthoring = requiresMainAuthoring;
        DeclarationSnapshot = declarationSnapshot;
    }

    internal LiveReloadRequest Request { get; }
    internal LiveReloadRecord Record { get; }
    internal PreparedRendererDeclarationRequest? RendererRequest { get; private set; }
    internal LiveDeclarationSnapshot? DeclarationSnapshot { get; private set; }
    internal RenderLiveCandidate? Candidate => candidate;
    internal bool RequiresMainAuthoring { get; }

    internal RenderLiveCandidate TakeCandidate()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var taken = candidate ?? throw new InvalidOperationException("LIVE_RELOAD_CANDIDATE_UNAVAILABLE");
        candidate = null; return taken;
    }

    internal void ReturnCandidate(RenderLiveCandidate returned)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(returned);
        if (candidate is not null) throw new InvalidOperationException("LIVE_RELOAD_CANDIDATE_ALREADY_OWNED");
        candidate = returned;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; RendererRequest = null; DeclarationSnapshot = null;
        var retiring = candidate; candidate = null;
        if (retiring is null) return;
        Record.ContextToAudit ??= retiring.LoadContextWeakReference;
        retiring.Dispose();
    }
}

internal sealed record LiveReloadPreparationObservation(int MainThreadId, int WorkerThreadId,
    bool Active, bool Pending, bool Ready, bool Closing, bool Closed, long Requests, long Started,
    long Completed, long Taken, long SupersededRequests, long DiscardedResults, long Errors,
    long PreparationTicks, long MaximumPreparationTicks, int RetiredContexts, long DroppedRetiredContexts,
    int CookCount, int CompilerStarts, int PersistentCacheHits, string? LastError,
    int MaximumActiveRequests = 1, int MaximumPendingRequests = 1, int MaximumReadyResults = 1,
    long ClockFrequency = 0)
{
    public LiveCompilerWarmupObservation? CompilerWarmup { get; init; }
}

internal sealed record LiveCompilerWarmupObservation(bool Started, bool Completed, bool Succeeded,
    double Milliseconds, int Verifications, int CompilerStarts, string? Failure);

/// <summary>A resident CPU preparation worker. It owns its cooker and only publishes one private
/// candidate. New requests replace the latest pending record; stale results are discarded. A ready
/// result pauses further preparation until Main takes it or supersedes it. No GPU owner enters this
/// service. Closing joins the current callback before disposing its cooker; arbitrary module code
/// cannot be interrupted safely, so the callback must finish and clean up its partial candidates.</summary>
internal sealed class LiveReloadPreparation : IDisposable
{
    private const int MaximumRetiredContexts = 64;
    private readonly object gate = new();
    private readonly int mainThreadId = Environment.CurrentManagedThreadId;
    private readonly string root, output, persistentCache;
    private readonly ShaderCookReflectionEncoding reflectionEncoding;
    private readonly bool prepareCompilerWhileIdle;
    private LiveCompilerWarmupObservation? compilerWarmup;
    private ShaderCookCacheSnapshot? reuseCache;
    private readonly Thread worker;
    private readonly List<WeakReference> retired = [];
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Func<ShaderDevelopmentCooker, LiveReloadRequest, LiveCpuPreparedReload>? prepare;
    private LiveReloadRequest? pending;
    private LiveCpuPreparedReload? ready;
    private bool active, closing, closed;
    private int workerThreadId, cookCount, compilerStarts, persistentCacheHits;
    private long requests, started, completed, taken, supersededRequests, discardedResults, errors;
    private long preparationTicks, maximumPreparationTicks, droppedRetiredContexts;
    private string? lastError;

    internal LiveReloadPreparation(string root, string outputDirectory, string? persistentCacheDirectory,
        Func<ShaderDevelopmentCooker, LiveReloadRequest, LiveCpuPreparedReload> prepare,
        ShaderCookCacheSnapshot? initialCache = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson,
        bool prepareCompilerWhileIdle = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root); ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentNullException.ThrowIfNull(prepare);
        this.root = Path.GetFullPath(root); output = Path.GetFullPath(outputDirectory);
        persistentCache = persistentCacheDirectory is null ? "" : Path.GetFullPath(persistentCacheDirectory);
        this.prepare = prepare;
        if (!Enum.IsDefined(reflectionEncoding)) throw new ArgumentOutOfRangeException(nameof(reflectionEncoding));
        this.reflectionEncoding = reflectionEncoding; reuseCache = initialCache;
        this.prepareCompilerWhileIdle = prepareCompilerWhileIdle;
        worker = new Thread(Work) { IsBackground = true, Name = "Live reload CPU preparation", Priority = ThreadPriority.BelowNormal };
        if (ExecutionContext.IsFlowSuppressed()) worker.Start();
        else { using (ExecutionContext.SuppressFlow()) worker.Start(); }
    }

    internal Task Completion => completion.Task;

    internal void Request(LiveReloadRequest request)
    {
        AssertMain(); ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Fingerprint);
        if (!float.IsFinite(request.Elapsed) || request.Revision <= 0 || request.ForceGeneration < 0)
            throw new ArgumentException("LIVE_RELOAD_REQUEST_VALUES", nameof(request));
        LiveCpuPreparedReload? stale;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closing || closed, this);
            requests++; if (pending is not null) supersededRequests++;
            pending = request; stale = ready; ready = null;
            // Stale ready data is retired before the worker can construct the next candidate.
            if (stale is not null) DiscardUnderLock(stale);
            Monitor.PulseAll(gate);
        }
    }

    internal bool TryTakeReady(out LiveCpuPreparedReload? result)
    {
        AssertMain();
        lock (gate)
        {
            result = ready; if (result is null) return false;
            ready = null; taken++; Monitor.PulseAll(gate); return true;
        }
    }

    internal WeakReference[] TakeRetiredContexts()
    {
        AssertMain(); lock (gate) { var contexts = retired.ToArray(); retired.Clear(); return contexts; }
    }

    internal LiveReloadPreparationObservation Inspect()
    {
        AssertMain(); lock (gate) return new(mainThreadId, workerThreadId, active, pending is not null,
            ready is not null, closing, closed, requests, started, completed, taken, supersededRequests,
            discardedResults, errors, preparationTicks, maximumPreparationTicks, retired.Count,
            droppedRetiredContexts, cookCount, compilerStarts, persistentCacheHits, lastError,
            ClockFrequency: Stopwatch.Frequency) { CompilerWarmup = compilerWarmup };
    }

    private void Work()
    {
        ShaderDevelopmentCooker? cooker = null;
        try
        {
            lock (gate) workerThreadId = Environment.CurrentManagedThreadId;
            cooker = new(root, output, persistentCache.Length == 0 ? null : persistentCache, reflectionEncoding);
            if (prepareCompilerWhileIdle)
            {
                bool beginWarmup;
                lock (gate)
                {
                    beginWarmup = !closing && pending is null;
                    if (beginWarmup) compilerWarmup = new(true, false, false, 0, 0, 0, null);
                }
                if (beginWarmup)
                {
                    var warmupClock = Stopwatch.StartNew(); string? failure = null;
                    int verified = cooker.CompilerVerifications, starts = cooker.CompilerStarts;
                    try { cooker.PrepareCompilerForDevelopment(); }
                    catch (Exception error) { failure = Describe(error); }
                    // Optional prewarm is not a reload failure. Valid disk-only jobs remain
                    // usable with no installed compiler; a real miss retries its normal gate.
                    lock (gate) compilerWarmup = new(true, true, failure is null,
                        warmupClock.Elapsed.TotalMilliseconds, cooker.CompilerVerifications - verified,
                        cooker.CompilerStarts - starts, failure);
                }
            }
            while (true)
            {
                LiveReloadRequest request;
                lock (gate)
                {
                    while (!closing && (pending is null || ready is not null)) Monitor.Wait(gate);
                    if (closing) break;
                    request = pending!; pending = null; active = true; started++;
                }
                PrepareAndPublish(cooker, request);
            }
        }
        catch (Exception error)
        {
            lock (gate) { errors++; lastError = Describe(error); closing = true; pending = null; }
        }
        finally
        {
            try { cooker?.Dispose(); }
            catch (Exception error) { lock (gate) { errors++; lastError = Describe(error); } }
            cooker = null;
            lock (gate)
            {
                if (ready is not null) { DiscardUnderLock(ready); ready = null; }
                prepare = null; reuseCache = null; active = false; closed = true; Monitor.PulseAll(gate);
            }
            completion.TrySetResult();
        }
    }

    // Keeping candidate locals in a separate non-inlined call prevents the resident worker's
    // next Monitor.Wait from retaining a previously handed-off collectible context on its stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PrepareAndPublish(ShaderDevelopmentCooker cooker, LiveReloadRequest request)
    {
        long begin = Stopwatch.GetTimestamp(); LiveCpuPreparedReload? result = null;
        var cpuBegin = cooker.InspectCpuWork();
        try
        {
            cooker.BeginJob();
            if (reuseCache is not null) cooker.RestoreCache(reuseCache);
            result = prepare!(cooker, request);
            if (result is null || result.Request != request)
                throw new InvalidOperationException("LIVE_RELOAD_CALLBACK_REQUEST_MISMATCH");
        }
        catch (Exception error)
        {
            if (result is not null) { lock (gate) DiscardUnderLock(result); result = null; }
            string failure = Describe(error);
            lock (gate) lastError = failure;
            result = new(request, new() { Revision = request.Revision, Failure = failure }, null, null);
        }
        // Only products used in this job become the next bounded seed. Unused old keys
        // cannot consume the next job's 32 slots. No module or GPU handle is retained.
        if (result is { Record.Failure: null }) reuseCache = cooker.ExportCache();
        cooker.BeginJob();
        long elapsed = Stopwatch.GetTimestamp() - begin;
        result.Record.CookCpuBegin = cpuBegin; result.Record.CookCpuReady = cooker.InspectCpuWork();
        lock (gate)
        {
            completed++; preparationTicks += elapsed; maximumPreparationTicks = Math.Max(maximumPreparationTicks, elapsed);
            cookCount = cooker.CookCount; compilerStarts = cooker.CompilerStarts; persistentCacheHits = cooker.PersistentCacheHits;
            if (result.Record.Failure is { } failure) { errors++; lastError = failure.Length <= 4096 ? failure : failure[..4096]; }
            active = false;
            if (closing || pending is not null) DiscardUnderLock(result);
            else ready = result;
            result = null; Monitor.PulseAll(gate);
        }
    }

    private void DiscardUnderLock(LiveCpuPreparedReload result)
    {
        // Only weak audit data outlives an abandoned private candidate.
        var context = result.Record.ContextToAudit ?? result.Candidate?.LoadContextWeakReference;
        try { result.Dispose(); }
        catch (Exception error) { errors++; lastError = Describe(error); }
        discardedResults++;
        if (context is null) return;
        if (retired.Any(existing => ReferenceEquals(existing, context))) return;
        if (retired.Count == MaximumRetiredContexts) { retired.RemoveAt(0); droppedRetiredContexts++; }
        retired.Add(context);
    }

    public void Dispose()
    {
        AssertMain();
        lock (gate)
        {
            closing = true; pending = null;
            if (ready is not null) { DiscardUnderLock(ready); ready = null; }
            Monitor.PulseAll(gate);
        }
        worker.Join();
    }

    private void AssertMain()
    {
        if (Environment.CurrentManagedThreadId != mainThreadId)
            throw new InvalidOperationException("LIVE_RELOAD_MAIN_AFFINITY");
    }
    private static string Describe(Exception error)
    {
        string text = error.GetType().Name + ": " + error.Message;
        return text.Length <= 4096 ? text : text[..4096];
    }
}
