using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Engine.Js.Game;

/// <summary>What the window's presentation ran under during --stats, so a fast and a slow run can be told apart from the
/// summary alone: the monitor the window is on (device, refresh rate, bounds), the window rectangle, whether the window
/// was the foreground window (sampled every measured frame; who held the foreground otherwise), DWM's composition
/// rate at the start and end and the power source. Win32 only; a failed call is
/// recorded as such, never guessed. Owner thread only.</summary>
internal sealed unsafe class JsPresentState
{
    private readonly nint hwnd;
    private long frames, foreground, iconic;
    private readonly Dictionary<string, long> otherForeground = new();
    private Dictionary<string, object> start;
    private (bool Ok, double Hz) dwmStart;

    private readonly Func<bool> focused;
    /// <summary>focused: the window's own focus, used where Win32 does not answer (macOS).</summary>
    public JsPresentState(nint hwnd, Func<bool> focused) { this.hwnd = hwnd; this.focused = focused; }

    /// <summary>Called once when the measured span starts.</summary>
    public void Begin()
    {
        start = Snapshot();
        dwmStart = Dwm();
    }

    /// <summary>Called once per measured frame (cheap: two user32 calls; the owner of another foreground window is
    /// looked up only when it changes).</summary>
    public void Sample()
    {
        frames++;
        if (!OperatingSystem.IsWindows()) { if (focused()) foreground++; return; }
        nint fg = GetForegroundWindow();
        if (fg == hwnd) foreground++;
        else
        {
            if (fg != lastOther) { lastOther = fg; lastOtherName = OwnerName(fg); }
            otherForeground[lastOtherName] = otherForeground.GetValueOrDefault(lastOtherName) + 1;
        }
        if (IsIconic(hwnd)) iconic++;
    }
    private nint lastOther = -1;
    private string lastOtherName = "";

    /// <summary>The summary object (start and end snapshots, foreground share, DWM clock over the span).</summary>
    public Dictionary<string, object> Describe(Dictionary<string, object> dxgi)
    {
        var end = Snapshot();
        var dwmEnd = Dwm();
        var o = new Dictionary<string, object>
        {
            ["start"] = start ?? new Dictionary<string, object> { ["error"] = "not begun" }, ["end"] = end,
            ["frames"] = frames, ["foregroundFrames"] = foreground, ["foregroundShare"] = frames > 0 ? Math.Round((double)foreground / frames, 4) : 0,
            ["iconicFrames"] = iconic,
            ["otherForeground"] = otherForeground.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
        };
        // DWM's own clock (rateRefresh: the rate DWM composes at, which follows one monitor; with monitors of different
        // rates it can differ from the window's monitor). The refresh and frame counters of DWM_TIMING_INFO are not kept
        // current on recent Windows (they move by one or two over seconds), so they are not reported.
        if (dwmStart.Ok && dwmEnd.Ok)
            o["dwm"] = new Dictionary<string, object> { ["refreshHzStart"] = dwmStart.Hz, ["refreshHzEnd"] = dwmEnd.Hz };
        else if (OperatingSystem.IsWindows()) o["dwm"] = new Dictionary<string, object> { ["error"] = "DwmGetCompositionTimingInfo failed" };
        if (dxgi != null) o["dxgi"] = dxgi;
        return o;
    }

    private Dictionary<string, object> Snapshot()
    {
        var o = new Dictionary<string, object>();
        if (!OperatingSystem.IsWindows()) { o["monitor"] = "not recorded on this system"; o["foreground"] = focused(); return o; }
        if (GetWindowRect(hwnd, out var w)) o["window"] = new[] { w.L, w.T, w.R, w.B };
        nint monitor = MonitorFromWindow(hwnd, 2 /* NEAREST */);
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        if (monitor != 0 && GetMonitorInfoW(monitor, &info))
        {
            string device = new string(info.Device, 0, 32).TrimEnd('\0');
            o["monitor"] = device;
            o["monitorBounds"] = new[] { info.Monitor.L, info.Monitor.T, info.Monitor.R, info.Monitor.B };
            o["monitorPrimary"] = (info.Flags & 1) != 0;
            byte* mode = stackalloc byte[220];
            new Span<byte>(mode, 220).Clear();
            *(ushort*)(mode + 68) = 220; // dmSize
            fixed (char* name = device)
                if (EnumDisplaySettingsW(name, -1 /* ENUM_CURRENT_SETTINGS */, mode))
                {
                    o["monitorHz"] = *(uint*)(mode + 184);
                    o["monitorMode"] = $"{*(uint*)(mode + 172)}x{*(uint*)(mode + 176)}";
                }
                else o["monitorHz"] = "EnumDisplaySettings failed";
        }
        else o["monitor"] = "MonitorFromWindow/GetMonitorInfo failed";
        o["foreground"] = GetForegroundWindow() == hwnd;
        if (GetSystemPowerStatus(out var power)) o["acPower"] = power.ACLineStatus switch { 0 => "battery", 1 => "ac", _ => "unknown" };
        return o;
    }

    private static string OwnerName(nint window)
    {
        if (window == 0) return "(none)";
        GetWindowThreadProcessId(window, out uint pid);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (ArgumentException) { return "pid " + pid; }
        catch (InvalidOperationException) { return "pid " + pid; }
    }

    // DWM_TIMING_INFO is byte-packed (pshpack1 in dwmapi.h): 292 bytes; rateRefresh (UNSIGNED_RATIO) at offset 4.
    private static (bool Ok, double Hz) Dwm()
    {
        if (!OperatingSystem.IsWindows()) return (false, 0);
        byte* t = stackalloc byte[292];
        new Span<byte>(t, 292).Clear();
        *(uint*)t = 292;
        if (DwmGetCompositionTimingInfo(0, t) < 0) return (false, 0);
        uint num = *(uint*)(t + 4), den = *(uint*)(t + 8);
        return (true, den == 0 ? 0 : Math.Round((double)num / den, 2));
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfoEx { public uint Size; public Rect Monitor, Work; public uint Flags; public fixed char Device[32]; }
    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, MonitorInfoEx* info);
    [DllImport("user32.dll")] private static extern bool EnumDisplaySettingsW(char* device, int mode, byte* devMode);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(nint hwnd, byte* info);
}
