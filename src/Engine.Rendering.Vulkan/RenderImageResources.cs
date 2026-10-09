using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum RenderResourceProfile { Standard, Extended }
public enum RenderResourceLifetime { Retained, FrameTransient }
public enum RenderImageFormat { R32Float=1, Rg32Float=2, Rgba32Float=4 }
public sealed record RenderImageInspection(string Id,string Resource,string Source,RenderBufferExtent Extent,RenderImageFormat Format,ShaderSemantic Semantic);
internal sealed record RenderImageDefinition(string Id,string Resource,string Source,RenderBufferExtent Extent,RenderImageFormat Format,ShaderSemantic Semantic);
internal sealed record RenderDeferredAttachmentInput(string ProducerId,string AttachmentId,string LayoutHash,string Format);
public sealed class RenderImage
{
    internal ColorPipelineBuilder Owner {get;}
    internal RenderImageDefinition Definition {get;}
    internal RenderDeferredAttachmentInput? DeferredAttachment {get;init;}
    internal string? ForwardTemporalAttachment {get;init;}
    public string ResourceId=>Definition.Resource;
    public RenderImageFormat Format=>Definition.Format;
    public ShaderSemantic Semantic=>Definition.Semantic;
    public RenderBufferExtent Extent=>Definition.Extent;
    /// <summary>Actual attachment storage for a Deferred input; ordinary authored images use their declared numeric format.</summary>
    public string StorageFormat=>DeferredAttachment?.Format??ForwardRenderer.ImageFormatName(Format);
    internal RenderImage(ColorPipelineBuilder owner,RenderImageDefinition definition){Owner=owner;Definition=definition;}
}
public sealed partial class ColorPipelineBuilder
{
    internal RenderImage DeferredAttachmentImage(RenderDeferredPipelineDefinition definition,string attachmentId)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var attachment=definition.Layout.Attachments.SingleOrDefault(a=>a.Id==attachmentId)??throw new RenderContractException("DEFERRED_ATTACHMENT_ID");
        var format=attachment.StorageFormat==RenderGBufferAttachmentFormat.Rg32Float?RenderImageFormat.Rg32Float:RenderImageFormat.Rgba32Float;
        return new(this,new(attachmentId,"gbuffer-"+definition.Id+"-"+attachmentId,"deferred:"+definition.Id,RenderBufferExtent.Render,format,ShaderSemantic.None))
            {DeferredAttachment=new(definition.Id,attachmentId,definition.Layout.ContentSha256,attachment.Format)};
    }
    internal RenderImage ForwardTemporalImage(string id)
    {if(id is not("transparent-motion" or "transparent-guide" or "transparent-coverage" or "transparent-color"))throw new RenderContractException("TRANSPARENT_TEMPORAL_RESOURCE");return new(this,new(id,id,"transparent-pass",RenderBufferExtent.Render,id=="transparent-coverage"?RenderImageFormat.R32Float:RenderImageFormat.Rgba32Float,id=="transparent-color"?ShaderSemantic.LinearColor:ShaderSemantic.None)){ForwardTemporalAttachment=id};}
    private readonly List<RenderImageDefinition> images=[];
    public RenderResourceProfile ResourceProfile {get;private set;}
    public void UseResourceProfile(RenderResourceProfile profile)
    {if(!Enum.IsDefined(profile))throw new RenderContractException("RENDER_RESOURCE_PROFILE");if(passes.Count!=0||buffers.Count!=0||histories.Count!=0)throw new RenderContractException("RENDER_RESOURCE_PROFILE_BEFORE_DECLARATIONS");ResourceProfile=profile;}
    internal int PassCapacity=>ResourceProfile==RenderResourceProfile.Extended?24:16;
    internal int BufferCapacity=>ResourceProfile==RenderResourceProfile.Extended?24:16;
    /// <summary>GPU-only, explicit first-channel packing. Missing texture components read as zero, with alpha one.</summary>
    public RenderImage Image(string id,RenderStorageBuffer source,RenderImageFormat format=RenderImageFormat.Rgba32Float,ShaderSemantic semantic=ShaderSemantic.None)
    {
        ReadBuffer(source,RenderBufferUsage.StorageRead);
        if(source.Format!=RenderBufferFormat.Rgba32Float)throw new RenderContractException("RENDER_IMAGE_PACKED_BUFFER_UNSUPPORTED");
        if(!Enum.IsDefined(format))throw new RenderContractException("RENDER_IMAGE_FORMAT");
        if(semantic==ShaderSemantic.SrgbColor)throw new RenderContractException("RENDER_IMAGE_SRGB_UNSUPPORTED");
        if(semantic is not(ShaderSemantic.None or ShaderSemantic.LinearColor))throw new RenderContractException("RENDER_IMAGE_SEMANTIC");
        if(semantic!=ShaderSemantic.None&&format!=RenderImageFormat.Rgba32Float)throw new RenderContractException("RENDER_IMAGE_COLOR_CHANNELS");
        if(images.Count>=8||passes.Count>=PassCapacity)throw new RenderContractException("RENDER_IMAGE_CAPACITY");
        if(!ValidId(id)||!ids.Add(id))throw new RenderContractException("COLOR_PLAN_ID");
        var image=new RenderImageDefinition(id,"user-image-"+id,source.ResourceId,source.Extent,format,semantic);
        images.Add(image);passes.Add(new("user-"+id,"image",source.ResourceId,null,image.Resource,semantic,null,[],new(StringComparer.Ordinal)));
        return new(this,image);
    }
    internal void OwnImage(ColorSampleBinding binding)
    {if(binding.ImageProducer is {} image&&image.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");}
}
