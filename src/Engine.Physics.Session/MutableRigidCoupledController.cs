using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    internal bool CoupledConvexHullProfileEnabled
    {get{Outside();return _physics.ConvexHullProfileEnabled||_pending.Any(c=>c.Kind==Kind.CreateBody&&DecodeBody(c.Body!).Body.Geometry?.ContainsConvexHull==true);}}
    internal void ValidateCoupledControllerCommands(CoupledControllerActorState[] actors)
    {Outside();ValidateCoupledControllerCommandsCore(actors);}
    private void ValidateCoupledControllerCommandsCore(CoupledControllerActorState[] actors)
    {
        if(!_editableController||!_authoringTopology||!_jointTopology)throw new EcsException("CPLCTL_SESSION_PROFILE");
        var definitions=actors.Select(a=>a.Settings).ToArray();CoupledCapsuleControllers.ValidateProfile(_physics,definitions);
        foreach(var actor in actors)if(_ecs.Get(actor.Handle).Id!=actor.Entity||GetControllerCollider(_ecs,actor.Handle)!=actor.Settings.BodyId)throw new EcsException("CPLCTL_CONTROLLER_OWNER");
        var joints=_physics.Joints.ToDictionary(j=>j.Id);
        foreach(var command in _pending)
        {
            ValidateCommand(command);
            if((command.Kind is Kind.Destroy or Kind.DestroyTerrain)&&actors.Any(a=>a.Handle==command.Ecs.Handle)
                ||(command.Kind is Kind.Create or Kind.CreateBody or Kind.CreatePlane or Kind.CreateMesh)&&actors.Any(a=>a.Entity==command.Ecs.Entity!.Id))throw new EcsException("CPLCTL_PINNED_CONTROLLER");
            if(command.Kind==Kind.CreateBody)
            {
                var addition=DecodeBody(command.Body!);var body=addition.Body;
                if(actors.Any(a=>a.Settings.BodyId==body.State.Definition.Id)||!CoupledCapsuleControllers.SupportsTerrainGeometry(body.Geometry))throw new EcsException("CPLCTL_BODY_PROFILE");
                if(!body.IsStatic&&!addition.Continuous)throw new EcsException("CPLCTL_DYNAMIC_CCD_REQUIRED");
            }
            if(command.Kind==Kind.EditBody&&actors.Any(a=>a.Handle==command.Ecs.Handle)&&command.Replacement.Kind!=RigidGeometryKind.Capsule)throw new EcsException("CPLCTL_ACTOR_SHAPE");
            if(command.Kind==Kind.CreateJoint)
            {
                foreach(var actor in actors)ValidateJointControllerJoint(_physics,new(actor.Settings.BodyId,actor.Settings.SkinRaw),command.Joint);
                if(!joints.TryAdd(command.Joint.Id,command.Joint))throw new EcsException("JOINT_TOPOLOGY_ID_CONFLICT");
            }
            if(command.Kind==Kind.EditJoint)
            {
                foreach(var actor in actors)ValidateJointControllerJoint(_physics,new(actor.Settings.BodyId,actor.Settings.SkinRaw),command.Joint);
                if(!joints.TryGetValue(command.JointHandle.Id,out var current)||current!=command.ExpectedJoint)throw new EcsException("MUTABLE_JOINT_CAS");
                joints[command.JointHandle.Id]=command.Joint;
            }
            if(command.Kind==Kind.DestroyJoint)joints.Remove(command.JointHandle.Id);
            ValidateJointControllerRowBudget(joints.Values);
        }
    }
    internal CoupledControllerStepResult StepCoupledControllers(CoupledControllerActorState[] actors,
        MutableControllerKinematicTarget[] targets,KinematicAngularRate[] rates,CoupledBodyImpulse[] impulses,IEnumerable<EcsSystemInvocation>? systems)
    {
        Outside();_busy=true;
        try
        {
            ValidateCoupledControllerCommandsCore(actors);var originalOwners=BindingOwners(_ecs);
            var ecs=EcsWorld.Load(_ecs.Save());var physics=RigidDynamicsWorld.Load(_physics.Save());
            var lifetimes=new Dictionary<uint,ulong>(_jointLifetimes);ulong next=_nextJointGeneration;var topology=new List<MutableRigidTopologyEvent>();
            var settings=actors.Select(a=>a.Settings).ToArray();
            foreach(var command in _pending)
            {
                Apply(ecs,ref physics,command,topology,lifetimes,ref next);CoupledCapsuleControllers.ValidateProfile(physics,settings);
                foreach(var actor in actors)if(ecs.Get(actor.Handle).Id!=actor.Entity||GetControllerCollider(ecs,actor.Handle)!=actor.Settings.BodyId)throw new EcsException("CPLCTL_CONTROLLER_OWNER");
            }
            bool changed=!physics.Save().AsSpan().SequenceEqual(_physics.Save())||!originalOwners.OrderBy(p=>p.Key).SequenceEqual(BindingOwners(ecs).OrderBy(p=>p.Key));
            if(changed)actors=actors.Select(a=>a with{State=CoupledCapsuleControllers.Reprobe(physics,a.Settings,a.State,settings)}).ToArray();
            physics.SetKinematicTargets(targets.Select(t=>
            {
                if(ecs.Get(t.Handle).Id!=t.Entity)throw new EcsException("CPLCTL_PLATFORM_OWNER");uint id=GetControllerCollider(ecs,t.Handle);
                if(actors.Any(a=>a.Settings.BodyId==id))throw new EcsException("CPLCTL_PLATFORM_OWNER");return new KinematicTarget(id,t.Position,t.Orientation);
            }));
            var kicks=impulses.Select(i=>
            {if(ecs.Get(i.Handle).Id!=i.Entity)throw new EcsException("CPLCTL_IMPULSE_OWNER");return new BodyImpulse(GetControllerCollider(ecs,i.Handle),i.Impulse,i.WorldOffset);}).ToArray();
            var ordered=actors.OrderBy(a=>a.Settings.BodyId).ToArray();
            var numeric=CoupledCapsuleControllers.Step(physics,ordered.Select(a=>new CoupledControllerActor(a.Settings,a.State,a.PendingInput??new(default))),rates,impulses:kicks);
            physics=numeric.World;var states=ordered.Select((a,i)=>(a.Settings.BodyId,State:numeric.States[i])).ToDictionary(p=>p.BodyId,p=>p.State);
            foreach(var binding in Bindings(ecs))if(Pose(binding.ColliderId,physics) is {} pose)ecs.Set(ecs.Get(binding.EntityId).Handle,pose);
            var completed=ecs.Step(systems);Validate(ecs,physics);_=SaveCandidate(ecs,physics,[],lifetimes,next);
            var owners=BindingOwners(ecs);
            var events=numeric.Dynamics.Events.Select(e=>{var a=owners[e.Contact.BodyA];var b=owners[e.Contact.BodyB];return new EditableControllerImpulseEvent(e,a.Id,a.Handle,b.Id,b.Handle);}).ToArray();
            MapEvents(numeric.Dynamics.TriggerEvents,owners,owners,topology);
            var result=new CoupledControllerStepResult(actors.Select(a=>a with{State=states[a.Settings.BodyId],PendingInput=null}).ToArray(),numeric.Dynamics,completed,topology.ToArray(),events);
            _ecs=ecs;_physics=physics;_pending=[];_jointLifetimes=lifetimes;_nextJointGeneration=next;return result;
        }
        finally{_busy=false;}
    }
}
