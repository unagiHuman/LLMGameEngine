using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>論理量、native確保、CPU staging、同じprocess/device上の他ownerを別々に示す。</summary>
public sealed record RenderRuntimeBudgetInspection(long KnownLogicalPayloadBytes,long NativeAllocationBytes,
    long HostStagingBytes,long OtherOwnerNativeBytes,long ReservedInFlightBytes,long ReservedUploadBytes,
    long? ApplicationLimitBytes,long ApplicationCommittedBytes,string[] Warnings,string[] Exclusions)
{
    public long OtherOwnerHostStagingBytes { get; init; }
    public long PeakApplicationCommittedBytes { get; init; }
    public RenderMemoryUsage[] NativeBreakdown { get; init; } = [];
    public RenderMemoryUsage[] OtherOwnerNativeBreakdown { get; init; } = [];
}

/// <summary>Explicit Vulkan memory bytes. Padding appears as its own row.</summary>
public sealed record RenderMemoryUsage(string Category, long Bytes);

internal enum RenderMemoryKind
{
    Other, AuthorTargets, AuthorTextures, GeometryAndInstances, EngineTargets,
    FrameCopies, Staging, Uniforms, Alignment
}

internal readonly record struct RenderMemoryAllocation(long Bytes, long Payload, RenderMemoryKind Kind);

internal static class RenderDeviceMemoryLedger
{
    internal static readonly object Sync=new();
    private sealed class Owner
    {
        internal long Total;
        internal readonly long[] Categories = new long[(int)RenderMemoryKind.Alignment + 1];
    }
    private static readonly Dictionary<string,Dictionary<Guid,Owner>> owners=new(StringComparer.Ordinal);
    private static readonly Dictionary<string,Dictionary<Guid,long>> hosts=new(StringComparer.Ordinal);
    internal static long Used(string device)=>owners.TryGetValue(device,out var values)?values.Values.Aggregate(0L,(a,b)=>checked(a+b.Total)):0;
    internal static long HostUsed(string device)=>hosts.TryGetValue(device,out var values)?values.Values.Aggregate(0L,(a,b)=>checked(a+b)):0;
    internal static bool HasOwner(string device, Guid owner) =>
        owners.TryGetValue(device, out var native) && native.ContainsKey(owner) ||
        hosts.TryGetValue(device, out var host) && host.ContainsKey(owner);
    internal static void AddHost(string device,Guid owner,long bytes)
    {
        if(!hosts.TryGetValue(device,out var values))hosts.Add(device,values=new());
        long next=checked(values.GetValueOrDefault(owner)+bytes);
        if(next<0)throw new RenderContractException("DEVICE_BUDGET_ACCOUNTING");
        if(next==0){values.Remove(owner);if(values.Count==0)hosts.Remove(device);}else values[owner]=next;
    }
    internal static void Add(string device, Guid owner, RenderMemoryAllocation allocation, bool remove = false)
    {
        if (!owners.TryGetValue(device, out var values)) owners.Add(device, values = new());
        if (!values.TryGetValue(owner, out var usage)) values.Add(owner, usage = new());
        int sign = remove ? -1 : 1;
        usage.Total = checked(usage.Total + sign * allocation.Bytes);
        usage.Categories[(int)allocation.Kind] += sign * allocation.Payload;
        usage.Categories[(int)RenderMemoryKind.Alignment] += sign * (allocation.Bytes - allocation.Payload);
        if (usage.Total < 0) throw new RenderContractException("DEVICE_BUDGET_ACCOUNTING");
        if (usage.Total != 0) return;
        values.Remove(owner);
        if (values.Count == 0) owners.Remove(device);
    }

    internal static RenderMemoryUsage[] Breakdown(string device, Guid owner, bool others)
    {
        if (!owners.TryGetValue(device, out var values)) return [];
        var totals = new long[(int)RenderMemoryKind.Alignment + 1];
        foreach (var (id, usage) in values)
        {
            if ((id != owner) != others) continue;
            for (int i = 0; i < totals.Length; i++) totals[i] += usage.Categories[i];
        }
        return totals.Select((bytes, kind) => new RenderMemoryUsage(((RenderMemoryKind)kind).ToString(), bytes))
            .Where(value => value.Bytes != 0).OrderByDescending(value => value.Bytes).ToArray();
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly Guid _budgetOwner=Guid.NewGuid();
    private readonly Dictionary<ulong,RenderMemoryAllocation> _budgetAllocations=new();
    private long _hostStagingBytes;
    private long _managedFrameScratchBytes;
    private long _peakApplicationCommittedBytes;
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
        plan.BudgetPolicy.ThreeCapabilities?.Require(_deviceLimits.ThreeProfile(Capabilities.MaxTextureAnisotropy), Capabilities.DeviceName);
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
        long all,allHost;
        RenderMemoryUsage[] own, others;
        lock (RenderDeviceMemoryLedger.Sync)
        {
            all = RenderDeviceMemoryLedger.Used(_memoryDeviceKey);
            allHost = RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey);
            own = RenderDeviceMemoryLedger.Breakdown(_memoryDeviceKey, _budgetOwner, others: false);
            others = RenderDeviceMemoryLedger.Breakdown(_memoryDeviceKey, _budgetOwner, others: true);
        }
        long host=_hostStagingBytes;
        long committed=checked(all+allHost+(policy?.ReservedInFlightBytes??0)+Math.Max(0,(policy?.ReservedUploadBytes??0)-host));
        return new(logical,_allocation,host,all-_allocation,policy?.ReservedInFlightBytes??0,policy?.ReservedUploadBytes??0,
            policy?.NativeBytes,committed,plan?.InspectScaleWarnings()??[],
            ["driver内部、pipeline/descriptor poolの非公開確保、他processの実allocationはnative集計外。heap budgetで別に検査する。",
             "論理payloadはnative確保の内訳。両者を加算しない。host stagingとnative upload bufferは異なる実体。",
             "他ownerは同一processのForwardRenderer。候補、旧owner、退役待ち、in-flight専用bufferを実寿命で数える。",
             "swapchain本体のdriver確保と共有imageのimportは集計外。共有imageの実体はproducerで一度だけ数える。"])
        {
            OtherOwnerHostStagingBytes = allHost - host,
            NativeBreakdown = own,
            OtherOwnerNativeBreakdown = others,
            PeakApplicationCommittedBytes = Math.Max(committed, _peakApplicationCommittedBytes)
        };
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
                _peakApplicationCommittedBytes = Math.Max(_peakApplicationCommittedBytes, total);
            }
            RenderDeviceMemoryLedger.AddHost(_memoryDeviceKey,_budgetOwner,delta);_hostStagingBytes=next;
        }
    }

    private void BudgetManagedFrameScratchDelta(long delta)
    {
        BudgetHostStagingDelta(delta);
        _managedFrameScratchBytes += delta;
    }

    private void RetireManagedFrameScratch()
    {
        _instanceBytes = _uiBytes = _pipelineUiBytes = _overlayBytes = [];
#if SHADER_DEVELOPMENT_WORKER
        _developmentAttributePackingOrder = [];
#endif
        if (_managedFrameScratchBytes == 0) return;
        BudgetHostStagingDelta(-_managedFrameScratchBytes);
        _managedFrameScratchBytes = 0;
    }
    private Result AllocateBudgetMemory(Device device,in MemoryAllocateInfo info,AllocationCallbacks* callbacks,out DeviceMemory memory,
        bool checkHeap=false, RenderMemoryKind kind=RenderMemoryKind.Other, ulong? payload=null)
    {
        long bytes=checked((long)info.AllocationSize);var policy=ActiveDeviceBudget;
        lock(RenderDeviceMemoryLedger.Sync)
        {
            long committed = 0;
            if(policy is not null)
            {
                long next=checked(RenderDeviceMemoryLedger.Used(_memoryDeviceKey)+bytes+RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey)+policy.ReservedInFlightBytes+Math.Max(0,policy.ReservedUploadBytes-_hostStagingBytes));
                if (next > policy.NativeBytes)
                {
                    var detail = _windowPresentationExtent
                        ? $"required {bytes} bytes; remaining {Math.Max(0, policy.NativeBytes - (next - bytes))} bytes; total {next} bytes (active and candidate owners included)."
                        : $"必要量={next} byte、native予算={policy.NativeBytes} byte（旧owner・候補・stagingを含む）";
                    string Describe(bool others) => string.Join(", ", RenderDeviceMemoryLedger.Breakdown(_memoryDeviceKey, _budgetOwner, others)
                        .Select(value => $"{value.Category}={value.Bytes}"));
                    long otherHost = RenderDeviceMemoryLedger.HostUsed(_memoryDeviceKey) - _hostStagingBytes;
                    throw new RenderContractException("DEVICE_BUDGET_MEMORY",
                        $"{detail} Allocation owner [{Describe(false)}, Host={_hostStagingBytes}]; other owners [{Describe(true)}, Host={otherHost}]; requested {kind}={bytes} byte.");
                }
                committed = next;
            }
            ulong? availableBytes = null;
            if(policy is not null || checkHeap || _windowPresentationExtent)
            {
                _vk.GetPhysicalDeviceMemoryProperties(_physical,out var properties);
                uint heapIndex=properties.MemoryTypes[(int)info.MemoryTypeIndex].HeapIndex;
                var heap=QueryDeviceMemory().Heaps.Single(h=>h.Index==heapIndex);
                ulong available=heap.Budget is {} budget?Math.Min(heap.Size,budget)-Math.Min(heap.ProcessUsage??0,Math.Min(heap.Size,budget)):heap.Size;
                availableBytes = available;
                if(info.AllocationSize>available)throw new RenderContractException("DEVICE_BUDGET_HEAP", $"資源={kind}、必要量={info.AllocationSize} byte、heap[{heapIndex}]利用可能量={available} byte");
                int allocations = _budgetAllocations.Count + (_developmentDonor?._budgetAllocations.Count ?? 0);
                if((ulong)allocations>=_deviceLimits.MaxMemoryAllocationCount)throw new RenderContractException("DEVICE_MEMORY_ALLOCATION_COUNT", $"必要件数={allocations+1}、device上限={_deviceLimits.MaxMemoryAllocationCount}");
            }
            Result result = AllocateOnDevice(device, in info, callbacks, out memory, availableBytes, kind);
            if (result == Result.Success)
            {
                var allocation = new RenderMemoryAllocation(bytes, (long)Math.Min(info.AllocationSize, payload ?? info.AllocationSize), kind);
                _budgetAllocations.Add(memory.Handle, allocation);
                RenderDeviceMemoryLedger.Add(_memoryDeviceKey, _budgetOwner, allocation);
                _peakApplicationCommittedBytes = Math.Max(_peakApplicationCommittedBytes, committed);
            }
            return result;
        }
    }
    // A budget query is a snapshot. The driver can still reject the request. Never register
    // the candidate or retain an undefined output handle after a failed allocation.
    private Result AllocateOnDevice(Device device, in MemoryAllocateInfo info, AllocationCallbacks* callbacks,
        out DeviceMemory memory, ulong? availableBytes, RenderMemoryKind kind)
    {
        Result result = _vk.AllocateMemory(device, in info, callbacks, out memory);
        if (result == Result.Success) return result;
        memory = default;
        if (availableBytes is { } remaining && result is Result.ErrorOutOfDeviceMemory or Result.ErrorOutOfHostMemory)
            throw new RenderContractException(result == Result.ErrorOutOfDeviceMemory ? "DEVICE_BUDGET_HEAP" : "DEVICE_BUDGET_MEMORY",
                $"vkAllocateMemory: {result}; resource={kind}, requested={info.AllocationSize} bytes, selected heap available={remaining} bytes.");
        return result;
    }

    private void FreeBudgetMemory(Device device,DeviceMemory memory,AllocationCallbacks* callbacks)
    {
        _vk.FreeMemory(device,memory,callbacks);
        lock(RenderDeviceMemoryLedger.Sync)
            if (_budgetAllocations.Remove(memory.Handle, out var allocation))
                RenderDeviceMemoryLedger.Add(_memoryDeviceKey, _budgetOwner, allocation, remove: true);
    }

#if SHADER_DEVELOPMENT_WORKER
    private void ValidateRetiredMemoryLedger()
    {
        lock (RenderDeviceMemoryLedger.Sync)
            if (_budgetAllocations.Count != 0 || _hostStagingBytes != 0 || RenderDeviceMemoryLedger.HasOwner(_memoryDeviceKey, _budgetOwner))
                throw new RenderContractException("DEVICE_BUDGET_ACCOUNTING",
                    $"The retired renderer still owns {_budgetAllocations.Count} native allocations or {_hostStagingBytes} host staging bytes.");
    }
#endif

    private static ulong? ImagePayloadBytes(uint width, uint height, Format format, uint mips, uint layers, SampleCountFlags samples)
    {
        var (block, stride) = format switch
        {
            Format.R8Unorm => (1u, 1u),
            Format.R16Sfloat or Format.D16Unorm => (1u, 2u),
            Format.R32Sfloat or Format.R32Uint or Format.D32Sfloat or Format.D24UnormS8Uint or
                Format.R8G8B8A8Unorm or Format.R8G8B8A8Srgb or Format.B8G8R8A8Unorm => (1u, 4u),
            Format.R32G32Sfloat or Format.R16G16B16A16Sfloat => (1u, 8u),
            Format.R32G32B32A32Sfloat => (1u, 16u),
            Format.BC1RgbUnormBlock or Format.BC1RgbSrgbBlock or Format.BC1RgbaUnormBlock or
                Format.BC1RgbaSrgbBlock or Format.BC4UnormBlock => (4u, 8u),
            Format.BC3UnormBlock or Format.BC3SrgbBlock or Format.BC5UnormBlock or
                Format.BC7UnormBlock or Format.BC7SrgbBlock => (4u, 16u),
            _ => (0u, 0u)
        };
        if (block == 0) return null;
        ulong bytes = 0;
        for (uint level = 0; level < mips; level++)
        {
            bytes += ((ulong)width + block - 1) / block * (((ulong)height + block - 1) / block) * stride;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        return bytes * layers * (uint)samples;
    }
}
