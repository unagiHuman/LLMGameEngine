using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

/// <summary>Derived deletion observation; the handle names that deleted ECS lifetime, not a current live body.</summary>
public readonly record struct BodyDeletionObservation(EntityId Entity, EcsEntityHandle Handle,
    uint ColliderId, RigidGeometryKind ShapeKind);

/// <summary>Derived deletion of one complete Joint lifetime, including its exact endpoint ownership.</summary>
public readonly record struct JointDeletionObservation(MutableJointBinding Binding)
{
    public MutableJointHandle Handle => Binding.Handle;
}

/// <summary>
/// Owns general mutable physics and game-authored primitive ECS schemas. External Load replays
/// all accepted commands; Fork copies already accepted owned state without repeating that replay.
/// </summary>
public sealed partial class PhysicsMutableGame : IDevelopmentGameFork
{
    public const string LegacyProfileId = "physics-mutable-ecs-v1";
    public const string LegacyContractId = "mutable-body64-fifo64-userpending63-game-tape-score-ledger-fullsave-v1";
    public const string ProfileId = "physics-mutable-ecs-joints-v2";
    public const string ContractId = "mutable-body64-primitiveccd3-joint64-fifo64-lifetime-userpending63-game-tape-score-ledger-fullsave-v2";
    public const string AuthoringProfileId = "physics-mutable-ecs-authoring-v3";
    public const string AuthoringContractId = "mutable-body64-primitivecas-terrain96-ownedmesh2chunk-joint64-fullhandle-userpending63-game-tape-score-ledger-fullsave-v3";
    public const int MaximumTicks = 4096, MaximumCommands = 8192, MaximumSaveBytes = DevelopmentFormat.MaximumGameBytes;
    /// <summary>One of the Session's 64 FIFO slots is reserved for the next Step's Score update.</summary>
    public const int MaxUserPending = MutableRigidSession.MaximumPendingCommands - 1;
    public static readonly ComponentId ScoreId = ComponentId.Parse("77000000-0000-4000-8000-000000000001");
    public static readonly ComponentId LabelId = ComponentId.Parse("77000000-0000-4000-8000-000000000002");
    public static readonly FieldId ValueId = FieldId.Parse("77100000-0000-4000-8000-000000000001");
    public static readonly FieldId NameId = FieldId.Parse("77100000-0000-4000-8000-000000000002");
    public static readonly FieldId EnabledId = FieldId.Parse("77100000-0000-4000-8000-000000000003");
    public static readonly FieldId RandomId = FieldId.Parse("77100000-0000-4000-8000-000000000004");
    // Inspect-only identifiers; they are deliberately absent from the authoritative ECS registry.
    public static readonly ComponentId JointInspectComponentId = ComponentId.Parse("77000000-0000-4000-8000-000000000003");
    public static readonly FieldId JointBindingsFieldId = FieldId.Parse("77100000-0000-4000-8000-000000000005");
    public static EcsComponentSchema[] GameSchemas =>
    [
        new(ScoreId, "MutableScore", 1,
            [new(ValueId, "value", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 100000),
             new(RandomId, "lastRandom", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, uint.MaxValue)]),
        new(LabelId, "MutableLabel", 1,
            [new(NameId, "name", EcsValueKind.String, EcsValue.FromString("body"), MaximumLength: 128),
             new(EnabledId, "enabled", EcsValueKind.Boolean, EcsValue.FromBoolean(true))])
    ];

    private MutableRigidSession session;
    private readonly byte[] initial;
    private readonly bool jointTopology;
    private readonly PhysicsMutableProfile profile;
    private List<Applied> tape = [];
    private Dictionary<(EntityId, ComponentId), EcsComponent?> effective = [];
    private List<BodyDeletionObservation> pendingBodyDeletions = [], committedBodyDeletions = [];
    private List<JointDeletionObservation> pendingJointDeletions = [], committedJointDeletions = [];
    private MutableRigidStepResult? last;
    private bool busy;
    private sealed record Applied(long Sequence, long TickBefore, DevelopmentCommand Command, long LogicBefore, long LogicAfter);

    public PhysicsMutableGame(bool jointTopology = true)
        : this(jointTopology ? PhysicsMutableProfile.Joints : PhysicsMutableProfile.LegacyBodies) { }

    public PhysicsMutableGame(PhysicsMutableProfile profile)
    {
        if (profile is not (PhysicsMutableProfile.LegacyBodies or PhysicsMutableProfile.Joints or PhysicsMutableProfile.Authoring))
            throw new DevelopmentException("MUTABLE_GAME_PROFILE");
        this.profile = profile; jointTopology = profile != PhysicsMutableProfile.LegacyBodies;
        session = MutableScene.CreateSession(profile);
        QueueComponent(MutableScene.FloorEntity, MakeScore(0, 0), add: true);
        QueueComponent(MutableScene.ActorEntity, MakeLabel("Sphere"), add: true);
        initial = session.Save();
        Validate();
    }

    private PhysicsMutableGame(MutableRigidSession session, byte[] initial, List<Applied> tape,
        Dictionary<(EntityId, ComponentId), EcsComponent?> effective, PhysicsMutableProfile profile)
    { this.session = session; this.initial = initial; this.tape = tape; this.effective = effective;
        this.profile = profile; jointTopology = profile != PhysicsMutableProfile.LegacyBodies; Validate(); }

    public string Profile => AuthoringEditingEnabled ? AuthoringProfileId : jointTopology ? ProfileId : LegacyProfileId;
    public string Contract => AuthoringEditingEnabled ? AuthoringContractId : jointTopology ? ContractId : LegacyContractId;
    public PhysicsMutableProfile SelectedProfile => profile;
    public bool AuthoringEditingEnabled => profile == PhysicsMutableProfile.Authoring;
    public bool JointEditingEnabled => jointTopology;
    public int TickHz => 64;
    public long Tick => session.Tick;
    public long Score => EffectiveComponent(MutableScene.FloorEntity, ScoreId).Get(ValueId).Raw;
    public int TapeCount => tape.Count;
    public int PendingCount => session.PendingCount;
    public byte[] StateBytes => session.Save();
    public MutableRigidSession Session => MutableRigidSession.Load(session.Save());
    public MutableRigidStepResult? LastStep => last is { } value ? CloneResult(value) : null;
    /// <summary>Derived from accepted commands, including currently queued deletions. Returned storage is owned.</summary>
    public BodyDeletionObservation[] PendingBodyDeletions => pendingBodyDeletions.ToArray();
    /// <summary>Derived deletion history since the last Reset. These handles may already have been reused.</summary>
    public BodyDeletionObservation[] CommittedBodyDeletions => committedBodyDeletions.ToArray();
    public MutableJointBinding[] JointBindings => jointTopology ? session.JointBindings.ToArray() : [];
    public JointDeletionObservation[] PendingJointDeletions => pendingJointDeletions.ToArray();
    public JointDeletionObservation[] CommittedJointDeletions => committedJointDeletions.ToArray();

    /// <summary>Convenient current-lifetime input. Full joint-spawn commands carry explicit endpoint handles.</summary>
    public DevelopmentCommand JointPresetCommand(uint id, JointKind kind, EntityId entityA, EntityId entityB)
    {
        RequireJointProfile();
        uint bodyA = session.GetColliderId(entityA), bodyB = session.GetColliderId(entityB);
        var physics = session.Physics;
        var a = physics.Bodies.Single(b => b.State.Definition.Id == bodyA);
        var b = physics.Bodies.Single(b => b.State.Definition.Id == bodyB);
        var anchorA = a.State.Orientation.Conjugate().Rotate(b.State.Position - a.State.Position);
        PhysicsVector3 axisA = default, axisB = default, referenceA = default, referenceB = default;
        if (kind == JointKind.Hinge)
        {
            var axis = new PhysicsVector3(0, 0, MutableScene.S); var reference = new PhysicsVector3(MutableScene.S, 0, 0);
            axisA = a.State.Orientation.Conjugate().Rotate(axis); axisB = b.State.Orientation.Conjugate().Rotate(axis);
            referenceA = a.State.Orientation.Conjugate().Rotate(reference); referenceB = b.State.Orientation.Conjugate().Rotate(reference);
        }
        else if (kind != JointKind.BallSocket) throw new DevelopmentException("MUTABLE_GAME_JOINT_KIND");
        return CreateJointCommand(new(id, kind, bodyA, bodyB, anchorA, default, axisA, axisB, referenceA, referenceB), entityA, entityB);
    }

    /// <summary>Encode all Joint definition fields and both exact endpoint Entity handles within the 32-argument wire limit.</summary>
    public DevelopmentCommand CreateJointCommand(JointDefinition definition, EntityId entityA, EntityId entityB)
    {
        RequireJointProfile(); var a = Handle(entityA); var b = Handle(entityB);
        if (session.GetColliderId(entityA) != definition.BodyA || session.GetColliderId(entityB) != definition.BodyB)
            throw new DevelopmentException("MUTABLE_GAME_JOINT_ENDPOINT");
        string[] vector(PhysicsVector3 v) => [CanonicalRaw(v.XRaw), CanonicalRaw(v.YRaw), CanonicalRaw(v.ZRaw)];
        return new("joint-spawn",
            [CanonicalRaw(definition.Id), definition.Kind.ToString(), entityA.ToString(), CanonicalRaw(a.Index), CanonicalRaw(a.Generation),
             entityB.ToString(), CanonicalRaw(b.Index), CanonicalRaw(b.Generation),
             .. vector(definition.LocalAnchorA), .. vector(definition.LocalAnchorB), .. vector(definition.LocalAxisA), .. vector(definition.LocalAxisB),
             .. vector(definition.LocalReferenceA), .. vector(definition.LocalReferenceB),
             CanonicalRaw(definition.LowerAngleRaw), CanonicalRaw(definition.UpperAngleRaw), CanonicalRaw(definition.MotorSpeedRaw),
             CanonicalRaw(definition.MaximumMotorTorqueRaw), definition.LimitEnabled ? "true" : "false", definition.MotorEnabled ? "true" : "false"]);
    }

    public IDevelopmentGame Fork()
    {
        var fork = new PhysicsMutableGame(MutableRigidSession.Load(session.Save()), initial.ToArray(),
            tape.Select(CloneApplied).ToList(), effective.ToDictionary(p => p.Key, p => p.Value), profile);
        fork.last = last is { } accepted ? CloneResult(accepted) : null;
        fork.pendingBodyDeletions = pendingBodyDeletions.ToList();
        fork.committedBodyDeletions = committedBodyDeletions.ToList();
        fork.pendingJointDeletions = pendingJointDeletions.ToList();
        fork.committedJointDeletions = committedJointDeletions.ToList();
        fork.CopyAuthoringObservationsFrom(this);
        return fork;
    }

    public void Execute(DevelopmentCommand command, Func<long, long, long> logic)
    {
        if (busy) throw new DevelopmentException("MUTABLE_GAME_REENTRANT");
        ArgumentNullException.ThrowIfNull(logic);
        DevelopmentFormat.ValidateCommand(command);
        if (tape.Count >= MaximumCommands) throw new DevelopmentException("MUTABLE_GAME_COMMAND_LIMIT");
        busy = true;
        try
        {
            var candidate = (PhysicsMutableGame)Fork();
            long tick = candidate.Tick;
            var appliedCommand = candidate.ExpandAuthoringCommand(CloneCommand(command));
            DevelopmentFormat.ValidateCommand(appliedCommand);
            var result = candidate.Apply(appliedCommand, logic);
            candidate.tape.Add(new(candidate.tape.Count + 1L, tick, CloneCommand(appliedCommand), result.Before, result.After));
            _ = candidate.Save();
            session = candidate.session; tape = candidate.tape; effective = candidate.effective; last = candidate.last;
            pendingBodyDeletions = candidate.pendingBodyDeletions; committedBodyDeletions = candidate.committedBodyDeletions;
            pendingJointDeletions = candidate.pendingJointDeletions; committedJointDeletions = candidate.committedJointDeletions;
            CopyAuthoringObservationsFrom(candidate);
        }
        finally { busy = false; }
    }

    private (long Before, long After) Apply(DevelopmentCommand command, Func<long, long, long> logic)
    {
        var a = command.Arguments;
        long before = 0, after = 0;
        switch (command.Action)
        {
            case "step":
                Count(a, 0);
                if (Tick >= MaximumTicks) throw new DevelopmentException("MUTABLE_GAME_TICK_LIMIT");
                var score = EffectiveComponent(MutableScene.FloorEntity, ScoreId);
                before = score.Get(ValueId).Raw; after = logic(before, 1);
                QueueComponent(MutableScene.FloorEntity, MakeScore(after, score.Get(RandomId).Raw));
                last = CloneResult(session.Step()); effective.Clear();
                committedBodyDeletions.AddRange(pendingBodyDeletions); pendingBodyDeletions.Clear();
                committedJointDeletions.AddRange(pendingJointDeletions); pendingJointDeletions.Clear();
                CommitAuthoringObservations();
                break;
            case "joint-spawn":
            case "joint-create":
                RequireJointProfile(); Count(a, 32);
                var entityA = Entity(a[2]); var entityB = Entity(a[5]);
                var handleA = CheckedHandle(entityA, Index(a[3]), UInt(a[4]));
                var handleB = CheckedHandle(entityB, Index(a[6]), UInt(a[7]));
                var definition = new JointDefinition(UInt(a[0]), JointType(a[1]), session.GetColliderId(entityA), session.GetColliderId(entityB),
                    RawVector(a, 8), RawVector(a, 11), RawVector(a, 14), RawVector(a, 17), RawVector(a, 20), RawVector(a, 23),
                    Raw(a[26]), Raw(a[27]), Raw(a[28]), Raw(a[29]), Bool(a[30]), Bool(a[31]));
                session.QueueCreateJoint(definition, handleA, handleB); last = null;
                break;
            case "joint-preset":
                RequireJointProfile(); Count(a, 4);
                _ = Apply(JointPresetCommand(UInt(a[0]), JointType(a[1]), Entity(a[2]), Entity(a[3])), logic);
                break;
            case "joint-destroy":
                RequireJointProfile(); Count(a, 2); var jointHandle = new MutableJointHandle(UInt(a[0]), ULong(a[1]));
                var binding = JointBindings.SingleOrDefault(b => b.Handle == jointHandle);
                session.QueueDestroyJoint(jointHandle);
                if (binding.Handle != jointHandle) throw new DevelopmentException("MUTABLE_GAME_JOINT_BINDING");
                pendingJointDeletions.Add(new(binding)); last = null;
                break;
            case "body-spawn":
                Count(a, 6);
                var bodyEntity = Entity(a[0]); uint colliderId = UInt(a[1]);
                var body = MutableScene.CreateDynamicBody(colliderId, a[2], new(Raw(a[3]), Raw(a[4]), Raw(a[5])));
                if (MutableScene.IsPinned(bodyEntity)) throw new DevelopmentException("MUTABLE_GAME_PINNED_ENTITY");
                session.QueueCreateBody(new(bodyEntity, a[2] + "/" + colliderId.ToString(CultureInfo.InvariantCulture), [MakeLabel(a[2])]),
                    new(body, Continuous: jointTopology || (a[2] is "Sphere" or "Capsule")));
                last = null;
                break;
            case "body-destroy":
                Count(a, 3);
                var removeId = Entity(a[0]); var remove = CheckedHandle(removeId, Index(a[1]), UInt(a[2]));
                if (!session.Get(removeId).Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId))
                    throw new DevelopmentException("MUTABLE_GAME_BODY_ENTITY");
                if (AuthoringEditingEnabled && !session.Physics.Bodies.Any(b => b.State.Definition.Id == session.GetColliderId(removeId)))
                    throw new DevelopmentException("MUTABLE_GAME_BODY_ENTITY");
                Destroy(removeId, remove);
                break;
            case "entity-spawn":
            case "spawn":
                Count(a, 2); var entityId = Entity(a[0]);
                if (MutableScene.IsPinned(entityId)) throw new DevelopmentException("MUTABLE_GAME_PINNED_ENTITY");
                session.QueueCreate(new(entityId, a[1], [MakeScore(0, 0), MakeLabel(a[1])])); last = null;
                break;
            case "entity-destroy":
                Count(a, 3); var destroyId = Entity(a[0]); Destroy(destroyId, CheckedHandle(destroyId, Index(a[1]), UInt(a[2])));
                break;
            case "destroy":
                Count(a, 1); var id = Entity(a[0]); Destroy(id, Handle(id));
                break;
            case "add-label":
                Count(a, 1); QueueComponent(Entity(a[0]), GameSchemas.Single(s => s.Id == LabelId).DefaultComponent(), add: true); last = null;
                break;
            case "remove-label":
                Count(a, 1); var labelEntity = Entity(a[0]); session.QueueRemove(Handle(labelEntity), LabelId);
                effective[(labelEntity, LabelId)] = null; last = null;
                break;
            case "set-field":
            case "set":
                Count(a, 4); SetField(Entity(a[0]), Component(a[1]), Field(a[2]), a[3]); last = null;
                break;
            case "rng":
                Count(a, 0); uint random = session.NextRandomUInt32();
                var existing = EffectiveComponent(MutableScene.FloorEntity, ScoreId);
                QueueComponent(MutableScene.FloorEntity, MakeScore(existing.Get(ValueId).Raw, random)); last = null;
                break;
            case "reset":
                Count(a, 0); var reset = new PhysicsMutableGame(profile); session = reset.session; effective = reset.effective; last = null;
                pendingBodyDeletions.Clear(); committedBodyDeletions.Clear();
                pendingJointDeletions.Clear(); committedJointDeletions.Clear();
                ClearAuthoringObservations();
                break;
            default:
                if (!ApplyAuthoringCommand(command)) throw new DevelopmentException("MUTABLE_GAME_COMMAND");
                break;
        }
        Validate();
        return (before, after);
    }

    private void Destroy(EntityId id, EcsEntityHandle handle)
    {
        if (MutableScene.IsPinned(id)) throw new DevelopmentException("MUTABLE_GAME_PINNED_ENTITY");
        BodyDeletionObservation? observation = null;
        var entity = session.Get(handle);
        if (entity.Id != id) throw new DevelopmentException("MUTABLE_GAME_STALE_HANDLE");
        if (entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId))
        {
            uint collider = session.GetColliderId(id);
            if (AuthoringEditingEnabled && (session.Physics.Planes.Any(p => p.Id == collider) || session.Physics.Meshes.Any(m => m.Id == collider)))
                throw new DevelopmentException("MUTABLE_GAME_TERRAIN_DESTROY_COMMAND");
            var body = session.Physics.Bodies.SingleOrDefault(b => b.State.Definition.Id == collider);
            if (body.Geometry is not { } geometry) throw new DevelopmentException("MUTABLE_GAME_DELETE_BODY_GEOMETRY");
            observation = new(id, handle, collider, geometry.ShapeKind);
        }
        session.QueueDestroy(handle);
        if (observation is { } deleted) pendingBodyDeletions.Add(deleted);
        last = null;
    }

    private void SetField(EntityId entity, ComponentId componentId, FieldId fieldId, string raw)
    {
        if (componentId != ScoreId && componentId != LabelId) throw new DevelopmentException("MUTABLE_GAME_PROTECTED_COMPONENT");
        var schema = GameSchemas.Single(s => s.Id == componentId);
        var field = schema.Fields.SingleOrDefault(f => f.Id == fieldId) ?? throw new DevelopmentException("MUTABLE_GAME_FIELD");
        var component = EffectiveComponent(entity, componentId);
        var value = field.Kind switch
        {
            EcsValueKind.Int64 => EcsValue.FromInt64(Raw(raw)),
            EcsValueKind.Boolean => EcsValue.FromBoolean(Bool(raw)),
            EcsValueKind.String => EcsValue.FromString(raw),
            _ => throw new DevelopmentException("MUTABLE_GAME_KIND")
        };
        QueueComponent(entity, new(componentId, component.Fields.Select(f => f.FieldId == fieldId ? new EcsFieldValue(fieldId, value) : f)));
    }

    private EcsEntityHandle Handle(EntityId id)
        => session.TryGetHandle(id, out var handle) ? handle : throw new DevelopmentException("MUTABLE_GAME_ENTITY");
    private EcsEntityHandle CheckedHandle(EntityId id, int index, uint generation)
    {
        var handle = Handle(id);
        if (handle.Index != index || handle.Generation != generation) throw new DevelopmentException("MUTABLE_GAME_STALE_HANDLE");
        return handle;
    }
    private EcsComponent EffectiveComponent(EntityId entity, ComponentId componentId)
    {
        _ = Handle(entity);
        if (effective.TryGetValue((entity, componentId), out var component))
            return component ?? throw new DevelopmentException("MUTABLE_GAME_COMPONENT_PENDING_REMOVAL");
        return session.Get(entity).Components.SingleOrDefault(c => c.ComponentId == componentId)
            ?? throw new DevelopmentException("MUTABLE_GAME_COMPONENT");
    }
    private void QueueComponent(EntityId entity, EcsComponent component, bool add = false)
    {
        if (add) session.QueueAdd(Handle(entity), component); else session.QueueSet(Handle(entity), component);
        effective[(entity, component.ComponentId)] = component;
    }
    private static EcsComponent MakeScore(long value, long random) => new(ScoreId,
        [new(ValueId, EcsValue.FromInt64(value)), new(RandomId, EcsValue.FromInt64(random))]);
    private static EcsComponent MakeLabel(string name) => new(LabelId,
        [new(NameId, EcsValue.FromString(name)), new(EnabledId, EcsValue.FromBoolean(true))]);

    public byte[] Save()
    {
        Validate(); var current = session.Save();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, DevelopmentFormat.Utf8, true);
        writer.Write(AuthoringEditingEnabled ? "MUTGAME3"u8 : jointTopology ? "MUTGAME2"u8 : "MUTGAME1"u8); writer.Write((int)profile);
        writer.Write(tape.Count); writer.Write(initial.Length); writer.Write(current.Length);
        writer.Write(initial); writer.Write(current);
        foreach (var item in tape)
        {
            writer.Write(item.Sequence); writer.Write(item.TickBefore); writer.Write(item.LogicBefore); writer.Write(item.LogicAfter);
            WriteText(writer, item.Command.Action); writer.Write(item.Command.Arguments.Length);
            foreach (var argument in item.Command.Arguments) WriteText(writer, argument);
            if (stream.Length + 32 > MaximumSaveBytes) throw new DevelopmentException("MUTABLE_GAME_SAVE_SIZE");
        }
        writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSaveBytes) throw new DevelopmentException("MUTABLE_GAME_SAVE_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    public IDevelopmentGame Load(byte[] save) => FromSave(save);

    /// <summary>
    /// Recorded business-logic raw results permit history across code epochs. This validates
    /// physics/ECS replay and bounds; DevelopmentOwner also replays the active source branch.
    /// </summary>
    public static PhysicsMutableGame FromSave(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <56 or >MaximumSaveBytes) throw new DevelopmentException("MUTABLE_GAME_SAVE_SIZE");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..]))
            throw new DevelopmentException("MUTABLE_GAME_SAVE_HASH");
        var reader = new SaveReader(bytes[..^32]);
        var magic = reader.Bytes(8); int version = reader.Int();
        PhysicsMutableProfile savedProfile;
        if (magic.SequenceEqual("MUTGAME3"u8) && version == 3) savedProfile = PhysicsMutableProfile.Authoring;
        else if (magic.SequenceEqual("MUTGAME2"u8) && version == 2) savedProfile = PhysicsMutableProfile.Joints;
        else if (magic.SequenceEqual("MUTGAME1"u8) && version == 1) savedProfile = PhysicsMutableProfile.LegacyBodies;
        else throw new DevelopmentException("MUTABLE_GAME_SAVE_VERSION");
        int count = reader.Count(MaximumCommands), initialLength = reader.Count(MutableRigidSession.MaximumSnapshotBytes),
            currentLength = reader.Count(MutableRigidSession.MaximumSnapshotBytes);
        if (initialLength == 0 || currentLength == 0 || (long)initialLength + currentLength > reader.Remaining)
            throw new DevelopmentException("MUTABLE_GAME_SAVE_LENGTH");
        var start = reader.Bytes(initialLength).ToArray(); var current = reader.Bytes(currentLength).ToArray();
        var owner = new PhysicsMutableGame(savedProfile);
        if (!start.AsSpan().SequenceEqual(owner.initial)) throw new DevelopmentException("MUTABLE_GAME_SAVE_INITIAL");
        var decoded = MutableRigidSession.Load(current);
        if (decoded.Tick is <0 or >MaximumTicks || !decoded.Save().AsSpan().SequenceEqual(current))
            throw new DevelopmentException("MUTABLE_GAME_SAVE_SESSION");
        for (int i = 0; i < count; i++)
        {
            long sequence = reader.Long(), tick = reader.Long(), before = reader.Long(), after = reader.Long();
            string action = reader.Text(256); int arguments = reader.Count(32); var args = new string[arguments];
            for (int j = 0; j < arguments; j++) args[j] = reader.Text(65536);
            var command = new DevelopmentCommand(action, args); DevelopmentFormat.ValidateCommand(command);
            if (sequence != i + 1L || tick != owner.Tick || action != "step" && (before != 0 || after != 0))
                throw new DevelopmentException("MUTABLE_GAME_SAVE_TAPE");
            var applied = owner.Apply(command, (state, delta) =>
            {
                if (state != before || delta != 1) throw new DevelopmentException("MUTABLE_GAME_SAVE_LOGIC_INPUT");
                return after;
            });
            if (applied.Before != before || applied.After != after) throw new DevelopmentException("MUTABLE_GAME_SAVE_LOGIC");
            owner.tape.Add(new(sequence, tick, command, before, after));
        }
        if (reader.Remaining != 0 || !owner.session.Save().AsSpan().SequenceEqual(current))
            throw new DevelopmentException("MUTABLE_GAME_SAVE_REPLAY");
        owner.last = null;
        if (!owner.Save().AsSpan().SequenceEqual(bytes)) throw new DevelopmentException("MUTABLE_GAME_SAVE_CANONICAL");
        return owner;
    }

    public bool Replay()
    {
        if (busy) throw new DevelopmentException("MUTABLE_GAME_REENTRANT");
        busy = true;
        try
        {
            var replay = FromSave(Save()); session = replay.session; tape = replay.tape; effective = replay.effective; last = null;
            pendingBodyDeletions = replay.pendingBodyDeletions; committedBodyDeletions = replay.committedBodyDeletions;
            pendingJointDeletions = replay.pendingJointDeletions; committedJointDeletions = replay.committedJointDeletions;
            CopyAuthoringObservationsFrom(replay);
            return true;
        }
        finally { busy = false; }
    }

    public DevelopmentEntity[] Inspect()
    {
        var world = session.World;
        return world.Entities.Select(entity => new DevelopmentEntity(entity.Id.ToString(), entity.Handle.Index, entity.Handle.Generation, entity.Name,
            entity.Components.SelectMany(component => component.Fields.Select(field =>
            {
                var schema = world.Schemas.Single(s => s.Id == component.ComponentId); var definition = schema.Fields.Single(f => f.Id == field.FieldId);
                string value = field.Value.Kind switch
                {
                    EcsValueKind.String => field.Value.Text!,
                    EcsValueKind.EntityReference => field.Value.Reference?.ToString() ?? "null",
                    EcsValueKind.Boolean => field.Value.Raw == 1 ? "true" : "false",
                    _ => field.Value.Raw.ToString(CultureInfo.InvariantCulture)
                };
                return new DevelopmentField(component.ComponentId.ToString(), field.FieldId.ToString(), schema.Name + "." + definition.Name,
                    field.Value.Kind.ToString(), value, component.ComponentId == ScoreId || component.ComponentId == LabelId);
            })).Concat(jointTopology && entity.Id == MutableScene.FloorEntity
                ? [new DevelopmentField(JointInspectComponentId.ToString(), JointBindingsFieldId.ToString(), "PhysicsJoints.bindings", "Json", JointInspectJson(), false)]
                : []).Concat(AuthoringEditingEnabled && entity.Id == MutableScene.FloorEntity
                ? [new DevelopmentField(AuthoringInspectComponentId.ToString(), AuthoringDefinitionsFieldId.ToString(), "PhysicsAuthoring.definitions", "Json", AuthoringInspectJson(), false)]
                : []).ToArray())).ToArray();
    }

    /// <summary>Derived integer/raw observation for the existing bounded Console wire; it is never an ECS component.</summary>
    public string JointInspectJson()
    {
        RequireJointProfile(); var physics = session.Physics;
        var states = physics.JointStates.ToDictionary(s => s.JointId); var diagnostics = physics.JointDiagnostics.ToDictionary(d => d.JointId);
        using var stream = new MemoryStream(); using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartArray();
        foreach (var binding in JointBindings)
        {
            var d = binding.Definition; var state = states[d.Id]; var diagnostic = diagnostics[d.Id];
            writer.WriteStartObject(); writer.WriteNumber("id", binding.Handle.Id); writer.WriteNumber("generation", binding.Handle.Generation);
            writer.WriteString("kind", d.Kind.ToString()); writer.WriteString("entityA", binding.EntityA.ToString());
            writer.WriteNumber("indexA", binding.HandleA.Index); writer.WriteNumber("generationA", binding.HandleA.Generation);
            writer.WriteString("entityB", binding.EntityB.ToString()); writer.WriteNumber("indexB", binding.HandleB.Index); writer.WriteNumber("generationB", binding.HandleB.Generation);
            writer.WriteNumber("bodyA", d.BodyA); writer.WriteNumber("bodyB", d.BodyB);
            WriteJsonVector(writer, "localAnchorA", d.LocalAnchorA); WriteJsonVector(writer, "localAnchorB", d.LocalAnchorB);
            WriteJsonVector(writer, "localAxisA", d.LocalAxisA); WriteJsonVector(writer, "localAxisB", d.LocalAxisB);
            WriteJsonVector(writer, "localReferenceA", d.LocalReferenceA); WriteJsonVector(writer, "localReferenceB", d.LocalReferenceB);
            writer.WriteNumber("lowerAngleRaw", d.LowerAngleRaw); writer.WriteNumber("upperAngleRaw", d.UpperAngleRaw); writer.WriteNumber("motorSpeedRaw", d.MotorSpeedRaw);
            writer.WriteNumber("maximumMotorTorqueRaw", d.MaximumMotorTorqueRaw); writer.WriteBoolean("limitEnabled", d.LimitEnabled); writer.WriteBoolean("motorEnabled", d.MotorEnabled);
            WriteJsonVector(writer, "linearImpulse", state.LinearImpulse); WriteJsonVector(writer, "alignmentImpulse", state.AlignmentImpulse);
            writer.WriteNumber("limitImpulseRaw", state.LimitImpulseRaw); writer.WriteNumber("motorImpulseRaw", state.MotorImpulseRaw);
            writer.WriteNumber("anchorErrorRaw", diagnostic.AnchorErrorRaw); writer.WriteNumber("axisErrorRaw", diagnostic.AxisErrorRaw); writer.WriteNumber("angleRaw", diagnostic.AngleRaw);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.Flush(); return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    private static void WriteJsonVector(Utf8JsonWriter writer, string prefix, PhysicsVector3 vector)
    { writer.WriteNumber(prefix + "XRaw", vector.XRaw); writer.WriteNumber(prefix + "YRaw", vector.YRaw); writer.WriteNumber(prefix + "ZRaw", vector.ZRaw); }
    private static string CanonicalRaw(long value) => value.ToString(CultureInfo.InvariantCulture);

    private void Validate()
    {
        if (Tick is <0 or >MaximumTicks || tape.Count > MaximumCommands) throw new DevelopmentException("MUTABLE_GAME_LIMIT");
        if (session.PendingCount > MaxUserPending) throw new DevelopmentException("MUTABLE_GAME_PENDING_RESERVED");
        if (pendingBodyDeletions.Count > MaxUserPending || committedBodyDeletions.Count > MaximumCommands)
            throw new DevelopmentException("MUTABLE_GAME_DELETION_OBSERVATION_LIMIT");
        if (pendingJointDeletions.Count > MaxUserPending || committedJointDeletions.Count > MaximumCommands)
            throw new DevelopmentException("MUTABLE_GAME_JOINT_OBSERVATION_LIMIT");
        if (session.JointTopologyEnabled != jointTopology) throw new DevelopmentException("MUTABLE_GAME_JOINT_PROFILE");
        ValidateAuthoringObservations();
        var schemas = session.Schemas.OrderBy(s => s.Id).ToArray();
        var expected = GameSchemas.Concat([EcsPhysicsSession.BindingSchema, EcsPhysicsSession.PoseSchema]).OrderBy(s => s.Id).ToArray();
        if (!schemas.SequenceEqual(expected) || session.Systems.Length != 0) throw new DevelopmentException("MUTABLE_GAME_SCHEMA");
        if (session.GetColliderId(MutableScene.FloorEntity) != MutableScene.FloorId
            || session.GetColliderId(MutableScene.TriggerEntity) != MutableScene.TriggerId)
            throw new DevelopmentException("MUTABLE_GAME_PINNED_BINDING");
        _ = EffectiveComponent(MutableScene.FloorEntity, ScoreId);
    }

    private static Applied CloneApplied(Applied item) => item with { Command = CloneCommand(item.Command) };
    private static DevelopmentCommand CloneCommand(DevelopmentCommand command) => new(command.Action, command.Arguments.ToArray());
    private static MutableRigidStepResult CloneResult(MutableRigidStepResult result) => result with
    {
        Dynamics = result.Dynamics with { Events = (DynamicsImpulseEvent[])result.Dynamics.Events.Clone(), TriggerEvents = (TriggerEvent[])result.Dynamics.TriggerEvents.Clone() },
        Ecs = result.Ecs with { Entities = result.Ecs.Entities.Select(e => e with { Components = e.Components.ToArray() }).ToArray() },
        TopologyEvents = (MutableRigidTopologyEvent[])result.TopologyEvents.Clone()
    };
    private static void Count(string[] args, int count) { if (args.Length != count) throw new DevelopmentException("MUTABLE_GAME_ARGUMENTS"); }
    private static long Raw(string text)
    {
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value)
            || value.ToString(CultureInfo.InvariantCulture) != text) throw new DevelopmentException("MUTABLE_GAME_RAW");
        return value;
    }
    private static uint UInt(string text)
    {
        long value = Raw(text);
        if (value < 0 || value > uint.MaxValue) throw new DevelopmentException("MUTABLE_GAME_UINT");
        return (uint)value;
    }
    private static ulong ULong(string text)
    {
        if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value)
            || value.ToString(CultureInfo.InvariantCulture) != text) throw new DevelopmentException("MUTABLE_GAME_ULONG");
        return value;
    }
    private static JointKind JointType(string text) => text switch
    { "BallSocket" => JointKind.BallSocket, "Hinge" => JointKind.Hinge, _ => throw new DevelopmentException("MUTABLE_GAME_JOINT_KIND") };
    private static PhysicsVector3 RawVector(string[] args, int start) => new(Raw(args[start]), Raw(args[start + 1]), Raw(args[start + 2]));
    private void RequireJointProfile()
    { if (!jointTopology) throw new DevelopmentException("MUTABLE_GAME_JOINT_PROFILE"); }
    private static int Index(string text)
    {
        long value = Raw(text);
        if (value < 0 || value >= EcsWorld.MaximumEntities) throw new DevelopmentException("MUTABLE_GAME_INDEX");
        return (int)value;
    }
    private static bool Bool(string text) => text switch { "true" => true, "false" => false, _ => throw new DevelopmentException("MUTABLE_GAME_BOOL") };
    private static EntityId Entity(string text)
    {
        if (!EntityId.TryParse(text, out var value) || value.ToString() != text) throw new DevelopmentException("MUTABLE_GAME_ENTITY_FORMAT");
        return value;
    }
    private static ComponentId Component(string text)
    {
        var value = ComponentId.Parse(text);
        if (value.ToString() != text) throw new DevelopmentException("MUTABLE_GAME_COMPONENT_FORMAT");
        return value;
    }
    private static FieldId Field(string text)
    {
        var value = FieldId.Parse(text);
        if (value.ToString() != text) throw new DevelopmentException("MUTABLE_GAME_FIELD_FORMAT");
        return value;
    }
    private static void WriteText(BinaryWriter writer, string text)
    { var bytes = DevelopmentFormat.Utf8.GetBytes(text); writer.Write(bytes.Length); writer.Write(bytes); }
    private ref struct SaveReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        public readonly int Remaining => remaining.Length;
        public ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > remaining.Length) throw new DevelopmentException("MUTABLE_GAME_SAVE_TRUNCATED");
            var result = remaining[..count]; remaining = remaining[count..]; return result;
        }
        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
        public long Long() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        public int Count(int maximum)
        { int value = Int(); if (value < 0 || value > maximum) throw new DevelopmentException("MUTABLE_GAME_SAVE_COUNT"); return value; }
        public string Text(int maximum)
        {
            try { return DevelopmentFormat.Utf8.GetString(Bytes(Count(maximum))); }
            catch (System.Text.DecoderFallbackException) { throw new DevelopmentException("MUTABLE_GAME_SAVE_UTF8"); }
        }
    }
}
