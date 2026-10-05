using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Finite single-frame settings. StartDeviceDepth selects a per-pixel start plane; MaxDistance is in world units.</summary>
public sealed record VolumeFogOptions
{
    public int Steps { get; init; } = VolumeFogShader.MinimumSteps;
    public float StartDeviceDepth { get; init; }
    public float MaxDistance { get; init; } = 32f;
    /// <summary>Default homogeneous extinction, in inverse world distance. A custom medium builder may replace it.</summary>
    public float Extinction { get; init; } = .04f;
    /// <summary>Default albedo * incident radiance * phase, in linear HDR. No Scene light or Shadow is implicitly sampled.</summary>
    public Vector3 ScatteringRadiance { get; init; } = new(.3f, .4f, .5f);

    internal void Validate()
    {
        VolumeFogShader.ValidateSteps(Steps);
        if (!float.IsFinite(StartDeviceDepth) || StartDeviceDepth is < 0 or >= 1)
            throw new RenderContractException("VOLUME_FOG_START_DEPTH");
        if (!float.IsFinite(MaxDistance) || MaxDistance <= 0 || MaxDistance > VolumeFogShader.MaximumDistance)
            throw new RenderContractException("VOLUME_FOG_MAX_DISTANCE");
        if (!float.IsFinite(Extinction) || Extinction < 0 || !float.IsFinite(ScatteringRadiance.X) || !float.IsFinite(ScatteringRadiance.Y)
            || !float.IsFinite(ScatteringRadiance.Z) || ScatteringRadiance.X < 0 || ScatteringRadiance.Y < 0 || ScatteringRadiance.Z < 0)
            throw new RenderContractException("VOLUME_FOG_MEDIUM_VALUES");
    }
}

/// <summary>Called once to declare shared Uniforms/resources, then returns the per-point expression factory.</summary>
public delegate VolumeFogSampleBuilder VolumeFogMediumBuilder(RenderShaderBuilder shader);

public sealed record VolumeFogPass(string Id, RenderShaderDefinition Definition);

/// <summary>Public passes and handles. Record is inspectable with ReadPipelineTensor(Record.ResourceId) after drawing.</summary>
public sealed class VolumeFogComposition
{
    public string Prefix { get; }
    public VolumeFogOptions Options { get; }
    public IRenderScreenOutputs Source { get; }
    public RenderColor Input { get; }
    public RenderStorageBuffer Record { get; }
    public RenderColor Output { get; }
    public VolumeFogPass IntegratePass { get; }
    public VolumeFogPass CompositePass { get; }
    public RenderShaderParameter<ShaderFloat> StartDeviceDepth { get; }
    public RenderShaderParameter<ShaderFloat> MaxDistance { get; }
    /// <summary>Null when the caller supplies a custom medium builder.</summary>
    public RenderShaderParameter<ShaderFloat>? Extinction { get; }
    /// <summary>Numerical RGB Uniform; null when the caller supplies a custom medium builder.</summary>
    public RenderShaderParameter<ShaderFloat3>? ScatteringRadiance { get; }

    internal VolumeFogComposition(string prefix, VolumeFogOptions options, IRenderScreenOutputs source, RenderColor input,
        RenderStorageBuffer record, RenderColor output, VolumeFogPass integrate, VolumeFogPass composite,
        RenderShaderParameter<ShaderFloat> start, RenderShaderParameter<ShaderFloat> maximum,
        RenderShaderParameter<ShaderFloat>? extinction, RenderShaderParameter<ShaderFloat3>? radiance)
    {
        Prefix = prefix; Options = options; Source = source; Input = input; Record = record; Output = output;
        IntegratePass = integrate; CompositePass = composite; StartDeviceDepth = start; MaxDistance = maximum;
        Extinction = extinction; ScatteringRadiance = radiance;
    }
}

/// <summary>Builds a public numerical Compute producer and a linear HDR Color consumer; no private renderer branch or new ABI.</summary>
public static class VolumeFogAuthoring
{
    /// <summary>Fog the producer's HDR Color. The source supplies same-View Depth for foreground clipping.</summary>
    public static VolumeFogComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        string prefix, VolumeFogOptions options, VolumeFogMediumBuilder? medium = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Build(composer, source, source.Color, prefix, options, medium);
    }

    /// <summary>
    /// Fog an explicitly selected linear HDR intermediate from the same composer. The caller keeps that Color
    /// in the source View's domain and connects it before Tone mapping. Declare shared medium Uniforms once in
    /// the factory, then use point.WorldPosition/RayDirection/Distance to construct density and light expressions.
    /// Uses one Render-extent float4 buffer and two author passes, and reserves one later Target Tone pass.
    /// </summary>
    public static VolumeFogComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        string prefix, VolumeFogOptions options, VolumeFogMediumBuilder? medium = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(options);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("VOLUME_FOG_PREFIX");
        if (source.Color is null || source.Depth is null || source.Color.Owner != composer.Resources
            || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor || source.Color.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate();
        composer.Resources.RequireVolumeFogCapacity(prefix);

        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = shader.Graph;
        var start = shader.Uniform("fogStartDepth", options.StartDeviceDepth);
        var maximum = shader.Uniform("fogMaxDistance", options.MaxDistance);
        RenderShaderParameter<ShaderFloat>? extinction = null;
        RenderShaderParameter<ShaderFloat3>? radiance = null;
        VolumeFogSampleBuilder sample;
        if (medium is null)
        {
            extinction = shader.Uniform("fogExtinction", options.Extinction);
            radiance = shader.Uniform("fogRadiance", options.ScatteringRadiance);
            var density = extinction.Expression; var scatter = VolumeFogShader.LinearRadiance(graph, radiance.Expression);
            sample = _ => new(density, scatter);
        }
        else sample = medium(shader) ?? throw new RenderContractException("VOLUME_FOG_SAMPLE_REQUIRED");
        var uv = graph.Input<ShaderFloat2>("uv");
        var ray = VolumeFogShader.Ray(graph, uv, graph.SampleDepth(shader.Depth("sceneDepth", source.Depth), uv),
            start.Expression, maximum.Expression);
        var result = VolumeFogShader.Integrate(graph, ray, sample, options.Steps);
        var integration = shader.Build("volumeFogIntegrate", result.Record);
        var record = composer.Resources.StorageBuffer(prefix + "-record", RenderBufferExtent.Render);
        composer.Compute(prefix + "-integrate", record, integration);

        var color = new RenderShaderBuilder(); var cg = color.Graph; var cuv = cg.Input<ShaderFloat2>("uv");
        var recordSample = cg.Sample(color.Buffer("fogRecord", record, TextureFilter.Nearest), cuv, cg.Constant(0f));
        var composite = color.Build("volumeFogCompositeColor", VolumeFogShader.Composite(cg,
            cg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), recordSample));
        var output = composer.Color(prefix + "-composite", input, composite);
        return new(prefix, options, source, input, record, output,
            new("user-" + prefix + "-integrate", integration), new("user-" + prefix + "-composite", composite),
            start, maximum, extinction, radiance);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireVolumeFogCapacity(string prefix)
    {
        const int fogPasses = 2, targetTonePasses = 1;
        int withTone = passes.Count + fogPasses + targetTonePasses;
        int combinedCapacity=ResourceProfile==RenderResourceProfile.Extended?32:17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combinedCapacity)
            throw new ShaderBuildException(new("VOLUME_FOG_PASS_BUDGET", "error",
                "This composition has insufficient capacity for two Fog passes, History stores and a subsequent Target Tone pass.",
                Source: new("<VolumeFogAuthoring.Build>", Symbol: prefix),
                Expected: "author passes <="+PassCapacity+"; author passes + image copies + History stores <="+combinedCapacity,
                Actual: "author passes with Fog and Tone=" + withTone + "; History stores=" + histories.Count,
                Hint: "Select an explicit composition that fits the current profile, or extend its validated graph capacity."));
        if (buffers.Count >= BufferCapacity) throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        if (buffers.ContainsKey(prefix + "-record") || ids.Contains(prefix + "-integrate") || ids.Contains(prefix + "-composite"))
            throw new RenderContractException("VOLUME_FOG_ID_DUPLICATE");
    }
}
