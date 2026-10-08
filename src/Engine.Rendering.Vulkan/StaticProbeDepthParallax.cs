using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Author-selected bounded search through a saved Probe's first-hit distance shell.
/// MaxDistance and OriginBias are distances along a normalized receiver ray. AxisBias has the
/// same world-axis meaning as StaticProbeVisibilityBinding.Factor; it is not a ray thickness.</summary>
public sealed record StaticProbeDepthParallaxOptions(int Steps = 16, int RefinementSteps = 4,
    float MaxDistance = 8f, float OriginBias = .05f, float MaximumBracketWidth = .04f, float AxisBias = .02f);

/// <summary>A finite-resolution captured-shell approximation, rather than a Scene ray intersection.
/// Hit is zero or one. A miss returns the original Position, normalized input Direction and zero
/// Distance/BracketWidth. A hit's Position is the last-visible bracket endpoint, and Direction
/// points there from this Probe's origin. Hit does not establish visibility of uncaptured geometry.</summary>
public sealed record StaticProbeDepthParallaxResult(ShaderExpr<ShaderFloat3> Position,
    ShaderExpr<ShaderFloat3> Direction, ShaderExpr<ShaderFloat> Hit,
    ShaderExpr<ShaderFloat> Distance, ShaderExpr<ShaderFloat> BracketWidth);

public sealed partial class StaticProbeVisibilityBinding
{
    /// <summary>Trace the Surface reflection ray against this exact saved visibility shell.
    /// The caller explicitly chooses how to use a hit or a fallback. The ordinary Probe recipe
    /// is unchanged. Every coarse/refinement sample is executed by the current eager graph.</summary>
    public StaticProbeDepthParallaxResult TraceReflection(RenderShaderBuilder builder,
        ShaderMaterialSurface surface, StaticProbeDepthParallaxOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(surface);
        if (builder.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if (!ReferenceEquals(builder.Graph, graph)) throw new RenderContractException("PROBE_VISIBILITY_GRAPH_OWNER");
        var source = new ShaderSourceSpan("<StaticProbeVisibilityBinding.TraceReflection>", Symbol: "StaticProbeVisibilityBinding.TraceReflection");
        var origin = graph.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition, source);
        var direction = StaticLocalProbeShader.Reflection(graph, surface.Normal, source);
        return Trace(origin, direction, surface, options ?? new(), source);
    }

    /// <summary>Same explicit shell approximation on the captured same-pixel G-buffer Surface.</summary>
    public StaticProbeDepthParallaxResult TraceReflection(RenderGBufferLightingBuilder builder,
        ShaderMaterialSurface surface, StaticProbeDepthParallaxOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(surface);
        if (!ReferenceEquals(builder.Graph, graph)) throw new RenderContractException("PROBE_VISIBILITY_GRAPH_OWNER");
        var source = new ShaderSourceSpan("<StaticProbeVisibilityBinding.TraceReflection>", Symbol: "StaticProbeVisibilityBinding.TraceReflection");
        var origin = graph.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition, source);
        var direction = StaticLocalProbeShader.Reflection(graph, surface.Normal, source);
        return Trace(origin, direction, surface, options ?? new(), source);
    }

    /// <summary>Trace an author-supplied WorldPosition/WorldDirection in this binding's graph.
    /// The nonzero ray is normalized. This does not access the current Scene or add a resource.</summary>
    public StaticProbeDepthParallaxResult TraceRay(ShaderExpr<ShaderFloat3> origin,
        ShaderExpr<ShaderFloat3> direction, StaticProbeDepthParallaxOptions? options = null)
    {
        var source = new ShaderSourceSpan("<StaticProbeVisibilityBinding.TraceRay>", Symbol: "StaticProbeVisibilityBinding.TraceRay");
        // Factor reads only the context's placement and WorldPosition. Keep its nonnullable Surface
        // contract without introducing an implicit current Surface into this arbitrary-ray API.
        var placeholder = new ShaderMaterialSurface(graph.Constant(Vector4.One, ShaderSemantic.LinearColor, source),
            graph.Constant(0f, source), graph.Constant(.5f, source), graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, source),
            graph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal, source));
        return Trace(origin, direction, placeholder, options ?? new(), source);
    }

    private StaticProbeDepthParallaxResult Trace(ShaderExpr<ShaderFloat3> origin,
        ShaderExpr<ShaderFloat3> direction, ShaderMaterialSurface surface, StaticProbeDepthParallaxOptions options,
        ShaderSourceSpan source)
    {
        ValidateDepthOptions(options);
        // The typed native signatures below also enforce graph ownership and explicit meanings.
        DepthFunction("depthProbeNormalizeDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(all((asuint(d)&2139095040)!=2139095040)&&(asuint(dot(d,d))&2139095040)!=2139095040&&dot(d,d)>=1e-12?normalize(d):float3(asfloat(2143289344)))", source);
        DepthFunction("depthProbeSafeDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "(dot(d,d)>=1e-12?d:float3(0,0,1))", source);
        DepthFunction("depthProbeRayPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("t", ShaderValueType.Float)],
            "p+r*t", source);
        DepthFunction("depthProbeInRange", ShaderValueType.Float, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("nearPlane", ShaderValueType.Float), new("farPlane", ShaderValueType.Float)],
            "(all((asuint(p-center)&2139095040)!=2139095040)?(max(abs(p.x-center.x),max(abs(p.y-center.y),abs(p.z-center.z)))>=nearPlane&&max(abs(p.x-center.x),max(abs(p.y-center.y),abs(p.z-center.z)))<farPlane?1.0:0.0):asfloat(2143289344))", source);
        DepthFunction("depthProbeDelta", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p-center", source);
        DepthFunction("depthProbeDirectionFromDelta", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("squared", ShaderValueType.Float), new("fallback", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(squared>=1e-12?d*rsqrt(squared):fallback)", source);

        var zero = graph.Constant(0f, source); var one = graph.Constant(1f, source); var half = graph.Constant(.5f, source);
        var vectorOne = graph.Constant(Vector3.One, ShaderSemantic.None, source);
        // Preserve invalid inputs in the sticky candidate diagnostic before conditionals erase them.
        origin = graph.Divide(origin, vectorOne, source);
        direction = graph.Divide(direction, vectorOne, source);
        direction = graph.Divide(graph.Call<ShaderFloat3>("depthProbeNormalizeDirection", source, ShaderValue.From(direction)), vectorOne, source);
        var ray = graph.Call<ShaderFloat3>("depthProbeSafeDirection", source, ShaderValue.From(direction));
        var center = graph.Constant(asset.Position, ShaderSemantic.WorldPosition, source);
        var nearPlane = graph.Constant(asset.NearPlane, source); var farPlane = graph.Constant(asset.FarPlane, source);

        ShaderExpr<ShaderFloat3> At(ShaderExpr<ShaderFloat> t)
            => graph.Divide(graph.Call<ShaderFloat3>("depthProbeRayPosition", source,
                ShaderValue.From(origin), ShaderValue.From(ray), ShaderValue.From(t)), vectorOne, source);
        ShaderExpr<ShaderFloat> InRange(ShaderExpr<ShaderFloat3> p)
            => graph.Divide(graph.Call<ShaderFloat>("depthProbeInRange", source, ShaderValue.From(p), ShaderValue.From(center),
                ShaderValue.From(nearPlane), ShaderValue.From(farPlane)), one, source);
        ShaderExpr<ShaderFloat> Visible(ShaderExpr<ShaderFloat3> p)
            => Factor(new(graph, p, surface, asset.Id, 0, asset.Position, asset.InfluenceRadius), options.AxisBias);
        ShaderExpr<ShaderFloat> IsVisible(ShaderExpr<ShaderFloat> factor)
            => graph.Select(graph.Less(half, factor, source), one, zero, source);
        ShaderExpr<ShaderBool> IsSet(ShaderExpr<ShaderFloat> flag) => graph.Less(half, flag, source);

        var previousT = graph.Constant(options.OriginBias, source); var previousPosition = At(previousT);
        var previousRange = InRange(previousPosition); var previousVisible = IsVisible(Visible(previousPosition));
        var found = zero; var lower = zero; var upper = zero;
        // Select the first adjacent, in-range visible-to-hidden interval. An unknown/hidden
        // origin is not a hit; a later observed visible sample may establish the left endpoint.
        for (int step = 1; step <= options.Steps; step++)
        {
            float distance = options.OriginBias + (options.MaxDistance - options.OriginBias) * step / options.Steps;
            var t = graph.Constant(distance, source); var position = At(t);
            var range = InRange(position); var visible = IsVisible(Visible(position));
            var crossing = graph.Multiply(graph.Multiply(previousRange, range, source),
                graph.Multiply(previousVisible, graph.Subtract(one, visible, source), source), source);
            var first = graph.Multiply(crossing, graph.Subtract(one, found, source), source);
            lower = graph.Select(IsSet(first), previousT, lower, source);
            upper = graph.Select(IsSet(first), t, upper, source);
            found = graph.Max(found, crossing, source);
            previousT = t; previousRange = range; previousVisible = visible;
        }
        for (int step = 0; step < options.RefinementSteps; step++)
        {
            var midpoint = graph.Multiply(graph.Add(lower, upper, source), half, source);
            var position = At(midpoint); var range = InRange(position); var visible = IsVisible(Visible(position));
            // A bracket crossing an uncaptured near region is unknown, never an accepted hit.
            found = graph.Multiply(found, range, source);
            lower = graph.Select(IsSet(graph.Multiply(found, visible, source)), midpoint, lower, source);
            upper = graph.Select(IsSet(graph.Multiply(found, graph.Subtract(one, visible, source), source)), midpoint, upper, source);
        }
        var lowerPosition = At(lower); var upperPosition = At(upper);
        var width = graph.Subtract(upper, lower, source);
        var withinWidth = graph.Select(graph.Less(graph.Constant(options.MaximumBracketWidth, source), width, source), zero, one, source);
        var delta = graph.Divide(graph.Call<ShaderFloat3>("depthProbeDelta", source, ShaderValue.From(lowerPosition), ShaderValue.From(center)), vectorOne, source);
        var deltaSquared = graph.Divide(graph.Dot(delta, delta, source), one, source);
        var nonzeroDelta = graph.Select(graph.Less(graph.Constant(1e-12f, source), deltaSquared, source), one, zero, source);
        var hit = graph.Multiply(graph.Multiply(found, withinWidth, source),
            graph.Multiply(graph.Multiply(InRange(lowerPosition), InRange(upperPosition), source), nonzeroDelta, source), source);
        var hitDirection = graph.Call<ShaderFloat3>("depthProbeDirectionFromDelta", source,
            ShaderValue.From(delta), ShaderValue.From(deltaSquared), ShaderValue.From(ray));
        var accepted = IsSet(hit);
        return new(graph.Select(accepted, lowerPosition, origin, source), graph.Select(accepted, hitDirection, ray, source), hit,
            graph.Select(accepted, lower, zero, source), graph.Select(accepted, width, zero, source));
    }

    private static void ValidateDepthOptions(StaticProbeDepthParallaxOptions options)
    {
        if (options.Steps is not (8 or 16 or 32) || options.RefinementSteps is < 0 or > 4
            || !float.IsFinite(options.MaxDistance) || options.MaxDistance is < .0001f or > 1_000_000f
            || !float.IsFinite(options.OriginBias) || options.OriginBias < 0 || options.OriginBias >= options.MaxDistance
            || !float.IsFinite(options.MaximumBracketWidth) || options.MaximumBracketWidth <= 0 || options.MaximumBracketWidth > options.MaxDistance
            || !float.IsFinite(options.AxisBias) || options.AxisBias is < 0 or > 1_000_000f)
            throw new RenderContractException("PROBE_DEPTH_PARALLAX_OPTIONS");
    }

    private void DepthFunction(string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression, ShaderSourceSpan source)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression,
            graph.UsesGBufferSurface ? [ShaderStage.Compute] : [ShaderStage.Fragment], []) { Source = source });
}
