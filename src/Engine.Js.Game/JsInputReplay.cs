using System.Globalization;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Platform.Windows;

namespace Engine.Js.Game;

/// <summary>J23: --input-replay file.json for --capture / --self-test. The events go into the window's own input handlers
/// (GameWindow.Replay*) before the page frame of their <c>frame</c>, so the page receives them as it receives the OS input
/// (keys, mouse, focus, the pointer lock's Escape and relative movement), without synthesizing OS input. Version 1:
/// <code>{"version":1,"events":[{"frame":0,"type":"pointerDown","button":"left","x":320,"y":180}, ...]}</code>
/// Types: keyDown / keyUp (code, optional key and repeat), pointerDown / pointerUp (button left|right|middle, x, y: client
/// pixels), pointerMove (x, y), wheel (x, y, deltaY: as the page gets it, 100 for one notch towards the user), movement (dx, dy: relative, as the mouse moves while the pointer is locked), focus
/// (focused: true|false; the window starts focused), gamepadConnect / gamepadDisconnect (index 0 to 3) and gamepad (index,
/// axes: up to 4 numbers -1 to 1 with down positive, buttons: {"0": 1, "7": 0.5} by the standard mapping's number; connects it; what an
/// event leaves out stays; J28). A keyDown whose key is one character also types it into the text field that has the focus (not with
/// Control or Alt held); text (text) types any text, composition (text, optional caret, targetStart, targetEnd) is the input method's
/// text so far and compositionEnd (text; without it, cancelled) its end. With <c>"finger"</c> 0 to 9, pointerDown, pointerMove, pointerUp and
/// pointerCancel are that finger instead of the mouse. Events of a frame run in file order. Limits: 1 MiB, 4096 events.</summary>
internal sealed class JsInputReplay
{
    private readonly record struct Event(int Frame, string Type, string Code, string Key, bool Repeat, uint Message, int X, int Y, bool Focused, int Finger = -1, double[] Pad = null, WindowTextEvent Text = default);
    private readonly List<Event> events = [];
    private int next;
    private readonly bool[] connected = new bool[GameWindow.GamepadCount];
    private readonly double[][] pads = [.. Enumerable.Range(0, GameWindow.GamepadCount).Select(_ => new double[JsGamepads.Values])];
    /// <summary>J28: the replayed gamepads, as the page sees them (4 axes, 17 buttons).</summary>
    public bool Connected(int index) => connected[index];
    public ReadOnlySpan<double> Gamepad(int index) => pads[index];
    private readonly HashSet<string> held = []; // Control and Alt: their keys type nothing
    public int Count => events.Count;
    public int Applied { get; private set; }

    public static JsInputReplay Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new JsGameException("JS_GAME_INPUT_REPLAY_MISSING: " + path);
        if (info.Length > 1 << 20) throw new JsGameException("JS_GAME_INPUT_REPLAY_LIMIT: larger than 1 MiB");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        if (!root.TryGetProperty("version", out var v) || v.GetInt32() != 1) throw new JsGameException("JS_GAME_INPUT_REPLAY_VERSION: version 1 expected");
        var replay = new JsInputReplay();
        int last = 0;
        foreach (var e in root.GetProperty("events").EnumerateArray())
        {
            if (replay.events.Count == 4096) throw new JsGameException("JS_GAME_INPUT_REPLAY_LIMIT: more than 4096 events");
            int frame = e.GetProperty("frame").GetInt32();
            if (frame < last) throw new JsGameException("JS_GAME_INPUT_REPLAY_ORDER: events are sorted by frame (frame " + frame + " after " + last + ")");
            last = frame;
            string type = e.GetProperty("type").GetString();
            string Str(string name) => e.TryGetProperty(name, out var p) ? p.GetString() : null;
            int Int(string name) => e.TryGetProperty(name, out var p) ? p.GetInt32() : throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: {type} at frame {frame} needs {name}");
            string Text() => Str("text") ?? throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: {type} at frame {frame} needs text");
            int finger = e.TryGetProperty("finger", out var f) ? f.GetInt32() : -1;
            if (finger is < -1 or > 9 || finger >= 0 && !type.StartsWith("pointer", StringComparison.Ordinal))
                throw new JsGameException("JS_GAME_INPUT_REPLAY_FIELD: finger is 0 to 9, for pointer events");
            Event item = type switch
            {
                "pointerDown" or "pointerMove" or "pointerUp" or "pointerCancel" when finger >= 0 => new(frame, type, null, null, false, 0, Int("x"), Int("y"), false, finger),
                "keyDown" or "keyUp" => new(frame, type, Str("code") ?? throw new JsGameException("JS_GAME_INPUT_REPLAY_FIELD: " + type + " needs code"),
                    Str("key") ?? KeyOf(Str("code")), e.TryGetProperty("repeat", out var r) && r.GetBoolean(), 0, 0, 0, false),
                "pointerDown" or "pointerUp" => new(frame, type, null, null, false, Button(Str("button") ?? "left", type == "pointerDown"), Int("x"), Int("y"), false),
                "pointerMove" => new(frame, type, null, null, false, 0x200, Int("x"), Int("y"), false),
                "wheel" => new(frame, type, null, null, false, (uint)Int("deltaY"), Int("x"), Int("y"), false),
                "movement" => new(frame, type, null, null, false, 0, Int("dx"), Int("dy"), false),
                "gamepadConnect" or "gamepadDisconnect" => new(frame, type, null, null, false, 0, PadIndex(Int("index"), frame), 0, false),
                "gamepad" => new(frame, type, null, null, false, 0, PadIndex(Int("index"), frame), 0, false, -1, PadValues(e, frame)),
                "text" => new(frame, type, null, null, false, 0, 0, 0, false, Text: new("text", Text())),
                "composition" => new(frame, type, null, null, false, 0, 0, 0, false, Text: new("update", Text(), e.TryGetProperty("caret", out _) ? Int("caret") : Text().Length,
                    e.TryGetProperty("targetStart", out _) ? Int("targetStart") : 0, e.TryGetProperty("targetEnd", out _) ? Int("targetEnd") : 0)),
                "compositionEnd" => new(frame, type, null, null, false, 0, 0, 0, false, Text: new("commit", Str("text") ?? "")),
                "focus" => new(frame, type, null, null, false, 0, 0, 0, e.GetProperty("focused").GetBoolean()),
                _ => throw new JsGameException("JS_GAME_INPUT_REPLAY_TYPE: " + type + " (keyDown, keyUp, pointerDown, pointerUp, pointerMove, wheel, pointerCancel with a finger, movement, focus, text, composition, compositionEnd, gamepadConnect, gamepadDisconnect, gamepad)"),
            };
            replay.events.Add(item);
        }
        return replay;
    }

    private static uint Button(string name, bool down) => name switch
    {
        "left" => down ? 0x201u : 0x202u, "right" => down ? 0x204u : 0x205u, "middle" => down ? 0x207u : 0x208u,
        _ => throw new JsGameException("JS_GAME_INPUT_REPLAY_FIELD: button left, right or middle"),
    };

    private static int PadIndex(int index, int frame) => index is >= 0 and < GameWindow.GamepadCount ? index
        : throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: gamepad index 0 to 3 (got {index} at frame {frame})");
    // The values an event gives; NaN: not given.
    private static double[] PadValues(JsonElement e, int frame)
    {
        var v = new double[JsGamepads.Values]; Array.Fill(v, double.NaN);
        double In(JsonElement p, double least, string what) => p.ValueKind == JsonValueKind.Number && p.GetDouble() is var d && d >= least && d <= 1 ? d
            : throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: gamepad {what} is a number from {least} to 1 (frame {frame})");
        if (e.TryGetProperty("axes", out var axes))
        {
            if (axes.ValueKind != JsonValueKind.Array || axes.GetArrayLength() > JsGamepads.Axes) throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: gamepad axes is an array of up to 4 numbers (frame {frame})");
            int i = 0; foreach (var a in axes.EnumerateArray()) v[i++] = In(a, -1, "axes");
        }
        if (e.TryGetProperty("buttons", out var buttons))
        {
            if (buttons.ValueKind != JsonValueKind.Object) throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: gamepad buttons is an object of number: value (frame {frame})");
            foreach (var b in buttons.EnumerateObject())
                v[JsGamepads.Axes + (int.TryParse(b.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < JsGamepads.Buttons ? n
                    : throw new JsGameException($"JS_GAME_INPUT_REPLAY_FIELD: gamepad button 0 to 16 (got {b.Name} at frame {frame})"))] = In(b.Value, 0, "buttons");
        }
        return v;
    }

    // The key value of a code on a US layout (letters lower case).
    private static string KeyOf(string code) => code switch
    {
        _ when code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4 => char.ToLowerInvariant(code[3]).ToString(),
        _ when code.StartsWith("Digit", StringComparison.Ordinal) && code.Length == 6 => code[5].ToString(),
        "Space" => " ", "ShiftLeft" or "ShiftRight" => "Shift", "ControlLeft" or "ControlRight" => "Control", "AltLeft" or "AltRight" => "Alt",
        _ => code,
    };

    /// <summary>Window owner thread: the events of <paramref name="frame"/>.</summary>
    public void Apply(GameWindow window, int frame)
    {
        while (next < events.Count && events[next].Frame <= frame)
        {
            var e = events[next++]; Applied++;
            switch (e.Type)
            {
                case "keyDown": case "keyUp":
                    bool down = e.Type == "keyDown"; window.ReplayKey(down, e.Code, e.Key, e.Repeat);
                    if (e.Code is "ControlLeft" or "ControlRight" or "AltLeft" or "AltRight") { if (down) held.Add(e.Code); else held.Remove(e.Code); }
                    else if (down && held.Count == 0 && new StringInfo(e.Key).LengthInTextElements == 1) window.ReplayText(new("text", e.Key));
                    break;
                case "text": case "composition": window.ReplayText(e.Text); break;
                case "compositionEnd": if (e.Text.Text.Length > 0) window.ReplayText(e.Text); window.ReplayText(new("end")); break;
                case "wheel": window.ReplayWheel(-(int)e.Message * 120 / 100, e.X, e.Y); break;
                case "movement": window.ReplayMovement(e.X, e.Y); break;
                // The values are let go with the focus, and come back only with the next event.
                case "focus": window.ReplayFocus(e.Focused); if (!e.Focused) foreach (var p in pads) Array.Clear(p); break;
                case "gamepadConnect": connected[e.X] = true; break;
                case "gamepadDisconnect": connected[e.X] = false; Array.Clear(pads[e.X]); break;
                case "gamepad": connected[e.X] = true; if (window.Focused) for (int i = 0; i < e.Pad.Length; i++) if (!double.IsNaN(e.Pad[i])) pads[e.X][i] = e.Pad[i]; break;
                case var type when e.Finger >= 0:
                    window.ReplayTouch(type switch { "pointerDown" => PointerEventKind.Down, "pointerUp" => PointerEventKind.Up, "pointerMove" => PointerEventKind.Move, _ => PointerEventKind.Cancel }, e.Finger, e.X, e.Y); break;
                default: window.ReplayMouse(e.Message, e.X, e.Y); break;
            }
        }
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Applied}/{Count} events");
}
