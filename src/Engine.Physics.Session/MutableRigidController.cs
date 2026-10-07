using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    // Only the v15 wrapper calls this hook. The existing rigid driver and
    // RIGSES12/13/14 codecs do not acquire controller state or new commands.
    internal void ValidateControllerCommands(EntityId entity, EcsEntityHandle handle, CapsuleControllerSettings settings)
    {
        Outside(); ValidateControllerCommandsCore(entity, handle, settings);
    }

    private void ValidateControllerCommandsCore(EntityId entity, EcsEntityHandle handle, CapsuleControllerSettings settings)
    {
        if (!_authoringTopology || !_jointTopology) throw new EcsException("MUTCTL_SESSION_PROFILE");
        if (_ecs.Get(handle).Id != entity || GetControllerCollider(_ecs, handle) != settings.BodyId)
            throw new EcsException("MUTCTL_CONTROLLER_OWNER");
        ValidateControllerPhysics(_physics, settings);
        foreach (var command in _pending)
        {
            ValidateCommand(command);
            if (command.Kind is Kind.CreateJoint or Kind.DestroyJoint) throw new EcsException("MUTCTL_JOINT_PROFILE");
            if (command.Kind == Kind.CreateBody && !DecodeBody(command.Body!).Body.IsStatic)
                throw new EcsException("MUTCTL_DYNAMIC_BODY");
            if ((command.Kind is Kind.Destroy or Kind.DestroyTerrain) && command.Ecs.Handle == handle)
                throw new EcsException("MUTCTL_PINNED_CONTROLLER");
            if (command.Kind == Kind.EditBody && command.Ecs.Handle == handle
                && command.Replacement.Kind != RigidGeometryKind.Capsule)
                throw new EcsException("MUTCTL_CONTROLLER_SHAPE");
        }
    }

    private static uint GetControllerCollider(EcsWorld ecs, EcsEntityHandle handle)
    {
        var entity = ecs.Get(handle);
        return checked((uint)ecs.GetComponent(entity.Id, EcsPhysicsSession.BindingComponentId)
            .Get(EcsPhysicsSession.ColliderIdField).Raw);
    }

    private static void ValidateControllerPhysics(RigidDynamicsWorld physics, CapsuleControllerSettings settings)
    {
        if (physics.ScaleProfileEnabled) throw new EcsException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if (physics.Bodies.Any(b => !b.IsStatic)) throw new EcsException("MUTCTL_DYNAMIC_BODY");
        if (physics.Joints.Length != 0) throw new EcsException("MUTCTL_JOINT_PROFILE");
        var actor = physics.Bodies.Where(b => b.State.Definition.Id == settings.BodyId).ToArray();
        if (actor.Length != 1 || !actor[0].IsKinematic || actor[0].Geometry?.ShapeKind != RigidGeometryKind.Capsule
            || actor[0].State.Orientation != PhysicsQuaternion.Identity || actor[0].State.AngularMomentum != default)
            throw new EcsException("MUTCTL_CONTROLLER_BODY");
        if (physics.PendingKinematicTargets.Any(t => t.BodyId == settings.BodyId))
            throw new EcsException("MUTCTL_CONTROLLER_TARGET");
    }

    internal MutableControllerStepResult StepController(CapsuleControllerSettings settings, CapsuleControllerState state,
        CapsuleControllerInput? input, IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var originalOwners = BindingOwners(_ecs);
            if (!originalOwners.TryGetValue(settings.BodyId, out var actor)) throw new EcsException("MUTCTL_CONTROLLER_OWNER");
            ValidateControllerCommandsCore(actor.Id, actor.Handle, settings);
            var previous = CapsuleControllerWorld.Resume(_physics, settings, state, input);
            var ecs = EcsWorld.Load(_ecs.Save()); var physics = RigidDynamicsWorld.Load(_physics.Save());
            var lifetimes = new Dictionary<uint, ulong>(_jointLifetimes); ulong next = _nextJointGeneration;
            var topology = new List<MutableRigidTopologyEvent>();
            foreach (var command in _pending)
            {
                Apply(ecs, ref physics, command, topology, lifetimes, ref next);
                ValidateControllerPhysics(physics, settings);
                if (ecs.Get(actor.Handle).Id != actor.Id || GetControllerCollider(ecs, actor.Handle) != settings.BodyId)
                    throw new EcsException("MUTCTL_CONTROLLER_OWNER");
            }
            // A collider can be removed and recreated with identical numeric
            // bytes. Its complete ECS owner still changes and invalidates proof.
            bool ownersChanged = !originalOwners.OrderBy(x => x.Key).SequenceEqual(BindingOwners(ecs).OrderBy(x => x.Key));
            bool changed = ownersChanged || !physics.Save().AsSpan().SequenceEqual(_physics.Save());
            var controller = previous.WithTopologyChanges(physics, ownersChanged);
            var controlled = controller.Step(); physics = controller.World;
            foreach (var binding in Bindings(ecs))
                if (Pose(binding.ColliderId, physics) is { } pose) ecs.Set(ecs.Get(binding.EntityId).Handle, pose);
            var stepped = ecs.Step(systems);
            Validate(ecs, physics); _ = SaveCandidate(ecs, physics, [], lifetimes, next);
            var result = new MutableControllerStepResult(controlled, stepped, topology.ToArray(), changed);
            _ecs = ecs; _physics = physics; _pending = []; _jointLifetimes = lifetimes; _nextJointGeneration = next;
            return result;
        }
        finally { _busy = false; }
    }
}
