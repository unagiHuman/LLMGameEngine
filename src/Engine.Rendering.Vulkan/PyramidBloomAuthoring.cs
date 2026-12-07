using System.Numerics;
using Engine.Rendering;
using static Engine.Rendering.PyramidBloomPassIds;

namespace Engine.Rendering.Vulkan;

/// <summary>Five successively reduced Gaussian scales with a soft luminance cutoff and additive HDR composite.</summary>
public static class PyramidBloomAuthoring
{
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, float threshold, float strength, float radius)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        if (input.Owner != colors || input.OutputEncoding != ColorOutputEncoding.SceneLinear || input.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("PYRAMID_BLOOM_INPUT", "Use an owned scene-linear HDR color input.");
        if (!float.IsFinite(threshold) || threshold is < 0 or > 65504 || !float.IsFinite(strength) ||
            strength is < 0 or > 48 || !float.IsFinite(radius) || radius is < 0 or > 1)
            throw new RenderContractException("PYRAMID_BLOOM_VALUES", "Use finite threshold [0, 65504], strength [0, 48], and radius [0, 1].");

        var source = colors.StorageBuffer(Prefilter(id), RenderBufferExtent.RenderLevel(1), lifetime: RenderResourceLifetime.FrameTransient);
        var prefilter = new RenderShaderBuilder(RenderShaderKind.Compute);
        var g = prefilter.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var color = g.Sample(prefilter.Color("hdr", input, TextureFilter.Linear), uv, g.Constant(0f));
        var cutoff = prefilter.Uniform("threshold", threshold).Expression;
        g.EnsureNative(new("pyramidBloomBright", ShaderValueType.Float4, ShaderSemantic.None,
            [new("hdr", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("cutoff", ShaderValueType.Float)],
            "float4(hdr.rgb * smoothstep(cutoff, cutoff + 0.01, dot(hdr.rgb, float3(0.2126, 0.7152, 0.0722))), 0.0)",
            [ShaderStage.Compute], ["float32"]));
        Dispatch(Prefilter(id), source, prefilter.Build("pyramidBloomExtract",
            g.Call<ShaderFloat4>("pyramidBloomBright", null, ShaderValue.From(color), ShaderValue.From(cutoff))));

        var levels = new RenderStorageBuffer[Levels];
        for (int level = 1; level <= Levels; level++)
        {
            var extent = RenderBufferExtent.RenderLevel(level);
            string horizontalId = PyramidBloomPassIds.Blur(id, level, horizontal: true);
            string verticalId = PyramidBloomPassIds.Blur(id, level, horizontal: false);
            var horizontal = colors.StorageBuffer(horizontalId, extent, lifetime: RenderResourceLifetime.FrameTransient);
            var vertical = colors.StorageBuffer(verticalId, extent, lifetime: RenderResourceLifetime.FrameTransient);
            Dispatch(horizontalId, horizontal, Blur(source, level, horizontal: true));
            Dispatch(verticalId, vertical, Blur(horizontal, level, horizontal: false));
            levels[level - 1] = source = vertical;
        }

        var compose = new RenderShaderBuilder();
        g = compose.Graph;
        uv = g.Input<ShaderFloat2>("uv");
        var weights = compose.Uniform("radius", radius).Expression;
        var intensity = compose.Uniform("strength", strength).Expression;
        var halo = g.Constant(Vector4.Zero);
        for (int i = 0; i < levels.Length; i++)
        {
            var sample = g.Sample(compose.Buffer("bloomScale" + i, levels[i], TextureFilter.Linear), uv, g.Constant(0f));
            var weight = g.Lerp(g.Constant((5 - i) * .2f), g.Constant((i + 1) * .2f), weights);
            halo = g.Add(halo, g.Scale(sample, weight));
        }
        var scene = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var output = compose.Build("pyramidBloomComposite", g.Add(scene, g.Scale(halo, intensity)));
        return colors.Shader(Composite(id), input, cooker.Cook(output.Program, RenderShaderKind.Color).Package,
            output.Uniforms, samples: output.Samples);

        void Dispatch(string pass, RenderStorageBuffer destination, RenderShaderDefinition shader)
            => colors.Compute(pass, cooker.Cook(shader.Program, RenderShaderKind.Compute).Package,
                destination, shader.Uniforms, shader.Samples);
    }

    private static RenderShaderDefinition Blur(RenderStorageBuffer source, int level, bool horizontal)
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
        var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var sampler = shader.Buffer("bloomInput", source, TextureFilter.Linear);
        var direction = graph.Constant(horizontal ? Vector2.UnitX : Vector2.UnitY);
        int renderScale = 1 << level;
        graph.EnsureNative(new("pyramidBloomTexel", ShaderValueType.Float2, ShaderSemantic.None,
            [new("direction", ShaderValueType.Float2), new("fullTexel", ShaderValueType.Float2), new("scale", ShaderValueType.Float)],
            "direction / ceil(floor(1.0 / fullTexel + 0.5) / scale)", [ShaderStage.Compute], ["float32"]));
        var texel = graph.Call<ShaderFloat2>("pyramidBloomTexel", null, ShaderValue.From(direction),
            ShaderValue.From(RenderViewShader.TexelSize(graph)), ShaderValue.From(graph.Constant((float)renderScale)));
        // The finest scale keeps a six-texel support, and each coarser
        // Gaussian adds four texels. About three sigma fit in each support.
        int taps = 4 * level + 2;
        float sigma = taps / 3f;
        var weights = Enumerable.Range(0, taps).Select(i => (float)Math.Exp(-.5 * i * i / (sigma * sigma))).ToArray();
        float sum = weights[0] + 2 * weights.Skip(1).Sum();
        var result = graph.Scale(graph.Sample(sampler, uv, graph.Constant(0f)), graph.Constant(weights[0] / sum));
        // Linear sampling combines adjacent Gaussian weights on each side of the center.
        for (int i = 1; i < taps; i += 2)
        {
            float next = i + 1 < taps ? weights[i + 1] : 0;
            float pair = weights[i] + next;
            float centroid = i + next / pair;
            var offset = graph.Scale(texel, graph.Constant(centroid));
            var a = graph.Sample(sampler, graph.Add(uv, offset), graph.Constant(0f));
            var b = graph.Sample(sampler, graph.Subtract(uv, offset), graph.Constant(0f));
            result = graph.Add(result, graph.Scale(graph.Add(a, b), graph.Constant(pair / sum)));
        }
        return shader.Build("pyramidBloomBlur", result);
    }
}
