using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Engine.Js.Game;

/// <summary>What the window's presentation ran under during --stats, so a fast and a slow run can be told apart from the
/// summary alone: the monitor the window is on (device, refresh rate, bounds), the window rectangle, whether the window
/// was the foreground window (sampled every measured frame; who held the foreground otherwise), the DWM composition
/// clock over the measured span (refreshes and composed frames) and the power source. Win32 only; a failed call is
/// recorded as such, never guessed. Owner thread only.</summary>
internal sealed unsafe class JsPresentState
{
    private readonly nint hwnd;
    private long frames, foreground, iconic;
    private readonly Dictionary<string, long> otherForeground = new();
    private Dictionary<string, object> start;
    private (bool Ok, ulong Refresh, ulong Frame, ulong Dropped, ulong Missed, long Qpc) dwmStart;

    public JsPresentState(nint hwnd) { this.hwnd = hwnd; }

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
        (bool Ok, ulong Refresh, ulong Frame, ulong Dropped, ulong Missed, long Qpc) dwmEnd = Dwm();
        var o = new Dictionary<string, object>
        {
            ["start"] = start ?? new Dictionary<string, object> { ["error"] = "not begun" }, ["end"] = end,
            ["frames"] = frames, ["foregroundFrames"] = foreground, ["foregroundShare"] = frames > 0 ? Math.Round((double)foreground / frames, 4) : 0,
            ["iconicFrames"] = iconic,
            ["otherForeground"] = otherForeground.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
        };
        if (dwmStart.Ok && dwmEnd.Ok && dwmEnd.Qpc > dwmStart.Qpc)
        {
            double seconds = (double)(dwmEnd.Qpc - dwmStart.Qpc) / Stopwatch.Frequency;
            o["dwm"] = new Dictionary<string, object>
            {
                ["seconds"] = Math.Round(seconds, 3),
                ["refreshes"] = dwmEnd.Refresh - dwmStart.Refresh, ["composedFrames"] = dwmEnd.Frame - dwmStart.Frame,
                ["refreshHz"] = Math.Round((dwmEnd.Refresh - dwmStart.Refresh) / seconds, 2),
                ["composedHz"] = Math.Round((dwmEnd.Frame - dwmStart.Frame) / seconds, 2),
                ["framesDropped"] = dwmEnd.Dropped - dwmStart.Dropped, ["framesMissed"] = dwmEnd.Missed - dwmStart.Missed,
            };
        }
        else o["dwm"] = new Dictionary<string, object> { ["error"] = "DwmGetCompositionTimingInfo failed" };
        if (dxgi != null) o["dxgi"] = dxgi;
        return o;
    }

    private Dictionary<string, object> Snapshot()
    {
        var o = new Dictionary<string, object>();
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

    // DWM_TIMING_INFO is byte-packed (pshpack1 in dwmapi.h): 292 bytes. Offsets of the fields read here:
    // cRefresh 36, cFrame 56, cFramesDropped 212, cFramesMissed 220.
    private static (bool Ok, ulong Refresh, ulong Frame, ulong Dropped, ulong Missed, long Qpc) Dwm()
    {
        byte* t = stackalloc byte[292];
        new Span<byte>(t, 292).Clear();
        *(uint*)t = 292;
        long qpc = Stopwatch.GetTimestamp();
        if (DwmGetCompositionTimingInfo(0, t) < 0) return (false, 0, 0, 0, 0, 0);
        return (true, *(ulong*)(t + 36), *(ulong*)(t + 56), *(ulong*)(t + 212), *(ulong*)(t + 220), qpc);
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
