using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    internal void ValidateIntegratedControllerCommands(EntityId entity, EcsEntityHandle handle, CapsuleControllerSettings settings)
    { Outside(); ValidateIntegratedControllerCommandsCore(entity, handle, settings); }
    private void ValidateIntegratedControllerCommandsCore(EntityId entity, EcsEntityHandle handle, CapsuleControllerSettings settings)
    {
        if (!_editableController || !_authoringTopology || !_jointTopology || _ecs.Get(handle).Id != entity || GetControllerCollider(_ecs, handle) != settings.BodyId)
            throw new EcsException("INTCTL_SESSION_OWNER");
        IntegratedCapsuleController.ValidateProfile(_physics, settings);
        var joints = _physics.Joints.ToDictionary(j => j.Id);
        foreach (var command in _pending)
        {
            ValidateCommand(command);
            if (command.Kind is Kind.Destroy or Kind.DestroyTerrain && command.Ecs.Handle == handle
                || command.Kind is Kind.Create or Kind.CreateBody or Kind.CreatePlane or Kind.CreateMesh && command.Ecs.Entity!.Id == entity)
                throw new EcsException("INTCTL_PINNED_CONTROLLER");
            if (command.Kind == Kind.CreateBody)
            {
                var addition = DecodeBody(command.Body!); var body = addition.Body;
                if (body.State.Definition.Id == settings.BodyId || body.Geometry?.ShapeKind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule)) throw new EcsException("INTCTL_BODY_PROFILE");
                if (!body.IsStatic && !addition.Continuous) throw new EcsException("INTCTL_DYNAMIC_CCD_REQUIRED");
            }
            if (command.Kind == Kind.EditBody && command.Ecs.Handle == handle && command.Replacement.Kind != RigidGeometryKind.Capsule) throw new EcsException("INTCTL_ACTOR_SHAPE");
            if (command.Kind == Kind.CreateJoint)
            {
                ValidateJointControllerJoint(_physics, new(settings.BodyId, settings.SkinRaw), command.Joint);
                if (!joints.TryAdd(command.Joint.Id, command.Joint)) throw new EcsException("JOINT_TOPOLOGY_ID_CONFLICT");
            }
            if (command.Kind == Kind.DestroyJoint) joints.Remove(command.JointHandle.Id);
            ValidateJointControllerRowBudget(joints.Values);
        }
    }
    internal IntegratedControllerStepResult StepIntegratedController(EntityId entity, EcsEntityHandle handle,
        CapsuleControllerSettings settings, CapsuleControllerState state, CapsuleControllerInput? input,
        MutableControllerKinematicTarget[] targets, KinematicYawRate[] rates, IEnumerable<EcsSystemInvocation>? systems)
    {
        Outside(); _busy = true;
        try
        {
            ValidateIntegratedControllerCommandsCore(entity, handle, settings);
            var originalOwners = BindingOwners(_ecs); var ecs = EcsWorld.Load(_ecs.Save()); var physics = RigidDynamicsWorld.Load(_physics.Save());
            var lifetimes = new Dictionary<uint, ulong>(_jointLifetimes); ulong next = _nextJointGeneration; var topology = new List<MutableRigidTopologyEvent>();
            foreach (var command in _pending)
            {
                Apply(ecs, ref physics, command, topology, lifetimes, ref next); IntegratedCapsuleController.ValidateProfile(physics, settings);
                if (ecs.Get(handle).Id != entity || GetControllerCollider(ecs, handle) != settings.BodyId) throw new EcsException("INTCTL_CONTROLLER_OWNER");
            }
            bool changed = !physics.Save().AsSpan().SequenceEqual(_physics.Save()) || !originalOwners.OrderBy(p => p.Key).SequenceEqual(BindingOwners(ecs).OrderBy(p => p.Key));
            if (changed) state = IntegratedCapsuleController.Reprobe(physics, settings, state);
            var numericTargets = targets.Select(t =>
            {
                if (ecs.Get(t.Handle).Id != t.Entity) throw new EcsException("INTCTL_PLATFORM_OWNER");
                uint id = GetControllerCollider(ecs, t.Handle); if (id == settings.BodyId) throw new EcsException("INTCTL_PLATFORM_OWNER");
                return new KinematicTarget(id, t.Position, t.Orientation);
            }).ToArray();
            physics.SetKinematicTargets(numericTargets);
            var controlled = IntegratedCapsuleController.Step(physics, settings, state, input ?? new(default), rates);
            physics = controlled.World;
            foreach (var binding in Bindings(ecs)) if (Pose(binding.ColliderId, physics) is {} pose) ecs.Set(ecs.Get(binding.EntityId).Handle, pose);
            var completed = ecs.Step(systems); Validate(ecs, physics); _ = SaveCandidate(ecs, physics, [], lifetimes, next);
            var owners = BindingOwners(ecs);
            var impulses = controlled.Dynamics.Events.Select(e =>
            { var a = owners[e.Contact.BodyA]; var b = owners[e.Contact.BodyB]; return new EditableControllerImpulseEvent(e, a.Id, a.Handle, b.Id, b.Handle); }).ToArray();
            MapEvents(controlled.Dynamics.TriggerEvents, owners, owners, topology);
            var result = new IntegratedControllerStepResult(controlled.State, controlled.Dynamics, completed, topology.ToArray(), impulses);
            _ecs = ecs; _physics = physics; _pending = []; _jointLifetimes = lifetimes; _nextJointGeneration = next; return result;
        }
        finally { _busy = false; }
    }
}
