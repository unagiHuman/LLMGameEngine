using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

// Fullscreen (the browser's requestFullscreen): the window without its frame, over the whole display it is on, as Chrome does it.
// The display's mode does not change and other windows can come in front; leaving restores the frame, the place and the size
// (also a maximized one). A hidden window and an input replay change the state only. Windows; macOS refuses (not built there).
public sealed unsafe partial class GameWindow
{
    private const nint Frame = 0x00cf0000; // WS_OVERLAPPEDWINDOW
    private bool fullscreen, shown;
    private nint framedStyle;
    private FullscreenNative.Placement framed;
    private int fullscreenRequest; // 0 none, 1 enter, 2 leave (any thread; the owner applies it)
    /// <summary>Owner thread: the state after a request, and the refusal's code when it failed (the state is then unchanged).
    /// The window has its new size by then.</summary>
    public event Action<bool, string?>? FullscreenChanged;
    public bool Fullscreen => fullscreen;

    /// <summary>Asks for fullscreen (or its end). Any thread: on the owner thread it applies now, else at the next event
    /// pump. The outcome comes as <see cref="FullscreenChanged"/>.</summary>
    public void RequestFullscreen(bool on)
    {
        if (Environment.CurrentManagedThreadId == owner && !disposed) ApplyFullscreen(on);
        else Volatile.Write(ref fullscreenRequest, on ? 1 : 2);
    }

    private void TakeFullscreenRequest()
    {
        int request = Interlocked.Exchange(ref fullscreenRequest, 0);
        if (request != 0) ApplyFullscreen(request == 1);
    }

    private void ApplyFullscreen(bool on)
    {
        string? refused = window == 0 ? "WINDOW_FULLSCREEN_CLOSED: the window is closed"
            : OperatingSystem.IsMacOS() ? "WINDOW_FULLSCREEN_UNSUPPORTED_MACOS: fullscreen is built for Windows only" : null;
        if (refused == null && on != fullscreen && shown && !replayInput && !(on ? EnterFullscreen() : LeaveFullscreen()))
            refused = "WINDOW_FULLSCREEN: Windows refused the change (" + Marshal.GetLastPInvokeError() + ")";
        if (refused == null) fullscreen = on;
        FullscreenChanged?.Invoke(fullscreen, refused);
    }

    private bool EnterFullscreen()
    {
        framed.Length = (uint)sizeof(FullscreenNative.Placement);
        if (FullscreenNative.GetWindowPlacement(window, ref framed) == 0) return false;
        framedStyle = FullscreenNative.GetWindowLongPtr(window, -16);
        FullscreenNative.SetWindowLongPtr(window, -16, framedStyle & ~Frame);
        if (CoverDisplay()) return true;
        LeaveFullscreen();
        return false;
    }

    private bool LeaveFullscreen()
    {
        // The style now has the visibility and the minimized state; the frame and the maximized state come back.
        FullscreenNative.SetWindowLongPtr(window, -16, FullscreenNative.GetWindowLongPtr(window, -16) | framedStyle & Frame);
        bool done = FullscreenNative.SetWindowPlacement(window, ref framed) != 0;
        return DpiNative.SetWindowPos(window, 0, 0, 0, 0, 0, 0x0237) != 0 && done; // no size, move or order; the frame changed
    }

    // Over the display the window is on; also after its resolution or scale changed.
    private bool CoverDisplay()
    {
        var info = new FullscreenNative.Monitor { Size = (uint)sizeof(FullscreenNative.Monitor) };
        if (FullscreenNative.GetMonitorInfo(FullscreenNative.MonitorFromWindow(window, 2), ref info) == 0) return false;
        var r = info.Whole;
        return DpiNative.SetWindowPos(window, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x0220) != 0; // on top now, not kept there
    }
}

internal static partial class FullscreenNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct Placement { internal uint Length, Flags, Show; internal WindowNative.Point Minimized, Maximized; internal WindowNative.Rect Normal; }
    [StructLayout(LayoutKind.Sequential)] internal struct Monitor { internal uint Size; internal WindowNative.Rect Whole, Work; internal uint Flags; }
    [LibraryImport("user32.dll", SetLastError = true)] internal static partial int GetWindowPlacement(nint window, ref Placement placement);
    [LibraryImport("user32.dll", SetLastError = true)] internal static partial int SetWindowPlacement(nint window, ref Placement placement);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] internal static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] internal static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32.dll")] internal static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)] internal static partial int GetMonitorInfo(nint monitor, ref Monitor info);
}
