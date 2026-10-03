using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed record ForwardShaderPaths(string Vertex,string Fragment,string ShadowVertex,string UiVertex,string UiFragment,string ReflectionJson);
/// <summary>Opaque renderer-issued static asset handle. Native resource or asset epoch changes make old handles invalid.</summary>
public sealed class ForwardPreparedPreview
{
    internal ForwardRenderer Owner{get;}
    internal ForwardPreviewAssets Assets{get;}
    public string RunId=>Assets.RunId;
    public string BuildHash=>Assets.BuildHash;
    public string AssetHash=>Assets.AssetHash;
    public uint RenderEpoch=>Assets.RenderEpoch;
    internal ForwardPreparedPreview(ForwardRenderer owner,ForwardPreviewAssets assets){Owner=owner;Assets=assets;}
}
/// <summary>Bounded opaque Forward/PBR backend. All captured pixels/depth/IDs originate from GPU attachments.</summary>
public sealed unsafe partial class ForwardRenderer:IDisposable
{
    public const uint Width=256,Height=256;
    private readonly uint _renderWidth=Width,_renderHeight=Height;
    private readonly SystemVulkanContext _context;
    private readonly Vk _vk;
    private Instance _instance;private PhysicalDevice _physical;private Device _device;private Queue _queue;private Format _depthFormat;
    private CommandPool _commandPool;private CommandBuffer _command;private Fence _fence;private QueryPool _queries;
    private RenderPass _forwardPass,_shadowPass;private Framebuffer _forwardFramebuffer;private PipelineLayout _pipelineLayout,_uiLayout;private Pipeline _forwardPipeline,_shadowPipeline,_uiPipeline;
    private DescriptorSetLayout _frameLayout,_materialLayout;private DescriptorPool _framePool;private Sampler _sampler;
    private NativeImage _color=null!,_depth=null!,_ids=null!;
    private readonly Dictionary<uint,ShadowTarget> _shadows=[];
    private NativeBuffer _uniform=null!,_instances=null!,_ui=null!,_readback=null!;
    private readonly Dictionary<string,MeshTarget> _meshes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,MaterialTarget> _materials=new(StringComparer.Ordinal);
    private readonly List<MaterialTarget> _materialCandidates=[];
    private readonly List<NativeImage> _images=[];private readonly List<NativeBuffer> _buffers=[];
    private readonly PreparedRenderWorld _prepared=new(4096);
    private readonly List<ForwardBarrierExecution> _executedBarriers=[];
    private readonly List<ForwardReadbackCopy> _frameCopies=[];
    private ForwardReadbackObservation? _lastReadbackObservation;
    private ForwardPreparedPreview? _preparedPreview;
    private readonly List<ForwardSubmission> _submissions=[];
    private readonly SpirvAsset _vertex,_shadow,_uiVertex,_uiFragment;
    private SpirvAsset _fragment;
    private readonly int _ownerThread=Environment.CurrentManagedThreadId;
    private long _created,_destroyed,_allocation,_peakAllocation,_submitted,_completed;
    private bool _disposed,_poisoned;private string? _poisonReason;private float _timestampPeriod;private uint _timestampBits;
    private uint _subPixelPrecisionBits;
    public VulkanDeviceInfo DeviceInfo{get;private set;}=null!;
    public string ShaderLayoutJson{get;private set;}="";
    private sealed class NativeBuffer{public VkBuffer Handle;public DeviceMemory Memory;public ulong Bytes,Allocation;}
    private sealed class NativeImage{public Image Handle;public DeviceMemory Memory;public ImageView View;public ulong Allocation;public uint Width,Height;public Format Format;public ImageAspectFlags Aspect;}
    private sealed class ShadowTarget{public NativeImage Image=null!;public Framebuffer Framebuffer;public DescriptorSet Set;}
    private sealed class MeshTarget{public NativeBuffer Vertices=null!,Indices=null!;public uint IndexCount;public string Hash="";}
    private sealed class MaterialTarget{public NativeImage Image=null!;public DescriptorPool Pool;public DescriptorSet Set;public string Hash="";}
    private sealed class GpuFailure(string message):InvalidOperationException(message);
    public ForwardRenderer(ForwardShaderPaths paths):this(paths,null,null,null){}
    public ForwardRenderer(ForwardShaderPaths paths,RenderPipelineSettings? settings,RenderPipelineShaderPaths? pipelinePaths,FsrcnnModel? model=null)
    {
        if((settings is null)!=(pipelinePaths is null))throw new RenderContractException("PIPELINE_ARGUMENTS");
        settings?.Validate();_pipelineSettings=settings;_pipelinePaths=pipelinePaths;
        if(model is not null&&(settings is null||pipelinePaths?.NeuralCompute is null||settings.RenderWidth>256||settings.RenderHeight>256||settings.OutputWidth!=settings.RenderWidth*2||settings.OutputHeight!=settings.RenderHeight*2))throw new RenderContractException("NEURAL_PIPELINE_SHAPE");_neuralModel=model;
        if(settings is not null){_renderWidth=(uint)settings.RenderWidth;_renderHeight=(uint)settings.RenderHeight;}
        _vertex=SpirvAsset.Read(paths.Vertex,0);_fragment=SpirvAsset.Read(paths.Fragment,4);_shadow=SpirvAsset.Read(paths.ShadowVertex,0);_uiVertex=SpirvAsset.Read(paths.UiVertex,0);_uiFragment=SpirvAsset.Read(paths.UiFragment,4);
        ShaderLayoutJson=File.ReadAllText(paths.ReflectionJson);if(ShaderLayoutJson.Length>1024*1024)throw new RenderContractException("REFLECTION_SIZE");ForwardLayout.ValidateReflection(ShaderLayoutJson);
        _context=new();try{_vk=new(_context);}catch{_context.Dispose();throw;}
        try
        {
            CreateDevice();CreateCommands();CreateLayouts();
            _color=Image(_renderWidth,_renderHeight,settings is null?Format.R8G8B8A8Unorm:Format.R32G32B32A32Sfloat,ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.TransferSrcBit|ImageUsageFlags.SampledBit,ImageAspectFlags.ColorBit);
            _ids=Image(_renderWidth,_renderHeight,Format.R32Uint,ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.ColorBit);
            _depth=Image(_renderWidth,_renderHeight,_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.DepthBit);
            _uniform=Buffer(208,BufferUsageFlags.UniformBufferBit);_instances=Buffer(4096*160,BufferUsageFlags.VertexBufferBit);_ui=Buffer(512*6*24,BufferUsageFlags.VertexBufferBit);
            _readback=Buffer(Width*Height*(8+DepthBytes)+512*512*DepthBytes,BufferUsageFlags.TransferDstBit);
            CreatePasses();CreateShadow(512);CreateShadow(128);_forwardPipeline=Pipeline(_vertex,_fragment,_forwardPass,_pipelineLayout,false,false);_shadowPipeline=Pipeline(_shadow,null,_shadowPass,_pipelineLayout,true,false);_uiPipeline=Pipeline(_uiVertex,_uiFragment,_forwardPass,_uiLayout,false,true);
            if(_timestampBits>0){var create=new QueryPoolCreateInfo{SType=StructureType.QueryPoolCreateInfo,QueryType=QueryType.Timestamp,QueryCount=8};Check(_vk.CreateQueryPool(_device,in create,null,out _queries),"CreateQueryPool");Created();}
            if(settings is not null)CreateRenderPipeline();
        }
        catch{Dispose();throw;}
    }
    private uint DepthBytes=>_depthFormat==Format.D32Sfloat?4u:2u;
    private void Created()=>_created++;
    private void Destroyed()=>_destroyed++;
    private void Check(Result result,string name)
    {if(result==Result.Success)return;Poison(name+": "+result);throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);}
    private void Poison(string reason){_poisoned=true;_poisonReason=reason;}
    private static string VersionText(uint v)=>$"{(v>>22)&0x7f}.{(v>>12)&0x3ff}.{v&0xfff}";
    private void Own(){ObjectDisposedException.ThrowIf(_disposed,this);if(_poisoned)throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");}
    public ForwardNativeResources Resources()=>new(_created,_destroyed,_created-_destroyed,_allocation,_peakAllocation,_submitted,_completed,_poisoned,_poisonReason);
    public ForwardSubmission[] SubmissionLedger(){if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");return _submissions.ToArray();}
    public ForwardReadbackObservation? LastReadbackObservation()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        return _lastReadbackObservation is null?null:_lastReadbackObservation with{Copies=_lastReadbackObservation.Copies.ToArray()};
    }
    private uint MemoryType(uint permitted,MemoryPropertyFlags required)
    {_vk.GetPhysicalDeviceMemoryProperties(_physical,out var memory);for(uint i=0;i<memory.MemoryTypeCount;i++)if((permitted&(1u<<(int)i))!=0&&(memory.MemoryTypes[(int)i].PropertyFlags&required)==required)return i;throw new NotSupportedException("GPU_MEMORY_TYPE");}
    private NativeBuffer Buffer(ulong bytes,BufferUsageFlags usage)
    {
        var buffer=new NativeBuffer{Bytes=bytes};_buffers.Add(buffer);
        var create=new BufferCreateInfo{SType=StructureType.BufferCreateInfo,Size=bytes,Usage=usage,SharingMode=SharingMode.Exclusive};Check(_vk.CreateBuffer(_device,in create,null,out buffer.Handle),"CreateBuffer");Created();
        _vk.GetBufferMemoryRequirements(_device,buffer.Handle,out var requirements);var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit)};
        Check(_vk.AllocateMemory(_device,in allocate,null,out buffer.Memory),"AllocateBufferMemory");Created();buffer.Allocation=requirements.Size;AddAllocation(requirements.Size);Check(_vk.BindBufferMemory(_device,buffer.Handle,buffer.Memory,0),"BindBuffer");return buffer;
    }
    private NativeImage Image(uint width,uint height,Format format,ImageUsageFlags usage,ImageAspectFlags aspect)
    {
        var image=new NativeImage{Width=width,Height=height,Format=format,Aspect=aspect};_images.Add(image);
        var create=new ImageCreateInfo{SType=StructureType.ImageCreateInfo,ImageType=ImageType.Type2D,Format=format,Extent=new(width,height,1),MipLevels=1,ArrayLayers=1,Samples=SampleCountFlags.Count1Bit,Tiling=ImageTiling.Optimal,Usage=usage,SharingMode=SharingMode.Exclusive,InitialLayout=ImageLayout.Undefined};
        Check(_vk.CreateImage(_device,in create,null,out image.Handle),"CreateImage");Created();_vk.GetImageMemoryRequirements(_device,image.Handle,out var requirements);
        var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.DeviceLocalBit)};
        Check(_vk.AllocateMemory(_device,in allocate,null,out image.Memory),"AllocateImageMemory");Created();image.Allocation=requirements.Size;AddAllocation(requirements.Size);Check(_vk.BindImageMemory(_device,image.Handle,image.Memory,0),"BindImage");
        var view=new ImageViewCreateInfo{SType=StructureType.ImageViewCreateInfo,Image=image.Handle,ViewType=ImageViewType.Type2D,Format=format,SubresourceRange=new(aspect,0,1,0,1)};Check(_vk.CreateImageView(_device,in view,null,out image.View),"CreateView");Created();return image;
    }
    private void AddAllocation(ulong bytes){_allocation=checked(_allocation+(long)bytes);_peakAllocation=Math.Max(_allocation,_peakAllocation);}
    private void Free(NativeBuffer buffer)
    {if(buffer.Handle.Handle!=0){_vk.DestroyBuffer(_device,buffer.Handle,null);Destroyed();buffer.Handle=default;}if(buffer.Memory.Handle!=0){_vk.FreeMemory(_device,buffer.Memory,null);Destroyed();_allocation-=(long)buffer.Allocation;buffer.Memory=default;}_buffers.Remove(buffer);}
    private void Free(NativeImage image)
    {if(image.View.Handle!=0){_vk.DestroyImageView(_device,image.View,null);Destroyed();image.View=default;}if(image.Handle.Handle!=0){_vk.DestroyImage(_device,image.Handle,null);Destroyed();image.Handle=default;}if(image.Memory.Handle!=0){_vk.FreeMemory(_device,image.Memory,null);Destroyed();_allocation-=(long)image.Allocation;image.Memory=default;}_images.Remove(image);}
    private void Write(NativeBuffer buffer,ReadOnlySpan<byte> bytes)
    {if((ulong)bytes.Length>buffer.Bytes)throw new RenderContractException("GPU_BUFFER_BOUNDS");void* mapped=null;Check(_vk.MapMemory(_device,buffer.Memory,0,buffer.Bytes,0,ref mapped),"MapWrite");try{bytes.CopyTo(new Span<byte>(mapped,bytes.Length));}finally{_vk.UnmapMemory(_device,buffer.Memory);}}
    private void CreateCommands()
    {
        var create=new CommandPoolCreateInfo{SType=StructureType.CommandPoolCreateInfo,QueueFamilyIndex=DeviceInfo.QueueFamily,Flags=CommandPoolCreateFlags.ResetCommandBufferBit};Check(_vk.CreateCommandPool(_device,in create,null,out _commandPool),"CreateCommandPool");Created();
        var allocate=new CommandBufferAllocateInfo{SType=StructureType.CommandBufferAllocateInfo,CommandPool=_commandPool,Level=CommandBufferLevel.Primary,CommandBufferCount=1};Check(_vk.AllocateCommandBuffers(_device,in allocate,out _command),"AllocateCommandBuffer");
        var fence=new FenceCreateInfo{SType=StructureType.FenceCreateInfo};Check(_vk.CreateFence(_device,in fence,null,out _fence),"CreateFence");Created();
    }
    private void Begin(){Check(_vk.ResetCommandBuffer(_command,0),"ResetCommandBuffer");var begin=new CommandBufferBeginInfo{SType=StructureType.CommandBufferBeginInfo,Flags=CommandBufferUsageFlags.OneTimeSubmitBit};Check(_vk.BeginCommandBuffer(_command,in begin),"BeginCommandBuffer");}
    private void Submit()
    {Check(_vk.EndCommandBuffer(_command),"EndCommandBuffer");Fence fence=_fence;Check(_vk.ResetFences(_device,1,in fence),"ResetFence");CommandBuffer command=_command;var submit=new SubmitInfo{SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&command};Result result=_vk.QueueSubmit(_queue,1,in submit,_fence);if(result!=Result.Success){Poison("QueueSubmit: "+result);throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);}_submitted++;Wait();}
    private void Wait()
    {if(_submitted==0||_submitted==_completed)return;Fence fence=_fence;Result result=_vk.WaitForFences(_device,1,in fence,true,10_000_000_000);_submissions.Add(new(_submitted,_fence.Handle,(int)result,result==Result.Success));if(_submissions.Count>512)_submissions.RemoveAt(0);if(result!=Result.Success){Poison("Fence: "+result);throw new GpuFailure("RESTART_REQUIRED: "+_poisonReason);}_completed=_submitted;}
    public void Dispose()
    {
        if(_disposed)return;if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");_disposed=true;
        if(_device.Handle!=0)
        {
            Result result=_vk.DeviceWaitIdle(_device);_developmentIdleResult=(int)result;if(result is not(Result.Success or Result.ErrorDeviceLost)){Poison("TEARDOWN_UNSAFE: "+result);throw new GpuFailure("RESTART_REQUIRED_RESOURCES_RETAINED_UNTIL_PROCESS_EXIT");}if(result==Result.Success){_completed=_submitted;_developmentTeardownFenceClaim=true;}else Poison("DeviceWaitIdle: "+result+"; terminal device teardown without completed-fence claim");
            foreach(var material in _materials.Values.Concat(_materialCandidates))FreeMaterialDescriptors(material);
            DestroyRenderPipeline();
            if(_framePool.Handle!=0){_vk.DestroyDescriptorPool(_device,_framePool,null);Destroyed();foreach(var target in _shadows.Values)if(target.Set.Handle!=0)Destroyed();}
            foreach(var target in _shadows.Values)if(target.Framebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,target.Framebuffer,null);Destroyed();}
            if(_forwardFramebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,_forwardFramebuffer,null);Destroyed();}
            foreach(var pipeline in new[]{_forwardPipeline,_shadowPipeline,_uiPipeline})if(pipeline.Handle!=0){_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}
            foreach(var pipeline in _reloadPipelineQuarantine)if(pipeline.Handle!=0){_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}
            foreach(var layout in new[]{_pipelineLayout,_uiLayout})if(layout.Handle!=0){_vk.DestroyPipelineLayout(_device,layout,null);Destroyed();}
            foreach(var pass in new[]{_forwardPass,_shadowPass})if(pass.Handle!=0){_vk.DestroyRenderPass(_device,pass,null);Destroyed();}
            foreach(var layout in new[]{_frameLayout,_materialLayout})if(layout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,layout,null);Destroyed();}
            if(_sampler.Handle!=0){_vk.DestroySampler(_device,_sampler,null);Destroyed();}
            if(_queries.Handle!=0){_vk.DestroyQueryPool(_device,_queries,null);Destroyed();}
            if(_fence.Handle!=0){_vk.DestroyFence(_device,_fence,null);Destroyed();}if(_commandPool.Handle!=0){_vk.DestroyCommandPool(_device,_commandPool,null);Destroyed();}
            foreach(var buffer in _buffers.ToArray())Free(buffer);foreach(var image in _images.ToArray())Free(image);_vk.DestroyDevice(_device,null);Destroyed();_developmentDeviceDestroyed=true;_assetRegistry.ClearActive();
        }
        if(_instance.Handle!=0){_vk.DestroyInstance(_instance,null);Destroyed();}_vk.Dispose();_context.Dispose();
    }
    private void FreeMaterialDescriptors(MaterialTarget material)
    {if(material.Pool.Handle!=0){_vk.DestroyDescriptorPool(_device,material.Pool,null);Destroyed();material.Pool=default;if(material.Set.Handle!=0){Destroyed();material.Set=default;}}}
}
