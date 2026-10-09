using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private NativeImage? _opaqueDepth;
    private RenderPass _transparentPass;
    private Framebuffer _transparentFramebuffer;
    private bool UsesOpaqueDepthPhase => UsesTransparentTemporal||_defaultMaterialPackage is {} d&&MaterialShaderAuthoring.RequiresOpaqueDepth(d.Fragment)||_materialProgramLibrary?.Programs.Values.Any(p=>MaterialShaderAuthoring.RequiresOpaqueDepth(p.Fragment))==true;

    private void CreateOpaqueDepthPhase()
    {
        if(_materialProgramLibrary?.Programs.Values.Any(p=>MaterialShaderAuthoring.IsPremultiplied(p.Fragment))==true&&!Capabilities.Supports("forward-premultiplied-hdr-v1"))
            throw new RenderContractException("MATERIAL_PREMULTIPLIED_BLEND_FORMAT_UNSUPPORTED");
        if(!UsesOpaqueDepthPhase)return;
        _vk.GetPhysicalDeviceFormatProperties(_physical,_depthFormat,out var properties);
        var required=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit|FormatFeatureFlags.TransferDstBit;
        var query=_vk.GetPhysicalDeviceImageFormatProperties(_physical,_depthFormat,ImageType.Type2D,ImageTiling.Optimal,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,0,out var imageProperties);
        if((properties.OptimalTilingFeatures&required)!=required||query!=Result.Success||imageProperties.MaxExtent.Width<_renderWidth||imageProperties.MaxExtent.Height<_renderHeight)
            throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_COPY_UNSUPPORTED");
        _opaqueDepth=Image(_renderWidth,_renderHeight,_depthFormat,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.DepthBit);
        uint count=ForwardColorAttachmentCount+1,depthIndex=count-1;
        AttachmentDescription* attachments=stackalloc AttachmentDescription[8];
        attachments[0]=Attachment(_color.Format,ImageLayout.ColorAttachmentOptimal);attachments[1]=Attachment(_ids.Format,ImageLayout.ColorAttachmentOptimal);attachments[depthIndex]=Attachment(_depthFormat,ImageLayout.DepthStencilReadOnlyOptimal);
        if(UsesForwardSurfaceData)attachments[2]=Attachment(_surfaceData!.Format,ImageLayout.ColorAttachmentOptimal);
        if(UsesTransparentTemporal){attachments[3]=Attachment(_transparentMotion!.Format,ImageLayout.ColorAttachmentOptimal);attachments[4]=Attachment(_transparentGuide!.Format,ImageLayout.ColorAttachmentOptimal);attachments[5]=Attachment(_transparentCoverage!.Format,ImageLayout.ColorAttachmentOptimal);attachments[6]=Attachment(_transparentColor!.Format,ImageLayout.ColorAttachmentOptimal);}
        for(int i=0;i<count;i++)attachments[i].LoadOp=UsesTransparentTemporal&&i is >=3 and <=6?AttachmentLoadOp.Clear:AttachmentLoadOp.Load;
        AttachmentReference* colors=stackalloc AttachmentReference[7];for(uint i=0;i<count-1;i++)colors[i]=new(i,ImageLayout.ColorAttachmentOptimal);
        var depth=new AttachmentReference(depthIndex,ImageLayout.DepthStencilReadOnlyOptimal);
        var subpass=new SubpassDescription{PipelineBindPoint=PipelineBindPoint.Graphics,ColorAttachmentCount=count-1,PColorAttachments=colors,PDepthStencilAttachment=&depth};
        var create=new RenderPassCreateInfo{SType=StructureType.RenderPassCreateInfo,AttachmentCount=count,PAttachments=attachments,SubpassCount=1,PSubpasses=&subpass};
        Check(_vk.CreateRenderPass(_device,in create,null,out _transparentPass),"CreateTransparentLoadPass");Created();
        ImageView* views=stackalloc ImageView[8];views[0]=_color.View;views[1]=_ids.View;views[depthIndex]=_depth.View;if(UsesForwardSurfaceData)views[2]=_surfaceData!.View;
        if(UsesTransparentTemporal){views[3]=_transparentMotion!.View;views[4]=_transparentGuide!.View;views[5]=_transparentCoverage!.View;views[6]=_transparentColor!.View;}
        var framebuffer=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_transparentPass,AttachmentCount=count,PAttachments=views,Width=_renderWidth,Height=_renderHeight,Layers=1};
        Check(_vk.CreateFramebuffer(_device,in framebuffer,null,out _transparentFramebuffer),"CreateTransparentLoadFramebuffer");Created();
    }

    private void AddOpaqueDepthPhaseGraph(List<GraphResource> resources,List<GraphPass> passes)
    {
        if(!UsesOpaqueDepthPhase)return;
        int index=passes.FindIndex(p=>p.Id=="forward-pass");if(index<0)throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_FORWARD_REQUIRED");
        var opaque=passes[index];int color=resources.FindIndex(r=>r.Id=="color");
        // These are two ordered versions of the same owned attachment, not public resource aliasing.
        resources[color]=resources[color] with{Imported=true,InitialAccess="color-write"};
        resources.Add(new("opaque-color","color","RGBA32_SFLOAT",false,null));
        resources.Add(new("opaque-depth","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null));
        passes[index]=opaque with{Label="Linear HDR opaque GGX before Depth snapshot",Accesses=opaque.Accesses.Select(a=>a.ResourceId=="color"?a with{ResourceId="opaque-color"}:a).ToArray()};
        var reads=opaque.Accesses.Where(a=>a.ResourceId is not("color" or "depth" or "objectId" or "surface-data")).ToList();
        reads.Add(new("color","color-write"));reads.Add(new("depth","sampled-read"));reads.Add(new("opaque-depth","sampled-read"));
        passes.Insert(index+1,new("opaque-depth-snapshot","Same View opaque device Depth GPU copy",[new("depth","transfer-read"),new("opaque-depth","transfer-write")],["forward-pass"],"ForwardRenderer.RecordOpaqueDepthSnapshot",""));
        passes.Insert(index+2,new("transparent-pass","LOAD opaque HDR; premultiplied then additive; preserve opaque guides",reads.ToArray(),["opaque-depth-snapshot"],"ForwardRenderer.RecordTransparentForward",string.Join(":",_materialProgramLibrary?.Programs.Values.Where(p=>MaterialShaderAuthoring.IsPremultiplied(p.Fragment)).Select(p=>p.Manifest.CacheKey)??Array.Empty<string>())));
    }

    private void RecordOpaqueDepthSnapshot()
    {
        var copy=new ImageCopy{SrcSubresource=new(ImageAspectFlags.DepthBit,0,0,1),DstSubresource=new(ImageAspectFlags.DepthBit,0,0,1),Extent=new(_renderWidth,_renderHeight,1)};
        _vk.CmdCopyImage(_command,_depth.Handle,ImageLayout.TransferSrcOptimal,_opaqueDepth!.Handle,ImageLayout.TransferDstOptimal,1,in copy);
    }

    private void RecordTransparentForward(ForwardFrameInput input,ShadowTarget target,List<ForwardInstance> instances,uint uiCount,ref int draws,ref int instanceDraws)
    {
        // LOAD needs attachment access masks; Apply extends the original Depth barrier to read-only Depth tests.
        OpaqueAttachmentLoadBarrier("color",_color,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit|AccessFlags.ColorAttachmentWriteBit);
        OpaqueAttachmentLoadBarrier("objectId",_ids,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit);
        if(UsesForwardSurfaceData)OpaqueAttachmentLoadBarrier("surface-data",_surfaceData!,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit);
        ClearValue* clears=stackalloc ClearValue[8];for(int i=0;i<8;i++)clears[i]=new(){Color=new ClearColorValue(0f,0f,0f,0f)};
        var pass=new RenderPassBeginInfo{SType=StructureType.RenderPassBeginInfo,ClearValueCount=UsesTransparentTemporal?8u:0u,PClearValues=clears,RenderPass=_transparentPass,Framebuffer=_transparentFramebuffer,RenderArea=new(new(0,0),new(_renderWidth,_renderHeight))};
        _vk.CmdBeginRenderPass(_command,in pass,SubpassContents.Inline);Viewport(_renderWidth,_renderHeight);
        RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Premultiplied,ref draws,ref instanceDraws);
        RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Additive,ref draws,ref instanceDraws);
        RecordForwardUi(uiCount,ref draws);_vk.CmdEndRenderPass(_command);
    }

    private void OpaqueAttachmentLoadBarrier(string id,NativeImage image,ImageLayout layout,PipelineStageFlags stage,AccessFlags source,AccessFlags destination)
    {
        Transition(image,layout,layout,stage,stage,source,destination);
        string layoutName=layout==ImageLayout.ColorAttachmentOptimal?"color-attachment":"depth-read-only";
        var record=new GraphBarrier("transparent-pass",id,"opaque-attachment-complete","attachment-load-read",layoutName,layoutName,"opaque-output","attachment-load",source.ToString(),destination.ToString());
        _executedBarriers.Add(new(record,image.Handle.Handle,0,(uint)stage,(uint)stage,(uint)source,(uint)destination,"vkCmdPipelineBarrier-opaque-attachment-load"));
    }

    private void DestroyOpaqueDepthPhase()
    {
        if(_transparentFramebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,_transparentFramebuffer,null);Destroyed();_transparentFramebuffer=default;}
        if(_transparentPass.Handle!=0){_vk.DestroyRenderPass(_device,_transparentPass,null);Destroyed();_transparentPass=default;}
        if(_opaqueDepth is not null){Free(_opaqueDepth);_opaqueDepth=null;}
    }
}
