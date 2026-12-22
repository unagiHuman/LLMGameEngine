using System.Buffers.Binary;
using Engine.Rendering;
using ThreeRenderer = Engine.Three.THREE.WebGLRenderer;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record ForwardRenderViewInspection(string Id, int Width, int Height, RenderViewColorFormat ColorFormat,
    bool RetainDepth, int VisibleInstances, int CulledInstances, long NativeBytes)
{
    /// <summary>Reason a reflector was skipped. A skipped image receives only its attachment clear.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SkipReason { get; init; }
    /// <summary>Raster samples before resolving this view's outputs.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public RenderMsaaSamples Msaa { get; init; }
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly record struct RenderViewKey(string Id, int Width, int Height, RenderViewColorFormat Format,
        bool RetainDepth, int InstanceCapacity, uint ShadowSize, bool NeedsShadowlessFrame, bool OutputOnly = false, bool DepthOnly = false,
        RenderMsaaSamples Msaa = RenderMsaaSamples.Disabled, ThreeViewLayout Attachments = default);
    private readonly record struct OffscreenInstanceSelection(ForwardScene Main, float[] Displacement, object Order);

    private sealed class RenderViewTarget(RenderViewKey key)
    {
        public readonly RenderViewKey Key = key;
        public readonly List<ForwardInstance> Visible = [];
        public NativeImage? Raster;
        public NativeImage? Conversion;
        public NativeImage? Depth;
        public NativeImage? ObjectIds;
        public NativeImage? MultisampleColor;
        public NativeImage? MultisampleDepth;
        public ViewResolve Resolve;
        public NativeBuffer? Uniform;
        public NativeBuffer? Instances;
        public object? InstanceSource;
        public long InstanceRevision;
        public uint[] InstanceSelection = [];
        public OffscreenInstanceSelection? Selection;
        public object? UploadedSelectionOrder;
        public byte[]? UploadedInstanceRows;
        public int MainInstanceStart = -1;
        public ThreeViewImages? Shared;
        public ThreeAttachmentClear? Clear;
        public NativeImage?[]? Published;
        public NativeImage Color => Conversion ?? Raster ?? Shared!.Images[0];
        public NativeImage Read(RenderViewPlane plane, int index) => Published is null
            ? plane == RenderViewPlane.Depth ? Depth! : Color
            : Published[plane == RenderViewPlane.Depth ? Key.Attachments.Count : index]
                ?? throw new RenderContractException("THREE_VIEW_UNRESOLVED");
        public ShadowTarget Frame = new();
        public DirectionalShadowMapTarget? ShadowlessFrame;
        public DescriptorPool FramePool;
        public DescriptorPool AttributePool;
        public DescriptorSet AttributeSet;
        public DescriptorSet ShadowlessAttributeSet;
        public NativeBuffer? SharedAttributeStorage;
        public Framebuffer Framebuffer;
        public RenderPass Pass;
        public int VisibleCount;
        public int CulledCount;
        public string? SkipReason;
        public bool Hold;
        public bool Initialized;
        public bool ReverseWinding;
        public ForwardFrameInput? Input;
        public long NativeBytes => checked((long)((Shared is not null && !Key.Attachments.Resume ? Shared.Bytes : 0)
            + (Published is not null && Key.Msaa != RenderMsaaSamples.Disabled ? (ulong)Published.Sum(i => (long)(i?.Allocation ?? 0)) : 0)
            + (Raster?.Allocation ?? 0) + (Conversion?.Allocation ?? 0)
            + (MultisampleColor?.Allocation ?? 0) + (MultisampleDepth?.Allocation ?? 0)
            + (Depth?.Allocation ?? 0) + (ObjectIds?.Allocation ?? 0) + Uniform!.Allocation + (Instances?.Allocation ?? 0)
            + (ShadowlessFrame?.Uniform?.Allocation ?? 0)));
    }

    private List<RenderViewTarget> _renderViewTargets = [];
    private readonly LinkedList<RenderViewTarget> _inactiveRenderViews = new();
    private readonly Dictionary<ThreeRenderer.ViewColorAttachment, RenderViewTarget> _threeViewColorStages = new();
    private readonly PreparedRenderWorld _renderViewCulling = new(4096);
    private RenderViewTarget? _recordingRenderView;
    private Dictionary<string, DescriptorSet> _renderViewBaseSets = new(StringComparer.Ordinal);
    private DescriptorPool _renderViewBasePool;
    private RenderViewMaterialInput[] _renderViewBaseInputs = [];
    private Dictionary<string, MaterialProgramBinding>? _renderViewProgramBindings;
    private readonly List<RenderViewImageBinding> _renderViewImageBindings = [];
    private readonly Dictionary<string, NativeBuffer> _renderViewPostBuffers = new(StringComparer.Ordinal);
    private readonly List<(DescriptorSet Set, NativeBuffer Original)> _renderViewPostBufferBindings = [];
    private readonly record struct ViewObservation(RenderViewKey Key, RenderViewColorFormat Format, int Visible,
        int Culled, long Bytes, string? Skip);
    private ViewObservation[] _renderViewInspection = [];
    private RenderPass _offscreenViewPass, _offscreenViewDepthPass, _fullColorCubePass, _fullColorViewDepthPass;
    private RenderPass _byteColorViewPass, _byteColorViewDepthPass;
    private readonly List<RenderViewImageBinding> _nextViewImageBindings = [];
    private readonly record struct RenderViewImageBinding(DescriptorSet Set, uint Slot, NativeImage Original, NativeImage View,
        MaterialTarget? CubeMaterial = null, int CubeMipOffset = 0);
    private readonly record struct LocalViewPost(NativeBuffer Source, NativeBuffer Target, int Start, int End);
    // Consumed synchronously while recording. Only the slot's buffers survive submission.
    private readonly List<LocalViewPost> _localPostCopies = [];
    private readonly List<ViewPostExtent> _localPostExtents = [];
    private readonly record struct ViewPostExtent(ulong Offset, float Width, float Height);
    private sealed record RenderViewDrawValidation(ForwardScene Scene, RenderViews Views, bool DrawingCube, bool Split);
    private RenderViewDrawValidation? _renderViewDrawValidation;
#if SHADER_DEVELOPMENT_WORKER
    private bool _developmentViewAttachmentsAreTransient;
#endif

    private static bool HasAdditionalViews(RenderViews? views)
        => views is not null && (views.Views.Count != 0 || views.CubeCapture is not null || views.OutputViews.Count != 0);

    /// <summary>Additional views of the last recorded frame and their Vulkan allocation sizes.</summary>
    public ForwardRenderViewInspection[] InspectRenderViews()
    {
        Own();
        return _renderViewInspection.Select(v => new ForwardRenderViewInspection(v.Key.Id, v.Key.Width,
            v.Key.Height, v.Format, v.Key.RetainDepth, v.Visible, v.Culled, v.Bytes)
            { SkipReason = v.Skip, Msaa = v.Key.Msaa }).ToArray();
    }

    private void ValidateRenderViews(ForwardScene scene)
    {
        if (scene.Views is not { } views) return;
        if (_pipelineSettings is not { } settings || IsDeferred || UsesForwardSurfaceData || HasGeneratedGeometry
            || UsesTransparentTemporal || (_usesMotion && !UsesForwardTaa)
            || _recordingGpuFrame is not null && !RecordingLocalFrame)
            throw new RenderContractException("TARGET_RENDER_VIEWS_FORWARD", "Additional views require a compatible Windows HDR Forward pass. Use the local window presenter for overlapping additional views.");
        if (UsesForwardTaa && (views.Views.Any(view => view.Camera.JitterPixels != System.Numerics.Vector2.Zero) ||
            views.OutputViews.Any(view => view.Camera.JitterPixels != System.Numerics.Vector2.Zero)))
            throw new RenderContractException("FORWARD_TAA_ADDITIONAL_VIEW_JITTER",
                "Supply unjittered cameras for additional views. WindowsForwardTaa jitters and resolves the main camera only.");
        if (Msaa != RenderMsaaSamples.Disabled && views.OutputViews.Count != 0 &&
            (views.OutputViews.Any(view => !view.Overlay && view.Camera.ThreeCamera is null) ||
             views.CubeCapture?.AfterViews is int boundary && boundary > views.Views.Count &&
             boundary <= views.Views.Count + views.OutputViews.Count))
            throw new RenderContractException("TARGET_RENDER_VIEWPORT_MSAA",
                "MSAA output views require Three cameras or overlays without intervening cube captures.");
        if (UsesOpaqueDepthPhase || _mayReadOpaqueColor || _mayReadOpaqueViewDepth)
        {
            // Only the main view owns opaque snapshots and a transparent LOAD pass.
            if (views.OutputViews.Count != 0)
                throw new RenderContractException("TARGET_RENDER_VIEWS_FORWARD",
                    "Opaque scene sampling supports offscreen 2D views and cubes. Remove the output viewports.");
        }
        ValidateRenderViewDraws(scene, views);
        views.ValidateAttachments(settings.OutputWidth, settings.OutputHeight, checked((int)_deviceLimits.MaxImageDimension2D), ActiveDeviceBudget);
        foreach (var input in views.MaterialInputs.Where(input => input.SampleName is null))
        {
            var material = scene.Materials.Single(item => item.Id == input.MaterialId);
            if (!_hardwareSrgbTextures || material.PbrMaps is not null || StandardVertexColors(material)
                || DeclaredMaterialBinding(material) is not null || scene.Environment is not null)
                throw new RenderContractException("TARGET_RENDER_VIEW_BASE_COLOR",
                    $"View '{input.ViewId}', material '{material.Id}': the standard base-color view slot requires an untextured, " +
                    "standard material without PBR maps, vertex colors or scene environment lighting. Bind a named GLSL sampler for this view.");
        }
        bool byteMain = _pipelineSettings?.HdrColor == RenderHdrColorFormat.Rgba8Unorm;
        if (views.Views.Any(view => (byteMain || view.ColorFormat == RenderViewColorFormat.Rgba8Unorm) && view.Camera.ThreeCamera is null))
            throw new RenderContractException("RENDER_VIEW_FORMAT", "RGBA8 additional scene targets require the Three renderer.");
        if (_color.Format != Format.R16G16B16A16Sfloat &&
            views.Views.Any(view => !view.DepthOnly && view.Msaa == RenderMsaaSamples.Disabled && view.ColorFormat == RenderViewColorFormat.Rgba16Float))
        {
            RequireViewFormat(byteMain ? Format.R32G32B32A32Sfloat : _color.Format, FormatFeatureFlags.BlitSrcBit);
            RequireViewFormat(Format.R16G16B16A16Sfloat, FormatFeatureFlags.BlitDstBit | FormatFeatureFlags.SampledImageBit);
        }
        if (views.Views.Any(view => !view.DepthOnly && view.ColorFormat == RenderViewColorFormat.Rgba8Unorm))
        {
            RequireViewFormat(Format.R8G8B8A8Unorm, FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.ColorAttachmentBlendBit |
                FormatFeatureFlags.TransferSrcBit | FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit);
        }
        if (views.Views.Any(view => view.RetainDepth))
            RequireViewFormat(_depthFormat, FormatFeatureFlags.SampledImageBit);
        ValidateRenderCube(scene);
        ValidateOutputViewports(views, settings);
    }

    private void ValidateRenderViewDraws(ForwardScene scene, RenderViews views)
    {
        // A multisampled main pass without opaque reads draws both queues in one pass, and so do its views
        // (each view uses its own sample count and pipeline variants).
        bool split = CanSplitMultisampledForward;
        var version = !_fullFrameValidation && scene.RetainedVersion is { } retained &&
            ReferenceEquals(retained.LayoutRows, scene.Instances) ? retained : null;
        bool drawingCube = views.CubeCapture is { } cube && WillCaptureCube(cube);
        if (version is not null && _renderViewDrawValidation is { } proof && proof.Split == split &&
            proof.DrawingCube == drawingCube && ReferenceEquals(proof.Scene.RetainedVersion?.Layout, version.Layout) &&
            SameAdditionalViewMembership(proof.Views, views) && SameViewMaterials(proof.Scene, scene, raster: false)) return;
        if (!scene.Materials.Any(material => material.PbrMaps?.UsesTransmission == true ||
                split && material.Blend != ForwardMaterialBlend.Opaque)) return;
        foreach (var instance in scene.Instances)
        {
            var material = scene.Materials[instance.MaterialIndex];
            string? missing = material.PbrMaps?.UsesTransmission == true ? "a view-local transmission pass" :
                split && material.Blend != ForwardMaterialBlend.Opaque ? "a view-local transparent pass" : null;
            if (missing is null) continue;
            if (SelectedAdditionalView(views, material.Id, instance) is { } view)
                throw new RenderContractException(view.Cube ? "TARGET_RENDER_CUBE_TRANSPARENT" : "TARGET_RENDER_VIEWS_FORWARD",
                    $"View '{view.Id}', instance '{instance.SourceEntityId}' (object {instance.ObjectId}), material '{material.Id}' requires {missing}. " +
                    "Exclude the instance with the view layer mask.");
        }
        _renderViewDrawValidation = version is null ? null : new(scene, views, drawingCube, split);
    }

    private static bool SameAdditionalViewMembership(RenderViews previous, RenderViews next)
        => ReferenceEquals(previous.ContractIdentity, next.ContractIdentity) || SameViewLayers(previous, next) &&
            previous.MaterialInputs.SequenceEqual(next.MaterialInputs) && previous.CubeMaterialInputs.SequenceEqual(next.CubeMaterialInputs) &&
            previous.Views.Select(view => (view.Id, view.Layers, view.Reflection?.ObjectId, view.ExcludeReaders))
                .SequenceEqual(next.Views.Select(view => (view.Id, view.Layers, view.Reflection?.ObjectId, view.ExcludeReaders))) &&
            previous.OutputViews.Select(view => (view.Id, view.Layers, view.EffectiveScissor.Width > 0 && view.EffectiveScissor.Height > 0))
                .SequenceEqual(next.OutputViews.Select(view => (view.Id, view.Layers, view.EffectiveScissor.Width > 0 && view.EffectiveScissor.Height > 0))) &&
            (previous.CubeCapture?.Id, previous.CubeCapture?.Layers, previous.CubeCapture?.ExcludeObjectId, previous.CubeCapture?.AfterViews) ==
            (next.CubeCapture?.Id, next.CubeCapture?.Layers, next.CubeCapture?.ExcludeObjectId, next.CubeCapture?.AfterViews);

    private (string Id, bool Cube)? SelectedAdditionalView(RenderViews views, string materialId, ForwardInstance instance)
    {
        foreach (var view in views.Views)
            if (views.Includes(view, materialId, instance)) return (view.Id, false);
        if (views.CubeCapture is { } cube && WillCaptureCube(cube) && views.IncludesCube(cube, materialId, instance))
            return (cube.Id, true);
        foreach (var output in views.OutputViews)
            if (output.EffectiveScissor is { Width: > 0, Height: > 0 } && views.IncludesOutput(output, instance))
                return (output.Id, false);
        return null;
    }

    // The last accepted sampler layout per material. A layout is a pure function of the material's
    // program, its declared binding and its view/cube sampler routes, so an equal input reuses the
    // same object (keeping its validation proof and native hash memo). A binding that differs only in
    // author uniform values (same AuthorUniformLayout) keeps the layout and replaces the values.
    private sealed record ViewSamplerLayout(RenderViews Views, ShaderProgram Program, MaterialProgramBinding Source,
        MaterialProgramBinding Layout);
    private readonly Dictionary<string, ViewSamplerLayout> _viewSamplerLayouts = new(StringComparer.Ordinal);

    private MaterialProgramBinding CachedMaterialSamplerLayout(RenderViews views, string id, ShaderProgram program,
        MaterialProgramBinding binding)
    {
        if (_fullFrameValidation || _legacyCpuPreparation || _legacyMaterialValidation)
            return views.MaterialSamplerLayout(id, program, binding);
        if (_viewSamplerLayouts.TryGetValue(id, out var cached) && ReferenceEquals(cached.Program, program) &&
            views.SameMaterialSamplerRoutes(id, cached.Views))
        {
            if (ReferenceEquals(cached.Source, binding))
            {
                if (!ReferenceEquals(cached.Views, views)) _viewSamplerLayouts[id] = cached with { Views = views };
                return cached.Layout;
            }
            if (ReferenceEquals(cached.Source.AuthorUniformLayout, binding.AuthorUniformLayout))
            {
                var refreshed = ReferenceEquals(cached.Layout, cached.Source) ? binding : cached.Layout.WithAuthorUniforms(binding);
                _viewSamplerLayouts[id] = new(views, program, binding, refreshed);
                return refreshed;
            }
        }
        var layout = views.MaterialSamplerLayout(id, program, binding);
        if (_viewSamplerLayouts.ContainsKey(id) || _viewSamplerLayouts.Count < Math.Max(MaterialProgramLibrary.MaximumMaterials, views.MaterialInputs.Count + views.CubeMaterialInputs.Count))
            _viewSamplerLayouts[id] = new(views, program, binding, layout);
        return layout;
    }

    private Dictionary<string, MaterialProgramBinding>? RenderViewProgramBindings(ForwardScene scene)
    {
        if (scene.Views is not { } views) return null;
        var bindings = new Dictionary<string, MaterialProgramBinding>(StringComparer.Ordinal);
        var materialIds = views.MaterialInputs.Where(input => input.SampleName is not null).Select(input => input.MaterialId)
            .Concat(views.CubeMaterialInputs.Select(input => input.MaterialId)).Distinct();
        HashSet<string>? castingMaterialIds = null;
        // One index replaces a scan of every material per reader. A repeated id keeps the original
        // SingleOrDefault lookup and its failure.
        var byId = new Dictionary<string, ForwardMaterial?>(scene.Materials.Length, StringComparer.Ordinal);
        foreach (var item in scene.Materials)
            if (!byId.TryAdd(item.Id, item)) byId[item.Id] = null;
        foreach (string id in materialIds)
        {
            var material = byId.TryGetValue(id, out var indexed) && indexed is not null ? indexed :
                scene.Materials.SingleOrDefault(item => item.Id == id);
            var binding = material is null ? null : _materialProgramLibrary?.Resolve(material);
            if (binding is null) throw new RenderContractException("RENDER_VIEW_SAMPLE_BINDING", $"Material '{id}' requires a named GLSL program.");
            var package = _materialProgramLibrary!.Package(binding.ProgramId);
            if (package.Manifest.MaskedShadowVersion == 1 && (castingMaterialIds ??= CastingMaterialIds(scene)).Contains(id))
                throw new RenderContractException("RENDER_VIEW_SHADOW_READ_ORDER", $"Masked caster '{id}' would read a view before it is rendered.");
            bindings.Add(id, CachedMaterialSamplerLayout(views, id, package.Fragment, binding));
        }
        if (_viewSamplerLayouts.Count > bindings.Count)
            foreach (string id in _viewSamplerLayouts.Keys.Where(id => !bindings.ContainsKey(id)).ToArray())
                _viewSamplerLayouts.Remove(id);
        return bindings;
    }

    // Material ids drawn by at least one shadow-casting instance. One pass over the instances
    // replaces a scan of every instance for each material that reads a view.
    private static HashSet<string> CastingMaterialIds(ForwardScene scene)
    {
        var casting = new bool[scene.Materials.Length];
        foreach (var instance in scene.Instances)
            if (instance.CastShadow) casting[instance.MaterialIndex] = true;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < casting.Length; index++)
            if (casting[index]) ids.Add(scene.Materials[index].Id);
        return ids;
    }

    private void RequireViewFormat(Format format, FormatFeatureFlags required)
    {
        _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
        if ((properties.OptimalTilingFeatures & required) != required)
            throw new RenderContractException("TARGET_RENDER_VIEW_DEVICE_FORMAT",
                $"{DeviceInfo.Name} lacks {required & ~properties.OptimalTilingFeatures} for {format} on an offscreen view.");
    }

    private void ValidateRenderViewPostInputs(RenderViews? views, CompiledRenderGraph graph)
    {
        var outlines = _pipelinePaths?.ColorPipeline?.Passes.Where(pass =>
            pass.Shader?.Program.EntryPoint == ForwardSelectionOutline.EntryPoint);
        if (outlines is not null)
            foreach (var pass in outlines)
                if (views?.PostInputs.Any(input => "user-" + input.PassId == pass.Id &&
                    input.SampleName == ForwardSelectionOutline.SampleName && input.Plane == RenderViewPlane.Depth) != true)
                    throw new RenderContractException("FORWARD_OUTLINE_VIEW_REQUIRED", "Attach the selected-object Forward depth view.");
        var early = _pipelinePaths?.ColorPipeline?.ViewReaderPasses;
        if (early is { Count: > 0 })
            foreach (var id in early)
                foreach (var (name, sample) in _effectSteps.Single(step => step.Id == id).Custom!.Samples)
                    if (RenderViews.IsPostSamplerLayout(sample.Asset) &&
                        views?.PostInputs.Any(input => "user-" + input.PassId == id && input.SampleName == name) != true)
                        throw new RenderContractException("RENDER_VIEW_POST_SAMPLE", $"{id}/{name} needs a producing Forward view.");
        if (views is null || views.PostInputs.Count == 0) return;
        int forward = Array.FindIndex(graph.Passes, pass => pass.Id == "forward-pass");
        foreach (var input in views.PostInputs)
        {
            string passId = "user-" + input.PassId;
            var step = _effectSteps.SingleOrDefault(step => step.Id == passId)?.Custom;
            if (step?.Samples.GetValueOrDefault(input.SampleName)?.Asset?.ContentSha256 != RenderViews.SamplerLayout(input.Plane, input.Filter).ContentSha256)
                throw new RenderContractException("RENDER_VIEW_POST_SAMPLE", $"{input.PassId}/{input.SampleName} requires a matching RenderViewInput.");
            RenderViews.ValidateDepthFilter(step!.Shader!.Program, input.SampleName, input.Plane, input.Filter);
            int reader = Array.FindIndex(graph.Passes, pass => pass.Id == passId);
            if (forward < 0 || reader < 0 || reader == forward || (reader < forward) != (early?.Contains(passId) == true))
                throw new RenderContractException("RENDER_VIEW_POST_ORDER", input.PassId);
        }
    }

    private RenderViewTarget CreateRenderViewTarget(RenderViewKey key, ShadowTarget shadow, bool discardUnusedAttachments = false, bool fullColorCube = false,
        RenderViewTarget? retained = null)
    {
        var target = new RenderViewTarget(key);
        uint width = (uint)key.Width, height = (uint)key.Height;
        try
        {
            if (key.Attachments.Count > 0) CreateThreeView(target);
            else if (key.Msaa != RenderMsaaSamples.Disabled)
            {
                if (!key.DepthOnly && _threeViewColorStages.Remove(ViewColorStageKey(key), out var staged))
                {
                    target.MultisampleColor = staged.MultisampleColor;
                    target.MultisampleDepth = staged.MultisampleDepth;
                    target.Raster = staged.Raster;
                    target.Depth = staged.Depth;
                    target.Resolve = staged.Resolve;
                }
                else CreateMultisampleViewImages(target, retained);
                CreateMultisampleViewFramebuffer(target);
            }
            else if (key.DepthOnly)
            {
                const ImageUsageFlags usage = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.SampledBit;
                RequireViewImage(key, _depthFormat, usage);
                target.Depth = BorrowRenderViewImage(retained?.Depth, _depthFormat) ?? Image(width, height, _depthFormat, usage, ImageAspectFlags.DepthBit,
                    memoryKind: RenderMemoryKind.AuthorTargets);
                target.Pass = _shadowPass;
                ImageView attachment = target.Depth.View;
                var framebuffer = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = target.Pass,
                    AttachmentCount = 1, PAttachments = &attachment, Width = width, Height = height, Layers = 1 };
                Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out target.Framebuffer), "CreateRenderViewFramebuffer");
                Created();
            }
            else if (!key.OutputOnly)
            {
                if (discardUnusedAttachments && _threeViewColorStages.Remove(ViewColorStageKey(key), out var staged))
                    (target.Raster, target.Conversion, target.ObjectIds, target.Depth) =
                        (staged.Raster, staged.Conversion, staged.ObjectIds, staged.Depth);
                else
                    CreateRenderViewAttachments(target, fullColorCube, retained);
            }
            target.Uniform = Buffer(ColorFrameBytes, BufferUsageFlags.UniformBufferBit);
            if (!key.OutputOnly && !key.DepthOnly && !target.Resolve.Enabled)
            {
                ImageView* attachments = stackalloc ImageView[3] { target.Raster!.View, target.ObjectIds!.View, target.Depth!.View };
                var rasterFormat = target.Raster!.Format;
                target.Pass = discardUnusedAttachments || fullColorCube || rasterFormat != _color.Format
                    ? OffscreenViewPass(key.RetainDepth, rasterFormat) : _forwardPass;
                var framebuffer = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = target.Pass,
                    AttachmentCount = 3, PAttachments = attachments, Width = width, Height = height, Layers = 1 };
                Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out target.Framebuffer), "CreateRenderViewFramebuffer");
                Created();
            }

            DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
            {
                new(DescriptorType.UniformBuffer, 1),
                new(DescriptorType.SampledImage, 1u + (UsesOpaqueDepthPhase || _mayReadOpaqueViewDepth ? 1u : 0u)
                    + (_mayReadOpaqueColor ? 1u : 0u)),
                new(DescriptorType.Sampler, 1)
            };
            var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1,
                PoolSizeCount = 3, PPoolSizes = sizes };
            Check(CreateBudgetDescriptorPool(_device, in pool, null, out target.FramePool), "CreateRenderViewFramePool");
            Created();
            var layout = _frameLayout;
            var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = target.FramePool, DescriptorSetCount = 1, PSetLayouts = &layout };
            Check(_vk.AllocateDescriptorSets(_device, in allocate, out target.Frame.Set), "AllocateRenderViewFrameSet");
            Created();
            target.Frame.Image = shadow.Image;
            var uniform = new DescriptorBufferInfo(target.Uniform.Handle, 0, ColorFrameBytes);
            var image = new DescriptorImageInfo { ImageView = shadow.Image.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
            var sampler = new DescriptorImageInfo { Sampler = _sampler };
            WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[3]
            {
                new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Frame.Set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &uniform },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Frame.Set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &image },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Frame.Set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &sampler }
            };
            _vk.UpdateDescriptorSets(_device, 3, writes, 0, null);
            if (key.NeedsShadowlessFrame)
            {
                target.ShadowlessFrame = new();
                CreateShadowFrameBindings(target.ShadowlessFrame, shadow.Image.View, frameBytes: ShadowlessColorFrameBytes);
            }
            return target;
        }
        catch
        {
            DestroyRenderViewTarget(target);
            throw;
        }
    }

    private void CreateRenderViewAttachments(RenderViewTarget target, bool fullColorCube, RenderViewTarget? retained, bool recoverable = false)
    {
        var key = target.Key;
        uint width = (uint)key.Width, height = (uint)key.Height;
        var rasterFormat = key.Format == RenderViewColorFormat.Rgba8Unorm ? Format.R8G8B8A8Unorm
            : fullColorCube || _pipelineSettings?.HdrColor == RenderHdrColorFormat.Rgba8Unorm
                ? Format.R32G32B32A32Sfloat : _color.Format;
        bool separatePass = fullColorCube || rasterFormat != _color.Format;
        bool convertToHalf = key.Format == RenderViewColorFormat.Rgba16Float && rasterFormat != Format.R16G16B16A16Sfloat;
        const ImageUsageFlags colorUsage = ImageUsageFlags.ColorAttachmentBit |
            ImageUsageFlags.TransferSrcBit | ImageUsageFlags.SampledBit;
        const ImageUsageFlags conversionUsage = ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit;
        var depthUsage = ImageUsageFlags.DepthStencilAttachmentBit | (key.RetainDepth ? ImageUsageFlags.SampledBit : 0);
        if (Msaa != RenderMsaaSamples.Disabled || separatePass || recoverable)
        {
            RequireViewImage(key, rasterFormat, colorUsage);
            RequireViewImage(key, Format.R32Uint, ImageUsageFlags.ColorAttachmentBit);
            RequireViewImage(key, _depthFormat, depthUsage);
            if (convertToHalf) RequireViewImage(key, Format.R16G16B16A16Sfloat, conversionUsage);
        }
        target.Raster = BorrowRenderViewImage(retained?.Raster, rasterFormat) ?? Image(width, height, rasterFormat,
            colorUsage, ImageAspectFlags.ColorBit, recoverable: recoverable, memoryKind: RenderMemoryKind.AuthorTargets);
        // Publish the raster image directly when it already has the requested sampling format.
        if (convertToHalf)
            target.Conversion = BorrowRenderViewImage(retained?.Conversion, Format.R16G16B16A16Sfloat) ?? Image(width, height, Format.R16G16B16A16Sfloat,
                conversionUsage, ImageAspectFlags.ColorBit, recoverable: recoverable, memoryKind: RenderMemoryKind.AuthorTargets);
        target.ObjectIds = BorrowRenderViewImage(retained?.ObjectIds, Format.R32Uint) ?? Image(width, height, Format.R32Uint,
            ImageUsageFlags.ColorAttachmentBit, ImageAspectFlags.ColorBit, recoverable: recoverable);
        target.Depth = BorrowRenderViewImage(retained?.Depth, _depthFormat) ?? Image(width, height, _depthFormat,
            depthUsage, ImageAspectFlags.DepthBit, recoverable: recoverable, memoryKind: RenderMemoryKind.AuthorTargets);
    }

    private NativeImage? BorrowRenderViewImage(NativeImage? image, Format format)
    {
        if (image is null || image.Format != format) return null;
#if SHADER_DEVELOPMENT_WORKER
        if (!_resizeCandidate && _developmentDonor is { } donor && _developmentBorrowedImages.Add(image))
        {
            _developmentViewBarrier = donor._developmentViewBarrier = true;
            _developmentReusedTargetImages++;
            return image;
        }
#endif
        return BorrowResizeImage(image);
    }

    private void RequireViewImage(RenderViewKey key, Format format, ImageUsageFlags usage, SampleCountFlags samples = SampleCountFlags.Count1Bit)
    {
        var result = _vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D,
            ImageTiling.Optimal, usage, 0, out var supported);
        if (result == Result.ErrorFormatNotSupported ||
            result == Result.Success && ((supported.SampleCounts & samples) == 0 ||
                supported.MaxExtent.Width < key.Width || supported.MaxExtent.Height < key.Height))
            throw new RenderContractException("TARGET_RENDER_VIEW_DEVICE_FORMAT",
                $"View '{key.Id}' requires {(int)samples}x {format} ({usage}) at {key.Width}x{key.Height} on {DeviceInfo.Name}. Supported counts: {supported.SampleCounts}.");
        CandidateCheck(result, "GetPhysicalDeviceImageFormatProperties");
    }

    private static ThreeRenderer.ViewColorAttachment ViewColorStageKey(RenderViewKey key)
        => new(key.Id, key.Width, key.Height, key.Format, key.RetainDepth, key.Msaa);

    private Action? StageThreeViewColors(IReadOnlyList<ThreeRenderer.ViewColorAttachment> requests)
    {
        Own();
        if (_pipelineSettings is null || IsDeferred)
            throw new RenderContractException("TARGET_RENDER_VIEWS_FORWARD", "Three light targets require Windows Forward.");
        var stagedByRequest = new List<ThreeRenderer.ViewColorAttachment>(requests.Count);
        try
        {
            foreach (var request in requests)
            {
                // Existing color history stays owned by the active or inactive view
                // until normal view preparation decides whether to reuse it.
                if (_threeViewColorStages.ContainsKey(request) || _renderViewTargets.Concat(_inactiveRenderViews).Any(target =>
                    !target.Key.DepthOnly && ViewColorStageKey(target.Key) == request)) continue;
#if SHADER_DEVELOPMENT_WORKER
                if (!_resizeCandidate && _developmentDonor is { _developmentViewAttachmentsAreTransient: true } donor &&
                    donor._renderViewTargets.Any(target => !target.Key.DepthOnly && ViewColorStageKey(target.Key) == request))
                    continue;
#endif
                var staged = new RenderViewTarget(new(request.Id, request.Width, request.Height, request.Format,
                    request.RetainDepth, 0, 0, false, Msaa: request.Msaa));
                _threeViewColorStages.Add(request, staged);
                stagedByRequest.Add(request);
                if (request.Msaa != RenderMsaaSamples.Disabled) CreateMultisampleViewImages(staged, null, recoverable: true);
                else CreateRenderViewAttachments(staged, fullColorCube: false, retained: null, recoverable: true);
            }
        }
        catch
        {
            DiscardRequest();
            throw;
        }
        return stagedByRequest.Count == 0 ? null : DiscardRequest;

        void DiscardRequest()
        {
            foreach (var request in stagedByRequest)
                if (_threeViewColorStages.Remove(request, out var staged)) DestroyRenderViewTarget(staged);
        }
    }

    private void DiscardThreeViewColors()
    {
        foreach (var staged in _threeViewColorStages.Values) DestroyRenderViewTarget(staged);
        _threeViewColorStages.Clear();
    }

    private void PrepareCurrentViews(ForwardFrameInput input, RenderViews views, List<RenderViewTarget> next,
        uint shadowSize, float[] displacementBounds, PreparedOffscreenView[]? prepared, InstancePackingSnapshot? packed,
        bool ownedRows, bool presentation)
    {
        for (int i = 0; i < next.Count; i++)
        {
            var target = next[i];
            if (target.Resolve.HasColor && input.Scene.EnvironmentBackground is not null)
                PrepareMultisampleViewBackground(target);
            target.Hold = views.Views[i].Hold || HoldSsrNormals(views, target.Key.Id);
            target.Clear = views.Views[i].Clear;
            if (target.Hold)
            {
                target.Selection = null;
                target.Visible.Clear();
                target.VisibleCount = target.CulledCount = 0;
                target.SkipReason = "conditional render";
                // The first use performs only the attachment clears. Use the declared
                // clear color (opaque black by default) and the usual far depth.
                var camera = views.Views[i].Camera;
                target.Input = target.Initialized ? null : input with { Scene = input.Scene with
                    { Camera = camera with { ClearColor = camera.ClearColor ?? new System.Numerics.Vector4(0, 0, 0, 1) }, Views = null, Instances = [] } };
                continue;
            }
            // Only rotating presentation slots reuse the input object. An immutable frame
            // (e.g. a new baked overlay) can still reuse the previous view's selected rows.
            if (prepared is null) PrepareRenderView(input, next[i], views, views.Views[i], shadowSize, displacementBounds,
                packed: packed, ownedRows: ownedRows, presentationViewIndex: presentation ? i : -1);
            else ApplyPreparedOffscreenView(next[i], prepared[i], shadowSize, packed);
        }
    }

    private RenderViewKey ViewKey(RenderView2D view, RenderViews views, int capacity, uint shadowSize)
    {
        var (width, height) = view.Extent.Resolve(_pipelineSettings!.OutputWidth, _pipelineSettings.OutputHeight);
        return new(view.Id, width, height, view.ColorFormat, view.RetainDepth, capacity, shadowSize,
            _needsShadowlessFrame, DepthOnly: view.DepthOnly, Msaa: view.Msaa, Attachments: ThreeLayout(view, views));
    }

    private bool SameViewTargets(RenderViews views, int capacity, uint shadowSize)
    {
        if (_renderViewTargets.Count != views.Views.Count || _renderViewBaseInputs.Length != views.MaterialInputs.Count ||
            !views.RetainInactiveViews && _inactiveRenderViews.Count != 0) return false;
        for (int i = 0; i < _renderViewBaseInputs.Length; i++)
            if (_renderViewBaseInputs[i] != views.MaterialInputs[i]) return false;
        for (int i = 0; i < views.Views.Count; i++)
        {
            var view = views.Views[i];
            var key = ViewKey(view, views, capacity, shadowSize);
            if (_renderViewTargets[i].Key == key) continue;
            // A held view keeps the target of its color stage, as the full path below resolves it.
            // Only that same target at the same position keeps the list unchanged.
            if (!view.Hold || !ReferenceEquals(HeldViewTarget(key), _renderViewTargets[i])) return false;
        }
        return true;
    }

    // The first current target with the held view's color stage, as FirstOrDefault returned it.
    private RenderViewTarget? HeldViewTarget(RenderViewKey key)
    {
        var stage = ViewColorStageKey(key);
        foreach (var prior in _renderViewTargets)
            if (ViewColorStageKey(prior.Key) == stage && prior.Key.DepthOnly == key.DepthOnly) return prior;
        return null;
    }

    private void PrepareRenderViews(ForwardFrameInput input, ShadowTarget shadow, uint shadowSize, float[] displacementBounds,
        PreparedOffscreenView[]? prepared, InstancePackingSnapshot? packed, bool ownedRows, bool presentation)
    {
        if (input.Scene.Views is not { } views)
        {
            DiscardThreeViewColors();
            if (RecordingLocalFrame && (_renderViewTargets.Count > 0 || _inactiveRenderViews.Count > 0)) RestoreLocalRenderViewBindings();
            if (_renderViewTargets.Count > 0 || _inactiveRenderViews.Count > 0) DestroyRenderViews();
            return;
        }
        var settings = _pipelineSettings!;
#if SHADER_DEVELOPMENT_WORKER
        _developmentViewAttachmentsAreTransient = _pipelinePaths?.ColorPipeline is { Histories.Count: 0 } plan &&
            plan.UsesOrderedGlslPostPasses && views.CubeCapture is null &&
            !views.Views.Any(view => view.Camera.ThreeCamera is not null) &&
            views.MaterialInputs.All(input => input.Previous is null) && views.PostInputs.All(input => input.Previous is null);
#endif
        if (SameViewTargets(views, input.Scene.Instances.Length, shadowSize))
        {
            try { PrepareCurrentViews(input, views, _renderViewTargets, shadowSize, displacementBounds, prepared, packed, ownedRows, presentation); }
            finally { DiscardThreeViewColors(); }
            if (!RecordingLocalFrame) BindRenderViewProgramImages(views, _renderViewTargets);
            return;
        }
        var old = _renderViewTargets.ToDictionary(target => target.Key);
        var created = new List<RenderViewTarget>();
        var reused = new List<RenderViewTarget>();
        var next = new List<RenderViewTarget>();
        DescriptorPool basePool = default;
        Dictionary<string, DescriptorSet>? baseSets = null;
        try
        {
            foreach (var view in views.Views)
            {
                var key = ViewKey(view, views, input.Scene.Instances.Length, shadowSize);
                // No instance or shadow data is read while held. A membership change in
                // another scene must not replace an otherwise identical saved image.
                if (view.Hold && HeldViewTarget(key) is { } held)
                    key = held.Key;
                if (!old.Remove(key, out var target))
                {
                    if (RecordingLocalFrame) RestoreLocalRenderViewBindings();
                    target = views.RetainInactiveViews ? _inactiveRenderViews.FirstOrDefault(cached => cached.Key == key) : null;
                    if (target is not null)
                    {
                        reused.Add(target);
                        next.Add(target);
                        continue;
                    }
                    if (_inactiveRenderViews.Count != 0) MakeRenderViewRoom(key, views);
                    var retained = _resizeCandidate && view.Extent.OutputScale == 0
                        ? _developmentDonor?._renderViewTargets.FirstOrDefault(prior => prior.Key == key) : null;
#if SHADER_DEVELOPMENT_WORKER
                    if (!_resizeCandidate && _developmentViewAttachmentsAreTransient &&
                        _developmentDonor is { _developmentViewAttachmentsAreTransient: true } donor)
                        retained = donor._renderViewTargets.FirstOrDefault(prior => prior.Key == key);
#endif
                    target = CreateRenderViewTarget(key, shadow, discardUnusedAttachments: true, retained: retained);
                    created.Add(target);
                }
                next.Add(target);
            }
            if (created.Count != 0 || reused.Count != 0 || old.Count != 0 || !_renderViewBaseInputs.SequenceEqual(views.MaterialInputs))
            {
                if (RecordingLocalFrame) RestoreLocalRenderViewBindings();
                baseSets = CreateRenderViewBaseSets(views.MaterialInputs.Where(input => input.SampleName is null).ToArray(), next, out basePool);
            }
            PrepareCurrentViews(input, views, next, shadowSize, displacementBounds, prepared, packed, ownedRows, presentation);
        }
        catch
        {
            DestroyViewPool(basePool, baseSets?.Count ?? 0);
            foreach (var target in created) DestroyRenderViewTarget(target);
            throw;
        }
        finally { DiscardThreeViewColors(); }
        if (baseSets is not null)
        {
            DestroyViewPool(_renderViewBasePool, _renderViewBaseSets.Count);
            _renderViewBasePool = basePool;
            _renderViewBaseSets = baseSets;
            _renderViewBaseInputs = views.MaterialInputs.ToArray();
        }
        foreach (var target in reused) _inactiveRenderViews.Remove(target);
        foreach (var target in old.Values)
        {
            if (!views.RetainInactiveViews || target.Key.DepthOnly &&
                next.Any(active => !active.Key.DepthOnly && ViewColorStageKey(active.Key) == ViewColorStageKey(target.Key)))
            {
                DestroyRenderViewTarget(target);
                continue;
            }
            target.Input = null;
            target.Selection = null;
            target.Visible.Clear();
            _inactiveRenderViews.AddFirst(target);
        }
        if (views.RetainInactiveViews && created.Count != 0)
        {
            var node = _inactiveRenderViews.First;
            while (node is not null)
            {
                var following = node.Next;
                var target = node.Value;
                // A new target for the same view with only another instance capacity supersedes
                // the inactive one. Keeping every capacity grew memory without bound when the
                // scene's instance count changed (for example a new Three scene owner per view).
                if (target.Key.DepthOnly &&
                    created.Any(active => !active.Key.DepthOnly && ViewColorStageKey(active.Key) == ViewColorStageKey(target.Key)) ||
                    created.Any(active => active.Key == target.Key with { InstanceCapacity = active.Key.InstanceCapacity }))
                {
                    _inactiveRenderViews.Remove(node);
                    DestroyRenderViewTarget(target);
                }
                node = following;
            }
        }
        if (!views.RetainInactiveViews)
            while (_inactiveRenderViews.Last is { } oldest)
            {
                _inactiveRenderViews.RemoveLast();
                DestroyRenderViewTarget(oldest.Value);
            }
        _renderViewTargets = next;
        if (!RecordingLocalFrame) BindRenderViewProgramImages(views, next);
    }

    private void MakeRenderViewRoom(RenderViewKey key, RenderViews views)
    {
        if (ActiveDeviceBudget is not { } policy) return;
        int bytesPerPixel = RenderViews.AttachmentPixelBytes(key.Format, key.Msaa);
        long required = checked((long)key.Width * key.Height * bytesPerPixel + (long)key.InstanceCapacity * 160 + (256 << 10));
        long committed;
        lock (RenderDeviceMemoryLedger.Sync)
            committed = checked(RenderDeviceMemoryLedger.Used(_memoryDeviceKey) + RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey)
                + policy.ReservedInFlightBytes + Math.Max(0, policy.ReservedUploadBytes - _hostStagingBytes));
        var node = _inactiveRenderViews.Last;
        while (node is not null && required > policy.NativeBytes - committed)
        {
            var target = node.Value;
            var previous = node.Previous;
            if (!views.Views.Any(view => view.Id == target.Key.Id && view.ColorFormat == target.Key.Format &&
                view.Extent.Resolve(_pipelineSettings!.OutputWidth, _pipelineSettings.OutputHeight) == (target.Key.Width, target.Key.Height)))
            {
                committed -= target.NativeBytes;
                _inactiveRenderViews.Remove(node);
                DestroyRenderViewTarget(target);
            }
            node = previous;
        }
    }

    private RenderViewTarget? ViewSamplerTarget(string id, RenderViewPlane plane, bool fallback, PreviousRenderView? previous,
        List<RenderViewTarget> active)
    {
        if (!fallback)
        {
            RenderViewTarget? found = null;
            foreach (var target in active)
            {
                if (target.Key.Id != id) continue;
                if (found is not null) return RequireSingle(active, id);
                found = target;
            }
            return found ?? RequireSingle(active, id);
        }
        static RenderViewTarget RequireSingle(List<RenderViewTarget> targets, string key)
            => targets.Single(target => target.Key.Id == key);
        if (previous is not { } history) return null;
        var node = _inactiveRenderViews.First;
        while (node is not null)
        {
            var key = node.Value.Key;
            if (key.Id == id && key.Format == history.Format && (key.Width, key.Height) == (history.Extent.Width, history.Extent.Height) &&
                (plane == RenderViewPlane.Depth ? key.RetainDepth : !key.DepthOnly))
            {
                _inactiveRenderViews.Remove(node);
                _inactiveRenderViews.AddFirst(node);
                return node.Value;
            }
            node = node.Next;
        }
        return null;
    }

    private static int ViewResourceIndex(ShaderProgram program, string name)
    {
        var resources = program.ResourceData;
        for (int i = 0; i < resources.Length; i++)
            if (resources[i].Name == name) return i;
        return -1;
    }

    private static int TextureResourceIndex(ShaderProgram program, string name)
    {
        int index = 0;
        foreach (var resource in program.ResourceData)
        {
            if (resource.Kind is not ("texture2D" or "textureCube")) continue;
            if (resource.Name == name) return index;
            index++;
        }
        return -1;
    }

    private void BindRenderViewProgramImages(RenderViews views, List<RenderViewTarget> targets)
    {
        _nextViewImageBindings.Clear();
        var bindings = RecordingLocalFrame ? _nextViewImageBindings : _renderViewImageBindings;
        for (int i = 0; i < views.MaterialInputs.Count; i++)
        {
            var input = views.MaterialInputs[i];
            if (input.SampleName is not { } name) continue;
            var producer = ViewSamplerTarget(input.ViewId, input.Plane, input.UseFallback, input.Previous, targets);
            if (producer is null) continue;
            var material = _materials[input.MaterialId];
            var program = material.Program!.Package.Fragment;
            int index = TextureResourceIndex(program, name);
            uint slot = (uint)MaterialShaderAuthoring.TextureBinding(program, index);
            var image = producer.Read(input.Plane, input.ColorIndex);
            bindings.Add(new(material.ProgramSet, slot, material.ProgramImages[name], image));
        }
        if (!RecordingLocalFrame) for (int i = 0; i < views.PostInputs.Count; i++)
        {
            var input = views.PostInputs[i];
            var producer = ViewSamplerTarget(input.ViewId, input.Plane, input.UseFallback, input.Previous, targets);
            if (producer is null) continue;
            var step = UserEffectStep(input.PassId).Custom!;
            int index = ViewResourceIndex(step.Shader!.Program, input.SampleName);
            var image = producer.Read(input.Plane, input.ColorIndex);
            bindings.Add(new(_effectSets[step.Id], (uint)(5 + index),
                ColorViewSampleFallback(step, input.SampleName), image));
        }
        if (RecordingLocalFrame)
        {
            if (views.CubeCapture is not null) CollectCubeProgramBindings(views, _forwardCube!, bindings);
            // Vulkan sets may only be rebound once their last reader has completed.
            // Unchanged bindings are immutable and shared by both commands.
            if (SameImageBindings(_renderViewImageBindings, bindings))
            {
                bindings.Clear();
                return;
            }
            RestoreLocalRenderViewBindings();
            _renderViewImageBindings.AddRange(bindings);
        }
        foreach (var binding in bindings) WriteRenderViewProgramImage(binding);
        if (RecordingLocalFrame) bindings.Clear();
    }

    private static bool SameImageBindings(List<RenderViewImageBinding> old, List<RenderViewImageBinding> next)
    {
        if (old.Count != next.Count) return false;
        for (int i = 0; i < old.Count; i++)
        {
            var a = old[i];
            var b = next[i];
            if (a.Set.Handle != b.Set.Handle || a.Slot != b.Slot || a.Original != b.Original ||
                a.View != b.View || a.CubeMaterial != b.CubeMaterial || a.CubeMipOffset != b.CubeMipOffset) return false;
        }
        return true;
    }

    private void RestoreLocalRenderViewBindings()
    {
        DrainBeforeSceneSnapshotChange("view-image-bindings");
        RestoreRenderViewProgramImages();
    }

    private void RestoreRenderViewProgramImages()
    {
        if (_poisoned || _submitted != _completed) return;
        foreach (var binding in _renderViewImageBindings) WriteRenderViewProgramImage(binding, restore: true);
        _renderViewImageBindings.Clear();
        foreach (var binding in _renderViewPostBufferBindings) WriteRenderViewPostBuffer(binding.Set, binding.Original);
        _renderViewPostBufferBindings.Clear();
    }

    // Steady frames reuse these work areas; WriteRenderViewPostParameters runs on the owner thread only.
    private readonly HashSet<string> _renderViewPostActive = new(StringComparer.Ordinal);
    private readonly List<string> _renderViewPostPasses = [];
    private byte[] _renderViewPostBytes = [];
    private readonly HashSet<string> _viewProducerPending = new(StringComparer.Ordinal);

    // The effect step of a user pass has the id "user-" + PassId. Compare without building that string.
    private static bool IsUserPassId(string stepId, string passId)
        => stepId.Length == passId.Length + 5 && stepId.StartsWith("user-", StringComparison.Ordinal) &&
            stepId.AsSpan(5).SequenceEqual(passId);

    // Same result and exceptions as _effectSteps.Single(step => step.Id == "user-" + passId).
    private EffectStep UserEffectStep(string passId)
    {
        EffectStep? found = null;
        foreach (var step in _effectSteps)
        {
            if (!IsUserPassId(step.Id, passId)) continue;
            if (found is not null) throw new InvalidOperationException("Sequence contains more than one matching element");
            found = step;
        }
        return found ?? throw new InvalidOperationException("Sequence contains no matching element");
    }

    private static bool UsesPostInput(RenderViewPostInput input) => !input.UseFallback || input.Previous is not null;

    private List<string> GroupViewPostInputs(IReadOnlyList<RenderViewPostInput> inputs)
    {
        var passes = _renderViewPostPasses;
        passes.Clear();
        // Pass groups in order of their first input, as GroupBy produced them.
        for (int i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            if (!UsesPostInput(input)) continue;
            bool seen = false;
            foreach (string passId in passes)
                if (passId == input.PassId) { seen = true; break; }
            if (!seen) passes.Add(input.PassId);
        }
        return passes;
    }

    private void WriteRenderViewPostParameters(RenderViews? views)
    {
        if (views is null) return;
        var active = _renderViewPostActive;
        active.Clear();
        var inputs = views.PostInputs;
        var passes = GroupViewPostInputs(inputs);
        try
        {
            foreach (string passId in passes)
            {
                var step = UserEffectStep(passId);
                active.Add(step.Id);
                var pass = step.Custom!;
                var original = _pipelineBuffers[ColorUniformId(pass.Id)];
                if (!_renderViewPostBuffers.TryGetValue(pass.Id, out var buffer) || buffer.Bytes != original.Bytes)
                {
                    var replacement = Buffer(original.Bytes, BufferUsageFlags.StorageBufferBit);
                    if (buffer is not null) Free(buffer);
                    _renderViewPostBuffers[pass.Id] = buffer = replacement;
                }
                // Read only host-authored metadata. The sampled color and depth stay on the GPU.
                int length = checked((int)original.Bytes);
                if (_renderViewPostBytes.Length < length) _renderViewPostBytes = new byte[length];
                var bytes = _renderViewPostBytes.AsSpan(0, length);
                ReadPipelineBuffer(original, bytes);
                var values = MemoryMarshal.Cast<byte, float>(bytes);
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (!UsesPostInput(input) || input.PassId != passId) continue;
                    int index = ViewResourceIndex(pass.Shader!.Program, input.SampleName);
                    var target = ViewSamplerTarget(input.ViewId, input.Plane, input.UseFallback, input.Previous, _renderViewTargets)?.Key;
                    int offset = pass.UniformValues.Length + index * 16;
                    values[offset] = target?.Width ?? 1;
                    values[offset + 1] = target?.Height ?? 1;
                }
                Write(buffer, bytes);
                var set = _effectSets[pass.Id];
                _renderViewPostBufferBindings.Add((set, original));
                WriteRenderViewPostBuffer(set, buffer);
            }
        }
        finally { passes.Clear(); }
        bool obsoleteBuffers = false;
        foreach (string key in _renderViewPostBuffers.Keys)
            if (!active.Contains(key)) { obsoleteBuffers = true; break; }
        if (obsoleteBuffers)
            foreach (string obsolete in _renderViewPostBuffers.Keys.Where(key => !active.Contains(key)).ToArray())
            {
                Free(_renderViewPostBuffers[obsolete]);
                _renderViewPostBuffers.Remove(obsolete);
            }
        active.Clear();
    }

    private List<LocalViewPost>? PrepareLocalRenderViewPost(RenderViews? views)
    {
        if (views is not { PostInputs.Count: > 0 }) return null;
        var slot = _recordingGpuFrame!;
        var copies = _localPostCopies;
        var extents = _localPostExtents;
        copies.Clear();
        extents.Clear();
        var inputs = views.PostInputs;
        foreach (string passId in GroupViewPostInputs(inputs))
        {
            var pass = UserEffectStep(passId).Custom!;
            var source = _pipelineBuffers[ColorUniformId(pass.Id)];
            if (!slot.RenderViewPostBuffers.TryGetValue(pass.Id, out var buffer) || buffer.Bytes != source.Bytes)
            {
                var replacement = Buffer(source.Bytes, BufferUsageFlags.StorageBufferBit, recoverable: true);
                if (buffer is not null) Free(buffer);
                slot.RenderViewPostBuffers[pass.Id] = buffer = replacement;
            }
            // BindColorHistories restored this idle slot's default descriptors, including
            // the 1x1 placeholder for a view that has never produced an image.
            var set = slot.EffectSets[pass.Id];
            WriteRenderViewPostBuffer(set, buffer);
            int start = extents.Count;
            for (int i = 0; i < inputs.Count; i++)
            {
                var input = inputs[i];
                if (!UsesPostInput(input) || input.PassId != passId) continue;
                int index = ViewResourceIndex(pass.Shader!.Program, input.SampleName);
                var target = ViewSamplerTarget(input.ViewId, input.Plane, input.UseFallback, input.Previous, _renderViewTargets);
                if (target is not null)
                    WriteRenderViewProgramImage(set, (uint)(5 + index),
                        target.Read(input.Plane, input.ColorIndex));
                ulong offset = checked((ulong)(pass.UniformValues.Length + index * 16) * sizeof(float));
                extents.Add(new(offset, target?.Key.Width ?? 1, target?.Key.Height ?? 1));
            }
            copies.Add(new(source, buffer, start, extents.Count));
        }
        return copies;
    }

    private void RecordLocalRenderViewPost(List<LocalViewPost> copies)
    {
        if (copies.Count == 0) return;
        // The slot upload has already published this frame's uniforms, view and shadow
        // data. Copy on the queue so recording never maps a buffer in use by an older frame.
        foreach (var copy in copies)
        {
            var region = new BufferCopy(0, 0, copy.Source.Bytes);
            _vk.CmdCopyBuffer(_command, copy.Source.Handle, copy.Target.Handle, 1, in region);
        }
        var ready = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.TransferWriteBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit,
            0, 1, in ready, 0, null, 0, null);
        float* extent = stackalloc float[2];
        foreach (var copy in copies)
            for (int i = copy.Start; i < copy.End; i++)
            {
                var entry = _localPostExtents[i];
                extent[0] = entry.Width;
                extent[1] = entry.Height;
                _vk.CmdUpdateBuffer(_command, copy.Target.Handle, entry.Offset, 2 * sizeof(float), extent);
            }
        ready.DstAccessMask = AccessFlags.ShaderReadBit;
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit,
            0, 1, in ready, 0, null, 0, null);
    }

    private void WriteRenderViewPostBuffer(DescriptorSet set, NativeBuffer buffer)
    {
        var descriptor = new DescriptorBufferInfo(buffer.Handle, 0, buffer.Bytes);
        var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 3,
            DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &descriptor };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }

    private void WriteRenderViewProgramImage(RenderViewImageBinding binding, bool restore = false)
    {
        var image = restore ? binding.Original : binding.View;
        WriteRenderViewProgramImage(binding.Set, binding.Slot, image);
        if (binding.CubeMaterial is not { } material || binding.Original.MipLevels == binding.View.MipLevels) return;

        // The descriptor replaces the one-mip fallback. Its LOD guard must read the
        // replacement's mip count, including on frames that retain the same image.
        int offset = binding.CubeMipOffset;
        if (restore) material.SamplerMetadataOverrides?.Remove(offset);
        else (material.SamplerMetadataOverrides ??= [])[offset] = image.MipLevels;
        Span<byte> metadata = stackalloc byte[sizeof(float)];
        BinaryPrimitives.WriteSingleLittleEndian(metadata, image.MipLevels);
        // Restoring the descriptor also takes effect if the current local recording is abandoned.
        if (restore && RecordingLocalFrame) WriteImmediate(material.ProgramUniform!, metadata, (ulong)offset);
        Write(material.ProgramUniform!, metadata, (ulong)offset);
    }

    private void WriteRenderViewProgramImage(DescriptorSet set, uint slot, NativeImage image)
    {
        var descriptor = new DescriptorImageInfo { ImageView = image.View, ImageLayout = image.Aspect == ImageAspectFlags.DepthBit
            ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.ShaderReadOnlyOptimal };
        var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = slot,
            DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &descriptor };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }

    // A presentation input owns its view rows and cameras for its entire lifetime.
    // The row objects follow the slot's poses, while culling is refreshed before use.
    private sealed class ViewScratch
    {
        internal ForwardFrameInput? Input;
        internal ForwardInstance[] Visible = [];
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ForwardFrameInput, ViewScratch[]> _viewScratch = new();

    private PreparedOffscreenView PrepareThreeView(ForwardFrameInput main, RenderViews views, int index,
        float[] displacement, Func<ForwardMesh, ForwardClipBounds?> meshBounds, PreparedOffscreenView? previous,
        bool sameRows)
    {
        var view = views.Views[index];
        var cache = _viewScratch.GetValue(main, static input => new ViewScratch[input.Scene.Views!.Views.Count]);
        var work = cache[index] ??= new();
        var input = work.Input ??= RenderViewInput(main, views, view, displacement, null).Input;
        if (sameRows && previous is { } prior &&
            PreparedRenderWorld.ReusesSelection(prior.Input.Scene, input.Scene, displacement, false, meshBounds))
            return prior with { Input = input, Reused = true };

        _renderViewCulling.Extract(input.Scene, displacement, false, meshBounds);
        int count = _renderViewCulling.VisibleCount;
        if (work.Visible.Length < count) Array.Resize(ref work.Visible, Math.Max(count, work.Visible.Length * 2));
        for (int i = 0; i < count; i++) work.Visible[i] = _renderViewCulling.At(i);
        return new(input, null, false, work.Visible, _renderViewCulling.CulledCount) { Count = count };
    }

    internal readonly record struct PreparedOffscreenView(ForwardFrameInput Input, string? SkipReason, bool ReverseWinding,
        ForwardInstance[] Visible, int CulledCount)
    {
        internal bool Reused { get; init; }
        internal int Count { get; init; } = Visible.Length;
    }

    private PreparedOffscreenView PrepareOffscreenView(ForwardFrameInput main, RenderViews views, RenderView2D view,
        float[] displacementBounds, Func<ForwardMesh, ForwardClipBounds?> meshBounds, PreparedOffscreenView? previousView = null,
        ForwardFrameInput? previousMain = null, bool sameRows = false)
    {
        if (previousView is { } previous)
        {
            // A Three renderer can animate only the offscreen camera or its ordered draws.
            // Keep row/visibility reuse below, but always carry the current view frame.
            if (view.Camera.ThreeCamera is null && view.Camera.ThreeSequence is null &&
                previousMain is not null && RetainedViewGeometryMatches(previousMain.Scene, main.Scene, views, view))
            {
                if (ReferenceEquals(previousMain, main)) return previous with { Reused = true };
                var scene = main.Scene with { Camera = previous.Input.Scene.Camera, Views = null,
                    DirectionalShadowSelectionCamera = main.Scene.DirectionalShadowSelectionCamera ?? main.Scene.Camera,
                    Instances = previous.Input.Scene.Instances };
                return previous with { Input = main with { Scene = scene }, Reused = true };
            }
            if (sameRows)
            {
                var next = RenderViewInput(main, views, view, displacementBounds, previous.Input.Scene.Instances);
                if (next.SkipReason == previous.SkipReason)
                {
                    if (PreparedRenderWorld.ReusesSelection(previous.Input.Scene, next.Input.Scene, displacementBounds, false, meshBounds))
                        return new(next.Input, next.SkipReason, next.ReverseWinding, previous.Visible, previous.CulledCount) { Reused = true };
                    return Extract(next.Input, next.SkipReason, next.ReverseWinding);
                }
            }
        }
        var (input, skipReason, reverseWinding) = RenderViewInput(main, views, view, displacementBounds, null);
        return Extract(input, skipReason, reverseWinding);

        PreparedOffscreenView Extract(ForwardFrameInput source, string? skip, bool reverse)
        {
            _renderViewCulling.Extract(source.Scene, displacementBounds, validatedFrame: false, meshBounds);
            var visible = new ForwardInstance[_renderViewCulling.VisibleCount];
            for (int i = 0; i < visible.Length; i++) visible[i] = _renderViewCulling.At(i);
            return new(source, skip, reverse, visible, _renderViewCulling.CulledCount);
        }
    }

    private static bool RetainedViewGeometryMatches(ForwardScene previous, ForwardScene next, RenderViews views, RenderView2D view)
    {
        if (next.RetainedVersion is not { } version || !ReferenceEquals(next.Instances, version.LayoutRows) ||
            !ReferenceEquals(previous.Camera, next.Camera))
            return false;
        if (ReferenceEquals(previous.Meshes, next.Meshes) && ReferenceEquals(previous.Instances, next.Instances)) return true;
        if (version.Previous is null || !ReferenceEquals(previous.RetainedVersion?.Identity, version.Previous))
            return false;
        foreach (int row in version.RowChanges)
            if (UsesRow(next.Instances[row])) return false;
        foreach (int mesh in version.MeshChanges)
            foreach (int user in version.Layout.MeshUsers[mesh])
                if (UsesRow(next.Instances[user])) return false;
        return true;

        bool UsesRow(ForwardInstance row) => row.ObjectId == view.Reflection?.ObjectId ||
            views.Includes(view, next.Materials[row.MaterialIndex].Id, row);
    }

    private void ApplyPreparedOffscreenView(RenderViewTarget target, PreparedOffscreenView prepared, uint shadowSize,
        InstancePackingSnapshot? packed)
    {
        target.Selection = null;
        target.Input = prepared.Input;
        target.SkipReason = prepared.SkipReason;
        target.ReverseWinding = prepared.ReverseWinding;
        target.Visible.Clear();
        for (int i = 0; i < prepared.Count; i++) target.Visible.Add(prepared.Visible[i]);
        target.VisibleCount = prepared.Count;
        target.CulledCount = prepared.CulledCount;
        UploadOffscreenView(target, shadowSize, packed);
    }

    private static (ForwardFrameInput Input, string? SkipReason, bool ReverseWinding) RenderViewInput(
        ForwardFrameInput main, RenderViews views, RenderView2D view, float[] displacementBounds, ForwardInstance[]? selectedInstances)
    {
        var source = main.Scene.Camera;
        var camera = view.Camera;
        if (camera.LightViewProjection != source.LightViewProjection || camera.DirectionToLight != source.DirectionToLight ||
            camera.LightColor != source.LightColor || camera.LightIntensity != source.LightIntensity || camera.Ambient != source.Ambient ||
            camera.ViewMaterialValues != view.MaterialValues || camera.ViewShadowPcfRadius != view.ShadowPcfRadius)
            camera = camera with { LightViewProjection = source.LightViewProjection, DirectionToLight = source.DirectionToLight,
            LightColor = source.LightColor, LightIntensity = source.LightIntensity, Ambient = source.Ambient,
            ViewMaterialValues = view.MaterialValues, ViewShadowPcfRadius = view.ShadowPcfRadius };
        string? skipReason = null;
        bool reverseWinding = false;
        if (view.Reflection is { } reflector)
        {
            var surface = main.Scene.RetainedVersion is { } version &&
                version.Layout.Objects.TryGetValue(reflector.ObjectId, out int row) &&
                ReferenceEquals(main.Scene.Instances, version.LayoutRows)
                ? main.Scene.Instances[row]
                : ReflectionSurface(main.Scene, reflector.ObjectId);
            var plane = reflector.Plane();
            if (System.Numerics.Plane.DotCoordinate(plane, source.Eye) <= 0) skipReason = "back-facing";
            else if (!PreparedRenderWorld.IsVisible(main.Scene, surface, 0,
                displacementBounds.Length == 0 ? 0 : displacementBounds[surface.MaterialIndex]))
                skipReason = "offscreen";
            else
            {
                camera = RenderPlanarReflector.Camera(source, reflector) with
                    { ViewMaterialValues = view.MaterialValues, ViewShadowPcfRadius = view.ShadowPcfRadius };
                reverseWinding = true;
            }
        }
        var scene = main.Scene with { Camera = camera, DirectionalShadowSelectionCamera = main.Scene.DirectionalShadowSelectionCamera ?? source,
            Views = null, Instances = skipReason is not null ? [] : selectedInstances ?? SelectViewInstances(main.Scene, views, view) };
        return (main with { Scene = scene }, skipReason, reverseWinding);
    }

    private static ForwardInstance ReflectionSurface(ForwardScene scene, uint objectId)
        => scene.Instances.Single(instance => instance.ObjectId == objectId);

    private static ForwardInstance[] SelectViewInstances(ForwardScene scene, RenderViews views, RenderView2D view)
        => scene.Instances.Where(instance => views.Includes(view, scene.Materials[instance.MaterialIndex].Id, instance)).ToArray();

    private void PrepareRenderView(ForwardFrameInput main, RenderViewTarget target, RenderViews views,
        RenderView2D view, uint shadowSize, float[] displacementBounds, ForwardInstance[]? selectedInstances = null,
        InstancePackingSnapshot? packed = null, bool ownedRows = false, int presentationViewIndex = -1)
    {
        long sceneProfile = BeginSceneProfile();
        bool hasPrevious = ownedRows && target.Selection.HasValue;
        var previous = target.Selection.GetValueOrDefault();
        var previousInput = target.Input;
        bool sameMembership = hasPrevious && previousInput is not null && target.SkipReason is null &&
            SameSelectionRows(previous.Main, main.Scene) &&
            SameAdditionalViewMembership(previous.Main.Views!, views) && SameViewMaterials(previous.Main, main.Scene, raster: false);
        if (ownedRows && presentationViewIndex >= 0 && view.Reflection is null && ReferenceEquals(main.Scene.Views, views))
        {
            // These targets use the same immutable view declaration and selected rows for
            // the life of this input. A presentation slot updates their pose in place.
            var cache = _viewScratch.GetValue(main, static input => new ViewScratch[input.Scene.Views!.Views.Count]);
            var work = cache[presentationViewIndex] ??= new();
            target.Input = work.Input ??= RenderViewInput(main, views, view, displacementBounds, null).Input;
            target.SkipReason = null;
            target.ReverseWinding = false;
        }
        else
            (target.Input, target.SkipReason, target.ReverseWinding) = RenderViewInput(main, views, view, displacementBounds,
                sameMembership ? previousInput!.Scene.Instances : selectedInstances);
        bool sameSelection = sameMembership && target.SkipReason is null &&
            ReferenceEquals(previous.Main.Meshes, main.Scene.Meshes) &&
            previous.Displacement.AsSpan().SequenceEqual(displacementBounds) &&
            PreparedRenderWorld.SameProjection(previousInput!.Scene.Camera.ViewProjection, target.Input.Scene.Camera.ViewProjection);
        bool sameOrder = sameSelection;
        if (!sameSelection)
        {
            target.Selection = null;
            _renderViewCulling.Extract(target.Input.Scene, displacementBounds, validatedFrame: false, MeshClipBounds);
            sameOrder = sameMembership && target.SkipReason is null && SameVisibleOrder(target.Visible, target.VisibleCount, _renderViewCulling);
            if (!sameOrder)
            {
                target.Visible.Clear();
                for (int index = 0; index < _renderViewCulling.VisibleCount; index++) target.Visible.Add(_renderViewCulling.At(index));
            }
            target.VisibleCount = target.Visible.Count;
            target.CulledCount = _renderViewCulling.CulledCount;
        }
        if (ownedRows)
            target.Selection = new(main.Scene, displacementBounds, sameOrder ? previous.Order : new object());
        ProfileScenePhase(ref sceneProfile, "additional-view-visibility");
        UploadOffscreenView(target, shadowSize, packed);
        ProfileScenePhase(ref sceneProfile, "additional-view-instance-upload");
    }

    private void UploadOffscreenView(RenderViewTarget target, uint shadowSize, InstancePackingSnapshot? packed)
    {
        Span<byte> uniform = stackalloc byte[_uniformBytes.Length];
        // A scissored output view still uses the whole framebuffer's window origin.
        uint width = target.Key.OutputOnly ? _renderWidth : (uint)target.Key.Width;
        uint height = target.Key.OutputOnly ? _renderHeight : (uint)target.Key.Height;
        PackFrameUniform(target.Input!, shadowSize, uniform, width, height);
        Write(target.Uniform!, uniform);
        if (target.ShadowlessFrame?.Uniform is { } shadowless)
        {
            MemoryMarshal.Cast<byte, float>(uniform)[48] = 0;
            Write(shadowless, uniform[..(int)ShadowlessColorFrameBytes]);
        }
        if (target.VisibleCount == 0) return;
        if (packed is not null && _activeAttributeOffsets.Length != 0)
            PrepareRenderViewAttributeBindings(target);
        if (packed is not null && packed.TryGetRows(out var rows) && TryUsePackedViewRows(target, packed, rows))
            return;
        target.MainInstanceStart = -1;
        target.InstanceSource = null;
        target.UploadedSelectionOrder = null;
        int size = checked(target.VisibleCount * 160);
        EnsureInstancePackingScratch(size);
        var bytes = _instanceBytes.AsSpan(0, size);
        PackForwardInstances(target.Input!.Scene, target.Visible, bytes);
        _cpuInstanceRowsPacked += target.VisibleCount;
        // A separate view can have stable packed rows even when its selection
        // cannot use the main raster's packed range.
#if SHADER_DEVELOPMENT_WORKER
        if (_developmentViewAttachmentsAreTransient && !HasLocalSlots && !_legacyCpuPreparation)
        {
            UploadRetainedViewRows(target, bytes);
            return;
        }
#endif
        target.UploadedInstanceRows = null;
        WriteViewInstances(target, bytes, retainRows: false);
    }

    private bool TryUsePackedViewRows(RenderViewTarget target, InstancePackingSnapshot packed, Dictionary<uint, int> rows)
    {
        var selection = target.InstanceSelection;
        if (ReferenceEquals(target.InstanceSource, packed) && target.InstanceRevision == packed.ViewRevision && selection.Length == target.VisibleCount)
        {
            int index = 0;
            if (target.Selection is { } receipt && ReferenceEquals(receipt.Order, target.UploadedSelectionOrder))
                index = selection.Length;
            else
                while (index < selection.Length && target.Visible[index].ObjectId == selection[index]) index++;
            if (index == selection.Length)
            {
                target.UploadedSelectionOrder = target.Selection?.Order;
                _cpuAdditionalViewInstanceUploadReuses++;
                return true;
            }
        }

        bool contiguous = true;
        int first = -1;
        for (int i = 0; i < target.VisibleCount; i++)
        {
            if (!rows.TryGetValue(target.Visible[i].ObjectId, out int row)) return false;
            if (i == 0) first = row;
            contiguous &= row == first + i;
        }
        target.MainInstanceStart = contiguous ? first : -1;
        if (!contiguous)
        {
            int size = checked(target.VisibleCount * 160);
            EnsureInstancePackingScratch(size);
            var bytes = _instanceBytes.AsSpan(0, size);
            for (int i = 0; i < target.VisibleCount; i++)
            {
                int row = rows[target.Visible[i].ObjectId];
                packed.Bytes.AsSpan(row * 160, 160).CopyTo(bytes.Slice(i * 160, 160));
            }
            _cpuAdditionalViewInstanceRowsCopied += target.VisibleCount;
            UploadRetainedViewRows(target, bytes);
        }
        if (selection.Length != target.VisibleCount) selection = new uint[target.VisibleCount];
        for (int i = 0; i < selection.Length; i++) selection[i] = target.Visible[i].ObjectId;
        target.InstanceSelection = selection;
        target.InstanceSource = packed;
        target.InstanceRevision = packed.ViewRevision;
        target.UploadedSelectionOrder = target.Selection?.Order;
        return true;
    }

    private void UploadRetainedViewRows(RenderViewTarget target, ReadOnlySpan<byte> bytes)
    {
        if (target.UploadedInstanceRows is { } previous && bytes.SequenceEqual(previous))
        {
            _cpuAdditionalViewInstanceUploadReuses++;
            return;
        }
        WriteViewInstances(target, bytes, retainRows: true);
        if (target.UploadedInstanceRows?.Length != bytes.Length) target.UploadedInstanceRows = new byte[bytes.Length];
        bytes.CopyTo(target.UploadedInstanceRows);
    }

    private void WriteViewInstances(RenderViewTarget target, ReadOnlySpan<byte> bytes, bool retainRows = false)
    {
        var buffer = target.Instances;
#if SHADER_DEVELOPMENT_WORKER
        if (retainRows && buffer is null && !_resizeCandidate && _developmentDonor is { } donor &&
            donor._renderViewTargets.FirstOrDefault(view => view.Key == target.Key) is
                { Instances: { } previous, UploadedInstanceRows: { } rows } &&
            bytes.SequenceEqual(rows) && _developmentBorrowedBuffers.Add(previous))
        {
            target.Instances = previous;
            _developmentReusedInstanceBuffers++;
            return;
        }
#endif
        bool borrowed = buffer is not null && _developmentDonor is not null && _developmentBorrowedBuffers.Contains(buffer);
        if (buffer is null || borrowed)
        {
            var replacement = Buffer((ulong)target.Key.InstanceCapacity * 160, BufferUsageFlags.VertexBufferBit,
                memoryKind: RenderMemoryKind.GeometryAndInstances);
            if (buffer is not null) Free(buffer);
#if SHADER_DEVELOPMENT_WORKER
            if (borrowed) _developmentReusedInstanceBuffers--;
#endif
            target.Instances = buffer = replacement;
        }
        Write(buffer, bytes);
    }

    private Dictionary<string, DescriptorSet> CreateRenderViewBaseSets(IReadOnlyList<RenderViewMaterialInput> inputs,
        List<RenderViewTarget> targets, out DescriptorPool pool)
    {
        pool = default;
        var sets = new Dictionary<string, DescriptorSet>(StringComparer.Ordinal);
        if (inputs.Count == 0) return sets;
        uint count = (uint)inputs.Count;
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2] { new(DescriptorType.SampledImage, count), new(DescriptorType.Sampler, count) };
        var create = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = count, PoolSizeCount = 2, PPoolSizes = sizes };
        Check(CreateBudgetDescriptorPool(_device, in create, null, out pool), "CreateRenderViewMaterialPool");
        Created();
        var layout = _materialLayout;
        var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &layout };
        var byId = targets.ToDictionary(target => target.Key.Id, StringComparer.Ordinal);
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[2];
        try
        {
            foreach (var input in inputs)
            {
                Check(_vk.AllocateDescriptorSets(_device, in allocate, out var set), "AllocateRenderViewMaterialSet");
                Created();
                sets.Add(input.MaterialId, set);
                var image = new DescriptorImageInfo { ImageView = byId[input.ViewId].Color.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
                var sampler = new DescriptorImageInfo { Sampler = _sampler };
                writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1,
                    DescriptorType = DescriptorType.SampledImage, PImageInfo = &image };
                writes[1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1,
                    DescriptorType = DescriptorType.Sampler, PImageInfo = &sampler };
                _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);
            }
            return sets;
        }
        catch
        {
            DestroyViewPool(pool, sets.Count);
            pool = default;
            throw;
        }
    }

    private void RecordViewProducers(RenderViews views, CompiledRenderGraph graph, int passIndex,
        ref int boundary, ref int draws, ref int instanceDraws)
    {
        string id = graph.Passes[passIndex].Id;
        int end = boundary;
        for (int p = 0; p < views.PostInputs.Count; p++)
        {
            var input = views.PostInputs[p];
            if (!input.UseFallback && IsUserPassId(id, input.PassId))
                end = Math.Max(end, RenderViewTargetIndex(input.ViewId) + 1);
        }
        if (end == boundary) return;

        // A view cannot read a field produced by its own consumer or a later dispatch.
        var pending = _viewProducerPending;
        pending.Clear();
        for (int p = passIndex; p < graph.Passes.Length && graph.Passes[p].Id != "forward-pass"; p++)
            foreach (var access in graph.Passes[p].Accesses)
                if (access.Access == "compute-write") pending.Add(access.ResourceId);
        for (int i = boundary; i < end && pending.Count != 0; i++)
        {
            var target = _renderViewTargets[i];
            if (target.Hold && target.Initialized) continue;
            foreach (var instance in target.Visible)
            {
                var material = target.Input!.Scene.Materials[instance.MaterialIndex];
                if (DeclaredMaterialBinding(material) is not { } binding) continue;
                foreach (var (name, field) in binding.FieldBindings)
                    if (pending.Contains(field.ResourceId))
                        throw new RenderContractException("RENDER_VIEW_READ_ORDER",
                            $"{target.Key.Id} reads {field.ResourceId} via {material.Id}/{name} before its producer.");
            }
        }
        // Earlier numerical fields can be read by this view before the graph's main Forward barrier.
        var visible = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.ShaderWriteBit | AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.ShaderReadBit };
        _vk.CmdPipelineBarrier(_command, EffectStage("compute") | PipelineStageFlags.TransferBit,
            PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit, 0, 1, in visible, 0, null, 0, null);
        RecordRenderViews(ref boundary, end, ref draws, ref instanceDraws);
    }

    private int RenderViewTargetIndex(string viewId)
    {
        for (int i = 0; i < _renderViewTargets.Count; i++)
            if (_renderViewTargets[i].Key.Id == viewId) return i;
        return -1;
    }

    private void RecordRenderViews(ref int boundary, int end, ref int draws, ref int instanceDraws)
    {
        const PipelineStageFlags readers = PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;
        while (boundary < end)
        {
            var target = _renderViewTargets[boundary];
            RecordCubeAt(boundary++, ref draws, ref instanceDraws);
            if (target.Hold && target.Initialized) continue;
            string? profileId = _gpuProfileActive ? "view-offscreen-" + target.Key.Id : null;
            int viewTiming = _gpuProfileDetailQueries.Handle != 0
                ? BeginGpuProfileDetail(profileId!)
                : -1;
            var raster = target.Raster;
            var depth = target.Depth!;
            int firstDraw = draws;
            string? workId = RecordingGpuWork ? "view-offscreen-" + target.Key.Id : null;
            int rasterWork = workId is null ? -1 : BeginGpuWork(workId);
            BeginRasterWork();
            _recordViewDrawProfile = viewTiming >= 0 && ProfileDrawTimings ? target.Key.Id : null;
            try { RecordRenderViewRaster(target, ref draws, ref instanceDraws); }
            finally { _recordViewDrawProfile = null; }
            if (profileId is not null) EndRasterWork(profileId, draws - firstDraw);
            if (workId is not null) EndGpuWork(workId, rasterWork);

            int publicationTiming = viewTiming >= 0 && ProfileViewTimings
                ? BeginGpuProfileDetail("view-publication/" + target.Key.Id)
                : -1;
            string? publicationId = RecordingGpuWork ? "view-publication/" + target.Key.Id : null;
            int publicationWork = publicationId is null ? -1 : BeginGpuWork(publicationId);
            if (target.Shared is not null) PublishThreeView(target, readers);
            else if (raster is not null && target.Conversion is { } converted)
            {
                Transition(raster, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
                    PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit, AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit);
                Transition(converted, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
                    PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, AccessFlags.TransferWriteBit);
                var region = new ImageBlit { SrcSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
                    DstSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1) };
                region.SrcOffsets[1] = new(target.Key.Width, target.Key.Height, 1);
                region.DstOffsets[1] = region.SrcOffsets[1];
                _vk.CmdBlitImage(_command, raster.Handle, ImageLayout.TransferSrcOptimal,
                    converted.Handle, ImageLayout.TransferDstOptimal, 1, &region, Filter.Nearest);
                Transition(converted, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                    PipelineStageFlags.TransferBit, readers, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
            }
            else if (raster is not null)
                Transition(raster, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal,
                    PipelineStageFlags.ColorAttachmentOutputBit, readers, AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);
            if (target.Shared is null && target.Key.RetainDepth)
                Transition(depth, ImageLayout.DepthStencilAttachmentOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
                    target.Resolve.Enabled ? PipelineStageFlags.ColorAttachmentOutputBit : PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit, readers,
                    target.Resolve.Enabled ? AccessFlags.ColorAttachmentWriteBit : AccessFlags.DepthStencilAttachmentWriteBit, AccessFlags.ShaderReadBit);
            if (publicationId is not null) EndGpuWork(publicationId, publicationWork);
            EndGpuProfileDetail(publicationTiming);
            EndGpuProfileDetail(viewTiming);
        }
    }

    private void RecordRenderViewRaster(RenderViewTarget target, ref int draws, ref int instanceDraws)
    {
        // Multisample view passes own their initial transitions and the dependency on earlier readers.
        if (!target.Resolve.Enabled)
        {
            if (!target.Key.DepthOnly)
            {
                StartColor(target.Raster!);
                StartColor(target.ObjectIds!);
            }
            void StartColor(NativeImage image) =>
                Transition(image, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal,
                    PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.ColorAttachmentOutputBit, 0, AccessFlags.ColorAttachmentWriteBit);
            Transition(target.Depth!, ImageLayout.Undefined, ImageLayout.DepthStencilAttachmentOptimal, PipelineStageFlags.TopOfPipeBit,
                PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit, 0, AccessFlags.DepthStencilAttachmentWriteBit);
        }
        _recordingRenderView = target;
        try { RecordForward(target.Input!, target.Frame, target.Visible, 0, ref draws, ref instanceDraws); }
        finally { _recordingRenderView = null; }
    }

    private RenderPass OffscreenViewPass(bool retainDepth, Format colorFormat = Format.Undefined)
    {
        ref RenderPass pass = ref OffscreenViewPassSlot(retainDepth, colorFormat);
        if (pass.Handle != 0) return pass;
        // Match the single-sample Forward subpass so every existing material pipeline remains compatible.
        // Only color and explicitly retained depth can be sampled by an offscreen view's consumers.
        AttachmentDescription* attachments = stackalloc AttachmentDescription[3]
        {
            Attachment(colorFormat == Format.Undefined ? _color.Format : colorFormat, ImageLayout.ColorAttachmentOptimal),
            Attachment(Format.R32Uint, ImageLayout.ColorAttachmentOptimal),
            Attachment(_depthFormat, ImageLayout.DepthStencilAttachmentOptimal)
        };
        attachments[1].LoadOp = AttachmentLoadOp.DontCare;
        attachments[1].StoreOp = AttachmentStoreOp.DontCare;
        if (!retainDepth) attachments[2].StoreOp = AttachmentStoreOp.DontCare;
        AttachmentReference* colors = stackalloc AttachmentReference[2]
        {
            new(0, ImageLayout.ColorAttachmentOptimal),
            new(1, ImageLayout.ColorAttachmentOptimal)
        };
        var depth = new AttachmentReference(2, ImageLayout.DepthStencilAttachmentOptimal);
        var subpass = new SubpassDescription
        {
            PipelineBindPoint = PipelineBindPoint.Graphics,
            ColorAttachmentCount = 2,
            PColorAttachments = colors,
            PDepthStencilAttachment = &depth
        };
        var create = new RenderPassCreateInfo
        {
            SType = StructureType.RenderPassCreateInfo,
            AttachmentCount = 3,
            PAttachments = attachments,
            SubpassCount = 1,
            PSubpasses = &subpass
        };
        Check(_vk.CreateRenderPass(_device, in create, null, out pass), "CreateOffscreenViewPass");
        Created();
        return pass;
    }

    private ref RenderPass OffscreenViewPassSlot(bool retainDepth, Format colorFormat)
    {
        if (colorFormat == Format.Undefined || colorFormat == _color.Format)
            return ref (retainDepth ? ref _offscreenViewDepthPass : ref _offscreenViewPass);
        if (colorFormat == Format.R8G8B8A8Unorm)
            return ref (retainDepth ? ref _byteColorViewDepthPass : ref _byteColorViewPass);
        return ref (retainDepth ? ref _fullColorViewDepthPass : ref _fullColorCubePass);
    }

    private void DestroyOffscreenViewPasses()
    {
        foreach (var frame in _mainResolveFrames.Values)
        {
            _vk.DestroyFramebuffer(_device, frame, null);
            Destroyed();
        }
        foreach (var pass in _multisampleViewPasses.Values)
        {
            _vk.DestroyRenderPass(_device, pass, null);
            Destroyed();
        }
        foreach (var pass in new[] { _offscreenViewPass, _offscreenViewDepthPass, _fullColorCubePass, _fullColorViewDepthPass,
            _byteColorViewPass, _byteColorViewDepthPass })
        {
            if (pass.Handle == 0) continue;
            _vk.DestroyRenderPass(_device, pass, null);
            Destroyed();
        }
    }

    private void CommitRenderViewInspection()
    {
        if (_renderViewInspection.Length != _renderViewTargets.Count)
            _renderViewInspection = new ViewObservation[_renderViewTargets.Count];
        for (int i = 0; i < _renderViewTargets.Count; i++)
        {
            var target = _renderViewTargets[i];
            target.Initialized = true;
            var format = target.Key.DepthOnly || target.Key.Format == RenderViewColorFormat.Rgba8Unorm ? target.Key.Format :
                target.Color.Format == Format.R16G16B16A16Sfloat ? RenderViewColorFormat.Rgba16Float : RenderViewColorFormat.Rgba32Float;
            _renderViewInspection[i] = new(target.Key, format, target.VisibleCount, target.CulledCount, target.NativeBytes, target.SkipReason);
        }
    }

    private void DestroyRenderViewTarget(RenderViewTarget target)
    {
        DestroyViewPool(target.FramePool, target.Frame.Set.Handle == 0 ? 0 : 1);
        DestroyViewPool(target.AttributePool, (target.AttributeSet.Handle == 0 ? 0 : 1) +
            (target.ShadowlessAttributeSet.Handle == 0 ? 0 : 1));
        if (target.ShadowlessFrame is { } shadowless) DestroyDirectionalShadowMap(shadowless, true);
        if (target.Framebuffer.Handle != 0)
        {
            _vk.DestroyFramebuffer(_device, target.Framebuffer, null);
            Destroyed();
        }
        ReleaseThreeView(target);
        foreach (var image in new[] { target.Raster, target.Conversion, target.Depth, target.ObjectIds, target.MultisampleColor, target.MultisampleDepth })
            if (image is not null) Free(image);
        if (target.Uniform is not null) Free(target.Uniform);
        if (target.Instances is not null) Free(target.Instances);
    }

    private void DestroyViewPool(DescriptorPool pool, int sets)
    {
        if (pool.Handle == 0) return;
        _vk.DestroyDescriptorPool(_device, pool, null);
        Destroyed();
        for (int i = 0; i < sets; i++) Destroyed();
    }

    private void DestroyRenderViews()
    {
        DiscardThreeViewColors();
        DestroyViewPool(_renderViewBasePool, _renderViewBaseSets.Count);
        _renderViewBasePool = default;
        _renderViewBaseSets.Clear();
        _renderViewBaseInputs = [];
        foreach (var target in _renderViewTargets) DestroyRenderViewTarget(target);
        _renderViewTargets.Clear();
        foreach (var target in _inactiveRenderViews) DestroyRenderViewTarget(target);
        _inactiveRenderViews.Clear();
        foreach (var buffer in _renderViewPostBuffers.Values) Free(buffer);
        _renderViewPostBuffers.Clear();
        _renderViewInspection = [];
    }
}
