using Engine.Contracts;

namespace Engine.Simulation.Authoring;

public sealed class LogicExecutionException(string slot, string ruleId, Exception inner)
    : Exception($"Logic slot '{slot}' ({ruleId}) failed; its ECS Tick was not committed.", inner)
{
    public string Slot { get; } = slot;
    public string RuleId { get; } = ruleId;
    public string Code { get; } = inner switch
    {
        EcsException ecs => ecs.Code,
        LogicAuthoringException authoring => authoring.Code,
        _ => "LOGIC_RULE_FAILED"
    };
}

/// <summary>An authoring facade over the existing ECS. No second mutable state or alternate snapshot codec is introduced.</summary>
public sealed partial class LogicWorld
{
    private EcsWorld ecs;
    private readonly LogicState[] states;
    private readonly EcsSystemInvocation[] invocations;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private long epoch;
    private bool stepping;
    public long Tick { get { Outside(); return ecs.Tick; } }
    public int Count { get { Outside(); return ecs.Count; } }

    internal LogicWorld(LogicState[] states, LogicRuleBinding[] rules, ulong seed)
    {
        this.states = (LogicState[])states.Clone();
        ecs = new EcsWorld(states.Select(state => state.Schema), rules.Select(binding =>
            new EcsSystemDefinition(binding.SystemName, binding.Contract.Reads.Select(state => state.Id),
                binding.Contract.Writes.Select(state => state.Id), usesRandom: binding.Contract.UsesRandom)), seed);
        invocations = rules.Select(binding => new EcsSystemInvocation(binding.SystemName, context =>
        {
            var frame = new LogicFrame(this, context);
            try { binding.Rule.Execute(frame); }
            catch (Exception error) { throw new LogicExecutionException(binding.Slot, binding.Contract.Id, error); }
            finally { frame.Close(); }
        })).ToArray();
    }

    public LogicActor Spawn(string key, string name, params LogicStateValue[] initial)
    {
        Outside(); LogicIdentity.Key(key); ArgumentNullException.ThrowIfNull(initial);
        foreach (var value in initial)
        {
            ArgumentNullException.ThrowIfNull(value);
            Validate(value.State);
        }
        EntityId id = EntityId.Parse(LogicIdentity.Uuid("actor", key));
        var handle = ecs.Create(new EcsEntityDefinition(id, name, initial.Select(value => value.Component)));
        return new LogicActor(this, epoch, id, handle);
    }

    public LogicActor Resolve(string key)
    {
        LogicIdentity.Key(key);
        return Resolve(EntityId.Parse(LogicIdentity.Uuid("actor", key)));
    }

    public LogicActor Resolve(EntityId id)
    {
        Outside();
        if (!ecs.TryGetHandle(id, out var handle)) throw new LogicAuthoringException("LOGIC_ACTOR_UNKNOWN", id.ToString());
        return new LogicActor(this, epoch, id, handle);
    }

    public void Destroy(LogicActor actor)
    {
        Outside(); Check(actor);
        ecs.Destroy(actor.Handle);
    }

    public void Step()
    {
        Outside(); stepping = true;
        try { ecs.Step(invocations); }
        finally { stepping = false; }
    }

    public byte[] Save() { Outside(); return ecs.Save(); }

    /// <summary>Load into a candidate first. On success, resolve actor IDs again; all pre-restore handles expire.</summary>
    public void Restore(byte[] snapshot)
    {
        Outside(); ArgumentNullException.ThrowIfNull(snapshot);
        var candidate = EcsWorld.Load(snapshot);
        if (candidate.RegistryFingerprint != ecs.RegistryFingerprint)
            throw new LogicAuthoringException("LOGIC_SNAPSHOT_CONTRACT", "state/rule version, configuration, access, or order differs");
        // This facade only produces the original bounded profile. Do not silently import a larger profile.
        if (candidate.EntityCapacity != ecs.EntityCapacity || candidate.PendingCapacity != ecs.PendingCapacity
            || candidate.SnapshotByteCapacity != ecs.SnapshotByteCapacity)
            throw new LogicAuthoringException("LOGIC_SNAPSHOT_PROFILE", "capacity differs");
        long nextEpoch = checked(epoch + 1);
        ecs = candidate; epoch = nextEpoch;
    }

    public LogicActorInspection Inspect(LogicActor actor)
    {
        Outside(); Check(actor);
        var entity = ecs.Get(actor.Handle);
        return new(entity.Id.ToString(), entity.Name, ecs.Tick, entity.Components.Select(component =>
        {
            var state = states.Single(value => value.Id == component.ComponentId);
            return new LogicStateInspection(state.Key, state.Schema.Fields.Select(field =>
                new LogicValueInspection(field.Name, field.Kind.ToString(), LogicIdentity.ValueText(component.Get(field.Id)))).ToArray());
        }).ToArray());
    }

    internal T Read<T>(LogicActor actor, LogicField<T> field)
    {
        Outside(); Check(actor); ArgumentNullException.ThrowIfNull(field); Validate(field.State);
        return field.Read(ecs.GetComponent(actor.Id, field.State.Id));
    }

    internal void Write<T>(LogicActor actor, LogicField<T> field, T value)
    {
        Outside(); Check(actor); ArgumentNullException.ThrowIfNull(field); Validate(field.State);
        ecs.Set(actor.Handle, field.Write(ecs.GetComponent(actor.Id, field.State.Id), value));
    }

    private void Check(LogicActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!ReferenceEquals(actor.Owner, this)) throw new LogicAuthoringException("LOGIC_ACTOR_OWNER", actor.Id.ToString());
        if (actor.Epoch != epoch) throw new LogicAuthoringException("LOGIC_ACTOR_EXPIRED", actor.Id.ToString());
        // The ECS validates its slot generation, including a destroyed/recreated UUID.
        _ = ecs.Get(actor.Handle);
    }

    internal void Validate(LogicState state)
    {
        if (!states.Any(registered => ReferenceEquals(registered, state)))
            throw new LogicAuthoringException("LOGIC_STATE_OWNER", state.Key);
    }

    internal void Own()
    {
        if (Environment.CurrentManagedThreadId != thread) throw new LogicAuthoringException("LOGIC_THREAD", "world");
    }

    private void Outside()
    {
        Own();
        if (stepping) throw new LogicAuthoringException("LOGIC_REENTRANT", "use the invocation's LogicFrame");
    }
}

/// <summary>Owner- and generation-checked reference, not a copy of the actor's state.</summary>
public sealed class LogicActor
{
    internal LogicWorld Owner { get; }
    internal long Epoch { get; }
    internal EcsEntityHandle Handle { get; }
    public EntityId Id { get; }
    internal LogicActor(LogicWorld owner, long epoch, EntityId id, EcsEntityHandle handle)
    { Owner = owner; Epoch = epoch; Id = id; Handle = handle; }
    public T Read<T>(LogicField<T> field) => Owner.Read(this, field);
    public void Write<T>(LogicField<T> field, T value) => Owner.Write(this, field, value);
}

/// <summary>Invocation-scoped capability. Do not retain it or perform external side effects from a rule.</summary>
public sealed class LogicFrame
{
    private readonly LogicWorld world;
    private readonly EcsSystemContext context;
    private bool active = true;
    internal LogicFrame(LogicWorld world, EcsSystemContext context) { this.world = world; this.context = context; }
    public long Tick { get { Check(); return context.Tick; } }

    public LogicActorView[] Query(params LogicState[] states)
    {
        Check(); ArgumentNullException.ThrowIfNull(states);
        foreach (var state in states) { ArgumentNullException.ThrowIfNull(state); world.Validate(state); }
        return context.Query(states.Select(state => state.Id).ToArray()).Select(id => new LogicActorView(this, id)).ToArray();
    }

    public uint NextRandomUInt32() { Check(); return context.NextRandomUInt32(); }

    internal T Read<T>(EntityId actor, LogicField<T> field)
    {
        Check(); ArgumentNullException.ThrowIfNull(field); world.Validate(field.State);
        return field.Read(context.Get(actor, field.State.Id));
    }

    internal void Write<T>(EntityId actor, LogicField<T> field, T value)
    {
        Check(); ArgumentNullException.ThrowIfNull(field); world.Validate(field.State);
        context.Set(actor, field.Write(context.Get(actor, field.State.Id), value));
    }

    private void Check()
    {
        world.Own();
        if (!active) throw new LogicAuthoringException("LOGIC_FRAME_EXPIRED", "invocation has ended");
    }
    internal void Close() => active = false;
}

public sealed class LogicActorView
{
    private readonly LogicFrame frame;
    public EntityId Id { get; }
    internal LogicActorView(LogicFrame frame, EntityId id) { this.frame = frame; Id = id; }
    public T Read<T>(LogicField<T> field) => frame.Read(Id, field);
    public void Write<T>(LogicField<T> field, T value) => frame.Write(Id, field, value);
}

public sealed record LogicValueInspection(string Key, string Kind, string Value);
public sealed record LogicStateInspection(string Key, LogicValueInspection[] Fields);
public sealed record LogicActorInspection(string Id, string Name, long Tick, LogicStateInspection[] States);
