using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Cached medium/Sky producers and same-view low-resolution geometry S/T, followed by one full-resolution HDR composite.
/// Shared changes require a complete candidate; separate S and T parameter publication is not an atomic atmosphere update.</summary>
public sealed class AtmosphereLowResolutionComposition
{
    public string Prefix { get; }
    public AtmosphereModel Model { get; }
    public AtmosphereGpuOptions Options { get; }
    public AtmosphereLookupComposition Lookup { get; }
    public AtmosphereTransportTable? Transport { get; }
    public RenderStorageBuffer SkyView { get; }
    public int SkyWidth { get; }
    public int SkyHeight { get; }
    public string SkyPassId => "user-" + Prefix + "-sky-view";
    public RenderShaderDefinition SkyDefinition { get; }
    public VolumeTransportComposition Aerial { get; }
    public string PassId => "user-" + Prefix + "-composite";
    public RenderShaderDefinition Definition { get; }
    public RenderColor Output { get; }
    public string SourceHash => Model.SourceHash;
    internal AtmosphereLowResolutionComposition(string prefix, AtmosphereModel model, AtmosphereGpuOptions options,
        AtmosphereLookupComposition lookup, AtmosphereTransportTable? transport, RenderStorageBuffer sky, int width, int height,
        RenderShaderDefinition skyDefinition, VolumeTransportComposition aerial, RenderShaderDefinition definition, RenderColor output)
    { Prefix = prefix; Model = model; Options = options; Lookup = lookup; Transport = transport; SkyView = sky; SkyWidth = width;
        SkyHeight = height; SkyDefinition = skyDefinition; Aerial = aerial; Definition = definition; Output = output; }
}

public static class AtmosphereLowResolutionAuthoring
{
    public static AtmosphereLowResolutionComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        AtmosphereModel model, string prefix, AtmosphereGpuOptions options, VolumeTransportResolutionOptions resolution,
        int skyWidth = 128, int skyHeight = 64, AtmosphereGpuVisibilityFactory? visibility = null, AtmosphereTransportTable? preparedTransport = null)
        => Build(composer, source, source.Color, model, prefix, options, resolution, skyWidth, skyHeight, visibility, preparedTransport);

    /// <summary>Sky is disk-free per-unit solar radiance on a horizon-separated grid, cached with exact runtime View inputs.
    /// Geometry retains explicit world Shadow and evaluates current Depth every frame. Unmatched depth taps use identity transport.
    /// Full-resolution solar disk attenuation uses the actual View Eye, including an Eye different from the reference observer.</summary>
    public static AtmosphereLowResolutionComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        AtmosphereModel model, string prefix, AtmosphereGpuOptions options, VolumeTransportResolutionOptions resolution,
        int skyWidth = 128, int skyHeight = 64, AtmosphereGpuVisibilityFactory? visibility = null, AtmosphereTransportTable? preparedTransport = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(model); ArgumentNullException.ThrowIfNull(options); ArgumentNullException.ThrowIfNull(resolution);
        options.Validate(model); resolution.Validate(); AtmosphereSkyViewShader.ValidateExtent(skyWidth, skyHeight);
        if (prefix is not { Length: > 0 and <= 17 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_LOW_PREFIX");
        if (source.Color.Owner != composer.Resources || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (source.Color.ColorSpace != ShaderSemantic.LinearColor || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        if (preparedTransport is not null && preparedTransport.SourceHash != model.SourceHash) throw new RenderContractException("ATMOSPHERE_TRANSPORT_SOURCE");
        composer.Resources.RequireAtmosphereLowResolutionCapacity(prefix, resolution.UseComputePair);
        var lookup = AtmosphereLookupAuthoring.BuildReusable(composer, model, prefix, options.Lookup);
        var table = preparedTransport ?? (model.MultipleScattering is not null || model.Parameters.GroundAlbedo != Vector3.Zero
            ? AtmosphereTransportTable.Create(model) : null);
        var usage = RenderBufferUsage.StorageRead | RenderBufferUsage.StorageWrite | RenderBufferUsage.TransferRead;
        var sky = composer.Resources.StorageBuffer(prefix + "-sky-view", new(skyWidth, skyHeight), usage, RenderResourceLifetime.Retained);
        var skyShader = new RenderShaderBuilder(RenderShaderKind.Compute); var sg = skyShader.Graph;
        var skyFrame = Frame(skyShader, model, options, unitEnergy: true);
        var skyUv = sg.Input<ShaderFloat2>("uv"); var eye = RenderViewShader.Eye(sg);
        var skyGeometry = AtmosphereSkyViewShader.Frame(sg, eye, model, skyFrame);
        var skyDirection = AtmosphereSkyViewShader.Direction(sg, skyUv, skyGeometry, skyWidth, skyHeight);
        var skyRay = new ShaderVolumeFogRay(eye, skyDirection, sg.Constant(0f));
        var skyTransport = Integrate(skyShader, lookup, table, model, options, skyFrame, skyRay, sg.Constant(true), null);
        var skyDefinition = skyShader.Build("atmosphereSkyViewGenerate", AtmosphereSkyViewShader.Record(sg, skyTransport.ScatteringRadiance, skyUv));
        composer.Compute(prefix + "-sky-view", sky, skyDefinition, RenderComputeUpdateMode.WhenInputsChange);

        var aerial = VolumeTransportAuthoring.Build(composer, prefix + "-aerial", resolution, shader =>
        {
            var g = shader.Graph; var frame = Frame(shader, model, options, unitEnergy: false);
            var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
            var depth = g.SampleDepth(shader.Depth("atmosphereDepth", source.Depth), uv);
            var background = g.Select(g.Less(depth, g.Constant(1f)), g.Constant(false), g.Constant(true));
            var ray = VolumeFogShader.Ray(g, uv, depth, g.Constant(options.StartDeviceDepth), g.Constant(options.MaxDistanceWorldUnits));
            // Clear background is handled by cached Sky, and its unused geometry expressions remain inside the valid local domain.
            ray = ray with { Origin = g.Select(background, frame.ReferenceWorldPosition, ray.Origin), Distance = g.Select(background, g.Constant(0f), ray.Distance) };
            var transport = Integrate(shader, lookup, table, model, options, frame, ray, g.Constant(false), visibility);
            transport = new(g.Select(background, g.Constant(Vector3.Zero, ShaderSemantic.LinearColor), transport.ScatteringRadiance),
                g.Select(background, g.Constant(Vector3.One), transport.Transmittance));
            return new(transport, depth);
        });

        var composite = new RenderShaderBuilder(RenderShaderKind.Color); var cg = composite.Graph;
        var compositeFrame = Frame(composite, model, options, unitEnergy: false);
        var uvFull = RenderViewShader.TexelUv(cg, cg.Input<ShaderFloat2>("uv"));
        var fullDepth = cg.SampleDepth(composite.Depth("atmosphereDepth", source.Depth), uvFull);
        var isGeometry = cg.Less(fullDepth, cg.Constant(1f));
        var low = VolumeTransportShader.Upsample(cg, composite.Buffer("atmosphereScattering", aerial.ScatteringDepth, TextureFilter.Nearest),
            composite.Buffer("atmosphereTransmission", aerial.Transmittance, TextureFilter.Nearest), uvFull, fullDepth, resolution);
        var incoming = cg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var geometryColor = AtmosphereShader.Composite(cg, incoming, low.Transport);
        var start = RenderViewShader.Reconstruct(cg, uvFull, cg.Constant(options.StartDeviceDepth));
        var direction = RenderViewShader.IncidentDirection(cg, start.WorldPosition);
        var fullEye = RenderViewShader.Eye(cg); var skyMapping = AtmosphereSkyViewShader.Frame(cg, fullEye, model, compositeFrame);
        var skySample = AtmosphereSkyViewShader.Sample(cg, composite.Buffer("atmosphereSkyView", sky, TextureFilter.Nearest),
            direction, skyMapping, skyWidth, skyHeight);
        var diskTransmission = AtmosphereGpuShader.SolarTransmittance(cg, lookup.Bind(composite), fullEye, model, options.Lookup, compositeFrame);
        var disk = AtmosphereGpuShader.SolarDisc(cg, direction, compositeFrame, cg.Multiply(diskTransmission, compositeFrame.SolarIrradiance), model.Parameters.SolarAngularRadiusRadians);
        var skyColor = cg.Compose(cg.Add(cg.Multiply(skySample.Radiance, compositeFrame.SolarIrradiance), disk), cg.Constant(1f));
        var definition = composite.Build("atmosphereLowComposite", cg.Select(isGeometry, geometryColor, skyColor));
        var output = composer.Color(prefix + "-composite", input, definition);
        return new(prefix, model, options, lookup, table, sky, skyWidth, skyHeight, skyDefinition, aerial, definition, output);
    }

    private static ShaderAtmosphereGpuFrame Frame(RenderShaderBuilder shader, AtmosphereModel model, AtmosphereGpuOptions options, bool unitEnergy)
    {
        var g = shader.Graph; var p = model.Parameters;
        var sun = AtmosphereGpuShader.DirectionToSun(g, shader.Uniform("atmosphereSun", p.SunDirection).Expression);
        var height = shader.Uniform("atmosphereHeight", p.ObserverAltitudeMetres).Expression;
        g.EnsureNative(new("atmosLowWorldPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("value", ShaderValueType.Float3)], "(all((asuint(value)&2139095040)!=2139095040)?value:float3(asfloat(2143289344)))", [ShaderStage.Compute], ["float32"]));
        var reference = g.Call<ShaderFloat3>("atmosLowWorldPosition", null, ShaderValue.From(shader.Uniform("atmosphereReference", options.ReferenceWorldPosition).Expression));
        var energy = unitEnergy ? g.Constant(Vector3.One, ShaderSemantic.LinearColor)
            : VolumeFogShader.LinearRadiance(g, shader.Uniform("atmosphereEnergy", p.SolarIrradiance).Expression);
        return new(sun, energy, height, reference);
    }

    private static ShaderAtmosphereAerialResult Integrate(RenderShaderBuilder shader, AtmosphereLookupComposition lookup,
        AtmosphereTransportTable? table, AtmosphereModel model, AtmosphereGpuOptions options, ShaderAtmosphereGpuFrame frame,
        ShaderVolumeFogRay ray, ShaderExpr<ShaderBool> background, AtmosphereGpuVisibilityFactory? visibility)
    {
        var g = shader.Graph; var transmission = lookup.Bind(shader);
        var data = table is null ? null : shader.Cube("atmosphereTransportData", table.Data);
        var shadow = visibility?.Invoke(shader);
        if (visibility is not null && shadow is null) throw new RenderContractException("ATMOSPHERE_VISIBILITY_REQUIRED");
        ShaderAtmosphereGpuLighting Lighting(ShaderAtmosphereGpuPoint point)
        {
            var direct = g.Multiply(AtmosphereLookupShader.Transmittance(g, transmission, point.AltitudeMetres, point.SunZenithCosine, model, options.Lookup), frame.SolarIrradiance);
            if (shadow is not null) direct = g.Scale(direct, shadow(point.WorldPosition));
            var multiple = table is null ? g.Constant(Vector3.Zero, ShaderSemantic.LinearColor)
                : g.Scale(g.Multiply(table.IsotropicRadiance(g, data!, point.AltitudeMetres, point.SunZenithCosine), frame.SolarIrradiance), g.Constant(model.Parameters.MultipleScatteringScale));
            return new(direct, multiple);
        }
        return AtmosphereGpuShader.Integrate(g, ray, background, model, frame, Lighting,
            table is null ? null : point => g.Multiply(table.GroundRadiance(g, data!, point.SunZenithCosine), frame.SolarIrradiance), options.Steps);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireAtmosphereLowResolutionCapacity(string prefix, bool pairOutputs = false)
    {
        int withTone = passes.Count + (pairOutputs ? 5 : 6);
        int combined = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combined || buffers.Count + 4 > BufferCapacity)
            throw new RenderContractException("ATMOSPHERE_LOW_PASS_BUDGET");
        if (ids.Contains(prefix + "-sky-view") || ids.Contains(prefix + "-composite")) throw new RenderContractException("ATMOSPHERE_LOW_ID_DUPLICATE");
    }
}
