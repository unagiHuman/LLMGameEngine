using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly Dictionary<string,NativeImage> _authoredImages=new(StringComparer.Ordinal);
    private Pipeline _imagePackingPipeline;
    private string _imagePackingShaderHash="";
    private RenderGraphCapacity PipelineGraphCapacity=>_pipelinePaths?.ColorPipeline?.ResourceProfile switch{RenderResourceProfile.DeviceBudget=>RenderGraphCapacity.DeviceBudget,RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry=>RenderGraphCapacity.ExtendedGeometry,RenderResourceProfile.Extended=>RenderGraphCapacity.Extended,_=>RenderGraphCapacity.Standard};
    private static string ImagePackingResource(string id)=>"image-packing-buffer-"+id;
    private static string ImagePackingPass(string id)=>"image-packing-pass-"+id;
    internal static string ImageFormatName(RenderImageFormat format)=>format switch
    {RenderImageFormat.R32Float=>"R32_SFLOAT",RenderImageFormat.Rg32Float=>"RG32_SFLOAT",RenderImageFormat.Rgba32Float=>"RGBA32_SFLOAT",_=>throw new RenderContractException("RENDER_IMAGE_FORMAT")};
    private void CreateAuthoredImage(ColorPassDefinition pass)
    {
        var definition=_pipelinePaths!.ColorPipeline!.Images.Single(i=>i.Resource==pass.Output);
        var (width,height)=definition.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
        var format=definition.Format switch{RenderImageFormat.R32Float=>Format.R32Sfloat,RenderImageFormat.Rg32Float=>Format.R32G32Sfloat,_=>Format.R32G32B32A32Sfloat};
        _vk.GetPhysicalDeviceFormatProperties(_physical,format,out var facts);
        var required=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit|FormatFeatureFlags.TransferDstBit;
        if((facts.OptimalTilingFeatures&required)!=required)throw new RenderContractException("RENDER_IMAGE_DEVICE_FORMAT: "+definition.Format);
        if(_pipelinePaths.ColorPipeline.Passes.SelectMany(p=>p.Samples.Values).Any(s=>s.Resource==definition.Resource&&s.Filter==TextureFilter.Linear)&&(facts.OptimalTilingFeatures&FormatFeatureFlags.SampledImageFilterLinearBit)==0)throw new RenderContractException("RENDER_IMAGE_DEVICE_FILTER: "+definition.Format);
        _authoredImages.Add(pass.Output,Image((uint)width,(uint)height,format,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit));
        AddEffect(ImagePackingPass(definition.Id),pass.Input,ImagePackingResource(definition.Id),8,(int)definition.Format,buffer:_pipelinePaths.ColorPipeline.Buffers.Single(b=>b.Resource==pass.Input));
        _effectSteps.Add(new(pass.Id,ImagePackingResource(definition.Id),pass.Output,9,Custom:pass));
    }
    private bool RecordAuthoredImageCopy(string id)
    {
        var step=_effectSteps.FirstOrDefault(s=>s.Id==id&&s.Mode==9);if(step is null)return false;
        var image=_authoredImages[step.Output];var source=_pipelineBuffers[step.Input];
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(image.Width,image.Height,1)};
        _vk.CmdCopyBufferToImage(_command,source.Handle,image.Handle,ImageLayout.TransferDstOptimal,1,in copy);return true;
    }
    /// <summary>Retained original channels in row-major order. Does not draw or advance History.</summary>
    public float[] ReadPipelineImage(string resourceId)
    {
        Own();if(!_pipelineFrameAvailable)throw new RenderContractException("PIPELINE_NO_FRAME");
        if(resourceId is "transparent-motion" or "transparent-guide" or "transparent-coverage" or "transparent-color")return ReadTransparentTemporalImage(resourceId);
        var definition=_pipelinePaths?.ColorPipeline?.Images.SingleOrDefault(i=>i.Resource==resourceId)??throw new RenderContractException("PIPELINE_IMAGE_ID");
        var image=_authoredImages[resourceId];ulong bytes=(ulong)image.Width*image.Height*(uint)definition.Format*4;
        Wait();var staging=EnsureTensorReadback(bytes);Begin();
        bool sampled=_pipelineGraph!.Passes.SelectMany(p=>p.Accesses).Last(a=>a.ResourceId==resourceId).Access=="compute-sampled-read";
        var oldLayout=sampled?ImageLayout.ShaderReadOnlyOptimal:ImageLayout.TransferDstOptimal;
        var oldStage=sampled?PipelineStageFlags.ComputeShaderBit:PipelineStageFlags.TransferBit;
        var oldMask=sampled?AccessFlags.ShaderReadBit:AccessFlags.TransferWriteBit;
        Transition(image,oldLayout,ImageLayout.TransferSrcOptimal,oldStage,PipelineStageFlags.TransferBit,oldMask,AccessFlags.TransferReadBit);
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(image.Width,image.Height,1)};
        _vk.CmdCopyImageToBuffer(_command,image.Handle,ImageLayout.TransferSrcOptimal,staging.Handle,1,in copy);
        Transition(image,ImageLayout.TransferSrcOptimal,oldLayout,PipelineStageFlags.TransferBit,oldStage,AccessFlags.TransferReadBit,oldMask);
        var mapped=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=staging.Handle,Size=bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in mapped,0,null);Submit();
        _pipelineTensorReadbackObservation=new([new(resourceId,0,bytes)],bytes,_submitted,_completed);
        byte[] raw=ReadPipelineBuffer(staging,checked((int)bytes));return System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(raw).ToArray();
    }
}
