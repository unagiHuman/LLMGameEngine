using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Distance fog using the existing depth-based color pass. Sky pixels have no opaque surface and retain their color.</summary>
public static class ForwardDepthFog
{
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardDepthFogSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        if (input.Owner != colors || input.ColorSpace != ShaderSemantic.LinearColor ||
            input.OutputEncoding != ColorOutputEncoding.SceneLinear)
            throw new RenderContractException("FORWARD_DEPTH_FOG_COLOR_INPUT", "Depth fog requires scene-linear color from the same builder.");
        var program = ColorShaderAuthoring.SceneDepthFog(settings);
        return colors.Shader(id, input, cooker.Cook(program, RenderShaderKind.Color, cancellationToken).Package);
    }
}

public sealed partial class RenderAuthoringComposer
{
    public RenderColor DepthFog(string id, RenderColor input, ForwardDepthFogSettings settings)
        => ForwardDepthFog.Add(Resources, cooker, id, input, settings, cancellation);
}
