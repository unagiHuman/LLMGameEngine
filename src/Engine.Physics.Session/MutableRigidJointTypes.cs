using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableRigidJointEdit(MutableJointHandle Joint, EcsEntityHandle BodyA,
    EcsEntityHandle BodyB, JointDefinition Expected, JointDefinition Replacement);

public sealed partial class MutableRigidSession
{
    public const string JointTypesContractId = "rigid-ecs-jointtypes-definition-cas-fullhandle-lifetime-fifo64-fullsave-v28";
    public bool JointTypesEnabled => _physics.JointTypesProfileEnabled;
    public MutableRigidJointEdit[] PendingJointEdits
    { get { Outside(); return _pending.Where(c => c.Kind == Kind.EditJoint)
        .Select(c => new MutableRigidJointEdit(c.JointHandle, c.Ecs.Handle, c.EndpointB, c.ExpectedJoint, c.Joint)).ToArray(); } }
    public void QueueEditJoint(MutableJointHandle joint, EcsEntityHandle bodyA, EcsEntityHandle bodyB,
        JointDefinition expected, JointDefinition replacement)
    {
        Outside(); RequireJointTypes();
        Queue(new(Kind.EditJoint, new(EcsCommandKind.Set, bodyA), Joint: replacement,
            EndpointB: bodyB, JointHandle: joint, ExpectedJoint: expected));
    }
    private void RequireJointTypes()
    { if (!JointTypesEnabled) throw new EcsException("MUTABLE_JOINT_TYPES_PROFILE"); }
    private static void ValidateJointProfile(RigidDynamicsWorld physics, JointDefinition definition)
    { if (!physics.JointTypesProfileEnabled && (definition.Kind is not (JointKind.BallSocket or JointKind.Hinge) || definition.Advanced is not null))
        throw new EcsException("MUTABLE_JOINT_TYPES_PROFILE"); }
    private static void ValidateJointEdit(EcsWorld ecs, RigidDynamicsWorld physics, Command command,
        Dictionary<uint, ulong> lifetimes)
    {
        if (!physics.JointTypesProfileEnabled) throw new EcsException("MUTABLE_JOINT_TYPES_PROFILE");
        RequireJointHandle(command.JointHandle, lifetimes);
        var expected = command.ExpectedJoint; var replacement = command.Joint;
        if (expected.Id != command.JointHandle.Id || replacement.Id != expected.Id
            || expected.BodyA != replacement.BodyA || expected.BodyB != replacement.BodyB)
            throw new EcsException("MUTABLE_JOINT_EDIT_ENDPOINT");
        ValidateJointEndpoints(ecs, physics, command);
        if (physics.Joints.Single(j => j.Id == expected.Id) != expected) throw new EcsException("MUTABLE_JOINT_CAS");
        _ = physics.WithJointDefinitionChanges([new(expected.Id, expected, replacement)]);
    }
}
