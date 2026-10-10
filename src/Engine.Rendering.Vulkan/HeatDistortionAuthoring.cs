using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A declared, finite ellipsoidal screen distortion. This is an artistic heat plume,
/// not a refractive-index field or a combustion simulation.</summary>
public sealed record HeatDistortionOptions
{
    public Vector3 Center { get; init; } = new(0, .95f, 0);
    public Vector3 Radii { get; init; } = new(.38f, .9f, .38f);
    public float MaximumOffsetPixels { get; init; } = 1.5f;
    public float MaximumDistance { get; init; } = 1000;
    public void Validate()
    {
        if (!RenderMath.Finite(Center) || !RenderMath.Finite(Radii)
            || Center.X is < -1000000 or > 1000000 || Center.Y is < -1000000 or > 1000000 || Center.Z is < -1000000 or > 1000000
            || Radii.X is < .001f or > 1000 || Radii.Y is < .001f or > 1000 || Radii.Z is < .001f or > 1000
            || !float.IsFinite(MaximumOffsetPixels) || MaximumOffsetPixels is < 0 or > 8
            || !float.IsFinite(MaximumDistance) || MaximumDistance is < .001f or > 1000000)
            throw new RenderContractException("HEAT_DISTORTION_OPTIONS");
    }
}

public sealed class HeatDistortionComposition
{
    public RenderColor Color { get; }
    public RenderShaderDefinition Shader { get; }
    public string PassId { get; }
    public HeatDistortionOptions Options { get; }
    private readonly RenderShaderParameter<ShaderFloat> clock, strength;
    internal HeatDistortionComposition(RenderColor color, RenderShaderDefinition shader, string passId,
        HeatDistortionOptions options, RenderShaderParameter<ShaderFloat> clock, RenderShaderParameter<ShaderFloat> strength)
    { Color = color; Shader = shader; PassId = passId; Options = options; this.clock = clock; this.strength = strength; }
    public RenderShaderDefinition WithValues(float time, float amount, RenderShaderDefinition? current = null)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400 || !float.IsFinite(amount) || amount is < 0 or > 1)
            throw new RenderContractException("HEAT_DISTORTION_VALUES");
        return (current ?? Shader).WithParameter(clock, time).WithParameter(strength, amount);
    }
}

public static class HeatDistortionAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<HeatDistortionAuthoring>");
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    /// <summary>One explicit Color pass, no History. Same-view opaque Depth clips the plume on both
    /// the original and displaced ray. A nearer foreground is kept, and zero strength is identity.</summary>
    public static HeatDistortionComposition Build(RenderAuthoringComposer composer, string id,
        RenderColor input, RenderDepth depth, HeatDistortionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(depth);
        RenderCompositionDeclaration.Id(id);
        if (input.Owner != composer.Resources || depth.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        options ??= new(); options.Validate();
        var b = new RenderShaderBuilder(); var g = b.Graph;
        g.OutlineComputeValidation(); g.ReuseComputeConstantProofs();
        var uv = g.Input<ShaderFloat2>("uv"); var incoming = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var time = b.HistoryClockUniform("heatTime", 0); var strength = b.Uniform("heatStrength", 0f);
        var hdr = b.Color("heatHdr", input); var opaque = b.Depth("heatDepth", depth);
        var center = g.Constant(options.Center, ShaderSemantic.WorldPosition); var radii = g.Constant(options.Radii);
        Native(g, "heatCoefficients", ShaderValueType.Float3, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("radii", ShaderValueType.Float3)],
            "float3(dot(direction/radii,direction/radii),dot((origin-center)/radii,direction/radii),dot((origin-center)/radii,(origin-center)/radii)-1)");
        Native(g, "heatInterval", ShaderValueType.Float2, ShaderSemantic.None,
            [new("c", ShaderValueType.Float3), new("distance", ShaderValueType.Float)],
            "c.y*c.y-c.x*c.z>0&&c.x>0.00000001?float2(max(0,(-c.y-sqrt(max(c.y*c.y-c.x*c.z,0)))/c.x),max(0,min(distance,(-c.y+sqrt(max(c.y*c.y-c.x*c.z,0)))/c.x))):float2(0)");
        Native(g, "heatMask", ShaderValueType.Float, ShaderSemantic.None,
            [new("span", ShaderValueType.Float2), new("width", ShaderValueType.Float)], "saturate((span.y-span.x)/width)");
        Native(g, "heatMidpoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("span", ShaderValueType.Float2)],
            "origin+direction*((span.x+span.y)*0.5)");
        Native(g, "heatWaves", ShaderValueType.Float2, ShaderSemantic.None,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("time", ShaderValueType.Float)],
            "float2(0.55*sin(point.y*17+point.x*13-time*5.7)+0.3*sin(point.y*29-point.z*11-time*8.3)+0.15*sin(point.x*41+point.z*23+time*2.1),0.35*sin(point.y*23+point.x*19-time*7.1))");
        Native(g, "heatPixels", ShaderValueType.Float2, ShaderSemantic.None,
            [new("wave", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("scale", ShaderValueType.Float)], "wave*texel*scale");
        Native(g, "heatTapUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("corner", ShaderValueType.Float2)],
            "saturate((floor(uv/texel-0.5)+0.5+corner)*texel)");
        Native(g, "heatAlpha", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("displaced", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("incoming", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("amount", ShaderValueType.Float)], "amount==0?incoming:float4(displaced.rgb,incoming.a)");
        (ShaderExpr<ShaderFloat2> Span, ShaderExpr<ShaderFloat> Mask, ShaderExpr<ShaderFloat3> Origin, ShaderExpr<ShaderFloat3> Direction) Intersect(ShaderExpr<ShaderFloat2> q)
        {
            var ray = VolumeFogShader.Ray(g, q, g.SampleDepth(opaque, q), g.Constant(0f), g.Constant(options.MaximumDistance));
            var c = g.Call<ShaderFloat3>("heatCoefficients", Source, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction), ShaderValue.From(center), ShaderValue.From(radii));
            var span = g.Call<ShaderFloat2>("heatInterval", Source, ShaderValue.From(c), ShaderValue.From(ray.Distance));
            var mask = g.Call<ShaderFloat>("heatMask", Source, ShaderValue.From(span), ShaderValue.From(g.Constant(2 * options.Radii.X)));
            return (span, mask, ray.Origin, ray.Direction);
        }
        var original = Intersect(uv);
        var point = g.Call<ShaderFloat3>("heatMidpoint", Source, ShaderValue.From(original.Origin), ShaderValue.From(original.Direction), ShaderValue.From(original.Span));
        var wave = g.Call<ShaderFloat2>("heatWaves", Source, ShaderValue.From(point), ShaderValue.From(time.Expression));
        var scale = g.Multiply(g.Multiply(original.Mask, strength.Expression), g.Constant(options.MaximumOffsetPixels));
        var offset = g.Call<ShaderFloat2>("heatPixels", Source, ShaderValue.From(wave), ShaderValue.From(RenderViewShader.TexelSize(g)), ShaderValue.From(scale));
        var displacedUv = g.Saturate(g.Add(uv, offset));
        // Color filtering reads four texels. Protect every donor depth, including the neighboring
        // foreground tap that a single nearest-depth lookup at the displaced UV would miss.
        var donorMask = original.Mask;
        foreach (var corner in new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One })
        {
            var tap = g.Call<ShaderFloat2>("heatTapUv", Source, ShaderValue.From(displacedUv),
                ShaderValue.From(RenderViewShader.TexelSize(g)), ShaderValue.From(g.Constant(corner)));
            donorMask = g.Min(donorMask, Intersect(tap).Mask);
        }
        var rgb = g.Lerp(incoming, g.Sample(hdr, displacedUv, g.Constant(0f)), donorMask);
        var output = g.Call<ShaderFloat4>("heatAlpha", Source, ShaderValue.From(rgb), ShaderValue.From(incoming), ShaderValue.From(scale));
        var shader = b.Build("heatDistortionMain", output);
        return new(composer.Color(id, input, shader), shader, "user-" + id, options, time, strength);
    }
}
