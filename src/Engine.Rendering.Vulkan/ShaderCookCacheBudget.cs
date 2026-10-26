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
    public ShaderCookCacheBudget(int fileBytes,long entryBytes,long memoryBytes,long persistentBytes,int memoryEntries,int persistentEntries)
    {
        if(fileBytes<20||entryBytes<fileBytes||memoryBytes<entryBytes||persistentBytes<65536||entryBytes>persistentBytes-65536||memoryEntries<1||persistentEntries<1||persistentEntries==int.MaxValue)
            throw new RenderContractException("AUTHORING_CACHE_BUDGET_POLICY");
        FileBytes=fileBytes;EntryBytes=entryBytes;MemoryBytes=memoryBytes;PersistentBytes=persistentBytes;MemoryEntries=memoryEntries;PersistentEntries=persistentEntries;
    }
    internal string Identity=>string.Join("-",new long[]{FileBytes,EntryBytes,MemoryBytes,PersistentBytes,MemoryEntries,PersistentEntries}.Select(v=>v.ToString(CultureInfo.InvariantCulture)));
}
