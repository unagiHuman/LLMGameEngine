using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Simulation.Authoring;

/// <summary>Declare all state access. Version/configuration identify behavior for snapshot compatibility, not its machine code.</summary>
public sealed class LogicRuleContract
{
    private readonly LogicState[] reads, writes;
    public string Id { get; }
    public int Version { get; }
    public string Configuration { get; }
    public bool UsesRandom { get; }
    public LogicState[] Reads => (LogicState[])reads.Clone();
    public LogicState[] Writes => (LogicState[])writes.Clone();

    public LogicRuleContract(string id, int version, IEnumerable<LogicState>? reads = null,
        IEnumerable<LogicState>? writes = null, string configuration = "default", bool usesRandom = false)
    {
        LogicIdentity.Key(id);
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.Length is < 1 or > 512 || configuration.Any(char.IsControl))
            throw new LogicAuthoringException("LOGIC_CONFIGURATION", id);
        Id = id; Version = version; Configuration = configuration; UsesRandom = usesRandom;
        this.reads = Capture(reads); this.writes = Capture(writes);
    }

    private static LogicState[] Capture(IEnumerable<LogicState>? states)
    {
        var result = (states ?? []).Take(EcsWorld.MaximumSchemas + 1).ToArray();
        if (result.Length > EcsWorld.MaximumSchemas || result.Any(state => state is null)
            || result.Select(state => state.Key).Distinct(StringComparer.Ordinal).Count() != result.Length)
            throw new LogicAuthoringException("LOGIC_STATE_ACCESS", "duplicate, null, or excessive state declarations");
        return result.OrderBy(state => state.Key, StringComparer.Ordinal).ToArray();
    }
}

public interface ILogicRule
{
    LogicRuleContract Contract { get; }
    void Execute(LogicFrame frame);
}

/// <summary>The same extension contract is used for built-in rules and game-owned implementations.</summary>
public sealed class LogicRule : ILogicRule
{
    private readonly Action<LogicFrame> execute;
    public LogicRuleContract Contract { get; }
    public LogicRule(LogicRuleContract contract, Action<LogicFrame> execute)
    {
        ArgumentNullException.ThrowIfNull(contract); ArgumentNullException.ThrowIfNull(execute);
        Contract = contract; this.execute = execute;
    }
    public void Execute(LogicFrame frame) => execute(frame);
}

public static class LogicRules
{
    /// <summary>Add an authored amount once per Tick; amount and target must use compatible units. This is not a physics solver.</summary>
    public static ILogicRule AddPerTick(LogicField<long> target, LogicField<long> amount)
    {
        ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(amount);
        var query = new[] { target.State, amount.State }.Distinct().ToArray();
        return new LogicRule(new("engine.add-per-tick", 1, reads: query, writes: [target.State],
            configuration: target.State.Key + "/" + target.Key + "+=" + amount.State.Key + "/" + amount.Key), frame =>
        {
            foreach (var actor in frame.Query(query)) actor.Write(target, checked(actor.Read(target) + actor.Read(amount)));
        });
    }
}

/// <summary>A bounded, explicit composition of rules. Build snapshots slot bindings; Use replaces a slot, never adds a second writer.</summary>
public sealed class LogicRecipe
{
    private readonly LogicState[] states;
    private readonly Dictionary<string, LogicRuleBinding> slots = new(StringComparer.Ordinal);

    public LogicRecipe(params LogicState[] states)
    {
        ArgumentNullException.ThrowIfNull(states);
        this.states = (LogicState[])states.Clone();
        if (states.Length is < 1 or > EcsWorld.MaximumSchemas || states.Any(state => state is null)
            || states.Select(state => state.Key).Distinct(StringComparer.Ordinal).Count() != states.Length)
            throw new LogicAuthoringException("LOGIC_STATES", "register unique state declarations");
    }

    /// <summary>Replacing an existing slot preserves its dependencies unless after is explicitly supplied.</summary>
    public LogicRecipe Use(string slot, ILogicRule rule, IEnumerable<string>? after = null)
    {
        LogicIdentity.Key(slot); ArgumentNullException.ThrowIfNull(rule);
        LogicRuleContract contract = rule.Contract ?? throw new LogicAuthoringException("LOGIC_RULE_CONTRACT", slot);
        foreach (var state in contract.Reads.Concat(contract.Writes)) Validate(state);
        if (!slots.ContainsKey(slot) && slots.Count >= EcsWorld.MaximumSystems)
            throw new LogicAuthoringException("LOGIC_RULE_CAPACITY", slot);
        string[] dependencies = after is null
            ? slots.TryGetValue(slot, out var previous) ? (string[])previous.After.Clone() : []
            : after.Take(EcsWorld.MaximumSystems + 1).ToArray();
        if (dependencies.Length > EcsWorld.MaximumSystems || dependencies.Any(value => value is null)
            || dependencies.Distinct(StringComparer.Ordinal).Count() != dependencies.Length)
            throw new LogicAuthoringException("LOGIC_DEPENDENCIES", slot);
        foreach (string dependency in dependencies) LogicIdentity.Key(dependency);
        slots[slot] = new(slot, rule, contract, dependencies.Order(StringComparer.Ordinal).ToArray());
        return this;
    }

    public LogicRecipe Remove(string slot)
    {
        LogicIdentity.Key(slot);
        if (!slots.Remove(slot)) throw new LogicAuthoringException("LOGIC_SLOT_UNKNOWN", slot);
        return this;
    }

    public LogicWorld Build(ulong seed = 1) => new(states, Compile(), seed);

    public LogicCatalog Describe()
    {
        var ordered = Compile();
        return new(1, states.OrderBy(state => state.Key, StringComparer.Ordinal).Select(state => state.Describe()).ToArray(),
            ordered.Select(binding => new LogicRuleDescription(binding.Slot, binding.Contract.Id, binding.Contract.Version,
                binding.Contract.Configuration, binding.Contract.Reads.Select(state => state.Key).ToArray(),
                binding.Contract.Writes.Select(state => state.Key).ToArray(), (string[])binding.After.Clone(), binding.Contract.UsesRandom)).ToArray());
    }

    internal void Validate(LogicState state)
    {
        if (!states.Any(registered => ReferenceEquals(registered, state)))
            throw new LogicAuthoringException("LOGIC_STATE_OWNER", state.Key);
    }

    private LogicRuleBinding[] Compile()
    {
        var orderedKeys = slots.Keys.Order(StringComparer.Ordinal).ToArray();
        int count = orderedKeys.Length;
        var indices = orderedKeys.Select((key, index) => (key, index)).ToDictionary(pair => pair.key, pair => pair.index, StringComparer.Ordinal);
        var reach = new bool[count, count];
        foreach (var binding in slots.Values)
            foreach (string dependency in binding.After)
            {
                if (!indices.TryGetValue(dependency, out int before))
                    throw new LogicAuthoringException("LOGIC_DEPENDENCY_UNKNOWN", binding.Slot + " <- " + dependency);
                reach[before, indices[binding.Slot]] = true;
            }
        for (int k = 0; k < count; k++)
            for (int i = 0; i < count; i++)
                for (int j = 0; j < count; j++) reach[i, j] |= reach[i, k] && reach[k, j];
        for (int i = 0; i < count; i++)
            if (reach[i, i]) throw new LogicAuthoringException("LOGIC_DEPENDENCY_CYCLE", orderedKeys[i]);
        for (int i = 0; i < count; i++)
            for (int j = i + 1; j < count; j++)
            {
                var a = slots[orderedKeys[i]].Contract; var b = slots[orderedKeys[j]].Contract;
                var hazards = a.Writes.Intersect(b.Reads.Concat(b.Writes)).Concat(b.Writes.Intersect(a.Reads)).ToArray();
                if (hazards.Length != 0 && !reach[i, j] && !reach[j, i])
                    throw new LogicAuthoringException("LOGIC_ACCESS_ORDER", orderedKeys[i] + " / " + orderedKeys[j] + " / " + hazards[0].Key);
            }
        // Stable Kahn ordering; independent slots do not depend on dictionary insertion order.
        var result = new List<LogicRuleBinding>();
        var completed = new HashSet<string>(StringComparer.Ordinal);
        while (result.Count < count)
        {
            string? next = orderedKeys.FirstOrDefault(key => !completed.Contains(key) && slots[key].After.All(completed.Contains));
            if (next is null) throw new LogicAuthoringException("LOGIC_DEPENDENCY_CYCLE", "recipe");
            completed.Add(next); result.Add(slots[next]);
        }
        return result.ToArray();
    }
}

internal sealed record LogicRuleBinding(string Slot, ILogicRule Rule, LogicRuleContract Contract, string[] After)
{
    // Keep rule version/configuration and explicit ordering in the existing ECS registry fingerprint.
    internal string SystemName
    {
        get
        {
            string identity = string.Join("\n", Slot, Contract.Id, Contract.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Contract.Configuration, string.Join(",", After));
            string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            return "logic-" + hash;
        }
    }
}

public sealed record LogicRuleDescription(string Slot, string Id, int Version, string Configuration,
    string[] Reads, string[] Writes, string[] After, bool UsesRandom);

/// <summary>A caller-owned snapshot, not a reflection-based claim to enumerate the entire SDK.</summary>
public sealed record LogicCatalog(int SchemaVersion, LogicStateDescription[] States, LogicRuleDescription[] Rules)
{
    public LogicRuleDescription[] FindRules(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Rules.Where(rule => rule.Slot.Contains(query, StringComparison.OrdinalIgnoreCase)
            || rule.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || rule.Reads.Concat(rule.Writes).Any(state => state.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    // Explicit encoding keeps this diagnostic path usable without reflection or dynamic code under AOT.
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", SchemaVersion);
            writer.WriteStartArray("states");
            foreach (var state in States)
            {
                writer.WriteStartObject(); writer.WriteString("key", state.Key); writer.WriteNumber("version", state.Version);
                writer.WriteStartArray("fields");
                foreach (var field in state.Fields)
                {
                    writer.WriteStartObject(); writer.WriteString("key", field.Key); writer.WriteString("kind", field.Kind);
                    writer.WriteString("initial", field.Initial); writer.WriteString("unit", field.Unit);
                    writer.WriteString("minimum", field.Minimum); writer.WriteString("maximum", field.Maximum);
                    writer.WriteNumber("maximumLength", field.MaximumLength); writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("rules");
            foreach (var rule in Rules)
            {
                writer.WriteStartObject(); writer.WriteString("slot", rule.Slot); writer.WriteString("id", rule.Id);
                writer.WriteNumber("version", rule.Version); writer.WriteString("configuration", rule.Configuration);
                writer.WriteBoolean("usesRandom", rule.UsesRandom);
                Strings(writer, "reads", rule.Reads); Strings(writer, "writes", rule.Writes); Strings(writer, "after", rule.After);
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Strings(Utf8JsonWriter writer, string name, IEnumerable<string> values)
    { writer.WriteStartArray(name); foreach (string value in values) writer.WriteStringValue(value); writer.WriteEndArray(); }
}
