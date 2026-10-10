using System.Numerics;

namespace Engine.Rendering;

/// <summary>
/// Immutable spherical atmosphere source. Distances and inverse-distance coefficients use metres;
/// RGB solar irradiance is linear beam-normal energy per area, and scattered RGB is energy per area per steradian.
/// The RGB channels are an authored approximation to a spectrum. The default is the legacy single-scattering source.
/// </summary>
public sealed record AtmosphereParameters
{
    public float MetresPerWorldUnit { get; init; } = 1f;
    public float PlanetRadiusMetres { get; init; } = 6_360_000f;
    public float AtmosphereRadiusMetres { get; init; } = 6_460_000f;
    /// <summary>The observer is above the planet's +Y pole. Altitude is measured from the opaque ground sphere.</summary>
    public float ObserverAltitudeMetres { get; init; } = 2f;
    /// <summary>Unit world-space direction toward the sun. Direction is not silently normalized.</summary>
    public Vector3 SunDirection { get; init; } = Vector3.UnitY;
    public Vector3 SolarIrradiance { get; init; } = new(1f);
    /// <summary>Separate display-disc radius. The solar disc is excluded from BakeSkyRadiance and scattering integrals.</summary>
    public float SolarAngularRadiusRadians { get; init; } = .004675f;
    public Vector3 RayleighScatteringPerMetre { get; init; } = new(5.802e-6f, 13.558e-6f, 33.1e-6f);
    public float RayleighScaleHeightMetres { get; init; } = 8_000f;
    public Vector3 MieScatteringPerMetre { get; init; } = new(3.996e-6f);
    public Vector3 MieAbsorptionPerMetre { get; init; } = new(.444e-6f);
    public float MieScaleHeightMetres { get; init; } = 1_200f;
    /// <summary>Henyey-Greenstein asymmetry. Positive values concentrate scattering toward the solar direction.</summary>
    public float MieAnisotropy { get; init; } = .8f;
    /// <summary>Set to zero to omit ozone. Density has a triangular vertical profile with peak one.</summary>
    public Vector3 OzoneAbsorptionPerMetre { get; init; } = new(.650e-6f, 1.881e-6f, .085e-6f);
    public float OzoneCentreAltitudeMetres { get; init; } = 25_000f;
    public float OzoneHalfWidthMetres { get; init; } = 15_000f;
    /// <summary>Lambertian opaque ground reflectance per RGB channel, in [0,1). Zero retains the legacy black ground.</summary>
    public Vector3 GroundAlbedo { get; init; } = Vector3.Zero;
    /// <summary>Opt-in local isotropic higher-order approximation, in [0,1]. Zero retains single scattering; one uses the full approximation.</summary>
    public float MultipleScatteringScale { get; init; }

    internal void Validate()
    {
        if (!float.IsFinite(MetresPerWorldUnit) || MetresPerWorldUnit is < .000001f or > 1_000_000f)
            throw new RenderContractException("ATMOSPHERE_WORLD_SCALE");
        float height = AtmosphereRadiusMetres - PlanetRadiusMetres;
        if (!float.IsFinite(PlanetRadiusMetres) || PlanetRadiusMetres is < 1_000f or > 1_000_000_000f
            || !float.IsFinite(AtmosphereRadiusMetres) || !float.IsFinite(height) || height is < 100f or > 10_000_000f)
            throw new RenderContractException("ATMOSPHERE_RADII");
        ValidateAltitude(ObserverAltitudeMetres);
        if (!RenderMath.Finite(SunDirection) || !float.IsFinite(SunDirection.LengthSquared())
            || MathF.Abs(SunDirection.LengthSquared() - 1f) > .00001f)
            throw new RenderContractException("ATMOSPHERE_SUN_DIRECTION");
        if (!Nonnegative(SolarIrradiance, 1_000_000f)) throw new RenderContractException("ATMOSPHERE_SOLAR_IRRADIANCE");
        if (!float.IsFinite(SolarAngularRadiusRadians) || SolarAngularRadiusRadians is < .00001f or > .1f)
            throw new RenderContractException("ATMOSPHERE_SOLAR_DISC");
        if (!Nonnegative(RayleighScatteringPerMetre, .01f) || !Nonnegative(MieScatteringPerMetre, .01f)
            || !Nonnegative(MieAbsorptionPerMetre, .01f) || !Nonnegative(OzoneAbsorptionPerMetre, .01f))
            throw new RenderContractException("ATMOSPHERE_COEFFICIENT");
        if (!float.IsFinite(RayleighScaleHeightMetres) || RayleighScaleHeightMetres < 1f || RayleighScaleHeightMetres > height
            || !float.IsFinite(MieScaleHeightMetres) || MieScaleHeightMetres < 1f || MieScaleHeightMetres > height)
            throw new RenderContractException("ATMOSPHERE_SCALE_HEIGHT");
        if (!float.IsFinite(MieAnisotropy) || MieAnisotropy is < -.95f or > .95f)
            throw new RenderContractException("ATMOSPHERE_MIE_PHASE");
        if (!float.IsFinite(OzoneCentreAltitudeMetres) || OzoneCentreAltitudeMetres < 0f || OzoneCentreAltitudeMetres > height
            || !float.IsFinite(OzoneHalfWidthMetres) || OzoneHalfWidthMetres < 1f || OzoneHalfWidthMetres > height)
            throw new RenderContractException("ATMOSPHERE_OZONE_PROFILE");
        if (!RenderMath.Finite(GroundAlbedo) || GroundAlbedo.X is < 0f or >= 1f || GroundAlbedo.Y is < 0f or >= 1f
            || GroundAlbedo.Z is < 0f or >= 1f) throw new RenderContractException("ATMOSPHERE_GROUND_ALBEDO");
        if (!float.IsFinite(MultipleScatteringScale) || MultipleScatteringScale is < 0f or > 1f)
            throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_SCALE");
    }

    internal void ValidateAltitude(float altitude)
    {
        if (!float.IsFinite(altitude) || altitude < 0f || altitude >= AtmosphereRadiusMetres - PlanetRadiusMetres)
            throw new RenderContractException("ATMOSPHERE_ALTITUDE");
    }

    private static bool Nonnegative(Vector3 value, float maximum) => RenderMath.Finite(value)
        && value.X >= 0f && value.Y >= 0f && value.Z >= 0f && value.X <= maximum && value.Y <= maximum && value.Z <= maximum;
}

/// <summary>Deterministic midpoint quadrature with quadratic spacing toward minimum altitude. Bounded creation/reference jobs, never implicit per-Tick work.</summary>
public sealed record AtmosphereIntegrationSettings
{
    public int ViewSamples { get; init; } = 32;
    public int SunSamples { get; init; } = 16;
    /// <summary>Bounded creation-time angular/LUT quadrature. Ignored by transport and the legacy source hash while both opt-ins are zero.</summary>
    public AtmosphereMultipleScatteringSettings MultipleScattering { get; init; } = new();
    internal void Validate()
    {
        if (ViewSamples is not (16 or 32) || SunSamples is not (8 or 16))
            throw new RenderContractException("ATMOSPHERE_INTEGRATION_SAMPLES");
        if (MultipleScattering is null) throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_SETTINGS");
        MultipleScattering.Validate();
    }
}

/// <summary>
/// Atmospheric in-scattering and optional explicitly authored Lambert ground reflection, without a solar disc; RGB Beer-Lambert transmission to the terminal point,
/// and the integrated distance. GroundOccluded reports an opaque-ground terminal; transmission does not include that opacity.
/// </summary>
public readonly record struct AtmosphereRaySample(Vector3 Radiance, Vector3 Transmittance, float DistanceWorldUnits, bool GroundOccluded);
