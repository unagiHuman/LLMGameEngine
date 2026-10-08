namespace Engine.Rendering;

/// <summary>Explicit Fragment texture footprint for authored UV mappings. No implicit sampler or texture binding.</summary>
public static class ShaderTextureFootprint
{
    private static readonly ShaderSourceSpan Source = new("<ShaderTextureFootprint>", Symbol: nameof(MipLevel));
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Require(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat2> expression)
    {
        if (!ReferenceEquals(expression.Builder, graph)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Footprint expressions must belong to the supplied graph.");
        var node = graph.Node(expression.NodeId);
        if (node.Type != ShaderValueType.Float2 || node.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("TEXTURE_FOOTPRINT_MEANING", "Footprint UV and dimensions require numerical float2 expressions.", node);
    }

    /// <summary>
    /// Isotropic mip level from max(length(ddx(uv)*dimensions),length(ddy(uv)*dimensions)).
    /// UV and dimensions are same-owner numerical float2 expressions; dimensions are positive base-level texel counts.
    /// Derivatives are Fragment-only and evaluated before validity selection. Repeated calls reuse declarations.
    /// Magnification returns zero. The caller clamps this value to the texture's last mip before explicit-LOD sampling.
    /// Nonfinite UV/derivatives, invalid runtime dimensions or overflow produce a NaN rejected by Material Surface validation;
    /// invalid constant dimensions are refused immediately. This is not anisotropic filtering or a Compute footprint.
    /// </summary>
    public static ShaderExpr<ShaderFloat> MipLevel(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat2> uv, ShaderExpr<ShaderFloat2> dimensions)
    {
        ArgumentNullException.ThrowIfNull(graph); Require(graph, uv); Require(graph, dimensions);
        var node = graph.Node(dimensions.NodeId);
        if (node.Operation == ShaderOperation.Constant && (node.Values.Any(v => !float.IsFinite(v) || v <= 0)))
            throw ShaderErrors.Fail("TEXTURE_FOOTPRINT_DIMENSIONS", "Base texture dimensions must be finite and positive.", node);
        graph.EnsureNative(new("engineTextureFootprintDx", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2)], "ddx(uv)", [ShaderStage.Fragment], ["float32"]) { Source = Source });
        graph.EnsureNative(new("engineTextureFootprintDy", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2)], "ddy(uv)", [ShaderStage.Fragment], ["float32"]) { Source = Source });
        const string x = "(dx*dimensions)", y = "(dy*dimensions)";
        string energy = "max(dot(" + x + "," + x + "),dot(" + y + "," + y + "))";
        string valid = Finite("uv") + "&&" + Finite("dimensions") + "&&all(dimensions>0.0)&&"
            + Finite("dx") + "&&" + Finite("dy") + "&&" + Finite(x) + "&&" + Finite(y) + "&&" + Finite(energy);
        graph.EnsureNative(new("engineTextureFootprintMip", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2), new("dx", ShaderValueType.Float2), new("dy", ShaderValueType.Float2)],
            "(" + valid + "?0.5*log2(max(1.0," + energy + ")):asfloat(2143289344))", [ShaderStage.Fragment], ["float32"]) { Source = Source });
        var dx = graph.Call<ShaderFloat2>("engineTextureFootprintDx", Source, ShaderValue.From(uv));
        var dy = graph.Call<ShaderFloat2>("engineTextureFootprintDy", Source, ShaderValue.From(uv));
        return graph.Call<ShaderFloat>("engineTextureFootprintMip", Source, ShaderValue.From(uv), ShaderValue.From(dimensions), ShaderValue.From(dx), ShaderValue.From(dy));
    }
}
