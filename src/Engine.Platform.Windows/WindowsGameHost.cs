using System.Diagnostics;
using Engine.Gameplay;

namespace Engine.Platform.Windows;

/// <summary>Borrowed Window/Host adapter. Dispose the host/client before the window.
/// The same game callbacks can be driven by another platform without Win32 dependencies.</summary>
public sealed class WindowsGameHost(GameWindow window, GameHost host, string exitAction = "app.exit")
{
    public GameHostFrame? Pump()
    {
        if (host.TimestampFrequency != Stopwatch.Frequency) throw new GameException("WINDOW_HOST_FREQUENCY");
        return PumpAt(Stopwatch.GetTimestamp());
    }
    /// <summary>Explicit timestamp for deterministic tests/replay. Supplied actions must come from this window's map.</summary>
    public GameHostFrame? PumpAt(long timestamp, InputActionSnapshot? actions = null)
    {
        if (!window.IsOpen) return null;
        actions ??= window.PumpEvents(); var pointers = window.TakePointerEvents();
        if (!window.IsOpen) return null;
        if (actions[exitAction].Pressed) { window.Close(); return null; }
        return host.Advance(timestamp, actions, pointers, window.Width, window.Height, window.Focused);
    }
    public void Run()
    {
        while (window.IsOpen)
        {
            Pump();
            if (!window.Focused || window.Width == 0 || window.Height == 0) Thread.Sleep(10);
        }
    }
}
