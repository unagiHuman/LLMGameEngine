using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct RagdollEcsStepResult(DynamicsStepResult Dynamics, EcsStepResult Ecs);

/// <summary>
/// One shared ragdoll world and its fixed collider entities. Every successful Step advances
/// the numeric world once, mirrors all body poses, executes ECS systems, then publishes the
/// complete pair. Ragdoll presentation modes do not stop the shared numeric world.
/// </summary>
public sealed partial class RagdollEcsSession
{
    public const string ContractId = "ragdoll-sharedworld-fixedroots-protectedpose-batchmirror-ecs-jobs-one-tick-atomicpair-fullsave-v1";
    public const int MaximumSnapshotBytes = RagdollPoseBridge.MaximumSnapshotBytes + EcsWorld.MaximumSnapshotBytes + 16 * 1024;
    public static readonly ComponentId BoneBindingComponentId = ComponentId.Parse("79300000-0000-4000-8000-000000000001");
    public static readonly FieldId BoneIdField = Field(1), ParentBoneIdField = Field(2), InstanceIdField = Field(3),
        LocalPositionXField = Field(4), LocalPositionYField = Field(5), LocalPositionZField = Field(6),
        LocalOrientationXField = Field(7), LocalOrientationYField = Field(8), LocalOrientationZField = Field(9), LocalOrientationWField = Field(10);
    public static EcsComponentSchema BoneBindingSchema { get; } = new(BoneBindingComponentId, "ragdoll-bone-binding", 1,
        [new(BoneIdField, "boneId", EcsValueKind.Int64, EcsValue.FromInt64(1), 1, uint.MaxValue),
         new(ParentBoneIdField, "parentBoneId", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, uint.MaxValue),
         new(InstanceIdField, "instanceId", EcsValueKind.Int64, EcsValue.FromInt64(1), 1, uint.MaxValue),
         Raw(LocalPositionXField, "localPositionX", "m"), Raw(LocalPositionYField, "localPositionY", "m"), Raw(LocalPositionZField, "localPositionZ", "m"),
         Raw(LocalOrientationXField, "localOrientationX"), Raw(LocalOrientationYField, "localOrientationY"), Raw(LocalOrientationZField, "localOrientationZ"),
         Raw(LocalOrientationWField, "localOrientationW", initial: Fix64.Scale)]);
    private static readonly byte[] Fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + EcsWorld.ContractId + "|" + RagdollPoseBridge.SharedWorldContractId));
    private RagdollPoseBridge _bridge;
    private EcsWorld _world;
    private readonly PhysicsEntityBinding[] _roots;
    // This accepted pair has passed semantic and exact-size validation. Bytes
    // are materialized only on Save, never changed in place or exposed directly.
    private byte[]? _snapshot;
    private int _snapshotLength;
    private PairDefinitions? _pairDefinitions;
    private bool _busy;

    public RagdollPoseMode Mode { get { Outside(); return _bridge.Mode; } }
    public long Tick { get { Outside(); return _bridge.Tick; } }
    public long EcsTick { get { Outside(); return _world.Tick; } }
    public uint InstanceId { get { Outside(); return _bridge.InstanceId; } }
    public ulong SimulationGeneration { get { Outside(); return _bridge.SimulationGeneration; } }
    public Fix64 RecoveryWeight { get { Outside(); return _bridge.RecoveryWeight; } }
    public FixedBoneState[] WorldBoneStates { get { Outside(); return _bridge.WorldBoneStates; } }
    public RagdollBoneBinding[] BoneBindings { get { Outside(); return _bridge.BoneBindings; } }
    public FixedBoneLocalPose[] LocalBonePoses { get { Outside(); return _bridge.ReadLocalPoses(); } }
    public RigidSolverJobStatistics LastSolverJobStatistics { get { Outside(); return _bridge.LastSolverJobStatistics; } }
    public RigidDynamicsWorld Physics { get { Outside(); return _bridge.Physics; } }
    public RagdollPoseBridge Bridge { get { Outside(); return _bridge.Fork(); } }
    public EcsWorld World { get { Outside(); return _world.Fork(); } }
    public EcsEntityState[] Entities { get { Outside(); return _world.Entities; } }
    public EcsComponentSchema[] Schemas { get { Outside(); return _world.Schemas; } }
    public EcsSystemDefinition[] Systems { get { Outside(); return _world.Systems; } }
    public PhysicsEntityBinding[] PhysicsBindings { get { Outside(); return (PhysicsEntityBinding[])_roots.Clone(); } }
    public int PendingCount { get { Outside(); return _world.PendingCount; } }

    public RagdollEcsSession(RagdollPoseBridge sharedBridge, IEnumerable<PhysicsEntityBinding> roots,
        IEnumerable<EcsComponentSchema>? extraSchemas = null, IEnumerable<EcsSystemDefinition>? systems = null, ulong seed = 1)
    {
        ArgumentNullException.ThrowIfNull(sharedBridge); ArgumentNullException.ThrowIfNull(roots);
        _bridge = sharedBridge.Fork();
        _largeSharedWorldEnabled = _bridge.LargeSharedWorldEnabled; _scaleLimits = LimitsForBridge(_bridge);
        if (!_bridge.SharedWorldEnabled) throw new EcsException("RAGDOLL_ECS_SHARED_REQUIRED");
        if (_bridge.Tick != 0) throw new EcsException("RAGDOLL_ECS_INITIAL_TICK");
        _roots = roots.Take(_scaleLimits.Roots + 1).OrderBy(r => r.EntityId).ToArray();
        var physics = _bridge.PhysicsAcceptedForSession; ValidateRoots(_roots, physics, _scaleLimits.Roots);
        _world = new EcsWorld(new[] { EcsPhysicsSession.BindingSchema, EcsPhysicsSession.PoseSchema, BoneBindingSchema }.Concat(extraSchemas ?? []), systems, seed, _scaleLimits.EcsProfile);
        var bodies = physics.Bodies.ToDictionary(b => b.State.Definition.Id); var meshes = physics.Meshes.ToDictionary(m => m.Id);
        var bones = _bridge.BoneBindings.ToDictionary(b => b.BodyId);
        var entities = _largeSharedWorldEnabled ? new List<EcsEntityDefinition>(_roots.Length) : null;
        foreach (var root in _roots)
        {
            var components = new List<EcsComponent> { Binding(root.ColliderId, bodies, meshes) };
            if (Pose(root.ColliderId, bodies, meshes) is { } pose) components.Add(pose);
            if (bones.TryGetValue(root.ColliderId, out var bone)) components.Add(BoneBinding(bone, _bridge.InstanceId));
            if (entities is not null) entities.Add(new(root.EntityId, Name(root.ColliderId), components));
            else _world.Create(new(root.EntityId, Name(root.ColliderId), components));
        }
        if (entities is not null) _ = _world.CreateEntities(entities);
        ValidatePair(_bridge, _world); _snapshot = Encode(_bridge, _world); _snapshotLength = _snapshot.Length;
        _pairDefinitions = PrepareDefinitions(_bridge);
    }
    private RagdollEcsSession(RagdollPoseBridge bridge, EcsWorld world, PhysicsEntityBinding[] roots, byte[]? snapshot, PairDefinitions? definitions = null, int snapshotLength = 0)
    {
        _bridge = bridge; _world = world; _roots = roots; _snapshot = snapshot; _pairDefinitions = definitions; _snapshotLength = snapshotLength;
        _largeSharedWorldEnabled = bridge.LargeSharedWorldEnabled; _scaleLimits = LimitsForBridge(bridge);
    }

    /// <summary>Independent accepted numeric/ECS authority, allocator, RNG, FIFO and presentation state.</summary>
    public RagdollEcsSession Fork()
    { Outside(); return new(_bridge.Fork(), _world.Fork(), _roots, _snapshot, _pairDefinitions, _snapshotLength); }
    public EcsEntityState Get(EntityId id) { Outside(); return _world.Get(id); }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); return _world.Get(handle); }
    public bool TryGetHandle(EntityId id, out EcsEntityHandle handle) { Outside(); return _world.TryGetHandle(id, out handle); }
    public EcsComponent GetComponent(EntityId id, ComponentId component) { Outside(); return _world.GetComponent(id, component); }
    public EcsEntityState[] Query(params ComponentId[] components) { Outside(); return _world.Query(components); }
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component)
    { ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); EditWorld(w => w.QueueAdd(handle, component)); }
    public void QueueSet(EcsEntityHandle handle, EcsComponent component)
    { ArgumentNullException.ThrowIfNull(component); Protect(component.ComponentId); EditWorld(w => w.QueueSet(handle, component)); }
    public void QueueRemove(EcsEntityHandle handle, ComponentId component)
    { Protect(component); EditWorld(w => w.QueueRemove(handle, component)); }
    public void ClearPending() => EditWorld(w => w.ClearPending());

    public void SetAnimation(IEnumerable<FixedBoneState> states) => EditBridge(b => b.SetAnimation(states));
    public void EnterPhysics(IEnumerable<FixedBoneState> states) => EditBridge(b => b.EnterPhysics(states));
    public void BeginRecovery() => EditBridge(b => b.BeginRecovery());
    public FixedBoneState[] BlendRecovery(IEnumerable<FixedBoneState> target, Fix64 alpha)
    {
        FixedBoneState[] output = []; EditBridge(b => output = b.BlendRecovery(target, alpha)); return output;
    }
    public void FinishRecovery() => EditBridge(b => b.FinishRecovery());

    public RagdollEcsStepResult Step(IEnumerable<BodyWrench>? wrenches = null, IEnumerable<BodyImpulse>? impulses = null,
        IEnumerable<EcsSystemInvocation>? systems = null) => StepCore(null, wrenches, impulses, systems);
    public RagdollEcsStepResult StepJobs(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null, IEnumerable<EcsSystemInvocation>? systems = null)
    { ArgumentNullException.ThrowIfNull(scheduler); return StepCore(scheduler, wrenches, impulses, systems); }
    private RagdollEcsStepResult StepCore(JobScheduler? scheduler, IEnumerable<BodyWrench>? wrenches,
        IEnumerable<BodyImpulse>? impulses, IEnumerable<EcsSystemInvocation>? systems)
    {
        Outside(); _busy = true;
        try
        {
            var bridge = _bridge.Fork();
            var dynamics = bridge.StepSharedOwnedCandidate(scheduler, wrenches, impulses);
            var prepared = PreparePoses(bridge);
            var candidate = _world.ForkStepWithAcceptedUpdates(MirrorUpdates(prepared, _world), systems, scheduler);
            var world = candidate.World; var ecs = candidate.Step;
            // The result has not escaped to callers. Reuse its complete current
            // entity snapshot only for this immediate private pair validation.
            ValidatePair(bridge, world, prepared, ecs.Entities);
            int snapshotLength = DeferredSnapshotLength(bridge, world);
            var result = new RagdollEcsStepResult(dynamics, ecs); _bridge = bridge; _world = world;
            _snapshot = null; _snapshotLength = snapshotLength; return result;
        }
        finally { _busy = false; }
    }
    private void EditBridge(Action<RagdollPoseBridge> edit)
    {
        Outside(); _busy = true;
        try
        {
            var bridge = _bridge.Fork(); var world = _world.Fork(); edit(bridge); var prepared = Mirror(bridge, world);
            ValidatePair(bridge, world, prepared); var snapshot = Encode(bridge, world); _bridge = bridge; _world = world; _snapshot = snapshot; _snapshotLength = snapshot.Length;
        }
        finally { _busy = false; }
    }
    private void EditWorld(Action<EcsWorld> edit)
    {
        Outside(); _busy = true;
        try
        {
            var world = _world.Fork(); edit(world); ValidatePair(_bridge, world); var snapshot = Encode(_bridge, world); _world = world; _snapshot = snapshot; _snapshotLength = snapshot.Length;
        }
        finally { _busy = false; }
    }
    private PairPoses Mirror(RagdollPoseBridge bridge, EcsWorld world)
    {
        var prepared = PreparePoses(bridge);
        world.SetComponents(MirrorUpdates(prepared, world));
        return prepared;
    }
    private EcsComponentUpdate[] MirrorUpdates(PairPoses prepared, EcsWorld world)
    {
        var updates = new List<EcsComponentUpdate>(_roots.Length);
        for (int i = 0; i < _roots.Length; i++)
            if (prepared.Poses[i] is { } pose)
            {
                if (!world.TryGetHandle(_roots[i].EntityId, out var handle)) throw new EcsException("ECS_ENTITY_UNKNOWN");
                updates.Add(new(handle, pose));
            }
        return updates.ToArray();
    }
    private static string Name(uint collider) => "ragdoll-shared/" + collider.ToString(CultureInfo.InvariantCulture);
    private static void Protect(ComponentId component)
    {
        if (component == EcsPhysicsSession.BindingComponentId || component == EcsPhysicsSession.PoseComponentId || component == BoneBindingComponentId)
            throw new EcsException("RAGDOLL_ECS_PROTECTED_COMPONENT");
    }
    private void Outside() { if (_busy) throw new EcsException("RAGDOLL_ECS_REENTRANT"); }
    private static void ValidateRoots(PhysicsEntityBinding[] roots, RigidDynamicsWorld physics, int rootCapacity = EcsWorld.MaximumEntities)
    {
        var bodies = physics.AcceptedRagdollBodies; var planes = physics.AcceptedRagdollPlanes; var meshes = physics.Meshes;
        var ids = new uint[bodies.Length + planes.Length + meshes.Length]; int next = 0;
        foreach (var body in bodies) ids[next++] = body.State.Definition.Id;
        foreach (var plane in planes) ids[next++] = plane.Id;
        foreach (var mesh in meshes) ids[next++] = mesh.Id;
        Array.Sort(ids);
        if (roots.Length < 1 || roots.Length > rootCapacity || roots.Length != ids.Length || roots.Any(r => !r.EntityId.IsValid)
            || roots.Select(r => r.EntityId).Distinct().Count() != roots.Length || !roots.Select(r => r.ColliderId).Order().SequenceEqual(ids)
            || !roots.Select(r => r.EntityId).SequenceEqual(roots.Select(r => r.EntityId).Order())) throw new EcsException("RAGDOLL_ECS_ROOTS");
    }
    private void ValidatePair(RagdollPoseBridge bridge, EcsWorld world, PairPoses? supplied = null,EcsEntityState[]? suppliedEntities = null)
    {
        if (!bridge.SharedWorldEnabled) throw new EcsException("RAGDOLL_ECS_SHARED_REQUIRED");
        ValidateLargePairProfile(bridge, world);
        if (world.Tick != bridge.Tick) throw new EcsException("RAGDOLL_ECS_TICK");
        // Only accepted private forks carry this receipt. Registry/mapping/root
        // definitions are immutable; every external Load starts without it.
        var definitions = _pairDefinitions;
        if (definitions is null && (!world.Schemas.Any(s => EcsPhysicsSession.BindingSchema.Equals(s)) || !world.Schemas.Any(s => EcsPhysicsSession.PoseSchema.Equals(s))
            || !world.Schemas.Any(s => BoneBindingSchema.Equals(s)))) throw new EcsException("RAGDOLL_ECS_SCHEMA");
        if (definitions is null)
            foreach (var system in world.Systems)
            { foreach (var component in system.Writes) Protect(component); if (system.AllowsStructure) throw new EcsException("RAGDOLL_ECS_SYSTEM_STRUCTURE"); }
        foreach (var command in world.PendingCommands)
        {
            if (command.Kind is EcsCommandKind.Create or EcsCommandKind.Destroy) throw new EcsException("RAGDOLL_ECS_PENDING_STRUCTURE");
            _ = world.Get(command.Handle); // Full slot/generation, including externally decoded FIFO.
            if (command.Component is { } component) Protect(component.ComponentId);
            if (command.Kind == EcsCommandKind.Remove) Protect(command.ComponentId);
        }
        var physics = bridge.PhysicsAcceptedForSession;
        if (definitions is null) ValidateRoots(_roots, physics, _scaleLimits.Roots);
        definitions ??= PrepareDefinitions(bridge);
        var prepared = supplied is not null && supplied.Matches(physics) ? supplied : PreparePoses(bridge);
        var entities = (suppliedEntities ?? world.Entities).ToDictionary(e => e.Id);
        if (entities.Count != _roots.Length) throw new EcsException("RAGDOLL_ECS_TOPOLOGY");
        for (int i = 0; i < _roots.Length; i++)
        {
            var root = _roots[i];
            if (!entities.TryGetValue(root.EntityId, out var entity) || entity.Name != definitions.Names[i]) throw new EcsException("RAGDOLL_ECS_ENTITY");
            var binding = entity.Components.SingleOrDefault(c => c.ComponentId == EcsPhysicsSession.BindingComponentId);
            if (!definitions.Bindings[i].Equals(binding)) throw new EcsException("RAGDOLL_ECS_BINDING");
            var expected = prepared.Poses[i]; var actual = entity.Components.SingleOrDefault(c => c.ComponentId == EcsPhysicsSession.PoseComponentId);
            if (expected is null ? actual is not null : !expected.Equals(actual)) throw new EcsException("RAGDOLL_ECS_POSE");
            var bone = entity.Components.SingleOrDefault(c => c.ComponentId == BoneBindingComponentId);
            var expectedBone = definitions.Bones[i];
            if (expectedBone is null ? bone is not null : !expectedBone.Equals(bone)) throw new EcsException("RAGDOLL_ECS_BONE_BINDING");
        }
    }
    private static FieldId Field(int id) => FieldId.Parse("79400000-0000-4000-8000-" + id.ToString("x12", CultureInfo.InvariantCulture));
    private static EcsFieldSchema Raw(FieldId field, string name, string unit = "none", long initial = 0)
        => new(field, name, EcsValueKind.Int64, EcsValue.FromInt64(initial), Unit: unit);
    private static EcsComponent BoneBinding(RagdollBoneBinding binding, uint instance)
    {
        var pose = binding.BodyLocalBonePose;
        return new(BoneBindingComponentId,
            [new(BoneIdField, EcsValue.FromInt64(binding.BoneId)), new(ParentBoneIdField, EcsValue.FromInt64(binding.ParentBoneId)), new(InstanceIdField, EcsValue.FromInt64(instance)),
             new(LocalPositionXField, EcsValue.FromInt64(pose.Position.XRaw)), new(LocalPositionYField, EcsValue.FromInt64(pose.Position.YRaw)), new(LocalPositionZField, EcsValue.FromInt64(pose.Position.ZRaw)),
             new(LocalOrientationXField, EcsValue.FromInt64(pose.Orientation.XRaw)), new(LocalOrientationYField, EcsValue.FromInt64(pose.Orientation.YRaw)), new(LocalOrientationZField, EcsValue.FromInt64(pose.Orientation.ZRaw)), new(LocalOrientationWField, EcsValue.FromInt64(pose.Orientation.WRaw))]);
    }
    private static EcsComponent Binding(uint id, Dictionary<uint, ContactBody> bodies, Dictionary<uint, RigidStaticMeshCollider> meshes)
    {
        bool body = bodies.TryGetValue(id, out var value); long kind = body ? 1 : meshes.ContainsKey(id) ? 3 : 2;
        return new(EcsPhysicsSession.BindingComponentId,
            [new(EcsPhysicsSession.ColliderIdField, EcsValue.FromInt64(id)), new(EcsPhysicsSession.ColliderKindField, EcsValue.FromInt64(kind)),
             new(EcsPhysicsSession.KinematicField, EcsValue.FromBoolean(body && value.IsKinematic))]);
    }
    private static EcsComponent? Pose(uint id, Dictionary<uint, ContactBody> bodies, Dictionary<uint, RigidStaticMeshCollider> meshes)
    {
        PhysicsVector3 position, velocity; PhysicsQuaternion orientation;
        if (bodies.TryGetValue(id, out var body)) { position = body.State.Position; velocity = body.State.Velocity; orientation = body.State.Orientation; }
        else if (meshes.TryGetValue(id, out var mesh)) { position = mesh.Position; velocity = default; orientation = PhysicsQuaternion.Identity; }
        else return null;
        return new(EcsPhysicsSession.PoseComponentId,
            [new(EcsPhysicsSession.PositionXField, EcsValue.FromInt64(position.XRaw)), new(EcsPhysicsSession.PositionYField, EcsValue.FromInt64(position.YRaw)), new(EcsPhysicsSession.PositionZField, EcsValue.FromInt64(position.ZRaw)),
             new(EcsPhysicsSession.OrientationXField, EcsValue.FromInt64(orientation.XRaw)), new(EcsPhysicsSession.OrientationYField, EcsValue.FromInt64(orientation.YRaw)), new(EcsPhysicsSession.OrientationZField, EcsValue.FromInt64(orientation.ZRaw)),
             new(EcsPhysicsSession.OrientationWField, EcsValue.FromInt64(orientation.WRaw)), new(EcsPhysicsSession.VelocityXField, EcsValue.FromInt64(velocity.XRaw)), new(EcsPhysicsSession.VelocityYField, EcsValue.FromInt64(velocity.YRaw)), new(EcsPhysicsSession.VelocityZField, EcsValue.FromInt64(velocity.ZRaw))]);
    }

    /// <summary>Independent bytes of the fully validated accepted pair; external Load still performs every check.</summary>
    public byte[] Save()
    {
        Outside();
        if (_snapshot is null)
        {
            var snapshot = Encode(_bridge, _world);
            if (snapshot.Length != _snapshotLength) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
            _snapshot = snapshot;
        }
        return (byte[])_snapshot.Clone();
    }
    private int DeferredSnapshotLength(RagdollPoseBridge bridge, EcsWorld world)
    {
        int ragdollLength = bridge.ValidateDeferredSnapshotLength();
        int ecsLength = world.SnapshotLengthAcceptedForOwner();
        if (_largeSharedWorldEnabled && (ragdollLength > _scaleLimits.BridgeBytes || ecsLength > _scaleLimits.EcsBytes))
            throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        long length = checked(88L + (_largeSharedWorldEnabled ? LargeSnapshotHeaderBytes : 0) + 40L * _roots.Length + ragdollLength + ecsLength);
        if (length > _scaleLimits.SnapshotBytes) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        return checked((int)length);
    }
    private byte[] Encode(RagdollPoseBridge bridge, EcsWorld world)
    {
        ValidateLargePairProfile(bridge, world);
        byte[] ragdoll = bridge.Save(); var ecs = world.SaveAcceptedForOwner();
        if (_largeSharedWorldEnabled && (ragdoll.Length > _scaleLimits.BridgeBytes || ecs.Length > _scaleLimits.EcsBytes))
            throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(_largeSharedWorldEnabled ? "RAGECS37"u8 : "RAGECS01"u8); writer.Write(_largeSharedWorldEnabled ? 37u : 1u);
        writer.Write(_largeSharedWorldEnabled ? LargeFingerprint(_scaleLimits) : Fingerprint);
        if (_largeSharedWorldEnabled) WriteLargeHeader(writer, _scaleLimits);
        writer.Write(_roots.Length); writer.Write(ragdoll.Length); writer.Write(ecs.Length);
        foreach (var root in _roots) { writer.Write(Encoding.ASCII.GetBytes(root.EntityId.ToString())); writer.Write(root.ColliderId); }
        writer.Write(ragdoll); writer.Write(ecs); writer.Flush(); byte[] payload = stream.ToArray();
        if ((long)payload.Length + 32 > _scaleLimits.SnapshotBytes) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static RagdollEcsSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static RagdollEcsSession Load(ReadOnlySpan<byte> bytes)
    {
        bool large = bytes.Length >= 8 && bytes[..8].SequenceEqual("RAGECS37"u8);
        if (bytes.Length < 128 + (large ? LargeSnapshotHeaderBytes : 0)
            || bytes.Length > (large ? MaximumLargeSnapshotBytes : MaximumSnapshotBytes)) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_HASH");
        if (large) return LoadLarge(bytes);
        if (!bytes[..8].SequenceEqual("RAGECS01"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 1 || !bytes.Slice(12, 32).SequenceEqual(Fingerprint))
            throw new EcsException("RAGDOLL_ECS_SNAPSHOT_FORMAT");
        int roots = ReadCount(bytes[44..], EcsWorld.MaximumEntities), ragdollLength = ReadCount(bytes[48..], RagdollPoseBridge.MaximumSnapshotBytes),
            ecsLength = ReadCount(bytes[52..], EcsWorld.MaximumSnapshotBytes);
        if (roots == 0 || (long)56 + roots * 40 + ragdollLength + ecsLength + 32 != bytes.Length) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_SIZE");
        var bindings = new PhysicsEntityBinding[roots]; int offset = 56;
        for (int i = 0; i < bindings.Length; i++, offset += 40)
        {
            string id = Encoding.ASCII.GetString(bytes.Slice(offset, 36));
            if (!EntityId.TryParse(id, out var entity)) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_ENTITY");
            bindings[i] = new(entity, BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 36, 4)));
        }
        var bridge = RagdollPoseBridge.Load(bytes.Slice(offset, ragdollLength)); offset += ragdollLength;
        var world = EcsWorld.Load(bytes.Slice(offset, ecsLength)); var session = new RagdollEcsSession(bridge, world, bindings, []);
        session.ValidatePair(bridge, world);
        var snapshot = session.Encode(bridge, world);
        if (!snapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_CANONICAL");
        session._snapshot = snapshot; session._snapshotLength = snapshot.Length; session._pairDefinitions = session.PrepareDefinitions(bridge);
        return session;
    }
    private static int ReadCount(ReadOnlySpan<byte> bytes, int maximum)
    { uint value = BinaryPrimitives.ReadUInt32LittleEndian(bytes); if (value > maximum) throw new EcsException("RAGDOLL_ECS_SNAPSHOT_COUNT"); return (int)value; }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = Load(bytes);
            if (_largeSharedWorldEnabled != candidate._largeSharedWorldEnabled
                || _largeSharedWorldEnabled && _scaleLimits.PhysicsProfile != candidate._scaleLimits.PhysicsProfile)
                throw new EcsException("RAGDOLL_ECS_RESTORE_PROFILE");
            if (!_roots.SequenceEqual(candidate._roots)) throw new EcsException("RAGDOLL_ECS_RESTORE_ROOTS");
            var bridge = _bridge.Fork(); var world = _world.Fork(); bridge.Restore(candidate._bridge.Save()); world.Restore(candidate._world.Save());
            ValidatePair(bridge, world); var snapshot = Encode(bridge, world); _bridge = bridge; _world = world; _snapshot = snapshot; _snapshotLength = snapshot.Length;
        }
        finally { _busy = false; }
    }
}
