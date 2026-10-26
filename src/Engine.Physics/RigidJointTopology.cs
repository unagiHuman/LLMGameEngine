namespace Engine.Physics;

public readonly record struct JointTopologyChangeResult(RigidDynamicsWorld World, TriggerEvent[] TriggerEvents);

public sealed partial class RigidDynamicsWorld
{
    public const string JointTopologyContractId =
        "physics-jointtopology-newid64-remove64-preservebody-warm-wakeall-atomic-v1";

    /// <summary>Builds an owned candidate at the current Tick. Surviving Joint warm
    /// impulses and body state are retained. Added joints start cold. All dynamic
    /// islands wake; newly connected pairs lose their contact cache. Failure leaves
    /// this world unchanged. This API owns no Joint lifetime allocator.</summary>
    public JointTopologyChangeResult WithJointChanges(IEnumerable<JointDefinition> additions,
        IEnumerable<uint> removals)
    {
        ArgumentNullException.ThrowIfNull(additions); ArgumentNullException.ThrowIfNull(removals);
        var added = additions.Take(MaximumJoints + 1).ToArray();
        var removed = removals.Take(MaximumJoints + 1).ToArray();
        if (added.Length > MaximumJoints || removed.Length > MaximumJoints)
            throw new RigidBodyException("JOINT_TOPOLOGY_BATCH_COUNT");
        if (added.Length == 0 && removed.Length == 0) return new(Load(Save()), []);
        var removedIds = new HashSet<uint>();
        foreach (uint id in removed)
        {
            if (!removedIds.Add(id)) throw new RigidBodyException("JOINT_TOPOLOGY_REMOVE_DUPLICATE");
            if (!_joints.Any(j => j.Id == id)) throw new RigidBodyException("JOINT_TOPOLOGY_REMOVE_UNKNOWN");
        }
        var addedIds = new HashSet<uint>();
        foreach (var joint in added)
        {
            if (joint.Id == 0) throw new RigidBodyException("JOINT_TOPOLOGY_ID");
            if (!addedIds.Add(joint.Id)) throw new RigidBodyException("JOINT_TOPOLOGY_ADD_DUPLICATE");
            if (removedIds.Contains(joint.Id)) throw new RigidBodyException("JOINT_TOPOLOGY_ID_REUSE");
            if (_joints.Any(j => j.Id == joint.Id)) throw new RigidBodyException("JOINT_TOPOLOGY_ID_CONFLICT");
        }
        var joints = _joints.Where(j => !removedIds.Contains(j.Id)).Concat(added).OrderBy(j => j.Id).ToArray();
        if (joints.Length > MaximumJoints) throw new RigidBodyException("JOINT_TOPOLOGY_COUNT");
        var candidate = new RigidDynamicsWorld(_bodies, _planes, _settings, joints, _continuousBodies,
            _sleepSettings, _meshes, _collision, _kinematicBodies, ContactManifoldCcdProfile,
            _materialProfileEnabled ? _materialBindings : null, _jointTypesProfileEnabled, _scaleProfile);
        PreserveDiscreteJointPosition64(candidate);
        PreserveConvergedBoxPosition16(candidate);
        candidate._stabilizationV19Enabled = _stabilizationV19Enabled;
        candidate.ValidateStabilizationV19Profile();
        if (!candidate._bodies.SequenceEqual(_bodies)) throw new RigidBodyException("JOINT_TOPOLOGY_BODY_CANONICAL");
        candidate.Tick = Tick;
        var priorStates = _jointStates.ToDictionary(s => s.JointId);
        candidate._jointStates = joints.Select(j => priorStates.TryGetValue(j.Id, out var state)
            ? state : new JointState(j.Id, default, default, 0, 0)).ToArray();
        candidate._cache = _cache.Where(p => !candidate._connected.Contains((Math.Min(p.BodyA, p.BodyB), Math.Max(p.BodyA, p.BodyB)))).ToArray();
        candidate.SetKinematicTargets(_pendingKinematicTargets);
        candidate._triggerPairs = Tick == 0 ? [] : candidate.FindTriggerPairs(candidate._bodies);
        var priorPairs = _triggerPairs.ToHashSet(); var currentPairs = candidate._triggerPairs.ToHashSet();
        var events = candidate._triggerPairs.Where(p => !priorPairs.Contains(p))
            .Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Enter))
            .Concat(_triggerPairs.Where(p => !currentPairs.Contains(p)).Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Exit)))
            .OrderBy(e => e.Pair.ColliderA).ThenBy(e => e.Pair.ColliderB).ThenBy(e => e.Kind).ToArray();
        candidate.ValidateState(candidate._bodies, candidate._cache, candidate._jointStates);
        candidate.ValidateActivity(candidate._bodies, candidate._sleepStates, candidate.Tick);
        candidate.ValidateTriggerState();
        var bytes = candidate.Save(); var loaded = Load(bytes);
        if (!loaded.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("JOINT_TOPOLOGY_SNAPSHOT_CANONICAL");
        return new(loaded, events);
    }
}
