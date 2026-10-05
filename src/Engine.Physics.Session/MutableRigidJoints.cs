using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableJointHandle(uint Id, ulong Generation);
public readonly record struct MutableJointBinding(MutableJointHandle Handle, JointDefinition Definition,
    EntityId EntityA, EcsEntityHandle HandleA, EntityId EntityB, EcsEntityHandle HandleB);

public sealed partial class MutableRigidSession
{
    public const string JointContractId = "rigid-ecs-mutablejoint64-monotonic-lifetime-endpoint-generation-fifo-fullsave-v13";
    public bool JointTopologyEnabled => _jointTopology;
    public MutableJointBinding[] JointBindings
    {
        get
        {
            Outside(); RequireJointTopology(); var owners = BindingOwners(_ecs);
            return _physics.Joints.Select(j => new MutableJointBinding(new(j.Id, _jointLifetimes[j.Id]), j,
                owners[j.BodyA].Id, owners[j.BodyA].Handle, owners[j.BodyB].Id, owners[j.BodyB].Handle)).ToArray();
        }
    }
    public MutableJointHandle GetJointHandle(uint id)
    {
        Outside(); RequireJointTopology();
        if (!_jointLifetimes.TryGetValue(id, out ulong generation)) throw new EcsException("MUTABLE_JOINT_UNKNOWN");
        return new(id, generation);
    }
    /// <summary>Owns the full definition and both current Body entity lifetimes.
    /// Endpoints must already exist when queued and still match at FIFO application.</summary>
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB)
    {
        Outside(); RequireJointTopology();
        Queue(new(Kind.CreateJoint, new(EcsCommandKind.Set, bodyA), Joint: definition, EndpointB: bodyB));
    }
    public void QueueDestroyJoint(MutableJointHandle handle)
    {
        Outside(); RequireJointTopology(); Queue(new(Kind.DestroyJoint, new(EcsCommandKind.Destroy), JointHandle: handle));
    }
    private void RequireJointTopology()
    { if (!_jointTopology) throw new EcsException("MUTABLE_JOINT_PROFILE"); }
    private static void RequireJointHandle(MutableJointHandle handle, Dictionary<uint, ulong> lifetimes)
    {
        if (handle.Id == 0 || handle.Generation == 0 || !lifetimes.TryGetValue(handle.Id, out ulong current)
            || current != handle.Generation) throw new EcsException("MUTABLE_JOINT_STALE_HANDLE");
    }
    private static void ValidateJointEndpoints(EcsWorld ecs, RigidDynamicsWorld physics, Command command)
    {
        void Endpoint(EcsEntityHandle handle, uint collider)
        {
            var entity = ecs.Get(handle);
            if (!entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId)
                || ecs.GetComponent(entity.Id, EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw != collider
                || !physics.Bodies.Any(b => b.State.Definition.Id == collider))
                throw new EcsException("MUTABLE_JOINT_ENDPOINT");
        }
        Endpoint(command.Ecs.Handle, command.Joint.BodyA); Endpoint(command.EndpointB, command.Joint.BodyB);
    }
    private void ValidateJointLifetimes(EcsWorld ecs, RigidDynamicsWorld physics, Dictionary<uint, ulong> lifetimes, ulong next)
    {
        if (!_jointTopology)
        {
            if (lifetimes.Count != 0 || next != 1) throw new EcsException("MUTABLE_JOINT_PROFILE");
            return;
        }
        if (next == 0 || lifetimes.Count > RigidDynamicsWorld.MaximumJoints
            || !lifetimes.Keys.Order().SequenceEqual(physics.Joints.Select(j => j.Id))
            || lifetimes.Values.Any(g => g == 0 || g >= next) || lifetimes.Values.Distinct().Count() != lifetimes.Count)
            throw new EcsException("MUTABLE_JOINT_LIFETIMES");
        var owners = BindingOwners(ecs);
        if (physics.Joints.Any(j => !owners.ContainsKey(j.BodyA) || !owners.ContainsKey(j.BodyB)))
            throw new EcsException("MUTABLE_JOINT_ENDPOINT");
    }
}
