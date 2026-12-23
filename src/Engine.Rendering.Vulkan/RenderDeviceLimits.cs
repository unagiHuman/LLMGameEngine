using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public readonly record struct RenderLimit3(uint X,uint Y,uint Z);
/// <summary>通常descriptorの物理device取得値。update-after-bindの値ではない。</summary>
public sealed record RenderDeviceLimits
{
    public uint MaxPerStageDescriptorSamplers {get;init;}
    public uint MaxPerStageDescriptorUniformBuffers {get;init;}
    public uint MaxPerStageDescriptorStorageBuffers {get;init;}
    public uint MaxPerStageDescriptorSampledImages {get;init;}
    public uint MaxPerStageDescriptorStorageImages {get;init;}
    public uint MaxPerStageDescriptorInputAttachments {get;init;}
    public uint MaxPerStageResources {get;init;}
    public uint MaxDescriptorSetSamplers {get;init;}
    public uint MaxDescriptorSetUniformBuffers {get;init;}
    public uint MaxDescriptorSetStorageBuffers {get;init;}
    public uint MaxDescriptorSetSampledImages {get;init;}
    public uint MaxDescriptorSetStorageImages {get;init;}
    public uint MaxDescriptorSetInputAttachments {get;init;}
    public uint MaxDescriptorSetUniformBuffersDynamic {get;init;}
    public uint MaxDescriptorSetStorageBuffersDynamic {get;init;}
    public uint MaxBoundDescriptorSets {get;init;}
    public uint MaxUniformBufferRange {get;init;}
    public uint MaxStorageBufferRange {get;init;}
    public uint MaxPushConstantsSize {get;init;}
    public uint MaxImageDimension1D {get;init;}
    public uint MaxImageDimension2D {get;init;}
    public uint MaxImageDimension3D {get;init;}
    public uint MaxImageDimensionCube {get;init;}
    public uint MaxImageArrayLayers {get;init;}
    public uint MaxComputeWorkGroupInvocations {get;init;}
    public uint MaxComputeSharedMemorySize {get;init;}
    public uint MaxMemoryAllocationCount {get;init;}
    public uint MaxColorAttachments {get;init;}
    public uint MaxFragmentOutputAttachments {get;init;}
    public uint MaxFramebufferWidth {get;init;}
    public uint MaxFramebufferHeight {get;init;}
    public uint MaxFramebufferSamples { get; init; }
    internal uint ThreeScreenSamples { get; init; } = 1;
    public uint MaxVaryingVectors { get; init; }
    internal Engine.Three.ThreeCapabilityProfile ThreeProfile(int anisotropy) =>
        new(MaxImageDimension2D, MaxImageDimensionCube,
            Math.Min(MaxPerStageDescriptorSamplers, MaxPerStageDescriptorSampledImages),
            MaxVertexInputAttributes, MaxFramebufferSamples, MaxUniformBufferRange / 16, MaxVaryingVectors,
            anisotropy > 1 ? (uint)Math.Min(anisotropy, TextureSampler.MaximumAnisotropy) : 0)
        { ScreenSamples = ThreeScreenSamples };
    public uint MaxVertexInputAttributes {get;init;}
    public uint MaxVertexInputBindings {get;init;}
    public uint MaxVertexInputBindingStride {get;init;}
    public RenderLimit3 MaxComputeWorkGroupSize {get;init;}
    public RenderLimit3 MaxComputeWorkGroupCount {get;init;}
    internal static unsafe RenderDeviceLimits From(PhysicalDeviceLimits value) => new()
    {
        MaxPerStageDescriptorSamplers=value.MaxPerStageDescriptorSamplers,
        MaxPerStageDescriptorUniformBuffers=value.MaxPerStageDescriptorUniformBuffers,
        MaxPerStageDescriptorStorageBuffers=value.MaxPerStageDescriptorStorageBuffers,
        MaxPerStageDescriptorSampledImages=value.MaxPerStageDescriptorSampledImages,
        MaxPerStageDescriptorStorageImages=value.MaxPerStageDescriptorStorageImages,
        MaxPerStageDescriptorInputAttachments=value.MaxPerStageDescriptorInputAttachments,
        MaxPerStageResources=value.MaxPerStageResources,
        MaxDescriptorSetSamplers=value.MaxDescriptorSetSamplers,
        MaxDescriptorSetUniformBuffers=value.MaxDescriptorSetUniformBuffers,
        MaxDescriptorSetStorageBuffers=value.MaxDescriptorSetStorageBuffers,
        MaxDescriptorSetSampledImages=value.MaxDescriptorSetSampledImages,
        MaxDescriptorSetStorageImages=value.MaxDescriptorSetStorageImages,
        MaxDescriptorSetInputAttachments=value.MaxDescriptorSetInputAttachments,
        MaxDescriptorSetUniformBuffersDynamic=value.MaxDescriptorSetUniformBuffersDynamic,
        MaxDescriptorSetStorageBuffersDynamic=value.MaxDescriptorSetStorageBuffersDynamic,
        MaxBoundDescriptorSets=value.MaxBoundDescriptorSets,
        MaxUniformBufferRange=value.MaxUniformBufferRange,
        MaxStorageBufferRange=value.MaxStorageBufferRange,
        MaxPushConstantsSize=value.MaxPushConstantsSize,
        MaxImageDimension1D=value.MaxImageDimension1D,
        MaxImageDimension2D=value.MaxImageDimension2D,
        MaxImageDimension3D=value.MaxImageDimension3D,
        MaxImageDimensionCube=value.MaxImageDimensionCube,
        MaxImageArrayLayers=value.MaxImageArrayLayers,
        MaxComputeWorkGroupInvocations=value.MaxComputeWorkGroupInvocations,
        MaxComputeSharedMemorySize=value.MaxComputeSharedMemorySize,
        MaxMemoryAllocationCount=value.MaxMemoryAllocationCount,
        MaxColorAttachments=value.MaxColorAttachments,
        MaxFragmentOutputAttachments=value.MaxFragmentOutputAttachments,
        MaxFramebufferWidth=value.MaxFramebufferWidth,
        MaxFramebufferHeight=value.MaxFramebufferHeight,
        MaxFramebufferSamples=1u << System.Numerics.BitOperations.Log2((uint)(value.FramebufferColorSampleCounts & value.FramebufferDepthSampleCounts)),
        MaxVaryingVectors=Math.Min(value.MaxVertexOutputComponents, value.MaxFragmentInputComponents) / 4,
        MaxVertexInputAttributes=value.MaxVertexInputAttributes,
        MaxVertexInputBindings=value.MaxVertexInputBindings,
        MaxVertexInputBindingStride=value.MaxVertexInputBindingStride,
        MaxComputeWorkGroupSize=new(value.MaxComputeWorkGroupSize[0],value.MaxComputeWorkGroupSize[1],value.MaxComputeWorkGroupSize[2]),
        MaxComputeWorkGroupCount=new(value.MaxComputeWorkGroupCount[0],value.MaxComputeWorkGroupCount[1],value.MaxComputeWorkGroupCount[2])
    };
}
/// <summary>budgetとusageは取得時点の値。共有heapを専用VRAMとして扱わない。</summary>
public sealed record RenderMemoryHeap(uint Index,ulong Size,bool DeviceLocal,ulong? Budget,ulong? ProcessUsage);
public sealed class RenderDeviceMemory
{
    private readonly RenderMemoryHeap[] heaps;
    public bool HasMemoryBudget {get;}
    public RenderMemoryHeap[] Heaps => heaps.ToArray();
    internal RenderDeviceMemory(IEnumerable<RenderMemoryHeap> heaps,bool hasMemoryBudget)
    {this.heaps=heaps.ToArray();HasMemoryBudget=hasMemoryBudget;}
    /// <summary>暫定：device-local利用可能量の1/16、最大256MiB。代表Scene評価前の実験preset。</summary>
    public RenderBudgetPolicy CreateConservativeAutomaticPolicy(long inputBytes=RenderBudgetPolicy.DefaultInputBytes)
    {
        ulong available=heaps.Where(h=>h.DeviceLocal).Select(h=>Math.Min(h.Size,h.Budget??h.Size)-Math.Min(h.ProcessUsage??0,Math.Min(h.Size,h.Budget??h.Size))).DefaultIfEmpty(0UL).Min();
        long bytes=checked((long)Math.Min(256UL*1024*1024,available/16));
        if(bytes<1)throw new RenderContractException("DEVICE_BUDGET_NO_HEADROOM");
        return new(bytes,inputBytes);
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private RenderDeviceLimits _deviceLimits=null!;
    private bool _memoryBudgetSupported;
    private string _memoryDeviceKey="";
    private RenderDeviceMemory QueryDeviceMemory() => QueryDeviceMemory(_vk, _physical, _memoryBudgetSupported);

    private static RenderDeviceMemory QueryDeviceMemory(Vk vk, PhysicalDevice physical, bool memoryBudgetSupported)
    {
        var budget=new PhysicalDeviceMemoryBudgetPropertiesEXT{SType=StructureType.PhysicalDeviceMemoryBudgetPropertiesExt};
        var memory=new PhysicalDeviceMemoryProperties2{SType=StructureType.PhysicalDeviceMemoryProperties2,PNext=memoryBudgetSupported?&budget:null};
        vk.GetPhysicalDeviceMemoryProperties2(physical,&memory);
        var heaps=new RenderMemoryHeap[memory.MemoryProperties.MemoryHeapCount];
        for(uint i=0;i<heaps.Length;i++)
        {
            var heap=memory.MemoryProperties.MemoryHeaps[(int)i];
            heaps[i]=new(i,heap.Size,(heap.Flags&MemoryHeapFlags.DeviceLocalBit)!=0,
                memoryBudgetSupported?budget.HeapBudget[(int)i]:null,memoryBudgetSupported?budget.HeapUsage[(int)i]:null);
        }
        return new(heaps,memoryBudgetSupported);
    }
    public RenderDeviceMemory QueryMemoryBudget(){Own();return QueryDeviceMemory();}

    // Cook runs before Forward has a logical device. Use the same default Forward
    // adapter selection, without allocating render resources or creating a queue.
    internal static (string Name, RenderDeviceMemory Memory, RenderDeviceLimits Limits, int Anisotropy)? ProbeForwardCookMemory()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) return null;
        try
        {
            // macOS: Silk's own search does not know MoltenVK; use the renderer's loader.
            using var vk = OperatingSystem.IsMacOS() ? new Vk(new SystemVulkanContext()) : Vk.GetApi();
            uint required = Vk.MakeVersion(1, 1, 0);
            uint version = 0;
            if (vk.EnumerateInstanceVersion(ref version) != Result.Success || version < required) return null;
            var application = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = required };
            var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application };
            if (vk.CreateInstance(in create, null, out var instance) != Result.Success) return null;
            try
            {
                var selection = SelectPhysicalDevice(vk, instance, required, requestedIndex: null, pipeline: true,
                    fxaa: false, motion: false, surfaceData: false, outputBytes: 0, check: SharedGpuNative.Check);
                if (selection.Rank < 0) return null;
                var properties = selection.Properties;
                string name = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)properties.DeviceName) ?? "Vulkan";
                bool memoryBudgetSupported = SharedGpuNative.DeviceExtensions(vk, selection.Device).Contains("VK_EXT_memory_budget");
                vk.GetPhysicalDeviceFeatures(selection.Device, out var features);
                // Counts need not be contiguous. Check the images required by the
                // Forward framebuffer (including its diagnostic variant) at Cook.
                SampleCountFlags Supported(Format format, ImageUsageFlags usage) =>
                    vk.GetPhysicalDeviceImageFormatProperties(selection.Device, format, ImageType.Type2D,
                        ImageTiling.Optimal, usage, 0, out var image) == Result.Success ? image.SampleCounts : 0;
                var counts = properties.Limits.FramebufferColorSampleCounts & properties.Limits.FramebufferDepthSampleCounts
                    & Supported(Format.R32G32B32A32Sfloat, MultisampleColorUsage)
                    & Supported(Format.R32Uint, MultisampleGuideUsage)
                    & Supported(selection.Depth, MultisampleDepthUsage | ImageUsageFlags.TransientAttachmentBit);
                var limits = RenderDeviceLimits.From(properties.Limits) with
                {
                    ThreeScreenSamples = (counts & SampleCountFlags.Count4Bit) != 0 ? 4u :
                        (counts & SampleCountFlags.Count2Bit) != 0 ? 2u : 1u
                };
                return (name, QueryDeviceMemory(vk, selection.Device, memoryBudgetSupported), limits,
                    features.SamplerAnisotropy ? (int)properties.Limits.MaxSamplerAnisotropy : 1);
            }
            finally { vk.DestroyInstance(instance, null); }
        }
        catch (Exception error) when (error is NotSupportedException or DllNotFoundException or
            FileNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }
}
