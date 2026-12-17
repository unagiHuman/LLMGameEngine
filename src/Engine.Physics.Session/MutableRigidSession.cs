using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableRigidTopologyEvent(TriggerEvent Physics,
    EntityId EntityA, EcsEntityHandle HandleA, EntityId EntityB, EcsEntityHandle HandleB);
public sealed record MutableRigidStepResult(DynamicsStepResult Dynamics, EcsStepResult Ecs,
    MutableRigidTopologyEvent[] TopologyEvents);
public sealed record MutableRigidStepChangesResult(DynamicsStepResult Dynamics, EcsStepChangesResult Ecs,
    MutableRigidTopologyEvent[] TopologyEvents);
public readonly record struct MutableRigidBodyCreation(EcsEntityDefinition Entity, BodyTopologyAddition Addition);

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
    // A successful full decode certifies only these exact, privately owned bytes.
    // The addition contains values and immutable geometry; it is never an owner
    // receipt for the world into which a later FIFO boundary inserts the body.
    private sealed record BodyAuthoringReceipt(byte[] Bytes, BodyTopologyAddition Addition);
    private sealed record Command(Kind Kind, EcsCommand Ecs, byte[]? Body = null,
        JointDefinition Joint = default, EcsEntityHandle EndpointB = default, MutableJointHandle JointHandle = default,
        RigidPrimitiveDefinition Expected = default, RigidPrimitiveDefinition Replacement = default,
        PhysicsMaterial? ExpectedMaterial = null, PhysicsMaterial? ReplacementMaterial = null,
        JointDefinition ExpectedJoint = default, BodyAuthoringReceipt? BodyReceipt = null);

    public long Tick => _physics.Tick;
    public int PendingCount => _pending.Length;
    public EcsWorld World { get { Outside(); return _ecs.Fork(); } }
    public RigidDynamicsWorld Physics { get { Outside(); return _physics.Fork(); } }
    public EcsEntityState[] Entities { get { Outside(); return _ecs.Entities; } }
    public EcsComponentSchema[] Schemas => _ecs.Schemas;
    public EcsSystemDefinition[] Systems => _ecs.Systems;
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return Bindings(_ecs); } }
    public RigidWorldScaleProfile? ScaleProfile => _physics.ScaleProfile;
    public RigidSolverJobStatistics LastSolverJobStatistics => _physics.LastSolverJobStatistics;
    /// <summary>Independent activity values without creating another World owner.</summary>
    public BodySleepState[] SleepStates { get { Outside(); return _physics.SleepStates; } }

    public MutableRigidSession(RigidDynamicsWorld physics, IEnumerable<PhysicsEntityBinding> bindings,
        IEnumerable<EcsComponentSchema>? extraSchemas = null, ulong seed = 1,
        IEnumerable<EcsSystemDefinition>? systems = null, bool jointTopology = false, bool authoringTopology = false,
        bool editableController = false)
    {
        ArgumentNullException.ThrowIfNull(physics); ArgumentNullException.ThrowIfNull(bindings);
        _editableController = editableController; authoringTopology |= editableController || physics.MaterialProfileEnabled || physics.JointTypesProfileEnabled;
        _authoringTopology = authoringTopology; jointTopology |= authoringTopology;
        // An externally supplied World has not acquired this owner's acceptance
        // receipt. Preserve the complete canonical codec checks at this entrance.
        _physics = jointTopology ? physics.WithContactManifoldCcd() : RigidDynamicsWorld.Load(physics.Save());
        _scaleLimits = GetScaleLimits(_physics.ScaleProfile);
        _jointTopology = jointTopology;
        if (jointTopology) foreach (var joint in _physics.Joints) _jointLifetimes.Add(joint.Id, _nextJointGeneration++);
        if (_physics.Tick != 0) throw new EcsException("MUTABLE_INITIAL_TICK");
        if (_physics.Bodies.Length == 0) throw new EcsException("MUTABLE_EMPTY_BODY");
        var roots = bindings.Take((_physics.ScaleProfileEnabled ? EntityCapacity : 96) + 1).OrderBy(r => r.EntityId).ToArray();
        var all = ColliderIds(_physics);
        if (_physics.ScaleProfileEnabled && (all.Length > EntityCapacity || roots.Length > EntityCapacity))
            throw new EcsException("MUTABLE_SCALE_ENTITY_COUNT");
        if (roots.Length != all.Length || roots.Any(r => !r.EntityId.IsValid)
            || roots.Select(r => r.EntityId).Distinct().Count() != roots.Length
            || !roots.Select(r => r.ColliderId).Order().SequenceEqual(all)) throw new EcsException("MUTABLE_BINDINGS");
        var extra = (extraSchemas ?? []).Take(EcsWorld.MaximumSchemas + 1).ToArray();
        _ecs = new EcsWorld(new[] { EcsPhysicsSession.BindingSchema, EcsPhysicsSession.PoseSchema }.Concat(extra), systems, seed,
            EcsProfileFor(_physics.ScaleProfile));
        var mirror = new PhysicsMirror(_physics);
        _ecs.CreateEntities(roots.Select(root => RootEntity(root.EntityId,
            "physics/" + root.ColliderId.ToString(System.Globalization.CultureInfo.InvariantCulture), root.ColliderId, mirror, [])));
        _fixedBindings = authoringTopology ? [] : roots.Where(r => !mirror.Bodies.ContainsKey(r.ColliderId)).ToArray();
        _lineage = System.Security.Cryptography.SHA256.HashData([.. _ecs.Save(), .. _physics.Save()]);
        Validate(_ecs, _physics); _ = ValidateSnapshotSizeCandidate(_ecs, _physics, []);
    }
    private MutableRigidSession(EcsWorld ecs, RigidDynamicsWorld physics, PhysicsEntityBinding[] fixedBindings,
        byte[] lineage, Command[] pending, bool jointTopology = false, Dictionary<uint, ulong>? jointLifetimes = null, ulong nextJointGeneration = 1,
        bool authoringTopology = false, bool editableController = false)
    { _ecs = ecs; _physics = physics; _scaleLimits = GetScaleLimits(physics.ScaleProfile); _fixedBindings = fixedBindings; _lineage = lineage; _pending = pending;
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
        Queue(CreateBodyCommand(entity, addition));
    }
    /// <summary>Atomically accepts an input-ordered batch into this profile's bounded FIFO.
    /// Each creation keeps the same structural boundary as QueueCreateBody. Resolve new
    /// handles by entity UUID after a successful Step.</summary>
    public void QueueCreateBodies(IEnumerable<MutableRigidBodyCreation> creations)
    {
        Outside(); ArgumentNullException.ThrowIfNull(creations); _busy = true;
        try
        {
            var owned = creations.Take(PendingCapacity - _pending.Length + 1).ToArray();
            if (owned.Length > PendingCapacity - _pending.Length) throw new EcsException("MUTABLE_PENDING_COUNT");
            var commands = new Command[owned.Length];
            long payloadLength = LargeScaleProfileEnabled ? PendingPayloadLength(_pending) : 0;
            for (int i = 0; i < owned.Length; i++)
            {
                var creation = owned[i]; ArgumentNullException.ThrowIfNull(creation.Entity); ProtectDefinition(creation.Entity);
                commands[i] = CreateBodyCommand(creation.Entity, creation.Addition);
                // Stop before authoring the next body once this accepted-prefix
                // budget is exceeded; a rejected batch never publishes its prefix.
                if (LargeScaleProfileEnabled) { payloadLength += PendingCommandLength(commands[i]); CheckPendingPayloadLength(payloadLength); }
            }
            QueueCommands(commands);
        }
        finally { _busy = false; }
    }
    public void QueueCreate(EcsEntityDefinition entity)
    { Outside(); ArgumentNullException.ThrowIfNull(entity); ProtectDefinition(entity); Queue(new(Kind.Create, new(EcsCommandKind.Create, Entity: entity))); }
    public void QueueDestroy(EcsEntityHandle handle)
    { Outside(); Queue(new(Kind.Destroy, new(EcsCommandKind.Destroy, handle))); }
    /// <summary>Atomically accepts current full handles in input order. The profile's
    /// FIFO limit and each removal's generation, trigger and wake boundary are preserved.</summary>
    public void QueueDestroyBodies(IEnumerable<EcsEntityHandle> handles)
    {
        Outside(); ArgumentNullException.ThrowIfNull(handles); _busy = true;
        try
        {
            var owned = handles.Take(PendingCapacity - _pending.Length + 1).ToArray();
            if (owned.Length > PendingCapacity - _pending.Length) throw new EcsException("MUTABLE_PENDING_COUNT");
            QueueCommands(owned.Select(handle => new Command(Kind.Destroy, new(EcsCommandKind.Destroy, handle))).ToArray());
        }
        finally { _busy = false; }
    }
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component)
    { Outside(); ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); Queue(new(Kind.Add, new(EcsCommandKind.Add, handle, Component: component))); }
    public void QueueSet(EcsEntityHandle handle, EcsComponent component)
    { Outside(); ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); Queue(new(Kind.Set, new(EcsCommandKind.Set, handle, Component: component))); }
    public void QueueRemove(EcsEntityHandle handle, ComponentId component)
    { Outside(); Protect(component); Queue(new(Kind.Remove, new(EcsCommandKind.Remove, handle, ComponentId: component))); }
    public void ClearPending() { Outside(); _ = ValidateSnapshotSizeCandidate(_ecs, _physics, []); _pending = []; }
    private void Queue(Command command) => QueueCommands([command]);
    private void QueueCommands(Command[] commands)
    {
        if (commands.Length == 0) return;
        if (_pending.Length + commands.Length > PendingCapacity) throw new EcsException("MUTABLE_PENDING_COUNT");
        var pending = _pending.Concat(commands).ToArray();
        foreach (var command in commands)
        {
            if (_authoringTopology && command.Kind == Kind.EditBody
                && pending.Count(c => c.Kind == Kind.EditBody && c.Ecs.Handle == command.Ecs.Handle) > 1)
                throw new EcsException("MUTABLE_BODY_EDIT_PENDING");
            if (command.Kind == Kind.EditJoint && pending.Count(c => c.Kind == Kind.EditJoint && c.JointHandle == command.JointHandle) > 1)
                throw new EcsException("MUTABLE_JOINT_EDIT_PENDING");
        }
        var world = _ecs.Fork(); var ecsCommands = new List<EcsCommand>();
        long payloadLength = LargeScaleProfileEnabled ? PendingPayloadLength(_pending) : 0;
        foreach (var command in commands)
        {
            ValidateCommand(command, world, ecsCommands);
            if (LargeScaleProfileEnabled) { payloadLength += PendingCommandLength(command); CheckPendingPayloadLength(payloadLength); }
        }
        if (ecsCommands.Count != 0) world.QueueCommands(ecsCommands);
        ValidateAuthoringPending(pending);
        _ = ValidateSnapshotSizeCandidate(_ecs, _physics, pending); _pending = pending;
    }
    private void ValidateCommand(Command command, EcsWorld? world = null, List<EcsCommand>? ecsCommands = null)
    {
        world ??= _ecs.Fork(); var c = command.Ecs;
        switch (command.Kind)
        {
            case Kind.CreateBody:
                if (command.Body is null) throw new EcsException("MUTABLE_COMMAND_BODY");
                _ = BodyAddition(command); goto case Kind.Create;
            case Kind.CreatePlane:
                RequireAuthoringTopology(); _ = DecodePlane(command.Body!); goto case Kind.Create;
            case Kind.CreateMesh:
                RequireAuthoringTopology(); _ = DecodeMesh(command.Body!); goto case Kind.Create;
            case Kind.Create: ProtectDefinition(c.Entity!); ValidateEcsCommand(world, c, ecsCommands); break;
            case Kind.Destroy:
                var id = world.Get(c.Handle).Id;
                if (_authoringTopology && IsTerrain(world, _physics, c.Handle)) throw new EcsException("MUTABLE_TERRAIN_DESTROY_COMMAND");
                if (_fixedBindings.Any(b => b.EntityId == id)) throw new EcsException("MUTABLE_PINNED_COLLIDER");
                ValidateEcsCommand(world, c, ecsCommands); break;
            case Kind.Add: Protect(c.Component!.ComponentId); ValidateEcsCommand(world, c, ecsCommands); break;
            case Kind.Set: Protect(c.Component!.ComponentId); ValidateEcsCommand(world, c, ecsCommands); break;
            case Kind.Remove: Protect(c.ComponentId); ValidateEcsCommand(world, c, ecsCommands); break;
            case Kind.CreateJoint:
                RequireJointTopology(); ValidateJointProfile(_physics, command.Joint); ValidateJointEndpoints(world, _physics, command);
                RigidJointSolver.Validate(command.Joint, _physics.Bodies.Single(b => b.State.Definition.Id == command.Joint.BodyA),
                    _physics.Bodies.Single(b => b.State.Definition.Id == command.Joint.BodyB)); break;
            case Kind.DestroyJoint: RequireJointTopology(); RequireJointHandle(command.JointHandle, _jointLifetimes); break;
            case Kind.DestroyTerrain:
                RequireAuthoringTopology(); _ = RequireTerrain(world, _physics, c.Handle); ValidateEcsCommand(world, c, ecsCommands); break;
            case Kind.EditBody:
                RequireAuthoringTopology(); ValidateBodyEdit(world, _physics, command); break;
            case Kind.EditMaterial:
                RequireMaterials(); ValidateMaterialEdit(world, _physics, command); break;
            case Kind.EditJoint:
                ValidateJointEdit(world, _physics, command, _jointLifetimes); break;
            default: throw new EcsException("MUTABLE_COMMAND_KIND");
        }
    }
    private static void ValidateEcsCommand(EcsWorld world, EcsCommand command, List<EcsCommand>? commands)
    {
        if (commands is null) world.QueueCommands([command]);
        else commands.Add(command);
    }
    public uint NextRandomUInt32()
    {
        Outside(); var ecs = _ecs.Fork(); uint value = ecs.NextRandomUInt32();
        Validate(ecs, _physics); _ = ValidateSnapshotSizeCandidate(ecs, _physics, _pending); _ecs = ecs; return value;
    }
    /// <summary>Existing terrain targets are owned by the complete physics Snapshot, independently of the FIFO.</summary>
    public void SetKinematicTargets(IEnumerable<KinematicTarget> targets)
    {
        Outside(); _busy = true;
        try
        {
            var physics = _physics.Fork(); physics.SetKinematicTargets(targets);
            Validate(_ecs, physics); _ = ValidateSnapshotSizeCandidate(_ecs, physics, _pending); _physics = physics;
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

    /// <summary>Runs the same complete transaction and returns final Entity/component
    /// differences, including queued topology and mirrored physics poses. Intermediate
    /// structural trigger boundaries remain in TopologyEvents.</summary>
    public MutableRigidStepChangesResult StepChanges(IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null, IEnumerable<EcsSystemInvocation>? systems = null)
        => StepCore(wrenches, impulses, systems, null, captureFullResult: false,
            (dynamics, ecs, _, events) => new MutableRigidStepChangesResult(dynamics, ecs.ChangesFromAccepted(_ecs), events));
    /// <summary>One atomic StepChanges with RigidDynamicsWorld.StepWithBoxFaces.
    /// This per-tick solver selection must also be supplied on replay.</summary>
    public MutableRigidStepChangesResult StepChangesWithBoxFaces()
        => StepCore(null, null, null, null, captureFullResult: false,
            (dynamics, ecs, _, events) => new MutableRigidStepChangesResult(dynamics, ecs.ChangesFromAccepted(_ecs), events),
            boxFaces: true);

    public MutableRigidStepChangesResult StepChangesJobs(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null, IEnumerable<EcsSystemInvocation>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        return StepCore(wrenches, impulses, systems, scheduler, captureFullResult: false,
            (dynamics, ecs, _, events) => new MutableRigidStepChangesResult(dynamics, ecs.ChangesFromAccepted(_ecs), events));
    }

    private MutableRigidStepResult StepCore(IEnumerable<BodyWrench>? wrenches,
        IEnumerable<BodyImpulse>? impulses, IEnumerable<EcsSystemInvocation>? systems, JobScheduler? scheduler)
        => StepCore(wrenches, impulses, systems, scheduler, captureFullResult: true,
            (dynamics, _, result, events) => new MutableRigidStepResult(dynamics, result!, events));
    private TResult StepCore<TResult>(IEnumerable<BodyWrench>? wrenches,
        IEnumerable<BodyImpulse>? impulses, IEnumerable<EcsSystemInvocation>? systems, JobScheduler? scheduler,
        bool captureFullResult, Func<DynamicsStepResult, EcsWorld, EcsStepResult?, MutableRigidTopologyEvent[], TResult> captureResult, bool boxFaces = false)
    {
        Outside(); _busy = true;
        try
        {
            var sample = RigidCostSample.Current;
            long start = sample?.Start() ?? 0;
            var ecs = _ecs.Fork(); var physics = _physics.Fork();
            var jointLifetimes = new Dictionary<uint, ulong>(_jointLifetimes); ulong nextJointGeneration = _nextJointGeneration;
            var structural = new List<MutableRigidTopologyEvent>();
            ApplyPending(ref ecs, ref physics, structural, jointLifetimes, ref nextJointGeneration);
            if (sample is not null)
            {
                sample.Mark(start, ref sample.Topology);
                physics.EnableStepTiming();
            }
            var dynamics = boxFaces ? physics.StepWithBoxFaces()
                : scheduler is null ? physics.Step(wrenches, impulses) : physics.StepJobs(scheduler, wrenches, impulses);
            if (sample is not null)
            {
                sample.Physics = physics.LastStepTiming;
                physics.EnableStepTiming(false);
                start = sample.Start();
            }
            var mirror = MirrorPoses(ecs, physics);
            EcsStepResult? result = null;
            if (captureFullResult) result = scheduler is null ? ecs.Step(systems) : ecs.StepJobs(scheduler, systems);
            else _ = ecs.StepWithoutResultCapture(systems, scheduler);
            if (sample is not null) start = sample.Mark(start, ref sample.Mirror);
            Validate(ecs, physics, mirror);
            if (sample is not null) start = sample.Mark(start, ref sample.Validation);
            _ = ValidateSnapshotSizeCandidate(ecs, physics, [], jointLifetimes, nextJointGeneration);
            if (sample is not null) start = sample.Mark(start, ref sample.Size);
            var accepted = captureResult(dynamics, ecs, result, structural.ToArray());
            if (sample is not null) sample.Mark(start, ref sample.Capture);
            _ecs = ecs; _physics = physics; _pending = []; _jointLifetimes = jointLifetimes; _nextJointGeneration = nextJointGeneration; return accepted;
        }
        finally { _busy = false; }
    }
    private void ApplyPending(ref EcsWorld ecs, ref RigidDynamicsWorld physics, List<MutableRigidTopologyEvent> events,
        Dictionary<uint, ulong> jointLifetimes, ref ulong nextJointGeneration)
    {
        for (int i = 0; i < _pending.Length;)
        {
            int end = i;
            if (_pending[i].Kind == Kind.CreateBody)
            {
                while (end < _pending.Length && _pending[end].Kind == Kind.CreateBody) end++;
                if (end - i > 1 && TryApplyBodyCreations(ref ecs, ref physics, i, end)) { i = end; continue; }
            }
            else if (_pending[i].Kind == Kind.Destroy)
            {
                while (end < _pending.Length && _pending[end].Kind == Kind.Destroy) end++;
                if (end - i > 1 && TryApplyBodyDestructions(ref ecs, ref physics, i, end)) { i = end; continue; }
            }
            Apply(ecs, ref physics, _pending[i++], events, jointLifetimes, ref nextJointGeneration);
        }
    }
    private bool TryApplyBodyCreations(ref EcsWorld ecs, ref RigidDynamicsWorld physics, int begin, int end)
    {
        // Retain the initial Tick-zero proof. At later Ticks require a flat
        // codec and no stateful contact/trigger/activity boundary. Then primitive
        // additions only increase the canonical counts and encoded lengths.
        var bodies = physics.Bodies;
        if (physics.ContinuousBodies.Length != 0 || physics.KinematicProfile
            || physics.SleepConfiguration is not null || physics.Meshes.Length != 0
            || bodies.Any(body => !InitialCreationPrimitive(body))
            || physics.Tick != 0 && !CanBatchPrimitiveBoundary(physics, bodies, adding: true)) return false;
        var additions = new BodyTopologyAddition[end - begin];
        for (int i = begin; i < end; i++)
        {
            additions[i - begin] = BodyAddition(_pending[i]);
            if (physics.Tick != 0 && (additions[i - begin].Body.Geometry is not null || additions[i - begin].Filter is not null)
                && physics.ContactCache.Length != 0) return false;
            if (additions[i - begin].Continuous || additions[i - begin].Body.IsKinematic
                || !InitialCreationPrimitive(additions[i - begin].Body)
                || physics.Tick != 0 && additions[i - begin].Filter is { IsTrigger: true }) return false;
        }
        try
        {
            // Add-only capacity is monotonic. WithBodyChanges rejects all BodyId
            // conflicts; CreateEntities checks UUID/reference lifetime in order.
            // Their candidates remain private until both complete checks pass.
            var changed = physics.WithSessionBodyChanges(additions, []);
            if (changed.TriggerEvents.Length != 0) return false;
            var mirror = new PhysicsMirror(changed.World);
            var entities = Enumerable.Range(begin, end - begin).Select(i => RootEntity(_pending[i].Ecs.Entity!.Id,
                _pending[i].Ecs.Entity!.Name, additions[i - begin].Body.State.Definition.Id, mirror,
                _pending[i].Ecs.Entity!.Components)).ToArray();
            var trialEcs = ecs.Fork(); trialEcs.CreateEntities(entities);
            ecs = trialEcs; physics = changed.World; return true;
        }
        catch (Exception failure) when (failure is EcsException or RigidBodyException or ArithmeticException)
        {
            // Invalid input returns to the old per-command boundaries. This keeps
            // the first failing command and exact old diagnostic precedence.
            return false;
        }
    }
    private bool TryApplyBodyDestructions(ref EcsWorld ecs, ref RigidDynamicsWorld physics, int begin, int end)
    {
        var bodies = physics.Bodies;
        if (!CanBatchPrimitiveBoundary(physics, bodies) || ecs.AcceptedHasEntityReferencesForOwner()) return false;
        try
        {
            var bodyIds = bodies.Select(body => body.State.Definition.Id).ToHashSet();
            var bindings = ecs.AcceptedComponentsForOwner(EcsPhysicsSession.BindingComponentId).ToDictionary(entry => entry.Handle);
            var handles = new EcsEntityHandle[end - begin]; var removed = new uint[handles.Length];
            for (int i = begin; i < end; i++)
            {
                var handle = _pending[i].Ecs.Handle;
                if (!bindings.TryGetValue(handle, out var binding)) return false;
                uint collider = ColliderId(binding.Component);
                if (!bodyIds.Contains(collider) || _fixedBindings.Any(fixedBinding => fixedBinding.EntityId == binding.EntityId)) return false;
                handles[i - begin] = handle; removed[i - begin] = collider;
            }
            // Both trials remain private. Any duplicate, stale generation, last
            // Body removal or later error returns to the original FIFO boundaries.
            var changed = physics.WithSessionBodyChanges([], removed);
            if (changed.TriggerEvents.Length != 0) return false;
            var trialEcs = ecs.Fork(); trialEcs.DestroyEntities(handles);
            ecs = trialEcs; physics = changed.World; return true;
        }
        catch (Exception failure) when (failure is EcsException or RigidBodyException or ArithmeticException)
        { return false; }
    }
    private static bool CanBatchPrimitiveBoundary(RigidDynamicsWorld physics, ContactBody[] bodies, bool adding = false)
        => physics.ScaleProfileEnabled && physics.ContinuousBodies.Length == 0 && !physics.KinematicProfile
            && physics.PendingKinematicTargets.Length == 0 && physics.SleepConfiguration is null && physics.Meshes.Length == 0
            && physics.Joints.Length == 0 && physics.JointStates.Length == 0
            // Adding a new ID cannot remove or modify a surviving pair's
            // contact feature in this flat unfiltered world. Counts only
            // grow; a failed trial still takes the original FIFO path.
            && (physics.ContactCache.Length == 0 || adding && physics.LargeScaleProfileEnabled &&
                physics.CollisionConfiguration is null && !physics.MaterialProfileEnabled && bodies.All(b => b.Geometry is null))
            && physics.TriggerPairs.Length == 0 && !physics.ContactManifoldCcdProfile && !physics.StabilizationV19Enabled
            && physics.CollisionConfiguration?.Filters.Any(filter => filter.IsTrigger) != true
            && bodies.All(InitialCreationPrimitive);
    private static bool InitialCreationPrimitive(ContactBody body) => body.State.Definition.Shape is RigidShape.Sphere or RigidShape.Box
        && (body.Geometry is null || body.Geometry.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Box);
    private void Apply(EcsWorld ecs, ref RigidDynamicsWorld physics, Command command, List<MutableRigidTopologyEvent> events,
        Dictionary<uint, ulong> jointLifetimes, ref ulong nextJointGeneration)
    {
        var c = command.Ecs;
        switch (command.Kind)
        {
            case Kind.CreateBody:
            {
                var old = BindingOwners(ecs); var addition = BodyAddition(command);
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
        => ecs.AcceptedComponentsForOwner(EcsPhysicsSession.BindingComponentId).ToDictionary(e => ColliderId(e.Component), e => (e.EntityId, e.Handle));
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
        => ecs.AcceptedComponentsForOwner(EcsPhysicsSession.BindingComponentId).Select(e => new PhysicsEntityBinding(e.EntityId, ColliderId(e.Component))).ToArray();
    private static uint ColliderId(EcsEntityState entity) => checked((uint)entity.Components
        .Single(c => c.ComponentId == EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw);
    private static uint ColliderId(EcsComponent component) => checked((uint)component.Get(EcsPhysicsSession.ColliderIdField).Raw);
    private static uint[] ColliderIds(RigidDynamicsWorld physics) => new PhysicsMirror(physics).ColliderIds;

    // Public physics arrays are defensive copies. Capture each once per mirror or
    // validation instead of cloning the complete body array for every entity pose.
    private sealed class PhysicsMirror
    {
        public readonly RigidDynamicsWorld.AcceptedBodyLookup Bodies;
        public readonly Dictionary<uint, RigidStaticMeshCollider> Meshes;
        public readonly uint[] FixedIds, ColliderIds;
        public PhysicsMirror(RigidDynamicsWorld physics)
        {
            Bodies = physics.BodiesAcceptedForOwner();
            Meshes = physics.Meshes.ToDictionary(m => m.Id);
            FixedIds = physics.Planes.Select(p => p.Id).Concat(Meshes.Keys).Order().ToArray();
            ColliderIds = Bodies.Keys.Concat(FixedIds).Order().ToArray();
        }
    }
    private static PhysicsMirror MirrorPoses(EcsWorld ecs, RigidDynamicsWorld physics)
    {
        var mirror = new PhysicsMirror(physics);
        var handles = new List<EcsEntityHandle>(); var values = new List<long>();
        Span<long> actual = stackalloc long[10]; Span<long> expected = stackalloc long[10];
        foreach (var binding in ecs.AcceptedComponentsForOwner(EcsPhysicsSession.BindingComponentId))
        {
            uint id = ColliderId(binding.Component);
            if (!TryGetPose(id, mirror, out var position, out var orientation, out var velocity)) continue;
            ecs.CopyNumericRow(binding.Handle, EcsPhysicsSession.PoseComponentId, actual);
            WritePoseRaw(expected, position, orientation, velocity);
            if (actual.SequenceEqual(expected)) continue;
            handles.Add(binding.Handle);
            for (int field = 0; field < expected.Length; field++) values.Add(expected[field]);
        }
        // Only changed rows are transferred; an all-Sleep Tick allocates no
        // full-World pose buffers. The bulk boundary owns and validates values
        // without an intermediate EcsComponent/field array per changed Body.
        if (handles.Count != 0) ecs.SetNumericRows(EcsPhysicsSession.PoseComponentId,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(handles), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(values));
        return mirror;
    }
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
    private void Validate(EcsWorld ecs, RigidDynamicsWorld physics, PhysicsMirror? mirror = null)
    {
        mirror ??= new PhysicsMirror(physics);
        if (physics.ScaleProfile != _physics.ScaleProfile) throw new EcsException("MUTABLE_SCALE_PROFILE");
        if (ecs.ScaleProfile != EcsProfileFor(physics.ScaleProfile)) throw new EcsException("MUTABLE_ECS_SCALE_PROFILE");
        if (physics.ScaleProfileEnabled && mirror.ColliderIds.Length > EntityCapacity) throw new EcsException("MUTABLE_SCALE_ENTITY_COUNT");
        if (physics.StabilizationV19Enabled && !_editableController) throw new EcsException("MUTABLE_STABILIZATION_UNSUPPORTED");
        if (_editableController && (!_jointTopology || !_authoringTopology)) throw new EcsException("MUTABLE_EDITABLE_CONTROLLER_PROFILE");
        if (physics.JointTypesProfileEnabled != _physics.JointTypesProfileEnabled || physics.JointTypesProfileEnabled && !_authoringTopology)
            throw new EcsException("MUTABLE_JOINT_TYPES_PROFILE");
        if (physics.MaterialProfileEnabled != _physics.MaterialProfileEnabled || physics.MaterialProfileEnabled && !_authoringTopology)
            throw new EcsException("MUTABLE_MATERIAL_PROFILE");
        if (physics.ContactManifoldCcdProfile != _jointTopology) throw new EcsException("MUTABLE_CCD_PROFILE");
        if (ecs.Tick != physics.Tick || ecs.PendingCount != 0) throw new EcsException("MUTABLE_TICK");
        if (mirror.Bodies.Count == 0) throw new EcsException("MUTABLE_EMPTY_BODY");
        if (!ecs.Schemas.Any(s => EcsPhysicsSession.BindingSchema.Equals(s)) || !ecs.Schemas.Any(s => EcsPhysicsSession.PoseSchema.Equals(s))) throw new EcsException("MUTABLE_SCHEMA");
        foreach (var system in ecs.Systems)
        { foreach (var id in system.Writes) Protect(id); if (system.AllowsStructure) throw new EcsException("MUTABLE_SYSTEM_STRUCTURE"); }
        var entries = ecs.AcceptedComponentsForOwner(EcsPhysicsSession.BindingComponentId);
        var bindings = entries.Select(e => new PhysicsEntityBinding(e.EntityId, ColliderId(e.Component))).ToArray();
        if (!bindings.Select(b => b.ColliderId).Order().SequenceEqual(mirror.ColliderIds)) throw new EcsException("MUTABLE_BINDINGS");
        if (_authoringTopology)
        {
            if (!_jointTopology || _fixedBindings.Length != 0) throw new EcsException("MUTABLE_AUTHORING_PROFILE");
        }
        else if (!_fixedBindings.Select(b => b.ColliderId).Order().SequenceEqual(mirror.FixedIds)
            || _fixedBindings.Any(b => !bindings.Contains(b))) throw new EcsException("MUTABLE_FIXED_BINDINGS");
        var byEntity = entries.ToDictionary(e => e.EntityId, e => e.Component);
        var poses = ecs.AcceptedNumericHandlesForOwner(EcsPhysicsSession.PoseComponentId).ToDictionary(e => e.EntityId, e => e.Handle);
        // Preserve the old EntityId diagnostic order, including unbound poses,
        // without allocating all entity snapshots or their gameplay components.
        foreach (var entity in byEntity.Keys.Concat(poses.Keys).Distinct().Order())
        {
            bool hasPose = poses.TryGetValue(entity, out var actual);
            if (!byEntity.TryGetValue(entity, out var binding))
            { if (hasPose) throw new EcsException("MUTABLE_UNBOUND_POSE"); continue; }
            uint id = ColliderId(binding);
            if (!BindingMatches(binding, id, mirror)) throw new EcsException("MUTABLE_BINDING");
            bool expected = TryGetPose(id, mirror, out _, out _, out _);
            if (!expected ? hasPose : !hasPose || !PoseMatches(ecs, actual, id, mirror)) throw new EcsException("MUTABLE_POSE");
        }
    }
    private static EcsEntityDefinition RootEntity(EntityId entity, string name, uint id, RigidDynamicsWorld physics, IEnumerable<EcsComponent> extra)
        => RootEntity(entity, name, id, new PhysicsMirror(physics), extra);
    private static EcsEntityDefinition RootEntity(EntityId entity, string name, uint id, PhysicsMirror mirror, IEnumerable<EcsComponent> extra)
    {
        var components = extra.Append(Binding(id, mirror));
        if (Pose(id, mirror) is { } pose) components = components.Append(pose);
        return new(entity, name, components);
    }
    private static EcsComponent Binding(uint id, RigidDynamicsWorld physics)
        => Binding(id, new PhysicsMirror(physics));
    private static EcsComponent Binding(uint id, PhysicsMirror mirror)
    {
        bool hasBody = mirror.Bodies.TryGetValue(id, out var body); long kind = hasBody ? 1 : mirror.Meshes.ContainsKey(id) ? 3 : 2;
        return new(EcsPhysicsSession.BindingComponentId,
            [new(EcsPhysicsSession.ColliderIdField, EcsValue.FromInt64(id)), new(EcsPhysicsSession.ColliderKindField, EcsValue.FromInt64(kind)),
             new(EcsPhysicsSession.KinematicField, EcsValue.FromBoolean(hasBody && body.IsKinematic))]);
    }
    private static bool BindingMatches(EcsComponent actual, uint id, PhysicsMirror mirror)
    {
        bool body = mirror.Bodies.TryGetValue(id, out var value); long kind = body ? 1 : mirror.Meshes.ContainsKey(id) ? 3 : 2;
        return actual.Get(EcsPhysicsSession.ColliderIdField).Raw == id
            && actual.Get(EcsPhysicsSession.ColliderKindField).Raw == kind
            && actual.Get(EcsPhysicsSession.KinematicField).Raw == (body && value.IsKinematic ? 1 : 0);
    }
    private static EcsComponent? Pose(uint id, RigidDynamicsWorld physics)
        => Pose(id, new PhysicsMirror(physics));
    private static EcsComponent? Pose(uint id, PhysicsMirror mirror)
    {
        if (!TryGetPose(id, mirror, out var position, out var orientation, out var velocity)) return null;
        return new(EcsPhysicsSession.PoseComponentId,
            [new(EcsPhysicsSession.PositionXField, EcsValue.FromInt64(position.XRaw)), new(EcsPhysicsSession.PositionYField, EcsValue.FromInt64(position.YRaw)), new(EcsPhysicsSession.PositionZField, EcsValue.FromInt64(position.ZRaw)),
             new(EcsPhysicsSession.OrientationXField, EcsValue.FromInt64(orientation.XRaw)), new(EcsPhysicsSession.OrientationYField, EcsValue.FromInt64(orientation.YRaw)),
             new(EcsPhysicsSession.OrientationZField, EcsValue.FromInt64(orientation.ZRaw)), new(EcsPhysicsSession.OrientationWField, EcsValue.FromInt64(orientation.WRaw)),
             new(EcsPhysicsSession.VelocityXField, EcsValue.FromInt64(velocity.XRaw)), new(EcsPhysicsSession.VelocityYField, EcsValue.FromInt64(velocity.YRaw)), new(EcsPhysicsSession.VelocityZField, EcsValue.FromInt64(velocity.ZRaw))]);
    }
    private static bool TryGetPose(uint id, PhysicsMirror mirror, out PhysicsVector3 position,
        out PhysicsQuaternion orientation, out PhysicsVector3 velocity)
    {
        if (mirror.Bodies.TryGetValue(id, out var body))
        { position = body.State.Position; velocity = body.State.Velocity; orientation = body.State.Orientation; return true; }
        position = default; velocity = default; orientation = PhysicsQuaternion.Identity;
        if (!mirror.Meshes.TryGetValue(id, out var mesh)) return false;
        position = mesh.Position; return true;
    }
    private static void WritePoseRaw(Span<long> values, PhysicsVector3 position, PhysicsQuaternion orientation, PhysicsVector3 velocity)
    {
        values[0] = position.XRaw; values[1] = position.YRaw; values[2] = position.ZRaw;
        values[3] = orientation.XRaw; values[4] = orientation.YRaw; values[5] = orientation.ZRaw; values[6] = orientation.WRaw;
        values[7] = velocity.XRaw; values[8] = velocity.YRaw; values[9] = velocity.ZRaw;
    }
    private static bool PoseMatches(EcsWorld ecs, EcsEntityHandle handle, uint id, PhysicsMirror mirror)
    {
        if (!TryGetPose(id, mirror, out var position, out var orientation, out var velocity)) return false;
        Span<long> actual = stackalloc long[10]; Span<long> expected = stackalloc long[10];
        ecs.CopyNumericRow(handle, EcsPhysicsSession.PoseComponentId, actual);
        WritePoseRaw(expected, position, orientation, velocity);
        return actual.SequenceEqual(expected);
    }
}
