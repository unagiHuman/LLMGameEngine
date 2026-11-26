using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Focus is positive linear view depth. Aperture and MaxBlur follow the Bokeh UV kernel.</summary>
public sealed record ForwardBokehSettings(float Focus, float Aperture = .025f, float MaxBlur = .01f);

/// <summary>Strength scales current-to-previous UV motion. Samples includes the current pixel.</summary>
public sealed record ForwardMotionBlurSettings(float Strength = .5f, int Samples = 8);

/// <summary>Scene-linear depth of field and directional motion blur for a Forward post chain.</summary>
public static class ForwardLensEffects
{
    private static readonly Vector2[] BokehRing =
    [
        new(0, .4f), new(.15f, .37f), new(.29f, .29f), new(.37f, .15f),
        new(.4f, 0), new(.37f, -.15f), new(.29f, -.29f), new(.15f, -.37f),
        new(0, -.4f), new(-.15f, -.37f), new(-.29f, -.29f), new(-.37f, -.15f),
        new(-.4f, 0), new(-.37f, .15f), new(-.29f, .29f), new(-.15f, .37f)
    ];

    /// <summary>Apply the Bokeh depth-of-field kernel in linear HDR.</summary>
    public static RenderColor Bokeh(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardBokehSettings settings, CancellationToken cancellationToken = default)
    {
        RequireHdr(colors, cooker, input);
        ArgumentNullException.ThrowIfNull(settings);
        if (!float.IsFinite(settings.Focus) || settings.Focus <= 0 ||
            !float.IsFinite(settings.Aperture) || settings.Aperture < 0 ||
            !float.IsFinite(settings.MaxBlur) || settings.MaxBlur is < 0 or > 1)
            throw new RenderContractException("FORWARD_BOKEH_SETTINGS");

        var shader = new RenderShaderBuilder();
        var g = shader.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var depth = g.Min(g.SampleDepth(shader.Depth("sceneDepth", colors.SceneDepth), uv), g.Constant(.999999f));
        var view = RenderViewShader.Reconstruct(g, uv, depth);
        var blur = g.Clamp(g.Scale(g.Subtract(g.Constant(settings.Focus), view.ViewDepth), g.Constant(settings.Aperture)),
            g.Constant(-settings.MaxBlur), g.Constant(settings.MaxBlur));
        var texel = RenderViewShader.TexelSize(g);
        var aspectCorrect = g.Vector2(g.Constant(1f), g.Divide(g.Component(texel, 1), g.Component(texel, 0)));
        var radius = g.Scale(aspectCorrect, blur);
        var source = shader.Color("source", input);
        var lod = g.Constant(0f);
        var sum = g.Sample(source, uv, lod);
        foreach (var (distance, first, stride) in new[] { (1f, 0, 1), (.9f, 1, 2), (.7f, 0, 2), (.4f, 0, 2) })
        {
            for (int i = first; i < BokehRing.Length; i += stride)
            {
                var at = g.Add(uv, g.Multiply(radius, g.Constant(BokehRing[i] * distance)));
                sum = g.Add(sum, g.Sample(source, at, lod));
            }
        }
        var output = g.Compose(g.Rgb(g.Scale(sum, g.Constant(1f / 41f))), g.Constant(1f));
        return Add(colors, cooker, id, input, shader.Build("forwardBokeh", output), cancellationToken);
    }

    /// <summary>Gather HDR color along camera and rigid-object motion where previous coordinates are valid.</summary>
    public static RenderColor MotionBlur(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardMotionBlurSettings? settings = null, CancellationToken cancellationToken = default)
    {
        RequireHdr(colors, cooker, input);
        settings ??= new();
        if (!float.IsFinite(settings.Strength) || settings.Strength is < 0 or > 1 || settings.Samples is < 2 or > 32)
            throw new RenderContractException("FORWARD_MOTION_BLUR_SETTINGS");

        var shader = new RenderShaderBuilder();
        var g = shader.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var motion = RenderMotionShader.Sample(g, shader.Motion("motion", colors.SceneMotion), uv);
        var direction = g.Select(motion.Valid, motion.Delta, g.Constant(Vector2.Zero));
        var source = shader.Color("source", input);
        var lod = g.Constant(0f);
        var current = g.Sample(source, uv, lod);
        var sum = current;
        for (int i = 1; i < settings.Samples; i++)
        {
            var sampleUv = g.Add(uv, g.Scale(direction, g.Constant(settings.Strength * i / (settings.Samples - 1))));
            sum = g.Add(sum, g.Sample(source, sampleUv, lod));
        }
        var blurred = ReplaceRgb(g, current, g.Rgb(g.Scale(sum, g.Constant(1f / settings.Samples))));
        var output = g.Select(motion.Valid, blurred, g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor));
        return Add(colors, cooker, id, input, shader.Build("forwardMotionBlur", output), cancellationToken);
    }

    internal static ShaderExpr<ShaderFloat4> ReplaceRgb(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> original,
        ShaderExpr<ShaderFloat3> rgb)
    {
        const string function = "forwardPostReplaceRgb";
        graph.EnsureNative(new(function, ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("original", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "float4(rgb, original.a)", [ShaderStage.Compute], []));
        return graph.Call<ShaderFloat4>(function, null, ShaderValue.From(original), ShaderValue.From(rgb));
    }

    internal static void RequireHdr(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, RenderColor input)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        if (input.Owner != colors || input.ColorSpace != ShaderSemantic.LinearColor ||
            input.OutputEncoding != ColorOutputEncoding.SceneLinear)
            throw new RenderContractException("FORWARD_POST_HDR_INPUT");
    }

    internal static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, RenderShaderDefinition shader, CancellationToken cancellationToken)
        => colors.Shader(id, input, cooker.Cook(shader.Program, RenderShaderKind.Color, cancellationToken).Package,
            shader.Uniforms, samples: shader.Samples);
}

public sealed partial class RenderAuthoringComposer
{
    /// <summary>Append Bokeh depth of field before tone mapping.</summary>
    public RenderColor Bokeh(string id, RenderColor input, ForwardBokehSettings settings)
        => ForwardLensEffects.Bokeh(Resources, cooker, id, input, settings, cancellation);

    /// <summary>Append motion blur after the optional TAA resolve, before tone mapping.</summary>
    public RenderColor MotionBlur(string id, RenderColor input, ForwardMotionBlurSettings? settings = null)
        => ForwardLensEffects.MotionBlur(Resources, cooker, id, input, settings, cancellation);
}
