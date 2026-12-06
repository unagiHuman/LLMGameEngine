using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum ForwardAmbientOcclusionMethod { Ssao, Gtao }

public enum ForwardAmbientOcclusionNormalSource { SceneGuide, DepthReconstruction }

/// <summary>Radius and bias in world units. Strength scales the whole-color modulation.</summary>
public sealed record ForwardAmbientOcclusionSettings(float Radius = .6f, float Strength = 1f, int Samples = 16,
    bool Blur = true, bool HalfResolution = true, bool VisibilityOnly = false, float Bias = .015f,
    ForwardAmbientOcclusionMethod Method = ForwardAmbientOcclusionMethod.Ssao)
{
    /// <summary>When omitted, Add uses SceneGuide and SkeletonPostSettings uses DepthReconstruction.</summary>
    public ForwardAmbientOcclusionNormalSource? NormalSource { get; init; }
}

/// <summary>Forward SSAO built from the public depth, scene guide and color pass APIs.</summary>
public static class ForwardAmbientOcclusion
{
    internal const string VisibilityEntryPoint = "forwardSsaoVisibility";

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
        var normalSource = settings.NormalSource ?? ForwardAmbientOcclusionNormalSource.SceneGuide;
        if (normalSource is not (ForwardAmbientOcclusionNormalSource.SceneGuide or ForwardAmbientOcclusionNormalSource.DepthReconstruction))
            throw new RenderContractException("FORWARD_AO_SETTINGS", "Choose SceneGuide or DepthReconstruction for NormalSource.");
        bool reconstructNormal = normalSource == ForwardAmbientOcclusionNormalSource.DepthReconstruction;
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
        var depth = occlusion.Depth("depth", colors.SceneDepth);
        var normal = reconstructNormal ? null : occlusion.Normal("normal", colors.SceneNormal);
        var visibility = EstimateVisibility(g, depth, normal, settings);
        var estimate = occlusion.Build(VisibilityEntryPoint, visibility);
        colors.Compute(rawId, cooker.Cook(estimate.Program, RenderShaderKind.Compute, cancellationToken).Package, raw,
            estimate.Uniforms, estimate.Samples);

        var combine = new RenderShaderBuilder();
        g = combine.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var resolved = reconstructNormal
            ? ResolveDepthVisibility(g, uv, combine.Depth("depth", colors.SceneDepth),
                combine.Buffer("visibility", raw, TextureFilter.Nearest), settings)
            : ResolveGuideVisibility(g, uv, combine.Buffer("visibility", raw, TextureFilter.Linear), settings);
        var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        if (settings.VisibilityOnly) color = g.Constant(Vector4.One, ShaderSemantic.LinearColor);
        var composite = combine.Build("forwardSsaoComposite",
            ScreenSpaceAmbientOcclusion.Apply(g, color, resolved, g.Constant(settings.VisibilityOnly ? 1f : settings.Strength)));
        return colors.Shader(id, input, cooker.Cook(composite.Program, RenderShaderKind.Color, cancellationToken).Package,
            composite.Uniforms, samples: composite.Samples);
    }

    private static ShaderExpr<ShaderFloat4> EstimateVisibility(ShaderGraphBuilder g, ShaderSampled2D depth,
        ShaderSampled2D? normal, ForwardAmbientOcclusionSettings settings)
    {
        ScreenSpaceShaderFunctions.Register(g);
        // Depth reconstruction limits donors in world space. SceneGuide retains its radius-scaled depth interval.
        string depthHit = normal is null
            ? "valid && gap>bias && dot(n,q-p)>bias ? saturate(1.0-length(q-p)/radius) : 0.0"
            : "valid && gap > radius*(5.0/6.0) && gap*(3.0/25.0) < radius && dot(n,q-p)>bias ? 1.0 : 0.0";
        g.EnsureNative(new("forwardAoDepthHit", ShaderValueType.Float, ShaderSemantic.None,
            [new("valid", ShaderValueType.Bool), new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("q", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("gap", ShaderValueType.Float), new("radius", ShaderValueType.Float), new("bias", ShaderValueType.Float)],
            depthHit,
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
        var n = normal is { } guide ? g.SampleNormal(guide, uv) : ReconstructNormal(g, depth, uv, center);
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
        var visibility = g.Subtract(g.Constant(1f), g.Scale(sum, g.Constant(1f / settings.Samples)));
        if (normal is not null)
            return g.Vector4(visibility, visibility, visibility, g.Constant(1f));
        // Store the source depth beside visibility so the full-resolution resolve can reject cross-edge taps.
        return g.Vector4(visibility, g.Select(center.Valid, center.ViewDepth, g.Constant(0f)),
            g.Constant(0f), g.Constant(1f));
    }

    private static ShaderExpr<ShaderFloat3> ReconstructNormal(ShaderGraphBuilder g, ShaderSampled2D depth,
        ShaderExpr<ShaderFloat2> uv, ShaderViewSurface center)
    {
        g.EnsureNative(new("forwardAoTangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("lo", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("hi", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("z", ShaderValueType.Float), new("loZ", ShaderValueType.Float), new("hiZ", ShaderValueType.Float),
                new("loValid", ShaderValueType.Bool), new("hiValid", ShaderValueType.Bool)],
            "hiValid && (!loValid || abs(hiZ-z)<abs(loZ-z)) ? hi-p : loValid ? p-lo : float3(0,0,0)",
            [ShaderStage.Compute], ["float32"]) { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoTangent") });
        g.EnsureNative(new("forwardAoNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("x", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("y", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "cross(x,y)", [ShaderStage.Compute], ["float32"]) { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoNormal") });
        g.EnsureNative(new("forwardAoFaceCamera", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "dot(n,n)>1e-28 ? normalize(n)*(dot(n,ray)>0.0 ? -1.0 : 1.0) : -ray",
            [ShaderStage.Compute], ["float32"]) { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoFaceCamera") });

        var texel = RenderViewShader.TexelSize(g);
        var x = Tangent(Vector2.UnitX);
        var y = Tangent(Vector2.UnitY);
        var normal = g.Call<ShaderFloat3>("forwardAoNormal", null, ShaderValue.From(x), ShaderValue.From(y));
        return g.Call<ShaderFloat3>("forwardAoFaceCamera", null, ShaderValue.From(normal),
            ShaderValue.From(RenderViewShader.IncidentDirection(g, center.WorldPosition)));

        ShaderExpr<ShaderFloat3> Tangent(Vector2 axis)
        {
            var offset = g.Multiply(texel, g.Constant(axis));
            // Use the nearer depth slope on each axis. Clear-depth and offscreen neighbors are invalid.
            var lo = Neighbor(g.Subtract(uv, offset));
            var hi = Neighbor(g.Add(uv, offset));
            return g.Call<ShaderFloat3>("forwardAoTangent", null, ShaderValue.From(center.WorldPosition),
                ShaderValue.From(lo.WorldPosition), ShaderValue.From(hi.WorldPosition), ShaderValue.From(center.ViewDepth),
                ShaderValue.From(lo.ViewDepth), ShaderValue.From(hi.ViewDepth), ShaderValue.From(lo.Valid), ShaderValue.From(hi.Valid));
        }

        ShaderViewSurface Neighbor(ShaderExpr<ShaderFloat2> at) => RenderViewShader.Reconstruct(g, at, g.SampleDepth(depth, at));
    }

    private static ShaderExpr<ShaderFloat> ResolveGuideVisibility(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv,
        ShaderSampled2D source, ForwardAmbientOcclusionSettings settings)
    {
        var visibility = g.Component(g.Sample(source, uv, g.Constant(0f)), 0);
        if (!settings.Blur) return visibility;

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
        return g.Scale(visibility, g.Constant(1f / 16f));
    }

    private static ShaderExpr<ShaderFloat> ResolveDepthVisibility(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv,
        ShaderSampled2D depth, ShaderSampled2D source, ForwardAmbientOcclusionSettings settings)
    {
        g.EnsureNative(new("forwardAoResolveWeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("z", ShaderValueType.Float), new("tapZ", ShaderValueType.Float)],
            "tapZ>0.0 ? saturate(1.0-abs(tapZ-z)/max(0.01,0.015*z)) : 0.0",
            [ShaderStage.Compute], ["float32"]) { Source = new("<ForwardAmbientOcclusion>", Symbol: "forwardAoResolveWeight") });
        var center = RenderViewShader.Reconstruct(g, uv, g.SampleDepth(depth, uv));
        var extent = VisibilityExtent(g, settings.HalfResolution);
        var pixel = g.Multiply(uv, extent);
        var texelCenter = g.Add(g.Floor(pixel), g.Constant(new Vector2(.5f)));
        var sum = g.Constant(0f);
        var weights = g.Constant(0f);
        int radius = settings.Blur ? 1 : 0;
        for (int y = -radius; y <= radius; y++)
        for (int x = -radius; x <= radius; x++)
        {
            var at = g.Divide(g.Add(texelCenter, g.Constant(new Vector2(x, y))), extent);
            var sample = g.Sample(source, at, g.Constant(0f));
            var weight = g.Call<ShaderFloat>("forwardAoResolveWeight", null, ShaderValue.From(center.ViewDepth),
                ShaderValue.From(g.Component(sample, 1)));
            weight = g.Scale(weight, g.Constant((2 - Math.Abs(x)) * (2 - Math.Abs(y))));
            sum = g.Add(sum, g.Scale(g.Component(sample, 0), weight));
            weights = g.Add(weights, weight);
        }
        var epsilon = g.Constant(.00001f);
        return g.Select(g.And(center.Valid, g.Less(epsilon, weights)), g.Divide(sum, g.Max(weights, epsilon)), g.Constant(1f));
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
