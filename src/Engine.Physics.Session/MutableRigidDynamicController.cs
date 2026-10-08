using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    internal void ValidateDynamicControllerCommands(EntityId entity, EcsEntityHandle handle,
        DynamicCapsuleControllerSettings settings)
    { Outside(); ValidateDynamicControllerCommandsCore(entity, handle, settings); }

    private void ValidateDynamicControllerCommandsCore(EntityId entity, EcsEntityHandle handle,
        DynamicCapsuleControllerSettings settings)
    {
        if (!_authoringTopology || !_jointTopology) throw new EcsException("MUTDYN_SESSION_PROFILE");
        if (_ecs.Get(handle).Id != entity || GetControllerCollider(_ecs, handle) != settings.BodyId)
            throw new EcsException("MUTDYN_CONTROLLER_OWNER");
        ValidateDynamicControllerPhysics(_physics, settings);
        foreach (var command in _pending)
        {
            ValidateCommand(command);
            switch (command.Kind)
            {
                case Kind.CreateBody:
                {
                    var addition = DecodeBody(command.Body!); var body = addition.Body;
                    if (body.IsKinematic) throw new EcsException("MUTDYN_KINEMATIC_PROFILE");
                    if (body.Geometry is null || body.Geometry.ShapeKind is not
                        (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
                        throw new EcsException("MUTDYN_PRIMITIVE_PROFILE");
                    if (!body.IsStatic && !addition.Continuous) throw new EcsException("MUTDYN_DYNAMIC_CCD_REQUIRED");
                    if (body.State.Definition.Id == settings.BodyId || command.Ecs.Entity!.Id == entity)
                        throw new EcsException("MUTDYN_PINNED_CONTROLLER");
                    break;
                }
                case Kind.Create:
                    if (command.Ecs.Entity!.Id == entity) throw new EcsException("MUTDYN_PINNED_CONTROLLER");
                    break;
                case Kind.Destroy:
                    if (command.Ecs.Handle == handle) throw new EcsException("MUTDYN_PINNED_CONTROLLER");
                    break;
                case Kind.Add:
                case Kind.Set:
                case Kind.Remove:
                    break;
                case Kind.CreateJoint:
                case Kind.DestroyJoint:
                    throw new EcsException("MUTDYN_JOINT_UNSUPPORTED");
                case Kind.CreatePlane:
                case Kind.CreateMesh:
                case Kind.DestroyTerrain:
                    throw new EcsException("MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
                case Kind.EditBody:
                    throw new EcsException("MUTDYN_BODY_EDIT_UNSUPPORTED");
                default: throw new EcsException("MUTDYN_COMMAND_KIND");
            }
        }
    }
    // Cheap immutable mode/metadata checks between FIFO commands. Full current
    // geometry and support validation belongs to DynamicCapsuleControllerWorld.
    private static void ValidateDynamicControllerPhysics(RigidDynamicsWorld physics,
        DynamicCapsuleControllerSettings settings)
    {
        if (physics.ScaleProfileEnabled) throw new EcsException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if (!physics.ContactManifoldCcdProfile) throw new EcsException("MUTDYN_MANIFOLD_CCD_REQUIRED");
        if (physics.Joints.Length != 0) throw new EcsException("MUTDYN_JOINT_UNSUPPORTED");
        if (!physics.KinematicBodies.AsSpan().SequenceEqual(new[] { settings.BodyId }))
            throw new EcsException("MUTDYN_KINEMATIC_PROFILE");
        if (physics.PendingKinematicTargets.Length != 0) throw new EcsException("MUTDYN_EXTERNAL_TARGET_UNSUPPORTED");
        var bodies = physics.Bodies;
        if (bodies.Any(b => b.Geometry is null || b.Geometry.ShapeKind is not
            (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)))
            throw new EcsException("MUTDYN_PRIMITIVE_PROFILE");
        var actor = bodies.Where(b => b.State.Definition.Id == settings.BodyId).ToArray();
        if (actor.Length != 1 || !actor[0].IsStatic || !actor[0].IsKinematic
            || actor[0].Geometry?.ShapeKind != RigidGeometryKind.Capsule
            || actor[0].State.Orientation != PhysicsQuaternion.Identity || actor[0].State.AngularMomentum != default)
            throw new EcsException("MUTDYN_CONTROLLER_BODY");
        if (physics.CollisionConfiguration?.Filters.Any(f => f.Id == settings.BodyId && f.IsTrigger) == true)
            throw new EcsException("MUTDYN_CONTROLLER_TRIGGER");
        var dynamicIds = bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).Order().ToArray();
        if (!physics.ContinuousBodies.AsSpan().SequenceEqual(dynamicIds))
            throw new EcsException("MUTDYN_DYNAMIC_CCD_REQUIRED");
    }
    internal MutableDynamicControllerStepResult StepDynamicController(DynamicCapsuleControllerSettings settings,
        DynamicCapsuleControllerState state, CapsuleControllerInput? input,
        IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var originalOwners = BindingOwners(_ecs);
            if (!originalOwners.TryGetValue(settings.BodyId, out var actor)) throw new EcsException("MUTDYN_CONTROLLER_OWNER");
            ValidateDynamicControllerCommandsCore(actor.Id, actor.Handle, settings);
            var previous = DynamicCapsuleControllerWorld.Resume(_physics, settings, state, input);
            var ecs = EcsWorld.Load(_ecs.Save()); var physics = RigidDynamicsWorld.Load(_physics.Save());
            var lifetimes = new Dictionary<uint, ulong>(_jointLifetimes); ulong next = _nextJointGeneration;
            var topology = new List<MutableRigidTopologyEvent>();
            foreach (var command in _pending)
            {
                Apply(ecs, ref physics, command, topology, lifetimes, ref next);
                ValidateDynamicControllerPhysics(physics, settings);
                if (ecs.Get(actor.Handle).Id != actor.Id || GetControllerCollider(ecs, actor.Handle) != settings.BodyId)
                    throw new EcsException("MUTDYN_CONTROLLER_OWNER");
            }
            bool changed = !originalOwners.OrderBy(x => x.Key).SequenceEqual(BindingOwners(ecs).OrderBy(x => x.Key))
                || !physics.Save().AsSpan().SequenceEqual(_physics.Save());
            var controller = previous.WithTopologyChanges(physics);
            var controlled = controller.Step(); physics = controller.World;
            foreach (var binding in Bindings(ecs))
                if (Pose(binding.ColliderId, physics) is { } pose) ecs.Set(ecs.Get(binding.EntityId).Handle, pose);
            var stepped = ecs.Step(systems);
            Validate(ecs, physics); _ = SaveCandidate(ecs, physics, [], lifetimes, next);
            var owners = BindingOwners(ecs);
            var impulseEvents = controlled.Dynamics.Events.Select(e =>
            {
                var a = owners[e.Contact.BodyA]; var b = owners[e.Contact.BodyB];
                return new MutableDynamicControllerImpulseEvent(e, a.Id, a.Handle, b.Id, b.Handle);
            }).ToArray();
            var triggerEvents = new List<MutableRigidTopologyEvent>();
            MapEvents(controlled.Dynamics.TriggerEvents, owners, owners, triggerEvents);
            var result = new MutableDynamicControllerStepResult(controlled, stepped, topology.ToArray(), changed,
                impulseEvents, triggerEvents.ToArray());
            _ecs = ecs; _physics = physics; _pending = []; _jointLifetimes = lifetimes; _nextJointGeneration = next;
            return result;
        }
        finally { _busy = false; }
    }
}
