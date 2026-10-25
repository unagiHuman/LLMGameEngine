using System.Collections.ObjectModel;
using System.Numerics;

namespace Engine.Gameplay.Scene;

public enum UiEventKind { Enter, Exit, Pressed, Released, Activated, Cancelled, Focused, Blurred }
public readonly record struct UiEvent(UiEventKind Kind, UiWidgetHandle Target, PointerKey? Pointer = null);
public sealed record UiInputResult(bool Handled, ReadOnlyCollection<UiEvent> Events);
public readonly record struct UiViewport(int Width, int Height)
{
    internal void Validate() { if (Width is < 0 or > 32768 || Height is < 0 or > 32768) throw new GameException("UI_VIEWPORT"); }
    internal bool Active => Width > 0 && Height > 0;
}
public sealed record UiActionNames(string Next = "ui.next", string Previous = "ui.previous", string Submit = "ui.submit", string Cancel = "ui.cancel", string Reverse = "ui.reverse");

/// <summary>Ordered pointer ownership and action-driven focus over a UI layout. Caller routes only unhandled samples to the world.</summary>
public sealed class UiInteraction
{
    private sealed class State
    {
        internal UiWidgetHandle? Hover, Press;
        internal bool Down, Owned;
        internal Vector2 LastPixel;
        internal UiViewport PressSurface;
        internal UiBoundsStamp PressBounds;
    }
    private readonly record struct UiBoundsStamp(int Width, int Height, Engine.Rendering.UiBounds Bounds, Engine.Rendering.UiBounds Clip);
    private readonly Dictionary<PointerKey, State> states = [];
    private UiWidgetHandle? keyboardPress;
    private long sequence, actionFrame;
    public UiWidgetHandle? Focused { get; private set; }
    public long PointerSequence => sequence;
    public static InputActionBinding[] DefaultBindings => [new("ui.next", InputSource.Keyboard, "tab"), new("ui.next", InputSource.Keyboard, "down"), new("ui.previous", InputSource.Keyboard, "up"),
        new("ui.submit", InputSource.Keyboard, "enter"), new("ui.submit", InputSource.Keyboard, "space"), new("ui.cancel", InputSource.Keyboard, "escape"), new("ui.reverse", InputSource.Keyboard, "shift")];
    public bool IsHovered(UiWidgetHandle handle) => states.Values.Any(s => s.Hover == handle);
    public bool IsPressed(UiWidgetHandle handle) => keyboardPress == handle || states.Values.Any(s => s.Press == handle && s.Hover == handle);
    public UiInputResult Refresh(UiLayoutFrame frame, UiViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(frame); viewport.Validate(); var events = new List<UiEvent>();
        Reconcile(frame, viewport, events); return Result(false, events);
    }
    public UiInputResult Focus(UiWidgetHandle? handle, UiLayoutFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (handle is { } key && (!frame.TryGet(key, out var node) || !node.Focusable)) throw new GameException("UI_FOCUS_TARGET");
        var events = new List<UiEvent>(); SetFocus(handle, events); return Result(handle is not null, events);
    }
    public UiInputResult ProcessPointer(PointerSample sample, UiLayoutFrame frame, UiViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(frame); viewport.Validate();
        if (sample.Sequence <= sequence || sample.Sequence <= 0) throw new GameException("UI_POINTER_SEQUENCE");
        if (!Enum.IsDefined(sample.Kind) || !Enum.IsDefined(sample.Button) || !Enum.IsDefined(sample.Pointer.Source)
            || string.IsNullOrWhiteSpace(sample.Pointer.Device) || sample.Pointer.Device.Length > 128 || sample.Pointer.Device.Any(char.IsControl) || sample.Pointer.Id < 0
            || !float.IsFinite(sample.Position.X) || !float.IsFinite(sample.Position.Y) || sample.SurfaceWidth is < 0 or > 32768 || sample.SurfaceHeight is < 0 or > 32768
            || (sample.SurfaceWidth == 0) != (sample.SurfaceHeight == 0)) throw new GameException("UI_POINTER_SAMPLE");
        var events = new List<UiEvent>(); bool owned;
        if (sample.Kind == PointerEventKind.CancelAll)
        {
            // Global loss must also reach any world-owned pointer; one UI capture must not swallow its cancellation.
            CancelPointers(events); SetFocus(null, events); sequence = sample.Sequence; return Result(false, events);
        }
        if (sample.Kind == PointerEventKind.Cancel)
        {
            owned = states.TryGetValue(sample.Pointer, out var old) && old.Owned;
            if (old is not null) { Cancel(sample.Pointer, old, events); states.Remove(sample.Pointer); }
            sequence = sample.Sequence; return Result(owned, events);
        }
        if (sample.Kind is PointerEventKind.Down or PointerEventKind.Up && sample.Button != PointerButton.Primary)
        { sequence = sample.Sequence; return Result(false, events); }
        if (!states.ContainsKey(sample.Pointer) && states.Count >= 32) throw new GameException("UI_POINTER_CAPACITY");
        if (sample.SurfaceWidth > 0) viewport = new(sample.SurfaceWidth, sample.SurfaceHeight);
        Reconcile(frame, viewport, events);
        if (!states.TryGetValue(sample.Pointer, out var state)) states.Add(sample.Pointer, state = new());
        state.LastPixel = sample.Position;
        var hit = Hit(frame, sample.Position, viewport); Hover(sample.Pointer, state, hit?.Handle, events);
        owned = state.Down ? state.Owned : hit is not null;
        if (sample.Kind == PointerEventKind.Down)
        {
            CancelPress(sample.Pointer, state, events); state.Down = true; state.Owned = hit is not null; owned = state.Owned;
            var focus = hit is { Focusable: true } ? hit.Handle : (UiWidgetHandle?)null;
            SetFocus(focus, events);
            if (focus is { } button)
            {
                state.Press = button; state.PressSurface = viewport; state.PressBounds = Stamp(frame, hit!);
                events.Add(new(UiEventKind.Pressed, button, sample.Pointer));
            }
        }
        else if (sample.Kind == PointerEventKind.Up)
        {
            if (state.Press is { } press)
            {
                events.Add(new(UiEventKind.Released, press, sample.Pointer));
                if (hit?.Handle == press && hit.Focusable) events.Add(new(UiEventKind.Activated, press, sample.Pointer));
            }
            state.Press = null; state.Down = state.Owned = false;
            if (sample.Pointer.Source == InputSource.Touch) { Hover(sample.Pointer, state, null, events); states.Remove(sample.Pointer); }
        }
        sequence = sample.Sequence; return Result(owned, events);
    }
    public UiInputResult ProcessActions(InputActionSnapshot input, UiLayoutFrame frame, UiViewport viewport, UiActionNames? names = null)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(frame); viewport.Validate(); names ??= new();
        if (input.Frame <= actionFrame) throw new GameException("UI_ACTION_FRAME");
        string[] keys = [names.Next, names.Previous, names.Submit, names.Cancel, names.Reverse];
        if (keys.Any(k => string.IsNullOrWhiteSpace(k) || k.Length > 128 || k.Any(char.IsControl)) || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length) throw new GameException("UI_ACTION_NAMES");
        foreach (string key in keys) if (!input.Actions.ContainsKey(key)) throw new GameException("UI_ACTION_UNKNOWN");
        var events = new List<UiEvent>(); Reconcile(frame, viewport, events); bool handled = false;
        if (!viewport.Active) { actionFrame = input.Frame; return Result(false, events); }
        var next = input[names.Next]; var previous = input[names.Previous]; var submit = input[names.Submit];
        if (input[names.Cancel].Pressed)
        {
            handled = Focused is not null || keyboardPress is not null || states.Values.Any(s => s.Owned);
            foreach (var pair in states) CancelPress(pair.Key, pair.Value, events);
            SetFocus(null, events);
        }
        else
        {
            if (next.Pressed || previous.Pressed)
            {
                var choices = frame.Nodes.Where(n => n.Focusable && n.TabIndex >= 0).OrderBy(n => n.TabIndex).Select(n => n.Handle).ToArray();
                if (choices.Length > 0)
                {
                    bool reverse = previous.Pressed || input[names.Reverse].Active;
                    int index = Focused is { } current ? Array.IndexOf(choices, current) : -1;
                    index = index < 0 ? (reverse ? choices.Length - 1 : 0) : (index + (reverse ? -1 : 1) + choices.Length) % choices.Length;
                    SetFocus(choices[index], events); handled = true;
                }
            }
            if (submit.Cancelled) { handled |= keyboardPress is not null; CancelKeyboard(events); }
            else
            {
                if (submit.Pressed && Focused is { } focused && keyboardPress is null)
                { keyboardPress = focused; events.Add(new(UiEventKind.Pressed, focused)); handled = true; }
                if (submit.Released && keyboardPress is { } press)
                {
                    events.Add(new(UiEventKind.Released, press)); if (Focused == press) events.Add(new(UiEventKind.Activated, press));
                    keyboardPress = null; handled = true;
                }
            }
        }
        actionFrame = input.Frame; return Result(handled, events);
    }
    public UiInputResult CancelAll()
    {
        var events = new List<UiEvent>(); bool handled = states.Values.Any(s => s.Owned) || Focused is not null;
        CancelPointers(events); SetFocus(null, events); return Result(handled, events);
    }
    private void Reconcile(UiLayoutFrame frame, UiViewport viewport, List<UiEvent> events)
    {
        if (Focused is { } focus && (!viewport.Active || !frame.TryGet(focus, out var node) || !node.Focusable)) SetFocus(null, events);
        foreach (var pair in states)
        {
            var s = pair.Value;
            if (s.Press is { } press && (!viewport.Active || s.PressSurface != viewport || !frame.TryGet(press, out var pressedNode) || !pressedNode.Focusable || Stamp(frame, pressedNode) != s.PressBounds)) CancelPress(pair.Key, s, events);
            Hover(pair.Key, s, viewport.Active ? Hit(frame, s.LastPixel, viewport)?.Handle : null, events);
        }
    }
    private static UiBoundsStamp Stamp(UiLayoutFrame frame, UiResolvedWidget node) => new(frame.Width, frame.Height, node.Bounds, node.Clip);
    private static UiResolvedWidget? Hit(UiLayoutFrame frame, Vector2 pixel, UiViewport viewport)
        => viewport.Active && pixel.X >= 0 && pixel.Y >= 0 && pixel.X < viewport.Width && pixel.Y < viewport.Height
            ? frame.HitTest(new((pixel.X + .5f) * frame.Width / viewport.Width, (pixel.Y + .5f) * frame.Height / viewport.Height)) : null;
    private void SetFocus(UiWidgetHandle? handle, List<UiEvent> events)
    {
        if (Focused == handle) return;
        CancelKeyboard(events); if (Focused is { } old) events.Add(new(UiEventKind.Blurred, old));
        Focused = handle; if (handle is { } next) events.Add(new(UiEventKind.Focused, next));
    }
    private void CancelKeyboard(List<UiEvent> events) { if (keyboardPress is { } press) events.Add(new(UiEventKind.Cancelled, press)); keyboardPress = null; }
    private static void CancelPress(PointerKey key, State state, List<UiEvent> events)
    { if (state.Press is { } press) events.Add(new(UiEventKind.Cancelled, press, key)); state.Press = null; }
    private static void Hover(PointerKey key, State state, UiWidgetHandle? handle, List<UiEvent> events)
    {
        if (state.Hover == handle) return;
        if (state.Hover is { } old) events.Add(new(UiEventKind.Exit, old, key));
        state.Hover = handle; if (handle is { } next) events.Add(new(UiEventKind.Enter, next, key));
    }
    private static void Cancel(PointerKey key, State state, List<UiEvent> events) { CancelPress(key, state, events); Hover(key, state, null, events); }
    private void CancelPointers(List<UiEvent> events) { foreach (var pair in states) Cancel(pair.Key, pair.Value, events); states.Clear(); }
    private static UiInputResult Result(bool handled, List<UiEvent> events) => new(handled, Array.AsReadOnly(events.ToArray()));
}
