using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private void CreateLayouts()
    {
        DescriptorSetLayoutBinding* frame=stackalloc DescriptorSetLayoutBinding[8];frame[0]=new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit);frame[1]=new(1,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);frame[2]=new(2,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);frame[3]=new(3,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);frame[4]=new(4,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit);
        uint frameBindings=UsesTransparentTemporal?5u:UsesOpaqueDepthPhase||_mayReadOpaqueViewDepth?4u:3u;
        if(_mayReadOpaqueColor)frame[frameBindings++]=new(MaterialSceneSampling.ColorBinding,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
        if(_threeVolumeMips)frame[frameBindings++]=new(MaterialSceneSampling.VolumeSamplerBinding,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);
        if(_mayResolveVolume)frame[frameBindings++]=new(MaterialSceneSampling.ResolvedVolumeBinding,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
        var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=frameBindings,PBindings=frame};Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out _frameLayout),"CreateFrameLayout");Created();
        DescriptorSetLayoutBinding* material=stackalloc DescriptorSetLayoutBinding[2];material[0]=new(0,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);material[1]=new(1,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);
        create.BindingCount=2;create.PBindings=material;Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out _materialLayout),"CreateMaterialLayout");Created();
        DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[2];layouts[0]=_frameLayout;layouts[1]=_materialLayout;var pipeline=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=2,PSetLayouts=layouts};
        var sceneRange=SceneReadPushRange;ConfigureSceneReadPushRange(ref pipeline,&sceneRange);
        Check(CreateBudgetPipelineLayout(_device,in pipeline,null,out _pipelineLayout),"CreatePipelineLayout");Created();
        RememberForwardLightLayout(_pipelineLayout, in pipeline);
        pipeline.SetLayoutCount=0;pipeline.PSetLayouts=null;pipeline.PushConstantRangeCount=0;pipeline.PPushConstantRanges=null;Check(CreateBudgetPipelineLayout(_device,in pipeline,null,out _uiLayout),"CreateUiLayout");Created();
        var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Nearest,MinFilter=Filter.Nearest,MipmapMode=SamplerMipmapMode.Nearest,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge};Check(_vk.CreateSampler(_device,in sampler,null,out _sampler),"CreateSampler");Created();
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[3];sizes[0]=new(DescriptorType.UniformBuffer,UsesTransparentTemporal?4u:2u);sizes[1]=new(DescriptorType.SampledImage,(UsesOpaqueDepthPhase||_mayReadOpaqueViewDepth?4u:2u)+(_mayReadOpaqueColor?2u:0u));sizes[2]=new(DescriptorType.Sampler,2);
        if (_threeVolumeMips) sizes[2].DescriptorCount += 2;
        if (_mayResolveVolume) sizes[1].DescriptorCount += 2;
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=2,PoolSizeCount=3,PPoolSizes=sizes};Check(CreateBudgetDescriptorPool(_device,in pool,null,out _framePool),"CreateFramePool");Created();
    }
    private void CreatePasses()
    {
        uint count=UsesForwardSurfaceData?4u:3u,depthIndex=count-1;
        AttachmentDescription* attachments=stackalloc AttachmentDescription[7];
        attachments[0]=Attachment(_color.Format,ImageLayout.ColorAttachmentOptimal);attachments[1]=Attachment(Format.R32Uint,ImageLayout.ColorAttachmentOptimal);attachments[depthIndex]=Attachment(_mainDepthFormat,ImageLayout.DepthStencilAttachmentOptimal);if(UsesStencil){attachments[depthIndex].StencilLoadOp=AttachmentLoadOp.Clear;attachments[depthIndex].StencilStoreOp=AttachmentStoreOp.Store;}
        if(UsesForwardSurfaceData)attachments[2]=Attachment(_surfaceData!.Format,ImageLayout.ColorAttachmentOptimal);
        AttachmentReference* colors=stackalloc AttachmentReference[6];colors[0]=new(0,ImageLayout.ColorAttachmentOptimal);colors[1]=new(1,ImageLayout.ColorAttachmentOptimal);colors[2]=new(2,ImageLayout.ColorAttachmentOptimal);var depth=new AttachmentReference(depthIndex,ImageLayout.DepthStencilAttachmentOptimal);
        uint colorCount = count - 1;
        if (_rasterOutputs.Length != 0)
        {
            if (!UsesForwardSurfaceData) colors[2].Attachment = uint.MaxValue; // VK_ATTACHMENT_UNUSED
            for (uint index = 0; index < _rasterOutputs.Length; index++)
            {
                attachments[count + index] = Attachment(_authoredImages[_rasterOutputs[index].Resource].Format, ImageLayout.ColorAttachmentOptimal);
                colors[RasterOutputBase + index] = new(count + index, ImageLayout.ColorAttachmentOptimal);
            }
            colorCount = RasterOutputBase + (uint)_rasterOutputs.Length;
            count += (uint)_rasterOutputs.Length;
        }
        var subpass=new SubpassDescription{PipelineBindPoint=PipelineBindPoint.Graphics,ColorAttachmentCount=colorCount,PColorAttachments=colors,PDepthStencilAttachment=&depth};var create=new RenderPassCreateInfo{SType=StructureType.RenderPassCreateInfo,AttachmentCount=count,PAttachments=attachments,SubpassCount=1,PSubpasses=&subpass};
        if(Msaa!=RenderMsaaSamples.Disabled)CreateMultisampleForwardPass();
        else
        {
            Check(_vk.CreateRenderPass(_device,in create,null,out _forwardPass),"CreateForwardPass");Created();
            ImageView* views=stackalloc ImageView[7];views[0]=_color.View;views[1]=_ids.View;views[depthIndex]=_depth.AttachmentView;if(UsesForwardSurfaceData)views[2]=_surfaceData!.View;
            for (uint index = 0; index < _rasterOutputs.Length; index++)
                views[depthIndex + 1 + index] = _authoredImages[_rasterOutputs[index].Resource].View;
            var fb=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_forwardPass,AttachmentCount=count,PAttachments=views,Width=_color.Width,Height=_color.Height,Layers=1};Check(_vk.CreateFramebuffer(_device,in fb,null,out _forwardFramebuffer),"CreateForwardFramebuffer");Created();
        }
        var attachment=Attachment(_depthFormat,ImageLayout.DepthStencilAttachmentOptimal);depth.Attachment=0;subpass.ColorAttachmentCount=0;subpass.PColorAttachments=null;create.AttachmentCount=1;create.PAttachments=&attachment;Check(_vk.CreateRenderPass(_device,in create,null,out _shadowPass),"CreateShadowPass");Created();
    }
    private static AttachmentDescription Attachment(Format format,ImageLayout layout)=>new(){Format=format,Samples=SampleCountFlags.Count1Bit,LoadOp=AttachmentLoadOp.Clear,StoreOp=AttachmentStoreOp.Store,StencilLoadOp=AttachmentLoadOp.DontCare,StencilStoreOp=AttachmentStoreOp.DontCare,InitialLayout=layout,FinalLayout=layout};
    private void CreateShadow(uint size)
    {
        uint extent=CompactDeferredAllocations?1u:size;
        var target=new ShadowTarget();_shadows.Add(size,target);target.Image=BorrowResizeImage(_developmentDonor?._shadows.GetValueOrDefault(size)?.Image)
            ?? Image(extent,extent,_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.DepthBit);
        ImageView view=target.Image.View;var fb=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_shadowPass,AttachmentCount=1,PAttachments=&view,Width=extent,Height=extent,Layers=1};Check(_vk.CreateFramebuffer(_device,in fb,null,out target.Framebuffer),"CreateShadowFramebuffer");Created();
        DescriptorSetLayout layout=_frameLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_framePool,DescriptorSetCount=1,PSetLayouts=&layout};Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.Set),"AllocateFrameSet");Created();
        var uniform=new DescriptorBufferInfo(_uniform.Handle,0,ColorFrameBytes);DescriptorImageInfo* images=stackalloc DescriptorImageInfo[3];images[0]=new(){ImageView=target.Image.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};images[1]=new(){Sampler=_sampler};images[2]=new(){ImageView=_opaqueDepth?.View??default,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[5];
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.UniformBuffer,PBufferInfo=&uniform};writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[0]};writes[2]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=2,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[1]};writes[3]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=3,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[2]};if(UsesTransparentTemporal){var prior=new DescriptorBufferInfo(_transparentPreviousView!.Handle,0,112);writes[4]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=4,DescriptorCount=1,DescriptorType=DescriptorType.UniformBuffer,PBufferInfo=&prior};_vk.UpdateDescriptorSets(_device,5,writes,0,null);}else _vk.UpdateDescriptorSets(_device,UsesOpaqueDepthPhase?4u:3u,writes,0,null);
    }
    private ShaderModule Module(SpirvAsset asset,bool candidate=false)
    {ValidateModuleWorkgroup(asset);fixed(uint* words=asset.Words){var create=new ShaderModuleCreateInfo{SType=StructureType.ShaderModuleCreateInfo,CodeSize=(nuint)(asset.Words.Length*4),PCode=words};long timing=InitializationStart();Result result=_vk.CreateShaderModule(_device,in create,null,out var module);InitializationEnd("shader-module",timing,asset.Sha256);if(candidate)CandidateCheck(result,"CreateModule");else Check(result,"CreateModule");Created();return module;}}
    private Pipeline Pipeline(SpirvAsset vertex,SpirvAsset? fragment,RenderPass pass,PipelineLayout layout,bool shadow,bool ui,bool candidate=false,uint surfaceAttachmentCount=0,ForwardMaterialBlend materialBlend=ForwardMaterialBlend.Opaque,bool transparentTemporal=false,bool deformationMotion=false,bool imageUi=false,bool sceneBackground=false,bool tangentInput=false,bool attributeOffsets=false,
        RasterPipelineState rasterState=default, string? facingFragment=null, SpirvAsset? facingAsset=null, MaterialShaderPackage? sceneLightShader=null,
        bool resolveGuides=false, bool threeTransparent=false
#if SHADER_DEVELOPMENT_WORKER
        ,bool background=false
#endif
        )
    {
        ShaderModule vs=default,fs=default;Pipeline pipeline=default;
        var sourceFragment = fragment;
        bool multisampledForward=!resolveGuides&&(pass.Handle==_forwardPass.Handle||(_transparentPass.Handle!=0&&pass.Handle==_transparentPass.Handle));
        // Three offscreen passes keep the shader's interpolation decorations.
        // Forcing centroid there changes derivatives at partially covered pixels.
        var samples = rasterState.Resolve.Enabled ? rasterState.Resolve.Samples :
            multisampledForward ? ForwardSampleCount : SampleCountFlags.Count1Bit;
        if ((!rasterState.Resolve.Enabled || rasterState.Resolve.Main) && samples != SampleCountFlags.Count1Bit && !ui && !sceneBackground)
            fragment = fragment?.WithCentroidInputs();
        bool colorExperiment = rasterState.DepthPhase == ColorDepthPhase.Disabled && _profileColorExperiment is not null && fragment is not null && !shadow && !ui && !sceneBackground &&
            !resolveGuides && surfaceAttachmentCount == 0 && materialBlend == ForwardMaterialBlend.Opaque &&
            !UsesForwardSurfaceData && (pass.Handle == _forwardPass.Handle || pass.Handle == _offscreenViewPass.Handle ||
                pass.Handle == _offscreenViewDepthPass.Handle || pass.Handle == _fullColorCubePass.Handle);
        if (colorExperiment) fragment = ColorExperimentFragment(fragment!);
        if (threeTransparent && _profileColorExperiment == "three-transparent-constant" && pass.Handle == _forwardPass.Handle &&
            rasterState.ColorBlend is { Enabled: true } && !rasterState.AlphaToCoverage)
            fragment = ConstantTransparentFragment.Value;
        try
        {
#if SHADER_DEVELOPMENT_WORKER
            vs=background?BackgroundMaterialModule(vertex):Module(vertex,candidate);if(fragment is not null)fs=background?BackgroundMaterialModule(fragment):Module(fragment,candidate);
#else
            vs=Module(vertex,candidate);if(fragment is not null)fs=Module(fragment,candidate);
#endif
            byte* entry=stackalloc byte[]{(byte)'m',(byte)'a',(byte)'i',(byte)'n',0};PipelineShaderStageCreateInfo* stages=stackalloc PipelineShaderStageCreateInfo[2];stages[0]=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.VertexBit,Module=vs,PName=entry};stages[1]=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.FragmentBit,Module=fs,PName=entry};
            uint coverageEnabled = 1;
            var coverageEntry = new SpecializationMapEntry(0, 0, sizeof(uint));
            var coverageInfo = new SpecializationInfo { MapEntryCount = 1, PMapEntries = &coverageEntry,
                DataSize = sizeof(uint), PData = &coverageEnabled };
            if (rasterState.AlphaToCoverage && fragment?.Path != "profile-constant-color") stages[1].PSpecializationInfo = &coverageInfo;
            if(deformationMotion&&(shadow||ui||surfaceAttachmentCount==0))throw new RenderContractException("GBUFFER_DEFORMATION_PIPELINE");
            VertexInputBindingDescription* bindings=stackalloc VertexInputBindingDescription[3];bindings[0]=new(0,ui&&!imageUi?24u:32u,VertexInputRate.Vertex);bindings[1]=new(1,160,VertexInputRate.Instance);
            bool extraVertex = deformationMotion || tangentInput;
            if(extraVertex)bindings[2]=new(2,16,VertexInputRate.Vertex);
            if (attributeOffsets) ValidateVertexAttributeLocation();
            VertexInputAttributeDescription* attrs=stackalloc VertexInputAttributeDescription[15];if(ui){attrs[0]=new(0,0,Format.R32G32Sfloat,0);attrs[1]=new(1,0,Format.R32G32B32A32Sfloat,8);if(imageUi)attrs[2]=new(2,0,Format.R32G32Sfloat,24);}else
            {
                attrs[0]=new(0,0,Format.R32G32B32Sfloat,0);attrs[1]=new(1,0,Format.R32G32B32Sfloat,12);attrs[2]=new(2,0,Format.R32G32Sfloat,24);
                for(uint i=3;i<12;i++)attrs[i]=new(i,1,Format.R32G32B32A32Sfloat,(i-3)*16);attrs[12]=new(12,1,Format.R32Uint,144);
                if(extraVertex)attrs[13]=new(13,2,Format.R32G32B32A32Sfloat,0);
                if (attributeOffsets) attrs[extraVertex ? 14 : 13] = new(MaterialAttributeInputs.Location, 1, Format.R32G32B32Uint, 148);
            }
            uint attributeCount = sceneBackground ? 0u : ui ? (imageUi ? 3u : 2u) : (extraVertex ? 14u : 13u) + (attributeOffsets ? 1u : 0u);
            if (attributeCount > _deviceLimits.MaxVertexInputAttributes)
                throw new RenderContractException("FORWARD_VERTEX_INPUT_ATTRIBUTES", $"Need {attributeCount} vertex attributes; maxVertexInputAttributes={_deviceLimits.MaxVertexInputAttributes}.");
            var input=new PipelineVertexInputStateCreateInfo{SType=StructureType.PipelineVertexInputStateCreateInfo,VertexBindingDescriptionCount=sceneBackground?0u:ui?1u:extraVertex?3u:2u,PVertexBindingDescriptions=bindings,VertexAttributeDescriptionCount=attributeCount,PVertexAttributeDescriptions=attrs};var assembly=new PipelineInputAssemblyStateCreateInfo{SType=StructureType.PipelineInputAssemblyStateCreateInfo,Topology=PrimitiveTopology.TriangleList};
            var viewport=new PipelineViewportStateCreateInfo{SType=StructureType.PipelineViewportStateCreateInfo,ViewportCount=1,ScissorCount=1};DynamicState* dynamic=stackalloc DynamicState[2];dynamic[0]=DynamicState.Viewport;dynamic[1]=DynamicState.Scissor;var dynamicState=new PipelineDynamicStateCreateInfo{SType=StructureType.PipelineDynamicStateCreateInfo,DynamicStateCount=2,PDynamicStates=dynamic};
            var raster=new PipelineRasterizationStateCreateInfo{SType=StructureType.PipelineRasterizationStateCreateInfo,PolygonMode=rasterState.Wireframe?PolygonMode.Line:PolygonMode.Fill,CullMode=RasterCull(rasterState.Side),FrontFace=rasterState.Mirrored?FrontFace.Clockwise:FrontFace.CounterClockwise,LineWidth=1};
            var multisample=new PipelineMultisampleStateCreateInfo{SType=StructureType.PipelineMultisampleStateCreateInfo,RasterizationSamples=samples};
            multisample.AlphaToCoverageEnable = rasterState.AlphaToCoverage &&
                !(colorExperiment && _profileColorExperiment == "no-discard");
            if (rasterState.Offset is { } offset)
            {
                raster.DepthBiasEnable = true;
                raster.DepthBiasSlopeFactor = offset.Factor;
                raster.DepthBiasConstantFactor = offset.Units;
            }
            bool additive=materialBlend==ForwardMaterialBlend.Additive;
            bool premultiplied=materialBlend==ForwardMaterialBlend.Premultiplied;
            bool alpha=RenderSceneTransparency.IsSorted(materialBlend);
            if(!Enum.IsDefined(materialBlend)||(additive||premultiplied||alpha)&&(shadow||ui||surfaceAttachmentCount>0))throw new RenderContractException("MATERIAL_BLEND_PIPELINE_UNSUPPORTED");
            var depth=new PipelineDepthStencilStateCreateInfo{SType=StructureType.PipelineDepthStencilStateCreateInfo,DepthTestEnable=!ui,DepthWriteEnable=!sceneBackground&&!ui&&!additive&&!premultiplied&&!alpha,DepthCompareOp=sceneBackground?CompareOp.LessOrEqual:CompareOp.Less};PipelineColorBlendAttachmentState* blendAttachments=stackalloc PipelineColorBlendAttachmentState[9];blendAttachments[0]=new(){ColorWriteMask=ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit|ColorComponentFlags.ABit};blendAttachments[1]=new(){ColorWriteMask=ColorComponentFlags.RBit};blendAttachments[2]=new(){ColorWriteMask=ui?0:blendAttachments[0].ColorWriteMask};if(surfaceAttachmentCount>0){for(int attachment=0;attachment<surfaceAttachmentCount;attachment++)blendAttachments[attachment]=new(){ColorWriteMask=ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit|ColorComponentFlags.ABit};}
            if (rasterState != default && !shadow && !sceneBackground)
            {
                depth.DepthTestEnable = rasterState.Test ?? !ui;
                depth.DepthWriteEnable = depth.DepthTestEnable && (rasterState.Write ?? (!sceneBackground && !ui && !additive && !premultiplied && !alpha));
                depth.DepthCompareOp = RasterCompare(rasterState.Compare);
                if (rasterState.Stencil.Enabled)
                {
                    // Material validation guarantees a stencil aspect on the main Forward depth for this state.
                    depth.StencilTestEnable = true;
                    depth.Front = depth.Back = rasterState.Stencil.Vulkan();
                }
            }
            if (rasterState.DepthPhase == ColorDepthPhase.Equal)
            {
                depth.DepthWriteEnable = false;
                depth.DepthCompareOp = CompareOp.Equal;
            }
            if(additive||premultiplied||alpha)
            {
                // The opaque draws in this same subpass own Depth, ObjectId and Surface guides.
                // Only linear HDR RGB accumulates; the existing alpha is retained exactly.
                blendAttachments[0]=new(){BlendEnable=true,SrcColorBlendFactor=alpha?BlendFactor.SrcAlpha:BlendFactor.One,DstColorBlendFactor=premultiplied||materialBlend==ForwardMaterialBlend.AlphaBlend?BlendFactor.OneMinusSrcAlpha:BlendFactor.One,ColorBlendOp=BlendOp.Add,SrcAlphaBlendFactor=BlendFactor.Zero,DstAlphaBlendFactor=BlendFactor.One,AlphaBlendOp=BlendOp.Add,ColorWriteMask=ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit};
                blendAttachments[1]=new(){ColorWriteMask=0};blendAttachments[2]=new(){ColorWriteMask=0};
            }
            if (rasterState.ColorBlend is { } colorBlend && !shadow)
            {
                blendAttachments[0] = new()
                {
                    BlendEnable = colorBlend.Enabled,
                    SrcColorBlendFactor = AttachmentBlendFactor(colorBlend.Source),
                    DstColorBlendFactor = AttachmentBlendFactor(colorBlend.Destination),
                    ColorBlendOp = (BlendOp)colorBlend.Operation,
                    SrcAlphaBlendFactor = AttachmentBlendFactor(colorBlend.SourceAlpha),
                    DstAlphaBlendFactor = AttachmentBlendFactor(colorBlend.DestinationAlpha),
                    AlphaBlendOp = (BlendOp)colorBlend.AlphaOperation,
                    ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit
                };
            }
            if (pass.Handle != 0 && pass.Handle == _transparentPass.Handle && _transmissionDepth is not null)
            {
                blendAttachments[0].ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit;
                blendAttachments[1].ColorWriteMask = 0;
            }
            if(resolveGuides){depth.DepthTestEnable=true;depth.DepthWriteEnable=true;depth.DepthCompareOp=CompareOp.Always;blendAttachments[0].ColorWriteMask=ColorComponentFlags.RBit;}
            else if(sceneBackground){blendAttachments[1].ColorWriteMask=0;blendAttachments[2].ColorWriteMask=0;}
            if(imageUi){blendAttachments[0].BlendEnable=true;blendAttachments[0].SrcColorBlendFactor=BlendFactor.SrcAlpha;blendAttachments[0].DstColorBlendFactor=BlendFactor.OneMinusSrcAlpha;blendAttachments[0].ColorBlendOp=BlendOp.Add;blendAttachments[0].SrcAlphaBlendFactor=BlendFactor.One;blendAttachments[0].DstAlphaBlendFactor=BlendFactor.OneMinusSrcAlpha;blendAttachments[0].AlphaBlendOp=BlendOp.Add;}
            if(pass.Handle==_transparentPass.Handle)ApplyTransparentTemporalBlend(blendAttachments,transparentTemporal);
            if((rasterState.NoColor||rasterState.DepthPhase==ColorDepthPhase.Prepass)&&!shadow)for(int attachment=0;attachment<9;attachment++)blendAttachments[attachment].ColorWriteMask=0;
            if (rasterState.SkipObjectId && pass.Handle == _forwardPass.Handle)
                blendAttachments[1].ColorWriteMask = 0;
            bool multisampledTransparent = UsesMultisampledTransparentPass && pass.Handle == _transparentPass.Handle;
            var blend=new PipelineColorBlendStateCreateInfo{SType=StructureType.PipelineColorBlendStateCreateInfo,AttachmentCount=shadow||rasterState.DepthOnlyView?0u:imageUi||multisampledTransparent||rasterState.Resolve.Enabled?1u:surfaceAttachmentCount>0?surfaceAttachmentCount:pass.Handle==_transparentPass.Handle?ForwardColorAttachmentCount:UsesForwardSurfaceData?3u:2u,PAttachments=blendAttachments};
            if (pass.Handle != 0 && (pass.Handle == _fullscreenPass.Handle || pass.Handle == _fullscreenColorPass.Handle ||
                pass.Handle == _samples?.Clear.Handle || pass.Handle == _presentation?.Output.Handle ||
                pass.Handle == _presentation?.Intermediate.Handle))
            {
                blend.AttachmentCount = pass.Handle == _fullscreenPass.Handle ? 0u : 1u;
                depth.DepthTestEnable = depth.DepthWriteEnable = false;
            }
            int extraColors = rasterState.Resolve.ColorCount > 1 ? rasterState.Resolve.ColorCount - 1 :
                pass.Handle == _forwardPass.Handle ? _rasterOutputs.Length : 0;
            if (extraColors > 0)
            {
                var written = fragment?.RasterLocations(inputs: false);
                blend.AttachmentCount = RasterOutputBase + (uint)extraColors;
                for (uint slot = RasterOutputBase; slot < blend.AttachmentCount; slot++)
                    blendAttachments[slot] = new() { ColorWriteMask = written?.Contains(slot) == true ? blendAttachments[0].ColorWriteMask : 0 };
            }
            var create=new GraphicsPipelineCreateInfo{SType=StructureType.GraphicsPipelineCreateInfo,Flags=_pipelineStatsEnabled?PipelineCreateFlags.CreateCaptureStatisticsBitKhr:0,StageCount=fragment is null?1u:2u,PStages=stages,PVertexInputState=&input,PInputAssemblyState=&assembly,PViewportState=&viewport,PRasterizationState=&raster,PMultisampleState=&multisample,PDepthStencilState=&depth,PColorBlendState=&blend,PDynamicState=&dynamicState,Layout=layout,RenderPass=pass,Subpass=resolveGuides?1u:0u,BasePipelineIndex=-1};
            long timing=InitializationStart();
            Result result=CreateBudgetGraphicsPipelines(_device,_driverPipelineCache,1,in create,null,out pipeline);
            InitializationEnd("graphics-pipeline",timing,vertex.Sha256+":"+fragment?.Sha256);if(pipeline.Handle!=0)Created();
#if SHADER_DEVELOPMENT_WORKER
            if(background&&result!=Result.Success)throw new BackgroundMaterialPipelineException(result,"CreateForwardPipeline");
#endif
            if(candidate)CandidateCheck(result,"CreateForwardPipeline");else Check(result,"CreateForwardPipeline");
            if (rasterState == default && !ui && !sceneBackground &&
                (pass.Handle == _forwardPass.Handle || pass.Handle == _shadowPass.Handle || pass.Handle == _transparentPass.Handle))
                _rasterRecipes.Add(pipeline.Handle, new(vertex, sourceFragment, pass, layout, shadow, surfaceAttachmentCount,
                    materialBlend, transparentTemporal, deformationMotion, tangentInput, attributeOffsets, facingFragment, facingAsset, sceneLightShader, threeTransparent));
            return pipeline;
        }
        catch{if(pipeline.Handle!=0){_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}throw;}
        finally{if(vs.Handle!=0){_vk.DestroyShaderModule(_device,vs,null);Destroyed();}if(fs.Handle!=0){_vk.DestroyShaderModule(_device,fs,null);Destroyed();}}
    }
}
