using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Author-selected limits for one shared capture and two assets. Combined saved bytes count both independent archives, not a TPB2 archive.</summary>
public sealed record StaticProbePairBakeBudget(StaticProbeBakeBudget Probe, StaticProbeVisibilityBakeBudget Visibility,
    long MaximumCombinedSavedBytes)
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Probe); ArgumentNullException.ThrowIfNull(Visibility);
        Probe.Validate(); Visibility.Validate();
        if (MaximumCombinedSavedBytes < 0 || MaximumCombinedSavedBytes > (long)StaticProbeAsset.MaximumBytes + StaticProbeVisibilityAsset.MaximumBytes)
            throw new RenderContractException("PROBE_PAIR_BUDGET_VALUES");
    }
}

/// <summary>
/// Exact loop counts, logical payload units and saved SPB1 plus SPV1 bytes. Probe and Visibility describe each standalone
/// consumer; TotalCaptureFaces/Pixels count their one shared capture. These are not total GPU readback, VRAM or duration predictions.
/// </summary>
public sealed record StaticProbePairBakeEstimate(StaticProbeBakeEstimate Probe, StaticProbeVisibilityBakeEstimate Visibility)
{
    public int TotalCaptureFaces => Probe.CaptureFaces;
    public long TotalCapturePixels => Probe.CapturePixels;
    /// <summary>Standalone consumer counts, before shared capture removes the second Draw of every face.</summary>
    public int LogicalCaptureFaces => checked(Probe.CaptureFaces + Visibility.CapturedFaces);
    public long LogicalCapturePixels => checked(Probe.CapturePixels + 6L * Visibility.CaptureSize * Visibility.CaptureSize);
    public long CombinedSavedBytes => checked(Probe.SavedAssetBytes + Visibility.SavedAssetBytes);

    public void RequireWithin(StaticProbePairBakeBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget); budget.Validate();
        Probe.RequireWithin(budget.Probe); Visibility.RequireWithin(budget.Visibility);
        if (CombinedSavedBytes > budget.MaximumCombinedSavedBytes) throw new RenderContractException("PROBE_PAIR_BUDGET_ASSET");
    }
}

/// <summary>Observed synchronous wall times. Radiance includes shared capture plus CPU Probe creation; Visibility is CPU Depth conversion and SPV1 creation. No deadline guarantee.</summary>
public sealed record StaticProbePairBakeTimings(double ValidationMilliseconds, double RadianceMilliseconds,
    double VisibilityMilliseconds, double TotalMilliseconds)
{
    /// <summary>Shared six-face HDR/Depth capture including native renderer construction and teardown.</summary>
    public double CaptureMilliseconds { get; init; }
    /// <summary>CPU Probe convolution and immutable SPB1 owner creation after shared capture.</summary>
    public double ConvolutionMilliseconds { get; init; }
}

/// <summary>
/// Both new owners are returned together only after exact association succeeds. VisibilityBake.CapturedFaces is zero because
/// it reuses ProbeBake's six captured Depth planes. Both nested Teardown properties refer to the same native owner: count
/// CaptureTeardown once, never add them. Publication and saving remain explicit.
/// </summary>
public sealed record StaticProbePairBakeResult(StaticProbeRebakeResult ProbeBake, StaticProbeVisibilityBakeResult VisibilityBake,
    StaticProbePairBakeTimings Timings)
{
    public StaticProbeAsset Probe => ProbeBake.Asset;
    public StaticProbeVisibilityAsset Visibility => VisibilityBake.Asset;
    public int TotalCaptureFaces => checked(ProbeBake.CapturedFaces + VisibilityBake.CapturedFaces);
    /// <summary>Unique shared renderer teardown observation; the two nested observations name this same owner.</summary>
    public ForwardNativeResources CaptureTeardown => ProbeBake.Teardown;
    public int DedicatedCaptureRenderers => 1;
}

/// <summary>GPU-free pair planning and explicit budget-gated creation. No scheduler, file publication or Simulation feedback is added.</summary>
public static class StaticProbePairBakePlanning
{
    public static StaticProbePairBakeEstimate Estimate(StaticDiffuseProbeCaptureOptions options)
        => PairEstimate(StaticProbeBakePlanning.Estimate(options), options.Id);

    public static StaticProbePairBakeEstimate Estimate(StaticSpecularProbeCaptureOptions options)
        => PairEstimate(StaticProbeBakePlanning.Estimate(options), options.Id);

    public static StaticProbePairBakeEstimate Estimate(StaticProbeAsset recipeOwner)
    {
        ArgumentNullException.ThrowIfNull(recipeOwner);
        return recipeOwner.SpecularOptions is { } specular ? Estimate(specular) : Estimate(recipeOwner.DiffuseOptions);
    }

    public static StaticProbeUpdateState AssessUpdate(StaticProbeAsset probe, StaticProbeVisibilityAsset visibility,
        DevelopmentPipelinePackage capturePackage, ForwardFrameInput currentSource)
    {
        ArgumentNullException.ThrowIfNull(probe); ArgumentNullException.ThrowIfNull(visibility);
        // An invalid pair is a contract error, not a stale-source result that can conceal an association mistake.
        visibility.RequireProbe(probe.DiffuseProbe);
        try { visibility.RequireCurrentSource(probe, capturePackage, currentSource); return StaticProbeUpdateState.Current; }
        catch (RenderContractException error) when (error.Code == "PROBE_CAPTURE_SOURCE_STALE")
        { return StaticProbeUpdateState.RebakeRequired; }
    }

    public static StaticProbePairBakeResult Bake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, StaticProbePairBakeBudget budget, CancellationToken cancellation = default)
        => BakeObserved(capturePackage, source, options, budget, null, cancellation);

    internal static StaticProbePairBakeResult BakeObserved(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, StaticProbePairBakeBudget budget,
        Action<ForwardNativeResources, double>? teardownObserved, CancellationToken cancellation)
    {
        long started = Stopwatch.GetTimestamp(); cancellation.ThrowIfCancellationRequested(); var estimate = Estimate(options);
        var prepared = Prepare(capturePackage, source, options, estimate, budget, cancellation);
        double validation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long radianceStarted = Stopwatch.GetTimestamp();
        var captured = StaticProbeCapture.Run(prepared, radiance: true, depth: true, cancellation, teardownObserved);
        long convolutionStarted = Stopwatch.GetTimestamp();
        var diffuse = StaticDiffuseProbeBakeJob.FromCapture(captured, cancellation);
        cancellation.ThrowIfCancellationRequested(); var asset = StaticProbeAsset.Create(diffuse, options);
        var probe = new StaticProbeRebakeResult(asset, captured.Radiance!, 6, estimate.Probe.CaptureRadianceTensorBytes, captured.Teardown);
        double convolution = Stopwatch.GetElapsedTime(convolutionStarted).TotalMilliseconds;
        double radiance = Stopwatch.GetElapsedTime(radianceStarted).TotalMilliseconds;
        return Finish(captured, estimate, probe, started, validation, radiance, convolution, cancellation);
    }

    public static StaticProbePairBakeResult Bake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticSpecularProbeCaptureOptions options, StaticProbePairBakeBudget budget, CancellationToken cancellation = default)
        => BakeObserved(capturePackage, source, options, budget, null, cancellation);

    internal static StaticProbePairBakeResult BakeObserved(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticSpecularProbeCaptureOptions options, StaticProbePairBakeBudget budget,
        Action<ForwardNativeResources, double>? teardownObserved, CancellationToken cancellation)
    {
        long started = Stopwatch.GetTimestamp(); cancellation.ThrowIfCancellationRequested(); var estimate = Estimate(options);
        var prepared = Prepare(capturePackage, source, options.CaptureOptions(), estimate, budget, cancellation);
        double validation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long radianceStarted = Stopwatch.GetTimestamp();
        var captured = StaticProbeCapture.Run(prepared, radiance: true, depth: true, cancellation, teardownObserved);
        long convolutionStarted = Stopwatch.GetTimestamp();
        var specular = StaticSpecularProbeBakeJob.FromCapture(captured, options, cancellation);
        cancellation.ThrowIfCancellationRequested(); var asset = StaticProbeAsset.Create(specular, options);
        var probe = new StaticProbeRebakeResult(asset, captured.Radiance!, 6, estimate.Probe.CaptureRadianceTensorBytes, captured.Teardown);
        double convolution = Stopwatch.GetElapsedTime(convolutionStarted).TotalMilliseconds;
        double radiance = Stopwatch.GetElapsedTime(radianceStarted).TotalMilliseconds;
        return Finish(captured, estimate, probe, started, validation, radiance, convolution, cancellation);
    }
    private static StaticProbePairBakeEstimate PairEstimate(StaticProbeBakeEstimate probe, string id)
    {
        long pixels = checked(6L * probe.CaptureSize * probe.CaptureSize);
        return new(probe, new(probe.CaptureSize, 6, checked(pixels * sizeof(float)), checked(pixels * 16),
            StaticProbeVisibilityAsset.SavedSize(id, probe.CaptureSize)));
    }

    private static StaticProbeCaptureInput Prepare(DevelopmentPipelinePackage package, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, StaticProbePairBakeEstimate estimate, StaticProbePairBakeBudget budget,
        CancellationToken cancellation)
    {
        StaticDiffuseProbeBakeJob.ValidateCaptureInput(package, source, options);
        estimate.RequireWithin(budget); cancellation.ThrowIfCancellationRequested();
        return StaticProbeCapture.Prepare(package, source, options, cancellation);
    }

    private static StaticProbePairBakeResult Finish(StaticProbeCaptureResult captured, StaticProbePairBakeEstimate estimate,
        StaticProbeRebakeResult probe, long started, double validation, double radiance, double convolution, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested(); long visibilityStarted = Stopwatch.GetTimestamp();
        var visibility = StaticProbeVisibilityBakeJob.FromCapture(probe.Asset, captured, 0, cancellation);
        double visibilityMilliseconds = Stopwatch.GetElapsedTime(visibilityStarted).TotalMilliseconds;
        visibility.Asset.RequireProbe(probe.Asset.DiffuseProbe);
        if (probe.Asset.Inspect().SavedBytes != estimate.Probe.SavedAssetBytes
            || checked((long)probe.Asset.Inspect().SavedBytes + visibility.Asset.Inspect().SavedBytes) != estimate.CombinedSavedBytes)
            throw new RenderContractException("PROBE_PAIR_ESTIMATE_SAVED_BYTES");
        cancellation.ThrowIfCancellationRequested();
        return new(probe, visibility, new(validation, radiance, visibilityMilliseconds, Stopwatch.GetElapsedTime(started).TotalMilliseconds)
        { CaptureMilliseconds = captured.Milliseconds, ConvolutionMilliseconds = convolution });
    }
}
