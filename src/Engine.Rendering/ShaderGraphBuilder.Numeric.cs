using System.Runtime.CompilerServices;

namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    public const string NumericExpressionsCapability = "typed-numeric-expressions-v1";

    /// <summary>Construct a numerical vector from same-owner Float/None scalars; no coordinate or color conversion.</summary>
    public ShaderExpr<ShaderFloat2> Vector2(ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> y, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericVector<ShaderFloat2>([x, y], Source(source, file, line));
    public ShaderExpr<ShaderFloat3> Vector3(ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> y, ShaderExpr<ShaderFloat> z, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericVector<ShaderFloat3>([x, y, z], Source(source, file, line));
    public ShaderExpr<ShaderFloat4> Vector4(ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> y, ShaderExpr<ShaderFloat> z, ShaderExpr<ShaderFloat> w, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericVector<ShaderFloat4>([x, y, z, w], Source(source, file, line));
    private ShaderExpr<T> NumericVector<T>(ShaderExpr<ShaderFloat>[] values, ShaderSourceSpan source) where T : struct
    {
        var inputs = values.Select(Own).ToArray(); foreach (var input in inputs) Numerical(input);
        return Append<T>(ShaderOperation.NumericConstruct, ShaderSemantic.None, inputs.Select(input => input.Id).ToArray(), [], null, source);
    }
    public ShaderExpr<T> Components<T>(ShaderExpr<ShaderFloat2> value, params int[] components) where T : struct
        => NumericComponents<T, ShaderFloat2>(value, components);
    public ShaderExpr<T> Components<T>(ShaderExpr<ShaderFloat3> value, params int[] components) where T : struct
        => NumericComponents<T, ShaderFloat3>(value, components);
    public ShaderExpr<ShaderFloat> Component(ShaderExpr<ShaderFloat2> value, int component) => Components<ShaderFloat>(value, component);
    public ShaderExpr<ShaderFloat> Component(ShaderExpr<ShaderFloat3> value, int component) => Components<ShaderFloat>(value, component);
    private ShaderExpr<T> NumericComponents<T, TInput>(ShaderExpr<TInput> value, int[] components) where T : struct where TInput : struct
    {
        var node = Own(value); var type = ShaderTypes.Type<T>(); Numerical(node);
        int width = ShaderTypes.Components(node.Type);
        if (!ShaderTypes.Numeric(type) || components is null || components.Length != ShaderTypes.Components(type)
            || components.Any(component => component < 0 || component >= width))
            throw ShaderErrors.Fail("SHADER_COMPONENTS_INDICES", "Component indices must match the numeric output width and remain inside the input width.", node);
        return Append<T>(ShaderOperation.Components, ShaderSemantic.None, [node.Id], components.Select(component => (float)component).ToArray(), null,
            new("<ShaderGraphBuilder.Components>", Symbol: "Components"));
    }
    public ShaderExpr<T> Abs<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
        => NumericUnary(ShaderOperation.Abs, value, Source(source, file, line));
    public ShaderExpr<T> Floor<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
        => NumericUnary(ShaderOperation.Floor, value, Source(source, file, line));
    /// <summary>Componentwise x-floor(x), including negative inputs.</summary>
    public ShaderExpr<T> Frac<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
        => NumericUnary(ShaderOperation.Frac, value, Source(source, file, line));
    private ShaderExpr<T> NumericUnary<T>(ShaderOperation operation, ShaderExpr<T> value, ShaderSourceSpan source) where T : struct
    { var node = Own(value); Numerical(node); return Append<T>(operation, ShaderSemantic.None, [node.Id], [], null, source); }
    /// <summary>Componentwise min(max(value, lower), upper). Bounds have the same numeric width; no implicit broadcast.</summary>
    public ShaderExpr<T> Clamp<T>(ShaderExpr<T> value, ShaderExpr<T> lower, ShaderExpr<T> upper, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
    {
        Numerical(Own(value)); Numerical(Own(lower)); Numerical(Own(upper)); var span = Source(source, file, line);
        return Min(Max(value, lower, span), upper, span);
    }
    /// <summary>Componentwise cubic Hermite ramp: saturate((value-edge0)/(edge1-edge0)), then t*t*(3-2*t).
    /// Distinct edges are required; reversed edges produce a descending ramp. Uses the existing guarded division policy.</summary>
    public ShaderExpr<T> Smoothstep<T>(ShaderExpr<T> edge0, ShaderExpr<T> edge1, ShaderExpr<T> value, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
    {
        Numerical(Own(edge0)); Numerical(Own(edge1)); Numerical(Own(value)); var span = Source(source, file, line);
        var t = Saturate(Divide(Subtract(value, edge0, span), Subtract(edge1, edge0, span), span), span);
        var squared = Multiply(t, t, span);
        return Subtract(Scale(squared, Constant(3f, span), span), Scale(Multiply(squared, t, span), Constant(2f, span), span), span);
    }
    /// <summary>Exact scalar float equality; this is not an approximate comparison.</summary>
    public ShaderExpr<ShaderBool> Equal(ShaderExpr<ShaderFloat> a, ShaderExpr<ShaderFloat> b, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    { Numerical(Own(a)); Numerical(Own(b)); return Append<ShaderBool>(ShaderOperation.Equal, ShaderSemantic.None, [a.NodeId, b.NodeId], [], null, Source(source, file, line)); }
    public ShaderExpr<ShaderBool> Equal(ShaderExpr<ShaderBool> a, ShaderExpr<ShaderBool> b, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderBool>(ShaderOperation.Equal, ShaderSemantic.None, [Own(a).Id, Own(b).Id], [], null, Source(source, file, line));
    public ShaderExpr<ShaderBool> Not(ShaderExpr<ShaderBool> value, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderBool>(ShaderOperation.Not, ShaderSemantic.None, [Own(value).Id], [], null, Source(source, file, line));
    /// <summary>Boolean conjunction with eager operands. Use When for scoped lazy execution in Compute.</summary>
    public ShaderExpr<ShaderBool> And(ShaderExpr<ShaderBool> a, ShaderExpr<ShaderBool> b, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderBool>(ShaderOperation.And, ShaderSemantic.None, [Own(a).Id, Own(b).Id], [], null, Source(source, file, line));
    /// <summary>Boolean disjunction with eager operands. Use When for scoped lazy execution in Compute.</summary>
    public ShaderExpr<ShaderBool> Or(ShaderExpr<ShaderBool> a, ShaderExpr<ShaderBool> b, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderBool>(ShaderOperation.Or, ShaderSemantic.None, [Own(a).Id, Own(b).Id], [], null, Source(source, file, line));
    private static void Numerical(ShaderNode node)
    {
        Numeric(node);
        if (node.Semantic != ShaderSemantic.None) throw ShaderErrors.Fail("SHADER_NUMERIC_SEMANTIC", "This operation requires numerical values with semantic None; semantic conversion is never implicit.", node, "None", node.Semantic.ToString());
    }
}
