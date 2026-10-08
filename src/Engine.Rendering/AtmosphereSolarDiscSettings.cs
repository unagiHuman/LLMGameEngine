namespace Engine.Rendering;

/// <summary>Opt-in display of the same atmosphere Sun. Apparent size does not change the physical light,
/// scattering source, Shadow or disk-free IBL. Radiance is normalized to the source beam-normal irradiance.</summary>
public sealed record AtmosphereSolarDiscSettings
{
    public const float MinimumAngularDiameterDegrees = 2f * .00001f * 180f / MathF.PI;
    public const float MaximumAngularDiameterDegrees = 2f * .1f * 180f / MathF.PI;

    /// <summary>Visual angular diameter in degrees. Null uses twice the source solar angular radius.</summary>
    public float? ApparentAngularDiameterDegrees { get; init; }
    /// <summary>Linear projected-disc limb darkening in [0,1]. Zero is a uniform disc.
    /// Dividing by its projected mean (1-u/3) preserves beam-normal irradiance.</summary>
    public float LimbDarkening { get; init; } = .6f;
    /// <summary>Use an explicitly supplied pixel chord footprint to filter the edge.
    /// The current-view recipe derives an approximate square-pixel footprint from two neighboring rays.</summary>
    public bool PixelEdgeFiltering { get; init; } = true;
    /// <summary>Optional artistic Sun flare diameter in degrees, in [0,90]. Zero disables it.
    /// This display effect adds radiance beyond the physical atmosphere and energy-normalized disc.</summary>
    public float FlareAngularDiameterDegrees { get; init; }
    /// <summary>Artistic radial flare falloff exponent, in [.1,16].</summary>
    public float FlareFalloff { get; init; } = 4f;
    /// <summary>Artistic flare peak radiance multiplier of the attenuated beam-normal Sun irradiance,
    /// in [0,8]. Zero disables the effect; this multiplier is a visual convention, not an energy conversion.</summary>
    public float FlareMultiplier { get; init; }

    internal void Validate()
    {
        if (ApparentAngularDiameterDegrees is { } diameter && (!float.IsFinite(diameter)
            || diameter < MinimumAngularDiameterDegrees || diameter > MaximumAngularDiameterDegrees))
            throw new RenderContractException("ATMOSPHERE_SOLAR_DISC");
        if (!float.IsFinite(LimbDarkening) || LimbDarkening is < 0f or > 1f)
            throw new RenderContractException("ATMOSPHERE_SOLAR_LIMB_DARKENING");
        if (!float.IsFinite(FlareAngularDiameterDegrees) || FlareAngularDiameterDegrees is < 0f or > 90f
            || !float.IsFinite(FlareFalloff) || FlareFalloff is < .1f or > 16f
            || !float.IsFinite(FlareMultiplier) || FlareMultiplier is < 0f or > 8f)
            throw new RenderContractException("ATMOSPHERE_SOLAR_FLARE");
        float flareRadius = FlareAngularDiameterDegrees * (MathF.PI / 360f);
        if (FlareAngularDiameterDegrees > 0f && 2f * MathF.Sin(flareRadius * .5f) == 0f)
            throw new RenderContractException("ATMOSPHERE_SOLAR_FLARE");
    }
}
