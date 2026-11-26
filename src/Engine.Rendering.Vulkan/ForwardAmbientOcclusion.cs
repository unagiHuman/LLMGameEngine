using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum ForwardAmbientOcclusionMethod { Ssao, Gtao }

/// <summary>Radius and bias in world units. Strength scales the whole-color modulation.</summary>
public sealed record ForwardAmbientOcclusionSettings(float Radius = .6f, float Strength = 1f, int Samples = 16,
    bool Blur = true, bool HalfResolution = true, bool VisibilityOnly = false, float Bias = .015f,
    ForwardAmbientOcclusionMethod Method = ForwardAmbientOcclusionMethod.Ssao);

/// <summary>Forward SSAO built from the public scene guide and color pass APIs.</summary>
public static class ForwardAmbientOcclusion
{
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardAmbientOcclusionSettings? settings = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        settings ??= new();
        if (settings.Method == ForwardAmbientOcclusionMethod.Gtao)
            throw new RenderContractException("FORWARD_GTAO_UNSUPPORTED", "Choose Ssao or supply a custom post pass.");
        if (settings.Method != ForwardAmbientOcclusionMethod.Ssao)
            throw new RenderContractException("FORWARD_AO_METHOD_UNSUPPORTED");
        if (!float.IsFinite(settings.Radius) || settings.Radius <= 0f ||
            !float.IsFinite(settings.Bias) || settings.Bias < 0f || settings.Bias >= settings.Radius ||
            !float.IsFinite(settings.Strength) || settings.Strength is < 0f or > 1f)
            throw new RenderContractException("FORWARD_AO_SETTINGS");
        if (settings.Samples is < 8 or > ScreenSpaceAmbientOcclusion.MaximumSamples)
            throw new RenderContractException("SCREEN_AO_SAMPLES");
        if (input.Owner != colors || input.ColorSpace != ShaderSemantic.LinearColor ||
            input.OutputEncoding != ColorOutputEncoding.SceneLinear)
            throw new RenderContractException("FORWARD_AO_COLOR_INPUT");

        string rawId = id + "-visibility";
        var raw = colors.StorageBuffer(rawId, settings.HalfResolution ? RenderBufferExtent.RenderLevel(1) : RenderBufferExtent.Render);
        var occlusion = new RenderShaderBuilder(RenderShaderKind.Compute);
        var g = occlusion.Graph;
        var visibility = ScreenSpaceAmbientOcclusion.Visibility(g, occlusion.Depth("depth", colors.SceneDepth),
            occlusion.Normal("normal", colors.SceneNormal), g.Constant(settings.Radius), g.Constant(settings.Bias), settings.Samples);
        var estimate = occlusion.Build("forwardSsaoVisibility", g.Vector4(visibility, visibility, visibility, g.Constant(1f)));
        colors.Compute(rawId, cooker.Cook(estimate.Program, RenderShaderKind.Compute, cancellationToken).Package, raw,
            estimate.Uniforms, estimate.Samples);

        var combine = new RenderShaderBuilder();
        g = combine.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var source = combine.Buffer("visibility", raw, TextureFilter.Linear);
        visibility = g.Component(g.Sample(source, uv, g.Constant(0f)), 0);
        if (settings.Blur)
        {
            var texel = g.Scale(RenderViewShader.TexelSize(g), g.Constant(settings.HalfResolution ? 2f : 1f));
            foreach (var offset in new Vector2[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
            {
                var neighbor = g.Add(uv, g.Multiply(texel, g.Constant(offset)));
                visibility = g.Add(visibility, g.Component(g.Sample(source, neighbor, g.Constant(0f)), 0));
            }
            visibility = g.Scale(visibility, g.Constant(.2f));
        }
        var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        if (settings.VisibilityOnly) color = g.Constant(Vector4.One, ShaderSemantic.LinearColor);
        var composite = combine.Build("forwardSsaoComposite",
            ScreenSpaceAmbientOcclusion.Apply(g, color, visibility, g.Constant(settings.VisibilityOnly ? 1f : settings.Strength)));
        return colors.Shader(id, input, cooker.Cook(composite.Program, RenderShaderKind.Color, cancellationToken).Package,
            composite.Uniforms, samples: composite.Samples);
    }
}

public sealed partial class RenderAuthoringComposer
{
    /// <summary>Append whole-color Forward SSAO or its visibility preview before tone mapping.</summary>
    public RenderColor AmbientOcclusion(string id, RenderColor input, ForwardAmbientOcclusionSettings? settings = null)
        => ForwardAmbientOcclusion.Add(Resources, cooker, id, input, settings, cancellation);
}
