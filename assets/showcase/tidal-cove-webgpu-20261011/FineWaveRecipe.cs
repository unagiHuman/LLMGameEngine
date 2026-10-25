using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal enum TidalCoveFineWaveQuality { Legacy, Coherent, Bands }

// Phase-ensemble moments of explicitly selected analytic modes, not a measured frame or ocean velocity.
internal readonly record struct RippleBandStatistics(int Count, double HeightRms, double HeightRateRms,
    double FullSlopeVariance, double ResolvedSlopeVariance, double SlopeXX, double SlopeXZ, double SlopeZZ)
{
    internal double LostSlopeVariance => FullSlopeVariance - ResolvedSlopeVariance;
}

internal sealed partial class TidalCovePipeline
{
    internal const string FineWaveQualityEnvironment = "TIDAL_FINE_WAVE_QUALITY";
    internal static TidalCoveFineWaveQuality ReadFineWaveQuality() =>
        Environment.GetEnvironmentVariable(FineWaveQualityEnvironment) switch
        {
            null or "" or "Bands" => TidalCoveFineWaveQuality.Bands,
            "Coherent" => TidalCoveFineWaveQuality.Coherent,
            "Legacy" => TidalCoveFineWaveQuality.Legacy,
            _ => throw new InvalidOperationException("TIDAL_FINE_WAVE_QUALITY: Expected Legacy, Coherent or Bands.")
        };

    // A declared appearance exposure, not a measurement of the display's current frame interval.
    // Its symmetric box integral is folded into immutable coefficients, so evaluation adds no clock,
    // random seed, GPU sampling or history. The same coefficients drive height and every derivative.
    internal const float RippleExposureSeconds = 1f / 60;
    internal const float RippleFootprintScale = 1.35f, RippleMinimumFootprint = .006f;
    internal const float RippleMinimumViewCosine = .08f, RippleVarianceRoughnessScale = .55f;
    internal const float RippleNearRoughness = .10f, RippleFarRoughness = .165f;
    // The caustic source lattice is parameter-space while these virtual phases are world-XZ.
    // Reserve headroom for its coastal horizontal deformation; this is not a general J proof.
    internal static float RippleCausticNyquistMargin => ReadFineWaveQuality() == TidalCoveFineWaveQuality.Bands ? 1.25f : 1f;
    private static readonly Vector4[] LegacyRippleSpectrum =
        [new(5.7f, 7.1f, 6.2f, .034f), new(-7.9f, 3.8f, 6.8f, .032f),
         new(2.1f, -10.3f, 7.9f, .031f), new(12.7f, 2.6f, 8.6f, .029f),
         new(-11.3f, -8.1f, 9.2f, .028f), new(16.9f, -10.1f, 10.7f, .026f),
         new(-18.7f, 53.3f, 23.6f, .015f), new(82.1f, 57.3f, 31.4f, .012f)];
    private static readonly Vector2[] CoherentRippleWaveVectors =
        [new(4.83f, 5.61f), new(-9.27f, 3.14f), new(2.76f, -12.83f), new(17.39f, 7.46f),
         new(-22.11f, -17.07f), new(38.29f, -19.63f), new(-27.53f, 60.47f), new(87.71f, 55.43f)];
    private static readonly float[] CoherentRippleSlopeAmplitudes = [.030f, .034f, .034f, .032f, .030f, .024f, .017f, .011f];
    private static readonly float[] RipplePhases = [.41f, 2.18f, 5.33f, 1.06f, 4.47f, 3.11f, 5.87f, .93f];
    // Keep initialization next to its input arrays rather than depending on partial-file ordering.
    private static readonly Vector4[] RippleSpectrum = CreateCoherentRippleSpectrum();
    // Keep eight slots and the original total slope power. Two modes bridge the FFT's 2m
    // cutoff, six continue through the fine band. All are virtual detail, not new mesh height.
    private static readonly float[] BandWavelengths = [1.85f, 1.17f, .74f, .47f, .30f, .19f, .12f, .065f];
    private static readonly float[] BandDirectionOffsets = [.42f, -.65f, 1.37f, -1.12f, 2.31f, -2.46f, .89f, -.37f];
    private static readonly float[] BandSlopePowerFractions = [.04f, .06f, .20f, .24f, .20f, .14f, .08f, .04f];
    private static readonly float[] BandRippleFullSlopes = CreateBandFullSlopes();
    private static readonly Vector4[] BandRippleSpectrum = CreateBandSpectrum(BandWavelengths);
    // A single analytic bridge for CameraLod's global 4m FFT cutoff. All readers select
    // the same eight immutable modes; Fixed/CameraHeightfield retain their 2m cutoff recipe.
    private static readonly float[] GlintBandWavelengths = [3.2f, 1.17f, .74f, .47f, .30f, .19f, .12f, .065f];
    private static readonly Vector4[] GlintBandRippleSpectrum = CreateBandSpectrum(GlintBandWavelengths);
    internal static bool GlintBridgeEnabled => ReadFineWaveQuality() == TidalCoveFineWaveQuality.Bands
        && Environment.GetEnvironmentVariable("TIDAL_GEOMETRY_GRID") is "CameraLod" or "CoastalParametric"
        && TidalCoveScene.ReadReferenceCoastQuality()
        && TidalCoveScene.ReadMicrofacetSolarReflection(reference: true);
    private static readonly (string HeightGradient, string Derivatives) LegacyRippleCode = BuildRippleCode(legacy: true);
    internal static Vector4[] ActiveRippleSpectrum => ReadFineWaveQuality() switch
    {
        TidalCoveFineWaveQuality.Legacy => LegacyRippleSpectrum,
        TidalCoveFineWaveQuality.Coherent => RippleSpectrum,
        _ => GlintBridgeEnabled ? GlintBandRippleSpectrum : BandRippleSpectrum
    };
    internal static float[] ActiveRippleFullSlopeAmplitudes => ReadFineWaveQuality() switch
    {
        TidalCoveFineWaveQuality.Legacy => LegacyRippleSpectrum.Select(w => w.W).ToArray(),
        TidalCoveFineWaveQuality.Coherent => CoherentRippleSlopeAmplitudes,
        _ => BandRippleFullSlopes
    };

    private static float[] CreateBandFullSlopes()
    {
        double fullPower = CoherentRippleSlopeAmplitudes.Sum(s => (double)s * s);
        double weights = BandSlopePowerFractions.Sum(p => (double)p);
        return BandSlopePowerFractions.Select(p => (float)Math.Sqrt(fullPower * p / weights)).ToArray();
    }

    private static Vector4[] CreateBandSpectrum(float[] wavelengths)
    {
        var result = new Vector4[wavelengths.Length];
        double wind = Math.Atan2(.3, .8);
        for (int i = 0; i < result.Length; i++)
        {
            double k = 2 * Math.PI / wavelengths[i], angle = wind + BandDirectionOffsets[i];
            var vector = new Vector2((float)(k * Math.Cos(angle)), (float)(k * Math.Sin(angle)));
            double length = Math.Sqrt((double)vector.X * vector.X + (double)vector.Y * vector.Y);
            float omega = (float)Math.Sqrt(9.81 * length + .000074 * length * length * length);
            double shutterPhase = omega * (double)RippleExposureSeconds * .5;
            result[i] = new(vector, omega, (float)(BandRippleFullSlopes[i] * Math.Sin(shutterPhase) / shutterPhase));
        }
        return result;
    }

    private static Vector4[] CreateCoherentRippleSpectrum()
    {
        var result = new Vector4[CoherentRippleWaveVectors.Length];
        for (int i = 0; i < result.Length; i++)
        {
            var k = CoherentRippleWaveVectors[i];
            double waveNumber = Math.Sqrt((double)k.X * k.X + (double)k.Y * k.Y);
            // Deep-water gravity/capillary dispersion for this finite appearance spectrum.
            float omega = (float)Math.Sqrt(9.81 * waveNumber + .000074 * waveNumber * waveNumber * waveNumber);
            double shutterPhase = omega * (double)RippleExposureSeconds * .5;
            float slope = (float)(CoherentRippleSlopeAmplitudes[i] * Math.Sin(shutterPhase) / shutterPhase);
            result[i] = new(k, omega, slope);
        }
        return result;
    }

    internal static int RippleWaveCount => ActiveRippleSpectrum.Length;
    internal static float RippleMaximumSlope => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w => Math.Abs((double)w.W)));
    internal static float RippleMaximumHeightRate => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
        w.W * w.Z / Math.Sqrt((double)w.X * w.X + (double)w.Y * w.Y)));
    internal static float RippleEnsembleSlopeVariance => (float)ActiveRippleFullSlopeAmplitudes.Sum(w => .5 * (double)w * w);
    internal static float RippleLongestWavelength => (float)(2 * Math.PI / ActiveRippleSpectrum.Min(w =>
        Math.Sqrt((double)w.X * w.X + (double)w.Y * w.Y)));
    internal static float RippleShortestWavelength => (float)(2 * Math.PI / ActiveRippleSpectrum.Max(w =>
        Math.Sqrt((double)w.X * w.X + (double)w.Y * w.Y)));

    // This is the finite declared slope spectrum, not the second moment of an unbounded GGX NDF.
    internal static float EvaluateRippleLostSlopeVariance(float footprint)
    {
        if (!float.IsFinite(footprint) || footprint is < 0 || footprint > WaterCausticsAuthoring.MaximumWorldFootprint)
            throw new ArgumentOutOfRangeException(nameof(footprint));
        var spectrum = ActiveRippleSpectrum;
        var fullSlopes = ActiveRippleFullSlopeAmplitudes;
        double lost = 0;
        for (int i = 0; i < spectrum.Length; i++)
        {
            var w = spectrum[i];
            double fullSlope = fullSlopes[i];
            double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
            lost += .5 * (fullSlope * fullSlope - (double)w.W * w.W * Math.Exp(-k2 * footprint * footprint));
        }
        return (float)lost;
    }

    // Cell is an optional explicit axis-aligned source cell, never a screen derivative.
    // Gaussian filtering and the per-axis Nyquist mask use the same coefficients as the Shader.
    internal static RippleBandStatistics MeasureRippleBand(float minimumWavelength, float maximumWavelength,
        float footprint = 0, Vector2? cell = null)
    {
        if (!float.IsFinite(minimumWavelength) || minimumWavelength < 0
            || !float.IsFinite(maximumWavelength) || maximumWavelength <= minimumWavelength
            || !float.IsFinite(footprint) || footprint is < 0 || footprint > WaterCausticsAuthoring.MaximumWorldFootprint
            || (cell is { } c && (!float.IsFinite(c.X) || !float.IsFinite(c.Y) || c.X <= 0 || c.Y <= 0)))
            throw new ArgumentOutOfRangeException(nameof(minimumWavelength));
        var spectrum = ActiveRippleSpectrum; var full = ActiveRippleFullSlopeAmplitudes;
        int count = 0; double height = 0, rate = 0, fullVariance = 0, resolved = 0, xx = 0, xz = 0, zz = 0;
        for (int i = 0; i < spectrum.Length; i++)
        {
            var w = spectrum[i]; double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
            double wavelength = 2 * Math.PI / Math.Sqrt(k2);
            if (wavelength < minimumWavelength || wavelength >= maximumWavelength) continue;
            count++; fullVariance += .5 * (double)full[i] * full[i];
            bool supported = cell is not { } size || (Math.Abs(w.X) <= Math.PI / size.X && Math.Abs(w.Y) <= Math.PI / size.Y);
            double power = supported ? .5 * (double)w.W * w.W * Math.Exp(-k2 * footprint * footprint) : 0;
            resolved += power; height += power / k2; rate += power * w.Z * w.Z / k2;
            xx += power * w.X * w.X / k2; xz += power * w.X * w.Y / k2; zz += power * w.Y * w.Y / k2;
        }
        return new(count, Math.Sqrt(height), Math.Sqrt(rate), fullVariance, resolved, xx, xz, zz);
    }

    // Exact derivative of the virtual detail at fixed world XZ and fixed local filter.
    // It is a surface-height rate, not the water particle velocity or CoastalRunup's FFT proxy.
    internal static float EvaluateRippleHeightRate(Vector2 worldXZ, float time, float footprint = 0)
    {
        _ = EvaluateRippleSurface(worldXZ, time, footprint); // same bounded query contract
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        var spectrum = ActiveRippleSpectrum; double rate = 0;
        for (int i = 0; i < spectrum.Length; i++)
        {
            var w = spectrum[i]; double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
            double phase = (double)worldXZ.X * w.X + (double)worldXZ.Y * w.Y - (double)w.Z * time
                + (legacy ? w.X * .71 + w.Y * .29 : RipplePhases[i]);
            rate -= w.W / Math.Sqrt(k2) * Math.Exp(-.5 * k2 * footprint * footprint) * w.Z * Math.Cos(phase);
        }
        return (float)rate;
    }

    internal static float EvaluateRippleReflectionRoughness(float distance, float footprint, float solarAngularRadius)
    {
        if (!float.IsFinite(distance) || distance is < 0 or > WaterCausticsAuthoring.MaximumWorldCoordinate
            || !float.IsFinite(solarAngularRadius) || solarAngularRadius is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(distance));
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        double near = legacy ? .105f : RippleNearRoughness, far = legacy ? .19f : RippleFarRoughness;
        double roughness = near + (far - near) * Math.Min(distance / 60d, 1);
        double variance = Math.Pow(roughness, 4) + .25 * solarAngularRadius * solarAngularRadius
            + EvaluateRippleLostSlopeVariance(footprint) * (legacy ? .35f : RippleVarianceRoughnessScale);
        return (float)Math.Pow(Math.Clamp(variance, 0, 1), .25);
    }
}
