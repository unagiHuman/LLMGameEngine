using Engine.Rendering;
using ScreenEffectState = Engine.Three.Addons.ScreenEffectState;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class FullscreenTarget(string id, string resource, RenderPass pass, Framebuffer frame, NativeImage image, NativeBuffer buffer, bool imageOnly)
    {
        internal readonly string Id = id;
        internal readonly string Resource = resource;
        internal readonly RenderPass Pass = pass;
        internal PipelineStageFlags Readers;
        internal Pipeline Blend;
        internal string? BlendProgram;
        internal readonly Framebuffer Frame = frame;
        internal readonly NativeImage Image = image;
        internal NativeBuffer Buffer = buffer;
        internal readonly bool ImageOnly = imageOnly;
        internal bool Drawn, Pending;
    }

    private readonly Dictionary<(Format, PipelineStageFlags, bool), RenderPass> _fullscreenColorPasses = [];
    private readonly HashSet<string> _screenImages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FullscreenTarget> _fullscreenTargets = new(StringComparer.Ordinal);

    private bool CanAttachFullscreenImage(string resource, Format format, ImageUsageFlags usage, uint width, uint height)
    {
        if (width != _renderWidth || height != _renderHeight ||
            !_pipelinePaths!.ColorPipeline!.Passes.Any(p => p.Output == resource && p.Shader?.HasColorAttachment == true))
            return false;
        usage |= ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit;
        if (_vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D, ImageTiling.Optimal,
            usage, 0, out var limits) != Result.Success || width > limits.MaxExtent.Width || height > limits.MaxExtent.Height)
            return false;
        return true;
    }

    // Input is also a graph ordering edge. Only a live color/auxColor argument,
    // a non-image sample or a separate buffer consumer needs the Float4 store.
    private bool ImageOnlyColor(string resource)
    {
        var plan = _pipelinePaths!.ColorPipeline!;
        if (resource == plan.OutputResource || UpscaleBeforeDisplay || _pipelinePaths.DevelopmentNonfiniteCompute is not null ||
            plan.Histories.Any(h => h.Source == resource && !_bounceSources.ContainsKey(h.Resource)) || plan.MaterialInputs.Any(m => m.ResourceId == resource) ||
            plan.GeometryInputs.Any(g => g.ResourceId == resource || g.PreviousWorld?.ResourceId == resource))
            return false;
        foreach (var pass in plan.Passes)
        {
            if (pass.AuxiliaryInput == resource) return false;
            if (pass.Input == resource && (pass.Shader?.Program is not { } program ||
                !program.FullscreenFragment && !(program.UsesThreeGpuMath && program.EntryPoint == "threeComposerOutput") ||
                program.Parameters.Any(p => p.Name is "color" or "auxColor"))) return false;
            if (pass.Shader is null) continue;
            foreach (var input in pass.Shader.Program.ResourceData)
                if (pass.Samples[input.Name].Resource == resource && input.ThreeSampler is not { IsTarget: true })
                    return false;
        }
        return true;
    }

    // Only private, single-sampler edges can change representation. A shader
    // reading an auxiliary buffer or a public history still needs the Float4 ABI.
    private Format ScreenAttachmentFormat(string resource, ThreeImageSampler layout, Format original)
    {
        if (layout.Storage != ThreeImageStorage.ColorTarget || layout.Sampler.MipFilter != TextureMipFilter.None ||
            _pipelineBuffers.ContainsKey(resource)) return original;
        var plan = _pipelinePaths!.ColorPipeline!;
        var producer = plan.Passes.FirstOrDefault(p => p.Output == resource);
        if (producer?.Shader is not { HasColorAttachment: true } shader ||
            !producer.Id.StartsWith("user-three-composer-", StringComparison.Ordinal)) return original;
        var format = shader.Program.EntryPoint switch
        {
            ScreenEffectState.Reflection or ScreenEffectState.Bounce => Format.R8G8B8A8Unorm,
            ScreenEffectState.Visibility or ScreenEffectState.SsrBlend or ScreenEffectState.AoBlend => Format.R16G16B16A16Sfloat,
            _ => original
        };
        if (format == original || !ImageOnlyColor(resource)) return original;
        foreach (var pass in plan.Passes)
            if (pass.Shader is { } reader)
                foreach (var input in reader.Program.ResourceData)
                    if (pass.Samples[input.Name].Resource == resource && input.ThreeSampler != layout)
                        return original;
        return format;
    }

    private FullscreenTarget? CreateFullscreenTarget(EffectStep step)
    {
        if (step.Custom?.Shader?.HasColorAttachment != true || !_targetCopies.TryGetValue(step.Id, out var copies) ||
            copies.Count != 1 || _threeDataImages[copies[0]] is not { ColorAttachment: true } binding) return null;
        var image = binding.Storage.Image;
        var readers = PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;
        bool compact = _screenImages.Contains(step.Output);
        bool blend = compact && step.Custom.Shader.Program.EntryPoint is
            ScreenEffectState.SsrBlend or ScreenEffectState.AoBlend or ScreenEffectState.Bounce;
        if (compact)
        {
            // The direct presentation pass is a fragment reader, even when
            // the fallback OutputPass in the logical plan is compute.
            readers = PipelineStageFlags.FragmentShaderBit;
            foreach (var pass in _pipelinePaths!.ColorPipeline!.Passes)
                if (pass.Shader is { UsesFragmentStage: false } && pass.Samples.Values.Any(s => s.Resource == step.Output))
                    readers |= PipelineStageFlags.ComputeShaderBit;
        }
        var key = (image.Format, readers, blend);
        if (!_fullscreenColorPasses.TryGetValue(key, out var renderPass))
        {
            var color = new AttachmentDescription
            {
                Format = image.Format, Samples = SampleCountFlags.Count1Bit,
                LoadOp = AttachmentLoadOp.DontCare, StoreOp = AttachmentStoreOp.Store,
                StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare,
                InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.ShaderReadOnlyOptimal
            };
            var reference = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
            var subpass = new SubpassDescription
            {
                PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &reference
            };
            const PipelineStageFlags writer = PipelineStageFlags.ColorAttachmentOutputBit;
            // Discard the previous contents only after the last reader. The
            // outgoing dependency includes the final layout transition.
            SubpassDependency* dependencies = stackalloc SubpassDependency[2];
            dependencies[0] = new(Vk.SubpassExternal, 0, readers | writer | PipelineStageFlags.TransferBit,
                writer, 0, AccessFlags.ColorAttachmentWriteBit | (blend ? AccessFlags.ColorAttachmentReadBit : 0));
            dependencies[1] = new(0, Vk.SubpassExternal, writer, readers,
                AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);
            var create = new RenderPassCreateInfo
            {
                SType = StructureType.RenderPassCreateInfo, AttachmentCount = 1, PAttachments = &color,
                SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 2, PDependencies = dependencies
            };
            Check(_vk.CreateRenderPass(_device, in create, null, out renderPass), "CreateFullscreenColorPass");
            _fullscreenColorPasses.Add(key, renderPass);
            Created();
        }
        var view = image.View;
        var framebuffer = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo, RenderPass = renderPass, Layers = 1,
            Width = image.Width, Height = image.Height, AttachmentCount = 1, PAttachments = &view
        };
        bool imageOnly = ImageOnlyColor(step.Output);
        Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out var frame), "CreateFullscreenColorFramebuffer");
        Created();
        var target = new FullscreenTarget(step.Id, step.Output, renderPass, frame, image, _pipelineBuffers[step.Output], imageOnly)
        {
            Readers = readers,
            BlendProgram = blend ? step.Custom.Shader.Program.EntryPoint : null
        };
        _fullscreenTargets.Add(step.Id, target);
        return target;
    }

    // Preserve explicit tensor reads without replaying the frame, including
    // passes with time-varying inputs. Expand compact images only on demand.
    private void EnsureFullscreenTensors()
    {
        PrepareScreenReadback();
        if (!_fullscreenTargets.Values.Any(t => t.Pending)) return;
        Wait();
        Begin();
        foreach (var target in _fullscreenTargets.Values)
        {
            if (!target.Pending) continue;
            var image = target.Image;
            Transition(image, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
                target.Readers | PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.TransferBit,
                PipelineStageFlags.TransferBit, AccessFlags.ColorAttachmentWriteBit | AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit);
            var copy = new BufferImageCopy
            {
                ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
                ImageExtent = new(image.Width, image.Height, 1)
            };
            var source = image;
            if (image.Format != Format.R32G32B32A32Sfloat)
            {
                BeginScreenConversion();
                ConvertScreenTexels(image, _screenConversion!);
                EndScreenConversion();
                source = _screenConversion!;
            }
            _vk.CmdCopyImageToBuffer(_command, source.Handle, ImageLayout.TransferSrcOptimal, target.Buffer.Handle, 1, in copy);
            Transition(image, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal, PipelineStageFlags.TransferBit,
                target.Readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
            FiniteValidationBarrier(target.Buffer, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
                AccessFlags.TransferWriteBit, AccessFlags.MemoryReadBit);
        }
        Submit();
        foreach (var target in _fullscreenTargets.Values) target.Pending = false;
    }

    private void DestroyFullscreenTargets()
    {
        foreach (var target in _fullscreenTargets.Values)
        {
            if (target.Blend.Handle != 0)
            {
                _vk.DestroyPipeline(_device, target.Blend, null);
                Destroyed();
            }
            _vk.DestroyFramebuffer(_device, target.Frame, null);
            Destroyed();
        }
        _fullscreenTargets.Clear();
        _screenImages.Clear();
        foreach (var pass in _fullscreenColorPasses.Values)
        {
            _vk.DestroyRenderPass(_device, pass, null);
            Destroyed();
        }
        _fullscreenColorPasses.Clear();
    }
}
