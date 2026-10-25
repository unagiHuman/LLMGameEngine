using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void Reject(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
bool Event(UiInputResult r, UiEventKind kind, UiWidgetHandle target) => r.Events.Any(e => e.Kind == kind && e.Target == target);
var texture = new Texture2DAsset(24, 12, Enumerable.Repeat((byte)255, 24 * 12 * 4).ToArray(), TextureColorSpace.Data);
var doc = new UiDocument(); var root = doc.AddPanel("root", UiRectTransform.Stretch(10, 20, 30, 40), new(.02f, .03f, .04f, 1));
var right = doc.AddButton("right", UiRectTransform.Anchored(Vector2.One, Vector2.One, new(100, 50), new(-5, -6)), texture, root);
var fill = doc.AddImage("fill", UiRectTransform.Stretch(5, 6, 7, 8), texture, root);
var a = doc.Layout(400, 300); a.TryGet(root, out var r); a.TryGet(right, out var b); a.TryGet(fill, out var f);
Check(r.Bounds == new UiBounds(10, 20, 360, 240), "stretch offsets resolve against parent");
Check(b.Bounds == new UiBounds(265, 204, 100, 50), "bottom-right anchor / pivot / offset");
Check(f.Bounds == new UiBounds(15, 26, 348, 226), "nested stretch uses parent extent");
var large = doc.Layout(800, 600); large.TryGet(right, out var largeRight);
Check(largeRight.Bounds == new UiBounds(665, 504, 100, 50), "resize moves anchor while retaining button size");
Check(b.Bounds == new UiBounds(265, 204, 100, 50), "old layout owns immutable node snapshot");
doc.SetTransform(right, UiRectTransform.Fixed(340, 200, 100, 100)); var clipped = doc.Layout(400, 300); clipped.TryGet(right, out b);
Check(b.VisibleBounds == new UiBounds(350, 220, 20, 40), "parent clips overflow for draw / hit");
Check(clipped.HitTest(new(369, 259))?.Handle == right && clipped.HitTest(new(370, 259)) is null, "hit region is half-open clipped rectangle");
doc.SetEnabled(root, false); Check(doc.Layout(400, 300).Nodes.All(n => !n.Enabled), "disabled state inherits through hierarchy");
doc.SetVisible(root, false); Check(doc.Layout(400, 300).Nodes.Count == 0, "hidden parent removes entire branch from layout");
doc.SetVisible(root, true); doc.SetEnabled(root, true); Check(doc.Layout(10, 10).Nodes.Count == 0, "too-small responsive layout collapses safely");
Reject("UI_NAME", () => doc.AddPanel("root", UiRectTransform.Stretch(), Vector4.One));
Reject("UI_TRANSFORM", () => doc.SetTransform(right, new(new(float.NaN), Vector2.One, Vector2.Zero, Vector2.One)));
Reject("UI_COLOR", () => doc.SetColor(root, new(2, 0, 0, 1)));
Reject("UI_STALE_HANDLE", () => new UiDocument().SetEnabled(root, false));
var oldRight = right; doc.Remove(root); Check(doc.Count == 0, "removal recursively retires children");
Reject("UI_STALE_HANDLE", () => doc.SetVisible(oldRight, true));

var menu = new UiDocument();
var first = menu.AddButton("first", UiRectTransform.Fixed(10, 10, 100, 60), texture, tabIndex: 2);
var second = menu.AddButton("second", UiRectTransform.Fixed(50, 20, 100, 60), texture, tabIndex: 1);
var disabled = menu.AddButton("disabled", UiRectTransform.Fixed(170, 20, 100, 60), texture); menu.SetEnabled(disabled, false);
var decorative = menu.AddImage("decorative", UiRectTransform.Fixed(0, 0, 300, 100), texture);
var frame = menu.Layout(400, 300); var viewport = new UiViewport(800, 600); var ui = new UiInteraction(); long seq = 0;
PointerSample Sample(PointerEventKind kind, float x, float y, PointerKey? key = null, PointerButton button = PointerButton.Primary)
    => new(++seq, key ?? new(InputSource.Mouse, "mouse0"), kind, new(x, y), button);
UiInputResult Pointer(PointerEventKind kind, float x, float y, PointerKey? key = null, PointerButton button = PointerButton.Primary)
    => ui.ProcessPointer(Sample(kind, x, y, key, button), frame, viewport);
Check(frame.HitTest(new(75, 35))?.Handle == second, "topmost button wins / decorative image passes through");
var down = Pointer(PointerEventKind.Down, 149, 69);
Check(down.Handled && Event(down, UiEventKind.Pressed, second) && ui.Focused == second, "scaled client pointer focuses and presses topmost button");
Check(ui.IsPressed(second) && ui.IsHovered(second), "pressed / hover visual state");
var up = Pointer(PointerEventKind.Up, 149, 69); Check(up.Handled && Event(up, UiEventKind.Activated, second), "inside up activates exactly captured button");
Check(!ui.IsPressed(second), "release clears pressed state");
Pointer(PointerEventKind.Down, 149, 69); var outside = Pointer(PointerEventKind.Move, 790, 590); var outsideUp = Pointer(PointerEventKind.Up, 790, 590);
Check(outside.Handled && outsideUp.Handled && !outsideUp.Events.Any(e => e.Kind == UiEventKind.Activated), "UI owns gesture outside bounds without outside click");
Pointer(PointerEventKind.Down, 790, 590); Check(!Pointer(PointerEventKind.Move, 149, 69).Handled && !Pointer(PointerEventKind.Up, 149, 69).Handled, "world-owned drag remains world-owned crossing UI");
var disabledDown = Pointer(PointerEventKind.Down, 399, 69); var disabledUp = Pointer(PointerEventKind.Up, 399, 69);
Check(disabledDown.Handled && disabledUp.Handled && !disabledUp.Events.Any(e => e.Kind == UiEventKind.Activated) && ui.Focused is null, "disabled button blocks world but cannot activate / focus");
Check(!Pointer(PointerEventKind.Down, 149, 69, button: PointerButton.Secondary).Handled, "secondary button remains available for camera");
Pointer(PointerEventKind.Down, 149, 69); menu.SetEnabled(second, false); frame = menu.Layout(400, 300); var disabledRefresh = ui.Refresh(frame, viewport);
Check(Event(disabledRefresh, UiEventKind.Cancelled, second) && ui.Focused is null, "stationary press cancels when disabled");
Check(Pointer(PointerEventKind.Up, 149, 69).Handled, "cancelled UI gesture retains ownership until final up");
menu.SetEnabled(second, true); frame = menu.Layout(400, 300); Pointer(PointerEventKind.Down, 149, 69); menu.Remove(second);
second = menu.AddButton("second", UiRectTransform.Fixed(50, 20, 100, 60), texture, tabIndex: 1); frame = menu.Layout(400, 300);
var replaced = ui.Refresh(frame, viewport); var replacedUp = Pointer(PointerEventKind.Up, 149, 69);
Check(Event(replaced, UiEventKind.Cancelled, down.Events.First(e => e.Kind == UiEventKind.Pressed).Target) && !replacedUp.Events.Any(e => e.Kind == UiEventKind.Activated), "name reuse cannot inherit retired capture");
Pointer(PointerEventKind.Down, 149, 69); viewport = new(400, 300); var resized = ui.Refresh(frame, viewport);
Check(Event(resized, UiEventKind.Cancelled, second), "physical viewport resize cancels capture"); Pointer(PointerEventKind.Up, 74, 34);
Pointer(PointerEventKind.Down, 74, 34); menu.SetTransform(second, UiRectTransform.Fixed(51, 20, 100, 60)); frame = menu.Layout(400, 300);
Check(Event(ui.Refresh(frame, viewport), UiEventKind.Cancelled, second), "layout movement cancels captured rectangle"); Pointer(PointerEventKind.Up, 74, 34);
Pointer(PointerEventKind.Down, 74, 34); var lost = Pointer(PointerEventKind.CancelAll, 0, 0);
Check(!lost.Handled && Event(lost, UiEventKind.Cancelled, second) && ui.Focused is null, "global loss cancels UI and is routed to world too");
Reject("UI_POINTER_SEQUENCE", () => ui.ProcessPointer(new(seq, new(InputSource.Mouse, "mouse0"), PointerEventKind.Move, Vector2.Zero), frame, viewport));
Reject("UI_POINTER_SAMPLE", () => ui.ProcessPointer(new(seq + 1, new(InputSource.Mouse, "mouse0"), PointerEventKind.Move, new(float.NaN, 0)), frame, viewport));
Check(ui.PointerSequence == seq, "invalid sample does not consume sequence");
Check(!Pointer(PointerEventKind.Move, float.MaxValue, float.MaxValue).Handled, "finite pointer far outside surface produces no hit or coordinate overflow");
Check(!Pointer(PointerEventKind.Move, -.25f, 30).Handled, "negative subpixel stays outside viewport");
ui.CancelAll();
var touch1 = new PointerKey(InputSource.Touch, "touch1", 1); var touch2 = new PointerKey(InputSource.Touch, "touch2", 2);
Pointer(PointerEventKind.Down, 20, 15, touch1); Pointer(PointerEventKind.Down, 80, 35, touch2);
Check(Event(Pointer(PointerEventKind.Up, 20, 15, touch1), UiEventKind.Activated, first) && Event(Pointer(PointerEventKind.Up, 80, 35, touch2), UiEventKind.Activated, second), "two touch captures activate independent targets");
Check(!ui.IsHovered(first) && !ui.IsHovered(second), "touch up removes transient hover");
var blocker = menu.AddPanel("modal", UiRectTransform.Fixed(0, 0, 300, 150), new(0, 0, 0, .5f), blocksInput: true); frame = menu.Layout(400, 300);
Check(Pointer(PointerEventKind.Down, 80, 35).Handled && !Pointer(PointerEventKind.Up, 80, 35).Events.Any(e => e.Kind == UiEventKind.Activated), "blocking panel prevents input reaching underlying button");
menu.Remove(blocker); frame = menu.Layout(400, 300);

var actions = new InputActionMap(UiInteraction.DefaultBindings);
void Key(string key, int value) => actions.Submit(new(InputSource.Keyboard, "keyboard0", key, value));
UiInputResult Actions() => ui.ProcessActions(actions.TakeSnapshot(), frame, viewport);
Key("tab", 1); var tab = Actions(); Check(ui.Focused == second && Event(tab, UiEventKind.Focused, second), "Tab uses ascending explicit tab index");
Check(!Actions().Events.Any(e => e.Kind == UiEventKind.Focused), "held navigation does not auto-repeat focus");
Key("tab", 0); Actions(); Key("tab", 1); Actions(); Check(ui.Focused == first, "Tab advances focus");
Key("tab", 0); Actions(); Key("shift", 1); Key("tab", 1); Actions(); Check(ui.Focused == second, "Shift-Tab reverses traversal");
Key("shift", 0); Key("tab", 0); Actions(); Key("enter", 1); var armed = Actions();
Check(Event(armed, UiEventKind.Pressed, second) && ui.IsPressed(second), "keyboard submit arms focused button");
Check(!Actions().Events.Any(e => e.Kind == UiEventKind.Activated), "held submit does not activate repeatedly");
Key("enter", 0); Check(Event(Actions(), UiEventKind.Activated, second), "keyboard release activates focused button");
Key("space", 1); Key("space", 0); Check(Event(Actions(), UiEventKind.Activated, second), "press and release within same snapshot activate once");
Key("enter", 1); Actions(); actions.Cancel(); Check(Event(Actions(), UiEventKind.Cancelled, second) && !ui.IsPressed(second), "device cancellation releases keyboard arm without activation");
Key("enter", 1); Actions(); ui.Focus(first, frame); Key("enter", 0); Check(!Actions().Events.Any(e => e.Kind == UiEventKind.Activated), "focus change cannot transfer held submit to another button");
Pointer(PointerEventKind.Down, 80, 35); Key("escape", 1); var escape = Actions(); Key("escape", 0); Actions();
Check(Event(escape, UiEventKind.Cancelled, second) && !Pointer(PointerEventKind.Up, 80, 35).Events.Any(e => e.Kind == UiEventKind.Activated), "Escape cancels pointer press as well as focus");
ui.Focus(second, frame); var layer = frame.Draw(ui); Check(layer.Quads.Count >= 10 && layer.Width == 400, "button labels and focus ring draw through generic canvas");
var tint = new Vector4(.5f, .25f, 1, .5f); menu.SetColor(first, tint); frame = menu.Layout(400, 300);
Check(frame.Draw(ui).Quads[0].ColorLinear == new UiButtonStyle().Normal * tint, "button tint applies to its state color rather than being silently ignored");
Check(Event(ui.Refresh(frame, new(0, 0)), UiEventKind.Blurred, second), "minimized surface clears focus");
var snapshot = actions.TakeSnapshot(); ui.ProcessActions(snapshot, frame, viewport); Reject("UI_ACTION_FRAME", () => ui.ProcessActions(snapshot, frame, viewport));
Reject("UI_ACTION_UNKNOWN", () => new UiInteraction().ProcessActions(new InputActionMap([new("other", InputSource.Keyboard, "a")]).TakeSnapshot(), frame, viewport));
var hidden = menu.AddButton("skip", UiRectTransform.Fixed(0, 200, 50, 40), tabIndex: -1); frame = menu.Layout(400, 300);
ui.Focus(hidden, frame); Check(ui.Focused == hidden, "negative tab index permits explicit focus");
menu.SetVisible(hidden, false); Check(Event(ui.Refresh(menu.Layout(400, 300), viewport), UiEventKind.Blurred, hidden), "hidden focus retires without stale activation");
var capacity = new UiDocument(); for (int i = 0; i < UiDocument.MaximumNodes; i++) capacity.AddPanel("n" + i, UiRectTransform.Fixed(0, 0, 1, 1), Vector4.One);
Reject("UI_NODE_CAPACITY", () => capacity.AddButton("overflow", UiRectTransform.Fixed(0, 0, 1, 1))); Check(capacity.Count == UiDocument.MaximumNodes, "capacity rejection preserves document");

// Record semantic input once, reconstruct fresh documents/controllers, and compare behavior, not process-local handles.
var replayMap = new InputActionMap(UiInteraction.DefaultBindings); var recording = new InputRecording(replayMap.Bindings);
replayMap.Submit(new(InputSource.Keyboard, "keyboard0", "tab", 1)); recording.Append(replayMap.TakeSnapshot(), .016f, [], 400, 300);
replayMap.Submit(new(InputSource.Keyboard, "keyboard0", "tab", 0)); replayMap.Submit(new(InputSource.Keyboard, "keyboard0", "enter", 1)); recording.Append(replayMap.TakeSnapshot(), .016f, [], 400, 300);
replayMap.Submit(new(InputSource.Keyboard, "keyboard0", "enter", 0)); recording.Append(replayMap.TakeSnapshot(), .016f, [], 400, 300);
recording.Append(replayMap.TakeSnapshot(), .016f, [new(1, new(InputSource.Mouse, "mouse0"), PointerEventKind.Down, new(150, 30)), new(2, new(InputSource.Mouse, "mouse0"), PointerEventKind.Up, new(150, 30))], 400, 300);
string Replay(InputRecording saved)
{
    var tree = new UiDocument(); tree.AddButton("alpha", UiRectTransform.Fixed(0, 0, 100, 100)); tree.AddButton("beta", UiRectTransform.Fixed(120, 0, 100, 100));
    var view = tree.Layout(400, 300); var controller = new UiInteraction(); var trace = new StringBuilder(); var playback = saved.CreatePlayback();
    while (playback.TryRead(out var step))
    {
        var current = step!;
        foreach (var p in current.Pointers) Trace(controller.ProcessPointer(p, view, new(current.SurfaceWidth, current.SurfaceHeight)));
        Trace(controller.ProcessActions(current.Actions, view, new(current.SurfaceWidth, current.SurfaceHeight)));
    }
    return trace.ToString();
    void Trace(UiInputResult result) { foreach (var e in result.Events) trace.Append(e.Kind).Append(':').Append(e.Target.Name).Append(':').Append(e.Pointer?.Device ?? "action").Append('\n'); }
}
var trace = Replay(recording); var restored = InputRecording.FromUtf8(recording.ToUtf8());
Check(trace == Replay(restored) && trace.Contains("Activated:alpha:action") && trace.Contains("Activated:beta:mouse0"), "recorded action / pointer replay reconstructs UI behavior");
string sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(trace))).ToLowerInvariant();
if (args.Length == 1) { Directory.CreateDirectory(args[0]); File.WriteAllText(Path.Combine(args[0], "trace.txt"), trace); File.WriteAllBytes(Path.Combine(args[0], "input.json"), recording.ToUtf8()); }
Console.WriteLine($"UI widgets: {checks} checks passed; trace={sha}");
