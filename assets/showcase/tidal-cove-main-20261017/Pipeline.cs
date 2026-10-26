using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;
using ShaderSurfPacketSample = Samples.TidalCove.SurfPacketRecipe.ShaderSurfPacketSample;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

/// <summary>The retained public recipe and its same-IR clock updates.</summary>
internal sealed partial class TidalCovePipeline
{
    // The same fixed material IOR supplies receiving Fresnel and both direct-Sun kernels.
    internal const float WaterIndexOfRefraction = 1.333f;
    private const string LegacySolarKernel = "dot(n,sun)>0.0&&dot(n,-i)>0.0001?pow(rough,4.0)"
            + "/max(12.5663706144*max(dot(n,-i),0.0001)*pow(pow(dot(n,normalize(sun-i)),2.0)*(pow(rough,4.0)-1.0)+1.0,2.0),1e-8)"
            + "*(2.0*dot(n,-i)/max(dot(n,-i)+sqrt(pow(rough,4.0)+(1.0-pow(rough,4.0))*pow(dot(n,-i),2.0)),1e-6))"
            + "*(2.0*dot(n,sun)/max(dot(n,sun)+sqrt(pow(rough,4.0)+(1.0-pow(rough,4.0))*pow(dot(n,sun),2.0)),1e-6)):0.0";
    internal static string SolarFresnelExpression(string cosine)
    {
        float f0 = MathF.Pow((WaterIndexOfRefraction - 1f) / (WaterIndexOfRefraction + 1f), 2f);
        string value = f0.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        return $"({value}+(1.0-{value})*pow(1.0-clamp({cosine},0.0,1.0),5.0))";
    }
    internal static string SolarKernelExpression(bool microfacet)
    {
        if (!microfacet) return LegacySolarKernel;
        // WaterSurface applies F(N.V) once to incident radiance. Correct only the direct-Sun
        // microfacet angle; Sky, cloud scattering and SSR retain their receiving contract.
        // Do not saturate this ratio: a valid view can require R>1.
        string ratio = SolarFresnelExpression("dot(-i,normalize(sun-i))")
            + "/" + SolarFresnelExpression("dot(n,-i)");
        return LegacySolarKernel.Replace(":0.0", "*(" + ratio + "):0.0", StringComparison.Ordinal);
    }
    internal const string DiagnosticEnvironment = "TIDAL_WATER_DIAGNOSTIC";
    internal static bool ReadReuseOption(string name) => Environment.GetEnvironmentVariable(name) switch
    { null or "" or "0" or "Legacy" => false, "1" or "Shared" => true,
        _ => throw new InvalidOperationException(name+": Expected 0/1 or Legacy/Shared.") };
    internal static bool ShadowDiagnostic => Environment.GetEnvironmentVariable("TIDAL_SHADOW_DIAGNOSTIC") switch
    { null or "" or "0" => false, "1" => true, _ => throw new InvalidOperationException("TIDAL_SHADOW_DIAGNOSTIC: Expected 0 or 1.") };
    internal static WaterSurfaceDiagnosticView ReadDiagnostic()
    {
        string? value = Environment.GetEnvironmentVariable(DiagnosticEnvironment);
        if (string.IsNullOrWhiteSpace(value)) return WaterSurfaceDiagnosticView.None;
        if (!Enum.TryParse<WaterSurfaceDiagnosticView>(value, false, out var diagnostic) || !Enum.IsDefined(diagnostic))
            throw new InvalidOperationException("TIDAL_WATER_DIAGNOSTIC: Unknown explicit water diagnostic.");
        return diagnostic;
    }
    private readonly WaterSurfaceDiagnosticView diagnostic;
    internal static bool ShoreLayerDiagnostic => Environment.GetEnvironmentVariable("TIDAL_SHORE_LAYER_DIAGNOSTIC") switch
    { null or "" or "None" => false, "Layers" => true,
        _ => throw new InvalidOperationException("TIDAL_SHORE_LAYER_DIAGNOSTIC: Expected None or Layers.") };
    private readonly bool shoreLayerDiagnostic;
    private RenderColor? shoreReflection;
    internal const string MaterialProgram = "tidalSurface";
    internal const string SandProgram = "tidalSand";
    internal const string DetailProgram = "tidalDetailSurface";
    internal const string CoastFieldResource = "user-buffer-tidal-coast-field";
    internal const string CausticFieldResource = "user-buffer-tidal-caustics-density";
    private readonly TidalCoveScene scene;
    private readonly bool underwater;
    private readonly VolumetricCloudDensityFactory cloudDensity;
    private VolumetricCloudLightingLutComposition? cloudLighting;
    private OceanFftFieldComposition? waves;
    private OceanFftTemporalFieldComposition? temporalWaves;
    private readonly bool usesSpectralTime;
    private readonly bool usesGeometryDetail;
    private readonly bool usesFoamLighting;
    private readonly bool usesWaterLighting;
    private OceanGeometryComposition? generatedWater;
    private CameraHeightfieldLatticeComposition? cameraLattice;
    private RenderDeferredOutputs? continuousCrestView;
    private RenderShaderParameter<ShaderFloat>? geometryDetailTime;
    private RenderShaderParameter<ShaderFloat>? geometrySurfPhase, coastSurfPhase, waterSurfPhase;
    private readonly Dictionary<RenderShaderBuilder, ShaderSurfPacketSample> surfPacketSamples = [];
    private readonly Dictionary<RenderShaderBuilder, ShaderExpr<ShaderFloat>> impactFoamSamples = [];
    private WaterSurfaceShadingData? sharedWaterShading;
    private WaterFoamComposition? foam;
    private WaterCoastComposition? coast;
    private WaterCoastMaterialComposition? materialCoast;
    private GridSplatComposition? forwardCaustics;
    private GridTiledComposition? tiledCaustics;
    private OceanInteractionComposition? interactions;
    private OceanInteractionTemporalComposition? temporalInteractions;
    private WaterSurfaceComposition? water;
    private RenderShaderDefinition? diagnosticReflectionShader;
    private RenderShaderParameter<ShaderFloat>? diagnosticReflectionTime;
    private readonly List<RenderShaderParameter<ShaderFloat>> waterDetailTimes = [];
    // One owned Data texture carries irregular patch and bubble structure; the existing Coast field owns coverage.
    internal const int FoamDetailResolution = 128;
    internal const uint FoamDetailSeed = 731;
    internal const float CoastFoamProduction = 3.2f, CoastFoamDecay = .55f, FoamStrength = .85f;
    internal const float ReferenceFoamDisplayGain = 1.10f;
    internal const float ReferenceFoamFreshHeightStart = .025f, ReferenceFoamFreshHeightEnd = .18f;
    internal const float ReferenceFoamFrontStart = .025f, ReferenceFoamFrontEnd = .20f;
    internal const float ReferenceFoamFrontMinimum = .18f;
    internal const float ReferenceFoamTailAgeStart = .9f, ReferenceFoamTailAgeEnd = 4.5f;
    internal const float ReferenceFoamResidualOpacity = .55f;
    internal const float ShoreFoamVisibleDepthStart = .01f, ShoreFoamVisibleDepthFull = .07f;
    // The same owned atlas supplies filled irregular density in R and pores/grain in G.
    // Current white sheets and transported tails use different coverage/age policies.
    internal static readonly WaterFoamMaterialDeformationDetailOptions ReferenceWhitewaterDetail = new()
    {
        Detail = new() { PatchWorldSize = 2.4f, BubbleWorldSize = .23f, BreakupStrength = .94f,
            BubbleStrength = .24f, CoverageErosion = .86f, AgeErosionStartSeconds = .7f,
            AgeErosionEndSeconds = 5.5f, MaximumAgeCoverageLoss = .78f },
        SplitStretchStart = 1.2f, SplitStretchEnd = 3.2f, SplitAgeStartSeconds = .75f,
        SplitAgeEndSeconds = 4.5f, SplitErosion = .35f, MaximumSplitCoverageLoss = .24f
    };
    // Fresh instantaneous coverage stays dense; older material develops holes and
    // loses opacity. These are appearance stages of two inputs, not three stored cohorts.
    internal static readonly WaterFoamMaterialDeformationDetailOptions ReferenceWhitewaterBirthDetail = ReferenceWhitewaterDetail with
    {
        Detail = ReferenceWhitewaterDetail.Detail with
        { PatchWorldSize = 1.4f, BubbleWorldSize = .18f,
            BreakupStrength = .26f, BubbleStrength = .14f, CoverageErosion = .16f },
        SplitStretchStart = 1.05f, SplitStretchEnd = 2.6f, SplitAgeStartSeconds = .15f,
        SplitAgeEndSeconds = 2.8f, SplitErosion = .42f, MaximumSplitCoverageLoss = .18f
    };
    internal static readonly WaterFoamMaterialDeformationDetailOptions SurfWhitewaterDetail = ReferenceWhitewaterDetail with
    { Detail=ReferenceWhitewaterDetail.Detail with { PatchWorldSize=1.5f,BubbleWorldSize=.12f,
        BreakupStrength=.86f,CoverageErosion=.58f,AgeErosionStartSeconds=1.2f,
        AgeErosionEndSeconds=6.5f,MaximumAgeCoverageLoss=.40f } };
    internal static readonly WaterFoamMaterialDeformationDetailOptions SurfWhitewaterBirthDetail = ReferenceWhitewaterBirthDetail with
    { Detail=ReferenceWhitewaterBirthDetail.Detail with { PatchWorldSize=1f,BubbleWorldSize=.12f,
        BreakupStrength=.60f,CoverageErosion=.30f } };
    // Preserve resolvable centimetre pores on the roll instead of filtering every
    // tiny tiled pore to its mean. This changes optical coverage, not stored mass.
    internal static readonly WaterFoamMaterialDeformationDetailOptions ContinuousWhitewaterBirthDetail = SurfWhitewaterBirthDetail with
    { Detail=SurfWhitewaterBirthDetail.Detail with { PatchWorldSize=.70f,BubbleWorldSize=.26f,
        BreakupStrength=.74f,BubbleStrength=.30f,CoverageErosion=.40f } };
    internal const float ContinuousFoamOpticalGain=1.75f;
    internal const float ContinuousFoamNormalWrap=2.5f, ContinuousFoamDirectionalSky=.55f, ContinuousFoamBirthPriority=.40f;
    internal const float ContinuousFoamSkyCavityMinimum=.70f, ContinuousFoamSunCavityMinimum=.55f;
    internal const float ReferenceFoamSkyCavityMinimum = .72f, ReferenceFoamSunCavityMinimum = .55f;
    internal static readonly Vector3 WaterExtinction = new(.28f, .07f, .018f);
    internal static readonly Vector3 WaterScatteringAlbedo = new(.025f, .18f, .28f);
    internal const float CrestMinimumThickness = .065f, CrestMaximumThickness = .65f;
    internal const float CrestMicrobubbleScattering = .9f;
    internal const float WaterPhaseAnisotropy = .35f;
    internal static bool ReadWaterLighting(bool reference, bool underwater = false) => Environment.GetEnvironmentVariable("TIDAL_WATER_LIGHTING") switch
    {
        null or "" or "Auto" => reference && !underwater,
        "Legacy" => false,
        "SunSky" when !underwater => true,
        "SunSky" => throw new InvalidOperationException("TIDAL_WATER_LIGHTING: SunSky requires Surface mode."),
        _ => throw new InvalidOperationException("TIDAL_WATER_LIGHTING: Expected Auto, Legacy or SunSky.")
    };
    internal static bool ReadFoamLighting(bool reference, bool underwater = false) => Environment.GetEnvironmentVariable("TIDAL_FOAM_LIGHTING") switch
    {
        null or "" or "Auto" => reference && !underwater,
        "Legacy" => false,
        "SunSky" when !underwater => true,
        "SunSky" => throw new InvalidOperationException("TIDAL_FOAM_LIGHTING: SunSky requires Surface mode."),
        _ => throw new InvalidOperationException("TIDAL_FOAM_LIGHTING: Expected Auto, Legacy or SunSky.")
    };
    private static readonly FoamDetailTexture FoamDetail = FoamDetailTexture.Create(FoamDetailResolution, FoamDetailSeed);
    private static readonly FoamDetailTexture ReferenceFoamDetail = CoastalFoamDetail.Create(FoamDetailResolution, FoamDetailSeed);
    internal static readonly WaterFoamDetailOptions FoamDetailSettings = new()
    {
        PatchWorldSize = 8f, BubbleWorldSize = .8f, FlowPeriodSeconds = 2.2f,
        StretchPerSpeed = .9f, MaximumStretch = 3.5f, MaximumFlowSpeed = 2.8f,
        BreakupStrength = .88f, BubbleStrength = .78f
    };
    private static readonly OceanInteractionOptions InteractionOptions = new()
    {
        Origin = new(-32, -40), Size = TidalCoveScene.WaterSize, Resolution = 128,
        MaximumHeightDisplacement = .24f, MinimumWavelength = 1.5f, MinimumWidth = .75f,
        MaximumLifetimeSeconds = 60, FoamGain = 7
    };
    // A finite, accepted event snapshot: the scene does not continuously move a source and reset the foam history.
    private static readonly OceanInteractionEvent[] Events =
    [
        new() { Kind = OceanInteractionKind.Wake, Position = new(4, -17), Direction = new(.8f, -.6f),
            Length = 12, StartTime = 0, Amplitude = .14f, Wavelength = 2.8f, Width = 1.15f,
            PropagationSpeed = .12f, DecayRate = .025f, Lifetime = 60 },
        new() { Kind = OceanInteractionKind.Ring, Position = new(-9, -8), StartTime = 3,
            Amplitude = .08f, Wavelength = 2.2f, Width = 1.2f, PropagationSpeed = .45f,
            DecayRate = .055f, Lifetime = 24 }
    ];

    internal TidalCovePipeline(TidalCoveScene scene, bool underwater = false)
    {
        this.scene = scene; this.underwater = underwater;
        usesSpectralTime = ReadSurfaceTimeModel(underwater) == TidalCoveSurfaceTimeModel.Spectral;
        if (scene.SurfPacket && (!usesSpectralTime || ReadFoamTransport(underwater) != TidalCoveFoamTransport.Material
            || ShadowDiagnostic || ShoreLayerDiagnostic && !scene.ContinuousCrest || ReadDiagnostic() != WaterSurfaceDiagnosticView.None))
            throw new InvalidOperationException("TIDAL_SURF_PACKET: Requires Spectral time, Material foam and normal display; Continuous also exposes Shore Layers.");
        var geometryDetail = ReadGeometryDetail();
        if (underwater && Environment.GetEnvironmentVariable("TIDAL_GEOMETRY_DETAIL") == "Grid")
            throw new InvalidOperationException("TIDAL_GEOMETRY_DETAIL: Grid currently requires Surface mode.");
        usesGeometryDetail = !underwater && geometryDetail == TidalCoveGeometryDetail.Grid;
        usesFoamLighting = ReadFoamLighting(scene.ReferenceCoastQuality, underwater);
        usesWaterLighting = ReadWaterLighting(scene.ReferenceCoastQuality, underwater);
        diagnostic = ReadDiagnostic();
        shoreLayerDiagnostic = ShoreLayerDiagnostic;
        if (shoreLayerDiagnostic && (underwater || ShadowDiagnostic || diagnostic != WaterSurfaceDiagnosticView.None))
            throw new InvalidOperationException("Shore Layers requires Surface mode without another diagnostic.");
        if (ShadowDiagnostic && diagnostic != WaterSurfaceDiagnosticView.None)
            throw new InvalidOperationException("Select one of shadow visibility or water optics diagnostics.");
        if (underwater && diagnostic != WaterSurfaceDiagnosticView.None)
            throw new InvalidOperationException("TIDAL_WATER_DIAGNOSTIC: Air-side diagnostics require Surface mode.");
        cloudDensity = AtmosphereAppearance.CreateDensity(scene.Cloud, scene.CumulusAppearance);
    }

    internal static MaterialProgramBinding MaterialBinding(Vector3 emission, float sandWeight = 0,
        bool persistentWetness=false, bool detailed=false, RenderDirectionalShadow? causticShadow=null,
        float? foamNormalWrap=null)
    {
        // An explicit Shadow opts submerged stone into the same field-backed Program as sand.
        // sandWeight=0 retains the stone response while the Coast record supplies its clock.
        bool useCoast=persistentWetness||causticShadow is not null;
        var binding=new MaterialProgramBinding(useCoast?SandProgram:detailed?DetailProgram:MaterialProgram,new Dictionary<string,float[]>(StringComparer.Ordinal)
        { ["tidalEmission"]=[emission.X,emission.Y,emission.Z],["tidalSandWeight"]=[sandWeight] });
        if(foamNormalWrap.HasValue)
        {
            var uniforms=binding.Uniforms.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
            uniforms["tidalFoamNormalWrap"]=[foamNormalWrap.Value];
            binding=binding.WithUniforms(uniforms);
        }
        if (!useCoast) return binding;
        var fields = new Dictionary<string,RenderMaterialFieldBinding>
        { {"coastWetness",new(CoastFieldResource,ReadFoamTransport()==TidalCoveFoamTransport.Material?256:128,128,TextureFilter.Linear,TextureAddress.Clamp)} };
        if (causticShadow is not null)
        {
            int causticWidth=ReadCausticQuality()==TidalCoveCausticQuality.Near?2*CausticResolution:CausticResolution;
            fields.Add("tidalCausticDensity",new(CausticFieldResource,causticWidth,CausticResolution,TextureFilter.Linear,TextureAddress.Clamp));
            binding=binding.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"tidalCausticSun",causticShadow}});
        }
        return binding.WithFields(fields);
    }

    internal RenderColor Compose(RenderAuthoringComposer c)
    {
        sharedWaterShading = null;
        shoreReflection = null;
        waterLightSamples.Clear();
        waterCrestSamples.Clear();
        surfPacketSamples.Clear();
        impactFoamSamples.Clear();
        geometrySurfPhase = coastSurfPhase = waterSurfPhase = null;
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);
        // One immutable declaration is shared with the Scene's caustic Material and Deferred direct lighting.
        var shadow = c.DirectionalShadow(scene.SunShadow);

        if (usesSpectralTime)
        {
            temporalWaves = scene.Waves.ComposeTemporalFields(c, "tidal-fft");
            temporalInteractions = OceanInteractionAuthoring.BuildTemporal(c, "tidal-events", Events, InteractionOptions);
        }
        else
        {
            waves = scene.Waves.ComposeFields(c, "tidal-fft", includeChoppyMetrics: false);
            interactions = OceanInteractionAuthoring.Build(c, "tidal-events", Events, InteractionOptions);
        }
        // Contact and transport read the unlifted analytic surface, independently of the
        // generated mesh. Publish the completed current field before Geometry reads it.
        materialCoast = null; coast = null; foam = null;
        if (!underwater)
        {
            var coastOptions = new WaterCoastOptions
            { Foam=new(){Resolution=128,Origin=TidalCoveScene.WaterOrigin-new Vector3(32,0,28),Size=TidalCoveScene.WaterSize,
                MaximumFlowSpeed=Runup.MaximumFlowSpeed,ProductionRate=CoastFoamProduction,DecayRate=scene.SurfPacket ? .20f : CoastFoamDecay,Boundary=WaterFoamBoundary.Clear,MaximumDeltaSeconds=.5f},
                WettingRate=8,DryingRate=.045f,ExportFlowField=true };
            if (ReadFoamTransport() == TidalCoveFoamTransport.Material)
                materialCoast = WaterFoamAuthoring.BuildCoastMaterial(c,"tidal-coast",FoamSource,GroundContact,
                    new() { Coast=coastOptions }, initialTime:0, flowSource:(b,uv,world)=>coastSamples[b].Flow);
            else
            {
                coast=WaterFoamAuthoring.BuildCoast(c,"tidal-coast",FoamSource,GroundContact,coastOptions,
                    initialTime:0,flowSource:(b,uv,world)=>coastSamples[b].Flow);
                foam=coast.Foam;
            }
        }
        WorldTerrainHeightBinding PrepareSurface(RenderShaderBuilder b)
        {
            b.Graph.OutlineComputeValidation();
            b.Graph.ReuseComputeConstantProofs();
            if (usesGeometryDetail || scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod || scene.ContinuousCrest)
                geometryDetailTime = b.HistoryClockUniform("tidalGeometryDetailTime", 0f);
            return WorldTerrainHeightAuthoring.BindAtlas(b, scene.Ground, scene.SeabedLookup, 256, 96);
        }
        var surfaceRecipe = usesSpectralTime
            ? new OceanSurfaceRecipe((b, uv) =>
            {
                var terrain = PrepareSurface(b);
                var coastal = CoastalTemporalSample(b, uv, terrain, renderedDetailClock: geometryDetailTime?.Expression);
                var sample = coastal.Surface.Surface;
                // Current material History is sample-and-hold state. Its spatial relief
                // has no invented continuous time derivative; successful-vertex Motion
                // records the real completed changes through the existing History.
                sample = ApplyFoamTailRelief(b, sample, coastal.Contact, coastal.Ground, geometryDetailTime?.Expression);
                // This sample owns an identity World transform. Explicitly project world coordinates
                // into that mesh's local basis before the generic local-space Geometry producer.
                var g = b.Graph; var p = sample.Position;
                var local = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), g.Dot(p, g.Constant(Vector3.UnitX))),
                    g.Scale(g.Constant(Vector3.UnitY), g.Dot(p, g.Constant(Vector3.UnitY)))),
                    g.Scale(g.Constant(Vector3.UnitZ), g.Dot(p, g.Constant(Vector3.UnitZ))));
                return sample with { Position = local };
            })
            : new OceanSurfaceRecipe((b, uv) => CoastalSample(b, uv, PrepareSurface(b),
                renderedDetailClock: geometryDetailTime?.Expression).Surface);
        OceanGeometryComposition geometry;
        cameraLattice = null;
        if (scene.ContinuousCrest)
        {
            geometry = generatedWater = OceanGeometryAuthoring.Build(c, scene.GeneratedGrid, TidalCoveScene.WaterMesh,
                "tidal-geometry", ContinuousCrestRecipe.Bounds(CoastalBounds()), (b, uv) =>
                {
                    var rest = ContinuousCrestRecipe.Rest(b, uv);
                    localGeometryCorners.Add(b, b.Graph.Constant(new Vector3(-35, 0, -29.5f), ShaderSemantic.WorldPosition));
                    var terrain = PrepareSurface(b);
                    var coastal = CoastalTemporalSample(b, TemporalWorldUv(b, rest), terrain,
                        renderedDetailClock: geometryDetailTime?.Expression, heightfieldRest: rest);
                    var sample = ApplyFoamTailRelief(b, coastal.Surface.Surface, coastal.Contact, coastal.Ground, geometryDetailTime?.Expression);
                    var folded = ContinuousCrestRecipe.Fold(b, rest, sample, coastal.Ground, geometrySurfPhase!.Expression);
                    // Generic geometry stores local numerical coordinates. This identity
                    // instance projects WorldPosition explicitly, as the existing fixed
                    // OceanSurfaceRecipe does; no implicit semantic cast is introduced.
                    var g = b.Graph; var p = folded.Position;
                    return folded with { Position = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),g.Dot(p,g.Constant(Vector3.UnitX))),
                        g.Scale(g.Constant(Vector3.UnitY),g.Dot(p,g.Constant(Vector3.UnitY)))),
                        g.Scale(g.Constant(Vector3.UnitZ),g.Dot(p,g.Constant(Vector3.UnitZ)))) };
                });
        }
        else if (scene.GeometryGrid != TidalCoveGeometryGrid.Fixed)
        {
            if (!usesSpectralTime || (scene.GeometryGrid == TidalCoveGeometryGrid.CameraHeightfield && !usesGeometryDetail))
                throw new InvalidOperationException("Camera grids require Spectral time; CameraHeightfield also requires Grid geometry detail.");
            var bounds = CoastalBounds();
            bool shorelineLod = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod;
            var definition = new CameraHeightfieldLatticeDefinition(TidalCoveScene.WaterGrid,
                new(-40, -48), shorelineLod ? ShoreLodMaximumCorner : new(-24, -32), bounds.Minimum.Y, bounds.Maximum.Y)
            { SnapAnchor = new(-32, -40), CameraOffset = shorelineLod ? ShoreLodCameraOffset : new(0, -14), Tracking = ReadGeometryTracking(scene.GeometryGrid),
                Lod = scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? new CameraHeightfieldLatticeLod() : null };
            cameraLattice = CameraHeightfieldLatticeAuthoring.Build(c, definition, TidalCoveScene.WaterMesh,
                "tidal-geometry", scene.Camera.Eye, (b, rest, worldCorner) =>
                {
                    var g = b.Graph;
                    if (scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod)
                        localGeometryCorners.Add(b, worldCorner);
                    var terrain = PrepareSurface(b);
                    var coastal = CoastalTemporalSample(b, TemporalWorldUv(b, rest), terrain,
                        renderedDetailClock: geometryDetailTime?.Expression, heightfieldRest: rest);
                    var sample = ApplyFoamTailRelief(b, coastal.Surface.Surface, coastal.Contact, coastal.Ground, geometryDetailTime?.Expression);
                    // This explicit mode sets FFT choppiness to zero. The lattice owns XZ;
                    // its height and actual world gradient come from the same coastal recipe.
                    return new(g.Dot(sample.Position, g.Constant(Vector3.UnitY)),
                        g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(sample.TangentX, g.Constant(Vector3.UnitY))),
                            g.Scale(g.Constant(Vector2.UnitY), g.Dot(sample.TangentZ, g.Constant(Vector3.UnitY)))));
                });
            geometry = generatedWater = cameraLattice.Geometry;
        }
        else geometry = generatedWater = OceanGeometryAuthoring.Build(c, TidalCoveScene.WaterGrid, TidalCoveScene.WaterMesh,
            "tidal-geometry", CoastalBounds(), surfaceRecipe.SampleParameter);
        if(!underwater)
        {
            tiledCaustics=null;forwardCaustics=null;
            if(ReadCausticQuality()==TidalCoveCausticQuality.Near)tiledCaustics=BuildNearCaustics(c,geometry);
            else forwardCaustics=BuildForwardCaustics(c,geometry);
        }
        RegisterMaterials(c);
        var layout = underwater ? RenderGBufferLayout.StandardHalf : RenderGBufferLayout.StandardHalfWithSurfaceUv;
        var view = c.Deferred("tidal-view", "world", "view", Lighting("tidalMainLighting", layout, shadow),
            memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("background", RenderSceneSelection.Exclude(1), Lighting("tidalBackgroundLighting", layout, shadow))]);
        continuousCrestView = scene.ContinuousCrest ? view : null;
        if (ShadowDiagnostic) return view.Color;
        var background = view.Layers["background"];
        // These helpers read Color/Depth only. The public pair retains the selected Layer's named Depth.
        var backgroundScreen = new RenderForwardOutputs(background.Color, background.Depth);
        RenderColor visibleCloud;
        if (!underwater && diagnostic == WaterSurfaceDiagnosticView.None
            && (scene.ReferenceCoastQuality || ReadAirMode() != TidalCoveAirMode.Off && ReadAirQuality() != TidalCoveAirQuality.Direct))
        {
            cloudLighting = VolumetricCloudLightingLutAuthoring.Build(c, "tidal-weather", scene.Cloud,
                new() { XSamples = 16, YSamples = 16, ZSamples = 32, SunSteps = 16 }, density: cloudDensity);
            visibleCloud = BuildSkyCloud(c, backgroundScreen, background.Color);
        }
        else
        {
            var sky = AtmosphereSkyAuthoring.Build(c, backgroundScreen, background.Color, "tidal-background", scene.Sky, scene.SolarDisc).Output;
            cloudLighting = VolumetricCloudLightingLutAuthoring.Build(c, "tidal-weather", scene.Cloud,
                new() { XSamples = 16, YSamples = 16, ZSamples = 32, SunSteps = 16 }, density: cloudDensity);
            // Static to-sun transmission is generated once; the selected view quality remains half resolution.
            if (scene.SmoothCloudLighting)
            {
                visibleCloudTransport = BuildCloudTransport(c, backgroundScreen,
                    new() { Medium = scene.Cloud, Steps = scene.CloudViewSteps, MaxDistance = 220 },
                    new() { DownsampleLevel = 1, RelativeDepthTolerance = .025f, UseComputePair = true });
                visibleCloud = VolumeTransportAuthoring.Composite(c, backgroundScreen, sky, visibleCloudTransport, "tidal-visible-cloud");
            }
            else
            {
                var clouds = VolumetricCloudLowResolutionAuthoring.Build(c, backgroundScreen, sky, "tidal-visible-cloud",
                    new() { Medium = scene.Cloud, Steps = scene.CloudViewSteps, MaxDistance = 220 },
                    new() { DownsampleLevel = 1, RelativeDepthTolerance = .025f, UseComputePair = true },
                    density: cloudDensity, lightingLut: cloudLighting, ambientRadiance: CloudAmbient);
                visibleCloud = clouds.Output;
                visibleCloudTransport = clouds.Transport;
            }
        }
        if (underwater)
        {
            // The opaque air-side water object is excluded from both members of this same-View pair.
            return UnderwaterAuthoring.Build(c, visibleCloud, background.Depth, "tidal-underwater", new()
            {
                PlanePoint = Vector3.Zero, PlaneNormal = Vector3.UnitY,
                ExtinctionPerWorldUnit = new(.22f, .065f, .027f),
                ScatteringColour = new(.01f, .12f, .15f), MaximumDistanceWorldUnits = 32
            }).Output;
        }
        waterDetailTimes.Clear();
        var appearance = new WaterSurfaceAppearance
            {
            ReuseOpticalTerms=ReadReuseOption("TIDAL_OPTICAL_REUSE"),
                FoamCoverage = FoamAppearance,
                FoamRadiance = usesFoamLighting ? FoamRadiance : null,
                ScatteringRadiance = usesWaterLighting ? WaterScatteringRadiance : null,
                TransmissionRadiance = usesWaterLighting ? CrestTransmissionRadiance : null,
                SurfaceCoverageFromPosition = (b, point) =>
                {
                    var height = b.Graph.Dot(point,b.Graph.Constant(Vector3.UnitY));
                    return WaterFilmAuthoring.Coverage(b, height, OpticalGround(b).Sample(point), SurfaceFilm);
                },
                CompositeClearBackground = true,
                CompositeRejectedSurfaceWithBackground = scene.ReferenceCoastQuality,
                FallbackRadiance = RefractedGroundRadiance,
                RefractionDonorConfidence = RefractedGroundDonorConfidence,
                RefractionEdgeFadeUv = .035f, RefractionRayErrorWorldUnits = .35f,
                DiagnosticView = diagnostic,
                RefractedFallbackOpticalPath = RefractedGroundOpticalPath
            };
        appearance = ConfigureRefractionBoundary(appearance);
        var waterOptions = new WaterSurfaceOptions
            {
                IndexOfRefraction = WaterIndexOfRefraction,
                Absorption = WaterExtinction, ScatteringColour = new(.012f, .15f, .24f),
                MaximumOpticalPath = 24, RefractionStrength = .65f,
                ShoreFoamDepth = .035f, CrestFoamSlope = .22f, CrestFoamWidth = .18f,
                FoamStrength = FoamStrength, FoamColour = new(.82f, .87f, .88f),
                ReflectionConvention = WaterReflectionConvention.IncidentRadiance
            };
        ShaderWaterSurfaceShading Shading(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> normal)
        {
            var detail = DetailNormal(b, point, normal); waterDetailTimes.Add(detail.Time);
            return new(detail.Normal, detail.Footprint);
        }
        // GeometricFacing explicitly retains the geometric normal sampler within the existing eight-resource profile.
        // Ordinary appearance uses the shared field; this diagnostic deliberately declares the former recipe.
        water = diagnostic == WaterSurfaceDiagnosticView.GeometricFacing
            ? WaterSurfaceAuthoring.BuildAuthored(c, view, background, "tidal-water", appearance with
                { Normal = (b, point, normal) => Shading(b, point, normal).Normal },
                accumulatedFoam: foam, signalLifetime: RenderResourceLifetime.FrameTransient, options: waterOptions,
                reflection: Reflection(c, view, background), backgroundColour: visibleCloud)
            : WaterSurfaceAuthoring.BuildAuthoredShared(c, view, background, "tidal-water", appearance,
                Shading, shared =>
                {
                    sharedWaterShading = shared;
                    return Reflection(c, view, background, shared);
                },
                accumulatedFoam: foam, signalLifetime: RenderResourceLifetime.FrameTransient, options: waterOptions, backgroundColour: visibleCloud);
        // Clear-depth sky/Cloud uses the explicitly supplied same-View background in the existing water Color pass.
        var merged = water.Color;
        if (shoreLayerDiagnostic) return ShoreLayers(c, view, merged);
        // A declared diagnostic composition bypasses appearance History so its binary masks remain readable.
        if (diagnostic != WaterSurfaceDiagnosticView.None) return merged;
        merged = ApplyAir(c, view, merged);
        // The optical signal's final read precedes Motion, permitting their explicit transient alias.
        var motion = cameraLattice is not null
            ? CameraHeightfieldLatticeAuthoring.BuildMotion(c, view, cameraLattice, "tidal-motion", 1,
                motionLifetime: RenderResourceLifetime.FrameTransient)
            : GeometryDeformationMotionAuthoring.Build(c, view, TidalCoveScene.WaterMesh,
            "tidal-motion", geometry.Vertices, scene.GeneratedGrid.Width, scene.GeneratedGrid.Height,
            objectId: 1, motionLifetime: RenderResourceLifetime.FrameTransient);
        var temporal = ApplyWaterTemporal(c, view, merged, motion.Motion);
        return ApplyLensGlare(c, view, temporal, visibleCloudTransport
            ?? throw new RenderContractException("TIDAL_LENS_CLOUD_TRANSPORT_REQUIRED"));
    }

    private void RegisterMaterials(RenderAuthoringComposer c)
    {
        // Plain surfaces avoid the detail textures; submerged receivers share the field-backed program.
        var plain = new RenderShaderBuilder(RenderShaderKind.Material);
        var plainSurface = plain.MaterialSurface();
        plain.Uniform("tidalSandWeight", 0f);
        if (scene.BreakingCrest)
        {
            var g = plain.Graph;
            // The opaque shell represents a porous cap: use a broad upward micro-normal,
            // matching the existing water foam's light-spreading intent without emitted light.
            var micro = g.Add(plainSurface.Normal, g.Scale(g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal),
                plain.Uniform("tidalFoamNormalWrap",0f).Expression));
            var normal = g.Scale(micro, g.Pow(g.Dot(micro, micro), g.Constant(-.5f)));
            plainSurface=plainSurface with {Normal=normal};
        }
        c.Material(MaterialProgram, plain.BuildSurface("tidalSurfaceMain", plainSurface with
        { Emission = plain.Uniform("tidalEmission", Vector3.Zero, ShaderSemantic.LinearColor).Expression }));
        RegisterAppearanceMaterial(c, DetailProgram, false);
        if (coast is not null || materialCoast is not null) RegisterAppearanceMaterial(c, SandProgram, true);
    }

    private void RegisterAppearanceMaterial(RenderAuthoringComposer c, string program, bool persistent)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var surface = b.MaterialSurface();
        var geometricNormal = surface.Normal;
        var world = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var sandWeight = b.Uniform("tidalSandWeight", persistent ? 1f : 0f).Expression;
        ShaderExpr<ShaderFloat> wet;
        var causticClock = g.Constant(0f);
        if (persistent)
        {
            var record = SampleCoastMaterialRecord(b, world);
            wet = g.Multiply(record.Wetness, sandWeight); causticClock = record.Clock;
        }
        else
        {
            Native(g, "tidalDampSand", ShaderValueType.Float, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("sand", ShaderValueType.Float)],
                "sand*saturate((0.27-p.y)/0.32)", [ShaderStage.Fragment]);
            wet = g.Call<ShaderFloat>("tidalDampSand", null, ShaderValue.From(world), ShaderValue.From(sandWeight));
        }
        surface = AppearanceAssets.ApplySurface(b, surface, world, wet);
        Native(g, "tidalWetSandColour", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("base", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("wet", ShaderValueType.Float)],
            "float4(base.rgb*lerp(1.0,0.62,wet),base.a)", [ShaderStage.Fragment]);
        Native(g, "tidalWetSandRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("rough", ShaderValueType.Float), new("wet", ShaderValueType.Float)],
            "lerp(rough,0.32,wet)", [ShaderStage.Fragment]);
        surface = surface with
        {
            BaseColor = g.Call<ShaderFloat4>("tidalWetSandColour", null, ShaderValue.From(surface.BaseColor), ShaderValue.From(wet)),
            Roughness = g.Call<ShaderFloat>("tidalWetSandRoughness", null, ShaderValue.From(surface.Roughness), ShaderValue.From(wet))
        };
        if(persistent)surface=ApplyCaustics(b,surface,world,geometricNormal,causticClock);
        c.Material(program, b.BuildSurface(program + "Main", surface with
        { Emission = g.Add(surface.Emission,b.Uniform("tidalEmission", Vector3.Zero, ShaderSemantic.LinearColor).Expression) }));
    }
    private ShaderExpr<ShaderFloat> GroundContact(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat3> world)
    {
        return coastSamples[b].Contact;
    }

    internal IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0 || elapsed > 86400) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (waves is not null) yield return new("user-" + waves.TimePassId, waves.WithTime(elapsed));
        if (temporalWaves is not null) yield return new("user-" + temporalWaves.TimePassId, temporalWaves.WithTime(elapsed));
        if (generatedWater is not null && (geometryDetailTime is not null || geometrySurfPhase is not null))
        {
            var updated = generatedWater.Shader;
            if (geometryDetailTime is not null) updated = updated.WithParameter(geometryDetailTime, elapsed);
            if (cameraLattice is not null) updated = updated.WithParameter(cameraLattice.Corner,
                cameraLattice.Definition.SnapCamera(scene.CameraEyeAt(elapsed)).Corner);
            if (geometrySurfPhase is not null) updated = updated.WithParameter(geometrySurfPhase, SurfPacketRecipe.PhaseSeconds(elapsed));
            yield return new("user-" + generatedWater.PassId, updated);
        }
        // Event slots are already accepted and fixed; only the declared clock changes each frame.
        if (interactions is not null) yield return new(interactions.PassId, interactions.Shader.WithParameter(interactions.Time, elapsed));
        if (temporalInteractions is not null) yield return new(temporalInteractions.PassId,
            temporalInteractions.Shader.WithParameter(temporalInteractions.Time, elapsed));
        if (foam is not null) yield return new(foam.PassId, foam.WithTime(elapsed));
        if (materialCoast is not null)
        {
            var updated = materialCoast.WithTime(elapsed);
            if (coastSurfPhase is not null) updated = updated.WithParameter(coastSurfPhase, SurfPacketRecipe.PhaseSeconds(elapsed));
            yield return new(materialCoast.PassId, updated);
        }
        if (diagnosticReflectionShader is not null && diagnosticReflectionTime is not null)
            yield return new("user-tidal-reflection", diagnosticReflectionShader.WithParameter(diagnosticReflectionTime, elapsed));
        if (water is not null)
        {
            int expectedClocks = diagnostic == WaterSurfaceDiagnosticView.GeometricFacing ? 2 : 1;
            if (waterDetailTimes.Count != expectedClocks) throw new InvalidOperationException("Water shading clock count disagrees with the declared recipe.");
            var updated = water.SignalShader.WithParameter(waterDetailTimes[0], elapsed);
            if (waterSurfPhase is not null) updated = updated.WithParameter(waterSurfPhase, SurfPacketRecipe.PhaseSeconds(elapsed));
            yield return new("user-" + water.SignalPassId, updated);
            if (expectedClocks == 2)
                yield return new("user-" + water.CompositePassId, water.CompositeShader.WithParameter(waterDetailTimes[1], elapsed));
        }
        foreach (var update in YieldTemporalUpdates(elapsed)) yield return update;
    }

    private RenderGBufferLightingDefinition Lighting(string id, RenderGBufferLayout layout, RenderDirectionalShadow shadow)
    {
        var b = new RenderGBufferLightingBuilder(layout); var g = b.Graph;
        if (ShadowDiagnostic)
        {
            var visibility = g.ShadowVisibility(b.Shadow("tidalSunDepth", shadow), b.Pixel.WorldPosition);
            return b.BuildRadiance(id, g.Scale(g.Constant(Vector3.One, ShaderSemantic.LinearColor), visibility), addEmission: false);
        }
        b.SetLighting(scene.Lighting);
        var opaque = g.Add(g.Add(MaterialLighting.Direct(g, b.Surface, b.Shadow("tidalSunDepth", shadow)),
            MaterialEnvironment.Radiance(b, b.Surface, scene.Environment, intensity: 1, name: "tidalEnvironment")), b.Surface.Emission);
        return b.BuildRadiance(id, opaque, addEmission: false);
    }

    private RenderColor Reflection(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderDeferredLayerOutputs background,
        WaterSurfaceShadingData? sharedShading = null)
    {
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var depth = g.SampleDepth(b.Depth("tidalReflectionDepth", source.Depth), uv);
        var bottomDepth = g.SampleDepth(b.Depth("tidalReflectionBottom", background.Depth), uv);
        var foreground = g.Less(depth, g.Constant(1f));
        var position = RenderViewShader.Reconstruct(g, uv, g.Select(foreground, depth, g.Constant(0f)));
        var waterVisible = g.Select(position.Valid, g.Select(foreground, g.Less(depth, bottomDepth), g.Constant(false)), g.Constant(false));
        var output = g.When(waterVisible, g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor), () =>
        {
        // Same-frame, same-pixel shading is produced once by the preceding optical Signal.
        ShaderWaterSurfaceShading detail;
        if (sharedShading is not null) detail = sharedShading.Sample(b, uv, "tidalReflectionShading");
        else
        {
            var geometricNormal = g.Select(foreground,
                g.SampleNormal(b.Normal("tidalReflectionNormal", source.Normal), uv),
                g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
            var authored = DetailNormal(b, position.WorldPosition, geometricNormal, normalizeBaseNormal: true);
            diagnosticReflectionTime = authored.Time; detail = new(authored.Normal, authored.Footprint);
        }
        var normal = detail.Normal;
        Native(g, "tidalReflect", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(i-2.0*dot(i,n)*n)*rsqrt(max(dot(i-2.0*dot(i,n)*n,i-2.0*dot(i,n)*n),1e-12))");
        var incoming = RenderViewShader.IncidentDirection(g, position.WorldPosition);
        var reflected = g.Call<ShaderFloat3>("tidalReflect", null, ShaderValue.From(incoming), ShaderValue.From(normal));
        Native(g, "tidalSunKernel", ShaderValueType.Float, ShaderSemantic.None,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("rough", ShaderValueType.Float)],
            SolarKernelExpression(scene.MicrofacetSolarReflection));
        // An authored finite-band BRDF correction; not an exact second moment of the unbounded GGX NDF.
        var roughness = FilteredReflectionRoughness(g, position.WorldPosition, detail.Footprint,
            scene.Sky.Model.Parameters.SolarAngularRadiusRadians);
        var sunKernel = g.Call<ShaderFloat>("tidalSunKernel", null, ShaderValue.From(normal), ShaderValue.From(incoming),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection)), ShaderValue.From(roughness));
        // Geometry shadows attenuate direct solar glints; the environment stays an independent source.
        var sunVisibility = g.ShadowVisibility(b.Shadow("tidalReflectionSun", scene.SunShadow), position.WorldPosition);
        var incident = g.Add(g.Rgb(g.SampleCube(b.Cube("tidalReflectionSky", scene.SkyRadiance), reflected, g.Constant(0f))),
            g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor), g.Multiply(sunKernel, sunVisibility)));
        var ray = new ShaderVolumeFogRay(position.WorldPosition, reflected, g.Constant(220f));
        var clipped = VolumetricCloudShader.ClipToLayer(g, ray, g.Constant(scene.Cloud.LayerMinimum),
            g.Constant(scene.Cloud.LayerMaximum), compactDeclarations: true);
        var incidentColor = g.Compose(incident, g.Constant(1f));
        // Keep a malformed clip length observable before reducing it to a Bool condition.
        var checkedCloudDistance = g.Divide(clipped.Distance, g.Constant(1f));
        var reflectedWithCloud = g.When(g.Less(g.Constant(0f), checkedCloudDistance), incidentColor,
            () => VolumetricCloudShader.Composite(g, incidentColor, CloudExpressions(b, ray)));
        var screen = WaterSceneReflectionAuthoring.Trace(b,source,background,position,waterVisible,normal,roughness,
            new(){Steps=16,RefinementSteps=4,MaximumDistance=36,Thickness=.18f,MaximumRoughness=.8f,ReuseProjectedViewDepth=true,SkipInactiveTraceWork=true},"tidalScene");
        var hybrid = WaterSceneReflectionAuthoring.BlendIncident(b,screen,g.Rgb(reflectedWithCloud));
        return g.Compose(hybrid.Radiance,g.Constant(1f));
        });
        var reflectionShader = b.Build("tidalEnvironmentReflection", output);
        if (sharedShading is null) diagnosticReflectionShader = reflectionShader;
        var result = composer.Color("tidal-reflection", source.Color, reflectionShader);
        shoreReflection = result;
        return result;
    }

    // Public resources, same View and clock. The transient optical Signal is consumed
    // before Motion may alias it. This author-only view adds no shipping state.
    private RenderColor ShoreLayers(RenderAuthoringComposer c, IRenderScreenOutputs view, RenderColor input)
    {
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var signal = g.Sample(b.Buffer("shoreSignal", water!.Signal, TextureFilter.Nearest, TextureAddress.Clamp), uv, g.Constant(0f));
        var reflected = g.Sample(b.Color("shoreReflection", shoreReflection!), uv, g.Constant(0f));
        var depth = g.SampleDepth(b.Depth("shoreDepth", view.Depth), uv);
        var point = RenderViewShader.Reconstruct(g, uv, g.Select(g.Less(depth, g.Constant(1f)), depth, g.Constant(0f))).WorldPosition;
        var shading = sharedWaterShading!.Sample(b, uv, "shoreShading");
        var coverage = WaterFilmAuthoring.Coverage(b, g.Dot(point, g.Constant(Vector3.UnitY)), OpticalGround(b).Sample(point), SurfaceFilm);
        var incident = RenderViewShader.IncidentDirection(g, point);
        Native(g, "tidalShoreLayerChannels", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("s",ShaderValueType.Float4), new("r",ShaderValueType.Float4,ShaderSemantic.LinearColor),
             new("c",ShaderValueType.Float), new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),
             new("i",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "all((asuint(s)&2139095040)!=2139095040)&&all((asuint(r)&2139095040)!=2139095040)"
            + "&&(asuint(c)&2139095040)!=2139095040&&all((asuint(n)&2139095040)!=2139095040)"
            + "&&all((asuint(i)&2139095040)!=2139095040)?"
            + "(s.x>=-0.5?float4(s.w,c,"
            + "(c*(1.0-s.w)*(0.0203731878+0.9796268122*pow(1.0-saturate(dot(n,-i)),5.0))*max(dot(r.rgb,float3(.2126,.7152,.0722)),0.0))"
            + "/(1.0+c*(1.0-s.w)*(0.0203731878+0.9796268122*pow(1.0-saturate(dot(n,-i)),5.0))*max(dot(r.rgb,float3(.2126,.7152,.0722)),0.0)),1):float4(0,0,0,1))"
            + ":float4(asfloat(2143289344))");
        return c.Color("tidal-shore-layer-diagnostic", input, b.Build("tidalShoreLayers",
            g.Call<ShaderFloat4>("tidalShoreLayerChannels",null,ShaderValue.From(signal),ShaderValue.From(reflected),
                ShaderValue.From(coverage),ShaderValue.From(shading.Normal),ShaderValue.From(incident))));
    }

    private ShaderVolumetricCloudResult CloudExpressions(RenderShaderBuilder shader, ShaderVolumeFogRay ray)
    {
        var g = shader.Graph;
        var p = scene.Cloud; var minimum = g.Constant(p.LayerMinimum); var maximum = g.Constant(p.LayerMaximum);
        var values = new ShaderVolumetricCloudParameters(minimum, maximum, g.Constant(p.ExtinctionPerWorldUnit),
            g.Constant(p.SingleScatteringAlbedo), g.Constant(p.SunDirection), g.Constant(p.SolarIrradiance),
            g.Constant(p.Anisotropy), g.Constant(p.Coverage));
        var table = cloudLighting!.Bind(shader, "tidalCloudLighting");
        // Both views use the same density and incident Sky light, with an explicit reflection step budget.
        if (scene.CloudViewSteps == 32) g.OutlineComputeValidation();
        return VolumetricCloudShader.Integrate(g, ray, values, cloudDensity(shader), compactDeclarations: true, steps: scene.CloudReflectionSteps,
            selfTransmission: point => AtmosphereAppearance.LightingTransmittance(g, table, point,
                minimum, maximum, scene.SmoothCloudLighting, cloudLighting.Settings), ambientRadiance: CloudAmbient(shader));
    }

    private VolumetricCloudAmbientRadianceBuilder CloudAmbient(RenderShaderBuilder shader)
    {
        var ambient = shader.Uniform("tidalCloudSkyAmbient", scene.CloudAmbientRadiance);
        return _ => ambient.Expression;
    }

    // The footprint only attenuates this sum of the eight bounded sine heights.
    internal static float RippleMaximumHeight => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(wave =>
        wave.W / Math.Sqrt((double)wave.X * wave.X + (double)wave.Y * wave.Y)));

    /// <summary>CPU diagnostic for the shared eight-wave height and its spatial derivatives.
    /// Finite-difference callers hold footprint constant, matching the Shader's local filter.</summary>
    internal static WaterCausticsSurfaceSample EvaluateRippleSurface(Vector2 worldXZ, float time, float footprint = 0)
    {
        if (!float.IsFinite(worldXZ.X) || !float.IsFinite(worldXZ.Y)
            || MathF.Abs(worldXZ.X) > WaterCausticsAuthoring.MaximumWorldCoordinate
            || MathF.Abs(worldXZ.Y) > WaterCausticsAuthoring.MaximumWorldCoordinate
            || !float.IsFinite(time) || time is < 0 or > 86400
            || !float.IsFinite(footprint) || footprint is < 0 || footprint > WaterCausticsAuthoring.MaximumWorldFootprint)
            throw new ArgumentOutOfRangeException(nameof(worldXZ));
        double x = worldXZ.X, z = worldXZ.Y, t = time, f = footprint;
        double height = 0, slopeX = 0, slopeZ = 0, hxx = 0, hxz = 0, hzz = 0;
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        var spectrum = ActiveRippleSpectrum;
        for (int index = 0; index < spectrum.Length; index++)
        {
            var wave = spectrum[index];
            double k2 = (double)wave.X * wave.X + (double)wave.Y * wave.Y;
            double amplitude = wave.W / Math.Sqrt(k2) * Math.Exp(-.5 * k2 * f * f);
            double phase = legacy ? x * wave.X + z * wave.Y - wave.Z * t + wave.X * .71 + wave.Y * .29
                : x * wave.X + z * wave.Y - wave.Z * t + RipplePhases[index];
            double s = Math.Sin(phase), c = Math.Cos(phase);
            height += amplitude * s;
            slopeX += amplitude * c * wave.X; slopeZ += amplitude * c * wave.Y;
            hxx -= amplitude * s * wave.X * wave.X;
            hxz -= amplitude * s * wave.X * wave.Y;
            hzz -= amplitude * s * wave.Y * wave.Y;
        }
        return new((float)height, new((float)slopeX, (float)slopeZ),
            new((float)hxx, (float)hxz), new((float)hxz, (float)hzz));
    }

    // One differentiable height field supplies shading normals and the local light footprint.
    // wave.w is the slope amplitude after any declared exposure; footprint filtering holds its width constant
    // while differentiating the surface, rather than treating a Camera filter as geometry.
    // Low-frequency phase warp and amplitude modulation are deliberately omitted to keep
    // each pure Native expression inside the 64-parenthesis bound; eight directions interfere.
    private static readonly (string HeightGradient, string Derivatives) RippleCode = BuildRippleCode();
    private static (string HeightGradient, string Derivatives) BuildRippleCode(bool legacy = false)
    {
        string phase = legacy ? "(dot(p.xz,wave.xy)-wave.z*time+dot(wave.xy,float2(0.71,0.29)))"
            : "(dot(p.xz,wave.xy)-wave.z*time+phaseOffset)";
        const string amplitude = "(wave.w/max(length(wave.xy),1e-6)*exp(-0.5*dot(wave.xy,wave.xy)*footprint*footprint))";
        string sample = $"{amplitude}*float3(sin({phase}),wave.xy*cos({phase}))";
        // axis=0 extracts the accumulated slope, 1/2 differentiate the retained per-wave height.
        // The footprint remains fixed: h_xx/h_xz/h_zz = -h*k_x*k_x/-h*k_x*k_z/-h*k_z*k_z.
        string derivatives = "axis<0.5?packed.yz:-packed.x*wave.xy*(axis<1.5?wave.x:wave.y)";
        return (sample, derivatives);
    }

    internal static ShaderExpr<ShaderFloat3> SampleRippleHeightGradient(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat> footprint,
        List<ShaderExpr<ShaderFloat3>>? waveSamples = null, bool geometryOnly = false)
    {
        var g = b.Graph;
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        var spectrum = ActiveRippleSpectrum;
        ShaderNativeParameter[] parameters =
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("time", ShaderValueType.Float),
                new("wave", ShaderValueType.Float4), new("footprint", ShaderValueType.Float)];
        if (!legacy) parameters = [.. parameters, new("phaseOffset", ShaderValueType.Float)];
        Native(g, "tidalRippleHeightGradient", ShaderValueType.Float3, ShaderSemantic.None,
            parameters, (legacy ? LegacyRippleCode : RippleCode).HeightGradient, [ShaderStage.Compute, ShaderStage.Fragment]);
        var packed = g.Constant(Vector3.Zero);
        for (int index = 0; index < spectrum.Length; index++)
        {
            var wave = spectrum[index];
            if (geometryOnly && !GeometryResolvesWave(wave)) continue;
            ShaderValue[] arguments = [ShaderValue.From(point), ShaderValue.From(time), ShaderValue.From(g.Constant(wave)), ShaderValue.From(footprint)];
            if (!legacy) arguments = [.. arguments, ShaderValue.From(g.Constant(RipplePhases[index]))];
            var sample = g.Call<ShaderFloat3>("tidalRippleHeightGradient", null,
                arguments);
            waveSamples?.Add(sample);
            packed = g.Add(packed, sample);
        }
        return packed;
    }

    internal static ShaderWaterCausticsSurfaceSample SampleRippleSurface(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat> footprint)
    {
        var spectrum = ActiveRippleSpectrum;
        var g = b.Graph; var waveSamples = new List<ShaderExpr<ShaderFloat3>>(spectrum.Length);
        var packed = SampleRippleHeightGradient(b, point, time, footprint, waveSamples);
        Native(g, "tidalRippleDerivatives", ShaderValueType.Float2, ShaderSemantic.None,
            [new("wave", ShaderValueType.Float4), new("packed", ShaderValueType.Float3), new("axis", ShaderValueType.Float)],
            RippleCode.Derivatives, [ShaderStage.Compute, ShaderStage.Fragment]);
        ShaderExpr<ShaderFloat2> Derivative(Vector4 wave, ShaderExpr<ShaderFloat3> sample, float axis)
            => g.Call<ShaderFloat2>("tidalRippleDerivatives", null, ShaderValue.From(g.Constant(wave)),
                ShaderValue.From(sample), ShaderValue.From(g.Constant(axis)));
        var slope = Derivative(Vector4.Zero, packed, 0);
        var dx = g.Constant(Vector2.Zero); var dz = g.Constant(Vector2.Zero);
        for (int index = 0; index < spectrum.Length; index++)
        {
            var wave = spectrum[index]; var sample = waveSamples[index];
            dx = g.Add(dx, Derivative(wave, sample, 1)); dz = g.Add(dz, Derivative(wave, sample, 2));
        }
        return new(g.Dot(packed, g.Constant(Vector3.UnitX)), slope, dx, dz);
    }

    internal static ShaderExpr<ShaderFloat> FilteredReflectionRoughness(ShaderGraphBuilder g,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> footprint, float solarAngularRadius)
    {
        var fromEye = g.Subtract(point, RenderViewShader.Eye(g));
        var distance = g.Pow(g.Dot(fromEye, fromEye), g.Constant(.5f));
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        var roughness = g.Lerp(g.Constant(legacy ? .105f : RippleNearRoughness), g.Constant(legacy ? .19f : RippleFarRoughness),
            g.Saturate(g.Divide(distance, g.Constant(60f))));
        var lostVariance = g.Constant(0f);
        var spectrum = ActiveRippleSpectrum;
        var fullSlopes = ActiveRippleFullSlopeAmplitudes;
        for (int index = 0; index < spectrum.Length; index++)
        {
            var wave = spectrum[index];
            var exponent = g.Multiply(g.Multiply(g.Constant(-(wave.X * wave.X + wave.Y * wave.Y)), footprint), footprint);
            var variance = legacy
                ? g.Multiply(g.Constant(.5f * wave.W * wave.W), g.Subtract(g.Constant(1f), g.Exp(exponent)))
                : g.Subtract(g.Constant(.5f * fullSlopes[index] * fullSlopes[index]),
                    g.Multiply(g.Constant(.5f * wave.W * wave.W), g.Exp(exponent)));
            lostVariance = g.Add(lostVariance, variance);
        }
        // Finite solar angular extent supplies a small bounded lobe width without a point-light spike.
        var lobeVariance = g.Add(g.Pow(roughness, g.Constant(4f)), g.Constant(.25f * solarAngularRadius * solarAngularRadius));
        return g.Pow(g.Saturate(g.Add(lobeVariance, g.Multiply(lostVariance, g.Constant(legacy ? .35f : RippleVarianceRoughnessScale)))), g.Constant(.25f));
    }

    internal (ShaderExpr<ShaderFloat3> Normal, RenderShaderParameter<ShaderFloat> Time,
        ShaderExpr<ShaderFloat> Footprint) DetailNormal(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> normal, bool normalizeBaseNormal = false)
    {
        var g = b.Graph; var time = b.HistoryClockUniform("tidalDetailTime", 0f);
        // This small Signal keeps finite checks inline; large Cloud graphs select outlining separately.
        if (b.Kind == RenderShaderKind.Compute) g.ReuseComputeConstantProofs();
        else g.OutlineComputeValidation();
        string baseNormal = normalizeBaseNormal ? "(n*rsqrt(max(dot(n,n),1e-12)))" : "n";
        string Number(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        string footprintCode = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy
            ? "length(p-eye)*texel.y*1.04/max(abs(dot(normalize(eye-p)," + baseNormal + ")),0.13)"
            : "sqrt(pow(length(p-eye)*texel.y*" + Number(RippleFootprintScale) + "/max(abs(dot(eye-p," + baseNormal
                + "))*rsqrt(max(dot(eye-p,eye-p),1e-12))," + Number(RippleMinimumViewCosine) + "),2.0)+"
                + Number(RippleMinimumFootprint * RippleMinimumFootprint) + ")";
        Native(g, "tidalRippleFootprint", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("texel", ShaderValueType.Float2)],
            footprintCode);
        var footprint = g.Call<ShaderFloat>("tidalRippleFootprint", null, ShaderValue.From(point),
            ShaderValue.From(RenderViewShader.Eye(g)), ShaderValue.From(normal), ShaderValue.From(RenderViewShader.TexelSize(g)));
        var packed = GeometryResidual(b, point, time.Expression, SampleRippleHeightGradient(b, point, time.Expression, footprint));
        var slope = g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldNormal), g.Dot(packed, g.Constant(Vector3.UnitY))),
            g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), g.Dot(packed, g.Constant(Vector3.UnitZ))));
        var basis = normalizeBaseNormal
            ? g.Scale(normal, g.Pow(g.Max(g.Dot(normal, normal), g.Constant(1e-12f)), g.Constant(-.5f))) : normal;
        var combined = g.Subtract(basis, g.Scale(slope, g.Max(g.Dot(basis, g.Constant(Vector3.UnitY)), g.Constant(0f))));
        var detailed = g.Scale(combined, g.Pow(g.Max(g.Dot(combined, combined), g.Constant(1e-12f)), g.Constant(-.5f)));
        return (detailed, time, footprint);
    }

    // C - A*G may be negative: a coarse pixel/source filter must be allowed to cancel
    // a represented Geometry slope. The reflection lobe continues using full - C^2.
    private ShaderExpr<ShaderFloat3> GeometryResidual(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat3> requested)
    {
        if (!usesGeometryDetail) return requested;
        var represented = ApplyGeometryEnvelope(b, SampleRepresentedGeometryRipple(b, point, time), OpticalGround(b).SampleWithGradient(point));
        return b.Graph.Subtract(requested, represented);
    }

    // Typed arithmetic keeps the existing Native budget and propagates invalid inputs
    // to the normal output guard. It adds no texture, clock or material-field read.
    private static ShaderExpr<ShaderFloat> FoamStageSmooth(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> value, float low, float high)
    {
        var g = b.Graph;
        var u = g.Saturate(g.Scale(g.Subtract(value, g.Constant(low)), g.Constant(1f / (high - low))));
        return g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f))));
    }

    private static ShaderExpr<ShaderFloat> FoamInstantSupport(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> normal)
    {
        var g = b.Graph;
        var height = g.Subtract(g.Dot(point, g.Constant(Vector3.UnitY)), g.Constant(Runup.MeanWaterHeight));
        var crest = FoamStageSmooth(b, height, ReferenceFoamFreshHeightStart, ReferenceFoamFreshHeightEnd);
        var shore = new Vector3(Runup.ShorewardDirection.X, 0, Runup.ShorewardDirection.Y);
        var front = FoamStageSmooth(b, g.Dot(normal, g.Constant(shore)), ReferenceFoamFrontStart, ReferenceFoamFrontEnd);
        return g.Multiply(crest, g.Add(g.Constant(ReferenceFoamFrontMinimum),
            g.Scale(front, g.Constant(1 - ReferenceFoamFrontMinimum))));
    }

    // The current History remains intact. Use the same q*ageFade as tail Geometry,
    // shaped like its height, before detail erosion so sparse tails develop holes.
    // Deformation and material coordinates still describe the original transported state.
    private (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) TailCoverageCore(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> effective)
    {
        var g=b.Graph;
        if(scene.SurfPacket)
            return (g.Multiply(effective,g.Subtract(g.Constant(1.8f),g.Scale(effective,g.Constant(.8f)))),
                g.Subtract(g.Constant(1.8f),g.Scale(effective,g.Constant(1.6f))));
        return(g.Multiply(effective,effective),g.Scale(effective,g.Constant(2f)));
    }
    private ShaderWaterFoamMaterialSample TailAppearanceMaterial(RenderShaderBuilder b, ShaderWaterFoamMaterialSample material)
    {
        var g = b.Graph;
        var fade = g.Subtract(g.Constant(1f), FoamStageSmooth(b, material.Age,
            FoamTailRelief.AgeFadeStartSeconds, FoamTailRelief.AgeFadeEndSeconds));
        var effective = g.Multiply(material.Coverage, fade);
        return material with { Coverage = TailCoverageCore(b, effective).Value };
    }

    private ShaderExpr<ShaderFloat> FoamAppearance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        var g = b.Graph;
        var time = b.RequireParameter<ShaderFloat>("tidalDetailTime");
        // Compute has no implicit screen derivatives: reuse the explicitly authored grazing-angle footprint.
        var footprint = g.Call<ShaderFloat>("tidalRippleFootprint", null, ShaderValue.From(point),
            ShaderValue.From(RenderViewShader.Eye(g)), ShaderValue.From(normal), ShaderValue.From(RenderViewShader.TexelSize(g)));
        if (materialCoast is not null)
        {
            // Fresh instantaneous foam retains its current birth location; old coverage uses transported coordinates.
            var detail = WaterFoamDetailAuthoring.Bind(b,
                scene.ReferenceCoastQuality ? ReferenceFoamDetail : FoamDetail, "tidalFoamDetail");
            if (scene.ReferenceCoastQuality)
            {
                // With Material transport the engine's accumulatedFoam argument is null:
                // incoming coverage is instantaneous, not the stored mean-cohort field.
                // Detail both populations before their union so the raw crest/shore term
                // cannot refill every hole made by the transported material texture.
                var plane = materialCoast.Options.Coast.Foam;
                var currentCoordinate = g.Add(
                    g.Scale(g.Constant(Vector2.UnitX), g.Subtract(g.Dot(point, g.Constant(plane.AxisU)), g.Constant(Vector3.Dot(plane.Origin, plane.AxisU)))),
                    g.Scale(g.Constant(Vector2.UnitY), g.Subtract(g.Dot(point, g.Constant(plane.AxisV)), g.Constant(Vector3.Dot(plane.Origin, plane.AxisV)))));
                // Incoming coverage is the screen's shallow/slope result, not FoamSource.
                // A height/front gate prevents a dense white sheet across every flat shallow pixel.
                // This is a bounded appearance proxy, not a depth/contact classification.
                var freshCoverage = g.Multiply(coverage, FoamInstantSupport(b, point, normal));
                if (scene.SurfPacket)
                {
                    waterSurfPhase = b.HistoryClockUniform("tidalSurfPhase", 0f);
                    // An overturning surface has no unique inverse world-XZ query. Its
                    // perspective-correct authored UV names the real rest triangle instead.
                    var packetPoint = point;
                    if (scene.ContinuousCrest)
                    {
                        // The callback has no public screen-UV parameter; project its
                        // already reconstructed visible point and snap to the same texel.
                        // Do not redeclare the owner's existing "uv" input symbol.
                        var screen = RenderViewShader.TexelUv(g, RenderViewShader.Project(g, point).Uv);
                        var record = g.Sample(b.Image("tidalCrestSurfaceUv", continuousCrestView!.Attachment("surface-uv")), screen, g.Constant(0f));
                        packetPoint = ContinuousCrestRecipe.RestFromRecord(b, record);
                        // Fresh pores belong to the same rest triangle as their support.
                        // Projecting the folded world XZ would collapse/stretch detail
                        // across the vertical lip. Retained coast material is unchanged.
                        currentCoordinate = g.Add(
                            g.Scale(g.Constant(Vector2.UnitX), g.Subtract(g.Dot(packetPoint, g.Constant(plane.AxisU)), g.Constant(Vector3.Dot(plane.Origin, plane.AxisU)))),
                            g.Scale(g.Constant(Vector2.UnitY), g.Subtract(g.Dot(packetPoint, g.Constant(plane.AxisV)), g.Constant(Vector3.Dot(plane.Origin, plane.AxisV)))));
                    }
                    var packet = SurfPacketRecipe.Sample(b, packetPoint, waterSurfPhase.Expression);
                    var packetFresh = packet.CrestFoam;
                    if(scene.ContinuousCrest)
                    {
                        var collapse=ContinuousBreakupRecipe.Collapse(b,g.Dot(packetPoint,g.Constant(Vector3.UnitX)),
                            waterSurfPhase.Expression,includeGradient:false,includeRate:false,includeImpact:false);
                        packetFresh=g.Multiply(packetFresh,g.Subtract(g.Constant(1f),
                            g.Scale(collapse.Value,g.Constant(ContinuousBreakupRecipe.LipLoss))));
                    }
                    // Read the same world-front as Geometry/source, rather than thresholding
                    // a separate screen slope into a broad unrelated white sheet.
                    // Bounded optical coverage for a dense, porous fresh roller.
                    // Its empty/outer support is exactly the same advancing crest.
                    freshCoverage = g.Subtract(g.Constant(1f), g.Pow(g.Subtract(g.Constant(1f),packetFresh),
                        g.Constant(scene.ContinuousCrest ? ContinuousFoamOpticalGain : 2f)));
                }
                var fresh = new ShaderWaterFoamMaterialSample(freshCoverage, g.Constant(0f), currentCoordinate);
                var identity = new ShaderWaterFoamMaterialDeformationSample(fresh,
                    g.Constant(new Vector4(1, 0, 0, 1)), g.Constant(new Vector4(1, 1, 1, 0)));
                var oldOptions = scene.SurfPacket ? SurfWhitewaterDetail : ReferenceWhitewaterDetail;
                var birthOptions = scene.ContinuousCrest ? ContinuousWhitewaterBirthDetail
                    : scene.SurfPacket ? SurfWhitewaterBirthDetail : ReferenceWhitewaterBirthDetail;
                ShaderExpr<ShaderFloat> oldDetail, freshDetail, oldAge;
                if (ReadFoamDeformation() == TidalCoveFoamDeformation.Gradient)
                {
                    var transported = materialCoast.SampleDeformation(b, point, FoamDeformation, "tidalFoamMaterial");
                    oldAge = transported.Material.Age;
                    transported = transported with { Material = TailAppearanceMaterial(b, transported.Material) };
                    oldDetail = detail.SampleDeformedMaterialCoverage(transported,
                        footprint, oldOptions);
                    freshDetail = detail.SampleDeformedMaterialCoverage(identity, footprint, birthOptions);
                }
                else
                {
                    var transported = materialCoast.SampleMaterial(b, point, "tidalFoamMaterial");
                    oldAge = transported.Age;
                    transported = TailAppearanceMaterial(b, transported);
                    oldDetail = detail.SampleMaterialCoverage(transported,
                        footprint, oldOptions.Detail);
                    freshDetail = detail.SampleMaterialCoverage(fresh, footprint, birthOptions.Detail);
                }
                var ageStage = FoamStageSmooth(b, oldAge, ReferenceFoamTailAgeStart, ReferenceFoamTailAgeEnd);
                oldDetail = g.Multiply(oldDetail, g.Subtract(g.Constant(1f),
                    g.Scale(ageStage, g.Constant(1 - (scene.SurfPacket ? .72f : ReferenceFoamResidualOpacity)))));
                // A newly aerated roll owns its holes. The older plane-mapped
                // cohort must not refill them; it remains intact in History and
                // becomes visible again as instantaneous birth support recedes.
                if(scene.ContinuousCrest) oldDetail=g.Multiply(oldDetail,g.Subtract(g.Constant(1f),
                    g.Scale(freshCoverage,g.Constant(ContinuousFoamBirthPriority))));
                // Fresh whitewater remains depth-limited. Retained material has a separate
                // thin-film gate, so a .2m Film transition does not hide it a second time.
                var depth = g.Subtract(g.Dot(point, g.Constant(Vector3.UnitY)), OpticalGround(b).Sample(point));
                if(scene.SurfPacket)
                {
                    freshDetail=g.Multiply(freshDetail,FoamStageSmooth(b,depth,ShoreFoamVisibleDepthStart,ShoreFoamVisibleDepthFull));
                    oldDetail=g.Multiply(oldDetail,FoamStageSmooth(b,depth,.001f,.012f));
                }
                var union = g.Subtract(g.Constant(1f), g.Multiply(g.Subtract(g.Constant(1f), freshDetail),
                    g.Subtract(g.Constant(1f), oldDetail)));
                var visible = g.Subtract(g.Constant(1f),
                    g.Pow(g.Subtract(g.Constant(1f), union), g.Constant(ReferenceFoamDisplayGain)));
                return scene.SurfPacket ? visible
                    : g.Multiply(visible,FoamStageSmooth(b,depth,ShoreFoamVisibleDepthStart,ShoreFoamVisibleDepthFull));
            }
            var detailed = ReadFoamDeformation() == TidalCoveFoamDeformation.Gradient
                ? detail.SampleDeformedMaterialCoverage(materialCoast.SampleDeformation(b, point, FoamDeformation, "tidalFoamMaterial"),
                    footprint, FoamDeformationDetail)
                : detail.SampleMaterialCoverage(materialCoast.SampleMaterial(b, point, "tidalFoamMaterial"), footprint, new() {
                    PatchWorldSize=FoamDetailSettings.PatchWorldSize, BubbleWorldSize=FoamDetailSettings.BubbleWorldSize,
                    BreakupStrength=FoamDetailSettings.BreakupStrength, BubbleStrength=FoamDetailSettings.BubbleStrength,
                    CoverageErosion=FoamDetailSettings.CoverageErosion });
            return g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),coverage),g.Subtract(g.Constant(1f),detailed)));
        }
        var flow = coast!.SampleFlow(b, point, "tidalFoamFlow");
        return WaterFoamDetailAuthoring.Bind(b, FoamDetail, "tidalFoamDetail")
            .SampleCoverage(point, coverage, flow, time.Expression, footprint, FoamDetailSettings);
    }

    // Same Sun and baked Sky as the Scene. A positive six-axis approximation of
    // diffuse irradiance/pi avoids a separate Cube sampler in the full eight-resource Color graph.
    // Coverage is applied once by WaterSurfaceAuthoring; this is unpremultiplied radiance.
    private ShaderExpr<ShaderFloat3> FoamRadiance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        var g = b.Graph;
        var light = WaterLight(b, point, normal);
        var incoming = g.Add(light.Sky, light.SurfaceSun);
        if (scene.ReferenceCoastQuality && materialCoast is not null)
        {
            // A bounded porous-cavity lighting proxy, driven by the same final, filtered
            // coverage. The actual resolved crest normal already shapes Sun/Sky lighting.
            // This changes unpremultiplied radiance; the engine applies coverage once.
            // It introduces neither a volume ray march nor a second material-field read.
            var core = g.Pow(coverage, g.Constant(.65f));
            var skyResponse = g.Add(g.Constant(ReferenceFoamSkyCavityMinimum),
                g.Scale(core, g.Constant(1 - ReferenceFoamSkyCavityMinimum)));
            var sunResponse = g.Add(g.Constant(ReferenceFoamSunCavityMinimum),
                g.Scale(core, g.Constant(1 - ReferenceFoamSunCavityMinimum)));
            incoming = g.Add(g.Scale(light.Sky, skyResponse), g.Scale(light.SurfaceSun, sunResponse));
        }
        if(scene.SurfPacket)
        {
            // Rounded porous whitewater has a distribution of micro-surface directions.
            // Use the same non-emissive Sun/Sky and Shadow, with a broad upward response.
            // A folded face can point away from the shared low Sun. Porous fresh
            // foam uses the same broad upward micro-surface response as the old
            // opaque cap; retain the real normal for water optics and Motion.
            // The returning lip needs broad diffuse illumination to remain white.
            // Directional Sky and filtered coverage retain its cavity contrast.
            // Coverage carries the same filtered pore/patch field into a local
            // porous-cavity response. This is not a geometry shadow ray march.
            float foamWrap = scene.ContinuousCrest ? ContinuousFoamNormalWrap : .75f;
            var micro = g.Add(normal,g.Constant(Vector3.UnitY*foamWrap,ShaderSemantic.WorldNormal));
            micro=g.Scale(micro,g.Pow(g.Max(g.Dot(micro,micro),g.Constant(1e-12f)),g.Constant(-.5f)));
            var cosine=g.Saturate(g.Dot(micro,g.Constant(scene.Sky.Model.Parameters.SunDirection)));
            var upward=scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
            float skyDirectional=scene.ContinuousCrest ? ContinuousFoamDirectionalSky : .45f;
            var sky=g.Add(g.Scale(light.Sky,g.Constant(skyDirectional)),
                g.Constant(new Vector3(upward.X,upward.Y,upward.Z)*(1-skyDirectional),ShaderSemantic.LinearColor));
            var solar=g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance,ShaderSemantic.LinearColor),
                g.Scale(g.Multiply(cosine,light.Visibility),g.Constant(1f/MathF.PI)));
            var core=g.Pow(coverage,g.Constant(.65f));
            float skyFloor=scene.ContinuousCrest ? ContinuousFoamSkyCavityMinimum : .86f;
            float sunFloor=scene.ContinuousCrest ? ContinuousFoamSunCavityMinimum : .70f;
            // Preserve the old literals, including float rounding, in other modes.
            float skyGain=scene.ContinuousCrest ? 1-ContinuousFoamSkyCavityMinimum : .14f;
            float sunGain=scene.ContinuousCrest ? 1-ContinuousFoamSunCavityMinimum : .30f;
            incoming=g.Add(g.Scale(sky,g.Add(g.Constant(skyFloor),g.Scale(core,g.Constant(skyGain)))),
                g.Scale(solar,g.Add(g.Constant(sunFloor),g.Scale(core,g.Constant(sunGain)))));
        }
        return g.Multiply(g.Constant(new Vector3(.82f, .87f, .88f), ShaderSemantic.LinearColor), incoming);
    }

    private readonly Dictionary<RenderShaderBuilder, WaterLightSample> waterLightSamples = [];
    private readonly record struct WaterLightSample(ShaderExpr<ShaderFloat3> Sky,
        ShaderExpr<ShaderFloat3> SurfaceSun, ShaderExpr<ShaderFloat> Visibility);

    private WaterLightSample WaterLight(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal)
    {
        if (waterLightSamples.TryGetValue(b, out var existing)) return existing;
        var g = b.Graph;
        var sky = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        {
            var component = g.Dot(normal, g.Constant(axis));
            var positive = scene.Environment.DiffuseCube.Sample(axis);
            var negative = scene.Environment.DiffuseCube.Sample(-axis);
            var radiance = g.Select(g.Less(g.Constant(0f), component),
                g.Constant(new Vector3(positive.X, positive.Y, positive.Z), ShaderSemantic.LinearColor),
                g.Constant(new Vector3(negative.X, negative.Y, negative.Z), ShaderSemantic.LinearColor));
            sky = g.Add(sky, g.Scale(radiance, g.Multiply(component, component)));
        }
        var cosine = g.Saturate(g.Dot(normal,
            g.Constant(scene.Sky.Model.Parameters.SunDirection)));
        var visibility = g.ShadowVisibility(b.Shadow("tidalFoamSun", scene.SunShadow), point);
        var solar = g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor),
            g.Scale(g.Multiply(cosine, visibility), g.Constant(1f / MathF.PI)));
        var sample = new WaterLightSample(sky, solar, visibility);
        waterLightSamples.Add(b, sample);
        return sample;
    }

    private static ShaderExpr<ShaderFloat> LightingRamp(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> x, float lo, float hi)
    {
        var t = g.Saturate(g.Divide(g.Subtract(x, g.Constant(lo)), g.Constant(hi - lo)));
        return g.Multiply(g.Multiply(t, t), g.Subtract(g.Constant(3f), g.Scale(t, g.Constant(2f))));
    }

    private ShaderExpr<ShaderFloat> WaterPhase(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> incident)
    {
        var g = b.Graph;
        // Incoming solar photons travel along -sun, outgoing direction is -incident.
        var cosine = g.Dot(incident, g.Constant(scene.Sky.Model.Parameters.SunDirection));
        var denominator = g.Max(g.Subtract(g.Constant(1 + WaterPhaseAnisotropy * WaterPhaseAnisotropy),
            g.Scale(cosine, g.Constant(2 * WaterPhaseAnisotropy))), g.Constant(.01f));
        return g.Divide(g.Constant((1 - WaterPhaseAnisotropy * WaterPhaseAnisotropy) / (4 * MathF.PI)),
            g.Pow(denominator, g.Constant(1.5f)));
    }

    private ShaderExpr<ShaderFloat3> WaterScatteringRadiance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat3> incident)
    {
        var g = b.Graph; var light = WaterLight(b, point, normal);
        var diffuse = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        var ambient = g.Constant(new Vector3(diffuse.X, diffuse.Y, diffuse.Z) * .48f, ShaderSemantic.LinearColor);
        var direct = g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance * .98f, ShaderSemantic.LinearColor),
            g.Multiply(g.Multiply(light.Visibility, WaterPhase(b, incident)),
                g.Subtract(g.Constant(1f), WaterCrest(b, point, normal).Support)));
        // sigma_s / sigma_t is explicit RGB single-scattering albedo. The engine applies
        // (1-exp(-sigma_t*path)) to this source for both accepted and fallback optical paths.
        return g.Multiply(g.Constant(WaterScatteringAlbedo, ShaderSemantic.LinearColor), g.Add(ambient, direct));
    }

    private ShaderExpr<ShaderFloat3> CrestTransmissionRadiance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat3> incident)
    {
        var g = b.Graph; var light = WaterLight(b, point, normal);
        var crestSample = WaterCrest(b, point, normal);
        var crest = crestSample.Support;
        // Explicit bounded local slab thickness; this is not a ray intersection with an underside.
        var thickness = crestSample.Thickness;
        var sunCosine = g.Max(g.Constant(.22f), g.Dot(normal, g.Constant(scene.Sky.Model.Parameters.SunDirection)));
        // Normal and direction have distinct public semantics. Project each into the
        // explicit world basis before the scalar pairing rather than mixing their types.
        var normalDirection = g.Constant(0f);
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            normalDirection = g.Add(normalDirection, g.Multiply(g.Dot(normal, g.Constant(axis)), g.Dot(incident, g.Constant(axis))));
        var viewCosine = g.Max(g.Constant(.22f), g.Subtract(g.Constant(0f), normalDirection));
        var sunPath = g.Min(g.Divide(thickness, sunCosine), g.Constant(3f));
        var viewPath = g.Min(g.Divide(thickness, viewCosine), g.Constant(3f));
        // A separately declared bubbly crest medium adds neutral bubble scattering to
        // the same RGB water extinction. Bulk direct scattering is suppressed by this
        // same support, so the crest contribution does not duplicate it at full support.
        var crestExtinction = WaterExtinction + new Vector3(CrestMicrobubbleScattering);
        var crestScattering = WaterExtinction * WaterScatteringAlbedo + new Vector3(CrestMicrobubbleScattering);
        var entrance = g.Exp(g.Scale(g.Constant(-crestExtinction), sunPath));
        var scattered = g.Subtract(g.Constant(Vector3.One), g.Exp(g.Scale(g.Constant(-crestExtinction), viewPath)));
        var spectral = g.Multiply(g.Multiply(entrance, scattered), g.Constant(crestScattering / crestExtinction));
        var solar = g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance * .98f, ShaderSemantic.LinearColor),
            g.Multiply(g.Multiply(light.Visibility, WaterPhase(b, incident)), crest));
        return g.Multiply(solar, spectral);
    }

    private readonly Dictionary<RenderShaderBuilder, WaterCrestSample> waterCrestSamples = [];
    private readonly record struct WaterCrestSample(ShaderExpr<ShaderFloat> Support, ShaderExpr<ShaderFloat> Thickness);
    private WaterCrestSample WaterCrest(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> normal)
    {
        if (waterCrestSamples.TryGetValue(b, out var existing)) return existing;
        var g = b.Graph; var height = g.Dot(point, g.Constant(Vector3.UnitY));
        var ground = OpticalGround(b).Sample(point);
        var wet = LightingRamp(g, g.Subtract(height, ground), .08f, .24f);
        var crest = g.Multiply(LightingRamp(g, height, .035f, .28f), wet);
        var tilt = LightingRamp(g, g.Subtract(g.Constant(1f), g.Dot(normal, g.Constant(Vector3.UnitY))), .012f, .16f);
        crest = g.Multiply(crest, g.Add(g.Constant(.2f), g.Scale(tilt, g.Constant(.8f))));
        var sample = new WaterCrestSample(crest,
            g.Lerp(g.Constant(CrestMaximumThickness), g.Constant(CrestMinimumThickness), crest));
        waterCrestSamples.Add(b, sample);
        return sample;
    }

    private ShaderExpr<ShaderFloat> FoamSource(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> fieldUv, ShaderExpr<ShaderFloat3> world)
    {
        var g = b.Graph; var settings = scene.Waves.Settings;
        g.OutlineComputeValidation();
        g.ReuseComputeConstantProofs();
        var terrain = WorldTerrainHeightAuthoring.BindAtlas(b, scene.Ground, scene.SeabedLookup, 256, 96);
        var worldUv = usesSpectralTime ? TemporalWorldUv(b, world) : WorldUv(b, world); var parameterUv = worldUv;
        var spatial = usesSpectralTime ? null : b.Buffer("foamInverseSpatial", waves!.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        if (!usesSpectralTime) Native(g, "coastInverse", ShaderValueType.Float2, ShaderSemantic.None,
            [new("worldUv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("f", ShaderValueType.Float)],
            "worldUv-f*data.yz*" + settings.Choppiness.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "/float2(64.0,56.0)");
        for (int i = 0; i < 6; i++)
        {
            var groundHeight = terrain.Sample(Rest(b, parameterUv));
            var factor = usesSpectralTime ? TemporalTaper(b, groundHeight) : Taper(b, groundHeight);
            if (usesSpectralTime)
            {
                var current = temporalWaves!.SampleParameterPosition(b, parameterUv, "coastalWave");
                var offset = g.Subtract(current, Rest(b, parameterUv));
                var offsetXZ = g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(offset, g.Constant(Vector3.UnitX))),
                    g.Scale(g.Constant(Vector2.UnitY), g.Dot(offset, g.Constant(Vector3.UnitZ))));
                parameterUv = g.Subtract(worldUv, g.Scale(g.Multiply(offsetXZ, g.Constant(new Vector2(1f / 64, 1f / 56))), factor));
            }
            else
            {
                var data = g.Sample(spatial!, g.Add(parameterUv, g.Constant(new Vector2(.5f / settings.Resolution))), g.Constant(0f));
                parameterUv = g.Call<ShaderFloat2>("coastInverse", null, ShaderValue.From(worldUv), ShaderValue.From(data), ShaderValue.From(factor));
            }
        }
        var surface = CoastalSample(b, parameterUv, terrain, world);
        coastSamples[b] = surface.Contact;
        if (scene.SurfPacket)
        {
            var packet = surfPacketSamples[b];
            var wet = FoamStageSmooth(b, surface.Contact.Thickness, .035f, .12f);
            // Birth is confined to this advancing front. The existing History owns its tail,
            // age and material coordinates; old random FFT crests are not extra emitters.
            var crest=g.Multiply(packet.CrestFoam,wet);
            if (!scene.ContinuousCrest) return crest;
            // A falling front can reach a thin wet film. Keep its birthplace gate
            // separate from the deeper crest gate; the existing History retains it.
            var thinWet=FoamStageSmooth(b,surface.Contact.Thickness,.002f,.025f);
            var shallow=g.Subtract(g.Constant(1f),FoamStageSmooth(b,surface.Contact.Thickness,.35f,.8f));
            var impact=g.Multiply(impactFoamSamples[b],g.Multiply(thinWet,shallow));
            return g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),crest),g.Subtract(g.Constant(1f),impact)));
        }
        // The crest source uses the same authored coastal height gradient and contact as Geometry.
        // This inverse-world query intentionally retains raw tangents for the horizontal Jacobian;
        // its contact gradient, rather than those raw vertical slopes, carries the new crest profile.
        // It is an authored spilling-crest proxy, not an overturning or energy-dissipation solver.
        string foamSource = "1.0-(1.0-state.w*smoothstep(0.015,0.06,state.y)*(1.0-smoothstep(0.08,0.38,state.y))"
            + "*saturate(0.2+abs(state.z)*0.35))*(1.0-saturate((1.0-(tx.x*tz.z-tx.z*tz.x))/0.09))*(1.0-events.w)";
        if (scene.ReferenceCoastQuality)
        {
            string tilt = "(1.0-rsqrt(1.0+dot(slope,slope)))";
            // state.z is signed shoreward FLOW speed, not height rate. Prefer advancing
            // water while retaining a small bounded backwash source and the existing events.
            string advance = "(0.12+0.88*smoothstep(0.0,0.9,state.z))";
            string shoreline = "state.w*smoothstep(0.015,0.06,state.y)"
                + "*(1.0-smoothstep(0.08,0.24,state.y))*" + advance;
            string compression = "saturate((1.0-(tx.x*tz.z-tx.z*tz.x))/0.09)";
            string crest = "smoothstep(0.025,0.16,state.x)*smoothstep(0.008,0.06," + tilt + ")"
                + "*(1.0-smoothstep(0.8,1.5,state.y))*state.w*" + advance;
            foamSource = "1.0-(1.0-(" + crest + "))*(1.0-(" + shoreline + "))"
                + "*(1.0-(" + compression + "))*(1.0-events.w)";
            Native(g, "coastFoamSource", ShaderValueType.Float, ShaderSemantic.None,
                [new("state", ShaderValueType.Float4), new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3),
                    new("events", ShaderValueType.Float4), new("slope", ShaderValueType.Float2)], foamSource);
            var source = g.Call<ShaderFloat>("coastFoamSource", null, ShaderValue.From(surface.Contact.Signal),
                ShaderValue.From(surface.Surface.TangentX), ShaderValue.From(surface.Surface.TangentZ),
                ShaderValue.From(surface.Events), ShaderValue.From(surface.Contact.HeightGradient));
            if (!usesSpectralTime) return source;
            var birth = WhitewaterCrestBirth(b, surface.Contact);
            var forward = FoamStageSmooth(b, g.Component(surface.Contact.Signal, 2), 0, .9f);
            birth = g.Multiply(birth, g.Add(g.Constant(.12f), g.Scale(forward, g.Constant(.88f))));
            return g.Subtract(g.Constant(1f), g.Multiply(g.Subtract(g.Constant(1f), source),
                g.Subtract(g.Constant(1f), birth)));
        }
        Native(g, "coastFoamSource", ShaderValueType.Float, ShaderSemantic.None,
            [new("state", ShaderValueType.Float4), new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3),
                new("events", ShaderValueType.Float4)],
            foamSource);
        return g.Call<ShaderFloat>("coastFoamSource", null, ShaderValue.From(surface.Contact.Signal),
            ShaderValue.From(surface.Surface.TangentX), ShaderValue.From(surface.Surface.TangentZ), ShaderValue.From(surface.Events));
    }

    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] arguments, string expression, ShaderStage[]? stages = null)
        => g.EnsureNative(new(name, type, semantic, arguments, expression, stages ?? [ShaderStage.Compute], ["float32"])
        { Source = new("<TidalCovePipeline>", Symbol: name) });
}
