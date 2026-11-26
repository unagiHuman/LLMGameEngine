namespace Engine.Rendering;

/// <summary>Directional GGX reflection with counterclockwise rotation in radians from the tangent.</summary>
public sealed record ForwardAnisotropy(float Strength, float Rotation = 0)
{
    /// <summary>Data texture with tangent-space direction in RG and strength multiplier in B.</summary>
    public ForwardMaterialMap? Map { get; init; }

    internal void Validate()
    {
        if (!float.IsFinite(Strength) || Strength is < 0 or > 1 || !float.IsFinite(Rotation))
            throw new RenderContractException("MATERIAL_ANISOTROPY_FACTOR",
                "Expected anisotropy strength in [0,1] and finite rotation in radians.");
    }
}
