using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

internal enum TidalCoveView { Beach, Shore, Offshore, Runup, Shallows, CoastSun }
internal enum TidalCoveCameraMotion { Static, Moving, DistanceReview }
internal enum TidalCoveReferenceView { Scene, Clearwater }
internal enum TidalCoveLightingPreset { ClearDay, GoldenHour, CoastalDay }
internal enum TidalCoveGeometryGrid { Fixed, CameraHeightfield, CameraLod, CoastalParametric }

/// <summary>A bounded coastal set, authored through the public Scene contracts.</summary>
internal sealed class TidalCoveScene
{
    // One immutable authoring description feeds both instances and offscreen optical lookup.
    // Rendering owns these values; they are not physics collision or simulation state.
    internal sealed record SeabedStone(string Id, int Variant, string MaterialId, Vector3 Scale,
        Vector3 Rotation, Vector3 Position, Vector3 BaseColor, float Roughness)
    {
        internal Matrix4x4 World => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationX(Rotation.X)
            * Matrix4x4.CreateRotationY(Rotation.Y) * Matrix4x4.CreateRotationZ(Rotation.Z)
            * Matrix4x4.CreateTranslation(Position);
    }
    internal static readonly Vector3 SandBaseColor = new(.76f, .69f, .51f);
    internal static IReadOnlyList<SeabedStone> SeabedStones { get; } = Array.AsReadOnly(CreateSeabedStones());
    internal static IReadOnlyList<SeabedStone> SubmergedStones { get; } = Array.AsReadOnly(CreateSubmergedStones());
    internal const string WaterMesh = "tidal-water";
    internal static readonly Vector2 WaterSize = new(64, 56);
    internal static readonly Vector3 WaterOrigin = new(0, 0, -12);
    internal static readonly OceanGridDefinition WaterGrid = new(97, 97, WaterSize, WaterOrigin);
    internal OceanGridDefinition GeneratedGrid => ContinuousCrest ? ContinuousCrestRecipe.Grid : WaterGrid;
    // A visual shore taper; this does not solve shoaling, transport or dry-land run-up.
    internal const float FullWaveDepth = .8f;
    private readonly RenderSceneBuilder builder = new();
    private readonly string identity, assetHash;
    private readonly bool underwater;
    private readonly TidalCoveView view;
    private readonly Matrix4x4 projection;
    private readonly Vector3 referenceEye;
    private uint nextObject = 2;
    internal TidalCoveCameraMotion CameraMotion { get; }
    internal TidalCoveReferenceView ReferenceView { get; }
    internal TidalCoveLightingPreset LightingPreset { get; }
    internal bool ReferenceCoastQuality { get; }
    internal bool SurfPacket { get; }
    internal bool BreakingCrest { get; }
    internal bool ContinuousCrest { get; }
    internal bool IntegratedShoreFoam { get; }
    internal List<uint> IntegratedFoamObjectIds { get; } = [];
    internal bool OpaqueShoreFoamClumps { get; }
    internal uint ShoreFoamObjectId { get; private set; }
    internal bool ActiveBreakerFoam { get; }
    internal uint BreakerFoamObjectId { get; private set; }
    internal uint CoastalFoamSheetObjectId { get; private set; }
    internal TidalCoveGeometryGrid GeometryGrid { get; }
    internal static bool ReadReferenceCoastQuality(bool underwater = false)
    {
        bool reference = System.Environment.GetEnvironmentVariable("TIDAL_COAST_QUALITY") switch
        {
            null or "" or "Reference" => true,
            "Legacy" => false,
            _ => throw new InvalidOperationException("TIDAL_COAST_QUALITY: Expected Reference or Legacy.")
        };
        return reference && !underwater;
    }
    internal string ResolvedLightingPreset => ReferenceView == TidalCoveReferenceView.Clearwater
        ? "ClearwaterReference" : LightingPreset.ToString();
    internal float VerticalFieldOfViewDegrees { get; private set; }
    internal const float ReferenceCentreDepthTarget = 1.6f;
    internal Vector3 ReferenceMeanWaterCentre { get; }
    internal float ReferenceCentreGroundDepth { get; }
    internal ForwardCamera Camera { get; private set; }
    private ForwardCamera? previewCamera;
    private readonly bool closeShoreView;
    private readonly bool breakerShoreView;
    private readonly string shoreView;
    internal ForwardCamera ViewCamera => previewCamera ?? Camera;
    internal void SetViewCamera(ForwardCamera camera) { camera.Validate(); previewCamera = camera; }
    internal RenderLighting Lighting { get; }
    internal RenderDirectionalShadow SunShadow { get; }
    internal Vector3 ShadowCoverage { get; private set; }
    internal Vector3 ShadowClipMaximum { get; private set; }
    internal float ShadowClipMinimumDepth { get; private set; }
    internal const float ShadowWorldDepthBias = .025f;
    internal static RenderShadowFilter ReadShadowFilter()
    {
        string? value = System.Environment.GetEnvironmentVariable("TIDAL_SHADOW_FILTER");
        if (string.IsNullOrWhiteSpace(value)) return RenderShadowFilter.Interpolated;
        return value switch
        {
            "Nearest" => RenderShadowFilter.Nearest,
            "Interpolated" => RenderShadowFilter.Interpolated,
            _ => throw new InvalidOperationException("TIDAL_SHADOW_FILTER: Expected Nearest or Interpolated.")
        };
    }
    internal AtmosphereSky Sky { get; }
    // One explicitly art-directed HDR cube is shared by display and environment lighting.
    // The physical model still supplies white direct sunlight and atmospheric path transport.
    internal TextureCubeAsset SkyRadiance { get; }
    internal float SkyBlueWeight { get; }
    internal float SkyRadianceGain { get; }
    // Apparent size is an explicit display choice; the atmosphere and all lighting keep one Sun source.
    internal AtmosphereSolarDiscSettings SolarDisc { get; } = new()
    { ApparentAngularDiameterDegrees = 1.2f, LimbDarkening = .6f, PixelEdgeFiltering = true,
        FlareAngularDiameterDegrees = 10f, FlareFalloff = 4f, FlareMultiplier = 0f };
    internal EnvironmentLighting Environment { get; }
    internal WorldBathymetry Bathymetry { get; }
    internal WorldTerrainHeight Ground { get; }
    private Texture2DAsset? seabedLookup;
    internal Texture2DAsset SeabedLookup => seabedLookup ??= TidalCovePipeline.BakeSeabedLookup(this);
    internal OceanFftDefinition Waves { get; }
    internal VolumetricCloudParameters Cloud { get; }
    internal Vector3 CloudAmbientRadiance { get; }
    internal bool CumulusAppearance { get; }
    internal bool SmoothCloudLighting { get; }
    internal bool MicrofacetSolarReflection { get; }
    internal static bool ReadMicrofacetSolarReflection(bool reference, bool underwater = false) =>
        System.Environment.GetEnvironmentVariable("TIDAL_SOLAR_REFLECTION") switch
        {
            null or "" or "Auto" => reference && !underwater,
            "Legacy" => false,
            "Microfacet" when !underwater => true,
            "Microfacet" => throw new InvalidOperationException("TIDAL_SOLAR_REFLECTION: Microfacet requires Surface mode."),
            _ => throw new InvalidOperationException("TIDAL_SOLAR_REFLECTION: Expected Auto, Legacy or Microfacet.")
        };
    internal float CloudAmbientScale => CumulusAppearance ? .4f : 1f;
    internal int CloudViewSteps { get; }
    internal int CloudReflectionSteps { get; }
    internal int SeabedStoneCount { get; private set; }

    internal TidalCoveScene(string identity, bool underwater = false, TidalCoveView view = TidalCoveView.Beach)
    {
        this.identity = identity;
        this.underwater = underwater;
        this.view = view;
        shoreView = System.Environment.GetEnvironmentVariable("TIDAL_SHORE_VIEW") ?? "Scene";
        closeShoreView = System.Environment.GetEnvironmentVariable("TIDAL_SHORE_VIEW") switch
        {
            null or "" or "Scene" or "Breaker" or "Overview" or "Left" or "Right" => false,
            "Close" when !underwater && view == TidalCoveView.CoastSun => true,
            "Close" => throw new InvalidOperationException("TIDAL_SHORE_VIEW: Close requires Surface CoastSun."),
            _ => throw new InvalidOperationException("TIDAL_SHORE_VIEW: Expected Scene, Close, Breaker, Overview, Left or Right.")
        };
        breakerShoreView=System.Environment.GetEnvironmentVariable("TIDAL_SHORE_VIEW")=="Breaker";
        if(breakerShoreView&&(underwater||view!=TidalCoveView.CoastSun))
            throw new InvalidOperationException("TIDAL_SHORE_VIEW: Breaker requires Surface CoastSun.");
        ReferenceCoastQuality = ReadReferenceCoastQuality(underwater);
        SurfPacket = System.Environment.GetEnvironmentVariable("TIDAL_SURF_PACKET") switch
        {
            null or "" or "Off" => false,
            "Curved" or "Breaking" or "Continuous" when !underwater && ReferenceCoastQuality => true,
            "Curved" or "Breaking" or "Continuous" => throw new InvalidOperationException("TIDAL_SURF_PACKET: Surf packets require Reference Surface mode."),
            _ => throw new InvalidOperationException("TIDAL_SURF_PACKET: Expected Off, Curved, Breaking or Continuous.")
        };
        BreakingCrest = System.Environment.GetEnvironmentVariable("TIDAL_SURF_PACKET") == "Breaking";
        ContinuousCrest = System.Environment.GetEnvironmentVariable("TIDAL_SURF_PACKET") == "Continuous";
        IntegratedShoreFoam = System.Environment.GetEnvironmentVariable("TIDAL_SHORE_FOAM_INTEGRATION") switch
        {
            null or "" or "Auto" => ContinuousCrest && !underwater && view == TidalCoveView.CoastSun,
            "0" or "Off" => false,
            "1" or "On" when ContinuousCrest && !underwater && view == TidalCoveView.CoastSun => true,
            _ => throw new InvalidOperationException("TIDAL_SHORE_FOAM_INTEGRATION: On requires Surface CoastSun with Continuous geometry.")
        };
        ActiveBreakerFoam = System.Environment.GetEnvironmentVariable("TIDAL_BREAKER_FOAM") switch
        {
            null or "" or "Auto" => ContinuousCrest && !underwater,
            "Off" => false,
            "On" when ContinuousCrest && !underwater => true,
            _ => throw new InvalidOperationException("TIDAL_BREAKER_FOAM: Expected Auto, Off, or On with Continuous Surface mode.")
        };
        OpaqueShoreFoamClumps = System.Environment.GetEnvironmentVariable("TIDAL_WATERLINE_CLUMPS") switch
        {
            // The current density layer replaces the former CPU wash body.
            // Drawing both made the old flat foam hide changes to the new
            // surface. Explicit On remains available for a deliberate comparison.
            null or "" or "Auto" => ContinuousCrest && !underwater
                && !(ActiveBreakerFoam&&TidalCovePipeline.FoamLayerEnabled),
            "Off" => false,
            "On" when ContinuousCrest && !underwater => true,
            "On" => throw new InvalidOperationException("TIDAL_WATERLINE_CLUMPS: On requires Continuous Surface mode."),
            _ => throw new InvalidOperationException("TIDAL_WATERLINE_CLUMPS: Expected Auto, Off or On.")
        };
        // The developed Lab geometry replaces these two older white populations.
        // Keep Coast wetness/flow, but never draw both foam bodies over each other.
        if (IntegratedShoreFoam) { ActiveBreakerFoam = false; OpaqueShoreFoamClumps = false; }
        MicrofacetSolarReflection = ReadMicrofacetSolarReflection(ReferenceCoastQuality, underwater);
        CumulusAppearance = System.Environment.GetEnvironmentVariable("TIDAL_CLOUD_APPEARANCE") switch
        {
            null or "" or "Auto" => ReferenceCoastQuality,
            "Legacy" => false, "Cumulus" => true,
            _ => throw new InvalidOperationException("TIDAL_CLOUD_APPEARANCE: Expected Auto, Legacy or Cumulus.")
        };
        SmoothCloudLighting = System.Environment.GetEnvironmentVariable("TIDAL_CLOUD_RECONSTRUCTION") switch
        {
            null or "" or "Auto" => CumulusAppearance,
            "Linear" => false, "Smooth" => true,
            _ => throw new InvalidOperationException("TIDAL_CLOUD_RECONSTRUCTION: Expected Auto, Linear or Smooth.")
        };
        GeometryGrid = System.Environment.GetEnvironmentVariable("TIDAL_GEOMETRY_GRID") switch
        {
            null or "" or "Fixed" => TidalCoveGeometryGrid.Fixed,
            "CameraHeightfield" when !underwater && ReferenceCoastQuality => TidalCoveGeometryGrid.CameraHeightfield,
            "CameraHeightfield" => throw new InvalidOperationException("TIDAL_GEOMETRY_GRID: CameraHeightfield requires Reference Surface mode."),
            "CameraLod" when !underwater && ReferenceCoastQuality => TidalCoveGeometryGrid.CameraLod,
            "CameraLod" => throw new InvalidOperationException("TIDAL_GEOMETRY_GRID: CameraLod requires Reference Surface mode."),
            "CoastalParametric" when ContinuousCrest => TidalCoveGeometryGrid.CoastalParametric,
            "CoastalParametric" => throw new InvalidOperationException("TIDAL_GEOMETRY_GRID: CoastalParametric requires Continuous surf packet."),
            _ => throw new InvalidOperationException("TIDAL_GEOMETRY_GRID: Expected Fixed, CameraHeightfield, CameraLod or CoastalParametric.")
        };
        if (ContinuousCrest && GeometryGrid != TidalCoveGeometryGrid.CoastalParametric)
            throw new InvalidOperationException("TIDAL_SURF_PACKET: Continuous requires CoastalParametric geometry.");
        CameraMotion = System.Environment.GetEnvironmentVariable("TIDAL_CAMERA_MOTION") switch
        {
            null or "" or "Moving" => TidalCoveCameraMotion.Moving,
            "Static" => TidalCoveCameraMotion.Static,
            "DistanceReview" when !underwater && view == TidalCoveView.CoastSun => TidalCoveCameraMotion.DistanceReview,
            _ => throw new InvalidOperationException("TIDAL_CAMERA_MOTION: Expected Static, Moving or Surface CoastSun DistanceReview.")
        };
        ReferenceView = System.Environment.GetEnvironmentVariable("TIDAL_REFERENCE_VIEW") switch
        {
            null or "" or "Scene" => TidalCoveReferenceView.Scene,
            "Clearwater" => TidalCoveReferenceView.Clearwater,
            _ => throw new InvalidOperationException("TIDAL_REFERENCE_VIEW: Expected Clearwater or Scene.")
        };
        if (underwater && ReferenceView == TidalCoveReferenceView.Clearwater)
            throw new InvalidOperationException("TIDAL_REFERENCE_VIEW: Clearwater requires the Surface mode.");
        LightingPreset = System.Environment.GetEnvironmentVariable("TIDAL_LIGHTING_PRESET") switch
        {
            null or "" or "ClearDay" => TidalCoveLightingPreset.ClearDay,
            "GoldenHour" => TidalCoveLightingPreset.GoldenHour,
            "CoastalDay" => TidalCoveLightingPreset.CoastalDay,
            _ => throw new InvalidOperationException("TIDAL_LIGHTING_PRESET: Expected ClearDay, GoldenHour or CoastalDay.")
        };
        string cloudQuality = System.Environment.GetEnvironmentVariable("TIDAL_CLOUD_QUALITY") ?? "Balanced";
        (CloudViewSteps, CloudReflectionSteps) = cloudQuality switch
        {
            "Balanced" => (16, 8),
            "VisibleHigh" => (32, 8),
            "High" => (32, 16),
            _ => throw new InvalidOperationException("TIDAL_CLOUD_QUALITY: Expected Balanced, VisibleHigh or High.")
        };
        // Clear daytime is the default. Preserve the old low Sun and the explicit comparison view.
        // Rebuild one complete atmosphere so sky, direct light, clouds and optics stay consistent.
        bool clearDay = ReferenceView == TidalCoveReferenceView.Scene
            && LightingPreset is TidalCoveLightingPreset.ClearDay or TidalCoveLightingPreset.CoastalDay;
        // CoastalDay is an explicit blue-daytime composition. Lower the one shared Sun instead
        // of placing a separate display disc: direct light, sky, clouds, reflection and shadow agree.
        float elevation = (LightingPreset == TidalCoveLightingPreset.CoastalDay ? 28f : 55f) * MathF.PI / 180f;
        var clearDaySun = Vector3.Normalize(new Vector3(-.30f, 0, -.94f)) * MathF.Cos(elevation)
            + Vector3.UnitY * MathF.Sin(elevation);
        var sun = ReferenceView == TidalCoveReferenceView.Clearwater
            ? ReferenceSunDirection()
            : clearDay ? clearDaySun
            : Vector3.Normalize(new Vector3(-.30f, view == TidalCoveView.Shallows ? .55f : .16f, -.94f));
        var atmosphere = new AtmosphereModel(new AtmosphereParameters
        {
            SunDirection = sun, ObserverAltitudeMetres = 1.72f, SolarIrradiance = new(5.5f),
            MieScatteringPerMetre = new(clearDay ? .2e-6f : 1.2e-6f),
            MieAbsorptionPerMetre = new(clearDay ? .025e-6f : .15e-6f),
            // The local isotropic approximation and warm ground feedback washed out the blue horizon.
            // Keep their strengths explicit in the daytime appearance, rather than tinting the output.
            GroundAlbedo = clearDay ? new(.12f) : new(.24f, .21f, .15f),
            MultipleScatteringScale = clearDay ? .35f : 1f
        }, new() { MultipleScattering = new() { AltitudeSamples = 8, SunZenithSamples = 16,
            DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        // The visible sky, reflected sky and environment bake share one authored atmosphere.
        Sky = AtmosphereSky.Create(atmosphere, faceSize: 16);
        SkyBlueWeight = clearDay ? .7f : 0f;
        SkyRadianceGain = clearDay ? 1.35f : 1f;
        SkyRadiance = clearDay ? AtmosphereAppearance.ClearDayRadiance(Sky.Radiance, SkyBlueWeight, SkyRadianceGain) : Sky.Radiance;
        Environment = EnvironmentLighting.Bake(SkyRadiance, diffuseSize: 8, specularSize: 16, samples: 64);
        CloudAmbientRadiance = AtmosphereAppearance.MeanSkyRadiance(SkyRadiance) * CloudAmbientScale;
        Lighting = new([
            RenderLight.Directional("sun", sun, atmosphere.DirectSunIrradiance, 1, castShadow: true),
            RenderLight.Point("amber-beacon", new(-13, 3.5f, -4), new(1, .25f, .045f), 6, 10),
            RenderLight.Point("channel-marker", new(9, 1.3f, -23), new(.03f, .55f, 1), 3, 8)
        ]);
        var shadowCenter = new Vector3(0,0,-10);
        var shadowProjection = Matrix4x4.CreateOrthographic(110,100,1,180); shadowProjection.M22 *= -1;
        SunShadow = new("tidal-sun","world",Lighting.Lights.Single(light=>light.Id=="sun"),
            Matrix4x4.CreateLookAt(shadowCenter+sun*90,shadowCenter,Vector3.UnitY)*shadowProjection,2048,.0006f,1,ReadShadowFilter());
        Cloud = new()
        {
            // The former 19m layer flattened each puff to a 3-4m vertical radius and stayed optically thin.
            // Keep a finite local world volume; rounder towers sit farther offshore inside the existing 220m ray.
            LayerMinimum = new(-80, 16, -180), LayerMaximum = new(80, 56, -20),
            ExtinctionPerWorldUnit = new(.18f), SingleScatteringAlbedo = new(.97f),
            SunDirection = sun, SolarIrradiance = atmosphere.DirectSunIrradiance,
            Coverage = .85f, DetailFrequency = .14f, Anisotropy = CumulusAppearance ? .68f : .55f
        };
        if(CumulusAppearance) Cloud = AtmosphereAppearance.TightCloudMedium(Cloud);
        var waveSettings = new OceanFftSettings
        {
            Resolution = 64, Size = WaterSize, Origin = WaterOrigin, MaximumAmplitude = 1.2f,
            // The FFT spectrum uses squared alignment: this changes its shore-normal anisotropy,
            // not a guaranteed one-way breaker travel direction. Reversing the wind gives the same spectrum.
            WindDirection = ReferenceCoastQuality ? new(.25f, 1f) : new(.8f, .3f), WindSpeed = 9, ShortWaveDamping = .12f,
            // Far cell <= 1.3334m: 4m exceeds 2*cell*1.25 for this explicit LOD recipe.
            MinimumWavelength = GeometryGrid is TidalCoveGeometryGrid.CameraLod or TidalCoveGeometryGrid.CoastalParametric ? 4f : 2f, MaximumWavelength = 24, Seed = 23, Choppiness = .7f,
            ButterflyStagesPerPass = 3
        };
        // RMS specifies the visible height distribution; MaximumAmplitude remains a resolved safety envelope.
        var calibrated = OceanFftAuthoring.BuildForHeightRms(waveSettings, view == TidalCoveView.Shallows ? .065f : .18f);
        var strong = calibrated;
        // A globally contracting horizontal field gives the world foam inverse a bounded solution.
        Waves = OceanFftAuthoring.Build(calibrated.Settings with
        { Choppiness = GeometryGrid != TidalCoveGeometryGrid.Fixed ? 0
            : MathF.Min(.7f, .12f * .7f / MathF.Max(strong.HorizontalDisplacementLipschitzBound, .000001f)) });
        const int knots = 33;
        var depths = new float[knots * knots];
        var corner = WaterOrigin - new Vector3(WaterSize.X / 2, 0, WaterSize.Y / 2);
        for (int z = 0; z < knots; z++) for (int x = 0; x < knots; x++)
            depths[z * knots + x] = MathF.Max(0, -TerrainHeight(corner.X + WaterSize.X * x / (knots - 1),
                corner.Z + WaterSize.Y * z / (knots - 1)));
        Bathymetry = WorldBathymetry.Create(knots, knots, depths,
            new() { Origin = corner, Size = WaterSize, Boundary = WorldBathymetryBoundary.Clamp });
        // Continuous has real dry beach beyond the former Z16 boundary. Keep
        // approximately the old metre density and use this exact rectangular
        // field for the displayed terrain below. The periodic FFT/bathymetry
        // domain above remains 64x56m; it is not the beach's extent.
        int groundWidth = WaterGrid.Width, groundHeight = ContinuousCrest ? 111 : WaterGrid.Height;
        Vector2 groundSize = ContinuousCrest ? new(64,64) : WaterSize;
        var ground = new float[groundWidth * groundHeight];
        for (int z = 0; z < groundHeight; z++) for (int x = 0; x < groundWidth; x++)
            ground[z * groundWidth + x] = TerrainHeight(corner.X + groundSize.X * x / (groundWidth - 1),
                corner.Z + groundSize.Y * z / (groundHeight - 1));
        Ground = WorldTerrainHeight.Create(groundWidth, groundHeight, ground,
            new() { Origin = new(corner.X, corner.Z), Size = groundSize, Boundary = WorldTerrainHeightBoundary.Clamp });

        if (ReferenceView == TidalCoveReferenceView.Clearwater)
        {
            // Move only the camera. The target is mean-water depth at the central water-plane ray,
            // using the same triangle-interpolated terrain as Geometry, not a flat or moved bed.
            const float x = -3.3f, height = 1.55f;
            float offshore = -38f, shoreward = 8f;
            if (-Ground.Sample(new(x, 0, offshore)) < ReferenceCentreDepthTarget
                || -Ground.Sample(new(x, 0, shoreward)) > ReferenceCentreDepthTarget)
                throw new InvalidOperationException("The Clearwater camera depth target is outside the existing terrain bracket.");
            for (int iteration = 0; iteration < 32; iteration++)
            {
                float z = (offshore + shoreward) * .5f;
                if (-Ground.Sample(new(x, 0, z)) < ReferenceCentreDepthTarget) shoreward = z;
                else offshore = z;
            }
            ReferenceMeanWaterCentre = new(x, 0, (offshore + shoreward) * .5f);
            ReferenceCentreGroundDepth = -Ground.Sample(ReferenceMeanWaterCentre);
            if (MathF.Abs(ReferenceCentreGroundDepth - ReferenceCentreDepthTarget) > .00001f)
                throw new InvalidOperationException("The Clearwater camera depth target did not converge on the existing terrain.");
            var referenceDirection = Direction(0, -.72f);
            var eyeAtTarget = ReferenceMeanWaterCentre - referenceDirection * (height / -referenceDirection.Y);
            referenceEye = new(eyeAtTarget.X, height, eyeAtTarget.Z);
        }
        float fieldOfView = ReferenceView == TidalCoveReferenceView.Clearwater ? 64f * MathF.PI / 180f
            : !underwater && view == TidalCoveView.CoastSun ? 76f * MathF.PI / 180f : .95f;
        if (closeShoreView) fieldOfView = .70f;
        if (breakerShoreView) fieldOfView = .83f;
        VerticalFieldOfViewDegrees = fieldOfView * 180f / MathF.PI;
        projection = Matrix4x4.CreatePerspectiveFieldOfView(fieldOfView, 16f / 9, .1f, 250);
        projection.M22 *= -1;
        var eye = BaseEye();
        var direction = BaseDirection();
        Camera = ForwardCamera.Create(eye, eye + direction, sun * 25, Vector3.Zero) with
        { ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection,
            DirectionToLight = sun, LightColor = atmosphere.DirectSunIrradiance, LightIntensity = 1,
            Ambient = 0, Exposure = 1 };
        builder.AddCamera("view", Camera);
        builder.AddMesh(OceanGeometryAuthoring.CreateGeometry(GeneratedGrid, WaterMesh));
        builder.AddMesh(Terrain());
        builder.AddMesh(ForwardGeometry.Cube("block"));
        for (int rockVariant = 0; rockVariant < 3; rockVariant++)
            builder.AddMesh(AppearanceAssets.CreateRock("rock-" + rockVariant, rockVariant));
        Material("water", new(.025f, .09f, .11f, 1), 0, .12f, Vector3.Zero);
        Material("sand", new(SandBaseColor, 1), 0, .83f, Vector3.Zero);
        Material("stone", new(.34f, .32f, .27f, 1), .02f, .76f, Vector3.Zero);
        Material("chalk", new(.66f, .62f, .49f, 1), 0, .79f, Vector3.Zero);
        Material("pebble-light", new(.64f, .59f, .47f, 1), 0, .64f, Vector3.Zero);
        Material("pebble-slate", new(.30f, .34f, .35f, 1), 0, .69f, Vector3.Zero);
        Material("pebble-russet", new(.57f, .40f, .28f, 1), 0, .66f, Vector3.Zero);
        Material("wood", new(.34f, .235f, .14f, 1), 0, .72f, Vector3.Zero);
        Material("iron", new(.08f, .11f, .13f, 1), .65f, .3f, Vector3.Zero);
        Material("amber", new(1, .37f, .06f, 1), .1f, .2f, new(3.5f, .65f, .09f));
        Material("cyan", new(.04f, .52f, .75f, 1), .1f, .2f, new(.05f, 1.8f, 3));
        builder.AddInstance("water", WaterMesh, "water", Matrix4x4.Identity, 1, false);
        builder.AddInstance("coast", "terrain", "sand", Matrix4x4.Identity, nextObject++, false);
        if (IntegratedShoreFoam)
        {
            var material = new ForwardMaterial("shore-lab-whitewater", new(.84f,.86f,.84f,1), 0, .76f,
                [255,255,255,255], Hash("shore-lab-whitewater/v1"), nameof(ShoreFoamIntegrationAuthoring))
            { Blend = ForwardMaterialBlend.Premultiplied, AuthorOrderedPremultiplied = true,
                ProgramBinding = ShoreFoamIntegrationMaterial.InitialBinding(Lighting, Environment, SunShadow) };
            builder.AddMaterial(material);
            int tile = 0;
            foreach (var mesh in ShoreFoamIntegrationAuthoring.CreateMeshes())
            {
                builder.AddMesh(mesh); uint objectId = nextObject++;
                IntegratedFoamObjectIds.Add(objectId);
                builder.AddInstance(ShoreFoamIntegrationAuthoring.InstanceId(tile++), mesh.Id, material.Id,
                    Matrix4x4.Identity, objectId, false);
            }
        }
        if (OpaqueShoreFoamClumps)
        {
            builder.AddMesh(ShoreFoamClumpRecipe.CreateMesh(0, Ground));
            // Dense entrained bubbles scatter diffusely. The closed shell uses the same
            // Scene Sun/Sky and geometry Shadow; white albedo does not emit radiance.
            Material("shore-whitewater", new(.94f, .955f, .94f, 1), 0, .98f, Vector3.Zero);
            ShoreFoamObjectId = nextObject++;
            builder.AddInstance(ShoreFoamClumpRecipe.InstanceId, ShoreFoamClumpRecipe.MeshId,
                "shore-whitewater", Matrix4x4.Identity, ShoreFoamObjectId, true);
        }
        if (ActiveBreakerFoam)
        {
            builder.AddMesh(BreakerFoamGeometry.CreateMesh());
            Material("breaker-whitewater",new(.94f,.955f,.94f,1),0,.98f,Vector3.Zero);
            BreakerFoamObjectId=nextObject++;
            builder.AddInstance(BreakerFoamGeometry.InstanceId,BreakerFoamGeometry.MeshId,
                "breaker-whitewater",Matrix4x4.Identity,BreakerFoamObjectId,!TidalCovePipeline.FoamLayerEnabled);
            if(TidalCovePipeline.FoamLayerEnabled)
            {
                builder.AddMesh(CoastalFoamSheetAuthoring.CreateGeometry());
                Material("coastal-foam-sheet",new(.94f,.955f,.94f,1),0,.98f,Vector3.Zero);
                CoastalFoamSheetObjectId=nextObject++;
                builder.AddInstance("coastal-foam-sheet",CoastalFoamSheetAuthoring.MeshId,
                    "coastal-foam-sheet",Matrix4x4.Identity,CoastalFoamSheetObjectId,false);
            }
        }
        if (BreakingCrest)
        {
            builder.AddMesh(BreakingCrestRecipe.CreateCurlMesh()).AddMesh(BreakingCrestRecipe.CreateFragmentMesh());
            Material("crest-whitewater", new(.92f, .95f, .95f, 1), 0, .95f, Vector3.Zero);
            for (int i = 0; i < BreakingCrestRecipe.SectionCount; i++)
                builder.AddInstance(BreakingCrestRecipe.SectionId(i), BreakingCrestRecipe.CurlMeshId, "crest-whitewater",
                    BreakingCrestRecipe.SectionPose(i, 0, Ground), nextObject++, false);
            for (int i = 0; i < BreakingCrestRecipe.FragmentCount; i++)
                builder.AddInstance(BreakingCrestRecipe.FragmentId(i), BreakingCrestRecipe.FragmentMeshId, "crest-whitewater",
                    BreakingCrestRecipe.FragmentPose(i, 0, Ground), nextObject++, false);
        }
        // Exposed rock outcrops frame the open sea without covering the central reflection corridor.
        for (int i = 0; i < 10; i++)
        {
            float x = (i < 5 ? -1 : 1) * (16 + i % 5 * 2.7f), z = 1 - i % 5 * 4.1f;
            float height = 1.5f + i % 3 * .7f;
            Add("outcrop-" + i, "rock-" + i % 3, i % 3 == 0 ? "chalk" : "stone",
                new(2.0f + i % 2, height, 2.5f), new(x, TerrainHeight(x, z) + height * .55f, z),
                new(.1f, i * 1.17f, .12f));
        }
        foreach (var stone in SubmergedStones)
            builder.AddInstance(stone.Id, "rock-" + stone.Variant, stone.MaterialId, stone.World, nextObject++, true);
        // Deposition clusters replace the repeated rows. Count, meshes and material slots stay bounded.
        foreach (var stone in SeabedStones)
        {
            builder.AddInstance(stone.Id, "rock-" + stone.Variant, stone.MaterialId, stone.World, nextObject++, true);
            SeabedStoneCount++;
        }
        // The focused surf study leaves the shore front unobstructed.
        if (!SurfPacket)
        {
        // A small timber pier and two contrasting channel lights establish human scale.
        for (int i = 0; i < 22; i++)
            Add("pier-plank-" + i, "block", "wood", new(1.6f, .09f, .35f), new(8, 1.2f, 9 - i * .77f));
        for (int i = 0; i < 5; i++) for (int side = -1; side <= 1; side += 2)
            Add("pier-post-" + i + "-" + side, "block", "wood", new(.12f, 2, .12f),
                new(8 + side * 1.38f, -.35f, 8 - i * 3.8f));
        Add("beacon-base", "rock-2", "chalk", new(1.4f, 1.1f, 1.4f), new(-13, -.05f, -4));
        Add("beacon-column", "block", "iron", new(.16f, 1.5f, .16f), new(-13, 2, -4));
        Add("beacon-lamp", "block", "amber", new(.3f, .2f, .3f), new(-13, 3.55f, -4));
        Add("beacon-roof", "block", "iron", new(.4f, .06f, .4f), new(-13, 3.82f, -4));
        Add("channel-stem", "block", "iron", new(.09f, 1.2f, .09f), new(9, .05f, -23));
        Add("channel-light", "block", "cyan", new(.18f, .18f, .18f), new(9, 1.35f, -23));
        }
        if (ReferenceCoastQuality)
        {
            // Five interlocking, vertically stretched pieces make one left-hand rocky headland,
            // rather than a row of round islands. Their buried bases overlap the existing terrain
            // and the near water; the central offshore view stays open. Reuse all seven instance
            // IDs and existing meshes/materials without creating a new coastal field or Pass.
            Add("island-0", "rock-0", "stone", new(5.3f, 10f, 7.2f), new(-28f, -1.2f, -30f), new(.03f, .12f, -.05f));
            Add("island-1", "rock-1", "chalk", new(4.4f, 9.3f, 5.6f), new(-25.5f, -1.1f, -25.5f), new(.04f, -.14f, .03f));
            Add("island-2", "rock-2", "stone", new(4.6f, 9.8f, 5.8f), new(-28.5f, -1.4f, -37f), new(-.04f, .28f, .035f));
            Add("island-3", "rock-0", "chalk", new(5f, 8.5f, 5.2f), new(-22.1f, -1.4f, -27f), new(.06f, .17f, -.11f));
            Add("island-4", "rock-2", "stone", new(4.7f, 8.1f, 5.5f), new(-23.1f, -1.8f, -35.1f), new(-.04f, -.08f, .08f));
            // Two smaller, offset islands balance the right edge without closing the horizon.
            Add("island-5", "rock-1", "stone", new(4f, 2.8f, 3.4f), new(19.8f, -1.2f, -43f), new(0, .45f, 0));
            Add("island-6", "rock-2", "stone", new(3.5f, 2.6f, 3f), new(27f, -1.25f, -46f), new(0, -.32f, 0));
        }
        else
        {
            // Distant, low rocky islands terminate the bounded water beyond the inspected walk.
            for (int i = 0; i < 7; i++)
                Add("island-" + i, "rock-" + i % 3, "stone", new(6 + i % 3, 2.5f + i % 2, 4),
                    new(-28 + i * 9, -1.3f, -42 - i % 2 * 2), new(0, i * .7f, 0));
        }
        assetHash = Hash("tidal-cove-v13;clustered-buried-pebble-bed-multiscale-sediment;" + view + ";fft64-grid96;coast33;sky16-environment16;static-wake;shore-ripples-connected-cloud40m-capped-core-erosion-sky-ambient;cloud" + CloudViewSteps + "-reflection" + CloudReflectionSteps + "-lighting-lut16x16x32-sun16-shadow2048;" + Waves.InitialSpectrum.ContentSha256
            + Bathymetry.ContentSha256 + Ground.ContentSha256 + "coastal-runup-v1;geometry-grid=" + GeometryGrid + ";" + Sky.SourceHash + Environment.ContentSha256);
        // Fit once to the complete authored set and the declared animated-water bounds.
        // Camera movement retains this projection, so it does not introduce texel-grid swimming.
        var authored = Frame(0).ToForwardFrameInput().Scene;
        SunShadow = FitShadow(authored, SunShadow, shadowCenter, sun);
        foreach (var material in authored.Materials)
        {
            if (material.ProgramBinding is not { } binding || binding.Shadows.Count == 0) continue;
            var shadows = binding.Shadows.ToDictionary(p => p.Key,
                p => p.Value.Id == SunShadow.Id ? SunShadow : p.Value, StringComparer.Ordinal);
            var updated = binding.WithShadows(shadows);
            builder.SetMaterial(material.Id, material with { ProgramBinding = updated,
                AssetSha256 = Hash(material.AssetSha256 + updated.ContentSha256) });
        }
        assetHash = Hash(assetHash + "scene-fitted-shadow-v1" + SunShadow.ContentSha256
            + (ReferenceCoastQuality ? ";reference-coast-background-sea-headland-v2" : "")
            + (CumulusAppearance ? ";cloud-cumulus-v10.96;shape-rot-bands024-13-26;body-filtered;tight-support-box;hg68;skyfill40" : "")
            + (SmoothCloudLighting ? ";cloud-lighting-c1-v1" : "")
            + (MicrofacetSolarReflection ? ";solar-half-angle-fresnel-v1;ior1.333" : "")
            + (TidalCovePipeline.GlintBridgeEnabled ? ";analytic-glint-bridge3.2-v1" : "")
            + (SurfPacket ? ";curved-surf-packet-v3;breaker-lobes-retained-wet-tail" : "")
            + (BreakingCrest ? ";breaking-crest-instances-v1;curl-fall-impact;fixed-mesh-rigid-motion" : "")
            + (OpaqueShoreFoamClumps ? ";opaque-shore-foam-v3;clustered-small-lobes-and-fine-forks;one-cpu-mesh;developed-wash-shelf" : "")
            + (ContinuousCrest ? ";continuous-waterline-rim-v3;transported-sand-pores;parametric-rest-grid;same-frame-fold;successful-vertex-motion" : ""));
    }

    private RenderDirectionalShadow FitShadow(ForwardScene authored, RenderDirectionalShadow shadow,
        Vector3 center, Vector3 sun)
    {
        var view = Matrix4x4.CreateLookAt(center + sun * 90, center, Vector3.UnitY);
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        void Include(Vector3 world)
        {
            var light = Vector3.Transform(world, view);
            minimum = Vector3.Min(minimum, light); maximum = Vector3.Max(maximum, light);
        }
        foreach (var instance in authored.Instances)
        {
            var mesh = authored.Meshes[instance.MeshIndex];
            if (mesh.Id == WaterMesh)
            {
                var bounds = TidalCovePipeline.CoastalBounds(this);
                if (ContinuousCrest) bounds = ContinuousCrestRecipe.Bounds(bounds);
                for (int i = 0; i < 8; i++) Include(Vector3.Transform(new Vector3(
                    (i & 1) == 0 ? bounds.Minimum.X : bounds.Maximum.X,
                    (i & 2) == 0 ? bounds.Minimum.Y : bounds.Maximum.Y,
                    (i & 4) == 0 ? bounds.Minimum.Z : bounds.Maximum.Z), instance.World));
            }
            else foreach (var vertex in mesh.Vertices) Include(Vector3.Transform(vertex.Position, instance.World));
        }
        if (BreakingCrest)
            for (int i = 0; i < 8; i++) Include(new Vector3(
                (i & 1) == 0 ? BreakingCrestRecipe.BoundsMinimum.X : BreakingCrestRecipe.BoundsMaximum.X,
                (i & 2) == 0 ? BreakingCrestRecipe.BoundsMinimum.Y : BreakingCrestRecipe.BoundsMaximum.Y,
                (i & 4) == 0 ? BreakingCrestRecipe.BoundsMinimum.Z : BreakingCrestRecipe.BoundsMaximum.Z));
        if (OpaqueShoreFoamClumps)
            for (int i = 0; i < 8; i++) Include(new Vector3(
                (i & 1) == 0 ? ShoreFoamClumpRecipe.Bounds.Minimum.X : ShoreFoamClumpRecipe.Bounds.Maximum.X,
                (i & 2) == 0 ? ShoreFoamClumpRecipe.Bounds.Minimum.Y : ShoreFoamClumpRecipe.Bounds.Maximum.Y,
                (i & 4) == 0 ? ShoreFoamClumpRecipe.Bounds.Minimum.Z : ShoreFoamClumpRecipe.Bounds.Maximum.Z));
        if (ActiveBreakerFoam)
        {
            var bounds=BreakerFoamAuthoring.Bounds(this);
            for(int i=0;i<8;i++) Include(new Vector3(
                (i&1)==0?bounds.Minimum.X:bounds.Maximum.X,
                (i&2)==0?bounds.Minimum.Y:bounds.Maximum.Y,
                (i&4)==0?bounds.Minimum.Z:bounds.Maximum.Z));
        }
        // Padding covers all receivers, caster depth and the PCF border; snapping is conservative.
        const float padding = .5f;
        float width = maximum.X - minimum.X + 2 * padding;
        float height = maximum.Y - minimum.Y + 2 * padding;
        float texelX = width / shadow.Size, texelY = height / shadow.Size;
        float x = MathF.Round((minimum.X + maximum.X) * .5f / texelX) * texelX;
        float y = MathF.Round((minimum.Y + maximum.Y) * .5f / texelY) * texelY;
        float near = -maximum.Z - padding, far = -minimum.Z + padding;
        if (!float.IsFinite(width) || !float.IsFinite(height) || near <= 0 || far <= near)
            throw new InvalidOperationException("Tidal shadow fit requires a finite set in front of the light camera.");
        var projection = Matrix4x4.CreateOrthographicOffCenter(x - width * .5f, x + width * .5f,
            y - height * .5f, y + height * .5f, near, far);
        // Vulkan Y flip includes the off-centre translation as well as scale.
        projection.M22 *= -1; projection.M42 *= -1;
        ShadowCoverage = new(width, height, far - near);
        ShadowClipMinimumDepth = 1;
        for (int i = 0; i < 8; i++)
        {
            var clip = Vector3.Transform(new Vector3(
                (i & 1) == 0 ? minimum.X : maximum.X,
                (i & 2) == 0 ? minimum.Y : maximum.Y,
                (i & 4) == 0 ? minimum.Z : maximum.Z), projection);
            ShadowClipMaximum = Vector3.Max(ShadowClipMaximum, new(MathF.Abs(clip.X), MathF.Abs(clip.Y), clip.Z));
            ShadowClipMinimumDepth = MathF.Min(ShadowClipMinimumDepth, clip.Z);
        }
        if (ShadowClipMaximum.X >= 1 || ShadowClipMaximum.Y >= 1 || ShadowClipMaximum.Z >= 1 || ShadowClipMinimumDepth <= 0)
            throw new InvalidOperationException("Tidal shadow projection clipped an authored receiver/caster envelope.");
        var fitted = shadow.WithProjection(view * projection, ShadowWorldDepthBias / (far - near));
        if (!shadow.HasSameLayout(fitted)) throw new InvalidOperationException("Tidal shadow fit changed the resource layout.");
        return fitted;
    }

    // An explicit author camera path for checking one unchanged scene across distance.
    // It changes camera/FOV only; wave, foam and lighting clocks keep their ordinary meaning.
    private static float DistanceReviewBlend(float elapsed)
    {
        float u = Math.Clamp((elapsed - 4.5f) / 4f, 0, 1);
        return u * u * (3 - 2 * u);
    }
    internal Vector3 CameraEyeAt(float elapsed) => CameraMotion switch
    {
        TidalCoveCameraMotion.DistanceReview => Vector3.Lerp(new(-3, .65f, 3.2f), new(0, 24, 28), DistanceReviewBlend(elapsed)),
        TidalCoveCameraMotion.Moving => BaseEye() + new Vector3(MathF.Sin(elapsed * .08f) * (underwater ? .7f : 1.0f),
            underwater ? 0 : MathF.Sin(elapsed * 1.45f) * .025f, -MathF.Sin(elapsed * .055f) * 1.2f),
        _ => BaseEye()
    };

    internal RenderSceneFrame Frame(float elapsed)
    {
        previewCamera = null;
        if (!float.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (OpaqueShoreFoamClumps)
            builder.SetGeometry(ShoreFoamClumpRecipe.MeshId, ShoreFoamClumpRecipe.CreateMesh(elapsed, Ground));
        if (BreakingCrest)
        {
            float phase = SurfPacketRecipe.PhaseSeconds(elapsed);
            for (int i = 0; i < BreakingCrestRecipe.SectionCount; i++)
                builder.SetTransform(BreakingCrestRecipe.SectionId(i), BreakingCrestRecipe.SectionPose(i, phase, Ground));
            for (int i = 0; i < BreakingCrestRecipe.FragmentCount; i++)
                builder.SetTransform(BreakingCrestRecipe.FragmentId(i), BreakingCrestRecipe.FragmentPose(i, phase, Ground));
        }
        // Static freezes only the camera. Module Parameters(elapsed) still animates GPU waves,
        // run-up, foam and caustics through their existing clocks; the Scene is not paused.
        if (CameraMotion != TidalCoveCameraMotion.Static)
        {
            var eye = CameraEyeAt(elapsed);
            var baseDirection = BaseDirection();
            float yaw = MathF.Atan2(baseDirection.X, -baseDirection.Z);
            float pitch = MathF.Asin(baseDirection.Y);
            var direction = Direction(yaw + MathF.Sin(elapsed * .065f) * .075f,
                pitch + MathF.Sin(elapsed * .05f) * .025f);
            var currentProjection = projection;
            if (CameraMotion == TidalCoveCameraMotion.DistanceReview)
            {
                float blend = DistanceReviewBlend(elapsed);
                direction = Vector3.Normalize(Vector3.Lerp(Direction(0, -.55f), Vector3.Normalize(new Vector3(0, -24, -28)), blend));
                float fov = .70f + (76f * MathF.PI / 180f - .70f) * blend;
                VerticalFieldOfViewDegrees = fov * 180f / MathF.PI;
                currentProjection = Matrix4x4.CreatePerspectiveFieldOfView(fov, 16f / 9, .1f, 250);
                currentProjection.M22 *= -1;
            }
            Camera = Camera with { Eye = eye, ViewDirection = -direction,
                ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * currentProjection };
            builder.SetCamera("view", Camera);
        }
        const string state = "render-only/tidal-cove/v1";
        return builder.BuildFrame(new("tidal-cove", identity, state, Hash(state), assetHash, 0, 1, 1),
            "view", shadowEnabled: false);
    }

    private static Vector3 Direction(float yaw, float pitch)
        => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    private static Vector3 ReferenceSunDirection()
    {
        const float elevation = 31f * MathF.PI / 180f, azimuth = 6f * MathF.PI / 180f;
        // Azimuth zero faces -Z, increasing toward +X, matching the authored camera yaw convention.
        return new(MathF.Sin(azimuth) * MathF.Cos(elevation), MathF.Sin(elevation), -MathF.Cos(azimuth) * MathF.Cos(elevation));
    }
    private Vector3 BaseEye() => shoreView == "Overview" ? new(0,24,28)
        : shoreView == "Left" ? new(-22,3.2f,8)
        : shoreView == "Right" ? new(22,3.2f,8)
        : breakerShoreView ? new(-3,2.6f,5.5f)
        : closeShoreView ? new(-3, .65f, 3.2f)
        : ReferenceView == TidalCoveReferenceView.Clearwater ? referenceEye
        : underwater ? new(-2, -.85f, -6) : view switch
    {
        TidalCoveView.Shore => SurfPacket ? new(7, 1.65f, 6.5f) : new(-2, 1.12f, 4.0f),
        TidalCoveView.Offshore => new(0, 1.30f, -16),
        // Elevated shoreline framing keeps the foreground coast, open water and sky together.
        TidalCoveView.Runup => new(-2, 6.0f, 15.0f),
        // A separate wide composition includes the shore, offshore horizon and CoastalDay Sun.
        // Keep the user's higher/farther Runup camera unchanged as an alternate inspection view.
        TidalCoveView.CoastSun => SurfPacket ? new(7, 2.0f, 8.0f) : new(-2, 3.2f, 8.0f),
        TidalCoveView.Shallows => new(-3.3f, 1.45f, -1.5f),
        _ => new(-7, 1.75f, 8)
    };
    private Vector3 BaseDirection() => shoreView == "Overview" ? Vector3.Normalize(new Vector3(0,-24,-28))
        : shoreView is "Left" or "Right" ? Direction(0,-.30f)
        : breakerShoreView ? Direction(0,-.25f)
        : closeShoreView ? Direction(0, -.55f)
        : ReferenceView == TidalCoveReferenceView.Clearwater ? Direction(0, -.72f)
        : underwater ? Direction(.02f, -.08f) : view switch
    {
        TidalCoveView.Shore => SurfPacket ? Direction(-.50f, -.16f) : Direction(-.10f, -.065f),
        TidalCoveView.Offshore => Direction(.08f, -.025f),
        TidalCoveView.Runup => Direction(-.10f, -.28f),
        TidalCoveView.CoastSun => SurfPacket ? Direction(-.45f, -.08f) : Direction(-.15f, -.07f),
        TidalCoveView.Shallows => Direction(-.08f, -.72f),
        _ => Direction(.24f, -.115f)
    };
    private void Material(string id, Vector4 colour, float metallic, float roughness, Vector3 emission, Texture2DAsset? texture = null)
    {
        bool pebble = id.StartsWith("pebble-", StringComparison.Ordinal);
        bool detailed = pebble || id is "sand" or "stone" or "chalk" or "wood";
        var binding = TidalCovePipeline.MaterialBinding(emission, id == "sand" ? 1 : 0,
            persistentWetness:id=="sand"&&!underwater, detailed:detailed,
            causticShadow:(id=="sand"||pebble)&&!underwater ? SunShadow : null,
            foamNormalWrap:BreakingCrest&&!detailed?0f:null,shoreFoam:ContinuousCrest&&!underwater&&!IntegratedShoreFoam,
            irregularFoam:ContinuousCrest,foamLayer:ActiveBreakerFoam&&TidalCovePipeline.FoamLayerEnabled);
        if (detailed) binding = AppearanceAssets.Attach(binding, pebble ? AppearanceAssets.Kind.Rock : id switch
        {
            "sand" => AppearanceAssets.Kind.Sand,
            "stone" or "chalk" => AppearanceAssets.Kind.Rock,
            "wood" => AppearanceAssets.Kind.Wood,
            _ => AppearanceAssets.Kind.Plain
        });
        if (id == "crest-whitewater") binding = TidalCovePipeline.MaterialBinding(Vector3.Zero, foamNormalWrap:3f);
        if ((OpaqueShoreFoamClumps || ActiveBreakerFoam) && binding.ProgramId == TidalCovePipeline.MaterialProgram)
            binding=TidalCovePipeline.WithShoreFoamGrain(binding,id is "shore-whitewater" or "breaker-whitewater",ContinuousCrest,id=="breaker-whitewater");
        if(id=="coastal-foam-sheet")
            binding=new(TidalCovePipeline.FoamSheetMaterialProgram,
                new Dictionary<string,float[]>(StringComparer.Ordinal)
                {{"tidalEmission",[emission.X,emission.Y,emission.Z]},{"tidalSandWeight",[0f]}},
                new Dictionary<string,Texture2DAsset>(StringComparer.Ordinal),
                binding.Lighting,binding.Cubes,binding.Shadows,
                new Dictionary<string,RenderMaterialFieldBinding>
                {{"coastalFoamLayer",new("user-buffer-coastal-foam-layer",512,128,TextureFilter.Linear,TextureAddress.Clamp)},
                 {"coastalFoamMicroCoast",new(TidalCovePipeline.CoastFieldResource,256,128,TextureFilter.Linear,TextureAddress.Clamp)}});
        builder.AddMaterial(new(id, colour, metallic, roughness, [255, 255, 255, 255],
            Hash(id + binding.ContentSha256 + texture?.ContentSha256), "TidalCoveScene/" + id)
        { BaseTexture = texture, ProgramBinding = binding });
    }
    private void Add(string id, string mesh, string material, Vector3 scale, Vector3 position, Vector3 rotation = default)
        => builder.AddInstance(id.Replace("--", "-n", StringComparison.Ordinal), mesh, material,
            Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationX(rotation.X) * Matrix4x4.CreateRotationY(rotation.Y)
            * Matrix4x4.CreateRotationZ(rotation.Z) * Matrix4x4.CreateTranslation(position), nextObject++, true);
    private static SeabedStone[] CreateSeabedStones()
    {
        // Seven irregular gravel pockets leave clean sediment lanes. Golden-angle scatter has no row axis.
        Vector2[] pockets = [new(-5.8f, -2.7f), new(-4.45f, -4f), new(-2.9f, -2.6f),
            new(-1.2f, -4.4f), new(-5.7f, -5.6f), new(-3.4f, -6f), new(-.7f, -6.4f)];
        var stones = new List<SeabedStone>(53);
        void Stone(string id, int variant, int palette, Vector3 scale, Vector2 point, Vector3 rotation, float burial)
        {
            string material = palette == 0 ? "pebble-light" : palette == 1 ? "pebble-slate" : "pebble-russet";
            var colour = palette == 0 ? new Vector3(.64f, .59f, .47f)
                : palette == 1 ? new Vector3(.30f, .34f, .35f) : new Vector3(.57f, .40f, .28f);
            float roughness = palette == 0 ? .64f : palette == 1 ? .69f : .66f;
            stones.Add(new(id, variant, material, scale, rotation,
                new(point.X, TerrainHeight(point.X, point.Y) + scale.Y * burial, point.Y), colour, roughness));
        }
        for (int i = 0; i < 47; i++)
        {
            int pocket = i % pockets.Length, slot = i / pockets.Length, variant = i % 3;
            float phase = i * 2.3999632f + pocket * .37f;
            float spread = MathF.Sqrt((slot + .4f) / 7) * (.58f + .09f * (pocket % 3));
            var point = pockets[pocket] + new Vector2(MathF.Cos(phase) * spread, MathF.Sin(phase) * spread * .72f);
            float rank = .5f + .5f * MathF.Sin(i * 4.173f + 1.2f);
            // A small tail of larger stones gives scale cues without making every pebble equally prominent.
            float radius = .10f + .155f * MathF.Pow(rank, 2.4f), height = radius * (.46f + .075f * variant);
            var scale = new Vector3(radius * (variant == 1 ? 1.18f : 1), height,
                radius * (variant == 2 ? .98f : 1.27f));
            Stone("seabed-pebble-" + i, variant, i % 7 == 0 ? 2 : i % 3 == 0 ? 1 : 0, scale, point,
                new(.10f * MathF.Sin(i * 1.7f), phase, .09f * MathF.Cos(i * 2.1f)), .22f + .08f * (i % 3));
        }
        for (int i = 0; i < 6; i++)
        {
            var point = new Vector2(-6.4f + i * .94f, -3.9f - .65f * MathF.Sin(i * 1.7f));
            float radius = .25f + .045f * (i % 3), height = .12f + .025f * (i % 2);
            Stone("seabed-cobble-" + i, i % 3, i % 2 == 0 ? 1 : 0,
                new(radius, height, radius * 1.4f), point, new(.07f, i * 1.17f, .08f), .24f);
        }
        return stones.ToArray();
    }
    private static SeabedStone[] CreateSubmergedStones()
    {
        var stones = new SeabedStone[5];
        for (int i = 0; i < stones.Length; i++)
        {
            float x = -10 + i * 4.4f, z = -10 - i % 2 * 4;
            stones[i] = new("submerged-rock-" + i, i % 3, "pebble-slate", new(.7f, .55f, 1.2f),
                new(0, i * .8f, .12f), new(x, TerrainHeight(x, z) + .35f, z), new(.30f, .34f, .35f), .69f);
        }
        return stones;
    }
    private static float TerrainHeight(float x, float z)
    {
        float shore = 2.5f + .011f * x * x + 1.1f * MathF.Sin(x * .18f);
        float slope = Math.Clamp((z - shore) * .17f, -7, 2.3f);
        float shelf = MathF.Exp(-((x + 3.5f) * (x + 3.5f) / 36 + (z + 2.8f) * (z + 2.8f) / 20));
        // Broad sediment pockets resolve on both the render grid and the bathymetry knots.
        return slope + .045f * MathF.Sin(x * .7f) * MathF.Sin(z * .52f)
            + shelf * (.10f + .045f * MathF.Sin(x * 1.1f + z * .35f));
    }
    private ForwardMesh Terrain()
    {
        int cellsX = Ground.Width - 1, cellsZ = Ground.Height - 1;
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int z = 0; z <= cellsZ; z++) for (int x = 0; x <= cellsX; x++)
        {
            float wx = Ground.Domain.Origin.X + Ground.Domain.Size.X * x / cellsX,
                wz = Ground.Domain.Origin.Y + Ground.Domain.Size.Y * z / cellsZ;
            const float step = .04f;
            float dx = (TerrainHeight(wx + step, wz) - TerrainHeight(wx - step, wz)) / (2 * step);
            float dz = (TerrainHeight(wx, wz + step) - TerrainHeight(wx, wz - step)) / (2 * step);
            vertices.Add(new(new(wx, TerrainHeight(wx, wz), wz), Vector3.Normalize(new(-dx, 1, -dz)), new(wx / 6, wz / 6)));
        }
        for (int z = 0; z < cellsZ; z++) for (int x = 0; x < cellsX; x++)
        { uint a = (uint)(z * (cellsX + 1) + x), b = a + (uint)(cellsX + 1); indices.AddRange([a, b, a + 1, a + 1, b, b + 1]); }
        return Mesh("terrain", vertices, indices);
    }
    private static ForwardMesh Mesh(string id, List<ForwardVertex> vertices, List<uint> indices)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(vertices)));
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(indices)));
        return new(id, vertices.ToArray(), indices.ToArray(), Convert.ToHexStringLower(hash.GetHashAndReset()), "TidalCoveScene/" + id);
    }
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>Local authored whitewater, not a fluid solver. Meshes and identities stay fixed;
/// only public instance transforms change. No per-frame mesh upload or GPU readback.</summary>
internal static class BreakingCrestRecipe
{
    internal const int SectionCount = 32, FragmentCount = 48;
    internal const string CurlMeshId = "breaking-crest-curl", FragmentMeshId = "breaking-crest-fragment";
    internal static readonly Vector3 BoundsMinimum = new(-14, -4, -7);
    internal static readonly Vector3 BoundsMaximum = new(8, 2.5f, 6);
    private static readonly string[] Sections = Enumerable.Range(0, SectionCount).Select(i => "breaking-crest-section-" + i).ToArray();
    private static readonly string[] Fragments = Enumerable.Range(0, FragmentCount).Select(i => "breaking-crest-fragment-" + i).ToArray();
    internal static string SectionId(int i) => Sections[i];
    internal static string FragmentId(int i) => Fragments[i];
    private static float Smooth(float x, float a, float b)
    { float u = Math.Clamp((x - a) / (b - a), 0, 1); return u * u * (3 - 2 * u); }
    private static float Lateral(float dx) => Smooth(100 - dx * dx, 0, 64);
    private static float Fade(float phase) => Smooth(phase, .6f, 1.2f) * (1 - Smooth(phase, 6.1f, 6.8f));
    private static float Delay(float dx) => .26f * MathF.Sin(dx * .73f) + .11f * MathF.Cos(dx * 1.37f);

    internal static Matrix4x4 SectionPose(int i, float phase, WorldTerrainHeight ground)
    {
        float dx = -9.2f + 18.4f * i / (SectionCount - 1), x = SurfPacketRecipe.CenterX + dx;
        var path = SurfPacketRecipe.CrestPath(x, phase);
        float support = Lateral(dx) * Fade(phase);
        float impact = Smooth(phase, 3.2f + Delay(dx), 4.4f + Delay(dx));
        support *= 1 - .88f * impact;
        float lean = .88f * Smooth(phase, 1.4f + Delay(dx), 3.4f + Delay(dx));
        float z = path.Z - .18f + .65f * impact;
        float h = SurfPacketRecipe.SamplePhase(new(x, z), phase).Height;
        float floor = ground.Sample(new Vector3(x, 0, z));
        float y = MathF.Max(floor + .018f, h - .28f * (1 - impact));
        // At the loop reset every section is tiny and safely below the terrain.
        if (support < .005f) return Matrix4x4.CreateScale(.01f) * Matrix4x4.CreateTranslation(x, floor - .8f, z);
        float uneven = .94f + .06f * MathF.Sin(dx * .91f);
        return Matrix4x4.CreateScale(.78f * support, .80f * support * uneven, .78f * support)
            * Matrix4x4.CreateRotationX(lean)
            * Matrix4x4.CreateScale(1, 1 - .91f * impact, 1 + .8f * impact)
            * Matrix4x4.CreateRotationY(-MathF.Atan(path.Slope))
            * Matrix4x4.CreateTranslation(x, y, z);
    }

    internal static Matrix4x4 FragmentPose(int i, float phase, WorldTerrainHeight ground)
    {
        float dx = -8.8f + 17.6f * i / (FragmentCount - 1), x = SurfPacketRecipe.CenterX + dx;
        float delay = Delay(dx) + .13f * MathF.Sin(i * 2.399963f);
        float flight = Smooth(phase, 2.8f + delay, 5.1f + delay);
        float visible = Lateral(dx) * Smooth(phase, 2.8f + delay, 3.1f + delay)
            * (1 - Smooth(phase, 5.4f + delay, 6.1f + delay));
        var path = SurfPacketRecipe.CrestPath(x, phase);
        float z = path.Z + .12f + 1.0f * flight;
        x += .12f * MathF.Sin(i * 1.713f) * flight;
        float floor = ground.Sample(new Vector3(x, 0, z));
        float h = SurfPacketRecipe.SamplePhase(new(x, z), phase).Height;
        float y = MathF.Max(floor + .02f, h + .35f * (1 - flight) + .27f * MathF.Sin(MathF.PI * flight) - .12f * flight);
        if (visible < .005f) return Matrix4x4.CreateScale(.01f) * Matrix4x4.CreateTranslation(x, floor - .8f, z);
        float radius = (.03f + .025f * (.5f + .5f * MathF.Sin(i * 2.399963f))) * visible;
        return Matrix4x4.CreateScale(radius * (1 + 1.4f * flight), radius * (1 - .65f * flight), radius * (1 + 2.1f * flight))
            * Matrix4x4.CreateRotationY(i * 2.399963f) * Matrix4x4.CreateTranslation(x, y, z);
    }

    internal static ForwardMesh CreateCurlMesh()
    {
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        const int along = 10, around = 22;
        Vector3 Centre(float u, float t)
        {
            float theta = t * 3.55f;
            float ripple = 1 + .025f * MathF.Sin(u * 4 + t * 9) + .015f * MathF.Cos(u * 7 - t * 5);
            return new(u - .5f, .58f * MathF.Sin(theta) * ripple,
                .42f * (1 - MathF.Cos(theta)) + .035f * MathF.Sin(u * 17) * MathF.Sin(theta));
        }
        Vector3 Normal(float u, float t)
        {
            const float d = .0001f;
            return Vector3.Normalize(Vector3.Cross(Centre(u, t + d) - Centre(u, t - d), Centre(u + d, t) - Centre(u - d, t)));
        }
        ForwardVertex Surface(float u, float t, float side)
        { var n = Normal(u, t); return new(Centre(u, t) + n * (.034f * side), n * side, new(u, t)); }
        void Quad(ForwardVertex a, ForwardVertex b, ForwardVertex c, ForwardVertex d)
        {
            uint n = (uint)vertices.Count; vertices.AddRange([a,b,c,d]);
            bool forward = Vector3.Dot(Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal + b.Normal + c.Normal) > 0;
            indices.AddRange(forward ? [n,n+1,n+2,n,n+2,n+3] : new uint[]{n,n+2,n+1,n,n+3,n+2});
        }
        foreach (float side in new[]{-1f,1f})
        {
            uint start = (uint)vertices.Count;
            for (int x = 0; x <= along; x++) for (int t = 0; t <= around; t++)
                vertices.Add(Surface((float)x/along,(float)t/around,side));
            for (int x = 0; x < along; x++) for (int t = 0; t < around; t++)
            {
                uint a=start+(uint)(x*(around+1)+t), b=a+(uint)(around+1), c=b+1, d=a+1;
                var va=vertices[(int)a];var vb=vertices[(int)b];var vc=vertices[(int)c];
                bool forward=Vector3.Dot(Vector3.Cross(vb.Position-va.Position,vc.Position-va.Position),va.Normal+vb.Normal+vc.Normal)>0;
                indices.AddRange(forward ? new uint[]{a,b,c,a,c,d} : new uint[]{a,c,b,a,d,c});
            }
        }
        // Distinct normals close the thin shell at both lateral edges and both arc ends.
        foreach (int edge in new[]{0,1})
            for (int t = 0; t < around; t++)
            {
                var a=Surface(edge,(float)t/around,-1);var b=Surface(edge,(float)t/around,1);
                var c=Surface(edge,(float)(t+1)/around,1);var d=Surface(edge,(float)(t+1)/around,-1);
                a.Normal=b.Normal=c.Normal=d.Normal=edge==0 ? -Vector3.UnitX : Vector3.UnitX; Quad(a,b,c,d);
            }
        foreach (int edge in new[]{0,1})
            for (int x = 0; x < along; x++)
            {
                var a=Surface((float)x/along,edge,-1);var b=Surface((float)(x+1)/along,edge,-1);
                var c=Surface((float)(x+1)/along,edge,1);var d=Surface((float)x/along,edge,1);
                var tangent=Vector3.Normalize(Centre(.5f,edge+.0001f)-Centre(.5f,edge-.0001f));
                a.Normal=b.Normal=c.Normal=d.Normal=edge==0 ? -tangent : tangent; Quad(a,b,c,d);
            }
        return Mesh(CurlMeshId,vertices,indices);
    }

    internal static ForwardMesh CreateFragmentMesh()
    {
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        Vector3[] corners=[Vector3.UnitX,-Vector3.UnitX,Vector3.UnitY,-Vector3.UnitY,Vector3.UnitZ,-Vector3.UnitZ];
        int[] faces=[2,0,4,2,4,1,2,1,5,2,5,0,3,4,0,3,1,4,3,5,1,3,0,5];
        void Triangle(Vector3 a,Vector3 b,Vector3 c,int depth)
        {
            if(depth>0){var ab=Vector3.Normalize(a+b);var bc=Vector3.Normalize(b+c);var ca=Vector3.Normalize(c+a);
                Triangle(a,ab,ca,depth-1);Triangle(ab,b,bc,depth-1);Triangle(ca,bc,c,depth-1);Triangle(ab,bc,ca,depth-1);return;}
            uint n=(uint)vertices.Count;
            foreach(var p in new[]{a,b,c})
            {
                float r=1+.10f*MathF.Sin(p.X*13+p.Z*9)+.06f*MathF.Cos(p.Y*17-p.X*5);
                vertices.Add(new(p*r,p,new(.5f+MathF.Atan2(p.Z,p.X)/(2*MathF.PI),.5f-MathF.Asin(p.Y)/MathF.PI)));
            }
            indices.AddRange([n,n+2,n+1]);
        }
        for(int f=0;f<faces.Length;f+=3)Triangle(corners[faces[f]],corners[faces[f+1]],corners[faces[f+2]],2);
        return Mesh(FragmentMeshId,vertices,indices);
    }
    private static ForwardMesh Mesh(string id,List<ForwardVertex> vertices,List<uint> indices)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(vertices)));
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(indices)));
        var mesh=new ForwardMesh(id,vertices.ToArray(),indices.ToArray(),Convert.ToHexStringLower(hash.GetHashAndReset()),"BreakingCrestRecipe/"+id);
        mesh.Validate();return mesh;
    }
}

/// <summary>One bounded opaque foam shell for the developed swash. Overlapping closed
/// lobes give its leading edge a real silhouette and diffuse body, independently of
/// the water's specular normal. Cohort residue uses absolute birth age; the moving
/// front retains its packet phase. This is authored foam, not a gas-volume simulation,
/// GPU water-contact readback, or a replacement for the Coast material History.</summary>
internal static class ShoreFoamClumpRecipe
{
    internal enum Lifecycle { Legacy, Cohort }
    internal static Lifecycle ReadLifecycle() => Environment.GetEnvironmentVariable("TIDAL_FOAM_LIFECYCLE") switch
    {
        null or "" or "Cohort" => Lifecycle.Cohort,
        "Legacy" => Lifecycle.Legacy,
        _ => throw new InvalidOperationException("TIDAL_FOAM_LIFECYCLE: Expected Legacy or Cohort.")
    };
    // One retained generation per fixed shell ID. It vanishes well before that
    // ID is reused at the next 7.5s birth, so no exposed vertex is reassigned.
    internal const float CohortMaximumAgeSeconds = 3.6f;
    internal static bool DeformationMotionEnabled
    {
        get
        {
            bool requested=Environment.GetEnvironmentVariable("TIDAL_FOAM_MOTION") switch
            {
                null or "" or "Deformation" => true,
                "Legacy" => false,
                _ => throw new InvalidOperationException("TIDAL_FOAM_MOTION: Expected Deformation or Legacy.")
            };
            // Source diagnostics intentionally omit Motion/Temporal. Do not ask
            // the renderer for a CPU correspondence attachment that is absent there.
            // Ordinary display still uses the requested deformation Motion.
            return requested && !TidalCovePipeline.ShoreLayerDiagnostic;
        }
    }
    internal const string MeshId = "shore-foam-clumps", InstanceId = "shore-foam-front";
    internal const int LobeCount = 256, LobeSides = 16, LobeRings = 3;
    internal const int LobeVertexCount = LobeSides * LobeRings + 2;
    internal const int LobeIndexCount = LobeSides * LobeRings * 6;
    internal const int StrandCount = 36, StrandSides = 14, StrandRings = 13;
    internal const int StrandVertexCount = StrandSides * StrandRings + 2;
    internal const int StrandIndexCount = StrandSides * StrandRings * 6;
    internal const int VertexCount = LobeCount * LobeVertexCount + StrandCount * StrandVertexCount;
    internal const int IndexCount = LobeCount * LobeIndexCount + StrandCount * StrandIndexCount;
    internal static readonly RenderGeometryBounds Bounds = new(new(-12, -2, -4), new(6, 1, 8));
    internal const int ClusterCount = 32, LobesPerCluster = LobeCount / ClusterCount;
    internal const float QualityWidth = 6.8f;
    private readonly record struct Lobe(float X, float FrontOffset, Vector3 Radius, float Rotation, float Seed,
        bool Residue, float Birth);
    private readonly record struct StrandPocket(float X, float Birth, float Length, float Bend,
        float Seed, float Width, float Height, float FrontOffset);
    private readonly record struct CohortNetworkNode(Vector2 Front, Vector2 Junction, Vector2 Left, Vector2 Right);
    private readonly record struct CohortNetworkPattern(int Grammar, float StemDepth, float StemSkew,
        float LeftAttach, float RightAttach, bool LeftEnabled, bool RightEnabled);
    private readonly record struct CohortSection(float Age, float Emerged, float HalfWidth,
        float RadiusY, float CenterY, float MaterialWidth);
    private static readonly int[] CohortNetworkRoots = [1, 4, 7, 9, 12, 14, 17, 20, 23, 25, 28, 30];
    private static readonly Lobe[] Lobes = CreateLobes();
    private static readonly StrandPocket[] StrandPockets = CreateStrandPockets();
    private static readonly CohortNetworkPattern[] CohortPatterns = CreateCohortPatterns();
    private static readonly float[][] CohortRingParameters = CreateCohortRingParameters();
    private static readonly Lobe[] CohortLobes = CreateCohortLobes();
    private static readonly uint[] Indices = CreateIndices();
    private readonly record struct LobeVertexTemplate(Vector3 Unit, float Ring, float Upper,
        float FixedRipple, float RippleAngle, float CrownAngle, Vector2 Uv);
    private readonly record struct LobeFrameTemplate(float Cos, float Sin, float CrownSin, float CrownCos);
    // Private immutable templates contain only shape/identity constants. Every CreateMesh still
    // owns a fresh vertex array; no returned Mesh or retained Scene frame observes scratch reuse.
    private static readonly LobeVertexTemplate[][] LobeTemplates = CreateLobeTemplates();
    private static readonly LobeVertexTemplate[][] CohortLobeTemplates = CreateLobeTemplates(CohortLobes, true);
    private static readonly LobeFrameTemplate[] LobeFrames = Lobes.Select(lobe => new LobeFrameTemplate(
        MathF.Cos(lobe.Rotation), MathF.Sin(lobe.Rotation), MathF.Sin(lobe.Seed * 23), MathF.Cos(lobe.Seed * 19))).ToArray();

    private static LobeVertexTemplate[][] CreateLobeTemplates() => CreateLobeTemplates(Lobes, false);
    private static LobeVertexTemplate[][] CreateLobeTemplates(Lobe[] lobes, bool network)
    {
        var units = new Vector3[LobeVertexCount]; units[0] = Vector3.UnitY; units[^1] = -Vector3.UnitY;
        for (int ring = 0; ring < LobeRings; ring++)
        {
            float phi = MathF.PI * (ring + 1) / (LobeRings + 1);
            for (int side = 0; side < LobeSides; side++)
            {
                float theta = MathF.Tau * side / LobeSides;
                units[1 + ring * LobeSides + side] = new(MathF.Sin(phi) * MathF.Cos(theta),
                    MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
            }
        }
        var result = new LobeVertexTemplate[LobeCount][];
        for (int i = 0; i < result.Length; i++)
        {
            var lobe = lobes[i]; var shape = result[i] = new LobeVertexTemplate[LobeVertexCount];
            // Legacy retains its accepted UV bytes. The new network selects its
            // own immutable local-distance template once; neither template is
            // reassigned while a retained vertex grows, moves or drains.
            int member = i % LobesPerCluster;
            float materialSize = member < 2 ? 1 : member < 6 ? .91f : .76f;
            float materialX = materialSize * (.070f + .025f * Random(i, 3));
            float materialZ = materialSize * (.076f + .027f * Random(i, 5));
            if (network) { materialX = lobe.Radius.X; materialZ = lobe.Radius.Z; }
            for (int vertex = 0; vertex < shape.Length; vertex++)
            {
                var unit = units[vertex]; float theta = MathF.Atan2(unit.Z, unit.X);
                shape[vertex] = new(unit, MathF.Sqrt(unit.X * unit.X + unit.Z * unit.Z), MathF.Max(unit.Y, 0),
                    .115f * MathF.Sin(theta * 3 + lobe.Seed * 13)
                        + .040f * MathF.Sin(theta * 5 - lobe.Seed * 9), theta * 2 - lobe.Seed * 17,
                    theta * 3 + lobe.Seed * 11,
                    new(unit.X * materialX / .10f + 37f * lobe.Seed,
                        unit.Z * materialZ / .10f + 29f * Random(i, 19)));
            }
        }
        return result;
    }

    private static float Random(int index, int lane)
    {
        uint n = unchecked((uint)(index + 1) * 0x9e3779b9u + (uint)(lane + 1) * 0x85ebca6bu);
        n ^= n >> 16; n *= 0x7feb352du; n ^= n >> 15; n *= 0x846ca68bu; n ^= n >> 16;
        return (n >> 8) * (1f / 16777216f);
    }
    private static float Smooth(float x, float a, float b)
    {
        float u = Math.Clamp((x - a) / (b - a), 0, 1);
        return u * u * (3 - 2 * u);
    }
    private static Lobe[] CreateLobes()
    {
        // Spend the existing shell budget on one reference-quality shore window.
        // Eight unequal bubbles overlap across several staggered depths, rather
        // than spreading four bubbles along a sparse sixteen-metre bead string.
        // Each group keeps immutable birth, radius and attached UV identities.
        var result = new Lobe[LobeCount]; var coordinates = new float[ClusterCount]; float total = 0;
        for (int i = 0; i < coordinates.Length; i++)
        { coordinates[i] = total; total += .12f + .12f * Random(i, 0); }
        float span = coordinates[^1];
        for (int i = 0; i < coordinates.Length; i++)
        {
            float x = SurfPacketRecipe.CenterX - QualityWidth * .5f + QualityWidth * coordinates[i] / span;
            // This later cohort belongs to the developed swash, not to a crest
            // nearly a metre behind it. It still stays born-world-fixed afterward.
            float birth = 5.05f + .14f * Random(i, 31);
            float scallop = -.085f + .17f * Random(i, 32);
            float skew = -.36f + .72f * Random(i, 61);
            float skewCos = MathF.Cos(skew), skewSin = MathF.Sin(skew);
            int tallMember = (int)(4 * Random(i, 62));
            int shoulderMember = (tallMember + 1 + (int)(2 * Random(i, 63))) % 4;
            int first = i * LobesPerCluster;
            // Irregular front pairs, shoulder pairs and two rear pairs. The
            // shoulders overlap both front and rear neighbours; their different
            // radii keep exposed openings without isolated pebble-sized islands.
            Vector2[] centers = [new(-.056f,-.025f), new(.062f,-.061f),
                new(-.137f,-.139f), new(.133f,-.163f),
                new(-.062f,-.222f), new(.055f,-.251f),
                new(-.110f,-.348f), new(.100f,-.379f)];
            for (int member = 0; member < LobesPerCluster; member++)
            {
                int key = first + member;
                bool residue = member >= 4;
                var center = centers[member];
                center = new(center.X * skewCos - center.Y * skewSin,
                    center.X * skewSin + center.Y * skewCos);
                // A different high shoulder in each group carries the volume;
                // small unequal neighbours connect its foot, rather than every
                // bubble occupying the same low horizontal crown.
                float radiusY = member == tallMember ? .055f + .013f * Random(key, 4)
                    : member == shoulderMember ? .042f + .013f * Random(key, 4)
                    : (residue ? .026f : .025f) + .015f * Random(key, 4);
                float size = member == tallMember ? 1.15f : member == shoulderMember ? 1.04f
                    : member < 6 ? .88f + .12f * Random(key, 64) : .78f + .15f * Random(key, 64);
                result[key] = new(x + center.X + .042f * (Random(key, 1) - .5f),
                    center.Y + scallop + .046f * (Random(key, 2) - .5f),
                    new(size * (.070f + .025f * Random(key, 3)), radiusY,
                        size * (.076f + .027f * Random(key, 5))),
                    -.65f + 1.30f * Random(key, 6), Random(key, 7), residue, birth);
            }
        }
        return result;
    }
    private static StrandPocket[] CreateStrandPockets()
    {
        // More short fine forks link unequal bubble clusters. Branches are closed
        // touching shells with independent finite thinning, not a welded fluid mesh.
        int[] roots = [1, 4, 7, 9, 12, 14, 17, 20, 23, 25, 28, 30];
        var result = new StrandPocket[roots.Length];
        for (int i = 0; i < result.Length; i++)
        {
            float seed = Random(i, 41);
            var root = Lobes[roots[i] * LobesPerCluster + 4];
            result[i] = new(root.X, root.Birth, .27f + .25f * Random(i, 42),
                -.60f + 1.2f * Random(i, 43), seed,
                .018f + .012f * Random(i, 44), .019f + .011f * Random(i, 45), root.FrontOffset);
        }
        return result;
    }
    private static Lobe[] CreateCohortLobes()
    {
        // Reallocate the same closed-shell IDs into a low swash body and pads at
        // network junctions. A pad has no bowl or perforated cap: the real holes
        // are the spaces between several connected strips below.
        var result = (Lobe[])Lobes.Clone();
        for (int group = 0; group < ClusterCount; group++)
        {
            int first = group * LobesPerCluster;
            float x = (Lobes[first].X + Lobes[first + 1].X) * .5f;
            float front = (Lobes[first].FrontOffset + Lobes[first + 1].FrontOffset) * .5f;
            for (int member = 0; member < LobesPerCluster; member++)
            {
                int id = first + member; var old = Lobes[id];
                if (member < 4)
                {
                    // One larger off-centre piece carries several unequal small
                    // contacting shoulders. Alternate fan and chain layouts,
                    // rather than repeating the same front/rear pair grid.
                    float turn = -.75f + 1.5f * Random(group, 81);
                    float angle = turn + member * (group % 3 == 0 ? 1.08f : .73f);
                    float reach = member == 0 ? 0 : .045f + .037f * member;
                    float size = member == 0 ? 1.18f + .18f * Random(id, 73)
                        : .49f + .39f * Random(id, 73);
                    var offset = new Vector2(MathF.Sin(angle) * reach,
                        -.045f - (1 - MathF.Cos(angle)) * reach);
                    result[id] = old with { X = x + offset.X,
                        FrontOffset = front + offset.Y,
                        Radius = new(size * (.095f + .020f * Random(id, 73)),
                            size * (.014f + .004f * Random(id, 74)), size * (.105f + .022f * Random(id, 75))) };
                }
                else if (member == 4)
                    result[id] = old with { X = x, FrontOffset = front - .055f,
                        Radius = new(.115f + .025f * Random(id, 73), .014f + .005f * Random(id, 74),
                            .115f + .035f * Random(id, 75)) };
                else
                    result[id] = old with { Radius = new(.065f + .035f * Random(id, 73),
                        .010f + .008f * Random(id, 74), .031f + .025f * Random(id, 75)) };
            }
        }
        return result;
    }
    private static CohortNetworkPattern[] CreateCohortPatterns()
    {
        // These are different connection grammars, not twelve copies of a Y
        // perturbed at each seed. Closed slots stay allocated when a side is absent.
        int[] grammars = [0, 2, 1, 3, 1, 0, 3, 2, 0, 1, 2, 3];
        var patterns = new CohortNetworkPattern[StrandPockets.Length];
        for (int i = 0; i < patterns.Length; i++)
        {
            int grammar = grammars[i]; float seed = Random(i, 82);
            float depth = grammar switch { 0 => .24f + .14f * seed, 1 => .48f + .28f * seed,
                2 => .73f + .20f * seed, _ => .36f + .22f * seed };
            float skew = grammar == 2 ? (i % 2 == 0 ? 1 : -1) * (.10f + .09f * seed)
                : (seed - .5f) * .15f;
            float left = grammar switch { 0 => .38f + .18f * seed, 1 => .54f + .18f * seed,
                2 => .22f + .24f * seed, _ => .65f + .15f * seed };
            float right = grammar switch { 0 => .82f + .13f * seed, 1 => .87f + .10f * seed,
                2 => .73f + .20f * seed, _ => .39f + .16f * seed };
            patterns[i] = new(grammar, depth, skew, left, right,
                grammar != 3 || i % 2 == 0, grammar != 2 && (grammar != 3 || i % 2 != 0));
        }
        return patterns;
    }
    private static float[][] CreateCohortRingParameters()
    {
        var result = new float[StrandCount][];
        for (int strand = 0; strand < result.Length; strand++)
        {
            var rings = result[strand] = new float[StrandRings];
            float a = -.28f + .56f * Random(strand, 83), b = -.35f + .70f * Random(strand, 84);
            // du/dt >= 1-|a|-|b| > .37. The fixed monotonically ordered
            // parameters spend the thirteen rings differently on each carrier.
            for (int ring = 0; ring < rings.Length; ring++)
            {
                float t = (float)ring / (rings.Length - 1);
                rings[ring] = ring == 0 ? 0 : ring == rings.Length - 1 ? 1
                    : t + a * MathF.Sin(MathF.Tau * t) / MathF.Tau + b * MathF.Sin(MathF.PI * t) / MathF.PI;
            }
        }
        return result;
    }
    private static bool CohortBranchEnabled(int strand)
    {
        var pattern = CohortPatterns[strand / 3];
        return strand % 3 == 0 || (strand % 3 == 1 ? pattern.LeftEnabled : pattern.RightEnabled);
    }
    private static float CohortBranchDelay(int strand)
    {
        if (strand % 3 == 0) return 0;
        var pattern = CohortPatterns[strand / 3];
        return pattern.Grammar == 0 ? .04f + .11f * Random(strand, 85)
            : .12f + .28f * Random(strand, 85);
    }
    private static int CohortNetworkPocket(float x)
    {
        int best = 0; float distance = float.PositiveInfinity;
        for (int i = 0; i < StrandPockets.Length; i++)
        {
            float next = MathF.Abs(x - StrandPockets[i].X);
            if (next < distance) { best = i; distance = next; }
        }
        return best;
    }
    private static Vector2 CohortNetworkFront(int pocketIndex, WorldTerrainHeight ground)
    {
        var pocket = StrandPockets[pocketIndex];
        var path = SurfPacketRecipe.CrestPath(pocket.X, pocket.Birth);
        // Member 4 now carries the retained front. Use its old group's leading
        // body position, without attaching a born strip to a later wave.
        int group = CohortNetworkGroup(pocketIndex);
        var body = CohortLobes[group * LobesPerCluster + 4];
        return new(pocket.X, ShelfLimit(ground, pocket.X, path.Z + 3.34f) + body.FrontOffset);
    }
    private static int CohortNetworkGroup(int pocketIndex)
        => CohortNetworkRoots[pocketIndex];
    private static CohortNetworkNode[] CreateCohortNetworkNodes(WorldTerrainHeight ground)
    {
        var fronts = new Vector2[StrandPockets.Length];
        for (int i = 0; i < fronts.Length; i++) fronts[i] = CohortNetworkFront(i, ground);
        var nodes = new CohortNetworkNode[fronts.Length];
        Vector2 Rear(int index, int neighbour)
        {
            Vector2 other = neighbour >= 0 && neighbour < fronts.Length ? fronts[neighbour]
                : fronts[index] + new Vector2(neighbour < index ? -.42f : .42f, 0);
            int edge = neighbour >= 0 && neighbour < fronts.Length ? Math.Min(index, neighbour) : index;
            float seed = Random(edge, 76);
            float weight = .24f + .52f * seed;
            // Both owners select the same edge endpoint, even when the blend
            // favours one front. Unequal edge depths make open spaces unequal.
            var a = neighbour >= 0 && neighbour < fronts.Length ? fronts[Math.Min(index, neighbour)] : fronts[index];
            var b = neighbour >= 0 && neighbour < fronts.Length ? fronts[Math.Max(index, neighbour)] : other;
            var seat = Vector2.Lerp(a, b, weight);
            var rear = seat + new Vector2(0, -(.52f + .72f * Random(edge, 86)));
            // Spend depth only where the original exposed-ground shelf supports
            // a born strip. This is the immutable terrain field, not a guessed
            // moving GPU water height. BirthWashSupport is still applied below.
            if (ground.Sample(new(rear.X, 0, rear.Y)) < .06f)
            {
                var low = rear; var high = seat;
                for (int step = 0; step < 12; step++)
                {
                    var middle = (low + high) * .5f;
                    if (ground.Sample(new(middle.X, 0, middle.Y)) < .06f) low = middle; else high = middle;
                }
                rear = high;
            }
            return rear;
        }
        for (int i = 0; i < nodes.Length; i++)
        {
            var front = fronts[i]; var pattern = CohortPatterns[i];
            var junction = front + new Vector2(pattern.StemSkew, -pattern.StemDepth);
            var left = Rear(i, i - 1); var right = Rear(i, i + 1);
            if (pattern.Grammar == 0)
                left = Vector2.Lerp(front, junction, pattern.LeftAttach) + new Vector2(-(.18f + .13f * Random(i, 87)), -.14f);
            if (pattern.Grammar == 3)
            {
                left = Vector2.Lerp(front, junction, pattern.LeftAttach) + new Vector2(-(.21f + .18f * Random(i, 87)), -.17f);
                right = Vector2.Lerp(front, junction, pattern.RightAttach) + new Vector2(.18f + .22f * Random(i, 88), -.27f);
            }
            nodes[i] = new(front, junction, left, right);
        }
        return nodes;
    }
    private static (Vector2 Position, Vector2 Tangent) CohortNetworkCurve(
        int pocketIndex, int branch, float u, CohortNetworkNode[] nodes)
    {
        var node = nodes[pocketIndex];
        var pattern = CohortPatterns[pocketIndex];
        Vector2 start = branch == 0 ? node.Front : CohortNetworkCurve(pocketIndex, 0,
            branch == 1 ? pattern.LeftAttach : pattern.RightAttach, nodes).Position;
        Vector2 end = branch == 0 ? node.Junction : branch == 1 ? node.Left : node.Right;
        var delta = end - start;
        var across = Vector2.Normalize(new(-delta.Y, delta.X));
        float angle = MathF.PI * u;
        int strand = pocketIndex * 3 + branch;
        float bend = (branch == 0 ? .065f : .090f) * (2 * Random(strand, 77) - 1);
        float skew = .055f * (2 * Random(strand, 89) - 1);
        float pulse = MathF.Sin(angle), pulseRate = MathF.PI * MathF.Cos(angle);
        float shape = bend + skew * (2 * u - 1);
        // Side arms start at different real positions of the curved main stem.
        // The finite tangent has a nonzero along component on every branch.
        return (start + delta * u + across * (shape * pulse * pulse),
            delta + across * (2 * shape * pulse * pulseRate + 2 * skew * pulse * pulse));
    }
    internal static (int Strand, float U) CohortNetworkPadCarrier(int lobe)
    {
        if ((uint)lobe >= LobeCount || lobe % LobesPerCluster < 4)
            throw new ArgumentOutOfRangeException(nameof(lobe));
        int member = lobe % LobesPerCluster;
        int pocket = CohortNetworkPocket(Lobes[lobe].X), branch = member <= 5 ? 0 : member - 5;
        if (!CohortBranchEnabled(pocket * 3 + branch))
            branch = CohortPatterns[pocket].LeftEnabled ? 1 : 2;
        float u = member == 4 ? .10f + .28f * Random(lobe, 78)
            : member == 5 ? .42f + .40f * Random(lobe, 78) : .14f + .71f * Random(lobe, 78);
        return (pocket * 3 + branch, u);
    }
    private static float CohortNetworkMaterialWidth(int strand, float u)
    {
        float seed = Random(strand, 51); var pattern = CohortPatterns[strand / 3];
        bool main = strand % 3 == 0;
        float width = pattern.Grammar switch
        {
            0 => main ? .043f + .018f * seed : .030f + .021f * seed,
            1 => main ? .032f + .018f * seed : .024f + .017f * seed,
            2 => main ? .025f + .019f * seed : .029f + .020f * seed,
            _ => main ? .029f + .023f * seed : .021f + .020f * seed
        };
        // Continuous wide-short patches, slender ribbons and asymmetric lobes
        // replace the same two swollen beads previously repeated on every arm.
        float body = pattern.Grammar switch
        {
            0 => .68f + .65f * CompactBell(u, .32f + .18f * seed, .48f),
            1 => .51f + .68f * CompactBell(u, .18f + .34f * seed, .34f)
                + .24f * CompactBell(u, .83f, .16f),
            2 => .73f + .33f * CompactBell(u, .67f - .39f * seed, .43f),
            _ => .38f + .76f * CompactBell(u, .24f + .49f * seed, .27f)
                + .20f * CompactBell(u, .19f, .12f) + .16f * CompactBell(u, .88f, .14f)
        };
        return width * body;
    }
    private static CohortSection CohortNetworkSection(int strand, float u, float elapsed,
        WorldTerrainHeight ground, CohortNetworkNode[] nodes, float supportLimit = 1)
    {
        var pocket = StrandPockets[strand / 3]; float seed = Random(strand, 51);
        float birth = pocket.Birth + CohortBranchDelay(strand);
        float age = CohortAge(elapsed, pocket.Birth) - (birth - pocket.Birth);
        float born = Smooth(age, .22f * u, .28f + .22f * u);
        int neckRing = 3 + (int)MathF.Floor(5 * seed); float secondSeed = Random(strand, 55);
        int gapRings = 3 + (int)MathF.Floor(2 * secondSeed);
        int secondRing = neckRing < 6 ? neckRing + gapRings : neckRing - gapRings;
        float neck = CohortRingParameters[strand][neckRing], secondNeck = CohortRingParameters[strand][secondRing];
        float nearNeck = 1 - Smooth(MathF.Abs(u - neck), .075f, .20f);
        float nearSecondNeck = 1 - Smooth(MathF.Abs(u - secondNeck), .065f, .18f);
        float localAge = age + .20f * Smooth(u, .25f, .90f) + .06f * MathF.Max(nearNeck, nearSecondNeck);
        float gone = 1 - Smooth(localAge, 2.60f + .20f * seed,
            3.20f + (CohortMaximumAgeSeconds - 3.20f) * seed);
        float contact = CohortBranchEnabled(strand)
            ? BirthWashSupport(ground, CohortNetworkCurve(strand / 3, strand % 3, u, nodes).Position, pocket.Birth) : 0;
        float thin = 1 - .88f * nearNeck * Smooth(age, .40f + .2f * seed, .95f + .2f * seed);
        thin *= 1 - .78f * nearSecondNeck * Smooth(age, .72f + .28f * secondSeed, 1.28f + .25f * secondSeed);
        // Keep the accepted thinning first. A later finite cut gives the low
        // network time to drain before necks split into retained fragments.
        float cut = 1 - nearNeck * Smooth(age, 1.60f + .25f * seed, 2.40f + .25f * seed);
        cut *= 1 - nearSecondNeck * Smooth(age, 2.00f + .22f * secondSeed, 2.80f + .20f * secondSeed);
        float emerged = MathF.Min(born * gone * contact * cut, supportLimit);
        float tipScale = 1 - .45f * Smooth(u, .80f, 1);
        float materialWidth = CohortNetworkMaterialWidth(strand, u);
        float widthDrain = 1 - .35f * Smooth(age, .75f, 2.40f), heightDrain = 1 - .30f * Smooth(age, .70f, 2.40f);
        float halfWidth = (.004f + materialWidth * thin * emerged * widthDrain) * tipScale;
        float height = strand % 3 == 0 ? .011f + .007f * seed : .008f + .006f * seed;
        // Drain the vertical section with its width. Narrow necks retain their
        // low wash seat, but no longer leave a tall rod after losing most width.
        float radiusY = (.003f + height * (.55f + .72f * CompactBell(u, .24f + .35f * seed, .30f)) * emerged * heightDrain)
            * tipScale * thin * widthDrain;
        float buried = 1 - emerged, seatDrain = 1 - .45f * Smooth(age, .70f, 2.40f);
        float centerY = radiusY - .008f + .03f * emerged * seatDrain - .30f * buried * buried;
        return new(age, emerged, halfWidth, radiusY, centerY, materialWidth);
    }
    private static (Vector3 Surface, Vector3 Center) CohortCarrierTriangle(
        ForwardVertex[] vertices, Vector3[] centers, int strand, float u, float angle)
    {
        float clamped = Math.Clamp(u, 0, 1); var rings = CohortRingParameters[strand];
        int low = 0;
        while (low < StrandRings - 2 && clamped > rings[low + 1]) low++;
        float along = (clamped - rings[low]) / (rings[low + 1] - rings[low]);
        if (angle < 0) angle += MathF.Tau;
        float side = angle * StrandSides / MathF.Tau, floor = MathF.Floor(side);
        int lowerSide = (int)floor % StrandSides, nextSide = (lowerSide + 1) % StrandSides;
        float across = side - floor;
        int start = LobeCount * LobeVertexCount + strand * StrandVertexCount + 1 + low * StrandSides;
        var a = vertices[start + lowerSide].Position;
        var an = vertices[start + nextSide].Position;
        var b = vertices[start + StrandSides + lowerSide].Position;
        var bn = vertices[start + StrandSides + nextSide].Position;
        // The two actual fixed triangles are (a,b,an) and (an,b,bn).
        // Bilinear interpolation would return a different surface on this quad.
        Vector3 surface = along + across <= 1 ? a + (b - a) * along + (an - a) * across
            : bn + (an - bn) * (1 - along) + (b - bn) * (1 - across);
        return (surface, Vector3.Lerp(centers[strand * StrandRings + low],
            centers[strand * StrandRings + low + 1], along));
    }
    private static Vector2 RearTransport(float phase, float birth, float seed)
    {
        float age = MathF.Max(0, phase - birth);
        // Bounded smooth backwash drift belongs to the born foam, not to the
        // advancing crest. There is no GPU FFT readback or fluid advection claim.
        float travel = age * age / (age + .45f);
        return new((seed - .5f) * .024f * travel, -(.055f + .028f * seed) * travel);
    }
    private static float CohortAge(float elapsed, float birth)
    {
        double age = (double)elapsed - birth;
        if (age < 0) return (float)age; // No pre-existing foam at the initial clock.
        double cycle = Math.Floor(age / SurfPacketRecipe.PeriodSeconds);
        return (float)(age - cycle * SurfPacketRecipe.PeriodSeconds);
    }
    private static Vector2 CohortTransport(float age, float seed)
    {
        age = MathF.Max(0, age);
        float travel = age * age / (age + .45f);
        return new((seed - .5f) * .024f * travel, -(.055f + .028f * seed) * travel);
    }
    private static float CompactBell(float x, float center, float radius)
    {
        float u = (x - center) / radius;
        float h = MathF.Max(0, 1 - u * u);
        return h * h * h;
    }
    private static (Vector2 Position, Vector2 Tangent) MainStrandCurve(
        StrandPocket pocket, Vector2 origin, float length, float u)
    {
        float a = MathF.PI * u, sin = MathF.Sin(a), cos = MathF.Cos(a);
        float direction = pocket.Bend < 0 ? -1 : 1;
        float wave = 2 * a + pocket.Seed * 11;
        float along = .032f * length * MathF.Sin(wave) * sin;
        float alongRate = .032f * length * MathF.PI * (2 * MathF.Cos(wave) * sin + MathF.Sin(wave) * cos);
        float bendWave = 2 * a + pocket.Seed * 17;
        float cross = .032f * MathF.Sin(bendWave) * sin + .025f * direction * sin;
        float crossRate = MathF.PI * (.032f * (2 * MathF.Cos(bendWave) * sin
            + MathF.Sin(bendWave) * cos) + .025f * direction * cos);
        float seaward = .075f + .09f * pocket.Seed;
        // The born network follows the shore shelf instead of the later incoming
        // crest. Its X rate keeps one sign: the .032*3*pi relative perturbation is smaller
        // than one, including the outer Bounds restriction.
        return (origin + new Vector2(direction * (length * u + along), -seaward * u + cross),
            new(direction * (length + alongRate), -seaward + crossRate));
    }
    private static float BirthWashSupport(WorldTerrainHeight ground, Vector2 point, float birth)
    {
        var path = SurfPacketRecipe.CrestPath(point.X, birth);
        float q = point.Y - path.Z, dx = point.X - SurfPacketRecipe.CenterX;
        float width = Smooth((100 - dx * dx) / 64, 0, 1);
        float band = Smooth(q, .7f, 1.5f) * (1 - Smooth(q, 3.4f, 4.6f));
        float y = ground.Sample(new(point.X, 0, point.Y));
        float land = Smooth(y, ShoreWashRecipe.GroundStart, ShoreWashRecipe.GroundFull)
            * (1 - Smooth(y, ShoreWashRecipe.GroundFadeStart, ShoreWashRecipe.GroundEnd));
        // Geometry is restricted to the exposed ground shelf. A long seaward tube
        // would disappear under the separate GPU wave, or float above an invented
        // water height. The GPU surface and transported mean age are not sampled.
        float exposedShelf = Smooth(y, -.02f, .04f) * (1 - Smooth(y, .30f, .38f));
        return Smooth(width * band * land, .88f, .97f) * exposedShelf;
    }
    private static void AppendStrands(ForwardVertex[] vertices, float phase, WorldTerrainHeight ground,
        float elapsed, Lifecycle lifecycle, CohortNetworkNode[]? networkNodes = null, Vector3[]? carrierCenters = null)
    {
        bool cohort = lifecycle == Lifecycle.Cohort;
        for (int strand = 0; strand < StrandCount; strand++)
        {
            int pocketIndex = strand / 3, branch = strand % 3;
            var pocket = StrandPockets[pocketIndex];
            float seed = Random(strand, 51), birth = pocket.Birth + (branch == 0 ? 0 : .12f + .15f * seed);
            var path = SurfPacketRecipe.CrestPath(pocket.X, pocket.Birth);
            float frontZ = ShelfLimit(ground, pocket.X, path.Z + 3.34f) + pocket.FrontOffset;
            var birthOrigin = new Vector2(pocket.X, frontZ);
            float pocketAge = cohort ? CohortAge(elapsed, pocket.Birth) : phase - pocket.Birth;
            var travel = cohort ? CohortTransport(pocketAge, pocket.Seed) : RearTransport(phase, pocket.Birth, pocket.Seed);
            var origin = birthOrigin + travel;
            float direction = pocket.Bend < 0 ? -1 : 1;
            // Reserve space for side branches, outline ripple and cross-section.
            float edgeRoom = direction < 0 ? pocket.X + 12 : 6 - pocket.X;
            float length = MathF.Min(pocket.Length, MathF.Max(.12f, edgeRoom - .65f));
            float attach = .27f + .32f * seed;
            float branchReach = (branch == 1 ? -1 : 1) * (.14f + .11f * Random(strand, 52));
            float branchDepth = (branch == 1 ? -1 : 1) * (.16f + .14f * Random(strand, 54));
            float width = cohort ? (branch == 0 ? .058f + .025f * seed : .032f + .024f * seed)
                : pocket.Width * (branch == 0 ? 1 : .56f + .20f * seed);
            float height = cohort ? (branch == 0 ? .011f + .007f * seed : .008f + .006f * seed)
                : pocket.Height * (branch == 0 ? 1 : .75f + .15f * seed);
            float neck = (3 + MathF.Floor(5 * seed)) / (StrandRings - 1);
            // Independent unequal necks break the swollen body into several retained
            // pieces. Centres stay on existing rings; wider smooth shoulders may
            // overlap through finite products. No vertex is added, removed,
            // reattached to the later front or reindexed.
            float secondSeed = Random(strand, 55);
            float neckGap = (3 + MathF.Floor(2 * secondSeed)) / (StrandRings - 1);
            float secondNeck = neck < .5f ? neck + neckGap : neck - neckGap;
            int first = LobeCount * LobeVertexCount + strand * StrandVertexCount;
            var attached = MainStrandCurve(pocket, origin, length, attach).Position;
            var birthAttached = cohort ? MainStrandCurve(pocket, birthOrigin, length, attach).Position : attached;
            (Vector2 Position, Vector2 Tangent) Curve(float u, bool atBirth = false)
            {
                if (cohort)
                {
                    var network = CohortNetworkCurve(pocketIndex, branch, u, networkNodes
                        ?? throw new InvalidOperationException("TIDAL_FOAM_NETWORK: missing born layout"));
                    return (network.Position + (atBirth ? Vector2.Zero : travel), network.Tangent);
                }
                if (branch == 0) return MainStrandCurve(pocket, atBirth ? birthOrigin : origin, length, u);
                float a = MathF.PI * u, sin = MathF.Sin(a), cos = MathF.Cos(a);
                float side = .016f * MathF.Sin(2 * a + seed * 13) * sin;
                float sideRate = .016f * MathF.PI * (2 * MathF.Cos(2 * a + seed * 13) * sin
                    + MathF.Sin(2 * a + seed * 13) * cos);
                float along = .016f * MathF.Sin(2 * a + seed * 7) * sin;
                float alongRate = .016f * MathF.PI * (2 * MathF.Cos(2 * a + seed * 7) * sin
                    + MathF.Sin(2 * a + seed * 7) * cos);
                return ((atBirth ? birthAttached : attached) + new Vector2(branchReach * u + side, branchDepth * u + along),
                    new(branchReach + sideRate, branchDepth + alongRate));
            }
            Vector3 Section(float u, int start, bool cap)
            {
                var curve = Curve(u);
                var across = Vector2.Normalize(new(-curve.Tangent.Y, curve.Tangent.X));
                if (cohort)
                {
                    // These are the accepted V19 branch sections. The same state
                    // also supports the small attached pads below, so a neck cut
                    // cannot leave its independently clocked white disk behind.
                    var state = CohortNetworkSection(strand, u, elapsed, ground, networkNodes!);
                    float cohortMaterialLength = Vector2.Distance(Curve(0, atBirth: true).Position, Curve(1, atBirth: true).Position);
                    float cohortU = u * cohortMaterialLength / .10f + 43 * seed, cohortV = 31 * Random(strand, 53);
                    Vector3 cohortCenter = new(curve.Position.X,
                        ground.Sample(new(curve.Position.X, 0, curve.Position.Y)) + state.CenterY, curve.Position.Y);
                    if (cap) { vertices[start] = new(cohortCenter, Vector3.UnitY, new(cohortU, cohortV)); return cohortCenter; }
                    if (carrierCenters is not null)
                        carrierCenters[strand * StrandRings + (start - first - 1) / StrandSides] = cohortCenter;
                    for (int side = 0; side < StrandSides; side++)
                    {
                        float theta = MathF.Tau * side / StrandSides;
                        float ripple = 1 + .06f * MathF.Sin(theta * 3 + seed * 17 + u * 13)
                            + .035f * MathF.Sin(theta * 2 - seed * 11 + u * 7);
                        var point = curve.Position + across * (MathF.Cos(theta) * state.HalfWidth * ripple);
                        float y = ground.Sample(new(point.X, 0, point.Y)) + state.CenterY + MathF.Sin(theta) * state.RadiusY;
                        vertices[start + side] = new(new(point.X, y, point.Y), Vector3.UnitY,
                            new(cohortU, cohortV + MathF.Cos(theta) * state.MaterialWidth / .10f));
                    }
                    return cohortCenter;
                }
                // Preserve the historical Legacy arithmetic and lifecycle path.
                float age = cohort ? pocketAge - (birth - pocket.Birth) : phase - birth;
                float born = cohort ? Smooth(age, .22f * u, .28f + .22f * u)
                    : Smooth(phase, birth + .22f * u, birth + .28f + .22f * u);
                float nearNeck = 1 - Smooth(MathF.Abs(u - neck), .075f, .20f);
                float nearSecondNeck = 1 - Smooth(MathF.Abs(u - secondNeck), .065f, .18f);
                // The same birth age drains tips and weakened neck shoulders first.
                // A stable spatial advance changes neither the curve nor attached UV.
                float localAge = age + .20f * Smooth(u, .25f, .90f)
                    + .06f * MathF.Max(nearNeck, nearSecondNeck);
                float gone = cohort ? 1 - Smooth(localAge, 2.60f + .20f * seed,
                        3.20f + (CohortMaximumAgeSeconds - 3.20f) * seed)
                    : 1 - Smooth(localAge, 2.10f + .1f * seed, 2.62f + .15f * seed);
                // Legacy hides all closed sections at the packet seam. Cohort
                // fragments instead disappear by their independent born age.
                if (!cohort) gone *= 1 - Smooth(phase, 7.10f, 7.45f);
                // New cohorts retain their original shelf support. Later motion is
                // bounded authored backwash; R6 still resolves real GPU submersion.
                float contact = BirthWashSupport(ground, cohort ? Curve(u, atBirth: true).Position : curve.Position, pocket.Birth);
                float thin = 1 - .88f * nearNeck * Smooth(age, .40f + .2f * seed, .95f + .2f * seed);
                thin *= 1 - .78f * nearSecondNeck * Smooth(age,
                    .72f + .28f * secondSeed, 1.28f + .25f * secondSeed);
                float cut = 1 - nearNeck * Smooth(age, .98f + .25f * seed, 1.50f + .25f * seed);
                cut *= 1 - nearSecondNeck * Smooth(age,
                    1.42f + .22f * secondSeed, 2.08f + .20f * secondSeed);
                float emerged = born * gone * contact * cut;
                float body = .42f + .75f * CompactBell(u, .15f + .20f * seed, .21f)
                    + .62f * CompactBell(u, .65f - .20f * seed, .26f);
                // The attached root keeps its full join. The final fifth narrows
                // continuously into the ground rather than ending in a full disk.
                float tipScale = 1 - (cohort ? .45f : .85f) * Smooth(u, .80f, 1);
                float widthDrain = cohort ? 1 - .35f * Smooth(age, .75f, 2.40f) : 1;
                float heightDrain = cohort ? 1 - .30f * Smooth(age, .70f, 2.40f) : 1;
                float halfWidth = cohort ? (.004f + width * body * thin * emerged * widthDrain) * tipScale
                    : (.004f + width * body * thin * emerged) * tipScale;
                float radiusY = cohort ? (.003f + height * (.55f + .72f * CompactBell(u, .24f + .35f * seed, .30f)) * emerged * heightDrain) * tipScale
                    : (.003f + height * (.55f + .72f * CompactBell(u, .24f + .35f * seed, .30f)) * emerged) * tipScale;
                // A finite 3cm authored Film seat follows this same emergence.
                // The full body's underside remains under the developed wash;
                // neck cuts lower the entire section through terrain as it drains.
                // Birth-fixed curves are retained; no later crest reattachment.
                float buried = 1 - emerged;
                float seatDrain = cohort ? 1 - .45f * Smooth(age, .70f, 2.40f) : 1;
                float centerY = cohort ? radiusY - .008f + .03f * emerged * seatDrain - .30f * buried * buried
                    : radiusY - .008f + .03f * emerged - .30f * buried * buried;
                float materialLength = cohort ? Vector2.Distance(Curve(0, atBirth: true).Position, Curve(1, atBirth: true).Position)
                    : branch == 0 ? pocket.Length : .85f + .65f * seed;
                float uvU = u * materialLength / .10f + 43 * seed;
                float uvV = 31 * Random(strand, 53);
                Vector3 center = new(curve.Position.X,
                    ground.Sample(new(curve.Position.X, 0, curve.Position.Y)) + centerY, curve.Position.Y);
                if (cap)
                {
                    vertices[start] = new(center, Vector3.UnitY, new(uvU, uvV));
                    return center;
                }
                for (int side = 0; side < StrandSides; side++)
                {
                    float theta = MathF.Tau * side / StrandSides;
                    float ripple = 1 + .06f * MathF.Sin(theta * 3 + seed * 17 + u * 13)
                        + .035f * MathF.Sin(theta * 2 - seed * 11 + u * 7);
                    float offset = MathF.Cos(theta) * halfWidth * ripple;
                    var point = curve.Position + across * offset;
                    float y = ground.Sample(new(point.X, 0, point.Y)) + centerY
                        + MathF.Sin(theta) * radiusY;
                    vertices[start + side] = new(new(point.X, y, point.Y), Vector3.UnitY,
                        new(uvU, uvV + MathF.Cos(theta) * width * body / .10f));
                }
                return center;
            }
            Section(0, first, true);
            for (int ring = 0; ring < StrandRings; ring++)
                Section(cohort ? CohortRingParameters[strand][ring] : (float)ring / (StrandRings - 1),
                    first + 1 + ring * StrandSides, false);
            Section(1, first + StrandVertexCount - 1, true);
        }
    }
    private static uint[] CreateIndices()
    {
        var indices = new uint[IndexCount]; int at = 0;
        for (uint lobe = 0; lobe < LobeCount; lobe++)
        {
            uint start = lobe * LobeVertexCount;
            for (uint side = 0; side < LobeSides; side++)
            {
                uint next = (side + 1) % LobeSides;
                indices[at++] = start; indices[at++] = start + 1 + next; indices[at++] = start + 1 + side;
                for (uint ring = 0; ring < LobeRings - 1; ring++)
                {
                    uint a = start + 1 + ring * LobeSides + side, an = start + 1 + ring * LobeSides + next;
                    uint b = a + LobeSides, bn = an + LobeSides;
                    indices[at++] = a; indices[at++] = an; indices[at++] = b;
                    indices[at++] = an; indices[at++] = bn; indices[at++] = b;
                }
                uint bottom = start + LobeVertexCount - 1, last = start + 1 + (LobeRings - 1) * LobeSides;
                indices[at++] = bottom; indices[at++] = last + side; indices[at++] = last + next;
            }
        }
        for (uint strand = 0; strand < StrandCount; strand++)
        {
            uint start = LobeCount * LobeVertexCount + strand * StrandVertexCount;
            for (uint side = 0; side < StrandSides; side++)
            {
                uint next = (side + 1) % StrandSides;
                indices[at++] = start; indices[at++] = start + 1 + side; indices[at++] = start + 1 + next;
                for (uint ring = 0; ring < StrandRings - 1; ring++)
                {
                    uint a = start + 1 + ring * StrandSides + side, an = start + 1 + ring * StrandSides + next;
                    uint b = a + StrandSides, bn = an + StrandSides;
                    indices[at++] = a; indices[at++] = b; indices[at++] = an;
                    indices[at++] = an; indices[at++] = b; indices[at++] = bn;
                }
                uint bottom = start + StrandVertexCount - 1, last = start + 1 + (StrandRings - 1) * StrandSides;
                indices[at++] = bottom; indices[at++] = last + next; indices[at++] = last + side;
            }
        }
        if (at != indices.Length) throw new InvalidOperationException("Shore foam topology count differs.");
        return indices;
    }
    private static float ShelfLimit(WorldTerrainHeight ground, float x, float proposedZ)
    {
        // A conservative .30m shelf limit precedes the shader's .35-.50 land fade.
        // This reads the same immutable triangle ground field, not a smoothed analytic
        // substitute. It constrains authored foam; it does not certify GPU FFT contact.
        if (ground.Sample(new(x, 0, proposedZ)) <= .30f) return proposedZ;
        float near = proposedZ - 8f, far = proposedZ;
        for (int i = 0; i < 12; i++)
        {
            float middle = (near + far) * .5f;
            if (ground.Sample(new(x, 0, middle)) > .30f) far = middle; else near = middle;
        }
        return near;
    }
    internal static ForwardMesh CreateMesh(float elapsed, WorldTerrainHeight ground)
        => CreateMesh(elapsed, ground, ReadLifecycle());
    internal static ForwardMesh CreateMesh(float elapsed, WorldTerrainHeight ground, Lifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(ground);
        if (lifecycle is not (Lifecycle.Legacy or Lifecycle.Cohort)) throw new ArgumentOutOfRangeException(nameof(lifecycle));
        float phase = SurfPacketRecipe.PhaseSeconds(elapsed);
        bool cohort = lifecycle == Lifecycle.Cohort;
        var networkNodes = cohort ? CreateCohortNetworkNodes(ground) : null;
        float clock = Smooth(phase, 3.5f, 4.3f) * (1 - Smooth(phase, 6.3f, 7.3f));
        var vertices = new ForwardVertex[VertexCount];
        var carrierCenters = cohort ? new Vector3[StrandCount * StrandRings] : null;
        // Generate the real support triangles once. Attached shells sample these
        // vertices rather than reconstruct an analytic surface between rings.
        if (cohort) AppendStrands(vertices, phase, ground, elapsed, lifecycle, networkNodes, carrierCenters);
        for (int i = 0; i < Lobes.Length; i++)
        {
            var lobe = (cohort ? CohortLobes : Lobes)[i]; float x = lobe.X;
            float supportPhase = lobe.Residue ? lobe.Birth : phase;
            var path = SurfPacketRecipe.CrestPath(x, supportPhase);
            float frontZ = ShelfLimit(ground, x, path.Z + 3.34f);
            float z = frontZ + lobe.FrontOffset;
            var birthPoint = new Vector2(x, z);
            Vector2? networkTangent = null;
            int carrierStrand = -1; float carrierU = 0, carrierLength = 1, carrierExtent = 0;
            float carrierMaterialWidth = 0, carrierMaterialU = 0, carrierMaterialV = 0;
            var carrierTravel = Vector2.Zero;
            if (cohort && lobe.Residue)
            {
                var carrier = CohortNetworkPadCarrier(i); carrierStrand = carrier.Strand; carrierU = carrier.U;
                int pocketIndex = carrierStrand / 3, branch = carrierStrand % 3;
                var attached = CohortNetworkCurve(pocketIndex, branch, carrierU, networkNodes!);
                birthPoint = attached.Position;
                x = birthPoint.X; z = birthPoint.Y; networkTangent = attached.Tangent;
                carrierLength = Vector2.Distance(CohortNetworkCurve(pocketIndex, branch, 0, networkNodes!).Position,
                    CohortNetworkCurve(pocketIndex, branch, 1, networkNodes!).Position);
                // Leave room before either real endpoint, without an animated
                // clamp wall. These are fixed born local distances, not a LOD.
                carrierExtent = MathF.Min(lobe.Radius.X, .8f * carrierLength * MathF.Min(carrierU, 1 - carrierU));
                var pocket = StrandPockets[pocketIndex];
                carrierTravel = CohortTransport(CohortAge(elapsed, pocket.Birth), pocket.Seed);
                carrierMaterialWidth = CohortNetworkMaterialWidth(carrierStrand, carrierU);
                carrierMaterialU = carrierU * carrierLength / .10f + 43 * Random(carrierStrand, 51);
                carrierMaterialV = 31 * Random(carrierStrand, 53);
            }
            bool retained = cohort && lobe.Residue;
            float age = retained ? CohortAge(elapsed, lobe.Birth) : phase - lobe.Birth;
            if (lobe.Residue)
            {
                var travel = carrierStrand >= 0 ? carrierTravel
                    : retained ? CohortTransport(age, lobe.Seed) : RearTransport(phase, lobe.Birth, lobe.Seed);
                x += travel.X; z += travel.Y;
            }
            float grown, ownLife = 0;
            if (retained)
            {
                float birthSupport = BirthWashSupport(ground, birthPoint, lobe.Birth);
                float born = Smooth(age, -.08f, .26f);
                float drained = 1 - .22f * Smooth(age, .65f, 1.90f);
                float gone = 1 - Smooth(age, 2.20f + .35f * lobe.Seed,
                    3.15f + (CohortMaximumAgeSeconds - 3.15f) * lobe.Seed);
                // Birth and final retirement control exposure; the separate
                // width drain may shrink a live shell without burying its cap.
                ownLife = birthSupport * born * gone;
                grown = birthSupport * born * drained * gone;
            }
            else
            {
                // Exact Legacy path; fresh moving lobes retain this same phase gate.
                float q = z - path.Z, dx = x - SurfPacketRecipe.CenterX;
                float width = Smooth((100 - dx * dx) / 64, 0, 1);
                float band = Smooth(q, .7f, 1.5f) * (1 - Smooth(q, 3.4f, 4.6f));
                float y = ground.Sample(new(x, 0, z));
                float land = Smooth(y, ShoreWashRecipe.GroundStart, ShoreWashRecipe.GroundFull)
                    * (1 - Smooth(y, ShoreWashRecipe.GroundFadeStart, ShoreWashRecipe.GroundEnd));
                grown = Smooth(width * band * clock * land, .88f, .97f);
                if (lobe.Residue) grown *= Smooth(phase, lobe.Birth - .08f, lobe.Birth + .26f)
                    * (1 - .36f * Smooth(phase - lobe.Birth, .65f, 1.90f));
            }
            float settle = retained ? 1 - .12f * Smooth(age, .70f + lobe.Seed, 2.40f + .5f * lobe.Seed)
                : 1 - .12f * Smooth(phase, 5.4f + lobe.Seed, 6.6f + .5f * lobe.Seed);
            float scale = .15f + .85f * grown;
            var radius = lobe.Radius * scale; radius.Y *= settle;
            // The developed authored Film is about 2.7cm over this shelf. Seat
            // the compact body on that same grown wash, with a bounded 3cm base;
            // this is no FFT/raster readback or exact water-contact certification.
            // No supported wash means no seat and the complete body remains buried.
            // Growth and drainage share the strand's quadratic burial. The
            // supported seat stays at its original maximum 3cm; retained age
            // shrinks the actual body instead of pulling every rear neighbour
            // abruptly through the ground at the first small coverage loss.
            float buried = 1 - grown;
            float centerY = .03f * grown + radius.Y * (lobe.Residue ? .25f : .45f)
                - .004f - .34f * buried * buried;
            var frame = LobeFrames[i]; float cos = frame.Cos, sin = frame.Sin;
            if (networkTangent is { } tangent)
            {
                var direction = Vector2.Normalize(tangent); cos = direction.X; sin = -direction.Y;
            }
            int first = i * LobeVertexCount;
            float shapeClock = retained ? age : phase;
            void Vertex(int vertex)
            {
                var template = (cohort ? CohortLobeTemplates : LobeTemplates)[i][vertex]; var unit = template.Unit;
                float ring = template.Ring;
                if (carrierStrand >= 0)
                {
                    // A low irregular attached shell follows the same section
                    // state as its branch. Independent lobe identity may only
                    // reduce that support: it cannot preserve a disk after a cut.
                    float ripple = 1 + ring * (template.FixedRipple
                        + .035f * MathF.Sin(template.RippleAngle + shapeClock * .37f));
                    float u = carrierU + unit.X * carrierExtent * scale * ripple / carrierLength;
                    var support = CohortCarrierTriangle(vertices, carrierCenters!, carrierStrand, u, MathF.Atan2(unit.Y, unit.Z));
                    float radial = MathF.Sqrt(unit.Y * unit.Y + unit.Z * unit.Z);
                    var point = Vector3.Lerp(support.Center, support.Surface, radial);
                    float outline = 1.02f + .08f * MathF.Sin(template.RippleAngle * 1.5f + lobe.Seed * 5)
                        + .04f * MathF.Sin(template.CrownAngle * 1.6666667f - lobe.Seed * 7);
                    // Only the small lateral fringe may overhang. Upper support
                    // markers retain their actual triangle position. A live cap
                    // has 1mm relief; side/shoulder vertices stay inside the
                    // section and original birth/retirement lower the whole shell.
                    point.X += (support.Surface.X - support.Center.X) * MathF.Abs(unit.Z) * (outline - 1);
                    point.Z += (support.Surface.Z - support.Center.Z) * MathF.Abs(unit.Z) * (outline - 1);
                    float loss = 1 - ownLife;
                    point.Y += .001f * template.Upper * ownLife - .30f * loss * loss;
                    var uv = new Vector2(carrierMaterialU + unit.X * carrierExtent / .10f,
                        unit.Z * carrierMaterialWidth / .10f + carrierMaterialV);
                    vertices[first + vertex] = new(point, Vector3.UnitY, uv);
                    return;
                }
                // Small unequal caps touch into broken dense clusters.
                // An off-centre crown and different upper shoulders stop each closed
                // piece reading as an isolated symmetric pillow. All modulation is
                // local to its stable lobe identity and continuous through the wash.
                float r = 1 + ring * (template.FixedRipple
                    + .035f * MathF.Sin(template.RippleAngle + shapeClock * .37f));
                float localX = unit.X * radius.X * r, localZ = unit.Z * radius.Z * r;
                float upper = template.Upper;
                localX += radius.X * (cohort ? .12f : .37f) * upper * frame.CrownSin;
                localZ += radius.Z * (cohort ? .10f : .32f) * upper * frame.CrownCos;
                float worldX = x + localX * cos + localZ * sin;
                float worldZ = z - localX * sin + localZ * cos;
                float crown = (cohort ? .0035f : .010f) * scale * upper * ring * MathF.Sin(template.CrownAngle + shapeClock * .13f);
                float worldY = ground.Sample(new(worldX, 0, worldZ)) + centerY + unit.Y * radius.Y + crown;
                vertices[first + vertex] = new(new(worldX, worldY, worldZ), Vector3.UnitY,
                    // Static lobe-local distances, not translated world X/Z: material
                    // pores stay attached while its body grows, advances and drains.
                    template.Uv);
            }
            for (int vertex = 0; vertex < LobeVertexCount; vertex++) Vertex(vertex);
        }
        if (!cohort) AppendStrands(vertices, phase, ground, elapsed, lifecycle, networkNodes);
        // Derive normals from the actual irregular, ground-fitting closed triangles;
        // a water normal or an unwarped sphere normal would erase their local volume.
        var normals = System.Buffers.ArrayPool<Vector3>.Shared.Rent(vertices.Length);
        try
        {
            normals.AsSpan(0, vertices.Length).Clear();
            for (int i = 0; i < Indices.Length; i += 3)
            {
                int a = (int)Indices[i], b = (int)Indices[i + 1], c = (int)Indices[i + 2];
                var n = Vector3.Cross(vertices[b].Position - vertices[a].Position, vertices[c].Position - vertices[a].Position);
                normals[a] += n; normals[b] += n; normals[c] += n;
            }
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].Normal = normals[i].LengthSquared() > 1e-20f ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(Indices.AsSpan()));
            return new(MeshId, vertices, Indices, Convert.ToHexStringLower(hash.GetHashAndReset()), "ShoreFoamClumpRecipe.CreateMesh")
                {FixedTopologyMotion=DeformationMotionEnabled};
        }
        finally { System.Buffers.ArrayPool<Vector3>.Shared.Return(normals); }
    }
}
