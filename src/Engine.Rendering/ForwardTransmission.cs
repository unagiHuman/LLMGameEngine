using System.Numerics;

namespace Engine.Rendering;

/// <summary>Screen-space transmission and absorption through a dielectric volume in Windows HDR Forward.</summary>
public sealed record ForwardTransmission(float Amount, float Thickness = 0)
{
    /// <summary>Linear RGB remaining after light travels AttenuationDistance world units.</summary>
    public Vector3 AttenuationColorLinear { get; init; } = Vector3.One;
    /// <summary>Positive infinity disables absorption.</summary>
    public float AttenuationDistance { get; init; } = float.PositiveInfinity;
    /// <summary>Linear transmission multiplier in R.</summary>
    public ForwardMaterialMap? AmountMap { get; init; }
    /// <summary>Linear local-space thickness multiplier in G.</summary>
    public ForwardMaterialMap? ThicknessMap { get; init; }

    internal void Validate()
    {
        var color = AttenuationColorLinear;
        if (!float.IsFinite(Amount) || Amount is < 0 or > 1 || !float.IsFinite(Thickness) || Thickness < 0 ||
            !(AttenuationDistance > 0) || !RenderMath.Finite(color) ||
            Vector3.Clamp(color, Vector3.Zero, Vector3.One) != color)
            throw new RenderContractException("MATERIAL_TRANSMISSION_FACTOR",
                "Expected amount and attenuation color in [0,1], finite nonnegative thickness, and positive attenuation distance.");
    }
}
