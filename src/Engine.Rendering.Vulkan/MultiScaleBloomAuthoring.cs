using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit additive appearance bloom. Radii are finite support in Render pixels, before output scaling.
/// Changing these immutable recipe constants requires a new candidate Cook.</summary>
public sealed record MultiScaleBloomOptions
{
    public float Threshold { get; init; } = 1;
    public float Intensity { get; init; } = .5f;
    public float NarrowRadiusPixels { get; init; } = 4;
    public float WideRadiusPixels { get; init; } = 48;
    public float WideFraction { get; init; } = .8f;
    public int DownsampleLevel { get; init; } = 3;
    /// <summary>Largest bright extraction level, 1 or 2. Default2 keeps the original 4x4 recipe.
    /// Level1 uses at most 2x2 samples and additional area-weighted reductions to reduce shader package size.</summary>
    public int MaximumPrefilterLevel { get; init; } = 2;
    public void Validate()
    {
        if (!float.IsFinite(Threshold) || Threshold is < 0 or > 65504
            || !float.IsFinite(Intensity) || Intensity is < 0 or > 8
            || !float.IsFinite(NarrowRadiusPixels) || NarrowRadiusPixels is < 0 or > 128
            || !float.IsFinite(WideRadiusPixels) || WideRadiusPixels is < 0 or > 128
            || NarrowRadiusPixels > WideRadiusPixels || !float.IsFinite(WideFraction) || WideFraction is < 0 or > 1
            || DownsampleLevel is < 0 or > 4 || MaximumPrefilterLevel is < 1 or > 2
            || WideRadiusPixels > 8 * (1 << DownsampleLevel))
            throw new RenderContractException("MULTISCALE_BLOOM_OPTIONS");
    }
}

public sealed class MultiScaleBloomComposition
{
    public RenderColor Color { get; }
    public RenderStorageBuffer BrightPrefilter { get; }
    /// <summary>Final low-resolution bright field after the optional area-weighted reduction stages.</summary>
    public RenderStorageBuffer Prefilter { get; }
    public IReadOnlyList<RenderStorageBuffer> ReductionLevels { get; }
    public RenderStorageBuffer NarrowHorizontal { get; }
    public RenderStorageBuffer WideHorizontal { get; }
    public RenderStorageBuffer Narrow { get; }
    public RenderStorageBuffer Wide { get; }
    public MultiScaleBloomOptions Options { get; }
    internal MultiScaleBloomComposition(RenderColor color, RenderStorageBuffer bright, RenderStorageBuffer prefilter,
        IEnumerable<RenderStorageBuffer> reductions, RenderStorageBuffer narrowHorizontal, RenderStorageBuffer wideHorizontal,
        RenderStorageBuffer narrow, RenderStorageBuffer wide, MultiScaleBloomOptions options)
    { Color = color; BrightPrefilter = bright; Prefilter = prefilter; ReductionLevels = Array.AsReadOnly(reductions.ToArray());
      NarrowHorizontal = narrowHorizontal; WideHorizontal = wideHorizontal; Narrow = narrow; Wide = wide; Options = options; }
}

/// <summary>Bright-before-average prefilter uses at most 4x4 full-source samples, then optional 2x2 area-weighted
/// reductions and separable horizontal/vertical nine-tap Gaussian ComputePairs before HDR composition.
/// Default level3: five declared passes, six RGBA32F FrameTransient buffers. Level4: six passes/seven buffers.
/// Lower levels: four passes/five buffers. Zero History; no backend special case or legacy builtin changes.
/// Explicit MaximumPrefilterLevel1 starts with 2x2 samples; level3 uses six passes/seven buffers,
/// level4 seven passes/eight buffers, with the same final bright average and Gaussian halo up to float rounding.
/// Source RGB must be finite and nonnegative through 65504; alpha must be in [0,1] and is preserved exactly.
/// Clamp borders preserve constant signals, including partial blocks at odd Render extents. This is an artistic
/// additive halo, not energy-conserving lens transport. A sharp source remains in the composed HDR image.</summary>
public static class MultiScaleBloomAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<MultiScaleBloomAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
    private static ShaderExpr<T> Call<T>(ShaderGraphBuilder graph, string name, params ShaderValue[] values) where T : struct
        => graph.Call<T>(name, Source, values);
    private static ShaderExpr<ShaderFloat4> Sum(ShaderGraphBuilder graph, List<ShaderExpr<ShaderFloat4>> values)
    {
        while (values.Count > 1)
        {
            var next = new List<ShaderExpr<ShaderFloat4>>();
            for (int i = 0; i < values.Count; i += 2)
                next.Add(i + 1 < values.Count ? graph.Add(values[i], values[i + 1], Source) : values[i]);
            values = next;
        }
        return values[0];
    }

    public static MultiScaleBloomComposition Build(RenderAuthoringComposer composer, string id, RenderColor input,
        MultiScaleBloomOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(input);
        options ??= new(); options.Validate(); RenderCompositionDeclaration.Id(id);
        if (id.Length > 32) throw new RenderContractException("MULTISCALE_BLOOM_ID");
        if (!ReferenceEquals(input.Owner, composer.Resources)) throw new RenderContractException("RENDER_RESOURCE_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("MULTISCALE_BLOOM_COLOR_SPACE");
        int initialLevel = Math.Min(options.MaximumPrefilterLevel, options.DownsampleLevel);
        var extent = RenderBufferExtent.RenderLevel(options.DownsampleLevel);
        var bright = composer.Resources.StorageBuffer(id + "-prefilter", RenderBufferExtent.RenderLevel(initialLevel), lifetime: RenderResourceLifetime.FrameTransient);
        composer.Compute(id + "-prefilter", bright, Prefilter(input, options));
        var prefilter = bright; var reductions = new List<RenderStorageBuffer>();
        for (int level = initialLevel + 1; level <= options.DownsampleLevel; level++)
        {
            var reduced = composer.Resources.StorageBuffer(id + "-reduced-" + level, RenderBufferExtent.RenderLevel(level), lifetime: RenderResourceLifetime.FrameTransient);
            composer.Compute(id + "-reduce-" + level, reduced, Reduce(prefilter, level)); prefilter = reduced; reductions.Add(reduced);
        }
        var narrowHorizontal = composer.Resources.StorageBuffer(id + "-narrow-h", extent, lifetime: RenderResourceLifetime.FrameTransient);
        var wideHorizontal = composer.Resources.StorageBuffer(id + "-wide-h", extent, lifetime: RenderResourceLifetime.FrameTransient);
        var narrow = composer.Resources.StorageBuffer(id + "-narrow", extent, lifetime: RenderResourceLifetime.FrameTransient);
        var wide = composer.Resources.StorageBuffer(id + "-wide", extent, lifetime: RenderResourceLifetime.FrameTransient);
        composer.ComputePair(id + "-horizontal", Blur(prefilter, prefilter, options, true), new("narrow", narrowHorizontal), new("wide", wideHorizontal));
        composer.ComputePair(id + "-vertical", Blur(narrowHorizontal, wideHorizontal, options, false), new("narrow", narrow), new("wide", wide));
        var color = composer.Color(id + "-compose", input, Compose(narrow, wide, options));
        return new(color, bright, prefilter, reductions, narrowHorizontal, wideHorizontal, narrow, wide, options);
    }

    private static RenderShaderDefinition Prefilter(RenderColor input, MultiScaleBloomOptions options)
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = builder.Graph;
        graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs();
        var uv = graph.Input<ShaderFloat2>("uv"); var texel = RenderViewShader.TexelSize(graph);
        var hdr = builder.Color("bloomHdr", input, TextureFilter.Nearest, TextureAddress.Clamp);
        int scale = 1 << Math.Min(options.MaximumPrefilterLevel, options.DownsampleLevel);
        Native(graph, "bloomRenderSize", ShaderValueType.Float2, ShaderSemantic.None,
            [new("texel", ShaderValueType.Float2)],
            "(" + Finite("texel") + "&&all(texel>0.0)&&all(texel<=1.0)?floor(1.0/texel+0.5):float2(" + Invalid + "))");
        Native(graph, "bloomBlockBase", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("scale", ShaderValueType.Float)],
            "floor(uv*ceil(size/scale))*scale");
        Native(graph, "bloomPixelUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("size", ShaderValueType.Float2)],
            "(clamp(origin+offset,float2(0.0),size-1.0)+0.5)/size");
        Native(graph, "bloomPixelInside", ShaderValueType.Bool, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("size", ShaderValueType.Float2)],
            "all(origin+offset<size)");
        Native(graph, "bloomBright", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("threshold", ShaderValueType.Float), new("inside", ShaderValueType.Bool)],
            "(" + Finite("value") + "&&all(value.rgb>=0.0)&&all(value.rgb<=65504.0)&&value.a>=0.0&&value.a<=1.0?"
            + "(inside?float4(value.rgb*(max(dot(value.rgb,float3(0.2126,0.7152,0.0722))-threshold,0.0)/max(dot(value.rgb,float3(0.2126,0.7152,0.0722)),0.000001)),0.0):float4(0.0)):float4(" + Invalid + "))");
        Native(graph, "bloomBlockAverage", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4), new("origin", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("scale", ShaderValueType.Float)],
            "float4(clamp(value.rgb/(min(scale,size.x-origin.x)*min(scale,size.y-origin.y)),0.0,65504.0),0.0)");
        var size = Call<ShaderFloat2>(graph, "bloomRenderSize", ShaderValue.From(texel));
        var s = graph.Constant((float)scale); var origin = Call<ShaderFloat2>(graph, "bloomBlockBase", ShaderValue.From(uv), ShaderValue.From(size), ShaderValue.From(s));
        var threshold = graph.Constant(options.Threshold); var values = new List<ShaderExpr<ShaderFloat4>>();
        for (int y = 0; y < scale; y++) for (int x = 0; x < scale; x++)
        {
            var offset = graph.Constant(new Vector2(x, y));
            var point = Call<ShaderFloat2>(graph, "bloomPixelUv", ShaderValue.From(origin), ShaderValue.From(offset), ShaderValue.From(size));
            var inside = Call<ShaderBool>(graph, "bloomPixelInside", ShaderValue.From(origin), ShaderValue.From(offset), ShaderValue.From(size));
            values.Add(Call<ShaderFloat4>(graph, "bloomBright", ShaderValue.From(graph.Sample(hdr, point, graph.Constant(0f))), ShaderValue.From(threshold), ShaderValue.From(inside)));
        }
        var result = Call<ShaderFloat4>(graph, "bloomBlockAverage", ShaderValue.From(Sum(graph, values)), ShaderValue.From(origin), ShaderValue.From(size), ShaderValue.From(s));
        return builder.Build("multiScaleBloomPrefilterMain", result);
    }

    private static RenderShaderDefinition Reduce(RenderStorageBuffer input, int level)
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = builder.Graph;
        graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs();
        var uv = graph.Input<ShaderFloat2>("uv"); var texel = RenderViewShader.TexelSize(graph);
        var hdr = builder.Buffer("bloomBrightLevel", input, TextureFilter.Nearest, TextureAddress.Clamp);
        Native(graph, "bloomReductionSize", ShaderValueType.Float2, ShaderSemantic.None,
            [new("texel", ShaderValueType.Float2)], "floor(1.0/texel+0.5)");
        Native(graph, "bloomReductionBase", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("scale", ShaderValueType.Float)], "floor(uv*ceil(size/scale))*2.0");
        Native(graph, "bloomReductionUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("scale", ShaderValueType.Float)], "(clamp(cell,float2(0.0),ceil(size/scale)-1.0)+0.5)/ceil(size/scale)");
        Native(graph, "bloomReductionArea", ShaderValueType.Float, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("scale", ShaderValueType.Float)],
            "max(0.0,min(scale,size.x-cell.x*scale))*max(0.0,min(scale,size.y-cell.y*scale))");
        Native(graph, "bloomReductionWeight", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4), new("area", ShaderValueType.Float)],
            "(" + Finite("value") + "&&all(value.rgb>=0.0)&&all(value.rgb<=65504.0)&&value.a==0.0?float4(value.rgb*area,0.0):float4(" + Invalid + "))");
        Native(graph, "bloomReductionAverage", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4), new("area", ShaderValueType.Float)], "float4(clamp(value.rgb/area,0.0,65504.0),0.0)");
        var size = Call<ShaderFloat2>(graph, "bloomReductionSize", ShaderValue.From(texel));
        var scale = graph.Constant((float)(1 << (level - 1))); var outputScale = graph.Constant((float)(1 << level));
        var origin = Call<ShaderFloat2>(graph, "bloomReductionBase", ShaderValue.From(uv), ShaderValue.From(size), ShaderValue.From(outputScale));
        var values = new List<ShaderExpr<ShaderFloat4>>();
        for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++)
        {
            var cell = graph.Add(origin, graph.Constant(new Vector2(x, y)));
            var point = Call<ShaderFloat2>(graph, "bloomReductionUv", ShaderValue.From(cell), ShaderValue.From(size), ShaderValue.From(scale));
            var area = Call<ShaderFloat>(graph, "bloomReductionArea", ShaderValue.From(cell), ShaderValue.From(size), ShaderValue.From(scale));
            values.Add(Call<ShaderFloat4>(graph, "bloomReductionWeight", ShaderValue.From(graph.Sample(hdr, point, graph.Constant(0f))), ShaderValue.From(area)));
        }
        var areaTotal = Call<ShaderFloat>(graph, "bloomReductionArea", ShaderValue.From(graph.Multiply(origin, graph.Constant(new Vector2(.5f)))), ShaderValue.From(size), ShaderValue.From(outputScale));
        return builder.Build("multiScaleBloomReduce" + level + "Main", Call<ShaderFloat4>(graph, "bloomReductionAverage", ShaderValue.From(Sum(graph, values)), ShaderValue.From(areaTotal)));
    }

    private static RenderShaderDefinition Blur(RenderStorageBuffer narrowInput, RenderStorageBuffer wideInput, MultiScaleBloomOptions options, bool horizontal)
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = builder.Graph;
        graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs();
        var uv = graph.Input<ShaderFloat2>("uv"); var texel = RenderViewShader.TexelSize(graph);
        var narrowSource = builder.Buffer("bloomNarrowInput", narrowInput, TextureFilter.Linear, TextureAddress.Clamp);
        var wideSource = ReferenceEquals(narrowInput, wideInput) ? narrowSource : builder.Buffer("bloomWideInput", wideInput, TextureFilter.Linear, TextureAddress.Clamp);
        Native(graph, "bloomBlurUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)], "saturate(uv+texel*offset)");
        Native(graph, "bloomBlurWeight", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4), new("weight", ShaderValueType.Float)],
            "(" + Finite("value") + "&&all(value.rgb>=0.0)&&all(value.rgb<=65504.0)&&value.a==0.0?float4(value.rgb*weight,0.0):float4(" + Invalid + "))");
        Native(graph, "bloomBlurBound", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4)], "float4(clamp(value.rgb,0.0,65504.0),0.0)");
        double[] weights = Enumerable.Range(-4, 9).Select(i => Math.Exp(-.5 * i * i / (1.65 * 1.65))).ToArray();
        double total = weights.Sum();
        ShaderExpr<ShaderFloat4> Field(ShaderSampled2D hdr, float radius)
        {
            var values = new List<ShaderExpr<ShaderFloat4>>();
            for (int tap = -4; tap <= 4; tap++)
            {
                var offset = graph.Constant(horizontal ? new Vector2(tap * radius / 4, 0) : new Vector2(0, tap * radius / 4));
                var point = Call<ShaderFloat2>(graph, "bloomBlurUv", ShaderValue.From(uv), ShaderValue.From(texel), ShaderValue.From(offset));
                var sample = graph.Sample(hdr, point, graph.Constant(0f));
                var weight = graph.Constant((float)(weights[tap + 4] / total));
                values.Add(Call<ShaderFloat4>(graph, "bloomBlurWeight", ShaderValue.From(sample), ShaderValue.From(weight)));
            }
            return Call<ShaderFloat4>(graph, "bloomBlurBound", ShaderValue.From(Sum(graph, values)));
        }
        return builder.BuildComputePair(horizontal ? "multiScaleBloomHorizontalMain" : "multiScaleBloomVerticalMain",
            new("narrow", Field(narrowSource, options.NarrowRadiusPixels)), new("wide", Field(wideSource, options.WideRadiusPixels)));
    }

    private static RenderShaderDefinition Compose(RenderStorageBuffer narrow, RenderStorageBuffer wide, MultiScaleBloomOptions options)
    {
        var builder = new RenderShaderBuilder(); var graph = builder.Graph;
        graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs();
        var uv = graph.Input<ShaderFloat2>("uv"); var incoming = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var a = graph.Sample(builder.Buffer("bloomNarrow", narrow, TextureFilter.Linear, TextureAddress.Clamp), uv, graph.Constant(0f));
        var b = graph.Sample(builder.Buffer("bloomWide", wide, TextureFilter.Linear, TextureAddress.Clamp), uv, graph.Constant(0f));
        Native(graph, "bloomComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("source", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("narrow", ShaderValueType.Float4), new("wide", ShaderValueType.Float4),
             new("intensity", ShaderValueType.Float), new("fraction", ShaderValueType.Float)],
            "(" + Finite("source") + "&&all(source.rgb>=0.0)&&all(source.rgb<=65504.0)&&source.a>=0.0&&source.a<=1.0&&"
            + Finite("narrow") + "&&" + Finite("wide") + "&&all(narrow.rgb>=0.0)&&all(wide.rgb>=0.0)&&narrow.a==0.0&&wide.a==0.0?"
            + "float4(source.rgb+intensity*((1.0-fraction)*narrow.rgb+fraction*wide.rgb),source.a):float4(" + Invalid + "))");
        return builder.Build("multiScaleBloomComposeMain", Call<ShaderFloat4>(graph, "bloomComposite", ShaderValue.From(incoming), ShaderValue.From(a),
            ShaderValue.From(b), ShaderValue.From(graph.Constant(options.Intensity)), ShaderValue.From(graph.Constant(options.WideFraction))));
    }
}
