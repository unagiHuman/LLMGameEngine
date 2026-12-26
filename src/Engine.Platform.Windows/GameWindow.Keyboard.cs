using System.Globalization;
using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

public readonly record struct WindowKeyEvent(bool Down, string Code, string Key, bool Repeat);

public sealed unsafe partial class GameWindow
{
    /// <summary>Focused native key messages, including repeat, independent of the game action map.</summary>
    public event Action<WindowKeyEvent>? Keyboard;

    private void PresentKeyboard(int virtualKey, uint flags, bool down)
    {
        if (Keyboard is not { } listener) return;
        int scan = (int)(flags >> 16) & 255;
        bool extended = (flags & (1u << 24)) != 0;
        // A key the input method took (VK_PROCESSKEY): the key value "Process", the code from its place on the keyboard.
        var code = KeyCode(virtualKey == 0xe5 ? (int)ImeNative.VirtualKey((uint)(extended ? 0xe000 | scan : scan), 3) : virtualKey, scan, extended);
        listener(new(down, code, KeyValue(virtualKey, scan), down && (flags & (1u << 30)) != 0));
    }

    private static string KeyCode(int key, int scan, bool extended)
    {
        // The set-1 scan positions are independent of the current keyboard layout.
        if (!extended)
        {
            if (scan is >= 0x02 and <= 0x0b) return "Digit" + "1234567890"[scan - 0x02];
            if (scan is >= 0x10 and <= 0x19) return "Key" + "QWERTYUIOP"[scan - 0x10];
            if (scan is >= 0x1e and <= 0x26) return "Key" + "ASDFGHJKL"[scan - 0x1e];
            if (scan is >= 0x2c and <= 0x32) return "Key" + "ZXCVBNM"[scan - 0x2c];
            string? code = scan switch
            {
                0x0c => "Minus", 0x0d => "Equal", 0x1a => "BracketLeft", 0x1b => "BracketRight",
                0x27 => "Semicolon", 0x28 => "Quote", 0x29 => "Backquote", 0x2b => "Backslash",
                0x33 => "Comma", 0x34 => "Period", 0x35 => "Slash", 0x56 => "IntlBackslash",
                0x47 => "Numpad7", 0x48 => "Numpad8", 0x49 => "Numpad9", 0x4a => "NumpadSubtract",
                0x4b => "Numpad4", 0x4c => "Numpad5", 0x4d => "Numpad6", 0x4e => "NumpadAdd",
                0x4f => "Numpad1", 0x50 => "Numpad2", 0x51 => "Numpad3", 0x52 => "Numpad0",
                0x53 => "NumpadDecimal", 0x37 => "NumpadMultiply", _ => null
            };
            if (code is not null && key is not (0x13 or 0x90 or 0x91 or 0x2c)) return code;
        }
        if (key is >= 0x70 and <= 0x87) return FunctionKey(key);
        return key switch
        {
            0x10 => scan == 0x36 ? "ShiftRight" : "ShiftLeft",
            0x11 => extended ? "ControlRight" : "ControlLeft",
            0x12 => extended ? "AltRight" : "AltLeft",
            0x0d => extended ? "NumpadEnter" : "Enter",
            0x5b => "MetaLeft", 0x5c => "MetaRight", 0x6f => "NumpadDivide", 0x20 => "Space",
            _ => NamedKey(key) ?? "Unidentified"
        };
    }

    private static string KeyValue(int key, int scan)
    {
        if (NamedKey(key) is { } named) return named;
        if (key is >= 0x70 and <= 0x87) return FunctionKey(key);
        switch (key)
        {
            case 0x10: return "Shift";
            case 0x11: return "Control";
            case 0x12: return "Alt";
            case 0x5b: case 0x5c: return "Meta";
        }
        byte* state = stackalloc byte[256];
        char* buffer = stackalloc char[8];
        if (WindowNative.GetKeyboardState(state) == 0) return "Unidentified";
        // Bit 2 keeps this read from consuming the layout's pending dead key.
        int length = WindowNative.ToUnicode((uint)key, (uint)scan, state, buffer, 8, 4);
        if (length < 0) return "Dead";
        return length > 0 && !char.IsControl(buffer[0]) ? new string(buffer, 0, length) : "Unidentified";
    }

    private static string FunctionKey(int key) => "F" + (key - 0x6f).ToString(CultureInfo.InvariantCulture);
    private static string? NamedKey(int key) => key switch
    {
        0x08 => "Backspace", 0x09 => "Tab", 0x0d => "Enter", 0x13 => "Pause", 0x14 => "CapsLock",
        0x1b => "Escape", 0x21 => "PageUp", 0x22 => "PageDown", 0x23 => "End", 0x24 => "Home",
        0x25 => "ArrowLeft", 0x26 => "ArrowUp", 0x27 => "ArrowRight", 0x28 => "ArrowDown",
        0x2c => "PrintScreen", 0x2d => "Insert", 0x2e => "Delete", 0x5d => "ContextMenu",
        0x90 => "NumLock", 0x91 => "ScrollLock", 0xe5 => "Process", _ => null
    };
}

internal static partial class WindowNative
{
    [LibraryImport("user32.dll")]
    internal static unsafe partial int GetKeyboardState(byte* state);
    [LibraryImport("user32.dll")]
    internal static unsafe partial int ToUnicode(uint key, uint scan, byte* state, char* buffer, int capacity, uint flags);
}
