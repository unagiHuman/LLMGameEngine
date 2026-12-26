using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

// J23: pointer lock (the browser's requestPointerLock). While locked the cursor is hidden and kept in the client area, and
// the mouse reports relative movement (PointerMovement) instead of positions: by default from the cursor's own moves
// (pointer speed and acceleration as the user set them), re-centred after each move as Chrome does on Windows; with
// unadjusted movement from raw input (the device's counts). Pointer samples (buttons) keep coming, at the lock's centre.
// The lock ends on UnlockPointer, on focus loss and when the window closes. macOS refuses (not built there).
public sealed unsafe partial class GameWindow
{
    private bool pointerLocked, lockUnadjusted, replayInput;
    private WindowNative.Point lockFrom; // the cursor's screen position when the lock began (restored on unlock)
    private int lockRequest; // 0 none, 1 lock, 2 lock with unadjusted movement, 3 unlock (any thread; the owner applies it)
    /// <summary>Owner thread: relative mouse movement while the pointer is locked (client pixels, or device counts with
    /// unadjusted movement).</summary>
    public event Action<int, int>? PointerMovement;
    /// <summary>Owner thread: the lock state after a request or a loss (focus, close): locked, and the refusal's code when a
    /// request failed (the state is then unchanged).</summary>
    public event Action<bool, string?>? PointerLockChanged;
    public bool PointerLocked => pointerLocked;

    /// <summary>Asks for the pointer lock (or its end). Any thread: on the owner thread it applies now, else at the next
    /// event pump. The outcome comes as <see cref="PointerLockChanged"/>. A window without the focus refuses
    /// (WINDOW_POINTER_LOCK_NOT_FOCUSED), as a browser does.</summary>
    public void RequestPointerLock(bool locked, bool unadjustedMovement = false)
    {
        int request = locked ? unadjustedMovement ? 2 : 1 : 3;
        if (Environment.CurrentManagedThreadId == owner && !disposed) ApplyLock(request);
        else Volatile.Write(ref lockRequest, request);
    }

    private void TakeLockRequest()
    {
        int request = Interlocked.Exchange(ref lockRequest, 0);
        if (request != 0) ApplyLock(request);
    }

    private void ApplyLock(int request)
    {
        if (request == 3) { if (pointerLocked) Unlock(); return; }
        string? refused = window == 0 ? "WINDOW_POINTER_LOCK_CLOSED: the window is closed"
            : OperatingSystem.IsMacOS() ? "WINDOW_POINTER_LOCK_UNSUPPORTED_MACOS: pointer lock is built for Windows only (no macOS cursor capture; not checked on a Mac)"
            : !focused ? "WINDOW_POINTER_LOCK_NOT_FOCUSED: the window does not have the focus"
            : null;
        if (refused != null) { PointerLockChanged?.Invoke(pointerLocked, refused); return; }
        if (pointerLocked && lockUnadjusted != (request == 2) && !replayInput) OsLock(false);
        bool apply = !pointerLocked || lockUnadjusted != (request == 2);
        lockUnadjusted = request == 2; pointerLocked = true;
        if (apply && !replayInput && !OsLock(true))
        {
            pointerLocked = false;
            PointerLockChanged?.Invoke(false, "WINDOW_POINTER_LOCK_RAW_INPUT: RegisterRawInputDevices failed (" + Marshal.GetLastPInvokeError() + ")");
            return;
        }
        PointerLockChanged?.Invoke(true, null);
    }

    private void Unlock()
    {
        pointerLocked = false;
        if (!replayInput) OsLock(false);
        PointerLockChanged?.Invoke(false, null);
    }

    // The OS side (Windows): hide the cursor over the client area, clip it there, centre it; raw mouse input for unadjusted.
    private bool OsLock(bool on)
    {
        if (OperatingSystem.IsMacOS() || window == 0 && on) return false;
        var device = new LockNative.RawInputDevice { UsagePage = 1, Usage = 2, Flags = on ? 0u : 1u, Target = on ? window : 0 };
        if (on)
        {
            if (lockUnadjusted && LockNative.RegisterRawInputDevices(&device, 1, (uint)sizeof(LockNative.RawInputDevice)) == 0) return false;
            LockNative.GetCursorPos(out lockFrom);
            LockNative.SetCursor(0); ClipToClient(); CentreCursor();
            return true;
        }
        LockNative.ClipCursor(null);
        if (window != 0) LockNative.SetCursorPos(lockFrom.X, lockFrom.Y); // back where the lock began
        LockNative.RegisterRawInputDevices(&device, 1, (uint)sizeof(LockNative.RawInputDevice));
        LockNative.SetCursor(WindowNative.Cursor(0, 32512));
        return true;
    }

    private (int X, int Y) LockCentre => (Width / 2, Height / 2);

    private void ClipToClient()
    {
        WindowNative.ClientRect(window, out var rect);
        var a = new WindowNative.Point { X = rect.Left, Y = rect.Top }; var b = new WindowNative.Point { X = rect.Right, Y = rect.Bottom };
        LockNative.ClientToScreen(window, ref a); LockNative.ClientToScreen(window, ref b);
        var screen = new WindowNative.Rect { Left = a.X, Top = a.Y, Right = b.X, Bottom = b.Y };
        LockNative.ClipCursor(&screen);
    }

    private void CentreCursor()
    {
        var (x, y) = LockCentre; var p = new WindowNative.Point { X = x, Y = y };
        LockNative.ClientToScreen(window, ref p); LockNative.SetCursorPos(p.X, p.Y);
    }

    // Locked: a cursor move is relative movement (then re-centred); with unadjusted movement raw input reports it instead.
    private void LockedMove(int x, int y)
    {
        if (lockUnadjusted && !replayInput) return;
        var (cx, cy) = LockCentre;
        int dx = x - cx, dy = y - cy;
        if (dx == 0 && dy == 0) return;
        PointerMovement?.Invoke(dx, dy);
        if (!replayInput) CentreCursor();
    }

    // WM_INPUT while locked with unadjusted movement: the mouse's relative counts.
    private void RawInput(nint handle)
    {
        if (!pointerLocked || !lockUnadjusted) return;
        uint size = 0;
        uint header = (uint)sizeof(LockNative.RawInputHeader);
        if (LockNative.GetRawInputData(handle, 0x10000003, null, &size, header) != 0 || size == 0 || size > 256) return;
        byte* data = stackalloc byte[256];
        if (LockNative.GetRawInputData(handle, 0x10000003, data, &size, header) != size) return;
        var h = (LockNative.RawInputHeader*)data;
        if (h->Type != 0) return; // RIM_TYPEMOUSE
        byte* mouse = data + header;
        ushort flags = *(ushort*)mouse;
        if ((flags & 1) != 0) return; // MOUSE_MOVE_ABSOLUTE (remote desktop, pen tablets): no relative counts
        int dx = *(int*)(mouse + 12), dy = *(int*)(mouse + 16);
        if (dx != 0 || dy != 0) PointerMovement?.Invoke(dx, dy);
    }

    /// <summary>For checks (Windows): the OS cursor's state and clip rectangle, and the client area, in screen pixels:
    /// "cursor=shown|hidden|none clip=l,t,r,b client=l,t,r,b".</summary>
    public string PointerLockOsState()
    {
        Own();
        if (OperatingSystem.IsMacOS() || window == 0) return "unavailable";
        var info = new LockNative.CursorInfo { Size = (uint)sizeof(LockNative.CursorInfo) };
        LockNative.GetCursorInfo(ref info);
        LockNative.GetClipCursor(out var clip);
        WindowNative.ClientRect(window, out var rect);
        var a = new WindowNative.Point { X = rect.Left, Y = rect.Top }; var b = new WindowNative.Point { X = rect.Right, Y = rect.Bottom };
        LockNative.ClientToScreen(window, ref a); LockNative.ClientToScreen(window, ref b);
        string cursor = info.Cursor == 0 ? "none" : (info.Flags & 1) != 0 ? "shown" : "hidden";
        return $"cursor={cursor} clip={clip.Left},{clip.Top},{clip.Right},{clip.Bottom} client={a.X},{a.Y},{b.X},{b.Y}";
    }

    // ---- J23: input replay (JS products' --input-replay): the same handlers as the OS messages, without OS effects ----
    /// <summary>Input replay: from now on the window takes input only from the Replay* calls and changes no OS state (cursor,
    /// clip, focus, capture). The window counts as focused until <see cref="ReplayFocus"/>(false).</summary>
    public void BeginInputReplay() { Own(); replayInput = true; focused = true; }
    public bool ReplayingInput => replayInput;
    /// <summary>Input replay: the window gains or loses the focus (a loss ends the pointer lock, as the OS message does).</summary>
    public void ReplayFocus(bool on) { Own(); if (!replayInput) return; if (on) focused = true; else LoseFocus(); }
    /// <summary>Input replay: a key as the window's <see cref="Keyboard"/> event reports it.</summary>
    public void ReplayKey(bool down, string code, string key, bool repeat) { Own(); if (replayInput && focused) Keyboard?.Invoke(new WindowKeyEvent(down, code, key, repeat)); }
    /// <summary>Input replay: a mouse message at client pixels (0x200 move, 0x201/0x202 left, 0x204/0x205 right, 0x207/0x208 middle).</summary>
    /// <summary>Input replay: one finger (0 to 9) at client pixels.</summary>
    public void ReplayTouch(Engine.Gameplay.PointerEventKind kind, int finger, int x, int y)
    { Own(); if (replayInput && focused) Pointer(kind, new(x, y), key: new(Engine.Gameplay.InputSource.Touch, "touch" + finger, finger)); }
    public void ReplayMouse(uint message, int x, int y) { Own(); if (replayInput) Process(message, 0, (nint)((y & 0xffff) << 16 | (x & 0xffff))); }
    /// <summary>Input replay: the wheel at a client position (120 per notch, positive away from the user).</summary>
    public void ReplayWheel(int delta, int x, int y) { Own(); if (!replayInput) return; ReplayMouse(0x200, x, y); PresentationWheel?.Invoke(delta); }
    /// <summary>Input replay: relative mouse movement (as raw input or a move from the lock's centre while locked; a move by
    /// that much from the last position otherwise).</summary>
    public void ReplayMovement(int dx, int dy)
    {
        Own(); if (!replayInput) return;
        if (pointerLocked) { PointerMovement?.Invoke(dx, dy); return; }
        ReplayMouse(0x200, pointerX + dx, pointerY + dy);
    }
}

internal static unsafe partial class LockNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct RawInputDevice { internal ushort UsagePage, Usage; internal uint Flags; internal nint Target; }
    [StructLayout(LayoutKind.Sequential)] internal struct RawInputHeader { internal uint Type, Size; internal nint Device, Parameter; }
    [LibraryImport("user32.dll")] internal static partial int ClipCursor(WindowNative.Rect* rect);
    [LibraryImport("user32.dll")] internal static partial nint SetCursor(nint cursor);
    [LibraryImport("user32.dll")] internal static partial int SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] internal static partial int GetCursorPos(out WindowNative.Point point);
    [LibraryImport("user32.dll")] internal static partial int ClientToScreen(nint window, ref WindowNative.Point point);
    [LibraryImport("user32.dll", SetLastError = true)] internal static partial int RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);
    [LibraryImport("user32.dll")] internal static partial uint GetRawInputData(nint input, uint command, void* data, uint* size, uint headerSize);
    [LibraryImport("user32.dll")] internal static partial int GetClipCursor(out WindowNative.Rect rect);
    [StructLayout(LayoutKind.Sequential)] internal struct CursorInfo { internal uint Size, Flags; internal nint Cursor; internal WindowNative.Point Position; }
    [LibraryImport("user32.dll")] internal static partial int GetCursorInfo(ref CursorInfo info);
}
