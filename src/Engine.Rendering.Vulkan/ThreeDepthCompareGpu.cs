using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private bool _threeDepthComparisonSupported;
    private NativeImage? _threePostDepthFallback;
    private Sampler _threePostDepthSampler;

    private void EnsureThreePostDepthFallback(Texture2DAsset? asset, string name)
    {
        RequireThreeDepthCompareSource(asset, name);
        if (_threePostDepthFallback is not null) return;
        _threePostDepthFallback = CreateThreeDepthFallback(asset, name);
        _threePostDepthSampler = CreateImageSampler(asset!, compareDepth: true);
    }

    private static void RequireThreeDepthCompareSource(Texture2DAsset? asset, string name)
    {
        if (!RenderViews.IsFilteredDepthSlot(asset))
            throw new RenderContractException("THREE_DEPTH_COMPARE_SOURCE", $"Sampler '{name}' needs a filtered offscreen scene depth attachment.")
                { Hint = "Render a scene to a DepthTexture with LessEqualCompare, matching LinearFilter and clamp addressing." };
    }

    private NativeImage CreateThreeDepthFallback(Texture2DAsset? asset, string name)
    {
        RequireThreeDepthCompareSource(asset, name);
        if (!_threeDepthComparisonSupported)
        {
            var extended = new FormatProperties3 { SType = StructureType.FormatProperties3 };
            var properties = new FormatProperties2 { SType = StructureType.FormatProperties2, PNext = &extended };
            _vk.GetPhysicalDeviceFormatProperties2(_physical, _depthFormat, &properties);
            if ((extended.OptimalTilingFeatures & FormatFeatureFlags2.SampledImageDepthComparisonBit) == 0)
                throw new RenderContractException("THREE_DEPTH_COMPARE_DEVICE", $"The device cannot comparison-sample {_depthFormat} for '{name}'.")
                    { Hint = "Set both filters to NearestFilter. Keep LessEqualCompare and sampler2DShadow, or compare nearest depth taps in the shader." };
            _threeDepthComparisonSupported = true;
        }

        const ImageUsageFlags usage = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit;
        var image = Image(1, 1, _depthFormat, usage, ImageAspectFlags.DepthBit);
        try
        {
            Begin();
            Transition(image, ImageLayout.Undefined, ImageLayout.TransferDstOptimal, PipelineStageFlags.TopOfPipeBit,
                PipelineStageFlags.TransferBit, 0, AccessFlags.TransferWriteBit);
            var value = new ClearDepthStencilValue(0, 0);
            var range = new ImageSubresourceRange(ImageAspectFlags.DepthBit, 0, 1, 0, 1);
            _vk.CmdClearDepthStencilImage(_command, image.Handle, ImageLayout.TransferDstOptimal, &value, 1, &range);
            Transition(image, ImageLayout.TransferDstOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
                PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit,
                AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
            Submit();
            return image;
        }
        catch { Free(image); throw; }
    }

    private void DestroyThreePostDepthFallback()
    {
        if (_threePostDepthSampler.Handle != 0) { _vk.DestroySampler(_device, _threePostDepthSampler, null); Destroyed(); }
        if (_threePostDepthFallback is { } image) Free(image);
    }
}
