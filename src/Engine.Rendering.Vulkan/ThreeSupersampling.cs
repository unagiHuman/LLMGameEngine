using System.Numerics;
using Engine.Rendering;
using ThreeSampleFrame = Engine.Three.Addons.ThreeSampleFrame;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const PipelineStageFlags SampleWriter = PipelineStageFlags.ColorAttachmentOutputBit;
    private const PipelineStageFlags SampleReader = PipelineStageFlags.FragmentShaderBit;
    private const AccessFlags SampleBlend = AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit;

    private sealed class SampleImage
    {
        internal NativeImage Image = null!;
        internal Framebuffer Frame;
    }

    private sealed class SampleTargets
    {
        internal readonly SampleImage Sum = new(), Hold = new(), Result = new();
        internal DescriptorPool Pool;
        internal DescriptorSetLayout Binding;
        internal PipelineLayout Layout;
        internal Pipeline Blend;
        internal RenderPass Clear, Load;
        internal DescriptorSet Scene, Temporal, Preview, Output;
        internal int Sets, Completed, Generation;
        internal bool Pending;
    }

    private SampleTargets? _samples;
    private NativeImage? _sampleResult;
    private Vector2 _sampleOffset;
    private Vector4? _firstSampleClear;

    // This target is owned by the Three image table. The sample framebuffer
    // borrows it and the ordinary buffer-to-image copy is never scheduled.
    private bool BindSampleResult(ColorPipelinePlan plan, string writer, string resource, ThreeImageSampler layout)
    {
        if (writer != "user-" + ThreeSampleFrame.PassId || UpscaleBeforeDisplay ||
            layout.Storage != ThreeImageStorage.ColorTarget || layout.Sampler.MipFilter != TextureMipFilter.None ||
            plan.Passes is not [var aa, var display] || aa.Shader?.Program.EntryPoint != ThreeSampleFrame.Entry ||
            display.Input != resource || display.Shader?.Program.EntryPoint != "threeComposerOutput" || display.Shader.UsesFragmentStage ||
            display.Shader.Program.ResourceData.Length != 1) return false;
        var image = NewSampleImage();
        try
        {
            var sampler = CreateImageSampler(layout.Sampler, 1, false);
            _threeDataImages.Add((resource, layout), new(new(image, [], 0), sampler));
            _sampleResult = image;
            return true;
        }
        catch { Free(image); throw; }
    }

    private NativeImage NewSampleImage() => Image(_renderWidth, _renderHeight, Format.R16G16B16A16Sfloat,
        ImageUsageFlags.SampledBit | ImageUsageFlags.ColorAttachmentBit, ImageAspectFlags.ColorBit,
        memoryKind: RenderMemoryKind.EngineTargets);

    private void CreateSampleTargets(EffectStep step)
    {
        var shader = step.Custom!.Shader!;
        if (step.Input != "extracted" || step.Custom.AuxiliaryInput != step.Input || shader.UsesFragmentStage ||
            shader.Manifest.BindingAbi != ColorShaderAuthoring.BindingAbi ||
            step.Custom.UniformValues.Length != 6 || !step.Custom.Uniforms.ContainsKey("clearValue"))
            throw new RenderContractException("THREE_SAMPLE_COOK", "Cook the scene pass before the first composer filter.");

        const Format format = Format.R16G16B16A16Sfloat;
        const FormatFeatureFlags required = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.ColorAttachmentBit |
            FormatFeatureFlags.ColorAttachmentBlendBit;
        _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
        if ((properties.OptimalTilingFeatures & required) != required)
            throw new RenderContractException("THREE_SAMPLE_FORMAT", "Use a device with RGBA16F sampling and color blending.");

        var samples = _samples = new SampleTargets();
        samples.Clear = CreateSamplePass(AttachmentLoadOp.Clear);
        samples.Load = CreateSamplePass(AttachmentLoadOp.Load);
        CreateImage(samples.Sum);
        CreateImage(samples.Hold);
        CreateImage(samples.Result);

        var binding = new DescriptorSetLayoutBinding(0, DescriptorType.SampledImage, 1, ShaderStageFlags.FragmentBit);
        var layoutInfo = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 1, PBindings = &binding };
        Check(CreateBudgetDescriptorSetLayout(_device, in layoutInfo, null, out samples.Binding), "CreateSampleBinding");
        Created();
        var layout = samples.Binding;
        var range = new PushConstantRange(ShaderStageFlags.FragmentBit, 0, sizeof(float));
        var pipelineInfo = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1, PSetLayouts = &layout, PushConstantRangeCount = 1, PPushConstantRanges = &range };
        Check(CreateBudgetPipelineLayout(_device, in pipelineInfo, null, out samples.Layout), "CreateSampleLayout");
        Created();
        var add = new ForwardColorBlend(true, ForwardBlendFactor.One, ForwardBlendFactor.One, ForwardBlendOperation.Add,
            ForwardBlendFactor.One, ForwardBlendFactor.One, ForwardBlendOperation.Add);
        samples.Blend = Pipeline(ThreeSampleShaders.Vertex, ThreeSampleShaders.Fragment, samples.Clear, samples.Layout,
            false, false, sceneBackground: true, rasterState: new(ForwardSide.Double, false, ColorBlend: add));

        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new(DescriptorType.SampledImage, 4);
        sizes[1] = new(DescriptorType.StorageBuffer, 4);
        var info = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = 4, PoolSizeCount = 2, PPoolSizes = sizes };
        Check(CreateBudgetDescriptorPool(_device, in info, null, out samples.Pool), "CreateSamplePool");
        Created();
        samples.Scene = Bind(_color);
        samples.Temporal = Bind(samples.Sum.Image);
        samples.Preview = Bind(samples.Hold.Image);
        // Keep an on-demand Float4 view for tensor reads and buffer-based filters.
        samples.Output = Allocate(_effectDescriptorLayout);
        WriteEffectDescriptors(_effectSteps[0] with { Output = step.Output }, samples.Output, sourceImage: samples.Result.Image);

        void CreateImage(SampleImage target)
        {
            target.Image = target == samples.Result && _sampleResult is not null ? _sampleResult : NewSampleImage();
            var view = target.Image.View;
            var frame = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo,
                RenderPass = samples.Clear, Width = _renderWidth, Height = _renderHeight, Layers = 1,
                AttachmentCount = 1, PAttachments = &view };
            Check(_vk.CreateFramebuffer(_device, in frame, null, out target.Frame), "CreateSampleFramebuffer");
            Created();
        }

        DescriptorSet Allocate(DescriptorSetLayout setLayout)
        {
            var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = samples.Pool, DescriptorSetCount = 1, PSetLayouts = &setLayout };
            Check(_vk.AllocateDescriptorSets(_device, in allocate, out DescriptorSet set), "AllocateSampleSet");
            Created();
            ++samples.Sets;
            return set;
        }

        DescriptorSet Bind(NativeImage source)
        {
            var set = Allocate(samples.Binding);
            var image = new DescriptorImageInfo { ImageView = source.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set,
                DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &image };
            _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
            return set;
        }
    }

    private RenderPass CreateSamplePass(AttachmentLoadOp load)
    {
        var attachment = Attachment(Format.R16G16B16A16Sfloat, ImageLayout.ColorAttachmentOptimal);
        attachment.LoadOp = load;
        var color = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var subpass = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics,
            ColorAttachmentCount = 1, PColorAttachments = &color };
        // Consecutive additions read exactly the pixel the previous draw stored.
        var dependency = new SubpassDependency(Vk.SubpassExternal, 0, SampleWriter, SampleWriter,
            AccessFlags.ColorAttachmentWriteBit, SampleBlend, DependencyFlags.ByRegionBit);
        var create = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo, AttachmentCount = 1,
            PAttachments = &attachment, SubpassCount = 1, PSubpasses = &subpass,
            DependencyCount = 1, PDependencies = &dependency };
        Check(_vk.CreateRenderPass(_device, in create, null, out var pass), "CreateSamplePass");
        Created();
        return pass;
    }

    private void DestroySampleTargets()
    {
        if (_samples is not { } samples) return;
        if (samples.Pool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, samples.Pool, null);
            Destroyed();
            for (int i = 0; i < samples.Sets; ++i) Destroyed();
        }
        if (samples.Blend.Handle != 0) { _vk.DestroyPipeline(_device, samples.Blend, null); Destroyed(); }
        if (samples.Layout.Handle != 0) { _vk.DestroyPipelineLayout(_device, samples.Layout, null); Destroyed(); }
        if (samples.Binding.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, samples.Binding, null); Destroyed(); }
        Release(samples.Sum);
        Release(samples.Hold);
        Release(samples.Result);
        if (samples.Clear.Handle != 0) { _vk.DestroyRenderPass(_device, samples.Clear, null); Destroyed(); }
        if (samples.Load.Handle != 0) { _vk.DestroyRenderPass(_device, samples.Load, null); Destroyed(); }
        _samples = null;
        _sampleResult = null;

        void Release(SampleImage target)
        {
            if (target.Frame.Handle != 0) { _vk.DestroyFramebuffer(_device, target.Frame, null); Destroyed(); }
            if (target.Image is not null && target.Image != _sampleResult) Free(target.Image);
        }
    }

    private void BeginSampleBlend(SampleImage target, bool first, bool clear, Vector4 background = default)
    {
        var samples = _samples!;
        if (first)
        {
            // After a resolve the persistent sum is still in shader-read layout.
            // The hold and result are discarded only after their last readers finish.
            var reader = target == samples.Result ? PipelineStageFlags.ComputeShaderBit | SampleReader : SampleReader;
            Transition(target.Image, clear ? ImageLayout.Undefined : ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.ColorAttachmentOptimal, reader | SampleWriter, SampleWriter,
                AccessFlags.ShaderReadBit | AccessFlags.ColorAttachmentWriteBit, SampleBlend);
        }
        var value = new ClearValue { Color = new ClearColorValue(background.X, background.Y, background.Z, background.W) };
        var begin = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo,
            RenderPass = clear ? samples.Clear : samples.Load, Framebuffer = target.Frame,
            RenderArea = new(default, new(_renderWidth, _renderHeight)), ClearValueCount = 1, PClearValues = &value };
        _vk.CmdBeginRenderPass(_command, in begin, SubpassContents.Inline);
        _sampleOffset = default;
        Viewport(_renderWidth, _renderHeight);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, samples.Blend);
    }

    private void BlendSample(DescriptorSet source, float opacity)
    {
        var layout = _samples!.Layout;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 1, in source, 0, null);
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, sizeof(float), &opacity);
        _vk.CmdDraw(_command, 3, 1, 0, 0);
    }

    private void FinishSampleImage(SampleImage target, PipelineStageFlags reader)
        => Transition(target.Image, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal,
            SampleWriter, reader, AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);

    private void RecordSamples(ThreeSampleFrame frame, CompiledRenderGraph graph,
        ForwardFrameInput input, ShadowTarget shadow, List<ForwardInstance> instances, ref int draws, ref int instanceDraws)
    {
        var targets = _samples!;
        int spatial = frame.SpatialCount;
        try
        {
            // The first raster ran in the normal graph slot. A restart first draws
            // SSAA directly into Hold, then starts an independent 32-sample sum.
            for (int i = 0; i < frame.Count; ++i)
            {
                if (i != 0)
                {
                    _sampleOffset = -frame.Offset(i);
                    RepeatSample(graph, input, shadow, instances, i == 1, i + 1 == frame.Count, ref draws, ref instanceDraws);
                }
                bool preview = i < spatial;
                var image = !frame.Index.HasValue ? targets.Result : preview ? targets.Hold : targets.Sum;
                bool first = i == 0 || i == spatial;
                BeginSampleBlend(image, first, first && (preview || frame.Start == 0));
                BlendSample(targets.Scene, frame.Weight(i));
                _vk.CmdEndRenderPass(_command);
                if (frame.Index.HasValue && (i + 1 == spatial || i + 1 == frame.Count))
                    FinishSampleImage(image, SampleReader);
            }
            if (frame.Index.HasValue)
            {
                // Keep the order and half-float rounding of the two separate draws.
                BeginSampleBlend(targets.Result, true, true, frame.ScreenClear);
                BlendSample(targets.Temporal, 1);
                if (frame.End < 32) BlendSample(targets.Preview, 1 - frame.End / 32f);
                _vk.CmdEndRenderPass(_command);
            }
            FinishSampleImage(targets.Result, PipelineStageFlags.ComputeShaderBit | SampleReader);
            targets.Pending = _sampleResult is not null && _pipelinePaths!.DevelopmentNonfiniteCompute is null;
            if (!targets.Pending) DispatchEffect(_effectSteps[0], 0, targets.Output);
            if (input.Scene.Camera.ThreeSamples.HasValue)
            {
                targets.Completed = frame.End;
                targets.Generation = frame.Generation;
            }
        }
        finally { _sampleOffset = default; }
    }

    private void RepeatSample(CompiledRenderGraph graph, ForwardFrameInput input, ShadowTarget shadow,
        List<ForwardInstance> instances, bool afterFirst, bool last, ref int draws, ref int instanceDraws)
    {
        // Back edges are local to the raster loop. Discard guides only after their
        // previous attachment stores (or snapshot reads), not from TOP_OF_PIPE.
        const PipelineStageFlags tests = PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        bool transparent = UsesTransparentLoadPass || _activeSceneReadColor || _activeSceneReadDepth;
        bool diagnostic = afterFirst && _pipelinePaths!.DevelopmentNonfiniteCompute is not null;
        Transition(_color, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ColorAttachmentOptimal,
            SampleReader | (diagnostic ? PipelineStageFlags.ComputeShaderBit : 0), SampleWriter,
            AccessFlags.ShaderReadBit, AccessFlags.ColorAttachmentWriteBit);
        Transition(_depth, ImageLayout.Undefined, ImageLayout.DepthStencilAttachmentOptimal,
            tests | (transparent ? SampleReader | PipelineStageFlags.TransferBit : 0), tests,
            AccessFlags.DepthStencilAttachmentWriteBit, AccessFlags.DepthStencilAttachmentWriteBit);
        DiscardColor(_ids);
        if (UsesForwardSurfaceData) DiscardColor(_surfaceData!);
        foreach (var output in _rasterOutputs) DiscardColor(_authoredImages[output.Resource]);
        RecordForward(input, shadow, instances, 0, ref draws, ref instanceDraws);

        // Only the scene needs replaying. Leave shadow producers, extraction,
        // post passes and the graph's public barrier receipts outside the loop.
        if (transparent)
        {
            foreach (var pass in graph.Passes)
            {
                if (pass.Id is not (VolumeBackground or "opaque-depth-snapshot" or "opaque-color-snapshot" or
                    "transmission-depth-snapshot" or "transparent-pass")) continue;
                foreach (var b in graph.Barriers)
                {
                    if (b.BeforePass != pass.Id) continue;
                    if (b.ResourceId == VolumeBackground) ApplyVolumeBarrier(b);
                    else if (b.ResourceId is "depth" or "opaque-color" or "opaque-depth" or "opaque-color-copy" or
                        "transmission-depth" or "transmission-depth-copy") Apply(b, shadow, repeatedSample: true);
                }
                switch (pass.Id)
                {
                    case VolumeBackground: RecordVolumeView(input, shadow, instances, ref draws, ref instanceDraws); break;
                    case "opaque-depth-snapshot": RecordOpaqueDepthSnapshot(); break;
                    case "opaque-color-snapshot": RecordOpaqueColorSnapshot(); break;
                    case "transmission-depth-snapshot": RecordTransmissionDepthSnapshot(); break;
                    case "transparent-pass": RecordTransparentForward(input, shadow, instances, 0, ref draws, ref instanceDraws); break;
                }
            }
        }
        Transition(_color, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal,
            SampleWriter, SampleReader | (last ? PipelineStageFlags.ComputeShaderBit : 0),
            AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);

        void DiscardColor(NativeImage image) => Transition(image, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal,
            SampleWriter, SampleWriter, AccessFlags.ColorAttachmentWriteBit, AccessFlags.ColorAttachmentWriteBit);
    }
}
