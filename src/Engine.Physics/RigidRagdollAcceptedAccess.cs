using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Engine.Physics.Session")]

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // The Session assembly uses these only behind its unpublished accepted-pair
    // transaction. No borrowed state is returned by a public getter or callback.
    // Public Fork still owns fresh containers; Load keeps its full validation
    // and public array getters keep their defensive copies.
    internal RigidDynamicsWorld ForkAcceptedRagdollCandidate()
    {
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Legacy)
            throw new RigidBodyException("RAGDOLL_WORLD_PROFILE_UNSUPPORTED");
        return new RigidDynamicsWorld(this) { LastSolverJobStatistics = LastSolverJobStatistics };
    }

    internal ReadOnlySpan<ContactBody> AcceptedRagdollBodies => _bodies;
    internal ReadOnlySpan<RigidPlane> AcceptedRagdollPlanes => _planes;
    internal ReadOnlySpan<JointDefinition> AcceptedRagdollJoints => _joints;
}
