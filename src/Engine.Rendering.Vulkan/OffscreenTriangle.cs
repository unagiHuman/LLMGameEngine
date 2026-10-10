using System.Text;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed record VulkanDeviceInfo(string Name, string DeviceType, uint VendorId, uint DeviceId,
    uint DriverVersionRaw, string ApiVersion, string LoaderVersion, uint QueueFamily,
    string RequiredApiVersion, string[] EnabledExtensions, string ValidationStatus,
    string LoaderLibraryPath, string LoaderLibrarySha256)
{
    /// <summary>Queried filtering coordinate fraction precision; null means this renderer did not report it.</summary>
    public uint? SubTexelPrecisionBits { get; init; }
    /// <summary>Queried mip interpolation fraction precision; null means this renderer did not report it.</summary>
    public uint? MipmapPrecisionBits { get; init; }
}
public sealed record ShaderReplacement(bool Accepted, string Diagnostic, uint RenderEpoch, string ActiveFragmentSha256);

/// <summary>W3 synchronous 256x256 Vulkan 1.1 prototype. GPU shaders own every rendered pixel.</summary>
public sealed unsafe class OffscreenTriangle : IDisposable
{
    public const uint Width = 256;
    public const uint Height = 256;
    private const ulong CaptureBytes = Width * Height * 4;
    private readonly Vk _vk;
    private readonly SystemVulkanContext _context;
    private Instance _instance;
    private PhysicalDevice _physical;
    private Device _device;
    private Queue _queue;
    private Image _image;
    private DeviceMemory _imageMemory;
    private ImageView _view;
    private RenderPass _renderPass;
    private Framebuffer _framebuffer;
    private VkBuffer _readback;
    private DeviceMemory _readbackMemory;
    private PipelineLayout _layout;
    private Pipeline _pipeline;
    private CommandPool _commandPool;
    private CommandBuffer _command;
    private Fence _fence;
    private bool _disposed;
    private readonly SpirvAsset _vertex;
    private SpirvAsset _fragment;
    public VulkanDeviceInfo DeviceInfo { get; private set; } = null!;
    public uint RenderEpoch { get; private set; } = 1;
    public string VertexSha256 => _vertex.Sha256;
    public string ActiveFragmentSha256 => _fragment.Sha256;

    public OffscreenTriangle(string vertexPath, string fragmentPath)
    {
        _vertex = SpirvAsset.Read(vertexPath, 0);
        _fragment = SpirvAsset.Read(fragmentPath, 4);
        _context = new SystemVulkanContext();
        try { _vk = new Vk(_context); }
        catch { _context.Dispose(); throw; }
        try
        {
            CreateDevice();
            CreateTargets();
            CreatePass();
            CreateCommands();
            _pipeline = CreatePipeline(_fragment);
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
        byte[] name = Encoding.UTF8.GetBytes("CSharpLlmFirstEngine-W3\0");
        fixed (byte* namePointer = name)
        {
            var application = new ApplicationInfo
            {
                SType = StructureType.ApplicationInfo, PApplicationName = namePointer,
                PEngineName = namePointer, ApplicationVersion = 1, EngineVersion = 1, ApiVersion = required
            };
            var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application };
            Check(_vk.CreateInstance(in create, null, out _instance), "CreateInstance");
        }
        uint count = 0;
        Check(_vk.EnumeratePhysicalDevices(_instance, ref count, null), "EnumeratePhysicalDevicesCount");
        if (count == 0) throw new NotSupportedException("No Vulkan physical device found.");
        var devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = devices)
            Check(_vk.EnumeratePhysicalDevices(_instance, ref count, pointer), "EnumeratePhysicalDevices");
        PhysicalDeviceProperties selectedProperties = default;
        uint selectedFamily = 0;
        int selectedRank = -1;
        foreach (PhysicalDevice candidate in devices)
        {
            _vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties properties);
            if (properties.ApiVersion < required || properties.DeviceType == PhysicalDeviceType.Cpu) continue;
            _vk.GetPhysicalDeviceFormatProperties(candidate, Format.R8G8B8A8Unorm, out FormatProperties format);
            var requiredFormat = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit;
            if ((format.OptimalTilingFeatures & requiredFormat) != requiredFormat) continue;
            uint familiesCount = 0;
            _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familiesCount, null);
            var families = new QueueFamilyProperties[familiesCount];
            fixed (QueueFamilyProperties* pointer = families)
                _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familiesCount, pointer);
            for (uint family = 0; family < familiesCount; family++)
            {
                if (families[family].QueueCount == 0 || (families[family].QueueFlags & QueueFlags.GraphicsBit) == 0) continue;
                int rank = properties.DeviceType == PhysicalDeviceType.DiscreteGpu ? 2 : 1;
                if (rank > selectedRank)
                {
                    _physical = candidate; selectedProperties = properties; selectedFamily = family; selectedRank = rank;
                }
                break;
            }
        }
        if (selectedRank < 0) throw new NotSupportedException("No hardware Vulkan 1.1 graphics device with RGBA8 color/transfer support found.");
        float priority = 1;
        var queueCreate = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = selectedFamily,
            QueueCount = 1, PQueuePriorities = &priority
        };
        var deviceCreate = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo, QueueCreateInfoCount = 1, PQueueCreateInfos = &queueCreate
        };
        Check(_vk.CreateDevice(_physical, in deviceCreate, null, out _device), "CreateDevice");
        _vk.GetDeviceQueue(_device, selectedFamily, 0, out _queue);
        string deviceName;
        byte* deviceNamePointer = selectedProperties.DeviceName;
        int length = 0;
        while (length < 256 && deviceNamePointer[length] != 0) length++;
        deviceName = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(deviceNamePointer, length));
        DeviceInfo = new(deviceName, selectedProperties.DeviceType.ToString(), selectedProperties.VendorID,
            selectedProperties.DeviceID, selectedProperties.DriverVersion, VersionText(selectedProperties.ApiVersion),
            VersionText(loaderVersion), selectedFamily, "1.1.0", [], "not-enabled-unverified",
            _context.LibraryPath, _context.LibrarySha256);
    }

    private uint MemoryType(uint permitted, MemoryPropertyFlags required)
    {
        _vk.GetPhysicalDeviceMemoryProperties(_physical, out PhysicalDeviceMemoryProperties properties);
        for (uint i = 0; i < properties.MemoryTypeCount; i++)
            if ((permitted & (1u << (int)i)) != 0 && (properties.MemoryTypes[(int)i].PropertyFlags & required) == required)
                return i;
        throw new NotSupportedException($"No memory type provides {required}.");
    }

    private void CreateTargets()
    {
        var create = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = Format.R8G8B8A8Unorm,
            Extent = new(Width, Height, 1), MipLevels = 1, ArrayLayers = 1, Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit,
            SharingMode = SharingMode.Exclusive, InitialLayout = ImageLayout.Undefined
        };
        Check(_vk.CreateImage(_device, in create, null, out _image), "CreateImage");
        _vk.GetImageMemoryRequirements(_device, _image, out MemoryRequirements memory);
        var allocate = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo, AllocationSize = memory.Size,
            MemoryTypeIndex = MemoryType(memory.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit)
        };
        Check(_vk.AllocateMemory(_device, in allocate, null, out _imageMemory), "AllocateImageMemory");
        Check(_vk.BindImageMemory(_device, _image, _imageMemory, 0), "BindImageMemory");
        var viewCreate = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo, Image = _image, ViewType = ImageViewType.Type2D,
            Format = Format.R8G8B8A8Unorm,
            SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1)
        };
        Check(_vk.CreateImageView(_device, in viewCreate, null, out _view), "CreateImageView");
        var bufferCreate = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo, Size = CaptureBytes,
            Usage = BufferUsageFlags.TransferDstBit, SharingMode = SharingMode.Exclusive
        };
        Check(_vk.CreateBuffer(_device, in bufferCreate, null, out _readback), "CreateReadbackBuffer");
        _vk.GetBufferMemoryRequirements(_device, _readback, out memory);
        allocate.AllocationSize = memory.Size;
        allocate.MemoryTypeIndex = MemoryType(memory.MemoryTypeBits, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
        Check(_vk.AllocateMemory(_device, in allocate, null, out _readbackMemory), "AllocateReadbackMemory");
        Check(_vk.BindBufferMemory(_device, _readback, _readbackMemory, 0), "BindReadbackMemory");
    }

    private void CreatePass()
    {
        var attachment = new AttachmentDescription
        {
            Format = Format.R8G8B8A8Unorm, Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.Store,
            StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.TransferSrcOptimal
        };
        var reference = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var subpass = new SubpassDescription
        {
            PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &reference
        };
        SubpassDependency* dependencies = stackalloc SubpassDependency[2];
        dependencies[0] = new SubpassDependency
        {
            SrcSubpass = Vk.SubpassExternal, DstSubpass = 0,
            SrcStageMask = PipelineStageFlags.TopOfPipeBit, DstStageMask = PipelineStageFlags.ColorAttachmentOutputBit,
            DstAccessMask = AccessFlags.ColorAttachmentWriteBit
        };
        dependencies[1] = new SubpassDependency
        {
            SrcSubpass = 0, DstSubpass = Vk.SubpassExternal,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit, DstStageMask = PipelineStageFlags.TransferBit,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit, DstAccessMask = AccessFlags.TransferReadBit
        };
        var create = new RenderPassCreateInfo
        {
            SType = StructureType.RenderPassCreateInfo, AttachmentCount = 1, PAttachments = &attachment,
            SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 2, PDependencies = dependencies
        };
        Check(_vk.CreateRenderPass(_device, in create, null, out _renderPass), "CreateRenderPass");
        ImageView view = _view;
        var framebuffer = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo, RenderPass = _renderPass,
            AttachmentCount = 1, PAttachments = &view, Width = Width, Height = Height, Layers = 1
        };
        Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out _framebuffer), "CreateFramebuffer");
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo };
        Check(_vk.CreatePipelineLayout(_device, in layout, null, out _layout), "CreatePipelineLayout");
    }

    private ShaderModule CreateModule(SpirvAsset asset)
    {
        fixed (uint* words = asset.Words)
        {
            var create = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)(asset.Words.Length * 4), PCode = words
            };
            Check(_vk.CreateShaderModule(_device, in create, null, out ShaderModule module), "CreateShaderModule");
            return module;
        }
    }

    private Pipeline CreatePipeline(SpirvAsset fragment)
    {
        ShaderModule vertexModule = default;
        ShaderModule fragmentModule = default;
        Pipeline pipeline = default;
        try
        {
            vertexModule = CreateModule(_vertex);
            fragmentModule = CreateModule(fragment);
            byte* entry = stackalloc byte[] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
            PipelineShaderStageCreateInfo* stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new()
            {
                SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit,
                Module = vertexModule, PName = entry
            };
            stages[1] = new()
            {
                SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit,
                Module = fragmentModule, PName = entry
            };
            var vertexInput = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo };
            var assembly = new PipelineInputAssemblyStateCreateInfo
            {
                SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList
            };
            var viewport = new Viewport(0, 0, Width, Height, 0, 1);
            var scissor = new Rect2D(new(0, 0), new(Width, Height));
            var viewportState = new PipelineViewportStateCreateInfo
            {
                SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, PViewports = &viewport,
                ScissorCount = 1, PScissors = &scissor
            };
            var raster = new PipelineRasterizationStateCreateInfo
            {
                SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill,
                CullMode = CullModeFlags.None, FrontFace = FrontFace.CounterClockwise, LineWidth = 1
            };
            var samples = new PipelineMultisampleStateCreateInfo
            {
                SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit
            };
            var blendAttachment = new PipelineColorBlendAttachmentState
            {
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit
            };
            var blend = new PipelineColorBlendStateCreateInfo
            {
                SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = 1, PAttachments = &blendAttachment
            };
            var create = new GraphicsPipelineCreateInfo
            {
                SType = StructureType.GraphicsPipelineCreateInfo, StageCount = 2, PStages = stages,
                PVertexInputState = &vertexInput, PInputAssemblyState = &assembly, PViewportState = &viewportState,
                PRasterizationState = &raster, PMultisampleState = &samples, PColorBlendState = &blend,
                Layout = _layout, RenderPass = _renderPass, Subpass = 0, BasePipelineIndex = -1
            };
            Check(_vk.CreateGraphicsPipelines(_device, default, 1, in create, null, out pipeline), "CreateGraphicsPipelines");
            return pipeline;
        }
        catch
        {
            if (pipeline.Handle != 0) _vk.DestroyPipeline(_device, pipeline, null);
            throw;
        }
        finally
        {
            if (fragmentModule.Handle != 0) _vk.DestroyShaderModule(_device, fragmentModule, null);
            if (vertexModule.Handle != 0) _vk.DestroyShaderModule(_device, vertexModule, null);
        }
    }

    private void CreateCommands()
    {
        var pool = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = DeviceInfo.QueueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit
        };
        Check(_vk.CreateCommandPool(_device, in pool, null, out _commandPool), "CreateCommandPool");
        var allocate = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo, CommandPool = _commandPool,
            Level = CommandBufferLevel.Primary, CommandBufferCount = 1
        };
        Check(_vk.AllocateCommandBuffers(_device, in allocate, out _command), "AllocateCommandBuffers");
        var fence = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
        Check(_vk.CreateFence(_device, in fence, null, out _fence), "CreateFence");
    }

    public byte[] Capture()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Check(_vk.ResetCommandBuffer(_command, 0), "ResetCommandBuffer");
        var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        Check(_vk.BeginCommandBuffer(_command, in begin), "BeginCommandBuffer");
        var clear = new ClearValue { Color = new ClearColorValue(0.02f, 0.025f, 0.04f, 1f) };
        var pass = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = _renderPass, Framebuffer = _framebuffer,
            RenderArea = new(new(0, 0), new(Width, Height)), ClearValueCount = 1, PClearValues = &clear
        };
        _vk.CmdBeginRenderPass(_command, in pass, SubpassContents.Inline);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _pipeline);
        _vk.CmdDraw(_command, 3, 1, 0, 0);
        _vk.CmdEndRenderPass(_command);
        var copy = new BufferImageCopy
        {
            ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new(Width, Height, 1)
        };
        _vk.CmdCopyImageToBuffer(_command, _image, ImageLayout.TransferSrcOptimal, _readback, 1, in copy);
        var hostBarrier = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit
        };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 1,
            in hostBarrier, 0, null, 0, null);
        Check(_vk.EndCommandBuffer(_command), "EndCommandBuffer");
        Fence fence = _fence;
        Check(_vk.ResetFences(_device, 1, in fence), "ResetFences");
        CommandBuffer command = _command;
        var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
        Check(_vk.QueueSubmit(_queue, 1, in submit, _fence), "QueueSubmit");
        Check(_vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000), "WaitForCaptureFence");
        void* mapped = null;
        Check(_vk.MapMemory(_device, _readbackMemory, 0, CaptureBytes, 0, ref mapped), "MapReadbackMemory");
        try { return new ReadOnlySpan<byte>(mapped, checked((int)CaptureBytes)).ToArray(); }
        finally { _vk.UnmapMemory(_device, _readbackMemory); }
    }

    public ShaderReplacement TryReplaceFragment(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SpirvAsset candidate;
        try { candidate = SpirvAsset.Read(path, 4); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        { return new(false, "rejected-before-driver: " + e.Message, RenderEpoch, _fragment.Sha256); }
        Pipeline newPipeline;
        try { newPipeline = CreatePipeline(candidate); }
        catch (InvalidOperationException e)
        { return new(false, "rejected-pipeline: " + e.Message, RenderEpoch, _fragment.Sha256); }
        try { Check(_vk.QueueWaitIdle(_queue), "WaitBeforePipelineRetirement"); }
        catch { _vk.DestroyPipeline(_device, newPipeline, null); throw; }
        Pipeline previous = _pipeline;
        _pipeline = newPipeline;
        _fragment = candidate;
        RenderEpoch = checked(RenderEpoch + 1);
        _vk.DestroyPipeline(_device, previous, null);
        return new(true, "created-new-pipeline; waited-for-queue; exchanged; retired-old-pipeline", RenderEpoch, _fragment.Sha256);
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
            if (_layout.Handle != 0) _vk.DestroyPipelineLayout(_device, _layout, null);
            if (_framebuffer.Handle != 0) _vk.DestroyFramebuffer(_device, _framebuffer, null);
            if (_renderPass.Handle != 0) _vk.DestroyRenderPass(_device, _renderPass, null);
            if (_view.Handle != 0) _vk.DestroyImageView(_device, _view, null);
            if (_image.Handle != 0) _vk.DestroyImage(_device, _image, null);
            if (_imageMemory.Handle != 0) _vk.FreeMemory(_device, _imageMemory, null);
            if (_readback.Handle != 0) _vk.DestroyBuffer(_device, _readback, null);
            if (_readbackMemory.Handle != 0) _vk.FreeMemory(_device, _readbackMemory, null);
            _vk.DestroyDevice(_device, null);
        }
        if (_instance.Handle != 0) _vk.DestroyInstance(_instance, null);
        _vk.Dispose();
        _context.Dispose();
    }
}
