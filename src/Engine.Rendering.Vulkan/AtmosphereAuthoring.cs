using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Immutable local aerial declaration. Distances use world units; the model explicitly supplies the metre conversion.</summary>
public sealed record AtmosphereAerialOptions
{
    public int Steps { get; init; } = AtmosphereShader.MinimumSteps;
    public float StartDeviceDepth { get; init; }
    public float MaxDistanceWorldUnits { get; init; } = 1_000f;
    /// <summary>World position of the model's observer at its +Y radial pole. Reauthor when changing this source reference.</summary>
    public Vector3 ReferenceWorldPosition { get; init; }

    internal void Validate(AtmosphereModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        AtmosphereShader.ValidateSteps(Steps);
        if (!float.IsFinite(StartDeviceDepth) || StartDeviceDepth is < 0f or >= 1f)
            throw new RenderContractException("ATMOSPHERE_AERIAL_START_DEPTH");
        float limit = MathF.Min(AtmosphereShader.MaximumLocalDistanceMetres, model.Parameters.PlanetRadiusMetres * .01f);
        float metres = MaxDistanceWorldUnits * model.Parameters.MetresPerWorldUnit;
        if (!float.IsFinite(MaxDistanceWorldUnits) || MaxDistanceWorldUnits <= 0f || MaxDistanceWorldUnits > VolumeFogShader.MaximumDistance
            || !float.IsFinite(metres) || metres > limit)
            throw new RenderContractException("ATMOSPHERE_AERIAL_MAX_DISTANCE");
        if (!float.IsFinite(ReferenceWorldPosition.X) || !float.IsFinite(ReferenceWorldPosition.Y) || !float.IsFinite(ReferenceWorldPosition.Z))
            throw new RenderContractException("ATMOSPHERE_AERIAL_REFERENCE");
    }
}

public sealed record AtmosphereAerialPass(string Id, RenderShaderDefinition Definition);

/// <summary>One public linear HDR Color Pass, its immutable source and the matching CPU reference. No numerical image buffers are allocated.</summary>
public sealed class AtmosphereAerialComposition
{
    public string Prefix { get; }
    public AtmosphereAerialOptions Options { get; }
    public IRenderScreenOutputs Source { get; }
    public RenderColor Input { get; }
    public RenderColor Output { get; }
    public AtmosphereAerialPass AerialPass { get; }
    public AtmosphereAerialReference Reference { get; }
    public string AtmosphereSourceHash => Reference.Model.SourceHash;

    internal AtmosphereAerialComposition(string prefix, AtmosphereAerialOptions options, IRenderScreenOutputs source,
        RenderColor input, RenderColor output, AtmosphereAerialPass pass, AtmosphereAerialReference reference)
    { Prefix = prefix; Options = options; Source = source; Input = input; Output = output; AerialPass = pass; Reference = reference; }
}

/// <summary>
/// Bounded spectral single scattering expressed through public Shader/Pass/Resource contracts. The source supplies same-view
/// geometry Depth; clear sky is passed through unchanged and may be authored independently before or after this pass.
/// </summary>
public static class AtmosphereAuthoring
{
    public static AtmosphereAerialComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        AtmosphereModel model, string prefix, AtmosphereAerialOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Build(composer, source, source.Color, model, prefix, options);
    }

    /// <summary>
    /// Connect a same-view linear HDR intermediate before Tone mapping. Perspective and orthographic reconstruction both
    /// use VolumeFogShader.Ray. A model, reference position or distance change requires a new validated authoring candidate.
    /// Uses one Color Pass and reserves one later Target Tone pass, without a render-extent numerical intermediate.
    /// Solar attenuation is a 17-knot radial-height approximation within min(10 km, 1% of the planet radius).
    /// </summary>
    public static AtmosphereAerialComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        AtmosphereModel model, string prefix, AtmosphereAerialOptions options)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(model); ArgumentNullException.ThrowIfNull(options);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_AERIAL_PREFIX");
        if (source.Color is null || source.Depth is null || source.Color.Owner != composer.Resources
            || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (source.Color.ColorSpace != ShaderSemantic.LinearColor || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate(model);
        composer.Resources.RequireAtmosphereAerialCapacity(prefix);
        var reference = new AtmosphereAerialReference(model, options.ReferenceWorldPosition, options.Steps);
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = graph.SampleDepth(shader.Depth("atmosphereDepth", source.Depth), uv);
        var ray = VolumeFogShader.Ray(graph, uv, depth, graph.Constant(options.StartDeviceDepth), graph.Constant(options.MaxDistanceWorldUnits));
        var aerial = AtmosphereShader.Integrate(graph, ray, reference);
        var definition = shader.Build("atmosphereAerialColor", AtmosphereShader.CompositeGeometry(graph, color, depth, aerial));
        var output = composer.Color(prefix + "-aerial", input, definition);
        return new(prefix, options, source, input, output, new("user-" + prefix + "-aerial", definition), reference);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireAtmosphereAerialCapacity(string prefix)
    {
        const int aerialPasses = 1, targetTonePasses = 1;
        int withTone = passes.Count + aerialPasses + targetTonePasses;
        int combinedCapacity = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combinedCapacity)
            throw new ShaderBuildException(new("ATMOSPHERE_AERIAL_PASS_BUDGET", "error",
                "This composition has insufficient capacity for an Aerial Perspective pass, History stores and a subsequent Target Tone pass.",
                Source: new("<AtmosphereAuthoring.Build>", Symbol: prefix),
                Expected: "author passes <=" + PassCapacity + "; author passes + image copies + History stores <=" + combinedCapacity,
                Actual: "author passes with Aerial Perspective and Tone=" + withTone + "; History stores=" + histories.Count,
                Hint: "Select an explicit composition that fits the current profile, or extend its validated graph capacity."));
        if (ids.Contains(prefix + "-aerial")) throw new RenderContractException("ATMOSPHERE_AERIAL_ID_DUPLICATE");
    }
}
