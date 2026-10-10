using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Instantaneous surface and dPosition/dTime at fixed undeformed parameter, in world units/second.
/// This derivative is not material-water velocity, phase velocity, foam flow or a previous-frame Motion vector.
/// Tangents must differentiate the actual selected reconstruction, not a separately filtered Normal field.</summary>
public readonly record struct OceanSurfaceTemporalExpressions(OceanSurfaceExpressions Surface,
    ShaderExpr<ShaderFloat3> ParameterTimeDerivative);

/// <summary>At fixed world XZ: absolute height, spatial gradient, height rate and positive horizontal Jacobian.</summary>
public readonly record struct ShaderOceanWorldHeightMotion(ShaderExpr<ShaderFloat> Height,
    ShaderExpr<ShaderFloat2> Gradient, ShaderExpr<ShaderFloat> HeightRate, ShaderExpr<ShaderFloat> HorizontalJacobian);

/// <summary>Pure typed differential composition. No clock, buffer, pass, History or simulation feedback is allocated.</summary>
public static class OceanSurfaceTemporalAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<OceanSurfaceTemporalAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    internal static void Require(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions sample)
    {
        OceanSurfaceAuthoring.RequireCompute(shader);
        OceanSurfaceAuthoring.RequireSurface(shader, sample.Surface);
        OceanSurfaceAuthoring.RequireExpression(shader, sample.ParameterTimeDerivative, ShaderSemantic.None);
    }

    /// <summary>Convert the exact reconstruction's parametric derivative using a positive, finite XZ Jacobian.
    /// Invalid/folded mappings return the guarded GPU rejection sentinel; no flat-plane or zero-rate fallback.</summary>
    public static ShaderOceanWorldHeightMotion ToWorldHeight(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions sample)
    {
        Require(shader, sample); var g = shader.Graph;
        const string det = "(tx.x*tz.z-tz.x*tx.z)";
        const string gx = "((tx.y*tz.z-tz.y*tx.z)/(tx.x*tz.z-tz.x*tx.z))";
        const string gz = "((tz.y*tx.x-tx.y*tz.x)/(tx.x*tz.z-tz.x*tx.z))";
        const string rate = "(v.y-" + gx + "*v.x-" + gz + "*v.z)";
        const string packed = "float4(" + rate + "," + gx + "," + gz + "," + det + ")";
        Native(g, "oceanSurfaceWorldHeightMotion", ShaderValueType.Float4,
            [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3), new("v", ShaderValueType.Float3)],
            "(" + Finite("tx") + "&&" + Finite("tz") + "&&" + Finite("v") + "&&" + Finite(det)
            + "&&" + det + ">0.0&&" + Finite(packed) + "?" + packed + ":float4(asfloat(2143289344)))");
        var motion = g.Call<ShaderFloat4>("oceanSurfaceWorldHeightMotion", Source,
            ShaderValue.From(sample.Surface.TangentX), ShaderValue.From(sample.Surface.TangentZ), ShaderValue.From(sample.ParameterTimeDerivative));
        return new(g.Dot(sample.Surface.Position, g.Constant(Vector3.UnitY)),
            g.Components<ShaderFloat2>(motion, 1, 2), g.Component(motion, 0), g.Component(motion, 3));
    }

    public static ShaderExpr<ShaderFloat> FixedWorldHeightRate(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions sample)
        => ToWorldHeight(shader, sample).HeightRate;

    /// <summary>Rest, factor and its parameter-space gradient are static in time. Time-dependent taper requires an explicit additional derivative.</summary>
    public static OceanSurfaceTemporalExpressions BlendHorizontal(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> rest,
        OceanSurfaceTemporalExpressions sample, ShaderExpr<ShaderFloat> factor, ShaderExpr<ShaderFloat2> factorGradientXZ)
    {
        Require(shader, sample); var g = shader.Graph;
        var surface = OceanSurfaceAuthoring.BlendHorizontal(shader, rest, sample.Surface, factor, factorGradientXZ);
        var horizontal = g.Multiply(sample.ParameterTimeDerivative, g.Constant(new Vector3(1f, 0f, 1f)));
        var vertical = g.Multiply(sample.ParameterTimeDerivative, g.Constant(Vector3.UnitY));
        return new(surface, g.Add(g.Scale(horizontal, factor), vertical));
    }

    /// <summary>The supplied rate is at fixed WORLD XZ. The chain rule includes movement through its spatial gradient.</summary>
    public static OceanSurfaceTemporalExpressions SetWorldHeight(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions sample,
        ShaderExpr<ShaderFloat> height, ShaderExpr<ShaderFloat2> worldGradientXZ, ShaderExpr<ShaderFloat> fixedWorldHeightRate)
        => WorldHeight(shader, sample, height, worldGradientXZ, fixedWorldHeightRate, false);

    public static OceanSurfaceTemporalExpressions AddWorldHeight(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions sample,
        ShaderExpr<ShaderFloat> height, ShaderExpr<ShaderFloat2> worldGradientXZ, ShaderExpr<ShaderFloat> fixedWorldHeightRate)
        => WorldHeight(shader, sample, height, worldGradientXZ, fixedWorldHeightRate, true);

    private static OceanSurfaceTemporalExpressions WorldHeight(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions sample,
        ShaderExpr<ShaderFloat> height, ShaderExpr<ShaderFloat2> gradient, ShaderExpr<ShaderFloat> rate, bool add)
    {
        Require(shader, sample); OceanSurfaceAuthoring.RequireExpression(shader, rate, ShaderSemantic.None);
        var g = shader.Graph;
        var surface = add ? OceanSurfaceAuthoring.AddWorldHeight(shader, sample.Surface, height, gradient)
            : OceanSurfaceAuthoring.SetWorldHeight(shader, sample.Surface, height, gradient);
        // The static-height modifier already declares this guarded chain-rule kernel for each tangent.
        // A time tangent follows the identical rule; reuse that declaration instead of adding a Native.
        var chain = g.Call<ShaderFloat3>("oceanSurfaceWorldHeightTangent", Source,
            ShaderValue.From(sample.ParameterTimeDerivative), ShaderValue.From(gradient), ShaderValue.From(g.Constant(add ? 1f : 0f)));
        return new(surface, g.Add(chain, g.Scale(g.Constant(Vector3.UnitY), rate)));
    }

    /// <summary>Independent double arithmetic for a caller's exact reconstruction tangents. Rejects nonfinite and nonpositive J.</summary>
    public static float EvaluateFixedWorldHeightRate(Vector3 tangentX, Vector3 tangentZ, Vector3 parameterTimeDerivative)
    {
        static bool Valid(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        double det = (double)tangentX.X * tangentZ.Z - (double)tangentZ.X * tangentX.Z;
        if (!Valid(tangentX) || !Valid(tangentZ) || !Valid(parameterTimeDerivative) || !double.IsFinite(det) || det <= 0)
            throw new RenderContractException("OCEAN_SURFACE_TEMPORAL_JACOBIAN");
        double gx = ((double)tangentX.Y * tangentZ.Z - (double)tangentZ.Y * tangentX.Z) / det;
        double gz = ((double)tangentZ.Y * tangentX.X - (double)tangentX.Y * tangentZ.X) / det;
        float rate = (float)(parameterTimeDerivative.Y - gx * parameterTimeDerivative.X - gz * parameterTimeDerivative.Z);
        if (!float.IsFinite(rate)) throw new RenderContractException("OCEAN_SURFACE_TEMPORAL_RATE");
        return rate;
    }

    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderNativeParameter[] args, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, args, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
}
