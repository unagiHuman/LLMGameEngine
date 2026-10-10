namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    /// <summary>Position passes omitted after an exact no-change pass in the last successful Tick. Not saved.</summary>
    public int LastNoChangePositionIterationCount { get; private set; }
    // Successful-Tick diagnostic for the bounded validation scope, never authority.
    private bool _lastTickValidationReceiptUsed;

    private bool LargePrimitivePreparationProfile()
    {
        if (RigidSolverPreparationPolicy.Legacy
            || _scaleProfile is not RigidWorldScaleProfile.Test1024 and not RigidWorldScaleProfile.Test4096
            || _joints.Length != 0 || _jointStates.Length != 0 || _continuousBodies.Length != 0
            || ContactManifoldCcdProfile || _stabilizationV19Enabled || _kinematicBodies.Length != 0
            || _pendingKinematicTargets.Length != 0 || _meshes.Length != 0 || _jointTypesProfileEnabled
            || _discreteJointPosition64Enabled || _convergedJointPosition64Enabled || _coupledJointPosition64Enabled
            || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy || _controllerContactRecovery
            || _jointControllerContactRecovery || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0)
            return false;
        foreach (var body in _bodies)
        {
            if (body.IsKinematic || body.KinematicYawRateRaw != 0 || body.KinematicAngularVelocity != default
                || body.CoupledControllerContext || body.State.Definition.Shape is not RigidShape.Sphere and not RigidShape.Box)
                return false;
            if (body.Geometry is { } geometry && (geometry.ShapeKind is not RigidGeometryKind.Sphere and not RigidGeometryKind.Box
                || geometry.Hull is not null || geometry.ChildSpan.Length != 0)) return false;
        }
        return true;
    }

    // A Tick privately owns the buffers, but ResetPhase revokes every receipt
    // at each PositionSolve/substep. Storage reuse never carries a proof across
    // drift, velocity, another Tick, a fork, an edit, or an external snapshot.
    private sealed class NoChangePositionMemo(int bodyCount, bool hasActivity)
    {
        private readonly ContactBody[] _beforeBodies = new ContactBody[bodyCount];
        private readonly BodySleepState[]? _beforeActivity = hasActivity ? new BodySleepState[bodyCount] : null;
        private bool _unchanged;
        internal int SkippedIterationCount { get; private set; }

        internal void ResetPhase() => _unchanged = false;

        private bool Same(ContactBody[] bodies, BodySleepState[]? activity)
            => PositionWitnessMemo.Same(_beforeBodies, bodies)
                && (_beforeActivity is null ? activity is null
                    : activity is not null && _beforeActivity.AsSpan().SequenceEqual(activity));

        internal bool TrySkipRemaining(ContactBody[] bodies, BodySleepState[]? activity, int remainingIterations)
        {
            // Recheck the full input once at the next pass boundary, even when
            // the same candidate array is used. The remaining private passes
            // have no writes, callbacks or scheduling after this match: each
            // would repeat this same successful no-change certificate.
            if (!_unchanged || !Same(bodies, activity)) return false;
            SkippedIterationCount += remainingIterations;
            return true;
        }

        internal void Begin(ContactBody[] bodies, BodySleepState[]? activity)
        {
            _unchanged = false;
            Array.Copy(bodies, _beforeBodies, bodies.Length);
            if (_beforeActivity is not null) Array.Copy(activity!, _beforeActivity, activity!.Length);
        }

        // Call only after the entire original pass succeeds. No failed Job or
        // partial island correction is ever a reusable no-change certificate.
        internal void Complete(ContactBody[] bodies, BodySleepState[]? activity) => _unchanged = Same(bodies, activity);
    }
}
