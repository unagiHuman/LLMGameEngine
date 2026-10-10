using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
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
    internal static WaterFilmOptions FilmFor(bool reference) => reference ? ReferenceFilm : Film;
    private WaterFilmOptions SurfaceFilm => FilmFor(scene.ReferenceCoastQuality);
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
    private readonly Dictionary<RenderShaderBuilder, ShaderCoastalRunupSample> coastSamples = [];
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
        ShaderExpr<ShaderFloat4> Events);
    private RenderGeometryBounds CoastalBounds() => CoastalBounds(scene);
    // The draw declaration and the shadow receiver coverage use the same displacement envelope.
    internal static RenderGeometryBounds CoastalBounds(TidalCoveScene scene)
    {
        var bounds = Runup.ExpandBounds(InteractionOptions.ExpandBounds(scene.Waves.Bounds));
        float detail = ReadGeometryDetail() == TidalCoveGeometryDetail.Grid
            ? scene.GeometryGrid == TidalCoveGeometryGrid.CameraLod ? LocalGeometryHeightBound : GeometryRippleHeightBound : 0;
        float whitewater = scene.ReferenceCoastQuality && ReadSurfaceTimeModel() == TidalCoveSurfaceTimeModel.Spectral
            ? ReferenceWhitewaterMaximumHeight + ReferenceFoamTailMaximumHeight : 0;
        bool lattice = scene.GeometryGrid != TidalCoveGeometryGrid.Fixed;
        return new(new(lattice ? -40 : bounds.Minimum.X, MathF.Min(bounds.Minimum.Y, scene.Ground.MinimumHeight - .03f) - detail, lattice ? -48 : bounds.Minimum.Z),
            new(lattice ? 40 : bounds.Maximum.X, MathF.Max(bounds.Maximum.Y, scene.Ground.MaximumHeight) + detail + whitewater,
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
        ShaderCoastalRunupWave? phaseWave = null)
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
        var thickness = g.Max(g.Subtract(height, ground.Height), g.Constant(0f));
        var contactU = g.Saturate(g.Scale(thickness, g.Constant(1f / Runup.ContactThickness)));
        var contact = g.Multiply(g.Multiply(contactU, contactU),
            g.Subtract(g.Constant(3f), g.Scale(contactU, g.Constant(2f))));
        var shoreSlope = g.Max(g.Dot(ground.WorldGradient,
            g.Constant(new Vector3(Runup.ShorewardDirection.X, 0, Runup.ShorewardDirection.Y))),
            g.Constant(Runup.MinimumBeachSlope));
        var speed = g.Multiply(g.Min(g.Max(g.Divide(heightRate, shoreSlope),
            g.Constant(-Runup.MaximumFlowSpeed)), g.Constant(Runup.MaximumFlowSpeed)),
            g.Multiply(coastWeight, contact));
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
            return new(result.Surface.Surface, result.Contact, result.Events);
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
        if (expectedWorld is not null) return new(new(point, tx, tz), contact, eventSignal);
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
        return new(rendered, contact, eventSignal);
    }

    private readonly record struct TemporalCoastalSurface(OceanSurfaceTemporalExpressions Surface,
        ShaderCoastalRunupSample Contact, ShaderExpr<ShaderFloat4> Events, ShaderWorldTerrainHeightSample Ground);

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
            // The explicit height-only lattice has an identity horizontal map. Reuse its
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
        if (expectedWorld is not null)
        {
            var world = OceanSurfaceTemporalAuthoring.ToWorldHeight(b, withEvents);
            // The current contact/flow consumes the exact incoming rate directly; it does not need
            // an extra exported temporal Film result in the Coast history producer.
            var contact = scene.ReferenceCoastQuality
                ? ReferenceRunupExpressions(b, point, ground, Xz(ground.WorldGradient),
                    new(world.Height, world.Gradient, world.HeightRate), phaseWave).Surface
                : CoastalRunupAuthoring.SampleExpressions(b, point, ground.Height, Xz(ground.WorldGradient),
                    new(world.Height, world.Gradient, world.HeightRate), Runup);
            return new(withEvents, contact, events.Signal, ground);
        }
        ShaderOceanCoastalSurface coastal;
        if (scene.ReferenceCoastQuality)
        {
            var world = OceanSurfaceTemporalAuthoring.ToWorldHeight(b, withEvents);
            var groundGradient = Xz(ground.WorldGradient);
            var contact = ReferenceRunupExpressions(b, point, ground, groundGradient,
                new(world.Height, world.Gradient, world.HeightRate), phaseWave);
            var film = WaterFilmAuthoring.TemporalSurface(b, contact.Surface.SurfaceHeight,
                contact.Surface.HeightGradient, contact.HeightRate, ground.Height, groundGradient, SurfaceFilm);
            var surface = OceanSurfaceTemporalAuthoring.SetWorldHeight(b, withEvents, film.Surface.Height,
                film.Surface.HeightGradient, film.HeightRate);
            // Do not sample materialCoast here: its discrete transported history has no continuous
            // time derivative, and its producer reads the unlifted contact. The same analytical
            // birth support instead drives a bounded actual crest shell and foam production.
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
        return new(rendered, coastal.Contact, events.Signal, ground);
    }
}

internal sealed partial class TidalCovePipeline
{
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
    private static (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) ShoreFoamTailEnvelope(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat> depth)
    {
        var g = b.Graph;
        var rise = WhitewaterSmoothDerivative(b, depth, ShoreFoamTailWetStart, ShoreFoamTailWetFull);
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
            || (!usesGeometryDetail && scene.GeometryGrid != TidalCoveGeometryGrid.CameraLod) || materialCoast is null)
            return surface;
        if (clock is null) throw new InvalidOperationException("Foam tail relief requires the current Geometry clock.");
        var g = b.Graph;
        var relief = WaterFoamAuthoring.SampleMaterialRelief(b, materialCoast, surface.Position,
            FoamTailRelief, clock, "tidalFoamTailMaterial");
        // Contact and ground belong to the same incoming world sample, before Film,
        // crest shell and this relief. No second FFT/terrain query or self-grown support.
        var envelope = ShoreFoamTailEnvelope(b, contact.Thickness);
        ShaderExpr<ShaderFloat2> Xz(ShaderExpr<ShaderFloat3> v)
            => g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(v, g.Constant(Vector3.UnitX))),
                g.Scale(g.Constant(Vector2.UnitY), g.Dot(v, g.Constant(Vector3.UnitZ))));
        var baseHeight = g.Scale(g.Multiply(relief.Height, relief.Height), g.Constant(1f / ReferenceFoamTailMaximumHeight));
        var baseGradient = g.Scale(Xz(relief.WorldGradient), g.Scale(relief.Height, g.Constant(2f / ReferenceFoamTailMaximumHeight)));
        var depthGradient = g.Subtract(contact.HeightGradient, Xz(ground.WorldGradient));
        var height = g.Multiply(baseHeight, envelope.Value);
        var gradient = g.Add(g.Scale(baseGradient, envelope.Value),
            g.Scale(depthGradient, g.Multiply(baseHeight, envelope.Derivative)));
        return OceanSurfaceAuthoring.AddWorldHeight(b, surface, height, gradient);
    }
}
