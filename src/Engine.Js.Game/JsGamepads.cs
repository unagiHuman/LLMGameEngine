using Engine.Platform.Windows;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>J28: the gamepads of a JS game's page, as the browser's Gamepad API numbers them (js/engine/gamepad.js is the
/// page's half). Once a frame the window's XInput state, or an input replay's, goes into an array the page shares:
/// per gamepad [shown, change count, 4 axes (down is positive), 17 buttons]. As in a browser, a gamepad is shown after its
/// first button press; a development reload does not ask for another one. Page thread, but for the window's own lock.</summary>
internal sealed class JsGamepads(GameWindow window, JsInputReplay replay, bool real)
{
    public const int Axes = 4, Buttons = 17, Values = Axes + Buttons;
    private const int Stride = 2 + Values, Count = GameWindow.GamepadCount;
    /// <summary>XINPUT_GAMEPAD_TRIGGER_THRESHOLD, from which Chrome calls a button pressed.</summary>
    public const double PressedFrom = 30.0 / 255;
    private readonly WindowGamepad[] raw = new WindowGamepad[Count];
    private readonly double[] now = new double[Values];
    private readonly bool[] shown = new bool[Count], shaking = new bool[Count];
    // One array per page load: the old page keeps its own until the new one has loaded.
    private double[] state = new double[Count * Stride], loading;

    /// <summary>For a page about to load (globalThis.__gamepads).</summary>
    public JSValue Bind()
    {
        loading = new double[Count * Stride];
        var o = JSValue.CreateObject();
        o["state"] = new JSTypedArray<double>(loading);
        o["pressedFrom"] = PressedFrom;
        o["vibrate"] = JSValue.CreateFunction("vibrate", a => Vibrate(a[0].GetValueInt32(), a[1].GetValueDouble(), a[2].GetValueDouble()));
        return o;
    }
    /// <summary>The page of the last <see cref="Bind"/> is the running one.</summary>
    public void Loaded() { StopVibration(); state = loading; }

    /// <summary>Before each frame of the page.</summary>
    public void Update()
    {
        bool focused = window.Focused;
        if (real) { window.CopyGamepads(raw); if (!focused) StopVibration(); }
        for (int i = 0; i < Count; i++)
        {
            bool there = real ? raw[i].Connected : replay != null && replay.Connected(i);
            Array.Clear(now);
            if (there && focused) { if (real) Convert(raw[i], now); else replay.Gamepad(i).CopyTo(now); }
            if (!there) shown[i] = false;
            else if (!shown[i]) for (int b = 0; b < Buttons; b++) shown[i] |= now[Axes + b] >= PressedFrom;
            var to = state.AsSpan(i * Stride, Stride);
            double show = shown[i] ? 1 : 0;
            if (to[0] == show && to[2..].SequenceEqual(now)) continue;
            to[0] = show; to[1]++; now.CopyTo(to[2..]);
        }
    }

    /// <summary>XInput's values as the page sees them: axes left x, left y, right x, right y in -1..1, down positive; the
    /// standard mapping's buttons. Button 16 (Guide) is not in XInput's public API: never pressed.</summary>
    public static void Convert(in WindowGamepad pad, Span<double> to)
    {
        static double Axis(int v) => Math.Clamp(v / 32767.0, -1, 1);
        to[0] = Axis(pad.LeftX); to[1] = Axis(-pad.LeftY); to[2] = Axis(pad.RightX); to[3] = Axis(-pad.RightY);
        ReadOnlySpan<ushort> bits = [0x1000, 0x2000, 0x4000, 0x8000, 0x100, 0x200, 0, 0, 0x20, 0x10, 0x40, 0x80, 1, 2, 4, 8, 0];
        for (int b = 0; b < Buttons; b++) to[Axes + b] = (pad.Buttons & bits[b]) != 0 ? 1 : 0;
        to[Axes + 6] = pad.LeftTrigger / 255.0; to[Axes + 7] = pad.RightTrigger / 255.0;
    }

    private bool Vibrate(int index, double strong, double weak)
    {
        if (index is < 0 or >= Count) return false;
        if (!real) return shown[index]; // a replay's gamepad has no motors; the page's effect runs as with one
        bool on = strong > 0 || weak > 0;
        if (on && !window.Focused) return true; // silent, as the buttons are
        bool ok = GameWindow.SetGamepadVibration(index, strong, weak);
        shaking[index] = on && ok;
        return ok;
    }

    /// <summary>The window lost the focus, the page is replaced, or the game ends: a motor would run on by itself.</summary>
    public void StopVibration()
    {
        for (int i = 0; i < Count; i++) if (shaking[i]) { shaking[i] = false; GameWindow.SetGamepadVibration(i, 0, 0); }
    }
}
