namespace Engine.Rendering;

/// <summary>Thin-film interference with thickness specified in nanometers.</summary>
public sealed record ForwardIridescence(float Amount, float Ior = 1.3f, float ThicknessMinimum = 100, float ThicknessMaximum = 400)
{
    /// <summary>Data texture with an amount multiplier in R.</summary>
    public ForwardMaterialMap? AmountMap { get; init; }
    /// <summary>Data texture with the thickness interpolation parameter in G. The maximum is used without a map.</summary>
    public ForwardMaterialMap? ThicknessMap { get; init; }

    internal void Validate()
    {
        if (!float.IsFinite(Amount) || Amount is < 0 or > 1 || !float.IsFinite(Ior) || Ior < 1 ||
            !float.IsFinite(ThicknessMinimum) || !float.IsFinite(ThicknessMaximum) ||
            ThicknessMinimum < 0 || ThicknessMaximum < ThicknessMinimum)
            throw new RenderContractException("MATERIAL_IRIDESCENCE_FACTOR",
                "Expected amount in [0,1], finite IOR >= 1 and finite ordered nonnegative film thicknesses.");
    }
}
