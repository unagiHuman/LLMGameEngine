using System.Numerics;
using System.Text.Json.Serialization;

namespace Engine.Rendering;

/// <summary>Optional dielectric reflectance for the standard Windows Forward surface.</summary>
public sealed record ForwardDielectricSpecular
{
    /// <summary>Index of refraction relative to air. One produces zero reflectance at normal incidence.</summary>
    public float Ior { get; init; } = 1.5f;
    /// <summary>Linear multiplier in [0,1] for dielectric specular intensity.</summary>
    public float Intensity { get; init; } = 1;
    /// <summary>Linear RGB tint in [0,1] for dielectric specular reflectance.</summary>
    public Vector3 ColorLinear { get; init; } = Vector3.One;

    /// <summary>Data texture with the dielectric specular intensity multiplier in A.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardMaterialMap? IntensityMap { get; init; }
    /// <summary>sRGB texture with the dielectric specular color multiplier in RGB.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardMaterialMap? ColorMap { get; init; }

    internal bool HasMaps => IntensityMap is not null || ColorMap is not null;

    internal void Validate()
    {
        if (!float.IsFinite(Ior) || Ior < 1 || !float.IsFinite(Intensity) || Intensity is < 0 or > 1 ||
            !RenderMath.Finite(ColorLinear) || Vector3.Clamp(ColorLinear, Vector3.Zero, Vector3.One) != ColorLinear)
            throw new RenderContractException("MATERIAL_DIELECTRIC_SPECULAR_RANGE",
                "Expected finite IOR >= 1 and specular intensity and linear RGB in [0,1].");
    }

    internal Vector3 Reflectance()
    {
        float ratio = (Ior - 1) / (Ior + 1);
        return ColorLinear * (ratio * ratio * Intensity);
    }
}
