using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum OceanEnvironmentReflectionQuality { Mirror, Ggx8, Ggx16 }

/// <summary>Explicit environment filtering, before water Fresnel. GGX uses a normalized, Fresnel-free
/// 8/16-direction estimate. Its finite solar disc is approximated by a beam at the disc centre.
/// Mirror retains the exact finite disc. Roughness is an explicit perceptual value, not a material override.</summary>
public sealed record OceanEnvironmentReflectionOptions
{
    public OceanEnvironmentReflectionQuality Quality { get; init; } = OceanEnvironmentReflectionQuality.Mirror;
    public float Roughness { get; init; }
    /// <summary>Opt into a sharp single-ray cloud over a filtered Sky/Sun. This does not filter cloud density over the GGX lobe.</summary>
    public bool AllowSharpCloudOnFilteredSky { get; init; }
    public void Validate()
    {
        if (!Enum.IsDefined(Quality) || !float.IsFinite(Roughness) || Roughness is < 0 or > 1)
            throw new RenderContractException("OCEAN_REFLECTION_OPTIONS");
        if (Quality == OceanEnvironmentReflectionQuality.Mirror ? Roughness != 0 : Roughness < .04f)
            throw new RenderContractException("OCEAN_REFLECTION_ROUGHNESS_QUALITY");
    }
}

/// <summary>The same immutable cloud declaration used by the visible Sky. Reflection evaluates a new world ray,
/// never the camera's cloud image. Changing density, lighting, box or source requires a complete authoring candidate.
/// With SolarTransmission, Medium.SolarIrradiance is the source's extraterrestrial beam; otherwise it is its local direct Sun.</summary>
public sealed record OceanReflectionCloud
{
    public VolumetricCloudParameters Medium { get; init; } = new();
    public int Steps { get; init; } = VolumetricCloudShader.MinimumSteps;
    public float MaximumDistanceWorldUnits { get; init; } = 256;
    public VolumetricCloudDensityFactory? Density { get; init; }
    public VolumetricCloudSolarTransmissionFactory? SolarTransmission { get; init; }
    public VolumetricCloudWorldShadowFactory? WorldShadow { get; init; }
    public VolumetricCloudLightingLutComposition? LightingLut { get; init; }
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Medium); Medium.Validate(); VolumetricCloudShader.ValidateSteps(Steps);
        if (!float.IsFinite(MaximumDistanceWorldUnits) || MaximumDistanceWorldUnits is <= 0 or > VolumeFogShader.MaximumDistance)
            throw new RenderContractException("OCEAN_REFLECTION_CLOUD_DISTANCE");
    }
}

/// <summary>Ordinary public Color passes. Their sampled Cube, current values, source constants and compiled expressions
/// are included in the existing owned pipeline. There is no per-frame CPU Cube bake or hidden History.
/// Output is incident linear HDR, and must enter WaterSurfaceAuthoring with IncidentRadiance convention.
/// The caller's water composition applies its same-view water visibility mask; this producer evaluates visible front-facing surfaces.</summary>
public sealed class OceanEnvironmentReflectionComposition
{
    public RenderColor Output { get; }
    public RenderColor SkyOutput { get; }
    public RenderShaderDefinition SkyShader { get; }
    public RenderShaderDefinition? CloudShader { get; }
    public string SkyPassId { get; }
    public string? CloudPassId { get; }
    public string AtmosphereSourceHash { get; }
    public string SkyContentSha256 { get; }
    public OceanEnvironmentReflectionOptions Options { get; }
    public OceanReflectionCloud? Cloud { get; }
    private readonly RenderShaderParameter<ShaderFloat>? roughness;
    internal OceanEnvironmentReflectionComposition(RenderColor output, RenderColor skyOutput,
        RenderShaderDefinition skyShader, RenderShaderDefinition? cloudShader, string skyPassId, string? cloudPassId,
        AtmosphereSky sky, OceanEnvironmentReflectionOptions options, OceanReflectionCloud? cloud,
        RenderShaderParameter<ShaderFloat>? roughness)
    {
        Output = output; SkyOutput = skyOutput; SkyShader = skyShader; CloudShader = cloudShader;
        SkyPassId = skyPassId; CloudPassId = cloudPassId; AtmosphereSourceHash = sky.SourceHash;
        SkyContentSha256 = sky.Radiance.ContentSha256; Options = options; Cloud = cloud; this.roughness = roughness;
    }
    /// <summary>Update the same fixed GGX declaration through the normal candidate/Uniform path.
    /// Quality and shared atmosphere/cloud changes require a complete composition.</summary>
    public RenderShaderDefinition WithRoughness(float value, RenderShaderDefinition? current = null)
    {
        (Options with { Roughness = value }).Validate();
        if (roughness is null) throw new RenderContractException("OCEAN_REFLECTION_MIRROR_PARAMETER");
        return (current ?? SkyShader).WithParameter(roughness, value);
    }
}

/// <summary>Sky, separately resolved Sun, and optional bounded single-scattering cloud expressed with the same public
/// Shader/Pass/Resource APIs as game authors. No surface/Scene reflection, cloud roughness convolution,
/// reflection Temporal or joint atmosphere/cloud transport is implied. Existing profile/capacity checks remain authoritative.</summary>
public static class OceanEnvironmentReflectionAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<OceanEnvironmentReflectionAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.RegisterNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    public static OceanEnvironmentReflectionComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        string id, AtmosphereSky sky, OceanEnvironmentReflectionOptions? options = null, OceanReflectionCloud? cloud = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(sky);
        RenderCompositionDeclaration.Id(id);
        if (id.Length > 28) throw new RenderContractException("OCEAN_REFLECTION_ID");
        if (source.Color is null || source.Depth is null || source.Normal is null || source.Color.Owner != composer.Resources
            || source.Depth.Owner != composer.Resources || source.Normal.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (source.Color.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        if (source.Depth.ResourceId != composer.Resources.SceneDepth.ResourceId)
            throw new RenderContractException("OCEAN_REFLECTION_SURFACE_DEPTH");
        options ??= new(); options.Validate(); cloud?.Validate();
        if (cloud is not null)
        {
            if (options.Quality != OceanEnvironmentReflectionQuality.Mirror && !options.AllowSharpCloudOnFilteredSky)
                throw new RenderContractException("OCEAN_REFLECTION_FILTERED_CLOUD_UNSUPPORTED");
            var solar = cloud.SolarTransmission is null ? sky.Model.DirectSunIrradiance : sky.Model.Parameters.SolarIrradiance;
            if (cloud.Medium.SunDirection != sky.Model.Parameters.SunDirection || cloud.Medium.SolarIrradiance != solar)
                throw new RenderContractException("OCEAN_REFLECTION_CLOUD_SUN_SOURCE");
            cloud.LightingLut?.ValidateConsumer(composer.Resources, cloud.Medium, cloud.Density);
        }

        var shader = composer.CreateShaderBuilder(RenderShaderKind.Color, id + "-sky"); var graph = shader.Graph;
        var surface = Surface(shader, source); var cube = shader.Cube("oceanReflectionSky", sky.Radiance);
        var zero = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        RenderShaderParameter<ShaderFloat>? roughness = null;
        ShaderExpr<ShaderFloat3> radiance;
        if (options.Quality == OceanEnvironmentReflectionQuality.Mirror)
            radiance = graph.Add(graph.Rgb(graph.SampleCube(cube, surface.Reflected, graph.Constant(0f))),
                AtmosphereSkyAuthoring.SolarDisc(graph, surface.Reflected, sky.Model));
        else
        {
            roughness = shader.Uniform("oceanReflectionRoughness", options.Roughness);
            int count = options.Quality == OceanEnvironmentReflectionQuality.Ggx8 ? 8 : 16;
            var weighted = zero; var total = graph.Constant(0f);
            for (int i = 0; i < count; i++)
            {
                uint bits = (uint)i; bits = (bits << 16) | (bits >> 16);
                bits = ((bits & 0x55555555) << 1) | ((bits & 0xAAAAAAAA) >> 1);
                bits = ((bits & 0x33333333) << 2) | ((bits & 0xCCCCCCCC) >> 2);
                bits = ((bits & 0x0F0F0F0F) << 4) | ((bits & 0xF0F0F0F0) >> 4);
                bits = ((bits & 0x00FF00FF) << 8) | ((bits & 0xFF00FF00) >> 8);
                var sample = ReflectionSignalFilter.GgxSample(graph, surface.Normal, surface.View, roughness.Expression,
                    new((i + .5f) / count, bits * 2.3283064365386963e-10f));
                weighted = graph.Add(weighted, graph.Scale(graph.Rgb(graph.SampleCube(cube, sample.Direction, graph.Constant(0f))), sample.Weight));
                total = graph.Add(total, sample.Weight);
            }
            var sun = graph.Constant(sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
            Native(graph, "oceanSunHalfCosine", ShaderValueType.Float, ShaderSemantic.None,
                [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                 new("s", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "dot(n,v+s)*rsqrt(max(dot(v+s,v+s),1e-12))");
            string alpha = "(r*r*r*r)", nv = "max(nv,0.00001)", nl = "max(nl,0.0)";
            string G1(string cosine) => "(2.0*" + cosine + "/max(" + cosine + "+sqrt(" + alpha + "+(1.0-" + alpha + ")*" + cosine + "*" + cosine + "),1e-12))";
            Native(graph, "oceanSunGgxKernel", ShaderValueType.Float, ShaderSemantic.None,
                [new("nv", ShaderValueType.Float), new("nl", ShaderValueType.Float), new("nh", ShaderValueType.Float), new("r", ShaderValueType.Float)],
                "(" + Finite("nv") + "&&" + Finite("nl") + "&&" + Finite("nh") + "&&" + Finite("r") + "&&r>=0.04&&r<=1.0"
                + "?(nv>0.00001&&nl>0.0?" + alpha + "*" + G1(nv) + "*" + G1(nl)
                + "/max(12.566370614359172*" + nv + "*pow(nh*nh*(" + alpha + "-1.0)+1.0,2.0),1e-20):0.0):" + Invalid + ")");
            var kernel = graph.Call<ShaderFloat>("oceanSunGgxKernel", Source,
                ShaderValue.From(graph.Call<ShaderFloat>("oceanReflectionCosine", Source, ShaderValue.From(surface.Normal), ShaderValue.From(surface.View))),
                ShaderValue.From(graph.Call<ShaderFloat>("oceanReflectionCosine", Source, ShaderValue.From(surface.Normal), ShaderValue.From(sun))),
                ShaderValue.From(graph.Call<ShaderFloat>("oceanSunHalfCosine", Source, ShaderValue.From(surface.Normal), ShaderValue.From(surface.View), ShaderValue.From(sun))),
                ShaderValue.From(roughness.Expression));
            // The beam is deterministic, unlike sampling the very small disc with only 8/16 directions.
            // Average PDF-normalized weights are the same normalization used for the filtered Sky.
            weighted = graph.Add(weighted, graph.Scale(graph.Constant(sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor),
                graph.Scale(kernel, graph.Constant(count))));
            Native(graph, "oceanReflectionNormalize", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("weight", ShaderValueType.Float)],
                "(" + Finite("rgb") + "&&all(rgb>=0.0)&&" + Finite("weight") + "&&weight>0.0?rgb/weight:float3(" + Invalid + "))");
            radiance = graph.Call<ShaderFloat3>("oceanReflectionNormalize", Source, ShaderValue.From(weighted), ShaderValue.From(total));
        }
        var definition = shader.Build("oceanEnvironmentSkyReflection", graph.Compose(graph.Select(surface.Valid, radiance, zero), graph.Constant(1f)));
        var skyOutput = composer.Color(id + "-sky", source.Color, definition);
        RenderShaderDefinition? cloudDefinition = null; var output = skyOutput;
        if (cloud is not null)
        {
            var b = composer.CreateShaderBuilder(RenderShaderKind.Color, id + "-cloud"); var g = b.Graph; var hit = Surface(b, source); var p = cloud.Medium;
            var minimum = b.Uniform("oceanCloudMinimum", p.LayerMinimum); var maximum = b.Uniform("oceanCloudMaximum", p.LayerMaximum);
            var extinction = b.Uniform("oceanCloudExtinction", p.ExtinctionPerWorldUnit); var albedo = b.Uniform("oceanCloudAlbedo", p.SingleScatteringAlbedo);
            var sun = b.Uniform("oceanCloudSun", p.SunDirection); var solar = b.Uniform("oceanCloudSolar", p.SolarIrradiance);
            var phase = b.Uniform("oceanCloudPhase", p.Anisotropy); var coverage = b.Uniform("oceanCloudCoverage", p.Coverage);
            VolumetricCloudDensityBuilder density;
            if (cloud.Density is null)
            {
                var frequency = b.Uniform("oceanCloudFrequency", p.DetailFrequency); var offset = b.Uniform("oceanCloudOffset", p.DensityOffset);
                density = position => VolumetricCloudShader.AnalyticDensity(g, position, minimum.Expression, maximum.Expression, frequency.Expression, offset.Expression);
            }
            else density = cloud.Density(b) ?? throw new RenderContractException("CLOUD_DENSITY_REQUIRED");
            var air = cloud.SolarTransmission is null ? null : cloud.SolarTransmission(b) ?? throw new RenderContractException("CLOUD_SOLAR_TRANSMISSION_REQUIRED");
            var shadow = cloud.WorldShadow is null ? null : cloud.WorldShadow(b) ?? throw new RenderContractException("CLOUD_SHADOW_REQUIRED");
            VolumetricCloudSelfTransmissionBuilder? self = null;
            if (cloud.LightingLut is not null)
            {
                var table = cloud.LightingLut.Bind(b, "oceanCloudLighting");
                self = position => VolumetricCloudLightingLutShader.Transmittance(g, table, position, minimum.Expression, maximum.Expression, cloud.LightingLut.Settings);
            }
            var ray = new ShaderVolumeFogRay(hit.Position, hit.Reflected, g.Constant(cloud.MaximumDistanceWorldUnits));
            var values = new ShaderVolumetricCloudParameters(minimum.Expression, maximum.Expression, extinction.Expression, albedo.Expression,
                sun.Expression, solar.Expression, phase.Expression, coverage.Expression);
            var result = VolumetricCloudShader.Integrate(g, ray, values, density, cloud.Steps, air, shadow, self);
            var input = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
            var composed = VolumetricCloudShader.Composite(g, input, result);
            cloudDefinition = b.Build("oceanEnvironmentCloudReflection", g.Select(hit.Valid, composed, g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor)));
            output = composer.Color(id + "-cloud", skyOutput, cloudDefinition);
        }
        return new(output, skyOutput, definition, cloudDefinition, "user-" + id + "-sky", cloud is null ? null : "user-" + id + "-cloud",
            sky, options, cloud, roughness);
    }

    private sealed record SurfaceRay(ShaderExpr<ShaderFloat3> Position, ShaderExpr<ShaderFloat3> Normal,
        ShaderExpr<ShaderFloat3> View, ShaderExpr<ShaderFloat3> Reflected, ShaderExpr<ShaderBool> Valid);
    private static SurfaceRay Surface(RenderShaderBuilder shader, IRenderScreenOutputs source)
    {
        var g = shader.Graph; var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var depth = g.SampleDepth(shader.Depth("oceanReflectionDepth", source.Depth), uv);
        var foreground = g.Less(depth, g.Constant(1f));
        var position = RenderViewShader.Reconstruct(g, uv, g.Select(foreground, depth, g.Constant(0f)));
        Native(g, "oceanReflectionUnitNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(" + Finite("n") + "&&" + Finite("dot(n,n)") + "&&dot(n,n)>=1e-12?n*rsqrt(dot(n,n)):float3(" + Invalid + "))");
        var normal = g.Select(foreground,
            g.Call<ShaderFloat3>("oceanReflectionUnitNormal", Source, ShaderValue.From(g.SampleNormal(shader.Normal("oceanReflectionNormal", source.Normal), uv))),
            g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        Native(g, "oceanReflectionView", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(" + Finite("i") + "&&abs(dot(i,i)-1.0)<=0.0001?-i:float3(" + Invalid + "))");
        var view = g.Call<ShaderFloat3>("oceanReflectionView", Source, ShaderValue.From(RenderViewShader.IncidentDirection(g, position.WorldPosition)));
        Native(g, "oceanReflectionDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "normalize(2.0*dot(v,n)*n-v)");
        var reflected = g.Call<ShaderFloat3>("oceanReflectionDirection", Source, ShaderValue.From(view), ShaderValue.From(normal));
        Native(g, "oceanReflectionCosine", ShaderValueType.Float, ShaderSemantic.None,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "dot(n,v)");
        var valid = g.Select(position.Valid, g.Select(foreground,
            g.Less(g.Constant(.00001f), g.Call<ShaderFloat>("oceanReflectionCosine", Source, ShaderValue.From(normal), ShaderValue.From(view))),
            g.Constant(false)), g.Constant(false));
        return new(position.WorldPosition, normal, view, reflected, valid);
    }
}
