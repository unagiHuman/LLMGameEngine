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

/// <summary>Unit-normal chord-distance appearance response. PreviousNormalErrorBound is an explicit
/// Euclidean bound for the decoded old unit normal. It is subtracted to form a lower bound on change,
/// so quantization alone does not reject a stable normal. This is an appearance weight, not geometry acceptance.</summary>
public sealed record TemporalNormalAppearanceOptions
{
    public float FullConfidenceDistance { get; init; } = .01f;
    public float RejectionDistance { get; init; } = .04f;
    public float PreviousNormalErrorBound { get; init; }
    public void Validate()
    {
        if (!float.IsFinite(FullConfidenceDistance) || FullConfidenceDistance is < 0 or >= 2
            || !float.IsFinite(RejectionDistance) || RejectionDistance <= FullConfidenceDistance || RejectionDistance > 2
            || !float.IsFinite(PreviousNormalErrorBound) || PreviousNormalErrorBound is < 0 or > 2)
            throw new RenderContractException("TEMPORAL_NORMAL_APPEARANCE_OPTIONS");
    }
}

/// <summary>Explicit reflection-direction appearance policy. The response scale is derived from
/// the isotropic GGX normal-distribution half-height with alpha=perceptualRoughness squared;
/// it is an authoring heuristic, not a full BRDF lobe, energy cutoff or reprojection test.
/// PreviousNormalErrorBound bounds decoded unit-normal error; reflected direction error is at most twice that bound.</summary>
public sealed record TemporalReflectionAppearanceOptions
{
    public float FullConfidenceLobeScale { get; init; } = .5f;
    public float RejectionLobeScale { get; init; } = 2f;
    public float MinimumPerceptualRoughness { get; init; } = .02f;
    public float PreviousNormalErrorBound { get; init; }
    public void Validate()
    {
        if (!float.IsFinite(FullConfidenceLobeScale) || FullConfidenceLobeScale is < 0 or >= 8
            || !float.IsFinite(RejectionLobeScale) || RejectionLobeScale <= FullConfidenceLobeScale || RejectionLobeScale > 8
            || !float.IsFinite(MinimumPerceptualRoughness) || MinimumPerceptualRoughness is < .0001f or > 1
            || !float.IsFinite(PreviousNormalErrorBound) || PreviousNormalErrorBound is < 0 or > 2)
            throw new RenderContractException("TEMPORAL_REFLECTION_APPEARANCE_OPTIONS");
    }
}

/// <summary>Current HDR and the exact nearest HDR donor selected by packed depth/normal/identity validation.
/// PreviousColor is the previous resolved HDR, not a separately stored raw appearance or fluid state.
/// The callback does not weaken HistoryAccepted; it only scales the author's HistoryWeight.</summary>
public sealed record TemporalSurfaceAppearanceContext(
    ShaderExpr<ShaderFloat4> CurrentColor, ShaderExpr<ShaderFloat4> PreviousColor,
    ShaderExpr<ShaderFloat2> Uv, ShaderExpr<ShaderFloat2> HistoryUv,
    ShaderExpr<ShaderFloat4> CurrentGuide, ShaderExpr<ShaderBool> HistoryAccepted)
{
    /// <summary>Same nearest decoded packed donor guide; null for a recipe that does not expose one.
    /// Stored normal precision belongs to that recipe. No new read, resource or History is implied.</summary>
    public ShaderExpr<ShaderFloat4>? PreviousGuide { get; init; }
    /// <summary>Same-frame exact identity used by the donor check; null when the recipe does not expose it.</summary>
    public ShaderExpr<ShaderFloat4>? CurrentIdentity { get; init; }
    /// <summary>Existing same-owner Motion camera context, when exposed by the composition.
    /// Read prior completed View metadata without declaring another sampler or History.</summary>
    public ShaderSampled2D? MotionContext { get; init; }
}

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

    /// <summary>Compare selected current and old guide normals. Canonical background returns zero;
    /// malformed/nonfinite/depth or nonunit visible guides fail the candidate guard. Device depth is
    /// validated but not compared here: existing depth/identity/Motion acceptance remains authoritative.
    /// Confidence is 1-smoothstep(full,reject,max(unit-normal distance-oldError,0)).</summary>
    public static ShaderExpr<ShaderFloat> NormalConfidence(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat4> currentGuide, ShaderExpr<ShaderFloat4> previousGuide,
        TemporalNormalAppearanceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); options.Validate(); Stage(shader);
        var graph = shader.Graph;
        Require(graph, currentGuide, ShaderValueType.Float4, ShaderSemantic.None);
        Require(graph, previousGuide, ShaderValueType.Float4, ShaderSemantic.None);
        ConstantFinite(graph, currentGuide); ConstantFinite(graph, previousGuide);
        static string Unit(string v) => v + ".x>=0.0&&" + v + ".x<1.0&&dot(" + v + ".yzw," + v + ".yzw)>=0.99&&dot(" + v + ".yzw," + v + ".yzw)<=1.01";
        static string Valid(string v) => "(" + Unit(v) + "||all(" + v + "==float4(1.0,0.0,0.0,0.0)))";
        Native(graph, "temporalAppearanceNormalConfidence",
            [new("c", ShaderValueType.Float4), new("p", ShaderValueType.Float4), new("full", ShaderValueType.Float),
             new("reject", ShaderValueType.Float), new("error", ShaderValueType.Float)],
            "(" + Finite("c") + "&&" + Finite("p") + "&&" + Valid("c") + "&&" + Valid("p")
            + "&&" + Finite("full") + "&&" + Finite("reject") + "&&" + Finite("error")
            + "&&full>=0.0&&reject>full&&reject<=2.0&&error>=0.0&&error<=2.0?"
            + "(" + Unit("c") + "&&" + Unit("p") + "?1.0-smoothstep(full,reject,max(length(c.yzw*rsqrt(dot(c.yzw,c.yzw))"
            + "-p.yzw*rsqrt(dot(p.yzw,p.yzw)))-error,0.0)):0.0):" + Invalid + ")");
        return graph.Call<ShaderFloat>("temporalAppearanceNormalConfidence", null, ShaderValue.From(currentGuide), ShaderValue.From(previousGuide),
            ShaderValue.From(graph.Constant(options.FullConfidenceDistance)), ShaderValue.From(graph.Constant(options.RejectionDistance)),
            ShaderValue.From(graph.Constant(options.PreviousNormalErrorBound)));
    }

    /// <summary>Independent double-precision response for NormalConfidence; no reprojection, packing,
    /// donor validation or accumulation is simulated. A supplied error bound is the caller's declared contract.</summary>
    public static float EvaluateNormalConfidence(Vector4 currentGuide, Vector4 previousGuide,
        TemporalNormalAppearanceOptions? options = null)
    {
        options ??= new(); options.Validate();
        static (bool Surface, double X, double Y, double Z) Read(Vector4 guide)
        {
            if (!IsFinite(guide)) throw new RenderContractException("TEMPORAL_NORMAL_APPEARANCE_INPUT");
            if (guide == PackedTemporalSurfaceHistory.BackgroundRecord) return (false, 0, 0, 0);
            double squared = (double)guide.Y * guide.Y + (double)guide.Z * guide.Z + (double)guide.W * guide.W;
            if (guide.X is < 0 or >= 1 || squared is < .99 or > 1.01)
                throw new RenderContractException("TEMPORAL_NORMAL_APPEARANCE_INPUT");
            double reciprocal = 1 / Math.Sqrt(squared);
            return (true, guide.Y * reciprocal, guide.Z * reciprocal, guide.W * reciprocal);
        }
        var c = Read(currentGuide); var p = Read(previousGuide);
        if (!c.Surface || !p.Surface) return 0;
        double distance = Math.Sqrt((c.X-p.X)*(c.X-p.X)+(c.Y-p.Y)*(c.Y-p.Y)+(c.Z-p.Z)*(c.Z-p.Z));
        double lowerBound = Math.Max(distance - options.PreviousNormalErrorBound, 0);
        double t = Math.Clamp((lowerBound - options.FullConfidenceDistance) / (options.RejectionDistance - options.FullConfidenceDistance), 0, 1);
        return (float)(1 - t*t*(3-2*t));
    }

    /// <summary>Compare reflections of current/previous incident unit rays about the selected guide normals.
    /// The previous ray must be exactly zero when previousViewValid is false; this cold case returns zero.
    /// Canonical background also returns zero, while malformed guides, rays and roughness still fail eagerly.
    /// Roughness is the author's current filtered perceptual roughness, not a stored previous material value.</summary>
    public static ShaderExpr<ShaderFloat> ReflectionConfidence(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat4> currentGuide, ShaderExpr<ShaderFloat4> previousGuide,
        ShaderExpr<ShaderFloat3> currentIncidentDirection, ShaderExpr<ShaderFloat3> previousIncidentDirection,
        ShaderExpr<ShaderBool> previousViewValid, ShaderExpr<ShaderFloat> currentPerceptualRoughness,
        TemporalReflectionAppearanceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); options.Validate(); Stage(shader);
        var g = shader.Graph;
        Require(g, currentGuide, ShaderValueType.Float4, ShaderSemantic.None);
        Require(g, previousGuide, ShaderValueType.Float4, ShaderSemantic.None);
        Require(g, currentIncidentDirection, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        Require(g, previousIncidentDirection, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        Require(g, previousViewValid, ShaderValueType.Bool, ShaderSemantic.None);
        Require(g, currentPerceptualRoughness, ShaderValueType.Float, ShaderSemantic.None);
        ConstantFinite(g, currentGuide); ConstantFinite(g, previousGuide);
        ConstantFinite(g, currentIncidentDirection); ConstantFinite(g, previousIncidentDirection);
        ConstantUnit(g, currentPerceptualRoughness);
        const string unitGuide = "n.x>=0.0&&n.x<1.0&&dot(n.yzw,n.yzw)>=0.99&&dot(n.yzw,n.yzw)<=1.01";
        const string background = "all(n==float4(1.0,0.0,0.0,0.0))";
        const string unitRay = "dot(i,i)>=0.99&&dot(i,i)<=1.01";
        const string reflection = "i*rsqrt(dot(i,i))-2.0*dot(i*rsqrt(dot(i,i)),n.yzw*rsqrt(dot(n.yzw,n.yzw)))*n.yzw*rsqrt(dot(n.yzw,n.yzw))";
        g.EnsureNative(new("temporalAppearanceReflectedDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("n", ShaderValueType.Float4), new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("valid", ShaderValueType.Bool)],
            "(" + Finite("n") + "&&" + Finite("i") + "&&(" + unitGuide + "||" + background + ")"
            + "&&(valid?(" + unitRay + "):all(i==float3(0.0,0.0,0.0)))?"
            + "(valid&&(" + unitGuide + ")?" + reflection + ":float3(0.0,0.0,0.0)):float3(" + Invalid + "))",
            [ShaderStage.Compute], ["float32"]) { Source = new("<TemporalAppearanceAuthoring>", Symbol: "ReflectedDirection") });
        ShaderExpr<ShaderFloat3> Reflect(ShaderExpr<ShaderFloat4> normal, ShaderExpr<ShaderFloat3> ray, ShaderExpr<ShaderBool> valid)
            => g.Divide(g.Call<ShaderFloat3>("temporalAppearanceReflectedDirection", null, ShaderValue.From(normal), ShaderValue.From(ray), ShaderValue.From(valid)),
                g.Constant(Vector3.One));
        var current = Reflect(currentGuide, currentIncidentDirection, g.Constant(true));
        var previous = Reflect(previousGuide, previousIncidentDirection, previousViewValid);
        Native(g, "temporalAppearanceReflectionWidth", [new("r", ShaderValueType.Float), new("floor", ShaderValueType.Float)],
            "(" + Finite("r") + "&&" + Finite("floor") + "&&r>=0.0&&r<=1.0&&floor>=0.0001&&floor<=1.0?"
            + "2.0*sqrt(min(1.0,0.4142135623730951*pow(max(r,floor),4.0)/max(1.0-pow(max(r,floor),4.0),1e-12))):" + Invalid + ")");
        var width = g.Divide(g.Call<ShaderFloat>("temporalAppearanceReflectionWidth", null,
            ShaderValue.From(currentPerceptualRoughness), ShaderValue.From(g.Constant(options.MinimumPerceptualRoughness))), g.Constant(1f));
        Native(g, "temporalAppearanceReflectionConfidence",
            [new("c", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("p", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("width", ShaderValueType.Float), new("full", ShaderValueType.Float), new("reject", ShaderValueType.Float), new("error", ShaderValueType.Float)],
            "(" + Finite("c") + "&&" + Finite("p") + "&&" + Finite("width") + "&&" + Finite("full") + "&&" + Finite("reject") + "&&" + Finite("error")
            + "&&width>0.0&&width<=2.0&&full>=0.0&&reject>full&&reject<=8.0&&error>=0.0&&error<=2.0?"
            + "(dot(c,c)>0.0&&dot(p,p)>0.0?1.0-smoothstep(full*width,reject*width,max(length(c-p)-2.0*error,0.0)):0.0):" + Invalid + ")");
        return g.Divide(g.Call<ShaderFloat>("temporalAppearanceReflectionConfidence", null,
            ShaderValue.From(current), ShaderValue.From(previous), ShaderValue.From(width),
            ShaderValue.From(g.Constant(options.FullConfidenceLobeScale)), ShaderValue.From(g.Constant(options.RejectionLobeScale)),
            ShaderValue.From(g.Constant(options.PreviousNormalErrorBound))), g.Constant(1f));
    }

    /// <summary>Independent double-precision reflection-response diagnostic. It does not simulate sampling,
    /// donor acceptance or accumulation. PreviousViewValid=false requires the canonical zero prior ray.</summary>
    public static float EvaluateReflectionConfidence(Vector4 currentGuide, Vector4 previousGuide,
        Vector3 currentIncidentDirection, Vector3 previousIncidentDirection, bool previousViewValid,
        float currentPerceptualRoughness, TemporalReflectionAppearanceOptions? options = null)
    {
        options ??= new(); options.Validate();
        if (!float.IsFinite(currentPerceptualRoughness) || currentPerceptualRoughness is < 0 or > 1)
            throw new RenderContractException("TEMPORAL_REFLECTION_APPEARANCE_INPUT");
        static (double X, double Y, double Z) Reflect(Vector4 guide, Vector3 ray, bool valid)
        {
            if (!IsFinite(guide) || !float.IsFinite(ray.X) || !float.IsFinite(ray.Y) || !float.IsFinite(ray.Z))
                throw new RenderContractException("TEMPORAL_REFLECTION_APPEARANCE_INPUT");
            double n2 = (double)guide.Y*guide.Y+(double)guide.Z*guide.Z+(double)guide.W*guide.W;
            bool background = guide == PackedTemporalSurfaceHistory.BackgroundRecord;
            if (!background && (guide.X is < 0 or >= 1 || n2 is < .99 or > 1.01))
                throw new RenderContractException("TEMPORAL_REFLECTION_APPEARANCE_INPUT");
            double i2 = (double)ray.X*ray.X+(double)ray.Y*ray.Y+(double)ray.Z*ray.Z;
            if (valid ? i2 is < .99 or > 1.01 : ray != Vector3.Zero)
                throw new RenderContractException("TEMPORAL_REFLECTION_APPEARANCE_INPUT");
            if (!valid || background) return (0,0,0);
            double ni = 1/Math.Sqrt(n2), ii = 1/Math.Sqrt(i2);
            double x = ray.X*ii, y = ray.Y*ii, z = ray.Z*ii;
            double nx = guide.Y*ni, ny = guide.Z*ni, nz = guide.W*ni;
            double twiceDot = 2*(x*nx+y*ny+z*nz);
            return (x-twiceDot*nx,y-twiceDot*ny,z-twiceDot*nz);
        }
        var c = Reflect(currentGuide,currentIncidentDirection,true);
        var p = Reflect(previousGuide,previousIncidentDirection,previousViewValid);
        if ((c.X==0&&c.Y==0&&c.Z==0)||(p.X==0&&p.Y==0&&p.Z==0)) return 0;
        double r = Math.Max(currentPerceptualRoughness,options.MinimumPerceptualRoughness);
        double a2 = r*r*r*r;
        double halfAngle = Math.Asin(Math.Sqrt(Math.Min(1,(Math.Sqrt(2)-1)*a2/Math.Max(1-a2,1e-12))));
        double width = 2*Math.Sin(halfAngle);
        double difference = Math.Sqrt((c.X-p.X)*(c.X-p.X)+(c.Y-p.Y)*(c.Y-p.Y)+(c.Z-p.Z)*(c.Z-p.Z));
        double lower = Math.Max(difference-2*options.PreviousNormalErrorBound,0);
        double full = options.FullConfidenceLobeScale*width, reject = options.RejectionLobeScale*width;
        double t = Math.Clamp((lower-full)/(reject-full),0,1);
        return (float)(1-t*t*(3-2*t));
    }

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
