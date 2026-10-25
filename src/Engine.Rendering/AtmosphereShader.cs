using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>Single-scattered linear HDR radiance and RGB Beer-Lambert transmission. Transmission is numerical, not color.</summary>
public sealed record ShaderAtmosphereAerialResult(ShaderExpr<ShaderFloat3> ScatteringRadiance,
    ShaderExpr<ShaderFloat3> Transmittance);

/// <summary>A CPU reference for the same bounded aerial approximation as AtmosphereShader, rather than the long-ray sky solver.</summary>
public readonly record struct AtmosphereAerialSample(Vector3 ScatteringRadiance, Vector3 Transmittance)
{
    /// <summary>Linear RGB composition; alpha belongs to the input and is retained.</summary>
    public Vector4 Composite(Vector4 input)
    {
        if (!float.IsFinite(input.X) || !float.IsFinite(input.Y) || !float.IsFinite(input.Z) || !float.IsFinite(input.W)
            || !RenderMath.Finite(ScatteringRadiance) || !RenderMath.Finite(Transmittance)
            || Vector3.Min(ScatteringRadiance, Vector3.Zero) != Vector3.Zero
            || Vector3.Min(Transmittance, Vector3.Zero) != Vector3.Zero
            || Vector3.Max(Transmittance, Vector3.One) != Vector3.One)
            throw new RenderContractException("ATMOSPHERE_AERIAL_NUMERIC_RESULT");
        Vector3 rgb = new Vector3(input.X, input.Y, input.Z) * Transmittance + ScatteringRadiance;
        if (!RenderMath.Finite(rgb)) throw new RenderContractException("ATMOSPHERE_AERIAL_NUMERIC_RESULT");
        return new(rgb, input.W);
    }
}

/// <summary>An explicit CPU solar lookup knot. Irradiance is linear beam-normal RGB, with opaque-ground solar occultation.</summary>
public readonly record struct AtmosphereAerialSolarKnot(float AltitudeMetres, Vector3 Irradiance);

/// <summary>
/// Immutable short-ray source and CPU reference. ReferenceWorldPosition is the model's observer at its +Y radial pole.
/// The spherical altitude is retained, but solar attenuation uses 17 radial altitude knots: lateral changes to the solar
/// horizon are approximated. Both ray length and local position are limited to min(10 km, 1% of the planet radius).
/// Creation computes the knots once. Evaluate does no nested solar integration and uses the same 8/16 midpoint segments as the shader.
/// This is single scattering without multiple scattering, ground bounce, geometry shadows or a solar disc.
/// </summary>
public sealed class AtmosphereAerialReference
{
    private readonly AtmosphereAerialSolarKnot[] knots;
    public AtmosphereModel Model { get; }
    public Vector3 ReferenceWorldPosition { get; }
    public int Steps { get; }
    public float LocalRadiusMetres { get; }
    public AtmosphereAerialSolarKnot[] SolarKnots => knots.ToArray();
    internal ReadOnlySpan<AtmosphereAerialSolarKnot> KnotData => knots;

    public AtmosphereAerialReference(AtmosphereModel model, Vector3 referenceWorldPosition, int steps = AtmosphereShader.MinimumSteps)
    {
        ArgumentNullException.ThrowIfNull(model);
        AtmosphereShader.ValidateSteps(steps);
        if (!RenderMath.Finite(referenceWorldPosition)) throw new RenderContractException("ATMOSPHERE_AERIAL_REFERENCE");
        Model = model; ReferenceWorldPosition = referenceWorldPosition; Steps = steps;
        LocalRadiusMetres = MathF.Min(AtmosphereShader.MaximumLocalDistanceMetres, model.Parameters.PlanetRadiusMetres * .01f);
        float top = model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres;
        float lower = MathF.Max(0f, model.Parameters.ObserverAltitudeMetres - LocalRadiusMetres);
        float upper = MathF.Min(MathF.BitDecrement(top), model.Parameters.ObserverAltitudeMetres + LocalRadiusMetres);
        knots = new AtmosphereAerialSolarKnot[AtmosphereShader.SolarKnotCount];
        for (int i = 0; i < knots.Length; i++)
        {
            // More knots near the lower, denser layer, without an unbounded per-pixel solar march.
            float fraction = (float)i / (knots.Length - 1);
            float altitude = i == knots.Length - 1 ? upper : lower + (upper - lower) * (fraction * fraction);
            if (i > 0 && altitude <= knots[i - 1].AltitudeMetres)
                throw new RenderContractException("ATMOSPHERE_AERIAL_SOLAR_KNOTS");
            Vector3 irradiance = model.DirectSunIrradianceAtAltitude(altitude);
            if (!RenderMath.Finite(irradiance) || Vector3.Min(irradiance, Vector3.Zero) != Vector3.Zero)
                throw new RenderContractException("ATMOSPHERE_AERIAL_SOLAR_KNOTS");
            knots[i] = new(altitude, irradiance);
        }
    }

    /// <summary>
    /// Evaluate a finite normalized world ray. The caller supplies the already clipped geometry distance, in world units.
    /// Clear sky is a separate background pass and must not be evaluated as an arbitrary maximum-length geometry ray.
    /// This reference permits zero length and rejects rays outside the stated local domain.
    /// </summary>
    public AtmosphereAerialSample Evaluate(Vector3 rayOrigin, Vector3 normalizedRayDirection, float distanceWorldUnits)
    {
        var p = Model.Parameters;
        if (!RenderMath.Finite(rayOrigin) || !RenderMath.Finite(normalizedRayDirection)
            || MathF.Abs(normalizedRayDirection.LengthSquared() - 1f) > .0001f
            || !float.IsFinite(distanceWorldUnits) || distanceWorldUnits < 0f || distanceWorldUnits > VolumeFogShader.MaximumDistance)
            throw new RenderContractException("ATMOSPHERE_AERIAL_RAY");
        Vector3 origin = (rayOrigin - ReferenceWorldPosition) * p.MetresPerWorldUnit;
        float distance = distanceWorldUnits * p.MetresPerWorldUnit;
        Vector3 end = origin + normalizedRayDirection * distance;
        float limitSquared = LocalRadiusMetres * LocalRadiusMetres;
        if (!RenderMath.Finite(origin) || !RenderMath.Finite(end) || !float.IsFinite(distance) || distance > LocalRadiusMetres
            || !float.IsFinite(origin.LengthSquared()) || origin.LengthSquared() > limitSquared
            || !float.IsFinite(end.LengthSquared()) || end.LengthSquared() > limitSquared)
            throw new RenderContractException("ATMOSPHERE_AERIAL_LOCAL_RANGE");
        float cosine = Math.Clamp(Vector3.Dot(normalizedRayDirection, p.SunDirection), -1f, 1f);
        float phaseR = 3f / (16f * MathF.PI) * (1f + cosine * cosine);
        float g = p.MieAnisotropy;
        float phaseM = (1f - g * g) / (4f * MathF.PI * MathF.Pow(1f + g * g - 2f * g * cosine, 1.5f));
        float step = distance / Steps;
        Vector3 scattering = Vector3.Zero, transmission = Vector3.One;
        for (int i = 0; i < Steps; i++)
        {
            Vector3 point = origin + normalizedRayDirection * (step * (i + .5f));
            float altitude = Altitude(point, p);
            Vector3 density = Model.DensityAtAltitude(altitude);
            Vector3 extinction = p.RayleighScatteringPerMetre * density.X
                + (p.MieScatteringPerMetre + p.MieAbsorptionPerMetre) * density.Y
                + p.OzoneAbsorptionPerMetre * density.Z;
            Vector3 source = (p.RayleighScatteringPerMetre * (density.X * phaseR)
                + p.MieScatteringPerMetre * (density.Y * phaseM)) * SolarAtAltitude(altitude);
            Vector3 tau = extinction * step;
            Vector3 integral = new(SegmentIntegral(tau.X, step), SegmentIntegral(tau.Y, step), SegmentIntegral(tau.Z, step));
            scattering += source * integral * transmission;
            transmission *= new Vector3(MathF.Exp(-tau.X), MathF.Exp(-tau.Y), MathF.Exp(-tau.Z));
        }
        if (!RenderMath.Finite(scattering) || !RenderMath.Finite(transmission))
            throw new RenderContractException("ATMOSPHERE_AERIAL_NUMERIC_RESULT");
        return new(scattering, transmission);
    }

    internal static float Altitude(Vector3 pointMetres, AtmosphereParameters p)
    {
        float radius = p.PlanetRadiusMetres + p.ObserverAltitudeMetres;
        float numerator = 2f * pointMetres.Y + Vector3.Dot(pointMetres, pointMetres) / radius;
        // Rationalized radius difference preserves near-ground metre-scale altitude beside a large planet radius.
        return p.ObserverAltitudeMetres + numerator / (MathF.Sqrt(1f + numerator / radius) + 1f);
    }
    private Vector3 SolarAtAltitude(float altitude)
    {
        if (altitude < 0f || altitude > Model.Parameters.AtmosphereRadiusMetres - Model.Parameters.PlanetRadiusMetres)
            return Vector3.Zero;
        for (int i = 1; i < knots.Length; i++)
            if (altitude < knots[i].AltitudeMetres)
            {
                var lower = knots[i - 1]; var upper = knots[i];
                float fraction = Math.Clamp((altitude - lower.AltitudeMetres) / (upper.AltitudeMetres - lower.AltitudeMetres), 0f, 1f);
                return lower.Irradiance + (upper.Irradiance - lower.Irradiance) * fraction;
            }
        return knots[^1].Irradiance;
    }
    private static float SegmentIntegral(float tau, float step)
        => step * (tau < .001f ? 1f + tau * (-.5f + tau * (1f / 6f - tau / 24f)) : (1f - MathF.Exp(-tau)) / tau);
}

/// <summary>
/// Public typed short-distance Rayleigh/Mie/ozone integration. No framebuffer-sized numerical intermediates are required.
/// 8/16 segments are expanded at declaration time; immutable coefficients and bounded solar lookup are Cook dependencies.
/// </summary>
public static class AtmosphereShader
{
    public const int MinimumSteps = 8;
    public const int MaximumSteps = 16;
    public const int SolarKnotCount = 17;
    public const float MaximumLocalDistanceMetres = 10_000f;
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<AtmosphereShader>", Symbol: "AtmosphereShader");

    /// <summary>Integrate a public View ray using immutable model coefficients and an explicit local reference position.</summary>
    public static ShaderAtmosphereAerialResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        AtmosphereModel model, Vector3 referenceWorldPosition, int steps = MinimumSteps)
        => Integrate(graph, ray, new AtmosphereAerialReference(model, referenceWorldPosition, steps));

    /// <summary>Uses the same precomputed source as Reference.Evaluate. Invalid distance, direction or local position stays diagnostic NaN.</summary>
    public static ShaderAtmosphereAerialResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        AtmosphereAerialReference reference)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(ray); ArgumentNullException.ThrowIfNull(reference);
        RegisterIntegrationFunctions(graph);
        var p = reference.Model.Parameters;
        var scale = graph.Constant(p.MetresPerWorldUnit, Source);
        var anchor = graph.Constant(reference.ReferenceWorldPosition, ShaderSemantic.WorldPosition, Source);
        var localLimit = graph.Constant(reference.LocalRadiusMetres, Source);
        var distance = graph.Call<ShaderFloat>("atmosphereAerialDistance", Source, ShaderValue.From(ray.Origin),
            ShaderValue.From(ray.Direction), ShaderValue.From(ray.Distance), ShaderValue.From(anchor), ShaderValue.From(scale), ShaderValue.From(localLimit));
        var origin = graph.Call<ShaderFloat3>("atmosphereAerialOffset", Source, ShaderValue.From(ray.Origin),
            ShaderValue.From(anchor), ShaderValue.From(scale));
        var step = graph.Scale(distance, graph.Constant(1f / reference.Steps, Source), Source);
        var sunDirection = graph.Constant(p.SunDirection, ShaderSemantic.WorldDirection, Source);
        var phase = graph.Call<ShaderFloat2>("atmosphereAerialPhase", Source, ShaderValue.From(ray.Direction),
            ShaderValue.From(sunDirection), ShaderValue.From(graph.Constant(p.MieAnisotropy, Source)));
        var radius = graph.Constant(p.PlanetRadiusMetres + p.ObserverAltitudeMetres, Source);
        var observerAltitude = graph.Constant(p.ObserverAltitudeMetres, Source);
        var top = graph.Constant(p.AtmosphereRadiusMetres - p.PlanetRadiusMetres, Source);
        var scaleR = graph.Constant(p.RayleighScaleHeightMetres, Source); var scaleM = graph.Constant(p.MieScaleHeightMetres, Source);
        var ozoneCentre = graph.Constant(p.OzoneCentreAltitudeMetres, Source); var ozoneWidth = graph.Constant(p.OzoneHalfWidthMetres, Source);
        var betaR = graph.Constant(p.RayleighScatteringPerMetre, source: Source);
        var betaM = graph.Constant(p.MieScatteringPerMetre, source: Source);
        var absorbM = graph.Constant(p.MieAbsorptionPerMetre, source: Source);
        var absorbO = graph.Constant(p.OzoneAbsorptionPerMetre, source: Source);
        string[] solarFunctions = RegisterSolarFunctions(graph, reference);
        var knots = reference.KnotData;
        var solarBoundary1 = graph.Constant(knots[4].AltitudeMetres, Source);
        var solarBoundary2 = graph.Constant(knots[8].AltitudeMetres, Source);
        var solarBoundary3 = graph.Constant(knots[12].AltitudeMetres, Source);
        var scattering = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, Source);
        var transmission = graph.Constant(Vector3.One, source: Source);
        if (RenderBuildConfiguration.UseVolumeSpatialSkipping || RenderBuildConfiguration.VolumeTransmittanceCutoff > 0f) (scattering, transmission) = AtmosphereAerialIntegrationDomains.Integrate(graph, ray, reference.Steps, solarFunctions, origin, step, radius, observerAltitude, top, scaleR, scaleM, ozoneCentre, ozoneWidth, betaR, betaM, absorbM, absorbO, phase, solarBoundary1, solarBoundary2, solarBoundary3, scattering, transmission); else for (int i = 0; i < reference.Steps; i++)
        {
            var midpoint = graph.Scale(step, graph.Constant(i + .5f, Source), Source);
            var point = graph.Call<ShaderFloat3>("atmosphereAerialPoint", Source, ShaderValue.From(origin),
                ShaderValue.From(ray.Direction), ShaderValue.From(midpoint));
            var altitude = graph.Call<ShaderFloat>("atmosphereAerialAltitude", Source, ShaderValue.From(point),
                ShaderValue.From(radius), ShaderValue.From(observerAltitude));
            var density = graph.Call<ShaderFloat3>("atmosphereAerialDensity", Source, ShaderValue.From(altitude), ShaderValue.From(top),
                ShaderValue.From(scaleR), ShaderValue.From(scaleM), ShaderValue.From(ozoneCentre), ShaderValue.From(ozoneWidth));
            var solar0 = graph.Call<ShaderFloat3>(solarFunctions[0], Source, ShaderValue.From(altitude));
            var solar1 = graph.Call<ShaderFloat3>(solarFunctions[1], Source, ShaderValue.From(altitude));
            var solar2 = graph.Call<ShaderFloat3>(solarFunctions[2], Source, ShaderValue.From(altitude));
            var solar3 = graph.Call<ShaderFloat3>(solarFunctions[3], Source, ShaderValue.From(altitude));
            var solar = graph.Select(graph.Less(altitude, solarBoundary1, Source), solar0,
                graph.Select(graph.Less(altitude, solarBoundary2, Source), solar1,
                    graph.Select(graph.Less(altitude, solarBoundary3, Source), solar2, solar3, Source), Source), Source);
            var extinction = graph.Call<ShaderFloat3>("atmosphereAerialExtinction", Source, ShaderValue.From(density),
                ShaderValue.From(betaR), ShaderValue.From(betaM), ShaderValue.From(absorbM), ShaderValue.From(absorbO));
            var source = graph.Call<ShaderFloat3>("atmosphereAerialSource", Source, ShaderValue.From(density),
                ShaderValue.From(betaR), ShaderValue.From(betaM), ShaderValue.From(phase), ShaderValue.From(solar));
            var tau = graph.Scale(extinction, step, Source);
            var integral = graph.Call<ShaderFloat3>("atmosphereAerialSegment", Source, ShaderValue.From(tau), ShaderValue.From(step));
            var attenuation = graph.Call<ShaderFloat3>("atmosphereAerialAttenuation", Source, ShaderValue.From(tau));
            scattering = graph.Add(scattering, graph.Multiply(graph.Multiply(source, integral, Source), transmission, Source), Source);
            transmission = graph.Multiply(transmission, attenuation, Source);
        }
        return new(scattering, transmission);
    }

    /// <summary>RGB output = input RGB * RGB transmittance + scattering. Alpha is retained; all contributing values must be finite.</summary>
    public static ShaderExpr<ShaderFloat4> Composite(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> color,
        ShaderAtmosphereAerialResult aerial)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(aerial);
        Function(graph, "atmosphereAerialComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("scattering", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("transmission", ShaderValueType.Float3)],
            "(" + Finite("color") + "&&" + Finite("scattering") + "&&all(scattering>=0.0)&&" + Finite("transmission")
            + "&&all(transmission>=0.0)&&all(transmission<=1.0)?float4(color.rgb*transmission+scattering,color.a):float4(" + NaN + "))");
        return graph.Call<ShaderFloat4>("atmosphereAerialComposite", Source, ShaderValue.From(color),
            ShaderValue.From(aerial.ScatteringRadiance), ShaderValue.From(aerial.Transmittance));
    }

    /// <summary>Same composition for real geometry only. Exactly clear Depth 1 returns the original color, including alpha; invalid Depth stays NaN.</summary>
    public static ShaderExpr<ShaderFloat4> CompositeGeometry(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> color,
        ShaderExpr<ShaderFloat> deviceDepth, ShaderAtmosphereAerialResult aerial)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(aerial);
        Function(graph, "atmosphereAerialGeometryComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("depth", ShaderValueType.Float),
             new("scattering", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("transmission", ShaderValueType.Float3)],
            "(" + Finite("color") + "&&" + Finite("depth") + "&&depth>=0.0&&depth<=1.0"
            + "?(depth==1.0?color:(" + Finite("scattering") + "&&all(scattering>=0.0)&&" + Finite("transmission")
            + "&&all(transmission>=0.0)&&all(transmission<=1.0)?float4(color.rgb*transmission+scattering,color.a):float4(" + NaN + "))):float4(" + NaN + "))");
        return graph.Call<ShaderFloat4>("atmosphereAerialGeometryComposite", Source, ShaderValue.From(color), ShaderValue.From(deviceDepth),
            ShaderValue.From(aerial.ScatteringRadiance), ShaderValue.From(aerial.Transmittance));
    }

    public static void ValidateSteps(int steps)
    { if (steps is not (MinimumSteps or MaximumSteps)) throw new RenderContractException("ATMOSPHERE_AERIAL_STEPS"); }

    internal static void RegisterIntegrationFunctions(ShaderGraphBuilder graph)
    {
        RegisterPositionFunctions(graph);
        Function(graph, "atmosphereAerialDistance", ShaderValueType.Float, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("distance", ShaderValueType.Float), new("reference", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("scale", ShaderValueType.Float), new("limit", ShaderValueType.Float)],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&abs(dot(direction,direction)-1.0)<=0.0001"
            + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0&&" + Finite("distance*scale") + "&&distance*scale<=limit"
            + "&&" + Finite("(origin-reference)*scale") + "&&" + Finite("(origin-reference)*scale+direction*(distance*scale)")
            + "&&dot((origin-reference)*scale,(origin-reference)*scale)<=limit*limit"
            + "&&dot((origin-reference)*scale+direction*(distance*scale),(origin-reference)*scale+direction*(distance*scale))<=limit*limit"
            + "?distance*scale:" + NaN + ")");
        Function(graph, "atmosphereAerialPoint", ShaderValueType.Float3, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("distance", ShaderValueType.Float)], "origin+direction*distance");
        Function(graph, "atmosphereAerialDensity", ShaderValueType.Float3, ShaderSemantic.None,
            [new("altitude", ShaderValueType.Float), new("top", ShaderValueType.Float), new("scaleR", ShaderValueType.Float),
             new("scaleM", ShaderValueType.Float), new("ozoneCentre", ShaderValueType.Float), new("ozoneWidth", ShaderValueType.Float)],
            "(" + Finite("altitude") + "?(altitude<0.0||altitude>top?float3(0.0):float3(exp(-altitude/scaleR),exp(-altitude/scaleM),"
            + "max(0.0,1.0-abs(altitude-ozoneCentre)/ozoneWidth))):float3(" + NaN + "))");
        string cosine = "clamp(dot(direction,sun),-1.0,1.0)";
        Function(graph, "atmosphereAerialPhase", ShaderValueType.Float2, ShaderSemantic.None,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("anisotropy", ShaderValueType.Float)],
            "float2(0.05968310365946075*(1.0+" + cosine + "*" + cosine + "),"
            + "(1.0-anisotropy*anisotropy)/(12.566370614359172*pow(1.0+anisotropy*anisotropy-2.0*anisotropy*" + cosine + ",1.5)))");
        Function(graph, "atmosphereAerialExtinction", ShaderValueType.Float3, ShaderSemantic.None,
            [new("density", ShaderValueType.Float3), new("betaR", ShaderValueType.Float3), new("betaM", ShaderValueType.Float3),
             new("absorbM", ShaderValueType.Float3), new("absorbO", ShaderValueType.Float3)],
            "betaR*density.x+(betaM+absorbM)*density.y+absorbO*density.z");
        Function(graph, "atmosphereAerialSource", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("density", ShaderValueType.Float3), new("betaR", ShaderValueType.Float3), new("betaM", ShaderValueType.Float3),
             new("phase", ShaderValueType.Float2), new("sun", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(betaR*(density.x*phase.x)+betaM*(density.y*phase.y))*sun");
        Function(graph, "atmosphereAerialSegment", ShaderValueType.Float3, ShaderSemantic.None,
            [new("tau", ShaderValueType.Float3), new("distance", ShaderValueType.Float)],
            "(" + Finite("tau") + "&&all(tau>=0.0)&&" + Finite("distance") + "&&distance>=0.0?distance*float3("
            + Segment("tau.x") + "," + Segment("tau.y") + "," + Segment("tau.z") + "):float3(" + NaN + "))");
        Function(graph, "atmosphereAerialAttenuation", ShaderValueType.Float3, ShaderSemantic.None,
            [new("tau", ShaderValueType.Float3)], "(" + Finite("tau") + "&&all(tau>=0.0)?exp(-tau):float3(" + NaN + "))");
    }

    internal static void RegisterPositionFunctions(ShaderGraphBuilder graph)
    {
        Function(graph, "atmosphereAerialOffset", ShaderValueType.Float3, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("reference", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("scale", ShaderValueType.Float)], "(origin-reference)*scale");
        Function(graph, "atmosphereAerialAltitude", ShaderValueType.Float, ShaderSemantic.None,
            [new("point", ShaderValueType.Float3), new("radius", ShaderValueType.Float), new("altitude", ShaderValueType.Float)],
            "altitude+(2.0*point.y+dot(point,point)/radius)/(sqrt(1.0+(2.0*point.y+dot(point,point)/radius)/radius)+1.0)");
    }

    private static string[] RegisterSolarFunctions(ShaderGraphBuilder graph, AtmosphereAerialReference reference)
    {
        var names = new string[4]; var knots = reference.KnotData;
        string top = Scalar(reference.Model.Parameters.AtmosphereRadiusMetres - reference.Model.Parameters.PlanetRadiusMetres);
        for (int group = 0; group < names.Length; group++)
        {
            int start = group * 4, end = start + 4;
            string expression = Rgb(knots[end].Irradiance);
            for (int i = end - 1; i >= start; i--)
            {
                var lower = knots[i]; var upper = knots[i + 1];
                string interpolation = "(" + Rgb(lower.Irradiance) + "+(" + Rgb(upper.Irradiance) + "-" + Rgb(lower.Irradiance)
                    + ")*saturate((altitude-" + Scalar(lower.AltitudeMetres) + ")/" + Scalar(upper.AltitudeMetres - lower.AltitudeMetres) + "))";
                expression = "(altitude<" + Scalar(upper.AltitudeMetres) + "?" + interpolation + ":" + expression + ")";
            }
            names[group] = "atmosphereAerialSolar" + group + "_" + reference.Model.SourceHash[..16];
            Function(graph, names[group], ShaderValueType.Float3, ShaderSemantic.LinearColor, [new("altitude", ShaderValueType.Float)],
                "(" + Finite("altitude") + "?(altitude<0.0||altitude>" + top + "?float3(0.0):" + expression + "):float3(" + NaN + "))");
        }
        return names;
    }

    private static string Segment(string tau) => "(" + tau + "<0.001?1.0+" + tau + "*(-0.5+" + tau
        + "*(0.16666666666666667-" + tau + "*0.041666666666666667)):(1.0-exp(-" + tau + "))/" + tau + ")";
    private static string Scalar(float value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') || text.Contains('e') ? text : text + ".0";
    }
    private static string Rgb(Vector3 value) => "float3(" + Scalar(value.X) + "," + Scalar(value.Y) + "," + Scalar(value.Z) + ")";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
