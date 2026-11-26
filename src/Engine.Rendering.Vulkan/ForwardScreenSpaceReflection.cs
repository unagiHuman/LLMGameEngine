using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>World distances for a bounded screen-space ray, and the roughness and intensity of its additive contribution.</summary>
public sealed record ForwardScreenSpaceReflectionSettings(float MaxDistance = 10f, float Thickness = .15f,
    float MaxRoughness = .5f, float Strength = .6f, int Steps = 24, int RefinementSteps = 4, bool ReflectionOnly = false);

/// <summary>Forward SSR using the public Color, Depth, Normal and Roughness guides of the same camera.</summary>
public static class ForwardScreenSpaceReflection
{
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardScreenSpaceReflectionSettings? settings = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        settings ??= new();
        if (!float.IsFinite(settings.MaxDistance) || settings.MaxDistance <= 0 ||
            !float.IsFinite(settings.Thickness) || settings.Thickness <= 0 || settings.Thickness >= settings.MaxDistance ||
            !float.IsFinite(settings.MaxRoughness) || settings.MaxRoughness is <= 0 or > 1 ||
            !float.IsFinite(settings.Strength) || settings.Strength is < 0 or > 1)
            throw new RenderContractException("FORWARD_SSR_SETTINGS");
        if (input.Owner != colors || input.OutputEncoding != ColorOutputEncoding.SceneLinear || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("FORWARD_SSR_COLOR_INPUT");
        var shader = new RenderShaderBuilder();
        var graph = shader.Graph;
        var reflection = ScreenSpaceReflectionProjected.Trace(graph, shader.Color("source", input, TextureFilter.Nearest),
            shader.Depth("depth", colors.SceneDepth), shader.Normal("normal", colors.SceneNormal),
            shader.Roughness("roughness", colors.SceneRoughness), graph.Constant(settings.MaxDistance),
            graph.Constant(settings.Thickness), graph.Constant(settings.MaxRoughness), settings.Steps, settings.RefinementSteps);
        var baseColor = settings.ReflectionOnly ? graph.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor)
            : graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var definition = shader.Build("forwardScreenSpaceReflection",
            ScreenSpaceReflection.Add(graph, baseColor, reflection, graph.Constant(settings.Strength)));
        return colors.Shader(id, input, cooker.Cook(definition.Program, RenderShaderKind.Color, cancellationToken).Package,
            definition.Uniforms, samples: definition.Samples);
    }
}

public sealed partial class RenderAuthoringComposer
{
    public RenderColor ScreenSpaceReflection(string id, RenderColor input, ForwardScreenSpaceReflectionSettings? settings = null)
        => ForwardScreenSpaceReflection.Add(Resources, cooker, id, input, settings, cancellation);
}
