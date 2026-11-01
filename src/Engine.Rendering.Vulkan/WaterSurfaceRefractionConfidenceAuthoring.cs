using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Pure Color Compute declaration of an additional screen-donor confidence in [0,1].
/// WorldPosition and the normalized RefractionStrength-blended Snell ray use the current View.
/// FallbackOpticalPath is the finite authored path in Scene world units. The callback is evaluated
/// after fallback-path authoring, even at inactive/clear pixels, and must return a numerical Float
/// on this same builder. It can reduce existing strict donor confidence, never relax depth/ray checks.
/// Invalid values reject the candidate. No UV/path interpolation or extra Pass/History is implied.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceRefractionDonorConfidence(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> refractedWorldDirection,
    ShaderExpr<ShaderFloat> fallbackOpticalPath);

public static partial class WaterSurfaceAuthoring
{
    private static ShaderExpr<ShaderFloat> AppearanceRefractionDonorConfidence(RenderShaderBuilder shader,
        WaterSurfaceRefractionDonorConfidence callback, ShaderExpr<ShaderFloat3> world,
        ShaderExpr<ShaderFloat3> direction, ShaderExpr<ShaderFloat> path)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(callback);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WATER_REFRACTION_DONOR_CONFIDENCE_STAGE");
        var g = shader.Graph;
        var value = g.Divide(callback(shader, world, direction, path), g.Constant(1f));
        Native(g, "waterAppearanceAuthoredDonorConfidence", ShaderValueType.Float, ShaderSemantic.None,
            [new("confidence", ShaderValueType.Float)],
            "(" + AppearanceFinite("confidence") + "&&confidence>=0.0&&confidence<=1.0?confidence:" + AppearanceInvalid + ")");
        return g.Divide(g.Call<ShaderFloat>("waterAppearanceAuthoredDonorConfidence", null,
            ShaderValue.From(value)), g.Constant(1f));
    }
}
