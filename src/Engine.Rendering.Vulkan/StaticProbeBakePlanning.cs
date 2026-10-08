using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Current-source assessment only. Neither state starts a renderer or performs an implicit update.</summary>
public enum StaticProbeUpdateState { Current, RebakeRequired }

/// <summary>Author-selected limits for one explicit bake. These are byte/iteration limits, not duration or VRAM predictions.</summary>
public sealed record StaticProbeBakeBudget(long MaximumCaptureRadianceTensorBytes, long MaximumConvolutionIterations,
    long MaximumSavedAssetBytes)
{
    internal void Validate()
    {
        if (MaximumCaptureRadianceTensorBytes < 0 || MaximumConvolutionIterations < 0
            || MaximumSavedAssetBytes < 0 || MaximumSavedAssetBytes > StaticProbeAsset.MaximumBytes)
            throw new RenderContractException("PROBE_BAKE_BUDGET_VALUES");
    }
}

/// <summary>
/// Exact dimensions, logical bytes and loop iterations for the current creation algorithm. Radiance tensor bytes exclude
/// Capture Color/depth/ID/shadow diagnostics and finite-validation receipts. No wall-time, total allocation or VRAM estimate is implied.
/// </summary>
public sealed record StaticProbeBakeEstimate(StaticProbeAssetKind Kind, int CaptureSize, int DiffuseSize, int? SpecularSize,
    int Samples, int CaptureFaces, long CapturePixels, long CaptureRadianceTensorBytes, long DiffuseTexels,
    long DiffuseCubeLogicalBytes, int SpecularMipCount, long SpecularTexels, long SpecularCubeLogicalBytes,
    long DiffuseConvolutionIterations, long GgxConvolutionIterations, long DirectSourceSampleTexels,
    long SpecularMip0CopiedTexels, long SavedAssetBytes)
{
    /// <summary>Exact loop iterations. GGX may skip a source lookup when its weight is zero.</summary>
    public long ConvolutionIterations => checked(DiffuseConvolutionIterations + GgxConvolutionIterations);

    public void RequireWithin(StaticProbeBakeBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget); budget.Validate();
        if (CaptureRadianceTensorBytes > budget.MaximumCaptureRadianceTensorBytes)
            throw new RenderContractException("PROBE_BAKE_BUDGET_READBACK");
        if (ConvolutionIterations > budget.MaximumConvolutionIterations)
            throw new RenderContractException("PROBE_BAKE_BUDGET_CONVOLUTION");
        if (SavedAssetBytes > budget.MaximumSavedAssetBytes || SavedAssetBytes > StaticProbeAsset.MaximumBytes)
            throw new RenderContractException("PROBE_BAKE_BUDGET_ASSET");
    }
}

/// <summary>GPU-free creation planning and budget-gated explicit creation over the existing owned bake jobs.</summary>
public static class StaticProbeBakePlanning
{
    public static StaticProbeBakeEstimate Estimate(StaticDiffuseProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        long capturePixels = checked(6L * options.CaptureSize * options.CaptureSize);
        long diffuseTexels = checked(6L * options.DiffuseSize * options.DiffuseSize);
        long diffuseBytes = checked(diffuseTexels * 16);
        // The diffuse job calls EnvironmentLighting.Bake with specularSize=1, producing six unused direct-sampled texels.
        return new(StaticProbeAssetKind.Diffuse, options.CaptureSize, options.DiffuseSize, null, options.Samples,
            6, capturePixels, checked(capturePixels * 16), diffuseTexels, diffuseBytes, 0, 0, 0,
            checked(diffuseTexels * options.Samples), 0, 6, 0,
            checked(602L + Encoding.UTF8.GetByteCount(options.Id) + (options.IncludeDeclaredShadows ? 128 : 0) + diffuseBytes));
    }

    public static StaticProbeBakeEstimate Estimate(StaticSpecularProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); var capture = options.CaptureOptions();
        var diffuse = Estimate(capture); int mipCount = TextureCubeAsset.FullMipCount(options.SpecularSize);
        long specularTexels = 0, convolvedSpecularTexels = 0;
        for (int mip = 0; mip < mipCount; mip++)
        {
            int extent = Math.Max(1, options.SpecularSize >> mip); long texels = checked(6L * extent * extent);
            specularTexels = checked(specularTexels + texels);
            if (mip > 0) convolvedSpecularTexels = checked(convolvedSpecularTexels + texels);
        }
        long specularBytes = checked(specularTexels * 16);
        bool copyMip0 = options.SpecularSize == options.CaptureSize;
        long mip0Texels = checked(6L * options.SpecularSize * options.SpecularSize);
        // One EnvironmentLighting.Bake supplies both Cubes; no preliminary diffuse-only integral or unused direct samples.
        return new(StaticProbeAssetKind.Specular, options.CaptureSize, options.DiffuseSize, options.SpecularSize, options.Samples,
            6, diffuse.CapturePixels, diffuse.CaptureRadianceTensorBytes, diffuse.DiffuseTexels, diffuse.DiffuseCubeLogicalBytes,
            mipCount, specularTexels, specularBytes, diffuse.DiffuseConvolutionIterations,
            checked(convolvedSpecularTexels * options.Samples), copyMip0 ? 0 : mip0Texels,
            copyMip0 ? mip0Texels : 0,
            checked(975L + Encoding.UTF8.GetByteCount(options.Id) + (options.IncludeDeclaredShadows ? 128 : 0)
                + (options.ParallaxBox is null ? 0 : 24) + diffuse.DiffuseCubeLogicalBytes + specularBytes));
    }

    public static StaticProbeBakeEstimate Estimate(StaticProbeAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return asset.SpecularOptions is { } specular ? Estimate(specular) : Estimate(asset.DiffuseOptions);
    }

    /// <summary>Validate the caller's explicit current Source. Only a genuine stale dependency becomes RebakeRequired.</summary>
    public static StaticProbeUpdateState AssessUpdate(StaticProbeAsset asset, DevelopmentPipelinePackage capturePackage,
        ForwardFrameInput currentSource)
    {
        ArgumentNullException.ThrowIfNull(asset);
        try { asset.RequireCurrentSource(capturePackage, currentSource); return StaticProbeUpdateState.Current; }
        catch (RenderContractException error) when (error.Code == "PROBE_CAPTURE_SOURCE_STALE")
        { return StaticProbeUpdateState.RebakeRequired; }
    }

    /// <summary>Validate options/source/package and limits before creating the existing dedicated renderer. Success returns a new SPB1 owner.</summary>
    public static StaticProbeRebakeResult Bake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, StaticProbeBakeBudget budget, CancellationToken cancellation = default)
    {
        var estimate = Estimate(options); StaticDiffuseProbeBakeJob.ValidateCaptureInput(capturePackage, source, options);
        cancellation.ThrowIfCancellationRequested(); estimate.RequireWithin(budget);
        var result = new StaticDiffuseProbeBakeJob().Bake(capturePackage, source, options, cancellation);
        cancellation.ThrowIfCancellationRequested(); var asset = StaticProbeAsset.Create(result.Probe, options);
        RequireSavedSize(asset, estimate); cancellation.ThrowIfCancellationRequested();
        return new(asset, result.CapturedRadiance, result.CapturedFaces, result.ExplicitLinearTensorReadbackBytes, result.Teardown);
    }

    public static StaticProbeRebakeResult Bake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticSpecularProbeCaptureOptions options, StaticProbeBakeBudget budget, CancellationToken cancellation = default)
    {
        var estimate = Estimate(options); StaticDiffuseProbeBakeJob.ValidateCaptureInput(capturePackage, source, options.CaptureOptions());
        cancellation.ThrowIfCancellationRequested(); estimate.RequireWithin(budget);
        var result = new StaticSpecularProbeBakeJob().Bake(capturePackage, source, options, cancellation);
        cancellation.ThrowIfCancellationRequested(); var asset = StaticProbeAsset.Create(result.Probe, options);
        RequireSavedSize(asset, estimate); cancellation.ThrowIfCancellationRequested();
        return new(asset, result.CapturedRadiance, result.CapturedFaces, result.ExplicitLinearTensorReadbackBytes, result.Teardown);
    }

    private static void RequireSavedSize(StaticProbeAsset asset, StaticProbeBakeEstimate estimate)
    {
        if (asset.Inspect().SavedBytes != estimate.SavedAssetBytes) throw new RenderContractException("PROBE_BAKE_ESTIMATE_SAVED_BYTES");
    }
}
