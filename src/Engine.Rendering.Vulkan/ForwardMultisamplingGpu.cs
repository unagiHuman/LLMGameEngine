using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

internal sealed record ForwardMsaaShaderProducts(SpirvAsset Vertex,SpirvAsset Id,SpirvAsset Surface)
{
    internal const string VertexName="forward-msaa-guides.vert.spv", IdName="forward-msaa-id.frag.spv", SurfaceName="forward-msaa-surface.frag.spv";
    internal static readonly string[] Names=[VertexName,IdName,SurfaceName];

    internal static ForwardMsaaShaderProducts Load(Func<string,byte[]> read) =>
        new(SpirvAsset.Decode(read(VertexName),0,VertexName),SpirvAsset.Decode(read(IdName),4,IdName),SpirvAsset.Decode(read(SurfaceName),4,SurfaceName));

    internal SpirvAsset Get(string name)=>name switch
    {
        VertexName=>Vertex, IdName=>Id, SurfaceName=>Surface,
        _=>throw new RenderContractException("DEV_PIPELINE_MSAA_PRODUCTS")
    };
}

public sealed unsafe partial class ForwardRenderer
{
    private Pipeline _msaaGuidePipeline;
    private PipelineLayout _msaaGuideLayout;
    private DescriptorSetLayout _msaaGuideSetLayout;
    private DescriptorPool _msaaGuidePool;
    private DescriptorSet _msaaGuideSet;
    private NativeImage[] _multisampleAttachments = [];
    private readonly ForwardMsaaShaderProducts? _ownedMsaaShaders;
    private SampleCountFlags ForwardSampleCount => (SampleCountFlags)(Msaa == RenderMsaaSamples.Disabled ? 1 : (int)Msaa);
    private Format RecordingViewColorFormat => _recordingRenderView?.Raster is { } raster && raster.Format != _color.Format
        ? raster.Format : Format.Undefined;
    private bool RecordingDepthOnlyView => _recordingRenderView?.Key.DepthOnly == true;
    private bool RecordingSeparateView => (RecordingViewResolve.Enabled || Msaa != RenderMsaaSamples.Disabled || RecordingViewColorFormat != Format.Undefined || RecordingDepthOnlyView) &&
        _recordingRenderView is not null && _recordingOutputViewport is null;
    private bool CanSplitMultisampledForward => UsesOpaqueDepthPhase || _mayReadOpaqueColor || _mayReadOpaqueViewDepth;
    private bool UsesMultisampledTransparentPass => Msaa != RenderMsaaSamples.Disabled && CanSplitMultisampledForward;

    /// <summary>Multisampling selected by the forward settings or the compiled target profile.</summary>
    public RenderMsaaSamples Msaa { get; }
    /// <summary>Device-local allocation of the additional render-size attachments.</summary>
    public ulong MultisampleAttachmentBytes { get; private set; }
    /// <summary>Actual device memory for Forward color, depth, ID, and surface attachments, including their multisampled images.</summary>
    public ulong ForwardAttachmentBytes => _color.Allocation + _depth.Allocation + _ids.Allocation
        + (UsesForwardSurfaceData ? _surfaceData!.Allocation : 0) + MultisampleAttachmentBytes;

    private (string? Scope, RenderMsaaSamples Samples, bool Direct, string? Description) _msaaScope;

    private CompiledRenderGraph? _msaaSource, _msaaDescription;
    private CompiledRenderGraph DescribeMultisampling(CompiledRenderGraph graph)
    {
        if (Msaa == RenderMsaaSamples.Disabled) return graph;
        bool direct = ThreeDirectOutput == "direct";
        if (_msaaScope.Scope != graph.Scope || _msaaScope.Samples != Msaa || _msaaScope.Direct != direct)
            _msaaScope = (graph.Scope, Msaa, direct, graph.Scope +
                $" Vulkan Forward {(int)Msaa}x, {(direct ? "display RGBA8" : "HDR linear-average")} resolve, depth / object ID / surface sample zero.");
        if (ReferenceEquals(_msaaSource, graph) && _msaaDescription?.Scope == _msaaScope.Description)
            return _msaaDescription!;
        _msaaSource = graph;
        return _msaaDescription = graph with { Scope = _msaaScope.Description! };
    }

    private static RenderMsaaSamples SelectMsaa(RenderPipelineSettings? settings, ColorPipelinePlan? plan)
    {
        var requested = settings?.Msaa ?? RenderMsaaSamples.Disabled;
        var profile = plan?.Composition?.Profile.Msaa ?? RenderMsaaSamples.Disabled;
        if (requested != RenderMsaaSamples.Disabled && profile != RenderMsaaSamples.Disabled && requested != profile)
            throw new RenderContractException("FORWARD_MSAA_CONFIGURATION", "The render settings and target profile selected different sample counts.");
        var result = requested != RenderMsaaSamples.Disabled ? requested : profile;
        if (result == RenderMsaaSamples.Disabled) return result;
        if (plan?.Composition?.Profile.HasForwardTaa == true)
            throw new RenderContractException("FORWARD_TAA_PROFILE_CONFLICT",
                "Disable MSAA in the render settings to use WindowsForwardTaa, or select an MSAA profile.");
        if (!Enum.IsDefined(result)) throw new RenderContractException("FORWARD_MSAA_SAMPLE_COUNT", "Select 2, 4, or 8 samples.");
        if (settings?.Fxaa == true || plan?.Passes.Any(pass => pass.Kind == "fxaa") == true)
            throw new RenderContractException("FORWARD_MSAA_FXAA_CONFLICT", "Omit FXAA when selecting MSAA.");
        if (plan?.Deferred is not null || !OperatingSystem.IsWindows())
            throw new RenderContractException("FORWARD_MSAA_TARGET", "MSAA is implemented for Windows Vulkan Forward.");
        return result;
    }

    private const ImageUsageFlags MultisampleColorUsage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransientAttachmentBit;
    private const ImageUsageFlags MultisampleGuideUsage = MultisampleColorUsage | ImageUsageFlags.InputAttachmentBit;
    private const ImageUsageFlags MultisampleDepthUsage = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.InputAttachmentBit;

    private void ValidateMultisampleSceneReads()
    {
        if (!UsesMultisampledTransparentPass || _materialProgramLibrary is not { } library) return;
        foreach (var (id, package) in library.Programs)
        {
            if ((MaterialSceneSampling.ReadsColor(package.Fragment) || MaterialSceneSampling.ReadsDepth(package.Fragment)) &&
                UsesForwardVertexAttributes(package))
                throw new RenderContractException("FORWARD_MSAA_OPAQUE_READ_VERTEX_ATTRIBUTES",
                    $"Material '{id}' reads opaque snapshots with a vertex-attribute frame layout. Use the ordinary Forward vertex inputs on that material.");
        }
    }

    private void ValidateMsaaDevice()
    {
        if (Msaa == RenderMsaaSamples.Disabled) return;
        RequireMultisampleImage(HdrAttachmentFormat, CanSplitMultisampledForward ? ImageUsageFlags.ColorAttachmentBit : MultisampleColorUsage,
            "HDR color", ForwardSampleCount, HdrAttachmentFormat == Format.R16G16B16A16Sfloat
                ? "FORWARD_HDR_COLOR_DEVICE_FORMAT" : "FORWARD_MSAA_DEVICE_SAMPLE_COUNT");
        RequireMultisampleImage(Format.R32Uint, MultisampleGuideUsage, "object ID", ForwardSampleCount);
        RequireMultisampleImage(_depthFormat, CanSplitMultisampledForward ? MultisampleDepthUsage : MultisampleDepthUsage | ImageUsageFlags.TransientAttachmentBit, "depth", ForwardSampleCount);
        if (UsesForwardSurfaceData)
            RequireMultisampleImage(Format.R32G32B32A32Sfloat, MultisampleGuideUsage, "material surface data", ForwardSampleCount);
    }

    private void RequireMultisampleImage(Format format, ImageUsageFlags usage, string name, SampleCountFlags samples,
        string code = "FORWARD_MSAA_DEVICE_SAMPLE_COUNT")
    {
        Result result = _vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D,
            ImageTiling.Optimal, usage, 0, out var supported);
        if (result == Result.ErrorFormatNotSupported || (supported.SampleCounts & samples) == 0 ||
            supported.MaxExtent.Width < _renderWidth || supported.MaxExtent.Height < _renderHeight)
            throw new RenderContractException(code,
                $"{DeviceInfo.Name} cannot use {(int)samples} samples for {name} ({format}) at {_renderWidth}x{_renderHeight}. Supported counts: {supported.SampleCounts}.");
        CandidateCheck(result, "GetPhysicalDeviceImageFormatProperties");
    }

    private void CreateMultisampleForwardPass()
    {
        bool surface = UsesForwardSurfaceData;
        bool split = CanSplitMultisampledForward;
        var hdr = Image(_renderWidth, _renderHeight, _color.Format, split ? ImageUsageFlags.ColorAttachmentBit : MultisampleColorUsage,
            ImageAspectFlags.ColorBit, samples: ForwardSampleCount);
        var id = Image(_renderWidth, _renderHeight, _ids.Format, MultisampleGuideUsage, ImageAspectFlags.ColorBit, samples: ForwardSampleCount);
        var depth = Image(_renderWidth, _renderHeight, _depthFormat, split ? MultisampleDepthUsage : MultisampleDepthUsage | ImageUsageFlags.TransientAttachmentBit,
            ImageAspectFlags.DepthBit, samples: ForwardSampleCount);
        var data = surface ? Image(_renderWidth, _renderHeight, _surfaceData!.Format, MultisampleGuideUsage, ImageAspectFlags.ColorBit, samples: ForwardSampleCount) : null;
        MultisampleAttachmentBytes = hdr.Allocation + id.Allocation + depth.Allocation + (data?.Allocation ?? 0);
        var multisampled = _multisampleAttachments = data is null ? [hdr,id,depth] : [hdr,id,data,depth];
        NativeImage[] resolved = data is null ? [_color,_ids,_depth] : [_color,_ids,_surfaceData!,_depth];
        uint count = (uint)multisampled.Length;
        AttachmentDescription2* attachments = stackalloc AttachmentDescription2[8];
        ImageView* views = stackalloc ImageView[8];
        for (uint i = 0; i < count; i++)
        {
            bool isDepth = i == count - 1;
            var layout = isDepth ? ImageLayout.DepthStencilAttachmentOptimal : ImageLayout.ColorAttachmentOptimal;
            attachments[i] = new() { SType = StructureType.AttachmentDescription2, Format = multisampled[i].Format, Samples = ForwardSampleCount,
                LoadOp = AttachmentLoadOp.Clear, StoreOp = split && (i == 0 || isDepth) ? AttachmentStoreOp.Store : AttachmentStoreOp.DontCare,
                StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined, FinalLayout = layout };
            attachments[count+i] = new() { SType = StructureType.AttachmentDescription2, Format = resolved[i].Format, Samples = SampleCountFlags.Count1Bit,
                LoadOp = AttachmentLoadOp.DontCare, StoreOp = AttachmentStoreOp.Store, StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = layout, FinalLayout = layout };
            views[i] = multisampled[i].View;
            views[count+i] = resolved[i].View;
        }
        AttachmentReference2* colors = stackalloc AttachmentReference2[3];
        AttachmentReference2* hardwareResolves = stackalloc AttachmentReference2[3];
        for (uint i = 0; i < count-1; i++)
        {
            colors[i] = MsaaColorReference(i);
            hardwareResolves[i] = MsaaColorReference(i == 0 ? count : Vk.AttachmentUnused);
        }
        var depthAttachment = MsaaDepthReference(count-1);
        var depthResult = MsaaDepthReference(count*2-1);
        AttachmentReference2* inputs = stackalloc AttachmentReference2[3];
        inputs[0] = MsaaColorReference(1);
        inputs[0].Layout = ImageLayout.ShaderReadOnlyOptimal;
        inputs[1] = depthAttachment;
        inputs[1].Layout = ImageLayout.DepthStencilReadOnlyOptimal;
        AttachmentReference2* outputs = stackalloc AttachmentReference2[2];
        outputs[0] = MsaaColorReference(count+1);
        if (surface)
        {
            inputs[2] = MsaaColorReference(2);
            inputs[2].Layout = ImageLayout.ShaderReadOnlyOptimal;
            outputs[1] = MsaaColorReference(count+2);
        }
        uint* preserve = stackalloc uint[2] { count, 0 };
        SubpassDescription2* subpasses = stackalloc SubpassDescription2[2]
        {
            new() { SType = StructureType.SubpassDescription2, PipelineBindPoint = PipelineBindPoint.Graphics,
                ColorAttachmentCount = count-1, PColorAttachments = colors, PResolveAttachments = hardwareResolves, PDepthStencilAttachment = &depthAttachment },
            new() { SType = StructureType.SubpassDescription2, PipelineBindPoint = PipelineBindPoint.Graphics, InputAttachmentCount = surface ? 3u : 2u,
                PInputAttachments = inputs, ColorAttachmentCount = surface ? 2u : 1u, PColorAttachments = outputs, PDepthStencilAttachment = &depthResult, PreserveAttachmentCount = split ? 2u : 1u,
                PPreserveAttachments = preserve }
        };
        const PipelineStageFlags depthTests = PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        var dependency = new SubpassDependency2 { SType = StructureType.SubpassDependency2, SrcSubpass = 0, DstSubpass = 1,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit | depthTests,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit,
            DstStageMask = PipelineStageFlags.FragmentShaderBit, DstAccessMask = AccessFlags.InputAttachmentReadBit, DependencyFlags = DependencyFlags.ByRegionBit };
        var create = new RenderPassCreateInfo2 { SType = StructureType.RenderPassCreateInfo2, AttachmentCount = 2*count, PAttachments = attachments,
            SubpassCount = 2, PSubpasses = subpasses, DependencyCount = 1, PDependencies = &dependency };
        CandidateCheck(_vk.CreateRenderPass2(_device, in create, null, out _forwardPass), "CreateMultisampleForwardPass");
        Created();
        var framebuffer = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = _forwardPass, AttachmentCount = 2*count,
            PAttachments = views, Width = _renderWidth, Height = _renderHeight, Layers = 1 };
        CandidateCheck(_vk.CreateFramebuffer(_device, in framebuffer, null, out _forwardFramebuffer), "CreateMultisampleForwardFramebuffer");
        Created();
        CreateMsaaGuideResolve(id, depth, data);
    }

    private void CreateMultisampleTransparentPass()
    {
        // The opaque subpass already resolved ID and surface guides. Only HDR
        // is blended and resolved again, with the original per-sample depth.
        var hdr = _multisampleAttachments[0];
        var depth = _multisampleAttachments[^1];
        AttachmentDescription* attachments = stackalloc AttachmentDescription[3]
        {
            Attachment(hdr.Format, ImageLayout.ColorAttachmentOptimal),
            Attachment(depth.Format, ImageLayout.DepthStencilReadOnlyOptimal),
            Attachment(_color.Format, ImageLayout.ColorAttachmentOptimal)
        };
        for (int i = 0; i < 2; i++)
        {
            attachments[i].Samples = ForwardSampleCount;
            attachments[i].LoadOp = AttachmentLoadOp.Load;
            attachments[i].StoreOp = AttachmentStoreOp.DontCare;
        }
        attachments[2].LoadOp = AttachmentLoadOp.DontCare;
        ImageView* views = stackalloc ImageView[3] { hdr.View, depth.View, _color.View };
        var colorRef = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var depthRef = new AttachmentReference(1, ImageLayout.DepthStencilReadOnlyOptimal);
        var resolveRef = new AttachmentReference(2, ImageLayout.ColorAttachmentOptimal);
        var subpass = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1,
            PColorAttachments = &colorRef, PResolveAttachments = &resolveRef, PDepthStencilAttachment = &depthRef };
        var create = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo, AttachmentCount = 3,
            PAttachments = attachments, SubpassCount = 1, PSubpasses = &subpass };
        CandidateCheck(_vk.CreateRenderPass(_device, in create, null, out _transparentPass), "CreateMultisampleTransparentPass");
        Created();
        var framebuffer = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = _transparentPass,
            AttachmentCount = 3, PAttachments = views, Width = _renderWidth, Height = _renderHeight, Layers = 1 };
        CandidateCheck(_vk.CreateFramebuffer(_device, in framebuffer, null, out _transparentFramebuffer), "CreateMultisampleTransparentFramebuffer");
        Created();
    }

    private void PrepareMultisampleTransparentAttachments()
    {
        OpaqueAttachmentLoadBarrier("multisampled-color", _multisampleAttachments[0], ImageLayout.ColorAttachmentOptimal,
            PipelineStageFlags.ColorAttachmentOutputBit, AccessFlags.ColorAttachmentWriteBit,
            AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit);
        const PipelineStageFlags depthTests = PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        Transition(_multisampleAttachments[^1], ImageLayout.DepthStencilAttachmentOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
            depthTests | PipelineStageFlags.FragmentShaderBit, depthTests,
            AccessFlags.DepthStencilAttachmentWriteBit | AccessFlags.InputAttachmentReadBit, AccessFlags.DepthStencilAttachmentReadBit);
    }

    private static AttachmentReference2 MsaaColorReference(uint attachment) => new()
    {
        SType = StructureType.AttachmentReference2, Attachment = attachment, Layout = ImageLayout.ColorAttachmentOptimal, AspectMask = ImageAspectFlags.ColorBit
    };

    private static AttachmentReference2 MsaaDepthReference(uint attachment) => new()
    {
        SType = StructureType.AttachmentReference2, Attachment = attachment, Layout = ImageLayout.DepthStencilAttachmentOptimal, AspectMask = ImageAspectFlags.DepthBit
    };

    private void CreateMsaaGuideResolve(NativeImage id, NativeImage depth, NativeImage? data)
    {
        uint count = data is null ? 2u : 3u;
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[3]
        {
            new(0, DescriptorType.InputAttachment, 1, ShaderStageFlags.FragmentBit),
            new(1, DescriptorType.InputAttachment, 1, ShaderStageFlags.FragmentBit),
            new(2, DescriptorType.InputAttachment, 1, ShaderStageFlags.FragmentBit)
        };
        var createSet = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = count, PBindings = bindings };
        CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in createSet, null, out _msaaGuideSetLayout), "CreateMsaaGuideSetLayout");
        Created();
        var size = new DescriptorPoolSize(DescriptorType.InputAttachment, count);
        var createPool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &size };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in createPool, null, out _msaaGuidePool), "CreateMsaaGuidePool");
        Created();
        var setLayout = _msaaGuideSetLayout;
        var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _msaaGuidePool,
            DescriptorSetCount = 1, PSetLayouts = &setLayout };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocate, out _msaaGuideSet), "AllocateMsaaGuideSet");
        Created();
        DescriptorImageInfo* images = stackalloc DescriptorImageInfo[3]
        {
            new() { ImageView = id.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal },
            new() { ImageView = depth.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal },
            new() { ImageView = data?.View ?? default, ImageLayout = ImageLayout.ShaderReadOnlyOptimal }
        };
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[3];
        for (uint i = 0; i < count; i++)
            writes[i] = new() { SType = StructureType.WriteDescriptorSet, DstSet = _msaaGuideSet, DstBinding = i,
                DescriptorCount = 1, DescriptorType = DescriptorType.InputAttachment, PImageInfo = &images[i] };
        _vk.UpdateDescriptorSets(_device, count, writes, 0, null);
        var createLayout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &setLayout };
        CandidateCheck(CreateBudgetPipelineLayout(_device, in createLayout, null, out _msaaGuideLayout), "CreateMsaaGuidePipelineLayout");
        Created();
        var vertex = _ownedMsaaShaders?.Vertex ?? ReadSceneEnvironmentShader(ForwardMsaaShaderProducts.VertexName, 0);
        string name = data is null ? ForwardMsaaShaderProducts.IdName : ForwardMsaaShaderProducts.SurfaceName;
        var fragment = _ownedMsaaShaders?.Get(name) ?? ReadSceneEnvironmentShader(name, 4);
        _msaaGuidePipeline = Pipeline(vertex, fragment, _forwardPass, _msaaGuideLayout, false, false, true,
            surfaceAttachmentCount: count-1, sceneBackground: true, resolveGuides: true);
    }

    private void RecordMsaaGuideResolve(bool profileWork = false)
    {
        if (Msaa == RenderMsaaSamples.Disabled) return;
        if (profileWork) BeginGpuWork("main-msaa-subpass-boundary", statistics: false);
        _vk.CmdNextSubpass(_command, SubpassContents.Inline);
        if (profileWork) EndGpuWork("main-msaa-subpass-boundary", -1);
        int work = profileWork ? BeginGpuWork("main-msaa-guide-resolve") : -1;
        Viewport(_renderWidth, _renderHeight);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _msaaGuidePipeline);
        var set = _msaaGuideSet;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _msaaGuideLayout, 0, 1, in set, 0, null);
        _vk.CmdDraw(_command, 3, 1, 0, 0);
        CountGpuWorkDraw();
        if (profileWork) EndGpuWork("main-msaa-guide-resolve", work);
    }

    private void DestroyMsaaGuideResolve()
    {
        FreePipeline(_msaaGuidePipeline);
        if (_msaaGuideLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _msaaGuideLayout, null); Destroyed(); }
        if (_msaaGuidePool.Handle != 0) { _vk.DestroyDescriptorPool(_device, _msaaGuidePool, null); Destroyed(); }
        if (_msaaGuideSet.Handle != 0) Destroyed();
        if (_msaaGuideSetLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _msaaGuideSetLayout, null); Destroyed(); }
    }
}
