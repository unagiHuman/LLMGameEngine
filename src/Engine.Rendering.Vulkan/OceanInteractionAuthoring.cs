using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum OceanInteractionKind { Ring, Wake }

/// <summary>An authoritative game event projected into an explicitly chosen XZ plane, in world units and seconds.
/// A Wake is a finite line segment starting at Position, along Direction. It is a short analytic trail, not a Kelvin spectrum.</summary>
public sealed record OceanInteractionEvent
{
    public OceanInteractionKind Kind { get; init; }
    public Vector2 Position { get; init; }
    public Vector2 Direction { get; init; } = Vector2.UnitX;
    public float Length { get; init; } = 1;
    public float StartTime { get; init; }
    public float Amplitude { get; init; } = .1f;
    public float Wavelength { get; init; } = 1;
    public float PropagationSpeed { get; init; } = 1;
    public float Width { get; init; } = .5f;
    public float DecayRate { get; init; } = 1;
    public float Lifetime { get; init; } = 3;
}

/// <summary>The standalone field's fixed corner/size and an envelope that remains valid for all event Uniform updates.
/// MaximumHeightDisplacement bounds the sum of absolute amplitudes, including inactive queued events.</summary>
public sealed record OceanInteractionOptions
{
    public Vector2 Origin { get; init; } = new(-4);
    public Vector2 Size { get; init; } = new(8);
    public int Resolution { get; init; } = 64;
    public float MaximumHeightDisplacement { get; init; } = 1;
    public float MinimumWavelength { get; init; } = .25f;
    public float MinimumWidth { get; init; } = .25f;
    public float MaximumLifetimeSeconds { get; init; } = 10;
    public float FoamGain { get; init; } = 4;
    public long LogicalBufferBytes => (long)Resolution * Resolution * 16;
    public void Validate()
    {
        static bool Range(float v, float lo, float hi) => float.IsFinite(v) && v >= lo && v <= hi;
        if (!Range(Origin.X, -100000, 100000) || !Range(Origin.Y, -100000, 100000)
            || !Range(Size.X, .001f, 100000) || !Range(Size.Y, .001f, 100000) || Resolution is < 8 or > 256
            || !Range(MaximumHeightDisplacement, 0, 100) || !Range(MinimumWavelength, .01f, 100)
            || !Range(MinimumWidth, .01f, 100) || !Range(MaximumLifetimeSeconds, .01f, 60) || !Range(FoamGain, 0, 100))
            throw new RenderContractException("OCEAN_INTERACTION_OPTIONS");
    }
    /// <summary>Only Y changes; use the same local coordinates for these events and the generated surface.</summary>
    public RenderGeometryBounds ExpandBounds(RenderGeometryBounds original)
    {
        Validate(); original.Validate(); var padding = new Vector3(0, MaximumHeightDisplacement + .0001f, 0);
        return new(original.Minimum - padding, original.Maximum + padding);
    }
}

/// <summary>RGBA=(height,dHeight/dX,dHeight/dZ,bounded foam injection). The scalar clock is supplied by the caller.
/// Event values occupy eight fixed slots; replacing them preserves IR/Cook identity but is an appearance change.</summary>
public sealed class OceanInteractionExpressions
{
    private readonly (RenderShaderParameter<ShaderFloat4> A, RenderShaderParameter<ShaderFloat4> B, RenderShaderParameter<ShaderFloat4> C)[] parameters;
    public OceanInteractionOptions Options { get; }
    public ShaderExpr<ShaderFloat4> Signal { get; }
    public ShaderExpr<ShaderFloat> Height { get; }
    public ShaderExpr<ShaderFloat2> Gradient { get; }
    public ShaderExpr<ShaderFloat> FoamSource { get; }
    internal OceanInteractionExpressions(OceanInteractionOptions options, ShaderExpr<ShaderFloat4> signal,
        ShaderExpr<ShaderFloat> height, ShaderExpr<ShaderFloat2> gradient, ShaderExpr<ShaderFloat> source,
        (RenderShaderParameter<ShaderFloat4>, RenderShaderParameter<ShaderFloat4>, RenderShaderParameter<ShaderFloat4>)[] parameters)
    { Options = options; Signal = signal; Height = height; Gradient = gradient; FoamSource = source; this.parameters = parameters; }
    public RenderShaderDefinition WithEvents(RenderShaderDefinition shader, IReadOnlyList<OceanInteractionEvent> events)
    {
        ArgumentNullException.ThrowIfNull(shader); OceanInteractionAuthoring.ValidateEvents(events, Options);
        for (int i = 0; i < parameters.Length; i++)
        {
            var value = OceanInteractionAuthoring.Pack(i < events.Count ? events[i] : null, Options);
            shader = shader.WithParameter(parameters[i].A, value.A).WithParameter(parameters[i].B, value.B).WithParameter(parameters[i].C, value.C);
        }
        return shader;
    }
}

public sealed record OceanInteractionSurfaceModification(OceanSurfaceExpressions Surface, OceanInteractionExpressions Interaction);

/// <summary>One retained numeric Compute field. Every state update supplies the complete event snapshot and clock,
/// so subsequent ticks cannot accidentally restore an older event list. GPU data has no feedback into Simulation.</summary>
public sealed class OceanInteractionComposition
{
    public string PassId { get; }
    public RenderStorageBuffer Field { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderShaderParameter<ShaderFloat> Time { get; }
    public OceanInteractionExpressions Expressions { get; }
    public OceanInteractionOptions Options => Expressions.Options;
    internal OceanInteractionComposition(string passId, RenderStorageBuffer field, RenderShaderDefinition shader,
        RenderShaderParameter<ShaderFloat> time, OceanInteractionExpressions expressions)
    { PassId = passId; Field = field; Shader = shader; Time = time; Expressions = expressions; }
    public RenderShaderDefinition WithState(IReadOnlyList<OceanInteractionEvent> events, float seconds)
    { OceanWaveAuthoring.ValidateTime(seconds); return Expressions.WithEvents(Shader, events).WithParameter(Time, seconds); }
}

/// <summary>Finite event-driven rendering expressions: moving radial/short-trail wave packets, smooth lifetime fade,
/// exponential decay and analytic derivatives. No spray, fluid solver, physical impulses or GPU simulation authority is implied.</summary>
public static partial class OceanInteractionAuthoring
{
    public const int MaximumEvents = 8;
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<OceanInteractionAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter F(string n) => new(n, ShaderValueType.Float);
    private static ShaderNativeParameter V2(string n) => new(n, ShaderValueType.Float2);
    private static ShaderNativeParameter V3(string n, ShaderSemantic semantic = ShaderSemantic.None) => new(n, ShaderValueType.Float3, semantic);
    private static ShaderNativeParameter V4(string n) => new(n, ShaderValueType.Float4);
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    internal static void ValidateEvents(IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions options)
    {
        ArgumentNullException.ThrowIfNull(events); options.Validate();
        if (events.Count > MaximumEvents || events.Any(e => e is null)) throw new RenderContractException("OCEAN_INTERACTION_EVENTS");
        double amplitude = 0;
        foreach (var e in events)
        {
            bool Range(float v, float lo, float hi) => float.IsFinite(v) && v >= lo && v <= hi;
            if (!Enum.IsDefined(e.Kind) || !Range(e.Position.X, -100000, 100000) || !Range(e.Position.Y, -100000, 100000)
                || !float.IsFinite(e.Direction.X) || !float.IsFinite(e.Direction.Y) || !float.IsFinite(e.Direction.LengthSquared()) || e.Direction.LengthSquared() < 1e-8f
                || !Range(e.Length, .01f, 100) || !Range(e.StartTime, -86400, 86400) || !Range(e.Amplitude, -100, 100)
                || !Range(e.Wavelength, options.MinimumWavelength, 100) || !Range(e.PropagationSpeed, 0, 100)
                || !Range(e.Width, options.MinimumWidth, 100) || !Range(e.DecayRate, 0, 100) || !Range(e.Lifetime, .01f, options.MaximumLifetimeSeconds))
                throw new RenderContractException("OCEAN_INTERACTION_EVENT");
            amplitude += Math.Abs((double)e.Amplitude);
        }
        if (amplitude > options.MaximumHeightDisplacement) throw new RenderContractException("OCEAN_INTERACTION_ENVELOPE");
    }
    internal static (Vector4 A, Vector4 B, Vector4 C) Pack(OceanInteractionEvent? e, OceanInteractionOptions options)
    {
        if (e is null) return (Vector4.Zero, new(options.MinimumWavelength, 0, options.MinimumWidth, 0), new(1, 0, 0, MathF.Min(1, options.MaximumLifetimeSeconds)));
        var direction = Vector2.Normalize(e.Direction);
        return (new(e.Position.X, e.Position.Y, e.StartTime, e.Amplitude), new(e.Wavelength, e.PropagationSpeed, e.Width, e.DecayRate),
            new(direction.X, direction.Y, e.Kind == OceanInteractionKind.Ring ? 0 : e.Length, e.Lifetime));
    }

    public static OceanInteractionComposition Build(RenderAuthoringComposer composer, string id,
        IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions? options = null, float initialTime = 0)
    {
        ArgumentNullException.ThrowIfNull(composer); RenderCompositionDeclaration.Id(id);
        if (id.Length > 32) throw new RenderContractException("OCEAN_INTERACTION_ID");
        options ??= new(); ValidateEvents(events, options); OceanWaveAuthoring.ValidateTime(initialTime);
        float cell = MathF.Max(options.Size.X, options.Size.Y) / options.Resolution;
        if (options.MinimumWavelength < 2 * cell || options.MinimumWidth < cell) throw new RenderContractException("OCEAN_INTERACTION_NYQUIST");
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, id); var g = b.Graph;
        var time = b.HistoryClockUniform("oceanInteractionTime", initialTime);
        var point = g.Add(g.Constant(options.Origin), g.Multiply(g.Input<ShaderFloat2>("uv"), g.Constant(options.Size)));
        var expression = SampleExpressions(b, point, time.Expression, events, options);
        var shader = b.Build("oceanInteractionField", expression.Signal);
        var field = composer.Resources.StorageBuffer(id + "-field", new(options.Resolution, options.Resolution));
        composer.Compute(id, field, shader);
        return new("user-" + id, field, shader, time, expression);
    }

    /// <summary>Point and event coordinates are numerical XZ in the same declared plane. For custom geometry the author
    /// supplies an appropriate sampling footprint through MinimumWavelength/MinimumWidth; no hidden View input is read.</summary>
    public static OceanInteractionExpressions SampleExpressions(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> point,
        ShaderExpr<ShaderFloat> time, IReadOnlyList<OceanInteractionEvent> events,
        OceanInteractionOptions? options = null, string prefix = "oceanInteraction")
    {
        ArgumentNullException.ThrowIfNull(shader); options ??= new(); ValidateEvents(events, options);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("OCEAN_INTERACTION_SHADER_KIND");
        if (prefix is not { Length: > 0 and <= 24 } || !(char.IsAsciiLetter(prefix[0]) || prefix[0] == '_')
            || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) throw new RenderContractException("OCEAN_INTERACTION_PREFIX");
        var g = shader.Graph;
        string q = "(point-a.xy)", perp = "dot(" + q + ",float2(-c.y,c.x))";
        string core = "(b.z*0.1)", ringRadius = "sqrt(dot(" + q + "," + q + ")+" + core + "*" + core + ")";
        string wakeRadius = "sqrt((" + perp + ")*(" + perp + ")+" + core + "*" + core + ")";
        Native(g, "oceanInteractionRadius", ShaderValueType.Float3, [V2("point"), V4("a"), V4("b"), V4("c")],
            "(" + Finite("point") + "&&" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&b.z>0.0?"
            + "(c.z==0.0?float3(" + ringRadius + "," + q + "/(" + ringRadius + ")):float3(" + wakeRadius
            + ",(" + perp + ")*float2(-c.y,c.x)/(" + wakeRadius + "))):float3(" + Invalid + "))");
        string along = "dot(" + q + ",c.xy)", angle = "(3.141592653589793*(" + along + ")/max(c.z,1e-20))";
        Native(g, "oceanInteractionAlong", ShaderValueType.Float3, [V2("point"), V4("a"), V4("c")],
            "(" + Finite("point") + "&&" + Finite("a") + "&&" + Finite("c") + "?"
            + "(c.z==0.0?float3(1.0,0.0,0.0):((" + along + ")<=0.0||(" + along + ")>=c.z?float3(0.0):"
            + "float3(sin(" + angle + ")*sin(" + angle + "),(3.141592653589793/c.z)*sin(2.0*" + angle + ")*c.xy))):float3(" + Invalid + "))");
        Native(g, "oceanInteractionCheckedAge", ShaderValueType.Float,
            [V3("radius"), V4("a"), V4("b"), V4("c"), F("time"), F("maximum"), F("minimumWave"), F("minimumWidth"), F("maximumLifetime")],
            "(" + Finite("radius") + "&&" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&" + Finite("time")
            + "&&abs(time)<=86400.0&&all(abs(a.xy)<=100000.0)&&abs(a.z)<=86400.0&&abs(a.w)<=maximum"
            + "&&b.x>=minimumWave&&b.x<=100.0&&b.y>=0.0&&b.y<=100.0&&b.z>=minimumWidth&&b.z<=100.0&&b.w>=0.0&&b.w<=100.0"
            + "&&abs(dot(c.xy,c.xy)-1.0)<=0.0001&&(c.z==0.0||c.z>=0.01&&c.z<=100.0)&&c.w>=0.01&&c.w<=maximumLifetime?time-a.z:" + Invalid + ")");
        string packet = "((radius-b.y*age)/b.z)";
        string envelope = "(exp(-b.w*age-(" + packet + ")*(" + packet + "))*sin(3.141592653589793*age/c.w)*sin(3.141592653589793*age/c.w))";
        Native(g, "oceanInteractionPacket", ShaderValueType.Float2, [F("radius"), F("age"), V4("b"), V4("c")],
            "(" + Finite("age") + "?(age<=0.0||age>=c.w?float2(0.0):float2(" + envelope + ","
            + "-2.0*(" + packet + ")/b.z*" + envelope + ")):float2(" + Invalid + "))");
        string phase = "(6.283185307179586*(radius.x-b.y*age)/b.x)";
        Native(g, "oceanInteractionProfile", ShaderValueType.Float3, [V2("packet"), V3("radius"), V4("a"), V4("b"), F("age")],
            "(" + Finite("packet") + "?float3(a.w*packet.x*cos(" + phase + "),"
            + "a.w*(packet.y*cos(" + phase + ")-packet.x*6.283185307179586/b.x*sin(" + phase + ")),abs(a.w)*packet.x):float3(" + Invalid + "))");
        Native(g, "oceanInteractionEventSignal", ShaderValueType.Float4, [V3("profile"), V3("radius"), V3("along"), F("gain")],
            "(" + Finite("profile") + "&&" + Finite("radius") + "&&" + Finite("along")
            + "?float4(profile.x*along.x,profile.y*radius.yz*along.x+profile.x*along.yz,saturate(profile.z*along.x*gain)):float4(" + Invalid + "))");
        Native(g, "oceanInteractionUnion", ShaderValueType.Float4, [V4("a"), V4("b")],
            "(" + Finite("a") + "&&" + Finite("b") + "?float4(a.xyz+b.xyz,1.0-(1.0-a.w)*(1.0-b.w)):float4(" + Invalid + "))");
        Native(g, "oceanInteractionAbsoluteAmplitude", ShaderValueType.Float, [V4("a")], "abs(a.w)");
        var parameters = new (RenderShaderParameter<ShaderFloat4>, RenderShaderParameter<ShaderFloat4>, RenderShaderParameter<ShaderFloat4>)[MaximumEvents];
        var signal = g.Constant(Vector4.Zero); var amplitude = g.Constant(0f);
        for (int i = 0; i < MaximumEvents; i++)
        {
            var value = Pack(i < events.Count ? events[i] : null, options);
            var a = shader.Uniform(prefix + "A" + i, value.A); var b = shader.Uniform(prefix + "B" + i, value.B); var c = shader.Uniform(prefix + "C" + i, value.C);
            parameters[i] = (a, b, c);
            var radius = g.Call<ShaderFloat3>("oceanInteractionRadius", Source, ShaderValue.From(point), ShaderValue.From(a.Expression), ShaderValue.From(b.Expression), ShaderValue.From(c.Expression));
            var window = g.Call<ShaderFloat3>("oceanInteractionAlong", Source, ShaderValue.From(point), ShaderValue.From(a.Expression), ShaderValue.From(c.Expression));
            var age = g.Call<ShaderFloat>("oceanInteractionCheckedAge", Source, ShaderValue.From(radius), ShaderValue.From(a.Expression), ShaderValue.From(b.Expression), ShaderValue.From(c.Expression),
                ShaderValue.From(time), ShaderValue.From(g.Constant(options.MaximumHeightDisplacement)), ShaderValue.From(g.Constant(options.MinimumWavelength)),
                ShaderValue.From(g.Constant(options.MinimumWidth)), ShaderValue.From(g.Constant(options.MaximumLifetimeSeconds)));
            Native(g, "oceanInteractionRadiusScalar", ShaderValueType.Float, [V3("radius")], "radius.x");
            var radiusScalar = g.Call<ShaderFloat>("oceanInteractionRadiusScalar", Source, ShaderValue.From(radius));
            var packetValue = g.Call<ShaderFloat2>("oceanInteractionPacket", Source, ShaderValue.From(radiusScalar), ShaderValue.From(age), ShaderValue.From(b.Expression), ShaderValue.From(c.Expression));
            var profile = g.Call<ShaderFloat3>("oceanInteractionProfile", Source, ShaderValue.From(packetValue), ShaderValue.From(radius), ShaderValue.From(a.Expression), ShaderValue.From(b.Expression), ShaderValue.From(age));
            var one = g.Call<ShaderFloat4>("oceanInteractionEventSignal", Source, ShaderValue.From(profile), ShaderValue.From(radius), ShaderValue.From(window), ShaderValue.From(g.Constant(options.FoamGain)));
            signal = g.Call<ShaderFloat4>("oceanInteractionUnion", Source, ShaderValue.From(signal), ShaderValue.From(one));
            amplitude = g.Add(amplitude, g.Call<ShaderFloat>("oceanInteractionAbsoluteAmplitude", Source, ShaderValue.From(a.Expression)));
        }
        Native(g, "oceanInteractionEnvelope", ShaderValueType.Float4, [V4("v"), F("amplitude"), F("maximum")],
            "(" + Finite("v") + "&&" + Finite("amplitude") + "&&amplitude<=maximum+max(maximum,1.0)*0.000001? v:float4(" + Invalid + "))");
        signal = g.Call<ShaderFloat4>("oceanInteractionEnvelope", Source, ShaderValue.From(signal), ShaderValue.From(amplitude), ShaderValue.From(g.Constant(options.MaximumHeightDisplacement)));
        Native(g, "oceanInteractionHeight", ShaderValueType.Float, [V4("v")], "v.x");
        Native(g, "oceanInteractionGradient", ShaderValueType.Float2, [V4("v")], "v.yz");
        Native(g, "oceanInteractionSource", ShaderValueType.Float, [V4("v")], "v.w");
        return new(options, signal, g.Call<ShaderFloat>("oceanInteractionHeight", Source, ShaderValue.From(signal)),
            g.Call<ShaderFloat2>("oceanInteractionGradient", Source, ShaderValue.From(signal)),
            g.Call<ShaderFloat>("oceanInteractionSource", Source, ShaderValue.From(signal)), parameters);
    }

    /// <summary>Events are world XZ here. Pass the existing waterFoamTime expression to share the same explicit clock.
    /// Analytic injection does not reuse screen Motion or treat a deformed FFT parameter UV as a world point.</summary>
    public static ShaderExpr<ShaderFloat> WorldFoamSource(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition,
        ShaderExpr<ShaderFloat> time, IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions? options = null,
        string prefix = "oceanInteraction")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (worldPosition.Semantic != ShaderSemantic.WorldPosition) throw new RenderContractException("OCEAN_INTERACTION_WORLD_MEANING");
        Native(shader.Graph, "oceanInteractionWorldXz", ShaderValueType.Float2, [V3("point", ShaderSemantic.WorldPosition)], "point.xz");
        var point = shader.Graph.Call<ShaderFloat2>("oceanInteractionWorldXz", Source, ShaderValue.From(worldPosition));
        return SampleExpressions(shader, point, time, events, options, prefix).FoamSource;
    }

    /// <summary>Events and the authored surface use the same local XZ coordinates. Height is evaluated at the current
    /// displaced point; the chain rule changes both tangents, including an upstream choppy horizontal deformation.</summary>
    public static OceanInteractionSurfaceModification ModifySurface(RenderShaderBuilder shader, OceanSurfaceExpressions surface,
        ShaderExpr<ShaderFloat> time, IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions? options = null,
        string prefix = "oceanInteraction")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (surface.Position.Semantic != ShaderSemantic.None || surface.TangentX.Semantic != ShaderSemantic.None || surface.TangentZ.Semantic != ShaderSemantic.None)
            throw new RenderContractException("OCEAN_INTERACTION_SURFACE_MEANING");
        var g = shader.Graph;
        Native(g, "oceanInteractionLocalXz", ShaderValueType.Float2, [V3("point")], "point.xz");
        var point = g.Call<ShaderFloat2>("oceanInteractionLocalXz", Source, ShaderValue.From(surface.Position));
        var expression = SampleExpressions(shader, point, time, events, options, prefix);
        Native(g, "oceanInteractionPosition", ShaderValueType.Float3, [V3("position"), F("height")], "position+float3(0.0,height,0.0)");
        Native(g, "oceanInteractionTangent", ShaderValueType.Float3, [V3("tangent"), V2("gradient")],
            "tangent+float3(0.0,dot(tangent.xz,gradient),0.0)");
        return new(new(g.Call<ShaderFloat3>("oceanInteractionPosition", Source, ShaderValue.From(surface.Position), ShaderValue.From(expression.Height)),
            g.Call<ShaderFloat3>("oceanInteractionTangent", Source, ShaderValue.From(surface.TangentX), ShaderValue.From(expression.Gradient)),
            g.Call<ShaderFloat3>("oceanInteractionTangent", Source, ShaderValue.From(surface.TangentZ), ShaderValue.From(expression.Gradient))), expression);
    }

    /// <summary>Independent double scalar reference for numerical diagnostics, returning height/gradient/source.</summary>
    public static Vector4 Evaluate(Vector2 point, float seconds, IReadOnlyList<OceanInteractionEvent> events, OceanInteractionOptions? options = null)
    {
        options ??= new(); ValidateEvents(events, options); OceanWaveAuthoring.ValidateTime(seconds);
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) throw new RenderContractException("OCEAN_INTERACTION_POINT");
        double height = 0, gx = 0, gz = 0, source = 0;
        foreach (var e in events)
        {
            double age = (double)seconds - e.StartTime; if (age <= 0 || age >= e.Lifetime) continue;
            double x = (double)point.X - e.Position.X, z = (double)point.Y - e.Position.Y;
            double core = e.Width * .1, radius, rx, rz, window = 1, wx = 0, wz = 0;
            if (e.Kind == OceanInteractionKind.Ring)
            { radius = Math.Sqrt(x * x + z * z + core * core); rx = x / radius; rz = z / radius; }
            else
            {
                double length = Math.Sqrt((double)e.Direction.X * e.Direction.X + (double)e.Direction.Y * e.Direction.Y);
                double dx = e.Direction.X / length, dz = e.Direction.Y / length, across = -dz * x + dx * z, along = dx * x + dz * z;
                if (along <= 0 || along >= e.Length) continue;
                radius = Math.Sqrt(across * across + core * core); rx = -dz * across / radius; rz = dx * across / radius;
                double angle = Math.PI * along / e.Length; window = Math.Sin(angle) * Math.Sin(angle);
                double derivative = Math.PI / e.Length * Math.Sin(2 * angle); wx = derivative * dx; wz = derivative * dz;
            }
            double radial = radius - e.PropagationSpeed * age, packet = radial / e.Width, phase = 2 * Math.PI * radial / e.Wavelength;
            double temporal = Math.Sin(Math.PI * age / e.Lifetime);
            double envelope = Math.Exp(-e.DecayRate * age - packet * packet) * temporal * temporal;
            double one = e.Amplitude * envelope * Math.Cos(phase);
            double derivativeRadius = e.Amplitude * envelope * (-2 * packet / e.Width * Math.Cos(phase) - 2 * Math.PI / e.Wavelength * Math.Sin(phase));
            height += one * window; gx += derivativeRadius * rx * window + one * wx; gz += derivativeRadius * rz * window + one * wz;
            double injection = Math.Clamp(Math.Abs(e.Amplitude) * envelope * window * options.FoamGain, 0, 1);
            source = 1 - (1 - source) * (1 - injection);
        }
        return new((float)height, (float)gx, (float)gz, (float)source);
    }
}
