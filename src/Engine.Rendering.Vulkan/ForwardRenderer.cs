using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed record UiOverlayShaderPaths(string Vertex,string Fragment)
{
    /// <summary>For CSS backdrop-filter: ui-overlay.blur.frag.spv and ui-overlay.backdrop.frag.spv.</summary>
    public string? Blur { get; init; }
    public string? Backdrop { get; init; }
}
public sealed record ForwardShaderPaths(string Vertex,string Fragment,string ShadowVertex,string UiVertex,string UiFragment,string ReflectionJson)
{ public DriverPipelineCacheBudget? PipelineCacheBudget {get;init;} internal string? PipelineCacheIdentity {get;init;} public uint? PhysicalDeviceIndex {get;init;} public UiOverlayShaderPaths? OverlayShaders {get;init;} public MaterialShaderPackage? MaterialPackage { get; init; } public MaterialProgramLibrary? MaterialPrograms { get; init; } internal SpirvAsset? OwnedUiVertex { get; init; } internal SpirvAsset? OwnedUiFragment { get; init; } public byte[]? InitialForwardFragmentPayload{get;init;} public string? InitialForwardFragmentSourceSha256{get;init;} public bool HardwareSrgbTextures=>MaterialPackage is not null;
  /// <summary>Opt in to the fixed Forward FXAA compute product. Null retains the original direct Forward path.</summary>
  public string? DefaultFxaaCompute {get;init;}
  internal ForwardMsaaShaderProducts? OwnedMsaaShaders {get;init;} }
/// <summary>Opaque renderer-issued static asset handle. Native resource or asset epoch changes make old handles invalid.</summary>
public sealed class ForwardPreparedPreview
{
    internal ForwardRenderer Owner{get;}
    internal ForwardPreviewAssets Assets{get;}
    public string RunId=>Assets.RunId;
    public string BuildHash=>Assets.BuildHash;
    public string AssetHash=>Assets.AssetHash;
    public uint RenderEpoch=>Assets.RenderEpoch;
    internal ForwardPreparedPreview(ForwardRenderer owner,ForwardPreviewAssets assets){Owner=owner;Assets=assets;}
}
/// <summary>Bounded opaque Forward/PBR backend. All captured pixels/depth/IDs originate from GPU attachments.</summary>
public sealed unsafe partial class ForwardRenderer:IDisposable
{
    public const uint Width=256,Height=256;
    private uint _renderWidth=Width,_renderHeight=Height;
    private readonly bool _gpuPresentation;
    private readonly string? _defaultFxaaShaderPath;
    private readonly bool _legacyDeferredAllocations;
    private bool CompactDeferredAllocations=>IsDeferred&&!_legacyDeferredAllocations;
    private readonly SystemVulkanContext _context;
    private readonly Vk _vk;
    private Instance _instance;private PhysicalDevice _physical;private Device _device;private Queue _queue;private Format _depthFormat;
    private CommandPool _commandPool;private CommandBuffer _command;private Fence _fence;private QueryPool _queries;
    private RenderPass _forwardPass,_shadowPass;private Framebuffer _forwardFramebuffer;private PipelineLayout _pipelineLayout,_uiLayout;private Pipeline _forwardPipeline,_shadowPipeline,_uiPipeline;
    private DescriptorSetLayout _frameLayout,_materialLayout;private DescriptorPool _framePool;private Sampler _sampler;
    private NativeImage _color=null!,_depth=null!,_ids=null!;
    private readonly bool _usesSurfaceData;
    private readonly bool _usesDepthDerivedForwardAo;
    private readonly bool _usesMotion;
#if SHADER_DEVELOPMENT_WORKER
    private MaterialShaderPackage? _defaultMaterialPackage;
#else
    private readonly MaterialShaderPackage? _defaultMaterialPackage;
#endif
    private NativeImage? _surfaceData;
    private readonly Dictionary<uint,ShadowTarget> _shadows=[];
    private NativeBuffer _uniform=null!,_instances=null!,_ui=null!,_readback=null!;
    private readonly Dictionary<string,MeshTarget> _meshes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,MaterialTarget> _materials=new(StringComparer.Ordinal);
    private string[] _activeMaterialIds=[];
    private readonly List<MaterialTarget> _materialCandidates=[];
    private readonly List<NativeImage> _images=[];private readonly List<NativeBuffer> _buffers=[];
    private PreparedRenderWorld _prepared=new(4096);
    private readonly List<ForwardBarrierExecution> _executedBarriers=[];
    private readonly List<ForwardReadbackCopy> _frameCopies=[];
    private ForwardReadbackObservation? _readbackResult;
    private long? _localReadbackSerial;
    private ForwardReadbackObservation? _lastReadbackObservation
    {
        get => _localReadbackSerial is { } serial ? new([], 0, serial, serial) : _readbackResult;
        set { _readbackResult = value; _localReadbackSerial = null; }
    }
    private ForwardPreparedPreview? _preparedPreview;
    private readonly ShaderDevelopmentSubmissionLedger _submissions = new();
    private readonly SpirvAsset _vertex,_shadow,_uiVertex,_uiFragment;
    private SpirvAsset _fragment;
    private int _ownerThread=Environment.CurrentManagedThreadId;
    private long _created,_destroyed,_allocation,_peakAllocation,_submitted,_completed;
    private readonly uint? _requestedPhysicalDeviceIndex;
    private bool _disposed,_poisoned;private string? _poisonReason;private float _timestampPeriod;private uint _timestampBits;
    private uint _subPixelPrecisionBits;
    public VulkanDeviceInfo DeviceInfo{get;private set;}=null!;
    public string ShaderLayoutJson{get;private set;}="";
    private sealed class NativeBuffer{public VkBuffer Handle;public DeviceMemory Memory;public ulong Bytes,Allocation;public uint MemoryTypeIndex;}
    private sealed class NativeImage{public Image Handle;public DeviceMemory Memory;public ImageView View;public ulong Allocation;public uint Width,Height,MipLevels=1,Layers=1;public Format Format;public ImageAspectFlags Aspect;
        // A depth/stencil image samples and copies its depth aspect through View/Aspect; layout barriers and the
        // attachment view must cover both aspects.
        public ImageView AttachmentView;public ImageAspectFlags BarrierAspect;}
    // The main Forward depth, D32_SFLOAT_S8_UINT when RenderPipelineSettings.Stencil is set. Shadow maps and other depth
    // images keep _depthFormat.
    private Format _mainDepthFormat;
    private bool UsesStencil=>_pipelineSettings?.Stencil==true;
    private static bool HasStencil(Format format)=>format is Format.D32SfloatS8Uint or Format.D24UnormS8Uint or Format.D16UnormS8Uint;
    private sealed class ShadowTarget{public NativeImage Image=null!;public Framebuffer Framebuffer;public DescriptorSet Set;public Matrix4x4? CullingProjection;public NativeBuffer? MergedInstances;public ShadowPackingReceipt? PackedRanges;public Extent2D LastDrawnSize;}
    private sealed class MeshTarget{public NativeBuffer Vertices=null!,Indices=null!;public NativeBuffer? Tangents;public byte[] TangentBytes=[];public uint IndexCount;public byte[] VertexBytes=[],IndexBytes=[];public ForwardMesh? VertexStreams;public ForwardClipBounds? ClipBounds;
        public bool MutableGeometry;
        public MeshMemoryPlacement Placement;
        public LocalShadowMesh? LocalShadowGeometry;
        public (string Hash, Vector3 Min, Vector3 Max)? LocalShadowBounds;
        // The private immutable copy whose bytes VertexBytes/IndexBytes hold, or null when unproven.
        public ForwardMesh? OwnedSource;
        public MeshTarget CopyReceipt() => (MeshTarget)MemberwiseClone();
        private string? hash = "";
        /// <summary>The content identity. A mesh that a local frame deforms every frame computes it only when it is read.</summary>
        public string Hash
        {
            get => hash ??= HashMeshContent(VertexBytes, IndexBytes, TangentBytes, VertexStreams);
            set => hash = value;
        }
        public void DeferHash() => hash = null;
        // Set while no other receipt shares VertexBytes. A deformation may then reuse the array it retires.
        public bool OwnsVertexBytes;
        public byte[]? SpareVertexBytes;
    }
    private sealed class MaterialTarget
    {
        public NativeImage Image=null!;public PbrTarget? Pbr;public DescriptorPool Pool;public DescriptorSet Set;public Sampler Sampler;public ulong LogicalBytes;public bool HasBaseTexture, BaseTextureOpaque;public string Hash="";public ForwardMaterialBlend Blend;public Pipeline AdditivePipeline,PremultipliedPipeline;public ProgramTarget? Program;public MaterialProgramBinding? Binding;public NativeBuffer? ProgramUniform,ProgramLights,ProgramShadow;public DescriptorPool ProgramPool;public DescriptorSet ProgramSet;public readonly Dictionary<string,NativeImage> ProgramImages=new(StringComparer.Ordinal);public readonly List<Sampler> ProgramSamplers=[];public long UniformWrites;
        private string? valueHash;
        private UniformDigest? valueDigest;
        public UniformDigest? ValueDigest
        {
            get => valueDigest;
            set { valueDigest = value; valueHash = null; }
        }
        public string ValueHash => valueHash ??= valueDigest?.Hex() ?? "";
        public Dictionary<int, uint>? SamplerMetadataOverrides;
        public string? DiagnosticId, DiagnosticKey, DiagnosticScalars;
        public float[]? DiagnosticInputs;
    }
    private sealed class GpuFailure(string message):InvalidOperationException(message);
    /// <summary>Create the default renderer without a pipeline settings/paths pair.
    /// Minimal construction: ForwardRenderer.CreateDefault(shaderPaths, gpuPresentation: true).</summary>
    public static ForwardRenderer CreateDefault(ForwardShaderPaths paths, bool gpuPresentation=false,
        bool profileInitialization=false, string? pipelineCacheDirectory=null) =>
        new(paths,null,null,null,gpuPresentation,profileInitialization,pipelineCacheDirectory);

    /// <summary>Checks the minimum dimensions. The GPU and window surface validate the upper bounds.</summary>
    public static bool IsWindowPresentationExtent(int width, int height) => width >= 960 && height >= 540;

    internal static bool IsWindowResizeExtent(int width, int height) => width >= 16 && height >= 16;

    private readonly bool _windowPresentationExtent;

    private void ValidatePresentationDeviceExtent(int width, int height, string role)
    {
        uint maxWidth = Math.Min(_deviceLimits.MaxImageDimension2D, _deviceLimits.MaxFramebufferWidth);
        uint maxHeight = Math.Min(_deviceLimits.MaxImageDimension2D, _deviceLimits.MaxFramebufferHeight);
        if (width > maxWidth || height > maxHeight)
            throw new RenderContractException("GPU_PRESENT_DEVICE_EXTENT", $"{role} requested {width}x{height}; device maximum {maxWidth}x{maxHeight}.");
    }

    /// <summary>Create the standard Forward renderer with an explicit window-sized output.</summary>
    public static ForwardRenderer CreateDefaultPresentation(ForwardShaderPaths paths, int width, int height,
        bool profileInitialization = false, string? pipelineCacheDirectory = null)
        => new(paths, null, null, null, true, profileInitialization, pipelineCacheDirectory, null, (width, height));

    /// <summary>As <see cref="CreateDefaultPresentation(ForwardShaderPaths,int,int,bool,string?)"/>, with the device that presents to the window.</summary>
    public static ForwardRenderer CreateDefaultPresentation(ForwardShaderPaths paths, int width, int height, WindowPresentPath presentPath,
        bool profileInitialization = false, string? pipelineCacheDirectory = null)
        => new(paths, null, null, null, true, profileInitialization, pipelineCacheDirectory, null, (width, height), requestedPresentPath: presentPath);

    /// <summary>Create an HDR pipeline with a window-sized output and optional authored DisplaySrgb reconstruction.</summary>
    public static ForwardRenderer CreateWindowPipeline(ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths pipelinePaths, bool profileInitialization = false, string? pipelineCacheDirectory = null)
    {
        if (settings is null || pipelinePaths is null) throw PipelineArguments(settings, pipelinePaths);
        return new(paths, settings, pipelinePaths, null, true, profileInitialization, pipelineCacheDirectory, null,
            (settings.OutputWidth, settings.OutputHeight));
    }

    /// <summary>Create the default Forward renderer at an explicitly scaled presentation extent.
    /// The existing default constructor remains fixed at 1920x1080. The scaled extent uses the
    /// same 960..1920 by 540..1080, 16:9 limits as the existing presentation-upscale profile.</summary>
    public static ForwardRenderer CreateScaledDefaultPresentation(ForwardShaderPaths paths, int width, int height,
        bool profileInitialization=false, string? pipelineCacheDirectory=null)
    {
        if(width is <960 or >1920 || height is <540 or >1080 || Math.Abs((long)width*1080-(long)height*1920)>1920)
            throw new RenderContractException("GPU_PRESENT_RENDER_EXTENT", "render axes must be 960..1920 by 540..1080 and match 16:9 within one pixel");
        return new(paths,null,null,null,true,profileInitialization,pipelineCacheDirectory,null,(width,height));
    }

    /// <summary>Create an explicit pipeline renderer. Both settings and pipelinePaths are required;
    /// the existing constructor remains available for compatibility.</summary>
    public static ForwardRenderer CreatePipeline(ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths pipelinePaths, FsrcnnModel? model=null, bool gpuPresentation=false,
        bool profileInitialization=false, string? pipelineCacheDirectory=null)
    {
        if(settings is null || pipelinePaths is null)throw PipelineArguments(settings,pipelinePaths);
        return new(paths,settings,pipelinePaths,model,gpuPresentation,profileInitialization,pipelineCacheDirectory);
    }
    private static void ValidateSpatialUpscale(RenderPipelineShaderPaths paths, RenderSpatialUpscale upscale)
    {
        if (!Enum.IsDefined(upscale)) throw new RenderContractException("GPU_PRESENT_UPSCALE_MODE");
        if (upscale is RenderSpatialUpscale.Fsr1 or RenderSpatialUpscale.Nis &&
            (!float.IsFinite(paths.PresentationSharpness) || paths.PresentationSharpness is < 0 or > 1))
            throw new RenderContractException("GPU_PRESENT_UPSCALE_SHARPNESS", "expected a finite value from 0 to 1");
        ValidateCompactUpscale(paths, upscale);
    }
    private static RenderContractException PipelineArguments(RenderPipelineSettings? settings,RenderPipelineShaderPaths? pipelinePaths) =>
        new("PIPELINE_ARGUMENTS",$"settings={(settings is null?"null":"provided")}; pipelinePaths={(pipelinePaths is null?"null":"provided")}; required=both provided or both null. Use ForwardRenderer.CreateDefault(paths, gpuPresentation: true), or CreatePipeline(paths, settings, pipelinePaths). See SDK docs/getting-started.md#renderer-construction.");

    /// <summary>Query this live device and active profile, including fixed presentation or default extents.
    /// Explicit offscreen pipelines accept independent render/output axes 16..512; no limit is raised.</summary>
    public RenderExtentLimits QueryExtentLimits()
    {
        // Device limits and configured extents only; no need to complete a submitted frame.
        CheckOwner(); _vk.GetPhysicalDeviceProperties(_physical, out var properties);
        int device = (int)Math.Min(properties.Limits.MaxImageDimension2D,
            Math.Min(properties.Limits.MaxFramebufferWidth, properties.Limits.MaxFramebufferHeight));
        bool fixedExtent = _gpuPresentation || _pipelineSettings is null;
        int rw=(int)_renderWidth, rh=(int)_renderHeight;
        int ow=_pipelineSettings?.OutputWidth ?? rw, oh=_pipelineSettings?.OutputHeight ?? rh;
        int maximum=Math.Min(512,device);
        return new(DeviceInfo.Name, _gpuPresentation ? "gpu-presentation" : _pipelineSettings is null ? "default-offscreen" : "pipeline-offscreen",
            (int)properties.Limits.MaxImageDimension2D,
            fixedExtent?rw:16, fixedExtent?Math.Min(rw,device):maximum,
            fixedExtent?rh:16, fixedExtent?Math.Min(rh,device):maximum,
            fixedExtent?ow:16, fixedExtent?Math.Min(ow,device):maximum,
            fixedExtent?oh:16, fixedExtent?Math.Min(oh,device):maximum,
            fixedExtent?rw*rh:262144, fixedExtent?ow*oh:262144, rw,rh,ow,oh,
            _pipelineSettings is null ? "Capture / CapturePreview" : "CapturePipeline",
            _neuralModel is not null ? "output=2*render; render axes<=256" : fixedExtent ? "fixed render/output dimensions; window client size independent" : "render/output independent; capture=output");
    }

    private bool _distributionAuditRegistered;
    public ForwardRenderer(ForwardShaderPaths paths):this(paths,null,null,null){}
    public ForwardRenderer(ForwardShaderPaths paths,RenderPipelineSettings? settings,RenderPipelineShaderPaths? pipelinePaths,FsrcnnModel? model=null,bool gpuPresentation=false,bool profileInitialization=false,string? pipelineCacheDirectory=null)
        : this(paths,settings,pipelinePaths,model,gpuPresentation,profileInitialization,pipelineCacheDirectory,null) { }
    internal ForwardRenderer(ForwardShaderPaths paths,RenderPipelineSettings? settings,RenderPipelineShaderPaths? pipelinePaths,FsrcnnModel? model,bool gpuPresentation,bool profileInitialization,string? pipelineCacheDirectory,string? gpuFrameTimingDirectory)
        : this(paths,settings,pipelinePaths,model,gpuPresentation,profileInitialization,pipelineCacheDirectory,gpuFrameTimingDirectory,null) { }
    internal ForwardRenderer(ForwardShaderPaths paths,RenderPipelineSettings? settings,RenderPipelineShaderPaths? pipelinePaths,FsrcnnModel? model,bool gpuPresentation,bool profileInitialization,string? pipelineCacheDirectory,string? gpuFrameTimingDirectory,(int Width,int Height)? presentationExtent,
        ForwardRenderer? developmentDonor = null, bool resizeCandidate = false, ForwardFrameRecorder? frameRecorder = null,
        WindowPresentPath? requestedPresentPath = null)
    {
        // A caller that names no path gets the one its system can present with; a named path is never replaced.
        var presentPath = requestedPresentPath ?? (gpuPresentation && developmentDonor is null ? DefaultWindowPresentPath : WindowPresentPath.SeparateDevice);
        ValidateFrameRecorderArguments(frameRecorder, settings, gpuPresentation, developmentDonor); _frameRecorder = frameRecorder;
        if (presentPath != WindowPresentPath.SeparateDevice && (presentPath is not (WindowPresentPath.RendererDevice or WindowPresentPath.DxgiFlip) || !gpuPresentation || developmentDonor is not null))
            throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_UNSUPPORTED", $"WindowPresentPath {presentPath} needs a window renderer that creates its own device.");
        _windowPresentPath = presentPath;
        _gpuFrameTimingDirectory = string.IsNullOrWhiteSpace(gpuFrameTimingDirectory)
            ? GpuFrameTimingEnvironment() : Path.GetFullPath(gpuFrameTimingDirectory);
        _forwardShaderDirectory = string.IsNullOrEmpty(paths.Fragment) ? "" : Path.GetDirectoryName(Path.GetFullPath(paths.Fragment))!;
        _requestedPhysicalDeviceIndex=paths.PhysicalDeviceIndex;_profileInitialization=profileInitialization;long initializationStage=InitializationStart();
        _windowPresentationExtent = presentationExtent.HasValue;
        _resizeCandidate = resizeCandidate;
        _windowShaderPaths = gpuPresentation ? paths : null;
        _windowPipelineCacheDirectory = pipelineCacheDirectory;
        _gpuPresentation=gpuPresentation;_overlayShaderPaths=paths.OverlayShaders;_defaultFxaaShaderPath=paths.DefaultFxaaCompute;
        if(_defaultFxaaShaderPath is not null && (settings is not null || string.IsNullOrWhiteSpace(_defaultFxaaShaderPath)))
            throw new RenderContractException("FORWARD_FXAA_ARGUMENTS", "DefaultFxaaCompute is a nonempty fixed shader path for CreateDefault only.");
        if((settings is null)!=(pipelinePaths is null))throw PipelineArguments(settings,pipelinePaths);
        var display = pipelinePaths?.ColorPipeline?.Passes.SingleOrDefault(p => p.Shader?.Program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb);
        bool scaledDisplay = settings is not null && (settings.RenderWidth != settings.OutputWidth || settings.RenderHeight != settings.OutputHeight);
        if (display is not null && (model is not null || scaledDisplay && pipelinePaths!.UpscaleBeforeDisplay != true))
            throw new RenderContractException("COLOR_OUTPUT_DISPLAY_EXTENT_UNSUPPORTED", "Use UpscaleBeforeDisplay for an explicit bilinear reconstruction before the custom DisplaySrgb pass.");
        if (pipelinePaths?.UpscaleBeforeDisplay == true && (display is null || model is not null || pipelinePaths.ColorPipeline!.Deferred is not null ||
            pipelinePaths.PresentationUpscale is not (null or RenderSpatialUpscale.Bilinear) ||
            display.Input != "extracted" && pipelinePaths.ColorPipeline.Passes.FirstOrDefault(p => p.Output == display.Input)?.OutputSpace != ShaderSemantic.LinearColor ||
            display.AuxiliaryInput is not null || RenderViewInputs.RequiresImplicitDepth(display.Shader!.Program)
                && !display.Shader.MapsDisplayDepth ||
            display.Shader.Program.Parameters.Any(p => p.Kind == "input" && p.Name == "depth")))
            throw new RenderContractException("COLOR_OUTPUT_DISPLAY_EXTENT_UNSUPPORTED", "Scaled DisplaySrgb requires Forward, a linear HDR primary input, and normalized screen samplers for depth.");
        if(paths.MaterialPrograms is not null&&paths.MaterialPackage is null)throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_REQUIRED");
        if(paths.MaterialPackage is not null&&MaterialShaderAuthoring.IsBound(paths.MaterialPackage.Fragment))throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_BOUND");
        if(paths.MaterialPackage is {Vertex.HasGlslVertex:true} glslDefault&&MaterialShaderAuthoring.IsBound(glslDefault.Fragment,glslDefault.Vertex))
            throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_BOUND",
                "Bind vertex uniforms through a named material. "+ShaderGlslVaryings.ForwardSupport);
        _materialProgramLibrary=paths.MaterialPrograms;
        _defaultMaterialPackage=paths.MaterialPackage;
        bool threeColorVertex = paths.MaterialPrograms?.Programs.Values.Any(UsesThreeColorFrame) == true ||
            paths.MaterialPackage is { } defaultPackage && UsesThreeColorFrame(defaultPackage);
        bool threeRaster = paths.MaterialPrograms?.Programs.Values.Any(UsesThreeRasterFrame) == true ||
            paths.MaterialPackage is { } rasterPackage && UsesThreeRasterFrame(rasterPackage);
        _uniformBytes = new byte[threeRaster ? ForwardLayout.ThreeRasterFrameBytes :
            threeColorVertex ? ForwardLayout.ThreeColorFrameBytes : ForwardLayout.ViewFrameBytes];
        _uploadedFrameUniform = new byte[_uniformBytes.Length];
        if (_defaultMaterialPackage is { } defaultLit && MaterialShaderAuthoring.IsGlslLit(defaultLit.Fragment))
            throw new RenderContractException("MATERIAL_GLSL_LIT_NAMED_PROGRAM_REQUIRED", "Register the lit surface as a named material in the Forward plan.");
        InitializeOpaqueSceneReads();
        if(pipelinePaths?.ColorPipeline?.Deferred is not null&&
           (_defaultMaterialPackage?.Fragment.HasGlslTranslucentMaterial==true||_materialProgramLibrary?.Programs.Values.Any(p=>p.Fragment.HasGlslTranslucentMaterial)==true))
            throw new RenderContractException("MATERIAL_GLSL_TRANSLUCENT_DEFERRED_UNSUPPORTED",MaterialShaderAuthoring.GlslTranslucentSupport);
        if(pipelinePaths?.ColorPipeline?.Deferred is not null&&_materialProgramLibrary?.Programs.Values.Any(p=>MaterialSceneSampling.UsesScene(p.Fragment))==true)
            throw new RenderContractException("PREMULTIPLIED_LAYER_TEMPORAL_OR_OPAQUE_SAMPLE_UNSUPPORTED",MaterialSceneSampling.ForwardSupport);
        if(pipelinePaths?.ColorPipeline?.Deferred is not null&&
           (_defaultMaterialPackage?.Vertex.HasGlslVertex==true||_materialProgramLibrary?.Programs.Values.Any(p=>p.Vertex.HasGlslVertex)==true))
            throw new RenderContractException("GBUFFER_VERTEX_UNSUPPORTED",ShaderGlslVaryings.ForwardSupport);
        if(paths.MaterialPackage is {} defaultMaterial&&MaterialShaderAuthoring.IsPremultiplied(defaultMaterial.Fragment))throw new RenderContractException("MATERIAL_PREMULTIPLIED_NAMED_PROGRAM_REQUIRED");
        if(_materialProgramLibrary?.Programs.Values.Any(p=>MaterialShaderAuthoring.IsPremultiplied(p.Fragment))==true&&(settings is null||pipelinePaths?.ColorPipeline?.Deferred is not null&&pipelinePaths.ColorPipeline.UsesPremultipliedLayer!=true))throw new RenderContractException("MATERIAL_PREMULTIPLIED_HDR_FORWARD_REQUIRED");
        if(_materialProgramLibrary?.Programs.Values.Any(p=>p.Fragment.SurfaceOutputs is not null)==true&&settings is null)throw new RenderContractException("MATERIAL_SURFACE_HDR_REQUIRED");
        if(paths.MaterialPackage?.Fragment.SurfaceOutputs is not null&&settings is null)throw new RenderContractException("MATERIAL_SURFACE_HDR_REQUIRED");
        if(pipelinePaths?.AuthoredPost is {} legacyPost&&legacyPost.Manifest.BindingAbi!=PostShaderPackage.Abi)throw new RenderContractException("POST_PIPELINE_ABI");
        if(pipelinePaths?.ColorPipeline is not null&&pipelinePaths.AuthoredPost is not null)throw new RenderContractException("COLOR_PLAN_POST_CONFLICT");
        if(pipelinePaths?.ColorPipeline?.Composition is not null&&model is not null)throw new RenderContractException("TARGET_NEURAL_COMPOSITION_UNSUPPORTED");
        if(gpuPresentation)
        {
            if(model is not null)throw new RenderContractException("GPU_PRESENT_NEURAL_UNSUPPORTED");
            if(settings is not null)(settings with{RenderWidth=256,RenderHeight=256,OutputWidth=256,OutputHeight=256}).Validate();
            _renderWidth=(uint)(presentationExtent?.Width??1920);_renderHeight=(uint)(presentationExtent?.Height??1080);
            if (presentationExtent is { } extent)
            {
                if (!(resizeCandidate || RecorderOwnsWholeFrame ? IsWindowResizeExtent(extent.Width, extent.Height) : IsWindowPresentationExtent(extent.Width, extent.Height)))
                    throw new RenderContractException("GPU_PRESENT_WINDOW_EXTENT",
                        $"requested {extent.Width}x{extent.Height}; minimum {(resizeCandidate || RecorderOwnsWholeFrame ? "16x16" : "960x540")}.");
                if (settings is not null && (settings.RenderWidth != extent.Width || settings.RenderHeight != extent.Height))
                {
                    if (pipelinePaths?.PresentationUpscale is null ||
                        settings.RenderWidth < extent.Width / 2 || settings.RenderWidth > extent.Width ||
                        settings.RenderHeight < extent.Height / 2 || settings.RenderHeight > extent.Height ||
                        Math.Abs((long)settings.RenderWidth * extent.Height - (long)settings.RenderHeight * extent.Width) > Math.Max(extent.Width, extent.Height))
                        throw new RenderContractException("GPU_PRESENT_WINDOW_SCALE",
                            "Use matching render and output extents, or a 0.5..1 proportional render scale with an explicit spatial upscaler.");
                }
                if (pipelinePaths?.PresentationUpscale is { } windowUpscale)
                    ValidateSpatialUpscale(pipelinePaths, windowUpscale);
            }
            else if(pipelinePaths?.PresentationUpscale is {} upscale)
            {
                ValidateSpatialUpscale(pipelinePaths, upscale);
                if(settings is null)throw new RenderContractException("GPU_PRESENT_UPSCALE_SETTINGS_REQUIRED");
                if(settings.OutputWidth!=1920||settings.OutputHeight!=1080)throw new RenderContractException("GPU_PRESENT_OUTPUT_EXTENT", "output must be 1920x1080");
                if(settings.RenderWidth<960||settings.RenderHeight<540||settings.RenderWidth>1920||settings.RenderHeight>1080)
                    throw new RenderContractException("GPU_PRESENT_RENDER_EXTENT", "render axes must be 960..1920 by 540..1080");
                if(Math.Abs((long)settings.RenderWidth*1080-(long)settings.RenderHeight*1920)>1920)
                    throw new RenderContractException("GPU_PRESENT_RENDER_ASPECT", "render must match 16:9 within one pixel");
            }
            else if(settings is not null&&(settings.RenderWidth!=1920||settings.RenderHeight!=1080||settings.OutputWidth!=1920||settings.OutputHeight!=1080))
                throw new RenderContractException("GPU_PRESENT_EXTENT",
                    $"The fixed GPU presentation route requires 1920x1080. Requested render={settings.RenderWidth}x{settings.RenderHeight}, output={settings.OutputWidth}x{settings.OutputHeight}. " +
                    "For window-sized output or capture, call ForwardRenderer.CreateWindowPipeline(paths, settings, pipelinePaths) instead of CreatePipeline(..., gpuPresentation: true). " +
                    "Use matching dimensions of at least 960x540. For lower internal resolution with an authored DisplaySrgb post, use GameShell.AuthorRenderScale.");
        }
        else { if(pipelinePaths?.PresentationUpscale is not null)throw new RenderContractException("GPU_PRESENT_UPSCALE_ONLY");settings?.Validate(); }
        var plan = pipelinePaths?.ColorPipeline;
        var hdrColor = settings?.HdrColor ?? RenderHdrColorFormat.Rgba32Float;
        if (plan?.Composition?.Profile.HdrColor is { } declaredColor && declaredColor != RenderHdrColorFormat.Rgba32Float)
        {
            if (settings is null)
                throw new RenderContractException("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", $"{declaredColor} requires an HDR pipeline.");
            hdrColor = declaredColor;
        }
        if (hdrColor != RenderHdrColorFormat.Rgba32Float &&
            (!OperatingSystem.IsWindows() && !AppleHost.IsCurrent || plan?.Deferred is not null ||
             plan?.Composition is { Profile.Target: not "windows" }))
            throw new RenderContractException("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", $"{hdrColor} main HDR requires Vulkan Forward on Windows, macOS or iOS.");
        Msaa=SelectMsaa(settings,plan);
        bool threeDirect = ConfigureThreeDirectOutput(plan, settings, pipelinePaths, model is not null);
        if (threeDirect)
        {
            hdrColor = RenderHdrColorFormat.Rgba8Unorm;
            if (plan!.Passes[^1].Kind == "fxaa")
                _defaultFxaaShaderPath = Path.Combine(Path.GetDirectoryName(pipelinePaths!.EffectsCompute)!, "forward-fxaa.comp.spv");
        }
        plan?.ValidateGlslScreenTarget(OperatingSystem.IsWindows() ? "windows" : "other", Msaa, plan.Deferred is not null);
        _ownedMsaaShaders=paths.OwnedMsaaShaders;
        _pipelineSettings=settings is not null && (settings.Msaa!=Msaa || settings.HdrColor!=hdrColor) ? settings with { Msaa=Msaa, HdrColor=hdrColor } : settings;
        _pipelinePaths=pipelinePaths;_hardwareSrgbTextures=paths.HardwareSrgbTextures;
        _rasterOutputs = plan?.Images.Where(image => image.RasterClear.HasValue).ToArray() ?? [];
        ValidateRasterPrograms();
        if(Msaa!=RenderMsaaSamples.Disabled && UsesTransparentTemporal)
            throw new RenderContractException("FORWARD_MSAA_TRANSPARENT_TEMPORAL", "The transparent temporal guide attachments require single-sampled Forward.");
        if(Msaa!=RenderMsaaSamples.Disabled && UsesStencil)
            throw new RenderContractException("FORWARD_MSAA_STENCIL", "Disable stencil or use single-sampled Forward. MSAA resolves depth, but has no stencil attachment.");
        ValidateMultisampleSceneReads();
        if(model is not null&&(settings is null||pipelinePaths?.NeuralCompute is null||settings.RenderWidth>256||settings.RenderHeight>256||settings.OutputWidth!=settings.RenderWidth*2||settings.OutputHeight!=settings.RenderHeight*2))throw new RenderContractException("NEURAL_PIPELINE_SHAPE");_neuralModel=model;
        if(settings is not null){_renderWidth=(uint)settings.RenderWidth;_renderHeight=(uint)settings.RenderHeight;}
        if(pipelinePaths?.ColorPipeline is {} general)
        {
            if((general.UsesGenericShadows||general.UsesForwardShadows)&&general.Composition is null)throw new RenderContractException("COLOR_SHADOW_COMPOSITION_REQUIRED");
            var shadowOwners=GenericShadowDefinitions().Concat(_materialProgramLibrary?.DeclaredShadows.Values??Enumerable.Empty<RenderDirectionalShadow>()).GroupBy(s=>s.Id,StringComparer.Ordinal).ToArray();
            if(shadowOwners.Length>1)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
            if(shadowOwners.Any(g=>g.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1))throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
            long bytes=0;foreach(var buffer in general.Buffers){buffer.Extent.Validate();if(!Enum.IsDefined(buffer.Format))throw new RenderContractException("RENDER_BUFFER_FORMAT");bytes=checked(bytes+buffer.Bytes((int)_renderWidth,(int)_renderHeight));}
            if(general.PremultipliedLayer is {} late)bytes=checked(bytes+late.LogicalBytes((int)_renderWidth,(int)_renderHeight));if(general.SortedAlphaLayer is {} alphaLayer)bytes=checked(bytes+alphaLayer.LogicalBytes((int)_renderWidth,(int)_renderHeight));
            foreach(var image in general.Images){var extent=image.Extent.Resolve((int)_renderWidth,(int)_renderHeight);bytes=checked(bytes+(long)extent.Width*extent.Height*(image.RasterClear.HasValue?image.RasterBytesPerPixel:(int)image.Format*8));}
            long storageBudget = EffectiveStorageBudget(general);
            if(bytes>storageBudget)throw new RenderContractException("RENDER_BUFFER_MEMORY_BUDGET",
                presentationExtent is null ? null : $"required {bytes} bytes; available {storageBudget} bytes.");
        }
        _usesSurfaceData=UsesTransparentTemporal||pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresSurface(p.Shader.Program))==true;
        // Both SSAO modes share the persisted entry point. Only the depth-derived pass omits surface guides.
        _usesDepthDerivedForwardAo = plan?.Passes.Any(pass => pass.ReadsDepth && !pass.ReadsSurface &&
            pass.Shader?.Program.EntryPoint == ForwardAmbientOcclusion.VisibilityEntryPoint) == true;
        if (_usesDepthDerivedForwardAo && Msaa != RenderMsaaSamples.Disabled)
            throw new RenderContractException("FORWARD_AO_MSAA_UNSUPPORTED", "Disable MSAA or omit AmbientOcclusion.");
        if (_usesDepthDerivedForwardAo && IsDeferred)
            throw new RenderContractException("FORWARD_AO_DEFERRED_UNSUPPORTED", "Select Forward or omit AmbientOcclusion.");
        _usesMotion=pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.ReadsMotion)==true;
        if (_materialProgramLibrary?.Programs.Values.Any(p => MaterialShaderAuthoring.IsGlslLit(p.Fragment)) == true &&
            (settings is null || IsDeferred || UsesForwardSurfaceData))
            throw new RenderContractException("MATERIAL_GLSL_LIT_FORWARD_REQUIRED", "Use HDR Forward without additional surface attachments.");
        if(!IsDeferred&&pipelinePaths?.ColorPipeline?.UsesBufferGuides==true)throw new RenderContractException("SURFACE_BUFFER_REQUIRES_DEFERRED");
        _legacyDeferredAllocations=IsDeferred&&Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_ALLOCATIONS")=="1";
        if(UsesForwardSurfaceData&&(paths.MaterialPackage?.HasScreenData!=true||_materialProgramLibrary?.Programs.Values.Any(p=>!p.HasScreenData)==true))throw new RenderContractException("MATERIAL_SCREEN_DATA_REQUIRED");
        _vertex=paths.MaterialPackage?.Asset("vertex")??SpirvAsset.Read(paths.Vertex,0);_fragment=paths.MaterialPackage?.Asset(UsesForwardSurfaceData?"surface":settings is null?"fragment":"hdr")??SpirvAsset.Read(paths.Fragment,4);_shadow=paths.MaterialPackage?.Asset("shadow")??SpirvAsset.Read(paths.ShadowVertex,0);_uiVertex=paths.OwnedUiVertex??SpirvAsset.Read(paths.UiVertex,0);_uiFragment=paths.OwnedUiFragment??SpirvAsset.Read(paths.UiFragment,4);
        if(paths.InitialForwardFragmentPayload is{} initialFragment){if(settings is not null)throw new RenderContractException("GPU_PRESENT_FRAGMENT_PIPELINE_CONFLICT");var decoded=ForwardReloadPayload.DecodeFragment(initialFragment.ToArray(),paths.InitialForwardFragmentSourceSha256??"");_fragment=SpirvAsset.Decode(Convert.FromBase64String(decoded.SpirvBase64),4,"initial-known-forward-fragment");}
        ShaderLayoutJson=paths.MaterialPackage?.Reflection??File.ReadAllText(paths.ReflectionJson);if(System.Text.Encoding.UTF8.GetByteCount(ShaderLayoutJson)>(paths.MaterialPackage is {} reflectionMaterial?ShaderProductLimits.For(reflectionMaterial.Fragment,reflectionMaterial.Vertex):1048576))throw new RenderContractException("REFLECTION_SIZE");ForwardLayout.ValidateReflection(ShaderLayoutJson);ValidateMaterialProgramLibrary();
        InitializationStage("validation-shader-assets",ref initializationStage);
        if (developmentDonor is not null)
        {
            _borrowsDevelopmentContext = true;
            _context = developmentDonor._context;
            _vk = developmentDonor._vk;
        }
        else
        {
            _context=new();try{_vk=new(_context);}catch{_context.Dispose();throw;}
        }
        InitializationStage("vulkan-loader",ref initializationStage);
        try
        {
            if (developmentDonor is not null) BorrowDevelopmentDevice(developmentDonor);
            else CreateDevice();
            if (presentationExtent is { } requested)
            {
                ValidatePresentationDeviceExtent(requested.Width, requested.Height, "output");
                ValidatePresentationDeviceExtent((int)_renderWidth, (int)_renderHeight, "render");
                if (settings is not null)
                {
                    ulong bytes = (ulong)requested.Width * (uint)requested.Height * 16;
                    if (bytes > _deviceLimits.MaxStorageBufferRange)
                        throw new RenderContractException("GPU_PRESENT_STORAGE_RANGE", $"required {bytes} bytes; device range {_deviceLimits.MaxStorageBufferRange} bytes.");
                }
            }
            ValidateMsaaDevice();ValidateInitialDeviceBudget(pipelinePaths?.ColorPipeline);pipelinePaths?.ColorPipeline?.Composition?.ValidateDevice(Capabilities,pipelinePaths.ColorPipeline);
            if(pipelinePaths?.ColorPipeline?.UsesNumericHistoryInputs==true&&!Capabilities.Supports(ColorPipelinePlan.NumericHistoryInputCapability))
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_DEVICE_UNSUPPORTED");
            if(pipelinePaths?.ColorPipeline?.UsesViewHistory==true&&!Capabilities.Supports(ColorPipelinePlan.ScopedHistoryCapability))throw new RenderContractException("SCOPED_HISTORY_DEVICE_UNSUPPORTED");
            if(pipelinePaths?.ColorPipeline?.UsesTransparentLayerHistoryAppearance==true&&(IsDeferred||!Capabilities.Supports(ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability)))throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_APPEARANCE_UNSUPPORTED");
            if(pipelinePaths?.ColorPipeline?.UsesTransparentTemporalInputs==true&&!UsesTransparentTemporal)throw new RenderContractException("TRANSPARENT_TEMPORAL_MATERIAL_REQUIRED");
            if(pipelinePaths?.ColorPipeline is {} bufferPlan)
                foreach(var buffer in bufferPlan.Buffers)if((ulong)buffer.Bytes((int)_renderWidth,(int)_renderHeight)>Capabilities.MaxStorageBufferRange)throw new RenderContractException("RENDER_BUFFER_DEVICE_RANGE");
            InitializationStage("device-capabilities",ref initializationStage);
            CreateDriverPipelineCache(pipelineCacheDirectory,paths.PipelineCacheBudget,(paths.MaterialPackage is {} cacheMaterial?string.Join(":",cacheMaterial.Fragment.Capacity,cacheMaterial.Fragment.InputBudgetBytes,cacheMaterial.Vertex.Capacity,cacheMaterial.Vertex.InputBudgetBytes):"Compatibility")+(paths.PipelineCacheIdentity is {} identity?":"+identity:""));
            InitializationStage("driver-cache-load",ref initializationStage);
            CreateCommands();CreateLayouts();
            InitializationStage("commands-layouts",ref initializationStage);
            // Deferred uses its authored G-buffer. Keep only ABI-compatible placeholders for the
            // unused Forward attachments; source images and authored lighting shadows stay full size.
            uint forwardWidth=CompactDeferredAllocations?1u:_renderWidth,forwardHeight=CompactDeferredAllocations?1u:_renderHeight;
            _color = CreateResolvedPyramid(forwardWidth, forwardHeight) ?? Image(forwardWidth, forwardHeight,
                settings is null ? Format.R8G8B8A8Unorm : HdrAttachmentFormat,
                _frameRecorder is null ? HdrAttachmentUsage : HdrAttachmentUsage | ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit,
                ImageAspectFlags.ColorBit, mutableSrgb: (settings is null || threeDirect) && _overlayShaderPaths is not null);
            _ids=Image(forwardWidth,forwardHeight,Format.R32Uint,ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.TransferSrcBit|(_usesMotion?ImageUsageFlags.SampledBit:0),ImageAspectFlags.ColorBit);
            if(UsesSurfaceImage&&!UsesDirectDeferredGuide)_surfaceData=Image(_renderWidth,_renderHeight,Format.R32G32B32A32Sfloat,ImageUsageFlags.TransferSrcBit|ImageUsageFlags.SampledBit|(IsDeferred?ImageUsageFlags.TransferDstBit:ImageUsageFlags.ColorAttachmentBit),ImageAspectFlags.ColorBit);
            _depth=Image(forwardWidth,forwardHeight,_mainDepthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.TransferSrcBit|(pipelinePaths?.ColorPipeline is not null?ImageUsageFlags.SampledBit:0),ImageAspectFlags.DepthBit);
            _uniform=Buffer(ColorFrameBytes,BufferUsageFlags.UniformBufferBit);
#if SHADER_DEVELOPMENT_WORKER
            _instances = BorrowMainDevelopmentInstances()!;
#endif
            _instances ??= Buffer((ulong)_instanceBytes.Length,BufferUsageFlags.VertexBufferBit);
            _ui=Buffer(CompactDeferredAllocations&&!_legacyDeferredDiagnosticStaging?16u:512*6*24,BufferUsageFlags.VertexBufferBit);
            if (!_gpuPresentation) EnsureForwardReadbackCapacity();
            InitializationStage("base-images-buffers",ref initializationStage);
            CreateRasterOutputs();CreateTransparentTemporal();CreatePasses();CreateOpaqueDepthPhase();CreateShadow(512);CreateShadow(128);
            // Deferred rasterizes through its authored G-buffer pipelines. Keep the loaded
            // products and compatible base layouts, but do not compile unused Forward/UI
            // pipelines on every private candidate Device. Generic/material shadows still
            // use the base Shadow pipeline, independently of the Color source.
            if(IsDeferred)SkippedDeferredForwardPipeline("deferred-skip-forward-color-pipeline",_vertex,_fragment);
            else _forwardPipeline=Pipeline(_vertex,_fragment,_forwardPass,_pipelineLayout,false,false,
                facingFragment: StandardFacingShader(),
                facingAsset: paths.MaterialPackage?.FacingAsset(UsesForwardSurfaceData ? "surface" : settings is null ? "fragment" : "hdr"));
            var shadowFragment = _defaultMaterialPackage is { } defaultMask && MaterialShaderAuthoring.IsGlslDiscard(defaultMask.Fragment)
                ? defaultMask.Asset("shadow-fragment") : null;
            _shadowPipeline=Pipeline(_shadow,shadowFragment,_shadowPass,_pipelineLayout,true,false);
            if(IsDeferred)SkippedDeferredForwardPipeline("deferred-skip-forward-ui-pipeline",_uiVertex,_uiFragment);
            else _uiPipeline=Pipeline(_uiVertex,_uiFragment,UsesTransparentTemporal||UsesMultisampledTransparentPass?_transparentPass:_forwardPass,_uiLayout,false,true);
            InitializationStage("base-passes-pipelines",ref initializationStage);
            CreateDirectionalShadows();CreateMaterialProgramPipelines();
            InitializationStage("material-pipelines-shadows",ref initializationStage);
            if(_timestampBits>0){var create=new QueryPoolCreateInfo{SType=StructureType.QueryPoolCreateInfo,QueryType=QueryType.Timestamp,QueryCount=_defaultFxaaShaderPath is null?8u:12u};Check(_vk.CreateQueryPool(_device,in create,null,out _queries),"CreateQueryPool");Created();}
            if(settings is not null)CreateRenderPipeline();if(_defaultFxaaShaderPath is not null)CreateDefaultFxaa();CreateUiOverlay();
            InitializationStage("render-pipeline",ref initializationStage);
            if(_frameRecorder is null)SaveDriverPipelineCache(); // With a recorder: at the end, with the recorder's own pipelines (Dispose).
            InitializationStage("driver-cache-save",ref initializationStage);_initializing=false;
            if(DistributionResourceAudit.Enabled){DistributionResourceAudit.RendererStarted();_distributionAuditRegistered=true;}
            _frameRecorder?.Attach(this);
        }
        catch(Exception error){Dispose();error.Data["RendererCandidateTeardown"]=Resources();throw;}
    }
    private uint DepthBytes=>_depthFormat==Format.D32Sfloat?4u:2u;
    // A zero-duration receipt is one omitted native creation, not measured work or a
    // driver-cache hit. Existing graphics-pipeline receipts count actual creations.
    private void SkippedDeferredForwardPipeline(string stage,SpirvAsset vertex,SpirvAsset fragment)
    {if(_profileInitialization&&_initializing)_initializationTimings.Add(new(stage,0,vertex.Sha256+":"+fragment.Sha256));}
#if SHADER_DEVELOPMENT_WORKER
    private void Created()=>Interlocked.Increment(ref _created);
    private void Destroyed()=>Interlocked.Increment(ref _destroyed);
#else
    private void Created()=>_created++;
    private void Destroyed()=>_destroyed++;
#endif
    private void Check(Result result,string name)
    {if(result==Result.Success)return;Poison(name+": "+result);throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);}
    private void Poison(string reason){_poisoned=true;_poisonReason=reason;}
    private static string VersionText(uint v)=>$"{(v>>22)&0x7f}.{(v>>12)&0x3ff}.{v&0xfff}";
    private void CheckOwner(){ObjectDisposedException.ThrowIf(_disposed,this);if(_poisoned)throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");}
    private void Own(){CheckOwner();
        // A split synchronous frame completes before any owner call can observe or change renderer state.
        if(_pendingSharedFrame is{Completed:false}&&!_splitSharedRecording)Wait();
        DrainLocalFramesForOwner();}
    /// <summary>Complete submitted GPU frames without reading any image. A failed fence throws before client temporal metadata is committed.</summary>
    public void CompletePendingFrames(){Own();Wait();}
    public ForwardNativeResources Resources()=>new(_created,_destroyed,_created-_destroyed,_allocation,_peakAllocation,_submitted,_completed,_poisoned,_poisonReason);
    public ForwardSubmission[] SubmissionLedger(){if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");return _submissions.ToArray();}
    public ForwardReadbackObservation? LastReadbackObservation()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        var observation = _lastReadbackObservation;
        return observation is null ? null : observation with { Copies = observation.Copies.ToArray() };
    }
    private uint MemoryType(uint permitted,MemoryPropertyFlags required)
        => FindMemoryType(permitted, required) ?? throw new NotSupportedException("GPU_MEMORY_TYPE");
    private uint? FindMemoryType(uint permitted, MemoryPropertyFlags required, MemoryPropertyFlags excluded = 0)
    {
        _vk.GetPhysicalDeviceMemoryProperties(_physical, out var memory);
        for (uint i = 0; i < memory.MemoryTypeCount; i++)
            if ((permitted & (1u << (int)i)) != 0 && (memory.MemoryTypes[(int)i].PropertyFlags & (required | excluded)) == required)
                return i;
        return null;
    }
    private enum BufferMemoryRole { CpuMapped,GpuStorage,PreferLocalMapped,DirectMeshUpload,StagedMeshTarget }
    private readonly bool _gpuProfileLocalInstanceRows = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_INSTANCE_ROWS") == "1";
    private NativeBuffer Buffer(ulong bytes,BufferUsageFlags usage,BufferMemoryRole role=BufferMemoryRole.CpuMapped,bool recoverable=false,
        RenderMemoryKind? memoryKind=null)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.TargetAllocation);
#endif
        if(_deviceLimits is not null&&((usage&BufferUsageFlags.StorageBufferBit)!=0&&bytes>_deviceLimits.MaxStorageBufferRange||(usage&BufferUsageFlags.UniformBufferBit)!=0&&bytes>_deviceLimits.MaxUniformBufferRange))throw new RenderContractException("DEVICE_BUFFER_RANGE");
        void CheckBuffer(Result result,string operation) { if(recoverable) CandidateCheck(result,operation); else Check(result,operation); }
        var kind = memoryKind ?? BufferMemoryKind(usage, role);
        var buffer=new NativeBuffer{Bytes=bytes};_buffers.Add(buffer);
        var create=new BufferCreateInfo{SType=StructureType.BufferCreateInfo,Size=bytes,Usage=usage|BufferUsageFlags.TransferDstBit,SharingMode=SharingMode.Exclusive};
        try
        {
            CheckBuffer(_vk.CreateBuffer(_device,in create,null,out buffer.Handle),"CreateBuffer");Created();_vk.GetBufferMemoryRequirements(_device,buffer.Handle,out var requirements);
            // Upload/readback require CPU mapping. GPU intermediates require device-local memory;
            // host visibility is not a portable requirement for GPU computation.
            const MemoryPropertyFlags mapped = MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit;
            bool localMesh = role is BufferMemoryRole.DirectMeshUpload or BufferMemoryRole.StagedMeshTarget;
            var required = role switch
            {
                BufferMemoryRole.GpuStorage or BufferMemoryRole.StagedMeshTarget => MemoryPropertyFlags.DeviceLocalBit,
                BufferMemoryRole.DirectMeshUpload => mapped | MemoryPropertyFlags.DeviceLocalBit,
                _ => mapped
            };
            if(role==BufferMemoryRole.GpuStorage&&_gpuProfileLegacyBuffers)required=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
            else if(role==BufferMemoryRole.GpuStorage&&_gpuPresentation&&_gpuProfileLocalBuffers)required|=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
            uint memoryType = localMesh
                ? (role == BufferMemoryRole.StagedMeshTarget
                    ? FindMemoryType(requirements.MemoryTypeBits, required, MemoryPropertyFlags.HostVisibleBit)
                    : null) ?? FindMemoryType(requirements.MemoryTypeBits, required)
                    ?? throw new RenderContractException("FORWARD_MESH_LOCAL_MEMORY_TYPE")
                : MemoryType(requirements.MemoryTypeBits, required);
            var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=memoryType};
            uint systemType = allocate.MemoryTypeIndex;
            Result result = Result.ErrorOutOfDeviceMemory;
            if (role == BufferMemoryRole.PreferLocalMapped &&
                FindMemoryType(requirements.MemoryTypeBits, required | MemoryPropertyFlags.DeviceLocalBit) is { } localType &&
                localType != systemType)
            {
                allocate.MemoryTypeIndex = localType;
                try { result = AllocateBudgetMemory(_device, in allocate, null, out buffer.Memory, kind: kind, payload: bytes); }
                catch (RenderContractException e) when (e.Code == "DEVICE_BUDGET_HEAP") { }
            }
            if (result == Result.ErrorOutOfDeviceMemory)
            {
                allocate.MemoryTypeIndex = systemType;
                result = AllocateBudgetMemory(_device, in allocate, null, out buffer.Memory, checkHeap: localMesh, kind: kind, payload: bytes);
            }
            CheckBuffer(result,"AllocateBufferMemory");Created();buffer.MemoryTypeIndex=allocate.MemoryTypeIndex;buffer.Allocation=requirements.Size;AddAllocation(requirements.Size);CheckBuffer(_vk.BindBufferMemory(_device,buffer.Handle,buffer.Memory,0),"BindBuffer");return buffer;
        }
        catch
        {
            if (!_poisoned) Free(buffer);
            throw;
        }
    }
    private RenderMemoryKind BufferMemoryKind(BufferUsageFlags usage, BufferMemoryRole role)
    {
        if (_recordingGpuFrame is not null) return RenderMemoryKind.FrameCopies;
        if ((usage & BufferUsageFlags.UniformBufferBit) != 0) return RenderMemoryKind.Uniforms;
        if ((usage & (BufferUsageFlags.VertexBufferBit | BufferUsageFlags.IndexBufferBit)) != 0)
            return RenderMemoryKind.GeometryAndInstances;
        return role == BufferMemoryRole.GpuStorage ? RenderMemoryKind.EngineTargets : RenderMemoryKind.Staging;
    }

    private NativeImage Image(uint width,uint height,Format format,ImageUsageFlags usage,ImageAspectFlags aspect,uint mipLevels=1,bool cube=false,bool mutableSrgb=false,uint arrayLayers=1,bool arrayView=false,SampleCountFlags samples=SampleCountFlags.Count1Bit,bool recoverable=false,
        RenderMemoryKind? memoryKind=null)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.TargetAllocation);
#endif
        if(_deviceLimits is not null&&(width>(cube?_deviceLimits.MaxImageDimensionCube:_deviceLimits.MaxImageDimension2D)||height>(cube?_deviceLimits.MaxImageDimensionCube:_deviceLimits.MaxImageDimension2D)))throw new RenderContractException("DEVICE_IMAGE_DIMENSION",$"必要寸法={width}x{height}、device上限={(cube?_deviceLimits.MaxImageDimensionCube:_deviceLimits.MaxImageDimension2D)}、cube={cube}");
        void CheckImage(Result result, string operation) { if (recoverable) CandidateCheck(result, operation); else Check(result, operation); }
        var image=new NativeImage{Width=width,Height=height,Format=format,Aspect=aspect,MipLevels=mipLevels,Layers=cube?6u:arrayLayers,BarrierAspect=HasStencil(format)?ImageAspectFlags.DepthBit|ImageAspectFlags.StencilBit:aspect};_images.Add(image);
        var create=new ImageCreateInfo{SType=StructureType.ImageCreateInfo,Flags=(cube?ImageCreateFlags.CreateCubeCompatibleBit:0)|(mutableSrgb?ImageCreateFlags.CreateMutableFormatBit:0),ImageType=ImageType.Type2D,Format=format,Extent=new(width,height,1),MipLevels=mipLevels,ArrayLayers=image.Layers,Samples=samples,Tiling=ImageTiling.Optimal,Usage=usage,SharingMode=SharingMode.Exclusive,InitialLayout=ImageLayout.Undefined};
        try
        {
            CheckImage(_vk.CreateImage(_device,in create,null,out image.Handle),"CreateImage");Created();_vk.GetImageMemoryRequirements(_device,image.Handle,out var requirements);
            var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.DeviceLocalBit)};
            var kind = memoryKind ?? (usage == (ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit)
                ? RenderMemoryKind.AuthorTextures : RenderMemoryKind.EngineTargets);
            CheckImage(AllocateBudgetMemory(_device,in allocate,null,out image.Memory, kind: kind,
                payload: ImagePayloadBytes(width, height, format, mipLevels, image.Layers, samples)),"AllocateImageMemory");Created();image.Allocation=requirements.Size;AddAllocation(requirements.Size);CheckImage(_vk.BindImageMemory(_device,image.Handle,image.Memory,0),"BindImage");
            var view=new ImageViewCreateInfo{SType=StructureType.ImageViewCreateInfo,Image=image.Handle,ViewType=cube?ImageViewType.TypeCube:arrayView||arrayLayers>1?ImageViewType.Type2DArray:ImageViewType.Type2D,Format=format,SubresourceRange=new(aspect,0,mipLevels,0,image.Layers)};CheckImage(_vk.CreateImageView(_device,in view,null,out image.View),"CreateView");Created();image.AttachmentView=image.View;
            if(HasStencil(format)){view.SubresourceRange.AspectMask=image.BarrierAspect;CheckImage(_vk.CreateImageView(_device,in view,null,out image.AttachmentView),"CreateAttachmentView");Created();}
            return image;
        }
        catch
        {
            if (!_poisoned) Free(image);
            throw;
        }
    }
    private void AddAllocation(ulong bytes){_allocation=checked(_allocation+(long)bytes);_peakAllocation=Math.Max(_allocation,_peakAllocation);}
    private void Free(NativeBuffer buffer)
    {
#if SHADER_DEVELOPMENT_WORKER
        _developmentScratchBarriers.Remove(buffer);
#endif
        if (_developmentBorrowedBuffers.Remove(buffer) || _developmentTransferredBuffers.Contains(buffer)) return;
        if(buffer.Handle.Handle!=0){_vk.DestroyBuffer(_device,buffer.Handle,null);Destroyed();buffer.Handle=default;}if(buffer.Memory.Handle!=0){FreeBudgetMemory(_device,buffer.Memory,null);Destroyed();_allocation-=(long)buffer.Allocation;buffer.Memory=default;}_buffers.Remove(buffer);}
    private void Free(NativeImage image)
    {
#if SHADER_DEVELOPMENT_WORKER
        _developmentSampledImages.Remove(image);
#endif
        if (_developmentBorrowedImages.Remove(image) || _developmentTransferredImages.Contains(image)) return;
        if(image.AttachmentView.Handle!=0&&image.AttachmentView.Handle!=image.View.Handle){_vk.DestroyImageView(_device,image.AttachmentView,null);Destroyed();}image.AttachmentView=default;if(image.View.Handle!=0){_vk.DestroyImageView(_device,image.View,null);Destroyed();image.View=default;}if(image.Handle.Handle!=0){_vk.DestroyImage(_device,image.Handle,null);Destroyed();image.Handle=default;}if(image.Memory.Handle!=0){FreeBudgetMemory(_device,image.Memory,null);Destroyed();_allocation-=(long)image.Allocation;image.Memory=default;}_images.Remove(image);}
    private void Write(NativeBuffer buffer,ReadOnlySpan<byte> bytes,ulong offset=0)
    {
        if(offset>buffer.Bytes||(ulong)bytes.Length>buffer.Bytes-offset)throw new RenderContractException("GPU_BUFFER_BOUNDS");
        if(_recordingGpuFrame is{} frame)
        {
            if((offset&3)!=0||(bytes.Length&3)!=0)throw new RenderContractException("GPU_FRAMES_UPLOAD_ALIGNMENT");
            frame.Uploads.Append(buffer,offset,buffer.Bytes,bytes);return;
        }
        _directWriteCalls++;_directWriteBytes+=bytes.Length;
        WriteImmediate(buffer,bytes,offset);
    }
    private void WriteImmediate(NativeBuffer buffer,ReadOnlySpan<byte> bytes,ulong offset=0,bool recoverable=false)
    {
        void* mapped=null;
        var result=_vk.MapMemory(_device,buffer.Memory,0,buffer.Bytes,0,ref mapped);
        if(recoverable)CandidateCheck(result,"MapWrite");else Check(result,"MapWrite");
        try{bytes.CopyTo(new Span<byte>((byte*)mapped+offset,bytes.Length));}finally{_vk.UnmapMemory(_device,buffer.Memory);}
    }
    private void CreateCommands()
    {
        var create=new CommandPoolCreateInfo{SType=StructureType.CommandPoolCreateInfo,QueueFamilyIndex=DeviceInfo.QueueFamily,Flags=CommandPoolCreateFlags.ResetCommandBufferBit};Check(_vk.CreateCommandPool(_device,in create,null,out _commandPool),"CreateCommandPool");Created();
        var allocate=new CommandBufferAllocateInfo{SType=StructureType.CommandBufferAllocateInfo,CommandPool=_commandPool,Level=CommandBufferLevel.Primary,CommandBufferCount=1};Check(_vk.AllocateCommandBuffers(_device,in allocate,out _command),"AllocateCommandBuffer");
        var fence=new FenceCreateInfo{SType=StructureType.FenceCreateInfo};Check(_vk.CreateFence(_device,in fence,null,out _fence),"CreateFence");Created();
    }
    private void Begin(bool gpuInterval = false)
    {
        BeginFrameCommand(_command);
        if (gpuInterval) BeginGpuInterval(_command);
        BeginGpuFrameTiming(gpuInterval, _command);
        RecordGpuFrameUploads();
    }
    private void BeginFrameCommand(CommandBuffer command)
    {
        Check(_vk.ResetCommandBuffer(command, 0), "ResetCommandBuffer");
        var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        Check(_vk.BeginCommandBuffer(command, in begin), "BeginCommandBuffer");
    }
    private void Submit()
    {
        var interval = EndGpuIntervalSubmission();
        Check(_vk.EndCommandBuffer(_command), "EndCommandBuffer");
        Fence fence = _fence;
        Check(_vk.ResetFences(_device, 1, in fence), "ResetFence");
        CommandBuffer command = _command;
        var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
        long latencySubmit = LatencySubmitStart();
        Result result;
#if SHADER_DEVELOPMENT_WORKER
        using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.QueueSubmit))
#endif
            result = _vk.QueueSubmit(_queue, 1, in submit, _fence);
        LatencySubmitEnd(latencySubmit);
        if (result != Result.Success)
        {
            Poison("QueueSubmit: " + result);
            throw new GpuFailure("RESTART_REQUIRED: " + _poisonReason);
        }
        AcceptGpuIntervalSubmission(interval);
        _submitted++;
        CommitLocalShadowDraws();
        Wait();
    }
    private void Wait()
    {
        if (_recordingGpuFrame is not null) return;
        DrainGpuFrames();
        bool resumeProfile = _gpuProfileEnabled && !_gpuProfileActive && !_splitSharedRecording
            && _pendingSharedFrame is { Completed: false };
        if (resumeProfile)
        {
            // The caller may have built the next scene during the gap between Submit and Wait.
            _gpuProfileCursor = Stopwatch.GetTimestamp();
            _gpuProfileActive = true;
        }
        try
        {
            if (_submitted != _completed)
            {
                long profileStart=_gpuProfileActive?Stopwatch.GetTimestamp():0;Fence fence=_fence;long latencyFence=LatencyFenceStart();Result result;
#if SHADER_DEVELOPMENT_WORKER
                using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.FenceWait))
#endif
                    result=_vk.WaitForFences(_device,1,in fence,true,10_000_000_000);
                LatencyFenceEnd(latencyFence);_submissions.Add(_submitted,_fence.Handle,(int)result,result==Result.Success);if(_submissions.Count>512)_submissions.RemoveAt(0);if(result!=Result.Success){Poison("Fence: "+result);throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);}_completed=_submitted;
                if (_gpuProfileActive)
                {
                    long observed = Stopwatch.GetTimestamp();
                    _gpuProfileFenceWaits.Add(new(_gpuProfileSubmission,GpuProfileOutput.Milliseconds(profileStart, observed))
                        { EndQpc = _gpuProfileTimeline ? observed : 0 });
                }
            }
            CollectSynchronousGpuInterval();
            CollectSynchronousFrameTiming();
            CompletePendingSharedFrame();
            FlushDeferredUniformWrites();
        }
        finally { if (resumeProfile) _gpuProfileActive = false; }
    }
    public void Dispose()
    {
        if (_developmentTrialPending) throw new RenderContractException("SHADER_DEV_CANDIDATE_PENDING");
#if SHADER_DEVELOPMENT_WORKER
        DisposeBackgroundColorPipeline();
        DisposeBackgroundMaterialPipeline();
        DisposeBackgroundBoundMaterialPipeline();
#endif
        if(_disposed)return;if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");DisposeGpuProfileOutput();DisposeGpuFrameTiming();_gpuIntervalOutput?.Dispose();ReleaseCpuPreparationData();_ownedMeshCopies?.Clear();_ownedMaterialCopies?.Clear();_synchronousMeshCopies?.Clear();_disposed=true;
        if(_device.Handle!=0)
        {
            Result result=_vk.DeviceWaitIdle(_device);_developmentIdleResult=(int)result;if(result is not(Result.Success or Result.ErrorDeviceLost)){Poison("TEARDOWN_UNSAFE: "+result);throw new GpuFailure("RESTART_REQUIRED_RESOURCES_RETAINED_UNTIL_PROCESS_EXIT");}if(result==Result.Success){_completed=_submitted;_developmentTeardownFenceClaim=true;}else Poison("DeviceWaitIdle: "+result+"; terminal device teardown without completed-fence claim");
            _frameRecorder?.Detach(this);
            foreach(var material in _materials.Values.Concat(_materialCandidates))FreeMaterialDescriptors(material);
            DestroyGpuSkinning();
            DestroyGpuProfileDetails();
            DestroyShadowStatistics();
            DestroyColorStatistics();
            if (_textureUpdateQueries.Handle != 0) { _vk.DestroyQueryPool(_device, _textureUpdateQueries, null); Destroyed(); }
            DestroyRenderViews();
            DestroyOutputViewports();
            DestroyForwardCube();
            DestroyVolumeView();
            DestroyOffscreenViewPasses();
            DestroyCubeFilterPipelines();
            DestroyPremultipliedLayer();
            DestroyGBufferLighting();
            DestroyGrassPopulation();DestroyGBufferProducers();
            DestroyPbrPipelines();
            DestroySceneEnvironment();
            DestroyMaterialProgramPipelines();
            DestroyForwardAttributes();
            DestroyDirectionalShadows();
            DestroyGpuSharing();DestroyGpuFrameCommands();DestroySharedPreparationCommands();
            _appearancePool.Clear();
            _appearanceDetailsMemo = null;
            _completedAppearanceDetails = _scheduledAppearanceDetails = null;
            DestroyGpuInterval(_synchronousIntervalCommands);
            DestroySynchronousFrameTiming();
            DestroyUiOverlay();DestroyDefaultFxaa();DestroyRenderPipeline();
            DestroyOpaqueDepthPhase();
            DestroyMsaaGuideResolve();
            if(_framePool.Handle!=0){_vk.DestroyDescriptorPool(_device,_framePool,null);Destroyed();foreach(var target in _shadows.Values)if(target.Set.Handle!=0)Destroyed();}
            foreach(var target in _shadows.Values)if(target.Framebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,target.Framebuffer,null);Destroyed();}
            if(_forwardFramebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,_forwardFramebuffer,null);Destroyed();}
            foreach(var pipeline in new[]{_forwardPipeline,_shadowPipeline,_uiPipeline})FreePipeline(pipeline);
            foreach(var pipeline in _reloadPipelineQuarantine)FreePipeline(pipeline);
            DestroyForwardLocalShadows();
            DestroyForwardSceneLighting();
            foreach(var layout in new[]{_pipelineLayout,_uiLayout})if(layout.Handle!=0){_vk.DestroyPipelineLayout(_device,layout,null);Destroyed();}
            DestroyOverlayForwardPass();
            foreach(var pass in new[]{_forwardPass,_shadowPass})if(pass.Handle!=0){_vk.DestroyRenderPass(_device,pass,null);Destroyed();}
            foreach(var layout in new[]{_frameLayout,_materialLayout})if(layout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,layout,null);Destroyed();}
            if(_sampler.Handle!=0){_vk.DestroySampler(_device,_sampler,null);Destroyed();}
            if(_queries.Handle!=0){_vk.DestroyQueryPool(_device,_queries,null);Destroyed();}
            if(_fence.Handle!=0){_vk.DestroyFence(_device,_fence,null);Destroyed();}if(_commandPool.Handle!=0){_vk.DestroyCommandPool(_device,_commandPool,null);Destroyed();}
            foreach(var buffer in _buffers.ToArray())Free(buffer);
            foreach(var image in _images.ToArray())Free(image);
            // A frame recorder creates its pipelines while it draws, long after the constructor: they are kept here.
            if(_frameRecorder is not null&&result==Result.Success)SaveDriverPipelineCache();
            DestroyDriverPipelineCache();
            if (_developmentDevice is null)
            {
                _vk.DestroyDevice(_device,null);
                _developmentDeviceDestroyed=true;
            }
            Destroyed();
            _assetRegistry.ClearActive();
        }
        ReleaseDevelopmentDonor();
        if (_developmentDevice is { } lease)
        {
            _developmentDeviceDestroyed = lease.Release();
            Destroyed(); // renderer's instance reference
        }
        else if (!_borrowsDevelopmentContext)
        {
            if(_instance.Handle!=0){_vk.DestroyInstance(_instance,null);Destroyed();}
            _vk.Dispose();_context.Dispose();
        }
        RetireManagedFrameScratch();
#if SHADER_DEVELOPMENT_WORKER
        DisposeDevelopmentMaterialProof();
        if (!_poisoned) ValidateRetiredMemoryLedger();
#endif
        if(_distributionAuditRegistered){var audit=Resources();DistributionResourceAudit.RendererFinished(audit.Live,audit.AllocationBytes,audit.Poisoned);_distributionAuditRegistered=false;}
    }
    private void FreeMaterialDescriptors(MaterialTarget material)
    {FreePbrInputs(material);FreePipeline(material.AdditivePipeline);material.AdditivePipeline=default;FreePipeline(material.PremultipliedPipeline);material.PremultipliedPipeline=default;FreeMaterialProgramInputs(material);if(material.Pool.Handle!=0){_vk.DestroyDescriptorPool(_device,material.Pool,null);Destroyed();material.Pool=default;if(material.Set.Handle!=0){Destroyed();material.Set=default;}}if(material.Sampler.Handle!=0){_vk.DestroySampler(_device,material.Sampler,null);Destroyed();material.Sampler=default;}}
}
