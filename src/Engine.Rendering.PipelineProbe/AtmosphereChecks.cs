using System.Globalization;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void AtmosphereCpuChecks()
    {
        static bool FinitePositive(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z)
            && value.X >= 0f && value.Y >= 0f && value.Z >= 0f;
        static double Error(Vector3 actual, Vector3 expected) => Vector3.Distance(actual, expected);

        var source = new AtmosphereParameters();
        var model = new AtmosphereModel(source);
        var vacuumSource = source with { RayleighScatteringPerMetre = Vector3.Zero, MieScatteringPerMetre = Vector3.Zero,
            MieAbsorptionPerMetre = Vector3.Zero, OzoneAbsorptionPerMetre = Vector3.Zero };
        var vacuum = new AtmosphereModel(vacuumSource);
        foreach (Vector3 direction in new[] { Vector3.UnitY, Vector3.UnitX, Vector3.Normalize(new Vector3(1f, .02f, 1f)) })
        {
            var sample = vacuum.SampleRay(direction);
            Check("atmosphere-vacuum-" + direction.ToString(), sample.Radiance == Vector3.Zero && sample.Transmittance == Vector3.One,
                "No medium has no scattering or absorption, including a long spherical near-horizon ray.");
        }
        Check("atmosphere-vacuum-direct-sun", vacuum.DirectSunIrradiance == source.SolarIrradiance,
            "Unoccluded vacuum preserves beam-normal solar irradiance.");
        var emptyLength = model.SampleRay(Vector3.UnitY, 0f);
        Check("atmosphere-zero-distance", emptyLength.Radiance == Vector3.Zero && emptyLength.Transmittance == Vector3.One
            && emptyLength.DistanceWorldUnits == 0f && !emptyLength.GroundOccluded, "Zero path has identity transport.");

        var dark = new AtmosphereModel(source with { SolarIrradiance = Vector3.Zero }).SampleRay(Vector3.UnitY);
        Check("atmosphere-black-solar", dark.Radiance == Vector3.Zero && dark.Transmittance.X is > 0f and < 1f
            && dark.Transmittance.Z is > 0f and < 1f, "Removing the light removes scattering without removing medium attenuation.");
        var absorption = new AtmosphereModel(vacuumSource with { MieAbsorptionPerMetre = new Vector3(.0001f) }).SampleRay(Vector3.UnitY);
        Check("atmosphere-pure-absorption", absorption.Radiance == Vector3.Zero && absorption.Transmittance.X is > 0f and < 1f,
            "Absorption does not become a scattering source.");
        var belowHorizon = new AtmosphereModel(source with { SunDirection = -Vector3.UnitY });
        Check("atmosphere-ground-occults-sun", belowHorizon.DirectSunIrradiance == Vector3.Zero,
            "Opaque spherical planet blocks the solar beam below the geometric horizon.");
        var downward = model.SampleRay(-Vector3.UnitY);
        Check("atmosphere-ground-terminates-ray", downward.GroundOccluded && MathF.Abs(downward.DistanceWorldUnits - source.ObserverAltitudeMetres) < .00001f,
            "A downward view ray stops at the opaque ground sphere rather than crossing the planet.");
        var lowerSun = new AtmosphereModel(source with { SunDirection = Vector3.Normalize(new Vector3(1f, .08f, 0f)) });
        Vector3 highDirect = model.DirectSunIrradiance, lowDirect = lowerSun.DirectSunIrradiance;
        Check("atmosphere-low-sun-extinction-reddening", lowDirect.X > 0f && lowDirect.Z > 0f
            && lowDirect.X < highDirect.X && lowDirect.Z < highDirect.Z && lowDirect.X / lowDirect.Z > highDirect.X / highDirect.Z,
            "Longer atmospheric solar path reduces irradiance and attenuates blue more than red.");

        // Independent vertical exponential-column integral; no model quadrature is repeated in this reference.
        var rayleighSource = source with { MieScatteringPerMetre = Vector3.Zero, MieAbsorptionPerMetre = Vector3.Zero,
            OzoneAbsorptionPerMetre = Vector3.Zero };
        double height = (double)source.AtmosphereRadiusMetres - source.PlanetRadiusMetres;
        double column = source.RayleighScaleHeightMetres * Math.Exp(-source.ObserverAltitudeMetres / (double)source.RayleighScaleHeightMetres)
            * (1d - Math.Exp(-(height - source.ObserverAltitudeMetres) / source.RayleighScaleHeightMetres));
        Vector3 expected = new((float)Math.Exp(-rayleighSource.RayleighScatteringPerMetre.X * column),
            (float)Math.Exp(-rayleighSource.RayleighScatteringPerMetre.Y * column), (float)Math.Exp(-rayleighSource.RayleighScatteringPerMetre.Z * column));
        var coarse = new AtmosphereModel(rayleighSource, new() { ViewSamples = 16, SunSamples = 8 });
        var fine = new AtmosphereModel(rayleighSource, new() { ViewSamples = 32, SunSamples = 16 });
        Vector3 transmission16 = coarse.SampleRay(Vector3.UnitY).Transmittance, transmission32 = fine.SampleRay(Vector3.UnitY).Transmittance;
        Check("atmosphere-rayleigh-column-analytic", Math.Abs(transmission32.X / expected.X - 1f) < .03d
            && Math.Abs(transmission32.Y / expected.Y - 1f) < .03d && Math.Abs(transmission32.Z / expected.Z - 1f) < .03d,
            "32-sample zenith transmission agrees with analytical exponential-column Beer-Lambert transmission within 3%.");
        Check("atmosphere-view-quadrature-convergence", Error(transmission32, expected) < Error(transmission16, expected),
            "Doubling 16 to 32 view samples reduces error against the independent exact column; errors="
            + Error(transmission16, expected).ToString("R", CultureInfo.InvariantCulture) + "/"
            + Error(transmission32, expected).ToString("R", CultureInfo.InvariantCulture));
        Check("atmosphere-direct-rayleigh-column-analytic", Vector3.Distance(fine.DirectSunIrradiance, expected) < .03f,
            "The direct solar beam uses the same extinction coefficients and agrees with the exact vertical column.");
        var scaled = new AtmosphereModel(source with { MetresPerWorldUnit = 10f }).SampleRay(Vector3.UnitY, 100f);
        var metres = model.SampleRay(Vector3.UnitY, 1_000f);
        Check("atmosphere-world-scale", scaled.Radiance == metres.Radiance && scaled.Transmittance == metres.Transmittance
            && scaled.DistanceWorldUnits == 100f && metres.DistanceWorldUnits == 1_000f, "100 world units at 10m/unit and 1000m describe the same physical ray.");

        Check("atmosphere-rayleigh-phase-symmetry", AtmosphereModel.RayleighPhase(.4f) == AtmosphereModel.RayleighPhase(-.4f),
            "Rayleigh phase is symmetric between forward and backward scattering.");
        Check("atmosphere-mie-phase-forward", AtmosphereModel.MiePhase(1f, .8f) > AtmosphereModel.MiePhase(0f, .8f)
            && AtmosphereModel.MiePhase(0f, .8f) > AtmosphereModel.MiePhase(-1f, .8f)
            && AtmosphereModel.MiePhase(1f, -.8f) == AtmosphereModel.MiePhase(-1f, .8f), "HG asymmetry selects the forward lobe and reverses for negative g.");
        double phaseIntegral = 0d, rayleighIntegral = 0d;
        const int phaseSamples = 4096;
        for (int i = 0; i < phaseSamples; i++)
        {
            float cosine = -1f + (i + .5f) * 2f / phaseSamples;
            phaseIntegral += AtmosphereModel.MiePhase(cosine, .8f); rayleighIntegral += AtmosphereModel.RayleighPhase(cosine);
        }
        phaseIntegral *= 4d * Math.PI / phaseSamples; rayleighIntegral *= 4d * Math.PI / phaseSamples;
        Check("atmosphere-normalized-phases", Math.Abs(phaseIntegral - 1d) < .0003d && Math.Abs(rayleighIntegral - 1d) < .0003d,
            "Independent solid-angle quadrature integrates each phase to one, so phase does not inject solar energy.");

        TextureCubeAsset cube = model.BakeSkyRadiance(4), repeated = model.BakeSkyRadiance(4);
        bool finiteCube = cube.Size == 4 && cube.MipCount == 1 && cube.LogicalBytes == 6 * 4 * 4 * 4 * sizeof(float);
        for (int face = 0; face < 6; face++)
        {
            float[] pixels = cube.CopyFace(face);
            for (int i = 0; i < pixels.Length; i += 4)
                finiteCube &= FinitePositive(new(pixels[i], pixels[i + 1], pixels[i + 2])) && pixels[i + 3] == 1f;
        }
        Check("atmosphere-sky-cube-finite", finiteCube, "Every generated HDR Cube texel is nonnegative finite RGB with alpha one in all six faces.");
        Check("atmosphere-sky-cube-deterministic", cube.ContentSha256 == repeated.ContentSha256,
            "Repeated bounded creation preserves every generated Cube float bit.");
        float[] faceCopy = cube.CopyFace(CubeFace.PositiveY); string acceptedHash = cube.ContentSha256;
        faceCopy[0] = 1234f;
        Check("atmosphere-sky-cube-owned", cube.CopyFace(CubeFace.PositiveY)[0] != faceCopy[0] && cube.ContentSha256 == acceptedHash,
            "Mutating a caller face copy cannot change the accepted Cube or its hash.");
        Check("atmosphere-cube-directions", Cube.Direction(CubeFace.PositiveY, 0f, 0f) == Vector3.UnitY
            && Cube.Direction(CubeFace.NegativeY, 0f, 0f) == -Vector3.UnitY && Cube.Direction(CubeFace.PositiveZ, 0f, 0f) == Vector3.UnitZ,
            "The asset uses the existing Vulkan Cube face convention with +Y zenith and -Y ground.");
        var axialCube = model.BakeSkyRadiance(1);
        float[] upper = axialCube.CopyFace(CubeFace.PositiveY), lower = axialCube.CopyFace(CubeFace.NegativeY);
        Check("atmosphere-cube-zenith-ground-transport", upper[2] > lower[2] && upper[0] > lower[0],
            "The +Y sky has a long scattering path; the -Y texel stops at ground two metres away.");
        var vacuumCube = vacuum.BakeSkyRadiance(1);
        float[][] vacuumFaces = Enumerable.Range(0, 6).Select(f => vacuumCube.CopyFace(f)).ToArray();
        Check("atmosphere-solar-disc-excluded-from-ibl", vacuumFaces.All(f => f[0] == 0f && f[1] == 0f && f[2] == 0f),
            "Vacuum Sky Cube remains black with a luminous solar beam, so a direct-light solar disc is not duplicated in IBL.");
        Check("atmosphere-source-hash-complete", model.SourceHash.Length == 64 && model.SourceHash == new AtmosphereModel(source).SourceHash
            && model.SourceHash != lowerSun.SourceHash && model.SourceHash != new AtmosphereModel(source with { SolarIrradiance = new Vector3(2f) }).SourceHash
            && model.SourceHash != new AtmosphereModel(source with { SolarAngularRadiusRadians = .005f }).SourceHash
            && model.SourceHash != new AtmosphereModel(source, new() { ViewSamples = 16, SunSamples = 8 }).SourceHash,
            "Solar direction, energy, display-disc size and quadrature participate in source identity.");

        Reject("atmosphere-reject-direction", () => _ = new AtmosphereModel(source with { SunDirection = Vector3.Zero }));
        Reject("atmosphere-reject-nonunit-sun", () => _ = new AtmosphereModel(source with { SunDirection = Vector3.UnitY * 2f }));
        Reject("atmosphere-reject-nan", () => _ = new AtmosphereModel(source with { SolarIrradiance = new Vector3(float.NaN) }));
        Reject("atmosphere-reject-negative-coefficient", () => _ = new AtmosphereModel(source with { MieScatteringPerMetre = new Vector3(-.0001f) }));
        Reject("atmosphere-reject-radii", () => _ = new AtmosphereModel(source with { AtmosphereRadiusMetres = source.PlanetRadiusMetres }));
        Reject("atmosphere-reject-settings", () => _ = new AtmosphereModel(source, new() { ViewSamples = 24 }));
        Reject("atmosphere-reject-sun-settings", () => _ = new AtmosphereModel(source, new() { SunSamples = 32 }));
        Reject("atmosphere-reject-observer-altitude", () => _ = new AtmosphereModel(source with { ObserverAltitudeMetres = -1f }));
        Reject("atmosphere-reject-ray-altitude", () => _ = model.SampleRayFromAltitude(100_000f, Vector3.UnitY));
        Reject("atmosphere-reject-negative-distance", () => _ = model.SampleRay(Vector3.UnitY, -1f));
        Reject("atmosphere-reject-infinite-distance", () => _ = model.SampleRay(Vector3.UnitY, float.PositiveInfinity));
        Reject("atmosphere-reject-ray-direction", () => _ = model.SampleRay(Vector3.Zero));
        Reject("atmosphere-reject-cube-size", () => _ = model.BakeSkyRadiance(65));
        Reject("atmosphere-reject-phase-cosine", () => _ = AtmosphereModel.MiePhase(1.1f, .8f));
        Reject("atmosphere-reject-phase-asymmetry", () => _ = AtmosphereModel.MiePhase(0f, 1f));
    }
}
