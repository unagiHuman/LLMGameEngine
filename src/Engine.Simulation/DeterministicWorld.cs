using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Simulation;

/// <summary>
/// Runtime slot identity local to one World instance; never transfer it between Worlds.
/// Authoring UUIDs remain separate. Generation zero is invalid; Reset invalidates prior handles.
/// </summary>
public readonly record struct EntityHandle(int Index, uint Generation);
public sealed record MotionInput(EntityId Target, long? VelocityRaw = null, long? AccelerationRaw = null);
public sealed record BodyState(EntityId Id, string Name, EntityHandle Handle, long PositionRaw,
    long VelocityRaw, long RadiusRaw, long AccelerationRaw, EntityId? Reference);
public sealed record CanonicalWorldState(long Tick, string CanonicalJson, string Sha256);
/// <summary>Runtime-only motion edit. Null retains the current value; it does not edit authoring IR.</summary>
public sealed record RuntimeBodyEdit(long? PositionRaw = null, long? VelocityRaw = null, long? RadiusRaw = null);
public sealed class WorldValidationException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// W6 single-thread world with identity and sphere-motion typed storage. Steps use a candidate
/// copy so invalid input, arithmetic overflow, or an invalid structural batch cannot partly apply.
/// </summary>
public sealed class DeterministicWorld
{
    public const string ContractId = "w6-single-thread-fixed-tick-v1";
    public const long TickDeltaRaw = 71_582_788;
    public const int MaximumPendingCommands = 1024;
    public static Fix64 TickDelta => Fix64.FromRaw(TickDeltaRaw);
    public static ReadOnlyCollection<string> SystemOrder { get; } =
        Array.AsReadOnly(new[] { "apply-inputs", "one-axis-motion", "flush-deferred-structure" });
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private readonly SceneIr initialScene;
    private Storage state;
    private bool insideSystem;

    public DeterministicWorld(SceneIr scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        initialScene = scene;
        state = Initial(scene);
    }
    public long Tick => state.Tick;
    public int Count => state.Identities.Count;
    public int PendingCount => state.Pending.Count;

    public bool TryGetHandle(EntityId id, out EntityHandle handle)
    {
        if (state.ById.TryGetValue(id, out var index))
        {
            handle = new EntityHandle(index, state.Generations[index]);
            return true;
        }
        handle = default;
        return false;
    }
    public BodyState Get(EntityHandle handle)
    {
        ValidateHandle(state, handle);
        return Body(state, handle.Index);
    }
    public ReadOnlyCollection<BodyState> QueryCanonical() => Array.AsReadOnly(state.Identities
        .OrderBy(item => item.Value.Id).Select(item => Body(state, item.Key)).ToArray());

    /// <summary>
    /// Applies a runtime experiment between systems without advancing Tick. The expected Tick
    /// and world-local generation handle identify the snapshot the caller edited. All validation
    /// precedes publication of a candidate copy; authoring IR and pending commands remain intact.
    /// </summary>
    public CanonicalWorldState EditRuntime(EntityHandle handle, long expectedTick, RuntimeBodyEdit edit)
    {
        EnsureOutsideSystem();
        ArgumentNullException.ThrowIfNull(edit);
        if (expectedTick < 0 || expectedTick != state.Tick) throw new WorldValidationException("TICK_CONFLICT");
        ValidateHandle(state, handle);
        if (edit.PositionRaw is null && edit.VelocityRaw is null && edit.RadiusRaw is null)
            throw new WorldValidationException("RUNTIME_EDIT_EMPTY");
        if (edit.RadiusRaw is <= 0) throw new WorldValidationException("RUNTIME_RADIUS_RANGE");
        var candidate = state.Copy();
        var motion = candidate.Motions[handle.Index];
        candidate.Motions[handle.Index] = motion with
        {
            Sphere = motion.Sphere with
            {
                Position = edit.PositionRaw.HasValue ? Fix64.FromRaw(edit.PositionRaw.Value) : motion.Sphere.Position,
                Velocity = edit.VelocityRaw.HasValue ? Fix64.FromRaw(edit.VelocityRaw.Value) : motion.Sphere.Velocity,
                Radius = edit.RadiusRaw.HasValue ? Fix64.FromRaw(edit.RadiusRaw.Value) : motion.Sphere.Radius
            }
        };
        state = candidate;
        return CaptureState();
    }

    public void QueueCreate(AuthoringEntityIr entity)
    {
        EnsureOutsideSystem();
        ArgumentNullException.ThrowIfNull(entity);
        // Pending commands participate in canonical State before flush. Reject lossy UTF-16
        // immediately; the writer's replacement fallback must not alias distinct names.
        if (entity.Name is not null && !HasValidUnicode(entity.Name)) throw new WorldValidationException("ENTITY_DATA_INVALID");
        if (state.Pending.Count >= MaximumPendingCommands) throw new WorldValidationException("COMMAND_COUNT_LIMIT");
        state.Pending.Add(new Command(entity, null));
    }
    public void QueueDestroy(EntityHandle handle)
    {
        EnsureOutsideSystem();
        if (state.Pending.Count >= MaximumPendingCommands) throw new WorldValidationException("COMMAND_COUNT_LIMIT");
        state.Pending.Add(new Command(null, handle));
    }
    public void ClearPending()
    {
        EnsureOutsideSystem();
        state.Pending.Clear();
    }
    public EntityHandle CreateEntity(AuthoringEntityIr entity)
    {
        EnsureOutsideSystem();
        var candidate = state.Copy();
        var handle = Create(candidate, entity);
        ValidateReferences(candidate);
        state = candidate;
        return handle;
    }
    public void DestroyEntity(EntityHandle handle)
    {
        EnsureOutsideSystem();
        var candidate = state.Copy();
        Destroy(candidate, handle);
        ValidateReferences(candidate);
        state = candidate;
    }

    /// <summary>Read-only user-system guard. Structural calls and reentrant steps/reset are forbidden.</summary>
    public void ExecuteReadOnlySystem(Action<DeterministicWorld> system)
    {
        ArgumentNullException.ThrowIfNull(system);
        EnsureOutsideSystem();
        insideSystem = true;
        try { system(this); }
        finally { insideSystem = false; }
    }

    /// <summary>
    /// Fixed order: validate/apply input, integrate in UUID order, flush FIFO structural commands.
    /// dt is Q32.32 raw 71582788: nearest/even quantization of 1/60, not a wall-clock measurement.
    /// Pending commands remain queued if the candidate fails; Tick and all prior State remain unchanged.
    /// </summary>
    public CanonicalWorldState Step(IEnumerable<MotionInput>? inputs = null)
    {
        EnsureOutsideSystem();
        insideSystem = true;
        try { return AdvanceCandidate(inputs); }
        finally { insideSystem = false; }
    }
    private CanonicalWorldState AdvanceCandidate(IEnumerable<MotionInput>? inputs)
    {
        var candidate = state.Copy();
        var targets = new HashSet<EntityId>();
        if (inputs is not null)
        {
            foreach (var input in inputs)
            {
                if (input is null || !targets.Add(input.Target))
                    throw new WorldValidationException("INPUT_DUPLICATE_TARGET");
                if (!candidate.ById.TryGetValue(input.Target, out var index))
                    throw new WorldValidationException("INPUT_TARGET_UNRESOLVED");
                var motion = candidate.Motions[index];
                candidate.Motions[index] = motion with
                {
                    Sphere = motion.Sphere with { Velocity = input.VelocityRaw.HasValue ? Fix64.FromRaw(input.VelocityRaw.Value) : motion.Sphere.Velocity },
                    Acceleration = input.AccelerationRaw.HasValue ? Fix64.FromRaw(input.AccelerationRaw.Value) : motion.Acceleration
                };
            }
        }
        foreach (var entry in candidate.Identities.OrderBy(item => item.Value.Id))
        {
            var motion = candidate.Motions[entry.Key];
            candidate.Motions[entry.Key] = motion with { Sphere = SphereMotion.Step(motion.Sphere, motion.Acceleration, TickDelta) };
        }
        foreach (var command in candidate.Pending)
        {
            if (command.Entity is not null) Create(candidate, command.Entity);
            else Destroy(candidate, command.Handle!.Value);
        }
        ValidateReferences(candidate);
        candidate.Pending.Clear();
        candidate.Tick = checked(candidate.Tick + 1);
        state = candidate;
        return CaptureState();
    }
    public void Reset()
    {
        EnsureOutsideSystem();
        var reset = Initial(initialScene);
        // Retain the allocator's high-water mark and advance every previous generation.
        // Reverting all slots to generation 1 could resurrect a handle after Reset or reuse.
        for (var index = 0; index < state.Generations.Count; index++)
        {
            var generation = checked(state.Generations[index] + 1);
            if (index < reset.Generations.Count) reset.Generations[index] = generation;
            else
            {
                reset.Generations.Add(generation);
                reset.Free.Add(index);
            }
        }
        state = reset;
    }

    public CanonicalWorldState CaptureState()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("contractId", ContractId);
            writer.WriteString("numericContract", initialScene.NumericContract);
            writer.WriteString("sceneId", initialScene.SceneId);
            writer.WriteString("revision", initialScene.Revision.ToString(Invariant));
            writer.WriteString("tick", state.Tick.ToString(Invariant));
            writer.WriteString("dtRaw", TickDeltaRaw.ToString(Invariant));
            writer.WriteStartArray("systemOrder");
            foreach (var system in SystemOrder) writer.WriteStringValue(system);
            writer.WriteEndArray();
            writer.WriteStartArray("slots");
            for (var index = 0; index < state.Generations.Count; index++)
            {
                writer.WriteStartObject();
                writer.WriteNumber("index", index);
                writer.WriteString("generation", state.Generations[index].ToString(Invariant));
                writer.WriteBoolean("alive", state.Identities.ContainsKey(index));
                if (state.Identities.ContainsKey(index)) WriteBody(writer, Body(state, index));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("freeSlots");
            foreach (var index in state.Free) writer.WriteNumberValue(index);
            writer.WriteEndArray();
            writer.WriteStartArray("pending");
            foreach (var command in state.Pending)
            {
                writer.WriteStartObject();
                if (command.Entity is { } entity)
                {
                    writer.WriteString("kind", "create");
                    WriteEntity(writer, entity);
                }
                else
                {
                    writer.WriteString("kind", "destroy");
                    writer.WriteNumber("index", command.Handle!.Value.Index);
                    writer.WriteString("generation", command.Handle.Value.Generation.ToString(Invariant));
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        var bytes = stream.ToArray();
        return new CanonicalWorldState(state.Tick, Encoding.UTF8.GetString(bytes),
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    private void EnsureOutsideSystem()
    {
        if (insideSystem) throw new WorldValidationException("SYSTEM_STRUCTURAL_MUTATION_FORBIDDEN");
    }
    private static Storage Initial(SceneIr scene)
    {
        if (scene.SchemaVersion != SceneSchema.Version || scene.NumericContract != SceneSchema.NumericContract ||
            scene.Revision < 0 || !EntityId.TryParse(scene.SceneId, out _))
            throw new WorldValidationException("SCENE_CONTRACT_UNSUPPORTED");
        var storage = new Storage();
        foreach (var entity in scene.Entities) Create(storage, entity);
        ValidateReferences(storage);
        return storage;
    }
    private static EntityHandle Create(Storage storage, AuthoringEntityIr entity)
    {
        if (entity is null || !entity.Id.IsValid || string.IsNullOrEmpty(entity.Name) ||
            entity.Name.Length > SceneSchema.MaximumNameLength || entity.Name.Any(char.IsControl) ||
            !HasValidUnicode(entity.Name) || entity.RadiusRaw <= 0 ||
            (entity.Reference.HasValue && !entity.Reference.Value.IsValid))
            throw new WorldValidationException("ENTITY_DATA_INVALID");
        if (storage.ById.ContainsKey(entity.Id)) throw new WorldValidationException("ENTITY_ID_DUPLICATE");
        if (storage.Identities.Count >= SceneSchema.MaximumEntities) throw new WorldValidationException("ENTITY_CAPACITY_LIMIT");
        int index;
        if (storage.Free.Count > 0)
        {
            index = storage.Free.Min;
            storage.Free.Remove(index);
        }
        else
        {
            index = storage.Generations.Count;
            storage.Generations.Add(1);
        }
        storage.Identities.Add(index, new Identity(entity.Id, entity.Name, entity.Reference));
        storage.Motions.Add(index, new Motion(new SphereState(Fix64.FromRaw(entity.PositionRaw),
            Fix64.FromRaw(entity.VelocityRaw), Fix64.FromRaw(entity.RadiusRaw)), Fix64.Zero));
        storage.ById.Add(entity.Id, index);
        return new EntityHandle(index, storage.Generations[index]);
    }
    private static void Destroy(Storage storage, EntityHandle handle)
    {
        ValidateHandle(storage, handle);
        var generation = checked(storage.Generations[handle.Index] + 1);
        storage.ById.Remove(storage.Identities[handle.Index].Id);
        storage.Identities.Remove(handle.Index);
        storage.Motions.Remove(handle.Index);
        storage.Generations[handle.Index] = generation;
        storage.Free.Add(handle.Index);
    }
    private static void ValidateHandle(Storage storage, EntityHandle handle)
    {
        if (handle.Index < 0 || handle.Index >= storage.Generations.Count || handle.Generation == 0 ||
            storage.Generations[handle.Index] != handle.Generation || !storage.Identities.ContainsKey(handle.Index))
            throw new WorldValidationException("ENTITY_HANDLE_STALE");
    }
    private static void ValidateReferences(Storage storage)
    {
        foreach (var identity in storage.Identities.Values)
            if (identity.Reference.HasValue && !storage.ById.ContainsKey(identity.Reference.Value))
                throw new WorldValidationException("REFERENCE_UNRESOLVED");
    }
    private static bool HasValidUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])) return false;
                index++;
            }
            else if (char.IsLowSurrogate(text[index])) return false;
        }
        return true;
    }
    private static BodyState Body(Storage storage, int index)
    {
        var identity = storage.Identities[index];
        var motion = storage.Motions[index];
        return new BodyState(identity.Id, identity.Name, new EntityHandle(index, storage.Generations[index]),
            motion.Sphere.Position.Raw, motion.Sphere.Velocity.Raw, motion.Sphere.Radius.Raw, motion.Acceleration.Raw, identity.Reference);
    }
    private static void WriteBody(Utf8JsonWriter writer, BodyState body)
    {
        WriteEntity(writer, new AuthoringEntityIr(body.Id, body.Name, body.PositionRaw, body.VelocityRaw, body.RadiusRaw, body.Reference));
        writer.WriteString("accelerationRaw", body.AccelerationRaw.ToString(Invariant));
    }
    private static void WriteEntity(Utf8JsonWriter writer, AuthoringEntityIr entity)
    {
        writer.WriteString("id", entity.Id.ToString());
        writer.WriteString("name", entity.Name);
        writer.WriteString("positionRaw", entity.PositionRaw.ToString(Invariant));
        writer.WriteString("velocityRaw", entity.VelocityRaw.ToString(Invariant));
        writer.WriteString("radiusRaw", entity.RadiusRaw.ToString(Invariant));
        if (entity.Reference.HasValue) writer.WriteString("reference", entity.Reference.Value.ToString());
        else writer.WriteNull("reference");
    }
    private sealed record Identity(EntityId Id, string Name, EntityId? Reference);
    private sealed record Motion(SphereState Sphere, Fix64 Acceleration);
    private sealed record Command(AuthoringEntityIr? Entity, EntityHandle? Handle);
    private sealed class Storage
    {
        public long Tick;
        public List<uint> Generations = [];
        public Dictionary<int, Identity> Identities = [];
        public Dictionary<int, Motion> Motions = [];
        public Dictionary<EntityId, int> ById = [];
        public SortedSet<int> Free = [];
        public List<Command> Pending = [];
        public Storage Copy() => new()
        {
            Tick = Tick,
            Generations = new List<uint>(Generations),
            Identities = new Dictionary<int, Identity>(Identities),
            Motions = new Dictionary<int, Motion>(Motions),
            ById = new Dictionary<EntityId, int>(ById),
            Free = new SortedSet<int>(Free),
            Pending = new List<Command>(Pending)
        };
    }
}

public sealed record RecordedTickInput(int Tick, IReadOnlyList<MotionInput> Inputs);
public sealed record HeadlessRunResult(ReadOnlyCollection<CanonicalWorldState> States);
public static class HeadlessRunner
{
    public static HeadlessRunResult Run(SceneIr scene, int tickCount, IReadOnlyList<RecordedTickInput>? timeline = null)
    {
        if (tickCount is < 0 or > 10000) throw new WorldValidationException("TICK_COUNT_RANGE");
        var byTick = new Dictionary<int, IReadOnlyList<MotionInput>>();
        if (timeline is not null)
            foreach (var entry in timeline)
                if (entry is null || entry.Inputs is null || entry.Tick < 1 || entry.Tick > tickCount || !byTick.TryAdd(entry.Tick, entry.Inputs))
                    throw new WorldValidationException("INPUT_TIMELINE_INVALID");
        var world = new DeterministicWorld(scene);
        var states = new List<CanonicalWorldState> { world.CaptureState() };
        for (var tick = 1; tick <= tickCount; tick++)
            states.Add(world.Step(byTick.TryGetValue(tick, out var inputs) ? inputs : null));
        return new HeadlessRunResult(Array.AsReadOnly(states.ToArray()));
    }
}
