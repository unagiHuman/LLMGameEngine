using Engine.Contracts;

namespace Engine.Simulation.Authoring;

/// <summary>
/// Immutable host input for exactly one upcoming Tick and one world lifetime.
/// Retain the returned batch, not its predecessor, when chaining With calls.
/// Unconsumed input is host-owned and is not included in LogicWorld.Save().
/// </summary>
public sealed class LogicInputBatch
{
    public const int MaximumWrites = EcsWorld.MaximumPendingCommands;
    private readonly LogicInputWrite[] writes;
    internal LogicWorld Owner { get; }
    internal long Epoch { get; }
    internal ReadOnlySpan<LogicInputWrite> Writes => writes;
    public long Tick { get; }
    public int Count => writes.Length;

    internal LogicInputBatch(LogicWorld owner, long epoch, long tick, LogicInputWrite[] writes)
    { Owner = owner; Epoch = epoch; Tick = tick; this.writes = writes; }

    /// <summary>Add one typed field assignment; duplicate actor/field assignments are rejected.</summary>
    public LogicInputBatch With<T>(LogicActor actor, LogicField<T> field, T value)
        => Owner.AppendInput(this, actor, field, value);
}

internal sealed record LogicInputWrite(LogicActor Actor, LogicAssignment Assignment);

public sealed partial class LogicWorld
{
    /// <summary>Create an empty immutable batch for Tick + 1. Creating input does not change simulation state.</summary>
    public LogicInputBatch CreateInput()
    {
        Outside();
        if (ecs.Tick == long.MaxValue) throw new LogicAuthoringException("LOGIC_INPUT_TICK", "Tick overflow");
        return new(this, epoch, ecs.Tick + 1, []);
    }

    internal LogicInputBatch AppendInput<T>(LogicInputBatch input, LogicActor actor, LogicField<T> field, T value)
    {
        Outside(); ValidateInput(input); Check(actor);
        ArgumentNullException.ThrowIfNull(field); Validate(field.State);
        // Reject missing state now, and recheck all actor lifetimes again at Step.
        _ = ecs.GetComponent(actor.Id, field.State.Id);
        LogicAssignment assignment = field.Value(value);
        if (input.Count >= LogicInputBatch.MaximumWrites)
            throw new LogicAuthoringException("LOGIC_INPUT_CAPACITY", "too many field assignments");
        foreach (var write in input.Writes)
            if (write.Actor.Handle == actor.Handle && write.Assignment.Field.Id == assignment.Field.Id)
                throw new LogicAuthoringException("LOGIC_INPUT_DUPLICATE", field.State.Key + "." + field.Key);
        return new(this, epoch, input.Tick, [.. input.Writes, new LogicInputWrite(actor, assignment)]);
    }

    /// <summary>
    /// Apply host input before rules on an independent ECS candidate. Publish input, rule writes,
    /// RNG and Tick together only on success. A failed batch can be retried; a committed batch cannot.
    /// External side effects in rule implementations are not rolled back.
    /// </summary>
    public void Step(LogicInputBatch input)
    {
        Outside(); ValidateInput(input);
        var updates = PrepareInput(input);
        stepping = true;
        try
        {
            // Fork shares only accepted, immutable storage; mutations detach via existing ECS APIs.
            // Do not temporarily replace ecs or implement rollback by Restore (which expires handles).
            var candidate = ecs.Fork();
            if (updates.Length != 0) candidate.SetComponents(updates);
            candidate.Step(invocations);
            ecs = candidate;
        }
        finally { stepping = false; }
    }

    private void ValidateInput(LogicInputBatch input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!ReferenceEquals(input.Owner, this)) throw new LogicAuthoringException("LOGIC_INPUT_OWNER", "world");
        if (input.Epoch != epoch) throw new LogicAuthoringException("LOGIC_INPUT_EXPIRED", "world was restored");
        if (ecs.Tick == long.MaxValue || input.Tick != ecs.Tick + 1)
            throw new LogicAuthoringException("LOGIC_INPUT_TICK", "input is not for the next Tick");
    }

    private EcsComponentUpdate[] PrepareInput(LogicInputBatch input)
    {
        // Merge distinct field writes against the latest accepted component, once per actor/state.
        // This preserves fields not mentioned in input, including same-Tick host edits.
        var groups = new Dictionary<(EcsEntityHandle Handle, ComponentId Component), EcsFieldValue[]>();
        foreach (var write in input.Writes)
        {
            Check(write.Actor); Validate(write.Assignment.State);
            var key = (write.Actor.Handle, write.Assignment.State.Id);
            if (!groups.TryGetValue(key, out var fields))
            {
                fields = ecs.GetComponent(write.Actor.Id, write.Assignment.State.Id).Fields;
                groups.Add(key, fields);
            }
            int index = Array.FindIndex(fields, field => field.FieldId == write.Assignment.Field.Id);
            if (index < 0) throw new LogicAuthoringException("LOGIC_FIELD_OWNER", write.Assignment.State.Key);
            fields[index] = new(write.Assignment.Field.Id, write.Assignment.Value);
        }
        return groups.OrderBy(pair => pair.Key.Handle.Index).ThenBy(pair => pair.Key.Component)
            .Select(pair => new EcsComponentUpdate(pair.Key.Handle, new EcsComponent(pair.Key.Component, pair.Value))).ToArray();
    }
}
