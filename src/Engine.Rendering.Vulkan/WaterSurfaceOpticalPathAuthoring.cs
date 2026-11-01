using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Pure Color Compute declaration of a same-UV fallback path in Scene world units.
/// The direction is the original normalized Camera incident direction, not the refracted accepted donor ray.
/// The path applies to accepted air-side water pixels for both valid and missing same-UV background depth.
/// Upstream expressions are eager: callbacks must also remain finite for finite reconstructed clear-pixel inputs,
/// even where the water mask is false. The returned Float/None must be on the supplied Shader builder and in [0,maximum].
/// Nonfinite/out-of-range values reject the complete candidate rather than silently clamping or replacing the path.
/// Terrain-depth divided by a bounded vertical direction is an author's local approximation, not a terrain ray intersection.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceFallbackOpticalPath(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> incidentWorldDirection,
    ShaderExpr<ShaderFloat> maximumOpticalPath);

/// <summary>Pure fallback-path declaration using the current shading normal and exact air-to-water ray.
/// incidentWorldDirection is the normalized camera incident direction; refractedWorldDirection is the normalized
/// Snell direction blended by RefractionStrength, identical to the accepted donor confidence ray.
/// Returns finite [0,maximumOpticalPath] on this Color builder, including clear-pixel eager evaluation.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceRefractedFallbackOpticalPath(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> incidentWorldDirection,
    ShaderExpr<ShaderFloat3> shadingWorldNormal, ShaderExpr<ShaderFloat3> refractedWorldDirection,
    ShaderExpr<ShaderFloat> maximumOpticalPath);

public static partial class WaterSurfaceAuthoring
{
    internal static ShaderExpr<ShaderFloat> AppearanceFallbackOpticalPath(RenderShaderBuilder shader,
        WaterSurfaceFallbackOpticalPath callback, ShaderExpr<ShaderFloat3> world,
        ShaderExpr<ShaderFloat3> incident, ShaderExpr<ShaderFloat> maximum)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(callback);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WATER_SURFACE_OPTICAL_PATH_STAGE");
        var g = shader.Graph;
        // Validate the entire returned expression even if confidence or the final water mask hides the radiance.
        var result = g.Divide(callback(shader, world, incident, maximum), g.Constant(1f));
        Native(g, "waterAppearanceAuthoredFallbackPath", ShaderValueType.Float, ShaderSemantic.None,
            [new("path", ShaderValueType.Float), new("maximum", ShaderValueType.Float)],
            "(" + AppearanceFinite("path") + "&&" + AppearanceFinite("maximum")
            + "&&maximum>0.0&&path>=0.0&&path<=maximum?path:" + AppearanceInvalid + ")");
        return g.Divide(g.Call<ShaderFloat>("waterAppearanceAuthoredFallbackPath", null,
            ShaderValue.From(result), ShaderValue.From(maximum)), g.Constant(1f));
    }
}
