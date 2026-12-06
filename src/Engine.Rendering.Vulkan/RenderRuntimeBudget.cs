using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>論理量、native確保、CPU staging、同じprocess/device上の他ownerを別々に示す。</summary>
public sealed record RenderRuntimeBudgetInspection(long KnownLogicalPayloadBytes,long NativeAllocationBytes,
    long HostStagingBytes,long OtherOwnerNativeBytes,long ReservedInFlightBytes,long ReservedUploadBytes,
    long? ApplicationLimitBytes,long ApplicationCommittedBytes,string[] Warnings,string[] Exclusions)
{public long OtherOwnerHostStagingBytes {get;init;}}

internal static class RenderDeviceMemoryLedger
{
    internal static readonly object Sync=new();
    private static readonly Dictionary<string,Dictionary<Guid,long>> owners=new(StringComparer.Ordinal);
    private static readonly Dictionary<string,Dictionary<Guid,long>> hosts=new(StringComparer.Ordinal);
    internal static long Used(string device)=>owners.TryGetValue(device,out var values)?values.Values.Aggregate(0L,(a,b)=>checked(a+b)):0;
    internal static long HostUsed(string device)=>hosts.TryGetValue(device,out var values)?values.Values.Aggregate(0L,(a,b)=>checked(a+b)):0;
    internal static void AddHost(string device,Guid owner,long bytes)
    {
        if(!hosts.TryGetValue(device,out var values))hosts.Add(device,values=new());
        long next=checked(values.GetValueOrDefault(owner)+bytes);
        if(next<0)throw new RenderContractException("DEVICE_BUDGET_ACCOUNTING");
        if(next==0){values.Remove(owner);if(values.Count==0)hosts.Remove(device);}else values[owner]=next;
    }
    internal static void Add(string device,Guid owner,long bytes)
    {
        if(!owners.TryGetValue(device,out var values))owners.Add(device,values=new());
        long next=checked(values.GetValueOrDefault(owner)+bytes);
        if(next<0)throw new RenderContractException("DEVICE_BUDGET_ACCOUNTING");
        if(next==0){values.Remove(owner);if(values.Count==0)owners.Remove(device);}else values[owner]=next;
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly Guid _budgetOwner=Guid.NewGuid();
    private readonly Dictionary<ulong,long> _budgetAllocations=new();
    private long _hostStagingBytes;
    private RenderBudgetPolicy? ActiveDeviceBudget=>_pipelinePaths?.ColorPipeline is {ResourceProfile:RenderResourceProfile.DeviceBudget} plan?plan.BudgetPolicy:null;
    private long EffectiveStorageBudget(ColorPipelinePlan plan)
    {
        // At larger window sizes the default storage slice follows the declared native budget.
        // Explicit storage limits and the serialized declaration are kept as authored.
        if (!_windowPresentationExtent || IsDeferred || plan.ResourceProfile != RenderResourceProfile.DeviceBudget ||
            plan.StorageBufferBudget != ColorPipelineBuilder.DefaultStorageBufferBudget ||
            _pipelineSettings is not { } settings || settings.OutputWidth <= 1920 && settings.OutputHeight <= 1080)
            return plan.StorageBufferBudget;
        var policy = plan.BudgetPolicy;
        return Math.Max(0, policy.NativeBytes - policy.ReservedInFlightBytes - policy.ReservedUploadBytes);
    }
    private void ValidateInitialDeviceBudget(ColorPipelinePlan? plan)
    {
        if(plan?.ResourceProfile!=RenderResourceProfile.DeviceBudget)return;
        var inspection=plan.InspectResourceBudget((int)_renderWidth,(int)_renderHeight,(int)DepthBytes,_materialProgramLibrary);
        long storageBudget = EffectiveStorageBudget(plan);
        var rejected = inspection.Budgets.Select(b => b.Id is ColorPipelinePlan.DeclaredStorageBudgetId or ColorPipelinePlan.GeometryStorageBudgetId
            ? b with { LimitBytes = storageBudget } : b).Where(b => !b.IsWithinLimit).ToArray();
        if(rejected.Length != 0)throw new RenderContractException("DEVICE_BUDGET_LOGICAL",
            string.Join("; ",rejected.Select(b=>$"{b.Id}: 必要量={b.UsedBytes} byte、予算={b.LimitBytes} byte")));
    }
    public RenderRuntimeBudgetInspection InspectResourceBudget()
    {
        Own();var plan=_pipelinePaths?.ColorPipeline;var policy=ActiveDeviceBudget;
        long logical=plan?.InspectResourceBudget((int)_renderWidth,(int)_renderHeight,(int)DepthBytes,_materialProgramLibrary).KnownLogicalPayloadBytes??0;
        long all,allHost;lock(RenderDeviceMemoryLedger.Sync){all=RenderDeviceMemoryLedger.Used(_memoryDeviceKey);allHost=RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey);}
        long host=_hostStagingBytes;
        long committed=checked(all+allHost+(policy?.ReservedInFlightBytes??0)+Math.Max(0,(policy?.ReservedUploadBytes??0)-host));
        return new(logical,_allocation,host,all-_allocation,policy?.ReservedInFlightBytes??0,policy?.ReservedUploadBytes??0,
            policy?.NativeBytes,committed,plan?.InspectScaleWarnings()??[],
            ["driver内部、pipeline/descriptor poolの非公開確保、他processの実allocationはnative集計外。heap budgetで別に検査する。",
             "論理payloadはnative確保の内訳。両者を加算しない。host stagingとnative upload bufferは異なる実体。",
             "他ownerは同一processのForwardRenderer。候補、旧owner、退役待ち、in-flight専用bufferを実寿命で数える。"]){OtherOwnerHostStagingBytes=allHost-host};
    }
    private void BudgetHostStagingDelta(long delta)
    {
        lock(RenderDeviceMemoryLedger.Sync)
        {
            long next=checked(_hostStagingBytes+delta);if(next<0)throw new RenderContractException("DEVICE_BUDGET_ACCOUNTING");
            if(delta>0&&ActiveDeviceBudget is {} policy)
            {
                long total=checked(RenderDeviceMemoryLedger.Used(_memoryDeviceKey)+RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey)+delta+policy.ReservedInFlightBytes+Math.Max(0,policy.ReservedUploadBytes-next));
                if(total>policy.NativeBytes)throw new RenderContractException("DEVICE_BUDGET_HOST_STAGING", $"必要量={total} byte、native予算={policy.NativeBytes} byte（旧owner・候補・stagingを含む）");
            }
            RenderDeviceMemoryLedger.AddHost(_memoryDeviceKey,_budgetOwner,delta);_hostStagingBytes=next;
        }
    }
    private Result AllocateBudgetMemory(Device device,in MemoryAllocateInfo info,AllocationCallbacks* callbacks,out DeviceMemory memory,bool checkHeap=false)
    {
        long bytes=checked((long)info.AllocationSize);var policy=ActiveDeviceBudget;
        lock(RenderDeviceMemoryLedger.Sync)
        {
            if(policy is not null)
            {
                long next=checked(RenderDeviceMemoryLedger.Used(_memoryDeviceKey)+bytes+RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey)+policy.ReservedInFlightBytes+Math.Max(0,policy.ReservedUploadBytes-_hostStagingBytes));
                if(next>policy.NativeBytes)throw new RenderContractException("DEVICE_BUDGET_MEMORY", _windowPresentationExtent
                    ? $"required {bytes} bytes; remaining {Math.Max(0, policy.NativeBytes - (next - bytes))} bytes; total {next} bytes (active and candidate owners included)."
                    : $"必要量={next} byte、native予算={policy.NativeBytes} byte（旧owner・候補・stagingを含む）");
            }
            if(policy is not null || checkHeap || _windowPresentationExtent)
            {
                _vk.GetPhysicalDeviceMemoryProperties(_physical,out var properties);
                uint heapIndex=properties.MemoryTypes[(int)info.MemoryTypeIndex].HeapIndex;
                var heap=QueryDeviceMemory().Heaps.Single(h=>h.Index==heapIndex);
                ulong available=heap.Budget is {} budget?Math.Min(heap.Size,budget)-Math.Min(heap.ProcessUsage??0,Math.Min(heap.Size,budget)):heap.Size;
                if(info.AllocationSize>available)throw new RenderContractException("DEVICE_BUDGET_HEAP", $"必要量={info.AllocationSize} byte、heap利用可能量={available} byte");
                if((ulong)_budgetAllocations.Count>=_deviceLimits.MaxMemoryAllocationCount)throw new RenderContractException("DEVICE_MEMORY_ALLOCATION_COUNT", $"必要件数={_budgetAllocations.Count+1}、device上限={_deviceLimits.MaxMemoryAllocationCount}");
            }
            Result result=_vk.AllocateMemory(device,in info,callbacks,out memory);
            if(result==Result.Success){_budgetAllocations.Add(memory.Handle,bytes);RenderDeviceMemoryLedger.Add(_memoryDeviceKey,_budgetOwner,bytes);}
            return result;
        }
    }
    private void FreeBudgetMemory(Device device,DeviceMemory memory,AllocationCallbacks* callbacks)
    {
        _vk.FreeMemory(device,memory,callbacks);
        lock(RenderDeviceMemoryLedger.Sync)
            if(_budgetAllocations.Remove(memory.Handle,out long bytes))RenderDeviceMemoryLedger.Add(_memoryDeviceKey,_budgetOwner,-bytes);
    }
}
