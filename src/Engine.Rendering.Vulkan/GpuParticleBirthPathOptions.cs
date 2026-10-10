using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>An opt-in finite quadratic Bezier offset for the world-axis birth origin.
/// The saved emission section Origin is added to this offset before spawn noise.
/// A particle retains the offset evaluated at its birth clock, never the current clock.</summary>
public sealed record GpuParticleBirthPathOptions
{
    public float StartTime { get; init; }
    public float EndTime { get; init; } = 1;
    public Vector3 StartOffset { get; init; }
    public Vector3 ControlOffset { get; init; }
    public Vector3 EndOffset { get; init; }

    /// <summary>Clock is within 0..86400 seconds, duration .001..60 seconds,
    /// and every world-axis control-point component is within +/-1e6 metres.</summary>
    public void Validate()
    {
        static bool Time(float value) => float.IsFinite(value) && value is >= 0 and <= 86400;
        static bool Point(Vector3 value) => GpuParticleEmitterOptions.Finite(value)
            && MathF.Abs(value.X) <= 1e6f && MathF.Abs(value.Y) <= 1e6f && MathF.Abs(value.Z) <= 1e6f;
        float duration = EndTime - StartTime;
        if (!Time(StartTime) || !Time(EndTime) || !float.IsFinite(duration) || duration is < .001f or > 60
            || !Point(StartOffset) || !Point(ControlOffset) || !Point(EndOffset))
            throw new RenderContractException("GPU_PARTICLE_BIRTH_PATH_OPTIONS");
    }

    /// <summary>Evaluate the offset at a finite birth clock. Clocks outside the finite path interval clamp to its endpoints.</summary>
    public Vector3 Evaluate(float birthTime)
    {
        Validate();
        if (!float.IsFinite(birthTime) || birthTime is < 0 or > 86400)
            throw new RenderContractException("GPU_PARTICLE_BIRTH_PATH_TIME");
        if (birthTime <= StartTime) return StartOffset;
        if (birthTime >= EndTime) return EndOffset;
        float u = (birthTime - StartTime) / (EndTime - StartTime), v = 1 - u;
        return StartOffset * (v * v) + ControlOffset * (2 * u * v) + EndOffset * (u * u);
    }

    /// <summary>Conservative control-hull bounds, with a small float-arithmetic pad.
    /// Includes all clamped birth clocks; section Origin and post-birth motion are separate.</summary>
    public RenderGeometryBounds OffsetBounds
    {
        get
        {
            Validate();
            var minimum = Vector3.Min(Vector3.Min(StartOffset, ControlOffset), EndOffset);
            var maximum = Vector3.Max(Vector3.Max(StartOffset, ControlOffset), EndOffset);
            var pad = Vector3.Max(Vector3.Abs(minimum), Vector3.Abs(maximum)) * .00001f + new Vector3(.0001f);
            var lo = minimum - pad; var hi = maximum + pad;
            return new(new(MathF.BitDecrement(lo.X), MathF.BitDecrement(lo.Y), MathF.BitDecrement(lo.Z)),
                new(MathF.BitIncrement(hi.X), MathF.BitIncrement(hi.Y), MathF.BitIncrement(hi.Z)));
        }
    }
}

/// <summary>Public Compute expression for the same finite birth-clock offset. No resource or History is allocated.</summary>
public static class GpuParticleBirthPathAuthoring
{
    public static ShaderExpr<ShaderFloat3> Evaluate(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> birthTime,
        GpuParticleBirthPathOptions options)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(options); options.Validate();
        var source = new ShaderSourceSpan("<GpuParticleBirthPathAuthoring>");
        graph.EnsureNative(new("particleBirthPathU", ShaderValueType.Float, ShaderSemantic.None,
            [new("time", ShaderValueType.Float), new("interval", ShaderValueType.Float2)],
            "saturate((time-interval.x)/interval.y)", [ShaderStage.Compute], ["float32"])
            { Source = source with { Symbol = "particleBirthPathU" } });
        graph.EnsureNative(new("particleBirthPathOffset", ShaderValueType.Float3, ShaderSemantic.None,
            [new("u", ShaderValueType.Float), new("start", ShaderValueType.Float3), new("control", ShaderValueType.Float3), new("end", ShaderValueType.Float3)],
            "start*((1.0-u)*(1.0-u))+control*(2.0*u*(1.0-u))+end*(u*u)", [ShaderStage.Compute], ["float32"])
            { Source = source with { Symbol = "particleBirthPathOffset" } });
        var u = graph.Call<ShaderFloat>("particleBirthPathU", source, ShaderValue.From(birthTime),
            ShaderValue.From(graph.Constant(new Vector2(options.StartTime, options.EndTime - options.StartTime))));
        return graph.Call<ShaderFloat3>("particleBirthPathOffset", source, ShaderValue.From(u),
            ShaderValue.From(graph.Constant(options.StartOffset)), ShaderValue.From(graph.Constant(options.ControlOffset)),
            ShaderValue.From(graph.Constant(options.EndOffset)));
    }
}
