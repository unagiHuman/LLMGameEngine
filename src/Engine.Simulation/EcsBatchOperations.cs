using Engine.Contracts;

namespace Engine.Simulation;

public sealed partial class EcsWorld
{
    /// <summary>Atomically creates one complete entity graph. Self/forward/cyclic references may
    /// resolve to any entity in the graph or accepted World. CreateEntities keeps its existing
    /// per-entity creation-boundary semantics.</summary>
    public EcsEntityHandle[] CreateEntityGraph(IEnumerable<EcsEntityDefinition> entities)
    {
        Outside(); ArgumentNullException.ThrowIfNull(entities); _executing = true;
        try
        {
            var owned = entities.Take(EntityCapacity + 1).ToArray();
            if (owned.Length > EntityCapacity) throw new EcsException("ECS_ENTITY_COUNT");
            var candidate = _state.Copy(); var handles = new EcsEntityHandle[owned.Length];
            for (int i = 0; i < owned.Length; i++) handles[i] = Create(candidate, owned[i]);
            Publish(candidate); return handles;
        }
        finally { _executing = false; }
    }

    /// <summary>Atomically creates entities in input order with one allocator candidate.
    /// Each new entity's references must resolve at its own creation boundary, so a
    /// later creation cannot repair an unresolved earlier reference. Full validation
    /// and snapshot size checks precede publication.</summary>
    public EcsEntityHandle[] CreateEntities(IEnumerable<EcsEntityDefinition> entities)
    {
        Outside(); ArgumentNullException.ThrowIfNull(entities); _executing = true;
        try
        {
            var owned = entities.Take(EntityCapacity + 1).ToArray();
            if (owned.Length > EntityCapacity) throw new EcsException("ECS_ENTITY_COUNT");
            var candidate = _state.Copy(); var handles = new EcsEntityHandle[owned.Length];
            for (int i = 0; i < owned.Length; i++)
            {
                handles[i] = Create(candidate, owned[i]);
                // Creation only adds identities and components. Accepted existing
                // references remain resolved; validate every newly added reference
                // now, preserving single-Create's prefix lifetime semantics.
                foreach (var component in owned[i].ComponentSpan)
                    foreach (var field in component.FieldSpan)
                        if (field.Value.Reference is { } target && !candidate.ById.ContainsKey(target))
                            throw new EcsException("ECS_REFERENCE_UNRESOLVED");
            }
            Publish(candidate); return handles;
        }
        finally { _executing = false; }
    }

    /// <summary>Atomically destroys full handles in input order. Every deletion keeps
    /// its own reference boundary: a later deletion cannot repair an earlier unresolved
    /// reference. Duplicate handles retain the single-Destroy stale-handle diagnostic.</summary>
    public void DestroyEntities(IEnumerable<EcsEntityHandle> handles)
    {
        Outside(); ArgumentNullException.ThrowIfNull(handles); _executing = true;
        try
        {
            var owned = handles.Take(EntityCapacity + 1).ToArray();
            if (owned.Length > EntityCapacity) throw new EcsException("ECS_DESTROY_COUNT");
            var candidate = _state.Copy(); bool references = HasEntityReferences(candidate);
            foreach (var handle in owned)
            {
                Destroy(candidate, handle);
                // Reference-free deletion cannot invalidate another value. With
                // references, preserve the complete single-Destroy boundary check.
                if (references) ValidateStorage(candidate);
            }
            // Entity encoding shrinks by at least 44 bytes while the free list
            // grows by four, so accepted size cannot overflow at a delete prefix.
            Publish(candidate);
        }
        finally { _executing = false; }
    }

    internal bool AcceptedHasEntityReferencesForOwner() { Outside(); return HasEntityReferences(_state); }
    private static bool HasEntityReferences(Storage storage)
    {
        foreach (var set in storage.Components.Values.Where(set => !set.IsNumeric))
            foreach (var entry in set)
                foreach (var field in entry.Value.FieldSpan)
                    if (field.Value.Reference is not null) return true;
        return false;
    }

    /// <summary>Atomically accepts owned immutable commands in input order, checking syntax
    /// and current full handles against this accepted state. Like the single Queue methods,
    /// structural effects are applied only by the next Step. The allocator, RNG and all
    /// previously pending commands remain unchanged if any input or size check fails.</summary>
    public void QueueCommands(IEnumerable<EcsCommand> commands)
    {
        Outside(); ArgumentNullException.ThrowIfNull(commands); _executing = true;
        try
        {
            var owned = commands.Take(PendingCapacity - _state.Pending.Count + 1).ToArray();
            var candidate = _state.Copy();
            foreach (var command in owned)
            {
                ValidateCommandSyntax(command);
                if (command.Kind != EcsCommandKind.Create) ValidateHandle(candidate, command.Handle);
                Enqueue(candidate, command);
            }
            Publish(candidate);
        }
        finally { _executing = false; }
    }
}
