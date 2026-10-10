using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit finite Y-up receiver-height tracing domain. Mapping uses World X/Z into Origin/Size UV.
/// A height field has one Y value per X/Z; meshes with overhangs require another intersection recipe.</summary>
public sealed record WaterForwardCausticsOptions
{
    public Vector2 Origin { get; init; }
    public Vector2 Size { get; init; } = new(8);
    public float RefractiveIndex { get; init; } = 1.333f;
    public float MaximumRayDistance { get; init; } = 16;
    public int MarchSteps { get; init; } = 8;
    public int RefinementSteps { get; init; } = 8;
    public float MinimumDownward { get; init; } = .01f;
    public void Validate()
    {
        if (!float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || Origin.Length() > 1000000
            || !float.IsFinite(Size.X) || !float.IsFinite(Size.Y) || Size.X is < .001f or > 100000 || Size.Y is < .001f or > 100000
            || !float.IsFinite(RefractiveIndex) || RefractiveIndex is < 1.001f or > 2
            || !float.IsFinite(MaximumRayDistance) || MaximumRayDistance is < .001f or > 10000
            || MarchSteps is < 1 or > 32 || RefinementSteps is < 0 or > 16
            || !float.IsFinite(MinimumDownward) || MinimumDownward is < .001f or > 1)
            throw new RenderContractException("WATER_FORWARD_CAUSTICS_OPTIONS");
    }
}

/// <summary>Height callback at an explicit ray world point. Absolute world Y is finite and within ±100000.
/// Its addressing/occlusion policy and ownership are authored separately; camera Depth is not inferred.</summary>
public delegate ShaderExpr<ShaderFloat> WaterCausticsReceiverHeight(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition);

public readonly record struct ShaderWaterCausticsProjection(ShaderExpr<ShaderFloat2> TargetUv,
    ShaderExpr<ShaderFloat> OpticalPath, ShaderExpr<ShaderFloat3> RefractedDirection, ShaderExpr<ShaderBool> Hit);
public readonly record struct WaterCausticsProjection(Vector2 TargetUv, float OpticalPath, Vector3 RefractedDirection, bool Hit);

/// <summary>Forward Snell-ray mapping from water source points to an explicit receiver field. No Hessian
/// or receiver-local focusing proxy is used: additive GridSplatAuthoring determines flux concentration after mapping.
/// This height-field first-coarse-bracket recipe does not find crossings thinner than one march interval.</summary>
public static class WaterForwardCausticsAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WaterForwardCausticsAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
    private static void Require<T>(ShaderGraphBuilder g, ShaderExpr<T> value, ShaderValueType type,
        ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(value.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Forward-caustics expressions belong to the supplied builder.");
        var node = g.Node(value.NodeId);
        if (node.Type != type || node.Semantic != semantic)
            throw ShaderErrors.Fail("WATER_FORWARD_CAUSTICS_MEANING", "Forward caustics requires explicit WorldPosition, WorldNormal and WorldDirection.", node);
    }

    /// <summary>The first sampled above-to-below bracket is refined without changing source coordinates.
    /// Source point, normal, Sun and all sampled heights are checked even if no hit contributes visible mass.
    /// Misses return source-domain UV and OpticalPath=0, with Hit=false. A masked invalid input still rejects the candidate.</summary>
    public static ShaderWaterCausticsProjection ProjectToHeightfield(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> surfaceWorld, ShaderExpr<ShaderFloat3> surfaceNormal,
        ShaderExpr<ShaderFloat3> sunDirection, WaterCausticsReceiverHeight receiverHeight,
        WaterForwardCausticsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(receiverHeight);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("WATER_FORWARD_CAUSTICS_STAGE");
        options ??= new(); options.Validate(); var g = shader.Graph;
        Require(g, surfaceWorld, ShaderValueType.Float3, ShaderSemantic.WorldPosition);
        Require(g, surfaceNormal, ShaderValueType.Float3, ShaderSemantic.WorldNormal);
        Require(g, sunDirection, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        Native(g, "waterForwardCausticsRay", ShaderValueType.Float3,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("eta", ShaderValueType.Float)],
            "(" + Finite("p") + "&&all(abs(p)<=1000000.0)&&" + Finite("n") + "&&abs(dot(n,n)-1.0)<=0.001&&"
            + Finite("sun") + "&&abs(dot(sun,sun)-1.0)<=0.001?"
            + "-eta*sun-(eta*dot(n,-sun)+sqrt(max(1.0-eta*eta*(1.0-dot(n,-sun)*dot(n,-sun)),0.0)))*n:float3(" + Invalid + "))",
            ShaderSemantic.WorldDirection);
        var ray = g.Call<ShaderFloat3>("waterForwardCausticsRay", Source, ShaderValue.From(surfaceWorld), ShaderValue.From(surfaceNormal),
            ShaderValue.From(sunDirection), ShaderValue.From(g.Constant(1f / options.RefractiveIndex)));
        Native(g, "waterForwardCausticsPoint", ShaderValueType.Float3,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("t", ShaderValueType.Float)],
            "p+d*t", ShaderSemantic.WorldPosition);
        Native(g, "waterForwardCausticsHeight", ShaderValueType.Float,
            [new("h", ShaderValueType.Float)], "(" + Finite("h") + "&&abs(h)<=100000.0?h:" + Invalid + ")");
        Native(g, "waterForwardCausticsAbove", ShaderValueType.Bool,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("h", ShaderValueType.Float)], "p.y>h");
        Native(g, "waterForwardCausticsEligible", ShaderValueType.Bool,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("d", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("down", ShaderValueType.Float), new("above", ShaderValueType.Bool)],
            "above&&n.y>0.0&&sun.y>0.0&&dot(n,sun)>0.0&&d.y<=-down");
        Native(g, "waterForwardCausticsAnd", ShaderValueType.Bool,
            [new("a", ShaderValueType.Bool), new("b", ShaderValueType.Bool)], "a&&b");
        Native(g, "waterForwardCausticsNot", ShaderValueType.Bool, [new("v", ShaderValueType.Bool)], "!v");
        ShaderExpr<ShaderBool> And(ShaderExpr<ShaderBool> a, ShaderExpr<ShaderBool> b)
            => g.Call<ShaderBool>("waterForwardCausticsAnd", Source, ShaderValue.From(a), ShaderValue.From(b));
        ShaderExpr<ShaderBool> Not(ShaderExpr<ShaderBool> v)
            => g.Call<ShaderBool>("waterForwardCausticsNot", Source, ShaderValue.From(v));
        ShaderExpr<ShaderFloat3> Point(ShaderExpr<ShaderFloat> distance)
            => g.Call<ShaderFloat3>("waterForwardCausticsPoint", Source, ShaderValue.From(surfaceWorld), ShaderValue.From(ray), ShaderValue.From(distance));
        ShaderExpr<ShaderBool> Above(ShaderExpr<ShaderFloat3> point)
        {
            var value = receiverHeight(shader, point); Require(g, value, ShaderValueType.Float, ShaderSemantic.None);
            var height = g.Call<ShaderFloat>("waterForwardCausticsHeight", Source, ShaderValue.From(value));
            return g.Call<ShaderBool>("waterForwardCausticsAbove", Source, ShaderValue.From(point), ShaderValue.From(height));
        }
        var initialAbove = Above(surfaceWorld);
        var eligible = g.Call<ShaderBool>("waterForwardCausticsEligible", Source, ShaderValue.From(surfaceNormal), ShaderValue.From(sunDirection),
            ShaderValue.From(ray), ShaderValue.From(g.Constant(options.MinimumDownward)), ShaderValue.From(initialAbove));
        var found = g.Constant(false); var lower = g.Constant(0f); var upper = g.Constant(0f);
        var previousDistance = g.Constant(0f); var previousAbove = initialAbove;
        for (int i = 1; i <= options.MarchSteps; i++)
        {
            var distance = g.Constant(options.MaximumRayDistance * i / options.MarchSteps); var above = Above(Point(distance));
            var take = And(eligible, And(Not(found), And(previousAbove, Not(above))));
            lower = g.Select(take, previousDistance, lower); upper = g.Select(take, distance, upper);
            found = g.Select(take, g.Constant(true), found); previousDistance = distance; previousAbove = above;
        }
        for (int i = 0; i < options.RefinementSteps; i++)
        {
            var midpoint = g.Multiply(g.Add(lower, upper), g.Constant(.5f)); var above = Above(Point(midpoint));
            lower = g.Select(And(found, above), midpoint, lower); upper = g.Select(And(found, Not(above)), midpoint, upper);
        }
        var distanceResult = g.Select(found, upper, g.Constant(0f)); var receiver = Point(distanceResult);
        Native(g, "waterForwardCausticsUv", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("origin", ShaderValueType.Float2), new("size", ShaderValueType.Float2)],
            "(p.xz-origin)/size");
        var uv = g.Call<ShaderFloat2>("waterForwardCausticsUv", Source, ShaderValue.From(receiver),
            ShaderValue.From(g.Constant(options.Origin)), ShaderValue.From(g.Constant(options.Size)));
        return new(uv, distanceResult, ray, found);
    }

    /// <summary>Independent CPU diagnostic for the same finite ray recipe. Receiver callbacks are sampled
    /// along the forward ray and must expose the same field/addressing as GPU production.</summary>
    public static WaterCausticsProjection Evaluate(Vector3 surfaceWorld, Vector3 surfaceNormal,
        Vector3 sunDirection, Func<Vector3, float> receiverHeight, WaterForwardCausticsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(receiverHeight); options ??= new(); options.Validate();
        static bool FiniteVector(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        if (!FiniteVector(surfaceWorld) || MathF.Abs(surfaceWorld.X) > 1000000 || MathF.Abs(surfaceWorld.Y) > 1000000 || MathF.Abs(surfaceWorld.Z) > 1000000
            || !FiniteVector(surfaceNormal) || MathF.Abs(surfaceNormal.LengthSquared() - 1) > .001f
            || !FiniteVector(sunDirection) || MathF.Abs(sunDirection.LengthSquared() - 1) > .001f)
            throw new RenderContractException("WATER_FORWARD_CAUSTICS_INPUT");
        double eta = 1d / options.RefractiveIndex, dot = -Vector3.Dot(surfaceNormal, sunDirection);
        var ray = -sunDirection * (float)eta - surfaceNormal * (float)(eta * dot + Math.Sqrt(Math.Max(1 - eta * eta * (1 - dot * dot), 0)));
        bool Above(Vector3 point)
        {
            float height = receiverHeight(point);
            if (!float.IsFinite(height) || MathF.Abs(height) > 100000) throw new RenderContractException("WATER_FORWARD_CAUSTICS_HEIGHT");
            return point.Y > height;
        }
        bool initialAbove = Above(surfaceWorld), previousAbove = initialAbove;
        bool eligible = initialAbove && surfaceNormal.Y > 0 && sunDirection.Y > 0 && Vector3.Dot(surfaceNormal, sunDirection) > 0 && ray.Y <= -options.MinimumDownward;
        bool found = false; double lower = 0, upper = 0, previousDistance = 0;
        for (int i = 1; i <= options.MarchSteps; i++)
        {
            double distance = (double)options.MaximumRayDistance * i / options.MarchSteps;
            bool above = Above(surfaceWorld + ray * (float)distance);
            if (eligible && !found && previousAbove && !above) { lower = previousDistance; upper = distance; found = true; }
            previousDistance = distance; previousAbove = above;
        }
        for (int i = 0; i < options.RefinementSteps; i++)
        {
            double midpoint = (lower + upper) * .5; bool above = Above(surfaceWorld + ray * (float)midpoint);
            if (found) { if (above) lower = midpoint; else upper = midpoint; }
        }
        float result = found ? (float)upper : 0; var receiver = surfaceWorld + ray * result;
        return new(new((receiver.X - options.Origin.X) / options.Size.X, (receiver.Z - options.Origin.Y) / options.Size.Y), result, ray, found);
    }
}
