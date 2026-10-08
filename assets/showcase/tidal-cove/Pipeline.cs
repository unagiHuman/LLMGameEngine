using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>The retained public recipe and its same-IR clock updates.</summary>
internal sealed class TidalCovePipeline
{
    internal const string MaterialProgram = "tidalSurface";
    internal const string SandProgram = "tidalSand";
    internal const string CoastFieldResource = "user-buffer-tidal-coast-field";
    private readonly TidalCoveScene scene;
    private readonly bool underwater;
    private readonly VolumetricCloudDensityFactory cloudDensity;
    private VolumetricCloudLightingLutComposition? cloudLighting;
    private OceanFftFieldComposition? waves;
    private WaterFoamComposition? foam;
    private WaterCoastComposition? coast;
    private readonly Dictionary<RenderShaderBuilder,ShaderExpr<ShaderFloat3>> coastSurfaces=[];
    private OceanInteractionComposition? interactions;
    private WaterSurfaceComposition? water;
    private RenderShaderDefinition? reflectionShader;
    private RenderShaderParameter<ShaderFloat>? reflectionTime;
    private readonly List<RenderShaderParameter<ShaderFloat>> waterDetailTimes = [];
    private readonly HashSet<ShaderGraphBuilder> cloudDensityGraphs = [];
    private readonly Dictionary<ShaderGraphBuilder, (ShaderExpr<ShaderFloat> Frequency, ShaderExpr<ShaderFloat3> Offset)[]> cloudNoiseLattices = [];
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
        cloudDensity = shader => point => CloudDensity(shader.Graph, point);
    }

    internal static MaterialProgramBinding MaterialBinding(Vector3 emission, float sandWeight = 0,bool persistentWetness=false)
    {
        var binding=new MaterialProgramBinding(persistentWetness?SandProgram:MaterialProgram,new Dictionary<string,float[]>(StringComparer.Ordinal)
        { ["tidalEmission"]=[emission.X,emission.Y,emission.Z],["tidalSandWeight"]=[sandWeight] });
        return persistentWetness?binding.WithFields(new Dictionary<string,RenderMaterialFieldBinding>{{"coastWetness",new(CoastFieldResource,128,128,TextureFilter.Linear,TextureAddress.Clamp)}}):binding;
    }

    internal RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);
        var sun = scene.Lighting.Lights.Single(light => light.Id == "sun");
        // Fixed world coverage contains the bay and its casters throughout the camera's bounded walk.
        var shadowCenter = new Vector3(0, 0, -10);
        var shadowProjection = Matrix4x4.CreateOrthographic(110, 100, 1, 180);
        shadowProjection.M22 *= -1;
        var shadow = c.DirectionalShadow("tidal-sun", "world", sun,
            Matrix4x4.CreateLookAt(shadowCenter + sun.DirectionToLight * 90, shadowCenter, Vector3.UnitY) * shadowProjection,
            2048, depthBias: .0006f, pcfRadius: 1);

        waves = scene.Waves.ComposeFields(c, "tidal-fft", includeChoppyMetrics: false);
        interactions = OceanInteractionAuthoring.Build(c, "tidal-events", Events, InteractionOptions);
        var geometry = OceanGeometryAuthoring.Build(c, TidalCoveScene.WaterGrid, TidalCoveScene.WaterMesh,
            "tidal-geometry", InteractionOptions.ExpandBounds(scene.Waves.Bounds), (b, uv) =>
        {
            var g = b.Graph;
            Native(g, "tidalRest", ShaderValueType.Float3, ShaderSemantic.None,
                [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3)],
                "origin+float3((uv.x-0.5)*size.x,0.0,(uv.y-0.5)*size.y)");
            Native(g, "tidalWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                [new("local", ShaderValueType.Float3)], "local");
            var rest = g.Call<ShaderFloat3>("tidalRest", null, ShaderValue.From(uv),
                ShaderValue.From(g.Constant(TidalCoveScene.WaterSize)), ShaderValue.From(g.Constant(TidalCoveScene.WaterOrigin)));
            var world = g.Call<ShaderFloat3>("tidalWorld", null, ShaderValue.From(rest));
            var surface = WorldBathymetryAuthoring.AttenuateSurface(b, scene.Bathymetry, world,
                waves.SampleSurface(b, uv), rest, fullWaveDepth: 2.4f);
            // The interaction field is sampled at current displaced XZ. Its derivatives update both tangents.
            Native(g, "tidalEventUv", ShaderValueType.Float2, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3)], "(p.xz-float2(-32.0,-40.0))/float2(64.0,56.0)");
            Native(g, "tidalEventHeight", ShaderValueType.Float, ShaderSemantic.None,
                [new("signal", ShaderValueType.Float4)], "signal.x");
            Native(g, "tidalEventTangent", ShaderValueType.Float3, ShaderSemantic.None,
                [new("t", ShaderValueType.Float3), new("signal", ShaderValueType.Float4)],
                "t+float3(0.0,dot(t.xz,signal.yz),0.0)");
            var signal = g.Sample(b.Buffer("eventSurface", interactions.Field, TextureFilter.Linear, TextureAddress.Clamp),
                g.Call<ShaderFloat2>("tidalEventUv", null, ShaderValue.From(surface.Position)), g.Constant(0f));
            return new(g.Add(surface.Position, g.Scale(g.Constant(Vector3.UnitY),
                    g.Call<ShaderFloat>("tidalEventHeight", null, ShaderValue.From(signal)))),
                g.Call<ShaderFloat3>("tidalEventTangent", null, ShaderValue.From(surface.TangentX), ShaderValue.From(signal)),
                g.Call<ShaderFloat3>("tidalEventTangent", null, ShaderValue.From(surface.TangentZ), ShaderValue.From(signal)));
        });
        if(!underwater)
        {
            coast=WaterFoamAuthoring.BuildCoast(c,"tidal-coast",FoamSource,GroundContact,new()
            { Foam=new(){Resolution=128,Origin=TidalCoveScene.WaterOrigin-new Vector3(32,0,28),Size=TidalCoveScene.WaterSize,
                Flow=new(.07f,.035f),ProductionRate=1.5f,DecayRate=.95f,Boundary=WaterFoamBoundary.Clear,MaximumDeltaSeconds=.5f},
                WettingRate=8,DryingRate=.045f });
            foam=coast.Foam;
        }
        RegisterMaterials(c);
        var layout = underwater ? RenderGBufferLayout.StandardHalf : RenderGBufferLayout.StandardHalfWithSurfaceUv;
        var view = c.Deferred("tidal-view", "world", "view", Lighting("tidalMainLighting", layout, shadow),
            memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("background", RenderSceneSelection.Exclude(1), Lighting("tidalBackgroundLighting", layout, shadow))]);
        var background = view.Layers["background"];
        // These helpers read Color/Depth only. The public pair retains the selected Layer's named Depth.
        var backgroundScreen = new RenderForwardOutputs(background.Color, background.Depth);
        var sky = AtmosphereSkyAuthoring.Build(c, backgroundScreen, background.Color, "tidal-background", scene.Sky).Output;
        cloudLighting = VolumetricCloudLightingLutAuthoring.Build(c, "tidal-weather", scene.Cloud,
            new() { XSamples = 16, YSamples = 8, ZSamples = 32, SunSteps = 8 }, density: cloudDensity);
        // Static to-sun transmission is generated once; the sixteen-step camera integration is explicitly half resolution.
        var visibleCloud = VolumetricCloudLowResolutionAuthoring.Build(c, backgroundScreen, sky, "tidal-visible-cloud",
            new() { Medium = scene.Cloud, Steps = 16, MaxDistance = 220 },
            new() { DownsampleLevel = 1, RelativeDepthTolerance = .025f, UseComputePair = true },
            density: cloudDensity, lightingLut: cloudLighting).Output;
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
                RefractionEdgeFadeUv = .035f, RefractionRayErrorWorldUnits = .35f
            }, accumulatedFoam: foam, signalLifetime: RenderResourceLifetime.FrameTransient, options: new()
            {
                Absorption = new(.28f, .07f, .018f), ScatteringColour = new(.012f, .15f, .24f),
                MaximumOpticalPath = 24, RefractionStrength = .65f,
                ShoreFoamDepth = .035f, CrestFoamSlope = .22f, CrestFoamWidth = .18f,
                FoamStrength = .35f, FoamColour = new(.82f, .87f, .88f),
                ReflectionConvention = WaterReflectionConvention.IncidentRadiance
            }, reflection: reflection, backgroundColour: visibleCloud);
        // Main G-buffer clear pixels are zero. Merge the same-View sky after the air-side optical composite.
        var merge = new RenderShaderBuilder(); var mg = merge.Graph;
        var pixel = mg.Input<ShaderFloat2>("uv"); var colour = mg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = mg.SampleDepth(merge.Depth("coastDepth", view.Depth), pixel);
        var backgroundColour = mg.Sample(merge.Color("coastSky", visibleCloud), pixel, mg.Constant(0f));
        var merged = c.Color("tidal-sky-merge", water.Color, merge.Build("tidalSkyMerge", mg.Select(mg.Less(depth, mg.Constant(1f)), colour, backgroundColour)));
        // The optical signal's final read precedes Motion, permitting their explicit transient alias.
        var motion = GeometryDeformationMotionAuthoring.Build(c, view, TidalCoveScene.WaterMesh,
            "tidal-motion", geometry.Vertices, TidalCoveScene.WaterGrid.Width, TidalCoveScene.WaterGrid.Height,
            objectId: 1, motionLifetime: RenderResourceLifetime.FrameTransient);
        return TemporalSurfaceHistoryAuthoring.Build(c, view, merged, "tidal-temporal", motion.Motion,
            new() { HistoryWeight = .56f, NormalCosThreshold = .8f, DeviceDepthTolerance = .002f }).Color;
    }

    private void RegisterMaterials(RenderAuthoringComposer c)
    {
        var material = new RenderShaderBuilder(RenderShaderKind.Material);
        var materialGraph = material.Graph;
        var materialSurface = material.MaterialSurface();
        var materialWorld = materialGraph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var sandWeight = material.Uniform("tidalSandWeight", 0f);
        Native(materialGraph, "tidalDampSand", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("sand", ShaderValueType.Float)],
            "sand*saturate((0.27-p.y)/0.32)", [ShaderStage.Fragment]);
        var damp = materialGraph.Call<ShaderFloat>("tidalDampSand", null,
            ShaderValue.From(materialWorld), ShaderValue.From(sandWeight.Expression));
        Native(materialGraph, "tidalSandColour", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("base", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("wet", ShaderValueType.Float)],
            "float4(base.rgb*lerp(1.0,0.53,wet),base.a)", [ShaderStage.Fragment]);
        Native(materialGraph, "tidalSandRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("rough", ShaderValueType.Float), new("wet", ShaderValueType.Float)],
            "lerp(rough,0.31,wet)", [ShaderStage.Fragment]);
        // A damp tide line is authored into the material; persistent wetting/drying needs a separate field.
        c.Material(MaterialProgram, material.BuildSurface("tidalSurfaceMain", materialSurface with
        {
            BaseColor = materialGraph.Call<ShaderFloat4>("tidalSandColour", null,
                ShaderValue.From(materialSurface.BaseColor), ShaderValue.From(damp)),
            Roughness = materialGraph.Call<ShaderFloat>("tidalSandRoughness", null,
                ShaderValue.From(materialSurface.Roughness), ShaderValue.From(damp)),
            Emission = material.Uniform("tidalEmission", Vector3.Zero, ShaderSemantic.LinearColor).Expression
        }));

        if(coast is null)return;
        var sand=new RenderShaderBuilder(RenderShaderKind.Material);var g=sand.Graph;var surface=sand.MaterialSurface();
        var world=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);
        var wet=g.Multiply(coast.SampleWetness(sand,world),sand.Uniform("tidalSandWeight",1f).Expression);
        Native(g,"tidalWetSandColour",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("base",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("wet",ShaderValueType.Float)],"float4(base.rgb*lerp(1.0,0.53,wet),base.a)",[ShaderStage.Fragment]);
        Native(g,"tidalWetSandRoughness",ShaderValueType.Float,ShaderSemantic.None,
            [new("rough",ShaderValueType.Float),new("wet",ShaderValueType.Float)],"lerp(rough,0.27,wet)",[ShaderStage.Fragment]);
        c.Material(SandProgram,sand.BuildSurface("tidalWetSandMain",surface with
        {BaseColor=g.Call<ShaderFloat4>("tidalWetSandColour",null,ShaderValue.From(surface.BaseColor),ShaderValue.From(wet)),
            Roughness=g.Call<ShaderFloat>("tidalWetSandRoughness",null,ShaderValue.From(surface.Roughness),ShaderValue.From(wet)),
            Emission=sand.Uniform("tidalEmission",Vector3.Zero,ShaderSemantic.LinearColor).Expression}));
    }

    private ShaderExpr<ShaderFloat> GroundContact(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat3> world)
    {
        // Same inverse/attenuated water height as the foam source; signed ground height remains a game-side field.
        var g=b.Graph;var surface=coastSurfaces[b];
        Native(g,"tidalGroundHeight",ShaderValueType.Float,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "clamp((p.z-(2.5+0.011*p.x*p.x+1.1*sin(p.x*0.18)))*0.17,-7.0,2.3)+0.045*sin(p.x*0.7)*sin(p.z*0.52)");
        var ground=g.Call<ShaderFloat>("tidalGroundHeight",null,ShaderValue.From(world));
        Native(g,"tidalGroundContact",ShaderValueType.Float,ShaderSemantic.None,[new("water",ShaderValueType.Float3),new("height",ShaderValueType.Float)],
            "saturate((water.y-height+0.015)/0.03)");
        return g.Call<ShaderFloat>("tidalGroundContact",null,ShaderValue.From(surface),ShaderValue.From(ground));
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
        Native(g, "tidalUnitNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], "n*rsqrt(max(dot(n,n),1e-12))");
        var geometricNormal = g.Select(foreground,
            g.Call<ShaderFloat3>("tidalUnitNormal", null, ShaderValue.From(g.SampleNormal(b.Normal("tidalReflectionNormal", source.Normal), uv))),
            g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        var detail = DetailNormal(b, position.WorldPosition, geometricNormal); reflectionTime = detail.Time;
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
        Native(g, "tidalDistanceRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "lerp(0.105,0.19,saturate(length(p-eye)/60.0))");
        var roughness = g.Call<ShaderFloat>("tidalDistanceRoughness", null,
            ShaderValue.From(position.WorldPosition), ShaderValue.From(RenderViewShader.Eye(g)));
        var sunKernel = g.Call<ShaderFloat>("tidalSunKernel", null, ShaderValue.From(normal), ShaderValue.From(incoming),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection)), ShaderValue.From(roughness));
        var incident = g.Add(g.Rgb(g.SampleCube(b.Cube("tidalReflectionSky", scene.Sky.Radiance), reflected, g.Constant(0f))),
            g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor), sunKernel));
        var cloud = CloudExpressions(b, new(position.WorldPosition, reflected, g.Constant(220f)));
        var reflectedWithCloud = VolumetricCloudShader.Composite(g, g.Compose(incident, g.Constant(1f)), cloud);
        var waterVisible = g.Select(position.Valid, g.Select(foreground, g.Less(depth, bottomDepth), g.Constant(false)), g.Constant(false));
        reflectionShader = b.Build("tidalEnvironmentReflection", g.Select(waterVisible, reflectedWithCloud,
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
        // Eight reflected-ray cloud segments are the explicit cost choice; visible clouds retain sixteen.
        return VolumetricCloudShader.Integrate(g, ray, values, cloudDensity(shader), steps: 8,
            selfTransmission: point => VolumetricCloudLightingLutShader.Transmittance(g, table, point,
                minimum, maximum, cloudLighting.Settings));
    }

    private ShaderExpr<ShaderFloat> CloudDensity(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> point)
    {
        if (cloudDensityGraphs.Add(g))
        {
            static string Puff(string center, string radius)
            {
                string q = "(p-float3(" + center + "))/float3(" + radius + ")";
                return "(1.0-dot(" + q + "," + q + "))";
            }
            const string samplePoint = "(p*frequency+offset)";
            string fraction = "frac(" + samplePoint + ")";
            string smooth = "(" + fraction + "*" + fraction + "*(3.0-2.0*" + fraction + "))";
            string HashCorner(string corner)
                => "frac(sin(dot(cell+float3(" + corner
                    + "),float3(127.1,311.7,74.7)))*43758.5453)";
            Native(g, "tidalCloudCell", ShaderValueType.Float3, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("frequency", ShaderValueType.Float), new("offset", ShaderValueType.Float3)],
                "floor" + samplePoint);
            Native(g, "tidalCloudWeight", ShaderValueType.Float3, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("frequency", ShaderValueType.Float), new("offset", ShaderValueType.Float3)], smooth);
            string lower = "lerp(lerp(" + HashCorner("0,0,0") + "," + HashCorner("1,0,0") + ",weight.x),lerp("
                + HashCorner("0,1,0") + "," + HashCorner("1,1,0") + ",weight.x),weight.y)";
            string upper = "lerp(lerp(" + HashCorner("0,0,1") + "," + HashCorner("1,0,1") + ",weight.x),lerp("
                + HashCorner("0,1,1") + "," + HashCorner("1,1,1") + ",weight.x),weight.y)";
            Native(g, "tidalCloudNoise", ShaderValueType.Float, ShaderSemantic.None,
                [new("cell", ShaderValueType.Float3), new("weight", ShaderValueType.Float3)],
                "lerp(" + lower + "," + upper + ",weight.z)");
            // Noise adds larger lobes, small edge erosion and height variation to the three cumulus groups.
            string shape = "max(max(" + Puff("-38.0,29.0,-61.0", "18.0,9.0,14.0") + ","
                + Puff("32.0,28.0,-79.0", "19.0,10.0,15.0") + "),"
                + Puff("-4.0,32.0,-103.0", "23.0,7.0,13.0") + ")";
            Native(g, "tidalCumulusDensity", ShaderValueType.Float, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("low", ShaderValueType.Float),
                    new("medium", ShaderValueType.Float), new("high", ShaderValueType.Float)],
                "saturate((" + shape + "*0.8+(low-0.5)*0.9+(medium-0.5)*0.42-0.08)*2.8)"
                + "*smoothstep(0.25,0.55,high+" + shape + "*0.6)*smoothstep(21.0,25.0,p.y)");
            // All ray and sun samples share these six constant nodes, retaining the owned package's size budget.
            cloudNoiseLattices.Add(g, [(g.Constant(.07f), g.Constant(new Vector3(3.1f, 1.7f, 7.3f))),
                (g.Constant(.17f), g.Constant(new Vector3(1.2f, 6.3f, 2.4f))),
                (g.Constant(.38f), g.Constant(new Vector3(5.8f, 3.2f, 8.6f)))]);
        }
        var lattice = cloudNoiseLattices[g];
        ShaderExpr<ShaderFloat> Noise(int index)
        {
            var cell = g.Call<ShaderFloat3>("tidalCloudCell", null, ShaderValue.From(point),
                ShaderValue.From(lattice[index].Frequency), ShaderValue.From(lattice[index].Offset));
            var weight = g.Call<ShaderFloat3>("tidalCloudWeight", null, ShaderValue.From(point),
                ShaderValue.From(lattice[index].Frequency), ShaderValue.From(lattice[index].Offset));
            return g.Call<ShaderFloat>("tidalCloudNoise", null, ShaderValue.From(cell), ShaderValue.From(weight));
        }
        return g.Call<ShaderFloat>("tidalCumulusDensity", null, ShaderValue.From(point),
            ShaderValue.From(Noise(0)), ShaderValue.From(Noise(1)), ShaderValue.From(Noise(2)));
    }

    private static (ShaderExpr<ShaderFloat3> Normal, RenderShaderParameter<ShaderFloat> Time) DetailNormal(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> normal)
    {
        var g = b.Graph; var time = b.HistoryClockUniform("tidalDetailTime", 0f);
        Native(g, "tidalRippleFootprint", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("texel", ShaderValueType.Float2)],
            "length(p-eye)*texel.y*1.04/max(abs(dot(normalize(eye-p),n)),0.13)");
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
        Vector4[] spectrum = [new(6.0f, 6.3f, 6.2f, .050f), new(-7.3f, 4.2f, 6.8f, .050f),
            new(1.8f, -10.8f, 7.9f, .050f), new(11.6f, 1.9f, 8.6f, .049f),
            new(-10.8f, -7.3f, 9.2f, .047f), new(15.8f, -9.8f, 10.7f, .042f),
            new(-9.2f, 25.1f, 12.6f, .035f), new(37.2f, 18.3f, 15.4f, .028f)];
        var slope = g.Constant(Vector2.Zero);
        foreach (var wave in spectrum)
            slope = g.Add(slope, g.Call<ShaderFloat2>("tidalRippleSlope", null, ShaderValue.From(point),
                ShaderValue.From(time.Expression), ShaderValue.From(g.Constant(wave)), ShaderValue.From(footprint)));
        Native(g, "tidalRippleNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("slope", ShaderValueType.Float2)],
            "normalize(n+float3(-slope.x,0.0,-slope.y)*max(n.y,0.0))");
        return (g.Call<ShaderFloat3>("tidalRippleNormal", null, ShaderValue.From(normal), ShaderValue.From(slope)), time);
    }

    private static ShaderExpr<ShaderFloat> FoamAppearance(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        var g = b.Graph;
        var time = b.RequireParameter<ShaderFloat>("tidalDetailTime");
        Native(g, "tidalFoamLace", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("time", ShaderValueType.Float), new("coverage", ShaderValueType.Float)],
            "coverage*(0.2+0.8*smoothstep(0.28,0.85,abs(sin(p.x*7.1-time*0.22+cos(p.z*3.9))"
            + "+sin(p.z*6.7+time*0.14+sin(p.x*2.8)))*0.5))");
        return g.Call<ShaderFloat>("tidalFoamLace", null, ShaderValue.From(point), ShaderValue.From(time.Expression), ShaderValue.From(coverage));
    }

    private ShaderExpr<ShaderFloat> FoamSource(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> fieldUv, ShaderExpr<ShaderFloat3> world)
    {
        var g = b.Graph; var settings = scene.Waves.Settings;
        var bathymetry = WorldBathymetryAuthoring.Bind(b, scene.Bathymetry);
        Native(g, "tidalFoamWorldUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "(p.xz-float2(0.0,-12.0))/float2(64.0,56.0)+0.5");
        Native(g, "tidalFoamRest", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("uv", ShaderValueType.Float2)], "float3((uv.x-0.5)*64.0,0.0,-12.0+(uv.y-0.5)*56.0)");
        Native(g, "tidalFoamLocal", ShaderValueType.Float3, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p");
        Native(g, "tidalFoamInverse", ShaderValueType.Float2, ShaderSemantic.None,
            [new("worldUv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("factor", ShaderValueType.Float), new("lambda", ShaderValueType.Float)],
            "worldUv-factor*lambda*data.yz/float2(64.0,56.0)");
        var worldUv = g.Call<ShaderFloat2>("tidalFoamWorldUv", null, ShaderValue.From(world));
        var parameterUv = worldUv;
        var spatial = b.Buffer("foamInverseSpatial", waves!.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
        var center = g.Constant(new Vector2(.5f / settings.Resolution));
        // Six bounded steps keep the compiled expression inside the existing Shader package cap.
        // The final residual and positive-Jacobian checks remain authoritative for the actual coast mapping.
        for (int i = 0; i < 6; i++)
        {
            var rest = g.Call<ShaderFloat3>("tidalFoamRest", null, ShaderValue.From(parameterUv));
            var factor = WorldBathymetryAuthoring.WaveAttenuation(g, bathymetry.Sample(rest), 0, 2.4f);
            var data = g.Sample(spatial, g.Add(parameterUv, center), g.Constant(0f));
            parameterUv = g.Call<ShaderFloat2>("tidalFoamInverse", null, ShaderValue.From(worldUv), ShaderValue.From(data),
                ShaderValue.From(factor), ShaderValue.From(g.Constant(settings.Choppiness)));
        }
        var finalWorldRest = g.Call<ShaderFloat3>("tidalFoamRest", null, ShaderValue.From(parameterUv));
        var localRest = g.Call<ShaderFloat3>("tidalFoamLocal", null, ShaderValue.From(finalWorldRest));
        var surface = WorldBathymetryAuthoring.AttenuateSurface(bathymetry, finalWorldRest,
            waves.SampleSurface(b, parameterUv, "foamCoast"), localRest, fullWaveDepth: 2.4f);
        Native(g, "tidalCoastCompression", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3), new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3), new("depth", ShaderValueType.Float), new("texelsPerWorld", ShaderValueType.Float2)],
            "all(abs(p.xz-world.xz)*texelsPerWorld<=0.05)&&tx.x*tz.z-tx.z*tz.x>0.0"
            + "?(depth>0.0?saturate((1.0-(tx.x*tz.z-tx.z*tz.x))/0.09):0.0):asfloat(2143289344)");
        var waterDepth = bathymetry.Sample(world);
        var compression = g.Call<ShaderFloat>("tidalCoastCompression", null, ShaderValue.From(surface.Position), ShaderValue.From(world),
            ShaderValue.From(surface.TangentX), ShaderValue.From(surface.TangentZ), ShaderValue.From(waterDepth),
            ShaderValue.From(g.Constant(new Vector2(settings.Resolution / TidalCoveScene.WaterSize.X, settings.Resolution / TidalCoveScene.WaterSize.Y))));
        Native(g, "tidalShoreArrival", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("surface", ShaderValueType.Float3),
                new("depth", ShaderValueType.Float), new("time", ShaderValueType.Float)],
            "(depth>0.015&&depth<0.34?saturate(1.0-abs(depth-(0.12+0.06*sin(p.x*0.24-time*0.9)))/0.115)"
            + "*saturate(0.35+surface.y*18.0+0.35*sin(p.x*0.24-time*0.9))"
            + "*smoothstep(-0.18,0.42,sin(p.x*1.8+sin(p.z*2.1))+0.45*sin(p.z*3.3-p.x*0.7)):0.0)");
        var shore = g.Call<ShaderFloat>("tidalShoreArrival", null, ShaderValue.From(world), ShaderValue.From(surface.Position),
            ShaderValue.From(waterDepth), ShaderValue.From(b.RequireParameter<ShaderFloat>("waterFoamTime").Expression));
        Native(g, "tidalEventFoam", ShaderValueType.Float, ShaderSemantic.None,
            [new("signal", ShaderValueType.Float4)], "signal.w");
        Native(g, "tidalFoamUnion", ShaderValueType.Float, ShaderSemantic.None,
            [new("a", ShaderValueType.Float), new("b", ShaderValueType.Float), new("c", ShaderValueType.Float)], "1.0-(1.0-a)*(1.0-b)*(1.0-c)");
        var signal = g.Sample(b.Buffer("eventWorldFoam", interactions!.Field, TextureFilter.Linear, TextureAddress.Clamp), fieldUv, g.Constant(0f));
        Native(g,"tidalCoastEventHeight",ShaderValueType.Float3,ShaderSemantic.None,[new("p",ShaderValueType.Float3),new("eventData",ShaderValueType.Float4)],"p+float3(0.0,eventData.x,0.0)");
        coastSurfaces[b]=g.Call<ShaderFloat3>("tidalCoastEventHeight",null,ShaderValue.From(surface.Position),ShaderValue.From(signal));
        return g.Call<ShaderFloat>("tidalFoamUnion", null, ShaderValue.From(compression), ShaderValue.From(shore),
            ShaderValue.From(g.Call<ShaderFloat>("tidalEventFoam", null, ShaderValue.From(signal))));
    }

    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] arguments, string expression, ShaderStage[]? stages = null)
        => g.RegisterNative(new(name, type, semantic, arguments, expression, stages ?? [ShaderStage.Compute], ["float32"])
        { Source = new("<TidalCovePipeline>", Symbol: name) });
}
