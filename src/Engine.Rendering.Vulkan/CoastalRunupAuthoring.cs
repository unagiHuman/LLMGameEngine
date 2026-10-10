using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A bounded, authored XZ/Y-up swash approximation. Heights are absolute world metres,
/// gradients are dHeight/dX,Z, and rates/flow use seconds. This is not a shallow-water solver or conserved transport.</summary>
public sealed record CoastalRunupOptions
{
    public float MeanWaterHeight { get; init; }
    public float SourceMaximumHeightDisplacement { get; init; } = 1;
    /// <summary>Component-wise absolute envelope for the source XZ height gradient.</summary>
    public float SourceMaximumSlope { get; init; } = 10;
    public float SourceMaximumHeightRate { get; init; } = 100;
    public float RunupGain { get; init; } = 2;
    public float MaximumRunupHeight { get; init; } = .6f;
    public float MaximumBackwashDepth { get; init; } = .3f;
    /// <summary>Mean-plane water depth at which the authored swash is fully selected; signed land heights are retained.</summary>
    public float CoastBlendDepth { get; init; } = .05f;
    /// <summary>At and beyond this depth the supplied offshore height and gradient are returned unchanged.</summary>
    public float OffshoreBlendDepth { get; init; } = 1;
    public Vector2 ShorewardDirection { get; init; } = Vector2.UnitY;
    public float MinimumBeachSlope { get; init; } = .02f;
    public float MaximumFlowSpeed { get; init; } = 4;
    /// <summary>Smooth contact coverage reaches one at this positive thickness. Exactly dry ground has zero contact and flow.</summary>
    public float ContactThickness { get; init; } = .015f;
    public void Validate()
    {
        static bool Range(float value, float lo, float hi) => float.IsFinite(value) && value >= lo && value <= hi;
        if (!Range(MeanWaterHeight, -100000, 100000) || !Range(SourceMaximumHeightDisplacement, 0, 100)
            || !Range(SourceMaximumSlope, 0, 100) || !Range(SourceMaximumHeightRate, 0, 1000)
            || !Range(RunupGain, 0, 20) || !Range(MaximumRunupHeight, 0, 100) || !Range(MaximumBackwashDepth, 0, 100)
            || !Range(CoastBlendDepth, 0, 100000) || !Range(OffshoreBlendDepth, .001f, 100000)
            || OffshoreBlendDepth - CoastBlendDepth < .001f
            || !float.IsFinite(ShorewardDirection.X) || !float.IsFinite(ShorewardDirection.Y)
            || MathF.Abs(ShorewardDirection.LengthSquared() - 1) > .0001f
            || !Range(MinimumBeachSlope, .0001f, 100) || !Range(MaximumFlowSpeed, 0, 1000)
            || !Range(ContactThickness, .0001f, 1)) throw new RenderContractException("COASTAL_RUNUP_OPTIONS");
    }
    /// <summary>Conservative Y envelope; original XZ bounds retain the caller's horizontal displacement envelope.
    /// These bounds apply only when geometry uses the same numerical Y-up world coordinates as the recipe.</summary>
    public RenderGeometryBounds ExpandBounds(RenderGeometryBounds original)
    {
        Validate(); original.Validate();
        float lo = MeanWaterHeight - MathF.Max(SourceMaximumHeightDisplacement, MaximumBackwashDepth);
        float hi = MeanWaterHeight + MathF.Max(SourceMaximumHeightDisplacement, MaximumRunupHeight);
        float padding = .0001f + MathF.Max(MathF.Abs(lo), MathF.Abs(hi)) * 2e-7f;
        lo -= padding; hi += padding;
        return new(new(original.Minimum.X, MathF.Min(original.Minimum.Y, lo), original.Minimum.Z),
            new(original.Maximum.X, MathF.Max(original.Maximum.Y, hi), original.Maximum.Z));
    }
}

/// <summary>Complete same-frame offshore source. HeightRate is dHeight/dTime at fixed world XZ.
/// An approximate rate derived from an explicitly authored propagation velocity remains an authored approximation.</summary>
public readonly record struct CoastalRunupWave(float Height, Vector2 Gradient, float HeightRate);
public readonly record struct ShaderCoastalRunupWave(ShaderExpr<ShaderFloat> Height,
    ShaderExpr<ShaderFloat2> Gradient, ShaderExpr<ShaderFloat> HeightRate);
public readonly record struct CoastalRunupSample(float SurfaceHeight, Vector2 HeightGradient,
    float Thickness, Vector2 Flow, float Contact, float CoastalWeight);

/// <summary>Instantaneous expressions, not History state. Signal RGBA=(absolute height, nonnegative thickness,
/// signed shoreward flow speed, contact coverage); Flow is numerical world XZ metres/second.</summary>
public sealed record ShaderCoastalRunupSample(ShaderExpr<ShaderFloat4> Signal,
    ShaderExpr<ShaderFloat> SurfaceHeight, ShaderExpr<ShaderFloat2> HeightGradient,
    ShaderExpr<ShaderFloat> Thickness, ShaderExpr<ShaderFloat2> Flow,
    ShaderExpr<ShaderFloat> Contact, ShaderExpr<ShaderFloat> CoastalWeight);

/// <summary>Stateless shared water/ground contact recipe: capped offshore excursion reaches signed land,
/// then retreats with the same source phase. No Pass, Resource, History or clock is allocated.
/// Same inputs give the same result at repeated, rewound and gapped clocks; any downstream History keeps its own clock policy.
/// The caller must share the same signed terrain interpolation and complete offshore snapshot among all consumers.</summary>
public static partial class CoastalRunupAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<CoastalRunupAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter F(string n) => new(n, ShaderValueType.Float);
    private static ShaderNativeParameter V2(string n) => new(n, ShaderValueType.Float2);
    private static ShaderNativeParameter V4(string n) => new(n, ShaderValueType.Float4);
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    /// <summary>Terrain is absolute signed height, never nonnegative bathymetry. Its XZ gradient must match its
    /// interpolation (including the current triangle on a triangulated patch). All expressions belong to shader.Graph.
    /// Finite world/terrain/source envelopes are checked on GPU; invalid data produces NaN and rejects a guarded candidate.
    /// The valid deep-water fallback is the supplied offshore source, not an implicit substitute for invalid data.</summary>
    public static ShaderCoastalRunupSample SampleExpressions(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> worldPoint, ShaderExpr<ShaderFloat> signedGroundHeight,
        ShaderExpr<ShaderFloat2> groundGradientXZ, ShaderCoastalRunupWave wave, CoastalRunupOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); options.Validate();
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("COASTAL_RUNUP_SHADER_KIND");
        var g = shader.Graph;
        string u = "saturate((limits.x-ground-blend.x)/(blend.y-blend.x))";
        string scaled = "((height-limits.x)*shape.x)";
        Native(g, "coastalRunupState", ShaderValueType.Float4,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), F("ground"), V2("groundGradient"),
                F("height"), V2("gradient"), F("rate"), V4("limits"), V4("shape"), V4("blend")],
            "(" + Finite("float4(world,ground)") + "&&" + Finite("groundGradient") + "&&" + Finite("float4(height,gradient,rate)")
            + "&&all(abs(world)<=1000000.0)&&abs(ground)<=100000.0&&all(abs(groundGradient)<=10000.0)"
            + "&&abs(height-limits.x)<=limits.y&&all(abs(gradient)<=limits.z)&&abs(rate)<=limits.w?float4("
            + "limits.x+clamp(" + scaled + ",-shape.z,shape.y),"
            + "(" + scaled + ">-shape.z&&" + scaled + "<shape.y?shape.x:0.0),"
            + "smoothstep(blend.x,blend.y,limits.x-ground),-6.0*" + u + "*(1.0-" + u + ")/(blend.y-blend.x)):float4(" + Invalid + "))");
        var limits = g.Constant(new Vector4(options.MeanWaterHeight, options.SourceMaximumHeightDisplacement,
            options.SourceMaximumSlope, options.SourceMaximumHeightRate));
        var shape = g.Constant(new Vector4(options.RunupGain, options.MaximumRunupHeight,
            options.MaximumBackwashDepth, options.ContactThickness));
        var blend = g.Constant(new Vector4(options.CoastBlendDepth, options.OffshoreBlendDepth,
            options.MinimumBeachSlope, options.MaximumFlowSpeed));
        var state = g.Call<ShaderFloat4>("coastalRunupState", Source, ShaderValue.From(worldPoint),
            ShaderValue.From(signedGroundHeight), ShaderValue.From(groundGradientXZ), ShaderValue.From(wave.Height),
            ShaderValue.From(wave.Gradient), ShaderValue.From(wave.HeightRate), ShaderValue.From(limits), ShaderValue.From(shape), ShaderValue.From(blend));
        string h = "(state.z==1.0?height:lerp(state.x,height,state.z))", thickness = "max(" + h + "-ground,0.0)";
        string contact = "smoothstep(0.0,shape.w," + thickness + ")";
        Native(g, "coastalRunupSignal", ShaderValueType.Float4,
            [V4("state"), F("ground"), V2("groundGradient"), F("height"), F("rate"), V2("direction"), V4("shape"), V4("blend")],
            "(" + Finite("state") + "&&all(abs(state)<=1000000.0)?float4(" + h + "," + thickness + ","
            + "clamp(lerp(state.y*rate,rate,state.z)/max(dot(groundGradient,direction),blend.z),-blend.w,blend.w)"
            + "*(1.0-state.z)*" + contact + "," + contact + "):float4(" + Invalid + "))");
        var direction = g.Constant(options.ShorewardDirection);
        var signal = g.Call<ShaderFloat4>("coastalRunupSignal", Source, ShaderValue.From(state), ShaderValue.From(signedGroundHeight),
            ShaderValue.From(groundGradientXZ), ShaderValue.From(wave.Height), ShaderValue.From(wave.HeightRate),
            ShaderValue.From(direction), ShaderValue.From(shape), ShaderValue.From(blend));
        Native(g, "coastalRunupGradient", ShaderValueType.Float2,
            [V4("state"), F("height"), V2("gradient"), V2("groundGradient")],
            "(state.z==1.0?gradient:lerp(state.y*gradient,gradient,state.z)+(height-state.x)*state.w*groundGradient)");
        var heightGradient = g.Call<ShaderFloat2>("coastalRunupGradient", Source, ShaderValue.From(state),
            ShaderValue.From(wave.Height), ShaderValue.From(wave.Gradient), ShaderValue.From(groundGradientXZ));
        Native(g, "coastalRunupRead", ShaderValueType.Float, [V4("v"), F("channel")],
            "(channel==0.0?v.x:(channel==1.0?v.y:(channel==2.0?v.z:v.w)))");
        ShaderExpr<ShaderFloat> Read(ShaderExpr<ShaderFloat4> value, int channel)
            => g.Call<ShaderFloat>("coastalRunupRead", Source, ShaderValue.From(value), ShaderValue.From(g.Constant((float)channel)));
        return new(signal, Read(signal, 0), heightGradient, Read(signal, 1), g.Scale(direction, Read(signal, 2)),
            Read(signal, 3), g.Subtract(g.Constant(1f), Read(state, 2)));
    }

    /// <summary>CPU reference using the same explicit envelopes. At either excursion cap the authored height derivative
    /// is defined as zero. The flow is a capped waterline-speed proxy along the authored shoreward axis.</summary>
    public static CoastalRunupSample Evaluate(Vector3 worldPoint, float signedGroundHeight, Vector2 groundGradientXZ,
        CoastalRunupWave wave, CoastalRunupOptions? options = null)
    {
        options ??= new(); options.Validate();
        static bool Bounded(float x, float max) => float.IsFinite(x) && MathF.Abs(x) <= max;
        if (!Bounded(worldPoint.X, 1000000) || !Bounded(worldPoint.Y, 1000000) || !Bounded(worldPoint.Z, 1000000)
            || !Bounded(signedGroundHeight, 100000) || !Bounded(groundGradientXZ.X, 10000) || !Bounded(groundGradientXZ.Y, 10000)
            || !Bounded(wave.Height - options.MeanWaterHeight, options.SourceMaximumHeightDisplacement)
            || !Bounded(wave.Gradient.X, options.SourceMaximumSlope) || !Bounded(wave.Gradient.Y, options.SourceMaximumSlope)
            || !Bounded(wave.HeightRate, options.SourceMaximumHeightRate)) throw new RenderContractException("COASTAL_RUNUP_SOURCE");
        double excursion = ((double)wave.Height - options.MeanWaterHeight) * options.RunupGain;
        double coastHeight = options.MeanWaterHeight + Math.Clamp(excursion, -options.MaximumBackwashDepth, options.MaximumRunupHeight);
        double gain = excursion > -options.MaximumBackwashDepth && excursion < options.MaximumRunupHeight ? options.RunupGain : 0;
        double width = (double)options.OffshoreBlendDepth - options.CoastBlendDepth;
        double u = Math.Clamp((options.MeanWaterHeight - (double)signedGroundHeight - options.CoastBlendDepth) / width, 0, 1);
        double weight = u * u * (3 - 2 * u), derivative = -6 * u * (1 - u) / width;
        double height = coastHeight * (1 - weight) + wave.Height * weight;
        var gradient = wave.Gradient * (float)(gain * (1 - weight) + weight)
            + groundGradientXZ * (float)((wave.Height - coastHeight) * derivative);
        double thickness = Math.Max(height - signedGroundHeight, 0), c = Math.Clamp(thickness / options.ContactThickness, 0, 1);
        double contact = c * c * (3 - 2 * c);
        double rate = wave.HeightRate * (gain * (1 - weight) + weight);
        double slope = Math.Max(Vector2.Dot(groundGradientXZ, options.ShorewardDirection), options.MinimumBeachSlope);
        double speed = Math.Clamp(rate / slope, -options.MaximumFlowSpeed, options.MaximumFlowSpeed) * (1 - weight) * contact;
        return new((float)height, gradient, (float)thickness, options.ShorewardDirection * (float)speed, (float)contact, (float)(1 - weight));
    }
}
