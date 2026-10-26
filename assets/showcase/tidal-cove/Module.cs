using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Public game-side coastal scene with clock-only GPU wave, event and foam updates.</summary>
public sealed class TidalCoveLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveLiveModule(string identity) { scene = new(identity); pipeline = new(scene); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Beach");
}

/// <summary>Repeatable low shoreline camera using the same public scene and recipe.</summary>
public sealed class TidalCoveShoreLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveShoreLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Shore); pipeline = new(scene); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Shore");
}

/// <summary>Repeatable eye-level offshore camera to inspect geometry rather than a normal-only surface.</summary>
public sealed class TidalCoveOffshoreLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveOffshoreLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Offshore); pipeline = new(scene); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public OceanFftSpectrumStatistics InspectWaves() => scene.Waves.MeasureSpectrum();
    public OceanFftSettings InspectWaveSettings() => scene.Waves.Settings;
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Offshore");
}

/// <summary>Separate mean-plane underwater view using the water-excluded Layer Color/Depth pair.</summary>
public sealed class TidalCoveUnderwaterLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveUnderwaterLiveModule(string identity)
    { scene = new(identity, underwater: true); pipeline = new(scene, underwater: true); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
}

public sealed class TidalCoveRunupLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveRunupLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Runup); pipeline = new(scene); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Runup");
    public void Dispose() { }
}

/// <summary>A calm, higher-Sun study of the same bed, water optics and public shader recipe.</summary>
public sealed class TidalCoveShallowsLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public TidalCoveShallowsLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.Shallows); pipeline = new(scene); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
    public RenderLiveSourceInspection InspectSource() => TidalCoveSourceInspection.Describe(scene, "Shallows");
}

public sealed class TidalCoveCoastSunLiveModule : IRenderLiveDeviceBudget, IRenderLiveBackgroundModule, IRenderLiveDeltaModule, IRenderLiveParameters, IRenderLiveSourceInspection, IRenderLiveTargetProfile, IRenderLiveView
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => TidalCovePipeline.SurfaceProfile;
    public RenderBudgetPolicy DeviceBudget => TidalCovePipeline.WhitewaterDeviceBudget;
    public TidalCoveCoastSunLiveModule(string identity)
    { scene = new(identity, view: TidalCoveView.CoastSun); pipeline = new(scene); }
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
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
        var film = TidalCovePipeline.FilmFor(scene.ReferenceCoastQuality, scene.SurfPacket, scene.ContinuousCrest);
        var foamDetail = scene.SurfPacket ? TidalCovePipeline.SurfWhitewaterDetail : scene.ReferenceCoastQuality ? TidalCovePipeline.ReferenceWhitewaterDetail : TidalCovePipeline.FoamDeformationDetail;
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
            ["integratedShoreFoam"] = scene.IntegratedShoreFoam ? 1 : 0,
            ["integratedShoreFoamWidthMetres"] = scene.IntegratedShoreFoam ? 64 : 0,
            ["integratedShoreFoamTiles"] = scene.IntegratedFoamObjectIds.Count,
            ["integratedShoreFoamVerticesPerTile"] = scene.IntegratedShoreFoam ? ShoreFoamIntegrationAuthoring.TemplateVertexCount : 0,
            ["integratedShoreFoamTemplateClock"] = scene.IntegratedShoreFoam ? ShoreFoamIntegrationAuthoring.TemplateClock : 0,
            ["integratedShoreFoamEulerian"] = scene.IntegratedShoreFoam ? 1 : 0,
            ["integratedShoreFoamStateWidth"] = scene.IntegratedShoreFoam ? ShoreFoamIntegrationAuthoring.FieldExtent.Width : 0,
            ["integratedShoreFoamStateHeight"] = scene.IntegratedShoreFoam ? ShoreFoamIntegrationAuthoring.FieldExtent.Height : 0,
            ["integratedShoreFoamAtlasHeight"] = scene.IntegratedShoreFoam ? ShoreFoamIntegrationAuthoring.AtlasExtent.Height : 0,
            ["integratedShoreFoamAdvectedChart"] = scene.IntegratedShoreFoam ? 1 : 0,
            ["seabedStoneCount"] = scene.SeabedStoneCount,
            ["referenceCoastQuality"] = scene.ReferenceCoastQuality ? 1 : 0,
            ["foamSunSkyLighting"] = TidalCovePipeline.ReadFoamLighting(scene.ReferenceCoastQuality) ? 1 : 0,
            ["waterSunSkyLighting"] = TidalCovePipeline.ReadWaterLighting(scene.ReferenceCoastQuality) ? 1 : 0,
            ["crestMinimumThicknessMetres"] = TidalCovePipeline.CrestMinimumThickness,
            ["crestMaximumThicknessMetres"] = TidalCovePipeline.CrestMaximumThickness,
            ["whitewaterMaximumGeometryLiftMetres"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral ? (scene.SurfPacket ? SurfPacketRecipe.RollerHeight : TidalCovePipeline.ReferenceWhitewaterMaximumHeight) : 0,
            ["whitewaterMinimumDepthMetres"] = scene.SurfPacket ? 0 : TidalCovePipeline.ReferenceWhitewaterMinimumDepth,
            ["whitewaterFullDepthMetres"] = scene.SurfPacket ? 0 : TidalCovePipeline.ReferenceWhitewaterFullDepth,
            ["whitewaterLobeModeCount"] = scene.ReferenceCoastQuality
                && (geometryDetail || scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod || scene.ContinuousCrest) ? (scene.SurfPacket ? SurfPacketRecipe.BreakerLobes.Length : TidalCovePipeline.ReferenceWhitewaterLobeModes.Length) : 0,
            ["whitewaterLobeMinimumWeight"] = scene.SurfPacket ? .12f : TidalCovePipeline.ReferenceWhitewaterLobeMinimum,
            ["whitewaterDetailTextureReads"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadFoamTransport(view == "Underwater") == TidalCoveFoamTransport.Material ? 4 : 2,
            ["foamSkyCavityMinimum"] = scene.SurfPacket ? .86f : TidalCovePipeline.ReferenceFoamSkyCavityMinimum,
            ["foamSunCavityMinimum"] = scene.SurfPacket ? .70f : TidalCovePipeline.ReferenceFoamSunCavityMinimum,
            ["waterPhaseAnisotropy"] = TidalCovePipeline.WaterPhaseAnisotropy,
            ["crestMicrobubbleScatteringPerMetre"] = TidalCovePipeline.CrestMicrobubbleScattering,
            ["coastCrestLagMetres"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral ? .75 : 0,
            ["coastCrestDirectionalSkew"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral ? .25 : 0,
            ["coastFoamDisplayGain"] = scene.ReferenceCoastQuality ? TidalCovePipeline.ReferenceFoamDisplayGain : 1,
            ["coastFoamPatchMetres"] = foamDetail.Detail.PatchWorldSize,
            ["coastFoamBubbleMetres"] = foamDetail.Detail.BubbleWorldSize,
            ["coastFoamFreshPatchMetres"] = scene.SurfPacket ? TidalCovePipeline.SurfWhitewaterBirthDetail.Detail.PatchWorldSize : scene.ReferenceCoastQuality ? TidalCovePipeline.ReferenceWhitewaterBirthDetail.Detail.PatchWorldSize : foamDetail.Detail.PatchWorldSize,
            ["coastFoamFreshHeightStartMetres"] = TidalCovePipeline.ReferenceFoamFreshHeightStart,
            ["coastFoamFreshHeightFullMetres"] = TidalCovePipeline.ReferenceFoamFreshHeightEnd,
            ["coastFoamFrontMinimumWeight"] = TidalCovePipeline.ReferenceFoamFrontMinimum,
            ["coastFoamTailAgeStartSeconds"] = TidalCovePipeline.ReferenceFoamTailAgeStart,
            ["coastFoamResidualAgeSeconds"] = TidalCovePipeline.ReferenceFoamTailAgeEnd,
            ["coastFoamResidualOpacityWeight"] = scene.SurfPacket ? .72f : TidalCovePipeline.ReferenceFoamResidualOpacity,
            ["coastFoamBackwashSourceWeight"] = scene.ReferenceCoastQuality ? .12 : 1,
            ["foamVisibleRenderedDepthStartMetres"] = TidalCovePipeline.ShoreFoamVisibleDepthStart,
            ["foamVisibleRenderedDepthFullMetres"] = TidalCovePipeline.ShoreFoamVisibleDepthFull,
            ["foamTailContactDepthStartMetres"] = scene.SurfPacket ? .008f : TidalCovePipeline.ShoreFoamTailWetStart,
            ["foamTailContactDepthFullMetres"] = scene.SurfPacket ? .06f : TidalCovePipeline.ShoreFoamTailWetFull,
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
            ["surfPacketEnabled"] = scene.SurfPacket ? 1 : 0,
            ["breakingCrestEnabled"] = scene.BreakingCrest ? 1 : 0,
            ["breakingCrestSectionCount"] = scene.BreakingCrest ? BreakingCrestRecipe.SectionCount : 0,
            ["breakingCrestFragmentCount"] = scene.BreakingCrest ? BreakingCrestRecipe.FragmentCount : 0,
            ["continuousCrestEnabled"] = scene.ContinuousCrest ? 1 : 0,
            ["continuousCrestMaximumLeanMetres"] = scene.ContinuousCrest ? ContinuousCrestRecipe.MaximumLean : 0,
            ["continuousCrestMaximumLiftMetres"] = scene.ContinuousCrest ? ContinuousCrestRecipe.MaximumLift : 0,
            ["continuousBreakupPatchCount"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.Patches.Length : 0,
            ["continuousBreakupMaximumHeightLoss"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.HeightLoss : 0,
            ["continuousBroadSpillStartSeconds"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.BroadSpillStartSeconds : 0,
            ["continuousBroadSpillEndSeconds"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.BroadSpillEndSeconds : 0,
            ["continuousFoamNormalWrap"] = scene.ContinuousCrest ? TidalCovePipeline.ContinuousFoamNormalWrap : 0,
            ["continuousFoamDirectionalSky"] = scene.ContinuousCrest ? TidalCovePipeline.ContinuousFoamDirectionalSky : 0,
            ["continuousFoamBirthPriority"] = scene.ContinuousCrest ? TidalCovePipeline.ContinuousFoamBirthPriority : 0,
            ["continuousAeratedBodySupport"] = scene.ContinuousCrest ? 1 : 0,
            ["continuousFoamBodyMaskMean"] = scene.ContinuousCrest ? .88f : 0,
            ["continuousImpactForwardFadeStartMetres"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.ImpactForwardFadeStartMetres : 0,
            ["continuousImpactForwardFadeEndMetres"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.ImpactForwardFadeEndMetres : 0,
            ["continuousImpactFadeStartSeconds"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.ImpactFadeStartSeconds : 0,
            ["continuousImpactFadeEndSeconds"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.ImpactFadeEndSeconds : 0,
            ["shoreWashThicknessMetres"] = scene.ContinuousCrest ? ShoreWashRecipe.SheetThickness : 0,
            ["waterlineFoamDepthStartMetres"] = scene.ContinuousCrest ? TidalCovePipeline.WaterlineFoamDepthStart : 0,
            ["waterlineFoamDepthEndMetres"] = scene.ContinuousCrest ? TidalCovePipeline.WaterlineFoamDepthEnd : 0,
            ["waterlineRimMaximumHeightMetres"] = scene.ContinuousCrest ? TidalCovePipeline.WaterlineRimMaximumHeight : 0,
            ["foamCohortGeometryMaximumHeightMetres"] = scene.ContinuousCrest ? TidalCovePipeline.FoamCohortMaximumHeight : 0,
            ["foamCohortGeometryFootprintMetres"] = scene.ContinuousCrest ? 2 * 24f / 112 : 0,
            ["opaqueShoreFoamClumps"] = scene.OpaqueShoreFoamClumps ? 1 : 0,
            ["activeBreakerFoam"] = scene.ActiveBreakerFoam ? 1 : 0,
            ["activeBreakerFoamGroups"] = scene.ActiveBreakerFoam ? BreakerFoamGeometry.GroupCount : 0,
            ["activeBreakerFoamShells"] = scene.ActiveBreakerFoam ? BreakerFoamGeometry.GroupCount * BreakerFoamGeometry.PartsPerGroup : 0,
            ["activeBreakerFoamContactTriangles"] = scene.ActiveBreakerFoam ? BreakerFoamContact.TriangleCount : 0,
            ["activeBreakerFoamVertices"] = scene.ActiveBreakerFoam ? BreakerFoamGeometry.VertexCount : 0,
            ["activeBreakerFoamIndices"] = scene.ActiveBreakerFoam ? BreakerFoamGeometry.IndexCount : 0,
            ["shoreFoamRasterSubmersion"] = scene.OpaqueShoreFoamClumps
                && TidalCovePipeline.RefractionBoundary == TidalRefractionBoundary.SurfaceMatched
                && TidalCovePipeline.ReadFoamSubmersion(true) == TidalFoamSubmersion.Raster ? 1 : 0,
            ["shoreFoamClumpVertices"] = scene.OpaqueShoreFoamClumps ? ShoreFoamClumpRecipe.VertexCount : 0,
            ["shoreFoamClumpIndices"] = scene.OpaqueShoreFoamClumps ? ShoreFoamClumpRecipe.IndexCount : 0,
            ["shoreFoamStrands"] = scene.OpaqueShoreFoamClumps ? ShoreFoamClumpRecipe.StrandCount : 0,
            ["shoreFoamMeshPayloadBytes"] = scene.OpaqueShoreFoamClumps ? ShoreFoamClumpRecipe.VertexCount * 32 + ShoreFoamClumpRecipe.IndexCount * 4 : 0,
            ["shoreFoamDeformationMotion"] = scene.OpaqueShoreFoamClumps&&ShoreFoamClumpRecipe.DeformationMotionEnabled ? 1 : 0,
            ["continuousBreakupGradientXBound"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.GradientXBound : 0,
            ["continuousBreakupHeightRateBound"] = scene.ContinuousCrest ? ContinuousBreakupRecipe.HeightRateBound : 0,
            ["generatedGridWidth"] = scene.GeneratedGrid.Width,
            ["generatedGridHeight"] = scene.GeneratedGrid.Height,
            ["surfPacketHeightBound"] = scene.SurfPacket ? SurfPacketRecipe.HeightBound : 0,
            ["surfPacketBreakerLobeCount"] = scene.SurfPacket ? SurfPacketRecipe.BreakerLobes.Length : 0,
            ["surfPacketRollerHeightBound"] = scene.SurfPacket ? SurfPacketRecipe.RollerHeight : 0,
            ["surfPacketFoamTransportTargetMetresPerSecond"] = scene.SurfPacket ? SurfPacketRecipe.ShorewardSpeed : 0,
            ["surfPacketResidueFilmMetres"] = scene.SurfPacket ? .018f : 0,
            ["surfPacketTailVisibleDepthStartMetres"] = scene.SurfPacket ? .001f : 0,
            ["surfPacketTailVisibleDepthFullMetres"] = scene.SurfPacket ? .012f : 0,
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
            ["renderedGeometryCellMetresX"] = scene.ContinuousCrest ? ContinuousCrestRecipe.NearCell.X : TidalCoveScene.WaterGrid.Size.X / (TidalCoveScene.WaterGrid.Width - 1),
            ["renderedGeometryCellMetresZ"] = scene.ContinuousCrest ? ContinuousCrestRecipe.NearCell.Y : TidalCoveScene.WaterGrid.Size.Y / (TidalCoveScene.WaterGrid.Height - 1),
            ["geometryLodBands"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 3 : 1,
            ["geometryDeclaredInitialLodCornerX"] = lodPlacement.Corner.X,
            ["geometryDeclaredInitialLodCornerZ"] = lodPlacement.Corner.Y,
            ["geometryDeclaredCentralWaterlineNearCore"] = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                && Math.Abs(-2 - (lodPlacement.Corner.X + 32)) <= TidalCovePipeline.LocalGeometryNearInner.X
                && Math.Abs(3 - (lodPlacement.Corner.Y + 28)) <= TidalCovePipeline.LocalGeometryNearInner.Y ? 1 : 0,
            ["geometryMinimumCellMetresX"] = scene.ContinuousCrest ? ContinuousCrestRecipe.NearCell.X : TidalCovePipeline.GeometryRippleCell.X * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? .5 : 1),
            ["geometryMinimumCellMetresZ"] = scene.ContinuousCrest ? ContinuousCrestRecipe.NearCell.Y : TidalCovePipeline.GeometryRippleCell.Y * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? .5 : 1),
            ["geometryMaximumCellMetresX"] = scene.ContinuousCrest ? 23f/16 : TidalCovePipeline.GeometryRippleCell.X * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 2 : 1),
            ["geometryMaximumCellMetresZ"] = scene.ContinuousCrest ? 1f : TidalCovePipeline.GeometryRippleCell.Y * (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? 2 : 1),
            ["geometryLinearFftNyquistMinimumWavelength"] = scene.ContinuousCrest ? 23f/16*2*TidalCovePipeline.GeometryRippleNyquistMargin : Math.Max(TidalCovePipeline.GeometryRippleCell.X,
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
            ["foamDecayRate"] = scene.SurfPacket ? .20f : TidalCovePipeline.CoastFoamDecay,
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
            ["continuousFoamCavity"] = scene.ContinuousCrest
                ? "Active fresh froth uses the same rest triangle and original finite CrestFoam band(-1.05,-.40,.20,.65m), without a second narrower q gate, Fold phase1-2.6s rise/3.3-4.8s fall and same local Collapse/LipLoss.85. Macro R chart holes no longer shape the fresh breaker: bounded fine G porosity.85-1 multiplies a monotonic legacy six-layer optical response 1-(1-support)^6 when ActiveBreakerFoam is Off. ActiveBreakerFoam instead uses the same 9-shell creation domains per group, single density and actual closed foam silhouettes. The same support is exactly zero after the roll. This is optical thickness, not source mass. Stored horizontal tail coverage is faded on steep/returning faces S(N.y,.35,.80); History mass/source and closed foam meshes are unchanged. Foam-only normal wrap1.45, .40 directional Sky and cavity floors .82 Sky/.55 Sun. Actual current coarse body/rim Normal and coverage cavity; world-fixed clock-breathing bubble shading removed to prevent sliding under transported holes. Closed shore foam alone has attached UV fine pore normals. Raised Edge core uses fresh height.6-1.56cm; dense cap1.44-2.22cm and raw Wash .50-.85. Lower skirt retains transported apertures; no new Geometry or transport cohort. Same footprint/Sun/Sky/geometry Shadow/coverage once; water optics are unchanged. This is shading roughness, not independent gas History, resolved bubble geometry or foam self-shadow."
                : "Off: original foam detail and lighting preserved.",
            ["shoreWash"] = scene.ContinuousCrest
                ? "Same curved packet phase3.5→4.3s rise/6.3→7.3s fall; q .7→1.5m rise/3.4→4.6m fall. Existing water height blends with ground+.08m over the finite low shore band, with exact world gradient/time rate. Same actual wet/contact drives front birth and shoreward flow. Same retained coverage also changes sand albedo/roughness after water retreats. Author swash/ground foam appearance, not fluid or detached gas solver."
                : "Off: original coast material and water profile preserved.",
            ["shoreFoamMotion"] = scene.OpaqueShoreFoamClumps&&ShoreFoamClumpRecipe.DeformationMotionEnabled
                ? "Explicit fixed-topology CPU vertex correspondence: owner-completed private positions/indices, prior World, current-triangle perspective interpolation then prior Camera projection. No UV identity or elapsed-clock approximation. CPU/GPU1 single-instance; new RGBA32F attachment per producer; same existing Motion Compute/4History. Cold/reset/topology/incarnation reject correspondence, with normal donor/color/Normal checks retained. Ordinary rigid meshes keep fallback. Previous cache is not saved."
                : TidalCovePipeline.ShoreLayerDiagnostic
                    ? "Source diagnostic: CPU correspondence is off because this candidate intentionally omits Motion/Temporal. Ordinary display preserves deformation Motion."
                    : "Legacy: opaque closed clumps explicitly reject appearance History; no prior deformation Motion.",
            ["shoreFoamSubmersion"] = scene.IntegratedShoreFoam
                ? "IntegratedLab: four explicit Object IDs are excluded from opaque/background G-buffers and composited by a public late Premultiplied Layer against current opaque Depth. Continuous H/rho alpha exposes the actual water/sand HDR. Same Sun/Sky/Shadow lighting; no foam Shadow, OIT or underwater-volume refraction. Foam is drawn after water Temporal because it has no Previous World."
                : scene.OpaqueShoreFoamClumps
                && TidalCovePipeline.RefractionBoundary == TidalRefractionBoundary.SurfaceMatched
                && TidalCovePipeline.ReadFoamSubmersion(true) == TidalFoamSubmersion.Raster
                ? "Same-frame current water/background raster Depth and exact low16/high16 donor ObjectId. Visible foam donors bypass only the additional static-seabed comparison. Existing ray/depth confidence and Beer-Lambert path remain; same-UV foam receives full active-water coverage. Air-side visible intersection, not hidden first-hit, closed-volume inside/outside or deformed underwater exit."
                : "Legacy: static-seabed donor policy and original Film coverage.",
            ["waterlineFoam"] = scene.IntegratedShoreFoam
                ? "IntegratedLab: existing current vertex Field.x is signed pre-Film contact depth; y/z/w retain prior diagnostics. Contact=min(actual rendered water minus ground, interpolated signed depth)>1.5mm. Closed Lab3.8s template follows current water; no Lab ageing or fracture. Legacy white appearance is disabled; old field.x optical readers are inactive."
                : scene.ContinuousCrest
                ? "Continuous microfoam support rim uses the same-frame curved Wash Leading q2.65-4.6m and pre-lift wet/land support; exact gradients add <=3cm fresh relief. Retained thin contact does not receive that tall rim: transported tail relief and closed strand bodies remain separate. Game-private Float4 field v3 x/y/z/w=fresh clump-weighted support/current coarse transported optical rim crown/fresh Wash Leading/current coarse transported body-or-rim support. Y was unused unlifted Film depth in v2; Geometry contact and normal Film depth readers are unchanged. Crown=(1-(1-c)^6)*rimSupport*live*(1-Wash.Leading)^2 from the same raised Geometry; take Max(fineDensity*coarseSupport,Crown*fineApertureGate) before existing birth/depth gates so the same-cohort response stays <=coarseSupport. Fine aperture gate reuses the same optical opening: Lerp(Saturate(4*O),1,unresolvedFootprint). Resolved empty pores break the coarse crown; unresolved footprints keep the original coarse support. No second texture read or new cohort. This brightens raised rims without refilling flat interiors. Fresh rim height=x*.03m. W already includes cohort live coverage and (1-Wash.Leading)^2; it is not ground height. The same raster triangle and active-water Graph.When read W to limit transported optical coverage to the actual coarse shape, with view-filtered fine detail only attenuating it. Edge core uses fresh X .20-.52 (height.6-1.56cm); dense centers require X .48-.74 (height1.44-2.22cm) times fresh Z .50-.85. Lower skirt preserves the same transported apertures. Same atlas/History/Pass counts; Film receives foam once. Unresolved centimetre pores remain material detail, not 2cm Geometry holes or a fluid/gas solver."
                : "Off: original foam and Film composition preserved.",
            ["opaqueShoreFoam"] = scene.OpaqueShoreFoamClumps
                ? $"Lifecycle={ShoreFoamClumpRecipe.ReadLifecycle()}. 256 closed small lobes and 36 rear strands share a fixed-topology CPU mesh and previous-successful deformation Motion. Fresh lobes follow current wash phase. Cohort retains the rear lobes/strands using absolute elapsed and their birth-fixed author ground shelf support, independent of the current wave's sawtooth phase. Maximum retained age {ShoreFoamClumpRecipe.CohortMaximumAgeSeconds}s; components become fully buried before identity reuse. Initial elapsed0 has no invented prior cohort. Age drives transport, shrink, neck separation and disappearance across the7.5s wave seam. Legacy preserves phase-local burial. Birth shelf/3cm author seating is not exact GPU spectral contact; real current water Depth/ObjectId submersion remains. Closed overlapping components are authored shapes, not a merged fluid/gas volume. Same Sun/Sky and geometry Shadow, atlas resources, vertex/index count and Motion contract."
                : "Off: no opaque waterline mesh or grain Material specialization.",
            ["opaqueShoreFoamShape"] = scene.OpaqueShoreFoamClumps
                ? $"{ShoreFoamClumpRecipe.ClusterCount} groups x{ShoreFoamClumpRecipe.LobesPerCluster} fixed lobe IDs across {ShoreFoamClumpRecipe.QualityWidth}m, with12 roots/{ShoreFoamClumpRecipe.StrandCount} closed strips. Cohort selects low leading pads and a rear Y network; Legacy retains unequal high shoulders and original front/rear offsets. Lobe16side/3ring; strand14side/13ring; {ShoreFoamClumpRecipe.VertexCount} vertices/{ShoreFoamClumpRecipe.IndexCount} indices/{ShoreFoamClumpRecipe.VertexCount*32+ShoreFoamClumpRecipe.IndexCount*4} logical bytes. Immutable local UV and component identity. Local grain Normal1.6, roughness.98, emission0; exact-ID public GBuffer lighting uses same Sun/Sky/Shadow and a6cm porous-body approximation, not a BSSRDF or resolved gas volume. C1 footprint fade and local cavity detail remain. Appearance confidence cap.55 with ordinary.56 HistoryWeight gives maximum.308; ordinary IDs preserve their confidence. Birth support is an author ground estimate, separate from current raster submersion. Fixed topology preserves the prior-successful deformation stream; CPU generation/hash/upload cost remains."
                : "Off: no opaque waterline shape specialization.",
            ["cohortShoreNetwork"] = "Cohort-only authored layout:128 low moving-front lobes and128 retained low shells attached to12 asymmetric Y cells using36 existing closed strips. The retained shells follow the selected carrier curve, tangent, pocket backwash, local born/gone/cut and low section instead of separate round pads; original Birth/ID/retirement limit remains. V19 narrow branch widths and aperture placement remain; no broad angular joint or welded fluid volume. Terrain-constrained endpoints and real BirthWashSupport/Raster submersion remain necessary. Fixed19424vertices/113040indices, Mesh payload, Pass/resource/History and deformation Motion remain. Separate Carrier checks describe sampled CPU supports, not visual acceptance or reference quality.",
            ["continuousBreakupContract"] = scene.ContinuousCrest
                ? "Four nonoverlapping along-shore C2 patches begin local collapse, then the remaining packet joins a common C1 spill at phase3.4→5.2s. E=C+(1-C)*B; exact X/rate product derivatives lower both real height and lip. Packet added height is bounded by .1782m after full spill; total FFT/Film height is not that bound. Fresh optical aeration retains its separate declared support. Impact uses the same delayed rise/fade and finite packet width for broad birth, unioned with local patches before the unchanged wet/shallow gate and material History. Broad impact ends5.7s, last local source5.85s, before7.5s seam. Absolute material clock/age/retention remain; not collision, gas foam, self-shadow or conserved breaking dynamics."
                : "Off: original packet and foam source preserved.",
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
            ["shoreLayerDiagnostic"] = TidalCovePipeline.SourceDiagnosticMode.ToString(),
            ["shoreLayerChannels"] = TidalCovePipeline.SourceDiagnosticMode.ToString() is "Fresh" or "Transported" or "Edge"
                ? "R=selected post-gate Fresh/Transported/Edge optical coverage from the same Signal.w; G=raw current geometric Film coverage; B=max(G,R). B is this selected diagnostic blend, not the normal combined coverage or exact-ID Raster override. Fresh is current crest/rest-coordinate detail; Transported is retained mean-cohort detail after birth/leading/depth gates; Edge is the current waterline-rim detail. No extra stored cohort. Compare identical clock/Camera. Diagnostic omits Air/Temporal/Lens; target presentation still grades channels, so use Signal tensor for numerical measurements."
                : "Layers: R=final combined Signal foam coverage; G=raw rendered Film surface coverage; B=Lreflection/(1+Lreflection), where Lreflection includes raw Film coverage, one-minus-foam and IOR1.333 Fresnel. Same View/clock before Motion aliases Signal. Diagnostic omits Air/Temporal/Lens; displayed channels still pass through target presentation and are not raw tensor measurements.",
            ["foamTailAppearanceCore"] = scene.IntegratedShoreFoam ? "IntegratedLab: legacy water/sand white appearance is disabled; shared Lab3.8s real pores and H/rho are seated on current GPU water. Template topology is fixed; Lab ageing/fracture is not integrated." : scene.ContinuousCrest ? "Continuous: e=q*(1-S(1.5,8,meanAge)), coverage=e^2 shared by appearance/Geometry. Both use transported birth coordinates, age.25-3.3s and coverage for B2.6m holes/R.70m bridges; coordinate deformation stretches them without an extra scalar-strain threshold. Optical retained density keeps the actual squared tail coverage rather than promoting raw coverage>=.4 to full white. Its rim=4O(1-O)*(1-(1-c)^6) unions with interior O*lerp(.16,.01,age)*c; unresolved area proxy(.42-.30age)*c. Bright rims retain a thicker optical path while drained flat interiors keep actual density. Coarse geometry opening width.12593 resolves the rim at the existing grid; fine view-filtered opening width remains separate. Stored mass is unchanged. Geometry reads same-clock premultiplied four-cell moments at final folded worldXZ. Exact bilinear cohort quotient/product gradients and C1 convex four-tap atlas interpolation (including6t(1-t) derivatives) shape accompanying water body .004m and rim .008m; closed carrier shells own the visible foam volume and the existing conservative .095m relief Bounds remain. Coarse body-or-rim support already includes live coverage and (1-Wash.Leading)^2, and is published in game-private Float4 field v3 W; Y publishes the current geometric rim crown bounded by that support. Signal uses fine optical density within coarse W support; it no longer Max-promotes coarse Y crown to an independent white population. Y remains the Geometry relief diagnostic. An added same-atlas G read at transported material coordinate .27m supplies S(.62,.78) porous coverage; footprint.015-.060m tends to area.84. Both resolved and unresolved optical tail area retain this filtered grain. The former coarse crown was refilling fine drainage with large white plate outlines. Ground hold=coverage/(coverage+.01)*support; zero support adds no wet-residue lift. Folded-world and pre-fold Wash rest derivatives remain separate through actual parameter tangents. Fixed B mip4/R mip6 and .42857m footprint resolve coarse boundaries; C1 atlas interpolation retains four-tap bounds but does not reproduce affine fields, and cohort gradient/raster triangle limits remain; view-filtered fine detail only attenuates matching optical coverage and does not create 2cm Geometry holes. Normal display retains successful-vertex deformation Motion; source diagnostics omit Motion/Temporal explicitly. CPU closed clump Motion is declared separately by shoreFoamMotion. Empty/cold/Clear is zero, corrupt/epoch mismatch is rejected. No new Pass/History, elapsed-clock texture phase, continuous History rate or physical fracture. Sand shares transported coordinate/age/aperture but uses actual core density for its rim, without the water rim exponent6 optical boost. Sand-only drained opening interiors apply no neutral foam BaseColor/Roughness tint, exposing actual wet-sand material; raised pore rims remain. Water interior density and stored foam are unchanged. Background exact-ID diagnostic identified the large inactive-water gray patches as coast terrain ID2; sand BaseColor/Roughness appearance is separate from water Film. Stored mass and water rim policy remain unchanged." : scene.SurfPacket ? "SurfPacket Material: e=q*(1-S(1.5,8,meanAge)), core=e*(1.8-.8e) shared by current Geometry and appearance. Retained cohort follows ground as a wet residue up to .018m plus .035m core; empty state adds zero. Held wetness=e/(e+.01). Fresh optical coverage=1-(1-CrestFoam)^2; fresh/retained depth gates are separate. Absolute History clock/material coordinates remain; no invented continuous rate." : "Reference Material: replace stored detail input coverage q by [q*(1-S(1.5,8,meanAge))]^2, matching the normalized tail Geometry core before its contact envelope. Existing detail erosion, material coordinates/deformation, residual age opacity and rendered-depth gate remain. History/source/fresh coverage are unchanged; not per-cohort transport or breaking.",
            ["surfaceTimeModel"] = TidalCovePipeline.ReadSurfaceTimeModel(view == "Underwater").ToString(),
            ["foamTransport"] = TidalCovePipeline.ReadFoamTransport(view == "Underwater").ToString(),
            ["foamDeformation"] = TidalCovePipeline.ReadFoamDeformation(view == "Underwater").ToString(),
            ["foamMaterialScope"] = "coverage-premultiplied mean age and birth-plane coordinates; bilinear quotient differential in plane metres, positive determinant and four supported same-clock cells; largest map singular value filters material detail, inverse smallest value opens age-dependent holes; unsupported finite maps explicitly use identity differential/confidence zero; appearance erosion only; no strain History, cohort distribution, physical fracture or conservative finite-volume solver",
            ["foamCompositing"] = scene.ContinuousCrest ? "Independent screen coverage f. Total surface s=f+(1-f)*film preserves the dry float32 lower bound; only the inner Color mixture uses f/s (zero when both are zero), so final foam coefficient is f and water coefficient is film*(1-f). Raw Signal coverage, foam lighting, diagnostics and real raster visibility are unchanged. The declared raster foam donor may require full surface coverage. Rear relief height/gradient use actual squared tail density rather than saturating to full thickness at core .16; support and optical crown remain separate. Film still uses the final raised water depth; this does not recover a pre-lift water surface." : "Legacy: foam coverage within the complete water surface, followed by the existing surface coverage mix.",
            ["wetSandAppearance"] = scene.ContinuousCrest ? "Same persistent wetness and .62 wet albedo gain; wet roughness .50 instead of .32 reduces the exposed sand reflection veil. Continuous-only material adjustment; Film coverage .040 and water Fresnel/radiance remain unchanged. This does not solve raised Film or refracted fallback colour matching." : "Legacy wet colour gain .62 and roughness .32 retained.",
            ["swashFilmAppearance"] = scene.ContinuousCrest ? "Shallow trailing/residual swash optical proxy only: same six C2 packet offsets, width, .7..1.5 rear rise and terrain land start -.12.. .02m. Residual shallow film is not excluded above the active Wash source upper land ceiling .50m. No current-wash expiry or leading-end cutoff. At each phase wrap a .25s C1 blend joins the same shallow mask value to avoid a path-reset flash. Rendered depth .12.. .35m restores the former Film response for deeper water; full shallow trailing mask scales geometric Film to .04. Colour owns a separate tidalSwashFilmPhase updated from the same packet clock; independent fresh foam coverage, raw Signal, Geometry, water Fresnel and same-UV submerged foam s=1 remain. This is not exact pre-relief depth or cohort age. ShoreLayers green is still raw geometric Film, not this optical proxy." : "Legacy Film optical coverage unchanged.",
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
            ["geometryDetailContract"] = scene.ContinuousCrest
                ? "CoastalParametric: fixed 169x193 UV topology; central18x13m cells.16071428x.1015625m; same FFT4..24m and eight virtual fine-wave modes including 3.2m bridge. GeometryDetail Virtual is explicit: no pre-fold G height or post-fold G subtraction; Grid is rejected until surface differential transport is implemented. Foam-tail relief retains its independent Geometry clock. Same-frame surface/ground/clock feed independent C2 shoulder and lip profiles bounded .88m shoreward/.24m lift with exact spatial tangents. Successful prior vertices provide generic Motion; no camera HeightOnly/placement contract."
                : localGeometry
                ? "CameraLod Grid: post-film A*G with same accepted corner/clock; nested separable C2 squared-coordinate windows and near/middle Gaussian gains; 3near/1middle/0far modes; full window and shore product-rule gradients; signed P-A*G and original full-P² roughness. Fixed-corner analytic rate excludes placement motion; actual previous vertices supply Motion. Current vertices supply every reader corner; triangle interpolation error remains. FFT4m stays global; no extra Pass/History."
                : "Grid: post-film render-only A*G height with mean-depth smoothstep shore envelope and product-rule gradient; fixed grid Gaussian and axis Nyquist margin; signed shading/caustic residual P-A*G keeps original unmasked target; reflection lost power remains full-P squared, including correlated covariance; raster interpolation introduces measured residual error; previous successful geometry supplies Motion; no extra Pass/Buffer/History; contact/rate/foam remain macro model",
            ["fineWaveTimeQuality"] = "eight deterministic wave vectors and fixed phases; common differentiable height/gradient/Hessian at fixed local footprint; Coherent and Bands fold declared 1/60s symmetric box exposure into the same slope coefficients used by Normal/caustics; spatial and exposure losses enter the bounded reflection lobe; 6mm minimum/1.35 scale pixel footprint; no per-frame randomness or added Pass/History; exact CPU diagnostic height rate at fixed world XZ is not water particle velocity or FFT/Coastal rate; not display shutter measurement or temporal quality certification",
            ["waveBands"] = scene.ContinuousCrest ? "CoastalParametric: same eight Microfacet bridge modes and FFT4..24m as CameraLod; finite fixed dense rest layout, no camera movement. Fold is render-only; contact/foam source retains unlifted planar-rest macro field, not conserved breaking-wave transport."
                : scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                ? TidalCovePipeline.GlintBridgeEnabled
                    ? "CameraLod Microfacet: common FFT4..24m and one analytic3.2m bridge (4% raw slope power); middle1.17m6%, fine6modes90%, same total/raw covariance. Grid selects3near/1middle with C2 windows and exact product-rule gradients; far0 is window policy although the bridge satisfies far-cell axis Nyquist. Signed P-A*G and full/lost power retained. Eight finite modes, not local FFT2..4m recovery or a continuous spectrum."
                    : "CameraLod: common FFT Height/Rate/event band4..24m; Choppiness0; global cutoff exceeds far-cell Nyquist margin1.25. Grid selects3near/1middle/0far of the existing analytic1.85..065m spectrum using current-corner C2 windows, product-rule gradients and signed residual; Virtual retainsG=0. FFT2..4m local recovery remains work."
                : TidalCovePipeline.ReadFineWaveQuality() == TidalCoveFineWaveQuality.Bands
                ? "FFT 2..24m; Reference selects a shore-normal dominant (.25,1) spectral axis, Legacy (.8,.3); squared directional alignment is not one-way propagation; virtual 1.85,1.17,.74,.47,.30,.19,.12,.065m modes keep the original fixed direction offsets about (.8,.3); middle .85..2m gets 10% and fine <.85m gets 90% of preserved Coherent full slope power; disjoint analytic modes below FFT cutoff; Geometry profile selects resolved height and signed residual Normal; eight finite modes, not continuous JONSWAP/cascade"
                : "explicit baseline: original Legacy/Coherent eight virtual fine waves; no middle .85..2m modes; FFT unchanged",
            ["waveFilterMoments"] = "phase-ensemble, independent modal phase assumption; minimum-inclusive/maximum-exclusive wavelength bands; coefficients, gravity/capillary phase and clock shared by shading/caustics; Gaussian local filter plus Coarse/Near world per-axis Nyquist mask, Bands reserves 1.25 horizontal-deformation margin; parameter/source-cell world remapping is approximate, not arbitrary-J or all-time alias proof; slope covariance and resolved/lost powers inspected separately; caustic lost slope is diagnostic, not extra caustic energy; neither combined FFT/analytic measured RMS nor mesh resolved-height claim",
            ["seabed"] = "53 stones in seven irregular pockets, three reusable eroded meshes/mineral tints, two-scale warped albedo and contact shading; one signed terrain for mesh/coast/optics; Shallows RMS.065 and higher common Sun; static offscreen atlas shares stone top surfaces and bounded solar occlusion",
            ["coastalProduction"] = scene.ContinuousCrest
                ? "Continuous: one public GPU sea mesh replaces segmented rigid whitewater. Same-frame FFT/runup/film/foam-relief before local parametric horizontal fold; fresh foam uses perspective-correct GBuffer SurfaceUv to recover REST, never inverse folded world XZ. Caustic source uses the explicit rest-to-parameter map and current real triangles; Motion uses previous successful real triangles. Bounded authored roll is not a mass-conserving breaker, collision, gas foam or spray simulation."
                : scene.ReferenceCoastQuality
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
            ["whitewaterGeometry"] = scene.IntegratedShoreFoam ? "IntegratedLab CoastalBody: four16m camera-independent templates cover REST X[-32,32]. A narrow irregular supply spine and connected drainage branches share density/thickness; adaptive top and pore walls follow the refined contour. Walls end0.2mm below the actual GPU water/ground seat; the hidden bottom is explicitly open. Smooth transported normals do not include the full contact Jacobian. No second water plane/readback. Fixed template3.8s: no ageing/fracture/Previous World or underwater-volume support. Foam is outside water History and drawn before common Air/Lens." : scene.ContinuousCrest ? "Continuous: same-frame sea vertex stream, one dense fixed-rest parametric mesh, independent C2 shoulder/lip profiles and exact product-rule tangents, bounded .88m lean/.24m lift, smooth phase and wet/lateral support. No detached segmented cap or rigid fragments. Fresh support uses surface UV/rest and the same crest-q, local collapse and roll temporal support. The wide raw aerated band no longer paints the entire face after collapse. Active froth is a dense local lip, with visible-height .23m G detail restricted to .85-1 porosity; macro REST/height R openings are reserved for drained material, not the breaker body. The same fine mask gates dense Edge. Stored planar foam fades on steep faces; actual geometry and liquid normal stay unchanged. Elevated exposed foam uses a conditional C1 world appearance field for its own lighting Normal:65mm cells/14mm amplitude, view-footprint mean filtering, one pure Native and no added resource. Water reflection/refraction do not use this Normal. This is an optical creation-domain fix, not detached gas volume, measured entrainment, spray or a fluid solver. Fine shell G/A pores remain separate. Existing world/view footprint is not an arclength metric or material tracking. Opaque sea folds can overlap; no self-collision, resolved gas volume, physical breakup or spray." : scene.BreakingCrest ? "Breaking: same Curved height field/foam source plus 32 fixed local curl sections and 48 opaque whitewater fragments; CPU phase/path drives forward lean, fall and flattened impact via public instance transforms, stable identities/rigid Motion. Same Sun/Sky/geometry Shadow, full lifecycle AABB in shadow fit. No per-frame mesh synthesis/readback, new Compute/binding/History or fluid solver. Mean-water/packet/ground anchors are not exact GPU spectral contact; fine porous foam/spray and continuous breaking are unfinished." : scene.SurfPacket ? "SurfPacket: six compact C2 bells share curved-front offset and density, .65m wave plus <=.16m whitewater roller, exact world gradient/rate; old crest shell disabled. Retained tail has bounded ground-following residue, exact spatial gradient and previous-successful Motion. Height field, not overturning or physical foam volume." : scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                ? "CameraLod: unchanged birth shell0-.08m/wet.2-.4m and three clocked lobes. Transported tail squares effective coverage/age relief, supported by unlifted contact S(.025,.12)*(1-S(.18,.6))*d/(d+.1); bounded0-.035m and<=.35*contactDepth. Exact spatial product derivative shapes actual normals; shared contact/ground, no extra query. Grid detail and prior-successful Motion retained; no continuous tail rate or physical foam solver."
                : "Reference Spectral birth shell0-.08m/wet.2-.4m retained. Grid tail uses current effective-coverage squared, unlifted-contact shallow band.025-.12/.18-.6m and rational depth cap<=.35*d with product-rule gradient. Frame-local sample-and-hold; successful-vertex Motion records real completed changes. No added Pass/History; not conserved foam volume or overturning.",
            ["foamTailMaximumHeight"] = TidalCovePipeline.ReferenceFoamTailMaximumHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            ["coastalSpray"] = scene.ReferenceCoastQuality && TidalCovePipeline.ReadAirMode() == TidalCoveAirMode.Coastal
                ? "eight sparse analytic ellipsoid chords in existing Coastal Air; fixed shoreline supports use current Coast coverage/mean age/completed clock; same opaque Depth and shared Sun/Shadow/Sky. No added Pass/History or retained droplet identity; not crest-ejection particle simulation."
                : "off",
            ["geometryGrid"] = scene.GeometryGrid.ToString(),
            ["geometryDensityLayout"] = scene.ContinuousCrest ? "Fixed rest knots X(-32,-12,6,32), Z(-40,-8,5,16), UV(0,1/6,5/6,1). Central112x128 cells .16071428x.1015625m; outer X28 each, Z32 each. One continuous topology; no camera placement."
                : scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod
                ? "One shared-vertex97x97 rectangle, axis cell scales.5/1/2; knots.125/.25/.75/.875; acceptedworld inverse/previous triangle Motion; height-only. Explicit SmoothCell interpolates cornerC1 without independent ring/topology morph. Current-corner local analytic3/1/0 filter; mainFFT4m cutoff global."
                : "Uniform rectangle; original geometry detail and FFT settings retained.",
            ["geometryTracking"] = scene.ContinuousCrest ? "FixedRest" : TidalCovePipeline.ReadGeometryTracking(scene.GeometryGrid).ToString(),
            ["shoreFoamPlacement"] = "CameraLod offset(0,-2), allowed maximum corner(-24,-24) and world maximumZ32 share draw/shadow bounds. Initial central waterline query(-2,3) is CPU SnapCamera placement metadata, not an all-shore or every-frame GPU density proof. CameraHeightfield retains offset(0,-14) and previous bounds.",
            ["foamRenderedDepthPolicy"] = "Reference Material final visible coverage multiplies S(.01,.07,currentRenderedY-exactTerrainY), sharing existing OpticalGround binding/functions. This suppresses thin Film white sheets; it differs from unlifted contact used for Geometry and does not classify birth or solve breaking. No added texture/Native/field.",
            ["geometryGridScope"] = scene.ContinuousCrest ? "CoastalParametric replaces the existing producer/Motion on one identity sea object. Generic fixed UV/topology guard retained; HeightOnly is not used or weakened. Same FFT/terrain/world Coast domains; local fold affects drawn sea, not unlifted planar contact/transport solver. No camera-following LOD, fluid solver or far-water certification."
                : "Fixed retains choppy water. Explicit CameraHeightfield sets choppiness0 and samples the same height/terrain/coast profile on one snapped bounded rectangle; previous successful world correspondence and new-strip rejection replace fixed-index Motion. FFT Repeat, terrain Clamp and foam Clear domains remain fixed. No stitched rings, general LOD or far Depth/Motion certification.",
            ["filmPolicy"] = scene.SurfPacket ? "SurfPacket: shared Reference transition.2m/dry separation.002m, radiance coverage.015m, fresh depth.01-.07m and retained depth.001-.012m. Retained ground-following wet foam can remain after current contact recedes; no dry sand Material override." : "Reference: render-only transition.2m, dry separation.002m, radiance coverage.06m; Geometry and Color select the same policy. Legacy retains.03/.025/.025m. Wetness/contact History is unchanged. Selected by a local flat-water interpolation comparison, not an all-time GPU alias or seam-removal proof.",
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
            ["foamDetail"] = scene.ContinuousCrest ? "Existing128 RGBA Data atlas: G grain/A fine cap bits retained at every mip. R contains unequal broad drainage masses; B contains four unequal connected curved openings with sparse off-grid small pores. Static level set age growth and area mips retain the existing channel meanings. Both optical and Geometry declarations use the same selected owned texture; coarse B mip4/R mip6 retain actual contrast. Legacy uses the original payload. Public typed C# aperture/bridge construction on transported mean-age coordinates, three tail taps and approximate unresolved area response. Fresh fill uses actual vertex-field Wash support; wet sand shares tail aperture. No new texture resource, Native limit, Pass, History or simulated fracture." : scene.SurfPacket ? "Owned Data atlas at transported absolute material coordinates; current breakup/age/cohort density and differential filtering, fresh 1m patch versus retained1.5m patch. No periodic texture relocation or simulated gas/fracture." : "owned seamless Data texture; current same-frame Coast flow in X/Z, two-phase advection and inverse stretch; mip/explicit world footprint; breakup and bubbles are authored shading, not simulated gas or breaking"
        });
    }
}
