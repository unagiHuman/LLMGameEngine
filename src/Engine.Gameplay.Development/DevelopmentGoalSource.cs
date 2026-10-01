namespace Engine.Gameplay.Development;

/// <summary>Exact source policy binds the public stateless ABI, real method bytes, and supported goal semantics.</summary>
public static class DevelopmentGoalSource
{
    public const string DefaultThreshold = "12884901888";
    public const string ChangedThreshold = "17179869184";
    public static string Create(string thresholdRaw)
    {
        if (thresholdRaw is not (DefaultThreshold or ChangedThreshold)) throw new GameException("DEV_GOAL_UNSUPPORTED");
        return "using System.Runtime.CompilerServices;\npublic static class ReloadGameplay\n{\n    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]\n    // GAME_DEVELOPMENT_GOAL_THRESHOLD_RAW\n    public static long Step(long stateRaw, long deltaRaw) => stateRaw >= " + thresholdRaw + "L ? 1L : 0L;\n}\n";
    }
    public static string Inspect(byte[] bytes)
    {
        string text;
        try { text = DevelopmentFormat.Utf8.GetString(bytes); } catch (System.Text.DecoderFallbackException) { throw new GameException("DEV_GOAL_SOURCE_UTF8"); }
        foreach (string threshold in new[] { DefaultThreshold, ChangedThreshold }) if (text == Create(threshold)) return threshold;
        throw new GameException("DEV_GOAL_UNSUPPORTED");
    }
    public static DevGoalIdentity Identity(byte[] bytes, string compiledSha, int generation)
    {
        string threshold = Inspect(bytes), hash = GameFormat.Hash(bytes);
        return new(DevelopmentFormat.GoalAbi, compiledSha, hash, hash, Convert.ToBase64String(bytes), threshold, generation);
    }
}
