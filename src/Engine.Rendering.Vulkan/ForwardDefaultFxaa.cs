using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private NativeImage? _defaultFxaaOutput;
    private NativeBuffer? _defaultFxaaPacked;
    private DescriptorSetLayout _defaultFxaaDescriptors;
    private DescriptorPool _defaultFxaaPool;
    private DescriptorSet _defaultFxaaSet;
    private PipelineLayout _defaultFxaaLayout;
    private Pipeline _defaultFxaaPipeline;
    private string _defaultFxaaHash = "";

    private void CreateDefaultFxaa()
    {
        var asset=SpirvAsset.Read(_defaultFxaaShaderPath!,5);_defaultFxaaHash=asset.Sha256;
        const string expected="7675b4b85dbaf996f038955fc7859f716242fe4d41acc67b580dd9c73e930cf7";
        if(!string.Equals(asset.Sha256,expected,StringComparison.OrdinalIgnoreCase))
            throw new RenderContractException("FORWARD_FXAA_SHADER_UNSUPPORTED", "Use the matching fixed forward-fxaa.comp.spv product.");
        if (_pipelineSettings is null)
            _defaultFxaaOutput=Image(_renderWidth,_renderHeight,Format.R8G8B8A8Unorm,
                ImageUsageFlags.TransferDstBit|ImageUsageFlags.TransferSrcBit|ImageUsageFlags.ColorAttachmentBit,
                ImageAspectFlags.ColorBit,mutableSrgb:_overlayShaderPaths is not null);
        _defaultFxaaPacked=Buffer((ulong)_renderWidth*_renderHeight*4,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit);
        DescriptorSetLayoutBinding* bindings=stackalloc DescriptorSetLayoutBinding[2];
        bindings[0]=new(0,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);
        bindings[1]=new(1,DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
        var descriptorInfo=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=2,PBindings=bindings};
        Check(CreateBudgetDescriptorSetLayout(_device,in descriptorInfo,null,out _defaultFxaaDescriptors),"CreateForwardFxaaDescriptors");Created();
        var range=new PushConstantRange(ShaderStageFlags.ComputeBit,0,8);var descriptor=_defaultFxaaDescriptors;
        var layoutInfo=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&descriptor,PushConstantRangeCount=1,PPushConstantRanges=&range};
        Check(CreateBudgetPipelineLayout(_device,in layoutInfo,null,out _defaultFxaaLayout),"CreateForwardFxaaLayout");Created();
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[2];sizes[0]=new(DescriptorType.SampledImage,1);sizes[1]=new(DescriptorType.StorageBuffer,1);
        var poolInfo=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=sizes};
        Check(CreateBudgetDescriptorPool(_device,in poolInfo,null,out _defaultFxaaPool),"CreateForwardFxaaPool");Created();
        var allocation=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_defaultFxaaPool,DescriptorSetCount=1,PSetLayouts=&descriptor};
        Check(_vk.AllocateDescriptorSets(_device,in allocation,out _defaultFxaaSet),"AllocateForwardFxaaSet");Created();
        var image=new DescriptorImageInfo{ImageView=_color.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};
        var buffer=new DescriptorBufferInfo(_defaultFxaaPacked.Handle,0,_defaultFxaaPacked.Bytes);
        WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[2];
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=_defaultFxaaSet,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&image};
        writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=_defaultFxaaSet,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffer};
        _vk.UpdateDescriptorSets(_device,2,writes,0,null);
        _defaultFxaaPipeline=ComputePipeline(asset,_defaultFxaaLayout);
    }

    private CompiledRenderGraph DefaultFxaaGraph(bool colorOnly)
    {
        var graph=RenderGraphCompiler.Compile(new(
            [new("shadow","depth","D32_SFLOAT",false,null),new("color","color","RGBA8_UNORM",false,null),
             new("depth","depth","D32_SFLOAT",false,null),new("objectId","color","R32_UINT",false,null),
             new("fxaa-packed","buffer","uint32",false,null),new("fxaa-output","color","RGBA8_UNORM",false,null),new("readback","buffer","packed",false,null)],
            [new("shadow-pass","Directional shadow depth",[new("shadow","depth-write")],[],"ForwardRenderer.RecordShadow",_shadow.Sha256),
             new("forward-pass","GGX forward / instances / UI",[new("shadow","sampled-read"),new("color","color-write"),new("depth","depth-write"),new("objectId","color-write")],["shadow-pass"],"ForwardRenderer.RecordForward",_fragment.Sha256),
             new("forward-fxaa-pass","FXAA on encoded Forward color and legacy UI",[new("color","compute-sampled-read"),new("fxaa-packed","compute-write")],["forward-pass"],"ForwardRenderer.RecordDefaultFxaa",_defaultFxaaHash),
             new("forward-fxaa-copy","FXAA packed buffer to image",[new("fxaa-packed","transfer-read"),new("fxaa-output","transfer-write")],["forward-fxaa-pass"],"ForwardRenderer.CopyDefaultFxaa",_defaultFxaaHash),
             new("readback-pass",colorOnly?"Color preview copy":"Color / Depth / ObjectId / Shadow copy",colorOnly?[new("fxaa-output","transfer-read"),new("readback","transfer-write")]:[new("fxaa-output","transfer-read"),new("depth","transfer-read"),new("objectId","transfer-read"),new("shadow","transfer-read"),new("readback","transfer-write")],["forward-fxaa-copy"],"ForwardRenderer.RecordReadback",""),
             new("host-pass","Fence / host readback",[new("readback","host-read")],["readback-pass"],"ForwardRenderer.Capture","")]));
        return graph with{Scope=graph.Scope+" FXAA covers the legacy Forward UI rectangles; separately composed UI overlay remains sharp and is applied afterwards."};
    }
    private void RecordDefaultFxaa()
    {
        uint* extent=stackalloc uint[2]{_renderWidth,_renderHeight};DescriptorSet set=_defaultFxaaSet;
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_defaultFxaaPipeline);
        _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_defaultFxaaLayout,0,1,in set,0,null);
        _vk.CmdPushConstants(_command,_defaultFxaaLayout,ShaderStageFlags.ComputeBit,0,8,extent);
        BudgetDispatch(_command,(_renderWidth+7)/8,(_renderHeight+7)/8,1);
    }
    private void CopyDefaultFxaa()
    {
        var image=_defaultFxaaOutput!;var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(image.Width,image.Height,1)};
        _vk.CmdCopyBufferToImage(_command,_defaultFxaaPacked!.Handle,image.Handle,ImageLayout.TransferDstOptimal,1,in copy);
    }
    private void DestroyDefaultFxaa()
    {
        if(_defaultFxaaPipeline.Handle!=0){_vk.DestroyPipeline(_device,_defaultFxaaPipeline,null);Destroyed();}
        if(_defaultFxaaPool.Handle!=0){_vk.DestroyDescriptorPool(_device,_defaultFxaaPool,null);Destroyed();if(_defaultFxaaSet.Handle!=0)Destroyed();}
        if(_defaultFxaaLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_defaultFxaaLayout,null);Destroyed();}
        if(_defaultFxaaDescriptors.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_defaultFxaaDescriptors,null);Destroyed();}
    }
}
