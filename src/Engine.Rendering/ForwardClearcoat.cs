using System.Numerics;
using System.Text.Json.Serialization;

namespace Engine.Rendering;

/// <summary>Standard Forward dielectric coat over the base surface.</summary>
public sealed record ForwardClearcoat(float Amount = 0, float Roughness = 0)
{
    /// <summary>Data texture with the coat amount multiplier in R.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardMaterialMap? AmountMap { get; init; }
    /// <summary>Data texture with the coat roughness multiplier in G.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardMaterialMap? RoughnessMap { get; init; }
    /// <summary>Data texture with tangent-space RGB for the coat's independent normal.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardMaterialMap? NormalMap { get; init; }
    /// <summary>Optional signed XY multipliers for the decoded coat normal.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector2? NormalScale { get; init; }

    internal bool HasMaps => AmountMap is not null || RoughnessMap is not null || NormalMap is not null;

    internal void Validate()
    {
        if (!float.IsFinite(Amount) || Amount is < 0 or > 1 || !float.IsFinite(Roughness) || Roughness is < 0 or > 1)
            throw new RenderContractException("MATERIAL_CLEARCOAT_RANGE", "Clearcoat amount and roughness must be finite and in [0,1].");
        if (NormalScale is { } scale && (!float.IsFinite(scale.X) || !float.IsFinite(scale.Y)))
            throw new RenderContractException("MATERIAL_CLEARCOAT_NORMAL_SCALE", "Expected a finite clearcoat normal scale.");
    }
}
