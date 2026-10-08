using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum DynamicGiRuntimeStage { Idle, Capturing, Preparing, Retiring, Failed, Canceled, Disposed }
public sealed record DynamicGiRuntimeObservation(DynamicGiRuntimeStage Stage, string? Code, bool Dirty,
    long CurrentSourceRevision, long CapturedSourceRevision, long PublishedSourceRevision,
    long StartedGenerations, long PublishedGenerations, long CoalescedSources,
    DynamicGiPublicationReceipt? LastPublication, DynamicProbeBackgroundObservation? Capture,
    PreparedPipelineChangeObservation? Candidate)
{
    public long ReservedStagingPayloadBytes { get; init; }
    public DynamicProbeBackgroundObservation? LastCapture { get; init; }
    public PreparedPipelineChangeObservation? LastCandidate { get; init; }
    public DynamicProbeCaptureContextObservation? CaptureContext { get; init; }
}

/// <summary>One owner, one active generation and one latest Source. Advance never waits for a worker; completed generations alone replace GI.</summary>
public sealed class DynamicGiRuntimeController : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly RenderAuthoringJob job;
    private readonly PipelineDevelopmentSession session;
    private readonly StaticSpecularProbeCaptureOptions recipe;
    private readonly StaticProbePairBakeBudget budget;
    private readonly long maximumStaging;
    private readonly DynamicProbeFrameBudget slice;
    private readonly DynamicGiUpdatePolicy policy;
    private readonly RenderBackgroundOptions background;
    private readonly DynamicProbeCaptureContext? captureContext;
    private DynamicGiSource? latest, active;
    private DynamicProbeBackgroundUpdate? capture;
    private DynamicProbeUpdateResult? generation;
    private PreparedDynamicGiUpdate? candidate;
    private DynamicProbeBackgroundObservation? lastCapture;
    private PreparedPipelineChangeObservation? lastCandidate;
    private DynamicGiPublicationReceipt? lastPublication;
    private Task finalCleanup = Task.CompletedTask;
    private string publishedHash, blockedHash = "";
    private string? code;
    private long tick = -1, startedTick = -1, starts, publications, coalesced, publishedRevision;
    private bool canceled, disposed;
    private DynamicGiRuntimeStage stage;
    public StaticProbePipelineAsset Archive { get; private set; }
    /// <summary>After Cancel/Dispose this task includes all private candidate and renderer retirement cleanup.</summary>
    public Task Completion => Task.WhenAll(finalCleanup, capture?.Completion ?? Task.CompletedTask,
        candidate?.PipelineChange.Completion ?? Task.CompletedTask,
        canceled || disposed ? captureContext?.Completion ?? Task.CompletedTask : Task.CompletedTask);
    public DynamicGiRuntimeController(RenderAuthoringJob job, PipelineDevelopmentSession session, StaticProbePipelineAsset archive,
        StaticSpecularProbeCaptureOptions recipe, StaticProbePairBakeBudget bakeBudget, long maximumStagingPayloadBytes,
        DynamicProbeFrameBudget workerSlice, DynamicGiUpdatePolicy? policy = null, RenderBackgroundOptions? backgroundOptions = null,
        DynamicProbeCaptureContext? captureContext = null)
    {
        ArgumentNullException.ThrowIfNull(job); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(recipe); ArgumentNullException.ThrowIfNull(workerSlice);
        this.policy = policy ?? new(); this.policy.Validate(); this.background = backgroundOptions ?? new(); this.background.Validate(); workerSlice.Validate();
        if (workerSlice.MaximumCaptureFaces == 0 || workerSlice.MaximumConvolutionTexels == 0 || workerSlice.MaximumVisibilityTexels == 0
            || workerSlice.MaximumSetupOperations == 0 || workerSlice.MaximumFinalizationOperations == 0)
            throw new RenderContractException("DYNAMIC_PROBE_BACKGROUND_PROGRESS_BUDGET");
        StaticProbePairBakePlanning.Estimate(recipe).RequireWithin(bakeBudget);
        if (maximumStagingPayloadBytes is < 0 or > DynamicProbeUpdateJob.MaximumStagingPayloadBytes)
            throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        var probe = archive.Probes.SingleOrDefault(p => p.DiffuseProbe.Id == recipe.Id) ?? throw new RenderContractException("DYNAMIC_GI_PROBE_OWNER");
        if (probe.SpecularOptions != recipe || probe.SpecularProbe is not { } spec || spec.SpecularCube.Size != recipe.SpecularSize || spec.ParallaxBox != recipe.ParallaxBox
            || probe.DiffuseProbe.Position != recipe.Position || probe.DiffuseProbe.InfluenceRadius != recipe.InfluenceRadius)
            throw new RenderContractException("DYNAMIC_GI_RECIPE_CHANGED");
        this.job = job; this.session = session; Archive = archive; this.recipe = recipe with { }; budget = bakeBudget;
        maximumStaging = maximumStagingPayloadBytes; slice = workerSlice with { }; publishedHash = probe.DiffuseProbe.Provenance.SourceInputSha256;
        this.captureContext = captureContext; captureContext?.AttachScheduler(this);
    }
    /// <summary>Revision is a scheduling hint; the validated complete Source hash determines dirty state. Identical repeated Source never drops pending work.</summary>
    public bool ObserveSource(DynamicGiSource source)
    {
        Own(); RequireActive(); ArgumentNullException.ThrowIfNull(source);
        if (source.Recipe != recipe) { Cancel(); throw new RenderContractException("DYNAMIC_GI_RECIPE_CHANGED"); }
        if (session.Composition?.SceneId != source.Scope.DisplaySceneId) { Cancel(); throw new RenderContractException("DYNAMIC_GI_SCOPE_CHANGED"); }
        if (latest is not null)
        {
            try { latest.RequireCompatible(source); }
            catch (RenderContractException) { Cancel(); throw; }
            if (source.Revision < latest.Revision || source.Revision == latest.Revision && source.SourceInputSha256 != latest.SourceInputSha256)
                throw new RenderContractException("DYNAMIC_GI_SOURCE_REVISION");
        }
        long reservation = active?.Reservation ?? source.Reservation;
        if (checked(reservation + (active is not null && !ReferenceEquals(source, active) ? source.SourcePayloadBytes : 0)) > maximumStaging)
            throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        bool changed = latest is null || source.SourceInputSha256 != latest.SourceInputSha256;
        if (active is not null && changed && latest is not null && latest.SourceInputSha256 != active.SourceInputSha256) coalesced++;
        latest = source;
        if (changed) { blockedHash = ""; code = null; if (stage == DynamicGiRuntimeStage.Failed) stage = DynamicGiRuntimeStage.Idle; }
        return Dirty;
    }
    public DynamicGiRuntimeObservation Advance(long updateTick, RenderSceneFrame display)
    {
        Own(); ObjectDisposedException.ThrowIf(disposed, this); ArgumentNullException.ThrowIfNull(display);
        if (updateTick < 0 || updateTick < tick) throw new RenderContractException("DYNAMIC_GI_CLOCK"); tick = updateTick;
        if (canceled) return Inspect();
        try
        {
            if (capture is not null)
            {
                if (!capture.Completion.IsCompleted) return Inspect();
                lastCapture = capture.Inspect();
                if (capture.Completed) generation = capture.Complete(); else Fail(lastCapture.Code ?? "DYNAMIC_PROBE_INCOMPLETE");
                capture.Dispose(); capture = null;
            }
            if (candidate is not null)
            {
                if (candidate.PipelineChange.Ready)
                {
                    var applied = job.TryCommitDynamicGiUpdate(session, candidate, latest!, tick, display);
                    if (applied.Application.Applied)
                    {
                        Archive = applied.Application.Asset!; lastPublication = applied.Publication; publishedHash = active!.SourceInputSha256;
                        publishedRevision = active.Revision; publications++; code = null;
                    }
                    else Fail(applied.Application.Code ?? "DYNAMIC_GI_PUBLICATION_FAILED");
                    candidate.Dispose(); stage = DynamicGiRuntimeStage.Retiring;
                }
                else if (candidate.PipelineChange.Inspect().Stage is PreparedPipelineChangeStage.Failed or PreparedPipelineChangeStage.Canceled or PreparedPipelineChangeStage.Rejected)
                { Fail(candidate.PipelineChange.Inspect().Code ?? "DYNAMIC_GI_PUBLICATION_FAILED"); candidate.Dispose(); }
                if (!candidate.PipelineChange.Completion.IsCompleted) return Inspect();
                lastCandidate = candidate.PipelineChange.Inspect(); candidate.Dispose(); candidate = null; generation = null; active = null;
                if (lastCandidate.Stage == PreparedPipelineChangeStage.Failed) { code = lastCandidate.Code; stage = DynamicGiRuntimeStage.Failed; }
                else stage = code is null || latest is not null && latest.SourceInputSha256 != blockedHash
                    ? DynamicGiRuntimeStage.Idle : DynamicGiRuntimeStage.Failed;
            }
            if (generation is not null)
            {
                candidate = job.PrepareDynamicGiUpdate(session, session.Revision, Archive, generation, active!, latest!,
                    startedTick, tick, display, policy, background); stage = DynamicGiRuntimeStage.Preparing; return Inspect();
            }
            if (capture is null && candidate is null && active is not null) active = null;
            if (Dirty && latest!.SourceInputSha256 != blockedHash && (startedTick < 0 || tick - startedTick >= policy.MinimumIntervalTicks))
            {
                active = latest; var prepared = active.Prepare(budget, maximumStaging);
                capture = new(prepared, slice, background, captureContext, this); startedTick = tick; starts++; stage = DynamicGiRuntimeStage.Capturing; code = null;
            }
        }
        catch (RenderContractException error) when (error.Code == "RENDER_BACKGROUND_BUSY")
        { code = error.Code; /* Pending work remains; an unrelated background owner may finish on the next Advance. */ }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        { Fail(error is RenderContractException contract ? contract.Code : error.GetType().Name); generation = null; if (capture is null && candidate is null) active = null; }
        return Inspect();
    }
    public DynamicGiRuntimeObservation Inspect()
    {
        Own();
        if (capture?.Completion.IsCompleted == true) lastCapture = capture.Inspect();
        if (candidate?.PipelineChange.Completion.IsCompleted == true) lastCandidate = candidate.PipelineChange.Inspect();
        return new(stage, code, Dirty, latest?.Revision ?? 0, active?.Revision ?? 0, publishedRevision,
            starts, publications, coalesced, lastPublication, capture?.Inspect() ?? lastCapture, candidate?.PipelineChange.Inspect() ?? lastCandidate)
        {
            LastCapture = lastCapture, LastCandidate = lastCandidate,
            CaptureContext = captureContext?.Inspect(),
            ReservedStagingPayloadBytes = active is null ? latest?.SourcePayloadBytes ?? 0
                : active.Reservation + (latest is not null && !ReferenceEquals(latest, active) ? latest.SourcePayloadBytes : 0)
        };
    }
    public void Retry() { Own(); RequireActive(); blockedHash = ""; code = null; if (stage == DynamicGiRuntimeStage.Failed) stage = DynamicGiRuntimeStage.Idle; }
    private bool Dirty => latest is not null && latest.SourceInputSha256 != publishedHash;
    private void Fail(string reason)
    {
        code = reason; blockedHash = active?.SourceInputSha256 ?? latest?.SourceInputSha256 ?? "";
        stage = latest is not null && latest.SourceInputSha256 != blockedHash ? DynamicGiRuntimeStage.Idle : DynamicGiRuntimeStage.Failed;
    }
    public void Cancel()
    {
        Own(); if (canceled || disposed) return; canceled = true;
        var canceledCapture = capture; var canceledCandidate = candidate;
        canceledCapture?.Dispose(); canceledCandidate?.Dispose();
        captureContext?.Dispose();
        var cleanup = Task.WhenAll(finalCleanup, canceledCapture?.Completion ?? Task.CompletedTask,
            canceledCandidate?.PipelineChange.Completion ?? Task.CompletedTask, captureContext?.Completion ?? Task.CompletedTask);
        // Worker closures alone keep in-flight data alive. A diagnostic Host retaining this controller
        // after shutdown must not retain pending Scene arrays or discarded generations indefinitely.
        capture = null; candidate = null; active = latest = null; generation = null;
        finalCleanup = cleanup.ContinueWith(completed =>
        {
            if (canceledCapture is not null) Volatile.Write(ref lastCapture, canceledCapture.Inspect());
            if (canceledCandidate is not null) Volatile.Write(ref lastCandidate, canceledCandidate.PipelineChange.Inspect());
            completed.GetAwaiter().GetResult();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        stage = DynamicGiRuntimeStage.Canceled; code = "DYNAMIC_GI_CANCELED";
    }
    public void Dispose()
    { Own(); if (disposed) return; Cancel(); disposed = true; stage = DynamicGiRuntimeStage.Disposed; }
    private void RequireActive() { ObjectDisposedException.ThrowIf(disposed, this); if (canceled) throw new RenderContractException("DYNAMIC_GI_CANCELED"); }
    private void Own() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
}
