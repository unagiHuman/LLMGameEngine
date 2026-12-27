using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Numerics;
using Engine.Gameplay;

namespace Engine.Platform.Windows;

public sealed record GameWindowOptions(string Title = "LLMGameEngine", int Width = 1280, int Height = 720, bool Visible = true)
{
    public bool Resizable { get; init; } = true;
    /// <summary>Allow a render host to validate the client extent against its graphics device.</summary>
    public bool DeviceSizedClient { get; init; }
    /// <summary>J10, Windows: make the process per-monitor DPI aware (as the macOS window always is). Width and Height are
    /// then in 96-DPI units, the client is that size times the display's scale in device pixels, <see cref="GameWindow.PixelScale"/>
    /// is the scale, and the window follows a move to a display with another scale. Off by default: the process is then DPI
    /// unaware and Windows stretches the window's image on a scaled display.</summary>
    public bool PerMonitorDpi { get; init; }
}

/// <summary>One owner-thread Win32 window and focused input adapter. Rendering and game update remain caller-owned.</summary>
public sealed unsafe partial class GameWindow : IDisposable
{
    private static readonly ConcurrentDictionary<nint, GameWindow> windows = new();
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly string className = "LLMGameEngine.GameWindow." + Guid.NewGuid().ToString("N");
    private readonly InputActionMap actions;
    private readonly GameSmokeSession smoke = new();
    private readonly WindowScriptSession script = new();
    /// <summary>Owner-thread projection of the same state used by update/render. Required by run-game -Script.</summary>
    public Func<string>? InspectState { get; set; }
    /// <summary>Optional owner-thread cleanup before a close request destroys the window.</summary>
    public Action? BeforeClose { get; set; }
    private readonly HashSet<string> smokeKeys = new(StringComparer.Ordinal);
    private nint window;
    private bool focused, disposed, dragging;
    private int pointerX, pointerY, mouseButtons;
    private Exception? callbackError;
    private readonly HashSet<uint> connectedControllers = [];
    private readonly List<PointerSample> pointerEvents = [];
    private long pointerSequence;
    private bool pointerOverflow, releasingCapture;
    /// <summary>Owner-thread native pointer messages, in dispatch order.</summary>
    public event Action<PointerSample>? PresentationPointer;
    /// <summary>Owner-thread wheel messages in Windows wheel units.</summary>
    public event Action<int>? PresentationWheel;
    public long DroppedPointerSamples { get; private set; }
    public PointerSample[] TakePointerEvents()
    {
        Own(); var result = pointerEvents.ToArray(); pointerEvents.Clear(); pointerOverflow = false; return result;
    }
    private void Pointer(PointerEventKind kind, Vector2 position, PointerButton button = PointerButton.Primary, PointerKey? key = null)
    {
        long next = ++pointerSequence;
        var sample = new PointerSample(next, key ?? new(InputSource.Mouse, "mouse0"), kind, position, button, Width, Height);
        PresentationPointer?.Invoke(sample);
        if (pointerOverflow) { DroppedPointerSamples++; return; }
        if (pointerEvents.Count >= 4096)
        {
            DroppedPointerSamples += pointerEvents.Count + 1; pointerEvents.Clear(); pointerOverflow = true;
            pointerEvents.Add(new(next, new(InputSource.Mouse, "window"), PointerEventKind.CancelAll, Vector2.Zero, SurfaceWidth: Width, SurfaceHeight: Height)); return;
        }
        pointerEvents.Add(sample);
    }
    public GameWindow(InputActionMap actions, GameWindowOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(actions); options ??= new();
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("WINDOW_WINDOWS_ONLY");
        bool validExtent = options.DeviceSizedClient
            ? options.Width >= 16 && options.Height >= 16 && options.Width < int.MaxValue - 65536 && options.Height < int.MaxValue - 65536
            : options.Width is >= 320 and <= 7680 && options.Height is >= 200 and <= 4320;
        if (string.IsNullOrWhiteSpace(options.Title) || options.Title.Length > 512 || !validExtent)
            throw new ArgumentException("WINDOW_OPTIONS", nameof(options));
        this.actions = actions;
        if (OperatingSystem.IsMacOS()) { CreateMac(options); return; }
        nint instance = WindowNative.Module(null);
        fixed (char* name = className)
        {
            var value = new WindowNative.Class { Procedure = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&Route,
                Instance = instance, Name = (nint)name, Cursor = WindowNative.Cursor(0, 32512) };
            if (WindowNative.Register(ref value) == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "WINDOW_REGISTER");
        }
        uint style = options.Resizable ? 0x00cf0000u : 0x00ca0000u;
        uint dpi = options.PerMonitorDpi ? EnterPerMonitorDpi() : 0;
        perMonitorDpi = dpi != 0;
        var rect = new WindowNative.Rect { Right = perMonitorDpi ? Scaled(options.Width, dpi) : options.Width, Bottom = perMonitorDpi ? Scaled(options.Height, dpi) : options.Height };
        if (perMonitorDpi) DpiNative.AdjustWindowRectExForDpi(ref rect, style, 0, 0, dpi); else WindowNative.Adjust(ref rect, style, 0, 0);
        window = WindowNative.Create(0, className, options.Title, style, unchecked((int)0x80000000), unchecked((int)0x80000000),
            rect.Right - rect.Left, rect.Bottom - rect.Top, 0, 0, instance, 0);
        if (window == 0) { WindowNative.Unregister(className, instance); throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "WINDOW_CREATE"); }
        windows.TryAdd(window, this);
        if (perMonitorDpi && DpiNative.GetDpiForWindow(window) is var created and not 0 && created != dpi)
        {   // created on a display with another scale than the system's: take that display's size
            PixelScale = created / 96.0;
            rect = new WindowNative.Rect { Right = Scaled(options.Width, created), Bottom = Scaled(options.Height, created) };
            DpiNative.AdjustWindowRectExForDpi(ref rect, style, 0, 0, created);
            DpiNative.SetWindowPos(window, 0, 0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x0016);
        }
        else if (perMonitorDpi) PixelScale = dpi / 96.0;
        UpdateSize();
        shown = options.Visible;
        if (shown)
        {   // The process's first ShowWindow follows its launcher's STARTUPINFO: `engine dev` starts the game hidden (no console window), so the first call
            // would leave this window hidden too. The second one shows it.
            WindowNative.Show(window, 5); WindowNative.Show(window, 5);
        }
    }
    public nint Handle { get { Own(); return window; } }
    public bool IsOpen => window != 0;
    public bool Focused => focused;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public long SizeRevision { get; private set; }
    public (int X, int Y) PointerPosition => (pointerX, pointerY);
    /// <summary>Dispatches this window's messages and takes one immutable input snapshot.</summary>
    public InputActionSnapshot PumpEvents()
    {
        DispatchEvents();
        return actions.TakeSnapshot();
    }

    /// <summary>Dispatch window events and return an immutable value snapshot.</summary>
    public InputActionValues PumpValues()
    {
        DispatchEvents();
        return actions.TakeValues();
    }

    private void DispatchEvents()
    {
        Own();
        TakeLockRequest(); TakeTextRequest(); TakeFullscreenRequest();
        if (window != 0 && !script.BeginFrame(InspectState)) Close();
        if (window != 0 && OperatingSystem.IsMacOS()) PumpMac();
        // With text input also the messages of the thread's other windows: the input method has hidden ones, and shows no candidate list without them.
        else while (window != 0 && WindowNative.Peek(out var message, TextInput is null ? window : 0, 0, 0, 1) != 0)
        { WindowNative.Translate(ref message); WindowNative.Dispatch(ref message); }
        if (callbackError is { } error) { callbackError = null; throw new InvalidOperationException("WINDOW_CALLBACK", error); }
        if (focused && window != 0 && !OperatingSystem.IsMacOS()) PollControllers();
        if (window != 0 && smoke.Enabled)
        {
            if (!smoke.TryBeginFrame()) Close();
            else
            {
                foreach (string key in smokeKeys.Except(smoke.Keys))
                    actions.Submit(new(InputSource.Keyboard, "smoke", key, 0));
                foreach (string key in smoke.Keys.Except(smokeKeys))
                    actions.Submit(new(InputSource.Keyboard, "smoke", key, 1));
                smokeKeys.Clear(); smokeKeys.UnionWith(smoke.Keys);
            }
        }
    }
    public void Close() { Own(); if (window != 0) { BeforeClose?.Invoke(); if (OperatingSystem.IsMacOS()) DestroyMac(); else WindowNative.Destroy(window); } }
    public void Dispose()
    {
        if (disposed) return; Own();
        Close(); if (!OperatingSystem.IsMacOS()) WindowNative.Unregister(className, WindowNative.Module(null)); disposed = true;
    }
    private void Own()
    { ObjectDisposedException.ThrowIf(disposed, this); if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("WINDOW_OWNER_THREAD"); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Route(nint hwnd, uint message, nuint key, nint parameter)
    {
        if (windows.TryGetValue(hwnd, out var value))
        {
            try { if (value.TextAnswer(message, key, parameter, out nint answer)) return answer; if (value.Process(message, key, parameter)) return 0; }
            catch (Exception error) { value.callbackError ??= error; return 0; }
        }
        return WindowNative.Default(hwnd, message, key, parameter);
    }
    private bool Process(uint message, nuint key, nint parameter)
    {
        if (message == 0x10) { Close(); return true; }
        if (message == 2) { LoseFocus(); windows.TryRemove(window, out _); window = 0; return true; }
        if (message == 5) { UpdateSize(minimized: key == 1); if (pointerLocked && !replayInput) ClipToClient(); return false; }
        if (message == 3) { if (pointerLocked && !replayInput) ClipToClient(); return false; }
        if (message == 0x2e0 && perMonitorDpi) { DpiChanged(key, parameter); return true; }
        if (message == 0x7e && fullscreen && shown && !replayInput) { CoverDisplay(); return false; }
        if (message == 0x20 && pointerLocked && !replayInput && ((long)parameter & 0xffff) == 1) { LockNative.SetCursor(0); return true; }
        if (message == 0xff) { RawInput(parameter); return false; }
        if (message == 7) { focused = true; return false; }
        if (message == 8 || message == 0x1c && key == 0) { LoseFocus(); return false; }
        if (message == 0x215 || message == 0x1f) { if (!releasingCapture) EndMouse(); return false; }
        if (message is 0x100 or 0x101 or 0x104 or 0x105)
        {
            if (focused)
            {
                bool down = message is 0x100 or 0x104;
                Sample(InputSource.Keyboard, "keyboard0", KeyName((int)key), down ? 1 : 0);
                PresentKeyboard((int)key, (uint)(nuint)parameter, down);
            }
            // Leave system keys (including Alt-F4) to DefWindowProc.
            return message is 0x100 or 0x101;
        }
        if (message is 0x102 or 0x10d or 0x10e or 0x10f or 0x282) return TextMessage(message, key, parameter);
        if (message is >= 0x200 and <= 0x20e)
        {
            if (!replayInput && ((long)WindowNative.ExtraInfo() & 0xffffff80L) == 0xff515700L) return false;
            int x = (short)((long)parameter & 0xffff), y = (short)(((long)parameter >> 16) & 0xffff);
            if (message == 0x200 && pointerLocked) { if (focused) LockedMove(x, y); pointerX = x; pointerY = y; return true; }
            if (pointerLocked) (x, y) = LockCentre; // J23: buttons while locked are at the lock's centre
            if (message == 0x200)
            {
                if (dragging && focused)
                { Sample(InputSource.Mouse, "mouse0", "delta-x", Math.Clamp(x - pointerX, -65535, 65535)); Sample(InputSource.Mouse, "mouse0", "delta-y", Math.Clamp(y - pointerY, -65535, 65535)); }
                pointerX = x; pointerY = y; if (focused) Pointer(PointerEventKind.Move, new(x,y)); return true;
            }
            int bit = message is 0x201 or 0x202 ? 1 : message is 0x204 or 0x205 ? 2 : message is 0x207 or 0x208 ? 4 : 0;
            if (bit != 0)
            {
                bool down = message is 0x201 or 0x204 or 0x207;
                if (down) { if (!replayInput) WindowNative.Focus(window); pointerX = x; pointerY = y; mouseButtons |= bit; dragging = true; if (!replayInput) WindowNative.Capture(window); }
                else { mouseButtons &= ~bit; pointerX = x; pointerY = y; }
                if (focused) Sample(InputSource.Mouse, "mouse0", bit == 1 ? "left" : bit == 2 ? "right" : "middle", down ? 1 : 0);
                if (focused) Pointer(down ? PointerEventKind.Down : PointerEventKind.Up, new(x,y), bit == 1 ? PointerButton.Primary : bit == 2 ? PointerButton.Secondary : PointerButton.Middle);
                if (mouseButtons == 0) EndMouse(false); return true;
            }
            if (focused && message == 0x20a)
            {
                int delta = (short)((ulong)key >> 16);
                Sample(InputSource.Mouse, "mouse0", "wheel", delta);
                if (delta != 0) PresentationWheel?.Invoke(delta);
                return true;
            }
        }
        if (message is 0x246 or 0x245 or 0x247)
        {
            uint id = (uint)key & 0xffff;
            if (WindowNative.PointerInfo(id, out var pointer) != 0 && pointer.Type == 2)
            {
                if (message == 0x246) WindowNative.Focus(window);
                string device = "touch" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var point = pointer.Pixel; WindowNative.ToClient(window, ref point);
                var pointerKey = new PointerKey(InputSource.Touch, device, (int)id);
                if ((pointer.Flags & 0x8000) != 0) { actions.Cancel(InputSource.Touch, device); Pointer(PointerEventKind.Cancel, new(point.X,point.Y), key:pointerKey); }
                else if (message == 0x247) { actions.Release(InputSource.Touch, device); Pointer(PointerEventKind.Up, new(point.X,point.Y), key:pointerKey); }
                else if (focused)
                {
                    Pointer(message == 0x246 ? PointerEventKind.Down : PointerEventKind.Move, new(point.X,point.Y), key:pointerKey);
                    Sample(InputSource.Touch, device, "contact", 1);
                    Sample(InputSource.Touch, device, "position-x", Math.Clamp((int)((long)point.X * 32767 / Math.Max(1, Width)), 0, 32767));
                    Sample(InputSource.Touch, device, "position-y", Math.Clamp((int)((long)point.Y * 32767 / Math.Max(1, Height)), 0, 32767));
                }
                return true;
            }
        }
        return false;
    }
    private void Sample(InputSource source, string device, string control, int value)
    { if (actions.Accepts(source, control)) actions.Submit(new(source, device, control, value)); }
    private void LoseFocus() { focused = false; if (pointerLocked) Unlock(); EndMouse(); actions.Cancel(); connectedControllers.Clear(); ReleaseGamepads(); Pointer(PointerEventKind.CancelAll, Vector2.Zero); }
    private void EndMouse(bool cancelPointer = true)
    {
        dragging = false; mouseButtons = 0; actions.Cancel(InputSource.Mouse);
        if (cancelPointer) Pointer(PointerEventKind.Cancel, new(pointerX,pointerY));
        if (window != 0 && !OperatingSystem.IsMacOS() && WindowNative.Captured() == window)
        { releasingCapture = true; try { WindowNative.Release(); } finally { releasingCapture = false; } }
    }
    private void UpdateSize(bool minimized = false)
    {
        WindowNative.ClientRect(window, out var rect);
        int width = minimized ? 0 : Math.Max(0, rect.Right - rect.Left);
        int height = minimized ? 0 : Math.Max(0, rect.Bottom - rect.Top);
        if (Width != width || Height != height) { Width = width; Height = height; SizeRevision++; }
    }
    private static readonly string[] ControllerDevices = ["gamepad0", "gamepad1", "gamepad2", "gamepad3"];
    private void PollControllers()
    {
        if (replayInput) return; // J28: a replay's result does not depend on the pads of this PC
        long now = Environment.TickCount64;
        for (uint user = 0; user < ControllerDevices.Length; user++)
        {
            string device = ControllerDevices[user];
            if (!ReadGamepad(user, now, out var pad))
            { if (connectedControllers.Remove(user)) actions.Cancel(InputSource.Gamepad, device); continue; }
            connectedControllers.Add(user);
            Sample(InputSource.Gamepad, device, "left-x", Math.Max(-32767, (int)pad.LeftX)); Sample(InputSource.Gamepad, device, "left-y", Math.Max(-32767, (int)pad.LeftY));
            Sample(InputSource.Gamepad, device, "right-x", Math.Max(-32767, (int)pad.RightX)); Sample(InputSource.Gamepad, device, "right-y", Math.Max(-32767, (int)pad.RightY));
            Sample(InputSource.Gamepad, device, "left-trigger", pad.LeftTrigger); Sample(InputSource.Gamepad, device, "right-trigger", pad.RightTrigger);
            foreach (var (name, bit) in Buttons) Sample(InputSource.Gamepad, device, name, (pad.Buttons & bit) != 0 ? 1 : 0);
        }
    }
    private static readonly (string, int)[] Buttons = [("a",0x1000),("b",0x2000),("x",0x4000),("y",0x8000),("left-shoulder",0x100),("right-shoulder",0x200),("back",0x20),("start",0x10),("left-stick",0x40),("right-stick",0x80),("dpad-up",1),("dpad-down",2),("dpad-left",4),("dpad-right",8)];
    private static string KeyName(int key) => key switch
    {
        >= 0x41 and <= 0x5a => ((char)(key + 32)).ToString(), >= 0x30 and <= 0x39 => ((char)key).ToString(),
        0x10 => "shift", 0x11 => "control", 0x12 => "alt", 0x20 => "space", 0x1b => "escape", 0x0d => "enter", 0x09 => "tab",
        0x25 => "left", 0x26 => "up", 0x27 => "right", 0x28 => "down", _ => "key-" + key.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)
    };
}
