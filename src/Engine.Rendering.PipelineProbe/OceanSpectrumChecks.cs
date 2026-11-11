using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int OceanSpectrumRun()
    {
        var report = new PipelineReport { GpuStatus = "not-requested", Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT" };
        try { OceanSpectrumCpuChecks(); report.Status = "passed"; }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        report.Checks = Checks.ToArray();
        Console.WriteLine(JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        return report.Status == "passed" ? 0 : 1;
    }

    private static void OceanSpectrumCpuChecks()
    {
        static bool Near(double actual, double expected, double tolerance) => double.IsFinite(actual) && Math.Abs(actual - expected) <= tolerance;
        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        void Refuse(string name, string code, Action action)
        {
            try { action(); }
            catch (RenderContractException error) { Check(name, error.Code == code, "expected=" + code + "; actual=" + error.Code); return; }
            Check(name, false, "expected=" + code + "; no refusal");
        }
        var settings = new OceanFftSettings
        {
            Resolution = 64, Size = new(64, 56), Origin = new(0, 0, -12), MaximumAmplitude = 1.2f,
            WindDirection = new(.8f, .3f), WindSpeed = 9, ShortWaveDamping = .12f,
            MinimumWavelength = 2, MaximumWavelength = 24, Seed = 23, Choppiness = .7f
        };
        var legacy = OceanFftAuthoring.Build(settings); var measured = legacy.MeasureSpectrum();
        // Frozen CPU observations from product-v2 Vulkan SHA 4c267cddf61c5d581b679d175d3f7dfa40576f881cd1c5d15d83a9d0422e0dbf.
        // Numerical reference: artifacts/ocean-reference-quality/fft-height-result.json and its independent scripts.
        Check("ocean-spectrum-legacy-product-hashes", legacy.InitialSpectrum.ContentSha256 == "09bb87df45fadceddc992da37f0f1d3ceefd14703631b1885452478108b7fc29"
            && legacy.Shader.Program.IrSha256 == "d2bf47496259cf437f8ee254b7235875e3189ca1e82310d8382383f117747b4d",
            "Legacy Build retains the pre-feature numerical seed bytes and Shader IR; measuring adds no serialized state.");
        var directional = settings with { Size = new(64), WindDirection = Vector2.UnitX, DirectionalSpread = 0 };
        var narrow = OceanFftAuthoring.Build(directional);
        var broad = OceanFftAuthoring.Build(directional with { DirectionalSpread = 1 });
        static double SectorRatio(OceanFftDefinition recipe)
        {
            byte[] data = recipe.InitialSpectrum.Rgba; int n = recipe.Settings.Resolution;
            double along = 0, across = 0;
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                int sx = x < n / 2 ? x : x - n, sy = y < n / 2 ? y : y - n;
                if (sx * sx + sy * sy is < 16 or > 400) continue;
                int i = (y * n + x) * 4;
                double re = (data[i] * 256 + data[i + 1]) - 32767.5;
                double im = (data[i + 2] * 256 + data[i + 3]) - 32767.5;
                double energy = re * re + im * im;
                if (Math.Abs(sx) > 2 * Math.Abs(sy)) along += energy;
                if (Math.Abs(sy) > 2 * Math.Abs(sx)) across += energy;
            }
            return across / along;
        }
        double narrowRatio = SectorRatio(narrow), broadRatio = SectorRatio(broad);
        Check("ocean-spectrum-directional-spread", broadRatio > narrowRatio * 3 && broadRatio > .3
            && broad.InitialSpectrum.ContentSha256 == OceanFftAuthoring.Build(broad.Settings).InitialSpectrum.ContentSha256,
            "Perpendicular/along energy increases and seeded generation is deterministic: narrow=" + Number(narrowRatio) + " broad=" + Number(broadRatio));
        Refuse("ocean-spectrum-directional-spread-negative", "OCEAN_FFT_DOMAIN", () => OceanFftAuthoring.Build(directional with { DirectionalSpread = -.1f }));
        Refuse("ocean-spectrum-directional-spread-nan", "OCEAN_FFT_DOMAIN", () => OceanFftAuthoring.Build(directional with { DirectionalSpread = float.NaN }));
        Refuse("ocean-spectrum-directional-spread-large", "OCEAN_FFT_DOMAIN", () => OceanFftAuthoring.Build(directional with { DirectionalSpread = 1.1f }));
        var composer = new RenderAuthoringComposer(null!, CancellationToken.None);
        var smoothOcean = OceanFftAuthoring.Build(directional with { Choppiness = 0 });
        var dummyField = composer.Resources.StorageBuffer("foam-domain-fixture", new RenderBufferExtent(8,8));
        var temporal = new OceanFftTemporalFieldComposition(smoothOcean, [], dummyField, smoothOcean.Time);
        Refuse("coastal-slope-foam-invalid-range", "COASTAL_FOAM_SLOPE_RANGE",
            () => CoastalWaterPreset.BuildSlopeFoam(composer, temporal, "invalid", .1f, .1f));
        Refuse("coastal-slope-foam-invalid-domain", "COASTAL_FOAM_DOMAIN", () => CoastalWaterPreset.BuildSlopeFoam(
            composer, temporal, "invalid", options: new WaterFoamOptions { Size = new(1) }));
        var badGrid = smoothOcean.Grid with { Size = smoothOcean.Grid.Size * 2 };
        Refuse("coastal-drawing-grid-domain", "COASTAL_GEOMETRY_GRID_DOMAIN", () => CoastalWaterPreset.BuildGeometry(
            composer, smoothOcean, badGrid, "bad-wave", "bad-mesh", "bad-geometry", smoothOcean.Bounds,
            (shader, p) => shader.Graph.DeclareWorldPosition(p),
            (shader, p) => (shader.Graph.Constant(0f), shader.Graph.Constant(Vector2.Zero))));
        var warpBuilder = new RenderShaderBuilder(RenderShaderKind.Compute);
        var warp = CoastalWaterPreset.WarpGrid(warpBuilder, warpBuilder.Graph.Input<ShaderFloat2>("uv"),
            new(.2f,.3f), new(.8f,.85f), new(.3f,.7f), new(.6f,.85f));
        var wg = warpBuilder.Graph;
        Check("coastal-grid-warp-typed", ComputeShaderAuthoring.Generate(warpBuilder.Build("gridWarp",
            wg.Compose(wg.Vector3(wg.Component(warp,0),wg.Component(warp,1),wg.Constant(0f)),wg.Constant(1f))).Program).Success,
            "An authored monotonic UV warp generates an ordinary typed Compute graph.");
        var invalidWarpBuilder = new RenderShaderBuilder(RenderShaderKind.Compute);
        Refuse("coastal-grid-warp-reject-fold", "COASTAL_GRID_WARP_RANGE", () => CoastalWaterPreset.WarpGrid(invalidWarpBuilder,
            invalidWarpBuilder.Graph.Input<ShaderFloat2>("uv"), new(.2f,.3f), new(.1f,.85f), new(.3f,.7f), new(.6f,.85f)));
        Check("ocean-spectrum-independent-moments", Near(measured.EnsembleHeightRms, .04273848680454854, 1e-10)
            && Near(measured.EnsembleSlopeRms, .02643837162462745, 1e-10)
            && Near(measured.EnsembleCentralDifferenceSlopeRms, .02271193006848819, 1e-10),
            "Owned quantized N64 coefficients match the frozen independent CPU moments; heightRms=" + Number(measured.EnsembleHeightRms));
        Check("ocean-spectrum-bounds-are-not-rms", measured.HeightBound == legacy.HeightBound && measured.HeightBound > 20 * measured.EnsembleHeightRms
            && measured.HorizontalDisplacementBound == settings.Choppiness * legacy.HeightBound
            && measured.HorizontalDisplacementLipschitzBound == legacy.HorizontalDisplacementLipschitzBound
            && measured.FourSigmaHeightEstimate == 4 * measured.EnsembleHeightRms,
            "Safety envelope, horizontal bound and phase-ensemble RMS have separate meanings; four-sigma is an estimate, not a measured wave.");
        var shifted = OceanFftAuthoring.Build(settings with { Origin = new(100, 40, -200), GridResolution = 32, Choppiness = 0, TimeScale = 0 }, 12);
        var shiftedMoments = shifted.MeasureSpectrum();
        Check("ocean-spectrum-unattenuated-ensemble", shifted.InitialSpectrum.ContentSha256 == legacy.InitialSpectrum.ContentSha256
            && shiftedMoments.EnsembleHeightRms == measured.EnsembleHeightRms && shiftedMoments.EnsembleSlopeRms == measured.EnsembleSlopeRms
            && shiftedMoments.EnsembleCentralDifferenceSlopeRms == measured.EnsembleCentralDifferenceSlopeRms && shiftedMoments.HorizontalDisplacementBound == 0,
            "Origin, Time, TimeScale, mesh density and Choppiness do not redefine undeformed random-phase ensemble height moments.");
        Check("ocean-spectrum-inspection-pure", legacy.MeasureSpectrum() == measured && legacy.Settings == settings
            && legacy.Shader.Uniforms[legacy.Time.Name][0] == 0 && legacy.WithTime(5).Program == legacy.Shader.Program,
            "Repeated statistics leave the immutable recipe, time values and typed Shader product unchanged.");
        var targets = new[] { .16f, .18f, .20f };
        var resolved = targets.Select(target => OceanFftAuthoring.BuildForHeightRms(settings, target, 1.25f)).ToArray();
        Check("ocean-spectrum-target-rms", resolved.Select((recipe, index) => Near(recipe.MeasureSpectrum().EnsembleHeightRms, targets[index], targets[index] * .00002)).All(ok => ok),
            "Explicit production targets reach .16/.18/.20m phase-ensemble RMS within 0.002%; actual=" + string.Join(',', resolved.Select(r => Number(r.MeasureSpectrum().EnsembleHeightRms))));
        Check("ocean-spectrum-target-keeps-safety", resolved.All(r => r.Settings.MaximumAmplitude is > 1.2f and <= 100
            && r.HeightBound <= r.Settings.MaximumAmplitude && r.Settings.Choppiness == settings.Choppiness
            && r.MeasureSpectrum().HorizontalDisplacementBound == r.Settings.Choppiness * r.HeightBound
            && r.Shader.Uniforms[r.Time.Name][0] == 1.25f),
            "RMS authoring resolves an explicit legal all-time amplitude envelope and preserves Choppiness; it does not silently enforce an inverse-map policy.");
        bool exact = true;
        foreach (var recipe in resolved)
        {
            var reproduced = OceanFftAuthoring.Build(recipe.Settings, 1.25f);
            exact &= reproduced.InitialSpectrum.ContentSha256 == recipe.InitialSpectrum.ContentSha256
                && reproduced.Shader.Program.IrSha256 == recipe.Shader.Program.IrSha256 && reproduced.Bounds == recipe.Bounds
                && reproduced.HeightBound == recipe.HeightBound && reproduced.HorizontalDisplacementLipschitzBound == recipe.HorizontalDisplacementLipschitzBound
                && reproduced.MeasureSpectrum() == recipe.MeasureSpectrum()
                && reproduced.Shader.Uniforms.Count == recipe.Shader.Uniforms.Count
                && recipe.Shader.Uniforms.All(p => reproduced.Shader.Uniforms[p.Key].SequenceEqual(p.Value));
        }
        Check("ocean-spectrum-resolved-legacy-reproduction", exact,
            "Resolved settings rebuild exact seed/IR/uniform/bounds through the old Build; no new schema, recipe state or save limit.");
        var flat = OceanFftAuthoring.BuildForHeightRms(settings, 0); var flatStats = flat.MeasureSpectrum();
        var legacyFlat = OceanFftAuthoring.Build(settings with { MaximumAmplitude = 0 });
        Check("ocean-spectrum-explicit-zero", flatStats.EnsembleHeightRms == 0 && flatStats.EnsembleSlopeRms == 0
            && flatStats.EnsembleCentralDifferenceSlopeRms == 0 && flatStats.HeightBound == 0 && flatStats.HorizontalDisplacementBound == 0
            && flatStats.HorizontalDisplacementLipschitzBound == 0 && flat.InitialSpectrum.ContentSha256 == legacyFlat.InitialSpectrum.ContentSha256
            && flat.Shader.Program.IrSha256 == legacyFlat.Shader.Program.IrSha256,
            "An explicit zero target returns the legacy flat recipe without random residual energy.");
        var emptySettings = settings with { MinimumWavelength = 100, MaximumWavelength = 200 };
        Check("ocean-spectrum-empty-window-moments", OceanFftAuthoring.Build(emptySettings).MeasureSpectrum().EnsembleHeightRms == 0
            && OceanFftAuthoring.BuildForHeightRms(emptySettings, 0).HeightBound == 0,
            "A wavelength window excluding every mode is inspectable as zero; zero target remains explicit and legal.");
        Refuse("ocean-spectrum-empty-positive-refusal", "OCEAN_FFT_RMS_ZERO_SPECTRUM", () => OceanFftAuthoring.BuildForHeightRms(emptySettings, .18f));
        Refuse("ocean-spectrum-nan-target", "OCEAN_FFT_TARGET_RMS", () => OceanFftAuthoring.BuildForHeightRms(settings, float.NaN));
        Refuse("ocean-spectrum-infinite-target", "OCEAN_FFT_TARGET_RMS", () => OceanFftAuthoring.BuildForHeightRms(settings, float.PositiveInfinity));
        Refuse("ocean-spectrum-negative-target", "OCEAN_FFT_TARGET_RMS", () => OceanFftAuthoring.BuildForHeightRms(settings, -.1f));
        Refuse("ocean-spectrum-amplitude-cap-refusal", "OCEAN_FFT_RMS_CAPACITY", () => OceanFftAuthoring.BuildForHeightRms(settings, 100));
        Refuse("ocean-spectrum-settings-still-validated", "OCEAN_FFT_DOMAIN", () => OceanFftAuthoring.BuildForHeightRms(settings with { MaximumAmplitude = float.NaN }, .18f));
        Refuse("ocean-spectrum-time-still-validated", "OCEAN_TIME_DOMAIN", () => OceanFftAuthoring.BuildForHeightRms(settings, .18f, float.PositiveInfinity));
        var large = OceanFftAuthoring.Build(new() { Resolution = 256, GridResolution = 64 }).MeasureSpectrum();
        Check("ocean-spectrum-n256-normalization", double.IsFinite(large.EnsembleHeightRms) && large.EnsembleHeightRms > 0
            && double.IsFinite(large.EnsembleSlopeRms) && large.EnsembleCentralDifferenceSlopeRms is > 0
            && large.EnsembleCentralDifferenceSlopeRms <= large.EnsembleSlopeRms && large.HeightBound <= .4f,
            "N^4 normalization uses double arithmetic and remains finite at the existing N256 ceiling; draw grid is independent.");
    }
}
