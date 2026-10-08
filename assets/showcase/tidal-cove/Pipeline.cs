using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

/// <summary>The retained public recipe and its same-IR clock updates.</summary>
internal sealed partial class TidalCovePipeline
{
    internal const string DiagnosticEnvironment = "TIDAL_WATER_DIAGNOSTIC";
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
    internal const string MaterialProgram = "tidalSurface";
    internal const string SandProgram = "tidalSand";
    internal const string DetailProgram = "tidalDetailSurface";
    internal const string CoastFieldResource = "user-buffer-tidal-coast-field";
    internal const string CausticFieldResource = "user-buffer-tidal-fft-column-64";
    private readonly TidalCoveScene scene;
    private readonly bool underwater;
    private readonly VolumetricCloudDensityFactory cloudDensity;
    private VolumetricCloudLightingLutComposition? cloudLighting;
    private OceanFftFieldComposition? waves;
    private WaterFoamComposition? foam;
    private WaterCoastComposition? coast;
    private OceanInteractionComposition? interactions;
    private WaterSurfaceComposition? water;
    private RenderShaderDefinition? reflectionShader;
    private RenderShaderParameter<ShaderFloat>? reflectionTime;
    private readonly List<RenderShaderParameter<ShaderFloat>> waterDetailTimes = [];
    // One owned Data texture carries irregular patch and bubble structure; the existing Coast field owns coverage.
    internal const int FoamDetailResolution = 128;
    internal const uint FoamDetailSeed = 731;
    internal const float CoastFoamProduction = 3.2f, CoastFoamDecay = .55f, FoamStrength = .85f;
    private static readonly FoamDetailTexture FoamDetail = FoamDetailTexture.Create(FoamDetailResolution, FoamDetailSeed);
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
        diagnostic = ReadDiagnostic();
        if (ShadowDiagnostic && diagnostic != WaterSurfaceDiagnosticView.None)
            throw new InvalidOperationException("Select one of shadow visibility or water optics diagnostics.");
        if (underwater && diagnostic != WaterSurfaceDiagnosticView.None)
            throw new InvalidOperationException("TIDAL_WATER_DIAGNOSTIC: Air-side diagnostics require Surface mode.");
        cloudDensity = AtmosphereAppearance.CreateDensity(scene.Cloud);
    }

    internal static MaterialProgramBinding MaterialBinding(Vector3 emission, float sandWeight = 0,
        bool persistentWetness=false, bool detailed=false, RenderDirectionalShadow? causticShadow=null)
    {
        var binding=new MaterialProgramBinding(persistentWetness?SandProgram:detailed?DetailProgram:MaterialProgram,new Dictionary<string,float[]>(StringComparer.Ordinal)
        { ["tidalEmission"]=[emission.X,emission.Y,emission.Z],["tidalSandWeight"]=[sandWeight] });
        if (!persistentWetness) return binding;
        var fields = new Dictionary<string,RenderMaterialFieldBinding>
        { {"coastWetness",new(CoastFieldResource,128,128,TextureFilter.Linear,TextureAddress.Clamp)} };
        if (causticShadow is not null)
        {
            fields.Add("tidalCausticWaves",new(CausticFieldResource,64,64,TextureFilter.Linear,TextureAddress.Repeat));
            binding=binding.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"tidalCausticSun",causticShadow}});
        }
        return binding.WithFields(fields);
    }

    internal RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);
        // One immutable declaration is shared with the Scene's caustic Material and Deferred direct lighting.
        var shadow = c.DirectionalShadow(scene.SunShadow);

        waves = scene.Waves.ComposeFields(c, "tidal-fft", includeChoppyMetrics: false);
        interactions = OceanInteractionAuthoring.Build(c, "tidal-events", Events, InteractionOptions);
        var geometry = OceanGeometryAuthoring.Build(c, TidalCoveScene.WaterGrid, TidalCoveScene.WaterMesh,
            "tidal-geometry", CoastalBounds(), (b, uv) =>
        {
            return CoastalSample(b, uv, WorldTerrainHeightAuthoring.Bind(b, scene.Ground)).Surface;
        });
        if(!underwater)
        {
            coast=WaterFoamAuthoring.BuildCoast(c,"tidal-coast",FoamSource,GroundContact,new()
            { Foam=new(){Resolution=128,Origin=TidalCoveScene.WaterOrigin-new Vector3(32,0,28),Size=TidalCoveScene.WaterSize,
                MaximumFlowSpeed=Runup.MaximumFlowSpeed,ProductionRate=CoastFoamProduction,DecayRate=CoastFoamDecay,Boundary=WaterFoamBoundary.Clear,MaximumDeltaSeconds=.5f},
                WettingRate=8,DryingRate=.045f,ExportFlowField=true }, initialTime: 0, flowSource: (b, uv, world) => coastSamples[b].Flow);
            foam=coast.Foam;
        }
        RegisterMaterials(c);
        var layout = underwater ? RenderGBufferLayout.StandardHalf : RenderGBufferLayout.StandardHalfWithSurfaceUv;
        var view = c.Deferred("tidal-view", "world", "view", Lighting("tidalMainLighting", layout, shadow),
            memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("background", RenderSceneSelection.Exclude(1), Lighting("tidalBackgroundLighting", layout, shadow))]);
        if (ShadowDiagnostic) return view.Color;
        var background = view.Layers["background"];
        // These helpers read Color/Depth only. The public pair retains the selected Layer's named Depth.
        var backgroundScreen = new RenderForwardOutputs(background.Color, background.Depth);
        var sky = AtmosphereSkyAuthoring.Build(c, backgroundScreen, background.Color, "tidal-background", scene.Sky, scene.SolarDisc).Output;
        cloudLighting = VolumetricCloudLightingLutAuthoring.Build(c, "tidal-weather", scene.Cloud,
            new() { XSamples = 16, YSamples = 16, ZSamples = 32, SunSteps = 16 }, density: cloudDensity);
        // Static to-sun transmission is generated once; thirty-two view steps remain explicitly half resolution.
        var visibleCloud = VolumetricCloudLowResolutionAuthoring.Build(c, backgroundScreen, sky, "tidal-visible-cloud",
            new() { Medium = scene.Cloud, Steps = 32, MaxDistance = 220 },
            new() { DownsampleLevel = 1, RelativeDepthTolerance = .025f, UseComputePair = true },
            density: cloudDensity, lightingLut: cloudLighting, ambientRadiance: CloudAmbient).Output;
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
        var reflection = Reflection(c, view, background);
        waterDetailTimes.Clear();
        water = WaterSurfaceAuthoring.BuildAuthored(c, view, background, "tidal-water", new()
            {
                Normal = (b, point, normal) =>
                {
                    var detail = DetailNormal(b, point, normal); waterDetailTimes.Add(detail.Time);
                    return detail.Normal;
                },
                FoamCoverage = FoamAppearance,
                SurfaceCoverage = (b, point, normal) =>
                {
                    Native(b.Graph, "tidalFilmHeight", ShaderValueType.Float, ShaderSemantic.None,
                        [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p.y");
                    var height = b.Graph.Call<ShaderFloat>("tidalFilmHeight", null, ShaderValue.From(point));
                    return WaterFilmAuthoring.Coverage(b, height, OpticalGround(b).Sample(point), Film);
                },
                CompositeClearBackground = true,
                FallbackRadiance = FallbackGroundRadiance,
                RefractionEdgeFadeUv = .035f, RefractionRayErrorWorldUnits = .35f,
                DiagnosticView = diagnostic,
                RefractedFallbackOpticalPath = (b, point, incident, shadingNormal, direction, maximum) =>
                {
                    var ground = OpticalGround(b).Sample(point);
                    Native(b.Graph, "tidalGroundOpticalPath", ShaderValueType.Float, ShaderSemantic.None,
                        [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("h", ShaderValueType.Float),
                            new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("maximum", ShaderValueType.Float)],
                        "min(max(p.y-h,0.0)/max(-direction.y,0.08),maximum)");
                    return b.Graph.Call<ShaderFloat>("tidalGroundOpticalPath", null, ShaderValue.From(point),
                        ShaderValue.From(ground), ShaderValue.From(direction), ShaderValue.From(maximum));
                }
            }, accumulatedFoam: foam, signalLifetime: RenderResourceLifetime.FrameTransient, options: new()
            {
                Absorption = new(.28f, .07f, .018f), ScatteringColour = new(.012f, .15f, .24f),
                MaximumOpticalPath = 24, RefractionStrength = .65f,
                ShoreFoamDepth = .035f, CrestFoamSlope = .22f, CrestFoamWidth = .18f,
                FoamStrength = FoamStrength, FoamColour = new(.82f, .87f, .88f),
                ReflectionConvention = WaterReflectionConvention.IncidentRadiance
            }, reflection: reflection, backgroundColour: visibleCloud);
        // Clear-depth sky/Cloud uses the explicitly supplied same-View background in the existing water Color pass.
        var merged = water.Color;
        // A declared diagnostic composition bypasses appearance History so its binary masks remain readable.
        if (diagnostic != WaterSurfaceDiagnosticView.None) return merged;
        merged = ApplyAir(c, view, merged);
        // The optical signal's final read precedes Motion, permitting their explicit transient alias.
        var motion = GeometryDeformationMotionAuthoring.Build(c, view, TidalCoveScene.WaterMesh,
            "tidal-motion", geometry.Vertices, TidalCoveScene.WaterGrid.Width, TidalCoveScene.WaterGrid.Height,
            objectId: 1, motionLifetime: RenderResourceLifetime.FrameTransient);
        return TemporalSurfaceHistoryAuthoring.Build(c, view, merged, "tidal-temporal", motion.Motion,
            new() { HistoryWeight = .56f, NormalCosThreshold = .8f, DeviceDepthTolerance = .002f },
            appearanceConfidence: (b, current) => TemporalAppearanceAuthoring.ColorConfidence(b,
                current.CurrentColor, current.PreviousColor,
                new() { AbsoluteColorTolerance = .035f, RelativeColorTolerance = .2f, RejectionMultiplier = 3 })).Color;
    }

    private void RegisterMaterials(RenderAuthoringComposer c)
    {
        // Water, metal and emissive instances keep the plain program: no unused detail texture fetches.
        var plain = new RenderShaderBuilder(RenderShaderKind.Material);
        var plainSurface = plain.MaterialSurface();
        plain.Uniform("tidalSandWeight", 0f);
        c.Material(MaterialProgram, plain.BuildSurface("tidalSurfaceMain", plainSurface with
        { Emission = plain.Uniform("tidalEmission", Vector3.Zero, ShaderSemantic.LinearColor).Expression }));
        RegisterAppearanceMaterial(c, DetailProgram, false);
        if (coast is not null) RegisterAppearanceMaterial(c, SandProgram, true);
    }

    private void RegisterAppearanceMaterial(RenderAuthoringComposer c, string program, bool persistent)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var surface = b.MaterialSurface();
        var geometricNormal = surface.Normal;
        var world = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var sandWeight = b.Uniform("tidalSandWeight", persistent ? 1f : 0f).Expression;
        ShaderExpr<ShaderFloat> wet;
        if (persistent) wet = g.Multiply(coast!.SampleWetness(b, world), sandWeight);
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
        if(persistent)surface=ApplyCaustics(b,surface,world,geometricNormal);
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
        // Event slots are already accepted and fixed; only the declared clock changes each frame.
        if (interactions is not null) yield return new(interactions.PassId, interactions.Shader.WithParameter(interactions.Time, elapsed));
        if (foam is not null) yield return new(foam.PassId, foam.WithTime(elapsed));
        if (reflectionShader is not null && reflectionTime is not null)
            yield return new("user-tidal-reflection", reflectionShader.WithParameter(reflectionTime, elapsed));
        if (water is not null)
        {
            if (waterDetailTimes.Count != 2) throw new InvalidOperationException("Water appearance must declare both signal and composite clocks.");
            yield return new("user-" + water.SignalPassId, water.SignalShader.WithParameter(waterDetailTimes[0], elapsed));
            yield return new("user-" + water.CompositePassId, water.CompositeShader.WithParameter(waterDetailTimes[1], elapsed));
        }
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

    private RenderColor Reflection(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderDeferredLayerOutputs background)
    {
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var depth = g.SampleDepth(b.Depth("tidalReflectionDepth", source.Depth), uv);
        var bottomDepth = g.SampleDepth(b.Depth("tidalReflectionBottom", background.Depth), uv);
        var foreground = g.Less(depth, g.Constant(1f));
        var position = RenderViewShader.Reconstruct(g, uv, g.Select(foreground, depth, g.Constant(0f)));
        var geometricNormal = g.Select(foreground,
            g.SampleNormal(b.Normal("tidalReflectionNormal", source.Normal), uv),
            g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        // Keep the former half-normal normalization inside the two existing Detail functions.
        var detail = DetailNormal(b, position.WorldPosition, geometricNormal, normalizeBaseNormal: true); reflectionTime = detail.Time;
        var normal = detail.Normal;
        Native(g, "tidalReflect", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(i-2.0*dot(i,n)*n)*rsqrt(max(dot(i-2.0*dot(i,n)*n,i-2.0*dot(i,n)*n),1e-12))");
        var incoming = RenderViewShader.IncidentDirection(g, position.WorldPosition);
        var reflected = g.Call<ShaderFloat3>("tidalReflect", null, ShaderValue.From(incoming), ShaderValue.From(normal));
        Native(g, "tidalSunKernel", ShaderValueType.Float, ShaderSemantic.None,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("rough", ShaderValueType.Float)],
            "dot(n,sun)>0.0&&dot(n,-i)>0.0001?pow(rough,4.0)"
            + "/max(12.5663706144*max(dot(n,-i),0.0001)*pow(pow(dot(n,normalize(sun-i)),2.0)*(pow(rough,4.0)-1.0)+1.0,2.0),1e-8)"
            + "*(2.0*dot(n,-i)/max(dot(n,-i)+sqrt(pow(rough,4.0)+(1.0-pow(rough,4.0))*pow(dot(n,-i),2.0)),1e-6))"
            + "*(2.0*dot(n,sun)/max(dot(n,sun)+sqrt(pow(rough,4.0)+(1.0-pow(rough,4.0))*pow(dot(n,sun),2.0)),1e-6)):0.0");
        // An authored finite-band BRDF correction; not an exact second moment of the unbounded GGX NDF.
        var roughness = FilteredReflectionRoughness(g, position.WorldPosition, detail.Footprint);
        var sunKernel = g.Call<ShaderFloat>("tidalSunKernel", null, ShaderValue.From(normal), ShaderValue.From(incoming),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection)), ShaderValue.From(roughness));
        var incident = g.Add(g.Rgb(g.SampleCube(b.Cube("tidalReflectionSky", scene.Sky.Radiance), reflected, g.Constant(0f))),
            g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor), sunKernel));
        var cloud = CloudExpressions(b, new(position.WorldPosition, reflected, g.Constant(220f)));
        var reflectedWithCloud = VolumetricCloudShader.Composite(g, g.Compose(incident, g.Constant(1f)), cloud);
        var waterVisible = g.Select(position.Valid, g.Select(foreground, g.Less(depth, bottomDepth), g.Constant(false)), g.Constant(false));
        var screen = WaterSceneReflectionAuthoring.Trace(b,source,background,position,waterVisible,normal,roughness,
            new(){Steps=16,RefinementSteps=4,MaximumDistance=36,Thickness=.18f,MaximumRoughness=.8f},"tidalScene");
        var hybrid = WaterSceneReflectionAuthoring.BlendIncident(b,screen,g.Rgb(reflectedWithCloud));
        reflectionShader = b.Build("tidalEnvironmentReflection", g.Select(waterVisible, g.Compose(hybrid.Radiance,g.Constant(1f)),
            g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor)));
        return composer.Color("tidal-reflection", source.Color, reflectionShader);
    }

    private ShaderVolumetricCloudResult CloudExpressions(RenderShaderBuilder shader, ShaderVolumeFogRay ray)
    {
        var g = shader.Graph;
        var p = scene.Cloud; var minimum = g.Constant(p.LayerMinimum); var maximum = g.Constant(p.LayerMaximum);
        var values = new ShaderVolumetricCloudParameters(minimum, maximum, g.Constant(p.ExtinctionPerWorldUnit),
            g.Constant(p.SingleScatteringAlbedo), g.Constant(p.SunDirection), g.Constant(p.SolarIrradiance),
            g.Constant(p.Anisotropy), g.Constant(p.Coverage));
        var table = cloudLighting!.Bind(shader, "tidalCloudLighting");
        // Both views use the same density and incident Sky light. Reflection retains sixteen steps as an explicit cost choice.
        return VolumetricCloudShader.Integrate(g, ray, values, cloudDensity(shader), compactDeclarations: true, steps: 16,
            selfTransmission: point => VolumetricCloudLightingLutShader.Transmittance(g, table, point,
                minimum, maximum, cloudLighting.Settings), ambientRadiance: CloudAmbient(shader));
    }

    private VolumetricCloudAmbientRadianceBuilder CloudAmbient(RenderShaderBuilder shader)
    {
        var ambient = shader.Uniform("tidalCloudSkyAmbient", scene.CloudAmbientRadiance);
        return _ => ambient.Expression;
    }

    private static readonly Vector4[] RippleSpectrum =
        [new(5.7f, 7.1f, 6.2f, .024f), new(-7.9f, 3.8f, 6.8f, .023f),
         new(2.1f, -10.3f, 7.9f, .022f), new(12.7f, 2.6f, 8.6f, .021f),
         new(-11.3f, -8.1f, 9.2f, .020f), new(16.9f, -10.1f, 10.7f, .018f),
         new(-8.7f, 26.3f, 12.6f, .016f), new(38.1f, 17.3f, 15.4f, .014f)];

    private static ShaderExpr<ShaderFloat> FilteredReflectionRoughness(ShaderGraphBuilder g,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> footprint)
    {
        var fromEye = g.Subtract(point, RenderViewShader.Eye(g));
        var distance = g.Pow(g.Dot(fromEye, fromEye), g.Constant(.5f));
        var roughness = g.Lerp(g.Constant(.105f), g.Constant(.19f), g.Saturate(g.Divide(distance, g.Constant(60f))));
        var lostVariance = g.Constant(0f);
        foreach (var wave in RippleSpectrum)
        {
            var exponent = g.Multiply(g.Multiply(g.Constant(-(wave.X * wave.X + wave.Y * wave.Y)), footprint), footprint);
            var variance = g.Multiply(g.Constant(.5f * .535f * wave.W * wave.W), g.Subtract(g.Constant(1f), g.Exp(exponent)));
            lostVariance = g.Add(lostVariance, variance);
        }
        return g.Pow(g.Saturate(g.Add(g.Pow(roughness, g.Constant(4f)), g.Multiply(lostVariance, g.Constant(.35f)))), g.Constant(.25f));
    }

    private static (ShaderExpr<ShaderFloat3> Normal, RenderShaderParameter<ShaderFloat> Time,
        ShaderExpr<ShaderFloat> Footprint) DetailNormal(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> normal, bool normalizeBaseNormal = false)
    {
        var g = b.Graph; var time = b.HistoryClockUniform("tidalDetailTime", 0f);
        string baseNormal = normalizeBaseNormal ? "(n*rsqrt(max(dot(n,n),1e-12)))" : "n";
        Native(g, "tidalRippleFootprint", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("texel", ShaderValueType.Float2)],
            "length(p-eye)*texel.y*1.04/max(abs(dot(normalize(eye-p)," + baseNormal + ")),0.13)");
        var footprint = g.Call<ShaderFloat>("tidalRippleFootprint", null, ShaderValue.From(point),
            ShaderValue.From(RenderViewShader.Eye(g)), ShaderValue.From(normal), ShaderValue.From(RenderViewShader.TexelSize(g)));
        Native(g, "tidalRippleSlope", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("time", ShaderValueType.Float),
                new("wave", ShaderValueType.Float4), new("footprint", ShaderValueType.Float)],
            "wave.w*normalize(wave.xy)*cos(dot(p.xz,wave.xy)-wave.z*time+dot(wave.xy,float2(0.71,0.29))"
            + "+1.35*sin(dot(p.xz,float2(0.43,0.58))+time*0.11)+0.7*sin(dot(p.xz,float2(-0.79,0.36))-time*0.09))"
            + "*(0.7+0.3*sin(p.x*0.52+time*0.13)*sin(p.z*0.63-time*0.07))"
            + "*exp(-0.5*dot(wave.xy,wave.xy)*footprint*footprint)");
        // Independent capillary/ripple normals; the screen footprint fades wavelengths that cannot be resolved.
        var slope = g.Constant(Vector2.Zero);
        foreach (var wave in RippleSpectrum)
        {
            var component = g.Constant(wave);
            slope = g.Add(slope, g.Call<ShaderFloat2>("tidalRippleSlope", null, ShaderValue.From(point),
                ShaderValue.From(time.Expression), ShaderValue.From(component), ShaderValue.From(footprint)));
        }
        Native(g, "tidalRippleNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("slope", ShaderValueType.Float2)],
            "normalize(" + baseNormal + "+float3(-slope.x,0.0,-slope.y)*max(" + baseNormal + ".y,0.0))");
        return (g.Call<ShaderFloat3>("tidalRippleNormal", null, ShaderValue.From(normal), ShaderValue.From(slope)), time, footprint);
    }

    private ShaderExpr<ShaderFloat> FoamAppearance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        var g = b.Graph;
        var time = b.RequireParameter<ShaderFloat>("tidalDetailTime");
        var flow = coast!.SampleFlow(b, point, "tidalFoamFlow");
        // Compute has no implicit screen derivatives: reuse the explicitly authored grazing-angle footprint.
        var footprint = g.Call<ShaderFloat>("tidalRippleFootprint", null, ShaderValue.From(point),
            ShaderValue.From(RenderViewShader.Eye(g)), ShaderValue.From(normal), ShaderValue.From(RenderViewShader.TexelSize(g)));
        return WaterFoamDetailAuthoring.Bind(b, FoamDetail, "tidalFoamDetail")
            .SampleCoverage(point, coverage, flow, time.Expression, footprint, FoamDetailSettings);
    }

    private ShaderExpr<ShaderFloat> FoamSource(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> fieldUv, ShaderExpr<ShaderFloat3> world)
    {
        var g = b.Graph; var settings = scene.Waves.Settings;
        var terrain = WorldTerrainHeightAuthoring.Bind(b, scene.Ground);
        var worldUv = WorldUv(b, world); var parameterUv = worldUv;
        var spatial = b.Buffer("foamInverseSpatial", waves!.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        Native(g, "coastInverse", ShaderValueType.Float2, ShaderSemantic.None,
            [new("worldUv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("f", ShaderValueType.Float)],
            "worldUv-f*data.yz*" + settings.Choppiness.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "/float2(64.0,56.0)");
        for (int i = 0; i < 6; i++)
        {
            var factor = Taper(b, terrain.Sample(Rest(b, parameterUv)));
            var data = g.Sample(spatial, g.Add(parameterUv, g.Constant(new Vector2(.5f / settings.Resolution))), g.Constant(0f));
            parameterUv = g.Call<ShaderFloat2>("coastInverse", null, ShaderValue.From(worldUv), ShaderValue.From(data), ShaderValue.From(factor));
        }
        var surface = CoastalSample(b, parameterUv, terrain, world);
        coastSamples[b] = surface.Contact;
        Native(g, "coastFoamSource", ShaderValueType.Float, ShaderSemantic.None,
            [new("state", ShaderValueType.Float4), new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3),
                new("events", ShaderValueType.Float4)],
            "1.0-(1.0-state.w*smoothstep(0.015,0.06,state.y)*(1.0-smoothstep(0.08,0.38,state.y))"
            + "*saturate(0.2+abs(state.z)*0.35))*(1.0-saturate((1.0-(tx.x*tz.z-tx.z*tz.x))/0.09))*(1.0-events.w)");
        return g.Call<ShaderFloat>("coastFoamSource", null, ShaderValue.From(surface.Contact.Signal),
            ShaderValue.From(surface.Surface.TangentX), ShaderValue.From(surface.Surface.TangentZ), ShaderValue.From(surface.Events));
    }

    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] arguments, string expression, ShaderStage[]? stages = null)
        => g.EnsureNative(new(name, type, semantic, arguments, expression, stages ?? [ShaderStage.Compute], ["float32"])
        { Source = new("<TidalCovePipeline>", Symbol: name) });
}
