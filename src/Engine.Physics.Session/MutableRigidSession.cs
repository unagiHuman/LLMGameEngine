using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableRigidTopologyEvent(TriggerEvent Physics,
    EntityId EntityA, EcsEntityHandle HandleA, EntityId EntityB, EcsEntityHandle HandleB);
public sealed record MutableRigidStepResult(DynamicsStepResult Dynamics, EcsStepResult Ecs,
    MutableRigidTopologyEvent[] TopologyEvents);

/// <summary>Owned general rigid physics and schema ECS, with atomic FIFO body lifetime changes.</summary>
public sealed partial class MutableRigidSession
{
    public const string ContractId = "rigid-ecs-mutablebody64-fifo64-generation-trigger-boundary-wake-fullsave-v12";
    public const int MaximumPendingCommands = 64, MaximumSnapshotBytes = 16 * 1024 * 1024;
    private EcsWorld _ecs;
    private RigidDynamicsWorld _physics;
    private readonly PhysicsEntityBinding[] _fixedBindings;
    private readonly byte[] _lineage;
    private readonly bool _jointTopology;
    private readonly bool _authoringTopology;
    private readonly bool _editableController;
    private Dictionary<uint, ulong> _jointLifetimes = [];
    private ulong _nextJointGeneration = 1;
    private Command[] _pending = [];
    private bool _busy;
    private enum Kind : uint { CreateBody = 1, Create = 2, Destroy = 3, Add = 4, Set = 5, Remove = 6, CreateJoint = 7, DestroyJoint = 8,
        CreatePlane = 9, CreateMesh = 10, DestroyTerrain = 11, EditBody = 12, EditMaterial = 13, EditJoint = 14 }
    private sealed record Command(Kind Kind, EcsCommand Ecs, byte[]? Body = null,
        JointDefinition Joint = default, EcsEntityHandle EndpointB = default, MutableJointHandle JointHandle = default,
        RigidPrimitiveDefinition Expected = default, RigidPrimitiveDefinition Replacement = default,
        PhysicsMaterial? ExpectedMaterial = null, PhysicsMaterial? ReplacementMaterial = null,
        JointDefinition ExpectedJoint = default);

    public long Tick => _physics.Tick;
    public int PendingCount => _pending.Length;
    public EcsWorld World { get { Outside(); return EcsWorld.Load(_ecs.Save()); } }
    public RigidDynamicsWorld Physics { get { Outside(); return RigidDynamicsWorld.Load(_physics.Save()); } }
    public EcsEntityState[] Entities { get { Outside(); return _ecs.Entities; } }
    public EcsComponentSchema[] Schemas => _ecs.Schemas;
    public EcsSystemDefinition[] Systems => _ecs.Systems;
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return Bindings(_ecs); } }
    public RigidWorldScaleProfile? ScaleProfile => _physics.ScaleProfile;
    public RigidSolverJobStatistics LastSolverJobStatistics => _physics.LastSolverJobStatistics;

    public MutableRigidSession(RigidDynamicsWorld physics, IEnumerable<PhysicsEntityBinding> bindings,
        IEnumerable<EcsComponentSchema>? extraSchemas = null, ulong seed = 1,
        IEnumerable<EcsSystemDefinition>? systems = null, bool jointTopology = false, bool authoringTopology = false,
        bool editableController = false)
    {
        ArgumentNullException.ThrowIfNull(physics); ArgumentNullException.ThrowIfNull(bindings);
        _editableController = editableController; authoringTopology |= editableController || physics.MaterialProfileEnabled || physics.JointTypesProfileEnabled;
        _authoringTopology = authoringTopology; jointTopology |= authoringTopology;
        _physics = jointTopology ? physics.WithContactManifoldCcd() : RigidDynamicsWorld.Load(physics.Save());
        _jointTopology = jointTopology;
        if (jointTopology) foreach (var joint in _physics.Joints) _jointLifetimes.Add(joint.Id, _nextJointGeneration++);
        if (_physics.Tick != 0) throw new EcsException("MUTABLE_INITIAL_TICK");
        if (_physics.Bodies.Length == 0) throw new EcsException("MUTABLE_EMPTY_BODY");
        var roots = bindings.Take((_physics.ScaleProfileEnabled ? EcsWorld.MaximumEntities : 96) + 1).OrderBy(r => r.EntityId).ToArray();
        var all = ColliderIds(_physics);
        if (_physics.ScaleProfileEnabled && (all.Length > EcsWorld.MaximumEntities || roots.Length > EcsWorld.MaximumEntities))
            throw new EcsException("MUTABLE_SCALE_ENTITY_COUNT");
        if (roots.Length != all.Length || roots.Any(r => !r.EntityId.IsValid)
            || roots.Select(r => r.EntityId).Distinct().Count() != roots.Length
            || !roots.Select(r => r.ColliderId).Order().SequenceEqual(all)) throw new EcsException("MUTABLE_BINDINGS");
        var extra = (extraSchemas ?? []).Take(EcsWorld.MaximumSchemas + 1).ToArray();
        _ecs = new EcsWorld(new[] { EcsPhysicsSession.BindingSchema, EcsPhysicsSession.PoseSchema }.Concat(extra), systems, seed);
        foreach (var root in roots)
            _ecs.Create(RootEntity(root.EntityId, "physics/" + root.ColliderId.ToString(System.Globalization.CultureInfo.InvariantCulture), root.ColliderId, _physics, []));
        _fixedBindings = authoringTopology ? [] : roots.Where(r => !_physics.Bodies.Any(b => b.State.Definition.Id == r.ColliderId)).ToArray();
        _lineage = System.Security.Cryptography.SHA256.HashData([.. _ecs.Save(), .. _physics.Save()]);
        Validate(_ecs, _physics); _ = SaveCandidate(_ecs, _physics, []);
    }
    private MutableRigidSession(EcsWorld ecs, RigidDynamicsWorld physics, PhysicsEntityBinding[] fixedBindings,
        byte[] lineage, Command[] pending, bool jointTopology = false, Dictionary<uint, ulong>? jointLifetimes = null, ulong nextJointGeneration = 1,
        bool authoringTopology = false, bool editableController = false)
    { _ecs = ecs; _physics = physics; _fixedBindings = fixedBindings; _lineage = lineage; _pending = pending;
      _jointTopology = jointTopology; _authoringTopology = authoringTopology; _editableController = editableController;
      _jointLifetimes = jointLifetimes ?? []; _nextJointGeneration = nextJointGeneration; Validate(ecs, physics); }

    public bool TryGetHandle(EntityId id, out EcsEntityHandle handle) { Outside(); return _ecs.TryGetHandle(id, out handle); }
    public EcsEntityState Get(EntityId id) { Outside(); return _ecs.Get(id); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _ecs.Get(handle); }
    public EcsComponent GetComponent(EntityId id, ComponentId component) { Outside(); return _ecs.GetComponent(id, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _ecs.Query(components); }
    public uint GetColliderId(EntityId id)
    { Outside(); return checked((uint)_ecs.GetComponent(id, EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw); }

    /// <summary>Own authoring bytes now; resolve the new generation by UUID after a successful Step.</summary>
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition)
    {
        Outside(); ArgumentNullException.ThrowIfNull(entity); ProtectDefinition(entity);
        Queue(new(Kind.CreateBody, new(EcsCommandKind.Create, Entity: entity), EncodeBody(addition)));
    }
    public void QueueCreate(EcsEntityDefinition entity)
    { Outside(); ArgumentNullException.ThrowIfNull(entity); ProtectDefinition(entity); Queue(new(Kind.Create, new(EcsCommandKind.Create, Entity: entity))); }
    public void QueueDestroy(EcsEntityHandle handle)
    { Outside(); Queue(new(Kind.Destroy, new(EcsCommandKind.Destroy, handle))); }
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component)
    { Outside(); ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); Queue(new(Kind.Add, new(EcsCommandKind.Add, handle, Component: component))); }
    public void QueueSet(EcsEntityHandle handle, EcsComponent component)
    { Outside(); ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); Queue(new(Kind.Set, new(EcsCommandKind.Set, handle, Component: component))); }
    public void QueueRemove(EcsEntityHandle handle, ComponentId component)
    { Outside(); Protect(component); Queue(new(Kind.Remove, new(EcsCommandKind.Remove, handle, ComponentId: component))); }
    public void ClearPending() { Outside(); _ = SaveCandidate(_ecs, _physics, []); _pending = []; }
    private void Queue(Command command)
    {
        if (_pending.Length >= MaximumPendingCommands) throw new EcsException("MUTABLE_PENDING_COUNT");
        if (_authoringTopology && command.Kind == Kind.EditBody
            && _pending.Any(c => c.Kind == Kind.EditBody && c.Ecs.Handle == command.Ecs.Handle))
            throw new EcsException("MUTABLE_BODY_EDIT_PENDING");
        if (command.Kind == Kind.EditJoint && _pending.Any(c => c.Kind == Kind.EditJoint && c.JointHandle == command.JointHandle))
            throw new EcsException("MUTABLE_JOINT_EDIT_PENDING");
        ValidateCommand(command); var pending = _pending.Append(command).ToArray();
        ValidateAuthoringPending(pending);
        _ = SaveCandidate(_ecs, _physics, pending); _pending = pending;
    }
    private void ValidateCommand(Command command)
    {
        var world = EcsWorld.Load(_ecs.Save()); var c = command.Ecs;
        switch (command.Kind)
        {
            case Kind.CreateBody:
                if (command.Body is null) throw new EcsException("MUTABLE_COMMAND_BODY");
                _ = DecodeBody(command.Body); goto case Kind.Create;
            case Kind.CreatePlane:
                RequireAuthoringTopology(); _ = DecodePlane(command.Body!); goto case Kind.Create;
            case Kind.CreateMesh:
                RequireAuthoringTopology(); _ = DecodeMesh(command.Body!); goto case Kind.Create;
            case Kind.Create: ProtectDefinition(c.Entity!); world.QueueCreate(c.Entity!); break;
            case Kind.Destroy:
                var id = world.Get(c.Handle).Id;
                if (_authoringTopology && IsTerrain(world, _physics, c.Handle)) throw new EcsException("MUTABLE_TERRAIN_DESTROY_COMMAND");
                if (_fixedBindings.Any(b => b.EntityId == id)) throw new EcsException("MUTABLE_PINNED_COLLIDER");
                world.QueueDestroy(c.Handle); break;
            case Kind.Add: Protect(c.Component!.ComponentId); world.QueueAdd(c.Handle, c.Component); break;
            case Kind.Set: Protect(c.Component!.ComponentId); world.QueueSet(c.Handle, c.Component); break;
            case Kind.Remove: Protect(c.ComponentId); world.QueueRemove(c.Handle, c.ComponentId); break;
            case Kind.CreateJoint:
                RequireJointTopology(); ValidateJointProfile(_physics, command.Joint); ValidateJointEndpoints(world, _physics, command);
                RigidJointSolver.Validate(command.Joint, _physics.Bodies.Single(b => b.State.Definition.Id == command.Joint.BodyA),
                    _physics.Bodies.Single(b => b.State.Definition.Id == command.Joint.BodyB)); break;
            case Kind.DestroyJoint: RequireJointTopology(); RequireJointHandle(command.JointHandle, _jointLifetimes); break;
            case Kind.DestroyTerrain:
                RequireAuthoringTopology(); _ = RequireTerrain(world, _physics, c.Handle); world.QueueDestroy(c.Handle); break;
            case Kind.EditBody:
                RequireAuthoringTopology(); ValidateBodyEdit(world, _physics, command); break;
            case Kind.EditMaterial:
                RequireMaterials(); ValidateMaterialEdit(world, _physics, command); break;
            case Kind.EditJoint:
                ValidateJointEdit(world, _physics, command, _jointLifetimes); break;
            default: throw new EcsException("MUTABLE_COMMAND_KIND");
        }
    }
    public uint NextRandomUInt32()
    {
        Outside(); var ecs = EcsWorld.Load(_ecs.Save()); uint value = ecs.NextRandomUInt32();
        Validate(ecs, _physics); _ = SaveCandidate(ecs, _physics, _pending); _ecs = ecs; return value;
    }
    /// <summary>Existing terrain targets are owned by the complete physics Snapshot, independently of the FIFO.</summary>
    public void SetKinematicTargets(IEnumerable<KinematicTarget> targets)
    {
        Outside(); _busy = true;
        try
        {
            var physics = RigidDynamicsWorld.Load(_physics.Save()); physics.SetKinematicTargets(targets);
            Validate(_ecs, physics); _ = SaveCandidate(_ecs, physics, _pending); _physics = physics;
        }
        finally { _busy = false; }
    }
    public MutableRigidStepResult Step(IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null, IEnumerable<EcsSystemInvocation>? systems = null) =>
        StepCore(wrenches, impulses, systems, null);

    /// <summary>Complete physics Island jobs and gameplay jobs before atomic owner publication.</summary>
    public MutableRigidStepResult StepJobs(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null, IEnumerable<EcsSystemInvocation>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        return StepCore(wrenches, impulses, systems, scheduler);
    }

    private MutableRigidStepResult StepCore(IEnumerable<BodyWrench>? wrenches,
        IEnumerable<BodyImpulse>? impulses, IEnumerable<EcsSystemInvocation>? systems, JobScheduler? scheduler)
    {
        Outside(); _busy = true;
        try
        {
            var ecs = EcsWorld.Load(_ecs.Save()); var physics = RigidDynamicsWorld.Load(_physics.Save());
            var jointLifetimes = new Dictionary<uint, ulong>(_jointLifetimes); ulong nextJointGeneration = _nextJointGeneration;
            var structural = new List<MutableRigidTopologyEvent>();
            foreach (var command in _pending) Apply(ecs, ref physics, command, structural, jointLifetimes, ref nextJointGeneration);
            var dynamics = scheduler is null ? physics.Step(wrenches, impulses) : physics.StepJobs(scheduler, wrenches, impulses);
            foreach (var binding in Bindings(ecs))
                if (Pose(binding.ColliderId, physics) is { } pose)
                    ecs.Set(ecs.Get(binding.EntityId).Handle, pose);
            var result = scheduler is null ? ecs.Step(systems) : ecs.StepJobs(scheduler, systems);
            Validate(ecs, physics); _ = SaveCandidate(ecs, physics, [], jointLifetimes, nextJointGeneration);
            var accepted = new MutableRigidStepResult(dynamics, result, structural.ToArray());
            _ecs = ecs; _physics = physics; _pending = []; _jointLifetimes = jointLifetimes; _nextJointGeneration = nextJointGeneration; return accepted;
        }
        finally { _busy = false; }
    }
    private void Apply(EcsWorld ecs, ref RigidDynamicsWorld physics, Command command, List<MutableRigidTopologyEvent> events,
        Dictionary<uint, ulong> jointLifetimes, ref ulong nextJointGeneration)
    {
        var c = command.Ecs;
        switch (command.Kind)
        {
            case Kind.CreateBody:
            {
                var old = BindingOwners(ecs); var addition = DecodeBody(command.Body!);
                var change = physics.WithBodyChanges([addition], []);
                ecs.Create(RootEntity(c.Entity!.Id, c.Entity.Name, addition.Body.State.Definition.Id, change.World, c.Entity.Components));
                MapEvents(change.TriggerEvents, old, BindingOwners(ecs), events); physics = change.World; break;
            }
            case Kind.Create: ecs.Create(c.Entity!); break;
            case Kind.Destroy:
            {
                var entity = ecs.Get(c.Handle);
                if (entity.Components.Any(v => v.ComponentId == EcsPhysicsSession.BindingComponentId))
                {
                    var old = BindingOwners(ecs);
                    uint collider = checked((uint)ecs.GetComponent(entity.Id, EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw);
                    var change = physics.WithBodyChanges([], [collider]);
                    ecs.Destroy(c.Handle); MapEvents(change.TriggerEvents, old, BindingOwners(ecs), events); physics = change.World;
                }
                else ecs.Destroy(c.Handle);
                break;
            }
            case Kind.Add: ecs.Add(c.Handle, c.Component!); break;
            case Kind.Set: ecs.Set(c.Handle, c.Component!); break;
            case Kind.Remove: ecs.Remove(c.Handle, c.ComponentId); break;
            case Kind.CreateJoint:
            {
                RequireJointTopology(); ValidateJointEndpoints(ecs, physics, command);
                if (nextJointGeneration == ulong.MaxValue) throw new EcsException("MUTABLE_JOINT_GENERATION_EXHAUSTED");
                var change = physics.WithJointChanges([command.Joint], []);
                jointLifetimes.Add(command.Joint.Id, nextJointGeneration++);
                var owners = BindingOwners(ecs); MapEvents(change.TriggerEvents, owners, owners, events);
                physics = change.World; break;
            }
            case Kind.EditJoint:
            {
                ValidateJointEdit(ecs, physics, command, jointLifetimes);
                physics = physics.WithJointDefinitionChanges([new(command.JointHandle.Id, command.ExpectedJoint, command.Joint)]); break;
            }
            case Kind.DestroyJoint:
            {
                RequireJointTopology(); RequireJointHandle(command.JointHandle, jointLifetimes);
                var change = physics.WithJointChanges([], [command.JointHandle.Id]);
                jointLifetimes.Remove(command.JointHandle.Id);
                var owners = BindingOwners(ecs); MapEvents(change.TriggerEvents, owners, owners, events);
                physics = change.World; break;
            }
            case Kind.CreatePlane:
            {
                RequireAuthoringTopology(); var old = BindingOwners(ecs); var addition = DecodePlane(command.Body!);
                var change = physics.WithTerrainChanges([addition], [], []);
                ecs.Create(RootEntity(c.Entity!.Id, c.Entity.Name, addition.Plane.Id, change.World, c.Entity.Components));
                MapEvents(change.TriggerEvents, old, BindingOwners(ecs), events); physics = change.World; break;
            }
            case Kind.CreateMesh:
            {
                RequireAuthoringTopology(); var old = BindingOwners(ecs); var addition = DecodeMesh(command.Body!);
                var change = physics.WithTerrainChanges([], [addition], []);
                ecs.Create(RootEntity(c.Entity!.Id, c.Entity.Name, addition.Mesh.Id, change.World, c.Entity.Components));
                MapEvents(change.TriggerEvents, old, BindingOwners(ecs), events); physics = change.World; break;
            }
            case Kind.DestroyTerrain:
            {
                RequireAuthoringTopology(); uint collider = RequireTerrain(ecs, physics, c.Handle); var old = BindingOwners(ecs);
                var change = physics.WithTerrainChanges([], [], [collider]);
                ecs.Destroy(c.Handle); MapEvents(change.TriggerEvents, old, BindingOwners(ecs), events); physics = change.World; break;
            }
            case Kind.EditBody:
            {
                RequireAuthoringTopology(); uint collider = ValidateBodyEdit(ecs, physics, command); var owners = BindingOwners(ecs);
                var change = physics.WithBodyDefinitionChanges([new(collider, command.Expected, command.Replacement)]);
                MapEvents(change.TriggerEvents, owners, owners, events); physics = change.World; break;
            }
            case Kind.EditMaterial:
            {
                RequireMaterials(); uint collider = ValidateMaterialEdit(ecs, physics, command);
                physics = physics.WithMaterialChanges([new(collider, command.ExpectedMaterial, command.ReplacementMaterial)]); break;
            }
            default: throw new EcsException("MUTABLE_COMMAND_KIND");
        }
    }
    private static Dictionary<uint, (EntityId Id, EcsEntityHandle Handle)> BindingOwners(EcsWorld ecs)
        => Bindings(ecs).ToDictionary(b => b.ColliderId, b => (b.EntityId, ecs.Get(b.EntityId).Handle));
    private static void MapEvents(TriggerEvent[] events, Dictionary<uint, (EntityId Id, EcsEntityHandle Handle)> old,
        Dictionary<uint, (EntityId Id, EcsEntityHandle Handle)> current, List<MutableRigidTopologyEvent> output)
    {
        foreach (var e in events)
        {
            var owners = e.Kind == TriggerEventKind.Exit ? old : current;
            var a = owners[e.Pair.ColliderA]; var b = owners[e.Pair.ColliderB];
            output.Add(new(e, a.Id, a.Handle, b.Id, b.Handle));
        }
    }
    private static PhysicsEntityBinding[] Bindings(EcsWorld ecs)
        => ecs.Query(EcsPhysicsSession.BindingComponentId).Select(e => new PhysicsEntityBinding(e.Id,
            checked((uint)ecs.GetComponent(e.Id, EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw))).ToArray();
    private static uint[] ColliderIds(RigidDynamicsWorld physics) => physics.Bodies.Select(b => b.State.Definition.Id)
        .Concat(physics.Planes.Select(p => p.Id)).Concat(physics.Meshes.Select(m => m.Id)).Order().ToArray();
    private static void Protect(ComponentId component)
    { if (component == EcsPhysicsSession.BindingComponentId || component == EcsPhysicsSession.PoseComponentId) throw new EcsException("MUTABLE_PROTECTED_COMPONENT"); }
    private static void ProtectDefinition(EcsEntityDefinition entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (string.IsNullOrEmpty(entity.Name) || entity.Name.Length > 128 || entity.Name.Any(char.IsControl)) throw new EcsException("ECS_NAME");
        try { if (Utf8.GetByteCount(entity.Name) > 512) throw new EcsException("ECS_NAME"); }
        catch (System.Text.EncoderFallbackException) { throw new EcsException("ECS_UNICODE"); }
        foreach (var c in entity.Components) Protect(c.ComponentId);
    }
    private void Outside() { if (_busy) throw new EcsException("MUTABLE_REENTRANT"); }
    private void Validate(EcsWorld ecs, RigidDynamicsWorld physics)
    {
        if (physics.ScaleProfile != _physics.ScaleProfile) throw new EcsException("MUTABLE_SCALE_PROFILE");
        if (physics.ScaleProfileEnabled && ColliderIds(physics).Length > EcsWorld.MaximumEntities) throw new EcsException("MUTABLE_SCALE_ENTITY_COUNT");
        if (physics.StabilizationV19Enabled && !_editableController) throw new EcsException("MUTABLE_STABILIZATION_UNSUPPORTED");
        if (_editableController && (!_jointTopology || !_authoringTopology)) throw new EcsException("MUTABLE_EDITABLE_CONTROLLER_PROFILE");
        if (physics.JointTypesProfileEnabled != _physics.JointTypesProfileEnabled || physics.JointTypesProfileEnabled && !_authoringTopology)
            throw new EcsException("MUTABLE_JOINT_TYPES_PROFILE");
        if (physics.MaterialProfileEnabled != _physics.MaterialProfileEnabled || physics.MaterialProfileEnabled && !_authoringTopology)
            throw new EcsException("MUTABLE_MATERIAL_PROFILE");
        if (physics.ContactManifoldCcdProfile != _jointTopology) throw new EcsException("MUTABLE_CCD_PROFILE");
        if (ecs.Tick != physics.Tick || ecs.PendingCount != 0) throw new EcsException("MUTABLE_TICK");
        if (physics.Bodies.Length == 0) throw new EcsException("MUTABLE_EMPTY_BODY");
        if (!ecs.Schemas.Any(s => EcsPhysicsSession.BindingSchema.Equals(s)) || !ecs.Schemas.Any(s => EcsPhysicsSession.PoseSchema.Equals(s))) throw new EcsException("MUTABLE_SCHEMA");
        foreach (var system in ecs.Systems)
        { foreach (var id in system.Writes) Protect(id); if (system.AllowsStructure) throw new EcsException("MUTABLE_SYSTEM_STRUCTURE"); }
        var bindings = Bindings(ecs);
        if (!bindings.Select(b => b.ColliderId).Order().SequenceEqual(ColliderIds(physics))) throw new EcsException("MUTABLE_BINDINGS");
        var fixedIds = physics.Planes.Select(p => p.Id).Concat(physics.Meshes.Select(m => m.Id)).Order().ToArray();
        if (_authoringTopology)
        {
            if (!_jointTopology || _fixedBindings.Length != 0) throw new EcsException("MUTABLE_AUTHORING_PROFILE");
        }
        else if (!_fixedBindings.Select(b => b.ColliderId).Order().SequenceEqual(fixedIds)
            || _fixedBindings.Any(b => !bindings.Contains(b))) throw new EcsException("MUTABLE_FIXED_BINDINGS");
        foreach (var e in ecs.Entities)
        {
            var root = bindings.Where(b => b.EntityId == e.Id).ToArray();
            if (root.Length == 0)
            { if (e.Components.Any(c => c.ComponentId == EcsPhysicsSession.PoseComponentId)) throw new EcsException("MUTABLE_UNBOUND_POSE"); continue; }
            uint id = root[0].ColliderId;
            if (!ecs.GetComponent(e.Id, EcsPhysicsSession.BindingComponentId).Equals(Binding(id, physics))) throw new EcsException("MUTABLE_BINDING");
            var pose = Pose(id, physics);
            if (pose is null ? ecs.HasComponent(e.Id, EcsPhysicsSession.PoseComponentId)
                : !ecs.GetComponent(e.Id, EcsPhysicsSession.PoseComponentId).Equals(pose)) throw new EcsException("MUTABLE_POSE");
        }
    }
    private static EcsEntityDefinition RootEntity(EntityId entity, string name, uint id, RigidDynamicsWorld physics, IEnumerable<EcsComponent> extra)
    {
        var components = extra.Append(Binding(id, physics));
        if (Pose(id, physics) is { } pose) components = components.Append(pose);
        return new(entity, name, components);
    }
    private static EcsComponent Binding(uint id, RigidDynamicsWorld physics)
    {
        var body = physics.Bodies.Where(b => b.State.Definition.Id == id).ToArray();
        long kind = body.Length != 0 ? 1 : physics.Planes.Any(p => p.Id == id) ? 2 : 3;
        return new(EcsPhysicsSession.BindingComponentId,
            [new(EcsPhysicsSession.ColliderIdField, EcsValue.FromInt64(id)), new(EcsPhysicsSession.ColliderKindField, EcsValue.FromInt64(kind)),
             new(EcsPhysicsSession.KinematicField, EcsValue.FromBoolean(body.Length != 0 && body[0].IsKinematic))]);
    }
    private static EcsComponent? Pose(uint id, RigidDynamicsWorld physics)
    {
        var body = physics.Bodies.Where(b => b.State.Definition.Id == id).ToArray();
        PhysicsVector3 position, velocity; PhysicsQuaternion orientation;
        if (body.Length != 0) { position = body[0].State.Position; velocity = body[0].State.Velocity; orientation = body[0].State.Orientation; }
        else
        {
            var mesh = physics.Meshes.Where(m => m.Id == id).ToArray(); if (mesh.Length == 0) return null;
            position = mesh[0].Position; velocity = default; orientation = PhysicsQuaternion.Identity;
        }
        return new(EcsPhysicsSession.PoseComponentId,
            [new(EcsPhysicsSession.PositionXField, EcsValue.FromInt64(position.XRaw)), new(EcsPhysicsSession.PositionYField, EcsValue.FromInt64(position.YRaw)), new(EcsPhysicsSession.PositionZField, EcsValue.FromInt64(position.ZRaw)),
             new(EcsPhysicsSession.OrientationXField, EcsValue.FromInt64(orientation.XRaw)), new(EcsPhysicsSession.OrientationYField, EcsValue.FromInt64(orientation.YRaw)),
             new(EcsPhysicsSession.OrientationZField, EcsValue.FromInt64(orientation.ZRaw)), new(EcsPhysicsSession.OrientationWField, EcsValue.FromInt64(orientation.WRaw)),
             new(EcsPhysicsSession.VelocityXField, EcsValue.FromInt64(velocity.XRaw)), new(EcsPhysicsSession.VelocityYField, EcsValue.FromInt64(velocity.YRaw)), new(EcsPhysicsSession.VelocityZField, EcsValue.FromInt64(velocity.ZRaw))]);
    }
}
