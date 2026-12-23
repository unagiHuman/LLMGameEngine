using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

/// <summary>J28: one gamepad as XInput reports it (sticks: up and right are positive; triggers 0..255; XINPUT_GAMEPAD_* bits).</summary>
public readonly record struct WindowGamepad(bool Connected, ushort Buttons, byte LeftTrigger, byte RightTrigger, short LeftX, short LeftY, short RightX, short RightY);

public sealed unsafe partial class GameWindow
{
    /// <summary>XInput's number of gamepads.</summary>
    public const int GamepadCount = 4;
    // Asking XInput for a pad that is not there is slow: an empty place is asked again after this.
    private const long EmptyPlaceMilliseconds = 1000;
    private readonly WindowGamepad[] gamepads = new WindowGamepad[GamepadCount];
    private readonly long[] nextGamepadCheck = new long[GamepadCount];

    /// <summary>The gamepads as of the last event pump, any thread. While the window has no focus they stay connected with
    /// nothing pressed; an input replay never reads real ones. A new gamepad is noticed within a second.</summary>
    public void CopyGamepads(Span<WindowGamepad> destination) { lock (gamepads) gamepads.CopyTo(destination); }

    /// <summary>The two motors of a gamepad, 0 to 1, until the next call: any thread. false: no such gamepad (or not Windows).</summary>
    public static bool SetGamepadVibration(int index, double lowFrequency, double highFrequency)
    {
        if (index is < 0 or >= GamepadCount || !OperatingSystem.IsWindows()) return false;
        static ushort Motor(double v) => (ushort)Math.Round(Math.Clamp(v, 0, 1) * 65535);
        var speed = new GamepadNative.Vibration { Low = Motor(lowFrequency), High = Motor(highFrequency) };
        return GamepadNative.SetState((uint)index, ref speed) == 0;
    }

    // Owner thread. false: no gamepad in this place, or an empty place that is not asked yet.
    private bool ReadGamepad(uint user, long now, out WindowNative.Gamepad pad)
    {
        pad = default;
        if (!gamepads[user].Connected && now < nextGamepadCheck[user]) return false;
        bool there = WindowNative.Controller(user, out var state) == 0;
        if (there) pad = state.Pad; else nextGamepadCheck[user] = now + EmptyPlaceMilliseconds;
        lock (gamepads)
            gamepads[user] = there ? new(true, pad.Buttons, pad.LeftTrigger, pad.RightTrigger, pad.LeftX, pad.LeftY, pad.RightX, pad.RightY) : default;
        return there;
    }

    private void ReleaseGamepads() { lock (gamepads) for (int i = 0; i < GamepadCount; i++) gamepads[i] = new WindowGamepad { Connected = gamepads[i].Connected }; }
}

internal static partial class GamepadNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct Vibration { internal ushort Low, High; }
    [LibraryImport("xinput1_4.dll", EntryPoint = "XInputSetState")] internal static partial uint SetState(uint user, ref Vibration speed);
}
