using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum DynamicGiCaptureStage { Idle, Capturing, Ready, Failed, Canceled, Disposed }

/// <summary>Lightweight scheduling evidence. Ready means complete, not that the live Source has remained unchanged.</summary>
public sealed record DynamicGiCaptureObservation(DynamicGiCaptureStage Stage, string? Code, bool Dirty,
    long CurrentSourceRevision, long CapturedSourceRevision, long PublishedSourceRevision,
    long StartedGenerations, long PublishedGenerations, long CoalescedSources,
    DynamicGiPublicationReceipt? LastPublication, DynamicProbeBackgroundObservation? Capture)
{
    public long ReservedStagingPayloadBytes { get; init; }
    public DynamicProbeBackgroundObservation? LastCapture { get; init; }
    public DynamicProbeCaptureContextObservation? CaptureContext { get; init; }
}

/// <summary>
/// A complete pair and its actual frozen Source. RequireCurrent must be called before preparing and immediately
/// before publishing an external candidate. Acceptance or rejection invalidates this scheduling proof.
/// </summary>
public sealed class DynamicGiCaptureGeneration
{
    private readonly DynamicGiCaptureScheduler scheduler;
    public DynamicProbeUpdateResult Result { get; }
    public DynamicGiSource CapturedSource { get; }
    public long StartedTick { get; }
    internal DynamicGiCaptureGeneration(DynamicGiCaptureScheduler scheduler, DynamicProbeUpdateResult result,
        DynamicGiSource capturedSource, long startedTick)
    { this.scheduler = scheduler; Result = result; CapturedSource = capturedSource; StartedTick = startedTick; }

    /// <summary>Check this current Ready owner against the scheduler's latest immutable Source and policy; no GPU work.</summary>
    public DynamicGiPublicationReceipt RequireCurrent(long currentClock) => scheduler.RequireCurrent(this, currentClock);
}

/// <summary>
/// One execution owner, one active capture and one latest Source. No display Session or renderer is created here.
/// Complete generations are leased for an external staged Asset transaction; only its successful publication
/// should be acknowledged with AcceptReady. Advance and Cancel never join a worker.
/// </summary>
public sealed class DynamicGiCaptureScheduler : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly StaticSpecularProbeCaptureOptions recipe;
    private readonly StaticProbePairBakeBudget budget;
    private readonly long maximumStaging;
    private readonly DynamicProbeFrameBudget slice;
    private readonly DynamicGiUpdatePolicy policy;
    private readonly RenderBackgroundOptions background;
    private readonly DynamicProbeCaptureContext? captureContext;
    private DynamicGiSource? latest, active;
    private DynamicProbeBackgroundUpdate? capture;
    private DynamicGiCaptureGeneration? ready;
    private DynamicProbeBackgroundObservation? lastCapture;
    private DynamicGiPublicationReceipt? lastPublication;
    private Task finalCleanup = Task.CompletedTask;
    private string publishedHash = "", blockedHash = "";
    private string? code;
    private long clock = -1, startedTick = -1, starts, publications, coalesced, publishedRevision;
    private bool canceled, disposed;
    private DynamicGiCaptureStage stage;

    public DynamicGiSource? CurrentSource { get { Own(); return latest; } }
    /// <summary>After Cancel/Dispose, includes actual private capture GPU cleanup. This scheduler does not own external candidates.</summary>
    public Task Completion => Task.WhenAll(finalCleanup, capture?.Completion ?? Task.CompletedTask,
        canceled || disposed ? captureContext?.Completion ?? Task.CompletedTask : Task.CompletedTask);

    public DynamicGiCaptureScheduler(StaticSpecularProbeCaptureOptions recipe, StaticProbePairBakeBudget bakeBudget,
        long maximumStagingPayloadBytes, DynamicProbeFrameBudget workerSlice, DynamicGiUpdatePolicy? policy = null,
        RenderBackgroundOptions? options = null, DynamicProbeCaptureContext? captureContext = null)
    {
        ArgumentNullException.ThrowIfNull(recipe); ArgumentNullException.ThrowIfNull(bakeBudget);
        ArgumentNullException.ThrowIfNull(workerSlice);
        this.policy = policy ?? new(); this.policy.Validate(); background = options ?? new(); background.Validate();
        workerSlice.Validate();
        if (workerSlice.MaximumCaptureFaces == 0 || workerSlice.MaximumConvolutionTexels == 0 || workerSlice.MaximumVisibilityTexels == 0
            || workerSlice.MaximumSetupOperations == 0 || workerSlice.MaximumFinalizationOperations == 0)
            throw new RenderContractException("DYNAMIC_PROBE_BACKGROUND_PROGRESS_BUDGET");
        StaticProbePairBakePlanning.Estimate(recipe).RequireWithin(bakeBudget);
        if (maximumStagingPayloadBytes is < 0 or > DynamicProbeUpdateJob.MaximumStagingPayloadBytes)
            throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        this.recipe = recipe with { }; budget = bakeBudget; maximumStaging = maximumStagingPayloadBytes;
        slice = workerSlice with { }; background = background with { };
        this.captureContext = captureContext; captureContext?.AttachScheduler(this);
    }

    /// <summary>The complete validated hash decides dirty state; identical notifications do not erase pending work.</summary>
    public bool ObserveSource(DynamicGiSource source)
    {
        Own(); RequireActive(); ArgumentNullException.ThrowIfNull(source);
        if (source.Recipe != recipe)
        { CancelCore("DYNAMIC_GI_RECIPE_CHANGED"); throw new RenderContractException("DYNAMIC_GI_RECIPE_CHANGED"); }
        if (latest is not null)
        {
            try { latest.RequireCompatible(source); }
            catch (RenderContractException error) { CancelCore(error.Code); throw; }
            if (source.Revision < latest.Revision || source.Revision == latest.Revision && source.SourceInputSha256 != latest.SourceInputSha256)
                throw new RenderContractException("DYNAMIC_GI_SOURCE_REVISION");
        }
        long reservation = active?.Reservation ?? source.Reservation;
        if (checked(reservation + (active is not null && !ReferenceEquals(source, active) ? source.SourcePayloadBytes : 0)) > maximumStaging)
            throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        bool changed = latest is null || source.SourceInputSha256 != latest.SourceInputSha256;
        if (active is not null && changed && latest is not null && latest.SourceInputSha256 != active.SourceInputSha256) coalesced++;
        latest = source;
        if (changed)
        {
            blockedHash = ""; code = null;
            if (stage == DynamicGiCaptureStage.Failed) stage = DynamicGiCaptureStage.Idle;
        }
        return Dirty;
    }

    public DynamicGiCaptureObservation Advance(long updateClock)
    {
        Own(); ObjectDisposedException.ThrowIf(disposed, this); UseClock(updateClock);
        if (canceled || ready is not null) return Inspect();
        try
        {
            if (capture is not null)
            {
                if (!capture.Completion.IsCompleted) return Inspect();
                var completed = capture; lastCapture = completed.Inspect();
                try
                {
                    if (!completed.Completed) throw new RenderContractException(lastCapture.Code ?? "DYNAMIC_PROBE_INCOMPLETE");
                    var result = completed.Complete();
                    if (result.SourceInputSha256 != active!.SourceInputSha256 || result.Probe.SpecularOptions != recipe
                        || result.SourceBinding != active.Input.Source.Binding)
                        throw new RenderContractException("DYNAMIC_PROBE_SOURCE_IDENTITY");
                    _ = DynamicGiPublicationReceipt.Require(active, latest!, startedTick, clock, policy);
                    ready = new(this, result, active, startedTick); stage = DynamicGiCaptureStage.Ready; code = null;
                }
                finally { completed.Dispose(); capture = null; }
                return Inspect();
            }
            if (Dirty && latest!.SourceInputSha256 != blockedHash
                && (startedTick < 0 || clock - startedTick >= policy.MinimumIntervalTicks))
            {
                active = latest;
                var prepared = active.Prepare(budget, maximumStaging);
                capture = new(prepared, slice, background, captureContext, this); startedTick = clock; starts++;
                stage = DynamicGiCaptureStage.Capturing; code = null;
            }
        }
        catch (RenderContractException error) when (error.Code == "RENDER_BACKGROUND_BUSY")
        { active = null; code = error.Code; /* Pending Source remains eligible after the external lane is released. */ }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        {
            Fail(error is RenderContractException contract ? contract.Code : error.GetType().Name);
            ready = null; if (capture is null) active = null;
        }
        return Inspect();
    }

    public bool TryGetReady(out DynamicGiCaptureGeneration? generation)
    { Own(); RequireActive(); generation = ready; return generation is not null; }

    internal DynamicGiPublicationReceipt RequireCurrent(DynamicGiCaptureGeneration generation, long currentClock)
    {
        Own(); RequireActive(); UseClock(currentClock);
        if (!ReferenceEquals(ready, generation) || latest is null)
            throw new RenderContractException("DYNAMIC_GI_CAPTURE_GENERATION_STALE");
        return DynamicGiPublicationReceipt.Require(generation.CapturedSource, latest, generation.StartedTick, clock, policy);
    }

    /// <summary>Acknowledge successful external publication. Revalidates current Source before changing the published hash.</summary>
    public DynamicGiPublicationReceipt AcceptReady(long currentClock)
    {
        Own(); RequireActive(); UseClock(currentClock);
        var completed = ready ?? throw new RenderContractException("DYNAMIC_PROBE_INCOMPLETE");
        var receipt = RequireCurrent(completed, clock);
        publishedHash = completed.CapturedSource.SourceInputSha256; publishedRevision = completed.CapturedSource.Revision;
        publications++; lastPublication = receipt; ready = null; active = null; blockedHash = ""; code = null;
        stage = DynamicGiCaptureStage.Idle; return receipt;
    }

    /// <summary>Discard an unaccepted complete generation. Explicit retry permits another capture of the latest Source.</summary>
    public void RejectReady(string rejectionCode, bool retryLatest = true)
    {
        Own(); RequireActive();
        if (ready is null) throw new RenderContractException("DYNAMIC_PROBE_INCOMPLETE");
        if (string.IsNullOrWhiteSpace(rejectionCode) || rejectionCode.Length > 128 || rejectionCode.Any(char.IsControl))
            throw new RenderContractException("DYNAMIC_GI_REJECTION_CODE");
        ready = null; active = null; code = rejectionCode;
        blockedHash = retryLatest ? "" : latest?.SourceInputSha256 ?? "";
        stage = retryLatest ? DynamicGiCaptureStage.Idle : DynamicGiCaptureStage.Failed;
    }

    public void Retry()
    { Own(); RequireActive(); blockedHash = ""; code = null; if (stage == DynamicGiCaptureStage.Failed) stage = DynamicGiCaptureStage.Idle; }

    public DynamicGiCaptureObservation Inspect()
    {
        Own();
        if (capture?.Completion.IsCompleted == true) lastCapture = capture.Inspect();
        return new(stage, code, Dirty, latest?.Revision ?? 0, active?.Revision ?? 0, publishedRevision,
            starts, publications, coalesced, lastPublication, capture?.Inspect() ?? lastCapture)
        {
            LastCapture = lastCapture,
            CaptureContext = captureContext?.Inspect(),
            ReservedStagingPayloadBytes = active is null ? latest?.SourcePayloadBytes ?? 0
                : active.Reservation + (latest is not null && !ReferenceEquals(latest, active) ? latest.SourcePayloadBytes : 0)
        };
    }

    public void Cancel() { Own(); if (!canceled && !disposed) CancelCore("DYNAMIC_GI_CANCELED"); }
    private void CancelCore(string reason)
    {
        canceled = true; var canceledCapture = capture; canceledCapture?.Dispose();
        captureContext?.Dispose();
        var cleanup = Task.WhenAll(finalCleanup, canceledCapture?.Completion ?? Task.CompletedTask, captureContext?.Completion ?? Task.CompletedTask);
        capture = null; ready = null; active = latest = null;
        finalCleanup = cleanup.ContinueWith(completed =>
        {
            if (canceledCapture is not null) Volatile.Write(ref lastCapture, canceledCapture.Inspect());
            completed.GetAwaiter().GetResult();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        stage = DynamicGiCaptureStage.Canceled; code = reason;
    }
    public void Dispose()
    { Own(); if (disposed) return; Cancel(); disposed = true; stage = DynamicGiCaptureStage.Disposed; }

    private bool Dirty => latest is not null && latest.SourceInputSha256 != publishedHash;
    private void Fail(string reason)
    {
        code = reason; blockedHash = active?.SourceInputSha256 ?? latest?.SourceInputSha256 ?? "";
        stage = latest is not null && latest.SourceInputSha256 != blockedHash ? DynamicGiCaptureStage.Idle : DynamicGiCaptureStage.Failed;
    }
    private void UseClock(long value)
    { if (value < 0 || value < clock) throw new RenderContractException("DYNAMIC_GI_CLOCK"); clock = value; }
    private void RequireActive()
    { ObjectDisposedException.ThrowIf(disposed, this); if (canceled) throw new RenderContractException("DYNAMIC_GI_CANCELED"); }
    private void Own()
    { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
}
