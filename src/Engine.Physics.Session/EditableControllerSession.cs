using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public enum EditableControllerProfile { Dynamic16=16, Joint18=18 }
public readonly record struct EditableControllerSupport(EntityId Entity,EcsEntityHandle Handle,uint ColliderId,
    PhysicsEntityColliderKind Kind,string DefinitionSha256);
public readonly record struct EditableControllerImpulseEvent(DynamicsImpulseEvent Event,
    EntityId BodyA,EcsEntityHandle HandleA,EntityId BodyB,EcsEntityHandle HandleB);
public sealed record EditableControllerStepResult(long Tick,uint GroundId,PhysicsVector3 GroundNormal,PhysicsVector3 Displacement,
    DynamicsStepResult Dynamics,EcsStepResult Ecs,MutableRigidTopologyEvent[] TopologyEvents,bool TopologyChanged,
    EditableControllerImpulseEvent[] ImpulseEvents,MutableRigidTopologyEvent[] TriggerEvents);

/// <summary>Editable primitive scene with one pinned horizontal Capsule. RIGSES22
/// owns the only persistent physics/ECS authority; numeric Controllers are private Step candidates.</summary>
public sealed partial class EditableControllerSession : IControllerSceneAuthoring
{
    public const string ContractId="editable-controller-pinned-fullhandle-explicit-v19-bodyterraincas-jointfifo64-atomic-fullsave-v22";
    public const string SupportContractId="editable-controller-planeowner-fullhandle-filter-disabledpairs-v22";
    private MutableRigidSession _session;
    private uint _groundId;
    private PhysicsVector3 _groundNormal,_displacement;
    private CapsuleControllerInput? _input;
    private EditableControllerSupport _ground;
    private readonly EcsEntityHandle _controllerHandle;
    private readonly byte[] _lineage;
    private byte[] _acceptedSnapshot=null!;
    private bool _busy;
    public EditableControllerProfile Profile {get;}
    public bool StabilizationV19Enabled {get;}
    public uint ActorId {get;}
    public long SkinRaw {get;}
    public EntityId ControllerEntity {get;}
    public EcsEntityHandle ControllerHandle=>_controllerHandle;
    public long Tick=>_session.Tick;
    public int PendingCount=>_session.PendingCount;
    public CapsuleControllerInput? PendingInput=>_input;
    public uint GroundId=>_groundId;
    public PhysicsVector3 GroundNormal=>_groundNormal;
    public PhysicsVector3 Displacement=>_displacement;
    public EditableControllerSupport Ground=>_ground;
    public string ActiveControllerContract=>Profile==EditableControllerProfile.Dynamic16
        ? StabilizationV19Enabled?DynamicCapsuleControllerWorld.StabilizedContractId:DynamicCapsuleControllerWorld.ContractId
        : StabilizationV19Enabled?JointCapsuleControllerWorld.StabilizedContractId:JointCapsuleControllerWorld.ContractId;
    public string ActiveExecutionContract=>Profile==EditableControllerProfile.Dynamic16?ActiveControllerContract
        : StabilizationV19Enabled?JointCapsuleControllerWorld.ExecutionContractId+"|"+RigidDynamicsWorld.StabilizationV19ContractId:JointCapsuleControllerWorld.ExecutionContractId;
    public MutableRigidSession Session {get{Outside();return MutableRigidSession.Load(_session.Save());}}
    public RigidDynamicsWorld Physics {get{Outside();return _session.Physics;}}
    public EcsWorld World {get{Outside();return _session.World;}}
    public EcsEntityState[] Entities {get{Outside();return _session.Entities;}}
    public EcsComponentSchema[] Schemas=>_session.Schemas;
    public EcsSystemDefinition[] Systems=>_session.Systems;
    public PhysicsEntityBinding[] PhysicsBindings {get{Outside();return _session.PhysicsBindings;}}
    public MutableJointBinding[] JointBindings {get{Outside();return _session.JointBindings;}}

    public EditableControllerSession(RigidDynamicsWorld physics,IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity,DynamicCapsuleControllerSettings settings,
        IEnumerable<EcsComponentSchema>? extraSchemas=null,ulong seed=1,IEnumerable<EcsSystemDefinition>? systems=null)
        :this(physics,bindings,controllerEntity,EditableControllerProfile.Dynamic16,settings.BodyId,settings.SkinRaw,extraSchemas,seed,systems){}
    public EditableControllerSession(RigidDynamicsWorld physics,IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity,JointCapsuleControllerSettings settings,
        IEnumerable<EcsComponentSchema>? extraSchemas=null,ulong seed=1,IEnumerable<EcsSystemDefinition>? systems=null)
        :this(physics,bindings,controllerEntity,EditableControllerProfile.Joint18,settings.BodyId,settings.SkinRaw,extraSchemas,seed,systems){}
    private EditableControllerSession(RigidDynamicsWorld physics,IEnumerable<PhysicsEntityBinding> bindings,EntityId entity,
        EditableControllerProfile profile,uint actorId,long skinRaw,IEnumerable<EcsComponentSchema>? schemas,ulong seed,IEnumerable<EcsSystemDefinition>? systems)
    {
        ArgumentNullException.ThrowIfNull(physics);ArgumentNullException.ThrowIfNull(bindings);
        Profile=profile;ActorId=actorId;SkinRaw=skinRaw;ControllerEntity=entity;StabilizationV19Enabled=physics.StabilizationV19Enabled;
        if(profile==EditableControllerProfile.Dynamic16)
        {
            var numeric=StabilizationV19Enabled?DynamicCapsuleControllerWorld.CreateStabilized(physics,new(actorId,skinRaw))
                :new DynamicCapsuleControllerWorld(physics,new(actorId,skinRaw));
            _groundId=numeric.State.GroundId;_groundNormal=numeric.State.GroundNormal;_displacement=numeric.State.Displacement;
        }
        else
        {
            var numeric=StabilizationV19Enabled?JointCapsuleControllerWorld.CreateStabilized(physics,new(actorId,skinRaw))
                :new JointCapsuleControllerWorld(physics,new(actorId,skinRaw));
            _groundId=numeric.State.GroundId;_groundNormal=numeric.State.GroundNormal;_displacement=numeric.State.Displacement;
        }
        _session=new(physics,bindings,schemas,seed,systems,editableController:true);
        _controllerHandle=_session.Get(entity).Handle;_ground=Support(_session,_groundId);
        _lineage=InitialLineage();Validate();_acceptedSnapshot=EncodeSnapshot();
    }
    private EditableControllerSession(MutableRigidSession session,EditableControllerProfile profile,bool stabilized,
        uint actorId,long skinRaw,EntityId entity,EcsEntityHandle handle,uint groundId,PhysicsVector3 groundNormal,
        PhysicsVector3 displacement,CapsuleControllerInput? input,EditableControllerSupport ground,ReadOnlySpan<byte> lineage)
    {
        _session=session;Profile=profile;StabilizationV19Enabled=stabilized;ActorId=actorId;SkinRaw=skinRaw;
        ControllerEntity=entity;_controllerHandle=handle;_groundId=groundId;_groundNormal=groundNormal;_displacement=displacement;
        _input=input;_ground=ground;_lineage=lineage.ToArray();Validate();_acceptedSnapshot=EncodeSnapshot();
    }
    internal static DynamicCapsuleControllerWorld ResumeDynamic(RigidDynamicsWorld physics,DynamicCapsuleControllerSettings settings,
        DynamicCapsuleControllerState state,CapsuleControllerInput? input)=>physics.StabilizationV19Enabled
        ?DynamicCapsuleControllerWorld.ResumeStabilized(physics,settings,state,input):DynamicCapsuleControllerWorld.Resume(physics,settings,state,input);
    internal static JointCapsuleControllerWorld ResumeJoint(RigidDynamicsWorld physics,JointCapsuleControllerSettings settings,
        JointCapsuleControllerState state,CapsuleControllerInput? input)=>physics.StabilizationV19Enabled
        ?JointCapsuleControllerWorld.ResumeStabilized(physics,settings,state,input):JointCapsuleControllerWorld.Resume(physics,settings,state,input);
    private void Outside(){if(_busy)throw new EcsException("EDITCTL_REENTRANT");}
    private void Validate()
    {
        if (_session.MaterialsEnabled || _session.JointTypesEnabled) throw new EcsException("CONTROLLER_MATERIAL_PROFILE_UNSUPPORTED");
        var physics=_session.Physics;
        if(!_session.EditableControllerEnabled||!ControllerEntity.IsValid||_lineage.Length!=32||physics.StabilizationV19Enabled!=StabilizationV19Enabled
            ||_session.Get(_controllerHandle).Id!=ControllerEntity||_session.GetColliderId(ControllerEntity)!=ActorId)throw new EcsException("EDITCTL_CONTROLLER_OWNER");
        _session.ValidateEditableControllerCommands(Profile,ControllerEntity,_controllerHandle,ActorId,SkinRaw);
        if(Profile==EditableControllerProfile.Dynamic16)_=ResumeDynamic(physics,new(ActorId,SkinRaw),new(_groundId,_groundNormal,_displacement),_input);
        else if(Profile==EditableControllerProfile.Joint18)_=ResumeJoint(physics,new(ActorId,SkinRaw),new(_groundId,_groundNormal,_displacement),_input);
        else throw new EcsException("EDITCTL_PROFILE");
        if(_ground!=Support(_session,_groundId))throw new EcsException("EDITCTL_SUPPORT_WITNESS");
    }
    private byte[] InitialLineage()
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Utf8,true);
        writer.Write(Utf8.GetBytes(ContractId));writer.Write(_session.Save());writer.Write((int)Profile);writer.Write(StabilizationV19Enabled);
        writer.Write(ActorId);writer.Write(SkinRaw);WriteEntity(writer,ControllerEntity);WriteHandle(writer,_controllerHandle);
        writer.Flush();return SHA256.HashData(stream.ToArray());
    }
    private void Commit(EditableControllerSession accepted)
    {
        _session=accepted._session;_groundId=accepted._groundId;_groundNormal=accepted._groundNormal;_displacement=accepted._displacement;
        _input=accepted._input;_ground=accepted._ground;_acceptedSnapshot=accepted._acceptedSnapshot;
    }
    private void Edit(Action<MutableRigidSession> edit,CapsuleControllerInput? input=null,bool replaceInput=false)
    {
        Outside();_busy=true;
        try
        {
            var session=MutableRigidSession.Load(_session.Save());edit(session);
            Commit(new(session,Profile,StabilizationV19Enabled,ActorId,SkinRaw,ControllerEntity,_controllerHandle,
                _groundId,_groundNormal,_displacement,replaceInput?input:_input,_ground,_lineage));
        }
        finally{_busy=false;}
    }
    public bool TryGetHandle(EntityId entity,out EcsEntityHandle handle){Outside();return _session.TryGetHandle(entity,out handle);}
    public EcsEntityState Get(EntityId entity){Outside();return _session.Get(entity);}
    public EcsEntityState Get(EcsEntityHandle handle){Outside();return _session.Get(handle);}
    public uint GetColliderId(EntityId entity){Outside();return _session.GetColliderId(entity);}
    public MutableJointHandle GetJointHandle(uint id){Outside();return _session.GetJointHandle(id);}
    public EcsComponent GetComponent(EntityId entity,ComponentId component){Outside();return _session.GetComponent(entity,component);}
    public EcsEntityState[] Query(params ComponentId[] components){Outside();return _session.Query(components);}
    public void QueueCreateBody(EcsEntityDefinition entity,BodyTopologyAddition addition)=>Edit(s=>s.QueueCreateBody(entity,addition));
    public void QueueDestroy(EcsEntityHandle handle)=>Edit(s=>s.QueueDestroy(handle));
    public void QueueCreatePlane(EcsEntityDefinition entity,PlaneTopologyAddition addition)=>Edit(s=>s.QueueCreatePlane(entity,addition));
    public void QueueCreateMesh(EcsEntityDefinition entity,MeshTopologyAddition addition)=>Edit(s=>s.QueueCreateMesh(entity,addition));
    public void QueueDestroyTerrain(EcsEntityHandle handle)=>Edit(s=>s.QueueDestroyTerrain(handle));
    public void QueueEditBody(EcsEntityHandle handle,RigidPrimitiveDefinition expected,RigidPrimitiveDefinition replacement)=>Edit(s=>s.QueueEditBody(handle,expected,replacement));
    public void QueueCreateJoint(JointDefinition definition,EcsEntityHandle bodyA,EcsEntityHandle bodyB)=>Edit(s=>s.QueueCreateJoint(definition,bodyA,bodyB));
    public void QueueDestroyJoint(MutableJointHandle handle)=>Edit(s=>s.QueueDestroyJoint(handle));
    public void QueueCreate(EcsEntityDefinition entity)=>Edit(s=>s.QueueCreate(entity));
    public void QueueAdd(EcsEntityHandle handle,EcsComponent component)=>Edit(s=>s.QueueAdd(handle,component));
    public void QueueSet(EcsEntityHandle handle,EcsComponent component)=>Edit(s=>s.QueueSet(handle,component));
    public void QueueRemove(EcsEntityHandle handle,ComponentId component)=>Edit(s=>s.QueueRemove(handle,component));
    public void ClearCommands()=>Edit(s=>s.ClearPending());
    public uint NextRandomUInt32(){uint result=0;Edit(s=>result=s.NextRandomUInt32());return result;}
    private void RequireInputOwner(EcsEntityHandle handle)
    {Outside();if(handle!=_controllerHandle||_session.Get(handle).Id!=ControllerEntity)throw new EcsException("EDITCTL_INPUT_OWNER");}
    public void SetInput(EcsEntityHandle handle,CapsuleControllerInput input)
    {
        RequireInputOwner(handle);
        if(Profile==EditableControllerProfile.Dynamic16)DynamicCapsuleControllerWorld.ValidateInput(input);else JointCapsuleControllerWorld.ValidateInput(input);
        Edit(_=>{},input,true);
    }
    public void ClearInput(EcsEntityHandle handle){RequireInputOwner(handle);Edit(_=>{},null,true);}
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    {Outside();ArgumentNullException.ThrowIfNull(targets);throw new EcsException("EDITCTL_EXTERNAL_TARGET_UNSUPPORTED");}
    public EditableControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems=null)
    {
        Outside();_busy=true;
        try
        {
            var session=MutableRigidSession.Load(_session.Save());
            var result=session.StepEditableController(Profile,ActorId,SkinRaw,_groundId,_groundNormal,_displacement,_input,systems);
            Commit(new(session,Profile,StabilizationV19Enabled,ActorId,SkinRaw,ControllerEntity,_controllerHandle,
                result.GroundId,result.GroundNormal,result.Displacement,null,Support(session,result.GroundId),_lineage));
            return result;
        }
        finally{_busy=false;}
    }
    private static EditableControllerSupport Support(MutableRigidSession session,uint id)
    {
        var owner=session.PhysicsBindings.Where(b=>b.ColliderId==id).ToArray();var physics=session.Physics;
        var planes=physics.Planes.Where(p=>p.Id==id).ToArray();
        if(owner.Length!=1||planes.Length!=1||planes[0].Normal!=PhysicsVector3.UnitY)throw new EcsException("EDITCTL_SUPPORT_PLANE_REQUIRED");
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Utf8,true);
        writer.Write(Utf8.GetBytes(SupportContractId));writer.Write(id);WriteVector(writer,planes[0].Normal);writer.Write(planes[0].OffsetRaw);
        var filter=physics.CollisionConfiguration?.Filters.SingleOrDefault(f=>f.Id==id)??default;
        if(filter.Id==0)filter=new(id,1,uint.MaxValue);
        writer.Write(filter.Layer);writer.Write(filter.Mask);writer.Write(filter.IsTrigger);
        var pairs=(physics.CollisionConfiguration?.DisabledPairs??[]).Where(p=>p.ColliderA==id||p.ColliderB==id).ToArray();
        writer.Write(pairs.Length);foreach(var pair in pairs){writer.Write(pair.ColliderA);writer.Write(pair.ColliderB);}writer.Flush();
        return new(owner[0].EntityId,session.Get(owner[0].EntityId).Handle,id,PhysicsEntityColliderKind.Plane,Convert.ToHexStringLower(SHA256.HashData(stream.ToArray())));
    }
}
