using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>World distances, roughness, and additive intensity for Forward screen-space reflections.
/// <c>Steps</c> budgets groups of up to four device-depth probes. <c>RefinementSteps</c> controls crossing bisection.</summary>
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
        if (settings.Steps is < 8 or > 64) throw new RenderContractException("SCREEN_SSR_STEPS");
        if (settings.RefinementSteps is < 1 or > 8) throw new RenderContractException("SCREEN_SSR_REFINEMENT_STEPS");

        var shader = new RenderShaderBuilder(RenderShaderKind.Color, ShaderCapacity.Standard, ShaderNumericChecks.FinalOutput);
        var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var depth = shader.Depth("depth", colors.SceneDepth);
        var normal = shader.Normal("normal", colors.SceneNormal);
        var roughness = shader.Roughness("roughness", colors.SceneRoughness);
        var centerUv = RenderViewShader.TexelUv(graph, uv);
        var center = RenderViewShader.Reconstruct(graph, centerUv, graph.SampleDepth(depth, centerUv));
        var glsl = new ShaderGlslCompiler(graph)
        {
            // Include a terminal probe at the clipped endpoint.
            RuntimeLoopIterationLimit = settings.Steps * ForwardReflectionMarch.ProbesPerStep + 1
        };
        glsl.Bind("fragCoord", centerUv);
        for (int column = 0; column < 4; column++)
        {
            glsl.Bind($"projection{column}", RenderViewShader.MatrixColumn(graph, column));
            glsl.Bind($"inverseProjection{column}", RenderViewShader.MatrixColumn(graph, column, inverse: true));
        }
        glsl.BindResource("sceneDepth", depth);
        glsl.BindResource("source", shader.Color("source", input, TextureFilter.Linear));
        glsl.Bind("centerUv", centerUv);
        glsl.Bind("centerValid", center.Valid);
        glsl.Bind("centerPosition", center.WorldPosition);
        glsl.Bind("incident", RenderViewShader.IncidentDirection(graph, center.WorldPosition));
        glsl.Bind("worldNormal", graph.SampleNormal(normal, centerUv));
        glsl.Bind("roughness", graph.SampleRoughness(roughness, centerUv));
        glsl.Bind("texelSize", RenderViewShader.TexelSize(graph));
        glsl.Bind("maxDistance", graph.Constant(settings.MaxDistance));
        glsl.Bind("thickness", graph.Constant(settings.Thickness));
        glsl.Bind("maxRoughness", graph.Constant(settings.MaxRoughness));
        glsl.Bind("strength", graph.Constant(settings.Strength));
        glsl.Bind("baseColor", settings.ReflectionOnly
            ? graph.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor)
            : graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor));
        var rgba = glsl.CompilePost(ForwardReflectionMarch.Source(settings.Steps, settings.RefinementSteps),
            "<ForwardScreenSpaceReflection>");
        var definition = shader.Build("forwardScreenSpaceReflection", GlslOutputs.Color(graph, rgba));

        return colors.Shader(id, input, cooker.Cook(definition.Program, RenderShaderKind.Color, cancellationToken).Package,
            definition.Uniforms, samples: definition.Samples);
    }
}

public sealed partial class RenderAuthoringComposer
{
    public RenderColor ScreenSpaceReflection(string id, RenderColor input, ForwardScreenSpaceReflectionSettings? settings = null)
        => ForwardScreenSpaceReflection.Add(Resources, cooker, id, input, settings, cancellation);
}
