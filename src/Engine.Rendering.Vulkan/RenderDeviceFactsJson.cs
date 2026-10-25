using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

internal static class RenderDeviceFactsJson
{
    internal static void Write(Utf8JsonWriter w,RenderDeviceLimits value)
    {
        w.WriteStartObject();
        w.WriteNumber("MaxPerStageDescriptorSamplers",value.MaxPerStageDescriptorSamplers);
        w.WriteNumber("MaxPerStageDescriptorUniformBuffers",value.MaxPerStageDescriptorUniformBuffers);
        w.WriteNumber("MaxPerStageDescriptorStorageBuffers",value.MaxPerStageDescriptorStorageBuffers);
        w.WriteNumber("MaxPerStageDescriptorSampledImages",value.MaxPerStageDescriptorSampledImages);
        w.WriteNumber("MaxPerStageDescriptorStorageImages",value.MaxPerStageDescriptorStorageImages);
        w.WriteNumber("MaxPerStageDescriptorInputAttachments",value.MaxPerStageDescriptorInputAttachments);
        w.WriteNumber("MaxPerStageResources",value.MaxPerStageResources);
        w.WriteNumber("MaxDescriptorSetSamplers",value.MaxDescriptorSetSamplers);
        w.WriteNumber("MaxDescriptorSetUniformBuffers",value.MaxDescriptorSetUniformBuffers);
        w.WriteNumber("MaxDescriptorSetStorageBuffers",value.MaxDescriptorSetStorageBuffers);
        w.WriteNumber("MaxDescriptorSetSampledImages",value.MaxDescriptorSetSampledImages);
        w.WriteNumber("MaxDescriptorSetStorageImages",value.MaxDescriptorSetStorageImages);
        w.WriteNumber("MaxDescriptorSetInputAttachments",value.MaxDescriptorSetInputAttachments);
        w.WriteNumber("MaxDescriptorSetUniformBuffersDynamic",value.MaxDescriptorSetUniformBuffersDynamic);
        w.WriteNumber("MaxDescriptorSetStorageBuffersDynamic",value.MaxDescriptorSetStorageBuffersDynamic);
        w.WriteNumber("MaxBoundDescriptorSets",value.MaxBoundDescriptorSets);
        w.WriteNumber("MaxUniformBufferRange",value.MaxUniformBufferRange);
        w.WriteNumber("MaxStorageBufferRange",value.MaxStorageBufferRange);
        w.WriteNumber("MaxPushConstantsSize",value.MaxPushConstantsSize);
        w.WriteNumber("MaxImageDimension1D",value.MaxImageDimension1D);
        w.WriteNumber("MaxImageDimension2D",value.MaxImageDimension2D);
        w.WriteNumber("MaxImageDimension3D",value.MaxImageDimension3D);
        w.WriteNumber("MaxImageDimensionCube",value.MaxImageDimensionCube);
        w.WriteNumber("MaxImageArrayLayers",value.MaxImageArrayLayers);
        w.WriteNumber("MaxComputeWorkGroupInvocations",value.MaxComputeWorkGroupInvocations);
        w.WriteNumber("MaxComputeSharedMemorySize",value.MaxComputeSharedMemorySize);
        w.WriteNumber("MaxMemoryAllocationCount",value.MaxMemoryAllocationCount);
        w.WriteNumber("MaxColorAttachments",value.MaxColorAttachments);
        w.WriteNumber("MaxFragmentOutputAttachments",value.MaxFragmentOutputAttachments);
        w.WriteNumber("MaxFramebufferWidth",value.MaxFramebufferWidth);
        w.WriteNumber("MaxFramebufferHeight",value.MaxFramebufferHeight);
        w.WriteNumber("MaxVertexInputAttributes",value.MaxVertexInputAttributes);
        w.WriteNumber("MaxVertexInputBindings",value.MaxVertexInputBindings);
        w.WriteNumber("MaxVertexInputBindingStride",value.MaxVertexInputBindingStride);
        Vector(w,"MaxComputeWorkGroupSize",value.MaxComputeWorkGroupSize);Vector(w,"MaxComputeWorkGroupCount",value.MaxComputeWorkGroupCount);w.WriteEndObject();
    }
    private static void Vector(Utf8JsonWriter w,string name,RenderLimit3 value){w.WriteStartArray(name);w.WriteNumberValue(value.X);w.WriteNumberValue(value.Y);w.WriteNumberValue(value.Z);w.WriteEndArray();}
    internal static RenderDeviceLimits Read(JsonElement value)
    {
        string[] keys=["MaxPerStageDescriptorSamplers","MaxPerStageDescriptorUniformBuffers","MaxPerStageDescriptorStorageBuffers","MaxPerStageDescriptorSampledImages","MaxPerStageDescriptorStorageImages","MaxPerStageDescriptorInputAttachments","MaxPerStageResources","MaxDescriptorSetSamplers","MaxDescriptorSetUniformBuffers","MaxDescriptorSetStorageBuffers","MaxDescriptorSetSampledImages","MaxDescriptorSetStorageImages","MaxDescriptorSetInputAttachments","MaxDescriptorSetUniformBuffersDynamic","MaxDescriptorSetStorageBuffersDynamic","MaxBoundDescriptorSets","MaxUniformBufferRange","MaxStorageBufferRange","MaxPushConstantsSize","MaxImageDimension1D","MaxImageDimension2D","MaxImageDimension3D","MaxImageDimensionCube","MaxImageArrayLayers","MaxComputeWorkGroupInvocations","MaxComputeSharedMemorySize","MaxMemoryAllocationCount","MaxColorAttachments","MaxFragmentOutputAttachments","MaxFramebufferWidth","MaxFramebufferHeight","MaxVertexInputAttributes","MaxVertexInputBindings","MaxVertexInputBindingStride","MaxComputeWorkGroupSize","MaxComputeWorkGroupCount"];
        if(value.ValueKind!=JsonValueKind.Object||value.EnumerateObject().Count()!=keys.Length||value.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=keys.Length||value.EnumerateObject().Any(p=>!keys.Contains(p.Name)))throw new RenderContractException("TARGET_DEVICE_LIMITS_JSON");
        return new()
        {
            MaxPerStageDescriptorSamplers=value.GetProperty("MaxPerStageDescriptorSamplers").GetUInt32(),
            MaxPerStageDescriptorUniformBuffers=value.GetProperty("MaxPerStageDescriptorUniformBuffers").GetUInt32(),
            MaxPerStageDescriptorStorageBuffers=value.GetProperty("MaxPerStageDescriptorStorageBuffers").GetUInt32(),
            MaxPerStageDescriptorSampledImages=value.GetProperty("MaxPerStageDescriptorSampledImages").GetUInt32(),
            MaxPerStageDescriptorStorageImages=value.GetProperty("MaxPerStageDescriptorStorageImages").GetUInt32(),
            MaxPerStageDescriptorInputAttachments=value.GetProperty("MaxPerStageDescriptorInputAttachments").GetUInt32(),
            MaxPerStageResources=value.GetProperty("MaxPerStageResources").GetUInt32(),
            MaxDescriptorSetSamplers=value.GetProperty("MaxDescriptorSetSamplers").GetUInt32(),
            MaxDescriptorSetUniformBuffers=value.GetProperty("MaxDescriptorSetUniformBuffers").GetUInt32(),
            MaxDescriptorSetStorageBuffers=value.GetProperty("MaxDescriptorSetStorageBuffers").GetUInt32(),
            MaxDescriptorSetSampledImages=value.GetProperty("MaxDescriptorSetSampledImages").GetUInt32(),
            MaxDescriptorSetStorageImages=value.GetProperty("MaxDescriptorSetStorageImages").GetUInt32(),
            MaxDescriptorSetInputAttachments=value.GetProperty("MaxDescriptorSetInputAttachments").GetUInt32(),
            MaxDescriptorSetUniformBuffersDynamic=value.GetProperty("MaxDescriptorSetUniformBuffersDynamic").GetUInt32(),
            MaxDescriptorSetStorageBuffersDynamic=value.GetProperty("MaxDescriptorSetStorageBuffersDynamic").GetUInt32(),
            MaxBoundDescriptorSets=value.GetProperty("MaxBoundDescriptorSets").GetUInt32(),
            MaxUniformBufferRange=value.GetProperty("MaxUniformBufferRange").GetUInt32(),
            MaxStorageBufferRange=value.GetProperty("MaxStorageBufferRange").GetUInt32(),
            MaxPushConstantsSize=value.GetProperty("MaxPushConstantsSize").GetUInt32(),
            MaxImageDimension1D=value.GetProperty("MaxImageDimension1D").GetUInt32(),
            MaxImageDimension2D=value.GetProperty("MaxImageDimension2D").GetUInt32(),
            MaxImageDimension3D=value.GetProperty("MaxImageDimension3D").GetUInt32(),
            MaxImageDimensionCube=value.GetProperty("MaxImageDimensionCube").GetUInt32(),
            MaxImageArrayLayers=value.GetProperty("MaxImageArrayLayers").GetUInt32(),
            MaxComputeWorkGroupInvocations=value.GetProperty("MaxComputeWorkGroupInvocations").GetUInt32(),
            MaxComputeSharedMemorySize=value.GetProperty("MaxComputeSharedMemorySize").GetUInt32(),
            MaxMemoryAllocationCount=value.GetProperty("MaxMemoryAllocationCount").GetUInt32(),
            MaxColorAttachments=value.GetProperty("MaxColorAttachments").GetUInt32(),
            MaxFragmentOutputAttachments=value.GetProperty("MaxFragmentOutputAttachments").GetUInt32(),
            MaxFramebufferWidth=value.GetProperty("MaxFramebufferWidth").GetUInt32(),
            MaxFramebufferHeight=value.GetProperty("MaxFramebufferHeight").GetUInt32(),
            MaxVertexInputAttributes=value.GetProperty("MaxVertexInputAttributes").GetUInt32(),
            MaxVertexInputBindings=value.GetProperty("MaxVertexInputBindings").GetUInt32(),
            MaxVertexInputBindingStride=value.GetProperty("MaxVertexInputBindingStride").GetUInt32(),
            MaxComputeWorkGroupSize=Vector(value.GetProperty("MaxComputeWorkGroupSize")),MaxComputeWorkGroupCount=Vector(value.GetProperty("MaxComputeWorkGroupCount"))
        };
    }
    private static RenderLimit3 Vector(JsonElement value){if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()!=3)throw new RenderContractException("TARGET_DEVICE_LIMITS_JSON");return new(value[0].GetUInt32(),value[1].GetUInt32(),value[2].GetUInt32());}
    internal static void Write(Utf8JsonWriter w,RenderDeviceMemory memory)
    {
        w.WriteStartObject();w.WriteBoolean("hasMemoryBudget",memory.HasMemoryBudget);w.WriteStartArray("heaps");
        foreach(var heap in memory.Heaps){w.WriteStartObject();w.WriteNumber("index",heap.Index);w.WriteNumber("size",heap.Size);w.WriteBoolean("deviceLocal",heap.DeviceLocal);if(heap.Budget is {} b)w.WriteNumber("budget",b);else w.WriteNull("budget");if(heap.ProcessUsage is {} u)w.WriteNumber("processUsage",u);else w.WriteNull("processUsage");w.WriteEndObject();}
        w.WriteEndArray();w.WriteEndObject();
    }
    internal static RenderDeviceMemory ReadMemory(JsonElement value)
    {
        Fields(value,["hasMemoryBudget","heaps"]);
        var items=value.GetProperty("heaps");if(items.ValueKind!=JsonValueKind.Array||items.GetArrayLength()>16)throw new RenderContractException("TARGET_DEVICE_MEMORY_JSON");
        foreach(var item in items.EnumerateArray())Fields(item,["index","size","deviceLocal","budget","processUsage"]);
        var heaps=items.EnumerateArray().Select(h=>new RenderMemoryHeap(h.GetProperty("index").GetUInt32(),h.GetProperty("size").GetUInt64(),h.GetProperty("deviceLocal").GetBoolean(),h.GetProperty("budget").ValueKind==JsonValueKind.Null?null:h.GetProperty("budget").GetUInt64(),h.GetProperty("processUsage").ValueKind==JsonValueKind.Null?null:h.GetProperty("processUsage").GetUInt64())).ToArray();
        if(heaps.Where((h,i)=>h.Index!=(uint)i||h.Size==0).Any())throw new RenderContractException("TARGET_DEVICE_MEMORY_JSON");
        return new(heaps,value.GetProperty("hasMemoryBudget").GetBoolean());
    }
    private static void Fields(JsonElement value,string[] fields)
    {
        if(value.ValueKind!=JsonValueKind.Object||value.EnumerateObject().Count()!=fields.Length
            ||value.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=fields.Length
            ||value.EnumerateObject().Any(p=>!fields.Contains(p.Name)))throw new RenderContractException("TARGET_DEVICE_MEMORY_JSON");
    }
}
