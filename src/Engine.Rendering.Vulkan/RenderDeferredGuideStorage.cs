using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Decoded preserves numeric Buffer/Image guides. GBufferImage reuses the declared normal.xyz/roughness.w precision; half normals should be normalized before unit-vector math.</summary>
public enum RenderDeferredGuideStorage { Decoded, GBufferImage }

internal static class RenderDeferredGuideContract
{
    internal static int Attachment(RenderGBufferLayout layout)
    {
        var n = layout.Find(RenderGBufferChannel.NormalX);
        var y = layout.Find(RenderGBufferChannel.NormalY);
        var z = layout.Find(RenderGBufferChannel.NormalZ);
        var r = layout.Find(RenderGBufferChannel.Roughness);
        if (n.Component != 0 || y != (n.Attachment, 1) || z != (n.Attachment, 2) || r != (n.Attachment, 3))
            throw new RenderContractException("DEFERRED_DIRECT_GUIDE_LAYOUT: require NormalX/Y/Z,Roughness in one floating-point RGBA plane");
        return n.Attachment;
    }
}

public sealed record RenderDeferredGuideInspection(RenderDeferredGuideStorage Storage, string? SourceAttachment,
    ulong SampledImageView, bool CopiesGuide, long GuideStorageBytes);

public sealed unsafe partial class ForwardRenderer
{
    public RenderDeferredGuideInspection InspectDeferredGuideStorage()
    {
        Own(); var definition = _pipelinePaths?.ColorPipeline?.Deferred ?? throw new RenderContractException("DEFERRED_NOT_CONFIGURED");
        return new(definition.GuideStorage, UsesDirectDeferredGuide ? definition.Layout.Attachments[RenderDeferredGuideContract.Attachment(definition.Layout)].Id : null,
            _surfaceData?.View.Handle ?? 0, _deferredGuides is not null && UsesSurfaceImage,
            _deferredGuides is null ? 0 : GBufferLighting(_deferredGuides).LogicalBytes + (UsesSurfaceImage ? (long)_renderWidth * _renderHeight * 16 : 0));
    }
    private bool UsesDirectDeferredGuide => _pipelinePaths?.ColorPipeline?.Deferred?.GuideStorage == RenderDeferredGuideStorage.GBufferImage;
    private string? DirectDeferredGuideResource => UsesDirectDeferredGuide
        ? "gbuffer-" + _deferredGeometry!.Id + "-" + GBuffer(_deferredGeometry).Default.Layout.Attachments[RenderDeferredGuideContract.Attachment(GBuffer(_deferredGeometry).Default.Layout)].Id
        : null;
    private void BindDirectDeferredGuide()
    {
        if (UsesDirectDeferredGuide && UsesSurfaceImage)
        {
            var source = GBuffer(_deferredGeometry!);
            _surfaceData = source.Colors[RenderDeferredGuideContract.Attachment(source.Default.Layout)];
        }
    }
}
