namespace Engine.Rendering;

/// <summary>Explicit directional-shadow comparison filtering. Changing the filter requires a newly cooked sampling product.</summary>
public enum RenderShadowFilter
{
    /// <summary>Legacy nearest-texel comparison, optionally averaged over an integer 3x3 PCF kernel.</summary>
    Nearest,
    /// <summary>Bilinearly interpolate four per-texel comparison results, optionally averaged over a 3x3 PCF kernel.</summary>
    Interpolated
}
