using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>
/// Immutable device facts and implemented backend paths compatible with those facts.
/// Compatibility is separate from target certification, measured performance and resource creation success.
/// </summary>
public sealed class RenderDeviceCapabilities
{
    private readonly string[] implementations;
    private readonly string[] features;
    internal Func<IReadOnlyList<Engine.Three.THREE.WebGLRenderer.ViewColorAttachment>, Action?>? StageThreeViewColors { get; set; }
    public RenderDeviceLimits? Limits {get;private set;}
    public RenderDeviceMemory? Memory {get;private set;}
    public string Backend { get; }
    public string Target { get; }
    public string[] Features => features.ToArray();
    public string DeviceName { get; }
    public string ApiVersion { get; }
    public string Origin { get; }
    public bool IsHardware { get; }
    public bool GraphicsQueue { get; }
    public bool ComputeQueue { get; }
    public bool HdrColorAttachmentSampled { get; }
    public bool DepthAttachmentSampled { get; }
    /// <summary>RGBA32 float sampled color attachment and independent write masks for the optional third Forward output.</summary>
    public bool SurfaceDataSupported { get; }
    public bool MotionSamplingSupported {get;}
    /// <summary>RGBA32F Cube image upload, explicit LOD and linear filtering through the generic Compute executor. Missing declared facts remain false.</summary>
    public bool CubeSamplingSupported {get;}
    /// <summary>Maximum supported anisotropy for Windows Forward image samplers, from one through sixteen.</summary>
    public int MaxTextureAnisotropy { get; private set; } = 1;
    public bool ColorTransferOutput { get; }
    public uint MaxColorAttachments { get; }
    public uint MaxStorageBufferRange { get; }
    public uint MaxComputeWorkGroupInvocations { get; }
    public uint MaxPushConstantsSize { get; }
    public string DepthFormat { get; }
    /// <summary>Win32 opaque external image/semaphore and linear blit compatibility at 1920 x 1080.</summary>
    public bool ExternalGpuSharing { get; }
    /// <summary>Owned copies of compatible implementation IDs. Does not certify another OS, XR or console target.</summary>
    public string[] Implementations => implementations.ToArray();

    /// <summary>
    /// Creates owned declared facts for compilation and fixtures. Live renderer snapshots use actual selected-device queries.
    /// A declaration is not used by the renderer instead of probing its selected device.
    /// </summary>
    public RenderDeviceCapabilities(string deviceName, string apiVersion, bool graphicsQueue, bool computeQueue,
        bool hdrColorAttachmentSampled, bool depthAttachmentSampled, bool colorTransferOutput,
        uint maxColorAttachments, uint maxStorageBufferRange, uint maxComputeWorkGroupInvocations,
        uint maxPushConstantsSize, string depthFormat, bool externalGpuSharing,
        IEnumerable<string>? implementations = null, bool isHardware = true,
        string backend = "vulkan-forward-v1", string origin = "declared",
        string target = "windows", IEnumerable<string>? features = null, bool surfaceDataSupported = true,bool motionSamplingSupported=true,bool cubeSamplingSupported=false)
    {
        if (deviceName is not { Length: > 0 and <= 256 } || apiVersion is not { Length: > 0 and <= 32 }
            || depthFormat is null || depthFormat.Length > 48 || !Identifier(backend) || !Identifier(origin))
            throw new RenderContractException("RENDER_CAPABILITY_FACTS");
        _=RenderTargetCatalog.Get(target); Target=target;
        var declaredFeatures=features?.ToArray()??[];
        if(declaredFeatures.Length>32||declaredFeatures.Any(value=>!Identifier(value))||declaredFeatures.Distinct(StringComparer.Ordinal).Count()!=declaredFeatures.Length)throw new RenderContractException("RENDER_CAPABILITY_FEATURES");
        this.features=declaredFeatures.Order(StringComparer.Ordinal).ToArray();
        Backend = backend; DeviceName = deviceName; ApiVersion = apiVersion; Origin = origin; IsHardware = isHardware;
        GraphicsQueue = graphicsQueue; ComputeQueue = computeQueue;
        HdrColorAttachmentSampled = hdrColorAttachmentSampled; DepthAttachmentSampled = depthAttachmentSampled;
        SurfaceDataSupported=surfaceDataSupported;
        MotionSamplingSupported=motionSamplingSupported;
        CubeSamplingSupported=cubeSamplingSupported;
        ColorTransferOutput = colorTransferOutput; MaxColorAttachments = maxColorAttachments;
        MaxStorageBufferRange = maxStorageBufferRange; MaxComputeWorkGroupInvocations = maxComputeWorkGroupInvocations;
        MaxPushConstantsSize = maxPushConstantsSize; DepthFormat = depthFormat; ExternalGpuSharing = externalGpuSharing;
        var declared = implementations?.ToArray() ?? CompatibleImplementations();
        if (declared.Length > 64 || declared.Any(value => !Identifier(value))
            || declared.Distinct(StringComparer.Ordinal).Count() != declared.Length)
            throw new RenderContractException("RENDER_CAPABILITY_IMPLEMENTATIONS");
        this.implementations = declared.Order(StringComparer.Ordinal).ToArray();
    }

    internal RenderDeviceCapabilities WithDeviceFacts(RenderDeviceLimits? limits,RenderDeviceMemory? memory){Limits=limits;Memory=memory;return this;}
    internal RenderDeviceCapabilities WithTextureAnisotropy(float limit)
    {
        MaxTextureAnisotropy = Math.Clamp((int)limit, 1, TextureSampler.MaximumAnisotropy);
        return this;
    }
    public bool Supports(string implementation) => Array.BinarySearch(implementations, implementation, StringComparer.Ordinal) >= 0;

    /// <summary>Allow the Three scene adapter to stage color attachments on this live device before accepting a sampler switch.</summary>
    public void BindThreeViewColors(Engine.Three.THREE.WebGLRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        renderer.StageColorAttachments = StageThreeViewColors;
    }

    internal RenderDeviceCapabilities WithThreeViewOwner(Func<IReadOnlyList<Engine.Three.THREE.WebGLRenderer.ViewColorAttachment>, Action?> stage)
    {
        var copy = (RenderDeviceCapabilities)MemberwiseClone();
        copy.StageThreeViewColors = stage;
        return copy;
    }

    private string[] CompatibleImplementations()
    {
        if (Backend != "vulkan-forward-v1" || !IsHardware || !GraphicsQueue) return [];
        var compatible = new List<string>();
        bool forward = DepthAttachmentSampled && ColorTransferOutput && MaxColorAttachments >= 2 && MaxPushConstantsSize >= 80;
        if (forward) compatible.Add("forward-v1");
        // These are the existing HDR pipeline's device requirements, rather than guarantees of an arbitrary dispatch.
        bool color = forward && ComputeQueue && HdrColorAttachmentSampled
            && MaxStorageBufferRange >= 64u * 1024 * 1024 && MaxComputeWorkGroupInvocations >= 64;
        if (color)
        {
            if((Target=="windows"||AppleHost.IsCurrent)&&features.Contains("forward-additive-hdr-v1",StringComparer.Ordinal))compatible.Add("forward-additive-hdr-v1");
            if((Target=="windows"||AppleHost.IsCurrent)&&features.Contains("forward-premultiplied-hdr-v1",StringComparer.Ordinal)){compatible.Add("forward-premultiplied-hdr-v1");if(Target=="windows"&&MaxColorAttachments>=4){compatible.Add(RenderPremultipliedLayerDefinition.Capability);compatible.Add("sorted-alpha-layer-v1");}}
            if(Target=="windows"&&MaxColorAttachments>=7&&features.Contains(MaterialShaderAuthoring.TransparentTemporalCapability,StringComparer.Ordinal))compatible.Add(MaterialShaderAuthoring.TransparentTemporalCapability);
            if(Target=="windows")compatible.AddRange([MaterialShaderAuthoring.DeviceMaterialCapability,"compute-geometry-v1","compute-geometry-history-v1",ColorPipelinePlan.GeometryPreviousWorldCapability,ColorPipelinePlan.NumericHistoryInputCapability,ColorPipelinePlan.ScopedHistoryCapability,ColorPipelinePlan.ForwardMaterialFieldCapability,ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability]);
            compatible.AddRange(["color-shader-v1", "tone-v1", "bloom-v1", "fxaa-v1", "history-v1", "numeric-compute-v1", "numeric-compute-pair-v1", "buffer-copy-v1", "sampled-image-v1"]);
            // Initial Deferred uses at least three RGBA32F Surface planes plus a uint identity attachment.
            // Layout-specific format/extent and total attachment queries still run before GPU resource creation.
            if (Target=="windows" && MaxColorAttachments>=4) { compatible.Add("deferred-surface-v1"); compatible.Add(MaterialShaderAuthoring.FieldCapability); compatible.Add(RenderDeferredLayerDefinition.Capability); compatible.Add(RenderIdentitySampling.Capability); }
            if (DepthAttachmentSampled) compatible.Add("depth-sampling-v1");
            if (SurfaceDataSupported&&MaxColorAttachments>=3) compatible.Add("surface-data-v1");
            if(MotionSamplingSupported)compatible.Add("rigid-motion-v1");
            if(CubeSamplingSupported)compatible.Add("hdr-cube-sampling-v1");
        }
        return compatible.ToArray();
    }

    private static bool Identifier(string? value) => value is { Length: > 0 and <= 64 }
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Facts queried from this renderer's selected physical device and queue. No resource or native handle is owned here.</summary>
    public RenderDeviceCapabilities Capabilities { get; private set; } = null!;
}
