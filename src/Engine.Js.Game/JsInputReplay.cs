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
/// pixels), pointerMove (x, y), movement (dx, dy: relative, as the mouse moves while the pointer is locked), focus
/// (focused: true|false; the window starts focused). With <c>"finger"</c> 0 to 9, pointerDown, pointerMove, pointerUp and
/// pointerCancel are that finger instead of the mouse. Events of a frame run in file order. Limits: 1 MiB, 4096 events.</summary>
internal sealed class JsInputReplay
{
    private readonly record struct Event(int Frame, string Type, string Code, string Key, bool Repeat, uint Message, int X, int Y, bool Focused, int Finger = -1);
    private readonly List<Event> events = [];
    private int next;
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
                "movement" => new(frame, type, null, null, false, 0, Int("dx"), Int("dy"), false),
                "focus" => new(frame, type, null, null, false, 0, 0, 0, e.GetProperty("focused").GetBoolean()),
                _ => throw new JsGameException("JS_GAME_INPUT_REPLAY_TYPE: " + type + " (keyDown, keyUp, pointerDown, pointerUp, pointerMove, pointerCancel with a finger, movement, focus)"),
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
                case "keyDown": case "keyUp": window.ReplayKey(e.Type == "keyDown", e.Code, e.Key, e.Repeat); break;
                case "movement": window.ReplayMovement(e.X, e.Y); break;
                case "focus": window.ReplayFocus(e.Focused); break;
                case var type when e.Finger >= 0:
                    window.ReplayTouch(type switch { "pointerDown" => PointerEventKind.Down, "pointerUp" => PointerEventKind.Up, "pointerMove" => PointerEventKind.Move, _ => PointerEventKind.Cancel }, e.Finger, e.X, e.Y); break;
                default: window.ReplayMouse(e.Message, e.X, e.Y); break;
            }
        }
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Applied}/{Count} events");
}
