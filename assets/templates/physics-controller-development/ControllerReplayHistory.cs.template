using Engine.Development;

namespace Samples.PhysicsController;

public enum ControllerReplayHistory { Full = 0, Recent1Second = 1, Recent5Seconds = 5, Recent10Seconds = 10 }

/// <summary>Replay retention is independent of diagnostic log verbosity.</summary>
public static class PhysicsControllerHistory
{
    public static ControllerReplayHistory Parse(string value) => value switch
    {
        "1s" => ControllerReplayHistory.Recent1Second,
        "5s" => ControllerReplayHistory.Recent5Seconds,
        "10s" => ControllerReplayHistory.Recent10Seconds,
        "full" => ControllerReplayHistory.Full,
        _ => throw new DevelopmentException("CONTROLLER_GAME_HISTORY")
    };
    public static string Text(ControllerReplayHistory value) => value switch
    {
        ControllerReplayHistory.Recent1Second => "1s",
        ControllerReplayHistory.Recent5Seconds => "5s",
        ControllerReplayHistory.Recent10Seconds => "10s",
        ControllerReplayHistory.Full => "full",
        _ => throw new DevelopmentException("CONTROLLER_GAME_HISTORY")
    };
    internal static int WindowTicks(ControllerReplayHistory value)
    { _ = Text(value); return checked((int)value * 64); }
}
