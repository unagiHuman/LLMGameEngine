using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A declared layered data asset bound as a GLSL sampler without exposing its packed backing resource.</summary>
public sealed class RenderLayeredDataTexture
{
    internal RenderStorageBuffer Storage { get; }
    internal ShaderGlslVolumeLayout Layout { get; }
    internal RenderLayeredDataTexture(RenderStorageBuffer storage, ShaderGlslVolumeLayout layout) => (Storage, Layout) = (storage, layout);
}

public sealed partial class ColorPipelineBuilder
{
    public RenderLayeredDataTexture DataTexture(string id, Texture2DArrayAsset asset)
        => DeclareLayeredData(id, (asset ?? throw new ArgumentNullException(nameof(asset))).Layout);

    public RenderLayeredDataTexture DataTexture(string id, Texture3DAsset asset)
        => DeclareLayeredData(id, (asset ?? throw new ArgumentNullException(nameof(asset))).Layout);

    private RenderLayeredDataTexture DeclareLayeredData(string id, ShaderGlslVolumeLayout layout)
    {
        int width = layout.Levels[0].Width;
        var extent = new RenderBufferExtent(width, layout.Rows) { DeviceBudget = deviceBudget };
        extent.Validate();
        return new(DataTexture(id, width, layout.Rows, layout.Pack(), TextureFilter.Nearest), layout);
    }
}
