using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private void CreateLayouts()
    {
        DescriptorSetLayoutBinding* frame=stackalloc DescriptorSetLayoutBinding[3];frame[0]=new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit);frame[1]=new(1,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);frame[2]=new(2,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);
        var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=3,PBindings=frame};Check(_vk.CreateDescriptorSetLayout(_device,in create,null,out _frameLayout),"CreateFrameLayout");Created();
        DescriptorSetLayoutBinding* material=stackalloc DescriptorSetLayoutBinding[2];material[0]=new(0,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);material[1]=new(1,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);
        create.BindingCount=2;create.PBindings=material;Check(_vk.CreateDescriptorSetLayout(_device,in create,null,out _materialLayout),"CreateMaterialLayout");Created();
        DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[2];layouts[0]=_frameLayout;layouts[1]=_materialLayout;var pipeline=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=2,PSetLayouts=layouts};Check(_vk.CreatePipelineLayout(_device,in pipeline,null,out _pipelineLayout),"CreatePipelineLayout");Created();
        pipeline.SetLayoutCount=0;pipeline.PSetLayouts=null;Check(_vk.CreatePipelineLayout(_device,in pipeline,null,out _uiLayout),"CreateUiLayout");Created();
        var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Nearest,MinFilter=Filter.Nearest,MipmapMode=SamplerMipmapMode.Nearest,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge};Check(_vk.CreateSampler(_device,in sampler,null,out _sampler),"CreateSampler");Created();
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[3];sizes[0]=new(DescriptorType.UniformBuffer,2);sizes[1]=new(DescriptorType.SampledImage,2);sizes[2]=new(DescriptorType.Sampler,2);
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=2,PoolSizeCount=3,PPoolSizes=sizes};Check(_vk.CreateDescriptorPool(_device,in pool,null,out _framePool),"CreateFramePool");Created();
    }
    private void CreatePasses()
    {
        AttachmentDescription* attachments=stackalloc AttachmentDescription[3];
        attachments[0]=Attachment(_color.Format,ImageLayout.ColorAttachmentOptimal);attachments[1]=Attachment(Format.R32Uint,ImageLayout.ColorAttachmentOptimal);attachments[2]=Attachment(_depthFormat,ImageLayout.DepthStencilAttachmentOptimal);
        AttachmentReference* colors=stackalloc AttachmentReference[2];colors[0]=new(0,ImageLayout.ColorAttachmentOptimal);colors[1]=new(1,ImageLayout.ColorAttachmentOptimal);var depth=new AttachmentReference(2,ImageLayout.DepthStencilAttachmentOptimal);
        var subpass=new SubpassDescription{PipelineBindPoint=PipelineBindPoint.Graphics,ColorAttachmentCount=2,PColorAttachments=colors,PDepthStencilAttachment=&depth};var create=new RenderPassCreateInfo{SType=StructureType.RenderPassCreateInfo,AttachmentCount=3,PAttachments=attachments,SubpassCount=1,PSubpasses=&subpass};Check(_vk.CreateRenderPass(_device,in create,null,out _forwardPass),"CreateForwardPass");Created();
        ImageView* views=stackalloc ImageView[3];views[0]=_color.View;views[1]=_ids.View;views[2]=_depth.View;var fb=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_forwardPass,AttachmentCount=3,PAttachments=views,Width=_renderWidth,Height=_renderHeight,Layers=1};Check(_vk.CreateFramebuffer(_device,in fb,null,out _forwardFramebuffer),"CreateForwardFramebuffer");Created();
        var attachment=Attachment(_depthFormat,ImageLayout.DepthStencilAttachmentOptimal);depth.Attachment=0;subpass.ColorAttachmentCount=0;subpass.PColorAttachments=null;create.AttachmentCount=1;create.PAttachments=&attachment;Check(_vk.CreateRenderPass(_device,in create,null,out _shadowPass),"CreateShadowPass");Created();
    }
    private static AttachmentDescription Attachment(Format format,ImageLayout layout)=>new(){Format=format,Samples=SampleCountFlags.Count1Bit,LoadOp=AttachmentLoadOp.Clear,StoreOp=AttachmentStoreOp.Store,StencilLoadOp=AttachmentLoadOp.DontCare,StencilStoreOp=AttachmentStoreOp.DontCare,InitialLayout=layout,FinalLayout=layout};
    private void CreateShadow(uint size)
    {
        var target=new ShadowTarget();_shadows.Add(size,target);target.Image=Image(size,size,_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.DepthBit);
        ImageView view=target.Image.View;var fb=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_shadowPass,AttachmentCount=1,PAttachments=&view,Width=size,Height=size,Layers=1};Check(_vk.CreateFramebuffer(_device,in fb,null,out target.Framebuffer),"CreateShadowFramebuffer");Created();
        DescriptorSetLayout layout=_frameLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_framePool,DescriptorSetCount=1,PSetLayouts=&layout};Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.Set),"AllocateFrameSet");Created();
        var uniform=new DescriptorBufferInfo(_uniform.Handle,0,208);DescriptorImageInfo* images=stackalloc DescriptorImageInfo[2];images[0]=new(){ImageView=target.Image.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};images[1]=new(){Sampler=_sampler};WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[3];
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.UniformBuffer,PBufferInfo=&uniform};writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[0]};writes[2]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=2,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[1]};_vk.UpdateDescriptorSets(_device,3,writes,0,null);
    }
    private ShaderModule Module(SpirvAsset asset,bool candidate=false)
    {fixed(uint* words=asset.Words){var create=new ShaderModuleCreateInfo{SType=StructureType.ShaderModuleCreateInfo,CodeSize=(nuint)(asset.Words.Length*4),PCode=words};Result result=_vk.CreateShaderModule(_device,in create,null,out var module);if(candidate)CandidateCheck(result,"CreateModule");else Check(result,"CreateModule");Created();return module;}}
    private Pipeline Pipeline(SpirvAsset vertex,SpirvAsset? fragment,RenderPass pass,PipelineLayout layout,bool shadow,bool ui,bool candidate=false)
    {
        ShaderModule vs=default,fs=default;Pipeline pipeline=default;
        try
        {
            vs=Module(vertex,candidate);if(fragment is not null)fs=Module(fragment,candidate);byte* entry=stackalloc byte[]{(byte)'m',(byte)'a',(byte)'i',(byte)'n',0};PipelineShaderStageCreateInfo* stages=stackalloc PipelineShaderStageCreateInfo[2];stages[0]=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.VertexBit,Module=vs,PName=entry};stages[1]=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.FragmentBit,Module=fs,PName=entry};
            VertexInputBindingDescription* bindings=stackalloc VertexInputBindingDescription[2];bindings[0]=new(0,ui?24u:32u,VertexInputRate.Vertex);bindings[1]=new(1,160,VertexInputRate.Instance);
            VertexInputAttributeDescription* attrs=stackalloc VertexInputAttributeDescription[13];if(ui){attrs[0]=new(0,0,Format.R32G32Sfloat,0);attrs[1]=new(1,0,Format.R32G32B32A32Sfloat,8);}else
            {
                attrs[0]=new(0,0,Format.R32G32B32Sfloat,0);attrs[1]=new(1,0,Format.R32G32B32Sfloat,12);attrs[2]=new(2,0,Format.R32G32Sfloat,24);
                for(uint i=3;i<12;i++)attrs[i]=new(i,1,Format.R32G32B32A32Sfloat,(i-3)*16);attrs[12]=new(12,1,Format.R32Uint,144);
            }
            var input=new PipelineVertexInputStateCreateInfo{SType=StructureType.PipelineVertexInputStateCreateInfo,VertexBindingDescriptionCount=ui?1u:2u,PVertexBindingDescriptions=bindings,VertexAttributeDescriptionCount=ui?2u:13u,PVertexAttributeDescriptions=attrs};var assembly=new PipelineInputAssemblyStateCreateInfo{SType=StructureType.PipelineInputAssemblyStateCreateInfo,Topology=PrimitiveTopology.TriangleList};
            var viewport=new PipelineViewportStateCreateInfo{SType=StructureType.PipelineViewportStateCreateInfo,ViewportCount=1,ScissorCount=1};DynamicState* dynamic=stackalloc DynamicState[2];dynamic[0]=DynamicState.Viewport;dynamic[1]=DynamicState.Scissor;var dynamicState=new PipelineDynamicStateCreateInfo{SType=StructureType.PipelineDynamicStateCreateInfo,DynamicStateCount=2,PDynamicStates=dynamic};
            var raster=new PipelineRasterizationStateCreateInfo{SType=StructureType.PipelineRasterizationStateCreateInfo,PolygonMode=PolygonMode.Fill,CullMode=CullModeFlags.None,FrontFace=FrontFace.CounterClockwise,LineWidth=1};var multisample=new PipelineMultisampleStateCreateInfo{SType=StructureType.PipelineMultisampleStateCreateInfo,RasterizationSamples=SampleCountFlags.Count1Bit};
            var depth=new PipelineDepthStencilStateCreateInfo{SType=StructureType.PipelineDepthStencilStateCreateInfo,DepthTestEnable=!ui,DepthWriteEnable=!ui,DepthCompareOp=CompareOp.Less};PipelineColorBlendAttachmentState* blendAttachments=stackalloc PipelineColorBlendAttachmentState[2];blendAttachments[0]=new(){ColorWriteMask=ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit|ColorComponentFlags.ABit};blendAttachments[1]=new(){ColorWriteMask=ColorComponentFlags.RBit};var blend=new PipelineColorBlendStateCreateInfo{SType=StructureType.PipelineColorBlendStateCreateInfo,AttachmentCount=shadow?0u:2u,PAttachments=blendAttachments};
            var create=new GraphicsPipelineCreateInfo{SType=StructureType.GraphicsPipelineCreateInfo,StageCount=fragment is null?1u:2u,PStages=stages,PVertexInputState=&input,PInputAssemblyState=&assembly,PViewportState=&viewport,PRasterizationState=&raster,PMultisampleState=&multisample,PDepthStencilState=&depth,PColorBlendState=&blend,PDynamicState=&dynamicState,Layout=layout,RenderPass=pass,Subpass=0,BasePipelineIndex=-1};
            Result result=_vk.CreateGraphicsPipelines(_device,default,1,in create,null,out pipeline);if(pipeline.Handle!=0)Created();if(candidate)CandidateCheck(result,"CreateForwardPipeline");else Check(result,"CreateForwardPipeline");return pipeline;
        }
        catch{if(pipeline.Handle!=0){_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}throw;}
        finally{if(vs.Handle!=0){_vk.DestroyShaderModule(_device,vs,null);Destroyed();}if(fs.Handle!=0){_vk.DestroyShaderModule(_device,fs,null);Destroyed();}}
    }
}
