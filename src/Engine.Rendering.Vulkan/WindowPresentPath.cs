using Engine.Rendering;
using Silk.NET.Vulkan;
using VkSemaphore = Silk.NET.Vulkan.Semaphore;

namespace Engine.Rendering.Vulkan;

/// <summary>How a GPU1 window renderer's frames reach its window (which device copies and presents them).
/// Choose it when creating the renderer (it decides the instance and device extensions); CreateWindowPresenter follows it.
/// GPU2 (the render thread) and cross-process sharing keep the separate-device path.</summary>
public enum WindowPresentPath
{
    /// <summary>Default on Windows (see <see cref="ForwardRenderer.DefaultWindowPresentPath"/>). A second Vulkan device in the same process imports the renderer's three shared slots
    /// (external memory and semaphores, NT handles), copies the finished frame and presents it.</summary>
    SeparateDevice = 0,
    /// <summary>The renderer's own device and queue create the swapchain, copy each finished frame and present it:
    /// one GPU context, no second device and no NT handles. The only path on macOS, iOS and Android. Needs VK_KHR_surface, the host surface extension,
    /// VK_KHR_get_surface_capabilities2, surface_maintenance1, VK_KHR_swapchain and swapchain_maintenance1 on the
    /// selected device, and a graphics queue that can present to the window. Window renderers only (GPU1, owner thread);
    /// a renderer replacement (ReplaceRenderer / ReplaceWindowResolution) is rejected.</summary>
    RendererDevice = 1,
    /// <summary>A DXGI flip-model swapchain (FLIP_DISCARD) on a D3D11 device of the renderer's adapter (same LUID).
    /// The renderer's three output slots are D3D11 shared textures imported into Vulkan; each frame is copied into the
    /// back buffer on the D3D11 context and presented (Immediate: DXGI_PRESENT_ALLOW_TEARING, Mailbox: sync 0, Fifo: sync 1).
    /// The window shows the output stretched to its client area. Needs VK_KHR_external_memory_win32 with D3D11 texture
    /// import and a D3D11 device on the same adapter; window renderers only (GPU1); a renderer replacement is rejected.</summary>
    DxgiFlip = 2,
}

public sealed unsafe partial class ForwardRenderer
{
    private WindowPresentPath _windowPresentPath;

    /// <summary>The path of a window renderer created without naming one: RendererDevice on macOS, iOS and Android, which have no
    /// cross-device sharing, and SeparateDevice elsewhere.</summary>
    public static WindowPresentPath DefaultWindowPresentPath => AppleHost.IsCurrent || AndroidHost.IsCurrent ? WindowPresentPath.RendererDevice : WindowPresentPath.SeparateDevice;
    private long _deviceLuid;
    private string _rendererPresentMaintenance = "";

    /// <summary>The window presenter device this renderer was created for.</summary>
    public WindowPresentPath WindowPresentPath => _windowPresentPath;

    private string[] RendererPresentInstanceExtensions()
    {
        if (!OperatingSystem.IsWindows() && !AppleHost.IsCurrent && !AndroidHost.IsCurrent) throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_UNSUPPORTED", "WindowPresentPath.RendererDevice is available on Windows, macOS, iOS and Android only.");
        if (!_gpuPresentation) throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_UNSUPPORTED", "WindowPresentPath.RendererDevice needs a window renderer (gpuPresentation).");
        var available = SharedGpuNative.InstanceExtensions(_vk);
        string[] required = ["VK_KHR_surface", AndroidHost.IsCurrent ? "VK_KHR_android_surface" : AppleHost.IsCurrent ? "VK_EXT_metal_surface" : "VK_KHR_win32_surface", "VK_KHR_get_surface_capabilities2"];
        var missing = required.Where(n => !available.Contains(n)).ToList();
        string? maintenance = available.Contains("VK_KHR_surface_maintenance1") ? "VK_KHR_surface_maintenance1"
            : available.Contains("VK_EXT_surface_maintenance1") ? "VK_EXT_surface_maintenance1" : null;
        if (maintenance is null) missing.Add("VK_KHR_surface_maintenance1|VK_EXT_surface_maintenance1");
        if (missing.Count != 0)
            throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_UNSUPPORTED", $"The Vulkan loader lacks instance extensions: {string.Join(", ", missing)}." + (AndroidHost.IsCurrent ? "" : " Use WindowPresentPath.SeparateDevice."));
        _rendererPresentMaintenance = maintenance!;
#if ENGINE_ANDROID
        // An updated Android loader may offer KHR even though the vendor driver
        // still offers only EXT. Enable both complete pairs when available.
        if (maintenance == "VK_KHR_surface_maintenance1" && available.Contains("VK_EXT_surface_maintenance1"))
        {
            _androidExtMaintenanceEnabled = true;
            return [.. required, maintenance, "VK_EXT_surface_maintenance1"];
        }
#endif
        return [.. required, maintenance!];
    }

#if ENGINE_ANDROID
    private bool _androidExtMaintenanceEnabled;
#endif

    private string[] RendererPresentDeviceExtensions(IReadOnlyCollection<string> extensions,
        PhysicalDeviceSwapchainMaintenance1FeaturesKHR* maintenance, ref DeviceCreateInfo create)
    {
        string swapchainMaintenance = _rendererPresentMaintenance == "VK_KHR_surface_maintenance1"
            ? "VK_KHR_swapchain_maintenance1" : "VK_EXT_swapchain_maintenance1";
#if ENGINE_ANDROID
        if (_androidExtMaintenanceEnabled && !extensions.Contains(swapchainMaintenance))
            swapchainMaintenance = "VK_EXT_swapchain_maintenance1";
#endif
        var missing = new[] { "VK_KHR_swapchain", swapchainMaintenance }.Where(n => !extensions.Contains(n)).ToList();
        if (missing.Count == 0)
        {
            var query = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2, PNext = maintenance };
            _vk.GetPhysicalDeviceFeatures2(_physical, &query);
            if (!maintenance->SwapchainMaintenance1) missing.Add("swapchainMaintenance1 feature");
        }
        if (missing.Count != 0)
            throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_UNSUPPORTED", $"The selected device lacks {string.Join(", ", missing)}." + (AndroidHost.IsCurrent ? "" : " Use WindowPresentPath.SeparateDevice."));
        maintenance->PNext = create.PNext;
        create.PNext = maintenance;
        _rendererPresentMaintenance = swapchainMaintenance;
        return ["VK_KHR_swapchain", swapchainMaintenance];
    }

    /// <summary>The renderer's device, as the same-device window presenter borrows it (never destroyed by the presenter).</summary>
    internal RendererPresentContext RendererPresentContext()
    {
        Own();
        if (_windowPresentPath == WindowPresentPath.SeparateDevice) throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_REQUIRED");
        if (_sharedSlots.Count != (_sharedPlainSlots ? _plainSlotCount : 3)) throw new RenderContractException("GPU_SHARED_NOT_CONNECTED");
        return new(_vk, _instance, _physical, _device, _queue, DeviceInfo.QueueFamily, _rendererPresentMaintenance,
            _sharedSlots.Select(s => (s.Image, s.Ready, s.Released)).ToArray());
    }

    // Slots of a same-device connection are plain images and semaphores of this device: no queue family transfer.
    private bool _sharedPlainSlots, _sharedDxgiSlots;
    private uint SlotAcquireFamily => _sharedPlainSlots ? SharedGpuNative.IgnoredFamily : SharedGpuNative.ExternalFamily;
    private uint SlotOwnerFamily => _sharedPlainSlots ? SharedGpuNative.IgnoredFamily : DeviceInfo.QueueFamily;
}

/// <summary>The renderer's Vulkan objects lent to a same-device window presenter, and its slots.</summary>
internal sealed record RendererPresentContext(Vk Vk, Instance Instance, PhysicalDevice Physical, Device Device, Queue Queue,
    uint Family, string SwapchainMaintenance, (Image Image, VkSemaphore Ready, VkSemaphore Released)[] Slots);
