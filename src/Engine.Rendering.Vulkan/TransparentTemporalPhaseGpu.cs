using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private NativeImage? _transparentMotion,_transparentGuide,_transparentCoverage,_transparentColor;
    private NativeBuffer? _transparentPreviousView;
    private ForwardCamera? _transparentPreviousCamera;
    private ForwardCamera? TemporalTransparentCamera =>
        _scheduledTemporalValid ? _scheduledTransparentCamera : _transparentPreviousCamera;
    private bool UsesTransparentTemporal=>_defaultMaterialPackage is {} d&&MaterialShaderAuthoring.IsTemporal(d.Fragment)||_materialProgramLibrary?.Programs.Values.Any(p=>MaterialShaderAuthoring.IsTemporal(p.Fragment))==true;
    private uint ForwardColorAttachmentCount=>UsesTransparentTemporal?7u:UsesForwardSurfaceData?3u:2u;
    private void CreateTransparentTemporal()
    {
        if(!UsesTransparentTemporal)return;
        if(IsDeferred||_pipelineSettings is null||!Capabilities.Supports(MaterialShaderAuthoring.TransparentTemporalCapability))
            throw new RenderContractException("TRANSPARENT_TEMPORAL_FORWARD_GPU1_REQUIRED");
        var usage=ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit;
        foreach(var format in new[]{Format.R32G32B32A32Sfloat,Format.R32Sfloat})
        {var result=_vk.GetPhysicalDeviceImageFormatProperties(_physical,format,ImageType.Type2D,ImageTiling.Optimal,usage,0,out var facts);if(result!=Result.Success||facts.MaxExtent.Width<_renderWidth||facts.MaxExtent.Height<_renderHeight)throw new RenderContractException("TRANSPARENT_TEMPORAL_IMAGE_FORMAT");}
        _transparentMotion=Image(_renderWidth,_renderHeight,Format.R32G32B32A32Sfloat,usage,ImageAspectFlags.ColorBit);
        _transparentGuide=Image(_renderWidth,_renderHeight,Format.R32G32B32A32Sfloat,usage,ImageAspectFlags.ColorBit);
        _transparentCoverage=Image(_renderWidth,_renderHeight,Format.R32Sfloat,usage,ImageAspectFlags.ColorBit);
        _transparentColor=Image(_renderWidth,_renderHeight,Format.R32G32B32A32Sfloat,usage,ImageAspectFlags.ColorBit);
        _transparentPreviousView=Buffer(112,BufferUsageFlags.UniformBufferBit);
        _pipelineBuffers.Add("transparent-previous-view",_transparentPreviousView);_colorUniformIds.Add("transparent-previous-view");
    }
    private NativeImage TransparentTemporalImage(string resource)=>resource switch
    {"transparent-motion"=>_transparentMotion??throw new RenderContractException("TRANSPARENT_TEMPORAL_NOT_CONFIGURED"),
     "transparent-guide"=>_transparentGuide??throw new RenderContractException("TRANSPARENT_TEMPORAL_NOT_CONFIGURED"),
     "transparent-coverage"=>_transparentCoverage??throw new RenderContractException("TRANSPARENT_TEMPORAL_NOT_CONFIGURED"),
     "transparent-color"=>_transparentColor??throw new RenderContractException("TRANSPARENT_TEMPORAL_NOT_CONFIGURED"),
     _=>throw new RenderContractException("TRANSPARENT_TEMPORAL_RESOURCE")};
    private void WriteTransparentPreviousView()
    {
        if(!UsesTransparentTemporal)return;
        Span<float> data=stackalloc float[28];data.Clear();
        if(TemporalTransparentCamera is {} camera)
        {
            var view=RenderViewInputs.Create(camera);var center=view.Sample(new(.5f,.5f),.5f).WorldPosition;
            var right=Vector3.Normalize(view.Sample(new(.75f,.5f),.5f).WorldPosition-center);
            var up=view.Sample(new(.5f,.25f),.5f).WorldPosition-center;
            up=Vector3.Normalize(up-right*Vector3.Dot(up,right));
            if(!RenderMath.Finite(right)||!RenderMath.Finite(up))throw new RenderContractException("TRANSPARENT_PREVIOUS_CAMERA_BASIS");
            Matrix(data,0,camera.ViewProjection);Vector(data,16,new(right,0));Vector(data,20,new(up,0));data[24]=1;
        }
        data[25]=_renderWidth;data[26]=_renderHeight;Write(_transparentPreviousView!,MemoryMarshal.AsBytes(data));
    }
    private void CommitTransparentCamera(ForwardCamera camera)
    {if(UsesTransparentTemporal)_transparentPreviousCamera=camera;}
    private void ResetTransparentCamera(){_transparentPreviousCamera=null;}
    private void AddTransparentTemporalGraph(List<GraphResource> resources,List<GraphPass> passes)
    {
        if(!UsesTransparentTemporal)return;
        int pass=passes.FindIndex(p=>p.Id=="transparent-pass");if(pass<0)throw new RenderContractException("TRANSPARENT_TEMPORAL_PHASE_REQUIRED");
        foreach(var (id,format) in new[]{("transparent-motion","RGBA32_SFLOAT"),("transparent-guide","RGBA32_SFLOAT"),("transparent-coverage","R32_SFLOAT"),("transparent-color","RGBA32_SFLOAT")})
        {
            resources.Add(new(id,"color",format,false,null));
            passes[pass]=passes[pass] with{Accesses=passes[pass].Accesses.Append(new GraphAccess(id,"color-write")).ToArray()};
        }
        passes[pass]=passes[pass] with{Accesses=passes[pass].Accesses.Append(new GraphAccess("transparent-previous-view","fragment-read")).ToArray()};
    }
    private void ClearTransparentTemporalAttachments()
    {
        if(!UsesTransparentTemporal)return;
        ClearAttachment* clear=stackalloc ClearAttachment[4];
        for(uint i=0;i<4;i++)clear[i]=new(){AspectMask=ImageAspectFlags.ColorBit,ColorAttachment=3+i,ClearValue=new(){Color=new ClearColorValue(0f,0f,0f,0f)}};
        var area=new ClearRect{Rect=new(new(0,0),new(_renderWidth,_renderHeight)),BaseArrayLayer=0,LayerCount=1};
        _vk.CmdClearAttachments(_command,4,clear,1,in area);
    }
    private void ApplyTransparentTemporalBlend(PipelineColorBlendAttachmentState* attachments,bool temporal)
    {
        if(!UsesTransparentTemporal)return;
        attachments[3]=new(){ColorWriteMask=temporal?ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit|ColorComponentFlags.ABit:0};
        attachments[4]=attachments[3];
        attachments[5]=new(){ColorWriteMask=temporal?ColorComponentFlags.RBit:0,BlendEnable=temporal,
            SrcColorBlendFactor=BlendFactor.One,DstColorBlendFactor=BlendFactor.One,ColorBlendOp=BlendOp.Add,
            SrcAlphaBlendFactor=BlendFactor.Zero,DstAlphaBlendFactor=BlendFactor.One,AlphaBlendOp=BlendOp.Add};
        attachments[6]=new(){ColorWriteMask=temporal?ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit|ColorComponentFlags.ABit:0,BlendEnable=temporal,
            SrcColorBlendFactor=BlendFactor.One,DstColorBlendFactor=BlendFactor.OneMinusSrcAlpha,ColorBlendOp=BlendOp.Add,
            SrcAlphaBlendFactor=BlendFactor.One,DstAlphaBlendFactor=BlendFactor.OneMinusSrcAlpha,AlphaBlendOp=BlendOp.Add};
    }
    private float[] ReadTransparentTemporalImage(string id)
    {
        var image=TransparentTemporalImage(id);uint channels=id=="transparent-coverage"?1u:4u;ulong bytes=(ulong)image.Width*image.Height*channels*4;
        Wait();var staging=EnsureTensorReadback(bytes);Begin();
        bool sampled=_pipelineGraph!.Passes.SelectMany(p=>p.Accesses).Last(a=>a.ResourceId==id).Access=="compute-sampled-read";
        var layout=sampled?ImageLayout.ShaderReadOnlyOptimal:ImageLayout.ColorAttachmentOptimal;
        var stage=sampled?PipelineStageFlags.ComputeShaderBit:PipelineStageFlags.ColorAttachmentOutputBit;var access=sampled?AccessFlags.ShaderReadBit:AccessFlags.ColorAttachmentWriteBit;
        Transition(image,layout,ImageLayout.TransferSrcOptimal,stage,PipelineStageFlags.TransferBit,access,AccessFlags.TransferReadBit);
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(image.Width,image.Height,1)};
        _vk.CmdCopyImageToBuffer(_command,image.Handle,ImageLayout.TransferSrcOptimal,staging.Handle,1,in copy);
        Transition(image,ImageLayout.TransferSrcOptimal,layout,PipelineStageFlags.TransferBit,stage,AccessFlags.TransferReadBit,access);
        var host=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=staging.Handle,Size=bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in host,0,null);Submit();
        _pipelineTensorReadbackObservation=new([new(id,0,bytes)],bytes,_submitted,_completed);
        return MemoryMarshal.Cast<byte,float>(ReadPipelineBuffer(staging,checked((int)bytes))).ToArray();
    }
}
