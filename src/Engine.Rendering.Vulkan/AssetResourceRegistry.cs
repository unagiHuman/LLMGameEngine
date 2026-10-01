using Engine.Rendering;
namespace Engine.Rendering.Vulkan;

/// <summary>Renderer-owner ledger of actual native asset handles. It is never part of persisted game state.</summary>
public sealed class AssetResourceRegistry
{
    private readonly Dictionary<string,ForwardAssetResource> _active=new(StringComparer.Ordinal);
    private readonly List<ForwardAssetRetirement> _retired=[];
    internal void Set(ForwardAssetResource resource)
    {
        string key=resource.Kind+"/"+resource.StableId;if(!_active.ContainsKey(key)&&_active.Count>=257)throw new RenderContractException("RELOAD_REGISTRY_CAPACITY");_active[key]=Copy(resource);
    }
    internal ForwardAssetResource? Get(string kind,string id)=>_active.TryGetValue(kind+"/"+id,out var result)?Copy(result):null;
    internal void MarkUsed(long serial){foreach(string key in _active.Keys.ToArray())_active[key]=_active[key] with{LastUseSerial=serial};}
    internal void Retire(ForwardAssetResource old,long completed,ulong fence,int result)
    {
        if(completed<old.LastUseSerial||result!=0)throw new RenderContractException("RELOAD_RETIREMENT_FENCE");if(_retired.Count>=512)throw new RenderContractException("RELOAD_HISTORY_CAPACITY");_retired.Add(new(old.StableId,old.Kind,old.ContentSha256,old.Handles.ToArray(),old.LastUseSerial,completed,fence,result,true));
    }
    public ForwardAssetResource[] Active()=>_active.Values.OrderBy(a=>a.Kind,StringComparer.Ordinal).ThenBy(a=>a.StableId,StringComparer.Ordinal).Select(Copy).ToArray();
    public ForwardAssetRetirement[] Retired()=>_retired.Select(r=>r with{Handles=r.Handles.ToArray()}).ToArray();
    internal int RetirementCount=>_retired.Count;
    internal void ClearActive()=>_active.Clear();
    private static ForwardAssetResource Copy(ForwardAssetResource value)=>value with{Handles=value.Handles.ToArray()};
}
