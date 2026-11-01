using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Pure Color Compute declaration of an explicit local ground/medium fallback radiance.
/// Position uses Scene world units and direction is the original normalized Camera incident direction.
/// Returns Float4/LinearColor on the supplied builder: finite RGB in [0,65536], alpha in [0,1].
/// RGB is linear HDR radiance, before water absorption/scattering; the optical composite ignores its alpha.
/// The baseline applies for both valid and missing same-UV background depth, then mixes with the accepted donor
/// optical radiance by existing refraction confidence. It does not claim to recover screen-occluded geometry.
/// Expressions are eager and must stay finite for finite reconstructed clear-pixel inputs, including inactive water pixels.
/// Invalid values reject the complete candidate; no implicit saturation or sky substitution is performed.</summary>
public delegate ShaderExpr<ShaderFloat4> WaterSurfaceFallbackRadiance(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> incidentWorldDirection);

public static partial class WaterSurfaceAuthoring
{
    internal static ShaderExpr<ShaderFloat4> AppearanceFallbackRadiance(RenderShaderBuilder shader,
        WaterSurfaceFallbackRadiance callback, ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> incident)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(callback);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WATER_SURFACE_FALLBACK_RADIANCE_STAGE");
        var g = shader.Graph;
        var value = g.Divide(callback(shader, world, incident), g.Constant(Vector4.One));
        Native(g, "waterAppearanceAuthoredFallbackRadiance", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("radiance", ShaderValueType.Float4, ShaderSemantic.LinearColor)],
            "(" + AppearanceFinite("radiance") + "&&all(radiance.rgb>=0.0)&&all(radiance.rgb<=65536.0)"
            + "&&radiance.a>=0.0&&radiance.a<=1.0?radiance:float4(" + AppearanceInvalid + "))");
        return g.Divide(g.Call<ShaderFloat4>("waterAppearanceAuthoredFallbackRadiance", null,
            ShaderValue.From(value)), g.Constant(Vector4.One));
    }
}
