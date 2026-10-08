using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

public enum AtmosphereLookupHeightMapping { Linear, Logarithmic }

/// <summary>
/// Bounded transmittance domain. X resolves the non-ground solar hemisphere relative to the spherical horizon;
/// Y resolves altitude from ground to the atmosphere boundary. Endpoints are texel centres, not texture edges.
/// </summary>
public sealed record AtmosphereLookupSettings
{
    public int Width { get; init; } = 32;
    public int Height { get; init; } = 16;
    public int RaySteps { get; init; } = 32;
    public AtmosphereLookupHeightMapping HeightMapping { get; init; } = AtmosphereLookupHeightMapping.Logarithmic;
    public float AltitudeScaleMetres { get; init; } = 1_000f;
    public long LogicalBytes => (long)Width * Height * 4 * sizeof(float);

    public void Validate()
    {
        if (Width is not (16 or 32) || Height is not (16 or 32))
            throw new RenderContractException("ATMOSPHERE_LOOKUP_EXTENT");
        if (RaySteps is not (16 or 32)) throw new RenderContractException("ATMOSPHERE_LOOKUP_STEPS");
        if (!Enum.IsDefined(HeightMapping)) throw new RenderContractException("ATMOSPHERE_LOOKUP_HEIGHT_MAPPING");
        if (!float.IsFinite(AltitudeScaleMetres) || AltitudeScaleMetres is < 1f or > 10_000_000f)
            throw new RenderContractException("ATMOSPHERE_LOOKUP_ALTITUDE_SCALE");
    }
}

public readonly record struct AtmosphereLookupCoordinate(float AltitudeMetres, float SolarCosine);
public sealed record ShaderAtmosphereLookupCoordinate(ShaderExpr<ShaderFloat> AltitudeMetres, ShaderExpr<ShaderFloat> SolarCosine);

/// <summary>
/// Independent double-precision solar-column reference, including an explicit CPU bilinear reference for the GPU table.
/// Constructing this object does not integrate or allocate a table. Texel/Lookup are explicit reference jobs.
/// The table stores dimensionless RGB transmission and alpha one. It does not store irradiance or multiple scattering.
/// </summary>
public sealed class AtmosphereLookupReference
{
    public AtmosphereModel Model { get; }
    public AtmosphereLookupSettings Settings { get; }
    /// <summary>Extinction, radii, mapping and quadrature identity. Sun pose/energy and observer altitude are not dependencies.</summary>
    public string SourceHash { get; }
    private double Top => (double)Model.Parameters.AtmosphereRadiusMetres - Model.Parameters.PlanetRadiusMetres;

    public AtmosphereLookupReference(AtmosphereModel model, AtmosphereLookupSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        Model = model; Settings = settings ?? new(); Settings.Validate();
        SourceHash = HashSource(model.Parameters, Settings);
    }

    public AtmosphereLookupCoordinate TexelCoordinate(int x, int y)
    {
        ValidateTexel(x, y);
        double height = DecodeHeight((double)y / (Settings.Height - 1));
        double horizon = Horizon(height);
        double u = (double)x / (Settings.Width - 1);
        return new((float)height, (float)(horizon + (1d - horizon) * u * u));
    }

    /// <summary>
    /// The horizon-column texel is the non-occluded one-sided tangent limit. Ground occultation is applied analytically
    /// by Lookup/Transmittance, so interpolation never mixes a blocked direction into the visible atmosphere column.
    /// </summary>
    public Vector4 Texel(int x, int y)
    {
        ValidateTexel(x, y);
        double height = DecodeHeight((double)y / (Settings.Height - 1));
        double horizon = Horizon(height), u = (double)x / (Settings.Width - 1);
        Vector3 value = Integrate(height, horizon + (1d - horizon) * u * u);
        return new(value, 1f);
    }

    /// <summary>Actual spherical ground contact is opaque, including downward rays at altitude zero.</summary>
    public bool GroundOccluded(float altitudeMetres, float solarCosine)
    {
        ValidateQuery(altitudeMetres, solarCosine);
        double radius = (double)Model.Parameters.PlanetRadiusMetres + altitudeMetres;
        double b = radius * solarCosine;
        return b < 0d && b * b >= altitudeMetres * (2d * Model.Parameters.PlanetRadiusMetres + altitudeMetres);
    }

    /// <summary>Direct quadrature at the requested height/cosine, independent of table interpolation and of solar energy.</summary>
    public Vector3 Transmittance(float altitudeMetres, float solarCosine)
    {
        ValidateQuery(altitudeMetres, solarCosine);
        return GroundOccluded(altitudeMetres, solarCosine) ? Vector3.Zero : Integrate(altitudeMetres, solarCosine);
    }

    /// <summary>Normalized coordinates for a linear/clamp table sampler. Invalid or out-of-domain queries are rejected.</summary>
    public Vector2 TextureCoordinates(float altitudeMetres, float solarCosine)
    {
        ValidateQuery(altitudeMetres, solarCosine);
        var (x, y) = GridCoordinates(altitudeMetres, solarCosine);
        return new((float)((x + .5d) / Settings.Width), (float)((y + .5d) / Settings.Height));
    }

    /// <summary>Four reference texels and bilinear weights, with exact spherical ground occultation after validation.</summary>
    public Vector3 Lookup(float altitudeMetres, float solarCosine)
    {
        ValidateQuery(altitudeMetres, solarCosine);
        if (GroundOccluded(altitudeMetres, solarCosine)) return Vector3.Zero;
        var (x, y) = GridCoordinates(altitudeMetres, solarCosine);
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        int x1 = Math.Min(x0 + 1, Settings.Width - 1), y1 = Math.Min(y0 + 1, Settings.Height - 1);
        float fx = (float)(x - x0), fy = (float)(y - y0);
        Vector4 lower = Vector4.Lerp(Texel(x0, y0), Texel(x1, y0), fx);
        Vector4 upper = Vector4.Lerp(Texel(x0, y1), Texel(x1, y1), fx);
        Vector4 value = Vector4.Lerp(lower, upper, fy);
        return new(value.X, value.Y, value.Z);
    }

    private (double X, double Y) GridCoordinates(double height, double cosine)
    {
        double horizon = Horizon(height);
        double u = Math.Sqrt(Math.Clamp((cosine - horizon) / (1d - horizon), 0d, 1d));
        double v = Settings.HeightMapping == AtmosphereLookupHeightMapping.Linear ? height / Top
            : Math.Log(1d + height / Settings.AltitudeScaleMetres) / Math.Log(1d + Top / Settings.AltitudeScaleMetres);
        return (u * (Settings.Width - 1), Math.Clamp(v, 0d, 1d) * (Settings.Height - 1));
    }
    private double DecodeHeight(double v) => v == 0d ? 0d : v == 1d ? Top
        : Settings.HeightMapping == AtmosphereLookupHeightMapping.Linear ? v * Top
        : Settings.AltitudeScaleMetres * (Math.Exp(v * Math.Log(1d + Top / Settings.AltitudeScaleMetres)) - 1d);
    private double Horizon(double height)
    {
        double radius = (double)Model.Parameters.PlanetRadiusMetres + height;
        return -Math.Sqrt(height * (2d * Model.Parameters.PlanetRadiusMetres + height)) / radius;
    }
    private Vector3 Integrate(double height, double cosine)
    {
        var p = Model.Parameters;
        double radius = (double)p.PlanetRadiusMetres + height;
        double b = radius * cosine, gap = Top - height;
        double c = gap * (2d * p.PlanetRadiusMetres + height + Top);
        double root = Math.Sqrt(b * b + c);
        double distance = b >= 0d ? c == 0d ? 0d : c / (root + b) : root - b;
        double closest = Math.Clamp(-b, 0d, distance);
        int count = Settings.RaySteps;
        int left = closest == 0d ? 0 : closest == distance ? count
            : Math.Clamp((int)Math.Round(count * closest / distance), 1, count - 1);
        double Boundary(int i)
        {
            if (i == 0) return 0d;
            if (i == count) return distance;
            if (i <= left)
            {
                double t = 1d - (double)i / left;
                return closest * (1d - t * t);
            }
            double tOut = (double)(i - left) / (count - left);
            return closest + (distance - closest) * tOut * tOut;
        }
        double tauR = 0d, tauM = 0d, tauO = 0d;
        for (int i = 0; i < count; i++)
        {
            double start = Boundary(i), end = Boundary(i + 1), s = (start + end) * .5d;
            // Rationalized radius difference; never subtract two planet-sized radii to recover a metre altitude.
            double change = 2d * cosine * s + s * s / radius;
            double altitude = Math.Clamp(height + change / (Math.Sqrt(Math.Max(0d, 1d + change / radius)) + 1d), 0d, Top);
            double length = end - start;
            tauR += Math.Exp(-altitude / p.RayleighScaleHeightMetres) * length;
            tauM += Math.Exp(-altitude / p.MieScaleHeightMetres) * length;
            tauO += Math.Max(0d, 1d - Math.Abs(altitude - p.OzoneCentreAltitudeMetres) / p.OzoneHalfWidthMetres) * length;
        }
        Vector3 r = p.RayleighScatteringPerMetre, m = p.MieScatteringPerMetre + p.MieAbsorptionPerMetre, o = p.OzoneAbsorptionPerMetre;
        return new((float)Math.Exp(-(r.X * tauR + m.X * tauM + o.X * tauO)),
            (float)Math.Exp(-(r.Y * tauR + m.Y * tauM + o.Y * tauO)),
            (float)Math.Exp(-(r.Z * tauR + m.Z * tauM + o.Z * tauO)));
    }
    private void ValidateTexel(int x, int y)
    {
        if (x < 0 || x >= Settings.Width || y < 0 || y >= Settings.Height)
            throw new RenderContractException("ATMOSPHERE_LOOKUP_TEXEL");
    }
    private void ValidateQuery(float height, float cosine)
    {
        if (!float.IsFinite(height) || height < 0f || height > Top) throw new RenderContractException("ATMOSPHERE_LOOKUP_ALTITUDE");
        if (!float.IsFinite(cosine) || cosine is < -1f or > 1f) throw new RenderContractException("ATMOSPHERE_LOOKUP_SOLAR_COSINE");
    }
    private static string HashSource(AtmosphereParameters p, AtmosphereLookupSettings settings)
    {
        float[] values = [p.PlanetRadiusMetres, p.AtmosphereRadiusMetres, p.RayleighScatteringPerMetre.X,
            p.RayleighScatteringPerMetre.Y, p.RayleighScatteringPerMetre.Z, p.RayleighScaleHeightMetres,
            p.MieScatteringPerMetre.X, p.MieScatteringPerMetre.Y, p.MieScatteringPerMetre.Z,
            p.MieAbsorptionPerMetre.X, p.MieAbsorptionPerMetre.Y, p.MieAbsorptionPerMetre.Z, p.MieScaleHeightMetres,
            p.OzoneAbsorptionPerMetre.X, p.OzoneAbsorptionPerMetre.Y, p.OzoneAbsorptionPerMetre.Z,
            p.OzoneCentreAltitudeMetres, p.OzoneHalfWidthMetres, settings.Width, settings.Height, settings.RaySteps,
            (float)settings.HeightMapping, settings.AltitudeScaleMetres];
        var bytes = new byte[8 + values.Length * sizeof(float)]; "ATMLUT01"u8.CopyTo(bytes);
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8 + i * sizeof(float)), BitConverter.SingleToInt32Bits(values[i]));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}

/// <summary>
/// Public Compute generation and typed linear/clamp reading of a dimensionless RGB transmittance LUT.
/// The ray integration is bounded 16/32 steps; all dependencies use ordinary typed expressions and explicit resources.
/// </summary>
public static class AtmosphereLookupShader
{
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<AtmosphereLookupShader>", Symbol: "AtmosphereLookupShader");

    /// <summary>Return one float4(T.r,T.g,T.b,1) for a Compute output texel. UV is the output's pixel-centre coordinate.</summary>
    public static ShaderExpr<ShaderFloat4> Generate(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat2> uv,
        AtmosphereModel model, AtmosphereLookupSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(model);
        settings ??= new(); settings.Validate(); RegisterGeneration(graph);
        var p = model.Parameters;
        var radius = graph.Constant(p.PlanetRadiusMetres, Source);
        var top = graph.Constant(p.AtmosphereRadiusMetres - p.PlanetRadiusMetres, Source);
        var extent = graph.Constant(new Vector2(settings.Width, settings.Height), Source);
        var map = graph.Constant(new Vector2((float)settings.HeightMapping, settings.AltitudeScaleMetres), Source);
        var height = Call<ShaderFloat>(graph, "atmosphereLookupGridHeight", ShaderValue.From(uv), ShaderValue.From(extent), ShaderValue.From(top), ShaderValue.From(map));
        var cosine = Call<ShaderFloat>(graph, "atmosphereLookupGridCosine", ShaderValue.From(uv), ShaderValue.From(extent), ShaderValue.From(height), ShaderValue.From(radius));
        var distance = Call<ShaderFloat>(graph, "atmosphereLookupExit", ShaderValue.From(height), ShaderValue.From(cosine), ShaderValue.From(radius), ShaderValue.From(top));
        var path = Call<ShaderFloat2>(graph, "atmosphereLookupPath", ShaderValue.From(distance), ShaderValue.From(height), ShaderValue.From(cosine), ShaderValue.From(radius));
        var steps = graph.Constant((float)settings.RaySteps, Source);
        var left = Call<ShaderFloat>(graph, "atmosphereLookupSplit", ShaderValue.From(path), ShaderValue.From(steps));
        var scales = graph.Constant(new Vector4(p.RayleighScaleHeightMetres, p.MieScaleHeightMetres,
            p.OzoneCentreAltitudeMetres, p.OzoneHalfWidthMetres), source: Source);
        var betaR = graph.Constant(p.RayleighScatteringPerMetre, source: Source);
        var betaM = graph.Constant(p.MieScatteringPerMetre + p.MieAbsorptionPerMetre, source: Source);
        var betaO = graph.Constant(p.OzoneAbsorptionPerMetre, source: Source);
        var opticalDepth = graph.Constant(Vector3.Zero, source: Source);
        for (int i = 0; i < settings.RaySteps; i++)
        {
            var segment = Call<ShaderFloat2>(graph, "atmosphereLookupSegment", ShaderValue.From(path), ShaderValue.From(left), ShaderValue.From(graph.Constant((float)i, Source)), ShaderValue.From(steps));
            var altitude = Call<ShaderFloat>(graph, "atmosphereLookupPointHeight", ShaderValue.From(segment), ShaderValue.From(height), ShaderValue.From(cosine), ShaderValue.From(radius), ShaderValue.From(top));
            var density = Call<ShaderFloat3>(graph, "atmosphereLookupDensity", ShaderValue.From(altitude), ShaderValue.From(scales));
            var densityIntegral = Call<ShaderFloat3>(graph, "atmosphereLookupDensityLength", ShaderValue.From(density), ShaderValue.From(segment));
            var extinction = Call<ShaderFloat3>(graph, "atmosphereLookupExtinction", ShaderValue.From(densityIntegral), ShaderValue.From(betaR), ShaderValue.From(betaM), ShaderValue.From(betaO));
            opticalDepth = graph.Add(opticalDepth, extinction, Source);
        }
        return Call<ShaderFloat4>(graph, "atmosphereLookupTransmission", ShaderValue.From(opticalDepth));
    }

    /// <summary>
    /// The resource must be a float4 numerical buffer with Settings' exact extent, explicit linear filtering and clamp addressing.
    /// Its RGB is dimensionless and alpha is exactly one. Ground rays return exact zero; malformed inputs/results stay diagnostic NaN.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> Transmittance(ShaderGraphBuilder graph, ShaderSampled2D resource,
        ShaderExpr<ShaderFloat> altitudeMetres, ShaderExpr<ShaderFloat> solarCosine,
        AtmosphereModel model, AtmosphereLookupSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(resource); ArgumentNullException.ThrowIfNull(model);
        settings ??= new(); settings.Validate();
        if (resource.Kind != "storageBuffer" || resource.Semantic != ShaderSemantic.None || resource.Type != ShaderValueType.Float4)
            throw new RenderContractException("ATMOSPHERE_LOOKUP_RESOURCE");
        RegisterReader(graph);
        var radius = graph.Constant(model.Parameters.PlanetRadiusMetres, Source);
        var top = graph.Constant(model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres, Source);
        var horizon = Call<ShaderFloat>(graph, "atmosphereLookupHorizon", ShaderValue.From(altitudeMetres), ShaderValue.From(radius));
        var extent = graph.Constant(new Vector2(settings.Width, settings.Height), Source);
        var map = graph.Constant(new Vector2((float)settings.HeightMapping, settings.AltitudeScaleMetres), Source);
        var uv = Call<ShaderFloat2>(graph, "atmosphereLookupUv", ShaderValue.From(altitudeMetres), ShaderValue.From(solarCosine), ShaderValue.From(horizon), ShaderValue.From(top), ShaderValue.From(extent), ShaderValue.From(map));
        var sample = graph.Sample(resource, uv, graph.Constant(0f, Source), Source);
        return Call<ShaderFloat3>(graph, "atmosphereLookupRead", ShaderValue.From(sample), ShaderValue.From(altitudeMetres), ShaderValue.From(solarCosine), ShaderValue.From(horizon), ShaderValue.From(top));
    }

    /// <summary>
    /// Coordinates at a local position in metres relative to the model observer (+Y radial pole).
    /// This uses the actual local radial sun angle, rather than a constant zenith angle for every volume sample.
    /// </summary>
    public static ShaderAtmosphereLookupCoordinate Coordinates(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat3> localPositionMetres, ShaderExpr<ShaderFloat3> sunDirection, AtmosphereModel model)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(model);
        Function(graph, "atmosphereLookupLocalAltitude", ShaderValueType.Float,
            [new("point", ShaderValueType.Float3), new("radius", ShaderValueType.Float), new("height", ShaderValueType.Float)],
            "(" + Finite("point") + "?height+(2.0*point.y+dot(point,point)/radius)/(sqrt(max(0.0,1.0+(2.0*point.y+dot(point,point)/radius)/radius))+1.0):" + NaN + ")");
        Function(graph, "atmosphereLookupLocalCosine", ShaderValueType.Float,
            [new("point", ShaderValueType.Float3), new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("radius", ShaderValueType.Float)],
            "(" + Finite("point") + "&&" + Finite("sun") + "&&abs(dot(sun,sun)-1.0)<=0.00001&&1.0+(2.0*point.y+dot(point,point)/radius)/radius>0.0"
            + "?clamp((sun.y+dot(point,sun)/radius)/sqrt(1.0+(2.0*point.y+dot(point,point)/radius)/radius),-1.0,1.0):" + NaN + ")");
        var radius = graph.Constant(model.Parameters.PlanetRadiusMetres + model.Parameters.ObserverAltitudeMetres, Source);
        return new(Call<ShaderFloat>(graph, "atmosphereLookupLocalAltitude", ShaderValue.From(localPositionMetres), ShaderValue.From(radius),
            ShaderValue.From(graph.Constant(model.Parameters.ObserverAltitudeMetres, Source))),
            Call<ShaderFloat>(graph, "atmosphereLookupLocalCosine", ShaderValue.From(localPositionMetres), ShaderValue.From(sunDirection), ShaderValue.From(radius)));
    }

    private static void RegisterGeneration(ShaderGraphBuilder graph)
    {
        string v = "clamp((uv.y*extent.y-0.5)/(extent.y-1.0),0.0,1.0)";
        Function(graph, "atmosphereLookupGridHeight", ShaderValueType.Float,
            [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("top", ShaderValueType.Float), new("mapping", ShaderValueType.Float2)],
            "(" + v + "<=0.0?0.0:(" + v + ">=1.0?top:(mapping.x==0.0?" + v + "*top:mapping.y*(exp(" + v + "*log(1.0+top/mapping.y))-1.0))))");
        string horizon = "-sqrt(height*(2.0*radius+height))/(radius+height)";
        string u = "clamp((uv.x*extent.x-0.5)/(extent.x-1.0),0.0,1.0)";
        Function(graph, "atmosphereLookupGridCosine", ShaderValueType.Float,
            [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("height", ShaderValueType.Float), new("radius", ShaderValueType.Float)],
            "clamp(" + horizon + "+(1.0-(" + horizon + "))*" + u + "*" + u + ",-1.0,1.0)");
        string b = "((radius+height)*cosine)", c = "((top-height)*(2.0*radius+height+top))";
        string root = "sqrt(" + b + "*" + b + "+" + c + ")";
        Function(graph, "atmosphereLookupExit", ShaderValueType.Float,
            [new("height", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("radius", ShaderValueType.Float), new("top", ShaderValueType.Float)],
            "(cosine>=0.0?(top==height?0.0:" + c + "/(" + root + "+" + b + ")):" + root + "-" + b + ")");
        Function(graph, "atmosphereLookupPath", ShaderValueType.Float2,
            [new("distance", ShaderValueType.Float), new("height", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("radius", ShaderValueType.Float)],
            "float2(distance,clamp(-(radius+height)*cosine,0.0,distance))");
        Function(graph, "atmosphereLookupSplit", ShaderValueType.Float,
            [new("path", ShaderValueType.Float2), new("steps", ShaderValueType.Float)],
            "(path.y==0.0?0.0:(path.y==path.x?steps:clamp(round(steps*path.y/path.x),1.0,steps-1.0)))");
        string Boundary(string i) => "(" + i + "<=0.0?0.0:(" + i + ">=steps?path.x:(" + i + "<=left?path.y*(1.0-pow(1.0-" + i
            + "/max(left,1.0),2.0)):path.y+(path.x-path.y)*pow((" + i + "-left)/max(steps-left,1.0),2.0))))";
        string start = Boundary("index"), end = Boundary("(index+1.0)");
        Function(graph, "atmosphereLookupSegment", ShaderValueType.Float2,
            [new("path", ShaderValueType.Float2), new("left", ShaderValueType.Float), new("index", ShaderValueType.Float), new("steps", ShaderValueType.Float)],
            "float2((" + start + "+" + end + ")*0.5," + end + "-" + start + ")");
        string change = "(2.0*cosine*segment.x+segment.x*segment.x/(radius+height))";
        Function(graph, "atmosphereLookupPointHeight", ShaderValueType.Float,
            [new("segment", ShaderValueType.Float2), new("height", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("radius", ShaderValueType.Float), new("top", ShaderValueType.Float)],
            "clamp(height+" + change + "/(sqrt(max(0.0,1.0+" + change + "/(radius+height)))+1.0),0.0,top)");
        Function(graph, "atmosphereLookupDensity", ShaderValueType.Float3,
            [new("altitude", ShaderValueType.Float), new("scales", ShaderValueType.Float4)],
            "float3(exp(-altitude/scales.x),exp(-altitude/scales.y),max(0.0,1.0-abs(altitude-scales.z)/scales.w))");
        Function(graph, "atmosphereLookupDensityLength", ShaderValueType.Float3,
            [new("density", ShaderValueType.Float3), new("segment", ShaderValueType.Float2)], "(density*segment.y)");
        Function(graph, "atmosphereLookupExtinction", ShaderValueType.Float3,
            [new("density", ShaderValueType.Float3), new("rayleigh", ShaderValueType.Float3), new("mie", ShaderValueType.Float3), new("ozone", ShaderValueType.Float3)],
            "(rayleigh*density.x+mie*density.y+ozone*density.z)");
        Function(graph, "atmosphereLookupTransmission", ShaderValueType.Float4,
            [new("tau", ShaderValueType.Float3)], "(" + Finite("tau") + "&&all(tau>=0.0)?float4(exp(-tau),1.0):float4(" + NaN + "))");
    }
    private static void RegisterReader(ShaderGraphBuilder graph)
    {
        Function(graph, "atmosphereLookupHorizon", ShaderValueType.Float,
            [new("height", ShaderValueType.Float), new("radius", ShaderValueType.Float)],
            "(" + Finite("height") + "&&height>=0.0?-sqrt(height*(2.0*radius+height))/(radius+height):" + NaN + ")");
        string u = "sqrt(saturate((cosine-horizon)/(1.0-horizon)))";
        string v = "(mapping.x==0.0?height/top:log(1.0+height/mapping.y)/log(1.0+top/mapping.y))";
        string valid = Finite("height") + "&&height>=0.0&&height<=top&&" + Finite("cosine") + "&&cosine>=-1.0&&cosine<=1.0";
        Function(graph, "atmosphereLookupUv", ShaderValueType.Float2,
            [new("height", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("horizon", ShaderValueType.Float), new("top", ShaderValueType.Float), new("extent", ShaderValueType.Float2), new("mapping", ShaderValueType.Float2)],
            "(" + valid + "?(float2(" + u + "," + v + ")*(extent-1.0)+0.5)/extent:float2(" + NaN + "))");
        Function(graph, "atmosphereLookupRead", ShaderValueType.Float3,
            [new("record", ShaderValueType.Float4), new("height", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("horizon", ShaderValueType.Float), new("top", ShaderValueType.Float)],
            "(" + valid + "&&" + Finite("record") + "&&record.w==1.0&&all(record.xyz>=0.0)&&all(record.xyz<=1.0)"
            + "?(cosine<0.0&&cosine<=horizon?float3(0.0):record.xyz):float3(" + NaN + "))");
    }
    private static ShaderExpr<T> Call<T>(ShaderGraphBuilder graph, string name, params ShaderValue[] values) where T : struct
        => graph.Call<T>(name, Source, values);
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
