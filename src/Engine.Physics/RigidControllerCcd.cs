namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Execution policies of DYNCTL16, DYNJNT18 and Integrated24, rather than a change to PHYPAT13 or public
    // RigidDynamicsWorld.Step. The outer controller fingerprint owns this policy.
    internal const string ControllerCcdContractId = "controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1";
    internal const string JointControllerCcdContractId = "controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5|"
        + RigidShapeJointProjection.JointControllerFrictionContractId;
    private enum ControllerExecutionPolicy { Legacy, Dynamic16, Joint18, Integrated24, Coupled26 }
    private ControllerExecutionPolicy _controllerExecutionPolicy;
    private bool _controllerContactRecovery => _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy;
    private bool _jointControllerContactRecovery => _controllerExecutionPolicy is ControllerExecutionPolicy.Joint18 or ControllerExecutionPolicy.Integrated24 or ControllerExecutionPolicy.Coupled26;
    private KinematicYawRate[] _integratedYawRates = [];
    private KinematicAngularRate[] _coupledAngularRates = [];
    internal const string CoupledControllerCcdContractId = "controllerccd-coupled26-vectorrate4-generalboxcapsule-plane-bernstein-batch-relativepath-onejoint18step-v1|" + JointControllerCcdContractId;
    internal DynamicsStepResult StepWithCoupledControllerContacts(KinematicAngularRate[] rates,
        IEnumerable<BodyWrench>? wrenches = null, IEnumerable<BodyImpulse>? impulses = null)
    {
        if (_controllerContactRecovery) throw new RigidBodyException("COUPLED_REENTRANT");
        _coupledAngularRates = rates; _controllerExecutionPolicy = ControllerExecutionPolicy.Coupled26;
        try { return Step(wrenches, impulses); }
        finally { _coupledAngularRates = []; _controllerExecutionPolicy = ControllerExecutionPolicy.Legacy; }
    }
    internal const string IntegratedControllerCcdContractId = "controllerccd-integrated24-prescribed-linearactor-pureyaw-rate4-normalizedeuler-pointvelocity-toprest-predictive-bernsteinside-v1|" + JointControllerCcdContractId;
    internal DynamicsStepResult StepWithIntegratedControllerContacts(KinematicYawRate[] yawRates)
    {
        if (_controllerContactRecovery) throw new RigidBodyException("INTEGRATED_REENTRANT");
        _integratedYawRates = yawRates; _controllerExecutionPolicy = ControllerExecutionPolicy.Integrated24;
        try { return Step(); }
        finally { _integratedYawRates = []; _controllerExecutionPolicy = ControllerExecutionPolicy.Legacy; }
    }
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
