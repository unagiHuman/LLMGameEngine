using System.Runtime.InteropServices;

namespace Engine.Js.Game;

/// <summary>Asks Windows not to slow this process for power saving (PROCESS_POWER_THROTTLING_EXECUTION_SPEED off:
/// no EcoQoS, which lowers clock speed and places threads on efficiency cores). Windows applies EcoQoS to processes it
/// judges not to matter to the user, such as one whose window is behind another; a game's simulation threads then take
/// longer per tick. Only this process changes, not a system setting.</summary>
internal static unsafe class JsProcessPower
{
    [StructLayout(LayoutKind.Sequential)] private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    /// <summary>"off (execution speed kept)" when Windows accepted it, else what failed (never thrown: a game still runs).</summary>
    public static string KeepExecutionSpeed()
    {
        if (!OperatingSystem.IsWindows()) return "not Windows";
        // PROCESS_POWER_THROTTLING_CURRENT_VERSION 1; control the execution-speed bit and set it to 0 (never throttle).
        var state = new PowerThrottlingState { Version = 1, ControlMask = 0x1, StateMask = 0 };
        if (SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, &state, (uint)sizeof(PowerThrottlingState)))
            return "off (execution speed kept)";
        return "SetProcessInformation failed: error " + Marshal.GetLastPInvokeError();
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(nint process, int infoClass, void* info, uint size);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
}
