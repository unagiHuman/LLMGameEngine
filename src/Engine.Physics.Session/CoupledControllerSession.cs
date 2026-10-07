using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct CoupledControllerDefinition(EntityId Entity, CapsuleControllerSettings Settings);
public readonly record struct CoupledControllerActorState(EntityId Entity, EcsEntityHandle Handle,
    CapsuleControllerSettings Settings, CapsuleControllerState State, CapsuleControllerInput? PendingInput);
public readonly record struct CoupledPlatformMotion(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    long StartTick, int DurationTicks, PhysicsVector3 StartPosition, PhysicsVector3 TargetPosition,
    PhysicsQuaternion Orientation, PhysicsVector3 AngularVelocity);
public readonly record struct CoupledBodyImpulse(EntityId Entity, EcsEntityHandle Handle,
    PhysicsVector3 Impulse, PhysicsVector3 WorldOffset);
public sealed record CoupledControllerStepResult(CoupledControllerActorState[] Controllers,
    DynamicsStepResult Dynamics, EcsStepResult Ecs, MutableRigidTopologyEvent[] TopologyEvents,
    EditableControllerImpulseEvent[] ImpulseEvents);

/// <summary>One rigid/ECS authority for a pinned roster of upright controllers,
/// dynamic support and platforms with world-space angular velocity.</summary>
public sealed partial class CoupledControllerSession : IControllerSceneAuthoring
{
    public const string ContractId="coupled-controller-roster-fullhandle-rigidsingle-ecs-single-dynamicsupport-vectoromega-atomic-v26";
    public const string JointTypesContractId="coupled-controller-jointtypes-cas-fullhandle-fullsave-v28";
    public const string MaterialContractId="coupled-controller-material-fullhandle-cas-fullsave-v27";
    public const string ConvexHullContractId="coupled-controller-convex-sticky-successful-owned-create-fullgeometry-support-witness-fullsave-v30";
    public const int MaximumControllers=64, MaximumMotionDurationTicks=65536;
    private const long S=Fix64.Scale;
    private MutableRigidSession _session;
    private CoupledControllerActorState[] _controllers;
    private CoupledPlatformMotion[] _motions=[];
    private MutableControllerKinematicTarget[] _targets=[];
    private CoupledBodyImpulse[] _impulses=[];
    private readonly byte[] _lineage;
    private byte[] _acceptedSnapshot=null!;
    private bool _busy;
    private bool _convexHullEnabled;
    public bool ConvexHullEnabled=>_convexHullEnabled;
    public string ConvexHullExecutionContractId=>_convexHullEnabled?ConvexHullContractId+"|"+CoupledCapsuleControllers.ConvexHullContractId+"|"+RigidDynamicsWorld.CompoundHullContractId:string.Empty;
    public long Tick=>_session.Tick;
    public int PendingCount=>_session.PendingCount;
    public int PendingInputCount=>_controllers.Count(c=>c.PendingInput is not null);
    public bool JointTypesEnabled=>_session.JointTypesEnabled;
    public MutableRigidJointEdit[] PendingJointEdits=>_session.PendingJointEdits;
    public bool MaterialsEnabled=>_session.MaterialsEnabled;
    public MutableRigidMaterialEdit[] PendingMaterialEdits=>_session.PendingMaterialEdits;
    public int MaximumPlatformMotions=>64-_controllers.Length;
    public CoupledControllerActorState[] Controllers {get{Outside();return _controllers.ToArray();}}
    public CoupledPlatformMotion[] PlatformMotions {get{Outside();return _motions.ToArray();}}
    public MutableControllerKinematicTarget[] PendingKinematicTargets {get{Outside();return _targets.ToArray();}}
    public CoupledBodyImpulse[] PendingBodyImpulses {get{Outside();return _impulses.ToArray();}}
    public MutableRigidSession Session {get{Outside();return MutableRigidSession.Load(_session.Save());}}
    public RigidDynamicsWorld Physics {get{Outside();return _session.Physics;}}
    public EcsWorld World {get{Outside();return _session.World;}}
    public EcsEntityState[] Entities {get{Outside();return _session.Entities;}}
    public EcsComponentSchema[] Schemas=>_session.Schemas;
    public EcsSystemDefinition[] Systems=>_session.Systems;
    public PhysicsEntityBinding[] PhysicsBindings {get{Outside();return _session.PhysicsBindings;}}
    public MutableJointBinding[] JointBindings {get{Outside();return _session.JointBindings;}}

    public CoupledControllerSession(RigidDynamicsWorld world,IEnumerable<PhysicsEntityBinding> bindings,
        IEnumerable<CoupledControllerDefinition> controllers,IEnumerable<EcsComponentSchema>? extraSchemas=null,
        ulong seed=1,IEnumerable<EcsSystemDefinition>? systems=null)
    {
        ArgumentNullException.ThrowIfNull(world);ArgumentNullException.ThrowIfNull(controllers);
        if(world.PendingKinematicTargets.Length!=0)throw new EcsException("CPLCTL_INITIAL_TARGETS_USE_SESSION_API");
        _session=new(world,bindings,extraSchemas,seed,systems,editableController:true);
        _convexHullEnabled=world.ConvexHullProfileEnabled;
        var definitions=controllers.Take(65).OrderBy(c=>c.Entity).ToArray();
        if(definitions.Length is <1 or >64)throw new EcsException("CPLCTL_ROSTER_COUNT");
        var settings=definitions.Select(c=>c.Settings).ToArray();CoupledCapsuleControllers.ValidateProfile(_session.Physics,settings);
        _controllers=definitions.Select(d=>new CoupledControllerActorState(d.Entity,_session.Get(d.Entity).Handle,d.Settings,
            CoupledCapsuleControllers.Initialize(_session.Physics,d.Settings,settings),null)).ToArray();
        _lineage=InitialLineage();Validate();_acceptedSnapshot=EncodeSnapshot();
    }
    private CoupledControllerSession(MutableRigidSession session,CoupledControllerActorState[] controllers,
        CoupledPlatformMotion[] motions,MutableControllerKinematicTarget[] targets,CoupledBodyImpulse[] impulses,byte[] lineage,bool convexHullEnabled=false)
    {_session=session;_controllers=controllers.ToArray();_motions=motions.ToArray();_targets=targets.ToArray();_impulses=impulses.ToArray();_lineage=lineage.ToArray();_convexHullEnabled=convexHullEnabled;Validate();_acceptedSnapshot=EncodeSnapshot();}
    private CoupledControllerSession(CoupledControllerSession accepted)
    {_session=MutableRigidSession.Load(accepted._session.Save());_controllers=accepted._controllers.ToArray();_motions=accepted._motions.ToArray();_targets=accepted._targets.ToArray();_impulses=accepted._impulses.ToArray();_lineage=accepted._lineage;_acceptedSnapshot=accepted._acceptedSnapshot;_convexHullEnabled=accepted._convexHullEnabled;}
    private void Outside(){if(_busy)throw new EcsException("CPLCTL_REENTRANT");}
    private void Commit(CoupledControllerSession candidate)
    {_session=candidate._session;_controllers=candidate._controllers;_motions=candidate._motions;_targets=candidate._targets;_impulses=candidate._impulses;_acceptedSnapshot=candidate._acceptedSnapshot;_convexHullEnabled=candidate._convexHullEnabled;}
    private void Edit(Action<CoupledControllerSession> edit)
    {Outside();_busy=true;try{var c=new CoupledControllerSession(this);edit(c);c._convexHullEnabled|=c._session.CoupledConvexHullProfileEnabled;c.Validate();c._acceptedSnapshot=c.EncodeSnapshot();Commit(c);}finally{_busy=false;}}
    private void Validate()
    {
        if(!_convexHullEnabled&&_session.CoupledConvexHullProfileEnabled)throw new EcsException("CPLCTL_CONVEX_HULL_PROFILE");
        if(_lineage.Length!=32||_controllers.Length is <1 or >64
            ||!_controllers.Select(c=>c.Entity).SequenceEqual(_controllers.Select(c=>c.Entity).Order())
            ||_controllers.Select(c=>c.Entity).Distinct().Count()!=_controllers.Length
            ||_controllers.Select(c=>c.Handle).Distinct().Count()!=_controllers.Length
            ||_controllers.Select(c=>c.Settings.BodyId).Distinct().Count()!=_controllers.Length)throw new EcsException("CPLCTL_ROSTER");
        _session.ValidateCoupledControllerCommands(_controllers);
        var physics=_session.Physics;var settings=_controllers.Select(c=>c.Settings).ToArray();
        if(physics.PendingKinematicTargets.Length!=0)throw new EcsException("CPLCTL_NESTED_TARGETS");
        foreach(var c in _controllers)
        {
            if(_session.Get(c.Handle).Id!=c.Entity||_session.GetColliderId(c.Entity)!=c.Settings.BodyId)throw new EcsException("CPLCTL_CONTROLLER_OWNER");
            CoupledCapsuleControllers.ValidateState(physics,c.Settings,c.State,settings);
            if(c.PendingInput is {} input)CapsuleControllerWorld.ValidateInput(input);
        }
        if(_motions.Length+_targets.Length>MaximumPlatformMotions
            ||!_motions.Select(m=>m.Entity).SequenceEqual(_motions.Select(m=>m.Entity).Order())
            ||_motions.Select(m=>m.Entity).Distinct().Count()!=_motions.Length
            ||_motions.Select(m=>m.Handle).Distinct().Count()!=_motions.Length
            ||!_targets.Select(t=>t.Entity).SequenceEqual(_targets.Select(t=>t.Entity).Order())
            ||_targets.Select(t=>t.Entity).Distinct().Count()!=_targets.Length)throw new EcsException("CPLCTL_TARGET_ORDER_COUNT");
        foreach(var m in _motions)ValidateMotion(m,false);
        foreach(var t in _targets)
        {
            _=PlatformBody(t.Entity,t.Handle);
            if(_motions.Any(m=>m.Entity==t.Entity||m.Handle==t.Handle))throw new EcsException("CPLCTL_MOTION_TARGET_CONFLICT");
        }
        physics.SetKinematicTargets(_targets.Select(t=>new KinematicTarget(_session.GetColliderId(t.Entity),t.Position,t.Orientation)));
        if(_impulses.Length>64||!_impulses.Select(i=>i.Entity).SequenceEqual(_impulses.Select(i=>i.Entity).Order())
            ||_impulses.Select(i=>i.Entity).Distinct().Count()!=_impulses.Length)throw new EcsException("CPLCTL_IMPULSE_ORDER");
        foreach(var impulse in _impulses)
        {
            if(_session.Get(impulse.Handle).Id!=impulse.Entity||_session.Physics.Bodies.Single(b=>b.State.Definition.Id==_session.GetColliderId(impulse.Entity)).IsStatic)throw new EcsException("CPLCTL_IMPULSE_OWNER");
            Bound(impulse.Impulse,32*S,"CPLCTL_IMPULSE_BOUNDS");Bound(impulse.WorldOffset,16*S,"CPLCTL_IMPULSE_OFFSET");
        }
    }
    public CoupledControllerActorState Controller(EcsEntityHandle handle)
    {Outside();var rows=_controllers.Where(c=>c.Handle==handle).ToArray();if(rows.Length!=1||_session.Get(handle).Id!=rows[0].Entity)throw new EcsException("CPLCTL_INPUT_OWNER");return rows[0];}
    public void SetInput(EcsEntityHandle handle,CapsuleControllerInput input)
    {_=Controller(handle);CapsuleControllerWorld.ValidateInput(input);Edit(c=>c._controllers=c._controllers.Select(a=>a.Handle==handle?a with{PendingInput=input}:a).ToArray());}
    public void ClearInput(EcsEntityHandle handle)
    {_=Controller(handle);Edit(c=>c._controllers=c._controllers.Select(a=>a.Handle==handle?a with{PendingInput=null}:a).ToArray());}
    public void SetPlatformMotion(EntityId entity,EcsEntityHandle handle,PhysicsVector3 target,int durationTicks,PhysicsVector3 angularVelocity=default)
    {
        Edit(c=>{var body=c.PlatformBody(entity,handle);if(c._targets.Any(t=>t.Entity==entity||t.Handle==handle))throw new EcsException("CPLCTL_MOTION_TARGET_CONFLICT");
            c._motions=c._motions.Where(m=>m.Entity!=entity).Append(new(entity,handle,body.State.Definition.Id,c.Tick,durationTicks,body.State.Position,target,body.State.Orientation,angularVelocity)).OrderBy(m=>m.Entity).ToArray();});
    }
    public void ClearPlatformMotion(EntityId entity,EcsEntityHandle handle)
    {Edit(c=>{_=c.PlatformBody(entity,handle);c._motions=c._motions.Where(m=>m.Entity!=entity).ToArray();});}
    public void ClearAllPlatformMotions()=>Edit(c=>{c._motions=[];c._targets=[];});
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    {ArgumentNullException.ThrowIfNull(targets);Edit(c=>c._targets=targets.Take(65).OrderBy(t=>t.Entity).ToArray());}
    public void QueueBodyImpulse(EntityId entity,EcsEntityHandle handle,PhysicsVector3 impulse,PhysicsVector3 worldOffset=default)
    {Edit(c=>c._impulses=c._impulses.Where(i=>i.Entity!=entity).Append(new(entity,handle,impulse,worldOffset)).OrderBy(i=>i.Entity).ToArray());}
    public void ClearBodyImpulses()=>Edit(c=>c._impulses=[]);
    public CoupledControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems=null)
    {
        Outside();_busy=true;
        try
        {
            var c=new CoupledControllerSession(this);c.Validate();
            var targets=c._targets.Concat(c._motions.Select(m=>new MutableControllerKinematicTarget(m.Entity,m.Handle,Sample(m,checked(c.Tick+1)),m.Orientation))).ToArray();
            var rates=c._motions.Where(m=>m.AngularVelocity!=default).Select(m=>new KinematicAngularRate(m.ColliderId,m.AngularVelocity)).OrderBy(r=>r.BodyId).ToArray();
            var result=c._session.StepCoupledControllers(c._controllers,targets,rates,c._impulses,systems);
            c._controllers=result.Controllers.ToArray();c._targets=[];c._impulses=[];
            c._motions=c._motions.Select(m=>m with{Orientation=c.PlatformBody(m.Entity,m.Handle).State.Orientation}).ToArray();
            foreach(var motion in c._motions)c.ValidateMotion(motion,true);
            c._motions=c._motions.Where(m=>c.Tick<EndTick(m)).ToArray();
            c.Validate();c._acceptedSnapshot=c.EncodeSnapshot();Commit(c);return result;
        }
        finally{_busy=false;}
    }
    private ContactBody PlatformBody(EntityId entity,EcsEntityHandle handle)
    {
        if(!entity.IsValid||_controllers.Any(c=>c.Handle==handle)||_session.Get(handle).Id!=entity)throw new EcsException("CPLCTL_PLATFORM_OWNER");
        uint id=_session.GetColliderId(entity);var body=_session.Physics.Bodies.Single(b=>b.State.Definition.Id==id);
        if(!body.IsStatic||!body.IsKinematic)throw new EcsException("CPLCTL_PLATFORM_KINEMATIC_REQUIRED");return body;
    }
    private void ValidateMotion(CoupledPlatformMotion m,bool terminal)
    {
        if(m.StartTick<0||m.StartTick>Tick||m.DurationTicks is <1 or >MaximumMotionDurationTicks||m.StartTick>long.MaxValue-m.DurationTicks||Tick>EndTick(m)||!terminal&&Tick==EndTick(m))throw new EcsException("CPLCTL_MOTION_TIME");
        var b=PlatformBody(m.Entity,m.Handle);
        if(m.AngularVelocity!=default&&b.Geometry?.ContainsConvexHull==true)throw new EcsException("CPLCTL_HULL_ANGULAR_PLATFORM_UNSUPPORTED");
        if(b.State.Definition.Id!=m.ColliderId||b.State.Position!=Sample(m,Tick)||b.State.Orientation!=m.Orientation)throw new EcsException("CPLCTL_MOTION_STATE");
        void Axis(long a,long z){var d=Int128.Abs((Int128)z-a);if(Int128.Abs((Int128)a)>1024*S||Int128.Abs((Int128)z)>1024*S||(d+m.DurationTicks-1)/m.DurationTicks>S/8)throw new EcsException("CPLCTL_MOTION_DISTANCE");}
        Axis(m.StartPosition.XRaw,m.TargetPosition.XRaw);Axis(m.StartPosition.YRaw,m.TargetPosition.YRaw);Axis(m.StartPosition.ZRaw,m.TargetPosition.ZRaw);
        if(m.AngularVelocity!=default&&(b.Geometry?.ShapeKind!=RigidGeometryKind.Box||_session.Physics.CollisionConfiguration?.Filters.Any(f=>f.Id==m.ColliderId&&f.IsTrigger)==true))throw new EcsException("CPLCTL_ANGULAR_PLATFORM_PROFILE");
        Bound(m.AngularVelocity,4*S,"CPLCTL_ANGULAR_SPEED");
        if((Int128)m.AngularVelocity.XRaw*m.AngularVelocity.XRaw+(Int128)m.AngularVelocity.YRaw*m.AngularVelocity.YRaw+(Int128)m.AngularVelocity.ZRaw*m.AngularVelocity.ZRaw>(Int128)(4*S)*(4*S))throw new EcsException("CPLCTL_ANGULAR_SPEED");
    }
    private static void Bound(PhysicsVector3 v,long maximum,string code)
    {if(Int128.Abs((Int128)v.XRaw)>maximum||Int128.Abs((Int128)v.YRaw)>maximum||Int128.Abs((Int128)v.ZRaw)>maximum)throw new EcsException(code);}
    private static long EndTick(CoupledPlatformMotion m)=>checked(m.StartTick+m.DurationTicks);
    private static PhysicsVector3 Sample(CoupledPlatformMotion m,long tick)
    {long e=checked(tick-m.StartTick);if(e<0||e>m.DurationTicks)throw new EcsException("CPLCTL_MOTION_TIME");if(e==0)return m.StartPosition;if(e==m.DurationTicks)return m.TargetPosition;long Axis(long a,long z)=>checked((long)((Int128)a+((Int128)z-a)*e/m.DurationTicks));return new(Axis(m.StartPosition.XRaw,m.TargetPosition.XRaw),Axis(m.StartPosition.YRaw,m.TargetPosition.YRaw),Axis(m.StartPosition.ZRaw,m.TargetPosition.ZRaw));}
    public MutableControllerSupport? Ground(EcsEntityHandle handle)=>Support(Controller(handle).State.GroundId);
    public MutableControllerSupport? StepTarget(EcsEntityHandle handle)=>Support(Controller(handle).State.StepProgress?.TargetId??0);
    private MutableControllerSupport? Support(uint id)
    {
        Outside();if(id==0)return null;var binding=_session.PhysicsBindings.Single(b=>b.ColliderId==id);var world=_session.Physics;
        var body=world.Bodies.Where(b=>b.State.Definition.Id==id).ToArray();var kind=body.Length!=0?PhysicsEntityColliderKind.Body:world.Planes.Any(p=>p.Id==id)?PhysicsEntityColliderKind.Plane:PhysicsEntityColliderKind.Mesh;
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Utf8,true);writer.Write("coupled-support-definition-v26"u8);writer.Write(id);writer.Write((uint)kind);
        if(body.Length!=0){var b=body[0];writer.Write((uint)b.State.Definition.Shape);writer.Write(b.State.Definition.MassRaw);WriteVector(writer,b.State.Definition.Dimensions);writer.Write(b.IsStatic);writer.Write(b.IsKinematic);if(b.IsStatic&&!b.IsKinematic){WriteVector(writer,b.State.Position);WriteQuaternion(writer,b.State.Orientation);}if(b.Geometry?.ContainsConvexHull==true){writer.Write("convex-support-complete-geometry-v30"u8);WriteSupportGeometry(writer,b.Geometry);}}
        else if(kind==PhysicsEntityColliderKind.Plane){var p=world.Planes.Single(p=>p.Id==id);WriteVector(writer,p.Normal);writer.Write(p.OffsetRaw);}
        else{var m=world.Meshes.Single(m=>m.Id==id);WriteVector(writer,m.Position);writer.Write(Convert.FromHexString(m.Mesh.AssetHash));}
        var f=world.CollisionConfiguration?.Filters.SingleOrDefault(f=>f.Id==id)??default;if(f.Id==0)f=new ColliderCollisionFilter(id,1,uint.MaxValue);writer.Write(f.Layer);writer.Write(f.Mask);writer.Write(f.IsTrigger);
        var disabled=(world.CollisionConfiguration?.DisabledPairs??[]).Where(p=>p.ColliderA==id||p.ColliderB==id).ToArray();writer.Write(disabled.Length);foreach(var p in disabled){writer.Write(p.ColliderA);writer.Write(p.ColliderB);}writer.Flush();
        return new(binding.EntityId,_session.Get(binding.EntityId).Handle,id,kind,Convert.ToHexStringLower(SHA256.HashData(stream.ToArray())));
    }
    private static void WriteSupportGeometry(BinaryWriter writer,RigidGeometry geometry)
    {
        writer.Write((uint)geometry.ShapeKind);WriteVector(writer,geometry.Dimensions);
        var vertices=geometry.Hull?.Vertices??[];writer.Write(vertices.Length);foreach(var vertex in vertices)WriteVector(writer,vertex);
        var children=geometry.Children;writer.Write(children.Length);foreach(var child in children){writer.Write(child.Id);WriteSupportGeometry(writer,child.Geometry);WriteVector(writer,child.LocalPosition);WriteQuaternion(writer,child.LocalOrientation);writer.Write(child.WeightRaw);}
    }
    public bool TryGetHandle(EntityId entity,out EcsEntityHandle handle){Outside();return _session.TryGetHandle(entity,out handle);}
    public EcsEntityState Get(EntityId entity){Outside();return _session.Get(entity);}
    public EcsEntityState Get(EcsEntityHandle handle){Outside();return _session.Get(handle);}
    public uint GetColliderId(EntityId entity){Outside();return _session.GetColliderId(entity);}
    public MutableJointHandle GetJointHandle(uint id){Outside();return _session.GetJointHandle(id);}
    public EcsComponent GetComponent(EntityId entity,ComponentId component){Outside();return _session.GetComponent(entity,component);}
    public EcsEntityState[] Query(params ComponentId[] components){Outside();return _session.Query(components);}
    public void QueueCreateBody(EcsEntityDefinition entity,BodyTopologyAddition addition)=>Edit(c=>c._session.QueueCreateBody(entity,addition));
    public void QueueDestroy(EcsEntityHandle handle)=>Edit(c=>c._session.QueueDestroy(handle));
    public void QueueCreatePlane(EcsEntityDefinition entity,PlaneTopologyAddition addition)=>Edit(c=>c._session.QueueCreatePlane(entity,addition));
    public void QueueCreateMesh(EcsEntityDefinition entity,MeshTopologyAddition addition)=>Edit(c=>c._session.QueueCreateMesh(entity,addition));
    public void QueueDestroyTerrain(EcsEntityHandle handle)=>Edit(c=>c._session.QueueDestroyTerrain(handle));
    public void QueueEditBody(EcsEntityHandle handle,RigidPrimitiveDefinition expected,RigidPrimitiveDefinition replacement)=>Edit(c=>c._session.QueueEditBody(handle,expected,replacement));
    public void QueueEditMaterial(EcsEntityHandle handle,PhysicsMaterial? expected,PhysicsMaterial? replacement)=>Edit(c=>c._session.QueueEditMaterial(handle,expected,replacement));
    public void QueueCreateJoint(JointDefinition definition,EcsEntityHandle a,EcsEntityHandle b)=>Edit(c=>c._session.QueueCreateJoint(definition,a,b));
    public void QueueEditJoint(MutableJointHandle joint,EcsEntityHandle a,EcsEntityHandle b,JointDefinition expected,JointDefinition replacement)
        =>Edit(c=>c._session.QueueEditJoint(joint,a,b,expected,replacement));
    public void QueueDestroyJoint(MutableJointHandle handle)=>Edit(c=>c._session.QueueDestroyJoint(handle));
    public void QueueCreate(EcsEntityDefinition entity)=>Edit(c=>c._session.QueueCreate(entity));
    public void QueueAdd(EcsEntityHandle handle,EcsComponent component)=>Edit(c=>c._session.QueueAdd(handle,component));
    public void QueueSet(EcsEntityHandle handle,EcsComponent component)=>Edit(c=>c._session.QueueSet(handle,component));
    public void QueueRemove(EcsEntityHandle handle,ComponentId component)=>Edit(c=>c._session.QueueRemove(handle,component));
    public void ClearCommands()=>Edit(c=>c._session.ClearPending());
    public uint NextRandomUInt32(){uint value=0;Edit(c=>value=c._session.NextRandomUInt32());return value;}
}
