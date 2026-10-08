using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit three-dimensional boundary-knot grid stored in a two-dimensional RGBA32F numerical atlas.
/// Atlas pixel (x + z * XSamples, y) stores cloud-only RGB to-sun transmission and alpha one.</summary>
public sealed record VolumetricCloudLightingLutSettings
{
    public const long MaximumLogicalBytes = 128 * 1024;
    public int XSamples { get; init; } = 16;
    public int YSamples { get; init; } = 8;
    public int ZSamples { get; init; } = 16;
    public int SunSteps { get; init; } = VolumetricCloudShader.SunSteps;
    public int AtlasWidth => checked(XSamples * ZSamples);
    public int AtlasHeight => YSamples;
    public long LogicalBytes => (long)XSamples * YSamples * ZSamples * 4 * sizeof(float);

    public void Validate()
    {
        if (XSamples is not (8 or 16 or 32) || YSamples is not (8 or 16 or 32) || ZSamples is not (8 or 16 or 32))
            throw new RenderContractException("CLOUD_LIGHTING_LUT_EXTENT");
        if (SunSteps is not (4 or 8 or 16)) throw new RenderContractException("CLOUD_LIGHTING_LUT_SUN_STEPS");
        if (AtlasWidth > 512 || AtlasHeight > 512) throw new RenderContractException("CLOUD_LIGHTING_LUT_ATLAS_EXTENT");
        if (LogicalBytes > MaximumLogicalBytes) throw new RenderContractException("CLOUD_LIGHTING_LUT_BYTES");
    }
}

/// <summary>Public packed-volume recipe using existing Float4 numerical buffers, rather than a 3D Texture backend.
/// Density, Coverage, Extinction, Box and Sun direction are explicit producer dependencies. Energy and view are not.</summary>
public static class VolumetricCloudLightingLutShader
{
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<VolumetricCloudLightingLutShader>", Symbol: "VolumetricCloudLightingLutShader");

    /// <summary>One Compute atlas texel. XYZ knots include both Box boundaries; UV is the output texel centre.
    /// The four-step setting uses the same direct sun quadrature as the former per-view-sample self-shadow.</summary>
    public static ShaderExpr<ShaderFloat4> Generate(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat2> uv,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density,
        VolumetricCloudLightingLutSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(density); settings ??= new(); settings.Validate();
        string column = "round(uv.x*counts.x*counts.z-0.5)";
        string iz = "floor(" + column + "/counts.x)";
        string ix = "(" + column + "-" + iz + "*counts.x)";
        string iy = "round(uv.y*counts.y-0.5)";
        Function(graph, "cloudLightingAtlasIndex", ShaderValueType.Float3, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("counts", ShaderValueType.Float3)],
            "(" + Finite("uv")
            + "&&uv.x>0.0&&uv.x<1.0&&uv.y>0.0&&uv.y<1.0"
            + "?float3(" + ix + "," + iy + "," + iz + "):float3(" + NaN + "))");
        string Coordinate(string axis) => "(index." + axis + "==0.0?minimum." + axis
            + ":(index." + axis + "==counts." + axis + "-1.0?maximum." + axis
            + ":lerp(minimum." + axis + ",maximum." + axis + ",index." + axis + "/(counts." + axis + "-1.0))))";
        Function(graph, "cloudLightingAtlasPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("index", ShaderValueType.Float3), new("counts", ShaderValueType.Float3), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3)],
            "(" + Finite("index") + "&&all(index>=0.0)&&all(index<counts)&&" + Bounds("minimum", "maximum")
            + "?float3(" + Coordinate("x") + "," + Coordinate("y") + "," + Coordinate("z") + "):float3(" + NaN + "))");
        var counts = graph.Constant(new Vector3(settings.XSamples, settings.YSamples, settings.ZSamples), source: Source);
        var index = graph.Call<ShaderFloat3>("cloudLightingAtlasIndex", Source, ShaderValue.From(uv), ShaderValue.From(counts));
        var position = graph.Call<ShaderFloat3>("cloudLightingAtlasPosition", Source, ShaderValue.From(index),
            ShaderValue.From(counts), ShaderValue.From(parameters.LayerMinimum), ShaderValue.From(parameters.LayerMaximum));
        var transmission = VolumetricCloudShader.SolarTransmittance(graph, position, parameters, density, settings.SunSteps);
        Function(graph, "cloudLightingAtlasRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("transmission", ShaderValueType.Float3)],
            "(" + Unit("transmission") + "?float4(transmission,1.0):float4(" + NaN + "))");
        return graph.Call<ShaderFloat4>("cloudLightingAtlasRecord", Source, ShaderValue.From(transmission));
    }

    /// <summary>Manual trilinear interpolation of eight validated integer atlas texels using explicit LoadBufferTexel.
    /// The resource must be Float4/None storageBuffer with this settings' exact atlas extent. Finite world positions
    /// outside the closed Box, malformed bounds, alpha or RGB return a diagnostic NaN, rather than accepting clamp.
    /// Sampling coordinates are bounded before reading; original position validation remains in the final result.</summary>
    public static ShaderExpr<ShaderFloat3> Transmittance(ShaderGraphBuilder graph, ShaderSampled2D resource,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum,
        VolumetricCloudLightingLutSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(resource);
        settings ??= new(); settings.Validate();
        if (resource.Kind != "storageBuffer" || resource.Type != ShaderValueType.Float4 || resource.Semantic != ShaderSemantic.None)
            throw new RenderContractException("CLOUD_LIGHTING_LUT_RESOURCE");
        RegisterReader(graph);
        var counts = graph.Constant(new Vector3(settings.XSamples, settings.YSamples, settings.ZSamples), source: Source);
        var grid = graph.Call<ShaderFloat3>("cloudLightingGrid", Source, ShaderValue.From(worldPosition),
            ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(counts));
        var fraction = new ShaderExpr<ShaderFloat>[3];
        var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        for (int i = 0; i < 3; i++)
            fraction[i] = graph.Call<ShaderFloat>("cloudLightingFraction", Source,
                ShaderValue.From(graph.Dot(grid, graph.Constant(axes[i], source: Source), Source)));
        var samples = new ShaderExpr<ShaderFloat3>[8];
        var one = graph.Constant(Vector3.One, source: Source);
        var tapSum = graph.Constant(Vector3.Zero, source: Source);
        for (int z = 0; z < 2; z++) for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++)
        {
            var texel = graph.Call<ShaderFloat2>("cloudLightingTapTexel", Source, ShaderValue.From(grid),
                ShaderValue.From(graph.Constant(new Vector3(x, y, z), source: Source)), ShaderValue.From(counts));
            var record = graph.LoadBufferTexel(resource, texel, Source);
            var value = graph.Call<ShaderFloat3>("cloudLightingReadTap", Source, ShaderValue.From(record));
            samples[x + 2 * y + 4 * z] = value;
            tapSum = graph.Add(tapSum, value, Source);
        }
        // Every strict tap contributes independently of interpolation weight. Valid RGB sums are in
        // [0,8]; any invalid record contributes a NaN. One monotonic sampled-shader Divide records that
        // fault, including zero-weight taps, without cloning its guard eight times for every ray sample.
        var checkedTapSum = graph.Divide(tapSum, one, Source);
        var a = graph.Lerp(samples[0], samples[1], fraction[0], Source);
        var b = graph.Lerp(samples[2], samples[3], fraction[0], Source);
        var c = graph.Lerp(samples[4], samples[5], fraction[0], Source);
        var d = graph.Lerp(samples[6], samples[7], fraction[0], Source);
        var value3 = graph.Lerp(graph.Lerp(a, b, fraction[1], Source), graph.Lerp(c, d, fraction[1], Source), fraction[2], Source);
        var result = graph.Call<ShaderFloat3>("cloudLightingReadResult", Source, ShaderValue.From(value3),
            ShaderValue.From(worldPosition), ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(checkedTapSum));
        return graph.Divide(result, one, Source);
    }

    private static void RegisterReader(ShaderGraphBuilder graph)
    {
        Function(graph, "cloudLightingGrid", ShaderValueType.Float3, ShaderSemantic.None,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3), new("counts", ShaderValueType.Float3)],
            "(" + Finite("position") + "&&" + Bounds("minimum", "maximum")
            + "?saturate((position-minimum)/(maximum-minimum))*(counts-1.0):float3(0.0))");
        Function(graph, "cloudLightingFraction", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float)], "frac(value)");
        string knot = "min(floor(grid)+corner,counts-1.0)";
        Function(graph, "cloudLightingTapTexel", ShaderValueType.Float2, ShaderSemantic.None,
            [new("grid", ShaderValueType.Float3), new("corner", ShaderValueType.Float3), new("counts", ShaderValueType.Float3)],
            "float2(dot(" + knot + ",float3(1.0,0.0,counts.x)),dot(" + knot + ",float3(0.0,1.0,0.0)))");
        Function(graph, "cloudLightingReadTap", ShaderValueType.Float3, ShaderSemantic.None,
            [new("record", ShaderValueType.Float4)],
            "(" + Finite("record") + "&&record.w==1.0&&all(record.xyz>=0.0)&&all(record.xyz<=1.0)?record.xyz:float3(" + NaN + "))");
        // Unit input taps and weights form a convex combination. Close finite GPU rounding at the
        // unit boundary only after original records have independently passed their strict validation.
        Function(graph, "cloudLightingReadResult", ShaderValueType.Float3, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3), new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3), new("tapSum", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&all(value>=0.0)&&" + Finite("tapSum") + "&&all(tapSum>=0.0)&&all(tapSum<=8.0)&&" + Finite("position") + "&&" + Bounds("minimum", "maximum")
            + "&&all(position>=minimum)&&all(position<=maximum)?saturate(value):float3(" + NaN + "))");
    }

    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static string Unit(string value) => Finite(value) + "&&all(" + value + ">=0.0)&&all(" + value + "<=1.0)";
    private static string Bounds(string minimum, string maximum) => Finite(minimum) + "&&" + Finite(maximum)
        + "&&all(" + maximum + ">" + minimum + ")&&all(abs(" + minimum + ")<=1000000.0)&&all(abs(" + maximum + ")<=1000000.0)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
