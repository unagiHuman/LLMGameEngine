using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Focused CPU checks for the selected game-side analytic spectrum. No GPU declaration is made.</summary>
public sealed class TidalCoveWaveBandChecksModule : IRenderLiveModule, IRenderLiveSourceInspection
{
    public TidalCoveWaveBandChecksModule(string identity) => ArgumentNullException.ThrowIfNull(identity);
    public string SceneId => "world";
    public RenderSceneFrame Frame(float elapsed) => throw new NotSupportedException("Use this module with --inspect-source.");
    public RenderColor Compose(RenderAuthoringComposer composer) => throw new NotSupportedException("This is a CPU inspection module.");
    public RenderLiveSourceInspection InspectSource() => new("WaveBandChecks", TidalCovePipeline.Verify(),
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["quality"] = TidalCovePipeline.ReadFineWaveQuality().ToString(),
            ["scope"] = "Focused CPU coefficient, derivative, phase-ensemble power and envelope checks; no Compose, Cook, Device or GPU frame",
            ["derivatives"] = "Fixed world XZ and fixed local footprint; height rate is not water-particle or foam-transport velocity",
            ["power"] = "Resolved plus lost equals the declared finite slope variance; exposure and Gaussian amplitude filters are squared for power; optional source-cell mask is axis-wise Nyquist",
            ["surface"] = "Eight virtual detail modes added once above the generated macro surface; these checks do not prove raster, silhouette, optical flux or temporal image quality"
        });
}

internal sealed partial class TidalCovePipeline
{
    internal static Dictionary<string, double> Verify()
    {
        int checks = 0;
        void Require(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("TIDAL_WAVE_BAND_CHECK: " + message);
        }
        static bool Close(double a, double b, double tolerance = 2e-8)
            => double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a - b) <= tolerance;
        static double Error(double a, double b, double absolute, double relative)
            => double.IsFinite(a) && double.IsFinite(b) ? Math.Abs(a - b) / (absolute + relative * Math.Abs(b)) : double.PositiveInfinity;

        var quality = ReadFineWaveQuality(); var waves = ActiveRippleSpectrum; var full = ActiveRippleFullSlopeAmplitudes;
        Require(waves.Length == 8 && full.Length == 8 && RippleWaveCount == 8, "Exactly eight analytic slots are required.");
        double variance = 0, heightBound = 0, slopeBound = 0, rateBound = 0;
        foreach (var pair in waves.Select((wave, index) => (wave, index)))
        {
            var w = pair.wave; double k = Math.Sqrt((double)w.X * w.X + (double)w.Y * w.Y);
            Require(float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z) && float.IsFinite(w.W)
                && float.IsFinite(full[pair.index]) && k > 0 && w.Z > 0 && w.W >= 0 && full[pair.index] >= w.W,
                "Each slot must have finite nonzero wave number and bounded positive coefficients.");
            variance += .5 * (double)full[pair.index] * full[pair.index];
            heightBound += Math.Abs(w.W) / k; slopeBound += Math.Abs(w.W); rateBound += Math.Abs(w.W) * w.Z / k;
        }
        Require(Close(RippleEnsembleSlopeVariance, variance), "The declared full slope variance must use pre-exposure coefficients.");
        Require(RippleMaximumHeight >= heightBound && RippleMaximumSlope >= slopeBound && RippleMaximumHeightRate >= rateBound,
            "Outward rounded envelopes must include every retained mode.");
        Require(RippleMaximumHeight < Film.DrySeparation, "Virtual detail height must remain below the authored dry-film separation.");

        // This independent recipe oracle uses prescribed data, not the production Bands arrays.
        double coefficientError = 0;
        if (quality == TidalCoveFineWaveQuality.Bands)
        {
            float[] lengths = [1.85f, 1.17f, .74f, .47f, .30f, .19f, .12f, .065f];
            float[] offsets = [.42f, -.65f, 1.37f, -1.12f, 2.31f, -2.46f, .89f, -.37f];
            float[] fractions = [.04f, .06f, .20f, .24f, .20f, .14f, .08f, .04f];
            float[] baseline = [.030f, .034f, .034f, .032f, .030f, .024f, .017f, .011f];
            double baselinePower = baseline.Sum(s => (double)s * s), weight = fractions.Sum(p => (double)p);
            for (int i = 0; i < 8; i++)
            {
                double number = 2 * Math.PI / lengths[i], angle = Math.Atan2(.3, .8) + offsets[i];
                float kx = (float)(number * Math.Cos(angle)), kz = (float)(number * Math.Sin(angle));
                double k = Math.Sqrt((double)kx * kx + (double)kz * kz);
                float omega = (float)Math.Sqrt(9.81 * k + .000074 * k * k * k);
                float raw = (float)Math.Sqrt(baselinePower * fractions[i] / weight);
                double shutter = omega * (double)(1f / 60) * .5;
                float retained = (float)(raw * Math.Sin(shutter) / shutter);
                var expected = new Vector4(kx, kz, omega, retained);
                coefficientError = Math.Max(coefficientError, Vector4.Distance(waves[i], expected));
                coefficientError = Math.Max(coefficientError, Math.Abs(full[i] - raw));
            }
            Require(coefficientError == 0, "Band directions, gravity-capillary dispersion, exposure or slope-power allocation changed.");
            Require(Close(variance, baselinePower * .5), "Bands must preserve the old Coherent full slope variance.");
        }

        float[] phases = [.41f, 2.18f, 5.33f, 1.06f, 4.47f, 3.11f, 5.87f, .93f];
        (double H, double X, double Z, double XX, double XZ, double ZZ, double Rate) Oracle(Vector2 point, float time, float footprint)
        {
            double h = 0, x = 0, z = 0, xx = 0, xz = 0, zz = 0, rate = 0;
            for (int i = 0; i < waves.Length; i++)
            {
                var w = waves[i]; double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
                double a = w.W / Math.Sqrt(k2) * Math.Exp(-.5 * k2 * footprint * footprint);
                double phase = (double)point.X * w.X + (double)point.Y * w.Y - (double)w.Z * time
                    + (quality == TidalCoveFineWaveQuality.Legacy ? w.X * .71 + w.Y * .29 : phases[i]);
                double sine = a * Math.Sin(phase), cosine = a * Math.Cos(phase);
                h += sine; x += cosine * w.X; z += cosine * w.Y; rate -= cosine * w.Z;
                xx -= sine * w.X * w.X; xz -= sine * w.X * w.Y; zz -= sine * w.Y * w.Y;
            }
            return (h, x, z, xx, xz, zz, rate);
        }

        Vector2[] points = [new(.21f, -.17f), new(-.73f, .46f), new(1.19f, -.84f)];
        float[] times = [.37f, 1.11f, 7.2f], filters = [0, .02f, .11f];
        double oracleError = 0, gradientError = 0, hessianError = 0, timeError = 0;
        for (int i = 0; i < points.Length; i++)
        foreach (float f in filters)
        {
            var p = points[i]; float t = times[i]; var s = EvaluateRippleSurface(p, t, f); var o = Oracle(p, t, f);
            double rate = EvaluateRippleHeightRate(p, t, f);
            double[] actual = [s.Height, s.Slope.X, s.Slope.Y, s.DerivativeX.X, s.DerivativeX.Y,
                s.DerivativeZ.Y, rate];
            double[] expected = [o.H, o.X, o.Z, o.XX, o.XZ, o.ZZ, o.Rate];
            for (int component = 0; component < actual.Length; component++)
                oracleError = Math.Max(oracleError, Error(actual[component], expected[component], 2e-7, 2e-6));
            Require(Math.Abs(s.Height) <= RippleMaximumHeight && s.Slope.Length() <= RippleMaximumSlope
                && Math.Abs(rate) <= RippleMaximumHeightRate, "The sampled height, slope and fixed-world height rate must fit their envelopes.");

            const float step = .0002f, timeStep = .0005f;
            var px = new Vector2(p.X + step, p.Y); var mx = new Vector2(p.X - step, p.Y);
            var pz = new Vector2(p.X, p.Y + step); var mz = new Vector2(p.X, p.Y - step);
            var sxp = EvaluateRippleSurface(px, t, f); var sxm = EvaluateRippleSurface(mx, t, f);
            var szp = EvaluateRippleSurface(pz, t, f); var szm = EvaluateRippleSurface(mz, t, f);
            double dx = (double)px.X - mx.X, dz = (double)pz.Y - mz.Y;
            gradientError = Math.Max(gradientError, Error((sxp.Height - (double)sxm.Height) / dx, s.Slope.X, 1e-5, .0005));
            gradientError = Math.Max(gradientError, Error((szp.Height - (double)szm.Height) / dz, s.Slope.Y, 1e-5, .0005));
            hessianError = Math.Max(hessianError, Error((sxp.Slope.X - (double)sxm.Slope.X) / dx, s.DerivativeX.X, 2e-4, .0005));
            hessianError = Math.Max(hessianError, Error((szp.Slope.Y - (double)szm.Slope.Y) / dz, s.DerivativeZ.Y, 2e-4, .0005));
            hessianError = Math.Max(hessianError, Error((sxp.Slope.Y - (double)sxm.Slope.Y) / dx, s.DerivativeX.Y, 2e-4, .0005));
            hessianError = Math.Max(hessianError, Error((szp.Slope.X - (double)szm.Slope.X) / dz, s.DerivativeZ.X, 2e-4, .0005));
            float pt = t + timeStep, mt = t - timeStep;
            double difference = (EvaluateRippleSurface(p, pt, f).Height - (double)EvaluateRippleSurface(p, mt, f).Height) / ((double)pt - mt);
            timeError = Math.Max(timeError, Error(difference, rate, 1e-5, .0005));
        }
        Require(oracleError <= 1, "Height, gradient, Hessian and rate must share the same independent phases and coefficients.");
        Require(gradientError <= 1, "Height finite differences disagree with the analytic gradient.");
        Require(hessianError <= 1, "Gradient finite differences disagree with the analytic Hessian.");
        Require(timeError <= 1, "Time finite differences disagree with exact fixed-world height rate.");

        double previousLost = -1, previousRoughness = -1, closureError = 0;
        foreach (float f in new float[] { 0, .006f, .02f, .05f, .125f, .4f, 1 })
        {
            double resolved = waves.Sum(w => .5 * (double)w.W * w.W * Math.Exp(-((double)w.X * w.X + (double)w.Y * w.Y) * f * f));
            double lost = EvaluateRippleLostSlopeVariance(f); var all = MeasureRippleBand(0, 100, f);
            closureError = Math.Max(closureError, Math.Abs(resolved + lost - variance));
            Require(lost >= -1e-9 && lost <= variance + 1e-9 && lost + 1e-9 >= previousLost,
                "Lost slope variance must be bounded and monotonic with footprint.");
            Require(all.Count == 8 && Close(all.FullSlopeVariance, variance) && Close(all.ResolvedSlopeVariance, resolved)
                && Close(all.SlopeXX + all.SlopeZZ, resolved), "Band statistics must preserve slope power and covariance trace.");
            float roughness = EvaluateRippleReflectionRoughness(7, f, .00465f);
            Require(float.IsFinite(roughness) && roughness >= previousRoughness && roughness <= 1,
                "Removed power must enter a finite monotonic reflection lobe.");
            double near = quality == TidalCoveFineWaveQuality.Legacy ? .105f : .10f;
            double far = quality == TidalCoveFineWaveQuality.Legacy ? .19f : .165f;
            double scale = quality == TidalCoveFineWaveQuality.Legacy ? .35f : .55f;
            double solar = .00465f, baseRoughness = near + (far - near) * (7d / 60);
            double expectedRoughness = Math.Pow(Math.Pow(baseRoughness, 4) + .25 * solar * solar + lost * scale, .25);
            Require(Close(roughness, expectedRoughness, 3e-8), "Reflection roughness must receive the removed exposure and spatial slope power once.");
            previousLost = lost; previousRoughness = roughness;
        }
        Require(closureError <= 1e-9, "Exposure/spatial resolved plus lost variance must equal full declared slope variance.");

        // Independent scalar source-cell oracle also checks that masking uses both axes, not |k|.
        Vector2 cell = new(.5f, .4375f); const float sigma = .13f;
        var masked = MeasureRippleBand(0, 100, sigma, cell); double maskedPower = 0;
        foreach (var w in waves)
            if (Math.Abs(w.X) <= Math.PI / cell.X && Math.Abs(w.Y) <= Math.PI / cell.Y)
                maskedPower += .5 * (double)w.W * w.W * Math.Exp(-((double)w.X * w.X + (double)w.Y * w.Y) * sigma * sigma);
        Require(Close(masked.ResolvedSlopeVariance, maskedPower) && Close(masked.ResolvedSlopeVariance + masked.LostSlopeVariance, variance),
            "Source-cell Nyquist loss must enter the same power closure.");
        var middle = MeasureRippleBand(.85f, 2); var fine = MeasureRippleBand(0, .85f);
        Require(middle.Count + fine.Count == 8 && Close(middle.FullSlopeVariance + fine.FullSlopeVariance, variance),
            "Adjacent wavelength bands must partition the spectrum without duplicated modes.");
        if (quality == TidalCoveFineWaveQuality.Bands)
            Require(middle.Count == 2 && Close(middle.FullSlopeVariance / variance, .10, 1e-6),
                "The two intermediate modes must carry ten percent of the preserved slope power.");

        return new(StringComparer.Ordinal)
        {
            ["checks"] = checks, ["waveCount"] = waves.Length, ["coefficientMaximumError"] = coefficientError,
            ["oracleMaximumToleranceRatio"] = oracleError, ["gradientMaximumToleranceRatio"] = gradientError,
            ["hessianMaximumToleranceRatio"] = hessianError, ["heightRateMaximumToleranceRatio"] = timeError,
            ["fullSlopeVariance"] = variance, ["middleSlopeVariance"] = middle.FullSlopeVariance,
            ["powerClosureMaximumError"] = closureError, ["sourceCellResolvedVariance"] = maskedPower,
            ["heightEnvelopeMetres"] = RippleMaximumHeight, ["slopeEnvelope"] = RippleMaximumSlope,
            ["heightRateEnvelopeMetresPerSecond"] = RippleMaximumHeightRate,
            ["dryFilmSeparationMetres"] = Film.DrySeparation
        };
    }
}
