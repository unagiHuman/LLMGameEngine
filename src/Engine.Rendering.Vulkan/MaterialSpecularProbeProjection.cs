using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Declared AABB exit only. Valid is one for an inclusive inside receiver and zero outside.
/// Position equals the receiver outside; inspect Valid before treating it as a reflection hit.</summary>
public sealed record StaticProbeReflectionProjection(ShaderExpr<ShaderFloat3> Position, ShaderExpr<ShaderFloat> Valid);

public static partial class MaterialSpecularProbe
{
    /// <summary>Expose the approximate box exit to authored visibility/coverage recipes. Requires declared box bounds.
    /// It does not intersect the real Scene, fetch a Probe, select a donor or apply a fallback.</summary>
    public static StaticProbeReflectionProjection ProjectedPosition(RenderShaderBuilder builder,
        ShaderMaterialSurface surface, StaticSpecularProbe probe)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        return ProjectedPosition(builder.Graph, surface, probe);
    }

    public static StaticProbeReflectionProjection ProjectedPosition(RenderGBufferLightingBuilder builder,
        ShaderMaterialSurface surface, StaticSpecularProbe probe)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return ProjectedPosition(builder.Graph, surface, probe);
    }

    private static StaticProbeReflectionProjection ProjectedPosition(ShaderGraphBuilder graph,
        ShaderMaterialSurface surface, StaticSpecularProbe probe)
    {
        ArgumentNullException.ThrowIfNull(surface); ArgumentNullException.ThrowIfNull(probe);
        var box = probe.ParallaxBox ?? throw new RenderContractException("PROBE_PARALLAX_BOX_REQUIRED");
        var source = new ShaderSourceSpan("<MaterialSpecularProbe.ProjectedPosition>", Symbol: "MaterialSpecularProbe.ProjectedPosition");
        var position = graph.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition, source);
        var ray = StaticLocalProbeShader.Reflection(graph, surface.Normal, source);
        var stages = graph.UsesGBufferSurface ? new[] { ShaderStage.Compute } : new[] { ShaderStage.Fragment };
        ShaderNativeParameter[] parameters = [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("lower", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            new("upper", ShaderValueType.Float3, ShaderSemantic.WorldPosition)];
        const string inside = "all(p>=lower)&&all(p<=upper)";
        string Axis(string axis) => "(abs(r." + axis + ")>1e-8?max(((r." + axis + ">0?upper." + axis + ":lower." + axis + ")-p." + axis + ")/r." + axis + ",0.0):3.402823466e+38)";
        string distance = "min(min(" + Axis("x") + "," + Axis("y") + ")," + Axis("z") + ")";
        graph.EnsureNative(new("localProbeProjectedPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            parameters, "(" + inside + "?p+r*" + distance + ":p)", stages, []) { Source = source });
        graph.EnsureNative(new("localProbeProjectionValid", ShaderValueType.Float, ShaderSemantic.None,
            parameters, "(" + inside + "?1.0:0.0)", stages, []) { Source = source });
        ShaderValue[] values = [ShaderValue.From(position), ShaderValue.From(ray),
            ShaderValue.From(graph.Constant(box.Minimum, ShaderSemantic.WorldPosition, source)), ShaderValue.From(graph.Constant(box.Maximum, ShaderSemantic.WorldPosition, source))];
        return new(graph.Call<ShaderFloat3>("localProbeProjectedPosition", source, values), graph.Call<ShaderFloat>("localProbeProjectionValid", source, values));
    }
}
