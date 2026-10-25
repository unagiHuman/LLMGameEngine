using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

/// <summary>Immutable predicates over one occurrence. All/Any/Not do not duplicate matching occurrences.</summary>
public sealed class GameplayEventFilter
{
    private readonly GameplayEventCategory? category;
    private readonly string? name, phase;
    private readonly GameplayEventEntity? source, target, involves;
    private readonly long minimum, maximum;
    private readonly int op;
    private readonly GameplayEventFilter[] children = [];
    internal int Nodes { get; } = 1;
    internal int Depth { get; } = 1;
    public string Fingerprint { get; }
    public GameplayEventFilter(GameplayEventCategory? category = null, string? name = null, string? phase = null,
        GameplayEventEntity? source = null, GameplayEventEntity? target = null, GameplayEventEntity? involves = null,
        long minimumRaw = long.MinValue, long maximumRaw = long.MaxValue)
    {
        if (category is { } c && !Enum.IsDefined(c) || minimumRaw > maximumRaw) throw new GameException("EVENT_FILTER");
        if (name is not null) GameplayEventNames.Name(name); if (phase is not null) GameplayEventNames.Name(phase, true);
        source?.Validate(); target?.Validate(); involves?.Validate();
        this.category = category; this.name = name; this.phase = phase; this.source = source; this.target = target; this.involves = involves; minimum = minimumRaw; maximum = maximumRaw;
        Fingerprint = Hash($"leaf|{(int?)category}|{Text(name)}|{Text(phase)}|{Entity(source)}|{Entity(target)}|{Entity(involves)}|{minimumRaw.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{maximumRaw.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    }
    private GameplayEventFilter(int op, GameplayEventFilter[] filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        if (filters.Length is < 1 or > 16 || filters.Any(f => f is null)) throw new GameException("EVENT_FILTER_COMPOSITION");
        children = (GameplayEventFilter[])filters.Clone(); this.op = op; Nodes = 1 + children.Sum(f => f.Nodes); Depth = 1 + children.Max(f => f.Depth);
        if (Nodes > 64 || Depth > 8) throw new GameException("EVENT_FILTER_COMPOSITION");
        Fingerprint = Hash(op.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + string.Join(':', children.Select(f => f.Fingerprint)));
    }
    public static GameplayEventFilter All(params GameplayEventFilter[] filters) => new(1, filters);
    public static GameplayEventFilter Any(params GameplayEventFilter[] filters) => new(2, filters);
    public static GameplayEventFilter Not(GameplayEventFilter filter) => new(3, [filter]);
    public bool Matches(GameplayEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return op switch
        {
            1 => children.All(f => f.Matches(value)), 2 => children.Any(f => f.Matches(value)), 3 => !children[0].Matches(value),
            _ => (category is null || value.Category == category) && (name is null || value.Name == name) && (phase is null || value.Phase == phase)
                && (source is null || source.Value.Matches(value.Source)) && (target is null || target.Value.Matches(value.Target))
                && (involves is null || involves.Value.Matches(value.Source) || involves.Value.Matches(value.Target)) && value.ValueRaw >= minimum && value.ValueRaw <= maximum
        };
    }
    private static string Text(string? value) => value is null ? "null" : value.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + value;
    private static string Entity(GameplayEventEntity? value) => value is null ? "null" : value.Value.Id + "/" + (value.Value.Lifetime is { } h ? h.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + h.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture) : "*");
    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>Conditions over the whole tick, e.g. Interact pressed AND a sensor Stay/Enter in the same batch.</summary>
public sealed class GameplayEventCondition
{
    private readonly GameplayEventFilter? filter;
    private readonly int minimum;
    private readonly int op;
    private readonly GameplayEventCondition[] children = [];
    private readonly int nodes, depth;
    public string Fingerprint { get; }
    public GameplayEventCondition(GameplayEventFilter filter, int minimumCount = 1)
    {
        ArgumentNullException.ThrowIfNull(filter); if (minimumCount is < 1 or > GameplayEventBatch.MaximumEvents) throw new GameException("EVENT_CONDITION");
        this.filter = filter; minimum = minimumCount; nodes = 1 + filter.Nodes; depth = 1 + filter.Depth;
        Fingerprint = GameplayEventFilter.Hash("has:" + minimumCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + filter.Fingerprint);
    }
    private GameplayEventCondition(int op, GameplayEventCondition[] conditions)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        if (conditions.Length is < 1 or > 16 || conditions.Any(c => c is null)) throw new GameException("EVENT_CONDITION");
        children = (GameplayEventCondition[])conditions.Clone(); this.op = op; nodes = 1 + children.Sum(c => c.nodes); depth = 1 + children.Max(c => c.depth);
        if (nodes > 128 || depth > 12) throw new GameException("EVENT_CONDITION");
        Fingerprint = GameplayEventFilter.Hash(op.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + string.Join(':', children.Select(c => c.Fingerprint)));
    }
    public static GameplayEventCondition All(params GameplayEventCondition[] conditions) => new(1, conditions);
    public static GameplayEventCondition Any(params GameplayEventCondition[] conditions) => new(2, conditions);
    public static GameplayEventCondition Not(GameplayEventCondition condition) => new(3, [condition]);
    public bool Matches(GameplayEventBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return op switch { 1 => children.All(c => c.Matches(batch)), 2 => children.Any(c => c.Matches(batch)), 3 => !children[0].Matches(batch), _ => batch.Count(filter!) >= minimum };
    }
}
