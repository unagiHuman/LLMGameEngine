using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>公開constに依存せず、選択済み実deviceと現在の所有量、互換予算を取得する。</summary>
public sealed record RenderBudgetSupport(RenderDeviceLimits DeviceLimits, RenderDeviceMemory Memory,
    RenderRuntimeBudgetInspection Ownership, RenderBudgetPolicy Compatibility)
{
    public static RenderBudgetSupport Query(ForwardRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return new(renderer.Capabilities.Limits ?? throw new RenderContractException("DEVICE_LIMITS_UNAVAILABLE"),
            renderer.QueryMemoryBudget(), renderer.InspectResourceBudget(), RenderBudgetPolicy.Compatibility);
    }
}
