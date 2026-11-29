namespace Engine.Rendering;

/// <summary>Choose which mesh faces to draw. Legacy draws both sides with the original normal.</summary>
public enum ForwardSide { Legacy, Front, Back, Double }

/// <summary>Choose the faces rendered into a shadow map. ThreeJs applies the r187 depth-shadow rule to Side.</summary>
public enum ForwardShadowSide { Legacy, Front, Back, Double, ThreeJs }

public enum ForwardDepthCompare { Less, Never, Equal, LessOrEqual, Greater, NotEqual, GreaterOrEqual, Always }

/// <summary>Vulkan depth bias. Factor scales the polygon slope; Units scale the depth format's minimum increment.</summary>
public readonly record struct ForwardPolygonOffset(float Factor, float Units);

/// <summary>Optional triangle rasterization settings. Null depth settings preserve the original blend defaults.</summary>
public readonly record struct ForwardRasterState
{
    public ForwardSide Side { get; init; }
    public ForwardShadowSide? ShadowSide { get; init; }
    public bool? DepthTest { get; init; }
    public bool? DepthWrite { get; init; }
    public ForwardDepthCompare DepthCompare { get; init; }
    public ForwardPolygonOffset? PolygonOffset { get; init; }
    public bool ForceSinglePass { get; init; }
    /// <summary>Draw the triangle edges at a fixed width of one pixel in Windows Forward.</summary>
    public bool Wireframe { get; init; }
    /// <summary>Converts fragment alpha to a sample mask in the multisampled Forward main view.</summary>
    public bool AlphaToCoverage { get; init; }

    internal bool UsesFacingNormals => Side is ForwardSide.Back or ForwardSide.Double;

    internal ForwardSide EffectiveShadowSide => ShadowSide switch
    {
        ForwardShadowSide.Front => ForwardSide.Front,
        ForwardShadowSide.Back => ForwardSide.Back,
        ForwardShadowSide.Double => ForwardSide.Double,
        ForwardShadowSide.ThreeJs when Side == ForwardSide.Front => ForwardSide.Back,
        ForwardShadowSide.ThreeJs when Side == ForwardSide.Back => ForwardSide.Front,
        ForwardShadowSide.ThreeJs when Side == ForwardSide.Double => ForwardSide.Double,
        ForwardShadowSide.ThreeJs => ForwardSide.Back,
        _ => ForwardSide.Legacy
    };

    internal void Validate(string material)
    {
        if (!Enum.IsDefined(Side) || (ShadowSide is { } shadow && !Enum.IsDefined(shadow)))
            throw new RenderContractException("MATERIAL_RASTER_SIDE", $"Material '{material}' has an unknown face side.");
        if (!Enum.IsDefined(DepthCompare))
            throw new RenderContractException("MATERIAL_DEPTH_COMPARE", $"Material '{material}' has an unknown depth comparison.");
        if (PolygonOffset is { } offset && (!float.IsFinite(offset.Factor) || !float.IsFinite(offset.Units)))
            throw new RenderContractException("MATERIAL_POLYGON_OFFSET", $"Material '{material}' requires finite polygon offset factor and units.");
    }
}
