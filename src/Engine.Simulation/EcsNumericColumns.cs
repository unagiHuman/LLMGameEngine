using System.Numerics;
using Engine.Contracts;

namespace Engine.Simulation;

/// <summary>Independent numeric snapshot of up to 32 live slots in slot order.
/// Columns and identities belong to this snapshot, never to a writable World page.</summary>
public sealed class EcsNumericChunk
{
    private readonly EntityId[] _entities;
    private readonly EcsEntityHandle[] _handles;
    private readonly FieldId[] _fields;
    private readonly long[][] _columns;
    public ComponentId ComponentId { get; }
    public int Count => _handles.Length;
    public ReadOnlySpan<EntityId> EntityIds => _entities;
    public ReadOnlySpan<EcsEntityHandle> Handles => _handles;
    public ReadOnlySpan<FieldId> FieldIds => _fields;
    internal EcsNumericChunk(ComponentId component, EntityId[] entities, EcsEntityHandle[] handles,
        FieldId[] fields, long[][] columns)
    { ComponentId = component; _entities = entities; _handles = handles; _fields = fields; _columns = columns; }
    public ReadOnlySpan<long> Column(FieldId field)
    {
        int index = Array.IndexOf(_fields, field);
        if (index < 0) throw new EcsException("ECS_FIELD_UNKNOWN");
        return _columns[index];
    }
}

internal readonly record struct EcsAcceptedNumericComponent(EntityId EntityId, EcsEntityHandle Handle);

public sealed partial class EcsWorld
{
    /// <summary>Copies numeric-only Int64/Boolean component pages into independent
    /// field columns. Chunks and rows use ascending allocator slot order. Fix64 values
    /// use the registered Int64 raw representation and unit, without a new value kind.</summary>
    public EcsNumericChunk[] NumericChunks(ComponentId component)
    { Outside(); return CaptureNumericChunks(_state, component); }

    /// <summary>Copies one full numeric row in the registry's sorted FieldId order.</summary>
    public void CopyNumericRow(EcsEntityHandle handle, ComponentId component, Span<long> destination)
    {
        Outside(); var schema = NumericSchema(component); ValidateHandle(_state, handle);
        if (destination.Length != schema.FieldSpan.Length) throw new EcsException("ECS_COMPONENT_FIELDS");
        if (!_state.Components.TryGetValue(component, out var set) || !set.ContainsKey(handle.Index)) throw new EcsException("ECS_COMPONENT_PRESENCE");
        set.CopyNumericRow(handle.Index, destination);
    }

    /// <summary>Atomically replaces existing numeric-only component rows. Values are
    /// row-major in sorted schema FieldId order. Full handles, duplicate rows, every
    /// field range/Boolean and the complete candidate size are checked before publication.
    /// Inputs are copied at this boundary; caller buffers are never retained.</summary>
    public void SetNumericRows(ComponentId component, ReadOnlySpan<EcsEntityHandle> handles, ReadOnlySpan<long> values)
    {
        Outside(); _executing = true;
        try
        {
            var schema = NumericSchema(component); ValidateNumericDimensions(schema, handles.Length, values.Length);
            var ownedHandles = handles.ToArray(); var ownedValues = values.ToArray();
            ValidateNumericRows(_state, schema, ownedHandles, ownedValues);
            var set = _state.Components.GetValueOrDefault(component);
            bool changed = false;
            for (int row = 0; row < ownedHandles.Length; row++)
                if (!set!.MatchesNumericRow(ownedHandles[row].Index, ownedValues.AsSpan(row * schema.FieldSpan.Length, schema.FieldSpan.Length)))
                { changed = true; break; }
            if (!changed) return;
            var candidate = _state.Copy(); ApplyNumericRows(candidate, schema, ownedHandles, ownedValues); Publish(candidate);
        }
        finally { _executing = false; }
    }

    private EcsComponentSchema NumericSchema(ComponentId component)
    {
        var schema = Schema(component);
        foreach (var field in schema.FieldSpan)
            if (field.Kind is not (EcsValueKind.Int64 or EcsValueKind.Boolean)) throw new EcsException("ECS_NUMERIC_SCHEMA");
        return schema;
    }
    private void ValidateNumericDimensions(EcsComponentSchema schema, int handles, int values)
    {
        if (handles > EntityCapacity) throw new EcsException("ECS_UPDATE_COUNT");
        if (values != handles * schema.FieldSpan.Length) throw new EcsException("ECS_COMPONENT_FIELDS");
    }
    private static void ValidateNumericRows(Storage storage, EcsComponentSchema schema,
        EcsEntityHandle[] handles, long[] values)
    {
        var identities = new HashSet<EcsEntityHandle>();
        // Like SetComponents, duplicate syntax takes precedence over row values.
        foreach (var handle in handles)
            if (!identities.Add(handle)) throw new EcsException("ECS_UPDATE_DUPLICATE");
        storage.Components.TryGetValue(schema.Id, out var set);
        for (int row = 0; row < handles.Length; row++)
        {
            ValidateHandle(storage, handles[row]);
            var fields = schema.FieldSpan;
            for (int field = 0; field < fields.Length; field++)
            {
                long raw = values[row * fields.Length + field];
                if (fields[field].Kind == EcsValueKind.Boolean)
                { if (raw is not (0 or 1)) throw new EcsException("ECS_VALUE_BOOLEAN"); }
                else if (raw < fields[field].MinimumRaw || raw > fields[field].MaximumRaw) throw new EcsException("ECS_VALUE_RANGE");
            }
            if (set is null || !set.ContainsKey(handles[row].Index)) throw new EcsException("ECS_COMPONENT_PRESENCE");
        }
    }
    private static void ApplyNumericRows(Storage storage, EcsComponentSchema schema,
        EcsEntityHandle[] handles, long[] values)
    {
        if (handles.Length == 0) return;
        var set = storage.Components[schema.Id]; int fields = schema.FieldSpan.Length;
        for (int row = 0; row < handles.Length; row++) set.SetNumericRow(handles[row].Index, values.AsSpan(row * fields, fields));
    }
    private EcsNumericChunk[] CaptureNumericChunks(Storage storage, ComponentId component)
    {
        var schema = NumericSchema(component);
        if (!storage.Components.TryGetValue(component, out var set)) return [];
        var chunks = new List<EcsNumericChunk>(); Span<long> column = stackalloc long[EcsPagedComponentSet.PageSize];
        foreach (int pageIndex in set.PageIndices())
        {
            uint presence = set.Presence(pageIndex); int count = BitOperations.PopCount(presence);
            var entities = new EntityId[count]; var handles = new EcsEntityHandle[count];
            var fields = new FieldId[schema.FieldSpan.Length]; var columns = new long[fields.Length][];
            int row = 0; uint present = presence;
            while (present != 0)
            {
                int offset = BitOperations.TrailingZeroCount(present); present &= present - 1;
                int index = pageIndex * EcsPagedComponentSet.PageSize + offset;
                entities[row] = storage.Identities[index].Id; handles[row++] = new(index, storage.Generations[index]);
            }
            for (int field = 0; field < fields.Length; field++)
            {
                fields[field] = schema.FieldSpan[field].Id; columns[field] = new long[count];
                set.CopyNumericColumn(pageIndex, field, column); row = 0; present = presence;
                while (present != 0)
                {
                    int offset = BitOperations.TrailingZeroCount(present); present &= present - 1;
                    columns[field][row++] = column[offset];
                }
            }
            chunks.Add(new(component, entities, handles, fields, columns));
        }
        return chunks.ToArray();
    }

    internal EcsAcceptedNumericComponent[] AcceptedNumericHandlesForOwner(ComponentId component)
    {
        Outside(); NumericSchema(component);
        if (!_state.Components.TryGetValue(component, out var set)) return [];
        return set.Indices().Select(index => new EcsAcceptedNumericComponent(_state.Identities[index].Id,
            new(index, _state.Generations[index]))).OrderBy(entry => entry.EntityId).ToArray();
    }
    internal EcsNumericChunk[] ContextNumericChunks(Storage storage, ComponentId component) => CaptureNumericChunks(storage, component);
    internal void ContextSetNumericRows(Storage storage, ComponentId component,
        ReadOnlySpan<EcsEntityHandle> handles, ReadOnlySpan<long> values)
    {
        var schema = NumericSchema(component); ValidateNumericDimensions(schema, handles.Length, values.Length);
        var ownedHandles = handles.ToArray(); var ownedValues = values.ToArray();
        // Even when gameplay catches an error, no prefix of this bulk operation
        // can have changed its invocation candidate.
        ValidateNumericRows(storage, schema, ownedHandles, ownedValues);
        if (ownedHandles.Length == 0) return;
        // Detach this set before allocating any writable page. A callback that
        // catches an allocation failure also observes its complete prior values,
        // rather than the successfully written prefix of a later failed page.
        var candidate = storage.Components[component].Copy(); int fields = schema.FieldSpan.Length;
        for (int row = 0; row < ownedHandles.Length; row++)
            candidate.SetNumericRow(ownedHandles[row].Index, ownedValues.AsSpan(row * fields, fields));
        storage.Components[component] = candidate;
    }
}

public sealed partial class EcsSystemContext
{
    /// <summary>Reads independent numeric snapshots under this invocation's declared
    /// component permission. The Context lease/thread guard is checked before access.</summary>
    public EcsNumericChunk[] NumericChunks(ComponentId component)
    { Read(component); return _world.ContextNumericChunks(_storage, component); }
    /// <summary>Replaces existing numeric rows in sorted schema FieldId order after
    /// complete input validation. The invocation's declared write permission applies.</summary>
    public void SetNumericRows(ComponentId component, ReadOnlySpan<EcsEntityHandle> handles, ReadOnlySpan<long> values)
    { Write(component); _world.ContextSetNumericRows(_storage, component, handles, values); }
}
