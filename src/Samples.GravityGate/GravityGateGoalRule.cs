using System.Runtime.CompilerServices;
public static class ReloadGameplay
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    // GAME_DEVELOPMENT_GOAL_THRESHOLD_RAW
    public static long Step(long stateRaw, long deltaRaw) => stateRaw >= 12884901888L ? 1L : 0L;
}
