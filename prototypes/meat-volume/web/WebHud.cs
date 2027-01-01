using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using MeatVolumePrototype;

// Publish the same controls and projected food anchors used by the game.
// Cache values only. A retained button must never keep an old scene or delegate alive.
internal static unsafe class WebHud
{
    private readonly record struct Button(ControlId Id, UiBounds Bounds, string Text, string? Reason, ControlStyle Style, int Flags, int Forest);
    private readonly record struct Label(string? Text, Vector2 Anchor, int Value);
    private static readonly List<Button> buttons = [];
    private static readonly List<MeatFireView.Label> cards = [];
    private static readonly Label[] labels = new Label[10];
    private static int count, timers, visible;
    private static int lastFont;

    [DllImport("__Internal", EntryPoint = "web_hud_button")]
    private static extern void SetButton(int slot, int action, int style, int flags, int forest,
        float x, float y, float width, float height, char* name, int length, char* reason, int size);
    [DllImport("__Internal", EntryPoint = "web_hud_label")]
    private static extern void SetLabel(int slot, char* text, int length, float x, float y, int value);
    [DllImport("__Internal", EntryPoint = "web_hud_timer")]
    private static extern void SetTimer(int slot, float x, float y, float width, float height,
        float tipX, float tipY, int selected, int mood, float at, float* ends, int segments,
        char* state, int length, char* time, int size, int font);
    [DllImport("__Internal", EntryPoint = "web_hud_trim")]
    private static extern void Trim(int buttons, int timers);

    internal static void Begin() => count = timers = visible = 0;

    internal static void End()
    {
        for (int i = 0; i < labels.Length; i++)
            if ((visible & (1 << i)) == 0 && labels[i].Text != null) Write(i, null);
        if (buttons.Count == count && cards.Count == timers) return;
        buttons.RemoveRange(count, buttons.Count - count);
        cards.RemoveRange(timers, cards.Count - timers);
        Trim(count, timers);
    }

    private static void Write(int slot, string? text, Vector2 anchor = default, int value = 0)
    {
        visible |= 1 << slot;
        var label = new Label(text, anchor, value);
        if (labels[slot] == label) return;
        labels[slot] = label;
        fixed (char* p = text) SetLabel(slot, p, text?.Length ?? 0, anchor.X, anchor.Y, value);
    }

    // A negative handle is valid only for a currently published discrete action.
    internal static ControlId? Target(int handle)
    {
        int i = -2 - handle;
        if ((uint)i >= (uint)buttons.Count) return null;
        var b = buttons[i];
        return b.Reason == null && b.Id.Kind != ControlKind.MakePeek ? b.Id : null;
    }

    [DllImport("__Internal", EntryPoint="web_result_menu")]
    private static extern int ResultMenu(int album, int workshop);

    // Bit order matches ResultButton. Use the same bounds for picking and presentation.
    private static readonly (ControlKind Kind, UiBounds Box)[] results = [
        (ControlKind.MakePhoto, new(1010, 50, 510, 128)),
        (ControlKind.Resume, MeatWords.OnwardAt), (ControlKind.Review, MeatWords.ReviewAt),
        (ControlKind.CloseReview, MeatWords.ReviewAt), (ControlKind.Photo, MeatWords.ShootAt),
        (ControlKind.SameForest, MeatWords.SameForestAt), (ControlKind.OtherForest, MeatWords.OtherForestAt),
        (ControlKind.Album, MeatWords.AlbumAt), (ControlKind.Restart, MeatWords.AnewAt)
    ];
    internal static IEnumerable<(ControlKind, string, UiBounds)> Results(bool workshop)
    {
        int mask = ResultMenu(MeatAlbum.Here ? 1 : 0, workshop ? 1 : 0);
        for (int i = 0; i < results.Length; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            var (kind, box) = results[i];
            yield return (kind, kind == ControlKind.Photo ? "@DishPhoto" : "@" + kind, box);
        }
    }

    internal static void Controls(List<MeatControl> controls, bool saw, MeatWildSite site, bool making, bool creating = false)
    {
        // The workspace remains open while a gesture temporarily hides its controls.
        Write(9, creating ? "@Workshop" : null);
        count = 0;
        foreach (var b in controls)
        {
            int i = count++;
            MeatWildSite? preview = b.Id.Kind switch
            {
                ControlKind.SameForest => site,
                ControlKind.OtherForest => site.Other(),
                _ => null
            };
            int flags = b.Id.Kind switch
            {
                ControlKind.Knife when !saw => 1,
                ControlKind.Saw when saw => 1,
                ControlKind.MakePeek => 2,
                ControlKind.Photo or ControlKind.MakePhoto => 4,
                ControlKind.Exact => 8,
                // Material swatch, selection, and MakeKind in the high byte.
                ControlKind.MakeDial => 1 << 16,
                ControlKind.MakeBall => (1 << 17) | (b.Id.Part << 8) | (b.Id.Grain << 18),
                ControlKind.MakeMaterial => 128 | (b.Style == ControlStyle.Main ? 1 : 0) | (b.Id.Part << 8),
                _ => 0
            };
            int forest = preview?.Number ?? 0;
            if (preview is { } place)
            {
                if (making) flags |= 16;
                if (place.LongLeaf) flags |= 32;
                if (place.SmallStones) flags |= 64;
            }
            var row = new Button(b.Id, b.At, b.Text, b.Reason, b.Style, flags, forest);
            if (i == buttons.Count) buttons.Add(row);
            else if (buttons[i] == row) continue;
            else buttons[i] = row;
            int action = WebCommands.Bit(b.Id);
            var r = b.At;
            fixed (char* name = b.Text, reason = b.Reason)
                SetButton(i, action == 0 ? -2 - i : action, (int)b.Style, flags, forest,
                    r.X, r.Y, r.Width, r.Height, name, b.Text.Length, reason, b.Reason?.Length ?? 0);
        }
    }

    internal static void Air(string[] lines)
    {
        Write(0, "@Live");
        Write(1, string.Join('\n', lines));
    }

    // Slot 2 carries either literal text (value 0) or a typed editor label.
    internal static void Advice(int code, string name, float x = 0, float y = 0, int twist = 0) =>
        Write(2, name, new(x, y), code | (twist << 8));
    internal static void Hint(string text) => Write(2, text);
    internal static void Tag(string text, Vector2 at) => Write(3, text, at);
    internal static void Review(MeatVerdict v)
    {
        Write(5, v.Dish, value: v.Stars);
        Write(6, v.Inside);
        Write(7, v.Outside, value: v.Steamed ? 1 : 0);
        Write(8, v.Words);
    }

    internal static void Timers(MeatFireView view, int font)
    {
        Write(4, view.Notice);
        timers = 0;
        foreach (var item in view.Cards)
        {
            int i = timers++;
            if (i == cards.Count) cards.Add(item);
            else if (cards[i] == item && lastFont == font) continue;
            else cards[i] = item;
            var b = item.At;
            var c = item.Card;
            fixed (char* state = c.State, time = item.Time)
            fixed (float* ends = c.Ends)
                SetTimer(i, b.X, b.Y, b.Width, b.Height, item.Tip.X, item.Tip.Y, item.Selected ? 1 : 0,
                    c.Mood, c.At, ends, c.Ends.Length, state, c.State.Length, time, item.Time.Length, font);
        }
        lastFont = font;
    }
}
