using System.Numerics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private Sampler _transmissionSampler;
    private NativeImage? _transmissionDepth;

    private void PrepareTransmissionDepthPhase()
    {
        const ImageUsageFlags usage = ImageUsageFlags.TransferDstBit | ImageUsageFlags.DepthStencilAttachmentBit;
        var query = _vk.GetPhysicalDeviceImageFormatProperties(_physical, _mainDepthFormat, ImageType.Type2D,
            ImageTiling.Optimal, usage, 0, out var limits);
        if (query != Result.Success || limits.MaxExtent.Width < _renderWidth || limits.MaxExtent.Height < _renderHeight)
            throw new RenderContractException("MATERIAL_TRANSMISSION_DEPTH_FORMAT", "A writable copy of the opaque depth attachment is required.");
        var depth = Image(_renderWidth, _renderHeight, _mainDepthFormat, usage, ImageAspectFlags.DepthBit);
        try
        {
            CreateTransparentLoadPass(depth);
            _transmissionDepth = depth;
        }
        catch
        {
            DestroyTransparentLoadPass();
            Free(depth);
            throw;
        }
    }

    private void RecordTransmissionDepthSnapshot()
    {
        var copy = new ImageCopy
        {
            SrcSubresource = new(ImageAspectFlags.DepthBit, 0, 0, 1),
            DstSubresource = new(ImageAspectFlags.DepthBit, 0, 0, 1),
            Extent = new(_renderWidth, _renderHeight, 1)
        };
        _vk.CmdCopyImage(_command, _depth.Handle, ImageLayout.TransferSrcOptimal, _transmissionDepth!.Handle,
            ImageLayout.TransferDstOptimal, 1, in copy);
    }

    private bool CanUseStandardTransmission => _pipelineSettings is not null && !IsDeferred &&
        !UsesForwardSurfaceData && !UsesOpaqueDepthPhase && !UsesPremultipliedLayer && !UsesSortedAlphaLayer &&
        Msaa == RenderMsaaSamples.Disabled && !_usesMotion &&
        _materialProgramLibrary is null && !_mayReadOpaqueColor && !_mayReadOpaqueViewDepth;

    private void ValidateTransmissionScene(ForwardScene scene)
    {
        if (_threeVolume && (scene.Views is not null || IsDeferred || UsesForwardSurfaceData || UsesOpaqueDepthPhase ||
            _mayReadOpaqueViewDepth || Msaa != RenderMsaaSamples.Disabled || _usesMotion || UsesStencil || UsesSortedAlphaLayer ||
            UsesPremultipliedLayer))
            throw new RenderContractException("THREE_VOLUME_TARGET",
                "Positive thickness requires single-view HDR Forward without MSAA, temporal guides, stencil, separate layers or opaque depth reads.");
        if (!scene.Materials.Any(material => material.PbrMaps?.UsesTransmission == true)) return;
        if (!CanUseStandardTransmission || scene.Views is not null)
            throw new RenderContractException("MATERIAL_TRANSMISSION_TARGET",
                "Transmission requires the Windows single-view HDR Forward target without MSAA, temporal guides or custom material layers.");
        if (scene.Materials.Any(material => material.PbrMaps?.UsesTransmission == true
                ? material.RasterState.DepthWrite == true
                : material.Blend != ForwardMaterialBlend.Opaque))
            throw new RenderContractException("MATERIAL_TRANSMISSION_MIXED_LAYER",
                "The transmission phase supports opaque and transmissive queues and derives depth writes from the material blend mode.");
    }

    private NativeImage CreateTransmissionSnapshot(Format? resolveFormat = null)
    {
        var format = resolveFormat ?? _color.Format;
        var usage = ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit;
        if (resolveFormat.HasValue) usage |= ImageUsageFlags.ColorAttachmentBit;
        const FormatFeatureFlags required = FormatFeatureFlags.BlitSrcBit | FormatFeatureFlags.BlitDstBit |
            FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit;
        uint mips = (uint)BitOperations.Log2(Math.Max(_renderWidth, _renderHeight)) + 1;
        _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var features);
        var result = _vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D,
            ImageTiling.Optimal, usage, 0, out var limits);
        if (result != Result.Success || (features.OptimalTilingFeatures & required) != required ||
            limits.MaxMipLevels < mips || limits.MaxExtent.Width < _renderWidth || limits.MaxExtent.Height < _renderHeight)
            throw new RenderContractException("MATERIAL_TRANSMISSION_MIP_FORMAT",
                $"The device cannot generate and linearly sample {_renderWidth}x{_renderHeight} opaque HDR color with {mips} mip levels.");
        if (_transmissionSampler.Handle == 0)
        {
            var sampler = new SamplerCreateInfo
            {
                SType = StructureType.SamplerCreateInfo, MinFilter = Filter.Linear, MagFilter = Filter.Linear,
                MipmapMode = SamplerMipmapMode.Linear, AddressModeU = SamplerAddressMode.ClampToEdge,
                AddressModeV = SamplerAddressMode.ClampToEdge, AddressModeW = SamplerAddressMode.ClampToEdge,
                MaxLod = mips - 1
            };
            CandidateCheck(_vk.CreateSampler(_device, in sampler, null, out _transmissionSampler), "CreateTransmissionSampler");
            Created();
        }
        return Image(_renderWidth, _renderHeight, format, usage, ImageAspectFlags.ColorBit, mips);
    }

    private void BindTransmissionSnapshot(PbrTarget target)
    {
        var image = _opaqueColorCopy!;
        if (ReferenceEquals(target.OpaqueColor, image)) return;
        var sampled = new DescriptorImageInfo { ImageView = image.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        var sampler = new DescriptorImageInfo { Sampler = _transmissionSampler };
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[2]
        {
            new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 11,
                DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &sampled },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 14,
                DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &sampler }
        };
        _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);
        target.OpaqueColor = image;
    }

    // Single-layer color image. All levels enter and leave in TransferDstOptimal.
    private void RecordLinearMips(NativeImage image, bool baseIsSource = false)
    {
        int width = (int)image.Width, height = (int)image.Height;
        for (uint level = 1; level < image.MipLevels; level++)
        {
            if (!baseIsSource || level > 1)
                TransitionBlitMip(image, level - 1, ImageLayout.TransferDstOptimal, ImageLayout.TransferSrcOptimal,
                    AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit);
            int nextWidth = Math.Max(1, width / 2), nextHeight = Math.Max(1, height / 2);
            var blit = new ImageBlit
            {
                SrcSubresource = new(ImageAspectFlags.ColorBit, level - 1, 0, 1),
                DstSubresource = new(ImageAspectFlags.ColorBit, level, 0, 1)
            };
            blit.SrcOffsets[1] = new(width, height, 1);
            blit.DstOffsets[1] = new(nextWidth, nextHeight, 1);
            _vk.CmdBlitImage(_command, image.Handle, ImageLayout.TransferSrcOptimal, image.Handle,
                ImageLayout.TransferDstOptimal, 1, &blit, Filter.Linear);
            if (!baseIsSource || level > 1)
                TransitionBlitMip(image, level - 1, ImageLayout.TransferSrcOptimal, ImageLayout.TransferDstOptimal,
                    AccessFlags.TransferReadBit, AccessFlags.TransferWriteBit);
            width = nextWidth;
            height = nextHeight;
        }
    }

    private void TransitionBlitMip(NativeImage image, uint level, ImageLayout before, ImageLayout after,
        AccessFlags source, AccessFlags destination)
    {
        var barrier = new ImageMemoryBarrier
        {
            SType = StructureType.ImageMemoryBarrier, Image = image.Handle, SubresourceRange = new(ImageAspectFlags.ColorBit, level, 1, 0, 1),
            OldLayout = before, NewLayout = after, SrcAccessMask = source, DstAccessMask = destination,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored
        };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, in barrier);
    }

    private static ulong HdrImageBytes(NativeImage image)
    {
        uint bytesPerPixel = image.Format == Format.R16G16B16A16Sfloat ? 8u : 16u;
        ulong bytes = 0;
        for (int level = 0; level < image.MipLevels; level++)
            bytes += (ulong)Math.Max(1u, image.Width >> level) * Math.Max(1u, image.Height >> level) * bytesPerPixel;
        return bytes;
    }

    private void RecordTransmissionMaterials(ForwardScene scene, DescriptorSet frame, List<ForwardInstance> instances, ref int draws)
    {
        var offsets = new Dictionary<uint, int>();
        for (int i = 0; i < ForwardGeometryVisibleCount; i++)
            if (scene.Materials[instances[i].MaterialIndex].PbrMaps?.UsesTransmission == true)
                offsets.Add(instances[i].ObjectId, i);
        Pipeline pipeline = default;
        foreach (var instance in RenderSceneTransparency.SortValidated(scene, offsets.Values.Select(index => instances[index]), transmission: true))
            DrawForwardMaterial(scene, frame, instance, offsets[instance.ObjectId], 1, ref pipeline, ref draws);
    }
}
