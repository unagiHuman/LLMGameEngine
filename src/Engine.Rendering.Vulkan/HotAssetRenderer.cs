using System.Text;
using System.Diagnostics;
using System.Globalization;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed unsafe class HotAssetRenderer : IDisposable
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
    private DescriptorSetLayout _descriptorLayout;
    private Pipeline _pipeline;
    private CommandPool _commandPool;
    private CommandBuffer _command;
    private Fence _fence;
    private bool _disposed;
    private readonly SpirvAsset _vertex;
    private SpirvAsset _fragment;
    private MeshResource? _mesh;
    private TextureResource? _texture;
    private readonly Dictionary<string, Counter> _counts = new(StringComparer.Ordinal);
    private long _allocationBytes, _peakAllocationBytes, _submitted, _completed, _fenceWaits, _pipelineLastUsed;
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private bool _poisoned;
    private string? _poisonReason;
    private readonly List<MeshResource> _quarantinedMeshes=[];
    private readonly List<TextureResource> _quarantinedTextures=[];
    private sealed class SynchronizationFailure(string message):InvalidOperationException(message);
    private sealed class Counter { public long Created,Destroyed,Peak; }
    private sealed class MeshResource { public VkBuffer Buffer; public DeviceMemory Memory; public ulong Allocation; public uint Vertices; public long LastUsed; public string Sha256=""; }
    private sealed class TextureResource { public Image Image;public DeviceMemory Memory;public ulong Allocation;public ImageView View;public Sampler Sampler;public DescriptorPool Pool;public DescriptorSet Set;public long LastUsed;public string Sha256=""; }
    public VulkanDeviceInfo DeviceInfo { get; private set; } = null!;
    public uint RenderEpoch { get; private set; } = 1;
    public string VertexSha256 => _vertex.Sha256;
    public string ActiveFragmentSha256 => _fragment.Sha256;
    public HotAssetHashes ActiveHashes => new(_vertex.Sha256,_fragment.Sha256,_mesh?.Sha256??"",_texture?.Sha256??"");

    public HotAssetRenderer(string vertexPath, string fragmentPath, ReloadMesh mesh, ReloadTexture texture)
    {
        byte[] meshBytes=mesh.ValidatedBytes(),textureHashBytes=texture.ValidatedHashBytes();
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
            _mesh=CreateMesh(meshBytes);
            _texture=CreateTexture(texture,textureHashBytes);
        }
        catch { Dispose(); throw; }
    }

    private void Check(Result result, string operation)
    {
        if(result==Result.ErrorDeviceLost){Poison(operation+": "+result);throw new SynchronizationFailure("RESTART_REQUIRED: "+_poisonReason);}
        if (result != Result.Success) throw new InvalidOperationException($"VULKAN_{operation}: {result} ({(int)result}).");
    }

    private static string VersionText(uint v) => $"{(v >> 22) & 0x7f}.{(v >> 12) & 0x3ff}.{v & 0xfff}";

    private void CreateDevice()
    {
        uint loaderVersion = 0;
        Check(_vk.EnumerateInstanceVersion(ref loaderVersion), "EnumerateInstanceVersion");
        uint required = Vk.MakeVersion(1, 1, 0);
        if (loaderVersion < required) throw new NotSupportedException("Vulkan loader API 1.1 is required.");
        byte[] name = Encoding.UTF8.GetBytes("CSharpLlmFirstEngine-W22\0");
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
            var requiredFormat = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit | FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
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
        DescriptorSetLayoutBinding* bindings=stackalloc DescriptorSetLayoutBinding[2];
        bindings[0]=new(){Binding=0,DescriptorType=DescriptorType.SampledImage,DescriptorCount=1,StageFlags=ShaderStageFlags.FragmentBit};
        bindings[1]=new(){Binding=1,DescriptorType=DescriptorType.Sampler,DescriptorCount=1,StageFlags=ShaderStageFlags.FragmentBit};
        var descriptorCreate=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=2,PBindings=bindings};
        Check(_vk.CreateDescriptorSetLayout(_device,in descriptorCreate,null,out _descriptorLayout),"CreateDescriptorSetLayout");
        DescriptorSetLayout setLayout=_descriptorLayout;
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&setLayout };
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
            Created("shaderModule");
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
            var binding=new VertexInputBindingDescription(0,16,VertexInputRate.Vertex);
            VertexInputAttributeDescription* attributes=stackalloc VertexInputAttributeDescription[2];
            attributes[0]=new(0,0,Format.R32G32Sfloat,0);attributes[1]=new(1,0,Format.R32G32Sfloat,8);
            var vertexInput = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo,
                VertexBindingDescriptionCount=1,PVertexBindingDescriptions=&binding,VertexAttributeDescriptionCount=2,PVertexAttributeDescriptions=attributes };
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
            Result pipelineResult=_vk.CreateGraphicsPipelines(_device,default,1,in create,null,out pipeline);
            if(pipeline.Handle!=0)Created("pipeline");
            Check(pipelineResult,"CreateGraphicsPipelines");
            return pipeline;
        }
        catch
        {
            if (pipeline.Handle != 0) { _vk.DestroyPipeline(_device,pipeline,null);Destroyed("pipeline"); }
            throw;
        }
        finally
        {
            if (fragmentModule.Handle != 0) { _vk.DestroyShaderModule(_device,fragmentModule,null);Destroyed("shaderModule"); }
            if (vertexModule.Handle != 0) { _vk.DestroyShaderModule(_device,vertexModule,null);Destroyed("shaderModule"); }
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

    private void Owned()
    {ObjectDisposedException.ThrowIf(_disposed,this);if(_poisoned)throw new SynchronizationFailure("RESTART_REQUIRED: "+_poisonReason);if(Environment.CurrentManagedThreadId!=_ownerThread)throw new InvalidOperationException("RENDER_THREAD_OWNERSHIP");}
    private void Created(string kind)
    {if(!_counts.TryGetValue(kind,out Counter? counter))_counts.Add(kind,counter=new());counter.Created++;counter.Peak=Math.Max(counter.Peak,counter.Created-counter.Destroyed);}
    private void Destroyed(string kind)
    {Counter counter=_counts[kind];counter.Destroyed++;if(counter.Destroyed>counter.Created)throw new InvalidOperationException("RESOURCE_LEDGER_UNDERFLOW");}
    private void Allocated(ulong bytes)
    {_allocationBytes=checked(_allocationBytes+(long)bytes);_peakAllocationBytes=Math.Max(_peakAllocationBytes,_allocationBytes);Created("deviceMemory");}
    private void Freed(ulong bytes){_allocationBytes=checked(_allocationBytes-(long)bytes);Destroyed("deviceMemory");}
    public HotResourceSnapshot Resources()=>new(_counts.OrderBy(pair=>pair.Key,StringComparer.Ordinal).Select(pair=>new HotResourceCount(pair.Key,pair.Value.Created,pair.Value.Destroyed,pair.Value.Created-pair.Value.Destroyed,pair.Value.Peak)).ToArray(),
        _allocationBytes,_peakAllocationBytes,_submitted,_completed,_fenceWaits,_counts.Values.Sum(counter=>counter.Created-counter.Destroyed),_poisoned,_poisonReason,ActiveHandles(),
        "All replaceable mesh buffers, textures/image views/samplers/descriptor pools+sets, pipelines, transient shader modules and upload staging allocations are tracked. Fixed instance/device/queue/render-target/readback/pass/framebuffer/layout/command/fence overhead is not part of this mutable-resource ledger. Driver-internal memory is unmeasured.");
    private HotNativeHandle[] ActiveHandles()
    {
        var handles=new List<HotNativeHandle>();
        void Add(string role,string type,ulong handle,ulong bytes=0){if(handle!=0)handles.Add(new(role,type,"0x"+handle.ToString("x16",CultureInfo.InvariantCulture),bytes.ToString(CultureInfo.InvariantCulture)));}
        if(_mesh is not null){Add("mesh","buffer",_mesh.Buffer.Handle);Add("mesh","deviceMemory",_mesh.Memory.Handle,_mesh.Allocation);}
        if(_texture is not null){Add("texture","image",_texture.Image.Handle);Add("texture","deviceMemory",_texture.Memory.Handle,_texture.Allocation);Add("texture","imageView",_texture.View.Handle);Add("texture","sampler",_texture.Sampler.Handle);Add("texture","descriptorPool",_texture.Pool.Handle);Add("texture","descriptorSet",_texture.Set.Handle);}
        Add("shader","pipeline",_pipeline.Handle);return handles.ToArray();
    }

    private MeshResource CreateMesh(byte[] bytes)
    {
        var mesh=new MeshResource{Vertices=checked((uint)(bytes.Length/16)),Sha256=ReloadAssetContent.Hash(bytes)};
        try
        {
            var create=new BufferCreateInfo{SType=StructureType.BufferCreateInfo,Size=(ulong)bytes.Length,Usage=BufferUsageFlags.VertexBufferBit,SharingMode=SharingMode.Exclusive};
            Check(_vk.CreateBuffer(_device,in create,null,out mesh.Buffer),"CreateMeshBuffer");Created("buffer");
            _vk.GetBufferMemoryRequirements(_device,mesh.Buffer,out MemoryRequirements requirements);
            var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit)};
            Check(_vk.AllocateMemory(_device,in allocate,null,out mesh.Memory),"AllocateMeshMemory");mesh.Allocation=requirements.Size;Allocated(mesh.Allocation);
            Check(_vk.BindBufferMemory(_device,mesh.Buffer,mesh.Memory,0),"BindMeshMemory");
            void* mapped=null;Check(_vk.MapMemory(_device,mesh.Memory,0,(ulong)bytes.Length,0,ref mapped),"MapMeshMemory");
            try{bytes.AsSpan().CopyTo(new Span<byte>(mapped,bytes.Length));}finally{_vk.UnmapMemory(_device,mesh.Memory);}
            return mesh;
        }
        catch{DestroyMesh(mesh);throw;}
    }
    private void DestroyMesh(MeshResource mesh)
    {
        if(mesh.Buffer.Handle!=0){_vk.DestroyBuffer(_device,mesh.Buffer,null);Destroyed("buffer");mesh.Buffer=default;}
        if(mesh.Memory.Handle!=0){_vk.FreeMemory(_device,mesh.Memory,null);Freed(mesh.Allocation);mesh.Memory=default;}
    }
    private TextureResource CreateTexture(ReloadTexture texture,byte[] hashBytes)
    {
        var resource=new TextureResource{Sha256=ReloadAssetContent.Hash(hashBytes)};
        MeshResource? staging=null;
        try
        {
            var image=new ImageCreateInfo{SType=StructureType.ImageCreateInfo,ImageType=ImageType.Type2D,Format=Format.R8G8B8A8Unorm,Extent=new(texture.Width,texture.Height,1),MipLevels=1,ArrayLayers=1,Samples=SampleCountFlags.Count1Bit,Tiling=ImageTiling.Optimal,
                Usage=ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,SharingMode=SharingMode.Exclusive,InitialLayout=ImageLayout.Undefined};
            Check(_vk.CreateImage(_device,in image,null,out resource.Image),"CreateTextureImage");Created("image");
            _vk.GetImageMemoryRequirements(_device,resource.Image,out MemoryRequirements requirements);
            var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.DeviceLocalBit)};
            Check(_vk.AllocateMemory(_device,in allocate,null,out resource.Memory),"AllocateTextureMemory");resource.Allocation=requirements.Size;Allocated(resource.Allocation);
            Check(_vk.BindImageMemory(_device,resource.Image,resource.Memory,0),"BindTextureMemory");
            var view=new ImageViewCreateInfo{SType=StructureType.ImageViewCreateInfo,Image=resource.Image,ViewType=ImageViewType.Type2D,Format=Format.R8G8B8A8Unorm,SubresourceRange=new(ImageAspectFlags.ColorBit,0,1,0,1)};
            Check(_vk.CreateImageView(_device,in view,null,out resource.View),"CreateTextureView");Created("imageView");
            var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Nearest,MinFilter=Filter.Nearest,MipmapMode=SamplerMipmapMode.Nearest,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge,MaxLod=0};
            Check(_vk.CreateSampler(_device,in sampler,null,out resource.Sampler),"CreateTextureSampler");Created("sampler");
            DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[2];sizes[0]=new(DescriptorType.SampledImage,1);sizes[1]=new(DescriptorType.Sampler,1);
            var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=sizes};
            Check(_vk.CreateDescriptorPool(_device,in pool,null,out resource.Pool),"CreateTextureDescriptorPool");Created("descriptorPool");
            DescriptorSetLayout layout=_descriptorLayout;var set=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=resource.Pool,DescriptorSetCount=1,PSetLayouts=&layout};
            Check(_vk.AllocateDescriptorSets(_device,in set,out resource.Set),"AllocateTextureDescriptorSet");Created("descriptorSet");
            DescriptorImageInfo* imageInfos=stackalloc DescriptorImageInfo[2];imageInfos[0]=new(){ImageView=resource.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};imageInfos[1]=new(){Sampler=resource.Sampler};
            WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[2];writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=resource.Set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&imageInfos[0]};
            writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=resource.Set,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&imageInfos[1]};
            _vk.UpdateDescriptorSets(_device,2,writes,0,null);
            staging=CreateStaging(hashBytes.AsSpan(8).ToArray());
            WaitSubmitted();BeginCommand();
            var barrier=new ImageMemoryBarrier{SType=StructureType.ImageMemoryBarrier,OldLayout=ImageLayout.Undefined,NewLayout=ImageLayout.TransferDstOptimal,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Image=resource.Image,SubresourceRange=new(ImageAspectFlags.ColorBit,0,1,0,1),DstAccessMask=AccessFlags.TransferWriteBit};
            _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,0,null,0,null,1,in barrier);
            var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(texture.Width,texture.Height,1)};
            _vk.CmdCopyBufferToImage(_command,staging.Buffer,resource.Image,ImageLayout.TransferDstOptimal,1,in copy);
            barrier.OldLayout=ImageLayout.TransferDstOptimal;barrier.NewLayout=ImageLayout.ShaderReadOnlyOptimal;barrier.SrcAccessMask=AccessFlags.TransferWriteBit;barrier.DstAccessMask=AccessFlags.ShaderReadBit;
            _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.FragmentShaderBit,0,0,null,0,null,1,in barrier);
            SubmitCommand();WaitSubmitted();return resource;
        }
        catch
        {
            if(_poisoned||_submitted>_completed)
            {
                _quarantinedTextures.Add(resource);if(staging is not null){_quarantinedMeshes.Add(staging);staging=null;}
            }
            else DestroyTexture(resource);
            throw;
        }
        finally{if(staging is not null)DestroyMesh(staging);}
    }
    private MeshResource CreateStaging(byte[] bytes)
    {
        var staging=new MeshResource();
        try
        {
            var buffer=new BufferCreateInfo{SType=StructureType.BufferCreateInfo,Size=(ulong)bytes.Length,Usage=BufferUsageFlags.TransferSrcBit,SharingMode=SharingMode.Exclusive};
            Check(_vk.CreateBuffer(_device,in buffer,null,out staging.Buffer),"CreateUploadStaging");Created("buffer");
            _vk.GetBufferMemoryRequirements(_device,staging.Buffer,out MemoryRequirements requirements);
            var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit)};
            Check(_vk.AllocateMemory(_device,in allocate,null,out staging.Memory),"AllocateUploadStaging");staging.Allocation=requirements.Size;Allocated(staging.Allocation);
            Check(_vk.BindBufferMemory(_device,staging.Buffer,staging.Memory,0),"BindUploadStaging");void* mapped=null;
            Check(_vk.MapMemory(_device,staging.Memory,0,(ulong)bytes.Length,0,ref mapped),"MapUploadStaging");
            try{bytes.AsSpan().CopyTo(new Span<byte>(mapped,bytes.Length));}finally{_vk.UnmapMemory(_device,staging.Memory);}
            return staging;
        }
        catch{DestroyMesh(staging);throw;}
    }
    private void DestroyTexture(TextureResource texture)
    {
        if(texture.Pool.Handle!=0){_vk.DestroyDescriptorPool(_device,texture.Pool,null);Destroyed("descriptorPool");texture.Pool=default;
            if(texture.Set.Handle!=0){Destroyed("descriptorSet");texture.Set=default;}}
        if(texture.Sampler.Handle!=0){_vk.DestroySampler(_device,texture.Sampler,null);Destroyed("sampler");texture.Sampler=default;}
        if(texture.View.Handle!=0){_vk.DestroyImageView(_device,texture.View,null);Destroyed("imageView");texture.View=default;}
        if(texture.Image.Handle!=0){_vk.DestroyImage(_device,texture.Image,null);Destroyed("image");texture.Image=default;}
        if(texture.Memory.Handle!=0){_vk.FreeMemory(_device,texture.Memory,null);Freed(texture.Allocation);texture.Memory=default;}
    }
    private void BeginCommand()
    {
        Check(_vk.ResetCommandBuffer(_command,0),"ResetCommandBuffer");
        var begin=new CommandBufferBeginInfo{SType=StructureType.CommandBufferBeginInfo,Flags=CommandBufferUsageFlags.OneTimeSubmitBit};Check(_vk.BeginCommandBuffer(_command,in begin),"BeginCommandBuffer");
    }
    private void SubmitCommand()
    {
        Check(_vk.EndCommandBuffer(_command),"EndCommandBuffer");Fence fence=_fence;Check(_vk.ResetFences(_device,1,in fence),"ResetFences");
        CommandBuffer command=_command;var submit=new SubmitInfo{SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&command};
        Result result=_vk.QueueSubmit(_queue,1,in submit,_fence);
        if(result!=Result.Success){Poison("QueueSubmit: "+result);throw new SynchronizationFailure("RESTART_REQUIRED: "+_poisonReason);}
        _submitted=checked(_submitted+1);
    }
    private void WaitSubmitted()
    {
        if(_submitted==0)return;Fence fence=_fence;_fenceWaits++;
        Result result=_vk.WaitForFences(_device,1,in fence,true,10_000_000_000);
        if(result!=Result.Success){Poison("WaitForResourceFence: "+result);throw new SynchronizationFailure("RESTART_REQUIRED: "+_poisonReason);}
        _completed=_submitted;
    }
    private void Poison(string reason){_poisoned=true;_poisonReason=reason;}

    public byte[] Capture()
    {
        Owned();WaitSubmitted();BeginCommand();
        MeshResource mesh=_mesh??throw new InvalidOperationException("MESH_MISSING");TextureResource texture=_texture??throw new InvalidOperationException("TEXTURE_MISSING");
        var clear = new ClearValue { Color = new ClearColorValue(0.02f, 0.025f, 0.04f, 1f) };
        var pass = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = _renderPass, Framebuffer = _framebuffer,
            RenderArea = new(new(0, 0), new(Width, Height)), ClearValueCount = 1, PClearValues = &clear
        };
        _vk.CmdBeginRenderPass(_command, in pass, SubpassContents.Inline);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _pipeline);
        VkBuffer vertexBuffer=mesh.Buffer;ulong offset=0;_vk.CmdBindVertexBuffers(_command,0,1,in vertexBuffer,in offset);
        DescriptorSet descriptor=texture.Set;_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Graphics,_layout,0,1,in descriptor,0,null);
        _vk.CmdDraw(_command, mesh.Vertices, 1, 0, 0);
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
        SubmitCommand();mesh.LastUsed=_submitted;texture.LastUsed=_submitted;_pipelineLastUsed=_submitted;WaitSubmitted();
        void* mapped = null;
        Check(_vk.MapMemory(_device, _readbackMemory, 0, CaptureBytes, 0, ref mapped), "MapReadbackMemory");
        try { return new ReadOnlySpan<byte>(mapped, checked((int)CaptureBytes)).ToArray(); }
        finally { _vk.UnmapMemory(_device, _readbackMemory); }
    }

    public HotAssetExchange TryReplaceMesh(ReloadMesh mesh)
    {
        Owned();var watch=Stopwatch.StartNew();uint next=checked(RenderEpoch+1);HotNativeHandle[] oldHandles=ActiveHandles().Where(handle=>handle.Role=="mesh").ToArray();MeshResource? candidate=null;
        try{candidate=CreateMesh(mesh.ValidatedBytes());}
        catch(Exception error)when(error is not SynchronizationFailure && error is InvalidDataException or InvalidOperationException or OverflowException){return Rejected("rejected-mesh: "+error.Message,watch);}
        try{WaitSubmitted();}catch{DestroyMesh(candidate);throw;}
        MeshResource previous=_mesh!;long last=previous.LastUsed;_mesh=candidate;RenderEpoch=next;DestroyMesh(previous);
        return Accepted("mesh",last,watch,oldHandles);
    }
    public HotAssetExchange TryReplaceTexture(ReloadTexture texture)
    {
        Owned();var watch=Stopwatch.StartNew();uint next=checked(RenderEpoch+1);HotNativeHandle[] oldHandles=ActiveHandles().Where(handle=>handle.Role=="texture").ToArray();TextureResource? candidate=null;
        try{candidate=CreateTexture(texture,texture.ValidatedHashBytes());}
        catch(Exception error)when(error is not SynchronizationFailure && error is InvalidDataException or InvalidOperationException or OverflowException){return Rejected("rejected-texture: "+error.Message,watch);}
        try{WaitSubmitted();}catch{DestroyTexture(candidate);throw;}
        TextureResource previous=_texture!;long last=previous.LastUsed;_texture=candidate;RenderEpoch=next;DestroyTexture(previous);
        return Accepted("texture",last,watch,oldHandles);
    }
    public HotAssetExchange TryReplaceFragment(string path)
    {
        Owned();var watch=Stopwatch.StartNew();uint next=checked(RenderEpoch+1);HotNativeHandle[] oldHandles=ActiveHandles().Where(handle=>handle.Role=="shader").ToArray();
        SpirvAsset candidate;
        try { candidate = SpirvAsset.Read(path, 4); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        { return Rejected("rejected-before-driver: " + e.Message,watch); }
        Pipeline newPipeline;
        try { newPipeline = CreatePipeline(candidate); }
        catch (InvalidOperationException e)when(e is not SynchronizationFailure)
        { return Rejected("rejected-pipeline: " + e.Message,watch); }
        try { WaitSubmitted(); }
        catch { _vk.DestroyPipeline(_device,newPipeline,null);Destroyed("pipeline");throw; }
        Pipeline previous = _pipeline;
        _pipeline = newPipeline;
        _fragment = candidate;
        RenderEpoch=next;_vk.DestroyPipeline(_device,previous,null);Destroyed("pipeline");
        return Accepted("shader",_pipelineLastUsed,watch,oldHandles);
    }
    private HotAssetExchange Rejected(string code,Stopwatch watch)=>new(false,code,RenderEpoch,ActiveHashes,null,watch.Elapsed.TotalMilliseconds);
    private HotAssetExchange Accepted(string kind,long oldLastUsed,Stopwatch watch,HotNativeHandle[] oldHandles)=>new(true,"accepted-new-resource-after-real-fence",RenderEpoch,ActiveHashes,
        new(kind,oldLastUsed,_submitted,_completed,"Success",Resources().TotalLive,oldHandles),watch.Elapsed.TotalMilliseconds);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_device.Handle != 0)
        {
            Result idle=_vk.DeviceWaitIdle(_device);
            if(idle is not(Result.Success or Result.ErrorDeviceLost))
            {Poison("DeviceWaitIdle teardown: "+idle);throw new SynchronizationFailure("RESTART_REQUIRED_RESOURCES_RETAINED_UNTIL_PROCESS_EXIT: "+_poisonReason);}
            _completed=_submitted;
            foreach(MeshResource resource in _quarantinedMeshes)DestroyMesh(resource);
            foreach(TextureResource resource in _quarantinedTextures)DestroyTexture(resource);
            if(_mesh is not null)DestroyMesh(_mesh);
            if(_texture is not null)DestroyTexture(_texture);
            if (_fence.Handle != 0) _vk.DestroyFence(_device, _fence, null);
            if (_commandPool.Handle != 0) _vk.DestroyCommandPool(_device, _commandPool, null);
            if (_pipeline.Handle != 0) { _vk.DestroyPipeline(_device,_pipeline,null);Destroyed("pipeline");_pipeline=default; }
            if (_layout.Handle != 0) _vk.DestroyPipelineLayout(_device, _layout, null);
            if (_descriptorLayout.Handle != 0) _vk.DestroyDescriptorSetLayout(_device,_descriptorLayout,null);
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
