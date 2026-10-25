namespace Engine.Physics;

/// <summary>Exact current-state compare-and-swap. Definitions and body identity must stay fixed.</summary>
public readonly record struct BodyStateChange(uint Id, FreeRigidBody Expected, FreeRigidBody Replacement);
public readonly record struct BodyStateChangeResult(RigidDynamicsWorld World, TriggerEvent[] TriggerEvents);

public sealed partial class RigidDynamicsWorld
{
    private void ValidateBodyStateChangeProfile()
    {
        if (_continuousBodies.Length != 0 || ContactManifoldCcdProfile || _stabilizationV19Enabled
            || KinematicProfile || _pendingKinematicTargets.Length != 0 || _sleepSettings is not null
            || _meshes.Length != 0 || _jointTypesProfileEnabled || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _joints.Any(joint => joint.Kind is not JointKind.BallSocket and not JointKind.Hinge)
            || _bodies.Any(body => body.State.Definition.Shape is not RigidShape.Sphere and not RigidShape.Box and not RigidShape.Capsule))
            throw new RigidBodyException("BODY_STATE_WORLD_PROFILE_UNSUPPORTED", ProfileDescription + "; supported=discrete primitive dynamic Sphere/Box/Capsule, legacy BallSocket/Hinge; no CCD/manifold/stabilization/kinematic/sleep/mesh/advanced-joint profile");
    }

    /// <summary>
    /// Independently owns every mutable persistent container of this accepted world. Immutable
    /// geometry is shared, scratch cursors are reset, and complete saved numeric state is retained.
    /// External snapshots must still enter through Load or Restore with their full validation.
    /// </summary>
    public RigidDynamicsWorld Fork()
    {
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Legacy)
            throw new RigidBodyException("DYNAMICS_FORK_EXECUTING");
        var fork = new RigidDynamicsWorld(this) { LastSolverJobStatistics = LastSolverJobStatistics,
            LastIdleTickSkipped = LastIdleTickSkipped, LastSnapshotLengthReused = LastSnapshotLengthReused,
            LastNoChangePositionIterationCount = LastNoChangePositionIterationCount,
            LastStaticEmptyPositionIterationCount = LastStaticEmptyPositionIterationCount,
            LastPlaneContactRowBuildCount = LastPlaneContactRowBuildCount,
            LastPlaneContactRowReuseCount = LastPlaneContactRowReuseCount,
            LastRawSphereCcdIndexBuildCount = LastRawSphereCcdIndexBuildCount,
            LastRawSphereCcdQueryCount = LastRawSphereCcdQueryCount,
            LastRawSphereCcdCandidateCount = LastRawSphereCcdCandidateCount,
            LastRawSphereCcdNarrowPhaseCount = LastRawSphereCcdNarrowPhaseCount,
            _lastTickValidationReceiptUsed = _lastTickValidationReceiptUsed };
        fork.InheritIdleTickProof(this);
        return fork;
    }

    /// <summary>
    /// A discrete primitive pose/velocity handoff at the current Tick. Only requested dynamic
    /// bodies change; their touching contact and endpoint Joint warm state becomes cold, even
    /// for an identical replacement. Unrelated state and warm impulses are retained. An empty
    /// batch returns an exact independent clone. Does not change topology or definitions.
    /// </summary>
    public BodyStateChangeResult WithBodyStateChanges(IEnumerable<BodyStateChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ValidateBodyStateChangeProfile();
        var requested = changes.Take(BodyCapacity + 1).ToArray();
        if (requested.Length > BodyCapacity) throw new RigidBodyException("BODY_STATE_BATCH_COUNT");
        var touched = new HashSet<uint>(); var bodies = (ContactBody[])_bodies.Clone();
        foreach (var change in requested)
        {
            if (change.Id == 0) throw new RigidBodyException("BODY_STATE_ID");
            if (!touched.Add(change.Id)) throw new RigidBodyException("BODY_STATE_DUPLICATE");
            if (!_indices.TryGetValue(change.Id, out int index)) throw new RigidBodyException("BODY_STATE_UNKNOWN");
            var body = _bodies[index];
            if (body.IsStatic || body.IsKinematic) throw new RigidBodyException("BODY_STATE_STATIC");
            if (body.State != change.Expected) throw new RigidBodyException("BODY_STATE_EXPECTED");
            if (change.Replacement.Definition != body.State.Definition) throw new RigidBodyException("BODY_STATE_DEFINITION");
            var replacement = body with { State = change.Replacement };
            RigidContactSolver.Validate(replacement); bodies[index] = replacement;
        }
        if (requested.Length == 0) return new(new RigidDynamicsWorld(this) { LastSolverJobStatistics = LastSolverJobStatistics }, []);
        var candidate = new RigidDynamicsWorld(this) { LastSolverJobStatistics = LastSolverJobStatistics }; candidate._bodies = bodies;
        candidate._cache = _cache.Where(contact => !touched.Contains(contact.BodyA) && !touched.Contains(contact.BodyB)).ToArray();
        candidate._jointStates = _joints.Select((joint, index) => touched.Contains(joint.BodyA) || touched.Contains(joint.BodyB)
            ? new JointState(joint.Id, default, default, 0, 0) : _jointStates[index]).ToArray();
        candidate._triggerPairs = Tick == 0 ? [] : candidate.FindTriggerPairs(candidate._bodies);
        var priorPairs = _triggerPairs.ToHashSet(); var currentPairs = candidate._triggerPairs.ToHashSet();
        var events = candidate._triggerPairs.Where(pair => !priorPairs.Contains(pair))
            .Select(pair => new TriggerEvent(Tick, pair, TriggerEventKind.Enter))
            .Concat(_triggerPairs.Where(pair => !currentPairs.Contains(pair))
                .Select(pair => new TriggerEvent(Tick, pair, TriggerEventKind.Exit)))
            .OrderBy(item => item.Pair.ColliderA).ThenBy(item => item.Pair.ColliderB).ThenBy(item => item.Kind).ToArray();
        candidate.ValidateState(candidate._bodies, candidate._cache, candidate._jointStates);
        candidate.ValidateTriggerState(); candidate.ValidateDiscreteJointPosition64();
        _ = candidate.Save(); return new(candidate, events);
    }
}
