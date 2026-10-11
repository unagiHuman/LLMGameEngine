using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Borrowed same-frame exact uint ObjectId and device Depth from one declared Deferred Layer.
/// No Motion metadata, new raster output, CPU image transfer or previous-frame validity is implied.</summary>
public sealed class RenderIdentity
{
    internal ColorPipelineBuilder Owner { get; }
    public string ResourceId => DepthResourceId;
    public string DepthResourceId { get; }
    public string ObjectIdResourceId { get; }
    internal RenderIdentity(ColorPipelineBuilder owner, string depthResourceId, string objectIdResourceId)
    { Owner = owner; DepthResourceId = depthResourceId; ObjectIdResourceId = objectIdResourceId; }
}
