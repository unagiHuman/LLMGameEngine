using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

/// <summary>Bounds the window loop before it samples input. A null rate tracks the window's monitor.</summary>
public sealed class WindowFramePacer : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 220)]
    private struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(184)] public uint DisplayFrequency;
    }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode settings);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint callback, nint argument, bool resume);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    private readonly nint window;
    private readonly double? fixedRate;
    private nint timer, monitor;
    private double period, deadline;
    public double Rate { get; private set; }
    public bool UsedRefreshFallback { get; private set; }
    public bool UsedTimerFallback { get; }

    public WindowFramePacer(nint window, double? framesPerSecond = null)
    {
        if (window == 0) throw new ArgumentException("FRAME_PACER_WINDOW", nameof(window));
        // Keep the relative timer due time representable even for very small positive rates.
        if (framesPerSecond is { } rate && (!double.IsFinite(rate) || rate < 20_000_000d / long.MaxValue || rate > Stopwatch.Frequency))
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond), "FRAME_PACER_RATE");
        this.window = window; fixedRate = framesPerSecond;
        timer = CreateWaitableTimerExW(0, null, 2, 0x100002);
        if (timer == 0) { UsedTimerFallback = true; timer = CreateWaitableTimerExW(0, null, 0, 0x100002); Console.Error.WriteLine("FRAME_PACER_TIMER_FALLBACK: using ordinary waitable timer"); }
        if (timer == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "FRAME_PACER_TIMER_CREATE");
        if (fixedRate is { } value) SetRate(value); else RefreshMonitor();
    }
    private void SetRate(double rate) { Rate = rate; period = Stopwatch.Frequency / rate; deadline = 0; }
    private void RefreshMonitor()
    {
        nint current = MonitorFromWindow(window, 2);
        if (current == monitor && period != 0) return;
        monitor = current;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        bool ok = current != 0 && GetMonitorInfo(current, ref info) && EnumDisplaySettings(info.Device, -1, ref mode) && mode.DisplayFrequency > 1;
        UsedRefreshFallback = !ok;
        SetRate(ok ? mode.DisplayFrequency : 60);
        if (!ok) Console.Error.WriteLine("FRAME_PACER_REFRESH_UNAVAILABLE: using 60 Hz");
    }
    public void Wait()
    {
        ObjectDisposedException.ThrowIf(timer == 0, this);
        if (fixedRate is null) RefreshMonitor();
        double now = Stopwatch.GetTimestamp();
        if (deadline == 0 || now - deadline > period) deadline = now;
        double remaining = deadline - now;
        if (remaining > 0)
        {
            long due = -Math.Max(1, (long)Math.Ceiling(remaining * 10_000_000d / Stopwatch.Frequency));
            if (!SetWaitableTimer(timer, ref due, 0, 0, 0, false)) throw new Win32Exception(Marshal.GetLastWin32Error(), "FRAME_PACER_TIMER_SET");
            if (WaitForSingleObject(timer, uint.MaxValue) != 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "FRAME_PACER_TIMER_WAIT");
        }
        deadline += period;
    }
    public void Dispose() { if (timer != 0) { CloseHandle(timer); timer = 0; } }
}
