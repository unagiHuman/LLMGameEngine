namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    /// <summary>Remaining position passes omitted after the first complete empty-contact
    /// pass of an all-static phase in the last successful Tick. Not saved.</summary>
    public int LastStaticEmptyPositionIterationCount { get; private set; }
    private int _staticEmptyPositionIterations;

    private bool StaticEmptyPositionProfile(ContactBody[] candidate)
    {
        if (RigidSolverPreparationPolicy.Legacy
            || _scaleProfile is not RigidWorldScaleProfile.Test1024 and not RigidWorldScaleProfile.Test4096
            || _sleepSettings is not null || _joints.Length != 0 || _jointStates.Length != 0 || _continuousBodies.Length != 0
            || _meshes.Length != 0 || ContactManifoldCcdProfile || _stabilizationV19Enabled || _jointTypesProfileEnabled
            || _discreteJointPosition64Enabled || _convergedJointPosition64Enabled || _coupledJointPosition64Enabled
            || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0)
            return false;
        // Kinematic translation is deliberately included: the existing physical
        // contact builder excludes both-static pairs and every static Plane row.
        // Its complete validation still checks each current state and transient
        // rate/context before an empty result can certify this phase.
        foreach (var body in candidate) if (!body.IsStatic) return false;
        return true;
    }
}
