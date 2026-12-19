using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.SoftStep.Session;

/// <summary>One body to create: the root entity (gameplay components only) and its SoftStep body.</summary>
public readonly record struct SoftBodyCreation(EcsEntityDefinition Entity, SoftBodyDefinition Definition, SoftBodyState State);

/// <summary>Sleep state of one body, by collider id.</summary>
public readonly record struct SoftBodySleep(uint ColliderId, bool Asleep, uint Island, int QuietTicks);

/// <summary>Time of the parts of the last accepted tick, ms (not saved): copying both worlds, the physics side of the
/// queued commands, the physics step, the pose mirror into the ECS copy, the ECS step (commands, systems, differences),
/// merging the mirrored poses into the differences, publishing the bindings.</summary>
public readonly record struct SoftSessionTimings(double ForkMs, double CommandsMs, double PhysicsMs, double MirrorMs, double EcsStepMs,
    double MergeMs, double PublishMs);

/// <summary>Result of <see cref="SoftRigidSession.Step"/>: the physics tick statistics and the full ECS step result.</summary>
public sealed record SoftRigidStepResult(SoftStepStatistics Physics, EcsStepResult Ecs);

/// <summary>Result of <see cref="SoftRigidSession.StepChanges"/>: the physics tick statistics and the final ECS
/// differences of the tick (created and destroyed entities, changed components including the mirrored poses).</summary>
public sealed record SoftRigidStepChangesResult(SoftStepStatistics Physics, EcsStepChangesResult Ecs);

/// <summary>
/// The SoftStep solver behind the existing ECS, used like MutableRigidSession (spec/physics-softstep-world-v1.md §10):
/// queue commands (create and destroy bodies, gameplay components, velocities and impulses), then Step. Every body is a
/// root entity with the binding and pose-mirror components of EcsPhysicsSession, so EcsRenderBridge
/// (EcsRenderPose.Physics) and queries read it as they read MutableRigidSession. A tick is all or nothing: the pending
/// commands are applied in queue order at the start of the tick to private copies of both worlds, which are published
/// only when the physics step, the pose mirror and the ECS step all succeed.
/// Unsupported features (capsule, hull, compound, mesh, joint, kinematic, CCD, triggers, filters) stop at the queue
/// entry with SOFT_SOLVER_UNSUPPORTED_&lt;feature&gt;; nothing falls back to the old solver.
/// </summary>
public sealed class SoftRigidSession
{
    /// <summary>Contract of the session save and behaviour (the physics contract is SoftSave.ContractId).</summary>
    public const string ContractId = "softstep-ecs-session/v1 s3 binding-pose-mirror fifo 2026-12-19";
    /// <summary>Largest number of queued commands.</summary>
    public const int MaximumPendingCommands = 8192;
    private static ReadOnlySpan<byte> Magic => "SOFTSES1"u8;

    private enum Kind : byte { CreateBody, Create, Destroy, Add, Set, Remove, SetVelocity, Impulse }
    private sealed record Command(Kind Kind, EcsEntityHandle Handle = default, EcsEntityDefinition? Entity = null,
        EcsComponent? Component = null, ComponentId ComponentId = default, SoftBodyDefinition Body = default, SoftBodyState State = default,
        SoftVelocity Velocity = default, SoftVector3 Impulse = default, SoftVector3? Point = null);

    private EcsWorld _ecs;
    private SoftWorld _soft;
    private List<Command> _pending = [];
    private readonly HashSet<uint> _pendingBodyIds = [];
    // Collider id <-> entity of every body (rebuilt on Load; changed only when a tick is published).
    private readonly Dictionary<uint, (EcsEntityHandle Handle, EntityId Entity)> _byCollider = [];
    private readonly Dictionary<EcsEntityHandle, uint> _colliderByHandle = [];
    private readonly Dictionary<EntityId, uint> _colliderByEntity = [];
    private bool _busy;
    // Reused per-tick buffers.
    private uint[] _ids = [];
    private byte[] _asleep = [];
    private SoftVector3[] _pos = [], _lin = [], _ang = [];
    private SoftQuaternion[] _rot = [];
    // S4: the physics world of the next tick is the previous accepted one, overwritten (CopyStateFrom), so its
    // arrays and per-tick buffers are kept. Null until the first tick or after a load.
    private SoftWorld? _spare;
    private readonly HashSet<uint> _createdIds = [];
    private readonly Dictionary<uint, int> _createdIndex = [];
    private readonly List<uint> _removeBatch = [];
    // S4 pose mirror: the pose rows this session last published, per collider (the pose component is written by the
    // session only, spec §11.4). _poseSlot: collider -> row in _poseRaw (10 raw values); free rows are reused.
    private readonly Dictionary<uint, int> _poseSlot = [];
    private long[] _poseRaw = new long[160];
    private readonly Stack<int> _poseFree = new();
    private int _poseRows;
    // Rows of this tick to remember when it is published: collider ids and their 10 values each.
    private readonly List<uint> _cacheIds = [];
    private readonly List<long> _cacheValues = [];

    /// <summary>Creates an empty session: a SoftStep world (settings, static planes) and an ECS world with the physics
    /// binding and pose schemas plus <paramref name="extraSchemas"/>.</summary>
    public SoftRigidSession(SoftWorldSettings? settings = null, IEnumerable<SoftPlane>? planes = null,
        IEnumerable<EcsComponentSchema>? extraSchemas = null, ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null,
        EcsScaleProfile? ecsProfile = null)
    {
        var schemas = new[] { EcsPhysicsSession.BindingSchema, EcsPhysicsSession.PoseSchema }.Concat(extraSchemas ?? []);
        _ecs = new EcsWorld(schemas, systems, seed, ecsProfile);
        CheckSystems(_ecs);
        _soft = new SoftWorld(settings, planes?.ToArray());
    }

    private SoftRigidSession(EcsWorld ecs, SoftWorld soft)
    {
        _ecs = ecs; _soft = soft;
        CheckSystems(ecs);
        RebuildBindings();
    }

    // ------------------------------------------------------------------ queries

    /// <summary>Accepted ticks (the ECS and the physics tick are equal).</summary>
    public long Tick => _soft.Tick;

    /// <summary>
    /// Worker threads of the physics tick (S4, spec §11.1): null or one worker runs on the calling thread. The result is
    /// the same bits for every scheduler; the scheduler must not run another graph during <see cref="Step"/>.
    /// </summary>
    public Engine.Core.Jobs.JobScheduler? Scheduler
    {
        get => _soft.Scheduler;
        set { Outside(); _soft.Scheduler = value; if (_spare is not null) _spare.Scheduler = value; }
    }
    /// <summary>Queued commands.</summary>
    public int PendingCount => _pending.Count;
    /// <summary>A copy of the accepted ECS world.</summary>
    public EcsWorld World { get { Outside(); return _ecs.Fork(); } }
    /// <summary>A copy of the accepted SoftStep world.</summary>
    public SoftWorld Physics { get { Outside(); return _soft.Fork(); } }
    /// <summary>Time of the parts of the last accepted tick.</summary>
    public SoftSessionTimings LastTimings { get; private set; }
    private double _forkMs, _commandsMs, _physicsMs, _mirrorMs, _ecsMs;
    private static double Since(ref long t) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); double ms = (now - t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; t = now; return ms; }
    /// <summary>Statistics of the last accepted physics tick.</summary>
    public SoftStepStatistics LastPhysicsStatistics => _soft.LastStatistics;
    /// <summary>All entities of the accepted ECS world.</summary>
    public EcsEntityState[] Entities { get { Outside(); return _ecs.Entities; } }
    /// <summary>ECS schemas (binding, pose and the extra ones).</summary>
    public EcsComponentSchema[] Schemas => _ecs.Schemas;
    /// <summary>ECS systems.</summary>
    public EcsSystemDefinition[] Systems => _ecs.Systems;
    /// <summary>Entity and collider id of every body, in entity id order.</summary>
    public PhysicsEntityBinding[] PhysicsBindings
    { get { Outside(); return _colliderByEntity.Select(p => new PhysicsEntityBinding(p.Key, p.Value)).OrderBy(b => b.EntityId).ToArray(); } }
    /// <summary>Sleep state of every body in collider id order (static bodies are never asleep).</summary>
    public SoftBodySleep[] SleepStates
    {
        get
        {
            Outside();
            var ids = _soft.BodyIds();
            Array.Sort(ids);
            return ids.Select(id => { var s = _soft.GetSleepState(id); return new SoftBodySleep(id, s.Asleep, s.Island, s.QuietTicks); }).ToArray();
        }
    }
    /// <summary>Dynamic bodies awake now.</summary>
    public int AwakeBodyCount => _soft.AwakeBodyCount;
    /// <summary>Bodies (static and dynamic).</summary>
    public int BodyCount => _soft.BodyCount;

    public bool TryGetHandle(EntityId id, out EcsEntityHandle handle) { Outside(); return _ecs.TryGetHandle(id, out handle); }
    public EcsEntityState Get(EntityId id) { Outside(); return _ecs.Get(id); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _ecs.Get(handle); }
    public EcsComponent GetComponent(EntityId id, ComponentId component) { Outside(); return _ecs.GetComponent(id, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _ecs.Query(components); }
    /// <summary>Collider id of a body entity (SOFT_SESSION_NOT_BODY otherwise).</summary>
    public uint GetColliderId(EntityId id)
    {
        Outside();
        return _colliderByEntity.TryGetValue(id, out uint collider) ? collider
            : throw new SoftPhysicsException("SOFT_SESSION_NOT_BODY", $"entity {id} has no SoftStep body.");
    }
    /// <summary>Pose of a body after the last accepted tick (float, as the solver keeps it).</summary>
    public SoftPose GetPose(EntityId id) => _soft.GetPose(GetColliderId(id));
    /// <summary>Velocity of a body after the last accepted tick.</summary>
    public SoftVelocity GetVelocity(EntityId id) => _soft.GetVelocity(GetColliderId(id));

    /// <summary>
    /// The <paramref name="count"/> smallest collider ids not used by a body, a plane or a queued creation, ascending.
    /// Ids of destroyed bodies are reused smallest first; the result depends only on the session state.
    /// </summary>
    public uint[] AllocateColliderIds(int count)
    {
        Outside();
        if (count < 0 || count > MaximumPendingCommands) throw new SoftPhysicsException("SOFT_SESSION_COUNT", $"count must be 0..{MaximumPendingCommands}.");
        var used = new List<uint>(_soft.BodyCount + _soft.Planes.Count + _pendingBodyIds.Count);
        used.AddRange(_soft.BodyIds());
        foreach (var p in _soft.Planes) used.Add(p.Id);
        used.AddRange(_pendingBodyIds);
        used.Sort();
        var result = new uint[count];
        uint next = 1; int u = 0, k = 0;
        while (k < count)
        {
            while (u < used.Count && used[u] < next) u++;
            if (u < used.Count && used[u] == next) { next++; continue; }
            result[k++] = next++;
        }
        return result;
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Queues a body: the entity (gameplay components only) and the SoftStep body. Checked now (values, id
    /// unique among bodies, planes and queued creations); created at the start of the next Step.</summary>
    public void QueueCreateBody(EcsEntityDefinition entity, SoftBodyDefinition definition, SoftBodyState state)
        => QueueCreateBodies([new SoftBodyCreation(entity, definition, state)]);

    /// <summary>Queues a body from the existing author definition (converted by <see cref="SoftAuthoring.ToSoft(BodyTopologyAddition, SoftMaterial?)"/>).</summary>
    public void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition, SoftMaterial? material = null)
    {
        var (definition, state) = SoftAuthoring.ToSoft(addition, material);
        QueueCreateBody(entity, definition, state);
    }

    /// <summary>Queues several bodies at once, all or none.</summary>
    public void QueueCreateBodies(IEnumerable<SoftBodyCreation> creations)
    {
        Outside(); ArgumentNullException.ThrowIfNull(creations);
        var owned = creations.ToArray();
        var commands = new Command[owned.Length];
        var ids = new HashSet<uint>();
        for (int i = 0; i < owned.Length; i++)
        {
            var c = owned[i];
            ProtectDefinition(c.Entity);
            uint id = c.Definition.Id;
            if (_pendingBodyIds.Contains(id) || !ids.Add(id)) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} is already queued.");
            if (_soft.Contains(id) && !PendingDestroyOf(id))
                throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} already exists.");
            if (!_soft.Contains(id)) _soft.CheckBody(c.Definition, c.State);
            commands[i] = new Command(Kind.CreateBody, Entity: c.Entity, Body: c.Definition, State: c.State);
        }
        Enqueue(commands);
        foreach (var c in owned) _pendingBodyIds.Add(c.Definition.Id);
    }

    /// <summary>Queues bodies from the existing author definitions (MutableRigidSession's creation records).</summary>
    public void QueueCreateBodies(IEnumerable<MutableRigidBodyCreation> creations, SoftMaterial? material = null)
    {
        ArgumentNullException.ThrowIfNull(creations);
        QueueCreateBodies(creations.Select(c =>
        {
            var (definition, state) = SoftAuthoring.ToSoft(c.Addition, material);
            return new SoftBodyCreation(c.Entity, definition, state);
        }).ToArray());
    }

    /// <summary>Queues an entity without a body.</summary>
    public void QueueCreate(EcsEntityDefinition entity)
    { Outside(); ProtectDefinition(entity); Enqueue([new Command(Kind.Create, Entity: entity)]); }

    /// <summary>Queues the destruction of an entity; a body entity loses its body in the same tick.</summary>
    public void QueueDestroy(EcsEntityHandle handle) => QueueDestroyBodies([handle]);

    /// <summary>Queues several destructions in input order, all or none.</summary>
    public void QueueDestroyBodies(IEnumerable<EcsEntityHandle> handles)
    {
        Outside(); ArgumentNullException.ThrowIfNull(handles);
        var owned = handles.ToArray();
        var seen = new HashSet<EcsEntityHandle>();
        foreach (var h in owned)
        {
            _ = _ecs.Get(h);   // stale or unknown handle: the ECS diagnostic
            if (!seen.Add(h) || _pending.Any(p => p.Kind == Kind.Destroy && p.Handle == h))
                throw new SoftPhysicsException("SOFT_SESSION_DESTROY_TWICE", $"entity handle {h.Index}/{h.Generation} is already queued for destruction.");
        }
        Enqueue(owned.Select(h => new Command(Kind.Destroy, h)).ToArray());
    }

    public void QueueAdd(EcsEntityHandle handle, EcsComponent component)
    { Outside(); ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); Enqueue([new Command(Kind.Add, handle, Component: component)]); }
    public void QueueSet(EcsEntityHandle handle, EcsComponent component)
    { Outside(); ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); Enqueue([new Command(Kind.Set, handle, Component: component)]); }
    public void QueueRemove(EcsEntityHandle handle, ComponentId component)
    { Outside(); Protect(component); Enqueue([new Command(Kind.Remove, handle, ComponentId: component)]); }

    /// <summary>Queues a velocity change of a dynamic body (applied at the start of the tick; wakes its island).</summary>
    public void QueueSetVelocity(EcsEntityHandle handle, SoftVelocity velocity)
    { Outside(); BodyOf(handle); Enqueue([new Command(Kind.SetVelocity, handle, Velocity: velocity)]); }

    /// <summary>Queues an impulse at the centre of mass or at a world point (applied at the start of the tick; wakes its island).</summary>
    public void QueueImpulse(EcsEntityHandle handle, SoftVector3 impulse, SoftVector3? worldPoint = null)
    { Outside(); BodyOf(handle); Enqueue([new Command(Kind.Impulse, handle, Impulse: impulse, Point: worldPoint)]); }

    /// <summary>Joints are not supported (S5): always SOFT_SOLVER_UNSUPPORTED_JOINT; the session is unchanged.</summary>
    public void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB)
    { Outside(); throw SoftAuthoring.Joint(definition); }

    /// <summary>Static meshes are not supported (S5): always SOFT_SOLVER_UNSUPPORTED_MESH; the session is unchanged.</summary>
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition)
    { Outside(); throw SoftAuthoring.Mesh(addition); }

    /// <summary>Kinematic bodies are not supported: always SOFT_SOLVER_UNSUPPORTED_KINEMATIC; the session is unchanged.</summary>
    public void SetKinematicTargets(IEnumerable<KinematicTarget> targets)
    { Outside(); throw SoftAuthoring.Unsupported("KINEMATIC", targets?.FirstOrDefault().BodyId ?? 0, "kinematic targets"); }

    /// <summary>Drops every queued command.</summary>
    public void ClearPending() { Outside(); _pending = []; _pendingBodyIds.Clear(); }

    // ------------------------------------------------------------------ step

    /// <summary>Applies the queued commands, advances physics and the ECS one tick, mirrors the poses. All or nothing.</summary>
    public SoftRigidStepResult Step(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        var (stats, ecs, soft, _, _) = Advance(systems, changes: false, out var full, out _);
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        Publish(ecs, soft);
        LastTimings = new(_forkMs, _commandsMs, _physicsMs, _mirrorMs, _ecsMs, 0, Since(ref t));
        return new(stats, full!);
    }

    /// <summary>The same tick as <see cref="Step"/>, returning the final ECS differences (for EcsRenderBridge.Apply).</summary>
    public SoftRigidStepChangesResult StepChanges(IEnumerable<EcsSystemInvocation>? systems = null)
    {
        var (stats, ecs, soft, poseChanges, created) = Advance(systems, changes: true, out _, out var stepChanges);
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        var merged = MergeChanges(stepChanges!, poseChanges);
        double mergeMs = Since(ref t);
        Publish(ecs, soft);
        LastTimings = new(_forkMs, _commandsMs, _physicsMs, _mirrorMs, _ecsMs, mergeMs, Since(ref t));
        return new(stats, merged);
    }

    private (SoftStepStatistics, EcsWorld, SoftWorld, List<EcsComponentChange>, HashSet<EntityId>) Advance(
        IEnumerable<EcsSystemInvocation>? systems, bool changes, out EcsStepResult? full, out EcsStepChangesResult? stepChanges)
    {
        Outside(); _busy = true;
        try
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            // A private copy: published only when the whole tick succeeds.
            SoftWorld physics;
            if (_spare is null) physics = _soft.Fork();
            else { physics = _spare; physics.CopyStateFrom(_soft); }
            _spare = null;   // in use; given back by Publish (a failed tick drops it)
            var ecs = _ecs.Fork();
            _forkMs = Since(ref t);
            // 1. Physics side of the queued commands, in queue order. Consecutive destroys are one RemoveBodies (the
            // same result as one RemoveBody each, spec §11.4).
            var createdIds = _createdIds;
            createdIds.Clear();
            _removeBatch.Clear();
            foreach (var c in _pending)
            {
                if (c.Kind != Kind.Destroy) FlushRemovals(physics);
                switch (c.Kind)
                {
                    case Kind.CreateBody: physics.AddBody(c.Body, c.State); createdIds.Add(c.Body.Id); break;
                    case Kind.Destroy:
                        if (ColliderOfHandle(c.Handle) is uint id) _removeBatch.Add(id);
                        break;
                    case Kind.SetVelocity: physics.SetVelocity(ColliderOfHandle(c.Handle) ?? throw NotBody(c.Handle), c.Velocity); break;
                    case Kind.Impulse:
                        uint target = ColliderOfHandle(c.Handle) ?? throw NotBody(c.Handle);
                        if (c.Point is { } point) physics.ApplyImpulseAtPoint(target, c.Impulse, point);
                        else physics.ApplyLinearImpulse(target, c.Impulse);
                        break;
                }
            }
            FlushRemovals(physics);
            _commandsMs = Since(ref t);
            // 2. The physics tick.
            var stats = physics.Step();
            _physicsMs = Since(ref t);
            // 3. ECS commands in queue order; created bodies carry their pose after this tick.
            CopyDense(physics);
            var index = _createdIndex;
            index.Clear();
            _cacheIds.Clear(); _cacheValues.Clear();
            if (createdIds.Count != 0)
                for (int i = 0; i < physics.BodyCount; i++) if (createdIds.Contains(_ids[i])) index[_ids[i]] = i;
            var commands = new List<EcsCommand>(_pending.Count);
            var createdEntities = new HashSet<EntityId>();
            foreach (var c in _pending)
            {
                switch (c.Kind)
                {
                    case Kind.CreateBody:
                        int i = index[c.Body.Id];
                        var components = c.Entity!.Components.Append(Binding(c.Body.Id))
                            .Append(PoseComponent(_pos[i], _rot[i], _lin[i]));
                        RememberPose(c.Body.Id, i);
                        commands.Add(new(EcsCommandKind.Create, Entity: new EcsEntityDefinition(c.Entity.Id, c.Entity.Name, components)));
                        createdEntities.Add(c.Entity.Id);
                        break;
                    case Kind.Create: commands.Add(new(EcsCommandKind.Create, Entity: c.Entity)); break;
                    case Kind.Destroy: commands.Add(new(EcsCommandKind.Destroy, c.Handle)); break;
                    case Kind.Add: commands.Add(new(EcsCommandKind.Add, c.Handle, Component: c.Component)); break;
                    case Kind.Set: commands.Add(new(EcsCommandKind.Set, c.Handle, Component: c.Component)); break;
                    case Kind.Remove: commands.Add(new(EcsCommandKind.Remove, c.Handle, ComponentId: c.ComponentId)); break;
                }
            }
            // 4. Pose mirror of the bodies that existed before the tick and were or are awake.
            var poseChanges = MirrorPoses(ecs, physics, createdIds, changes);
            _mirrorMs = Since(ref t);
            if (commands.Count != 0) ecs.QueueCommands(commands);
            full = null; stepChanges = null;
            if (changes)
            {
                // The EcsComponents of the mirrored poses are made on the scheduler's workers while this thread runs
                // the ECS step (they read only the physics result).
                var poseJobs = StartPoseChanges();
                try { stepChanges = ecs.StepChanges(systems); }
                finally { poseJobs?.Complete(); }
                FinishPoseChanges(poseChanges);
            }
            else full = ecs.Step(systems);
            if (ecs.Tick != physics.Tick) throw new SoftPhysicsException("SOFT_SESSION_TICK", $"ECS tick {ecs.Tick} and physics tick {physics.Tick} differ.");
            _ecsMs = Since(ref t);
            return (stats, ecs, physics, poseChanges, createdEntities);
        }
        finally { _busy = false; }
    }

    private void Publish(EcsWorld ecs, SoftWorld soft)
    {
        // Bindings after the tick: checked first, then changed in place (nothing below can fail).
        var created = new List<(uint Id, EcsEntityHandle Handle, EntityId Entity)>();
        int destroyed = 0;
        foreach (var c in _pending)
        {
            if (c.Kind == Kind.Destroy && _colliderByHandle.ContainsKey(c.Handle)) destroyed++;
            if (c.Kind == Kind.CreateBody)
            {
                if (!ecs.TryGetHandle(c.Entity!.Id, out var h)) throw new SoftPhysicsException("SOFT_SESSION_BINDINGS", $"created entity {c.Entity.Id} is missing.");
                created.Add((c.Body.Id, h, c.Entity.Id));
            }
        }
        if (_byCollider.Count - destroyed + created.Count != soft.BodyCount)
            throw new SoftPhysicsException("SOFT_SESSION_BINDINGS", $"{_byCollider.Count - destroyed + created.Count} body entities for {soft.BodyCount} bodies.");
        foreach (var c in _pending)
            if (c.Kind == Kind.Destroy && _colliderByHandle.Remove(c.Handle, out uint id))
            {
                _colliderByEntity.Remove(_byCollider[id].Entity); _byCollider.Remove(id);
                if (_poseSlot.Remove(id, out int row)) _poseFree.Push(row);
            }
        foreach (var (id, h, entity) in created) Bind(id, h, entity);
        CommitPoses();
        _spare = ReferenceEquals(soft, _soft) ? null : _soft;
        _ecs = ecs; _soft = soft;
        _pending.Clear(); _pendingBodyIds.Clear();
    }

    private void Bind(uint id, EcsEntityHandle handle, EntityId entity)
    { _byCollider[id] = (handle, entity); _colliderByHandle[handle] = id; _colliderByEntity[entity] = id; }

    private readonly List<EcsEntityHandle> _rowHandles = [];
    private readonly List<long> _rowValues = [];

    // Pose rows of the bodies whose pose differs from the row this session last published (S4: compared with the
    // session's copy instead of reading the ECS row; a collider without a copy, after a load, reads its row once).
    // Bodies created this tick carry their pose in the create command.
    private List<EcsComponentChange> MirrorPoses(EcsWorld ecs, SoftWorld physics, HashSet<uint> createdIds, bool changes)
    {
        var list = _mirrorChanges;
        list.Clear();
        _changed.Clear();
        var rowHandles = _rowHandles; rowHandles.Clear();
        var values = _rowValues; values.Clear();
        Span<long> actual = stackalloc long[10], expected = stackalloc long[10];
        int n = physics.BodyCount;
        bool anyCreated = createdIds.Count != 0;
        for (int i = 0; i < n; i++)
        {
            uint id = _ids[i];
            if (anyCreated && createdIds.Contains(id)) continue;
            WriteRaw(expected, _pos[i], _rot[i], _lin[i]);
            if (_poseSlot.TryGetValue(id, out int row))
            {
                if (_poseRaw.AsSpan(row * 10, 10).SequenceEqual(expected)) continue;
            }
            else
            {
                if (!_byCollider.ContainsKey(id)) continue;
                ecs.CopyNumericRow(_byCollider[id].Handle, EcsPhysicsSession.PoseComponentId, actual);
                if (actual.SequenceEqual(expected)) { RememberRaw(id, expected); continue; }
            }
            if (!_byCollider.TryGetValue(id, out var bound)) continue;
            var handle = bound.Handle;
            rowHandles.Add(handle);
            foreach (long v in expected) values.Add(v);
            RememberRaw(id, expected);
            if (changes) _changed.Add(i);
        }

        if (rowHandles.Count != 0)
            ecs.SetNumericRows(EcsPhysicsSession.PoseComponentId, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rowHandles),
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(values));
        return list;
    }

    private readonly List<EcsComponentChange> _mirrorChanges = [];
    private readonly List<int> _changed = [];
    private EcsComponent[] _poseComponents = [];
    private Engine.Core.Jobs.JobGraph? _poseGraph;
    private Engine.Core.Jobs.JobScheduler? _poseGraphScheduler;
    private int _poseJobs;

    // The changes for EcsRenderBridge need one EcsComponent per changed pose (the ECS API is not changed, spec §11.4).
    // With a scheduler they are made on its workers, each a fixed slice written to its own entries (null: made here
    // already); FinishPoseChanges then lists them in body order as before.
    private Engine.Core.Jobs.JobCompletion? StartPoseChanges()
    {
        int count = _changed.Count;
        if (count == 0) return null;
        if (_poseComponents.Length < count) _poseComponents = new EcsComponent[Math.Max(count, _poseComponents.Length * 2)];
        var scheduler = _soft.Scheduler;
        int workers = scheduler?.WorkerCount ?? 1;
        if (workers > 1 && count >= 256)
        {
            if (_poseGraph is null || !ReferenceEquals(_poseGraphScheduler, scheduler))
            {
                var g = new Engine.Core.Jobs.JobGraph();
                for (int j = 0; j < workers; j++) { int slice = j; g.Add(() => BuildPoseSlice(slice)); }
                _poseGraph = g; _poseGraphScheduler = scheduler; _poseJobs = workers;
            }
            return scheduler!.Schedule(_poseGraph);
        }
        for (int k = 0; k < count; k++) _poseComponents[k] = PoseAt(_changed[k]);
        return null;
    }

    private void FinishPoseChanges(List<EcsComponentChange> list)
    {
        int count = _changed.Count;
        for (int k = 0; k < count; k++)
        {
            int i = _changed[k];
            var bound = _byCollider[_ids[i]];
            list.Add(new(bound.Entity, bound.Handle, EcsPhysicsSession.PoseComponentId, _poseComponents[k]));
            _poseComponents[k] = null!;
        }
        _changed.Clear();
    }

    private void BuildPoseSlice(int slice)
    {
        int count = _changed.Count, start = (int)((long)count * slice / _poseJobs), end = (int)((long)count * (slice + 1) / _poseJobs);
        for (int k = start; k < end; k++) _poseComponents[k] = PoseAt(_changed[k]);
    }

    private EcsComponent PoseAt(int i) => PoseComponent(_pos[i], _rot[i], _lin[i]);

    // The pose of dense body i, to remember when the tick is published.
    private void RememberPose(uint id, int i)
    {
        Span<long> raw = stackalloc long[10];
        WriteRaw(raw, _pos[i], _rot[i], _lin[i]);
        RememberRaw(id, raw);
    }

    private void RememberRaw(uint id, ReadOnlySpan<long> raw)
    {
        _cacheIds.Add(id);
        foreach (long v in raw) _cacheValues.Add(v);
    }

    // Publish: the remembered rows become the session's copy.
    private void CommitPoses()
    {
        for (int k = 0; k < _cacheIds.Count; k++)
        {
            uint id = _cacheIds[k];
            if (!_poseSlot.TryGetValue(id, out int row))
            {
                row = _poseFree.Count != 0 ? _poseFree.Pop() : _poseRows++;
                if (_poseRaw.Length < (row + 1) * 10) Array.Resize(ref _poseRaw, Math.Max((row + 1) * 10, _poseRaw.Length * 2));
                _poseSlot.Add(id, row);
            }
            for (int v = 0; v < 10; v++) _poseRaw[row * 10 + v] = _cacheValues[k * 10 + v];
        }
        _cacheIds.Clear(); _cacheValues.Clear();
    }

    private void FlushRemovals(SoftWorld physics)
    {
        if (_removeBatch.Count == 0) return;
        physics.RemoveBodies(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_removeBatch));
        _removeBatch.Clear();
    }

    // The ECS step's own differences plus the mirrored poses (written before the ECS step, so the step does not see
    // them as its changes), in the ECS order: entity id, then component id.
    private EcsStepChangesResult MergeChanges(EcsStepChangesResult step, List<EcsComponentChange> poses)
    {
        if (poses.Count == 0) return step;
        var destroyed = _mergeDestroyed;
        destroyed.Clear();
        foreach (var d in step.DestroyedEntities) destroyed.Add(d.EntityId);
        var all = _mergeAll;
        all.Clear();
        all.AddRange(step.ComponentChanges);
        foreach (var p in poses) if (!destroyed.Contains(p.EntityId)) all.Add(p);
        if (_schemaOrder.Count == 0)
        {
            var schemas = _ecs.Schemas;   // the schemas never change
            for (int i = 0; i < schemas.Length; i++) _schemaOrder[schemas[i].Id] = i;
        }
        _changeOrder ??= (a, b) => a.EntityId != b.EntityId ? a.EntityId.CompareTo(b.EntityId) : _schemaOrder[a.ComponentId].CompareTo(_schemaOrder[b.ComponentId]);
        all.Sort(_changeOrder);
        return step with { ComponentChanges = all.ToArray() };
    }

    private readonly HashSet<EntityId> _mergeDestroyed = [];
    private readonly List<EcsComponentChange> _mergeAll = [];
    private readonly Dictionary<ComponentId, int> _schemaOrder = [];
    private Comparison<EcsComponentChange>? _changeOrder;

    // ------------------------------------------------------------------ save

    /// <summary>Saves the accepted session (no queued commands): ECS save and SoftStep save.</summary>
    public byte[] Save()
    {
        Outside();
        if (_pending.Count != 0) throw new SoftPhysicsException("SOFT_SESSION_PENDING", "save between ticks with no queued commands (ClearPending or Step first).");
        byte[] ecs = _ecs.Save(), soft = _soft.Save();
        var bytes = new byte[8 + 32 + 4 + ecs.Length + 4 + soft.Length];
        Magic.CopyTo(bytes);
        SHA256.HashData(Encoding.UTF8.GetBytes(ContractId)).CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), ecs.Length);
        ecs.CopyTo(bytes, 44);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(44 + ecs.Length), soft.Length);
        soft.CopyTo(bytes, 48 + ecs.Length);
        return bytes;
    }

    /// <summary>Loads a session save (the ECS save includes its systems).</summary>
    public static SoftRigidSession Load(ReadOnlySpan<byte> data)
    {
        if (data.Length < 48 || !data[..8].SequenceEqual(Magic)) throw new SoftPhysicsException("SOFT_SESSION_SAVE_MAGIC", "not a SoftRigidSession save (expected SOFTSES1).");
        if (!data.Slice(8, 32).SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(ContractId))))
            throw new SoftPhysicsException("SOFT_SAVE_CONTRACT", $"the session save was written under another contract; this build reads '{ContractId}'.");
        int ecsLength = BinaryPrimitives.ReadInt32LittleEndian(data[40..]);
        if (ecsLength < 0 || 48L + ecsLength > data.Length) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", "the ECS part does not fit.");
        int softLength = BinaryPrimitives.ReadInt32LittleEndian(data[(44 + ecsLength)..]);
        if (softLength < 0 || 48L + ecsLength + softLength != data.Length) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", "the SoftStep part does not fit.");
        var ecs = EcsWorld.Load(data.Slice(44, ecsLength));
        var soft = SoftWorld.Load(data.Slice(48 + ecsLength, softLength));
        if (ecs.Tick != soft.Tick) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"ECS tick {ecs.Tick} and physics tick {soft.Tick} differ.");
        return new SoftRigidSession(ecs, soft);
    }

    // ------------------------------------------------------------------ helpers

    private void RebuildBindings()
    {
        _byCollider.Clear(); _colliderByHandle.Clear(); _colliderByEntity.Clear();
        foreach (var e in _ecs.Query(EcsPhysicsSession.BindingComponentId))
        {
            var binding = e.Components.First(c => c.ComponentId == EcsPhysicsSession.BindingComponentId);
            uint id = checked((uint)binding.Get(EcsPhysicsSession.ColliderIdField).Raw);
            if (!_soft.Contains(id) || _byCollider.ContainsKey(id))
                throw new SoftPhysicsException("SOFT_SESSION_BINDINGS", $"entity {e.Id} binds collider {id}, which has no body or another entity.");
            Bind(id, e.Handle, e.Id);
        }
        if (_byCollider.Count != _soft.BodyCount) throw new SoftPhysicsException("SOFT_SESSION_BINDINGS", $"{_byCollider.Count} body entities for {_soft.BodyCount} bodies.");
    }

    private void CopyDense(SoftWorld w)
    {
        int n = w.BodyCount;
        if (_pos.Length < n)
        {
            int c = Math.Max(n, _pos.Length * 2);
            _pos = new SoftVector3[c]; _lin = new SoftVector3[c]; _ang = new SoftVector3[c]; _rot = new SoftQuaternion[c]; _asleep = new byte[c];
        }
        if (_ids.Length < _pos.Length) _ids = new uint[_pos.Length];
        w.CopyBodyIds(_ids);
        w.CopyPoses(_pos, _rot);
        w.CopyVelocities(_lin, _ang);
        w.CopySleepFlags(_asleep);
    }

    // Handles of bound bodies are the accepted ones; a stale or unknown handle has no collider (and was rejected by the
    // ECS when queued).
    private uint? ColliderOfHandle(EcsEntityHandle handle) => _colliderByHandle.TryGetValue(handle, out uint collider) ? collider : null;

    // A body that exists now and is not queued for destruction (the velocity or impulse would apply after its removal).
    private void BodyOf(EcsEntityHandle handle)
    {
        if (ColliderOfHandle(handle) is null || _pending.Any(p => p.Kind == Kind.Destroy && p.Handle == handle)) throw NotBody(handle);
    }

    private static SoftPhysicsException NotBody(EcsEntityHandle h) =>
        new("SOFT_SESSION_NOT_BODY", $"entity handle {h.Index}/{h.Generation} has no SoftStep body.");

    private bool PendingDestroyOf(uint collider) =>
        _pending.Any(p => p.Kind == Kind.Destroy && ColliderOfHandle(p.Handle) == collider);

    private void Enqueue(Command[] commands)
    {
        if (_pending.Count + commands.Length > MaximumPendingCommands)
            throw new SoftPhysicsException("SOFT_SESSION_PENDING_COUNT", $"at most {MaximumPendingCommands} queued commands.");
        _pending.AddRange(commands);
    }

    private static EcsComponent Binding(uint id) => new(EcsPhysicsSession.BindingComponentId,
        [new(EcsPhysicsSession.ColliderIdField, EcsValue.FromInt64(id)), new(EcsPhysicsSession.ColliderKindField, EcsValue.FromInt64(1)),
         new(EcsPhysicsSession.KinematicField, EcsValue.FromBoolean(false))]);

    // The constructor copies the fields (sorted) into its own array, so the input array is a per-thread scratch.
    [ThreadStatic] private static EcsFieldValue[]? t_poseFields;

    private static EcsComponent PoseComponent(SoftVector3 p, SoftQuaternion q, SoftVector3 v)
    {
        var f = t_poseFields ??= new EcsFieldValue[10];
        f[0] = new(EcsPhysicsSession.PositionXField, EcsValue.FromInt64(Raw(p.X)));
        f[1] = new(EcsPhysicsSession.PositionYField, EcsValue.FromInt64(Raw(p.Y)));
        f[2] = new(EcsPhysicsSession.PositionZField, EcsValue.FromInt64(Raw(p.Z)));
        f[3] = new(EcsPhysicsSession.OrientationXField, EcsValue.FromInt64(Raw(q.X)));
        f[4] = new(EcsPhysicsSession.OrientationYField, EcsValue.FromInt64(Raw(q.Y)));
        f[5] = new(EcsPhysicsSession.OrientationZField, EcsValue.FromInt64(Raw(q.Z)));
        f[6] = new(EcsPhysicsSession.OrientationWField, EcsValue.FromInt64(Raw(q.W)));
        f[7] = new(EcsPhysicsSession.VelocityXField, EcsValue.FromInt64(Raw(v.X)));
        f[8] = new(EcsPhysicsSession.VelocityYField, EcsValue.FromInt64(Raw(v.Y)));
        f[9] = new(EcsPhysicsSession.VelocityZField, EcsValue.FromInt64(Raw(v.Z)));
        return new(EcsPhysicsSession.PoseComponentId, f);
    }

    // Field order of EcsPhysicsSession.PoseSchema: position xyz, orientation xyzw, velocity xyz.
    private static void WriteRaw(Span<long> values, SoftVector3 p, SoftQuaternion q, SoftVector3 v)
    {
        values[0] = Raw(p.X); values[1] = Raw(p.Y); values[2] = Raw(p.Z);
        values[3] = Raw(q.X); values[4] = Raw(q.Y); values[5] = Raw(q.Z); values[6] = Raw(q.W);
        values[7] = Raw(v.X); values[8] = Raw(v.Y); values[9] = Raw(v.Z);
    }

    /// <summary>float to Q32.32 raw: exact (a float times 2^32 is a double without rounding), truncated toward zero
    /// below 2^-32.</summary>
    private static long Raw(float x) => (long)((double)x * 4294967296.0);

    private static void Protect(ComponentId component)
    {
        if (component == EcsPhysicsSession.BindingComponentId || component == EcsPhysicsSession.PoseComponentId)
            throw new SoftPhysicsException("SOFT_SESSION_PROTECTED_COMPONENT", "the physics binding and pose components are written by the session only.");
    }

    private static void ProtectDefinition(EcsEntityDefinition entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        foreach (var c in entity.Components) Protect(c.ComponentId);
    }

    private static void CheckSystems(EcsWorld ecs)
    {
        foreach (var system in ecs.Systems)
        {
            foreach (var id in system.Writes) Protect(id);
            if (system.AllowsStructure) throw new SoftPhysicsException("SOFT_SESSION_SYSTEM_STRUCTURE", $"system '{system.Name}' changes structure; queue structural changes through the session.");
        }
    }

    private void Outside() { if (_busy) throw new SoftPhysicsException("SOFT_SESSION_REENTRANT", "the session is inside Step."); }
}
