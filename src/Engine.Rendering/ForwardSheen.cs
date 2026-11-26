using System.Numerics;

namespace Engine.Rendering;

/// <summary>Colored fabric sheen lobe used by the standard Forward surface.</summary>
public sealed record ForwardSheen(float Amount, Vector3 ColorLinear, float Roughness = 1)
{
    /// <summary>sRGB multiplier for linear sheen color.</summary>
    public ForwardMaterialMap? ColorMap { get; init; }
    /// <summary>Sheen roughness multiplier in A.</summary>
    public ForwardMaterialMap? RoughnessMap { get; init; }

    internal bool Enabled => Amount > 0 && ColorLinear != Vector3.Zero;

    internal void Validate()
    {
        if (!float.IsFinite(Amount) || Amount is < 0 or > 1 ||
            !float.IsFinite(Roughness) || Roughness is < 0 or > 1 ||
            !RenderMath.Finite(ColorLinear) || Vector3.Clamp(ColorLinear, Vector3.Zero, Vector3.One) != ColorLinear)
            throw new RenderContractException("MATERIAL_SHEEN_FACTOR", "Sheen amount, linear color, and roughness must be in [0,1].");
    }
}
