using Engine.Rendering;
using ScreenEffectState = Engine.Three.Addons.ScreenEffectState;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Trace is the only reader of the previous reflection. It finishes before the
    // bounce attachment is overwritten, so the same image holds both generations.
    // Keep the two small buffer identities for the existing history receipts.
    private readonly Dictionary<string, string> _bounceSources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bounceTokens = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bounceClears = new(StringComparer.Ordinal);

    private void SelectBounceImages(ColorPipelinePlan plan)
    {
        foreach (var h in plan.Histories)
        {
            if (h.Initial != default || h.Extent != RenderBufferExtent.Render ||
                plan.MaterialInputs.Any(m => m.ResourceId == h.Resource) ||
                plan.GeometryInputs.Any(g => g.ResourceId == h.Resource || g.PreviousWorld?.ResourceId == h.Resource)) continue;
            var writer = plan.Passes.FirstOrDefault(p => p.Output == h.Source);
            if (writer?.Shader is not { HasColorAttachment: true, Program.EntryPoint: ScreenEffectState.Bounce } ||
                !writer.Id.StartsWith("user-three-composer-", StringComparison.Ordinal)) continue;
            var readers = plan.Passes.Where(p => p.Samples.Values.Any(s => s.Resource == h.Resource)).ToArray();
            if (readers is not [var trace] || trace.Shader?.Program.EntryPoint != ScreenEffectState.Reflection ||
                trace.Samples.GetValueOrDefault("prior")?.Resource != h.Resource ||
                trace.Shader.Program.Resources.FirstOrDefault(r => r.Name == "prior")?.ThreeSampler is not { } layout ||
                !plan.Passes.TakeWhile(p => p != writer).Contains(trace) ||
                !plan.Passes.Any(p => p.Shader?.Program.EntryPoint == ScreenEffectState.SsrBlend &&
                    p.Samples.GetValueOrDefault("bounceMap")?.Resource == h.Source)) continue;

            _bounceSources.Add(h.Resource, h.Source);
            if (ScreenAttachmentFormat(h.Source, layout, Format.R32G32B32A32Sfloat) != Format.R8G8B8A8Unorm)
            {
                _bounceSources.Remove(h.Resource);
                continue;
            }
            _bounceTokens.Add(h.Resource);
            _bounceTokens.Add(h.NextResource);
        }
    }

    // A skipped quad still has a statically bound descriptor. Initialize it once,
    // including when an empty selection suppresses both blur draws on frame one.
    private void InitializeScreenImages()
    {
        if (_screenImages.Count == 0 || _colorTargetsInitialized && _bounceClears.Count == 0) return;
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        ClearColorValue clear = default;
        foreach (var target in _fullscreenTargets.Values)
        {
#if SHADER_DEVELOPMENT_WORKER
            // A donated reflection is already in the sampled layout, even if
            // the new renderer's first frame does not update the reflection.
            if (!_colorTargetsInitialized && _bounceSources.ContainsValue(target.Resource) &&
                !_bounceClears.Contains(target.Resource)) continue;
#endif
            if (target.Image.Format == Format.R32G32B32A32Sfloat ||
                !_bounceClears.Contains(target.Resource) && (_colorTargetsInitialized || !OmitSsrStage(target.Id))) continue;
            Transition(target.Image, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
                PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
                0, AccessFlags.TransferWriteBit);
            _vk.CmdClearColorImage(_command, target.Image.Handle, ImageLayout.TransferDstOptimal, &clear, 1, &range);
            Transition(target.Image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.TransferBit, target.Readers,
                AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
            target.Pending = true;
        }
        _bounceClears.Clear();
    }

#if SHADER_DEVELOPMENT_WORKER
    // A private candidate owns its history, including when validation rejects
    // it. Copy the pixels, then restore the donor for another frame.
    private void CopyBounceImage(FullscreenTarget source, FullscreenTarget target)
    {
        const PipelineStageFlags transfer = PipelineStageFlags.TransferBit;
        Transition(source.Image, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
            source.Readers | PipelineStageFlags.ColorAttachmentOutputBit | transfer, transfer,
            AccessFlags.ColorAttachmentWriteBit | AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit);
        Transition(target.Image, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
            PipelineStageFlags.TopOfPipeBit, transfer, 0, AccessFlags.TransferWriteBit);
        var layer = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
        var region = new ImageCopy(layer, default, layer, default, new(target.Image.Width, target.Image.Height, 1));
        _vk.CmdCopyImage(_command, source.Image.Handle, ImageLayout.TransferSrcOptimal,
            target.Image.Handle, ImageLayout.TransferDstOptimal, 1, in region);
        Transition(source.Image, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal,
            transfer, source.Readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
        Transition(target.Image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
            transfer, target.Readers, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        _bounceClears.Remove(target.Resource);
        target.Pending = true;
    }
#endif

    // Only explicit tensor access or a schedule which may copy a retained color
    // needs the Float4 ABI. Expand the stored texels, without replaying any pass.
    private NativeImage? _screenConversion;

    private void PrepareScreenReadback()
    {
        if (_screenImages.Count == 0 || _screenConversion is not null) return;
        Wait();
        foreach (var target in _fullscreenTargets.Values)
        {
            if (!_screenImages.Contains(target.Resource)) continue;
            ulong bytes = (ulong)target.Image.Width * target.Image.Height * 16;
            if (target.Buffer.Bytes == bytes) continue;
            var buffer = Buffer(bytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit |
                BufferUsageFlags.TransferSrcBit, BufferMemoryRole.GpuStorage, memoryKind: RenderMemoryKind.AuthorTargets);
            // Other slots can still refer to the unused 16-byte descriptor.
            // It remains owned by the renderer until device teardown.
            target.Buffer = _pipelineBuffers[target.Resource] = buffer;
            var descriptor = new DescriptorBufferInfo(buffer.Handle, 0, buffer.Bytes);
            var write = new WriteDescriptorSet
            {
                SType = StructureType.WriteDescriptorSet, DstSet = _effectSets[target.Id], DstBinding = 2,
                DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &descriptor
            };
            _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
        }
        _screenConversion = Image(_renderWidth, _renderHeight, Format.R32G32B32A32Sfloat,
            ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit, ImageAspectFlags.ColorBit);
    }

    private void BeginScreenConversion()
    {
        Transition(_screenConversion!, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
            PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, 0, AccessFlags.TransferWriteBit);
    }

    private void EndScreenConversion()
    {
        Transition(_screenConversion!, ImageLayout.TransferDstOptimal, ImageLayout.TransferSrcOptimal,
            PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit);
    }

    private void ConvertScreenTexels(NativeImage source, NativeImage destination)
    {
        var layer = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
        var region = new ImageBlit { SrcSubresource = layer, DstSubresource = layer };
        region.SrcOffsets[1] = new((int)source.Width, (int)source.Height, 1);
        region.DstOffsets[1] = region.SrcOffsets[1];
        _vk.CmdBlitImage(_command, source.Handle, ImageLayout.TransferSrcOptimal, destination.Handle,
            ImageLayout.TransferDstOptimal, 1, &region, Filter.Nearest);
    }
}
