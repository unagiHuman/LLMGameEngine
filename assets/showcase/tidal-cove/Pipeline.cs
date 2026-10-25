using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;
using ShaderSurfPacketSample = Samples.TidalCove.SurfPacketRecipe.ShaderSurfPacketSample;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

internal enum TidalShoreSourceDiagnostic { None, Layers, Fresh, Transported, Edge }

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
    internal static TidalShoreSourceDiagnostic SourceDiagnosticMode => Environment.GetEnvironmentVariable("TIDAL_SHORE_LAYER_DIAGNOSTIC") switch
    { null or "" or "None" => TidalShoreSourceDiagnostic.None, "Layers" => TidalShoreSourceDiagnostic.Layers,
        "Fresh" => TidalShoreSourceDiagnostic.Fresh, "Transported" => TidalShoreSourceDiagnostic.Transported,
        "Edge" => TidalShoreSourceDiagnostic.Edge,
        _ => throw new InvalidOperationException("TIDAL_SHORE_LAYER_DIAGNOSTIC: Expected None, Layers, Fresh, Transported or Edge.") };
    internal static bool ShoreLayerDiagnostic => SourceDiagnosticMode != TidalShoreSourceDiagnostic.None;
    // Same shader structure for four numeric diagnostic selections. Normal
    // production has no diagnostic parameter or extra resource.
    private static int ContactStageDiagnostic => Environment.GetEnvironmentVariable("TIDAL_FOAM_SEAT_DIAGNOSTIC") switch
    {null or "" or "0"=>0,"1"=>1,"2"=>2,"3"=>3,"4"=>4,
        _=>throw new InvalidOperationException("TIDAL_FOAM_SEAT_DIAGNOSTIC: Expected 0..4.")};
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
    private OceanGeometryVertexFieldComposition? waterlineGeometry;
    private BreakerFoamAuthoring? breakerFoam;
    private CoastalFoamLayerField? coastalFoamLayer;
    private CoastalFoamSheetAuthoring? coastalFoamSheet;
    private ShoreFoamIntegrationAuthoring? integratedShoreFoam;
    internal static bool FoamLayerEnabled => Environment.GetEnvironmentVariable("TIDAL_FOAM_LAYER") switch
    {
        null or "" or "Density" => true,
        "Legacy" => false,
        _ => throw new InvalidOperationException("TIDAL_FOAM_LAYER: Expected Density or Legacy.")
    };
    private BreakerFoamFootprintField? breakerFootprint;
    private RenderHistory? breakerLandingHistory;
    private readonly Dictionary<RenderShaderBuilder, ShaderExpr<ShaderFloat4>> breakerWashSamples = [];
    private readonly Dictionary<RenderShaderBuilder,ShaderExpr<ShaderBool>> foamWaterVisibility = [];
    private CameraHeightfieldLatticeComposition? cameraLattice;
    private RenderDeferredOutputs? continuousCrestView;
    private RenderShaderParameter<ShaderFloat>? geometryDetailTime;
    private RenderShaderParameter<ShaderFloat>? geometrySurfPhase, coastSurfPhase, waterSurfPhase;
    private RenderShaderParameter<ShaderFloat>? waterFilmPhase;
    private readonly Dictionary<RenderShaderBuilder, ShaderSurfPacketSample> surfPacketSamples = [];
    private readonly Dictionary<RenderShaderBuilder, ShaderExpr<ShaderFloat>> impactFoamSamples = [];
    private readonly Dictionary<RenderShaderBuilder, ShaderExpr<ShaderFloat>> washFoamSamples = [];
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
    private RenderShaderParameter<ShaderFloat>? contactStageParameter;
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
    internal const float WaterlineFoamDepthStart=.002f, WaterlineFoamDepthFull=.004f;
    internal const float WaterlineFoamDepthFade=.022f, WaterlineFoamDepthEnd=.026f;
    internal const float SandFoamResidualStrength=.25f;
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
    // The same owned atlas controls the outer skirt. Fresh raised cores are
    // nearly opaque; older transported material retains its separate erosion.
    internal const float WaterlineFoamInputCoverage=.65f, WaterlineFoamMaximumCoverage=.98f;
    internal static readonly WaterFoamMaterialDeformationDetailOptions ContinuousWaterlineDetail = ContinuousWhitewaterBirthDetail with
    { Detail=ContinuousWhitewaterBirthDetail.Detail with { PatchWorldSize=1.2f,BubbleWorldSize=.8f,
        BreakupStrength=1f,BubbleStrength=.90f,CoverageErosion=.95f,AgeErosionStartSeconds=.25f,
        AgeErosionEndSeconds=4f,MaximumAgeCoverageLoss=.35f }, SplitAgeStartSeconds=.25f,
        SplitAgeEndSeconds=3.5f,MaximumSplitCoverageLoss=.30f };
    internal const float ContinuousFoamNormalWrap=1.45f, ContinuousFoamDirectionalSky=.40f, ContinuousFoamBirthPriority=.40f;
    internal const float ContinuousFoamSkyCavityMinimum=.82f, ContinuousFoamSunCavityMinimum=.55f;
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
    private static readonly Lazy<FoamDetailTexture> IrregularFoamDetail = new(() =>
        CoastalFoamDetail.Create(FoamDetailResolution, FoamDetailSeed, irregular:true));
    private FoamDetailTexture AuthorFoamDetail => scene.ContinuousCrest ? IrregularFoamDetail.Value : ReferenceFoamDetail;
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
            throw new InvalidOperationException("Shore Layers/Fresh/Transported/Edge requires Surface mode without another diagnostic.");
        if (SourceDiagnosticMode is TidalShoreSourceDiagnostic.Fresh or TidalShoreSourceDiagnostic.Transported or TidalShoreSourceDiagnostic.Edge
            && (!scene.ContinuousCrest || !scene.ReferenceCoastQuality || !usesSpectralTime || ReadFoamTransport() != TidalCoveFoamTransport.Material))
            throw new InvalidOperationException("Shore Fresh/Transported/Edge requires Continuous/Reference/Spectral/Material.");
        if (ShadowDiagnostic && diagnostic != WaterSurfaceDiagnosticView.None)
            throw new InvalidOperationException("Select one of shadow visibility or water optics diagnostics.");
        if (underwater && diagnostic != WaterSurfaceDiagnosticView.None)
            throw new InvalidOperationException("TIDAL_WATER_DIAGNOSTIC: Air-side diagnostics require Surface mode.");
        cloudDensity = AtmosphereAppearance.CreateDensity(scene.Cloud, scene.CumulusAppearance);
    }

    internal static MaterialProgramBinding MaterialBinding(Vector3 emission, float sandWeight = 0,
        bool persistentWetness=false, bool detailed=false, RenderDirectionalShadow? causticShadow=null,
        float? foamNormalWrap=null, bool shoreFoam=false, bool irregularFoam=false,bool foamLayer=false)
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
        // Every material using SandProgram declares this fourth owned texture,
        // including sandWeight=0 stone receivers. Appearance.Attach merges it.
        if(shoreFoam&&!foamLayer) binding=new(binding.ProgramId,binding.Uniforms,
            new Dictionary<string,Texture2DAsset>{{"tidalSandFoamDetail",(irregularFoam?IrregularFoamDetail.Value:ReferenceFoamDetail).Texture}},
            binding.Lighting,binding.Cubes,binding.Shadows,binding.Fields);
        var fields = new Dictionary<string,RenderMaterialFieldBinding>
        { {"coastWetness",new(CoastFieldResource,ReadFoamTransport()==TidalCoveFoamTransport.Material?256:128,128,TextureFilter.Linear,TextureAddress.Clamp)} };
        if(foamLayer)fields.Add("coastalFoamLayer",new("user-buffer-coastal-foam-layer",512,128,TextureFilter.Linear,TextureAddress.Clamp));
        if (causticShadow is not null)
        {
            int causticWidth=ReadCausticQuality()==TidalCoveCausticQuality.Near?2*CausticResolution:CausticResolution;
            fields.Add("tidalCausticDensity",new(CausticFieldResource,causticWidth,CausticResolution,TextureFilter.Linear,TextureAddress.Clamp));
            binding=binding.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"tidalCausticSun",causticShadow}});
        }
        return binding.WithFields(fields);
    }

    internal static MaterialProgramBinding WithShoreFoamGrain(MaterialProgramBinding binding,bool opaqueFoam,bool irregular=false,bool resolvedBreaker=false)
    {
        var uniforms=binding.Uniforms.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
        uniforms["tidalOpaqueFoam"]=[opaqueFoam?1f:0f];
        uniforms["tidalOpaqueFoamWrap"]=[resolvedBreaker ? 1.05f : 1.45f];
        return new(binding.ProgramId,uniforms,
            new Dictionary<string,Texture2DAsset>{{"shoreFoamGrain",(irregular?IrregularFoamDetail.Value:ReferenceFoamDetail).Texture}},
            binding.Lighting,binding.Cubes,binding.Shadows,binding.Fields);
    }

    internal RenderColor Compose(RenderAuthoringComposer c)
    {
        sharedWaterShading = null;
        shoreReflection = null;
        waterLightSamples.Clear();
        waterCrestSamples.Clear();
        surfPacketSamples.Clear();
        impactFoamSamples.Clear();
        washFoamSamples.Clear();
        shoreWashSamples.Clear();
        cohortGeometrySupports.Clear(); cohortGeometryCrowns.Clear();
        geometrySurfPhase = coastSurfPhase = waterSurfPhase = null;
        waterFilmPhase = null;
        waterlineGeometry = null;
        breakerFoam = null;
        coastalFoamLayer = null;
        coastalFoamSheet = null;
        integratedShoreFoam = null;
        breakerFootprint = null;
        breakerLandingHistory = null; breakerWashSamples.Clear();
        foamWaterVisibility.Clear();
        c.Resources.UseResourceProfile(scene.ActiveBreakerFoam || scene.IntegratedShoreFoam ? RenderResourceProfile.ComposedGeometry : RenderResourceProfile.Extended);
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
        // Coast reads only the prior successful detach/contact state. Its current
        // producer depends on final water, which itself reads the current Coast
        // relief. That explicit one-frame delay breaks the feedback cycle.
        if (scene.ActiveBreakerFoam)
            breakerLandingHistory = c.Resources.NumericHistory("breaker-detach", BreakerFoamLandingState.Extent);
        if (!underwater)
        {
            var coastOptions = new WaterCoastOptions
            { Foam=new(){Resolution=128,Origin=TidalCoveScene.WaterOrigin-new Vector3(32,0,28),Size=scene.ContinuousCrest?scene.Ground.Domain.Size:TidalCoveScene.WaterSize,
                MaximumFlowSpeed=Runup.MaximumFlowSpeed,ProductionRate=CoastFoamProduction,DecayRate=scene.SurfPacket ? .20f : CoastFoamDecay,Boundary=WaterFoamBoundary.Clear,MaximumDeltaSeconds=.5f},
                WettingRate=8,DryingRate=.045f,
                // Material advection consumes the authored flow inside its producer.
                // Its exported debug flow has no reader in this path; exchange that
                // unused graph resource for the explicit current vertex field.
                ExportFlowField=!(scene.ContinuousCrest && ReadFoamTransport()==TidalCoveFoamTransport.Material) };
            if (ReadFoamTransport() == TidalCoveFoamTransport.Material)
                materialCoast = WaterFoamAuthoring.BuildCoastMaterial(c,"tidal-coast",FoamSource,GroundContact,
                new() { Coast=coastOptions }, initialTime:0, flowSource:FoamFlow);
            else
            {
                coast=WaterFoamAuthoring.BuildCoast(c,"tidal-coast",FoamSource,GroundContact,coastOptions,
                    initialTime:0,flowSource:FoamFlow);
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
                var sample = coastal.Data.RequireTemporal(b).Surface;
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
            waterlineGeometry = OceanGeometryAuthoring.BuildWithVertexField(c, scene.GeneratedGrid, TidalCoveScene.WaterMesh,
                "tidal-geometry", ContinuousCrestRecipe.Bounds(CoastalBounds()), (b, uv) =>
                {
                    var rest = ContinuousCrestRecipe.Rest(b, uv);
                    localGeometryCorners.Add(b, b.Graph.Constant(new Vector3(-35, 0, -29.5f), ShaderSemantic.WorldPosition));
                    var terrain = PrepareSurface(b);
                    var coastal = CoastalTemporalSample(b, TemporalWorldUv(b, rest), terrain,
                        renderedDetailClock: geometryDetailTime?.Expression, heightfieldRest: rest);
                    var rim = ApplyWaterlineRelief(b, coastal.Data.RequireTemporal(b).Surface, coastal.Ground, geometryDetailTime!.Expression);
                    var folded = ContinuousCrestRecipe.Fold(b, rest, rim.Surface, coastal.Ground, geometrySurfPhase!.Expression);
                    folded = ApplyFoamTailRelief(b, folded, coastal.Contact, terrain.SampleWithGradient(folded.Position), geometryDetailTime?.Expression);
                    // Generic geometry stores local numerical coordinates. This identity
                    // instance projects WorldPosition explicitly, as the existing fixed
                    // OceanSurfaceRecipe does; no implicit semantic cast is introduced.
                    var g = b.Graph; var p = folded.Position;
                    // Integrated closed foam explicitly owns field.x as signed
                    // pre-Film physical contact depth. Its search must not read
                    // false wet patches caused by interpolating dry water and
                    // terrain on different grids. Legacy keeps its exact field.
                    var currentFieldX = scene.IntegratedShoreFoam
                        ? g.Subtract(coastal.Contact.SurfaceHeight, coastal.Ground.Height)
                        : g.Component(rim.Field,0);
                    return (folded with { Position = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),g.Dot(p,g.Constant(Vector3.UnitX))),
                        g.Scale(g.Constant(Vector3.UnitY),g.Dot(p,g.Constant(Vector3.UnitY)))),
                        g.Scale(g.Constant(Vector3.UnitZ),g.Dot(p,g.Constant(Vector3.UnitZ)))) },
                        g.Compose(g.Add(g.Scale(g.Constant(Vector3.UnitX),currentFieldX),
                            g.Add(g.Scale(g.Constant(Vector3.UnitY),cohortGeometryCrowns[b]),
                                g.Scale(g.Constant(Vector3.UnitZ),g.Component(rim.Field,2)))),cohortGeometrySupports[b]));
                });
            geometry = generatedWater = waterlineGeometry.Geometry;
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
                    var sample = ApplyFoamTailRelief(b, coastal.Data.RequireTemporal(b).Surface, coastal.Contact, coastal.Ground, geometryDetailTime?.Expression);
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
        if (scene.ActiveBreakerFoam && FoamLayerEnabled)
            coastalFoamLayer=new(c,materialCoast ?? throw new InvalidOperationException("BREAKER_CONTACT_MATERIAL_REQUIRED"),AuthorFoamDetail);
        if (scene.ActiveBreakerFoam) breakerFoam = new(c,scene,geometry,breakerLandingHistory!,
            materialCoast ?? throw new InvalidOperationException("BREAKER_CONTACT_MATERIAL_REQUIRED"),coastalFoamLayer);
        if(coastalFoamLayer is not null)coastalFoamSheet=new(c,scene,geometry,coastalFoamLayer);
        if (breakerFoam is not null && coastalFoamLayer is null)
            breakerFootprint=new(c,waterlineGeometry!.Field,breakerFoam.CurrentWorlds);
        if (scene.IntegratedShoreFoam) integratedShoreFoam = new(c,scene,geometry,
            waterlineGeometry?.Field ?? throw new InvalidOperationException("SHORE_LAB_CURRENT_CONTACT_FIELD_REQUIRED"));
        RegisterMaterials(c);
        var layout = underwater ? RenderGBufferLayout.StandardHalf
            : scene.ActiveBreakerFoam || scene.OpaqueShoreFoamClumps&&ShoreFoamClumpRecipe.DeformationMotionEnabled
                ? RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation : RenderGBufferLayout.StandardHalfWithSurfaceUv;
        var view = c.Deferred("tidal-view", "world", "view", Lighting("tidalMainLighting", layout, shadow),
            memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("background", RenderSceneSelection.Exclude(1), Lighting("tidalBackgroundLighting",
                scene.ActiveBreakerFoam || scene.OpaqueShoreFoamClumps&&ShoreFoamClumpRecipe.DeformationMotionEnabled ? RenderGBufferLayout.StandardHalf : layout, shadow))]);
        // Main and background now retain distinct owned raster products. Release only
        // the optional development cache before authoring Color/Compute; keep its 32/64MiB cap.
        if(scene.IntegratedShoreFoam||scene.ActiveBreakerFoam||scene.OpaqueShoreFoamClumps&&ShoreFoamClumpRecipe.DeformationMotionEnabled)c.ReleaseCookCache();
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
        contactStageParameter=null;
        var appearance = new WaterSurfaceAppearance
            {
                SurfaceVisibility=coastalFoamSheet is null?null:(b,point,depthVisible)=>
                {
                    var g=b.Graph;
                    var identity=RenderMotionShader.SurfaceIdentity(g,b.Motion("tidalWaterSelection",view.Motion),
                        RenderViewShader.TexelUv(g,RenderViewShader.Project(g,point).Uv));
                    Native(g,"tidalWaterObjectSelected",ShaderValueType.Bool,ShaderSemantic.None,
                        [new("id",ShaderValueType.Float4)],"id.x==1.0&&id.y==0.0&&id.w==1.0",[ShaderStage.Compute]);
                    var checkedIdentity=g.Divide(identity,g.Constant(Vector4.One));
                    return g.Select(depthVisible,g.Call<ShaderBool>("tidalWaterObjectSelected",null,ShaderValue.From(checkedIdentity)),g.Constant(false));
                },
            ReuseOpticalTerms=ReadReuseOption("TIDAL_OPTICAL_REUSE"),
                FoamCompositing = scene.ContinuousCrest ? WaterSurfaceFoamCompositing.IndependentCoverage
                    : WaterSurfaceFoamCompositing.WithinSurface,
                FoamCoverage = scene.ContinuousCrest ? null : FoamAppearance,
                FoamCoverageWithVisibility = scene.ContinuousCrest ? (b,p,n,f,active) =>
                { foamWaterVisibility[b]=active;return FoamAppearance(b,p,n,f); } : null,
                FoamRadiance = usesFoamLighting ? FoamRadiance : null,
                ScatteringRadiance = usesWaterLighting ? WaterScatteringRadiance : null,
                TransmissionRadiance = usesWaterLighting ? CrestTransmissionRadiance : null,
                SurfaceCoverageFromFoam = (b, point, foamCoverage) =>
                {
                    var g=b.Graph;var height=g.Dot(point,g.Constant(Vector3.UnitY));
                    var ground=OpticalGround(b).Sample(point);
                    var film=WaterFilmAuthoring.Coverage(b,height,ground,SurfaceFilm);
                    if (scene.ActiveBreakerFoam)
                    {
                        // Signal's independent foam coefficient already reads the
                        // current contact/material envelope and same-frame coarse
                        // water support. Reuse it here, across the Signal/Color
                        // boundary, rather than query another packet/texture clock.
                        film = ContactSupportedFilm(b, point, ground, film, foamCoverage,coastalFoamLayer is not null);
                    }
                    else if (scene.ContinuousCrest)
                    {
                        waterFilmPhase = b.HistoryClockUniform("tidalSwashFilmPhase", 0f);
                        film = ThinRearSwashFilm(b, point, ground, film, waterFilmPhase.Expression);
                    }
                    // Independent screen coverage: wet water occupies the part
                    // not covered by foam. The engine normalizes only the inner
                    // colour mix, keeping final foam coverage from being squared.
                    // Add form preserves s>=f for dry Film in float32. The
                    // subtraction form of the same union can round below f.
                    return scene.ContinuousCrest ? g.Add(foamCoverage,
                        g.Multiply(g.Subtract(g.Constant(1f),foamCoverage),film)) : film;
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
            return OceanSurfaceData.FromRaster(b, "tidal-water-view", view, point, normal)
                .WithOpticalShading(b, new(detail.Normal, detail.Footprint)).RequireOpticalShading(b);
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
        if(ContactStageDiagnostic!=0 && breakerFootprint is not null)
        {
            // Explicit small numeric snapshot of the Signal's current foam alpha,
            // over the near-view shoreline ROI. No full-frame diagnostic readback.
            var db=new RenderShaderBuilder(RenderShaderKind.Compute);var dg=db.Graph;
            var duv=dg.Input<ShaderFloat2>("uv");
            var sourceUv=dg.Add(dg.Multiply(duv,dg.Constant(new Vector2(1,280f/1080))),dg.Constant(new Vector2(0,720f/1080)));
            var values=dg.Sample(db.Buffer("seatSignal",water.Signal,TextureFilter.Nearest),sourceUv,dg.Constant(0f));
            var output=c.Resources.StorageBuffer("foam-seat-diagnostic",new(128,64));
            c.Compute("foam-seat-diagnostic",output,db.Build("foamSeatDiagnostic",values));
        }
        // Clear-depth sky/Cloud uses the explicitly supplied same-View background in the existing water Color pass.
        var merged = water.Color;
        if (shoreLayerDiagnostic) return ShoreLayers(c, view, merged);
        // A declared diagnostic composition bypasses appearance History so its binary masks remain readable.
        if (diagnostic != WaterSurfaceDiagnosticView.None) return merged;
        if (!scene.IntegratedShoreFoam) merged = ApplyAir(c, view, merged);
        // The optical signal's final read precedes Motion, permitting their explicit transient alias.
        var motionBuffer = coastalFoamSheet is not null ? coastalFoamSheet.BuildMotion(c,view) : (cameraLattice is not null
            ? CameraHeightfieldLatticeAuthoring.BuildMotion(c, view, cameraLattice, "tidal-motion", 1,
                motionLifetime: RenderResourceLifetime.FrameTransient)
            : GeometryDeformationMotionAuthoring.Build(c, view, TidalCoveScene.WaterMesh,
            "tidal-motion", geometry.Vertices, scene.GeneratedGrid.Width, scene.GeneratedGrid.Height,
            objectId: 1, motionLifetime: RenderResourceLifetime.FrameTransient)).Motion;
        var temporal = ApplyWaterTemporal(c, view, merged, motionBuffer);
        if (scene.IntegratedShoreFoam)
        {
            // The water History owns water motion/depth. Current foam has no matching
            // previous vertex stream: composite it afterwards, then fog both together.
            temporal = c.PremultipliedLayer("tidal-shore-foam", temporal, view.Depth,
                RenderSceneSelection.Include(scene.IntegratedFoamObjectIds.ToArray()));
            temporal = ApplyAir(c, view, temporal);
        }
        return ApplyLensGlare(c, view, temporal, visibleCloudTransport
            ?? throw new RenderContractException("TIDAL_LENS_CLOUD_TRANSPORT_REQUIRED"));
    }

    private void RegisterMaterials(RenderAuthoringComposer c)
    {
        if (scene.IntegratedShoreFoam)
            c.Material(ShoreFoamIntegrationMaterial.ProgramId,
                ShoreFoamIntegrationMaterial.Definition(scene.Lighting, scene.Environment, scene.SunShadow,
                    integratedShoreFoam?.State ?? throw new RenderContractException("TIDAL_SHORE_CURRENT_STATE_REQUIRED")));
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
        if (scene.OpaqueShoreFoamClumps || scene.ActiveBreakerFoam) plainSurface=ApplyShoreFoamMaterial(plain,plainSurface);
        c.Material(MaterialProgram, plain.BuildSurface("tidalSurfaceMain", plainSurface with
        { Emission = plain.Uniform("tidalEmission", Vector3.Zero, ShaderSemantic.LinearColor).Expression }));
        if(coastalFoamLayer is not null)RegisterCoastalFoamLayerMaterial(c,sheet:true);
        RegisterAppearanceMaterial(c, DetailProgram, false);
        if (coast is not null || materialCoast is not null) RegisterAppearanceMaterial(c, SandProgram, true);
    }

    internal const string FoamLayerMaterialProgram="tidalFoamLayerSurface";
    internal const string FoamSheetMaterialProgram="tidalFoamSheetSurface";
    private void RegisterCoastalFoamLayerMaterial(RenderAuthoringComposer c,bool sheet=false)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;
        b.Uniform("tidalSandWeight",0f);
        var uv=g.Input<ShaderFloat2>("uv");
        var geometricSurface=b.MaterialSurface();
        var surface=sheet?geometricSurface:ApplyShoreFoamMaterial(b,geometricSurface,uv);
        Native(g,"coastalFoamMaterialRest",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [new("uv",ShaderValueType.Float2)],
            "all((asuint(uv)&2139095040)!=2139095040)?float3(-11.0+(uv.x-4.0)*16.0,0.0,-1.0+uv.y*6.0):float3(asfloat(2143289344))",
            [ShaderStage.Fragment]);
        var rest=g.Call<ShaderFloat3>("coastalFoamMaterialRest",null,ShaderValue.From(uv));
        var field=coastalFoamLayer!.Read(b,rest);
        var isLayer=sheet?g.Constant(true):g.Call<ShaderBool>("coastalFoamLayerIsVertex",null,ShaderValue.From(uv));
        var safeRest=g.Select(isLayer,rest,g.Constant(new Vector3(-3,0,2),ShaderSemantic.WorldPosition));
        var material=materialCoast!.SampleMaterial(b,safeRest,"coastalFoamMicroCoast");
        var micro=CoastalFoamLayerGeometry.MicroPorosity(b,material.MaterialCoordinate,field);
        var layerNormal=sheet?CoastalFoamLayerGeometry.SheetMaterialNormal(b,geometricSurface.Normal,micro.RawHeight,micro.Weight)
            :CoastalFoamLayerGeometry.MaterialNormal(b,safeRest,coastalFoamLayer,
                geometricSurface.Normal,generatedWater ?? throw new InvalidOperationException("COASTAL_FOAM_CURRENT_WATER_REQUIRED"),micro.Height);
        var porous=g.Add(layerNormal,g.Scale(g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal),g.Constant(.10f)));
        porous=g.Scale(porous,g.Pow(g.Max(g.Dot(porous,porous),g.Constant(1e-12f)),g.Constant(-.5f)));
        surface=surface with {Normal=g.Select(isLayer,porous,surface.Normal)};
        Native(g,"coastalFoamMaterialColour",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("base",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("uv",ShaderValueType.Float2),new("field",ShaderValueType.Float4),new("optical",ShaderValueType.Float),new("face",ShaderValueType.Float),new("cavity",ShaderValueType.Float)],
            (sheet?"":"uv.x>=4.0&&uv.x<=5.0&&uv.y>=0.0&&uv.y<=1.0?")
            +"float4(base.rgb*(0.82+0.18*smoothstep(0.006,0.018,field.y))*(1.0-0.22*cavity),saturate((optical-0.60)/0.20)*face)"+(sheet?"":":base"),
            [ShaderStage.Fragment]);
        // Thin supported edges are damp and smoother; dense bodies retain a
        // rough porous response. Both follow the same metre thickness, with no
        // large grain normal or independent white-rim texture.
        Native(g,"coastalFoamMaterialRoughness",ShaderValueType.Float,ShaderSemantic.None,
            [new("rough",ShaderValueType.Float),new("uv",ShaderValueType.Float2),new("field",ShaderValueType.Float4)],
            sheet?"0.52+0.42*smoothstep(0.006,0.016,field.y)":"uv.x>=4.0&&uv.x<=5.0&&uv.y>=0.0&&uv.y<=1.0?0.52+0.42*smoothstep(0.006,0.016,field.y):rough",
            [ShaderStage.Fragment]);
        // The sheet has the water's indexed top triangles and no internal cap
        // fans. Only the legacy closed-cell path needs the rank mask.
        var face=sheet?g.Constant(1f):g.Select(isLayer,CoastalFoamLayerGeometry.MaterialFaceSupport(b,uv),g.Constant(1f));
        var color=g.Call<ShaderFloat4>("coastalFoamMaterialColour",null,ShaderValue.From(surface.BaseColor),ShaderValue.From(uv),ShaderValue.From(field),
            ShaderValue.From(coastalFoamLayer.OpticalOpacity(b,field)),ShaderValue.From(face),ShaderValue.From(micro.Cavity));
        c.Material(sheet?FoamSheetMaterialProgram:FoamLayerMaterialProgram,b.BuildMaskedSurface(sheet?"tidalCoastalFoamSheet":"tidalCoastalFoam",surface with
        {BaseColor=color,Roughness=g.Call<ShaderFloat>("coastalFoamMaterialRoughness",null,ShaderValue.From(surface.Roughness),ShaderValue.From(uv),ShaderValue.From(field)),
         Emission=b.Uniform("tidalEmission",Vector3.Zero,ShaderSemantic.LinearColor).Expression}));
    }

    private ShaderMaterialSurface ApplyShoreFoamMaterial(RenderShaderBuilder b,ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat2>? materialUv=null)
    {
        var g=b.Graph;
        // The immutable lobe UV moves with its closed shell. Fine pores do not reset
        // with the elapsed clock or slide over the sand as world-projected decoration.
        var uv=materialUv??g.Input<ShaderFloat2>("uv");
        var grainUv=g.Scale(uv,g.Constant(.28f));
        var texture=b.Texture("shoreFoamGrain",AuthorFoamDetail.Texture);
        float step=1f/FoamDetailResolution;
        ShaderExpr<ShaderFloat> Mip()=>g.Min(g.Max(ShaderTextureFootprint.MipLevel(g,grainUv,g.Constant(new Vector2(FoamDetailResolution))),
            g.Constant(0f)),g.Constant(7f));
        Native(g,"tidalOpaqueFoamPores",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("base",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("grain",ShaderValueType.Float4)],
            "float4(base.rgb*(0.88+0.12*sqrt(grain.y))*(0.98+0.02*grain.x),base.a)",[ShaderStage.Fragment]);
        Native(g,"tidalOpaqueFoamNormal",ShaderValueType.Float3,ShaderSemantic.TangentNormal,
            [new("left",ShaderValueType.Float4),new("right",ShaderValueType.Float4),
             new("down",ShaderValueType.Float4),new("up",ShaderValueType.Float4),new("lod",ShaderValueType.Float)],
            "normalize(float3(float2(left.w-right.w,down.w-up.w)*1.6*pow(saturate((5.5-lod)/3.0),2.0)*(3.0-2.0*saturate((5.5-lod)/3.0)),1.0))",[ShaderStage.Fragment]);
        Native(g,"tidalOpaqueFoamFrameU",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("u",ShaderValueType.Float2)],
            "(ddx(p)*ddy(u).y-ddy(p)*ddx(u).y)*sign(ddx(u).x*ddy(u).y-ddx(u).y*ddy(u).x)",[ShaderStage.Fragment]);
        Native(g,"tidalOpaqueFoamFrameV",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("u",ShaderValueType.Float2)],
            "(ddy(p)*ddx(u).x-ddx(p)*ddy(u).x)*sign(ddx(u).x*ddy(u).y-ddx(u).y*ddy(u).x)",[ShaderStage.Fragment]);
        const string projected="(t-normal*dot(normal,t))";
        Native(g,"tidalOpaqueFoamTangent",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("t",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "dot("+projected+","+projected+")>1e-12?normalize("+projected+"):normalize(cross(normal,abs(normal.y)<0.9?float3(0,1,0):float3(1,0,0)))",[ShaderStage.Fragment]);
        Native(g,"tidalOpaqueFoamBitangent",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("v",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("t",ShaderValueType.Float3,ShaderSemantic.WorldDirection),
             new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "normalize(cross(normal,t))*(dot(v,cross(normal,t))<0.0?-1.0:1.0)",[ShaderStage.Fragment]);
        var enabled=g.Less(g.Constant(.5f),b.Uniform("tidalOpaqueFoam",0f).Expression);
        var colour=g.Select(enabled,g.Call<ShaderFloat4>("tidalOpaqueFoamPores",null,
            ShaderValue.From(surface.BaseColor),ShaderValue.From(g.Sample(texture,grainUv,Mip()))),surface.BaseColor);
        ShaderExpr<ShaderFloat3> GrainNormal()
        {
            var lod=Mip();
            ShaderExpr<ShaderFloat4> Sample(Vector2 offset)=>g.Sample(texture,g.Add(grainUv,g.Constant(offset)),lod);
            var normalMap=g.Call<ShaderFloat3>("tidalOpaqueFoamNormal",null,
                ShaderValue.From(Sample(new(-step,0))),ShaderValue.From(Sample(new(step,0))),
                ShaderValue.From(Sample(new(0,-step))),ShaderValue.From(Sample(new(0,step))),ShaderValue.From(lod));
            // Select is eager in Fragment. A finite fallback is required at the
            // planar UV equator/poles even on a nonfoam material. Explicit frame
            // inputs also keep the generated water's vertex ABI unchanged.
            var world=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);
            var u=g.Call<ShaderFloat3>("tidalOpaqueFoamFrameU",null,ShaderValue.From(world),ShaderValue.From(uv));
            var v=g.Call<ShaderFloat3>("tidalOpaqueFoamFrameV",null,ShaderValue.From(world),ShaderValue.From(uv));
            var tangent=g.Call<ShaderFloat3>("tidalOpaqueFoamTangent",null,ShaderValue.From(u),ShaderValue.From(surface.Normal));
            var bitangent=g.Call<ShaderFloat3>("tidalOpaqueFoamBitangent",null,ShaderValue.From(v),ShaderValue.From(tangent),ShaderValue.From(surface.Normal));
            var mapped=MaterialNormalMapping.ToWorld(g,normalMap,tangent,bitangent,surface.Normal);
            // Broad diffuse response of a dense porous cap softens the stone-like
            // side-normal shading. Silhouette, actual depth and geometry Shadow remain.
            var wrap=b.Uniform("tidalOpaqueFoamWrap",1.45f).Expression;
            var broad=g.Add(mapped,g.Scale(g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal),wrap));
            return g.Scale(broad,g.Pow(g.Max(g.Dot(broad,broad),g.Constant(1e-12f)),g.Constant(-.5f)));
        }
        var normal=g.Select(enabled,GrainNormal(),surface.Normal);
        if(coastalFoamLayer is not null&&materialUv.HasValue)
        {
            // The layer already carries the current Field.H normal in its
            // generated geometry. Do not stamp the legacy bubble's large UV
            // grain over the whole chart or add the same height slope twice.
            Native(g,"coastalFoamLayerIsVertex",ShaderValueType.Bool,ShaderSemantic.None,
                [new("uv",ShaderValueType.Float2)],"uv.x>3.0",[ShaderStage.Fragment]);
            var layer=g.Call<ShaderBool>("coastalFoamLayerIsVertex",null,ShaderValue.From(uv));
            var porous=g.Add(surface.Normal,g.Scale(g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal),g.Constant(.30f)));
            porous=g.Scale(porous,g.Pow(g.Max(g.Dot(porous,porous),g.Constant(1e-12f)),g.Constant(-.5f)));
            normal=g.Select(layer,porous,normal);
            colour=g.Select(layer,surface.BaseColor,colour);
        }
        return surface with {BaseColor=colour,Normal=normal};
    }

    private void RegisterAppearanceMaterial(RenderAuthoringComposer c, string program, bool persistent)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var surface = b.MaterialSurface();
        var geometricNormal = surface.Normal;
        var world = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var sandWeight = b.Uniform("tidalSandWeight", persistent ? 1f : 0f).Expression;
        ShaderExpr<ShaderFloat> wet;
        ShaderExpr<ShaderFloat>? retainedShoreFoam = null;
        ShaderExpr<ShaderFloat4>? sharedShoreLayer=null;
        var causticClock = g.Constant(0f);
        if (persistent)
        {
            var record = SampleCoastMaterialRecord(b, world,includeCoverage:scene.ContinuousCrest);
            wet = g.Multiply(record.Wetness, sandWeight); causticClock = record.Clock;
            if(coastalFoamLayer is not null)
            {
                sharedShoreLayer=coastalFoamLayer.Read(b,world);
                Native(g,"tidalLayerWetSupport",ShaderValueType.Float,ShaderSemantic.None,
                    [new("value",ShaderValueType.Float4)],"value.w",[ShaderStage.Fragment]);
                wet=g.Max(wet,g.Multiply(sandWeight,g.Call<ShaderFloat>("tidalLayerWetSupport",null,
                    ShaderValue.From(sharedShoreLayer.Value))));
            }
            if(scene.ContinuousCrest) retainedShoreFoam = g.Saturate(g.Multiply(record.Coverage
                ?? throw new RenderContractException("TIDAL_SHORE_FOAM_MATERIAL_REQUIRED"),sandWeight));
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
            (scene.ContinuousCrest ? "lerp(rough,0.50,wet)" : "lerp(rough,0.32,wet)"), [ShaderStage.Fragment]);
        surface = surface with
        {
            BaseColor = g.Call<ShaderFloat4>("tidalWetSandColour", null, ShaderValue.From(surface.BaseColor), ShaderValue.From(wet)),
            Roughness = g.Call<ShaderFloat>("tidalWetSandRoughness", null, ShaderValue.From(surface.Roughness), ShaderValue.From(wet))
        };
        if(persistent)surface=ApplyCaustics(b,surface,world,geometricNormal,causticClock);
        if(persistent && scene.ContinuousCrest && !scene.IntegratedShoreFoam)
        {
            // The same retained cohort is visible on sand after the water surface
            // retreats or fails its depth test. Empty state changes nothing.
            var height=g.Dot(world,g.Constant(Vector3.UnitY));
            var land=g.Multiply(FoamStageSmooth(b,height,ShoreWashRecipe.GroundStart,ShoreWashRecipe.GroundFull),
                g.Subtract(g.Constant(1f),FoamStageSmooth(b,height,ShoreWashRecipe.GroundFadeStart,ShoreWashRecipe.GroundEnd)));
            var amount=g.Multiply(retainedShoreFoam!.Value,land);
            var opacity=g.Subtract(g.Constant(1f),g.Pow(g.Subtract(g.Constant(1f),amount),g.Constant(4f)));
            // Ground foam uses the same transported birth coordinates and mean age
            // as the water layer. The optical gain must not fill the texture's holes.
            if(coastalFoamLayer is not null)
            {
                // A very sparse residue is separate from the opaque sheet.
                // Wetness remains in the sand/Film; it is not a broad white paint.
                var optical=coastalFoamLayer.OpticalOpacity(b,sharedShoreLayer!.Value);
                opacity=g.Scale(g.Multiply(g.Multiply(land,sandWeight),g.Multiply(optical,optical)),g.Constant(.025f));
            }
            else
            {
            var material=materialCoast!.SampleMaterial(b,world,"coastWetness");
            Native(g,"tidalSandFoamFootprint",ShaderValueType.Float,ShaderSemantic.None,
                [new("coordinate",ShaderValueType.Float2)],
                "max(length(ddx(coordinate)),length(ddy(coordinate)))",[ShaderStage.Fragment]);
            var footprint=g.Call<ShaderFloat>("tidalSandFoamFootprint",null,ShaderValue.From(material.MaterialCoordinate));
            var pattern=new ShoreFoamPattern(b,"tidalSandFoamDetail",AuthorFoamDetail);
            // White islands remain dense; openings expose the wet sand. The
            // tail owns the same transported coordinate, age and hole policy.
            opacity=g.Scale(g.Multiply(g.Multiply(land,sandWeight),pattern.RearCoverage(TailAppearanceMaterial(b,material),
                footprint,g.Constant(0f),rimDensityExponent:1f,interiorDensityMultiplier:0f)),g.Constant(.90f));
            }
            surface=surface with
            {
                BaseColor=g.Lerp(surface.BaseColor,g.Constant(new Vector4(.82f,.87f,.88f,1f),ShaderSemantic.LinearColor),opacity),
                Roughness=g.Lerp(surface.Roughness,g.Constant(.82f),opacity)
            };
        }
        c.Material(program, b.BuildSurface(program + "Main", surface with
        { Emission = g.Add(surface.Emission,b.Uniform("tidalEmission", Vector3.Zero, ShaderSemantic.LinearColor).Expression) }));
    }
    private ShaderExpr<ShaderFloat> GroundContact(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat3> world)
    {
        var authored = coastSurfaceData[b].RequireAuthoredContact(b).Water.Contact;
        return scene.ActiveBreakerFoam ? b.Graph.Max(authored, b.Graph.Component(BreakerWash(b, world), 1)) : authored;
    }

    private ShaderExpr<ShaderFloat2> FoamFlow(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> uv, ShaderExpr<ShaderFloat3> world)
    {
        var authored = coastSurfaceData[b].RequireAuthoredContact(b).Water.Flow;
        if (!scene.ActiveBreakerFoam) return authored;
        var g = b.Graph; var landed = BreakerWash(b, world);
        return g.Lerp(authored, g.Components<ShaderFloat2>(landed, 2, 3), g.Component(landed, 0));
    }

    // A bounded authored spreading source, not a fluid footprint solver. Each
    // actual completed contact emits briefly; existing material History owns
    // the resulting coverage, age and transported coordinates afterwards.
    private ShaderExpr<ShaderFloat4> BreakerWash(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> world)
    {
        if (breakerWashSamples.TryGetValue(b, out var cached)) return cached;
        if (breakerLandingHistory is null || b.Kind != RenderShaderKind.Compute)
            throw new InvalidOperationException("BREAKER_WASH_PREVIOUS_HISTORY_REQUIRED");
        var g = b.Graph; var source = new ShaderSourceSpan("<TidalCovePipeline.BreakerWash>");
        var prior = b.NumericHistory("tidalBreakerPreviousLandings", breakerLandingHistory, TextureFilter.Nearest, TextureAddress.Clamp);
        var time = b.RequireParameter<ShaderFloat>("waterFoamTime").Expression;
        ShaderExpr<ShaderFloat> F(float value) => g.Constant(value);
        var shore = g.Constant(Runup.ShorewardDirection);
        var shoreWorld = g.Constant(new Vector3(Runup.ShorewardDirection.X, 0, Runup.ShorewardDirection.Y));
        var cross = g.Constant(new Vector3(Runup.ShorewardDirection.Y, 0, -Runup.ShorewardDirection.X));
        var point = g.Add(g.Scale(g.Constant(Vector3.UnitX), g.Dot(world, g.Constant(Vector3.UnitX))),
            g.Scale(g.Constant(Vector3.UnitZ), g.Dot(world, g.Constant(Vector3.UnitZ))));
        Native(g, "tidalBreakerWashIndex", ShaderValueType.Float4, ShaderSemantic.None,
            [new("i", ShaderValueType.Float)],
            "float4(floor(i/2.0),4.0+(i-floor(i/2.0)*2.0)*2.0,"
            + "5.0+(i-floor(i/2.0)*2.0)*2.0,10.0+i-floor(i/2.0)*2.0)");
        Native(g, "tidalBreakerWashWitness", ShaderValueType.Float4, ShaderSemantic.None,
            [new("epoch", ShaderValueType.Float4), new("last", ShaderValueType.Float4),
                new("p", ShaderValueType.Float4), new("n", ShaderValueType.Float4),
                new("chart", ShaderValueType.Float4), new("velocity", ShaderValueType.Float4),
                new("time", ShaderValueType.Float), new("shore", ShaderValueType.Float2)],
            "all((asuint(epoch)&2139095040)!=2139095040)&&all((asuint(last)&2139095040)!=2139095040)"
            + "&&all((asuint(p)&2139095040)!=2139095040)&&all((asuint(n)&2139095040)!=2139095040)"
            + "&&all((asuint(chart)&2139095040)!=2139095040)&&all((asuint(velocity)&2139095040)!=2139095040)"
            + "&&(asuint(time)&2139095040)!=2139095040&&(n.w==0.0||n.w==1.0||n.w==2.0)"
            + "&&(n.w==1.0?(chart.w==1.0&&chart.z==0.0&&all(chart.xy>=0.0)&&all(chart.xy<=1.0)):chart.w==0.0)?"
            + "float4(time-p.w,velocity.xz*0.20+shore*0.80,"
            + "epoch.w==floor(time/7.5)+1.0&&time>last.w&&time-last.w<=0.10"
            + "&&(n.w==1.0||n.w==2.0)&&p.w>=7.5*floor(time/7.5)&&p.w<=last.w"
            + "&&time-p.w>=0.0&&time-p.w<2.10?1.0:0.0):float4(asfloat(2143289344))");
        // The material atlas is two tiles, but each source tile has 128 cells.
        // Include its true half-texel support so an initial contact cannot fall
        // between cell centres and vanish. This does not upscale the storage.
        var halfTexel = TidalCoveScene.WaterSize / 128f * .5f;
        float crossTexel = MathF.Abs(Runup.ShorewardDirection.Y) * halfTexel.X + MathF.Abs(Runup.ShorewardDirection.X) * halfTexel.Y;
        float shoreTexel = MathF.Abs(Runup.ShorewardDirection.X) * halfTexel.X + MathF.Abs(Runup.ShorewardDirection.Y) * halfTexel.Y;
        var result = g.FoldRange(16, g.Constant(Vector4.Zero), (i, best) =>
        {
            var index = g.Call<ShaderFloat4>("tidalBreakerWashIndex", source, ShaderValue.From(i));
            var group = g.Component(index, 0);
            ShaderExpr<ShaderFloat4> Read(ShaderExpr<ShaderFloat> row)
                => g.LoadBufferTexel(prior, g.Add(g.Scale(g.Constant(Vector2.UnitX), group), g.Scale(g.Constant(Vector2.UnitY), row)));
            var p = Read(g.Component(index, 1)); var n = Read(g.Component(index, 2)); var chart = Read(g.Component(index, 3));
            var witness = g.Call<ShaderFloat4>("tidalBreakerWashWitness", source,
                ShaderValue.From(Read(F(0))), ShaderValue.From(Read(F(3))), ShaderValue.From(p), ShaderValue.From(n),
                ShaderValue.From(chart), ShaderValue.From(Read(F(1))), ShaderValue.From(time), ShaderValue.From(shore));
            var age = g.Component(witness, 0);
            var grow = FoamStageSmooth(b, age, .04f, 1.10f);
            var offset = g.Subtract(g.Subtract(point, g.Components<ShaderFloat3>(p, 0, 1, 2)),
                g.Scale(shoreWorld, g.Scale(g.Max(g.Subtract(age, F(.06f)), F(0)), F(.55f))));
            var across = g.Divide(g.Dot(offset, cross), g.Add(F(.22f + crossTexel), g.Scale(grow, F(.85f))));
            var along = g.Divide(g.Dot(offset, shoreWorld), g.Add(F(.22f + shoreTexel), g.Scale(grow, F(1.60f))));
            var radius = g.Add(g.Multiply(across, across), g.Multiply(along, along));
            var spatial = g.Subtract(F(1), FoamStageSmooth(b, radius, .10f, 1));
            var pulse = g.Multiply(FoamStageSmooth(b, age, .015f, .12f), g.Subtract(F(1), FoamStageSmooth(b, age, 1.50f, 2.10f)));
            var amount = g.Scale(g.Multiply(g.Multiply(spatial, pulse), g.Component(witness, 3)), F(.85f));
            // Overlapping witnessed contacts should join into a bounded wash,
            // rather than discard all but one source. This is an authored area
            // union; the material field retains its existing mass recurrence.
            var joined = g.Add(g.Component(best, 0), g.Multiply(g.Subtract(F(1), g.Component(best, 0)), amount));
            var influence = g.Divide(g.Multiply(g.Subtract(F(1), g.Component(best, 0)), amount), g.Max(joined, F(1e-8f)));
            var velocityX = g.Lerp(g.Component(best, 2), g.Component(witness, 1), influence);
            var velocityZ = g.Lerp(g.Component(best, 3), g.Component(witness, 2), influence);
            var xyz = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), joined), g.Scale(g.Constant(Vector3.UnitY), joined)),
                g.Scale(g.Constant(Vector3.UnitZ), velocityX));
            return g.Compose(xyz, velocityZ);
        }, source);
        breakerWashSamples.Add(b, result); return result;
    }

    internal IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0 || elapsed > 86400) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (waves is not null) yield return new("user-" + waves.TimePassId, waves.WithTime(elapsed));
        if (temporalWaves is not null) yield return new("user-" + temporalWaves.TimePassId, temporalWaves.WithTime(elapsed));
        if (breakerFoam is not null) foreach(var update in breakerFoam.Parameters(elapsed)) yield return update;
        if (coastalFoamLayer is not null) foreach(var update in coastalFoamLayer.Parameters(elapsed)) yield return update;
        if (coastalFoamSheet is not null) foreach(var update in coastalFoamSheet.Parameters(elapsed)) yield return update;
        if (integratedShoreFoam is not null) foreach(var update in integratedShoreFoam.Parameters(elapsed)) yield return update;
        if (generatedWater is not null && (geometryDetailTime is not null || geometrySurfPhase is not null))
        {
            var updated = generatedWater.Shader;
            if (geometryDetailTime is not null) updated = updated.WithParameter(geometryDetailTime, elapsed);
            if (cameraLattice is not null) updated = updated.WithParameter(cameraLattice.Corner,
                cameraLattice.Definition.SnapCamera(scene.ViewCamera.Eye).Corner);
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
            if(contactStageParameter is not null)updated=updated.WithParameter(contactStageParameter,(float)ContactStageDiagnostic);
            yield return new("user-" + water.SignalPassId, updated);
            if (expectedClocks == 2 || waterFilmPhase is not null)
            {
                var composite = water.CompositeShader;
                if (expectedClocks == 2) composite = composite.WithParameter(waterDetailTimes[1], elapsed);
                if (waterFilmPhase is not null)
                    composite = composite.WithParameter(waterFilmPhase, SurfPacketRecipe.PhaseSeconds(elapsed));
                yield return new("user-" + water.CompositePassId, composite);
            }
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
        var sunlight = b.Shadow("tidalSunDepth", shadow);
        var opaque = g.Add(g.Add(MaterialLighting.Direct(g, b.Surface, sunlight),
            MaterialEnvironment.Radiance(b, b.Surface, scene.Environment, intensity: 1, name: "tidalEnvironment")), b.Surface.Emission);
        if(scene.ContinuousCrest && (scene.ShoreFoamObjectId != 0 || scene.BreakerFoamObjectId != 0))
        {
            // Same-pixel exact identity selects only the closed shore foam. Water
            // refraction/submersion still consumes this real background radiance.
            Native(g,"tidalClosedFoamIdentity",ShaderValueType.Bool,ShaderSemantic.None,
                [new("identity",ShaderValueType.Float2),new("expected",ShaderValueType.Float4)],
                "(!all(expected.xy==float2(0.0))&&all(identity==expected.xy))||(!all(expected.zw==float2(0.0))&&all(identity==expected.zw))",[ShaderStage.Compute]);
            var isClosedFoam=g.Call<ShaderBool>("tidalClosedFoamIdentity",null,ShaderValue.From(b.Pixel.Identity),
                ShaderValue.From(g.Constant(new Vector4(scene.ShoreFoamObjectId & 65535u,scene.ShoreFoamObjectId >> 16,
                    scene.BreakerFoamObjectId & 65535u,scene.BreakerFoamObjectId >> 16))));
            ShaderExpr<ShaderBool>? isSheet=null;
            var isFoam=isClosedFoam;
            if(scene.CoastalFoamSheetObjectId!=0)
            {
                isSheet=g.Call<ShaderBool>("tidalClosedFoamIdentity",null,ShaderValue.From(b.Pixel.Identity),
                    ShaderValue.From(g.Constant(new Vector4(scene.CoastalFoamSheetObjectId & 65535u,scene.CoastalFoamSheetObjectId >> 16,0,0))));
                isFoam=g.Select(isClosedFoam,g.Constant(true),isSheet.Value);
            }
            opaque=g.When(isFoam,opaque,()=>
            {
                // A bounded diffuse body approximation: the low sheet uses a
                // 15mm light proxy and less wrap than the old 6cm closed cap.
                // Neither path emits light or solves multiple scattering.
                // Directional surface light retains cavity shadow. The small
                // body term uses visibility above the porous body and allows
                // photons to illuminate the side facing away from the low Sun.
                var normal=b.Surface.Normal;
                var cosine=g.Saturate(g.Dot(normal,g.Constant(scene.Sky.Model.Parameters.SunDirection)));
                var visible=g.ShadowVisibility(sunlight,b.Pixel.WorldPosition);
                var volumeOffset=isSheet.HasValue?g.Select(isSheet.Value,g.Constant(Vector3.UnitY*.015f,ShaderSemantic.WorldPosition),
                    g.Constant(Vector3.UnitY*.06f,ShaderSemantic.WorldPosition)):g.Constant(Vector3.UnitY*.06f,ShaderSemantic.WorldPosition);
                var volumeVisible=g.ShadowVisibility(sunlight,g.Add(b.Pixel.WorldPosition,volumeOffset));
                var directWeight=g.Add(g.Scale(g.Multiply(cosine,visible),isSheet.HasValue?g.Select(isSheet.Value,g.Constant(.85f),g.Constant(.72f)):g.Constant(.72f)),
                    g.Scale(volumeVisible,isSheet.HasValue?g.Select(isSheet.Value,g.Constant(.15f),g.Constant(.28f)):g.Constant(.28f)));
                var sun=g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance,ShaderSemantic.LinearColor),
                    g.Scale(directWeight,g.Constant(1f/MathF.PI)));
                var up=scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
                var sky=g.Constant(new Vector3(up.X,up.Y,up.Z)*.72f,ShaderSemantic.LinearColor);
                return g.Multiply(g.Rgb(b.Surface.BaseColor),g.Add(sky,sun));
            });
        }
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

    // A shallow optical Film over the same visible contact/foam support that
    // Signal published. This is an appearance envelope, not an exact gas/water
    // footprint. It does not change rendered height, contact or retained mass.
    private static ShaderExpr<ShaderFloat> ContactSupportedFilm(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> ground,
        ShaderExpr<ShaderFloat> geometricFilm, ShaderExpr<ShaderFloat> foamCoverage,bool sharedLayer=false)
    {
        var g=b.Graph; var one=g.Constant(1f);
        var land=FoamStageSmooth(b,ground,ShoreWashRecipe.GroundStart,ShoreWashRecipe.GroundFull);
        var depth=g.Subtract(g.Dot(point,g.Constant(Vector3.UnitY)),ground);
        var shallow=g.Subtract(one,FoamStageSmooth(b,depth,.12f,.35f));
        // Open gaps retain a small clear wet residue; dense supported foam keeps
        // its wet seat. The independent outer union applies foam exactly once.
        // Deep water is unchanged. No hidden second material read is introduced.
        // A thin optical residue must not restore a full gray water sheet.
        // In the common-layer path coverage already follows the same rho/H
        // optical depth. Keep the transition continuous and deep water intact.
        var contact=FoamStageSmooth(b,foamCoverage,sharedLayer ? .35f : .025f,sharedLayer ? .75f : .25f);
        var unsupported=g.Multiply(g.Multiply(land,shallow),g.Subtract(one,contact));
        return g.Multiply(geometricFilm,g.Subtract(one,g.Scale(unsupported,g.Constant(.96f))));
    }

    // A declared optical appearance for shallow, trailing swash. This does not
    // reconstruct the pre-relief water height or change Geometry/contact/History.
    // The opaque same-UV foam donor still takes its complete raster optical path.
    private static ShaderExpr<ShaderFloat> ThinRearSwashFilm(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> ground,
        ShaderExpr<ShaderFloat> geometricFilm, ShaderExpr<ShaderFloat> phase)
    {
        var g = b.Graph;
        var zero = g.Constant(0f); var one = g.Constant(1f);
        ShaderExpr<ShaderFloat> Ramp(ShaderExpr<ShaderFloat> value, float start, float end)
        {
            var u = g.Saturate(g.Scale(g.Subtract(value, g.Constant(start)), g.Constant(1f / (end - start))));
            return g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f))));
        }
        var dx = g.Subtract(g.Dot(point, g.Constant(Vector3.UnitX)), g.Constant(SurfPacketRecipe.CenterX));
        var dx2 = g.Multiply(dx, dx);
        var offset = zero;
        // Same compact C2 offsets as the wave packet, value only: no discarded
        // gradient, rate, density or Native declarations are generated here.
        foreach (var lobe in SurfPacketRecipe.BreakerLobes)
        {
            var u = g.Scale(g.Subtract(g.Subtract(dx, g.Constant(lobe.X)),
                g.Scale(phase, g.Constant(SurfPacketRecipe.LobeDrift))), g.Constant(1f / lobe.Y));
            var h = g.Saturate(g.Subtract(one, g.Multiply(u, u)));
            offset = g.Add(offset, g.Scale(g.Multiply(g.Multiply(h, h), h), g.Constant(lobe.Z)));
        }
        var path = g.Add(g.Add(g.Constant(SurfPacketRecipe.StartZ),
            g.Scale(phase, g.Constant(SurfPacketRecipe.ShorewardSpeed))),
            g.Add(g.Scale(dx2, g.Constant(SurfPacketRecipe.Curvature)), offset));
        var q = g.Subtract(g.Dot(point, g.Constant(Vector3.UnitZ)), path);
        float outer = SurfPacketRecipe.OuterHalfWidth, inner = SurfPacketRecipe.InnerHalfWidth;
        var width = Ramp(g.Scale(g.Subtract(g.Constant(outer * outer), dx2),
            g.Constant(1f / (outer * outer - inner * inner))), 0f, 1f);
        // Residual wet film survives the current packet's wash clock. Restrict
        // this appearance by current raster depth, not an invented cohort age.
        // At a phase wrap the shallow mask joins the same value with zero slope;
        // otherwise the discontinuous packet path could flash residual film.
        var packetStable = g.Multiply(Ramp(phase, 0f, .25f),
            g.Subtract(one, Ramp(phase, SurfPacketRecipe.PeriodSeconds - .25f, SurfPacketRecipe.PeriodSeconds)));
        var rear = g.Subtract(one, g.Multiply(packetStable, g.Subtract(one, Ramp(q, .7f, 1.5f))));
        // A residual film can survive above the active Wash source's .50m
        // terrain ceiling. Its own shallow raster depth controls this appearance;
        // reusing the source's upper land gate left those older patches opaque.
        var land = Ramp(ground, ShoreWashRecipe.GroundStart, ShoreWashRecipe.GroundFull);
        var depth = g.Subtract(g.Dot(point, g.Constant(Vector3.UnitY)), ground);
        var shallow = g.Subtract(one, Ramp(depth, .12f, .35f));
        var mask = g.Multiply(g.Multiply(width, rear), g.Multiply(land, shallow));
        // Only the trailing shallow optical density changes. Foam coverage keeps
        // its independent screen coefficient; deep water retains the former
        // Film response. Raw Film diagnostics remain geometric values.
        return g.Multiply(geometricFilm, g.Subtract(one, g.Scale(mask, g.Constant(.96f))));
    }

    // Public resources, same View and clock. The transient optical Signal is consumed
    // before Motion may alias it. This author-only view adds no shipping state.
    private RenderColor ShoreLayers(RenderAuthoringComposer c, IRenderScreenOutputs view, RenderColor input)
    {
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var signal = g.Sample(b.Buffer("shoreSignal", water!.Signal, TextureFilter.Nearest, TextureAddress.Clamp), uv, g.Constant(0f));
        var depth = g.SampleDepth(b.Depth("shoreDepth", view.Depth), uv);
        var point = RenderViewShader.Reconstruct(g, uv, g.Select(g.Less(depth, g.Constant(1f)), depth, g.Constant(0f))).WorldPosition;
        var coverage = WaterFilmAuthoring.Coverage(b, g.Dot(point, g.Constant(Vector3.UnitY)), OpticalGround(b).Sample(point), SurfaceFilm);
        if (SourceDiagnosticMode != TidalShoreSourceDiagnostic.Layers)
        {
            var selected = g.Component(signal,3);
            var rgb = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX,ShaderSemantic.LinearColor),selected),
                g.Scale(g.Constant(Vector3.UnitY,ShaderSemantic.LinearColor),coverage)),
                g.Scale(g.Constant(Vector3.UnitZ,ShaderSemantic.LinearColor),g.Max(coverage,selected)));
            // Each dedicated diagnostic candidate puts one post-gate, pre-union
            // contribution in Signal.w. B is this hypothetical max, not shipping
            // union/gain or the same-UV Raster foam coverage override.
            var active = g.Less(g.Constant(-.5f),g.Component(signal,0));
            return c.Color("tidal-shore-layer-diagnostic",input,b.Build("tidalShoreSources",
                g.Compose(g.Select(active,rgb,g.Constant(Vector3.Zero,ShaderSemantic.LinearColor)),g.Constant(1f))));
        }
        var reflected = g.Sample(b.Color("shoreReflection", shoreReflection!), uv, g.Constant(0f));
        var shading = sharedWaterShading!.Sample(b, uv, "shoreShading");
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
        var detailed = (normalizeBaseNormal ? NormalizedDetail : NormalDetail).Compose(g,new(normal,packed));
        return (detailed, time, footprint);
    }

    private static readonly ShaderComponent<OceanResidualNormalInput,ShaderExpr<ShaderFloat3>> NormalDetail
        = OceanShaderComponents.CreateResidualNormal(normalizeBaseNormal:false,upwardOnly:true);
    private static readonly ShaderComponent<OceanResidualNormalInput,ShaderExpr<ShaderFloat3>> NormalizedDetail
        = OceanShaderComponents.CreateResidualNormal(normalizeBaseNormal:true,upwardOnly:true);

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
        var core=(scene.SurfPacket && !scene.ContinuousCrest ? BoostedCoverage : SquaredCoverage).Compose(b.Graph,effective);
        return(core.Value,core.Derivative);
    }
    private static readonly ShaderComponent<ShaderExpr<ShaderFloat>,OceanFoamCoverageResult> SquaredCoverage
        = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Squared);
    private static readonly ShaderComponent<ShaderExpr<ShaderFloat>,OceanFoamCoverageResult> BoostedCoverage
        = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Boosted);
    private ShaderWaterFoamMaterialSample TailAppearanceMaterial(RenderShaderBuilder b, ShaderWaterFoamMaterialSample material)
    {
        var g = b.Graph;
        var fade = g.Subtract(g.Constant(1f), FoamStageSmooth(b, material.Age,
            FoamTailRelief.AgeFadeStartSeconds, FoamTailRelief.AgeFadeEndSeconds));
        var effective = g.Multiply(material.Coverage, fade);
        return material with { Coverage = TailCoverageCore(b, effective).Value };
    }

    // Game-authored detail on the existing owned atlas. R/G retain their old
    // birth/grain meaning; B is a static hole level set at material coordinates.
    // Age changes the aperture, never the texture's phase or location.
    private sealed class ShoreFoamPattern
    {
        private readonly RenderShaderBuilder b;
        private readonly ShaderSampled2D texture;
        private readonly float bubbleMean;
        private ShaderExpr<ShaderFloat>? freshPoreMask;
        internal ShaderExpr<ShaderFloat> FreshPoreMask => freshPoreMask
            ?? throw new RenderContractException("TIDAL_FRESH_PORE_MASK_REQUIRED");
        internal const float HoleTileMetres=2.6f, BridgeTileMetres=.70f;
        internal ShoreFoamPattern(RenderShaderBuilder shader,string name,FoamDetailTexture authored,bool geometryOnly=false)
        {
            b=shader;texture=b.Texture(name,authored.Texture);bubbleMean=authored.BubbleMean;
            if(!geometryOnly) Native(b.Graph,"tidalFoamPatternLod",ShaderValueType.Float,ShaderSemantic.None,
                [new("footprint",ShaderValueType.Float),new("scale",ShaderValueType.Float)],
                "clamp(log2(max(footprint*128.0/scale,1.0)),0.0,7.0)",[ShaderStage.Compute,ShaderStage.Fragment]);
        }
        private ShaderExpr<ShaderFloat4> Sample(ShaderExpr<ShaderFloat2> coordinate,
            ShaderExpr<ShaderFloat> footprint,float scale)
        {
            var g=b.Graph;
            var lod=g.Call<ShaderFloat>("tidalFoamPatternLod",null,ShaderValue.From(footprint),ShaderValue.From(g.Constant(scale)));
            return OceanResourceShaderComponents.CreatePeriodicFoamSample(scale).Compose(g,new(texture,coordinate,lod));
        }
        private ShaderExpr<ShaderFloat> Channel(ShaderExpr<ShaderFloat4> value,Vector3 channel)
            =>b.Graph.Dot(b.Graph.Rgb(value),b.Graph.Constant(channel));
        // Equivalent birth response, expressed with the public typed graph. All
        // inputs come from this Scene's bounded coast reader and finite footprint.
        internal ShaderExpr<ShaderFloat> BirthCoverage(ShaderWaterFoamMaterialSample m,
            ShaderExpr<ShaderFloat> fp,WaterFoamMaterialDetailOptions d)
        {
            var g=b.Graph;
            var patch=Channel(Sample(m.MaterialCoordinate,fp,d.PatchWorldSize),Vector3.UnitX);
            var bubble=Channel(Sample(m.MaterialCoordinate,fp,d.BubbleWorldSize),Vector3.UnitY);
            var threshold=g.Scale(g.Subtract(g.Constant(1f),m.Coverage),g.Constant(d.CoverageErosion));
            var filled=SmoothInterval(b,patch,threshold,g.Add(threshold,g.Constant(.25f)));
            var broad=FoamStageSmooth(b,fp,d.PatchWorldSize*.125f,d.PatchWorldSize*.5f);
            var poreMean=FoamStageSmooth(b,fp,d.BubbleWorldSize*.25f,d.BubbleWorldSize);
            var age=FoamStageSmooth(b,m.Age,d.AgeErosionStartSeconds,d.AgeErosionEndSeconds);
            return g.Multiply(g.Multiply(g.Multiply(m.Coverage,
                g.Subtract(g.Constant(1f),g.Scale(age,g.Constant(d.MaximumAgeCoverageLoss)))),
                g.Lerp(g.Constant(1f),g.Lerp(filled,patch,broad),g.Constant(d.BreakupStrength))),
                g.Lerp(g.Constant(1f),g.Lerp(bubble,g.Constant(bubbleMean),poreMean),g.Constant(d.BubbleStrength)));
        }
        internal ShaderExpr<ShaderFloat> AeratedBodyCoverage(ShaderWaterFoamMaterialSample m,ShaderExpr<ShaderFloat> fp,
            ShaderExpr<ShaderFloat3> point,ShaderExpr<ShaderFloat3> normal,bool resolvedBreaker=false)
        {
            var g=b.Graph;
            // Dense centimetre-scale froth has white body and actual openings.
            // This optical proxy is separate from conserved/source density.
            // REST XZ stays attached to the authored triangle. On the steep face,
            // project along its actual visible Y instead of stretching every REST
            // pore vertically. These are fresh projection charts, not transported
            // fluid coordinates or an exact surface-arc-length reconstruction.
            // Two orthonormal rotations and unequal scales weaken the old 24cm
            // repeat. Blend sampled density, not chart coordinates: opposing
            // q/Y gradients must not cancel into a degenerate blended chart.
            // The numerical adapter is the only extra Native; no resource is added.
            Native(g,"tidalAeratedProjection",ShaderValueType.Float4,ShaderSemantic.None,
                [new("rest",ShaderValueType.Float2),new("height",ShaderValueType.Float)],
                "float4(rest.x*0.8660254-rest.y*0.5,rest.x*0.5+rest.y*0.8660254,"
                +"rest.x*0.92050485+height*0.39073113,-rest.x*0.39073113+height*0.92050485)");
            // A fixed water-level origin keeps the vertical metric. Subtracting
            // the local packet height would cancel the very slope being projected.
            var height=g.Subtract(g.Dot(point,g.Constant(Vector3.UnitY)),g.Constant(TidalCoveScene.WaterOrigin.Y));
            var charts=g.Call<ShaderFloat4>("tidalAeratedProjection",null,
                ShaderValue.From(m.MaterialCoordinate),ShaderValue.From(height));
            // Active breaking froth is not the drained rear sheet. Large R-mask
            // holes painted a repeating perforated curtain onto the wave's face.
            // Geometry/roll/collapse now owns the fresh support; the atlas only
            // adds bounded fine porosity, never the shape of the whole breaker.
            var grain=Channel(Sample(g.Components<ShaderFloat2>(charts,2,3),fp,.23f),Vector3.UnitY);
            var fine=FoamStageSmooth(b,grain,.62f,.78f);
            freshPoreMask=g.Add(g.Constant(.85f),g.Scale(g.Lerp(fine,g.Constant(.84f),
                FoamStageSmooth(b,fp,.015f,.060f)),g.Constant(.15f)));
            // This is optical depth through the active froth, not stored mass.
            // Six unresolved layers give a monotonic bounded response, with
            // exact zero when the same roll/collapse support is zero. No macro
            // pore threshold promotes a drained face into another opaque sheet.
            var body=resolvedBreaker ? m.Coverage
                : g.Subtract(g.Constant(1f),g.Pow(g.Subtract(g.Constant(1f),m.Coverage),g.Constant(6f)));
            return g.Multiply(body,FreshPoreMask);
        }
        internal ShaderExpr<ShaderFloat> RearCoverage(ShaderWaterFoamMaterialSample m,
            ShaderExpr<ShaderFloat> fp,ShaderExpr<ShaderFloat> strain,float rimDensityExponent=6f,
            float interiorDensityMultiplier=1f)
        {
            var g=b.Graph;
            var holes=Channel(Sample(m.MaterialCoordinate,fp,HoleTileMetres),Vector3.UnitZ);
            var bridges=Channel(Sample(m.MaterialCoordinate,fp,BridgeTileMetres),Vector3.UnitX);
            var age=FoamStageSmooth(b,m.Age,.25f,3.3f);
            var sparse=g.Subtract(g.Constant(1f),m.Coverage);
            // The same static bridge density sets the local drainage rate. Thin
            // material necks open first, rather than every aperture eroding at once.
            var drain=g.Add(g.Constant(.24f),g.Scale(g.Subtract(g.Constant(1f),bridges),g.Constant(.20f)));
            var threshold=g.Add(g.Constant(.18f),g.Add(g.Multiply(age,drain),
                g.Add(g.Scale(sparse,g.Constant(.12f)),g.Scale(strain,g.Constant(.12f)))));
            var edgeWidth=g.Add(g.Constant(.020f),g.Scale(g.Saturate(g.Scale(fp,g.Constant(1/HoleTileMetres))),g.Constant(.20f)));
            var open=SmoothInterval(b,holes,threshold,g.Add(threshold,edgeWidth));
            var bridgeThreshold=g.Add(g.Constant(.08f),g.Add(g.Scale(age,g.Constant(.28f)),g.Scale(strain,g.Constant(.10f))));
            var bridge=SmoothInterval(b,bridges,bridgeThreshold,g.Add(bridgeThreshold,g.Constant(.10f)));
            // New retained foam has a porous body before it drains into curved
            // pore rims and sparse interior remnants. The same mean birth age
            // erodes both this body and the fixed aperture/bridge set; no texture
            // clock is moved and an empty aperture never receives body coverage.
            var rim=g.Scale(g.Multiply(open,g.Subtract(g.Constant(1f),open)),g.Constant(4f));
            // Young interior lives only in local dense R masses from the same
            // transported bridge sample. Use actual q with a .40 upper bound;
            // a multilayer near-one response over all open body made a broad
            // lace sheet. Fine G pores and same-frame W still cut this local body.
            // The shared drainage age returns it to the old sparse .01*q interior.
            // Sand keeps no interior: openings expose its original brown surface.
            var interior=g.Constant(0f);
            if(interiorDensityMultiplier!=0f)
            {
                var bodyPatch=FoamStageSmooth(b,bridges,.46f,.72f);
                var youngDensity=g.Scale(g.Multiply(m.Coverage,bodyPatch),g.Constant(.40f));
                var bodyDensity=g.Lerp(youngDensity,g.Scale(m.Coverage,g.Constant(.01f)),age);
                interior=g.Scale(g.Multiply(open,bodyDensity),g.Constant(interiorDensityMultiplier));
            }
            // Raised pore rims keep their bounded six-layer path through later
            // drainage. A drained sand receiver only displays its local density;
            // the sixfold boost otherwise painted islands on inactive water.
            var rimDensity=rimDensityExponent==1f ? m.Coverage
                : g.Subtract(g.Constant(1f),g.Pow(g.Subtract(g.Constant(1f),m.Coverage),g.Constant(rimDensityExponent)));
            var shape=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),g.Multiply(rim,rimDensity)),
                g.Subtract(g.Constant(1f),interior)));
            var resolved=g.Multiply(shape,g.Lerp(g.Constant(1f),bridge,age));
            // Attached small pores break the broad material rims into froth.
            // They follow the same transported birth coordinate and footprint,
            // instead of a second world-fixed row of bubbles or a texture clock.
            var fineGrain=Channel(Sample(m.MaterialCoordinate,fp,.27f),Vector3.UnitY);
            var fineOpen=FoamStageSmooth(b,fineGrain,.62f,.78f);
            var fineMask=g.Lerp(fineOpen,g.Constant(.84f),FoamStageSmooth(b,fp,.015f,.060f));
            resolved=g.Multiply(resolved,fineMask);
            // Filter to an explicit area response, rather than thresholding a
            // coarse mip mean into another filled white sheet. This is an
            // appearance approximation, not exact nonlinear area conservation.
            var area=g.Multiply(g.Subtract(g.Constant(.42f),g.Scale(age,g.Constant(.30f))),
                g.Subtract(g.Constant(1f),g.Scale(strain,g.Constant(.35f))));
            var unresolved=FoamStageSmooth(b,fp,HoleTileMetres*.10f,HoleTileMetres*.40f);
            var mask=g.Lerp(resolved,g.Multiply(g.Multiply(area,m.Coverage),fineMask),unresolved);
            // Coverage is already the bounded transported tail core, including
            // age fade. The old .018-.16 saturation promoted raw q>=.4 to full
            // white; preserve its actual density without reducing stored mass.
            return g.Scale(mask,g.Constant(.975f));
        }
        private static ShaderExpr<ShaderFloat> SmoothInterval(RenderShaderBuilder b,
            ShaderExpr<ShaderFloat> value,ShaderExpr<ShaderFloat> low,ShaderExpr<ShaderFloat> high)
        {
            var g=b.Graph;var t=g.Saturate(g.Divide(g.Subtract(value,low),g.Subtract(high,low)));
            return g.Multiply(g.Multiply(t,t),g.Subtract(g.Constant(3f),g.Scale(t,g.Constant(2f))));
        }

        // The coarse Geometry evaluates the same transported coordinates and age
        // thresholds as RearCoverage. Small pores remain filtered material detail.
        // A C1 convex four-tap interpolation softens coarse cell gradient jumps.
        // Fine optical LOD remains view-filtered hardware interpolation, bounded
        // by this same-frame coarse support; it is not an exact fine-hole mesh.
        internal (ShaderExpr<ShaderFloat> Height,ShaderExpr<ShaderFloat2> Gradient,
            ShaderExpr<ShaderFloat> Support,ShaderExpr<ShaderFloat2> SupportGradient,
            ShaderExpr<ShaderFloat> Crown) RearGeometry(
            FoamCohortSample cohort,ShaderWaterFoamMaterialSample material,
            ShaderExpr<ShaderFloat2> coverageGradient)
        {
            var g=b.Graph;
            Native(g,"tidalFoamPatternCell",ShaderValueType.Float4,ShaderSemantic.None,
                [new("coordinate",ShaderValueType.Float2),new("scale",ShaderValueType.Float),new("lod",ShaderValueType.Float)],
                "float4((floor(frac(coordinate/scale)*(128.0/exp2(lod))-0.5)+0.5)/(128.0/exp2(lod)),frac(frac(coordinate/scale)*(128.0/exp2(lod))-0.5))");
            ShaderExpr<ShaderFloat2> Pair(ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> y)
                =>g.Add(g.Scale(g.Constant(Vector2.UnitX),x),g.Scale(g.Constant(Vector2.UnitY),y));
            (ShaderExpr<ShaderFloat> Value,ShaderExpr<ShaderFloat2> Gradient) Smooth(
                ShaderExpr<ShaderFloat> value,ShaderExpr<ShaderFloat2> gradient,
                ShaderExpr<ShaderFloat> low,ShaderExpr<ShaderFloat2> lowGradient,float width)
            {
                var u=g.Saturate(g.Scale(g.Subtract(value,low),g.Constant(1/width)));
                var response=g.Multiply(g.Multiply(u,u),g.Subtract(g.Constant(3f),g.Scale(u,g.Constant(2f))));
                var derivative=g.Scale(g.Multiply(u,g.Subtract(g.Constant(1f),u)),g.Constant(6/width));
                return(response,g.Scale(g.Subtract(gradient,lowGradient),derivative));
            }
            (ShaderExpr<ShaderFloat> Value,ShaderExpr<ShaderFloat2> Gradient) TextureJet(float scale,float lod,Vector3 channel)
            {
                var cell=g.Call<ShaderFloat4>("tidalFoamPatternCell",null,ShaderValue.From(material.MaterialCoordinate),
                    ShaderValue.From(g.Constant(scale)),ShaderValue.From(g.Constant(lod)));
                var uv=Pair(g.Component(cell,0),g.Component(cell,1));
                float n=128/MathF.Pow(2,lod);
                ShaderExpr<ShaderFloat> Tap(int x,int y)=>Channel(g.Sample(texture,
                    g.Add(uv,g.Constant(new Vector2(x/n,y/n))),g.Constant(lod)),channel);
                var a=Tap(0,0);var c=Tap(0,1);var d=Tap(1,1);var bb=Tap(1,0);
                var tx=g.Component(cell,2);var ty=g.Component(cell,3);
                ShaderExpr<ShaderFloat> Weight(ShaderExpr<ShaderFloat> t)
                    =>g.Multiply(g.Multiply(t,t),g.Subtract(g.Constant(3f),g.Scale(t,g.Constant(2f))));
                ShaderExpr<ShaderFloat> Rate(ShaderExpr<ShaderFloat> t)
                    =>g.Scale(g.Multiply(t,g.Subtract(g.Constant(1f),t)),g.Constant(6f));
                var fx=Weight(tx);var fy=Weight(ty);
                var value=g.Lerp(g.Lerp(a,bb,fx),g.Lerp(c,d,fx),fy);
                var du=g.Multiply(g.Scale(g.Lerp(g.Subtract(bb,a),g.Subtract(d,c),fy),g.Constant(n/scale)),Rate(tx));
                var dv=g.Multiply(g.Scale(g.Lerp(g.Subtract(c,a),g.Subtract(d,bb),fx),g.Constant(n/scale)),Rate(ty));
                var j=cohort.RawMaterialGradient;
                return(value,Pair(g.Add(g.Multiply(du,g.Component(j,0)),g.Multiply(dv,g.Component(j,2))),
                    g.Add(g.Multiply(du,g.Component(j,1)),g.Multiply(dv,g.Component(j,3)))));
            }
            var zero=g.Constant(Vector2.Zero);
            var age=Smooth(material.Age,cohort.AgeGradient,g.Constant(.25f),zero,3.05f);
            var holes=TextureJet(HoleTileMetres,4,Vector3.UnitZ);
            var bridges=TextureJet(BridgeTileMetres,6,Vector3.UnitX);
            // Stretch already deforms the material coordinate map. Avoid a second
            // strain-threshold heuristic whose spatial derivative needs a Hessian.
            var drain=g.Add(g.Constant(.24f),g.Scale(g.Subtract(g.Constant(1f),bridges.Value),g.Constant(.20f)));
            var threshold=g.Add(g.Constant(.18f),g.Add(g.Multiply(age.Value,drain),
                g.Scale(g.Subtract(g.Constant(1f),material.Coverage),g.Constant(.12f))));
            var thresholdGradient=g.Subtract(g.Subtract(g.Scale(age.Gradient,drain),
                g.Scale(bridges.Gradient,g.Scale(age.Value,g.Constant(.20f)))),g.Scale(coverageGradient,g.Constant(.12f)));
            const float geometryFootprint=2*24f/112f;
            var open=Smooth(holes.Value,holes.Gradient,threshold,thresholdGradient,
                .060f+geometryFootprint/HoleTileMetres*.40f);
            var bridgeThreshold=g.Add(g.Constant(.08f),g.Scale(age.Value,g.Constant(.28f)));
            var bridge=Smooth(bridges.Value,bridges.Gradient,bridgeThreshold,g.Scale(age.Gradient,g.Constant(.28f)),.10f);
            var bridgeWeight=g.Lerp(g.Constant(1f),bridge.Value,age.Value);
            var bridgeGradient=g.Add(g.Scale(age.Gradient,g.Subtract(bridge.Value,g.Constant(1f))),g.Scale(bridge.Gradient,age.Value));
            var live=Smooth(material.Coverage,coverageGradient,g.Constant(.018f),zero,.142f);
            var mask=g.Multiply(open.Value,bridgeWeight);
            var maskGradient=g.Add(g.Scale(open.Gradient,bridgeWeight),g.Scale(bridgeGradient,open.Value));
            var rim=g.Scale(g.Multiply(open.Value,g.Subtract(g.Constant(1f),open.Value)),g.Constant(4f));
            var rimGradient=g.Scale(open.Gradient,g.Subtract(g.Constant(4f),g.Scale(open.Value,g.Constant(8f))));
            // Closed carrier shells own the visible froth volume. Keep their
            // accompanying water sheet thin instead of raising a second opaque
            // foam plate that covers the shell/branch joints. The same height
            // coefficients multiply their complete world gradients.
            const float tailWaterBodyHeight = .004f, tailWaterRimHeight = .008f;
            var body=g.Add(g.Scale(mask,g.Constant(tailWaterBodyHeight)),g.Scale(g.Multiply(rim,bridgeWeight),g.Constant(tailWaterRimHeight)));
            var bodyGradient=g.Add(g.Scale(maskGradient,g.Constant(tailWaterBodyHeight)),
                g.Scale(g.Add(g.Scale(rimGradient,bridgeWeight),g.Scale(bridgeGradient,rim)),g.Constant(tailWaterRimHeight)));
            // Visible coarse body OR raised aperture rim. The union retains the
            // rim at a half-open boundary and is exactly zero in an empty aperture.
            var rimSupport=g.Multiply(rim,bridgeWeight);
            var rimSupportGradient=g.Add(g.Scale(rimGradient,bridgeWeight),g.Scale(bridgeGradient,rim));
            var support=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),mask),
                g.Subtract(g.Constant(1f),rimSupport)));
            var supportGradient=g.Add(g.Scale(maskGradient,g.Subtract(g.Constant(1f),rimSupport)),
                g.Scale(rimSupportGradient,g.Subtract(g.Constant(1f),mask)));
            // The actual raised coarse rim gets a thicker optical path than its
            // drained flat interior. Publish this same-frame scalar with the old
            // Float4 field; no extra read or continuously differentiated rate.
            var crownDensity=g.Subtract(g.Constant(1f),g.Pow(g.Subtract(g.Constant(1f),material.Coverage),g.Constant(6f)));
            var crown=g.Multiply(g.Multiply(rimSupport,live.Value),crownDensity);
            // Relief thickness follows the actual squared tail density, rather
            // than reaching full height at core=.16 while optical interiors stay
            // sparse. Support/crown keep their separate same-frame contracts.
            return(g.Multiply(body,material.Coverage),g.Add(g.Scale(bodyGradient,material.Coverage),g.Scale(coverageGradient,body)),
                g.Multiply(support,live.Value),g.Add(g.Scale(supportGradient,live.Value),g.Scale(live.Gradient,support)),crown);
        }
    }

    private ShaderExpr<ShaderFloat> FoamLayerAppearance(RenderShaderBuilder b,ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal)
    {
        var g=b.Graph;var zero=g.Constant(0f);var one=g.Constant(1f);
        // A folded surface has no unique world-XZ inverse. Use its real visible
        // water parameter record, then read the same independent REST field.
        var screen=RenderViewShader.TexelUv(g,RenderViewShader.Project(g,point).Uv);
        var record=g.Sample(b.Image("tidalCrestSurfaceUv",continuousCrestView!.Attachment("surface-uv")),screen,zero);
        var rest=ContinuousCrestRecipe.RestFromRecord(b,record);
        var layer=g.When(foamWaterVisibility[b],g.Constant(Vector4.Zero),()=>coastalFoamLayer!.Read(b,rest));
        var opacity=coastalFoamLayer!.OpticalOpacity(b,layer);
        var ground=OpticalGround(b).SampleHeightOnly(point);
        var depth=g.Subtract(g.Dot(point,g.Constant(Vector3.UnitY)),ground);
        var upward=g.Dot(normal,g.Constant(Vector3.UnitY));
        var seat=g.Multiply(FoamStageSmooth(b,upward,.30f,.75f),FoamStageSmooth(b,depth,.0002f,.003f));
        // Dense opaque bodies are drawn by the masked layer. The remaining
        // thin aeration approaches clear water continuously from the same A;
        // density alone does not paint an opaque-looking flat white sheet.
        var opaqueCore=FoamStageSmooth(b,opacity,.55f,.70f);
        var thinOpacity=g.Multiply(g.Multiply(opacity,opacity),g.Subtract(one,opaqueCore));
        // Wet support darkens/roughens the sand and retains a thin water Film;
        // it is not an extra white-foam source over an open drainage pore.
        var retained=g.Multiply(seat,thinOpacity);
        // Fresh active roll retains its own real support and optical fine pores.
        // Retained tail no longer promotes an independent coarse Crown/white rim.
        waterSurfPhase=b.HistoryClockUniform("tidalSurfPhase",0f);
        var packet=SurfPacketRecipe.Sample(b,rest,waterSurfPhase.Expression);
        var fresh=ContinuousCrestRecipe.FreshAerationSupport(b,packet,rest,waterSurfPhase.Expression);
        fresh=g.Multiply(fresh,BreakerFoamGeometry.BodyDomainCoverage(b,rest,waterSurfPhase.Expression));
        var plane=materialCoast!.Options.Coast.Foam;
        var coordinate=g.Add(g.Scale(g.Constant(Vector2.UnitX),g.Subtract(g.Dot(rest,g.Constant(plane.AxisU)),g.Constant(Vector3.Dot(plane.Origin,plane.AxisU)))),
            g.Scale(g.Constant(Vector2.UnitY),g.Subtract(g.Dot(rest,g.Constant(plane.AxisV)),g.Constant(Vector3.Dot(plane.Origin,plane.AxisV)))));
        var footprint=g.Call<ShaderFloat>("tidalRippleFootprint",null,ShaderValue.From(point),
            ShaderValue.From(RenderViewShader.Eye(g)),ShaderValue.From(normal),ShaderValue.From(RenderViewShader.TexelSize(g)));
        var pattern=new ShoreFoamPattern(b,"tidalFoamDetail",AuthorFoamDetail);
        fresh=pattern.AeratedBodyCoverage(new(fresh,zero,coordinate),footprint,point,normal,true);
        fresh=g.Multiply(fresh,FoamStageSmooth(b,depth,ShoreFoamVisibleDepthStart,ShoreFoamVisibleDepthFull));
        if(SourceDiagnosticMode==TidalShoreSourceDiagnostic.Fresh)return fresh;
        if(SourceDiagnosticMode==TidalShoreSourceDiagnostic.Transported)return retained;
        if(SourceDiagnosticMode==TidalShoreSourceDiagnostic.Edge)return zero;
        return g.Add(fresh,g.Multiply(g.Subtract(one,fresh),retained));
    }

    private ShaderExpr<ShaderFloat> FoamAppearance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        if(scene.IntegratedShoreFoam) return IntegratedBreakerCoverage(b,point,normal);
        if(coastalFoamLayer is not null)return FoamLayerAppearance(b,point,normal);
        var g = b.Graph;
        var time = b.RequireParameter<ShaderFloat>("tidalDetailTime");
        // Compute has no implicit screen derivatives: reuse the explicitly authored grazing-angle footprint.
        var footprint = g.Call<ShaderFloat>("tidalRippleFootprint", null, ShaderValue.From(point),
            ShaderValue.From(RenderViewShader.Eye(g)), ShaderValue.From(normal), ShaderValue.From(RenderViewShader.TexelSize(g)));
        if (materialCoast is not null)
        {
            // Fresh instantaneous foam retains its current birth location; old coverage uses transported coordinates.
            var pattern=scene.ReferenceCoastQuality && scene.ContinuousCrest ? new ShoreFoamPattern(b,"tidalFoamDetail",AuthorFoamDetail) : null;
            var detail=pattern is null ? WaterFoamDetailAuthoring.Bind(b,
                scene.ReferenceCoastQuality ? ReferenceFoamDetail : FoamDetail, "tidalFoamDetail") : null;
            if (scene.ReferenceCoastQuality)
            {
                var ground=scene.ContinuousCrest ? OpticalGround(b).SampleHeightOnly(point) : OpticalGround(b).Sample(point);
                var depth=g.Subtract(g.Dot(point,g.Constant(Vector3.UnitY)),ground);
                // Current rendered water/ground intersection, not stored wetness
                // or a curve drawn at a guessed distance from the breaker.
                var leading=scene.ContinuousCrest ? WaterlineFoamBand(b,depth,ground) : g.Constant(0f);
                var freshRim=g.Constant(0f);
                var coarseTailSupport=g.Constant(1f);
                var localFoamContact=g.Constant(0f);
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
                        var rim = g.When(foamWaterVisibility[b],g.Constant(Vector4.Zero),()=>
                            breakerFootprint is not null
                                ? breakerFootprint.ReadShadingSupport(b,g.Components<ShaderFloat2>(record,0,1),point)
                                : waterlineGeometry!.Field.Sample(b,g.Components<ShaderFloat2>(record,0,1),"tidalWaterlineField"));
                        leading = g.Saturate(g.Component(rim,0));
                        if(breakerFootprint is not null)localFoamContact=g.Saturate(g.Component(rim,1));
                        freshRim=g.Saturate(g.Component(rim,2));
                        coarseTailSupport=g.Saturate(g.Component(rim,3));
                        packetPoint = ContinuousCrestRecipe.RestFromRecord(b, record);
                        // Fresh pores belong to the same rest triangle as their support.
                        // Projecting the folded world XZ would collapse/stretch detail
                        // across the vertical lip. Retained coast material is unchanged.
                        currentCoordinate = g.Add(
                            g.Scale(g.Constant(Vector2.UnitX), g.Subtract(g.Dot(packetPoint, g.Constant(plane.AxisU)), g.Constant(Vector3.Dot(plane.Origin, plane.AxisU)))),
                            g.Scale(g.Constant(Vector2.UnitY), g.Subtract(g.Dot(packetPoint, g.Constant(plane.AxisV)), g.Constant(Vector3.Dot(plane.Origin, plane.AxisV)))));
                    }
                    var packet = SurfPacketRecipe.Sample(b, packetPoint, waterSurfPhase.Expression);
                    var packetFresh = scene.ContinuousCrest
                        ? ContinuousCrestRecipe.FreshAerationSupport(b,packet,packetPoint,waterSurfPhase.Expression)
                        : packet.CrestFoam;
                    if(scene.ActiveBreakerFoam)
                        packetFresh=g.Multiply(packetFresh,BreakerFoamGeometry.BodyDomainCoverage(b,packetPoint,waterSurfPhase.Expression));
                    // Read the same world-front as Geometry/source, rather than thresholding
                    // a separate screen slope into a broad unrelated white sheet.
                    // Fresh froth follows the original finite crest band, the roll time window and
                    // the same local collapse. The raw broad packet band used to
                    // remain a white textured wall after the roll disappeared.
                    freshCoverage = scene.ContinuousCrest ? packetFresh
                        : g.Subtract(g.Constant(1f), g.Pow(g.Subtract(g.Constant(1f),packetFresh),g.Constant(2f)));
                }
                var fresh = new ShaderWaterFoamMaterialSample(freshCoverage, g.Constant(0f), currentCoordinate);
                var identity = new ShaderWaterFoamMaterialDeformationSample(fresh,
                    g.Constant(new Vector4(1, 0, 0, 1)), g.Constant(new Vector4(1, 1, 1, 0)));
                var oldOptions = scene.SurfPacket ? SurfWhitewaterDetail : ReferenceWhitewaterDetail;
                var birthOptions = scene.ContinuousCrest ? ContinuousWhitewaterBirthDetail
                    : scene.SurfPacket ? SurfWhitewaterBirthDetail : ReferenceWhitewaterBirthDetail;
                ShaderExpr<ShaderFloat> oldDetail, freshDetail, oldAge;
                var edgeDetail=g.Constant(0f);
                var retainedContactSupport=g.Constant(1f);
                if (ReadFoamDeformation() == TidalCoveFoamDeformation.Gradient)
                {
                    var transported = materialCoast.SampleDeformation(b, point, FoamDeformation, "tidalFoamMaterial");
                    oldAge = transported.Material.Age;
                    if(scene.ActiveBreakerFoam)
                        retainedContactSupport=BreakerFoamAuthoring.ContactDensityGate(b,transported.Material.Coverage);
                    transported = transported with { Material = TailAppearanceMaterial(b, transported.Material) };
                    var metrics=transported.Metrics;
                    var materialFootprint=g.Multiply(footprint,g.Lerp(g.Constant(1f),g.Component(metrics,0),g.Component(metrics,3)));
                    var strain=g.Multiply(g.Component(metrics,3),FoamStageSmooth(b,g.Component(metrics,2),1.1f,2.5f));
                    oldDetail=pattern is null ? detail!.SampleDeformedMaterialCoverage(transported,footprint,oldOptions)
                        : pattern.RearCoverage(transported.Material,materialFootprint,g.Constant(0f));
                    freshDetail=pattern is null ? detail!.SampleDeformedMaterialCoverage(identity,footprint,birthOptions)
                        : scene.ContinuousCrest ? pattern.AeratedBodyCoverage(fresh,footprint,point,normal,scene.ActiveBreakerFoam)
                        : pattern.BirthCoverage(fresh,footprint,birthOptions.Detail);
                }
                else
                {
                    var transported = materialCoast.SampleMaterial(b, point, "tidalFoamMaterial");
                    oldAge = transported.Age;
                    if(scene.ActiveBreakerFoam)
                        retainedContactSupport=BreakerFoamAuthoring.ContactDensityGate(b,transported.Coverage);
                    transported = TailAppearanceMaterial(b, transported);
                    oldDetail=pattern is null ? OceanResourceShaderComponents.CreateMaterialFoamDetail(oldOptions.Detail).Compose(g,new(detail!,transported,footprint))
                        : pattern.RearCoverage(transported,footprint,g.Constant(0f));
                    freshDetail=pattern is null ? OceanResourceShaderComponents.CreateMaterialFoamDetail(birthOptions.Detail).Compose(g,new(detail!,fresh,footprint))
                        : scene.ContinuousCrest ? pattern.AeratedBodyCoverage(fresh,footprint,point,normal,scene.ActiveBreakerFoam)
                        : pattern.BirthCoverage(fresh,footprint,birthOptions.Detail);
                }
                // Detail describes dense white froth and empty gaps, rather than a
                // translucent grey noise field. Band opacity is applied after this
                // bounded contrast, so its boundary cannot change the pore threshold.
                if(scene.ContinuousCrest)
                {
                    // The fourth same-frame vertex field follows the actual coarse
                    // raised aperture rim/body, including rear exclusion. View-filtered
                    // finer pores can only attenuate within that geometry support.
                    // Closed wash shells use this same current retained/contact
                    // density gate, once per site. Optical pores stay inside their
                    // separate, same-frame coarse water support; coarse q is not
                    // promoted into a filled white sheet or an exact pore shape.
                    oldDetail=g.Multiply(oldDetail,g.Multiply(coarseTailSupport,retainedContactSupport));
                    // Actual current projected closed-shell triangles supply a
                    // shallow contact collar at the same world point. It may join
                    // the low wet seat beyond the coarse transport grid, but does
                    // not refill an empty projected pore or emit retained mass.
                    if(breakerFootprint is not null && !BreakerFoamFootprintField.ContactSeatEnabled)
                    {
                        var collar=g.Scale(localFoamContact,g.Constant(.68f));
                        oldDetail=g.Add(oldDetail,g.Multiply(g.Subtract(g.Constant(1f),oldDetail),collar));
                    }
                    // Coarse Crown is a geometric relief diagnostic, not another
                    // independent opaque population. Promoting it with Max refilled
                    // fine drainage and painted large smooth plate outlines. Keep
                    // the fine appearance within the existing coarse W support.
                    // A constant .65 edge population would refill larger holes.
                    var pore=oldDetail;
                    // Field X is the actual same-frame fresh relief height/WaterlineRimMaximumHeight.
                    // Its low skirt retains transported holes; only the raised cap
                    // can fill dense whitewater. Raw Wash alone is too broad.
                    var core=ContinuousCrestRecipe.Smooth(b,leading,.20f,.52f).Value;
                    var dense=g.Multiply(ContinuousCrestRecipe.Smooth(b,leading,.48f,.74f).Value,
                        ContinuousCrestRecipe.Smooth(b,freshRim,.50f,.85f).Value);
                    // The retained cohort's age cannot drain a new raised cap.
                    var freshDensity=g.Multiply(g.Add(g.Constant(.94f),g.Scale(pore,g.Constant(.06f))),
                        pattern is null ? g.Constant(1f) : pattern.FreshPoreMask);
                    var density=g.Lerp(pore,freshDensity,dense);
                    edgeDetail=g.Scale(g.Multiply(core,density),g.Constant(.995f));
                }
                var ageStage = FoamStageSmooth(b, oldAge, ReferenceFoamTailAgeStart, ReferenceFoamTailAgeEnd);
                if(!scene.ContinuousCrest) oldDetail = g.Multiply(oldDetail, g.Subtract(g.Constant(1f),
                    g.Scale(ageStage, g.Constant(1 - (scene.SurfPacket ? .72f : ReferenceFoamResidualOpacity)))));
                // A newly aerated roll owns its holes. The older plane-mapped
                // cohort must not refill them; it remains intact in History and
                // becomes visible again as instantaneous birth support recedes.
                if(scene.ContinuousCrest) oldDetail=g.Multiply(oldDetail,g.Subtract(g.Constant(1f),
                    g.Scale(freshCoverage,g.Constant(ContinuousFoamBirthPriority))));
                if(scene.ContinuousCrest)
                {
                    // Stored material is a horizontal coast sheet, not the gas
                    // inside an overturning breaker. Do not drape its old pores
                    // over a steep/returning face. Flat water and sand retain it;
                    // closed foam meshes keep their separate raster/lighting path.
                    var upward=g.Dot(normal,g.Constant(Vector3.UnitY));
                    oldDetail=g.Multiply(oldDetail,FoamStageSmooth(b,upward,.35f,.80f));
                }
                // Fresh whitewater remains depth-limited. Retained material has a separate
                // thin-film gate, so a .2m Film transition does not hide it a second time.
                if(scene.SurfPacket)
                {
                    var freshGate=FoamStageSmooth(b,depth,ShoreFoamVisibleDepthStart,ShoreFoamVisibleDepthFull);
                    freshDetail=g.Multiply(freshDetail,freshGate);
                    oldDetail=g.Multiply(oldDetail,FoamStageSmooth(b,depth,.001f,.012f));
                }
                var contactSeat=g.Constant(0f);
                if(breakerFootprint is not null)
                {
                    var rawSeat=g.Scale(localFoamContact,g.Constant(.68f));
                    var seatAfterBirth=g.Multiply(rawSeat,g.Subtract(g.Constant(1f),
                        g.Scale(freshCoverage,g.Constant(ContinuousFoamBirthPriority))));
                    var facing=FoamStageSmooth(b,g.Dot(normal,g.Constant(Vector3.UnitY)),.35f,.80f);
                    var seatAfterFacing=g.Multiply(seatAfterBirth,facing);
                    var seatAfterOldDepth=g.Multiply(seatAfterFacing,FoamStageSmooth(b,depth,.001f,.012f));
                    if(BreakerFoamFootprintField.ContactSeatEnabled)
                    {
                        // Current Wash geometry owns this contact, independently
                        // of the mean retained sheet's age/birth suppression.
                        // Keep the steep-face veto and actual positive water depth.
                        contactSeat=g.Multiply(g.Multiply(rawSeat,facing),FoamStageSmooth(b,depth,.0002f,.004f));
                    }
                    int stage=ContactStageDiagnostic;
                    if(stage!=0)
                    {
                        contactStageParameter=b.Uniform("tidalFoamSeatStage",(float)stage);
                        var selection=contactStageParameter.Expression;
                        return g.Select(g.Less(selection,g.Constant(1.5f)),rawSeat,
                            g.Select(g.Less(selection,g.Constant(2.5f)),seatAfterBirth,
                                g.Select(g.Less(selection,g.Constant(3.5f)),seatAfterFacing,seatAfterOldDepth)));
                    }
                }
                // Continuous coarseTailSupport already contains (1-Wash.Leading)^2.
                // Do not apply another independently interpolated leading gate here.
                var union = g.Subtract(g.Constant(1f), g.Multiply(g.Subtract(g.Constant(1f), freshDetail),
                    g.Subtract(g.Constant(1f), oldDetail)));
                if(scene.ContinuousCrest) union=g.Subtract(g.Constant(1f),
                    g.Multiply(g.Subtract(g.Constant(1f),union),g.Subtract(g.Constant(1f),edgeDetail)));
                if(breakerFootprint is not null && BreakerFoamFootprintField.ContactSeatEnabled)
                    union=g.Add(union,g.Multiply(g.Subtract(g.Constant(1f),union),contactSeat));
                var visible = g.Subtract(g.Constant(1f),
                    g.Pow(g.Subtract(g.Constant(1f), union), g.Constant(ReferenceFoamDisplayGain)));
                if(scene.ContinuousCrest)
                {
                    if(SourceDiagnosticMode==TidalShoreSourceDiagnostic.Fresh)return freshDetail;
                    if(SourceDiagnosticMode==TidalShoreSourceDiagnostic.Transported)return oldDetail;
                    if(SourceDiagnosticMode==TidalShoreSourceDiagnostic.Edge)return edgeDetail;
                }
                return scene.SurfPacket ? visible
                    : g.Multiply(visible,FoamStageSmooth(b,depth,ShoreFoamVisibleDepthStart,ShoreFoamVisibleDepthFull));
            }
            var detailed = ReadFoamDeformation() == TidalCoveFoamDeformation.Gradient
                ? detail!.SampleDeformedMaterialCoverage(materialCoast.SampleDeformation(b, point, FoamDeformation, "tidalFoamMaterial"),
                    footprint, FoamDeformationDetail)
                : OceanResourceShaderComponents.CreateMaterialFoamDetail(new() {
                    PatchWorldSize=FoamDetailSettings.PatchWorldSize, BubbleWorldSize=FoamDetailSettings.BubbleWorldSize,
                    BreakupStrength=FoamDetailSettings.BreakupStrength, BubbleStrength=FoamDetailSettings.BubbleStrength,
                    CoverageErosion=FoamDetailSettings.CoverageErosion })
                    .Compose(g,new(detail!,materialCoast.SampleMaterial(b, point, "tidalFoamMaterial"),footprint));
            return g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),coverage),g.Subtract(g.Constant(1f),detailed)));
        }
        var flow = coast!.SampleFlow(b, point, "tidalFoamFlow");
        return WaterFoamDetailAuthoring.Bind(b, FoamDetail, "tidalFoamDetail")
            .SampleCoverage(point, coverage, flow, time.Expression, footprint, FoamDetailSettings);
    }

    // 統合時は波頭の既存支持だけを描く。洗い波のHistoryと接触面は読まない。
    private ShaderExpr<ShaderFloat> IntegratedBreakerCoverage(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point,ShaderExpr<ShaderFloat3> normal)
    {
        var g=b.Graph;
        var screen=RenderViewShader.TexelUv(g,RenderViewShader.Project(g,point).Uv);
        var record=g.Sample(b.Image("tidalCrestSurfaceUv",continuousCrestView!.Attachment("surface-uv")),screen,g.Constant(0f));
        var rest=ContinuousCrestRecipe.RestFromRecord(b,record);
        waterSurfPhase=b.HistoryClockUniform("tidalSurfPhase",0f);
        var phase=waterSurfPhase.Expression;
        var packet=SurfPacketRecipe.Sample(b,rest,phase);
        var support=ContinuousCrestRecipe.FreshAerationSupport(b,packet,rest,phase);
        var q=packet.CrestCoordinate ?? throw new RenderContractException("BREAKER_CREST_COORDINATE_REQUIRED");
        // 可視三角形のRESTで二帯を決め、実水面XYZ上の等方セルで網を作る。
        // 明示的な視線footprintでComputeのmipを選び、ddx/ddyや新Historyを使わない。
        Native(g,"breakerFoamChart",ShaderValueType.Float4,ShaderSemantic.None,
            [new("rest",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("q",ShaderValueType.Float),
             new("phase",ShaderValueType.Float),new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),
             new("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),
             new("texel",ShaderValueType.Float2)],
            "float4(0.0,0.0,clamp(log2(max(1.0,18.0*length(p-eye)*texel.y*1.04/"
            +"(1.0*max(abs(dot(normalize(eye-p),n)),0.25)))),0.0,8.0),0.0)");
        var chart=g.Call<ShaderFloat4>("breakerFoamChart",null,ShaderValue.From(rest),ShaderValue.From(q),ShaderValue.From(phase),
            ShaderValue.From(point),ShaderValue.From(RenderViewShader.Eye(g)),ShaderValue.From(normal),ShaderValue.From(RenderViewShader.TexelSize(g)));
        // 三次元の実水面位置から数値座標へ。峰の接線投影が退化しても伸びない。
        var uv=g.Add(g.Scale(g.Constant(Vector3.UnitX),g.Subtract(g.Dot(point,g.Constant(Vector3.UnitX)),g.Scale(phase,g.Constant(.11f)))),
            g.Add(g.Scale(g.Constant(Vector3.UnitY),g.Dot(point,g.Constant(Vector3.UnitY))),g.Scale(g.Constant(Vector3.UnitZ),g.Dot(point,g.Constant(Vector3.UnitZ)))));
        var lod=g.Component(chart,2);
        // 所有Textureを追加せず、整数hashの二帯域を実水面XYZへ接続する。
        var broad=IntegratedBreakerPattern(b,g.Multiply(uv,g.Constant(new Vector3(1f/.065f))),lod,719f);
        var fineLod=g.Min(g.Add(lod,g.Constant(1.70f)),g.Constant(8f));
        var fine=IntegratedBreakerPattern(b,g.Add(g.Multiply(uv,g.Constant(new Vector3(1f/.020f))),g.Constant(new Vector3(.371f,.619f,.213f))),fineLod,1907f);
        // q=0の峰と、崩壊後に前進する先頭だけ。滑らかな中腹を独立に除外する。
        Native(g,"breakerFoamRegion",ShaderValueType.Float4,ShaderSemantic.None,
            [new("q",ShaderValueType.Float),new("phase",ShaderValueType.Float),new("noise",ShaderValueType.Float)],
            "float4(smoothstep(-0.22,-0.10,q/(0.60+0.40*noise))*(1.0-smoothstep(0.08,0.22,q/(0.60+0.40*noise))),"
            +"smoothstep(0.40,0.50,q)*(1.0-smoothstep(0.65,0.76,q))*smoothstep(2.55,3.20,phase),"
            +"0.0,0.0)");
        var regions=g.Call<ShaderFloat4>("breakerFoamRegion",null,ShaderValue.From(q),ShaderValue.From(phase),ShaderValue.From(g.Dot(broad,g.Constant(Vector3.UnitY))));
        var region=g.Max(g.Component(regions,0),g.Component(regions,1));
        Native(g,"breakerFoamDensity",ShaderValueType.Float,ShaderSemantic.None,
            [new("support",ShaderValueType.Float),new("q",ShaderValueType.Float),new("phase",ShaderValueType.Float),new("low",ShaderValueType.Float4)],
            "saturate((1.0-exp(-10.0*support))*(0.60+0.22*smoothstep(-0.16,0.10,q)+0.10*low.g)"
            +"*(1.0-0.12*smoothstep(3.4,4.8,phase))*(0.96+0.08*(low.a-0.5)))");
        var density=g.Call<ShaderFloat>("breakerFoamDensity",null,ShaderValue.From(support),ShaderValue.From(q),ShaderValue.From(phase),ShaderValue.From(g.Compose(broad,g.Dot(broad,g.Constant(Vector3.UnitZ)))));
        var target=density;
        Native(g,"breakerFoamBand",ShaderValueType.Float,ShaderSemantic.None,
            [new("value",ShaderValueType.Float),new("target",ShaderValueType.Float),new("lod",ShaderValueType.Float)],
            "lerp(smoothstep(1.0-target-0.025,1.0-target+0.025,value)"
            +"*(0.15+0.85*smoothstep(0.0,0.20,value-(1.0-target))),"
            +"0.15*target+0.85*(target>=0.20?target-0.10:target*target*target/0.04-0.5*target*target*target*target/0.008),smoothstep(1.5,4.0,lod))");
        var a=g.Call<ShaderFloat>("breakerFoamBand",null,ShaderValue.From(g.Dot(broad,g.Constant(Vector3.UnitX))),ShaderValue.From(target),ShaderValue.From(lod));
        var c=g.Call<ShaderFloat>("breakerFoamBand",null,ShaderValue.From(g.Dot(fine,g.Constant(Vector3.UnitX))),ShaderValue.From(target),ShaderValue.From(fineLod));
        // 未解像の細帯域で大きな孔を埋めず、既存の泡内の厚みだけを細かく変える。
        var porous=g.Multiply(a,g.Add(g.Constant(.92f),g.Scale(c,g.Constant(.08f))));
        // 元の支持がゼロなら厳密にゼロ。前景の洗い波や乾いた地表へ供給しない。
        // Signalが既に持つ当該水面の可視性を再利用し、別の地形Textureを追加しない。
        // 高さgateは持ち上がった波頭の外観用で、地面との厳密な接触判定ではない。
        var elevated=FoamStageSmooth(b,g.Dot(point,g.Constant(Vector3.UnitY)),.08f,.22f);
        return g.Select(foamWaterVisibility[b],
            g.Multiply(porous,g.Multiply(region,g.Multiply(elevated,FoamStageSmooth(b,support,0f,.025f)))),g.Constant(0f));
    }

    // 二帯域各27近傍。実水面XYZ上の等方セル、遠景は条件scopeで評価しない。
    private ShaderExpr<ShaderFloat3> IntegratedBreakerPattern(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> coordinate,ShaderExpr<ShaderFloat> lod,float seed)
    {
        var g=b.Graph;
        Native(g,"breakerCell",ShaderValueType.Float3,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3)],"floor(p)");
        Native(g,"breakerHashSeed",ShaderValueType.Float2,ShaderSemantic.None,
            [new("cell",ShaderValueType.Float3),new("seed",ShaderValueType.Float)],
            "float2(float(((uint3(cell+32768.0).x*1597334677)^(uint3(cell+32768.0).y*668265263)^(uint3(cell+32768.0).z*2246822519)^uint3(float3(seed,0.0,0.0)).x)&16777215),"
            +"float(((uint3(cell+32768.0).x*1274126177)^(uint3(cell+32768.0).y*1597334677)^(uint3(cell+32768.0).z*3266489917)^uint3(float3(seed+41.0,0.0,0.0)).x)&16777215))");
        Native(g,"breakerHash",ShaderValueType.Float2,ShaderSemantic.None,
            [new("p",ShaderValueType.Float2)],
            "float2(float((((uint3(float3(p,0.0)).x^(uint3(float3(p,0.0)).x>>13))*1274126177)^(((uint3(float3(p,0.0)).x^(uint3(float3(p,0.0)).x>>13))*1274126177)>>15))&16777215),"
            +"float((((uint3(float3(p,0.0)).y^(uint3(float3(p,0.0)).y>>13))*1274126177)^(((uint3(float3(p,0.0)).y^(uint3(float3(p,0.0)).y>>13))*1274126177)>>15))&16777215))/16777216.0");
        Native(g,"breakerWarpWeight",ShaderValueType.Float3,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3)],"frac(p)*frac(p)*(3.0-2.0*frac(p))");
        Native(g,"breakerDistance",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3),new("cell",ShaderValueType.Float3),new("jitter",ShaderValueType.Float2),new("jz",ShaderValueType.Float)],
            "dot(p-cell-0.025-0.95*float3(jitter,jz),p-cell-0.025-0.95*float3(jitter,jz))");
        Native(g,"breakerCellRank",ShaderValueType.Float,ShaderSemantic.None,
            [new("d2",ShaderValueType.Float)],"saturate(1.0-exp(-4.1887902*d2*sqrt(max(d2,0.0))))");
        Native(g,"breakerComponent",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float2),new("i",ShaderValueType.Float)],"i<0.5?p.x:p.y");
        ShaderExpr<ShaderFloat> Component(ShaderExpr<ShaderFloat2> p,float i)=>g.Call<ShaderFloat>("breakerComponent",null,ShaderValue.From(p),ShaderValue.From(g.Constant(i)));
        var seedValue=g.Constant(seed);
        ShaderExpr<ShaderFloat2> Hash(ShaderExpr<ShaderFloat3> cell)=>g.Call<ShaderFloat2>("breakerHash",null,ShaderValue.From(g.Call<ShaderFloat2>("breakerHashSeed",null,ShaderValue.From(cell),ShaderValue.From(seedValue))));
        ShaderExpr<ShaderFloat3> Cell(ShaderExpr<ShaderFloat3> p)=>g.Call<ShaderFloat3>("breakerCell",null,ShaderValue.From(p));
        return g.When(g.Less(lod,g.Constant(4f)),g.Constant(new Vector3(.5f)),()=>
        {
            var low=g.Scale(coordinate,g.Constant(.31f));var origin=Cell(low);
            var weight=g.Call<ShaderFloat3>("breakerWarpWeight",null,ShaderValue.From(low));
            var row0=g.Lerp(Hash(origin),Hash(g.Add(origin,g.Constant(Vector3.UnitX))),g.Dot(weight,g.Constant(Vector3.UnitX)));
            var row1=g.Lerp(Hash(g.Add(origin,g.Constant(Vector3.UnitY))),Hash(g.Add(origin,g.Constant(Vector3.UnitX+Vector3.UnitY))),g.Dot(weight,g.Constant(Vector3.UnitX)));
            var plane0=g.Lerp(row0,row1,g.Dot(weight,g.Constant(Vector3.UnitY)));
            var row2=g.Lerp(Hash(g.Add(origin,g.Constant(Vector3.UnitZ))),Hash(g.Add(origin,g.Constant(Vector3.UnitX+Vector3.UnitZ))),g.Dot(weight,g.Constant(Vector3.UnitX)));
            var row3=g.Lerp(Hash(g.Add(origin,g.Constant(Vector3.UnitY+Vector3.UnitZ))),Hash(g.Add(origin,g.Constant(Vector3.One))),g.Dot(weight,g.Constant(Vector3.UnitX)));
            var plane1=g.Lerp(row2,row3,g.Dot(weight,g.Constant(Vector3.UnitY)));
            var noise=g.Lerp(plane0,plane1,g.Dot(weight,g.Constant(Vector3.UnitZ)));
            var nx=Component(noise,0f);var ny=Component(noise,1f);
            var warp=g.Add(g.Scale(g.Constant(Vector3.UnitX),g.Subtract(nx,g.Constant(.5f))),
                g.Add(g.Scale(g.Constant(Vector3.UnitY),g.Subtract(ny,g.Constant(.5f))),g.Scale(g.Constant(Vector3.UnitZ),g.Subtract(g.Scale(g.Add(nx,ny),g.Constant(.5f)),g.Constant(.5f)))));
            var warped=g.Add(coordinate,g.Scale(warp,g.Constant(.40f)));
            var baseCell=Cell(warped);var distance=g.Constant(4f);
            for(int z=-1;z<=1;z++)for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
            {
                var cell=g.Add(baseCell,g.Constant(new Vector3(x,y,z)));
                var jitter=Hash(cell);var jz=Component(Hash(g.Add(cell,g.Constant(new Vector3(19,47,73)))),0f);
                distance=g.Min(distance,g.Call<ShaderFloat>("breakerDistance",null,ShaderValue.From(warped),ShaderValue.From(cell),ShaderValue.From(jitter),ShaderValue.From(jz)));
            }
            var rank=g.Call<ShaderFloat>("breakerCellRank",null,ShaderValue.From(distance));
            return g.Add(g.Scale(g.Constant(Vector3.UnitX),rank),g.Add(g.Scale(g.Constant(Vector3.UnitY),nx),g.Scale(g.Constant(Vector3.UnitZ),ny)));
        });
    }

    private ShaderExpr<ShaderFloat3> IntegratedBreakerRadiance(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point,ShaderExpr<ShaderFloat3> normal,ShaderExpr<ShaderFloat> coverage)
    {
        var g=b.Graph;
        // 泡の多方向拡散だけを上方へ広げる。水の法線・反射・透過には適用しない。
        var foamNormal=g.Add(normal,g.Constant(Vector3.UnitY*1.45f,ShaderSemantic.WorldNormal));
        foamNormal=g.Scale(foamNormal,g.Pow(g.Max(g.Dot(foamNormal,foamNormal),g.Constant(1e-12f)),g.Constant(-.5f)));
        var sky=FoamSkyRadiance(b,foamNormal);
        var visibility=WaterLight(b,point,normal).Visibility;
        Native(g,"breakerFoamDiffuse",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("sunDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection),
             new("sun",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("sky",ShaderValueType.Float3,ShaderSemantic.LinearColor),
             new("visibility",ShaderValueType.Float),new("coverage",ShaderValueType.Float)],
            "float3(0.97*(dot(sun,float3(0.2126,0.7152,0.0722))*8.0*"
            +"saturate((dot(normalize(normal),normalize(sunDirection))+1.0)/2.0)*visibility/3.14159265359"
            +"+2.0*dot(sky,float3(0.2126,0.7152,0.0722)))*(0.90+0.10*sqrt(saturate(coverage))))");
        return g.Call<ShaderFloat3>("breakerFoamDiffuse",null,ShaderValue.From(foamNormal),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection,ShaderSemantic.WorldDirection)),
            ShaderValue.From(g.Constant(scene.Sky.Model.DirectSunIrradiance,ShaderSemantic.LinearColor)),ShaderValue.From(sky),
            ShaderValue.From(visibility),ShaderValue.From(coverage));
    }

    private static ShaderExpr<ShaderFloat> WaterlineFoamBand(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> depth,ShaderExpr<ShaderFloat> ground)
    {
        var g=b.Graph;
        // Pure typed C# keeps Signal/Color inside their existing32 Native budget.
        var wet=ContinuousCrestRecipe.Smooth(b,depth,WaterlineFoamDepthStart,WaterlineFoamDepthFull).Value;
        var thin=g.Subtract(g.Constant(1f),ContinuousCrestRecipe.Smooth(b,depth,WaterlineFoamDepthFade,WaterlineFoamDepthEnd).Value);
        var land=ContinuousCrestRecipe.Smooth(b,ground,ShoreWashRecipe.GroundStart,ShoreWashRecipe.GroundFull).Value;
        land=g.Multiply(land,g.Subtract(g.Constant(1f),ContinuousCrestRecipe.Smooth(b,ground,
            ShoreWashRecipe.GroundFadeStart,ShoreWashRecipe.GroundEnd).Value));
        return g.Multiply(g.Multiply(wet,thin),land);
    }

    // Same Sun and baked Sky as the Scene. A positive six-axis approximation of
    // diffuse irradiance/pi avoids a separate Cube sampler in the full eight-resource Color graph.
    // Coverage is applied once by WaterSurfaceAuthoring; this is unpremultiplied radiance.
    private ShaderExpr<ShaderFloat3> FoamRadiance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        if(scene.IntegratedShoreFoam) return IntegratedBreakerRadiance(b,point,normal,coverage);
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
            // Shade the actual current coarse rim. World-fixed clock-breathing
            // bubble cells used to slide beneath transported coverage; attached
            // fine pore normals belong to the closed shore mesh Material instead.
            micro=g.Scale(micro,g.Pow(g.Max(g.Dot(micro,micro),g.Constant(1e-12f)),g.Constant(-.5f)));
            if(scene.ContinuousCrest)
            {
                // Construct the hash/gradient inside a real conditional scope.
                // This is independent foam lighting relief, never water optics.
                // The field is a fresh world-space appearance proxy, not an
                // advected cohort, measured gas volume or a geometry normal.
                var elevated=FoamStageSmooth(b,g.Dot(point,g.Constant(Vector3.UnitY)),.20f,.55f);
                var exposed=g.Multiply(coverage,elevated);
                var broad=micro;
                micro=g.When(g.Less(g.Constant(.004f),exposed),broad,()=>
                {
                    var field=ActiveFoamRadianceRelief.Build(b,point,normal,.065f);
                    return ActiveFoamRadianceRelief.FoamOnlyNormal(b,field,broad,elevated,.014f);
                });
            }
            var cosine=g.Saturate(g.Dot(micro,g.Constant(scene.Sky.Model.Parameters.SunDirection)));
            var upward=scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
            float skyDirectional=scene.ContinuousCrest ? ContinuousFoamDirectionalSky : .45f;
            var directional=scene.ContinuousCrest ? FoamSkyRadiance(b,micro) : light.Sky;
            var sky=g.Add(g.Scale(directional,g.Constant(skyDirectional)),
                g.Constant(new Vector3(upward.X,upward.Y,upward.Z)*(1-skyDirectional),ShaderSemantic.LinearColor));
            var surfaceResponse=g.Multiply(cosine,light.Visibility);
            if(scene.ContinuousCrest)
                surfaceResponse=g.Multiply(g.Add(g.Scale(cosine,g.Constant(.72f)),g.Constant(.28f)),light.Visibility);
            var solar=g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance,ShaderSemantic.LinearColor),
                g.Scale(surfaceResponse,g.Constant(1f/MathF.PI)));
            var core=g.Pow(coverage,g.Constant(.65f));
            float skyFloor=scene.ContinuousCrest ? ContinuousFoamSkyCavityMinimum : .86f;
            float sunFloor=scene.ContinuousCrest ? ContinuousFoamSunCavityMinimum : .70f;
            // Preserve the old literals, including float rounding, in other modes.
            float skyGain=scene.ContinuousCrest ? 1-ContinuousFoamSkyCavityMinimum : .14f;
            float sunGain=scene.ContinuousCrest ? 1-ContinuousFoamSunCavityMinimum : .30f;
            incoming=g.Add(g.Scale(sky,g.Add(g.Constant(skyFloor),g.Scale(core,g.Constant(skyGain)))),
                g.Scale(solar,g.Add(g.Constant(sunFloor),g.Scale(core,g.Constant(sunGain)))));
        }
        var albedo=scene.ContinuousCrest ? new Vector3(.94f,.955f,.94f) : new Vector3(.82f,.87f,.88f);
        return g.Multiply(g.Constant(albedo, ShaderSemantic.LinearColor), incoming);
    }

    private ShaderExpr<ShaderFloat3> FoamSkyRadiance(RenderShaderBuilder b,ShaderExpr<ShaderFloat3> normal)
    {
        var g=b.Graph;var result=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor);
        foreach(var axis in new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ})
        {
            var component=g.Dot(normal,g.Constant(axis));
            var positive=scene.Environment.DiffuseCube.Sample(axis);var negative=scene.Environment.DiffuseCube.Sample(-axis);
            var radiance=g.Select(g.Less(g.Constant(0f),component),
                g.Constant(new Vector3(positive.X,positive.Y,positive.Z),ShaderSemantic.LinearColor),
                g.Constant(new Vector3(negative.X,negative.Y,negative.Z),ShaderSemantic.LinearColor));
            result=g.Add(result,g.Scale(radiance,g.Multiply(component,component)));
        }
        return result;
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
        coastSurfaceData[b] = surface.Data;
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
            var wash=g.Multiply(washFoamSamples[b],g.Multiply(thinWet,shallow));
            var breaking=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),crest),g.Subtract(g.Constant(1f),impact)));
            var combined=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),breaking),g.Subtract(g.Constant(1f),wash)));
            // Exactly the existing Film's compact transition, before render relief.
            // Birth never reads its own raised depth. Existing mean-cohort age and
            // material coordinates transport the newly emitted rim into its tail.
            var d=surface.Contact.Thickness;var options=SurfaceFilm;
            var filmWeight=FoamStageSmooth(b,d,0,options.TransitionThickness);
            var filmDepth=g.Add(g.Constant(-options.DrySeparation),
                g.Multiply(filmWeight,g.Add(d,g.Constant(options.DrySeparation))));
            var rim=WaterlineFoamBand(b,filmDepth,terrain.Sample(world));
            var forward=FoamStageSmooth(b,g.Component(surface.Contact.Signal,2),.05f,.45f);
            rim=g.Multiply(rim,g.Add(g.Constant(.08f),g.Scale(forward,g.Constant(.92f))));
            var authored = g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),combined),g.Subtract(g.Constant(1f),rim)));
            if (!scene.ActiveBreakerFoam) return authored;
            var landed = g.Component(BreakerWash(b, world), 0);
            return g.Subtract(g.Constant(1f), g.Multiply(g.Subtract(g.Constant(1f), authored), g.Subtract(g.Constant(1f), landed)));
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

internal static class ActiveFoamRadianceRelief
{
    public const string CornerName = "tidalActiveFoamNoiseCorner";
    // One pure numerical adapter: hash and a conservative view filter. Native
    // arguments retain their public meanings. Eight calls use one declaration.
    // All corners at a point use the same resolved fraction; the analytic
    // appearance gradient holds that fraction fixed. This is not Geometry.
    public const string CornerExpression =
        "float4(frac(p),lerp(0.5,frac(sin(dot(floor(p)+corner,float3(127.1,311.7,74.7)))*43758.5453),"
        +"1.0-smoothstep(0.25,1.0,sqrt(pow(length(world-eye)*texel.y*1.04/"
        +"max(abs(dot(eye-world,n))*rsqrt(max(dot(eye-world,eye-world),1e-12)),0.13),2.0)+0.0001)/tile)))";

    public readonly record struct Field(ShaderExpr<ShaderFloat> Value,
        ShaderExpr<ShaderFloat3> WorldGradient);

    /// <summary>
    /// Static world-position field for fresh appearance, not advected material tracking.
    /// The caller supplies finite WorldPosition and a validated unit WorldNormal.
    /// The perspective view filter is held fixed while differentiating this appearance field.
    /// Native declaration +1; calls eight; sampled resource/Pass/History +0.
    /// Result Value/Gradient use numerical None; Gradient is per world metre.
    /// </summary>
    public static Field Build(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> worldPosition,
        ShaderExpr<ShaderFloat3> worldNormal, float tileMetres, Vector3 worldOrigin = default)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (b.Kind != RenderShaderKind.Color)
            throw new RenderContractException("TIDAL_FOAM_NOISE_COLOR_REQUIRED");
        if (worldPosition.Semantic != ShaderSemantic.WorldPosition
            || worldNormal.Semantic != ShaderSemantic.WorldNormal)
            throw new RenderContractException("TIDAL_FOAM_NOISE_INPUT_MEANING");
        if (!float.IsFinite(tileMetres) || tileMetres is < .01f or > 8f
            || !float.IsFinite(worldOrigin.X) || !float.IsFinite(worldOrigin.Y) || !float.IsFinite(worldOrigin.Z))
            throw new ArgumentOutOfRangeException(nameof(tileMetres));

        var g = b.Graph;
        g.EnsureNative(new(CornerName, ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3), new("corner", ShaderValueType.Float3),
                new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("texel", ShaderValueType.Float2), new("tile", ShaderValueType.Float)],
            CornerExpression, [ShaderStage.Compute], ["float32"])
        { Source = new("<ActiveFoamRadianceRelief>", Symbol: CornerName) });

        // Dot accepts Float3; Components accepts only numerical Float4/None.
        // Construct numerical p explicitly, rather than re-tagging WorldPosition.
        var inverseTile = g.Constant(1f / tileMetres);
        ShaderExpr<ShaderFloat> Coordinate(Vector3 axis, float origin) =>
            g.Scale(g.Subtract(g.Dot(worldPosition, g.Constant(axis)), g.Constant(origin)), inverseTile);
        var p = Vector(g, Coordinate(Vector3.UnitX, worldOrigin.X),
            Coordinate(Vector3.UnitY, worldOrigin.Y), Coordinate(Vector3.UnitZ, worldOrigin.Z));

        // x changes fastest: 000,100,010,110,001,101,011,111.
        var h = new ShaderExpr<ShaderFloat>[8];
        ShaderExpr<ShaderFloat4> first = default;
        for (int z = 0; z != 2; z++) for (int y = 0; y != 2; y++) for (int x = 0; x != 2; x++)
        {
            int index = x + 2 * y + 4 * z;
            var packed = g.Call<ShaderFloat4>(CornerName, null,
                ShaderValue.From(p), ShaderValue.From(g.Constant(new Vector3(x, y, z))),
                ShaderValue.From(worldPosition), ShaderValue.From(RenderViewShader.Eye(g)),
                ShaderValue.From(worldNormal), ShaderValue.From(RenderViewShader.TexelSize(g)),
                ShaderValue.From(g.Constant(tileMetres)));
            if (index == 0) first = packed;
            h[index] = g.Component(packed, 3);
        }
        var tx = g.Component(first, 0); var ty = g.Component(first, 1); var tz = g.Component(first, 2);
        var sx = SmoothUnit(g, tx); var sy = SmoothUnit(g, ty); var sz = SmoothUnit(g, tz);
        var dsx = SmoothUnitDerivative(g, tx); var dsy = SmoothUnitDerivative(g, ty);
        var dsz = SmoothUnitDerivative(g, tz);

        var v00 = g.Lerp(h[0], h[1], sx); var v10 = g.Lerp(h[2], h[3], sx);
        var v01 = g.Lerp(h[4], h[5], sx); var v11 = g.Lerp(h[6], h[7], sx);
        var a = g.Lerp(v00, v10, sy); var c = g.Lerp(v01, v11, sy);
        var value = g.Lerp(a, c, sz);
        var dx = g.Multiply(g.Lerp(
            g.Lerp(g.Subtract(h[1], h[0]), g.Subtract(h[3], h[2]), sy),
            g.Lerp(g.Subtract(h[5], h[4]), g.Subtract(h[7], h[6]), sy), sz),
            g.Multiply(dsx, inverseTile));
        var dy = g.Multiply(g.Lerp(g.Subtract(v10, v00), g.Subtract(v11, v01), sz),
            g.Multiply(dsy, inverseTile));
        var dz = g.Multiply(g.Subtract(c, a), g.Multiply(dsz, inverseTile));

        // The corner adapter has already faded all heights to mean .5.
        // Derivatives below therefore fade to zero without a second filter.
        return new(value,Vector(g, dx, dy, dz));
    }

    /// <summary>
    /// Finite nonzero validated callback WorldNormal is normalized separately.
    /// The gradient is projected onto its tangent plane. This return expression
    /// is for FoamRadiance's local lighting only; never pass it to appearance.Normal,
    /// shared shading, reflection, WaterLight or the water scattering cache.
    /// Amplitude is height in metres. No lighting coefficient is supplied here.
    /// Fresh support is an independently supplied same-clock bounded [0,1] gate.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> FoamOnlyNormal(RenderShaderBuilder b, Field field,
        ShaderExpr<ShaderFloat3> worldNormal, ShaderExpr<ShaderFloat> freshSupport, float amplitudeMetres)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (b.Kind != RenderShaderKind.Color || worldNormal.Semantic != ShaderSemantic.WorldNormal
            || freshSupport.Semantic != ShaderSemantic.None)
            throw new RenderContractException("TIDAL_FOAM_NORMAL_INPUT_MEANING");
        if (!float.IsFinite(amplitudeMetres) || amplitudeMetres is < 0 or > .03f)
            throw new ArgumentOutOfRangeException(nameof(amplitudeMetres));
        var g = b.Graph; var n = UnitNormal(g, worldNormal);
        var tangent = g.Subtract(field.WorldGradient, g.Scale(n, g.Dot(field.WorldGradient, n)));
        var gain = g.Scale(freshSupport, g.Constant(amplitudeMetres));
        return UnitNormal(g, g.Subtract(n, g.Scale(tangent, gain)));
    }

    private static ShaderExpr<ShaderFloat3> UnitNormal(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> normal)
    {
        // Callback inputs must already be finite; this handles the zero-vector
        // clear-pixel case, not a way to silently repair invalid candidate data.
        var selected = g.Select(g.Less(g.Constant(1e-12f), g.Dot(normal, normal)), normal,
            g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        return g.Scale(selected, g.Pow(g.Max(g.Dot(selected, selected), g.Constant(1e-12f)), g.Constant(-.5f)));
    }
    private static ShaderExpr<ShaderFloat3> Vector(ShaderGraphBuilder g,
        ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> y, ShaderExpr<ShaderFloat> z)
        => g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), x), g.Scale(g.Constant(Vector3.UnitY), y)),
            g.Scale(g.Constant(Vector3.UnitZ), z));
    private static ShaderExpr<ShaderFloat> SmoothUnit(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> t)
        => g.Multiply(g.Multiply(t, t), g.Subtract(g.Constant(3f), g.Scale(t, g.Constant(2f))));
    private static ShaderExpr<ShaderFloat> SmoothUnitDerivative(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> t)
        => g.Scale(g.Multiply(t, g.Subtract(g.Constant(1f), t)), g.Constant(6f));

}
