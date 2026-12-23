using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Gameplay;

namespace Engine.Platform.Windows;

/// <summary>macOS: the handle is a CAMetalLayer, which the Vulkan presenter turns into a Metal surface. A hidden window is
/// only the layer (off-screen frames and captures), sized in pixels. A visible window is an NSWindow hosting the layer: the
/// requested size is in points, so Width and Height are that size times <see cref="PixelScale"/>; with DeviceSizedClient
/// and without PerMonitorDpi it is in pixels, as on Windows. It needs the process's
/// main thread. Pointer positions are pixels from the top left, as on Windows.</summary>
public sealed unsafe partial class GameWindow
{
    private nint macWindow, macView;
    private bool macClose, macActivated;
    private double macWheel;
    private readonly HashSet<int> macModifiers = [];
    private static nint macApplication, macDelegate;

    /// <summary>macOS: pixels per point of the display the window is on (2 on a Retina display; 1 for a hidden window).
    /// Windows: the display's DPI / 96 with <see cref="GameWindowOptions.PerMonitorDpi"/>, else 1 (a DPI unaware window).</summary>
    public double PixelScale { get; private set; } = 1;

    private void CreateMac(GameWindowOptions options)
    {
        // AppKit first: the methods it adds to CALayer are missing when a layer class was used before it loaded.
        if (options.Visible) NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");
        nint pool = MacNative.PoolPush();
        try
        {
            nint layer = MacNative.Send(MacNative.Send(MacNative.Class("CAMetalLayer"), "alloc"), "init");
            if (layer == 0) throw new InvalidOperationException("WINDOW_CREATE");
            window = layer;
            if (!options.Visible)
            {
                MacNative.SendRect(layer, MacNative.Selector("setBounds:"), new(0, 0, options.Width, options.Height));
                MacNative.SendSize(layer, MacNative.Selector("setDrawableSize:"), new(options.Width, options.Height));
                Width = options.Width; Height = options.Height; SizeRevision++;
                return;
            }
            if (MacNative.SendBool(MacNative.Class("NSThread"), "isMainThread") == 0)
            { MacNative.Send(layer, "release"); window = 0; throw new InvalidOperationException("WINDOW_MAC_MAIN_THREAD: macOS shows windows only from the process's main thread."); }
            StartMacApplication();
            // titled, closable, miniaturizable (and resizable); buffered backing
            nuint style = options.Resizable ? 15u : 7u;
            macWindow = MacNative.SendInitWindow(MacNative.Send(MacNative.Class("NSWindow"), "alloc"),
                MacNative.Selector("initWithContentRect:styleMask:backing:defer:"), new(0, 0, options.Width, options.Height), style, 2, 0);
            if (macWindow == 0) { MacNative.Send(layer, "release"); window = 0; throw new InvalidOperationException("WINDOW_CREATE"); }
            MacNative.Send(macWindow, "setReleasedWhenClosed:", 0);
            MacNative.Send(macWindow, "setTitle:", MacNative.Text(options.Title));
            MacNative.Send(macWindow, "setDelegate:", macDelegate);
            MacNative.Send(macWindow, "setAcceptsMouseMovedEvents:", 1);
            macView = MacNative.Send(macWindow, "contentView");
            MacNative.Send(macView, "setLayer:", layer); // before wantsLayer: the view hosts this layer
            MacNative.Send(macView, "setWantsLayer:", 1);
            MacNative.Send(layer, "setOpaque:", 1);
            windows.TryAdd(macWindow, this);
            // A size in device pixels (captures, --width/--height), as on Windows without PerMonitorDpi.
            if (options.DeviceSizedClient && !options.PerMonitorDpi)
            {
                double scale = MacNative.SendDouble(macWindow, MacNative.Selector("backingScaleFactor"));
                MacNative.SendSize(macWindow, MacNative.Selector("setContentSize:"), new(options.Width / scale, options.Height / scale));
            }
            UpdateMacSize();
            MacNative.Send(macWindow, "center");
            MacNative.Send(macWindow, "makeKeyAndOrderFront:", 0);
            MacNative.Send(macApplication, "activateIgnoringOtherApps:", 1);
        }
        finally { MacNative.PoolPop(pool); }
    }

    private static void StartMacApplication()
    {
        if (macApplication != 0) return;
        nint type = MacNative.AllocateClass(MacNative.Class("NSObject"), "LLMGameEngineWindowDelegate", 0);
        MacNative.AddMethod(type, MacNative.Selector("windowShouldClose:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)&MacShouldClose, "c@:@");
        MacNative.AddMethod(type, MacNative.Selector("applicationShouldTerminate:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nuint>)&MacShouldTerminate, "Q@:@");
        MacNative.RegisterClass(type);
        macDelegate = MacNative.Send(MacNative.Send(type, "alloc"), "init");
        macApplication = MacNative.Send(MacNative.Class("NSApplication"), "sharedApplication");
        MacNative.Send(macApplication, "setActivationPolicy:", 0); // a program without a bundle still gets a Dock icon and keys
        MacNative.Send(macApplication, "setDelegate:", macDelegate);
        MacNative.Send(macApplication, "finishLaunching");
    }

    // The close button and Quit end the window at the next pump, through Close() and BeforeClose.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte MacShouldClose(nint self, nint selector, nint sender)
    { if (windows.TryGetValue(sender, out var value)) value.macClose = true; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint MacShouldTerminate(nint self, nint selector, nint sender)
    { foreach (var value in windows.Values) value.macClose = true; return 0; }

    private void PumpMac()
    {
        if (macWindow == 0) return;
        nint pool = MacNative.PoolPush();
        try
        {
            nint mode = MacNative.Text("kCFRunLoopDefaultMode");
            while (MacNative.NextEvent(macApplication, MacNative.Selector("nextEventMatchingMask:untilDate:inMode:dequeue:"), nuint.MaxValue, 0, mode, 1) is var e && e != 0)
            {
                // Events of every window arrive here; each goes to its own window's input.
                bool handled = windows.TryGetValue(MacNative.Send(e, "window"), out var target) && target.ProcessMac(e);
                if (!handled) MacNative.Send(macApplication, "sendEvent:", e);
            }
            // Once more after the launch events: macOS ignores an activation asked before they were handled.
            if (!macActivated) { macActivated = true; MacNative.Send(macApplication, "activateIgnoringOtherApps:", 1); }
            bool key = MacNative.SendBool(macWindow, "isKeyWindow") != 0;
            if (key && !focused) focused = true;
            else if (!key && focused) { macModifiers.Clear(); LoseFocus(); }
            UpdateMacSize();
        }
        finally { MacNative.PoolPop(pool); }
        if (macClose) Close();
    }

    private void UpdateMacSize()
    {
        var bounds = MacNative.SendGetRect(macView, MacNative.Selector("bounds"));
        double scale = MacNative.SendDouble(macWindow, MacNative.Selector("backingScaleFactor"));
        int width = (int)Math.Round(bounds.Width * scale), height = (int)Math.Round(bounds.Height * scale);
        if (Width == width && Height == height && PixelScale == scale) return;
        MacNative.SendDoubleValue(window, MacNative.Selector("setContentsScale:"), scale);
        MacNative.SendRect(window, MacNative.Selector("setBounds:"), new(0, 0, bounds.Width, bounds.Height));
        Width = width; Height = height; PixelScale = scale; SizeRevision++;
    }

    // Returns true when AppKit must not see the event (a key it would answer with a beep).
    private bool ProcessMac(nint e)
    {
        int type = (int)MacNative.Send(e, "type");
        if (type is 10 or 11)
        {
            int code = MacNative.SendShort(e, MacNative.Selector("keyCode")); ulong flags = (ulong)MacNative.Send(e, "modifierFlags");
            bool down = type == 10, command = (flags & 0x100000) != 0;
            string plain = MacNative.String(MacNative.Send(e, "charactersIgnoringModifiers"));
            if (down && command && plain is "q" or "w") { macClose = true; return true; }
            var (name, virtualKey) = MacKey(code);
            if (!focused) return true;
            // With Control or Command held the produced text is a control character; the DOM names the key itself.
            string text = (flags & 0x140000) != 0 ? plain : MacNative.String(MacNative.Send(e, "characters"));
            string value = NamedKey(virtualKey) ?? (virtualKey is >= 0x70 and <= 0x87 ? FunctionKey(virtualKey)
                : text.Length == 0 ? "Dead" : char.IsControl(text[0]) ? "Unidentified" : text);
            MacKeyboard(down, name, value, virtualKey, down && MacNative.SendBool(e, "isARepeat") != 0);
            return true;
        }
        if (type == 12)
        {
            int code = MacNative.SendShort(e, MacNative.Selector("keyCode")); ulong flags = (ulong)MacNative.Send(e, "modifierFlags");
            var (any, side, value) = code switch
            {
                0x38 => (0x20000u, 0x2u, "Shift"), 0x3c => (0x20000u, 0x4u, "Shift"),
                0x3b => (0x40000u, 0x1u, "Control"), 0x3e => (0x40000u, 0x2000u, "Control"),
                0x3a => (0x80000u, 0x20u, "Alt"), 0x3d => (0x80000u, 0x40u, "Alt"),
                0x37 => (0x100000u, 0x8u, "Meta"), 0x36 => (0x100000u, 0x10u, "Meta"),
                0x39 => (0x10000u, 0u, "CapsLock"), _ => (0u, 0u, "")
            };
            if (any == 0 || !focused) return false;
            // The side bits tell the two keys of a pair apart; an event without them toggles the key.
            bool sided = (flags & 0x207f) != 0 && side != 0;
            bool down = (flags & any) != 0 && (sided ? (flags & side) != 0 : side == 0 || !macModifiers.Contains(code));
            if (down) macModifiers.Add(code); else macModifiers.Remove(code);
            var (name, virtualKey) = MacKey(code);
            MacKeyboard(down, name, value, virtualKey, false);
            return false;
        }
        if (type is not ((>= 1 and <= 7) or 22 or (>= 25 and <= 27))) return false;
        var at = MacNative.SendPoint(e, MacNative.Selector("locationInWindow"));
        double viewHeight = MacNative.SendGetRect(macView, MacNative.Selector("bounds")).Height;
        int x = (int)Math.Floor(at.X * PixelScale), y = (int)Math.Floor((viewHeight - at.Y) * PixelScale);
        bool inside = x >= 0 && y >= 0 && x < Width && y < Height;
        if (type is 5 or 6 or 7 or 27)
        {
            if (!inside && mouseButtons == 0) return false; // the title bar or outside; a drag keeps reporting
            if (dragging && focused)
            { Sample(InputSource.Mouse, "mouse0", "delta-x", Math.Clamp(x - pointerX, -65535, 65535)); Sample(InputSource.Mouse, "mouse0", "delta-y", Math.Clamp(y - pointerY, -65535, 65535)); }
            pointerX = x; pointerY = y; if (focused) Pointer(PointerEventKind.Move, new(x, y)); return false;
        }
        if (type == 22)
        {
            if (!focused || !inside) return false;
            // A trackpad reports points (100 points = one 120-unit notch, as the DOM sees them); a wheel reports lines.
            double moved = MacNative.SendDouble(e, MacNative.Selector("scrollingDeltaY")) * (MacNative.SendBool(e, "hasPreciseScrollingDeltas") != 0 ? 1.2 : 120);
            macWheel += moved; int delta = (int)Math.Clamp(macWheel, -32767, 32767); macWheel -= delta;
            if (delta != 0) { Sample(InputSource.Mouse, "mouse0", "wheel", delta); PresentationWheel?.Invoke(delta); }
            return false;
        }
        int bit = type is 1 or 2 ? 1 : type is 3 or 4 ? 2 : MacNative.Send(e, "buttonNumber") == 2 ? 4 : 0;
        if (bit == 0) return false;
        bool press = type is 1 or 3 or 25;
        if (press ? !inside : (mouseButtons & bit) == 0) return false;
        // The click that activates the window is also the page's click, as on Windows.
        if (press && !focused && MacNative.SendBool(macWindow, "isKeyWindow") != 0) focused = true;
        if (press) { mouseButtons |= bit; dragging = true; } else mouseButtons &= ~bit;
        pointerX = x; pointerY = y;
        if (focused)
        {
            Sample(InputSource.Mouse, "mouse0", bit == 1 ? "left" : bit == 2 ? "right" : "middle", press ? 1 : 0);
            Pointer(press ? PointerEventKind.Down : PointerEventKind.Up, new(x, y), bit == 1 ? PointerButton.Primary : bit == 2 ? PointerButton.Secondary : PointerButton.Middle);
        }
        if (mouseButtons == 0) EndMouse(false);
        return false;
    }

    private void MacKeyboard(bool down, string code, string key, int virtualKey, bool repeat)
    {
        Sample(InputSource.Keyboard, "keyboard0", KeyName(virtualKey), down ? 1 : 0);
        Keyboard?.Invoke(new(down, code, key, repeat));
    }

    // A macOS key position as the DOM code and the Windows virtual key that names the engine's action-map controls.
    private static (string Code, int VirtualKey) MacKey(int key)
    {
        const string letters = "ASDFHGZXCV\0BQWERYT"; // 0x00..0x11
        if (key < letters.Length && letters[key] != '\0') return ("Key" + letters[key], letters[key]);
        return key switch
        {
            0x12 => ("Digit1", '1'), 0x13 => ("Digit2", '2'), 0x14 => ("Digit3", '3'), 0x15 => ("Digit4", '4'), 0x17 => ("Digit5", '5'),
            0x16 => ("Digit6", '6'), 0x1a => ("Digit7", '7'), 0x1c => ("Digit8", '8'), 0x19 => ("Digit9", '9'), 0x1d => ("Digit0", '0'),
            0x1f => ("KeyO", 'O'), 0x20 => ("KeyU", 'U'), 0x22 => ("KeyI", 'I'), 0x23 => ("KeyP", 'P'), 0x25 => ("KeyL", 'L'),
            0x26 => ("KeyJ", 'J'), 0x28 => ("KeyK", 'K'), 0x2d => ("KeyN", 'N'), 0x2e => ("KeyM", 'M'),
            0x0a => ("IntlBackslash", 0xe2), 0x18 => ("Equal", 0xbb), 0x1b => ("Minus", 0xbd), 0x1e => ("BracketRight", 0xdd), 0x21 => ("BracketLeft", 0xdb),
            0x27 => ("Quote", 0xde), 0x29 => ("Semicolon", 0xba), 0x2a => ("Backslash", 0xdc), 0x2b => ("Comma", 0xbc), 0x2c => ("Slash", 0xbf),
            0x2f => ("Period", 0xbe), 0x32 => ("Backquote", 0xc0), 0x5d => ("IntlYen", 0xdc), 0x5e => ("IntlRo", 0xe2), 0x66 => ("Lang2", 0x1a), 0x68 => ("Lang1", 0x16),
            0x24 => ("Enter", 0x0d), 0x4c => ("NumpadEnter", 0x0d), 0x30 => ("Tab", 0x09), 0x31 => ("Space", 0x20), 0x33 => ("Backspace", 0x08), 0x35 => ("Escape", 0x1b),
            0x38 => ("ShiftLeft", 0x10), 0x3c => ("ShiftRight", 0x10), 0x3b => ("ControlLeft", 0x11), 0x3e => ("ControlRight", 0x11),
            0x3a => ("AltLeft", 0x12), 0x3d => ("AltRight", 0x12), 0x37 => ("MetaLeft", 0x5b), 0x36 => ("MetaRight", 0x5c), 0x39 => ("CapsLock", 0x14),
            0x7b => ("ArrowLeft", 0x25), 0x7c => ("ArrowRight", 0x27), 0x7d => ("ArrowDown", 0x28), 0x7e => ("ArrowUp", 0x26),
            0x73 => ("Home", 0x24), 0x77 => ("End", 0x23), 0x74 => ("PageUp", 0x21), 0x79 => ("PageDown", 0x22), 0x75 => ("Delete", 0x2e), 0x72 => ("Insert", 0x2d),
            0x52 => ("Numpad0", 0x60), 0x53 => ("Numpad1", 0x61), 0x54 => ("Numpad2", 0x62), 0x55 => ("Numpad3", 0x63), 0x56 => ("Numpad4", 0x64),
            0x57 => ("Numpad5", 0x65), 0x58 => ("Numpad6", 0x66), 0x59 => ("Numpad7", 0x67), 0x5b => ("Numpad8", 0x68), 0x5c => ("Numpad9", 0x69),
            0x41 => ("NumpadDecimal", 0x6e), 0x43 => ("NumpadMultiply", 0x6a), 0x45 => ("NumpadAdd", 0x6b), 0x4b => ("NumpadDivide", 0x6f), 0x4e => ("NumpadSubtract", 0x6d),
            0x51 => ("NumpadEqual", 0x92), 0x47 => ("NumLock", 0x90),
            0x7a => ("F1", 0x70), 0x78 => ("F2", 0x71), 0x63 => ("F3", 0x72), 0x76 => ("F4", 0x73), 0x60 => ("F5", 0x74), 0x61 => ("F6", 0x75),
            0x62 => ("F7", 0x76), 0x64 => ("F8", 0x77), 0x65 => ("F9", 0x78), 0x6d => ("F10", 0x79), 0x67 => ("F11", 0x7a), 0x6f => ("F12", 0x7b),
            _ => ("Unidentified", 0xff)
        };
    }

    private void DestroyMac()
    {
        if (macWindow != 0)
        {
            nint pool = MacNative.PoolPush();
            try
            {
                windows.TryRemove(macWindow, out _);
                MacNative.Send(macWindow, "setDelegate:", 0);
                MacNative.Send(macWindow, "close");
                MacNative.Send(macWindow, "release");
                macWindow = macView = 0;
            }
            finally { MacNative.PoolPop(pool); }
        }
        nint layer = window;
        LoseFocus();
        window = 0;
        MacNative.Send(layer, "release");
    }
}

internal static unsafe partial class MacNative
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    internal readonly record struct Rect(double X, double Y, double Width, double Height);
    internal readonly record struct Size(double Width, double Height);
    internal readonly record struct Point(double X, double Y);
    private static readonly Dictionary<string, nint> selectors = new(StringComparer.Ordinal);
    [LibraryImport(ObjC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)] internal static partial nint Class(string name);
    [LibraryImport(ObjC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Register(string name);
    internal static nint Selector(string name)
    { lock (selectors) return selectors.TryGetValue(name, out nint value) ? value : selectors[name] = Register(name); }
    internal static nint Send(nint target, string selector) => Send(target, Selector(selector));
    internal static nint Send(nint target, string selector, nint value) => Send(target, Selector(selector), value);
    internal static byte SendBool(nint target, string selector) => SendByte(target, Selector(selector));
    /// <summary>An autoreleased NSString.</summary>
    internal static nint Text(string value)
    { fixed (char* p = value) return SendCharacters(Class("NSString"), Selector("stringWithCharacters:length:"), p, (nuint)value.Length); }
    internal static string String(nint value) => value == 0 ? "" : Marshal.PtrToStringUTF8(Send(value, "UTF8String")) ?? "";

    [LibraryImport(ObjC, EntryPoint = "objc_autoreleasePoolPush")] internal static partial nint PoolPush();
    [LibraryImport(ObjC, EntryPoint = "objc_autoreleasePoolPop")] internal static partial void PoolPop(nint pool);
    [LibraryImport(ObjC, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)] internal static partial nint AllocateClass(nint parent, string name, nuint extra);
    [LibraryImport(ObjC, EntryPoint = "objc_registerClassPair")] internal static partial void RegisterClass(nint type);
    [LibraryImport(ObjC, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)] internal static partial byte AddMethod(nint type, nint selector, nint function, string signature);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial nint Send(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial nint Send(nint target, nint selector, nint value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial byte SendByte(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial ushort SendShort(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial double SendDouble(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial void SendDoubleValue(nint target, nint selector, double value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial Point SendPoint(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial Rect SendGetRect(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial void SendRect(nint target, nint selector, Rect value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial void SendSize(nint target, nint selector, Size value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint SendCharacters(nint target, nint selector, char* text, nuint length);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial nint SendInitWindow(nint target, nint selector, Rect content, nuint style, nuint backing, byte defer);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] internal static partial nint NextEvent(nint target, nint selector, nuint mask, nint until, nint mode, byte dequeue);
}
