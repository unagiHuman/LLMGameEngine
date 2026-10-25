using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One explicit current buffer or previous completed numeric History binding.
/// Uses the existing RGBA32Float ABI and Clamp sampler; allocation, writes and StoreHistory
/// remain with the caller. Material sampling still requires the existing MaterialField declaration.</summary>
public sealed class RenderFieldBinding
{
    private sealed class BindingSet(ColorPipelineBuilder owner)
    {
        internal ColorPipelineBuilder Owner { get; } = owner;
        internal Dictionary<string, RenderFieldBinding> Bindings { get; } = new(StringComparer.Ordinal);
    }
    private static readonly ConditionalWeakTable<RenderShaderBuilder, BindingSet> ShaderBindings = new();
    private readonly object source;
    private readonly ShaderSampled2D sampler;
    public RenderShaderBuilder Shader { get; }
    public RenderFieldLayout Layout { get; }
    public string ResourceId { get; }
    public string BindingName { get; }
    public TextureFilter Filter { get; }
    public bool IsHistory { get; }
    private RenderFieldBinding(RenderShaderBuilder shader, RenderFieldLayout layout, object source, string resourceId,
        string bindingName, TextureFilter filter, bool history, ShaderSampled2D sampler)
    { Shader = shader; Layout = layout; this.source = source; ResourceId = resourceId; BindingName = bindingName; Filter = filter; IsHistory = history; this.sampler = sampler; }

    public static RenderFieldBinding BindCurrent(RenderShaderBuilder shader, RenderFieldLayout layout,
        RenderStorageBuffer buffer, string bindingName = "fieldCurrent", TextureFilter filter = TextureFilter.Linear)
    {
        ArgumentNullException.ThrowIfNull(buffer); ArgumentNullException.ThrowIfNull(shader);
        if (buffer.Format != RenderBufferFormat.Rgba32Float || (buffer.Usage & RenderBufferUsage.StorageRead) == 0)
            throw new RenderContractException("FIELD_BUFFER_FORMAT_OR_USAGE");
        if (shader.Kind == RenderShaderKind.Material && buffer.Lifetime != RenderResourceLifetime.Retained)
            throw new RenderContractException("FIELD_MATERIAL_RETAINED_REQUIRED");
        return Bind(shader, layout, buffer, buffer.Owner, buffer.Extent, buffer.ResourceId, bindingName, filter, false,
            () => shader.Buffer(bindingName, buffer, filter, TextureAddress.Clamp));
    }
    public static RenderFieldBinding BindHistory(RenderShaderBuilder shader, RenderFieldLayout layout,
        RenderHistory history, string bindingName = "fieldPrevious", TextureFilter filter = TextureFilter.Nearest)
    {
        ArgumentNullException.ThrowIfNull(history); ArgumentNullException.ThrowIfNull(shader);
        if (history.ColorSpace != ShaderSemantic.None) throw new RenderContractException("FIELD_NUMERIC_HISTORY_REQUIRED");
        if (shader.Kind == RenderShaderKind.Material) throw new RenderContractException("FIELD_HISTORY_MATERIAL_UNSUPPORTED");
        return Bind(shader, layout, history, history.Owner, history.Extent, history.ResourceId, bindingName, filter, true,
            () => shader.NumericHistory(bindingName, history, filter, TextureAddress.Clamp));
    }
    private static RenderFieldBinding Bind(RenderShaderBuilder shader, RenderFieldLayout layout, object source,
        ColorPipelineBuilder owner, RenderBufferExtent extent, string resource, string name, TextureFilter filter, bool history,
        Func<ShaderSampled2D> createSampler)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(layout);
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color or RenderShaderKind.Material))
            throw new RenderContractException("FIELD_SHADER_KIND");
        if (!Enum.IsDefined(filter) || name is not { Length: > 0 and <= 64 }
            || !(char.IsAsciiLetter(name[0]) || name[0] == '_') || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("FIELD_BINDING_NAME_OR_FILTER");
        var expected = layout.SlotCount == 1 ? new RenderBufferExtent(layout.Width, layout.SliceHeight)
            : RenderBufferExtent.LayeredRows(layout.Width, layout.SliceHeight, layout.SlotCount);
        expected.Validate();
        if (extent != expected) throw new RenderContractException("FIELD_BUFFER_LAYOUT");
        var set = ShaderBindings.GetValue(shader, _ => new(owner));
        if (!ReferenceEquals(set.Owner, owner)) throw new RenderContractException("FIELD_RESOURCE_OWNER");
        if (set.Bindings.TryGetValue(name, out var existing))
        {
            if (!ReferenceEquals(existing.source, source) || !ReferenceEquals(existing.Layout, layout) || existing.Filter != filter || existing.IsHistory != history)
                throw new RenderContractException("FIELD_BINDING_CONFLICT");
            return existing;
        }
        var result = new RenderFieldBinding(shader, layout, source, resource, name, filter, history, createSampler());
        set.Bindings.Add(name, result); return result;
    }
    /// <summary>Construct one shared world-to-first-slot-UV expression. Reuse the
    /// returned point when reading several slots; no implicit expression cache exists.</summary>
    public RenderFieldShaderPoint At(ShaderExpr<ShaderFloat2> point)
        => new(this, RenderFieldCoordinates.WorldToUv(Shader.Graph, Layout, Layout.Slots[0], point));
    public ShaderExpr<ShaderFloat2> Uv(RenderFieldSlot slot, ShaderExpr<ShaderFloat2> point) => At(point).Uv(slot);
    public RenderFieldShaderSample Sample(RenderFieldSlot slot, ShaderExpr<ShaderFloat2> point)
        => At(point).Sample(slot);
    public RenderFieldShaderSample Sample(string slot, ShaderExpr<ShaderFloat2> point) => Sample(Layout.Slot(slot), point);
    public RenderFieldShaderPoint AtWorldXZ(ShaderExpr<ShaderFloat3> worldPosition)
    {
        var g = Shader.Graph;
        if (!ReferenceEquals(worldPosition.Builder, g) || worldPosition.Semantic != ShaderSemantic.WorldPosition)
            throw new RenderContractException("FIELD_WORLD_POSITION_REQUIRED");
        return At(g.Vector2(g.Dot(worldPosition, g.Constant(Vector3.UnitX)), g.Dot(worldPosition, g.Constant(Vector3.UnitZ))));
    }
    public RenderFieldShaderSample SampleWorldXZ(RenderFieldSlot slot, ShaderExpr<ShaderFloat3> worldPosition)
        => AtWorldXZ(worldPosition).Sample(slot);
    internal RenderFieldShaderSample SampleUv(RenderFieldSlot slot, ShaderExpr<ShaderFloat2> uv)
        => new(this, slot, Shader.Graph.Sample(sampler, uv, Shader.Graph.Constant(0f)));
}

/// <summary>Explicit shared coordinate expression for one field binding. Slot
/// reads add only a row-slice offset and do not reconstruct the domain mapping.</summary>
public sealed class RenderFieldShaderPoint
{
    public RenderFieldBinding Binding { get; }
    public ShaderExpr<ShaderFloat2> FirstSlotUv { get; }
    internal RenderFieldShaderPoint(RenderFieldBinding binding, ShaderExpr<ShaderFloat2> firstSlotUv)
    { Binding = binding; FirstSlotUv = firstSlotUv; }
    public ShaderExpr<ShaderFloat2> Uv(RenderFieldSlot slot)
    {
        int index = Binding.Layout.SlotIndex(slot);
        return index == 0 ? FirstSlotUv : Binding.Shader.Graph.Add(FirstSlotUv,
            Binding.Shader.Graph.Constant(new Vector2(0, (float)index / Binding.Layout.SlotCount)));
    }
    public RenderFieldShaderSample Sample(RenderFieldSlot slot) => Binding.SampleUv(slot, Uv(slot));
    public RenderFieldShaderSample Sample(string slot) => Sample(Binding.Layout.Slot(slot));
}

public sealed class RenderFieldShaderSample
{
    public RenderFieldBinding Binding { get; }
    public RenderFieldSlot Slot { get; }
    public ShaderExpr<ShaderFloat4> Record { get; }
    internal RenderFieldShaderSample(RenderFieldBinding binding, RenderFieldSlot slot, ShaderExpr<ShaderFloat4> record)
    { Binding = binding; Slot = slot; Record = record; }
    public ShaderExpr<T> Read<T>(RenderFieldChannel<T> channel) where T : struct
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (!Slot.Contains(channel)) throw new RenderContractException("FIELD_CHANNEL_OWNER");
        return Binding.Shader.Graph.Components<T>(Record, channel.Components);
    }
    public ShaderExpr<T> Read<T>(string channel) where T : struct => Read(Slot.Channel<T>(channel));
}
