using System.Numerics;
using Engine.Assets;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public sealed record DialoguePanelSettings(int Width = 780, int TextHeight = 80, int ChoiceHeight = 40, int FontSize = 18);
public enum DialogueUiCommandKind { Next, Choose, Close }
public sealed record DialogueUiCommand(DialogueUiCommandKind Kind, DialogueChoiceHandle? Choice = null);

/// <summary>Native text and actual UiDocument buttons. Refresh cancels held input when the presented decision changes.</summary>
public sealed class DialoguePanel
{
    private readonly UiDocument document;
    private readonly TextAssetCache cache;
    private readonly DialoguePanelSettings settings;
    private readonly UiWidgetHandle root, speaker, text, next;
    private readonly UiWidgetHandle[] choices;
    private DialogueView? view;
    private string stamp = "";
    public DialoguePanel(UiDocument document, string id, TextAssetCache? cache = null, DialoguePanelSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(document); DialogueRules.Name(id); this.document = document; this.cache = cache ?? new(); this.settings = settings ?? new(); var s = this.settings;
        if (s.Width is < 320 or > 1000 || s.TextHeight is < 40 or > 200 || s.ChoiceHeight is < 36 or > 64 || s.FontSize is < 12 or > 24) throw new GameException("DIALOGUE_PANEL_SETTINGS");
        root = document.AddPanel(id, Transform(150), new(.015f, .025f, .04f, .96f), blocksInput: true);
        speaker = document.AddImage(id + ".speaker", UiRectTransform.Fixed(16, 8, s.Width - 32, 36), Blank(), root);
        text = document.AddImage(id + ".text", UiRectTransform.Fixed(16, 48, s.Width - 32, s.TextHeight), Blank(), root);
        var style = new UiButtonStyle { Padding = new(8, 5) };
        next = document.AddButton(id + ".next", UiRectTransform.Fixed(16, 56 + s.TextHeight, s.Width - 32, s.ChoiceHeight), parent: root, style: style);
        choices = Enumerable.Range(0, 8).Select(i => document.AddButton(id + ".choice" + i, UiRectTransform.Fixed(16, 56 + s.TextHeight + i * (s.ChoiceHeight + 4), s.Width - 32, s.ChoiceHeight), parent: root, style: style, tabIndex: i)).ToArray();
        document.SetVisible(root, false);
        Texture2DAsset Blank() => new(1, 1, [0, 0, 0, 0]);
    }
    private UiRectTransform Transform(int height) => UiRectTransform.Anchored(new(.5f, 1), new(.5f, 1), new(settings.Width, height), new(0, -16));
    public void Refresh(DialogueView current, UiInteraction interaction)
    {
        ArgumentNullException.ThrowIfNull(current); ArgumentNullException.ThrowIfNull(interaction); if (current.Choices.Count > 8) throw new GameException("DIALOGUE_PANEL_CHOICES");
        Texture2DAsset? Cook(string value, int height) => value.Length == 0 ? null : cache.GetOrCook(value, new(FontSize: settings.FontSize, Width: settings.Width - 48, Height: height, Padding: 0)).Texture;
        // All layout/cooking errors happen before changing the accepted UI or its input ownership.
        var title = Cook(current.Speaker, 36); var paragraph = Cook(current.Text, settings.TextHeight);
        var labels = current.Choices.Select((c, i) => Cook((i + 1) + ": " + c.Text, settings.ChoiceHeight - 10)).ToArray();
        var nextLabel = Cook(current.Status == DialogueStatus.Completed ? "閉じる" : current.Revealed ? "次へ" : "全文表示", settings.ChoiceHeight - 10);
        string identity = current.Status + ":" + current.Revision + ":" + current.Epoch + ":" + current.Node + ":" + string.Join('|', current.Choices.Select(c => c.Handle.Id + "/" + c.Enabled));
        if (identity != stamp) interaction.CancelAll();
        bool active = current.Status is DialogueStatus.Active or DialogueStatus.Completed;
        document.SetVisible(root, active); document.SetImage(speaker, title); document.SetImage(text, paragraph);
        bool deciding = current.Choices.Count > 0;
        for (int i = 0; i < choices.Length; i++) { document.SetVisible(choices[i], deciding && i < labels.Length); if (i < labels.Length) { document.SetImage(choices[i], labels[i]); document.SetEnabled(choices[i], current.Choices[i].Enabled); } }
        bool showNext = !deciding || !current.Revealed;
        document.SetVisible(next, showNext); document.SetEnabled(next, !current.Paused); document.SetImage(next, nextLabel);
        // While revealing a Choice, keep its buttons hidden so the reveal button is the sole input target.
        if (!current.Revealed) foreach (var button in choices) document.SetVisible(button, false);
        int rows = current.Revealed && deciding ? labels.Length : 1;
        document.SetTransform(root, Transform(64 + settings.TextHeight + rows * (settings.ChoiceHeight + 4)));
        view = current; stamp = identity;
    }
    public DialogueUiCommand? Resolve(IEnumerable<UiEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events); if (view is null || view.Paused || view.Status is not DialogueStatus.Active and not DialogueStatus.Completed) return null;
        foreach (var e in events)
        {
            if (e.Kind != UiEventKind.Activated) continue;
            if (e.Target == next && (view.Choices.Count == 0 || !view.Revealed)) return new(view.Status == DialogueStatus.Completed ? DialogueUiCommandKind.Close : DialogueUiCommandKind.Next);
            int index = Array.IndexOf(choices, e.Target); if (index >= 0 && index < view.Choices.Count && view.Choices[index].Enabled) return new(DialogueUiCommandKind.Choose, view.Choices[index].Handle);
        }
        return null;
    }
}
