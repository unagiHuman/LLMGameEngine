using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Raw linear RGB diagnostics within valid, monotonic, nearest-surface water candidate pixels;
/// outside that region RGB is zero and alpha is one. These views replace the existing water Color output,
/// add no Pass/Resource/History and require a complete candidate when changed. All channels are unitless.
/// The air-side eligibility test is independent of normal-facing acceptance; it does not prove the eye is above water.</summary>
public enum WaterSurfaceDiagnosticView
{
    None,
    /// <summary>RGB=(candidate eligibility, accepted air-side mask, 0). Red identifies facing rejection.</summary>
    AirSideMask,
    /// <summary>RGB=(clamped -dot(incident, interpolated geometric normal), clamped opposite dot, 1).</summary>
    GeometricFacing,
    /// <summary>RGB=(accepted refraction confidence, 1-confidence, 0). Confidence includes strict donor-depth/ray tests.</summary>
    RefractionConfidence,
    /// <summary>RGB=(same-UV behind-water fallback valid, accepted donor valid, air-side active).</summary>
    FallbackValidity,
    /// <summary>RGB=(accepted optical path/maximum, same-UV fallback path/maximum, refraction confidence).
    /// Paths and maximum use the same Scene world units. Inactive accepted path is zero.</summary>
    OpticalPath
}

public static partial class WaterSurfaceAuthoring
{
    internal static ShaderExpr<ShaderFloat4> DiagnosticColour(ShaderGraphBuilder g, WaterSurfaceDiagnosticView view,
        ShaderExpr<ShaderBool> eligible, ShaderExpr<ShaderBool> active, ShaderExpr<ShaderFloat3> incident,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> confidence, ShaderExpr<ShaderBool> fallbackValid,
        ShaderExpr<ShaderBool> acceptedValid, ShaderExpr<ShaderFloat4> signal, ShaderExpr<ShaderFloat> fallbackPath,
        ShaderExpr<ShaderFloat> maximum)
    {
        string rgb = view switch
        {
            WaterSurfaceDiagnosticView.AirSideMask => "float3(1.0,active?1.0:0.0,0.0)",
            WaterSurfaceDiagnosticView.GeometricFacing => "float3(saturate(-dot(incident,normal)),saturate(dot(incident,normal)),1.0)",
            WaterSurfaceDiagnosticView.RefractionConfidence => "float3(confidence,1.0-confidence,0.0)",
            WaterSurfaceDiagnosticView.FallbackValidity => "float3(fallbackValid?1.0:0.0,acceptedValid?1.0:0.0,active?1.0:0.0)",
            WaterSurfaceDiagnosticView.OpticalPath => "float3(saturate(signal.z/maximum),saturate(fallbackPath/maximum),confidence)",
            _ => throw new RenderContractException("WATER_SURFACE_DIAGNOSTIC_VIEW")
        };
        // Keep one bounded declaration per diagnostic variant. The helper runs in the ordinary Color Compute stage.
        Native(g, "waterSurfaceDiagnostic", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("eligible", ShaderValueType.Bool), new("active", ShaderValueType.Bool),
             new("incident", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
             new("confidence", ShaderValueType.Float), new("fallbackValid", ShaderValueType.Bool), new("acceptedValid", ShaderValueType.Bool),
             new("signal", ShaderValueType.Float4), new("fallbackPath", ShaderValueType.Float), new("maximum", ShaderValueType.Float)],
            "float4(eligible?" + rgb + ":float3(0.0),1.0)");
        return g.Call<ShaderFloat4>("waterSurfaceDiagnostic", null, ShaderValue.From(eligible), ShaderValue.From(active),
            ShaderValue.From(incident), ShaderValue.From(normal), ShaderValue.From(confidence), ShaderValue.From(fallbackValid),
            ShaderValue.From(acceptedValid), ShaderValue.From(signal), ShaderValue.From(fallbackPath), ShaderValue.From(maximum));
    }
}
