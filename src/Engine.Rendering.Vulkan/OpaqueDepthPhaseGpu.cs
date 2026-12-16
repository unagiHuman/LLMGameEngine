using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private NativeImage? _opaqueDepth;
    private RenderPass _transparentPass;
    private Framebuffer _transparentFramebuffer;
    private NativeImage? _opaqueColorCopy;
    private bool _mayReadOpaqueColor,_mayReadOpaqueViewDepth,_mayUseSceneReadParameters;
    private bool _activeSceneReadColor,_activeSceneReadDepth,_activeTransmission;
    private bool _threeVolume;
    private bool _threeVolumeMips;
    private readonly float[] _sceneReadParameters=new float[MaterialSceneSampling.FrameBytes/sizeof(float)];
    private readonly ConditionalWeakTable<CompiledRenderGraph,Dictionary<(bool Color,bool Depth,bool Transmission,bool Volume),CompiledRenderGraph>> _sceneReadGraphs=new();
    private static PushConstantRange SceneReadPushRange=>new(ShaderStageFlags.FragmentBit,0,MaterialSceneSampling.FrameBytes);
    private int SceneReadExtraPasses => _mayResolveVolume ? 4 : CanUseStandardTransmission || _threeVolume ? 3 : _mayReadOpaqueColor ? (UsesOpaqueDepthPhase ? 1 : 2) : _mayReadOpaqueViewDepth && !UsesOpaqueDepthPhase ? 2 : 0;

    private void InitializeOpaqueSceneReads()
    {
        if(_materialProgramLibrary is not {} library)return;
        foreach(var package in library.Programs.Values)
        {
            var fragment=package.Fragment;
            _threeVolume |= MaterialShaderAuthoring.ReadsThreeVolume(fragment);
            _threeVolumeMips |= MaterialSceneSampling.UsesVolumeMips(fragment);
            _mayResolveVolume |= MaterialSceneSampling.UsesResolvedVolume(fragment);
            _mayReadOpaqueColor|=MaterialSceneSampling.ReadsColor(fragment);
            _mayReadOpaqueViewDepth|=MaterialSceneSampling.ReadsDepth(fragment);
            _mayUseSceneReadParameters|=MaterialSceneSampling.UsesFrame(fragment);
        }
    }

    private void ConfigureSceneReadPushRange(ref PipelineLayoutCreateInfo layout,PushConstantRange* range)
    {
        if(!_mayUseSceneReadParameters)return;
        layout.PushConstantRangeCount=1;
        layout.PPushConstantRanges=range;
    }

    private bool UsesOpaqueDepthPhase => UsesTransparentTemporal||_defaultMaterialPackage is {} d&&MaterialShaderAuthoring.RequiresOpaqueDepth(d.Fragment)||_materialProgramLibrary?.RequiresOpaqueDepth==true;
    private bool UsesTransparentLoadPass => UsesOpaqueDepthPhase || UsesMultisampledTransparentPass;
    private RenderPass MainTransparentPass => UsesTransparentLoadPass ? _transparentPass : _forwardPass;

    private void CreateOpaqueDepthPhase()
    {
        if(_materialProgramLibrary?.Programs.Values.Any(p=>MaterialShaderAuthoring.IsPremultiplied(p.Fragment))==true&&!Capabilities.Supports("forward-premultiplied-hdr-v1"))
            throw new RenderContractException("MATERIAL_PREMULTIPLIED_BLEND_FORMAT_UNSUPPORTED");
        if(UsesOpaqueDepthPhase)
            _opaqueDepth=CreateSceneSnapshot(_mainDepthFormat,ImageAspectFlags.DepthBit,"MATERIAL_OPAQUE_DEPTH_COPY_UNSUPPORTED");
        // Multisample Forward has a guide resolve subpass. Its pipelines are
        // incompatible with the separate transparent pass, even on frames
        // where no visible material needs a snapshot.
        if(UsesTransparentLoadPass)CreateTransparentLoadPass();
    }

    private void CreateTransparentLoadPass(NativeImage? writableDepth = null)
    {
        if(Msaa!=RenderMsaaSamples.Disabled){CreateMultisampleTransparentPass();return;}
        uint count=ForwardColorAttachmentCount+1,depthIndex=count-1;
        var depthLayout = writableDepth is null ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.DepthStencilAttachmentOptimal;
        AttachmentDescription* attachments=stackalloc AttachmentDescription[8];
        attachments[0]=Attachment(_color.Format,ImageLayout.ColorAttachmentOptimal);attachments[1]=Attachment(_ids.Format,ImageLayout.ColorAttachmentOptimal);attachments[depthIndex]=Attachment(_mainDepthFormat,depthLayout);
        if(UsesForwardSurfaceData)attachments[2]=Attachment(_surfaceData!.Format,ImageLayout.ColorAttachmentOptimal);
        if(UsesTransparentTemporal){attachments[3]=Attachment(_transparentMotion!.Format,ImageLayout.ColorAttachmentOptimal);attachments[4]=Attachment(_transparentGuide!.Format,ImageLayout.ColorAttachmentOptimal);attachments[5]=Attachment(_transparentCoverage!.Format,ImageLayout.ColorAttachmentOptimal);attachments[6]=Attachment(_transparentColor!.Format,ImageLayout.ColorAttachmentOptimal);}
        for(int i=0;i<count;i++)attachments[i].LoadOp=UsesTransparentTemporal&&i is >=3 and <=6?AttachmentLoadOp.Clear:AttachmentLoadOp.Load;
        if(UsesStencil){attachments[depthIndex].StencilLoadOp=AttachmentLoadOp.Load;attachments[depthIndex].StencilStoreOp=AttachmentStoreOp.Store;}
        AttachmentReference* colors=stackalloc AttachmentReference[7];for(uint i=0;i<count-1;i++)colors[i]=new(i,ImageLayout.ColorAttachmentOptimal);
        var depth=new AttachmentReference(depthIndex,depthLayout);
        var subpass=new SubpassDescription{PipelineBindPoint=PipelineBindPoint.Graphics,ColorAttachmentCount=count-1,PColorAttachments=colors,PDepthStencilAttachment=&depth};
        var create=new RenderPassCreateInfo{SType=StructureType.RenderPassCreateInfo,AttachmentCount=count,PAttachments=attachments,SubpassCount=1,PSubpasses=&subpass};
        Check(_vk.CreateRenderPass(_device,in create,null,out _transparentPass),"CreateTransparentLoadPass");Created();
        ImageView* views=stackalloc ImageView[8];views[0]=_color.View;views[1]=_ids.View;views[depthIndex]=(writableDepth ?? _depth).AttachmentView;if(UsesForwardSurfaceData)views[2]=_surfaceData!.View;
        if(UsesTransparentTemporal){views[3]=_transparentMotion!.View;views[4]=_transparentGuide!.View;views[5]=_transparentCoverage!.View;views[6]=_transparentColor!.View;}
        var framebuffer=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_transparentPass,AttachmentCount=count,PAttachments=views,Width=_renderWidth,Height=_renderHeight,Layers=1};
        Check(_vk.CreateFramebuffer(_device,in framebuffer,null,out _transparentFramebuffer),"CreateTransparentLoadFramebuffer");Created();
    }

    private NativeImage CreateSceneSnapshot(Format format,ImageAspectFlags aspect,string diagnostic)
    {
        var usage=ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit;
        if(UsesMultisampledTransparentPass && aspect==ImageAspectFlags.DepthBit)
            usage|=ImageUsageFlags.DepthStencilAttachmentBit; // Required by the depth-read-only layout.
        const FormatFeatureFlags required=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit|FormatFeatureFlags.TransferDstBit;
        _vk.GetPhysicalDeviceFormatProperties(_physical,format,out var properties);
        var query=_vk.GetPhysicalDeviceImageFormatProperties(_physical,format,ImageType.Type2D,ImageTiling.Optimal,usage,0,out var imageProperties);
        if((properties.OptimalTilingFeatures&required)!=required||query!=Result.Success||imageProperties.MaxExtent.Width<_renderWidth||imageProperties.MaxExtent.Height<_renderHeight)
            throw new RenderContractException(diagnostic);
        return Image(_renderWidth,_renderHeight,format,usage,aspect);
    }

    private CompiledRenderGraph PrepareOpaqueSceneReads(ForwardScene scene,List<ForwardInstance> instances,bool diagnostics,bool gpuOnly)
    {
        var graph=(gpuOnly?_pipelineGpuGraph:diagnostics?_pipelineDiagnosticGraph:_pipelineGraph)!;
        bool transmission = false;
        if (_transmissionDepth is not null)
            for (int index = 0; index < ForwardGeometryVisibleCount; index++)
                if (scene.Materials[instances[index].MaterialIndex].PbrMaps?.UsesTransmission == true)
                {
                    transmission = true;
                    break;
                }
        if(!transmission&&!_activeTransmission&&!_mayReadOpaqueColor&&!_mayReadOpaqueViewDepth&&!_mayUseSceneReadParameters)return graph;
        bool color=transmission,depth=false,parameters=false,volume=false;
        for(int i=0;i<ForwardGeometryVisibleCount;i++)
        {
            var material=scene.Materials[instances[i].MaterialIndex];
            if(material.Blend!=ForwardMaterialBlend.Premultiplied||_materials[material.Id].Program is not {} program)continue;
            if (MaterialSceneSampling.UsesResolvedVolume(program.Package.Fragment)) volume = true;
            else color|=MaterialSceneSampling.ReadsColor(program.Package.Fragment);
            depth|=MaterialSceneSampling.ReadsDepth(program.Package.Fragment);
            parameters|=MaterialSceneSampling.UsesFrame(program.Package.Fragment);
        }
        // Volume surfaces read the named shader's color snapshot but need the
        // same private writable depth as standard transmission for self-occlusion.
        if (_threeVolume && (color || volume)) transmission = true;
        if(color||volume||(depth&&!UsesOpaqueDepthPhase))
        {
            var variants=_sceneReadGraphs.GetOrCreateValue(graph);
            var key=(Color:color, Depth:depth&&!UsesOpaqueDepthPhase, Transmission:transmission, Volume:volume);
            if(!variants.TryGetValue(key,out var variant))
            {
                variant=BuildPipelineGraph(diagnostics,gpuOnly,key.Color,key.Depth,key.Transmission,key.Volume);
                variant=AddGeometrySourceGraphInputs(AddMaterialProgramGraphInputs(variant));
                variants.Add(key,variant);
            }
            graph=variant;
        }
        if(parameters)
        {
            if(depth)
            {
                // Recover positions relative to the eye. This avoids subtracting two large world positions in the sample.
                var camera=scene.Camera;
                // Left-multiplying by the eye translation changes only the last row. Use the
                // same fixed rounding as the other View uniforms across CoreCLR and NativeAOT.
                Matrix4x4 relativeViewProjection=camera.ViewProjection;
                Vector4 eyeRow=RenderViewCoordinateMath.Transform(new(camera.Eye,1),relativeViewProjection);
                relativeViewProjection.M41=eyeRow.X;
                relativeViewProjection.M42=eyeRow.Y;
                relativeViewProjection.M43=eyeRow.Z;
                relativeViewProjection.M44=eyeRow.W;
                if(!RenderViewMatrixInverse.TryInvert(relativeViewProjection,out var inverse))
                    throw new RenderContractException("MATERIAL_OPAQUE_VIEW_DEPTH_CAMERA","Opaque view depth requires an invertible view-projection.");
                Matrix(_sceneReadParameters,0,inverse);
            }
            Vector(_sceneReadParameters,16,new(1f/_renderWidth,1f/_renderHeight,0,0));
        }
        UpdateOpaqueSceneSnapshots(color,depth,transmission,volume);
        return graph;
    }

    private void UpdateOpaqueSceneSnapshots(bool color,bool depth,bool transmission,bool volume)
    {
        if(color==(_opaqueColorCopy is not null)&&volume==(_volumeView is not null)&&depth==_activeSceneReadDepth&&transmission==_activeTransmission)return;
        // Frame descriptors and snapshot images are shared by the graphics queue. Retire all prior
        // submissions before changing a binding or freeing one of the optional images.
        DrainBeforeSceneSnapshotChange();
        NativeImage? newColor=null,newDepth=null;
        RenderViewTarget? newVolume = null;
        bool createPass=(color||depth||volume)&&_transparentPass.Handle==0;
        try
        {
            if(color&&_opaqueColorCopy is null)
                newColor=transmission && (!_threeVolume || _threeVolumeMips) ? CreateTransmissionSnapshot() : CreateSceneSnapshot(_color.Format,ImageAspectFlags.ColorBit,"MATERIAL_OPAQUE_COLOR_COPY_UNSUPPORTED");
            if(depth&&_opaqueDepth is null)
                newDepth=CreateSceneSnapshot(_mainDepthFormat,ImageAspectFlags.DepthBit,"MATERIAL_OPAQUE_DEPTH_COPY_UNSUPPORTED");
            if (volume && _volumeView is null) newVolume = CreateVolumeView();
            if(createPass)
            {
                if (_threeVolume) PrepareTransmissionDepthPhase();
                else CreateTransparentLoadPass();
            }
        }
        catch
        {
            if(createPass)DestroyTransparentLoadPass();
            if(newColor is not null)Free(newColor);
            if(newDepth is not null)Free(newDepth);
            if (newVolume is not null) DestroyRenderViewTarget(newVolume);
            throw;
        }
        if(newColor is not null){if(!transmission || _threeVolume)UpdateSceneImageBinding(newColor,MaterialSceneSampling.ColorBinding,ImageLayout.ShaderReadOnlyOptimal);_opaqueColorCopy=newColor;}
        if(newDepth is not null){UpdateSceneImageBinding(newDepth,3,ImageLayout.DepthStencilReadOnlyOptimal);_opaqueDepth=newDepth;}
        if (newVolume is not null)
        {
            UpdateSceneImageBinding(newVolume.Raster!, MaterialSceneSampling.ResolvedVolumeBinding, ImageLayout.ShaderReadOnlyOptimal);
            _volumeView = newVolume;
        }
        if (!volume) DestroyVolumeView();
        if(!color&&_opaqueColorCopy is not null){Free(_opaqueColorCopy);_opaqueColorCopy=null;}
        if(!depth&&!UsesOpaqueDepthPhase&&_opaqueDepth is not null){Free(_opaqueDepth);_opaqueDepth=null;}
        // Keep the pass and its private depth attachment together across culling transitions.
        if(!color&&!depth&&!UsesTransparentLoadPass&&!_threeVolume&&!_pbrPipelines.Keys.Any(key => key.Transmission))DestroyTransparentLoadPass();
        _activeSceneReadColor=color||volume;
        _activeSceneReadDepth=depth;
        _activeTransmission=transmission;
    }

    private void DrainBeforeSceneSnapshotChange(string reason = "scene-snapshot-change")
    {
        if(_recordingGpuFrame is null){DrainGpuFrames(reason);return;}
        var slot=_recordingGpuFrame;
        var command=_command;
        var fence=_fence;
        _recordingGpuFrame=null;_command=_baseCommandForFrames;_fence=_baseFenceForFrames;
        try{DrainGpuFrames(reason);}
        finally{_recordingGpuFrame=slot;_command=command;_fence=fence;}
    }

    private void UpdateSceneImageBinding(NativeImage image,uint binding,ImageLayout layout)
    {
        var info=new DescriptorImageInfo{ImageView=image.View,ImageLayout=layout};
        foreach(var target in _shadows.Values)
        {
            var write=new WriteDescriptorSet{SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=binding,
                DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&info};
            _vk.UpdateDescriptorSets(_device,1,in write,0,null);
            if (_threeVolumeMips && binding is MaterialSceneSampling.ColorBinding or MaterialSceneSampling.ResolvedVolumeBinding)
            {
                info.Sampler = _transmissionSampler;
                write.DescriptorType = DescriptorType.Sampler;
                write.DstBinding = MaterialSceneSampling.VolumeSamplerBinding;
                _vk.UpdateDescriptorSets(_device,1,in write,0,null);
            }
        }
    }

    private void AddOpaqueDepthPhaseGraph(List<GraphResource> resources,List<GraphPass> passes,bool readColor,bool readDepth,bool transmission,bool volume)
    {
        bool copyDepth=UsesOpaqueDepthPhase||readDepth;
        if(!copyDepth&&!readColor&&!volume&&!UsesMultisampledTransparentPass)return;
        int index=passes.FindIndex(p=>p.Id=="forward-pass");if(index<0)throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_FORWARD_REQUIRED");
        var opaque=passes[index];int color=resources.FindIndex(r=>r.Id=="color");
        // These are two ordered versions of the same owned attachment, not public resource aliasing.
        resources[color]=resources[color] with{Imported=true,InitialAccess="color-write"};
        resources.Add(new("opaque-color","color",MainHdrGraphFormat,false,null));
        string label=copyDepth?"Linear HDR opaque GGX before Depth snapshot":readColor||volume
            ?"Linear HDR opaque GGX before Color snapshot":"Linear HDR opaque GGX before multisample transparency";
        passes[index]=opaque with{Label=label,Accesses=opaque.Accesses.Select(a=>a.ResourceId=="color"?a with{ResourceId="opaque-color"}:a).ToArray()};
        var reads=opaque.Accesses.Where(a=>a.ResourceId is not("color" or "depth" or "objectId" or "surface-data")).ToList();
        reads.Add(new("color","color-write"));
        if (transmission) reads.Add(new("transmission-depth", "depth-write"));
        else reads.Add(new("depth","sampled-read"));
        var after=new List<string>(2);
        if(!copyDepth&&!readColor&&!volume)after.Add("forward-pass");
        if (volume)
        {
            resources.Add(new(VolumeBackground, "color", "RGBA16_SFLOAT", false, null));
            var inputs = opaque.Accesses.Where(a => a.ResourceId is not ("color" or "depth" or "objectId" or "surface-data"));
            passes.Insert(++index, new(VolumeBackground, "4x MSAA linear HDR refraction background and mip chain",
                [.. inputs, new(VolumeBackground, "color-write")], ["forward-pass"], "ForwardRenderer.RecordVolumeView", ""));
            reads.Add(new(VolumeBackground, "sampled-read"));
            after.Add(VolumeBackground);
        }
        if(copyDepth)
        {
            resources.Add(new("opaque-depth","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null));
            reads.Add(new("opaque-depth","sampled-read"));
            passes.Insert(++index,new("opaque-depth-snapshot","Same View opaque device Depth GPU copy",[new("depth","transfer-read"),new("opaque-depth","transfer-write")],["forward-pass"],"ForwardRenderer.RecordOpaqueDepthSnapshot",""));
            after.Add("opaque-depth-snapshot");
        }
        if(readColor)
        {
            resources.Add(new("opaque-color-copy","color",MainHdrGraphFormat,false,null));
            reads.Add(new("opaque-color-copy","sampled-read"));
            passes.Insert(++index,new("opaque-color-snapshot","Same View opaque linear HDR GPU copy",[new("opaque-color","transfer-read"),new("opaque-color-copy","transfer-write")],["forward-pass"],"ForwardRenderer.RecordOpaqueColorSnapshot",""));
            after.Add("opaque-color-snapshot");
        }
        if (transmission)
        {
            string depthFormat = _depthFormat == Format.D32Sfloat ? "D32_SFLOAT" : "D16_UNORM";
            // The copy and the writable attachment are ordered versions of the same native image.
            resources.Add(new("transmission-depth-copy", "depth", depthFormat, false, null));
            resources.Add(new("transmission-depth", "depth", depthFormat, true, null) { InitialAccess = "transfer-write" });
            passes.Insert(++index, new("transmission-depth-snapshot", "Duplicate opaque depth for the transmissive surface phase",
                [new("depth", "transfer-read"), new("transmission-depth-copy", "transfer-write")], ["forward-pass"],
                "ForwardRenderer.RecordTransmissionDepthSnapshot", ""));
            after.Add("transmission-depth-snapshot");
        }
        string transparentLabel = transmission ? "Same View physical transmission; preserve opaque guides"
            : "LOAD opaque HDR; premultiplied then additive; preserve opaque guides";
        passes.Insert(index+1,new("transparent-pass",transparentLabel,reads.ToArray(),after.ToArray(),"ForwardRenderer.RecordTransparentForward",string.Join(":",_materialProgramLibrary?.Programs.Values.Where(p=>MaterialShaderAuthoring.IsPremultiplied(p.Fragment)).Select(p=>p.Manifest.CacheKey)??Array.Empty<string>())));
    }

    private void RecordOpaqueDepthSnapshot()
    {
        var copy=new ImageCopy{SrcSubresource=new(ImageAspectFlags.DepthBit,0,0,1),DstSubresource=new(ImageAspectFlags.DepthBit,0,0,1),Extent=new(_renderWidth,_renderHeight,1)};
        _vk.CmdCopyImage(_command,_depth.Handle,ImageLayout.TransferSrcOptimal,_opaqueDepth!.Handle,ImageLayout.TransferDstOptimal,1,in copy);
    }

    private void RecordOpaqueColorSnapshot()
    {
        var copy=new ImageCopy{SrcSubresource=new(ImageAspectFlags.ColorBit,0,0,1),DstSubresource=new(ImageAspectFlags.ColorBit,0,0,1),Extent=new(_renderWidth,_renderHeight,1)};
        _vk.CmdCopyImage(_command,_color.Handle,ImageLayout.TransferSrcOptimal,_opaqueColorCopy!.Handle,ImageLayout.TransferDstOptimal,1,in copy);
        if (_opaqueColorCopy.MipLevels > 1) RecordLinearMips(_opaqueColorCopy);
        // The graph names the opaque and composited versions separately. Restore their shared
        // attachment to the layout expected by the later LOAD pass after the transfer read.
        Apply(new("opaque-color-snapshot","opaque-color","transfer-read","color-read-write","transfer-source","color-attachment",
            "transfer","color-output","transfer-read","color-read-write"),_shadows[128]);
    }

    private void RecordTransparentForward(ForwardFrameInput input,ShadowTarget target,List<ForwardInstance> instances,uint uiCount,ref int draws,ref int instanceDraws)
    {
        _boundForwardShadowSets = default;
        int firstDraw = draws;
        BeginRasterWork();
        // LOAD needs attachment access masks; Apply extends the original Depth barrier to read-only Depth tests.
        OpaqueAttachmentLoadBarrier("color",_color,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit|AccessFlags.ColorAttachmentWriteBit);
        if(Msaa!=RenderMsaaSamples.Disabled)PrepareMultisampleTransparentAttachments();
        else
        {
            OpaqueAttachmentLoadBarrier("objectId",_ids,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit);
            if(UsesForwardSurfaceData)OpaqueAttachmentLoadBarrier("surface-data",_surfaceData!,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit);
        }
        ClearValue* clears=stackalloc ClearValue[8];for(int i=0;i<8;i++)clears[i]=new(){Color=new ClearColorValue(0f,0f,0f,0f)};
        var pass=new RenderPassBeginInfo{SType=StructureType.RenderPassBeginInfo,ClearValueCount=UsesTransparentTemporal?8u:0u,PClearValues=clears,RenderPass=_transparentPass,Framebuffer=_transparentFramebuffer,RenderArea=new(new(0,0),new(_renderWidth,_renderHeight))};
        _vk.CmdBeginRenderPass(_command,in pass,SubpassContents.Inline);Viewport(_renderWidth,_renderHeight);
        _recordTransparentDrawProfile = ProfileDrawTimings && _gpuProfileActive && _gpuProfileDetailQueries.Handle != 0;
        try
        {
            if (_activeTransmission && !_threeVolume) RecordTransmissionMaterials(input.Scene, target.Set, instances, ref draws);
            if (input.Scene.Camera.ThreeRenderOrder)
                RecordThreeOrderedTransparency(input, target.Set, instances, ref draws, ref instanceDraws);
            else
            {
                RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Premultiplied,ref draws,ref instanceDraws);
                RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Additive,ref draws,ref instanceDraws);
            }
        }
        finally { _recordTransparentDrawProfile = false; }
        RecordForwardUi(uiCount,ref draws);_vk.CmdEndRenderPass(_command);
        EndRasterWork("transparent-pass", draws - firstDraw);
    }

    private void OpaqueAttachmentLoadBarrier(string id,NativeImage image,ImageLayout layout,PipelineStageFlags stage,AccessFlags source,AccessFlags destination)
    {
        Transition(image,layout,layout,stage,stage,source,destination);
        string layoutName=layout==ImageLayout.ColorAttachmentOptimal?"color-attachment":"depth-read-only";
        var record=new GraphBarrier("transparent-pass",id,"opaque-attachment-complete","attachment-load-read",layoutName,layoutName,"opaque-output","attachment-load",source.ToString(),destination.ToString());
        _executedBarriers.Add(new(record,image.Handle.Handle,0,(uint)stage,(uint)stage,(uint)source,(uint)destination,"vkCmdPipelineBarrier-opaque-attachment-load"));
    }

    private void DestroyTransparentLoadPass()
    {
        if(_transparentFramebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,_transparentFramebuffer,null);Destroyed();_transparentFramebuffer=default;}
        if(_transparentPass.Handle!=0){_vk.DestroyRenderPass(_device,_transparentPass,null);Destroyed();_transparentPass=default;}
    }

    private void DestroyOpaqueDepthPhase()
    {
        DestroyTransparentLoadPass();
        if (_transmissionDepth is not null) { Free(_transmissionDepth); _transmissionDepth = null; }
        if (_transmissionSampler.Handle != 0) { _vk.DestroySampler(_device, _transmissionSampler, null); Destroyed(); }
        if(_opaqueDepth is not null){Free(_opaqueDepth);_opaqueDepth=null;}
        if(_opaqueColorCopy is not null){Free(_opaqueColorCopy);_opaqueColorCopy=null;}
    }
}
