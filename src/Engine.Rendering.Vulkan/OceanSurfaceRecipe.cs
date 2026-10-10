using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A shared build-time factory for a parameterized Y-up surface. The caller binds the same
/// fields, clock and modifiers in every consumer. Sampling allocates no Pass, Resource, History or clock;
/// the resulting ordinary Shader graph is saved by the existing owned-pipeline contract.
/// This continuous recipe does not promise equality with its rasterized triangle approximation.</summary>
public sealed class OceanSurfaceRecipe
{
    private readonly Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, OceanSurfaceExpressions> factory;
    private readonly Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, OceanSurfaceTemporalExpressions>? temporalFactory;

    public OceanSurfaceRecipe(Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, OceanSurfaceExpressions> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        this.factory = factory;
    }

    /// <summary>Opt-in shared surface and exact temporal reconstruction. Existing spatial-only factories remain unchanged.</summary>
    public OceanSurfaceRecipe(Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, OceanSurfaceTemporalExpressions> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        temporalFactory = factory;
        this.factory = (shader, parameter) => factory(shader, parameter).Surface;
    }

    /// <summary>Rejects a spatial-only recipe explicitly; a missing rate is never silently replaced with zero.</summary>
    public OceanSurfaceTemporalExpressions SampleTemporalParameter(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> parameter)
    {
        OceanSurfaceAuthoring.RequireCompute(shader);
        OceanSurfaceAuthoring.RequireExpression(shader, parameter, ShaderSemantic.None);
        if (temporalFactory is null) throw new RenderContractException("OCEAN_SURFACE_TEMPORAL_UNAVAILABLE");
        var sample = temporalFactory(shader, parameter);
        OceanSurfaceTemporalAuthoring.Require(shader, sample);
        return sample;
    }

    /// <summary>The parameter's origin, units and periodicity belong to the caller's shared recipe.
    /// TangentX/Z differentiate with respect to its undeformed world-X/Z basis, not normalized UV.
    /// The factory must return same-graph expressions and perform any field, filter and bounds checks.
    /// No implicit cache, world inverse, filter or simulation velocity is introduced.</summary>
    public OceanSurfaceExpressions SampleParameter(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> parameter)
    {
        OceanSurfaceAuthoring.RequireCompute(shader);
        OceanSurfaceAuthoring.RequireExpression(shader, parameter, ShaderSemantic.None);
        var surface = factory(shader, parameter);
        OceanSurfaceAuthoring.RequireSurface(shader, surface);
        return surface;
    }
}

/// <summary>Position and tangent modifiers on the same numerical world-X/Z, Y-up surface.
/// They use ordinary pure Native expressions and do not allocate rendering state.
/// Position may be explicitly WorldPosition or the existing numerical None geometry convention;
/// tangents and scalar/gradient inputs are numerical None. Bounds remain the author's responsibility.</summary>
public static class OceanSurfaceAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<OceanSurfaceAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";

    /// <summary>Blend only horizontal displacement toward the undeformed plane. rest.XZ must have
    /// identity derivatives in the parameter world-X/Z basis. The explicit factor gradient is dFactor
    /// in that same undeformed basis; product-rule terms retain the shore taper's correct normal.
    /// The original vertical position and derivatives are retained. Factor is finite in [0,1].</summary>
    public static OceanSurfaceExpressions BlendHorizontal(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> rest, OceanSurfaceExpressions surface,
        ShaderExpr<ShaderFloat> factor, ShaderExpr<ShaderFloat2> factorGradientXZ)
    {
        RequireCompute(shader); RequireSurface(shader, surface); RequirePosition(shader, rest);
        RequireExpression(shader, factor, ShaderSemantic.None);
        RequireExpression(shader, factorGradientXZ, ShaderSemantic.None);
        var g = shader.Graph;
        string name = "oceanSurfaceHorizontalPosition" + PositionSuffix(rest.Semantic) + PositionSuffix(surface.Position.Semantic);
        Native(g, name, ShaderValueType.Float3, rest.Semantic,
            [new("rest", ShaderValueType.Float3, rest.Semantic), new("p", ShaderValueType.Float3, surface.Position.Semantic),
                new("factor", ShaderValueType.Float)],
            "(" + Finite("rest") + "&&" + Finite("p") + "&&" + Finite("factor")
            + "&&factor>=0.0&&factor<=1.0?float3(lerp(rest.x,p.x,factor),p.y,lerp(rest.z,p.z,factor)):float3(" + Invalid + "))");
        var position = g.Call<ShaderFloat3>(name, Source, ShaderValue.From(rest), ShaderValue.From(surface.Position), ShaderValue.From(factor));
        var delta = g.Subtract(surface.Position, rest, Source);
        string tangentName = "oceanSurfaceHorizontalTangent" + PositionSuffix(delta.Semantic);
        Native(g, tangentName, ShaderValueType.Float3, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3), new("axis", ShaderValueType.Float3),
                new("delta", ShaderValueType.Float3, delta.Semantic), new("factor", ShaderValueType.Float),
                new("gradient", ShaderValueType.Float2)],
            "(" + Finite("t") + "&&" + Finite("delta") + "&&" + Finite("factor") + "&&" + Finite("gradient")
            + "&&factor>=0.0&&factor<=1.0?float3(lerp(axis.x,t.x,factor)+delta.x*dot(axis.xz,gradient),"
            + "t.y,lerp(axis.z,t.z,factor)+delta.z*dot(axis.xz,gradient)):float3(" + Invalid + "))");
        ShaderExpr<ShaderFloat3> Tangent(ShaderExpr<ShaderFloat3> tangent, Vector3 axis)
            => g.Call<ShaderFloat3>(tangentName, Source, ShaderValue.From(tangent), ShaderValue.From(g.Constant(axis)),
                ShaderValue.From(delta), ShaderValue.From(factor), ShaderValue.From(factorGradientXZ));
        return new(position, Tangent(surface.TangentX, Vector3.UnitX), Tangent(surface.TangentZ, Vector3.UnitZ));
    }

    /// <summary>Replace world height and its world-X/Z gradient, retaining horizontal displacement.
    /// The chain rule maps the world gradient through each horizontal parametric tangent. This is
    /// appropriate for the same runup/film result used by Geometry and optical consumers.</summary>
    public static OceanSurfaceExpressions SetWorldHeight(RenderShaderBuilder shader, OceanSurfaceExpressions surface,
        ShaderExpr<ShaderFloat> height, ShaderExpr<ShaderFloat2> worldGradientXZ)
        => WorldHeight(shader, surface, height, worldGradientXZ, retainHeight: false);

    /// <summary>Add a world height field and its gradient, including the chain rule through choppy XZ.
    /// A fine-wave consumer supplies height and gradient from the same explicitly filtered spectrum.
    /// Hold its filter width constant during spatial differentiation; do not add an already represented
    /// band twice or place unresolved heights into coarse Geometry. This helper chooses no filter.</summary>
    public static OceanSurfaceExpressions AddWorldHeight(RenderShaderBuilder shader, OceanSurfaceExpressions surface,
        ShaderExpr<ShaderFloat> heightDelta, ShaderExpr<ShaderFloat2> worldGradientXZ)
        => WorldHeight(shader, surface, heightDelta, worldGradientXZ, retainHeight: true);

    private static OceanSurfaceExpressions WorldHeight(RenderShaderBuilder shader, OceanSurfaceExpressions surface,
        ShaderExpr<ShaderFloat> height, ShaderExpr<ShaderFloat2> worldGradientXZ, bool retainHeight)
    {
        RequireCompute(shader); RequireSurface(shader, surface);
        RequireExpression(shader, height, ShaderSemantic.None);
        RequireExpression(shader, worldGradientXZ, ShaderSemantic.None);
        var g = shader.Graph; var retain = g.Constant(retainHeight ? 1f : 0f);
        string positionName = "oceanSurfaceWorldHeightPosition" + PositionSuffix(surface.Position.Semantic);
        Native(g, positionName, ShaderValueType.Float3, surface.Position.Semantic,
            [new("p", ShaderValueType.Float3, surface.Position.Semantic), new("height", ShaderValueType.Float),
                new("retain", ShaderValueType.Float)],
            "(" + Finite("p") + "&&" + Finite("height")
            + "?float3(p.x,p.y*retain+height,p.z):float3(" + Invalid + "))");
        Native(g, "oceanSurfaceWorldHeightTangent", ShaderValueType.Float3, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3), new("gradient", ShaderValueType.Float2), new("retain", ShaderValueType.Float)],
            "(" + Finite("t") + "&&" + Finite("gradient")
            + "?float3(t.x,t.y*retain+dot(t.xz,gradient),t.z):float3(" + Invalid + "))");
        ShaderExpr<ShaderFloat3> Tangent(ShaderExpr<ShaderFloat3> tangent)
            => g.Call<ShaderFloat3>("oceanSurfaceWorldHeightTangent", Source, ShaderValue.From(tangent),
                ShaderValue.From(worldGradientXZ), ShaderValue.From(retain));
        return new(g.Call<ShaderFloat3>(positionName, Source, ShaderValue.From(surface.Position), ShaderValue.From(height), ShaderValue.From(retain)),
            Tangent(surface.TangentX), Tangent(surface.TangentZ));
    }

    /// <summary>Unit Normal from the complete authored tangents, retaining the position's coordinate convention. Degenerate or overflowing
    /// tangent products produce the existing nonfinite rejection sentinel, not a replacement normal.
    /// A negative horizontal Jacobian remains observable separately; this method does not unfold it.</summary>
    public static ShaderExpr<ShaderFloat3> Normal(RenderShaderBuilder shader, OceanSurfaceExpressions surface)
    {
        RequireCompute(shader); RequireSurface(shader, surface); var g = shader.Graph;
        bool world = surface.Position.Semantic == ShaderSemantic.WorldPosition;
        var name = world ? "oceanSurfaceRecipeNormalWorld" : "oceanSurfaceRecipeNormal";
        const string cross = "cross(tz,tx)", squared = "dot(cross(tz,tx),cross(tz,tx))";
        Native(g, name, ShaderValueType.Float3, world ? ShaderSemantic.WorldNormal : ShaderSemantic.None,
            [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)],
            "(" + Finite("tx") + "&&" + Finite("tz") + "&&" + Finite(cross) + "&&" + Finite(squared)
            + "&&" + squared + ">1e-12?normalize(" + cross + "):float3(" + Invalid + "))");
        return g.Call<ShaderFloat3>(name, Source, ShaderValue.From(surface.TangentX), ShaderValue.From(surface.TangentZ));
    }

    /// <summary>RGBA=(det(J),Jxx,Jzz,Jxz*Jzx) for the final horizontal mapping. Signed and zero
    /// determinants are retained for diagnostics/source policy; world inversion needs its own guard.</summary>
    public static ShaderExpr<ShaderFloat4> HorizontalJacobian(RenderShaderBuilder shader, OceanSurfaceExpressions surface)
    {
        RequireCompute(shader); RequireSurface(shader, surface); var g = shader.Graph;
        Native(g, "oceanSurfaceRecipeJacobian", ShaderValueType.Float4, ShaderSemantic.None,
            [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)],
            "(" + Finite("tx") + "&&" + Finite("tz")
            + "?float4(tx.x*tz.z-tz.x*tx.z,tx.x,tz.z,tz.x*tx.z):float4(" + Invalid + "))");
        return g.Call<ShaderFloat4>("oceanSurfaceRecipeJacobian", Source, ShaderValue.From(surface.TangentX), ShaderValue.From(surface.TangentZ));
    }

    internal static void RequireCompute(RenderShaderBuilder shader)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("OCEAN_SURFACE_SHADER_KIND");
    }

    internal static void RequireExpression<T>(RenderShaderBuilder shader, ShaderExpr<T> expression, ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(expression.Builder, shader.Graph)) throw new RenderContractException("OCEAN_SURFACE_EXPRESSION_OWNER");
        if (expression.Semantic != semantic) throw new RenderContractException("OCEAN_SURFACE_EXPRESSION_SEMANTIC");
    }

    internal static void RequireSurface(RenderShaderBuilder shader, OceanSurfaceExpressions surface)
    {
        RequirePosition(shader, surface.Position);
        RequireExpression(shader, surface.TangentX, ShaderSemantic.None);
        RequireExpression(shader, surface.TangentZ, ShaderSemantic.None);
    }

    private static void RequirePosition(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> position)
    {
        if (!ReferenceEquals(position.Builder, shader.Graph)) throw new RenderContractException("OCEAN_SURFACE_EXPRESSION_OWNER");
        if (position.Semantic is not (ShaderSemantic.None or ShaderSemantic.WorldPosition))
            throw new RenderContractException("OCEAN_SURFACE_POSITION_SEMANTIC");
    }

    private static string PositionSuffix(ShaderSemantic semantic) => semantic == ShaderSemantic.WorldPosition ? "World" : "Numeric";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] arguments, string expression)
        => graph.EnsureNative(new(name, type, semantic, arguments, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
}
