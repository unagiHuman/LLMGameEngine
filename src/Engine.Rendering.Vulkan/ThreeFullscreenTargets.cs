using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class FullscreenTarget(string id, Framebuffer frame, NativeImage image, NativeBuffer buffer, bool imageOnly)
    {
        internal readonly string Id = id;
        internal readonly Framebuffer Frame = frame;
        internal readonly NativeImage Image = image;
        internal readonly NativeBuffer Buffer = buffer;
        internal readonly bool ImageOnly = imageOnly;
        internal bool Drawn, Pending;
    }

    private RenderPass _fullscreenColorPass;
    private readonly Dictionary<string, FullscreenTarget> _fullscreenTargets = new(StringComparer.Ordinal);

    private bool CanAttachFullscreenImage(string resource, Format format, ImageUsageFlags usage, uint width, uint height)
    {
        if (format != Format.R32G32B32A32Sfloat || width != _renderWidth || height != _renderHeight ||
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
            plan.Histories.Any(h => h.Source == resource) || plan.MaterialInputs.Any(m => m.ResourceId == resource) ||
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

    private bool CreateFullscreenTarget(EffectStep step)
    {
        if (step.Custom?.Shader?.HasColorAttachment != true || !_targetCopies.TryGetValue(step.Id, out var copies) ||
            copies.Count != 1 || _threeDataImages[copies[0]] is not { ColorAttachment: true } binding) return false;
        var image = binding.Storage.Image;
        if (_fullscreenColorPass.Handle == 0)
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
            const PipelineStageFlags readers = PipelineStageFlags.VertexShaderBit |
                PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;
            const PipelineStageFlags writer = PipelineStageFlags.ColorAttachmentOutputBit;
            // Discard the previous contents only after the last reader. The
            // outgoing dependency includes the final layout transition.
            SubpassDependency* dependencies = stackalloc SubpassDependency[2];
            dependencies[0] = new(Vk.SubpassExternal, 0, readers | writer | PipelineStageFlags.TransferBit,
                writer, 0, AccessFlags.ColorAttachmentWriteBit);
            dependencies[1] = new(0, Vk.SubpassExternal, writer, readers,
                AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);
            var create = new RenderPassCreateInfo
            {
                SType = StructureType.RenderPassCreateInfo, AttachmentCount = 1, PAttachments = &color,
                SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 2, PDependencies = dependencies
            };
            Check(_vk.CreateRenderPass(_device, in create, null, out _fullscreenColorPass), "CreateFullscreenColorPass");
            Created();
        }
        var view = image.View;
        var framebuffer = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo, RenderPass = _fullscreenColorPass, Layers = 1,
            Width = image.Width, Height = image.Height, AttachmentCount = 1, PAttachments = &view
        };
        bool imageOnly = ImageOnlyColor(step.Output);
        Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out var frame), "CreateFullscreenColorFramebuffer");
        Created();
        _fullscreenTargets.Add(step.Id, new(step.Id, frame, image, _pipelineBuffers[step.Output], imageOnly));
        return true;
    }

    // Preserve explicit tensor reads without replaying the frame, including
    // passes with time-varying inputs. Both resources have identical RGBA32F bits.
    private void EnsureFullscreenTensors()
    {
        if (!_fullscreenTargets.Values.Any(t => t.Pending)) return;
        Wait();
        Begin();
        foreach (var target in _fullscreenTargets.Values)
        {
            if (!target.Pending) continue;
            var image = target.Image;
            Transition(image, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
                PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit,
                AccessFlags.MemoryWriteBit, AccessFlags.TransferReadBit);
            var copy = new BufferImageCopy
            {
                ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
                ImageExtent = new(image.Width, image.Height, 1)
            };
            _vk.CmdCopyImageToBuffer(_command, image.Handle, ImageLayout.TransferSrcOptimal, target.Buffer.Handle, 1, in copy);
            Transition(image, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal, PipelineStageFlags.TransferBit,
                PipelineStageFlags.AllCommandsBit, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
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
            _vk.DestroyFramebuffer(_device, target.Frame, null);
            Destroyed();
        }
        _fullscreenTargets.Clear();
        if (_fullscreenColorPass.Handle == 0) return;
        _vk.DestroyRenderPass(_device, _fullscreenColorPass, null);
        _fullscreenColorPass = default;
        Destroyed();
    }
}
