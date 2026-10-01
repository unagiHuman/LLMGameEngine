using System.Text;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed record ComputeCapabilities(uint MaxWorkGroupInvocations, uint MaxWorkGroupSizeX,
    uint MaxWorkGroupCountX, uint MaxStorageBufferRange, uint MaxPushConstantsSize);
public sealed record ComputeReadback(float[] Output, float[] InputAfterDispatch);

/// <summary>W4 fixed StorageBuffer canary. Windows adapter, Vulkan 1.1, no optional features.</summary>
public sealed unsafe class StorageCompute : IDisposable
{
    public const uint ElementCount = 1000;
    public const uint LocalSize = 64;
    public const uint GroupCount = 16;
    public const uint AllocatedElements = LocalSize * GroupCount;
    private const ulong BufferBytes = AllocatedElements * sizeof(float);
    private readonly SystemVulkanContext _context;
    private readonly Vk _vk;
    private readonly SpirvAsset _shader;
    private Instance _instance;
    private PhysicalDevice _physical;
    private Device _device;
    private Queue _queue;
    private VkBuffer _input;
    private VkBuffer _output;
    private DeviceMemory _inputMemory;
    private DeviceMemory _outputMemory;
    private DescriptorSetLayout _setLayout;
    private DescriptorPool _descriptorPool;
    private DescriptorSet _descriptorSet;
    private PipelineLayout _pipelineLayout;
    private Pipeline _pipeline;
    private CommandPool _commandPool;
    private CommandBuffer _command;
    private Fence _fence;
    private bool _disposed;
    public VulkanDeviceInfo DeviceInfo { get; private set; } = null!;
    public ComputeCapabilities Capabilities { get; private set; } = null!;
    public string ShaderSha256 => _shader.Sha256;

    public StorageCompute(string shaderPath)
    {
        _shader = SpirvAsset.Read(shaderPath, 5);
        _context = new SystemVulkanContext();
        try { _vk = new Vk(_context); }
        catch { _context.Dispose(); throw; }
        try
        {
            CreateDevice();
            CreateBuffer(out _input, out _inputMemory);
            CreateBuffer(out _output, out _outputMemory);
            CreateDescriptors();
            CreatePipeline();
            CreateCommands();
        }
        catch { Dispose(); throw; }
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success) throw new InvalidOperationException($"VULKAN_{operation}: {result} ({(int)result}).");
    }
    private static string VersionText(uint v) => $"{(v >> 22) & 0x7f}.{(v >> 12) & 0x3ff}.{v & 0xfff}";

    private void CreateDevice()
    {
        uint loaderVersion = 0;
        Check(_vk.EnumerateInstanceVersion(ref loaderVersion), "EnumerateInstanceVersion");
        uint required = Vk.MakeVersion(1, 1, 0);
        if (loaderVersion < required) throw new NotSupportedException("Vulkan loader API 1.1 is required.");
        byte[] name = Encoding.UTF8.GetBytes("CSharpLlmFirstEngine-W4-Compute\0");
        fixed (byte* namePointer = name)
        {
            var app = new ApplicationInfo
            {
                SType = StructureType.ApplicationInfo, PApplicationName = namePointer, PEngineName = namePointer,
                ApplicationVersion = 1, EngineVersion = 1, ApiVersion = required
            };
            var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &app };
            Check(_vk.CreateInstance(in create, null, out _instance), "CreateComputeInstance");
        }
        uint count = 0;
        Check(_vk.EnumeratePhysicalDevices(_instance, ref count, null), "EnumeratePhysicalDevicesCount");
        if (count == 0) throw new NotSupportedException("No Vulkan physical device found.");
        var devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = devices)
            Check(_vk.EnumeratePhysicalDevices(_instance, ref count, pointer), "EnumeratePhysicalDevices");
        PhysicalDeviceProperties selected = default;
        uint queueFamily = 0;
        int rank = -1;
        foreach (PhysicalDevice candidate in devices)
        {
            _vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties properties);
            if (properties.ApiVersion < required || properties.DeviceType == PhysicalDeviceType.Cpu) continue;
            if (properties.Limits.MaxComputeWorkGroupInvocations < LocalSize || properties.Limits.MaxComputeWorkGroupSize[0] < LocalSize ||
                properties.Limits.MaxComputeWorkGroupCount[0] < GroupCount || properties.Limits.MaxStorageBufferRange < BufferBytes ||
                properties.Limits.MaxPushConstantsSize < sizeof(uint)) continue;
            uint familyCount = 0;
            _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familyCount, null);
            var families = new QueueFamilyProperties[familyCount];
            fixed (QueueFamilyProperties* pointer = families)
                _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familyCount, pointer);
            for (uint i = 0; i < familyCount; i++)
            {
                if (families[i].QueueCount == 0 || (families[i].QueueFlags & QueueFlags.ComputeBit) == 0) continue;
                int candidateRank = properties.DeviceType == PhysicalDeviceType.DiscreteGpu ? 2 : 1;
                if (candidateRank > rank)
                { _physical = candidate; selected = properties; queueFamily = i; rank = candidateRank; }
                break;
            }
        }
        if (rank < 0) throw new NotSupportedException("No hardware Vulkan 1.1 Compute device provides the fixed dispatch/storage limits.");
        float priority = 1;
        var queueCreate = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = queueFamily,
            QueueCount = 1, PQueuePriorities = &priority
        };
        var deviceCreate = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo, QueueCreateInfoCount = 1, PQueueCreateInfos = &queueCreate
        };
        Check(_vk.CreateDevice(_physical, in deviceCreate, null, out _device), "CreateComputeDevice");
        _vk.GetDeviceQueue(_device, queueFamily, 0, out _queue);
        byte* deviceName = selected.DeviceName;
        int length = 0;
        while (length < 256 && deviceName[length] != 0) length++;
        DeviceInfo = new(Encoding.UTF8.GetString(new ReadOnlySpan<byte>(deviceName, length)), selected.DeviceType.ToString(),
            selected.VendorID, selected.DeviceID, selected.DriverVersion, VersionText(selected.ApiVersion), VersionText(loaderVersion),
            queueFamily, "1.1.0", [], "not-enabled-unverified", _context.LibraryPath, _context.LibrarySha256);
        Capabilities = new(selected.Limits.MaxComputeWorkGroupInvocations, selected.Limits.MaxComputeWorkGroupSize[0],
            selected.Limits.MaxComputeWorkGroupCount[0], selected.Limits.MaxStorageBufferRange, selected.Limits.MaxPushConstantsSize);
    }

    private uint HostMemoryType(uint permitted)
    {
        _vk.GetPhysicalDeviceMemoryProperties(_physical, out PhysicalDeviceMemoryProperties properties);
        var required = MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit;
        for (uint i = 0; i < properties.MemoryTypeCount; i++)
            if ((permitted & (1u << (int)i)) != 0 && (properties.MemoryTypes[(int)i].PropertyFlags & required) == required) return i;
        throw new NotSupportedException("No host-visible/coherent StorageBuffer memory type found.");
    }

    private void CreateBuffer(out VkBuffer buffer, out DeviceMemory memory)
    {
        memory = default;
        var create = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo, Size = BufferBytes,
            Usage = BufferUsageFlags.StorageBufferBit, SharingMode = SharingMode.Exclusive
        };
        Check(_vk.CreateBuffer(_device, in create, null, out buffer), "CreateStorageBuffer");
        _vk.GetBufferMemoryRequirements(_device, buffer, out MemoryRequirements requirements);
        var allocate = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = HostMemoryType(requirements.MemoryTypeBits)
        };
        Check(_vk.AllocateMemory(_device, in allocate, null, out memory), "AllocateStorageMemory");
        Check(_vk.BindBufferMemory(_device, buffer, memory, 0), "BindStorageMemory");
    }

    private void CreateDescriptors()
    {
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[2];
        for (uint i = 0; i < 2; i++)
            bindings[i] = new(i, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit);
        var setCreate = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 2, PBindings = bindings
        };
        Check(_vk.CreateDescriptorSetLayout(_device, in setCreate, null, out _setLayout), "CreateComputeDescriptorSetLayout");
        var size = new DescriptorPoolSize(DescriptorType.StorageBuffer, 2);
        var poolCreate = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &size
        };
        Check(_vk.CreateDescriptorPool(_device, in poolCreate, null, out _descriptorPool), "CreateComputeDescriptorPool");
        DescriptorSetLayout layout = _setLayout;
        var allocate = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _descriptorPool, DescriptorSetCount = 1, PSetLayouts = &layout
        };
        Check(_vk.AllocateDescriptorSets(_device, in allocate, out _descriptorSet), "AllocateComputeDescriptorSet");
        DescriptorBufferInfo* infos = stackalloc DescriptorBufferInfo[2];
        infos[0] = new(_input, 0, BufferBytes); infos[1] = new(_output, 0, BufferBytes);
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[2];
        for (uint i = 0; i < 2; i++)
            writes[i] = new()
            {
                SType = StructureType.WriteDescriptorSet, DstSet = _descriptorSet, DstBinding = i,
                DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &infos[i]
            };
        _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);
        var push = new PushConstantRange(ShaderStageFlags.ComputeBit, 0, sizeof(uint));
        var pipelineLayout = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &layout,
            PushConstantRangeCount = 1, PPushConstantRanges = &push
        };
        Check(_vk.CreatePipelineLayout(_device, in pipelineLayout, null, out _pipelineLayout), "CreateComputePipelineLayout");
    }

    private void CreatePipeline()
    {
        ShaderModule module = default;
        try
        {
            fixed (uint* words = _shader.Words)
            {
                var moduleCreate = new ShaderModuleCreateInfo
                {
                    SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)(_shader.Words.Length * sizeof(uint)), PCode = words
                };
                Check(_vk.CreateShaderModule(_device, in moduleCreate, null, out module), "CreateComputeShaderModule");
            }
            byte* entry = stackalloc byte[] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
            var create = new ComputePipelineCreateInfo
            {
                SType = StructureType.ComputePipelineCreateInfo, Layout = _pipelineLayout, BasePipelineIndex = -1,
                Stage = new()
                {
                    SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = module, PName = entry
                }
            };
            Check(_vk.CreateComputePipelines(_device, default, 1, in create, null, out _pipeline), "CreateComputePipeline");
        }
        finally { if (module.Handle != 0) _vk.DestroyShaderModule(_device, module, null); }
    }

    private void CreateCommands()
    {
        var poolCreate = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = DeviceInfo.QueueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit
        };
        Check(_vk.CreateCommandPool(_device, in poolCreate, null, out _commandPool), "CreateComputeCommandPool");
        var allocate = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo, CommandPool = _commandPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1
        };
        Check(_vk.AllocateCommandBuffers(_device, in allocate, out _command), "AllocateComputeCommandBuffer");
        var fenceCreate = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
        Check(_vk.CreateFence(_device, in fenceCreate, null, out _fence), "CreateComputeFence");
    }

    private void Upload(DeviceMemory memory, ReadOnlySpan<float> values)
    {
        void* mapped = null;
        Check(_vk.MapMemory(_device, memory, 0, BufferBytes, 0, ref mapped), "MapComputeUpload");
        try { values.CopyTo(new Span<float>(mapped, (int)AllocatedElements)); }
        finally { _vk.UnmapMemory(_device, memory); }
    }
    private float[] Readback(DeviceMemory memory)
    {
        void* mapped = null;
        Check(_vk.MapMemory(_device, memory, 0, BufferBytes, 0, ref mapped), "MapComputeReadback");
        try { return new ReadOnlySpan<float>(mapped, (int)AllocatedElements).ToArray(); }
        finally { _vk.UnmapMemory(_device, memory); }
    }

    public ComputeReadback Dispatch(float[] input, float[] initialOutput)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (input.Length != AllocatedElements || initialOutput.Length != AllocatedElements)
            throw new ArgumentException("W4 canary requires exactly 1024 allocated elements including guard storage.");
        Upload(_inputMemory, input); Upload(_outputMemory, initialOutput);
        Check(_vk.ResetCommandBuffer(_command, 0), "ResetComputeCommandBuffer");
        var begin = new CommandBufferBeginInfo
        {
            SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit
        };
        Check(_vk.BeginCommandBuffer(_command, in begin), "BeginComputeCommandBuffer");
        var uploadBarrier = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.HostWriteBit,
            DstAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit
        };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.HostBit, PipelineStageFlags.ComputeShaderBit, 0,
            1, in uploadBarrier, 0, null, 0, null);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, _pipeline);
        DescriptorSet set = _descriptorSet;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _pipelineLayout, 0, 1, in set, 0, null);
        uint count = ElementCount;
        _vk.CmdPushConstants(_command, _pipelineLayout, ShaderStageFlags.ComputeBit, 0, sizeof(uint), &count);
        _vk.CmdDispatch(_command, GroupCount, 1, 1);
        var readbackBarrier = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.HostReadBit
        };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.HostBit, 0,
            1, in readbackBarrier, 0, null, 0, null);
        Check(_vk.EndCommandBuffer(_command), "EndComputeCommandBuffer");
        Fence fence = _fence;
        Check(_vk.ResetFences(_device, 1, in fence), "ResetComputeFence");
        CommandBuffer command = _command;
        var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
        Check(_vk.QueueSubmit(_queue, 1, in submit, _fence), "SubmitComputeDispatch");
        Check(_vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000), "WaitComputeFence");
        return new(Readback(_outputMemory), Readback(_inputMemory));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_device.Handle != 0)
        {
            _vk.DeviceWaitIdle(_device);
            if (_fence.Handle != 0) _vk.DestroyFence(_device, _fence, null);
            if (_commandPool.Handle != 0) _vk.DestroyCommandPool(_device, _commandPool, null);
            if (_pipeline.Handle != 0) _vk.DestroyPipeline(_device, _pipeline, null);
            if (_pipelineLayout.Handle != 0) _vk.DestroyPipelineLayout(_device, _pipelineLayout, null);
            if (_descriptorPool.Handle != 0) _vk.DestroyDescriptorPool(_device, _descriptorPool, null);
            if (_setLayout.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _setLayout, null);
            if (_input.Handle != 0) _vk.DestroyBuffer(_device, _input, null);
            if (_output.Handle != 0) _vk.DestroyBuffer(_device, _output, null);
            if (_inputMemory.Handle != 0) _vk.FreeMemory(_device, _inputMemory, null);
            if (_outputMemory.Handle != 0) _vk.FreeMemory(_device, _outputMemory, null);
            _vk.DestroyDevice(_device, null);
        }
        if (_instance.Handle != 0) _vk.DestroyInstance(_instance, null);
        _vk.Dispose(); _context.Dispose();
    }
}
