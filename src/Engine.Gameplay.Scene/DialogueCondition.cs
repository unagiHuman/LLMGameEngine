namespace Engine.Gameplay.Scene;

public enum DialogueComparison { Equal, NotEqual, Less, AtMost, Greater, AtLeast }
/// <summary>Immutable typed predicates. Missing event batches are unknown, including under Not.</summary>
public sealed class DialogueCondition
{
    private readonly int op;
    private readonly string key = "";
    private readonly DialogueValue value;
    private readonly DialogueComparison comparison;
    private readonly GameplayEventCondition? events;
    private readonly DialogueCondition[] children = [];
    private readonly int nodes = 1, depth = 1;
    public string Fingerprint { get; }
    private DialogueCondition(string key, DialogueValue value, DialogueComparison comparison)
    { DialogueRules.Name(key); if (!Enum.IsDefined(comparison)) throw new GameException("DIALOGUE_CONDITION"); this.key = key; this.value = value; this.comparison = comparison; Fingerprint = SpawnCodec.Hash(w => { w.Write(key); w.Write((int)value.Kind); w.Write(value.Raw); w.Write((int)comparison); }); }
    private DialogueCondition(GameplayEventCondition condition)
    { ArgumentNullException.ThrowIfNull(condition); op = 1; events = condition; Fingerprint = GameplayEventFilter.Hash("event:" + condition.Fingerprint); }
    private DialogueCondition(int op, DialogueCondition[] conditions)
    {
        ArgumentNullException.ThrowIfNull(conditions); if (conditions.Length is < 1 or > 16 || conditions.Any(c => c is null)) throw new GameException("DIALOGUE_CONDITION");
        this.op = op; children = conditions.ToArray(); nodes += children.Sum(c => c.nodes); depth += children.Max(c => c.depth); if (nodes > 128 || depth > 12) throw new GameException("DIALOGUE_CONDITION");
        Fingerprint = GameplayEventFilter.Hash(op + ":" + string.Join(':', children.Select(c => c.Fingerprint)));
    }
    public static DialogueCondition Bool(string key, bool expected = true) => new(key, DialogueValue.Bool(expected), DialogueComparison.Equal);
    public static DialogueCondition Int(string key, DialogueComparison comparison, long value) => new(key, DialogueValue.Int(value), comparison);
    public static DialogueCondition Event(GameplayEventCondition condition) => new(condition);
    public static DialogueCondition All(params DialogueCondition[] conditions) => new(2, conditions);
    public static DialogueCondition Any(params DialogueCondition[] conditions) => new(3, conditions);
    public static DialogueCondition Not(DialogueCondition condition) => new(4, [condition]);
    internal void Validate(IReadOnlyDictionary<string, DialogueVariable> variables)
    { if (op == 0 && (!variables.TryGetValue(key, out var variable) || variable.Initial.Kind != value.Kind)) throw new GameException("DIALOGUE_CONDITION_TYPE"); foreach (var c in children) c.Validate(variables); }
    internal bool Matches(IReadOnlyDictionary<string, DialogueValue> values, DialogueContext context) => Evaluate(values, context) == true;
    private bool? Evaluate(IReadOnlyDictionary<string, DialogueValue> values, DialogueContext context)
    {
        if (op == 1) return context.Events is { } batch ? events!.Matches(batch) : null;
        if (op == 4) return !children[0].Evaluate(values, context);
        if (op is 2 or 3)
        {
            var results = children.Select(c => c.Evaluate(values, context)).ToArray();
            if (op == 2) return results.Contains(false) ? false : results.Contains(null) ? null : true;
            return results.Contains(true) ? true : results.Contains(null) ? null : false;
        }
        long a = values[key].Raw, b = value.Raw;
        return comparison switch { DialogueComparison.Equal => a == b, DialogueComparison.NotEqual => a != b, DialogueComparison.Less => a < b, DialogueComparison.AtMost => a <= b, DialogueComparison.Greater => a > b, DialogueComparison.AtLeast => a >= b, _ => false };
    }
}
