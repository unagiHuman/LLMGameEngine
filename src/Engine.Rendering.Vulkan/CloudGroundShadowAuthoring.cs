using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Pure author expression factory for the same cloud density used by a receiver lighting graph.</summary>
public delegate VolumetricCloudDensityBuilder CloudGroundShadowDensityFactory(RenderGBufferLightingBuilder lighting);

/// <summary>Explicit selected-Sun and remainder lighting expressions. Only SelectedSunDirect is attenuated;
/// the caller composes emission and indirect radiance with the existing SurfaceLightingComposition.</summary>
public sealed class CloudGroundShadowComposition
{
    private readonly RenderGBufferLightingBuilder builder;
    private readonly RenderShaderParameter<ShaderFloat3> minimum, maximum, extinction, sun, radiance, offset;
    private readonly RenderShaderParameter<ShaderFloat> coverage, frequency;
    private readonly string shadowName;
    public string SunLightId { get; }
    public RenderLighting SourceLighting { get; }
    /// <summary>Same Light IDs and immutable other-Light objects; the selected Sun intensity alone is zero.
    /// Keeping that receipt retains the existing exact directional Shadow dependency.</summary>
    public RenderLighting RemainderLighting { get; }
    public VolumetricCloudParameters Medium { get; }
    public RenderDirectionalShadow? GeometryShadow { get; }
    public int Steps { get; }
    public ShaderExpr<ShaderFloat3> Transmittance { get; }
    public ShaderExpr<ShaderFloat> GeometryVisibility { get; }
    public ShaderExpr<ShaderFloat3> UnoccludedSunDirect { get; }
    public ShaderExpr<ShaderFloat3> SelectedSunDirect { get; }
    public ShaderExpr<ShaderFloat3> OtherDirect { get; }
    public ShaderExpr<ShaderFloat3> Direct { get; }

    internal CloudGroundShadowComposition(RenderGBufferLightingBuilder builder, string prefix, string sunLightId,
        RenderLighting sourceLighting, RenderLighting remainder, VolumetricCloudParameters medium,
        RenderDirectionalShadow? geometryShadow, int steps, ShaderExpr<ShaderFloat3> transmission,
        ShaderExpr<ShaderFloat> visibility, ShaderExpr<ShaderFloat3> unoccluded, ShaderExpr<ShaderFloat3> selected,
        ShaderExpr<ShaderFloat3> other, RenderShaderParameter<ShaderFloat3> minimum, RenderShaderParameter<ShaderFloat3> maximum,
        RenderShaderParameter<ShaderFloat3> extinction, RenderShaderParameter<ShaderFloat3> sun,
        RenderShaderParameter<ShaderFloat3> radiance, RenderShaderParameter<ShaderFloat> coverage,
        RenderShaderParameter<ShaderFloat> frequency, RenderShaderParameter<ShaderFloat3> offset, string shadowName)
    {
        this.builder = builder; SunLightId = sunLightId; SourceLighting = sourceLighting;
        RemainderLighting = remainder; Medium = medium; GeometryShadow = geometryShadow; Steps = steps;
        Transmittance = transmission; GeometryVisibility = visibility; UnoccludedSunDirect = unoccluded;
        SelectedSunDirect = selected; OtherDirect = other; Direct = builder.Graph.Add(selected, other);
        this.minimum = minimum; this.maximum = maximum; this.extinction = extinction; this.sun = sun;
        this.radiance = radiance; this.coverage = coverage; this.frequency = frequency; this.offset = offset; this.shadowName = shadowName;
    }

    /// <summary>Declare all contributions explicitly. Diffuse and Specular are already shaded indirect radiance.
    /// Surface emission is included exactly once; BuildRadiance must use addEmission:false after composing these terms.</summary>
    public ShaderLightingTerms Terms(ShaderExpr<ShaderFloat3> indirectDiffuse, ShaderExpr<ShaderFloat3> indirectSpecular)
        => SurfaceLightingComposition.Create(builder.Graph, builder.Surface.Emission, Direct, indirectDiffuse, indirectSpecular);

    /// <summary>Transfer a complete current Light/medium/optional geometry-Shadow value set into the same owned
    /// declaration. Selection is by exact ID; Sun direction must equal the declared medium direction bit-for-bit.
    /// No other Light is removed or attenuated. A changed Shadow shape requires an ordinary full candidate.</summary>
    public RenderGBufferLightingDefinition WithSource(RenderGBufferLightingDefinition definition, RenderLighting lighting,
        VolumetricCloudParameters medium, RenderDirectionalShadow? geometryShadow = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var map = geometryShadow ?? GeometryShadow;
        var selected = CloudGroundShadowAuthoring.ValidateSource(lighting, SunLightId, medium, map);
        if ((map is null) != (GeometryShadow is null)) throw new RenderContractException("CLOUD_GROUND_SHADOW_REAUTHOR_REQUIRED");
        var value = definition.WithParameter(minimum, medium.LayerMinimum).WithParameter(maximum, medium.LayerMaximum)
            .WithParameter(extinction, medium.ExtinctionPerWorldUnit).WithParameter(sun, medium.SunDirection)
            .WithParameter(radiance, selected.LinearColor * selected.Intensity).WithParameter(coverage, medium.Coverage)
            .WithParameter(frequency, medium.DetailFrequency).WithParameter(offset, medium.DensityOffset);
        var maps = value.Shadows.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (map is not null) maps[shadowName] = map;
        return value.WithBinding(new(value.Uniforms, lighting.WithLight(selected.WithIntensity(0f)), value.Cubes, maps));
    }
}

/// <summary>One public C# recipe assembled from ordinary same-pixel G-buffer inputs, typed pure Shader functions,
/// and the existing immutable Light/Shadow bindings. It introduces no fixed renderer pass or sampled Buffer ABI.</summary>
public static class CloudGroundShadowAuthoring
{
    /// <summary>Check whether the view can use the selected sun's cloud attenuated direct lighting.</summary>
    public static RenderDeferredOutputs RequireDeferredReceiver(IRenderScreenOutputs source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source as RenderDeferredOutputs ?? throw new RenderContractException("SKELETON_CLOUD_GROUND_SHADOW_FORWARD",
            "The Forward shadow map stores geometry depth. Use CloudGroundShadowAuthoring.Build in Deferred lighting, or retain the Forward cloud pass without ground shadow.");
    }

    public static CloudGroundShadowComposition Build(RenderGBufferLightingBuilder builder, RenderLighting lighting,
        string sunLightId, VolumetricCloudParameters medium, int steps = 8,
        CloudGroundShadowDensityFactory? density = null, RenderDirectionalShadow? geometryShadow = null,
        string prefix = "cloudGround")
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (prefix is not { Length: > 0 and <= 32 } || !char.IsAsciiLetter(prefix[0])
            || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) throw new RenderContractException("CLOUD_GROUND_PREFIX");
        if (steps is not (4 or 8 or 16)) throw new RenderContractException("CLOUD_SUN_STEPS");
        var selected = ValidateSource(lighting, sunLightId, medium, geometryShadow);
        var remainder = lighting.WithLight(selected.WithIntensity(0f)); builder.SetLighting(remainder);
        var g = builder.Graph;
        var minimum = builder.Uniform(prefix + "Minimum", medium.LayerMinimum);
        var maximum = builder.Uniform(prefix + "Maximum", medium.LayerMaximum);
        var extinction = builder.Uniform(prefix + "Extinction", medium.ExtinctionPerWorldUnit);
        var sun = builder.Uniform(prefix + "Sun", medium.SunDirection);
        var radiance = builder.Uniform(prefix + "Radiance", selected.LinearColor * selected.Intensity, ShaderSemantic.LinearColor);
        var coverage = builder.Uniform(prefix + "Coverage", medium.Coverage);
        var frequency = builder.Uniform(prefix + "Frequency", medium.DetailFrequency);
        var offset = builder.Uniform(prefix + "Offset", medium.DensityOffset);
        var parameters = new ShaderVolumetricCloudParameters(minimum.Expression, maximum.Expression, extinction.Expression,
            g.Constant(Vector3.One), sun.Expression, g.Constant(Vector3.Zero, ShaderSemantic.LinearColor), g.Constant(0f), coverage.Expression);
        var samples = density?.Invoke(builder) ?? (position => VolumetricCloudShader.AnalyticDensity(g, position,
            minimum.Expression, maximum.Expression, frequency.Expression, offset.Expression));
        if (samples is null) throw new RenderContractException("CLOUD_GROUND_DENSITY_FACTORY");
        var transmission = CloudGroundShadowShader.Transmittance(g, builder.Pixel.WorldPosition, parameters, samples, steps);
        string shadowName = prefix + "Geometry";
        var map = geometryShadow is null ? null : builder.Shadow(shadowName, geometryShadow);
        var visibility = map is null ? g.Constant(1f) : g.ShadowVisibility(map, builder.Pixel.WorldPosition);
        var unoccluded = DirectionalLightShader.Direct(g, builder.Surface, builder.Pixel.ViewDirection, sun.Expression, radiance.Expression);
        var direct = CloudGroundShadowShader.Apply(g, unoccluded, transmission, visibility);
        var other = map is null ? MaterialLighting.Direct(g, builder.Surface) : MaterialLighting.Direct(g, builder.Surface, map);
        return new(builder, prefix, sunLightId, lighting, remainder, medium, geometryShadow, steps, transmission, visibility,
            unoccluded, direct, other, minimum, maximum, extinction, sun, radiance, coverage, frequency, offset, shadowName);
    }

    internal static RenderLight ValidateSource(RenderLighting lighting, string sunLightId, VolumetricCloudParameters medium,
        RenderDirectionalShadow? geometryShadow)
    {
        ArgumentNullException.ThrowIfNull(lighting); ArgumentNullException.ThrowIfNull(medium); medium.Validate();
        var sun = lighting.Lights.SingleOrDefault(l => l.Id == sunLightId);
        if (sun is null) throw new RenderContractException("CLOUD_GROUND_SUN_ID");
        if (sun.Type != RenderLightType.Directional) throw new RenderContractException("CLOUD_GROUND_SUN_TYPE");
        static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
        if (!Same(sun.Direction.X, medium.SunDirection.X) || !Same(sun.Direction.Y, medium.SunDirection.Y) || !Same(sun.Direction.Z, medium.SunDirection.Z))
            throw new RenderContractException("CLOUD_GROUND_SUN_DIRECTION");
        if (sun.CastShadow != (geometryShadow is not null) || geometryShadow is not null
            && (geometryShadow.LightId != sun.Id || geometryShadow.DirectionToLight != sun.DirectionToLight))
            throw new RenderContractException("CLOUD_GROUND_GEOMETRY_SHADOW");
        if (lighting.Lights.Any(l => l.Id != sunLightId && l.CastShadow)) throw new RenderContractException("CLOUD_GROUND_OTHER_SHADOW_UNSUPPORTED");
        if (!float.IsFinite((sun.LinearColor * sun.Intensity).X) || !float.IsFinite((sun.LinearColor * sun.Intensity).Y)
            || !float.IsFinite((sun.LinearColor * sun.Intensity).Z)) throw new RenderContractException("CLOUD_GROUND_SOLAR_RADIANCE");
        return sun;
    }
}
