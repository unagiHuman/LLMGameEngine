using Engine.Contracts;

namespace Engine.Simulation;

internal readonly record struct EcsAcceptedComponent(EntityId EntityId, EcsEntityHandle Handle, EcsComponent Component);

public sealed partial class EcsWorld
{
    // Immutable component values and full identities are the only authority that
    // escapes. Neither mutable page arrays nor allocator containers are exposed.
    internal EcsAcceptedComponent[] AcceptedComponentsForOwner(ComponentId component)
    {
        Outside(); Schema(component);
        if (!_state.Components.TryGetValue(component, out var set)) return [];
        return set.Select(entry => new EcsAcceptedComponent(_state.Identities[entry.Key].Id,
            new(entry.Key, _state.Generations[entry.Key]), entry.Value)).OrderBy(entry => entry.EntityId).ToArray();
    }
}
