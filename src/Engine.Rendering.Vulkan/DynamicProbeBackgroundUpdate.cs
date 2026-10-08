using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record DynamicProbeBackgroundObservation(DynamicProbeUpdateStage Stage, bool Finished, string? Code,
    DynamicProbeUpdateObservation? Update, double WorkerMilliseconds, long ReservedStagingPayloadBytes)
{
    public BackgroundWorkInterval[] Timeline { get; init; } = [];
    public int DroppedIntervals { get; init; }
    public BackgroundRendererSetup? Setup { get; init; }
}

/// <summary>One bounded dedicated worker owns all private capture/integration resources. Poll/Dispose never join it; Completion includes cleanup.</summary>
public sealed class DynamicProbeBackgroundUpdate : IDisposable
{
    public const int MaximumWorkers = 1;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly object gate = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DynamicProbeBackgroundObservation observation;
    private DynamicProbeUpdateResult? result;
    private bool disposed, cancellationDisposed;
    public Task Completion => completion.Task;
    public bool Completed => Inspect().Stage == DynamicProbeUpdateStage.Ready;
    public DynamicProbeBackgroundUpdate(DevelopmentPipelinePackage package, ForwardFrameInput source, StaticSpecularProbeCaptureOptions options,
        StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes, DynamicProbeFrameBudget workerSlice, RenderBackgroundOptions? backgroundOptions = null,
        DynamicProbeCaptureContext? captureContext = null)
        : this(package, source, options.CaptureOptions(), options, StaticProbePairBakePlanning.Estimate(options), budget, maximumStagingPayloadBytes, workerSlice, backgroundOptions, captureContext) { }
    public DynamicProbeBackgroundUpdate(DevelopmentPipelinePackage package, ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options,
        StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes, DynamicProbeFrameBudget workerSlice, RenderBackgroundOptions? backgroundOptions = null,
        DynamicProbeCaptureContext? captureContext = null)
        : this(package, source, options, null, StaticProbePairBakePlanning.Estimate(options), budget, maximumStagingPayloadBytes, workerSlice, backgroundOptions, captureContext) { }
    private DynamicProbeBackgroundUpdate(DevelopmentPipelinePackage package, ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options,
        StaticSpecularProbeCaptureOptions? specular, StaticProbePairBakeEstimate estimate, StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes, DynamicProbeFrameBudget workerSlice, RenderBackgroundOptions? backgroundOptions,
        DynamicProbeCaptureContext? captureContext)
        : this(DynamicProbeUpdateJob.Prepare(package, source, options, specular, estimate, budget, maximumStagingPayloadBytes), workerSlice, backgroundOptions, captureContext) { }
    internal DynamicProbeBackgroundUpdate(DynamicProbeUpdatePreparation prepared, DynamicProbeFrameBudget workerSlice, RenderBackgroundOptions? backgroundOptions,
        DynamicProbeCaptureContext? captureContext = null, object? captureAuthority = null)
    {
        ArgumentNullException.ThrowIfNull(workerSlice); workerSlice.Validate();
        if (workerSlice.MaximumCaptureFaces == 0 || workerSlice.MaximumConvolutionTexels == 0 || workerSlice.MaximumVisibilityTexels == 0
            || workerSlice.MaximumSetupOperations == 0 || workerSlice.MaximumFinalizationOperations == 0)
            throw new RenderContractException("DYNAMIC_PROBE_BACKGROUND_PROGRESS_BUDGET");
        var captureCancellation = captureContext?.RequireAvailable(captureAuthority) ?? CancellationToken.None;
        var lane = RenderBackgroundLane.Acquire();
        try
        {
            backgroundOptions ??= new(); backgroundOptions.Validate();
            observation = new(DynamicProbeUpdateStage.Setup, false, null, null, 0, prepared.ReservedBytes);
            backgroundOptions.Start(() => Run(prepared, workerSlice with { }, backgroundOptions, lane, captureContext, captureAuthority, captureCancellation), "Engine Probe Capture");
        }
        catch { lane.Dispose(); cancellation.Dispose(); throw; }
    }
    public DynamicProbeBackgroundObservation Inspect() => Volatile.Read(ref observation);
    public DynamicProbeUpdateResult Complete()
    {
        Own(); ObjectDisposedException.ThrowIf(disposed, this);
        if (!Completed || !Completion.IsCompleted || result is null) throw new RenderContractException("DYNAMIC_PROBE_INCOMPLETE"); return result;
    }
    private void Run(DynamicProbeUpdatePreparation prepared, DynamicProbeFrameBudget slice, RenderBackgroundOptions options, RenderBackgroundLane lane,
        DynamicProbeCaptureContext? captureContext, object? captureAuthority, CancellationToken captureCancellation)
    {
        long started = Stopwatch.GetTimestamp(); DynamicProbeUpdateJob? job = null; string? code = null; var stage = DynamicProbeUpdateStage.Failed;
        var timeline = new List<BackgroundWorkInterval>(); int dropped = 0;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, captureCancellation);
            var token = linked.Token;
            job = new(prepared, options, captureContext, captureAuthority);
            while (!job.Completed)
            {
                string previousStage = job.Stage.ToString(); long step = Stopwatch.GetTimestamp();
                var update = job.Advance(slice, token);
                if (timeline.Count < 128) timeline.Add(new(previousStage, step, Stopwatch.GetTimestamp())); else dropped++;
                Volatile.Write(ref observation, new(update.Stage, false, null, update, Stopwatch.GetElapsedTime(started).TotalMilliseconds, prepared.ReservedBytes));
                if (!job.Completed) options.Yield(token);
            }
            result = job.Complete(); stage = DynamicProbeUpdateStage.Ready;
        }
        catch (Exception error) { code = error is RenderContractException contract ? contract.Code : error.GetType().Name; stage = error is OperationCanceledException ? DynamicProbeUpdateStage.Canceled : DynamicProbeUpdateStage.Failed; }
        finally
        {
            try { job?.Dispose(); }
            catch (Exception error) { result = null; code = error.GetType().Name; stage = DynamicProbeUpdateStage.Failed; }
            var update = job?.Inspect();
            // Cancellation/Dispose after the last Advance must not publish a completed owner.
            lock (gate) { if ((cancellation.IsCancellationRequested || captureCancellation.IsCancellationRequested) && stage == DynamicProbeUpdateStage.Ready) { result = null; stage = DynamicProbeUpdateStage.Canceled; code = "OperationCanceledException"; } cancellation.Dispose(); cancellationDisposed = true; }
            lane.Dispose(); Volatile.Write(ref observation, new(stage, true, code, update, Stopwatch.GetElapsedTime(started).TotalMilliseconds, prepared.ReservedBytes)
            { Timeline = timeline.ToArray(), DroppedIntervals = dropped, Setup = job?.BackgroundSetup }); completion.SetResult();
        }
    }
    public void Dispose()
    { Own(); if (disposed) return; disposed = true; lock (gate) if (!cancellationDisposed) cancellation.Cancel(); }
    private void Own() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
}
