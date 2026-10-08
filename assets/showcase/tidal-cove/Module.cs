using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Public game-side coastal scene with clock-only GPU wave, event and foam updates.</summary>
public sealed class TidalCoveLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveLiveModule(string identity) { scene = new(identity); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Beach");
}

/// <summary>Repeatable low shoreline camera using the same public scene and recipe.</summary>
public sealed class TidalCoveShoreLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveShoreLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Shore); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Shore");
}

/// <summary>Repeatable eye-level offshore camera to inspect geometry rather than a normal-only surface.</summary>
public sealed class TidalCoveOffshoreLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveOffshoreLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Offshore); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Offshore");
}

/// <summary>Separate mean-plane underwater view using the water-excluded Layer Color/Depth pair.</summary>
public sealed class TidalCoveUnderwaterLiveModule : IRenderLiveModule, IRenderLiveParameters
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveUnderwaterLiveModule(string identity)
    { scene = new(identity, underwater: true); pipeline = new(scene, underwater: true); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
}

public sealed class TidalCoveRunupLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveRunupLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Runup); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Runup");
    public void Dispose() { }
}

internal static class TidalCoveSourceInspection
{
    internal static RenderLiveSourceInspection Describe(TidalCoveScene scene, string view)
    {
        var settings = scene.Waves.Settings;
        var statistics = scene.Waves.MeasureSpectrum();
        var sun = scene.Sky.Model.Parameters.SunDirection;
        var clip = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(sun, 0), scene.Camera.ViewProjection);
        var sunUv = new System.Numerics.Vector2(clip.X / clip.W, clip.Y / clip.W) * .5f + new System.Numerics.Vector2(.5f);
        return new(view, new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["sunElevationDegrees"] = Math.Asin(sun.Y) * 180 / Math.PI,
            ["sunPhysicalAngularDiameterDegrees"] = scene.Sky.Model.Parameters.SolarAngularRadiusRadians * 360 / Math.PI,
            ["sunApparentAngularDiameterDegrees"] = scene.SolarDisc.ApparentAngularDiameterDegrees ?? scene.Sky.Model.Parameters.SolarAngularRadiusRadians * 360 / Math.PI,
            ["sunViewU"] = sunUv.X,
            ["sunViewV"] = sunUv.Y,
            ["sunCenterInView"] = clip.W > 0 && sunUv.X is >= 0 and <= 1 && sunUv.Y is >= 0 and <= 1 ? 1 : 0,
            ["sunFlareAngularDiameterDegrees"] = scene.SolarDisc.FlareAngularDiameterDegrees,
            ["sunFlareFalloff"] = scene.SolarDisc.FlareFalloff,
            ["sunFlareMultiplier"] = scene.SolarDisc.FlareMultiplier,
            ["shadowMapSize"] = scene.SunShadow.Size,
            ["shadowInterpolatedPcf"] = scene.SunShadow.Filter == RenderShadowFilter.Interpolated ? 1 : 0,
            ["shadowCoverageWidth"] = scene.ShadowCoverage.X,
            ["shadowCoverageHeight"] = scene.ShadowCoverage.Y,
            ["shadowCoverageDepth"] = scene.ShadowCoverage.Z,
            ["shadowTexelWorldX"] = scene.ShadowCoverage.X / scene.SunShadow.Size,
            ["shadowTexelWorldY"] = scene.ShadowCoverage.Y / scene.SunShadow.Size,
            ["shadowWorldDepthBias"] = TidalCoveScene.ShadowWorldDepthBias,
            ["shadowEnvelopeMaximumAbsClipX"] = scene.ShadowClipMaximum.X,
            ["shadowEnvelopeMaximumAbsClipY"] = scene.ShadowClipMaximum.Y,
            ["shadowEnvelopeMinimumDeviceDepth"] = scene.ShadowClipMinimumDepth,
            ["shadowEnvelopeMaximumDeviceDepth"] = scene.ShadowClipMaximum.Z,
            ["coastalAirEnabled"] = TidalCovePipeline.ReadAirMode() == TidalCoveAirMode.Coastal ? 1 : 0,
            ["physicalAirEnabled"] = TidalCovePipeline.ReadAirMode() == TidalCoveAirMode.Off ? 0 : 1,
            ["coastalMistExtinctionPerMetre"] = TidalCovePipeline.MarineExtinction,
            ["coastalMistScaleHeightMetres"] = TidalCovePipeline.MarineScaleHeight,
            ["coastalMistTopStartMetres"] = TidalCovePipeline.MarineTopStart,
            ["coastalMistTopEndMetres"] = TidalCovePipeline.MarineTopEnd,
            ["coastalMistMaximumDistance"] = TidalCovePipeline.MarineMaxDistance,
            ["physicalAirMaximumDistance"] = TidalCovePipeline.AirMaxDistance,
            ["coastalMistAnisotropy"] = TidalCovePipeline.MarineAnisotropy,
            ["coastalMistAmbientScale"] = TidalCovePipeline.MarineAmbientScale,
            ["airIntegrationSteps"] = TidalCovePipeline.AirSteps,
            ["cloudLayerHeight"] = scene.Cloud.LayerMaximum.Y - scene.Cloud.LayerMinimum.Y,
            ["cloudExtinctionPerMetre"] = scene.Cloud.ExtinctionPerWorldUnit.X,
            ["cloudCoverage"] = scene.Cloud.Coverage,
            ["cloudAnisotropy"] = scene.Cloud.Anisotropy,
            ["cloudViewSteps"] = 32,
            ["cloudReflectionSteps"] = 16,
            ["cloudLightingSunSteps"] = 16,
            ["cloudAmbientRadianceR"] = scene.CloudAmbientRadiance.X,
            ["cloudAmbientRadianceG"] = scene.CloudAmbientRadiance.Y,
            ["cloudAmbientRadianceB"] = scene.CloudAmbientRadiance.Z,
            ["ensembleHeightRms"] = statistics.EnsembleHeightRms,
            ["ensembleSlopeRms"] = statistics.EnsembleSlopeRms,
            ["ensembleCentralDifferenceSlopeRms"] = statistics.EnsembleCentralDifferenceSlopeRms,
            ["fourSigmaHeightEstimate"] = statistics.FourSigmaHeightEstimate,
            ["heightBound"] = statistics.HeightBound,
            ["horizontalDisplacementBound"] = statistics.HorizontalDisplacementBound,
            ["horizontalDisplacementLipschitzBound"] = statistics.HorizontalDisplacementLipschitzBound,
            ["resolution"] = settings.Resolution,
            ["maximumAmplitude"] = settings.MaximumAmplitude,
            ["choppiness"] = settings.Choppiness,
            ["seed"] = settings.Seed,
            ["minimumWavelength"] = settings.MinimumWavelength,
            ["maximumWavelength"] = settings.MaximumWavelength,
            ["fullWaveDepth"] = TidalCoveScene.FullWaveDepth,
            ["signedTerrainKnots"] = scene.Ground.Width * scene.Ground.Height,
            ["signedTerrainMinimum"] = scene.Ground.MinimumHeight,
            ["signedTerrainMaximum"] = scene.Ground.MaximumHeight,
            ["runupGain"] = TidalCovePipeline.Runup.RunupGain,
            ["maximumRunupHeight"] = TidalCovePipeline.Runup.MaximumRunupHeight,
            ["maximumBackwashDepth"] = TidalCovePipeline.Runup.MaximumBackwashDepth,
            ["maximumCoastalFlowSpeed"] = TidalCovePipeline.Runup.MaximumFlowSpeed,
            ["filmTransitionThickness"] = TidalCovePipeline.Film.TransitionThickness,
            ["filmDrySeparation"] = TidalCovePipeline.Film.DrySeparation,
            ["filmCoverageThickness"] = TidalCovePipeline.Film.CoverageThickness,
            ["foamDetailResolution"] = TidalCovePipeline.FoamDetailResolution,
            ["foamDetailSeed"] = TidalCovePipeline.FoamDetailSeed,
            ["foamPatchWorldSize"] = TidalCovePipeline.FoamDetailSettings.PatchWorldSize,
            ["foamBubbleWorldSize"] = TidalCovePipeline.FoamDetailSettings.BubbleWorldSize,
            ["foamFlowPeriodSeconds"] = TidalCovePipeline.FoamDetailSettings.FlowPeriodSeconds,
            ["foamMaximumStretch"] = TidalCovePipeline.FoamDetailSettings.MaximumStretch,
            ["foamCoverageErosion"] = TidalCovePipeline.FoamDetailSettings.CoverageErosion,
            ["foamProductionRate"] = TidalCovePipeline.CoastFoamProduction,
            ["foamDecayRate"] = TidalCovePipeline.CoastFoamDecay,
            ["foamStrength"] = TidalCovePipeline.FoamStrength,
            ["causticStrength"] = TidalCovePipeline.Caustics.Strength,
            ["causticMaximumEnhancement"] = TidalCovePipeline.Caustics.MaximumEnhancement
        }, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scope"] = "CPU phase-ensemble spectrum before depth attenuation, events and drawing-grid interpolation; not a GPU frame or measured crest-to-trough height",
            ["worldUnit"] = "metre",
            ["slopeUnit"] = "dimensionless",
            ["source"] = "TidalCoveScene.Waves; the exact owned quantized FFT coefficients",
            ["waterDiagnostic"] = TidalCovePipeline.ReadDiagnostic().ToString(),
            ["coast"] = "bounded authored swash; common signed triangle terrain and same-frame offshore field; rate=-worldGradient dot authored velocity(1.3,1.8); not exact FFT rate or conserved transport",
            ["opticalFallback"] = "local ground-height / current shading-Normal Snell vertical proxy (IOR1.333, strength .65, floor .08), same-Scene wet sand/Sun/diffuse Sky radiance; no terrain ray intersection or recovered screen occlusion",
            ["q4Optics"] = "same-view water-excluded SSR donor; shading-Normal Snell fallback; bounded offshore FFT Hessian caustics + same Sun geometry shadow, not conserved ray transport",
            ["solarDisc"] = "same atmosphere Sun direction/attenuated HDR irradiance; explicit apparent diameter, normalized limb darkening and pixel-edge filtering; optional artistic flare adds display energy; disk/flare excluded from environment Cube; same-depth geometry/cloud occlusion before Bloom/Tone",
            ["shadowCoverage"] = "one-time complete authored mesh fit plus the exact declared FFT/event/runup/film geometry envelope; static snapped 2048 projection, .5m padding, world-depth bias .025m; main/light-layer/material share one declaration",
            ["shadowFilter"] = scene.SunShadow.Filter.ToString(),
            ["shadowSampling"] = "radius1; Interpolated bilinearly weights comparison outcomes at uv*size-.5 using 16 unique texels; Nearest retains the old integer 3x3 average; outside taps lit; depth itself is not interpolated",
            ["shadowDiagnostic"] = TidalCovePipeline.ShadowDiagnostic ? "same G-buffer WorldPosition visibility, without environment/reflection; Windows Target Bloom/Tone/FXAA still applies, not raw numeric visibility" : "off; run.ps1 -ShadowDiagnostic displays actual GPU visibility through the same Target post",
            ["airMode"] = TidalCovePipeline.ReadAirMode().ToString(),
            ["airTransport"] = "same-view frontmost Depth; same atmosphere physical RGB geometry aerial plus an authored low marine mist layer; one HDR Color pass before existing Temporal/Target post; same Sun and approximate upward diffuse Sky ambient; 8-step finite integration, serial layers, no air transport along reflection/refraction rays; optical/shadow diagnostics bypass air",
            ["cloudTransport"] = "finite world-space 3D density with nine overlapping rounded puffs and three value-noise scales; Beer-Lambert view32/reflection16 integration, common retained16x16x32 to-Sun transmission LUT/sun16; solar single scattering/self shadow plus explicit unoccluded isotropic mean of the same Sky cube; not cloud multiple scattering; static density, no separate Cloud Temporal History",
            ["foamDetail"] = "owned seamless Data texture; current same-frame Coast flow in X/Z, two-phase advection and inverse stretch; mip/explicit world footprint; breakup and bubbles are authored shading, not simulated gas or breaking"
        });
    }
}
