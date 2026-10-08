using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>
/// Statistics of the owned quantized spectrum before bathymetry, events, band composition or mesh interpolation.
/// Ensemble means independent uniformly distributed modal phases, not one frame or a finite animation average.
/// Slope values are height derivatives on the undeformed parameter plane, not the nonlinear choppy surface Normal.
/// Bounds retain the recipe's all-time safety contract and are distinct from RMS and a wave's crest-to-trough height.
/// </summary>
public sealed record OceanFftSpectrumStatistics(
    double EnsembleHeightRms,
    double EnsembleSlopeRms,
    double EnsembleCentralDifferenceSlopeRms,
    float HeightBound,
    float HorizontalDisplacementBound,
    float HorizontalDisplacementLipschitzBound)
{
    /// <summary>Spectral four-sigma height estimate in world metres; not measured highest-one-third wave height.</summary>
    public double FourSigmaHeightEstimate => 4 * EnsembleHeightRms;
}

public sealed partial class OceanFftDefinition
{
    /// <summary>
    /// CPU diagnostics from the exact owned f32-decoded coefficients; no GPU work, Cook or image readback.
    /// Height RMS is sqrt(2*sum(|h0|^2)/N^4) in world metres. Slope RMS combines X/Z height derivatives;
    /// the central-difference variant uses the periodic FFT-lattice spacing, matching choppy tangent sampling.
    /// Time, TimeScale, Origin, drawing-grid density and Choppiness do not change these unattenuated height moments.
    /// An empty spectrum reports zero moments. This is not a normal-frame animation operation.
    /// </summary>
    public OceanFftSpectrumStatistics MeasureSpectrum()
    {
        int n = Settings.Resolution;
        if (coefficients.Length != n * n) throw new RenderContractException("OCEAN_FFT_SPECTRUM");
        double heightEnergy = 0, slopeEnergy = 0, centralEnergy = 0;
        double spacingX = Settings.Size.X / (double)n, spacingZ = Settings.Size.Y / (double)n;
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
        {
            var coefficient = coefficients[z * n + x];
            double energy = coefficient.Real * coefficient.Real + coefficient.Imaginary * coefficient.Imaginary;
            double kx = 2 * Math.PI * Signed(x, n) / Settings.Size.X;
            double kz = 2 * Math.PI * Signed(z, n) / Settings.Size.Y;
            if (!double.IsFinite(energy)) throw new RenderContractException("OCEAN_FFT_SPECTRUM");
            heightEnergy += energy;
            slopeEnergy += energy * (kx * kx + kz * kz);
            double centralX = Math.Sin(kx * spacingX) / spacingX;
            double centralZ = Math.Sin(kz * spacingZ) / spacingZ;
            centralEnergy += energy * (centralX * centralX + centralZ * centralZ);
        }
        double inverseCount = 1d / ((double)n * n), normalization = 2 * inverseCount * inverseCount;
        double height = Math.Sqrt(heightEnergy * normalization), slope = Math.Sqrt(slopeEnergy * normalization);
        double central = Math.Sqrt(centralEnergy * normalization);
        if (!double.IsFinite(height) || !double.IsFinite(slope) || !double.IsFinite(central))
            throw new RenderContractException("OCEAN_FFT_SPECTRUM");
        return new(height, slope, central, HeightBound, Settings.Choppiness * HeightBound, HorizontalDisplacementLipschitzBound);
    }
}

public static partial class OceanFftAuthoring
{
    /// <summary>
    /// Opt-in RMS authoring. Replaces settings.MaximumAmplitude with a resolved all-time safety envelope and
    /// preserves every other setting. The returned Settings reproduce exact texture, Shader, Uniforms and bounds
    /// through the existing Build entry point and existing serialization; no schema or legacy Build behavior changes.
    /// A target of zero explicitly makes a flat recipe. Positive targets require a nonzero spectrum and an envelope
    /// within the existing 100-world-unit amplitude limit. This specifies an unattenuated phase-ensemble RMS,
    /// not a frame maximum, measured significant wave height or the final depth-attenuated coastal wave height.
    /// </summary>
    public static OceanFftDefinition BuildForHeightRms(OceanFftSettings settings, float targetHeightRms, float initialTime = 0f)
    {
        ArgumentNullException.ThrowIfNull(settings); settings.Validate(); OceanWaveAuthoring.ValidateTime(initialTime);
        if (!float.IsFinite(targetHeightRms) || targetHeightRms < 0)
            throw new RenderContractException("OCEAN_FFT_TARGET_RMS");
        if (targetHeightRms == 0) return Build(settings with { MaximumAmplitude = 0 }, initialTime);
        var unit = Build(settings with { MaximumAmplitude = 1 }, initialTime);
        double unitRms = unit.MeasureSpectrum().EnsembleHeightRms;
        if (unitRms <= 0) throw new RenderContractException("OCEAN_FFT_RMS_ZERO_SPECTRUM");
        const double relativeTolerance = 0.00002, maximumAmplitude = 100;
        double amplitude = targetHeightRms / unitRms;
        // A second bounded correction is only needed near f32/subnormal precision boundaries.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!double.IsFinite(amplitude) || amplitude > maximumAmplitude * (1 + relativeTolerance))
                throw new RenderContractException("OCEAN_FFT_RMS_CAPACITY");
            float resolvedAmplitude = (float)Math.Min(amplitude, maximumAmplitude);
            if (resolvedAmplitude <= 0) throw new RenderContractException("OCEAN_FFT_RMS_PRECISION");
            var result = Build(settings with { MaximumAmplitude = resolvedAmplitude }, initialTime);
            double actualRms = result.MeasureSpectrum().EnsembleHeightRms;
            if (actualRms > 0 && Math.Abs(actualRms - targetHeightRms) <= targetHeightRms * relativeTolerance) return result;
            if (actualRms <= 0) throw new RenderContractException("OCEAN_FFT_RMS_PRECISION");
            amplitude *= targetHeightRms / actualRms;
        }
        throw new RenderContractException("OCEAN_FFT_RMS_PRECISION");
    }
}
