using System.Numerics;

namespace Engine.Rendering;

/// <summary>What a full-resolution surface receives when none of its four reduced taps passes the
/// depth test. Identity (default) keeps the original contract: no transport. SameClassDepthBlend blends
/// the taps of the same Depth class (geometry or background) by inverse view-depth distance, so between
/// two taps of one column the result is linear in view depth. Geometry and background never mix; a
/// surface without any same-class tap still receives identity.</summary>
public enum VolumeTransportUnmatchedPolicy { Identity = 0, SameClassDepthBlend = 1 }

/// <summary>Explicit approximation. By default an unmatched full-resolution surface receives identity transport;
/// see <see cref="VolumeTransportUnmatchedPolicy"/>.</summary>
public sealed record VolumeTransportResolutionOptions
{
    public int DownsampleLevel { get; init; } = 2;
    public float RelativeDepthTolerance { get; init; } = .05f;
    /// <summary>Explicit named two-output Compute: evaluate S and T once on one typed graph.
    /// False retains the former two-dispatch recipe and its saved single-output products.</summary>
    public bool UseComputePair { get; init; }
    /// <summary>Reconstruction of a surface whose four taps all fail the depth test. Default Identity.</summary>
    public VolumeTransportUnmatchedPolicy Unmatched { get; init; }
    internal int? OwnedDownsampleLevel { get; init; }
    public void Validate()
    {
        if (DownsampleLevel is < 0 or > 3) throw new RenderContractException("VOLUME_RESOLUTION_LEVEL");
        if (!float.IsFinite(RelativeDepthTolerance) || RelativeDepthTolerance is < 0f or > 1f)
            throw new RenderContractException("VOLUME_RESOLUTION_DEPTH_TOLERANCE");
        if (!Enum.IsDefined(Unmatched)) throw new RenderContractException("VOLUME_RESOLUTION_UNMATCHED_POLICY");
    }
}
/// <summary>WeightSum is the strict depth-tested weight; under SameClassDepthBlend an unmatched surface reports its blend weight instead.</summary>
public sealed record VolumeTransportUpsampleResult(ShaderAtmosphereAerialResult Transport,
    ShaderExpr<ShaderFloat> WeightSum, ShaderExpr<ShaderBool> Valid);

/// <summary>Numeric RGB S/T packing and nearest-tap, same-class depth-aware reconstruction.</summary>
public static class VolumeTransportShader
{
    private static readonly ShaderSourceSpan Source = new("<VolumeTransportShader>");
    public static ShaderExpr<ShaderFloat4> ScatteringRecord(ShaderGraphBuilder g,
        ShaderExpr<ShaderFloat3> scattering, ShaderExpr<ShaderFloat> depth)
    {
        g.EnsureNative(new("volumeLowScatteringRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("s", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("z", ShaderValueType.Float)],
            "(all((asuint(s)&2139095040)!=2139095040)&&all(s>=0.0)&&(asuint(z)&2139095040)!=2139095040&&z>=0.0&&z<=1.0?float4(s,z):float4(asfloat(2143289344)))",
            [ShaderStage.Compute], ["float32"]) { Source = Source });
        return g.Call<ShaderFloat4>("volumeLowScatteringRecord", Source, ShaderValue.From(scattering), ShaderValue.From(depth));
    }
    public static ShaderExpr<ShaderFloat4> TransmissionRecord(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> transmission)
    {
        g.EnsureNative(new("volumeLowTransmissionRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3)],
            "(all((asuint(t)&2139095040)!=2139095040)&&all(t>=0.0)&&all(t<=1.0)?float4(t,1.0):float4(asfloat(2143289344)))",
            [ShaderStage.Compute], ["float32"]) { Source = Source });
        return g.Call<ShaderFloat4>("volumeLowTransmissionRecord", Source, ShaderValue.From(transmission));
    }
    public static VolumeTransportUpsampleResult Upsample(ShaderGraphBuilder g, ShaderSampled2D scatteringDepth,
        ShaderSampled2D transmission, ShaderExpr<ShaderFloat2> uv, ShaderExpr<ShaderFloat> currentDepth,
        VolumeTransportResolutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(g); ArgumentNullException.ThrowIfNull(options); options = RenderBuildConfiguration.ResolveVolumeTransportResolution(options);
        Native(g, "volumeLowExtent", ShaderValueType.Float2,
            [new("texel", ShaderValueType.Float2), new("scale", ShaderValueType.Float)],
            "(all((asuint(texel)&2139095040)!=2139095040)&&all(texel>0.0)?max(float2(1.0),ceil(round(1.0/texel)/scale)):float2(asfloat(2143289344)))");
        Native(g, "volumeLowTap", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "(clamp(floor(uv*extent-0.5)+offset,float2(0),extent-1.0)+0.5)/extent");
        Native(g, "volumeLowBilinear", ShaderValueType.Float,
            [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "lerp(1.0-frac(uv.x*extent.x-0.5),frac(uv.x*extent.x-0.5),offset.x)*lerp(1.0-frac(uv.y*extent.y-0.5),frac(uv.y*extent.y-0.5),offset.y)");
        Native(g, "volumeLowDepth", ShaderValueType.Float, [new("v", ShaderValueType.Float4)],
            "(all((asuint(v)&2139095040)!=2139095040)&&all(v.xyz>=0.0)&&v.w>=0.0&&v.w<=1.0?v.w:asfloat(2143289344))");
        Native(g, "volumeLowUnitRgb", ShaderValueType.Float3, [new("v", ShaderValueType.Float4)],
            "(all((asuint(v)&2139095040)!=2139095040)&&all(v.xyz>=0.0)&&all(v.xyz<=1.0)&&v.w==1.0?v.xyz:float3(asfloat(2143289344)))");
        Native(g, "volumeLowWeight", ShaderValueType.Float,
            [new("z", ShaderValueType.Float), new("tapZ", ShaderValueType.Float), new("viewZ", ShaderValueType.Float),
             new("tapViewZ", ShaderValueType.Float), new("tolerance", ShaderValueType.Float), new("bilinear", ShaderValueType.Float)],
            "(all((asuint(float4(z,tapZ,viewZ,tapViewZ))&2139095040)!=2139095040)&&z>=0.0&&z<=1.0&&tapZ>=0.0&&tapZ<=1.0?"
            + "((z==1.0)!=(tapZ==1.0)?0.0:(z==1.0||abs(viewZ-tapViewZ)<=tolerance*max(max(abs(viewZ),abs(tapViewZ)),0.01)?bilinear:0.0)):asfloat(2143289344))");
        bool blend = options.Unmatched == VolumeTransportUnmatchedPolicy.SameClassDepthBlend;
        // Same class and finite checks as volumeLowWeight; weight 1/(|dz| + 0.001*max(|viewZ|,0.01)).
        if (blend) Native(g, "volumeLowBlendWeight", ShaderValueType.Float,
            [new("z", ShaderValueType.Float), new("tapZ", ShaderValueType.Float), new("viewZ", ShaderValueType.Float),
             new("tapViewZ", ShaderValueType.Float)],
            "(all((asuint(float4(z,tapZ,viewZ,tapViewZ))&2139095040)!=2139095040)&&z>=0.0&&z<=1.0&&tapZ>=0.0&&tapZ<=1.0?"
            + "((z==1.0)!=(tapZ==1.0)?0.0:1.0/(abs(viewZ-tapViewZ)+0.001*max(abs(viewZ),0.01))):asfloat(2143289344))");
        var extent = g.Call<ShaderFloat2>("volumeLowExtent", Source,
            ShaderValue.From(RenderViewShader.TexelSize(g)), ShaderValue.From(g.Constant((float)(1 << options.DownsampleLevel))));
        var viewZ = RenderViewShader.Reconstruct(g, uv, currentDepth).ViewDepth;
        var sumS = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        var sumT = g.Constant(Vector3.Zero);
        var weightSum = g.Constant(0f);
        // Created only under SameClassDepthBlend so the Identity graph has no extra nodes.
        ShaderExpr<ShaderFloat3>? blendS = blend ? g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) : null;
        ShaderExpr<ShaderFloat3>? blendT = blend ? g.Constant(Vector3.Zero) : null;
        ShaderExpr<ShaderFloat>? blendSum = blend ? g.Constant(0f) : null;
        for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++)
        {
            var offset = g.Constant(new Vector2(x, y));
            var tapUv = g.Call<ShaderFloat2>("volumeLowTap", Source, ShaderValue.From(uv), ShaderValue.From(extent), ShaderValue.From(offset));
            var s = g.Sample(scatteringDepth, tapUv, g.Constant(0f));
            var t = g.Sample(transmission, tapUv, g.Constant(0f));
            var tapZ = g.Call<ShaderFloat>("volumeLowDepth", Source, ShaderValue.From(s));
            var tapViewZ = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, tapUv), tapZ).ViewDepth;
            var spatial = g.Call<ShaderFloat>("volumeLowBilinear", Source, ShaderValue.From(uv), ShaderValue.From(extent), ShaderValue.From(offset));
            var weight = g.Call<ShaderFloat>("volumeLowWeight", Source, ShaderValue.From(currentDepth), ShaderValue.From(tapZ),
                ShaderValue.From(viewZ), ShaderValue.From(tapViewZ), ShaderValue.From(g.Constant(options.RelativeDepthTolerance)), ShaderValue.From(spatial));
            // Keep the Identity-policy expression order unchanged (same generated shader).
            var tapS = VolumeFogShader.LinearRadiance(g, g.Rgb(s));
            sumS = g.Add(sumS, g.Scale(tapS, weight));
            var tapT = g.Call<ShaderFloat3>("volumeLowUnitRgb", Source, ShaderValue.From(t));
            sumT = g.Add(sumT, g.Scale(tapT, weight));
            weightSum = g.Add(weightSum, weight);
            if (blend)
            {
                var fallback = g.Call<ShaderFloat>("volumeLowBlendWeight", Source, ShaderValue.From(currentDepth), ShaderValue.From(tapZ),
                    ShaderValue.From(viewZ), ShaderValue.From(tapViewZ));
                blendS = g.Add(blendS!.Value, g.Scale(tapS, fallback));
                blendT = g.Add(blendT!.Value, g.Scale(tapT, fallback));
                blendSum = g.Add(blendSum!.Value, fallback);
            }
        }
        if (blend)
        {
            // Only a surface with no strict tap uses the blend; strict surfaces keep the Identity-policy result.
            var strict = g.Less(g.Constant(1e-8f), weightSum);
            sumS = g.Select(strict, sumS, blendS!.Value);
            sumT = g.Select(strict, sumT, blendT!.Value);
            weightSum = g.Select(strict, weightSum, blendSum!.Value);
        }
        var valid = g.Less(g.Constant(1e-8f), weightSum);
        var denominator = g.Max(weightSum, g.Constant(1e-8f));
        // Validated nonnegative weights and unit RGB taps form a convex combination. GPU reciprocal/FMA
        // rounding can put its transmission one ulp above one. Close that result to the physical interval,
        // after an explicit finite check so an invalid input NaN is still rejected rather than hidden.
        Native(g, "volumeLowNormalizedTransmission", ShaderValueType.Float3,
            [new("value", ShaderValueType.Float3), new("weight", ShaderValueType.Float)],
            "(all((asuint(value)&2139095040)!=2139095040)&&(asuint(weight)&2139095040)!=2139095040&&weight>=0.0?"
            + "(weight>1e-8?saturate(value):float3(1.0)):float3(asfloat(2143289344)))");
        var normalizedT = g.Call<ShaderFloat3>("volumeLowNormalizedTransmission", Source,
            ShaderValue.From(g.Scale(sumT, g.Divide(g.Constant(1f), denominator))), ShaderValue.From(weightSum));
        return new(new(g.Select(valid, g.Scale(sumS, g.Divide(g.Constant(1f), denominator)), g.Constant(Vector3.Zero, ShaderSemantic.LinearColor)),
            normalizedT), weightSum, valid);
    }
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType output,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, output, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
