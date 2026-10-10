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

/// <summary>A private native candidate can be prepared while the accepted owner continues drawing.
/// Commit must validate the latest full snapshot before replacing either accepted owner.</summary>
public interface IDevStagedAssetProvider : IDevAssetProvider
{
    string BeginAssetPreparation(DevCaptureContext context, DevSnapshot before, DevSnapshot prepared, DevAssetCandidate candidate);
    DevAssetPreparation InspectAssetPreparation(string token);
    DevAssetApply CommitAssetPreparation(DevCaptureContext context, DevSnapshot before, DevSnapshot prepared, string token);
    void CancelAssetPreparation(string token);
}
/// <summary>Explicit opt-in to private background CPU/GPU preparation. Workers must freeze their
/// snapshot and candidate and never mutate accepted caches. The owner still validates the latest
/// full state and final GPU frame before adoption.</summary>
public interface IDevBackgroundStagedAssetProvider : IDevStagedAssetProvider
{
    string BeginBackgroundAssetPreparation(DevCaptureContext context, DevSnapshot before, DevAssetCandidate candidate);
    DevVisualContract PreparedAssetVisual(string token);
}
public sealed record DevAssetPreparation(string Stage, bool Ready, bool Finished, string? Code,
    double SetupAndValidationMilliseconds, double TeardownMilliseconds)
{
    public DevTiming[] OwnerTimings { get; init; } = [];
    public DevTiming[] BackgroundTimings { get; init; } = [];
}
public sealed record DevStagedAssetReply(int SchemaVersion, int Sequence, string RunId, int RunnerGeneration,
    int ProcessId, string Status, string? Code, string BuildHash, string SourceScopeSha256,
    string BeforeGameStateSha256, DevPreviewState View, string? Token, DevAssetPreparation? Preparation,
    DevTiming[] Timings)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DevAutomaticAssetObservation? Automatic { get; init; }
    public DevTiming[] OwnerPhaseTimings { get; init; } = [];
}
/// <summary>Opt-in owner-side authoring. Poll receives accepted CPU state; worker completion cannot publish State.</summary>
public interface IDevAutomaticAssetProvider : IDevStagedAssetProvider
{
    bool AutomaticAssetUpdatesEnabled { get; }
    DevAutomaticAssetUpdate PollAutomaticAsset(DevCaptureContext context, DevPreviewState accepted, GameScene scene);
    void ValidateAutomaticAsset(DevCaptureContext context, DevPreviewState accepted, GameScene scene);
    void CompleteAutomaticAsset(bool applied, string? code);
}
public sealed record DevAutomaticAssetObservation(string Stage, string? Code, long SourceRevision,
    long PublishedGenerations, string? CapturedSourceSha256, string? CurrentSourceSha256,
    long SourceAgeTicks, bool SnapshotLagAllowed);
/// <summary>Process-local candidate; metadata wire sends only Observation and a staged token.</summary>
public sealed record DevAutomaticAssetUpdate(DevAutomaticAssetObservation Observation, DevAssetCandidate? Candidate);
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
