using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit late same-view linear HDR raster. Selected instances must use named non-temporal
/// premultiplied materials and cannot cast shadows. Primary opaque depth/identity remain authoritative.
/// One layer is supported. It uses one RGBA32F scratch image and one RGBA32F output buffer.</summary>
public sealed class RenderPremultipliedLayerDefinition
{
    public const string Capability = "deferred-premultiplied-layer-v1";
    public RenderSceneSelection Selection { get; }
    public string DepthResourceId => "depth";
    public RenderPremultipliedLayerDefinition(RenderSceneSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if(selection.Mode!=RenderSceneSelectionMode.Include || selection.ObjectIds.Count==0)
            throw new RenderContractException("PREMULTIPLIED_LAYER_INCLUDE_REQUIRED");
        Selection = RenderSceneSelection.Include(selection.ObjectIds.ToArray());
    }
    public long LogicalBytes(int width,int height)
    {
        if(width<1||height<1)throw new RenderContractException("PREMULTIPLIED_LAYER_EXTENT");
        return checked((long)width*height*32); // scratch + independently owned output; borrowed Depth/ID add zero
    }
}

public sealed partial class ColorPipelineBuilder
{
    /// <summary>Composite a selected named premultiplied scene subset over an existing linear HDR color.
    /// Depth must be this builder's primary same-view opaque depth. Deferred composition is mandatory;
    /// no implicit selection, water replacement, alpha cutout or Temporal History is introduced.</summary>
    public RenderColor PremultipliedLayer(string id,RenderColor input,RenderDepth depth,RenderSceneSelection selection)
    {
        Own(input);ArgumentNullException.ThrowIfNull(depth);
        if(depth.Owner!=this||depth.ResourceId!="depth")throw new RenderContractException("PREMULTIPLIED_LAYER_DEPTH_OWNER");
        if(input.ColorSpace!=ShaderSemantic.LinearColor)throw new RenderContractException("PREMULTIPLIED_LAYER_LINEAR_REQUIRED");
        if(passes.Any(p=>p.PremultipliedLayer is not null))throw new RenderContractException("PREMULTIPLIED_LAYER_CAPACITY");
        var definition=new RenderPremultipliedLayerDefinition(selection);
        var output=Add(id,"premultiplied-layer",input,null,ShaderSemantic.LinearColor,null,[],new(StringComparer.Ordinal));
        passes[^1]=passes[^1] with{PremultipliedLayer=definition};return output;
    }
}

public sealed partial class ColorPipelinePlan
{
    public bool UsesPremultipliedLayer => passes.Any(p=>p.PremultipliedLayer is not null);
    internal RenderPremultipliedLayerDefinition? PremultipliedLayer => passes.SingleOrDefault(p=>p.PremultipliedLayer is not null)?.PremultipliedLayer;
    internal void ValidatePremultipliedLayerPlan()
    {
        var layers=passes.Where(p=>p.PremultipliedLayer is not null||p.Kind=="premultiplied-layer").ToArray();
        if(layers.Length==0)return;
        if(layers.Length!=1)throw new RenderContractException("PREMULTIPLIED_LAYER_CAPACITY");
        var layer=layers[0];
        if(layer.PremultipliedLayer is null||layer.Kind!="premultiplied-layer"||layer.Shader is not null||layer.OutputSpace!=ShaderSemantic.LinearColor
            ||layer.Samples.Count!=0||layer.ComputePair is not null||layer.UpdateMode!=RenderComputeUpdateMode.EveryFrame)
            throw new RenderContractException("PREMULTIPLIED_LAYER_CONTRACT");
        if(Deferred is null)throw new RenderContractException("PREMULTIPLIED_LAYER_DEFERRED_REQUIRED");
    }
}
