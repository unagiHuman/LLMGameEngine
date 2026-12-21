using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // A sampled target follows the same writer and lifetime as the logical color
    // edge. Retain the buffer for history, validation, geometry and tensor reads.
    private readonly Dictionary<string, List<(string Resource, ThreeImageSampler Layout)>> _targetCopies =
        new(StringComparer.Ordinal);

    // Previous-frame buffers swap after submission. Upload the active read side
    // after history initialization/reset, before the first pass of the frame.
    private const string PreviousTargetImages = "history-inputs";

    // Images that already hold their buffer. A held writer leaves its buffer
    // unchanged, so a target that is not drawn this frame keeps its image, as a
    // WebGL render target keeps its last content.
    private readonly HashSet<NativeImage> _currentTargetImages = new(ReferenceEqualityComparer.Instance);

    // Render into level zero of the sampler's own mip chain. The full image
    // owns both views. The ordinary Forward graph sees only its level-zero
    // attachment, so its transitions never discard the other levels.
    private NativeImage? _resolvedPyramid;

    private static bool NeedsMipChain(ColorPipelinePlan plan)
    {
        foreach (var pass in plan.Passes)
        {
            if (pass.Shader is not { } shader) continue;
            foreach (var resource in shader.Program.ResourceData)
                if (resource.ThreeSampler is { IsTarget: true } sampler &&
                    sampler.Sampler.MipFilter != TextureMipFilter.None &&
                    pass.Samples[resource.Name].Resource == "extracted") return true;
        }
        return false;
    }

    private NativeImage? CreateResolvedPyramid(uint width, uint height)
    {
        if (!_gpuPresentation || !_allowImagePresentation || IsDeferred || _frameRecorder is not null ||
            _pipelinePaths?.ColorPipeline is not { } plan || _threeDirectMode is not null && _threeDirectBlocker is null ||
            !NeedsMipChain(plan)) return null;
        var format = HdrAttachmentFormat;
        const ImageUsageFlags usage = HdrAttachmentUsage | ImageUsageFlags.TransferDstBit;
        uint levels = 1u + (uint)System.Numerics.BitOperations.Log2(Math.Max(width, height));
        if (levels == 1 || _vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D,
            ImageTiling.Optimal, usage, 0, out var limits) != Result.Success || limits.MaxMipLevels < levels ||
            limits.MaxExtent.Width < width || limits.MaxExtent.Height < height) return null;

        var image = _resolvedPyramid = Image(width, height, format, usage, ImageAspectFlags.ColorBit, levels);
        var view = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = image.Handle,
            ViewType = ImageViewType.Type2D, Format = format, SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1) };
        Check(_vk.CreateImageView(_device, in view, null, out var attachment), "CreateResolvedAttachment");
        Created();
        image.AttachmentView = attachment;
        return new NativeImage { Handle = image.Handle, View = attachment, AttachmentView = attachment,
            Width = width, Height = height, Format = format, Aspect = image.Aspect, Allocation = image.Allocation };
    }

    private void GenerateResolvedMips(NativeImage image, PipelineStageFlags readers)
    {
        const PipelineStageFlags transfer = PipelineStageFlags.TransferBit;
        Transition(_color, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
            PipelineStageFlags.ColorAttachmentOutputBit | readers, transfer,
            AccessFlags.ColorAttachmentWriteBit | AccessFlags.ShaderReadBit, AccessFlags.TransferReadBit);
        var upper = new ImageMemoryBarrier
        {
            SType = StructureType.ImageMemoryBarrier, Image = image.Handle,
            SubresourceRange = new(ImageAspectFlags.ColorBit, 1, image.MipLevels - 1, 0, 1),
            OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.TransferDstOptimal,
            DstAccessMask = AccessFlags.TransferWriteBit,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored
        };
        _vk.CmdPipelineBarrier(_command, readers, transfer, 0, 0, null, 0, null, 1, in upper);
        RecordLinearMips(image, baseIsSource: true);
        Transition(_color, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal,
            transfer, readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
        upper.OldLayout = ImageLayout.TransferDstOptimal;
        upper.NewLayout = ImageLayout.ShaderReadOnlyOptimal;
        upper.SrcAccessMask = AccessFlags.TransferWriteBit;
        upper.DstAccessMask = AccessFlags.ShaderReadBit;
        _vk.CmdPipelineBarrier(_command, transfer, readers, 0, 0, null, 0, null, 1, in upper);
    }

    private void EnsureTargetImage(string resource, ThreeImageSampler layout)
    {
        if (_threeDataImages.ContainsKey((resource, layout)) || _bounceSources.ContainsKey(resource)) return;
        var plan = _pipelinePaths!.ColorPipeline!;
        bool resolved = resource == "extracted" && !IsDeferred;
        var definition = plan.Buffers.SingleOrDefault(b => b.Resource == resource);
        var history = plan.Histories.SingleOrDefault(h => h.Resource == resource);
        var size = history?.Extent.Resolve((int)_renderWidth, (int)_renderHeight) ??
            (definition is null ? ((int)_renderWidth, (int)_renderHeight) : TargetSize(definition, _resizedTargets));
        string writer = history is not null ? PreviousTargetImages : resolved ? "extract-pass" :
            plan.Passes.SingleOrDefault(p => p.OutputResources.Contains(resource))?.Id
                ?? throw new RenderContractException("THREE_TARGET_WRITER", resource);
        if (definition?.DataTexture is not null ||
            definition?.MipFilter == TextureMipFilter.None && layout.Sampler.MipFilter != TextureMipFilter.None ||
            (definition is null && (history is null || history.Space != ShaderSemantic.None)) != (layout.Storage == ThreeImageStorage.ColorTarget) ||
            ((definition?.Format ?? history?.Format) == RenderBufferFormat.Rgba16Float) != (layout.Storage == ThreeImageStorage.TargetHalf))
            throw new RenderContractException("THREE_TARGET_FORMAT", resource);
        if (BindSampleResult(plan, writer, resource, layout)) return;
        var binding = NewTargetImage(resource, layout, size, resolved, history is not null);
        _threeDataImages.Add((resource, layout), binding);
        if (ReferenceEquals(binding.Storage.Image, _color)) return;
        if (!_targetCopies.TryGetValue(writer, out var copies)) _targetCopies.Add(writer, copies = []);
        copies.Add((resource, layout));
    }

    private ThreeDataImageBinding NewTargetImage(string resource, ThreeImageSampler layout,
        (int Width, int Height) size, bool resolved, bool history = false)
    {
        uint width = (uint)size.Width, height = (uint)size.Height;
        var standard = ThreeDataImageFormat(layout.Storage).Format;
        var format = resolved ? _color.Format : ScreenAttachmentFormat(resource, layout, standard);
        bool mip = layout.Sampler.MipFilter != TextureMipFilter.None;
        uint levels = mip ? 1u + (uint)System.Numerics.BitOperations.Log2(Math.Max(width, height)) : 1u;
        // Numerical producers already generate the declared packed pyramid. Copy
        // those levels together so texelFetch and filtered reads see identical data.
        // Frame history stores only level zero. Rebuild the sampled chain
        // on its read side after the swap, including after a cold reset.
        bool blit = (resolved || history) && levels > 1;
        var usage = ThreeImageUsage(blit);
        var features = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
        if (layout.Sampler.UsesLinear || blit) features |= FormatFeatureFlags.SampledImageFilterLinearBit;
        if (blit) features |= FormatFeatureFlags.TransferSrcBit | FormatFeatureFlags.BlitSrcBit | FormatFeatureFlags.BlitDstBit;
        _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
        // Compact screen passes must draw directly into the sampled image.
        if (!resolved && format != standard)
            features |= FormatFeatureFlags.BlitSrcBit | FormatFeatureFlags.BlitDstBit | FormatFeatureFlags.ColorAttachmentBlendBit;
        bool attachment = !resolved && layout.Storage == ThreeImageStorage.ColorTarget && levels == 1 &&
            (properties.OptimalTilingFeatures & (FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit)) ==
                (FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit) &&
            CanAttachFullscreenImage(resource, format, usage, width, height);
        if (!resolved && format != standard && !attachment)
            throw new RenderContractException("THREE_TARGET_IMAGE_FORMAT", resource);
        if (!resolved && format != standard) _screenImages.Add(resource);
        if (attachment) usage |= ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit;
        if ((properties.OptimalTilingFeatures & features) != features ||
            _vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D, ImageTiling.Optimal,
                usage, 0, out var limits) != Result.Success || limits.MaxMipLevels < levels ||
            limits.MaxExtent.Width < width || limits.MaxExtent.Height < height)
            throw new RenderContractException("THREE_TARGET_IMAGE_FORMAT", $"{resource}: {width}x{height} {format}, {levels} levels, {features}.");
        ValidateTextureAnisotropy(layout.Sampler, resource);
        var copies = new BufferImageCopy[resolved ? 0 : history ? 1 : levels];
        ulong offset = 0;
        for (int i = 0; i < copies.Length; i++)
        {
            uint w = Math.Max(1, width >> i), h = Math.Max(1, height >> i);
            copies[i] = new() { BufferOffset = offset, ImageSubresource = new(ImageAspectFlags.ColorBit, (uint)i, 0, 1),
                ImageExtent = new(w, h, 1) };
            offset = checked(offset + (ulong)w * h * (uint)ThreeDataImageFormat(layout.Storage).Stride);
        }
        var image = resolved && levels == 1 ? _color :
            resolved && _resolvedPyramid is { } chain && chain.MipLevels == levels ? chain :
            Image(width, height, format, usage,
            ImageAspectFlags.ColorBit, levels, memoryKind: RenderMemoryKind.AuthorTargets);
        try
        {
            var sampler = CreateImageSampler(layout.Sampler, (int)levels, mip,
                mipLodBias: ThreeMipBias(DeviceInfo.VendorId, layout.Sampler));
            return new(new(image, copies, 0), sampler, attachment);
        }
        catch
        {
            if (image != _color && image != _resolvedPyramid) Free(image);
            throw;
        }
    }

    private void FreeTargetImage(ThreeDataImageBinding binding)
    {
        _vk.DestroySampler(_device, binding.Sampler, null);
        Destroyed();
        if (binding.Storage.Image != _color && binding.Storage.Image != _resolvedPyramid) Free(binding.Storage.Image);
    }

    private void RecordTargetImages(string writer)
    {
        if (!_targetCopies.TryGetValue(writer, out var copies)) return;
        // Held or bypassed draws still update their images from the buffer.
        NativeImage? rendered = null;
        if (_fullscreenTargets.TryGetValue(writer, out var target) && target.Drawn)
        {
            target.Drawn = false;
            _currentTargetImages.Remove(target.Image);
            if (copies.Count == 1) return;
            rendered = target.Image;
        }
        bool unchanged = _colorTargetsInitialized && _activeColorSchedule is { } schedule &&
            schedule.Held.TryGetValue(writer, out var held) && Array.TrueForAll(held, output => output.Source is null);
        foreach (var key in copies)
        {
            var storage = _threeDataImages[key].Storage;
            var image = storage.Image;
            if (ReferenceEquals(rendered, image)) continue;
            if (!unchanged) _currentTargetImages.Remove(image);
            else if (!_currentTargetImages.Add(image)) continue;
            string? timing = RecordingGpuWork && writer != "extract-pass" ? "target-copy/" + key.Resource : null;
            if (timing != null) BeginGpuWork(timing, statistics: false);
            const PipelineStageFlags readers = PipelineStageFlags.VertexShaderBit |
                PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;
            if (image == _resolvedPyramid)
            {
                GenerateResolvedMips(image, readers);
                rendered = image;
                continue;
            }
            // Overwrite the complete pyramid. Wait for previous readers even though
            // the old contents are discarded, including on a reused command slot.
            Transition(image, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
                readers, PipelineStageFlags.TransferBit, 0, AccessFlags.TransferWriteBit);
            var subresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
            var extent = new Extent3D(image.Width, image.Height, 1);
            if (writer == "extract-pass")
            {
                Transition(_color, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
                    PipelineStageFlags.ColorAttachmentOutputBit | EffectStage("compute"), PipelineStageFlags.TransferBit,
                    AccessFlags.ColorAttachmentWriteBit | AccessFlags.ShaderReadBit, AccessFlags.TransferReadBit);
                var region = new ImageCopy { SrcSubresource = subresource, DstSubresource = subresource, Extent = extent };
                _vk.CmdCopyImage(_command, _color.Handle, ImageLayout.TransferSrcOptimal, image.Handle,
                    ImageLayout.TransferDstOptimal, 1, in region);
                Transition(_color, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal,
                    PipelineStageFlags.TransferBit, readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
            }
            else
            {
                var buffer = _pipelineBuffers[key.Resource];
                FiniteValidationBarrier(buffer, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit,
                    AccessFlags.MemoryWriteBit, AccessFlags.TransferReadBit);
                if (timing != null) BeginGpuWork("buffer-to-image/" + key.Resource, statistics: false);
                if (_screenImages.Contains(key.Resource) && image.Format != Format.R32G32B32A32Sfloat)
                {
                    // A scheduled hold/copy replaces a quad with a Float4 buffer producer.
                    BeginScreenConversion();
                    _vk.CmdCopyBufferToImage(_command, buffer.Handle, _screenConversion!.Handle,
                        ImageLayout.TransferDstOptimal, 1, in storage.Copies[0]);
                    EndScreenConversion();
                    ConvertScreenTexels(_screenConversion, image);
                }
                else
                {
                    fixed (BufferImageCopy* regions = storage.Copies)
                        _vk.CmdCopyBufferToImage(_command, buffer.Handle, image.Handle, ImageLayout.TransferDstOptimal,
                            (uint)storage.Copies.Length, regions);
                }
                if (timing != null) EndGpuWork("buffer-to-image/" + key.Resource, -1);
                FiniteValidationBarrier(buffer, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
                    AccessFlags.TransferReadBit, AccessFlags.MemoryWriteBit);
            }
            if (storage.GenerateMips && image.MipLevels > 1) RecordLinearMips(image);
            Transition(image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.TransferBit, readers, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
            if (timing != null) EndGpuWork(timing, -1);
        }
    }

    private void WriteTargetDescriptor(DescriptorSet set, uint slot, string resource, ThreeImageSampler layout)
    {
        var descriptor = ThreeImageDescriptor(resource, layout);
        var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = slot,
            DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &descriptor };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }
}
