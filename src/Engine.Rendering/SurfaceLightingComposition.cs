using System.Numerics;

namespace Engine.Rendering;

/// <summary>
/// Authored linear-HDR contributions from one graph. Direct contains the complete direct-light response,
/// including its diffuse and GGX specular portions. Diffuse and Specular are separate indirect contributions.
/// Emission is included once by composition; no term is recovered by subtracting it from a shaded total.
/// </summary>
public sealed record ShaderLightingTerms(ShaderExpr<ShaderFloat3> Emission, ShaderExpr<ShaderFloat3> Direct,
    ShaderExpr<ShaderFloat3> Diffuse, ShaderExpr<ShaderFloat3> Specular);

/// <summary>Typed assembly of declared Surface lighting terms and replacement of only the indirect reflection.</summary>
public static class SurfaceLightingComposition
{
    /// <summary>
    /// Validate graph ownership, LinearColor meaning and finite values for all declared contributions.
    /// Diffuse and Specular are already shaded indirect radiance supplied by the author, rather than incident
    /// light or BRDF weights. No Light, environment, Pass or Resource is created by this helper.
    /// </summary>
    public static ShaderLightingTerms Create(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> emission,
        ShaderExpr<ShaderFloat3> direct, ShaderExpr<ShaderFloat3> diffuse, ShaderExpr<ShaderFloat3> specular)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return new(Checked(graph, emission), Checked(graph, direct), Checked(graph, diffuse), Checked(graph, specular));
    }

    /// <summary>
    /// Compose Emission + Direct + Diffuse, preserving the complete Direct response. All four input terms
    /// are checked, including the excluded indirect Specular term, so an invalid fallback cannot be hidden.
    /// The sum is also checked for overflow. The returned RGB already contains emission.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> ComposeBase(ShaderGraphBuilder graph, ShaderLightingTerms terms)
    {
        var valid = Checked(graph, terms);
        return Checked(graph, Base(graph, valid));
    }

    /// <summary>
    /// Compose (Emission + Direct + Diffuse) + Specular in that order. The result contains emission exactly
    /// once; a renderer helper that adds Surface.Emission must be called with that addition disabled.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> ComposeTotal(ShaderGraphBuilder graph, ShaderLightingTerms terms)
    {
        var valid = Checked(graph, terms);
        return Checked(graph, graph.Add(Base(graph, valid), valid.Specular));
    }

    /// <summary>
    /// Replace only the indirect Specular term with an explicitly weighted, already shaded screen reflection.
    /// Emission, the complete Direct response, and indirect Diffuse remain as declared. Misses use the old
    /// Specular fallback; confidence is used only when supplied as requestedWeight. Both screen and fallback
    /// inputs remain checked even at zero weight. Incident screen radiance needs the receiver response once
    /// before this call; this helper does not apply that response or GGX-prefilter the screen signal.
    /// </summary>
    public static ShaderLightingTerms ReplaceReflection(ShaderGraphBuilder graph, ShaderLightingTerms terms,
        ShaderScreenReflection screen, ShaderExpr<ShaderFloat3> screenShaded, ShaderExpr<ShaderFloat> requestedWeight)
    {
        var valid = Checked(graph, terms);
        var reflection = ScreenReflectionComposition.BlendShaded(graph, screen, screenShaded, valid.Specular, requestedWeight);
        return valid with { Specular = reflection.Radiance };
    }

    private static ShaderExpr<ShaderFloat3> Base(ShaderGraphBuilder graph, ShaderLightingTerms terms)
    {
        // Keep the excluded fallback in the result's validity dependency as well as the Divide diagnostic.
        // This also rejects it in resource-free generation where there is no sampled/Surface Divide helper.
        var source = new ShaderSourceSpan("<SurfaceLightingComposition.ComposeBase>", Symbol: "SurfaceLightingComposition.ComposeBase");
        static ShaderNativeParameter Term(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.LinearColor);
        static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
        graph.EnsureNative(new("surfaceLightingBase", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [Term("emission"), Term("direct"), Term("diffuse"), Term("specular")],
            "(" + Finite("emission") + "&&" + Finite("direct") + "&&" + Finite("diffuse") + "&&" + Finite("specular")
            + "?((emission+direct)+diffuse):float3(asfloat(2143289344)))",
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = source });
        return graph.Call<ShaderFloat3>("surfaceLightingBase", source, ShaderValue.From(terms.Emission),
            ShaderValue.From(terms.Direct), ShaderValue.From(terms.Diffuse), ShaderValue.From(terms.Specular));
    }

    private static ShaderLightingTerms Checked(ShaderGraphBuilder graph, ShaderLightingTerms terms)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(terms);
        return Create(graph, terms.Emission, terms.Direct, terms.Diffuse, terms.Specular);
    }

    private static ShaderExpr<ShaderFloat3> Checked(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> radiance)
    {
        var source = new ShaderSourceSpan("<SurfaceLightingComposition>", Symbol: "SurfaceLightingComposition");
        graph.EnsureNative(new("surfaceLightingTerm", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("value", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(all((asuint(value)&2139095040)!=2139095040)?value:float3(asfloat(2143289344)))",
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = source });
        // Sampled/Compute/Surface Divide records invalid values monotonically, including terms omitted by
        // Base or a replacement blend. A native finite branch alone could be erased by a later Select.
        return graph.Divide(graph.Call<ShaderFloat3>("surfaceLightingTerm", source, ShaderValue.From(radiance)),
            graph.Constant(Vector3.One, ShaderSemantic.None, source), source);
    }
}
