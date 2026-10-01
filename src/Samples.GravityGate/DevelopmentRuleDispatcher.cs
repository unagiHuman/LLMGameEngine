using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Samples.GravityGate;

/// <summary>Process-owned raw dispatcher. No runtime delegate is persisted in any State/snapshot.</summary>
public static class DevelopmentRuleDispatcher
{
    private static Func<long, long>? active;
    public static bool IsGoalX(long raw) => (active is null ? ReloadGameplay.Step(raw, 0) : active(raw)) == 1;
    internal static void Install(Func<long, long> function) => active = function;
    internal static void Clear() => active = null;
}

public sealed class DevelopmentNativeCodeProvider : IDevCodeProvider
{
    public DevGoalIdentity Identity { get; }
    public bool MethodUpdateSupported => false;
    public DevelopmentNativeCodeProvider(string sourcePath)
    {
        byte[] bytes = File.ReadAllBytes(sourcePath);
        if (GameFormat.Hash(bytes) != DevelopmentCompiledIdentity.GoalSourceSha256) throw new GameException("DEV_COMPILED_GOAL_SOURCE_MISMATCH");
        Identity = DevelopmentGoalSource.Identity(bytes, DevelopmentCompiledIdentity.GoalSourceSha256, 0);
        long threshold = GameFormat.Raw(Identity.GoalThresholdRaw);
        if (ReloadGameplay.Step(threshold - 1, 0) != 0 || ReloadGameplay.Step(threshold, 0) != 1) throw new GameException("DEV_ACTUAL_COMPILED_GOAL_MISMATCH");
    }
    public DevGoalIdentity Prepare(DevMethodCandidate candidate) => throw new GameException("DEV_METHOD_UNSUPPORTED_RUNTIME");
    public DevCodeResult Apply(DevMethodCandidate candidate, string outputDirectory) => throw new GameException("DEV_METHOD_UNSUPPORTED_RUNTIME");
    public void Dispose() => DevelopmentRuleDispatcher.Clear();
}
