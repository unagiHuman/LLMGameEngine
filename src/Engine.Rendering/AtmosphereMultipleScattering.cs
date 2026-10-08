using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Finite deterministic creation/reference work. The grid includes endpoints: sun cosine is linear, altitude is quadratic.</summary>
public sealed record AtmosphereMultipleScatteringSettings
{
    public int AltitudeSamples { get; init; } = 16;
    public int SunZenithSamples { get; init; } = 32;
    public int DirectionSamples { get; init; } = 32;
    public int GroundHemisphereSamples { get; init; } = 16;

    internal void Validate()
    {
        if (AltitudeSamples is not (4 or 8 or 16 or 32) || SunZenithSamples is not (8 or 16 or 32 or 64)
            || DirectionSamples is not (16 or 32 or 64) || GroundHemisphereSamples is not (8 or 16 or 32))
            throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_SETTINGS");
    }
}

/// <summary>Hillaire-style local isotropic seed and feedback. MeanSingleScattering and IsotropicRadiance are per unit RGB solar irradiance;
/// Feedback is dimensionless. These are approximation terms, not individually resolved physical scattering orders.</summary>
public readonly record struct AtmosphereMultipleScatteringTexel(Vector3 MeanSingleScattering, Vector3 Feedback, Vector3 IsotropicRadiance);

/// <summary>
/// Owned creation-time local isotropic higher-order approximation: Psi = mean_direction(L_seed)/(1-mean_direction(F)).
/// L_seed uses isotropic first-order scattering and an explicit Lambert ground boundary illuminated by direct sun and single-scattered sky.
/// F integrates the medium response to unit isotropic incident radiance. This sums a local geometric-series approximation,
/// not full angular/global multiple transport. Rayleigh/Mie phase is retained on the separately integrated direct single-scattering term.
/// Ground illumination from higher-order sky is evaluated separately over the outward hemisphere; it is not fed back into this seed LUT.
/// Each RGB feedback must be less than 1-1e-6; unsupported nonconvergent media are rejected without clamping.
/// Reference: Hillaire 2020 equations 5,7,10 and the author's NewMultiScattCS (RenderSkyRayMarching.hlsl).
/// </summary>
public sealed class AtmosphereMultipleScatteringLut
{
    private readonly AtmosphereModel model;
    private readonly AtmosphereMultipleScatteringTexel[] texels;
    public AtmosphereMultipleScatteringSettings Settings { get; }
    /// <summary>Medium/ground/quadrature identity; excludes solar direction/irradiance, observer, world scale, disk radius and runtime multiple scale.</summary>
    public string SourceHash { get; }
    public int Width => Settings.SunZenithSamples;
    public int Height => Settings.AltitudeSamples;
    public float AtmosphereHeightMetres { get; }

    internal AtmosphereMultipleScatteringLut(AtmosphereModel model)
    {
        this.model = model; Settings = model.Settings.MultipleScattering;
        AtmosphereHeightMetres = model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres;
        SourceHash = HashSource(model);
        texels = new AtmosphereMultipleScatteringTexel[Width * Height];
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++)
            texels[y * Width + x] = EvaluateTexel(AltitudeAtRow(y), SunZenithCosineAtColumn(x));
    }

    public float AltitudeAtRow(int row)
    {
        if ((uint)row >= (uint)Height) throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_TEXEL");
        float v = row / (float)(Height - 1); return AtmosphereHeightMetres * v * v;
    }

    public float SunZenithCosineAtColumn(int column)
    {
        if ((uint)column >= (uint)Width) throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_TEXEL");
        return -1f + 2f * column / (Width - 1);
    }

    public AtmosphereMultipleScatteringTexel GetTexel(int column, int row)
    {
        if ((uint)column >= (uint)Width || (uint)row >= (uint)Height)
            throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_TEXEL");
        return texels[row * Width + column];
    }

    /// <summary>Explicit finite angular/ray integration at one point, independent of the stored bilinear lookup. Never implicit per-Draw work.</summary>
    public AtmosphereMultipleScatteringTexel EvaluateTexel(float altitudeMetres, float sunZenithCosine)
    {
        ValidatePoint(altitudeMetres, sunZenithCosine);
        Vector3 mean = Vector3.Zero, feedback = Vector3.Zero;
        int azimuthSamples = Settings.DirectionSamples == 64 ? 8 : 4;
        int elevationSamples = Settings.DirectionSamples / azimuthSamples;
        // Equal-solid-angle midpoint quadrature: dOmega = dPhi*dCosTheta. Both hemispheres receive their full weight.
        for (int y = 0; y < elevationSamples; y++) for (int x = 0; x < azimuthSamples; x++)
        {
            float cosine = -1f + 2f * (y + .5f) / elevationSamples;
            Vector3 direction = Direction(cosine, (x + .5f) * 2f * MathF.PI / azimuthSamples);
            var ray = model.IntegrateMultipleScatteringSeed(altitudeMetres, sunZenithCosine, direction, isotropicPhase: true);
            Vector3 seed = ray.Radiance, response = ray.Feedback;
            if (ray.GroundOccluded)
            {
                seed += ray.Transmittance * model.GroundBaseRadiancePerUnit(ray.GroundSunZenithCosine);
            }
            mean += seed / Settings.DirectionSamples; feedback += response / Settings.DirectionSamples;
        }
        if (!NonnegativeFinite(mean) || !NonnegativeFinite(feedback)
            || feedback.X >= 1f - .000001f || feedback.Y >= 1f - .000001f || feedback.Z >= 1f - .000001f)
            throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_NONCONVERGENT");
        Vector3 radiance = mean / (Vector3.One - feedback);
        if (!NonnegativeFinite(radiance)) throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_NONFINITE");
        return new(mean, feedback, radiance);
    }

    /// <summary>Bilinear local isotropic radiance per unit RGB solar irradiance. Bounds include the top atmosphere limiting row.</summary>
    public Vector3 SampleIsotropicRadiance(float altitudeMetres, float sunZenithCosine)
    {
        ValidatePoint(altitudeMetres, sunZenithCosine);
        float px = (sunZenithCosine + 1f) * .5f * (Width - 1);
        float py = MathF.Sqrt(altitudeMetres / AtmosphereHeightMetres) * (Height - 1);
        int x0 = Math.Min((int)px, Width - 1), y0 = Math.Min((int)py, Height - 1);
        int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        return Vector3.Lerp(Vector3.Lerp(texels[y0 * Width + x0].IsotropicRadiance, texels[y0 * Width + x1].IsotropicRadiance, px - x0),
            Vector3.Lerp(texels[y1 * Width + x0].IsotropicRadiance, texels[y1 * Width + x1].IsotropicRadiance, px - x0), py - y0);
    }

    /// <summary>Isotropic added radiance source per metre, with this model's RGB solar irradiance and multiple scale applied once.</summary>
    public Vector3 SamplePointSource(float altitudeMetres, float sunZenithCosine)
    {
        Vector3 radiance = SampleIsotropicRadiance(altitudeMetres, sunZenithCosine), density = model.DensityAtAltitude(altitudeMetres);
        Vector3 scattering = model.Parameters.RayleighScatteringPerMetre * density.X + model.Parameters.MieScatteringPerMetre * density.Y;
        return radiance * scattering * model.Parameters.SolarIrradiance * model.Parameters.MultipleScatteringScale;
    }

    /// <summary>Owned row-major linear RGBA32F per-unit radiance, alpha one. Texture sample coordinates are
    /// ((mu*.5+.5)*(Width-1)+.5)/Width and (sqrt(h/H)*(Height-1)+.5)/Height; apply E*scale*sigmaScattering at the ray point.</summary>
    public float[] CopyRadianceRgba()
    {
        var result = new float[Width * Height * 4];
        for (int i = 0; i < texels.Length; i++)
        {
            Vector3 value = texels[i].IsotropicRadiance;
            result[i * 4] = value.X; result[i * 4 + 1] = value.Y; result[i * 4 + 2] = value.Z; result[i * 4 + 3] = 1f;
        }
        return result;
    }

    private void ValidatePoint(float altitudeMetres, float cosine)
    {
        if (!float.IsFinite(altitudeMetres) || altitudeMetres < 0f || altitudeMetres > AtmosphereHeightMetres)
            throw new RenderContractException("ATMOSPHERE_MULTIPLE_SCATTERING_ALTITUDE");
        if (!float.IsFinite(cosine) || cosine is < -1f or > 1f)
            throw new RenderContractException("ATMOSPHERE_PHASE_COSINE");
    }

    internal static Vector3 Direction(float cosine, float azimuth)
    {
        float sine = MathF.Sqrt(MathF.Max(0f, 1f - cosine * cosine));
        return new(sine * MathF.Cos(azimuth), cosine, sine * MathF.Sin(azimuth));
    }

    private static bool NonnegativeFinite(Vector3 value) => RenderMath.Finite(value) && value.X >= 0f && value.Y >= 0f && value.Z >= 0f;

    private static string HashSource(AtmosphereModel model)
    {
        var values = new List<float>();
        void Scalar(float value) => values.Add(value);
        void Vector(Vector3 value) { Scalar(value.X); Scalar(value.Y); Scalar(value.Z); }
        var p = model.Parameters; var s = model.Settings;
        Scalar(p.PlanetRadiusMetres); Scalar(p.AtmosphereRadiusMetres);
        Vector(p.RayleighScatteringPerMetre); Scalar(p.RayleighScaleHeightMetres);
        Vector(p.MieScatteringPerMetre); Vector(p.MieAbsorptionPerMetre); Scalar(p.MieScaleHeightMetres); Scalar(p.MieAnisotropy);
        Vector(p.OzoneAbsorptionPerMetre); Scalar(p.OzoneCentreAltitudeMetres); Scalar(p.OzoneHalfWidthMetres); Vector(p.GroundAlbedo);
        Scalar(s.ViewSamples); Scalar(s.SunSamples); Scalar(s.MultipleScattering.AltitudeSamples); Scalar(s.MultipleScattering.SunZenithSamples);
        Scalar(s.MultipleScattering.DirectionSamples); Scalar(s.MultipleScattering.GroundHemisphereSamples);
        byte[] payload = new byte[8 + values.Count * sizeof(float)]; "ATMOM1\0\0"u8.CopyTo(payload);
        for (int i = 0; i < values.Count; i++) BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8 + i * 4, 4), BitConverter.SingleToInt32Bits(values[i]));
        return Convert.ToHexStringLower(SHA256.HashData(payload));
    }
}

internal readonly record struct AtmosphereMultipleScatteringRay(Vector3 Radiance, Vector3 Feedback, Vector3 Transmittance,
    bool GroundOccluded, float GroundSunZenithCosine);

/// <summary>Creation-only outward-hemisphere sky irradiance at a Lambert boundary per unit solar irradiance.
/// The single or higher-only integrand is explicit; no reflected terminal is recursed.</summary>
internal sealed class AtmosphereGroundIrradianceTable
{
    private readonly Vector3[] values;
    public AtmosphereGroundIrradianceTable(AtmosphereModel model, bool multipleOnly = false)
    {
        int samples = model.Settings.MultipleScattering.GroundHemisphereSamples;
        int azimuthSamples = samples == 32 ? 8 : 4, elevationSamples = samples / azimuthSamples;
        values = new Vector3[model.Settings.MultipleScattering.SunZenithSamples];
        for (int i = 0; i < values.Length; i++)
        {
            float sunCosine = -1f + 2f * i / (values.Length - 1);
            Vector3 irradiance = Vector3.Zero;
            for (int y = 0; y < elevationSamples; y++) for (int x = 0; x < azimuthSamples; x++)
            {
                float cosine = (y + .5f) / elevationSamples;
                Vector3 direction = AtmosphereMultipleScatteringLut.Direction(cosine, (x + .5f) * 2f * MathF.PI / azimuthSamples);
                var ray = model.IntegrateMultipleScatteringSeed(0f, sunCosine, direction, isotropicPhase: false, multipleOnly: multipleOnly);
                irradiance += ray.Radiance * (cosine * 2f * MathF.PI / samples);
            }
            values[i] = irradiance;
        }
    }

    public Vector3 Sample(float sunZenithCosine)
    {
        float px = (sunZenithCosine + 1f) * .5f * (values.Length - 1);
        int lo = Math.Min((int)px, values.Length - 1), hi = Math.Min(lo + 1, values.Length - 1);
        return Vector3.Lerp(values[lo], values[hi], px - lo);
    }
}
