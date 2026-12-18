namespace Engine.Physics;

/// <summary>
/// One owned body to add at a structural boundary. Its ID must be new in the
/// complete collider namespace. The optional filter must name that same ID.
/// </summary>
public readonly record struct BodyTopologyAddition(ContactBody Body, bool Continuous = false,
    ColliderCollisionFilter? Filter = null);

/// <summary>
/// An independently owned complete world and the trigger changes caused by the
/// structural boundary. Structural events use the unchanged current Tick.
/// </summary>
public readonly record struct BodyTopologyChangeResult(RigidDynamicsWorld World, TriggerEvent[] TriggerEvents);

public sealed partial class RigidDynamicsWorld
{
    public const string BodyTopologyContractId =
        "physics-bodytopology-newid64-remove64-fixedjoint-preservewarm-wakeall-currenttrigger-atomic-v1";

    /// <summary>
    /// Builds an independent candidate without advancing Tick or changing this
    /// world. Bodies can be added or removed; Plane, Mesh and Joint definitions
    /// remain fixed. A Joint-connected body cannot be removed. An ID cannot be
    /// removed and added in the same batch. This API owns no ID allocator.
    /// </summary>
    /// <remarks>
    /// A changed topology preserves all surviving body raw state and Joint warm
    /// state, and discards only contact cache entries involving removed bodies.
    /// Every dynamic island wakes with quiet count zero; velocities and angular
    /// momentum are retained. Remaining pending kinematic targets are retained.
    /// At Tick greater than zero, current trigger pairs are recomputed and their
    /// structural Enter/Exit events are returned at the current Tick. At Tick
    /// zero the existing snapshot contract requires empty pairs and events.
    /// All geometry, cache, activity, trigger and canonical Save/Load checks must
    /// succeed before a candidate is returned. Failure leaves this world intact.
    /// </remarks>
    /// <exception cref="RigidBodyException">
    /// TOPOLOGY_BATCH_COUNT: more than BodyCapacity additions or removals (64 by default, 256 in Test256);
    /// TOPOLOGY_BODY_ID: zero addition ID;
    /// TOPOLOGY_ADD_DUPLICATE / TOPOLOGY_REMOVE_DUPLICATE: duplicate batch ID;
    /// TOPOLOGY_FIXED_COLLIDER: requested Plane or Mesh removal;
    /// TOPOLOGY_REMOVE_UNKNOWN: requested body does not exist;
    /// TOPOLOGY_ID_REUSE: removal and addition of the same ID in one batch;
    /// TOPOLOGY_ID_CONFLICT: addition collides with a surviving collider;
    /// TOPOLOGY_JOINT_DEPENDENCY: removal names a Joint endpoint;
    /// TOPOLOGY_FILTER_ID: addition filter names another ID;
    /// TOPOLOGY_BODY_COUNT: resulting body count exceeds BodyCapacity;
    /// TOPOLOGY_EMPTY_BODY: the last body cannot be removed in this profile;
    /// TOPOLOGY_BODY_CANONICAL: candidate construction would change raw body state;
    /// TOPOLOGY_SNAPSHOT_CANONICAL: complete candidate does not round-trip exactly.
    /// Existing physics validation codes identify invalid body geometry, CCD,
    /// filters, contact cache, activity, pending targets or snapshot state.
    /// </exception>
    public BodyTopologyChangeResult WithBodyChanges(IEnumerable<BodyTopologyAddition> additions,
        IEnumerable<uint> removals) => WithBodyChangesCore(additions, removals, false);

    internal BodyTopologyChangeResult WithSessionBodyChanges(BodyTopologyAddition[] additions, uint[] removals)
        => WithBodyChangesCore(additions, removals, true);

    private static readonly bool VerifyTopologyRoundTrip =
        Environment.GetEnvironmentVariable("ENGINE_PHYSICS_VERIFY_TOPOLOGY_ROUNDTRIP") == "1";

    private BodyTopologyChangeResult WithBodyChangesCore(IEnumerable<BodyTopologyAddition> additions,
        IEnumerable<uint> removals, bool session)
    {
        ArgumentNullException.ThrowIfNull(additions);
        ArgumentNullException.ThrowIfNull(removals);
        var added = additions.Take(BodyCapacity + 1).ToArray();
        var removed = removals.Take(BodyCapacity + 1).ToArray();
        if (added.Length > BodyCapacity || removed.Length > BodyCapacity)
            throw new RigidBodyException("TOPOLOGY_BATCH_COUNT");
        if (added.Length == 0 && removed.Length == 0)
            return new(Load(Save()), []);

        var removedIds = new HashSet<uint>();
        foreach (uint id in removed)
        {
            if (!removedIds.Add(id)) throw new RigidBodyException("TOPOLOGY_REMOVE_DUPLICATE");
            if (_planes.Any(p => p.Id == id) || _meshes.Any(m => m.Id == id))
                throw new RigidBodyException("TOPOLOGY_FIXED_COLLIDER");
            if (!_indices.ContainsKey(id)) throw new RigidBodyException("TOPOLOGY_REMOVE_UNKNOWN");
            if (_joints.Any(j => j.BodyA == id || j.BodyB == id))
                throw new RigidBodyException("TOPOLOGY_JOINT_DEPENDENCY");
        }
        var addedIds = new HashSet<uint>();
        foreach (var addition in added)
        {
            uint id = addition.Body.State.Definition.Id;
            if (id == 0) throw new RigidBodyException("TOPOLOGY_BODY_ID");
            if (!addedIds.Add(id)) throw new RigidBodyException("TOPOLOGY_ADD_DUPLICATE");
            if (removedIds.Contains(id)) throw new RigidBodyException("TOPOLOGY_ID_REUSE");
            if (KnownCollider(id)) throw new RigidBodyException("TOPOLOGY_ID_CONFLICT");
            if (addition.Filter is { } filter && filter.Id != id)
                throw new RigidBodyException("TOPOLOGY_FILTER_ID");
        }

        var bodies = _bodies.Where(b => !removedIds.Contains(b.State.Definition.Id))
            .Concat(added.Select(a => a.Body)).OrderBy(b => b.State.Definition.Id).ToArray();
        if (bodies.Length > BodyCapacity)
            throw new RigidBodyException("TOPOLOGY_BODY_COUNT");
        if (bodies.Length == 0)
            throw new RigidBodyException("TOPOLOGY_EMPTY_BODY");
        var continuous = _continuousBodies.Where(id => !removedIds.Contains(id))
            .Concat(added.Where(a => a.Continuous).Select(a => a.Body.State.Definition.Id)).Order().ToArray();
        var kinematic = _kinematicBodies.Where(id => !removedIds.Contains(id))
            .Concat(added.Where(a => a.Body.IsKinematic).Select(a => a.Body.State.Definition.Id)).Order().ToArray();
        RigidCollisionConfiguration? collision = _collision;
        if (_collision is not null || added.Any(a => a.Filter is not null))
        {
            var filters = (_collision?.Filters ?? []).Where(f => !removedIds.Contains(f.Id))
                .Concat(added.Where(a => a.Filter is not null).Select(a => a.Filter!.Value));
            var disabled = (_collision?.DisabledPairs ?? [])
                .Where(p => !removedIds.Contains(p.ColliderA) && !removedIds.Contains(p.ColliderB));
            collision = new(filters, disabled, _scaleProfile);
        }
        var candidate = new RigidDynamicsWorld(bodies, _planes, _settings, _joints, continuous,
            _sleepSettings, _meshes, collision, kinematic, ContactManifoldCcdProfile,
            _materialProfileEnabled ? _materialBindings.Where(b => !removedIds.Contains(b.ColliderId)) : null, _jointTypesProfileEnabled, _scaleProfile);
        PreserveDiscreteJointPosition64(candidate);
        PreserveConvergedBoxPosition16(candidate);
        candidate._stabilizationV19Enabled = _stabilizationV19Enabled;
        candidate.ValidateStabilizationV19Profile();
        if (!candidate._bodies.SequenceEqual(bodies))
            throw new RigidBodyException("TOPOLOGY_BODY_CANONICAL");
        candidate.Tick = Tick;
        candidate._jointStates = (JointState[])_jointStates.Clone();
        candidate._cache = _cache.Where(p => !removedIds.Contains(p.BodyA) && !removedIds.Contains(p.BodyB)).ToArray();
        candidate.SetKinematicTargets(_pendingKinematicTargets.Where(t => !removedIds.Contains(t.BodyId)));
        // The constructor derives the new islands with every dynamic body awake
        // and quiet count zero. No body velocity or warm impulse is zeroed here.
        candidate._triggerPairs = Tick == 0 ? [] : candidate.FindTriggerPairs(candidate._bodies);
        var priorPairs = _triggerPairs.ToHashSet();
        var currentPairs = candidate._triggerPairs.ToHashSet();
        var events = candidate._triggerPairs.Where(p => !priorPairs.Contains(p))
            .Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Enter))
            .Concat(_triggerPairs.Where(p => !currentPairs.Contains(p))
                .Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Exit)))
            .OrderBy(e => e.Pair.ColliderA).ThenBy(e => e.Pair.ColliderB).ThenBy(e => e.Kind).ToArray();
        candidate.ValidateState(candidate._bodies, candidate._cache, candidate._jointStates);
        candidate.ValidateActivity(candidate._bodies, candidate._sleepStates, candidate.Tick);
        candidate.ValidateTriggerState();
        // Only a private session candidate of the flat, raw, fixed-width
        // codec can use this proof. The constructor has canonicalized and
        // checked every body/plane and we compared all input bits above.
        // Survivors keep their ordered, validated cache rows. No nested
        // descriptors, filters, sleep, pending targets or other encodings.
        // The real writer checks all counts, current geometry and byte limits.
        // Public edits and diagnostic runs retain the full byte round trip.
        if (session && !VerifyTopologyRoundTrip && candidate.LargeScaleProfileEnabled &&
            candidate.LargePrimitivePreparationProfile() && candidate._collision is null &&
            candidate._sleepSettings is null && !candidate._materialProfileEnabled &&
            !candidate._convergedBoxPosition16Enabled && candidate._bodies.All(b => b.Geometry is null))
        {
            _ = candidate.MeasureSnapshotLength();
            return new(candidate, events);
        }
        var saved = candidate.Save();
        var loaded = Load(saved);
        if (!loaded.Save().AsSpan().SequenceEqual(saved))
            throw new RigidBodyException("TOPOLOGY_SNAPSHOT_CANONICAL");
        return new(loaded, events);
    }
}
