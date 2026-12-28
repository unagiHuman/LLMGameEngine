using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// FSR1 without its two full-size RGBA32F planes. At 1920x1080 they take 66 MB; the one plane of words left takes 8 MB.
public sealed unsafe partial class ForwardRenderer
{
    private const string CompactUpscaleSha256 = "2024241476a1eb9152d1558447bf5e04ecff9fa328379dd0bea0a2d1abdddb21";

    private bool UsesCompactUpscale => UsesFsr1Upscale && _pipelinePaths!.CompactUpscale;
    private bool IsCompactPack(EffectStep step) => UsesCompactUpscale && step.Id == "ui-pack-pass";

    private static void ValidateCompactUpscale(RenderPipelineShaderPaths paths, RenderSpatialUpscale upscale)
    {
        if (!paths.CompactUpscale) return;
        if (upscale != RenderSpatialUpscale.Fsr1)
            throw new RenderContractException("GPU_PRESENT_COMPACT_UPSCALE_MODE", $"CompactUpscale needs PresentationUpscale Fsr1; requested {upscale}.");
        // The standard tone and FXAA passes always write display colors from 0 to 1, and their source is still scanned for
        // nonfinite values. Authored passes promise neither, and the words between the passes cannot report which it was.
        if (paths.ColorPipeline is not null || paths.AuthoredPost is not null || paths.DevelopmentNonfiniteCompute is not null)
            throw new RenderContractException("GPU_PRESENT_COMPACT_UPSCALE_STANDARD_ONLY",
                "CompactUpscale keeps no float output of the enlarged picture to validate. Use it with the standard effects, or leave it off.");
    }

    private void CreateCompactUpscale()
    {
        var paths = _pipelinePaths!;
        var asset = SpirvAsset.Read(paths.Fsr1CompactCompute ??
            Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!, "fsr1-compact.comp.spv"), 5);
        if (!string.Equals(asset.Sha256, CompactUpscaleSha256, StringComparison.OrdinalIgnoreCase))
            throw new RenderContractException("GPU_PRESENT_SPATIAL_SHADER_UNSUPPORTED", "use the matching fixed fsr1-compact.comp.spv");
        _spatialShaderHash = asset.Sha256;
        _spatialPipeline = ComputePipeline(asset, _effectLayout);
    }
}
