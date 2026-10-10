using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal enum TidalCoveAirMode { Off, Physical, Coastal }
internal enum TidalCoveAirQuality { Direct, Half, Quarter }

/// <summary>Public same-View RGB air transport with explicit direct and reduced-resolution recipes.</summary>
internal sealed partial class TidalCovePipeline
{
    internal const string AirModeEnvironment = "TIDAL_AIR_MODE";
    internal const string AirQualityEnvironment = "TIDAL_AIR_QUALITY";
    internal const int AirSteps = 8;
    internal const float AirMaxDistance = 180f, MarineMaxDistance = 96f;
    internal const float MarineExtinction = .0015f, MarineScaleHeight = 5f;
    internal const float MarineDistanceStart = 20f, MarineDistanceFull = 60f;
    internal const float MarineTopStart = 8f, MarineTopEnd = 14f;
    internal const float MarineAmbientScale = .65f, MarineAnisotropy = .55f;
    internal const int MarineDensityLutWidth = 256;
    private static readonly Texture2DAsset MarineDensityLut = CreateMarineDensityLut();
    private AtmosphereAerialReference? airReference;

    internal static TidalCoveAirQuality ReadAirQuality()
    {
        string? value = Environment.GetEnvironmentVariable(AirQualityEnvironment);
        if (string.IsNullOrWhiteSpace(value)) return TidalCoveAirQuality.Half;
        return value switch
        {
            "Direct" => TidalCoveAirQuality.Direct, "Half" => TidalCoveAirQuality.Half,
            "Quarter" => TidalCoveAirQuality.Quarter,
            _ => throw new InvalidOperationException("TIDAL_AIR_QUALITY: Expected Direct, Half or Quarter.")
        };
    }

    // Immutable Data bytes are uploaded by the ordinary texture owner once, and are Cook dependencies.
    // A complete authoring candidate changes this table and its consumers together. No View, Depth or
    // Shadow is baked into it. RG encodes a unit density with 16 bits; linear filtering commutes with decode.
    private static Texture2DAsset CreateMarineDensityLut()
    {
        var bytes = new byte[MarineDensityLutWidth * 4];
        for (int i = 0; i < MarineDensityLutWidth; i++)
        {
            double height = MarineTopEnd * i / (double)(MarineDensityLutWidth - 1);
            double f = Math.Clamp((height - MarineTopStart) / (MarineTopEnd - MarineTopStart), 0, 1);
            double density = Math.Exp(-height / MarineScaleHeight) * (1 - f * f * (3 - 2 * f));
            int encoded = (int)Math.Round(density * 65535);
            bytes[i * 4] = (byte)(encoded >> 8); bytes[i * 4 + 1] = (byte)(encoded & 255);
            bytes[i * 4 + 3] = 255;
        }
        return new(MarineDensityLutWidth, 1, bytes, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }

    private ShaderExpr<ShaderFloat> MarineDensity(ShaderGraphBuilder g, ShaderSampled2D table, ShaderExpr<ShaderFloat3> position)
    {
        Native(g, "tidalAirDensityUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("top", ShaderValueType.Float), new("width", ShaderValueType.Float)],
            "all((asuint(position)&2139095040)!=2139095040)?float2((0.5+(width-1.0)*saturate(position.y/top))/width,0.5):float2(asfloat(2143289344))");
        Native(g, "tidalAirDensityDecode", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4)],
            "all((asuint(value)&2139095040)!=2139095040)&&all(value>=0.0)&&all(value<=1.0)?(value.r*65280.0+value.g*255.0)/65535.0:asfloat(2143289344)");
        var uv = g.Call<ShaderFloat2>("tidalAirDensityUv", null, ShaderValue.From(position),
            ShaderValue.From(g.Constant(MarineTopEnd)), ShaderValue.From(g.Constant((float)MarineDensityLutWidth)));
        var sample = g.Sample(table, uv, g.Constant(0f));
        return g.Multiply(g.Constant(MarineExtinction),
            g.Call<ShaderFloat>("tidalAirDensityDecode", null, ShaderValue.From(sample)));
    }

    internal static TidalCoveAirMode ReadAirMode()
    {
        string? value = Environment.GetEnvironmentVariable(AirModeEnvironment);
        if (string.IsNullOrWhiteSpace(value)) return TidalCoveAirMode.Coastal;
        return value switch
        {
            "Off" => TidalCoveAirMode.Off, "Physical" => TidalCoveAirMode.Physical, "Coastal" => TidalCoveAirMode.Coastal,
            _ => throw new InvalidOperationException("TIDAL_AIR_MODE: Expected Off, Physical or Coastal.")
        };
    }

    internal RenderColor ApplyAir(RenderAuthoringComposer c, IRenderScreenOutputs view, RenderColor input)
    {
        var mode = ReadAirMode();
        if (mode == TidalCoveAirMode.Off) return input;
        if (ReadAirQuality() != TidalCoveAirQuality.Direct)
        {
            var transport = VolumeTransportAuthoring.Build(c, "tidal-air", new()
            {
                DownsampleLevel = ReadAirQuality() == TidalCoveAirQuality.Half ? 1 : 2,
                RelativeDepthTolerance = .025f, UseComputePair = true
            }, shader =>
            {
                var graph = shader.Graph;
                var sampleUv = RenderViewShader.TexelUv(graph, graph.Input<ShaderFloat2>("uv"));
                var sampleDepth = graph.SampleDepth(shader.Depth("tidalAirDepth", view.Depth), sampleUv);
                var sampleRay = VolumeFogShader.Ray(graph, sampleUv, sampleDepth, graph.Constant(0f), graph.Constant(AirMaxDistance));
                var sampleReference = airReference ??= new(scene.Sky.Model,
                    new(0, scene.Sky.Model.Parameters.ObserverAltitudeMetres, 0), AirSteps);
                var physical = AtmosphereShader.Integrate(graph, sampleRay, sampleReference);
                var geometry = graph.Less(sampleDepth, graph.Constant(1f));
                var scattering = graph.Select(geometry, physical.ScatteringRadiance,
                    graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor));
                var transmission = graph.Select(geometry, physical.Transmittance, graph.Constant(Vector3.One));
                if (mode == TidalCoveAirMode.Coastal)
                {
                    var mist = IntegrateMarineMist(shader, sampleUv, sampleDepth, useDensityLut: true, out var marineShadow);
                    // Preserve the previous sequential physical-air -> mist composition, including clear Sky.
                    scattering = graph.Add(graph.Scale(scattering, mist.Transmission), mist.ScatteringRadiance);
                    transmission = graph.Scale(transmission, mist.Transmission);
                    if (scene.ReferenceCoastQuality && materialCoast is not null)
                    {
                        var spray = IntegrateCoastalSpray(shader, sampleRay, marineShadow);
                        scattering = graph.Add(graph.Scale(scattering, spray.Transmission), spray.ScatteringRadiance);
                        transmission = graph.Scale(transmission, spray.Transmission);
                    }
                }
                return new ShaderVolumeTransportEvaluation(new(scattering, transmission), sampleDepth);
            });
            return VolumeTransportAuthoring.Composite(c, view, input, transport, "tidal-air");
        }
        var b = new RenderShaderBuilder(RenderShaderKind.Color); var g = b.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var incoming = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        // Use the nearest actual geometry, including the displaced water. The water-excluded donor Depth
        // would wrongly count an air path behind the front water surface.
        var depth = g.SampleDepth(b.Depth("tidalAirDepth", view.Depth), uv);
        var ray = VolumeFogShader.Ray(g, uv, depth, g.Constant(0f), g.Constant(AirMaxDistance));
        var model = scene.Sky.Model;
        // The model's observer is at this fixed world reference, so world Y=0 is sea level while the
        // runtime View supplies the moving Eye. No atmosphere rebuild occurs as the camera moves.
        var reference = airReference ??= new AtmosphereAerialReference(model, new(0, model.Parameters.ObserverAltitudeMetres, 0), AirSteps);
        var air = AtmosphereShader.Integrate(g, ray, reference);
        var color = AtmosphereShader.CompositeGeometry(g, incoming, depth, air);

        if (mode == TidalCoveAirMode.Coastal)
        {
            var mist = IntegrateMarineMist(b, uv, depth, useDensityLut: false, out var marineShadow);
            color = VolumeFogShader.Composite(g, color, mist.Record);
            if (scene.ReferenceCoastQuality && materialCoast is not null)
                color = VolumeFogShader.Composite(g, color, IntegrateCoastalSpray(b, ray, marineShadow).Record);
        }
        return c.Color("tidal-coastal-air", input, b.Build("tidalCoastalAir", color));
    }

    private ShaderVolumeFogResult IntegrateMarineMist(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat> depth, bool useDensityLut, out ShaderShadowMap2D sunShadow)
    {
            var g = b.Graph; var model = scene.Sky.Model;
            // Artistic distance-gated coastal haze supplements physical air. Preserve near geometry
            // and let the low horizon grow hazier; the camera-relative ramp is not a world weather field.
            var mistRay = VolumeFogShader.Ray(g, uv, depth, g.Constant(0f), g.Constant(MarineMaxDistance));
            var diffuseUp = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
            // Upward diffuse irradiance/pi is an explicit lookdev ambient approximation, not the sphere
            // mean Sky radiance. Its source remains the same atmosphere used by the Scene's IBL.
            var ambientDiffuseUp = g.Constant(new Vector3(diffuseUp.X, diffuseUp.Y, diffuseUp.Z) * MarineAmbientScale,
                ShaderSemantic.LinearColor);
            var solar = g.Constant(model.DirectSunIrradiance, ShaderSemantic.LinearColor);
            var sun = g.Constant(model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
            var shadow = b.Shadow("tidalAirSunDepth", scene.SunShadow);
            sunShadow = shadow;
            Native(g, "tidalAirMistPhase", ShaderValueType.Float, ShaderSemantic.None,
                [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("anisotropy", ShaderValueType.Float)],
                "(1.0-anisotropy*anisotropy)/(12.566370614359172*pow(1.0+anisotropy*anisotropy-2.0*anisotropy*clamp(dot(direction,sun),-1.0,1.0),1.5))");
            var phase = g.Call<ShaderFloat>("tidalAirMistPhase", null, ShaderValue.From(mistRay.Direction),
                ShaderValue.From(sun), ShaderValue.From(g.Constant(MarineAnisotropy)));
            if (!useDensityLut) Native(g, "tidalAirMistHeightFade", ShaderValueType.Float, ShaderSemantic.None,
                [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("start", ShaderValueType.Float), new("end", ShaderValueType.Float)],
                "1.0-smoothstep(start,end,position.y)");
            var densityTable = useDensityLut ? b.Texture("tidalAirDensityLut", MarineDensityLut) : null;
            return VolumeFogShader.Integrate(g, mistRay, point =>
            {
                // HeightExtinction clamps the exponent below sea level: underwater points never increase
                // the declared maximum density. The separate water-view recipe handles submersion.
                var extinction = useDensityLut ? MarineDensity(g, densityTable!, point.WorldPosition) : VolumeFogShader.HeightExtinction(g, point.WorldPosition,
                    g.Constant(MarineExtinction), g.Constant(0f), g.Constant(1f / MarineScaleHeight));
                var fade = useDensityLut ? g.Constant(1f) : g.Call<ShaderFloat>("tidalAirMistHeightFade", null, ShaderValue.From(point.WorldPosition),
                    ShaderValue.From(g.Constant(MarineTopStart)), ShaderValue.From(g.Constant(MarineTopEnd)));
                // Distance is this integration midpoint's distance from the near-plane ray origin,
                // not the surface's total depth. S and T therefore change together along the ray.
                var distanceT = g.Saturate(g.Scale(g.Subtract(point.Distance, g.Constant(MarineDistanceStart)),
                    g.Constant(1f / (MarineDistanceFull - MarineDistanceStart))));
                var distanceFade = g.Multiply(g.Multiply(distanceT, distanceT),
                    g.Subtract(g.Constant(3f), g.Scale(distanceT, g.Constant(2f))));
                var visibility = g.ShadowVisibility(shadow, point.WorldPosition);
                var radiance = g.Add(ambientDiffuseUp, g.Scale(solar, g.Multiply(phase, visibility)));
                return new ShaderVolumeFogSample(g.Multiply(g.Multiply(extinction, fade), distanceFade), radiance);
            }, AirSteps);
            // Near-camera air only. The separate water reflection recipe's surface-to-donor path is not
            // mist-integrated here; it keeps the accepted same-View SSR/Sky/Cloud contract.
    }
}

/// <summary>
/// A sparse current-layer spray recipe over eight authored shoreline supports. The current
/// Coast atlas supplies coverage, mass-mean age and completed clock. There are no retained
/// particles, crest-ejection trajectories, droplet identities or new History/Pass resources.
/// </summary>
internal sealed partial class TidalCovePipeline
{
    internal const int CoastalSprayCount = 8;
    internal const float CoastalSprayPeriodSeconds = 1.65f;
    internal const float CoastalSprayExtinction = 1.8f;
    internal const float CoastalSprayAmbientScale = .35f, CoastalSprayAlbedo = .97f;
    internal static readonly Vector3 CoastalSprayRadii = new(.14f, .07f, .09f);
    private const string SprayInvalid = "asfloat(2143289344)";

    private static string SprayFinite(string value)
        => "all((asuint(" + value + ")&2139095040)!=2139095040)";

    // Same triangle-interpolated Ground used by water and its optical contacts. Author eight
    // fixed near-shore supports; this searches only at candidate creation, not per Tick.
    private Vector3 CoastalSpraySupport(int index)
    {
        float x = -8.4f + index * 2.4f;
        float low = -8f, high = 12f;
        for (int step = 0; step < 24; step++)
        {
            float z = (low + high) * .5f;
            if (scene.Ground.Sample(new(x, 0, z)) < -.12f) low = z; else high = z;
        }
        return new(x, Runup.MeanWaterHeight, (low + high) * .5f);
    }

    private ShaderVolumeFogResult IntegrateCoastalSpray(RenderShaderBuilder shader, ShaderVolumeFogRay ray,
        ShaderShadowMap2D sunShadow)
    {
        if (!scene.ReferenceCoastQuality || materialCoast is null)
            throw new InvalidOperationException("TIDAL_SPRAY_REQUIRES_REFERENCE_MATERIAL_COAST");
        var g = shader.Graph;
        var composition = materialCoast;
        var foam = composition.Options.Coast.Foam;
        if (foam.Boundary != WaterFoamBoundary.Clear
            || composition.Field.Extent != new RenderBufferExtent(2 * foam.Resolution, foam.Resolution)
            || composition.Field.Format != RenderBufferFormat.Rgba32Float)
            throw new InvalidOperationException("TIDAL_SPRAY_COAST_FIELD");
        var coast = shader.Buffer("tidalSprayCoast", composition.Field, TextureFilter.Linear, TextureAddress.Clamp);
        var bounds = g.Constant(new Vector4(composition.Options.MaximumAgeSeconds,
            composition.Options.MaximumMaterialCoordinateMagnitude, composition.Options.MinimumLiveCoverage, 0));

        // Read the documented two-tile layout without declaring coordinate reader helpers.
        // Fixed supports have CPU-checked Clear-domain UVs and the same slot-local half-texel
        // clamp as SampleMaterial. Age is moments.x/coverage, never the clock channel.
        string valid = SprayFinite("meta") + "&&meta.x>=0.0&&meta.x<=1.0&&abs(meta.y)<=86400.0"
            + "&&meta.z>=0.0&&meta.z<=1.0&&(meta.w==0.0||meta.w==1.0)&&"
            + SprayFinite("moment") + "&&moment.w==0.0&&moment.x>=0.0"
            + "&&moment.x<=meta.x*(bounds.x+max(bounds.x,1.0)*0.00001)"
            + "&&all(abs(moment.yz)<=meta.x*(bounds.y+max(bounds.y,1.0)*0.00001))";
        string age = "min(moment.x/max(meta.x,1e-20),bounds.x)";
        string cycle = "frac(clock/period+phase)";
        Native(g, "tidalSprayCenter", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("support", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("clock", ShaderValueType.Float),
                new("phase", ShaderValueType.Float), new("period", ShaderValueType.Float)],
            "(" + SprayFinite("support") + "&&" + SprayFinite("clock") + "&&abs(clock)<=86400.0"
            + "&&" + SprayFinite("phase") + "&&phase>=0.0&&phase<1.0&&period==1.65?"
            + "support+float3(0.12*sin(6.283185307179586*" + cycle + "),"
            + "0.10+0.36*4.0*" + cycle + "*(1.0-" + cycle + "),0.08*sin(12.566370614359172*" + cycle + "))"
            + ":float3(" + SprayInvalid + "))");

        // Ray/ellipsoid roots are clipped to [0, same-View opaque distance]. Computing
        // the entire short chord avoids missing centimetre spray in an 8-step/180m march.
        string q = "((origin-center)/radii)", d = "(direction/radii)";
        string a = "dot(" + d + "," + d + ")", b = "dot(" + q + "," + d + ")";
        Native(g, "tidalSprayCoefficients", ShaderValueType.Float4, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("distance", ShaderValueType.Float), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("radii", ShaderValueType.Float3)],
            "(" + SprayFinite("origin") + "&&" + SprayFinite("direction") + "&&dot(direction,direction)>0.5&&dot(direction,direction)<1.5"
            + "&&" + SprayFinite("distance") + "&&distance>=0.0&&distance<=180.0&&" + SprayFinite("center")
            + "&&" + SprayFinite("radii") + "&&all(radii>=0.01)&&all(radii<=0.6)&&" + SprayFinite(q) + "&&" + SprayFinite(d)
            + "?float4(" + a + "," + b + ",dot(" + q + "," + q + ")-1.0,distance):float4(" + SprayInvalid + "))");
        string discriminant = "(coefficients.y*coefficients.y-coefficients.x*coefficients.z)";
        string root = "sqrt(max(" + discriminant + ",0.0))";
        string chord = "max(0.0,min(coefficients.w,(-coefficients.y+" + root + ")/coefficients.x)"
            + "-max(0.0,(-coefficients.y-" + root + ")/coefficients.x))";
        string pulse = "pow(sin(3.141592653589793*frac(meta.y/1.65+phase)),2.0)";
        string source = "(meta.w==1.0&&meta.x>bounds.z?smoothstep(0.08,0.4,meta.x)*(1.0-smoothstep(0.25,1.75," + age + ")):0.0)";
        Native(g, "tidalSprayChord", ShaderValueType.Float, ShaderSemantic.None,
            [new("coefficients", ShaderValueType.Float4), new("meta", ShaderValueType.Float4), new("moment", ShaderValueType.Float4),
                new("bounds", ShaderValueType.Float4), new("phase", ShaderValueType.Float), new("extinction", ShaderValueType.Float)],
            "(" + valid + "&&" + SprayFinite("coefficients") + "&&coefficients.x>0.0&&coefficients.w>=0.0&&coefficients.w<=180.0"
            + "&&" + SprayFinite("phase") + "&&phase>=0.0&&phase<1.0&&extinction==1.8&&" + SprayFinite(discriminant) + "?"
            + "(" + discriminant + ">0.0?" + chord + "*extinction*" + source + "*" + pulse + ":0.0):" + SprayInvalid + ")");

        var tau = g.Constant(0f);
        for (int index = 0; index < CoastalSprayCount; index++)
        {
            Vector3 support = CoastalSpraySupport(index);
            Vector3 relative = support - foam.Origin;
            Vector2 uv = new(Vector3.Dot(relative, foam.AxisU) / foam.Size.X,
                Vector3.Dot(relative, foam.AxisV) / foam.Size.Y);
            if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X < 0 || uv.Y < 0 || uv.X >= 1 || uv.Y >= 1)
                throw new InvalidOperationException("TIDAL_SPRAY_SUPPORT_OUTSIDE_CLEAR_FIELD");
            float half = .5f / foam.Resolution;
            uv = Vector2.Clamp(uv, new(half), new(1 - half));
            var meta = g.Sample(coast, g.Constant(new Vector2(uv.X * .5f, uv.Y)), g.Constant(0f));
            var moment = g.Sample(coast, g.Constant(new Vector2(.5f + uv.X * .5f, uv.Y)), g.Constant(0f));
            var phase = g.Constant((index * .173f) % 1f);
            var center = g.Call<ShaderFloat3>("tidalSprayCenter", null,
                ShaderValue.From(g.Constant(support, ShaderSemantic.WorldPosition)), ShaderValue.From(g.Component(meta, 1)),
                ShaderValue.From(phase), ShaderValue.From(g.Constant(CoastalSprayPeriodSeconds)));
            var coefficients = g.Call<ShaderFloat4>("tidalSprayCoefficients", null, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction),
                ShaderValue.From(ray.Distance), ShaderValue.From(center), ShaderValue.From(g.Constant(CoastalSprayRadii)));
            tau = g.Add(tau, g.Call<ShaderFloat>("tidalSprayChord", null, ShaderValue.From(coefficients), ShaderValue.From(meta),
                ShaderValue.From(moment), ShaderValue.From(bounds), ShaderValue.From(phase), ShaderValue.From(g.Constant(CoastalSprayExtinction))));
        }
        var transmission = g.Exp(g.Scale(tau, g.Constant(-1f)));
        var opacity = g.Subtract(g.Constant(1f), transmission);
        var sky = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        var ambient = g.Constant(new Vector3(sky.X, sky.Y, sky.Z) * CoastalSprayAmbientScale, ShaderSemantic.LinearColor);
        var solar = g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor);
        var sun = g.Constant(scene.Sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
        // The Coastal Air branch has already declared this identical normalized HG phase.
        var phaseLight = g.Call<ShaderFloat>("tidalAirMistPhase", null, ShaderValue.From(ray.Direction),
            ShaderValue.From(sun), ShaderValue.From(g.Constant(MarineAnisotropy)));
        // One shared shadow visibility keeps this sparse, thin near-shore layer bounded in
        // cost. Local per-droplet shadow variation and physical multiple scattering are absent.
        Vector3 commonShadowPoint = (CoastalSpraySupport(3) + CoastalSpraySupport(4)) * .5f + new Vector3(0, .3f, 0);
        var visibility = g.ShadowVisibility(sunShadow, g.Constant(commonShadowPoint, ShaderSemantic.WorldPosition));
        var radiance = g.Scale(g.Add(ambient, g.Scale(solar, g.Multiply(phaseLight, visibility))), g.Constant(CoastalSprayAlbedo));
        var scattering = g.Scale(radiance, opacity);
        Native(g, "tidalSprayRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("s", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("t", ShaderValueType.Float)],
            "(" + SprayFinite("s") + "&&all(s>=0.0)&&" + SprayFinite("t") + "&&t>=0.0&&t<=1.0?float4(s,t):float4(" + SprayInvalid + "))");
        // Keep the eight analytic calls as reusable bounded Compute functions rather
        // than duplicating their root/intermediate guards in every lowered expression.
        g.OutlineComputeNativeFunctions("tidalSprayCenter", "tidalSprayCoefficients", "tidalSprayChord", "tidalSprayRecord");
        var record = g.Call<ShaderFloat4>("tidalSprayRecord", null, ShaderValue.From(scattering), ShaderValue.From(transmission));
        return new(scattering, transmission, record);
    }
}
