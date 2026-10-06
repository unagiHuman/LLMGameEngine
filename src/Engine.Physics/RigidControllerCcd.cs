namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Execution policies of DYNCTL16 and DYNJNT18, rather than a change to PHYPAT13 or public
    // RigidDynamicsWorld.Step. The outer controller fingerprint owns this policy.
    internal const string ControllerCcdContractId = "controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1";
    internal const string JointControllerCcdContractId = "controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5|"
        + RigidShapeJointProjection.JointControllerFrictionContractId;
    private enum ControllerExecutionPolicy { Legacy, Dynamic16, Joint18 }
    private ControllerExecutionPolicy _controllerExecutionPolicy;
    private bool _controllerContactRecovery => _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy;
    internal DynamicsStepResult StepWithControllerContacts()
    {
        if (_controllerContactRecovery) throw new RigidBodyException("DYNCTL_REENTRANT");
        _controllerExecutionPolicy = ControllerExecutionPolicy.Dynamic16;
        try { return Step(); }
        finally { _controllerExecutionPolicy = ControllerExecutionPolicy.Legacy; }
    }
    internal DynamicsStepResult StepWithJointControllerContacts()
    {
        if (_controllerContactRecovery) throw new RigidBodyException("JNTCTL_REENTRANT");
        _controllerExecutionPolicy = ControllerExecutionPolicy.Joint18;
        try { return Step(); }
        finally { _controllerExecutionPolicy = ControllerExecutionPolicy.Legacy; }
    }
}
