using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A build-time donor contribution. These are typed Shader values, not a per-frame CPU visibility query.</summary>
public sealed record StaticProbeCoverageContext(ShaderGraphBuilder Graph, ShaderExpr<ShaderFloat3> WorldPosition,
    ShaderMaterialSurface Surface, string ProbeId, int ProbeIndex, Vector3 ProbePosition, float InfluenceRadius);

/// <summary>Declare a finite factor in [0,1] for one donor. It multiplies the existing sphere weight and its normalization weight.</summary>
public delegate ShaderExpr<ShaderFloat> StaticProbeCoverageBuilder(StaticProbeCoverageContext context);

/// <summary>Public author-controlled room masks. They describe influence regions; they do not trace visibility through Scene geometry.</summary>
public static class StaticProbeCoverage
{
    /// <summary>A world-aligned influence box. Feather is an inward linear fade in world units; zero includes the box boundary.</summary>
    public static ShaderExpr<ShaderFloat> Box(StaticProbeCoverageContext context, Vector3 minimum, Vector3 maximum, float feather = 0)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentNullException.ThrowIfNull(context.Graph);
        if (!Finite(minimum) || !Finite(maximum) || minimum.X >= maximum.X || minimum.Y >= maximum.Y || minimum.Z >= maximum.Z
            || !float.IsFinite(feather) || feather < 0) throw new RenderContractException("PROBE_COVERAGE_BOX");
        var graph = context.Graph; var source = new ShaderSourceSpan("<StaticProbeCoverage.Box>", Symbol: "StaticProbeCoverage.Box");
        Function(graph, "staticProbeBoxCoverage", [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            new("lower", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("upper", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("feather", ShaderValueType.Float)],
            "(all((asuint(p)&2139095040)!=2139095040)?(all(p>=lower)&&all(p<=upper)?(feather==0.0?1.0:saturate(min(min(min(p.x-lower.x,upper.x-p.x),min(p.y-lower.y,upper.y-p.y)),min(p.z-lower.z,upper.z-p.z))/feather)):0.0):asfloat(2143289344))", source);
        return graph.Call<ShaderFloat>("staticProbeBoxCoverage", source, ShaderValue.From(context.WorldPosition),
            ShaderValue.From(graph.Constant(minimum, ShaderSemantic.WorldPosition, source)), ShaderValue.From(graph.Constant(maximum, ShaderSemantic.WorldPosition, source)),
            ShaderValue.From(graph.Constant(feather, source)));
    }

    /// <summary>A room-side mask, dot(position, normalized inwardNormal) >= offset. A positive transition width blends across the plane in world units.</summary>
    public static ShaderExpr<ShaderFloat> HalfSpace(StaticProbeCoverageContext context, Vector3 inwardNormal, float offset, float transitionWidth = 0)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentNullException.ThrowIfNull(context.Graph);
        float length = inwardNormal.Length();
        if (!Finite(inwardNormal) || !float.IsFinite(length) || length <= .0001f || !float.IsFinite(offset)
            || !float.IsFinite(transitionWidth) || transitionWidth < 0) throw new RenderContractException("PROBE_COVERAGE_PLANE");
        var graph = context.Graph; var source = new ShaderSourceSpan("<StaticProbeCoverage.HalfSpace>", Symbol: "StaticProbeCoverage.HalfSpace");
        Function(graph, "staticProbePlaneCoverage", [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            new("normal", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("offset", ShaderValueType.Float), new("width", ShaderValueType.Float)],
            "(all((asuint(p)&2139095040)!=2139095040)&&(asuint(dot(p,normal)-offset)&2139095040)!=2139095040?(width==0.0?(dot(p,normal)>=offset?1.0:0.0):saturate((dot(p,normal)-offset)/width+0.5)):asfloat(2143289344))", source);
        return graph.Call<ShaderFloat>("staticProbePlaneCoverage", source, ShaderValue.From(context.WorldPosition),
            ShaderValue.From(graph.Constant(inwardNormal / length, ShaderSemantic.WorldDirection, source)), ShaderValue.From(graph.Constant(offset, source)),
            ShaderValue.From(graph.Constant(transitionWidth, source)));
    }

    internal static ShaderExpr<ShaderFloat> RequireFactor(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> factor, ShaderSourceSpan source)
    {
        Function(graph, "staticProbeCoverageFactor", [new("value", ShaderValueType.Float)],
            "((asuint(value)&2139095040)!=2139095040&&value>=0.0&&value<=1.0?value:asfloat(2143289344))", source);
        var checkedFactor = graph.Call<ShaderFloat>("staticProbeCoverageFactor", source, ShaderValue.From(factor));
        // The existing typed Divide records invalid operands in the Surface/Compute validation state.
        // Preserve that failure even if later zero weights or min/max arithmetic erase a NaN.
        return graph.Divide(checkedFactor, graph.Constant(1f, source), source);
    }
    private static void Function(ShaderGraphBuilder graph, string name, ShaderNativeParameter[] parameters, string expression, ShaderSourceSpan source)
        => graph.EnsureNative(new(name, ShaderValueType.Float, ShaderSemantic.None, parameters, expression,
            graph.UsesGBufferSurface ? [ShaderStage.Compute] : [ShaderStage.Fragment], []) { Source = source });
    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
