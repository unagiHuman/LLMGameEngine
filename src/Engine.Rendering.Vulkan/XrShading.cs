using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

internal readonly record struct XrShading(int Level, Extent2D Tile, Image Density, Extent2D Capacity)
{
    internal byte Kind => Density.Handle != 0 ? (byte)2 : Tile.Width != 0 ? (byte)1 : (byte)0;
}

public sealed unsafe partial class ForwardRenderer
{
    internal Extent2D XrRateTile { get; private set; }
    internal bool XrDensityEnabled { get; private set; }
    internal double XrGpuMs => _frameRecorder?.XrGpuMs ?? 0;

    // The attachment uses the 1x1 and 2x2 rates, single sample. Check both before device creation.
    private bool SupportsXrRates()
    {
        var get = (delegate* unmanaged<PhysicalDevice, uint*, PhysicalDeviceFragmentShadingRateKHR*, Result>)
            (nint)_vk.GetInstanceProcAddr(_instance, "vkGetPhysicalDeviceFragmentShadingRatesKHR");
        if (get == null) return false;
        uint count = 0;
        if (get(_physical, &count, null) != Result.Success || count == 0) return false;
        var rates = new PhysicalDeviceFragmentShadingRateKHR[count];
        for (int i = 0; i < rates.Length; ++i) rates[i].SType = StructureType.PhysicalDeviceFragmentShadingRateKhr;
        fixed (PhysicalDeviceFragmentShadingRateKHR* p = rates)
            if (get(_physical, &count, p) != Result.Success) return false;
        bool Rate(uint size) => rates.Any(r => r.FragmentSize.Width == size && r.FragmentSize.Height == size &&
            (r.SampleCounts & SampleCountFlags.Count1Bit) != 0);
        _vk.GetPhysicalDeviceFormatProperties(_physical, Format.R8Uint, out var format);
        const FormatFeatureFlags needed = FormatFeatureFlags.FragmentShadingRateAttachmentBitKhr | FormatFeatureFlags.TransferDstBit;
        if ((format.OptimalTilingFeatures & needed) != needed || !Rate(1) || !Rate(2)) return false;
        var limits = new PhysicalDeviceFragmentShadingRatePropertiesKHR { SType = StructureType.PhysicalDeviceFragmentShadingRatePropertiesKhr };
        var props = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &limits };
        _vk.GetPhysicalDeviceProperties2(_physical, &props);
        var min = limits.MinFragmentShadingRateAttachmentTexelSize;
        var max = limits.MaxFragmentShadingRateAttachmentTexelSize;
        uint size = Math.Max(min.Width, min.Height);
        if (size == 0 || size > Math.Min(max.Width, max.Height)) return false;
        XrRateTile = new(size, size);
        return true;
    }
}
