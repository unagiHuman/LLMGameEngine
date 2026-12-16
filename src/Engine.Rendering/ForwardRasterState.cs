namespace Engine.Rendering;

/// <summary>Choose which mesh faces to draw. Legacy draws both sides with the original normal.</summary>
public enum ForwardSide { Legacy, Front, Back, Double }

/// <summary>Choose the faces rendered into a shadow map. ThreeJs applies the r187 depth-shadow rule to Side.</summary>
public enum ForwardShadowSide { Legacy, Front, Back, Double, ThreeJs }

public enum ForwardDepthCompare { Less, Never, Equal, LessOrEqual, Greater, NotEqual, GreaterOrEqual, Always }

/// <summary>Vulkan depth bias. Factor scales the polygon slope; Units scale the depth format's minimum increment.</summary>
public readonly record struct ForwardPolygonOffset(float Factor, float Units);

/// <summary>Stencil comparison of the reference against the stored value, as Three.js <c>stencilFunc</c>. Always is the default.</summary>
public enum ForwardStencilFunc { Always, Never, Less, Equal, LessOrEqual, Greater, NotEqual, GreaterOrEqual }

/// <summary>Stencil operation, as Three.js stencil ops. Increment and Decrement clamp to 0..255; the Wrap forms wrap around.</summary>
public enum ForwardStencilOp { Keep, Zero, Replace, Increment, Decrement, IncrementWrap, DecrementWrap, Invert }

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
    // Three uses the actual output alpha. The legacy masked API has a fixed .5 single-sample fallback.
    internal bool ThreeAlphaToCoverage { get; init; }

    /// <summary>Run the stencil test and operations below (Three.js <c>material.stencilWrite</c>). The renderer must be created
    /// with a stencil buffer: <c>RenderPipelineSettings.Stencil</c>, in a game skeleton <c>hdr-forward stencil</c> in skeleton-render-profile.txt
    /// (Three.js <c>new WebGLRenderer({ stencil: true })</c>). The buffer is cleared to 0 each frame.</summary>
    public bool StencilWrite { get; init; }
    /// <summary>Comparison of <see cref="StencilRef"/> with the stored value (Three.js <c>stencilFunc</c>). Default Always.</summary>
    public ForwardStencilFunc StencilFunc { get; init; }
    /// <summary>Reference value 0..255 (Three.js <c>stencilRef</c>).</summary>
    public byte StencilRef { get; init; }
    /// <summary>Bits compared; null is 0xFF (Three.js <c>stencilFuncMask</c>).</summary>
    public byte? StencilFuncMask { get; init; }
    /// <summary>Bits written; null is 0xFF (Three.js <c>stencilWriteMask</c>).</summary>
    public byte? StencilWriteMask { get; init; }
    /// <summary>Operation when the stencil test fails (Three.js <c>stencilFail</c>). Default Keep.</summary>
    public ForwardStencilOp StencilFail { get; init; }
    /// <summary>Operation when the stencil test passes and the depth test fails (Three.js <c>stencilZFail</c>). Default Keep.</summary>
    public ForwardStencilOp StencilZFail { get; init; }
    /// <summary>Operation when both tests pass (Three.js <c>stencilZPass</c>). Default Keep.</summary>
    public ForwardStencilOp StencilZPass { get; init; }
    /// <summary>False writes no color, object id or surface data; depth and stencil still follow their settings
    /// (Three.js <c>material.colorWrite</c>). Null is true. The shadow pass ignores it, as in Three.js.</summary>
    public bool? ColorWrite { get; init; }

    public ForwardColorBlend? ColorBlend { get; init; }
    public bool SortBackToFront { get; init; }

    internal bool UsesStencil => StencilWrite || StencilFunc != default || StencilRef != 0 || StencilFuncMask is not null ||
        StencilWriteMask is not null || StencilFail != default || StencilZFail != default || StencilZPass != default;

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
        ColorBlend?.Validate(material);
        if (!Enum.IsDefined(Side) || (ShadowSide is { } shadow && !Enum.IsDefined(shadow)))
            throw new RenderContractException("MATERIAL_RASTER_SIDE", $"Material '{material}' has an unknown face side.");
        if (!Enum.IsDefined(DepthCompare))
            throw new RenderContractException("MATERIAL_DEPTH_COMPARE", $"Material '{material}' has an unknown depth comparison.");
        if (PolygonOffset is { } offset && (!float.IsFinite(offset.Factor) || !float.IsFinite(offset.Units)))
            throw new RenderContractException("MATERIAL_POLYGON_OFFSET", $"Material '{material}' requires finite polygon offset factor and units.");
        if (!Enum.IsDefined(StencilFunc) || !Enum.IsDefined(StencilFail) || !Enum.IsDefined(StencilZFail) || !Enum.IsDefined(StencilZPass))
            throw new RenderContractException("MATERIAL_STENCIL_STATE", $"Material '{material}' has an unknown stencil function or operation.");
        if (UsesStencil && !StencilWrite)
            throw new RenderContractException("MATERIAL_STENCIL_STATE",
                $"Material '{material}' sets stencil values without StencilWrite = true. As in Three.js, the stencil test and operations run only when StencilWrite is true.");
    }
}
