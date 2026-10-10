using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    internal void ValidateEditableControllerCommands(EditableControllerProfile profile, EntityId entity,
        EcsEntityHandle handle, uint actorId, long skinRaw)
    { Outside(); ValidateEditableControllerCommandsCore(profile,entity,handle,actorId,skinRaw); }

    private void ValidateEditableControllerCommandsCore(EditableControllerProfile profile, EntityId entity,
        EcsEntityHandle handle, uint actorId, long skinRaw)
    {
        if(!_editableController || !_authoringTopology || !_jointTopology) throw new EcsException("EDITCTL_SESSION_PROFILE");
        if(_ecs.Get(handle).Id!=entity || GetControllerCollider(_ecs,handle)!=actorId) throw new EcsException("EDITCTL_CONTROLLER_OWNER");
        ValidateEditableControllerPhysics(_physics,profile,actorId,skinRaw);
        var pendingJoints=_physics.Joints.ToDictionary(j=>j.Id);
        foreach(var command in _pending)
        {
            ValidateCommand(command);
            switch(command.Kind)
            {
                case Kind.CreateBody:
                {
                    var addition=DecodeBody(command.Body!);var body=addition.Body;
                    if(body.IsKinematic)throw new EcsException("EDITCTL_KINEMATIC_PROFILE");
                    if(body.Geometry is null || body.Geometry.ShapeKind is not(RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
                        throw new EcsException("EDITCTL_PRIMITIVE_PROFILE");
                    if(!body.IsStatic&&!addition.Continuous)throw new EcsException("EDITCTL_DYNAMIC_CCD_REQUIRED");
                    if(body.State.Definition.Id==actorId||command.Ecs.Entity!.Id==entity)throw new EcsException("EDITCTL_PINNED_CONTROLLER");
                    break;
                }
                case Kind.Create:
                case Kind.CreatePlane:
                case Kind.CreateMesh:
                    if(command.Ecs.Entity!.Id==entity)throw new EcsException("EDITCTL_PINNED_CONTROLLER");
                    if(command.Kind==Kind.CreateMesh&&_physics.StabilizationV19Enabled)throw new EcsException("EDITCTL_STABILIZED_MESH_UNSUPPORTED");
                    break;
                case Kind.Destroy:
                case Kind.DestroyTerrain:
                    if(command.Ecs.Handle==handle)throw new EcsException("EDITCTL_PINNED_CONTROLLER");
                    break;
                case Kind.EditBody:
                    if(command.Ecs.Handle==handle&&command.Replacement.Kind!=RigidGeometryKind.Capsule)
                        throw new EcsException("EDITCTL_ACTOR_SHAPE");
                    break;
                case Kind.Add:
                case Kind.Set:
                case Kind.Remove:
                    break;
                case Kind.CreateJoint:
                    if(profile!=EditableControllerProfile.Joint18)throw new EcsException("EDITCTL_JOINT_UNSUPPORTED");
                    ValidateJointControllerJoint(_physics,new(actorId,skinRaw),command.Joint);
                    if(!pendingJoints.TryAdd(command.Joint.Id,command.Joint))throw new EcsException("JOINT_TOPOLOGY_ID_CONFLICT");
                    break;
                case Kind.DestroyJoint:
                    if(profile!=EditableControllerProfile.Joint18)throw new EcsException("EDITCTL_JOINT_UNSUPPORTED");
                    pendingJoints.Remove(command.JointHandle.Id);break;
                default:throw new EcsException("EDITCTL_COMMAND_KIND");
            }
            if(profile==EditableControllerProfile.Joint18)ValidateJointControllerRowBudget(pendingJoints.Values);
        }
    }
    private static void ValidateEditableControllerPhysics(RigidDynamicsWorld physics,EditableControllerProfile profile,uint actorId,long skinRaw)
    {
        if(profile==EditableControllerProfile.Dynamic16)ValidateDynamicControllerPhysics(physics,new(actorId,skinRaw));
        else if(profile==EditableControllerProfile.Joint18)ValidateJointControllerPhysics(physics,new(actorId,skinRaw));
        else throw new EcsException("EDITCTL_PROFILE");
    }

    internal EditableControllerStepResult StepEditableController(EditableControllerProfile profile,uint actorId,long skinRaw,
        uint groundId,PhysicsVector3 groundNormal,PhysicsVector3 displacement,CapsuleControllerInput? input,
        IEnumerable<EcsSystemInvocation>? systems=null)
    {
        Outside();_busy=true;
        try
        {
            var originalOwners=BindingOwners(_ecs);
            if(!originalOwners.TryGetValue(actorId,out var actor))throw new EcsException("EDITCTL_CONTROLLER_OWNER");
            ValidateEditableControllerCommandsCore(profile,actor.Id,actor.Handle,actorId,skinRaw);
            DynamicCapsuleControllerWorld? dynamic=profile==EditableControllerProfile.Dynamic16
                ? EditableControllerSession.ResumeDynamic(_physics,new(actorId,skinRaw),new(groundId,groundNormal,displacement),input):null;
            JointCapsuleControllerWorld? joint=profile==EditableControllerProfile.Joint18
                ? EditableControllerSession.ResumeJoint(_physics,new(actorId,skinRaw),new(groundId,groundNormal,displacement),input):null;
            var ecs=EcsWorld.Load(_ecs.Save());var physics=RigidDynamicsWorld.Load(_physics.Save());
            var lifetimes=new Dictionary<uint,ulong>(_jointLifetimes);ulong next=_nextJointGeneration;
            var topology=new List<MutableRigidTopologyEvent>();
            foreach(var command in _pending)
            {
                Apply(ecs,ref physics,command,topology,lifetimes,ref next);
                ValidateEditableControllerPhysics(physics,profile,actorId,skinRaw);
                if(ecs.Get(actor.Handle).Id!=actor.Id||GetControllerCollider(ecs,actor.Handle)!=actorId)throw new EcsException("EDITCTL_CONTROLLER_OWNER");
            }
            bool changed=!originalOwners.OrderBy(x=>x.Key).SequenceEqual(BindingOwners(ecs).OrderBy(x=>x.Key))
                ||!physics.Save().AsSpan().SequenceEqual(_physics.Save())||next!=_nextJointGeneration
                ||!lifetimes.OrderBy(x=>x.Key).SequenceEqual(_jointLifetimes.OrderBy(x=>x.Key));
            DynamicsStepResult dynamics;
            if(dynamic is not null)
            {
                var controlled=dynamic.WithTopologyChanges(physics);var stepped=controlled.Step();physics=controlled.World;
                dynamics=stepped.Dynamics;groundId=stepped.State.GroundId;groundNormal=stepped.State.GroundNormal;displacement=stepped.State.Displacement;
            }
            else
            {
                var controlled=joint!.WithTopologyChanges(physics);var stepped=controlled.Step();physics=controlled.World;
                dynamics=stepped.Dynamics;groundId=stepped.State.GroundId;groundNormal=stepped.State.GroundNormal;displacement=stepped.State.Displacement;
            }
            foreach(var binding in Bindings(ecs))if(Pose(binding.ColliderId,physics) is {} pose)ecs.Set(ecs.Get(binding.EntityId).Handle,pose);
            var completed=ecs.Step(systems);Validate(ecs,physics);_=SaveCandidate(ecs,physics,[],lifetimes,next);
            var owners=BindingOwners(ecs);
            var impulses=dynamics.Events.Select(e=>
            {
                var a=owners[e.Contact.BodyA];var b=owners[e.Contact.BodyB];
                return new EditableControllerImpulseEvent(e,a.Id,a.Handle,b.Id,b.Handle);
            }).ToArray();
            var triggers=new List<MutableRigidTopologyEvent>();MapEvents(dynamics.TriggerEvents,owners,owners,triggers);
            var result=new EditableControllerStepResult(physics.Tick,groundId,groundNormal,displacement,dynamics,completed,
                topology.ToArray(),changed,impulses,triggers.ToArray());
            _ecs=ecs;_physics=physics;_pending=[];_jointLifetimes=lifetimes;_nextJointGeneration=next;
            return result;
        }
        finally{_busy=false;}
    }
}
