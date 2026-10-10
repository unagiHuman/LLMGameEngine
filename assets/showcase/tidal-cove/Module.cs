using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Public game-side coastal scene with clock-only GPU wave, event and foam updates.</summary>
public sealed class TidalCoveLiveModule : IRenderLiveBackgroundModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveLiveModule(string identity) { scene = new(identity); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Beach");
}

/// <summary>Repeatable low shoreline camera using the same public scene and recipe.</summary>
public sealed class TidalCoveShoreLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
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
public sealed class TidalCoveOffshoreLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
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

public sealed class TidalCoveRunupLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveRunupLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Runup); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Runup");
    public void Dispose() { }
}

/// <summary>A calm, higher-Sun study of the same bed, water optics and public shader recipe.</summary>
public sealed class TidalCoveShallowsLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveShallowsLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Shallows); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Shallows");
}

public sealed class TidalCoveCoastSunLiveModule : IRenderLiveModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveCoastSunLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.CoastSun); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "CoastSun");
}

internal static class TidalCoveSourceInspection
{
    internal static RenderLiveSourceInspection Describe(TidalCoveScene scene, string view)
    {
        var settings = scene.Waves.Settings;
        var statistics = scene.Waves.MeasureSpectrum();
        var detail = TidalCovePipeline.MeasureRippleBand(0, 100000);
        var middle = TidalCovePipeline.MeasureRippleBand(.85f, 2);
        var fine = TidalCovePipeline.MeasureRippleBand(0, .85f);
        var film = TidalCovePipeline.FilmFor(scene.ReferenceCoastQuality);
        var foamDetail = scene.ReferenceCoastQuality ? TidalCovePipeline.ReferenceWhitewaterDetail : TidalCovePipeline.FoamDeformationDetail;
        bool geometryDetail = view != "Underwater" && TidalCovePipeline.ReadGeometryDetail() == TidalCoveGeometryDetail.Grid;
        bool localGeometry = geometryDetail && scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod;
        var lodPlacement = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
            ? new CameraHeightfieldLatticeDefinition(TidalCoveScene.WaterGrid, new(-40, -48),
                TidalCovePipeline.ShoreLodMaximumCorner, -32, 32)
            { SnapAnchor = new(-32, -40), CameraOffset = TidalCovePipeline.ShoreLodCameraOffset,
                Tracking = TidalCovePipeline.ReadGeometryTracking(scene.GeometryGrid), Lod = new() }
                .SnapCamera(scene.Camera.Eye)
            : default;
        var coarseCell = TidalCovePipeline.CausticSize / TidalCovePipeline.CausticResolution;
        var nearCell = TidalCovePipeline.NearCausticSize / TidalCovePipeline.CausticResolution;
        var coarseDetail = TidalCovePipeline.MeasureRippleBand(0, 100000,
            TidalCovePipeline.CausticSharpRippleSigma, coarseCell * TidalCovePipeline.RippleCausticNyquistMargin);
        var nearDetail = TidalCovePipeline.MeasureRippleBand(0, 100000,
            nearCell.X / MathF.Sqrt(12), nearCell * TidalCovePipeline.RippleCausticNyquistMargin);
        var sun = scene.Sky.Model.Parameters.SunDirection;
        var zenithRadiance = scene.SkyRadiance.Sample(System.Numerics.Vector3.UnitY);
        var clip = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(sun, 0), scene.Camera.ViewProjection);
        var sunUv = new System.Numerics.Vector2(clip.X / clip.W, clip.Y / clip.W) * .5f + new System.Numerics.Vector2(.5f);
        return new(view, new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["seabedStoneCount"] = scene.SeabedStoneCount,
            ["referenceCoastQuality"] = scene.ReferenceCoastQuality ? 1 : 0,
            ["foamSunSkyLighting"] = TidalCovePipeline.ReadFoamLighting(scene.ReferenceCoastQuality) ? 1 : 0,
            ["waterSunSkyLighting"] = TidalCovePipeline.ReadWaterLighting(scene.ReferenceCoastQuality) ? 1 : 0,
            ["crestMinimumThicknessMetres"] = TidalCovePipeline.CrestMinimumThickness,
            ["crestMaximumThicknessMetres"] = TidalCovePipeline.CrestMaximumThickness,
            ["whitewaterMaximumGeometryLiftMetres"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral ? TidalCovePipeline.ReferenceWhitewaterMaximumHeight : 0,
            ["whitewaterMinimumDepthMetres"] = TidalCovePipeline.ReferenceWhitewaterMinimumDepth,
            ["whitewaterFullDepthMetres"] = TidalCovePipeline.ReferenceWhitewaterFullDepth,
            ["whitewaterLobeModeCount"] = scene.ReferenceCoastQuality
                && (geometryDetail || scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod) ? TidalCovePipeline.ReferenceWhitewaterLobeModes.Length : 0,
            ["whitewaterLobeMinimumWeight"] = TidalCovePipeline.ReferenceWhitewaterLobeMinimum,
            ["whitewaterDetailTextureReads"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadFoamTransport(view == "Underwater") == TidalCoveFoamTransport.Material ? 4 : 2,
            ["foamSkyCavityMinimum"] = TidalCovePipeline.ReferenceFoamSkyCavityMinimum,
            ["foamSunCavityMinimum"] = TidalCovePipeline.ReferenceFoamSunCavityMinimum,
            ["waterPhaseAnisotropy"] = TidalCovePipeline.WaterPhaseAnisotropy,
            ["crestMicrobubbleScatteringPerMetre"] = TidalCovePipeline.CrestMicrobubbleScattering,
            ["coastCrestLagMetres"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral ? .75 : 0,
            ["coastCrestDirectionalSkew"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral ? .25 : 0,
            ["coastFoamDisplayGain"] = scene.ReferenceCoastQuality ? TidalCovePipeline.ReferenceFoamDisplayGain : 1,
            ["coastFoamPatchMetres"] = foamDetail.Detail.PatchWorldSize,
            ["coastFoamBubbleMetres"] = foamDetail.Detail.BubbleWorldSize,
            ["coastFoamFreshPatchMetres"] = scene.ReferenceCoastQuality ? TidalCovePipeline.ReferenceWhitewaterBirthDetail.Detail.PatchWorldSize : foamDetail.Detail.PatchWorldSize,
            ["coastFoamFreshHeightStartMetres"] = TidalCovePipeline.ReferenceFoamFreshHeightStart,
            ["coastFoamFreshHeightFullMetres"] = TidalCovePipeline.ReferenceFoamFreshHeightEnd,
            ["coastFoamFrontMinimumWeight"] = TidalCovePipeline.ReferenceFoamFrontMinimum,
            ["coastFoamTailAgeStartSeconds"] = TidalCovePipeline.ReferenceFoamTailAgeStart,
            ["coastFoamResidualAgeSeconds"] = TidalCovePipeline.ReferenceFoamTailAgeEnd,
            ["coastFoamResidualOpacityWeight"] = TidalCovePipeline.ReferenceFoamResidualOpacity,
            ["coastFoamBackwashSourceWeight"] = scene.ReferenceCoastQuality ? .12 : 1,
            ["foamVisibleRenderedDepthStartMetres"] = TidalCovePipeline.ShoreFoamVisibleDepthStart,
            ["foamVisibleRenderedDepthFullMetres"] = TidalCovePipeline.ShoreFoamVisibleDepthFull,
            ["foamTailContactDepthStartMetres"] = TidalCovePipeline.ShoreFoamTailWetStart,
            ["foamTailContactDepthFullMetres"] = TidalCovePipeline.ShoreFoamTailWetFull,
            ["foamTailMaximumContactDepthFraction"] = TidalCovePipeline.ShoreFoamTailDepthFraction,
            ["coastFoamCrestTiltStart"] = scene.ReferenceCoastQuality ? .008 : .22,
            ["coastFoamCrestTiltFull"] = scene.ReferenceCoastQuality ? .06 : .40,
            ["cameraStatic"] = scene.CameraMotion == TidalCoveCameraMotion.Static ? 1 : 0,
            ["cameraEyeX"] = scene.Camera.Eye.X,
            ["cameraEyeY"] = scene.Camera.Eye.Y,
            ["cameraEyeZ"] = scene.Camera.Eye.Z,
            ["cameraPitchDegrees"] = MathF.Asin(scene.Camera.ViewDirection.Y) * 180f / MathF.PI,
            ["sunElevationDegrees"] = MathF.Asin(sun.Y) * 180f / MathF.PI,
            ["skyAppearanceBlueWeight"] = scene.SkyBlueWeight,
            ["skyAppearanceRadianceGain"] = scene.SkyRadianceGain,
            ["mieScatteringPerMetre"] = scene.Sky.Model.Parameters.MieScatteringPerMetre.X,
            ["mieAbsorptionPerMetre"] = scene.Sky.Model.Parameters.MieAbsorptionPerMetre.X,
            ["multipleScatteringScale"] = scene.Sky.Model.Parameters.MultipleScatteringScale,
            ["groundAlbedoR"] = scene.Sky.Model.Parameters.GroundAlbedo.X,
            ["groundAlbedoG"] = scene.Sky.Model.Parameters.GroundAlbedo.Y,
            ["groundAlbedoB"] = scene.Sky.Model.Parameters.GroundAlbedo.Z,
            ["zenithRadianceR"] = zenithRadiance.X,
            ["zenithRadianceG"] = zenithRadiance.Y,
            ["zenithRadianceB"] = zenithRadiance.Z,
            ["cameraVerticalFovDegrees"] = scene.VerticalFieldOfViewDegrees,
            ["referenceCentreDepthValid"] = scene.ReferenceView == TidalCoveReferenceView.Clearwater ? 1 : 0,
            ["referenceMeanWaterCentreX"] = scene.ReferenceMeanWaterCentre.X,
            ["referenceMeanWaterCentreY"] = scene.ReferenceMeanWaterCentre.Y,
            ["referenceMeanWaterCentreZ"] = scene.ReferenceMeanWaterCentre.Z,
            ["referenceCentreGroundDepth"] = scene.ReferenceCentreGroundDepth,
            ["referenceCentreGroundDepthTarget"] = TidalCoveScene.ReferenceCentreDepthTarget,
            ["fineWaveCount"] = TidalCovePipeline.RippleWaveCount,
            ["fineWaveMaximumHeight"] = TidalCovePipeline.RippleMaximumHeight,
            ["fineWaveMaximumSlope"] = TidalCovePipeline.RippleMaximumSlope,
            ["fineWaveMaximumHeightRate"] = TidalCovePipeline.RippleMaximumHeightRate,
            ["fineWaveEnsembleSlopeVariance"] = TidalCovePipeline.RippleEnsembleSlopeVariance,
            ["fineWaveShortestWavelength"] = TidalCovePipeline.RippleShortestWavelength,
            ["fineWaveLongestWavelength"] = TidalCovePipeline.RippleLongestWavelength,
            ["fineWaveEnsembleHeightRms"] = detail.HeightRms,
            ["fineWaveEnsembleHeightRateRms"] = detail.HeightRateRms,
            ["middleWaveCount"] = middle.Count,
            ["middleWaveEnsembleHeightRms"] = middle.HeightRms,
            ["middleWaveSlopePowerFraction"] = middle.FullSlopeVariance / detail.FullSlopeVariance,
            ["fineBandWaveCount"] = fine.Count,
            ["fineBandEnsembleHeightRms"] = fine.HeightRms,
            ["fineBandSlopePowerFraction"] = fine.FullSlopeVariance / detail.FullSlopeVariance,
            ["fineWaveSlopeCovarianceXX"] = detail.SlopeXX,
            ["fineWaveSlopeCovarianceXZ"] = detail.SlopeXZ,
            ["fineWaveSlopeCovarianceZZ"] = detail.SlopeZZ,
            ["fineWaveCoarseResolvedSlopeVariance"] = coarseDetail.ResolvedSlopeVariance,
            ["fineWaveCoarseLostSlopeVariance"] = coarseDetail.LostSlopeVariance,
            ["fineWaveNearResolvedSlopeVariance"] = nearDetail.ResolvedSlopeVariance,
            ["fineWaveNearLostSlopeVariance"] = nearDetail.LostSlopeVariance,
            ["fineWaveCausticNyquistMargin"] = TidalCovePipeline.RippleCausticNyquistMargin,
            ["fineWavePixel02ResolvedSlopeVariance"] = TidalCovePipeline.MeasureRippleBand(0, 100000, .02f).ResolvedSlopeVariance,
            ["fineWavePixel02LostSlopeVariance"] = TidalCovePipeline.EvaluateRippleLostSlopeVariance(.02f),
            ["fineWaveGeometryHeightApplied"] = geometryDetail ? 1 : 0,
            ["geometryDetailWaveCount"] = localGeometry ? 3 : geometryDetail ? TidalCovePipeline.GeometryRippleCount : 0,
            ["geometryDetailSigma"] = localGeometry ? Math.Max(TidalCovePipeline.LocalGeometryNearCell.X, TidalCovePipeline.LocalGeometryNearCell.Y) / Math.Sqrt(12) : TidalCovePipeline.GeometryRippleSigma,
            ["geometryDetailNyquistMargin"] = TidalCovePipeline.GeometryRippleNyquistMargin,
            ["geometryDetailHeightBound"] = localGeometry ? TidalCovePipeline.LocalGeometryHeightBound : geometryDetail ? TidalCovePipeline.GeometryRippleHeightBound : 0,
            ["geometryDetailSlopeBoundBeforeShore"] = localGeometry ? TidalCovePipeline.LocalGeometrySlopeBound : geometryDetail ? TidalCovePipeline.GeometryRippleSlopeBound : 0,
            ["geometryDetailHeightRateBound"] = localGeometry ? TidalCovePipeline.LocalGeometryRateBound : geometryDetail ? TidalCovePipeline.GeometryRippleHeightRateBound : 0,
            ["localGeometryNearModes"] = localGeometry ? 3 : 0,
            ["localGeometryMiddleModes"] = localGeometry ? 1 : 0,
            ["localGeometryFarModes"] = 0,
            ["solarGlintBridge"] = TidalCovePipeline.GlintBridgeEnabled ? 1 : 0,
            ["fineWaveBridgeModes"] = TidalCovePipeline.GlintBridgeEnabled ? 1 : 0,
            ["solarMicrofacetFresnel"] = scene.MicrofacetSolarReflection ? 1 : 0,
            ["waterIndexOfRefraction"] = TidalCovePipeline.WaterIndexOfRefraction,
            ["fineWaveExposureSeconds"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleExposureSeconds : 0,
            ["fineWaveMinimumFootprint"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleMinimumFootprint : 0,
            ["fineWaveFootprintScale"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleFootprintScale : 1.04,
            ["fineWaveMinimumViewCosine"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleMinimumViewCosine : .13,
            ["fineWaveVarianceRoughnessScale"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleVarianceRoughnessScale : .35,
            ["fineWaveNearRoughness"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleNearRoughness : .105,
            ["fineWaveFarRoughness"] = TidalCovePipeline.ReadFineWaveQuality() != TidalCoveFineWaveQuality.Legacy ? TidalCovePipeline.RippleFarRoughness : .19,
            ["causticUsesCoastClock"] = 1,
            ["causticForwardMapped"] = 1,
            ["causticUsesRenderedGeometry"] = TidalCovePipeline.ReadCausticSurface() == TidalCoveCausticSurface.Rendered ? 1 : 0,
            ["renderedGeometryCellMetresX"] = TidalCoveScene.WaterGrid.Size.X / (TidalCoveScene.WaterGrid.Width - 1),
            ["renderedGeometryCellMetresZ"] = TidalCoveScene.WaterGrid.Size.Y / (TidalCoveScene.WaterGrid.Height - 1),
            ["geometryLodBands"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 3 : 1,
            ["geometryDeclaredInitialLodCornerX"] = lodPlacement.Corner.X,
            ["geometryDeclaredInitialLodCornerZ"] = lodPlacement.Corner.Y,
            ["geometryDeclaredCentralWaterlineNearCore"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                && Math.Abs(-2 - (lodPlacement.Corner.X + 32)) <= TidalCovePipeline.LocalGeometryNearInner.X
                && Math.Abs(3 - (lodPlacement.Corner.Y + 28)) <= TidalCovePipeline.LocalGeometryNearInner.Y ? 1 : 0,
            ["geometryMinimumCellMetresX"] = TidalCovePipeline.GeometryRippleCell.X * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? .5 : 1),
            ["geometryMinimumCellMetresZ"] = TidalCovePipeline.GeometryRippleCell.Y * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? .5 : 1),
            ["geometryMaximumCellMetresX"] = TidalCovePipeline.GeometryRippleCell.X * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 2 : 1),
            ["geometryMaximumCellMetresZ"] = TidalCovePipeline.GeometryRippleCell.Y * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 2 : 1),
            ["geometryLinearFftNyquistMinimumWavelength"] = Math.Max(TidalCovePipeline.GeometryRippleCell.X,
                TidalCovePipeline.GeometryRippleCell.Y) * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 2 : 1) * 2 * TidalCovePipeline.GeometryRippleNyquistMargin,
            ["causticResolution"] = TidalCovePipeline.CausticResolution,
            ["causticWorldSize"] = TidalCovePipeline.CausticSize.X,
            ["causticMaximumSourceDepth"] = scene.ReferenceView == TidalCoveReferenceView.Clearwater ? 2.2 : 1.5,
            ["causticSourceFootprint"] = TidalCovePipeline.ReadCausticQuality() != TidalCoveCausticQuality.Legacy
                ? TidalCovePipeline.CausticSharpRippleSigma : TidalCovePipeline.CausticSize.X / TidalCovePipeline.CausticResolution * .5,
            ["causticSharp"] = TidalCovePipeline.ReadCausticQuality() != TidalCoveCausticQuality.Legacy ? 1 : 0,
            ["causticNearAtlas"] = TidalCovePipeline.ReadCausticQuality() == TidalCoveCausticQuality.Near ? 1 : 0,
            ["causticNearCellSize"] = TidalCovePipeline.NearCausticSize.X/TidalCovePipeline.CausticResolution,
            ["causticNearSigma"] = TidalCovePipeline.NearCausticSize.X/TidalCovePipeline.CausticResolution/Math.Sqrt(12),
            ["causticNearBlendMetres"] = TidalCovePipeline.NearCausticBlendWidthFor(sun,scene.ReferenceView==TidalCoveReferenceView.Clearwater),
            ["waterReflectionTemporal"] = TidalCovePipeline.ReadReflectionTemporal() ? 1 : 0,
            ["causticSharpResolvedWaveCount"] = TidalCovePipeline.CausticSharpRippleWaveCount,
            ["waterFineWaveTemporal"] = TidalCovePipeline.ReadFineWaveTemporal() ? 1 : 0,
            ["waterTemporalNormalFullDistance"] = TidalCovePipeline.FineWaveTemporalNormalOptions.FullConfidenceDistance,
            ["waterTemporalNormalRejectDistance"] = TidalCovePipeline.FineWaveTemporalNormalOptions.RejectionDistance,
            ["waterTemporalPreviousNormalErrorBound"] = TidalCovePipeline.FineWaveTemporalNormalOptions.PreviousNormalErrorBound,
            ["refractionSurfaceMatched"] = TidalCovePipeline.RefractionBoundary == TidalRefractionBoundary.SurfaceMatched ? 1 : 0,
            ["refractionWideFieldEnabled"] = TidalCovePipeline.RefractionBoundary != TidalRefractionBoundary.Legacy ? 1 : 0,
            ["refractionWideFieldWidth"] = TidalCovePipeline.WideSeabedWidth,
            ["refractionWideFieldHeight"] = TidalCovePipeline.WideSeabedHeight,
            ["refractionWideStoneCount"] = TidalCoveScene.SubmergedStones.Count,
            ["seabedLookupResolution"] = TidalCovePipeline.SeabedLookupResolution,
            ["fftButterflyStagesPerPass"] = settings.ButterflyStagesPerPass,
            ["lensReplacesTargetBloom"] = !TidalCovePipeline.ShadowDiagnostic && !TidalCovePipeline.ShoreLayerDiagnostic && TidalCovePipeline.ReadDiagnostic() == WaterSurfaceDiagnosticView.None ? 1 : 0,
            ["lensPsfRequested"] = TidalCovePipeline.PsfLensEnabled ? 1 : 0,
            ["lensPsfEnabled"] = !TidalCovePipeline.ShadowDiagnostic && !TidalCovePipeline.ShoreLayerDiagnostic && TidalCovePipeline.ReadDiagnostic() == WaterSurfaceDiagnosticView.None && TidalCovePipeline.PsfLensEnabled ? 1 : 0,
            ["lensPsfTaps"] = TidalCovePipeline.PsfLensEnabled ? TidalCovePipeline.ReadLensQuality() switch
                { LensPsfQuality.Low => 25, LensPsfQuality.Balanced => 49, _ => 57 } : 0,
            ["waterOpticalTermsReused"] = TidalCovePipeline.ReadReuseOption("TIDAL_OPTICAL_REUSE") ? 1 : 0,
            ["causticGatherCoordinatesReused"] = TidalCovePipeline.ReadReuseOption("TIDAL_GRID_COORDINATE_REUSE") ? 1 : 0,
            ["causticSourceDepthMinimum"] = scene.ReferenceView == TidalCoveReferenceView.Clearwater ? .9 : 0,
            ["causticSourceDepthMaximum"] = scene.ReferenceView == TidalCoveReferenceView.Clearwater ? 2.2 : 1.5,
            ["causticNominalDepth"] = scene.ReferenceView == TidalCoveReferenceView.Clearwater ? 1.55 : .75,
            ["refractionHeightBaked"] = TidalCovePipeline.BakedRefractionHeight ? 1 : 0,
            ["refractionHeightResolution"] = TidalCovePipeline.BakedRefractionHeight ? TidalCovePipeline.BakedSeabedResolution : 0,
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
            ["coastalMistDistanceStartMetres"] = TidalCovePipeline.MarineDistanceStart,
            ["coastalMistDistanceFullMetres"] = TidalCovePipeline.MarineDistanceFull,
            ["coastalMistScaleHeightMetres"] = TidalCovePipeline.MarineScaleHeight,
            ["coastalMistTopStartMetres"] = TidalCovePipeline.MarineTopStart,
            ["coastalMistTopEndMetres"] = TidalCovePipeline.MarineTopEnd,
            ["coastalMistMaximumDistance"] = TidalCovePipeline.MarineMaxDistance,
            ["physicalAirMaximumDistance"] = TidalCovePipeline.AirMaxDistance,
            ["coastalMistAnisotropy"] = TidalCovePipeline.MarineAnisotropy,
            ["coastalMistAmbientScale"] = TidalCovePipeline.MarineAmbientScale,
            ["airIntegrationSteps"] = TidalCovePipeline.AirSteps,
            ["airDownsampleLevel"] = TidalCovePipeline.ReadAirQuality() switch
                { TidalCoveAirQuality.Half => 1, TidalCoveAirQuality.Quarter => 2, _ => 0 },
            ["marineDensityLutWidth"] = TidalCovePipeline.MarineDensityLutWidth,
            ["marineDensityLutBits"] = 16,
            ["cloudLayerHeight"] = scene.Cloud.LayerMaximum.Y - scene.Cloud.LayerMinimum.Y,
            ["cloudExtinctionPerMetre"] = scene.Cloud.ExtinctionPerWorldUnit.X,
            ["cloudCoverage"] = scene.Cloud.Coverage,
            ["cloudAnisotropy"] = scene.Cloud.Anisotropy,
            ["cloudViewSteps"] = scene.CloudViewSteps,
            ["cloudReflectionSteps"] = scene.CloudReflectionSteps,
            ["cloudLightingSunSteps"] = 16,
            ["cloudLightingSmooth"] = scene.SmoothCloudLighting ? 1 : 0,
            ["cloudAmbientRadianceR"] = scene.CloudAmbientRadiance.X,
            ["cloudAmbientRadianceG"] = scene.CloudAmbientRadiance.Y,
            ["cloudAmbientRadianceB"] = scene.CloudAmbientRadiance.Z,
            ["cloudAmbientScale"] = scene.CloudAmbientScale,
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
            ["spectralSurfaceTime"] = TidalCovePipeline.ReadSurfaceTimeModel(view == "Underwater") == TidalCoveSurfaceTimeModel.Spectral ? 1 : 0,
            ["filmTransitionThickness"] = film.TransitionThickness,
            ["filmDrySeparation"] = film.DrySeparation,
            ["filmCoverageThickness"] = film.CoverageThickness,
            ["filmRejectedSurfaceUsesBackground"] = scene.ReferenceCoastQuality ? 1 : 0,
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
            ["foamMaterialTransport"] = TidalCovePipeline.ReadFoamTransport(view == "Underwater") == TidalCoveFoamTransport.Material ? 1 : 0,
            ["foamFieldWidth"] = TidalCovePipeline.ReadFoamTransport(view == "Underwater") == TidalCoveFoamTransport.Material ? 256 : 128,
            ["foamMaximumAgeSeconds"] = 64,
            ["foamMaterialDeformation"] = TidalCovePipeline.ReadFoamDeformation(view == "Underwater") == TidalCoveFoamDeformation.Gradient ? 1 : 0,
            ["foamMinimumDeformationSupport"] = TidalCovePipeline.FoamDeformation.MinimumSupportCoverage,
            ["foamMaximumMaterialGradient"] = TidalCovePipeline.FoamDeformation.MaximumGradient,
            ["foamMaximumMaterialStretch"] = TidalCovePipeline.FoamDeformation.MaximumStretch,
            ["foamSplitStretchStart"] = foamDetail.SplitStretchStart,
            ["foamSplitStretchEnd"] = foamDetail.SplitStretchEnd,
            ["foamSplitAgeStartSeconds"] = foamDetail.SplitAgeStartSeconds,
            ["foamSplitAgeEndSeconds"] = foamDetail.SplitAgeEndSeconds,
            ["foamSplitErosion"] = foamDetail.SplitErosion,
            ["foamMaterialBufferIncrementBytes"] = TidalCovePipeline.ReadFoamTransport(view == "Underwater") == TidalCoveFoamTransport.Material ? 1048576 : 0,
            ["causticStrength"] = TidalCovePipeline.Caustics.Strength,
            ["causticMaximumEnhancement"] = TidalCovePipeline.Caustics.MaximumEnhancement,
            ["sharedWaterShading"] = view == "Underwater" || TidalCovePipeline.ShadowDiagnostic
                || TidalCovePipeline.ReadDiagnostic() == WaterSurfaceDiagnosticView.GeometricFacing ? 0 : 1
        }, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scope"] = "CPU phase-ensemble spectrum before depth attenuation, events and drawing-grid interpolation; not a GPU frame or measured crest-to-trough height",
            ["worldUnit"] = "metre",
            ["cameraMotion"] = scene.CameraMotion.ToString(),
            ["referenceView"] = scene.ReferenceView.ToString(),
            ["lightingPresetRequested"] = scene.LightingPreset.ToString(),
            ["lightingPresetResolved"] = scene.ResolvedLightingPreset,
            ["lightingSource"] = "one physical AtmosphereModel supplies direct Sun and aerial transport; one owned appearance Sky cube supplies visible/reflected Sky, IBL, cloud ambient and seabed environment; ClearDay explicitly grades upward sky chromaticity while preserving luminance before the declared gain; GoldenHour and Clearwater use the ungraded physical cube",
            ["referenceCentreDepth"] = "valid only for ReferenceView Clearwater: the central Camera ray intersects mean-water Y=0; same signed-triangle Ground.Sample at that world X/Z targets 1.6m below mean water; excludes stone top, instantaneous FFT/fine-wave height and Snell ray endpoint; Scene preset reports invalid/zero centre values",
            ["slopeUnit"] = "dimensionless",
            ["source"] = "TidalCoveScene.Waves; the exact owned quantized FFT coefficients",
            ["waterDiagnostic"] = TidalCovePipeline.ReadDiagnostic().ToString(),
            ["shoreLayerDiagnostic"] = TidalCovePipeline.ShoreLayerDiagnostic ? "Layers" : "None",
            ["shoreLayerChannels"] = "R=final Signal foam coverage; G=rendered Film surface coverage; B=Lreflection/(1+Lreflection), where Lreflection includes surface coverage, one-minus-foam and IOR1.333 Fresnel. Same View/clock before Motion aliases Signal. Diagnostic omits Air/Temporal/Lens; displayed channels still pass through target presentation and are not raw tensor measurements.",
            ["foamTailAppearanceCore"] = "Reference Material: replace stored detail input coverage q by [q*(1-S(1.5,8,meanAge))]^2, matching the normalized tail Geometry core before its contact envelope. Existing detail erosion, material coordinates/deformation, residual age opacity and rendered-depth gate remain. History/source/fresh coverage are unchanged; not per-cohort transport or breaking.",
            ["surfaceTimeModel"] = TidalCovePipeline.ReadSurfaceTimeModel(view == "Underwater").ToString(),
            ["foamTransport"] = TidalCovePipeline.ReadFoamTransport(view == "Underwater").ToString(),
            ["foamDeformation"] = TidalCovePipeline.ReadFoamDeformation(view == "Underwater").ToString(),
            ["foamMaterialScope"] = "coverage-premultiplied mean age and birth-plane coordinates; bilinear quotient differential in plane metres, positive determinant and four supported same-clock cells; largest map singular value filters material detail, inverse smallest value opens age-dependent holes; unsupported finite maps explicitly use identity differential/confidence zero; appearance erosion only; no strain History, cohort distribution, physical fracture or conservative finite-volume solver",
            ["coast"] = TidalCovePipeline.ReadSurfaceTimeModel(view == "Underwater") == TidalCoveSurfaceTimeModel.Spectral
                ? "bounded authored swash; same-clock FFT parametric derivative and packet derivative, exact local bilinear cell gradient and positive horizontal-J conversion to fixed-world height rate; same runup/film chain; capped waterline-flow proxy, not water-particle velocity or conserved transport"
                : "explicit Proxy baseline: bounded authored swash; common signed triangle terrain and same-frame offshore field; rate=-worldGradient dot authored velocity(1.3,1.8); excludes packet rate; not exact FFT rate or conserved transport",
            ["opticalFallback"] = "current shading-Normal Snell ray, four bounded corrections against the same static stone top field and exact signed terrain; atlas radiance shares authored stones/sand/Sun/sky; limited heightfield, no overhangs or dynamic offscreen lighting",
            ["refractionHeight"] = TidalCovePipeline.BakedRefractionHeight
                ? "explicit lossy 128-square RG16 height in existing Data atlas; 2x2 mean, bilinear; -8..4m encoding; exact outside domain, smooth .08..24m boundary band; complete immutable asset/point validation before conditional sampling; four fallback ray corrections retained; caustics and radiance gradient use Exact; frozen per Scene"
                : "Exact signed triangle terrain plus existing quantized static stone lift; legacy height reads and atlas bytes; frozen per Scene",
            ["causticSurface"] = TidalCovePipeline.ReadCausticSurface() == TidalCoveCausticSurface.Rendered
                ? "existing current tidal-geometry vertices; undeformed parameter UV; raster triangle Position and normalized interpolated vertex Normal; identity World; choppy/shore/runup/film/events shared; virtual fine waves filtered at displaced world position; no new Buffer/Pass/History"
                : "explicit legacy baseline: independent FFT height patch and gradient; excludes choppy/shore/runup/film/events",
            ["causticFlux"] = "mass=1 per parameter source cell, relative flux proxy; no actual-area/cosine conservation or extra density 1/J; Coarse/Near residual guard remains 1m per axis; current mapping capture supplies actual residual/active records",
            ["q4Optics"] = "same-view water-excluded SSR donor; shading-Normal Snell fallback; 128x128 forward-mapped selected macro surface plus filtered virtual fine-wave caustics on sand and submerged stones; same-frame public Coast G clock, same Sun geometry shadow; bounded forward Snell rays and selected tent/quadratic deposition; filtered heightfield, artistic receiver response, not full conserved transport",
            ["waterShading"] = "air-side Signal ComputePair produces one validated normal/footprint field at the current full-resolution View pixel; reflection and water Color use nearest same-frame samples; one clock update instead of three, explicit FrameTransient and no added Pass/History; receiver Material caustics remain a separate world evaluation; shared field adds 16 bytes per render pixel",
            ["fineWaveQuality"] = TidalCovePipeline.ReadFineWaveQuality().ToString(),
            ["geometryDetail"] = geometryDetail ? "Grid" : "Virtual",
            ["geometryDetailContract"] = localGeometry
                ? "CameraLod Grid: post-film A*G with same accepted corner/clock; nested separable C2 squared-coordinate windows and near/middle Gaussian gains; 3near/1middle/0far modes; full window and shore product-rule gradients; signed P-A*G and original full-P² roughness. Fixed-corner analytic rate excludes placement motion; actual previous vertices supply Motion. Current vertices supply every reader corner; triangle interpolation error remains. FFT4m stays global; no extra Pass/History."
                : "Grid: post-film render-only A*G height with mean-depth smoothstep shore envelope and product-rule gradient; fixed grid Gaussian and axis Nyquist margin; signed shading/caustic residual P-A*G keeps original unmasked target; reflection lost power remains full-P squared, including correlated covariance; raster interpolation introduces measured residual error; previous successful geometry supplies Motion; no extra Pass/Buffer/History; contact/rate/foam remain macro model",
            ["fineWaveTimeQuality"] = "eight deterministic wave vectors and fixed phases; common differentiable height/gradient/Hessian at fixed local footprint; Coherent and Bands fold declared 1/60s symmetric box exposure into the same slope coefficients used by Normal/caustics; spatial and exposure losses enter the bounded reflection lobe; 6mm minimum/1.35 scale pixel footprint; no per-frame randomness or added Pass/History; exact CPU diagnostic height rate at fixed world XZ is not water particle velocity or FFT/Coastal rate; not display shutter measurement or temporal quality certification",
            ["waveBands"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                ? TidalCovePipeline.GlintBridgeEnabled
                    ? "CameraLod Microfacet: common FFT4..24m and one analytic3.2m bridge (4% raw slope power); middle1.17m6%, fine6modes90%, same total/raw covariance. Grid selects3near/1middle with C2 windows and exact product-rule gradients; far0 is window policy although the bridge satisfies far-cell axis Nyquist. Signed P-A*G and full/lost power retained. Eight finite modes, not local FFT2..4m recovery or a continuous spectrum."
                    : "CameraLod: common FFT Height/Rate/event band4..24m; Choppiness0; global cutoff exceeds far-cell Nyquist margin1.25. Grid selects3near/1middle/0far of the existing analytic1.85..065m spectrum using current-corner C2 windows, product-rule gradients and signed residual; Virtual retainsG=0. FFT2..4m local recovery remains work."
                : TidalCovePipeline.ReadFineWaveQuality() == TidalCoveFineWaveQuality.Bands
                ? "FFT 2..24m; Reference selects a shore-normal dominant (.25,1) spectral axis, Legacy (.8,.3); squared directional alignment is not one-way propagation; virtual 1.85,1.17,.74,.47,.30,.19,.12,.065m modes keep the original fixed direction offsets about (.8,.3); middle .85..2m gets 10% and fine <.85m gets 90% of preserved Coherent full slope power; disjoint analytic modes below FFT cutoff; Geometry profile selects resolved height and signed residual Normal; eight finite modes, not continuous JONSWAP/cascade"
                : "explicit baseline: original Legacy/Coherent eight virtual fine waves; no middle .85..2m modes; FFT unchanged",
            ["waveFilterMoments"] = "phase-ensemble, independent modal phase assumption; minimum-inclusive/maximum-exclusive wavelength bands; coefficients, gravity/capillary phase and clock shared by shading/caustics; Gaussian local filter plus Coarse/Near world per-axis Nyquist mask, Bands reserves 1.25 horizontal-deformation margin; parameter/source-cell world remapping is approximate, not arbitrary-J or all-time alias proof; slope covariance and resolved/lost powers inspected separately; caustic lost slope is diagnostic, not extra caustic energy; neither combined FFT/analytic measured RMS nor mesh resolved-height claim",
            ["seabed"] = "53 stones in seven irregular pockets, three reusable eroded meshes/mineral tints, two-scale warped albedo and contact shading; one signed terrain for mesh/coast/optics; Shallows RMS.065 and higher common Sun; static offscreen atlas shares stone top surfaces and bounded solar occlusion",
            ["coastalProduction"] = scene.ReferenceCoastQuality
                ? "Reference: explicit distant-ocean clear-background recipe, smooth asymmetric coastal crest and localized positive-height/tilt/contact foam. Spectral adds a .75m shore-axis parameter lag and .25 directional height skew with matching gradient/fixed-world rate; Proxy keeps the prior profile. Horizontal mapping is unchanged, not one-way propagation, front overturning or a conserved breaking solver. Distant presentation remains separate from near-water Depth/SSR/Motion/caustics/world foam."
                : "Legacy: original finite water domain, hard-capped runup, compression/contact/event foam source and existing sky background.",
            ["foamLighting"] = TidalCovePipeline.ReadFoamLighting(scene.ReferenceCoastQuality)
                ? "SunSky: public FoamRadiance callback shades unpremultiplied foam once with same solar irradiance/geometry Shadow and positive six-axis squared-normal interpolation of same baked diffuse Sky irradiance/pi. No added Cube; existing validated terrain/seabed atlas sampler is reused. Coverage/mass/age/history unchanged; not a full diffuse convolution at each pixel, volume foam, self-shadow or crest transmission."
                : "Legacy: fixed RGB foam is mixed by the existing final optical coverage.",
            ["foamDisplayCoveragePolicy"] = scene.ReferenceCoastQuality
                ? "Reference Material: periodic seeded filled-density R and irregular pores/grain G. Instant screen coverage is gated by current world height above mean (.025-.18m) and shore-facing normal; it is not the stored birth mask or a depth/contact classifier. Dense fresh patch1.4m/bubble.18m; transported patch2.4m/bubble.23m, breakup.94/erosion.86, age erosion.7-5.5s and opacity1-.55 over age.9-4.5s, then union and R(c)=1-(1-c)^1.10. Four atlas reads, same transported mean-age read, no elapsed-clock relocation or added cohort. Signed shoreward flow weights new source .12-1 over0-.9m/s with a thinner shoreline band; production3.2 and decay.55 retained. Geometry shell/Film, mass packing and material coordinates unchanged; not simulated gas, conserved foam volume or physical fracture."
                : "Legacy: unchanged material detail settings and coverage response.",
            ["waterLighting"] = TidalCovePipeline.ReadWaterLighting(scene.ReferenceCoastQuality)
                ? "Public ScatteringRadiance is a same-Sun/positive baked-Sky single-scattering source with RGB albedo (.025,.18,.28), phase g=.35 and geometry Shadow. Existing Beer-Lambert paths and Fresnel remain explicit. TransmissionRadiance uses a local .065-.65m crest slab, capped view/Sun paths3m, water extinction plus neutral microbubble scattering.9/m. Its same support suppresses bulk direct Sun scattering. No underside intersection, cloud-ground Shadow, multiple-scattering or energy-conserving whole-water solve."
                : "Legacy: existing fixed ScatteringColour, no additional crest radiance.",
            ["whitewaterGeometry"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                ? "CameraLod: unchanged birth shell0-.08m/wet.2-.4m and three clocked lobes. Transported tail squares effective coverage/age relief, supported by unlifted contact S(.025,.12)*(1-S(.18,.6))*d/(d+.1); bounded0-.035m and<=.35*contactDepth. Exact spatial product derivative shapes actual normals; shared contact/ground, no extra query. Grid detail and prior-successful Motion retained; no continuous tail rate or physical foam solver."
                : "Reference Spectral birth shell0-.08m/wet.2-.4m retained. Grid tail uses current effective-coverage squared, unlifted-contact shallow band.025-.12/.18-.6m and rational depth cap<=.35*d with product-rule gradient. Frame-local sample-and-hold; successful-vertex Motion records real completed changes. No added Pass/History; not conserved foam volume or overturning.",
            ["foamTailMaximumHeight"] = TidalCovePipeline.ReferenceFoamTailMaximumHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            ["coastalSpray"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadAirMode() == TidalCoveAirMode.Coastal
                ? "eight sparse analytic ellipsoid chords in existing Coastal Air; fixed shoreline supports use current Coast coverage/mean age/completed clock; same opaque Depth and shared Sun/Shadow/Sky. No added Pass/History or retained droplet identity; not crest-ejection particle simulation."
                : "off",
            ["geometryGrid"] = scene.GeometryGrid.ToString(),
            ["geometryDensityLayout"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                ? "One shared-vertex97x97 rectangle, axis cell scales.5/1/2; knots.125/.25/.75/.875; acceptedworld inverse/previous triangle Motion; height-only. Explicit SmoothCell interpolates cornerC1 without independent ring/topology morph. Current-corner local analytic3/1/0 filter; mainFFT4m cutoff global."
                : "Uniform rectangle; original geometry detail and FFT settings retained.",
            ["geometryTracking"] = TidalCovePipeline.ReadGeometryTracking(scene.GeometryGrid).ToString(),
            ["shoreFoamPlacement"] = "CameraLod offset(0,-2), allowed maximum corner(-24,-24) and world maximumZ32 share draw/shadow bounds. Initial central waterline query(-2,3) is CPU SnapCamera placement metadata, not an all-shore or every-frame GPU density proof. CameraHeightfield retains offset(0,-14) and previous bounds.",
            ["foamRenderedDepthPolicy"] = "Reference Material final visible coverage multiplies S(.01,.07,currentRenderedY-exactTerrainY), sharing existing OpticalGround binding/functions. This suppresses thin Film white sheets; it differs from unlifted contact used for Geometry and does not classify birth or solve breaking. No added texture/Native/field.",
            ["geometryGridScope"] = "Fixed retains choppy water. Explicit CameraHeightfield sets choppiness0 and samples the same height/terrain/coast profile on one snapped bounded rectangle; previous successful world correspondence and new-strip rejection replace fixed-index Motion. FFT Repeat, terrain Clamp and foam Clear domains remain fixed. No stitched rings, general LOD or far Depth/Motion certification.",
            ["filmPolicy"] = "Reference: render-only transition.2m, dry separation.002m, radiance coverage.06m; Geometry and Color select the same policy. Legacy retains.03/.025/.025m. Wetness/contact History is unchanged. Selected by a local flat-water interpolation comparison, not an all-time GPU alias or seam-removal proof.",
            ["coastSunCamera"] = "Explicit CoastSun + CoastalDay: elevated wide frame of shoreline, near/far ocean, blue Sky and Sun28deg. ClearDay55deg and high Runup remain separate presets; frustum inclusion alone does not certify cloud-free solar visibility.",
            ["coastalDayCausticDomain"] = "CoastalDay forward-grid projection retains residual cap8 cells; finite source rays fade mass6.8-7.8 cells from nominal footprint and do not deposit beyond7.8. Original coordinate Divide validation remains eager. Other lighting presets keep their prior source policy. This is a bounded projection domain, not flux conservation across excluded rays.",
            ["lensGlare"] = TidalCovePipeline.PsfLensEnabled
                ? "one HDR pass after Temporal; each visible bright pixel supplies a finite normalized RGB polygon-pupil PSF; bright energy redistribution, zero outside image, alpha retained; Low25/radius3, Balanced49/radius5, High57/radius6; no projected Sun-only halo; finite direct convolution, not full-image FFT or reference-wide diffraction/streak"
                : "legacy game-authored HDR pass after Temporal; 9tap bloom plus projected Sun halo/streak; opaque Depth and reused Cloud transmission; behind/offscreen/unmatched donor gives zero halo; artistic approximation, not FFT diffraction",
            ["solarReflection"] = scene.MicrofacetSolarReflection
                ? "Microfacet: near/far direct-Sun GGX uses F(V.H)/F(N.V) before the receiving IncidentRadiance Fresnel. Same shared Normal/IOR1.333; ratio is not saturated. Sky/SSR/cloud scattering/foam unaffected. Finite solar variance floor, exposure/lost slope power and Low25 PSF unchanged; CameraLod Bands shares one3.2m analytic bridge across all readers; not exact finite-disk integration or continuous spectral glints."
                : "Legacy: direct-Sun GGX kernel receives the same macro F(N.V) as incident Sky; original shader expression retained.",
            ["solarDisc"] = "same atmosphere Sun direction/attenuated HDR irradiance; explicit apparent diameter, normalized limb darkening and pixel-edge filtering; optional artistic flare adds display energy; disk/flare excluded from environment Cube; same-depth geometry/cloud occlusion before Bloom/Tone",
            ["shadowCoverage"] = "one-time complete authored mesh fit plus the exact declared FFT/event/runup/film geometry envelope; static snapped 2048 projection, .5m padding, world-depth bias .025m; main/light-layer/material share one declaration",
            ["shadowFilter"] = scene.SunShadow.Filter.ToString(),
            ["shadowSampling"] = "radius1; Interpolated bilinearly weights comparison outcomes at uv*size-.5 using 16 unique texels; Nearest retains the old integer 3x3 average; outside taps lit; depth itself is not interpolated",
            ["shadowDiagnostic"] = TidalCovePipeline.ShadowDiagnostic ? "same G-buffer WorldPosition visibility, without environment/reflection; Windows Target Bloom/Tone/FXAA still applies, not raw numeric visibility" : "off; run.ps1 -ShadowDiagnostic displays actual GPU visibility through the same Target post",
            ["airMode"] = TidalCovePipeline.ReadAirMode().ToString(),
            ["airQuality"] = TidalCovePipeline.ReadAirQuality().ToString(),
            ["airTransport"] = "same-view frontmost Depth; unchanged physical RGB geometry aerial followed by lighter coastal haze; marine extinction .0015/m with camera-relative midpoint distance gate: zero to 20m, smoothstep to full at 60m (from near-plane ray origin), applied during integration to scattering and transmission together; height density LUT excludes distance gate; Direct full-resolution or Half/Quarter ComputePair RGB S/T with depth-aware four-tap reconstruction before existing Temporal/Target post; unmatched surfaces use identity; same Sun/Shadow/upward diffuse Sky ambient; 8 steps per medium; optical/shadow diagnostics bypass air",
            ["airLut"] = "17-altitude solar irradiance knots retained per authored pipeline; Half/Quarter reuse immutable 256x1 Data RG16 packed marine density texture (linear decode), no Camera/Depth/Shadow/time baked into it; complete candidate changes table and consumers together; Direct retains exact analytic density",
            ["cloudAppearance"] = scene.CumulusAppearance ? "Cumulus" : "Legacy",
            ["cloudLightingReconstruction"] = scene.SmoothCloudLighting ? "C1Convex8Tap" : "Linear8Tap",
            ["cloudLightingReconstructionPolicy"] = "Auto selects C1 convex fraction weights only for Cumulus; Linear explicitly keeps the public trilinear reader. Same8 strict taps/knots/resource and invalid-tap propagation; C1 smooths derivative transitions but does not preserve affine fields or add LUT detail. Cumulus weakens high-frequency body erosion inside dense lobes while retaining stronger edge erosion; fixed16/8 still have unresolved undersampling. No cloud Temporal/jitter or extra Pass/History.",
            ["cloudTransport"] = $"finite world-space 3D density with nine connected rounded puffs and three value-noise scales; Beer-Lambert resolved view{scene.CloudViewSteps}/reflection{scene.CloudReflectionSteps}, common retained16x16x32 to-Sun transmission LUT/sun16; solar single scattering/self shadow plus explicit isotropic Sky fill; not cloud multiple scattering; static density, no separate Cloud Temporal History",
            ["cloudCumulusPolicy"] = "Cumulus: fixed original world puffs and orthonormal noise basis, .024/.13/.26 per-metre bands and body erosion. Density shape box stays(-80,16,-180)..(80,56,-20); view/reflection and solar LUT share the tighter union of the same9 ellipsoid supports plus.05m margin. Balanced16/8, explicit VisibleHigh32/8 or High32/16. Same immutable density delegate and Sun; HG anisotropy.68/Sky mean fill*.4. Legacy keeps original box/density/.55/full Sky mean. LUT texel count/Pass/History unchanged; no general alias or multiple-scattering/Temporal certification.",
            ["foamDetail"] = "owned seamless Data texture; current same-frame Coast flow in X/Z, two-phase advection and inverse stretch; mip/explicit world footprint; breakup and bubbles are authored shading, not simulated gas or breaking"
        });
    }
}
