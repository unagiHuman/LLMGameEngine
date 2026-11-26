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
        var visibility = EstimateVisibility(g, occlusion.Depth("depth", colors.SceneDepth),
            occlusion.Normal("normal", colors.SceneNormal), settings);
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
            var texel = g.Divide(g.Constant(Vector2.One), VisibilityExtent(g, settings.HalfResolution));
            // The 3x3 tent combines all four kernel rotations with equal weight.
            visibility = g.Scale(visibility, g.Constant(4f));
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                var neighbor = g.Add(uv, g.Multiply(texel, g.Constant(new Vector2(x, y))));
                var tap = g.Component(g.Sample(source, neighbor, g.Constant(0f)), 0);
                visibility = g.Add(visibility, g.Scale(tap, g.Constant(x == 0 || y == 0 ? 2f : 1f)));
            }
            visibility = g.Scale(visibility, g.Constant(1f / 16f));
        }
        var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        if (settings.VisibilityOnly) color = g.Constant(Vector4.One, ShaderSemantic.LinearColor);
        var composite = combine.Build("forwardSsaoComposite",
            ScreenSpaceAmbientOcclusion.Apply(g, color, visibility, g.Constant(settings.VisibilityOnly ? 1f : settings.Strength)));
        return colors.Shader(id, input, cooker.Cook(composite.Program, RenderShaderKind.Color, cancellationToken).Package,
            composite.Uniforms, samples: composite.Samples);
    }

    private static ShaderExpr<ShaderFloat> EstimateVisibility(ShaderGraphBuilder g, ShaderSampled2D depth,
        ShaderSampled2D normal, ForwardAmbientOcclusionSettings settings)
    {
        ScreenSpaceShaderFunctions.Register(g);
        // Three.js r187's linear depth interval is about .5–5 world units for the
        // .6 radius and 100-unit comparison frustum. Scale with the sampling radius
        // so changing the camera's far plane does not change the effect.
        g.EnsureNative(new("forwardAoDepthHit", ShaderValueType.Float, ShaderSemantic.None,
            [new("valid", ShaderValueType.Bool), new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("q", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("gap", ShaderValueType.Float), new("radius", ShaderValueType.Float), new("bias", ShaderValueType.Float)],
            "valid && gap > radius*(5.0/6.0) && gap*(3.0/25.0) < radius && dot(n,q-p)>bias ? 1.0 : 0.0",
            [ShaderStage.Compute], ["float32"]) { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoDepthHit") });
        g.EnsureNative(new("forwardAoPixelParity", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2)],
            "frac(floor(uv*extent)*0.5)*2.0", [ShaderStage.Compute], ["float32"])
            { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoPixelParity") });
        g.EnsureNative(new("forwardAoRotateKernel", ShaderValueType.Float3, ShaderSemantic.None,
            [new("k", ShaderValueType.Float3), new("parity", ShaderValueType.Float2)],
            "float3(lerp(k.xy,float2(-k.y,k.x),parity.x)*(1.0-2.0*parity.y),k.z)",
            [ShaderStage.Compute], ["float32"]) { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoRotateKernel") });

        var outputUv = g.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None);
        var parity = g.Call<ShaderFloat2>("forwardAoPixelParity", null, ShaderValue.From(outputUv),
            ShaderValue.From(VisibilityExtent(g, settings.HalfResolution)));
        var uv = RenderViewShader.TexelUv(g, outputUv);
        var center = RenderViewShader.Reconstruct(g, uv, g.SampleDepth(depth, uv));
        var n = g.SampleNormal(normal, uv);
        var radius = g.Constant(settings.Radius);
        var bias = g.Constant(settings.Bias);
        var sum = g.Constant(0f);
        for (int i = 0; i < settings.Samples; i++)
        {
            // Concentrate samples near the receiver. Vary elevation independently
            // of probe distance and keep the kernel stable between frames.
            float elevation = (i + .5f) * .61803398875f;
            float z = elevation - MathF.Floor(elevation);
            float angle = i * 2.39996323f;
            float radial = MathF.Sqrt(1f - z * z);
            var kernel = g.Call<ShaderFloat3>("forwardAoRotateKernel", null,
                ShaderValue.From(g.Constant(new Vector3(radial * MathF.Cos(angle), radial * MathF.Sin(angle), z))),
                ShaderValue.From(parity));
            float t = (float)i / settings.Samples;
            var direction = g.Call<ShaderFloat3>("screenHemisphere", null, ShaderValue.From(n), ShaderValue.From(kernel));
            var distance = g.Scale(radius, g.Constant(.1f + .9f * t * t));
            var probe = RenderViewShader.ProjectWithDepth(g, ScreenSpaceShaderFunctions.Shift(g, center.WorldPosition, direction, distance));
            var donorUv = RenderViewShader.TexelUv(g, probe.Uv);
            var donor = RenderViewShader.Reconstruct(g, donorUv, g.SampleDepth(depth, donorUv));
            var valid = g.And(center.Valid, g.And(probe.Valid, donor.Valid));
            var gap = g.Subtract(probe.ViewDepth, donor.ViewDepth);
            var hit = g.Call<ShaderFloat>("forwardAoDepthHit", null, ShaderValue.From(valid),
                ShaderValue.From(center.WorldPosition), ShaderValue.From(donor.WorldPosition), ShaderValue.From(n),
                ShaderValue.From(gap), ShaderValue.From(radius), ShaderValue.From(bias));
            sum = g.Add(sum, hit);
        }
        return g.Subtract(g.Constant(1f), g.Scale(sum, g.Constant(1f / settings.Samples)));
    }

    private static ShaderExpr<ShaderFloat2> VisibilityExtent(ShaderGraphBuilder g, bool halfResolution)
    {
        g.EnsureNative(new("forwardAoExtent", ShaderValueType.Float2, ShaderSemantic.None,
            [new("texel", ShaderValueType.Float2), new("scale", ShaderValueType.Float)],
            "ceil(round(1.0/texel)/scale)", [ShaderStage.Compute], ["float32"])
            { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoExtent") });
        return g.Call<ShaderFloat2>("forwardAoExtent", null, ShaderValue.From(RenderViewShader.TexelSize(g)),
            ShaderValue.From(g.Constant(halfResolution ? 2f : 1f)));
    }
}

public sealed partial class RenderAuthoringComposer
{
    /// <summary>Append whole-color Forward SSAO or its visibility preview before tone mapping.</summary>
    public RenderColor AmbientOcclusion(string id, RenderColor input, ForwardAmbientOcclusionSettings? settings = null)
        => ForwardAmbientOcclusion.Add(Resources, cooker, id, input, settings, cancellation);
}
