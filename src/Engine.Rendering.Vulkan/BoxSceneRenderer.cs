using System.Text;
using System.Numerics;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;



/// <summary>W11 opaque box renderer with perspective and depth. All pixels originate from GPU readback.</summary>
public sealed unsafe class BoxSceneRenderer : IDisposable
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
    private Image _depthImage;
    private DeviceMemory _depthMemory;
    private ImageView _depthView;
    private Format _depthFormat;
    private RenderPass _renderPass;
    private Framebuffer _framebuffer;
    private VkBuffer _readback;
    private DeviceMemory _readbackMemory;
    private PipelineLayout _layout;
    private Pipeline _pipeline;
    private Pipeline _depthDisabledPipeline;
    private CommandPool _commandPool;
    private CommandBuffer _command;
    private Fence _fence;
    private bool _disposed;
    private readonly SpirvAsset _vertex;
    private readonly SpirvAsset _fragment;
    public VulkanDeviceInfo DeviceInfo { get; private set; } = null!;
    public uint RenderEpoch { get; private set; } = 1;
    public string VertexSha256 => _vertex.Sha256;
    public string ActiveFragmentSha256 => _fragment.Sha256;
    public string DepthFormat => _depthFormat.ToString();

    public BoxSceneRenderer(string vertexPath, string fragmentPath)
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
            _pipeline = CreatePipeline(_fragment, true);
            _depthDisabledPipeline = CreatePipeline(_fragment, false);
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
        byte[] name = Encoding.UTF8.GetBytes("CSharpLlmFirstEngine-W11\0");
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
        Format selectedDepth = default;
        uint selectedFamily = 0;
        int selectedRank = -1;
        foreach (PhysicalDevice candidate in devices)
        {
            _vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties properties);
            if (properties.ApiVersion < required || properties.DeviceType == PhysicalDeviceType.Cpu) continue;
            _vk.GetPhysicalDeviceFormatProperties(candidate, Format.R8G8B8A8Unorm, out FormatProperties format);
            var requiredFormat = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit;
            if ((format.OptimalTilingFeatures & requiredFormat) != requiredFormat) continue;
            if (properties.Limits.MaxPushConstantsSize < 80) continue;
            Format candidateDepth = default;
            foreach (Format depth in new[] { Format.D32Sfloat, Format.D16Unorm })
            {
                _vk.GetPhysicalDeviceFormatProperties(candidate, depth, out FormatProperties depthProperties);
                if ((depthProperties.OptimalTilingFeatures & FormatFeatureFlags.DepthStencilAttachmentBit) != 0)
                { candidateDepth = depth; break; }
            }
            if (candidateDepth == default) continue;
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
                    _physical = candidate; selectedProperties = properties; selectedFamily = family; selectedRank = rank; selectedDepth = candidateDepth;
                }
                break;
            }
        }
        if (selectedRank < 0) throw new NotSupportedException("No hardware Vulkan 1.1 graphics device with RGBA8, depth attachment and 80-byte push constants found.");
        _depthFormat = selectedDepth;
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
        create.Format = _depthFormat; create.Usage = ImageUsageFlags.DepthStencilAttachmentBit;
        Check(_vk.CreateImage(_device, in create, null, out _depthImage), "CreateDepthImage");
        _vk.GetImageMemoryRequirements(_device, _depthImage, out memory);
        allocate.AllocationSize = memory.Size;
        allocate.MemoryTypeIndex = MemoryType(memory.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit);
        Check(_vk.AllocateMemory(_device, in allocate, null, out _depthMemory), "AllocateDepthMemory");
        Check(_vk.BindImageMemory(_device, _depthImage, _depthMemory, 0), "BindDepthMemory");
        viewCreate.Image = _depthImage; viewCreate.Format = _depthFormat;
        viewCreate.SubresourceRange = new(ImageAspectFlags.DepthBit, 0, 1, 0, 1);
        Check(_vk.CreateImageView(_device, in viewCreate, null, out _depthView), "CreateDepthView");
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
        AttachmentDescription* attachments = stackalloc AttachmentDescription[2];
        attachments[0] = new AttachmentDescription
        {
            Format = Format.R8G8B8A8Unorm, Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.Store,
            StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.TransferSrcOptimal
        };
        attachments[1] = new AttachmentDescription
        {
            Format = _depthFormat, Samples = SampleCountFlags.Count1Bit, LoadOp = AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.DontCare,
            StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.DepthStencilAttachmentOptimal
        };
        var reference = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var depthReference = new AttachmentReference(1, ImageLayout.DepthStencilAttachmentOptimal);
        var subpass = new SubpassDescription
        {
            PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &reference, PDepthStencilAttachment = &depthReference
        };
        SubpassDependency* dependencies = stackalloc SubpassDependency[2];
        dependencies[0] = new SubpassDependency
        {
            SrcSubpass = Vk.SubpassExternal, DstSubpass = 0,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit | PipelineStageFlags.TransferBit,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit | AccessFlags.TransferReadBit,
            DstStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
            DstAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentReadBit | AccessFlags.DepthStencilAttachmentWriteBit
        };
        dependencies[1] = new SubpassDependency
        {
            SrcSubpass = 0, DstSubpass = Vk.SubpassExternal,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit, DstStageMask = PipelineStageFlags.TransferBit,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit, DstAccessMask = AccessFlags.TransferReadBit
        };
        var create = new RenderPassCreateInfo
        {
            SType = StructureType.RenderPassCreateInfo, AttachmentCount = 2, PAttachments = attachments,
            SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 2, PDependencies = dependencies
        };
        Check(_vk.CreateRenderPass(_device, in create, null, out _renderPass), "CreateRenderPass");
        ImageView* views = stackalloc ImageView[2] { _view, _depthView };
        var framebuffer = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo, RenderPass = _renderPass,
            AttachmentCount = 2, PAttachments = views, Width = Width, Height = Height, Layers = 1
        };
        Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out _framebuffer), "CreateFramebuffer");
        var pushRange = new PushConstantRange(ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, 0, 80);
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, PushConstantRangeCount = 1, PPushConstantRanges = &pushRange };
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

    private Pipeline CreatePipeline(SpirvAsset fragment, bool depthEnabled)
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
            var depth = new PipelineDepthStencilStateCreateInfo
            {
                SType = StructureType.PipelineDepthStencilStateCreateInfo, DepthTestEnable = depthEnabled, DepthWriteEnable = depthEnabled,
                DepthCompareOp = CompareOp.Less, DepthBoundsTestEnable = false, StencilTestEnable = false
            };
            var create = new GraphicsPipelineCreateInfo
            {
                SType = StructureType.GraphicsPipelineCreateInfo, StageCount = 2, PStages = stages,
                PVertexInputState = &vertexInput, PInputAssemblyState = &assembly, PViewportState = &viewportState,
                PRasterizationState = &raster, PMultisampleState = &samples, PColorBlendState = &blend, PDepthStencilState = &depth,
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

    public byte[] Capture(IReadOnlyList<RenderBox> boxes, PerspectiveCamera camera, bool depthEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        if (boxes.Count > 256 || boxes.Any(box => box is null || string.IsNullOrEmpty(box.Id) || box.HalfXRaw <= 0 || box.HalfYRaw <= 0 || box.HalfZRaw <= 0 ||
            !ColorValid(box.Color)) || boxes.Select(box => box.Id).Distinct(StringComparer.Ordinal).Count() != boxes.Count)
            throw new ArgumentException("Box count/identity/extents/opaque color exceeds the W11 renderer contract.");
        Matrix4x4 viewProjection = ViewProjection(camera);
        // Reject bad presentation transforms before recording any GPU commands.
        Matrix4x4[] transforms = boxes.Select(box => Model(box) * viewProjection).ToArray();
        if (transforms.Any(matrix => Coefficients(matrix).Any(value => !float.IsFinite(value)))) throw new ArgumentException("Nonfinite presentation transform.");
        ObjectDisposedException.ThrowIf(_disposed, this);
        Check(_vk.ResetCommandBuffer(_command, 0), "ResetCommandBuffer");
        var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        Check(_vk.BeginCommandBuffer(_command, in begin), "BeginCommandBuffer");
        ClearValue* clears = stackalloc ClearValue[2];
        clears[0] = new ClearValue { Color = new ClearColorValue(0.02f, 0.025f, 0.04f, 1f) };
        clears[1] = new ClearValue { DepthStencil = new ClearDepthStencilValue(1f, 0) };
        var pass = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = _renderPass, Framebuffer = _framebuffer,
            RenderArea = new(new(0, 0), new(Width, Height)), ClearValueCount = 2, PClearValues = clears
        };
        _vk.CmdBeginRenderPass(_command, in pass, SubpassContents.Inline);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, depthEnabled ? _pipeline : _depthDisabledPipeline);
        float* data = stackalloc float[20];
        for (int i = 0; i < boxes.Count; i++)
        {
            float[] coefficients = Coefficients(transforms[i]);
            for (int j = 0; j < 16; j++) data[j] = coefficients[j];
            data[16] = boxes[i].Color.X; data[17] = boxes[i].Color.Y; data[18] = boxes[i].Color.Z; data[19] = boxes[i].Color.W;
            _vk.CmdPushConstants(_command, _layout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, 0, 80, data);
            _vk.CmdDraw(_command, 36, 1, 0, 0);
        }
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

    private static bool ColorValid(Vector4 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) &&
        value.X is >= 0 and <= 1 && value.Y is >= 0 and <= 1 && value.Z is >= 0 and <= 1 && value.W == 1;
    private static Matrix4x4 Model(RenderBox box) => Matrix4x4.CreateScale(Unit(box.HalfXRaw), Unit(box.HalfYRaw), Unit(box.HalfZRaw)) *
        Matrix4x4.CreateTranslation(Unit(box.XRaw), Unit(box.YRaw), Unit(box.ZRaw));
    private static float Unit(long raw) => (float)((double)raw / 4294967296.0);
    public static float[] CameraCoefficients(PerspectiveCamera camera) => Coefficients(ViewProjection(camera));
    private static Matrix4x4 ViewProjection(PerspectiveCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        Vector3 direction = camera.Target - camera.Eye;
        float crossLength = Vector3.Cross(direction, camera.Up).LengthSquared();
        if (!Finite(camera.Eye) || !Finite(camera.Target) || !Finite(camera.Up) || !float.IsFinite(direction.LengthSquared()) || direction.LengthSquared() <= 0 ||
            !float.IsFinite(camera.Up.LengthSquared()) || camera.Up.LengthSquared() <= 0 || !float.IsFinite(crossLength) || crossLength <= 0 ||
            !float.IsFinite(camera.VerticalFovRadians) || camera.VerticalFovRadians is <= 0 or >= MathF.PI ||
            !float.IsFinite(camera.Near) || !float.IsFinite(camera.Far) || camera.Near <= 0 || camera.Far <= camera.Near)
            throw new ArgumentException("Invalid finite perspective camera.");
        Matrix4x4 projection = Matrix4x4.CreatePerspectiveFieldOfView(camera.VerticalFovRadians, 1f, camera.Near, camera.Far);
        projection.M22 = -projection.M22; // Positive-height Vulkan viewport: Y-up world maps to the top of the image.
        Matrix4x4 value = Matrix4x4.CreateLookAt(camera.Eye, camera.Target, camera.Up) * projection;
        if (Coefficients(value).Any(coefficient => !float.IsFinite(coefficient))) throw new ArgumentException("Nonfinite camera transform.");
        return value;
    }
    private static float[] Coefficients(Matrix4x4 m) => [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];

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
            if (_depthDisabledPipeline.Handle != 0) _vk.DestroyPipeline(_device, _depthDisabledPipeline, null);
            if (_layout.Handle != 0) _vk.DestroyPipelineLayout(_device, _layout, null);
            if (_framebuffer.Handle != 0) _vk.DestroyFramebuffer(_device, _framebuffer, null);
            if (_renderPass.Handle != 0) _vk.DestroyRenderPass(_device, _renderPass, null);
            if (_view.Handle != 0) _vk.DestroyImageView(_device, _view, null);
            if (_depthView.Handle != 0) _vk.DestroyImageView(_device, _depthView, null);
            if (_image.Handle != 0) _vk.DestroyImage(_device, _image, null);
            if (_imageMemory.Handle != 0) _vk.FreeMemory(_device, _imageMemory, null);
            if (_depthImage.Handle != 0) _vk.DestroyImage(_device, _depthImage, null);
            if (_depthMemory.Handle != 0) _vk.FreeMemory(_device, _depthMemory, null);
            if (_readback.Handle != 0) _vk.DestroyBuffer(_device, _readback, null);
            if (_readbackMemory.Handle != 0) _vk.FreeMemory(_device, _readbackMemory, null);
            _vk.DestroyDevice(_device, null);
        }
        if (_instance.Handle != 0) _vk.DestroyInstance(_instance, null);
        _vk.Dispose();
        _context.Dispose();
    }
}
