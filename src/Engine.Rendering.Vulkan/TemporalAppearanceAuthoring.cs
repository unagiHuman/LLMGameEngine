using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit linear HDR discrepancy thresholds. Full confidence is retained within
/// absolute + relative * max RGB magnitude tolerance, and falls to zero at RejectionMultiplier times that tolerance.</summary>
public sealed record TemporalAppearanceOptions
{
    public float AbsoluteColorTolerance { get; init; } = .035f;
    public float RelativeColorTolerance { get; init; } = .2f;
    public float RejectionMultiplier { get; init; } = 3;
    public void Validate()
    {
        if (!float.IsFinite(AbsoluteColorTolerance) || AbsoluteColorTolerance is < .000001f or > 10000
            || !float.IsFinite(RelativeColorTolerance) || RelativeColorTolerance is < 0 or > 1
            || !float.IsFinite(RejectionMultiplier) || RejectionMultiplier is <= 1 or > 100)
            throw new RenderContractException("TEMPORAL_APPEARANCE_OPTIONS");
    }
}

/// <summary>Current HDR and the exact nearest HDR donor selected by packed depth/normal/identity validation.
/// PreviousColor is the previous resolved HDR, not a separately stored raw appearance or fluid state.
/// The callback does not weaken HistoryAccepted; it only scales the author's HistoryWeight.</summary>
public sealed record TemporalSurfaceAppearanceContext(
    ShaderExpr<ShaderFloat4> CurrentColor, ShaderExpr<ShaderFloat4> PreviousColor,
    ShaderExpr<ShaderFloat2> Uv, ShaderExpr<ShaderFloat2> HistoryUv,
    ShaderExpr<ShaderFloat4> CurrentGuide, ShaderExpr<ShaderBool> HistoryAccepted);

/// <summary>Return a numerical confidence in [0,1]. Zero uses only current appearance; one preserves
/// the declared geometry-validated HistoryWeight. Invalid values fail the candidate GPU guard.</summary>
public delegate ShaderExpr<ShaderFloat> TemporalSurfaceAppearanceFactory(
    RenderShaderBuilder shader, TemporalSurfaceAppearanceContext appearance);

/// <summary>Public stateless appearance rejection expressions. No extra pass, buffer, clock or History
/// is created. HDR differences can reject changing foam/reflections even when geometric guides agree;
/// authors may multiply this confidence by their own edge/coverage policy.</summary>
public static class TemporalAppearanceAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderNativeParameter[] inputs, string expression)
        => graph.EnsureNative(new(name, ShaderValueType.Float, ShaderSemantic.None, inputs, expression,
            [ShaderStage.Compute], ["float32"]) { Source = new("<TemporalAppearanceAuthoring>", Symbol: name) });

    /// <summary>Compare all RGB channels before the normal 3x3 donor clamp. Equal colors retain full
    /// confidence. Smooth rejection handles changing foam, normal-driven highlights and illumination.
    /// Finite alpha is validated but does not participate in RGB disagreement. Negative linear HDR is allowed.</summary>
    public static ShaderExpr<ShaderFloat> ColorConfidence(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat4> currentColor, ShaderExpr<ShaderFloat4> previousColor,
        TemporalAppearanceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); options.Validate(); Stage(shader);
        var graph = shader.Graph;
        Require(graph, currentColor, ShaderValueType.Float4, ShaderSemantic.LinearColor);
        Require(graph, previousColor, ShaderValueType.Float4, ShaderSemantic.LinearColor);
        ConstantFinite(graph, currentColor); ConstantFinite(graph, previousColor);
        const string rgbMagnitude = "max(max(max(abs(c.r),abs(c.g)),abs(c.b)),max(max(abs(p.r),abs(p.g)),abs(p.b)))";
        const string scale = "max(1.0," + rgbMagnitude + ")";
        const string delta = "abs(c.rgb/scale-p.rgb/scale)";
        Native(graph, "temporalAppearanceScale", [new("c", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("p", ShaderValueType.Float4, ShaderSemantic.LinearColor)],
            "(" + Finite("c") + "&&" + Finite("p") + "?" + scale + ":" + Invalid + ")");
        var magnitude = graph.Call<ShaderFloat>("temporalAppearanceScale", null, ShaderValue.From(currentColor), ShaderValue.From(previousColor));
        Native(graph, "temporalAppearanceColorConfidence",
            [new("c", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("p", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("scale", ShaderValueType.Float), new("absolute", ShaderValueType.Float), new("relative", ShaderValueType.Float), new("reject", ShaderValueType.Float)],
            "(" + Finite("scale") + "&&scale>=1.0?1.0-smoothstep(1.0,reject,max(max((" + delta + ").r,(" + delta + ").g),(" + delta + ").b)/max(absolute/scale+relative*(" + rgbMagnitude + "/scale),1e-30)):" + Invalid + ")");
        return graph.Call<ShaderFloat>("temporalAppearanceColorConfidence", null, ShaderValue.From(currentColor), ShaderValue.From(previousColor),
            ShaderValue.From(magnitude), ShaderValue.From(graph.Constant(options.AbsoluteColorTolerance)),
            ShaderValue.From(graph.Constant(options.RelativeColorTolerance)), ShaderValue.From(graph.Constant(options.RejectionMultiplier)));
    }

    /// <summary>Explicit reactive value: zero is stable and one rejects temporal mixing.
    /// Values outside [0,1] are rejected rather than clamped or silently ignored.</summary>
    public static ShaderExpr<ShaderFloat> ReactiveConfidence(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> reactive)
    {
        ArgumentNullException.ThrowIfNull(shader); Stage(shader); var graph = shader.Graph;
        Require(graph, reactive, ShaderValueType.Float, ShaderSemantic.None); ConstantUnit(graph, reactive);
        Native(graph, "temporalAppearanceReactiveConfidence", [new("reactive", ShaderValueType.Float)],
            "(" + Finite("reactive") + "&&reactive>=0.0&&reactive<=1.0?1.0-reactive:" + Invalid + ")");
        return graph.Call<ShaderFloat>("temporalAppearanceReactiveConfidence", null, ShaderValue.From(reactive));
    }

    /// <summary>Validate confidence and scale a normal Temporal history weight. Callers can use this
    /// with the low-level public resolve as well as TemporalSurfaceHistoryAuthoring.Build.</summary>
    public static ShaderExpr<ShaderFloat> ScaleHistoryWeight(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat> historyWeight, ShaderExpr<ShaderFloat> confidence)
    {
        ArgumentNullException.ThrowIfNull(shader); Stage(shader); var graph = shader.Graph;
        Require(graph, historyWeight, ShaderValueType.Float, ShaderSemantic.None);
        Require(graph, confidence, ShaderValueType.Float, ShaderSemantic.None); ConstantUnit(graph, confidence);
        var weightNode = graph.Node(historyWeight.NodeId);
        if (weightNode.Operation == ShaderOperation.Constant && (!float.IsFinite(weightNode.Values[0])
            || weightNode.Values[0] is < 0 or > TemporalAntiAliasing.MaximumHistoryWeight))
            throw new RenderContractException("TEMPORAL_APPEARANCE_INPUT");
        Native(graph, "temporalAppearanceHistoryWeight", [new("weight", ShaderValueType.Float), new("confidence", ShaderValueType.Float)],
            "(" + Finite("weight") + "&&" + Finite("confidence") + "&&weight>=0.0&&weight<=0.95&&confidence>=0.0&&confidence<=1.0?weight*confidence:" + Invalid + ")");
        return graph.Call<ShaderFloat>("temporalAppearanceHistoryWeight", null, ShaderValue.From(historyWeight), ShaderValue.From(confidence));
    }

    /// <summary>Independent double-precision CPU diagnostic for ColorConfidence. It does not simulate
    /// texture sampling, donor validation, 3x3 clamping or accumulation.</summary>
    public static float EvaluateColorConfidence(Vector4 currentColor, Vector4 previousColor, TemporalAppearanceOptions? options = null)
    {
        options ??= new(); options.Validate();
        if (!IsFinite(currentColor) || !IsFinite(previousColor)) throw new RenderContractException("TEMPORAL_APPEARANCE_INPUT");
        double scale = Math.Max(Math.Max(Math.Abs((double)currentColor.X), Math.Abs((double)currentColor.Y)), Math.Abs((double)currentColor.Z));
        scale = Math.Max(scale, Math.Max(Math.Max(Math.Abs((double)previousColor.X), Math.Abs((double)previousColor.Y)), Math.Abs((double)previousColor.Z)));
        double difference = Math.Max(Math.Max(Math.Abs((double)currentColor.X - previousColor.X), Math.Abs((double)currentColor.Y - previousColor.Y)), Math.Abs((double)currentColor.Z - previousColor.Z));
        double ratio = difference / (options.AbsoluteColorTolerance + options.RelativeColorTolerance * scale);
        double t = Math.Clamp((ratio - 1) / (options.RejectionMultiplier - 1), 0, 1);
        return (float)(1 - t * t * (3 - 2 * t));
    }
    private static bool IsFinite(Vector4 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
    private static void Stage(RenderShaderBuilder shader)
    {
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color))
            throw new RenderContractException("TEMPORAL_APPEARANCE_STAGE");
    }
    private static void Require<T>(ShaderGraphBuilder graph, ShaderExpr<T> value, ShaderValueType type, ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(value.Builder, graph)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Appearance inputs must belong to the selected Shader graph.");
        var node = graph.Node(value.NodeId);
        if (node.Type != type || node.Semantic != semantic)
            throw ShaderErrors.Fail("TEMPORAL_APPEARANCE_MEANING", "Appearance requires linear HDR colors and numerical confidence/weight.", node);
    }
    private static void ConstantFinite<T>(ShaderGraphBuilder graph, ShaderExpr<T> value) where T : struct
    {
        var node = graph.Node(value.NodeId);
        if (node.Operation == ShaderOperation.Constant && !node.Values.All(float.IsFinite)) throw new RenderContractException("TEMPORAL_APPEARANCE_INPUT");
    }
    private static void ConstantUnit(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> value)
    {
        var node = graph.Node(value.NodeId);
        if (node.Operation == ShaderOperation.Constant && (!float.IsFinite(node.Values[0]) || node.Values[0] is < 0 or > 1))
            throw new RenderContractException("TEMPORAL_APPEARANCE_INPUT");
    }
}
