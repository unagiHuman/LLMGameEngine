using System.Collections.ObjectModel;

namespace Engine.Gameplay.Scene;

public sealed class DialogueScript
{
    public string Id { get; }
    public string Entry { get; }
    public string Fingerprint { get; }
    public ReadOnlyCollection<DialogueNode> Nodes { get; }
    public ReadOnlyCollection<DialogueVariable> Variables { get; }
    internal Dictionary<string, DialogueVariable> VariableMap { get; }
    internal Dictionary<string, int> Indices { get; }
    internal HashSet<string> OnceSignals { get; }
    public DialogueScript(string id, string entry, IEnumerable<DialogueNode> nodes, IEnumerable<DialogueVariable>? variables = null)
    {
        DialogueRules.Name(id); DialogueRules.Name(entry); ArgumentNullException.ThrowIfNull(nodes); var n = nodes.Take(129).ToArray(); var v = (variables ?? []).Take(65).ToArray();
        if (n.Length is < 1 or > 128 || v.Length > 64 || n.Any(x => x is null) || v.Any(x => x is null)
            || n.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != n.Length || v.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != v.Length) throw new GameException("DIALOGUE_SCRIPT");
        Id = id; Entry = entry; Nodes = Array.AsReadOnly(n.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray()); Variables = Array.AsReadOnly(v.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray());
        Indices = Nodes.Select((node, index) => (node.Id, index)).ToDictionary(x => x.Id, x => x.index, StringComparer.Ordinal); VariableMap = Variables.ToDictionary(x => x.Id, StringComparer.Ordinal); OnceSignals = new(StringComparer.Ordinal); Target(entry);
        foreach (var node in Nodes)
        {
            if (node.Kind != DialogueNodeKind.End) Target(node.Next); Actions(node.Actions);
            foreach (var c in node.Choices) { Target(c.Next); c.Condition?.Validate(VariableMap); Actions(c.Actions); }
            foreach (var b in node.Branches) { Target(b.Next); b.Condition.Validate(VariableMap); }
        }
        if (OnceSignals.Count > 128) throw new GameException("DIALOGUE_SIGNALS");
        Fingerprint = SpawnCodec.Hash(w =>
        {
            w.Write(Id); w.Write(Entry); w.Write(Variables.Count);
            foreach (var x in Variables) { w.Write(x.Id); w.Write((int)x.Initial.Kind); w.Write(x.Initial.Raw); w.Write(x.Minimum); w.Write(x.Maximum); w.Write(x.External); }
            w.Write(Nodes.Count);
            foreach (var node in Nodes)
            {
                w.Write(node.Id); w.Write((int)node.Kind); w.Write(node.Speaker); w.Write(node.Text); w.Write(node.Next); WriteActions(node.Actions);
                w.Write(node.Choices.Count); foreach (var c in node.Choices) { w.Write(c.Id); w.Write(c.Text); w.Write(c.Next); w.Write(c.Condition?.Fingerprint ?? ""); w.Write(c.HideWhenUnavailable); WriteActions(c.Actions); }
                w.Write(node.Branches.Count); foreach (var b in node.Branches) { w.Write(b.Next); w.Write(b.Condition.Fingerprint); }
            }
            void WriteActions(IEnumerable<DialogueAction> a) { w.Write(a.Count()); foreach (var action in a) { w.Write((int)action.Kind); w.Write(action.Key); w.Write((int)action.Value.Kind); w.Write(action.Value.Raw); w.Write(action.Once); } }
        });
        void Target(string target) { if (!Indices.ContainsKey(target)) throw new GameException("DIALOGUE_TARGET"); }
        void Actions(IEnumerable<DialogueAction> actions)
        {
            foreach (var action in actions)
            {
                if (action.Kind == DialogueActionKind.Signal) { if (action.Once) OnceSignals.Add(action.Key); continue; }
                if (!VariableMap.TryGetValue(action.Key, out var d) || d.External || action.Value.Kind != d.Initial.Kind) throw new GameException("DIALOGUE_ACTION_TYPE");
                if (action.Kind == DialogueActionKind.Add) { if (d.Initial.Kind != DialogueValueKind.Integer) throw new GameException("DIALOGUE_ACTION_TYPE"); }
                else d.Check(action.Value);
            }
        }
    }
}
