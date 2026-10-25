using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>
/// Two reduced-resolution transport producers and a full-resolution, depth-aware Color composite.
/// Scattering RGB and the sampled same-View device Depth share one record; RGB transmission occupies the second.
/// Reauthor and apply a complete candidate when changing values or callback resources so both records have one generation.
/// </summary>
public sealed class VolumetricCloudLowResolutionComposition
{
    public string Prefix { get; }
    public VolumetricCloudOptions Options { get; }
    public VolumeTransportResolutionOptions ResolutionOptions { get; }
    public IRenderScreenOutputs Source { get; }
    public RenderColor Input { get; }
    public VolumeTransportComposition Transport { get; }
    public RenderColor Output { get; }
    public VolumetricCloudLightingLutComposition? LightingLut { get; }
    public CloudTemporalComposition? Temporal { get; }

    internal VolumetricCloudLowResolutionComposition(string prefix, VolumetricCloudOptions options,
        VolumeTransportResolutionOptions resolutionOptions, IRenderScreenOutputs source, RenderColor input,
        VolumeTransportComposition transport, RenderColor output, VolumetricCloudLightingLutComposition? lightingLut = null, CloudTemporalComposition? temporal = null)
    {
        Prefix = prefix; Options = options; ResolutionOptions = resolutionOptions;
        Source = source; Input = input; Transport = transport; Output = output; LightingLut = lightingLut; Temporal = temporal;
    }
}

/// <summary>
/// Public reduced-resolution bounded single-scattering clouds, using the same typed density, solar transmission,
/// world Shadow and four-sample self-shadow contracts as VolumetricCloudAuthoring.
/// The full-resolution composite preserves input alpha and uses identity transport where no compatible Depth tap exists.
/// </summary>
public static class VolumetricCloudLowResolutionAuthoring
{
    public static VolumetricCloudLowResolutionComposition Build(RenderAuthoringComposer composer,
        IRenderScreenOutputs source, string prefix, VolumetricCloudOptions options,
        VolumeTransportResolutionOptions resolutionOptions, VolumetricCloudDensityFactory? density,
        VolumetricCloudSolarTransmissionFactory? solarTransmission, VolumetricCloudWorldShadowFactory? worldShadow,
        VolumetricCloudLightingLutComposition? lightingLut, CloudTemporalOptions? temporal)
        => Build(composer, source, prefix, options, resolutionOptions, density, solarTransmission, worldShadow, lightingLut, temporal, ambientRadiance: null);

    public static VolumetricCloudLowResolutionComposition Build(RenderAuthoringComposer composer,
        IRenderScreenOutputs source, RenderColor input, string prefix, VolumetricCloudOptions options,
        VolumeTransportResolutionOptions resolutionOptions, VolumetricCloudDensityFactory? density,
        VolumetricCloudSolarTransmissionFactory? solarTransmission, VolumetricCloudWorldShadowFactory? worldShadow,
        VolumetricCloudLightingLutComposition? lightingLut, CloudTemporalOptions? temporal)
        => Build(composer, source, input, prefix, options, resolutionOptions, density, solarTransmission, worldShadow, lightingLut, temporal, ambientRadiance: null);

    public static VolumetricCloudLowResolutionComposition Build(RenderAuthoringComposer composer,
        IRenderScreenOutputs source, string prefix, VolumetricCloudOptions options,
        VolumeTransportResolutionOptions resolutionOptions, VolumetricCloudDensityFactory? density = null,
        VolumetricCloudSolarTransmissionFactory? solarTransmission = null,
        VolumetricCloudWorldShadowFactory? worldShadow = null,
        VolumetricCloudLightingLutComposition? lightingLut = null, CloudTemporalOptions? temporal = null,
        VolumetricCloudAmbientRadianceFactory? ambientRadiance = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Build(composer, source, source.Color, prefix, options, resolutionOptions,
            density, solarTransmission, worldShadow, lightingLut, temporal, ambientRadiance);
    }

    /// <summary>
    /// Evaluate cloud S and RGB T into two FrameTransient RenderLevel buffers, then composite onto an explicitly selected
    /// same-View LinearColor before Tone mapping. Each producer declares its own identical cloud values and callback bindings.
    /// Changing either producer independently is not an atomic cloud update: build and apply the complete candidate instead.
    /// Development Cook caching may reuse unchanged products; this API does not promise an allocation-free value update.
    /// A declared LightingLut replaces only self-solar density marching and joins that same complete candidate contract.
    /// </summary>
    public static VolumetricCloudLowResolutionComposition Build(RenderAuthoringComposer composer,
        IRenderScreenOutputs source, RenderColor input, string prefix, VolumetricCloudOptions options,
        VolumeTransportResolutionOptions resolutionOptions, VolumetricCloudDensityFactory? density = null,
        VolumetricCloudSolarTransmissionFactory? solarTransmission = null,
        VolumetricCloudWorldShadowFactory? worldShadow = null,
        VolumetricCloudLightingLutComposition? lightingLut = null, CloudTemporalOptions? temporal = null,
        VolumetricCloudAmbientRadianceFactory? ambientRadiance = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(resolutionOptions);
        if (prefix is not { Length: > 0 and <= 24 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("CLOUD_PREFIX");
        if (source.Color is null || source.Depth is null || source.Color.Owner != composer.Resources
            || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (source.Color.ColorSpace != ShaderSemantic.LinearColor || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate(); resolutionOptions.Validate();
        lightingLut?.ValidateConsumer(composer.Resources, options.Medium, density);

        var transport = VolumeTransportAuthoring.Build(composer, prefix, resolutionOptions, shader =>
        {
            var graph = shader.Graph; var p = options.Medium;
            var start = shader.Uniform("cloudStartDepth", options.StartDeviceDepth);
            var maximum = shader.Uniform("cloudMaxDistance", options.MaxDistance);
            var minimum = shader.Uniform("cloudMinimum", p.LayerMinimum);
            var maximumBounds = shader.Uniform("cloudMaximum", p.LayerMaximum);
            var extinction = shader.Uniform("cloudExtinctionValue", p.ExtinctionPerWorldUnit);
            var albedo = shader.Uniform("cloudAlbedo", p.SingleScatteringAlbedo);
            var sun = shader.Uniform("cloudSun", p.SunDirection);
            var solar = shader.Uniform("cloudSolar", p.SolarIrradiance);
            var phase = shader.Uniform("cloudAnisotropy", p.Anisotropy);
            var coverage = shader.Uniform("cloudCoverage", p.Coverage);

            VolumetricCloudDensityBuilder samples;
            if (density is null)
            {
                var frequency = shader.Uniform("cloudFrequency", p.DetailFrequency);
                var offset = shader.Uniform("cloudOffset", p.DensityOffset);
                samples = position => VolumetricCloudShader.AnalyticDensity(graph, position,
                    minimum.Expression, maximumBounds.Expression, frequency.Expression, offset.Expression);
            }
            else samples = density(shader) ?? throw new RenderContractException("CLOUD_DENSITY_REQUIRED");
            var air = solarTransmission is null ? null
                : solarTransmission(shader) ?? throw new RenderContractException("CLOUD_SOLAR_TRANSMISSION_REQUIRED");
            var shadow = worldShadow is null ? null
                : worldShadow(shader) ?? throw new RenderContractException("CLOUD_SHADOW_REQUIRED");
            var ambient = ambientRadiance is null ? null
                : ambientRadiance(shader) ?? throw new RenderContractException("CLOUD_AMBIENT_RADIANCE_REQUIRED");
            VolumetricCloudSelfTransmissionBuilder? selfTransmission = null;
            if (lightingLut is not null)
            {
                var table = lightingLut.Bind(shader);
                selfTransmission = position => VolumetricCloudLightingLutShader.Transmittance(graph, table, position,
                    minimum.Expression, maximumBounds.Expression, lightingLut.Settings);
            }

            // A reduced dispatch UV is not necessarily a full-resolution pixel centre. The Depth sample and ray
            // must describe the exact same full-resolution pixel, including non-power-of-two Render extents.
            var uv = RenderViewShader.TexelUv(graph, graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
            var depth = graph.SampleDepth(shader.Depth("cloudSceneDepth", source.Depth), uv);
            var ray = VolumeFogShader.Ray(graph, uv, depth, start.Expression, maximum.Expression);
            var values = new ShaderVolumetricCloudParameters(minimum.Expression, maximumBounds.Expression,
                extinction.Expression, albedo.Expression, sun.Expression, solar.Expression, phase.Expression, coverage.Expression);
            var result = VolumetricCloudShader.Integrate(graph, ray, values, samples, options.Steps, air, shadow, selfTransmission, ambient);
            return new ShaderVolumeTransportEvaluation(new(result.ScatteringRadiance, result.Transmittance), depth);
        });
        var history = temporal is null ? null : CloudTemporalAuthoring.Build(composer, source, transport, prefix, options, temporal);
        if (history is not null) transport = history.Resolved;
        var output = VolumeTransportAuthoring.Composite(composer, source, input, transport, prefix);
        return new(prefix, options, transport.Options, source, input, transport, output, lightingLut, history);
    }
}
