using System.Globalization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

internal static class ThreeDataBudget
{
    // GPU allocations, staging and owner overlap are checked independently at runtime.
    internal static long StorageBytes(RenderBudgetPolicy policy) => policy.NativeBytes;

    internal static RenderBudgetPolicy? Resolve(ShaderCookCacheBudget cook, string scene)
    {
        const long mib = 1L << 20;
        string setting = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(scene)!)!, "skeleton-three-data-budget.txt");
        if (!cook.HasThreeDevice && !File.Exists(setting)) return null;
        ulong available = cook.ThreeAvailableBytes;
        long limit = cook.HasThreeDevice ? cook.MemoryBytes : 0;
        long input = limit;
        if (File.Exists(setting))
        {
            var file = new FileInfo(setting);
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("GAME_PRODUCT_SOURCE_LINK: skeleton-three-data-budget.txt");
            if (file.Length > 32 ||
                !long.TryParse(File.ReadAllText(setting).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long requestedMiB) ||
                requestedMiB < 1 || requestedMiB > limit / mib)
                throw new RenderContractException("THREE_DATA_BUDGET",
                    $"Set skeleton-three-data-budget.txt to whole MiB in 1..{limit / mib}; available device-local bytes={available}. " +
                    "Remove the file to select the automatic policy.");
            input = requestedMiB * mib;
        }
        return new RenderBudgetPolicy(nativeBytes: limit, inputBytes: input)
        {
            ThreeCapabilities = cook.ThreeLimits?.ThreeProfile(cook.ThreeAnisotropy)
        };
    }
}
