using Engine.Contracts;

namespace Engine.Simulation;

public readonly record struct EcsComponentUpdate(EcsEntityHandle Handle, EcsComponent Component);

public sealed partial class EcsWorld
{
    private EcsWorld(EcsWorld accepted, bool detachStorage = false)
    {
        // Public mutations always copy Storage before writing. Accepted Forks
        // can therefore share the complete read-only state until the first
        // transaction. The private owned-Step entrance explicitly detaches.
        _schemas = accepted._schemas; _systems = accepted._systems; _schemaMap = accepted._schemaMap;
        _registryBytes = accepted._registryBytes; _fingerprint = accepted._fingerprint;
        _scaleProfile = accepted._scaleProfile; _scaleLimits = accepted._scaleLimits; _scaleFingerprint = accepted._scaleFingerprint;
        _state = detachStorage ? accepted._state.Copy() : accepted._state;
        if (ReferenceEquals(accepted._snapshotStorage, accepted._state))
        { _snapshotStorage = _state; _acceptedSnapshot = accepted._acceptedSnapshot; _acceptedSnapshotLength = accepted._acceptedSnapshotLength; }
    }

    /// <summary>Independent accepted state, without serializing and decoding its private registry.</summary>
    public EcsWorld Fork() { Outside(); return new(this); }

    /// <summary>
    /// Atomically replaces existing components, validating the complete candidate once.
    /// Duplicate (full entity handle, component ID) updates are rejected. Allocator, pending
    /// commands, Tick and RNG remain part of the candidate and are preserved on failure.
    /// </summary>
    public void SetComponents(IEnumerable<EcsComponentUpdate> updates)
    {
        Outside(); ArgumentNullException.ThrowIfNull(updates); _executing = true;
        try
        {
            var owned = updates.Take(EntityCapacity * MaximumSchemas + 1).ToArray();
            ValidateUpdates(owned);
            var candidate = _state.Copy();
            foreach (var update in owned) Change(candidate, update.Handle, update.Component, EcsCommandKind.Set);
            Publish(candidate);
        }
        finally { _executing = false; }
    }
    private void ValidateUpdates(EcsComponentUpdate[] updates)
    {
        if (updates.Length > EntityCapacity * MaximumSchemas) throw new EcsException("ECS_UPDATE_COUNT");
        var identities = new HashSet<(EcsEntityHandle, ComponentId)>();
        foreach (var update in updates)
        {
            ArgumentNullException.ThrowIfNull(update.Component);
            if (!identities.Add((update.Handle, update.Component.ComponentId))) throw new EcsException("ECS_UPDATE_DUPLICATE");
        }
    }
}
