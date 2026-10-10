using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Bind one owned six-face first-hit distance capture. The existing Cube resource is shared by all contribution formulas in this graph.</summary>
public static class StaticProbeVisibility
{
    public static StaticProbeVisibilityBinding Bind(RenderShaderBuilder builder, StaticProbeVisibilityAsset visibility,
        StaticDiffuseProbe donor, string name = "probeVisibility")
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(visibility); ArgumentNullException.ThrowIfNull(donor);
        if (builder.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        StaticLocalProbeShader.Name(name); visibility.RequireProbe(donor);
        return new(builder.Graph, builder.Cube(name, visibility.DistanceCube), visibility);
    }

    public static StaticProbeVisibilityBinding Bind(RenderGBufferLightingBuilder builder, StaticProbeVisibilityAsset visibility,
        StaticDiffuseProbe donor, string name = "probeVisibility")
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(visibility); ArgumentNullException.ThrowIfNull(donor);
        StaticLocalProbeShader.Name(name); visibility.RequireProbe(donor);
        return new(builder.Graph, builder.Cube(name, visibility.DistanceCube), visibility);
    }
}

/// <summary>Static, bounded first-hit visibility from one Probe origin. This does not trace an arbitrary Scene ray or update captured geometry.</summary>
public sealed partial class StaticProbeVisibilityBinding
{
    private readonly ShaderGraphBuilder graph;
    private readonly ShaderSampledCube resource;
    private readonly StaticProbeVisibilityAsset asset;
    private readonly Dictionary<(int Position, int Bias), ShaderExpr<ShaderFloat>> factors = [];
    internal StaticProbeVisibilityBinding(ShaderGraphBuilder graph, ShaderSampledCube resource, StaticProbeVisibilityAsset asset)
    { this.graph = graph; this.resource = resource; this.asset = asset; }

    /// <summary>Finite [0,1] contribution. Bias is a nonnegative world distance along the selected cube face axis. Outside the near/far capture range contributes zero.</summary>
    public ShaderExpr<ShaderFloat> Factor(StaticProbeCoverageContext context, float axisBias = .02f)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context.Graph, graph) || !ReferenceEquals(context.WorldPosition.Builder, graph))
            throw new RenderContractException("PROBE_VISIBILITY_GRAPH_OWNER");
        if (!StringComparer.Ordinal.Equals(context.ProbeId, asset.Id) || !Exact(context.ProbePosition, asset.Position)
            || BitConverter.SingleToInt32Bits(context.InfluenceRadius) != BitConverter.SingleToInt32Bits(asset.InfluenceRadius))
            throw new RenderContractException("PROBE_VISIBILITY_CONTEXT");
        if (!float.IsFinite(axisBias) || axisBias < 0) throw new RenderContractException("PROBE_VISIBILITY_BIAS");
        var source = new ShaderSourceSpan("<StaticProbeVisibilityBinding.Factor>", Symbol: "StaticProbeVisibilityBinding.Factor");
        var key = (context.WorldPosition.NodeId, BitConverter.SingleToInt32Bits(axisBias));
        if (factors.TryGetValue(key, out var reused)) return reused;
        // Inspect the raw receiver bits before even the subtraction; invalid FP arithmetic is not a validation signal.
        var checkedPosition = graph.Divide(context.WorldPosition, graph.Constant(Vector3.One, ShaderSemantic.None, source), source);
        var delta = graph.Call<ShaderFloat3>(DeltaFunction(source), source, ShaderValue.From(checkedPosition),
            ShaderValue.From(graph.Constant(asset.Position, ShaderSemantic.WorldPosition, source)));
        // Record invalid receiver/delta inputs before abs, face projection or texture coordinates can erase a NaN.
        // The existing typed Divide sanitizes a bad operand to zero and retains the sticky GPU rejection state.
        delta = graph.Divide(delta, graph.Constant(Vector3.One, ShaderSemantic.None, source), source);
        Function("staticProbeVisibilityFaceUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(max(abs(d.x),max(abs(d.y),abs(d.z)))==0.0?float2(0):"
            + "(abs(d.x)>=abs(d.y)&&abs(d.x)>=abs(d.z)?(d.x>=0.0?float2(-d.z,-d.y):float2(d.z,-d.y))/abs(d.x):"
            + "(abs(d.y)>=abs(d.z)?(d.y>=0.0?float2(d.x,d.z):float2(d.x,-d.z))/abs(d.y):(d.z>=0.0?float2(d.x,-d.y):float2(-d.x,-d.y))/abs(d.z))))", source);
        var uv = graph.Call<ShaderFloat2>("staticProbeVisibilityFaceUv", source, ShaderValue.From(delta));
        Function("staticProbeVisibilityTexelCenter", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float)],
            "(2.0*(clamp(floor((uv*0.5+0.5)*size),float2(0),float2(size-1.0))+0.5)/size-1.0)", source);
        var center = graph.Call<ShaderFloat2>("staticProbeVisibilityTexelCenter", source, ShaderValue.From(uv), ShaderValue.From(graph.Constant((float)asset.CaptureSize, source)));
        Function("staticProbeVisibilityDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("uv", ShaderValueType.Float2)],
            "(abs(d.x)>=abs(d.y)&&abs(d.x)>=abs(d.z)?(d.x>=0.0?float3(1,-uv.y,-uv.x):float3(-1,-uv.y,uv.x)):"
            + "(abs(d.y)>=abs(d.z)?(d.y>=0.0?float3(uv.x,1,uv.y):float3(uv.x,-1,-uv.y)):(d.z>=0.0?float3(uv.x,-uv.y,1):float3(-uv.x,-uv.y,-1))))", source);
        var snapped = graph.Call<ShaderFloat3>("staticProbeVisibilityDirection", source, ShaderValue.From(delta), ShaderValue.From(center));
        var sample = graph.SampleCube(resource, snapped, graph.Constant(0f, source), source);
        Function("staticProbeVisibilityFactor", ShaderValueType.Float, ShaderSemantic.None,
            [new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("snapped", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("sample", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("nearPlane", ShaderValueType.Float), new("farPlane", ShaderValueType.Float), new("bias", ShaderValueType.Float)],
            "(all((asuint(d)&2139095040)!=2139095040)&&all((asuint(snapped)&2139095040)!=2139095040)&&all((asuint(sample)&2139095040)!=2139095040)"
            + "&&sample.x>=0.0&&(sample.y==0.0||sample.y==1.0)&&sample.z==0.0&&sample.w==1.0&&(sample.y==0.0?sample.x==0.0:sample.x>0.0)?"
            + "(max(abs(d.x),max(abs(d.y),abs(d.z)))<nearPlane||max(abs(d.x),max(abs(d.y),abs(d.z)))>=farPlane?0.0:"
            + "(sample.y==0.0?1.0:(max(abs(d.x),max(abs(d.y),abs(d.z)))<=sample.x*rsqrt(dot(snapped,snapped))+bias?1.0:0.0))):asfloat(2143289344))", source);
        var result = graph.Call<ShaderFloat>("staticProbeVisibilityFactor", source, ShaderValue.From(delta), ShaderValue.From(snapped), ShaderValue.From(sample),
            ShaderValue.From(graph.Constant(asset.NearPlane, source)), ShaderValue.From(graph.Constant(asset.FarPlane, source)), ShaderValue.From(graph.Constant(axisBias, source)));
        result = StaticProbeCoverage.RequireFactor(graph, result, source); factors.Add(key, result); return result;
    }

    private string DeltaFunction(ShaderSourceSpan source)
    {
        Function("staticProbeVisibilityDelta", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p-center", source);
        return "staticProbeVisibilityDelta";
    }
    private void Function(string name, ShaderValueType type, ShaderSemantic semantic, ShaderNativeParameter[] parameters, string expression, ShaderSourceSpan source)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, graph.UsesGBufferSurface ? [ShaderStage.Compute] : [ShaderStage.Fragment], []) { Source = source });
    private static bool Exact(Vector3 a, Vector3 b) => BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
        && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y) && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);
}
