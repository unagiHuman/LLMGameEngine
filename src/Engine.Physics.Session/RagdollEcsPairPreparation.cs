using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class RagdollEcsSession
{
    // These expected components contain only immutable fixed definitions. They
    // are established after complete constructor/Load acceptance and carried
    // only through private forks and identity-preserving edits/restores.
    private sealed record PairDefinitions(string[] Names, EcsComponent[] Bindings, EcsComponent?[] Bones);

    private sealed class PairPoses(RigidDynamicsWorld physics, EcsComponent?[] poses)
    {
        private readonly RigidDynamicsWorld _physics = physics;
        private readonly long _tick = physics.Tick;
        internal EcsComponent?[] Poses { get; } = poses;
        internal bool Matches(RigidDynamicsWorld current) => ReferenceEquals(_physics, current) && _tick == current.Tick;
    }

    private static Dictionary<uint, ContactBody> ReadBodies(RigidDynamicsWorld physics)
    {
        var span = physics.AcceptedRagdollBodies;
        var bodies = new Dictionary<uint, ContactBody>(span.Length);
        foreach (var body in span) bodies.Add(body.State.Definition.Id, body);
        return bodies;
    }

    private PairDefinitions PrepareDefinitions(RagdollPoseBridge bridge)
    {
        var physics = bridge.PhysicsAcceptedForSession;
        var bodies = ReadBodies(physics); var meshes = physics.Meshes.ToDictionary(mesh => mesh.Id);
        var bones = new Dictionary<uint, RagdollBoneBinding>();
        foreach (var bone in bridge.AcceptedBindings) bones.Add(bone.BodyId, bone);
        var names = new string[_roots.Length]; var bindings = new EcsComponent[_roots.Length]; var mapped = new EcsComponent?[_roots.Length];
        for (int i = 0; i < _roots.Length; i++)
        {
            uint id = _roots[i].ColliderId; names[i] = Name(id); bindings[i] = Binding(id, bodies, meshes);
            if (bones.TryGetValue(id, out var bone)) mapped[i] = BoneBinding(bone, bridge.InstanceId);
        }
        return new(names, bindings, mapped);
    }

    private PairPoses PreparePoses(RagdollPoseBridge bridge)
    {
        var physics = bridge.PhysicsAcceptedForSession;
        var bodies = ReadBodies(physics); var meshes = physics.Meshes.ToDictionary(mesh => mesh.Id);
        var poses = new EcsComponent?[_roots.Length];
        for (int i = 0; i < _roots.Length; i++) poses[i] = Pose(_roots[i].ColliderId, bodies, meshes);
        return new(physics, poses);
    }
}
