namespace Engine.Rendering;

/// <summary>Optional distance quality for an indexed generated surface. The reference is a cheap,
/// camera-independent local-space position at the same fixed parameter UV as the full surface.
/// MaximumDisplacementRadius bounds every full surface position's distance from that reference
/// for all accepted inputs. It protects near vertices without changing their topology or UV.
/// A target-owned build policy activates the declaration; ordinary desktop declarations remain unchanged.</summary>
public sealed record GeometryDistanceLodDeclaration(
    Func<ShaderGraphBuilder, ShaderExpr<ShaderFloat2>, ShaderExpr<ShaderFloat3>> ReferencePosition,
    float MaximumDisplacementRadius)
{
    public float NearDistance { get; init; } = 20f;
    public float TransitionDistance { get; init; } = 8f;
    public int FarStride { get; init; } = 4;

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(ReferencePosition);
        if (!float.IsFinite(MaximumDisplacementRadius) || MaximumDisplacementRadius is <= 0 or > 100000
            || !float.IsFinite(NearDistance) || NearDistance is <= 0 or > 100000
            || !float.IsFinite(TransitionDistance) || TransitionDistance is <= 0 or > 100000
            || FarStride is not (2 or 4))
            throw new RenderContractException("GEOMETRY_DISTANCE_LOD_DECLARATION");
    }
}
