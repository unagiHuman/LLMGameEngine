using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record AtmosphereSkyComposition(RenderColor Output, RenderShaderDefinition Shader, string AtmosphereSourceHash,
    string SkyContentSha256);

/// <summary>Public Color Pass background sampling from an owned linear HDR atmosphere Cube and a separately resolved solar disc.</summary>
public static class AtmosphereSkyAuthoring
{
    public static AtmosphereSkyComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        string prefix, AtmosphereSky sky)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(sky);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_PREFIX");
        if (source.Color.Owner != composer.Resources || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor || source.Color.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = graph.SampleDepth(shader.Depth("atmosphereDepth", source.Depth), uv);
        var point = RenderViewShader.Reconstruct(graph, uv, graph.Constant(0f));
        var direction = RenderViewShader.IncidentDirection(graph, point.WorldPosition);
        var background = graph.Rgb(graph.SampleCube(shader.Cube("atmosphereSky", sky.Radiance), direction, graph.Constant(0f)));
        var solar = SolarDisc(graph, direction, sky.Model);
        var result = graph.Select(graph.Less(depth, graph.Constant(1f)), color,
            graph.Compose(graph.Add(background, solar), graph.Constant(1f)));
        var definition = shader.Build("atmosphereSkyColor", result);
        return new(composer.Color(prefix + "-sky", input, definition), definition, sky.SourceHash, sky.Radiance.ContentSha256);
    }

    /// <summary>Uniform solar disc radiance from beam-normal irradiance divided by its projected solid angle. No empirical halo is added.</summary>
    public static ShaderExpr<ShaderFloat3> SolarDisc(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> direction, AtmosphereModel model)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(model);
        float radius = model.Parameters.SolarAngularRadiusRadians;
        var solarRadiance = model.DirectSunIrradiance / (MathF.PI * MathF.Pow(MathF.Sin(radius), 2f));
        var solarDirection = graph.Constant(model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
        var alignment = graph.Dot(direction, solarDirection);
        // The phase function already produces the circumsolar aureole. Keep the finite disc separate from the IBL Cube.
        return graph.Select(graph.Less(alignment, graph.Constant(MathF.Cos(radius))),
            graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor), graph.Constant(solarRadiance, ShaderSemantic.LinearColor));
    }
}
