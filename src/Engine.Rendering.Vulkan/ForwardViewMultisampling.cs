using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // A view without guide readers exports only color and requested depth.
    private readonly record struct ViewResolve(Format Color, SampleCountFlags Samples, bool Depth, int ColorCount = 0, int Readers = 0, bool Resume = false, int PreviousReaders = 0, bool Main = false)
    {
        public bool Enabled => Samples != 0;
        public bool HasColor => Color != Format.Undefined;
    }

    private bool _viewRenderPass2;
    private readonly Dictionary<ViewResolve, RenderPass> _multisampleViewPasses = [];
    private readonly Dictionary<ViewResolve, Pipeline> _multisampleViewBackgrounds = [];
    private ViewResolve RecordingViewResolve => _recordingVolume ? _volumeView!.Resolve :
        _recordingOutputViewport is not null ? _mainResolve : _recordingRenderView?.Resolve ?? _mainResolve;
    private ViewResolve _mainResolve;
    private readonly Dictionary<ViewResolve, Framebuffer> _mainResolveFrames = [];

    // A presentation frame can use the same single subpass as a color view.
    // Keep the regular guide pass and its attachments for subsequent captures.
    private ViewResolve MainResolve(bool depth, bool background)
    {
        if (!_viewRenderPass2 || Msaa == RenderMsaaSamples.Disabled) return default;
        var resolve = new ViewResolve(_color.Format, ForwardSampleCount, depth, Main: true);
        if (!_mainResolveFrames.ContainsKey(resolve))
        {
            if (depth)
            {
                var modes = new PhysicalDeviceDepthStencilResolveProperties { SType = StructureType.PhysicalDeviceDepthStencilResolveProperties };
                var properties = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &modes };
                _vk.GetPhysicalDeviceProperties2(_physical, &properties);
                if ((modes.SupportedDepthResolveModes & ResolveModeFlags.SampleZeroBit) == 0) return default;
            }
            ImageView* images = stackalloc ImageView[4] { _multisampleAttachments[0].View,
                _multisampleAttachments[^1].AttachmentView, _color.AttachmentView, _depth.AttachmentView };
            var create = new FramebufferCreateInfo
            {
                SType = StructureType.FramebufferCreateInfo, RenderPass = MultisampleViewPass(resolve),
                AttachmentCount = depth ? 4u : 3u, PAttachments = images, Width = _renderWidth, Height = _renderHeight, Layers = 1
            };
            CandidateCheck(_vk.CreateFramebuffer(_device, in create, null, out var frame), "CreateMainResolveFramebuffer");
            Created();
            _mainResolveFrames.Add(resolve, frame);
        }
        if (background) PrepareMultisampleViewBackground(resolve, MultisampleViewPass(resolve));
        return resolve;
    }

    private static ViewResolve ViewResolveFor(RenderViewKey key)
        => new(key.DepthOnly ? Format.Undefined : key.Format switch
        {
            RenderViewColorFormat.Rgba8Unorm => Format.R8G8B8A8Unorm,
            RenderViewColorFormat.Rgba16Float => Format.R16G16B16A16Sfloat,
            _ => Format.R32G32B32A32Sfloat
        }, (SampleCountFlags)key.Msaa, key.RetainDepth);

    private void CreateMultisampleViewImages(RenderViewTarget target, RenderViewTarget? retained, bool recoverable = false,
        bool volume = false)
    {
        var key = target.Key;
        var resolve = target.Resolve = ViewResolveFor(key);
        if (!_viewRenderPass2)
            throw new RenderContractException("TARGET_RENDER_VIEW_MSAA_VERSION",
                $"View '{key.Id}' requires Vulkan 1.2 for {(int)key.Msaa}x resolve. Loader {DeviceInfo.LoaderVersion}, device {DeviceInfo.ApiVersion}.");
        const ImageUsageFlags rasterDepth = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.TransientAttachmentBit;
        const ImageUsageFlags sampledDepth = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.SampledBit;
        const ImageUsageFlags sampledColor = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit;
        RequireViewImage(key, _depthFormat, rasterDepth, resolve.Samples);
        if (resolve.Depth)
        {
            RequireViewImage(key, _depthFormat, sampledDepth);
            var modes = new PhysicalDeviceDepthStencilResolveProperties { SType = StructureType.PhysicalDeviceDepthStencilResolveProperties };
            var properties = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &modes };
            _vk.GetPhysicalDeviceProperties2(_physical, &properties);
            if ((modes.SupportedDepthResolveModes & ResolveModeFlags.SampleZeroBit) == 0)
                throw new RenderContractException("TARGET_RENDER_VIEW_DEPTH_RESOLVE",
                    $"View '{key.Id}' requires sample-zero resolve for {(int)key.Msaa}x {_depthFormat}. Supported modes: {modes.SupportedDepthResolveModes}.");
        }
        if (resolve.HasColor)
        {
            RequireViewImage(key, resolve.Color, MultisampleColorUsage, resolve.Samples);
            RequireViewImage(key, resolve.Color, sampledColor);
            RequireViewFormat(resolve.Color, FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.ColorAttachmentBlendBit |
                FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit);
        }

        NativeImage Allocate(NativeImage? prior, Format format, ImageUsageFlags usage, ImageAspectFlags aspect, SampleCountFlags samples)
            => BorrowRenderViewImage(prior, format) ?? Image((uint)key.Width, (uint)key.Height, format, usage, aspect,
                samples: samples, recoverable: recoverable, memoryKind: RenderMemoryKind.AuthorTargets);

        target.MultisampleDepth = Allocate(retained?.MultisampleDepth, _depthFormat, rasterDepth, ImageAspectFlags.DepthBit, resolve.Samples);
        if (resolve.Depth)
            target.Depth = Allocate(retained?.Depth, _depthFormat, sampledDepth, ImageAspectFlags.DepthBit, SampleCountFlags.Count1Bit);
        if (resolve.HasColor)
        {
            target.MultisampleColor = Allocate(retained?.MultisampleColor, resolve.Color, MultisampleColorUsage, ImageAspectFlags.ColorBit, resolve.Samples);
            target.Raster = volume ? CreateTransmissionSnapshot(resolve.Color)
                : Allocate(retained?.Raster, resolve.Color, sampledColor, ImageAspectFlags.ColorBit, SampleCountFlags.Count1Bit);
        }
    }

    private void CreateMultisampleViewFramebuffer(RenderViewTarget target)
    {
        var resolve = target.Resolve;
        target.Pass = MultisampleViewPass(resolve);
        ImageView* images = stackalloc ImageView[4];
        uint count = 0;
        if (resolve.HasColor) images[count++] = target.MultisampleColor!.View;
        images[count++] = target.MultisampleDepth!.View;
        if (resolve.HasColor) images[count++] = target.Raster!.AttachmentView;
        if (resolve.Depth) images[count++] = target.Depth!.View;
        var framebuffer = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo, RenderPass = target.Pass,
            AttachmentCount = count, PAttachments = images, Width = (uint)target.Key.Width, Height = (uint)target.Key.Height, Layers = 1
        };
        CandidateCheck(_vk.CreateFramebuffer(_device, in framebuffer, null, out target.Framebuffer), "CreateMultisampleViewFramebuffer");
        Created();
    }

    private RenderPass MultisampleViewPass(ViewResolve resolve)
    {
        if (_multisampleViewPasses.TryGetValue(resolve, out var pass)) return pass;
        if (resolve.ColorCount > 0) return CreateThreeViewPass(resolve);
        AttachmentDescription2 AttachmentFor(Format format, bool result) => new()
        {
            SType = StructureType.AttachmentDescription2, Format = format,
            Samples = result ? SampleCountFlags.Count1Bit : resolve.Samples,
            LoadOp = result ? AttachmentLoadOp.DontCare : AttachmentLoadOp.Clear,
            // A transparent LOAD pass still needs the original samples.
            StoreOp = result || resolve.Main && CanSplitMultisampledForward ? AttachmentStoreOp.Store : AttachmentStoreOp.DontCare,
            StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = format == _depthFormat ? ImageLayout.DepthStencilAttachmentOptimal : ImageLayout.ColorAttachmentOptimal
        };

        // Keep framebuffer and clear-value order identical for color+depth and depth-only.
        AttachmentDescription2* attachments = stackalloc AttachmentDescription2[4];
        uint count = 0;
        var color = MsaaColorReference(count);
        if (resolve.HasColor) attachments[count++] = AttachmentFor(resolve.Color, false);
        var depth = MsaaDepthReference(count);
        attachments[count++] = AttachmentFor(_depthFormat, false);
        var colorResult = MsaaColorReference(count);
        if (resolve.HasColor) attachments[count++] = AttachmentFor(resolve.Color, true);
        var depthResult = MsaaDepthReference(count);
        if (resolve.Depth) attachments[count++] = AttachmentFor(_depthFormat, true);
        var depthResolve = new SubpassDescriptionDepthStencilResolve
        {
            SType = StructureType.SubpassDescriptionDepthStencilResolve, DepthResolveMode = ResolveModeFlags.SampleZeroBit,
            PDepthStencilResolveAttachment = &depthResult
        };
        var subpass = new SubpassDescription2
        {
            SType = StructureType.SubpassDescription2, PipelineBindPoint = PipelineBindPoint.Graphics,
            PNext = resolve.Depth ? &depthResolve : null, PDepthStencilAttachment = &depth,
            ColorAttachmentCount = resolve.HasColor ? 1u : 0u, PColorAttachments = resolve.HasColor ? &color : null,
            PResolveAttachments = resolve.HasColor ? &colorResult : null
        };
        // A previous-frame sampler may still be reading a resolved attachment.
        const PipelineStageFlags writes = PipelineStageFlags.ColorAttachmentOutputBit |
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        var dependency = new SubpassDependency2
        {
            SType = StructureType.SubpassDependency2, SrcSubpass = Vk.SubpassExternal, DstSubpass = 0,
            SrcStageMask = writes | PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit,
            DstStageMask = writes, DstAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit
        };
        var create = new RenderPassCreateInfo2
        {
            SType = StructureType.RenderPassCreateInfo2, AttachmentCount = count, PAttachments = attachments,
            SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 1, PDependencies = &dependency
        };
        CandidateCheck(_vk.CreateRenderPass2(_device, in create, null, out pass), "CreateMultisampleViewPass");
        Created();
        _multisampleViewPasses.Add(resolve, pass);
        return pass;
    }
}
