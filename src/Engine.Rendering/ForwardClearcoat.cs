namespace Engine.Rendering;

/// <summary>Standard Forward dielectric coat over the base surface.</summary>
public sealed record ForwardClearcoat(float Amount = 0, float Roughness = 0)
{
    internal void Validate()
    {
        if (!float.IsFinite(Amount) || Amount is < 0 or > 1 || !float.IsFinite(Roughness) || Roughness is < 0 or > 1)
            throw new RenderContractException("MATERIAL_CLEARCOAT_RANGE", "Clearcoat amount and roughness must be finite and in [0,1].");
    }
}
