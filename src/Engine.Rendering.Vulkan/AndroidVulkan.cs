#if ENGINE_ANDROID
using System.Runtime.InteropServices;
using Silk.NET.Core;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Android js-three Vulkan admission check. The caller holds the ANativeWindow reference.</summary>
public static unsafe class AndroidVulkan
{
    private static readonly uint MinimumApi = Vk.MakeVersion(1, 3, 0);

    // Keep the actual Vulkan result across the render thread and any resize rollback.
    // Game errors and a disappearing display must never be taken for a lost device.
    internal sealed class DeviceLostException(string operation)
        : InvalidOperationException(operation + ": " + Result.ErrorDeviceLost);
    internal sealed class SurfaceUnavailableException(string operation, Result result)
        : InvalidOperationException(operation + ": " + result);

    /// <summary>True only for VK_ERROR_DEVICE_LOST, including inside a failed resize or its rollback.</summary>
    public static bool IsDeviceLost(Exception error) => error is DeviceLostException ||
        (error is AggregateException aggregate ? aggregate.InnerExceptions.Any(IsDeviceLost)
            : error.InnerException is { } inner && IsDeviceLost(inner));

#if ENGINE_ANDROID_DIAGNOSTICS
    /// <summary>Exercise the host's device-loss branch without losing the emulator's real device.</summary>
    public static void SimulateDeviceLost() => SharedGpuNative.Check(Result.ErrorDeviceLost, "SimulatedDeviceLoss");
#endif

    /// <summary>Report all gaps, including on drivers that cannot create a renderer instance.
    /// No Vulkan objects from this short-lived probe are used for rendering.</summary>
    public static void Initialize(nint nativeWindow, Action<string> log)
    {
        if (nativeWindow == 0) throw new ArgumentException("ANDROID_SURFACE_REQUIRED", nameof(nativeWindow));
        try { Probe(nativeWindow, log); }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            throw new NotSupportedException("ANDROID_VULKAN_UNSUPPORTED: " + error.Message, error);
        }
    }

    private static void Probe(nint nativeWindow, Action<string> log)
    {
        using var context = new SystemVulkanContext();
        using Vk vk = new(context);
        uint loader = Vk.MakeVersion(1, 0, 0);
        if (context.TryGetProcAddress("vkEnumerateInstanceVersion", out _))
            SharedGpuNative.Check(vk.EnumerateInstanceVersion(ref loader), "EnumerateInstanceVersion");
        var available = SharedGpuNative.InstanceExtensions(vk);
        var gaps = new List<string>();
        if (loader < MinimumApi) gaps.Add("Vulkan 1.3 loader");
        foreach (string name in new[] { "VK_KHR_surface", "VK_KHR_android_surface", "VK_KHR_get_surface_capabilities2" })
            if (!available.Contains(name)) gaps.Add(name);
        if (!available.Contains("VK_KHR_surface_maintenance1") && !available.Contains("VK_EXT_surface_maintenance1"))
            gaps.Add("VK_KHR_surface_maintenance1|VK_EXT_surface_maintenance1");
        log($"ANDROID_VULKAN loader={Version(loader)} missing={Missing(gaps)}");

        bool hasSurface = available.Contains("VK_KHR_surface") && available.Contains("VK_KHR_android_surface");
        var application = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = Math.Min(loader, Vk.MakeVersion(1, 4, 0)) };
        var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application };
        Instance instance;
        // A loader can expose device extensions according to the instance
        // extensions enabled. Use the same dependency chain as the renderer.
        var requested = new List<string>();
        if (hasSurface)
        {
            requested.Add("VK_KHR_surface");
            requested.Add("VK_KHR_android_surface");
            if (available.Contains("VK_KHR_get_surface_capabilities2"))
            {
                requested.Add("VK_KHR_get_surface_capabilities2");
                if (available.Contains("VK_KHR_surface_maintenance1")) requested.Add("VK_KHR_surface_maintenance1");
                if (available.Contains("VK_EXT_surface_maintenance1")) requested.Add("VK_EXT_surface_maintenance1");
            }
        }
        nint[] names = requested.Select(Marshal.StringToHGlobalAnsi).ToArray();
        try
        {
            fixed (nint* p = names)
            {
                create.EnabledExtensionCount = (uint)names.Length;
                create.PpEnabledExtensionNames = (byte**)p;
                SharedGpuNative.Check(vk.CreateInstance(in create, null, out instance), "CreateAndroidProbeInstance");
            }
        }
        finally { foreach (nint name in names) Marshal.FreeHGlobal(name); }
        SurfaceKHR surface = default;
        try
        {
            if (hasSurface) surface = CreateSurface(vk, instance, nativeWindow);
            uint count = 0;
            SharedGpuNative.Check(vk.EnumeratePhysicalDevices(instance, ref count, null), "PhysicalDeviceCount");
            var devices = new PhysicalDevice[count];
            fixed (PhysicalDevice* p = devices)
                SharedGpuNative.Check(vk.EnumeratePhysicalDevices(instance, ref count, p), "PhysicalDevices");
            bool usable = false;
            var failures = new List<string>();
            if (count == 0) failures.Add("no Vulkan GPU");
            foreach (PhysicalDevice device in devices)
            {
                var missing = new List<string>(gaps);
                var nativeFeatures = new List<string>();
                vk.GetPhysicalDeviceProperties(device, out PhysicalDeviceProperties properties);
                CheckDevice(vk, device, loader, properties.ApiVersion, available, missing, nativeFeatures);
                if (properties.DeviceType == PhysicalDeviceType.Cpu) missing.Add("hardware GPU");
                if (properties.Limits.MaxPushConstantsSize < 80) missing.Add("80-byte push constants");
                if (properties.Limits.MaxColorAttachments < 2) missing.Add("two color attachments");
                if (hasSurface) CheckPresentation(vk, instance, device, surface, missing);
                string gpu = $"{Marshal.PtrToStringUTF8((nint)properties.DeviceName)} Vulkan {Version(properties.ApiVersion)} driver={properties.DriverVersion:x8}";
                log($"ANDROID_VULKAN {gpu} missing={Missing([.. missing, .. nativeFeatures])}");
#if ENGINE_ANDROID_DIAGNOSTICS
                log("ANDROID_VULKAN_DIAGNOSTICS only: pooled descriptor sets and vertex shader depth conversion");
#else
                missing.AddRange(nativeFeatures);
#endif
                if (missing.Count == 0) usable = true;
                else failures.Add($"{gpu} missing {Missing(missing)}");
            }
            if (!usable)
                throw new NotSupportedException($"ANDROID_VULKAN_UNSUPPORTED: loader {Version(loader)}, {string.Join(" / ", failures)}");
        }
        finally
        {
            if (surface.Handle != 0)
            {
                var destroy = (delegate* unmanaged<Instance, SurfaceKHR, AllocationCallbacks*, void>)
                    SharedGpuNative.InstanceProc(vk, instance, "vkDestroySurfaceKHR");
                destroy(instance, surface, null);
            }
            vk.DestroyInstance(instance, null);
        }
    }

    private static string Version(uint api) => $"{(api >> 22) & 127}.{(api >> 12) & 1023}.{api & 4095}";
    private static string Missing(List<string> missing) => missing.Count == 0 ? "none" : string.Join(", ", missing);

    private static void CheckDevice(Vk vk, PhysicalDevice device, uint loader, uint deviceApi, HashSet<string> instanceExtensions,
        List<string> missing, List<string> nativeFeatures)
    {
        uint api = Math.Min(loader, deviceApi);
        var extensions = SharedGpuNative.DeviceExtensions(vk, device);
        if (deviceApi < MinimumApi) missing.Add("Vulkan 1.3 device API");
        if (!extensions.Contains("VK_KHR_swapchain")) missing.Add("VK_KHR_swapchain");
        bool paired = (instanceExtensions.Contains("VK_KHR_surface_maintenance1") && extensions.Contains("VK_KHR_swapchain_maintenance1"))
            || (instanceExtensions.Contains("VK_EXT_surface_maintenance1") && extensions.Contains("VK_EXT_swapchain_maintenance1"));
        if (!paired) missing.Add("VK_KHR_swapchain_maintenance1|VK_EXT_swapchain_maintenance1 matching surface");
        var query = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2 };
        var maintenance = new PhysicalDeviceSwapchainMaintenance1FeaturesKHR { SType = StructureType.PhysicalDeviceSwapchainMaintenance1FeaturesKhr };
        if (paired) query.PNext = &maintenance;
        var clip = new PhysicalDeviceDepthClipControlFeaturesEXT { SType = StructureType.PhysicalDeviceDepthClipControlFeaturesExt, PNext = query.PNext };
        if (extensions.Contains("VK_EXT_depth_clip_control")) query.PNext = &clip;
        var q13 = new PhysicalDeviceVulkan13Features { SType = StructureType.PhysicalDeviceVulkan13Features, PNext = query.PNext };
        if (api >= MinimumApi) query.PNext = &q13;
        var q14 = new PhysicalDeviceVulkan14Features { SType = StructureType.PhysicalDeviceVulkan14Features, PNext = query.PNext };
        if (api >= Vk.MakeVersion(1, 4, 0)) query.PNext = &q14;
        if (api >= Vk.MakeVersion(1, 1, 0)) vk.GetPhysicalDeviceFeatures2(device, &query);
        if (paired && !maintenance.SwapchainMaintenance1) missing.Add("swapchainMaintenance1");
        if (!clip.DepthClipControl) nativeFeatures.Add("VK_EXT_depth_clip_control + depthClipControl");
        if (api >= MinimumApi && !q13.DynamicRendering) missing.Add("dynamicRendering");
        if (!q14.PushDescriptor && !extensions.Contains("VK_KHR_push_descriptor")) nativeFeatures.Add("VK_KHR_push_descriptor|1.4 pushDescriptor");

        const FormatFeatureFlags color = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit;
        const FormatFeatureFlags depth = FormatFeatureFlags.DepthStencilAttachmentBit | FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferSrcBit;
        const FormatFeatureFlags rgba = color | FormatFeatureFlags.TransferDstBit | FormatFeatureFlags.BlitSrcBit |
            FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit;
        if (!Supports(vk, device, Format.R8G8B8A8Unorm, rgba)) missing.Add("RGBA8 color/sampled/transfer/linear blit source");
        if (!Supports(vk, device, Format.R32Uint, color)) missing.Add("R32_UINT color/transfer");
        if (!Supports(vk, device, Format.D32Sfloat, depth) && !Supports(vk, device, Format.D16Unorm, depth))
            missing.Add("D32 or D16 depth/sampled/transfer");
    }

    private static bool Supports(Vk vk, PhysicalDevice device, Format format, FormatFeatureFlags required)
    {
        vk.GetPhysicalDeviceFormatProperties(device, format, out FormatProperties properties);
        return (properties.OptimalTilingFeatures & required) == required;
    }

    private static void CheckPresentation(Vk vk, Instance instance, PhysicalDevice device, SurfaceKHR surface, List<string> missing)
    {
        uint count = 0;
        vk.GetPhysicalDeviceQueueFamilyProperties(device, ref count, null);
        var queues = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* p = queues) vk.GetPhysicalDeviceQueueFamilyProperties(device, ref count, p);
        int graphics = Array.FindIndex(queues, q => q.QueueCount > 0 && (q.QueueFlags & QueueFlags.GraphicsBit) != 0);
        var support = (delegate* unmanaged<PhysicalDevice, uint, SurfaceKHR, Bool32*, Result>)
            SharedGpuNative.InstanceProc(vk, instance, "vkGetPhysicalDeviceSurfaceSupportKHR");
        Bool32 present = default;
        if (graphics >= 0) SharedGpuNative.Check(support(device, (uint)graphics, surface, &present), "SurfaceSupport");
        if (!present) missing.Add("presentation on graphics queue");
        var query = (delegate* unmanaged<PhysicalDevice, SurfaceKHR, SurfaceCapabilitiesKHR*, Result>)
            SharedGpuNative.InstanceProc(vk, instance, "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        SurfaceCapabilitiesKHR capabilities;
        SharedGpuNative.Check(query(device, surface, &capabilities), "SurfaceCapabilities");
        if ((capabilities.SupportedUsageFlags & ImageUsageFlags.TransferDstBit) == 0) missing.Add("swapchain TransferDst");
        if ((capabilities.SupportedTransforms & SurfaceTransformFlagsKHR.IdentityBitKhr) == 0) missing.Add("identity surface transform");
        var formats = (delegate* unmanaged<PhysicalDevice, SurfaceKHR, uint*, SurfaceFormatKHR*, Result>)
            SharedGpuNative.InstanceProc(vk, instance, "vkGetPhysicalDeviceSurfaceFormatsKHR");
        count = 0;
        SharedGpuNative.Check(formats(device, surface, &count, null), "SurfaceFormatCount");
        var values = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* p = values) SharedGpuNative.Check(formats(device, surface, &count, p), "SurfaceFormats");
        Format chosen = values.FirstOrDefault(f => f.Format is Format.R8G8B8A8Unorm or Format.B8G8R8A8Unorm).Format;
        if (count == 1 && values[0].Format == Format.Undefined) chosen = Format.R8G8B8A8Unorm;
        if (chosen == Format.Undefined || !Supports(vk, device, chosen, FormatFeatureFlags.BlitDstBit))
            missing.Add("RGBA8/BGRA8 UNORM surface BlitDst");
    }

    internal static SurfaceKHR CreateSurface(Vk vk, Instance instance, nint nativeWindow)
    {
        var create = (delegate* unmanaged<Instance, AndroidSurfaceCreateInfoKHR*, AllocationCallbacks*, SurfaceKHR*, Result>)
            SharedGpuNative.InstanceProc(vk, instance, "vkCreateAndroidSurfaceKHR");
        var info = new AndroidSurfaceCreateInfoKHR { SType = StructureType.AndroidSurfaceCreateInfoKhr, Window = (nint*)nativeWindow };
        SurfaceKHR surface;
        SharedGpuNative.Check(create(instance, &info, null, &surface), "CreateAndroidSurface");
        return surface;
    }
}
#endif
