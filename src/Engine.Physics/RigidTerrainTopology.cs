namespace Engine.Physics;

/// <summary>One owned Plane addition with a new ID in the complete collider namespace.</summary>
public readonly record struct PlaneTopologyAddition(RigidPlane Plane, ColliderCollisionFilter? Filter = null);

/// <summary>One static, translated Cooked Mesh addition. Mesh kinematics and rotation are outside this profile.</summary>
public readonly record struct MeshTopologyAddition(RigidStaticMeshCollider Mesh, ColliderCollisionFilter? Filter = null);

/// <summary>An independent complete World and structural Enter/Exit events at the unchanged Tick.</summary>
public readonly record struct TerrainTopologyChangeResult(RigidDynamicsWorld World, TriggerEvent[] TriggerEvents);

public sealed partial class RigidDynamicsWorld
{
    public const string TerrainTopologyContractId =
        "physics-terraintopology-plane16-staticmesh16-remove32-preservebody-jointwarm-kinbodytargets-wakeall-currenttrigger-atomic-v1";

    /// <summary>
    /// Prepare an independent Plane/static Mesh topology candidate without advancing Tick.
    /// No ID allocator is owned here. Body and Joint definitions, raw state, warm Joint state, CCD mode,
    /// and kinematic Body modes/targets remain unchanged. Nonempty changes wake every dynamic island.
    /// </summary>
    /// <remarks>
    /// Additions are bounded to 16 of each terrain kind and removals to 32; resulting Plane/Mesh counts
    /// remain 16 each; the complete collider namespace is 96 by default or 288 in Test256. Duplicate IDs, unknown removal,
    /// Body removal, ID collision, same-batch ID reuse, and mismatched filter IDs are rejected.
    /// Removed terrain loses its contact cache, sparse filter, and disabled pairs; unrelated warm cache
    /// remains exact. Body-only kinematic targets cannot name a removed terrain ID and are copied intact.
    /// At Tick zero pairs/events remain empty under the existing snapshot contract; at later Ticks the
    /// current Trigger pairs are recomputed. Geometry/state/activity/Trigger and canonical Save/Load
    /// must all succeed before returning. Any failure leaves this World unchanged.
    /// </remarks>
    public TerrainTopologyChangeResult WithTerrainChanges(IEnumerable<PlaneTopologyAddition> planeAdditions,
        IEnumerable<MeshTopologyAddition> meshAdditions, IEnumerable<uint> removals)
    {
        ArgumentNullException.ThrowIfNull(planeAdditions);
        ArgumentNullException.ThrowIfNull(meshAdditions);
        ArgumentNullException.ThrowIfNull(removals);
        var addedPlanes = planeAdditions.Take(RigidContactWorld.MaximumPlanes + 1).ToArray();
        var addedMeshes = meshAdditions.Take(MaximumMeshColliders + 1).ToArray();
        var removed = removals.Take(RigidContactWorld.MaximumPlanes + MaximumMeshColliders + 1).ToArray();
        if (addedPlanes.Length > RigidContactWorld.MaximumPlanes || addedMeshes.Length > MaximumMeshColliders
            || removed.Length > RigidContactWorld.MaximumPlanes + MaximumMeshColliders)
            throw new RigidBodyException("TERRAIN_TOPOLOGY_BATCH_COUNT");
        if (addedPlanes.Length == 0 && addedMeshes.Length == 0 && removed.Length == 0)
            return new(Load(Save()), []);

        var removedIds = new HashSet<uint>();
        foreach (uint id in removed)
        {
            if (!removedIds.Add(id)) throw new RigidBodyException("TERRAIN_TOPOLOGY_REMOVE_DUPLICATE");
            if (_indices.ContainsKey(id)) throw new RigidBodyException("TERRAIN_TOPOLOGY_BODY_REMOVAL");
            if (!_planes.Any(p => p.Id == id) && !_meshes.Any(m => m.Id == id))
                throw new RigidBodyException("TERRAIN_TOPOLOGY_REMOVE_UNKNOWN");
        }
        var addedIds = new HashSet<uint>();
        void ValidateAddition(uint id, ColliderCollisionFilter? filter)
        {
            if (id == 0) throw new RigidBodyException("TERRAIN_TOPOLOGY_ID");
            if (!addedIds.Add(id)) throw new RigidBodyException("TERRAIN_TOPOLOGY_ADD_DUPLICATE");
            if (removedIds.Contains(id)) throw new RigidBodyException("TERRAIN_TOPOLOGY_ID_REUSE");
            if (KnownCollider(id)) throw new RigidBodyException("TERRAIN_TOPOLOGY_ID_CONFLICT");
            if (filter is { } f && f.Id != id) throw new RigidBodyException("TERRAIN_TOPOLOGY_FILTER_ID");
        }
        foreach (var addition in addedPlanes) ValidateAddition(addition.Plane.Id, addition.Filter);
        foreach (var addition in addedMeshes)
        {
            ValidateAddition(addition.Mesh.Id, addition.Filter);
            if (addition.Mesh.Mesh is null) throw new RigidBodyException("TERRAIN_TOPOLOGY_MESH");
        }

        var planes = _planes.Where(p => !removedIds.Contains(p.Id))
            .Concat(addedPlanes.Select(a => a.Plane)).OrderBy(p => p.Id).ToArray();
        // RigidStaticMesh is immutable. Explicit Load/Save also owns the newly authored Cooked bytes.
        var ownedMeshes = addedMeshes.Select(a => a.Mesh with { Mesh = RigidStaticMesh.Load(a.Mesh.Mesh.Save()) });
        var meshes = _meshes.Where(m => !removedIds.Contains(m.Id)).Concat(ownedMeshes).OrderBy(m => m.Id).ToArray();
        if (planes.Length > RigidContactWorld.MaximumPlanes) throw new RigidBodyException("TERRAIN_TOPOLOGY_PLANE_COUNT");
        if (meshes.Length > MaximumMeshColliders) throw new RigidBodyException("TERRAIN_TOPOLOGY_MESH_COUNT");
        if (_bodies.Length + planes.Length + meshes.Length > ColliderCapacity)
            throw new RigidBodyException("TERRAIN_TOPOLOGY_COLLIDER_COUNT");

        RigidCollisionConfiguration? collision = _collision;
        if (_collision is not null || addedPlanes.Any(a => a.Filter is not null) || addedMeshes.Any(a => a.Filter is not null))
        {
            var filters = (_collision?.Filters ?? []).Where(f => !removedIds.Contains(f.Id))
                .Concat(addedPlanes.Where(a => a.Filter is not null).Select(a => a.Filter!.Value))
                .Concat(addedMeshes.Where(a => a.Filter is not null).Select(a => a.Filter!.Value));
            var disabled = (_collision?.DisabledPairs ?? [])
                .Where(p => !removedIds.Contains(p.ColliderA) && !removedIds.Contains(p.ColliderB));
            collision = new(filters, disabled, _scaleProfile);
        }
        var candidate = new RigidDynamicsWorld(_bodies, planes, _settings, _joints, _continuousBodies,
            _sleepSettings, meshes, collision, _kinematicBodies, ContactManifoldCcdProfile,
            _materialProfileEnabled ? _materialBindings.Where(b => !removedIds.Contains(b.ColliderId)) : null, _jointTypesProfileEnabled, _scaleProfile);
        PreserveDiscreteJointPosition64(candidate);
        PreserveConvergedBoxPosition16(candidate);
        candidate._stabilizationV19Enabled = _stabilizationV19Enabled;
        candidate.ValidateStabilizationV19Profile();
        if (!candidate._bodies.SequenceEqual(_bodies)) throw new RigidBodyException("TERRAIN_TOPOLOGY_BODY_CANONICAL");
        if (!candidate._planes.SequenceEqual(planes) || !candidate._meshes.SequenceEqual(meshes)
            || !candidate._joints.SequenceEqual(_joints) || !candidate._continuousBodies.SequenceEqual(_continuousBodies)
            || !candidate._kinematicBodies.SequenceEqual(_kinematicBodies)
            || candidate.ContactManifoldCcdProfile != ContactManifoldCcdProfile)
            throw new RigidBodyException("TERRAIN_TOPOLOGY_DEFINITION_CANONICAL");
        candidate.Tick = Tick;
        candidate._jointStates = (JointState[])_jointStates.Clone();
        candidate._cache = _cache.Where(p => !removedIds.Contains(p.BodyA) && !removedIds.Contains(p.BodyB)).ToArray();
        candidate.SetKinematicTargets(_pendingKinematicTargets);
        // Constructor-derived islands are awake, quiet count zero, without changing velocity or momentum.
        candidate._triggerPairs = Tick == 0 ? [] : candidate.FindTriggerPairs(candidate._bodies);
        var priorPairs = _triggerPairs.ToHashSet();
        var currentPairs = candidate._triggerPairs.ToHashSet();
        var events = candidate._triggerPairs.Where(p => !priorPairs.Contains(p))
            .Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Enter))
            .Concat(_triggerPairs.Where(p => !currentPairs.Contains(p)).Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Exit)))
            .OrderBy(e => e.Pair.ColliderA).ThenBy(e => e.Pair.ColliderB).ThenBy(e => e.Kind).ToArray();
        candidate.ValidateState(candidate._bodies, candidate._cache, candidate._jointStates);
        candidate.ValidateActivity(candidate._bodies, candidate._sleepStates, candidate.Tick);
        candidate.ValidateTriggerState();
        var bytes = candidate.Save();
        var loaded = Load(bytes);
        if (!loaded.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("TERRAIN_TOPOLOGY_SNAPSHOT_CANONICAL");
        return new(loaded, events);
    }
}
