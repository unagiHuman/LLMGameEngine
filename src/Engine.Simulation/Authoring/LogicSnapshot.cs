using Engine.Contracts;

namespace Engine.Simulation.Authoring;

public sealed partial class LogicWorld
{
    /// <summary>
    /// Capture accepted logical data for presentation or diagnostics. The result owns its entity arrays,
    /// retains no World or execution context, and exposes no mutation path back into simulation.
    /// </summary>
    public LogicSnapshot Capture()
    {
        Outside();
        return new(ecs.Tick, states, ecs.Entities);
    }
}

/// <summary>
/// Immutable typed presentation data, not an execution lease or a restorable save.
/// It remains readable after subsequent Ticks, actor deletion, and successful Restore.
/// Capture on the world's thread; read the resulting snapshot on any thread.
/// </summary>
public sealed class LogicSnapshot
{
    private readonly LogicState[] states;
    private readonly LogicActorSnapshot[] actors;
    public long Tick { get; }
    public int Count => actors.Length;
    public LogicActorSnapshot[] Actors => (LogicActorSnapshot[])actors.Clone();

    internal LogicSnapshot(long tick, LogicState[] states, EcsEntityState[] entities)
    {
        Tick = tick;
        this.states = (LogicState[])states.Clone();
        actors = entities.OrderBy(entity => entity.Id)
            .Select(entity => new LogicActorSnapshot(this.states, entity)).ToArray();
    }

    public LogicActorSnapshot Get(string key)
    {
        LogicIdentity.Key(key);
        return Get(EntityId.Parse(LogicIdentity.Uuid("actor", key)));
    }

    public LogicActorSnapshot Get(EntityId id) => actors.FirstOrDefault(actor => actor.Id == id)
        ?? throw new LogicAuthoringException("LOGIC_ACTOR_UNKNOWN", id.ToString());

    /// <summary>Query captured actors by logical state; results are in stable EntityId order.</summary>
    public LogicActorSnapshot[] Query(params LogicState[] required)
    {
        ArgumentNullException.ThrowIfNull(required);
        if (required.Length > EcsWorld.MaximumSchemas)
            throw new LogicAuthoringException("LOGIC_QUERY_CAPACITY", "too many states");
        var unique = new HashSet<LogicState>();
        foreach (var state in required)
        {
            Validate(states, state);
            if (!unique.Add(state)) throw new LogicAuthoringException("LOGIC_QUERY_DUPLICATE", state.Key);
        }
        return actors.Where(actor => required.All(actor.Has)).ToArray();
    }

    internal static void Validate(LogicState[] registered, LogicState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!registered.Any(value => ReferenceEquals(value, state)))
            throw new LogicAuthoringException("LOGIC_STATE_OWNER", state.Key);
    }
}

/// <summary>A read-only actor value from one capture, not a live LogicActor handle.</summary>
public sealed class LogicActorSnapshot
{
    private readonly LogicState[] states;
    private readonly EcsComponent[] components;
    public EntityId Id { get; }
    public string Name { get; }

    internal LogicActorSnapshot(LogicState[] states, EcsEntityState entity)
    {
        this.states = states;
        Id = entity.Id; Name = entity.Name;
        // EcsComponent owns immutable field storage. Do not expose even the outer array.
        components = (EcsComponent[])entity.Components.Clone();
    }

    public bool Has(LogicState state)
    {
        LogicSnapshot.Validate(states, state);
        return components.Any(component => component.ComponentId == state.Id);
    }

    public T Read<T>(LogicField<T> field)
    {
        ArgumentNullException.ThrowIfNull(field);
        LogicSnapshot.Validate(states, field.State);
        var component = components.FirstOrDefault(value => value.ComponentId == field.State.Id)
            ?? throw new LogicAuthoringException("LOGIC_STATE_MISSING", field.State.Key);
        return field.Read(component);
    }
}
