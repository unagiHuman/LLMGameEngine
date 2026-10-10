using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Finite axis-aligned world ellipsoid. Integration starts at the current View near plane,
/// ends at opaque Depth or MaximumDistance, and samples only the clipped ellipsoid interval.</summary>
public sealed record BoundedVolumeOptions
{
    public Vector3 Center { get; init; }
    public Vector3 Radii { get; init; } = Vector3.One;
    public int Steps { get; init; } = 8;
    public float MaximumDistance { get; init; } = 32;
    public float InitialClock { get; init; }
    public float InitialAmount { get; init; } = 1;

    public void Validate()
    {
        if (!RenderMath.Finite(Center) || !RenderMath.Finite(Radii)
            || Center.X is < -1000000 or > 1000000 || Center.Y is < -1000000 or > 1000000 || Center.Z is < -1000000 or > 1000000
            || Radii.X is < .001f or > 1000 || Radii.Y is < .001f or > 1000 || Radii.Z is < .001f or > 1000
            || Steps is not (8 or 16) || !float.IsFinite(MaximumDistance) || MaximumDistance is < .001f or > 1000000)
            throw new RenderContractException("BOUNDED_VOLUME_OPTIONS");
        BoundedVolumeComposition.ValidateValues(InitialClock, InitialAmount);
    }
}

/// <summary>One midpoint. LocalPosition is (WorldPosition-Center)/Radii; distances and StepLength
/// are world units. The ray direction points from the current View into the Scene.</summary>
public sealed record ShaderBoundedVolumePoint(ShaderExpr<ShaderFloat3> WorldPosition,
    ShaderExpr<ShaderFloat3> LocalPosition, ShaderExpr<ShaderFloat3> RayDirection,
    ShaderExpr<ShaderFloat> Distance, ShaderExpr<ShaderFloat> StepLength);

/// <summary>Nonnegative inverse-world-distance extinction and nonnegative linear HDR emission per
/// world distance. Emission is independent of extinction, so zero extinction permits pure emission.</summary>
public sealed record ShaderBoundedVolumeSample(ShaderExpr<ShaderFloat> Extinction,
    ShaderExpr<ShaderFloat3> EmissionPerMetre);

/// <summary>Creates pure expressions once for a retained Fold body; not a CLR per-GPU-step callback.</summary>
public delegate ShaderBoundedVolumeSample BoundedVolumeSampleBuilder(ShaderBoundedVolumePoint point);

/// <summary>Declare shared resources and values once, then return the midpoint expression factory.
/// The validated animation clock is in seconds. The engine scales extinction and emission by Amount.</summary>
public delegate BoundedVolumeSampleBuilder BoundedVolumeMediumBuilder(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat> clock);

public sealed record BoundedVolumePass(string Id, RenderShaderDefinition Definition);

/// <summary>Two ordinary public passes, one Render-extent RGBA32F record and no History. Record is
/// float4(integrated associated linear RGB, transmission). Input alpha is preserved by the composite.</summary>
public sealed class BoundedVolumeComposition
{
    public string Prefix { get; }
    public BoundedVolumeOptions Options { get; }
    public RenderColor Input { get; }
    public RenderDepth Depth { get; }
    public RenderStorageBuffer Record { get; }
    public RenderColor Color { get; }
    public BoundedVolumePass IntegratePass { get; }
    public BoundedVolumePass CompositePass { get; }
    public RenderShaderParameter<ShaderFloat> Clock { get; }
    public RenderShaderParameter<ShaderFloat> Amount { get; }

    internal BoundedVolumeComposition(string prefix, BoundedVolumeOptions options, RenderColor input,
        RenderDepth depth, RenderStorageBuffer record, RenderColor color, BoundedVolumePass integrate,
        BoundedVolumePass composite, RenderShaderParameter<ShaderFloat> clock, RenderShaderParameter<ShaderFloat> amount)
    {
        Prefix = prefix; Options = options; Input = input; Depth = depth; Record = record; Color = color;
        IntegratePass = integrate; CompositePass = composite; Clock = clock; Amount = amount;
    }

    internal static void ValidateValues(float time, float amount)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400 || !float.IsFinite(amount) || amount is < 0 or > 1)
            throw new RenderContractException("BOUNDED_VOLUME_VALUES");
    }

    /// <summary>Update the existing integration definition, without recooking or allocating History.
    /// Apply it to IntegratePass.Id using the owning composition's ordinary parameter-update API.</summary>
    public RenderShaderDefinition WithValues(float time, float amount, RenderShaderDefinition? current = null)
    {
        ValidateValues(time, amount);
        return (current ?? IntegratePass.Definition).WithParameter(Clock, time).WithParameter(Amount, amount);
    }
}

/// <summary>General bounded emission/absorption over a declared world ellipsoid. Density, flow and
/// lighting expressions belong to the game medium callback. No flame case, new ABI or renderer branch.</summary>
public static class BoundedVolumeAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<BoundedVolumeAuthoring>");
    private const string NaN = "asfloat(2143289344)";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter P(string name, ShaderValueType type, ShaderSemantic meaning = ShaderSemantic.None)
        => new(name, type, meaning);
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic meaning,
        ShaderNativeParameter[] arguments, string expression)
        => graph.EnsureNative(new(name, type, meaning, arguments, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    /// <summary>Input is a linear HDR intermediate and Depth is its explicitly declared same-View
    /// opaque Depth. Handles must share this composer; same View is the author's contract. The two
    /// passes reserve a later Target Tone pass. Camera-inside, near-plane and orthographic rays clip
    /// the actual world interval; a missed/zero interval or Amount zero preserves input RGBA exactly.
    /// Uses the existing bounded Compute Fold capability and 8 or 16 midpoint segments.</summary>
    public static BoundedVolumeComposition Build(RenderAuthoringComposer composer, string prefix,
        RenderColor input, RenderDepth depth, BoundedVolumeOptions options, BoundedVolumeMediumBuilder medium)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(depth); ArgumentNullException.ThrowIfNull(options); ArgumentNullException.ThrowIfNull(medium);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("BOUNDED_VOLUME_PREFIX");
        if (input.Owner != composer.Resources || depth.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate(); composer.Resources.RequireVolumeFogCapacity(prefix);

        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        g.OutlineComputeValidation(); g.ReuseComputeConstantProofs();
        var clock = b.HistoryClockUniform("volumeClock", options.InitialClock);
        var amount = b.Uniform("volumeAmount", options.InitialAmount);
        var sample = medium(b, clock.Expression) ?? throw new RenderContractException("BOUNDED_VOLUME_MEDIUM_REQUIRED");
        var uv = g.Input<ShaderFloat2>("uv");
        var ray = VolumeFogShader.Ray(g, uv, g.SampleDepth(b.Depth("volumeDepth", depth), uv),
            g.Constant(0f), g.Constant(options.MaximumDistance));
        var center = g.Constant(options.Center, ShaderSemantic.WorldPosition); var radii = g.Constant(options.Radii);
        var rayArgs = new[] { P("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            P("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
            P("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("radii", ShaderValueType.Float3) };
        Native(g, "boundedVolumeClosest", ShaderValueType.Float, ShaderSemantic.None, rayArgs,
            "-dot((origin-center)/radii,direction/radii)/dot(direction/radii,direction/radii)");
        var closest = g.Call<ShaderFloat>("boundedVolumeClosest", Source, ShaderValue.From(ray.Origin),
            ShaderValue.From(ray.Direction), ShaderValue.From(center), ShaderValue.From(radii));
        Native(g, "boundedVolumeHalf", ShaderValueType.Float, ShaderSemantic.None,
            [.. rayArgs, P("closest", ShaderValueType.Float)],
            "sqrt(max(0.0,(1.0-dot((origin-center+direction*closest)/radii,(origin-center+direction*closest)/radii))/dot(direction/radii,direction/radii)))");
        var half = g.Call<ShaderFloat>("boundedVolumeHalf", Source, ShaderValue.From(ray.Origin),
            ShaderValue.From(ray.Direction), ShaderValue.From(center), ShaderValue.From(radii), ShaderValue.From(closest));
        Native(g, "boundedVolumeInterval", ShaderValueType.Float2, ShaderSemantic.None,
            [P("closest", ShaderValueType.Float), P("half", ShaderValueType.Float), P("maximum", ShaderValueType.Float)],
            "float2(clamp(closest-half,0.0,maximum),clamp(closest+half,0.0,maximum))");
        var interval = g.Call<ShaderFloat2>("boundedVolumeInterval", Source, ShaderValue.From(closest), ShaderValue.From(half), ShaderValue.From(ray.Distance));
        Native(g, "boundedVolumeStep", ShaderValueType.Float, ShaderSemantic.None,
            [P("interval", ShaderValueType.Float2), P("steps", ShaderValueType.Float)], "max(0.0,interval.y-interval.x)/steps");
        var step = g.Call<ShaderFloat>("boundedVolumeStep", Source, ShaderValue.From(interval), ShaderValue.From(g.Constant((float)options.Steps)));
        Native(g, "boundedVolumeActive", ShaderValueType.Bool, ShaderSemantic.None,
            [P("step", ShaderValueType.Float), P("amount", ShaderValueType.Float)], "step>0.0&&amount>0.0");
        var active = g.Call<ShaderBool>("boundedVolumeActive", Source, ShaderValue.From(step), ShaderValue.From(amount.Expression));
        var identity = g.Constant(new Vector4(0, 0, 0, 1));
        var integrated = g.When(active, identity, () => g.FoldRange(options.Steps, identity, (index, accumulator) =>
        {
            Native(g, "boundedVolumeDistance", ShaderValueType.Float, ShaderSemantic.None,
                [P("interval", ShaderValueType.Float2), P("index", ShaderValueType.Float), P("step", ShaderValueType.Float)], "interval.x+(index+0.5)*step");
            var distance = g.Call<ShaderFloat>("boundedVolumeDistance", Source, ShaderValue.From(interval), ShaderValue.From(index), ShaderValue.From(step));
            Native(g, "boundedVolumePoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                [P("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("distance", ShaderValueType.Float)],
                "origin+direction*distance");
            var point = g.Call<ShaderFloat3>("boundedVolumePoint", Source, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction), ShaderValue.From(distance));
            Native(g, "boundedVolumeLocal", ShaderValueType.Float3, ShaderSemantic.None,
                [P("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("radii", ShaderValueType.Float3)], "(point-center)/radii");
            var local = g.Call<ShaderFloat3>("boundedVolumeLocal", Source, ShaderValue.From(point), ShaderValue.From(center), ShaderValue.From(radii));
            var value = sample(new(point, local, ray.Direction, distance, step)) ?? throw new RenderContractException("BOUNDED_VOLUME_SAMPLE_REQUIRED");
            Native(g, "boundedVolumeMedium", ShaderValueType.Float4, ShaderSemantic.None,
                [P("extinction", ShaderValueType.Float), P("emission", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
                "(" + Finite("extinction") + "&&extinction>=0.0&&" + Finite("emission") + "&&all(emission>=0.0)?float4(emission,extinction):float4(" + NaN + "))");
            var checkedMedium = g.Call<ShaderFloat4>("boundedVolumeMedium", Source, ShaderValue.From(value.Extinction), ShaderValue.From(value.EmissionPerMetre));
            Native(g, "boundedVolumeTau", ShaderValueType.Float, ShaderSemantic.None,
                [P("medium", ShaderValueType.Float4), P("amount", ShaderValueType.Float), P("step", ShaderValueType.Float)],
                "(" + Finite("medium.w*amount*step") + "?medium.w*amount*step:" + NaN + ")");
            var tau = g.Call<ShaderFloat>("boundedVolumeTau", Source, ShaderValue.From(checkedMedium), ShaderValue.From(amount.Expression), ShaderValue.From(step));
            Native(g, "boundedVolumeWeight", ShaderValueType.Float, ShaderSemantic.None,
                [P("tau", ShaderValueType.Float), P("step", ShaderValueType.Float)],
                "step*(tau<0.001?1.0+tau*(-0.5+tau*(0.16666666666666667-tau*0.041666666666666667)):(1.0-exp(-tau))/tau)");
            var weight = g.Call<ShaderFloat>("boundedVolumeWeight", Source, ShaderValue.From(tau), ShaderValue.From(step));
            Native(g, "boundedVolumeAccumulate", ShaderValueType.Float4, ShaderSemantic.None,
                [P("record", ShaderValueType.Float4), P("medium", ShaderValueType.Float4), P("amount", ShaderValueType.Float), P("weight", ShaderValueType.Float), P("tau", ShaderValueType.Float)],
                "float4(record.rgb+record.w*medium.rgb*amount*weight,record.w*exp(-tau))");
            return g.Call<ShaderFloat4>("boundedVolumeAccumulate", Source, ShaderValue.From(accumulator), ShaderValue.From(checkedMedium),
                ShaderValue.From(amount.Expression), ShaderValue.From(weight), ShaderValue.From(tau));
        }, Source), Source);
        Native(g, "boundedVolumeRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [P("record", ShaderValueType.Float4), P("distance", ShaderValueType.Float), P("clock", ShaderValueType.Float), P("amount", ShaderValueType.Float)],
            "(" + Finite("record") + "&&all(record.rgb>=0.0)&&record.w>=0.0&&record.w<=1.0&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0&&"
            + Finite("clock") + "&&clock>=0.0&&clock<=86400.0&&" + Finite("amount") + "&&amount>=0.0&&amount<=1.0?record:float4(" + NaN + "))");
        var result = g.Call<ShaderFloat4>("boundedVolumeRecord", Source, ShaderValue.From(integrated), ShaderValue.From(ray.Distance), ShaderValue.From(clock.Expression), ShaderValue.From(amount.Expression));
        g.OutlineComputeNativeFunctions("volumeFogRayLength", "boundedVolumeClosest", "boundedVolumeHalf", "boundedVolumeInterval", "boundedVolumeStep",
            "boundedVolumeActive", "boundedVolumeDistance", "boundedVolumePoint", "boundedVolumeLocal", "boundedVolumeMedium", "boundedVolumeTau",
            "boundedVolumeWeight", "boundedVolumeAccumulate", "boundedVolumeRecord");
        var integration = b.Build("boundedVolumeIntegrate", result);
        var record = composer.Resources.StorageBuffer(prefix + "-record", RenderBufferExtent.Render);
        composer.Compute(prefix + "-integrate", record, integration);

        var color = new RenderShaderBuilder(); var cg = color.Graph; var cuv = cg.Input<ShaderFloat2>("uv");
        var sampled = cg.Sample(color.Buffer("volumeRecord", record, TextureFilter.Nearest), cuv, cg.Constant(0f));
        Native(cg, "boundedVolumeComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [P("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), P("record", ShaderValueType.Float4)],
            "(" + Finite("record") + "&&all(record.rgb>=0.0)&&record.w>=0.0&&record.w<=1.0?"
            + "(all(record==float4(0.0,0.0,0.0,1.0))?color:float4(color.rgb*record.w+record.rgb,color.a)):float4(" + NaN + "))");
        var composite = color.Build("boundedVolumeCompositeColor", cg.Call<ShaderFloat4>("boundedVolumeComposite", Source,
            ShaderValue.From(cg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), ShaderValue.From(sampled)));
        var output = composer.Color(prefix + "-composite", input, composite);
        return new(prefix, options, input, depth, record, output, new("user-" + prefix + "-integrate", integration),
            new("user-" + prefix + "-composite", composite), clock, amount);
    }
}
