namespace Engine.Gameplay.Development;

public sealed record DevAssetApply(DevAssetResult Result, DevFrameBundle Frame);

/// <summary>Prepare is CPU-only and has no side effects. Apply binds the final prepared full snapshot to real GPU output.</summary>
public interface IDevAssetProvider
{
    DevVisualContract InitialVisual { get; }
    DevFrameBundle Capture(DevCaptureContext context, DevSnapshot snapshot);
    DevVisualContract Prepare(DevAssetCandidate candidate, DevSnapshot before);
    DevAssetApply Apply(DevCaptureContext context, DevSnapshot before, DevSnapshot prepared, DevAssetCandidate candidate);
}
public interface IDevPreviewProvider
{
    DevPreviewFrame CapturePreview(DevPreviewCaptureContext context, DevPreviewState view, GameScene scene);
}
public interface IDevRawPreviewProvider : IDevPreviewProvider
{
    DevPreviewFrame CaptureRawPreview(DevPreviewCaptureContext context, DevPreviewState view, GameScene scene);
}

/// <summary>The owner validates all State before Apply. An uncertain post-Apply failure must poison the Runner.</summary>
public interface IDevCodeProvider : IDisposable
{
    DevGoalIdentity Identity { get; }
    bool MethodUpdateSupported { get; }
    DevGoalIdentity Prepare(DevMethodCandidate candidate);
    DevCodeResult Apply(DevMethodCandidate candidate, string outputDirectory);
}
