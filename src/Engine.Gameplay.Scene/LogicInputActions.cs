using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

public enum InputActionSignal { Active, Pressed, Released, Cancelled }

/// <summary>Maps arbitrary actions and derived pointer events to one existing, atomic Logic input batch.
/// Rebuild mappings after restoring a world: captured actor references intentionally expire.</summary>
public sealed class LogicInputActions
{
    private readonly LogicWorld world;
    private readonly List<Func<LogicInputBatch, InputActionSnapshot, IReadOnlyList<PointerInteractionEvent>, LogicInputBatch>> writes = [];
    public LogicInputActions(LogicWorld world) => this.world = world ?? throw new ArgumentNullException(nameof(world));
    public int Count => writes.Count;
    /// <summary>ValueRaw is signed Q32.32, including Delta actions' original input units.</summary>
    public LogicInputActions BindRaw(string action, LogicActor actor, LogicField<long> field)
        => Add((batch, snapshot, _) => batch.With(actor, field, State(snapshot, action).ValueRaw), action, actor, field);
    public LogicInputActions BindBoolean(string action, LogicActor actor, LogicField<bool> field, InputActionSignal signal = InputActionSignal.Active)
    {
        if (!Enum.IsDefined(signal)) throw new GameException("ACTION_LOGIC_SIGNAL");
        return Add((batch, snapshot, _) =>
        {
            var state = State(snapshot, action);
            bool value = signal switch { InputActionSignal.Active => state.Active, InputActionSignal.Pressed => state.Pressed,
                InputActionSignal.Released => state.Released, InputActionSignal.Cancelled => state.Cancelled, _ => false };
            return batch.With(actor, field, value);
        }, action, actor, field);
    }
    /// <summary>Preserves multiple events in a frame. A filter must be pure; no game state is published while constructing a batch.</summary>
    public LogicInputActions BindPointerCount(PointerInteractionKind kind, LogicActor actor, LogicField<long> field,
        Predicate<PointerInteractionEvent>? filter = null)
    {
        if (!Enum.IsDefined(kind)) throw new GameException("ACTION_LOGIC_POINTER_KIND");
        return Add((batch, _, pointers) => batch.With(actor, field, pointers.LongCount(p => p.Kind == kind && (filter is null || filter(p)))),
            "pointer", actor, field);
    }
    public LogicInputBatch CreateInput(InputActionSnapshot snapshot, IReadOnlyList<PointerInteractionEvent>? pointerEvents = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var batch = world.CreateInput();
        foreach (var write in writes) batch = write(batch, snapshot, pointerEvents ?? []);
        return batch;
    }
    private LogicInputActions Add<T>(Func<LogicInputBatch, InputActionSnapshot, IReadOnlyList<PointerInteractionEvent>, LogicInputBatch> write,
        string action, LogicActor actor, LogicField<T> field)
    {
        ArgumentNullException.ThrowIfNull(actor); ArgumentNullException.ThrowIfNull(field);
        if (string.IsNullOrWhiteSpace(action) || action.Length > 128 || action.Any(char.IsControl)) throw new GameException("ACTION_LOGIC_NAME");
        if (writes.Count >= LogicInputBatch.MaximumWrites) throw new GameException("ACTION_LOGIC_LIMIT");
        writes.Add(write); return this;
    }
    private static InputActionState State(InputActionSnapshot snapshot, string action)
        => snapshot.Actions.TryGetValue(action, out var value) ? value : throw new GameException("ACTION_LOGIC_UNKNOWN");
}
