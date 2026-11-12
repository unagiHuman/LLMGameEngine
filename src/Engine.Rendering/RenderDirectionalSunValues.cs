namespace Engine.Rendering;

/// <summary>One immutable, internally consistent candidate for a named directional Sun and its shadow.</summary>
public sealed class RenderDirectionalSunValues
{
    /// <summary>The original or currently accepted producer handle, not an unrelated same-ID declaration.</summary>
    public RenderDirectionalShadow Owner { get; }
    public RenderLight Sun { get; }
    public RenderDirectionalShadow Shadow { get; }

    public RenderDirectionalSunValues(RenderDirectionalShadow owner,RenderLight sun, RenderDirectionalShadow shadow)
    {
        ArgumentNullException.ThrowIfNull(owner);ArgumentNullException.ThrowIfNull(sun); ArgumentNullException.ThrowIfNull(shadow);
        if(owner.Id!=shadow.Id)throw new RenderContractException("RENDER_SUN_OWNER");
        if (sun.Type != RenderLightType.Directional || !sun.CastShadow || sun.Id != shadow.LightId || sun.DirectionToLight != shadow.DirectionToLight)
            throw new RenderContractException("RENDER_SUN_DIRECTION_MISMATCH");
        Owner=owner;Sun=sun; Shadow=shadow;
    }
}
