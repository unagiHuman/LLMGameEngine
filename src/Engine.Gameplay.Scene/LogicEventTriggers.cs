using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

/// <summary>Pure event-to-input mapping. No events are consumed while constructing an atomic Logic batch.
/// Rebuild bindings after Restore, because captured LogicActors intentionally expire.</summary>
public sealed class LogicEventBindings
{
    private readonly LogicWorld world;
    private readonly string scope;
    private readonly List<Func<LogicInputBatch, GameplayEventBatch, LogicInputBatch>> writes = [];
    public int Count => writes.Count;
    public LogicEventBindings(LogicWorld world, string scope)
    { this.world = world ?? throw new ArgumentNullException(nameof(world)); GameplayEventNames.Scope(scope); this.scope = scope; }
    public LogicEventBindings BindCount(GameplayEventFilter filter, LogicActor actor, LogicField<long> field)
    { ArgumentNullException.ThrowIfNull(filter); return Add((b, e) => b.With(actor, field, e.Count(filter)), actor, field); }
    public LogicEventBindings BindSum(GameplayEventFilter filter, LogicActor actor, LogicField<long> field)
    { ArgumentNullException.ThrowIfNull(filter); return Add((b, e) => b.With(actor, field, e.Sum(filter)), actor, field); }
    public LogicEventBindings BindAny(GameplayEventFilter filter, LogicActor actor, LogicField<bool> field)
        => BindCondition(new(filter), actor, field);
    public LogicEventBindings BindCondition(GameplayEventCondition condition, LogicActor actor, LogicField<bool> field)
    { ArgumentNullException.ThrowIfNull(condition); return Add((b, e) => b.With(actor, field, condition.Matches(e)), actor, field); }
    public LogicEventBindings Bind(LogicEventTrigger trigger, LogicActor actor)
    { ArgumentNullException.ThrowIfNull(trigger); return BindCondition(trigger.Condition, actor, trigger.Pending); }
    private LogicEventBindings Add<T>(Func<LogicInputBatch, GameplayEventBatch, LogicInputBatch> write, LogicActor actor, LogicField<T> field)
    {
        ArgumentNullException.ThrowIfNull(actor); ArgumentNullException.ThrowIfNull(field);
        if (writes.Count >= LogicInputBatch.MaximumWrites) throw new GameException("EVENT_BINDING_CAPACITY");
        writes.Add(write); return this;
    }
    public LogicInputBatch CreateInput(GameplayEventBatch events)
    {
        ArgumentNullException.ThrowIfNull(events); var batch = world.CreateInput();
        if (events.Scope != scope) throw new GameException("EVENT_SCOPE_MISMATCH");
        if (events.Tick != batch.Tick) throw new GameException("EVENT_TICK");
        foreach (var write in writes) batch = write(batch, events); return batch;
    }
}

/// <summary>One activation per satisfied tick. Once/cooldown/total live in the existing ECS snapshot.
/// Add State to a LogicRecipe, use Rule before consumers, spawn its State on any actor, then bind that actor.</summary>
public sealed class LogicEventTrigger
{
    public LogicState State { get; }
    public LogicField<bool> Pending { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> Matched { get; }
    public LogicField<bool> Fired { get; }
    public LogicField<long> Total { get; }
    public LogicField<long> LastFiredTick { get; }
    public GameplayEventCondition Condition { get; }
    public ILogicRule Rule { get; }
    public LogicEventTrigger(string key, GameplayEventCondition condition, bool once = false, long cooldownTicks = 0)
    {
        ArgumentNullException.ThrowIfNull(condition); if (cooldownTicks < 0) throw new GameException("EVENT_TRIGGER_SETTINGS");
        Condition = condition; State = new(key); Pending = State.Boolean("pending"); Enabled = State.Boolean("enabled", true);
        Matched = State.Boolean("matched"); Fired = State.Boolean("fired"); Total = State.Int64("total", minimum: 0); LastFiredTick = State.Int64("last", -1, minimum: -1);
        Rule = new LogicRule(new("engine.event-trigger", 1, reads: [State], writes: [State],
            configuration: "condition=" + condition.Fingerprint + ";once=" + (once ? "1" : "0") + ";cooldown=" + cooldownTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)), frame =>
        {
            foreach (var actor in frame.Query(State))
            {
                bool matched = actor.Read(Pending); long last = actor.Read(LastFiredTick);
                if (last >= frame.Tick) throw new GameException("EVENT_TRIGGER_CLOCK");
                bool fire = matched && actor.Read(Enabled) && (!once || last < 0) && (last < 0 || frame.Tick - last >= cooldownTicks);
                actor.Write(Pending, false); actor.Write(Matched, matched); actor.Write(Fired, fire);
                if (fire) { actor.Write(Total, checked(actor.Read(Total) + 1)); actor.Write(LastFiredTick, frame.Tick); }
            }
        });
    }
}
