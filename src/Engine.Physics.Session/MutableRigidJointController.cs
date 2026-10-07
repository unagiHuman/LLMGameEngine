using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    internal void ValidateJointControllerCommands(EntityId entity, EcsEntityHandle handle,
        JointCapsuleControllerSettings settings)
    { Outside(); ValidateJointControllerCommandsCore(entity, handle, settings); }

    private void ValidateJointControllerCommandsCore(EntityId entity, EcsEntityHandle handle,
        JointCapsuleControllerSettings settings)
    {
        if (!_authoringTopology || !_jointTopology) throw new EcsException("MUTJNT_SESSION_PROFILE");
        if (_ecs.Get(handle).Id != entity || GetControllerCollider(_ecs, handle) != settings.BodyId)
            throw new EcsException("MUTJNT_CONTROLLER_OWNER");
        ValidateJointControllerPhysics(_physics, settings);
        var pendingJoints = _physics.Joints.ToDictionary(j => j.Id);
        foreach (var command in _pending)
        {
            ValidateCommand(command);
            switch (command.Kind)
            {
                case Kind.CreateBody:
                {
                    var addition = DecodeBody(command.Body!); var body = addition.Body;
                    if (body.IsKinematic) throw new EcsException("MUTJNT_KINEMATIC_PROFILE");
                    if (body.Geometry is null || body.Geometry.ShapeKind is not
                        (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
                        throw new EcsException("MUTJNT_PRIMITIVE_PROFILE");
                    if (!body.IsStatic && !addition.Continuous) throw new EcsException("MUTJNT_DYNAMIC_CCD_REQUIRED");
                    if (body.State.Definition.Id == settings.BodyId || command.Ecs.Entity!.Id == entity)
                        throw new EcsException("MUTJNT_PINNED_CONTROLLER");
                    break;
                }
                case Kind.Create:
                    if (command.Ecs.Entity!.Id == entity) throw new EcsException("MUTJNT_PINNED_CONTROLLER");
                    break;
                case Kind.Destroy:
                    if (command.Ecs.Handle == handle) throw new EcsException("MUTJNT_PINNED_CONTROLLER");
                    break;
                case Kind.Add:
                case Kind.Set:
                case Kind.Remove:
                    break;
                case Kind.CreateJoint:
                    ValidateJointControllerJoint(_physics, settings, command.Joint);
                    if (!pendingJoints.TryAdd(command.Joint.Id, command.Joint))
                        throw new EcsException("JOINT_TOPOLOGY_ID_CONFLICT");
                    break;
                case Kind.DestroyJoint:
                    pendingJoints.Remove(command.JointHandle.Id);
                    break;
                case Kind.CreatePlane:
                case Kind.CreateMesh:
                case Kind.DestroyTerrain:
                    throw new EcsException("MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
                case Kind.EditBody:
                    throw new EcsException("MUTJNT_BODY_EDIT_UNSUPPORTED");
                default: throw new EcsException("MUTJNT_COMMAND_KIND");
            }
            ValidateJointControllerRowBudget(pendingJoints.Values);
        }
    }
    // Cheap immutable mode/metadata checks between FIFO commands. Full current
    // geometry and support validation belongs to JointCapsuleControllerWorld.
    private static void ValidateJointControllerPhysics(RigidDynamicsWorld physics,
        JointCapsuleControllerSettings settings)
    {
        if (physics.ScaleProfileEnabled) throw new EcsException("CONTROLLER_WORLD_SCALE_UNSUPPORTED");
        if (!physics.ContactManifoldCcdProfile) throw new EcsException("MUTJNT_MANIFOLD_CCD_REQUIRED");
        if (!physics.KinematicBodies.AsSpan().SequenceEqual(new[] { settings.BodyId }))
            throw new EcsException("MUTJNT_KINEMATIC_PROFILE");
        if (physics.PendingKinematicTargets.Length != 0) throw new EcsException("MUTJNT_EXTERNAL_TARGET_UNSUPPORTED");
        var bodies = physics.Bodies;
        if (bodies.Any(b => b.Geometry is null || b.Geometry.ShapeKind is not
            (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)))
            throw new EcsException("MUTJNT_PRIMITIVE_PROFILE");
        var actor = bodies.Where(b => b.State.Definition.Id == settings.BodyId).ToArray();
        if (actor.Length != 1 || !actor[0].IsStatic || !actor[0].IsKinematic
            || actor[0].Geometry?.ShapeKind != RigidGeometryKind.Capsule
            || actor[0].State.Orientation != PhysicsQuaternion.Identity || actor[0].State.AngularMomentum != default)
            throw new EcsException("MUTJNT_CONTROLLER_BODY");
        if (physics.CollisionConfiguration?.Filters.Any(f => f.Id == settings.BodyId && f.IsTrigger) == true)
            throw new EcsException("MUTJNT_CONTROLLER_TRIGGER");
        var dynamicIds = bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).Order().ToArray();
        if (!physics.ContinuousBodies.AsSpan().SequenceEqual(dynamicIds))
            throw new EcsException("MUTJNT_DYNAMIC_CCD_REQUIRED");
        foreach (var joint in physics.Joints) ValidateJointControllerJoint(physics, settings, joint);
        ValidateJointControllerRowBudget(physics.Joints);
    }
    private static void ValidateJointControllerJoint(RigidDynamicsWorld physics,
        JointCapsuleControllerSettings settings, JointDefinition joint)
    {
        if (joint.BodyA == settings.BodyId || joint.BodyB == settings.BodyId)
            throw new EcsException("MUTJNT_ACTOR_ENDPOINT");
        var bodies = physics.Bodies.ToDictionary(b => b.State.Definition.Id);
        if (!bodies.TryGetValue(joint.BodyA, out var a) || !bodies.TryGetValue(joint.BodyB, out var b))
            throw new EcsException("MUTJNT_JOINT_BODY_ENDPOINT");
        if (a.IsKinematic || b.IsKinematic) throw new EcsException("MUTJNT_JOINT_KINEMATIC_ENDPOINT");
        if (physics.CollisionConfiguration?.Filters.Any(f =>
            (f.Id == joint.BodyA || f.Id == joint.BodyB) && f.IsTrigger) == true)
            throw new EcsException("MUTJNT_TRIGGER_ENDPOINT");
        if (a.IsStatic && b.IsStatic) throw new EcsException("MUTJNT_JOINT_STATIC_ENDPOINTS");
        RigidJointSolver.Validate(joint, a, b);
    }
    private static void ValidateJointControllerRowBudget(IEnumerable<JointDefinition> joints)
    {
        int rows = 0;
        foreach (var joint in joints)
        {
            rows = checked(rows + RigidJointSolver.MaximumConstraintRows(joint));
            if (rows > 32) throw new EcsException("MUTJNT_JOINT_ROW_BUDGET");
        }
    }
    internal MutableJointControllerStepResult StepJointController(JointCapsuleControllerSettings settings,
        JointCapsuleControllerState state, CapsuleControllerInput? input,
        IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var originalOwners = BindingOwners(_ecs);
            if (!originalOwners.TryGetValue(settings.BodyId, out var actor)) throw new EcsException("MUTJNT_CONTROLLER_OWNER");
            ValidateJointControllerCommandsCore(actor.Id, actor.Handle, settings);
            var previous = JointCapsuleControllerWorld.Resume(_physics, settings, state, input);
            var ecs = EcsWorld.Load(_ecs.Save()); var physics = RigidDynamicsWorld.Load(_physics.Save());
            var lifetimes = new Dictionary<uint, ulong>(_jointLifetimes); ulong next = _nextJointGeneration;
            var topology = new List<MutableRigidTopologyEvent>();
            foreach (var command in _pending)
            {
                Apply(ecs, ref physics, command, topology, lifetimes, ref next);
                ValidateJointControllerPhysics(physics, settings);
                if (ecs.Get(actor.Handle).Id != actor.Id || GetControllerCollider(ecs, actor.Handle) != settings.BodyId)
                    throw new EcsException("MUTJNT_CONTROLLER_OWNER");
            }
            bool changed = !originalOwners.OrderBy(x => x.Key).SequenceEqual(BindingOwners(ecs).OrderBy(x => x.Key))
                || !physics.Save().AsSpan().SequenceEqual(_physics.Save())
                || next != _nextJointGeneration
                || !lifetimes.OrderBy(x => x.Key).SequenceEqual(_jointLifetimes.OrderBy(x => x.Key));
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
                return new MutableJointControllerImpulseEvent(e, a.Id, a.Handle, b.Id, b.Handle);
            }).ToArray();
            var triggerEvents = new List<MutableRigidTopologyEvent>();
            MapEvents(controlled.Dynamics.TriggerEvents, owners, owners, triggerEvents);
            var result = new MutableJointControllerStepResult(controlled, stepped, topology.ToArray(), changed,
                impulseEvents, triggerEvents.ToArray());
            _ecs = ecs; _physics = physics; _pending = []; _jointLifetimes = lifetimes; _nextJointGeneration = next;
            return result;
        }
        finally { _busy = false; }
    }
}
