using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Engine.Gameplay.Scene;

public enum DialogueValueKind { Boolean, Integer }
public readonly record struct DialogueValue
{
    public DialogueValueKind Kind { get; }
    public long Raw { get; }
    private DialogueValue(DialogueValueKind kind, long raw) { Kind = kind; Raw = raw; }
    public static DialogueValue Bool(bool value) => new(DialogueValueKind.Boolean, value ? 1 : 0);
    public static DialogueValue Int(long value) => new(DialogueValueKind.Integer, value);
}
public sealed class DialogueVariable
{
    public string Id { get; }
    public DialogueValue Initial { get; }
    public long Minimum { get; }
    public long Maximum { get; }
    public bool External { get; }
    private DialogueVariable(string id, DialogueValue initial, long min, long max, bool external)
    { DialogueRules.Name(id); if (min > max || initial.Raw < min || initial.Raw > max) throw new GameException("DIALOGUE_VARIABLE"); Id = id; Initial = initial; Minimum = min; Maximum = max; External = external; }
    public static DialogueVariable Bool(string id, bool initial = false, bool external = false) => new(id, DialogueValue.Bool(initial), 0, 1, external);
    public static DialogueVariable Int(string id, long initial = 0, long minimum = long.MinValue, long maximum = long.MaxValue, bool external = false) => new(id, DialogueValue.Int(initial), minimum, maximum, external);
    internal void Check(DialogueValue value) { if (value.Kind != Initial.Kind || value.Raw < Minimum || value.Raw > Maximum) throw new GameException("DIALOGUE_VALUE"); }
}
public enum DialogueNodeKind { Line, Choice, Branch, End }
public enum DialogueStatus { Idle, Active, Completed, Cancelled }
public sealed record DialogueSettings(int CharactersPerSecond = 30, int BranchBudget = 32);
public enum DialogueActionKind { Set, Add, Signal }
public sealed class DialogueAction
{
    public DialogueActionKind Kind { get; }
    public string Key { get; }
    public DialogueValue Value { get; }
    public bool Once { get; }
    private DialogueAction(DialogueActionKind kind, string key, DialogueValue value, bool once = false)
    { DialogueRules.Name(key); Kind = kind; Key = key; Value = value; Once = once; }
    public static DialogueAction Set(string key, DialogueValue value) => new(DialogueActionKind.Set, key, value);
    public static DialogueAction Add(string key, long amount) => new(DialogueActionKind.Add, key, DialogueValue.Int(amount));
    public static DialogueAction Emit(string signal, long value = 1, bool once = false) => new(DialogueActionKind.Signal, signal, DialogueValue.Int(value), once);
}
public sealed class DialogueChoice
{
    public string Id { get; }
    public string Text { get; }
    public string Next { get; }
    public DialogueCondition? Condition { get; }
    public bool HideWhenUnavailable { get; }
    public ReadOnlyCollection<DialogueAction> Actions { get; }
    public DialogueChoice(string id, string text, string next, DialogueCondition? condition = null, bool hideWhenUnavailable = false, IEnumerable<DialogueAction>? actions = null)
    { DialogueRules.Name(id); DialogueRules.Text(text, 512); DialogueRules.Name(next); Id = id; Text = text; Next = next; Condition = condition; HideWhenUnavailable = hideWhenUnavailable; Actions = DialogueRules.Actions(actions); }
}
public sealed record DialogueBranch(DialogueCondition Condition, string Next);
public sealed class DialogueNode
{
    public string Id { get; }
    public DialogueNodeKind Kind { get; }
    public string Speaker { get; }
    public string Text { get; }
    public string Next { get; }
    public ReadOnlyCollection<DialogueChoice> Choices { get; }
    public ReadOnlyCollection<DialogueBranch> Branches { get; }
    public ReadOnlyCollection<DialogueAction> Actions { get; }
    internal int[] TextElements { get; }
    private DialogueNode(string id, DialogueNodeKind kind, string speaker, string text, string next, IEnumerable<DialogueChoice>? choices, IEnumerable<DialogueBranch>? branches, IEnumerable<DialogueAction>? actions)
    {
        DialogueRules.Name(id); DialogueRules.Text(speaker, 128, true); DialogueRules.Text(text, 4096, true);
        if (kind != DialogueNodeKind.End) DialogueRules.Name(next);
        var c = (choices ?? []).Take(9).ToArray(); var b = (branches ?? []).Take(9).ToArray();
        if (c.Length > 8 || c.Any(v => v is null) || c.Select(v => v.Id).Distinct(StringComparer.Ordinal).Count() != c.Length || b.Length > 8 || b.Any(v => v is null || v.Condition is null)) throw new GameException("DIALOGUE_NODE");
        foreach (var branch in b) DialogueRules.Name(branch.Next);
        Id = id; Kind = kind; Speaker = speaker; Text = text; Next = next; Choices = Array.AsReadOnly(c); Branches = Array.AsReadOnly(b); Actions = DialogueRules.Actions(actions); TextElements = StringInfo.ParseCombiningCharacters(text);
    }
    public static DialogueNode Line(string id, string speaker, string text, string next, IEnumerable<DialogueAction>? actions = null) => new(id, DialogueNodeKind.Line, speaker, text, next, null, null, actions);
    public static DialogueNode Choice(string id, string speaker, string text, IEnumerable<DialogueChoice> choices, IEnumerable<DialogueAction>? actions = null)
    { ArgumentNullException.ThrowIfNull(choices); var n = new DialogueNode(id, DialogueNodeKind.Choice, speaker, text, id, choices, null, actions); if (n.Choices.Count == 0) throw new GameException("DIALOGUE_NODE"); return n; }
    public static DialogueNode Branch(string id, IEnumerable<DialogueBranch> branches, string fallback, IEnumerable<DialogueAction>? actions = null)
    { ArgumentNullException.ThrowIfNull(branches); return new(id, DialogueNodeKind.Branch, "", "", fallback, null, branches, actions); }
    public static DialogueNode End(string id, string speaker = "", string text = "", IEnumerable<DialogueAction>? actions = null) => new(id, DialogueNodeKind.End, speaker, text, "", null, null, actions);
}
public sealed class DialogueContext
{
    public IReadOnlyDictionary<string, DialogueValue> Values { get; }
    public GameplayEventBatch? Events { get; }
    public DialogueContext(IEnumerable<KeyValuePair<string, DialogueValue>>? values = null, GameplayEventBatch? events = null)
    {
        var owned = (values ?? []).Take(65).ToArray(); if (owned.Length > 64) throw new GameException("DIALOGUE_CONTEXT"); var map = new Dictionary<string, DialogueValue>(StringComparer.Ordinal);
        foreach (var v in owned) { DialogueRules.Name(v.Key); if (!map.TryAdd(v.Key, v.Value)) throw new GameException("DIALOGUE_CONTEXT"); }
        Values = new ReadOnlyDictionary<string, DialogueValue>(map); Events = events;
    }
}
public sealed class DialogueChoiceHandle
{
    public string Id { get; }
    internal DialogueSession Owner { get; }
    internal long Revision { get; }
    internal long Epoch { get; }
    internal DialogueChoiceHandle(DialogueSession owner, string id, long revision, long epoch) { Owner = owner; Id = id; Revision = revision; Epoch = epoch; }
}
public sealed record DialogueChoiceView(DialogueChoiceHandle Handle, string Text, bool Enabled);
public sealed record DialogueView(DialogueStatus Status, long Revision, string Node, string Speaker, string Text, string FullText,
    bool Revealed, bool Paused, ReadOnlyCollection<DialogueChoiceView> Choices)
{ internal long Epoch { get; init; } }
public sealed class DialogueResult
{
    public long Revision { get; }
    public ReadOnlyCollection<GameplayEvent> Events { get; }
    public int EnteredNodes { get; }
    internal DialogueResult(long revision, IEnumerable<GameplayEvent> events, int entered) { Revision = revision; Events = Array.AsReadOnly(events.ToArray()); EnteredNodes = entered; }
    public GameplayEventBatch ToEvents(long tick, string scope) => new(tick, scope, Events.Select(e => e with { SourceTick = tick }));
}
internal static class DialogueRules
{
    internal static void Name(string value) { if (string.IsNullOrEmpty(value) || value.Length > 64 || value.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))) throw new GameException("DIALOGUE_ID"); }
    internal static void Text(string value, int maximum, bool empty = false)
    {
        if (value is null || value.Length > maximum || !empty && value.Length == 0 || value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t')) throw new GameException("DIALOGUE_TEXT");
        try { _ = new UTF8Encoding(false, true).GetByteCount(value); } catch (EncoderFallbackException) { throw new GameException("DIALOGUE_TEXT"); }
    }
    internal static ReadOnlyCollection<DialogueAction> Actions(IEnumerable<DialogueAction>? actions)
    { var a = (actions ?? []).Take(9).ToArray(); if (a.Length > 8 || a.Any(v => v is null)) throw new GameException("DIALOGUE_ACTIONS"); return Array.AsReadOnly(a); }
}
