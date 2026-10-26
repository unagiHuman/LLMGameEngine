using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>driverの不透明cacheに対する明示disk予算。device UUIDの照合は別に維持する。</summary>
public sealed record DriverPipelineCacheBudget
{
    public int EntryBytes {get;}
    public long RetainedBytes {get;}
    public int Entries {get;}
    public DriverPipelineCacheBudget(int entryBytes,long retainedBytes,int entries)
    {
        if(entryBytes<32||entryBytes>int.MaxValue-40||retainedBytes<entryBytes+40L||entries<1||entries==int.MaxValue)
            throw new RenderContractException("DRIVER_CACHE_BUDGET_POLICY");
        EntryBytes=entryBytes;RetainedBytes=retainedBytes;Entries=entries;
    }
}
