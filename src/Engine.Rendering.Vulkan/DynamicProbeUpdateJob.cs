using System.Diagnostics;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum DynamicProbeUpdateStage { Setup, Capture, CaptureCompleted, Convolution, ConvolutionCompleted, Visibility, Finalize, Ready, Canceled, Failed, Disposed }

/// <summary>Hard work-count limits for one explicit slice; wall time is a soft stop between indivisible operations.</summary>
public sealed record DynamicProbeFrameBudget(int MaximumCaptureFaces, int MaximumConvolutionTexels,
    int MaximumVisibilityTexels, double SoftMilliseconds)
{
    public int MaximumSetupOperations { get; init; } = 1;
    public int MaximumFinalizationOperations { get; init; } = 1;
    internal void Validate()
    {
        if (MaximumCaptureFaces is < 0 or > 6 || MaximumConvolutionTexels is < 0 or > 1_000_000
            || MaximumVisibilityTexels is < 0 or > 1_000_000 || MaximumSetupOperations is < 0 or > 1
            || MaximumFinalizationOperations is < 0 or > 1 || !double.IsFinite(SoftMilliseconds) || SoftMilliseconds <= 0 || SoftMilliseconds > 60_000)
            throw new RenderContractException("DYNAMIC_PROBE_FRAME_BUDGET");
    }
}
public sealed record DynamicProbeUpdateObservation(DynamicProbeUpdateStage Stage, int CaptureFaces, int ConvolutionTexels,
    int VisibilityTexels, int SetupOperations, int FinalizationOperations, int CompletedCaptureFaces,
    long CompletedConvolutionTexels, long CompletedVisibilityTexels, double ElapsedMilliseconds, bool SoftBudgetOverrun,
    long ReservedStagingPayloadBytes, string SourceInputSha256, ForwardNativeResources? CaptureResources, string? FailureCode)
{
    public DynamicProbeCaptureLifetime? CaptureLifetime { get; init; }
}

/// <summary>A complete same-source generation. Partial faces, integration arrays and GPU handles are never published.</summary>
public sealed class DynamicProbeUpdateResult
{
    public StaticProbeAsset Probe { get; }
    public StaticProbeVisibilityAsset Visibility { get; }
    public string SourceInputSha256 => Probe.DiffuseProbe.Provenance.SourceInputSha256;
    public ForwardBinding SourceBinding { get; }
    public ForwardNativeResources CaptureTeardown { get; }
    /// <summary>With opt-in reuse, CaptureTeardown is a live snapshot; only the context's Retirements prove teardown.</summary>
    public DynamicProbeCaptureLifetime? CaptureLifetime { get; }
    public double TotalAdvanceMilliseconds { get; }
    internal DynamicProbeUpdateResult(StaticProbeAsset probe, StaticProbeVisibilityAsset visibility, ForwardBinding binding,
        ForwardNativeResources teardown, double milliseconds, DynamicProbeCaptureLifetime? captureLifetime = null)
    { visibility.RequireProbe(probe.DiffuseProbe); Probe = probe; Visibility = visibility; SourceBinding = binding; CaptureTeardown = teardown; TotalAdvanceMilliseconds = milliseconds; CaptureLifetime = captureLifetime; }
}
internal sealed record DynamicProbeUpdatePreparation(StaticProbeCaptureInput Input, StaticDiffuseProbeCaptureOptions Options,
    StaticSpecularProbeCaptureOptions? Specular, StaticProbePairBakeEstimate Estimate, long ReservedBytes);

/// <summary>
/// One frozen direct/emission source, one private capture renderer, then sliced CPU integration and visibility.
/// Call Advance between normal Draws. No automatic Tick, file writes, partial publication or Simulation feedback.
/// </summary>
public sealed class DynamicProbeUpdateJob : IDisposable
{
    public const long MaximumStagingPayloadBytes = 256L * 1024 * 1024;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private StaticProbeCaptureInput? input;
    private readonly StaticDiffuseProbeCaptureOptions options;
    private readonly StaticSpecularProbeCaptureOptions? specular;
    private readonly StaticProbePairBakeEstimate estimate;
    private readonly string sourceHash;
    private readonly ForwardBinding binding;
    private ForwardRenderer? renderer;
    private ForwardNativeResources? teardown;
    private float[][]? radianceFaces = new float[6][], depthFaces = new float[6][], distanceFaces;
    private StaticProbeCaptureResult? captured;
    private EnvironmentLightingBakeSession? convolution;
    private StaticProbeAsset? probe;
    private DynamicProbeUpdateResult? result;
    private int faces;
    private long integrated, visible;
    private double elapsed;
    private string? failure;
    private bool disposed;
    private object? queueOwner;
    private readonly RenderBackgroundOptions? backgroundOptions;
    private readonly DynamicProbeCaptureContext? captureContext;
    private readonly object? captureAuthority;
    private DynamicProbeCaptureContext.Lease? captureLease;
    private DynamicProbeCaptureLifetime? captureLifetime;
    internal BackgroundRendererSetup? BackgroundSetup { get; private set; }
    public string Id => options.Id;
    public DynamicProbeUpdateStage Stage { get; private set; } = DynamicProbeUpdateStage.Setup;
    public bool Completed => Stage == DynamicProbeUpdateStage.Ready;
    public long ReservedStagingPayloadBytes { get; }
    public StaticProbePairBakeEstimate Estimate => estimate;

    public DynamicProbeUpdateJob(DevelopmentPipelinePackage package, ForwardFrameInput source,
        StaticSpecularProbeCaptureOptions options, StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes)
        : this(package, source, options.CaptureOptions(), options, StaticProbePairBakePlanning.Estimate(options), budget, maximumStagingPayloadBytes) { }
    public DynamicProbeUpdateJob(DevelopmentPipelinePackage package, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes)
        : this(package, source, options, null, StaticProbePairBakePlanning.Estimate(options), budget, maximumStagingPayloadBytes) { }
    private DynamicProbeUpdateJob(DevelopmentPipelinePackage package, ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options,
        StaticSpecularProbeCaptureOptions? specular, StaticProbePairBakeEstimate estimate, StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes)
        : this(Prepare(package, source, options, specular, estimate, budget, maximumStagingPayloadBytes)) { }
    internal DynamicProbeUpdateJob(DynamicProbeUpdatePreparation prepared, RenderBackgroundOptions? backgroundOptions = null,
        DynamicProbeCaptureContext? captureContext = null, object? captureAuthority = null)
    {
        options = prepared.Options; specular = prepared.Specular; estimate = prepared.Estimate; this.backgroundOptions = backgroundOptions;
        this.captureContext = captureContext; this.captureAuthority = captureAuthority;
        ReservedStagingPayloadBytes = prepared.ReservedBytes; input = prepared.Input;
        sourceHash = input.SourceInputSha256; binding = input.Source.Binding;
    }
    internal static DynamicProbeUpdatePreparation Prepare(DevelopmentPipelinePackage package, ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options,
        StaticSpecularProbeCaptureOptions? specular, StaticProbePairBakeEstimate estimate, StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes)
    {
        StaticDiffuseProbeBakeJob.ValidateCaptureInput(package, source, options); estimate.RequireWithin(budget);
        if (maximumStagingPayloadBytes is < 0 or > MaximumStagingPayloadBytes) throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        // Conservative logical reservation for owned source arrays, capture/conversion/Cube copies and saved assets.
        // Excludes native allocations, object headers, metadata and driver memory; not a process-memory prediction.
        long reserved = Reservation(source, estimate);
        if (reserved > maximumStagingPayloadBytes) throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        var frozenOptions = options with { };
        return new(StaticProbeCapture.Prepare(package, source, frozenOptions, default), frozenOptions, specular is null ? null : specular with { }, estimate, reserved);
    }
    internal static long SourcePayload(ForwardFrameInput source) => checked(source.Scene.Meshes.Sum(m => checked(m.Vertices.LongLength * 32 + m.Indices.LongLength * 4))
        + source.Scene.Materials.Sum(m => (long)m.BaseColorSrgbRgba.Length));
    internal static long Reservation(ForwardFrameInput source, StaticProbePairBakeEstimate estimate) => checked(SourcePayload(source)
        + estimate.Probe.CaptureRadianceTensorBytes * 3 + estimate.Visibility.DepthReadbackBytes * 2 + estimate.Visibility.DistanceCubeLogicalBytes * 4
        + (estimate.Probe.DiffuseCubeLogicalBytes + estimate.Probe.SpecularCubeLogicalBytes) * 4 + estimate.CombinedSavedBytes * 2);
    public DynamicProbeUpdateObservation Inspect()
    { CheckThread(); return Observation(0, 0, 0, 0, 0, 0, false); }
    public DynamicProbeUpdateResult Complete()
        => CompleteCore(null);
    internal DynamicProbeUpdateResult CompleteQueued(object authority) => CompleteCore(authority);
    private DynamicProbeUpdateResult CompleteCore(object? authority)
    { Own(); RequireQueueOwner(authority); return Stage == DynamicProbeUpdateStage.Ready && result is not null ? result : throw new RenderContractException("DYNAMIC_PROBE_INCOMPLETE"); }
    public DynamicProbeUpdateObservation Advance(DynamicProbeFrameBudget budget, CancellationToken cancellation = default)
        => AdvanceCore(budget, cancellation, null);
    internal DynamicProbeUpdateObservation AdvanceQueued(DynamicProbeFrameBudget budget, CancellationToken cancellation, object authority)
        => AdvanceCore(budget, cancellation, authority);
    private DynamicProbeUpdateObservation AdvanceCore(DynamicProbeFrameBudget budget, CancellationToken cancellation, object? authority)
    {
        Own(); RequireQueueOwner(authority); ArgumentNullException.ThrowIfNull(budget); budget.Validate();
        if (Stage is DynamicProbeUpdateStage.Ready or DynamicProbeUpdateStage.Canceled or DynamicProbeUpdateStage.Failed)
            return Observation(0, 0, 0, 0, 0, 0, false);
        long start = Stopwatch.GetTimestamp(); int captureCount = 0, texels = 0, visibilityCount = 0, setup = 0, finalize = 0;
        bool TimeLeft() => Stopwatch.GetElapsedTime(start).TotalMilliseconds < budget.SoftMilliseconds;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            switch (Stage)
            {
                case DynamicProbeUpdateStage.Setup when budget.MaximumSetupOperations != 0:
                    if (captureContext is not null)
                    {
                        captureLease = captureContext.Acquire(new(input!, options, specular, estimate, ReservedStagingPayloadBytes), captureAuthority);
                        renderer = captureLease.Renderer;
                    }
                    else renderer = backgroundOptions?.Create(input!.Package) ?? input!.Package.CreateRenderer();
                    if (backgroundOptions is not null && captureLease?.Reused != true) BackgroundSetup = new(renderer.InitializationTimings(), renderer.DriverPipelineCacheObservation());
                    setup = 1; Stage = DynamicProbeUpdateStage.Capture; break;
                case DynamicProbeUpdateStage.Capture:
                    while (faces < 6 && captureCount < budget.MaximumCaptureFaces && TimeLeft())
                    { cancellation.ThrowIfCancellationRequested(); CaptureFace(); captureCount++; }
                    if (faces == 6) Stage = DynamicProbeUpdateStage.CaptureCompleted;
                    break;
                case DynamicProbeUpdateStage.CaptureCompleted when budget.MaximumFinalizationOperations != 0:
                    ReleaseRenderer(true);
                    var radiance = new TextureCubeAsset(options.CaptureSize, radianceFaces!);
                    captured = new(input!, radiance, depthFaces, teardown!, elapsed);
                    radianceFaces = null;
                    convolution = new(radiance, options.DiffuseSize, specular?.SpecularSize ?? 1, options.Samples);
                    Stage = DynamicProbeUpdateStage.Convolution; finalize = 1; break;
                case DynamicProbeUpdateStage.Convolution:
                    while (!convolution!.Completed && texels < budget.MaximumConvolutionTexels && TimeLeft())
                    {
                        cancellation.ThrowIfCancellationRequested(); int count = Math.Min(16, budget.MaximumConvolutionTexels - texels);
                        texels += convolution.Advance(count, cancellation).ProcessedTexels; integrated = convolution.CompletedTexels;
                    }
                    if (convolution!.Completed) Stage = DynamicProbeUpdateStage.ConvolutionCompleted;
                    break;
                case DynamicProbeUpdateStage.ConvolutionCompleted when budget.MaximumFinalizationOperations != 0:
                    var environment = convolution!.Complete();
                    var diffuse = StaticDiffuseProbeBakeJob.FromCapture(captured!, environment.DiffuseCube);
                    if (specular is null) probe = StaticProbeAsset.Create(diffuse, options);
                    else
                    {
                        var provenance = new StaticSpecularProbeProvenance(diffuse.Provenance, StaticSpecularProbe.SourceHash(diffuse.Provenance, specular),
                            specular.SpecularSize, environment.SpecularCube.ContentSha256, environment.ContentSha256);
                        probe = StaticProbeAsset.Create(new StaticSpecularProbe(diffuse, environment, specular.ParallaxBox, provenance), specular);
                    }
                    convolution.Dispose(); convolution = null; distanceFaces = new float[6][];
                    Stage = DynamicProbeUpdateStage.Visibility; finalize = 1; break;
                case DynamicProbeUpdateStage.Visibility:
                    long total = 6L * options.CaptureSize * options.CaptureSize;
                    while (visible < total && visibilityCount < budget.MaximumVisibilityTexels && TimeLeft())
                    { cancellation.ThrowIfCancellationRequested(); ConvertVisibility(); visibilityCount++; }
                    if (visible == total) Stage = DynamicProbeUpdateStage.Finalize;
                    break;
                case DynamicProbeUpdateStage.Finalize when budget.MaximumFinalizationOperations != 0:
                    var visibility = StaticProbeVisibilityAsset.Create(probe!, new(options.CaptureSize, distanceFaces!));
                    visibility.RequireProbe(probe!.DiffuseProbe);
                    if (probe.Inspect().SavedBytes != estimate.Probe.SavedAssetBytes
                        || probe.Inspect().SavedBytes + (long)visibility.Inspect().SavedBytes != estimate.CombinedSavedBytes)
                        throw new RenderContractException("PROBE_PAIR_ESTIMATE_SAVED_BYTES");
                    result = new(probe, visibility, binding, teardown!, elapsed, captureLifetime); ReleaseManagedStaging(); Stage = DynamicProbeUpdateStage.Ready; finalize = 1; break;
            }
            cancellation.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            elapsed += Stopwatch.GetElapsedTime(start).TotalMilliseconds; result = null;
            failure = error is RenderContractException contract ? contract.Code : error.GetType().Name;
            Stage = error is OperationCanceledException ? DynamicProbeUpdateStage.Canceled : DynamicProbeUpdateStage.Failed;
            try
            {
                ReleaseRenderer();
                InvalidateRetainedCapture("generation-failed");
            }
            finally { ReleaseManagedStaging(); result = null; } throw;
        }
        double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds; elapsed += milliseconds;
        // Include the last finalization in the complete generation receipt.
        if (Stage == DynamicProbeUpdateStage.Ready) result = new(result!.Probe, result.Visibility, binding, teardown!, elapsed, captureLifetime);
        return Observation(captureCount, texels, visibilityCount, setup, finalize, milliseconds, milliseconds > budget.SoftMilliseconds);
    }
    private void CaptureFace()
    {
        var frame = renderer!.CapturePipelineDevelopment(input!.Source with { Scene = input.Source.Scene with { Camera = input.Cameras[faces] } });
        int size = options.CaptureSize;
        if (frame.Width != size || frame.Height != size || frame.Depth.Length != size * size) throw new RenderContractException("PROBE_CAPTURE_EXTENT");
        var rgba = renderer.ReadPipelineTensor("extracted");
        if (rgba.Length != size * size * 4) throw new RenderContractException("PROBE_CAPTURE_EXTENT");
        for (int pixel = 0; pixel < frame.Depth.Length; pixel++)
        {
            int offset = pixel * 4;
            if (frame.Depth[pixel] == 1) { rgba[offset] = options.BackgroundRadiance.X; rgba[offset + 1] = options.BackgroundRadiance.Y; rgba[offset + 2] = options.BackgroundRadiance.Z; }
            rgba[offset + 3] = 1;
        }
        radianceFaces![faces] = rgba; depthFaces![faces] = frame.Depth; faces++;
    }
    private void ConvertVisibility()
    {
        int size = options.CaptureSize, pixels = size * size, face = (int)(visible / pixels), pixel = (int)(visible % pixels), offset = pixel * 4;
        var values = distanceFaces![face] ??= new float[pixels * 4]; float depth = depthFaces![face][pixel];
        if (!float.IsFinite(depth) || depth is < 0 or > 1) throw new RenderContractException("PROBE_VISIBILITY_DEPTH_VALUE");
        values[offset + 3] = 1;
        if (depth != 1)
        {
            var sample = input!.Views[face].Sample(new Vector2((pixel % size + .5f) / size, (pixel / size + .5f) / size), depth);
            if (!sample.SurfaceValid || !float.IsFinite(sample.CameraDistance) || sample.CameraDistance <= 0) throw new RenderContractException("PROBE_VISIBILITY_SURFACE_INVALID");
            values[offset] = sample.CameraDistance; values[offset + 1] = 1;
        }
        visible++;
    }
    private DynamicProbeUpdateObservation Observation(int capture, int texels, int visibility, int setup, int finalize, double milliseconds, bool overrun)
        => new(Stage, capture, texels, visibility, setup, finalize, faces, integrated, visible, milliseconds, overrun,
            ReservedStagingPayloadBytes, sourceHash, renderer?.Resources() ?? teardown, failure) { CaptureLifetime = captureLifetime };
    private void ReleaseRenderer(bool successful = false)
    {
        if (renderer is null) return;
        var old = renderer; renderer = null;
        var lease = captureLease; captureLease = null;
        try
        {
            if (lease is not null) captureLifetime = captureContext!.Release(lease, successful);
            else old.Dispose();
        }
        finally { teardown = old.Resources(); }
    }
    private void ReleaseManagedStaging()
    { convolution?.Dispose(); convolution = null; radianceFaces = depthFaces = distanceFaces = null; captured = null; input = null; probe = null; }
    private void InvalidateRetainedCapture(string reason)
    {
        if (captureLifetime is not { Retained: true } previous) return;
        var invalidated = captureContext!.InvalidateIdle(previous.RendererGeneration, reason);
        if (invalidated is not null) { captureLifetime = invalidated; teardown = invalidated.Resources; }
    }
    public void Dispose()
        => DisposeCore(null);
    internal void DisposeQueued(object authority) => DisposeCore(authority);
    private void DisposeCore(object? authority)
    {
        CheckThread(); if (disposed) return; RequireQueueOwner(authority);
        try
        {
            ReleaseRenderer();
            // Cancellation during a background Yield can bypass Advance's catch after Capture returned its idle ticket.
            if (Stage != DynamicProbeUpdateStage.Ready) InvalidateRetainedCapture("generation-disposed");
        }
        finally { ReleaseManagedStaging(); result = null; queueOwner = null; disposed = true; Stage = DynamicProbeUpdateStage.Disposed; }
    }
    internal void ClaimQueue(object authority)
    { Own(); if (queueOwner is not null) throw new RenderContractException("DYNAMIC_PROBE_QUEUE_JOB_OWNED"); queueOwner = authority; }
    internal void ReleaseQueue(object authority) { Own(); RequireQueueOwner(authority); queueOwner = null; }
    private void RequireQueueOwner(object? authority)
    { if (queueOwner is not null && !ReferenceEquals(queueOwner, authority)) throw new RenderContractException("DYNAMIC_PROBE_QUEUE_JOB_OWNED"); }
    private void CheckThread() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
    private void Own() { CheckThread(); ObjectDisposedException.ThrowIf(disposed, this); }
}
