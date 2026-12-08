using System.Globalization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>明示Cook cache予算。上限到達時はcacheを退役し、返却済み製品の所有は維持する。</summary>
public sealed record ShaderCookCacheBudget
{
    public int FileBytes {get;}
    public long EntryBytes {get;}
    public long MemoryBytes {get;}
    public long PersistentBytes {get;}
    public int MemoryEntries {get;}
    public int PersistentEntries {get;}
    public static ShaderCookCacheBudget Compatibility {get;}=new(1048576,32L<<20,64L<<20,256L<<20,32,256);
    internal bool IsThreeScene { get; init; }
    internal bool HasThreeDevice { get; init; }
    internal string? ThreeDeviceSummary { get; init; }
    internal ulong ThreeAvailableBytes { get; init; }

    /// <summary>Select a bounded Cook budget for a game-three scene from the default Forward Vulkan adapter.</summary>
    public static ShaderCookCacheBudget ForThreeScene()
    {
        const int mib = 1024 * 1024;
        var adapter = ForwardRenderer.ProbeForwardCookMemory();
        if (adapter is null)
        {
            return Compatibility with
            {
                IsThreeScene = true,
                ThreeDeviceSummary = "Vulkan Forward hardware unavailable; using the compatibility budget."
            };
        }

        ulong available = 0;
        foreach (var heap in adapter.Value.Memory.Heaps.Where(heap => heap.DeviceLocal))
        {
            ulong limit = Math.Min(heap.Size, heap.Budget ?? heap.Size);
            available = Math.Max(available, limit - Math.Min(heap.ProcessUsage ?? 0, limit));
        }

        // Reserve the rest for rendering, reload overlap, and other processes. Charge
        // two MiB per entry for the count limit; the byte limit also covers larger entries.
        long memory = (long)Math.Min(512UL * mib, available / 16);
        if (memory < mib)
            throw new RenderContractException("DEVICE_BUDGET_NO_HEADROOM",
                $"Three shader Cook on {adapter.Value.Name}: {available} device-local bytes available; at least {16L * mib} required.");
        int file = (int)Math.Min(2 * mib, memory / 32);
        int entries = (int)Math.Max(1, memory / (2 * mib));
        return new(file, Math.Min(32L * mib, memory), memory, Compatibility.PersistentBytes,
            entries, Compatibility.PersistentEntries)
        {
            IsThreeScene = true,
            HasThreeDevice = true,
            ThreeAvailableBytes = available,
            ThreeDeviceSummary = $"{adapter.Value.Name}: {available} device-local bytes available " +
                $"({(adapter.Value.Memory.HasMemoryBudget ? "VK_EXT_memory_budget" : "heap size")})."
        };
    }

    public ShaderCookCacheBudget(int fileBytes,long entryBytes,long memoryBytes,long persistentBytes,int memoryEntries,int persistentEntries)
    {
        if(fileBytes<20||entryBytes<fileBytes||memoryBytes<entryBytes||persistentBytes<65536||entryBytes>persistentBytes-65536||memoryEntries<1||persistentEntries<1||persistentEntries==int.MaxValue)
            throw new RenderContractException("AUTHORING_CACHE_BUDGET_POLICY");
        FileBytes=fileBytes;EntryBytes=entryBytes;MemoryBytes=memoryBytes;PersistentBytes=persistentBytes;MemoryEntries=memoryEntries;PersistentEntries=persistentEntries;
    }
    internal string Identity=>string.Join("-",new long[]{FileBytes,EntryBytes,MemoryBytes,PersistentBytes,MemoryEntries,PersistentEntries}.Select(v=>v.ToString(CultureInfo.InvariantCulture)));
}
