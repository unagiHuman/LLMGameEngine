using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Limits on decoded six-face f32 Depth logical bytes and complete SPV1 bytes, excluding other Capture diagnostics.</summary>
public sealed record StaticProbeVisibilityBakeBudget(long MaximumDepthReadbackBytes, long MaximumSavedAssetBytes)
{
    internal void Validate()
    {
        if (MaximumDepthReadbackBytes < 0 || MaximumSavedAssetBytes < 0 || MaximumSavedAssetBytes > StaticProbeVisibilityAsset.MaximumBytes)
            throw new RenderContractException("PROBE_VISIBILITY_BUDGET_VALUES");
    }
}
public sealed record StaticProbeVisibilityBakeEstimate(int CaptureSize, int CapturedFaces, long DepthReadbackBytes,
    long DistanceCubeLogicalBytes, long SavedAssetBytes)
{
    public void RequireWithin(StaticProbeVisibilityBakeBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget); budget.Validate();
        if (DepthReadbackBytes > budget.MaximumDepthReadbackBytes) throw new RenderContractException("PROBE_VISIBILITY_BUDGET_DEPTH");
        if (SavedAssetBytes > budget.MaximumSavedAssetBytes || SavedAssetBytes > StaticProbeVisibilityAsset.MaximumBytes)
            throw new RenderContractException("PROBE_VISIBILITY_BUDGET_ASSET");
    }
}
/// <summary>Standalone captures report six faces. A shared Pair reports zero additional faces and its shared capture owner's teardown.</summary>
public sealed record StaticProbeVisibilityBakeResult(StaticProbeVisibilityAsset Asset, int CapturedFaces,
    long DepthReadbackBytes, ForwardNativeResources Teardown);

/// <summary>Explicit static six-face Depth capture over the linked Probe's validated Source. The dedicated renderer is always disposed.</summary>
public sealed class StaticProbeVisibilityBakeJob
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    public static StaticProbeVisibilityBakeEstimate Estimate(StaticProbeAsset currentProbe)
    {
        ArgumentNullException.ThrowIfNull(currentProbe); var options = currentProbe.DiffuseOptions; options.Validate();
        long pixels = checked(6L * options.CaptureSize * options.CaptureSize);
        return new(options.CaptureSize, 6, checked(pixels * sizeof(float)), checked(pixels * 16),
            StaticProbeVisibilityAsset.SavedSize(currentProbe.DiffuseProbe.Id, options.CaptureSize));
    }

    public StaticProbeVisibilityBakeResult Bake(StaticProbeAsset currentProbe, DevelopmentPipelinePackage capturePackage,
        ForwardFrameInput source, StaticProbeVisibilityBakeBudget budget, CancellationToken cancellation = default)
    {
        if (Environment.CurrentManagedThreadId != owner) throw new RenderContractException("AUTHORING_THREAD");
        ArgumentNullException.ThrowIfNull(currentProbe); ArgumentNullException.ThrowIfNull(capturePackage); ArgumentNullException.ThrowIfNull(source);
        currentProbe.RequireCurrentSource(capturePackage, source);
        var options = currentProbe.DiffuseOptions; StaticDiffuseProbeBakeJob.ValidateCaptureInput(capturePackage, source, options);
        var estimate = Estimate(currentProbe); estimate.RequireWithin(budget); cancellation.ThrowIfCancellationRequested();
        var prepared = StaticProbeCapture.Prepare(capturePackage, source, options, cancellation);
        currentProbe.RequireCurrentSource(capturePackage, prepared.Source);
        var captured = StaticProbeCapture.Run(prepared, radiance: false, depth: true, cancellation);
        return FromCapture(currentProbe, captured, 6, cancellation);
    }

    // Pair creation reuses the radiance renderer's six Depth planes; capturedFaces=0 denotes no additional capture.
    internal static StaticProbeVisibilityBakeResult FromCapture(StaticProbeAsset currentProbe, StaticProbeCaptureResult captured,
        int capturedFaces, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested(); var options = captured.Input.Options;
        var receipt = currentProbe.DiffuseProbe.Provenance;
        if (receipt.SourceInputSha256 != captured.Input.SourceInputSha256
            || receipt.CapturePackageSha256 != captured.Input.Package.PayloadSha256
            || receipt.SourceStateSha256 != captured.Input.Source.Binding.StateSha256
            || currentProbe.DiffuseOptions != options)
            throw new RenderContractException("PROBE_VISIBILITY_PROBE_MISMATCH");
        var estimate = Estimate(currentProbe); var faces = new float[6][]; int size = options.CaptureSize;
        for (int face = 0; face < 6; face++)
        {
            cancellation.ThrowIfCancellationRequested(); var depths = captured.Depth![face];
            var values = new float[size * size * 4];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                int pixel = y * size + x, offset = pixel * 4; float depth = depths[pixel];
                if (!float.IsFinite(depth) || depth is < 0 or > 1) throw new RenderContractException("PROBE_VISIBILITY_DEPTH_VALUE");
                values[offset + 3] = 1;
                if (depth == 1) continue;
                var sample = captured.Input.Views[face].Sample(new Vector2((x + .5f) / size, (y + .5f) / size), depth);
                if (!sample.SurfaceValid || !float.IsFinite(sample.CameraDistance) || sample.CameraDistance <= 0)
                    throw new RenderContractException("PROBE_VISIBILITY_SURFACE_INVALID");
                values[offset] = sample.CameraDistance; values[offset + 1] = 1;
            }
            faces[face] = values;
        }
        cancellation.ThrowIfCancellationRequested(); var asset = StaticProbeVisibilityAsset.Create(currentProbe, new(options.CaptureSize, faces));
        if (asset.Inspect().SavedBytes != estimate.SavedAssetBytes) throw new RenderContractException("PROBE_VISIBILITY_ESTIMATE_BYTES");
        cancellation.ThrowIfCancellationRequested(); return new(asset, capturedFaces, estimate.DepthReadbackBytes, captured.Teardown);
    }
}
