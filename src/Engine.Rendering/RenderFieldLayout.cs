using System.Numerics;

namespace Engine.Rendering;

/// <summary>A world-coordinate knot and the integer sample index at that knot.</summary>
public readonly record struct RenderFieldAxisKnot(float Position, int SampleIndex);

/// <summary>Finite, strictly increasing piecewise-linear world/sample coordinates.
/// Samples describe points, not cell edges. No camera or renderer extent is implicit.</summary>
public sealed class RenderFieldAxis
{
    public const int MaximumKnots = 16;
    private readonly RenderFieldAxisKnot[] knots;
    public RenderFieldAxisKnot[] Knots => [.. knots];
    public int SampleCount => checked(knots[^1].SampleIndex + 1);
    public float Minimum => knots[0].Position;
    public float Maximum => knots[^1].Position;
    public RenderFieldAxis(params RenderFieldAxisKnot[] knots)
    {
        ArgumentNullException.ThrowIfNull(knots);
        if (knots.Length is < 2 or > MaximumKnots || knots[0].SampleIndex != 0)
            throw new RenderContractException("FIELD_AXIS_KNOTS");
        this.knots = [.. knots];
        for (int i = 0; i < this.knots.Length; i++)
        {
            var knot = this.knots[i];
            if (!float.IsFinite(knot.Position) || knot.SampleIndex is < 0 or > 16777214)
                throw new RenderContractException("FIELD_AXIS_KNOTS");
            if (i == 0) continue;
            var previous = this.knots[i - 1];
            float size = knot.Position - previous.Position;
            float step = (knot.SampleIndex - previous.SampleIndex) / size;
            if (knot.SampleIndex <= previous.SampleIndex || !float.IsFinite(size) || size <= 0
                || !float.IsFinite(step) || step <= 0 || !float.IsFinite(1 / step))
                throw new RenderContractException("FIELD_AXIS_KNOTS");
        }
    }
    public static RenderFieldAxis Uniform(float minimum, float maximum, int samples)
    {
        if (samples < 2) throw new RenderContractException("FIELD_AXIS_SAMPLES");
        return new(new(minimum, 0), new(maximum, checked(samples - 1)));
    }
    /// <summary>Clamp outside the declared world domain. This does not clear transported values.</summary>
    public float ToSample(float position)
    {
        if (!float.IsFinite(position)) throw new RenderContractException("FIELD_COORDINATE_FINITE");
        position = Math.Clamp(position, Minimum, Maximum);
        int segment = 0;
        while (segment + 2 < knots.Length && position >= knots[segment + 1].Position) segment++;
        var a = knots[segment]; var b = knots[segment + 1];
        return Math.Clamp(a.SampleIndex + (position - a.Position) * ((b.SampleIndex - a.SampleIndex) / (b.Position - a.Position)), 0, SampleCount - 1);
    }
    public float ToWorld(float sampleIndex)
    {
        if (!float.IsFinite(sampleIndex)) throw new RenderContractException("FIELD_COORDINATE_FINITE");
        sampleIndex = Math.Clamp(sampleIndex, 0, SampleCount - 1);
        int segment = 0;
        while (segment + 2 < knots.Length && sampleIndex >= knots[segment + 1].SampleIndex) segment++;
        var a = knots[segment]; var b = knots[segment + 1];
        return a.Position + (sampleIndex - a.SampleIndex) * ((b.Position - a.Position) / (b.SampleIndex - a.SampleIndex));
    }
}

public sealed record RenderFieldDomain2D
{
    public RenderFieldAxis X { get; }
    public RenderFieldAxis Y { get; }
    public RenderFieldDomain2D(RenderFieldAxis x, RenderFieldAxis y)
    { ArgumentNullException.ThrowIfNull(x); ArgumentNullException.ThrowIfNull(y); X = x; Y = y; }
    public Vector2 ToSample(Vector2 world) => new(X.ToSample(world.X), Y.ToSample(world.Y));
    public Vector2 ToWorld(Vector2 sampleIndex) => new(X.ToWorld(sampleIndex.X), Y.ToWorld(sampleIndex.Y));
}

/// <summary>A numeric RGBA record projection. Channel meaning belongs to the author;
/// this declaration grants no implicit color or world-space conversion.</summary>
public abstract class RenderFieldChannel
{
    private readonly int[] components;
    public string Name { get; }
    public ShaderValueType Type { get; }
    public int[] Components => [.. components];
    protected RenderFieldChannel(string name, ShaderValueType type, int[] components)
    {
        int count = type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => 0 };
        if (!RenderFieldNames.Valid(name) || components is null || count == 0 || components.Length != count
            || components.Any(c => c is < 0 or > 3)) throw new RenderContractException("FIELD_CHANNEL_CONTRACT");
        Name = name; Type = type; this.components = [.. components];
    }
}

public sealed class RenderFieldChannel<T> : RenderFieldChannel where T : struct
{
    public RenderFieldChannel(string name, params int[] components)
        : base(name, ShaderComponentPort.Value<T>(name).Type, components) { }
}

public sealed class RenderFieldSlot
{
    private readonly RenderFieldChannel[] channels;
    public string Name { get; }
    public RenderFieldChannel[] Channels => [.. channels];
    public RenderFieldSlot(string name, params RenderFieldChannel[] channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (!RenderFieldNames.Valid(name) || channels.Length > 64 || channels.Any(c => c is null)
            || channels.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != channels.Length)
            throw new RenderContractException("FIELD_SLOT_CONTRACT");
        Name = name; this.channels = [.. channels];
    }
    public RenderFieldChannel<T> Channel<T>(string name) where T : struct
        => channels.FirstOrDefault(c => c.Name == name) as RenderFieldChannel<T>
            ?? throw new RenderContractException("FIELD_CHANNEL_TYPE_OR_NAME");
    public bool Contains(RenderFieldChannel channel) => channels.Any(c => ReferenceEquals(c, channel));
}

/// <summary>Named contiguous RGBA32Float row records over one explicit world domain.
/// This is CPU authoring metadata, not a new Shader ABI. Backend extent/capability limits
/// are checked when binding. Clamp sampling is explicit; no world wrap/clear is implied.</summary>
public sealed class RenderFieldLayout
{
    private readonly RenderFieldSlot[] slots;
    public RenderFieldDomain2D Domain { get; }
    public RenderFieldSlot[] Slots => [.. slots];
    public int Width => Domain.X.SampleCount;
    public int SliceHeight => Domain.Y.SampleCount;
    public int SlotCount => slots.Length;
    public int Height => checked(SliceHeight * SlotCount);
    /// <summary>Inset in source texels before adding the half-texel centre. Only Y needs
    /// this guard between row slices. World/sample conversion keeps its exact declared
    /// endpoints; this explicit guard affects sampling UV only.</summary>
    public float SliceBorderInsetTexels { get; }
    public long LogicalBytes => checked((long)Width * Height * 16);
    public RenderFieldLayout(RenderFieldDomain2D domain, RenderFieldSlot[] slots, float sliceBorderInsetTexels = .001f)
    {
        ArgumentNullException.ThrowIfNull(domain); ArgumentNullException.ThrowIfNull(slots);
        if (slots.Length is < 1 or > 64 || slots.Any(s => s is null)
            || slots.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count() != slots.Length
            || !float.IsFinite(sliceBorderInsetTexels) || sliceBorderInsetTexels is < 0 or > .25f)
            throw new RenderContractException("FIELD_LAYOUT_CONTRACT");
        Domain = domain; this.slots = [.. slots]; SliceBorderInsetTexels = sliceBorderInsetTexels;
        _ = Height; _ = LogicalBytes;
    }
    public RenderFieldSlot Slot(string name) => slots.FirstOrDefault(s => s.Name == name)
        ?? throw new RenderContractException("FIELD_SLOT_NAME");
    public int SlotIndex(RenderFieldSlot slot)
    {
        for (int i = 0; i < slots.Length; i++) if (ReferenceEquals(slots[i], slot)) return i;
        throw new RenderContractException("FIELD_SLOT_OWNER");
    }
    public Vector2 WorldToUv(RenderFieldSlot slot, Vector2 world)
    {
        int index = SlotIndex(slot); var p = Domain.ToSample(world);
        p.Y = Math.Clamp(p.Y, SliceBorderInsetTexels, SliceHeight - 1 - SliceBorderInsetTexels);
        return new((p.X + .5f) / Width, (p.Y + .5f + index * SliceHeight) / Height);
    }
}

internal static class RenderFieldNames
{
    internal static bool Valid(string? value) => value is { Length: > 0 and <= 64 }
        && (char.IsAsciiLetter(value[0]) || value[0] == '_')
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
