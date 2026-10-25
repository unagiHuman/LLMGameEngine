using System.Numerics;

namespace Engine.Rendering;

public sealed record ShaderAtmosphereGpuFrame(ShaderExpr<ShaderFloat3> SunDirection,
    ShaderExpr<ShaderFloat3> SolarIrradiance, ShaderExpr<ShaderFloat> ObserverAltitudeMetres,
    ShaderExpr<ShaderFloat3> ReferenceWorldPosition);
public sealed record ShaderAtmosphereGpuPoint(ShaderExpr<ShaderFloat3> WorldPosition,
    ShaderExpr<ShaderFloat> AltitudeMetres, ShaderExpr<ShaderFloat> SunZenithCosine);
public sealed record ShaderAtmosphereGpuLighting(ShaderExpr<ShaderFloat3> DirectSolarIrradiance,
    ShaderExpr<ShaderFloat3> IsotropicRadiance);
public delegate ShaderAtmosphereGpuLighting AtmosphereGpuLightingBuilder(ShaderAtmosphereGpuPoint point);
public delegate ShaderExpr<ShaderFloat3> AtmosphereGpuGroundBuilder(ShaderAtmosphereGpuPoint point);

/// <summary>Public spherical sky and local aerial integration. Lookup producers and lighting readers are explicit graph callbacks.</summary>
public static class AtmosphereGpuShader
{
    private static readonly ShaderSourceSpan Source = new("<AtmosphereGpuShader>", Symbol: "AtmosphereGpuShader");

    public static ShaderAtmosphereAerialResult Integrate(ShaderGraphBuilder g, ShaderVolumeFogRay ray,
        ShaderExpr<ShaderBool> background, AtmosphereModel model, ShaderAtmosphereGpuFrame frame,
        AtmosphereGpuLightingBuilder lighting, AtmosphereGpuGroundBuilder? ground = null, int steps = 16)
    {
        ArgumentNullException.ThrowIfNull(g); ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(lighting);
        if (steps is not (8 or 16 or 32)) throw new RenderContractException("ATMOSPHERE_GPU_STEPS");
        AtmosphereShader.RegisterIntegrationFunctions(g);
        Register(g);
        var p = model.Parameters;
        var scale = g.Constant(p.MetresPerWorldUnit);
        var radius = g.Add(g.Constant(p.PlanetRadiusMetres), frame.ObserverAltitudeMetres);
        var top = g.Constant(p.AtmosphereRadiusMetres - p.PlanetRadiusMetres);
        var original = Call<ShaderFloat3>(g, "atmosphereAerialOffset", ray.Origin, frame.ReferenceWorldPosition, scale);
        var originalHeight = Call<ShaderFloat>(g, "atmosphereAerialAltitude", original, radius, frame.ObserverAltitudeMetres);
        var underground = g.Less(originalHeight, g.Constant(0f));
        // A geometry start already inside the opaque planet has no atmospheric path. Keep unused lookup queries in-domain.
        var origin = g.Select(underground, g.Constant(Vector3.Zero), original);
        var h0 = Call<ShaderFloat>(g, "atmosphereAerialAltitude", origin, radius, frame.ObserverAltitudeMetres);
        var viewMu = Call<ShaderFloat>(g, "atmosGpuRadialCos", origin, ray.Direction, radius, h0, frame.ObserverAltitudeMetres);
        var interval = Call<ShaderFloat2>(g, "atmosGpuInterval", h0, viewMu, g.Constant(p.PlanetRadiusMetres), top);
        var skyDistance = X(g, interval);
        var localLimit = g.Constant(MathF.Min(10_000f, p.PlanetRadiusMetres * .01f));
        var geometryDistance = Call<ShaderFloat>(g, "atmosphereAerialDistance",
            g.Select(background, frame.ReferenceWorldPosition, ray.Origin), ray.Direction, g.Select(background, g.Constant(0f), ray.Distance),
            frame.ReferenceWorldPosition, scale, localLimit);
        // Opaque planet also clips geometry transport; do not integrate a below-ground density/LUT query.
        var distance = g.Select(background, skyDistance, g.Select(underground, g.Constant(0f), g.Min(geometryDistance, skyDistance)));
        var phase = Call<ShaderFloat2>(g, "atmosphereAerialPhase", ray.Direction, frame.SunDirection, g.Constant(p.MieAnisotropy));
        var betaR = g.Constant(p.RayleighScatteringPerMetre); var betaM = g.Constant(p.MieScatteringPerMetre);
        var absorbM = g.Constant(p.MieAbsorptionPerMetre); var absorbO = g.Constant(p.OzoneAbsorptionPerMetre);
        var scattering = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        var transmission = g.Constant(Vector3.One);
        var closest = Call<ShaderFloat>(g, "atmosGpuClosest", origin, ray.Direction, radius, distance);
        var count = g.Constant((float)steps);
        var left = Call<ShaderFloat>(g, "atmosGpuLeft", distance, closest, count);
        if (RenderBuildConfiguration.UseVolumeSpatialSkipping || RenderBuildConfiguration.VolumeTransmittanceCutoff > 0f) (scattering, transmission) = AtmosphereIntegrationDomains.Integrate(g, ray, background, p, frame, lighting, steps, origin, radius, top, scale, distance, phase, betaR, betaM, absorbM, absorbO, closest, count, left, scattering, transmission); else for (int i = 0; i < steps; i++)
        {
            var segment = Call<ShaderFloat2>(g, "atmosGpuSegment", distance, closest, g.Constant((float)i), count, left);
            var midpoint = g.Select(background, X(g, segment), g.Scale(distance, g.Constant((i + .5f) / steps)));
            var length = g.Select(background, Y(g, segment), g.Scale(distance, g.Constant(1f / steps)));
            var point = Call<ShaderFloat3>(g, "atmosphereAerialPoint", origin, ray.Direction, midpoint);
            var altitude = Call<ShaderFloat>(g, "atmosphereAerialAltitude", point, radius, frame.ObserverAltitudeMetres);
            var sunMu = Call<ShaderFloat>(g, "atmosGpuRadialCos", point, frame.SunDirection, radius, altitude, frame.ObserverAltitudeMetres);
            var world = Call<ShaderFloat3>(g, "atmosGpuWorld", point, frame.ReferenceWorldPosition, scale);
            var density = Call<ShaderFloat3>(g, "atmosphereAerialDensity", altitude, top, g.Constant(p.RayleighScaleHeightMetres),
                g.Constant(p.MieScaleHeightMetres), g.Constant(p.OzoneCentreAltitudeMetres), g.Constant(p.OzoneHalfWidthMetres));
            var incident = lighting(new(world, altitude, sunMu));
            var extinction = Call<ShaderFloat3>(g, "atmosphereAerialExtinction", density, betaR, betaM, absorbM, absorbO);
            var source = Call<ShaderFloat3>(g, "atmosphereAerialSource", density, betaR, betaM, phase, incident.DirectSolarIrradiance);
            var isotropic = Call<ShaderFloat3>(g, "atmosGpuIsotropicSource", density, betaR, betaM, incident.IsotropicRadiance);
            var tau = g.Scale(extinction, length);
            var integral = Call<ShaderFloat3>(g, "atmosphereAerialSegment", tau, length);
            scattering = g.Add(scattering, g.Multiply(g.Multiply(g.Add(source, isotropic), integral), transmission));
            transmission = g.Multiply(transmission, Call<ShaderFloat3>(g, "atmosphereAerialAttenuation", tau));
        }
        var terminal = Call<ShaderFloat3>(g, "atmosphereAerialPoint", origin, ray.Direction, skyDistance);
        var terminalAltitude = Call<ShaderFloat>(g, "atmosphereAerialAltitude", terminal, radius, frame.ObserverAltitudeMetres);
        var terminalMu = Call<ShaderFloat>(g, "atmosGpuRadialCos", terminal, frame.SunDirection, radius, terminalAltitude, frame.ObserverAltitudeMetres);
        if (ground is not null)
        {
            if (RenderBuildConfiguration.UseVolumeSpatialSkipping || RenderBuildConfiguration.VolumeTransmittanceCutoff > 0f) scattering = AtmosphereIntegrationDomains.AddGround(g, background, interval, terminal, terminalAltitude, terminalMu, frame, scale, ground, scattering, transmission); else { var value = ground(new(Call<ShaderFloat3>(g, "atmosGpuWorld", terminal, frame.ReferenceWorldPosition, scale), terminalAltitude, terminalMu));
            scattering = g.Add(scattering, g.Select(g.Select(background, g.Less(g.Constant(.5f), Y(g, interval)), g.Constant(false)),
                g.Multiply(value, transmission), g.Constant(Vector3.Zero, ShaderSemantic.LinearColor))); }
        }
        return new(scattering, transmission);
    }

    public static ShaderExpr<ShaderFloat3> SolarDisc(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> direction,
        ShaderAtmosphereGpuFrame frame, ShaderExpr<ShaderFloat3> attenuatedIrradiance, float angularRadius)
    {
        var radiance = g.Scale(attenuatedIrradiance, g.Constant(1f / (MathF.PI * MathF.Pow(MathF.Sin(angularRadius), 2f))));
        return g.Select(g.Less(g.Dot(direction, frame.SunDirection), g.Constant(MathF.Cos(angularRadius))),
            g.Constant(Vector3.Zero, ShaderSemantic.LinearColor), radiance);
    }

    public static ShaderExpr<ShaderFloat> Altitude(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> worldPosition,
        AtmosphereModel model, ShaderAtmosphereGpuFrame frame)
    {
        AtmosphereShader.RegisterPositionFunctions(g);
        var offset = Call<ShaderFloat3>(g, "atmosphereAerialOffset", worldPosition, frame.ReferenceWorldPosition,
            g.Constant(model.Parameters.MetresPerWorldUnit));
        return Call<ShaderFloat>(g, "atmosphereAerialAltitude", offset,
            g.Add(g.Constant(model.Parameters.PlanetRadiusMetres), frame.ObserverAltitudeMetres), frame.ObserverAltitudeMetres);
    }

    /// <summary>Validate an ordinary Float3 sun parameter and give it an explicit WorldDirection contract. Does not normalize.</summary>
    public static ShaderExpr<ShaderFloat3> DirectionToSun(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> value)
    {
        Function(g, "atmosGpuSunDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [new("value", ShaderValueType.Float3)],
            "(all((asuint(value)&2139095040)!=2139095040)&&abs(dot(value,value)-1.0)<=0.0001?value:float3(asfloat(2143289344)))");
        return Call<ShaderFloat3>(g, "atmosGpuSunDirection", value);
    }

    /// <summary>Solar transmission at an arbitrary local World position, using the declared GPU producer and spherical radial direction.</summary>
    public static ShaderExpr<ShaderFloat3> SolarTransmittance(ShaderGraphBuilder g, ShaderSampled2D resource,
        ShaderExpr<ShaderFloat3> worldPosition, AtmosphereModel model, AtmosphereLookupSettings settings, ShaderAtmosphereGpuFrame frame)
    {
        var altitude = Altitude(g, worldPosition, model, frame);
        var offset = Call<ShaderFloat3>(g, "atmosphereAerialOffset", worldPosition, frame.ReferenceWorldPosition, g.Constant(model.Parameters.MetresPerWorldUnit));
        RegisterRadialCosine(g);
        var cosine = Call<ShaderFloat>(g, "atmosGpuRadialCos", offset, frame.SunDirection,
            g.Add(g.Constant(model.Parameters.PlanetRadiusMetres), frame.ObserverAltitudeMetres), altitude, frame.ObserverAltitudeMetres);
        // Points inside the opaque planet have zero solar transmission. Query the boundary as a safe unused input;
        // Color/Compute resource readers validate even expressions whose final contribution is zero.
        var transmission = AtmosphereLookupShader.Transmittance(g, resource, g.Max(altitude, g.Constant(0f)), cosine, model, settings);
        return g.Select(g.Less(altitude, g.Constant(0f)), g.Constant(Vector3.Zero), transmission);
    }

    private static ShaderExpr<T> Call<T>(ShaderGraphBuilder g, string name, params object[] values) where T : struct
        => g.Call<T>(name, Source, values.Select(value => value switch
        {
            ShaderExpr<ShaderFloat> x => ShaderValue.From(x),
            ShaderExpr<ShaderFloat2> x => ShaderValue.From(x),
            ShaderExpr<ShaderFloat3> x => ShaderValue.From(x),
            ShaderExpr<ShaderFloat4> x => ShaderValue.From(x),
            ShaderExpr<ShaderBool> x => ShaderValue.From(x),
            _ => throw new RenderContractException("ATMOSPHERE_SHADER_ARGUMENT")
        }).ToArray());

    private static void Function(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });

    private static void Register(ShaderGraphBuilder g)
    {
        Function(g, "atmosGpuX", ShaderValueType.Float, ShaderSemantic.None, [new("v", ShaderValueType.Float2)], "v.x");
        Function(g, "atmosGpuY", ShaderValueType.Float, ShaderSemantic.None, [new("v", ShaderValueType.Float2)], "v.y");
        const string b = "(R+h)*mu", c = "(h-H)*(2.0*R+h+H)";
        string topRoot = "sqrt(max(0.0," + b + "*" + b + "-" + c + "))";
        string topDistance = "(" + b + ">0.0?(-" + c + ")/(" + b + "+" + topRoot + "):-" + b + "+" + topRoot + ")";
        string groundD = "(" + b + "*" + b + "-h*(2.0*R+h))";
        string groundHit = "(" + b + "<0.0&&" + groundD + ">=0.0)";
        string groundDistance = "(h*(2.0*R+h)/(-" + b + "+sqrt(max(0.0," + groundD + "))))";
        Function(g, "atmosGpuInterval", ShaderValueType.Float2, ShaderSemantic.None,
            [new("h", ShaderValueType.Float), new("mu", ShaderValueType.Float), new("R", ShaderValueType.Float), new("H", ShaderValueType.Float)],
            "(h>=0.0&&h<=H&&abs(mu)<=1.0001?float2(" + groundHit + "?" + groundDistance + ":" + topDistance + "," + groundHit + "?1.0:0.0):float2(asfloat(2143289344)))");
        RegisterRadialCosine(g);
        Function(g, "atmosGpuWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3), new("reference", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("scale", ShaderValueType.Float)], "reference+p/scale");
        Function(g, "atmosGpuClosest", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3), new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("radius", ShaderValueType.Float), new("distance", ShaderValueType.Float)],
            "clamp(-dot(p,d)-radius*d.y,0.0,distance)");
        // Same quadratic subdivision as the CPU long-ray solver; concentrated around minimum spherical altitude.
        Function(g, "atmosGpuLeft", ShaderValueType.Float, ShaderSemantic.None,
            [new("distance", ShaderValueType.Float), new("closest", ShaderValueType.Float), new("count", ShaderValueType.Float)],
            "(closest<=0.0?0.0:(closest>=distance?count:clamp(floor(count*closest/max(distance,1e-20)+0.5),1.0,count-1.0)))");
        const string left = "left";
        string Boundary(string index) => "(" + index + "<=0.0?0.0:(" + index + ">=count?distance:(" + index + "<=" + left
            + "?closest*(1.0-pow(1.0-" + index + "/max(" + left + ",1.0),2.0)):closest+(distance-closest)*pow((" + index + "-" + left + ")/max(count-" + left + ",1.0),2.0))))";
        string start = Boundary("index"), end = Boundary("(index+1.0)");
        Function(g, "atmosGpuSegment", ShaderValueType.Float2, ShaderSemantic.None,
            [new("distance", ShaderValueType.Float), new("closest", ShaderValueType.Float), new("index", ShaderValueType.Float), new("count", ShaderValueType.Float), new("left", ShaderValueType.Float)],
            "float2((" + start + "+" + end + ")*0.5," + end + "-" + start + ")");
        Function(g, "atmosGpuIsotropicSource", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("density", ShaderValueType.Float3), new("betaR", ShaderValueType.Float3), new("betaM", ShaderValueType.Float3), new("radiance", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(betaR*density.x+betaM*density.y)*radiance");
    }
    private static ShaderExpr<ShaderFloat> X(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> value) => Call<ShaderFloat>(g, "atmosGpuX", value);
    private static ShaderExpr<ShaderFloat> Y(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> value) => Call<ShaderFloat>(g, "atmosGpuY", value);
    private static void RegisterRadialCosine(ShaderGraphBuilder g)
        => Function(g, "atmosGpuRadialCos", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3), new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("radius", ShaderValueType.Float), new("h", ShaderValueType.Float), new("observer", ShaderValueType.Float)],
            "(all((asuint(p)&2139095040)!=2139095040)&&all((asuint(d)&2139095040)!=2139095040)"
            + "&&abs(dot(d,d)-1.0)<=0.0001&&all((asuint(float3(radius,h,observer))&2139095040)!=2139095040)"
            + "&&radius+h-observer>0.0?clamp((dot(p,d)+radius*d.y)/(radius+h-observer),-1.0,1.0):asfloat(2143289344))");
}
