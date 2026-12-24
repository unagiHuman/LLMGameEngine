using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

// J10: per-monitor DPI on Windows (GameWindowOptions.PerMonitorDpi). The process becomes per-monitor (v2) DPI aware, the
// requested size is in 96-DPI units (like the macOS window's points), Width and Height are device pixels and PixelScale is
// the window's DPI / 96. Windows then neither stretches the window's image nor reports a scaled client. When the window moves
// to a display with another scale it takes the size Windows suggests (WM_DPICHANGED) and SizeRevision changes.
public sealed unsafe partial class GameWindow
{
    private bool perMonitorDpi;

    /// <summary>Make the process per-monitor (v2) DPI aware. Returns the DPI new windows start at (the system DPI), or 0
    /// when the process keeps another awareness (set before, for example by a manifest) and the window stays as before.</summary>
    private static uint EnterPerMonitorDpi()
    {
        DpiNative.SetProcessDpiAwarenessContext(-4);
        return DpiNative.GetAwarenessFromDpiAwarenessContext(DpiNative.GetThreadDpiAwarenessContext()) == 2 ? DpiNative.GetDpiForSystem() : 0;
    }

    private static int Scaled(int value, uint dpi) => (int)Math.Round(value * (dpi / 96.0), MidpointRounding.AwayFromZero);

    private void DpiChanged(nuint key, nint parameter)
    {
        PixelScale = (uint)(key & 0xffff) / 96.0;
        if (fullscreen) CoverDisplay();
        else
        {
            var suggested = *(WindowNative.Rect*)parameter;
            DpiNative.SetWindowPos(window, 0, suggested.Left, suggested.Top, suggested.Right - suggested.Left, suggested.Bottom - suggested.Top, 0x0014);
        }
        UpdateSize();
        SizeRevision++; // the scale changed even when the device pixels did not
    }
}

internal static partial class DpiNative
{
    [LibraryImport("user32.dll")] internal static partial int SetProcessDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] internal static partial nint GetThreadDpiAwarenessContext();
    [LibraryImport("user32.dll")] internal static partial int GetAwarenessFromDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] internal static partial uint GetDpiForSystem();
    [LibraryImport("user32.dll")] internal static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial int AdjustWindowRectExForDpi(ref WindowNative.Rect rect, uint style, int menu, uint extended, uint dpi);
    [LibraryImport("user32.dll")] internal static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
