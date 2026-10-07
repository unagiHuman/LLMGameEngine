using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableJointControllerSupport(EntityId Entity, EcsEntityHandle Handle,
    uint ColliderId, PhysicsEntityColliderKind Kind, string DefinitionSha256);
public readonly record struct MutableJointControllerImpulseEvent(DynamicsImpulseEvent Event,
    EntityId BodyA, EcsEntityHandle HandleA, EntityId BodyB, EcsEntityHandle HandleB);
public sealed record MutableJointControllerStepResult(JointCapsuleControllerStepResult Controller,
    EcsStepResult Ecs, MutableRigidTopologyEvent[] TopologyEvents, bool TopologyChanged,
    MutableJointControllerImpulseEvent[] ImpulseEvents, MutableRigidTopologyEvent[] TriggerEvents);

/// <summary>A single prescribed upright Capsule with primitive dynamic push and
/// bounded Ball/Hinge joints between non-trigger non-Actor Body endpoints,
/// supported by an infinite static UnitY Plane. RIGSES14 is the only persistent
/// physics authority; the numerical Controller exists only as a private candidate.</summary>
public sealed partial class MutableJointControllerSession
{
    public const string ContractId = "mutable-jointcontroller-pinned-fullhandle-planeowner-bodyjointfifo64-jointrows32-single-rigses14-atomic-fullsave-v18";
    public const string DefinitionContractId = "mutable-jointcontroller-planeowner-retaineduuid-fullhandle-bodydefinition-staticpose-filter-protectedpairs-jointlifetime-definition-endpoints-v1";
    private MutableRigidSession _session;
    private JointCapsuleControllerState _state;
    private CapsuleControllerInput? _input;
    private MutableJointControllerSupport _ground;
    private readonly EcsEntityHandle _controllerHandle;
    private readonly byte[] _lineage;
    // Minted only after complete owner/commands/geometry/witness validation.
    // Private bytes never escape; external Load always performs complete proof.
    private byte[] _acceptedSnapshot;
    private bool _busy;
    public JointCapsuleControllerSettings Settings { get; }
    public EntityId ControllerEntity { get; }
    public EcsEntityHandle ControllerHandle => _controllerHandle;
    public long Tick => _session.Tick;
    public int PendingCount => _session.PendingCount;
    public JointCapsuleControllerState State => _state;
    public CapsuleControllerInput? PendingInput => _input;
    public MutableJointControllerSupport Ground => _ground;
    public MutableRigidSession Session { get { Outside(); return MutableRigidSession.Load(_session.Save()); } }
    public JointCapsuleControllerWorld Controller
    { get { Outside(); return JointCapsuleControllerWorld.Resume(_session.Physics, Settings, _state, _input); } }
    public RigidDynamicsWorld Physics { get { Outside(); return _session.Physics; } }
    public EcsWorld World { get { Outside(); return _session.World; } }
    public EcsEntityState[] Entities { get { Outside(); return _session.Entities; } }
    public EcsComponentSchema[] Schemas => _session.Schemas;
    public EcsSystemDefinition[] Systems => _session.Systems;
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return _session.PhysicsBindings; } }
    public MutableJointBinding[] JointBindings { get { Outside(); return _session.JointBindings; } }
    public MutableJointHandle GetJointHandle(uint id) { Outside(); return _session.GetJointHandle(id); }

    public MutableJointControllerSession(RigidDynamicsWorld physics, IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity, JointCapsuleControllerSettings settings,
        IEnumerable<EcsComponentSchema>? extraSchemas = null, ulong seed = 1,
        IEnumerable<EcsSystemDefinition>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(physics); ArgumentNullException.ThrowIfNull(bindings);
        // Require the caller's explicit numerical profile before RIGSES14's
        // normal authoring constructor can enable its mandated manifold mode.
        var numeric = new JointCapsuleControllerWorld(physics, settings);
        Settings = settings; ControllerEntity = controllerEntity;
        _session = new MutableRigidSession(physics, bindings, extraSchemas, seed, systems, authoringTopology: true);
        _controllerHandle = _session.Get(controllerEntity).Handle;
        _state = numeric.State; _ground = Support(_session, _state.GroundId);
        _lineage = InitialLineage(_session, settings, controllerEntity, _controllerHandle);
        Validate(); _acceptedSnapshot = EncodeSnapshot();
    }
    private MutableJointControllerSession(MutableRigidSession session, JointCapsuleControllerSettings settings,
        EntityId entity, EcsEntityHandle handle, JointCapsuleControllerState state, CapsuleControllerInput? input,
        MutableJointControllerSupport ground, byte[] lineage)
    {
        _session = session; Settings = settings; ControllerEntity = entity; _controllerHandle = handle;
        _state = state; _input = input; _ground = ground; _lineage = (byte[])lineage.Clone();
        Validate(); _acceptedSnapshot = EncodeSnapshot();
    }
    private void Outside() { if (_busy) throw new EcsException("MUTJNT_REENTRANT"); }
    private void Validate()
    {
        if (_session.MaterialsEnabled || _session.JointTypesEnabled) throw new EcsException("CONTROLLER_MATERIAL_PROFILE_UNSUPPORTED");
        if (!_session.AuthoringTopologyEnabled || !ControllerEntity.IsValid || _lineage.Length != 32
            || _session.Get(_controllerHandle).Id != ControllerEntity
            || _session.GetColliderId(ControllerEntity) != Settings.BodyId)
            throw new EcsException("MUTJNT_CONTROLLER_OWNER");
        _session.ValidateJointControllerCommands(ControllerEntity, _controllerHandle, Settings);
        _ = JointCapsuleControllerWorld.Resume(_session.Physics, Settings, _state, _input);
        if (_ground != Support(_session, _state.GroundId)) throw new EcsException("MUTJNT_SUPPORT_WITNESS");
    }
    private void Commit(MutableJointControllerSession accepted)
    {
        _session = accepted._session; _state = accepted._state; _input = accepted._input;
        _ground = accepted._ground; _acceptedSnapshot = accepted._acceptedSnapshot;
    }
    private static byte[] InitialLineage(MutableRigidSession session, JointCapsuleControllerSettings settings,
        EntityId entity, EcsEntityHandle handle)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(Utf8.GetBytes(ContractId)); writer.Write(session.Save());
        WriteSettings(writer, settings); WriteEntity(writer, entity); WriteHandle(writer, handle);
        writer.Flush(); return SHA256.HashData(stream.ToArray());
    }
    private void Edit(Action<MutableRigidSession> edit, CapsuleControllerInput? input = null, bool replaceInput = false)
    {
        Outside(); _busy = true;
        try
        {
            var session = MutableRigidSession.Load(_session.Save()); edit(session);
            var accepted = new MutableJointControllerSession(session, Settings, ControllerEntity, _controllerHandle,
                _state, replaceInput ? input : _input, _ground, _lineage);
            Commit(accepted);
        }
        finally { _busy = false; }
    }
    public bool TryGetHandle(EntityId entity, out EcsEntityHandle handle) { Outside(); return _session.TryGetHandle(entity, out handle); }
    public EcsEntityState Get(EntityId entity) { Outside(); return _session.Get(entity); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _session.Get(handle); }
    public uint GetColliderId(EntityId entity) { Outside(); return _session.GetColliderId(entity); }
    public EcsComponent GetComponent(EntityId entity, ComponentId component) { Outside(); return _session.GetComponent(entity, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _session.Query(components); }
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition)
        => Edit(s => s.QueueCreateBody(entity, addition));
    public void QueueDestroy(EcsEntityHandle handle) => Edit(s => s.QueueDestroy(handle));
    public void QueueCreate(EcsEntityDefinition entity) => Edit(s => s.QueueCreate(entity));
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) => Edit(s => s.QueueAdd(handle, component));
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) => Edit(s => s.QueueSet(handle, component));
    public void QueueRemove(EcsEntityHandle handle, ComponentId component) => Edit(s => s.QueueRemove(handle, component));
    /// <summary>Clear only the structural FIFO, leaving the pending Controller input intact.</summary>
    public void ClearCommands() => Edit(s => s.ClearPending());
    public uint NextRandomUInt32() { uint value = 0; Edit(s => value = s.NextRandomUInt32()); return value; }
    private void RequireInputOwner(EcsEntityHandle handle)
    {
        Outside(); if (handle != _controllerHandle || _session.Get(handle).Id != ControllerEntity)
            throw new EcsException("MUTJNT_INPUT_OWNER");
    }
    public void SetInput(EcsEntityHandle handle, CapsuleControllerInput input)
    { RequireInputOwner(handle); JointCapsuleControllerWorld.ValidateInput(input); Edit(_ => { }, input, true); }
    public void ClearInput(EcsEntityHandle handle) { RequireInputOwner(handle); Edit(_ => { }, null, true); }

    // These operations belong to later contracts. A complete RIGSES14 codec
    // can represent them, but this new Controller profile does not authorize them.
    public void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition)
    { Outside(); throw new EcsException("MUTJNT_TERRAIN_EDIT_UNSUPPORTED"); }
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition)
    { Outside(); throw new EcsException("MUTJNT_TERRAIN_EDIT_UNSUPPORTED"); }
    public void QueueDestroyTerrain(EcsEntityHandle handle)
    { Outside(); throw new EcsException("MUTJNT_TERRAIN_EDIT_UNSUPPORTED"); }
    public void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement)
    { Outside(); throw new EcsException("MUTJNT_BODY_EDIT_UNSUPPORTED"); }
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB)
        => Edit(s => s.QueueCreateJoint(definition, bodyA, bodyB));
    public void QueueDestroyJoint(MutableJointHandle handle)
        => Edit(s => s.QueueDestroyJoint(handle));
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    { Outside(); ArgumentNullException.ThrowIfNull(targets); throw new EcsException("MUTJNT_EXTERNAL_TARGET_UNSUPPORTED"); }

    public MutableJointControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var session = MutableRigidSession.Load(_session.Save());
            var result = session.StepJointController(Settings, _state, _input, systems);
            var accepted = new MutableJointControllerSession(session, Settings, ControllerEntity, _controllerHandle,
                result.Controller.State, null, Support(session, result.Controller.State.GroundId), _lineage);
            Commit(accepted); return result;
        }
        finally { _busy = false; }
    }
    private static MutableJointControllerSupport Support(MutableRigidSession session, uint id)
    {
        var owners = session.PhysicsBindings.Where(b => b.ColliderId == id).ToArray();
        if (owners.Length != 1) throw new EcsException("MUTJNT_SUPPORT_OWNER");
        var physics = session.Physics;
        var plane = physics.Planes.Where(p => p.Id == id).ToArray();
        if (plane.Length != 1 || plane[0].Normal != PhysicsVector3.UnitY)
            throw new EcsException("MUTJNT_SUPPORT_PLANE_REQUIRED");
        return new(owners[0].EntityId, session.Get(owners[0].EntityId).Handle, id,
            PhysicsEntityColliderKind.Plane, DefinitionHash(physics, plane[0]));
    }
    private static string DefinitionHash(RigidDynamicsWorld physics, RigidPlane plane)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(Encoding.ASCII.GetBytes(DefinitionContractId)); writer.Write((uint)PhysicsEntityColliderKind.Plane);
        writer.Write(plane.Id); WriteVector(writer, plane.Normal); writer.Write(plane.OffsetRaw);
        var collision = physics.CollisionConfiguration;
        var filter = collision?.Filters.SingleOrDefault(f => f.Id == plane.Id) ?? default;
        if (filter.Id == 0) filter = new(plane.Id, 1, uint.MaxValue);
        writer.Write(filter.Layer); writer.Write(filter.Mask); writer.Write(filter.IsTrigger);
        var disabled = (collision?.DisabledPairs ?? []).Where(p => p.ColliderA == plane.Id || p.ColliderB == plane.Id).ToArray();
        writer.Write(disabled.Length);
        foreach (var pair in disabled) { writer.Write(pair.ColliderA); writer.Write(pair.ColliderB); }
        writer.Flush(); return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }
}
