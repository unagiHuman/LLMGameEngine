using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public delegate AtmosphereGpuVisibilityBuilder AtmosphereGpuVisibilityFactory(RenderShaderBuilder shader);
public delegate ShaderExpr<ShaderFloat> AtmosphereGpuVisibilityBuilder(ShaderExpr<ShaderFloat3> worldPosition);

public sealed record AtmosphereGpuOptions
{
    public int Steps { get; init; } = 16;
    public float StartDeviceDepth { get; init; }
    public float MaxDistanceWorldUnits { get; init; } = 1_000f;
    public Vector3 ReferenceWorldPosition { get; init; }
    public AtmosphereLookupSettings Lookup { get; init; } = new();
    internal void Validate(AtmosphereModel model)
    {
        if (Steps is not (8 or 16 or 32)) throw new RenderContractException("ATMOSPHERE_GPU_STEPS");
        new AtmosphereAerialOptions { Steps = 8, StartDeviceDepth = StartDeviceDepth, MaxDistanceWorldUnits = MaxDistanceWorldUnits,
            ReferenceWorldPosition = ReferenceWorldPosition }.Validate(model);
        if (Lookup is null) throw new RenderContractException("ATMOSPHERE_LOOKUP_REQUIRED");
        Lookup.Validate();
    }
}

/// <summary>Explicit Compute producer and one combined Sky/Aerial Color consumer, including typed values for transport-only updates.</summary>
public sealed class AtmosphereGpuComposition
{
    public string Prefix { get; }
    public AtmosphereModel Model { get; }
    public AtmosphereGpuOptions Options { get; }
    public AtmosphereLookupComposition Lookup { get; }
    public AtmosphereTransportTable? Transport { get; }
    public RenderColor Output { get; }
    public string PassId => "user-" + Prefix + "-transport";
    public RenderShaderDefinition Definition { get; }
    public RenderShaderParameter<ShaderFloat3> SunDirection { get; }
    public RenderShaderParameter<ShaderFloat3> SolarIrradiance { get; }
    public RenderShaderParameter<ShaderFloat> ObserverAltitudeMetres { get; }
    public RenderShaderParameter<ShaderFloat3> ReferenceWorldPosition { get; }
    internal AtmosphereGpuComposition(string prefix, AtmosphereModel model, AtmosphereGpuOptions options,
        AtmosphereLookupComposition lookup, AtmosphereTransportTable? transport, RenderColor output, RenderShaderDefinition definition,
        RenderShaderParameter<ShaderFloat3> sun, RenderShaderParameter<ShaderFloat3> energy,
        RenderShaderParameter<ShaderFloat> height, RenderShaderParameter<ShaderFloat3> reference)
    { Prefix = prefix; Model = model; Options = options; Lookup = lookup; Transport = transport; Output = output; Definition = definition;
        SunDirection = sun; SolarIrradiance = energy; ObserverAltitudeMetres = height; ReferenceWorldPosition = reference; }

    /// <summary>Identical IR, no Cook; does not update scene lights, Shadow projections or IBL. For a complete scene change,
    /// prepare one AtmosphereRuntimeController bundle and accept all dependent bindings in one authoring candidate.</summary>
    public RenderShaderDefinition WithFrame(AtmosphereGpuFrame frame, RenderShaderDefinition? current = null)
    {
        ArgumentNullException.ThrowIfNull(frame); frame.Validate(Model);
        return (current ?? Definition).WithParameter(SunDirection, frame.SunDirection).WithParameter(SolarIrradiance, frame.SolarIrradiance)
            .WithParameter(ObserverAltitudeMetres, frame.ObserverAltitudeMetres).WithParameter(ReferenceWorldPosition, frame.ReferenceWorldPosition);
    }
}

public static class AtmosphereGpuAuthoring
{
    public static AtmosphereGpuComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        AtmosphereModel model, string prefix, AtmosphereGpuOptions? options = null, AtmosphereGpuVisibilityFactory? visibility = null,
        AtmosphereTransportTable? preparedTransport = null)
        => Build(composer, source, source.Color, model, prefix, options, visibility, preparedTransport);

    /// <summary>Small GPU transmittance table plus spherical Sky/local geometry transport. Optional visibility shadows the
    /// direct solar in-scattering only; the global isotropic approximation is intentionally not locally shadowed.</summary>
    public static AtmosphereGpuComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        AtmosphereModel model, string prefix, AtmosphereGpuOptions? options = null, AtmosphereGpuVisibilityFactory? visibility = null,
        AtmosphereTransportTable? preparedTransport = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(model); options ??= new(); options.Validate(model);
        if (prefix is not { Length: > 0 and <= 24 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_GPU_PREFIX");
        if (source.Color.Owner != composer.Resources || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (source.Color.ColorSpace != ShaderSemantic.LinearColor || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        composer.Resources.RequireAtmosphereGpuCapacity(prefix);
        var lookup = AtmosphereLookupAuthoring.Build(composer, model, prefix, options.Lookup);
        if (preparedTransport is not null && preparedTransport.SourceHash != model.SourceHash)
            throw new RenderContractException("ATMOSPHERE_TRANSPORT_SOURCE");
        var table = preparedTransport ?? (model.MultipleScattering is not null || model.Parameters.GroundAlbedo != Vector3.Zero ? AtmosphereTransportTable.Create(model) : null);
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var g = shader.Graph;
        var p = model.Parameters;
        var sun = shader.Uniform("atmosphereSun", p.SunDirection, ShaderSemantic.WorldDirection);
        var energy = shader.Uniform("atmosphereEnergy", p.SolarIrradiance, ShaderSemantic.LinearColor);
        var height = shader.Uniform("atmosphereHeight", p.ObserverAltitudeMetres);
        var reference = shader.Uniform("atmosphereReference", options.ReferenceWorldPosition, ShaderSemantic.WorldPosition);
        var frame = new ShaderAtmosphereGpuFrame(sun.Expression, energy.Expression, height.Expression, reference.Expression);
        g.EnsureNative(new("atmosphereCheckedEnergy", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("value", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(all((asuint(value)&2139095040)!=2139095040)&&all(value>=0.0)&&all(value<=1000000.0)?value:float3(asfloat(2143289344)))",
            [ShaderStage.Compute], ["float32"]));
        var checkedEnergy = g.Call<ShaderFloat3>("atmosphereCheckedEnergy", null, ShaderValue.From(energy.Expression));
        var transmission = lookup.Bind(shader);
        var data = table is null ? null : shader.Cube("atmosphereTransportData", table.Data);
        var shadow = visibility?.Invoke(shader);
        if (visibility is not null && shadow is null) throw new RenderContractException("ATMOSPHERE_VISIBILITY_REQUIRED");
        var uv = g.Input<ShaderFloat2>("uv"); var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = g.SampleDepth(shader.Depth("atmosphereDepth", source.Depth), uv);
        var background = g.Select(g.Less(depth, g.Constant(1f)), g.Constant(false), g.Constant(true));
        var ray = VolumeFogShader.Ray(g, uv, depth, g.Constant(options.StartDeviceDepth), g.Constant(options.MaxDistanceWorldUnits));
        // The background is an observer-centred sky dome; a near-plane point can be below the planet at low observer height.
        ray = ray with { Origin = g.Select(background, RenderViewShader.Eye(g), ray.Origin) };
        ShaderExpr<ShaderFloat3> Solar(ShaderExpr<ShaderFloat> h, ShaderExpr<ShaderFloat> mu)
            => g.Multiply(AtmosphereLookupShader.Transmittance(g, transmission, h, mu, model, options.Lookup), checkedEnergy);
        ShaderAtmosphereGpuLighting Lighting(ShaderAtmosphereGpuPoint point)
        {
            var direct = Solar(point.AltitudeMetres, point.SunZenithCosine);
            if (shadow is not null) direct = g.Scale(direct, g.Select(background, g.Constant(1f), shadow(point.WorldPosition)));
            var multiple = table is null ? g.Constant(Vector3.Zero, ShaderSemantic.LinearColor)
                : g.Scale(g.Multiply(table.IsotropicRadiance(g, data!, point.AltitudeMetres, point.SunZenithCosine), checkedEnergy),
                    g.Constant(p.MultipleScatteringScale));
            return new(direct, multiple);
        }
        var transport = AtmosphereGpuShader.Integrate(g, ray, background, model, frame, Lighting,
            table is null ? null : point => g.Multiply(table.GroundRadiance(g, data!, point.SunZenithCosine), checkedEnergy), options.Steps);
        var direction = ray.Direction;
        // The displayed disk and Sky start at the actual View eye, which may have moved away from the reference observer.
        var diskTransmission = AtmosphereGpuShader.SolarTransmittance(g, transmission, RenderViewShader.Eye(g), model, options.Lookup, frame);
        var disk = AtmosphereGpuShader.SolarDisc(g, direction, frame, g.Multiply(diskTransmission, checkedEnergy), p.SolarAngularRadiusRadians);
        var geometry = AtmosphereShader.Composite(g, color, transport);
        var sky = g.Compose(g.Add(transport.ScatteringRadiance, disk), g.Constant(1f));
        var outputColor = g.Select(background, sky, geometry);
        var definition = shader.Build("atmosphereGpuTransport", outputColor);
        var output = composer.Color(prefix + "-transport", input, definition);
        return new(prefix, model, options, lookup, table, output, definition, sun, energy, height, reference);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireAtmosphereGpuCapacity(string prefix)
    {
        int withTone = passes.Count + 3;
        int combinedCapacity = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combinedCapacity)
            throw new RenderContractException("ATMOSPHERE_GPU_PASS_BUDGET");
        if (ids.Contains(prefix + "-transport")) throw new RenderContractException("ATMOSPHERE_GPU_ID_DUPLICATE");
    }
}
