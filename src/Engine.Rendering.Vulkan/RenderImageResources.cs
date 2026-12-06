using Engine.Rendering;
using System.Numerics;

namespace Engine.Rendering.Vulkan;

public enum RenderResourceProfile { Standard, Extended, ExtendedGeometry, ComposedGeometry, DeviceBudget }
internal static class RenderResourceLimits
{
    internal static int Passes(RenderResourceProfile profile)=>profile switch{RenderResourceProfile.Standard=>16,RenderResourceProfile.Extended=>24,RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry=>32,RenderResourceProfile.DeviceBudget=>int.MaxValue,_=>throw new RenderContractException("RENDER_RESOURCE_PROFILE")};
    internal static int Buffers(RenderResourceProfile profile)=>Passes(profile);
    internal static int Histories(RenderResourceProfile profile)=>profile==RenderResourceProfile.DeviceBudget?int.MaxValue:profile is RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry?6:4;
    // Composed geometry may combine independent local extraction meshes with
    // numerical History. The explicit opt-in remains bounded by 32 passes,
    // 6 histories, 128 backend resources and the unchanged owned-byte budget.
    internal static int Combined(RenderResourceProfile profile)=>profile switch{RenderResourceProfile.Standard=>17,RenderResourceProfile.Extended=>32,RenderResourceProfile.ExtendedGeometry=>40,RenderResourceProfile.ComposedGeometry=>64,RenderResourceProfile.DeviceBudget=>int.MaxValue,_=>throw new RenderContractException("RENDER_RESOURCE_PROFILE")};
    // Explicit geometry graphs have a separate finite metadata capacity. All
    // profiles still undergo complete pre-draw graph and owned-byte validation.
    internal static RenderGraphCapacity GraphCapacity(RenderResourceProfile profile) => profile switch
    {
        RenderResourceProfile.DeviceBudget => RenderGraphCapacity.DeviceBudget,
        RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry => RenderGraphCapacity.ExtendedGeometry,
        RenderResourceProfile.Extended => RenderGraphCapacity.Extended,
        _ => RenderGraphCapacity.Standard
    };
    internal static int GraphResources(RenderResourceProfile profile)=>profile switch{RenderResourceProfile.Standard=>64,RenderResourceProfile.Extended=>96,RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry=>128,RenderResourceProfile.DeviceBudget=>int.MaxValue,_=>throw new RenderContractException("RENDER_RESOURCE_PROFILE")};
    // The opt-in geometry profile checks authored resources here. Source raster,
    // lighting, attachment aliases and diagnostic resources are counted by the
    // completed backend graph, before the first draw or History commit. A shared
    // Forward/Deferred reservation must not reject an otherwise legal graph.
    internal static int FixedResourceReservation(RenderResourceProfile profile)=>profile is RenderResourceProfile.DeviceBudget or RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry?0:18;
}
public enum RenderResourceLifetime { Retained, FrameTransient }
public enum RenderImageFormat { R32Float=1, Rg32Float=2, Rgba32Float=4, Rgba8Unorm=5, Rgba16Float=6 }
public sealed record RenderImageInspection(string Id,string Resource,string Source,RenderBufferExtent Extent,RenderImageFormat Format,ShaderSemantic Semantic);
internal sealed record RenderImageDefinition(string Id,string Resource,string Source,RenderBufferExtent Extent,RenderImageFormat Format,ShaderSemantic Semantic)
{
    internal Vector4? RasterClear { get; init; }
    internal int RasterBytesPerPixel => Format switch
    {
        RenderImageFormat.Rgba8Unorm => 4,
        RenderImageFormat.Rgba16Float => 8,
        _ => 16
    };
}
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
    internal int PassCapacity=>RenderResourceLimits.Passes(ResourceProfile);
    internal int BufferCapacity=>RenderResourceLimits.Buffers(ResourceProfile);
    internal int HistoryCapacity=>RenderResourceLimits.Histories(ResourceProfile);
    internal int CombinedCapacity=>RenderResourceLimits.Combined(ResourceProfile);
    /// <summary>GPU-only, explicit first-channel packing. Missing texture components read as zero, with alpha one.</summary>
    public RenderImage Image(string id,RenderStorageBuffer source,RenderImageFormat format=RenderImageFormat.Rgba32Float,ShaderSemantic semantic=ShaderSemantic.None)
    {
        ReadBuffer(source,RenderBufferUsage.StorageRead);
        if(source.Format!=RenderBufferFormat.Rgba32Float)throw new RenderContractException("RENDER_IMAGE_PACKED_BUFFER_UNSUPPORTED");
        if(format is not (RenderImageFormat.R32Float or RenderImageFormat.Rg32Float or RenderImageFormat.Rgba32Float))
            throw new RenderContractException("RENDER_IMAGE_FORMAT");
        if(semantic==ShaderSemantic.SrgbColor)throw new RenderContractException("RENDER_IMAGE_SRGB_UNSUPPORTED");
        if(semantic is not(ShaderSemantic.None or ShaderSemantic.LinearColor))throw new RenderContractException("RENDER_IMAGE_SEMANTIC");
        if(semantic!=ShaderSemantic.None&&format!=RenderImageFormat.Rgba32Float)throw new RenderContractException("RENDER_IMAGE_COLOR_CHANNELS");
        if (images.Any(image => image.RasterClear.HasValue && image.Id == id))
            throw new RenderContractException("COLOR_RASTER_MRT_NAME", "Use a different name for the packed image and the raster output.");
        ChargeDeclaration(id); if(ResourceProfile!=RenderResourceProfile.DeviceBudget&&images.Count>=8||passes.Count>=PassCapacity)throw new RenderContractException("RENDER_IMAGE_CAPACITY");
        if(!ValidId(id)||!ids.Add(id))throw new RenderContractException("COLOR_PLAN_ID");
        var image=new RenderImageDefinition(id,"user-image-"+id,source.ResourceId,source.Extent,format,semantic);
        images.Add(image);passes.Add(new("user-"+id,"image",source.ResourceId,null,image.Resource,semantic,null,[],new(StringComparer.Ordinal)));
        return new(this,image);
    }

    /// <summary>Declare the next GLSL raster location after the main color. The image has the main render extent.</summary>
    public RenderImage RasterOutput(string name, RenderImageFormat format, Vector4 clear)
    {
        if (!ShaderRasterOutputs.TargetName(name) || name == "scene" || images.Any(image => image.Id == name))
            throw new RenderContractException("COLOR_RASTER_MRT_NAME", "Choose a unique GLSL sampler name of at most 48 characters.");
        if (images.Count(image => image.RasterClear.HasValue) == 3)
            throw new RenderContractException("COLOR_RASTER_MRT_COUNT", "Declare at most three extra raster targets.");
        if (format is not (RenderImageFormat.Rgba8Unorm or RenderImageFormat.Rgba16Float or RenderImageFormat.Rgba32Float))
            throw new RenderContractException("COLOR_RASTER_MRT_FORMAT", "Use Rgba8Unorm, Rgba16Float or Rgba32Float.");
        float min = format == RenderImageFormat.Rgba8Unorm ? 0 : format == RenderImageFormat.Rgba16Float ? -65504 : -float.MaxValue;
        float max = format == RenderImageFormat.Rgba8Unorm ? 1 : format == RenderImageFormat.Rgba16Float ? 65504 : float.MaxValue;
        if (!new[] { clear.X, clear.Y, clear.Z, clear.W }.All(value => float.IsFinite(value) && value >= min && value <= max))
            throw new RenderContractException("COLOR_RASTER_MRT_CLEAR", "Choose finite clear values representable in the target format.");
        ChargeDeclaration(name);
        var definition = new RenderImageDefinition(name, "raster-output-" + name, "forward-pass",
            RenderBufferExtent.Render, format, ShaderSemantic.None) { RasterClear = clear };
        images.Add(definition);
        return new(this, definition);
    }

    internal ColorSampleBinding RequireRasterOutputSample(string name)
    {
        var definition = images.FirstOrDefault(image => image.RasterClear.HasValue && image.Id == name);
        if (definition is null)
            throw new RenderContractException("COLOR_RASTER_MRT_SAMPLE_UNDECLARED", $"Declare RasterOutput(\"{name}\", ...) in ConfigureTargets.");
        return ColorSampleBinding.Image(new(this, definition));
    }
    internal void OwnImage(ColorSampleBinding binding)
    {if(binding.ImageProducer is {} image&&image.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");}
}
