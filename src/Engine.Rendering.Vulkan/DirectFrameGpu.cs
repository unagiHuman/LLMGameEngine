using Engine.Rendering;
using Silk.NET.Vulkan;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private void CreatePresentation(ImagePresentation plan)
    {
        _presentation = plan;
        if (UpscaleBeforeDisplay && !_targetCopies.ContainsKey("extract-pass") &&
            _effectSteps.Any(step => step.Id == DisplayHdrUpscalePass && step.Input == "extracted"))
            plan.HdrInput = ComputePipeline(DirectFrameShaders.HdrInput, _effectLayout);
        if (!plan.Tiled) plan.Output = CreatePass(Format.R8G8B8A8Unorm);
        if (plan.Count > 1) plan.Intermediate = CreatePass(Format.R32G32B32A32Sfloat);
        bool tiled = plan.Tiled;
        var stage = tiled ? ShaderStageFlags.ComputeBit : ShaderStageFlags.FragmentBit;
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[2];
        bindings[0] = new(0, DescriptorType.SampledImage, 1, ShaderStageFlags.FragmentBit);
        bindings[1] = new(1, DescriptorType.StorageBuffer, 1, stage);
        var descriptor = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 2, PBindings = bindings };
        Check(CreateBudgetDescriptorSetLayout(_device, in descriptor, null, out plan.Binding), "DisplayBinding");
        Created();
        DescriptorSetLayout* sets = stackalloc DescriptorSetLayout[2];
        sets[0] = plan.Binding;
        if (tiled) sets[1] = DisplayLayout();
        var range = new PushConstantRange(stage, 0, (uint)sizeof(EffectParameters));
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = tiled ? 2u : 1u, PSetLayouts = sets, PushConstantRangeCount = 1, PPushConstantRanges = &range };
        Check(CreateBudgetPipelineLayout(_device, in layout, null, out plan.Layout), "DisplayPipelineLayout");
        Created();
        uint count = (uint)plan.Count;
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new(DescriptorType.SampledImage, count);
        sizes[1] = new(DescriptorType.StorageBuffer, count);
        var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = count, PoolSizeCount = 2, PPoolSizes = sizes };
        Check(CreateBudgetDescriptorPool(_device, in pool, null, out plan.Pool), "DisplayPool");
        Created();

        var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = plan.Pool, DescriptorSetCount = 1, PSetLayouts = sets };
        var source = plan.Source ?? _color;
        var pixels = plan.Source is null ? _pipelineBuffers[plan.Input] : _defaultFxaaPacked ?? _pipelineBuffers["packed"];
        var buffer = new DescriptorBufferInfo(pixels.Handle, 0, plan.Source is null ? pixels.Bytes : 16UL);
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[2];
        for (int i = 0; i < plan.Count; i++)
        {
            bool last = i + 1 == plan.Count;
            var pass = last ? plan.Output : plan.Intermediate;
            var shader = plan.Shader(i);
            plan.Pipelines[i] = tiled ? ComputePipeline(shader, plan.Layout) : Pipeline(ThreeSampleShaders.Vertex, shader, pass, plan.Layout, false, false,
                sceneBackground: true, rasterState: new(ForwardSide.Double, false));
            Check(_vk.AllocateDescriptorSets(_device, in allocate, out plan.Sets[i]), "DisplaySet");
            Created();
            var image = new DescriptorImageInfo { ImageView = source.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = plan.Sets[i], DescriptorCount = 1,
                DescriptorType = DescriptorType.SampledImage, PImageInfo = &image };
            writes[1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = plan.Sets[i], DstBinding = 1,
                DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &buffer };
            _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);
            if (last) break;
            // Keep exact filtered edge decisions. A half-float rounding at the
            // FXAA threshold can otherwise switch an entire neighborhood.
            source = plan.Images[i] = Image(plan.Width, plan.Height, Format.R32G32B32A32Sfloat,
                ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit, ImageAspectFlags.ColorBit,
                memoryKind: RenderMemoryKind.EngineTargets);
            plan.Frames[i] = DisplayFramebuffer(pass, source);
        }

        RenderPass CreatePass(Format format)
        {
            var attachment = Attachment(format, ImageLayout.ColorAttachmentOptimal);
            attachment.LoadOp = AttachmentLoadOp.DontCare;
            var reference = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
            var subpass = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics,
                ColorAttachmentCount = 1, PColorAttachments = &reference };
            var create = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo,
                AttachmentCount = 1, PAttachments = &attachment, SubpassCount = 1, PSubpasses = &subpass };
            Check(_vk.CreateRenderPass(_device, in create, null, out RenderPass pass), "DisplayPass");
            Created();
            return pass;
        }
    }

    private Framebuffer DisplayFramebuffer(RenderPass pass, NativeImage target)
    {
        var view = target.View;
        var create = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = pass,
            Width = target.Width, Height = target.Height, Layers = 1, AttachmentCount = 1, PAttachments = &view };
        Check(_vk.CreateFramebuffer(_device, in create, null, out Framebuffer frame), "DisplayFramebuffer");
        Created();
        return frame;
    }

    private void AttachPresentation(SharedProducerSlot slot, uint width, uint height)
    {
        if (_presentation is null) return;
        slot.Attachment = new NativeImage { Handle = slot.Image, View = slot.DisplayView,
            Format = Format.R8G8B8A8Unorm, Aspect = ImageAspectFlags.ColorBit, Width = width, Height = height };
        if (!_presentation.Tiled) slot.Frame = DisplayFramebuffer(_presentation.Output, slot.Attachment);
    }

    private void DestroyPresentation()
    {
        if (_presentation is not { } plan) return;
        foreach (var slot in _sharedSlots)
        {
            if (slot.Attachment is not null && _overlayTargets.Remove(slot.Attachment, out var overlay))
            {
                _vk.DestroyFramebuffer(_device, overlay.Framebuffer, null); Destroyed();
                _vk.DestroyImageView(_device, overlay.View, null); Destroyed();
            }
            if (slot.Frame.Handle != 0) { _vk.DestroyFramebuffer(_device, slot.Frame, null); Destroyed(); }
        }
        if (plan.HdrInput.Handle != 0) { _vk.DestroyPipeline(_device, plan.HdrInput, null); Destroyed(); }
        foreach (var frame in plan.Frames)
            if (frame.Handle != 0) { _vk.DestroyFramebuffer(_device, frame, null); Destroyed(); }
        foreach (var pipeline in plan.Pipelines)
            if (pipeline.Handle != 0) { _vk.DestroyPipeline(_device, pipeline, null); Destroyed(); }
        if (plan.Pool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, plan.Pool, null); Destroyed();
            foreach (var set in plan.Sets) if (set.Handle != 0) Destroyed();
        }
        if (plan.Layout.Handle != 0) { _vk.DestroyPipelineLayout(_device, plan.Layout, null); Destroyed(); }
        if (plan.Binding.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, plan.Binding, null); Destroyed(); }
        if (plan.Intermediate.Handle != 0) { _vk.DestroyRenderPass(_device, plan.Intermediate, null); Destroyed(); }
        if (plan.Output.Handle != 0) { _vk.DestroyRenderPass(_device, plan.Output, null); Destroyed(); }
        foreach (var image in plan.Images) if (image is not null) Free(image);
        _presentation = null;
    }

    private void DispatchDisplayInput(ImagePresentation plan)
    {
        var p = new EffectParameters { Width = _renderWidth, Height = _renderHeight,
            OutWidth = plan.Width, OutHeight = plan.Height };
        var set = FrameEffectSet(DisplayHdrUpscalePass);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, plan.HdrInput);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _effectLayout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, _effectLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(EffectParameters), &p);
        BudgetDispatch(_command, (p.OutWidth + 7) / 8, (p.OutHeight + 7) / 8, 1);
    }

    private void DrawPresentation(string id, SharedGpuPublication target, ForwardFrameInput input, ref int draws)
    {
        var plan = _presentation!;
        int index = plan.Index(id);
        bool last = index + 1 == plan.Count;
        var slot = target.Slot;
        var image = last ? slot.Attachment! : plan.Images[index]!;
        if (plan.Tiled)
        {
            ValidateSharedGpuPublication(target);
            SharedGpuNative.Barrier(_vk, _command, slot.Image,
                slot.Initialized ? ImageLayout.General : ImageLayout.Undefined, ImageLayout.General,
                slot.Initialized ? SlotAcquireFamily : SharedGpuNative.IgnoredFamily,
                slot.Initialized ? SlotOwnerFamily : SharedGpuNative.IgnoredFamily,
                0, AccessFlags.ShaderWriteBit, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.ComputeShaderBit);
            var values = new EffectParameters { Width = plan.Width, Height = plan.Height, Mode = (uint)plan.First, Exposure = plan.Exposure ?? 1 };
            _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, plan.Pipelines[index]);
            _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, plan.Layout, 0, 1, in plan.Sets[index], 0, null);
            BindDisplayImage(plan.Layout, target);
            _vk.CmdPushConstants(_command, plan.Layout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(EffectParameters), &values);
            BudgetDispatch(_command, (plan.Width + 15) / 16, (plan.Height + 15) / 16, 1);
            if (input.Overlay is { Quads.Count: > 0 })
                Transition(image, ImageLayout.General, ImageLayout.ColorAttachmentOptimal, PipelineStageFlags.ComputeShaderBit,
                    SampleWriter, AccessFlags.ShaderWriteBit, SampleBlend);
            return;
        }
        if (last)
        {
            ValidateSharedGpuPublication(target);
            if (slot.Initialized)
                SharedGpuNative.Barrier(_vk, _command, slot.Image, ImageLayout.General, ImageLayout.General,
                    SlotAcquireFamily, SlotOwnerFamily, 0, AccessFlags.ColorAttachmentWriteBit,
                    PipelineStageFlags.TopOfPipeBit, SampleWriter);
            Transition(image, slot.Initialized ? ImageLayout.General : ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal,
                PipelineStageFlags.TopOfPipeBit, SampleWriter, 0, AccessFlags.ColorAttachmentWriteBit);
        }
        else
            Transition(image, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal,
                SampleReader, SampleWriter, 0, AccessFlags.ColorAttachmentWriteBit);

        var begin = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo,
            RenderPass = last ? plan.Output : plan.Intermediate, Framebuffer = last ? slot.Frame : plan.Frames[index],
            RenderArea = new(default, new(image.Width, image.Height)) };
        _vk.CmdBeginRenderPass(_command, in begin, SubpassContents.Inline);
        Viewport(image.Width, image.Height);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, plan.Pipelines[index]);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, plan.Layout, 0, 1, in plan.Sets[index], 0, null);
        var mode = index == 0 ? plan.First : id == ResizePass ? DisplayOp.Scale : DisplayOp.Fxaa;
        if (index == 0 && plan.Composer is { } composer &&
            !(_colorUniformValues[composer][THREE.WebGLRenderer.ComposerOutputUniform][0] > .5f))
            mode = DisplayOp.Copy;
        var settings = _pipelineSettings;
        var p = new EffectParameters
        {
            Width = plan.Width, Height = plan.Height, OutWidth = image.Width, OutHeight = image.Height,
            Mode = (uint)mode, UiCount = index == 0 && plan.Source is null ? 1u : 0u,
            Pad0 = plan.First == DisplayOp.Fxaa && plan.Source == _color ? 2u : index == 0 && plan.Bloom ? 1u : 0u, Pad1 = last ? 0u : 1u,
            Threshold = settings?.BloomThreshold ?? 0, Intensity = settings?.BloomIntensity ?? 0,
            Exposure = plan.Exposure ?? settings?.Exposure ?? 1, Contrast = settings?.Contrast ?? 1,
            Saturation = settings?.Saturation ?? 1
        };
        DrawTriangle(p);
        draws++;
        if (last && _pipelineSettings is not null)
        {
            // The legacy rectangle contract replaces RGB at covered pixel centers,
            // ignoring alpha. Preserve declaration order and half-open edges.
            foreach (var rect in input.Ui)
            {
                int left = Edge(rect.X, image.Width), right = Edge(rect.X + rect.Width, image.Width);
                int top = Edge(rect.Y, image.Height), bottom = Edge(rect.Y + rect.Height, image.Height);
                if (right <= left || bottom <= top) continue;
                var scissor = new Rect2D(new(left, top), new((uint)(right - left), (uint)(bottom - top)));
                _vk.CmdSetScissor(_command, 0, 1, in scissor);
                p.Mode = (uint)DisplayOp.Rectangle;
                p.Pad2 = rect.ColorLinear.X;
                p.Pad3 = rect.ColorLinear.Y;
                p.Pad4 = rect.ColorLinear.Z;
                DrawTriangle(p);
                draws++;
            }
        }
        _vk.CmdEndRenderPass(_command);
        if (!last)
            Transition(image, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal,
                SampleWriter, SampleReader, AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);

        void DrawTriangle(EffectParameters parameters)
        {
            _vk.CmdPushConstants(_command, plan.Layout, ShaderStageFlags.FragmentBit, 0, (uint)sizeof(EffectParameters), &parameters);
            _vk.CmdDraw(_command, 3, 1, 0, 0);
            CountGpuWorkDraw();
        }

        static int Edge(float value, uint extent)
        {
            int i = (int)Math.Clamp(MathF.Ceiling(value * extent - .5f), 0, extent);
            if (i > 0 && (i - .5f) / extent >= value) return i - 1;
            return i < extent && (i + .5f) / extent < value ? i + 1 : i;
        }
    }

    private void ReleasePresentation(SharedGpuPublication target, bool overlay = false)
    {
        _presentationDraws++;
        MarkGpuInterval("presentation-copy-start");
        bool compute = !overlay && _presentation!.Tiled;
        if (!compute)
            Transition(target.Slot.Attachment!, ImageLayout.ColorAttachmentOptimal, ImageLayout.General,
                SampleWriter, SampleWriter, AccessFlags.ColorAttachmentWriteBit, SampleBlend);
        SharedGpuNative.Barrier(_vk, _command, target.Slot.Image, ImageLayout.General, ImageLayout.General,
            SlotOwnerFamily, SlotAcquireFamily, compute ? AccessFlags.ShaderWriteBit : SampleBlend, 0,
            compute ? PipelineStageFlags.ComputeShaderBit : SampleWriter, PipelineStageFlags.BottomOfPipeBit);
        MarkGpuInterval("presentation-copy-end");
    }
}
