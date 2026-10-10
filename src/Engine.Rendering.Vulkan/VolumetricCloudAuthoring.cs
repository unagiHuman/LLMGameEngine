using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record VolumetricCloudOptions
{
    public int Steps { get; init; } = VolumetricCloudShader.MinimumSteps;
    public float StartDeviceDepth { get; init; }
    public float MaxDistance { get; init; } = 256f;
    public VolumetricCloudParameters Medium { get; init; } = new();
    public void Validate()
    {
        VolumetricCloudShader.ValidateSteps(Steps);
        if (!float.IsFinite(StartDeviceDepth) || StartDeviceDepth is < 0f or >= 1f) throw new RenderContractException("CLOUD_START_DEPTH");
        if (!float.IsFinite(MaxDistance) || MaxDistance <= 0f || MaxDistance > VolumeFogShader.MaximumDistance) throw new RenderContractException("CLOUD_MAX_DISTANCE");
        if (Medium is null) throw new RenderContractException("CLOUD_MEDIUM_REQUIRED");
        Medium.Validate();
    }
}

/// <summary>Declare shared author resources/Uniforms once, then return a per-world-position expression factory.</summary>
public delegate VolumetricCloudDensityBuilder VolumetricCloudDensityFactory(RenderShaderBuilder shader);
public delegate VolumetricCloudSolarTransmissionBuilder VolumetricCloudSolarTransmissionFactory(RenderShaderBuilder shader);
public delegate VolumetricCloudWorldShadowBuilder VolumetricCloudWorldShadowFactory(RenderShaderBuilder shader);
/// <summary>Explicit local diffuse incident radiance, already accounting for the author's environment/occlusion approximation.
/// Returns nonnegative finite numeric RGB (ShaderSemantic.None) in linear radiance units;
/// separate from solar irradiance and its directional phase/self-shadow.</summary>
public delegate VolumetricCloudAmbientRadianceBuilder VolumetricCloudAmbientRadianceFactory(RenderShaderBuilder shader);
public sealed record VolumetricCloudPass(string Id, RenderShaderDefinition Definition);

/// <summary>One Color Pass with inspectable Shader, owned values and typed update handles. No render-extent numerical buffer is allocated.</summary>
public sealed class VolumetricCloudComposition
{
    public string Prefix { get; }
    public VolumetricCloudOptions Options { get; }
    public IRenderScreenOutputs Source { get; }
    public RenderColor Input { get; }
    public RenderColor Output { get; }
    public VolumetricCloudPass CloudPass { get; }
    /// <summary>Explicit reusable self-solar transmission; null retains the original four-sample path.</summary>
    public VolumetricCloudLightingLutComposition? LightingLut { get; }
    public RenderShaderParameter<ShaderFloat> StartDeviceDepth { get; }
    public RenderShaderParameter<ShaderFloat> MaxDistance { get; }
    public RenderShaderParameter<ShaderFloat3> LayerMinimum { get; }
    public RenderShaderParameter<ShaderFloat3> LayerMaximum { get; }
    public RenderShaderParameter<ShaderFloat3> ExtinctionPerWorldUnit { get; }
    public RenderShaderParameter<ShaderFloat3> SingleScatteringAlbedo { get; }
    public RenderShaderParameter<ShaderFloat3> SunDirection { get; }
    public RenderShaderParameter<ShaderFloat3> SolarIrradiance { get; }
    public RenderShaderParameter<ShaderFloat> Anisotropy { get; }
    public RenderShaderParameter<ShaderFloat> Coverage { get; }
    /// <summary>Null when a custom density factory is supplied.</summary>
    public RenderShaderParameter<ShaderFloat>? DetailFrequency { get; }
    public RenderShaderParameter<ShaderFloat3>? DensityOffset { get; }

    internal VolumetricCloudComposition(string prefix, VolumetricCloudOptions options, IRenderScreenOutputs source,
        RenderColor input, RenderColor output, VolumetricCloudPass pass,
        RenderShaderParameter<ShaderFloat> start, RenderShaderParameter<ShaderFloat> maximum,
        RenderShaderParameter<ShaderFloat3> minimum, RenderShaderParameter<ShaderFloat3> maximumBounds,
        RenderShaderParameter<ShaderFloat3> extinction, RenderShaderParameter<ShaderFloat3> albedo,
        RenderShaderParameter<ShaderFloat3> sunDirection, RenderShaderParameter<ShaderFloat3> solar,
        RenderShaderParameter<ShaderFloat> anisotropy, RenderShaderParameter<ShaderFloat> coverage,
        RenderShaderParameter<ShaderFloat>? frequency, RenderShaderParameter<ShaderFloat3>? offset,
        VolumetricCloudLightingLutComposition? lightingLut = null)
    {
        Prefix = prefix; Options = options; Source = source; Input = input; Output = output; CloudPass = pass;
        LightingLut = lightingLut;
        StartDeviceDepth = start; MaxDistance = maximum; LayerMinimum = minimum; LayerMaximum = maximumBounds;
        ExtinctionPerWorldUnit = extinction; SingleScatteringAlbedo = albedo; SunDirection = sunDirection; SolarIrradiance = solar;
        Anisotropy = anisotropy; Coverage = coverage; DetailFrequency = frequency; DensityOffset = offset;
    }

    /// <summary>
    /// Produce an identical-IR owned definition for existing Job.SetParameters. Steps and callback resources remain structural;
    /// changing them requires a candidate. This does not mutate or apply the renderer and preserves other author callback values.
    /// </summary>
    public RenderShaderDefinition WithOptions(VolumetricCloudOptions options, RenderShaderDefinition? current = null)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if (options.Steps != Options.Steps) throw new RenderContractException("CLOUD_STEPS_REAUTHOR_REQUIRED");
        var next = current ?? CloudPass.Definition;
        next = next.WithParameter(StartDeviceDepth, options.StartDeviceDepth).WithParameter(MaxDistance, options.MaxDistance)
            ;
        return WithMedium(options.Medium, next);
    }
    public RenderShaderDefinition WithMedium(VolumetricCloudParameters medium, RenderShaderDefinition? current = null)
    {
        ArgumentNullException.ThrowIfNull(medium); medium.Validate();
        LightingLut?.RequireUnchangedDependencies(medium);
        var p = medium;
        var next = (current ?? CloudPass.Definition).WithParameter(LayerMinimum, p.LayerMinimum).WithParameter(LayerMaximum, p.LayerMaximum)
            .WithParameter(ExtinctionPerWorldUnit, p.ExtinctionPerWorldUnit).WithParameter(SingleScatteringAlbedo, p.SingleScatteringAlbedo)
            .WithParameter(SunDirection, p.SunDirection).WithParameter(SolarIrradiance, p.SolarIrradiance)
            .WithParameter(Anisotropy, p.Anisotropy).WithParameter(Coverage, p.Coverage);
        if (DetailFrequency is not null) next = next.WithParameter(DetailFrequency, p.DetailFrequency);
        if (DensityOffset is not null) next = next.WithParameter(DensityOffset, p.DensityOffset);
        return next;
    }
}

/// <summary>
/// Public single-scattering procedural cloud composition. The explicit same-View geometry Depth clips cloud transport;
/// clear Depth 1 is marched to MaxDistance, so the same Color pass works over an authored Sky background.
/// </summary>
public static class VolumetricCloudAuthoring
{
    // Retain the original CLR entry points for compiled callers. Defaults live on the extended
    // overloads; requiring this full argument list avoids ambiguous optional-overload source calls.
    public static VolumetricCloudComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        string prefix, VolumetricCloudOptions options, VolumetricCloudDensityFactory? density,
        VolumetricCloudSolarTransmissionFactory? solarTransmission, VolumetricCloudWorldShadowFactory? worldShadow,
        VolumetricCloudLightingLutComposition? lightingLut)
        => Build(composer, source, prefix, options, density, solarTransmission, worldShadow, lightingLut, ambientRadiance: null);

    public static VolumetricCloudComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        string prefix, VolumetricCloudOptions options, VolumetricCloudDensityFactory? density,
        VolumetricCloudSolarTransmissionFactory? solarTransmission, VolumetricCloudWorldShadowFactory? worldShadow,
        VolumetricCloudLightingLutComposition? lightingLut)
        => Build(composer, source, input, prefix, options, density, solarTransmission, worldShadow, lightingLut, ambientRadiance: null);

    public static VolumetricCloudComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        string prefix, VolumetricCloudOptions options, VolumetricCloudDensityFactory? density = null,
        VolumetricCloudSolarTransmissionFactory? solarTransmission = null, VolumetricCloudWorldShadowFactory? worldShadow = null,
        VolumetricCloudLightingLutComposition? lightingLut = null,
        VolumetricCloudAmbientRadianceFactory? ambientRadiance = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Build(composer, source, source.Color, prefix, options, density, solarTransmission, worldShadow, lightingLut, ambientRadiance);
    }

    /// <summary>
    /// Connect a linear HDR color from the producer's View before Tone mapping. Defaults to a bounded soft ellipsoid with analytic detail.
    /// Density, atmosphere-to-sun transmission and world Shadow callbacks declare their resources on the same public Shader builder.
    /// Sun-side self-shadow is four midpoint samples of the same density, independently from world occlusion.
    /// An explicit LightingLut replaces only those self-shadow samples; shared medium changes require a complete candidate.
    /// Uses one author Color pass and reserves the existing Target Tone pass; global IR, resource and memory budgets are unchanged.
    /// </summary>
    public static VolumetricCloudComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        string prefix, VolumetricCloudOptions options, VolumetricCloudDensityFactory? density = null,
        VolumetricCloudSolarTransmissionFactory? solarTransmission = null, VolumetricCloudWorldShadowFactory? worldShadow = null,
        VolumetricCloudLightingLutComposition? lightingLut = null,
        VolumetricCloudAmbientRadianceFactory? ambientRadiance = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("CLOUD_PREFIX");
        if (source.Color is null || source.Depth is null || source.Color.Owner != composer.Resources
            || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
        if (source.Color.ColorSpace != ShaderSemantic.LinearColor || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate(); lightingLut?.ValidateConsumer(composer.Resources, options.Medium, density);
        composer.Resources.RequireVolumetricCloudCapacity(prefix);
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var graph = shader.Graph; var p = options.Medium;
        var start = shader.Uniform("cloudStartDepth", options.StartDeviceDepth);
        var maximum = shader.Uniform("cloudMaxDistance", options.MaxDistance);
        var minimum = shader.Uniform("cloudMinimum", p.LayerMinimum); var maximumBounds = shader.Uniform("cloudMaximum", p.LayerMaximum);
        var extinction = shader.Uniform("cloudExtinctionValue", p.ExtinctionPerWorldUnit);
        var albedo = shader.Uniform("cloudAlbedo", p.SingleScatteringAlbedo);
        var sun = shader.Uniform("cloudSun", p.SunDirection); var solar = shader.Uniform("cloudSolar", p.SolarIrradiance);
        var phase = shader.Uniform("cloudAnisotropy", p.Anisotropy); var coverage = shader.Uniform("cloudCoverage", p.Coverage);
        RenderShaderParameter<ShaderFloat>? frequency = null; RenderShaderParameter<ShaderFloat3>? offset = null;
        VolumetricCloudDensityBuilder samples;
        if (density is null)
        {
            frequency = shader.Uniform("cloudFrequency", p.DetailFrequency); offset = shader.Uniform("cloudOffset", p.DensityOffset);
            var f = frequency.Expression; var o = offset.Expression;
            samples = position => VolumetricCloudShader.AnalyticDensity(graph, position, minimum.Expression, maximumBounds.Expression, f, o);
        }
        else samples = density(shader) ?? throw new RenderContractException("CLOUD_DENSITY_REQUIRED");
        var air = solarTransmission is null ? null : solarTransmission(shader) ?? throw new RenderContractException("CLOUD_SOLAR_TRANSMISSION_REQUIRED");
        var shadow = worldShadow is null ? null : worldShadow(shader) ?? throw new RenderContractException("CLOUD_SHADOW_REQUIRED");
        var ambient = ambientRadiance is null ? null : ambientRadiance(shader) ?? throw new RenderContractException("CLOUD_AMBIENT_RADIANCE_REQUIRED");
        VolumetricCloudSelfTransmissionBuilder? selfTransmission = null;
        if (lightingLut is not null)
        {
            var table = lightingLut.Bind(shader);
            selfTransmission = position => VolumetricCloudLightingLutShader.Transmittance(graph, table, position,
                minimum.Expression, maximumBounds.Expression, lightingLut.Settings);
        }
        var uv = graph.Input<ShaderFloat2>("uv"); var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = graph.SampleDepth(shader.Depth("cloudSceneDepth", source.Depth), uv);
        var ray = VolumeFogShader.Ray(graph, uv, depth, start.Expression, maximum.Expression);
        var values = new ShaderVolumetricCloudParameters(minimum.Expression, maximumBounds.Expression, extinction.Expression, albedo.Expression,
            sun.Expression, solar.Expression, phase.Expression, coverage.Expression);
        var result = VolumetricCloudShader.Integrate(graph, ray, values, samples, options.Steps, air, shadow, selfTransmission, ambient);
        var definition = shader.Build("volumetricCloudColor", VolumetricCloudShader.Composite(graph, color, result));
        var output = composer.Color(prefix + "-cloud", input, definition);
        return new(prefix, options, source, input, output, new("user-" + prefix + "-cloud", definition), start, maximum,
            minimum, maximumBounds, extinction, albedo, sun, solar, phase, coverage, frequency, offset, lightingLut);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireVolumetricCloudCapacity(string prefix)
    {
        const int cloudPasses = 1, targetTonePasses = 1;
        int withTone = passes.Count + cloudPasses + targetTonePasses;
        int combinedCapacity = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combinedCapacity)
            throw new ShaderBuildException(new("CLOUD_PASS_BUDGET", "error", "Insufficient capacity for one Cloud Color pass and a subsequent Target Tone pass.",
                Source: new("<VolumetricCloudAuthoring.Build>", Symbol: prefix),
                Expected: "author passes <=" + PassCapacity + "; author passes + image copies + History stores <=" + combinedCapacity,
                Actual: "author passes with Cloud and Tone=" + withTone + "; History stores=" + histories.Count,
                Hint: "Choose a composition that fits the explicitly selected validated resource profile."));
        if (ids.Contains(prefix + "-cloud")) throw new RenderContractException("CLOUD_ID_DUPLICATE");
    }
}
