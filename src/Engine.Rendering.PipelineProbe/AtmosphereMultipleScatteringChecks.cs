using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void AtmosphereMultipleScatteringCpuChecks()
    {
        static bool Close(Vector3 a, Vector3 b, float absolute = .000001f) => Vector3.Distance(a, b) <= absolute;
        static bool FiniteNonnegative(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)
            && v.X >= 0f && v.Y >= 0f && v.Z >= 0f;
        var source = new AtmosphereParameters();
        var settings = new AtmosphereIntegrationSettings
        {
            ViewSamples = 16, SunSamples = 8,
            MultipleScattering = new() { AltitudeSamples = 4, SunZenithSamples = 8, DirectionSamples = 16, GroundHemisphereSamples = 8 }
        };
        var legacy = new AtmosphereModel();
        var ignoredSettings = new AtmosphereModel(source, new() { MultipleScattering = settings.MultipleScattering });
        // Frozen pre-extension ATMOS1 identity of the default 30-float source, not an implementation-derived expected value.
        Check("atmosphere-multiple-legacy-hash", legacy.SourceHash == "275179b87bedb233f1debe81f9fb4b007d4feeee17920857ff67c7f7f2d7bd63"
            && ignoredSettings.SourceHash == legacy.SourceHash && legacy.MultipleScattering is null,
            "Default black ground/scale zero preserves the legacy ATMOS1 source identity and performs no multiple LUT preparation.");
        Vector3 direction = Vector3.Normalize(new Vector3(1f, .2f, .4f));
        Check("atmosphere-multiple-disabled-exact", legacy.SampleRay(direction, 200f) == ignoredSettings.SampleRay(direction, 200f),
            "Unused new quadrature settings do not alter any legacy single-scattering transport bit.");

        var vacuumSource = source with { RayleighScatteringPerMetre = Vector3.Zero, MieScatteringPerMetre = Vector3.Zero,
            MieAbsorptionPerMetre = Vector3.Zero, OzoneAbsorptionPerMetre = Vector3.Zero };
        var vacuum = new AtmosphereModel(vacuumSource with { MultipleScatteringScale = 1f }, settings);
        var vacuumLut = vacuum.MultipleScattering!;
        Check("atmosphere-multiple-vacuum", Enumerable.Range(0, vacuumLut.Height).All(y => Enumerable.Range(0, vacuumLut.Width)
            .All(x => vacuumLut.GetTexel(x, y) == new AtmosphereMultipleScatteringTexel(Vector3.Zero, Vector3.Zero, Vector3.Zero)))
            && vacuum.SampleRay(Vector3.UnitY).Radiance == Vector3.Zero && vacuum.SampleRay(Vector3.UnitY).Transmittance == Vector3.One,
            "Vacuum with black ground has neither a seed nor feedback; enabling an approximation cannot create light.");
        var absorption = new AtmosphereModel(vacuumSource with { MieAbsorptionPerMetre = new(.0001f), MultipleScatteringScale = 1f }, settings);
        Check("atmosphere-multiple-absorption-no-source", absorption.MultipleScattering!.GetTexel(7, 0).IsotropicRadiance == Vector3.Zero
            && absorption.MultipleScattering.GetTexel(7, 0).Feedback == Vector3.Zero
            && absorption.SampleRay(Vector3.UnitY).Radiance == Vector3.Zero && absorption.SampleRay(Vector3.UnitY).Transmittance.X < 1f,
            "Pure absorption attenuates transport and cannot feed an isotropic scattering series.");

        Vector3 albedo = new(.2f, .3f, .4f);
        var groundOnly = new AtmosphereModel(vacuumSource with { GroundAlbedo = albedo }, settings);
        Check("atmosphere-ground-vacuum-lambert", Close(groundOnly.GroundRadiancePerUnitAtSunZenith(1f), albedo / MathF.PI)
            && Close(groundOnly.GroundRadiancePerUnitAtSunZenith(.5f), albedo * (.5f / MathF.PI))
            && groundOnly.GroundRadiancePerUnitAtSunZenith(-1f) == Vector3.Zero,
            "Independent vacuum Lambert boundary has albedo*incident irradiance*cos(theta)/pi and no night-side direct light.");
        var downward = groundOnly.SampleRay(-Vector3.UnitY);
        Check("atmosphere-ground-terminal", downward.GroundOccluded && downward.Transmittance == Vector3.One
            && Close(downward.Radiance, albedo / MathF.PI) && groundOnly.SampleRay(-Vector3.UnitY, 1f).Radiance == Vector3.Zero,
            "The ground boundary is added only on a complete ground-terminal ray, while atmospheric transmission remains separate from opacity.");
        var groundMultiple = new AtmosphereModel(vacuumSource with { GroundAlbedo = albedo, MultipleScatteringScale = 1f }, settings);
        var groundTexel = groundMultiple.MultipleScattering!.GetTexel(7, 0);
        Vector3 expectedMean = albedo * (.5f / MathF.PI), expectedFeedback = Vector3.Zero;
        Vector3 expectedRadiance = expectedMean / (Vector3.One - expectedFeedback);
        Check("atmosphere-ground-isotropic-series-analytic", Close(groundTexel.MeanSingleScattering, expectedMean)
            && Close(groundTexel.Feedback, expectedFeedback) && Close(groundTexel.IsotropicRadiance, expectedRadiance),
            "Independent surface/vacuum angular integral: half the sphere sees Lambert ground, while medium feedback is zero; Psi=albedo/2pi.");
        Check("atmosphere-ground-no-vacuum-self-bounce", Close(groundMultiple.GroundRadiancePerUnitAtSunZenith(1f), albedo / MathF.PI)
            && groundMultiple.SampleRay(-Vector3.UnitY).Radiance == downward.Radiance,
            "Convex ground does not illuminate itself in vacuum: a local 4pi mean is not incorrectly used as outward-hemisphere ground irradiance.");
        Check("atmosphere-ground-no-medium-scatter", groundMultiple.MultipleScattering.SamplePointSource(0f, 1f) == Vector3.Zero,
            "A ground field can illuminate the boundary but cannot become atmospheric in-scattering without a scattering coefficient.");

        var single = new AtmosphereModel(source, settings);
        var multiple = new AtmosphereModel(source with { MultipleScatteringScale = 1f }, settings);
        var lut = multiple.MultipleScattering!;
        var singleRay = single.SampleRay(Vector3.UnitY);
        var multipleRay = multiple.SampleRay(Vector3.UnitY);
        Check("atmosphere-multiple-positive-conserved-transmission", multipleRay.Radiance.X > singleRay.Radiance.X
            && multipleRay.Radiance.Y > singleRay.Radiance.Y && multipleRay.Radiance.Z > singleRay.Radiance.Z
            && multipleRay.Transmittance == singleRay.Transmittance,
            "Higher-order source increases illuminated radiance without changing the medium's Beer-Lambert extinction.");
        Check("atmosphere-multiple-finite-subunit-feedback", Enumerable.Range(0, lut.Height).All(y => Enumerable.Range(0, lut.Width).All(x =>
        {
            var t = lut.GetTexel(x, y); return FiniteNonnegative(t.MeanSingleScattering) && FiniteNonnegative(t.IsotropicRadiance)
                && FiniteNonnegative(t.Feedback) && t.Feedback.X < 1f && t.Feedback.Y < 1f && t.Feedback.Z < 1f;
        })), "Every finite direction integral satisfies the supported geometric-series convergence condition.");
        var half = new AtmosphereModel(source with { MultipleScatteringScale = .5f }, settings);
        Check("atmosphere-multiple-explicit-scale", Close(half.SampleRay(Vector3.UnitY).Radiance - singleRay.Radiance,
            (multipleRay.Radiance - singleRay.Radiance) * .5f) && half.MultipleScattering!.SourceHash == lut.SourceHash
            && half.SourceHash != multiple.SourceHash,
            "Runtime source scale linearly weights the added approximation and does not alter the reusable medium LUT.");
        var doubled = new AtmosphereModel(source with { MultipleScatteringScale = 1f, SolarIrradiance = new(2f), SunDirection = Vector3.UnitX,
            ObserverAltitudeMetres = 200f, MetresPerWorldUnit = 10f, SolarAngularRadiusRadians = .006f }, settings);
        Check("atmosphere-multiple-unit-source-reuse", doubled.MultipleScattering!.SourceHash == lut.SourceHash
            && doubled.MultipleScattering.CopyRadianceRgba().SequenceEqual(lut.CopyRadianceRgba())
            && Close(doubled.MultipleScattering.SamplePointSource(2f, .5f), lut.SamplePointSource(2f, .5f) * 2f)
            && doubled.SourceHash != multiple.SourceHash,
            "Sun direction/irradiance, observer, world scale and disk are excluded from the unit-source LUT, but retained by model identity.");
        var dark = new AtmosphereModel(source with { MultipleScatteringScale = 1f, SolarIrradiance = Vector3.Zero }, settings);
        Check("atmosphere-multiple-dark-source", dark.MultipleScattering!.SourceHash == lut.SourceHash
            && dark.SampleRay(Vector3.UnitY).Radiance == Vector3.Zero && dark.SampleRay(Vector3.UnitY).Transmittance.X < 1f,
            "The prepared per-unit field remains reusable with zero solar energy; actual radiance stays exactly black.");
        var litGround = new AtmosphereModel(source with { GroundAlbedo = albedo }, settings);
        Vector3 directGround = albedo * litGround.DirectSunIrradianceAtAltitude(0f, 1f) / MathF.PI;
        Check("atmosphere-ground-single-sky-illumination", litGround.GroundRadiancePerUnitAtSunZenith(1f).X > directGround.X
            && litGround.GroundRadiancePerUnitAtSunZenith(1f).Z > directGround.Z,
            "A finite outward hemisphere cosine integral adds scattered-sky irradiance to the direct Lambert boundary.");

        float[] owned = lut.CopyRadianceRgba(), repeated = new AtmosphereModel(source with { MultipleScatteringScale = 1f }, settings)
            .MultipleScattering!.CopyRadianceRgba();
        bool layout = owned.Length == lut.Width * lut.Height * 4;
        for (int i = 0; i < owned.Length; i += 4) layout &= FiniteNonnegative(new(owned[i], owned[i + 1], owned[i + 2])) && owned[i + 3] == 1f;
        Check("atmosphere-multiple-owned-deterministic-grid", layout && owned.SequenceEqual(repeated)
            && lut.AltitudeAtRow(0) == 0f && lut.AltitudeAtRow(lut.Height - 1) == 100_000f
            && lut.SunZenithCosineAtColumn(0) == -1f && lut.SunZenithCosineAtColumn(lut.Width - 1) == 1f,
            "Per-unit HDR table is deterministic row-major RGBA with quadratic altitude and linear solar cosine endpoint knots.");
        Vector3 before = lut.GetTexel(7, 0).IsotropicRadiance; owned[7 * 4] = 123f;
        Check("atmosphere-multiple-owned-copy", lut.GetTexel(7, 0).IsotropicRadiance == before && lut.CopyRadianceRgba()[7 * 4] != 123f,
            "Caller mutation cannot alter the accepted immutable table.");
        Check("atmosphere-multiple-grid-endpoints", lut.SampleIsotropicRadiance(0f, 1f) == lut.GetTexel(7, 0).IsotropicRadiance
            && lut.SampleIsotropicRadiance(100_000f, -1f) == lut.GetTexel(0, 3).IsotropicRadiance,
            "Bilinear sampling retains the explicit lower and upper boundary texels.");
        var groundIdentity = new AtmosphereModel(source with { GroundAlbedo = albedo, MultipleScatteringScale = 1f }, settings);
        Check("atmosphere-multiple-ground-identity", groundIdentity.MultipleScattering!.SourceHash != lut.SourceHash
            && groundOnly.SourceHash != new AtmosphereModel(vacuumSource, settings).SourceHash,
            "Ground reflectance participates in both extended model identity and the medium multiple-scattering dependency identity.");

        Reject("atmosphere-multiple-reject-negative-scale", () => _ = new AtmosphereModel(source with { MultipleScatteringScale = -.1f }));
        Reject("atmosphere-multiple-reject-excess-scale", () => _ = new AtmosphereModel(source with { MultipleScatteringScale = 1.1f }));
        Reject("atmosphere-multiple-reject-nan-scale", () => _ = new AtmosphereModel(source with { MultipleScatteringScale = float.NaN }));
        Reject("atmosphere-ground-reject-albedo-one", () => _ = new AtmosphereModel(source with { GroundAlbedo = Vector3.One }));
        Reject("atmosphere-ground-reject-negative-albedo", () => _ = new AtmosphereModel(source with { GroundAlbedo = new(-.1f, 0f, 0f) }));
        Reject("atmosphere-ground-reject-nan-albedo", () => _ = new AtmosphereModel(source with { GroundAlbedo = new(float.NaN) }));
        Reject("atmosphere-multiple-reject-settings", () => _ = new AtmosphereModel(source, settings with
            { MultipleScattering = settings.MultipleScattering with { DirectionSamples = 24 } }));
        Reject("atmosphere-multiple-reject-altitude", () => _ = lut.SampleIsotropicRadiance(-1f, 0f));
        Reject("atmosphere-multiple-reject-sun-cosine", () => _ = lut.SampleIsotropicRadiance(0f, 1.1f));
        Reject("atmosphere-multiple-reject-nan-point", () => _ = lut.SamplePointSource(float.NaN, 0f));
        Reject("atmosphere-ground-reject-sun-cosine", () => _ = litGround.GroundRadianceAtSunZenith(float.NaN));
        Reject("atmosphere-multiple-reject-texel", () => _ = lut.GetTexel(-1, 0));
        Reject("atmosphere-multiple-reject-nonconvergent", () => _ = new AtmosphereModel(vacuumSource with
        {
            PlanetRadiusMetres = 1_000_000f, AtmosphereRadiusMetres = 2_000_000f, RayleighScaleHeightMetres = 1_000_000f,
            RayleighScatteringPerMetre = new(.01f), MultipleScatteringScale = 1f
        }, settings));
    }
}
