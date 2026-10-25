using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

internal static class VulkanDeviceSelection
{
    // Dozenはdiscreteとして列挙される場合もある。実ドライバーを種別より先に優先する。
    internal static bool IsTranslationLayer(string name) =>
        name.Contains("Microsoft Direct3D12", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Dozen", StringComparison.OrdinalIgnoreCase);

    internal static int Rank(PhysicalDeviceType type, string name) =>
        (IsTranslationLayer(name) ? 0 : 2) + (type == PhysicalDeviceType.DiscreteGpu ? 1 : 0);
}
