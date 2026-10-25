using System.Collections.ObjectModel;
using System.Text;
using Engine.Contracts;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Gameplay.Scene;

public enum GameplayEventCategory { Custom, InputAction, Pointer, Ui, PhysicsTrigger, PhysicsContact }

/// <summary>Historical identity, not a capability to mutate a World. Scope is supplied by its event batch.
/// A missing Lifetime means an explicit UUID-only match; physics adapters always capture the full handle.</summary>
public readonly record struct GameplayEventEntity(EntityId Id, EcsEntityHandle? Lifetime = null)
{
    internal void Validate()
    { if (!Id.IsValid || Lifetime is { } h && (h.Index < 0 || h.Generation == 0)) throw new GameException("EVENT_ENTITY"); }
    internal bool Matches(GameplayEventEntity? actual) => actual is { } a && Id == a.Id && (Lifetime is null || Lifetime == a.Lifetime);
    public bool IsCurrent(MutableRigidSession session)
    { ArgumentNullException.ThrowIfNull(session); Validate(); return session.TryGetHandle(Id, out var handle) && (Lifetime is null || Lifetime == handle); }
}

public sealed record GameplayEvent(GameplayEventCategory Category, string Name, string Phase = "", long ValueRaw = 1,
    long SourceTick = 0, GameplayEventEntity? Source = null, GameplayEventEntity? Target = null)
{
    internal void Validate()
    {
        if (!Enum.IsDefined(Category) || SourceTick < 0) throw new GameException("EVENT_RECORD");
        GameplayEventNames.Name(Name); GameplayEventNames.Name(Phase, true); Source?.Validate(); Target?.Validate();
    }
}

/// <summary>Owned ordered facts for exactly one upcoming Logic tick. No implicit queue, dropping or consumption.
/// Retry this immutable batch after a failed Logic transaction; a committed tick cannot be submitted twice.</summary>
public sealed partial class GameplayEventBatch
{
    public const int MaximumEvents = 1024, MaximumBytes = 1_048_576;
    public long Tick { get; }
    public string Scope { get; }
    public ReadOnlyCollection<GameplayEvent> Events { get; }
    public GameplayEventBatch(long tick, string scope, IEnumerable<GameplayEvent>? events = null)
    {
        if (tick < 1) throw new GameException("EVENT_TICK"); GameplayEventNames.Scope(scope);
        var owned = (events ?? []).Take(MaximumEvents + 1).ToArray();
        if (owned.Length > MaximumEvents) throw new GameException("EVENT_CAPACITY");
        foreach (var item in owned) { if (item is null) throw new GameException("EVENT_RECORD"); item.Validate(); }
        Tick = tick; Scope = scope; Events = Array.AsReadOnly(owned);
    }
    public GameplayEventBatch Append(IEnumerable<GameplayEvent> events)
    { ArgumentNullException.ThrowIfNull(events); return new(Tick, Scope, Events.Concat(events)); }
    public long Count(GameplayEventFilter filter)
    { ArgumentNullException.ThrowIfNull(filter); return Events.LongCount(filter.Matches); }
    public long Sum(GameplayEventFilter filter)
    { ArgumentNullException.ThrowIfNull(filter); long sum = 0; foreach (var e in Events) if (filter.Matches(e)) sum = checked(sum + e.ValueRaw); return sum; }
}

internal static class GameplayEventNames
{
    internal static void Scope(string value)
    {
        if (value is null || value.Length is < 1 or > 80 || value.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_')))
            throw new GameException("EVENT_SCOPE");
    }
    internal static void Name(string value, bool empty = false)
    {
        if (value is null || value.Length > 128 || !empty && value.Length == 0 || value.Any(char.IsControl)) throw new GameException("EVENT_NAME");
        for (int i = 0; i < value.Length;) { if (!Rune.TryGetRuneAt(value, i, out var rune)) throw new GameException("EVENT_NAME"); i += rune.Utf16SequenceLength; }
    }
}
