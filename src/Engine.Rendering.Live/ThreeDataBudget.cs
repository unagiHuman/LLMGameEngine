using System.Globalization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

internal static class ThreeDataBudget
{
    // A second input-sized slice leaves room for computed buffers and images.
    // The Forward runtime still checks actual GPU and staging allocations independently.
    internal static long StorageBytes(RenderBudgetPolicy policy) =>
        Math.Min(policy.NativeBytes, Math.Max(ColorPipelineBuilder.DefaultStorageBufferBudget, 2 * policy.InputBytes));

    internal static RenderBudgetPolicy? Resolve(ShaderCookCacheBudget cook, string scene)
    {
        const long mib = 1L << 20;
        string setting = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(scene)!)!, "skeleton-three-data-budget.txt");
        if (!cook.HasThreeDevice && !File.Exists(setting)) return null;
        ulong available = cook.ThreeAvailableBytes;
        long limit = (long)Math.Min(512UL << 20, available / 16);
        long input = Math.Min(256L << 20, limit / 2);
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
        if (input < 1) return null;
        // A live replacement accounts for both owners and for upload staging before
        // adoption. Keep that working set inside a quarter of the available heap.
        return new RenderBudgetPolicy(nativeBytes: (long)Math.Min(2048UL << 20, available / 4), inputBytes: input);
    }
}
