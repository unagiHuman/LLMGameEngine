using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableControllerSupport(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    PhysicsEntityColliderKind Kind, string DefinitionSha256);
public readonly record struct MutableControllerKinematicTarget(EntityId Entity, EcsEntityHandle Handle,
    PhysicsVector3 Position, PhysicsQuaternion Orientation);
public sealed record MutableControllerStepResult(CapsuleControllerStepResult Controller, EcsStepResult Ecs,
    MutableRigidTopologyEvent[] TopologyEvents, bool TopologyChanged);

/// <summary>A single upright controller over mutable static/translation-only terrain.
/// The RIGSES14 session is the sole persistent numeric World authority.</summary>
public sealed partial class MutableControllerSession
{
    public const string ContractId = "mutable-controller-pinned-fullowner-reprobe-clearstep-fifo64-singleworld-fullsave-v15";
    public const string DefinitionContractId = "mutable-controller-support-rawgeometry-filter-mode-mass-nokintranslation-v1";
    private MutableRigidSession _session;
    private CapsuleControllerState _state;
    private CapsuleControllerInput? _input;
    private MutableControllerSupport? _ground, _stepTarget;
    private readonly record struct TargetOwner(EntityId Entity, EcsEntityHandle Handle, uint ColliderId);
    private TargetOwner[] _targetOwners = [];
    private readonly EcsEntityHandle _controllerHandle;
    private readonly byte[] _lineage;
    // Replaced only after the owned candidate passes full validation and complete encoding.
    // The accepted bytes are immutable internally; public Save always returns a copy.
    private byte[] _acceptedSnapshot;
    // Complete current numeric contents without future terrain targets, plus every bound lifetime.
    // This private immutable dependency cache is minted only after full geometry validation.
    private byte[] _acceptedGeometryDependencies;
    private bool _busy;
    public CapsuleControllerSettings Settings { get; }
    public EntityId ControllerEntity { get; }
    public EcsEntityHandle ControllerHandle => _controllerHandle;
    public long Tick => _session.Tick;
    /// <summary>Structural FIFO count only. Controller input and terrain targets have separate views.</summary>
    public int PendingCount => _session.PendingCount;
    public CapsuleControllerState State => _state;
    public CapsuleControllerInput? PendingInput => _input;
    public MutableControllerSupport? Ground => _ground;
    public MutableControllerSupport? StepTarget => _stepTarget;
    public MutableRigidSession Session { get { Outside(); return MutableRigidSession.Load(_session.Save()); } }
    public CapsuleControllerWorld Controller { get { Outside(); return CapsuleControllerWorld.Resume(_session.Physics, Settings, _state, _input); } }
    public RigidDynamicsWorld Physics { get { Outside(); return _session.Physics; } }
    public EcsWorld World { get { Outside(); return _session.World; } }
    public EcsEntityState[] Entities { get { Outside(); return _session.Entities; } }
    public EcsComponentSchema[] Schemas => _session.Schemas;
    public EcsSystemDefinition[] Systems => _session.Systems;
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return _session.PhysicsBindings; } }
    public MutableControllerKinematicTarget[] PendingKinematicTargets
    {
        get
        {
            Outside(); var targets = _session.Physics.PendingKinematicTargets.ToDictionary(t => t.BodyId);
            return _targetOwners.Select(owner => new MutableControllerKinematicTarget(owner.Entity, owner.Handle,
                targets[owner.ColliderId].Position, targets[owner.ColliderId].Orientation)).ToArray();
        }
    }

    public MutableControllerSession(RigidDynamicsWorld world, IEnumerable<PhysicsEntityBinding> bindings,
        EntityId controllerEntity, CapsuleControllerSettings settings, IEnumerable<EcsComponentSchema>? extraSchemas = null,
        ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(bindings);
        Settings = settings; ControllerEntity = controllerEntity;
        _session = new(world, bindings, extraSchemas, seed, systems, authoringTopology: true);
        _controllerHandle = _session.Get(controllerEntity).Handle;
        if (_session.GetColliderId(controllerEntity) != settings.BodyId) throw new EcsException("MUTCTL_CONTROLLER_OWNER");
        var controller = new CapsuleControllerWorld(_session.Physics, settings); _state = controller.State;
        (_ground, _stepTarget) = Witnesses(_session, _state);
        _targetOwners = CaptureTargetOwners(_session);
        _lineage = InitialLineage(_session, settings, controllerEntity, _controllerHandle);
        Validate(); _acceptedGeometryDependencies = CurrentGeometryDependencies(_session);
        _acceptedSnapshot = EncodeSnapshot();
    }
    private MutableControllerSession(MutableRigidSession session, CapsuleControllerSettings settings, EntityId entity,
        EcsEntityHandle handle, CapsuleControllerState state, CapsuleControllerInput? input,
        MutableControllerSupport? ground, MutableControllerSupport? target, TargetOwner[] targets, byte[] lineage)
    {
        _session = session; Settings = settings; ControllerEntity = entity; _controllerHandle = handle;
        _state = state; _input = input; _ground = ground; _stepTarget = target;
        _targetOwners = (TargetOwner[])targets.Clone(); _lineage = (byte[])lineage.Clone();
        Validate(); _acceptedGeometryDependencies = CurrentGeometryDependencies(_session);
        _acceptedSnapshot = EncodeSnapshot();
    }
    // Only Fork can use an already accepted owner. Nested loading still independently owns
    // World/ECS/FIFO/RNG; the unchanged wrapper values retain that owner's successful proof.
    private MutableControllerSession(MutableControllerSession accepted)
    {
        _session = MutableRigidSession.Load(accepted._session.Save());
        Settings = accepted.Settings; ControllerEntity = accepted.ControllerEntity;
        _controllerHandle = accepted._controllerHandle; _state = accepted._state; _input = accepted._input;
        _ground = accepted._ground; _stepTarget = accepted._stepTarget;
        _targetOwners = (TargetOwner[])accepted._targetOwners.Clone(); _lineage = (byte[])accepted._lineage.Clone();
        _acceptedSnapshot = accepted._acceptedSnapshot;
        _acceptedGeometryDependencies = accepted._acceptedGeometryDependencies;
    }
    // Only a private Edit can reuse this owner's current proof. The complete dependency comparison
    // also makes an unexpected future edit of current geometry or a bound lifetime take the full path.
    private MutableControllerSession(MutableControllerSession accepted, MutableRigidSession session,
        CapsuleControllerInput? input, TargetOwner[] targets)
    {
        _session = session; Settings = accepted.Settings; ControllerEntity = accepted.ControllerEntity;
        _controllerHandle = accepted._controllerHandle; _state = accepted._state; _input = input;
        _ground = accepted._ground; _stepTarget = accepted._stepTarget;
        _targetOwners = (TargetOwner[])targets.Clone(); _lineage = (byte[])accepted._lineage.Clone();
        ValidateOwnerAndCommands();
        var dependencies = CurrentGeometryDependencies(session);
        if (!dependencies.AsSpan().SequenceEqual(accepted._acceptedGeometryDependencies))
            _ = CapsuleControllerWorld.Resume(_session.Physics, Settings, _state, _input);
        else if (_input is { } pendingInput) CapsuleControllerWorld.ValidateInput(pendingInput);
        ValidateWitnesses(); _acceptedGeometryDependencies = dependencies;
        _acceptedSnapshot = EncodeSnapshot();
    }
    private void Commit(MutableControllerSession accepted)
    {
        _session = accepted._session; _state = accepted._state; _input = accepted._input;
        _ground = accepted._ground; _stepTarget = accepted._stepTarget; _targetOwners = accepted._targetOwners;
        _acceptedSnapshot = accepted._acceptedSnapshot;
        _acceptedGeometryDependencies = accepted._acceptedGeometryDependencies;
    }
    private static byte[] InitialLineage(MutableRigidSession session, CapsuleControllerSettings settings, EntityId entity, EcsEntityHandle handle)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(session.Save()); WriteSettings(writer, settings); WriteEntity(writer, entity); WriteHandle(writer, handle);
        writer.Flush(); return SHA256.HashData(stream.ToArray());
    }
    private void Outside() { if (_busy) throw new EcsException("MUTCTL_REENTRANT"); }
    private void Validate()
    {
        if (_session.MaterialsEnabled || _session.JointTypesEnabled) throw new EcsException("CONTROLLER_MATERIAL_PROFILE_UNSUPPORTED");
        ValidateOwnerAndCommands();
        _ = CapsuleControllerWorld.Resume(_session.Physics, Settings, _state, _input);
        ValidateWitnesses();
    }
    private void ValidateOwnerAndCommands()
    {
        if (!_session.AuthoringTopologyEnabled || !ControllerEntity.IsValid || _lineage.Length != 32
            || _session.Get(_controllerHandle).Id != ControllerEntity || _session.GetColliderId(ControllerEntity) != Settings.BodyId)
            throw new EcsException("MUTCTL_CONTROLLER_OWNER");
        _session.ValidateControllerCommands(ControllerEntity, _controllerHandle, Settings);
    }
    private void ValidateWitnesses()
    {
        var witnesses = Witnesses(_session, _state);
        if (_ground != witnesses.Ground || _stepTarget != witnesses.Target) throw new EcsException("MUTCTL_SUPPORT_WITNESS");
        if (!_targetOwners.AsSpan().SequenceEqual(CaptureTargetOwners(_session))) throw new EcsException("MUTCTL_TARGET_WITNESS");
    }
    private static byte[] CurrentGeometryDependencies(MutableRigidSession session)
    {
        // Terrain targets are future values. All current bodies, poses, velocities, geometry,
        // filters, caches, tick and settings remain in the complete numeric Save.
        var physics = session.Physics; physics.SetKinematicTargets([]); var numeric = physics.Save();
        var bindings = session.PhysicsBindings.OrderBy(binding => binding.EntityId).ToArray();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(numeric.Length); writer.Write(numeric); writer.Write(bindings.Length);
        foreach (var binding in bindings)
        {
            WriteEntity(writer, binding.EntityId); WriteHandle(writer, session.Get(binding.EntityId).Handle);
            writer.Write(binding.ColliderId);
        }
        writer.Flush(); return stream.ToArray();
    }
    private void Edit(Action<MutableRigidSession> edit, CapsuleControllerInput? replacementInput = null, bool replaceInput = false,
        bool replaceTargets = false)
    {
        Outside(); _busy = true;
        try
        {
            var session = MutableRigidSession.Load(_session.Save()); edit(session);
            var candidate = new MutableControllerSession(this, session, replaceInput ? replacementInput : _input,
                replaceTargets ? CaptureTargetOwners(session) : _targetOwners);
            Commit(candidate);
        }
        finally { _busy = false; }
    }
    public bool TryGetHandle(EntityId entity, out EcsEntityHandle handle) { Outside(); return _session.TryGetHandle(entity, out handle); }
    public EcsEntityState Get(EntityId entity) { Outside(); return _session.Get(entity); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _session.Get(handle); }
    public uint GetColliderId(EntityId entity) { Outside(); return _session.GetColliderId(entity); }
    public EcsComponent GetComponent(EntityId entity, ComponentId component) { Outside(); return _session.GetComponent(entity, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _session.Query(components); }
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition) => Edit(s => s.QueueCreateBody(entity, addition));
    public void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition) => Edit(s => s.QueueCreatePlane(entity, addition));
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition) => Edit(s => s.QueueCreateMesh(entity, addition));
    public void QueueCreate(EcsEntityDefinition entity) => Edit(s => s.QueueCreate(entity));
    public void QueueDestroy(EcsEntityHandle handle) => Edit(s => s.QueueDestroy(handle));
    public void QueueDestroyTerrain(EcsEntityHandle handle) => Edit(s => s.QueueDestroyTerrain(handle));
    public void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement)
        => Edit(s => s.QueueEditBody(handle, expected, replacement));
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) => Edit(s => s.QueueAdd(handle, component));
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) => Edit(s => s.QueueSet(handle, component));
    public void QueueRemove(EcsEntityHandle handle, ComponentId component) => Edit(s => s.QueueRemove(handle, component));
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB)
    { Outside(); throw new EcsException("MUTCTL_JOINT_PROFILE"); }
    public void QueueDestroyJoint(MutableJointHandle handle) { Outside(); throw new EcsException("MUTCTL_JOINT_PROFILE"); }
    /// <summary>Clear only queued structural commands; input and terrain targets remain owned.</summary>
    public void ClearCommands() => Edit(s => s.ClearPending());
    public uint NextRandomUInt32() { uint value = 0; Edit(s => value = s.NextRandomUInt32()); return value; }
    /// <summary>Replace the single pending input for the pinned complete controller lifetime.</summary>
    public void SetInput(EcsEntityHandle handle, CapsuleControllerInput input)
    {
        Outside(); if (handle != _controllerHandle || _session.Get(handle).Id != ControllerEntity)
            throw new EcsException("MUTCTL_INPUT_OWNER");
        Edit(_ => { }, input, true);
    }
    /// <summary>Clear the pending input only for the pinned complete controller lifetime.</summary>
    public void ClearInput(EcsEntityHandle handle)
    {
        Outside(); if (handle != _controllerHandle || _session.Get(handle).Id != ControllerEntity)
            throw new EcsException("MUTCTL_INPUT_OWNER");
        Edit(_ => { }, null, true);
    }
    /// <summary>Atomically replace translation-only terrain targets using complete current owners.</summary>
    public void SetKinematicTargets(IEnumerable<MutableControllerKinematicTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        Edit(session =>
        {
            var batch = targets.Take(65).OrderBy(t => t.Entity).ToArray();
            if (batch.Length > 64 || batch.Select(t => t.Entity).Distinct().Count() != batch.Length
                || batch.Select(t => t.Handle).Distinct().Count() != batch.Length) throw new EcsException("MUTCTL_TARGET_COUNT");
            var mapped = new KinematicTarget[batch.Length];
            for (int i = 0; i < batch.Length; i++)
            {
                var target = batch[i];
                if (!target.Entity.IsValid || session.Get(target.Handle).Id != target.Entity || target.Handle == _controllerHandle)
                    throw new EcsException("MUTCTL_TARGET_OWNER");
                mapped[i] = new(session.GetColliderId(target.Entity), target.Position, target.Orientation);
            }
            session.SetKinematicTargets(mapped);
        }, replaceTargets: true);
    }
    public MutableControllerStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); _busy = true;
        try
        {
            var session = MutableRigidSession.Load(_session.Save());
            var result = session.StepController(Settings, _state, _input, systems);
            var witnesses = Witnesses(session, result.Controller.State);
            var candidate = new MutableControllerSession(session, Settings, ControllerEntity, _controllerHandle,
                result.Controller.State, null, witnesses.Ground, witnesses.Target, [], (byte[])_lineage.Clone());
            Commit(candidate); return result;
        }
        finally { _busy = false; }
    }

    private static (MutableControllerSupport? Ground, MutableControllerSupport? Target) Witnesses(MutableRigidSession session, CapsuleControllerState state)
        => (state.Grounded ? Support(session, state.GroundId) : null,
            state.StepProgress is { } progress ? Support(session, progress.TargetId) : null);
    private static TargetOwner[] CaptureTargetOwners(MutableRigidSession session)
    {
        var bindings = session.PhysicsBindings.ToDictionary(b => b.ColliderId);
        return session.Physics.PendingKinematicTargets.Select(target =>
        {
            if (!bindings.TryGetValue(target.BodyId, out var binding)) throw new EcsException("MUTCTL_TARGET_WITNESS");
            return new TargetOwner(binding.EntityId, session.Get(binding.EntityId).Handle, target.BodyId);
        }).OrderBy(owner => owner.Entity).ToArray();
    }
    private static MutableControllerSupport Support(MutableRigidSession session, uint id)
    {
        var owners = session.PhysicsBindings.Where(b => b.ColliderId == id).ToArray();
        if (owners.Length != 1) throw new EcsException("MUTCTL_SUPPORT_OWNER");
        var world = session.Physics;
        var kind = world.Bodies.Any(b => b.State.Definition.Id == id) ? PhysicsEntityColliderKind.Body
            : world.Planes.Any(p => p.Id == id) ? PhysicsEntityColliderKind.Plane : PhysicsEntityColliderKind.Mesh;
        return new(owners[0].EntityId, session.Get(owners[0].EntityId).Handle, id, kind, DefinitionHash(world, id, kind));
    }
    private static string DefinitionHash(RigidDynamicsWorld world, uint id, PhysicsEntityColliderKind kind)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(Encoding.ASCII.GetBytes(DefinitionContractId)); writer.Write((uint)kind); writer.Write(id);
        if (kind == PhysicsEntityColliderKind.Body)
        {
            var body = world.Bodies.Single(b => b.State.Definition.Id == id); var definition = body.State.Definition;
            writer.Write((uint)definition.Shape); writer.Write(definition.MassRaw); WriteVector(writer, definition.Dimensions);
            writer.Write(body.IsStatic); writer.Write(body.IsKinematic); WriteQuaternion(writer, body.State.Orientation);
            if (!body.IsKinematic) WriteVector(writer, body.State.Position);
            writer.Write(body.Geometry is not null); if (body.Geometry is { } geometry) WriteGeometry(writer, geometry);
            writer.Write(world.ContinuousBodies.Contains(id));
        }
        else if (kind == PhysicsEntityColliderKind.Plane)
        {
            var plane = world.Planes.Single(p => p.Id == id); WriteVector(writer, plane.Normal); writer.Write(plane.OffsetRaw);
        }
        else
        {
            var mesh = world.Meshes.Single(m => m.Id == id); WriteVector(writer, mesh.Position);
            writer.Write(Convert.FromHexString(mesh.Mesh.AssetHash));
        }
        var collision = world.CollisionConfiguration;
        var filter = collision?.Filters.SingleOrDefault(f => f.Id == id) ?? default;
        if (filter.Id == 0) filter = new(id, 1, uint.MaxValue);
        writer.Write(filter.Layer); writer.Write(filter.Mask); writer.Write(filter.IsTrigger);
        var disabled = (collision?.DisabledPairs ?? []).Where(p => p.ColliderA == id || p.ColliderB == id).ToArray();
        writer.Write(disabled.Length); foreach (var pair in disabled) { writer.Write(pair.ColliderA); writer.Write(pair.ColliderB); }
        writer.Flush(); return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }
    private static void WriteGeometry(BinaryWriter writer, RigidGeometry geometry)
    {
        writer.Write((uint)geometry.ShapeKind); WriteVector(writer, geometry.Dimensions);
        var children = geometry.Children; writer.Write(children.Length);
        foreach (var child in children)
        {
            writer.Write(child.Id); WriteGeometry(writer, child.Geometry); WriteVector(writer, child.LocalPosition);
            WriteQuaternion(writer, child.LocalOrientation); writer.Write(child.WeightRaw);
        }
    }
}
