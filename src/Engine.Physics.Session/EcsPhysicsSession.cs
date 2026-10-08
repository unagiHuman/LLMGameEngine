using System.Globalization;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Simulation;

namespace Engine.Physics.Session;

/// <summary>
/// General nonphysics ECS structure around fixed physics roots. Binding and pose
/// mirrors are protected; creating an ECS entity does not create a rigid body.
/// </summary>
public sealed partial class EcsPhysicsSession
{
    public const string ContractId = "ecs-physics-fixedroots-pinned-mirror64-fifo-fullsave-v11";
    public const int MaximumSnapshotBytes = 8 * 1024 * 1024;
    public static readonly ComponentId BindingComponentId = ComponentId.Parse("50000000-0000-4000-8000-000000000001");
    public static readonly ComponentId PoseComponentId = ComponentId.Parse("50000000-0000-4000-8000-000000000002");
    public static readonly FieldId ColliderIdField = Field(1), ColliderKindField = Field(2), KinematicField = Field(3);
    public static readonly FieldId PositionXField = Field(101), PositionYField = Field(102), PositionZField = Field(103);
    public static readonly FieldId OrientationXField = Field(104), OrientationYField = Field(105), OrientationZField = Field(106), OrientationWField = Field(107);
    public static readonly FieldId VelocityXField = Field(108), VelocityYField = Field(109), VelocityZField = Field(110);
    public static EcsComponentSchema BindingSchema { get; } = new(BindingComponentId, "physics-binding", 1,
        [new(ColliderIdField, "colliderId", EcsValueKind.Int64, EcsValue.FromInt64(1), 1, uint.MaxValue),
         new(ColliderKindField, "kind", EcsValueKind.Int64, EcsValue.FromInt64(1), 1, 3),
         new(KinematicField, "isKinematic", EcsValueKind.Boolean, EcsValue.FromBoolean(false))]);
    public static EcsComponentSchema PoseSchema { get; } = new(PoseComponentId, "physics-pose-mirror", 1,
        [RawField(PositionXField, "positionX", "m"), RawField(PositionYField, "positionY", "m"), RawField(PositionZField, "positionZ", "m"),
         RawField(OrientationXField, "orientationX", "none"), RawField(OrientationYField, "orientationY", "none"), RawField(OrientationZField, "orientationZ", "none"),
         RawField(OrientationWField, "orientationW", "none", Engine.Core.Numerics.Prototypes.Fix64.Scale),
         RawField(VelocityXField, "velocityX", "m/s"), RawField(VelocityYField, "velocityY", "m/s"), RawField(VelocityZField, "velocityZ", "m/s")]);
    private EcsWorld _world;
    private PhysicsSession _physics;
    private readonly PhysicsEntityBinding[] _roots;
    private readonly HashSet<EntityId> _rootIds;
    private bool _advancing;
    public long Tick => _physics.Tick;
    public int PendingCount => _world.PendingCount + (_physics.PendingInput is null ? 0 : 1) + _physics.PendingKinematicTargets.Length;
    public PhysicsSession Physics { get { Outside(); return PhysicsSession.Load(_physics.Save()); } }
    public EcsWorld World { get { Outside(); return EcsWorld.Load(_world.Save()); } }
    public EcsComponentSchema[] Schemas => _world.Schemas;
    public EcsSystemDefinition[] Systems => _world.Systems;
    public EcsEntityState[] Entities { get { Outside(); return _world.Entities; } }
    public PhysicsEntityBinding[] PhysicsBindings => (PhysicsEntityBinding[])_roots.Clone();

    public EcsPhysicsSession(PhysicsSession physics, IEnumerable<EcsComponentSchema>? extraSchemas = null,
        ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(physics); _physics = PhysicsSession.Load(physics.Save());
        if (_physics.Tick != 0) throw new EcsException("ECS_PHYSICS_INITIAL_TICK");
        var extra = (extraSchemas ?? []).Take(EcsWorld.MaximumSchemas + 1).ToArray();
        _world = new EcsWorld(new[] { BindingSchema, PoseSchema }.Concat(extra), systems, seed);
        _roots = _physics.Bindings; _rootIds = _roots.Select(r => r.EntityId).ToHashSet();
        var poses = _physics.Poses.ToDictionary(p => p.EntityId);
        foreach (var root in _roots)
        {
            var components = new List<EcsComponent> { Binding(root, poses.TryGetValue(root.EntityId, out var pose) ? pose : null) };
            if (poses.TryGetValue(root.EntityId, out pose)) components.Add(Pose(pose));
            _world.Create(new(root.EntityId, RootName(root.ColliderId), components));
        }
        Validate(_world, _physics); _ = Save();
    }
    private EcsPhysicsSession(EcsWorld world, PhysicsSession physics)
    {
        _world = world; _physics = physics; _roots = physics.Bindings; _rootIds = _roots.Select(r => r.EntityId).ToHashSet();
        Validate(world, physics);
    }
    public bool TryGetHandle(EntityId entity, out EcsEntityHandle handle) { Outside(); return _world.TryGetHandle(entity, out handle); }
    public EcsEntityState Get(EntityId entity) { Outside(); return _world.Get(entity); }
    public EcsComponent GetComponent(EntityId entity, ComponentId component) { Outside(); return _world.GetComponent(entity, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _world.Query(components); }
    public void QueueCreate(EcsEntityDefinition entity)
    { Outside(); ArgumentNullException.ThrowIfNull(entity); ProtectCreate(entity); Edit(world => world.QueueCreate(entity)); }
    public void QueueDestroy(EcsEntityHandle handle) { Outside(); ProtectEntity(_world.Get(handle).Id); Edit(world => world.QueueDestroy(handle)); }
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) { Outside(); ProtectComponent(component.ComponentId); Edit(world => world.QueueAdd(handle, component)); }
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) { Outside(); ProtectComponent(component.ComponentId); Edit(world => world.QueueSet(handle, component)); }
    public void QueueRemove(EcsEntityHandle handle, ComponentId component) { Outside(); ProtectComponent(component); Edit(world => world.QueueRemove(handle, component)); }
    public void ClearPendingStructure() { Outside(); Edit(world => world.ClearPending()); }
    public uint NextRandomUInt32()
    {
        Outside(); var candidate = EcsWorld.Load(_world.Save()); uint result = candidate.NextRandomUInt32();
        Validate(candidate, _physics); _ = SaveCandidate(candidate, _physics); _world = candidate; return result;
    }
    private void Edit(Action<EcsWorld> edit)
    {
        var candidate = EcsWorld.Load(_world.Save()); edit(candidate); Validate(candidate, _physics);
        _ = SaveCandidate(candidate, _physics); _world = candidate;
    }
    public PhysicsSessionStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null) => StepCore(systems, null);

    /// <summary>Run declared ECS systems on workers after the serial physics tick and pose mirror.</summary>
    public PhysicsSessionStepResult StepJobs(JobScheduler scheduler, IEnumerable<EcsSystemInvocation>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler); return StepCore(systems, scheduler);
    }
    private PhysicsSessionStepResult StepCore(IEnumerable<EcsSystemInvocation>? systems, JobScheduler? scheduler)
    {
        Outside(); _advancing = true;
        try
        {
            var physics = PhysicsSession.Load(_physics.Save()); var result = physics.Step();
            AdvanceCandidate(physics, systems, scheduler); return result;
        }
        finally { _advancing = false; }
    }
    /// <summary>Publish one external-driver physics tick together with mirrored poses and ECS commands.</summary>
    public EcsStepResult AdvanceTo(PhysicsSession next, IEnumerable<EcsSystemInvocation>? systems = null)
    {
        Outside(); ArgumentNullException.ThrowIfNull(next); _advancing = true;
        try { return AdvanceCandidate(PhysicsSession.Load(next.Save()), systems); }
        finally { _advancing = false; }
    }
    public EcsStepResult Publish(PhysicsSession next, IEnumerable<EcsSystemInvocation>? systems = null) => AdvanceTo(next, systems);
    private EcsStepResult AdvanceCandidate(PhysicsSession next, IEnumerable<EcsSystemInvocation>? systems, JobScheduler? scheduler = null)
    {
        if (_physics.Tick == long.MaxValue || next.Tick != _physics.Tick + 1) throw new EcsException("ECS_PHYSICS_TICK");
        var topology = PhysicsSession.Load(_physics.Save()); topology.Restore(next.Save());
        var world = EcsWorld.Load(_world.Save());
        foreach (var pose in next.Poses)
        { if (!world.TryGetHandle(pose.EntityId, out var handle)) throw new EcsException("ECS_PHYSICS_ROOT"); world.Set(handle, Pose(pose)); }
        var result = scheduler is null ? world.Step(systems) : world.StepJobs(scheduler, systems);
        Validate(world, next); _ = SaveCandidate(world, next);
        _world = world; _physics = next; return result;
    }
    /// <summary>Accept only pending-input/target changes at the same tick; all other physics bytes must match.</summary>
    public void SynchronizePending(PhysicsSession sameTick)
    {
        Outside(); ArgumentNullException.ThrowIfNull(sameTick); var candidate = PhysicsSession.Load(sameTick.Save());
        if (candidate.Tick != _physics.Tick || !NormalizePending(candidate).AsSpan().SequenceEqual(NormalizePending(_physics))) throw new EcsException("ECS_PHYSICS_PENDING_STATE");
        Validate(_world, candidate); _ = SaveCandidate(_world, candidate); _physics = candidate;
    }
    public void UpdatePending(PhysicsSession sameTick) => SynchronizePending(sameTick);
    private static byte[] NormalizePending(PhysicsSession physics)
    {
        var candidate = PhysicsSession.Load(physics.Save()); candidate.SetInput(candidate.ControllerEntity, default);
        candidate.SetKinematicTargets([]); return candidate.Save();
    }
    private void Outside() { if (_advancing) throw new EcsException("ECS_PHYSICS_REENTRANT"); }
    private void ProtectEntity(EntityId entity) { if (_rootIds.Contains(entity)) throw new EcsException("ECS_PHYSICS_PINNED_ROOT"); }
    private static void ProtectComponent(ComponentId component)
    { if (component == BindingComponentId || component == PoseComponentId) throw new EcsException("ECS_PHYSICS_PROTECTED_COMPONENT"); }
    private void ProtectCreate(EcsEntityDefinition entity)
    { ProtectEntity(entity.Id); foreach (var component in entity.Components) ProtectComponent(component.ComponentId); }
    private void Validate(EcsWorld world, PhysicsSession physics)
    {
        if (world.Tick != physics.Tick || !_roots.AsSpan().SequenceEqual(physics.Bindings)) throw new EcsException("ECS_PHYSICS_TOPOLOGY");
        var schemas = world.Schemas;
        if (!schemas.Any(s => BindingSchema.Equals(s)) || !schemas.Any(s => PoseSchema.Equals(s))) throw new EcsException("ECS_PHYSICS_SCHEMA");
        foreach (var system in world.Systems)
        {
            foreach (var id in system.Writes) ProtectComponent(id);
            // Structure-capable external systems could destroy a root behind the wrapper.
            if (system.AllowsStructure) throw new EcsException("ECS_PHYSICS_SYSTEM_STRUCTURE");
        }
        var poses = physics.Poses.ToDictionary(p => p.EntityId);
        foreach (var entity in world.Entities)
        {
            if (_rootIds.Contains(entity.Id))
            {
                var root = _roots.Single(r => r.EntityId == entity.Id);
                if (entity.Name != RootName(root.ColliderId)) throw new EcsException("ECS_PHYSICS_ROOT");
                var expectedBinding = Binding(root, poses.TryGetValue(entity.Id, out var pose) ? pose : null);
                if (!world.GetComponent(entity.Id, BindingComponentId).Equals(expectedBinding)) throw new EcsException("ECS_PHYSICS_BINDING");
                if (poses.TryGetValue(entity.Id, out pose))
                { if (!world.GetComponent(entity.Id, PoseComponentId).Equals(Pose(pose))) throw new EcsException("ECS_PHYSICS_MIRROR"); }
                else if (world.HasComponent(entity.Id, PoseComponentId)) throw new EcsException("ECS_PHYSICS_PLANE_POSE");
            }
            else if (entity.Components.Any(c => c.ComponentId == BindingComponentId || c.ComponentId == PoseComponentId)) throw new EcsException("ECS_PHYSICS_UNBOUND_COMPONENT");
        }
        foreach (var root in _roots) if (!world.TryGetHandle(root.EntityId, out _)) throw new EcsException("ECS_PHYSICS_ROOT");
        foreach (var command in world.PendingCommands)
        {
            if (command.Entity is { } entity) ProtectCreate(entity);
            if (command.Kind == EcsCommandKind.Destroy) ProtectEntity(world.Get(command.Handle).Id);
            if (command.Component is { } component) ProtectComponent(component.ComponentId);
            if (command.Kind == EcsCommandKind.Remove) ProtectComponent(command.ComponentId);
        }
    }
    private static FieldId Field(uint value) => FieldId.Parse("51000000-0000-4000-8000-" + value.ToString("x12", CultureInfo.InvariantCulture));
    private static EcsFieldSchema RawField(FieldId id, string name, string unit, long initial = 0) => new(id, name, EcsValueKind.Int64, EcsValue.FromInt64(initial), Unit: unit);
    private static string RootName(uint collider) => "physics/" + collider.ToString(CultureInfo.InvariantCulture);
    private static EcsComponent Binding(PhysicsEntityBinding root, PhysicsEntityPose? pose) => new(BindingComponentId,
        [new(ColliderIdField, EcsValue.FromInt64(root.ColliderId)), new(ColliderKindField, EcsValue.FromInt64((long)(pose?.Kind ?? PhysicsEntityColliderKind.Plane))),
         new(KinematicField, EcsValue.FromBoolean(pose?.IsKinematic ?? false))]);
    private static EcsComponent Pose(PhysicsEntityPose pose) => new(PoseComponentId,
        [new(PositionXField, EcsValue.FromInt64(pose.Position.XRaw)), new(PositionYField, EcsValue.FromInt64(pose.Position.YRaw)), new(PositionZField, EcsValue.FromInt64(pose.Position.ZRaw)),
         new(OrientationXField, EcsValue.FromInt64(pose.Orientation.XRaw)), new(OrientationYField, EcsValue.FromInt64(pose.Orientation.YRaw)),
         new(OrientationZField, EcsValue.FromInt64(pose.Orientation.ZRaw)), new(OrientationWField, EcsValue.FromInt64(pose.Orientation.WRaw)),
         new(VelocityXField, EcsValue.FromInt64(pose.Velocity.XRaw)), new(VelocityYField, EcsValue.FromInt64(pose.Velocity.YRaw)), new(VelocityZField, EcsValue.FromInt64(pose.Velocity.ZRaw))]);
}
