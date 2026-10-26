using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Focused CPU checks; this module declares no renderer or GPU work.</summary>
public sealed class TidalCoveGeometryDetailChecksModule : IRenderLiveModule, IRenderLiveSourceInspection
{
    public TidalCoveGeometryDetailChecksModule(string identity) => ArgumentNullException.ThrowIfNull(identity);
    public string SceneId => "world";
    public RenderSceneFrame Frame(float elapsed) => throw new NotSupportedException("Use this module with --inspect-source.");
    public RenderColor Compose(RenderAuthoringComposer composer) => throw new NotSupportedException("This is a CPU inspection module.");
    public RenderLiveSourceInspection InspectSource() => new("GeometryDetailChecks", TidalCovePipeline.VerifyGeometryDetail(),
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["quality"] = TidalCovePipeline.ReadFineWaveQuality().ToString(),
            ["scope"] = "Focused independent coefficient oracle, finite differences, signed residual and correlated power checks; no Compose, Cook, Device or GPU frame",
            ["decomposition"] = "Target P minus represented A*G; P has no shore fade. Geometry and residual share phase and are correlated. Full-P power remains the reflection roughness input.",
            ["derivatives"] = "Fixed world XZ, fixed filter and locally affine synthetic terrain; height rate holds ground fixed. Terrain edges and smoothstep endpoint Hessians are excluded.",
            ["limits"] = "Undeformed grid filter and 1.25 axis margin; not arbitrary deformed-grid Nyquist proof, MainFFT derivative proof, raster/interpolated-Normal agreement or image quality"
        });
}

internal sealed partial class TidalCovePipeline
{
    internal static Dictionary<string, double> VerifyGeometryDetail()
    {
        int checks = 0;
        void Require(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("TIDAL_GEOMETRY_DETAIL_CHECK: " + message);
        }
        static double Error(double actual, double expected, double absolute = 2e-7, double relative = 2e-6)
            => double.IsFinite(actual) && double.IsFinite(expected)
                ? Math.Abs(actual - expected) / (absolute + relative * Math.Abs(expected)) : double.PositiveInfinity;
        static double[] Values(WaterCausticsSurfaceSample surface) =>
            [surface.Height, surface.Slope.X, surface.Slope.Y, surface.DerivativeX.X,
                surface.DerivativeX.Y, surface.DerivativeZ.X, surface.DerivativeZ.Y];

        Require(ReadFineWaveQuality() == TidalCoveFineWaveQuality.Bands, "Select Bands for this focused module.");
        var waves = ActiveRippleSpectrum; var full = ActiveRippleFullSlopeAmplitudes;
        Require(waves.Length == 8 && full.Length == 8, "Exactly eight prescribed Band modes are required.");
        var expectedCell = new Vector2(64f / 96, 56f / 96);
        float expectedSigma = MathF.Max(expectedCell.X, expectedCell.Y) / MathF.Sqrt(12);
        Require(GeometryRippleCell == expectedCell && GeometryRippleSigma == expectedSigma
            && GeometryRippleNyquistMargin == 1.25f, "The existing 97x97 grid filter must remain explicit.");
        double[] gains = new double[waves.Length]; int supportedCount = 0; double gainError = 0;
        double heightBound = 0, slopeBound = 0, rateBound = 0, fullVariance = 0, geometryHeightVariance = 0;
        for (int i = 0; i < waves.Length; i++)
        {
            var w = waves[i]; double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
            bool supported = Math.Abs((double)w.X) * 1.25 <= Math.PI / expectedCell.X
                && Math.Abs((double)w.Y) * 1.25 <= Math.PI / expectedCell.Y;
            gains[i] = supported ? (float)Math.Exp(-.5 * k2 * expectedSigma * expectedSigma) : 0;
            double actual = GeometryWaveGain(w);
            gainError = Math.Max(gainError, Math.Abs(actual - gains[i]));
            Require(GeometryResolvesWave(w) == supported && actual is >= 0 and <= 1 && gainError == 0,
                "Geometry filtering must use both axes and the prescribed Gaussian amplitude gain.");
            if (supported) supportedCount++;
            heightBound += Math.Abs(w.W) * gains[i] / Math.Sqrt(k2);
            slopeBound += Math.Abs(w.W) * gains[i]; rateBound += Math.Abs((double)w.W * w.Z) * gains[i] / Math.Sqrt(k2);
            fullVariance += .5 * (double)full[i] * full[i];
            geometryHeightVariance += .5 * (double)w.W * w.W * gains[i] * gains[i] / k2;
        }
        Require(supportedCount == 1 && GeometryRippleCount == 1 && gains[0] > 0 && gains.Skip(1).All(g => g == 0),
            "Only the 1.85m mode fits both existing grid axes.");
        Require(GeometryWaveGain(new((float)(Math.PI / expectedCell.X / 1.25 + .05), 0, 1, .01f)) == 0
            && GeometryWaveGain(new(0, (float)(Math.PI / expectedCell.Y / 1.25 + .05), 1, .01f)) == 0,
            "Exceeding either single-axis Nyquist limit must remove the mode.");
        Require(GeometryRippleHeightBound >= heightBound && GeometryRippleSlopeBound >= slopeBound
            && GeometryRippleHeightRateBound >= rateBound, "Outward rounded Geometry envelopes must include their coefficients.");
        Require(heightBound is > .0037 and < .0038 && GeometryRippleHeightBound < Film.DrySeparation,
            "The filtered height must remain approximately 3.72mm and below the dry-film separation.");

        float[] phases = [.41f, 2.18f, 5.33f, 1.06f, 4.47f, 3.11f, 5.87f, .93f];
        (double H, double X, double Z, double XX, double XZ, double ZZ, double Rate) Oracle(Vector2 point, float time,
            float footprint, bool geometry)
        {
            double h = 0, x = 0, z = 0, xx = 0, xz = 0, zz = 0, rate = 0;
            for (int i = 0; i < waves.Length; i++)
            {
                var w = waves[i]; double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
                double gain = geometry ? gains[i] : Math.Exp(-.5 * k2 * footprint * footprint);
                double amplitude = w.W * gain / Math.Sqrt(k2);
                double phase = (double)point.X * w.X + (double)point.Y * w.Y - (double)w.Z * time + phases[i];
                double sine = amplitude * Math.Sin(phase), cosine = amplitude * Math.Cos(phase);
                h += sine; x += cosine * w.X; z += cosine * w.Y; rate -= cosine * w.Z;
                xx -= sine * w.X * w.X; xz -= sine * w.X * w.Y; zz -= sine * w.Y * w.Y;
            }
            return (h, x, z, xx, xz, zz, rate);
        }
        (double A, double AX, double AZ, double AXX, double AXZ, double AZZ) Envelope(WorldTerrainHeightSample ground)
        {
            double width = TidalCoveScene.FullWaveDepth, u = Math.Clamp(-ground.Height / width, 0, 1);
            bool interior = u > 0 && u < 1;
            double first = interior ? -6 * u * (1 - u) / width : 0;
            double second = interior ? 6 * (1 - 2 * u) / (width * width) : 0;
            double x = ground.WorldGradient.X, z = ground.WorldGradient.Z;
            return (u * u * (3 - 2 * u), first * x, first * z, second * x * x, second * x * z, second * z * z);
        }
        (double H, double X, double Z, double XX, double XZ, double ZZ, double Rate) EnvelopedOracle(Vector2 point,
            float time, WorldTerrainHeightSample ground)
        {
            var o = Oracle(point, time, 0, true); var a = Envelope(ground);
            return (a.A * o.H, a.A * o.X + a.AX * o.H, a.A * o.Z + a.AZ * o.H,
                a.A * o.XX + 2 * a.AX * o.X + a.AXX * o.H,
                a.A * o.XZ + a.AX * o.Z + a.AZ * o.X + a.AXZ * o.H,
                a.A * o.ZZ + 2 * a.AZ * o.Z + a.AZZ * o.H, a.A * o.Rate);
        }

        double oracleError = 0, identityError = 0, gradientError = 0, hessianError = 0, timeError = 0;
        void Compare(WaterCausticsSurfaceSample actual,
            (double H, double X, double Z, double XX, double XZ, double ZZ, double Rate) expected, double actualRate)
        {
            double[] values = Values(actual), target = [expected.H, expected.X, expected.Z, expected.XX,
                expected.XZ, expected.XZ, expected.ZZ];
            for (int i = 0; i < values.Length; i++) oracleError = Math.Max(oracleError, Error(values[i], target[i]));
            oracleError = Math.Max(oracleError, Error(actualRate, expected.Rate));
        }
        void Differences(Func<Vector2, float, WaterCausticsSurfaceSample> sample, Vector2 p, float t, double expectedRate)
        {
            const float step = .0002f, timeStep = .0005f;
            var centre = sample(p, t); var px = new Vector2(p.X + step, p.Y); var mx = new Vector2(p.X - step, p.Y);
            var pz = new Vector2(p.X, p.Y + step); var mz = new Vector2(p.X, p.Y - step);
            var xp = sample(px, t); var xm = sample(mx, t); var zp = sample(pz, t); var zm = sample(mz, t);
            double dx = (double)px.X - mx.X, dz = (double)pz.Y - mz.Y;
            gradientError = Math.Max(gradientError, Error((xp.Height - (double)xm.Height) / dx, centre.Slope.X, 1e-5, .0005));
            gradientError = Math.Max(gradientError, Error((zp.Height - (double)zm.Height) / dz, centre.Slope.Y, 1e-5, .0005));
            hessianError = Math.Max(hessianError, Error((xp.Slope.X - (double)xm.Slope.X) / dx, centre.DerivativeX.X, 2e-4, .0005));
            hessianError = Math.Max(hessianError, Error((xp.Slope.Y - (double)xm.Slope.Y) / dx, centre.DerivativeX.Y, 2e-4, .0005));
            hessianError = Math.Max(hessianError, Error((zp.Slope.X - (double)zm.Slope.X) / dz, centre.DerivativeZ.X, 2e-4, .0005));
            hessianError = Math.Max(hessianError, Error((zp.Slope.Y - (double)zm.Slope.Y) / dz, centre.DerivativeZ.Y, 2e-4, .0005));
            float pt = t + timeStep, mt = t - timeStep;
            timeError = Math.Max(timeError, Error((sample(p, pt).Height - (double)sample(p, mt).Height) / ((double)pt - mt),
                expectedRate, 1e-5, .0005));
        }
        var terrainGradient = new Vector3(.1f, 0, -.15f);
        Require(GeometryEnvelopeSlopeBound(terrainGradient.Length()) >= slopeBound
            + heightBound * (1.5 / TidalCoveScene.FullWaveDepth) * terrainGradient.Length(),
            "The declared shore slope envelope must include the independent height-times-envelope-gradient bound.");
        WorldTerrainHeightSample GroundAt(Vector2 point, Vector2 centre) => new(
            (float)(-.4f + ((double)point.X - centre.X) * terrainGradient.X + ((double)point.Y - centre.Y) * terrainGradient.Z),
            terrainGradient);
        Vector2[] points = [new(.21f, -.17f), new(-.73f, .46f), new(1.19f, -.84f)];
        float[] times = [.37f, 1.11f, 6];
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i]; float t = times[i]; var ground = GroundAt(p, p);
            var pure = EvaluateGeometryRipple(p, t); var pureOracle = Oracle(p, t, 0, true);
            Compare(pure, pureOracle, EvaluateGeometryRippleHeightRate(p, t));
            Differences(EvaluateGeometryRipple, p, t, pureOracle.Rate);
            var shore = EvaluateGeometryEnvelope(p, t, ground); var shoreOracle = EnvelopedOracle(p, t, ground);
            Compare(shore, shoreOracle, EvaluateGeometryEnvelopeHeightRate(p, t, ground));
            Differences((q, seconds) => EvaluateGeometryEnvelope(q, seconds, GroundAt(q, p)), p, t, shoreOracle.Rate);
            Require(Math.Abs(shore.Height) <= GeometryRippleHeightBound && shore.Slope.Length() <= GeometryEnvelopeSlopeBound(terrainGradient.Length()),
                "The shore product-rule term must fit the declared envelope.");
            var dryGround = new WorldTerrainHeightSample(.1f, terrainGradient);
            Require(Values(EvaluateGeometryEnvelope(p, t, dryGround)).All(value => value == 0)
                && EvaluateGeometryEnvelopeHeightRate(p, t, dryGround) == 0, "Dry ground must remove the entire represented G field.");
            var deepGround = new WorldTerrainHeightSample(-1.2f, terrainGradient);
            Compare(EvaluateGeometryEnvelope(p, t, deepGround), pureOracle, EvaluateGeometryEnvelopeHeightRate(p, t, deepGround));
            foreach (float footprint in new float[] { .006f, .02f, GeometryRippleSigma, .4f })
            {
                var target = EvaluateRippleSurface(p, t, footprint); var targetOracle = Oracle(p, t, footprint, false);
                var residual = EvaluateGeometryResidual(p, t, footprint, ground);
                var expected = (targetOracle.H - shoreOracle.H, targetOracle.X - shoreOracle.X, targetOracle.Z - shoreOracle.Z,
                    targetOracle.XX - shoreOracle.XX, targetOracle.XZ - shoreOracle.XZ, targetOracle.ZZ - shoreOracle.ZZ,
                    targetOracle.Rate - shoreOracle.Rate);
                Compare(residual, expected, EvaluateGeometryResidualHeightRate(p, t, footprint, ground));
                double[] gv = Values(shore), rv = Values(residual), pv = Values(target);
                for (int component = 0; component < pv.Length; component++)
                    identityError = Math.Max(identityError, Error(gv[component] + rv[component], pv[component]));
                identityError = Math.Max(identityError, Error((double)EvaluateGeometryEnvelopeHeightRate(p, t, ground)
                    + EvaluateGeometryResidualHeightRate(p, t, footprint, ground), EvaluateRippleHeightRate(p, t, footprint)));
                Differences((q, seconds) => EvaluateGeometryResidual(q, seconds, footprint, GroundAt(q, p)), p, t, expected.Item7);
            }
        }
        Require(oracleError <= 1, "Geometry, envelope and signed residual disagree with the independent mode oracle.");
        Require(identityError <= 1, "Represented A*G plus residual must reconstruct target P in every derivative component.");
        Require(gradientError <= 1 && hessianError <= 1 && timeError <= 1,
            "Spatial or temporal finite differences disagree with declared fixed-world derivatives.");

        double maximumPowerClosure = 0, maximumLostClosure = 0, negativeCross = 0, geometryVariance = 0, residualVariance = 0;
        foreach (float footprint in new float[] { 0, .006f, .02f, GeometryRippleSigma, .4f, 1 })
        foreach (var ground in new WorldTerrainHeightSample[] { new(-1.2f, Vector3.Zero), new(-.4f, terrainGradient), new(.1f, Vector3.Zero) })
        {
            var a = Envelope(ground); double vg = 0, vp = 0, vr = 0, cross = 0;
            for (int i = 0; i < waves.Length; i++)
            {
                var w = waves[i]; double k2 = (double)w.X * w.X + (double)w.Y * w.Y;
                double p = Math.Exp(-.5 * k2 * footprint * footprint), g = gains[i], basePower = .5 * (double)w.W * w.W;
                double fadeGradientPower = (a.AX * a.AX + a.AZ * a.AZ) / k2;
                vg += basePower * g * g * (a.A * a.A + fadeGradientPower);
                vp += basePower * p * p;
                vr += basePower * ((p - a.A * g) * (p - a.A * g) + g * g * fadeGradientPower);
                cross += basePower * (a.A * g * (p - a.A * g) - g * g * fadeGradientPower);
            }
            maximumPowerClosure = Math.Max(maximumPowerClosure, Math.Abs(vg + vr + 2 * cross - vp));
            maximumLostClosure = Math.Max(maximumLostClosure, Math.Abs(vp + EvaluateRippleLostSlopeVariance(footprint) - fullVariance));
            Require(vg >= 0 && vp >= 0 && vr >= 0 && Math.Abs(cross) <= Math.Sqrt(vg * vr) + 1e-12,
                "Correlated Geometry/residual moments must remain finite positive-semidefinite.");
            if (footprint == .4f && ground.Height < -1)
            { negativeCross = cross; geometryVariance = vg; residualVariance = vr; }
        }
        Require(maximumPowerClosure <= 1e-12 && maximumLostClosure <= 1e-9,
            "Covariance and full-minus-target-P slope power must close without counting G twice.");
        var negative = EvaluateGeometryResidual(Vector2.Zero, 0, .4f, new(-1.2f, Vector3.Zero));
        Require(negativeCross < 0 && negative.Height < 0, "A stronger far-pixel filter must retain signed negative residual and covariance.");
        Require(Math.Abs(geometryVariance + residualVariance - (fullVariance - EvaluateRippleLostSlopeVariance(.4f))) > 1e-5,
            "Treating G and residual as independent must be observably rejected by the fixture.");

        return new(StringComparer.Ordinal)
        {
            ["checks"] = checks, ["geometryResolvedWaveCount"] = supportedCount,
            ["geometrySigmaMetres"] = expectedSigma, ["geometryNyquistMargin"] = GeometryRippleNyquistMargin,
            ["geometryGainMaximumError"] = gainError, ["geometryHeightBoundMetres"] = GeometryRippleHeightBound,
            ["geometryHeightRmsMetres"] = Math.Sqrt(geometryHeightVariance), ["geometrySlopeBound"] = GeometryRippleSlopeBound,
            ["geometryHeightRateBound"] = GeometryRippleHeightRateBound, ["geometryEnvelopeSlopeBound"] = GeometryEnvelopeSlopeBound(terrainGradient.Length()),
            ["oracleMaximumToleranceRatio"] = oracleError, ["sumMaximumToleranceRatio"] = identityError,
            ["gradientMaximumToleranceRatio"] = gradientError, ["hessianMaximumToleranceRatio"] = hessianError,
            ["heightRateMaximumToleranceRatio"] = timeError, ["correlatedPowerClosureMaximumError"] = maximumPowerClosure,
            ["lostTargetPowerClosureMaximumError"] = maximumLostClosure, ["farGeometryResidualCovariance"] = negativeCross,
            ["farSignedResidualHeightMetres"] = negative.Height, ["fullSlopeVariance"] = fullVariance
        };
    }
}
