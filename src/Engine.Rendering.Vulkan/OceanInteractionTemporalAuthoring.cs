using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Original height/gradient/foam signal and metres/second at a fixed point in the authored XZ plane.
/// This derivative is not a material velocity. Both one-sided height derivatives are zero at event birth/expiry.</summary>
public readonly record struct OceanInteractionTemporalValue(Vector4 Signal, float HeightRate);

/// <summary>Numerical expressions sampled at the same fixed XZ point and event clock.
/// HeightGradient differentiates the sampled bilinear height; Signal.yz retains the interpolated analytic event gradient.</summary>
public sealed record OceanInteractionTemporalSample(ShaderExpr<ShaderFloat4> Signal, ShaderExpr<ShaderFloat> HeightRate,
    ShaderExpr<ShaderFloat2> HeightGradient);

/// <summary>The original eight event slots and clock also drive the analytic derivative; no second event snapshot is declared.</summary>
public sealed class OceanInteractionTemporalExpressions
{
    public OceanInteractionExpressions Interaction { get; }
    public OceanInteractionOptions Options => Interaction.Options;
    public ShaderExpr<ShaderFloat4> Signal => Interaction.Signal;
    public ShaderExpr<ShaderFloat> Height => Interaction.Height;
    public ShaderExpr<ShaderFloat2> Gradient => Interaction.Gradient;
    /// <summary>The direct expressions are continuous analytic events, so this equals the original analytic Gradient.</summary>
    public ShaderExpr<ShaderFloat2> HeightGradient => Interaction.Gradient;
    public ShaderExpr<ShaderFloat> FoamSource => Interaction.FoamSource;
    public ShaderExpr<ShaderFloat> HeightRate { get; }
    internal OceanInteractionTemporalExpressions(OceanInteractionExpressions interaction, ShaderExpr<ShaderFloat> heightRate)
    { Interaction = interaction; HeightRate = heightRate; }
    public RenderShaderDefinition WithEvents(RenderShaderDefinition shader, IReadOnlyList<OceanInteractionEvent> events)
        => Interaction.WithEvents(shader, events);
}

/// <summary>One retained RGBA32F 2R-by-R atlas and one Compute. Left tile preserves RGBA=(height,gradient X,gradient Z,foam);
/// right tile is (fixed-world height rate,0,0,0). Clock and complete event state are shared by both tiles.
/// The original single-tile Build is unchanged. No GPU result is authoritative Simulation state.</summary>
public sealed class OceanInteractionTemporalComposition
{
    public string PassId { get; }
    public RenderStorageBuffer Field { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderShaderParameter<ShaderFloat> Time { get; }
    public OceanInteractionTemporalExpressions Expressions { get; }
    public OceanInteractionOptions Options => Expressions.Options;
    public long LogicalBufferBytes => checked(2 * Options.LogicalBufferBytes);
    internal OceanInteractionTemporalComposition(string passId, RenderStorageBuffer field, RenderShaderDefinition shader,
        RenderShaderParameter<ShaderFloat> time, OceanInteractionTemporalExpressions expressions)
    { PassId = passId; Field = field; Shader = shader; Time = time; Expressions = expressions; }
    public RenderShaderDefinition WithState(IReadOnlyList<OceanInteractionEvent> events, float seconds)
    { OceanWaveAuthoring.ValidateTime(seconds); return Expressions.WithEvents(Shader, events).WithParameter(Time, seconds); }

    /// <summary>Clamps to each tile's own edge texel and manually mixes four nearest taps per tile.
    /// Outside the authored domain the edge value is returned; this is not event evaluation at an unbounded world point.
    /// HeightGradient uses these same four current height taps. Each clamped axis returns zero derivative, including
    /// its first/last texel centre. At interior knots the forward cell's one-sided bilinear derivative is selected.
    /// Compute uses two reusable Native declarations; Fragment retains the original reader contract.</summary>
    public OceanInteractionTemporalSample Sample(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> worldXZ,
        string prefix = "interactionTemporal")
        => OceanInteractionAuthoring.SampleTemporal(shader, this, worldXZ, prefix);
}

public static partial class OceanInteractionAuthoring
{
    private static readonly ShaderSourceSpan TemporalSource = new("<OceanInteractionTemporalAuthoring>");
    private static void TemporalNative(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, bool reader = false)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            reader ? [ShaderStage.Compute, ShaderStage.Fragment] : [ShaderStage.Compute], ["float32"])
        { Source = TemporalSource with { Symbol = name } });

    /// <summary>Opt-in temporal atlas. The ordinary Build output, hash, layout and foam channel remain unchanged.</summary>
    public static OceanInteractionTemporalComposition BuildTemporal(RenderAuthoringComposer composer, string id,
        IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions? options = null, float initialTime = 0)
    {
        ArgumentNullException.ThrowIfNull(composer); RenderCompositionDeclaration.Id(id);
        if (id.Length > 32) throw new RenderContractException("OCEAN_INTERACTION_ID");
        options ??= new(); ValidateEvents(events, options); OceanWaveAuthoring.ValidateTime(initialTime);
        float cell = MathF.Max(options.Size.X, options.Size.Y) / options.Resolution;
        if (options.MinimumWavelength < 2 * cell || options.MinimumWidth < cell)
            throw new RenderContractException("OCEAN_INTERACTION_NYQUIST");
        var builder = composer.CreateShaderBuilder(RenderShaderKind.Compute, id); var graph = builder.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        TemporalNative(graph, "oceanInteractionTemporalLocalUv", ShaderValueType.Float2, [V2("uv")],
            "(" + Finite("uv") + "&&all(uv>=0.0)&&all(uv<=1.0)?float2(frac(uv.x*2.0),uv.y):float2(" + Invalid + "))");
        var localUv = graph.Call<ShaderFloat2>("oceanInteractionTemporalLocalUv", TemporalSource, ShaderValue.From(uv));
        var point = graph.Add(graph.Constant(options.Origin), graph.Multiply(localUv, graph.Constant(options.Size)));
        var time = builder.HistoryClockUniform("oceanInteractionTime", initialTime);
        var expressions = SampleTemporalExpressions(builder, point, time.Expression, events, options);
        TemporalNative(graph, "oceanInteractionTemporalTile", ShaderValueType.Float4,
            [V2("uv"), V4("signal"), F("rate")],
            "(" + Finite("uv") + "&&" + Finite("signal") + "&&" + Finite("rate")
            + "?(uv.x<0.5?signal:float4(rate,0.0,0.0,0.0)):float4(" + Invalid + "))");
        var output = graph.Call<ShaderFloat4>("oceanInteractionTemporalTile", TemporalSource,
            ShaderValue.From(uv), ShaderValue.From(expressions.Signal), ShaderValue.From(expressions.HeightRate));
        var shader = builder.Build("oceanInteractionTemporalField", output);
        var field = composer.Resources.StorageBuffer(id + "-field", new(2 * options.Resolution, options.Resolution));
        composer.Compute(id, field, shader);
        return new("user-" + id, field, shader, time, expressions);
    }

    /// <summary>Analytic fixed-point time derivative of the same Ring/Wake packet, decay and smooth lifetime fade.
    /// Birth/expiry return zero rather than differentiating an inactive branch. This finite C1 height policy has no impulse.</summary>
    public static OceanInteractionTemporalExpressions SampleTemporalExpressions(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat2> point, ShaderExpr<ShaderFloat> time, IReadOnlyList<OceanInteractionEvent> events,
        OceanInteractionOptions? options = null, string prefix = "oceanInteraction")
    {
        var interaction = SampleExpressions(shader, point, time, events, options, prefix);
        options = interaction.Options; var graph = shader.Graph;
        string packet = "((radius-b.y*age)/b.z)", angle = "(3.141592653589793*age/c.w)";
        string decay = "exp(-b.w*age-(" + packet + ")*(" + packet + "))";
        string fade = "(sin(" + angle + ")*sin(" + angle + "))";
        string envelope = "(" + decay + "*" + fade + ")";
        string envelopeRate = "(" + decay + "*((-b.w+2.0*(" + packet + ")*b.y/b.z)*" + fade
            + "+(3.141592653589793/c.w)*sin(2.0*" + angle + ")))";
        TemporalNative(graph, "oceanInteractionTemporalPacket", ShaderValueType.Float2,
            [F("radius"), F("age"), V4("b"), V4("c")],
            "(" + Finite("age") + "?(age<=0.0||age>=c.w?float2(0.0):float2(" + envelope + "," + envelopeRate + ")):float2(" + Invalid + "))");
        string phase = "(6.283185307179586*(radius.x-b.y*age)/b.x)";
        TemporalNative(graph, "oceanInteractionTemporalRate", ShaderValueType.Float,
            [V2("packet"), V3("radius"), V4("a"), V4("b"), F("age"), V3("along")],
            "(" + Finite("packet") + "&&" + Finite("along") + "?a.w*along.x*(packet.y*cos(" + phase
            + ")+packet.x*(6.283185307179586*b.y/b.x)*sin(" + phase + ")):" + Invalid + ")");
        var rate = graph.Constant(0f);
        for (int i = 0; i < MaximumEvents; i++)
        {
            var a = shader.RequireParameter<ShaderFloat4>(prefix + "A" + i);
            var b = shader.RequireParameter<ShaderFloat4>(prefix + "B" + i);
            var c = shader.RequireParameter<ShaderFloat4>(prefix + "C" + i);
            // These are the same graph calls as SampleExpressions, sharing event slots and checked age.
            var radius = graph.Call<ShaderFloat3>("oceanInteractionRadius", Source, ShaderValue.From(point),
                ShaderValue.From(a.Expression), ShaderValue.From(b.Expression), ShaderValue.From(c.Expression));
            var along = graph.Call<ShaderFloat3>("oceanInteractionAlong", Source,
                ShaderValue.From(point), ShaderValue.From(a.Expression), ShaderValue.From(c.Expression));
            var age = graph.Call<ShaderFloat>("oceanInteractionCheckedAge", Source,
                ShaderValue.From(radius), ShaderValue.From(a.Expression), ShaderValue.From(b.Expression), ShaderValue.From(c.Expression),
                ShaderValue.From(time), ShaderValue.From(graph.Constant(options.MaximumHeightDisplacement)),
                ShaderValue.From(graph.Constant(options.MinimumWavelength)), ShaderValue.From(graph.Constant(options.MinimumWidth)),
                ShaderValue.From(graph.Constant(options.MaximumLifetimeSeconds)));
            var radial = graph.Call<ShaderFloat>("oceanInteractionRadiusScalar", Source, ShaderValue.From(radius));
            var temporal = graph.Call<ShaderFloat2>("oceanInteractionTemporalPacket", TemporalSource,
                ShaderValue.From(radial), ShaderValue.From(age), ShaderValue.From(b.Expression), ShaderValue.From(c.Expression));
            var one = graph.Call<ShaderFloat>("oceanInteractionTemporalRate", TemporalSource, ShaderValue.From(temporal),
                ShaderValue.From(radius), ShaderValue.From(a.Expression), ShaderValue.From(b.Expression), ShaderValue.From(age), ShaderValue.From(along));
            rate = graph.Add(rate, one);
        }
        return new(interaction, rate);
    }

    internal static OceanInteractionTemporalSample SampleTemporal(RenderShaderBuilder shader,
        OceanInteractionTemporalComposition composition, ShaderExpr<ShaderFloat2> worldXZ, string prefix)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(composition);
        if (prefix is not { Length: > 0 and <= 40 } || !(char.IsAsciiLetter(prefix[0]) || prefix[0] == '_')
            || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("OCEAN_INTERACTION_TEMPORAL_PREFIX");
        var graph = shader.Graph; var options = composition.Options; var field = composition.Field;
        if (field.Extent != new RenderBufferExtent(2 * options.Resolution, options.Resolution)
            || field.Format != RenderBufferFormat.Rgba32Float || field.Lifetime != RenderResourceLifetime.Retained)
            throw new RenderContractException("OCEAN_INTERACTION_TEMPORAL_FIELD");
        // Numerical component selection is an explicit Compute capability. Preserve the existing
        // Fragment reader rather than silently changing the public Sample stage contract.
        if (shader.Kind != RenderShaderKind.Compute)
            return SampleTemporalFragment(shader, composition, worldXZ, prefix);
        var uv = graph.Divide(graph.Subtract(worldXZ, graph.Constant(options.Origin), TemporalSource),
            graph.Constant(options.Size), TemporalSource);
        string texel = "clamp(uv*n-0.5,0.0,n-1.0)";
        TemporalNative(graph, "oceanInteractionTemporalMeta", ShaderValueType.Float4,
            [V2("uv"), F("n"), F("slot"), V2("corner")],
            "(" + Finite("uv") + "?float4((clamp(floor(" + texel + ")+corner,0.0,n-1.0)+0.5)/float2(2.0*n,n)"
            + "+float2(slot*0.5,0.0),frac(" + texel + ")):float4(" + Invalid + "))");
        const string gradient = "float2(uv.x*n>0.5&&uv.x*n<n-0.5?lerp(b.x-a.x,d.x-c.x,f.y)/step.x:0.0,"
            + "uv.y*n>0.5&&uv.y*n<n-0.5?lerp(c.x-a.x,d.x-b.x,f.x)/step.y:0.0)";
        string packed = "float4(" + gradient + ",rate.x,0.0)";
        TemporalNative(graph, "oceanInteractionTemporalGradientRate", ShaderValueType.Float4,
            [V4("a"), V4("b"), V4("c"), V4("d"), V4("rate"), V2("f"), V2("uv"), V2("step"), F("n")],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&" + Finite("d")
            + "&&" + Finite("rate") + "&&all(rate.yzw==0.0)&&" + Finite("f") + "&&" + Finite("uv")
            + "&&" + Finite(packed) + "?" + packed + ":float4(" + Invalid + "))");
        var binding = shader.Buffer(prefix, field, TextureFilter.Nearest, TextureAddress.Clamp);
        ShaderExpr<ShaderFloat4> Meta(int slot, Vector2 corner)
            => graph.Call<ShaderFloat4>("oceanInteractionTemporalMeta", TemporalSource,
                ShaderValue.From(uv), ShaderValue.From(graph.Constant((float)options.Resolution)),
                ShaderValue.From(graph.Constant((float)slot)), ShaderValue.From(graph.Constant(corner)));
        ShaderExpr<ShaderFloat4> Read(ShaderExpr<ShaderFloat4> tapMeta)
            => graph.Sample(binding, graph.Components<ShaderFloat2>(tapMeta, 0, 1), graph.Constant(0f));
        var meta = Meta(0, Vector2.Zero);
        var fx = graph.Component(meta, 2); var fy = graph.Component(meta, 3);
        var a = Read(meta); var b = Read(Meta(0, Vector2.UnitX));
        var c = Read(Meta(0, Vector2.UnitY)); var d = Read(Meta(0, Vector2.One));
        ShaderExpr<ShaderFloat4> Mix(ShaderExpr<ShaderFloat4> aa, ShaderExpr<ShaderFloat4> bb,
            ShaderExpr<ShaderFloat4> cc, ShaderExpr<ShaderFloat4> dd)
            => graph.Lerp(graph.Lerp(aa, bb, fx, TemporalSource), graph.Lerp(cc, dd, fx, TemporalSource), fy, TemporalSource);
        var signal = Mix(a, b, c, d);
        var temporal = Mix(Read(Meta(1, Vector2.Zero)), Read(Meta(1, Vector2.UnitX)),
            Read(Meta(1, Vector2.UnitY)), Read(Meta(1, Vector2.One)));
        var gradientRate = graph.Call<ShaderFloat4>("oceanInteractionTemporalGradientRate", TemporalSource,
            ShaderValue.From(a), ShaderValue.From(b), ShaderValue.From(c), ShaderValue.From(d), ShaderValue.From(temporal),
            ShaderValue.From(graph.Components<ShaderFloat2>(meta, 2, 3)), ShaderValue.From(uv),
            ShaderValue.From(graph.Constant(options.Size / options.Resolution)), ShaderValue.From(graph.Constant((float)options.Resolution)));
        return new(signal, graph.Component(gradientRate, 2), graph.Components<ShaderFloat2>(gradientRate, 0, 1));
    }

    private static OceanInteractionTemporalSample SampleTemporalFragment(RenderShaderBuilder shader,
        OceanInteractionTemporalComposition composition, ShaderExpr<ShaderFloat2> worldXZ, string prefix)
    {
        var graph = shader.Graph; var options = composition.Options; var field = composition.Field;
        TemporalNative(graph, "oceanInteractionTemporalWorldUv", ShaderValueType.Float2,
            [V2("point"), V2("origin"), V2("size")],
            "(" + Finite("point") + "?(point-origin)/size:float2(" + Invalid + "))", reader: true);
        var uv = graph.Call<ShaderFloat2>("oceanInteractionTemporalWorldUv", TemporalSource, ShaderValue.From(worldXZ),
            ShaderValue.From(graph.Constant(options.Origin)), ShaderValue.From(graph.Constant(options.Size)));
        string texel = "clamp(uv*n-0.5,0.0,n-1.0)";
        TemporalNative(graph, "oceanInteractionTemporalTap", ShaderValueType.Float2,
            [V2("uv"), F("n"), F("slot"), V2("corner")],
            "(" + Finite("uv") + "?(clamp(floor(" + texel + ")+corner,0.0,n-1.0)+0.5)/float2(2.0*n,n)+float2(slot*0.5,0.0):float2(" + Invalid + "))", reader: true);
        TemporalNative(graph, "oceanInteractionTemporalWeights", ShaderValueType.Float2, [V2("uv"), F("n")],
            "(" + Finite("uv") + "?frac(" + texel + "):float2(" + Invalid + "))", reader: true);
        TemporalNative(graph, "oceanInteractionTemporalMix", ShaderValueType.Float4,
            [V4("a"), V4("b"), V4("c"), V4("d"), V2("f")],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&" + Finite("d") + "&&" + Finite("f")
            + "?lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y):float4(" + Invalid + "))", reader: true);
        TemporalNative(graph, "oceanInteractionTemporalReadRate", ShaderValueType.Float, [V4("v")],
            "(" + Finite("v") + "&&all(v.yzw==0.0)?v.x:" + Invalid + ")", reader: true);
        TemporalNative(graph, "oceanInteractionTemporalHeightGradient", ShaderValueType.Float2,
            [V4("a"), V4("b"), V4("c"), V4("d"), V2("f"), V2("uv"), V2("step"), F("n")],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&" + Finite("d")
            + "&&" + Finite("f") + "&&" + Finite("uv")
            + "?float2(uv.x*n>0.5&&uv.x*n<n-0.5?lerp(b.x-a.x,d.x-c.x,f.y)/step.x:0.0,"
            + "uv.y*n>0.5&&uv.y*n<n-0.5?lerp(c.x-a.x,d.x-b.x,f.x)/step.y:0.0):float2(" + Invalid + "))", reader: true);
        var binding = shader.Buffer(prefix, field, TextureFilter.Nearest, TextureAddress.Clamp);
        var weights = graph.Call<ShaderFloat2>("oceanInteractionTemporalWeights", TemporalSource,
            ShaderValue.From(uv), ShaderValue.From(graph.Constant((float)options.Resolution)));
        ShaderExpr<ShaderFloat4> Tap(int slot, Vector2 corner)
        {
            var coordinate = graph.Call<ShaderFloat2>("oceanInteractionTemporalTap", TemporalSource,
                ShaderValue.From(uv), ShaderValue.From(graph.Constant((float)options.Resolution)),
                ShaderValue.From(graph.Constant((float)slot)), ShaderValue.From(graph.Constant(corner)));
            return graph.Sample(binding, coordinate, graph.Constant(0f));
        }
        var a = Tap(0, Vector2.Zero); var b = Tap(0, Vector2.UnitX);
        var c = Tap(0, Vector2.UnitY); var d = Tap(0, Vector2.One);
        var signal = graph.Call<ShaderFloat4>("oceanInteractionTemporalMix", TemporalSource,
            ShaderValue.From(a), ShaderValue.From(b), ShaderValue.From(c), ShaderValue.From(d), ShaderValue.From(weights));
        var temporal = graph.Call<ShaderFloat4>("oceanInteractionTemporalMix", TemporalSource,
            ShaderValue.From(Tap(1, Vector2.Zero)), ShaderValue.From(Tap(1, Vector2.UnitX)),
            ShaderValue.From(Tap(1, Vector2.UnitY)), ShaderValue.From(Tap(1, Vector2.One)), ShaderValue.From(weights));
        var gradient = graph.Call<ShaderFloat2>("oceanInteractionTemporalHeightGradient", TemporalSource,
            ShaderValue.From(a), ShaderValue.From(b), ShaderValue.From(c), ShaderValue.From(d), ShaderValue.From(weights),
            ShaderValue.From(uv), ShaderValue.From(graph.Constant(options.Size / options.Resolution)),
            ShaderValue.From(graph.Constant((float)options.Resolution)));
        return new(signal, graph.Call<ShaderFloat>("oceanInteractionTemporalReadRate", TemporalSource, ShaderValue.From(temporal)), gradient);
    }

    /// <summary>Independent double reference. Exact StartTime and expiry return zero with the inactive branch;
    /// the sin-squared fade makes both limiting derivatives zero. All event dimensions/clock use the original validation.</summary>
    public static OceanInteractionTemporalValue EvaluateTemporal(Vector2 point, float seconds,
        IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions? options = null)
    {
        options ??= new(); var signal = Evaluate(point, seconds, events, options); double rate = 0;
        foreach (var e in events)
        {
            double age = (double)seconds - e.StartTime; if (age <= 0 || age >= e.Lifetime) continue;
            double x = (double)point.X - e.Position.X, z = (double)point.Y - e.Position.Y;
            double core = e.Width * .1, radius, window = 1;
            if (e.Kind == OceanInteractionKind.Ring) radius = Math.Sqrt(x * x + z * z + core * core);
            else
            {
                double length = Math.Sqrt((double)e.Direction.X * e.Direction.X + (double)e.Direction.Y * e.Direction.Y);
                double dx = e.Direction.X / length, dz = e.Direction.Y / length;
                double across = -dz * x + dx * z, along = dx * x + dz * z;
                if (along <= 0 || along >= e.Length) continue;
                radius = Math.Sqrt(across * across + core * core);
                double angle = Math.PI * along / e.Length; window = Math.Sin(angle) * Math.Sin(angle);
            }
            double radial = radius - e.PropagationSpeed * age, packet = radial / e.Width;
            double phase = 2 * Math.PI * radial / e.Wavelength, angleTime = Math.PI * age / e.Lifetime;
            double s = Math.Sin(angleTime), fade = s * s, decay = Math.Exp(-e.DecayRate * age - packet * packet);
            double envelope = decay * fade;
            double envelopeRate = decay * ((-e.DecayRate + 2 * packet * e.PropagationSpeed / e.Width) * fade
                + Math.PI / e.Lifetime * Math.Sin(2 * angleTime));
            rate += e.Amplitude * window * (envelopeRate * Math.Cos(phase)
                + envelope * 2 * Math.PI * e.PropagationSpeed / e.Wavelength * Math.Sin(phase));
        }
        if (!double.IsFinite(rate) || Math.Abs(rate) > float.MaxValue)
            throw new RenderContractException("OCEAN_INTERACTION_TEMPORAL_NONFINITE");
        return new(signal, (float)rate);
    }
}
