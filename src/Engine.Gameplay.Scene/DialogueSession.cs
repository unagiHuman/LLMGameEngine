using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay.Scene;

/// <summary>Single writer; each explicit transition stages all branches/actions before publishing. External effects belong to the game candidate.</summary>
public sealed partial class DialogueSession
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool busy;
    private readonly DialogueSettings settings;
    private readonly string scope;
    private long epoch, remainder;
    private int node = -1, revealed;
    private Dictionary<string, DialogueValue> variables;
    private HashSet<string> emitted = new(StringComparer.Ordinal);
    public DialogueScript Script { get; }
    public GameplayEventEntity Speaker { get; }
    public GameplayEventEntity Listener { get; }
    public DialogueStatus Status { get; private set; }
    public long Revision { get; private set; }
    public bool Paused { get; private set; }
    public DialogueSession(string scope, DialogueScript script, GameplayEventEntity speaker, GameplayEventEntity listener, DialogueSettings? settings = null)
    {
        DialogueRules.Name(scope); ArgumentNullException.ThrowIfNull(script); InventoryRules.Owner(speaker); InventoryRules.Owner(listener); this.settings = settings ?? new();
        if (this.settings.CharactersPerSecond is < 0 or > 120 || this.settings.BranchBudget is < 1 or > 32) throw new GameException("DIALOGUE_SETTINGS");
        this.scope = scope; Script = script; Speaker = speaker; Listener = listener; variables = script.Variables.Where(v => !v.External).ToDictionary(v => v.Id, v => v.Initial, StringComparer.Ordinal);
    }
    public DialogueValue Value(string key) { Outside(); return variables.TryGetValue(key, out var value) ? value : throw new GameException("DIALOGUE_VARIABLE"); }
    public void Set(string key, DialogueValue value)
    { Outside(); if (Paused) throw new GameException("DIALOGUE_PAUSED"); if (!variables.ContainsKey(key)) throw new GameException("DIALOGUE_VARIABLE"); Script.VariableMap[key].Check(value); long next = checked(Revision + 1); variables[key] = value; Revision = next; }
    public void SetPaused(bool paused)
    { Outside(); if (Status != DialogueStatus.Active) throw new GameException("DIALOGUE_PHASE"); if (Paused == paused) return; long next = checked(Revision + 1); Paused = paused; Revision = next; }
    public void Step(Fix64 seconds)
    {
        Outside(); if (seconds.Raw < 0 || seconds.Raw > Fix64.Scale / 4) throw new GameException("DIALOGUE_STEP");
        if (Status != DialogueStatus.Active || Paused || seconds.Raw == 0 || revealed == Script.Nodes[node].TextElements.Length) return;
        long time = checked(seconds.Raw * settings.CharactersPerSecond + remainder); int count = Script.Nodes[node].TextElements.Length;
        revealed = (int)Math.Min(count, revealed + time / Fix64.Scale); remainder = revealed == count ? 0 : time % Fix64.Scale;
    }
    public DialogueView View(DialogueContext context)
    {
        Outside(); var values = Values(context); if (node < 0) return new(Status, Revision, "", "", "", "", true, Paused, Array.AsReadOnly(Array.Empty<DialogueChoiceView>())) { Epoch = epoch };
        var current = Script.Nodes[node]; bool complete = revealed == current.TextElements.Length;
        int end = complete ? current.Text.Length : current.TextElements[revealed];
        var choices = current.Choices.Select(c => (c, allowed: c.Condition?.Matches(values, context) ?? true)).Where(p => p.allowed || !p.c.HideWhenUnavailable)
            .Select(p => new DialogueChoiceView(new(this, p.c.Id, Revision, epoch), p.c.Text, p.allowed && complete && !Paused && Status == DialogueStatus.Active)).ToArray();
        return new(Status, Revision, current.Id, current.Speaker, current.Text[..end], current.Text, complete, Paused, Array.AsReadOnly(choices)) { Epoch = epoch };
    }
    public DialogueResult Start(DialogueContext context, Func<GameplayEventEntity, bool> isCurrent) => Transition(0, null, context, isCurrent);
    public DialogueResult Next(DialogueContext context, Func<GameplayEventEntity, bool> isCurrent) => Transition(1, null, context, isCurrent);
    public DialogueResult Choose(DialogueChoiceHandle choice, DialogueContext context, Func<GameplayEventEntity, bool> isCurrent) => Transition(2, choice, context, isCurrent);
    public DialogueResult Cancel() => Transition(3, null, new(), _ => true);
    private DialogueResult Transition(int op, DialogueChoiceHandle? choice, DialogueContext context, Func<GameplayEventEntity, bool> isCurrent)
    {
        Outside(); ArgumentNullException.ThrowIfNull(isCurrent); busy = true;
        try
        {
            var values = op == 3 ? new Dictionary<string, DialogueValue>(variables, StringComparer.Ordinal) : Values(context);
            if (op == 0 ? Status == DialogueStatus.Active : op == 3 ? Status is not DialogueStatus.Active and not DialogueStatus.Completed : Status != DialogueStatus.Active) throw new GameException("DIALOGUE_PHASE");
            if (op != 3 && Paused) throw new GameException("DIALOGUE_PAUSED");
            if (op != 3 && (!isCurrent(Speaker) || !isCurrent(Listener))) throw new GameException("DIALOGUE_STALE_ACTOR");
            int at = node, visible = revealed; long clock = remainder, revision = checked(Revision + 1); var nextVariables = new Dictionary<string, DialogueValue>(variables, StringComparer.Ordinal); var once = new HashSet<string>(emitted, StringComparer.Ordinal); var events = new List<GameplayEvent>(); int visited = 0; var status = Status;
            if (op == 3) { status = DialogueStatus.Cancelled; at = -1; visible = 0; clock = 0; Event("dialogue.cancelled", ""); }
            else if (op == 0) { Event("dialogue.started", Script.Id); Enter(Script.Entry); }
            else if (op == 1)
            {
                var current = Script.Nodes[at]; if (visible != current.TextElements.Length) { visible = current.TextElements.Length; clock = 0; Event("dialogue.revealed", current.Id); }
                else { if (current.Kind != DialogueNodeKind.Line) throw new GameException("DIALOGUE_CHOICE_REQUIRED"); Enter(current.Next); }
            }
            else
            {
                if (choice is null || !ReferenceEquals(choice.Owner, this) || choice.Revision != Revision || choice.Epoch != epoch) throw new GameException("DIALOGUE_STALE_CHOICE");
                var current = Script.Nodes[at]; if (current.Kind != DialogueNodeKind.Choice || visible != current.TextElements.Length) throw new GameException("DIALOGUE_CHOICE_REQUIRED");
                var selected = current.Choices.SingleOrDefault(c => c.Id == choice.Id) ?? throw new GameException("DIALOGUE_STALE_CHOICE");
                if (!(selected.Condition?.Matches(values, context) ?? true)) throw new GameException("DIALOGUE_CHOICE_DISABLED");
                Event("dialogue.choice", selected.Id); Actions(selected.Actions); Enter(selected.Next);
            }
            var result = new DialogueResult(revision, events, visited);
            variables = nextVariables; emitted = once; Status = status; node = at; revealed = visible; remainder = clock; Revision = revision; if (op == 3) Paused = false; return result;
            void Event(string name, string phase, long raw = 1) => events.Add(new(GameplayEventCategory.Custom, name, phase, raw, Source: Speaker, Target: Listener));
            void Actions(IEnumerable<DialogueAction> actions)
            {
                foreach (var action in actions)
                {
                    if (action.Kind == DialogueActionKind.Signal) { if (!action.Once || once.Add(action.Key)) Event("dialogue.signal", action.Key, action.Value.Raw); continue; }
                    var d = Script.VariableMap[action.Key]; var value = action.Kind == DialogueActionKind.Set ? action.Value : DialogueValue.Int(checked(nextVariables[action.Key].Raw + action.Value.Raw)); d.Check(value); nextVariables[action.Key] = value; values[action.Key] = value;
                }
            }
            void Enter(string id)
            {
                while (true)
                {
                    if (++visited > settings.BranchBudget) throw new GameException("DIALOGUE_BRANCH_BUDGET"); at = Script.Indices[id]; var current = Script.Nodes[at]; Actions(current.Actions); Event("dialogue.entered", current.Id);
                    if (current.Kind == DialogueNodeKind.Branch) { id = current.Branches.FirstOrDefault(b => b.Condition.Matches(values, context))?.Next ?? current.Next; continue; }
                    status = current.Kind == DialogueNodeKind.End ? DialogueStatus.Completed : DialogueStatus.Active;
                    visible = settings.CharactersPerSecond == 0 || status == DialogueStatus.Completed ? current.TextElements.Length : 0; clock = 0;
                    if (status == DialogueStatus.Completed) Event("dialogue.completed", current.Id); return;
                }
            }
        }
        finally { busy = false; }
    }
    private Dictionary<string, DialogueValue> Values(DialogueContext context)
    {
        ArgumentNullException.ThrowIfNull(context); var result = new Dictionary<string, DialogueValue>(variables, StringComparer.Ordinal);
        if (context.Values.Count != Script.Variables.Count(v => v.External)) throw new GameException("DIALOGUE_CONTEXT");
        foreach (var p in context.Values) { if (!Script.VariableMap.TryGetValue(p.Key, out var d) || !d.External) throw new GameException("DIALOGUE_CONTEXT"); d.Check(p.Value); result.Add(p.Key, p.Value); } return result;
    }
    private void Outside() { if (thread != Environment.CurrentManagedThreadId) throw new GameException("DIALOGUE_THREAD"); if (busy) throw new GameException("DIALOGUE_REENTRANCY"); }
}
