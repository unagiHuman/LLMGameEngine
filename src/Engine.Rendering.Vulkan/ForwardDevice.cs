using System.Text;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;
namespace Engine.Rendering.Vulkan;
public sealed unsafe partial class ForwardRenderer
{
    private bool _independentBlendEnabled,_hdrBlendSupported;
    private bool _wireframeSupported;
    private Format HdrAttachmentFormat => _pipelineSettings?.HdrColor switch
    {
        RenderHdrColorFormat.Rgba16Float => Format.R16G16B16A16Sfloat,
        RenderHdrColorFormat.Rgba8Unorm => Format.R8G8B8A8Unorm,
        _ => Format.R32G32B32A32Sfloat
    };
    private const ImageUsageFlags HdrAttachmentUsage =
        ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit | ImageUsageFlags.SampledBit;
    private void CreateDevice()
    {
        uint loaderVersion = 0;
        Check(_vk.EnumerateInstanceVersion(ref loaderVersion), "EnumerateInstanceVersion");
        uint required = Vk.MakeVersion(1, AndroidHost.IsCurrent ? 3u : Msaa == RenderMsaaSamples.Disabled ? 1u : 2u, 0);
        if (AndroidHost.IsCurrent && loaderVersion < required)
            throw new NotSupportedException($"ANDROID_VULKAN_UNSUPPORTED: Vulkan 1.3 loader required, found {VersionText(loaderVersion)}.");
        if (loaderVersion < required && Msaa != RenderMsaaSamples.Disabled)
            throw new RenderContractException("FORWARD_MSAA_VULKAN_VERSION", "MSAA requires Vulkan 1.2 render passes.");
        if (loaderVersion < required) throw new NotSupportedException("Vulkan loader API 1.1 is required.");
        byte[] name = Encoding.UTF8.GetBytes("CSharpLlmFirstEngine-P6\0");
        fixed (byte* namePointer = name)
        {
            var application = new ApplicationInfo
            {
                SType = StructureType.ApplicationInfo, PApplicationName = namePointer,
                // Offscreen targets are declared after device creation. Allow core depth
                // resolve when available without raising the ordinary device selection floor.
                PEngineName = namePointer, ApplicationVersion = 1, EngineVersion = 1, ApiVersion = FrameRecorderInstanceApi(loaderVersion)
            };
            var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application };
            // J7: WindowPresentPath.RendererDevice creates the window surface and swapchain on this instance and device.
            string[] surfaceExtensions = _windowPresentPath == WindowPresentPath.RendererDevice ? RendererPresentInstanceExtensions() : [];
            surfaceExtensions = [.. surfaceExtensions, .. RecorderInstanceExtensions()];
            if (_frameRecorder?.XrInstanceExtensions is { Length: > 0 } requiredExtensions)
                surfaceExtensions = surfaceExtensions.Concat(requiredExtensions).Distinct(StringComparer.Ordinal).ToArray();
            nint[] surfaceNames = surfaceExtensions.Select(n => Marshal.StringToHGlobalAnsi(n)).ToArray();
            long instanceStart = InitializationStart();
            try
            {
                fixed (nint* names = surfaceNames)
                {
                    create.EnabledExtensionCount = (uint)surfaceNames.Length; create.PpEnabledExtensionNames = surfaceNames.Length == 0 ? null : (byte**)names;
                    Check(CreateInstance(in create, required), "CreateInstance");
                }
            }
            finally { foreach (var n in surfaceNames) Marshal.FreeHGlobal(n); }
            InitializationEnd("vulkan-instance", instanceStart);
            Created();
        }
        var (physical, selectedProperties, selectedDepth, selectedFamily, queue, selectedRank) =
            SelectPhysicalDevice(_vk, _instance, required, _requestedPhysicalDeviceIndex,
                _pipelineSettings is not null, _defaultFxaaShaderPath is not null, _usesMotion, _usesSurfaceData,
                (ulong)_renderWidth * _renderHeight * 4, Check);
        if (selectedRank < 0 && Msaa != RenderMsaaSamples.Disabled)
            throw new RenderContractException("FORWARD_MSAA_DEVICE_UNAVAILABLE", "No Vulkan 1.2 device provides the Forward graphics, HDR, identity, and depth formats.");
        if (selectedRank < 0){if(_defaultFxaaShaderPath is not null)throw new RenderContractException("FORWARD_FXAA_DEVICE_UNSUPPORTED", "Requires one graphics+compute queue, RGBA8 sampled/color/transfer, 64 compute invocations and a packed output storage buffer for the selected extent.");if(_usesMotion)throw new RenderContractException("MOTION_DEVICE_UNSUPPORTED: current R32_UINT ObjectId sampled/color/transfer and Depth sampling are required.");if(_usesSurfaceData)throw new RenderContractException("SURFACE_DATA_DEVICE_UNSUPPORTED: Vulkan hardware graphics/compute, 3 color attachments, RGBA32F sampled/color/transfer and independentBlend are required.");throw new NotSupportedException("No hardware Vulkan 1.1 graphics device with RGBA8, depth attachment and 80-byte push constants found.");}
        _physical = physical;
        _viewRenderPass2 = Math.Min(loaderVersion, selectedProperties.ApiVersion) >= Vk.MakeVersion(1, 2, 0);
        var selectedQueueFlags = queue.QueueFlags;
        _timestampBits = queue.TimestampValidBits;
        _timestampPeriod = selectedProperties.Limits.TimestampPeriod;
        _depthFormat = selectedDepth;
        _mainDepthFormat = selectedDepth;
        if (UsesStencil)
        {
            if (Msaa != RenderMsaaSamples.Disabled)
                throw new RenderContractException("FORWARD_STENCIL_MSAA_UNSUPPORTED", "The stencil buffer is available without MSAA. Use FXAA or no anti-aliasing with Stencil.");
            if (IsDeferred)
                throw new RenderContractException("FORWARD_STENCIL_DEFERRED_UNSUPPORTED", "The stencil buffer is available in Windows Forward only.");
            _vk.GetPhysicalDeviceFormatProperties(_physical, Format.D32SfloatS8Uint, out FormatProperties stencilProperties);
            var stencilRequired = FormatFeatureFlags.DepthStencilAttachmentBit | FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferSrcBit;
            if (selectedDepth != Format.D32Sfloat || (stencilProperties.OptimalTilingFeatures & stencilRequired) != stencilRequired)
                throw new RenderContractException("FORWARD_STENCIL_FORMAT_UNSUPPORTED",
                    "RenderPipelineSettings.Stencil needs D32_SFLOAT and D32_SFLOAT_S8_UINT depth attachments that can be sampled and copied on the selected device.");
            _mainDepthFormat = Format.D32SfloatS8Uint;
        }
        float priority = 1;
        var queueCreate = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = selectedFamily,
            QueueCount = 1, PQueuePriorities = &priority
        };
        _vk.GetPhysicalDeviceFeatures(_physical,out var selectedFeatures);
        _independentBlendEnabled=selectedFeatures.IndependentBlend;
        _wireframeSupported = selectedFeatures.FillModeNonSolid;
        bool textureAnisotropy = (OperatingSystem.IsWindows() || AppleHost.IsCurrent || AndroidHost.IsCurrent) && selectedFeatures.SamplerAnisotropy;
        _blockCompressionEnabled = (OperatingSystem.IsWindows() || AppleHost.IsCurrent || AndroidHost.IsCurrent) && selectedFeatures.TextureCompressionBC;
        _astcEnabled = (AppleHost.IsCurrent || AndroidHost.IsCurrent) && selectedFeatures.TextureCompressionAstcLdr;
        _gpuProfilePreciseCoverage = _gpuProfileDrawsEnabled && _gpuProfileCoverageRequested && selectedFeatures.OcclusionQueryPrecise;
        var enabledFeatures=new PhysicalDeviceFeatures{IndependentBlend=_independentBlendEnabled,SamplerAnisotropy=textureAnisotropy,FillModeNonSolid=_wireframeSupported,TextureCompressionBC=_blockCompressionEnabled,TextureCompressionAstcLdr=_astcEnabled};
        enabledFeatures.FragmentStoresAndAtomics = selectedFeatures.FragmentStoresAndAtomics;
        enabledFeatures.ShaderStorageImageExtendedFormats = selectedFeatures.ShaderStorageImageExtendedFormats; // FSR 2 (js-three)
        enabledFeatures.OcclusionQueryPrecise = _gpuProfilePreciseCoverage;
        _shadowStatisticsSupported = _shadowStatisticsRequested && !IsDeferred && selectedFeatures.PipelineStatisticsQuery;
        _colorStatisticsSupported = _colorStatisticsRequested && !IsDeferred && selectedFeatures.PipelineStatisticsQuery;
        _gpuWorkStatisticsSupported = _gpuWorkMode == "statistics" && !IsDeferred &&
            !_shadowStatisticsSupported && !_colorStatisticsSupported &&
            !string.IsNullOrWhiteSpace(_gpuIntervalDirectory) && selectedFeatures.PipelineStatisticsQuery;
#if SHADER_DEVELOPMENT_WORKER
        _windowProfileStatisticsSupported = _gpuPresentation && !IsDeferred &&
            !_gpuWorkStatisticsSupported && selectedFeatures.PipelineStatisticsQuery;
#endif
        enabledFeatures.PipelineStatisticsQuery = _shadowStatisticsSupported || _colorStatisticsSupported ||
            _gpuWorkStatisticsSupported || _windowProfileStatisticsSupported;
        var deviceCreate = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo, QueueCreateInfoCount = 1, PQueueCreateInfos = &queueCreate, PEnabledFeatures=&enabledFeatures
        };
        var extensions=SharedGpuNative.DeviceExtensions(_vk,_physical);_memoryBudgetSupported=extensions.Contains("VK_EXT_memory_budget");_deviceLimits=RenderDeviceLimits.From(selectedProperties.Limits);CheckVaryingLimits();var deviceId=new PhysicalDeviceIDProperties{SType=StructureType.PhysicalDeviceIDProperties};var identity=new PhysicalDeviceProperties2{SType=StructureType.PhysicalDeviceProperties2,PNext=&deviceId};_vk.GetPhysicalDeviceProperties2(_physical,&identity);_memoryDeviceKey=Convert.ToHexString(new ReadOnlySpan<byte>(deviceId.DeviceUuid,16));_deviceLuid=deviceId.DeviceLuidvalid?*(long*)deviceId.DeviceLuid:0;_gpuSharingSupported=extensions.Contains(SharedGpuNative.MemoryExtension)&&extensions.Contains(SharedGpuNative.SemaphoreExtension);
        byte[] memoryExtension=Encoding.UTF8.GetBytes(SharedGpuNative.MemoryExtension+"\0"),semaphoreExtension=Encoding.UTF8.GetBytes(SharedGpuNative.SemaphoreExtension+"\0");byte[] budgetExtension=Encoding.UTF8.GetBytes("VK_EXT_memory_budget\0");
        byte[] statsExtension=Encoding.UTF8.GetBytes("VK_KHR_pipeline_executable_properties\0");
        byte[] timingExtension=Encoding.UTF8.GetBytes("VK_EXT_calibrated_timestamps\0");
        _gpuFrameCalibrated=(_gpuFrameTimingDirectory is not null || _gpuProfileTimeline) && extensions.Contains("VK_EXT_calibrated_timestamps");
        var statsFeatures=new PhysicalDevicePipelineExecutablePropertiesFeaturesKHR{SType=StructureType.PhysicalDevicePipelineExecutablePropertiesFeaturesKhr};
        if(_pipelineStatsRequested && extensions.Contains("VK_KHR_pipeline_executable_properties"))
        {
            var features2=new PhysicalDeviceFeatures2{SType=StructureType.PhysicalDeviceFeatures2,PNext=&statsFeatures};
            _vk.GetPhysicalDeviceFeatures2(_physical,&features2);
            if(statsFeatures.PipelineExecutableInfo){_pipelineStatsEnabled=true;deviceCreate.PNext=&statsFeatures;}
            else _pipelineStatsUnavailable=PipelineStatisticsUnavailable(true,true,false);
        }
        else if(_pipelineStatsRequested)_pipelineStatsUnavailable=PipelineStatisticsUnavailable(true,false,false);
        // An attached frame recorder (opt-in) adds its features here. Without one nothing below changes.
        PhysicalDeviceVulkan13Features recorder13 = default; PhysicalDeviceVulkan14Features recorder14 = default; PhysicalDeviceDepthClipControlFeaturesEXT recorderClip = default;
        PhysicalDeviceVertexAttributeDivisorFeaturesKHR recorderDivisor = default; PhysicalDeviceIndexTypeUint8FeaturesKHR recorderUint8 = default; PhysicalDeviceGraphicsPipelineLibraryFeaturesEXT recorderLibrary = default;
        string[] recorderExtensions = _frameRecorder is null ? [] : FrameRecorderDeviceFeatures(Math.Min(loaderVersion, selectedProperties.ApiVersion),
            extensions.ToHashSet(StringComparer.Ordinal), &recorder13, &recorder14, &recorderClip, &recorderDivisor, &recorderUint8, &recorderLibrary, ref deviceCreate, Marshal.PtrToStringUTF8((nint)selectedProperties.DeviceName)!);
        PhysicalDeviceMultiviewFeatures stereo = new() { SType = StructureType.PhysicalDeviceMultiviewFeatures };
        if (_frameRecorder?.RequestXrMultiview == true)
        {
            var features = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2, PNext = &stereo };
            _vk.GetPhysicalDeviceFeatures2(_physical, &features);
            var limits = new PhysicalDeviceMultiviewProperties { SType = StructureType.PhysicalDeviceMultiviewProperties };
            var properties = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &limits };
            _vk.GetPhysicalDeviceProperties2(_physical, &properties);
            if (stereo.Multiview && limits.MaxMultiviewViewCount >= 2)
            {
                stereo.MultiviewGeometryShader = stereo.MultiviewTessellationShader = false;
                stereo.PNext = deviceCreate.PNext;
                deviceCreate.PNext = &stereo;
                XrMultiviewEnabled = true;
            }
        }
        // Quest uses the runtime density image. A desktop simulator may only offer Vulkan VRS.
        PhysicalDeviceFragmentDensityMapFeaturesEXT density = new() { SType = StructureType.PhysicalDeviceFragmentDensityMapFeaturesExt };
        PhysicalDeviceFragmentShadingRateFeaturesKHR rates = new() { SType = StructureType.PhysicalDeviceFragmentShadingRateFeaturesKhr };
        if (_frameRecorder?.RequestXrFoveation == true)
        {
            const string fb = "VK_EXT_fragment_density_map", khr = "VK_KHR_fragment_shading_rate";
            if (_frameRecorder.RequestXrDensity && extensions.Contains(fb))
            {
                var query = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2, PNext = &density };
                _vk.GetPhysicalDeviceFeatures2(_physical, &query);
                if (density.FragmentDensityMap && density.FragmentDensityMapNonSubsampledImages)
                {
                    density.FragmentDensityMapDynamic = false;
                    density.PNext = deviceCreate.PNext;
                    deviceCreate.PNext = &density;
                    XrDensityEnabled = true;
                    if (!recorderExtensions.Contains(fb)) recorderExtensions = [..recorderExtensions, fb];
                }
            }
            if (!XrDensityEnabled && extensions.Contains(khr))
            {
                var query = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2, PNext = &rates };
                _vk.GetPhysicalDeviceFeatures2(_physical, &query);
                if (rates.AttachmentFragmentShadingRate && SupportsXrRates())
                {
                    rates.PipelineFragmentShadingRate = rates.PrimitiveFragmentShadingRate = false;
                    rates.PNext = deviceCreate.PNext;
                    deviceCreate.PNext = &rates;
                    if (!recorderExtensions.Contains(khr)) recorderExtensions = [..recorderExtensions, khr];
                }
            }
        }
        // J7: the renderer-device window presenter needs the swapchain and its present fence (maintenance1).
        var swapchainMaintenance = new PhysicalDeviceSwapchainMaintenance1FeaturesKHR { SType = StructureType.PhysicalDeviceSwapchainMaintenance1FeaturesKhr };
        string[] presentExtensions = _windowPresentPath == WindowPresentPath.RendererDevice ? RendererPresentDeviceExtensions(extensions, &swapchainMaintenance, ref deviceCreate) : [];
        recorderExtensions = [..recorderExtensions, ..presentExtensions];
        // MoltenVK is a portability implementation: Vulkan requires enabling this extension where it is offered.
        if (extensions.Contains("VK_KHR_portability_subset")) recorderExtensions = [..recorderExtensions, "VK_KHR_portability_subset"];
        nint[] recorderNames = recorderExtensions.Select(name => Marshal.StringToHGlobalAnsi(name)).ToArray();
        long deviceStart = InitializationStart();
        try {
        fixed(byte* memoryName=memoryExtension)fixed(byte* semaphoreName=semaphoreExtension)fixed(byte* budgetName=budgetExtension)fixed(byte* statsName=statsExtension)fixed(byte* timingName=timingExtension){byte** names=stackalloc byte*[5+recorderNames.Length];uint extensionCount=0;if(_gpuSharingSupported){names[extensionCount++]=memoryName;names[extensionCount++]=semaphoreName;}if(_memoryBudgetSupported)names[extensionCount++]=budgetName;if(_pipelineStatsEnabled)names[extensionCount++]=statsName;if(_gpuFrameCalibrated)names[extensionCount++]=timingName;foreach(var recorderName in recorderNames)names[extensionCount++]=(byte*)recorderName;deviceCreate.EnabledExtensionCount=extensionCount;deviceCreate.PpEnabledExtensionNames=names;Check(_vk.CreateDevice(_physical, in deviceCreate, null, out _device), "CreateDevice");}
        } finally { foreach (var recorderName in recorderNames) Marshal.FreeHGlobal(recorderName); }
        InitializationEnd("vulkan-device", deviceStart);
        Created();
        _vk.GetDeviceQueue(_device, selectedFamily, 0, out _queue);
        string deviceName;
        byte* deviceNamePointer = selectedProperties.DeviceName;
        int length = 0;
        while (length < 256 && deviceNamePointer[length] != 0) length++;
        deviceName = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(deviceNamePointer, length));
        _subPixelPrecisionBits = selectedProperties.Limits.SubPixelPrecisionBits;
        string[] enabledExtensions=_gpuSharingSupported?(_memoryBudgetSupported?[SharedGpuNative.MemoryExtension,SharedGpuNative.SemaphoreExtension,"VK_EXT_memory_budget"]:[SharedGpuNative.MemoryExtension,SharedGpuNative.SemaphoreExtension]):_memoryBudgetSupported?["VK_EXT_memory_budget"]:[];
        if(_pipelineStatsEnabled)enabledExtensions=[..enabledExtensions,"VK_KHR_pipeline_executable_properties"];
        if(_gpuFrameCalibrated)enabledExtensions=[..enabledExtensions,"VK_EXT_calibrated_timestamps"];
        if(recorderExtensions.Length!=0)enabledExtensions=[..enabledExtensions,..recorderExtensions];
        DeviceInfo = new(deviceName, selectedProperties.DeviceType.ToString(), selectedProperties.VendorID,
            selectedProperties.DeviceID, selectedProperties.DriverVersion, VersionText(selectedProperties.ApiVersion),
            VersionText(loaderVersion), selectedFamily, VersionText(required), enabledExtensions, "not-enabled-unverified",
            _context.LibraryPath, _context.LibrarySha256)
        {
            SubTexelPrecisionBits = selectedProperties.Limits.SubTexelPrecisionBits,
            MipmapPrecisionBits = selectedProperties.Limits.MipmapPrecisionBits
        };
        _vk.GetPhysicalDeviceFormatProperties(_physical, Format.R32G32B32A32Sfloat, out var hdrCapabilities);
        var mainHdrCapabilities = hdrCapabilities;
        if (HdrAttachmentFormat != Format.R32G32B32A32Sfloat)
        {
            _vk.GetPhysicalDeviceFormatProperties(_physical, HdrAttachmentFormat, out mainHdrCapabilities);
            const FormatFeatureFlags requiredHdr = FormatFeatureFlags.ColorAttachmentBit |
                FormatFeatureFlags.ColorAttachmentBlendBit | FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferSrcBit;
            var missing = requiredHdr & ~mainHdrCapabilities.OptimalTilingFeatures;
            if (missing != 0)
                throw new RenderContractException("FORWARD_HDR_COLOR_DEVICE_FORMAT", $"{deviceName}: {HdrAttachmentFormat} lacks {missing}.");
            RequireMultisampleImage(HdrAttachmentFormat, HdrAttachmentUsage, "main HDR color", SampleCountFlags.Count1Bit,
                "FORWARD_HDR_COLOR_DEVICE_FORMAT");
        }
        _hdrBlendSupported=(mainHdrCapabilities.OptimalTilingFeatures&FormatFeatureFlags.ColorAttachmentBlendBit)!=0;
        _vk.GetPhysicalDeviceFormatProperties(_physical,Format.R32Sfloat,out var coverageCapabilities);
        var temporalRequired=FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.ColorAttachmentBlendBit|FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit;
        bool transparentTemporalSupported=_independentBlendEnabled&&selectedProperties.Limits.MaxColorAttachments>=7
            &&(hdrCapabilities.OptimalTilingFeatures&temporalRequired)==temporalRequired
            &&(coverageCapabilities.OptimalTilingFeatures&temporalRequired)==temporalRequired;
        _vk.GetPhysicalDeviceFormatProperties(_physical, selectedDepth, out var depthCapabilities);
        _vk.GetPhysicalDeviceFormatProperties(_physical, Format.R8G8B8A8Unorm, out var outputCapabilities);
        var hdrRequired = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.SampledImageBit;
        var depthCapabilityRequired = FormatFeatureFlags.DepthStencilAttachmentBit | FormatFeatureFlags.SampledImageBit;
        var outputRequired = FormatFeatureFlags.TransferSrcBit | FormatFeatureFlags.TransferDstBit;
        _vk.GetPhysicalDeviceFeatures(_physical,out var physicalFeatures);
        var surfaceCapabilityRequired=hdrRequired|FormatFeatureFlags.TransferSrcBit;
        bool surfaceSupported=physicalFeatures.IndependentBlend&&(hdrCapabilities.OptimalTilingFeatures&surfaceCapabilityRequired)==surfaceCapabilityRequired;
        _vk.GetPhysicalDeviceFormatProperties(_physical,Format.R32Uint,out var motionFormat);bool motionSupported=(motionFormat.OptimalTilingFeatures&(FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit))==(FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit);
        var cubeRequired=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.SampledImageFilterLinearBit|FormatFeatureFlags.TransferDstBit;
        var cubeQuery=_vk.GetPhysicalDeviceImageFormatProperties(_physical,Format.R32G32B32A32Sfloat,ImageType.Type2D,ImageTiling.Optimal,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageCreateFlags.CreateCubeCompatibleBit,out var cubeFormat);
        bool cubeSupported=cubeQuery==Result.Success&&(hdrCapabilities.OptimalTilingFeatures&cubeRequired)==cubeRequired
            &&selectedProperties.Limits.MaxImageDimensionCube>=TextureCubeAsset.MaximumSize&&cubeFormat.MaxExtent.Width>=TextureCubeAsset.MaximumSize&&cubeFormat.MaxExtent.Height>=TextureCubeAsset.MaximumSize
            &&cubeFormat.MaxArrayLayers>=6&&cubeFormat.MaxMipLevels>=TextureCubeAsset.FullMipCount(TextureCubeAsset.MaximumSize)
            &&selectedProperties.Limits.MaxPerStageDescriptorSamplers>=1&&selectedProperties.Limits.MaxDescriptorSetSamplers>=1;
        bool externalSharing = false;
        if (_gpuSharingSupported && OperatingSystem.IsWindows())
        {
            // Read-only physical-device queries. Extensions alone do not prove export/import compatibility.
            try { SharedGpuNative.ValidateCapabilities(_vk, _physical, 1920, 1080); externalSharing = true; }
            catch (NotSupportedException) { }
        }
        Capabilities = new RenderDeviceCapabilities(deviceName, VersionText(selectedProperties.ApiVersion),
            (selectedQueueFlags & QueueFlags.GraphicsBit) != 0, (selectedQueueFlags & QueueFlags.ComputeBit) != 0,
            (mainHdrCapabilities.OptimalTilingFeatures & hdrRequired) == hdrRequired,
            (depthCapabilities.OptimalTilingFeatures & depthCapabilityRequired) == depthCapabilityRequired,
            (outputCapabilities.OptimalTilingFeatures & outputRequired) == outputRequired,
            selectedProperties.Limits.MaxColorAttachments, selectedProperties.Limits.MaxStorageBufferRange,
            selectedProperties.Limits.MaxComputeWorkGroupInvocations, selectedProperties.Limits.MaxPushConstantsSize,
            selectedDepth == Format.D32Sfloat ? "D32_SFLOAT" : "D16_UNORM", externalSharing,
            isHardware: selectedProperties.DeviceType != PhysicalDeviceType.Cpu, origin: "device-query", target: RenderTargetCatalog.CurrentHostTarget,
            features:_independentBlendEnabled&&_hdrBlendSupported?transparentTemporalSupported?["forward-additive-hdr-v1","forward-premultiplied-hdr-v1",MaterialShaderAuthoring.TransparentTemporalCapability]:["forward-additive-hdr-v1","forward-premultiplied-hdr-v1"]:[],surfaceDataSupported:surfaceSupported,motionSamplingSupported:motionSupported,cubeSamplingSupported:cubeSupported).WithDeviceFacts(_deviceLimits,QueryDeviceMemory())
            .WithTextureAnisotropy(textureAnisotropy ? selectedProperties.Limits.MaxSamplerAnisotropy : 1);
        Capabilities.StageThreeViewColors = StageThreeViewColors;
    }


    // Windows' compatibility pack brings a Vulkan driver on top of Direct3D 12 (Dozen). The loader starts every driver there is, and
    // this one starts Direct3D 12 on every GPU (0.13 s on a laptop with two), to offer the same GPUs a second time. It is left out
    // while the instance is made, unless nothing else can run the renderer, a device was asked for by its number, or the user
    // chose drivers with the loader's own variables. A loader too old to know the variable starts them all, as before.
    private Result CreateInstance(in InstanceCreateInfo create, uint required)
    {
        const string variable = "VK_LOADER_DRIVERS_DISABLE";
        if (OperatingSystem.IsWindows() && _requestedPhysicalDeviceIndex is null &&
            new[] { variable, "VK_LOADER_DRIVERS_SELECT", "VK_DRIVER_FILES", "VK_ICD_FILENAMES", "VK_ADD_DRIVER_FILES" }.All(n => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(n))))
        {
            Result result;
            Environment.SetEnvironmentVariable(variable, "*dzn*");
            try { result = _vk.CreateInstance(in create, null, out _instance); }
            finally { Environment.SetEnvironmentVariable(variable, null); }
            if (result == Result.Success)
            {
                uint count = 0;
                if (_vk.EnumeratePhysicalDevices(_instance, ref count, null) == Result.Success && count > 0 &&
                    SelectPhysicalDevice(_vk, _instance, required, null, _pipelineSettings is not null, _defaultFxaaShaderPath is not null,
                        _usesMotion, _usesSurfaceData, (ulong)_renderWidth * _renderHeight * 4, Check).Rank >= 0) return result;
                _vk.DestroyInstance(_instance, null);
            }
            _instance = default;
        }
        return _vk.CreateInstance(in create, null, out _instance);
    }

    private static (PhysicalDevice Device, PhysicalDeviceProperties Properties, Format Depth, uint Family,
        QueueFamilyProperties Queue, int Rank) SelectPhysicalDevice(Vk vk, Instance instance, uint required,
        uint? requestedIndex, bool pipeline, bool fxaa, bool motion, bool surfaceData, ulong outputBytes,
        Action<Result, string> check)
    {
        uint count = 0;
        check(vk.EnumeratePhysicalDevices(instance, ref count, null), "EnumeratePhysicalDevicesCount");
        if (count == 0) throw new NotSupportedException("No Vulkan physical device found.");
        var devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = devices)
            check(vk.EnumeratePhysicalDevices(instance, ref count, pointer), "EnumeratePhysicalDevices");
        PhysicalDeviceProperties selectedProperties = default;
        Format selectedDepth = default;
        uint selectedFamily = 0;
        PhysicalDevice selected = default;
        QueueFamilyProperties selectedQueue = default;
        int selectedRank = -1;
        for(int physicalIndex=0;physicalIndex<devices.Length;physicalIndex++)
        {
            PhysicalDevice candidate=devices[physicalIndex]; if(requestedIndex is {} requested&&requested!=(uint)physicalIndex)continue;
            vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties properties);
            if (properties.ApiVersion < required || properties.DeviceType == PhysicalDeviceType.Cpu) continue;
            vk.GetPhysicalDeviceFormatProperties(candidate, Format.R8G8B8A8Unorm, out FormatProperties format);
            var requiredFormat = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit;
            if(fxaa)requiredFormat |= FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
            if ((format.OptimalTilingFeatures & requiredFormat) != requiredFormat) continue;
            if(fxaa && (properties.Limits.MaxStorageBufferRange < outputBytes || properties.Limits.MaxComputeWorkGroupInvocations < 64)) continue;
            requiredFormat = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit;
            if(pipeline){vk.GetPhysicalDeviceFormatProperties(candidate,Format.R32G32B32A32Sfloat,out var hdr);if((hdr.OptimalTilingFeatures&(FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit))!=(FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit)||properties.Limits.MaxStorageBufferRange<64*1024*1024||properties.Limits.MaxComputeWorkGroupInvocations<64)continue;}
            vk.GetPhysicalDeviceFormatProperties(candidate,Format.R32Uint,out var idProperties);
            if((idProperties.OptimalTilingFeatures&requiredFormat)!=requiredFormat||properties.Limits.MaxColorAttachments<2)continue;
            if(motion&&(idProperties.OptimalTilingFeatures&FormatFeatureFlags.SampledImageBit)==0)continue;
            if(surfaceData)
            {
                vk.GetPhysicalDeviceFeatures(candidate,out var surfaceFeatures);
                vk.GetPhysicalDeviceFormatProperties(candidate,Format.R32G32B32A32Sfloat,out var surfaceFormat);
                var surfaceRequired=FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit;
                if(properties.Limits.MaxColorAttachments<3||!surfaceFeatures.IndependentBlend||(surfaceFormat.OptimalTilingFeatures&surfaceRequired)!=surfaceRequired)continue;
            }
            if (properties.Limits.MaxPushConstantsSize < 80) continue;
            Format candidateDepth = default;
            foreach (Format depth in new[] { Format.D32Sfloat, Format.D16Unorm })
            {
                vk.GetPhysicalDeviceFormatProperties(candidate, depth, out FormatProperties depthProperties);
                var depthRequired=FormatFeatureFlags.DepthStencilAttachmentBit|FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit;
                if ((depthProperties.OptimalTilingFeatures & depthRequired) == depthRequired)
                { candidateDepth = depth; break; }
            }
            if (candidateDepth == default) continue;
            uint familiesCount = 0;
            vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familiesCount, null);
            var families = new QueueFamilyProperties[familiesCount];
            fixed (QueueFamilyProperties* pointer = families)
                vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familiesCount, pointer);
            for (uint family = 0; family < familiesCount; family++)
            {
                if (families[family].QueueCount == 0 || (families[family].QueueFlags & QueueFlags.GraphicsBit) == 0||(pipeline||fxaa)&&(families[family].QueueFlags&QueueFlags.ComputeBit)==0) continue;
                string candidateName = Marshal.PtrToStringUTF8((nint)properties.DeviceName)!;
                int rank = VulkanDeviceSelection.Rank(properties.DeviceType, candidateName);
                if (rank > selectedRank)
                {
                    selected = candidate;
                    selectedProperties = properties;
                    selectedFamily = family;
                    selectedQueue = families[family];
                    selectedRank = rank;
                    selectedDepth = candidateDepth;
                }
                break;
            }
        }
        return (selected, selectedProperties, selectedDepth, selectedFamily, selectedQueue, selectedRank);
    }
}
