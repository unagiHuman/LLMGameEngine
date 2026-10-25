using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using ShaderSurfPacketSample = Samples.TidalCove.SurfPacketRecipe.ShaderSurfPacketSample;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

internal enum TidalCoveSurfaceTimeModel { Proxy, Spectral }
internal enum TidalCoveFoamTransport { Legacy, Material }
internal enum TidalCoveFoamDeformation { Mean, Gradient }

// A bounded authored swash. This shared recipe is not a conserved shallow-water simulation.
internal sealed partial class TidalCovePipeline
{
    internal static TidalCoveFoamDeformation ReadFoamDeformation(bool underwater = false)
    {
        bool compatible = ReadFoamTransport(underwater) == TidalCoveFoamTransport.Material;
        return Environment.GetEnvironmentVariable("TIDAL_FOAM_DEFORMATION") switch
        {
            null or "" or "Auto" => compatible ? TidalCoveFoamDeformation.Gradient : TidalCoveFoamDeformation.Mean,
            "Mean" => TidalCoveFoamDeformation.Mean,
            "Gradient" when compatible => TidalCoveFoamDeformation.Gradient,
            "Gradient" => throw new InvalidOperationException("TIDAL_FOAM_DEFORMATION: Gradient requires Material foam transport."),
            _ => throw new InvalidOperationException("TIDAL_FOAM_DEFORMATION: Expected Auto, Mean or Gradient.")
        };
    }
    internal static readonly WaterCoastMaterialDeformationOptions FoamDeformation = new()
    { MinimumSupportCoverage = .001f, MaximumGradient = 8, MaximumStretch = 8 };
    internal static readonly WaterFoamMaterialDeformationDetailOptions FoamDeformationDetail = new()
    {
        Detail = new() { PatchWorldSize = 8, BubbleWorldSize = .8f, BreakupStrength = .88f,
            BubbleStrength = .78f, CoverageErosion = .65f },
        SplitStretchStart = 1.15f, SplitStretchEnd = 3, SplitAgeStartSeconds = .25f, SplitAgeEndSeconds = 4,
        SplitErosion = .35f, MaximumSplitCoverageLoss = .15f
    };
    // A finer visible patch scale for the wide coastal view. Stored density, material
    // coordinates and age are unchanged; footprint filtering still resolves subpixel detail.
    internal static readonly WaterFoamMaterialDeformationDetailOptions ReferenceFoamDeformationDetail = FoamDeformationDetail with
    {
        Detail = FoamDeformationDetail.Detail with
        { PatchWorldSize = 1.2f, BubbleWorldSize = .6f, BreakupStrength = .85f,
            BubbleStrength = .75f, CoverageErosion = .5f }
    };
    internal static TidalCoveFoamTransport ReadFoamTransport(bool underwater = false)
    {
        bool compatible = !underwater && ReadSurfaceTimeModel(underwater) == TidalCoveSurfaceTimeModel.Spectral;
        return Environment.GetEnvironmentVariable("TIDAL_FOAM_TRANSPORT") switch
        {
            null or "" or "Auto" => compatible ? TidalCoveFoamTransport.Material : TidalCoveFoamTransport.Legacy,
            "Legacy" => TidalCoveFoamTransport.Legacy,
            "Material" when compatible => TidalCoveFoamTransport.Material,
            "Material" => throw new InvalidOperationException("TIDAL_FOAM_TRANSPORT: Material requires Surface with Spectral time."),
            _ => throw new InvalidOperationException("TIDAL_FOAM_TRANSPORT: Expected Auto, Legacy or Material.")
        };
    }
    internal static TidalCoveSurfaceTimeModel ReadSurfaceTimeModel(bool underwater = false)
    {
        bool compatible = !underwater && ReadCausticSurface() == TidalCoveCausticSurface.Rendered;
        return Environment.GetEnvironmentVariable("TIDAL_SURFACE_TIME_MODEL") switch
        {
            null or "" or "Auto" => compatible ? TidalCoveSurfaceTimeModel.Spectral : TidalCoveSurfaceTimeModel.Proxy,
            "Proxy" => TidalCoveSurfaceTimeModel.Proxy,
            "Spectral" when compatible => TidalCoveSurfaceTimeModel.Spectral,
            "Spectral" => throw new InvalidOperationException("TIDAL_SURFACE_TIME_MODEL: Spectral requires Surface mode and CausticSurface Rendered."),
            _ => throw new InvalidOperationException("TIDAL_SURFACE_TIME_MODEL: Expected Auto, Proxy or Spectral.")
        };
    }
    internal static readonly CoastalRunupOptions Runup = new()
    {
        SourceMaximumHeightDisplacement = 5, SourceMaximumSlope = 80, SourceMaximumHeightRate = 300,
        RunupGain = 2.5f, MaximumRunupHeight = .65f, MaximumBackwashDepth = .28f,
        CoastBlendDepth = .05f, OffshoreBlendDepth = 1.1f,
        MaximumFlowSpeed = 2.8f, ContactThickness = .025f
    };
    internal static readonly WaterFilmOptions Film = new()
    { TransitionThickness = .03f, DrySeparation = .025f, CoverageThickness = .025f };
    // Reference's fixed 97x97 grid cannot resolve the original 30mm transition
    // consistently on sloped coast triangles. Geometry and radiance share this
    // wider render-only policy; unmodified wet/dry History stays independent.
    internal static readonly WaterFilmOptions ReferenceFilm = new()
    { TransitionThickness = .2f, DrySeparation = .002f, CoverageThickness = .06f };
    internal static WaterFilmOptions FilmFor(bool reference, bool surfPacket = false, bool porousCoast = false)
        // The developed wash is about 27mm after the geometric transition. It
        // should not become an opaque reflective plate beneath every foam hole.
        // Actual wet support/height and the exact-ID submerged optical path remain.
        => surfPacket ? ReferenceFilm with { CoverageThickness = porousCoast ? .040f : .015f }
            : reference ? ReferenceFilm : Film;
    private WaterFilmOptions SurfaceFilm => FilmFor(scene.ReferenceCoastQuality, scene.SurfPacket, scene.ContinuousCrest);
    // An authored instantaneous crest shell over the existing water mesh. A separate
    // spatial current-field modifier supplies transported tail relief without inventing
    // a continuous rate for the discrete History; neither is a conserved volume solver.
    internal const float ReferenceWhitewaterMaximumHeight = .08f;
    // Keep the shell outside the entire Reference Film transition. This .2m C1
    // depth transition bounds its own wet-support slope and does not alter contact History.
    internal const float ReferenceWhitewaterMinimumDepth = .2f, ReferenceWhitewaterFullDepth = .4f;
    // Resolved rounded lobes move through world space with one authored velocity. They
    // modulate the instantaneous crest shell, not the discrete transported foam History.
    internal const float ReferenceWhitewaterLobeMinimum = .12f;
    internal static readonly Vector2 ReferenceWhitewaterLobeVelocity = new(.13f, .36f);
    internal static readonly Vector4[] ReferenceWhitewaterLobeModes =
    [
        new(.93f, .31f, .25f, .73f),
        new(-1.50f, .63f, .15f, 2.11f),
        new(.54f, -1.81f, .10f, 4.37f)
    ];
    private readonly Dictionary<RenderShaderBuilder, OceanSurfaceData> coastSurfaceData = [];
    private readonly Dictionary<RenderShaderBuilder, WorldTerrainHeightBinding> opticalGround = [];
    private WorldTerrainHeightBinding OpticalGround(RenderShaderBuilder b)
    {
        if (!opticalGround.TryGetValue(b, out var binding))
            opticalGround.Add(b, binding = WorldTerrainHeightAuthoring.BindAtlas(b, scene.Ground, scene.SeabedLookup, 256, 96, "opticalGround"));
        return binding;
    }
    private ShaderExpr<ShaderFloat4> FallbackGroundRadiance(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> incident)
    {
        var g = b.Graph; var ground = OpticalGround(b).SampleWithGradient(point);
        Native(g, "tidalFallbackSandUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "float2(p.x,-p.z)*2.0");
        var albedo = g.Sample(b.Texture("fallbackSand", AppearanceAssets.SandAlbedo),
            g.Call<ShaderFloat2>("tidalFallbackSandUv", null, ShaderValue.From(point)), g.Constant(2f));
        var irradiance = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        Native(g, "tidalFallbackGroundRadiance", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("albedo", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("gradient", ShaderValueType.Float3),
                new("sun", ShaderValueType.Float3), new("solar", ShaderValueType.Float3), new("sky", ShaderValueType.Float3)],
            "float4(albedo.rgb*float3(0.76,0.69,0.51)*0.62*(solar*max(dot(normalize(float3(-gradient.x,1.0,-gradient.z)),sun),0.0)/3.14159265+sky),1.0)");
        // Explicit local Lambertian approximation; screen donors retain actual shadow/occlusion.
        // The fallback uses this same-Scene sand texture, solar source and baked diffuse sky.
        return g.Call<ShaderFloat4>("tidalFallbackGroundRadiance", null, ShaderValue.From(albedo), ShaderValue.From(ground.WorldGradient),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection)), ShaderValue.From(g.Constant(scene.Sky.Model.DirectSunIrradiance)),
            ShaderValue.From(g.Constant(new Vector3(irradiance.X, irradiance.Y, irradiance.Z))));
    }
    private readonly record struct CoastalSurface(OceanSurfaceExpressions Surface, ShaderCoastalRunupSample Contact,
        ShaderExpr<ShaderFloat4> Events, OceanSurfaceData Data);
    private RenderGeometryBounds CoastalBounds() => CoastalBounds(scene);
    // The draw declaration and the shadow receiver coverage use the same displacement envelope.
    internal static RenderGeometryBounds CoastalBounds(TidalCoveScene scene)
    {
        var bounds = Runup.ExpandBounds(InteractionOptions.ExpandBounds(scene.Waves.Bounds));
        float detail = ReadGeometryDetail() == TidalCoveGeometryDetail.Grid
            ? scene.GeometryGrid is TidalCoveGeometryGrid.CameraLod or TidalCoveGeometryGrid.CoastalParametric ? LocalGeometryHeightBound : GeometryRippleHeightBound : 0;
        float packetHeight = scene.SurfPacket ? SurfPacketRecipe.HeightBound : 0;
        float whitewater = scene.ReferenceCoastQuality && ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral
            ? ReferenceWhitewaterMaximumHeight + ReferenceFoamTailMaximumHeight : 0;
        if (scene.ContinuousCrest) whitewater += WaterlineRimMaximumHeight + FoamCohortMaximumHeight;
        bool lattice = scene.GeometryGrid != TidalCoveGeometryGrid.Fixed;
        return new(new(lattice ? -40 : bounds.Minimum.X, MathF.Min(bounds.Minimum.Y, scene.Ground.MinimumHeight - .03f) - detail, lattice ? -48 : bounds.Minimum.Z),
            new(lattice ? 40 : bounds.Maximum.X, MathF.Max(bounds.Maximum.Y, scene.Ground.MaximumHeight) + detail + whitewater + packetHeight,
                lattice ? scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? ShoreLodMaximumCorner.Y + 56 : 24 : bounds.Maximum.Z));
    }
    private static ShaderExpr<ShaderFloat3> Rest(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> uv)
    {
        Native(b.Graph, "coastRest", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("uv", ShaderValueType.Float2)], "float3((uv.x-0.5)*64.0,0.0,-12.0+(uv.y-0.5)*56.0)");
        return b.Graph.Call<ShaderFloat3>("coastRest", null, ShaderValue.From(uv));
    }
    private static ShaderExpr<ShaderFloat2> WorldUv(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> world)
    {
        Native(b.Graph, "coastUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "(p.xz-float2(-32.0,-40.0))/float2(64.0,56.0)");
        return b.Graph.Call<ShaderFloat2>("coastUv", null, ShaderValue.From(world));
    }
    private static ShaderExpr<ShaderFloat2> TemporalWorldUv(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> world)
    {
        var g = b.Graph;
        var xz = g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(world, g.Constant(Vector3.UnitX))),
            g.Scale(g.Constant(Vector2.UnitY), g.Dot(world, g.Constant(Vector3.UnitZ))));
        return g.Divide(g.Subtract(xz, g.Constant(new Vector2(-32, -40))), g.Constant(new Vector2(64, 56)));
    }
    private static ShaderExpr<ShaderFloat> Taper(RenderShaderBuilder b, ShaderExpr<ShaderFloat> height)
    {
        Native(b.Graph, "coastTaper", ShaderValueType.Float, ShaderSemantic.None,
            [new("h", ShaderValueType.Float)], "smoothstep(0.0,0.8,-h)");
        return b.Graph.Call<ShaderFloat>("coastTaper", null, ShaderValue.From(height));
    }
    private static ShaderExpr<ShaderFloat> TemporalTaper(RenderShaderBuilder b, ShaderExpr<ShaderFloat> height)
    {
        var g = b.Graph; var u = g.Saturate(g.Scale(height, g.Constant(-1f / .8f)));
        return g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f))));
    }
    private static ShaderExpr<ShaderFloat> WhitewaterSmooth(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> value, float start, float end)
    {
        var g = b.Graph; var u = g.Saturate(g.Scale(g.Subtract(value, g.Constant(start)), g.Constant(1f / (end - start))));
        return g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f))));
    }
    private static (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) WhitewaterSmoothDerivative(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> value, float start, float end)
    {
        var g = b.Graph; var u = g.Saturate(g.Scale(g.Subtract(value, g.Constant(start)), g.Constant(1f / (end - start))));
        return (g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f)))),
            g.Scale(g.Multiply(u, g.Subtract(g.Constant(1f), u)), g.Constant(6f / (end - start))));
    }
    // Share this exact birth support with FoamSource. An instantaneous crest receives
    // real height only where it is also a source for the existing transported foam state.
    private static ShaderExpr<ShaderFloat> WhitewaterCrestBirth(RenderShaderBuilder b, ShaderCoastalRunupSample contact)
    {
        var g = b.Graph;
        var crest = WhitewaterSmooth(b, g.Subtract(contact.SurfaceHeight, g.Constant(Runup.MeanWaterHeight)), .025f, .16f);
        var shallow = g.Subtract(g.Constant(1f), WhitewaterSmooth(b, contact.Thickness, .8f, 1.5f));
        var wet = WhitewaterSmooth(b, contact.Thickness, ReferenceWhitewaterMinimumDepth, ReferenceWhitewaterFullDepth);
        return g.Multiply(g.Multiply(crest, shallow), g.Multiply(wet, contact.CoastalWeight));
    }
    private readonly record struct WhitewaterRelief(ShaderExpr<ShaderFloat> Height,
        ShaderExpr<ShaderFloat2> Gradient, ShaderExpr<ShaderFloat> HeightRate);
    private static WhitewaterRelief WhitewaterCrestLobes(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> clock)
    {
        var g = b.Graph;
        Native(g, "tidalWhitewaterLobeMode", ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("time", ShaderValueType.Float),
                new("wave", ShaderValueType.Float4), new("phaseOffset", ShaderValueType.Float)],
            "float4(sin(dot(p.xz,wave.xy)-wave.z*time+phaseOffset),"
            + "wave.xy*cos(dot(p.xz,wave.xy)-wave.z*time+phaseOffset),"
            + "-wave.z*cos(dot(p.xz,wave.xy)-wave.z*time+phaseOffset))");
        var packed = g.Constant(Vector4.Zero);
        foreach (var mode in ReferenceWhitewaterLobeModes)
        {
            var k = new Vector2(mode.X, mode.Y);
            // The fundamental modes satisfy the existing fixed-grid Nyquist margin.
            // Gaussian filtering is explicit; nonlinear smoothstep is an authored shape,
            // not a proof that all of its harmonics resolve every deformed triangle.
            float gain = MathF.Exp(-.5f * k.LengthSquared() * GeometryRippleSigma * GeometryRippleSigma);
            var wave = new Vector4(k, Vector2.Dot(k, ReferenceWhitewaterLobeVelocity), 0);
            packed = g.Add(packed, g.Scale(g.Call<ShaderFloat4>("tidalWhitewaterLobeMode", null,
                ShaderValue.From(point), ShaderValue.From(clock), ShaderValue.From(g.Constant(wave)),
                ShaderValue.From(g.Constant(mode.W))), g.Constant(mode.Z * gain)));
        }
        var (shape, derivative) = WhitewaterSmoothDerivative(b,
            g.Add(g.Constant(.5f), g.Component(packed, 0)), .22f, .78f);
        var slopeGain = g.Scale(derivative, g.Constant(1 - ReferenceWhitewaterLobeMinimum));
        return new(g.Add(g.Constant(ReferenceWhitewaterLobeMinimum),
                g.Scale(shape, g.Constant(1 - ReferenceWhitewaterLobeMinimum))),
            g.Scale(g.Components<ShaderFloat2>(packed, 1, 2), slopeGain),
            g.Multiply(g.Component(packed, 3), slopeGain));
    }
    private static WhitewaterRelief WhitewaterCrestRelief(RenderShaderBuilder b, ShaderCoastalRunupTemporalSample contact,
        ShaderExpr<ShaderFloat> groundHeight, ShaderExpr<ShaderFloat2> groundGradient)
    {
        var g = b.Graph; var source = contact.Surface;
        var (crest, crestDerivative) = WhitewaterSmoothDerivative(b,
            g.Subtract(source.SurfaceHeight, g.Constant(Runup.MeanWaterHeight)), .025f, .16f);
        var (offshore, offshoreDerivative) = WhitewaterSmoothDerivative(b, source.Thickness, .8f, 1.5f);
        var shallow = g.Subtract(g.Constant(1f), offshore);
        var (wet, wetDerivative) = WhitewaterSmoothDerivative(b, source.Thickness,
            ReferenceWhitewaterMinimumDepth, ReferenceWhitewaterFullDepth);
        var shallowWet = g.Multiply(shallow, wet);
        var depthDerivative = g.Subtract(g.Multiply(shallow, wetDerivative), g.Multiply(offshoreDerivative, wet));
        var crestDepth = g.Multiply(crest, shallowWet);
        var heightPartial = g.Multiply(g.Add(g.Multiply(crestDerivative, shallowWet),
            g.Multiply(crest, depthDerivative)), source.CoastalWeight);
        // d=max(H-ground,0): where it is clamped both smoothstep depth derivatives are zero.
        // W=1-smoothstep(CoastBlendDepth,OffshoreBlendDepth,mean-ground), with static ground.
        var (_, coastDepthDerivative) = WhitewaterSmoothDerivative(b,
            g.Subtract(g.Constant(Runup.MeanWaterHeight), groundHeight), Runup.CoastBlendDepth, Runup.OffshoreBlendDepth);
        var groundPartial = g.Subtract(g.Multiply(crestDepth, coastDepthDerivative),
            g.Multiply(g.Multiply(crest, depthDerivative), source.CoastalWeight));
        var gradient = g.Add(g.Scale(source.HeightGradient, heightPartial), g.Scale(groundGradient, groundPartial));
        return new(g.Scale(g.Multiply(crestDepth, source.CoastalWeight), g.Constant(ReferenceWhitewaterMaximumHeight)),
            g.Scale(gradient, g.Constant(ReferenceWhitewaterMaximumHeight)),
            g.Scale(g.Multiply(heightPartial, contact.HeightRate), g.Constant(ReferenceWhitewaterMaximumHeight)));
    }
    private static ShaderCoastalRunupTemporalSample ReferenceRunupExpressions(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderWorldTerrainHeightSample ground,
        ShaderExpr<ShaderFloat2> groundGradient, ShaderCoastalRunupWave wave,
        ShaderCoastalRunupWave? phaseWave = null, ShaderSurfPacketSample? surfPacket = null,
        ShoreWashRecipe.Sample? shoreWash = null)
    {
        var g = b.Graph;
        // Retain the public source/terrain envelope guard and its exact depth weight. Only the
        // vertical authored profile changes; horizontal displacement and inverse-map bounds do not.
        var guarded = CoastalRunupAuthoring.SampleExpressions(b, point, ground.Height, groundGradient, wave, Runup);
        var coastWeight = guarded.CoastalWeight;
        var h = g.Subtract(wave.Height, g.Constant(Runup.MeanWaterHeight));
        const float skew = .28f, skewHeight = .18f;
        var squared = g.Multiply(h, h);
        var rootSquared = g.Add(squared, g.Constant(skewHeight * skewHeight));
        var root = g.Pow(rootSquared, g.Constant(.5f));
        // The monotone skew raises positive crests relative to troughs. It is an
        // authored height profile, not overturning or travel-direction asymmetry. Its derivative
        // stays positive (>= 1 - 1.088663 * skew) over the existing finite source envelope.
        var skewed = g.Multiply(h, g.Add(g.Constant(1f), g.Scale(g.Divide(h, root), g.Constant(skew))));
        var skewDerivative = g.Add(g.Constant(1f), g.Scale(g.Divide(
            g.Multiply(h, g.Add(squared, g.Constant(2f * skewHeight * skewHeight))),
            g.Pow(rootSquared, g.Constant(1.5f))), g.Constant(skew)));
        ShaderExpr<ShaderFloat>? phaseDerivative = null;
        if (phaseWave is { } phase)
        {
            // This second, same-clock height is reconstructed at a fixed shoreward parameter lag,
            // then differentiated through the CURRENT horizontal map. Its guard uses the same
            // ground and source limits. Averaging two identical valid weights retains W, while
            // an invalid source in either sample remains a rejection sentinel instead of a fallback.
            var guardedPhase = CoastalRunupAuthoring.SampleExpressions(b, point, ground.Height,
                groundGradient, phase, Runup);
            coastWeight = g.Scale(g.Add(coastWeight, guardedPhase.CoastalWeight), g.Constant(.5f));
            const float phaseSkew = .25f;
            var q = g.Subtract(phase.Height, g.Constant(Runup.MeanWaterHeight));
            var difference = g.Subtract(h, q);
            var phaseRootSquared = g.Add(g.Add(squared, g.Multiply(q, q)),
                g.Constant(skewHeight * skewHeight));
            var phaseRoot = g.Pow(phaseRootSquared, g.Constant(.5f));
            var phaseRootCubed = g.Pow(phaseRootSquared, g.Constant(1.5f));
            // s=h*(1+.28*h/sqrt(h^2+.18^2)+.25*(h-q)/sqrt(h^2+q^2+.18^2)).
            // The multiplier is >=1-.28-.25*sqrt(2)>0, preserving h's sign and the
            // old coast envelope. This is directional authored skew, not shoaling/overturning.
            skewed = g.Add(skewed, g.Scale(g.Divide(g.Multiply(h, difference), phaseRoot),
                g.Constant(phaseSkew)));
            skewDerivative = g.Add(skewDerivative, g.Scale(g.Subtract(
                g.Divide(g.Subtract(g.Scale(h, g.Constant(2f)), q), phaseRoot),
                g.Divide(g.Multiply(squared, difference), phaseRootCubed)), g.Constant(phaseSkew)));
            phaseDerivative = g.Scale(g.Subtract(g.Scale(g.Divide(h, phaseRoot), g.Constant(-1f)),
                g.Divide(g.Multiply(g.Multiply(h, q), difference), phaseRootCubed)), g.Constant(phaseSkew));
        }
        var excursion = g.Scale(skewed, g.Constant(Runup.RunupGain));
        var limit = g.Select(g.Less(h, g.Constant(0f)),
            g.Constant(Runup.MaximumBackwashDepth), g.Constant(Runup.MaximumRunupHeight));
        var ratio = g.Divide(excursion, limit);
        var denominator = g.Add(g.Constant(1f), g.Multiply(ratio, ratio));
        // e/sqrt(1+(e/L)^2) has no flat clipped crest, remains inside [-backwash, runup],
        // and has the same first derivative from both sides of h=0 despite the unequal limits.
        var capped = g.Divide(excursion, g.Pow(denominator, g.Constant(.5f)));
        var capDerivative = g.Divide(g.Scale(skewDerivative, g.Constant(Runup.RunupGain)),
            g.Pow(denominator, g.Constant(1.5f)));
        var gain = g.Lerp(g.Constant(1f), capDerivative, coastWeight);
        var height = g.Add(g.Constant(Runup.MeanWaterHeight), g.Lerp(h, capped, coastWeight));
        float blendWidth = Runup.OffshoreBlendDepth - Runup.CoastBlendDepth;
        var depthU = g.Saturate(g.Scale(g.Subtract(
            g.Constant(Runup.MeanWaterHeight - Runup.CoastBlendDepth), ground.Height), g.Constant(1f / blendWidth)));
        var weightGradient = g.Scale(groundGradient, g.Scale(
            g.Multiply(depthU, g.Subtract(g.Constant(1f), depthU)), g.Constant(6f / blendWidth)));
        // H=(1-W)h+W*c(h): include (c-h)*grad(W), not only the scaled wave slope.
        var heightGradient = g.Add(g.Scale(wave.Gradient, gain),
            g.Scale(weightGradient, g.Subtract(capped, h)));
        var heightRate = g.Multiply(wave.HeightRate, gain); // Static ground; fixed world XZ.
        if (phaseDerivative is { } qDerivative && phaseWave is { } phaseMotion)
        {
            var phaseGain = g.Multiply(coastWeight, g.Divide(
                g.Scale(qDerivative, g.Constant(Runup.RunupGain)), g.Pow(denominator, g.Constant(1.5f))));
            heightGradient = g.Add(heightGradient, g.Scale(phaseMotion.Gradient, phaseGain));
            heightRate = g.Add(heightRate, g.Multiply(phaseMotion.HeightRate, phaseGain));
        }
        var flowRate = heightRate;
        if (surfPacket is { } packet)
        {
            // One authored wave drives Geometry and the unlifted contact/foam producer.
            // Its exact fixed-world derivatives are added before Film and flow classification.
            height = g.Add(height, packet.Height);
            heightGradient = g.Add(heightGradient, packet.Gradient);
            heightRate = g.Add(heightRate, packet.HeightRate);
        }
        ShaderExpr<ShaderFloat>? washFlow = null;
        if(shoreWash is {} wash)
        {
            // A bounded, same-clock water sheet reaches the actual ground before
            // the wet/contact source runs. This is authored swash, not fluid solve.
            var low=ContinuousCrestRecipe.Smooth(b,ground.Height,ShoreWashRecipe.GroundStart,ShoreWashRecipe.GroundFull);
            var high=ContinuousCrestRecipe.Smooth(b,ground.Height,ShoreWashRecipe.GroundFadeStart,ShoreWashRecipe.GroundEnd);
            var land=g.Multiply(low.Value,g.Subtract(g.Constant(1f),high.Value));
            var landDerivative=g.Subtract(g.Multiply(low.Derivative,g.Subtract(g.Constant(1f),high.Value)),
                g.Multiply(low.Value,high.Derivative));
            var alpha=g.Multiply(wash.Support,land);
            var alphaGradient=g.Add(g.Scale(wash.Gradient,land),g.Scale(groundGradient,g.Multiply(wash.Support,landDerivative)));
            var alphaRate=g.Multiply(wash.Rate,land);
            var target=g.Add(ground.Height,g.Constant(ShoreWashRecipe.SheetThickness));
            var difference=g.Subtract(target,height);
            var keep=g.Subtract(g.Constant(1f),alpha);
            heightGradient=g.Add(g.Add(g.Scale(heightGradient,keep),g.Scale(groundGradient,alpha)),g.Scale(alphaGradient,difference));
            heightRate=g.Add(g.Multiply(heightRate,keep),g.Multiply(difference,alphaRate));
            height=g.Add(height,g.Multiply(alpha,difference));
            washFlow=alpha;
        }
        var thickness = g.Max(g.Subtract(height, ground.Height), g.Constant(0f));
        var contactU = g.Saturate(g.Scale(thickness, g.Constant(1f / Runup.ContactThickness)));
        var contact = g.Multiply(g.Multiply(contactU, contactU),
            g.Subtract(g.Constant(3f), g.Scale(contactU, g.Constant(2f))));
        var shoreSlope = g.Max(g.Dot(ground.WorldGradient,
            g.Constant(new Vector3(Runup.ShorewardDirection.X, 0, Runup.ShorewardDirection.Y))),
            g.Constant(Runup.MinimumBeachSlope));
        var baseSpeed = g.Min(g.Max(g.Divide(flowRate, shoreSlope),
            g.Constant(-Runup.MaximumFlowSpeed)), g.Constant(Runup.MaximumFlowSpeed));
        if (surfPacket is { } movingPacket)
        {
            // A height derivative is not the material's transport velocity. Do not interpret
            // the packet's rear slope or fade-out as a compulsory reverse foam flow.
            var support=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),movingPacket.CrestFoam),
                g.Subtract(g.Constant(1f),movingPacket.TailFoam)));
            if(washFlow is {} washSupport) support=g.Subtract(g.Constant(1f),
                g.Multiply(g.Subtract(g.Constant(1f),support),g.Subtract(g.Constant(1f),washSupport)));
            baseSpeed=g.Add(g.Multiply(baseSpeed,g.Subtract(g.Constant(1f),support)),
                g.Scale(support,g.Constant(SurfPacketRecipe.ShorewardSpeed)));
        }
        var speed=g.Multiply(baseSpeed,g.Multiply(coastWeight,contact));
        var signal = g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), height),
            g.Scale(g.Constant(Vector3.UnitY), thickness)), g.Scale(g.Constant(Vector3.UnitZ), speed)), contact);
        return new(new(signal, height, heightGradient, thickness,
            g.Scale(g.Constant(Runup.ShorewardDirection), speed), contact, coastWeight), heightRate);
    }
    private CoastalSurface CoastalSample(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> parameterUv,
        WorldTerrainHeightBinding terrain, ShaderExpr<ShaderFloat3>? expectedWorld = null,
        ShaderExpr<ShaderFloat>? renderedDetailClock = null)
    {
        if (usesSpectralTime)
        {
            var result = CoastalTemporalSample(b, parameterUv, terrain, expectedWorld, renderedDetailClock);
            return new(result.Surface.Surface, result.Contact, result.Events, result.Data);
        }
        var g = b.Graph; var rest = Rest(b, parameterUv);
        var raw = waves!.SampleSurface(b, parameterUv, "coastalWave");
        var groundRest = terrain.SampleWithGradient(rest); var factor = Taper(b, groundRest.Height);
        Native(g, "coastTaperDerivative", ShaderValueType.Float, ShaderSemantic.None,
            [new("h", ShaderValueType.Float)], "(-h>0.0&&-h<0.8?-6.0*saturate(-h/0.8)*(1.0-saturate(-h/0.8))/0.8:0.0)");
        var derivative = g.Call<ShaderFloat>("coastTaperDerivative", null, ShaderValue.From(groundRest.Height));
        var fx = g.Multiply(derivative, g.Dot(groundRest.WorldGradient, g.Constant(Vector3.UnitX)));
        var fz = g.Multiply(derivative, g.Dot(groundRest.WorldGradient, g.Constant(Vector3.UnitZ)));
        Native(g, "coastHorizontalPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("rest", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("raw", ShaderValueType.Float3), new("f", ShaderValueType.Float)],
            "float3(lerp(rest.x,raw.x,f),raw.y,lerp(rest.z,raw.z,f))");
        Native(g, "coastHorizontalTangent", ShaderValueType.Float3, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3), new("axis", ShaderValueType.Float3), new("delta", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("f", ShaderValueType.Float), new("df", ShaderValueType.Float)],
            "float3(lerp(axis.x,t.x,f)+delta.x*df,t.y,lerp(axis.z,t.z,f)+delta.z*df)");
        var point = g.Call<ShaderFloat3>("coastHorizontalPosition", null, ShaderValue.From(rest), ShaderValue.From(raw.Position), ShaderValue.From(factor));
        var delta = g.Subtract(raw.Position, rest);
        ShaderExpr<ShaderFloat3> Tangent(ShaderExpr<ShaderFloat3> t, Vector3 axis, ShaderExpr<ShaderFloat> df)
            => g.Call<ShaderFloat3>("coastHorizontalTangent", null, ShaderValue.From(t), ShaderValue.From(g.Constant(axis)),
                ShaderValue.From(delta), ShaderValue.From(factor), ShaderValue.From(df));
        var tx = Tangent(raw.TangentX, Vector3.UnitX, fx); var tz = Tangent(raw.TangentZ, Vector3.UnitZ, fz);
        var eventSignal = g.Sample(b.Buffer("coastEvents", interactions!.Field, TextureFilter.Linear, TextureAddress.Clamp), WorldUv(b, point), g.Constant(0f));
        // Convert parametric slope through the actual horizontal Jacobian. Rate is an explicitly authored
        // propagation proxy (-gradient dot velocity), not the exact multi-frequency FFT time derivative.
        Native(g, "coastWavePack", ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3),
                new("event", ShaderValueType.Float4), new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "(tx.x*tz.z-tx.z*tz.x>0.0&&all(abs(p.xz-world.xz)*float2(1.0,1.1428572)<=0.05)?"
            + "float4(p.y+event.x, (tx.y*tz.z-tz.y*tx.z)/(tx.x*tz.z-tx.z*tz.x)+event.y,"
            + "(tz.y*tx.x-tx.y*tz.x)/(tx.x*tz.z-tx.z*tz.x)+event.z,"
            + "-dot(float2((tx.y*tz.z-tz.y*tx.z),(tz.y*tx.x-tx.y*tz.x))/(tx.x*tz.z-tx.z*tz.x),float2(1.3,1.8))):float4(asfloat(2143289344)))");
        var packed = g.Call<ShaderFloat4>("coastWavePack", null, ShaderValue.From(point), ShaderValue.From(tx), ShaderValue.From(tz),
            ShaderValue.From(eventSignal), ShaderValue.From(expectedWorld ?? point));
        if (!usesGeometryDetail)
        {
            Native(g, "coastReadFloat", ShaderValueType.Float, ShaderSemantic.None, [new("v", ShaderValueType.Float4), new("channel", ShaderValueType.Float)], "channel==0.0?v.x:v.w");
            Native(g, "coastReadGradient", ShaderValueType.Float2, ShaderSemantic.None, [new("v", ShaderValueType.Float3)], "v.xz");
            Native(g, "coastReadWaveGradient", ShaderValueType.Float2, ShaderSemantic.None, [new("v", ShaderValueType.Float4)], "v.yz");
        }
        ShaderExpr<ShaderFloat2> GroundXZ(ShaderExpr<ShaderFloat3> value) => usesGeometryDetail
            ? g.Components<ShaderFloat2>(g.Compose(value, g.Constant(0f)), 0, 2)
            : g.Call<ShaderFloat2>("coastReadGradient", null, ShaderValue.From(value));
        ShaderExpr<ShaderFloat> WaveFloat(bool rate) => usesGeometryDetail ? g.Component(packed, rate ? 3 : 0)
            : g.Call<ShaderFloat>("coastReadFloat", null, ShaderValue.From(packed), ShaderValue.From(g.Constant(rate ? 1f : 0f)));
        var ground = terrain.SampleWithGradient(point);
        var contact = scene.ReferenceCoastQuality
            ? ReferenceRunupExpressions(b, point, ground, GroundXZ(ground.WorldGradient),
                new(WaveFloat(false), usesGeometryDetail ? g.Components<ShaderFloat2>(packed, 1, 2)
                    : g.Call<ShaderFloat2>("coastReadWaveGradient", null, ShaderValue.From(packed)), WaveFloat(true))).Surface
            : CoastalRunupAuthoring.SampleExpressions(b, point, ground.Height,
                GroundXZ(ground.WorldGradient),
                new(WaveFloat(false), usesGeometryDetail ? g.Components<ShaderFloat2>(packed, 1, 2)
                    : g.Call<ShaderFloat2>("coastReadWaveGradient", null, ShaderValue.From(packed)), WaveFloat(true)), Runup);
        if (expectedWorld is not null)
        {
            var incoming = new OceanSurfaceExpressions(point, tx, tz);
            var data = OceanSurfaceData.FromParametric(b, "tidal-contact-source", OceanSurfaceQuery.GridUv(parameterUv), incoming)
                .WithAuthoredContact(b, contact, ground);
            return new(incoming, contact, eventSignal, data);
        }
        // A C1 continuous render-only transition avoids a whole triangle jumping at a thickness threshold.
        // The wet/dry history still uses the unmodified authored contact, independently of radiance coverage.
        var groundGradient = GroundXZ(ground.WorldGradient);
        var film = WaterFilmAuthoring.Surface(b, contact.SurfaceHeight, contact.HeightGradient, ground.Height, groundGradient, SurfaceFilm);
        Native(g, "coastFilmPosition", ShaderValueType.Float3, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("h", ShaderValueType.Float)],
            "float3(p.x,h,p.z)");
        Native(g, "coastFilmTangent", ShaderValueType.Float3, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3), new("slope", ShaderValueType.Float2)],
            "float3(t.x,dot(t.xz,slope),t.z)");
        var rendered = new OceanSurfaceExpressions(g.Call<ShaderFloat3>("coastFilmPosition", null, ShaderValue.From(point), ShaderValue.From(film.Height)),
                g.Call<ShaderFloat3>("coastFilmTangent", null, ShaderValue.From(tx), ShaderValue.From(film.HeightGradient)),
                g.Call<ShaderFloat3>("coastFilmTangent", null, ShaderValue.From(tz), ShaderValue.From(film.HeightGradient)));
        if (usesGeometryDetail && renderedDetailClock is not null)
        {
            var detail = ApplyGeometryEnvelope(b, SampleRepresentedGeometryRipple(b, point, renderedDetailClock.Value), ground);
            var numeric = g.Compose(detail, g.Constant(0f));
            rendered = OceanSurfaceAuthoring.AddWorldHeight(b, rendered, g.Component(numeric, 0), g.Components<ShaderFloat2>(numeric, 1, 2));
        }
        return new(rendered, contact, eventSignal,
            OceanSurfaceData.FromParametric(b, "tidal-render-recipe", OceanSurfaceQuery.GridUv(parameterUv), rendered)
                .WithAuthoredContact(b, contact, ground));
    }

    private readonly record struct TemporalCoastalSurface(OceanSurfaceTemporalExpressions Surface,
        ShaderCoastalRunupSample Contact, ShaderExpr<ShaderFloat4> Events, ShaderWorldTerrainHeightSample Ground, OceanSurfaceData Data);

    private TemporalCoastalSurface CoastalTemporalSample(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> parameterUv,
        WorldTerrainHeightBinding terrain, ShaderExpr<ShaderFloat3>? expectedWorld = null,
        ShaderExpr<ShaderFloat>? renderedDetailClock = null, ShaderExpr<ShaderFloat3>? heightfieldRest = null)
    {
        var g = b.Graph; var rest = heightfieldRest ?? Rest(b, parameterUv);
        var raw = temporalWaves!.SampleTemporalSurface(b, parameterUv, "coastalWave");
        var groundRest = terrain.SampleWithGradient(rest); var factor = TemporalTaper(b, groundRest.Height);
        var taperU = g.Saturate(g.Scale(groundRest.Height, g.Constant(-1f / .8f)));
        var derivative = g.Scale(g.Multiply(taperU, g.Subtract(g.Constant(1f), taperU)), g.Constant(-6f / .8f));
        ShaderExpr<ShaderFloat2> Xz(ShaderExpr<ShaderFloat3> value)
            => g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(value, g.Constant(Vector3.UnitX))),
                g.Scale(g.Constant(Vector2.UnitY), g.Dot(value, g.Constant(Vector3.UnitZ))));
        var gradient = g.Scale(Xz(groundRest.WorldGradient), derivative);
        OceanSurfaceTemporalExpressions tapered;
        if (heightfieldRest is not null)
        {
            // The supplied planar rest has an identity horizontal map before modifiers.
            // This also applies to the explicit generic parametric crest producer BEFORE
            // its fold; it does not assert HeightOnly for the generated result. Reuse the
            // guarded world rest point; registering rest/blend Native helpers would consume
            // three declarations for operations whose horizontal displacement is exactly zero.
            if (scene.GeometryGrid == TidalCoveGeometryGrid.Fixed || scene.Waves.Settings.Choppiness != 0
                || TidalCoveScene.WaterOrigin.Y != 0)
                throw new InvalidOperationException("TIDAL_HEIGHTFIELD_HORIZONTAL_CONTRACT");
            var position = g.Add(rest, g.Scale(g.Constant(Vector3.UnitY), g.Dot(raw.Surface.Position, g.Constant(Vector3.UnitY))));
            tapered = new(new(position, raw.Surface.TangentX, raw.Surface.TangentZ), raw.ParameterTimeDerivative);
        }
        else tapered = OceanSurfaceTemporalAuthoring.BlendHorizontal(b, rest, raw, factor, gradient);
        var point = tapered.Surface.Position;
        var events = temporalInteractions!.Sample(b, Xz(point), "coastEvents");
        var withEvents = OceanSurfaceTemporalAuthoring.AddWorldHeight(b, tapered, g.Component(events.Signal, 0),
            events.HeightGradient, events.HeightRate);
        ShaderCoastalRunupWave? phaseWave = null;
        if (scene.ReferenceCoastQuality)
        {
            // The same atlas/binding/native declarations provide a .75m lag toward the offshore
            // side of the authored shore axis. This does not introduce a second clock or field.
            const float phaseLagMetres = .75f;
            var lagUv = g.Subtract(parameterUv, g.Constant(new Vector2(
                Runup.ShorewardDirection.X * phaseLagMetres / scene.Waves.Settings.Size.X,
                Runup.ShorewardDirection.Y * phaseLagMetres / scene.Waves.Settings.Size.Y)));
            var lag = temporalWaves!.SampleTemporalSurface(b, lagUv, "coastalWave");
            ShaderExpr<ShaderFloat3> LagHeight(ShaderExpr<ShaderFloat3> current, ShaderExpr<ShaderFloat3> shifted)
                => g.Add(g.Multiply(current, g.Constant(new Vector3(1, 0, 1))),
                    g.Multiply(shifted, g.Constant(Vector3.UnitY)));
            // q(u,t) lives over current XZ(u,t), not over the shifted sample's displaced XZ.
            // Its tangents and parameter rate must therefore retain the current horizontal map.
            var lagOverCurrent = new OceanSurfaceTemporalExpressions(new(
                LagHeight(tapered.Surface.Position, lag.Surface.Position),
                LagHeight(tapered.Surface.TangentX, lag.Surface.TangentX),
                LagHeight(tapered.Surface.TangentZ, lag.Surface.TangentZ)),
                LagHeight(tapered.ParameterTimeDerivative, lag.ParameterTimeDerivative));
            // Share the CURRENT world event in both heights. The phase difference is main FFT
            // minus lagged FFT; events keep their existing actual world gradient/rate chain.
            lagOverCurrent = OceanSurfaceTemporalAuthoring.AddWorldHeight(b, lagOverCurrent,
                g.Component(events.Signal, 0), events.HeightGradient, events.HeightRate);
            var phase = OceanSurfaceTemporalAuthoring.ToWorldHeight(b, lagOverCurrent);
            phaseWave = new(phase.Height, phase.Gradient, phase.HeightRate);
        }
        if (expectedWorld is not null)
        {
            // Keep the inverse-map residual guard; a temporal source cannot hide a failed world query.
            Native(g, "coastTemporalInverseGuard", ShaderValueType.Float3, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("v", ShaderValueType.Float3)],
                "(all(abs(p.xz-world.xz)*float2(1.0,1.1428572)<=0.05)?v:float3(asfloat(2143289344)))");
            withEvents = withEvents with { ParameterTimeDerivative = g.Call<ShaderFloat3>("coastTemporalInverseGuard", null,
                ShaderValue.From(point), ShaderValue.From(expectedWorld.Value), ShaderValue.From(withEvents.ParameterTimeDerivative)) };
        }
        var ground = terrain.SampleWithGradient(point);
        ShaderSurfPacketSample? surfPacket = null;
        ShoreWashRecipe.Sample? shoreWash = null;
        if (scene.SurfPacket)
        {
            var phase = b.HistoryClockUniform("tidalSurfPhase", 0f);
            if (expectedWorld is null) geometrySurfPhase = phase; else coastSurfPhase = phase;
            if (scene.ContinuousCrest)
            {
                var breaker = ContinuousBreakupRecipe.Sample(b, point, phase.Expression);
                surfPacket = breaker.Packet;
                impactFoamSamples[b] = breaker.ImpactFoam;
                shoreWash=ShoreWashRecipe.Build(b,point,phase.Expression);
                washFoamSamples[b]=shoreWash.Value.Foam;
                shoreWashSamples[b]=shoreWash.Value;
            }
            else surfPacket = SurfPacketRecipe.Sample(b, point, phase.Expression);
            surfPacketSamples[b] = surfPacket.Value;
        }
        if (expectedWorld is not null)
        {
            var world = OceanSurfaceTemporalAuthoring.ToWorldHeight(b, withEvents);
            // The current contact/flow consumes the exact incoming rate directly; it does not need
            // an extra exported temporal Film result in the Coast history producer.
            var contact = scene.ReferenceCoastQuality
                ? ReferenceRunupExpressions(b, point, ground, Xz(ground.WorldGradient),
                    new(world.Height, world.Gradient, world.HeightRate), phaseWave, surfPacket, shoreWash).Surface
                : CoastalRunupAuthoring.SampleExpressions(b, point, ground.Height, Xz(ground.WorldGradient),
                    new(world.Height, world.Gradient, world.HeightRate), Runup);
            return new(withEvents, contact, events.Signal, ground,
                OceanSurfaceData.FromTemporal(b, "tidal-contact-source", OceanSurfaceQuery.GridUv(parameterUv), withEvents)
                    .WithAuthoredContact(b, contact, ground));
        }
        ShaderOceanCoastalSurface coastal;
        if (scene.ReferenceCoastQuality)
        {
            var world = OceanSurfaceTemporalAuthoring.ToWorldHeight(b, withEvents);
            var groundGradient = Xz(ground.WorldGradient);
            var contact = ReferenceRunupExpressions(b, point, ground, groundGradient,
                new(world.Height, world.Gradient, world.HeightRate), phaseWave, surfPacket, shoreWash);
            var film = WaterFilmAuthoring.TemporalSurface(b, contact.Surface.SurfaceHeight,
                contact.Surface.HeightGradient, contact.HeightRate, ground.Height, groundGradient, SurfaceFilm);
            var surface = OceanSurfaceTemporalAuthoring.SetWorldHeight(b, withEvents, film.Surface.Height,
                film.Surface.HeightGradient, film.HeightRate);
            // Do not sample materialCoast here: its discrete transported history has no continuous
            // time derivative, and its producer reads the unlifted contact. The same analytical
            // birth support instead drives a bounded actual crest shell and foam production.
            if (!scene.SurfPacket)
            {
            var relief = WhitewaterCrestRelief(b, contact, ground.Height, groundGradient);
            if (renderedDetailClock is { } whitewaterClock)
            {
                var lobes = WhitewaterCrestLobes(b, point, whitewaterClock);
                // h=B*L: exact fixed-world spatial/time product rules. AddWorldHeight
                // then applies the current horizontal map to parameter tangents and rate.
                relief = new(g.Multiply(relief.Height, lobes.Height),
                    g.Add(g.Scale(relief.Gradient, lobes.Height), g.Scale(lobes.Gradient, relief.Height)),
                    g.Add(g.Multiply(relief.HeightRate, lobes.Height), g.Multiply(relief.Height, lobes.HeightRate)));
            }
            surface = OceanSurfaceTemporalAuthoring.AddWorldHeight(b, surface, relief.Height, relief.Gradient, relief.HeightRate);
            }
            coastal = new(surface, contact.Surface, film.Surface, film.HeightRate);
        }
        else coastal = OceanCoastalSurfaceAuthoring.SampleExpressions(b, withEvents, ground.Height, Xz(ground.WorldGradient), Runup, SurfaceFilm);
        var rendered = coastal.Surface;
        if (usesGeometryDetail && renderedDetailClock is not null)
        {
            var temporalDetail = SampleRepresentedGeometryRippleTemporal(b, point, renderedDetailClock.Value);
            var detail = ApplyGeometryEnvelope(b, g.Components<ShaderFloat3>(temporalDetail, 0, 1, 2), ground);
            var numeric = g.Compose(detail, g.Constant(0f));
            var u = g.Saturate(g.Scale(ground.Height, g.Constant(-1f / TidalCoveScene.FullWaveDepth)));
            var envelope = g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f))));
            var detailRate = g.Multiply(g.Component(temporalDetail, 3),
                envelope);
            rendered = OceanSurfaceTemporalAuthoring.AddWorldHeight(b, rendered, g.Component(numeric, 0),
                g.Components<ShaderFloat2>(numeric, 1, 2), detailRate);
        }
        return new(rendered, coastal.Contact, events.Signal, ground,
            OceanSurfaceData.FromTemporal(b, "tidal-render-recipe", OceanSurfaceQuery.GridUv(parameterUv), rendered)
                .WithAuthoredContact(b, coastal.Contact, ground));
    }
}

internal sealed partial class TidalCovePipeline
{
    internal const float WaterlineRimMaximumHeight = .03f;
    private readonly Dictionary<RenderShaderBuilder,ShoreWashRecipe.Sample> shoreWashSamples=[];
    private readonly Dictionary<RenderShaderBuilder,ShaderExpr<ShaderFloat>> cohortGeometrySupports=[];
    private readonly Dictionary<RenderShaderBuilder,ShaderExpr<ShaderFloat>> cohortGeometryCrowns=[];
    // The compact support is evaluated before either rim or transported-tail lift.
    // The companion field crosses the very same published triangle as the visible UV.
    // Its intermediate x/y/z/w is clump-weighted support, unlifted Film depth,
    // leading and ground. Compose publishes v3 by replacing unused Y with the
    // current raised-tail optical crown, and W with its coarse body/rim support.
    // Geometry contact still uses the original depth; no Film reader used field Y.
    // The original intermediate channels below retain their local meaning:
    // fresh Wash leading support and a temporary ground value. Compose replaces w
    // with the final coarse transported body/rim support after Fold/cohort relief.
    // This is game-private field v2; the generic Float4 ABI is unchanged. Rim height is x*.03m;
    // z distinguishes a newly born roll from older thin-contact foam.
    // The generic field ABI remains Float4.
    private (OceanSurfaceExpressions Surface, ShaderExpr<ShaderFloat4> Field) ApplyWaterlineRelief(
        RenderShaderBuilder b, OceanSurfaceExpressions surface, ShaderWorldTerrainHeightSample ground,
        ShaderExpr<ShaderFloat> clock)
    {
        var g=b.Graph;
        var depth=g.Subtract(g.Dot(surface.Position,g.Constant(Vector3.UnitY)),ground.Height);
        var rise=WhitewaterSmoothDerivative(b,depth,WaterlineFoamDepthStart,WaterlineFoamDepthFull);
        var fall=WhitewaterSmoothDerivative(b,depth,WaterlineFoamDepthFade,WaterlineFoamDepthEnd);
        var dry=g.Subtract(g.Constant(1f),fall.Value);
        var low=WhitewaterSmoothDerivative(b,ground.Height,ShoreWashRecipe.GroundStart,ShoreWashRecipe.GroundFull);
        var high=WhitewaterSmoothDerivative(b,ground.Height,ShoreWashRecipe.GroundFadeStart,ShoreWashRecipe.GroundEnd);
        var land=g.Multiply(low.Value,g.Subtract(g.Constant(1f),high.Value));
        var band=g.Multiply(rise.Value,dry);
        ShaderExpr<ShaderFloat2> Xz(ShaderExpr<ShaderFloat3> v)=>g.Add(
            g.Scale(g.Constant(Vector2.UnitX),g.Dot(v,g.Constant(Vector3.UnitX))),
            g.Scale(g.Constant(Vector2.UnitY),g.Dot(v,g.Constant(Vector3.UnitZ))));
        var n=OceanSurfaceAuthoring.Normal(b,surface);
        var baseGradient=g.Scale(Xz(n),g.Divide(g.Constant(-1f),g.Max(g.Dot(n,g.Constant(Vector3.UnitY)),g.Constant(1e-8f))));
        var depthGradient=g.Subtract(baseGradient,Xz(ground.WorldGradient));
        var bandDerivative=g.Subtract(g.Multiply(rise.Derivative,dry),g.Multiply(rise.Value,fall.Derivative));
        var landDerivative=g.Subtract(g.Multiply(low.Derivative,g.Subtract(g.Constant(1f),high.Value)),g.Multiply(low.Value,high.Derivative));
        // A developed .08m swash becomes .026864m after Film, outside the old
        // 2--26mm rim. Read the actual producer's advancing front instead of
        // treating that depth interval as the entire shoreline. Dry vertices
        // still contribute zero; no foam is painted onto uncontacted sand.
        var wash=shoreWashSamples[b];
        // Continuous has separate transported tail relief and closed strand bodies.
        // Raising every thin-film contact by the fresh rim hides those rear
        // bodies below a broad coarse sheet. Its tall rim belongs to this same-frame
        // fresh leading support; retained tails keep their own bounded relief.
        var combined=scene.ContinuousCrest ? wash.Leading
            : g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),band),g.Subtract(g.Constant(1f),wash.Leading)));
        var combinedGradient=scene.ContinuousCrest ? wash.LeadingGradient
            : g.Add(g.Scale(depthGradient,g.Multiply(bandDerivative,g.Subtract(g.Constant(1f),wash.Leading))),
                g.Scale(wash.LeadingGradient,g.Subtract(g.Constant(1f),band)));
        var support=g.Multiply(g.Multiply(combined,land),rise.Value);
        var supportGradient=g.Add(g.Scale(combinedGradient,g.Multiply(land,rise.Value)),
            g.Add(g.Scale(Xz(ground.WorldGradient),g.Multiply(g.Multiply(combined,landDerivative),rise.Value)),
                g.Scale(depthGradient,g.Multiply(g.Multiply(combined,land),rise.Derivative))));
        // Geometry-resolvable rounded lobes, not centimetre noise put on a coarse grid.
        // Two finite modes give a nonuniform cap. The fine bubbles are shaded separately.
        Native(g,"tidalWaterlineLobes",ShaderValueType.Float3,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("time",ShaderValueType.Float)],
            "float3(0.65+0.18*sin(p.x*3.1+p.z*2.0-time*0.55)+0.10*sin(p.x*4.73-p.z*3.7-time*0.31)+0.07*sin(p.x*1.7+p.z*5.1-time*0.19),"
            +"0.558*cos(p.x*3.1+p.z*2.0-time*0.55)+0.473*cos(p.x*4.73-p.z*3.7-time*0.31)+0.119*cos(p.x*1.7+p.z*5.1-time*0.19),"
            +"0.36*cos(p.x*3.1+p.z*2.0-time*0.55)-0.37*cos(p.x*4.73-p.z*3.7-time*0.31)+0.357*cos(p.x*1.7+p.z*5.1-time*0.19))");
        var lobes=g.Call<ShaderFloat3>("tidalWaterlineLobes",null,ShaderValue.From(surface.Position),ShaderValue.From(clock));
        var shape=g.Dot(lobes,g.Constant(Vector3.UnitX));
        var shapeGradient=g.Add(g.Scale(g.Constant(Vector2.UnitX),g.Dot(lobes,g.Constant(Vector3.UnitY))),
            g.Scale(g.Constant(Vector2.UnitY),g.Dot(lobes,g.Constant(Vector3.UnitZ))));
        var height=g.Scale(g.Multiply(support,shape),g.Constant(WaterlineRimMaximumHeight));
        var gradient=g.Scale(g.Add(g.Scale(supportGradient,shape),g.Scale(shapeGradient,support)),g.Constant(WaterlineRimMaximumHeight));
        // The optical core follows the same nonuniform raised clumps, not a
        // second depth reconstruction at their already lifted positions.
        var field=g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),g.Multiply(support,shape)),
            g.Scale(g.Constant(Vector3.UnitY),depth)),g.Scale(g.Constant(Vector3.UnitZ),wash.Leading)),ground.Height);
        return (OceanSurfaceAuthoring.AddWorldHeight(b,surface,height,gradient),field);
    }

// Insert into Samples.TidalCove.TidalCovePipeline. Game-side Compute reader only.
// Replaces SampleMaterialRelief; do not call both readers in the same Geometry.
// Bind once per ShaderBuilder/name. Composer retains Buffer owner validation.
// Four Native declarations, eight exact texel-centre samples, one atlas resource.
private sealed record FoamCohortSample(
    ShaderWaterFoamMaterialSample Material,
    ShaderExpr<ShaderFloat2> CoverageGradient,
    ShaderExpr<ShaderFloat2> AgeGradient,
    ShaderExpr<ShaderFloat4> RawMaterialGradient);

private static FoamCohortSample ReadFoamCohort(RenderShaderBuilder b,
    WaterCoastMaterialComposition composition, ShaderExpr<ShaderFloat3> world,
    ShaderExpr<ShaderFloat> expectedClock, string bindingName)
{
    ArgumentNullException.ThrowIfNull(b);
    ArgumentNullException.ThrowIfNull(composition);
    var options=composition.Options; options.Validate();
    if(b.Kind!=RenderShaderKind.Compute || world.Semantic!=ShaderSemantic.WorldPosition
        || expectedClock.Semantic!=ShaderSemantic.None)
        throw new InvalidOperationException("TIDAL_FOAM_COHORT_INPUT");
    var foam=options.Coast.Foam; int n=foam.Resolution;
    if(composition.Field.Extent!=new RenderBufferExtent(2*n,n)
        || composition.Field.Format!=RenderBufferFormat.Rgba32Float
        || composition.Field.Lifetime!=RenderResourceLifetime.Retained)
        throw new InvalidOperationException("TIDAL_FOAM_COHORT_FIELD");
    var g=b.Graph;
    var texture=b.Buffer(bindingName,composition.Field,TextureFilter.Linear,TextureAddress.Clamp);
    var source=new ShaderSourceSpan("<TidalFoamCohort>");
    void Function(string name,ShaderValueType type,ShaderNativeParameter[] parameters,string expression)
        =>g.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,
            [ShaderStage.Compute],["float32"]) {Source=source with {Symbol=name}});
    static ShaderNativeParameter V(string name)=>new(name,ShaderValueType.Float4);
    static ShaderNativeParameter F(string name)=>new(name,ShaderValueType.Float);
    static string Finite(string value)=>"all((asuint("+value+")&2139095040)!=2139095040)";
    const string invalid="asfloat(2143289344)";
    var zero=g.Constant(0f); var one=g.Constant(1f);
    ShaderExpr<ShaderFloat4> Pack(ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> y,
        ShaderExpr<ShaderFloat> z,ShaderExpr<ShaderFloat> w)
        =>g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),x),
            g.Scale(g.Constant(Vector3.UnitY),y)),g.Scale(g.Constant(Vector3.UnitZ),z)),w);
    ShaderExpr<ShaderFloat2> Pair(ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> y)
        =>g.Add(g.Scale(g.Constant(Vector2.UnitX),x),g.Scale(g.Constant(Vector2.UnitY),y));

    // Typed plane projection uses no Native WorldUv declaration.
    var u=g.Scale(g.Subtract(g.Dot(world,g.Constant(foam.AxisU)),
        g.Constant(Vector3.Dot(foam.Origin,foam.AxisU))),g.Constant(1f/foam.Size.X));
    var v=g.Scale(g.Subtract(g.Dot(world,g.Constant(foam.AxisV)),
        g.Constant(Vector3.Dot(foam.Origin,foam.AxisV))),g.Constant(1f/foam.Size.Y));
    var uv=Pair(u,v);
    const string point="(clamp(uv,0.5/n,1.0-0.5/n)*n-0.5)";
    Function("tidalFoamCohortCell",ShaderValueType.Float4,
        [new("uv",ShaderValueType.Float2),F("n")],
        "("+Finite("uv")+"?float4(floor("+point+"),frac("+point+")):float4("+invalid+"))");
    var cell=g.Call<ShaderFloat4>("tidalFoamCohortCell",source,ShaderValue.From(uv),ShaderValue.From(g.Constant((float)n)));
    Function("tidalFoamCohortTapUv",ShaderValueType.Float2,
        [V("cell"),new("corner",ShaderValueType.Float2),F("n"),F("slot")],
        "((clamp(cell.xy+corner,0.0,n-1.0)+0.5)/n*float2(0.5,1.0)+float2(slot*0.5,0.0))");
    ShaderExpr<ShaderFloat4> Tap(int x,int y,int slot)
        =>g.Sample(texture,g.Call<ShaderFloat2>("tidalFoamCohortTapUv",source,
            ShaderValue.From(cell),ShaderValue.From(g.Constant(new Vector2(x,y))),
            ShaderValue.From(g.Constant((float)n)),ShaderValue.From(g.Constant((float)slot))),zero);
    var meta=new[]{Tap(0,0,0),Tap(1,0,0),Tap(0,1,0),Tap(1,1,0)};
    var moments=new[]{Tap(0,0,1),Tap(1,0,1),Tap(0,1,1),Tap(1,1,1)};
    var bounds=g.Constant(new Vector4(options.MaximumAgeSeconds,
        options.MaximumMaterialCoordinateMagnitude,options.MinimumLiveCoverage,0));
    // Exact public MaterialMomentsValid predicate, including the same relative
    // reconstruction margin. Validate cold records too, then pack cold as zero.
    string valid=Finite("meta")+"&&meta.x>=0.0&&meta.x<=1.0&&abs(meta.y)<=86400.0"
        +"&&meta.z>=0.0&&meta.z<=1.0&&(meta.w==0.0||meta.w==1.0)&&"
        +Finite("moments")+"&&moments.w==0.0&&moments.x>=0.0"
        +"&&moments.x<=meta.x*(bounds.x+max(bounds.x,1.0)*0.00001)"
        +"&&all(abs(moments.yz)<=meta.x*(bounds.y+max(bounds.y,1.0)*0.00001))";
    Function("tidalFoamCohortRecord",ShaderValueType.Float4,[V("meta"),V("moments"),V("bounds")],
        "("+valid+"?(meta.w==1.0?float4(meta.x,moments.xyz):float4(0.0)):float4("+invalid+"))");
    var packed=meta.Select((m,i)=>g.Call<ShaderFloat4>("tidalFoamCohortRecord",source,
        ShaderValue.From(m),ShaderValue.From(moments[i]),ShaderValue.From(bounds))).ToArray();
    const string cold="(a.w==0.0&&b.w==0.0&&c.w==0.0&&d.w==0.0)";
    const string epoch="(a.w==1.0&&b.w==1.0&&c.w==1.0&&d.w==1.0&&a.y==b.y&&a.y==c.y&&a.y==d.y)";
    Function("tidalFoamCohortEpochDomain",ShaderValueType.Float,
        [V("a"),V("b"),V("c"),V("d"),V("pa"),V("pb"),V("pc"),V("pd"),
            new("uv",ShaderValueType.Float2),F("time")],
        "("+Finite("a")+"&&"+Finite("b")+"&&"+Finite("c")+"&&"+Finite("d")
        +"&&"+Finite("pa")+"&&"+Finite("pb")+"&&"+Finite("pc")+"&&"+Finite("pd")
        +"&&"+Finite("uv")+"&&"+Finite("time")+"&&abs(time)<=86400.0"
        +"&&("+cold+"||("+epoch+"&&a.y==time))"
        +"?(all(uv>=0.0)&&all(uv<1.0)&&!"+cold+"?1.0:0.0):"+invalid+")");
    var guard=g.Call<ShaderFloat>("tidalFoamCohortEpochDomain",source,
        ShaderValue.From(meta[0]),ShaderValue.From(meta[1]),ShaderValue.From(meta[2]),ShaderValue.From(meta[3]),
        ShaderValue.From(packed[0]),ShaderValue.From(packed[1]),ShaderValue.From(packed[2]),ShaderValue.From(packed[3]),
        ShaderValue.From(uv),ShaderValue.From(expectedClock));
    var fx=g.Component(cell,2); var fy=g.Component(cell,3);
    var p=g.Lerp(g.Lerp(packed[0],packed[1],fx),g.Lerp(packed[2],packed[3],fx),fy);
    var dx=g.Scale(g.Lerp(g.Subtract(packed[1],packed[0]),g.Subtract(packed[3],packed[2]),fy),g.Constant(n/foam.Size.X));
    var dy=g.Scale(g.Lerp(g.Subtract(packed[2],packed[0]),g.Subtract(packed[3],packed[1]),fx),g.Constant(n/foam.Size.Y));
    ShaderExpr<ShaderFloat> ClampDerivative(ShaderExpr<ShaderFloat> value,ShaderExpr<ShaderFloat> coordinate)
        =>g.Select(g.Less(g.Constant(.5f/n),coordinate),
            g.Select(g.Less(coordinate,g.Constant(1f-.5f/n)),value,zero),zero);
    var q=g.Component(p,0);
    var live=g.Less(g.Constant(options.MinimumLiveCoverage),q);
    var denominator=g.Select(live,q,one);
    var rawAge=g.Divide(g.Component(p,1),denominator);
    var age=g.Min(rawAge,g.Constant(options.MaximumAgeSeconds));
    var meanU=g.Divide(g.Component(p,2),denominator);
    var meanV=g.Divide(g.Component(p,3),denominator);
    var qx=ClampDerivative(g.Component(dx,0),u); var qy=ClampDerivative(g.Component(dy,0),v);
    ShaderExpr<ShaderFloat> QuotientDerivative(ShaderExpr<ShaderFloat4> dp,int channel,
        ShaderExpr<ShaderFloat> mean,ShaderExpr<ShaderFloat> dq,ShaderExpr<ShaderFloat> coordinate)
        =>g.Select(live,g.Divide(g.Subtract(ClampDerivative(g.Component(dp,channel),coordinate),
            g.Multiply(mean,dq)),denominator),zero);
    var ax=g.Select(g.Less(rawAge,g.Constant(options.MaximumAgeSeconds)),QuotientDerivative(dx,1,rawAge,qx,u),zero);
    var ay=g.Select(g.Less(rawAge,g.Constant(options.MaximumAgeSeconds)),QuotientDerivative(dy,1,rawAge,qy,v),zero);
    // Raw J differentiates the actual mean map even when footprint policy is unsupported.
    var j=new[]{QuotientDerivative(dx,2,meanU,qx,u),QuotientDerivative(dy,2,meanU,qy,v),
        QuotientDerivative(dx,3,meanV,qx,u),QuotientDerivative(dy,3,meanV,qy,v)};
    // Geometry differentiates the real mean coordinate map. View-dependent SVD
    // footprint policy belongs to the optical reader and is not produced here.
    var raw=Pack(j[0],j[1],j[2],j[3]);
    var material=new ShaderWaterFoamMaterialSample(g.Multiply(g.Select(live,q,zero),guard),
        g.Multiply(g.Select(live,age,zero),guard),g.Scale(g.Select(live,Pair(meanU,meanV),g.Constant(Vector2.Zero)),guard));
    return new(material,g.Scale(g.Select(live,Pair(qx,qy),g.Constant(Vector2.Zero)),guard),
        g.Scale(Pair(ax,ay),guard),g.Scale(raw,guard));
}

    internal const float FoamCohortMaximumHeight = .095f;
    private OceanSurfaceExpressions ApplyCohortRelief(RenderShaderBuilder b,OceanSurfaceExpressions surface,
        ShaderWorldTerrainHeightSample ground,ShaderExpr<ShaderFloat> clock)
    {
        var g=b.Graph;
        var cohort=ReadFoamCohort(b,materialCoast!,surface.Position,clock,"tidalFoamTailMaterial");
        var material=TailAppearanceMaterial(b,cohort.Material);
        var fade=WhitewaterSmoothDerivative(b,cohort.Material.Age,FoamTailRelief.AgeFadeStartSeconds,FoamTailRelief.AgeFadeEndSeconds);
        var ageFade=g.Subtract(g.Constant(1f),fade.Value);
        var effective=g.Multiply(cohort.Material.Coverage,ageFade);
        var effectiveGradient=g.Subtract(g.Scale(cohort.CoverageGradient,ageFade),
            g.Scale(cohort.AgeGradient,g.Multiply(cohort.Material.Coverage,fade.Derivative)));
        var coverageGradient=g.Scale(effectiveGradient,TailCoverageCore(b,effective).Derivative);
        var pattern=new ShoreFoamPattern(b,"tidalFoamDetail",AuthorFoamDetail,geometryOnly:true);
        var relief=pattern.RearGeometry(cohort,material,coverageGradient);
        // Fresh high front already owns its own geometry. Only its advancing
        // support is excluded; transported holes are sampled at final folded XZ.
        var wash=shoreWashSamples[b];
        var rear=g.Subtract(g.Constant(1f),wash.Leading);
        var rearSupport=g.Multiply(rear,rear);
        var rearGradient=g.Scale(wash.LeadingGradient,g.Scale(rear,g.Constant(-2f)));
        var h=g.Multiply(relief.Height,rearSupport);
        // Cohort gradients are folded-world XZ; Wash was evaluated before Fold,
        // where the horizontal map is identity. Keep its rest derivatives separate.
        var heightWorldGradient=g.Scale(relief.Gradient,rearSupport);
        var heightRestGradient=g.Scale(rearGradient,relief.Height);
        var support=g.Multiply(relief.Support,rearSupport);
        cohortGeometrySupports[b]=support;
        cohortGeometryCrowns[b]=g.Multiply(relief.Crown,rearSupport);
        ShaderExpr<ShaderFloat2> Xz(ShaderExpr<ShaderFloat3> value)=>g.Add(
            g.Scale(g.Constant(Vector2.UnitX),g.Dot(value,g.Constant(Vector3.UnitX))),
            g.Scale(g.Constant(Vector2.UnitY),g.Dot(value,g.Constant(Vector3.UnitZ))));
        var heldRatio=g.Divide(material.Coverage,g.Add(material.Coverage,g.Constant(.01f)));
        var ratioGradient=g.Scale(coverageGradient,g.Divide(g.Constant(.01f),
            g.Pow(g.Add(material.Coverage,g.Constant(.01f)),g.Constant(2f))));
        // A hole owns no extra ground hold. This exact support is also published
        // for optical coverage; fine appearance detail never adds new coarse support.
        var held=g.Multiply(heldRatio,support);
        var heldWorldGradient=g.Scale(g.Add(g.Scale(ratioGradient,relief.Support),
            g.Scale(relief.SupportGradient,heldRatio)),rearSupport);
        var heldRestGradient=g.Scale(rearGradient,g.Multiply(heldRatio,relief.Support));
        // Wet material owns a shallow residue above the same static ground.
        // Add a C1 positive part to retain a continuous transition as water drains.
        var target=g.Add(ground.Height,g.Scale(held,g.Constant(.018f)));
        var targetGradient=g.Add(Xz(ground.WorldGradient),g.Scale(heldWorldGradient,g.Constant(.018f)));
        var delta=g.Subtract(target,g.Dot(surface.Position,g.Constant(Vector3.UnitY)));
        const float epsilon=.003f;
        var t=g.Saturate(g.Scale(delta,g.Constant(1/epsilon)));
        var positive=g.Select(g.Less(delta,g.Constant(epsilon)),
            g.Scale(g.Multiply(g.Multiply(t,t),g.Subtract(g.Constant(2f),t)),g.Constant(epsilon)),delta);
        var derivative=g.Select(g.Less(delta,g.Constant(epsilon)),
            g.Subtract(g.Scale(t,g.Constant(4f)),g.Scale(g.Multiply(t,t),g.Constant(3f))),g.Constant(1f));
        var lift=g.Multiply(positive,held);
        // A folded/vertical sheet is not a single-valued world-XZ height field.
        // Differentiate its ground hold along the actual parameter tangents;
        // never divide by Normal.y or replace its signed horizontal Jacobian.
        Native(g,"tidalFoamCohortDot2",ShaderValueType.Float,ShaderSemantic.None,
            [new("a",ShaderValueType.Float2),new("other",ShaderValueType.Float2)],"dot(a,other)");
        ShaderExpr<ShaderFloat> Dot2(ShaderExpr<ShaderFloat2> a,ShaderExpr<ShaderFloat2> other)
            =>g.Call<ShaderFloat>("tidalFoamCohortDot2",null,ShaderValue.From(a),ShaderValue.From(other));
        ShaderExpr<ShaderFloat3> Tangent(ShaderExpr<ShaderFloat3> tangent,int axis)
        {
            var xz=Xz(tangent);
            var basis=g.Constant(axis==0?Vector2.UnitX:Vector2.UnitY);
            var heldDerivative=g.Add(Dot2(xz,heldWorldGradient),Dot2(heldRestGradient,basis));
            var deltaDerivative=g.Subtract(g.Add(Dot2(xz,targetGradient),
                g.Scale(Dot2(heldRestGradient,basis),g.Constant(.018f))),g.Dot(tangent,g.Constant(Vector3.UnitY)));
            var heightDerivative=g.Add(Dot2(xz,heightWorldGradient),Dot2(heightRestGradient,basis));
            var extra=g.Add(heightDerivative,g.Add(
                g.Multiply(g.Multiply(held,derivative),deltaDerivative),g.Multiply(positive,heldDerivative)));
            return g.Add(tangent,g.Scale(g.Constant(Vector3.UnitY),extra));
        }
        var positioned=OceanSurfaceAuthoring.AddWorldHeight(b,surface,g.Add(h,lift),g.Constant(Vector2.Zero));
        return new(positioned.Position,Tangent(surface.TangentX,0),Tangent(surface.TangentZ,1));
    }

    internal const float ReferenceFoamTailMaximumHeight = .035f;
    internal const float ShoreFoamTailWetStart = .025f, ShoreFoamTailWetFull = .12f;
    internal const float ShoreFoamTailOffshoreStart = .18f, ShoreFoamTailOffshoreEnd = .6f;
    internal const float ShoreFoamTailDepthFraction = .35f;
    internal static readonly Vector2 ShoreLodCameraOffset = new(0, -2);
    internal static readonly Vector2 ShoreLodMaximumCorner = new(-24, -24);
    private static readonly WaterCoastMaterialReliefOptions FoamTailRelief = new()
    { MaximumHeight = ReferenceFoamTailMaximumHeight, AgeFadeStartSeconds = 1.5f, AgeFadeEndSeconds = 8 };

    // A shallow-water appearance envelope over UNLIFTED contact depth. The rational
    // cap keeps the added height below .35*d without a piecewise clamp corner.
    private (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) ShoreFoamTailEnvelope(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> depth)
    {
        var g = b.Graph;
        var rise = WhitewaterSmoothDerivative(b, depth, scene.SurfPacket ? .008f : ShoreFoamTailWetStart, scene.SurfPacket ? .06f : ShoreFoamTailWetFull);
        var fall = WhitewaterSmoothDerivative(b, depth, ShoreFoamTailOffshoreStart, ShoreFoamTailOffshoreEnd);
        var shallow = g.Subtract(g.Constant(1f), fall.Value);
        var band = g.Multiply(rise.Value, shallow);
        var bandDerivative = g.Subtract(g.Multiply(rise.Derivative, shallow), g.Multiply(rise.Value, fall.Derivative));
        const float capDepth = ReferenceFoamTailMaximumHeight / ShoreFoamTailDepthFraction;
        var denominator = g.Add(depth, g.Constant(capDepth));
        var cap = g.Divide(depth, denominator);
        var capDerivative = g.Divide(g.Constant(capDepth), g.Multiply(denominator, denominator));
        return (g.Multiply(band, cap), g.Add(g.Multiply(bandDerivative, cap), g.Multiply(band, capDerivative)));
    }

    // This is a spatial modifier of the current frame's transported Coast state. The
    // renderer's previous successful vertices provide Motion; no continuous time rate
    // of the discrete advection/injection recurrence is fabricated or exported.
    private OceanSurfaceExpressions ApplyFoamTailRelief(RenderShaderBuilder b, OceanSurfaceExpressions surface,
        ShaderCoastalRunupSample contact, ShaderWorldTerrainHeightSample ground, ShaderExpr<ShaderFloat>? clock)
    {
        if (!scene.ReferenceCoastQuality || !usesSpectralTime
            || (!usesGeometryDetail && scene.GeometryGrid != TidalCoveGeometryGrid.CameraLod && !scene.ContinuousCrest) || materialCoast is null)
            return surface;
        if (clock is null) throw new InvalidOperationException("Foam tail relief requires the current Geometry clock.");
        if(scene.ContinuousCrest) return ApplyCohortRelief(b,surface,ground,clock.Value);
        var g = b.Graph;
        var relief = WaterFoamAuthoring.SampleMaterialRelief(b, materialCoast, surface.Position,
            FoamTailRelief, clock, "tidalFoamTailMaterial");
        // Contact and ground belong to the same incoming world sample, before Film,
        // crest shell and this relief. No second FFT/terrain query or self-grown support.
        var envelope = ShoreFoamTailEnvelope(b, contact.Thickness);
        ShaderExpr<ShaderFloat2> Xz(ShaderExpr<ShaderFloat3> v)
            => g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(v, g.Constant(Vector3.UnitX))),
                g.Scale(g.Constant(Vector2.UnitY), g.Dot(v, g.Constant(Vector3.UnitZ))));
        var effective = g.Scale(relief.Height, g.Constant(1f / ReferenceFoamTailMaximumHeight));
        var core = TailCoverageCore(b, effective);
        var baseHeight = g.Scale(core.Value, g.Constant(ReferenceFoamTailMaximumHeight));
        var baseGradient = g.Scale(Xz(relief.WorldGradient), core.Derivative);
        var depthGradient = g.Subtract(contact.HeightGradient, Xz(ground.WorldGradient));
        var height = g.Multiply(baseHeight, envelope.Value);
        var gradient = g.Add(g.Scale(baseGradient, envelope.Value),
            g.Scale(depthGradient, g.Multiply(baseHeight, envelope.Derivative)));
        var raised=OceanSurfaceAuthoring.AddWorldHeight(b,surface,height,gradient);
        if(!scene.SurfPacket) return raised;
        // A retained foam cohort can remain on a beach after current contact is dry.
        // It owns a small wet residue above static ground; an empty cohort adds zero.
        // This reads no new field and invents no continuous rate for discrete History.
        var held=g.Divide(effective,g.Add(effective,g.Constant(.01f)));
        var heldDerivative=g.Divide(g.Constant(.01f),g.Pow(g.Add(effective,g.Constant(.01f)),g.Constant(2f)));
        var effectiveGradient=g.Scale(Xz(relief.WorldGradient),g.Constant(1f/ReferenceFoamTailMaximumHeight));
        var heldGradient=g.Scale(effectiveGradient,heldDerivative);
        var target=g.Add(ground.Height,g.Add(g.Scale(held,g.Constant(.018f)),baseHeight));
        var targetGradient=g.Add(Xz(ground.WorldGradient),
            g.Add(g.Scale(heldGradient,g.Constant(.018f)),baseGradient));
        var normal=OceanSurfaceAuthoring.Normal(b,raised);
        var currentGradient=g.Scale(Xz(normal),g.Divide(g.Constant(-1f),g.Max(g.Dot(normal,g.Constant(Vector3.UnitY)),g.Constant(1e-8f))));
        var delta=g.Subtract(target,g.Dot(raised.Position,g.Constant(Vector3.UnitY)));
        const float epsilon=.003f;
        var t=g.Saturate(g.Scale(delta,g.Constant(1/epsilon)));
        var curved=g.Scale(g.Multiply(g.Multiply(t,t),g.Subtract(g.Constant(2f),t)),g.Constant(epsilon));
        var positive=g.Select(g.Less(delta,g.Constant(epsilon)),curved,delta);
        var derivative=g.Select(g.Less(delta,g.Constant(epsilon)),
            g.Subtract(g.Scale(t,g.Constant(4f)),g.Scale(g.Multiply(t,t),g.Constant(3f))),g.Constant(1f));
        var lift=g.Multiply(positive,held);
        var liftGradient=g.Add(g.Scale(g.Subtract(targetGradient,currentGradient),g.Multiply(derivative,held)),
            g.Scale(heldGradient,positive));
        return OceanSurfaceAuthoring.AddWorldHeight(b,raised,lift,liftGradient);
    }
}

/// <summary>
/// One bounded authored shoreward crest. This is a height-field appearance modifier,
/// not a breaking-wave, overturning or conserved shallow-water solver.
/// The caller supplies one shared CPU-wrapped phase Uniform to every consumer.
/// </summary>
internal static class SurfPacketRecipe
{
    internal const float PeriodSeconds = 7.5f;
    internal const float CenterX = -3f;
    internal const float InnerHalfWidth = 6f, OuterHalfWidth = 10f;
    internal const float StartZ = -5f, EndZ = 2.5f;
    internal const float ShorewardSpeed = (EndZ - StartZ) / PeriodSeconds;
    internal const float Curvature = .012f;
    internal const float WaveHeight = .65f, RollerHeight = .16f;
    internal const float HeightBound = WaveHeight + RollerHeight;
    internal const float LobeDrift = .08f;
    // Finite rounded packets: X centre, radius, crest offset, foam density.
    // The same compact C2 bell deforms the wave path and its broken white roller.
    internal static readonly Vector4[] BreakerLobes =
    [ new(-7.2f,1.6f,.16f,.93f), new(-4.4f,1.5f,-.18f,.79f),
      new(-1.5f,1.7f,.23f,.98f), new(1.4f,1.5f,-.14f,.81f),
      new(4.2f,1.7f,.18f,.94f), new(7.1f,1.5f,-.16f,.83f) ];
    internal const float FrontWidth = .85f, BackWidth = 2.8f;
    internal const float FadeInSeconds = .7f, FadeOutSeconds = .7f;
    private const float WidthSquareRange = OuterHalfWidth * OuterHalfWidth - InnerHalfWidth * InnerHalfWidth;

    // Smoothstep's derivative is at most 1.5. The two temporal fade bands do not overlap.
    // These bounds include the lateral envelope's product derivative, not terrain/film
    // modifiers added by the caller. Height is nonnegative and no greater than HeightBound.
    private const double WidthDerivativeBound = 3.0 * OuterHalfWidth / WidthSquareRange;
    private const double ProfileDerivativeBound = 1.5 / FrontWidth;
    private static double OffsetDerivativeBound => BreakerLobes.Sum(m => 2.0 * Math.Abs(m.Z) / m.Y);
    private static double DensityDerivativeBound => .88 * BreakerLobes.Sum(m => 2.0 * m.W / m.Y);
    private static double CurvedPhaseXDerivativeBound => 2.0 * Curvature * OuterHalfWidth + OffsetDerivativeBound;
    private static double PhaseRateBound => ShorewardSpeed + LobeDrift * OffsetDerivativeBound;
    private const double RollerDerivativeBound = 1.5 / .35;
    private static double ShapeQBound => WaveHeight * ProfileDerivativeBound + RollerHeight * RollerDerivativeBound;
    internal static float GradientXBound => Up(HeightBound * WidthDerivativeBound
        + ShapeQBound * CurvedPhaseXDerivativeBound + RollerHeight * DensityDerivativeBound);
    internal static float GradientZBound => Up(ShapeQBound);
    internal static float GradientBound => Up(Math.Sqrt((double)GradientXBound * GradientXBound
        + (double)GradientZBound * GradientZBound));
    internal static float HeightRateBound => Up(HeightBound * Math.Max(1.5 / FadeInSeconds, 1.5 / FadeOutSeconds)
        + ShapeQBound * PhaseRateBound + RollerHeight * LobeDrift * DensityDerivativeBound);
    private static float Up(double value) => MathF.BitIncrement((float)value);

    internal readonly record struct ShaderSurfPacketSample(ShaderExpr<ShaderFloat> Height,
        ShaderExpr<ShaderFloat2> Gradient, ShaderExpr<ShaderFloat> HeightRate,
        ShaderExpr<ShaderFloat> CrestFoam, ShaderExpr<ShaderFloat> TailFoam)
    {
        // Declared optical aeration support over the same width, clock, crest
        // band and packet fade. It is not stored foam mass or a birth source;
        // optical callers may apply actual wetness and their own porous coverage.
        internal ShaderExpr<ShaderFloat>? AeratedBodySupport { get; init; }
        // The existing signed q in metres, evaluated at this sample's same
        // finite REST/world point and packet clock, not an inverse of folded XZ.
        // Optional to preserve the old five-argument construction contract.
        internal ShaderExpr<ShaderFloat>? CrestCoordinate { get; init; }
    }
    internal readonly record struct SurfPacketSample(float Height, Vector2 Gradient, float HeightRate,
        float CrestFoam, float TailFoam);

    /// <summary>
    /// Finite world x/z and phase in [0,PeriodSeconds] are required. Gradient is (dH/dX,dH/dZ),
    /// and HeightRate is the fixed-world derivative in metres/second. Both foam outputs are
    /// [0,1] geometric support, not coverage, a contact classifier or a simulation birth rate.
    /// No Native, resource, Pass or History is introduced. Identical source must feed Geometry,
    /// optical readers and the caller's foam source; phase must not be derived from foam age.
    /// </summary>
    internal static ShaderSurfPacketSample Sample(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> worldPoint, ShaderExpr<ShaderFloat> phaseSeconds)
    {
        ArgumentNullException.ThrowIfNull(b);
        var g = b.Graph;
        var one = g.Constant(1f);
        var dx = g.Subtract(g.Dot(worldPoint, g.Constant(Vector3.UnitX)), g.Constant(CenterX));
        var z = g.Dot(worldPoint, g.Constant(Vector3.UnitZ));
        var dxSquared = g.Multiply(dx, dx);
        var widthCoordinate = g.Scale(g.Subtract(g.Constant(OuterHalfWidth * OuterHalfWidth), dxSquared),
            g.Constant(1f / WidthSquareRange));
        var width = Smooth(b, widthCoordinate, 0f, 1f);
        var widthDerivative = g.Multiply(width.Derivative, g.Scale(dx, g.Constant(-2f / WidthSquareRange)));
        var frontZ = g.Add(g.Constant(StartZ), g.Scale(phaseSeconds, g.Constant(ShorewardSpeed)));
        // q=0 follows the same curved crest in every output. Increasing z is shoreward here.
        var lobes = BreakerShape(b, dx, phaseSeconds);
        var q = g.Subtract(g.Subtract(g.Subtract(z, frontZ), g.Scale(dxSquared, g.Constant(Curvature))), lobes.Offset);
        var qx = g.Subtract(g.Scale(dx, g.Constant(-2f * Curvature)), lobes.OffsetX);
        var qt = g.Subtract(g.Constant(-ShorewardSpeed), lobes.OffsetRate);
        var back = Smooth(b, q, -BackWidth, 0f);
        var front = Smooth(b, q, 0f, FrontWidth);
        var behind = g.Less(q, g.Constant(0f));
        var profile = g.Select(behind, back.Value, g.Subtract(one, front.Value));
        var profileDerivative = g.Select(behind, back.Derivative,
            g.Scale(front.Derivative, g.Constant(-1f)));
        var fadeIn = Smooth(b, phaseSeconds, 0f, FadeInSeconds);
        var fadeOut = Smooth(b, phaseSeconds, PeriodSeconds - FadeOutSeconds, PeriodSeconds);
        var remaining = g.Subtract(one, fadeOut.Value);
        var envelope = g.Multiply(fadeIn.Value, remaining);
        var envelopeRate = g.Subtract(g.Multiply(fadeIn.Derivative, remaining),
            g.Multiply(fadeIn.Value, fadeOut.Derivative));
        var foamEnvelope = g.Multiply(width.Value, envelope);
        var foamEnvelopeX = g.Multiply(widthDerivative, envelope);
        var foamEnvelopeRate = g.Multiply(width.Value, envelopeRate);
        var roller = BandSlope(b, q, -.8f, -.25f, .05f, .6f);
        var shape = g.Add(g.Scale(profile, g.Constant(WaveHeight)),
            g.Scale(g.Multiply(roller.Value, lobes.Density), g.Constant(RollerHeight)));
        var shapeQ = g.Add(g.Scale(profileDerivative, g.Constant(WaveHeight)),
            g.Scale(g.Multiply(roller.Derivative, lobes.Density), g.Constant(RollerHeight)));
        var shapeX = g.Add(g.Multiply(shapeQ, qx),
            g.Scale(g.Multiply(roller.Value, lobes.DensityX), g.Constant(RollerHeight)));
        var shapeRate = g.Add(g.Multiply(shapeQ, qt),
            g.Scale(g.Multiply(roller.Value, lobes.DensityRate), g.Constant(RollerHeight)));
        var height = g.Multiply(foamEnvelope, shape);
        var slopeX = g.Add(g.Multiply(foamEnvelopeX, shape), g.Multiply(foamEnvelope, shapeX));
        var slopeZ = g.Multiply(foamEnvelope, shapeQ);
        var gradient = g.Add(g.Scale(g.Constant(Vector2.UnitX), slopeX), g.Scale(g.Constant(Vector2.UnitY), slopeZ));
        var rate = g.Add(g.Multiply(foamEnvelopeRate, shape), g.Multiply(foamEnvelope, shapeRate));
        var body = g.Multiply(foamEnvelope, Band(b, q, -1.05f, -.40f, .20f, .65f));
        var crest = g.Multiply(body, lobes.Density);
        var tail = g.Multiply(foamEnvelope, Band(b, q, -3f, -1.8f, -.7f, -.15f));
        return new(height, gradient, rate, crest, tail) { AeratedBodySupport = body, CrestCoordinate = q };
    }

    private readonly record struct ShaderBreakerShape(ShaderExpr<ShaderFloat> Offset, ShaderExpr<ShaderFloat> OffsetX,
        ShaderExpr<ShaderFloat> OffsetRate, ShaderExpr<ShaderFloat> Density, ShaderExpr<ShaderFloat> DensityX,
        ShaderExpr<ShaderFloat> DensityRate);
    private static ShaderBreakerShape BreakerShape(RenderShaderBuilder b, ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> phase)
    {
        var g=b.Graph; var offset=g.Constant(0f); var offsetX=g.Constant(0f); var offsetRate=g.Constant(0f);
        var empty=g.Constant(1f); var emptyX=g.Constant(0f); var emptyRate=g.Constant(0f);
        foreach(var m in BreakerLobes)
        {
            var u=g.Scale(g.Subtract(g.Subtract(x,g.Constant(m.X)),g.Scale(phase,g.Constant(LobeDrift))),g.Constant(1/m.Y));
            var h=g.Saturate(g.Subtract(g.Constant(1f),g.Multiply(u,u)));
            var h2=g.Multiply(h,h); var bell=g.Multiply(h2,h);
            var bellX=g.Scale(g.Multiply(u,h2),g.Constant(-6/m.Y));
            var bellRate=g.Scale(bellX,g.Constant(-LobeDrift));
            offset=g.Add(offset,g.Scale(bell,g.Constant(m.Z)));
            offsetX=g.Add(offsetX,g.Scale(bellX,g.Constant(m.Z)));
            offsetRate=g.Add(offsetRate,g.Scale(bellRate,g.Constant(m.Z)));
            var gap=g.Subtract(g.Constant(1f),g.Scale(bell,g.Constant(m.W)));
            emptyX=g.Subtract(g.Multiply(emptyX,gap),g.Multiply(empty,g.Scale(bellX,g.Constant(m.W))));
            emptyRate=g.Subtract(g.Multiply(emptyRate,gap),g.Multiply(empty,g.Scale(bellRate,g.Constant(m.W))));
            empty=g.Multiply(empty,gap);
        }
        return new(offset,offsetX,offsetRate,g.Subtract(g.Constant(1f),g.Scale(empty,g.Constant(.88f))),
            g.Scale(emptyX,g.Constant(-.88f)),g.Scale(emptyRate,g.Constant(-.88f)));
    }
    private static (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) BandSlope(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> q,float a,float c,float d,float e)
    {
        var g=b.Graph;var rise=Smooth(b,q,a,c);var fall=Smooth(b,q,d,e);var keep=g.Subtract(g.Constant(1f),fall.Value);
        return(g.Multiply(rise.Value,keep),g.Subtract(g.Multiply(rise.Derivative,keep),g.Multiply(rise.Value,fall.Derivative)));
    }

    private static (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) Smooth(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> value, float start, float end)
    {
        var g = b.Graph;
        var u = g.Saturate(g.Scale(g.Subtract(value, g.Constant(start)), g.Constant(1f / (end - start))));
        var s = g.Multiply(g.Multiply(u, u), g.Subtract(g.Constant(3f), g.Scale(u, g.Constant(2f))));
        var d = g.Scale(g.Multiply(u, g.Subtract(g.Constant(1f), u)), g.Constant(6f / (end - start)));
        // Saturated endpoints make this derivative zero outside the supported interval.
        return (s, d);
    }

    private static ShaderExpr<ShaderFloat> Band(RenderShaderBuilder b, ShaderExpr<ShaderFloat> q,
        float riseStart, float riseEnd, float fallStart, float fallEnd)
        => b.Graph.Multiply(Smooth(b, q, riseStart, riseEnd).Value,
            b.Graph.Subtract(b.Graph.Constant(1f), Smooth(b, q, fallStart, fallEnd).Value));

    /// <summary>CPU phase only; absolute History clocks remain separate. At the wrap both height
    /// and its first derivatives vanish, so the moving crest's position reset is C1 invisible.</summary>
    internal static float PhaseSeconds(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds is < 0 or > 86400)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        float phase = (float)(elapsedSeconds % PeriodSeconds);
        return phase < PeriodSeconds ? phase : 0f;
    }

    internal static SurfPacketSample Sample(Vector2 worldXZ, float elapsedSeconds)
        => SamplePhase(worldXZ, PhaseSeconds(elapsedSeconds));

    // Exact CPU path of the same authored packet; callers must not substitute foam age.
    internal static (float Z, float Slope) CrestPath(float worldX, float phaseSeconds)
    {
        double dx = worldX - CenterX;
        var lobes = BreakerShape(dx, phaseSeconds);
        return ((float)(StartZ + ShorewardSpeed * phaseSeconds + Curvature * dx * dx + lobes.Offset),
            (float)(2 * Curvature * dx + lobes.OffsetX));
    }

    internal static (ShaderExpr<ShaderFloat> Z, ShaderExpr<ShaderFloat> Slope) CrestPath(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> worldX, ShaderExpr<ShaderFloat> phase)
    {
        var g = b.Graph; var dx = g.Subtract(worldX, g.Constant(CenterX));
        var lobes = BreakerShape(b, dx, phase);
        return (g.Add(g.Add(g.Constant(StartZ), g.Scale(phase, g.Constant(ShorewardSpeed))),
            g.Add(g.Scale(g.Multiply(dx, dx), g.Constant(Curvature)), lobes.Offset)),
            g.Add(g.Scale(dx, g.Constant(2 * Curvature)), lobes.OffsetX));
    }

    internal static (ShaderExpr<ShaderFloat> Z,ShaderExpr<ShaderFloat> Slope,ShaderExpr<ShaderFloat> Rate) CrestPathTemporal(
        RenderShaderBuilder b,ShaderExpr<ShaderFloat> worldX,ShaderExpr<ShaderFloat> phase)
    {
        var g=b.Graph;var dx=g.Subtract(worldX,g.Constant(CenterX));
        var lobes=BreakerShape(b,dx,phase);
        return(g.Add(g.Add(g.Constant(StartZ),g.Scale(phase,g.Constant(ShorewardSpeed))),
            g.Add(g.Scale(g.Multiply(dx,dx),g.Constant(Curvature)),lobes.Offset)),
            g.Add(g.Scale(dx,g.Constant(2*Curvature)),lobes.OffsetX),
            g.Add(g.Constant(ShorewardSpeed),lobes.OffsetRate));
    }

    /// <summary>CPU diagnostic of the same local polynomial, with no finite difference or noise.</summary>
    internal static SurfPacketSample SamplePhase(Vector2 worldXZ, float phaseSeconds)
    {
        if (!float.IsFinite(worldXZ.X) || !float.IsFinite(worldXZ.Y)
            || MathF.Abs(worldXZ.X) > WaterCausticsAuthoring.MaximumWorldCoordinate
            || MathF.Abs(worldXZ.Y) > WaterCausticsAuthoring.MaximumWorldCoordinate)
            throw new ArgumentOutOfRangeException(nameof(worldXZ));
        if (!float.IsFinite(phaseSeconds) || phaseSeconds < 0 || phaseSeconds > PeriodSeconds)
            throw new ArgumentOutOfRangeException(nameof(phaseSeconds));
        double dx = (double)worldXZ.X - CenterX;
        var width = Smooth((OuterHalfWidth * OuterHalfWidth - dx * dx) / WidthSquareRange, 0, 1);
        double widthDerivative = width.Derivative * -2 * dx / WidthSquareRange;
        var lobes=BreakerShape(dx,phaseSeconds);
        double q = worldXZ.Y - (StartZ + (double)ShorewardSpeed * phaseSeconds) - Curvature * dx * dx - lobes.Offset;
        double qx=-2*Curvature*dx-lobes.OffsetX, qt=-ShorewardSpeed-lobes.OffsetRate;
        var back = Smooth(q, -BackWidth, 0); var front = Smooth(q, 0, FrontWidth);
        double profile = q < 0 ? back.Value : 1 - front.Value;
        double profileDerivative = q < 0 ? back.Derivative : -front.Derivative;
        var fadeIn = Smooth(phaseSeconds, 0, FadeInSeconds);
        var fadeOut = Smooth(phaseSeconds, PeriodSeconds - FadeOutSeconds, PeriodSeconds);
        double envelope = fadeIn.Value * (1 - fadeOut.Value);
        double envelopeRate = fadeIn.Derivative * (1 - fadeOut.Value) - fadeIn.Value * fadeOut.Derivative;
        var roller=BandSlope(q,-.8f,-.25f,.05f,.6f);
        double shape=WaveHeight*profile+RollerHeight*roller.Value*lobes.Density;
        double shapeQ=WaveHeight*profileDerivative+RollerHeight*roller.Derivative*lobes.Density;
        double shapeX=shapeQ*qx+RollerHeight*roller.Value*lobes.DensityX;
        double shapeRate=shapeQ*qt+RollerHeight*roller.Value*lobes.DensityRate;
        double foamEnvelope=width.Value*envelope;
        double height=foamEnvelope*shape;
        double slopeX=widthDerivative*envelope*shape+foamEnvelope*shapeX;
        double slopeZ=foamEnvelope*shapeQ;
        double rate=width.Value*envelopeRate*shape+foamEnvelope*shapeRate;
        return new((float)height,new((float)slopeX,(float)slopeZ),(float)rate,
            (float)(foamEnvelope*Band(q,-1.05f,-.40f,.20f,.65f)*lobes.Density),
            (float)(foamEnvelope*Band(q,-3f,-1.8f,-.7f,-.15f)));
    }
    private readonly record struct CpuBreakerShape(double Offset,double OffsetX,double OffsetRate,
        double Density,double DensityX,double DensityRate);
    private static CpuBreakerShape BreakerShape(double x,double phase)
    {
        double offset=0,offsetX=0,offsetRate=0,empty=1,emptyX=0,emptyRate=0;
        foreach(var m in BreakerLobes)
        {
            double u=(x-m.X-LobeDrift*phase)/m.Y;
            double h=Math.Clamp(1-u*u,0,1),bell=h*h*h,bellX=-6*u*h*h/m.Y,bellRate=-LobeDrift*bellX;
            offset+=m.Z*bell;offsetX+=m.Z*bellX;offsetRate+=m.Z*bellRate;
            double gap=1-m.W*bell;
            emptyX=emptyX*gap-empty*m.W*bellX;
            emptyRate=emptyRate*gap-empty*m.W*bellRate;
            empty*=gap;
        }
        return new(offset,offsetX,offsetRate,1-.88*empty,-.88*emptyX,-.88*emptyRate);
    }
    private static (double Value,double Derivative) BandSlope(double q,double a,double c,double d,double e)
    {
        var rise=Smooth(q,a,c);var fall=Smooth(q,d,e);
        return(rise.Value*(1-fall.Value),rise.Derivative*(1-fall.Value)-rise.Value*fall.Derivative);
    }

    private static (double Value, double Derivative) Smooth(double value, double start, double end)
    {
        double u = Math.Clamp((value - start) / (end - start), 0, 1);
        return (u * u * (3 - 2 * u), 6 * u * (1 - u) / (end - start));
    }

    private static double Band(double q, double riseStart, double riseEnd, double fallStart, double fallEnd)
        => Smooth(q, riseStart, riseEnd).Value * (1 - Smooth(q, fallStart, fallEnd).Value);
}

/// <summary>An explicit fixed parametric rendering grid, not a camera HeightOnly lattice.
/// The local roll is an authored surface deformation; no fluid, collision or mass solver is implied.</summary>
internal static class ContinuousCrestRecipe
{
    // The whole curved coast can run past Z16 at its two ends. Keep the FFT's
    // independent 64x56m periodic field, while this actual draw/REST domain and
    // the matching terrain continue to dry land at Z24.
    internal static readonly OceanGridDefinition Grid = new(169, 193, new(64,64), new(0,0,-8));
    internal static readonly Vector2 NearCell = new(18f / 112, 13f / 128);
    // Independent C2 profiles form a rounded shoulder and returning inner lip.
    // A single shared bell would only push the face along one fixed direction.
    internal const float MaximumLean = .88f, MaximumLift = .24f;
    internal const float Radius = 1f, LeanCenter = -.08f, LiftRadius = .70f, LiftCenter = .18f;
    private const float FirstKnot = 1f / 6, SecondKnot = 5f / 6;
    internal static RenderGeometryBounds Bounds(RenderGeometryBounds baseline)
        => new(baseline.Minimum, baseline.Maximum + new Vector3(0, MaximumLift, MaximumLean));

    // Knots coincide with integer grid vertices. Inverting this REST map is valid;
    // inverting a folded world-XZ point is deliberately never used.
    internal static Vector3 Rest(Vector2 uv) => new(Axis(uv.X, -32, -12, 6, 32), 0, Axis(uv.Y, -40, -8, 5, 24));
    internal static Vector2 Parameter(Vector3 rest) => new(Inverse(rest.X, -32, -12, 6, 32), Inverse(rest.Z, -40, -8, 5, 24));
    private static float Axis(float t, float a, float b, float c, float d) => t < FirstKnot
        ? a + (b - a) * t / FirstKnot : t < SecondKnot
        ? b + (c - b) * (t - FirstKnot) / (SecondKnot - FirstKnot) : c + (d - c) * (t - SecondKnot) / (1 - SecondKnot);
    private static float Inverse(float x, float a, float b, float c, float d) => x < b
        ? FirstKnot * (x - a) / (b - a) : x < c
        ? FirstKnot + (SecondKnot - FirstKnot) * (x - b) / (c - b) : SecondKnot + (1 - SecondKnot) * (x - c) / (d - c);
    private static ShaderExpr<ShaderFloat> Axis(RenderShaderBuilder b, ShaderExpr<ShaderFloat> t, float a, float p, float q, float d)
    {
        var g = b.Graph;
        return g.Select(g.Less(t, g.Constant(FirstKnot)), g.Add(g.Constant(a), g.Scale(t, g.Constant((p-a)/FirstKnot))),
            g.Select(g.Less(t, g.Constant(SecondKnot)), g.Add(g.Constant(p), g.Scale(g.Subtract(t,g.Constant(FirstKnot)),g.Constant((q-p)/(SecondKnot-FirstKnot)))),
                g.Add(g.Constant(q),g.Scale(g.Subtract(t,g.Constant(SecondKnot)),g.Constant((d-q)/(1-SecondKnot))))));
    }
    private static ShaderExpr<ShaderFloat> Inverse(RenderShaderBuilder b, ShaderExpr<ShaderFloat> x, float a, float p, float q, float d)
    {
        var g = b.Graph;
        return g.Select(g.Less(x,g.Constant(p)),g.Scale(g.Subtract(x,g.Constant(a)),g.Constant(FirstKnot/(p-a))),
            g.Select(g.Less(x,g.Constant(q)),g.Add(g.Constant(FirstKnot),g.Scale(g.Subtract(x,g.Constant(p)),g.Constant((SecondKnot-FirstKnot)/(q-p)))),
                g.Add(g.Constant(SecondKnot),g.Scale(g.Subtract(x,g.Constant(q)),g.Constant((1-SecondKnot)/(d-q))))));
    }
    internal static ShaderExpr<ShaderFloat3> Rest(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> uv)
    {
        var g=b.Graph;
        // The current public component operation accepts numerical Float4. This
        // vertex-only adapter promotes the ordinary Float2 UV; optical readers
        // already receive the Float4 GBuffer record and require no new Native.
        g.RegisterNative(new("continuousCrestParameterPlane",ShaderValueType.Float3,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2)],"float3(uv.x,0.0,uv.y)",[ShaderStage.Compute],["float32"])
        { Source=new("<ContinuousCrestRecipe>",Symbol:"continuousCrestParameterPlane") });
        var plane=g.Call<ShaderFloat3>("continuousCrestParameterPlane",null,ShaderValue.From(uv));
        return Rest(b,g.Dot(plane,g.Constant(Vector3.UnitX)),g.Dot(plane,g.Constant(Vector3.UnitZ)));
    }
    internal static ShaderExpr<ShaderFloat3> RestFromRecord(RenderShaderBuilder b,ShaderExpr<ShaderFloat4> record)
        => Rest(b,b.Graph.Component(record,0),b.Graph.Component(record,1));
    private static ShaderExpr<ShaderFloat3> Rest(RenderShaderBuilder b,ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> z)
        => b.Graph.Add(b.Graph.Scale(b.Graph.Constant(Vector3.UnitX,ShaderSemantic.WorldPosition),Axis(b,x,-32,-12,6,32)),
            b.Graph.Scale(b.Graph.Constant(Vector3.UnitZ,ShaderSemantic.WorldPosition),Axis(b,z,-40,-8,5,24)));
    internal static ShaderExpr<ShaderFloat2> Parameter(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> rest)
    {
        var g=b.Graph;
        return g.Add(g.Scale(g.Constant(Vector2.UnitX),Inverse(b,g.Dot(rest,g.Constant(Vector3.UnitX)),-32,-12,6,32)),
            g.Scale(g.Constant(Vector2.UnitY),Inverse(b,g.Dot(rest,g.Constant(Vector3.UnitZ)),-40,-8,5,24)));
    }
    internal static (ShaderExpr<ShaderFloat> Value,ShaderExpr<ShaderFloat> Derivative) Smooth(
        RenderShaderBuilder b,ShaderExpr<ShaderFloat> value,float a,float c)
    {
        var g=b.Graph;var u=g.Saturate(g.Scale(g.Subtract(value,g.Constant(a)),g.Constant(1/(c-a))));
        return(g.Multiply(g.Multiply(u,u),g.Subtract(g.Constant(3f),g.Scale(u,g.Constant(2f)))),
            g.Scale(g.Multiply(u,g.Subtract(g.Constant(1f),u)),g.Constant(6/(c-a))));
    }
    /// <summary>Optical aeration uses the packet's existing crest band and roll clock.
    /// For a finite packet sample, finite REST position and its identical phase,
    /// the result is [0,1]. This does not change Geometry, stored foam mass,
    /// History or the older broad AeratedBodySupport/legacy rendering modes.</summary>
    internal static ShaderExpr<ShaderFloat> FreshAerationSupport(RenderShaderBuilder b,
        ShaderSurfPacketSample packet,ShaderExpr<ShaderFloat3> rest,ShaderExpr<ShaderFloat> phase)
    {
        ArgumentNullException.ThrowIfNull(b);
        var g=b.Graph;var one=g.Constant(1f);
        ShaderExpr<ShaderFloat> Ramp(ShaderExpr<ShaderFloat> value,float start,float end)
        {
            // Value-only form of Smooth: optical support consumes no derivative.
            var u=g.Saturate(g.Scale(g.Subtract(value,g.Constant(start)),g.Constant(1/(end-start))));
            return g.Multiply(g.Multiply(u,u),g.Subtract(g.Constant(3f),g.Scale(u,g.Constant(2f))));
        }
        // Fold uses these same rise/fall intervals. Once the authored roll has
        // fallen, the entire wave face must not retain fresh optical aeration.
        var temporal=g.Multiply(Ramp(phase,1f,2.6f),g.Subtract(one,Ramp(phase,3.3f,4.8f)));
        var x=g.Dot(rest,g.Constant(Vector3.UnitX));
        var collapse=ContinuousBreakupRecipe.Collapse(b,x,phase,
            includeGradient:false,includeRate:false,includeImpact:false);
        var keep=g.Subtract(one,g.Scale(collapse.Value,g.Constant(ContinuousBreakupRecipe.LipLoss)));
        // CrestFoam already carries the finite q band, width, fade and along-shore
        // lobe density. A second narrower q band hid the visible crest shoulders.
        // CrestCoordinate remains optional diagnostic data; this value needs no
        // new coordinate or missing-q check. Both factors are [0,1]; keep is [.15,1].
        return g.Multiply(g.Multiply(packet.CrestFoam,temporal),keep);
    }
    internal static OceanSurfaceExpressions Fold(RenderShaderBuilder b,ShaderExpr<ShaderFloat3> rest,
        OceanSurfaceExpressions surface,ShaderWorldTerrainHeightSample ground,ShaderExpr<ShaderFloat> phase)
    {
        var g=b.Graph;var x=g.Dot(rest,g.Constant(Vector3.UnitX));var z=g.Dot(rest,g.Constant(Vector3.UnitZ));
        var path=SurfPacketRecipe.CrestPath(b,x,phase);
        var q=g.Subtract(z,path.Z);
        (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> X, ShaderExpr<ShaderFloat> Z) Profile(float center,float radius)
        {
            var u=g.Scale(g.Subtract(q,g.Constant(center)),g.Constant(1/radius));
            var h=g.Saturate(g.Subtract(g.Constant(1f),g.Multiply(u,u)));
            var h2=g.Multiply(h,h); var value=g.Multiply(h2,h);
            var derivative=g.Scale(g.Multiply(u,h2),g.Constant(-6/radius));
            return(value,g.Multiply(derivative,g.Scale(path.Slope,g.Constant(-1f))),derivative);
        }
        var lean=Profile(LeanCenter,Radius); var lift=Profile(LiftCenter,LiftRadius);
        var dx=g.Subtract(x,g.Constant(SurfPacketRecipe.CenterX));
        var lateral=Smooth(b,g.Subtract(g.Constant(100f),g.Multiply(dx,dx)),0,64);
        var lateralX=g.Multiply(lateral.Derivative,g.Scale(dx,g.Constant(-2f)));
        var rise=Smooth(b,phase,1,2.6f).Value;
        var fall=g.Subtract(g.Constant(1f),Smooth(b,phase,3.3f,4.8f).Value);
        var temporal=g.Multiply(rise,fall);
        var depth=g.Subtract(g.Dot(surface.Position,g.Constant(Vector3.UnitY)),ground.Height);
        var wet=Smooth(b,depth,.20f,.50f);
        var depthX=g.Subtract(g.Dot(surface.TangentX,g.Constant(Vector3.UnitY)),g.Dot(ground.WorldGradient,g.Constant(Vector3.UnitX)));
        var depthZ=g.Subtract(g.Dot(surface.TangentZ,g.Constant(Vector3.UnitY)),g.Dot(ground.WorldGradient,g.Constant(Vector3.UnitZ)));
        var support=g.Multiply(g.Multiply(lateral.Value,temporal),wet.Value);
        var supportX=g.Multiply(temporal,g.Add(g.Multiply(lateralX,wet.Value),g.Multiply(lateral.Value,g.Multiply(wet.Derivative,depthX))));
        var supportZ=g.Multiply(g.Multiply(lateral.Value,temporal),g.Multiply(wet.Derivative,depthZ));
        // The same local collapse lowers the packet and its curved lip. Otherwise
        // the old roll would remain above a wave whose crest has already fallen.
        var collapse=ContinuousBreakupRecipe.Collapse(b,x,phase,includeRate:false,includeImpact:false);
        var keep=g.Subtract(g.Constant(1f),g.Scale(collapse.Value,g.Constant(ContinuousBreakupRecipe.LipLoss)));
        supportX=g.Subtract(g.Multiply(supportX,keep),g.Scale(g.Multiply(support,collapse.X),g.Constant(ContinuousBreakupRecipe.LipLoss)));
        supportZ=g.Multiply(supportZ,keep);
        support=g.Multiply(support,keep);
        ShaderExpr<ShaderFloat3> Offset(ShaderExpr<ShaderFloat> s,bool derivative,bool derivativeX)
        {
            var y=derivative ? g.Add(g.Multiply(s,lift.Value),g.Multiply(support,derivativeX?lift.X:lift.Z)) : g.Multiply(s,lift.Value);
            var zOffset=derivative ? g.Add(g.Multiply(s,lean.Value),g.Multiply(support,derivativeX?lean.X:lean.Z)) : g.Multiply(s,lean.Value);
            return g.Add(g.Scale(g.Constant(Vector3.UnitY),g.Scale(y,g.Constant(MaximumLift))),
                g.Scale(g.Constant(Vector3.UnitZ),g.Scale(zOffset,g.Constant(MaximumLean))));
        }
        return new(g.Add(surface.Position,Offset(support,false,false)),
            g.Add(surface.TangentX,Offset(supportX,true,true)),g.Add(surface.TangentZ,Offset(supportZ,true,false)));
    }
}

/// <summary>Finite authored collapse patches and a later forward foam source.
/// Existing Coast History owns transport, age and retention; this is not collision or gas simulation.</summary>
internal static class ContinuousBreakupRecipe
{
    internal const float HeightLoss=.78f, LipLoss=.85f, RiseSeconds=.55f;
    // Local falls open the front first; the remaining crest spills before the
    // advancing wash reaches its developed state. This shares the packet clock.
    internal const float BroadSpillStartSeconds=3.4f, BroadSpillEndSeconds=5.2f;
    // Impact birth spreads over several Coast texels and persists while the
    // existing material History advects it. These do not alter the packet height.
    internal const float ImpactFadeStartSeconds=1.5f, ImpactFadeEndSeconds=2.3f;
    internal const float ImpactForwardFadeStartMetres=1.8f, ImpactForwardFadeEndMetres=3.0f;
    // Along-shore offset, C2 radius, collapse start, amplitude. Supports do not overlap.
    internal static readonly Vector4[] Patches=
    [new(-5.6f,1.4f,2.60f,.85f),new(-1.7f,1.25f,3.0f,1f),
     new(2.1f,1.55f,3.55f,.90f),new(6.0f,1.2f,3.25f,.75f)];
    internal static float GradientXBound=>MathF.BitIncrement(SurfPacketRecipe.GradientXBound
        +SurfPacketRecipe.HeightBound*HeightLoss*Patches.Max(p=>2*p.W/p.Y));
    internal static float HeightRateBound=>MathF.BitIncrement(SurfPacketRecipe.HeightRateBound
        +SurfPacketRecipe.HeightBound*HeightLoss*(1.5f/RiseSeconds
            +1.5f/(BroadSpillEndSeconds-BroadSpillStartSeconds)));
    internal readonly record struct CollapseSample(ShaderExpr<ShaderFloat> Value,
        ShaderExpr<ShaderFloat> X,ShaderExpr<ShaderFloat> Rate,ShaderExpr<ShaderFloat> Impact);
    internal readonly record struct BreakerSample(ShaderSurfPacketSample Packet,ShaderExpr<ShaderFloat> ImpactFoam);
    // Identical value polynomial/order to ContinuousCrestRecipe.Smooth. Callers
    // that consume no derivative must not build its unused derivative nodes.
    private static ShaderExpr<ShaderFloat> SmoothValue(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> value,float a,float c)
    {
        var g=b.Graph;var u=g.Saturate(g.Scale(g.Subtract(value,g.Constant(a)),g.Constant(1/(c-a))));
        return g.Multiply(g.Multiply(u,u),g.Subtract(g.Constant(3f),g.Scale(u,g.Constant(2f))));
    }
    // Build only the expressions consumed by each caller. Compute finite guards
    // can observe unused nodes too, so appearance must not construct the full packet.
    internal static CollapseSample Collapse(RenderShaderBuilder b,ShaderExpr<ShaderFloat> worldX,ShaderExpr<ShaderFloat> phase,
        bool includeGradient=true,bool includeRate=true,bool includeImpact=true)
    {
        var g=b.Graph;var value=g.Constant(0f);var x=g.Constant(0f);var rate=g.Constant(0f);var impact=g.Constant(0f);
        foreach(var p in Patches)
        {
            var u=g.Scale(g.Subtract(worldX,g.Constant(SurfPacketRecipe.CenterX+p.X)),g.Constant(1/p.Y));
            var h=g.Saturate(g.Subtract(g.Constant(1f),g.Multiply(u,u)));var h2=g.Multiply(h,h);
            var bell=g.Scale(g.Multiply(h2,h),g.Constant(p.W));
            var rise=includeRate ? ContinuousCrestRecipe.Smooth(b,phase,p.Z,p.Z+RiseSeconds)
                : (Value:SmoothValue(b,phase,p.Z,p.Z+RiseSeconds),Derivative:g.Constant(0f));
            // Hold a fallen patch until the packet itself fades at the cycle seam.
            value=g.Add(value,g.Multiply(bell,rise.Value));
            if(includeGradient)
            {
                var bellX=g.Scale(g.Multiply(u,h2),g.Constant(-6*p.W/p.Y));
                x=g.Add(x,g.Multiply(bellX,rise.Value));
            }
            if(includeRate) rate=g.Add(rate,g.Multiply(bell,rise.Derivative));
            if(includeImpact)
            {
                var impactRise=SmoothValue(b,phase,p.Z+.25f,p.Z+.65f);
                var impactKeep=g.Subtract(g.Constant(1f),SmoothValue(b,phase,
                    p.Z+ImpactFadeStartSeconds,p.Z+ImpactFadeEndSeconds));
                impact=g.Add(impact,g.Multiply(bell,g.Multiply(impactRise,impactKeep)));
            }
        }
        // E=1-(1-C)(1-B). The broad support is spatially constant, so its
        // product derivatives preserve the local X structure and exact clock rate.
        var broad=includeRate ? ContinuousCrestRecipe.Smooth(b,phase,BroadSpillStartSeconds,BroadSpillEndSeconds)
            : (Value:SmoothValue(b,phase,BroadSpillStartSeconds,BroadSpillEndSeconds),Derivative:g.Constant(0f));
        var broadKeep=g.Subtract(g.Constant(1f),broad.Value);
        var localKeep=g.Subtract(g.Constant(1f),value);
        if(includeGradient) x=g.Multiply(x,broadKeep);
        if(includeRate) rate=g.Add(g.Multiply(rate,broadKeep),g.Multiply(localKeep,broad.Derivative));
        value=g.Add(value,g.Multiply(localKeep,broad.Value));
        if(includeImpact)
        {
            // Impact remains a delayed finite birth pulse, not the held fall.
            // Its fade completes at 5.7s, before the 7.5s packet phase seam.
            var broadImpactRise=SmoothValue(b,phase,
                BroadSpillStartSeconds+.25f,BroadSpillStartSeconds+.65f);
            var broadImpactKeep=g.Subtract(g.Constant(1f),SmoothValue(b,phase,
                BroadSpillStartSeconds+ImpactFadeStartSeconds,BroadSpillStartSeconds+ImpactFadeEndSeconds));
            // Keep the new source inside the same finite packet width. A time-only
            // pulse would otherwise emit ahead of the crest across the whole world.
            var dx=g.Subtract(worldX,g.Constant(SurfPacketRecipe.CenterX));
            const float widthRange=SurfPacketRecipe.OuterHalfWidth*SurfPacketRecipe.OuterHalfWidth
                -SurfPacketRecipe.InnerHalfWidth*SurfPacketRecipe.InnerHalfWidth;
            var widthCoordinate=g.Scale(g.Subtract(g.Constant(SurfPacketRecipe.OuterHalfWidth*SurfPacketRecipe.OuterHalfWidth),
                g.Multiply(dx,dx)),g.Constant(1/widthRange));
            var width=SmoothValue(b,widthCoordinate,0,1);
            var broadImpact=g.Multiply(width,g.Multiply(broadImpactRise,broadImpactKeep));
            impact=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),impact),
                g.Subtract(g.Constant(1f),broadImpact)));
        }
        return new(value,x,rate,impact);
    }
    internal static BreakerSample Sample(RenderShaderBuilder b,ShaderExpr<ShaderFloat3> point,ShaderExpr<ShaderFloat> phase)
    {
        var g=b.Graph;var original=SurfPacketRecipe.Sample(b,point,phase);
        var x=g.Dot(point,g.Constant(Vector3.UnitX));var collapse=Collapse(b,x,phase);
        var keep=g.Subtract(g.Constant(1f),g.Scale(collapse.Value,g.Constant(HeightLoss)));
        var gradient=g.Subtract(g.Scale(original.Gradient,keep),
            g.Scale(g.Constant(Vector2.UnitX),g.Scale(g.Multiply(original.Height,collapse.X),g.Constant(HeightLoss))));
        var rate=g.Subtract(g.Multiply(original.HeightRate,keep),
            g.Scale(g.Multiply(original.Height,collapse.Rate),g.Constant(HeightLoss)));
        var freshKeep=g.Subtract(g.Constant(1f),g.Scale(collapse.Value,g.Constant(LipLoss)));
        var path=SurfPacketRecipe.CrestPath(b,x,phase);
        var q=g.Subtract(g.Dot(point,g.Constant(Vector3.UnitZ)),path.Z);
        // The front lays down foam ahead of its falling lip, rather than replacing
        // the full wave face with instantaneous white coverage.
        var forward=ContinuousCrestRecipe.Smooth(b,q,-.10f,.25f).Value;
        var end=g.Subtract(g.Constant(1f),ContinuousCrestRecipe.Smooth(b,q,
            ImpactForwardFadeStartMetres,ImpactForwardFadeEndMetres).Value);
        var impact=g.Multiply(collapse.Impact,g.Multiply(forward,end));
        var tail=g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),original.TailFoam),
            g.Subtract(g.Constant(1f),impact)));
        return new(new(g.Multiply(original.Height,keep),gradient,rate,g.Multiply(original.CrestFoam,freshKeep),tail)
            { CrestCoordinate=original.CrestCoordinate },impact);
    }
}

/// <summary>Same-clock, ground-fitting swash support. Current wet contact owns birth;
/// retained Coast material owns its residue. No new History or implicit dry painting.</summary>
internal static class ShoreWashRecipe
{
    internal const float SheetThickness=.08f;
    internal const float GroundStart=-.12f,GroundFull=.02f,GroundFadeStart=.35f,GroundEnd=.50f;
    internal readonly record struct Sample(ShaderExpr<ShaderFloat> Support,ShaderExpr<ShaderFloat2> Gradient,
        ShaderExpr<ShaderFloat> Rate,ShaderExpr<ShaderFloat> Foam,
        ShaderExpr<ShaderFloat> Leading,ShaderExpr<ShaderFloat2> LeadingGradient);
    internal static Sample Build(RenderShaderBuilder b,ShaderExpr<ShaderFloat3> point,ShaderExpr<ShaderFloat> phase)
    {
        var g=b.Graph;
        var x=g.Dot(point,g.Constant(Vector3.UnitX));
        var dx=g.Subtract(x,g.Constant(SurfPacketRecipe.CenterX));
        const float widthRange=SurfPacketRecipe.OuterHalfWidth*SurfPacketRecipe.OuterHalfWidth
            -SurfPacketRecipe.InnerHalfWidth*SurfPacketRecipe.InnerHalfWidth;
        var widthCoordinate=g.Scale(g.Subtract(g.Constant(SurfPacketRecipe.OuterHalfWidth*SurfPacketRecipe.OuterHalfWidth),
            g.Multiply(dx,dx)),g.Constant(1/widthRange));
        var width=ContinuousCrestRecipe.Smooth(b,widthCoordinate,0,1);
        var widthX=g.Multiply(width.Derivative,g.Scale(dx,g.Constant(-2/widthRange)));
        var path=SurfPacketRecipe.CrestPathTemporal(b,x,phase);
        var q=g.Subtract(g.Dot(point,g.Constant(Vector3.UnitZ)),path.Z);
        var front=ContinuousCrestRecipe.Smooth(b,q,.7f,1.5f);
        var end=ContinuousCrestRecipe.Smooth(b,q,3.4f,4.6f);
        var band=g.Multiply(front.Value,g.Subtract(g.Constant(1f),end.Value));
        var bandQ=g.Subtract(g.Multiply(front.Derivative,g.Subtract(g.Constant(1f),end.Value)),g.Multiply(front.Value,end.Derivative));
        var rise=ContinuousCrestRecipe.Smooth(b,phase,3.5f,4.3f);
        var fall=ContinuousCrestRecipe.Smooth(b,phase,6.3f,7.3f);
        var clock=g.Multiply(rise.Value,g.Subtract(g.Constant(1f),fall.Value));
        var clockRate=g.Subtract(g.Multiply(rise.Derivative,g.Subtract(g.Constant(1f),fall.Value)),g.Multiply(rise.Value,fall.Derivative));
        var support=g.Multiply(g.Multiply(width.Value,band),clock);
        var xGradient=g.Multiply(clock,g.Subtract(g.Multiply(widthX,band),g.Multiply(g.Multiply(width.Value,bandQ),path.Slope)));
        var zGradient=g.Multiply(g.Multiply(width.Value,bandQ),clock);
        var rate=g.Multiply(width.Value,g.Subtract(g.Multiply(band,clockRate),g.Multiply(g.Multiply(bandQ,path.Rate),clock)));
        var gradient=g.Add(g.Scale(g.Constant(Vector2.UnitX),xGradient),g.Scale(g.Constant(Vector2.UnitY),zGradient));
        var foam=g.Multiply(support,ContinuousCrestRecipe.Smooth(b,q,1.5f,2.2f).Value);
        // The front is a resolvable roll, followed by the older porous sheet.
        // It shares this exact curved path, width, time envelope and end band.
        var leadRise=ContinuousCrestRecipe.Smooth(b,q,2.65f,3.30f);
        var leadBand=g.Multiply(leadRise.Value,g.Subtract(g.Constant(1f),end.Value));
        var leadQ=g.Subtract(g.Multiply(leadRise.Derivative,g.Subtract(g.Constant(1f),end.Value)),
            g.Multiply(leadRise.Value,end.Derivative));
        var leading=g.Multiply(g.Multiply(width.Value,leadBand),clock);
        var leadingGradient=g.Add(g.Scale(g.Constant(Vector2.UnitX),g.Multiply(clock,
                g.Subtract(g.Multiply(widthX,leadBand),g.Multiply(g.Multiply(width.Value,leadQ),path.Slope)))),
            g.Scale(g.Constant(Vector2.UnitY),g.Multiply(g.Multiply(width.Value,leadQ),clock)));
        return new(support,gradient,rate,foam,leading,leadingGradient);
    }
}
