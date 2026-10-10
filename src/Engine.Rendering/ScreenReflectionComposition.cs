using System.Numerics;

namespace Engine.Rendering;

/// <summary>One explicitly blended, already-shaded linear HDR reflection contribution and its screen-space weight.</summary>
public sealed record ShaderReflectionBlend(ShaderExpr<ShaderFloat3> Radiance, ShaderExpr<ShaderFloat> ScreenWeight);

/// <summary>
/// Public composition of current-screen and fallback reflection contributions. This does not add a Pass,
/// choose a fallback, or change the ordinary Scene lighting. Authors keep direct/diffuse light separate.
/// </summary>
public static class ScreenReflectionComposition
{
    private const string Invalid = "asfloat(2143289344)";

    /// <summary>
    /// Replace a fallback contribution with an already-shaded screen contribution. A screen miss has
    /// weight zero; a hit clamps the explicit requestedWeight to [0,1]. Confidence is not applied
    /// implicitly: pass screen.Confidence, a declared gate, or another explicit weight. Both contributions
    /// and the requested weight must be finite, including inputs hidden by a miss or zero weight.
    /// </summary>
    public static ShaderReflectionBlend BlendShaded(ShaderGraphBuilder graph, ShaderScreenReflection screen,
        ShaderExpr<ShaderFloat3> screenShaded, ShaderExpr<ShaderFloat3> fallbackShaded,
        ShaderExpr<ShaderFloat> requestedWeight)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(screen);
        var source = new ShaderSourceSpan("<ScreenReflectionComposition.BlendShaded>", Symbol: "ScreenReflectionComposition.BlendShaded");
        Function(graph, "reflectionBlendWeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("hit", ShaderValueType.Bool), new("requested", ShaderValueType.Float)],
            "(" + Finite("requested") + "?(hit?saturate(requested):0.0):" + Invalid + ")", source);
        Function(graph, "reflectionBlendShaded", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("screen", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("fallback", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("weight", ShaderValueType.Float)],
            "(" + Finite("screen") + "&&" + Finite("fallback") + "&&" + Finite("weight")
            + "&&weight>=0.0&&weight<=1.0?lerp(fallback,screen,weight):float3(" + Invalid + "))", source);
        // Existing sampled/Color/Compute Divide helpers retain invalid inputs in the candidate's
        // monotonic diagnostic before a native saturate or hit gate can erase a NaN.
        requestedWeight = graph.Divide(requestedWeight, graph.Constant(1f, source), source);
        var weight = graph.Divide(graph.Call<ShaderFloat>("reflectionBlendWeight", source,
            ShaderValue.From(screen.Hit), ShaderValue.From(requestedWeight)), graph.Constant(1f, source), source);
        var radiance = graph.Divide(graph.Call<ShaderFloat3>("reflectionBlendShaded", source,
            ShaderValue.From(screenShaded), ShaderValue.From(fallbackShaded), ShaderValue.From(weight)),
            graph.Constant(Vector3.One, ShaderSemantic.None, source), source);
        return new(radiance, weight);
    }

    /// <summary>
    /// The existing analytic split-sum specular response for BaseColor, Metallic, Roughness and N dot V.
    /// viewDirection points from the Surface toward the camera; Normal and viewDirection are explicitly
    /// normalized and must be finite and nonzero. Multiplying sampled screen radiance by this weight
    /// does not GGX-prefilter that screen sample: rough reflections still require an explicit filter.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> SpecularWeight(ShaderGraphBuilder graph, ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat3> viewDirection)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(surface);
        var source = new ShaderSourceSpan("<ScreenReflectionComposition.SpecularWeight>", Symbol: "ScreenReflectionComposition.SpecularWeight");
        string normalize = "(" + Finite("direction") + "&&" + Finite("dot(direction,direction)")
            + "&&dot(direction,direction)>=1e-12?normalize(direction):float3(" + Invalid + "))";
        Function(graph, "reflectionBlendNormalizeNormal", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], normalize, source);
        Function(graph, "reflectionBlendNormalizeView", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], normalize, source);
        // Keep the valid-input analytic fit identical to MaterialEnvironment.SpecularRadiance.
        string response = "max(lerp(float3(0.04),base,metal)*(-1.04*(min((1.0-rough)*(1.0-rough),exp2(-9.28*nv))*(1.0-rough)+0.0425-0.0275*rough)+1.04-0.572*rough)+float3(1.04*(min((1.0-rough)*(1.0-rough),exp2(-9.28*nv))*(1.0-rough)+0.0425-0.0275*rough)-0.04+0.022*rough),float3(0))";
        Function(graph, "reflectionBlendSpecularWeight", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("base", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("metal", ShaderValueType.Float),
             new("rough", ShaderValueType.Float), new("nv", ShaderValueType.Float)],
            "(" + Finite("base") + "&&all(base>=0.0)&&" + Finite("metal") + "&&metal>=0.0&&metal<=1.0&&"
            + Finite("rough") + "&&rough>=0.0&&rough<=1.0&&" + Finite("nv") + "&&nv>=0.0&&nv<=1.0?"
            + response + ":float3(" + Invalid + "))", source);
        var one = graph.Constant(Vector3.One, ShaderSemantic.None, source);
        var normal = graph.Divide(graph.Call<ShaderFloat3>("reflectionBlendNormalizeNormal", source,
            ShaderValue.From(surface.Normal)), one, source);
        var view = graph.Divide(graph.Call<ShaderFloat3>("reflectionBlendNormalizeView", source,
            ShaderValue.From(viewDirection)), one, source);
        var nv = graph.Saturate(graph.Dot(normal, view, source), source);
        return graph.Divide(graph.Call<ShaderFloat3>("reflectionBlendSpecularWeight", source,
            ShaderValue.From(graph.Rgb(surface.BaseColor, source)), ShaderValue.From(surface.Metallic),
            ShaderValue.From(surface.Roughness), ShaderValue.From(nv)), one, source);
    }

    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression, ShaderSourceSpan source)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = source });
}
